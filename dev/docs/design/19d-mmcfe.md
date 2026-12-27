# 19D — MMCFE and the CLI MMC Run/Resume Path

**Slug:** `19d-mmcfe`. **Base:** `main` `d26ff409d603046bda48ca72be6d07f5695cc3d9`. **Extras:** `design-review`.
This note is frozen before implementation, reviewed working-only, and deleted before the merge. It is not a review
record.

This design implements the fourth slice of spec 19: the single-job MMC run/resume path and the built-in MMCFE
extension, including its versioned `<p>-mmcfe.db` log database. It builds on the 17C MMC resume library, the 18A
`.mcs` writer/reader and prefix-capable file sink/source, the 18C MMC statistics dump, the 19A single-job sharded
output path, and the 19C extension seam (to land first). It changes no `.mcs` schema, no `solver.json` schema, no
package format, and no shard formula.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md), [`README.md`](../../../README.md),
[`process/README.md`](../process/README.md), [`workflow.md`](../process/workflow.md),
[`reviews.md`](../process/reviews.md) §§3–4, [`discovery.md`](../process/discovery.md),
[`codebase-design.md`](../process/codebase-design.md), [`tdd.md`](../process/tdd.md),
[`gates.md`](../process/gates.md), [`security.md`](../process/security.md),
[`spec-19`](../specifications/spec-19-solver-cli-hpc-and-extensions.md),
[`data-contracts.md`](../specifications/data-contracts.md) §§2.4, 3.2, 4, 5.2–5.5,
[`spec-06`](../specifications/spec-06-lattice-and-simulation-models.md) §3, [`spec-10`](../specifications/spec-10-job-templates-and-supercells.md),
[`spec-17`](../specifications/spec-17-mmc-engine.md), [`spec-18`](../specifications/spec-18-tracking-statistics-and-state-writer.md),
[`spec-19`](../specifications/spec-19-solver-cli-hpc-and-extensions.md), [`spec-28`](../specifications/spec-28-run-monitoring-and-mmcfe-ui.md) §5,
[`spec-16`](../specifications/spec-16-kmc-engine.md) §7, [`architecture.md`](../specifications/architecture.md) §§6, 7.5–7.6,
[`quality-strategy.md`](../specifications/quality-strategy.md), ADR
[0013](../adr/0013-format-compatibility-and-api-versioning.md), [0014](../adr/0014-extension-abi-and-trust-boundary.md),
and [0019](../adr/0019-job-output-sharding.md). Reference behavior was checked against the archived original
`src/McSolver/Extensions/MmcfeExtension.{c,h}`, `MmcfeRoutineDataEntity.cs`/`CMmcfeParams.cs`, and
`MmcfeEnergyEvaluator.cs`; the new contract below is authoritative where it differs.

## 1. Change boundary and dependency

### In scope

- **CLI single-job MMC run/resume**: remove the 19A rejection of `SimulationKind::Mmc` jobs; wire 17C
  `FileStateSource::with_prefix(...).load_mmc`/`MmcResumeState`/`MmcEngine`, 18A prefix-capable MMC state
  writing, 18C MMC statistics/`n/a` dump and `sim.*` events, per-block ~1 % progress, sharded files, signals,
  `--no-state`, `--seed`, `--validate-only`, `--dry-run`, exit codes, `solver.json`, logging, and free-space
  warning. MMC never runs a pre-run, never advances simulated time, and never emits KMC trackers/histograms.
- **Built-in MMCFE extension**: configuration parser/validator, alpha schedule, acceptance scaling, relax/log
  phases, dynamic energy histogram, `log_dos`, progress/ETA logging, resumable schedule state, failure/exit 17
  behavior, and checkpoint coupling with `.mcs` writes.
- **`<p>-mmcfe.db` persistence**: exact data-contracts §5.4 SQLite schema, atomic creation, schema/version/
  corruption validation, transactional updates, `mmcfe_runs`/`mmcfe_alpha`/`mmcfe_resume` rows, resume payload
  versioning/hash, and resume/mismatch rules.
- **Extension invocation under ADR 0014**: packages contribute configuration only; they never load extensions.
  The built-in MMCFE is selected explicitly (`--extension builtin:mmcfe`) or an explicitly named native library
  through 19C. `--extension-config` overrides package configuration for loaded extensions. `--no-extensions`
  is a pure-run guarantee and conflicts with `--extension`/`--extension-config`.
- **Batch/HPC interaction**: `batch` and the HPC wrappers now run plain MMC jobs through each child's normal
  single-job MMC path. Extension selection remains unavailable in `batch` (exit 10) and in the HPC
  pass-through allow-list; MMCFE runs are launched as direct `mocassin-sim --job` invocations.
- **Narrow solver changes required by the CLI**: prefix-capable `MmcFileStateSink`; an additive
  extension-completion resume option for MMC `.mcs` documents; and additive MMC progress/error statistics views
  if needed by the CLI formatter. No `.mcs` document field, version, or abort-reason vocabulary changes.
- **Tests and documentation**: the tests and normative-page updates listed in §6 and §7.

### Out of scope / deferred

- **Spec 19C ABI/host implementation**: the C ABI, loader, trust-boundary checks, `Extension` trait, host
  callback table, hook dispatch, extension panic containment, and sample cdylib are 19C's. 19D consumes them and
  does not reimplement or fork them.
- **Spec 28**: GUI run queue/monitoring, MMCFE configuration UI, import/analysis datasets, plots, lattice
  recycle, notifications, and `mmcfe.raw`/`mmcfe.eval` are deferred. 19D writes raw `mmcfe.db` only.
- **Spec 20/22**: MMCFE evaluation free-energy formulas and Python reader are deferred. 19D fixes the stored
  raw quantities (`histogram`, `log_dos`, per-alpha rows) but does not implement `F(T)`, `U(T)`, `S(T)`, SEM, or
  per-defect variants.
- **Spec 25C, spec 26, spec 27, spec 31**: no editor, parameterization, 3D, packaging, or release work.
- **Remote deploy, subagent/subprocess extension host, GUI warning UI, and a shipped reference MMCFE cdylib**:
  the production path is the built-in extension; 19C's sample cdylib exercises the ABI. No new package, report,
  event, or schema beyond the existing `mmcfe.db` contract.
- **Legacy formats and discovery**: no `mmcfelog.db`, no `-extDir` scan, no UUID matching, no `Job%05d` folder,
  no legacy instruction-string parsing for MMCFE, and no new `.msc`/state format change.
- **New dependency crates or versions**: `rusqlite` moves from a dev-dependency to a normal dependency of
  `mocassin-cli` (already workspace-pinned with `bundled`, already transitively present through `mocassin-msl`).
  No other dependency change.
- **Full `mmc_resume`/MMC state semantics redesign**: 17C validation, RNG, pool-order, sample, and goal rules
  remain; only an additive extension-owned-completion allowance and the prefix-capable MMC sink are added.

### 19C dependency and land order

19D **depends on 19C landing first**. Both branches are based on the same `main` tip; 19D implementation starts
only after the 19C design is frozen and the 19C change is merged to `main`. The 19D branch then merges current
`main` (or is rebuilt from it) before any implementation commit. 19D must not modify
`src/rust/crates/mocassin-extension/` ABI definitions owned by 19C. If 19C's frozen design differs from the exact
hook names below, the 19D design is revised before implementation rather than adding a parallel ABI; the
semantics in this note are fixed.

19D requires the 19C seam to provide:

1. A Rust `Extension` trait (object-safe) and C ABI adapter that share the same hooks:
   `initialize`, `before_cycle`, `after_cycle`, `before_block`, `after_block`, and `finalize` (required/optional
   per the ABI; a Rust built-in supplies all). Hooks run on the solver thread and may not spawn unjoined threads.
2. A host view exposing: job metadata (`job_id`, kind, `model_signature`, `temperature_k`, `seed_hash`,
   shard directory, job prefix), current MMC cycle facts (`outcome`, `delta_energy_ev`, cumulative
   `cycles`/`mcs`, `lattice_energy_ev`), logging, a finite non-negative MMC acceptance scale setter (default
   `1.0`; `0.0` means accept every non-blocked exchange without an RNG draw), a state-save request, and an
   extension-owned-completion declaration/request (`owns_completion`, `request_completion`).
3. Engine hook order: `initialize` after context/engine construction and before the first cycle;
   `before_cycle` before selection/acceptance; `after_cycle` after the cycle outcome, counters, statistics,
   and committed lattice energy are updated (including `SiteBlocked`, which the extension ignores for its own
   counts); `before_block`/`after_block` at block boundaries around checking write targets/progress/aborts.
   `after_cycle` receives the cycle outcome and delta (when evaluated). Hook errors abort the run with exit 17
   and trigger the engine's "error" state-write path; extension panics do not cross the ABI or settle in 13.
4. Registration of the built-in extension name `mmcfe`, selection by `--extension builtin:mmcfe`, config
   binding from package `extensions`/`--extension-config`, and conflict/error handling for unknown built-ins
   and malformed selection. The built-in `mmcfe` is a Rust implementation behind this seam, not a special case
   inside the MMC cycle.

## 2. MMCFE contract and algorithm

### 2.1 What MMCFE is

MMCFE is the original simulated-annealing/free-energy extension expressed as a built-in solver extension. It
replaces the original reference's `-extDir` library scan and UUID-selected `RoutineData` blob with the
structured, explicit 19C extension model. Its Metropolis decision at schedule point `alpha` is

$$
\Delta_{\mathrm{eff}} = \alpha\,(S_2-S_0)
$$

where `S_2 - S_0` is the MMC exchange energy in `kT_job` units (`ΔE / (k_B T_job)`), so

$$
T_{\mathrm{eq}} = T_{\mathrm{job}} / \alpha .
$$

Accept when `Δ_eff <= 0` without an RNG draw; otherwise accept when `exp(-Δ_eff) >= U[0,1)` using the
job's existing `UseFastExp` setting. `alpha = 0` is the infinite-temperature limit and accepts every non-fully-
blocked exchange; `alpha = 1` is the ordinary MMC Metropolis rule at the job temperature. There is no field,
time, pre-run, or KMC normalization in MMCFE or MMC. The acceptance path uses the existing MMC RNG draw order,
so the extension consumes no RNG stream of its own.

The base temperature is the job's resolved `temperature_k` from the `.msl` payload. The "temperature base" in
spec 28 is this job temperature; it is not a second MMCFE config field. The "output folder" is the resolved shard
directory; it is not configurable in the extension config.

### 2.2 Configuration JSON

The config is the JSON object from the package job's `extensions` entry with `id == "mmcfe"`, or the matching
entry from `--extension-config`, or `{}` (defaults). The parser is strict JSON with unknown fields rejected and
non-finite values rejected. Integer fields require JSON integers (not floats/strings); real fields require
finite JSON numbers. Canonical number tokens from the package are preserved; validation compares numeric values.

| Field | Type | Default | Bounds / rule |
| --- | --- | --- | --- |
| `histogramSize` | integer | `10000` | `1..=100000` |
| `histogramRange` | number (eV) | `100.0` | finite, `> 0`; half-width, so histogram is `[center - range, center + range]` |
| `alphaCount` | integer | `50` | `1..=1000`; number of alpha intervals |
| `alphaMin` | number | `0.0` | finite, `0.0 <= alphaMin < alphaMax <= 1.0` |
| `alphaMax` | number | `1.0` | finite, `alphaMin < alphaMax <= 1.0` |
| `relaxCycles` | integer | `20000000` | `1..=i64::MAX` |
| `logCycles` | integer | `100000000` | `1..=i64::MAX` |

- `alphaCurrent` is **not** an authored config field; it is runtime/checkpoint state derived from the schedule
  and stored in `mmcfe_alpha`/`mmcfe_resume`. Spec 28's "current alpha" is the live displayed value, not an
  input; accepting it as config would let a file disagree with its own schedule and resume.
- Total schema/DB size guard: `(alphaCount + 1) * histogramSize <= 10_000_000` bins. This bounds the worst-case
  raw histogram/log-DOS payload to about 160 MiB before row overhead. Invalid config, including a missing
  package config `config_json` not parsed as an object, fails extension initialization with exit 17.
- The data-contracts example `{ "alphaCount": 50, "relaxCycles": 20000000 }` is valid and uses defaults for the
  other fields.
- `alphaMin`/`alphaMax` are unitless coupling factors; the original allowed `alphaMax <= 1` and
  `alphaMax > alphaMin`. Negative `alphaMin` is rejected because the contract's range is `[0, 1]`.
- No fields are added for `variant`, defect/species, output path, temperature, or checkpoint index in 19D.

### 2.3 Alpha grid and schedule

`alphaCount` is the number of intervals, matching the original routine: the grid has `alphaCount + 1` values
`alpha_i = alphaMin + i * (alphaMax - alphaMin) / alphaCount` for `i = 0..=alphaCount`, with `i == alphaCount`
set exactly to `alphaMax` to avoid endpoint drift. The default 50 therefore produces 51 alpha points
`0, 0.02, ..., 1.0`, stored in `mmcfe_alpha` with zero-based `alpha_index`.

For each alpha point, in ascending index order:

1. **Relax phase**: run `relaxCycles` non-blocked cycles at acceptance scale `alpha_i`. After each such cycle,
   read the post-cycle `lattice_energy_ev` and accumulate sum/count for the relaxation mean.
2. **Histogram preparation**: `center = round(mean_relax_energy_ev)` using Rust `f64::round` (half away from
   zero); histogram bounds are `min = center - histogramRange`, `max = center + histogramRange`, `bin_count =
   histogramSize`, `step = (max - min) / bin_count`. The histogram starts empty; underflow/overflow are zero.
3. **Log phase**: run `logCycles` non-blocked cycles at the same `alpha_i`. After each such cycle, read the
   post-cycle `lattice_energy_ev`. If `E < min`, increment `underflow`; else let
   `b = floor((E - min) / step)`. If `b >= bin_count`, increment `overflow`; else increment bin `b`.
   (The exact upper edge `max` is overflow.) Also increment log `cycles`, and on `Accepted` increment log
   `accepted`.
4. **Finalize the alpha row**: write/update `mmcfe_alpha` for `(run_id, alpha_index)` with the counts, bounds,
   `bin_count`, MessagePack `histogram` (`u64[]` of length `bin_count`), MessagePack `log_dos` (`f64[]` of
   length `bin_count`), `underflow`, `overflow`, and `updated_utc`. Then advance to the next alpha.

`log_dos` is the per-alpha deconvolved log density-of-states estimator:

$$
\mathrm{log\_dos}[b] =
\begin{cases}
\ln(\mathrm{histogram}[b]) + \alpha_i\,\dfrac{E_b}{k_B T_{\mathrm{job}}} & \mathrm{histogram}[b] > 0 \\
-\infty & \mathrm{histogram}[b] = 0
\end{cases}
\qquad E_b = \mathrm{min} + b\,\mathrm{step}
$$

using `K_B_EV = 8.617333262e-5` eV/K (the solver's constant) and the bin's left edge, matching the original
valleau-card histogram energy convention. Consumers must treat non-finite `log_dos` bins as empty; the raw
histogram is authoritative. `underflow + overflow + Σ histogram[b] == cycles` and `accepted <= cycles` hold at
every row.

**Cycle accounting.** A cycle counted by an MMCFE phase is a completed, non-blocked MMC attempt
(`Accepted` or `Rejected`, including same-position/identical-particle no-ops that the MMC engine returns as
`Rejected`). `SiteBlocked` cycles are not counted in relax/log cycles and do not enter the histogram; they still
count in the MMC engine's global/per-particle counters and pass through the hooks. This matches the original
`CycleSimulationTillNextLogEvent` loop. `relaxCycles`/`logCycles` are phase cycle counts, not MCS counts; there
is no pre-run and no simulated time.

**Completion ownership.** An active MMCFE extension owns run completion. The MMC engine still validates the job
`target_mcsp` and computes its goal arithmetic for context/state metadata, but while `owns_completion` is set it
does not terminate on the normal MMC `target_mcs` check or the equilibrium break check. Cancellation, time
limit, rate limit, numerical/model errors, and extension errors still stop the run. Time/rate limits save a
resumable state and exit 14; cancellation saves and exits 15; extension errors save where possible and exit 17.
MMCFE rejects a non-zero job `break_tolerance` with exit 17 during initialization rather than silently ignoring
the user's break setting. MMCFE completion requests the engine to finish with `MmcAbort::Completed` (exit 0,
`.mcs` abortReason `completed`, `solver.json` exit 0, `mmcfe_runs.status = "completed"`).

Because an extension-owned completion may stop with `mcs < target_mcsp * mobile_count`, the solver gains an
**additive resume option** on the MMC adapter/source (default off): when enabled for an active extension, a
`.mcs` document with `abortReason = "completed"` and `mcs` below the derived target is classified as
`Completed` instead of rejected. All other 17C checks remain unchanged, and MMCFE-owned completion is only
accepted when the CLI has both an active MMCFE extension and a valid `mmcfe.db` run for the job. Without the
option, a normal MMC completed state below target still fails with exit 12.

### 2.4 Determinism and logging

- No extension RNG; acceptance uses the engine's existing draw rule. At `alpha == 0` the scaled delta is `0`, so
  no draw is taken. Same seed, same config, and same start state produce identical `mmcfe_runs` non-time fields,
  `mmcfe_alpha` histograms/`log_dos` bytes, and counters. Timestamps (`started_utc`, `completed_utc`,
  `updated_utc`) differ, like `solver.json.createdUtc`.
- Logging goes through structured `tracing` via the host log callback:
  - `info` at open/fresh/resume, each alpha start and completion, histogram preparation (center/range),
    schedule completion, cancellation/limit, and extension errors; fields include `extension = "mmcfe"`,
    `job_id`, `model_signature`, `alpha_index`, `alpha`, `phase`, `cycles`, `accepted`, `mean_energy_ev`,
    `bin_count`, `eta_s`, and status where applicable.
  - `debug` at block checkpoints/phase progress; no per-cycle tracing in the hot path.
  - ETA is computed from completed schedule cycles and elapsed wall time with finite/positive guards; it is
    `n/a` in human lines when unavailable.
- Human stdout remains the 18C `<STATISTICS_DUMP>`; MMCFE progress lines are structured logs on stderr/log file.
  `sim.progress` events continue to use the existing MMC `mcs`/`target`/`rate` fields; no `events-v1` schema,
  `solver.json` field, or event name is added.

### 2.5 Loading, selection, and built-in versus cdylib

- **Built-in production path.** The MMCFE implementation is a Rust built-in extension registered with the 19C
  bridge under the name `mmcfe`; it lives in the CLI-side `mmcfe` module (which owns the SQLite database and
  shard path) and implements the 19C `Extension` trait. It is not a native download or a separately shipped
  library. A reference MMCFE cdylib is not shipped in 19D; 19C's sample cdylib covers the C ABI. The archived
  `libmmcfe.mocext.so` path and `RoutineData` UUID are reference-build history only.
- **Explicit selection.** A package's `extensions` list is **configuration only**. It never causes loading of a
  built-in or native library. Selecting MMCFE requires `--extension builtin:mmcfe` (the explicit 19C built-in
  selector; `builtin:` is not a filesystem path). Selecting a native extension requires `--extension <path>`
  and 19C's regular-file/platform-suffix/traversal/world-writable checks. `--no-extensions` conflicts with
  `--extension` and `--extension-config` (clap conflict, exit 10) and guarantees a pure run. Unknown
  `builtin:<name>` selectors are invalid arguments (exit 10); malformed/native load/ABI errors follow 19C and
  are extension errors (exit 17).
- **Config binding.** For the explicitly loaded extension named `mmcfe`, config precedence is:
  1. `--extension-config <json>` map entry under key `"mmcfe"` if the flag is supplied;
  2. otherwise the package job `extensions` entry with `id == "mmcfe"` (`config_json`);
  3. otherwise `{}` defaults.
  `--extension-config` is a bounded UTF-8 JSON object mapping extension names to config objects (each value an
  object). Unknown keys not matching an explicitly loaded extension, anything other than a JSON object, the
  size cap (256 KiB), or a config value that is not an object are invalid arguments (exit 10) before the shard
  is created. A syntactically valid MMCFE config with invalid fields/ranges reaches extension `initialize` and
  exits 17. If a package entry is present but `mmcfe` was not selected, it is inert (debug/info log) and the job
  runs plain MMC. If `--no-extensions` is passed, all package extension entries are ignored.
- **Stale original-reference ideas retired.** No directory scan, no `-extDir`, no `mmcfelog.db`, no UUID lookup,
  no `RoutineData` parsing, no auto-load from package/project, no free-text `instruction` parsing for MMCFE.
  The structured `extensions` entry and explicit CLI selection replace them. The package `instruction` string
  remains preserved as legacy data but is not interpreted by 19D.

## 3. `mmcfe.db` schema and persistence

### 3.1 Contract and path

The database path is exactly `<shard-dir>/<p>-mmcfe.db`, where `<p>` is the job-id prefix from the shard
contract (ADR 0019). It is always inside the shard; no extension config path can redirect it. The legacy
`mmcfelog.db` is never read or written. The SQLite schema and PRAGMAs are exactly data-contracts §5.4 and the
generated `mmcfe-v1` schema; no new table, column, index, or manifest entry is added:

```sql
PRAGMA journal_mode = DELETE;
PRAGMA foreign_keys = ON;

CREATE TABLE schema_info (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL
);
-- rows: ('format_version','1'), ('app_version','x.y.z'), ('generator','mocassin-sim x.y.z')

CREATE TABLE mmcfe_runs (
    run_id          INTEGER PRIMARY KEY,
    job_id          INTEGER NOT NULL,
    variant         TEXT NOT NULL DEFAULT 'total',
    alpha_count     INTEGER NOT NULL,
    alpha_min       REAL NOT NULL,
    alpha_max       REAL NOT NULL,
    cycles_per_alpha INTEGER NOT NULL,
    relax_cycles    INTEGER NOT NULL,
    seed_hash       TEXT NOT NULL,
    status          TEXT NOT NULL CHECK (status IN ('running','completed','failed','cancelled')),
    started_utc     TEXT NOT NULL,
    completed_utc   TEXT,
    error_message   TEXT,
    UNIQUE (job_id, variant)
);

CREATE TABLE mmcfe_alpha (
    run_id          INTEGER NOT NULL REFERENCES mmcfe_runs(run_id),
    alpha_index     INTEGER NOT NULL,
    alpha           REAL NOT NULL,
    cycles          INTEGER NOT NULL,
    accepted        INTEGER NOT NULL,
    energy_min_ev   REAL NOT NULL,
    energy_max_ev   REAL NOT NULL,
    bin_count       INTEGER NOT NULL,
    histogram       BLOB NOT NULL,
    log_dos         BLOB NOT NULL,
    underflow       INTEGER NOT NULL,
    overflow        INTEGER NOT NULL,
    updated_utc     TEXT NOT NULL,
    PRIMARY KEY (run_id, alpha_index)
);

CREATE TABLE mmcfe_resume (
    run_id          INTEGER PRIMARY KEY REFERENCES mmcfe_runs(run_id),
    state           BLOB NOT NULL,
    state_sha256    TEXT NOT NULL,
    updated_utc     TEXT NOT NULL
);
```

- `schema_info` contains exactly the three contract rows; `format_version` is written as `"1"` and validated
  by a reader. Only major version 1 is accepted (ADR 0013's current/previous window has no older major yet); a
  newer/unknown version is rejected with an actionable error, exit 12. `schema_info` keys must be the exact
  contract keys; missing/extra keys fail validation.
- `mmcfe_runs` has one row per `(job_id, variant)`. 19D writes `variant = "total"`, `job_id` = package job id,
  `alpha_count`/`alpha_min`/`alpha_max` = config values, `cycles_per_alpha` = `logCycles`, `relax_cycles` =
  `relaxCycles`, `seed_hash` = lowercase SHA-256 of the effective job seed (the same hash as `solver.json` and
  `.mcs`), and `status` from the state machine below. `started_utc` is written once on first creation;
  `completed_utc` is set on any terminal state; `error_message` is non-null only for failed/limit-aborted runs.
- `mmcfe_alpha` rows are zero-based in `alpha_index`; completed and current partial log phases are upserted.
  `cycles` is the log-phase non-blocked cycle count, `accepted` its accepted count, `energy_min_ev`/`energy_max_ev`
  the histogram bounds, `bin_count` = `histogramSize`; `histogram` and `log_dos` are MessagePack arrays
  (`Vec<u64>` and `Vec<f64>`) of exactly `bin_count` elements, encoded with `rmp_serde` (no compression).
  `bin_count`, both blob lengths, and the histogram/cycles sum are validated on every read.
- `mmcfe_resume` has at most one solver-owned resume payload per run. It is **not** a `.mcs` file and does not
  store the lattice, RNG, or particle counters; those remain in `.mcs`. It stores the MMCFE schedule/phase state
  needed to continue the extension against the matching `.mcs` checkpoint. `state_sha256` is lowercase SHA-256
  of the exact `state` bytes. `updated_utc` records the checkpoint commit.

### 3.2 Resume payload semantics

`mmcfe_resume.state` is one versioned MessagePack map (string keys, no compression) with
`format = "mocassin.mmcfe.resume"` and `formatVersion = 1`:

```text
config:            the seven validated MmcfeConfig values (histogramSize, histogramRange,
                   alphaCount, alphaMin, alphaMax, relaxCycles, logCycles)
alphaIndex:        u32 in 0..=alphaCount
phase:             "relax" | "log"
phaseCycles:       u64 < config phase length
relaxEnergySumEv:  f64 (finite; meaningful in relax, 0 in log)
relaxSampleCount:  u64
histogramMinEv:    f64 (finite)
histogramMaxEv:    f64 (finite; max > min)
histogramBins:     [u64] of length histogramSize
underflow:         u64
overflow:          u64
logCycles:         u64 (completed log cycles in the current alpha)
logAccepted:       u64
checkpointCycles:  u64 (cumulative MMC cycles in the matching .mcs)
checkpointMcs:     u64 (cumulative MMC accepted swaps in the matching .mcs)
```

The decoder uses bounded MessagePack limits (same principles as `.mcs`: declared lengths against
`histogramSize`, finite checks, no unknown format/version, unknown keys rejected for this solver-private
payload), validates all ranges, and rejects a `state_sha256` mismatch with exit 12.
On resume, `checkpointCycles`/`checkpointMcs` must equal the `.mcs` document's `metadata.cycle_count`/
`mcs_count`, and `config` must equal the active MMCFE config. `mmcfe_alpha` rows for indices below `alphaIndex`
must be complete (`cycles == logCycles`, length/sum invariants); if the current `phase == "log"`, the row for
`alphaIndex` may be partial and must match the payload's `logCycles`/`logAccepted`/histogram/underflow/overflow.
Any disagreement is a data/model inconsistency (exit 12), never a silent reset or overwrite.

### 3.3 Creation, transactions, checkpoint ordering, and recovery

- **Creation.** If `<p>-mmcfe.db` does not exist, the extension creates a hidden temp file in the same shard
  directory, opens it, sets `PRAGMA journal_mode=DELETE` and `foreign_keys=ON`, creates the three tables and
  `schema_info`, inserts those rows in one transaction, closes, fsyncs the file, atomically renames it to
  `<p>-mmcfe.db`, and fsyncs the shard directory. A failed creation removes the temp file and never leaves a
  partial final database. If the final path already exists, it is opened only after `symlink_metadata` rejects a
  symlink (exit 16, I/O), and its schema/version/rows are validated (corruption/schema -> exit 12).
- **Opening an existing DB.** Required tables/columns and constraints are checked against the contract;
  `PRAGMA foreign_keys=ON` and `journal_mode=DELETE` are set/checked; no `-wal`/`-shm` sidecars are left. The
  database must belong to the current `job_id` (any foreign run row -> exit 12). One DB belongs to one job
  prefix; no other job in the shard uses it.
- **Run transitions.** A fresh run inserts `mmcfe_runs` with `status='running'`, `started_utc`, null
  `completed_utc`/`error_message`, and no resume/alpha rows. A resume reopens the matching row: config and seed
  hash must match; status may be `running`, `cancelled`, or `failed` (limit/error checkpoint); it is updated to
  `running` and `completed_utc`/`error_message` cleared in the first checkpoint transaction (or on resume start
  for a no-state log). Terminal transitions are `completed` (schedule done, exit 0), `cancelled` (signal, exit
  15), and `failed` (extension/internal/model/I/O error or time/rate limit abort; exit 14/15/16/17/12/13 as
  applicable, with `error_message` set for 14/17/errors). Resume from a `failed` row is allowed only when the
  `.mcs` resume is classified `Run` and the reason was `timeLimit`/`rateLimit`/`error` checkpoint; a `failed`
  row with a terminal `completed` `.mcs` is a mismatch (12).
- **Checkpoint coupling.** `.mcs` remains the engine/lattice/RNG/counter state owner; `mmcfe.db` is the
  extension state owner. Every successful MMC `.mcs` write point (intermediate `running`, final
  `completed`/`cancelled`/`error`) is a checkpoint:
  1. The CLI wraps `MmcFileStateSink` and writes `.mcs` atomically from the engine snapshot.
  2. After the `.mcs` rename/fsync succeeds, the wrapper calls the MMCFE runtime to commit one SQLite
     transaction containing: any pending `mmcfe_alpha` upserts, the `mmcfe_resume` upsert (unless
     `--no-state`/`NoSaving`), and the `mmcfe_runs` status/terminal update for that write point.
  3. The extension also requests a state save at each completed alpha (and at schedule completion) so alpha
     rows are durable at alpha boundaries; when latency matters, checkpoints at normal `writeOutCount` block
     targets also capture mid-alpha progress and a partial alpha row.
  A crash between the two stores can therefore leave `.mcs` and `mmcfe.db` one checkpoint apart. Resume is
  **fail closed**: the payload's `checkpointCycles`/`checkpointMcs` must equal `.mcs` exactly; otherwise the CLI
  exits 12 with an actionable diagnostic and does not overwrite either file. There is no automatic rollback or
  deletion across files. This is the accepted cross-file atomicity boundary; SQLite itself remains transactional
  and no WAL is used. A transaction failure exits 16/17 as appropriate and leaves the prior DB state intact;
  `.mcs` already written remains a valid state file (paired mismatch is reported on the next attempt).
- **`--no-state`/`NoSaving`.** These disable `.mcs` read/write and `mmcfe_resume` checkpointing. MMCFE still
  validates config and writes its log: `mmcfe_runs` and `mmcfe_alpha` rows (at alpha completions and terminal
  update) are committed, but no `mmcfe_resume` row is created. A `--no-state` MMCFE run requires that
  `<p>-mmcfe.db` does not already contain a run for `(job_id, "total")`; if it does, exit 12 before modifying it
  (no truncation/deletion). It never resumes; a completed/partial DB is not read for scheduling.
- **Concurrency/ownership.** One solver process owns one job prefix in one shard (ADR 0019; no lock file in v1).
  `mmcfe.db` is opened with a bounded busy timeout; a locking failure is an I/O error (exit 16). No writes occur
  outside the shard; `<p>-mmcfe.db` is rejected as a redirect target (already reserved by 19A) and a symlinked
  path is rejected. The solver never deletes or truncates the DB; cleanup is `mocassin clean` in a later
  specification. Size is bounded by config validation and the bin budget; no automatic pruning.
- **`rusqlite` justification.** `rusqlite` 0.41.1 with `bundled` is already the workspace SQLite dependency and
  is already compiled for `.msl` reading; 19D adds only a normal dependency edge from `mocassin-cli` (currently
  dev-dependency) for `mmcfe.db`. No new crate or version enters `Cargo.lock`; the dependency-policy gate is
  satisfied by moving an existing workspace pin and recording the `mmcfe.db` use in the merge scope. No ADR is
  needed because architecture already names `rusqlite` for `.msl` and `mmcfe.db`.

## 4. CLI MMC run/resume path

### 4.1 Run path wiring

- `run::execute` and `run::validate_only` stop rejecting `job.kind == SimulationKind::Mmc`. The KMC rejection in
  `run.rs` and the 19A `mmc_job_run_exits_10...` guard are removed. `dry_run` already handles both kinds and
  remains write-free; `reject_unsupported` keeps only the 19C-owned extension/selection checks (not MMCFE).
- Resolve the shard with the same 19A formula and `--io`/`--io-root` rules, create it once, open prefixed
  `<p>-stdout.log`/`<p>-stderr.log` append streams, install the same `SignalGuard`, free-space warning, and log
  writer/event writer. The `job loaded` log uses `kind = "mmc"`; no KMC-only fields are emitted as active.
- State source/resume:
  - `--no-state`: skip reading `.mcs`, set `NO_SAVING` in the in-memory job flags, run fresh; no `<p>-run.mcs`
    is written; `solver.json.state` is `{run: null, prerun: null}`; a previous completed state is not resumed.
  - Otherwise use `FileStateSource::with_prefix(directory, prefix)`. For MMC, only `<p>-run.mcs` is a resume
    candidate: never `<p>-prerun.mcs`, and never a `.bak` sidecar. `load_mmc(&job)` is called; its
    `NoMmcStateFile` means fresh, while probe/read/decode/binding/phase errors fail with their mapped exit code
    (16 I/O, 12 model/data, 13 RNG invariant). A corrupt or mismatched `<p>-run.mcs` never falls back.
  - Record `state.run = "<p>-run.mcs"` as soon as a resume file is selected (including completed/equilibrium) and
    when a write succeeds; `state.prerun` is always null for MMC.
  - `LoadedMmcResume` supplies `ContextOptions.resume` and `MmcOptions.resume`; context initialization returns
    `InitOutcome::AlreadyCompleted` for a completed state (exit 18, no state write, no new dump) or
    `InitOutcome::Ready` for a continuing state. `MmcResumePhase::Equilibrium` ends with `EquilibriumReached`
    (exit 0, reason `"equilibrium"`) without a new write; run/aborted states continue with restored cumulative
    wall time/goals/counters/energy samples. The additive extension-completion allowance (§2.3) is passed only
    when MMCFE is active and its DB matches; otherwise default 17C behavior applies.
  - `--seed` replaces the job seed through `load_job_with_seed` exactly as KMC; the effective seed hash appears
    in `.mcs`, `solver.json`, and `mmcfe.db.seed_hash`. `--threads` above 1 and `--jump-log-max-ev` are accepted
    and logged as no-ops for MMC (the trajectory is single-threaded, MMC has no jump histograms).
- Engine construction and run: `MmcOptions::default()` (with `resume` from the loaded state) and `MmcEngine::new`;
  a fresh engine uses the 17B goal/sample/break settings from the `.mcs` job payload. The CLI wraps
  `MmcFileStateSink::with_prefix(&shard.directory, &shard.prefix)` in a recording sink for `state.run` and
  optional MMCFE checkpointing. `MmcEngine::run` is passed the `SignalGuard` cancel flag, an `MmcProgressSink`
  implementation, the sink, and `SystemClock`. On `Ok(summary)`, write the final dump and `solver.json` with the
  summary exit code/reason; on `Err(error)`, write the error dump (if the CLI formatter supports it), log, and
  write `solver.json` with its exit code and error message.
- No pre-run, no `prerun.mcs`, no simulated time, no KMC trackers or jump statistics, no KMC normalization/time
  progress: MMC uses only `MmcEngine` and its 17B/18A/18C contracts. MMC `simulatedTimeS` is always `0.0` in
  `solver.json` and `.mcs` `metadata`.

### 4.2 Statistics, logs, events, and solver.json

- **Human dump.** Final MMC dumps use the existing 18C `StatisticsDump::from_mmc` (KMC-only derived transport
  lines `n/a`, numeric completion ETA, per-particle counters, `Final => Summary` with `ERR_CODE`,
  `ABORT_REASON`, `STATE_RUN`/`STATE_PRERUN`, `WALL_TIME_S`, `SIMULATED_TIME_S=n/a`). For ~1 %/`SIGUSR1`
  progress dumps and MMC errors, 19D adds additive `StatisticsDump::from_mmc_progress`/`from_mmc_error`
  constructors next to `from_mmc` with the same `n/a` rule, no KMC-only values, and no new labels/order changes;
  the MMC engine's `MmcProgressSink` receives the borrowed context/statistics at block boundaries via an
  additive default method or a CLI-owned shared snapshot so the dump has full per-particle blocks without
  exposing solver internals. A completed/equilibrium resume (`InitOutcome::AlreadyCompleted`) emits no new dump,
  matching 18C; an engine-level `AlreadyCompleted`/`EquilibriumReached` summary emits its final dump.
- **Progress events.** `sim.started` is emitted before context init as today. At the MMC block cadence (~1 % of
  the target MCSP span) `sim.progress` carries `mcs`, `target` (the MMC target MCS), and `rate` (the finite MMC
  MCS/s wall rate); `--log-format json` emits JSON Lines on stderr only; human mode emits no events. `sim.finished`
  carries exit code, abort reason, wall time, and the documented optional `state` (`completed`,
  `alreadyCompleted`, `cancelled`, `failed`). No new event name or field is added.
- **`solver.json`.** The existing contract is unchanged: `jobId`, `exitCode`, `abortReason` (MMC vocabulary:
  `completed`, `equilibrium`, `timeLimit`, `rateLimit`, `cancelled`, `error`), `wallTimeS`, `simulatedTimeS`
  (`0.0`), `state` (prefixed `run`/null `prerun`), `seedHash`, optional `counters` (cycles/mcs/success/rejected/
  blocked summed from per-particle counters), optional `error`, `createdUtc`. No MMCFE-specific fields are added.
  It is written atomically on completion/failure once the shard exists, including extension errors after setup.
- **Signals.** `SIGINT`/`SIGTERM` set the cancel flag; the MMC block loop finishes the current block, writes
  `<p>-run.mcs` (unless `--no-state`/`NoSaving`) with abort reason `cancelled`, flushes logs, writes
  `solver.json` exit 15, emits the final cancelled dump/event, and exits 15; a second signal exits 15
  immediately without the final summary. Unix `SIGUSR1` requests a statistics dump without stopping. Signal
  behavior matches 19A; MMCFE marks `mmcfe_runs.status = "cancelled"`, commits the checkpoint, and resumes on
  the next invocation.

### 4.3 Validation, dry run, and exit codes

- `--validate-only` for MMC validates package/job and phase-0/1 context input/resume binding without creating the
  shard or DB and without initializing extensions. With `!no_state` and `--io`/`--io-root` it reads the prefixed
  `<p>-run.mcs` via `FileStateSource::load_mmc` (extension-completion allowance only when MMCFE will be active)
  and reports `validation: already-completed` for a completed state or `validation: ok`; no state returns
  `validation: ok`; a corrupt/mismatched state returns its exit code. It does not run engine-only resume checks
  or later context phases, so it is not a full pre-flight; it does not open `mmcfe.db` or validate MMCFE schedule
  matching. Without an I/O location it validates fresh MMC input only.
- `--dry-run` stays write-free: loads/validates package/job (MMC included), prints the existing summary with
  `kind=mmc`, creates no shard/log/state/DB, and does not initialize extensions or validate MMCFE config.
- **Exit codes for MMC/MMCFE** (unchanged canonical table):

| Exit | MMC/MMCFE source |
| ---: | --- |
| 0 | Completed schedule/MMC target, or `equilibrium` resume/abort |
| 10 | CLI parse/invalid args (bad job id, io/io_root, redirect, `builtin:` selector, malformed/unknown `--extension-config`, batch extension option) |
| 11 | Package/schema error while opening `.msl` |
| 12 | Model/data inconsistency: context/energy/model error, `.mcs` binding/corruption/phase/goal mismatch, corrupt/mismatched `mmcfe.db`, schedule/config/seed mismatch, missing paired state/DB, completed-below-target without active MMCFE, `--no-state` with an existing DB run |
| 13 | Numerical/internal invariant, caught solver panic, RNG state invariant |
| 14 | `timeLimit`/`rateLimit` abort (saves resumable state when saving is enabled; MMCFE status `failed`) |
| 15 | Cancellation by signal (saves state unless no-state; MMCFE status `cancelled`) |
| 16 | I/O failure: package read, shard/log/state/DB open/write/symlink, SQLite locking/transaction |
| 17 | Extension error: MMCFE config invalid, MMCFE with nonzero break tolerance, 19C loader/ABI/selection errors, hook error/panic, extension failure (state saved when possible; MMCFE status `failed`) |
| 18 | Component completed state already present (MMC `<p>-run.mcs` completed with matching MMCFE DB when active) |

## 5. Interaction with 19C, 19B, and HPC

- **19C** owns the extension ABI, loader, host, trait, hook dispatch, and extension-error/panic containment.
  19D implements the built-in `mmcfe` against that seam; the required hook capabilities and exact sequencing
  are in §1. `mocassin-cli` adds `mocassin-extension` as a normal dependency if not already present through
  the seam; `mocassin-solver` consumes the trait/host from `mocassin-extension` as 19C defines. 19D does not
  define a second C ABI or loader. `--extension`, `--extension-config`, `--no-extensions`, `--dry-run`/
  `--validate-only` extension interaction, and `builtin:`/path validation follow the frozen 19C surface; the
  MMCFE-specific selection/config/error semantics in this note are the requirements on that surface.
- **19B batch.** `batch` already spawns `mocassin-sim --job` children with `--io-root`, `--stdout
  <p>-stdout.log`, `--log-file <p>-stderr.log`, and shared options. It now runs MMC jobs because children accept
  them; per-job MMC state/statistics/exit 18/15/14/17/12 propagate through the existing tally/normalization.
  `batch` continues to reject `--extension`/`--extension-config` with exit 10 before creating shards (spec-19
  §1/§4), and forwards `--no-extensions` to children. Because package extension entries never auto-load, a
  batch-run MMC job with an `mmcfe` package config runs plain MMC; MMCFE is not orchestrated by `batch`.
- **HPC.** `tools/hpc/` scripts remain thin wrappers invoking `mocassin-sim --job`/`--io-root`; no new
  extension option is added, and `mpi-run.py`'s `--` allow-list remains the spec-19 list (it rejects
  `--extension`/`--extension-config` and accepts `--no-extensions`). MMC jobs work through the wrappers as
  plain MMC. Users who want MMCFE on a scheduler invoke `mocassin-sim --job ... --extension builtin:mmcfe`
  directly in their site script; no wrapper creates or forwards extension selection.

## 6. Tests

All new tests are named; the `#` suffix is a guard-removal or regression test that fails without the new guard.
Existing tests changed because the old 19A guard is removed are marked `[changed]`.

### Solver crate

- `src/rust/crates/mocassin-solver/tests/state_prefixed_names.rs`:
  - `prefixed_mmc_sink_writes_prefixed_run_file`
  - `prefixed_mmc_source_loads_prefixed_run_without_prerun_fallback`
  - `prefixed_mmc_sink_rejects_a_symlinked_state_file` (`#`)
- New `src/rust/crates/mocassin-solver/tests/mmc_resume_extension.rs`:
  - `completed_mmc_state_below_target_is_rejected_without_the_extension_option` (`#`)
  - `completed_mmc_state_below_target_is_accepted_with_the_extension_option`
  - `extension_completion_option_does_not_accept_a_bad_binding_or_non_completed_reason`
- Additive statistics tests (if `from_mmc_progress`/`from_mmc_error` are added) in
  `src/rust/crates/mocassin-solver/tests/statistics_dump.rs`:
  - `mmc_progress_and_error_dumps_use_na_for_transport_and_keep_final_fields`
  - `mmc_final_dump_keeps_numeric_eta_and_final_summary` (existing behavior pinned)

### CLI unit tests (`--lib`, new `src/rust/crates/mocassin-cli/src/mmcfe/*` modules)

- `config.rs`: `mmcfe_config_defaults_match_contract`,
  `mmcfe_config_accepts_the_data_contract_example`,
  `mmcfe_config_rejects_unknown_fields_wrong_types_nonfinite_and_out_of_range`,
  `mmcfe_config_enforces_the_bin_budget`.
- `schedule.rs`: `alpha_grid_has_alpha_count_plus_one_points_and_exact_max`,
  `relax_mean_rounds_and_centers_the_histogram`,
  `log_phase_bins_underflow_overflow_and_computes_log_dos`,
  `site_blocked_cycles_do_not_advance_mmcfe_phases`,
  `schedule_completion_requests_engine_completion`.
- `resume.rs`: `mmcfe_resume_payload_round_trips_and_hashes_exact_bytes`,
  `mmcfe_resume_rejects_bad_format_version_lengths_bounds_and_hash`,
  `mmcfe_resume_rejects_config_and_checkpoint_mismatch`.
- `db.rs` (temp-directory files + `rusqlite`):
  - `mmcfe_db_creation_matches_the_contract_schema_and_schema_info` (`#`)
  - `mmcfe_db_rejects_future_version_missing_tables_and_unknown_columns` (`#`)
  - `mmcfe_db_round_trips_run_alpha_rows_histogram_log_dos_and_resume` (`#`)
  - `mmcfe_db_transaction_rolls_back_alpha_and_resume_on_failure` (`#`)
  - `mmcfe_db_rejects_wrong_job_id_invalid_status_bad_blob_lengths_and_hash_mismatch`
  - `mmcfe_db_rejects_a_symlinked_database_path` (`#`)
  - `mmcfe_db_creation_leaves_no_temp_or_partial_file_on_failure`

### CLI integration tests

- Change `src/rust/crates/mocassin-cli/tests/run.rs` `[changed]`: replace
  `mmc_job_run_exits_10_but_dry_run_and_validate_only_are_allowed` with
  `mmc_job_dry_run_and_validate_only_are_write_free` (keep the dry/validate checks); MMC run tests move to
  `mmc_run.rs`.
- New `src/rust/crates/mocassin-cli/tests/mmc_run.rs`:
  - `mmc_run_writes_prefixed_run_state_logs_and_solver_json_without_kmc_fields`
  - `mmc_run_has_zero_simulated_time_and_no_prerun_state` (`#`)
  - `mmc_run_resumes_from_a_prefixed_run_state_and_continues` (`#`)
  - `mmc_completed_prefixed_rerun_exits_18_without_rewriting_state`
  - `mmc_equilibrium_state_exits_0_with_equilibrium_reason`
  - `mmc_no_state_ignores_completed_run_state_and_writes_no_mcs`
  - `mmc_seed_override_is_recorded_in_solver_json_and_state`
  - `mmc_validate_only_checks_prefixed_resume_and_writes_nothing`
  - `mmc_time_limit_exits_14_and_saves_resumable_state`
  - `mmc_jump_log_and_threads_are_accepted_no_ops`
  - `mmc_stdout_dump_has_na_transport_numeric_eta_and_final_summary`
  - `mmc_json_events_and_logs_carry_job_model_kind_and_mcs_fields`
  - `mmc_shard_and_redirect_names_reject_traversal_and_reserved_mmcfe_db`
- New `src/rust/crates/mocassin-cli/tests/mmcfe.rs` (uses a `support::mmc_package` helper that tunes job 2's
  target/settings/extensions in a temporary package copy):
  - `mmcfe_builtin_runs_schedule_and_writes_prefixed_database` (`#`)
  - `mmcfe_database_matches_contract_shape_and_row_semantics` (`#`) — schema, `schema_info`, run row, alpha
    rows/count/order, bin counts, histogram sum, `log_dos` formula, resume hash, no `mmcfelog.db`.
  - `mmcfe_package_config_is_inert_without_explicit_selection`
  - `mmcfe_package_config_is_used_and_cli_extension_config_overrides_it`
  - `mmcfe_no_extensions_conflicts_and_runs_pure_mmc`
  - `mmcfe_invalid_config_exits_17_with_solver_json_and_no_db` (`#`)
  - `mmcfe_runtime_failure_exits_17_saves_error_state_and_marks_run_failed` (`#`, uses a debug-only injected
    failure hook)
  - `mmcfe_resume_continues_mid_schedule_and_mid_alpha` (`#`) — cancel or limit abort, then rerun; alpha rows
    are not duplicated and final schedule matches.
  - `mmcfe_completed_rerun_exits_18_and_requires_matching_completed_db` (`#`)
  - `mmcfe_corrupt_or_mismatched_db_and_missing_pair_state_exit_12` (`#`)
  - `mmcfe_no_state_logs_without_resume_and_rejects_an_existing_db_run`
  - `mmcfe_same_seed_produces_identical_alpha_rows_and_log_dos`
  - `mmcfe_rejects_nonzero_break_tolerance_with_exit_17`
  - `mmcfe_logs_contain_alpha_phase_progress_and_eta`
  - `mmcfe_writes_nothing_outside_the_shard_and_never_legacy_mmcfelog_db` (`#`)
- Change `src/rust/crates/mocassin-cli/tests/exit_codes.rs` `[changed]`:
  - remove MMC and extension path from `exit_10_bad_arguments_unknown_job_mmc_extension_and_traversal`;
  - replace `exit_17_is_not_emitted_and_05_is_batch_partial_success` with
    `exit_17_extension_error_and_05_is_batch_partial_success` (`#`).
- Change `src/rust/crates/mocassin-cli/tests/signals.rs`:
  - `mmc_sigterm_finishes_block_writes_prefixed_state_and_exits_15` (`#`)
  - `mmc_sigusr1_dumps_mmc_statistics_without_stopping`
- Change `src/rust/crates/mocassin-cli/tests/batch.rs`:
  - `batch_runs_an_mmc_job_without_extensions_and_preserves_exit_codes` (`#`)
  - `batch_still_rejects_extension_selection_before_creating_shards`
- Change `src/rust/crates/mocassin-cli/tests/hpc_scripts.rs` and `tools/tests/test_hpc_scripts.py`:
  - `mpi_run_allow_list_keeps_extension_selection_rejected_and_no_extensions_allowed` (existing policy pinned
    against 19C/19D)
- Change `src/rust/crates/mocassin-cli/tests/cli.rs` `[changed]`:
  - extension-selection usage/conflict expectations updated for 19C's surface (coordinate with 19C; 19D adds
    `builtin:mmcfe` acceptance and unknown-builtin exit 10).
- Contract docs links/tests: `./tools/verify.sh docs --require`; schema assertions against
  `contracts/generated/schema/mmcfe-v1.schema.json` are in `mmcfe.rs`/`db.rs` (no manifest change).

### Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --lib
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test mmc_run
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test mmcfe
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test exit_codes
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test cli
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test signals
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test batch
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test hpc_scripts
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_prefixed_names
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_resume_extension
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test statistics_dump
./tools/verify.sh docs --require
```

The final freeze still runs `./tools/verify.sh all --require` once after merging current `main`; it is not run
during red/green iteration.

## 7. Non-goals, risks, and documentation update

### Non-goals

- No 19C ABI/loader/host implementation beyond consuming its contract; no subprocess extension host, no GUI
  extension warning, no remote deploy.
- No spec 28 UI/analysis/plots, no `mmcfe.raw`/`mmcfe.eval`, no spec 20/22 readers, no 25C/26/27/31 changes.
- No legacy format support: no `mmcfelog.db`, no `Job%05d`, no `.mocprj`, no original `RoutineData`/UUID scan.
- No new `.mcs` field/version, no abort-reason addition, no `solver.json` field, no event name/schema version,
  no package/schema beyond the existing `mmcfe.db` contract, no new dependency crate/version.
- No MMCFE orchestration in `batch` or HPC wrappers; no automatic cleanup/size pruning; no lock file.
- No reference MMCFE cdylib shipped in 19D (built-in only; 19C sample cdylib covers the ABI).

### Risks and mitigations

| Risk | Owner | Mitigation |
| --- | --- | --- |
| 19C hook/ABI contract differs from the capabilities MMCFE needs (acceptance scale, extension completion, host energy/time, output path, hook order) | Lead/builder (19C + 19D) | 19C lands first; its design must include §1's capabilities; 19D design is revised before implementation if names/order differ; no parallel ABI. |
| Stale original reference (directory scan, UUID, `mmcfelog.db`, `libmmcfe.mocext.so`, instruction string) reappears | 19D builder | Explicit selection only; retire/mention in docs; tests assert no legacy DB/scan authority; `--no-extensions` pure test. |
| `mmcfe.db` schema drift from data-contracts/manifest | 19D builder | Exact DDL + schema assertions against `mmcfe-v1` contract; schema_info version check; no manifest edits. |
| Cross-file `.mcs`/`mmcfe.db` partial crash state or resume mismatch | 19D builder | Single checkpoint order, transactional SQLite update, counters/config/hash match validation, fail-closed exit 12, never auto-merge/delete; resume tests for mid-schedule/alpha and corruption. |
| Determinism drift (extra RNG, hist rounding, `alpha=0` draw) | 19D builder | No extension RNG; alpha scale only; same-seed test over alpha rows/log_dos; document acceptance draw rule. |
| Alpha/default cycle tuning makes tests explode | 19D builder | Tests build tuned temporary package copies with small `alphaCount`/`relaxCycles`/`logCycles`; defaults stay original-compatible and documented. |
| SQLite atomicity/locking/path safety | 19D builder | Temp+rename creation, DELETE journal/foreign keys, bounded busy timeout, single process per job contract, symlink rejection, shard-only path, reserved redirect name; no `-wal`/`-shm` left. |
| Large histograms or databases fill the shard | 19D builder | Bin budget/config caps, free-space warning, no silent deletion; cleanup via `mocassin clean` (later). |
| Extension completion below normal MMC target conflicts with 17C validation | 19D builder | Additive resume option enabled only for active MMCFE with matching DB; default 17C rejection unchanged; explicit tests both ways. |
| Batch/HPC users expect MMCFE through wrappers | 19D builder | Documented: batch rejects extension selection; wrappers expose no extension option; direct single-job invocation works; tests pin allow-list/rejection. |
| `--no-state` with MMCFE produces a non-resumable DB or collides with existing DB | 19D builder | Explicit no-resume log behavior; existing run row fails 12 before modification; tested. |

### Normative/documentation updates in this change

`spec-19` (status/CLI MMC path, extension selection/MMCFE contract, batch/HPC, acceptance/test strategy),
`spec-17` (status/CLI wiring), `spec-18` (status/MMC output), `spec-28` is not changed (deferred), `README.md`/
`AGENTS.md` current-state status, `dev/docs/specifications/README.md` status, `dev/docs/specifications/
quality-strategy.md` sharded-folder contract line, `docs/reference/cli.md` (MMC run/resume/extension flags,
`mmcfe.db`, batch/HPC notes), `dev/docs/development/solver-architecture.md` (CLI `mmcfe` module and SQLite
ownership rule), and code doc comments that currently say the CLI MMC path is 19D. No ADR, manifest, generated
contract, or schema change is needed.

### Expected paths touched

- `src/rust/crates/mocassin-cli/Cargo.toml` (`rusqlite` normal dependency; `sha2`/`rmp-serde` only if not
  already available through existing dependencies/workspace; prefer existing `mocassin-rng` seed hash).
- `src/rust/crates/mocassin-cli/src/{cli,run,statistics,main}.rs`, new `src/rust/crates/mocassin-cli/src/mmcfe/
  {mod,config,schedule,resume,db,extension}.rs`.
- `src/rust/crates/mocassin-solver/src/state/file_sink.rs`, `src/rust/crates/mocassin-solver/src/state/source.rs`
  (or `resume.rs` option), `src/rust/crates/mocassin-solver/src/mmc/{sink,run,engine,error}.rs` additive hooks/
  extension error path, and `src/rust/crates/mocassin-solver/src/statistics/format.rs` additive MMC progress/error
  views (minimal; no format schema change).
- New/modified tests listed in §6; `tools/tests/test_hpc_scripts.py` if a policy pin is added.
- Documentation pages listed above.

## 8. Open questions for the design reviewer

1. Confirm that the 19C design exposes the §1 hook capabilities (`before_cycle`/`after_cycle` with energy and
   outcome, acceptance-scale setter, `owns_completion`/completion request, `builtin:mmcfe`, extension name-keyed
   `--extension-config`, output shard path/prefix). If 19C uses different names, 19D will map to 19C's frozen
   names without changing the semantics above.
2. Confirm the choice that MMCFE owns completion and therefore stops below the job's MMC target, with the
   additive extension-completion resume allowance in 17C, rather than requiring users to size `target_mcsp` to
   the schedule. This is the main scientific/contract interaction in the slice.
3. Confirm the MMCFE config bounds and defaults (`alphaCount` intervals with `alphaCount+1` rows, `log_dos`
   left-edge formula with `-inf` for empty bins, nonzero `break_tolerance` rejected with exit 17), and whether the
   original's last-100k relax-energy ring should be replaced by the sum/count mean (the design uses the exact
   mean over all relax cycles).
4. Confirm the `--no-state`/`NoSaving` MMCFE rule (log without `mmcfe_resume`, reject an existing DB run with
   exit 12) and that `batch`/HPC wrappers stay extension-free with direct single-job MMCFE as the HPC path.
5. Confirm that no MMCFE reference cdylib is shipped in 19D (built-in behind 19C's seam only) and that no
   `data-contracts.md` change beyond the existing §5.4 schema is required.
