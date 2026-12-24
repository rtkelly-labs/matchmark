using Xunit;

namespace Matchmark.Testing.XunitV3;

/// <summary>
/// A base for xUnit v3 test classes that test a consumer against a session host: before each test it starts a session
/// named after the test (<see cref="MatchmarkSession.IdFor"/>), with the seed, pathways, copy and scenario the class
/// gives, and after it ends the session. With <see cref="RequireComplete"/>, a test whose session report isn't complete
/// fails, with the report's reasons.
/// </summary>
public abstract class MatchmarkSessionFixture : IAsyncLifetime
{
    private MatchmarkSession? _session;

    /// <summary>The control client: the session host's address.</summary>
    protected abstract HttpClient Control { get; }

    /// <summary>The current test's session.</summary>
    protected MatchmarkSession Session => _session ?? throw new InvalidOperationException("The session starts before each test.");

    /// <summary>The seed for each test's session; none by default.</summary>
    protected virtual object? Seed => null;

    /// <summary>The pathways each test's session requires; none by default.</summary>
    protected virtual IEnumerable<string>? Pathways => null;

    /// <summary>The copy each session uses: the twin by default.</summary>
    protected virtual string Copy => SessionCopy.Twin;

    /// <summary>Expected calls for each test's session; none by default.</summary>
    protected virtual Matchmark.Fakes.Scenario? Scenario => null;

    /// <summary>Whether a test fails when its session's report isn't complete (pathways covered, scenario kept, no invalid calls).</summary>
    protected virtual bool RequireComplete => false;

    /// <summary>Starts the test's session. An override calls this first.</summary>
    public virtual async ValueTask InitializeAsync()
    {
        var test = TestContext.Current.Test ?? throw new InvalidOperationException("A session is named after a running test, and there is none.");
        // The test's id as well as its name, which another class's test may share. Not cancelled with the test: the host could
        // have started a session by then that nothing here would end.
        _session = await MatchmarkSession.StartAsync(Control, MatchmarkSession.IdFor($"{test.TestDisplayName} {test.UniqueID}"), Seed, Pathways, Copy, Scenario,
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Checks the session's report, if the class requires it complete, and ends the session. An override calls this last.</summary>
    public virtual async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_session is null)
        {
            return;
        }

        try
        {
            // A test that failed or was skipped keeps its own result.
            if (RequireComplete && TestContext.Current.TestState?.Result is null or TestResult.Passed)
            {
                var report = await _session.ReportAsync().ConfigureAwait(false);
                if (!report.Complete)
                {
                    throw new IncompleteSessionException($"The session '{_session.Id}' isn't complete: {string.Join("; ", report.Reasons)}");
                }
            }
        }
        finally
        {
            await _session.DisposeAsync().ConfigureAwait(false);
            _session = null;
        }
    }
}
