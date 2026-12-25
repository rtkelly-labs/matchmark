# The model

**Partial: roadmap step 2** (decisions Q10, Q24). The design the generator moves onto before any new output is added.
[Status](#status) says what's moved.

## Why

Today one class, `Emitter`, reads Microsoft.OpenApi's document and writes every output: 3,979 lines, plus 652 in
`EmitterScaffold`. Each output decides again what an operation's outcomes are, how a schema maps to a type, and what is
unsupported. The engine (`Matchmark.Testing`) makes the same decisions a third time over JSON. Every new output
(hosts, versions, adapters) multiplies that, and the copies drift.

The model makes each decision once. Every output, the generator's and the engine's, is a function of it.

```mermaid
flowchart LR
    R["Readers<br/>Microsoft.OpenApi · AsyncAPI SDK<br/>BinkyLabs Arazzo and Overlay"] --> FP["Forward port<br/>to the latest version"]
    FP --> M["The model"]
    M --> C["Contract<br/>types, unions, handlers"]
    M --> S["Server and scaffold"]
    M --> CL["Client"]
    M --> FK["Fake and session host"]
    M --> E["Engine<br/>suite, twin, fidelity"]
    M --> W["Writers<br/>upgrade, write down"]
```

## What it holds

The model holds the latest version of each format (OpenAPI 3.2, AsyncAPI 3.1, Arazzo 1.1, Overlay 1.2). Older inputs
are forward-ported before they reach it.

| Element | Holds | Today it is |
|:--|:--|:--|
| **Api** | name, version, servers, security schemes, operations, channels, schemas, workflows | spread across `Emitter` fields |
| **Operation** | id, method (including `QUERY` and additional operations), path, parameters, body, outcomes, traits, deprecation, links, callbacks | `Emitter.Operation` |
| **Parameter** | name, location (path, query, querystring, header, cookie), schema, required, style | `Emitter.Param` |
| **Body** | media type (JSON, form, text, streamed items), schema, required | `Emitter.Body` |
| **Outcome** | status or range (`4XX`, `default`), case name, body type, headers, streamed item schema, whether it's a success, a redirect or a validation problem | `Emitter.Response` |
| **Schema** | a resolved type: object, union (with or without discriminator), alias, array, map, enum, scalar with format, any JSON; constraints; invariants | Microsoft.OpenApi schemas, interpreted in each output |
| **Trait** | behaviour from standard HTTP or extensions: idempotency key, conditional (If-Match), paging, long-running (202), rate limit, deprecation, rules, transitions, dependencies, postconditions, relations | checks in `Matchmark.Testing`, attributes in `Emitter` |
| **Channel** | an AsyncAPI channel: address, parameters, messages, and send or receive operations | read as webhooks today |
| **Workflow** | an Arazzo workflow: steps (operation or message), criteria, outputs, actions | `ArazzoDocument`: typed in `Matchmark.Specs.Arazzo` ([JSON as types](json.md)), over JSON in `Matchmark.Testing` |
| **Unsupported** | anything read but not representable yet, with where and why | `MM002` diagnostics as they're found |

How a document is read into types before it reaches the model, and what stands for JSON of any shape, is
[JSON as types](json.md).

## Its shape in the pipeline

**Partly built** (see [Status](#status)): the parse step, Verify on the shape, the per-tag partition, the endpoints as a
function of a tag's shape, the models and their validation as functions of theirs, and the handlers, responses, client
and fake as functions of a contract's shape. This is what Parquet.SourceGenerator shows for a generator's model in Roslyn's incremental pipeline. Its
models are `sealed record`s, its collections are `EquatableArray<T>`, and its diagnostics are data
(`DiagnosticInfo(descriptor, position, arguments)`). No `ISymbol`, `SyntaxNode` or `Location` is held in them. Roslyn
compares each step's output with the last run, and a step can be skipped only when those outputs compare equal by value.

Before this, the spec moved through the pipeline as text. Every output step parsed it again with Microsoft.OpenApi,
and the emitter's `Operation` and `Param` objects hold `IOpenApiSchema`, which can't be compared by value. The per-tag
slices held every component, so an edit to a component touched every slice, even a tag that doesn't use that component.

**Built:**

- **The parse step.** `Matchmark.Shapes` (`TrackingNames.Shapes`) reads each spec once, with its overlays and parts, into
  an equatable `ApiShape` (`Shapes.cs`). It holds operations, parameters, bodies, responses and component schemas as
  `sealed record`s and `EquatableArray<T>`, with nothing from Microsoft.OpenApi in it.
- **Verify on the shape.** The Verify part compares the project's endpoints with the `ApiShape`, and the model
  comparison (`ModelCheck`) is a pure function of the shape's `ComponentShape`s. An endpoint's location is data
  (`LocationInfo`), so an edit to a controller re-runs only the comparison, never the parse. An edit to the spec that
  leaves its shape equal, such as a summary or a comment, stops at the parse step.
- **The partition.** Each tag's slice keeps only the components its operations reach: a `$ref`, a discriminator
  mapping, or a schema that extends a reached one with `allOf`. An edit to a component re-emits only the tags that use
  it. The generated code is byte-identical to before for every sample (the derived evidence), and GitHub's and Stripe's
  specs compile as before.

- **The endpoints on the shape.** Each tag's slice is read into a `TagShape` (`TrackingNames.TagShapes`), and its
  endpoints are emitted from that shape alone (`Emitter.EmitTagEndpoints(TagShape)`, a static function), never from the
  slice. The shape holds what an endpoint binds, checks and answers: each parameter's identifier, binding, enum or deep
  read, and bounds as written (`BoundsShape`); the body's type, media type and whether it's required (`BodyShape`); and
  each outcome (`OutcomeShape`), which makes the decisions the emitter's `Response` now delegates to: case name, result
  type, factory. An edit the endpoints don't read stops at the shape: a summary, or a property, or a bound on a
  property, of a component the tag uses re-emits the models but not the tag's endpoints. (A bound on a schema the
  endpoint reads itself, a parameter's or the body's, is in the shape, and re-emits it.) The whole-spec path (`Map{Api}` with every tag
  inline) emits from the same shapes, the client and controller scaffold read parameters through `ParameterShape`, and
  the generated code is byte-identical for every sample (the derived evidence). `EndpointShapeTests` emits from a
  hand-built shape.

- **The contract on the shape.** Each spec is read once (`TrackingNames.Outputs`) into a `SpecOutput`: the shapes its
  outputs are emitted from, the files of the outputs that still read the document, and its diagnostics as data
  (`DiagnosticInfo`). The handler interfaces, the outcome unions and the client are static functions of a `ContractShape`
  (`Emitter.EmitContract`), which holds the operations, how outcomes are written (`OutcomeStyle`) and the part's name;
  webhooks and callbacks are contracts of their own, nested by name. The fake is a function of a `FakeShape`: the contract
  and the samples it answers with (`Emitter.EmitContractFake`). Each is compared on its own, so an edit re-emits what it
  changed: a bound on a model re-emits the models and the validation, and not the handlers, the responses, the client or
  the fake; an example re-emits the fake alone; a summary re-emits nothing. The generated code is byte-identical.
  `ContractShapeTests` emits from a hand-built shape.
- **The models on the shape.** Each generated type is decided once, as a `ModelShape`: an enum's values, a union's
  members, or a record's properties (`MemberShape`: JSON name, C# name, type, required, nullable) with what the schema
  says of each (`LimitsShape`), its rules, and which of its properties may be left out but not null. The types are a
  static function of a `ModelsShape` (`Emitter.EmitModelTypes`). Their validation, and the resolver for .NET's validation
  layer, are functions of a `ValidationShape` (`Emitter.EmitValidationTypes`): the models, and what it takes of the
  operations (the parameters it renames, their dependencies and limits, and whether any reads a form). The attributes,
  the generated checks and the resolver used to work out each property's type and limits separately, and a property that
  couldn't be typed was reported by each. The generated code is byte-identical. `ModelsShapeTests` emits from a
  hand-built shape, and pins a small spec's.

**Next:** the invariants, the endpoints file, the OpenAPI configuration, the scaffold and the samples as functions of a
shape. They still read the document, inside the read step, and are compared as text (`GeneratedFile`), so an edit that
leaves a file the same doesn't add it again, but does write it again.

The shape the model takes:

```text
specs (text, path, metadata)
  → Parse     ApiShape          equatable; the only step that sees Microsoft.OpenApi
  → Partition ComponentsShape   the schemas, shared responses and bodies, each named once
              TagShape × n      one per tag: its operations, and the component names they use
  → Emit      pure functions of a shape: ComponentsShape → models, validation, invariants;
              TagShape (+ the component names it uses) → endpoints, handlers, client, fake
```

| Shape | Holds |
|:--|:--|
| `ApiShape` | name, namespace, parts, version, servers, security; `ComponentsShape`; `EquatableArray<TagShape>`; `EquatableArray<DiagnosticInfo>` |
| `OperationShape` | id, method, path, tag, `EquatableArray<ParameterShape>`, `BodyShape?`, `EquatableArray<OutcomeShape>`, `EquatableArray<TraitShape>`, deprecation |
| `ParameterShape` | the wire name; the C# identifier, decided here and nowhere else; where it binds from; its type; required; style |
| `OutcomeShape` | status or range, case name, body type name, headers, success, redirect or validation problem |
| `TypeShape` | a resolved type: object (`EquatableArray<MemberShape>`), union, alias, array, map, enum, scalar with format; `EquatableArray<ConstraintShape>` |
| `MemberShape` | JSON name, C# name, type name, required, nullable, limits; read or write only is still to come |
| `ConstraintShape` | keyword and value as text (`maxLength`, `50`), for comparison (Verify); what's written out is a `LimitsShape` |
| `TraitShape` | kind and arguments: idempotency, conditional, paging, long-running, invariants, rules |
| `DiagnosticInfo` | descriptor id, arguments, and a JSON pointer into the spec, turned into a `Location` only when reported |

What this buys:

- **Names decided once.** `ParameterShape.Identifier` is decided once, and so are type, case and member names. Today
  each output re-derives them from the spec, which is how a query parameter named `body` came to clash with the request
  body: `RandomSpecTests` found it. Names now come from the model's one function for each.
- **Reuse that follows the spec's structure.** An edit to one operation changes one `TagShape`. An edit to a component
  changes the `ComponentsShape` and only the tags whose component names include it. A comment or reordering changes no
  shape, so nothing re-emits.
- **Outputs that can be tested without Roslyn.** An emitter given a hand-built `TagShape` can be tested in a
  millisecond, and a change to what is decided shows up in `{sample}.model.json` before it shows up in any generated file.
- **The engine on the same model.** `Matchmark.Testing` can read the same shapes, serialised, instead of the normalised
  JSON (question 1).

What it avoids: one parser of several thousand lines. Parquet.SourceGenerator's parser and its emitter are 2,400 lines
each. Here the parse is split by element (operation, parameter, outcome, type, trait), as the emitter is split by
output today, and each piece is tested from small specs.

The move keeps the rule below: one output at a time, every test green. The endpoints went first, since they were already
per tag, then the handlers, the client and the fake, then the models and their validation; the invariants are next. `IncrementalityTests` gains a case at each step: an
edit to a component used by one tag re-emits that tag alone.

## Rules

- **Decided once.** A naming, typing or support decision is made in the model and nowhere else.
- **Tested directly.** The model has tests of its own, built from small specs, independent of any output.
- **Incremental.** Parsing is its own incremental generator step, and output is per tag, so editing one tag's
  operations or a controller doesn't re-parse or regenerate the rest.
- **No behaviour change on the move.** Every existing test stays green while outputs move onto the model one at a time.

## Status

| Slice | State |
|:--|:--|
| Split by output | **Built.** `Emitter.cs` (4,334 lines) is a partial class across a file per output, cut along its own section markers: `Emitter.Schemas`, `.Validation`, `.Operations` (the operation model and how it's read), `.Responses`, `.Handlers`, `.Client`, `.Samples`, `.Fake`, `.Endpoints`, `.OpenApi`, `.Invariants`, `.Scaffold`, `.Model`, with `CodeWriter` on its own. The largest is 863 lines. No output changed. |
| A read-only view, tested directly | **Built.** `ApiModel.Read(spec)` gives each operation's id, method, path, tag, typed parameters and where they bind from, body (type, media type, required, validated) and outcomes (status, type, success, validation problem), and the diagnostics; `ApiModelTests` pins them from small specs. Writing it found one decision made in only one place: whether a body is required was recorded for text bodies alone, and is now recorded for every body. |
| The engine on the model | Planned: `Matchmark.Testing` still reads the normalised JSON itself (question 1 in [QUESTIONS](../QUESTIONS.md)). |
| Outputs as functions of the model | **Partly built** ([its shape](#its-shape-in-the-pipeline)): Verify reads the parsed `ApiShape` alone, and its model comparison is a pure function of the shape. Each tag's endpoints are a pure function of its `TagShape`; the handlers, responses and client, of a `ContractShape`; the fake, of a `FakeShape`; the models, of a `ModelsShape`, and their validation of a `ValidationShape`. The invariants, scaffold and samples still read the emitter's operation objects and Microsoft.OpenApi's schemas, within the read step; traits, channels and workflows aren't in the shape yet. |
| Names decided once | **Built** for shared bodies: an inline body of a shared response or request body (`components/responses`, `components/requestBodies`) is named after the component (`ServiceUnavailableBody`), not after whichever operation is read first, so the name is the same in the whole spec and in any tag's slice. |
| Incremental by tag | **Built for endpoints:** each tag's slice of the spec (its operations, every component, overlays applied) cut to the components the tag reaches, is an equatable input, read into its `TagShape`, and its endpoints are generated from that shape alone (`Map{Api}{Tag}`, in `{Api}.Endpoints.{Tag}.g.cs`), so Roslyn reuses the tags an edit didn't touch, and a tag whose slice changed but whose shape didn't (`IncrementalityTests`, on the named steps). The other per-operation outputs are on [question 4](../QUESTIONS.md). |

## Done when

An edit to one tag regenerates only that tag, the model has its own tests, and no source file is near 4,000 lines.
