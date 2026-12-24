using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Matchmark.Specs
{
    /// <summary>
    /// TEMPORARY (docs/reference/json.md): the one place where code that still works on System.Text.Json.Nodes meets the
    /// typed readers. It's compiled into each project not converted yet, internal to it; converting the last one deletes it.
    /// </summary>
    internal static class JsonNodeBoundary
    {
        private static readonly JsonDocumentOptions Deep = new JsonDocumentOptions { MaxDepth = 257 };

        /// <summary>The document at <paramref name="path"/> as a JSON tree, or an exception saying why not.</summary>
        public static JsonNode Load(string text, string path)
        {
            var json = Documents.ToJson(text, path);
            return json.Document is null
                ? throw new InvalidOperationException(json.Problems[0].Message)
                : JsonNode.Parse(json.Document, documentOptions: Deep)!;
        }

        /// <summary>Whether an embedded JSON Schema is well formed.</summary>
        public static void Check(NodeShape shape, JsonNode? node, string pointer, SchemaDialect dialect, int depth = 0)
        {
            var problems = new List<Problem>();
            JsonSchemaShape.Check(new Shape(problems), JsonSchema.Read(Encoding.UTF8.GetBytes(node?.ToJsonString() ?? "null")), pointer, dialect, depth);
            foreach (var problem in problems)
            {
                shape.Add(problem.Pointer, problem.Message);
            }
        }
    }

    /// <summary>
    /// The checks a reader makes of an object, each a problem at its pointer: fields of a type, required fields, and no
    /// field the specification doesn't define but an <c>x-</c> extension.
    /// </summary>
    internal sealed class NodeShape
    {
        private readonly List<Problem> _problems;

        public NodeShape(List<Problem> problems) => _problems = problems;

        public void Add(string pointer, string message) => _problems.Add(new Problem(pointer, message));

        /// <summary>The object at <paramref name="pointer"/>, or null (a problem) when it isn't one.</summary>
        public JsonObject? Object(JsonNode? node, string pointer, string what)
        {
            if (node is JsonObject obj)
            {
                return obj;
            }

            Add(pointer, $"{what} must be an object.");
            return null;
        }

        /// <summary>A string field; a problem when it's required and missing, or isn't a string.</summary>
        public string? String(JsonObject obj, string field, string pointer, bool required = false)
        {
            if (!obj.TryGetPropertyValue(field, out var value))
            {
                if (required)
                {
                    Add(pointer, $"'{field}' is required.");
                }

                return null;
            }

            if (value is JsonValue v && v.GetValueKind() == JsonValueKind.String)
            {
                return v.GetValue<string>();
            }

            Add(Pointer.Join(pointer, field), $"'{field}' must be a string.");
            return null;
        }

        /// <summary>A boolean field, or the default.</summary>
        public bool Boolean(JsonObject obj, string field, string pointer, bool fallback = false)
        {
            if (!obj.TryGetPropertyValue(field, out var value))
            {
                return fallback;
            }

            if (value is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
            {
                return v.GetValue<bool>();
            }

            Add(Pointer.Join(pointer, field), $"'{field}' must be true or false.");
            return fallback;
        }

        /// <summary>A problem for each field that's neither one of <paramref name="allowed"/> nor an <c>x-</c> extension.</summary>
        public void Only(JsonObject obj, string pointer, string what, params string[] allowed)
        {
            foreach (var field in obj.Select(p => p.Key).Where(k => !k.StartsWith("x-", StringComparison.Ordinal) && System.Array.IndexOf(allowed, k) < 0))
            {
                Add(Pointer.Join(pointer, field), $"{what} has no field '{field}'.");
            }
        }

        /// <summary>A problem for each field that isn't one of <paramref name="allowed"/>: an object that takes no extensions.</summary>
        public void Exactly(JsonObject obj, string pointer, string what, params string[] allowed)
        {
            foreach (var field in obj.Select(p => p.Key).Where(k => System.Array.IndexOf(allowed, k) < 0))
            {
                Add(Pointer.Join(pointer, field), $"{what} has no field '{field}'.");
            }
        }

        /// <summary>An array field; a problem when it's there and isn't one.</summary>
        public JsonArray? Array(JsonObject obj, string field, string pointer)
        {
            if (!obj.TryGetPropertyValue(field, out var value))
            {
                return null;
            }

            if (value is JsonArray array)
            {
                return array;
            }

            Add(Pointer.Join(pointer, field), $"'{field}' must be an array.");
            return null;
        }

        /// <summary>A problem for each item that repeats an earlier one.</summary>
        public void Unique(JsonArray array, string pointer, string field)
        {
            for (var i = 1; i < array.Count; i++)
            {
                for (var j = 0; j < i; j++)
                {
                    if (JsonNode.DeepEquals(array[i], array[j]))
                    {
                        Add(Pointer.Join(pointer, i), $"'{field}' repeats item {j}: each must be unique.");
                        break;
                    }
                }
            }
        }

        /// <summary>The extensions: every field that starts with <c>x-</c>.</summary>
        public static IReadOnlyDictionary<string, JsonNode?> Extensions(JsonObject obj)
            => obj.Where(p => p.Key.StartsWith("x-", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
    }
}
