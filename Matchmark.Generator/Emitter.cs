using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.OpenApi;

namespace Matchmark.Generator
{
    /// <summary>
    /// Turns one OpenAPI document into C# source. Prototype scope: component schemas that are objects, string enums or
    /// discriminated oneOf unions; JSON bodies; path, query and header parameters.
    /// </summary>
    internal sealed partial class Emitter
    {
        /// <summary>Component schemas that map onto framework types instead of being generated.</summary>
        private static readonly Dictionary<string, string> WellKnownSchemas = new()
        {
            ["ProblemDetails"] = "global::Microsoft.AspNetCore.Mvc.ProblemDetails",
            ["HttpValidationProblemDetails"] = "global::Microsoft.AspNetCore.Http.HttpValidationProblemDetails",
        };

        private const string ValidationSchema = "HttpValidationProblemDetails";

        /// <summary>One of the framework's problem types (ProblemDetails, HttpValidationProblemDetails), by the name it's written as.</summary>
        internal static bool IsWellKnownType(string type) => WellKnownSchemas.ContainsValue(type);

        private const string FormMedia = "application/x-www-form-urlencoded";

        /// <summary>The framework types the schemas map onto: none when the contract owns its problem types.</summary>
        private Dictionary<string, string> Mapped => _ownProblems ? NoMapping : WellKnownSchemas;

        private static readonly Dictionary<string, string> NoMapping = new();

        /// <summary>
        /// MatchmarkProblems="Owned": the spec's problem schemas are generated like any other, so the contract needs no
        /// ASP.NET Core (a client-only package). The Server part writes ASP.NET Core's problem results, so it needs them.
        /// </summary>
        private readonly bool _ownProblems;

        private readonly OpenApiDocument _document;
        private readonly string _namespace;
        private readonly string _apiName;
        private readonly string _path;

        /// <summary>Generated component schemas by name.</summary>
        private readonly Dictionary<string, IOpenApiSchema> _schemas = new(StringComparer.Ordinal);

        /// <summary>Component schemas that are a primitive or an array: a $ref to one is the type it stands for, not a class.</summary>
        private readonly Dictionary<string, IOpenApiSchema> _aliases = new(StringComparer.Ordinal);

        /// <summary>Inline objects (and allOfs) given generated types, by the schema instance, with the name chosen for each.</summary>
        private readonly Dictionary<IOpenApiSchema, string> _inline = new(Identity.Instance);

        private bool _collected;
        private readonly HashSet<IOpenApiSchema> _loose = new(Identity.Instance);

        /// <summary>Union member schema → (base type, discriminator property, discriminator value).</summary>
        private readonly Dictionary<string, (string Base, string Property, string Value)> _unionMembers = new(StringComparer.Ordinal);

        private readonly bool _describesItself;
        private readonly bool _hasFakes;

        /// <summary>Matchmark.Rules is referenced, so x-matchmark-rules and x-dependencies are enforced.</summary>
        private readonly bool _hasRules;

        /// <summary>What a nested API's files start with (<c>Webhooks.</c>, <c>Callbacks.</c>); empty for the spec's own API.</summary>
        private string _part = string.Empty;

        /// <summary>A nested API: its models are the main API's, so it doesn't write them again.</summary>
        private bool Shared => _part.Length > 0;

        private bool _rulesReported;

        public Emitter(OpenApiDocument document, string ns, string apiName, string path, bool describesItself = false, bool hasFakes = false,
            bool hasRules = false, bool ownProblems = false)
        {
            _ownProblems = ownProblems;
            _hasRules = hasRules;
            _describesItself = describesItself;
            _hasFakes = hasFakes;
            _document = document;
            _namespace = ns;
            _apiName = apiName;
            _path = path;
        }

        public List<DiagnosticInfo> Diagnostics { get; } = new();

        private string ValidationClass => _apiName + "Validation";

        /// <summary>
        /// What one read of the spec gives (<see cref="SpecOutput"/>): the shapes of its models, validation, contracts and fakes, and the files of
        /// the outputs that still read the document, its webhooks' and callbacks' included.
        /// </summary>
        public SpecOutput Emit(bool contract = true, bool server = true, bool fakeServer = false, bool regression = false,
            IReadOnlyList<string>? workflows = null)
        {
            CollectSchemas();
            var operations = CollectOperations();
            var files = new List<GeneratedFile>();
            var models = new List<ModelsShape>();
            var validations = new List<ValidationShape>();
            var contracts = new List<ContractShape>();
            var fakes = new List<FakeShape>();
            var hosts = new List<FakeHostShape>();
            void Add(string name, string? text)
            {
                if (text is not null)
                {
                    files.Add(new GeneratedFile(_part + name, text));
                }
            }

            if (_ownProblems && (server || fakeServer))
            {
                Report(Generator.Diagnostics.OwnedProblemsNeedNoServer);
                server = fakeServer = false;
            }

            if (contract)
            {
                if (!Shared)
                {
                    models.Add(ModelsShapeOf());
                }

                validations.Add(ValidationShapeOf(operations));
                _resolverEmitted = validations[0].Layer;
                Add("Outcomes", EmitOutcomes());
                Add("Invariants", EmitInvariants(operations));
                contracts.Add(ContractShapeOf(operations));
                if (_hasFakes)
                {
                    fakes.Add(new FakeShape(contracts[0], SamplesOf(operations)));
                }
            }

            if (server)
            {
                Add("Endpoints", EmitEndpoints(operations));
                Add("Invariants.EntityFramework", EmitInvariantsForEntityFramework());
                if (_describesItself)
                {
                    Add("OpenApi", EmitOpenApi());
                }
            }

            if (fakeServer && _hasFakes)
            {
                hosts.Add(new FakeHostShape(_apiName, _namespace, _describesItself, operations.Select(o => HandlerInterface(o.Tag)).Distinct().ToEquatable()));
            }

            if (regression)
            {
                Add("Regression", EmitRegression(workflows ?? Array.Empty<string>()));
            }

            void Nest(Emitter receiver)
            {
                var nested = receiver.Emit(contract, server);
                files.AddRange(nested.Files);
                validations.AddRange(nested.Validations);
                contracts.AddRange(nested.Contracts);
                fakes.AddRange(nested.Fakes);
            }

            // Webhooks are operations the consumer implements: generated as an API of their own, {Api}Webhooks, from
            // the same components. Its handler interface and Map{Api}Webhooks are the typed receiver; its client sends
            // events (checking each against the spec); its fake records what a sender sent.
            if (_document.Webhooks is { Count: > 0 } webhooks && (contract || server))
            {
                var paths = new OpenApiPaths();
                foreach (var webhook in webhooks)
                {
                    paths["/" + webhook.Key] = webhook.Value;
                }

                var receiver = Nested("Webhooks", paths);
                Nest(receiver);

                // An AsyncAPI document's operations on a broker (with Matchmark.Messaging): a typed consumer and producer.
                if (Messaging && contract)
                {
                    Add("Messaging", receiver.EmitMessaging(_apiName, webhooks));
                }

                AddNewDiagnostics(receiver);
            }

            // Callbacks: an operation's requests back to a URL its caller gave (subscribe, then receive). Generated like
            // webhooks, as {Api}Callbacks, each callback at /{name}: a typed receiver for the caller, a sender for the API.
            var callbacks = new OpenApiPaths();
            foreach (var item in _document.Paths?.Values ?? Enumerable.Empty<IOpenApiPathItem>())
            {
                foreach (var operation in item.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
                {
                    foreach (var callback in operation.Callbacks ?? new Dictionary<string, IOpenApiCallback>())
                    {
                        if (callback.Value.PathItems?.Values.FirstOrDefault() is { } target && !callbacks.ContainsKey("/" + callback.Key))
                        {
                            callbacks["/" + callback.Key] = target;
                        }
                    }
                }
            }

            if (callbacks.Count > 0 && (contract || server))
            {
                var receiver = Nested("Callbacks", callbacks);
                Nest(receiver);
                AddNewDiagnostics(receiver);
            }

            return new SpecOutput(_apiName, models.ToEquatable(), validations.ToEquatable(), contracts.ToEquatable(), fakes.ToEquatable(), hosts.ToEquatable(), files.ToEquatable(), Diagnostics.ToEquatable());
        }

        /// <summary>An API nested in this one, from its own paths and the same components: {Api}Webhooks, {Api}Callbacks.</summary>
        private Emitter Nested(string name, OpenApiPaths paths)
            => new(new OpenApiDocument { Info = _document.Info, Components = _document.Components, Paths = paths },
                _namespace, _apiName + name, _path, describesItself: false, _hasFakes, _hasRules, _ownProblems)
            { _part = _part + name + ".", PlainOutcomes = PlainOutcomes, NativeUnions = NativeUnions };

        /// <summary>Takes over a nested emitter's diagnostics, except the ones already reported: both read the same components.</summary>
        private void AddNewDiagnostics(Emitter nested)
        {
            foreach (var diagnostic in nested.Diagnostics)
            {
                AddNew(diagnostic);
            }
        }

        /// <summary>Reports a problem once, however many outputs come across it.</summary>
        private void AddNew(DiagnosticInfo diagnostic)
        {
            if (!Diagnostics.Contains(diagnostic))
            {
                Diagnostics.Add(diagnostic);
            }
        }

        private void Report(DiagnosticDescriptor descriptor, params string[] arguments) => AddNew(new DiagnosticInfo(descriptor, _path, arguments.ToEquatable()));
    }
}
