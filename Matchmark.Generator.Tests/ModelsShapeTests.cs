using AwesomeAssertions;
using Xunit;

namespace Matchmark.Generator.Tests;

/// <summary>
/// The models, their validation and the resolver as pure functions of a shape (docs/reference/model.md, its shape in the
/// pipeline): emitted from a hand-built <see cref="ModelsShape"/> with no spec and no Roslyn, and a small spec's models read
/// into theirs.
/// </summary>
public sealed class ModelsShapeTests
{
    private static readonly LimitsShape Free = new(false, null, null, null, null, null, null, null, null, null, null, null, false, null, null, EquatableArray<string>.Empty, null);

    private static ModelShape Record(string name, params MemberShape[] properties) => new(name, ComponentShape.ObjectKind, EquatableArray<string>.Empty, null,
        EquatableArray<UnionMemberShape>.Empty, null, false, properties.ToEquatable(), EquatableArray<RuleShape>.Empty, EquatableArray<string>.Empty);

    private static ModelsShape Shelter(int? maxLength, params ModelShape[] more) => new("Shelter", "Shelter.Api", false, false, more.Prepend(
        Record("Pet", new MemberShape("name", "Name", "string", true, false, false, false, Free with { MaxLength = maxLength }, null))).ToEquatable());

    private static ValidationShape Validation(ModelsShape models, bool layer = false, params ScalarShape[] scalars)
        => new(models, string.Empty, layer, false, EquatableArray<RenamedShape>.Empty, EquatableArray<DependenciesShape>.Empty, scalars.ToEquatable());

    private static Dictionary<string, string> Files(ValidationShape shape) => Emitter.EmitValidationTypes(shape).ToDictionary(f => f.Name, f => f.Text);

    [Fact]
    public void Models_are_emitted_from_a_hand_built_shape_alone()
    {
        var union = Record("Animal") with { Kind = ComponentShape.UnionKind, Discriminator = "kind", Union = new[] { new UnionMemberShape("Cat", "cat") }.ToEquatable() };
        var cat = Record("Cat", new MemberShape("lives", "Lives", "int", false, false, false, false, Free, null)) with { Base = "Animal", Closed = true };
        var colour = Record("Colour") with { Kind = ComponentShape.EnumKind, Values = new[] { "dark-red" }.ToEquatable() };

        var file = Emitter.EmitModelTypes(Shelter(40, union, cat, colour));

        file.Name.Should().Be("Models");
        file.Text.Should().Contain("public sealed record Pet").And.Contain("public required string Name { get; init; }").And.Contain("DataAnnotations.MaxLength(40)]")
            .And.Contain("[JsonDerivedType(typeof(Cat), \"cat\")]").And.Contain("public abstract record Animal;")
            .And.Contain("[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]").And.Contain("public sealed record Cat : Animal")
            .And.Contain("public int? Lives { get; init; }")
            .And.Contain("[JsonStringEnumMemberName(\"dark-red\")]").And.Contain("DarkRed,");
        Emitter.EmitModelTypes(Shelter(null)).Text.Should().NotContain("MaxLength");
    }

    [Fact]
    public void Validation_is_emitted_from_a_hand_built_shape_alone()
    {
        var files = Files(Validation(Shelter(40)));

        files.Keys.Should().Equal(["Validation"], "there's no .NET layer to describe the models to");
        files["Validation"].Should().Contain("public static class ShelterValidation")
            .And.Contain("if (value.Name is null) errors.Add(path + \"name\", \"The field is required.\");")
            .And.Contain("if (vName.Length > 40) errors.Add(path + \"name\", \"Must be at most 40 characters.\");");

        var layered = Files(Validation(Shelter(40), layer: true, new ScalarShape("query:limit", "int", Free with { Maximum = "100" }), new ScalarShape("query:q", "string", Free)));
        layered.Keys.Should().Equal("Validation", "ValidationResolver");
        layered["ValidationResolver"].Should().Contain("new Member(typeof(Pet), \"Name\", \"name\", new global::System.ComponentModel.DataAnnotations.MaxLengthAttribute(40)")
            .And.Contain("[\"query:limit\"] =").And.NotContain("query:q", "it has no limit to check");
    }

    [Fact]
    public void A_name_two_operations_limit_differently_is_left_to_the_endpoints()
        => Files(Validation(Shelter(40), layer: true, new ScalarShape("query:limit", "int", Free with { Maximum = "100" }), new ScalarShape("query:limit", "int", Free with { Maximum = "50" })))
            ["ValidationResolver"].Should().NotContain("query:limit");

    [Fact]
    public void Equal_models_compare_equal_and_emit_the_same_code()
    {
        Shelter(40).Should().Be(Shelter(40)).And.NotBe(Shelter(50));
        Validation(Shelter(40)).Should().Be(Validation(Shelter(40))).And.NotBe(Validation(Shelter(50)));
        Emitter.EmitModelTypes(Shelter(40)).Should().Be(Emitter.EmitModelTypes(Shelter(40)));
    }

    private const string Spec = """
        openapi: 3.1.1
        info: { title: Shelter, version: 1.0.0 }
        paths:
          /pets:
            get:
              operationId: listPets
              tags: [pets]
              parameters: [{ name: X-Trace, in: header, schema: { type: string, maxLength: 9 } }]
              responses: { '200': { description: ok, content: { application/json: { schema: { type: array, items: { $ref: '#/components/schemas/Pet' } } } } } }
        components:
          schemas:
            Kind: { type: string, enum: [cat, dog] }
            Owner: { type: object, properties: { name: { type: string } } }
            Pet:
              type: object
              required: [name, kind]
              additionalProperties: false
              properties:
                name: { type: string, minLength: 1, maxLength: 40, pattern: '^[A-Z]', example: Rex }
                kind: { $ref: '#/components/schemas/Kind' }
                owner: { $ref: '#/components/schemas/Owner' }
                nickname: { type: [string, 'null'] }
                size: { type: string, enum: [small, large] }
                tags: { type: array, maxItems: 5, items: { type: string, maxLength: 10 } }
                odd: { type: [string, integer] }
        """;

    [Fact]
    public void A_spec_s_models_are_decided_in_their_shape()
    {
        var output = OpenApiSourceGenerator.Read(new SpecInput("/specs/shelter.yaml", Spec, "Shelter.Api", "Shelter", "Contract"),
            new References(false, false, false, false, false, true, false, false, false, false), [], false);

        output.Diagnostics.Select(d => d.Message).Should().ContainSingle().Which.Should().Contain("Property 'Pet.odd'");
        var models = output.Models.Should().ContainSingle().Subject;
        models.Models.Select(m => (m.Name, m.Kind)).Should().Equal(("Kind", "Enum"), ("Owner", "Object"), ("Pet", "Object"));
        var pet = models.Models.Last();
        pet.Closed.Should().BeTrue();
        pet.NotNull.Should().Equal("owner", "size", "tags", "odd");
        pet.Properties.Select(p => (p.Json, p.Declared, p.Enum, p.Model)).Should().Equal(
            ("name", "string", false, false),
            ("kind", "Kind", true, false),
            ("owner", "Owner?", false, true),
            ("nickname", "string?", false, false),
            ("size", "string?", false, false),
            ("tags", "global::System.Collections.Generic.IReadOnlyList<string>?", false, false));
        pet.Properties.First().Limits.Should().Be(Free with { MinLength = 1, MaxLength = 40, Pattern = "^[A-Z]" });
        pet.Properties.Single(p => p.Json == "size").Limits.Allowed.Should().Equal("small", "large");
        var tags = pet.Properties.Last();
        (tags.Limits.Array, tags.Limits.Most, tags.Items!.Text, tags.Items.Limits.MaxLength).Should().Be((true, 5, true, 10));

        var validation = output.Validations.Should().ContainSingle().Subject;
        validation.Models.Should().Be(models);
        validation.Layer.Should().BeTrue();
        validation.Renamed.Should().Equal(new RenamedShape("xTrace", "X-Trace"));
        validation.Scalars.Should().Equal(new ScalarShape("header:X-Trace", "string", Free with { MaxLength = 9 }));
        output.Files.Select(f => f.Name).Should().NotContain("Models").And.NotContain("Validation");
    }
}
