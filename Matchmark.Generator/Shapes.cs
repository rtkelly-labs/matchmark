using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Matchmark.Generator
{
    /// <summary>
    /// An array compared by its items, so a shape holding one is equal to another with the same items: what Roslyn's
    /// incremental pipeline needs to skip a step whose input didn't change (model.md, its shape in the pipeline).
    /// </summary>
    internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IEnumerable<T> where T : IEquatable<T>
    {
        private readonly ImmutableArray<T> _items;

        public EquatableArray(IEnumerable<T> items) => _items = items.ToImmutableArray();

        public static EquatableArray<T> Empty => new(Array.Empty<T>());

        public int Count => _items.IsDefault ? 0 : _items.Length;

        public bool Equals(EquatableArray<T> other) => this.SequenceEqual(other);

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            var hash = 17;
            foreach (var item in this)
            {
                hash = unchecked((hash * 31) + (item?.GetHashCode() ?? 0));
            }

            return hash;
        }

        public IEnumerator<T> GetEnumerator() => (_items.IsDefault ? ImmutableArray<T>.Empty : _items).AsEnumerable().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal static class EquatableArray
    {
        public static EquatableArray<T> ToEquatable<T>(this IEnumerable<T> items) where T : IEquatable<T> => new(items);
    }

    /// <summary>Where a diagnostic goes, as data: a Location holds its syntax tree, so it's never equal across edits.</summary>
    internal sealed record LocationInfo(string FilePath, TextSpan Span, LinePositionSpan Lines)
    {
        public static LocationInfo From(Location location)
            => new(location.SourceTree?.FilePath ?? location.GetLineSpan().Path, location.SourceSpan, location.GetLineSpan().Span);

        public Location ToLocation() => Location.Create(FilePath, Span, Lines);
    }

    /// <summary>A diagnostic on a spec, as data: its descriptor, the spec's path and the message's arguments, made one only to report it.</summary>
    internal sealed record DiagnosticInfo(DiagnosticDescriptor Descriptor, string Path, EquatableArray<string> Arguments)
    {
        public string Id => Descriptor.Id;

        public string Message => ToDiagnostic().GetMessage(CultureInfo.InvariantCulture);

        public Diagnostic ToDiagnostic() => Diagnostic.Create(Descriptor, Location.Create(Path, default, default), Arguments.ToArray<object>());
    }

    /// <summary>A validation keyword and its value as text (<c>maxLength</c>, <c>50</c>).</summary>
    internal sealed record ConstraintShape(string Keyword, string Value);

    /// <summary>
    /// How a schema is used where it appears: a reference to a component, an array of something, a primitive (its JSON type
    /// and format, as <c>TypeShape.Primitive</c> names them), or anything else.
    /// </summary>
    internal sealed record SchemaShape(string Kind, string? Ref = null, string? Primitive = null, SchemaShape? Items = null)
    {
        public const string RefKind = "Ref";
        public const string ArrayKind = "Array";
        public const string PrimitiveKind = "Primitive";
        public const string OtherKind = "Other";

        /// <summary>"Pet", "Pet[]", "string": how the schema is named in messages.</summary>
        public string Name => Kind switch
        {
            RefKind => Ref!,
            ArrayKind => Items!.Name + "[]",
            PrimitiveKind => Primitive!,
            _ => "object",
        };
    }

    /// <summary>One property of an object component: its JSON name, its schema, and what the schema says of it.</summary>
    internal sealed record PropertyShape(string Json, SchemaShape Schema, EquatableArray<ConstraintShape> Constraints, bool Required, bool AllowsNull);

    /// <summary>A member of a union, and the discriminator value that selects it.</summary>
    internal sealed record UnionMemberShape(string Id, string Value);

    /// <summary>
    /// A component schema, decided: the C# type generated for it (or the framework type it maps to), and what it is: a
    /// string enum and its values, a discriminated union and its members, or an object and its properties.
    /// </summary>
    internal sealed record ComponentShape(
        string Id,
        string Generated,
        bool WellKnown,
        string Kind,
        EquatableArray<string> Values,
        string? Discriminator,
        EquatableArray<UnionMemberShape> Members,
        EquatableArray<PropertyShape> Properties,
        string? UnionProperty)
    {
        public const string EnumKind = "Enum";
        public const string UnionKind = "Union";
        public const string ObjectKind = "Object";
    }

    /// <summary>
    /// What an endpoint checks of a parameter or a text body, as the schema writes it: its bounds, lengths, pattern and
    /// format. Unlike <see cref="ConstraintShape"/>s, which are normalised for comparison, these are written out as read.
    /// </summary>
    internal sealed record BoundsShape(string? Minimum, string? Maximum, int? MinLength, int? MaxLength, string? Pattern, string? Format)
    {
        /// <summary>A bound, length or pattern the endpoint checks (a format alone doesn't make an operation validate).</summary>
        public bool Checked => Minimum is not null || Maximum is not null || MinLength is not null || MaxLength is not null || Pattern is not null;
    }

    /// <summary>
    /// A path, query or header parameter: where it binds from, its wire name, its C# type, its constraints, and what the
    /// endpoint does with it: its identifier, decided once, whether it's an enum read from text, a deep object read from
    /// the query (the whole query, for a querystring), whether a deep object is one of the generated
    /// types, and the bounds it checks (null when it has no schema).
    /// </summary>
    internal sealed record ParameterShape(
        string Source,
        string Name,
        string Type,
        bool Required,
        EquatableArray<ConstraintShape> Constraints,
        string Identifier,
        bool Enum,
        bool Deep,
        bool Whole,
        bool Generated,
        BoundsShape? Bounds)
    {
        /// <summary>FromQuery, FromRoute, FromHeader.</summary>
        public string Attribute => "From" + Source;

        /// <summary>Its C# type as bound: nullable when it isn't required.</summary>
        public string BoundType => Required ? Type : Type + "?";
    }

    /// <summary>A request body: its C# type and media type, whether it's required or an enum, its schema, and a text body's bounds.</summary>
    internal sealed record BodyShape(string Type, string MediaType, bool Required, bool Enum, SchemaShape Schema, BoundsShape Bounds)
    {
        /// <summary>Sent as application/x-www-form-urlencoded, nested values in brackets (card[number]), as Stripe does.</summary>
        public bool Form => IsForm(MediaType);

        /// <summary>Text (text/plain, text/markdown...): a string, read as it is.</summary>
        public bool Text => IsText(MediaType);

        /// <summary>A generated object type, so the validation class has a Validate for it (a list or a primitive body has none).</summary>
        public bool Validated => IsValidated(Type, Enum);

        public static bool IsForm(string mediaType) => mediaType == "application/x-www-form-urlencoded";

        public static bool IsText(string mediaType) => mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);

        public static bool IsValidated(string type, bool isEnum)
            => !isEnum && type.IndexOf("global::", StringComparison.Ordinal) < 0 && type is not ("string" or "int" or "long" or "float" or "double" or "decimal" or "bool");
    }

    /// <summary>
    /// A documented response, decided: its status (0 for default, -4 and -5 for the 4XX and 5XX ranges), its body's schema
    /// and C# type (null when it has none), its media type, whether it's a success, the spec's validation problem, a
    /// redirect, or a stream of items, and how it's written: the result type and the TypedResults call. Its model is the
    /// generated type whose Validate checks its body, or each item of it when it's a list; null when nothing does.
    /// </summary>
    internal sealed record OutcomeShape(int Status, SchemaShape? Schema, string? BodyType, string? MediaType, bool Success, bool IsValidation, bool IsRedirect, string? ItemType,
        string? Model = null, bool IsList = false)
    {
        public string CaseName => Status switch { 0 => "Default", -4 => "ClientError", -5 => "ServerError", _ => Naming.StatusNames[Status] };

        /// <summary>The spec's "default" response: any status it doesn't name.</summary>
        public bool IsDefault => Status == 0;

        /// <summary>default, 4XX or 5XX: the case carries the status it was answered with.</summary>
        public bool CarriesStatus => Status <= 0;

        /// <summary>Where it comes among the cases: a status first, then a range, then default.</summary>
        public int Order => Status > 0 ? 0 : Status < 0 ? 1 : 2;

        /// <summary>The status as a C# pattern: 404, >= 400 and &lt; 500, or _ (default).</summary>
        public string Pattern => Status switch { 0 => "_", -4 => ">= 400 and < 500", -5 => ">= 500 and < 600", _ => Status.Invariant() };

        public bool IsStream => ItemType is not null;

        /// <summary>Server-sent events: each item is an event.</summary>
        public bool IsEventStream => IsStream && MediaType == "text/event-stream";

        /// <summary>
        /// A ProblemDetails body. TypedResults.NotFound(problem) and friends write it as application/json, so it
        /// goes out through TypedResults.Problem, which writes application/problem+json.
        /// </summary>
        public bool IsProblem => BodyType is { } type && Emitter.IsWellKnownType(type);

        /// <summary>The <c>Microsoft.AspNetCore.Http.HttpResults</c> type this response is written as.</summary>
        public string ResultType => IsRedirect ? "RedirectHttpResult"
            : IsEventStream ? $"ServerSentEventsResult<{ItemType}>"
            : IsStream ? "PushStreamHttpResult"
            : Status == 401 && BodyType is null
            ? "UnauthorizedHttpResult"
            : IsValidation ? "ValidationProblem"
            : IsProblem ? "ProblemHttpResult"
            : !HasFactory ? BodyType is null ? "StatusCodeHttpResult" : $"JsonHttpResult<{BodyType}>"
            : BodyType is null ? CaseName : $"{CaseName}<{BodyType}>";

        /// <summary>A status with a TypedResults factory of its own (TypedResults.Conflict); the rest go out by number.</summary>
        public bool HasFactory => !IsStream && !CarriesStatus && !IsRedirect && (Status is 200 or 201 or 202 or 204 or 400 or 404 or 409 or 422 or 500 || Status == 401 && BodyType is null);

        /// <summary>
        /// Written by number (TypedResults.Json or StatusCode), so the result type carries no response metadata: the
        /// endpoint declares it with .Produces, as it does for problems.
        /// </summary>
        public bool NeedsProduces => !IsValidation && !IsProblem && !HasFactory && !CarriesStatus;

        /// <summary>The status a default case carries, from the expression for its body ("__case.Body" → "__case.Status").</summary>
        public static string StatusOf(string body) => (body.EndsWith(".Body", StringComparison.Ordinal) ? body.Substring(0, body.Length - 5) : body) + ".Status";

        /// <summary>The TypedResults call that produces it, given the body expression.</summary>
        public string Factory(string body) => (Status, BodyType is null) switch
        {
            _ when IsRedirect => $"TypedResults.Redirect({body}, permanent: {(Status is 301 or 308 ? "true" : "false")}, preserveMethod: {(Status is 307 or 308 ? "true" : "false")})",
            _ when CarriesStatus => BodyType is null ? $"TypedResults.StatusCode({StatusOf(body)})"
                : IsProblem ? $"Problem({body}, {StatusOf(body)})"
                : $"TypedResults.Json({body}, statusCode: {StatusOf(body)})",
            _ when IsEventStream => $"TypedResults.ServerSentEvents({body})",
            _ when IsStream => $"TypedResults.Stream(async __stream => {{ await foreach (var __item in {body}) {{ await global::System.Text.Json.JsonSerializer.SerializeAsync(__stream, __item, global::System.Text.Json.JsonSerializerOptions.Web); await __stream.WriteAsync(new byte[] {{ 10 }}); }} }}, {Naming.Literal(MediaType!)})",
            _ when IsValidation => $"TypedResults.ValidationProblem({body}.Errors, {body}.Detail, {body}.Instance, {body}.Title, {body}.Type)",
            _ when IsProblem => $"Problem({body}, {Status.Invariant()})",
            (_, true) when !HasFactory => $"TypedResults.StatusCode({Status.Invariant()})",
            (_, false) when !HasFactory => $"TypedResults.Json({body}, statusCode: {Status.Invariant()})",
            (201 or 202, false) => $"TypedResults.{CaseName}((string?)null, {body})",
            (201 or 202, true) => $"TypedResults.{CaseName}((string?)null)",
            (_, false) => $"TypedResults.{CaseName}({body})",
            _ => $"TypedResults.{CaseName}()",
        };
    }

    /// <summary>
    /// An operation, decided: what an endpoint must bind and answer to implement it. Its outcomes are its successes, then
    /// its errors, each in the spec's order; its dependencies are its x-dependencies, and its response headers the names
    /// of the headers its responses document.
    /// </summary>
    internal sealed record OperationShape(
        string Id,
        string Method,
        string Path,
        string Tag,
        EquatableArray<ParameterShape> Parameters,
        BodyShape? Body,
        EquatableArray<OutcomeShape> Outcomes,
        EquatableArray<string> Dependencies,
        EquatableArray<string> ResponseHeaders)
    {
        public string Name => Naming.Pascal(Id);

        public IEnumerable<int> Statuses => Outcomes.Select(r => r.Status).OrderBy(s => s);

        public IReadOnlyList<OutcomeShape> Successes => Outcomes.Where(o => o.Success).ToList();

        public IReadOnlyList<OutcomeShape> Errors => Outcomes.Where(o => !o.Success).ToList();

        public bool SuccessIsUnion => Successes.Count > 1;

        /// <summary>Its success carries a value: one of several successes, or the only one's body.</summary>
        public bool HasValue => SuccessIsUnion || Successes[0].BodyType is not null;

        /// <summary>The type of its success's value; null when it has none.</summary>
        public string? SuccessType => SuccessIsUnion ? Name + "Success" : Successes[0].BodyType;

        public string ErrorType => Name + "Error";

        /// <summary>What the handler returns: a Task of its outcome, or a plain Task when there's nothing to say.</summary>
        public string HandlerReturnType => HandlerResultType is { } result ? $"Task<{result}>" : "Task";

        /// <summary>What the handler's Task completes with; null when it is a plain Task.</summary>
        public string? HandlerResultType => (Errors.Count > 0, HasValue) switch
        {
            (false, false) => null,
            (false, true) => SuccessType,
            (true, true) => $"Result<{SuccessType}, {ErrorType}>",
            (true, false) => $"VoidResult<{ErrorType}>",
        };

        /// <summary>What its handler takes, before the cancellation token: each parameter, then the body, by its name in the spec.</summary>
        public IReadOnlyList<ArgumentShape> Arguments => Parameters.Select(p => new ArgumentShape(p.Name, p.Identifier, p.BoundType))
            .Concat(Body is null ? Array.Empty<ArgumentShape>() : new[] { new ArgumentShape("body", "body", Body.Type) }).ToList();

        /// <summary>The parameter list of its handler, in the interface and everything that implements it.</summary>
        public string HandlerParameters => string.Join(", ", Arguments.Select(a => $"{a.Type} {a.Identifier}").Append("CancellationToken cancellationToken"));
    }

    /// <summary>One argument of a handler: its name in the spec, its C# name and its type.</summary>
    internal sealed record ArgumentShape(string Name, string Identifier, string Type);

    /// <summary>
    /// One tag's operations, decided: what its endpoints are emitted from (Map{Api}{Name}, in {Api}.Endpoints.{Name}.g.cs),
    /// so an edit that leaves them equal, such as a property added to a component the tag uses, re-emits nothing.
    /// </summary>
    internal sealed record TagShape(string ApiName, string Namespace, string Name, EquatableArray<OperationShape> Operations);

    /// <summary>
    /// A spec, parsed once: its operations and components, everything decided and nothing from Microsoft.OpenApi in it,
    /// so the steps that read it are reused when an edit leaves it equal.
    /// </summary>
    internal sealed record ApiShape(string ApiName, string Namespace, string Path, EquatableArray<OperationShape> Operations, EquatableArray<ComponentShape> Components);

    /// <summary>
    /// How a contract writes its outcomes: with its own result and union types (Plain) or Resultful's, its unions as C# 15's
    /// (Native), where the result types are, and whether it has its own problem types (MatchmarkProblems="Owned").
    /// </summary>
    internal sealed record OutcomeStyle(bool Plain, bool Native, string Namespace, bool OwnProblems)
    {
        /// <summary>The usings of a file that writes outcomes: Resultful's too, when they're its.</summary>
        public string[] Usings(params string[] usings) => Plain ? usings : usings.Append("Resultful").ToArray();
    }

    /// <summary>
    /// A contract's operations, decided: what its handler interfaces, outcome unions and client are emitted from, once per
    /// API, so an edit that leaves them equal, such as a property or a bound on a model, re-emits none of them. An API nested
    /// in another (its webhooks, its callbacks) is a contract of its own, whose files start with <paramref name="Part"/>.
    /// </summary>
    internal sealed record ContractShape(string ApiName, string Namespace, string Part, OutcomeStyle Style, bool ClientOnNet, EquatableArray<OperationShape> Operations)
    {
        /// <summary>An API nested in another, which writes what they share.</summary>
        public bool Nested => Part.Length > 0;

        public string ValidationClass => ApiName + "Validation";
    }

    /// <summary>The body a fake answers an outcome with until it's told otherwise: the spec's example, or a valid sample.</summary>
    internal sealed record SampleShape(string Operation, int Status, string Json);

    /// <summary>What a contract's fake is emitted from: the contract, and its samples, which nothing else reads.</summary>
    internal sealed record FakeShape(ContractShape Contract, EquatableArray<SampleShape> Samples);

    /// <summary>What a fake server's hosting is emitted from: the handler interfaces its fake implements, and whether the app describes itself.</summary>
    internal sealed record FakeHostShape(string ApiName, string Namespace, bool DescribesItself, EquatableArray<string> Interfaces);

    /// <summary>
    /// What a schema says of a value, as it's written: its lengths, pattern, format, bounds, counts and the texts it may be.
    /// What the attributes, the generated checks and .NET's validation layer are each written from.
    /// </summary>
    internal sealed record LimitsShape(
        bool Array,
        int? MinLength,
        int? MaxLength,
        string? Pattern,
        string? Format,
        string? Minimum,
        string? Maximum,
        string? ExclusiveMinimum,
        string? ExclusiveMaximum,
        int? MinItems,
        int? MaxItems,
        string? MultipleOf,
        bool UniqueItems,
        int? MinProperties,
        int? MaxProperties,
        EquatableArray<string> Values,
        string? Constant)
    {
        /// <summary>The least it may count: an array's items, or a text's characters.</summary>
        public int? Least => Array ? MinItems : MinLength;

        /// <summary>The most it may count: an array's items, or a text's characters.</summary>
        public int? Most => Array ? MaxItems : MaxLength;

        /// <summary>The texts it may be, from a string enum or a const; empty when it isn't so limited.</summary>
        public EquatableArray<string> Allowed => Values.Count > 0 || Constant is null ? Values : new[] { Constant }.ToEquatable();
    }

    /// <summary>An array's items, as a check of one needs them: a generated model with checks of its own, a text, or a number.</summary>
    internal sealed record ItemShape(bool Model, bool Text, bool Number, LimitsShape Limits);

    /// <summary>
    /// A property of a generated model, decided: its name in the spec and in C#, its type (without the <c>?</c>), whether it's
    /// required and may be null, whether it's one of the spec's enums or another model with checks of its own, and its limits.
    /// </summary>
    internal sealed record MemberShape(string Json, string Name, string Type, bool Required, bool AllowsNull, bool Enum, bool Model, LimitsShape Limits, ItemShape? Items)
    {
        /// <summary>It may be absent, or null: its C# type is nullable.</summary>
        public bool Nullable => !Required || AllowsNull;

        /// <summary>Its C# type, as declared.</summary>
        public string Declared => Nullable ? Type + "?" : Type;
    }

    /// <summary>A rule across a model's fields (x-matchmark-rules), and what it says when it's broken.</summary>
    internal sealed record RuleShape(string Rule, string Message);

    /// <summary>
    /// A type generated for a schema, decided: a string enum and its values, a union and its members, or a record and its
    /// properties. A record may be a union's member (<paramref name="Base"/>), refuse properties the spec doesn't name
    /// (<paramref name="Closed"/>), and have optional properties that may be left out and not null (<paramref name="NotNull"/>).
    /// </summary>
    internal sealed record ModelShape(
        string Name,
        string Kind,
        EquatableArray<string> Values,
        string? Discriminator,
        EquatableArray<UnionMemberShape> Union,
        string? Base,
        bool Closed,
        EquatableArray<MemberShape> Properties,
        EquatableArray<RuleShape> Rules,
        EquatableArray<string> NotNull)
    {
        public bool IsEnum => Kind == ComponentShape.EnumKind;

        public bool IsUnion => Kind == ComponentShape.UnionKind;
    }

    /// <summary>
    /// An API's models: what the types, their validation and the resolver are emitted from. <paramref name="Extras"/> is
    /// whether Matchmark.Validation's attributes can be used, and <paramref name="Rules"/> whether Matchmark.Rules can.
    /// </summary>
    internal sealed record ModelsShape(string ApiName, string Namespace, bool Extras, bool Rules, EquatableArray<ModelShape> Models)
    {
        public string ValidationClass => ApiName + "Validation";
    }

    /// <summary>A path, query or header value .NET's validation layer checks: where it binds from and its name (<c>query:limit</c>), and its limits.</summary>
    internal sealed record ScalarShape(string Key, string Type, LimitsShape Limits);

    /// <summary>A parameter whose C# name differs from the spec's.</summary>
    internal sealed record RenamedShape(string Identifier, string Name);

    /// <summary>An operation's x-dependencies between its parameters.</summary>
    internal sealed record DependenciesShape(string Id, string Name, EquatableArray<string> Dependencies);

    /// <summary>
    /// What an API's validation is emitted from: its models, and what it takes of its operations: whether any reads a form,
    /// the parameters it renames, and their dependencies. <paramref name="Layer"/> is whether .NET's validation layer is there
    /// to describe the models to (validation.md), and <paramref name="Scalars"/> what it's told of the parameters.
    /// </summary>
    internal sealed record ValidationShape(
        ModelsShape Models,
        string Part,
        bool Layer,
        bool Forms,
        EquatableArray<RenamedShape> Renamed,
        EquatableArray<DependenciesShape> Dependencies,
        EquatableArray<ScalarShape> Scalars);

    /// <summary>A generated file, by its name after the API's (<c>Models</c>), as text: equal when it would be written the same.</summary>
    internal sealed record GeneratedFile(string Name, string Text);

    /// <summary>
    /// Everything one read of a spec gives: the shapes its models, validation, contracts and fakes are emitted from, the files of the outputs that
    /// still read the document itself, and its diagnostics. Each is compared on its own, so an edit re-emits what it changed.
    /// </summary>
    internal sealed record SpecOutput(
        string ApiName,
        EquatableArray<ModelsShape> Models,
        EquatableArray<ValidationShape> Validations,
        EquatableArray<ContractShape> Contracts,
        EquatableArray<FakeShape> Fakes,
        EquatableArray<FakeHostShape> FakeHosts,
        EquatableArray<GeneratedFile> Files,
        EquatableArray<DiagnosticInfo> Diagnostics);
}
