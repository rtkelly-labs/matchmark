# JSON as types

**Partial** (decision Q59). `System.Text.Json.Nodes` is leaving Matchmark: JSON is read into typed records at
the edge by System.Text.Json, and written from them. [The order](#the-order) says which projects are converted. It
extends [the model](model.md): the model is what a specification *decides*, and these types are how one is read.

## Which type to use

| The JSON | Its type | State |
|:--|:--|:--|
| An object a specification defines | A record with a member per field, deriving from `SpecObject`, read through a source-generated `JsonSerializerContext` (`ArazzoJson.cs`) | **Built** for Arazzo |
| A JSON Schema | `JsonSchema`: a member per keyword | **Built** |
| Any JSON: a payload, an example, an extension, an enum's values | `AnyJson`, one of six cases | **Built** |
| JSON that Matchmark writes: a report, a derived spec, a twin's answer | A plain record and its context | Planned |

- **`Written<T>`** is a member as a document wrote it: absent, a `T`, or something else, kept in `Other`. A specification
  can be wrong in many places at once and each must be reported, but System.Text.Json stops at the first value of the
  wrong type. `WrittenList<T>` (which items repeat), `WrittenMap<T>` (names the document chose), `OneOrMany<T>` and
  `AnyOr<T>` are the same for the other forms a specification allows.
- **`AnyJson`** is immutable and has no lookup by name: code matches on its case. A number keeps its text, so nothing is
  rounded, and compares by value. If a member's name appears in the code, the object has a known shape: give it a record.
- **`$ref`** is a member of the record (`JsonSchema.Ref`), kept as text and never followed while reading. An Arazzo
  Reusable Object is a case of its own (`ArazzoParameter.Reused`, `ArazzoAction.Reused`), so using one means deciding.
- **Extensions** (`x-`) are `SpecObject.Extensions`: names and `AnyJson` values.
- **Unknown members** are problems at their pointer, except in a schema, where the metaschema allows them. Their names
  are kept, in order (`SpecObject.Names`); their values aren't.
- **A repeated member** is a problem at its pointer, and the document isn't built: JSON doesn't say which one counts.

## Reading a document

```text
text ─ Documents.ToJson ─→ UTF-8 JSON ─ JsonSerializerContext ─→ DocumentJson ─ ArazzoReader ─→ ArazzoDocument
       (YAML or JSON)                                            as written     checks, for      + every problem,
                                                                                the version       at its pointer
```

Each step returns a `ReadResult`: a document that can't be read is a problem, not an exception.

`Matchmark.Specs` and `Matchmark.Specs.Arazzo` target netstandard2.0, since the generator loads them. They compile
against the System.Text.Json 8 package, source generator included, and run on the compiler's or application's own copy.
A net10.0 project uses the same types with the framework's copy.

## The temporary boundary

`temporary/JsonNodeBoundary.cs` is where unconverted code meets the typed readers: a document as a `JsonNode`, the
checks the AsyncAPI and Overlay readers still make on one, and an embedded schema's check. It's compiled, internal, into
`Matchmark.Specs.Overlay`, `Matchmark.Specs.AsyncApi`, `Matchmark.Generator` and `Matchmark.Specs.Tests`. Step 2 leaves
the generator alone needing it, and step 7 deletes it.

## The order

Size is the number of uses the banned-API analyzer reports for `System.Text.Json.Nodes`, before step 1: 4,319 in all.
Each step converts its projects' tests with them.

| Step | Projects | Uses | With tests | State |
|:--|:--|--:|--:|:--|
| 1 | `Matchmark.Specs`, `.Arazzo` | 163 | 237 | **Built** |
| 2 | `Matchmark.Specs.Overlay`, `.AsyncApi`: the reader, then the applier and upgrade as functions from one document to another | 343 | 343 | Planned |
| 3 | `Matchmark.Rules`: CEL over `AnyJson`, which moves to a project the runtimes can reference ([question 6](../QUESTIONS.md)) | 79 | 79 | Planned |
| 4 | `Matchmark.Testing`, the spec: `OpenApiSpec`, validator, samples, traits, forms, on `JsonSchema` | 493 | 695 | Planned |
| 5 | `Matchmark.Testing`, the rest: twin, sessions, runners, Arazzo on `ArazzoDocument`, derive | 1,191 | 1,452 | Planned |
| 6 | `Matchmark.Fakes`, `.Conformance`, `.Cli` | 339 | 548 | Planned |
| 7 | `Matchmark.Generator` and the code it generates (form and query binding, the fake's arguments) | 620 | 965 | Planned |
