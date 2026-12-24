using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Xunit;

namespace Matchmark.Specs.Tests;

/// <summary>
/// Matchmark's own YAML reading (Documents.ToJson) against Microsoft.OpenApi's, the one the readers used before (Q56), over
/// every YAML file vendored in specs/: the same JSON, or the difference named. Two differences are Microsoft.OpenApi's
/// and kept as YAML 1.2 says: a null it writes as a sentinel string, and an empty value (<c>components:</c>) it reads as
/// an empty string, which YAML reads as null.
/// </summary>
public sealed class YamlTests
{
    public static TheoryData<string> Yaml() => [.. Specs.Files(".", ".yaml", ".yml")];

    [Theory]
    [MemberData(nameof(Yaml))]
    public void Matchmark_reads_YAML_as_Microsoft_OpenApi_does(string relative)
    {
        var text = File.ReadAllText(Specs.PathOf(relative));
        var stream = new SharpYaml.Serialization.YamlStream();
        stream.Load(new StringReader(text));
        var theirs = Microsoft.OpenApi.YamlReader.YamlConverter.ToJsonNode(stream.Documents[0]);

        var ours = Specs.Load(text, relative);

        Difference(ours, Normal(JsonSerializer.Serialize(theirs)), string.Empty).Should().BeNull(relative);
    }

    [Fact]
    public void Every_vendored_YAML_file_is_examined() => Yaml().Should().HaveCountGreaterThan(200);

    /// <summary>Whole numbers in other bases, and those too large for a decimal: text, as a large number in base 10 is.</summary>
    [Theory]
    [InlineData("0x1F", "31")]
    [InlineData("0o17", "15")]
    [InlineData("0xFFFFFFFFFFFFFFFF", "18446744073709551615")]
    [InlineData("0o1777777777777777777777", "18446744073709551615")]
    [InlineData("0xFFFFFFFFFFFFFFFFFFFFFFFF", "79228162514264337593543950335")]
    [InlineData("0x1000000000000000000000000", "\"0x1000000000000000000000000\"")]
    [InlineData("0o10000000000000000000000000000000000", "\"0o10000000000000000000000000000000000\"")]
    [InlineData("79228162514264337593543950336", "\"79228162514264337593543950336\"")]
    public void A_whole_number_in_any_base_is_read_exactly(string yaml, string json) => Specs.Load(yaml, "number.yaml").ToJson().Should().Be(json);

    /// <summary>
    /// Microsoft.OpenApi writes a YAML null as a sentinel string ("openapi-json-null-sentinel-value-..."); it's read back as
    /// the null it stands for.
    /// </summary>
    private static AnyJson Normal(string json)
        => AnyJson.Parse(Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(json, "\"openapi-json-null-sentinel-value-[0-9A-F-]+\"", "null")));

    /// <summary>The first place two documents differ, as a JSON pointer and both values, or null when they don't.</summary>
    private static string? Difference(AnyJson? ours, AnyJson? theirs, string pointer)
    {
        switch (ours, theirs)
        {
            case (AnyJson.Object { Members: var a } left, AnyJson.Object { Members: var b } right):
                return a.Select(m => m.Name).Union(b.Select(m => m.Name))
                           .Select(name => Difference(Specs.Member(left, name), Specs.Member(right, name), Pointer.Join(pointer, name))).FirstOrDefault(d => d is not null)
                       ?? (a.Count == b.Count ? null : $"{pointer}: {a.Count} fields, theirs {b.Count}");
            case (AnyJson.List { Items: var a }, AnyJson.List { Items: var b }):
                return Enumerable.Range(0, Math.Max(a.Count, b.Count))
                    .Select(i => Difference(a.ElementAtOrDefault(i), b.ElementAtOrDefault(i), Pointer.Join(pointer, i))).FirstOrDefault(d => d is not null);
            case (AnyJson.Null, AnyJson.Text { Value: "" }):
                return null; // An empty value: null in YAML 1.2, an empty string to Microsoft.OpenApi.
            default:
                return ours == theirs ? null : $"{pointer}: ours {ours?.ToJson() ?? "nothing"}, theirs {theirs?.ToJson() ?? "nothing"}";
        }
    }
}
