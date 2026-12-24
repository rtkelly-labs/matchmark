using System;
using System.Collections.Generic;

namespace Matchmark.Specs.Arazzo;

/// <summary>An Arazzo document, read: its version (<c>arazzo</c>: 1.0.x or 1.1.x), sources, workflows and components.</summary>
/// <param name="Self">1.1's <c>$self</c>.</param>
public sealed record ArazzoDocument(
    string Version,
    string? Self,
    string Title,
    IReadOnlyList<ArazzoSource> Sources,
    IReadOnlyList<ArazzoWorkflow> Workflows,
    ArazzoComponents Components,
    IReadOnlyList<AnyJson.Member> Extensions);

/// <summary>A source description: its name, URL, and type (<c>openapi</c>, <c>arazzo</c>, or 1.1's <c>asyncapi</c>).</summary>
public sealed record ArazzoSource(string Name, string Url, string? Type);

/// <summary>What workflows share, by name.</summary>
public sealed record ArazzoComponents(
    IReadOnlyDictionary<string, Written<JsonSchema>> Inputs,
    IReadOnlyDictionary<string, ArazzoParameter> Parameters,
    IReadOnlyDictionary<string, ArazzoAction> SuccessActions,
    IReadOnlyDictionary<string, ArazzoAction> FailureActions);

/// <param name="Inputs">The JSON Schema of what the workflow is given.</param>
public sealed record ArazzoWorkflow(
    string WorkflowId,
    Written<JsonSchema> Inputs,
    IReadOnlyList<ArazzoStep> Steps,
    IReadOnlyList<string> DependsOn,
    IReadOnlyList<ArazzoParameter> Parameters,
    IReadOnlyList<ArazzoAction> SuccessActions,
    IReadOnlyList<ArazzoAction> FailureActions,
    IReadOnlyDictionary<string, ArazzoValue> Outputs,
    IReadOnlyList<AnyJson.Member> Extensions);

/// <summary>What a step calls: an OpenAPI operation, an AsyncAPI operation or channel (1.1), or another workflow.</summary>
public enum StepKind
{
    Operation,
    Message,
    Workflow,
}

/// <param name="Action">An AsyncAPI step's <c>send</c> or <c>receive</c>.</param>
/// <param name="Timeout">How long the step may take, in milliseconds (1.1).</param>
public sealed record ArazzoStep(
    string StepId,
    StepKind Kind,
    ArazzoTarget Target,
    string? Action,
    AnyJson? CorrelationId,
    decimal? Timeout,
    IReadOnlyList<string> DependsOn,
    IReadOnlyList<ArazzoParameter> Parameters,
    ArazzoRequestBody? RequestBody,
    IReadOnlyList<ArazzoCriterion> SuccessCriteria,
    IReadOnlyList<ArazzoAction> OnSuccess,
    IReadOnlyList<ArazzoAction> OnFailure,
    IReadOnlyDictionary<string, ArazzoValue> Outputs,
    IReadOnlyList<AnyJson.Member> Extensions);

/// <summary>What a step calls, by the member that names it.</summary>
public abstract record ArazzoTarget
{
    private ArazzoTarget(string name) => Name = name;

    public string Name { get; }

    public sealed record OperationId(string Name) : ArazzoTarget(Name);

    public sealed record OperationPath(string Name) : ArazzoTarget(Name);

    public sealed record ChannelPath(string Name) : ArazzoTarget(Name);

    public sealed record WorkflowId(string Name) : ArazzoTarget(Name);
}

/// <summary>A value a document gives: any JSON, whose strings may be runtime expressions, or 1.1's Selector Object.</summary>
public abstract record ArazzoValue
{
    private ArazzoValue()
    {
    }

    public sealed record Literal(AnyJson Value) : ArazzoValue;

    /// <summary>What <paramref name="Query"/> selects in <paramref name="Context"/>.</summary>
    public sealed record Selected(string Context, string Query, ArazzoExpressionType Type) : ArazzoValue;
}

/// <summary>A language a selector or criterion is written in (<c>jsonpath</c>, <c>xpath</c>, ...), and its version when it's given.</summary>
public sealed record ArazzoExpressionType(string Type, string? Version);

/// <summary>A parameter, or a Reusable Object: a reference to one in the components, with a value of its own.</summary>
public abstract record ArazzoParameter
{
    private ArazzoParameter()
    {
    }

    public sealed record Given(string Name, string? In, ArazzoValue Value) : ArazzoParameter;

    public sealed record Reused(string Reference, AnyJson? Value) : ArazzoParameter;

    /// <summary>What an action gives as a parameter and isn't one: the specification's schema allows anything there (1.1).</summary>
    public sealed record Unchecked(AnyJson Value) : ArazzoParameter;
}

public sealed record ArazzoRequestBody(string? ContentType, AnyJson? Payload, IReadOnlyList<ArazzoReplacement> Replacements);

/// <summary>A value put into the payload at <paramref name="Target"/>, a query in <paramref name="TargetType"/> (1.1), else a JSON pointer or XPath.</summary>
public sealed record ArazzoReplacement(string Target, ArazzoExpressionType? TargetType, AnyJson Value);

/// <summary>A condition, on the context when it has one. No type means <c>simple</c>.</summary>
public sealed record ArazzoCriterion(string Condition, string? Context, ArazzoExpressionType? Type);

/// <summary>What to do when a step succeeds or fails, or a Reusable Object: a reference to an action in the components.</summary>
public abstract record ArazzoAction
{
    private ArazzoAction()
    {
    }

    /// <param name="Type"><c>end</c>, <c>goto</c>, or for a failure <c>retry</c>.</param>
    public sealed record Given(
        string Name,
        string Type,
        string? WorkflowId,
        string? StepId,
        decimal? RetryAfter,
        decimal? RetryLimit,
        IReadOnlyList<ArazzoParameter> Parameters,
        IReadOnlyList<ArazzoCriterion> Criteria) : ArazzoAction;

    public sealed record Reused(string Reference) : ArazzoAction;
}
