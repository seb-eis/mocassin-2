# Spec 12 — Build Orchestration and `mocassin` CLI

## Purpose

Make the entire model-building pipeline usable without the GUI. A user must be able to create or open a project,
validate it, compile and inspect the compiled model, build an immutable `.msl` package with a chosen job selection,
verify the package, diagnose the environment, and script all of it. The build UI consumes the same library pipeline
and event stream, so there is no second build implementation.

## Scope

In scope: one `mocassin` command surface (`new`, `validate`, `compile`, `build` incl. `--preview`, `inspect`,
`verify`, `doctor`, `clean --dry-run`, help, version); one parser graph with typed binding and explicit exit-code
mapping; bounded response files; a UI-independent build pipeline with typed stages/events, deterministic job
selection, progress, cancellation, and parallel lattice generation; package work through the writer and read-only
verifier; build/job-template/parameterization selection incl. the implicit default; partial builds by full-expansion
job ID recorded in `job_selection`; atomic replacement, temp cleanup, post-publication verification; `CLI`
diagnostics, per-command JSON reports, and JSON-Lines events.

Out of scope: GUI work; solver execution (`simulate` reserved); results collection/evaluation (`collect`,
`evaluate`, `export` reserved); full `clean` deletion (dry run only); `.msr`/`.mcs`; package append; legacy formats; a
parser framework in any library; a shell-completion command or scripts.

### Original reference

The GUI's `SimulationLibraryBuilder` performed template compatibility → open/create package → reset project → push
data/customisation → build contexts → convert job templates → build job packages → add metadata → save. Progress was
a 25-state enum; cancellation used a token; errors were strings in a log console. There was no headless CLI and the
original allowed create-vs-append with a 99,999-job cap. The new implementation keeps the decomposition but uses a
small typed event stream, stable diagnostics, and a headless surface; append builds are out of scope because rebuild
is safer for an immutable package.

## Design

### 1. Command surface and parser

```text
mocassin new <name> [-o <dir>] [--template blank|ceria] [--json]
mocassin validate <project.mocprj> [--json] [--warnings-as-errors] [--stats]
mocassin compile <project.mocprj> [-o <compiled-inspection.json>] [--json]
mocassin build <project.mocprj> [-o <project.msl>] [--preview]
                [--template <buildTemplateId>] [--job-template <jobTemplateId>]
                [--parameterization <id>] [--jobs <range>] [--parallel <n>]
                [--compact] [--force] [--warnings-as-errors] [--quiet] [--json]
mocassin inspect <project.msl> [--json]
mocassin verify <project.msl> [--json]
mocassin doctor [--json]
mocassin clean <project.msl> [--dir <dir>] [--older-than <days>] --dry-run [--json]
mocassin [--help|--version|<command> --help]

# Reserved; recognised, exit 2 with a "available later" message:
mocassin simulate | collect | evaluate | export | clean <without --dry-run>
```

- `--help` is the parser library action, available before/after a command. `--version` is **root-only**, prints the
  assembly informational version and runtime description, and exits 0; a subcommand `--version` is `CLI001`/2. Help
  shows the executable name `mocassin`.
- Options accept `--name value`, `--name=value`, and `-o value`; flags take no value; names are case-sensitive.
  Combined short options are disabled. Numbers are invariant. `--parallel` is 1..256; `--older-than` 0..36500.
- A value beginning with `-` is the value when the option expects one, so `--jobs -1`, `--parallel -1`, and `-o -file`
  reach handlers as `-1`, `-1`, `-file`; the first two fail range checks and the last names a path. `--` ends parsing.
- `--json` is a per-command option. `validate` and the seven report-backed commands print exactly one schema-valid
  report for every outcome, including usage errors. Help, version, and reserved commands do not accept `--json`; they
  print human usage to stderr and exit 2 (or 0 for help/version).
- `--json` makes stderr JSON Lines only and suppresses human progress, whether or not `--quiet` is used. `--quiet`
  additionally suppresses `build.stage`, `build.progress`, and `log`; diagnostics, `build.started`,
  `build.finished`, and the final report remain.

**Parser.** `System.CommandLine` 3.0.0, pinned centrally and referenced only by the CLI (ADR 0015). It is MIT, its
`net10.0+` asset is trim/AOT-compatible with an empty dependency group, and a `linux-x64` AOT smoke publish is clean.
The library owns tokenization, arity, help, and `[suggest]`; the CLI owns the command graph, typed binding, root
`--version`, `CLI001` wording, and exit-code policy.

- **Parse errors remap.** The library returns 1 for a parse error; the CLI inspects `ParseResult.Errors`, emits
  `CLI001`, and returns 2. The CLI owns the stable text and may keep the library sentence as a hint.
- **No completion command.** `[suggest]` is accepted but not a contract; shell integration is packaging work.
- **Response files are CLI-owned.** The CLI pre-expands the raw argument list, then parses the flattened list with the
  library hook disabled, so accounting and error mapping are exact. A token starting with `@` and longer than one
  character is a reference; `@` alone is literal and there is no escape (`@@name` means a file named `@name`). Paths
  are as written, relative to the process working directory, with no `~`/environment expansion; spaces require one
  quoted token. Files are UTF-8 with optional BOM; LF/CRLF/CR are accepted; lines are trimmed; empty lines and lines
  whose first non-space character is `#` are ignored; `#` elsewhere is literal. Tokens split on Unicode whitespace;
  double quotes group and are removed; `""` is an empty argument; single quotes and backslashes are literal; quotes do
  not span lines; an unterminated quote discards a token that starts with it and strips the quote from a token that
  had unquoted text before it; quotes inside a token concatenate (`a"b c"d` → `ab cd`, `"a""b"` → two tokens,
  `a""b` → `ab`). Nested references expand recursively.
- **Bounds.** 1 MiB raw bytes per file, 4 MiB raw response-file bytes across the command line, depth 8, 10,000
  contributed tokens, 32 files. A breach is `CLI001`/2 naming the file and limit. Missing/unreadable/directory/
  invalid/oversized files are usage errors (`CLI001`/2), not `CLI002`/3.
- **`--`/position/`--json`.** `@file` before `--` expands; `--` ends option parsing and expansion (later `@file` is
  literal), including inside a file. Expansion happens before arity validation, so `--input @file` replaces the value
  with every token (a multi-token value in a single-value position is a usage error) while `--input=@file` is literal.
  A `--json` inside a file is an ordinary option. If expansion fails, report mode is decided from `--json` in the raw
  arguments or successfully expanded tokens, and only when a command is recognised outside the failed file; a
  response-file error emits no JSON-Lines events.
- **AOT gate.** `./tools/verify.sh aot` (part of `all`) publishes a minimal smoke host for `linux-x64` with
  `PublishAot`/`TrimMode=full` and zero IL2xxx/IL3xxx warnings, publishes a **separate** positive control that emits
  IL2026/IL3050, and runs the native `--help`, `--version`, and a parse error that exits 2. Missing clang/lld/
  ILCompiler is a hard failure, never a skip. It is a local gate; main-branch CI does not run it. The real CLI
  publish is recorded as evidence (first-party reflection-based JSON-converter diagnostics), with packaging owning the
  final AOT decision.

### 2. Build pipeline and events

Orchestration lives in `Mocassin.Packages.Build`, not in the compiler and not in the CLI.

```csharp
public interface IBuildPipeline
{
    IAsyncEnumerable<BuildEvent> BuildAsync(BuildRequest request, CancellationToken cancellationToken = default);
    Task<BuildResult> BuildToCompletionAsync(BuildRequest request, CancellationToken cancellationToken = default);
}

public sealed record BuildRequest
{
    public required string ProjectPath { get; init; }
    public string? TargetPath { get; init; }             // required unless Preview
    public BuildTemplateId? BuildTemplateId { get; init; }
    public JobTemplateId? JobTemplateId { get; init; }
    public ParameterizationId? ParameterizationId { get; init; }
    public string JobSelection { get; init; } = "all";
    public bool Preview { get; init; }
    public bool Overwrite { get; init; }
    public bool Compact { get; init; }
    public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;
    public bool WarningsAsErrors { get; init; }
    public DateTimeOffset? CreatedUtc { get; init; }
    public BuildOptions Options { get; init; } = new();
}

public sealed record BuildOptions
{
    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMilliseconds(100);
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
    public int EventChannelCapacity { get; init; } = 256;
}

public enum BuildStage { Load=0, Select=1, Validate=2, Compile=3, ValidateBuild=4,
    Parameterize=5, ExpandJobs=6, GenerateAndWriteJobs=7, Publish=8 }
public enum BuildStatus { Succeeded=0, Failed=1, Cancelled=2 }
public enum BuildFailureKind { None=0, Io, Load, TemplateSelection, JobSelection, Compilation, Validation,
    Parameterization, JobExpansion, LatticeGeneration, Preview, PackageWrite, Internal }

public sealed record BuildResult(
    BuildStatus Status, BuildFailureKind Failure, BuildIdentity Identity,
    ImmutableArray<Diagnostic> Diagnostics, BuildSelection? Selection,
    JobSelectionResult? JobSelection, BuildPreview? Preview, PackageWriteResult? Package,
    ImmutableArray<BuildStageTiming> Timings, TimeSpan Elapsed);

public abstract record BuildEvent;
// BuildStarted(expanded, selected), BuildStageStarted/Completed, BuildProgress(stage, completed, total, current,
// elapsed), BuildDiagnostic, BuildLog, BuildFinished(result)
```

- `None` accompanies success/cancellation. `Io` covers project/output/disk/writer I/O; `Load` covers parse/content/
  load validation; `JobSelection` covers a malformed/empty/out-of-range expression; `Preview` covers invalid preview
  data. The CLI distinguishes `PROJ010` (unknown template, exit 1) from `CLI004` (ambiguous/wrong kind, 2) and
  `CLI005` (job selection, 2) by diagnostic code.
- `BuildResult.Identity` is authoritative for report hashes/signatures. Each value is null until its stage runs, so an
  early failure still yields a valid report; the CLI never recomputes one.
- `BuildResult.Preview` is the single preview output. When `Preview` is true the pipeline evaluates selected
  configurations **inside the pipeline** after expansion and `--jobs` filtering, using the injected preview service and
  the same mapping code as the job-expansion preview. The typed payload (job template, total,
  collections/configs/optimizers/dopings, elapsed) is null in a full build. The CLI and GUI map it; neither reloads or
  recompiles, and there is no second preview implementation.
- Diagnostics are deduplicated, deterministically sorted, and authoritative; events are live feedback only. The
  library never adds CLI-only diagnostics.
- `BuildResult.Package` carries the writer result; `package.published` is `Package is not null`, so a
  post-publication cancellation reports `published = true`.
- `BuildRequest.Options` is the only injection point (interval, clock, channel capacity); there is no ambient config.
- The pipeline is constructed with production services by default and shares one preview service between build-stage
  validation and the preview builder; a default validation pipeline has no build stage, so enabling it alone is a
  silent no-op. An internal constructor accepts services for real-object tests.
- The library never chooses an exit code, prints, or reads process state.

**Ordered stages.**

```text
1 Load            ProjectStore(ValidateOnLoad=false).LoadAsync(projectPath)
2 Select          build template / job template / parameterization, output path
3 Validate        validation pipeline, RunBuildStage=false (stages 1–4)
4 Compile         IModelCompiler.Compile(project, options, token)
5 ValidateBuild   same pipeline, RunBuildStage=true, with the compiled model
6 Parameterize    IParameterizationService.Validate then Apply (or the implicit default)
7 ExpandJobs      expand the complete template; apply job selection
  Preview         (preview only) BuildPreviewBuilder over selected descriptors; stop
8 Generate+Write  parallel supercell generation + serialized writes
9 Publish         CompleteAsync (checkpoint, fsync, atomic rename)
```

- The build loads once and validates in memory (not via the file entry point); `validate` keeps the file entry point.
- The validation pipeline is constructed with the job-template build stage sharing the preview service. Both calls use
  named arguments and the build token.
- The pre-compile call runs load/model/cross-domain/feasibility and fails model errors before paying for a compile; the
  post-compile call runs the compiled-bound job/position/optimizer/doping checks. The repeated stages are cheap and the
  report deduplicates exact diagnostics; no second validation API is added.
- Selection runs before compilation. Expansion runs over the **complete** template before `--jobs` filtering, so IDs,
  seeds, and lattice requests are identical to a full build.
- `BuildStarted` is emitted after expansion, when both counts are known; `BuildFinished` is emitted exactly once in a
  `finally`, including early failures and cancellation. Stage events for load/select/validate/compile/validate-build/
  parameterize/expand therefore precede `build.started`; consumers must accept that order.
- Cancellation is checked at every stage boundary, before each job, and inside compiler/validation/parameterization/
  preview/writer calls. Errors stop the build; warnings are collected and reported.
- `--preview` runs stages 1–7, evaluates, stores the typed result, and stops: no duplicate-job lattices, no writer, no
  file.
- Post-publication verification is **not** a pipeline stage; the caller composes it with the verifier so Packages does
  not depend on Results. Its timing is caller-composed.

**Delivery/parallelism.** Events go to a bounded channel (`EventChannelCapacity`, default 256, wait mode), so a slow
consumer slows the build instead of losing events. Progress is throttled (100 ms default) with the last progress always
emitted. `--parallel` maps to the compiler and lattice-generation degrees; generation runs in parallel and writes are
serialized in **ascending `JobId`** order with a reorder window of `max(2, 2×parallel)`. Output order, job rows, lattice
dedup, signatures, and the canonical summary are identical for any parallelism; the writer is the only component
touching the temp database and is never called concurrently. `--compact` uses compression quality 9 plus vacuum and
changes only compressed bytes/size.

### 3. Build selection and output

| Input | Meaning |
| --- | --- |
| `--template <buildTemplateId>` | Project build template: a named job template + parameterization + output name |
| `--job-template <jobTemplateId>` | Job template; overrides the build template's |
| `--parameterization <parameterizationId>` | Parameterization template; overrides the build template's |

Resolution: with `--template`, resolve by ID (a job-template ID here is `CLI004` with a hint; an unknown ID is
`PROJ010`/exit 1). Otherwise exactly one build template is used, or several produce `CLI004` listing IDs. The job
template comes from `--job-template`, else the single project job template, else `CLI004`; no job template cannot
expand (`CLI004`/2). The parameterization comes from `--parameterization`, else the build template's, else the single
project template, else the implicit default when none exist, else `CLI004`. Overrides may combine; the report records
effective IDs. A project with job templates but no build templates is the normal sample case and selects
automatically when there is one.

Implicit default: no template means pair/group values 0 eV, kinetic frequencies the compiled 1e13 Hz, MMC rules the
compiled default, and all-zero site energies; the report sets `implicitDefault = true` and `id = null`, and
completeness warnings are suppressed. An explicit empty template still emits them and may still build;
warnings-as-errors turns them into exit 4. A selected template's `siteEnergies` is the only site-energy source in
the package; one template applies to every job.

Output: `-o` is used verbatim after full-path resolution. Without `-o`, a build template's `OutputName` with `.msl`
appended if missing (a stem; separators or `..` are `CLI004`), else `<project-stem>.msl` in the project directory.
`--preview` accepts no `-o` and rejects `--force`/`--compact` (`CLI001`/2).

### 4. Job selection

```text
selection := "all" | item ("," item)*
item      := integer | integer "-" integer
```

IDs are 1-based over the complete expansion. Tokens are trimmed; empty/non-integer/zero/negative/descending tokens are
`CLI005`/2. Duplicates are removed, overlaps/adjacent ranges merged, result sorted ascending; an ID above the count is
`CLI005` with the count. `all` and omitting `--jobs` are equivalent. The canonical expression is `all` when every job
is selected, else a comma-joined sorted merged form with no spaces. The **normal form** is written to
`schema_info.job_selection`, so `1,2,3` and `1-3` produce the same package, `1-1000` on a 1000-job template becomes
`all`, and `5,2,2` becomes `2,5` with a gap. Selection applies after full expansion and before generation; unselected
jobs are never generated, written, or verified, and `job_id` values remain full-expansion IDs, so solver `--job`
arguments stay stable. Preview accepts `--jobs` and reports expanded/selected counts, but never writes a selection. The
CLI pre-validates syntax before load; the pipeline parses again after expansion where the count is known.

### 5. Errors, exit codes, CLI diagnostics

Human mode writes stage/progress to **stderr** and the final summary to **stdout**. A full build renders ten steps
(nine stages plus caller verification); preview renders eight and ends with a preview line whose elapsed time comes
from the preview payload. The generate line is the only progress bar and reports completed/total and the current job.
ETA is CLI-computed from 8–64 samples, display-only, and never affects reproducibility.

| Exit | Meaning |
| ---: | --- |
| 0 | Success (warnings allowed unless promoted) |
| 1 | Validation, model, invalid/truncated package, or unhealthy doctor |
| 2 | Usage/argument error: parse, response file, selection ambiguity, job-selection syntax/range, reserved command/option, preview with a write option |
| 3 | I/O error: project, output, disk, missing/unreadable input, existing target without `--force` |
| 4 | Compilation or parameterization error, including promoted parameterization warnings |
| 5 | Partial success — reserved for future multi-job commands; never emitted by `build` |
| 6 | Cancelled by the user |
| 10 | Unexpected internal error |

`build` is all-or-nothing: a selected job failing generation/preview writes nothing and exits 1; I/O exits 3;
compilation/parameterization exits 4; unexpected writer/internal failure exits 10. It never publishes a package that
silently omits requested jobs.

The CLI maps results in one place: success→0; cancelled→6; failed with `None`→10; `Io`→3; `Load`→1;
`TemplateSelection` with `CLI004`→2 or only `PROJ010`→1; `JobSelection` with `CLI005`→2; `Validation`/`JobExpansion`/
`LatticeGeneration`/`Preview`→1; `Compilation`/`Parameterization`→4; `PackageWrite` with a `PKG` error→1, otherwise
10; `Internal` or an unhandled exception→10. Load failures map `NotFound`/`TooLarge`/`Io` to `Io` and `InvalidContent`
to `Load`. A writer `IOException`/`UnauthorizedAccessException` is `Io`; other writer exceptions are `Internal`. A
post-publication verification failure is not a build failure: the CLI keeps the status, sets `verification = "failed"`,
and exits 1.

Cancellation is a status, not a CLI diagnostic: the pipeline returns `Cancelled`, the CLI adds the `CLI006` info and
exits 6. `validate` keeps its 0/1/2/3 contract and report; preview adopts the build table. A missing project is 3;
an unparseable project is 1. A missing package is 3; a corrupt readable package is 1 with `PKG`/`CLI009`. An unexpected
exception maps to `CLI007`/10 (full stack only when `MOCASSIN_DEBUG=1`).

Codes live in the Contracts CLI namespace so the composed catalogue includes them without a Packages→CLI edge:

| Code | Severity | Meaning |
| --- | --- | --- |
| `CLI001` | error | Usage/argument error: parse, unknown command/option, missing value, conflicts, invalid response file |
| `CLI002` | error | I/O failure with no domain diagnostic |
| `CLI003` | error | Output exists and overwrite was not requested, or `new` would replace a file |
| `CLI004` | error | Template/parameterization selection missing, ambiguous, or wrong kind |
| `CLI005` | error | Job selection malformed, empty, or out of range |
| `CLI006` | info | Operation cancelled by the user |
| `CLI007` | error | Unexpected internal error |
| `CLI008` | error | Command or option reserved for a later capability |
| `CLI009` | error | Package cannot be inspected/read; run `verify` for detail |

Domain diagnostics keep their own codes; the CLI never rewrites one into `CLIxxx`. Human errors include stage, object
path, one-line message, and hint; the final summary prints raw counts and the exit code.

### 6. JSON reports and events

`validate --json` keeps `validation-v1`. The other commands use one report per command, registered under `reports`:

| Report id | Command | Schema |
| --- | --- | --- |
| `build` | `build`, `build --preview` | `build-v1` |
| `new-project` | `new` | `new-project-v1` |
| `compile` | `compile` | `compile-v1` |
| `inspect` | `inspect` | `inspect-v1` |
| `verify` | `verify` | `verify-v1` |
| `doctor` | `doctor` | `doctor-v1` |
| `clean` | `clean --dry-run` | `clean-v1` |

The shared envelope is `{schemaVersion: 1, kind, ok, exitCode, summary:{errors,warnings,infos}, diagnostics:[]}`.
`ok` is `exitCode == 0`; `summary` counts deduplicated diagnostics; diagnostics use the validation element shape
(`code`, `severity`, `message`, optional `path`, `hint`, `related`). Reports are buffered and written once to stdout;
numbers are invariant, JSON camelCase with two-space indentation; unknown fields are ignored and future fields are
additive within version 1.

Usage-error and early-failure reports contain every field, with `null`/`0`/`false`/`[]`/`"skipped"` where appropriate;
schema `required` means "present", not "non-null".

`build-v1` uses one schema for both modes: `mode`; project/model/document identity; model/parameterization signatures;
effective `selection`; `jobSelection {expression, expandedCount, selectedCount}`; `timings`; `package` (path, sha256,
size, counts, reuse factor, published); `preview`; and `verification` (`passed`/`failed`/`skipped`). Stage names are
lower-case and include the composed `preview`/`verify`; omitted stages did not run. The preview object is a
field-for-field projection of the typed payload; the CLI does not reload, recompile, or re-evaluate. `package` appears
only after publication; the preview is size-neutral. Other reports carry their command-specific fields (project
path/ID/template; compile identity/counts/cache/stages/output hash; package inspection; verification checks and
validity; doctor checks/environment; clean dry-run listing).

JSON-Lines events go to stderr under `--json`; exactly one report goes to stdout. Each line has `schemaVersion = 1` and
a stable name: `build.started` (`total`), `build.stage` (`stage`, `status`, optional `ms`), `build.progress`
(`completed`, `total`, optional `stage`/`current`/`etaS`), `build.finished` (`exitCode`, `wallTimeS`, optional
`published`), `diagnostic` (`code`, `severity`, `message`, optional `path`), and reserved `log`. `build.started`
follows the early stage events; `build.finished` is emitted even when the run fails before it; progress is monotonic;
the manifest records required fields only; consumers ignore unknown events/fields and ordering is guaranteed within one
stream.

### 7. Commands

- **`new`.** Creates `<dir>/<name>.mocprj`; `-o` defaults to the current directory, created if missing. `blank` gives
  an empty valid project with a fresh UUIDv7, 32-byte hex seed, supplied name, and clock timestamps. `ceria` starts from
  an embedded copy of the ceria sample including its parameterization template (no job template), replacing project
  identity/seed/name/timestamps and copying the parameterization template content unchanged (template ID,
  `CreatedUtc`, `modelSignature`, and `siteEnergies`; template IDs are project-scoped); the embedded asset's canonical
  model hash must equal the sample's and its parameterization template must carry the same site energies (freshness
  test). The name is a display name and file
  stem: trimmed, one `.mocprj` suffix stripped, empty values/separators/`..`/control/platform-invalid characters/
  length over 128 rejected (`CLI001`/2). The project is validated in memory (a template defect is `CLI007`/10), written
  to a temp file, and moved without overwrite (`CLI003` on collision); it never opens the editing lock.
- **`compile`.** Loads parse-only, validates without the build stage, and compiles. Validation errors exit 1; compile
  errors exit 4. `-o` writes the canonical compiled-inspection document atomically and replaces an existing derived
  file (a directory target exits 3). Human mode prints a summary and the model signature. It never parameterizes,
  expands jobs, or writes a package.
- **`build` / `build --preview`.** `build` runs the pipeline and writes/verifies. `--preview` runs stages 1–7 plus
  preview evaluation and emits the preview report with no package and `verification = "skipped"`; it creates no file.
  `--warnings-as-errors` promotes validation-stage warnings; because parameterization options have no warning flag, the
  pipeline inspects the returned diagnostics and fails with `Failure = Parameterization` (exit 4) before the writer
  opens. Compile/package warnings stay warnings. After publication the command verifies with default options;
  verification errors exit 1 and the file remains. First-signal cancellation covers SIGINT and (on Unix) SIGTERM; a
  second signal falls back to the platform default.
- **`inspect`.** Read-only wrapper; it never opens writable and never requires sidecars. Human mode prints the header,
  signatures, counts, collections, temperature/field ranges, size, reuse factor, and recorded selection. A missing file
  is 3; a fatal read failure is `CLI009`/1 with a hint to run `verify`. It tolerates non-fatal defects (those are
  `verify` findings).
- **`verify`.** Read-only wrapper with default options; prints ordered checks and `PKG` diagnostics; exits 0 valid, 1
  invalid, 3 missing/unreadable. It never mutates the package or writes a results store.
- **`doctor`.** Checks runtime/OS/architecture; SQLite availability and version; write permission in the current
  directory; free disk (below 100 MiB warns); embedded symmetry catalogue load/version/SHA/setting count; embedded
  blank/ceria templates load and validate; configured solver (`MOCASSIN_SIM` or `mocassin-sim` on `PATH`) with
  `--version`. `healthy` is true when no check fails; a missing solver warns, a configured-but-broken solver fails.
  Every check is injectable; the solver probe has a 5 s timeout. `doctor` must exit 0 on CI.
- **`clean --dry-run`.** Only the dry run is implemented. Without `--dry-run` it exits 2 with `CLI008` and a pointer to
  the deletion capability; no file or row is deleted. With `--json` it still emits one report (`dryRun = false`,
  `removedCount = 0`, `CLI008`). `--dir` defaults to the package directory; it lists `Job%05d` directories, optionally
  filtered by `--older-than`, with paths, IDs, timestamps, and sizes, and opens the package read-only to report its
  selection and count. `--results` is reserved (`CLI008`/2).
- **Reserved commands.** `simulate`, `collect`, `evaluate`, `export`, and full `clean` are defined and exit 2 with
  `CLI008`; they do not accept `--json` and print no report.

### 8. Cancellation, dependencies, layout

| Point | Behaviour |
| --- | --- |
| During load/select/validate/compile/parameterize/expansion/preview | Token reaches the services; no writer; exit 6 |
| Before the writer opens | No temp file; exit 6 |
| During generation or writes | Disposal deletes the temp file; existing package untouched; exit 6 |
| During completion before rename | Writer cancellation deletes the temp file; existing package untouched; exit 6 |
| After rename, before/during verification | New package remains; `published = true`, `verification = "skipped"`, exit 6 |
| Second signal | Handler released; platform default |

A cancelled build never returns `Succeeded`, never leaves a partial package, and never emits partial success. A partial
**selection** is a successful build of a recorded subset.

```text
Mocassin.Cli ──► Mocassin.Packages ──► Mocassin.Contracts ──► Mocassin.Compilation ──► Mocassin.Symmetry
     │                  │                                                            │
     │                  └──► Mocassin.Core ◄───────────────────────────────────────────┘
     ├──► Mocassin.Results ──► Mocassin.Contracts / Mocassin.Core
     └──► Mocassin.Compilation (read-only use for `compile` and the inspection writer)
```

- The build pipeline uses the project store, validation pipeline, compiler, parameterization service, job expander,
  supercell generator, and package writer. It does not reference Results; verification is composed by the CLI (which
  does) and later by the GUI.
- Contracts CLI owns the descriptors; Packages composes them into the catalogue; the CLI constructs diagnostics. No
  Packages→CLI or Results→Packages edge. The CLI has an explicit Compilation reference for `compile`.
- The parser is the only new production package and is CLI-only; the JSON-schema library is test-only.
- Layout: `Mocassin.Packages/Build/` (pipeline/request/options/result/event/selection/preview/job-selection) with a
  `Build/Internal/` folder for the scheduler, diagnostic merger, and the single shared preview builder. The CLI is
  organised by command domain (`CommandLine`, `NewProject`, `Compile`, `Build`, `Validation`, `Inspect`, `Verify`,
  `Doctor` with `Doctor/Checks`, `Clean`, `Diagnostics`) rather than a `Commands/` bucket. Namespaces match folders;
  each folder stays under 20 direct files and each file under 800 lines.
- Tests mirror the source, plus an AOT smoke host and positive control. Test doubles are limited to the clock, the
  solver probe, the doctor-check list, console cancellation, and write/disk failure injection; everything else uses
  real objects, real SQLite, and real files.

## Interfaces and contracts

- The command graph and typed binding are the only parse path; no library references the parser.
- Parse errors are `CLI001`/2; help and root version exit 0; a subcommand version is `CLI001`/2.
- Response files are bounded and CLI-owned; library defaults are not the contract.
- The pipeline emits the fixed stage order, typed events, and one result; the CLI maps the result to an exit code in
  one place.
- `BuildResult.Identity` is authoritative for report hashes/signatures.
- `BuildResult.Preview` is the only preview output; CLI and GUI map the typed payload.
- Selection precedence and the job-selection normal form are contracts.
- Reports share one envelope and diagnostic shape; each report id has a generated schema.
- `CLI001`–`CLI009` are stable API; domain diagnostics are never rewritten.

## Acceptance criteria

`validate` exits 0 with expected warnings and unchanged output. `build samples/jobs/ceria-temperature-sweep.mocprj`
produces a verifiable package using the implicit default and writes `job_selection = "all"`. `--jobs 1-3` writes jobs
1–3 with full-expansion IDs; `--jobs 2,5` writes exactly those with a gap and the same IDs as a full build. `--jobs`
normalizes equivalently and rejects malformed/zero/descending/out-of-range input with exit 2. Selection auto-selects a
single recipe, lists IDs on ambiguity, honours overrides, and uses the implicit default when no template exists.
`--force` atomically replaces; without it an existing target exits 3 with the original byte-identical. Cancellation
before publication leaves no temp file and preserves the package; after publication it leaves the package and exits 6.
`--json` prints exactly one schema-valid report per command (including usage errors); help/version/reserved emit none;
stderr is JSONL-only; `--quiet` additionally suppresses stage/progress/log. Help, command help, and root `--version`
exit 0; parse errors exit 2 with `CLI001` and never the library's 1; negative values reach handlers; `--` ends parsing.
Response files follow the documented quoting, comment, recursion, path, `--`, option-position, `--json`, and limit
rules, with usage errors mapped to `CLI001`/2. `verify.sh aot` passes as specified. `build --preview` writes nothing,
reports preview mode, projects the typed payload, and exits with the build table; a library caller gets the same
payload without a reload/recompile. `clean --json` without dry-run reports `CLI008` and deletes nothing. `new` templates
create valid fresh projects; `compile -o` writes the inspection; `inspect`/`verify` read a real package. `doctor` exits
0 on CI with a missing solver warning; `clean --dry-run` lists only. `--parallel` 1 and 4 produce identical signatures
and summary with ascending job rows. The CLI builds and verifies 10⁴ jobs within the package budget.

## Test strategy

| Test | Assertion | Tier |
| --- | --- | --- |
| Parser/help | Library conventions (options, `--opt=value`, `--`, negative numbers, missing/unknown/conflicting options, no bundling); help/root version 0; root-only version; parse errors exit 2 with CLI text; default 1 never returned | PR-fast |
| Response files | Quoting/whitespace/CRLF, golden tokenizer cases, `#`, recursion, cwd paths, `@`/`@@`, `--`, option position, `--json`, all limits, usage-error mapping; failed-file report rule | PR-fast |
| Exit codes | Every failure kind/status maps as documented; `JobSelection`, `Preview`, `PackageWrite` with/without `PKG`, `None`/`Failed`; exit 5 never emitted | PR-fast |
| Options/selection | Request options reach clock/throttle/capacity; auto-select, multiple templates, overrides, unknown/wrong-kind IDs | PR-fast |
| Job selection | Grammar pre-validation, normalization, dedup/merge, `all`, range/gap errors, inspect metadata | PR-fast |
| Build/partial | Ceria sample builds/verifies; selected IDs and gaps preserved; unselected lattices absent | PR-fast |
| Preview | No file, preview mode, typed payload from the shared builder, `--jobs` filter, no reload/recompile, compile errors exit 4 | PR-fast |
| Force/cancel/parallel/compact | Existing target 3; `--force` replaces and preserves on failure; cancellation before/after publication; identical signatures at 1 and 4; compact keeps signatures and verifies | PR-fast |
| Warnings | Validation warnings exit 1; promoted parameterization warnings exit 4; unflagged build succeeds | PR-fast |
| JSON/events | Each report validates against its schema; usage errors still print one; clean without dry-run `CLI008`; no report for help/version/reserved; JSONL schema; stage events precede started; finished exactly once | PR-fast |
| AOT smoke | Zero-warning host publish, positive control emits IL2026/IL3050, native parse error exits 2, missing toolchain fails hard | Release gate (local) |
| Commands | New/compile identity and validation; inspect/verify valid/corrupt/truncated/missing; doctor healthy and injected failures; clean dry run lists only | PR-fast |
| Validate regression | Human/JSON output and exit codes unchanged | PR-fast |
| Performance | 10⁴ jobs build + verify under 10 min / 2 GB; ceria 100 jobs < 5 s | Nightly/release |

Test doubles are limited to the clock, solver probe, doctor-check injection, console cancellation, and write/disk
failure injection. A CLI test calls the application entry point with string writers and asserts exit code,
stdout/stderr, files, and JSON, never private call counts.

## Dependencies

Depends on spec-06/07 (validation), spec-08 (compiler), spec-09 (parameterization), spec-10 (job expansion/lattices),
and spec-11 (package writer/verifier). Constrains the GUI build UI, which consumes the same pipeline and typed preview.
Depends on `../adr/0015-cli-parser-system-commandline.md` and
`../adr/0013-format-compatibility-and-api-versioning.md`.

Open question: the final AOT/single-file packaging decision and Windows/macOS AOT remain packaging work; only
`linux-x64` is proven. Open question: 10⁴-job verification cost may require a reduced post-build check with full
verification left to `verify`, recorded as a deliberate deviation. Open question: `new` creates a missing output
directory while `compile`/`build` do not; the asymmetry is deliberate and documented.

## Risks

| Risk | Mitigation |
| --- | --- |
| CLI and GUI diverge | Both consume the same pipeline/events; the CLI is formatting only |
| Preview diverges or forces a reload | The pipeline owns the typed preview through the shared builder; one evaluation is tested |
| Build-stage validation silently skipped | The pipeline constructs the validation pipeline with the job-template stage and shares the preview service; a test asserts compiled-bound checks run |
| `--warnings-as-errors` unplumbed | Validation options on both calls; parameterization diagnostics post-filtered; tests pin exits 1/4 |
| Partial builds confuse IDs | Full-expansion IDs, normalized `job_selection`, inspect shows the expression |
| Progress overhead | 10 Hz throttle, bounded channel, final-event guarantee |
| Parser/library behaviour changes | Exact pin; our command graph/binding; convention tests; upgrades are recorded dependency changes |
| Library parse errors leak exit 1 | Mapping in one place; a test asserts default 1 never returned; help/version stay 0 |
| Response files exhaust memory | CLI-owned tokenizer, raw-byte/depth/token/file limits; self-reference fails at the depth bound |
| AOT regresses | Required local gate with a clean host and separate positive control; missing toolchain fails hard; only `linux-x64` proven |
| Duplicate parser creeps back | The shared graph is the only parse path; no library references the parser |
| `--force` destroys a good package before verification | Atomic publication and write-time self-checks; verification failure reports with the package left in place |
| Ceria starter drifts | Embedded model hash and parameterization template (`modelSignature`, `siteEnergies`) equal the sample; freshness test; `ProjectTemplateTests` and `NewProjectCommandTests.CeriaStarterMatchesTheAuthoredModel` |
| Platform cancellation differences | Console cancel key everywhere, POSIX signal registration on Unix; Windows gate |
| Report schema churn | One schema version per report; additive fields; generated schema tests |
| Output-name path escape | Treated as a file-name stem; separators/`..` rejected |
