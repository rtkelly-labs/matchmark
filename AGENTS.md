# AGENTS.md: Matchmark

Start here to continue work on the Matchmark prototype. This page has the working rules, every check and how to run it,
the backlog in order, and what's waiting or blocked. The why is in the pages it links to. Don't repeat it here; link to it.

## Read first

| Page | For |
|:--|:--|
| [VISION.md](VISION.md) | Where it's going: the roadmap (steps 1 to 6) and the principles every change follows |
| [docs/decisions.md](docs/decisions.md) | What's decided (Q-numbers), and why |
| [docs/QUESTIONS.md](docs/QUESTIONS.md) | What's open, and the assumption work proceeds on meanwhile |
| [docs/reference/model.md](docs/reference/model.md) | The model and its shape in the pipeline: the next big refactor |
| [docs/reference/testing.md](docs/reference/testing.md) | The test layers, and what's next to take |
| [README.md](README.md) | The projects, and the mechanics |
| [GAPS.md](GAPS.md) | Where the prototype falls short, each with its status |

## Working rules

- **Questions don't block.** A decision that's the maintainer's goes in `docs/QUESTIONS.md`: the question, what decides
  it, and the assumption work proceeds on. Then carry on under the assumption. When it's answered, the answer moves to
  `docs/decisions.md` with its date and number, and the question is deleted.
- **Reference pages say built or planned.** Every item in `docs/reference/` is marked one or the other, so a page
  describes the code as it is. When something is built, update its page, its `Status` row, and the roadmap tick in
  `VISION.md` in the same commit.
- **Every check is checked.** A gate counts only if breaking what it guards makes it fail. Every test asserts what it
  examined ("examined N", `NotBeEmpty`), so an empty run can't pass. A new check is shown failing on an injected fault
  (see `SpecRegressionTests`).
- **Generated output is never committed.** It's derived and diffed (`DerivedEvidenceTests`, CI's `derived` job). There
  are no golden files: a model or surface change shows in the diff.
- **Decided once.** A naming, typing or support decision lives in the model (`Emitter.Operations`, `ApiModel`), and no
  output re-derives it. An output that needs something new adds it to the model and to `ApiModelTests`.
- **No behaviour change on a move.** A refactor keeps every test green, one output at a time.
- **Diagnostics are documented.** A new `MM` descriptor gets a row in `docs/reference/diagnostics.md`. `DiagnosticDocsTests`
  fails otherwise.
- **Readers are Matchmark's own** (Q56). AsyncAPI, Arazzo and Overlay are read by `Matchmark.Specs.*` (netstandard2.0,
  shipped in the generator's analyzer folder). A change to a reader keeps `Matchmark.Specs.Tests` green: every vendored
  fixture and example, and agreement with the official schema on every mutation. What a reader leaves to others is
  named in its summary and excluded from the comparison explicitly, never silently.
- **JSON is typed** (Q59). A specification's objects are records and JSON of any shape is `AnyJson`; new code never uses
  `System.Text.Json.Nodes`. `temporary/JsonNodeBoundary.cs` is for projects not converted yet
  ([json.md](docs/reference/json.md) has the order).
- **Licences.** Dependencies are permissive (MIT, Apache-2.0, BSD). AwesomeAssertions was chosen over FluentAssertions,
  and Corvus.Json.Validator over JsonSchema.Net, for this reason. Add every package to `paket.dependencies` with
  a comment saying why, run `dotnet paket install`, and commit `paket.lock`.
- **Git.** Commit subjects are conventional (`feat: …`, `test: …`, `docs: …`, with an optional scope such as `feat(generator): …`). Work goes
  on a branch of this repository (`<issue-number>-<slug>` when an issue tracks it) and reaches `main` by pull request,
  never by a push. History is linear: pull requests are squash-merged with a conventional title, branches are rebased
  (never merged) and deleted on merge. Scratch files, local databases and worktrees go in a gitignored `temp/`, never in
  the tree.

## Checks

From the repository root, after `dotnet tool restore && dotnet paket restore` (a fresh checkout doesn't build without it).
Tests are xUnit v3 on Microsoft.Testing.Platform: name the solution or project with an option, and filter with
`--filter-class`, `--filter-method` or `--filter-trait`. A filter that matches nothing fails. Test classes run in
parallel, so a file, port or static a test uses is its own class's.

| Check | Command | Notes |
|:--|:--|:--|
| Everything | `dotnet test --solution Matchmark.slnx -c Release` | Specs 880 (65 skipped), Testing 162 (1 skipped), Generator 316 (2 skipped), Sample 121 |
| The readers | `dotnet test --project Matchmark.Specs.Tests -c Release` | Matchmark's own AsyncAPI, Arazzo and Overlay readers against everything vendored in `specs/`: fixtures, official schemas, compliant sets, examples, and mutations compared with the official schemas |
| Large specs | `mkdir -p temp && curl -fsSLo temp/git-restore.cs https://raw.githubusercontent.com/rtkelly-labs/foundations/472926686c0fa85c508d09f5d7bde50c9fff29c4/dotnet/scripts/git-restore.cs && dotnet run temp/git-restore.cs -- --manifest git-pins.json`, then `MATCHMARK_LARGE_SPECS=1 dotnet test --project Matchmark.Generator.Tests -c Release --filter-class '*.LargeSpecTests'` and `MATCHMARK_LARGE_SPECS=1 dotnet test --project Matchmark.Testing.Tests -c Release --filter-method '*on_a_large_spec*'` | GitHub's and Stripe's specs. **Not covered by `dotnet test`, which skips them (one skip each in Generator and Testing):** they are about 430 MB on disk, so they are downloaded at the commits `git-pins.json` pins, not committed. They must compile with 0 errors; the share generated (98.7%, 99.8%) should only rise, and an independent validator must agree on their schemas (`OracleTests`). About ten minutes. CI (`large-specs.yml`) runs them on `main` and on pull requests that change the pins or the tests, not as a required check |
| The specifications' examples | part of `dotnet test` (`OfficialExamplesTests`) | Vendored in `specs/` at pinned commits; 57 of 57 |
| Benchmarks | `dotnet run -c Release --project Matchmark.Benchmarks -- --filter '*'` (add `--job short` for a quick look) | BenchmarkDotNet over reading, normalising, the parse step, a whole generator run, the suite, samples and violations; GitHub and Stripe join when fetched. A performance claim cites these, run before and after ([testing.md](docs/reference/testing.md#benchmarks)) |
| On a broker | `docker run -d --network host nats:2.10`, then `MATCHMARK_NATS_URL=nats://127.0.0.1:4222 dotnet test --project Matchmark.Generator.Tests -c Release --filter-class '*.MessagingTests'` | The generated AsyncAPI producer and consumer on NATS; CI runs a NATS service container |
| More random specs | `MATCHMARK_RANDOM_SPECS=200 dotnet test --project Matchmark.Generator.Tests -c Release --filter-class '*.RandomSpecTests'` | 12 seeds by default. A failure prints a shrunk spec: commit it as a fixture |
| Derived evidence | `MATCHMARK_DERIVED=<dir> dotnet test --project Matchmark.Generator.Tests -c Release --filter-class '*.DerivedEvidenceTests'` | Writes `{sample}.model.json`, `.api.txt`, `.g.cs`. Diff two runs to review a change |
| The package | `eng/consume-package.sh <work dir>` | Packs the generator and builds a fresh project from it, with warnings as errors, applying an overlay through the readers in the package |
| Refresh the specifications | `sh specs/vendor.sh` | Re-vendors `specs/` at the pins in the script and rewrites `specs/SOURCES.md`. Moving a pin is a change of its own, with the reader suite run before and after |
| The agent loop's gate | `dotnet test --project Matchmark.Generator.Tests -c Release --filter-class '*.AgentLoopTests'` | Judges a writer's change on the held-out sequences. A session runs the writer; CI holds no model key (Q57) |
| The image | `docker build --tag matchmark .` | Then the smoke tests in the `image` job of `.github/workflows/ci.yml` |

The ledgers (`corpus-ledger.txt`, `large-ledger.txt`, `examples-ledger.txt`) are written to
`Matchmark.Generator.Tests/bin/Release/net10.0/`.

## Backlog, in order

Each item links to the page that defines it. Update that page as items are built.

0. **JSON as types**, before the repository adopts foundations: the readers' core and Arazzo are converted; AsyncAPI and
   Overlay are next. [json.md: The order](docs/reference/json.md#the-order).
1. **Emitters onto the shape** (roadmap step 2). The parse step (`ApiShape`), Verify on the shape, and the per-tag
   partition are built; each tag's endpoints are a pure function of its `TagShape`, the models and their validation of a
   `ModelsShape`, and the handlers, responses, client and fake of a `ContractShape`. Next are the invariants, then the
   scaffold and the samples. Each step adds an `IncrementalityTests` case.
   [model.md: Its shape in the pipeline](docs/reference/model.md#its-shape-in-the-pipeline).
2. **The engine on the model**: once question 1 is decided. [model.md: Status](docs/reference/model.md#status).
3. **Verify** (roadmap step 3): every version read through the standard libraries. The libraries are measured against
   the corpus (`ReaderLibraryTests`). Where they can run was question 5, now Q56: none targets netstandard2.0 for the generator,
   BinkyLabs Arazzo has no 1.1, and BinkyLabs Overlays fails the licence rule.
4. **Flip** (roadmap step 5): a trial end to end on a real service with a frontend. The typed AsyncAPI consumer and
   producer, with NATS as the first broker, are built ([build.md: Messaging](docs/reference/build.md#messaging)).
5. **Later layers** (roadmap step 6), as `VISION.md` lists them.

Smaller open items are each page's "Planned" rows: `validation.md`, `invariants.md`, `sessions.md`, `twins.md`.

## Waiting on the maintainer

- **Questions 1 to 7** in [docs/QUESTIONS.md](docs/QUESTIONS.md). Each has an assumption in force, so nothing waits.
- **The estate's registration** (rtkelly13/rig#83): branch protection and the required checks on `main`, and the
  governance files rig applies (AI policy, security policy, community templates). They come from rig; don't write them
  here.

## Blocked

These need access or decisions this repository can't give:

- **The Oxbow forks** of the standard readers (roadmap step 3).
- **Publishing**: packages, the dotnet tool, and the image to a registry.
- **The trial**: a real service with a frontend for the flip trial, a broker for AsyncAPI channels, and a sandbox with
  credentials for scheduled fidelity runs.

## Its own repository

Matchmark lives at [rtkelly-labs/matchmark](https://github.com/rtkelly-labs/matchmark), extracted from Resultful with its
history (its earlier folders were `prototypes/openapi` and `prototypes/symbolon`). Nothing in it refers to files
outside it:

- **Build settings.** `Directory.Build.props` holds every setting: warnings as errors and the analysis level. `paket.dependencies`
  and `paket.lock` hold every version, and pin the shared build files in
  [foundations](https://github.com/rtkelly-labs/foundations), which `Directory.Build.targets` imports. A project names its
  packages in its `paket.references`.
- **SDK, style and licence.** `global.json` pins the SDK (10.0.100, rolling forward to the latest feature band),
  `.editorconfig` sets the style, and `LICENSE` is MIT.
- **Resultful.** It comes from NuGet (`Resultful` 0.2.0-beta05), for the samples and the opt-in adapter's tests. The
  generator and the runtimes don't reference it.
- **CI.** Two workflows run from the root, with no paths filter. `ci.yml` runs on every push to `main` and every pull
  request: test (with the corpus and the examples), container image, package consumption, and derived evidence.
  `large-specs.yml` runs GitHub's and Stripe's specs on `main`, weekly and on demand, not on pull requests: it takes
  over an hour.
- **The image.** The `Dockerfile` builds with the root as its context (`docker build -t matchmark .`).
- **Worktrees.** `orca.yaml` is the setup Orca runs in each new worktree: `temp/`, a local `TODO.md`, and a restore.
