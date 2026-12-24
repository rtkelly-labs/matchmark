using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Matchmark.Specs.Arazzo;
using Xunit;

namespace Matchmark.Specs.Tests;

/// <summary>
/// The Arazzo reader against the specification (specs/arazzo): every 1.1 pass fixture reads with no problem and every
/// fail fixture with one, as the official schema judges them; every example document and every example in the texts
/// reads; and on every mutation of every valid document, the reader and the official schema agree.
/// </summary>
public sealed class ArazzoTests
{
    public static IEnumerable<TheoryDataRow<string, bool>> Fixtures()
        => Specs.Files("arazzo/tests", ".yaml").Select(f => new TheoryDataRow<string, bool>(f, f.Contains("/pass/", StringComparison.Ordinal)) { Label = f });

    /// <summary>Every Arazzo document among the examples (they sit beside the OpenAPI and AsyncAPI documents they use).</summary>
    public static TheoryData<string> Examples() => [.. Specs.Files("arazzo/examples", ".yaml", ".yml", ".json").Where(f => Specs.Declared(Specs.Load(f)).Arazzo.Kind is not (JsonValueKind.Undefined or JsonValueKind.Null))];

    public static IEnumerable<TheoryDataRow<string, int, string>> TextExamples()
        => Specs.Files("arazzo/text", ".md").SelectMany(f => Specs.Examples(File.ReadAllText(Specs.PathOf(f)))
            .Where(e => e.TrimStart().StartsWith("arazzo:", StringComparison.Ordinal) && e.Contains("\nworkflows:", StringComparison.Ordinal))
            .Select((e, i) => new TheoryDataRow<string, int, string>(f, i, e) { Label = $"example {i} in {f}" }));

    /// <summary>The document's version's official schema.</summary>
    private static Json.Schema.JsonSchema Schema(AnyJson document)
        => Specs.Schema(Specs.Load(Specs.Declared(document).Arazzo.Value?.StartsWith("1.0", StringComparison.Ordinal) == true ? "arazzo/schemas/1.0.json" : "arazzo/schemas/1.1.yaml"));

    private static ReadResult<ArazzoDocument> Read(AnyJson document) => ArazzoReader.Read(Encoding.UTF8.GetBytes(document.ToJson()));

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Each_fixture_is_read_as_the_specification_says(string relative, bool valid)
    {
        var result = Read(Specs.Load(relative));

        if (valid)
        {
            result.Problems.Select(p => p.ToString()).Should().BeEmpty();
            result.Document.Should().NotBeNull();
        }
        else
        {
            result.Problems.Should().NotBeEmpty("the fixture is one the specification says is invalid");
        }
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void The_official_schema_agrees_with_each_fixture(string relative, bool valid)
    {
        var document = Specs.Load(relative);
        if (Specs.Declared(document).Arazzo.Kind is JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.Array or JsonValueKind.Object)
        {
            valid.Should().BeFalse();
            return;
        }

        Schema(document).Allows(document).Should().Be(valid);
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Each_example_reads(string relative)
        => Read(Specs.Load(relative)).Problems.Select(p => p.ToString()).Should().BeEmpty();

    /// <summary>
    /// The texts' examples the official schema rejects, which the reader must reject too: 1.1.0's complete example gives two
    /// AsyncAPI steps an operationPath, which the 1.1 schema allows only as operationId or channelPath (an upstream finding).
    /// </summary>
    private static readonly (string Text, int Index)[] InvalidInTheirText = [("arazzo/text/1.1.0.md", 0)];

    [Theory]
    [MemberData(nameof(TextExamples))]
    public void Each_example_in_the_specification_s_text_reads_as_its_schema_judges_it(string text, int index, string example)
    {
        var document = Specs.Load(example, $"{text}#{index}.yaml");
        var schemaValid = Schema(document).Allows(document);
        var problems = Read(document).Problems;

        schemaValid.Should().Be(!InvalidInTheirText.Contains((text, index)), "the pinned list names the examples the schema rejects");
        (problems.Count == 0).Should().Be(schemaValid, string.Join("; ", problems));
    }

    /// <summary>The valid documents mutated: the pass fixtures, the examples, and the texts' examples.</summary>
    public static TheoryData<string> ValidDocuments()
        => [.. Fixtures().Where(f => f.Data.Item2).Select(f => f.Data.Item1).Concat(Examples().Select(e => e.Data))];

    [Theory]
    [MemberData(nameof(ValidDocuments))]
    public void On_every_mutation_the_reader_and_the_official_schema_agree(string relative)
    {
        var document = Specs.Load(relative);

        var disagreements = Mutations.Disagreements(document, d => Read(d).Problems, Schema(document));
        disagreements.Should().BeEmpty(string.Join("\n", disagreements));
    }

    private const string Typed = """
        arazzo: 1.1.0
        info: { title: Orders, version: '1' }
        sourceDescriptions: [{ name: shop, url: ./shop.yaml, type: openapi }]
        workflows:
        - workflowId: buy
          inputs: { type: object, properties: { sku: { type: string, maxLength: 8.0 } } }
          x-owner: { team: checkout }
          steps:
          - stepId: order
            operationId: createOrder
            timeout: 1500
            parameters:
            - { name: trace, in: header, value: 1.50 }
            - { name: page, in: query, value: { context: $response.body, selector: $.next, type: jsonpath } }
            - { reference: $components.parameters.tenant, value: acme }
            requestBody:
              contentType: application/json
              payload: { z: 1, a: [null, true] }
            successCriteria: [{ condition: $.id, context: $response.body, type: { type: jsonpath, version: rfc9535 } }]
            onFailure: [{ name: again, type: retry, retryAfter: 0.5, retryLimit: 3 }]
            outputs: { id: $response.body#/id }
        components:
          parameters: { tenant: { name: tenant, in: header, value: none } }
        """;

    [Fact]
    public void A_document_reads_into_the_types_of_its_parts()
    {
        var read = ArazzoReader.Read(Typed, "typed.yaml");

        read.Problems.Should().BeEmpty();
        var workflow = read.Document!.Workflows.Should().ContainSingle().Subject;
        workflow.Extensions.Should().ContainSingle().Which.Should().Be(new AnyJson.Member("x-owner", new AnyJson.Object([new("team", new AnyJson.Text("checkout"))])));
        workflow.Inputs.Value!.Properties.Entries.Should().ContainSingle().Which.Value.Value!.MaxLength.Value!.Decimal.Should().Be(8);
        var step = workflow.Steps.Should().ContainSingle().Subject;
        (step.Kind, step.Target, step.Timeout).Should().Be((StepKind.Operation, new ArazzoTarget.OperationId("createOrder"), 1500m));
        step.Parameters.Should().Equal(
            new ArazzoParameter.Given("trace", "header", new ArazzoValue.Literal(new AnyJson.Number("1.50"))),
            new ArazzoParameter.Given("page", "query", new ArazzoValue.Selected("$response.body", "$.next", new ArazzoExpressionType("jsonpath", null))),
            new ArazzoParameter.Reused("$components.parameters.tenant", new AnyJson.Text("acme")));
        step.RequestBody!.Payload!.ToJson().Should().Be("""{"z":1,"a":[null,true]}""");
        step.SuccessCriteria.Should().Equal(new ArazzoCriterion("$.id", "$response.body", new ArazzoExpressionType("jsonpath", "rfc9535")));
        step.OnFailure.Should().ContainSingle().Which.Should().BeOfType<ArazzoAction.Given>().Which.Should().Match<ArazzoAction.Given>(a => a.RetryAfter == 0.5m && a.RetryLimit == 3);
        step.Outputs.Should().ContainKey("id").WhoseValue.Should().Be(new ArazzoValue.Literal(new AnyJson.Text("$response.body#/id")));
        read.Document.Components.Parameters.Should().ContainKey("tenant");
    }

    [Theory]
    [InlineData("timeout: 1500", "timeout: 1.5", "/workflows/0/steps/0/timeout: 'timeout' must be an integer.")]
    [InlineData("maxLength: 8.0", "maxLength: 8.5", "/workflows/0/inputs/properties/sku/maxLength: 'maxLength' must be a non-negative integer.")]
    [InlineData("inputs: { ", "inputs: { dependentRequired: { a: [b, b] }, ", "/workflows/0/inputs/dependentRequired: 'dependentRequired' must be an object of lists of distinct strings.")]
    [InlineData("x-owner:", "owner:", "/workflows/0/owner: A Workflow Object has no field 'owner'.")]
    [InlineData("operationId: createOrder", "operationId: null", "/workflows/0/steps/0/operationId: 'operationId' must be a string.")]
    [InlineData("operationId: createOrder", "", "/workflows/0/steps/0: A step needs 'operationId' or 'operationPath'.")]
    [InlineData("arazzo: 1.1.0", "arazzo: 1.10", "/arazzo: 'arazzo' must be a string.")]
    [InlineData("info:", "info: [", "/: (Lin: ")] // Text that isn't YAML is a problem too, not an exception.
    public void A_mistake_is_reported_where_it_is(string written, string mistake, string problem)
    {
        Typed.Should().Contain(written);

        ArazzoReader.Read(Typed.Replace(written, mistake), "typed.yaml").Problems[0].ToString().Should().StartWith(problem);
    }

    [Fact]
    public void A_member_given_twice_is_a_problem_and_the_document_is_not_built()
    {
        var once = Specs.Load(Typed, "typed.yaml").ToJson();
        var twice = once.Replace("\"stepId\":\"order\"", "\"stepId\":\"order\",\"stepId\":\"other\"");

        ArazzoReader.Read(once, "typed.json").Valid.Should().BeTrue();
        var read = ArazzoReader.Read(twice, "typed.json");
        read.Document.Should().BeNull();
        read.Problems.Should().ContainSingle().Which.ToString().Should().Be("/workflows/0/steps/0/stepId: 'stepId' is given more than once.");
    }

    [Fact]
    public void Unknown_members_are_reported_in_the_order_they_are_written()
        => ArazzoReader.Read(Typed.Replace("stepId: order", "zebra: 1\n    stepId: order\n    apple: 2"), "typed.yaml").Problems.Select(p => p.Pointer)
            .Should().Equal("/workflows/0/steps/0/zebra", "/workflows/0/steps/0/apple");

    [Theory]
    [InlineData("{", "/")]
    [InlineData("", "/")]
    [InlineData("""{ "arazzo": "1.1.0" } trailing""", "/")]
    [InlineData("""{ "\ud800": 1 }""", "/")] // Half of a surrogate pair isn't text.
    public void JSON_that_can_t_be_parsed_is_a_problem(string json, string at)
    {
        var read = ArazzoReader.Read(Encoding.UTF8.GetBytes(json));

        read.Document.Should().BeNull();
        read.Problems.Should().ContainSingle().Which.ToString().Should().StartWith(at + ": ");
    }

    [Theory]
    [InlineData("operationId: createOrder", typeof(ArazzoTarget.OperationId))]
    [InlineData("operationPath: createOrder", typeof(ArazzoTarget.OperationPath))]
    [InlineData("{ action: send, operationId: createOrder }", typeof(ArazzoTarget.OperationId))]
    [InlineData("{ action: send, channelPath: createOrder }", typeof(ArazzoTarget.ChannelPath))]
    [InlineData("workflowId: createOrder", typeof(ArazzoTarget.WorkflowId))]
    public void A_step_says_which_member_named_its_target(string members, Type target)
    {
        var step = Read($"{{ stepId: order, {members.Trim('{', '}')} }}");

        step.Target.Should().BeOfType(target);
        step.Target.Name.Should().Be("createOrder");

        static ArazzoStep Read(string step) => ArazzoReader.Read(Minimal(step), "target.yaml").Document!.Workflows[0].Steps[0];
    }

    private static string Minimal(string step) => $$"""
        arazzo: 1.1.0
        info: { title: Orders, version: '1' }
        sourceDescriptions: [{ name: shop, url: ./shop.yaml, type: openapi }]
        workflows: [{ workflowId: buy, steps: [{{step}}] }]
        """;

    [Fact]
    public void What_the_schema_leaves_unchecked_is_kept_as_it_was_written()
    {
        var read = ArazzoReader.Read(Minimal("""
            { stepId: order, operationId: createOrder, outputs: { order/id: { any: 1 }, id: $response.body#/id },
              onSuccess: [{ name: next, type: goto, workflowId: ship, parameters: [42, { name: a, value: 1, more: 2 }, { name: b, value: 2 }] }] }
            """), "unchecked.yaml");

        read.Problems.Should().BeEmpty();
        var step = read.Document!.Workflows[0].Steps[0];
        step.Outputs["order/id"].Should().Be(new ArazzoValue.Literal(AnyJson.Parse("""{"any":1}"""u8)));
        step.Outputs.Should().ContainKey("id");
        step.OnSuccess.Should().ContainSingle().Which.Should().BeOfType<ArazzoAction.Given>().Which.Parameters.Should().Equal(
            new ArazzoParameter.Unchecked(new AnyJson.Number("42")),
            new ArazzoParameter.Unchecked(AnyJson.Parse("""{"name":"a","value":1,"more":2}"""u8)),
            new ArazzoParameter.Given("b", null, new ArazzoValue.Literal(new AnyJson.Number("2"))));
    }

    [Fact]
    public void Every_kind_of_document_is_examined()
    {
        Fixtures().Should().HaveCountGreaterThan(70);
        Examples().Should().HaveCountGreaterThanOrEqualTo(6);
        ValidDocuments().Sum(d => Mutations.Of(Specs.Load(d.Data)).Count()).Should().BeGreaterThan(5000);
    }
}
