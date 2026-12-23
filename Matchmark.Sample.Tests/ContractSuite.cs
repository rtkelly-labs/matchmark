using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using OneOf;
using PetStore.Api;
using PetStore;
using Resultful;
using Xunit;

namespace Matchmark.Sample.Tests;

/// <summary>
/// One suite, written against the contract (<see cref="IPetsHandlers"/>), run against every implementation of it:
/// <list type="bullet">
/// <item><c>in-process</c>: the real handlers behind the generated validation decorator. No HTTP, no serialisation.</item>
/// <item><c>http</c>: the generated <see cref="PetStoreClient"/> against the running server, which also checks every
/// response against the spec (status, content type, schema).</item>
/// </list>
/// The same assertions passing on both shows the HTTP layer adds nothing and loses nothing. Pointing the client at
/// another server, such as a legacy implementation or one written in another language, runs this suite against it unchanged.
/// After the HTTP run the suite checks it reached every outcome the spec documents (<see cref="OutcomeCoverage"/>).
/// </summary>
public abstract class ContractSuite(OutcomeCoverage? http) : IAsyncDisposable
{
    private PetStoreApp _app = null!;
    private AsyncServiceScope? _scope;
    private HttpClient? _http;
    private PetStoreClient? _client;

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_client is not null)
        {
            http?.Add([.. _client.Observed, .. _client.Refused]);
        }

        _http?.Dispose();
        if (_scope is { } scope)
        {
            await scope.DisposeAsync();
        }

        await _app.DisposeAsync();
    }

    [Fact]
    public async Task ListPets_returns_the_seeded_pets_in_id_order()
    {
        var pets = await Start("Demo").ListPets(null, TestContext.Current.CancellationToken);

        pets.Select(p => p.Name).Should().Equal("Rex", "Tom", "Bella");
        pets[1].Details.Should().BeEquivalentTo(new Cat { LivesLeft = 7 });
    }

    [Fact]
    public async Task CreatePet_returns_the_created_pet()
    {
        var result = await Start("Empty").CreatePet(Dog("Rex"), TestContext.Current.CancellationToken);

        var pet = Success(result);
        pet.Should().BeEquivalentTo(new { Name = "Rex", Status = PetStatus.Available, Details = new Dog { GoodBoy = true } });
    }

    [Fact]
    public async Task CreatePet_with_a_taken_name_is_the_conflict_case()
    {
        var result = await Start("Demo").CreatePet(Dog("rex"), TestContext.Current.CancellationToken);

        Case<CreatePetConflict>(Failure(result)).Body.Title.Should().Be("Name taken");
    }

    [Fact]
    public async Task CreatePet_breaking_the_schema_is_the_validation_case()
    {
        var result = await Start("Empty").CreatePet(new NewPet { Name = "", Tag = "NOT LOWER", Details = new Cat { LivesLeft = 12 } }, TestContext.Current.CancellationToken);

        Case<CreatePetBadRequest>(Failure(result)).Body.Errors.Keys.Should().BeEquivalentTo("name", "tag", "details.livesLeft");
    }

    [Fact]
    public async Task GetPet_returns_the_pet()
    {
        var pet = Success(await Start("Demo").GetPet(2, TestContext.Current.CancellationToken));

        pet.Name.Should().Be("Tom");
    }

    [Fact]
    public async Task GetPet_that_does_not_exist_is_the_not_found_case()
    {
        var result = await Start("Demo").GetPet(42, TestContext.Current.CancellationToken);

        Case<GetPetNotFound>(Failure(result)).Body.Detail.Should().Be("There is no pet 42.");
    }

    [Fact]
    public async Task UpsertPet_creates_then_replaces()
    {
        var pets = Start("Empty");

        Case<UpsertPetCreated>(Success(await pets.UpsertPet(7, Dog("Rex"), TestContext.Current.CancellationToken))).Body.Id.Should().Be(7);
        Case<UpsertPetOk>(Success(await pets.UpsertPet(7, Dog("Max"), TestContext.Current.CancellationToken))).Body.Name.Should().Be("Max");
    }

    [Fact]
    public async Task UpsertPet_taking_another_pet_s_name_is_the_conflict_case()
    {
        var result = await Start("Demo").UpsertPet(1, Dog("tom"), TestContext.Current.CancellationToken);

        Case<UpsertPetConflict>(Failure(result));
    }

    [Fact]
    public async Task UpsertPet_breaking_the_schema_is_the_validation_case()
    {
        var result = await Start("Demo").UpsertPet(1, Dog(""), TestContext.Current.CancellationToken);

        Case<UpsertPetBadRequest>(Failure(result)).Body.Errors.Keys.Should().BeEquivalentTo("name");
    }

    [Fact]
    public async Task DeletePet_succeeds_then_is_the_not_found_case()
    {
        var pets = Start("Demo");

        (await pets.DeletePet(1, TestContext.Current.CancellationToken)).ToOneOf().Value.Should().BeOfType<Resultful.Unit>();
        Case<DeletePetNotFound>((await pets.DeletePet(1, TestContext.Current.CancellationToken)).ToOneOf().Value.Should().BeOfType<DeletePetError>().Subject);
    }

    private IPetsHandlers Start(string seed)
    {
        _app = new PetStoreApp(seed);
        if (http is not null)
        {
            _http = _app.CreateClient();
            return _client = new PetStoreClient(_http);
        }

        _ = _app.Services; // starts the host, which creates and seeds the database
        var scope = _app.Services.CreateAsyncScope();
        _scope = scope;
        return new ValidatingPetsHandlers(new PetsHandlers(scope.ServiceProvider.GetRequiredService<PetRepository>()));
    }

    private static NewPet Dog(string name) => new() { Name = name, Details = new Dog { GoodBoy = true } };

    private static T Success<T, TError>(Result<T, TError> result) => result.ToOneOf().Value.Should().BeOfType<T>().Subject;

    private static TError Failure<T, TError>(Result<T, TError> result) => result.ToOneOf().Value.Should().BeOfType<TError>().Subject;

    /// <summary>Asserts which case a union holds and returns it.</summary>
    private static T Case<T>(IOneOf union) => union.Value.Should().BeOfType<T>().Subject;
}

/// <summary>The contract suite on the handlers, without HTTP.</summary>
public sealed class InProcessContractSuite() : ContractSuite(http: null);

/// <summary>The contract suite over HTTP.</summary>
public sealed class HttpContractSuite(OutcomeCoverage http) : ContractSuite(http), IClassFixture<OutcomeCoverage>;

/// <summary>
/// Contract coverage: an outcome the spec documents but no test reaches is an untested behaviour. Checked once the HTTP
/// suite's last test has run, so running part of that suite fails here.
/// </summary>
public sealed class OutcomeCoverage : IDisposable
{
    private readonly HashSet<(string Operation, int Status)> _reached = [];

    public void Add(IEnumerable<(string Operation, int Status)> outcomes) => _reached.UnionWith(outcomes);

    public void Dispose()
    {
        var missing = PetStoreContract.DocumentedOutcomes.Except(_reached).Select(o => $"{o.Operation} {o.Status}").ToList();
        TestContext.Current.SendDiagnosticMessage("Contract coverage: {0}/{1} documented outcomes reached.", PetStoreContract.DocumentedOutcomes.Count - missing.Count, PetStoreContract.DocumentedOutcomes.Count);
        missing.Should().BeEmpty("every outcome the spec documents should be exercised by the contract suite");
    }
}
