using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matchmark.Specs;

/// <summary>
/// A value whose shape no specification gives: a payload, an example, an extension, an enum's values. Immutable, one of
/// the six cases below, and equal by meaning (<c>1</c> and <c>1.0</c>; members in any order). Anything with a known
/// shape has a record of its own instead, so there's no lookup by name here: match on the case.
/// </summary>
[JsonConverter(typeof(AnyJsonConverter))]
public abstract record AnyJson
{
    private AnyJson()
    {
    }

    public static AnyJson Parse(ReadOnlySpan<byte> utf8Json) => JsonSerializer.Deserialize(utf8Json, SpecsJsonContext.Default.AnyJson)!;

    /// <summary>As compact JSON, each number as it was written.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, SpecsJsonContext.Default.AnyJson);

    public void WriteTo(Utf8JsonWriter writer) => JsonSerializer.Serialize(writer, this, SpecsJsonContext.Default.AnyJson);

    public sealed record Null : AnyJson;

    public sealed record Boolean(bool Value) : AnyJson;

    public sealed record Text(string Value) : AnyJson;

    /// <summary>A number, kept as the text it was written as (<c>1.50E+2</c>), so nothing is rounded by reading it.</summary>
    public sealed record Number(string Written) : AnyJson
    {
        /// <summary>The number as a decimal, or null when it's out of a decimal's range.</summary>
        public decimal? Decimal => decimal.TryParse(Written, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

        /// <summary>The significant digits and their exponent: the same for every way to write one value.</summary>
        private (string Digits, BigInteger Exponent) Canonical
        {
            get
            {
                var parts = Written.Split('e', 'E');
                var point = parts[0].IndexOf('.');
                var whole = parts[0].Replace(".", string.Empty).TrimStart('-').TrimStart('0');
                var digits = whole.TrimEnd('0');
                var exponent = (parts.Length > 1 ? BigInteger.Parse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) : 0)
                               - (point < 0 ? 0 : parts[0].Length - point - 1) + whole.Length - digits.Length;
                return digits.Length == 0 ? ("0", 0) : (parts[0][0] == '-' ? "-" + digits : digits, exponent);
            }
        }

        public bool Equals(Number? other) => other is not null && (Written == other.Written || Canonical == other.Canonical);

        public override int GetHashCode() => Canonical.GetHashCode();
    }

    public sealed record List(IReadOnlyList<AnyJson> Items) : AnyJson
    {
        /// <summary>A copy, so the value can't change with the collection it's given.</summary>
        public IReadOnlyList<AnyJson> Items { get; init => field = [.. value]; } = [.. Items];

        public bool Equals(List? other) => other is not null && Items.SequenceEqual(other.Items);

        public override int GetHashCode() => Items.Aggregate(17, (hash, item) => unchecked((hash * 31) + item.GetHashCode()));
    }

    /// <summary>An object, its members in the order they were written.</summary>
    public sealed record Object(IReadOnlyList<Member> Members) : AnyJson
    {
        public IReadOnlyList<Member> Members { get; init => field = [.. value]; } = [.. Members];

        /// <summary>Each member matched with one of the other's, so a repeated member must be repeated there too.</summary>
        public bool Equals(Object? other) => other is not null && Members.Count == other.Members.Count && Members.All(other.Members.ToList().Remove);

        public override int GetHashCode() => Members.Aggregate(19, (hash, member) => unchecked(hash + member.GetHashCode()));
    }

    /// <summary>A name and its value, in an object of any shape.</summary>
    public readonly record struct Member(string Name, AnyJson Value);
}

/// <summary>Reads and writes <see cref="AnyJson"/>. A JSON null is <see cref="AnyJson.Null"/>, so a C# null always means absent.</summary>
public sealed class AnyJsonConverter : JsonConverter<AnyJson>
{
    public override bool HandleNull => true;

    public override AnyJson Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Read(ref reader);

    internal static AnyJson Read(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return new AnyJson.Null();
            case JsonTokenType.True or JsonTokenType.False:
                return new AnyJson.Boolean(reader.GetBoolean());
            case JsonTokenType.String:
                return new AnyJson.Text(reader.GetString()!);
            case JsonTokenType.Number:
                return new AnyJson.Number(Encoding.UTF8.GetString(reader.HasValueSequence ? System.Buffers.BuffersExtensions.ToArray(reader.ValueSequence) : reader.ValueSpan.ToArray()));
            case JsonTokenType.StartArray:
                var items = new List<AnyJson>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    items.Add(Read(ref reader));
                }

                return new AnyJson.List(items);
            case JsonTokenType.StartObject:
                var members = new List<AnyJson.Member>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    var name = reader.GetString()!;
                    reader.Read();
                    members.Add(new AnyJson.Member(name, Read(ref reader)));
                }

                return new AnyJson.Object(members);
            default:
                throw new JsonException($"A value can't start with {reader.TokenType}.");
        }
    }

    public override void Write(Utf8JsonWriter writer, AnyJson value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case AnyJson.Null:
                writer.WriteNullValue();
                break;
            case AnyJson.Boolean boolean:
                writer.WriteBooleanValue(boolean.Value);
                break;
            case AnyJson.Text text:
                writer.WriteStringValue(text.Value);
                break;
            case AnyJson.Number number:
                writer.WriteRawValue(number.Written);
                break;
            case AnyJson.List list:
                writer.WriteStartArray();
                foreach (var item in list.Items)
                {
                    Write(writer, item, options);
                }

                writer.WriteEndArray();
                break;
            case AnyJson.Object obj:
                writer.WriteStartObject();
                foreach (var member in obj.Members)
                {
                    writer.WritePropertyName(member.Name);
                    Write(writer, member.Value, options);
                }

                writer.WriteEndObject();
                break;
        }
    }
}
