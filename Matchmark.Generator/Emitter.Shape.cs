using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.OpenApi;

namespace Matchmark.Generator
{
    /// <summary>The spec as an <see cref="ApiShape"/>: the parse step's output, made from the same decisions as every output.</summary>
    internal sealed partial class Emitter
    {
        public ApiShape Shape(string path)
        {
            CollectSchemas();
            var operations = CollectOperations().Select(OperationShapeOf);

            // The framework's problem types stand for their schemas whether or not the spec defines them as components.
            var wellKnown = WellKnownSchemas.Keys.Where(id => !_schemas.ContainsKey(id)).Select(id => new ComponentShape(
                id, Generated(id), true, ComponentShape.ObjectKind, EquatableArray<string>.Empty, null, EquatableArray<UnionMemberShape>.Empty, EquatableArray<PropertyShape>.Empty, null));
            var components = _schemas.Select(s => ComponentShapeOf(s.Key, s.Value)).Concat(wellKnown).OrderBy(c => c.Id, StringComparer.Ordinal);
            return new ApiShape(_apiName, _namespace, path, operations.ToEquatable(), components.ToEquatable());
        }

        /// <summary>A tag's slice of the spec as the shape its endpoints are emitted from, filed under <paramref name="name"/>.</summary>
        public TagShape TagShape(string name)
        {
            CollectSchemas();
            return new TagShape(_apiName, _namespace, name, CollectOperations().Select(OperationShapeOf).ToEquatable());
        }

        /// <summary>An API's operations as the shape its handlers, outcome unions and client are emitted from.</summary>
        private ContractShape ContractShapeOf(IEnumerable<Operation> operations)
            => new(_apiName, _namespace, _part, Style, ClientOnNet && NetValidation && !Shared, operations.Select(OperationShapeOf).ToEquatable());

        /// <summary>A contract's files, from its shape alone: its outcome unions, its handler interfaces and its client.</summary>
        internal static IEnumerable<GeneratedFile> EmitContract(ContractShape api)
        {
            yield return new GeneratedFile(api.Part + "Responses", EmitResponses(api));
            yield return new GeneratedFile(api.Part + "Handlers", EmitHandlers(api));
            yield return new GeneratedFile(api.Part + "Client", EmitClient(api));
        }

        /// <summary>The API's models, each decided once: its C# type and members, and a diagnostic for what can't be one.</summary>
        private ModelsShape ModelsShapeOf() => _models ??= new ModelsShape(_apiName, _namespace, ValidationAttributes, _hasRules, _schemas.Select(s => ModelShapeOf(s.Key, s.Value)).ToEquatable());

        private ModelsShape? _models;

        private ModelShape ModelShapeOf(string id, IOpenApiSchema schema)
        {
            var name = Naming.Pascal(id);
            if (IsEnum(schema))
            {
                return new ModelShape(name, ComponentShape.EnumKind, schema.Enum!.Select(v => v.GetValue<string>()).ToEquatable(), null, EquatableArray<UnionMemberShape>.Empty,
                    null, false, EquatableArray<MemberShape>.Empty, EquatableArray<RuleShape>.Empty, EquatableArray<string>.Empty);
            }

            if (IsUnion(schema))
            {
                return new ModelShape(name, ComponentShape.UnionKind, EquatableArray<string>.Empty, schema.Discriminator!.PropertyName!,
                    _unionMembers.Where(m => m.Value.Base == id).Select(m => new UnionMemberShape(Naming.Pascal(m.Key), m.Value.Value)).ToEquatable(),
                    null, false, EquatableArray<MemberShape>.Empty, EquatableArray<RuleShape>.Empty, EquatableArray<string>.Empty);
            }

            // The discriminator is written and read by System.Text.Json from the base type's attributes.
            var hasBase = _unionMembers.TryGetValue(id, out var union);
            var properties = schema.Properties!.Where(p => !hasBase || p.Key != union.Property).ToList();
            var members = new List<MemberShape>();
            foreach (var property in properties)
            {
                if (TypeOf(property.Value, $"Property '{id}.{property.Key}'") is not { } type)
                {
                    continue;
                }

                members.Add(MemberShapeOf(name, schema, property.Key, property.Value, type));
                if (NetValidation && !Shared)
                {
                    foreach (var keyword in Unchecked(property.Value))
                    {
                        Report(Generator.Diagnostics.KeywordUnchecked, $"{id}.{property.Key}", keyword);
                    }
                }
            }

            return new ModelShape(name, ComponentShape.ObjectKind, EquatableArray<string>.Empty, null, EquatableArray<UnionMemberShape>.Empty,
                hasBase ? Naming.Pascal(union.Base) : null,
                schema.AdditionalPropertiesAllowed == false || schema.AdditionalProperties is { Not: not null },
                members.ToEquatable(),
                Rules(schema).Select(r => new RuleShape(r.Rule, r.Message ?? $"Must satisfy {r.Rule}.")).ToEquatable(),
                schema.OneOf is { Count: > 0 } ? EquatableArray<string>.Empty
                    : properties.Where(p => schema.Required?.Contains(p.Key) != true && !Has(p.Value, JsonSchemaType.Null)).Select(p => p.Key).ToEquatable());
        }

        private MemberShape MemberShapeOf(string model, IOpenApiSchema owner, string key, IOpenApiSchema schema, string type) => new(
            key,
            Member(model, owner, key),
            type,
            owner.Required?.Contains(key) == true,
            Has(schema, JsonSchemaType.Null),
            IsEnumRef(schema),
            IsModelRef(schema),
            LimitsOf(schema),
            schema.Items is { } items
                ? new ItemShape(IsModelRef(items), Has(items, JsonSchemaType.String), Has(items, JsonSchemaType.Integer) || Has(items, JsonSchemaType.Number), LimitsOf(items))
                : null);

        /// <summary>A $ref to a generated type that has checks of its own: anything but an enum.</summary>
        private bool IsModelRef(IOpenApiSchema schema) => RefId(schema) is { } id && _schemas.ContainsKey(id) && !IsEnumRef(schema);

        private static LimitsShape LimitsOf(IOpenApiSchema schema) => new(
            Has(schema, JsonSchemaType.Array),
            schema.MinLength,
            schema.MaxLength,
            schema.Pattern,
            schema.Format,
            schema.Minimum,
            schema.Maximum,
            schema.ExclusiveMinimum,
            schema.ExclusiveMaximum,
            schema.MinItems,
            schema.MaxItems,
            schema.MultipleOf?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            schema.UniqueItems == true,
            schema.MinProperties,
            schema.MaxProperties,
            schema.Enum is { Count: > 0 } values && values.All(v => v?.GetValueKind() == System.Text.Json.JsonValueKind.String)
                ? values.Select(v => v!.GetValue<string>()).ToEquatable()
                : EquatableArray<string>.Empty,
            schema.Const);

        /// <summary>What the validation is emitted from. A nested API checks the same models, and leaves .NET's layer to the main one.</summary>
        private ValidationShape ValidationShapeOf(IReadOnlyList<Operation> operations)
        {
            var models = ModelsShapeOf();
            return new ValidationShape(
                models,
                _part,
                NetValidation && !Shared && models.Models.Any(m => m.Properties.Count > 0),
                operations.Any(o => o.Body is { Form: true } || o.Parameters.Any(p => p.Deep)),
                operations.SelectMany(o => o.Parameters).Where(p => p.Identifier.TrimStart('@') != p.Name)
                    .GroupBy(p => p.Identifier.TrimStart('@')).Select(g => new RenamedShape(g.Key, g.First().Name)).ToEquatable(),
                operations.Where(o => o.Dependencies.Count > 0).Select(o => new DependenciesShape(o.Id, Naming.Pascal(o.Id), o.Dependencies.ToEquatable())).ToEquatable(),
                operations.SelectMany(o => o.Parameters)
                    .Where(p => p.Schema is not null && !p.Deep && !p.Enum && p.Attribute is "FromHeader" or "FromQuery" or "FromRoute")
                    .Select(p => new ScalarShape($"{(p.Attribute switch { "FromHeader" => "header", "FromQuery" => "query", _ => "route" })}:{p.Name}", p.Type.TrimEnd('?'), LimitsOf(p.Schema!)))
                    .ToEquatable());
        }

        /// <summary>The models' file, from their shape alone.</summary>
        internal static GeneratedFile EmitModelTypes(ModelsShape models) => new("Models", EmitModels(models));

        /// <summary>The validation's files, from its shape alone: the generated checks, and the resolver for .NET's layer when it's there.</summary>
        internal static IEnumerable<GeneratedFile> EmitValidationTypes(ValidationShape validation)
        {
            yield return new GeneratedFile(validation.Part + "Validation", EmitValidation(validation));
            if (validation.Layer)
            {
                yield return new GeneratedFile(validation.Part + "ValidationResolver", EmitValidationResolver(validation));
            }
        }

        /// <summary>A contract's fake, from its shape alone.</summary>
        internal static GeneratedFile EmitContractFake(FakeShape fake) => new(fake.Contract.Part + "Fake", EmitFake(fake));

        /// <summary>A fake server's hosting, from its shape alone.</summary>
        internal static GeneratedFile EmitHosting(FakeHostShape host) => new("FakeHosting", EmitFakeHosting(host));

        /// <summary>The samples its fake answers with, one per outcome that has a body.</summary>
        private static EquatableArray<SampleShape> SamplesOf(IEnumerable<Operation> operations)
            => operations.SelectMany(o => o.Successes.Concat(o.Errors).Where(r => r.SampleJson is not null).Select(r => new SampleShape(o.Id, r.Status, r.SampleJson!))).ToEquatable();

        private OperationShape OperationShapeOf(Operation o) => new(
            o.Id,
            o.Method,
            o.Path,
            o.Tag,
            o.Parameters.Select(ParameterShapeOf).ToEquatable(),
            o.Body is { } body ? new BodyShape(body.Type, body.MediaType, o.RequiredBody, body.Enum, SchemaShapeOf(body.Schema), BoundsOf(body.Schema)) : null,
            o.Successes.Select(r => r.Outcome(true, r.Schema is { } s ? SchemaShapeOf(s) : null))
                .Concat(o.Errors.Select(r => r.Outcome(false, r.Schema is { } s ? SchemaShapeOf(s) : null))).ToEquatable(),
            o.Dependencies.ToEquatable(),
            o.ResponseHeaders.ToEquatable());

        /// <summary>A parameter as its shape: what Verify compares, and what an endpoint, a client or a controller reads and checks.</summary>
        private ParameterShape ParameterShapeOf(Param p) => new(
            p.Attribute.Substring(4),
            p.Name,
            p.Type.TrimEnd('?'),
            !p.Type.EndsWith("?", StringComparison.Ordinal),
            (p.Schema is null ? Array.Empty<(string, string)>() : Constraints.Of(p.Schema)).Select(c => new ConstraintShape(c.Item1, c.Item2)).ToEquatable(),
            p.Identifier,
            p.Enum,
            p.Deep,
            p.Whole,
            p.Deep && _schemas.Keys.Select(Naming.Pascal).Contains(p.Type.TrimEnd('?')),
            p.Schema is { } schema ? BoundsOf(schema) : null);

        private static BoundsShape BoundsOf(IOpenApiSchema schema)
            => new(schema.Minimum, schema.Maximum, schema.MinLength, schema.MaxLength, schema.Pattern, schema.Format);

        private static SchemaShape SchemaShapeOf(IOpenApiSchema schema)
        {
            if (RefId(schema) is { } id)
            {
                return new SchemaShape(SchemaShape.RefKind, Ref: id);
            }

            if (Has(schema, JsonSchemaType.Array) && schema.Items is { } items)
            {
                return new SchemaShape(SchemaShape.ArrayKind, Items: SchemaShapeOf(items));
            }

            return Canonical(schema) is { } primitive ? new SchemaShape(SchemaShape.PrimitiveKind, Primitive: primitive) : new SchemaShape(SchemaShape.OtherKind);
        }

        private ComponentShape ComponentShapeOf(string id, IOpenApiSchema schema)
        {
            var wellKnown = WellKnownSchemas.ContainsKey(id);
            var kind = IsEnum(schema) ? ComponentShape.EnumKind : IsUnion(schema) ? ComponentShape.UnionKind : ComponentShape.ObjectKind;
            var values = kind == ComponentShape.EnumKind
                ? schema.Enum!.Select(v => v is JsonValue value && value.TryGetValue<string>(out var text) ? text : v?.ToJsonString() ?? "null")
                : Enumerable.Empty<string>();
            var members = kind == ComponentShape.UnionKind
                ? _unionMembers.Where(m => m.Value.Base == id).Select(m => new UnionMemberShape(m.Key, m.Value.Value))
                : Enumerable.Empty<UnionMemberShape>();
            var properties = (schema.Properties ?? new Dictionary<string, IOpenApiSchema>()).Select(p => new PropertyShape(
                p.Key,
                SchemaShapeOf(p.Value),
                (RefId(p.Value) is null ? Constraints.Of(p.Value) : Array.Empty<(string, string)>()).Select(c => new ConstraintShape(c.Item1, c.Item2)).ToEquatable(),
                schema.Required?.Contains(p.Key) == true,
                Has(p.Value, JsonSchemaType.Null)));
            return new ComponentShape(
                id,
                Generated(id),
                wellKnown,
                kind,
                values.ToEquatable(),
                kind == ComponentShape.UnionKind ? schema.Discriminator?.PropertyName : null,
                members.ToEquatable(),
                properties.ToEquatable(),
                _unionMembers.TryGetValue(id, out var union) ? union.Property : null);
        }
    }
}
