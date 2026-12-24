using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Matchmark.Conformance;
using Matchmark.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Matchmark.Generator.Tests;

/// <summary>
/// Hosted sessions (docs/reference/sessions.md), on the Shelter sample: a copy of the API per session, started by the
/// consumer with an id it chooses, routed by host, header or path, guarded by a token in the spec's own scheme, scripted
/// with documented outcomes only, and reported from both directions against the published pathways.
/// </summary>
public sealed class SessionTests : IAsyncLifetime
{
    private static readonly string Samples = Path.GetFullPath(Path.Combine(ThisDirectory(), "..", "samples", "sessions"));

    private static readonly string Spec = SpecJson.Normalize(File.ReadAllText(Path.Combine(Samples, "openapi.yaml")), "openapi.yaml");

    private static readonly string Pathways = SpecJson.Arazzo(File.ReadAllText(Path.Combine(Samples, "shelter.arazzo.yaml")), "shelter.arazzo.yaml");

    private WebApplication _app = null!;
    private SessionHost _host = null!;
    private HttpClient _control = null!;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _host = _app.UseMatchmarkSessions(new SessionHost(Spec, [Pathways]));
        await _app.StartAsync();
        _control = new HttpClient { BaseAddress = new Uri(_app.Urls.Single() + "/") };
    }

    public async ValueTask DisposeAsync()
    {
        _control.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Each_session_is_its_own_copy_reached_by_host_header_or_path()
    {
        await using var one = await MatchmarkSession.StartAsync(_control, "test1", seed: new Dictionary<string, object> { ["/pets"] = new[] { new { id = 1, name = "Tom" } } }, cancellationToken: TestContext.Current.CancellationToken);
        await using var two = await MatchmarkSession.StartAsync(_control, "test2", cancellationToken: TestContext.Current.CancellationToken);
        one.BaseUrl.Should().MatchRegex(@"^http://test1\.localhost:\d+/$", "an IP address has no subdomains, so a session's own host is under localhost");

        (await one.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await Names(one.Client, "pets")).Should().Equal("Tom", "Rex");
        (await Names(two.Client, "pets")).Should().BeEmpty("a session sees only its own state");

        // By host: the Host header, not DNS, picks the copy.
        using var byHost = new HttpRequestMessage(HttpMethod.Get, "pets");
        byHost.Headers.Host = "test1.localhost";
        using var hosted = await _control.SendAsync(byHost, TestContext.Current.CancellationToken);
        (await hosted.Content.ReadFromJsonAsync<JsonArray>(cancellationToken: TestContext.Current.CancellationToken))!.Should().HaveCount(2);

        // By path prefix, as the prototype's fake hub did.
        (await Names(_control, "sessions/test1/pets")).Should().Equal("Tom", "Rex");

        // No session, or one nobody started: a 404 problem, never an empty copy.
        (await _control.GetAsync("pets", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var unknown = new HttpRequestMessage(HttpMethod.Get, "pets");
        unknown.Headers.Add("X-Matchmark-Session", "test9");
        var missing = await _control.SendAsync(unknown, TestContext.Current.CancellationToken);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("There is no session 'test9'");
    }

    [Fact]
    public async Task A_token_belongs_to_its_session_and_public_operations_need_none()
    {
        await using var one = await MatchmarkSession.StartAsync(_control, "test1", cancellationToken: TestContext.Current.CancellationToken);
        await using var two = await MatchmarkSession.StartAsync(_control, "test2", cancellationToken: TestContext.Current.CancellationToken);

        // Without a token: a secured operation is 401, a public one answers.
        using var anonymous = new HttpClient { BaseAddress = _control.BaseAddress };
        anonymous.DefaultRequestHeaders.Add("X-Matchmark-Session", "test1");
        (await anonymous.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("pets", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK, "listPets is security: []");

        // Another session's token is refused, by name.
        var twoToken = two.Client.DefaultRequestHeaders.Authorization!.ToString();
        using var crossed = new HttpRequestMessage(HttpMethod.Post, "pets") { Content = JsonContent.Create(new { name = "Rex" }) };
        crossed.Headers.Add("X-Matchmark-Session", "test1");
        crossed.Headers.TryAddWithoutValidation("Authorization", twoToken);
        var refused = await _control.SendAsync(crossed, TestContext.Current.CancellationToken);
        refused.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("This token belongs to session 'test2'");

        (await one.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Created, "its own token is accepted");
    }

    /// <summary>
    /// Expected calls in a session (the twin with a script on top, Q37): a scenario checked against every call. A step
    /// with a body scripts the answer; one without lets the twin answer, and its status must match.
    /// </summary>
    [Fact]
    public async Task A_session_s_scenario_is_checked_against_every_call()
    {
        var scenario = Matchmark.Fakes.Scenario.FromJson("""
            { "order": "InOrder", "steps": [
              { "operation": "createPet", "expect": { "body": { "name": "Rex" } }, "status": 201 },
              { "operation": "getPet", "expect": { "petId": 1 }, "status": 200 },
              { "operation": "createPet", "expect": { "body": { "name": "Rex" } }, "status": 409, "body": { "title": "A pet with that name exists" } } ] }
            """);

        await using (var keeps = await MatchmarkSession.StartAsync(_control, "keeps", seed: null, pathways: null, copy: SessionCopy.Twin, scenario, cancellationToken: TestContext.Current.CancellationToken))
        {
            (await keeps.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Created);
            (await keeps.Client.GetAsync("pets/1", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await keeps.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Conflict, "the step scripts the answer");

            var report = await keeps.ReportAsync(TestContext.Current.CancellationToken);
            report.Consumer.Scenario!.Passed.Should().BeTrue(string.Join("; ", report.Consumer.Scenario.Failures));
            report.Consumer.Passed.Should().BeTrue(string.Join("; ", report.Reasons));
        }

        await using var strays = await MatchmarkSession.StartAsync(_control, "strays", seed: null, pathways: null, copy: SessionCopy.Twin, scenario, cancellationToken: TestContext.Current.CancellationToken);
        await strays.Client.PostAsJsonAsync("pets", new { name = "Tom" }, cancellationToken: TestContext.Current.CancellationToken);
        await strays.Client.GetAsync("pets/1", TestContext.Current.CancellationToken);
        var strayed = await strays.ReportAsync(TestContext.Current.CancellationToken);
        strayed.Consumer.Passed.Should().BeFalse();
        strayed.Reasons.Should().Contain(r => r.Contains("body.name expected \"Rex\", got \"Tom\"", StringComparison.Ordinal), string.Join("; ", strayed.Reasons));
        strayed.Reasons.Should().Contain(r => r.Contains("step 3", StringComparison.Ordinal) && r.Contains("0 of 1", StringComparison.Ordinal));
    }

    /// <summary>
    /// A service in another process (ServiceCopy.Http): the host forwards a service session's requests to it, and starts
    /// and ends the session's data through its hooks, which it answers with MapMatchmarkSessionHooks.
    /// </summary>
    [Fact]
    public async Task A_service_in_another_process_is_reached_through_its_HTTP_hooks()
    {
        var data = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        var serviceBuilder = WebApplication.CreateBuilder();
        serviceBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var service = serviceBuilder.Build();
        service.UseMatchmarkSessionScope();
        service.MapMatchmarkSessionHooks((id, seed, _) => { data[id] = seed?["name"]?.GetValue<string>() ?? "nobody"; return Task.CompletedTask; },
            id => { data.TryRemove(id, out _); return Task.CompletedTask; });
        service.MapGet("/pets", (HttpContext context) => Results.Json(new[] { new { id = 1, name = data[context.MatchmarkSession()!] } }));
        await service.StartAsync(TestContext.Current.CancellationToken);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.UseMatchmarkSessions(new SessionHost(Spec, [Pathways]) { Service = ServiceCopy.Http(new Uri(service.Urls.Single() + "/")) });
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var control = new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/") };

        await using (var session = await MatchmarkSession.StartAsync(control, "remote", seed: new { name = "Rex" }, copy: SessionCopy.Service, cancellationToken: TestContext.Current.CancellationToken))
        {
            data.Should().ContainKey("remote").WhoseValue.Should().Be("Rex", "the hook started the session's data with its seed");
            (await Names(session.Client, "pets")).Should().Equal("Rex");
        }

        data.Should().NotContainKey("remote", "ending the session ended its data");
    }

    /// <summary>
    /// Events per session (Q39), the broker bridge's HTTP form: a message delivered on a session's channel is checked
    /// against its AsyncAPI message, kept for that session alone, and received by correlation id; one that doesn't conform
    /// is refused and fails the consumer's half of the report.
    /// </summary>
    [Fact]
    public async Task Each_session_has_its_own_checked_message_channels()
    {
        var notifications = Path.GetFullPath(Path.Combine(ThisDirectory(), "..", "samples", "notifications", "asyncapi.yaml"));
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.UseMatchmarkSessions(new SessionHost(Spec, [Pathways]) { Events = AsyncApiDocument.Parse(SpecJson.AsyncApi(File.ReadAllText(notifications), notifications)) });
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var control = new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/") };
        await using var one = await MatchmarkSession.StartAsync(control, "one", cancellationToken: TestContext.Current.CancellationToken);
        await using var two = await MatchmarkSession.StartAsync(control, "two", cancellationToken: TestContext.Current.CancellationToken);

        var correlation = Guid.NewGuid().ToString();
        await one.SendMessageAsync("publishNotification", new { id = Guid.NewGuid(), topic = "orders", sentAt = DateTimeOffset.UtcNow }, new Dictionary<string, string> { ["x-correlation-id"] = correlation }, correlation, TestContext.Current.CancellationToken);

        (await two.ReceiveMessageAsync("publishNotification", cancellationToken: TestContext.Current.CancellationToken)).Should().BeNull("a session's messages are its own");
        (await one.ReceiveMessageAsync("publishNotification", correlation, TestContext.Current.CancellationToken))!["payload"]!["topic"]!.GetValue<string>().Should().Be("orders");
        (await one.ReceiveMessageAsync("publishNotification", cancellationToken: TestContext.Current.CancellationToken)).Should().BeNull("a message is received once");

        var refused = async () => await one.SendMessageAsync("publishNotification", new { topic = "weather" }, new Dictionary<string, string> { ["x-correlation-id"] = correlation });
        (await refused.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("weather");
        var report = await one.ReportAsync(TestContext.Current.CancellationToken);
        (report.Consumer.Messages, report.Consumer.InvalidMessages, report.Consumer.Passed).Should().Be((2, 1, false));
        report.Reasons.Should().Contain(r => r.StartsWith("a message on publishNotification doesn't conform", StringComparison.Ordinal));
    }

    /// <summary>
    /// A session's WebSocket on a channel (Q39): what the API sends on it is pushed to the socket, and what the client sends
    /// is the message the API receives there, checked, with what's wrong sent back on the socket.
    /// </summary>
    [Fact]
    public async Task A_session_s_WebSocket_pushes_what_the_API_sends_and_checks_what_it_receives()
    {
        var notifications = Path.GetFullPath(Path.Combine(ThisDirectory(), "..", "samples", "notifications", "asyncapi.yaml"));
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.UseMatchmarkSessions(new SessionHost(Spec, [Pathways]) { Events = AsyncApiDocument.Parse(SpecJson.AsyncApi(File.ReadAllText(notifications), notifications)) });
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var control = new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/") };
        await using var session = await MatchmarkSession.StartAsync(control, "sockets", cancellationToken: TestContext.Current.CancellationToken);
        var ws = new Uri(app.Urls.Single().Replace("http://", "ws://", StringComparison.Ordinal) + "/");
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        async Task<System.Net.WebSockets.ClientWebSocket> Connect(string address)
        {
            var socket = new System.Net.WebSockets.ClientWebSocket();
            socket.Options.SetRequestHeader("X-Matchmark-Session", "sockets");
            await socket.ConnectAsync(new Uri(ws, address), cancel.Token);
            return socket;
        }

        async Task<JsonNode> Next(System.Net.WebSockets.ClientWebSocket socket)
        {
            var buffer = new byte[16 * 1024];
            var received = await socket.ReceiveAsync(buffer, cancel.Token);
            return JsonNode.Parse(System.Text.Encoding.UTF8.GetString(buffer, 0, received.Count))!;
        }

        using var listening = await Connect("notifications.orders");
        var correlation = Guid.NewGuid().ToString();
        await session.SendMessageAsync("publishNotification", new { id = Guid.NewGuid(), topic = "orders", sentAt = DateTimeOffset.UtcNow }, new Dictionary<string, string> { ["x-correlation-id"] = correlation }, correlation, TestContext.Current.CancellationToken);
        var pushed = await Next(listening);
        (pushed["operation"]!.GetValue<string>(), pushed["correlationId"]!.GetValue<string>()).Should().Be(("publishNotification", correlation));

        using var sending = await Connect("notifications.redeliver");
        var bad = System.Text.Encoding.UTF8.GetBytes("""{ "payload": { "notificationId": "not-a-uuid", "attempts": 9 }, "headers": { "x-correlation-id": "x" } }""");
        await sending.SendAsync(bad, System.Net.WebSockets.WebSocketMessageType.Text, true, cancel.Token);
        (await Next(sending))["errors"]!.AsArray().Should().NotBeEmpty();

        var report = await session.ReportAsync(TestContext.Current.CancellationToken);
        (report.Consumer.Messages, report.Consumer.InvalidMessages).Should().Be((2, 1));
    }

    /// <summary>A client counts as connected once the handshake is answered, so a message delivered from then on reaches it.</summary>
    [Fact]
    public async Task A_message_delivered_as_a_WebSocket_connects_is_pushed()
    {
        var notifications = Path.GetFullPath(Path.Combine(ThisDirectory(), "..", "samples", "notifications", "asyncapi.yaml"));
        var delivered = new TaskCompletionSource();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.Use((context, next) =>
        {
            if (context.Features.Get<IHttpUpgradeFeature>() is { IsUpgradableRequest: true } upgrade)
            {
                context.Features.Set<IHttpUpgradeFeature>(new UpgradeHeldAfterItsAnswer(upgrade, delivered.Task));
            }

            return next(context);
        });
        app.UseMatchmarkSessions(new SessionHost(Spec, [Pathways]) { Events = AsyncApiDocument.Parse(SpecJson.AsyncApi(File.ReadAllText(notifications), notifications)) });
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var control = new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/") };
        await using var session = await MatchmarkSession.StartAsync(control, "connecting", cancellationToken: TestContext.Current.CancellationToken);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancel.CancelAfter(TimeSpan.FromSeconds(10));

        var correlation = Guid.NewGuid().ToString();
        using var socket = new System.Net.WebSockets.ClientWebSocket();
        socket.Options.SetRequestHeader("X-Matchmark-Session", "connecting");
        await socket.ConnectAsync(new Uri(app.Urls.Single().Replace("http://", "ws://", StringComparison.Ordinal) + "/notifications.orders"), cancel.Token);
        await session.SendMessageAsync("publishNotification", new { id = Guid.NewGuid(), topic = "orders", sentAt = DateTimeOffset.UtcNow }, new Dictionary<string, string> { ["x-correlation-id"] = correlation }, correlation, cancel.Token);
        delivered.SetResult();

        var buffer = new byte[16 * 1024];
        var received = await socket.ReceiveAsync(buffer, cancel.Token);
        JsonNode.Parse(System.Text.Encoding.UTF8.GetString(buffer, 0, received.Count))!["correlationId"]!.GetValue<string>().Should().Be(correlation);
    }

    /// <summary>Answers the handshake, then keeps the server waiting: the moment between a client's connection and the host's.</summary>
    private sealed class UpgradeHeldAfterItsAnswer(IHttpUpgradeFeature inner, Task until) : IHttpUpgradeFeature
    {
        public bool IsUpgradableRequest => inner.IsUpgradableRequest;

        public async Task<Stream> UpgradeAsync()
        {
            var stream = await inner.UpgradeAsync();
            await stream.FlushAsync();
            await until;
            return stream;
        }
    }

    /// <summary>A second principal minted for a session (Q47): accepted by that session only, and someone else to the twin.</summary>
    [Fact]
    public async Task A_session_mints_a_second_principal_that_the_scoped_trait_keeps_apart()
    {
        var scoped = JsonNode.Parse(Spec)!;
        scoped["components"]!["schemas"]!["Pet"]!["x-matchmark-scoped"] = new JsonObject { ["by"] = "principal" };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.UseMatchmarkSessions(new SessionHost(scoped.ToJsonString(), [Pathways]));
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var control = new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/") };

        await using var one = await MatchmarkSession.StartAsync(control, "test1", cancellationToken: TestContext.Current.CancellationToken);
        await using var two = await MatchmarkSession.StartAsync(control, "test2", cancellationToken: TestContext.Current.CancellationToken);
        var other = await one.AddPrincipalAsync(TestContext.Current.CancellationToken);
        other.Should().NotBe(one.Credential!.Value);

        var created = await one.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken);
        var id = (await created.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: TestContext.Current.CancellationToken))!["id"]!.ToJsonString();
        async Task<HttpStatusCode> Get(MatchmarkSession session, KeyValuePair<string, string> principal)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"pets/{id}");
            request.Headers.TryAddWithoutValidation(principal.Key, principal.Value);
            return (await session.Client.SendAsync(request)).StatusCode;
        }

        (await Get(one, one.Credential!.Value)).Should().Be(HttpStatusCode.OK);
        (await Get(one, other)).Should().Be(HttpStatusCode.NotFound, "the minted principal is someone else to the twin");
        (await Get(two, other)).Should().Be(HttpStatusCode.Unauthorized, "a minted principal belongs to its own session");
    }

    [Fact]
    public async Task Scripted_answers_are_documented_outcomes_only_and_a_restart_starts_clean()
    {
        await using var one = await MatchmarkSession.StartAsync(_control, "test1", cancellationToken: TestContext.Current.CancellationToken);
        await one.GivenAsync("createPet", 409, new { title = "A pet with that name exists", status = 409 }, times: 1, cancellationToken: TestContext.Current.CancellationToken);

        (await one.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await one.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Created, "the script was for one call");
        await FluentActions.Awaiting(() => one.GivenAsync("createPet", 418)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*doesn't document a 418*");

        // Starting the same id again replaces the session: 200, and nothing left from before.
        (await _control.PutAsJsonAsync("__fake/sessions/test1", new { }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Names(one.Client, "pets")).Should().BeEmpty();
        (await _control.PutAsJsonAsync("__fake/sessions/Test_1", new { }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "an id must be a host label");
    }

    [Fact]
    public async Task The_report_is_complete_only_when_the_consumer_covered_its_pathways_and_the_provider_passes_them()
    {
        // The provider's half: the same pathways run by the engine against the provider (here, a session of its own).
        await using (var provider = await MatchmarkSession.StartAsync(_control, "provider", cancellationToken: TestContext.Current.CancellationToken))
        {
            var suite = RegressionSuite.FromJson(Spec, Pathways);
            var run = await suite.RunAsync(provider.Client, new RegressionOptions { Include = _ => false, MaxRetryWait = TimeSpan.Zero }, TestContext.Current.CancellationToken);
            run.Failures.Should().BeEmpty(run.ToString());
            _host.Provider = ProviderResults.FromJson(ProviderResults.Of(run).ToJson());
        }

        await using var covered = await MatchmarkSession.StartAsync(_control, "covered", pathways: ["register-a-pet", "browse"], cancellationToken: TestContext.Current.CancellationToken);
        var created = await (await covered.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken)).Content.ReadFromJsonAsync<JsonObject>(cancellationToken: TestContext.Current.CancellationToken);
        await covered.Client.GetAsync($"pets/{created!["id"]}", TestContext.Current.CancellationToken);
        await covered.Client.GetAsync("pets", TestContext.Current.CancellationToken);

        var report = await covered.ReportAsync(TestContext.Current.CancellationToken);
        report.Consumer.Pathways.Should().OnlyContain(p => p.Completed, report.ToString());
        report.Provider!.Passed.Should().BeTrue();
        report.Complete.Should().BeTrue();

        await using var partial = await MatchmarkSession.StartAsync(_control, "partial", pathways: ["all"], cancellationToken: TestContext.Current.CancellationToken);
        await partial.Client.PostAsJsonAsync("pets", new { name = "Rex" }, cancellationToken: TestContext.Current.CancellationToken);
        await partial.Client.GetAsync("pets/999", TestContext.Current.CancellationToken);
        var incomplete = await partial.ReportAsync(TestContext.Current.CancellationToken);
        incomplete.Consumer.Pathways.Single(p => p.WorkflowId == "register-a-pet").Missing.Should().Equal("read");
        incomplete.Consumer.Pathways.Single(p => p.WorkflowId == "browse").Missing.Should().Equal("list");
        incomplete.Complete.Should().BeFalse();
        incomplete.Reasons.Should().Contain("the consumer didn't complete register-a-pet: missing read");
        report.Reasons.Should().BeEmpty();
    }

    private static async Task<List<string>> Names(HttpClient client, string path)
        => (await client.GetFromJsonAsync<JsonArray>(path))!.Select(p => p!["name"]!.GetValue<string>()).ToList();

    private static string ThisDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
