using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace Matchmark;

/// <summary>
/// The large public specs (GitHub's, Stripe's), for the tests that read them. Caveat: they are about 430 MB on disk, so
/// they are downloaded (git-pins.json) and not committed, and a plain <c>dotnet test</c> skips them: its pass says nothing
/// about them. MATCHMARK_LARGE_SPECS=1 runs them, and then a spec that isn't downloaded fails.
/// </summary>
internal static class LargeSpecs
{
    private static readonly string Pinned = Path.GetFullPath(Path.Combine(Here(), "..", "git-deps"));

    private static readonly Dictionary<string, string> Paths = new()
    {
        ["github"] = Path.Combine(Pinned, "github-openapi", "descriptions", "api.github.com", "api.github.com.json"),
        ["stripe"] = Path.Combine(Pinned, "stripe-openapi", "openapi", "spec3.json"),
    };

    private static bool Enabled => Environment.GetEnvironmentVariable("MATCHMARK_LARGE_SPECS") is { Length: > 0 };

    /// <summary>Each spec's name, or one case that <see cref="PathOf"/> ignores, so that a skipped run says so.</summary>
    public static IEnumerable<string> Names() => Enabled ? Paths.Keys : ["(not enabled)"];

    /// <summary>The spec's file. Ignores the test when the large specs aren't enabled, and fails it when the file is missing.</summary>
    public static string PathOf(string name)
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

        return path;
    }

    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
