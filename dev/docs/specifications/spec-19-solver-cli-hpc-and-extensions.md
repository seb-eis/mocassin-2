# Spec 19 — Solver CLI, HPC Workflows, and Extensions

## Purpose

Make the solver usable on a laptop and on HPC systems with predictable exit codes, logs, job folders, and optional
custom routines. The default path is safe; extensions are explicit, versioned, and isolated.

## Scope

In scope: the production `mocassin-sim` CLI, single-job and batch execution, job-folder I/O, graceful signals,
exit codes, SLURM/PBS helpers, the extension ABI, MMCFE parity, structured logging, and reproducibility controls.
Out of scope: the .NET `mocassin` model-building CLI, package construction, result collection, and GUI run
monitoring (spec-28).

### Original reference

- `Mocassin.Simulator -dbPath <msl> -jobId <id> -ioPath <dir> [-stdout <name>] [-extDir <dir>]`.
- Outputs `run.mcs` and `prerun.mcs`, with optional stdout/stderr logs in the I/O directory.
- Extensions are shared libraries scanned in `-extDir`, matched by a 16-byte UUID from the job's `RoutineData`;
  the entry function receives the full C context with no versioning and no sandbox.
- MMCFE is a simulated-annealing MMC extension that logs to `mmcfelog.db` and resumes from the last entry.
- HPC tooling is Python `mocassin_mt.py` with sequential/shared/MPI/hybrid modes, SLURM submission, and a
  collector.
- Job folders are `Job00001`, `Job00002`, … with `run.mcs`, `prerun.mcs`, `stdout.log`, and `stderr.log`.
- The exit code equals the internal error code; an already-completed job exits 0.

## Design

### 1. `mocassin-sim` CLI

```text
mocassin-sim --db <project.msl> --job <id>
             (--io <shard-dir> | --io-root <jobs-root>)
             [--stdout <file>] [--seed <hex32>]
             [--threads <n>] [--jump-log-max-ev <f64>]
             [--extension <path>] [--extension-config <json>] [--no-extensions]
             [--log-level <error|warn|info|debug|trace>]
             [--log-format human|json] [--log-file <file>]
             [--dry-run | --validate-only] [--no-state]
             [--version]

mocassin-sim batch --db <project.msl> --jobs <range|file>
                   [--io-root <dir>] [--parallel <n>] [--fail-fast]
                   [--continue-on-error] [--json]
```

- `--job` runs exactly one job and is the HPC-friendly form. A run needs exactly one of `--io` (the exact
  shard folder) or `--io-root` (the jobs root); they conflict.
- **Implementation status — 19A/18C.** The single-job KMC run path is implemented: the option surface, sharded
  1000-job job output, prefixed state sink/source, KMC engine wiring, `--no-state`, `--seed`, `--validate-only`,
  `--dry-run`, signals, logs, `solver.json`, and exit codes 0/10/11/12/13/14/15/16/18. Spec 18C adds the derived
  transport statistics and shared stats dump to this path: the per-phase ~1 % progress cadence (reset at
  Prerun↔Main), per-particle blocks, the final summary line, error/already-completed dump rules, and existing
  `events-v1` `sim.started`/`sim.progress`/`sim.finished` JSON Lines on stderr when `--log-format json` is
  active. The 17C MMC resume library is implemented in `mocassin-solver`; the CLI MMC run/resume wiring remains
  19D. Batch/HPC (19B), extension execution (19C), and MMCFE/MMC CLI run and resume (19D) remain unimplemented.
- **Step 16 boundary.** The KMC engine is a library in `mocassin-solver`; 19A owns the production `mocassin-sim`
  run path, the shard mapping, and the wiring of the engine's `StateSink`, `StateSource`, `ProgressSink`, `Clock`,
  and `--jump-log-max-ev`.
- `--jobs` accepts `1-100`, `1,3,5`, `1-10,15,20-30`, or `@jobs.txt`.
- `batch` is a solver-only workstation convenience. It runs jobs in worker threads or processes, each with its
  own context and job-prefixed files in a shared 1000-job shard. Default `parallel = min(CPU count, jobs)`. The
  .NET `mocassin simulate` command is the higher-level orchestrator that adds package, status, and UI
  integration.
- `--threads` controls initialization/analysis parallelism inside one job. The Monte Carlo trajectory is
  single-threaded and deterministic. In 19A there is no parallel initializer, so `1..=256` is validated but only
  `1` is effective; a value above 1 is logged as a no-op rather than rejected.
- `--seed` overrides the package seed for debugging and is recorded in state metadata, `solver.json`, and logs.
- `--dry-run` loads and validates the package/job, prints the frozen summary, writes nothing, and exits.
- `--validate-only` validates the package/job and the phase-0/phase-1 context input/resume binding without
  initializing a full context or writing anything. It does not run engine-only resume checks or later context
  phases; a valid result is not a full pre-flight. MMC validation is without an MMC resume state until 19D wires
  the 17C library resume.
- `--no-state` disables `.mcs` reads and writes for benchmarks: it starts fresh and forces `NoSaving`, so a
  previous completed state is not silently resumed.
- `--version` prints semver, git SHA, supported package-format range, and build profile.

### 2. Sharded job folders and I/O

Job output is sharded. There is **no per-job directory**. A shard is a contiguous, non-overlapping, inclusive
1000-job-id bucket directly under `<jobs-root>/`:

```text
bucket     = job_id / 1000                 # integer division; job ids are 1-based
start      = bucket * 1000
end        = start + 999                   # nominal full range, even for a partially populated last bucket
width      = max(4, decimal_digits(package_max_job_id))
shard_name = format!("{start:0width$}-{end:0width$}")
job_prefix = format!("{job_id:0width$}")
```

- `package_max_job_id` is the largest job id present in the package, not the selected job and not the job count.
  The width is therefore stable for every run against the same immutable package; a package whose largest id is
  999 uses four digits, and a package whose largest id is 10,000 or 99,999 uses five. Every shard name in one
  package uses the same width, so lexicographic order matches numeric order.
- The bucket depends only on the job id. A sparse job 1500 is in `1000-1999` even when it is the only job there.
  The last bucket keeps its nominal full range: a 1500-max package with job 1500 uses `1000-1999`, never
  `1000-1500` or `1500-2499`.
- Examples: 999 → `0000-0999`; 1000 and 1001 → `1000-1999`; 1500 (sparse) → `1000-1999`; in a 10,000-max
  package, 999 → `00000-00999` and 1000 → `01000-01999`; 99,999 → `99000-99999`.
- The 1000-job bucket is fixed. There is no `--shard-size`/`--jobs-per-folder` option; folder names must not
  depend on invocation flags. `--io` may name an explicit shard folder, but that is a location choice, not a
  different bucket size.
- `--io <shard-dir>` is the exact shard folder, used verbatim. `--io-root <jobs-root>` computes
  `<jobs-root>/<shard_name>/`. Exactly one is required for a run; both conflict. `--dry-run` and
  `--validate-only` need neither and never create either.
- A shard (the explicit `--io` directory or the computed `<jobs-root>/<shard_name>`) contains the files of many
  jobs. Each job's files are distinguished by a job-id prefix `p` (the job id zero-padded to the same width as
  the shard name):

```text
<shard-dir>/
├── <p>-run.mcs            # final/main MessagePack state; required on success
├── <p>-prerun.mcs         # KMC pre-run state; optional
├── <p>-stdout.log         # human-readable statistics dump; append-only
├── <p>-stderr.log         # structured logs and errors; append-only
├── <p>-solver.json        # machine-readable summary; required once the shard exists
└── <p>-mmcfe.db           # optional MMCFE log database (19D)
```

- The `.mcs` writer's previous-target `.bak` sidecars (`<p>-run.mcs.bak`, `<p>-prerun.mcs.bak`) are
  writer-managed per spec 18 §6; they are never resume candidates.
- Two processes must not run the same job id in the same shard. 19A writes no lock file; batch/HPC scheduling
  owns duplicate prevention. Atomic writes prevent a partial `.mcs`, but the last writer wins.
- Writes are atomic (temp plus rename) and never leave a partially written `.mcs` or `solver.json`. Logs are
  append streams, are flushed, and are never truncated or removed by the solver.
- On resume, `<p>-run.mcs` is preferred over `<p>-prerun.mcs` in the same shard. A corrupt or mismatched
  `<p>-run.mcs` fails; it never falls back to `<p>-prerun.mcs` or to another shard. A completed `<p>-run.mcs`
  exits 18 and performs no state write. The solver-side state sink/source are constructed with the `<p>` prefix; the
  unprefixed `run.mcs`/`prerun.mcs` constructors are library compatibility paths and are not used by the 19A run.
- `--stdout <file>` and `--log-file <file>` are one bare job-prefixed file name in the shard; they redirect the
  process statistics/structured stream. The job-folder `<p>-stdout.log`/`<p>-stderr.log` are always written.
  Absolute paths, parent components, separators, reserved state/summary names, the other stream's log, and a
  shared name for both options are rejected with exit 10 before the shard is opened. Both options reject
  `<p>-run.mcs`, `<p>-prerun.mcs`, `<p>-solver.json`, `<p>-mmcfe.db`, and the `.mcs` `.bak` sidecars;
  `--stdout` additionally rejects `<p>-stderr.log`, and `--log-file` additionally rejects `<p>-stdout.log`.
  Same-stream names (`--stdout <p>-stdout.log`, `--log-file <p>-stderr.log`) deduplicate to one sink.
- The solver never writes to `.msl` or `.msr`.
- The solver never deletes shards, job files, logs, or state files. `mocassin clean` is the explicit removal
  path; it requires a selection, prints a dry run by default, and confirms before deleting shards or `.msr` rows.
- Before a long run the CLI checks free space in the shard and warns at 90 % usage; it never deletes anything
  automatically. Temporary files are cleaned on failure.

### 3. Exit codes and signals

| Exit | Meaning |
| ---: | --- |
| 0 | Completed |
| 5 | Partial success (batch: at least one job failed, others completed) |
| 10 | Invalid arguments |
| 11 | Package/schema error |
| 12 | Model/data inconsistency |
| 13 | Numerical failure or internal invariant violation |
| 14 | Aborted by limit (time, rate, equilibrium) |
| 15 | Cancelled |
| 16 | I/O error |
| 17 | Extension error |
| 18 | Already completed |

- Codes 0, 5, and 10–18 are the canonical solver/architecture table. This specification uses 5 for batch partial
  success, 17 for extension errors, and 18 for already completed. Code 13 is not redefined as "numerical only".
- `SIGINT`/`SIGTERM` request a graceful stop: finish the current cycle/block, write state unless `NoSaving`,
  flush logs, and exit 15. A second signal exits immediately with 15.
- `SIGUSR1` (Unix) dumps current statistics without stopping.
- On Windows, Ctrl+C is handled equivalently.

### 4. Batch execution

- `batch` expands the selector, creates only the shards it uses (1000-job buckets, §2), and runs jobs with a
  bounded worker pool.
- Each worker owns its `SimulationContext` and RNG; no shared mutable state. Workers write job-prefixed files
  into their computed shard, never a per-job directory.
- Progress is one line per completed job plus periodic aggregate progress.
- Failure policy:
  - default `--continue-on-error`: record failures, continue, exit 5 if any failed;
  - `--fail-fast`: stop scheduling new jobs, wait for running ones, exit with the first failure code.
- `--json` emits JSON Lines events and a final summary.
- Batch is for workstations and small clusters; HPC schedulers should use one process per job for isolation.

### 5. HPC integration

Provide thin wrappers under `tools/hpc/`:

- `slurm-array.sbatch` maps `SLURM_ARRAY_TASK_ID` or a job list to `mocassin-sim --job`, sets `--io-root` from
  `SLURM_SUBMIT_DIR`, and documents module loading.
- `slurm-submit.py` generates an array job or job list for non-contiguous IDs; supports `--jobs 1-1000`,
  `--parallel`, `--account`, `--partition`, `--time`, and `--mem`; prints the `sbatch` command and optionally
  submits.
- `pbs-array.pbs` covers PBS/Torque.
- `mpi-run.py` optionally runs one job per MPI rank via `mpiexec`/`srun`, contiguous or round-robin. There is no
  MPI inside the solver.
- Collection is provided by the .NET CLI, not a Python script, so it is validated and transactional.
- Job output follows the 1000-job shard contract in §2: `--io-root` names the jobs root and every job is written
  as `<p>-<file>` in its numeric bucket. There is no per-job `Job%05d` folder; no legacy file is read or written.
  Scripts that need a per-job path compute it from the same bucket formula.

### 6. Extension ABI

Extensions are optional native libraries loaded only when explicitly requested.

```c
// mocassin_extension.h
#define MOCASSIN_EXTENSION_ABI_VERSION 1

typedef struct MocassinExtensionHostV1 MocassinExtensionHostV1;

typedef struct MocassinExtensionV1 {
    uint32_t abi_version;
    const char* name;
    const char* version;

    int32_t (*initialize)(MocassinExtensionHostV1* host, const uint8_t* config, size_t config_len);
    int32_t (*before_cycle)(MocassinExtensionHostV1* host);
    int32_t (*after_cycle)(MocassinExtensionHostV1* host);
    int32_t (*finalize)(MocassinExtensionHostV1* host);
} MocassinExtensionV1;

#if defined(_WIN32)
#define MOCASSIN_EXPORT __declspec(dllexport)
#else
#define MOCASSIN_EXPORT __attribute__((visibility("default")))
#endif

MOCASSIN_EXPORT const MocassinExtensionV1* mocassin_extension_entry(void);
```

The host callback table is versioned and append-only; its first field is `size` so newer hosts can add callbacks
without breaking older extensions:

```c
typedef struct MocassinExtensionHostV1 {
    uint32_t size;                    // sizeof(MocassinExtensionHostV1)
    uint32_t abi_version;
    /* read job/model metadata, positions, energies, logging, state-save requests */
} MocassinExtensionHostV1;
```

Rules:

- C ABI, `extern "C"`, `#[repr(C)]`; the only exported symbol is `mocassin_extension_entry`.
- Required function pointers are non-null; optional callbacks may be null.
- Strings are UTF-8, NUL-terminated, and valid only for the call. The host copies anything it retains.
- Extension config is bounded UTF-8 JSON. The host owns the buffer during `initialize`; the extension must not
  retain it.
- Extensions must not unwind across the ABI. Rust extensions catch panics; C++ extensions catch exceptions.
- Hooks run on the solver thread. An extension that spawns threads must join them before returning.
- The host validates `abi_version` and refuses incompatible extensions.
- Extensions run in-process and are a trust boundary. The CLI requires `--extension`; the GUI warns. `--no-extensions`
  guarantees a pure run.
- An extension error aborts the job with exit 17 and a diagnostic; state is saved when possible.
- The loader accepts regular files with the platform suffix only; no path traversal or world-writable locations.
- A Rust `Extension` trait mirrors the ABI for built-in extensions.
- MMCFE is a built-in extension or reference `cdylib` using the same hooks:
  - simulated-annealing MMC with an alpha schedule;
  - energy histogram logging;
  - resumable `mmcfe.db` with the new schema, not legacy `mmcfelog.db`;
  - progress and ETA lines.
- No extension can change the package, results store, or other jobs.

### 7. Logging and diagnostics

- `tracing` with human and JSON formats.
- Fields include job id, model signature, kind, cycle, and stage.
- Levels: `error` fatal; `warn` suspicious model/data or fallback; `info` start/finish, normalization, aborts;
  `debug` per-block counters; `trace` per-cycle trace only with an explicit flag.
- Under `--log-format json`, the solver also emits existing `events-v1` `sim.started`, `sim.progress`, and
  `sim.finished` objects on the structured stderr/log sinks using only the documented fields. Consumers select
  event lines by `schemaVersion`/`event` and ignore tracing JSON lines; `--log-format human` emits no event
  objects. `solver.json` is unchanged and `--json`/batch events remain 19B.
- The human `<STATISTICS_DUMP>` goes to stdout/`<p>-stdout.log`, carries the 18C derived transport and
  per-particle blocks plus the final summary line, and is separate from the structured stderr stream.
- `solver.json` is always written on completion or failure once the shard exists, unless the shard is
  unwritable.
- Errors carry a stable code and context (job id, section, index).

### 8. Reproducibility and benchmarking

- `--seed` and package seeds are recorded in `solver.json` and `.mcs` metadata.
- `--no-state` plus a fixed cycle count is benchmark mode.
- A feature-gated `--profile` emits stage timings (load, init, run, save) without changing results.
- HPC scripts pass `--seed` only for debugging; production runs use derived seeds.

## Interfaces and contracts

- `mocassin-sim` accepts the package/job contract in [`data-contracts.md`](data-contracts.md); output uses the
  1000-job shard contract in §2 and writes only the documented job-prefixed files.
- Exit codes 0, 5, and 10–18 are stable; scripts may branch on them.
- `solver.json` is the machine-readable run summary and is written atomically.
- The extension ABI is C, versioned, append-only, and opt-in; the ABI and trust boundary are recorded in
  [`../adr/0014-extension-abi-and-trust-boundary.md`](../adr/0014-extension-abi-and-trust-boundary.md).
- `mmcfe.db` follows the MMCFE schema in [`data-contracts.md`](data-contracts.md); legacy `mmcfelog.db` is never
  read.
- The CLI never mutates `.msl` or `.msr`; only shards, job-prefixed logs/summaries, and state files are written.

## Acceptance criteria

- `mocassin-sim --db ceria.msl --job 1 --io ./run1` produces `<p>-run.mcs`, logs, and `<p>-solver.json` in
  `./run1` (no per-job directory; for the ceria fixture `p = 0001`); `--io-root ./jobs --job 1` produces
  `./jobs/0000-0999/<p>-run.mcs`.
- The 999/1000/1001 boundary and a sparse job 1500 map to the documented shard names and job-prefixed files.
- A completed job exits 18 on rerun, not silent success.
- `SIGINT` during a run writes a resumable state and exits 15.
- `batch --jobs 1-10 --parallel 4` runs all jobs with independent seeds and the documented failure policy.
- The SLURM array script runs the ceria sample on a scheduler test harness.
- A sample extension loads, logs, and observes a position; an incompatible ABI is rejected.
- MMCFE runs an annealing schedule and produces a resumable `mmcfe.db` matching the contract.
- Logs are structured and contain job and model identifiers.
- No job can write outside its I/O directory; path validation rejects traversal.
- `--no-extensions` produces a pure run even when libraries exist in the extension directory.

## Test strategy

| Test | Assertion |
| --- | --- |
| CLI | Arguments, defaults, version, help, and invalid input |
| Sharded job folder | 999/1000/1001 bucket names, width widening, sparse ids, job-prefixed file names, atomic writes, resume, no writes outside the shard |
| Signals | SIGINT and SIGTERM graceful stop saves prefixed state/log/summary and exits 15; second signal force-exits; SIGUSR1 dumps |
| Batch | Parallelism, failure policy, exit codes, independent seeds |
| HPC scripts | Generated submit commands and job lists are valid |
| Extension | ABI version, config bounds, error handling, panic containment |
| MMCFE | Schedule, histogram, resume, contract shape |
| Security | Path traversal and world-writable extension locations rejected |
| Reproducibility | Same seed produces identical summary |
| Exit codes | Each documented code is reachable by a fixture |

## Dependencies

- Depends on spec-18 for state writing and metadata, and on spec-16/17 for engine summaries.
- Consumes the package/job and shard-folder contracts in [`data-contracts.md`](data-contracts.md).
- Constrains spec-20 (collection reads shard folders and job-prefixed `solver.json`), spec-28 (GUI run queue
  parses events and `solver.json`), and spec-31 (release artifacts include `mocassin-sim`).
- Follows [`../adr/0014-extension-abi-and-trust-boundary.md`](../adr/0014-extension-abi-and-trust-boundary.md),
  [`../adr/0013-format-compatibility-and-api-versioning.md`](../adr/0013-format-compatibility-and-api-versioning.md),
  and [`../adr/0019-job-output-sharding.md`](../adr/0019-job-output-sharding.md).
- Open question: whether remote deploy or a subprocess extension host is added after the first release; neither is
  part of this contract.

## Risks

| Risk | Mitigation |
| --- | --- |
| Extension crash or undefined behavior | Trust-boundary warning, ABI versioning, panic/exception containment, future subprocess option |
| HPC script drift | Test generated scripts; keep wrappers thin |
| Signal races | Finish block, write state, then exit; second signal force-exits |
| Batch oversubscription | Default parallelism equals CPU count; explicit `--parallel` |
| Silent failures | `solver.json`, stable exit codes, summary logs |
| MMCFE format divergence | One `mmcfe.db` contract shared with evaluation and tests |
