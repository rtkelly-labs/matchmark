using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Xunit;

namespace Matchmark.Testing.Tests;

/// <summary>
/// The conserved trait (docs/reference/traits/conserved.md): the twin checks owned code keeps a total, and the suite
/// catches a service whose transfers make or lose money.
/// </summary>
public sealed class ConservedTests
{
    private const string Spec = """
        {
          "openapi": "3.1.1",
          "info": { "title": "Wallets", "version": "1.0.0" },
          "paths": {
            "/wallets": {
              "post": {
                "operationId": "openWallet",
                "requestBody": { "required": true, "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Wallet" } } } },
                "responses": { "201": { "description": "Opened", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Wallet" } } } } }
              }
            },
            "/wallets/{walletId}": {
              "get": {
                "operationId": "getWallet",
                "parameters": [ { "name": "walletId", "in": "path", "required": true, "schema": { "type": "integer" } } ],
                "responses": { "200": { "description": "The wallet", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Wallet" } } } }, "404": { "description": "None" } }
              }
            },
            "/moves": {
              "post": {
                "operationId": "move",
                "requestBody": { "required": true, "content": { "application/json": {
                  "schema": { "$ref": "#/components/schemas/Move" },
                  "example": { "from": 1, "to": 2, "amount": "5.00" } } } },
                "responses": { "201": { "description": "Moved", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Move" } } } } }
              }
            }
          },
          "components": {
            "schemas": {
              "Wallet": {
                "type": "object",
                "required": ["balance"],
                "properties": { "id": { "type": "integer", "readOnly": true }, "balance": { "type": "string", "pattern": "^[0-9]+\\.[0-9]{2}$", "maxLength": 12 } },
                "x-matchmark-conserved": [ { "total": "balance", "except": ["openWallet"] } ]
              },
              "Move": {
                "type": "object",
                "required": ["from", "to", "amount"],
                "properties": {
                  "id": { "type": "integer", "readOnly": true },
                  "from": { "type": "integer", "minimum": 1, "maximum": 2 },
                  "to": { "type": "integer", "minimum": 1, "maximum": 2 },
                  "amount": { "type": "string", "enum": ["5.00"] }
                },
                "x-matchmark-references": { "from": { "target": "/wallets/{walletId}" }, "to": { "target": "/wallets/{walletId}" } }
              }
            }
          }
        }
        """;

    [Theory]
    [InlineData(true, HttpStatusCode.Created)]
    [InlineData(false, HttpStatusCode.InternalServerError)]
    public async Task The_twin_answers_500_when_owned_code_breaks_the_total(bool credits, HttpStatusCode expected)
    {
        var twin = new SpecTwin(Spec);
        twin.On("move", call => Move(call, credits));
        using var client = new HttpClient(twin) { BaseAddress = new Uri("http://twin/") };
        await client.PostAsJsonAsync("wallets", new { balance = "50.00" }, cancellationToken: TestContext.Current.CancellationToken);
        await client.PostAsJsonAsync("wallets", new { balance = "0.00" }, cancellationToken: TestContext.Current.CancellationToken);

        var moved = await client.PostAsJsonAsync("moves", new { from = 1, to = 2, amount = "5.00" }, cancellationToken: TestContext.Current.CancellationToken);
        moved.StatusCode.Should().Be(expected, await moved.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_suite_catches_a_service_that_makes_or_loses_money()
    {
        var suite = RegressionSuite.FromJson(Spec);
        var bare = Spec.Replace("\"x-matchmark-conserved\"", "\"x-unused\"", StringComparison.Ordinal);

        async Task<RegressionReport> Run(bool credits)
        {
            // A service the spec doesn't constrain, so the suite alone has to notice.
            var service = new SpecTwin(bare);
            service.On("move", call => Move(call, credits));
            using var client = new HttpClient(service) { BaseAddress = new Uri("http://twin/") };
            await client.PostAsJsonAsync("wallets", new { balance = "50.00" });
            await client.PostAsJsonAsync("wallets", new { balance = "50.00" });
            return await suite.RunAsync(client);
        }

        var kept = await Run(credits: true);
        kept.Failures.Where(f => f.Check == Checks.TotalConserved).Should().BeEmpty(kept.ToString());
        var caught = await Run(credits: false);
        caught.Failures.Should().Contain(f => f.Check == Checks.TotalConserved && f.Subject.EndsWith("the total of Wallet.balance conserved", StringComparison.Ordinal), caught.ToString());
    }

    [Fact]
    public async Task A_paged_list_is_walked_whole_to_read_the_total()
    {
        // The same wallets, with a paged list of them: the suite reads the total through it, page by page.
        const string List = """
            "get": {
              "operationId": "listWallets",
              "parameters": [ { "name": "limit", "in": "query", "schema": { "type": "integer", "minimum": 1, "maximum": 1 } }, { "name": "cursor", "in": "query", "schema": { "type": "string" } } ],
              "responses": { "200": { "description": "A page", "content": { "application/json": { "schema": { "type": "object", "required": ["items"],
                "properties": { "items": { "type": "array", "items": { "$ref": "#/components/schemas/Wallet" } }, "next": { "type": ["string", "null"] } } } } } } }
            },
            """;
        var paged = Spec.Replace("\"/wallets\": {", "\"/wallets\": {" + List, StringComparison.Ordinal);
        paged.Should().Contain("listWallets");
        var bare = paged.Replace("\"x-matchmark-conserved\"", "\"x-unused\"", StringComparison.Ordinal);

        async Task<RegressionReport> Run(bool credits)
        {
            var service = new SpecTwin(bare);
            service.On("move", call => Move(call, credits));
            // One wallet a page, so the total needs every page.
            service.On("listWallets", call =>
            {
                var wallets = call.Resources.GetValueOrDefault("/wallets") ?? [];
                var at = int.TryParse(call.Query.FirstOrDefault(q => q.Key == "cursor").Value, CultureInfo.InvariantCulture, out var n) ? n : 0;
                return new TwinAnswer(200, new JsonObject
                {
                    ["items"] = new JsonArray(wallets.Skip(at).Take(1).Select(w => (JsonNode?)w.DeepClone()).ToArray()),
                    ["next"] = at + 1 < wallets.Count ? (at + 1).ToString(CultureInfo.InvariantCulture) : null,
                });
            });
            using var client = new HttpClient(service) { BaseAddress = new Uri("http://twin/") };
            await client.PostAsJsonAsync("wallets", new { balance = "50.00" });
            await client.PostAsJsonAsync("wallets", new { balance = "50.00" });
            return await RegressionSuite.FromJson(paged).RunAsync(client);
        }

        (await Run(credits: true)).Failures.Where(f => f.Check == Checks.TotalConserved).Should().BeEmpty();
        var caught = await Run(credits: false);
        caught.Failures.Should().Contain(f => f.Check == Checks.TotalConserved, caught.ToString());
    }

    private const string Workflow = """
        {
          "arazzo": "1.0.1",
          "info": { "title": "Moves", "version": "1.0.0" },
          "sourceDescriptions": [ { "name": "wallets", "url": "wallets.json", "type": "openapi" } ],
          "workflows": [ {
            "workflowId": "moveMoney",
            "steps": [
              { "stepId": "openFrom", "operationId": "openWallet", "requestBody": { "payload": { "balance": "50.00" } }, "outputs": { "id": "$response.body#/id" } },
              { "stepId": "openTo", "operationId": "openWallet", "requestBody": { "payload": { "balance": "0.00" } }, "outputs": { "id": "$response.body#/id" } },
              { "stepId": "move", "operationId": "move", "requestBody": { "payload": { "from": "$steps.openFrom.outputs.id", "to": "$steps.openTo.outputs.id", "amount": "5.00" } } },
              { "stepId": "look", "operationId": "getWallet", "parameters": [ { "name": "walletId", "in": "path", "value": "$steps.openFrom.outputs.id" } ] }
            ]
          } ]
        }
        """;

    [Fact]
    public async Task An_Arazzo_workflow_that_opens_its_own_wallets_is_checked_at_the_step_that_moves_money()
    {
        var suite = RegressionSuite.FromJson(Spec, Workflow);
        var bare = Spec.Replace("\"x-matchmark-conserved\"", "\"x-unused\"", StringComparison.Ordinal);

        async Task<WorkflowResult> Run(bool credits)
        {
            var service = new SpecTwin(bare);
            service.On("move", call => Move(call, credits));
            using var client = new HttpClient(service) { BaseAddress = new Uri("http://twin/") };
            // No cases, so the wallets are the workflow's own: ids 1 and 2.
            var report = await suite.RunAsync(client, new RegressionOptions { Include = _ => false });
            return report.Workflows.Should().ContainSingle(w => w.Name == "Moves: moveMoney").Subject;
        }

        var kept = await Run(credits: true);
        kept.Skipped.Should().BeNull();
        kept.Exchanges.Select(e => e.Status).Should().Equal(201, 201, 201, 200);
        kept.Findings.Should().BeEmpty("opening a wallet is excepted, and the move credits what it debits");

        var finding = (await Run(credits: false)).Findings.Should().ContainSingle("only the move loses money").Subject;
        finding.Check.Should().Be(Checks.TotalConserved);
        finding.Subject.Should().Be("Moves: moveMoney, step move, the total of Wallet.balance conserved");
        finding.Message.Should().Contain("move changed the total of Wallet.balance from 50.00 to 45.00");
    }

    /// <summary>Owned code for a move: debits the source, and credits the target unless told not to.</summary>
    private static TwinAnswer? Move(TwinCall call, bool credits)
    {
        var wallets = call.Resources.GetValueOrDefault("/wallets") ?? [];
        var from = wallets.FirstOrDefault(w => w["id"]?.ToJsonString() == call.Body?["from"]?.ToJsonString());
        var to = wallets.FirstOrDefault(w => w["id"]?.ToJsonString() == call.Body?["to"]?.ToJsonString());
        if (from is null || to is null)
        {
            return null;
        }

        var amount = decimal.Parse(call.Body!["amount"]!.GetValue<string>(), CultureInfo.InvariantCulture);
        from["balance"] = (decimal.Parse(from["balance"]!.GetValue<string>(), CultureInfo.InvariantCulture) - amount).ToString("0.00", CultureInfo.InvariantCulture);
        var effects = new List<TwinEffect> { TwinEffect.Replace("/wallets", from["id"]!.ToString(), from) };
        if (credits)
        {
            to["balance"] = (decimal.Parse(to["balance"]!.GetValue<string>(), CultureInfo.InvariantCulture) + amount).ToString("0.00", CultureInfo.InvariantCulture);
            effects.Add(TwinEffect.Replace("/wallets", to["id"]!.ToString(), to));
        }

        // The resources are copies: the debit and credit change the twin only as the effects they're declared as.
        return new TwinAnswer(201, call.Body!.DeepClone()) { Effects = effects };
    }
}
