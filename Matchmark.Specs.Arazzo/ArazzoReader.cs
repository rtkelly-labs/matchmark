using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Matchmark.Specs.Arazzo;

/// <summary>
/// Reads an Arazzo document as the specification's text and schemas define it (specs/arazzo), for the version it
/// declares: 1.0, or 1.1 (AsyncAPI steps and sources, <c>$self</c>, step <c>dependsOn</c>, selectors, expression types,
/// workflow parameters to actions). Every problem is reported at its JSON pointer; a document with none is valid.
/// </summary>
public static class ArazzoReader
{
    private static readonly string[] CriterionTypes = ["simple", "regex", "jsonpath", "xpath"];

    private static readonly Regex VersionPattern = new Regex(@"^1\.(?<minor>[01])\.\d+(-.+)?$", RegexOptions.CultureInvariant);
    private static readonly Regex SourceName = new Regex(@"^[A-Za-z0-9_\-]+$", RegexOptions.CultureInvariant);
    private static readonly Regex OutputName = new Regex(@"^[a-zA-Z0-9\.\-_]+$", RegexOptions.CultureInvariant);
    private static readonly Regex LocalStep = new Regex(@"^(?!\$).+$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
    private static readonly Regex WorkflowStep = new Regex(@"^\$workflows\.[^.]+\.steps\.[^.]+$", RegexOptions.CultureInvariant);
    private static readonly Regex SourceStep = new Regex(@"^\$sourceDescriptions\.[^.]+\.[^.]+\.steps\.[^.]+$", RegexOptions.CultureInvariant);

    public static ReadResult<ArazzoDocument> Read(string text, string path)
    {
        var json = Documents.ToJson(text, path);
        return json.Document is null ? new ReadResult<ArazzoDocument>(null, json.Problems) : Read(json.Document);
    }

    public static ReadResult<ArazzoDocument> Read(ReadOnlySpan<byte> utf8Json)
        => Documents.Read(utf8Json, ArazzoJsonContext.Default.WrittenDocumentJson, (written, problems) => new Checks(problems).Document(written));

    /// <summary>The checks, for the version read: 1.0 or 1.1.</summary>
    private sealed class Checks
    {
        private readonly Shape _shape;
        private bool _v11;

        public Checks(List<Problem> problems) => _shape = new Shape(problems);

        public ArazzoDocument? Document(Written<DocumentJson> written)
        {
            if (_shape.Object(written, string.Empty, "An Arazzo document") is not { } root)
            {
                return null;
            }

            var version = _shape.String(root.Arazzo, "arazzo", string.Empty, required: true);
            if (version is not null)
            {
                var match = VersionPattern.Match(version);
                _v11 = match.Groups["minor"].Value == "1";
                if (!match.Success)
                {
                    _shape.Add("/arazzo", $"'{version}' isn't an Arazzo version this reader knows: 1.0.x or 1.1.x.");
                }
            }

            _shape.Only(root, string.Empty, "An Arazzo document", ["arazzo", "info", "sourceDescriptions", "workflows", "components", .. In11("$self")]);
            var self = _v11 ? _shape.String(root.Self, "$self", string.Empty) : null;
            if (self is not null && self.Contains("#"))
            {
                _shape.Add("/$self", "'$self' refers to a whole document, so it can't have a fragment ('#').");
            }

            var title = Info(root.Info);
            var sources = List(root.SourceDescriptions, "sourceDescriptions", string.Empty, Source, required: true, minimum: 1);
            var workflows = List(root.Workflows, "workflows", string.Empty, Workflow, required: true, minimum: 1);
            var components = Components(root.Components);
            return version is null || title is null || sources is null || workflows is null
                ? null
                : new ArazzoDocument(version, self, title, sources, workflows, components, root.Extensions);
        }

        private string[] In11(params string[] names) => _v11 ? names : [];

        private string? Info(Written<InfoJson> written)
        {
            if (!written.IsPresent)
            {
                _shape.Add(string.Empty, "'info' is required.");
                return null;
            }

            if (_shape.Object(written, "/info", "'info'") is not { } info)
            {
                return null;
            }

            _shape.Only(info, "/info", "The Info Object", "title", "summary", "description", "version");
            _shape.String(info.Summary, "summary", "/info");
            _shape.String(info.Description, "description", "/info");
            var version = _shape.String(info.Version, "version", "/info", required: true);
            var title = _shape.String(info.Title, "title", "/info", required: true);
            return version is null ? null : title;
        }

        /// <summary>A list of unique items, each read by <paramref name="item"/>; null when it's missing or isn't one.</summary>
        private List<TItem>? List<T, TItem>(WrittenList<T> written, string field, string pointer, Func<Written<T>, string, TItem?> item, bool required = false, int minimum = 0)
            where T : notnull
            where TItem : class
        {
            if (!written.IsPresent)
            {
                if (required)
                {
                    _shape.Add(pointer, $"'{field}' is required.");
                }

                return null;
            }

            var at = Pointer.Join(pointer, field);
            if (written.Kind != JsonValueKind.Array)
            {
                _shape.Add(at, $"'{field}' must be an array.");
                return null;
            }

            if (written.Items.Count < minimum)
            {
                _shape.Add(at, $"'{field}' must hold at least {minimum}.");
            }

            _shape.Unique(written, at, field);
            return [.. written.Items.Select((w, i) => item(w, Pointer.Join(at, i))).OfType<TItem>()];
        }

        private ArazzoSource? Source(Written<SourceJson> written, string pointer)
        {
            if (_shape.Object(written, pointer, "A Source Description Object") is not { } source)
            {
                return null;
            }

            _shape.Only(source, pointer, "A Source Description Object", "name", "url", "type");
            var name = _shape.String(source.Name, "name", pointer, required: true);
            if (name is not null && !SourceName.IsMatch(name))
            {
                _shape.Add(Pointer.Join(pointer, "name"), $"'{name}' isn't a source name: letters, digits, '_' and '-' only.");
            }

            var url = _shape.String(source.Url, "url", pointer, required: true);
            var type = Enum(source.Type, "type", pointer, ["arazzo", "openapi", .. In11("asyncapi")]);
            return name is null || url is null ? null : new ArazzoSource(name, url, type);
        }

        /// <summary>A string that must be one of <paramref name="values"/>.</summary>
        private string? Enum(Written<string> written, string field, string pointer, params string[] values)
        {
            if (!written.IsPresent || Array.IndexOf(values, written.Value) >= 0)
            {
                return written.Value;
            }

            _shape.Add(Pointer.Join(pointer, field), $"'{field}' must be one of {string.Join(", ", values)}.");
            return null;
        }

        /// <summary>A number that <paramref name="holds"/>, or a problem: it must be <paramref name="what"/>.</summary>
        private decimal? Number(Written<AnyJson.Number> written, string field, string pointer, Func<decimal, bool> holds, string what)
        {
            if (written.Value?.Decimal is { } value && holds(value))
            {
                return value;
            }

            if (written.IsPresent)
            {
                _shape.Add(Pointer.Join(pointer, field), $"'{field}' must be {what}.");
            }

            return null;
        }

        private ArazzoWorkflow? Workflow(Written<WorkflowJson> written, string pointer)
        {
            if (_shape.Object(written, pointer, "A Workflow Object") is not { } workflow)
            {
                return null;
            }

            _shape.Only(workflow, pointer, "A Workflow Object", "workflowId", "summary", "description", "inputs", "dependsOn", "steps", "successActions", "failureActions", "outputs", "parameters");
            var id = _shape.String(workflow.WorkflowId, "workflowId", pointer, required: true);
            _shape.String(workflow.Summary, "summary", pointer);
            _shape.String(workflow.Description, "description", pointer);
            if (workflow.Inputs.IsPresent)
            {
                JsonSchemaShape.Check(_shape, workflow.Inputs, Pointer.Join(pointer, "inputs"));
            }

            var dependsOn = List(workflow.DependsOn, "dependsOn", pointer, DependsOn);
            var steps = List(workflow.Steps, "steps", pointer, Step, required: true, minimum: 1);
            var onSuccess = List(workflow.SuccessActions, "successActions", pointer, SuccessAction);
            var onFailure = List(workflow.FailureActions, "failureActions", pointer, FailureAction);
            var outputs = Outputs(workflow.Outputs, pointer);
            var parameters = List(workflow.Parameters, "parameters", pointer, (item, at) => ParameterOrReusable(item, at, needsIn: false));
            return id is null || steps is null
                ? null
                : new ArazzoWorkflow(id, workflow.Inputs, steps, dependsOn ?? [], parameters ?? [], onSuccess ?? [], onFailure ?? [], outputs, workflow.Extensions);
        }

        private string? DependsOn(Written<string> written, string pointer)
        {
            if (written.Value is null)
            {
                _shape.Add(pointer, "Each of 'dependsOn' must be a string.");
            }

            return written.Value;
        }

        private string? StepDependsOn(Written<string> written, string pointer)
        {
            var step = DependsOn(written, pointer);
            if (step is not null && !(LocalStep.IsMatch(step) || WorkflowStep.IsMatch(step) || SourceStep.IsMatch(step)))
            {
                _shape.Add(pointer, $"'{step}' isn't a step: a stepId, $workflows.<workflowId>.steps.<stepId>, or $sourceDescriptions.<name>.<workflowId>.steps.<stepId>.");
            }

            return step;
        }

        private Dictionary<string, ArazzoValue> Outputs(WrittenMap<AnyOr<SelectorJson>> written, string pointer)
        {
            var outputs = new Dictionary<string, ArazzoValue>(StringComparer.Ordinal);
            if (!written.IsPresent)
            {
                return outputs;
            }

            var at = Pointer.Join(pointer, "outputs");
            if (written.Kind != JsonValueKind.Object)
            {
                _shape.Add(at, "'outputs' must be an object.");
                return outputs;
            }

            foreach (var (name, output) in written.Entries)
            {
                var key = Pointer.Join(at, name);
                switch (output.Value.Any)
                {
                    // The schema checks only the keys that match its pattern, so any other is kept as it was written.
                    case { } any when any is AnyJson.Text || !OutputName.IsMatch(name):
                        outputs[name] = new ArazzoValue.Literal(any);
                        break;
                    case AnyJson.Object when _v11:
                        if (Selector(output.Value.As, key) is { } selected)
                        {
                            outputs[name] = selected;
                        }

                        break;
                    default:
                        _shape.Add(key, _v11 ? "An output must be a runtime expression (a string) or a Selector Object." : "An output must be a runtime expression (a string).");
                        break;
                }
            }

            return outputs;
        }

        private ArazzoStep? Step(Written<StepJson> written, string pointer)
        {
            if (_shape.Object(written, pointer, "A Step Object") is not { } step)
            {
                return null;
            }

            // Which step it is: a workflow step names a workflowId; a 1.1 AsyncAPI step has an action; any other calls an
            // OpenAPI operation. The schema's alternatives are disjoint in exactly these fields.
            var kind = step.WorkflowId.IsPresent ? StepKind.Workflow : _v11 && step.Action.IsPresent ? StepKind.Message : StepKind.Operation;
            (string What, string[] Own) known = kind switch
            {
                StepKind.Workflow => ("A workflow step", ["workflowId"]),
                StepKind.Message => ("An AsyncAPI step", ["operationId", "channelPath", "correlationId", "action"]),
                _ => ("An OpenAPI step", ["operationId", "operationPath"]),
            };
            _shape.Only(step, pointer, known.What, ["stepId", "description", "parameters", "requestBody", "successCriteria", "onSuccess", "onFailure", "outputs", .. In11("timeout", "dependsOn"), .. known.Own]);

            var id = _shape.String(step.StepId, "stepId", pointer, required: true);
            _shape.String(step.Description, "description", pointer);
            var timeout = _v11 ? Number(step.Timeout, "timeout", pointer, IsWhole, "an integer") : null;
            var dependsOn = _v11 ? List(step.DependsOn, "dependsOn", pointer, StepDependsOn, minimum: 1) : null;
            var action = kind == StepKind.Message ? Enum(step.Action, "action", pointer, "send", "receive") : null;
            var target = kind switch
            {
                StepKind.Workflow => _shape.String(step.WorkflowId, "workflowId", pointer, required: true) is { } workflow ? new ArazzoTarget.WorkflowId(workflow) : null,
                StepKind.Message => ExactlyOne(pointer, (step.OperationId, "operationId", n => new ArazzoTarget.OperationId(n)), (step.ChannelPath, "channelPath", n => new ArazzoTarget.ChannelPath(n))),
                _ => ExactlyOne(pointer, (step.OperationId, "operationId", n => new ArazzoTarget.OperationId(n)), (step.OperationPath, "operationPath", n => new ArazzoTarget.OperationPath(n))),
            };
            if (kind == StepKind.Message && step.CorrelationId is AnyJson.Null)
            {
                _shape.Add(Pointer.Join(pointer, "correlationId"), "'correlationId' can't be null.");
            }

            if (step.CorrelationId is not null && action == "send")
            {
                _shape.Add(Pointer.Join(pointer, "correlationId"), "'correlationId' is only for a step that receives.");
            }

            var parameters = List(step.Parameters, "parameters", pointer, (item, at) => ParameterOrReusable(item, at, needsIn: kind != StepKind.Workflow));
            var body = step.RequestBody.IsPresent ? RequestBody(step.RequestBody, Pointer.Join(pointer, "requestBody")) : null;
            var criteria = List(step.SuccessCriteria, "successCriteria", pointer, Criterion, minimum: 1);
            var onSuccess = List(step.OnSuccess, "onSuccess", pointer, SuccessAction);
            var onFailure = List(step.OnFailure, "onFailure", pointer, FailureAction);
            var outputs = Outputs(step.Outputs, pointer);
            return id is null || target is null
                ? null
                : new ArazzoStep(id, kind, target, action, step.CorrelationId, timeout, dependsOn ?? [], parameters ?? [], body, criteria ?? [], onSuccess ?? [], onFailure ?? [], outputs, step.Extensions);
        }

        private static bool IsWhole(decimal value) => value == decimal.Truncate(value);

        /// <summary>Exactly one of two members, a string: the one given.</summary>
        private ArazzoTarget? ExactlyOne(
            string pointer, (Written<string> Written, string Field, Func<string, ArazzoTarget> Of) first, (Written<string> Written, string Field, Func<string, ArazzoTarget> Of) second)
        {
            var a = _shape.String(first.Written, first.Field, pointer);
            var b = _shape.String(second.Written, second.Field, pointer);
            if (first.Written.IsPresent != second.Written.IsPresent)
            {
                return a is not null ? first.Of(a) : b is not null ? second.Of(b) : null;
            }

            _shape.Add(pointer, first.Written.IsPresent ? $"A step has '{first.Field}' or '{second.Field}', not both." : $"A step needs '{first.Field}' or '{second.Field}'.");
            return null;
        }

        /// <summary>A Reusable Object (it has <c>reference</c>) or a Parameter Object; an operation's parameters need <c>in</c>.</summary>
        private ArazzoParameter? ParameterOrReusable(Written<ParameterJson> written, string pointer, bool needsIn)
        {
            if (written.Value is { Reference.IsPresent: true } reusable)
            {
                return Reusable(reusable, reusable.Reference, pointer) is { } reference ? new ArazzoParameter.Reused(reference, reusable.Value.Any) : null;
            }

            var parameter = Parameter(written, pointer);
            if (needsIn && written.Value is { In.IsPresent: false })
            {
                _shape.Add(pointer, "An operation's parameter needs 'in'.");
            }

            return parameter;
        }

        /// <summary>A parameter the specification's schema leaves unchecked: one that's wrong isn't a problem, and is kept as it was written.</summary>
        private static ArazzoParameter UncheckedParameter(Written<AnyOr<ParameterJson>> written, string pointer)
        {
            var problems = new List<Problem>();
            var parameter = new Checks(problems) { _v11 = true }.ParameterOrReusable(written.Value.As, pointer, needsIn: false);
            return problems.Count == 0 && parameter is not null ? parameter : new ArazzoParameter.Unchecked(written.Value.Any!);
        }

        /// <summary>A Reusable Object: <c>reference</c>, and a <c>value</c> where a parameter is referred to; nothing else, extensions included.</summary>
        private string? Reusable(SpecObject written, Written<string> reference, string pointer)
        {
            _shape.Exactly(written, pointer, "A Reusable Object", "reference", "value");
            return _shape.String(reference, "reference", pointer, required: true);
        }

        private ArazzoParameter.Given? Parameter(Written<ParameterJson> written, string pointer)
        {
            if (_shape.Object(written, pointer, "A Parameter Object") is not { } parameter)
            {
                return null;
            }

            _shape.Only(parameter, pointer, "A Parameter Object", "name", "in", "value");
            var name = _shape.String(parameter.Name, "name", pointer, required: true);
            var place = Enum(parameter.In, "in", pointer, _v11 ? ["path", "query", "querystring", "header", "cookie", "channel"] : ["path", "query", "header", "cookie"]);
            ArazzoValue? value = null;
            if (parameter.Value.Any is not { } any)
            {
                _shape.Add(pointer, "'value' is required.");
            }
            else
            {
                // 1.1: a parameter's value is a literal that isn't an object, or a Selector Object.
                value = _v11 && any is AnyJson.Object ? Selector(parameter.Value.As, Pointer.Join(pointer, "value")) : new ArazzoValue.Literal(any);
            }

            return name is null || value is null ? null : new ArazzoParameter.Given(name, place, value);
        }

        private ArazzoRequestBody? RequestBody(Written<RequestBodyJson> written, string pointer)
        {
            if (_shape.Object(written, pointer, "A Request Body Object") is not { } body)
            {
                return null;
            }

            _shape.Only(body, pointer, "A Request Body Object", "contentType", "payload", "replacements");
            var contentType = _shape.String(body.ContentType, "contentType", pointer);
            return new ArazzoRequestBody(contentType, body.Payload, List(body.Replacements, "replacements", pointer, Replacement) ?? []);
        }

        private ArazzoReplacement? Replacement(Written<ReplacementJson> written, string pointer)
        {
            if (_shape.Object(written, pointer, "A Payload Replacement Object") is not { } replacement)
            {
                return null;
            }

            _shape.Only(replacement, pointer, "A Payload Replacement Object", ["target", "value", .. In11("targetSelectorType")]);
            var target = _shape.String(replacement.Target, "target", pointer, required: true);
            var type = _v11 && replacement.TargetSelectorType.IsPresent ? SelectorType(replacement.TargetSelectorType, Pointer.Join(pointer, "targetSelectorType")) : null;
            if (replacement.Value is null)
            {
                _shape.Add(pointer, "'value' is required.");
            }
            else if (!_v11 && replacement.Value is not AnyJson.Text)
            {
                _shape.Add(Pointer.Join(pointer, "value"), "'value' must be a string.");
            }

            return target is null || replacement.Value is null ? null : new ArazzoReplacement(target, type, replacement.Value);
        }

        /// <summary>A Criterion Object: a condition, its context, and the type of condition (and, 1.0, an expression type on it).</summary>
        private ArazzoCriterion? Criterion(Written<CriterionJson> written, string pointer)
        {
            if (_shape.Object(written, pointer, "A Criterion Object") is not { } criterion)
            {
                return null;
            }

            var condition = _shape.String(criterion.Condition, "condition", pointer, required: true);
            var context = _shape.String(criterion.Context, "context", pointer);
            if (criterion.Type.IsPresent && !criterion.Context.IsPresent)
            {
                _shape.Add(pointer, "A criterion with a 'type' needs a 'context'.");
            }

            var type = _v11 ? CriterionType11(criterion, pointer) : CriterionType10(criterion, pointer);
            return condition is null ? null : new ArazzoCriterion(condition, context, type);
        }

        /// <summary>1.1: one of the names, or an Expression Type Object.</summary>
        private ArazzoExpressionType? CriterionType11(CriterionJson criterion, string pointer)
        {
            _shape.Only(criterion, pointer, "A Criterion Object", "context", "condition", "type");
            if (criterion.Type.Value is not null)
            {
                return ExpressionType(criterion.Type, Pointer.Join(pointer, "type"));
            }

            var name = Enum(new Written<string>(criterion.Type.Kind, (criterion.Type.Other as AnyJson.Text)?.Value), "type", pointer, CriterionTypes);
            return name is null ? null : new ArazzoExpressionType(name, null);
        }

        /// <summary>1.0: one of the names; or the criterion is itself an expression type, with a version.</summary>
        private ArazzoExpressionType? CriterionType10(CriterionJson criterion, string pointer)
        {
            var name = (criterion.Type.Other as AnyJson.Text)?.Value;
            var typed = (name, criterion.Version.Value) is ("jsonpath", "draft-goessner-dispatch-jsonpath-00") or ("xpath", "xpath-10" or "xpath-20" or "xpath-30");
            if (criterion.Type.IsPresent && Array.IndexOf(CriterionTypes, name) < 0)
            {
                _shape.Add(Pointer.Join(pointer, "type"), "'type' must be simple, regex, jsonpath or xpath (or jsonpath or xpath with a 'version').");
            }

            _shape.Only(criterion, pointer, "A Criterion Object", typed ? ["context", "condition", "type", "version"] : ["context", "condition", "type"]);
            return name is null ? null : new ArazzoExpressionType(name, typed ? criterion.Version.Value : null);
        }

        /// <summary>1.1's Expression Type Object: a type and its version, from the specification's lists.</summary>
        private ArazzoExpressionType? ExpressionType(Written<ExpressionTypeJson> written, string pointer)
        {
            if (_shape.Object(written, pointer, "An Expression Type Object") is not { } expression)
            {
                return null;
            }

            var type = Enum(expression.Type, "type", pointer, "jsonpath", "xpath", "jsonpointer");
            if (!expression.Type.IsPresent)
            {
                _shape.Add(pointer, "'type' is required.");
            }

            var version = _shape.String(expression.Version, "version", pointer, required: true);
            string[]? allowed = type switch
            {
                "jsonpath" => ["rfc9535", "draft-goessner-dispatch-jsonpath-00"],
                "xpath" => ["xpath-10", "xpath-20", "xpath-30", "xpath-31"],
                "jsonpointer" => ["rfc6901"],
                _ => null,
            };
            if (version is not null && allowed is not null && Array.IndexOf(allowed, version) < 0)
            {
                _shape.Add(Pointer.Join(pointer, "version"), $"A {type} expression's version is one of {string.Join(", ", allowed)}.");
            }

            return type is null ? null : new ArazzoExpressionType(type, version);
        }

        private ArazzoExpressionType? SelectorType(Written<ExpressionTypeJson> written, string pointer)
        {
            if (written.Value is not null)
            {
                return ExpressionType(written, pointer);
            }

            if (written.Other is AnyJson.Text { Value: "jsonpointer" or "jsonpath" or "xpath" } name)
            {
                return new ArazzoExpressionType(name.Value, null);
            }

            _shape.Add(pointer, "A selector type is jsonpointer, jsonpath or xpath, or an Expression Type Object.");
            return null;
        }

        /// <summary>1.1's Selector Object: a context, a selector, and its type.</summary>
        private ArazzoValue.Selected? Selector(Written<SelectorJson> written, string pointer)
        {
            if (_shape.Object(written, pointer, "A Selector Object") is not { } selector)
            {
                return null;
            }

            _shape.Only(selector, pointer, "A Selector Object", "context", "selector", "type");
            var context = _shape.String(selector.Context, "context", pointer, required: true);
            var query = _shape.String(selector.Selector, "selector", pointer, required: true);
            if (!selector.Type.IsPresent)
            {
                _shape.Add(pointer, "'type' is required.");
                return null;
            }

            var type = SelectorType(selector.Type, Pointer.Join(pointer, "type"));
            return context is null || query is null || type is null ? null : new ArazzoValue.Selected(context, query, type);
        }

        private ArazzoAction? SuccessAction(Written<ActionJson> written, string pointer) => ActionOrReusable(written, pointer, success: true);

        private ArazzoAction? FailureAction(Written<ActionJson> written, string pointer) => ActionOrReusable(written, pointer, success: false);

        private ArazzoAction? ActionOrReusable(Written<ActionJson> written, string pointer, bool success)
            => written.Value is not { Reference.IsPresent: true } reusable ? Action(written, pointer, success)
                : Reusable(reusable, reusable.Reference, pointer) is { } reference ? new ArazzoAction.Reused(reference)
                : null;

        /// <summary>A Success or Failure Action Object: <c>end</c>, <c>goto</c> (a workflow or a step), or <c>retry</c>.</summary>
        private ArazzoAction.Given? Action(Written<ActionJson> written, string pointer, bool success)
        {
            var what = success ? "A Success Action Object" : "A Failure Action Object";
            if (_shape.Object(written, pointer, what) is not { } action)
            {
                return null;
            }

            string[] retry = success ? [] : ["retryAfter", "retryLimit"];
            _shape.Only(action, pointer, what, ["name", "type", "workflowId", "stepId", "criteria", .. retry, .. In11("parameters")]);
            var name = _shape.String(action.Name, "name", pointer, required: true);
            if (!action.Type.IsPresent)
            {
                _shape.Add(pointer, "'type' is required.");
            }

            var type = Enum(action.Type, "type", pointer, success ? ["end", "goto"] : ["end", "goto", "retry"]);
            var workflow = _shape.String(action.WorkflowId, "workflowId", pointer);
            var step = _shape.String(action.StepId, "stepId", pointer);
            var jumps = type == "goto" || (!_v11 && !success && type == "retry");
            if (jumps && action.WorkflowId.IsPresent == action.StepId.IsPresent)
            {
                _shape.Add(pointer, $"A {type} action names a 'workflowId' or a 'stepId', exactly one.");
            }

            decimal? after = null;
            decimal? limit = null;
            if (!success)
            {
                after = Number(action.RetryAfter, "retryAfter", pointer, n => n >= 0, "a non-negative number");
                limit = Number(action.RetryLimit, "retryLimit", pointer, n => n >= 0 && IsWhole(n), "a non-negative integer");
                if (!_v11 && type == "retry" && !action.RetryAfter.IsPresent)
                {
                    _shape.Add(pointer, "A retry action needs 'retryAfter'.");
                }
            }

            List<ArazzoParameter>? parameters = null;
            if (_v11 && action.Parameters.IsPresent)
            {
                if (!action.WorkflowId.IsPresent)
                {
                    _shape.Add(Pointer.Join(pointer, "parameters"), "An action passes parameters only to a workflow: it needs 'workflowId'.");
                }

                parameters = List(action.Parameters, "parameters", pointer, UncheckedParameter);
            }

            var criteria = List(action.Criteria, "criteria", pointer, Criterion, minimum: success ? 1 : 0);
            return name is null || type is null ? null : new ArazzoAction.Given(name, type, workflow, step, after, limit, parameters ?? [], criteria ?? []);
        }

        private ArazzoComponents Components(Written<ComponentsJson> written)
        {
            var components = written.IsPresent ? _shape.Object(written, "/components", "'components'") : null;
            if (components is not null)
            {
                _shape.Only(components, "/components", "The Components Object", "inputs", "parameters", "successActions", "failureActions");
            }

            var inputs = new Dictionary<string, Written<JsonSchema>>(StringComparer.Ordinal);
            Section(components?.Inputs, "inputs", (name, schema, at) =>
            {
                JsonSchemaShape.Check(_shape, schema, at);
                inputs[name] = schema;
            });
            var parameters = new Dictionary<string, ArazzoParameter>(StringComparer.Ordinal);
            Section(components?.Parameters, "parameters", (name, written, at) => Keep(parameters, name, Parameter(written, at)));
            var onSuccess = new Dictionary<string, ArazzoAction>(StringComparer.Ordinal);
            Section(components?.SuccessActions, "successActions", (name, written, at) => Keep(onSuccess, name, Action(written, at, success: true)));
            var onFailure = new Dictionary<string, ArazzoAction>(StringComparer.Ordinal);
            Section(components?.FailureActions, "failureActions", (name, written, at) => Keep(onFailure, name, Action(written, at, success: false)));
            return new ArazzoComponents(inputs, parameters, onSuccess, onFailure);
        }

        private static void Keep<T>(Dictionary<string, T> read, string name, T? value)
            where T : class
        {
            if (value is not null)
            {
                read[name] = value;
            }
        }

        private void Section<T>(WrittenMap<T>? written, string field, Action<string, Written<T>, string> entry)
            where T : class
        {
            if (written is not { IsPresent: true } section)
            {
                return;
            }

            var at = Pointer.Join("/components", field);
            if (section.Kind != JsonValueKind.Object)
            {
                _shape.Add(at, $"'components.{field}' must be an object.");
            }

            foreach (var (name, value) in section.Entries)
            {
                var key = Pointer.Join(at, name);
                if (!OutputName.IsMatch(name))
                {
                    _shape.Add(key, $"'{name}' isn't a component name: letters, digits, '.', '-' and '_' only.");
                }

                entry(name, value, key);
            }
        }
    }
}
