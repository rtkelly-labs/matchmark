using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Xunit;

namespace Matchmark.Specs.Tests;

/// <summary>
/// AnyJson, the one type for a value of any shape: every vendored document comes back as it was read, numbers keep the
/// text they were written as and compare by value, and members keep their order.
/// </summary>
public sealed class AnyJsonTests
{
    private static AnyJson Parse(string json) => AnyJson.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Every_vendored_document_is_written_as_it_was_read()
    {
        var documents = Specs.Files(".", ".json", ".yaml", ".yml").Select(f => (File: f, Json: Documents.ToJson(File.ReadAllText(Specs.PathOf(f)), f).Document)).ToList();

        documents.Should().HaveCountGreaterThan(300).And.OnlyContain(d => d.Json != null);
        foreach (var (file, json) in documents)
        {
            using var oracle = JsonDocument.Parse(json!);
            AnyJson.Parse(json).ToJson().Should().Be(JsonSerializer.Serialize(oracle.RootElement), file);
        }
    }

    [Theory]
    [InlineData("1.50")]
    [InlineData("1.0")]
    [InlineData("-0")]
    [InlineData("1.5E+2")]
    [InlineData("12345678901234567890123456789012345678901234567890")]
    [InlineData("3.14159265358979323846264338327950288419")]
    [InlineData("1e400")]
    public void A_number_keeps_the_text_it_was_written_as(string number) => Parse($"[{number}]").ToJson().Should().Be($"[{number}]");

    [Theory]
    [InlineData("1", "1.0", true)]
    [InlineData("100", "1e2", true)]
    [InlineData("0.015", "15E-3", true)]
    [InlineData("-0", "0.0", true)]
    [InlineData("1e400", "10e399", true)]
    [InlineData("1", "-1", false)]
    [InlineData("10", "1", false)]
    [InlineData("0.1", "0.10000000000000000000000000000000000001", false)]
    public void Numbers_are_equal_by_value_however_they_are_written(string left, string right, bool equal)
    {
        Parse(left).Equals(Parse(right)).Should().Be(equal);
        (Parse(left).GetHashCode() == Parse(right).GetHashCode()).Should().Be(equal);
    }

    [Fact]
    public void A_number_is_a_decimal_when_it_fits_one()
    {
        Parse("12345").Should().BeOfType<AnyJson.Number>().Which.Decimal.Should().Be(12345m);
        Parse("1e400").Should().BeOfType<AnyJson.Number>().Which.Decimal.Should().BeNull();
    }

    [Fact]
    public void Members_keep_their_order_and_equality_ignores_it()
    {
        var value = Parse("""{"b":1,"a":{"d":null,"c":[true,"x"]}}""");

        value.ToJson().Should().Be("""{"b":1,"a":{"d":null,"c":[true,"x"]}}""");
        value.Should().Be(Parse("""{"a":{"c":[true,"x"],"d":null},"b":1.0}"""));
        value.Should().NotBe(Parse("""{"a":{"c":["x",true],"d":null},"b":1}"""), "a list's order counts");
        value.Should().NotBe(Parse("""{"b":1,"a":{"c":[true,"x"]}}"""), "a null member isn't an absent one");
    }

    [Fact]
    public void Objects_that_repeat_a_member_are_equal_only_with_the_same_repeats()
    {
        var repeated = Parse("""{"a":1,"a":1}""");
        var plain = Parse("""{"a":1,"b":2}""");

        repeated.Equals(plain).Should().BeFalse();
        plain.Equals(repeated).Should().BeFalse();
    }

    [Fact]
    public void A_YAML_alias_to_itself_is_a_problem()
        => Documents.ToJson("a: &loop\n- *loop\n", "loop.yaml").Problems.Should().ContainSingle()
            .Which.Message.Should().Be("The document nests too deeply (or an alias refers to itself).");

    [Fact]
    public void A_value_doesn_t_change_with_the_collection_it_was_made_from()
    {
        var items = new List<AnyJson>();
        var members = new List<AnyJson.Member>();
        var (list, made, set) = (new AnyJson.List(items), new AnyJson.Object(members), new AnyJson.Object([]) with { Members = members });

        items.Add(new AnyJson.Null());
        members.Add(new("a", new AnyJson.Null()));

        (list.ToJson(), made.ToJson(), set.ToJson()).Should().Be(("[]", "{}", "{}"));
    }
}
