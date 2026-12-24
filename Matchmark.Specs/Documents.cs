using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using SharpYaml.Serialization;

namespace Matchmark.Specs
{
    /// <summary>
    /// A document as JSON: JSON as it is, YAML by YAML 1.2's core schema (plain <c>true</c>, <c>null</c>, <c>12</c>
    /// and <c>1.5</c> are a boolean, null and numbers; <c>1.0.0</c>, <c>'12'</c> and anything quoted are strings).
    /// </summary>
    public static class Documents
    {
        /// <summary>How deep a document may nest: YAML aliases can refer to themselves.</summary>
        public const int MaxDepth = 257;

        private static readonly Regex Integer = new Regex(@"^[-+]?[0-9]+$", RegexOptions.CultureInvariant);
        private static readonly Regex Octal = new Regex(@"^0o[0-7]+$", RegexOptions.CultureInvariant);
        private static readonly Regex Hexadecimal = new Regex(@"^0x[0-9a-fA-F]+$", RegexOptions.CultureInvariant);
        private static readonly Regex Float = new Regex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$", RegexOptions.CultureInvariant);

        /// <summary>The document at <paramref name="path"/> (its extension says JSON or YAML) as UTF-8 JSON, or the problem saying why not.</summary>
        public static ReadResult<byte[]> ToJson(string text, string path)
        {
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || text.TrimStart().StartsWith("{", StringComparison.Ordinal))
            {
                try
                {
                    using var json = JsonDocument.Parse(text);
                    return json.RootElement.ValueKind == JsonValueKind.Null ? Unreadable($"{path} is empty.") : new ReadResult<byte[]>(Encoding.UTF8.GetBytes(text), []);
                }
                catch (JsonException e) when (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    return Unreadable(e.Message);
                }
                catch (JsonException)
                {
                    // YAML that happens to start with a brace: read as YAML below.
                }
            }

            var stream = new YamlStream();
            try
            {
                stream.Load(new StringReader(text));
            }
            catch (SharpYaml.YamlException e)
            {
                return Unreadable(e.Message);
            }

            if (stream.Documents.Count == 0)
            {
                return Unreadable($"{path} is empty.");
            }

            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                if (!Write(writer, stream.Documents[0].RootNode, 0))
                {
                    return Unreadable("The document nests too deeply (or an alias refers to itself).");
                }
            }

            var read = buffer.ToArray();
            return read.AsSpan().SequenceEqual("null"u8) ? Unreadable($"{path} is null.") : new ReadResult<byte[]>(read, []);
        }

        private static ReadResult<byte[]> Unreadable(string message) => new(null, [new Problem(string.Empty, message)]);

        /// <summary>
        /// Reads JSON as the type it's written in, and builds the document from that; or a problem when it can't be parsed. One
        /// that repeats a member isn't built, since JSON doesn't say which one counts.
        /// </summary>
        public static ReadResult<T> Read<TWritten, T>(ReadOnlySpan<byte> utf8Json, JsonTypeInfo<TWritten> type, Func<TWritten, List<Problem>, T?> build)
            where T : class
        {
            List<Problem> problems;
            TWritten written;
            try
            {
                problems = [.. Repeats(utf8Json)];
                written = JsonSerializer.Deserialize(utf8Json, type)!;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                // InvalidOperationException: a name that isn't Unicode text.
                return new ReadResult<T>(null, [new Problem(string.Empty, e.Message)]);
            }

            var repeats = problems.Count > 0;
            var document = build(written, problems);
            return new ReadResult<T>(repeats ? null : document, problems);
        }

        /// <summary>A problem for each member an object gives twice, which JSON leaves undefined (YAML's reader refuses them itself).</summary>
        public static IReadOnlyList<Problem> Repeats(ReadOnlySpan<byte> utf8Json)
        {
            var problems = new List<Problem>();
            var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = MaxDepth });
            reader.Read();
            Repeats(ref reader, [], problems);
            return problems;
        }

        /// <param name="path">Where the value is. It's made a pointer only for a problem, since most documents have none.</param>
        private static void Repeats(ref Utf8JsonReader reader, List<string> path, List<Problem> problems)
        {
            var depth = path.Count;
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                path.Add(string.Empty);
                for (var i = 0; reader.Read() && reader.TokenType != JsonTokenType.EndArray; i++)
                {
                    path[depth] = i.ToString(CultureInfo.InvariantCulture);
                    Repeats(ref reader, path, problems);
                }

                path.RemoveAt(depth);
            }
            else if (reader.TokenType == JsonTokenType.StartObject)
            {
                path.Add(string.Empty);
                var names = new HashSet<string>(StringComparer.Ordinal);
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    path[depth] = reader.GetString()!;
                    if (!names.Add(path[depth]))
                    {
                        problems.Add(new Problem(path.Aggregate(string.Empty, Pointer.Join), $"'{path[depth]}' is given more than once."));
                    }

                    reader.Read();
                    Repeats(ref reader, path, problems);
                }

                path.RemoveAt(depth);
            }
        }

        /// <summary>Writes a YAML node as JSON; false when it nests too deeply.</summary>
        private static bool Write(Utf8JsonWriter writer, YamlNode node, int depth)
        {
            if (depth >= MaxDepth)
            {
                return false;
            }

            switch (node)
            {
                case YamlMappingNode mapping:
                    writer.WriteStartObject();
                    foreach (var pair in mapping.Children)
                    {
                        writer.WritePropertyName(pair.Key is YamlScalarNode key ? key.Value ?? string.Empty : pair.Key.ToString()!);
                        if (!Write(writer, pair.Value, depth + 1))
                        {
                            return false;
                        }
                    }

                    writer.WriteEndObject();
                    return true;
                case YamlSequenceNode sequence:
                    writer.WriteStartArray();
                    if (!sequence.Children.All(item => Write(writer, item, depth + 1)))
                    {
                        return false;
                    }

                    writer.WriteEndArray();
                    return true;
                case YamlScalarNode scalar:
                    Write(writer, scalar);
                    return true;
                default:
                    writer.WriteNullValue();
                    return true;
            }
        }

        /// <summary>The digits after the prefix (<c>0x</c>), or null when they're more than a decimal holds.</summary>
        private static decimal? Whole(string text, int radix)
            => (decimal?)text.Skip(2).Select(Uri.FromHex).Aggregate((BigInteger?)0, (number, digit) => (number * radix) + digit is { } next && next <= (BigInteger)decimal.MaxValue ? next : null);

        private static void Write(Utf8JsonWriter writer, YamlScalarNode scalar)
        {
            var text = scalar.Value ?? string.Empty;
            if (scalar.Style != SharpYaml.ScalarStyle.Plain || scalar.Tag == "tag:yaml.org,2002:str")
            {
                writer.WriteStringValue(text);
                return;
            }

            switch (text)
            {
                case "" or "~" or "null" or "Null" or "NULL":
                    writer.WriteNullValue();
                    break;
                case "true" or "True" or "TRUE":
                    writer.WriteBooleanValue(true);
                    break;
                case "false" or "False" or "FALSE":
                    writer.WriteBooleanValue(false);
                    break;
                case var _ when Octal.IsMatch(text) && Whole(text, 8) is { } octal:
                    writer.WriteNumberValue(octal);
                    break;
                case var _ when Hexadecimal.IsMatch(text) && Whole(text, 16) is { } hexadecimal:
                    writer.WriteNumberValue(hexadecimal);
                    break;
                case var _ when (Integer.IsMatch(text) || Float.IsMatch(text)) && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var exact):
                    writer.WriteNumberValue(exact);
                    break;
                case var _ when !Integer.IsMatch(text) && Float.IsMatch(text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !double.IsInfinity(number):
                    writer.WriteNumberValue(number);
                    break;
                default:
                    writer.WriteStringValue(text); // JSON has no infinity or NaN (.inf, .nan): kept as the text, as is any other
                    break;
            }
        }
    }

    /// <summary>A problem with a document: where it is (a JSON pointer, <c>/actions/0/target</c>) and what's wrong.</summary>
    public sealed class Problem : IEquatable<Problem>
    {
        public Problem(string pointer, string message)
        {
            Pointer = pointer;
            Message = message;
        }

        public string Pointer { get; }

        public string Message { get; }

        public bool Equals(Problem? other) => other is not null && Pointer == other.Pointer && Message == other.Message;

        public override bool Equals(object? obj) => Equals(obj as Problem);

        public override int GetHashCode() => (Pointer, Message).GetHashCode();

        public override string ToString() => $"{(Pointer.Length == 0 ? "/" : Pointer)}: {Message}";
    }

    /// <summary>A document read: the model when it could be built, and every problem found, which a valid document has none of.</summary>
    public sealed class ReadResult<T>
        where T : class
    {
        public ReadResult(T? document, IReadOnlyList<Problem> problems)
        {
            Document = document;
            Problems = problems;
        }

        public T? Document { get; }

        public IReadOnlyList<Problem> Problems { get; }

        public bool Valid => Document is not null && Problems.Count == 0;
    }

    /// <summary>JSON pointers (RFC 6901): a name escaped (<c>~</c> as <c>~0</c>, <c>/</c> as <c>~1</c>) and joined on.</summary>
    public static class Pointer
    {
        public static string Join(string pointer, string name) => pointer + "/" + Escape(name);

        public static string Join(string pointer, int index) => pointer + "/" + index.ToString(CultureInfo.InvariantCulture);

        public static string Escape(string name) => name.Replace("~", "~0").Replace("/", "~1");

        public static string Unescape(string token) => token.Replace("~1", "/").Replace("~0", "~");
    }

    /// <summary>
    /// The checks a reader makes of an object as written, each a problem at its pointer: members of a type, required
    /// members, and no member the specification doesn't define but an <c>x-</c> extension.
    /// </summary>
    public sealed class Shape
    {
        private readonly List<Problem> _problems;

        public Shape(List<Problem> problems) => _problems = problems;

        public void Add(string pointer, string message) => _problems.Add(new Problem(pointer, message));

        /// <summary>The object at <paramref name="pointer"/>, or null (a problem) when it isn't one.</summary>
        public T? Object<T>(Written<T> written, string pointer, string what)
            where T : SpecObject
        {
            if (written.Value is null)
            {
                Add(pointer, $"{what} must be an object.");
            }

            return written.Value;
        }

        /// <summary>A string member; a problem when it's required and missing, or isn't a string.</summary>
        public string? String(Written<string> written, string field, string pointer, bool required = false)
        {
            if (written.IsPresent && written.Value is null)
            {
                Add(Pointer.Join(pointer, field), $"'{field}' must be a string.");
            }
            else if (!written.IsPresent && required)
            {
                Add(pointer, $"'{field}' is required.");
            }

            return written.Value;
        }

        /// <summary>A boolean member; false when it's absent, and a problem when it isn't one.</summary>
        public bool Boolean(Written<AnyJson.Boolean> written, string field, string pointer)
        {
            if (written.IsPresent && written.Value is null)
            {
                Add(Pointer.Join(pointer, field), $"'{field}' must be true or false.");
            }

            return written.Value?.Value ?? false;
        }

        /// <summary>A problem for each member that's neither one of <paramref name="allowed"/> nor an <c>x-</c> extension.</summary>
        public void Only(SpecObject written, string pointer, string what, params string[] allowed)
            => Refuse(written.Names.Where(n => !n.StartsWith("x-", StringComparison.Ordinal)), pointer, what, allowed);

        /// <summary>A problem for each member that isn't one of <paramref name="allowed"/>: an object that takes no extensions.</summary>
        public void Exactly(SpecObject written, string pointer, string what, params string[] allowed) => Refuse(written.Names, pointer, what, allowed);

        private void Refuse(IEnumerable<string> names, string pointer, string what, string[] allowed)
        {
            foreach (var name in names.Where(n => Array.IndexOf(allowed, n) < 0))
            {
                Add(Pointer.Join(pointer, name), $"{what} has no field '{name}'.");
            }
        }

        /// <summary>A problem for each item that repeats an earlier one.</summary>
        public void Unique<T>(WrittenList<T> list, string pointer, string field)
            where T : notnull
        {
            foreach (var (index, first) in list.Repeats)
            {
                Add(Pointer.Join(pointer, index), $"'{field}' repeats item {first}: each must be unique.");
            }
        }
    }
}
