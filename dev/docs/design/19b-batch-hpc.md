# 19B — `mocassin-sim batch` and the HPC wrappers

**Slug:** `19b-batch-hpc`. **Base:** `main` `a48462a450d1ad0b3ccfd6bc34c5c8f434a37892`. **Extras:** `design-review`.
This note is frozen before implementation, reviewed working-only, and deleted before the merge. It is not a review
record.

This design implements the second slice of spec 19: the `mocassin-sim batch` subcommand (selector, bounded
per-job process pool, failure policies, exit-code aggregation, JSON Lines events and final summary, signals) and
the thin SLURM/PBS/MPI wrappers under `tools/hpc/`. It builds on the 19A single-job run path and the ADR 0019
1000-job shard contract without changing the solver engine, the package reader, the `.mcs` schema, or
`solver.json`.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md),
[`README.md`](../../../README.md), [`process/README.md`](../process/README.md),
[`workflow.md`](../process/workflow.md), [`reviews.md`](../process/reviews.md) §§3–4,
[`discovery.md`](../process/discovery.md), [`codebase-design.md`](../process/codebase-design.md),
[`tdd.md`](../process/tdd.md), [`gates.md`](../process/gates.md), [`security.md`](../process/security.md),
[`spec-19`](../specifications/spec-19-solver-cli-hpc-and-extensions.md),
[`data-contracts.md`](../specifications/data-contracts.md) §§5.2–5.5,
[`spec-16`](../specifications/spec-16-kmc-engine.md), [`spec-17`](../specifications/spec-17-mmc-engine.md),
[`spec-18`](../specifications/spec-18-tracking-statistics-and-state-writer.md),
[`architecture.md`](../specifications/architecture.md) §§5.1, 7.3–7.5,
[`quality-strategy.md`](../specifications/quality-strategy.md), ADR
[0013](../adr/0013-format-compatibility-and-api-versioning.md),
[0014](../adr/0014-extension-abi-and-trust-boundary.md), and
[0019](../adr/0019-job-output-sharding.md), and the 19A design note `dev/docs/design/19a-solver-cli.md` in
branch history at `24331fe`.

## 1. Change boundary

### In scope

- The `mocassin-sim batch` subcommand: `--db`, `--jobs` (validated selector: `all`, comma-separated
  `N`/`A-B`, and `@file`), `--io-root` (default current directory), `--parallel` (default
  `min(CPU count, selected jobs)`, `1..=256`), `--fail-fast`/`--continue-on-error` (default
  `--continue-on-error`), `--json`, and the shared per-job options `--no-state`, `--threads`,
  `--jump-log-max-ev`, `--log-level`, `--log-format`, and `--no-extensions`. `--seed`, `--extension`,
  `--extension-config`, `--io`, `--stdout`, `--log-file`, `--dry-run`, and `--validate-only` are not available in
  batch mode (usage error, exit 10).
- Selector parsing, validation, deduplication, normalization, and package-job membership checking in a pure
  `selector` module.
- A bounded pool of independent `mocassin-sim --job` child processes (one process per job), one job-prefixed
  output set per job in its computed ADR 0019 shard, one line per completed job, periodic aggregate progress,
  failure policies, exit-code aggregation including 18 in batch, and a batch supervisor signal policy.
- Batch `--json`: JSON Lines events on stderr and one identical final-summary JSON object on stdout, using the
  existing `events-v1` object shape with three additive batch event names (`batch.started`, `batch.progress`,
  `batch.finished`) and the optional documented `state` field on `sim.finished`. No new schema version and no new
  report format.
- Thin wrappers under `tools/hpc/`: `slurm-array.sbatch`, `slurm-submit.py`, `pbs-array.pbs`, `mpi-run.py`, and
  their README. Python wrappers use the standard library only. The wrappers launch the solver; they contain no
  solver physics, no collection, and no shard-folder creation logic beyond computing job-prefixed redirect names
  where needed.
- The additive contract update: `contracts/manifest.json` event entries and the generated `events-v1` schema,
  the extended `tests/contracts/events-v1.jsonl` fixture, and the matching documentation in `spec-19`,
  `data-contracts.md`, `architecture.md`, `quality-strategy.md`, `docs/reference/cli.md`,
  `dev/docs/development/solver-architecture.md`, `docs/performance/index.md`, `README.md`, and `AGENTS.md`.

### Out of scope / deferred

- **19C**: extension loading, the extension ABI execution, `--extension`/`--extension-config` runs, and exit 17.
  Batch accepts then rejects extension requests with exit 10, matching 19A.
- **19D / MMCFE / CLI MMC**: MMC run/resume wiring, MMCFE, and `mmcfe.db`. Batch runs KMC jobs through the 19A
  path; a selected MMC job fails in its child with exit 10 until 19D lands (under `--continue-on-error` the batch
  reports partial success 5; under `--fail-fast` it stops with 10).
- **Spec 20/22/28/31**: collection, evaluation/analysis, GUI run queue/monitoring, packaging, and release
  artifacts. Collection stays in the .NET `mocassin collect` command; no collection script is added.
- **Changes to the solver, package reader, `.mcs` schema, `solver.json` schema, shard formula, or shard folder
  names.** No solver crate changes beyond the documented CLI debug-only panic hook in `mocassin-cli`. No new
  dependency crate or version; `libc` moves from a Unix dev-dependency to a Unix normal dependency of
  `mocassin-cli` (it is already workspace-pinned and a transitive dependency, and is needed only to forward
  Unix signals to child processes).
- **MPI inside the solver.** `mpi-run.py` launches independent solver processes via `mpiexec`/`srun`.
- **Retry, resume orchestration, locking, or work-stealing.** Duplicate prevention across separate invocations
  remains the scheduler/user's responsibility (ADR 0019); within one batch invocation the selector is
  deduplicated and each selected job is scheduled once.

### Why one reviewable change

Batch execution and the HPC wrappers share one contract: the selector/exit-code/shard-facing surface and the
process-per-job launch model. Batch without the wrappers would leave the documented SLURM/PBS/MPI entry points
unchecked; the wrappers without batch's selector grammar, exit semantics, and job-prefixed invocation rules would
have no canonical implementation to stay aligned with. The change is reviewable because every new behaviour
crosses one of four seams: the pure selector grammar, the batch supervisor (spawn, policy, exit, progress,
events), the process/signal boundary, and the thin scripts. The single-job 19A path is reused unchanged (except
for one debug-only panic hook), so no scientific or format behaviour is duplicated.

### Planned paths

- `src/rust/crates/mocassin-cli/src/cli.rs` (batch option surface and subcommand dispatch), `main.rs` (route to
  batch), new `selector.rs` (pure selector grammar/file reader), new `batch.rs` (supervisor, policies, progress,
  child management, JSON/human output), `events.rs` (generic event writer and `state` on `sim.finished`),
  `signal.rs` (batch force callback/forwarding; single-job behavior unchanged), `run.rs` (debug-only
  `MOCASSIN_SIM_TEST_PANIC_JOB` hook), and `shard.rs` reused unchanged.
- `src/rust/crates/mocassin-cli/Cargo.toml` for the Unix `libc` normal dependency.
- `src/rust/crates/mocassin-cli/tests/support/mod.rs` (helpers to prepare fast multi-job packages), new
  `tests/batch.rs`, `tests/batch_json.rs`, `tests/batch_signals.rs`, `tests/hpc_scripts.rs`, and extensions to
  `tests/cli.rs`, `tests/shard.rs`, and `tests/exit_codes.rs`.
- `tools/hpc/slurm-array.sbatch`, `tools/hpc/slurm-submit.py`, `tools/hpc/pbs-array.pbs`,
  `tools/hpc/mpi-run.py`, `tools/hpc/README.md`, `tools/tests/test_hpc_scripts.py`,
  `tools/license-headers.json`, and `tools/README.md` if its test discovery note needs the new HPC tests.
- `contracts/manifest.json`, regenerated `contracts/generated/schema/events-v1.schema.json`,
  `tests/contracts/events-v1.jsonl`, and `tools/tests/test_contracts_generate.py`.
- Documentation updates listed in §1 and §9.

### Acceptance delivered here

1. `mocassin-sim batch --db ceria.msl --jobs 1-10 --parallel 4 --io-root ./jobs` expands the selector, runs
   the selected jobs with independent package seeds, writes each job's prefixed files into its 1000-job shard,
   and prints one completion line per job plus periodic aggregate progress.
2. A selector accepts `all`, `N`, `A-B`, comma lists, mixed forms, whitespace around items/dashes, and `@file`;
   duplicates/overlaps/adjacent ranges are normalized to sorted unique ids; empty, zero, negative, descending,
   malformed, oversized, and unknown job ids exit 10 before any shard is created or any job is launched.
3. Default `--continue-on-error` records failures, continues, and exits 5 if any job failed; `--fail-fast`
   stops scheduling new jobs, waits for running jobs, and exits with the first failure code. Exit 18 per job is
   success (already completed): all-18 batch exits 18, mixed 0/18 exits 0, and any failure with at least one
   success or continuation exits 5.
4. A batch signal requests graceful stop of the supervisor and each running child, writes resumable state and
   `solver.json` with exit 15 in each child, and exits 15; a second signal force-exits 15 after killing running
   children; Unix `SIGUSR1` is forwarded to running children without stopping.
5. `--json` writes JSON Lines events on stderr (`batch.started`, per-job `sim.started`/`sim.finished`,
   periodic `batch.progress`, final `batch.finished`) and the same final `batch.finished` object as the single
   JSON object on stdout; stderr contains no human text; stdout contains no human progress.
6. A per-job panic or hard failure is contained to that child and recorded as a failed job (caught panic exits
   13), while other jobs continue or fail-fast stops as configured.
7. `slurm-submit.py` prints a valid, shell-quoted `sbatch` command (and optionally submits via argv, no shell)
   for contiguous arrays and non-contiguous job lists, including `--parallel`, `--account`, `--partition`,
   `--time`, and `--mem`; `slurm-array.sbatch` runs the ceria sample through `mocassin-sim --job` on a fake
   scheduler harness; `pbs-array.pbs` covers PBS/Torque; `mpi-run.py` prints or runs one-job-per-rank launches
   via `mpiexec`/`srun` with contiguous or round-robin assignment.
8. No script contains solver physics or collection, all four scripts carry SPDX headers and executable bits,
   Python scripts are stdlib-only, and path/user values are never evaluated by a shell.

## 2. Batch CLI surface, selectors, and seeds

### 2.1 Usage and option table

```text
mocassin-sim batch --db <project.msl> --jobs <selector|@file>
                   [--io-root <dir>]
                   [--parallel <n>]
                   [--fail-fast | --continue-on-error]
                   [--json]
                   [--no-state] [--threads <n>] [--jump-log-max-ev <f64>]
                   [--log-level <error|warn|info|debug|trace>]
                   [--log-format <human|json>] [--no-extensions]
                   [--extension <path>] [--extension-config <json>]
                   [--seed <hex32>]
                   [--help]
```

| Option | Default | Rule |
| --- | --- | --- |
| `--db <path>` | required | `.msl` package, opened read-only by the supervisor for job-id validation and by each child for its run. Missing/unreadable is 16; an unusable package is 11. |
| `--jobs <selector\|@file>` | required | Required non-empty selector. Grammar in §2.2. A malformed selector, empty selection, unreadable/oversized file, or unknown job id is 10 before any shard or job exists. |
| `--io-root <dir>` | current directory (`.`) | The jobs root passed to every child. Created if missing after validation; an existing non-directory or creation failure is 16 before scheduling. Batch has no `--io`: one exact shard cannot hold multiple buckets. |
| `--parallel <n>` | `min(available CPU count, selected job count)` | Integer `1..=256`; `0`, negatives, non-integers, and `>256` are 10. Effective worker count is `min(n, selected job count)`; omitted uses the available parallelism with a minimum of 1. |
| `--fail-fast` | off | Stop scheduling new jobs on the first observed job failure, wait for running jobs, exit with that failure's code. Conflicts with `--continue-on-error`. |
| `--continue-on-error` | on | Record every failure, continue scheduling, exit 5 if any job failed. Passing it explicitly is allowed; it conflicts with `--fail-fast`. |
| `--json` | off | Machine-readable mode: stderr is JSON Lines only, stdout is one final JSON object (§4.4). Human progress is suppressed. |
| `--no-state` | off | Forwarded to every child: no `.mcs` read or write, fresh benchmark start, even if a completed `<p>-run.mcs` exists. |
| `--threads <n>` | none (child default 1) | `1..=256`; forwarded to every child. Still a logged no-op above 1 (the trajectory is single-threaded). |
| `--jump-log-max-ev <f64>` | none (child default 5.0) | Finite and `>0`; forwarded to every child. |
| `--log-level <level>` | `info` | Forwarded to every child's structured log (`<p>-stderr.log`); batch progress/events are governed by `--json`, not by this filter. |
| `--log-format <human\|json>` | `human` | Forwarded to every child's structured log (and its 19A `sim.*` events when `json`). Independent of batch `--json`. |
| `--no-extensions` | off | Accepted no-op and forwarded to every child; conflicts in the parser with `--extension`. |
| `--extension <path>` (append) | none | Parsed for a consistent diagnostic; any use is rejected with 10 before scheduling: "the extension ABI is implemented in 19C". |
| `--extension-config <json>` | none | Requires `--extension` in the parser; any use is rejected with 10 for the same reason. |
| `--seed <hex32>` | none | Parsed for a clear diagnostic; any use is rejected with 10: batch uses each package job's own seed. |
| `--help` | — | Batch help; exits 0. Root `--version` is unchanged; `batch --version` is an unknown option (10). |

- `--io`, `--stdout`, `--log-file`, `--dry-run`, and `--validate-only` are not accepted by `batch` (unknown
  option, exit 10). Per-job redirects need one job-prefixed name and are single-job options; batch always uses
  each job's fixed `<p>-stdout.log`/`<p>-stderr.log` and passes those same names as the child's own
  `--stdout`/`--log-file` to suppress the process stream copy (§3.2).
- Parse errors, including missing required options, invalid values, and `--fail-fast` with
  `--continue-on-error`, are clap errors mapped to exit 10. `mocassin-sim batch` with no other arguments
  therefore remains exit 10 (the existing 19A test continues to hold).
- The root parser keeps the single-job form (`mocassin-sim --db ... --job ...`) unchanged. `batch` is an
  optional subcommand; it requires `--db`/`--jobs` of its own and neither requires nor accepts the root
  `--job`/`--io`. Root options and the subcommand are not mixed (`args_conflicts_with_subcommands`); mixing
  is exit 10. Root `--help` lists `batch`.

### 2.2 Selector grammar and validation

The selector is the same grammar for the inline value and for each non-comment line of an `@file`:

```text
selector  := "all" | item ("," item)*
item      := N | N "-" N            # 1-based positive decimal integers, 1..=99999
file      := (blank | "#" comment | selector-line)*
```

- **Inline** `--jobs`: trim the whole value; empty is 10; exact `all` (case-sensitive) expands to every job id
  present in the package. Otherwise split on `,`; each item is trimmed, must be non-empty, contains at most one
  `-`, and each endpoint is ASCII digits only with no sign; whitespace around endpoints/dash is allowed
  (` 1 , 3 `, `1 - 3`). Zero, negative, descending (`3-1`), multiple dashes (`1-2-3`), decimals, `+1`, trailing
  or doubled commas, `#` outside a file comment, and `all,2` are 10. `all` requires at least one package job.
- **`@file`**: a value starting with `@` and at least one more byte names a file path (remainder verbatim;
  `@` alone is 10). The path is resolved against the process working directory; there is no recursive `@file`
  expansion, no shell/glob/tilde expansion, and no escape (`@@name` is the file name `@name`). Read at most
  1 MiB (same bound as the .NET response-file limit); accept UTF-8 with optional BOM; LF/CRLF; invalid UTF-8,
  a NUL where a number is expected, a directory, or a read error is 10. Trim each line; skip blank and
  `#`-prefixed lines; parse every other line as a selector (`all` or a comma list). A file with no selected
  item is 10. There is no line-count or token-count option beyond the byte bound; expanded ids are bounded by
  the package and `1..=99999`.
- **Ranges and expansion**: each `A-B` expands inclusive with `A <= B`, both within `1..=99999`; expansion is
  checked before allocating a huge vector (an endpoint above 99,999 is rejected first). A selected id must be
  a job id actually present in the package (gaps in a partial package are unknown ids, not "1..max"); `all`
  uses `Package::job_ids()`. Any id outside `1..=99999`, any unknown id, or a package with no jobs is 10.
- **Order and duplicates**: selected ids are sorted ascending, deduplicated, and overlapping/adjacent ranges are
  merged (the .NET build `JobSelection` normalization: `5,2,2` → `2,5`, `1-2,3-4` → `1-4`). Scheduling order is
  always ascending job id regardless of selector order or file line order; each id is scheduled once, so a
  batch cannot schedule the same job twice into one shard.
- **Error order**: parse CLI → reject `--seed`/extension requests and invalid `--parallel` → parse selector
  syntax/file (10) → open package for `job_ids()` (11/16) → validate selected ids against the package (10) →
  create/check `--io-root` (16) → run. No shard directory or job file exists before the last step succeeds.
- **Traversal and path safety**: selected ids are numeric; the shard name and prefix come only from the ADR 0019
  formula in `shard.rs`; batch adds no job-supplied file name. The `@file` path is read-only input. The
  `--io-root` is an explicit output root like the 19A `--io-root`; the shard subdirectory is always
  `<root>/<range_name>` and files are always `<p>-...`, so no selected id can escape the root.
- **Shard layout used by batch**: for each job id `j` and package maximum `M`,
  `bucket = j / 1000`, `start = bucket * 1000`, `end = start + 999`,
  `width = max(4, decimal_digits(M))`, `shard_name = <start>-<end>` zero-padded to `width`, and
  `p = j` zero-padded to `width`. Thus job 999 writes `<io-root>/0000-0999/0999-*`, jobs 1000 and 1001 write
  `<io-root>/1000-1999/1000-*` and `.../1001-*`, sparse job 1500 writes `<io-root>/1000-1999/1500-*`, and a
  package with maximum 10,000 widens every name to five digits (`00000-00999/00999-*`,
  `01000-01999/01000-*`). There is no per-job directory; only the buckets containing scheduled jobs are created.
  Batch calls the same `shard::range_name`/`shard::job_prefix` functions as 19A and never reimplements the
  bucket formula.

### 2.3 Seeds and reproducibility

- Each job's effective seed is its package-provided seed loaded by the child through
  `Package::load_job_with_seed(job_id, None)`. The .NET package writer already derives a distinct per-job seed
  from the project master seed and indices; the solver does not re-derive it. Batch therefore runs independent
  seeds with no additional derivation, and each job's `solver.json.seedHash` and `.mcs` metadata record its own
  effective seed hash.
- `--seed` is **rejected in batch** with exit 10 before any shard is created. Applying one override to every
  job would collapse independence, and re-deriving per-job seeds from a master is forbidden by the RNG contract
  (`mocassin-rng` never re-derives silently and the package stores derived seeds, not the master). Debugging
  one job with `--seed` remains `mocassin-sim --job <id> --seed ...`. HPC wrappers never pass `--seed`.
- Running the same batch twice with the same package and no state produces the same per-job counters,
  trackers, histograms, and seed hashes as running the equivalent single jobs; batch introduces no shared RNG
  or mutable scientific state. Wall time and timestamps differ, as in 19A.

## 3. Worker model and isolation

### 3.1 Child processes, not worker threads

The supervisor runs each selected job as a separate `mocassin-sim` child process (`std::env::current_exe()`),
one process per job, with a bounded number of children in flight. This is the resolved worker model.

- **Architecture fit.** `architecture.md` §5.1 defines a simulation as a separate `mocassin-sim` process for
  isolation, simple cancellation, clean memory reclamation, and HPC scheduling; `Package` is explicitly not
  `Sync` (SQLite connection and `RefCell` model cache). A process per job matches the single-job path and the
  HPC wrappers' one-job-per-task model.
- **No duplicated run implementation.** Children execute the exact 19A `execute` path: package/job load,
  `SimulationContext`, `KmcEngine`, `FileStateSink`/`FileStateSource`, statistics, `solver.json`, and exit
  codes. Batch does not fork the physics or logging setup, and a single-job invocation and `batch --jobs <id>`
  produce the same prefixed files and `solver.json` values for the same job.
- **Isolation and containment.** Each job has its own `SimulationContext`, RNG, statistics collector, state
  sink, `tracing` subscriber/global, signal guard, and process memory. A caught panic exits that child with 13
  (main `catch_unwind`); a hard crash or signal death is contained to that child and normalized to 13 by the
  supervisor. There is no shared mutable solver state in the supervisor beyond the scheduler/reporter and child
  registry.
- **Logging and signals.** In-process worker threads would share one global `tracing` subscriber and one
  `ctrlc` handler and would require thread-local routing and a fork of the 19A signal/logging path; child
  processes keep the 19A behavior and separation intact.
- **Cost.** Process startup is paid per job; for long Monte Carlo runs it is small, and the bounded pool
  limits memory. For many tiny jobs `--jobs` plus a higher `--parallel` amortizes it; no thread pool dependency
  is added.

### 3.2 Supervisor loop, cleanup, and isolation rules

1. Validate as in §2.2. Open the package only in the supervisor for `job_ids()`/`package_max_job_id` and drop
   it before launching children; each child opens its own read-only package connection.
2. Resolve `--io-root`, create it if missing, and verify it is a directory. Shard subdirectories are created
   lazily by each child via the existing 19A `create_dir_all`; concurrent creation of the same shard directory
   is safe. Batch creates only shards for buckets containing scheduled jobs, never a per-job directory, and
   never writes a job file itself.
3. Schedule selected job ids in ascending order. Launch a child only while `running < effective_parallel` and
   (under fail-fast) no failure has been observed and no cancellation is requested. Each child command is an
   argv list with no shell:

   ```text
   <current_exe> --db <db> --job <id> --io-root <io_root>
                 --stdout <p>-stdout.log --log-file <p>-stderr.log
                 [--no-state] [--threads <n>] [--jump-log-max-ev <ev>]
                 --log-level <level> --log-format <format> [--no-extensions]
   ```

   `<p>` is the ADR 0019 zero-padded prefix computed with `shard::job_prefix(id, package_max_job_id)`. Passing
   the same job log names as `--stdout`/`--log-file` activates 19A's same-sink deduplication, so each job log is
   written once and the child produces no process-copy statistics/log output on the shared batch streams;
   early `eprintln!`/panic text is the only process stderr output. Child stdin is null, stdout is null, stderr
   is piped and drained by a bounded reader thread (the retained prefix is capped at 64 KiB, the rest is
   drained and discarded so the pipe cannot fill). The supervisor never lets child output interleave on batch
   stdout/stderr.
4. On Unix, each child is placed in its own process group with `CommandExt::process_group(0)`. Terminal
   `SIGINT` (`Ctrl+C`) reaches only the foreground supervisor group, so a child receives exactly one graceful
   signal forwarded by the supervisor and cannot mistake it for a second-signal force exit. Children are
   tracked by PID in a shared registry; the supervisor polls `try_wait` on each running child on a short
   interval (50 ms) while also checking the cancellation/dump flags and the progress timer, reaps every child,
   and joins its stderr reader. On normal completion there are no children left.
5. A supervisor panic unwinds to `main`'s `catch_unwind` (exit 13); a drop guard on the running-child set
   sends SIGKILL on Unix / kills on Windows and reaps best-effort before unwinding, so a supervisor panic does
   not leave live workers.
6. Atomicity and partial files come from 19A: state and `solver.json` are temp+fsync+rename; logs are append
   streams; temporary files are cleaned on normal error paths. Batch never truncates or deletes logs, states,
   or shards. A forced second signal or SIGKILL can leave a hidden temp file, as in 19A; it is never read.
7. Resource use: bounded children and bounded stderr capture; no shared state between jobs. The supervisor
   waits for every launched child before returning (except after a second signal, which force-kills and exits
   15).

### 3.3 Progress

- Human mode writes one line per completed job on stdout as soon as it finishes:
  `job <id> <state> exit=<code> wall=<seconds>s`, where `<state>` is `completed`, `already-completed`,
  `failed`, or `cancelled` (exit 0, 18, other, 15 respectively). It also writes a periodic aggregate line at
  most once per second while jobs are running or pending:
  `progress completed=<finished> total=<total> running=<n> failed=<n>`.
  The final line is `batch finished total=<n> succeeded=<n> alreadyCompleted=<n> cancelled=<n> failed=<n>
  skipped=<n> exitCode=<code> wall=<seconds>s`. No line contains `NaN`/`inf`.
- `--json` uses `sim.finished` for the per-completed-job event and `batch.progress` for the same periodic
  cadence (§4.4); it emits no human lines.
- The periodic cadence is a small reporter state with an injected elapsed-time value so a unit test can assert
  the first/subsequent emission without sleeping; an integration test with a deliberately slow job asserts at
  least one aggregate line/event appears before the end.

## 4. Failure policies, exit codes, and the `--json` contract

### 4.1 Per-job outcome classification

The child process exit code is authoritative for the job outcome. The supervisor reads the job's
`<p>-solver.json` after the child exits (minimal deserialization ignoring unknown fields; no schema change) to
supply `abortReason`, `wallTimeS`, and the error message when present; if it is absent or unreadable, it
synthesizes those for the event. A summary whose `exitCode` disagrees with the process code does not override
the process code.

| Child status | Normalized code | State | Counts as |
| --- | ---: | --- | --- |
| exit 0 | 0 | `completed` | success |
| exit 18 | 18 | `alreadyCompleted` | success (already complete, no work) |
| exit 15 | 15 | `cancelled` | cancelled |
| exit 10, 11, 12, 13, 14, 16, 17 | unchanged | `failed` | failure |
| exit 5 or any non-canonical code, or signal-terminated (`code() == None`) | 13 | `failed` | failure |

A single-job child never emits 5; if one does, or a runtime outside the table (for example an OS signal
death), it is treated as an internal invariant failure 13. Exit 17 is accepted as a failure for forward
compatibility with 19C even though 19C does not execute yet. A panic caught in the child is exit 13 and is
isolated to that job.

### 4.2 Batch exit codes and policies

Preflight errors happen before any job is launched and return the single-job class code: 10 for selector/option
errors and unknown jobs, 11/16 from `PackageError::exit_code()` for package open/schema errors, and 16 for an
unusable/uncreatable `--io-root` or a failure to locate the executable. With `--json`, a recognized command
that fails preflight still writes one `batch.finished` JSON object on stdout and the same line as its only
stderr event (no `batch.started`), with the exit code, zero counts, and `error` (§4.4). Clap parse errors
remain human stderr and exit 10.

After the batch starts, the exit code is resolved in this precedence order:

1. **Cancellation observed** (a first `SIGINT`/`SIGTERM`/`SIGHUP` set the supervisor cancel flag): exit 15,
   even if some job failed earlier or all jobs had already completed before the flag was checked.
2. **`--fail-fast` with a failure**: exit with the code of the first failure observed (a `failed` or
   `cancelled` job whose code is not 0/18). The first failure is recorded when it is observed; stop scheduling,
   wait for already-running jobs to finish normally (do not cancel them), record their outcomes, and keep the
   first failure code. Jobs never launched are counted as `skipped`.
3. **Default `--continue-on-error` with any failure**: exit 5, even when every job failed (the per-job codes
   remain in each `solver.json` and `sim.finished` event). The spec's "exit 5 if any failed" rule is the
   aggregate; partial success names the mixed-success case.
4. **No failure and all selected jobs returned 18**: exit 18 (no work was performed; equivalent to the
   single-job "already completed" signal).
5. **No failure, at least one job returned 0 (including a 0/18 mix)**: exit 0.

Exit 18 is never a failure: it does not trigger fail-fast, does not make a mixed batch exit 5, and is counted in
`alreadyCompleted`. A batch with zero selected jobs cannot reach this logic (selector empty is 10).

### 4.3 Signals

- **Unix first signal.** The supervisor installs a batch-capable signal guard over the existing
  `ctrlc` handling (`termination`: SIGINT/SIGTERM/SIGHUP; Windows Ctrl+C) with the 19A first/second decision
  function. The first signal sets the shared cancel flag. The supervisor stops scheduling, sends **one**
  `SIGTERM` to each running child PID (`libc::kill`), and keeps waiting; each child's 19A guard performs its
  graceful stop (finish the current block, write `<p>-run.mcs`/`<p>-prerun.mcs` unless `--no-state`, flush
  logs, write `solver.json` with exit 15, exit 15). The supervisor records those outcomes, marks unlaunched jobs
  skipped, writes the final summary, and exits 15. A job that had already finished keeps its result.
- **Unix second signal.** The second signal runs the batch force callback, which sends `SIGKILL` to every
  running child PID, then calls `std::process::exit(15)` immediately (no summary guarantee on the way out, as
  in the single-job second signal). Children are in their own process groups, so the terminal `Ctrl+C` did not
  already count as a second signal inside them.
- **Unix `SIGUSR1`.** The existing signal-hook flag is checked by the supervisor loop; when set, the
  supervisor forwards `SIGUSR1` to every running child PID so each job writes its 19A statistics dump, and does
  not stop. It emits no extra batch event beyond the normal progress behavior.
- **Windows.** Ctrl+C is handled on the supervisor thread; children share the console and receive the same
  console event, so the supervisor stops scheduling and waits without sending a second signal. The second
  Ctrl+C exits 15. Windows child kill/process-group behavior is not exercised by the Linux gates and is
  recorded as a risk, as 19A did.

### 4.4 `--json`: JSON Lines events and final summary

`--json` is the batch-level machine surface. It reuses the existing `events-v1` object shape (`schemaVersion:
1`, `event`, camelCase fields, unknown fields ignored) rather than introducing a `batch-v1` report schema. It
adds three additive event names to `formats.events.events` in `contracts/manifest.json` (schemaVersion stays 1)
and documents the optional `state` field on `sim.finished`. The generated `events-v1` schema, the fixture, and
the cross-language fixture tests are updated in the same change.

- **stderr** is JSON Lines only (one JSON object per line, no human text, no child trace copy):
  - `batch.started` — required `total`; optional `parallel` (effective workers), `failFast` (bool). Emitted
    once after preflight, before the first `sim.started`.
  - `sim.started` — existing required `jobId`. Emitted when each child is launched.
  - `sim.finished` — existing required `jobId`, `exitCode`, `abortReason`, `wallTimeS`; optional `state` in
    `completed|alreadyCompleted|cancelled|failed` (matching §4.1). Emitted once per completed job, in
    completion order, including 18 and failures. Skipped jobs emit no `sim.finished`.
  - `batch.progress` — required `completed`, `total`; optional `running`, `failed`, `cancelled`, `etaS`.
    `completed` is the number of finished jobs (any outcome); emitted at most once per second while work is
    active/pending, and not emitted if the batch finishes before the first interval.
  - `batch.finished` — required `exitCode`, `wallTimeS`, `total`, `succeeded`, `alreadyCompleted`,
    `cancelled`, `failed`, `skipped`; optional `error` (string, supervisor/preflight failure only). Emitted
    exactly once as the last event on stderr, including for preflight failures after the command is
    recognized and for cancellation (a preflight failure emits only this one event, with zero counts and
    `error`). `total = succeeded + alreadyCompleted + cancelled + failed + skipped`.
- **stdout** is exactly one JSON object: the same `batch.finished` object on one line, as the CLI's single
  final JSON object (the events-v1 shape avoids a new report schema). Human per-job and aggregate progress
  lines are suppressed. Thus a recognized `batch --json` invocation always writes the final object to stdout
  and the final event to stderr; only clap parse errors, which happen before the command is recognized, emit
  no JSON.
- **stderr is never polluted** by child output: the child's `--stdout`/`--log-file` dedup redirects its
  stream copy to the job files, child stdout is null, and the captured child stderr prefix is used only for
  the human failure diagnostic and `error` extraction, not forwarded in `--json` mode.
- **Errors:** per-job failure details are in `<p>-solver.json` (`error`), `<p>-stderr.log`, and the process
  code; batch adds no new diagnostic code vocabulary and emits no `diagnostic` events in 19B. Preflight
  failures write `batch.finished` with `error` and zero counts on stdout and as the sole stderr event.
- Example sequence:

```json
{"schemaVersion":1,"event":"batch.started","total":2,"parallel":2}
{"schemaVersion":1,"event":"sim.started","jobId":1}
{"schemaVersion":1,"event":"sim.finished","jobId":1,"exitCode":0,"abortReason":"completed","wallTimeS":1.2,"state":"completed"}
{"schemaVersion":1,"event":"batch.progress","completed":1,"total":2,"running":1,"failed":0,"etaS":1.2}
{"schemaVersion":1,"event":"sim.started","jobId":2}
{"schemaVersion":1,"event":"sim.finished","jobId":2,"exitCode":18,"abortReason":"completed","wallTimeS":0.0,"state":"alreadyCompleted"}
{"schemaVersion":1,"event":"batch.finished","exitCode":0,"wallTimeS":2.4,"total":2,"succeeded":1,"alreadyCompleted":1,"cancelled":0,"failed":0,"skipped":0}
```

## 5. HPC wrappers under `tools/hpc/`

All four files are thin, executable, SPDX-marked scripts (`# SPDX-License-Identifier: MIT`; Python
`#!/usr/bin/env python3`, shell `#!/usr/bin/env bash`). `tools/license-headers.json` gains `tools/**/*.sbatch`
and `tools/**/*.pbs` header rules. Python scripts use only the standard library (`argparse`, `os`, `pathlib`,
`shlex`, `sqlite3`, `subprocess`, `sys`). They print shell-safe commands with `shlex.join`/`shlex.quote` and
execute with argv lists and `shell=False`; shell scripts quote every expansion and validate numeric job ids;
no script uses `eval`. None collects results, writes `.msl`/`.msr`, or contains a solver loop. All job output
uses `--io-root` and the 1000-job shard formula; no script creates a per-job directory.

### 5.1 `slurm-submit.py`

```text
slurm-submit.py --db <package.msl> --jobs <selector|@file>
                [--parallel <n>] [--job-list <path>]
                [--account <name>] [--partition <name>]
                [--time <hh:mm:ss>] [--mem <size>]
                [--submit]
```

- Parses `--jobs` with the §2.2 grammar (including `all`, `@file`, dedup/merge) and validates the selected ids
  against `SELECT job_id FROM jobs ORDER BY job_id` on the package opened read-only with `sqlite3`
  (`file:...?mode=ro`, `uri=True`). Only the ids are read; the payload schema is not interpreted. Invalid
  selector/package is a non-zero script usage error (exit 2) with the message on stderr.
- **Contiguous selection** (sorted selected ids form one consecutive range `first..=last`): emits
  `--array=<first>-<last>` (with `%<parallel>` appended when `--parallel` is given) and passes only the package
  path; `slurm-array.sbatch` uses `SLURM_ARRAY_TASK_ID` directly as the job id.
- **Non-contiguous selection**: writes the sorted unique ids one per line (trailing newline, no comments) to
  `--job-list` if given, otherwise to `Path.cwd() / "<package-stem>.jobs.txt"`, emits `--array=0-<N-1>` (with
  `%<parallel>` when given), and passes the package path and the job-list path to the script. The script maps
  `SLURM_ARRAY_TASK_ID` (0-based) to line `task + 1`.
- `--parallel <n>` is the SLURM array concurrency throttle (`%n`, `1..=256`); it is not a `mocassin-sim`
  worker-pool option in an array where each task is one job. `--account`, `--partition`, `--time`, and `--mem`
  become `sbatch --account=...`, `--partition=...`, `--time=...`, `--mem=...` argv entries (non-empty; values
  are passed as single argv tokens and quoted when printed).
- Builds `sbatch` argv as `["sbatch", options..., "--array=...", "<repo>/tools/hpc/slurm-array.sbatch",
  <db>, (<job-list>)]`, resolves the script path from `__file__`, prints `shlex.join(argv)` on stdout, and exits
  0. With `--submit`, runs `subprocess.run(argv, shell=False)` and exits with its return code (the printed
  command is still emitted before submitting). No `--seed` is offered.

### 5.2 `slurm-array.sbatch`

- Submitted as `sbatch --array=<...> [options] tools/hpc/slurm-array.sbatch <package.msl> [<job-list>]`; it
  accepts no extra solver options (unsupported positional arguments are a usage error, exit 2).
- Requires `SLURM_ARRAY_TASK_ID` and `SLURM_SUBMIT_DIR`. With a job list, reads line
  `SLURM_ARRAY_TASK_ID + 1` (0-based array index) with `sed -n "${line}p" -- "$JOB_LIST"`; without a list,
  uses `SLURM_ARRAY_TASK_ID` directly (1-based contiguous array). The resulting id must match
  `^[1-9][0-9]{0,4}$` (1..=99999); an empty/comment/malformed line is an error (exit 2) and launches nothing.
- Uses `MOCASSIN_SIM` if set, otherwise `mocassin-sim` (module-loading comments show `module load mocassin` or
  setting `MOCASSIN_SIM`; the script does not invoke `module`, which may not exist in a non-interactive shell).
  It executes `exec "$MOCASSIN_SIM" --db "$DB" --job "$JOB_ID" --io-root "$SLURM_SUBMIT_DIR"`, preserving the
  solver exit code (including 18). No shard folder is computed by the script; the solver computes
  `<SLURM_SUBMIT_DIR>/<range>/` and `<p>-...` from ADR 0019.

### 5.3 `pbs-array.pbs`

- `#!/usr/bin/env bash` with PBS directives (`#PBS -N mocassin`, `#PBS -j oe`; documented example
  `#PBS -t 0-N` for a list or `#PBS -t 1-N` direct), `cd "$PBS_O_WORKDIR"` when set, and the same argument
  style via environment variables because PBS does not reliably pass script arguments: `MOCASSIN_DB` required,
  `MOCASSIN_JOB_LIST` optional, `MOCASSIN_IO_ROOT` optional (defaults to `PBS_O_WORKDIR`), `MOCASSIN_SIM`
  override (default `mocassin-sim`). `PBS_ARRAYID` is required; with a job list it is 0-based and selects line
  `PBS_ARRAYID + 1`; without a list it is the 1-based job id (use `-t 1-N`). Validates the id with the same
  regex, rejects missing variables/malformed lines with exit 2 before invoking the solver, and executes the
  same `exec ... --io-root "$IO_ROOT"` form. Module loading is documented in comments and the README.

### 5.4 `mpi-run.py`

```text
mpi-run.py --db <package.msl> --jobs <selector|@file>
           [--io-root <dir>] [--ranks <n>] [--launcher mpiexec|srun]
           [--assignment contiguous|round-robin] [--solver <path>] [--run]
           [-- <solver arguments...>]
```

- Defaults: `--io-root .`; `--ranks 1` (`1..=1024`); `--launcher mpiexec`; `--assignment round-robin`;
  `--solver` defaults to `$MOCASSIN_SIM` or `mocassin-sim`. Parses/validates the selector (including `all` and
  `@file`) against the package job ids as in §5.1. `--` remaining arguments are appended verbatim to every
  solver invocation (and rejected if they include `--db`, `--job`, or `--io-root`, which the wrapper owns).
- **Printed/run command**: without `--run`, prints `shlex.join(launcher_argv)` and exits 0. With `--run`, runs
  `subprocess.run(launcher_argv, shell=False)` and exits with its return code. The launcher argv is
  `[<mpiexec|srun>, "-n", <ranks>, <sys.executable>, <abs path to mpi-run.py>, "--worker", "--db", <db>,
  "--jobs", <selector or absolute @file>, "--io-root", <root>, "--ranks", <ranks>, "--solver", <solver>,
  "--", ...]`. It prints the exact command with shell quoting; user values remain single argv entries.
- **Rank worker** (`--worker`, invoked by the launcher): reads its rank from the first present environment
  variable among `OMPI_COMM_WORLD_RANK`, `PMIX_RANK`, `PMI_RANK`, `SLURM_PROCID`, `MV2_COMM_WORLD_RANK`, and
  validates `0 <= rank < ranks`. It partitions the sorted selected ids:
  - `contiguous`: balanced consecutive blocks (base `N // R`, first `N % R` ranks get one extra);
  - `round-robin`: index `i` assigned to rank `i % R`.
  Each rank runs its assigned jobs sequentially, one `mocassin-sim --job` child at a time, so every job is run
  exactly once across ranks. To avoid interleaved human dumps on the shared MPI stdout, the worker passes
  `--stdout <p>-stdout.log` and `--log-file <p>-stderr.log` using the prefix computed from the package's
  largest job id and ADR 0019 width (`max(4, digits(max_job_id))`). It prints one `job <id> <state> exit=<code>`
  line per completed job and exits 0/18 when all assigned outcomes are 0/18 (18 if every assigned job is 18 and
  at least one ran, else 0), or with the first failing job's normalized code. There is no MPI library inside
  the solver; ranks only partition independent solver processes.

### 5.5 Script tests without a scheduler

- `tools/tests/test_hpc_scripts.py` (stdlib `unittest`, discovered by `python3 -m unittest discover -s
  tools/tests -t .`) invokes the scripts as subprocesses with temporary directories, fake `sbatch`/`mpiexec`/
  `srun`/`mocassin-sim` executables on `PATH` or via `MOCASSIN_SIM`, and environment variables simulating
  `SLURM_ARRAY_TASK_ID`, `SLURM_SUBMIT_DIR`, `PBS_ARRAYID`, `PBS_O_WORKDIR`, and MPI rank variables. It
  asserts exact argv parsing via `shlex.split`, generated job-list contents, quoting of spaces/metacharacters,
  no shell evaluation, disjoint rank assignment, and the shard-prefixed redirect names for four- and
  five-digit package widths.
- `src/rust/crates/mocassin-cli/tests/hpc_scripts.rs` runs `bash tools/hpc/slurm-array.sbatch` with
  `MOCASSIN_SIM` set to the real built `mocassin-sim` and `SLURM_SUBMIT_DIR` to a temporary jobs root against
  the checked-in ceria fixture (`tests/contracts/packages/msl-v1/ceria-temperature-sweep.msl`, job 1), and
  asserts the shard files (`0000-0999/0001-run.mcs`, logs, `solver.json`) exist and the exit code is 0. It
  also runs `pbs-array.pbs` with a fake solver and asserts argv/id mapping and error exits. This satisfies the
  "SLURM array script runs the ceria sample on a scheduler test harness" acceptance without a scheduler.

## 6. Logging and streams

- **Per-job files** are exactly the 19A contract in the job's computed shard: `<p>-stdout.log` (human statistics
  dump, append), `<p>-stderr.log` (structured/human tracing records and, under `--log-format json`, the
  existing `sim.started`/`sim.progress`/`sim.finished` JSON Lines), `<p>-solver.json` (atomic machine summary),
  `<p>-run.mcs`/`<p>-prerun.mcs` (atomic state; absent under `--no-state`), and optional `<p>-mmcfe.db` (19D).
  The per-job structured records keep the 19A fields: `job_id`, `model_signature`, `kind`, `stage`, and
  `cycle`/`mcs` where relevant. The supervisor does not decode job payloads, so batch-level events/lines carry
  `jobId`/state and the job logs remain the home of `model_signature`/`kind`.
- **Batch human stdout** carries only the supervisor's per-job completion lines, periodic aggregate lines, and
  final summary line (§3.3). **Batch human stderr** carries supervisor/preflight errors and one human failure
  diagnostic per failed job (first line of the captured child stderr or `solver.json.error`); it never carries
  per-job tracing copies. Per-job stdout/stderr separation from 19A is therefore preserved inside the shard
  logs, while the batch streams are aggregate-only and never interleave.
- **Batch `--json`** is described in §4.4: stderr JSONL events only, stdout one final `batch.finished` JSON
  object, child process output suppressed, job logs unchanged. `sim.finished` in the job's own
  `<p>-stderr.log` (when `--log-format json`) remains the 19A per-job stream; adding optional `state` is
  additive and consumers select by `schemaVersion`/`event`.
- **Signals and flushing:** the supervisor flushes stdout/stderr after each line; children flush their job logs
  and write `solver.json` before exit; SIGINT/SIGTERM stop both layers gracefully; SIGUSR1 is forwarded to
  running jobs and does not change the batch stream contract. No credential or raw seed is logged; only seed
  hashes appear in `solver.json`/logs, as in 19A.

## 7. Tests and focused verification

### 7.1 Rust unit tests (`src/rust/crates/mocassin-cli/src/...`)

`selector.rs`:

- `selector_accepts_ranges_lists_and_mixed_forms_and_sorts_unique`
- `selector_all_expands_to_every_package_job`
- `selector_normalizes_duplicates_overlaps_and_adjacent_ranges` (`5,2,2` → `2,5`; `1-2,3-4` → `1-4`)
- `selector_accepts_whitespace_around_items_and_dashes`
- `selector_rejects_empty_zero_negative_descending_multi_dash_trailing_comma_and_non_numeric`
- `selector_rejects_endpoints_above_99999_before_expansion`
- `selector_rejects_unknown_job_ids_and_empty_packages`
- `selector_file_ignores_blank_and_comment_lines_and_merges_lines`
- `selector_file_rejects_missing_unreadable_non_utf8_oversized_and_nested_at`
- `selector_file_with_only_comments_is_empty`

`batch.rs` (pure helpers):

- `effective_parallel_is_min_of_cpu_and_selected_jobs_and_one_at_least`
- `scheduler_never_exceeds_the_parallel_bound_and_stops_on_fail_fast_or_cancel`
- `job_state_maps_zero_eighteen_fifteen_and_failures`
- `child_exit_normalizes_unknown_five_and_signaled_to_thirteen`
- `continue_on_error_exit_is_five_on_any_failure_zero_on_zero_or_mixed_eighteen_and_eighteen_when_all_eighteen`
- `fail_fast_exit_is_the_first_failure_code_not_the_latest`
- `cancellation_exit_fifteen_overrides_partial_and_first_failure_codes`
- `progress_reporter_emits_at_most_once_per_interval_and_not_on_zero_jobs`
- `summary_counts_satisfy_the_total_identity`

`events.rs`/`signal.rs`:

- `batch_events_serialize_the_documented_fields_and_order`
- `sim_finished_optional_state_matches_exit_code`
- `batch_first_signal_sets_cancel_and_second_calls_force_then_exits` (decision helper)

### 7.2 Rust process tests

`src/rust/crates/mocassin-cli/tests/cli.rs` (extend):

- `batch_help_exits_zero_and_root_help_lists_batch`
- `batch_requires_db_and_jobs_and_rejects_bad_parallel_and_selector`
- `batch_fail_fast_and_continue_on_error_conflict`
- `batch_rejects_seed_extension_extension_config_io_stdout_log_file_dry_run_and_validate_only_with_ten`
- `batch_rejects_malformed_selector_file_and_unknown_jobs_before_creating_io_root`
- `batch_supports_selector_lists_ranges_whitespace_and_at_file`
- `exit_17_is_not_emitted_and_05_is_batch_partial_success` (updates the 19A
  `exit_17_and_05_are_not_emitted` assertion; single-job still never emits 5)

`src/rust/crates/mocassin-cli/tests/shard.rs` (extend):

- `batch_spans_two_buckets_and_creates_only_used_shards` (select jobs 999 and 1000; assert
  `0000-0999/0999-*`, `1000-1999/1000-*`, and no unused bucket)
- `batch_five_digit_packages_use_five_digit_prefixes_for_files_and_redirects`

`src/rust/crates/mocassin-cli/tests/batch.rs` (new):

- `batch_continue_on_error_runs_all_selected_jobs_and_exits_zero` (includes `--jobs 1-... --parallel 4`)
- `batch_parallel_runs_each_job_once_and_deduplicates_the_selector` (scheduler bound covered by the unit test;
  process test asserts one solver outcome/file set per selected id and no duplicate `sim.started`)
- `batch_continue_on_error_records_a_failing_job_and_exits_five`
- `batch_all_failed_continue_on_error_still_exits_five`
- `batch_fail_fast_stops_scheduling_and_exits_the_first_failure_code` (job 1 corrupt payload → 11; job 2 not
  started, no files/event)
- `batch_fail_fast_waits_for_a_running_job_before_exiting` (job 2 starts with parallel 2 and finishes)
- `batch_already_completed_rerun_exits_eighteen_and_preserves_state`
- `batch_mixed_new_and_already_completed_jobs_exits_zero_with_both_counts`
- `batch_already_completed_does_not_trigger_fail_fast`
- `batch_independent_job_seeds_match_package_seeds_and_differ` (all selected jobs' `seedHash`)
- `batch_job_result_matches_the_single_job_result_for_the_same_seed` (counters/state/histograms aside from
  wall time/timestamp)
- `batch_no_state_applies_to_every_job_and_ignores_completed_state`
- `batch_panic_in_one_child_is_contained_and_other_jobs_run` (debug-only
  `MOCASSIN_SIM_TEST_PANIC_JOB=2`; exit 5, job 1 completes, job 2 normalized 13)
- `batch_fail_fast_stops_after_a_panicking_job_with_thirteen` (job 1 panic hook; job 2 skipped; exit 13)
- `batch_io_root_defaults_to_the_current_directory` and `batch_unusable_io_root_is_sixteen_before_scheduling`
- `batch_run_does_not_modify_the_package_or_create_an_msr`
- `batch_mmc_job_fails_ten_and_is_recorded_as_a_failed_job`

`src/rust/crates/mocassin-cli/tests/batch_json.rs` (new):

- `batch_json_stderr_is_json_lines_only_and_stdout_is_one_final_object`
- `batch_json_emits_started_started_finished_progress_and_finished_events_with_schema_version_one`
- `batch_json_finished_counts_and_exit_code_match_the_human_summary`
- `batch_json_completed_and_mixed_results_report_completed_and_already_completed_states` (exit 0/18/5 cases;
  `state` on `sim.finished`)
- `batch_json_preflight_error_writes_one_stdout_summary_with_error_and_exit_code`
- `batch_json_periodic_progress_has_completed_total_running_failed_fields` (uses a slow job and the 1 s
  cadence; unit cadence test covers the boundary)

`src/rust/crates/mocassin-cli/tests/batch_signals.rs` (new, `#[cfg(unix)]`):

- `batch_sigint_and_sigterm_stop_running_children_gracefully_and_exit_fifteen` (both signals via a shared
  helper; assert each child's solver.json exit 15/abortReason cancelled, resumable state, batch exit 15)
- `batch_sigint_does_not_double_deliver_a_second_signal_to_children` (children in own process groups; state
  saved)
- `batch_second_signal_exits_fifteen_immediately` (no hang; children killed)
- `batch_sigusr1_forwards_a_dump_to_running_jobs_without_stopping`
- `batch_fail_fast_does_not_cancel_running_jobs_on_signal_but_reports_fifteen` (signal precedence)

`src/rust/crates/mocassin-cli/tests/hpc_scripts.rs` (new):

- `slurm_array_runs_the_ceria_sample_into_the_computed_shard`
- `slurm_array_list_mode_maps_zero_based_task_id_and_direct_mode_uses_job_id`
- `slurm_array_rejects_bad_task_ids_and_paths_without_calling_the_solver`
- `pbs_array_maps_pbs_arrayid_and_job_list_without_a_scheduler`

### 7.3 Python tests (`tools/tests/test_hpc_scripts.py`, new)

- `test_selector_vectors_match_the_rust_grammar` (valid/invalid/normalization/`@file` cases)
- `test_slurm_submit_contiguous_prints_sbatch_command_and_array_range`
- `test_slurm_submit_non_contiguous_writes_sorted_unique_job_list_and_zero_based_array`
- `test_slurm_submit_parallel_is_an_array_throttle_and_account_partition_time_mem_map_to_flags`
- `test_slurm_submit_quoting_and_no_shell_evaluation_with_spaces_and_metacharacters`
- `test_slurm_submit_submit_flag_uses_argv_with_a_fake_sbatch`
- `test_slurm_submit_rejects_bad_selector_unknown_jobs_empty_file_and_bad_parallel`
- `test_slurm_array_sbatch_direct_and_list_modes_with_a_fake_solver`
- `test_slurm_array_sbatch_rejects_missing_env_bad_job_id_and_bad_line`
- `test_pbs_array_maps_pbs_arrayid_and_pbs_o_workdir_with_a_fake_solver`
- `test_mpi_run_prints_quoted_mpiexec_and_srun_commands`
- `test_mpi_run_contiguous_and_round_robin_partitions_are_disjoint_and_complete`
- `test_mpi_run_worker_uses_rank_env_and_shard_prefixed_redirects_for_four_and_five_digit_widths`
- `test_mpi_run_run_uses_argv_with_a_fake_launcher`
- `test_hpc_scripts_have_spdx_headers_shebang_executable_bits_and_stdlib_only_imports`
- `test_tools_contracts_manifest_registers_additive_batch_events_without_bumping_schema_version` (extend
  `tools/tests/test_contracts_generate.py`)

### 7.4 Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --bins selector
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --bins batch
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test cli
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test shard
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test batch
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test batch_json
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test batch_signals
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test exit_codes
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test hpc_scripts
cargo fmt --manifest-path src/rust/Cargo.toml -p mocassin-cli -- --check
cargo clippy --manifest-path src/rust/Cargo.toml -p mocassin-cli --all-targets -- -D warnings
python3 tools/contracts/generate.py --check
python3 -m unittest tools.tests.test_hpc_scripts tools.tests.test_contracts_generate -v
bash -n tools/hpc/slurm-array.sbatch tools/hpc/pbs-array.pbs
python3 -m compileall -q tools
python3 tools/check_license_headers.py
./tools/verify.sh docs --require
```

The implementation freeze runs `./tools/verify.sh all --require` exactly once after merging current `main`.
Formats: `python3 tools/contracts/generate.py` regenerates `contracts/generated/` when the manifest changes.

### 7.5 Guard-removal evidence

- Removing selector dedup/normalization makes `selector_normalizes_duplicates...` and
  `batch_parallel_runs_each_job_once_and_deduplicates_the_selector` fail (duplicate spawn or out-of-order id).
- Removing the unknown-job preflight makes `batch_rejects_malformed_selector_file_and_unknown_jobs_before_creating_io_root`
  fail with created shards/partial work.
- Removing the 18-as-success rule makes `batch_already_completed_rerun_exits_eighteen...` return 5 or make
  `batch_mixed_new_and_already_completed_jobs_exits_zero...` return 5/18 incorrectly.
- Removing fail-fast scheduling gating makes `batch_fail_fast_stops_scheduling...` launch job 2 and fail.
- Removing child process-group isolation or signal forwarding makes the `batch_signals` graceful-stop tests
  hang or lose resumable state/double-deliver SIGINT.
- Removing the child `--stdout`/`--log-file` dedup forwarding makes `batch_json_stderr_is_json_lines_only...`
  fail because child log/dump text reaches the shared streams.
- Removing the child reader thread/cap or the drop guard makes the panic/cleanup test leak or hang.
- Removing the shard formula reuse makes `batch_spans_two_buckets...` and the five-digit redirect test fail.
- Removing Python argv lists/`shlex.join` or shell `"$var"` quoting makes the metacharacter/space tests fail;
  removing the job-id regex makes the fake solver record an injected/empty id.
- Removing the additive manifest/schema/fixture updates makes `tools/contracts/generate.py --check` and
  `EventsFixtureTests` fail.

## 8. Non-goals, risks, and owners

### Non-goals

No 19C extension execution or exit 17, no 19D MMC CLI run/resume/MMCFE/`mmcfe.db`, no .NET collection,
evaluation, GUI, or packaging, no MPI library inside the solver, no change to the package/`.mcs`/`solver.json`
schema or shard formula, no new Rust dependency crate or version, no third-party Python dependency, no
scheduler implementation, no retry/locking/work-stealing, and no collection script.

### Risks and mitigations

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Child or supervisor panic/crash, or orphaned workers on unwind | Builder / reviewer | Child process isolation; main `catch_unwind` in each child (13); supervisor drop guard kills/reaps on unwind; debug-only panic hook test; supervisor panic exits 13. |
| Signal race, double-delivery, or orphaned children | Builder / reviewer | Unix children in own process groups; first signal forwards one SIGTERM and waits; second SIGKILL+exit 15; 50 ms supervisor poll; tests for SIGINT/SIGTERM/SIGUSR1/second signal. Windows console behavior recorded as risk, not claimed tested on Linux. |
| Oversubscription on a workstation or node | Builder / reviewer | Default effective workers `min(CPU count, jobs)`; explicit `--parallel` capped at 256; solver trajectory stays single-threaded; HPC array task throttle and one process per task. |
| Shard naming or prefix drift between CLI, batch, and scripts | Builder / reviewer | Single `shard.rs` formula reused by supervisor for redirect names; scripts never invent folder names and only `mpi-run.py` computes the prefix for redirects from the same width formula; 999/1000/1001, sparse, and five-digit tests; ADR 0019 unchanged. |
| Duplicate job scheduling within one batch or across invocations | Builder / reviewer | Selector normalizes/dedupes sorted once; each job spawned once; ADR 0019 says cross-invocation duplicate prevention belongs to the user/scheduler (no lock file added). |
| Huge/malicious selector or `@file` | Builder / reviewer | 1 MiB file bound, UTF-8 validation, id range 1..=99999 checked before expansion, package membership preflight, empty/unknown rejection before any shard; no recursion or shell expansion. |
| Shell/Python quoting or injection in HPC wrappers | Builder / reviewer | Argv lists + `shell=False`; `shlex.join` for printed commands; quoted bash expansions; numeric id regex; no `eval`; metacharacter/space tests with fake executables. |
| Exit-code ambiguity (5 vs first code, 18, cancelled) | Builder / reviewer | Explicit precedence in §4.2 and per-job table §4.1; unit tests for each aggregation rule and process tests for 5/18/15/fail-fast; per-job `solver.json` remains authoritative detail. |
| Additive event contract breaks strict consumers | Builder / reviewer | Additive names only within `events-v1` schemaVersion 1; existing consumers ignore unknown events/fields; schema regenerated, fixture extended, cross-language fixture tests; no new report schema and no `solver.json` change. |
| `libc` production edge on Unix (dependency policy) | Builder / reviewer | Already workspace-pinned MIT/Apache-2.0 and transitive; only Unix signal forwarding; dependency gate `cargo deny`; no new crate/version. |
| Child stderr capture unbounded or pipe deadlock | Builder / reviewer | Dedicated reader thread drains to EOF, retains only a 64 KiB prefix, discards the rest; tracing is redirected to job files; child stdout null. |
| Windows batch Ctrl+C/process-group behavior untested on Linux | Lead / owner | Shared console event assumed; first signal stops scheduling/waits, second exits 15; recorded residual risk and deferred to `platform-ci` if declared later. |
| Script drift from CLI grammar/shard rules | Builder / reviewer | Thin wrappers; duplicate-selector vectors tested in Rust and Python; scripts call the CLI rather than reimplementing run/shard logic; docs and tests pin argv. |

### Resolved decisions (for the design reviewer's scrutiny)

1. **Processes, not threads.** One `mocassin-sim` child per job matches the architecture process model, reuses
   the 19A path unchanged, and avoids global subscriber/signal conflicts; `libc` on Unix is the only added
   normal dependency edge for signal forwarding.
2. **Batch uses package seeds; `--seed` is rejected.** Independence and the "never re-derive silently" RNG rule
   win over a batch-wide debug override.
3. **Additive `batch.*` events in `events-v1` schemaVersion 1**, with `batch.finished` on both stderr (final
   event) and stdout (single final JSON object), instead of a new `batch-v1` report schema. This is the one
   contract manifest change; no package/state/`solver.json` schema changes.
4. **Exit precedence:** cancellation 15 → fail-fast first failure code → continue-on-error 5 on any failure →
   all-18 18 → otherwise 0. All-failed under continue-on-error is 5; per-job codes remain in the files/events.
5. **`--io-root` defaults to the current directory; batch has no `--io`.** `--seed`, extension requests,
   `--stdout`, `--log-file`, `--dry-run`, and `--validate-only` are rejected in batch with 10.
6. **`slurm-submit.py --parallel` is the SLURM array throttle `%n`, not a solver pool option.** Contiguous ids
   use a direct `--array=first-last`; non-contiguous ids write a canonical job list and use `--array=0-(N-1)`.
7. **`mpi-run.py` partitions with a rank-worker mode and passes shard-prefixed redirects** to keep MPI stdout
   clean; no MPI library is used.

## 9. Normative and published pages this change updates

- `dev/docs/specifications/spec-19-solver-cli-hpc-and-extensions.md` §1 (batch usage, selector, shared
  options, `--seed` rejection, `--io-root` default, implementation status), §3 (batch exit precedence, 5
  activation, 18 handling, signal forwarding), §4 (resolved batch execution), §5 (exact HPC wrapper
  interfaces/job lists/module loading), §7 (`--json` batch events, optional `state`, stream separation), §8
  (batch seeds; no `--seed` in HPC), interfaces, acceptance, test strategy, dependencies, and risks.
- `dev/docs/specifications/data-contracts.md` §5.2 (batch usage/options/defaults/conflicts and implementation
  status), §5.3 (batch dedup/one-writer note only; layout unchanged), §5.5 (additive `batch.*` events, optional
  `state` on `sim.finished`, stderr/stdout `--json` rule, fixture sentence), and the event notes.
- `dev/docs/specifications/architecture.md` §5.1 (batch is one solver process per job with a bounded pool) and
  §7.3/§7.4 (5 activated; batch logging/events).
- `dev/docs/specifications/quality-strategy.md` batch and HPC-script test-strategy rows.
- `contracts/manifest.json` (additive `batch.started`/`batch.progress`/`batch.finished` events and the notes
  line), regenerated `contracts/generated/schema/events-v1.schema.json`, and `tests/contracts/events-v1.jsonl`.
- `AGENTS.md` and `README.md` current-state paragraphs; `docs/reference/cli.md` (batch reference, exit table
  lifting "reserved for 19B", JSON events); `dev/docs/development/solver-architecture.md` (CLI/batch and
  process model); `docs/performance/index.md` HPC section; `tools/hpc/README.md` and
  `tools/license-headers.json` (new script suffixes); `tests/contracts/README.md` if the fixture description
  needs the batch sequence.

No change to `dev/docs/process/**`, `dev/docs/adr/**` (ADR 0019 already fixes the shard contract), the solver
engine, `.mcs`, `solver.json`, or the package format.
