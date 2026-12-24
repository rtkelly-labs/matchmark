using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matchmark.Specs.Arazzo;

// The specification's objects as a document writes them, 1.0 and 1.1 together, read by System.Text.Json. The reader
// checks them for the version declared and makes the ArazzoDocument. Where a string or an object is allowed (an output,
// a criterion's type), the member has the object's type and the string is its Other.
internal sealed record DocumentJson(
    Written<string> Arazzo,
    [property: JsonPropertyName("$self")] Written<string> Self,
    Written<InfoJson> Info,
    WrittenList<SourceJson> SourceDescriptions,
    WrittenList<WorkflowJson> Workflows,
    Written<ComponentsJson> Components) : SpecObject;

internal sealed record InfoJson(Written<string> Title, Written<string> Summary, Written<string> Description, Written<string> Version) : SpecObject;

internal sealed record SourceJson(Written<string> Name, Written<string> Url, Written<string> Type) : SpecObject;

internal sealed record ComponentsJson(
    WrittenMap<JsonSchema> Inputs,
    WrittenMap<ParameterJson> Parameters,
    WrittenMap<ActionJson> SuccessActions,
    WrittenMap<ActionJson> FailureActions) : SpecObject;

internal sealed record WorkflowJson(
    Written<string> WorkflowId,
    Written<string> Summary,
    Written<string> Description,
    Written<JsonSchema> Inputs,
    WrittenList<string> DependsOn,
    WrittenList<StepJson> Steps,
    WrittenList<ActionJson> SuccessActions,
    WrittenList<ActionJson> FailureActions,
    WrittenMap<AnyOr<SelectorJson>> Outputs,
    WrittenList<ParameterJson> Parameters) : SpecObject;

internal sealed record StepJson(
    Written<string> StepId,
    Written<string> Description,
    Written<string> OperationId,
    Written<string> OperationPath,
    Written<string> ChannelPath,
    Written<string> WorkflowId,
    Written<string> Action,
    AnyJson? CorrelationId,
    Written<AnyJson.Number> Timeout,
    WrittenList<string> DependsOn,
    WrittenList<ParameterJson> Parameters,
    Written<RequestBodyJson> RequestBody,
    WrittenList<CriterionJson> SuccessCriteria,
    WrittenList<ActionJson> OnSuccess,
    WrittenList<ActionJson> OnFailure,
    WrittenMap<AnyOr<SelectorJson>> Outputs) : SpecObject;

/// <summary>A Parameter Object, or (it has <c>reference</c>) a Reusable Object.</summary>
internal sealed record ParameterJson(Written<string> Reference, Written<string> Name, Written<string> In, AnyOr<SelectorJson> Value) : SpecObject;

internal sealed record RequestBodyJson(Written<string> ContentType, AnyJson? Payload, WrittenList<ReplacementJson> Replacements) : SpecObject;

internal sealed record ReplacementJson(Written<string> Target, Written<ExpressionTypeJson> TargetSelectorType, AnyJson? Value) : SpecObject;

/// <summary>A Criterion Object; 1.0 writes an expression type's version on the criterion itself.</summary>
internal sealed record CriterionJson(Written<string> Context, Written<string> Condition, Written<ExpressionTypeJson> Type, Written<string> Version) : SpecObject;

internal sealed record SelectorJson(Written<string> Context, Written<string> Selector, Written<ExpressionTypeJson> Type) : SpecObject;

internal sealed record ExpressionTypeJson(Written<string> Type, Written<string> Version) : SpecObject;

/// <summary>A Success or Failure Action Object, or (it has <c>reference</c>) a Reusable Object.</summary>
internal sealed record ActionJson(
    Written<string> Reference,
    Written<string> Name,
    Written<string> Type,
    Written<string> WorkflowId,
    Written<string> StepId,
    Written<AnyJson.Number> RetryAfter,
    Written<AnyJson.Number> RetryLimit,
    WrittenList<AnyOr<ParameterJson>> Parameters,
    WrittenList<CriterionJson> Criteria) : SpecObject;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, MaxDepth = Documents.MaxDepth, GenerationMode = JsonSourceGenerationMode.Metadata,
    Converters =
    [
        typeof(ReadsSchemas),
        typeof(Reads<DocumentJson>), typeof(Reads<InfoJson>), typeof(Reads<SourceJson>), typeof(Reads<ComponentsJson>),
        typeof(Reads<WorkflowJson>), typeof(Reads<StepJson>), typeof(Reads<ParameterJson>), typeof(Reads<RequestBodyJson>),
        typeof(Reads<ReplacementJson>), typeof(Reads<CriterionJson>), typeof(Reads<SelectorJson>), typeof(Reads<ExpressionTypeJson>),
        typeof(Reads<ActionJson>), typeof(Reads<AnyOr<SelectorJson>>), typeof(Reads<AnyOr<ParameterJson>>),
    ])]
[JsonSerializable(typeof(Written<DocumentJson>))]
[JsonSerializable(typeof(DocumentJson))]
[JsonSerializable(typeof(InfoJson))]
[JsonSerializable(typeof(SourceJson))]
[JsonSerializable(typeof(ComponentsJson))]
[JsonSerializable(typeof(WorkflowJson))]
[JsonSerializable(typeof(StepJson))]
[JsonSerializable(typeof(ParameterJson))]
[JsonSerializable(typeof(RequestBodyJson))]
[JsonSerializable(typeof(ReplacementJson))]
[JsonSerializable(typeof(CriterionJson))]
[JsonSerializable(typeof(SelectorJson))]
[JsonSerializable(typeof(ExpressionTypeJson))]
[JsonSerializable(typeof(ActionJson))]
[JsonSerializable(typeof(JsonSchema))]
[JsonSerializable(typeof(Discriminator))]
[JsonSerializable(typeof(ExternalDocs))]
internal sealed partial class ArazzoJsonContext : JsonSerializerContext;
