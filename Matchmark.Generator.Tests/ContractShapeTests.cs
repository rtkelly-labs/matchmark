using AwesomeAssertions;
using Xunit;

namespace Matchmark.Generator.Tests;

/// <summary>
/// The handlers, responses, client and fake as pure functions of a shape (docs/reference/model.md, its shape in the
/// pipeline): emitted from a hand-built <see cref="ContractShape"/> with no spec and no Roslyn.
/// </summary>
public sealed class ContractShapeTests
{
    private static readonly OutcomeStyle Plain = new(true, false, "Shelter.Api", false);
    private static readonly OutcomeStyle Resultful = new(false, false, "Shelter.Api", false);

    private static ContractShape Shelter(OutcomeStyle style, string part = "") => new("Shelter", "Shelter.Api", part, style, false, new[]
    {
        new OperationShape(
            "getPet",
            "GET",
            "/pets/{petId}",
            "pets",
            new[]
            {
                new ParameterShape("Route", "petId", "int", true, EquatableArray<ConstraintShape>.Empty, "petId", false, false, false, false, null),
            }.ToEquatable(),
            null,
            new[]
            {
                new OutcomeShape(200, null, "Pet", "application/json", true, false, false, null, "Pet"),
                new OutcomeShape(404, null, null, null, false, false, false, null),
            }.ToEquatable(),
            EquatableArray<string>.Empty,
            new[] { "X-Request-Id" }.ToEquatable()),
    }.ToEquatable());

    private static Dictionary<string, string> Files(ContractShape shape) => Emitter.EmitContract(shape).ToDictionary(f => f.Name, f => f.Text);

    [Fact]
    public void A_contract_is_emitted_from_a_hand_built_shape_alone()
    {
        var files = Files(Shelter(Plain));

        files.Keys.Should().BeEquivalentTo("Responses", "Handlers", "Client");
        files["Handlers"].Should().Contain("public interface IPetsHandlers")
            .And.Contain("Task<Result<Pet, GetPetError>> GetPet(int petId, CancellationToken cancellationToken);")
            .And.Contain("public sealed class ValidatingPetsHandlers : IPetsHandlers")
            .And.Contain("public static void SetXRequestId(string value) => Set(\"X-Request-Id\", value);");
        files["Responses"].Should().Contain("GetPetError").And.Contain("NotFound");
        files["Client"].Should().Contain("ShelterClient").And.Contain("/pets/");
    }

    [Fact]
    public void How_outcomes_are_written_is_in_the_shape()
    {
        Files(Shelter(Resultful))["Handlers"].Should().Contain("using Resultful;");
        Files(Shelter(Plain))["Handlers"].Should().NotContain("using Resultful;");
    }

    [Fact]
    public void A_nested_contract_s_files_start_with_its_part()
        => Files(Shelter(Plain, "Webhooks.")).Keys.Should().NotBeEmpty().And.OnlyContain(name => name.StartsWith("Webhooks.", StringComparison.Ordinal));

    [Fact]
    public void A_fake_is_emitted_from_a_contract_and_its_samples()
    {
        FakeShape Fake(string name) => new(Shelter(Plain), new[] { new SampleShape("getPet", 200, $$"""{"name":"{{name}}"}""") }.ToEquatable());

        var file = Emitter.EmitContractFake(Fake("Rex"));
        file.Name.Should().Be("Fake");
        file.Text.Should().Contain("public sealed class ShelterFake : IPetsHandlers").And.Contain("[\"getPet\"] = [\"petId\"],").And.Contain("Rex");
        Fake("Rex").Should().Be(Fake("Rex")).And.NotBe(Fake("Tom"));
        Emitter.EmitContractFake(Fake("Tom")).Should().NotBe(file, "the sample is what it answers");
    }

    [Fact]
    public void Equal_contracts_compare_equal_and_emit_the_same_files()
    {
        Shelter(Plain).Should().Be(Shelter(Plain)).And.NotBe(Shelter(Resultful));
        Shelter(Plain).GetHashCode().Should().Be(Shelter(Plain).GetHashCode());
        Emitter.EmitContract(Shelter(Plain)).Should().Equal(Emitter.EmitContract(Shelter(Plain)));
    }

    [Fact]
    public void A_diagnostic_is_equal_to_another_with_the_same_message()
    {
        DiagnosticInfo Info(string argument) => new(Diagnostics.UnreadableArazzo, "/specs/t.yaml", new[] { "t.arazzo.yaml", argument }.ToEquatable());

        Info("empty").Should().Be(Info("empty")).And.NotBe(Info("not YAML"));
        Info("empty").ToDiagnostic().GetMessage(System.Globalization.CultureInfo.InvariantCulture).Should().Contain("t.arazzo.yaml").And.Contain("empty");
        Info("empty").ToDiagnostic().Location.GetLineSpan().Path.Should().Be("/specs/t.yaml");
    }
}
