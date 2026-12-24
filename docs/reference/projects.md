# Projects

Each project in `Matchmark.slnx`. The generated files are written to `obj/generated/` in the Contract and Sample
projects, so you can read them.

| Project | What it is |
|---|---|
| `Matchmark.Generator` | The `IIncrementalGenerator` (netstandard2.0). It reads the spec with Microsoft.OpenApi 3.x, which ships inside the analyzer. |
| `Matchmark.Sample.Contract` | `petstore.yaml` and the generated **Contract** part: types, response unions, `IPetsHandlers`, validation, `ValidatingPetsHandlers` and `PetStoreClient`. What a consumer or a test suite references. |
| `Matchmark.Sample` | The service: the generated **Server** part (endpoints, OpenAPI configuration), `Program.cs`, the hand-written handlers (`PetsHandlers.cs`), and storage in SQLite through EF Core (`PetRepository.cs`, `Data/`). |
| `Matchmark.Conformance` | ASP.NET Core middleware, `UseMatchmarkConformance(spec)`: every response the server gives, checked by the engine's response checks. *Observe* logs and reports violations; *enforce* turns a violating response into a 500 problem, for tests. |
| `Matchmark.Rules` | The invariant languages, for everything that enforces them: `Cel` (the subset of CEL Kubernetes rules use, for `x-matchmark-rules` and `x-matchmark-transitions`) and `Idl` (parameter dependencies, `x-dependencies`). Referencing it makes the generated server enforce them. |
| `Matchmark.Fakes` | The runtime for generated fakes: `Scenario` (expected calls, in code or JSON), `ScenarioRunner` (order, request expectations, verification), `FakeCall`. Referencing it turns on the generated fake and scenario builder. |
| `Matchmark.Validation` | DataAnnotations for the JSON Schema keywords .NET has no attribute for: `MultipleOf`, `UniqueItems`, `PropertyCount`. |
| `Matchmark.Messaging`, `.Nats` | The runtime of generated AsyncAPI producers and consumers (transports and channel addresses), and NATS as a transport. |
| `Matchmark.Cli` | The `matchmark` command. `matchmark scaffold` writes the server side of a spec as owned ASP.NET source (controllers or Minimal API), with a reference implementation, and never overwrites without `--force`. `matchmark regress <spec> <url>` runs the regression suite generated from a spec against any HTTP API. `--webhooks` tests a receiver of the spec's webhooks instead. `matchmark twin <spec>` serves a stateful fake from the spec alone, and `matchmark fidelity <spec> <real> <fake>` scores a fake against the real API. `matchmark diff <old> <new>` classifies each change as breaking, breaking generated code, or additive, and fails a breaking change the major version didn't announce. `matchmark audit <spec>` reports what the spec leaves out, each finding measured in the cases its fix adds (text, SARIF, a Spectral ruleset). |
| `Matchmark.Testing` | The regression engine: from an OpenAPI 3.1 document (JSON), it generates examples, valid requests, boundary values, one invalid request per constraint, and workflows from `links`, and checks every response. It needs only System.Text.Json. |
| `Matchmark.Testing.XunitV3` | An xUnit v3 test class base for hosted sessions: each test gets its own copy of the API, named after the test. |
| `Matchmark.Testing.Tests` | The engine on small specs, against a stub. |
| `Matchmark.Specs`, `.Overlay`, `.Arazzo`, `.AsyncApi` | Matchmark's own readers (Q56), netstandard2.0, shipped beside the generator: YAML 1.2 loading, the types JSON is read into ([JSON as types](json.md)) and problems at JSON pointers, then Overlay 1.0 to 1.2 (and its applier), Arazzo 1.0 and 1.1, and AsyncAPI 3.0 and 3.1 (with the 2.x upgrade). |
| `Matchmark.Specs.Tests` | The readers' regression suite, against the specifications vendored in `specs/`: their fixtures, official schemas, compliant sets and examples, and every mutation of every valid document compared with the official schema. |
| `Matchmark.Benchmarks` | BenchmarkDotNet over the generator's stages, the engine's, and the readers'. |
| `Matchmark.Sample.Scaffolded` | The Pet Store as the scaffolder writes it, untouched; tested to match the spec before anyone edits it. |
| `Matchmark.Sample.Fake` | A fake PetStore server: the generated **Server** part over the generated fakes, in a ten-line `Program.cs`. `dotnet run`, then script the default fake with `PUT /__fake/{operationId}`, or stand up an isolated fake from a scenario with `POST /__fake/sessions`. |
| `Matchmark.Sample.Tests` | `ContractSuite` (one suite against `IPetsHandlers`, run in-process and over HTTP, with outcome coverage), `ClientConformanceTests` (the client catching a server that breaks the spec), `RegressionSuite` (raw HTTP and JSON), `SpecRegressionTests` (the suite generated from the spec, against the service, the scaffold and the fake, as a differential, and with a fault per check), `HandlerTests`, `SpecDriftTests` (the round trip). Every server test starts from a named seed scenario. |
| `Matchmark.Generator.Tests` | The generator on small specs: what it emits, and the diagnostics for what it doesn't support. |
