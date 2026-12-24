using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Matchmark.Specs;

/// <summary>The JSON Schema dialect a specification embeds.</summary>
public enum SchemaDialect
{
    /// <summary>JSON Schema 2020-12 (Arazzo, OpenAPI 3.1).</summary>
    Draft202012,

    /// <summary>AsyncAPI's Schema Object: JSON Schema draft-07, with <c>discriminator</c>, <c>externalDocs</c> and <c>deprecated</c>.</summary>
    AsyncApi,
}

/// <summary>
/// Whether a JSON Schema (2020-12) is well formed, as its metaschema judges one: a schema is an object or a boolean,
/// and each keyword it uses has the type the metaschema gives it (<c>type</c> one of the seven names, <c>required</c>
/// unique strings, <c>properties</c> an object of schemas, <c>minLength</c> a non-negative integer, ...). Keywords it
/// doesn't know are allowed, as the metaschema allows them. Used wherever a specification embeds a schema.
/// </summary>
public static class JsonSchemaShape
{
    /// <summary>Keywords draft-07 doesn't have: unknown to it, so any value is allowed.</summary>
    private static readonly string[] Newer = { "prefixItems", "$defs", "dependentSchemas", "dependentRequired", "unevaluatedItems", "unevaluatedProperties", "$anchor", "$dynamicRef", "$dynamicAnchor", "$vocabulary", "maxContains", "minContains", "contentSchema" };

    private static readonly string[] Types = { "null", "boolean", "object", "array", "number", "string", "integer" };

    /// <summary>The metaschema: what each keyword's value must be. One it doesn't name may hold anything.</summary>
    private static readonly Dictionary<string, Action<Keyword>> Metaschema = new(StringComparer.Ordinal)
    {
        ["$id"] = k => k.Text(k.Of.Id),
        ["$schema"] = k => k.Text(k.Of.Dialect),
        ["$ref"] = k => k.Text(k.Of.Ref),
        ["$anchor"] = k => k.Text(k.Of.Anchor),
        ["$dynamicRef"] = k => k.Text(k.Of.DynamicRef),
        ["$dynamicAnchor"] = k => k.Text(k.Of.DynamicAnchor),
        ["$comment"] = k => k.Text(k.Of.Comment),
        ["$vocabulary"] = k => k.Must(k.Of.Vocabulary is { Kind: JsonValueKind.Object, Entries: var uses } && uses.All(u => u.Value.Value is not null), "an object of true or false"),
        ["$defs"] = k => k.Schemas(k.Of.Defs),
        ["definitions"] = k => k.Schemas(k.Of.Definitions),
        ["title"] = k => k.Text(k.Of.Title),
        ["description"] = k => k.Text(k.Of.Description),
        ["examples"] = k => k.Must(k.Of.Examples.Kind == JsonValueKind.Array, "a list"),
        ["deprecated"] = k => k.Flag(k.Of.Deprecated),
        ["readOnly"] = k => k.Flag(k.Of.ReadOnly),
        ["writeOnly"] = k => k.Flag(k.Of.WriteOnly),
        ["type"] = k => k.Must(IsType(k.Of.Type), "one of null, boolean, object, array, number, string, integer, or a list of them"),
        ["format"] = k => k.Text(k.Of.Format),
        ["enum"] = k => k.Values(k.Of.Enum),
        ["pattern"] = k => k.Text(k.Of.Pattern),
        ["minLength"] = k => k.Count(k.Of.MinLength),
        ["maxLength"] = k => k.Count(k.Of.MaxLength),
        ["contentEncoding"] = k => k.Text(k.Of.ContentEncoding),
        ["contentMediaType"] = k => k.Text(k.Of.ContentMediaType),
        ["contentSchema"] = k => k.Schema(k.Of.ContentSchema),
        ["minimum"] = k => k.Must(k.Of.Minimum.Value is not null, "a number"),
        ["maximum"] = k => k.Must(k.Of.Maximum.Value is not null, "a number"),
        ["exclusiveMinimum"] = k => k.Must(k.Of.ExclusiveMinimum.Value is not null, "a number"),
        ["exclusiveMaximum"] = k => k.Must(k.Of.ExclusiveMaximum.Value is not null, "a number"),
        ["multipleOf"] = k => k.Must(k.Of.MultipleOf.Value?.Decimal > 0, "a number above 0"),
        ["items"] = k => k.Items(k.Of.Items),
        ["prefixItems"] = k => k.Schemas(k.Of.PrefixItems),
        ["additionalItems"] = k => k.Schema(k.Of.AdditionalItems),
        ["unevaluatedItems"] = k => k.Schema(k.Of.UnevaluatedItems),
        ["contains"] = k => k.Schema(k.Of.Contains),
        ["minContains"] = k => k.Count(k.Of.MinContains),
        ["maxContains"] = k => k.Count(k.Of.MaxContains),
        ["minItems"] = k => k.Count(k.Of.MinItems),
        ["maxItems"] = k => k.Count(k.Of.MaxItems),
        ["uniqueItems"] = k => k.Flag(k.Of.UniqueItems),
        ["properties"] = k => k.Schemas(k.Of.Properties),
        ["patternProperties"] = k => k.Schemas(k.Of.PatternProperties),
        ["additionalProperties"] = k => k.Schema(k.Of.AdditionalProperties),
        ["unevaluatedProperties"] = k => k.Schema(k.Of.UnevaluatedProperties),
        ["propertyNames"] = k => k.Schema(k.Of.PropertyNames),
        ["required"] = k => k.Must(DistinctStrings(k.Of.Required), "a list of distinct strings"),
        ["minProperties"] = k => k.Count(k.Of.MinProperties),
        ["maxProperties"] = k => k.Count(k.Of.MaxProperties),
        ["dependentRequired"] = k => k.Must(k.Of.DependentRequired is { Kind: JsonValueKind.Object, Entries: var needs } && needs.All(n => DistinctStrings(n.Value.Value)), "an object of lists of distinct strings"),
        ["dependentSchemas"] = k => k.Schemas(k.Of.DependentSchemas),
        ["dependencies"] = k => k.Dependencies(k.Of.Dependencies),
        ["allOf"] = k => k.Schemas(k.Of.AllOf),
        ["anyOf"] = k => k.Schemas(k.Of.AnyOf),
        ["oneOf"] = k => k.Schemas(k.Of.OneOf),
        ["not"] = k => k.Schema(k.Of.Not),
        ["if"] = k => k.Schema(k.Of.If),
        ["then"] = k => k.Schema(k.Of.Then),
        ["else"] = k => k.Schema(k.Of.Else),
        ["discriminator"] = k => k.Discriminator(k.Of.Discriminator),
        ["externalDocs"] = k => k.Docs(k.Of.ExternalDocs),
    };

    public static void Check(Shape shape, Written<JsonSchema> written, string pointer, SchemaDialect dialect = SchemaDialect.Draft202012, int depth = 0)
    {
        if (written.Kind is JsonValueKind.True or JsonValueKind.False)
        {
            return;
        }

        if (written.Value is not { } schema)
        {
            shape.Add(pointer, "A schema must be an object or a boolean.");
            return;
        }

        if (depth > 64)
        {
            return;
        }

        foreach (var name in schema.Names.Where(n => dialect != SchemaDialect.AsyncApi || Array.IndexOf(Newer, n) < 0))
        {
            if (Metaschema.TryGetValue(name, out var check))
            {
                check(new Keyword(shape, schema, name, Pointer.Join(pointer, name), dialect, depth));
            }
        }
    }

    private static bool IsType(OneOrMany<string> type)
        => type.Many.IsPresent
            ? type.Many is { Items.Count: > 0, Repeats.Count: 0 } && type.Many.Items.All(t => Array.IndexOf(Types, t.Value) >= 0)
            : Array.IndexOf(Types, type.One.Value) >= 0;

    private static bool DistinctStrings(WrittenList<string> list)
        => list is { Kind: JsonValueKind.Array, Repeats.Count: 0 } && list.Items.All(i => i.Value is not null);

    /// <summary>One keyword of a schema, and the checks its value may need.</summary>
    private sealed record Keyword(Shape Shape, JsonSchema Of, string Name, string At, SchemaDialect Dialect, int Depth)
    {
        public void Must(bool holds, string what)
        {
            if (!holds)
            {
                Shape.Add(At, $"'{Name}' must be {what}.");
            }
        }

        public void Text(Written<string> written) => Must(written.Value is not null, "a string");

        public void Flag(Written<AnyJson.Boolean> written) => Must(written.Value is not null, "true or false");

        public void Count(Written<AnyJson.Number> written) => Must(written.Value?.Decimal is { } n && n >= 0 && n == decimal.Truncate(n), "a non-negative integer");

        public void Values(WrittenList<AnyJson> written)
        {
            Must(written.Kind == JsonValueKind.Array, "a list");
            if (Dialect == SchemaDialect.AsyncApi && written.Kind == JsonValueKind.Array)
            {
                // AsyncAPI's draft-07 metaschema: at least one value, each once.
                if (written.Items.Count == 0)
                {
                    Shape.Add(At, $"'{Name}' must hold at least one value.");
                }

                Shape.Unique(written, At, Name);
            }
        }

        public void Schema(Written<JsonSchema> written) => Check(Shape, written, At, Dialect, Depth + 1);

        public void Schemas(WrittenMap<JsonSchema> written)
        {
            Must(written.Kind == JsonValueKind.Object, "an object of schemas");
            Each(written.Entries);
        }

        public void Schemas(WrittenList<JsonSchema> written)
        {
            Must(written.Items.Count > 0, "a non-empty list of schemas");
            Each(written);
        }

        /// <summary>A schema for every item; or, in draft-07, a list of schemas, one per position, at least one.</summary>
        public void Items(OneOrMany<JsonSchema> written)
        {
            if (Dialect != SchemaDialect.AsyncApi || !written.Many.IsPresent)
            {
                Schema(written.One);
                return;
            }

            if (written.Many.Items.Count == 0)
            {
                Shape.Add(At, "'items' as a list must hold at least one schema.");
            }

            Each(written.Many);
        }

        /// <summary>draft-07's: for each property, a schema, or a list of the properties it needs.</summary>
        public void Dependencies(WrittenMap<JsonSchema> written)
        {
            Must(written.Kind == JsonValueKind.Object, "an object");
            Each(written.Entries.Where(e => e.Value.Kind != JsonValueKind.Array));
        }

        public void Discriminator(Written<Discriminator> written)
        {
            if (Dialect == SchemaDialect.AsyncApi)
            {
                Must(written.Other is AnyJson.Text, "a string (the property that names the schema)");
            }
        }

        public void Docs(Written<ExternalDocs> written)
        {
            if (Dialect != SchemaDialect.AsyncApi)
            {
                return;
            }

            Must(written.Value is not null, "an object");
            if (written.Value is { Ref.IsPresent: false } docs)
            {
                Shape.Only(docs, At, "An External Documentation Object", "url", "description");
                Shape.String(docs.Url, "url", At, required: true);
                Shape.String(docs.Description, "description", At);
            }
        }

        private void Each(IEnumerable<(string Name, Written<JsonSchema> Value)> entries)
        {
            foreach (var (name, value) in entries)
            {
                Check(Shape, value, Pointer.Join(At, name), Dialect, Depth + 1);
            }
        }

        private void Each(WrittenList<JsonSchema> list)
        {
            for (var i = 0; i < list.Items.Count; i++)
            {
                Check(Shape, list.Items[i], Pointer.Join(At, i), Dialect, Depth + 1);
            }
        }
    }
}
