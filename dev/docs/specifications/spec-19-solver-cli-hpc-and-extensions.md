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
             [--extension <selector>] [--extension-config <json>] [--no-extensions]
             [--log-level <error|warn|info|debug|trace>]
             [--log-format human|json] [--log-file <file>]
             [--dry-run | --validate-only] [--no-state]
             [--version]

mocassin-sim batch --db <project.msl> --jobs <selector|@file>
                   [--io-root <dir>] [--parallel <n>]
                   [--fail-fast | --continue-on-error] [--json]
                   [--no-state] [--threads <n>] [--jump-log-max-ev <f64>]
                   [--log-level <level>] [--log-format <human|json>]
                   [--no-extensions] [--help]
```

- `--job` runs exactly one job and is the HPC-friendly form. A run needs exactly one of `--io` (the exact
  shard folder) or `--io-root` (the jobs root); they conflict.
- **Implementation status — 19A/18C/19B/19C/19D.** 19A, 18C, 19B, 19C, and 19D are implemented: the
  single-job KMC option surface, sharded 1000-job job output, prefixed state sink/source, KMC engine wiring,
  `--no-state`, `--seed`, `--validate-only`, `--dry-run`, signals, logs, `solver.json`, exit codes
  0/10/11/12/13/14/15/16/17/18, the 18C derived transport statistics and shared stats dump, `batch` and its
  JSON/event/signal behavior, the 19C extension ABI v1/native-builtin seam/path policy/KMC hooks/CLI
  selector-config/exit 17/sample fixtures, and the 19D single-job MMC run/resume path (17C `load_mmc`, 18A
  prefixed MMC state writer, 18C MMC dump/events, MMC host/hooks, `MmcCompletionRule`, entry/initialize
  ordering) with the built-in `mmcfe` extension selected only as `--extension builtin:mmcfe` and its
  `<p>-mmcfe.db` database defined in §6.1 and data-contracts §5.2/§5.4.
- **Step 16 boundary.** The KMC engine is a library in `mocassin-solver`; 19A owns the production `mocassin-sim`
  run path, the shard mapping, and the wiring of the engine's `StateSink`, `StateSource`, `ProgressSink`, `Clock`,
  and `--jump-log-max-ev`.
- **Batch selector.** `--jobs` accepts `all`, `N`, `A-B`, comma-separated lists, mixed forms, whitespace around
  items/dashes, and `@file`. `@file` is UTF-8 (optional BOM, 1 MiB limit) with LF/CRLF; blank lines and lines
  whose first non-whitespace character is `#` are ignored; every other line uses the same selector grammar; there
  is no recursive `@file` or shell expansion. Ranges are inclusive, 1-based, within `1..=99999`, and descending,
  zero, negative, malformed, empty, or oversized selections are exit 10. Expansion is bounded while parsing:
  the total number of expanded ids before deduplication must not exceed 99,999, so repeated/overlapping ranges
  that would amplify past the bound are rejected with exit 10 before further allocation (the 1 MiB `@file` cap
  also applies). Duplicates, overlaps, and adjacent ranges are normalized to sorted unique ids; scheduling order
  is ascending job id. `all` expands to the package's job ids. Every selected id must exist in the package;
  unknown ids, package ids outside `1..=99999`, or a package with no jobs exit 10 before any shard/root is
  created.
- **Batch options.** `--io-root` defaults to the current directory and is created/checked before scheduling;
  `--parallel` is `1..=256` with effective workers `min(n, selected jobs)`; `--fail-fast` and
  `--continue-on-error` conflict and default to continuing. Shared per-job options `--no-state`, `--threads`
  (`1..=256`), `--jump-log-max-ev` (finite `>0`), `--log-level`, `--log-format`, and `--no-extensions` are
  forwarded to every child; `--log-level`/`--log-format` affect the job structured logs while `--json` governs
  the batch streams. `--seed`, `--extension`, `--extension-config` (batch wrapper), `--io`, `--stdout`,
  `--log-file`, `--dry-run`, `--validate-only`, and `--version` are rejected/not accepted in batch (exit 10 by
  parser or preflight) before any shard is created.
- `batch` is a solver-only workstation convenience. It runs each selected job in a separate `mocassin-sim --job`
  child process with its own `SimulationContext`, RNG, statistics, state sink, logs, and `solver.json`, in a
  bounded pool; the supervisor has no shared mutable solver state and a per-job panic/crash is contained to that
  process. The .NET `mocassin simulate` command is the higher-level orchestrator that adds package, status, and UI
  integration.
- `--threads` controls initialization/analysis parallelism inside one job. The Monte Carlo trajectory is
  single-threaded and deterministic. There is no parallel initializer yet, so `1..=256` is validated but only
  `1` is effective; a value above 1 is logged as a no-op rather than rejected.
- `--seed` overrides the package seed for debugging one single job and is recorded in state metadata,
  `solver.json`, and logs. It is rejected with exit 10 in `batch`; batch and all HPC wrappers use each package
  job's own derived seed and never pass `--seed`.
- `--dry-run` loads and validates the package/job, prints the frozen summary, writes nothing, and exits.
- `--validate-only` validates the package/job and the phase-0/phase-1 context input/resume binding without
  initializing a full context or writing anything. It does not run engine-only resume checks or later context
  phases; a valid result is not a full pre-flight. Extension selection is rejected with exit 10, so no
  extension config or `mmcfe.db` is checked. For MMC with an I/O location and without `--no-state`, it loads
  `<p>-run.mcs` through the 17C library resume with the default completion rule (a completed state below the
  MMC target is rejected with exit 12; extension-owned completion is accepted only on a normal run with active
  `mmcfe`).
- `--no-state` disables `.mcs` reads and writes for benchmarks: it starts fresh and forces `NoSaving`, so a
  previous completed state is not silently resumed. The authored job flag `NoSaving` suppresses `.mcs` writes
  only and still allows resume reads; only `--no-state` forces a fresh no-read run.
- `--version` prints semver, git SHA, supported package-format range, and build profile.
- `--extension <selector>` is repeatable in argv order; a selector is a filesystem path or `builtin:<name>`.
  `builtin:` names are 1..=64 UTF-8 bytes; malformed or unknown built-ins are exit 10 before the shard is created
  (the production registry contains `mmcfe`, added by 19D). Native path-policy/load/ABI errors are exit 17
  after shard/log setup with `solver.json`/logs and no `.mcs`. Duplicate canonical path or extension name is exit
  17. `--extension-config <json>` is a single name-keyed JSON object mapping selected extension names to JSON
  objects, 2..=262,144 bytes (256 KiB); malformed/non-object/oversized input, non-object values, or unknown keys
  are exit 10 before the shard. Per-name precedence is CLI map key > package
  `extensions[id == name].config_json` > `{}` defaults; an invalid/oversized matched package config is exit 17
  before `initialize`. Package entries never auto-load anything. `--no-extensions` conflicts with
  `--extension`/`--extension-config` (exit 10) and guarantees a pure run. Extension selection, `--extension-config`,
  and extension flags are rejected with exit 10 in `--dry-run`, `--validate-only`, and `batch`; `batch` forwards
  `--no-extensions` to children.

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
└── <p>-mmcfe.db           # optional MMCFE log database (built-in mmcfe)
```

- The `.mcs` writer's previous-target `.bak` sidecars (`<p>-run.mcs.bak`, `<p>-prerun.mcs.bak`) are
  writer-managed per spec 18 §6; they are never resume candidates.
- Two processes must not run the same job id in the same shard. 19A writes no lock file; batch deduplicates its
  own selector and schedules each selected id once, while duplicate prevention across separate batch/HPC
  invocations belongs to the user/scheduler. Atomic writes prevent a partial `.mcs`, but the last writer wins.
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
| 5 | Partial success (batch: at least one job failed under `--continue-on-error`) |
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
- **Batch exit precedence.** Batch first validates options/selector/package/io-root (preflight codes 10, 11/16,
  and 16 for an unusable/uncreatable root or missing executable). Per-job child codes are normalized: 0 and 18
  are success, 15 is cancelled, 10–14/16/17 are failures, and exit 5, other non-canonical codes, or signal death
  become 13. A first cancellation signal observed by the supervisor exits 15 (overriding earlier failures and
  all-18). Otherwise `--fail-fast` with any failure exits with the first observed failure code after waiting for
  already-running jobs; `--continue-on-error` with any failure exits 5; no failure with every job at 18 exits
  18; no failure with at least one 0 (or mixed 0/18) exits 0. Per-job 18 never triggers fail-fast and never
  makes a mixed batch exit 5.
- **Batch signals.** A first `SIGINT`/`SIGTERM`/`SIGHUP` stops scheduling and sends one `SIGTERM` to every
  running child (including under `--fail-fast`); each child performs its 19A graceful stop and writes state/
  `solver.json` with exit 15; unlaunched jobs are skipped and the supervisor exits 15. A second signal kills
  running children and exits 15 immediately without guaranteeing a final summary. Unix `SIGUSR1` is forwarded to
  every running child without stopping.
- `SIGUSR1` (Unix) dumps current statistics without stopping.
- On Windows, Ctrl+C is handled equivalently; batch child console/process-group behavior is compile-only/assumed
  (not exercised by Linux gates without `platform-ci`).

### 4. Batch execution

- `batch` expands and validates the selector against the package, creates only the shards it uses (1000-job
  buckets, §2), and runs each job as a separate `mocassin-sim --job` child process with a bounded pool of
  `min(--parallel, jobs)` (default `min(CPU count, jobs)`, `1..=256`).
- Each child owns its `SimulationContext`, RNG, statistics, state sink, logs, and `solver.json`; the supervisor
  shares no mutable solver state and the child is isolated from other jobs' panics/crashes. Children write
  job-prefixed files into their computed shard, never a per-job directory. `--io-root` defaults to `.`.
- Progress in human mode is one line per completed job plus a periodic aggregate line at most once per second
  and a final `batch finished ...` line. Human stdout carries only those lines; human stderr carries supervisor
  errors and a failure diagnostic per failed job (no child tracing copy). Per-job logs stay in the shard.
- Failure policy:
  - default `--continue-on-error`: record failures, continue, exit 5 if any job failed (including all-failed);
  - `--fail-fast`: stop scheduling new jobs on the first job failure, wait for already-running jobs without
    cancelling them, exit with the first observed failure code. A first cancellation signal still sends
    `SIGTERM` to those running jobs and exits 15 (§3).
- `--json` emits JSON Lines events on stderr (`batch.started`, per-job `sim.started`/`sim.finished` with optional
  `state`, periodic `batch.progress`, and final `batch.finished`) and, on every guaranteed path (normal
  completion, preflight failure, first-signal graceful cancellation), the same `batch.finished` object as the
  single JSON object on stdout, byte-for-byte identical to the last stderr line. The second-signal force exit,
  external SIGKILL/abort, hard crash, and caught supervisor panic are explicitly exempt from the final-summary
  guarantee. Clap parse errors emit no JSON. `--json` stderr is JSONL-only; child process output is suppressed.
  The additive `batch.*` events are registered in the `events` manifest at `schemaVersion = 1`.
- Batch is for workstations and small clusters; HPC schedulers should use one process per job for isolation.

### 5. HPC integration

Provide thin wrappers under `tools/hpc/`:

- `slurm-array.sbatch` maps `SLURM_ARRAY_TASK_ID` or a job list to `mocassin-sim --job`, sets `--io-root` from
  `SLURM_SUBMIT_DIR`, and documents module loading (`module load` is site-specific; `MOCASSIN_SIM` overrides the
  executable). Direct mode uses a 1-based contiguous array with the task id as job id; list mode uses a 0-based
  array indexing one job id per line. The raw `SLURM_ARRAY_TASK_ID` is validated against
  `^(0|[1-9][0-9]{0,4})$` before any arithmetic or `sed` lookup; malformed, signed, leading-zero,
  expression/injection-like, or out-of-range values exit 2 before invoking the solver. The selected line/id is
  validated again; the solver exit code (including 18) is preserved.
- `slurm-submit.py` prints a shell-quoted `sbatch` command and optionally submits via argv (`--submit`). It
  accepts `--db`, `--jobs` (same selector grammar including `all` and `@file`), `--parallel` (the SLURM array
  concurrency throttle `%n`, `1..=256`, not a solver pool option), `--job-list`, `--account`, `--partition`,
  `--time`, and `--mem`. Contiguous selections use `--array=first-last`; non-contiguous selections write sorted
  unique ids (one per line) to `--job-list` (default `<package-stem>.jobs.txt` in cwd) and use
  `--array=0-(N-1)`. No `--seed` option is offered.
- `pbs-array.pbs` covers PBS/Torque with `MOCASSIN_DB` required, optional `MOCASSIN_JOB_LIST`,
  `MOCASSIN_IO_ROOT` (default `PBS_O_WORKDIR`/`PWD`), and `MOCASSIN_SIM`; the raw array id comes from
  `PBS_ARRAY_INDEX` or `PBS_ARRAYID` (conflicting values exit 2) with the same pre-arithmetic validation and
  0-based list/1-based direct mapping.
- `mpi-run.py` prints or runs (`--run`) one job per MPI rank via `mpiexec`/`srun`, contiguous or round-robin.
  Each rank continues through all assigned jobs sequentially and returns the first failure code (18 only when
  every assigned job was 18 and non-empty, else 0 when all are 0/18 or the assignment is empty); `--run` returns
  the launcher's own code. `--` pass-through is an allow-list (`--no-state`, `--no-extensions`, `--threads`,
  `--jump-log-max-ev`, `--log-level`, `--log-format`) and rejects `--seed`/`--seed=...`, wrapper-owned options
  (`--db`, `--job`, `--io`, `--io-root`, `--stdout`, `--log-file` in both forms), `--dry-run`, `--validate-only`,
  `--extension`, `--extension-config`, `--help`, `--version`, unknown options, and positionals with exit 2. It
  passes shard-prefixed redirect names computed from the ADR 0019 width. There is no MPI inside the solver.
- All scripts are executable, carry SPDX headers, use Python stdlib only for the Python wrappers, quote values
  safely (argv + `shell=False`; `shlex.join` for printed commands), and never invoke `eval` or `module`. No HPC
  wrapper accepts or forwards `--seed`.
- Collection is provided by the .NET CLI, not a Python script, so it is validated and transactional.
- Job output follows the 1000-job shard contract in §2: `--io-root` names the jobs root and every job is written
  as `<p>-<file>` in its numeric bucket. There is no per-job `Job%05d` folder; no legacy file is read or written.
  Scripts that need a per-job path compute it from the same bucket formula.

### 6. Extension ABI

Extensions are optional native libraries or built-in extensions loaded only when explicitly requested. Package
`extensions[]` entries are configuration only and are inert unless a matching extension is explicitly selected.
The ABI and trust boundary are recorded in ADR 0014 and the engine-affecting v1 additions in ADR 0021. The
canonical C header is `src/rust/crates/mocassin-extension/include/mocassin_extension.h` (mirrored by `#[repr(C)]`
Rust types); the published reference is `docs/reference/extension-abi.md`.

```c
#define MOCASSIN_EXTENSION_ABI_VERSION 1u

typedef struct MocassinExtensionHostV1 MocassinExtensionHostV1;

typedef struct MocassinSimulationStateV1 {
    uint32_t size, phase;           /* phase: 0 pre-run, 1 main KMC, 2 MMC */
    uint64_t cycles, mcs, goal;
    double simulated_time_s, lattice_energy_ev;
} MocassinSimulationStateV1;

typedef struct MocassinCycleFactsV1 {
    uint32_t size, kind, outcome, has_delta_energy;
    uint64_t cycles, mcs;
    double delta_energy_ev, lattice_energy_ev;
} MocassinCycleFactsV1;

typedef struct MocassinJobInfoV1 {
    uint32_t size, kind, job_id, reserved;
    uint64_t target_mcsp;
    double temperature_k, break_tolerance;
    const char* model_signature;
    const char* seed_hash;
    const char* shard_dir;
    const char* job_prefix;
} MocassinJobInfoV1;

typedef struct MocassinExtensionV1 {
    uint32_t abi_version;           /* must be 1; first member */
    const char* name;               /* required, UTF-8 NUL, 1..=64 bytes */
    const char* version;            /* required, UTF-8 NUL, 1..=64 bytes */
    int32_t (*initialize)(MocassinExtensionHostV1* host, const uint8_t* config, size_t config_len);
    int32_t (*before_cycle)(MocassinExtensionHostV1* host);
    int32_t (*after_cycle)(MocassinExtensionHostV1* host, const MocassinCycleFactsV1* facts);
    int32_t (*before_block)(MocassinExtensionHostV1* host);
    int32_t (*after_block)(MocassinExtensionHostV1* host);
    int32_t (*finalize)(MocassinExtensionHostV1* host);
} MocassinExtensionV1;

MOCASSIN_EXPORT const MocassinExtensionV1* mocassin_extension_entry(void);
```

The host callback table is versioned and append-only; its first fields are `size` and `abi_version` (1), followed
by `user_data` and callbacks `log`, `config`, `environment_count`, `particle_count`, `lattice_dimensions`,
`particle_at`, `read_state`, `read_job`, `read_cycle_facts`, `request_state_save`, `set_acceptance_scale`,
`owns_completion`, and `request_completion`. All fields within `size` are required non-null; future hosts append
fields and increase `size` without changing `abi_version`, and extensions check
`MOCASSIN_HOST_V1_HAS_FIELD(host, field)`.

Rules:

- C ABI, `extern "C"`, `#[repr(C)]`; the only exported symbol is `mocassin_extension_entry`. `initialize` is
  required; the other five hooks may be null (no-op). Rust `Extension` trait mirrors the same six hooks for
  built-ins; `ExtensionRunner`/`ExtensionSession` share loader/config/lifecycle/error behavior.
- `abi_version` is read first and must equal 1; any other value is exit 17 before other fields are read. A
  descriptor/hook-set change is a future major ABI; host capabilities append through the host table `size`.
- Strings are UTF-8, NUL-terminated, and valid only for the call/hook; the host copies retained data. Config is a
  host-owned bounded UTF-8 JSON object (2..=262,144 bytes; `{}` default): the `initialize` parameter buffer is
  valid only during `initialize`, while the host `config` callback returns the effective bytes borrowed for the
  current hook/call only; the extension must not retain either pointer past its call. Effective config per name
  follows CLI map key > package `extensions[id == name].config_json` exact bytes > `{}`; config is never
  persisted in `.mcs`/`solver.json`.
- Extensions must not unwind across the ABI. Rust extensions catch panics in every exported function; C++
  extensions catch exceptions. The host wraps every extension call and host-callback trampoline in
  `catch_unwind`; no unwind crosses the boundary. Hooks/callbacks run synchronously on the solver thread;
  spawned threads must be joined before returning; callbacks are non-reentrant and not callable after the hook.
- Host callbacks are observation/state-save plus sanctioned MMC-only controls: `read_state` gives current
  phase/goal/counters/time/energy; `read_job` gives immutable job metadata (job id, kind, model signature,
  temperature, break tolerance, target MCSP, seed hash, UTF-8 shard directory, job prefix); `read_cycle_facts`/
  `after_cycle` give outcome, evaluated delta in eV, cumulative cycles/MCS, and lattice energy (KMC
  `has_delta_energy = 0`); before the first cycle outcome is `UNKNOWN` with the current counters/energy.
  `request_state_save` sets a deferred save completed at the next block/chunk boundary (`UNAVAILABLE` under
  `NoSaving`). `set_acceptance_scale(double)` (MMC only; finite non-negative; default 1.0) scales
  `Δ_kt = S2 - S0` for acceptance (`Δ_eff = scale * Δ_kt`; `Δ_eff <= 0` accepts without a draw; `scale = 0`
  accepts every non-blocked exchange with no draw; non-finite product exits 13); `owns_completion` suppresses
  MMC target/equilibrium completion while enabled; `request_completion` requires ownership and stops after the
  current hook group to finish `Completed`. All three return `UNAVAILABLE` in KMC, so KMC extensions are
  observe-only and cannot perturb the trajectory. No callback exposes the solver RNG or direct state mutation.
- Engine order: `initialize` once after context/engine construction (and immediate KMC pre-run reset) before the
  first cycle; per cycle `before_cycle` -> cycle -> `after_cycle(host, facts)` (failure before skips the cycle;
  failure after keeps the committed cycle and aborts); at block boundaries `before_block` before
  checkpoint/target writes, progress/statistics, and abort/cancellation checks, and `after_block` after
  non-terminal checks when continuing (terminal boundaries skip it); normal terminal paths finalize active
  entries in reverse before the terminal state write.
- Any extension failure/panic/non-zero return aborts the job with exit 17 and a diagnostic. An extension error
  attempts one final `.mcs` write with abort reason `"error"` when saving is possible (skipped under
  `NoSaving`/`--no-state`; sink failure on this path keeps 17 and is logged). Finalize failure upgrades a normal
  run to exit 17 with an `"error"` state; non-extension engine/context/sink errors finalize best-effort before
  their error state and preserve their primary code. A second signal retains the immediate exit 15 exemption.
- Loading is explicit opt-in only: never scan package/project/cwd/directory/env; no extension path in a project,
  `.msl`, `.mcs`, or `solver.json`. Native paths must be UTF-8, non-empty without `..`, regular files, not final
  symlinks (Windows reparse points rejected), platform suffix (`.so`/`.dylib`/`.dll`), and not world-writable on
  Unix (file or immediate parent mode `0o002`; direct `/tmp` rejected). On Windows the DACL ACEs are inspected for
  `Everyone`/`Builtin Users` write rights (not caller-token `AccessCheck`; compile-only/assumed on Linux gates,
  `platform-ci` optional). Canonicalize then load with `dlopen` (`RTLD_NOW | RTLD_LOCAL`) or `LoadLibraryExW`;
  unload once after finalize (`dlclose`/`FreeLibrary` warning logged via `tracing`).
- Extensions must not write or modify the `.msl` package, `.msr` results store, other jobs, or package state;
  the host exposes no write API for them. This is a contract obligation on full-trust in-process code, not OS
  sandboxing (ADR 0014): state is written only via the host's deferred request and engine error path.
  `solver.json.error` uses the path-free summary, `ExtensionError` diagnostics keep paths out of summaries,
  logs/stderr carry full paths, and schemas are unchanged.
- Rust `Extension` trait, built-in registry (`builtin:<name>`; 19C introduced the registry seam, 19D registers
  `mmcfe`), name-keyed `--extension-config` map (256 KiB cap, unknown-key exit 10, per-name precedence), and the
  file/ABI policy above are the single unified 19C/19D seam; 19D consumes the crate without changing its ABI
  definitions. ADR 0021 records the engine-affecting v1 controls and completion ownership; ADR 0022 records the
  MMCFE schedule/history deviations. MMCFE built-in/schedule, `mmcfe.db`, MMC hooks, and CLI MMC run/resume are
  defined in §6.1 and implemented in `mocassin-solver/src/mmc/{extension,run,engine,resume}.rs`,
  `mocassin-cli/src/mmcfe/`, `mocassin-cli/src/run.rs`, and `mocassin-cli/src/statistics.rs`.

### 6.1 MMCFE v1 contract and deliberate original deviations

MMCFE is the built-in extension named `mmcfe`, defined against the 19C `Extension` trait/host seam and
selected only by explicit `--extension builtin:mmcfe`. Package `extensions[id == "mmcfe"]` is configuration
only; the effective config follows 19C precedence (`--extension-config` name-keyed map entry > package exact
`config_json` bytes > `{}`).

- **Authored config fields/defaults/bounds** (strict object; unknown fields/wrong types/non-finite values
  rejected with exit 17): `histogramSize = 10000` (`1..=100000`), `histogramRange = 100.0` eV (`finite > 0`),
  `alphaCount = 50` (`1..=1000`), `alphaMin = 0.0`, `alphaMax = 1.0` (`0 <= min < max <= 1`),
  `relaxCycles = 20000000` (`1..=i64::MAX`), `logCycles = 100000000` (`1..=i64::MAX`), and
  `(alphaCount + 1) * histogramSize <= 10_000_000`. `alphaCurrent` is runtime/checkpoint state, not authored
  config; the base temperature is the job `temperature_k`; the output folder is the shard directory.
- **Schedule**: `alphaCount` intervals with `alphaCount + 1` points
  `alpha_i = alphaMin + i*(alphaMax-alphaMin)/alphaCount` (`i = alphaCount` exact `alphaMax`). For each alpha,
  `relaxCycles` non-blocked cycles then `logCycles` non-blocked cycles; `SiteBlocked` cycles are ignored for
  phase counts/histogram. Acceptance uses `Δ_eff = alpha_i * (S2 - S0)` (in `kT_job`); `Δ_eff <= 0` accepts
  without an RNG draw; a non-finite product is exit 13. `break_tolerance != 0` with MMCFE is exit 17.
  Completion is extension-owned via the 19C MMC `owns_completion`/`request_completion` controls; normal
  `target_mcsp`/equilibrium completion is suppressed while owned, and the final `.mcs` uses `completed`.
  On an MMC run with an active extension session, `initialize` (and ownership re-declaration) runs before the
  MMC entry `mcs >= target_mcs`/equilibrium terminal checks; owned completion suppresses those checks, so a
  resumed MMCFE `Run` state with restored `mcs >= target_mcs` continues the schedule instead of returning 18.
- **Relax mean and histogram**: the relax center is `round(exact sum/count of post-cycle lattice energies over
  all relax cycles)` (not the original `min(relaxCycles, 100000)` ring-buffer average); histogram bounds are
  `center ± histogramRange`, bins `histogramSize`, left-edge energy `E_b = min + b*step`, `E < min` underflow,
  `b >= bin_count` overflow. All additions and derived `center`/`min`/`max`/`width`/`step` must be finite with
  `width > 0` and `step > 0` (else exit 17). `log_dos[b] = ln(histogram[b]) + alpha_i*E_b/(k_B*T_job)` for
  occupied bins and `-inf` for empty bins; occupied-bin values must be finite (else exit 17). The raw
  histogram is authoritative.
- **Recorded deviations from the archived original** (ADR 0022): exact relax mean instead of the 100k ring
  average; no acceptance RNG draw when `Δ_eff <= 0` (original drew unconditionally per evaluated cycle);
  `[0,1]` alpha range, positive cycle counts, and explicit safety caps (original accepted negative `alphaMin`
  and zero cycle counts and had no caps); exact `alphaMax` endpoint instead of `<= alphaMax + 1e-6`; and the
  new stored left-edge/`-inf`-empty-bin `log_dos` quantity derived from the histogram. These change the
  implementation/format history, not the Boltzmann/Valleau-Card free-energy definition.
- **Persistence**: `<p>-mmcfe.db` uses the data-contracts §5.4 schema, exactly the current major (v1); preflight
  validates table/column names and types, primary/foreign/unique/check constraints, DELETE journal mode,
  schema_info keys/version, and row/payload invariants; no legacy
  `mmcfelog.db`. `mmcfe_alpha` rows are written/updated per alpha and `mmcfe_resume.state` is a versioned
  MessagePack `mocassin.mmcfe.resume` v1 payload with `state_sha256`; `.mcs` owns lattice/RNG/counters and
  checkpoints are coupled (`.mcs` write then one SQLite transaction; mismatch fails closed with exit 12). The
  lifecycle/error mapping is: extension selector/config-map/unknown-key/unknown-builtin/write-free/batch errors
  exit 10; MMCFE semantic config/job-kind/break-tolerance errors and extension load/hook failures exit 17;
  DB/state path I/O/lock errors exit 16; corrupt/mismatched DB or `.mcs`/paired state/schedule/hash errors exit
  12; model/numerical/limit/cancel/complete follow the canonical table (0/12/13/14/15/18). A completed
  `.mcs` with active `mmcfe` is accepted as completed only on a normal run with a matching completed
  `mmcfe.db`, whether its `mcs` is below or at/above the MMC target; `--validate-only` cannot select
  extensions and uses the default rule. Authored `NoSaving` suppresses `.mcs` writes only (resume reads
  allowed; MMCFE logs rows without new `mmcfe_resume`); CLI `--no-state` starts fresh with no
  `.mcs`/`mmcfe_resume` read or write and rejects an existing `mmcfe_runs` row for the job with exit 12.
- **Measured scope boundary**: spec 28 GUI, spec 20/22 evaluation/readers, and a shipped reference MMCFE cdylib
  remain deferred. 19D ships the built-in only; 19C's sample cdylibs exercise the native ABI.

### 7. Logging and diagnostics

- `tracing` with human and JSON formats.
- Fields include job id, model signature, kind, cycle, and stage.
- Levels: `error` fatal; `warn` suspicious model/data or fallback; `info` start/finish, normalization, aborts;
  `debug` per-block counters; `trace` per-cycle trace only with an explicit flag.
- Under `--log-format json`, the solver also emits existing `events-v1` `sim.started`, `sim.progress`, and
  `sim.finished` objects on the structured stderr/log sinks using only the documented fields; `sim.finished`
  carries the optional documented `state` field. Consumers select event lines by `schemaVersion`/`event` and
  ignore tracing JSON lines; `--log-format human` emits no event objects. `solver.json` is unchanged.
- Batch `--json` uses the same `events-v1` shape on stderr with additive `batch.started`, `batch.progress`, and
  `batch.finished` events, per-job `sim.started`/`sim.finished`, and the final `batch.finished` summary object
  on stdout on every guaranteed path (normal completion, preflight failure, first-signal graceful cancellation);
  the second-signal force exit and hard-crash/panic paths have no final-summary guarantee. `solver.json` and the
  package/state schemas are unchanged. Per-job logs keep the `job_id`/`model_signature`/`kind`/stage fields.
- The human `<STATISTICS_DUMP>` goes to stdout/`<p>-stdout.log`, carries the 18C derived transport and
  per-particle blocks plus the final summary line, and is separate from the structured stderr stream.
- Extension log messages use the host `log` callback and become `tracing` records on the structured stderr/log
  stream (never the human stdout dump or `events-v1` events); host records carry `extension`, `job_id`, `kind`,
  and `model_signature` fields plus the message. `solver.json.error` is path-sanitized; logs/stderr keep the
  full path diagnostic. The built-in MMCFE logs `info` at initialization/resume, alpha-phase transition and
  schedule completion (alpha index/alpha/phase/cycles/accepted/bin count/mean energy/ETA where available) and at
  finalize, `debug` at block checkpoints, and errors on extension failures; there is no per-cycle tracing in the
  hot path.
- `solver.json` is always written on completion or failure once the shard exists, unless the shard is
  unwritable.
- Errors carry a stable code and context (job id, section, index).

### 8. Reproducibility and benchmarking

- `--seed` and package seeds are recorded in `solver.json` and `.mcs` metadata.
- `--no-state` plus a fixed cycle count is benchmark mode.
- A feature-gated `--profile` emits stage timings (load, init, run, save) without changing results.
- Batch and HPC wrappers never pass `--seed`: batch rejects it with exit 10 and each job uses its own
  package-derived seed; `mpi-run.py` rejects it in `--` pass-through. The only debug seed override is a direct
  single-job `mocassin-sim --job <id> --seed <hex32>` invocation.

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
- `batch --jobs 1-10 --parallel 4` runs all jobs with independent package seeds and the documented failure
  policy (the checked-in ceria fixture has six jobs, so the acceptance uses a tuned ten-job ceria copy).
- Batch selectors (`all`, ranges/lists, whitespace, `@file`, duplicates/overlaps/adjacent merging) validate
  syntax before package open and unknown ids before creating the jobs root; `--continue-on-error` exits 5 on
  any failure, `--fail-fast` exits the first failure after waiting for running jobs, all-18 exits 18, mixed 0/18
  exits 0, and a first signal cancels running jobs gracefully with exit 15.
- Batch human streams are one completion line per job plus periodic aggregate and final summary; `--json` emits
  JSONL events on stderr and one byte-identical `batch.finished` object on stdout on guaranteed paths, with the
  documented second-signal/hard-crash exemption.
- The SLURM array script runs the ceria sample on a scheduler test harness; malformed/injection-like raw array
  task ids are rejected with exit 2 before arithmetic or line lookup in the SLURM and PBS scripts.
- A sample extension loads, logs, and observes a position; an incompatible ABI/missing entry/null entry is
  rejected with exit 17 and logs/`solver.json` (sanitized error, no state); extension errors save a final
  `"error"` state when possible; `--no-extensions` and no explicit selection run purely even when library files
  exist; malformed/oversized/unknown-key configs and unknown built-ins exit 10 before the shard; path policy
  rejects traversal/symlink/suffix/regular/world-writable locations.
- MMC jobs run and resume through the prefixed `<p>-run.mcs` path with zero simulated time, no pre-run, no KMC
  fields, numeric ETA/`n/a` transport dumps, signals, and the documented exit codes; `--no-state` and authored
  `NoSaving` keep their distinct read/write/database semantics.
- MMCFE runs an annealing schedule, enforces config/kind/break preflight, logs alpha/phase/ETA progress, and
  produces a resumable `<p>-mmcfe.db` matching the contract: atomic fresh creation, strict read-only preflight,
  transactional `.mcs`-coupled checkpoints, direct no-`.mcs` commits, completed-rerun 18 requiring a matching
  completed DB, explicit config precedence, and no legacy `mmcfelog.db` or writes outside the shard.
- Logs are structured and contain job and model identifiers.
- No job can write outside its I/O directory; path validation rejects traversal.
- `--no-extensions` or no explicit extension selection produces a pure run even when library files/package extension entries exist.

## Test strategy

| Test | Assertion |
| --- | --- |
| CLI | Arguments, defaults, version, help, and invalid input |
| Sharded job folder | 999/1000/1001 bucket names, width widening, sparse ids, job-prefixed file names, atomic writes, resume, no writes outside the shard |
| Signals | SIGINT and SIGTERM graceful stop saves prefixed state/log/summary and exits 15; second signal force-exits; SIGUSR1 dumps |
| Batch | Parallelism, failure policy, exit codes, independent seeds, selector boundaries/normalization/preflight, human streams, JSON guarantee/events/summary, already-completed 18, per-process panic/spawn-failure/stderr-drain containment, signals |
| HPC scripts | Generated submit commands/job lists, strict raw task-id validation, seed/forbidden-argument rejection, safe quoting, fake-launcher/worker semantics, real-binary ceria harness |
| Extension | ABI/header layout, six-hook order, config map bounds/precedence, metadata/cycle facts, observer identity, error/state save, panic containment, path/CLI guards |
| MMCFE | Schedule/histogram/`log_dos` guards, config precedence/bounds, resume payload/boundary/row rules, DB schema/lifecycle/rollback/corruption/symlink, MMC hooks/scale/completion/ownership, CLI lifecycle/no-state/NoSaving/signals/batch/HPC |
| Security | Path traversal and world-writable extension locations rejected |
| Reproducibility | Same seed produces identical summary |
| Exit codes | Each documented code is reachable by a fixture |

## Dependencies

- Depends on spec-18 for state writing and metadata, and on spec-16/17 for engine summaries.
- Consumes the package/job and shard-folder contracts in [`data-contracts.md`](data-contracts.md).
- Batch/HPC wrappers use the standard library only; `mocassin-cli` gains no new external dependency crate, and
  `libc` is a Unix normal dependency (already workspace-pinned) for signal forwarding to child processes.
- 19C adds only existing workspace edges: `mocassin-extension` uses `libc` (Unix), `serde_json`, and `tracing`;
  `mocassin-solver` and `mocassin-cli` depend on the workspace path `mocassin-extension`. No new external crate
  or version enters `Cargo.lock`; the dependency audit runs because manifest/lock edges change.
- 19D moves existing workspace-pinned `rusqlite` (bundled) and `rmp-serde` edges from dev-dependencies to normal
  `mocassin-cli` dependencies and adds the existing `sha2` workspace pin as a normal dependency for MMCFE state
  and payload hashing; no new external crate or version enters `Cargo.lock`. The dependency audit runs at the
  final freeze.
- Constrains spec-20 (collection reads shard folders and job-prefixed `solver.json`), spec-28 (GUI run queue
  parses events and `solver.json`), and spec-31 (release artifacts include `mocassin-sim`).
- Follows [`../adr/0014-extension-abi-and-trust-boundary.md`](../adr/0014-extension-abi-and-trust-boundary.md),
  [`../adr/0021-engine-affecting-extension-hooks.md`](../adr/0021-engine-affecting-extension-hooks.md),
  [`../adr/0022-mmcfe-schedule-and-history-contract.md`](../adr/0022-mmcfe-schedule-and-history-contract.md),
  [`../adr/0013-format-compatibility-and-api-versioning.md`](../adr/0013-format-compatibility-and-api-versioning.md),
  and [`../adr/0019-job-output-sharding.md`](../adr/0019-job-output-sharding.md).
- Open question: whether remote deploy or a subprocess extension host is added after the first release; neither is
  part of this contract.

## Risks

| Risk | Mitigation |
| --- | --- |
| Extension crash or undefined behavior | Trust-boundary warning, explicit opt-in and path policy, `--no-extensions` pure run, ABI versioning, panic/exception containment on both sides, state save on error, future subprocess option |
| HPC script drift | Test generated scripts; keep wrappers thin |
| Signal races | Finish block, write state, then exit; second signal force-exits |
| Batch oversubscription | Default parallelism equals `min(CPU count, jobs)`; explicit `--parallel` capped at 256; solver trajectory single-threaded |
| Batch child/supervisor panic, spawn failure, stderr pipe | Child process isolation; supervisor drop guard synchronously kills/reaps on unwind; bounded stderr reader (64 KiB prefix) drains to EOF; spawn failure maps to failed 16 under the active policy |
| Second-signal force exit or hard crash loses final summary | Documented exemption from the `--json` final-summary guarantee; per-job `solver.json`/logs authoritative; first-signal cancellation still writes the summary |
| Shell/Python injection in HPC wrappers | Argv + `shell=False`; `shlex.join`; quoted Bash expansions; raw array-id validation before arithmetic; `mpi-run.py` allow-list rejects `--seed`/wrapper-owned args |
| Silent failures | `solver.json`, stable exit codes, summary logs |
| MMCFE format divergence | One `mmcfe.db` contract shared with evaluation and tests; ADR 0022 records the deviations |
| Resumed owned-completion hits MMC entry target check | Engine `initialize`/ownership runs before MMC entry target/equilibrium checks; resumed MMCFE `Run` above target continues, pinned by hook and CLI tests |
| `--no-state` vs authored `NoSaving` conflation | Separate read/write/database contracts in spec-17/19 and CLI reference, with dedicated CLI tests |
| `.mcs`/`mmcfe.db` crash-state mismatch | `.mcs` first then one SQLite transaction; checkpoint counters/config/hash equality fails closed with 12; no auto-merge/delete |
| Derived histogram/log-DOS overflow | Finite checks on relax sum/center/bounds/width/step and occupied-bin `log_dos`; exit 17 with no non-finite row |
| MMCFE dependency policy drift | Existing workspace-pinned `rusqlite`/`rmp-serde`/`sha2` normal edges only; `cargo deny` at final freeze |
