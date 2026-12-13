# 19A — Single-job `mocassin-sim` KMC run path and sharded job folders

**Slug:** `19a-solver-cli`. **Base:** `main` `8813140fb661e8e6d536e679c8c0fe93c3c7aa86`. **Extras:** `design-review`.
This note is frozen before implementation, reviewed working-only, and deleted before the merge. It is not a review
record.

This design implements the first slice of spec 19: the production single-job `mocassin-sim` KMC run path, the
sharded job-folder contract, state sink/source wiring, signals, logs, `solver.json`, and the documented exit
mapping. It changes the job-folder contract in `spec-19` §2 and `data-contracts.md` from one folder per job to
contiguous 1000-job-id shards. It does not implement batch execution, extensions, MMC resume, MMCFE, the .NET
orchestrator, or any downstream consumer.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md), [`process/README.md`](../process/README.md),
[`workflow.md`](../process/workflow.md), [`reviews.md`](../process/reviews.md) §§3–4,
[`discovery.md`](../process/discovery.md), [`codebase-design.md`](../process/codebase-design.md),
[`tdd.md`](../process/tdd.md), [`gates.md`](../process/gates.md),
[`spec-19`](../specifications/spec-19-solver-cli-hpc-and-extensions.md),
[`data-contracts`](../specifications/data-contracts.md) §§5.2–5.3,
[`spec-16`](../specifications/spec-16-kmc-engine.md), [`spec-17`](../specifications/spec-17-mmc-engine.md),
[`spec-18`](../specifications/spec-18-tracking-statistics-and-state-writer.md), ADR
[0013](../adr/0013-format-compatibility-and-api-versioning.md) and
[0014](../adr/0014-extension-abi-and-trust-boundary.md), and `spec-12` read-only for the .NET boundary.

## 1. Change boundary

### In scope

- The `mocassin-sim` single-job option surface: `--db`, `--job`, `--io`, `--io-root`, `--stdout`, `--seed`,
  `--threads`, `--jump-log-max-ev`, `--extension`, `--extension-config`, `--no-extensions`, `--log-level`,
  `--log-format`, `--log-file`, `--dry-run`, `--validate-only`, `--no-state`, `--help`, and `--version`.
- The sharded job-folder layout: 1000-job-id buckets, deterministic range names, job-prefixed files inside a
  shard, resume lookup, collision rules, atomic writes, traversal rejection, free-space warning, and temporary
  cleanup.
- The KMC run path: package/job loading, seed override, context initialization, `KmcEngine`, `FileStateSink`,
  `FileStateSource`/`ResumeAdapter`, `ProgressSink`, `Clock`, `--jump-log-max-ev`, `--no-state`, and
  `--validate-only`.
- The prefix-capable state seam: `FileStateSink`/`FileStateSource` gain prefixed constructors so a run writes
  `<p>-run.mcs`/`<p>-prerun.mcs` and resume probes the same names. This is a file-name/constructor change in
  `mocassin-solver/src/state`; the `.mcs` schema, writer, reader, and resume payloads are unchanged.
- Exit codes 0, 10, 11, 12, 13, 14, 15, 16, and 18; `AlreadyCompleted` 18; the `<p>-run.mcs`-first resume rule.
- First- and second-signal handling (SIGINT and SIGTERM; Unix `SIGUSR1`), Windows Ctrl+C, the human statistics
  dump, structured logs, and the exact `solver.json` schema and atomic write.
- The normative edits to `spec-19` §1–§2, §4–§5, §7, interfaces, dependencies, acceptance, and test strategy;
  `data-contracts.md` §5.2, §5.3, the `collect` and `clean` sentences, and the job-folder fixture sentence; and
  the new ADR 0019.

### Out of scope / deferred

- **19B**: `mocassin-sim batch`, bound worker pools, `--parallel`, `--fail-fast`, `--continue-on-error`, `--json`,
  batch partial-success exit 5, and the SLURM/PBS/MPI wrappers under `tools/hpc/`. 19A fixes the shard contract
  those tools must use, but does not implement them.
- **19C**: the extension ABI, extension loading, `--extension` execution, `--extension-config` parsing, exit 17,
  and the extension trust boundary. 19A exposes the options and rejects any request with exit 10.
- **19D / 17C**: MMCFE, `mmcfe.db`, MMC resume, MMC `.mcs` compatibility, and the MMC run path. 19A runs KMC only;
  an MMC job may be inspected by `--dry-run` and validated by `--validate-only`, but a run exits 10.
- The .NET `simulate`/`collect`/`evaluate`/`clean` orchestration, the `.msr` writer, the GUI run queue, the 3D
  viewer, spec 20, spec 22, spec 28, spec 31, and packaging.
- The full 18C derived statistics (transport, per-particle blocks, conductivity, diffusion, Haven ratio). 19A
  emits the stable 19A subset of the statistics dump described in §6.
- Any change to the KMC physics, the `.mcs` schema/writer/reader, or the package format.

### Why one reviewable change

The KMC engine, the state sink/source, and the state document already exist and are tested. 19A adds prefixed
constructors to the solver-side adapters and is the first production composition of those seams with a process
contract, so the CLI, the shard mapping, the signal guard, the log/statistics streams, and `solver.json` must land
together: a run path without the shard contract would write the wrong file names; a shard contract without the
run path would be dead code; splitting signals from the run path would make the cancellation acceptance
untestable. The change is reviewable because every new behaviour crosses one of four seams: the clap surface, the
pure shard-path function, the engine composition (context + prefixed sink/source + progress + clock), or the
process boundary (signals, logs, `solver.json`, exit code). The existing engine and state crates remain the single
scientific and wire implementations.

### Planned paths

- `src/rust/crates/mocassin-cli/src/cli.rs` (option surface), `main.rs` (routing), `logging.rs` (streams),
  `dry_run.rs` (unchanged summary), and new `run.rs`, `shard.rs`, `signal.rs`, `solver_json.rs`, `statistics.rs`.
- `src/rust/crates/mocassin-cli/tests/cli.rs` (option/help/version/usage), new `tests/shard.rs`,
  `tests/run.rs`, `tests/signals.rs`, `tests/exit_codes.rs`, and `tests/support/mod.rs`.
- `src/rust/crates/mocassin-solver/src/state/file_sink.rs`, `source.rs`, and `mod.rs` for the prefixed
  `FileStateSink`/`FileStateSource` constructors; new
  `src/rust/crates/mocassin-solver/tests/state_prefixed_names.rs`. The existing unprefixed constructors and
  default `run.mcs`/`prerun.mcs` names remain and delegate to the same code.
- `src/rust/crates/mocassin-solver/src/context/mod.rs` and `build.rs` for the validate-only entry point; the
  existing `kmc` and `clock` modules are otherwise unchanged.
- `src/rust/crates/mocassin-msl/src/lib.rs` for the public supported-format constant used by `--version`.
- `src/rust/Cargo.toml`, `src/rust/crates/mocassin-cli/Cargo.toml`, and
  `src/rust/crates/mocassin-solver/Cargo.toml` as needed for §2.6. The CLI gains `mocassin-state` only as a
  dev-dependency for reading the written `.mcs` in tests; it does not gain `mocassin-state` or `StateWriter` as a
  production dependency.
- `docs/reference/cli.md` (published `mocassin-sim` reference), `AGENTS.md` (current-state paragraph),
  `dev/docs/specifications/spec-19-solver-cli-hpc-and-extensions.md`,
  `dev/docs/specifications/data-contracts.md`, and new `dev/docs/adr/0019-job-output-sharding.md` plus the ADR
  index row.
- No .NET project, no package writer, no `.mcs` schema, and no results-store path changes.

### Acceptance delivered here

1. A KMC job runs from a package and writes `<job>-run.mcs`, `<job>-prerun.mcs` when the pre-run runs,
   `<job>-stdout.log`, `<job>-stderr.log`, and `<job>-solver.json` in the selected shard, with no per-job
   directory.
2. The shard name is deterministic from the job id and package width: 999 → `0000-0999`, 1000 and 1001 →
   `1000-1999`, sparse 1500 → `1000-1999`, and a package with a 10000+ job widens every shard name to five digits.
3. A completed job exits 18 on rerun, writes a fresh `solver.json` with `exitCode = 18`, and does not rewrite the
   completed state.
4. `SIGINT` or `SIGTERM` during a run finishes the current block, writes a resumable `<p>-run.mcs` or
   `<p>-prerun.mcs` unless `--no-state`, flushes the logs, writes `solver.json` with `exitCode = 15`, and exits
   15; a second signal exits 15 immediately.
5. `--no-state` performs no `.mcs` read or write, including ignoring an existing completed `<p>-run.mcs` and
   starting fresh; `--validate-only` writes nothing and reports validation with its documented limits;
   `--dry-run` keeps the frozen write-free summary.
6. `--seed` is the effective seed in the state metadata and `solver.json.seedHash`; `--jump-log-max-ev` changes
   the serialized histogram range.
7. Path traversal, absolute/reserved/cross-stream redirect names, and symlinked job files are rejected; no file
   is written outside the shard.
8. Same package, binary, platform, and seed produce identical counters, tracker values, histograms, and RNG state.
9. The prefixed state source resumes from `<p>-run.mcs`/`<p>-prerun.mcs`, and the prefixed sink writes those exact
   names; the unprefixed default names are used only by the still-supported unprefixed constructors.

### Deferred acceptance (not claimed by 19A)

- `batch --jobs 1-10 --parallel 4`, batch failure policy, batch exit 5, and independent worker seeds.
- The SLURM/PBS/MPI wrappers and scheduler test harness.
- Extension load/config/panic containment and exit 17.
- MMCFE annealing, histogram, resume, and `mmcfe.db`.
- GUI job-folder discovery, live monitoring, collection, and analysis.
- Full 18C derived transport statistics and per-particle dump blocks.

## 2. CLI surface

### 2.1 Usage

```text
mocassin-sim --db <project.msl> --job <id> (--io <shard-dir> | --io-root <jobs-root>)
             [--stdout <file>] [--seed <hex32>] [--threads <n>]
             [--jump-log-max-ev <f64>]
             [--extension <path>] [--extension-config <json>] [--no-extensions]
             [--log-level <error|warn|info|debug|trace>]
             [--log-format human|json] [--log-file <file>]
             [--dry-run | --validate-only] [--no-state]
             [--help] [--version]
```

`--job` is the HPC-friendly single-job form. `batch` is not a subcommand in 19A; `mocassin-sim batch ...` is an
unknown argument and exits 10.

### 2.2 Options, defaults, and conflicts

| Option | Default | Rule |
| --- | --- | --- |
| `--db <path>` | required | `.msl` package; opened read-only. A missing/non-file/unreadable path is 16; an unusable package is 11. |
| `--job <id>` | required | 1-based `u32`; `0` is a value error (10); an absent id is 10. |
| `--io <shard-dir>` | — | The exact shard folder, used verbatim. Required with `--job` unless `--io-root` is given. Created only for a run. Conflicts with `--io-root`. |
| `--io-root <jobs-root>` | — | The jobs root; the shard is `<jobs-root>/<range>/`. Created only for a run. Conflicts with `--io`. |
| `--stdout <file>` | process stdout (tee) | Run only. A bare job-prefixed file name in the shard that is not a reserved output or the other stream's log; redirects the process human dump. The job-folder `<job>-stdout.log` is always written. Conflicts with `--dry-run`/`--validate-only`. |
| `--seed <hex32>` | package seed | Exactly 64 hex characters, case-insensitive. Applies to a fresh run; a resume must match the state's seed hash or fails 12. |
| `--threads <n>` | `1` | `1..=256`. Only 1 is effective in 19A: the Monte Carlo trajectory is single-threaded and deterministic. `n > 1` is accepted, logged, and does not parallelize initialization because 19A has no parallel initializer. |
| `--jump-log-max-ev <f64>` | `5.0` | Finite and `> 0`; passed to `KmcOptions::jump_log_max_ev`; serialized as the histogram maximum. |
| `--extension <path>` | none | Any use is 10: "the extension ABI is implemented in 19C". Conflicts with `--no-extensions`. |
| `--extension-config <json>` | none | Requires `--extension`; any use is 10 for the same reason. |
| `--no-extensions` | true behavior | Accepted and logged as a no-op; 19A never loads an extension. |
| `--log-level <level>` | `info` | `error`, `warn`, `info`, `debug`, `trace`; the only filter. `RUST_LOG` is ignored. |
| `--log-format <format>` | `human` | `human` or `json`; affects structured logs, not the statistics dump. |
| `--log-file <file>` | process stderr (tee) | Run only. A bare job-prefixed file name in the shard that is not a reserved output or the other stream's log; redirects the process structured log. The job-folder `<job>-stderr.log` is always written. Conflicts with `--dry-run`/`--validate-only`. |
| `--dry-run` | off | Loads and validates the package/job, prints the frozen dry-run summary, writes nothing, exits 0. No `--io` creation. Conflicts with `--validate-only`, `--stdout`, `--log-file`, and `--no-state`. |
| `--validate-only` | off | Loads/validates the package/job and the context input/resume binding without building a full context; writes nothing; exits 0 when valid. Accepts `--io`/`--io-root` only to find the resume state; does not create them. Accepts `--no-state` to validate a fresh run. Conflicts with `--dry-run`, `--stdout`, and `--log-file`. |
| `--no-state` | off | For a run, skips resume selection and forces `NoSaving`: no `.mcs` read or write. For `--validate-only`, validates the fresh path. Rejected with `--dry-run`. |
| `--help` | — | Clap help; exits 0. |
| `--version` | — | Prints the version block in §2.5; exits 0. |

- **Run I/O requirement.** For a run, exactly one of `--io`/`--io-root` is required. Both together are a clap
  conflict; neither is a runtime 10 with the message "a run needs --io <shard-dir> or --io-root <jobs-root>".
  `--dry-run` and `--validate-only` need neither and never create either.
- **`--io` is the shard, not a job folder.** `--io ./run1` writes `./run1/<job>-run.mcs`, not
  `./run1/run.mcs` and not `./run1/Job00001/run.mcs`.
- **`--io-root` is the root.** `--io-root ./jobs --job 1500` writes
  `./jobs/1000-1999/1500-run.mcs`. The bucket is computed by `job_id / 1000`, not by the selected set.
- **No shard-size option.** The 1000-job bucket is fixed by the contract. 19A adds no `--shard-size`,
  `--jobs-per-folder`, or equivalent; those would make folder names depend on invocation flags and break resume.
- **Reserved redirect names.** `--stdout` may not name `<p>-run.mcs`, `<p>-prerun.mcs`, `<p>-solver.json`,
  `<p>-mmcfe.db`, `<p>-stderr.log`, or either `.bak` state sidecar; `--log-file` may not name those state/summary
  files, `<p>-stdout.log`, or either `.bak` sidecar. The two options also may not name the same file. These are
  10 before the shard is opened; no reserved file is touched. Naming the corresponding stream's own job log
  (`--stdout <p>-stdout.log`, `--log-file <p>-stderr.log`) is allowed and deduplicates to one sink.

### 2.3 `--dry-run` versus `--validate-only`

- `--dry-run` is the existing inspection path: open the package read-only, load and validate one job (model,
  lattice, signature, indexes, job settings), and print the frozen `dry-run-v1` summary from
  `tests/contracts/packages/msl-v1/dry-run-v1.txt`. It does not build a `SimulationContext`, does not inspect a
  resume state, does not create a shard, and does not write a log or `solver.json`. It accepts an MMC job.
- `--validate-only` is the phase-0 + phase-1 pre-flight check: open/load the job with the seed override, use
  `FileStateSource::with_prefix(...).select()` to find the prefixed resume file when an I/O location is given and
  `--no-state` is absent, and run the new `SimulationContext::validate` entry point. A missing state file is
  fresh, not an error; a probe/read failure is 16. That entry point performs the phase-0 memory plan and phase-1
  input validation (including the resume binding, goals, and completion classification) without allocating the
  lattice, link, cluster, energy, pool, or jump arenas. It prints `validation: ok` plus the explicit caveat
  `validation: phase-0/1 only; a run may still fail in engine/resume checks or later context phases`, and
  `validation: already-completed` when the resume is complete (exit 0; a run would be 18).
  **Limits:** phase 0+1 does not run the engine-only resume checks (histogram range/step, tracker permutation,
  live mobile mapping) or the later context phases (links, clusters, site/cluster vectors, energy, pools, jump
  status). A `validation: ok` therefore does not guarantee that `SimulationContext::initialize` or
  `KmcEngine::new` will succeed; it is not a full pre-flight. It writes no shard, log, state, or `solver.json`.
  An MMC job validates successfully only when there is no MMC resume state; `FileStateSource::load_kmc`/
  `ResumeAdapter::adapt_kmc` are KMC-only, and MMC resume is 17C/19D. `--validate-only` does not adapt an MMC
  resume for an MMC job.
- The two modes conflict. A validation failure returns the same class code as a run: 11 for a package/schema
  error, 12 for a model/resume error, 15 if cancelled, 16 for an I/O error. A missing `--io` is not an error for
  either mode.

### 2.4 `--stdout` and `--log-file`

- For a run, the job folder always gets `<job>-stdout.log` (human dump) and `<job>-stderr.log` (structured
  logs). Both are opened in append mode, created if absent, flushed after each record/dump, and never deleted.
- The process **also** receives the human dump on stdout and the structured log on stderr by default (tee), so
  HPC capture and interactive use see the same streams as the durable job logs.
- `--stdout <file>` redirects the process human dump to `<shard>/<file>`; the job-folder `<job>-stdout.log` is
  still written. `--log-file <file>` redirects the process structured log to `<shard>/<file>`; the job-folder
  `<job>-stderr.log` is still written. If the named file is the corresponding job log, the CLI opens one sink and
  writes once. The job logs are opened in append mode, so a redirect never truncates them.
- `<file>` must be one bare path component: no `/`, no `\`, no `.` or `..`, no drive prefix, no leading `/`, and
  it must start with `<job>-` (the same decimal job id and width as the shard prefix). Anything else is 10. The
  effective path is `shard.join(file)`; it cannot escape the shard. `--dry-run` and `--validate-only` reject both
  options with 10.
- **Reserved names:** `--stdout` rejects `<job>-run.mcs`, `<job>-prerun.mcs`, `<job>-solver.json`,
  `<job>-mmcfe.db`, `<job>-stderr.log`, `<job>-run.mcs.bak`, and `<job>-prerun.mcs.bak`; `--log-file` rejects the
  same state/summary names plus `<job>-stdout.log`. `--stdout` and `--log-file` may not name the same file. A
  reserved or cross-stream name is 10 before the shard is opened, and no state/summary file is touched.
  Same-stream names (`--stdout <job>-stdout.log`, `--log-file <job>-stderr.log`) are allowed and deduplicate.
- **Positive tee contract:** with `--stdout <job>-extra-stats.log`, the process dump goes to that file while
  `<job>-stdout.log` still receives the dump and is not truncated; with `--log-file <job>-extra.log`, the process
  structured log goes to that file while `<job>-stderr.log` still receives it. A positive integration test asserts
  both.
- A redirect/open failure before the run is 16. A mid-run log write failure is reported once to the other stream
  and does not abort the physics; the authoritative summary is `solver.json`.

### 2.5 Help and version

- `--help` is clap's generated help with the command name `mocassin-sim`, the usage line above, and one
  description per option; it exits 0. `--version` is a clap `long_version` and exits 0 without `--db`/`--job`.
- The `--version` text is exactly four lines:

```text
mocassin-sim 0.1.0
git: <40-hex or "unknown">
package-format: 1 (supported 1)
profile: <debug|release>
```

  The first line is the crate version. `git` comes from an optional `MOCASSIN_GIT_SHA` build environment and is
  `unknown` when absent. The package-format line uses the new `mocassin_msl::SUPPORTED_FORMAT_VERSION` constant
  and the supported range is currently `1..=1`. `profile` is `debug` when `cfg!(debug_assertions)`, else
  `release`.
- Parse errors, unknown options, unknown subcommands, and invalid enum/value/seed/thread/jump-log inputs are 10;
  help and version are 0. `RUST_LOG` is never consulted.

### 2.6 Dependencies

The implementation adds these workspace dependencies, all on the `deny.toml` allow list (MIT/Apache-2.0) and
recorded in the merge `Scope`/free text:

| Dependency | Scope | Why |
| --- | --- | --- |
| `serde_json` | `mocassin-cli` | Exact `solver.json` serialization in production and parsing in tests. |
| `fs4` | `mocassin-cli` | Portable `available_space`/`total_space` for the 90 % free-space warning without unsafe FFI. |
| `ctrlc` (feature `termination`) | `mocassin-cli` | Portable first/second SIGINT/SIGTERM (and Windows Ctrl+C) handler running on a thread, so the second signal can call `std::process::exit(15)` safely. |
| `signal-hook` | `mocassin-cli`, `cfg(unix)` only | `SIGUSR1` atomic flag; no Windows behavior is claimed. |
| `libc` | `mocassin-cli`, `cfg(unix)` dev-dependency | The signal integration tests send `SIGINT`/`SIGTERM`/`SIGUSR1`; `libc` is already a transitive dependency. |
| `mocassin-state` | `mocassin-cli`, dev-dependency only | The CLI process tests read the written `<p>-run.mcs`/`<p>-prerun.mcs` to assert seed/histogram/counter values. It is not a production CLI dependency; the prefixed adapters live in `mocassin-solver`, which already depends on `mocassin-state`. |

No new production dependency is added to `mocassin-solver`, `mocassin-state`, or `mocassin-msl`. The solver's
`mocassin-state` dependency already exists; the `mocassin-state` crate itself is unchanged, and only the
solver-side adapters gain prefixed constructors.

## 3. Sharded job folders and I/O

### 3.1 Shard formula and names

Shards are contiguous, non-overlapping, inclusive 1000-job-id buckets directly under the jobs root:

```text
bucket       = job_id / 1000          // integer division, job_id is 1-based
start        = bucket * 1000
end          = start + 999            // nominal full range, even for a sparse/last bucket
width        = max(4, decimal_digits(package_max_job_id))
shard_name   = format!("{start:0width$}-{end:0width$}")
job_prefix   = format!("{job_id:0width$}")
```

- `package_max_job_id` is the largest job id present in the package (`Package::job_ids().last()`), not the
  selected job and not the job count. The width is therefore stable for every run against the same immutable
  package, including a later batch or resume. A package whose largest id is 999 uses width 4; a package whose
  largest id is 10,000 or 99,999 uses width 5. If a package has no jobs, the requested job load already fails.
- The bucket depends only on the requested job id. A sparse job 1500 is in `1000-1999` even when it is the only
  selected job. The last bucket keeps its nominal full range: job 1500 in a 1500-max package still uses
  `1000-1999`, never `1000-1500` or `1500-2499`.
- Every shard name in one package uses the same width. A package with a 10,000+ id widens all names to five
  digits, so lexicographic order equals numeric order. Examples:

| Package max | Job | Shard | Files |
| ---: | ---: | --- | --- |
| 999 | 999 | `0000-0999` | `0999-run.mcs`, … |
| 1000 | 1000 | `1000-1999` | `1000-run.mcs`, … |
| 1001 | 1001 | `1000-1999` | `1001-run.mcs`, … |
| 1500 | 1500 (sparse) | `1000-1999` | `1500-run.mcs`, … |
| 10000 | 999 | `00000-00999` | `00999-run.mcs`, … |
| 10000 | 1000 | `01000-01999` | `01000-run.mcs`, … |
| 99999 | 99999 | `99000-99999` | `99999-run.mcs`, … |

- Job 0 is invalid. The first bucket still nominally starts at 0 (`0000-0999`) because the formula uses
  `job_id / 1000`; no job-0 file is written.
- The 1000 size is fixed in the contract. It is not configurable; `--io` can name an explicit shard folder, but
  that is a folder choice, not a different bucket size.

### 3.2 `--io` and `--io-root`

- `--io <shard-dir>` is the exact shard folder, used verbatim. The CLI does not append a range or a job folder.
  The job prefix inside the folder still distinguishes jobs.
- `--io-root <jobs-root>` is the jobs root. The CLI appends `shard_name` from §3.1:
  `<io-root>/<shard_name>/`. It creates the root and shard only for a run.
- Exactly one is required for a run. Both conflict. `--dry-run` and `--validate-only` accept either only to read
  a resume state; neither is created.
- A path that exists as a non-directory is 16. A creation/open failure is 16. No `.mcs`, log, summary, or temp
  file is ever placed outside the resolved shard folder.
- The old `Job%05d` folder is not created, read, or consulted. Legacy `run.mcs`/`prerun.mcs` in a per-job
  `Job%05d` folder are not resume candidates.

### 3.3 Files inside a shard

For job id `j` with prefix `p`, in a shard (the explicit `--io` directory or the computed
`<jobs-root>/<shard_name>`):

```text
<shard-dir>/
├── <p>-run.mcs            # final/main MessagePack state; required on success
├── <p>-prerun.mcs         # KMC pre-run state; optional
├── <p>-stdout.log         # human statistics dump; append-only
├── <p>-stderr.log         # structured or human logs/errors; append-only
├── <p>-solver.json        # machine-readable summary; required once the shard exists
└── <p>-mmcfe.db           # optional MMCFE log database (19D; never written by 19A)
```

- `p` is the job id zero-padded to the same `width` as the shard name. There is no per-job directory. A shard
  can contain the files of many jobs, and each file is unambiguous from its prefix.
- The `.mcs` writer's previous-target `.bak` sidecar (`<p>-run.mcs.bak`, `<p>-prerun.mcs.bak`) is writer-managed
  and documented by spec 18 §6. It is never read as a resume candidate and is not part of the resume lookup.
- Logs are append-only and are never truncated or removed by 19A. `solver.json` is atomic-replaced each
  invocation. A fresh run atomic-replaces its own state; a resume continues from the selected state.
- Collision rule: two processes must not run the same job id in the same shard. There is no lock file in 19A;
  19B/HPC scheduling owns duplicate prevention. If they do, atomic writes prevent a partial `.mcs`, but the last
  writer wins and the result is undefined. Files with another job's prefix are ignored.

### 3.4 Resume lookup

For a run without `--no-state`, after resolving the shard folder:

1. Probe `<p>-run.mcs`. If present, it wins. It is decoded and bound to the job. A complete state
   (`abortReason = completed`, phase `run`) exits 18 without a state write. A corrupt, mismatched, or
   incompatible `<p>-run.mcs` fails with its class code; the CLI never falls back to `<p>-prerun.mcs`.
2. Otherwise probe `<p>-prerun.mcs`. If present, decode and bind it; a pre-run state continues the pre-run or
   resets into the main run through the existing engine rules.
3. Otherwise start fresh from the package lattice.

- The lookup never searches another bucket, another shard, a legacy `Job%05d`, or a file with a different
  prefix. `--io` and `--io-root` are the only location inputs.
- The state's `metadata.seedHash` must match the effective job seed. `--seed` on a resume that disagrees fails
  12; it is never silently ignored.
- `--no-state` skips steps 1–3 and starts fresh. This is deliberately stronger than "writes only": a benchmark
  run must not silently resume a previous state. The job flags are also OR'd with `NoSaving`, so the engine
  never calls the state sink.

### 3.5 Atomicity, traversal, and file safety

- `.mcs` writes use `StateWriter` (temp file in the shard, flush, fsync, rename, Unix directory fsync; previous
  target moved to `.bak` when configured). A failed write never leaves a partial `<p>-run.mcs` or
  `<p>-prerun.mcs`.
- `solver.json` uses the same discipline: create a unique hidden temp in the shard, serialize, flush, fsync,
  rename over `<p>-solver.json`, and fsync the directory on Unix. A guard removes the temp on error. The schema
  and write are in §3.6.
- Logs are append streams, not atomic files; they are flushed after each record/dump. A log write failure is
  diagnostic, not a physics abort. A `solver.json` write failure is 16.
- User-supplied file names (`--stdout`, `--log-file`) are one bare path component, must start with `<p>-`, and
  are joined to the shard. Absolute paths, `/`, `\`, `.`/`..`, drive prefixes, or any name that would resolve
  outside the shard are 10. Generated state/summary names are fixed and contain no `..`.
- Before opening any job-folder file for write, a `symlink_metadata` check rejects a symlink target with 16.
  This covers a pre-created `<p>-stdout.log` symlink to an outside path and a `<p>-run.mcs` symlink. The `.mcs`
  rename itself replaces a symlink rather than following it, but the explicit check keeps the contract simple.
- The package is opened read-only; the CLI never constructs a `.msr` path and never writes `.msl`/`.msr`. The
  package's bytes and mtime are unchanged after a run.
- Free space: before a run, `fs4::available_space(shard)` and `fs4::total_space(shard)` are read; when
  `available * 10 < total` (90 % used), a `warn` record is emitted. An unavailable statistic is a `debug` line,
  never an abort. Nothing is deleted. The threshold is a pure function with a unit test at the 89/90/91 %
  boundaries.
- Temporary files are removed on every normal error path by the writer guards. A second signal (which exits
  immediately) may leave a hidden `.tmp`; the next successful write ignores it, and 19A never deletes another
  job's files.

### 3.6 `solver.json` schema

`<p>-solver.json` is a JSON object with `format = "mocassin.solver"` and `formatVersion = 1`, serialized with
2-space indentation, UTF-8, no BOM, `\n` line endings, in this field order:

| Field | Type | Required | Value in 19A |
| --- | --- | --- | --- |
| `format` | string | yes | `"mocassin.solver"` |
| `formatVersion` | uint32 | yes | `1` |
| `jobId` | uint32 | yes | The requested job id |
| `exitCode` | int32 | yes | The process code that will be returned |
| `abortReason` | string | yes | `.mcs` vocabulary: `completed`, `prerun`, `running`, `timeLimit`, `rateLimit`, `cancelled`, or `error`; a pre-run failure uses `error` |
| `wallTimeS` | f64 | yes | Cumulative run wall time from `KmcSummary`, or measured CLI time before/without a summary; 0.0 for an 18 with no work |
| `simulatedTimeS` | f64 | yes | `KmcSummary.simulated_time_s`, the resume state's value for 18, or 0.0 |
| `state` | map | yes | Always two keys: `run` and `prerun`, each a relative `<p>-run.mcs`/`<p>-prerun.mcs` string or `null` |
| `seedHash` | string | yes | `mocassin_rng::seed_hash(&effective_job_seed)`, 64 lowercase hex |
| `counters` | map | no | Present for a run or 18: `cycles`, `mcs`, `success`, `rejected`, `blocked` |
| `error` | string | no | Present for a non-zero failure; absent for 0/18 |
| `createdUtc` | string | yes | ISO-8601 UTC at summary creation, e.g. `2026-12-13T12:34:56Z` |

- `state.run` is non-null when this invocation wrote `<p>-run.mcs` or selected it as a completed resume;
  `state.prerun` is non-null when this invocation wrote `<p>-prerun.mcs` or selected it as a resume. Under
  `--no-state` both are null. Under an early failure before the state sink ran, both are null unless the resume
  source was already selected.
- `counters.success` is the sum of the per-particle `success` counters; `cycles`/`mcs` come from the summary or
  resume. `skip`, `startUnstable`, and `endUnstable` are not in the `solver.json` vocabulary and are not added
  here.
- The file is written once the shard folder exists, for every run outcome including 0, 14, 15, and 18, and for
  setup failures after the job loaded (12/13/16). It is not written by `--dry-run`/`--validate-only`, and it may
  be absent for a package/schema failure before the job loads or a hard crash.
- Paths are relative to the shard folder and contain no `..`. Unknown fields are ignored by readers; a future
  major `formatVersion` is rejected.

### 3.7 Downstream effect (not implemented here)

- **Spec 20 (collector)**: enumerate `<jobs-root>/<shard_name>/<p>-solver.json`, not
  `<jobs-root>/Job%05d/solver.json`; validate `<p>-run.mcs`/`<p>-prerun.mcs` and the `<p>-` logs. The `.msr` row
  key stays the package job id, not the shard path.
- **Spec 28 (GUI run queue)**: "open job folder" opens the shard, and the file viewer selects the job-prefixed
  log/summary; the live event parser is unchanged.
- **Spec 31 (packaging/HPC)**: wrappers pass `--io-root` and rely on the fixed bucket formula; they do not
  create per-job folders.
- **Spec 12 (build CLI `clean --dry-run`)**: its folder listing must learn the shard names and job prefixes; the
  deletion path is still out of scope.
- These consumers are only named here; 19A does not edit their specifications or code.

## 4. Engine wiring and exit mapping

### 4.1 Composition

1. Install the signal guard and logging (§5, §6). Parse errors are 10.
2. Open the package read-only with `ReaderLimits::default()`. A failure uses `PackageError::exit_code()`
   (11 or 16).
3. Load the job with `package.load_job_with_seed(job_id, cli.seed)`. Unknown job is 10; a decode/index/
   signature/scientific error is 11 or 12.
4. If `--dry-run`, print the existing summary and return 0. If `--validate-only`, perform §2.3 and return.
5. Reject an MMC job with 10: "the 19A run path implements KMC only; MMC resume is 17C and the MMC run path is
   19D". `--dry-run`/`--validate-only` remain allowed.
6. Query `package.job_ids()` for `package_max_job_id`, compute the shard and prefix `p` (§3.1), resolve the
   location, create the shard for a run, and check free space. A missing `--io`/`--io-root` is 10; an unusable
   path is 16.
7. Unless `--no-state`, create `FileStateSource::with_prefix(shard, &p)`, call `select()`; if it returns `None`,
   the run is fresh. If it returns a path, call `load_kmc(&job)` to bind it. This probes `<p>-run.mcs` first and
   `<p>-prerun.mcs` second. `StateSourceError::exit_code()` supplies 12/13/16; `NoStateFile` is not used as the
   fresh signal.
8. If `--no-state`, OR `SolverJobFlags::NO_SAVING` into `job.settings.flags` and leave `ContextOptions::resume`
   `None`.
9. `SimulationContext::initialize(job, &ContextOptions { resume, ..default }, Some(&cancel))`:
   - `InitOutcome::AlreadyCompleted` → write logs/`solver.json` with 18 and return 18; no state write.
   - `InitOutcome::Ready(context)` → continue.
10. `KmcEngine::new(&mut context, KmcOptions { jump_log_max_ev, resume: loaded.map(|r| r.kmc), ..default })`.
    `jump_logging` stays at its default true and the engine still forces it off for `noJumpLogging`;
    `frequency_precheck` stays true and the engine forces it off for `deterministic`.
11. Create `FileStateSink::with_prefix(shard, &p)` (default writer and backup policy) inside a recording wrapper
    that remembers which `<p>-` files were written this invocation. The unprefixed `FileStateSink::new`/`with_writer`
    and `FileStateSource::new`/`with_reader` remain as compatibility constructors. Create `CliProgress` (stats
    dump + tracing + `SIGUSR1` flag) and `SystemClock::new()`.
12. `engine.run(&cancel, &mut progress, &mut sink, &clock)`.
13. Map the result: `Ok(summary)` uses `summary.exit_code()`; `Err(KmcError)` uses the error's exit code, with
    sink failures 16, invariants 13, and context/data errors 12.
14. Write `<p>-solver.json` with the outcome (§3.6). A summary write failure is 16. Flush both job logs and the
    process streams, then return the outcome code.

### 4.2 Exit code mapping

| Exit | Source in 19A |
| ---: | --- |
| 0 | Completed KMC run; successful `--dry-run`; successful `--validate-only`. |
| 5 | Never emitted. Batch partial success is 19B. |
| 10 | Parse/value errors; unknown job; missing/conflicting I/O; MMC run; `--extension`/`--extension-config`; traversal/absolute/reserved/cross-stream redirect; `--stdout`/`--log-file` with a write-free mode. |
| 11 | Package/schema/decode/frame/size error, including `job_ids()` failure. |
| 12 | Model/data inconsistency; invalid index/signature; resume binding/goal/seed mismatch; context input/limit error. |
| 13 | Numerical failure or internal invariant, including the existing caught-panic path. |
| 14 | KMC time-limit or rate-limit abort (`KmcAbort::TimeLimit`/`RateLimit`). |
| 15 | Cancelled by a signal, or context initialization cancelled. |
| 16 | I/O error: package open/read, shard creation, log open, state sink, resume read, `solver.json` write. |
| 17 | Never emitted in 19A; extension execution is 19C. |
| 18 | `<p>-run.mcs` (or a resumed context) is already complete; no state write. |

- `KmcSummary::exit_code()` is authoritative for 0/14/15/18. `KmcError::exit_code()` is used for 12/13/16.
- A `solver.json` write failure overrides the run outcome with 16; the contract treats the summary as required
  once the shard exists.
- `AlreadyCompleted` writes no state, but it does write/append logs and atomically replaces `<p>-solver.json`
  with `exitCode = 18`, `abortReason = "completed"`, the resume's counters/time, and `state.run` set.

### 4.3 `--no-state`

`--no-state` has two effects: it skips the resume lookup and ORs `NO_SAVING` into the job flags. A benchmark
therefore starts from the package lattice, runs the configured target, writes no `.mcs`, and still emits logs,
the human dump, and `solver.json` with `state = { "run": null, "prerun": null }`. `solver.json` is still
atomic-replaced; it is not a state file. This is the 19A reading of "benchmark mode"; the normative sentence is
updated from "disables `.mcs` writes" to "disables `.mcs` read and write" in spec-19.

## 5. Signals

### 5.1 Unix

- `ctrlc::set_handler` is registered once with feature `termination`, so SIGINT, SIGTERM, and SIGHUP invoke the
  handler on a dedicated thread. A first invocation stores `first = true` and sets `cancel`; a second calls
  `std::process::exit(15)` immediately. The handler never touches solver data.
- `signal-hook::flag::register(SIGUSR1, dump)` registers an atomic flag. The progress sink checks
  `dump.swap(false)` at every pre-run chunk and main block boundary (and before the final summary); when set it
  writes one `<STATISTICS_DUMP>` block to the human dump without stopping the run.
- The engine checks `cancel` at block/chunk boundaries. A SIGINT or SIGTERM cancellation finishes the current
  cycle/block, writes the final `<p>-prerun.mcs` or `<p>-run.mcs` with reason `cancelled` unless `NoSaving`,
  flushes the job and process logs, writes `<p>-solver.json` with `exitCode = 15` and
  `abortReason = "cancelled"`, and returns 15. A pre-run cancellation is resumable from `<p>-prerun.mcs`; a
  main-run cancellation is resumable from `<p>-run.mcs`.
- The handler is installed before package loading. A signal during load sets the flag; the CLI checks it after
  load and before context initialization and returns 15 without a run. A signal before the shard exists produces
  no `solver.json`; a signal after it exists produces the summary.
- `SIGUSR1` before the first run boundary is coalesced into the first dump; it never stops or changes the RNG.

### 5.2 Windows

- `ctrlc` handles Ctrl+C on a thread. The first Ctrl+C sets `cancel`; the second calls `std::process::exit(15)`.
  Windows has no `SIGUSR1`, so `--log-level`/normal progress is the only dump trigger; the Unix `SIGUSR1` test is
  skipped.
- The Windows branch is compiled by the target-specific dependency but is not exercised by the Linux gates.
  Platform CI for it is deferred to 19B's `platform-ci` extra; 19A records the risk and the manual check.

### 5.3 Signal tests and skips

- Unix-only integration tests are marked `#[cfg(unix)]` and use `libc::kill` on the child process. They spawn a
  long KMC job (a copied package with a large `target_mcsp`), wait for the first progress line or
  `<p>-prerun.mcs`, send the signal, and assert state/log/summary/exit behavior.
- The SIGINT and SIGTERM tests share one `assert_graceful_signal(signal)` helper. Each asserts: exit 15; a
  resumable `<p>-run.mcs` or `<p>-prerun.mcs`; the logs contain the final `<STATISTICS_DUMP>`/finish record;
  `<p>-solver.json` has `exitCode = 15`, `abortReason = "cancelled"`, and the correct `state` path; and a second
  run selects the prefixed state. `sigterm_finishes_the_block_writes_resumable_state_and_exits_15` is named
  explicitly, not covered only by the SIGINT test.
- The Windows handler has a unit test for the first/second decision function plus a compile check; no Windows
  process test runs in 19A. This is recorded as a risk with an owner in §8.

## 6. Logging and streams

### 6.1 `tracing`

- `tracing-subscriber` with the existing human and JSON formats, stderr writer, no ANSI, no target, and
  `--log-level` as the only filter. `RUST_LOG` is ignored.
- Structured records carry `job_id`, `model_signature` (the full 64-hex string on start, a short prefix
  elsewhere if desired), `kind`, `stage`, and `cycle`/`mcs` where relevant. Stages: `load`, `init`, `resume`,
  `prerun`, `main`, `save`, `summary`, `error`. The start record also carries the package path and shard path.
- Levels: `error` fatal; `warn` suspicious model/data, fallback, or the 90 % free-space warning; `info`
  start/finish, normalization, resume, and aborts; `debug` per-block counters, memory plan, skipped resume
  candidates; `trace` per-cycle trace, enabled only by the explicit `--log-level trace` and implemented through
  the existing `TraceSink` seam. Trace is never on by default and must not change the RNG sequence.
- JSON format is one object per line; unknown fields are ignored by readers (ADR 0013). Human format is one line
  per record with the level and message.

### 6.2 Human statistics dump

- The 19A dump is the subset of spec 18 §4 that is available from `KmcProgress`/`KmcSummary`; the full 18C
  per-particle/transport dump is deferred. The stable block is:

```text
<STATISTICS_DUMP>
Status => Completion               : <mcs> / <goal> (<percent>)
Status => Pre run completion       : <mcs> / <prerun goal> (<percent>)   # n/a when no pre-run
Cycles => Total                    : <cycles>
Cycles => Success                  : <mcs>
Time => Program running            : P00DT00H00M12S
Time => Completion ETA             : <iso duration or n/a>
Time => Simulated                  : <simulated seconds>
Rate => Mcs                        : <mcs/s>
Rate => Cycle                      : <cycles/s>
Probability => Norm. Factor        : <k_norm>
Probability => Raw Max             : <raw_max>
ERR_CODE => <exit code>
ABORT_REASON => <abort reason>
STATE_RUN => <p>-run.mcs or null>
STATE_PRERUN => <p>-prerun.mcs or null>
<END_STATISTICS_DUMP>
```

- It is emitted at `max(goal/100, 1)` accepted-step boundaries (about 1 %), at the final summary, and on
  `SIGUSR1`. It is never emitted by `--dry-run` or `--validate-only`. No line contains `NaN` or `inf`; a
  zero/unknown value is `n/a`.
- The dump goes to the job `<p>-stdout.log` and, by default, process stdout. `--stdout` redirects the process
  copy (§2.4). Structured logs and errors go to `<p>-stderr.log` and, by default, process stderr; `--log-file`
  redirects the process copy. The two streams are never mixed.
- `solver.json` is the machine-readable summary and is not a substitute for the logs; the logs include the
  human dump and progress, the JSON includes the exit code and counters.

## 7. Tests

### 7.1 Unit tests (pure seams)

`src/rust/crates/mocassin-cli/src/shard.rs`:

- `shard_for_999_is_0000_0999`
- `shard_for_1000_is_1000_1999`
- `shard_for_1001_stays_in_1000_1999`
- `sparse_1500_uses_1000_1999`
- `last_bucket_keeps_its_nominal_full_range` (1500-max package, job 1500 → `1000-1999`)
- `width_widens_uniformly_above_9999` (10,000-max package: 999 → `00000-00999`, 1000 → `01000-01999`, 10000 →
  `10000-10999`)
- `file_prefix_uses_the_shard_width`
- `traversal_and_absolute_redirect_names_are_rejected` (`.`, `..`, `a/b`, `/x`, `C:\x`, `x` without the prefix)
- `reserved_and_cross_stream_redirect_names_are_rejected` (state/summary/`.bak`, the other stream's log, and
  `--stdout`/`--log-file` naming the same file)
- `low_space_warning_is_true_at_ninety_percent`

`src/rust/crates/mocassin-cli/src/solver_json.rs`:

- `the_summary_schema_has_the_contract_fields_and_order`
- `state_paths_are_relative_and_have_no_parent_components`
- `atomic_write_leaves_no_temp_on_success`
- `atomic_write_removes_temp_on_injected_failure`

`src/rust/crates/mocassin-cli/src/signal.rs`:

- `first_signal_sets_cancel_and_second_requests_immediate_exit` (decision function)
- `sigusr1_flag_is_consumed_once` (Unix)

`src/rust/crates/mocassin-solver/tests/state_prefixed_names.rs`:

- `prefixed_sink_writes_prefixed_run_and_prerun_files`
- `prefixed_source_selects_run_before_prerun`
- `prefixed_source_loads_a_cancelled_prefixed_state`
- `prefixed_source_rejects_a_phase_file_mismatch`
- `unprefixed_constructors_keep_the_default_names`

`src/rust/crates/mocassin-solver/src/context/`:

- `validate_only_runs_the_memory_plan_and_input_validation_without_allocating_arenas`
- `validate_only_reports_completed_resume`
- `validate_only_rejects_a_resume_binding_mismatch`

### 7.2 Process tests

`src/rust/crates/mocassin-cli/tests/cli.rs` (extend):

- `help_and_version_exit_zero` (update version block)
- `version_reports_git_format_and_profile`
- `missing_and_unknown_arguments_are_usage_errors`
- `the_dry_run_summary_matches_the_frozen_format`
- `the_dry_run_writes_nothing`
- `dry_run_rejects_stdout_log_file_no_state_and_validate_only`
- `io_and_io_root_conflict_and_a_run_needs_one`
- `without_dry_run_is_a_usage_error` (rewritten: no `--io`, asserts exit 10 and the
  "a run needs --io <shard-dir> or --io-root <jobs-root>" message, not the old "engines not implemented")
- `threads_above_one_is_accepted_and_logged_as_single_threaded`
- `extension_and_extension_config_are_usage_errors`
- `no_extensions_alone_is_a_no_op`

`src/rust/crates/mocassin-cli/tests/shard.rs` (new):

- `in_place_io_writes_into_the_named_shard_without_a_job_directory`
- `io_root_writes_into_the_computed_shard`
- `sparse_job_1500_lands_in_1000_1999`
- `job_999_1000_1001_boundary_names_and_prefixes`
- `a_five_digit_package_widens_every_name`
- `resume_lookup_ignores_other_prefixes_and_legacy_job_folders`
- `path_traversal_redirect_is_rejected_and_writes_nothing_outside` (guard-removal test)
- `a_symlinked_job_file_is_rejected`

`src/rust/crates/mocassin-cli/tests/run.rs` (new):

- `a_kmc_run_writes_prefixed_run_prerun_logs_and_solver_json`
- `solver_json_state_names_match_the_prefixed_state_files`
- `completed_prefixed_rerun_exits_18_without_rewriting_the_state` (guard-removal test for the 18 mapping)
- `completed_prefixed_rerun_writes_a_fresh_solver_json_with_exit_code_18`
- `resumes_from_a_prefixed_prerun_state`
- `no_state_writes_no_mcs_and_null_state_paths`
- `no_state_ignores_a_completed_run_mcs_and_runs_fresh` (pre-creates a completed `<p>-run.mcs`, asserts exit 0,
  not 18, and no state rewrite)
- `validate_only_writes_nothing_and_does_not_create_the_shard`
- `seed_override_is_recorded_in_solver_json_and_state`
- `jump_log_max_ev_sets_the_serialized_histogram_max`
- `same_seed_produces_identical_counters_trackers_histograms_and_rng`
- `a_run_does_not_modify_the_package_or_create_a_msr`
- `solver_json_and_state_writes_leave_no_temporary_files`
- `stdout_and_log_file_redirect_only_the_process_copy` (pre-seeds `<p>-stdout.log`/`<p>-stderr.log`, runs with
  redirects, asserts the sentinels remain, both job logs still receive content, and the named process files
  contain only their own stream)
- `reserved_and_cross_stream_redirect_names_are_rejected_without_touching_state`
- `mmc_job_run_exits_10_but_dry_run_and_validate_only_are_allowed`

`src/rust/crates/mocassin-cli/tests/exit_codes.rs` (new):

- `exit_00_completed_run`
- `exit_10_bad_arguments_unknown_job_mmc_extension_and_traversal`
- `exit_11_corrupt_package`
- `exit_12_signature_or_resume_mismatch`
- `exit_13_caught_panic`
- `exit_14_time_limit_abort` (mutated package: large target, `time_limit_s = 1`)
- `exit_15_cancelled_by_sigint` (Unix)
- `exit_15_cancelled_by_sigterm` (Unix)
- `exit_16_missing_package_or_unusable_shard`
- `exit_17_and_05_are_not_emitted` (extension request is 10; no batch subcommand)

`src/rust/crates/mocassin-cli/tests/signals.rs` (new, `#[cfg(unix)]`):

- `sigint_finishes_the_block_writes_resumable_state_and_exits_15`
- `sigterm_finishes_the_block_writes_resumable_state_and_exits_15`
- `a_resumed_cancelled_run_selects_prefixed_run_or_prerun_mcs`
- `second_signal_exits_15_immediately`
- `sigusr1_dumps_statistics_and_does_not_stop`

### 7.3 Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --bins
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test cli
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test shard
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test run
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test exit_codes
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test signals
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_prefixed_names
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --lib context::tests::validate
cargo fmt --manifest-path src/rust/Cargo.toml -p mocassin-cli -- --check
cargo clippy --manifest-path src/rust/Cargo.toml -p mocassin-cli --all-targets -- -D warnings
./tools/verify.sh docs --require
```

The design freeze runs only `./tools/verify.sh docs --require`; the implementation freeze runs the full
`./tools/verify.sh all --require` once.

### 7.4 Guard-removal evidence

- Removing the shard formula produces a failing `shard_for_999/1000/1001` or `sparse_1500` test.
- Removing the traversal check makes `path_traversal_redirect_is_rejected_and_writes_nothing_outside` create a
  file outside the shard and fail its `assert!(!outside.exists())`.
- Removing the reserved/cross-stream check makes `reserved_and_cross_stream_redirect_names_are_rejected_without_touching_state`
  overwrite or truncate the state/summary and fail.
- Removing the `run.mcs`-first/18 precedence makes `completed_prefixed_rerun_exits_18_without_rewriting_the_state`
  fail because the rerun would write a new state or return 0.
- Removing the prefix from the state sink/source makes
  `prefixed_sink_writes_prefixed_run_and_prerun_files` and `resumes_from_a_prefixed_prerun_state` fail.
- Removing the atomic `solver.json` rename or its temp guard makes the no-temp/atomic tests fail.
- Removing the `SIGUSR1` flag consumption makes the dump-once test fail.

## 8. Non-goals, risks, and owners

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Signal race between the handler, context initialization, and the summary write | Builder / reviewer | Install before load; check `cancel` after load and at every block; first signal only sets flags; second uses `std::process::exit(15)` on a thread; tests send signals at pre-run and main boundaries. |
| Shard width/formula drift between the CLI, 19B, and downstream readers | Builder / reviewer | One pure `shard.rs` function with 999/1000/1001, sparse, last-bucket, and 5-digit tests; the spec/data-contract text states the same formula; downstream specs are updated only when their implementation lands. |
| Path traversal or a symlinked log/state target escaping the shard | Builder / reviewer | Bare, job-prefixed names only; `Path::join`; `symlink_metadata` rejection; an integration test proves an outside file is not created. |
| Atomicity regression or a partial `.mcs`/`solver.json` | Builder / reviewer | Reuse `StateWriter`; new temp+fsync+rename summary writer with a guard; no-temp and injected-failure tests. |
| State adapters hardcode `run.mcs`/`prerun.mcs`, so the shard contract is not written or resumed | Builder / reviewer | Prefixed `FileStateSink::with_prefix`/`FileStateSource::with_prefix` constructors in `mocassin-solver/src/state`; the default constructors keep the old names; solver and CLI tests prove `<p>-` writes and prefix-aware resume. |
| Resume mismatch or a silent fallback from a corrupt `<p>-run.mcs` | Builder / reviewer | `<p>-run.mcs` wins even when corrupt; `StateSourceError` exit mapping; seed-hash binding; tests for corrupt/completed/wrong-seed states. |
| Large state memory or the 3.5 GiB writer cap | Builder / reviewer | The state crate already fails closed at its cap; the CLI maps the failure to 16; no new buffering beyond the reader's documented bound. |
| Logging volume at `--log-level trace` | Builder / reviewer | Trace is explicit-only; default `info`; per-cycle trace only through the existing `TraceSink`; no trace in the default acceptance or benchmarks. |
| Windows Ctrl+C behavior is not exercised on Linux | Lead / owner | The Windows branch uses `ctrlc` on a thread, shares the first/second decision function, and is deferred to 19B's `platform-ci` extra; 19A records the manual check. |
| Dependency policy or licence failure for the four new crates | Builder | Versions pinned in the workspace; all MIT/Apache-2.0 and on the allow list; `check_dependency_policy.py` and `cargo deny` run in the freeze gate. |
| Downstream spec-20/28/31 readers still assume `Job%05d` | Lead / owner | 19A updates only spec-19 and the data contract; the design note names the follow-up changes required in those consumers, and they are not implemented here. |

### Resolved by the design review

1. **`--no-state`** is resolved as no `.mcs` read and no write, not write suppression alone. A benchmark with an
   existing completed `<p>-run.mcs` starts fresh and must not exit 18; the named test pre-creates that state.
2. **`--validate-only`** is resolved as phase 0 + phase 1 only, with the explicit limit in §2.3: it does not run
   engine-only resume checks or later context phases, so `validation: ok` is not a full pre-flight. An MMC job
   validates only without an MMC resume state.
3. **The tee** is resolved as the contract: job logs are always written, process stdout/stderr are copies by
   default, and `--stdout`/`--log-file` redirect only the process copy. Reserved/cross-stream names are rejected
   and a positive tee test is named.

### Normative pages this change updates

- `spec-19` §1 (single-job usage, `--io`/`--io-root`, fixed buckets), §2 (shard layout, file names, resume,
  atomicity, free space, reserved redirect names, no per-job folder), §4 (batch wording), §5 (HPC mapping),
  §7 (`solver.json` once the shard exists), Interfaces and contracts, Dependencies, acceptance, and test
  strategy.
- `data-contracts.md` §5.2 (`mocassin-sim` usage and semantics), §5.3 (shard folder and `solver.json` state
  paths), the `collect` and `clean` sentences, and the job-folder fixture sentence.
- New `dev/docs/adr/0019-job-output-sharding.md` and the ADR index row.
- `docs/reference/cli.md` (published reference) and `AGENTS.md` (current-state paragraph) at implementation.
