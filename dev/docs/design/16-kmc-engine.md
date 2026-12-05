# Design 16 — Kinetic Monte Carlo Engine

Status: design-review, frozen before implementation. This is a **design-only** change. It changes no production
code, no test, and no package format. The design note is deleted before the merge; the normative decisions below
remain in the amended specification pages.

## 1. Scope and non-goals

In scope:

- one `mocassin-solver::kmc` module and its public library surface;
- the KMC cycle state machine: selection, path/rule lookup, exact occupation pre-check, frequency pre-check,
  energy/acceptance, all six outcomes, counters, state commit, pool update, time advancement;
- live tracker values and jump histograms, built on the Step 18 data contract but updated by Step 16;
- the pre-run and RawMax normalisation, the block loop, `writeOutCount`, aborts, progress/ETA, cancellation, and
  the state-write decision points;
- the persistence seam (`StateSink`/`StateSnapshot`) and the resume hand-off (`KmcResumeState`) that Step 18 and
  Step 19 plug into;
- the tests, benchmark entry, and documentation amendments listed in §9 and §10.

Out of scope:

- the `.mcs` schema, MessagePack writer, reader, atomic file I/O, state hash, and full resume validation (Step 18);
- the production `mocassin-sim` run path, job folders, signals, logs, `solver.json`, batch/HPC, and extensions
  (Step 19);
- any `.msl`/payload/compiler change, new external Rust crate, or context memory-plan entry for the engine's
  live statistics;
- MMC (Step 17), evaluation (Step 20), and plotting (Step 21).

### 1.1 Settled owner decisions

These are fixed and are not re-opened by this design:

| # | Decision |
| --- | --- |
| 1 | Step 16 lands first with a narrow seam to Step 18. 16 owns the engine and live tracker/histogram updates; 18 owns the `.mcs` schema, writer, reader, and completes resume. |
| 2 | `RawMax` uses the original back-jump-safe rule (skip a raw forward value above 1.0, update with the raw value, and also update with `exp(-b10)` when the forward barrier is below the reverse barrier). The raw value is considered on every energy-evaluated pre-run cycle; `K_auto` is recomputed after each pre-run chunk. |
| 3 | The rate abort is in **MCS/s**, not the original cycles/s. This is the deliberate correction. |
| 4 | `writeOutCount = 0` writes only the final main state; `N > 0` writes `N` evenly spaced intermediate main states plus the final state. Resume follows the writes. Pre-run, `NoSaving`, and the final-write guarantee are specified in §5 and §6. |
| 5 | Step 16 is library-only. It does not add the production `mocassin-sim` run path; Step 19 owns it. The state sink is designed so 19 wires file paths. |
| 6 | The process is design-review with a persisted design block, then implementation in three reviewable slices (§9). |

No ADR is required for these decisions. If the design reviewer finds one that is hard to reverse, the builder
reports it instead of writing an ADR in this change.

## 2. Module and public surface

The code lives in `src/rust/crates/mocassin-solver/src/kmc/`:

```text
kmc/mod.rs        re-exports
kmc/engine.rs     KmcEngine, KmcOptions, run/run_cycle orchestration
kmc/outcome.rs    KmcOutcome, SelectedJump, CycleOutcome, KmcSummary, KmcAbort, KmcGoals
kmc/error.rs      KmcError and the exit-code mapping
kmc/rules.rs      the per-collection StateCode0 rule index and frequency factors
kmc/selection.rs  pool draw and the rule/path/occupation checks
kmc/statistics.rs StatisticsCollector, JumpHistogram, JumpStatistics, tracker values
kmc/sink.rs       StateSink, StateSnapshot, StatePhase, StateSinkError
kmc/progress.rs   ProgressSink, KmcProgress, KmcPhase
kmc/clock.rs      Clock, SystemClock
kmc/trace.rs      TraceSink, CycleTrace
```

`KmcEngine` is constructed once per run. It stores the mutable context, a cheap `Arc` clone of the validated
`ParameterizedModel`, a copy of the job settings, the precomputed rule index, the live statistics, the
compensated-time residual, and an optional trace sink. The `Arc` clone is the borrow-splitting device: rule and
direction data are read through the engine's own `Arc`, while `EnergyEngine::new(&mut *self.ctx)` gets the one
mutable context borrow. No struct holds both the context and an `EnergyEngine`.

```rust
pub struct KmcEngine<'a> {
    ctx: &'a mut SimulationContext,
    model: Arc<ParameterizedModel>,
    settings: JobSettings,
    rules: RuleIndex,
    goal: KmcGoals,
    stats: StatisticsCollector,
    time_compensation: f64,
    trace: Option<&'a mut dyn TraceSink>,
    terminal_zero_selectable: bool,
}

impl<'a> KmcEngine<'a> {
    pub fn new(ctx: &'a mut SimulationContext, options: KmcOptions<'a>) -> Result<Self, KmcError>;
    pub fn run_cycle(&mut self) -> Result<KmcOutcome, KmcError>;
    pub fn run(
        &mut self,
        cancel: &AtomicBool,
        progress: &mut dyn ProgressSink,
        state_sink: &mut dyn StateSink,
        clock: &dyn Clock,
    ) -> Result<KmcSummary, KmcError>;
    pub fn context(&self) -> &SimulationContext;
    pub fn statistics(&self) -> &StatisticsCollector;
    pub fn goals(&self) -> KmcGoals;
}
```

`KmcOptions`:

```rust
pub struct KmcOptions<'a> {
    /// Default true. Forced false when the job carries `deterministic`.
    pub frequency_precheck: bool,
    /// Default true. Forced false when the job carries `noJumpLogging`.
    pub jump_logging: bool,
    /// Default 256 MiB. Checked before the live statistics allocate; over-cap is exit 12.
    pub max_statistics_bytes: u64,
    /// Off by default; a test/debug sink, never production output.
    pub trace: Option<&'a mut dyn TraceSink>,
    /// Required exactly when the context origin is `Resumed`; absent for a fresh context.
    pub resume: Option<KmcResumeState>,
}
```

### 2.1 Error-capable cycle interface

The specification's old `run_cycle(&mut self) -> KmcOutcome` is not implementable: path resolution, the exact
occupation check, transition energies, cluster lookup, field evaluation, and state application can all return
`ContextError` (exit 12 or 13). A non-`Result` interface would have to panic or hide those errors, which would
violate the solver exit contract and leave the caller unable to save the pre-error state.

The design therefore chooses:

```rust
pub fn run_cycle(&mut self) -> Result<KmcOutcome, KmcError>;
pub fn run(...) -> Result<KmcSummary, KmcError>;
```

`KmcError` is deliberately small:

```rust
#[derive(Debug, thiserror::Error)]
pub enum KmcError {
    #[error(transparent)]
    Context(#[from] ContextError),          // 12, 13, or 15 from the context contract
    #[error("KMC invariant violated: {what}")]
    Invariant { what: &'static str },       // 13
    #[error("state sink failed: {0}")]
    StateSink(StateSinkError),              // 16
}
```

`KmcError::exit_code()` delegates to `ContextError::exit_code()` for `Context`, returns 13 for `Invariant`, and
16 for `StateSink`. A run-time limit abort and a cancellation are **not** Rust errors: they are normal
`KmcSummary` values with `KmcAbort::TimeLimit`, `RateLimit`, or `Cancelled`.

`mocassin-types::ExitCode` gains `AlreadyCompleted = 18`. Step 16 adds and tests that one variant; exit 17 remains
Step 19's extension error. The architecture table and the specification's exit table are amended in §10.

### 2.2 Outcome and summary types

```rust
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum CycleOutcome {
    Accepted,
    Rejected,
    Skipped,
    SiteBlocked,
    StartUnstable,
    EndUnstable,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct SelectedJump {
    pub env: EnvId,
    pub position: PositionId,
    pub particle: ParticleId,
    pub relative_direction: u32,
    pub direction: JumpDirectionId,
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct KmcOutcome {
    pub kind: CycleOutcome,
    pub selected: SelectedJump,
    pub rule: Option<RuleId>,
    pub energies: Option<TransitionEnergies>,
    pub time_advance_s: f64,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum KmcPhase { Prerun, Main }

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum KmcAbort {
    Completed,
    AlreadyCompleted,
    TimeLimit,
    RateLimit,
    Cancelled,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct KmcGoals {
    pub pre_run: u64,
    pub main: u64,
    /// Rounded-up pre-run + pre-reset main; only the block-size source.
    pub initial_total: u64,
    pub cycles_per_block: u64,
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct KmcSummary {
    pub abort: KmcAbort,
    pub phase: KmcPhase,
    pub cycles: u64,
    pub mcs: u64,
    pub simulated_time_s: f64,
    pub wall_time_s: f64,
    pub mcs_rate: f64,
    pub cycle_rate: f64,
    pub goals: KmcGoals,
    pub k_fix: f64,
    pub k_auto: f64,
    pub k_norm: f64,
    pub raw_max: f64,
    pub final_state_written: bool,
}

impl KmcSummary {
    pub fn exit_code(&self) -> ExitCode;
}
```

`KmcSummary::exit_code` maps `Completed -> 0`, `AlreadyCompleted -> 18`, `TimeLimit`/`RateLimit -> 14`,
`Cancelled -> 15`. `final_state_written` is false for `NoSaving` and for `AlreadyCompleted`.

### 2.3 Statistics

The live statistics are a concrete value, not a port: the live values are the behaviour under test, and there is
one production implementation plus the `NoJumpLogging` disabled construction. Tests do not mock the collector;
they inspect its public accessors. The substituted boundaries are the sink, progress sink, clock, and trace sink.

```rust
pub struct JumpHistogram {
    pub min_ev: f64,          // 0.0
    pub max_ev: f64,          // 5.0
    pub inverse_step: f64,    // 1000 / (max - min)
    pub underflow: u64,
    pub overflow: u64,
    pub bins: Vec<u64>,       // 1000
}

pub struct JumpStatistics {
    pub edge: JumpHistogram,              // raw sum E_i(S1)
    pub positive_conf: JumpHistogram,     // positive S2 - S0
    pub negative_conf: JumpHistogram,     // |negative S2 - S0|
    pub total: JumpHistogram,             // barrier_forward incl. field
    pub accepted_count: u64,
}

pub struct StatisticsCollector {
    // private: global/mobile/static tracker values, optional jump statistics
}

impl StatisticsCollector {
    pub fn global(&self) -> &[[f64; 3]];
    pub fn mobile(&self) -> &[[f64; 3]];
    pub fn static_(&self) -> &[[f64; 3]];
    pub fn jump_statistics(&self) -> Option<&[JumpStatistics]>;
}
```

`StatisticsCollector::new(ctx, jump_logging)` allocates all three tracker arrays once from the context index
space and, only when `jump_logging` is true, one `JumpStatistics` per global tracker with 1000 bins each.
`NoJumpLogging` allocates no histogram storage and records no accepted counts. Trackers still update because
they feed evaluation; only the jump statistics are disabled.

The live statistics are outside the context memory plan, so the engine adds a fail-closed pre-allocation check.
The planned bytes are `24 * (global + mobile + static)` for the tracker arrays plus, when logging is enabled,
`4 * (1000 * 8 + 40) = 32,160` bytes per global tracker (four histograms, their headers, under/overflow, and the
accepted count). The sum is computed in checked `u64` and compared with `KmcOptions::max_statistics_bytes`
(default 256 MiB) before the first statistics allocation. An over-cap job returns
`ContextError::LimitExceeded { what: "KMC statistics bytes" }` (exit 12), never a partial allocation. This is a
data/representation error, not a run-time limit abort. `NoJumpLogging` removes the histogram term, so a
histogram-heavy job can run with logging disabled.

`TransitionEnergies` gains a `raw_s1()` accessor, because the edge histogram records raw S1 (spec-15 §2):

```rust
impl TransitionEnergies {
    pub fn raw_s1(&self) -> f64 {
        self.s1 - self.s0 - 0.5 * (self.s2 - self.s0)
    }
}
```

The tracker values are data-contract values (spec-18), implemented live here. `tracker_order[i]` is the
pre-state global tracker index for path node `i`; `0xFF` means no global tracker. It is a **global** index, not a
mobile-tracker permutation. Mobile identity follows the committed particle move (the same state-code movement
that permutes the context's `lattice.mobile_tracker`). The live id-to-environment mapping is
`ctx.trackers.mobile_positions`, updated by `apply_state_change` for the path nodes.

### 2.4 Persistence, progress, clock, and trace seams

```rust
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum StatePhase { Prerun, Main }

pub struct StateSnapshot<'a> {
    pub phase: StatePhase,
    /// The `.mcs` metadata value: running, prerun, completed, timeLimit, rateLimit, cancelled, error.
    pub abort_reason: &'static str,
    pub is_final: bool,
    pub goals: KmcGoals,
    pub context: &'a SimulationContext,
    pub statistics: &'a StatisticsCollector,
}

pub trait StateSink {
    fn write(&mut self, snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError>;
}

pub struct StateSinkError { pub message: String }

pub struct KmcProgress {
    pub phase: KmcPhase,
    pub mcs: u64,
    pub goal: u64,
    pub cycles: u64,
    pub elapsed_s: f64,
    pub simulated_time_s: f64,
    pub mcs_rate: f64,
    pub cycle_rate: f64,
    pub eta_s: Option<f64>,
    pub k_norm: f64,
    pub raw_max: f64,
}

pub trait ProgressSink {
    fn on_progress(&mut self, progress: &KmcProgress);
    fn on_finish(&mut self, summary: &KmcSummary);
}

pub trait Clock {
    fn elapsed(&self) -> Duration;
}

pub struct SystemClock { /* Instant origin */ }
impl SystemClock { pub fn new() -> Self; }
impl Clock for SystemClock { /* Instant::now() - origin */ }

pub struct CycleTrace {
    pub rng_before: RngStateV1,
    pub selected: SelectedJump,
    pub rule: Option<RuleId>,
    pub energies: Option<TransitionEnergies>,
    pub outcome: CycleOutcome,
    pub time_advance_s: f64,
    pub mcs: u64,
}

pub trait TraceSink {
    fn record(&mut self, trace: &CycleTrace);
}
```

`KmcEngine::new` rejects a `Resumed` context without `KmcOptions::resume` and a fresh context with one; both are
`ContextError::InvalidInput` (exit 12). This prevents a silent zeroing of live statistics on resume.

The state sink is the 16/18 seam. Step 16 decides **when** to write and passes a borrowed, engine-owned snapshot.
Step 18 adds the `mocassin-state` schema/writer/reader and a `FileStateSink` adapter **inside `mocassin-solver`**
(the state crate does not depend on the solver), which converts this snapshot to the wire document and writes it
atomically. Step 19 constructs the adapter with the job-folder paths and owns `--no-state`, signals, and logging.
Tests in Step 16 pass a recording sink, a failing sink, or a no-op sink; they never inspect `.mcs` bytes.

## 3. One cycle

`run_cycle` is single-attempt, deterministic, and allocation-free on the success path. It may allocate only while
constructing an error value or while a caller-supplied trace sink records.

1. **Precondition.** If `ctx.kind != Kmc`, return `Context(InvalidInput)` (12). If the previous accepted
   transition left `selectable_jump_count == 0` (`terminal_zero_selectable`), return
   `Context(NoSelectableJumps)` (12). If `selectable_jump_count == 0` for any other reason, return the same error.
2. **Trace capture.** When a trace sink is installed, export `ctx.rng.export_state()` before the first draw.
3. **Selection.** Draw `r = ctx.rng.next_bounded(selectable)` where `selectable` is the checked `u32` conversion
   of `ctx.pools.selectable_jump_count` (the context limit keeps it at or below `u32::MAX`). Walk pools in
   ascending `direction_count`; `weight = members.len() * direction_count`. Subtract `weight` until `r < weight`;
   then `member = members[r / direction_count]`, `rel = r % direction_count`. The pool member is
   `(env, particle)`. If `ctx.lattice.particle(env) != particle`, the pool is stale: remove the stale member with
   `ctx.set_selectable(env, particle)` and retry the draw. This is an invariant repair, not a normal path; a
   zero count after repair is `NoSelectableJumps`. Selecting consumes exactly one `next_bounded` call on the
   normal path (plus any Lemire rejection words inside it).
4. **Direction.** `position = ctx.dimensions.position_of(env)`; `direction = ctx.direction_for(position, particle,
   rel)`, which already filters to the job simulation's active collections. `None` is an internal invariant (13):
   the pool count and the active-direction mapping disagree.
5. **Path and rule.** Resolve the direction's path at `env` with the shared `resolve_node` rule and pack the
   current particles into a six-bit-per-node `StateCode0`. Look up the active collection's `StateCode0 -> rule`
   index. No entry is `SiteBlocked`; there is no error, no energy work, no exact check, no frequency draw. The
   compiler rejects ambiguous codes; a duplicate in the index is exit 12 at engine construction.
6. **Exact occupation pre-check.** Resolve the rule path once with the shared `resolve_rule_path` helper (the same
   helper `EnergyEngine` uses, so the two cannot disagree). For every path node and every particle in the rule's
   `state0`, `state1`, and `state2`, check `particle == 0` or `ctx.allowed_mask_of(node)` contains
   `1 << particle`. A mismatch is `InvalidInput { what: "rule occupation" }` (12), not `SiteBlocked` and not a
   skip. The selected direction and its path make the check exact: a rule valid only along its own direction is
   not rejected. This check runs before the frequency pre-check so a data error cannot be masked by a random
   skip.
7. **Frequency pre-check.** Each rule has a precomputed `frequency_factor = rule.frequency_hz / nu_max`. When the
   pre-check is enabled and `frequency_factor < 1 - 1e-12`, draw `u = ctx.rng.next_f64()`; if `u > factor`,
   increment the selected particle's `skip`, increment `cycles`, advance time by the current `dt`, and return
   `Skipped` with no energies. Otherwise continue. Disabled by `KmcOptions::frequency_precheck = false` and
   forced off by the `deterministic` job flag.
8. **Energy.** Compute `energies = EnergyEngine::new(&mut *self.ctx).transition_energies(env, direction, rule)`.
   The engine's own `Arc` supplies `rule`, so the mutable context borrow is unique. A `ContextError` propagates.
9. **Acceptance and outcome order.** Use the spec-15 acceptance kernel with `use_fast_exp`:
   `p_raw = acceptance_exponential(energies.barrier_forward, fast)`, `p_norm = p_raw * ctx.normalization.k_norm`.
   Classify in this exact order:
   1. `barrier_backward_no_field() <= 0.0` -> `EndUnstable`;
   2. `barrier_forward_no_field() <= 0.0` -> `StartUnstable`;
   3. otherwise draw `u = ctx.rng.next_f64()`; `p_norm >= u` -> `Accepted`, else `Rejected`.
   The acceptance draw occurs exactly once on the accepted/rejected path and not on either unstable path.
10. **Commit and live updates.** For `Accepted` and `StartUnstable`, capture the pre-state path particles,
    mobile ids, and stable/mobile flags in fixed `[_; 10]` scratch arrays; then call
    `EnergyEngine::apply_state_change`. Only after it succeeds, add movement and attempt statistics from the
    captured pre-state (the apply may fail on a cluster code; the state is then unchanged and the cycle returns
    the error without counters or tracker updates). For `Rejected` and `EndUnstable`, add attempt statistics
    without movement. `Skipped` and `SiteBlocked` record no histogram.
    - Movement is added for a path node when its pre-state particle is mobile and `direction.movement[i]` is
      non-zero, to the static tracker of `(cell, position, particle)` and the mobile tracker id of the pre-state
      environment. The global tracker is `rule.tracker_order[i]` when it is not `0xFF`. This is the original
      departure-point accumulation; the committed state change moves the mobile ids afterwards.
    - Attempt histograms use the pre-state path particle's `tracker_order[i]` global tracker, for every
      energy-evaluated outcome (accepted, rejected, start-unstable, end-unstable). A `0xFF` node records no
      histogram. This is the spec-18 attempt semantics, broader than the original's accepted/start subset.
      Accepted and start-unstable also increment that tracker's `accepted_count`.
    - Histogram values are in eV using `ctx.kt_ev()`: `edge = raw_s1`, `positive_conf = max(0, s2-s0)`,
      `negative_conf = max(0, s0-s2)`, `total = barrier_forward`.
11. **Counters and time.** `cycles` increments for every returned `Ok` outcome. The per-particle counter is the
    **selected start particle** for all six outcomes. `mcs` and `success` increment only for `Accepted`.
    Time advances by the `dt` captured at selection for every outcome except `StartUnstable`; the time sum is
    compensated (§4.3). `EndUnstable` advances time and changes no state.
12. **Post-commit invariants.** After `Accepted` or `StartUnstable`, compare the selectable count before and after
    the commit; if it changed, recompute `dt`. If the new count is zero, set `terminal_zero_selectable = true` and
    return `Ok(outcome)` for this cycle. The next `run_cycle` returns `NoSelectableJumps`; `run` stops immediately
    after this cycle with exit 12. This preserves the observable outcome of the transition that created the
    absorbing state while failing closed before an undefined draw.

| Outcome | State | `mcs` | Time | Trackers | Attempt histogram | Counter |
| --- | --- | ---: | --- | --- | --- | --- |
| `Accepted` | commit S2 | +1 | +dt | movement + accepted | yes | `success` |
| `Rejected` | none | 0 | +dt | no | yes | `rejected` |
| `Skipped` | none | 0 | +dt | no | no | `skip` |
| `SiteBlocked` | none | 0 | +dt | no | no | `blocked` |
| `StartUnstable` | commit S2 | 0 | 0 | movement + accepted | yes | `start_unstable` |
| `EndUnstable` | none | 0 | +dt | no | yes | `end_unstable` |

The post-commit `dt` refresh uses the current `K_norm`, `dof`, `nu_max`, and selectable count. `nu_max` and
`dof` are fixed at context construction. A non-finite or non-positive recomputed step is exit 13.

### 3.1 Zero selectable count

A zero selectable count after a state change is a model/data condition: the package permits a reachable state
with no outgoing transition. It is not a limit abort. The design fails closed with exit 12 rather than drawing
from zero or silently stopping. The state is fully committed, so the error path may write a final `run.mcs` with
`abort_reason = "error"` (unless `NoSaving`) before returning.

### 3.2 Trace

When a trace sink is installed, `run_cycle` records `CycleTrace` after the cycle. `rng_before` is the state before
the selection draw; `selected`, `rule`, `energies`, `outcome`, `time_advance_s`, and the cumulative `mcs` are
recorded. Trace is off by default and never changes the draw sequence, the state, or the counters. A trace sink
may allocate; the engine does not.

### 3.3 Allocation

The engine preallocates the rule index, frequency factors, statistics arrays, and tracer-independent scratch.
`run_cycle` success performs no heap allocation: no `Vec`, `String`, `format!`, `Box`, or collection growth; the
path and state scratch are fixed `[_; 10]` arrays. The counting-allocator test constructs the engine outside the
measured region and calls `run_cycle` in a loop. Errors and a caller-supplied trace sink are outside the proof.

## 4. Normalisation and pre-run

### 4.1 Goals

Let `m = ctx.lattice.mobile_count()` (the non-void environment count, validated by the context), and
`pre_run = ctx.goals.prerun` when the `use_prerun` flag is set, else 0. Let `main_base = target_mcsp * m` from
the validated context goals. The engine's effective goals are:

```text
main = main_base                      # before pre-run reset
main = main_base + overshoot          # after a pre-run reset
initial_total = round_up_100(pre_run + main_base)
cycles_per_block = max(1, initial_total / 100)
```

`pre_run == 0` and `main_base == 0` together are rejected by the context (`InvalidInput`, 12). If the pre-run is
skipped (`use_prerun` false or `pre_run_mcsp == 0`), the engine recomputes `initial_total` from `main_base`
because the context's rounded total includes the skipped pre-run. A `main_base` of zero after a skipped pre-run
is a completed run with no cycles; the engine returns `Completed` (fresh) or `AlreadyCompleted` (resumed) and
writes the final state.

`KmcGoals.pre_run`, `main`, `initial_total`, and `cycles_per_block` are exposed on the summary and the state
snapshot. The `.mcs` `prerunGoal` is the pre-run target; `totalGoal` is the effective **main-run completion
target** (`main`, including overshoot). The main goal, not the pre-run-plus-main sum, is what `mcs` is compared
to after the reset.

### 4.2 `RawMax` and the normalisation factors

`RawMax` starts at zero fresh and is **never reset** on resume or after the pre-run. The context stores
`k_fix`, `k_auto`, `raw_max`, and `k_norm`; the engine updates the latter three only during the pre-run.

For every energy-evaluated pre-run cycle (accepted, rejected, start-unstable, end-unstable; not skipped or
blocked):

```text
raw_forward = acceptance_exponential(b01, use_fast_exp)
if raw_forward <= 1.0:
    raw_max = max(raw_max, raw_forward)
if b01 < b10:
    raw_max = max(raw_max, acceptance_exponential(-b10, use_fast_exp))
```

`b01` and `b10` are the with-field barriers. The first update is skipped above 1.0, exactly as the original
`MC_CONST_JUMPLIMIT_MAX`; the second update is the original back-jump safety and can contribute when the forward
value was skipped above 1.0. `raw_max` is monotone. No `RawMax` update occurs in the main run.

After each pre-run chunk:

```text
k_auto = 1 / raw_max        if raw_max is finite and > 0, else 1
k_norm = k_fix * k_auto     if finite and > 0, else k_fix
```

A still-invalid `k_norm` is exit 13. A zero selectable count is exit 12. `K_auto`/`K_norm` are not recomputed on
every cycle; that would make `dt` change inside a chunk and change the deterministic sequence.

### 4.3 Time step and compensated time

```text
dt = dof * k_norm / (nu_max * selectable_count)
```

`dof = 2` when the `useDualDofCorrection` flag is set, else 1; `nu_max` is the context's validated active-rule
maximum or job cap; `selectable_count` is `ctx.pools.selectable_jump_count`. The engine recomputes `dt`:

- at construction;
- after each pre-run chunk when `K_norm` changes;
- after an accepted or start-unstable cycle when the selectable count changed.

The cycle captures `dt` at selection and advances time with that value; a state change in the same cycle does not
retroactively change its time step. The next cycle uses the refreshed value.

Time is accumulated with a Neumaier compensated sum held in the engine (`time_compensation`). The residual starts
at zero on a fresh or resumed run and is reset to zero after the pre-run reset. `ctx.time_s` is written on every
advance so observers and the state sink see the current total. The state file stores the rounded total; resume
starts a new compensation residual from it.

### 4.4 Pre-run chunks, reset, and `prerun.mcs`

With `pre_run > 0` and the flag enabled:

```text
chunk = max(1, pre_run / 100)
```

The engine runs chunks of `chunk` cycles and checks the pre-run goal after each chunk. This avoids the original
zero-chunk hang for pre-runs below 100 cycles. After each chunk:

1. recompute `k_auto`, `k_norm`, and `dt` (§4.2/§4.3);
2. write a `prerun.mcs` checkpoint through the sink with `phase = Prerun`, `abort_reason = "prerun"`,
   `is_final = false`, unless `NoSaving`;
3. emit progress;
4. evaluate cancellation, pre-run completion, timeout, and rate (in that order).

On pre-run completion (`mcs >= pre_run`):

1. `overshoot = mcs.saturating_sub(pre_run)`;
2. reset the context counters (`cycles = 0`, `mcs = 0`, all per-particle counters), `ctx.time_s = 0`, the engine
   time residual, and the collector's tracker values, histograms, and accepted counts;
3. `main = main_base + overshoot`; keep `RawMax`, `K_auto`, and `K_Norm`; recompute `dt` for the reset state;
4. clear the pre-run phase flag and enter the main loop.

`RawMax` is preserved by the reset. The last pre-run checkpoint remains the `prerun.mcs` source for a resumed
pre-run. A pre-run abort (timeout, rate, cancel, error) does **not** reset: it writes a final `prerun.mcs`
checkpoint with the current state and the terminal reason, and returns a summary with `phase = Prerun`. A resumed
state whose `mcs >= pre_run` performs the reset immediately and enters the main loop.

Pre-run checkpoints are not controlled by `writeOutCount`; they are the natural normalisation block and the
resume granularity (at most 100 writes). `NoSaving` suppresses them. A pre-run with `pre_run = 0` or
`use_prerun` off writes no `prerun.mcs` and does not reset.

## 5. Main loop, write-out, and aborts

### 5.1 Block loop

The main loop runs blocks of `cycles_per_block` cycle attempts. A block is a fixed number of **attempts**, not
accepted steps; the goal is in MCS. Completion is checked at block boundaries, so the run may overshoot the main
goal by at most one block of attempts. At the end of each block:

1. run `cycles_per_block` calls to the cycle state machine; a cycle error aborts the run;
2. read the clock once; compute `elapsed`, `block_duration`, `mcs_rate = mcs / elapsed`,
   `cycle_rate = cycles / elapsed`, and `eta = (main - mcs) / mcs_rate` when the rate is positive;
3. write an intermediate `run.mcs` if a write target is crossed (§5.2);
4. emit `ProgressSink::on_progress`;
5. evaluate aborts in the order cancellation, completion, timeout, rate (§5.3);
6. on a terminal abort, write the final state and return the summary.

The engine-side block loop allocates nothing. The sink may allocate; that is Step 18's implementation.

### 5.2 `writeOutCount`

`write_out_count = N` from the job settings controls the **main-run** write points:

- `N == 0`: no intermediate main writes; only the final state.
- `N > 0`: for `k = 1..=N`, target `t_k = floor(k * main / (N + 1))`. At a block boundary, if
  `mcs >= t_k` and `t_k > last_target` and `t_k < main`, write an intermediate `run.mcs` with
  `phase = Main`, `abort_reason = "running"`, `is_final = false`. Targets that collapse to zero, to the same
  value, or to the final goal are coalesced, so a run shorter than `N + 1` distinct MCS targets cannot produce
  more writes than there are distinct targets. A run with `N` distinct targets produces exactly `N` intermediate
  writes followed by the final write.
- The final write is always requested after the last block, even if the last block also crossed an intermediate
  target; it is a separate call with `is_final = true` and the terminal reason. It is the "final state" of the
  period and overwrites the same `run.mcs`.
- On resume, `last_target` is not stored: the engine takes the first `t_k > mcs` as the next target. Earlier
  targets are not rewritten. The latest file is the resume source.
- `NoSaving` suppresses all intermediate and final writes; `final_state_written = false`.
- `AlreadyCompleted` writes nothing; the existing completed file is the source.

Pre-run is governed by §4.4, not by `writeOutCount`. This scoping is the explicit pre-run-versus-main answer for
owner decision 4: a pre-run needs checkpoints at its normalisation chunks even when the main-run
`writeOutCount` is zero, because `RawMax`/`K_norm` and resume progress are only meaningful at those boundaries.

The final-write guarantee, unless `NoSaving`: completion, timeout, rate abort, cancellation, and a data/numeric
cycle error all attempt one final state write. A state-sink failure stops the run with exit 16; it is not retried.
`AlreadyCompleted` and `NoSaving` are the only non-error paths with no final write.

### 5.3 Aborts and exit codes

Abort checks run at block boundaries only, in this order:

1. **Cancelled.** The `AtomicBool` is loaded with relaxed ordering; a set flag stops before completion and writes
   the final state with reason `"cancelled"`, exit 15. Cancellation is checked between blocks, so a block may
   finish; there is no mid-block cancellation.
2. **Completed.** `mcs >= main` stops with reason `"completed"`, exit 0.
3. **Time limit.** `time_limit_s = Some(limit)` and `elapsed >= 1.0` and `elapsed + last_block_duration > limit`
   stops with reason `"timeLimit"`, exit 14. This is the original predictive ETA rule; it aborts after at least
   one second and can overshoot the limit by at most the block that was already running. `None` is unlimited.
4. **Rate limit.** `min_success_rate = Some(rate)` and `rate > 0` and `elapsed > 0` and
   `mcs as f64 / elapsed < rate` stops with reason `"rateLimit"`, exit 14. The rate is **MCS/s**, the deliberate
   correction of the original cycles/s comparison.

Completion wins over timeout and rate: the run reached its goal before the limit was evaluated. Cancellation wins
over everything because it is an explicit stop. There is no equilibrium abort in KMC.

`KmcSummary` carries the abort, phase, counters, time, wall time, rates, goals, normalisation, and write flag.
`KmcSummary::exit_code` maps as in §2.2. A `KmcError` maps through §2.1: context data 12, numerical/invariant 13,
sink 16.

## 6. Resume hand-off

Step 16 does not read or write `.mcs`. It consumes:

- the context's existing `ResumeState` (lattice, counters, cycles/mcs, time, normalisation, RNG, flags), which
  Step 14 validates and restores; and
- a new `KmcResumeState` supplied by Step 18/19:

```rust
pub struct LiveTrackerValues {
    pub global: Vec<[f64; 3]>,
    pub mobile: Vec<[f64; 3]>,
    pub static_: Vec<[f64; 3]>,
}

pub struct KmcResumeState {
    pub phase: ResumePhase,              // Prerun, Run, or Completed
    pub prerun_goal: u64,
    pub main_goal: u64,                  // effective target incl. pre-run overshoot
    pub mobile_positions: Vec<u32>,      // live mobile id -> absolute environment, not sorted
    pub trackers: LiveTrackerValues,
    pub jump_statistics: Option<Vec<JumpStatistics>>,
}
```

`KmcEngine::new` validates the tracker lengths against the context index space, validates that
`mobile_positions` is a permutation of the non-void environments, and restores `ctx.lattice.mobile_tracker`
(environment -> id) and `ctx.trackers.mobile_positions` (id -> environment) from it. It restores the tracker
values by id and, when jump logging is enabled, the histograms; a missing histogram set under enabled logging is
`ResumeMismatch` (12). Under `NoJumpLogging`, histograms are ignored and no histogram storage is allocated.

The context's `ResumeState.mobile_positions` remains an optional cross-check of the **set** of non-void
environments in ascending order. It is not the live identity mapping; the identity mapping is the
`KmcResumeState.mobile_positions` above. Step 18's reader sets the context cross-check from the sorted set and
passes the live mapping to `KmcResumeState`. This keeps the Step 14 context contract (which re-derives by
ascending environment) intact and puts identity restoration at the KMC seam where tracker values live.

Phase/priority rules:

- `ResumePhase::Completed` or `mcs >= main_goal` in the `Run` phase -> `KmcAbort::AlreadyCompleted`, exit 18, no
  write.
- `ResumePhase::Prerun` and `mcs >= prerun_goal` -> reset and continue in the main phase; the existing
  `prerun.mcs` is the source. `main_goal` is recomputed as `main_base + overshoot`.
- `ResumePhase::Prerun` and `mcs < prerun_goal` -> continue pre-run with the restored `RawMax`/`K_norm`, tracker
  values, and histograms.
- `ResumePhase::Run` -> skip pre-run and continue the main loop from `mcs`, using the stored `main_goal`
  (including the pre-run overshoot). A stored `main_goal` below `main_base` is `ResumeMismatch` (12).
- The caller (Step 19) chooses `run.mcs` over `prerun.mcs` when both exist; a complete `run.mcs` is
  `AlreadyCompleted`. Step 16 only consumes the phase and values it is given.

`RawMax` is preserved through every resume. The pre-run reset does not clear it.

## 7. Determinism and flags

One ChaCha12 stream (`ctx.rng`) drives the whole run. The draw order per cycle is:

1. `next_bounded(selectable_count)` for selection;
2. exactly one `next_f64()` when the frequency pre-check is enabled and its factor is below `1 - 1e-12`;
3. exactly one `next_f64()` when the cycle reaches the acceptance decision.

No other RNG calls occur in the cycle. A stale-pool repair retries the selection draw; that is an invariant
violation path, not normal behaviour. Pool iteration, path nodes, link order, and tracker order are ascending and
fixed. Floating-point operations use a fixed order; the implementation must not enable fast-math or FMA
contraction, and must not use `mul_add` on the decision path. The only approximation is the documented
`use_fast_exp` kernel.

| Flag | Effect in Step 16 |
| --- | --- |
| `noSaving` | No `prerun.mcs`/`run.mcs` sink calls and `final_state_written = false`. Statistics, progress, and the cycle still run. |
| `noJumpLogging` | No jump-histogram allocation and no attempt histograms/accepted counts. Tracker values still update. |
| `useFastExp` | The acceptance kernel uses the bounded fast approximation for `p_raw` and the `RawMax` reverse term. Off by default. |
| `deterministic` | Forces the frequency pre-check off, so the RNG stream does not depend on the skip shortcut. Does not disable `useFastExp` or any physics. |
| `useDualDofCorrection` | `dof = 2` in `dt`; otherwise 1. |
| `usePrerun` | Run the pre-run when the flag is set and `pre_run_mcsp > 0`; otherwise skip it. |

Same package, same binary, same platform, same seed -> bit-identical counters, tracker values, histograms, RNG
state, and time. Cross-platform bit equality of floating-point energies is not a gate (ADR 0005); cross-platform
determinism is statistical parity, with integer counters and draw sequences identical unless a decision is within
rounding distance of a boundary. The same-host same-seed test is the deterministic acceptance gate.

## 8. Test strategy and fixtures

No mocks. Real packages and real domain values; the accepted test doubles are a recording/failing/no-op
`StateSink`, a recording `ProgressSink`, a `ManualClock`, a recording `TraceSink`, and the counting global
allocator. The `StatisticsCollector` is inspected, not mocked.

| Test | Fixture/oracle | Assertion | Tier |
| --- | --- | --- | --- |
| Single-barrier residence time | One-direction hand-built rule on the populated fixture; pre-run to convergence, then measure | Total simulated time per accepted step matches `1/(nu exp(-dE/kT))` within 1% and `dt` matches the analytic value | PR-fast |
| 3-site conservation | Populated KMC job (three P1 positions), accepted sequence | Particle count and charge are unchanged after every accepted cycle; time never decreases | PR-fast |
| Selection | Two-cell pools and the populated fixture | Uniform over selectable directions; pool member matches the lattice; stale member is repaired | PR-fast |
| Exact occupation | Real-writer centred/populated fixtures and a hand-mutated rule | Invalid state particle at the selected direction path exits 12; void is exempt; own-direction-only rule is accepted | PR-fast |
| Six outcomes | Forced barrier/state-code variants of the energy fixtures; high/low `K_norm` for accept/reject; high `nu_max` cap for skip; state0 mismatch for block | Each outcome is produced, with the §3 counter/time/tracker/histogram row | PR-fast |
| Frequency pre-check | One rule with a cap far above its frequency; seed chosen to skip | One `next_f64` draw and `skip`; `deterministic` removes the draw and the skip | PR-fast |
| Normalisation | Known single barrier, pre-run large enough | `RawMax` converges to `exp(-b01)` and `K_auto`/`K_norm` stabilise; failed back-jump term is covered by a negative-forward-barrier case | PR-fast |
| Pre-run reset | Small `pre_run_mcsp` and a state sink | Pre-run checkpoints exist, then counters/time/trackers/histograms zero and `RawMax` is preserved | PR-fast |
| Overshoot/blocks | Manual clock and a small goal | Completion, timeout, rate, and cancel trigger at the expected block boundary; at most one block overshoot; completion wins over timeout | PR-fast |
| `writeOutCount` | `N = 0`, `N = 3`, `N = 100` on a run long enough for distinct targets | Exactly `N` intermediate main writes plus one final; `0` gives only final; `NoSaving` gives none; a target at the terminal block is still an intermediate call | PR-fast |
| Resume | A stopped pre-run/main state converted to `ResumeState` + `KmcResumeState` | Continuation equals the uninterrupted run; live mobile mapping and tracker ids preserved; `RawMax` preserved; complete state is `AlreadyCompleted` | PR-fast |
| Same-seed determinism | Two fresh contexts, same package/seed/options | Identical outcomes, counters, trackers, histograms, RNG state, and time on the same host | PR-fast |
| Flags | Populated fixture | `noSaving`, `noJumpLogging`, `useFastExp`, `deterministic`, `usePrerun`, dual DOF each have the documented effect | PR-fast |
| Allocation | Counting allocator in its own test binary | `KmcEngine::new` allocates; a loop of successful `run_cycle` calls allocates zero | PR-fast |
| Statistics cap | Synthetic high-global-tracker model | Over-cap `KmcEngine::new` returns exit 12 before allocation; `NoJumpLogging` avoids the histogram term | PR-fast |
| Real `.msl` acceptance | `step-13-populated` KMC job and `msl-v1` ceria KMC job, short target | Completes, writes one final snapshot (unless `NoSaving`), finite counters/time, no NaN, state sink snapshot consistent | PR-medium |
| Benchmark | Criterion `kmc` bench on the populated 2x2x2 and 10x10x10 clone | Same-runner-class medians recorded with a `rustKmc` baseline; >10% regression is a release concern | nightly/manual |

The scheduling/abort tests use `ManualClock`: the engine reads the clock once per block, and the test progress
sink advances the clock for the next block. This makes timeout/ETA deterministic.

## 9. Implementation slices

Each slice is a reviewable commit set with its own tests and doc touch-ups. The design note is frozen before
slice 1 and deleted before the merge.

### Slice 1 — Cycle engine and live statistics

Files: `kmc/{mod,engine,outcome,error,rules,selection,statistics,trace}.rs`; tests for the cycle; the
`TransitionEnergies::raw_s1` addition.

Owns:

- `KmcEngine::new`, `run_cycle`, `KmcOutcome`, `KmcError`, the rule index, frequency factors;
- selection, path/rule lookup, exact occupation, frequency pre-check, energies, acceptance, all six outcomes;
- counters, state commit, pool update, zero-selectable terminal, `dt` capture/refresh, compensated time;
- live tracker values, attempt histograms, accepted counts, `NoJumpLogging`, `useFastExp`;
- allocation proof for `run_cycle`, same-seed single-cycle trace, six-outcome and 3-site tests.

Acceptance owned: single-barrier cycle/time step, 3-site conservation, selection, exact occupation, six outcomes,
frequency pre-check, allocation, `NoJumpLogging`, `useFastExp`, basic trace.

### Slice 2 — Run orchestration and the write seam

Files: `kmc/{engine,outcome,progress,clock,sink}.rs`; `KmcSummary`, `KmcProgress`, `StateSink`, `StateSnapshot`,
`Clock`, `KmcGoals`; the block/pre-run loop.

Owns:

- goals and pre-run chunk arithmetic, `RawMax`, `K_auto`, `K_norm`, reset/overshoot;
- `prerun.mcs` checkpoints, `writeOutCount` targets, final-write guarantee, `NoSaving`, `usePrerun`;
- block loop, aborts (cancel/completion/timeout/rate), progress/ETA, `AlreadyCompleted`;
- the recording/failing sink tests and the real `.msl` short run.

Acceptance owned: normalisation convergence, pre-run reset, overshoot/blocks, `writeOutCount`, final-write
guarantee, `NoSaving`, `usePrerun`, progress/ETA, real `.msl` acceptance, `AlreadyCompleted`.

### Slice 3 — Resume, determinism, and hardening

Files: `kmc/resume` hand-off (in `engine`/`statistics`), trace, benchmark, docs closeout; the `ExitCode` 18
addition.

Owns:

- `KmcResumeState` consumption, live mapping/tracker/histogram restore, phase continuation, `RawMax` preservation;
- `deterministic`, the RNG draw-order test, same-seed full-run determinism, trace;
- the `already completed` exit mapping;
- the `kmc` Criterion bench and baseline entry, and the final acceptance matrix.

Acceptance owned: resume, same-seed determinism, trace, flag matrix completion, benchmark entry. The real `.mcs`
round-trip, writer, reader, and full resume validation remain Step 18, not this slice.

## 10. Normative edits in this change

- [`spec-16-kmc-engine.md`](../specifications/spec-16-kmc-engine.md): rewrite the API, cycle, pre-run, loop,
  write-out, abort, resume, determinism, statistics/sink, acceptance, test, and dependency sections to this
  design. Removes the settled `RawMax` open question and the old `run_cycle -> KmcOutcome` signature.
- [`spec-18-tracking-statistics-and-state-writer.md`](../specifications/spec-18-tracking-statistics-and-state-writer.md):
  state that Step 16 owns live tracker/histogram values and updates; Step 18 owns the data contract's schema,
  writer, reader, derived statistics, and resume completion; amend the mobile-identity/`tracker_order` wording
  and the `KmcResumeState` hand-off.
- [`spec-14-simulation-context-initialization.md`](../specifications/spec-14-simulation-context-initialization.md)
  §12: clarify that the context's optional `mobile_positions` cross-check is the ascending environment set, while
  the live identity mapping is restored at the KMC seam from `KmcResumeState.mobile_positions`.
- [`spec-15-energy-engine.md`](../specifications/spec-15-energy-engine.md) §1/§2: add the `raw_s1()` accessor
  needed by the attempt histogram.
- [`spec-06-lattice-and-simulation-models.md`](../specifications/spec-06-lattice-and-simulation-models.md):
  align the `WriteOutCount` authoring rule with the main-run intermediate + final semantics.
- [`spec-19-solver-cli-hpc-and-extensions.md`](../specifications/spec-19-solver-cli-hpc-and-extensions.md) §1/§2:
  state that Step 16 is library-only, Step 19 owns the `mocassin-sim` run path, and 19 wires the state/progress
  sinks and job-folder paths.
- [`architecture.md`](../specifications/architecture.md) §7.3: add the solver exit row 18 (`AlreadyCompleted`) and
  note 17 is the Step 19 extension error; keep 12 versus 14 distinct.
- [`data-contracts.md`](../specifications/data-contracts.md) §2.2, §3.4, §4.1, §4.2, §4.3, §4.5: define
  `writeOutCount`, the pre-run/main write policy, `totalGoal`, and the live `mobileMapping`/resume semantics.
- [`quality-strategy.md`](../specifications/quality-strategy.md): add §9.13, the KMC boundary, tiers, acceptance
  oracles, allocation proof, and performance entry.
- [`../development/solver-architecture.md`](../development/solver-architecture.md): correct the CLI foundation
  sentence that Step 16 enables a production run; Step 16 is library-only and Step 19 enables the run.

No edit to `dev/docs/process/**`, `dev/docs/adr/**`, or `dev/docs/learnings.md`. No new ADR is required.

## 11. Risks and open questions

There are no blocking open questions. The resolved ambiguities are:

1. **`transitionEnergies` vs histograms.** The edge histogram needs raw S1; `TransitionEnergies` gains
   `raw_s1()` instead of re-deriving the frozen formula in the collector.
2. **`tracker_order` semantics.** The payload value is a per-node global tracker index, not a mobile permutation
   index; mobile identity follows the committed state change. The specification wording is corrected.
3. **Live mobile mapping vs the context cross-check.** A mid-run `.mcs` carries a permuted id-to-environment
   mapping; re-deriving by ascending environment would reject or corrupt it. The live mapping moves to
   `KmcResumeState`, and the context cross-check remains the ascending set.
4. **`totalGoal` naming.** The metadata field is the effective main-run completion target including pre-run
   overshoot, not the pre-run-plus-main sum; the block size uses the rounded initial total separately.
5. **Pre-run write policy.** `writeOutCount` controls the main run; pre-run checkpoints are per normalisation
   chunk. `NoSaving` suppresses both; the final-write guarantee is scoped to non-`NoSaving` runs.
6. **Zero selectable after a transition.** Fail closed with exit 12 after committing the outcome; the next cycle
   errors and `run` stops immediately.
7. **Cross-platform determinism.** Same-host bit equality is the gate; cross-platform is statistical parity per
   ADR 0005, not bit equality of energies.

| Risk | Mitigation |
| --- | --- |
| Drawing or advancing time in the wrong order | The cycle table and the fixed draw-order test |
| `RawMax` over/under-normalisation | The exact back-jump-safe formula, a negative-forward-barrier fixture, and the analytic time test |
| Tracker identity drift on resume | Live mapping in `KmcResumeState`, permutation validation, and an uninterrupted-vs-resumed comparison |
| `writeOutCount` off-by-one or duplicate writes | Target formula, coalescing rule, exact `N + 1` sink count, and the terminal-block test |
| Timeout/rate flakiness | Injected `ManualClock`, one clock read per block, and fixed block boundaries |
| Allocation regression | The counting allocator in its own test binary and the Criterion baseline |
| Borrow conflict with `EnergyEngine` | The engine's own `Arc` model plus the per-call mutable context reborrow; no stored energy engine |
| Sink coupling or 18/16 cycle | The sink trait and snapshot in 16; the adapter and state crate in 18; no state-crate dependency on the solver |
