# What the prototype found

What building the prototype showed about spec-first ASP.NET Core: what works, what it caught, and where the
surrounding libraries fall short. [CONCEPT.md](../CONCEPT.md) has the defects the generated suite found.

1. **The round trip works and catches real drift.** ASP.NET Core 10's own OpenAPI document of the generated server is
   compared with the input spec: operations, operationIds, parameters, content types, response codes, body schemas,
   and every component schema's properties, types, formats and constraints. Its first run found four gaps, and the
   generator now fixes them all:
   - Constraints were missing, because validation is generated code, not attributes. The generator now also emits
     DataAnnotations, which the document reads its constraints from, and .NET's validation layer too
     ([validation](reference/validation.md)).
   - Integers were documented as `integer | string`, because the web JSON defaults read numbers from strings. Fixed
     with strict number handling in `AddPetStore()`.
   - ProblemDetails responses were documented as `application/json`, and they were also sent that way:
     `TypedResults.NotFound(problem)` writes JSON. Problem responses now go out through `TypedResults.Problem`, which
     writes `application/problem+json`, with the status forced to the one in the spec, and each status is documented
     with `.Produces<ProblemDetails>(status, "application/problem+json")`. Fixing only the document had hidden the
     wire bug; the regression suite's content-type check found it.
   - Polymorphism was written differently. ASP.NET Core names oneOf members `{Union}{Member}` (`PetDetailsDog`),
     writes the union as `anyOf` with a `type` and `required` of its own, writes the discriminator as a single-value
     enum left out of `required`, and leaves `type: string` off string enums. The generator now emits
     `AddPetStoreSchemas()` for `OpenApiOptions` (only when the app references Microsoft.AspNetCore.OpenApi). It names
     schemas after their types and rewrites each spec union, its members and string enums into the spec's form,
     driven by the spec's own unions and enums. The drift test now compares every schema strictly, with no excused
     differences. Without the transformer it reports all ten differences.

     One part of that is by construction, not checked: the transformer writes each member's discriminator as a
     required string from the spec, rather than reading it from the code.

   Checked by breaking it on purpose: an extra hand-written endpoint fails the test (`GET /health: served, not in the
   spec`), and so does a wrong generated constraint (`Pet.name maxLength: spec has '50', served '51'`).
2. **The regression suites catch what the compiler can't.** The suite generated from the spec found five defects that
   every other check had passed: a 500 for a body missing its discriminator, binding failures answered with an
   unnamed (in Production, empty) 400, an upsert that broke every later create, and two in the scaffolded controllers.
   CONCEPT.md describes each.
   The hand-written suite catches handler bugs the compiler can't. Returning 200 where the spec means 201
   type-checks, because both are documented cases, but it fails both the HTTP test and the handler test.
3. **The contract caught a gap in the spec.** Once names were unique in the database, `PUT` could hit a name clash,
   but `upsertPet` documented no error, so its handler had no way to report one. Adding a 409 to the spec changed the
   generated contract to `Result<UpsertPetSuccess, UpsertPetError>`, and the compiler pointed at the handler until it
   dealt with it.
4. **Generators can't see each other's output.** The generated endpoints are invisible to the Request Delegate
   Generator, the .NET 10 Minimal API validation generator and the System.Text.Json generator. So the prototype uses
   reflection-based binding and JSON, and generates its own validation. Supporting Native AOT would mean the generator
   writing request delegates and a `JsonSerializerContext` itself.
5. **Bundling the spec reader works.** Microsoft.OpenApi 3.11, its YAML reader and SharpYaml ship next to the
   generator, while the app's Microsoft.AspNetCore.OpenApi uses Microsoft.OpenApi 2.x. The compiler loads each
   analyzer in its own context, so the two versions don't clash. System.Text.Json comes from the .NET 10 compiler host.
   Visual Studio's .NET Framework compiler host has not been tried.
6. **Resultful fits as the handler contract,** with these gaps:
   - `Result<T, TError>` has one success case, so operations with several 2xx responses need a generated success
     union.
   - `Result<T>` and `VoidResult` (string errors) are not used in generated contracts.
   - `default(Result<,>)` is not checked. OneOf's default is case 0, so a default `Result` would read as a success
     holding `null` (Resultful/Resultful#19).
7. **The published test helpers are stale.** FluentAssertions.Resultful 0.0.6-beta01 is built on FluentAssertions 5.6
   and Resultful 0.2.0-beta04. FluentAssertions.OneOf 0.0.5 is built on OneOf 1.0 and doesn't understand `OneOfBase`.
   Resultful/FluentAssertions.Resultful is being renamed to `Resultful.AwesomeAssertions`, with the FluentAssertions 7
   packages kept as a legacy build (Resultful/FluentAssertions.Resultful#7). `OneOfBase` support, which the generated
   unions here need, is Resultful/FluentAssertions.Resultful#2.
