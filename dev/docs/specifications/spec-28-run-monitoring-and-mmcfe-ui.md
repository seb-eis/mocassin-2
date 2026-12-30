# Spec 28 — Run Monitoring, Analysis UI, and MMCFE

## Purpose

Let users run simulations and understand results without leaving the application. Long HPC jobs remain
script-driven, but local runs and post-processing should be first-class.

## Scope

In scope: a run queue that launches and monitors `mocassin-sim`, live progress/statistics/charts, result collection,
analysis dashboards, the MMCFE workflow, the lattice-recycle tool, notifications, and orphan cleanup. Out of scope:
the solver CLI itself (spec-19), evaluation formulas (spec-20), plotting primitives (spec-21), the 3D renderer
(spec-27), and remote cluster orchestration.

### Original reference

- No run monitoring: the GUI built `.msl` files; simulations were launched manually or through Python/SLURM.
- The MMCFE import tool scanned `Job%05d` folders, read `mmcfelog.db`, and wrote `mmcfe.raw.db`/`mmcfe.eval.db` with
  progress/logging, optional zip, and optional folder deletion.
- A lattice-recycle tool imported a final lattice from one `.msl` as the initial lattice of another.
- Evaluation was API/script-only; there were no charts, live job status, resume/cancel UI, or notifications.

## Design

### 1. Run queue

```csharp
public sealed class RunQueueService
{
    public Task EnqueueAsync(RunRequest request, CancellationToken ct);
    public Task CancelAsync(int runId);
    public IAsyncEnumerable<RunEvent> Events { get; }
}

public sealed record RunRequest(
    string PackagePath,
    IReadOnlyList<int> JobIds,
    string OutputRoot,
    int Parallelism,
    string? SolverPath,
    bool Resume,
    string? ExtensionPath);
```

- The queue launches one `mocassin-sim` process per job, or `batch` for local runs.
- Configurable parallelism; default `min(CPU count, 4)`.
- Each run gets an output folder `Job%05d`, log files, and `solver.json`.
- Run states: queued, starting, running, completed, aborted, failed, cancelled, already-completed.
- Cancellation sends SIGINT/terminate, waits, then force-kills.
- Resume uses existing `run.mcs`/`prerun.mcs`.
- The queue survives navigation; notifications report completion/failure.
- The GUI never blocks on a run; all I/O is async.

### 2. Live monitoring

- Parse solver JSONL events from stderr:
  - `schemaVersion`, event name, job id, stage, MCS/target, rate, ETA, energy, normalization, abort reason.
  - Unknown events/fields are ignored; a future event-schema major is rejected.
- Per-job view:
  - progress bar, MCS/cycles, simulated time, rate, ETA, lattice energy, normalization factor;
  - per-particle counters and transport values;
  - stdout log tail and stderr log;
  - state-file sizes and last-save time.
- Aggregate view:
  - jobs by status, throughput, failures;
  - queue progress and estimated completion.
- Charts (LiveCharts2):
  - MCS versus wall time;
  - rate versus time;
  - lattice energy (MMC) versus MCS;
  - normalization factor (KMC) versus pre-run progress;
  - per-particle conductivity/diffusion once available.
- Charts update at a throttled rate (for example 2 Hz) and retain bounded history.
- Actions: open job folder, copy command, view `solver.json`.

### 3. Result collection

- A Collect action calls the spec-20 collector for selected or all jobs.
- It validates state files and writes the `.msr` results store; `.msl` is never modified.
- Shows collected/skipped/invalid/failed counts and a link to Problems.
- Idempotent and safe while other jobs are running (only completed folders are read).
- After collection, analysis actions are enabled.

### 4. Analysis dashboard

- Uses spec-21 analyses.
- Views:
  - **Overview** — job counts, temperatures, dopings, completion status.
  - **Transport** — Arrhenius conductivity/diffusion, mobility, activation energy, Haven ratio.
  - **Microscopy** — jump-barrier histograms, transition contributions, static flow.
  - **MMC** — energy convergence, equilibrium, free energy (MMCFE).
  - **Comparison** — overlay job sets/collections and a fit table.
- Filter bar: kind, collection, config, temperature, field, status, particle, transition.
- Charts are interactive (zoom/pan, hover values, export).
- Tables show underlying data with units and source job.
- Export chart data/plots/reports through spec-21.
- Reproducibility: the dashboard records filters and analysis version; "export report" captures them.

### 5. MMCFE workflow

**Configuration**

- Select a KMC/MMC simulation and a job template/config.
- MMCFE authored config fields: `histogramSize`, `histogramRange`, `alphaCount`, `alphaMin`, `alphaMax`,
  `relaxCycles`, `logCycles` (defaults and bounds are in spec-19 §6.1). The current alpha is live
  display/checkpoint state, not authored configuration; the base temperature is the job's `temperature_k`;
  the output folder is the resolved job shard directory.
- The configuration is stored in the job template as a structured extension config, not free text, while still
  allowing a raw instruction for advanced users. MMCFE runs explicitly selected as `--extension builtin:mmcfe`
  (package config alone does not load it).
- Validation: cycles > 0, alpha `0 <= alphaMin < alphaMax <= 1`, positive finite histogram range, histogram size,
  bin-budget and supercell size.

**Run**

- Launch through the run queue with the MMCFE extension.
- Live view: alpha step, relaxation/log progress, histogram mean/width, ETA.
- Resume from the last log entry; cancel gracefully.

**Import/analysis**

- Read the new `mmcfe.db` format, not legacy `mmcfelog.db`.
- Build `mmcfe.raw`/`mmcfe.eval` datasets (or in-memory plus SQLite) with progress.
- Plot $F(T)$, $U(T)$, $S(T)$, per-defect values, and SEM.
- Compare multiple runs/alpha schedules.
- Export CSV/JSON/plots.
- Optional zip/archive and folder cleanup are explicit confirmed actions. No automatic deletion of job folders,
  `.msr` rows, or results.

### 6. Lattice recycle tool

- Select a source job/result lattice and a target build template.
- Validate compatibility:
  - same model signature and lattice size;
  - same particle set and occupations;
  - same site definitions.
- Import the final lattice as an **initial-lattice override** for a new build:
  - `.msl` is immutable, so never patch the target package;
  - build a new package or job set whose initial lattice comes from the selected `.mcs` state;
  - record the source package/job/hash in the new package metadata and report it;
  - invalidate no existing results; the new package gets its own `.msr`.
- Preview the imported lattice (counts, charge, differences).
- Require confirmation and keep the previous package; recycle is additive.

### 7. Notifications and logs

- A notification center reports run/build completion, failures, and collection results.
- Each notification has an action (open folder, show log, retry).
- Run logs are searchable and exportable.
- Problems includes solver errors with job context.

### 8. Performance and robustness

- Monitoring 100+ concurrent jobs uses a bounded event channel and throttled UI updates.
- Log tails are virtualized and limited to the last N lines.
- Charts cap points (for example 10k) with downsampling.
- Process cleanup on app exit; orphan detection on the next start.
- No UI-thread blocking on process or I/O; use async and `Dispatcher.UIThread` only for view updates.

## Implementation status

Not implemented. Specs 19D and 20 implement the solver built-in `mmcfe` extension, the `mmcfe.db` format, and CLI
collection/evaluation, but the run queue, live monitoring, analysis dashboard, MMCFE GUI workflow, and
lattice-recycle tool are deferred. The [parity matrix](parity-matrix.md) marks the GUI MMCFE UI and lattice-recycle
entries `N` with this deferral.

## Interfaces and contracts

- `RunQueueService` accepts `RunRequest` values and emits `RunEvent` values; process launch, cancellation, resume,
  and state tracking are its responsibility.
- Solver events are read as JSON Lines with a schema major; unknown events/fields are ignored, unsupported majors
  are rejected.
- Run output follows the job-folder and `solver.json` contract of spec-19.
- Collection is idempotent and writes `.msr`, never `.msl`.
- The analysis dashboard consumes spec-21 series/fits and records filters and versions for reproducibility.
- MMCFE uses `mmcfe.db`; lattice recycle builds a new package and never mutates an existing one.
- Child processes are tracked and cleaned on exit; orphan detection is explicit.

## Acceptance criteria

- A local KMC/MMC job can be launched, monitored, cancelled, resumed, and collected into `.msr` from the GUI.
- Progress, ETA, energy, and rate update correctly from solver events.
- Aggregate status is accurate for 100+ jobs.
- Collection is idempotent and reports invalid states.
- Arrhenius, jump, and MMC dashboards render from collected results.
- MMCFE can be configured, run, resumed, imported, and plotted.
- Lattice recycle validates compatibility and builds a new package with the imported initial lattice; it never
  mutates an existing `.msl`.
- App exit cleans up child processes; orphans are detected on the next start.
- No UI freeze occurs during long runs.

## Test strategy

| Test | Assertion |
| --- | --- |
| Run queue | Enqueue, parallelism, cancel, resume |
| Event parsing | JSONL maps to state/progress |
| Monitoring | Per-job and aggregate accuracy |
| Charts | Downsampling and bounded history |
| Collection | Idempotent, invalid handling, writes `.msr` never `.msl` |
| Results binding | `.msr` with a different package signature is rejected |
| Event schema | Unknown events/fields ignored; future major rejected |
| Dashboard | Filters and series values |
| MMCFE | Configure, run, resume, import, plot |
| Recycle | Compatibility and new-package build; source `.msl` untouched |
| Notifications | Actions and state |
| Orphans | Detect and clean child processes |

The queue tests use a fake solver process at the process boundary (exit codes, signals, JSONL events), not a fake
queue service. Monitoring/chart logic is tested through observable state, not pixel assertions.

## Dependencies

- Depends on spec-26 for built packages and job folders, spec-19 for solver events/exit codes, spec-20 for
  collection/evaluation, and spec-21 for analyses.
- Uses the MMCFE `mmcfe.db` contract from [`data-contracts.md`](data-contracts.md).
- Follows [`../adr/0011-immutable-package-and-results-store.md`](../adr/0011-immutable-package-and-results-store.md)
  for immutable packages and additive recycle.
- Constrains spec-30 (run-analysis tutorial and screenshots) and spec-31 (smoke test launches a job).
- Open question: remote cluster submission is out of scope; the run queue targets local processes and scheduler
  scripts generated elsewhere.

## Risks

| Risk | Mitigation |
| --- | --- |
| Process/UI coupling | Queue service plus event channel; fake solver at the process boundary |
| Many jobs overwhelm the UI | Bounded channels, throttling, virtualization |
| MMCFE formula complexity | Shared analysis module and analytic tests |
| Package mutation on recycle | Recycle is additive: build a new package, never patch an existing `.msl` |
| Cross-platform signals | Use the solver's graceful handling; test per operating system |
| Orphaned children | Track processes and detect orphans on next start |
