# Generated code

What the generator writes for a spec, and what it doesn't support yet. [Build settings](build.md) lists every item
metadata name and part; [diagnostics](diagnostics.md) every warning.

A spec is enabled with an item in the project file:

```xml
<AdditionalFiles Include="petstore.yaml" Matchmark="true" MatchmarkNamespace="PetStore.Api" MatchmarkApiName="PetStore" />
```

Each operation's handler signature comes from its responses:

| Responses in the spec | Handler returns | Example |
|---|---|---|
| one 2xx with a body, no errors | `Task<T>` | `listPets` → `Task<IReadOnlyList<Pet>>` |
| one 2xx with a body, plus errors | `Task<Result<T, {Op}Error>>` | `getPet` → `Task<Result<Pet, GetPetError>>` |
| 204, plus errors | `Task<VoidResult<{Op}Error>>` | `deletePet` |
| more than one 2xx | `Task<{Op}Success>`, or `Task<Result<{Op}Success, {Op}Error>>` | `upsertPet` (200 replaced / 201 created, or 409) |

- **The error and success unions** are generated types with one case record per documented response
  (`GetPetNotFound(ProblemDetails Body)`): C# 15 unions or plain classes, by language version, or `OneOfBase` classes
  with `MatchmarkOutcomes="Resultful"` ([build settings](build.md)). Each has static factories (`GetPetError.NotFound(problem)`) because C#
  won't chain implicit conversions from a case to the union to the `Result`.
- **The endpoint** is a Minimal API lambda returning `Results<...>` of the documented responses. It calls the handler
  and maps the result with `Match`, so a response the spec doesn't document can't be returned, and a documented one
  can't be forgotten.
- **Request validation** is generated from the schema's `required`, `minLength`, `maxLength`, `pattern`, `minimum` and
  `maximum`, recursing into `$ref`s and oneOf members. It runs before the handler and returns
  `ValidationProblem` (400). A documented 400 whose body is `HttpValidationProblemDetails` is also a case of the
  handler's error union (`CreatePetBadRequest`), so handlers can return domain validation failures in the same shape.
  `ValidatingPetsHandlers` applies the same validation in front of any implementation of the interface.
- **The client** (`PetStoreClient`) implements the handler interfaces over HTTP and returns the same types. It checks
  every response's status, content type and schema, throwing `ContractViolationException` for anything the spec
  doesn't allow, and records which documented outcomes it received (`Observed`, against
  `PetStoreContract.DocumentedOutcomes`).
- **The fake** (`PetStoreFake`) implements the handler interfaces with the spec's examples, or samples built to pass the
  schema. It is scripted with `On{Operation}(...)`, `Respond(operationId, status, json)` or a scenario of expected
  calls (`PetStoreScenario`, or JSON), and records calls. `Add{Api}FakeHub`, `Use{Api}FakeHub` and
  `Map{Api}FakeControl` host it as a fake server with isolated sessions (the `FakeServer` part). The fake is generated
  only when the project references `Matchmark.Fakes`.
- **The fluent fake** (`fake.Given...`, `fake.Should()...`) and **`PetStoreFakeServer`**, a real server on a free port
  for tests. See CONCEPT.md.
- **Parts.** `MatchmarkParts="Contract"` generates what callers need; `"Server"` generates the endpoints and OpenAPI
  configuration; `"Server,FakeServer"` adds fake hosting (the hub, the control API and `PetStoreFakeServer`); `"Regression"` (with
  `Matchmark.Testing`) generates `PetStoreRegression`, the spec as JSON and the regression suite built from it;
  `"Verify"` generates
  nothing and checks the project's hand-written controllers and Map calls against the spec: operations, responses and
  names (`MM010`–`MM015`, for controllers and Minimal API alike), parameter and body binding (`MM016`–`MM020`),
  model shapes and constraints against the schemas (`MM021`–`MM022`; the generated types match by construction), and
  parameter constraints (`MM023`). The
  default is `Contract,Server`. Separate parts with commas: the value reaches the generator through an `.editorconfig`,
  where `;` starts a comment.
- **Schemas** become `record`s with `required` init properties. String enums become enums with
  `JsonStringEnumMemberName`. A discriminated `oneOf` becomes an abstract record with `[JsonPolymorphic]`.
  `ProblemDetails` and `HttpValidationProblemDetails` map to the framework types.
- **`AddPetStore()`** sets the JSON options the spec implies: strict number handling, and a discriminator may come
  anywhere in the object.

## Not supported yet

The generator reports these as `MM002` warnings and skips them; it never emits code that doesn't compile:

- multipart bodies, and any other body that isn't JSON, a URL-encoded form or text
- cookie parameters
- ranges of successes or redirects (`2XX`, `3XX`), and operations with no success response
- streamed responses other than JSON Lines and server-sent events

Supported since the corpus showed they were needed:
- **Inline objects** get generated types named from where they are (`GetThingOkBody`, `GetThingOkBodyOwner`,
  `CreatePetRequest`).
- **`allOf`** is flattened into one record.
- **Primitive and array component schemas** (`EventId: { type: string, format: uuid }`) are aliases: a `$ref` to one is
  its C# type.
- **Any status:** those without a `TypedResults` factory go out with `TypedResults.Json(…, statusCode)` or
  `StatusCode(…)`, declared with `.Produces`.
- **More than six responses:** the endpoint returns `IResult` and declares each one.
- **Free-form JSON** (no type, or an object with no properties) is `JsonElement`. So is a `oneOf` or `anyOf` without a
  discriminator, with `MM009`, because nothing can check its shape.

`CorpusTests` compile the Contract and Server parts generated for every sample with no errors. Bump.sh's Train Travel
API (not vendored) compiles too.
