# Design 17B — MMC run loop, break check, samples, statistics, and state snapshot

Status: **design-review, frozen before implementation.** This is a design-only change for
`change/17b-mmc-run-loop`, based on `main` at `ed053c9302347bda9b772116ce1699e02f921d55`. It adds no
production code, tests, or documentation beyond this note. The change declares the `design-review` extra; the
working design review is `.tmp/reviews/17b-mmc-run-loop.md`; no committed review record is created; this note is
deleted before the merge. This revision resolves the first design review's findings (§16). The 17A cycle is
already implemented; this note resolves the 17B run/instrumentation slice only.

Normative references: [spec 17](../specifications/spec-17-mmc-engine.md),
[spec 18](../specifications/spec-18-tracking-statistics-and-state-writer.md),
[spec 16](../specifications/spec-16-kmc-engine.md) (the KMC run-loop and sink pattern),
[spec 14](../specifications/spec-14-simulation-context-initialization.md),
[spec 15](../specifications/spec-15-energy-engine.md),
[spec 19](../specifications/spec-19-solver-cli-hpc-and-extensions.md) (boundary only),
[data contracts](../specifications/data-contracts.md),
[solver architecture](../development/solver-architecture.md),
[code structure](../development/code-structure.md),
[ADR 0005](../adr/0005-statistical-parity-and-rng.md),
[ADR 0012](../adr/0012-transport-and-msd-definitions.md), and
[ADR 0018](../adr/0018-rawmax-backjump-and-mcs-rate.md). The resolved owner decisions O-1–O-9 from the 17 engine
design remain binding; O-4 is the zero-sum break guard. They are restated where 17B depends on them.

## 1. Scope, baseline, and non-goals

### 1.1 17A baseline

The current tree already has:

- `mmc/{engine,error,outcome,rules,selection,mod}.rs`; `MmcEngine::new`, `run_cycle`, `context`, `goals`, and
  `selectable_count`.
- `MmcOptions` with `max_energy_samples`, `max_break_window_mcs`, and `zero_energy_floor_ev`, validated at
  construction but not yet consumed.
- `MmcGoals`, `MmcAbort`, and `MmcSummary` in `outcome.rs`, with the correct abort reasons and exit-code mapping.
  `MmcEngine::new` computes the goals. `MmcSummary` is the 17B summary shape; 17B only populates it.
- The 17A cycle's counters (`cycles`, `mcs`, and the six-field per-particle layout), the accepted delta in
  `MmcOutcome.delta_energy_ev`, and the engine-owned selection pool.
- A fail-closed rejection of a resumed MMC context, because the engine has no persisted pool, break window,
  sample series, or cumulative state.

What is still stubbed: `MmcEngine::run`, `MmcStatistics`, the break check, energy samples, progress, the MMC
state sink/snapshot, the `MmcError::StateSink` variant, and the run-loop statistics/abort/write decisions. The
17A `run_cycle` records no accepted delta, no statistics, and no break window; those are 17B additions after the
commit and counters.

### 1.2 In scope

- `MmcEngine::run` with the block loop, goals, aborts, cancellation, progress, and state-write decisions.
- `MmcStatistics`, `MmcEnergySample`, the accepted-delta sample accumulator, the acceptance rate, and the
  `MmcStatistics` dump formatter.
- `BreakCheck`, `BreakStatus`, `BreakWarnings`, the sliding accepted-delta window, the zero-energy floor, and the
  exact-zero-sum guard.
- `MmcProgress`/`MmcProgressSink`, `MmcStateSink`/`MmcStateSnapshot`/`MmcStateSinkError`.
- `MmcError::StateSink` (exit 16) and the run-loop exit-code mapping.
- The shared `Clock` and `TargetCursor` promotion described in §3.1; no KMC behavioural change.
- Tests and the normative documentation updates listed in §12.

### 1.3 Out of scope

- The `.mcs` schema, MessagePack writer/reader, atomic I/O, state hash, `FileStateSink`/`FileStateSource`, MMC
  resume, and every Step 18/17C persistence concern.
- The spec-19 CLI/HPC run path, job folders, signals, `solver.json` writing, stdout wiring, and extension ABI.
- KMC behaviour, counters, trackers, histograms, normalization, simulated time, electric field, and rate
  weighting.
- GUI run monitoring and MMC result evaluation.
- KMC-only conductivity, mobility, diffusion, or MSD values. MMC transport values are `n/a` because there is no
  time and no field.
- Any new dependency, format/schema/signature change, context memory-plan field, or gate weakening.
- Any scientific change to the 17A proposal, acceptance, or energy path.

## 2. Settled decisions

| # | Decision |
| --- | --- |
| D-1 | **17B is run orchestration over the 17A cycle.** It reuses `SimulationContext`, `EnergyEngine`, the engine-owned `SelectionPools`, the RNG, the context counters, `Clock`, and the write-target cursor. It adds no second energy/state kernel and no KMC tracker or histogram. |
| D-2 | **The target and block grammar is the KMC grammar.** `target_mcs = round_up_100(target_mcsp × mobile_count)`; `cycles_per_block = max(1, target_mcs / 100)`; a block is `cycles_per_block` cycle **attempts**; completion is checked at block boundaries, so accepted swaps may overshoot by at most one block of attempts. |
| D-3 | **Abort precedence is cancel > completed > equilibrium > timeLimit > rateLimit.** `Completed` and `EquilibriumReached` exit 0; `TimeLimit`/`RateLimit` exit 14; `Cancelled` exit 15; `AlreadyCompleted` exits 18; a sink failure exits 16. `MmcAbort::reason()` is the single source of the `.mcs`/`solver.json` reason vocabulary, including `"equilibrium"`. |
| D-4 | **The break check is a fixed, allocation-free ring buffer** over the last `L = break_sample_length_mcsp × mobile_count` accepted deltas in eV. It checks every `I = break_sample_interval_mcsp × mobile_count` accepted swaps once the ring is full; `I = 0` or absent means one check per window. The window is sliding. |
| D-5 | **The zero-energy and exact-zero-sum guards are documented deviations.** A check is skipped when `|lattice_energy_ev| < zero_energy_floor_ev` (default `1e-12` eV, `0` disables the guard), or when the accepted-delta sum is exactly zero. Each guard queues one one-time warning; `run` emits it at a block boundary, never `run_cycle`. `MmcSummary.break_warnings` is the emitted count, 0–2. The zero-sum guard is owner decision O-4. |
| D-6 | **Energy samples are preallocated and emitted at block boundaries.** `result_sample_mcsp × mobile_count` accepted swaps between periodic samples; absent or zero means no periodic samples but one final sample. `MmcEnergySample { mcs, lattice_energy_ev, mean_accepted_delta_ev }`; an empty denominator gives `0.0`. |
| D-7 | **MMC has separate state and progress seams.** `MmcStateSink`/`MmcStateSnapshot` and `MmcProgressSink`/`MmcProgress` do not carry KMC goals, phases, trackers, histograms, normalization, or simulated time. No fake KMC data is created. |
| D-8 | **The state snapshot is in-memory only.** It carries the context (lattice, counters, lattice energy, time `0`), the MMC goals, the statistics (energy samples), the abort reason, and the wall time. Step 18 owns every byte on disk. |
| D-9 | **`Clock` moves to `src/clock.rs` and `TargetCursor` to `src/write_targets.rs` (`pub(crate)`).** `Clock` is re-exported from `kmc`, so `mocassin_solver::kmc::Clock` and the KMC public paths keep working; the KMC behaviour does not change. MMC does not depend on the KMC engine module. |
| D-10 | **17B adds no RNG calls.** The 17A draw order remains `next_bounded(selectable_count)`, `next_bounded(cell_count)`, optional `next_f64` only when `Δ > 0`. Statistics, break checks, warnings, samples, progress, and writes draw nothing. |
| D-11 | **No MMC resume in 17B.** A resumed context is still rejected with exit 12. `run` checks `mcs >= target_mcs` at entry and returns `AlreadyCompleted` (exit 18) with no write; a direct-cycle equilibrium at entry is finished as `EquilibriumReached` with one final write (unless `NoSaving`). |
| D-12 | **The statistics dump is a pure formatter.** 17B adds `format_statistics_dump`, which renders the `<STATISTICS_DUMP>` text from the summary, statistics, and context without printing or opening a file. Step 19 owns stdout/`stdout.log` and `solver.json`; it uses `MmcAbort::reason()` and `MmcSummary::exit_code()` verbatim. |
| D-13 | **The context counters stay authoritative.** `MmcStatistics` mirrors the aggregate `attempts`/`accepted`/`rejected`/`blocked` for the acceptance rate and cross-check; per-particle counters are incremented once in the existing `ParticleCounters` layout, with `skip`/`start_unstable`/`end_unstable` always zero for MMC. |
| D-14 | **Every engine-scoped array has a checked cap before allocation.** The selection pool is capped by `max_pool_bytes`; the break ring by `max_break_window_mcs`; the sample vector by `max_energy_samples`. An over-cap plan is exit 12 before the allocation and no hot array grows. |

## 3. Architecture and module layout

### 3.1 New and changed files

```text
src/rust/crates/mocassin-solver/src/
├── clock.rs                         # promoted Clock/SystemClock
├── write_targets.rs                 # promoted TargetCursor (pub(crate))
├── lib.rs                           # pub mod clock; pub(crate) mod write_targets
├── kmc/
│   ├── mod.rs                       # re-export crate::clock::{Clock, SystemClock}
│   └── engine.rs                    # import crate::clock::Clock and crate::write_targets::TargetCursor
└── mmc/
    ├── mod.rs                       # re-exports
    ├── engine.rs                    # MmcEngine fields, new, run_cycle, accessors
    ├── run.rs                       # MmcEngine::run, Boundary, summary/progress/write helpers
    ├── break_check.rs               # BreakCheck, BreakStatus, BreakWarnings
    ├── statistics.rs                # MmcStatistics, MmcEnergySample, format_statistics_dump
    ├── progress.rs                  # MmcProgress, MmcProgressSink
    └── sink.rs                      # MmcStateSnapshot, MmcStateSink, MmcStateSinkError
```

`kmc/clock.rs` is deleted after its contents move to `src/clock.rs`; the KMC re-export preserves
`mocassin_solver::kmc::Clock` and `mocassin_solver::kmc::SystemClock`, and `mmc` also re-exports `Clock` for its
public `run` signature. `TargetCursor` is removed from `kmc/engine.rs` and imported from `crate::write_targets`.

New test files:

```text
src/rust/crates/mocassin-solver/tests/
├── mmc_run.rs
├── mmc_break_check.rs
├── mmc_statistics.rs
├── mmc_allocation.rs        # extended existing file
└── support/mmc.rs           # extended with MMC recording doubles/builders
```

`mmc_cycle.rs`, `mmc_energy.rs`, and the KMC test files are regression suites; no existing test is weakened.

### 3.2 Engine shape

```rust
pub struct MmcEngine<'a> {
    ctx: &'a mut SimulationContext,
    model: Arc<ParameterizedModel>,
    rules: MmcRuleIndex,
    selection: SelectionPools,
    settings: MmcRunSettings,
    stats: MmcStatistics,
    break_check: Option<BreakCheck>,
    pending_break_warnings: BreakWarnings,
    break_warnings: u8,
    goals: MmcGoals,
    terminal_equilibrium: bool,
    terminal_zero_selectable: bool,
    use_fast_exp: bool,
}

struct MmcRunSettings {
    no_saving: bool,
    write_out_count: u32,
    time_limit_s: Option<u64>,
    min_success_rate: Option<f64>,
}
```

`MmcRunSettings` and the engine fields are `pub(super)` where `run.rs` needs them; the public surface is only the
accessors and `run`. `MmcOptions` is unchanged. `MmcError` gains `StateSink(MmcStateSinkError)`, which maps to
`ExitCode::IoError` (16).

`MmcEngine::new` remains fail-closed and mutates nothing in the context. It validates the options, computes
`mobile_count` once, computes the goals, validates the break/sample configuration and caps before allocation,
builds the rule index and selection pool, then allocates the statistics and optional break ring. The resumed-MMC
error text changes from “17A” to “17B”; the error kind and exit code stay 12.

### 3.3 Public types

`MmcEngine::run` returns `MmcSummary`; the summary shape is already landed and does not move. 17B adds the
read-only accessors:

```rust
pub fn statistics(&self) -> &MmcStatistics;
pub fn equilibrium_reached(&self) -> bool;
pub fn break_warnings(&self) -> u8;
```

`equilibrium_reached()` reports the terminal equilibrium flag; `break_warnings()` reports the warnings already
emitted by `run` (not the pending, undrained bits). 17B adds:

```rust
pub struct MmcEnergySample {
    pub mcs: u64,
    pub lattice_energy_ev: f64,
    pub mean_accepted_delta_ev: f64,
}

pub struct MmcStatistics { /* aggregate counters, delta accumulator, preallocated samples */ }

impl MmcStatistics {
    pub fn energy_samples(&self) -> &[MmcEnergySample];
    pub fn attempts(&self) -> u64;
    pub fn accepted(&self) -> u64;
    pub fn rejected(&self) -> u64;
    pub fn blocked(&self) -> u64;
    pub fn acceptance_rate(&self) -> f64;
    pub fn mean_lattice_energy_ev(&self) -> Option<f64>;
}

pub struct MmcProgress {
    pub mcs: u64,
    pub target_mcs: u64,
    pub cycles: u64,
    pub elapsed_s: f64,
    pub mcs_rate: f64,
    pub cycle_rate: f64,
    pub eta_s: Option<f64>,
    pub acceptance_rate: f64,
    pub lattice_energy_ev: f64,
    pub mean_lattice_energy_ev: f64,
    pub equilibrium_reached: bool,
}

pub trait MmcProgressSink {
    fn on_progress(&mut self, progress: &MmcProgress);
    fn on_finish(&mut self, summary: &MmcSummary);
}

pub struct MmcStateSnapshot<'a> {
    pub abort_reason: &'static str,
    pub is_final: bool,
    pub wall_time_s: f64,
    pub goals: MmcGoals,
    pub context: &'a SimulationContext,
    pub statistics: &'a MmcStatistics,
}

pub trait MmcStateSink {
    fn write(&mut self, snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError>;
}

pub struct MmcStateSinkError { pub message: String }
```

`BreakCheck`, `BreakStatus`, and `BreakWarnings` live in `mmc/break_check.rs`, are re-exported from `mmc`, and
are pure policy values (no context, no I/O, no tracing):

```rust
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum BreakStatus {
    Collecting,
    Checked { sum_ev: f64, threshold_ev: f64, equilibrium: bool },
    ZeroEnergySkipped,
    ZeroSumSkipped,
    NonFinite,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct BreakWarnings(u8); // bit 0 zero-energy, bit 1 zero-sum

pub struct BreakCheck { /* ring, next, filled, since_check, interval, tolerance, floor, flags */ }

impl BreakCheck {
    pub fn new(
        tolerance: f64,
        window_len: u64,
        interval: u64,
        zero_energy_floor_ev: f64,
        max_window_mcs: u64,
    ) -> Result<Self, ContextError>;
    pub fn record(&mut self, delta_ev: f64, lattice_energy_ev: f64) -> BreakStatus;
    pub fn take_pending_warnings(&mut self) -> BreakWarnings;
    pub fn equilibrium(&self) -> bool;
    pub fn zero_energy_warned(&self) -> bool;
    pub fn zero_sum_warned(&self) -> bool;
}
```

`BreakStatus::NonFinite` is the numerical-failure signal from the policy (§8.3); the engine maps it to exit 13.
`BreakWarnings` has `ZERO_ENERGY`, `ZERO_SUM`, `is_empty`, `contains`, `union`, `count` (0–2), and `BitOr`.

## 4. `MmcEngine::run` contract

### 4.1 Signature and entry

```rust
impl MmcEngine<'_> {
    pub fn run(
        &mut self,
        cancel: &AtomicBool,
        progress: &mut dyn MmcProgressSink,
        state_sink: &mut dyn MmcStateSink,
        clock: &dyn Clock,
    ) -> Result<MmcSummary, MmcError>;
}
```

`run` is the only place that owns blocks, aborts, progress, samples, and writes. `run_cycle` remains the
deterministic cycle and does not print, write, or decide a run abort.

At entry:

1. A non-MMC context is exit 12 (`MmcError::Context`), before reading the clock or writing.
2. If `ctx.counters.mcs >= goals.target_mcs`, return `AlreadyCompleted` (exit 18) with no state write, a summary
   built from the current state, and one `on_finish`. `final_state_written = false`.
3. If `terminal_equilibrium` was already set by direct `run_cycle` calls, finish as `EquilibriumReached` through
   the same `finish` helper used by a terminal block boundary: drain pending break warnings, append the final
   energy sample, write one final state unless `NoSaving`, and call `on_finish` once. The exit code is 0.
4. Otherwise `wall_start = clock.elapsed()` and `block_start = wall_start`; the run is the main (and only) phase.

A direct `run_cycle` after a terminal run is outside the contract; the engine is constructed once per run. The
`run` entry checks make the common direct-cycle interactions explicit rather than silently continuing.

### 4.2 Block loop

```text
loop:
    for _ in 0..cycles_per_block:
        run_cycle()?                      # errors: write "error", return Err
    now = clock.elapsed()
    boundary = Boundary::new(now, wall_start, block_start, mcs, cycles)
    block_start = now
    drain_pending_break_warnings()        # tracing::warn! at most once per guard kind
    append_periodic_sample()              # at most one sample per boundary, coalesced
    write crossed intermediate states      # writeOutCount targets, reason "running"
    progress.on_progress(&self.progress(boundary))
    if cancel:        finish(Cancelled)
    if mcs >= target: finish(Completed)
    if equilibrium:   finish(EquilibriumReached)
    if time limit:    finish(TimeLimit)
    if rate limit:    finish(RateLimit)
```

The block is `cycles_per_block` **attempts**, not accepted swaps. `cycles_per_block = max(1, target_mcs / 100)`
comes from `MmcGoals`; `MmcGoals` is the engine's goal value, not the context's zeroed `goals`. Completion is
checked only at a boundary, so the accepted-swap overshoot is at most `cycles_per_block`.

### 4.3 Boundary, progress, and ETA

`Boundary` has `elapsed_s`, `batch_s`, `mcs_rate`, and `cycle_rate`:

- `elapsed_s = (now - wall_start).as_secs_f64()`, run-wide; there is no pre-run and no resume base.
- `batch_s = (now - block_start).as_secs_f64()`, the last block duration.
- `mcs_rate = mcs / elapsed_s` and `cycle_rate = cycles / elapsed_s` when `elapsed_s > 0`, else `0.0`.

`MmcProgress` is emitted after each block and carries `mcs`, `target_mcs`, `cycles`, `elapsed_s`,
`mcs_rate`, `cycle_rate`, `eta_s`, `acceptance_rate`, `lattice_energy_ev`, `mean_lattice_energy_ev`, and
`equilibrium_reached`. `eta_s = (target_mcs.saturating_sub(mcs) as f64) / mcs_rate` when `mcs_rate > 0`, else
`None`; a completed or overshot run never yields a negative ETA. `on_finish(&summary)` is called exactly once
for an `Ok` run, including `AlreadyCompleted`; it is not called on an `Err` run. The engine never prints.

### 4.4 Aborts and exit codes

At each boundary, in order:

1. **Cancelled** when `cancel.load(Relaxed)` is true: `MmcAbort::Cancelled`, exit 15.
2. **Completed** when `mcs >= target_mcs`: `MmcAbort::Completed`, exit 0.
3. **EquilibriumReached** when `terminal_equilibrium`: `MmcAbort::EquilibriumReached`, exit 0.
4. **TimeLimit** when `time_limit_s` is set, `elapsed_s >= 1.0`, and `elapsed_s + batch_s > limit as f64`:
   `MmcAbort::TimeLimit`, exit 14. The predictive rule allows at most one block of overshoot.
5. **RateLimit** when `min_success_rate` is set and positive, `elapsed_s > 0`, and
   `mcs_rate < min_success_rate`: `MmcAbort::RateLimit`, exit 14. The rate is MCS/s, the ADR 0018 convention.
   MMC has no pre-run, so the cumulative and main-run rates coincide.
6. A cycle error: drain warnings, write one `"error"` final state unless `NoSaving`, and return the error
   (12 or 13 from the context/engine). A sink failure during that write is exit 16 and wins. Exit 15 is not
   reachable from `run_cycle`/`run`: the MMC cycle and block loop do not poll cancellation (cancellation is a
   boundary summary, not an error), and `ContextError::Cancelled` is initialization-only.

Completion wins over equilibrium and the limits; cancellation wins over everything. The equilibrium flag is set
inside a block and observed at the next boundary, so the run may overshoot by at most one block.

`MmcSummary::exit_code()` delegates to `MmcAbort::exit_code()`:

| Terminal | Reason string | Exit |
| --- | --- | ---: |
| `Completed` | `"completed"` | 0 |
| `EquilibriumReached` | `"equilibrium"` | 0 |
| `TimeLimit` | `"timeLimit"` | 14 |
| `RateLimit` | `"rateLimit"` | 14 |
| `Cancelled` | `"cancelled"` | 15 |
| `AlreadyCompleted` | `"completed"` | 18 |
| state-sink error | `"error"` in the attempted state | 16 |

`MmcAbort::reason()` is the only source of the reason strings. The dump and spec-19 `solver.json.abortReason`
must use it verbatim. 17B does not write `solver.json`; it pins `"equilibrium"` versus `"completed"` so Step 19
cannot collapse them.

### 4.5 State writes

The write policy reuses the KMC target grammar through the promoted `TargetCursor`:

- `N = job.settings.write_out_count`.
- `N == 0`: no intermediates; one final state.
- `N > 0`: for `k = 1..=N`, target `t_k = floor(k × target_mcs / (N + 1))`. At a boundary, write an intermediate
  with reason `"running"` and `is_final = false` for each target with `mcs >= t_k`, `t_k > last_target`, and
  `t_k < target_mcs`. Zero-distance targets and targets at the final goal are coalesced; a run with `N` distinct
  targets writes exactly `N` intermediates, and a shorter run writes up to `N`.
- The final state is always a separate `is_final = true` write after the last block, even if that block crossed a
  target. Its reason is the terminal reason, or `"error"` for a cycle error.
- `NoSaving` suppresses every write; statistics, samples, progress, and aborts still run.
  `final_state_written = false`.
- `AlreadyCompleted` writes nothing.
- The final-write guarantee covers completion, equilibrium, time/rate aborts, cancellation, and a cycle error
  (unless `NoSaving`). A sink failure stops the run with exit 16 and is never retried.
- MMC has no pre-run and no `prerun.mcs`; Step 18 writes `metadata.phase = "run"`.

`MmcStateSnapshot.abort_reason` is `"running"` for an intermediate, the terminal reason for the final write, and
`"error"` for the error write. `MmcStateSnapshot.is_final` is false only for intermediates.

### 4.6 Summary construction

`MmcSummary` is built from the final boundary and the live state:

- `abort`, `cycles`, `mcs`, `target_mcs`, `wall_time_s`, `mcs_rate`, `cycle_rate`.
- `acceptance_rate = statistics.acceptance_rate()`.
- `lattice_energy_ev = ctx.lattice_energy_ev`.
- `mean_lattice_energy_ev = statistics.mean_lattice_energy_ev().unwrap_or(ctx.lattice_energy_ev)`.
- `energy_sample_count = statistics.energy_samples().len() as u64`.
- `break_warnings = self.break_warnings` (emitted, 0–2).
- `final_state_written`.

For an `AlreadyCompleted` entry before any run, `wall_time_s` and the rates are `0.0`, `energy_sample_count` is
`0`, and the mean energy falls back to the current lattice energy. For an entry-equilibrium finish and for a
terminal abort after work, the final sample is appended before the summary and the final write through `finish`;
the entry-equilibrium path also drains pending break warnings there.

## 5. Break check

### 5.1 Configuration and validation

The break configuration comes from the job, not from `MmcOptions`:

- `break_tolerance: Option<f64>`: `None` or `Some(0.0)` disables the check. `Some(t > 0)` enables it; `t` must be
  finite. A negative or non-finite value is exit 12 even if a hand-built job bypasses the reader. The engine maps
  `None`/`Some(0.0)` to no `BreakCheck` and never calls `BreakCheck::new(0.0)`; the public `BreakCheck::new`
  policy still requires a positive tolerance because it is only constructed for an enabled check.
- `break_sample_length_mcsp: Option<u64>`: when the check is enabled, it must be `Some(n > 0)`, else exit 12.
  `L = n × mobile_count`, checked; `L > 0`; `L <= max_break_window_mcs`; `L` must fit `usize`. A factor
  overflow, a zero length, or an over-cap length is exit 12 (`InvalidInput` or `LimitExceeded`).
- `break_sample_interval_mcsp: Option<u64>`: `None` or `Some(0)` means one check per window (`I = L`).
  `Some(n > 0)` gives `I = n × mobile_count`, checked; any overflow is exit 12. `I` may be smaller or larger
  than `L`; it is a stride in accepted swaps.
- `zero_energy_floor_ev`: `MmcOptions` value, finite and non-negative; `0` disables the zero-energy guard.
- `max_break_window_mcs`: `MmcOptions` cap in accepted swaps; `L` above it is exit 12 before allocation.
- `mobile_count` is `ctx.lattice.mobile_count()`: every non-void environment, including passive species. It is
  the same multiplier as the goals. A zero mobile count is already exit 12 in `compute_goals`.

The ring is allocated once in `MmcEngine::new` with exactly `L` `f64` slots and never grows. Its lifetime is the
engine lifetime; MMC has no resume and no reset. A disabled check allocates no ring.

### 5.2 Ring and record point

`BreakCheck` owns:

- `ring: Vec<f64>`, `next: usize`, `filled: usize`, `since_check: u64`, `interval: u64`.
- `tolerance: f64`, `zero_floor: f64`.
- `equilibrium: bool`, `zero_energy_warned: bool`, `zero_sum_warned: bool`, `pending: BreakWarnings`.

`record(delta_ev, lattice_energy_ev)` is called only for an accepted swap, after:

1. `EnergyEngine::apply_exchange` succeeded;
2. both engine-pool `set_selectable` calls succeeded and the pool was checked;
3. the context `success`/`cycles`/`mcs` counters and `MmcStatistics` accepted counters were updated;
4. `delta_ev` was checked finite and `ctx.lattice_energy_ev` was checked finite.

Rejected, blocked, and same-position/identical-particle no-op cycles never enter the ring. The lattice energy is
the post-swap total. The window is the last `L` accepted swaps in the current state, not cycles and not attempts.

At record entry, if `delta_ev` or `lattice_energy_ev` is not finite, return `NonFinite` without writing the
ring. Otherwise `record` writes the delta into the ring (overwriting the oldest when full), increments `filled`
up to `L` and `since_check`, and returns `Collecting` until the ring is full and `since_check >= interval`. On a
due check it resets `since_check = 0` before evaluating, so a skipped check consumes the interval just like a
completed one. The evaluation is a fixed-order sum oldest-to-newest:
`for offset in 0..L { sum += ring[(next + offset) % L] }` when full. There is no incremental running sum and no
per-cycle allocation.

### 5.3 Evaluation and inequality

On a due check:

1. If `lattice_energy_ev.abs() < zero_floor` and the floor is positive, queue the zero-energy warning and return
   `ZeroEnergySkipped`. Do not declare equilibrium.
2. Sum the ring. If the sum is not finite, return `NonFinite`.
3. If `sum == 0.0` (including `-0.0`), queue the zero-sum warning and return `ZeroSumSkipped`. Do not declare
   equilibrium. This is the exact-zero O-4 guard; a tiny nonzero sum is not guarded.
4. Compute `threshold = (lattice_energy_ev × tolerance).abs()`. If it is not finite, return `NonFinite`.
5. Set `equilibrium = threshold >= sum.abs()`. Return
   `Checked { sum_ev: sum, threshold_ev: threshold, equilibrium }`.

The inequality is the original `|LatticeEnergy × tolerance| >= |Σ ΔE|`. The sum is signed; both sides use
absolute values, so the sign of the net energy change does not change the comparison. A more negative net change
increases `|sum|` and makes equilibrium less likely; a positive net change does the same. The lattice-energy sign
is removed by the absolute value.

Only one guard runs per due check: the zero-energy guard first, then the exact-zero-sum guard. A window that
trips both returns `ZeroEnergySkipped`; the zero-sum warning is not queued for that window. The two guard flags
remain independently observable. A guard skip is a completed check; the next check is one interval later.

### 5.4 Warning queue and emission

`record` never calls `tracing`. When a guard first trips, it sets the guard's `warned` flag and the matching bit
of `pending`. `take_pending_warnings` returns and clears the pending set. `MmcEngine::run_cycle` ORs the returned
set into `engine.pending_break_warnings` and returns; it does not log.

`MmcEngine::run` drains `pending_break_warnings` at every block boundary, including a terminal boundary, in the
cycle-error path before the `"error"` write, and in the entry-equilibrium `finish` helper. Each set bit:

- emits exactly one `tracing::warn!` for that guard kind;
- increments `engine.break_warnings` once (saturating, but bounded 0–2 by the guard flags);
- is cleared.

The two bits are independent, so a block containing a zero-energy window and a later zero-sum window emits both
once (`break_warnings == 2`) instead of coalescing one away. A direct `run_cycle` caller sees the guard flags and
the pending bits but no log; `break_warnings()` stays `0` until `run` drains. A `tracing` subscriber may allocate
at the boundary; the cycle success path stays allocation-free.

### 5.5 Edge cases

| Case | Behaviour |
| --- | --- |
| No accepted swaps | No ring record, no check, no equilibrium. If the run is terminated by time/rate/cancel, the final sample has mean `0.0`; if no limit is configured, the run does not terminate because MMC has no time and `mcs` cannot reach the target. The caller must configure a limit or cancel. |
| Window not full | `Collecting`; no evaluation and no warning. `since_check` keeps counting; the first check is at `L` accepted swaps (or at `I` if `I > L`). |
| Tolerance `None` or `0` | Check disabled; no ring, no warnings, `equilibrium_reached()` false. `result_sample_mcsp` still applies. |
| `L = None`/`Some(0)` with tolerance enabled | Exit 12 before allocation. |
| `L > max_break_window_mcs` | Exit 12 (`LimitExceeded`), before allocation. |
| `I = None`/`Some(0)` | `I = L`; checks at `L`, `2L`, ... (effectively non-overlapping windows). |
| `I < L` | Sliding checks every `I` accepted swaps after the window fills; windows overlap. |
| `I > L` | Checks every `I` accepted swaps after the window fills; the last `L` deltas are summed, so there are gaps between evaluated windows. |
| Zero mobile count | Exit 12 in `compute_goals`; the break plan is never reached. |
| Floor `0` | Zero-energy guard disabled; the exact-zero-sum guard still applies. |
| `|lattice_energy| == floor` | Not skipped; the strict `<` comparison applies. |
| Exact-zero sum, nonzero lattice energy | `ZeroSumSkipped`; one zero-sum warning; no equilibrium. |
| Symmetric two-site window | The forward and reverse `S2 - S0` deltas are exact IEEE negations, so an even-`L` window over alternating accepted deltas sums exactly zero and is skipped by O-4. The run continues to its target rather than stopping early; this is the intended guard behaviour. The equilibrium test therefore uses a chain three-site toy, and the named real-fixture test `mmc_run_real_two_site_zero_sum_guard_warns` exercises O-4 through `run`. |
| Tiny nonzero sum | Not guarded; the original inequality applies. |
| Non-finite delta, lattice energy, sum, or threshold | `BreakStatus::NonFinite`; the engine returns exit 13, never a comparison or a false equilibrium. |

The zero-energy and zero-sum guards are the two documented deviations. The zero-energy guard is the first; the
exact-zero-sum guard is the second (O-4). They replace the original flat-landscape false positive without
changing the inequality for a genuine nonzero window.

## 6. Energy samples and statistics

### 6.1 `MmcStatistics`

`MmcStatistics` owns:

- `attempts`, `accepted`, `rejected`, `blocked` (`u64`, saturating) for the acceptance rate;
- a compensated accepted-delta accumulator (`delta_sum`, `delta_compensation`) and `accepted_since_sample`;
- a preallocated `Vec<MmcEnergySample>`;
- `sample_interval_mcs: Option<u64>` and `next_sample_mcs: Option<u64>`.

The context's per-particle counters remain authoritative. `record_cycle(kind)` increments `attempts` and the
matching aggregate counter; `record_accepted_delta(delta_ev)` adds to the compensated sum and the since-sample
count. The engine calls these from `run_cycle` after the context counter update. `acceptance_rate =
accepted / attempts`, or `0.0` when `attempts == 0`. The aggregate counters and the context counters are
cross-checked in tests; they are not two independent sources of truth.

No KMC trackers, histograms, conductivity, mobility, diffusion, or simulated time exist. There is no
`StatisticsCollector` reuse; that type carries KMC tracker/histogram data MMC does not have.

### 6.2 Sample cadence

- `result_sample_mcsp: Option<u64>`. `None` or `Some(0)` means no periodic samples; one final sample at the
  terminal boundary.
- `Some(n > 0)` gives `S = n × mobile_count`, checked; overflow is exit 12. The first periodic sample is due at
  `mcs >= S`.
- At a block boundary, if `mcs >= next_sample_mcs`, append one sample at the current `mcs` and current
  `lattice_energy_ev`, then set `next_sample_mcs` to the next multiple of `S` strictly above `mcs` (coalescing).
  If the next multiple would overflow, set it to `None`; no more periodic samples.
- The sample contains `mcs`, `lattice_energy_ev`, and
  `mean_accepted_delta_ev = (delta_sum + delta_compensation) / accepted_since_sample` when
  `accepted_since_sample > 0`, else `0.0`. The accumulator and count reset after every sample.
- The final sample is appended before the final write and summary if the last sample's `mcs` is not the final
  `mcs`; if no periodic sample exists, it uses the whole-run accumulator. It uses the same mean rule. A periodic
  sample at the final `mcs` makes the final append a no-op. The terminal-block `finish` and the entry-equilibrium
  `finish` both take this path.
- Before a sample is pushed, `delta_sum`, `delta_compensation`, and the computed mean are checked finite. A
  non-finite accumulator or mean is exit 13 (`MmcError::Invariant`/`ContextError::NonFiniteFactor`) and the
  sample is not emitted; the run takes the error path. This closes the finite-value gap for a run of finite but
  very large accepted deltas.
- A cycle-error path writes the samples already collected and is not required to append a final sample.
  `AlreadyCompleted` appends no sample.
- Periodic samples are block-boundary only. A block that crosses several intervals emits one coalesced sample;
  it never emits one per accepted swap. This is why the sample vector is preallocated.

The planned capacity is `ceil((target_mcs + cycles_per_block) / S) + 2` when periodic samples are enabled,
otherwise `1`. The `target_mcs + cycles_per_block` addition and the round-up are checked; an overflow is exit 12.
If the plan exceeds `max_energy_samples`, or the plan does not fit `usize`, `MmcEngine::new` returns exit 12
before allocating. `Vec::with_capacity` is used once; sample pushes never reallocate.

The accepted-delta accumulator uses a Neumaier-style compensated sum so a long run of small positive and
negative accepted deltas does not drift. The break-check sum is a fixed-order ring sum, not this accumulator.
The lattice-energy mean is the arithmetic mean of the emitted samples; the sample count is bounded by the plan.

### 6.3 Mean and finite-value rules

- An empty denominator in a sample is exactly `0.0`; the sample is still emitted with the current lattice
  energy. The reachable case is the final sample at `mcs = 0` on a lattice with only rejected/no-op cycles (for
  example the shipped `[1,0,1]` MMC lattice under a time limit or cancellation). A periodic sample always has a
  positive denominator because `mcs` advances only on accepted swaps and the sample is gated on `mcs >= S`.
- `MmcStatistics::mean_lattice_energy_ev()` is `None` only when no sample exists. `MmcSummary` and `MmcProgress`
  always expose an `f64`: they use the current `lattice_energy_ev` as the documented fallback.
- Every sample field is finite. A non-finite accepted delta or lattice energy is exit 13 before it reaches the
  sample or the state snapshot; the compensated accumulator and mean are checked again before each sample. The
  dump never prints `NaN` or `infinity`.

### 6.4 Statistics dump layout

`format_statistics_dump(summary, statistics, context) -> String` is a pure formatter. It does not print, open a
file, or call the engine. It renders the stable `<STATISTICS_DUMP>` block from the summary, the statistics, and
the context's per-particle counters. The top-level lines are:

```text
<STATISTICS_DUMP>
Status => Completion               : <mcs> / <target_mcs> (<percent>%)
Status => Pre run completion       : n/a
Cycles => Total                    : <cycles>
Cycles => Success                  : <mcs>
Time => Program running            : <iso-duration>
Time => Completion ETA             : <iso-duration or n/a>
Time => Simulated                  : n/a
Time => Per cycle                  : n/a
Rate => Cycle                      : <cycle_rate>
Rate => Mcs                        : <mcs_rate>
Rate => Acceptance                 : <acceptance_rate>%
Energy => Lattice                  : <lattice_energy_ev>
Energy => Mean lattice             : <mean_lattice_energy_ev>
Energy => Samples                  : <energy_sample_count>
Probability => Norm. Factor        : n/a
Abort => Reason                    : <reason>
Abort => Exit code                 : <exit_code>
Warnings => Break guards           : <break_warnings>
```

The KMC-only lines are present with `n/a`: `Status => Pre run completion` (no pre-run), `Time => Simulated`
(no simulated time), `Time => Per cycle` (no simulated time), and `Probability => Norm. Factor` (no KMC
normalization). `target_mcs` is always positive for a fresh MMC job. The 17B formatter pins these formats:

- `Status => Completion`: `{mcs} / {target_mcs} ({percent_scientific})`, where
  `percent = 100.0 * mcs / target_mcs` and `percent_scientific` is `+{percent:.3e}%` with the
  exponent padded to three digits (the spec-18 `+5.000e+001%` form); for example
  `50 / 200 (+2.500e+001%)`.
- `Time => Program running` / `Time => Completion ETA`: `P{days:02}DT{hours:02}H{minutes:02}M{seconds:02}S`
  from whole seconds; for example `P00DT00H00M12S`. `ETA` is `n/a` when `mcs_rate <= 0`.
- `Rate => Acceptance`: the same `percent_scientific` form for `100.0 * acceptance_rate`; for example
  `+5.000e+001%` for a 0.5 fraction.
- Scientific values (`Rate => Cycle`, `Rate => Mcs`, `Energy => Lattice`, `Energy => Mean lattice`) use a
  `scientific` helper with 12 fractional digits and a three-digit signed exponent; for example
  `+0.000000000000e+000`. Every value is finite.

The named test `mmc_statistics_dump_pins_numeric_format` asserts the exact lines
`Status => Completion               : 50 / 200 (+2.500e+001%)`,
`Time => Program running            : P00DT00H00M12S`, and
`Energy => Lattice                  : +0.000000000000e+000` (plus one exact per-particle line), so a Step 19
consumer cannot silently change the precision.

After the top-level block, one line per compiled particle index (including void) mirrors the KMC per-particle
block:

```text
Particle => <index> <symbol> (charge <charge>) : skip <n> success <n> rejected <n> blocked <n> startUnstable <n> endUnstable <n>
```

The MMC `startUnstable` and `endUnstable` values are always `0`; the line keeps the shared layout for the result
reader. The formatter reads `context.counters.per_particle` and the compiled particle table. It is called by
Step 19, not by `run`.

### 6.5 Reused versus added

Reused from spec 16 and the shared context:

- the block/boundary shape, abort precedence, predictive time limit, cumulative MCS/s rate, ETA shape, progress
  emission points, `NoSaving`, and the final-write guarantee;
- the `Clock` seam and the `TargetCursor` target formula (promoted, not duplicated);
- the context `ParticleCounters` six-field layout, `cycles`/`mcs`, `lattice_energy_ev`, and `time_s = 0`;
- the spec-18 `EnergySample` field names and the abort-reason vocabulary;
- the acceptance, energy, and state-application kernel from spec 15.

Added by 17B:

- `MmcStatistics`, `MmcEnergySample`, the compensated delta accumulator, and the dump formatter;
- `BreakCheck`, `BreakStatus`, `BreakWarnings`;
- `MmcProgress`/`MmcProgressSink`, `MmcStateSink`/`MmcStateSnapshot`/`MmcStateSinkError`;
- `MmcEngine::run`, `statistics`, `equilibrium_reached`, `break_warnings`, the populated `MmcSummary`, and
  `MmcError::StateSink`.

Not added: KMC `StatisticsCollector` reuse, KMC trackers/histograms, the `.mcs` schema/writer/reader, state
hash, `FileStateSink`/`FileStateSource`, MMC resume, and `solver.json`/CLI code.

## 7. State snapshot and the Step 18 boundary

### 7.1 Snapshot shape

`MmcStateSnapshot` is the in-memory hand-off:

```rust
pub struct MmcStateSnapshot<'a> {
    pub abort_reason: &'static str, // running, completed, equilibrium, timeLimit, rateLimit, cancelled, error
    pub is_final: bool,
    pub wall_time_s: f64,
    pub goals: MmcGoals,
    pub context: &'a SimulationContext,
    pub statistics: &'a MmcStatistics,
}
```

It contains:

- the live context: lattice particles, per-particle counters, `lattice_energy_ev`, `time_s = 0`, and the
  job/model metadata Step 18 needs (signature, seed, job id, kind, dimensions, cell vectors, particle table,
  temperature);
- the MMC goals (`target_mcsp`, `target_mcs`, `cycles_per_block`);
- the statistics: aggregate counters and the preallocated energy samples;
- the abort reason, `is_final`, and the cumulative wall time at the write point.

The snapshot is an **MMC snapshot over a context whose `kind` is `Mmc`**. The context's KMC-only arenas are
empty or zero: `pools` and `jumps` are empty, `trackers` are empty, the context `goals` are zeroed, the
normalization is unit, and `time_s = 0`. `MmcStateSnapshot` itself has no `kind` field; the recording test
asserts `snapshot.context.kind == SimulationKind::Mmc`, not a snapshot `kind`. No KMC data is created. The
snapshot contains no KMC trackers, mobile mapping, jump histograms, `RawMax`, phase, or KMC goals. It contains no
`.mcs` bytes and no file path. The engine never writes.

### 7.2 Step 18 hand-off

Step 18/17C (not this change) will write:

```text
format: "mocassin.mcs"
formatVersion: 1
metadata: kind "mmc", phase "run", targetMcsp, totalGoal = 0, mcsCount,
          cycleCount, latticeEnergyEv, abortReason, wallTimeS, simulatedTimeS = 0,
          prerunGoal = 0, normalizationFactor = 1, rawMax = 0,
          electricFieldVm = 0, electricFieldDirection = [0,0,0], seed hash, model signature, ...
lattice: bin
counters: [ { particleIndex, skip, success, rejected, blocked, startUnstable, endUnstable } ]
energySamples: [ { mcs, latticeEnergyEv, acceptedDeltaEv } ]
```

`data-contracts.md` states `totalGoal ... 0 for MMC`; 17B keeps that statement and does not write the MMC
`target_mcs` into `totalGoal`. The snapshot still carries `MmcGoals.target_mcs` for progress/statistics, but
`totalGoal` remains 0. If 17C/Step 18 wants the target in metadata, that change owns the data-contract
amendment; 17B makes no such claim.

`globalTrackers`, `mobileTrackers`, `staticTrackers`, `mobileMapping`, and `jumpStatistics` are absent or empty;
a reader treats them as empty. There is no `prerun.mcs` for MMC. `abortReason` uses `MmcAbort::reason()`, so
`"equilibrium"` is distinct from `"completed"`. `wallTimeS` is `MmcStateSnapshot.wall_time_s`. The MMC job's
break/sample settings remain available through `context.job.settings`; whether Step 18 adds metadata fields for
them is a Step 18 schema decision and is not claimed by 17B. The `.mcs` schema, writer, reader, atomic I/O, state
hash, `FileStateSink`/`FileStateSource`, and the MMC resume payload are 17C/Step 18 work and are not designed or
implemented here.

## 8. Determinism, allocation, and failure

### 8.1 RNG and determinism

17B adds no RNG calls. The 17A draw order is unchanged:

1. `next_bounded(selectable_count)` for the member/direction;
2. `next_bounded(cell_count)` for the offset cell;
3. optional `next_f64` for acceptance only when `Δ > 0`.

Statistics, break checks, guard warnings, sample emission, progress, and state writes draw nothing. Pool
iteration, rule lookup, link order, particle order, and sample order stay deterministic. A stale-pool repair
retries the first draw; it is an invariant path. The same package, seed, binary, and platform produce identical
counters, final lattice, samples, and reason. The existing `mmc_draw_order_is_direction_offset_then_optional_acceptance`
and `mmc_same_seed_produces_identical_trajectories` tests remain the cycle regressions; `mmc_run_is_deterministic`
covers the run path.

### 8.2 Allocation

`run_cycle` is still allocation-free on its success path. The selection pool, rule index, break ring, and sample
vector are preallocated in `new`; `run_cycle` only reads/writes them and the context. The accepted path writes one
optional ring slot, two scalar accumulators, and counters; no `Vec` grows. `BreakCheck::record` and the sample accumulator
do not allocate. The run loop itself allocates nothing: `MmcSummary` is `Copy`, `MmcProgress` is `Copy`, and the
target cursor is a plain value. A recording sink, a `tracing` subscriber at a guard-warning boundary, or an error
path may allocate outside the cycle. `format_statistics_dump` returns a `String` and is called by Step 19, never
by `run`.

Engine-scoped caps are checked before allocation:

| Array | Plan | Cap | Failure |
| --- | --- | --- | --- |
| Selection pool | `pool_shape`-based bytes | `ctx.limits.max_pool_bytes` | exit 12 |
| Break ring | `L` slots (`L × size_of::<f64>()` bytes) | `L <= max_break_window_mcs` | exit 12 |
| Sample vector | `ceil((target_mcs + cycles_per_block) / S) + 2` samples | `max_energy_samples` samples | exit 12 |

A checked `usize` conversion failure is also exit 12. The engine does not grow a hot array.

### 8.3 Stale pool, invariants, and numerical failure

- A zero selectable count before a cycle, or after a stale repair, returns `MmcError::NoSelectableDirections`
  (exit 12) and sets `terminal_zero_selectable`; `run` writes an `"error"` state (unless `NoSaving`) and stops.
- An accepted swap that empties the engine pool returns its `Accepted` outcome; the next `run_cycle` fails
  closed. The engine never draws from zero.
- A failed `exchange_energies`/`apply_exchange` leaves the context unchanged and returns the context error before
  any counter, statistics, or break update.
- A missing particle counter, a missing direction/rule, a non-finite `delta_kt`/`delta_ev`, a non-finite
  `lattice_energy_ev`, or a non-finite break sum/threshold is exit 13. A break `NonFinite` status is mapped to
  `MmcError::Invariant` (13); it never declares equilibrium.
- `run_cycle` never calls `tracing`; guard warnings are drained only at a block boundary, the cycle-error path,
  or the entry-equilibrium `finish`. `run_cycle` and `run` do not return exit 15; `ContextError::Cancelled` is
  initialization-only and is retained only by the `MmcError::Context` delegation for type completeness.

## 9. Tests and focused commands

### 9.1 Named tests and evidence

New integration files and their tests:

**`tests/mmc_break_check.rs`** (uses the public `BreakCheck`; exact ring and guard evidence):

| Test | Assertion |
| --- | --- |
| `mmc_break_check_stops_at_tolerance` | `L = 4`, `I = 4`, tolerance `0.05`, lattice energy `1.0`, deltas `0.01` each: the fourth record is `Checked { equilibrium: true }` with `threshold_ev = 0.05` and `sum_ev = 0.04`. |
| `mmc_break_check_does_not_fire_below_tolerance` | A sum above the threshold returns `Checked { equilibrium: false }`; a later window can still fire. |
| `mmc_break_check_window_not_full_does_not_fire` | `L = 4`, three records return `Collecting`; no flag and no warning. |
| `mmc_break_check_interval_zero_checks_each_window` | `I = 0` normalizes to `L`; checks at `L`, `2L`, ... |
| `mmc_break_check_interval_slides` | `L = 4`, `I = 2`; checks at 4, 6, 8 over the expected oldest-to-newest window sums. |
| `mmc_break_check_zero_energy_guard_skips_and_warns_once` | Zero lattice energy trips: `ZeroEnergySkipped`, no equilibrium, `zero_energy_warned()`, one pending zero-energy bit; a second trip does not add a second pending bit. **Removing the zero-energy guard makes this test fail** because the check returns `ZeroSumSkipped` (or `Checked`) and no zero-energy warning. |
| `mmc_break_check_zero_sum_guard_skips_flat_nonzero_energy` | Nonzero lattice energy, tolerance `1.0`, deltas `[0.5, -0.5]`: `ZeroSumSkipped`, no equilibrium, `zero_sum_warned()`, one pending zero-sum bit. **Removing the zero-sum guard makes this test fail** because the original inequality would return `Checked { equilibrium: true }` and no warning. |
| `mmc_break_check_tiny_nonzero_sum_is_compared` | A tiny nonzero sum is not guarded; the original inequality applies. |
| `mmc_break_check_negative_energy_uses_absolute_threshold` | A negative lattice energy and negative sum use the same absolute inequality. |
| `mmc_break_check_skipped_check_consumes_interval` | A guard skip resets `since_check`; the next check is one interval later, not one accepted swap later. |
| `mmc_break_check_no_accepted_swaps_never_fires` | No records: no check, no flag, no warning. |
| `mmc_break_check_new_rejects_zero_tolerance` | The public enabled-policy `BreakCheck::new(0.0, ...)` is exit 12. This is not the engine job mapping: the engine maps job `None`/`Some(0)` to no ring and never calls `new(0.0)` (see `mmc_run_zero_tolerance_disables_break_check`). |
| `mmc_break_check_rejects_invalid_window_or_floor` | A zero window, an over-cap window, and a non-finite floor are exit 12. |

**`tests/mmc_run.rs`** (run loop, aborts, writes, progress, state snapshot, error/entry paths, real-package O-4):

| Test | Assertion |
| --- | --- |
| `mmc_run_completes_at_target` | `Completed`, `mcs >= target_mcs`, overshoot at most `cycles_per_block`, `time_s == 0`, per-particle sums equal the global counters. |
| `mmc_run_equilibrium_stops_early` | The chain three-site toy (`three_site(true, 0.1, [1,2,2], 300, seed)`, three mobile particles) with a large `break_tolerance = 100.0`, `break_sample_length_mcsp = 1` (`L = 3`), and `break_sample_interval_mcsp = 1` stops at `EquilibriumReached`, `mcs < target_mcs`, exit 0, final write reason `"equilibrium"`, and `equilibrium_reached()` true. The chain toy has nonzero accepted deltas; the large tolerance makes any nonzero three-delta window qualify, and an exact-zero window falls to O-4 and the run checks the next window. The two-site real fixture is not used for equilibrium; its O-4 behaviour is the separate test below. |
| `mmc_run_time_limit` | A `ManualClock` and a predictive limit give `TimeLimit`, exit 14, with a final write. |
| `mmc_run_rate_limit` | A high `min_success_rate` and a slow `ManualClock` give `RateLimit`, exit 14; the rate is MCS/s. |
| `mmc_run_cancel` | A cancel flag set at the first progress gives `Cancelled`, exit 15, with a final write. |
| `mmc_run_already_completed_calls_on_finish_once` | A seeded context at/above `target_mcs` returns `AlreadyCompleted`, exit 18, writes nothing, and calls `on_finish` exactly once (`progress.finished` is `Some` with the summary). |
| `mmc_run_cycle_error_writes_one_final_error_state` | A zero-delta accepted swap that empties the pool makes the next `run_cycle` return `NoSelectableDirections`; `run` returns that error (exit 12), calls no `on_finish` (`progress.finished.is_none()`), and the recording sink sees exactly one write with `reason == "error"` and `is_final == true`. |
| `mmc_run_numerical_error_writes_final_error_state` | A test-only non-finite `ctx.energy.kt_ev` (or equivalent non-finite exchange delta) makes the first energy-evaluated cycle return `MmcError::Invariant`; `run` returns exit 13, calls no `on_finish`, and writes exactly one `"error"` final state with `is_final == true`. |
| `mmc_run_error_path_sink_failure_exits_16` | The same exit-12 cycle-error trigger with a `FailingMmcStateSink` that fails on the error write: `run` returns `MmcError::StateSink` (exit 16), one sink call, no recorded writes, and no `on_finish`. |
| `mmc_run_final_write_sink_failure_exits_16` | A completing run with `writeOutCount = 0` and `FailingMmcStateSink::new(FailOn::Final)`: `run` returns `MmcError::StateSink` (exit 16), exactly one attempted final write, no retry, no recorded writes (`sink.writes.is_empty()`), and no `on_finish`. |
| `mmc_run_direct_cycle_equilibrium_entry_writes_final` | Direct `run_cycle` calls on the chain three-site toy (`break_tolerance = 100.0`, `L = 3`, `I = 3`) until `equilibrium_reached()` is true, then `run`: the entry finish returns `EquilibriumReached` (exit 0), calls `on_finish` once, writes exactly one `"equilibrium"` final state (`is_final == true`), and includes the final energy sample (`summary.energy_sample_count == 1`). |
| `mmc_write_out_count_zero_writes_final_only` | `writeOutCount = 0` gives one final write, reason `"completed"`, `is_final` true. |
| `mmc_write_out_count_n_writes_intermediates_plus_final` | `N = 3` gives three `"running"` intermediates at the target formula plus one final; MCS is monotone. |
| `mmc_no_saving_writes_nothing` | `NoSaving` gives no sink calls, `final_state_written = false`, and statistics/progress still run. |
| `mmc_progress_eta_uses_mcs_rate` | `eta_s = (target_mcs - mcs) / mcs_rate` when positive, `None` otherwise; `on_finish` is delivered once. |
| `mmc_state_snapshot_has_no_kmc_fields` | The snapshot is over a context whose `kind` is `Mmc`; `snapshot.context.time_s == 0`, `pools`/`jumps`/`trackers` are empty, the context `goals` are zeroed, normalization is unit, and there is no KMC `StatisticsCollector`. `MmcStateSnapshot` has no `kind` field; the test asserts the context kind, not a snapshot kind. The final reason is the terminal reason. |
| `mmc_state_snapshot_contains_lattice_counters_goals_samples_abort_wall_time` | The recorded snapshot carries the lattice particles, per-particle counters, goals, samples, abort reason, `is_final`, and wall time. |
| `mmc_run_is_deterministic` | Two same-seed runs with the same `ManualClock` and periodic samples produce identical summaries, final lattices, counters, and samples. |
| `mmc_break_warning_is_emitted_at_block_boundary` | Direct `run_cycle` calls fill a zero-energy window and queue the guard but leave `break_warnings() == 0`; the next `run` block boundary drains it once and `summary.break_warnings == 1`. |
| `mmc_run_zero_tolerance_disables_break_check` | A zero-energy toy with job `break_tolerance = Some(0.0)` builds no break ring, completes at the target, reports `break_warnings == 0` and `equilibrium_reached() == false`; the engine never calls `BreakCheck::new(0.0)`. |
| `mmc_zero_tolerance_is_not_rejected_by_the_engine` | Job `break_tolerance = Some(0.0)` with zero length/interval still constructs; the disabled check is never built. |
| `mmc_run_negative_or_non_finite_tolerance_is_exit_12` | Job `break_tolerance = Some(-0.1)`, `Some(NaN)`, or `Some(inf)` is exit 12 before any run. |
| `mmc_run_cycle_error_no_saving_returns_error` | The exit-12 cycle error with `NoSaving` returns the original error, writes nothing, and calls no `on_finish`. |
| `mmc_run_entry_equilibrium_no_saving` | Direct-cycle equilibrium on the chain three-site toy (`break_tolerance = 100.0`, `L = 3`, `I = 3`) with `NoSaving` returns `EquilibriumReached`, writes nothing, reports `final_state_written = false`, and still appends the final sample and calls `on_finish`. |
| `mmc_run_real_two_site_zero_sum_guard_warns` | The real populated-MMC `mmc_one_cell(&[2,0,1])` with `break_tolerance = Some(0.05)`, `break_sample_length_mcsp = Some(1)` (`L = 2`), and `break_sample_interval_mcsp = Some(1)` runs to `Completed`; the alternating even window sums exactly zero, so O-4 reports `break_warnings == 1` and `equilibrium_reached() == false`, the final state is written, all counters are finite, and `time_s == 0`. This is the real-package run evidence and the real-fixture O-4 evidence. |

The `msl-v1` ceria fixture contains only KMC jobs; the real MMC package is `step-13-populated` job 2
(`populated_mmc`/`mmc_one_cell`). The real-package run evidence therefore uses that fixture, not a separate
ceria MMC job, which does not exist without inventing one. The 17B run does not change the energy path.

**`src/mmc/run.rs` unit tests** (private drain/finish helpers; run with `--lib mmc::run`):

| Test | Assertion |
| --- | --- |
| `mmc_break_warnings_both_guards_drain_once` | A pending set with both the zero-energy and zero-sum bits is drained at one boundary, emits both guard kinds once (`break_warnings == 2`), and clears the set; neither bit is coalesced. |
| `mmc_entry_equilibrium_drains_pending_warning_and_samples` | With `terminal_equilibrium` set and a pending zero-energy bit (test-only private-field setup), the entry `finish` drains the warning exactly once (`summary.break_warnings == 1`), appends the final sample (`energy_sample_count == 1`), writes one `"equilibrium"` final state, and calls `on_finish` once. This covers the direct-cycle entry-finish warning/sample edge that S-6 identifies. |

**`tests/mmc_statistics.rs`** (samples, counters, dump):

| Test | Assertion |
| --- | --- |
| `mmc_energy_samples_are_monotonic_and_mean_correct` | Samples have increasing `mcs`; the sample mean satisfies `mean × (mcs_i - mcs_{i-1}) ≈ E_i - E_{i-1}` (the net accepted delta equals the lattice-energy change); a final sample exists. The sample vector capacity is preallocated. |
| `mmc_energy_samples_zero_accepted_stay_finite` | The shipped `[1,0,1]` lattice under a time limit or cancellation reaches a terminal boundary with `mcs = 0`; the final sample mean is exactly `0.0`, the lattice energy is finite, and the summary mean is finite. No `NaN` or infinity reaches the snapshot. |
| `mmc_energy_samples_cap_is_checked_before_allocation` | A low `max_energy_samples` with a periodic interval returns exit 12 before the sample allocation. |
| `mmc_statistics_acceptance_rate_and_state_shape` | `acceptance_rate = accepted / attempts`; statistics attempts/accepted/rejected/blocked equal the context and per-particle sums; `skip`/`start_unstable`/`end_unstable` are zero. |
| `mmc_statistics_dump_uses_na_for_kmc_only_fields` | The dump starts with `<STATISTICS_DUMP>`, contains the `n/a` pre-run/simulated-time/per-cycle/normalization lines, contains one per-particle line, and contains no `NaN`/`inf`. |
| `mmc_statistics_dump_pins_numeric_format` | A synthetic summary (`mcs = 50`, `target_mcs = 200`, `wall_time_s = 12.0`, zero lattice energy) pins the exact lines `Status => Completion               : 50 / 200 (+2.500e+001%)`, `Time => Program running            : P00DT00H00M12S`, `Energy => Lattice                  : +0.000000000000e+000`, and one exact per-particle line. The formatter is `scientific`/`percent_scientific` (12 fractional digits, three-digit signed exponent); completion/acceptance use the spec-18 `+5.000e+001%` form. |
| `mmc_statistics_dump_reports_equilibrium_and_completed_reasons` | An `EquilibriumReached` summary renders `"equilibrium"`; a `Completed` summary renders `"completed"`; both exit 0. This is the `solver.json`/dump contract pin (Step 19 writes it). |

**`src/mmc/statistics.rs` unit tests** (private accumulator; run with `--lib mmc::statistics`):

| Test | Assertion |
| --- | --- |
| `mmc_sample_rejects_non_finite_accumulator` | A test-only non-finite `delta_sum`/`delta_compensation` before a sample returns exit 13 and emits no sample; a finite accumulator still samples. |

**`tests/mmc_allocation.rs`** (existing counting allocator binary):

| Test | Assertion |
| --- | --- |
| `a_loop_of_accepted_mmc_cycles_allocates_nothing` | Existing 17A proof: the 17B statistics and optional break path add no allocation to `run_cycle`. |
| `a_full_mmc_run_with_noop_seams_allocates_nothing` | After `MmcEngine::new`, a warning-free run with no-op sink/progress, a `ManualClock`, and a preallocated sample vector observes zero allocations for the run loop, samples, summary, and progress values. A recording sink, a tracing subscriber at a warning boundary, or an error path is excluded. |

The existing `mmc_cycle.rs`, `mmc_energy.rs`, and the KMC `kmc_cycle`, `kmc_run`, `kmc_run_writes`,
`kmc_run_real`, `kmc_resume`, and `kmc_allocation` suites are the regressions for the unchanged cycle/energy and
the promoted `Clock`/`TargetCursor`. `kmc_allocation` is run in isolation per the known-flake rule in
`gates.md`; a flake is not a waiver.

### 9.2 Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --lib mmc::break_check
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --lib mmc::run
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --lib mmc::statistics
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_break_check
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_run
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_statistics
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_allocation
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_cycle
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_energy
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_cycle
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_run
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_run_writes
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_run_real
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_resume
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_allocation
cargo fmt --manifest-path src/rust/Cargo.toml -p mocassin-solver -- --check
cargo clippy --manifest-path src/rust/Cargo.toml -p mocassin-solver --all-targets -- -D warnings
```

The final freeze uses one `./tools/verify.sh all --require` after merging current `main`; the design freeze uses
`./tools/verify.sh docs --require` only.

### 9.3 Guard-removal evidence

At least one test fails if a guard is removed:

- `mmc_break_check_zero_sum_guard_skips_flat_nonzero_energy` fails if the exact-zero-sum guard is removed: a
  nonzero lattice energy of `1.0`, tolerance `1.0`, and deltas `[0.5, -0.5]` would satisfy the original
  `threshold >= |sum|` inequality and return `Checked { equilibrium: true }` instead of `ZeroSumSkipped`.
- `mmc_break_check_zero_energy_guard_skips_and_warns_once` fails if the zero-energy floor is removed: the check
  would return `ZeroSumSkipped` or `Checked` instead of `ZeroEnergySkipped`, and no zero-energy warning would be
  queued.

The tests use independent literals and the public `BreakCheck` interface; they do not recompute the ring sum with
the implementation’s helper.

## 10. Non-goals

- 17C/Step 18 `.mcs` schema, MessagePack writer/reader, atomic I/O, state hash, `FileStateSink`/`FileStateSource`,
  and MMC resume.
- Spec 19 CLI/HPC, job folders, signals, `solver.json` writing, stdout/`stdout.log` wiring, and extensions.
- KMC behaviour, normalization, time, field, trackers, histograms, or rate weighting.
- GUI run monitoring and MMC result evaluation/transport values.
- New dependencies, format/schema/signature/manifest changes, context memory-plan fields, or gate weakening.
- Any scientific change to the 17A proposal, acceptance, energy, or state application.
- Any new “no progress” abort. A job with no accepted swaps and no time/rate limit does not terminate; the caller
  must set a limit or cancel. This is the documented MMC contract, not a hidden fallback.

## 11. Risks and mitigations

| Risk | Mitigation | Owner |
| --- | --- | --- |
| Break check too aggressive | Configurable tolerance, sliding `L`/`I`, explicit original inequality, zero-energy and exact-zero-sum guards, and the named break tests | Builder; reviewer checks the guard tests |
| Flat-landscape false equilibrium | Zero-energy floor and exact-zero-sum guard; `mmc_break_check_zero_sum_guard_skips_flat_nonzero_energy` fails if the guard is removed | Builder |
| Abort-buffer ambiguity | Fixed ring, accepted-swap-only records, oldest-to-newest sum, explicit `L`/`I` units, and the interval tests | Builder |
| Statistics drift | Fixed-order ring sum; compensated accepted-delta accumulator; preallocated samples; energy-difference mean test | Builder |
| MMC/KMC divergence | Shared `Clock`/`TargetCursor`/`EnergyEngine`/context; separate engines and seams; KMC regression tests | Builder/reviewer |
| Sample-vector allocation or cap bypass | Checked plan before `Vec::with_capacity`; `max_energy_samples`; counting allocator | Builder |
| Warning emission inside the cycle | `BreakCheck` is pure; `run_cycle` only queues; `run` drains at boundaries and on the error path; boundary test | Builder |
| Zero-accepted mean is `NaN` | Explicit `0.0` rule; finite-lattice-energy check; `mmc_energy_samples_zero_accepted_stay_finite` | Builder |
| Wall-clock flakiness | `ManualClock`/`StepClock`; block-boundary aborts; deterministic summaries in tests | Builder |
| Direct-cycle/run interaction | `AlreadyCompleted` and terminal-equilibrium entry checks; no second run contract | Builder/reviewer |
| State-snapshot scope creep | Snapshot only; no `.mcs`/writer/reader/solver.json in 17B | Builder/lead |
| KMC regression from the shared moves | Re-export `Clock`; preserve `TargetCursor` behaviour; run `kmc_cycle`, `kmc_run`, `kmc_run_writes`, `kmc_run_real`, `kmc_resume`, and isolated `kmc_allocation` | Builder/reviewer |

## 12. Normative pages the implementation change updates

The design note is deleted before the merge; the settled decisions must live in the normative pages:

- `dev/docs/specifications/spec-17-mmc-engine.md`: the 17B implementation status; the `run` signature and entry
  checks; the block/goal/abort grammar; the exit-code table; the break-check `L`/`I` sliding semantics, the
  zero-energy floor and O-4 exact-zero-sum guard, the two-bit warning queue and block-boundary emission; the
  energy-sample cadence and empty-denominator rule; the statistics/dump layout with `n/a` fields; the separate
  state/progress seams; the no-KMC-fields snapshot and the Step 18 boundary; the determinism/allocation
  guarantees; and the 17B test strategy.
- `AGENTS.md` §1: the current-state sentence after 17B (MMC run loop and instrumentation implemented; the
  `.mcs` writer/reader and Step 19 run path remain next).
- `dev/docs/development/solver-architecture.md`: the MMC 17B paragraph, the `mmc/` module layout, the promoted
  `clock.rs`/`write_targets.rs`, the separate seams, and the Step 18 boundary.
- `dev/docs/development/code-structure.md`: the `mmc/` module files and the promoted crate-level modules.
- The KMC imports/comments for the moved `Clock`/`TargetCursor`; no KMC behaviour change.
- `dev/docs/specifications/spec-18-tracking-statistics-and-state-writer.md` is not changed by this engine change:
  the MMC `.mcs` shape/reader amendment belongs to 17C/Step 18. The Step 18 `acceptedDeltaEv` and `abortReason`
  fields consume the finite sample mean and `MmcAbort::reason()`; the engine contract satisfies spec 18's
  no-NaN/no-infinity acceptance without a spec-18 change here.
- `dev/docs/specifications/data-contracts.md` is not changed by 17B. Its `metadata.totalGoal` statement already
  reads `0 for MMC`; 17B keeps that value and does not write `target_mcs` there. If 17C/Step 18 changes it, that
  change owns the data-contract amendment and its review.
- No new ADR is required for O-4: it is a break-check stop-policy deviation, fully specified in spec 17 and
  reversible by removing the guard. A future change to the inequality or a scientific proposal change needs an
  ADR.

`GLOSSARY.md` is not changed; the spec-17 and spec-18 wording is sufficient for “MMC exchange”, “equilibrium
break”, and “energy sample”.

## 13. Spec-18 pieces consumed versus added

| Spec-18 piece | 17B use |
| --- | --- |
| `EnergySample` keys `mcs`, `latticeEnergyEv`, `acceptedDeltaEv` | Consumed by `MmcEnergySample` and the snapshot. 17B adds the in-memory value only. |
| `metadata.abortReason` vocabulary, including `"equilibrium"` | Consumed by `MmcAbort::reason()` and the dump; Step 18/19 write it. |
| `metadata.wallTimeS` | Consumed from `MmcStateSnapshot.wall_time_s`. |
| `metadata.simulatedTimeS = 0` for MMC | Consumed from the context `time_s = 0`; 17B never advances time. |
| `metadata.kind = "mmc"`, `phase = "run"`, `targetMcsp`, `totalGoal = 0` for MMC, `mcsCount`, `cycleCount`, `latticeEnergyEv` | Available from the snapshot context and goals; Step 18 writes them. `target_mcs` stays a progress/statistics value and is not `totalGoal` (data-contracts says 0 for MMC). |
| `prerunGoal = 0`, `normalizationFactor = 1`, `rawMax = 0`, `electricFieldVm = 0` for MMC | MMC has no pre-run, normalization, RawMax, or field; Step 18 writes the fixed MMC values. |
| `breakTolerance`, `breakSampleLengthMcsp`, `breakSampleIntervalMcsp`, `resultSampleMcsp` | Available in `context.job.settings`; whether Step 18 writes them is a Step 18 schema decision. 17B does not add a schema field. |
| Six-field `counters` | Consumed from `context.counters.per_particle`; MMC's `startUnstable`/`endUnstable` stay zero. |
| KMC-only `globalTrackers`, `mobileTrackers`, `staticTrackers`, `mobileMapping`, `jumpStatistics` | Absent or empty for MMC; the MMC snapshot has no such fields. |
| No `NaN`/infinity in the dump/state | Enforced by finite checks and the zero-denominator rule; tested. |
| `.mcs` writer/reader, state hash, `FileStateSink`/`FileStateSource`, resume payload | **Not consumed in 17B.** 17C/Step 18 owns them; 17B only supplies the snapshot. |

Added by 17B, not present in spec 18: `MmcStatistics`, `MmcEnergySample`, `BreakCheck`/`BreakStatus`/
`BreakWarnings`, `MmcProgress`/`MmcProgressSink`, `MmcStateSink`/`MmcStateSnapshot`/`MmcStateSinkError`,
`MmcEngine::run`, the populated `MmcSummary`, `MmcError::StateSink`, and `format_statistics_dump`.

## 14. Open questions for the design reviewer

These are review focus points; each has a chosen answer above, not an unresolved contract.

1. **`BreakCheck` visibility.** It is public because spec 17 names it and the exact ring/guard behaviour needs
   direct evidence. Is a public pure policy module acceptable, or should it be crate-private with unit tests only?
2. **Shared `Clock`/`TargetCursor` move.** It touches KMC files without changing KMC behaviour. Are the
   `kmc_cycle`, `kmc_run`, `kmc_run_writes`, `kmc_run_real`, `kmc_resume`, and isolated `kmc_allocation`
   regressions sufficient for the reviewer?
3. **Dump ownership.** 17B adds the pure `format_statistics_dump`; Step 19 owns stdout and `solver.json`. Is
   that split the intended one, or should all output wait for spec 19?
4. **Sample cap plan.** The plan is interval-based (`ceil((target_mcs + cycles_per_block) / S) + 2`) and rejects
   over-cap jobs at `new`. Is that the intended `max_energy_samples` semantics?
5. **Entry `AlreadyCompleted`/equilibrium.** `run` checks both at entry to make direct `run_cycle` interactions
   explicit. Is the exit 18/0 and no-write/one-final-write distinction correct?
6. **No accepted swaps without a limit.** 17B documents an unbounded run rather than inventing a “no progress”
   abort. Confirm that is the intended MMC contract.
7. **Counter ownership.** The context per-particle counters stay authoritative; `MmcStatistics` mirrors the
   aggregate counters for the rate and cross-checks. Confirm that is not a second source of truth.

## 15. Freeze checklist

1. Freeze this design note (this commit). No production code, tests, or other documentation are part of it.
2. One fresh design review writes `.tmp/reviews/17b-mmc-run-loop.md`; a Blocker or Major is fixed at a new
   frozen design commit and a fresh review.
3. Implement 17B only after the design review: `mmc/{run,break_check,statistics,progress,sink}.rs`, the
   `engine.rs` fields/`run_cycle` additions, the promoted `clock.rs`/`write_targets.rs`, the tests, and the
   normative pages in §12.
4. Merge current `main` into the change branch, run `./tools/verify.sh all --require` once, and freeze the
   completion commit.
5. One fresh completion review; the note is deleted before the merge. No merge, tag, or push of `main` is
   performed by the builder.

## 16. Design-review resolution map

This revision resolves the first design review's findings without changing 17B scope.

| Finding | Resolution | Note section | Named evidence |
| --- | --- | --- | --- |
| **S-1 Major** — cycle-error/error-path and entry-finish paths had no named evidence | Added the missing run-path contract tests for exit 12, exit 13, error-path sink exit 16, normal-final sink exit 16, entry equilibrium, and `AlreadyCompleted.on_finish` | §4.1, §4.4(6), §4.5, §4.6, §9.1 | `mmc_run_cycle_error_writes_one_final_error_state`, `mmc_run_numerical_error_writes_final_error_state`, `mmc_run_error_path_sink_failure_exits_16`, `mmc_run_final_write_sink_failure_exits_16`, `mmc_run_direct_cycle_equilibrium_entry_writes_final`, `mmc_run_already_completed_calls_on_finish_once` |
| **S-2 Minor** — zero tolerance was both disabled and exit 12 | Fixed the contract: job `None`/`Some(0)` disables and never calls `BreakCheck::new(0.0)`; the public enabled-policy `new` rejects zero | §5.1, §5.5, §9.1 | `mmc_run_zero_tolerance_disables_break_check`, `mmc_break_check_new_rejects_zero_tolerance`, `mmc_break_check_rejects_invalid_window_or_floor` |
| **S-3 Minor** — `totalGoal = target_mcs` contradicted data-contracts | Corrected to `totalGoal = 0` for MMC; `target_mcs` stays a progress/statistics value; no 17B data-contract change | §7.2, §12, §13 | `data-contracts.md` `totalGoal ... 0 for MMC`; no 17B metadata change |
| **S-4 Minor** — real two-site O-4 claim had no named test | Added a real populated-MMC run with an even-`L` alternating window that hits O-4 and completes | §5.5, §9.1 | `mmc_run_real_two_site_zero_sum_guard_warns` |
| **T-1 Minor** — dump formatting was not pinned | Defined completion percent, duration, acceptance percent, and `fmt_scientific` precision/exponent, and asserted exact lines | §6.4, §9.1 | `mmc_statistics_dump_pins_numeric_format` |
| **S-6 Minor** — entry equilibrium did not state warning drain/final sample | Entry equilibrium now uses the same `finish` helper: drains pending warnings and appends the final sample | §4.1(3), §4.6, §5.4, §6.2, §9.1 | `mmc_run_direct_cycle_equilibrium_entry_writes_final`, `mmc_entry_equilibrium_drains_pending_warning_and_samples` |
| **S-5 Note** — no real-package 17B run | Accepted via the real populated-MMC run; the `msl-v1` ceria fixture has only KMC jobs, so a ceria MMC run is not invented | §9.1 | `mmc_run_real_two_site_zero_sum_guard_warns` |
| **S-7 Note** — snapshot “no KMC fields”/`kind` wording | Reworded as an MMC snapshot over a context whose `kind` is `Mmc`, with empty/zero KMC arenas; no snapshot `kind` field | §7.1, §9.1 | `mmc_state_snapshot_has_no_kmc_fields` |
| **T-2 Note** — KMC regression set omitted `kmc_run_real`/`kmc_allocation` | Added both to the focused commands and risk/regression set; `kmc_allocation` runs isolated per `gates.md` | §9.1, §9.2, §11 | `kmc_run_real`, `kmc_allocation` commands |
| **S-8 Note** — compensated accumulator had no finite check | Added the finite accumulator/mean check before sampling (exit 13) | §6.2, §6.3, §9.1 | `mmc_sample_rejects_non_finite_accumulator` |

No finding is rejected. The scope remains 17B only: no 17C/Step 18 `.mcs` writer/reader/resume, no spec-19
CLI/HPC, no KMC behaviour change, and no new dependency.
