using System.Text.Json;

namespace Matchmark.Fakes;

/// <summary>Which calls something applies to: an operation, and a test of its arguments. Its description reads like the call.</summary>
public sealed class FakeCallMatcher(string operation, string description, Func<FakeCall, bool> matches)
{
    /// <summary>The operationId of the calls it applies to.</summary>
    public string Operation { get; } = operation;

    /// <summary>The call as a failure message shows it: <c>getPet(petId: 7)</c>.</summary>
    public string Description { get; } = description;

    /// <summary>Whether the call is to the same operation and its arguments pass the test.</summary>
    public bool Matches(FakeCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        return call.Operation == Operation && matches(call);
    }

    /// <summary>The same as <see cref="Description"/>.</summary>
    public override string ToString() => Description;

    /// <summary>"getPet(petId: 7)": how a call or a matcher is shown in messages.</summary>
    public static string Describe(string operation, IEnumerable<(string Name, object? Value)> arguments)
        => $"{operation}({string.Join(", ", arguments.Select(a => $"{a.Name}: {Show(a.Value)}"))})";

    /// <summary>A received call, shown the way a matcher is, so a message can set the two side by side.</summary>
    public static string Describe(FakeCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        return Describe(call.Operation, call.Arguments.Select(a => (a.Key, a.Value)));
    }

    private static string Show(object? value) => value switch
    {
        null => "null",
        string s => JsonSerializer.Serialize(s),
        IFormattable f when value.GetType().IsPrimitive => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => JsonSerializer.Serialize(value, value.GetType(), JsonSerializerOptions.Web),
    };
}

/// <summary>
/// One <c>Given</c>: the calls it applies to and the answers it gives, in order. After the last answer it keeps giving
/// the last one, so <c>Returns.Ok().Then.NotFound()</c> answers 200 once and 404 from then on.
/// </summary>
public sealed class FakeRule(FakeCallMatcher matcher)
{
    private readonly object _gate = new();
    private readonly List<Func<object?>> _answers = [];
    private int _given;

    /// <summary>The calls this rule answers.</summary>
    public FakeCallMatcher Matcher { get; } = matcher;

    /// <summary>False while a <c>Given</c> has no <c>Returns</c> yet; such a rule is passed over.</summary>
    public bool HasAnswers
    {
        get
        {
            lock (_gate)
            {
                return _answers.Count > 0;
            }
        }
    }

    /// <summary>
    /// Adds the answer that follows the ones given so far. It's made anew for each call that gets it.
    /// </summary>
    public void Add(Func<object?> answer)
    {
        lock (_gate)
        {
            _answers.Add(answer);
        }
    }

    /// <summary>
    /// The answer to the next call, moving on to the one after it. Only for a rule that <see cref="HasAnswers"/>.
    /// </summary>
    public object? Next()
    {
        lock (_gate)
        {
            var answer = _answers[Math.Min(_given, _answers.Count - 1)];
            _given++;
            return answer();
        }
    }
}

/// <summary>A fake's rules. The latest matching rule wins, so a test can override an earlier, broader one.</summary>
public sealed class FakeRuleSet
{
    private readonly object _gate = new();
    private readonly List<FakeRule> _rules = [];

    /// <summary>Calls no rule matches fail, instead of getting the default answer.</summary>
    public bool NothingElse { get; set; }

    /// <summary>Adds a rule that comes before every earlier one, and returns it to be given its answers.</summary>
    public FakeRule Add(FakeCallMatcher matcher)
    {
        var rule = new FakeRule(matcher);
        lock (_gate)
        {
            _rules.Add(rule);
        }

        return rule;
    }

    /// <summary>The rule that answers a call, or null when none matches.</summary>
    public FakeRule? Find(FakeCall call)
    {
        lock (_gate)
        {
            for (var i = _rules.Count - 1; i >= 0; i--)
            {
                if (_rules[i].HasAnswers && _rules[i].Matcher.Matches(call))
                {
                    return _rules[i];
                }
            }

            return null;
        }
    }

    /// <summary>Forgets every rule, and <see cref="NothingElse"/> with them.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _rules.Clear();
            NothingElse = false;
        }
    }
}
