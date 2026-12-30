# Building a Simulation Package

A build turns a validated project into one immutable `.msl` package: the shared compiled model, one initial
lattice per job, and each job's resolved settings. The package is the complete input for the Rust solver; the
solver never reads `.mocprj`. The format and its verification rules are in
[Simulation package format](../reference/msl-format.md).

## Pipeline

| Stage | What happens |
| --- | --- |
| Load and validate | Read the `.mocprj`, migrate it if needed, and run the project validation pipeline (load/model/cross-domain/feasibility). Build only proceeds without error diagnostics. |
| Compile | `ModelCompiler` produces the immutable compiled model (positions, sites, pair/cluster links, transitions, simulations) and its compiled-model signature. |
| Validate job templates | The build stage runs the compiled-bound job-template, position, optimizer, and doping checks with the compiled model. |
| Parameterize | `ParameterizationService` applies the selected parameterization, or the implicit default when the project defines none, and produces the applied tables and the parameterization signature that becomes `models.signature`. |
| Expand jobs | `JobTemplateExpander` resolves collections and configurations in authored order and emits deterministic job descriptors with 1-based, gap-free job IDs and a 32-byte seed per job. |
| Generate supercells | `SupercellGenerator` applies the requested supercell size and doping, and reports the applied versus requested fractions. |
| Write and publish | `SimulationPackageWriter` inserts the model row, then streams each job: lattice payload (content-addressed and deduplicated), job payload, and the payload-derived columns, in batches. It decodes every payload it writes as a self-check, then checkpoints, fsyncs, hashes, and atomically renames the temp file to the target. |
| Verify | The CLI runs the read-only package verifier after publication and reports the ordered `PKG` checks. |

## Options

`PackageBuildOptions` controls the build:

| Option | Default | Meaning |
| --- | ---: | --- |
| `CompressionLevel` | `3` | Zstd quality for every payload, `1..19`. It maps by identity to the in-box encoder quality. Values outside the range are rejected. |
| `Overwrite` | `false` | Replaces an existing target. Without it, a build never overwrites a published package. |
| `Vacuum` | `false` | Runs `VACUUM` before publication. It costs time and is not needed for correctness. The CLI’s `--compact` sets this **and** `CompressionLevel = 9` as one size preset. |
| `BatchSize` | `500` | Job rows per committed transaction. |
| `AdvisorySizeBytes` | 2 GiB | Emits the `PKG009` advisory warning when the package is larger. It is a warning, not a failure. |

The build request also carries the target path, the project ID, a non-empty job-selection expression (for
example `all` or `1-100,250`), and a caller-supplied `created_utc`. The clock is never read implicitly, so a
rebuild is comparable.

## Reproducibility

Two builds of the same project, parameterization, and job set produce:

- identical model, parameterization, and lattice signatures;
- an identical `package-summary-v1` projection;
- deterministic job IDs and seeds;
- payload bytes that are stable on the same runtime patch.

Build metadata (`created_utc`, `app_version`, `generator`), file size, and payload byte hashes may differ, and a
future Zstandard runtime patch may change compressed bytes. None of that changes the logical content, the
signatures, or the canonical summary. Compare builds with `package-summary-v1`, not with raw file bytes.

## Failure behaviour

The writer builds in a temp file beside the target, uses WAL and batch commits, then checkpoints to
`journal_mode=DELETE` before publication. A cancelled or failed build deletes the temp file and leaves an
existing package untouched. A disk-full or I/O error surfaces as an `IOException` and does not truncate a valid
package. Publication is the filesystem atomic rename after the file (and, on Unix, the containing directory) is
fsynced; see [Repository and file layout](../reference/file-layout.md). Windows keeps the file fsync plus atomic
replace and skips the directory fsync, which has no equivalent there.

## Verification

`PackageVerifier` runs ten ordered checks and reports `PKG001`–`PKG010` with their documented severities; see
[Diagnostics](../reference/diagnostics.md). Verification opens the package read-only, never mutates it, and is
also where a hostile package is contained: payload bounds are checked before allocation and a malformed package
produces diagnostics, not a crash. A package with any error-severity `PKG` code is not a valid build result.

## Desktop build, deploy, and history

The **Build** workspace (**Model → Build**, `model.open.buildTemplate`, or `F5` for the active project) is one
project-scoped master-detail document with three sections: **Build template**, **Build**, and **Deploy and
history**. The same shared `IBuildPipeline`, selection/path resolvers, preview builder, compiler, parameterization,
expander, writer, inspector, verifier, and package reader are used as the CLI; the GUI builds the current in-memory
project snapshot (unsaved edits included), never saves the project, and never moves undo/dirty state.

### Build templates and selection

A build template binds a name, one job template, one parameterization template, and an output-name stem. The
left table lists **Name**, **Default**, **Job template**, **Parameterization**, **Output name**, **Signature**, and
**Status** with the shared search, sort, severity filter, and Add/Remove/Duplicate action row. **New template**
opens an uncommitted form with unique generated name and safe output stem; Apply commits one undo entry and
Revert discards it. Apply is disabled when a required reference is missing, read-only, structurally invalid, or in
recovery mode. The output-name stem rejects empty values, `/`, `\`, and `..` with `PROJ020`; missing references show
`PROJ010`/`PROJ011` inline and in Problems with links to the owning Job templates or Parameterizations editor.

**Compile model** validates and compiles a model-only snapshot for signature comparison (**Compile**/`Cancel`, off
the UI thread). The Signature column/card reports **Current**, **Stale**, **Incompatible**, or **Unknown** against
the stored parameterization signature; a model edit invalidates the compiled signature and shows *The model
changed — compile to check signatures.* Saving does not invalidate it, and preflight becomes stale until refreshed.
**Set as default** writes the app-local default marker in `mocassin.settings` without a project edit or undo;
the write runs asynchronously without blocking the UI thread, and a write failure is a non-fatal inline warning.
Deleting the default template clears the marker and undo does not restore it. Read-only projects keep Set as
default, compile, preflight, build, deploy, and history actions enabled while template edits are disabled.

Effective selection follows the CLI: the explicitly selected row, else a valid default marker, else the single
project build template, otherwise the resolver's project-defaults path (a single job template and parameterization,
or an implicit default parameterization). When several templates exist with no selection/default, Build is disabled
with *Select a build template or set a default before building.*; `Ctrl+Shift+B` opens the template picker
(template options plus **Project defaults (no build template)** when they resolve). The app-local marker itself
does not change CLI auto-selection.

### Preflight and build options

The shared preview pipeline supplies the **Preflight** card: model signature, effective selection (including
implicit defaults and output name), expanded/selected job counts and canonical job-range expression,
per-collection/config summaries, diagnostics, and the panel-computed target path from `BuildPathResolver`. It
auto-runs debounced on open, selection changes, and valid job-range changes with cancellation and version guards;
a project edit marks it stale and **Refresh preflight** reruns it. A failed preview clears stale summary values and
shows a plain selection/failure message without inventing diagnostic codes.

The preflight card also shows the owner-approved GUI-only advisory package-size estimate from 26B's
`JobTemplateWorkspaceService.EstimatePackageBytes` with the exact text: *Advisory estimate of variable job/lattice
package data (uncompressed, no lattice reuse; excludes shared model payload); measured exactly after a build.* It
is advisory, uncompressed/upper-bound, not persisted in settings/history, not part of any package/report/hash, and
not part of the CLI `build-v1` contract.

Build options are: output path (text plus **Browse…**, blank uses the template stem or project stem `.msl`),
**Overwrite existing package** (`--force`), **Compact Zstd** (`--compact`), partial job range (default `all`, same
grammar as `--jobs`, inline syntax feedback), and parallelism (`1..256`, default processor count, same expressions
as CLI). The target pre-check reports invalid paths, missing parent directories, directory targets, and existing
targets without overwrite inline before creating any file; Build stays blocked until corrected.

### Stages, progress, cancellation, log, and result

A build runs on a background coordinator with one active build per project and a bounded event stream marshalled to
the UI thread. The six display stages are **Validate**, **Compile**, **Parameterize**, **Expand**, **Write**, and
**Verify**. Stage completion is event-faithful and monotonic: a pipeline phase completion records detail/elapsed
without asserting success, a stage completes when the next distinct stage starts or the build succeeds, failures
mark only the running stage (with the actual underlying phase: load, select, validate, compile, validate-build,
parameterize, expand, write, publish), and Verify remains **Pending** for failed or pre-publication-cancelled builds,
**Skipped** after publication when verification never starts, and **Cancelled** only when a started verification is
interrupted. Verification is caller-composed after publication and never mutates the package; a verification
failure keeps the published package, shows `PKG` diagnostics, and records `verificationFailed`.

Progress shows completed/total, current job, elapsed, and a display-only ETA from a bounded 8–64-sample window.
**Cancel build** (`Shift+F5` or closing the Build document/replacing the project) cancels the coordinator token;
before publication the writer's temp file is deleted and any existing package is preserved, while cancellation
after publication keeps the published package and verification history stays `skipped`. The log pane is read-only,
timestamped, bounded to the latest 5,000 entries with a trimming note, records real phase names and diagnostics
without asserting phase success at phase end, and **Export log…** writes a UTF-8 no-BOM text file via the text save
picker.

The result card shows outcome, package path, byte size, job count, duration, effective selection, verification
status/checks/diagnostics, and actions **Open folder**, **Inspect**, **Verify**, **Copy summary**, and **Export
log…**. Inspect and Verify are read-only, off-thread, cancellable, and report I/O or invalid-data problems as plain
inline errors without mutating the package; the summary matches `mocassin inspect`. The paged job table reads
published packages through the read-only `MslPackageJobReader` (200 rows per page, ordered by job ID, with
Previous/Next paging, collection/config, kind, temperature, lattice, and doping columns; partial builds keep
gaps). It never materializes all 99,999 jobs or creates result rows; the card states that collected results live in
the `.msr` store, not in the package. A model edit while a build runs shows the captured-snapshot warning.

### Deploy and HPC helpers

**Deploy and history** contains local deploy, HPC helper, and build-history cards (not a modal dialog). Local
deploy copies a published or selected history package to an existing destination folder with an optional bare
deployed file name (defaults to the source file name; `.msl` is appended if missing; path separators, rooted
paths, `..`, control characters, source/destination collisions, symlinks/reparse points, and existing targets
without **Overwrite existing package** are rejected). Source and destination paths are canonicalized (including
symlinked directory aliases) before the collision check, so a destination directory that aliases the source
package's directory cannot replace the source. Copying is staged, length/SHA-256 verified, and atomically renamed;
the source package is never modified. Optional **Write SLURM helper**, **Write PBS helper**, and
**Create jobs output folder (`jobs/`)** write a shell-safe scheduler script (`-slurm.sbatch` / `-pbs.pbs`), sorted
job list (`<stem>.jobs.txt`), and optional empty `jobs/` directory. Per ADR 0019, local deploy does not create
per-job folders or copy shards; when `jobs/` is created, the generated scripts set `IO_ROOT="$SCRIPT_DIR/jobs"` and
pass `--io-root`, and without it they use the scheduler default (`$SLURM_SUBMIT_DIR` for SLURM,
`${PBS_O_WORKDIR:-$PWD}` for PBS). Scripts single-quote literal names, validate raw array indices and job IDs,
require the sibling job list and package, preserve the solver exit code with
`exec "$SIM" --db "$DB" --job "$job_id" --io-root "$IO_ROOT"`, and never use `module`, `eval`, or `--seed`.

The standalone **HPC helpers** card generates one SLURM or PBS script and sorted job list next to the current or
selected history package, with explicit overwrite confirmation for existing helper files and no source mutation.
Remote SSH/SFTP deploy and remote submission remain deferred; no credentials are stored.

### History

Every terminal build appends a project-keyed entry in the app-local `mocassin.settings` `build` block:
completed UTC time, outcome, package/target path, build-template ID/name snapshot, job count, size, duration, and
verification (`passed`, `failed`, or `skipped`). Closing or replacing the Build workspace while a build is
cancelling still records the cancelled terminal attempt in that project's history. The newest-first list is capped at 20 per project; selecting a row
sets the package source for Inspect/Verify/job table/deploy/helper, and missing package paths show **Missing
package** with package actions disabled (history is still copyable). **Clear history** removes only the current
project's entries after confirmation. History survives reopen/restart on the same machine but is not portable
across machines or clones; a history save failure is a non-fatal warning and never changes the build outcome.
Completion shows a passive notification naming the project and package (information on success, warning on cancel,
error on failure/verification failure). Build diagnostics are published to the Problems **Build** source and are
cleared only when that project's Build workspace closes/replaces; switching projects only changes displayed rows.

## Command line

The full workflow is available without the GUI:

```sh
# Create and validate a model starter.
mocassin new ceria-model -o work --template ceria
mocassin validate work/ceria-model.mocprj

# Build, inspect, and verify the ceria job sample.
mocassin build samples/jobs/ceria-temperature-sweep.mocprj -o work/ceria.msl
mocassin inspect work/ceria.msl
mocassin verify work/ceria.msl
```

A newly created project is a model starter with no job template; add a job template in the **Job templates** editor (Model → Job templates) before
building it. A useful ceria job sample is `samples/jobs/ceria-temperature-sweep.mocprj`; the model-only
`samples/ceria/ceria.mocprj` has no job template and cannot expand jobs.

### Recipe selection

- `--template <id>` selects a project **build template** (job template + parameterization + output name).
- `--job-template <id>` selects a job template directly and overrides the build template’s job template.
- `--parameterization <id>` overrides the build template’s parameterization.
- With no options, a project with exactly one build template uses it; a project with no build template and
  exactly one job template uses that; several candidates are an error listing the IDs.
- A project with `parameterizations: []` uses the implicit default: `0 eV` pair/group and site energies, and the
  compiled `1e13 Hz` kinetic frequencies. It emits no `PRM003`/`PRM006`.

### Partial jobs

`--jobs` builds a subset of the complete expansion:

```sh
mocassin build ceria.mocprj -o partial.msl --jobs 1-3,7
```

IDs are the full build’s 1-based IDs, so they stay stable between a partial and a full build. The package
records the canonical selection (`1-3,7`; `all` for a full build) in `schema_info.job_selection`, and
`mocassin inspect` shows it. Unselected jobs are absent and leave gaps.

### Preview

`mocassin build ceria.mocprj --preview` runs validation, compilation, parameterization, and expansion, then
evaluates the selected configurations through the same pipeline preview builder that the GUI uses and reports
each collection, configuration, optimizer, lattice size, and doping outcome. It never creates or modifies a
`.msl`; the report is a projection of the library’s typed preview result, not a second evaluation.

### Progress and cancellation

Human progress goes to stderr and the final summary to stdout. The first Ctrl+C (or SIGTERM on Unix) requests
cancellation: before publication the temp file is deleted and an existing package is untouched; after
publication the new package remains and the command exits 6. Progress is throttled and shows an ETA.

### Replacement and size

- An existing package is not replaced without `--force`.
- The target's parent directory must exist; `build -o` does not create it. A directory target, a missing
  parent, or an invalid path is `CLI002`/3 before any load.
- `--compact` uses Zstd quality 9 plus `VACUUM`; it changes compressed bytes and size, not signatures or the
  canonical summary.
- `--parallel <n>` controls compilation and lattice generation (`1..256`); omitting it uses the processor
  count, while `--parallel 0` is a range error. Package writes stay serialized in job order, so `--parallel 1`
  and `--parallel N` produce the same logical package.

### Verification

After writing, `build` runs the package verifier and reports `PKG` diagnostics. `mocassin inspect` and
`mocassin verify` can inspect or re-verify a package at any time, read-only. A verification failure after a
build exits 1 and leaves the published package in place.

### Exit codes

| Code | Meaning |
| ---: | --- |
| 0 | Success (warnings allowed unless `--warnings-as-errors` promotes them). |
| 1 | Validation/model error, invalid package, or unhealthy `doctor`. |
| 2 | Usage error, selection ambiguity, malformed `--jobs`, reserved command/option. |
| 3 | I/O error, missing/unreadable input, existing target without `--force`. |
| 4 | Compilation or parameterization error, promoted parameterization warning. |
| 5 | Reserved for multi-job commands; `build` is all-or-nothing. |
| 6 | Cancelled. |
| 10 | Unexpected internal error. |

See the [CLI reference](../reference/cli.md) for every command, option, report, and event.

## Sizing guidance

The build CLI reference workload (10,000 mixed 6×6×6/8×8×8 ceria jobs) built and verified in 3.76 s with about
148 MiB peak RSS and a 9.2 MiB package on the AMD Ryzen 7 7840U development host; the method and stage timings
are on the [performance page](../performance/index.md). The earlier package-writer evidence used a 10×10×10 workload
and is kept for comparison. Packages grow with the number of distinct
lattices, the supercell volume, and the model tables. The writer reports the lattice reuse factor and an advisory
size warning. If a campaign is too large, reduce duplicate campaigns, use a smaller supercell, choose
`--compact`, or move derived results to the `.msr` store.
