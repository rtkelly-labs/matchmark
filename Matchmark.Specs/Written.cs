using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matchmark.Specs;

/// <summary>
/// A member as a document wrote it: absent, of the type the specification gives it (<see cref="Value"/>), or of some
/// other kind, which leaves the value null and is kept as <see cref="Other"/>. So a record can be read from a document
/// with mistakes in it, and every mistake reported at once, where a plain property would stop at the first.
/// </summary>
[JsonConverter(typeof(WrittenConverter))]
public readonly record struct Written<T>(JsonValueKind Kind, T? Value, AnyJson? Other = null) : IWritten<Written<T>>
    where T : notnull
{
    public bool IsPresent => Kind != JsonValueKind.Undefined;

    Written<T> IWritten<Written<T>>.Read(ref Utf8JsonReader reader, JsonSerializerOptions options) => Read(ref reader, options);

    internal static Written<T> Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var kind = WrittenConverter.KindOf(reader.TokenType);
        if (typeof(T) == typeof(string) && kind == JsonValueKind.String)
        {
            return new Written<T>(kind, (T)(object)reader.GetString()!);
        }

        if (typeof(SpecObject).IsAssignableFrom(typeof(T)) && kind == JsonValueKind.Object)
        {
            return new Written<T>(kind, SpecObject.Read<T>(ref reader, options));
        }

        if (default(T) is IWritten<T> nested)
        {
            return new Written<T>(kind, nested.Read(ref reader, options));
        }

        var any = AnyJsonConverter.Read(ref reader);
        return any is T value ? new Written<T>(kind, value) : new Written<T>(kind, default, any);
    }
}

/// <summary>A list as a document wrote it: each item, and which of them repeat an earlier one.</summary>
[JsonConverter(typeof(WrittenConverter))]
public readonly record struct WrittenList<T>(JsonValueKind Kind, IReadOnlyList<Written<T>> Items, IReadOnlyList<(int Index, int First)> Repeats) : IWritten<WrittenList<T>>
    where T : notnull
{
    public IReadOnlyList<Written<T>> Items { get => field ?? []; init; } = Items;

    public IReadOnlyList<(int Index, int First)> Repeats { get => field ?? []; init; } = Repeats;

    public bool IsPresent => Kind != JsonValueKind.Undefined;

    WrittenList<T> IWritten<WrittenList<T>>.Read(ref Utf8JsonReader reader, JsonSerializerOptions options) => Read(ref reader, options);

    internal static WrittenList<T> Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var items = new List<Written<T>>();
        var repeats = new List<(int, int)>();
        var kind = WrittenConverter.KindOf(reader.TokenType);
        if (kind != JsonValueKind.Array)
        {
            reader.Skip();
            return new WrittenList<T>(kind, items, repeats);
        }

        // The items as any JSON, to compare: the first only once there's a second, since most lists that nest deeply hold one.
        var seen = new Dictionary<AnyJson, int>();
        var first = default(Utf8JsonReader);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            var ahead = reader;
            if (items.Count == 0)
            {
                first = reader;
            }
            else
            {
                if (items.Count == 1)
                {
                    seen.Add(AnyJsonConverter.Read(ref first), 0);
                }

                var item = AnyJsonConverter.Read(ref ahead);
                if (seen.TryGetValue(item, out var earlier))
                {
                    repeats.Add((items.Count, earlier));
                }
                else
                {
                    seen.Add(item, items.Count);
                }
            }

            items.Add(Written<T>.Read(ref reader, options));
        }

        return new WrittenList<T>(kind, items, repeats);
    }
}

/// <summary>An object whose member names are the document's own (outputs, a schema's properties): each entry, in order.</summary>
[JsonConverter(typeof(WrittenConverter))]
public readonly record struct WrittenMap<T>(JsonValueKind Kind, IReadOnlyList<(string Name, Written<T> Value)> Entries) : IWritten<WrittenMap<T>>
    where T : notnull
{
    public IReadOnlyList<(string Name, Written<T> Value)> Entries { get => field ?? []; init; } = Entries;

    public bool IsPresent => Kind != JsonValueKind.Undefined;

    WrittenMap<T> IWritten<WrittenMap<T>>.Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var entries = new List<(string, Written<T>)>();
        var kind = WrittenConverter.KindOf(reader.TokenType);
        if (kind != JsonValueKind.Object)
        {
            reader.Skip();
            return new WrittenMap<T>(kind, entries);
        }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString()!;
            reader.Read();
            entries.Add((name, Written<T>.Read(ref reader, options)));
        }

        return new WrittenMap<T>(kind, entries);
    }
}

/// <summary>One value or a list of them, where a specification allows either (a schema's <c>type</c>).</summary>
[JsonConverter(typeof(WrittenConverter))]
public readonly record struct OneOrMany<T>(Written<T> One, WrittenList<T> Many) : IWritten<OneOrMany<T>>
    where T : notnull
{
    OneOrMany<T> IWritten<OneOrMany<T>>.Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.StartArray
            ? new OneOrMany<T>(new Written<T>(JsonValueKind.Array, default), WrittenList<T>.Read(ref reader, options))
            : new OneOrMany<T>(Written<T>.Read(ref reader, options), default);
}

/// <summary>Any JSON; and, when it's an object, read as a <typeparamref name="T"/> too, for where the version declared says which it is.</summary>
[JsonConverter(typeof(WrittenConverter))]
public readonly record struct AnyOr<T>(AnyJson? Any, Written<T> As) : IWritten<AnyOr<T>>
    where T : notnull
{
    AnyOr<T> IWritten<AnyOr<T>>.Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var ahead = reader;
        return new AnyOr<T>(AnyJsonConverter.Read(ref ahead), Written<T>.Read(ref reader, options));
    }
}

/// <summary>An object of a specification's, as a document wrote it: the names of its members in order, and its extensions.</summary>
public abstract record SpecObject
{
    /// <summary>Every member's name, in order: those the specification defines, and those it doesn't.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Names { get; private set; } = [];

    /// <summary>The <c>x-</c> members, which hold anything.</summary>
    [JsonIgnore]
    public IReadOnlyList<AnyJson.Member> Extensions { get; private set; } = [];

    internal static T? Read<T>(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var names = new List<string>();
        var kept = new List<AnyJson.Member>();
        var all = typeof(Carried).IsAssignableFrom(typeof(T));
        var ahead = reader;
        while (ahead.Read() && ahead.TokenType != JsonTokenType.EndObject)
        {
            var name = ahead.GetString()!;
            names.Add(name);
            ahead.Read();
            if (all || IsExtension(name))
            {
                kept.Add(new AnyJson.Member(name, AnyJsonConverter.Read(ref ahead)));
            }
            else
            {
                ahead.Skip();
            }
        }

        var value = ((JsonConverter<T>)options.GetTypeInfo(typeof(T)).Converter).Read(ref reader, typeof(T), options);
        if (value is SpecObject read)
        {
            read.Names = names;
            read.Extensions = all ? [.. kept.Where(m => IsExtension(m.Name))] : kept;
        }

        if (value is Carried carried)
        {
            carried.Members = kept;
        }

        return value;
    }

    private static bool IsExtension(string name) => name.StartsWith("x-", StringComparison.Ordinal);
}

/// <summary>An object a document may give by reference instead: it's then a Reference Object, whose <c>$ref</c> is kept and not followed.</summary>
public abstract record Referable : SpecObject
{
    [JsonPropertyName("$ref")]
    public Written<string> Ref { get; init; }
}

/// <summary>
/// An object being copied into another document: its record has only the members that change on the way, and the rest are
/// carried over as they were written, in their order.
/// </summary>
public abstract record Carried : Referable
{
    /// <summary>Every member, in order, those the record has included.</summary>
    [JsonIgnore]
    public IReadOnlyList<AnyJson.Member> Members { get; internal set; } = [];
}

internal interface IWritten
{
}

internal interface IWritten<TSelf> : IWritten
{
    TSelf Read(ref Utf8JsonReader reader, JsonSerializerOptions options);
}

/// <summary>
/// Stands on each type above so that source generation doesn't look inside it. Reading it is for the <see cref="Reads{T}"/>
/// its context registers, so no converter is made by reflection.
/// </summary>
public sealed class WrittenConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeof(IWritten).IsAssignableFrom(typeToConvert);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => throw new NotSupportedException($"{typeToConvert} has no converter: add the Reads<T> for its T to the JsonSerializerContext's Converters.");

    internal static JsonValueKind KindOf(JsonTokenType token) => token switch
    {
        JsonTokenType.StartObject => JsonValueKind.Object,
        JsonTokenType.StartArray => JsonValueKind.Array,
        JsonTokenType.String => JsonValueKind.String,
        JsonTokenType.Number => JsonValueKind.Number,
        JsonTokenType.True => JsonValueKind.True,
        JsonTokenType.False => JsonValueKind.False,
        _ => JsonValueKind.Null,
    };
}

/// <summary>
/// Reads every form a <typeparamref name="T"/> is written in: one, a list, a map, one or many, or beside any JSON. A
/// JsonSerializerContext lists one for each T its records hold.
/// </summary>
public sealed class Reads<T> : JsonConverterFactory
    where T : notnull
{
    public override bool CanConvert(Type typeToConvert) => For(typeToConvert) is not null;

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options) => For(typeToConvert);

    private static JsonConverter? For(Type type)
        => type == typeof(Written<T>) ? new Converter<Written<T>>()
            : type == typeof(WrittenList<T>) ? new Converter<WrittenList<T>>()
            : type == typeof(WrittenMap<T>) ? new Converter<WrittenMap<T>>()
            : type == typeof(OneOrMany<T>) ? new Converter<OneOrMany<T>>()
            : type == typeof(AnyOr<T>) ? new Converter<AnyOr<T>>()
            : null;

    /// <summary>Reads one of them through its own <c>Read</c>. They hold what a document said, so they're never written back.</summary>
    private sealed class Converter<TWritten> : JsonConverter<TWritten>
        where TWritten : struct, IWritten<TWritten>
    {
        public override bool HandleNull => true;

        public override TWritten Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => default(TWritten).Read(ref reader, options);

        public override void Write(Utf8JsonWriter writer, TWritten value, JsonSerializerOptions options)
            => throw new NotSupportedException("What a document said is read, never written.");
    }
}

/// <summary>Reads what a <see cref="JsonSchema"/> holds, for a context whose records embed one.</summary>
public sealed class ReadsSchemas : JsonConverterFactory
{
    private static readonly JsonConverterFactory[] Parts =
    [
        new Reads<string>(), new Reads<AnyJson>(), new Reads<AnyJson.Boolean>(), new Reads<AnyJson.Number>(), new Reads<WrittenList<string>>(),
        new Reads<JsonSchema>(), new Reads<Discriminator>(), new Reads<ExternalDocs>(),
    ];

    public override bool CanConvert(Type typeToConvert) => Array.Exists(Parts, p => p.CanConvert(typeToConvert));

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => Array.Find(Parts, p => p.CanConvert(typeToConvert))?.CreateConverter(typeToConvert, options);
}
