using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matchmark.Specs;

/// <summary>
/// A JSON Schema as a document wrote it: a member per keyword of 2020-12, and of draft-07 where AsyncAPI still uses it.
/// Where AsyncAPI allows a Multi Format Schema Object too, one is read as this: it has <see cref="Schema"/>.
/// The schemas <c>true</c> and <c>false</c> have no members: <see cref="Written{T}.Kind"/> says which one it was.
/// </summary>
public sealed record JsonSchema(
    [property: JsonPropertyName("$id")] Written<string> Id,
    [property: JsonPropertyName("$schema")] Written<string> Dialect,
    [property: JsonPropertyName("$anchor")] Written<string> Anchor,
    [property: JsonPropertyName("$dynamicRef")] Written<string> DynamicRef,
    [property: JsonPropertyName("$dynamicAnchor")] Written<string> DynamicAnchor,
    [property: JsonPropertyName("$comment")] Written<string> Comment,
    [property: JsonPropertyName("$vocabulary")] WrittenMap<AnyJson.Boolean> Vocabulary,
    [property: JsonPropertyName("$defs")] WrittenMap<JsonSchema> Defs,
    WrittenMap<JsonSchema> Definitions,
    Written<string> Title,
    Written<string> Description,
    AnyJson? Default,
    WrittenList<AnyJson> Examples,
    Written<AnyJson.Boolean> Deprecated,
    Written<AnyJson.Boolean> ReadOnly,
    Written<AnyJson.Boolean> WriteOnly,
    OneOrMany<string> Type,
    Written<string> Format,
    WrittenList<AnyJson> Enum,
    AnyJson? Const,
    Written<string> Pattern,
    Written<AnyJson.Number> MinLength,
    Written<AnyJson.Number> MaxLength,
    Written<string> ContentEncoding,
    Written<string> ContentMediaType,
    Written<JsonSchema> ContentSchema,
    Written<AnyJson.Number> Minimum,
    Written<AnyJson.Number> Maximum,
    Written<AnyJson.Number> ExclusiveMinimum,
    Written<AnyJson.Number> ExclusiveMaximum,
    Written<AnyJson.Number> MultipleOf,
    OneOrMany<JsonSchema> Items,
    WrittenList<JsonSchema> PrefixItems,
    Written<JsonSchema> AdditionalItems,
    Written<JsonSchema> UnevaluatedItems,
    Written<JsonSchema> Contains,
    Written<AnyJson.Number> MinContains,
    Written<AnyJson.Number> MaxContains,
    Written<AnyJson.Number> MinItems,
    Written<AnyJson.Number> MaxItems,
    Written<AnyJson.Boolean> UniqueItems,
    WrittenMap<JsonSchema> Properties,
    WrittenMap<JsonSchema> PatternProperties,
    Written<JsonSchema> AdditionalProperties,
    Written<JsonSchema> UnevaluatedProperties,
    Written<JsonSchema> PropertyNames,
    WrittenList<string> Required,
    Written<AnyJson.Number> MinProperties,
    Written<AnyJson.Number> MaxProperties,
    WrittenMap<WrittenList<string>> DependentRequired,
    WrittenMap<JsonSchema> DependentSchemas,
    WrittenMap<JsonSchema> Dependencies,
    WrittenList<JsonSchema> AllOf,
    WrittenList<JsonSchema> AnyOf,
    WrittenList<JsonSchema> OneOf,
    Written<JsonSchema> Not,
    Written<JsonSchema> If,
    Written<JsonSchema> Then,
    Written<JsonSchema> Else,
    Written<Discriminator> Discriminator,
    Written<ExternalDocs> ExternalDocs,
    Written<string> SchemaFormat,
    Written<JsonSchema> Schema) : Referable
{
    public static Written<JsonSchema> Read(ReadOnlySpan<byte> utf8Json) => JsonSerializer.Deserialize(utf8Json, SpecsJsonContext.Default.WrittenJsonSchema);
}

/// <summary>An External Documentation Object, or (it has <c>$ref</c>) a Reference to one.</summary>
public sealed record ExternalDocs(Written<string> Url, Written<string> Description) : Referable;

/// <summary>OpenAPI's Discriminator Object; AsyncAPI writes the property's name alone, as a string.</summary>
public sealed record Discriminator(Written<string> PropertyName, WrittenMap<string> Mapping, Written<string> DefaultMapping) : SpecObject;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, MaxDepth = Documents.MaxDepth, GenerationMode = JsonSourceGenerationMode.Metadata,
    Converters = [typeof(ReadsSchemas)])]
[JsonSerializable(typeof(AnyJson))]
[JsonSerializable(typeof(Written<JsonSchema>))]
[JsonSerializable(typeof(JsonSchema))]
[JsonSerializable(typeof(Discriminator))]
[JsonSerializable(typeof(ExternalDocs))]
internal sealed partial class SpecsJsonContext : JsonSerializerContext;
