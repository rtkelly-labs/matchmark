using System.Globalization;
using Matchmark.Conformance;
using Matchmark.Generator;
using Matchmark.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Matchmark.Cli;

/// <summary><c>twin</c> serves a stateful fake of a spec; <c>fidelity</c> measures a fake against the real API.</summary>
internal static class TwinCommands
{
    public const string TwinUsage = """
        usage: matchmark twin <spec> [--overlay <file>]... [--urls <url>]

          Serves a twin of the API: a stateful fake from the spec alone. /pets and /pets/{petId} are one collection, so
          what is created can be read, listed, changed and deleted; requests are checked as the spec says. For a frontend
          to work against before the API exists. Default URL: http://localhost:5080.
        """;

    public const string FidelityUsage = """
        usage: matchmark fidelity <spec> <real url | recording.json> <fake url> [--overlay <file>]... [--floor <percent>] [--record <file>]
                                  [--tasks <file>] [--gate <file>] [--held-out <percent>]

          Runs the suite generated from the spec against the real API and against a fake (a twin, say), both from the
          same starting state, and reports the share of steps that answer the same, per operation. Exits 1 below --floor.
          --record saves the real API's answers; given in place of its URL, a recording is replayed, so a PR build needs
          neither the real API nor its credentials.
          --tasks   writes each mismatch as a task (the step, both answers, where they differ) for whoever writes the
                    fake's behaviour, as JSON
          --gate    judges a change to the fake on the held-out part of the run (--held-out percent of its sequences,
                    30 by default), which --tasks leaves out: exits 1 unless the held-out score rose and no operation
                    fell since the scores kept in <file>, and keeps the new scores there when it passes
        """;

    public static async Task<int> TwinAsync(string[] args, TextWriter output, CancellationToken cancellationToken = default)
    {
        if (args.Length < 1)
        {
            await output.WriteLineAsync(TwinUsage).ConfigureAwait(false);
            return 2;
        }

        var spec = await Spec(args, cancellationToken).ConfigureAwait(false);
        var builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls(Option(args, "--urls") ?? "http://localhost:5080");
        var app = builder.Build();
        _ = app.UseMatchmarkTwin(spec);
        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"A twin of {args[0]} is listening on {string.Join(", ", app.Urls)}. Ctrl+C stops it.").ConfigureAwait(false);
        await Microsoft.Extensions.Hosting.HostingAbstractionsHostExtensions.WaitForShutdownAsync(app, cancellationToken).ConfigureAwait(false);
        return 0;
    }

    public static async Task<int> FidelityAsync(string[] args, TextWriter output, CancellationToken cancellationToken = default)
    {
        var recorded = args.Length >= 3 && File.Exists(args[1]);
        Uri? real = null;
        if (args.Length < 3 || !recorded && !Uri.TryCreate(Slash(args[1]), UriKind.Absolute, out real) || !Uri.TryCreate(Slash(args[2]), UriKind.Absolute, out var fake))
        {
            await output.WriteLineAsync(FidelityUsage).ConfigureAwait(false);
            return 2;
        }

        var suite = RegressionSuite.FromJson(await Spec(args, cancellationToken).ConfigureAwait(false));
        using var fakeClient = new HttpClient { BaseAddress = fake };
        FidelityReport fidelity;
        FidelityRecording expected;
        RegressionReport run;
        try
        {
            if (recorded)
            {
                expected = FidelityRecording.FromJson(await File.ReadAllTextAsync(args[1], cancellationToken).ConfigureAwait(false));
            }
            else
            {
                using var realClient = new HttpClient { BaseAddress = real };
                expected = RegressionReport.Record(await suite.RunAsync(realClient, cancellationToken: cancellationToken).ConfigureAwait(false));
                if (Option(args, "--record") is { } recording)
                {
                    await File.WriteAllTextAsync(recording, expected.ToJson(), cancellationToken).ConfigureAwait(false);
                }
            }

            run = await suite.RunAsync(fakeClient, cancellationToken: cancellationToken).ConfigureAwait(false);
            fidelity = run.Fidelity(expected);
        }
        catch (HttpRequestException e)
        {
            await output.WriteLineAsync($"error: an API can't be reached: {e.Message}").ConfigureAwait(false);
            return 2;
        }

        FidelityReport? heldOut = null;
        if (Option(args, "--gate") is not null)
        {
            var share = Option(args, "--held-out") is { } held && int.TryParse(held, NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p <= 100 ? p : 30;
            var (training, judged) = FidelityLoop.Split(expected, share);
            fidelity = run.Fidelity(training);
            heldOut = run.Fidelity(judged);
        }

        await output.WriteLineAsync(fidelity.ToString()).ConfigureAwait(false);
        if (Option(args, "--tasks") is { } tasks)
        {
            await File.WriteAllTextAsync(tasks, System.Text.Json.JsonSerializer.Serialize(fidelity.Tasks, Json), cancellationToken).ConfigureAwait(false);
        }

        if (heldOut is not null && Option(args, "--gate") is { } gate)
        {
            // Only the held-out scores are shown and kept: its mismatches would make it training.
            await output.WriteLineAsync($"Held out: {heldOut.Matched}/{heldOut.Steps} steps match ({heldOut.Score * 100:0.#}%).").ConfigureAwait(false);
            if (File.Exists(gate))
            {
                var kept = System.Text.Json.JsonSerializer.Deserialize<List<OperationFidelity>>(await File.ReadAllTextAsync(gate, cancellationToken).ConfigureAwait(false), Json) ?? [];
                var verdict = FidelityLoop.Judge(new FidelityReport(kept, []), heldOut);
                await output.WriteLineAsync(verdict.ToString()).ConfigureAwait(false);
                if (!verdict.Keep)
                {
                    return 1;
                }
            }

            await File.WriteAllTextAsync(gate, System.Text.Json.JsonSerializer.Serialize(heldOut.Operations, Json), cancellationToken).ConfigureAwait(false);
        }

        var floor = Option(args, "--floor") is { } text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) ? percent / 100 : 0;
        return fidelity.Score < floor ? 1 : 0;
    }

    private static async Task<string> Spec(string[] args, CancellationToken cancellationToken)
    {
        var overlays = new List<(string, string)>();
        for (var i = 1; i < args.Length - 1; i++)
        {
            if (args[i] == "--overlay")
            {
                overlays.Add((await File.ReadAllTextAsync(args[i + 1], cancellationToken).ConfigureAwait(false), args[i + 1]));
            }
        }

        return SpecJson.Normalize(await File.ReadAllTextAsync(args[0], cancellationToken).ConfigureAwait(false), args[0], out _, overlays);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web) { WriteIndented = true };

    private static string? Option(string[] args, string name)
        => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

    private static string Slash(string url) => url.EndsWith('/') ? url : url + "/";
}
