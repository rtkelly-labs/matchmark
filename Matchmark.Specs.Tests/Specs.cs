using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Matchmark.Specs.Tests;

/// <summary>Where the vendored specifications are, and the documents in them.</summary>
internal static partial class Specs
{
    public static readonly string Root = Path.GetFullPath(Path.Combine(Here(), "..", "specs"));

    public static string PathOf(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>Every file under a vendored folder with one of the extensions, relative to specs/, in a stable order.</summary>
    public static IEnumerable<string> Files(string folder, params string[] extensions)
        => Directory.GetFiles(PathOf(folder), "*", SearchOption.AllDirectories)
            .Where(f => extensions.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            .Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

    [GeneratedRegex(@"```(?:yaml|yml|json)\n(?<body>.*?)\n```", RegexOptions.Singleline)]
    private static partial Regex CodeBlock();

    /// <summary>The fenced YAML and JSON examples in a specification's text, in order.</summary>
    public static IEnumerable<string> Examples(string text) => CodeBlock().Matches(text.Replace("\r\n", "\n")).Select(m => m.Groups["body"].Value);

    public static AnyJson Load(string relative) => Load(File.ReadAllText(PathOf(relative)), relative);

    public static AnyJson Load(string text, string path)
    {
        var json = Documents.ToJson(text, path);
        return AnyJson.Parse(json.Document ?? throw new InvalidOperationException($"{path}: {json.Problems[0]}"));
    }

    /// <summary>The value of the member another document has too, or null when this isn't an object or has none.</summary>
    public static AnyJson? Member(AnyJson document, string name)
        => (document as AnyJson.Object)?.Members.Where(m => m.Name == name).Select(m => m.Value).FirstOrDefault();

    /// <summary>The specification version a document declares (<c>arazzo: 1.1.0</c>), when it's a string.</summary>
    public static string? Version(AnyJson document, string format) => (Member(document, format) as AnyJson.Text)?.Value;

    /// <summary>What a document says it is.</summary>
    public static Declared Declared(AnyJson document) => JsonSerializer.Deserialize(document.ToJson(), DeclaredContext.Default.WrittenDeclared).Value ?? new Declared(default, default, default);

    /// <summary>An official schema (JsonSchema.Net), the oracle a reader is compared with.</summary>
    public static Json.Schema.JsonSchema Schema(AnyJson schema) => Json.Schema.JsonSchema.FromText(schema.ToJson());

    public static bool Allows(this Json.Schema.JsonSchema schema, AnyJson document)
        => schema.Evaluate(JsonSerializer.SerializeToNode(document), new Json.Schema.EvaluationOptions { OutputFormat = Json.Schema.OutputFormat.Flag }).IsValid;

    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}

/// <summary>The member that gives each format's version (<c>arazzo: 1.1.0</c>): a document has the one of its own.</summary>
internal sealed record Declared(Written<string> Arazzo, Written<string> Overlay, Written<string> Asyncapi) : SpecObject;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, MaxDepth = Documents.MaxDepth, Converters = [typeof(Reads<string>), typeof(Reads<Declared>)])]
[JsonSerializable(typeof(Written<Declared>))]
[JsonSerializable(typeof(Declared))]
internal sealed partial class DeclaredContext : JsonSerializerContext;
