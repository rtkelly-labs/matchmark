using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;

namespace Matchmark.Generator.Tests;

/// <summary>
/// Large public specs (GitHub's, Stripe's), for scale: the share of operations generated, a number that should only rise,
/// and that what is generated compiles. Caveat: they are about 430 MB on disk, so they are downloaded (git-pins.json) and
/// not committed, and a plain <c>dotnet test</c> skips them: its pass says nothing about them. MATCHMARK_LARGE_SPECS=1 runs
/// them, and then a spec that isn't downloaded fails.
/// </summary>
[TestFixture]
public sealed partial class LargeSpecTests
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("MATCHMARK_LARGE_SPECS") is { Length: > 0 };

    private static readonly string Pinned = Path.GetFullPath(Path.Combine(Here(), "..", "git-deps"));

    private static readonly Dictionary<string, string> Paths = new()
    {
        ["github"] = Path.Combine(Pinned, "github-openapi", "descriptions", "api.github.com", "api.github.com.json"),
        ["stripe"] = Path.Combine(Pinned, "stripe-openapi", "openapi", "spec3.json"),
    };

    /// <summary>The lowest share of each spec that may be generated, in percent: raise it when the share rises.</summary>
    private static readonly Dictionary<string, double> Floors = new() { ["github"] = 98.7, ["stripe"] = 99.8 };

    private static IEnumerable<string> Specs() => Enabled ? Paths.Keys : ["(not enabled)"];

    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    [TestCaseSource(nameof(Specs))]
    public void Each_large_spec_generates_code_that_compiles(string name)
    {
        if (!Enabled)
        {
            Assert.Ignore("The large specs were not tested. Restore git-pins.json and set MATCHMARK_LARGE_SPECS=1 (AGENTS.md: Checks).");
        }

        var path = Paths[name];
        if (!File.Exists(path))
        {
            Assert.Fail($"{path} is not downloaded. Restore git-pins.json first (AGENTS.md: Checks).");
        }

        var text = File.ReadAllText(path);
        var operations = (JsonNode.Parse(text)!["paths"] as JsonObject ?? []).Sum(p => (p.Value as JsonObject ?? []).Count(m => m.Key is "get" or "put" or "post" or "delete" or "patch"));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(Resultful.Unit).Assembly.Location).Append(typeof(OneOf.OneOf<>).Assembly.Location).Distinct()
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Large", [], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create([new OpenApiSourceGenerator().AsSourceGenerator()], [new Text(path, text)], optionsProvider: new Options());

        driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics);

        var skipped = diagnostics.Select(d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .Select(m => SkippedOperation().Match(m)).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().Count();
        var errors = generated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        var line = $"{name}: {operations} operations, {operations - skipped} generated ({100.0 * (operations - skipped) / operations:0.#}%), {errors.Count} compile errors";
        TestContext.Out.WriteLine(line);
        File.AppendAllText(Path.Combine(TestContext.CurrentContext.WorkDirectory, "large-ledger.txt"), line + Environment.NewLine);
        // Every compile error by file and code, with one example each, so a regression shows its kind at once.
        File.WriteAllLines(Path.Combine(TestContext.CurrentContext.WorkDirectory, $"large-errors-{name}.txt"),
            errors.GroupBy(e => $"{Path.GetFileName(e.Location.SourceTree?.FilePath)} {e.Id}").OrderByDescending(g => g.Count())
                .Select(g => $"{g.Count(),5} {g.Key}: {g.First().GetMessage(System.Globalization.CultureInfo.InvariantCulture)} at {g.First().Location.GetLineSpan().StartLinePosition}"));

        diagnostics.Should().NotContain(d => d.Id == "CS8785", "the generator doesn't fail");
        errors.Select(e => e.ToString()).Take(20).Should().BeEmpty();
        if (Floors.TryGetValue(name, out var floor))
        {
            (100.0 * (operations - skipped) / operations).Should().BeGreaterThanOrEqualTo(floor, "the share generated only rises");
        }
    }

    [GeneratedRegex(@"^Operation '([^']+)'.* was skipped")]
    private static partial Regex SkippedOperation();

    private sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Options : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _spec = new Values(new Dictionary<string, string>
        {
            ["build_metadata.AdditionalFiles.Matchmark"] = "true",
            ["build_metadata.AdditionalFiles.MatchmarkApiName"] = "Large",
            ["build_metadata.AdditionalFiles.MatchmarkNamespace"] = "Large.Api",
            ["build_metadata.AdditionalFiles.MatchmarkParts"] = "Contract,Server",
        });

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Values([]);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _spec;

        private sealed class Values(Dictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
        }
    }
}
