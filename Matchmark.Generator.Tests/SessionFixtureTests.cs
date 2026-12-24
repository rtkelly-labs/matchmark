using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Matchmark.Conformance;
using Matchmark.Generator;
using Matchmark.Testing;
using Matchmark.Testing.XunitV3;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Matchmark.Generator.Tests;

/// <summary>The xUnit v3 wrapper (Matchmark.Testing.XunitV3): each test gets its own session, named after it, seeded and checked.</summary>
public sealed class SessionFixtureTests(SessionFixtureTests.Host host) : MatchmarkSessionFixture, IClassFixture<SessionFixtureTests.Host>
{
    protected override HttpClient Control => host.Control;

    protected override object? Seed => new Dictionary<string, object> { ["/pets"] = new[] { new { id = 1, name = "Tom" } } };

    protected override Matchmark.Fakes.Scenario? Scenario => Matchmark.Fakes.Scenario.FromJson("""
        { "order": "AnyOrder", "steps": [ { "operation": "createPet", "expect": { "body": { "name": "Rex" } }, "status": 201 }, { "operation": "listPets", "status": 200 } ] }
        """);

    [Fact]
    public async Task Each_test_has_a_seeded_session_named_after_it()
    {
        Session.Id.Should().StartWith("matchmark-generator-tests-sessionfixturetests-");
        (await Session.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await Session.Client.GetFromJsonAsync<List<Dictionary<string, object>>>("pets", cancellationToken: TestContext.Current.CancellationToken))!.Should().HaveCount(2, "Tom was seeded for this test");
        var scenario = (await Session.ReportAsync(TestContext.Current.CancellationToken)).Consumer.Scenario!;
        scenario.Passed.Should().BeTrue(string.Join("; ", scenario.Failures));
    }

    /// <summary>A test of the same name in another class would otherwise take over this one's session.</summary>
    [Fact(DisplayName = "adopt")]
    public void A_session_is_told_apart_from_another_test_s_of_the_same_name()
        => Session.Id.Should().StartWith("adopt-").And.NotBe(MatchmarkSession.IdFor(TestContext.Current.Test!.TestDisplayName));

    [Fact]
    public async Task Another_test_starts_from_the_same_seed()
        => (await Session.Client.GetFromJsonAsync<List<Dictionary<string, object>>>("pets", cancellationToken: TestContext.Current.CancellationToken))!.Should().ContainSingle("the other test's pet was in its own session");

    [Theory]
    [InlineData("Simple")]
    [InlineData("9 starts with a digit and goes on far longer than any host label is allowed to be, with (punctuation) too")]
    public void Ids_are_host_labels(string name)
        => MatchmarkSession.IdFor(name).Should().MatchRegex("^[a-z][a-z0-9-]{0,62}$");

    [Fact]
    public async Task A_class_that_requires_complete_sessions_fails_a_test_that_leaves_one_incomplete()
    {
        var incomplete = new RequiresComplete(Control);
        await incomplete.InitializeAsync();

        var end = async () => await incomplete.DisposeAsync();

        (await end.Should().ThrowAsync<IncompleteSessionException>()).WithMessage("The session '*' isn't complete: *createPet*");
    }

    private static string ThisDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    /// <summary>One session host for the class; each test's session is its own.</summary>
    public sealed class Host : IAsyncLifetime
    {
        private static readonly string Samples = Path.GetFullPath(Path.Combine(ThisDirectory(), "..", "samples", "sessions"));
        private WebApplication _app = null!;

        public HttpClient Control { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            _app = builder.Build();
            _app.UseMatchmarkSessions(new SessionHost(SpecJson.Normalize(File.ReadAllText(Path.Combine(Samples, "openapi.yaml")), "openapi.yaml")));
            await _app.StartAsync();
            Control = new HttpClient { BaseAddress = new Uri(_app.Urls.Single() + "/") };
        }

        public async ValueTask DisposeAsync()
        {
            Control.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    /// <summary>A class whose sessions must be complete, with an expected call nothing makes.</summary>
    private sealed class RequiresComplete(HttpClient control) : MatchmarkSessionFixture
    {
        protected override HttpClient Control => control;

        protected override Matchmark.Fakes.Scenario? Scenario => Matchmark.Fakes.Scenario.FromJson("""
            { "order": "AnyOrder", "steps": [ { "operation": "createPet", "status": 201 } ] }
            """);

        protected override bool RequireComplete => true;
    }
}
