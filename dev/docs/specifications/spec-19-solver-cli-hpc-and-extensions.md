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
mocassin-sim --db <project.msl> --job <id> --io <dir>
             [--stdout <file>] [--seed <hex32>]
             [--threads <n>] [--jump-log-max-ev <f64>]
             [--extension <path>] [--extension-config <json>] [--no-extensions]
             [--log-level <error|warn|info|debug|trace>]
             [--log-format human|json] [--log-file <path>]
             [--dry-run] [--validate-only] [--no-state]
             [--version]

mocassin-sim batch --db <project.msl> --jobs <range|file>
                   [--io-root <dir>] [--parallel <n>] [--fail-fast]
                   [--continue-on-error] [--json]
```

- `--job` runs exactly one job and is the HPC-friendly form.
- **Step 16 boundary.** The KMC engine is a library in `mocassin-solver` and is landed by spec-16 without this CLI
  run path. Spec-19 owns the production `mocassin-sim` run path, the job-folder mapping, and the wiring of the
  engine's `StateSink`, `StateSource`, `ProgressSink`, `Clock`, and `--jump-log-max-ev`. Until spec-19 lands, a
  non-dry-run invocation remains a usage error.
- `--jobs` accepts `1-100`, `1,3,5`, `1-10,15,20-30`, or `@jobs.txt`.
- `batch` is a solver-only workstation convenience. It runs jobs in worker threads or processes, each with its
  own folder and context. Default `parallel = min(CPU count, jobs)`. The .NET `mocassin simulate` command is the
  higher-level orchestrator that adds package, status, and UI integration.
- `--threads` controls initialization/analysis parallelism inside one job. The Monte Carlo trajectory is
  single-threaded and deterministic; document this explicitly.
- `--seed` overrides the package seed for debugging and is recorded in state metadata and logs.
- `--dry-run` loads and validates the package/job, prints a summary, and exits.
- `--validate-only` validates the model/job without initializing a full context.
- `--no-state` disables `.mcs` writes (equivalent to `NoSaving`) for benchmarks.
- `--version` prints semver, git SHA, supported package-format range, and build profile.

### 2. Job folders and I/O

- Default folder: `<io-root>/Job%05d` when `--io-root` is given; otherwise `--io` is used verbatim.
- Files:
  - `run.mcs` — final/main MessagePack state;
  - `prerun.mcs` — KMC pre-run state;
  - `stdout.log` — statistics dump;
  - `stderr.log` — structured or human errors and progress;
  - `solver.json` — machine-readable summary (format/version, exit code, abort reason, wall time, state paths,
    counters);
  - `mmcfe.db` — optional MMCFE log database.
- Writes are atomic (temp plus rename) and never leave a partially written `.mcs`.
- On resume, existing `run.mcs`/`prerun.mcs` are loaded from the same folder.
- `--stdout` redirects the human statistics dump; structured logs always go to stderr or the log file.
- The solver never writes to `.msl` or `.msr`.
- The solver never deletes job folders, logs, or state files. `mocassin clean` is the explicit removal path; it
  requires a selection, prints a dry run by default, and confirms before deleting folders or `.msr` rows.
- Before a long run the CLI checks free space and warns at 90 % usage; it never deletes anything automatically.
  Temporary files are cleaned on failure.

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

- `batch` expands the selector, creates folders, and runs jobs with a bounded worker pool.
- Each worker owns its `SimulationContext` and RNG; no shared mutable state.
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
- Job folder naming follows `Job%05d` so existing scripts can be adapted, but files use the new contracts; no
  legacy file is read or written.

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
- `solver.json` is always written on completion or failure unless the I/O directory is unwritable.
- Errors carry a stable code and context (job id, section, index).

### 8. Reproducibility and benchmarking

- `--seed` and package seeds are recorded in `solver.json` and `.mcs` metadata.
- `--no-state` plus a fixed cycle count is benchmark mode.
- A feature-gated `--profile` emits stage timings (load, init, run, save) without changing results.
- HPC scripts pass `--seed` only for debugging; production runs use derived seeds.

## Interfaces and contracts

- `mocassin-sim` accepts the package/job contract in [`data-contracts.md`](data-contracts.md); job folders follow
  `Job%05d` and write only the documented files.
- Exit codes 0, 5, and 10–18 are stable; scripts may branch on them.
- `solver.json` is the machine-readable run summary and is written atomically.
- The extension ABI is C, versioned, append-only, and opt-in; the ABI and trust boundary are recorded in
  [`../adr/0014-extension-abi-and-trust-boundary.md`](../adr/0014-extension-abi-and-trust-boundary.md).
- `mmcfe.db` follows the MMCFE schema in [`data-contracts.md`](data-contracts.md); legacy `mmcfelog.db` is never
  read.
- The CLI never mutates `.msl` or `.msr`; only job folders and state files are written.

## Acceptance criteria

- `mocassin-sim --db ceria.msl --job 1 --io ./run1` produces `run.mcs`, logs, and `solver.json`.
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
| Job folder | File names, atomic writes, resume, no writes outside the folder |
| Signals | Graceful stop saves state; second signal force-exits |
| Batch | Parallelism, failure policy, exit codes, independent seeds |
| HPC scripts | Generated submit commands and job lists are valid |
| Extension | ABI version, config bounds, error handling, panic containment |
| MMCFE | Schedule, histogram, resume, contract shape |
| Security | Path traversal and world-writable extension locations rejected |
| Reproducibility | Same seed produces identical summary |
| Exit codes | Each documented code is reachable by a fixture |

## Dependencies

- Depends on spec-18 for state writing and metadata, and on spec-16/17 for engine summaries.
- Consumes the package/job and job-folder contracts in [`data-contracts.md`](data-contracts.md).
- Constrains spec-20 (collection reads job folders), spec-28 (GUI run queue parses events and `solver.json`), and
  spec-31 (release artifacts include `mocassin-sim`).
- Follows [`../adr/0014-extension-abi-and-trust-boundary.md`](../adr/0014-extension-abi-and-trust-boundary.md)
  and [`../adr/0013-format-compatibility-and-api-versioning.md`](../adr/0013-format-compatibility-and-api-versioning.md).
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
