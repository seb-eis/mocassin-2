# Design 17 — Metropolis Monte Carlo engine

Status: **design-review, frozen before implementation.** This is a design-only change for
`change/17-mmc-engine`, based on `main` at `c436dc9` (the 25A1 energy-editor merge; the design was first written
against `533360a`, the KMC cycle/run path and direct resume). It adds no production code, tests,
format/schema/package change, or ADR. This change declares `design-review` only; the working review is
`.tmp/reviews/17-mmc-engine.md`; no committed review record is created; this note is deleted before the merge.
The re-freeze is on top of `main` at `c436dc9`.

This note resolves the MMC engine decisions left open by
[spec 17](../specifications/spec-17-mmc-engine.md): the engine and seam shapes, selection and proposal
semantics, the two-site rule/energy/acceptance path, the shared MMC commit, counters, the equilibrium break
check, blocks/goals/aborts, energy samples, statistics, determinism, and the Step 18 boundary. It is implementable
against the current `SimulationContext` (spec 14), `EnergyEngine` (spec 15), the KMC engine patterns (spec 16),
and the populated MMC fixture (`step-13-populated`, job 2).

Normative references: [spec 17](../specifications/spec-17-mmc-engine.md),
[spec 14](../specifications/spec-14-simulation-context-initialization.md),
[spec 15](../specifications/spec-15-energy-engine.md),
[spec 16](../specifications/spec-16-kmc-engine.md),
[spec 18](../specifications/spec-18-tracking-statistics-and-state-writer.md),
[spec 19](../specifications/spec-19-solver-cli-hpc-and-extensions.md),
[solver architecture](../development/solver-architecture.md), and
[ADR 0005](../adr/0005-statistical-parity-and-rng.md). ADR 0012 defines the transport definitions MMC does not
produce; ADR 0017 defines the working-only review process; ADR 0018 defines the MCS/s rate convention MMC
reuses.

## 1. Scope, slice assessment, and non-goals

### 1.1 Slice plan

Spec 17 is one engine, but it has three reviewable boundaries: the equilibrium cycle, the run/statistics
orchestration, and the `.mcs` persistence owned by Step 18.

| Slice | Scope | Hard dependencies | Acceptance mapping (spec 17) |
| --- | --- | --- | --- |
| **17A — MMC cycle** (first target) | `MmcEngine` construction and `run_cycle`; MMC selection pool; `StateCode0` rule index; two-site path and exchange energy; Metropolis acceptance; `apply_exchange`; counters; error/outcome types; the small public run types `MmcGoals`/`MmcAbort`/`MmcSummary` (landed early so the public types do not move between slices); determinism and allocation proofs | Current `SimulationContext`, `EnergyEngine::exchange_energies`/`apply_exchange`, `SelectionPools`, `Rng`; shared `Clock`/pool-draw refactor (§4.4) | Two-state Boltzmann ratio; detailed balance; low-temperature ground state; boundaries; determinism; energy conservation; cycle allocation; real ceria acceptance |
| **17B — run and equilibrium instrumentation** | `run` block loop using the 17A `MmcGoals`/`MmcAbort`/`MmcSummary`; time/rate/cancel/equilibrium aborts; `BreakCheck`; energy samples; `MmcStatistics`; progress/ETA; `MmcStateSink`/`MmcStateSnapshot`; final/intermediate write decisions | 17A; `Clock`; `TargetCursor` shared with KMC | Break-check tolerance/interval/zero-sum and zero-energy guards; blocks/goals/aborts; statistics/state shape; progress/ETA; state-write decisions |
| **17C — MMC `.mcs` shape/reader (Step 18)** | `mocassin-state` MMC document, writer/reader, `FileStateSink`/`FileStateSource`, `.NET`/Python readers | 17B snapshot; spec 18/data contracts | MMC state file layout and round-trip; KMC fields absent |

**17C is out of this engine change.** The engine can be implemented and accepted against a recording/failing/no-op
sink; the `.mcs` schema, writer, reader, atomic I/O, and the `FileStateSource` adapter are spec 18 contracts. 17B
defines the snapshot Step 18 serializes, but does not write bytes. This is the same boundary spec 16 used for KMC.

### 1.2 Is 17A too large?

17A is a vertical slice: every cycle behaviour and its test land together. The source surface is small
(`mmc/{mod,engine,outcome,error,rules,selection}.rs`, one shared pool-draw helper, and the clock move); the test
surface is larger because the physics evidence is the point. 17A does **not** include the run loop, break check,
statistics, progress, or sink, which are 17B.

Evidence that 17A is one reviewable change:

- The cycle needs one new rule index, one new selection draw, and one new engine state machine; it reuses
  `EnergyEngine::exchange_energies`/`apply_exchange` and the context counters. There is no new energy or state
  application code.
- The named tests in §10.1 are one per behaviour; splitting implementation from evidence would be horizontal
  slicing.
- The only KMC-touching changes are the shared `Clock` move and the shared pool-slot draw (§4.4); both are
  mechanical and covered by the existing KMC tests.

If the owner wants a smaller first review, the natural split is **17A1 cycle mechanics** (selection, rule index,
`run_cycle`, boundary/determinism/allocation tests) and **17A2 physics evidence** (Boltzmann, detailed balance,
degeneracy, ground state, real ceria, energy conservation). That split is a review convenience, not a behaviour
boundary, and is not recommended because 17A2 would only add tests. This note designs 17A as one slice and 17B as
the next.

### 1.3 In scope

- `mocassin-solver::mmc`: `MmcEngine`, `MmcOptions`, `MmcOutcome`/`MmcCycleOutcome`/`SelectedExchange`,
  `MmcAbort`, `MmcGoals`, `MmcSummary`, `MmcError`.
- MMC selection over the active MMC directions, with the KMC pool algebra (uniform over selectable directions)
  but no KMC optimizers.
- The two-site path (`p0`, `p1`), `StateCode0` lookup, the two-site exchange energy, Metropolis acceptance, and
  `EnergyEngine::apply_exchange`.
- Per-particle counters in the existing layout; `cycles`/`mcs`.
- 17B: `BreakCheck`, `MmcStatistics`/`MmcEnergySample`, `MmcProgress`/`MmcProgressSink`,
  `MmcStateSink`/`MmcStateSnapshot`, the block loop, goals, aborts, and the final/intermediate write decisions.
- Tests, documentation, and the small shared refactors in §4.4.

### 1.4 Out of scope

- `.mcs` bytes, schema, writer, reader, state hash, `.msr` collection (Step 18/20/21; 17C).
- Production CLI, job folders, signals, `solver.json`, HPC, extension ABI (spec 19).
- KMC normalization, simulated time, electric field, rate weighting, trackers, and jump histograms (spec 16).
- MMC result evaluation, conductivity/mobility/diffusion (spec 20; MMC has no time/field, so those values are
  `n/a`).
- MMC resume: 17A/17B reject a resumed MMC context (§6.5; owner-resolved O-6); Step 18/19 own the MMC resume
  payload.
- Any format/schema/version/manifest/signature change, new external crate, or new context memory-plan field.
- Any scientific correction of the original proposal scheme. The owner resolved O-1 in favour of the preserved
  original; a future Hastings correction or degeneracy weight is a separate decision and, if adopted, an ADR.

## 2. Settled decisions

These are fixed by the existing context/energy contracts, the populated fixture evidence, or this design. The
owner decisions O-1–O-9 are recorded as resolved in §12; there is no open question in this note.

| # | Decision |
| --- | --- |
| D-1 | **MMC is a separate engine over the same context/energy.** `mmc` does not reuse `KmcEngine`; it reuses `SimulationContext`, `EnergyEngine`, `SelectionPools` algebra, `Rng`, `Clock`, and the target cursor. No simulated time, field, normalization, trackers, or histograms. |
| D-2 | **The MMC selection pool is engine-owned and built with `SelectionPools::build(..., apply_optimizers = false, ...)`.** The context's pools stay empty for MMC (spec 14 §8). The engine owns a second, run-scoped pool, updates it after each accepted swap, and checks it against `max_pool_bytes`. |
| D-3 | **The target sublattice is `direction.path[1].P`.** The new model's `path[0]` is the start node; the original `JumpSequence[0].D` is the first *target* node, which is `path[1].P`. The design does not use `path[1].cellA/B/C`; the partner cell is the uniform offset cell. |
| D-4 | **Every active MMC direction has exactly two path nodes.** A direction with another length is exit 12 at engine construction. This makes the two-site state code complete and prevents a full-path rule from being matched by a two-node key. |
| D-5 | **The MMC exchange is a swap, not a rule-driven assignment.** `new0 = particle1`, `new1 = particle0`; the matched rule's `state2` must equal that swap. A non-swap MMC rule is exit 12. The populated MMC rules are swaps (owner-resolved O-2). |
| D-6 | **Rule lookup is by `(direction.collection_id, StateCode0)`**, packed six bits per node for the two sites. Duplicate keys keep the lowest rule id, matching KMC and the populated fixture's duplicate rules. |
| D-7 | **Acceptance is `P = min(1, exp(-(S2-S0)))`, no normalization, no field, no S1.** The draw is one `next_f64` only when `delta_kt > 0`; accept when `P >= U[0,1)` (the KMC convention and spec-17's original-reference wording; the spec-17 §3 `<` sketch is amended to `>=`). `useFastExp` is honored through the shared `acceptance_exponential` kernel. |
| D-8 | **The engine samples configurations, not macrostates.** A symmetric proposal gives the Boltzmann distribution over configurations; a macrostate with `g` configurations has total occupation `g·exp(-βE)/Z`, so the `(g_new/g_old)` factor is observed, not applied as an extra acceptance weight. An asymmetric proposal gives the actual ratio `(q_old→new/q_new→old)·exp(-βΔE)`, where `q` is the **effective total over both proposal endpoints** and blocked endpoints are self-loops (§5.1); the engine does not silently correct it (owner-resolved O-1). |
| D-9 | **No-op boundaries are rejected without energy work.** `p0 == p1` or `particle0 == particle1` increments `rejected` and `cycles`, changes nothing, and draws no acceptance number. `p0 == p1` is reachable with a one-cell lattice and a self-target direction. |
| D-10 | **Counters use the existing six-field layout.** `success` = accepted swaps, `rejected` = rejected/no-op, `blocked` = no rule; `skip`, `start_unstable`, `end_unstable` stay zero. `cycles` increments per attempt; `mcs` per accepted swap; the counter is keyed by the pre-state `p0` particle. |
| D-11 | **The break check is a fixed, allocation-free ring buffer** over the last `L` accepted ΔE values in eV; `L = break_sample_length_mcsp × mobile_count`. Checks run at `break_sample_interval_mcsp × mobile_count` accepted swaps; zero/absent interval means one check per window. The window/sum/inequality convention is §7. |
| D-12 | **The zero-energy and zero-sum guards are documented deviations.** If `|lattice_energy_ev| < zero_energy_floor_ev` (default `1e-12`, configurable, 0 disables), or the accepted-delta sum is exactly zero, the check is skipped for that window. Each guard emits one `tracing::warn!` from the next `run` block boundary, never from `run_cycle`; the pending set is two independent bits, so `MmcSummary.break_warnings` counts each guard kind once (0–2). The zero-sum guard is the owner-resolved O-4 addition for the flat-landscape acceptance. |
| D-13 | **Energy samples are preallocated and emitted at block boundaries**, never inside `run_cycle`. `result_sample_mcsp × mobile_count` accepted swaps between samples; zero/absent means no periodic samples but a final sample. `MmcEnergySample { mcs, lattice_energy_ev, mean_accepted_delta_ev }`. |
| D-14 | **The run uses the same cumulative target/write grammar as KMC.** `target_mcs = round_up_100(target_mcsp × mobile_count)`; `cycles_per_block = max(1, target_mcs / 100)`; blocks are attempts; completion is checked at block boundaries with at most one block of overshoot. `writeOutCount` controls intermediate writes; the final write is always requested unless `NoSaving` (owner-resolved O-5). |
| D-15 | **No pre-run and no simulated time.** `ctx.time_s` stays 0; no `prerun.mcs`; `pre_run_mcsp` is zero by the reader. `MmcSummary` has no simulated-time field; state metadata writes 0. |
| D-16 | **MMC has its own state and progress seams.** `MmcStateSink`/`MmcStateSnapshot` and `MmcProgressSink`/`MmcProgress` are separate from the KMC ones because the KMC snapshot carries KMC goals, trackers, and histograms. Step 18/19 adapt the MMC snapshot; no fake KMC data is created. |
| D-17 | **`Clock` and the write-target cursor are promoted to crate-level modules** and re-exported from `kmc`, so MMC does not depend on the KMC engine module. The KMC public paths remain. |
| D-18 | **The MMC cycle is allocation-free on its success path.** The selection pool and rule index are allocated in 17A's `new`; the break buffer and energy-sample vector are allocated in 17B's `new`; `run_cycle` only reads/writes them and the context. The counting allocator proves it. |
| D-19 | **Abort precedence is cancel > completed > equilibrium > timeLimit > rateLimit.** Completion and equilibrium are successful (exit 0); time/rate are exit 14; cancel is 15. The `EquilibriumReached` reason is `"equilibrium"`, distinct from `"completed"` in the dump/`solver.json` (owner-resolved O-7). |
| D-20 | **The fixed draw order is: `next_bounded(selectable_count)`, `next_bounded(cell_count)`, optional `next_f64` only when `Δ > 0`.** No other RNG calls; pool iteration, link order, and rule lookup are deterministic. |

## 3. Existing code evidence

The design is checked against the current tree:

- `SimulationContext` already exposes `lattice.particle`, `lattice.mobile_count`, `dimensions.cell_env`,
  `dimensions.position_of`, `dimensions.cell_count`, `direction_for`, `resolve_path`/`resolve_node`,
  `kt_ev`, `counters`, `pools`, `rng`, and `time_s`. It builds pools only for KMC
  (`context/build.rs:145`); MMC has `SelectionPools::empty()`, empty `jumps`, empty `trackers.mobile_positions`,
  zeroed `goals`, and unit `normalization`.
- `EnergyEngine::exchange_energies(a, b, new_a, new_b)` and `apply_exchange` already implement the two-site
  read-only energy and fixed-order commit (spec 15 §7; `energy/transition.rs`, `energy/commit.rs`).
  `apply_exchange` updates particles, flags, mobile ids, owner vectors, clusters, and `lattice_energy_ev`; it
  deliberately does not update the context pools.
- The populated MMC fixture (`step-13-populated`, job 2) has `lattice_size=[2,2,2]`, `p=3`, `pc=4`,
  `target_mcsp=100`, `break_tolerance=0.05`, `break_sample_length_mcsp=100`,
  `break_sample_interval_mcsp=10`, `result_sample_mcsp=20`, `write_out_count=10`; its MMC directions 2/3 are the
  symmetric two-site pair `path=[[0,0,0,0],[0,0,0,2]]` and `[[0,0,0,2],[0,0,0,0]]`; rules 4–7 swap particles
  1 (`O`) and 2 (`Vc`) with `state1=0`; duplicate `state0` values keep the lowest rule id. This is the contract
  fixture for the target mapping, the two-node constraint, the swap rule, and selection symmetry.
- **The shipped MMC lattice is a mapping fixture, not a runnable equilibrium state.** Its per-cell occupation is
  `[1,0,1]` (O, void, O) with no `Vc`, while its MMC rules require a `Vc`/`O` pair. The only MMC pairs the
  shipped lattice can present are O/O, so D-9/§5.1 reject every cycle as an identical-particle no-op before rule
  lookup; the shipped lattice never advances `mcs`, and the time limit is the only stop. These are `Rejected`
  no-ops, not `SiteBlocked`. The 17A real-package tests seed a `Vc`/`O` mixture in-process (the real
  model/rules/energies), and the design does not convert particles or invent a rule. The owner resolved O-9 to
  keep this change code-only; a runnable sample MMC package is a separate data item if it is needed later.
- The context's `LatticeState::mobile_count` counts every non-void environment, including passive species; MMC
  reuses that definition for the target multiplier.
- `Rng` exposes `next_bounded`, `next_f64`, and `export_state`; the draw-order test can replay the bounded draws
  without a new test-only RNG seam.

## 4. Architecture and module layout

### 4.1 Module map

17A adds:

```text
src/rust/crates/mocassin-solver/src/mmc/
├── mod.rs          crate docs and re-exports
├── engine.rs       MmcEngine::new, run_cycle, accessors
├── error.rs        MmcError and exit mapping
├── outcome.rs      MmcCycleOutcome, MmcOutcome, SelectedExchange, MmcAbort, MmcGoals, MmcSummary
├── rules.rs        MmcRuleIndex (active MMC collections, StateCode0 -> lowest rule)
└── selection.rs    MMC draw over SelectionPools (target P1 from path[1])

src/rust/crates/mocassin-solver/src/clock.rs        promoted Clock/SystemClock
src/rust/crates/mocassin-solver/src/write_targets.rs promoted TargetCursor (17B)
src/rust/crates/mocassin-solver/src/lib.rs          pub mod mmc; pub mod clock; pub mod write_targets (pub(crate) or pub)
```

17B adds `mmc/{break_check,statistics,progress,sink,run}.rs` and keeps `engine.rs` under the code-structure
limit by moving the block loop to `run.rs`.

**Type boundary.** 17A defines the small public run types `MmcGoals`, `MmcAbort`, and `MmcSummary` in
`outcome.rs` even though the `run` behaviour that uses them lands in 17B. This is an early type landing, not a
17B behaviour claim: `MmcEngine::new` already computes `MmcGoals`, and moving the public types later would be a
needless API churn. The §1.1 table records the same boundary.

### 4.2 `MmcEngine` and options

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
    already_completed: bool,
    terminal_equilibrium: bool,
    terminal_zero_selectable: bool,
}

pub struct MmcOptions {
    pub max_energy_samples: u64,    // default 1_000_000
    pub max_break_window_mcs: u64,  // default 10_000_000
    pub zero_energy_floor_ev: f64,  // default 1e-12; 0 disables the guard
}

impl Default for MmcOptions { /* the defaults above */ }

/// Private copy of the job's run settings; the KMC analogue is `KmcRunSettings`.
struct MmcRunSettings {
    no_saving: bool,
    write_out_count: u32,
    time_limit_s: Option<u64>,
    min_success_rate: Option<f64>,
    break_tolerance: Option<f64>,
    break_sample_length_mcsp: Option<u64>,
    break_sample_interval_mcsp: Option<u64>,
    result_sample_mcsp: Option<u64>,
    use_fast_exp: bool,
}

impl<'a> MmcEngine<'a> {
    pub fn new(ctx: &'a mut SimulationContext, options: MmcOptions) -> Result<Self, MmcError>;
    pub fn run_cycle(&mut self) -> Result<MmcOutcome, MmcError>;
    pub fn run(
        &mut self,
        cancel: &AtomicBool,
        progress: &mut dyn MmcProgressSink,
        state_sink: &mut dyn MmcStateSink,
        clock: &dyn Clock,
    ) -> Result<MmcSummary, MmcError>;
    pub fn context(&self) -> &SimulationContext;
    pub fn statistics(&self) -> &MmcStatistics;
    pub fn goals(&self) -> MmcGoals;
    pub fn selectable_count(&self) -> u64;
    pub fn equilibrium_reached(&self) -> bool;
    pub fn break_warnings(&self) -> u8;
}
```

- **17A/17B fields.** The struct above is the 17B shape. 17A constructs `rules`, `selection`, `settings`,
  `goals`, `already_completed`, and `terminal_zero_selectable`; `stats`, `break_check`,
  `pending_break_warnings`, and `break_warnings` arrive in 17B. 17A's cycle stops after the counter/state
  update in §5.4; 17B adds the accepted-delta statistics, break-check record, and block-boundary warning drain.
- **Error-capable cycle.** `run_cycle` returns `Result` because path/rule/energy/commit errors exist and a
  non-`Result` signature would panic or hide them. This refines the spec-17 API sketch in the same way spec 16
  refined its KMC sketch.
- **One mutable context borrow.** The engine clones the model `Arc` once, like `KmcEngine`, so rule/direction data
  is readable while `EnergyEngine::new(&mut *ctx)` takes the single mutable context borrow. No struct holds both
  the context and an `EnergyEngine`.
- **Construction is fail-closed.** `new` rejects a non-MMC context, a resumed MMC context, a model with a
  non-two-node active MMC direction, a non-swap MMC rule, an invalid break configuration, an over-cap
  sample/window plan, and a zero selectable count. It mutates nothing in the context.
- **No RNG in `new`.** Construction is deterministic and does not touch the stream; the first cycle draws.
- **No cancel probe in `new` (F-8 choice).** `MmcEngine::new` has no cancel argument, matching `KmcEngine::new`;
  it passes `CancelProbe::new(None)` to `SelectionPools::build`. The engine-side pool build is bounded by the
  context's `max_positions` and `max_pool_bytes`; a caller that needs cancellation cancels the context
  initialization before constructing the engine. A future construction-cancel flag is an additive API change,
  not a missing path.
- **Library-only.** No file path, schema, bytes, CLI, tracing of per-cycle data, or OS time except through the
  injected `Clock`.

### 4.3 Outcomes, abort, goals, summary

```rust
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum MmcCycleOutcome { Accepted, Rejected, SiteBlocked }

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct SelectedExchange {
    pub p0: EnvId,
    pub p1: EnvId,
    pub particle0: ParticleId,
    pub particle1: ParticleId,
    pub direction: JumpDirectionId,
    pub relative_direction: u32,
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct MmcOutcome {
    pub kind: MmcCycleOutcome,
    pub selected: SelectedExchange,
    pub rule: Option<RuleId>,
    pub delta_energy_ev: Option<f64>,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum MmcAbort {
    Completed,
    EquilibriumReached,
    TimeLimit,
    RateLimit,
    Cancelled,
    AlreadyCompleted,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct MmcGoals {
    pub target_mcsp: u64,
    pub target_mcs: u64,
    pub cycles_per_block: u64,
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct MmcSummary {
    pub abort: MmcAbort,
    pub cycles: u64,
    pub mcs: u64,
    pub target_mcs: u64,
    pub wall_time_s: f64,
    pub mcs_rate: f64,
    pub cycle_rate: f64,
    pub acceptance_rate: f64,
    pub lattice_energy_ev: f64,
    pub mean_lattice_energy_ev: f64,
    pub energy_sample_count: u64,
    pub break_warnings: u8,
    pub final_state_written: bool,
}
```

- `MmcAbort::exit_code`: `Completed`/`EquilibriumReached` -> 0, `TimeLimit`/`RateLimit` -> 14, `Cancelled` -> 15,
  `AlreadyCompleted` -> 18.
- `MmcAbort::reason`: `Completed`/`AlreadyCompleted` -> `"completed"`; `EquilibriumReached` -> `"equilibrium"`;
  `TimeLimit` -> `"timeLimit"`; `RateLimit` -> `"rateLimit"`; `Cancelled` -> `"cancelled"`.
- The outcome is a struct plus a small enum (not the spec sketch's single enum with an `Accepted` payload) so a
  test can see the selected sites and the matched rule for every outcome, matching the KMC pattern. This is a
  design refinement, not a KMC contract change.

### 4.4 Seams and shared refactors

**MMC state sink.** `MmcStateSink` is separate:

```rust
pub struct MmcStateSnapshot<'a> {
    pub abort_reason: &'static str, // running, completed, equilibrium, timeLimit, rateLimit, cancelled, error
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

Justification: the KMC `StateSnapshot` carries `KmcGoals`, `StatisticsCollector` (trackers/histograms), and a
prerun/main phase. MMC has none of those. Reusing it would force an empty KMC collector and zero KMC goals into
every MMC write, and a Step 18 writer would have to branch on kind and ignore fields. A separate seam keeps the
Step 18 MMC adapter honest and leaves the KMC API unchanged. The two adapters (KMC and MMC) are the real seam;
tests use recording/failing/no-op sinks.

**MMC progress sink.** `MmcProgress`/`MmcProgressSink` are separate for the same reason; KMC progress carries
`KmcPhase`, `k_norm`, and `raw_max`, which MMC does not have.

```rust
pub trait MmcProgressSink {
    fn on_progress(&mut self, progress: &MmcProgress);
    fn on_finish(&mut self, summary: &MmcSummary);
}
```

**Clock.** Move `Clock`/`SystemClock` from `kmc/clock.rs` to `src/clock.rs`; `kmc` re-exports them, and `mmc`
uses `crate::clock::Clock`. No behaviour change. The KMC tests that import `mocassin_solver::kmc::Clock` keep
working through the re-export.

**Pool draw.** Add a crate-internal helper in `context/pools.rs`:

```rust
pub(crate) fn draw_pool_slot(
    rng: &mut Rng,
    pools: &SelectionPools,
) -> Result<(PoolMember, u32), ContextError>;
```

It performs the uniform walk over the ascending pools, returns the member and relative direction index, and
returns `NoSelectableJumps`/`LimitExceeded`/`Invariant` exactly as the KMC `draw_selection` does today. The KMC
`draw_selection` calls it, then resolves the direction and repairs a stale member; the MMC draw calls it, then
resolves the target P1 and repairs its own pool. The KMC selection behaviour is unchanged and the existing KMC
selection tests are the regression. This is one pool algebra with two callers, not a speculative abstraction.

**Write targets.** Move the KMC `TargetCursor` to `src/write_targets.rs` (crate-internal or `pub(crate)`) and use
it for MMC `writeOutCount` targets. The KMC `writeOutCount` tests are the regression.

**No new dependency, no context memory-plan entry, no format change.**

### 4.5 Error mapping

```rust
pub enum MmcError {
    Context(ContextError),            // 12, 13, 15
    NoSelectableDirections,           // 12
    Invariant { what: &'static str }, // 13
    StateSink(MmcStateSinkError),     // 16
}
```

- `MmcError::exit_code` delegates to `ContextError`, maps `NoSelectableDirections` to `ModelError` (12),
  `Invariant` to `InternalError` (13), and `StateSink` to `IoError` (16).
- The pool builder's KMC-worded `ContextError::NoSelectableJumps` is caught in `MmcEngine::new`/the MMC draw and
  returned as `MmcError::NoSelectableDirections`; the KMC error variant and message stay untouched.
- A run-time limit abort and a cancellation are summaries, not errors.

## 5. MMC cycle (17A)

### 5.1 Selection and path

```text
1. draw (member, relative) uniformly over the engine's selectable (environment, active MMC direction) slots
2. p0 = member.env; particle0 = member.particle
3. direction = ctx.direction_for(position(p0), particle0, relative)
4. offset_cell = ctx.rng.next_bounded(ctx.dimensions.cell_count())
5. target_position = direction.path[1].P   (the original JumpSequence[0].D)
6. p1 = ctx.dimensions.cell_env(offset_cell, target_position)
7. particle1 = ctx.lattice.particle(p1)
```

- The pool is `SelectionPools::build(job, dimensions, lattice, apply_optimizers = false, limits, probe)`.
  Members are inserted in ascending `(env, particle)` order and pools are ascending by direction count, so the
  draw is deterministic. The pool is built from the current lattice; `set_selectable` updates it after each
  accepted swap.
- **Fail-before-allocation pool check.** Before `SelectionPools::build`, the engine calls the existing
  `pool_shape(job, dimensions)` and checks the planned pool bytes
  (`pool_count·size_of::<SelectionPool>() + Σ reserved_members·size_of::<PoolMember>() + (E·pc + P·pc)·4`)
  against `ctx.limits.max_pool_bytes`. An over-cap job is exit 12 before the slot/pool arrays are allocated;
  `SelectionPools::build` then materialises the already-checked shape. This mirrors the context's phase-0 pool
  plan for the engine-owned MMC pool.
- **No optimizers.** The job's `optimizers` are a KMC start-condition hint. Applying them to MMC would remove
  proposal targets permanently and bias the equilibrium distribution; MMC ignores them. A test asserts that a
  job optimizer does not remove an MMC member.
- **Stale repair.** If `ctx.lattice.particle(member.env) != member.particle`, remove the stale member from the
  engine's pool and retry the draw; a zero count is `MmcError::NoSelectableDirections` (exit 12). This mirrors
  KMC and is an invariant path, not normal behaviour.
- **Target mapping.** `direction.path[0]` is the start node `[0,0,0,P0]`; `path[1]` is the first target. The
  original `JumpSequence[0].D` is the first target's P1, so the design uses `path[1][3]`. The target's cell
  offsets are deliberately ignored: the partner cell is uniform over all `A·B·C` cells.
- **Two-node contract.** Every active MMC direction must have exactly two path nodes; otherwise `new` returns
  exit 12. The populated fixture's directions 2/3 satisfy this. A longer path would make the two-site
  `StateCode0` incomplete.
- **No-op.** `p0 == p1` or `particle0 == particle1` -> `Rejected`, `cycles += 1`, `rejected += 1` for the
  pre-state `p0` particle, no rule lookup, no energy, no RNG acceptance draw.
- **Blocked.** No rule for `(direction.collection_id, StateCode0)` -> `SiteBlocked`, `cycles += 1`,
  `blocked += 1`, no energy, no acceptance draw.

**Proposal probability (N-1).** The engine draws `(environment, direction)` and then the offset cell, so a
two-site exchange between `p0` and `p1` can be proposed from **either endpoint**; the design must not count only
one path. Let `S` be the total selectable `(environment, direction)` slots in the current state and `C` the cell
count. For an ordered pair `(p0, p1)` with current particles `(a, b)`, define:

- `d0 = d(p0, pos(p1))`: selectable directions at `p0` with particle `a` whose target P1 is `pos(p1)`;
- `d1 = d(p1, pos(p0))`: selectable directions at `p1` with particle `b` whose target P1 is `pos(p0)`;
- `r0 = 1` when the two-site `StateCode0` `(a at p0, b at p1)` matches a rule, else 0;
- `r1 = 1` when the two-site `StateCode0` `(b at p1, a at p0)` matches a rule, else 0.

The **selection probability** of the ordered exchange is

```text
P_sel(old -> new) = (d0 + d1) / S * 1/C
```

because either endpoint can be drawn and the offset cell selects the partner's cell. The **effective transition
proposal** filters each endpoint by a matching rule:

```text
q_old->new = (r0 * d0 + r1 * d1) / S * 1/C
```

A selected endpoint with no rule is `SiteBlocked`: it is a self-loop, not a transition to the new configuration,
so it does not enter the detailed-balance transition kernel. The reverse `q_new->old` is the same expression in
the post-swap state with particles `(b at p0, a at p1)`, totals `S'` and direction counts `d0'`, `d1'`; the
offset factor `1/C` cancels in ratios. The exact detailed-balance equation is

```text
pi_old * q_old->new * P_old->new = pi_new * q_new->old * P_new->old
```

and the actual equilibrium ratio is `pi_new/pi_old = (q_old->new/q_new->old) * exp(-beta*DeltaE)`. When both
orientations match and the direction counts are symmetric, `q` is symmetric and the ratio is Boltzmann. When one
orientation is blocked (one rule orientation), only the unblocked endpoint contributes; the ratio is the actual
proposal-biased value, not Boltzmann and not a single-path count. The selection total is the sum over both
endpoints; the detailed-balance `q` is the rule-filtered subset. A test that counts only one endpoint is wrong,
and a test that uses the selection total while ignoring blocking would not describe the transition. The tests in
§10.1 compute both totals and assert the effective one.

### 5.2 Rule index

`MmcRuleIndex` is a sorted flat `(collection, state0) -> rule` table over the rules whose collection kind is MMC
and whose collection is active for the job simulation. It validates:

- dense rule ids and existing collections;
- the rule's collection is active and MMC;
- `rule.state1 == 0` (MMC ignores state1; a nonzero value is a misclassified rule, exit 12);
- `rule.state0`/`state2` have no bits above the two nodes (`StateCode::has_clear_bits_above(2)`);
- the rule's `state2` is the swap of `state0` (resolved O-2): node 0 equals `state0.node(1)` and node 1 equals
  `state0.node(0)`; otherwise exit 12;
- duplicate keys keep the lowest rule id.

No frequency factor is computed; MMC has no rate normalization. The rule's `tracker_order` is not used.

### 5.3 Energy and acceptance

- Pack `state0 = particle0 | (particle1 << 6)` with `StateCode`.
- `EnergyEngine::exchange_energies(p0, p1, new0, new1)` returns `{s0, s2}` in kT; `new0 = particle1`,
  `new1 = particle0` (the swap). `delta_kt = s2 - s0`; `delta_ev = delta_kt * ctx.kt_ev()`.
- Reject a non-finite `s0`, `s2`, `delta_kt`, or `delta_ev` with `MmcError::Invariant` (exit 13); never accept a
  non-finite energy.
- Accept when `delta_kt <= 0` without a draw. Otherwise draw one `u = ctx.rng.next_f64()` and accept when
  `acceptance_exponential(delta_kt, use_fast_exp) >= u`. `acceptance_exponential(barrier)` is `exp(-barrier)`.
  The comparator is `>=`, not `>`; the equality point is a measure-zero boundary that is pinned by the
  convention and the KMC precedent.
- The `useFastExp` job flag is honored; it is off by default and bounded by the shared spec-15 kernel tests. No
  MMC-specific fast-exp test is needed.

### 5.4 State application and counters

On accept:

1. `EnergyEngine::new(&mut *ctx).apply_exchange(p0, p1, new0, new1)` commits particles, flags, mobile ids,
   owner vectors, cluster codes/rows, and the exact `ΔU` in the frozen spec-15 order. A failure returns before
   any counter, statistics, or break-check mutation.
2. Update the engine's selection pool for both sites with the **two-call form** per site:
   `set_selectable(dimensions, env, old, current = new)` removes the departed member, and
   `set_selectable(dimensions, env, new, current = new)` adds the arrived member. The `current` argument is the
   committed particle in both calls; the first call's `particle = old` only removes, the second's `particle = new`
   adds. This is the MMC analogue of the KMC pool step that `apply_exchange` deliberately omits. A debug assertion
   checks `selection.is_consistent(dimensions, lattice)`; a zero count sets `terminal_zero_selectable`.
3. Increment the context's per-particle `success` for the pre-state `p0` particle, `cycles`, and `mcs`.
4. **17B only:** record the accepted delta in `MmcStatistics` and, if enabled, `BreakCheck::record(delta_ev,
   ctx.lattice_energy_ev)`; set `terminal_equilibrium` when the check fires. 17A ends at step 3.

On reject (including no-op): increment `rejected` for the pre-state `p0` particle and `cycles`; no state, no
statistics delta, no break-check record.

On block: increment `blocked` and `cycles`.

The per-particle counter layout is unchanged. `skip`, `start_unstable`, and `end_unstable` stay zero; the field
doc comments are amended to say so (17A documentation). The counter is keyed by the selected pre-state particle,
matching the spec-17 "per start particle" wording. The global `cycles`/`mcs` are cumulative.

### 5.5 Cycle error and zero-selectable

- A `run_cycle` on a non-MMC context is exit 12.
- A zero selectable count before the draw, or after a stale repair, returns
  `MmcError::NoSelectableDirections` (exit 12) and sets `terminal_zero_selectable`. An accepted swap that empties
  the engine's pool returns its `Accepted` outcome; the **next** `run_cycle` returns the error, matching the KMC
  zero-selectable rule, and `run` stops. The engine never draws from zero.
- A failed `exchange_energies`/`apply_exchange` leaves the context unchanged and returns the context error; no
  counters/statistics/break-check update is made.
- `run_cycle` is allocation-free on its success path: the selection pool, rule index, break buffer, and sample
  vector are preallocated; the outcome is a `Copy` value; only error paths may allocate a `String`. It never
  calls `tracing`; a break-check guard warning is queued and emitted by `run` at the next block boundary.

## 6. Run loop, goals, aborts, and state writes (17B)

### 6.1 Goals and blocks

- `mobile_count = ctx.lattice.mobile_count()` (every non-void environment, including passive species; the same
  definition as KMC).
- `target_mcsp = job.settings.target_mcsp`; zero is exit 12 ("MMC target"). `mobile_count == 0` is exit 12.
- `target_mcs = round_up_100(target_mcsp × mobile_count)` with checked arithmetic; overflow is exit 12.
- `cycles_per_block = max(1, target_mcs / 100)`.
- A block runs `cycles_per_block` **attempts**; completion is checked at the block boundary, so a run may
  overshoot `target_mcs` by at most one block. This mirrors KMC and keeps the block loop simple.
- `MmcGoals` is the engine's, not the context's zeroed `goals`.

### 6.2 Abort order and reasons

At each block boundary, in order:

1. **Cancelled** if the caller's flag is set -> `Cancelled`, exit 15.
2. **Completed** if `ctx.counters.mcs >= target_mcs` -> `Completed`, exit 0.
3. **EquilibriumReached** if `terminal_equilibrium` -> `EquilibriumReached`, exit 0.
4. **TimeLimit** if `time_limit_s` is set, `elapsed_s >= 1.0`, and `elapsed_s + last_block_s > limit` ->
   `TimeLimit`, exit 14. The predictive rule allows at most one block of overshoot, matching KMC.
5. **RateLimit** if `min_success_rate` is set and positive, `elapsed_s > 0`, and cumulative `mcs / elapsed_s <
   rate` -> `RateLimit`, exit 14. The rate is MCS/s, the ADR 0018 convention; MMC has no pre-run, so cumulative
   and main-run rates coincide.
6. A cycle error -> one final `"error"` write unless `NoSaving`, then the `MmcError`.

Completion wins over equilibrium and the limits; cancellation wins over everything. The equilibrium flag is set
inside a block and checked at the next boundary, so the overshoot is at most one block.

### 6.3 Progress and ETA

`MmcProgress` carries `mcs`, `target_mcs`, `cycles`, `elapsed_s`, `mcs_rate`, `cycle_rate`, `eta_s`,
`acceptance_rate`, `lattice_energy_ev`, `mean_lattice_energy_ev`, and `equilibrium_reached`. `eta_s =
(target_mcs.saturating_sub(mcs) as f64) / mcs_rate` when the rate is positive, else `None`; the overshoot cannot
produce a negative ETA. The engine emits after each block and calls `on_finish(&MmcSummary)` once on an `Ok`
run; it never prints.

### 6.4 State writes

- `writeOutCount = job.settings.write_out_count`; `N = 0` writes only the final state; `N > 0` uses the KMC
  target formula `t_k = floor(k × target_mcs / (N + 1))`, `k = 1..=N`, at block boundaries. Targets that are
  already passed, collapse to the same value, or equal the final target are coalesced. The final write is always
  requested after the last block, even if that block crossed a target, as a separate `is_final = true` write.
  This is the owner-resolved O-5 cadence; spec-17 §6's "each block saves state" wording is amended to the
  `writeOutCount` grammar.
- `NoSaving` suppresses all writes; `AlreadyCompleted` writes nothing.
- The final-write guarantee holds for completion, equilibrium, time/rate aborts, cancellation, and a cycle error
  (unless `NoSaving`). A sink failure stops the run with exit 16 and is never retried.
- The MMC state is only a main/run state; there is no `prerun.mcs` and no phase field in the snapshot. Step 18
  writes `metadata.phase = "run"`.
- `MmcStateSnapshot.abort_reason` is `"running"` for an intermediate, the terminal reason for the final, and
  `"error"` for the error write.

### 6.5 Resume and already completed

- 17A/17B reject a `ContextOrigin::Resumed` MMC context with exit 12 (owner-resolved O-6). The context can be
  resumed, but the engine has no persisted selection pool, break window, samples, or cumulative state; silently
  starting a fresh break window could declare a false equilibrium. Step 18/19 add the MMC resume payload.
- `MmcEngine::new` computes `already_completed = ctx.counters.mcs >= target_mcs`; `run` returns
  `AlreadyCompleted` (exit 18) with no write if true. This is defensive for a directly seeded context; a fresh
  context with `mcs = 0` cannot hit it because `target_mcs >= 100`. MMC resume is a later Step 18/19 slice.

### 6.6 Statistics

`MmcStatistics` owns:

- `attempts`, `accepted`, `rejected`, `blocked` (u64, saturating) for the acceptance rate; the context's
  per-particle counters remain the authoritative state and are cross-checked in tests;
- `accepted_delta_sum_ev` and `accepted_since_sample` for the sample mean;
- a preallocated `Vec<MmcEnergySample>`;
- `next_sample_mcs`, `sample_interval_mcs`.

```rust
pub struct MmcEnergySample {
    pub mcs: u64,
    pub lattice_energy_ev: f64,
    pub mean_accepted_delta_ev: f64,
}

pub struct MmcStatistics { /* counters, delta accumulator, preallocated samples */ }

impl MmcStatistics {
    pub fn energy_samples(&self) -> &[MmcEnergySample];
    pub fn attempts(&self) -> u64;
    pub fn accepted(&self) -> u64;
    pub fn rejected(&self) -> u64;
    pub fn blocked(&self) -> u64;
    pub fn acceptance_rate(&self) -> f64;
    pub fn mean_lattice_energy_ev(&self) -> Option<f64>;
}
```

The sample is taken at a block boundary
when `mcs >= next_sample_mcs`; `next_sample_mcs` advances to the next interval strictly above the current `mcs`
(coalescing), and the delta accumulator resets. The final sample is appended at the terminal boundary if the
last sample is not at the final `mcs`; it uses the delta accumulator since the last sample (or the whole run when
there are no periodic samples). `MmcEngine::run` appends the final sample before building the final
`MmcStateSnapshot` and summary; an `"error"` write carries the samples already collected and is not required to
append a final sample. The planned capacity is
`(target_mcs + cycles_per_block).div_ceil(sample_interval_mcs) + 2` when periodic samples are enabled, else 1;
it is checked against `max_energy_samples` (exit 12) before allocation, so sample pushes never reallocate.

**Zero-accepted mean (F-1).** If `accepted_since_sample == 0`, `mean_accepted_delta_ev = 0.0`; the sample is
still emitted with the current `lattice_energy_ev`. The division is guarded, so `acceptedDeltaEv` in the Step 18
snapshot is always finite and never `NaN` or infinity. The reachable zero-denominator case is the **final sample**
on the shipped `[1,0,1]` lattice (all identical-particle `Rejected` no-ops, `mcs = 0`) at a time/cancel terminal
boundary; the named `mmc_energy_samples_zero_accepted_stay_finite` test covers it. A periodic sample is gated on
`mcs >= next_sample_mcs`, and `mcs` advances only on accepted swaps, so a periodic sample always has a positive
denominator; the guard is still needed for the final sample (and a direct `MmcStatistics` call at that point).
The `MmcSummary`/`MmcProgress` `mean_lattice_energy_ev` is always an `f64`: when the statistics has no samples at
all (for example an `AlreadyCompleted` entry), the engine uses `ctx.lattice_energy_ev` as the documented fallback.
`MmcStatistics::mean_lattice_energy_ev()` returns `None` only for that no-sample case.

`acceptance_rate = accepted / attempts` (0 when attempts = 0); `mean_lattice_energy_ev` is the arithmetic mean of
the emitted samples, or the current lattice energy when there are none.

No KMC trackers, histograms, conductivity, mobility, or diffusion values exist. MMC transport values are `n/a`
by the absence of time and field.

## 7. Equilibrium break check (17B)

### 7.1 Configuration and window

- `break_tolerance = job.settings.break_tolerance`: `None` or `Some(0)` disables the check; `Some(t > 0)` with
  finite `t` enables it. The reader already rejects a negative or non-finite tolerance.
- `L = break_sample_length_mcsp × mobile_count` accepted swaps. When the check is enabled, `L` must be
  `Some(> 0)` and no larger than `max_break_window_mcs`; otherwise exit 12. The ring buffer is allocated once
  with capacity `L`.
- `I = break_sample_interval_mcsp × mobile_count` accepted swaps. `None`/`Some(0)` means one check per window
  (`I = L`); `Some(n > 0)` means a check every `I` accepted swaps once the window is full. The buffer is a
  sliding window of the last `L` accepted deltas; with `I = L` the windows are effectively non-overlapping. This
  is a new convention because the original `AbortSequenceLength`/`AbortSampleInterval` fields were unused; the
  owner resolved O-3 in favour of this sliding-window convention.
- `result_sample_mcsp × mobile_count` accepted swaps between energy samples (D-13).

### 7.2 Record and evaluate

```rust
pub enum BreakStatus {
    Collecting,
    Checked { sum_ev: f64, threshold_ev: f64, equilibrium: bool },
    ZeroEnergySkipped,
    ZeroSumSkipped,
}

/// Two independent pending-warning bits; both guard kinds can fire in one block.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct BreakWarnings(u8); // bit 0 zero-energy, bit 1 zero-sum

pub struct BreakCheck { /* ring buffer, counters, two warning flags, pending-bit set */ }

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
    pub fn mean_delta_ev(&self) -> f64;
}
```

`BreakCheck::record(delta_ev, lattice_energy_ev)`:

1. Write `delta_ev` into the ring buffer (overwrite the oldest when full).
2. Increment the accepted count and the since-check counter.
3. A check is due when the buffer is full and `accepted_since_check >= I`. If not due, return `Collecting`.
   On every due check (including a skipped one), reset the since-check counter after the evaluation.
4. If `|lattice_energy_ev| < zero_energy_floor_ev`, return `ZeroEnergySkipped` and queue the one-time
   zero-energy warning; do not declare equilibrium.
5. Otherwise sum the buffer oldest-to-newest in a fixed order (no incremental drift). If the sum is **exactly**
   zero (`sum == 0.0`, including `-0.0`), return `ZeroSumSkipped` and queue the one-time zero-sum warning; do
   not declare equilibrium. This is the second documented deviation (owner-resolved O-4).
6. Otherwise set `threshold = |lattice_energy_ev × tolerance|` and `equilibrium = threshold >= |sum|`. Return
   `Checked { sum_ev, threshold_ev, equilibrium }`.

- The inequality is the original `|LatticeEnergy × tolerance| >= |Σ ΔE|`; the sign of `sum` is irrelevant
  because both sides use absolute values. A negative accepted delta reduces the sum.
- The zero-energy guard floor defaults to `1e-12` eV and is an `MmcOptions` value; 0 disables it. Each guard has
  one one-time warning per engine, guarded by its own flag; neither stops the run.
- **Warning emission point (F-4).** `BreakCheck::record` is pure and never calls `tracing`; it sets the guard
  flag and the corresponding bit of a two-bit `pending_warnings` set. `MmcEngine::run_cycle` ORs the set into
  the engine's `pending_break_warnings` and returns; it does not log. `MmcEngine::run` drains every set bit at
  every block boundary before the abort checks, emits one `tracing::warn!` per guard kind, and adds the emitted
  kinds to `MmcSummary.break_warnings`/`MmcEngine::break_warnings()`; a terminal boundary still drains before
  `finish`,
  and the cycle-error path drains before the `"error"` write. The set is two independent bits, not a single
  `Option`, so a block containing a zero-energy window and a zero-sum window emits both once (count 2) rather
  than coalescing one away. A direct `run_cycle` caller sees the status and flags but no log. This keeps the
  per-cycle success path free of subscriber-side allocation; a subscriber may allocate at the boundary, outside
  the cycle.
- **Flat-landscape deviation.** The original inequality declares equilibrium immediately when the accepted-delta
  sum is exactly zero, even at a nonzero lattice energy. That is the original quirk, not a physical equilibrium
  result. The zero-energy guard (deviation 1) and the zero-sum guard (deviation 2) both skip the check instead;
  the engine never turns a flat window into `EquilibriumReached`. The zero-sum guard is exact-zero only; a tiny
  nonzero sum is still compared with the tolerance, as the original does.
- Only one guard runs per due check: the zero-energy guard is evaluated first, then the zero-sum guard. A window
  that trips both returns `ZeroEnergySkipped`; its zero-sum warning is not emitted. Both flags are still
  independently observable in tests.
- A guard skip is a completed check: step 3 resets the since-check counter, so the guard does not run on every
  subsequent accepted swap and the next check is one interval later.
- `record` is allocation-free; `evaluate` is a fixed-order sum over the preallocated buffer. The buffer is
  allocated in `new`, never grown.
- The check uses the post-swap lattice energy (the commit has already updated `ctx.lattice_energy_ev`). The
  window is the last `L` accepted swaps in the current state, not cycles and not attempted swaps.

## 8. State shape and the Step 18 boundary

17B's `MmcStateSnapshot` is the Step 18 input. Step 18 owns the wire form; it will write:

```text
format: "mocassin.mcs"
formatVersion: 1
metadata: kind "mmc", phase "run", targetMcsp, totalGoal (target_mcs), mcsCount, latticeEnergyEv,
          breakTolerance, breakSampleLengthMcsp, breakSampleIntervalMcsp, resultSampleMcsp,
          abortReason, wallTimeS, simulatedTimeS = 0, seed hash, model signature, ...
lattice: bin
counters: [ { particleIndex, skip, success, rejected, blocked, startUnstable, endUnstable } ]
energySamples: [ { mcs, latticeEnergyEv, acceptedDeltaEv } ]
```

KMC-only `globalTrackers`, `mobileTrackers`, `staticTrackers`, `mobileMapping`, and `jumpStatistics` are absent
or empty; the reader treats missing KMC fields as empty (spec 18). There is no `prerun.mcs` for MMC. The engine
does not write bytes; 17B tests inspect the snapshot with recording/failing/no-op sinks. The MMC `.mcs`
writer/reader and the `FileStateSource` adapter are 17C/Step 18; the design does not claim them.

The snapshot carries the context (lattice, counters, `lattice_energy_ev`, `time_s = 0`), the statistics (energy
samples, acceptance counters), the goals (target), the abort reason, the wall time, and `is_final`. Step 18 can
derive the metadata from these without inventing KMC data.

## 9. Determinism, allocation, and numerics

- **Draw order:** `next_bounded(selectable_jump_count)` (direction/pool), `next_bounded(cell_count)` (offset
  cell), optional `next_f64` (acceptance) only when `Δ > 0`. No other RNG calls. A stale-pool repair retries the
  first draw; it is an invariant path.
- **Fixed order:** pool members are ascending `(env, particle)`; pools are ascending direction count; rule
  entries are sorted by `(collection, state0, rule)`; the link order is the context's sorted order. No hash
  iteration in the cycle.
- **Determinism test:** two engines from the same `JobPackage` clone and seed produce the same outcome sequence,
  final particles, counters, and energy samples on the same platform.
- **Draw-order test:** export `ctx.rng.export_state()` before a cycle, run it, and replay the same
  `next_bounded` bounds (and the optional `next_f64` when the delta is positive) from a restored `Rng`; the
  exported state after the replay equals the engine's. The zero-delta accepted case proves no acceptance draw.
- **Allocation:** `run_cycle` is zero-allocation on the success path (counting allocator, own test binary) and
  never logs. The run loop with no-op sinks/progress, a warning-free lattice, and a preallocated sample vector is
  also zero-allocation; a recording sink or a `tracing` subscriber may allocate outside the cycle. A
  break-check guard warning is emitted at the block boundary and is tested separately by
  `mmc_break_warning_is_emitted_at_block_boundary`, not folded into the cycle-allocation claim.
- **Engine-scoped memory caps.** The engine's selection pool, break ring, and sample vector are outside the
  context plan and each has a checked cap before allocation: pool bytes ≤ `max_pool_bytes` (planned from
  `pool_shape`), ring ≤ `max_break_window_mcs` × 8 B, samples ≤ `max_energy_samples` × `size_of::<MmcEnergySample>()`.
  An over-cap plan is exit 12 before the allocation; the engine does not grow a hot array.
- **Numerics:** all energies are `f64` kT internally; eV only at the `MmcOutcome`, break buffer, samples, and
  state boundary. No `f32`, fast-math, or FMA contraction change. A computed non-finite energy/delta/ΔU is exit
  13, never a comparison. The acceptance `exp` is the shared kernel; `delta <= 0` avoids an overflow-prone
  positive exponent. The break sum is a fixed-order ring sum, not an incremental running sum.

## 10. Tests and acceptance evidence

### 10.1 17A named tests

New `src/rust/crates/mocassin-solver/tests/mmc_*.rs` files and shared `support/mmc.rs` helpers. Real packages,
real contexts, and the recording/failing/no-op seams; the counting allocator is the only process double.

| Test | Assertion |
| --- | --- |
| `mmc_cycle_applies_a_swap_and_updates_counters` | A one-cell populated-MMC `[2,0,1]` cycle (Vc at position 0, O at position 2). The test forces the selectable pool to the favorable `pos0/Vc` endpoint (only MMC direction 2 active at `(pos0,Vc)`), so the selected cycle has the real `[2,0,1]` delta (about `-0.7 eV`; the `[1,0,2]` reverse is about `+0.7 eV`) and is accepted deterministically. It selects the real direction/rule, swaps O/Vc, and updates both particles, pool membership, `lattice_energy_ev`, and the per-particle `success`/`mcs`/`cycles`. |
| `mmc_same_position_is_rejected_without_state_change` | A one-cell self-target direction makes `p0 == p1`; the outcome is `Rejected`, `rejected`/`cycles` increment, `mcs` and particles do not, and no acceptance draw is consumed. |
| `mmc_identical_particles_are_rejected_without_energy_or_acceptance_draw` | Two sites with the same particle and a direction between them: `Rejected`, no rule/energy/acceptance draw, counters as above. |
| `mmc_zero_delta_is_accepted_without_an_acceptance_draw` | A controlled zero-gap swap: `Accepted`, `delta_energy_ev == 0`, `mcs` increments, and the RNG replay shows only the two bounded draws. |
| `mmc_rule_lookup_is_by_state_code0_and_blocks_an_unknown_pair` | A valid direction with no matching two-site rule returns `SiteBlocked`, no energy, `blocked`/`cycles` increment. |
| `mmc_swap_only_rule_state2_is_enforced` | A hand-mutated non-swap MMC rule is exit 12 and changes nothing (resolved O-2). |
| `mmc_non_two_node_direction_is_rejected` | A hand-mutated three-node active MMC direction is exit 12 at `new`. |
| `mmc_nonzero_state1_is_rejected` | A hand-mutated MMC rule with `state1 != 0` is exit 12 at `new`. |
| `mmc_ignores_kmc_optimizers` | A job optimizer that matches an MMC member does not remove it; the selectable count is unchanged. |
| `mmc_selection_pool_tracks_accepted_swaps` | After an accepted swap and the two `set_selectable` calls per site (departed `old`, arrived `new`, both with `current = new`), the old particle is absent and the new particle is present at both sites; the pool is consistent and the selectable count is the expected value. |
| `mmc_draw_order_is_direction_offset_then_optional_acceptance` | RNG state replay proves the order and the absence/presence of the acceptance draw for a zero-delta accepted and a positive-delta rejected cycle. |
| `mmc_same_seed_produces_identical_trajectories` | Two same-seed engines produce identical outcome sequences, final particles, counters, and samples. |
| `mmc_cycle_allocates_nothing` | A counting allocator observes zero allocations for 1,000 `run_cycle` successes after construction, including an accepted commit. |
| `mmc_energy_conservation_incremental_equals_full` | After every accepted swap on a multi-cell pair/cluster MMC fixture, `lattice_energy_ev` equals `recompute_lattice_energy_kt() * kt_ev()` within tolerance (the debug check plus the explicit assertion). |
| `mmc_detailed_balance_two_state` | For random two-state gaps/temperatures, compute `S`, `S'`, `d0`, `d1`, `d0'`, `d1'`, and rule flags `r0`, `r1`, `r0'`, `r1'`; assert the **selection total** `(d0+d1)/S` and the **effective transition** `q_old→new = (r0·d0 + r1·d1)/S`, `q_new→old = (r0'·d0' + r1'·d1')/S'` (the offset `1/C` cancels); assert `π_old q_old→new P_old→new = π_new q_new→old P_new→old` with `π ∝ exp(-βE)`. A both-orientation case reduces to the Boltzmann ratio; a one-orientation case yields the actual `(q_old→new/q_new→old)·exp(-βΔE)`. |
| `mmc_asymmetric_proposal_ratio` | A two-site one-cell toy with only the `(A,B)→(B,A)` rule orientation, direction counts site0/A=1 to site1, site0/B=1 to site1, site1/B=2 to site0, site1/A=2 to site0. In the old state `A0,B1`, the site0/A endpoint is unblocked (1 direction) and site1/B is blocked (2), `S=3`; in the new state `B0,A1`, site1/A is unblocked (2) and site0/B is blocked (1), `S'=3`. The selection total is `3/3` in both states, but the effective `q` is `1/3` vs `2/3`; a long engine run measures `π1/π0 = 0.5·exp(-βΔE)`. The toy is deliberately one-orientation: with both rule orientations the endpoint sums cancel to 1, so this is the case that proves the test uses the effective total, not a single path. |
| `mmc_boltzmann_ratio_two_state` | The real populated-MMC two-site subsystem (positions 0/2, O/Vc) reaches `exp(-ΔE/kT)` within the statistical tolerance; the gap is computed by `exchange_energies`, not hard-coded. |
| `mmc_degeneracy_macrostate_ratio` | A three-site toy with one state and two equivalent target configurations yields total occupation `2 × exp(-ΔE/kT)`; the per-configuration proposal is symmetric and no extra weight is applied. |
| `mmc_low_temperature_ground_state` | A three-site chain with nearest-neighbour pair interactions and one A/two B at low T reaches the known B-A-B ground state and the hand-computed ground-state energy. |
| `mmc_real_ceria_acceptance_energy_distribution` | The populated MMC fixture with an in-process Vc/O mixture runs at two temperatures; acceptance is in `(0,1)`, the mean energy is finite and monotone in temperature, the particle counts are conserved, and the incremental energy matches the full recomputation. This is a physical-consistency test, not an external golden distribution; the exact Boltzmann oracle is the two-state test. |
| `mmc_resume_is_rejected` | A resumed MMC context is exit 12 at `new` with the documented "MMC resume not implemented" error. |
| `mmc_target_uses_non_void_mobile_count` | A non-void particle outside the MMC selection mask still contributes to `mobile_count`/`target_mcs`, matching the context definition. |

### 10.2 17B named tests

| Test | Assertion |
| --- | --- |
| `mmc_run_completes_at_target` | A short toy run reaches `Completed`, `mcs >= target_mcs`, overshoot at most one block, `time_s == 0`, and the per-particle counter sums match the global counters. |
| `mmc_run_equilibrium_stops_early` | A converging toy with a large tolerance stops at `EquilibriumReached`, `mcs < target_mcs`, exit 0, and a final write with reason `"equilibrium"`. |
| `mmc_run_time_limit` | A `ManualClock` and a predictive limit produce `TimeLimit`, exit 14, with a final write. |
| `mmc_run_rate_limit` | A high `min_success_rate` and a slow `ManualClock` produce `RateLimit`, exit 14; the rate is MCS/s. |
| `mmc_run_cancel` | A cancel flag set at the first progress produces `Cancelled`, exit 15, with a final write. |
| `mmc_run_already_completed` | A seeded context at/above `target_mcs` returns `AlreadyCompleted`, exit 18, and writes nothing. |
| `mmc_write_out_count_zero_writes_final_only` | `writeOutCount = 0` -> one final write, reason `"completed"`, `is_final`. |
| `mmc_write_out_count_n_writes_intermediates_plus_final` | `N = 3` -> three `"running"` intermediates at the KMC target formula plus one final; monotone MCS. |
| `mmc_no_saving_writes_nothing` | `NoSaving` -> no sink calls, `final_state_written = false`, statistics/progress still run. |
| `mmc_sink_failure_exits_16` | A failing sink stops the run with exit 16 and no retry. |
| `mmc_progress_eta_uses_mcs_rate` | With a `ManualClock`, progress/ETA equal `(target - mcs)/mcs_rate`; the final summary is delivered once. |
| `mmc_break_check_fires_at_tolerance` | A synthetic accepted-delta sequence reaches `|L × tol| == |Σ ΔE|` at the expected accepted count and `Checked { equilibrium: true }`. |
| `mmc_break_check_does_not_fire_below_tolerance` | A smaller sum does not fire; the next window is collected. |
| `mmc_break_check_zero_energy_guard_warns_once` | `|L| < 1e-12` skips the check, does not fire, sets the zero-energy pending bit, and sets `zero_energy_warned()` true. |
| `mmc_break_check_zero_sum_guard_skips_exactly_zero` | A nonzero lattice energy with accepted deltas summing exactly to zero returns `ZeroSumSkipped`, does not fire, consumes the check, sets the zero-sum pending bit, and sets `zero_sum_warned()` true; a tiny nonzero sum is not guarded and is compared with the tolerance. |
| `mmc_break_warning_is_emitted_at_block_boundary` | A warning-triggering lattice run through `run` reports `summary.break_warnings == 1` (and `engine.break_warnings() == 1`); after `run_cycle` alone queues the bit, `engine.break_warnings() == 0`; the first block boundary drains it and increments the count exactly once. |
| `mmc_break_warnings_both_guards_in_one_block` | A block containing a zero-energy window and a later zero-sum window sets both pending bits; the boundary emits both guard kinds once each (`summary.break_warnings == 2`), neither fires equilibrium, and the two-bit set is not coalesced to one. |
| `mmc_break_check_interval_zero_checks_each_window` | `I = 0` -> one check per `L` accepted swaps, at the expected counts. |
| `mmc_break_check_interval_slides` | `L = 4`, `I = 2` -> checks at 4, 6, 8 over the last four deltas; the sums are the expected sliding sums. |
| `mmc_break_check_flat_landscape_has_no_false_positive` | Both a zero-lattice-energy flat sequence and a nonzero-lattice-energy exact-zero-sum sequence are guarded (no equilibrium); the corresponding warning flag is set; a nonzero-sum flat-like sequence still follows the original inequality. |
| `mmc_energy_samples_are_monotonic_and_mean_correct` | Samples have increasing `mcs`, the declared interval, the correct mean accepted delta, and a final sample; the sample vector capacity is preallocated. |
| `mmc_energy_samples_zero_accepted_stay_finite` | The shipped `[1,0,1]` lattice under a short `ManualClock` time limit (or cancel) reaches a terminal boundary with `mcs = 0` and only identical-particle `Rejected` no-ops; the final `MmcEnergySample.mean_accepted_delta_ev` is exactly `0.0`, its `lattice_energy_ev` is finite, and `MmcSummary.mean_lattice_energy_ev` is finite. No `NaN` or infinity reaches the snapshot/Step 18 `acceptedDeltaEv`. The periodic path is not claimed: `mcs` only advances on accepted swaps, so a periodic sample has a positive denominator. |
| `mmc_statistics_acceptance_rate_and_state_shape` | `acceptance_rate = mcs/cycles`, statistics attempts/accepted/rejected/blocked equal the context and per-particle sums, and there are no KMC trackers/histograms. |
| `mmc_state_snapshot_has_no_kmc_fields` | A recording sink sees `kind = Mmc`, `time_s = 0`, empty pools/trackers, the MMC goals, energy samples, and no KMC `StatisticsCollector`; the final reason is the terminal reason. |
| `mmc_run_allocates_nothing_with_noop_seams` | A run with no-op sink/progress, a `ManualClock`, a warning-free lattice, and a preallocated sample vector observes zero allocations. The engine's own run loop, target cursor, sample pushes, summary, and progress values allocate nothing; only a recording sink, a `tracing` subscriber at a guard-warning boundary, or an error path may allocate outside the cycle. |

### 10.3 Acceptance mapping

| Spec-17 acceptance criterion | Evidence |
| --- | --- |
| Two-state system converges to the expected Boltzmann ratio | `mmc_boltzmann_ratio_two_state` |
| Small Ising-like lattice reaches the known ground state at low T | `mmc_low_temperature_ground_state` |
| Detailed balance holds for random pair exchanges | `mmc_detailed_balance_two_state` (selection total plus effective transition total over both endpoints) |
| The uniform-direction + uniform-offset proposal is tested for symmetry; an asymmetric proposal's actual ratio is documented | `mmc_detailed_balance_two_state` (selection total plus effective transition total), `mmc_asymmetric_proposal_ratio` (one-orientation toy, `0.5·exp(-βΔE)`) |
| Break check stops a converging system at the configured tolerance | `mmc_break_check_fires_at_tolerance`, `mmc_run_equilibrium_stops_early` |
| Zero/near-zero lattice energy does not cause immediate false equilibrium; warning | `mmc_break_check_zero_energy_guard_warns_once` |
| A flat landscape does not cause a false equilibrium | `mmc_break_check_zero_sum_guard_skips_exactly_zero`, `mmc_break_check_flat_landscape_has_no_false_positive`; the zero-sum guard is the second documented deviation |
| MMC state files contain lattice and counters only, no time/KMC trackers | `mmc_state_snapshot_has_no_kmc_fields`; the wire round-trip is 17C/Step 18 |
| Spec-18 statistics contain no `NaN`/infinity, including a zero-accepted MMC run | `mmc_energy_samples_zero_accepted_stay_finite`, `mmc_state_snapshot_has_no_kmc_fields`; the zero-accepted mean is `0.0` and the summary fallback is finite |
| Same seed produces identical trajectories | `mmc_same_seed_produces_identical_trajectories` |
| Cycle loop performs no heap allocation | `mmc_cycle_allocates_nothing` |
| Acceptance rate and energy trace are physically sensible across temperatures | `mmc_real_ceria_acceptance_energy_distribution` |

### 10.4 Fixtures and doubles

- Real packages: `step-13-populated` job 2 (MMC), using `one_cell`/`multi_cell` and in-process lattice/model
  mutations; no new committed package. The real two-site subsystem is positions 0/2 with particles 1 (`O`) and
  2 (`Vc`); the cycle-mechanics test uses the favorable `[2,0,1]` direction with the pool forced to the
  `pos0/Vc` endpoint, and the Boltzmann-ratio test uses `[1,0,2]` and samples both states. The real
  ground-state/chain toys are hand-built in test code with the same validated runtime types.
- The MMC test support mirrors `support/kmc.rs`: `RecordingMmcStateSink`, `FailingMmcStateSink`,
  `NoopMmcStateSink`, `RecordingMmcProgress`, `NoopMmcProgress`, `ManualClock`. No mock of the engine,
  context, or energy engine.
- The counting global allocator is its own test binary, serialized against other measured tests.

## 11. Risks and owners

| Risk | Mitigation | Owner |
| --- | --- | --- |
| Proposal asymmetry makes the stationary distribution non-Boltzmann | Preserve the original; assert the selection total and the effective transition total over both endpoints, then the exact detailed-balance equation with `q_old→new`/`q_new→old`; measure the actual `(q_old→new/q_new→old) × exp(-βΔE)` ratio on a one-orientation asymmetric toy; the symmetric fixture proves the Boltzmann case | Resolved O-1; builder implements the tests |
| Degeneracy mishandled | Sample configurations; test the macrostate `g` ratio; do not add a silent weight | Resolved O-1; builder tests |
| Break check too aggressive or a flat-landscape false positive | Zero-energy and exact-zero-sum guards, explicit sliding interval, synthetic sequence tests; both deviations documented | Resolved O-3/O-4; builder tests |
| Break-check ring or sample vector allocation | Fixed ring; preallocated sample vector with a checked cap; counting allocator | Builder |
| MMC/KMC energy or state divergence | Reuse `EnergyEngine::exchange_energies`/`apply_exchange`; no duplicate energy/commit code; incremental-vs-full test | Builder/reviewer |
| Selection pool drift after swaps | Engine-owned pool updated for both sites; debug consistency assertion; `mmc_selection_pool_tracks_accepted_swaps` | Builder |
| Rule `state2` ambiguity | Swap-only validation with exit 12; the owner resolved O-2 in favour of swap-only | Resolved O-2 |
| Write cadence mismatch | Reuse `writeOutCount`/target cursor; the owner resolved O-5 in favour of the KMC cadence | Resolved O-5 |
| MMC resume loses break/sample state | Fail closed on a resumed context; the owner resolved O-6 to defer MMC resume to Step 18/19 | Resolved O-6 |
| `.mcs` scope creep | 17B snapshot only; 17C/Step 18 owns bytes/schema/reader | Builder/lead |
| Counter layout drift | Use the existing six fields; last two stay zero; state layout unchanged | Builder/reviewer |
| Timer/rate flakiness | `ManualClock`; block-boundary checks; MCS/s convention from ADR 0018 | Builder |
| Real ceria has no external golden distribution | Two-state exact oracle on the real model plus monotone/consistency tests; no invented reference | Builder/reviewer |
| The shipped MMC lattice has no `Vc`, so its real rules are blocked | The tests seed a `Vc`/`O` mixture in-process; the design does not convert particles; the owner resolved O-9 to keep this change code-only | Resolved O-9; builder tests |
| 17A too large for one review | §1.2 evidence; optional 17A1/17A2 evidence split; 17B is separate | Owner/lead |

## 12. Owner decisions (resolved)

The owner resolved every question on 2026-12-08. None remains open for 17A/17B.

| ID | Resolved decision |
| --- | --- |
| O-1 | **Preserve the original proposal.** Uniform direction + uniform offset, Metropolis acceptance on the energy only; no Hastings correction and no degeneracy weight in 17A. A symmetric proposal is Boltzmann over configurations; an asymmetric proposal gives the actual ratio `(q_old→new/q_new→old) × exp(-βΔE)`, where `q` is the effective total over both endpoints with blocked endpoints filtered (§5.1), and a macrostate degeneracy is observed as `(g_new/g_old)` in the total occupation. The tests document the actual ratio on a one-orientation asymmetric toy, not only symmetric fixtures. A future correction is a scientific change and needs an ADR. |
| O-2 | **Swap-only `state2`.** The proposal is `new0 = particle1`, `new1 = particle0`; the matched rule's `state2` must equal that swap. A non-swap MMC rule is exit 12. The populated fixture is swap-only. |
| O-3 | **Sliding break window.** Use the last `L = break_sample_length_mcsp × mobile_count` accepted deltas and check every `I = break_sample_interval_mcsp × mobile_count` accepted swaps; `I = 0` means one check per window. The original fields were unused; this is the new convention. |
| O-4 | **Zero-sum guard.** In addition to the zero-lattice-energy guard, skip the check when the accepted-delta sum is **exactly** zero, even at a nonzero lattice energy. This is the second documented deviation; it fixes the original quirk where a flat landscape declared equilibrium immediately, and it meets spec-17's no-false-positive acceptance. The test asserts `ZeroSumSkipped`, the one-time zero-sum warning, and no equilibrium. |
| O-5 | **MMC write cadence.** Reuse `write_out_count` and the KMC target formula for intermediates, plus one final write. The spec-17 §6 "each block saves state" wording is amended to this grammar; the populated MMC job has `write_out_count = 10`. |
| O-6 | **No MMC resume in 17A/17B.** A resumed MMC context is rejected with exit 12; Step 18/19 add the MMC resume payload. |
| O-7 | **Equilibrium reason.** Use `"equilibrium"` for `EquilibriumReached` in the dump, `solver.json`, and state metadata, distinct from `"completed"`. Step 18/19 implement the string. |
| O-8 | **KMC-consistent public API.** `MmcOutcome` is a struct with `MmcCycleOutcome` and `SelectedExchange`; `MmcError` has `NoSelectableDirections`. The selected sites/rule stay visible for every outcome. |
| O-9 | **Code-only engine.** The in-process `Vc`/`O` mixture on the real populated model is the acceptance fixture; no new sample package is required in this change. The engine must not convert `O` to `Vc` or change the rules. |

The design review checks these resolved contracts and the named evidence; there is no open question to carry
into implementation.

## 13. Normative pages the implementation change updates

Because this note is deleted before the merge, the settled decisions must live in the normative pages. The
implementation commit (17A/17B) updates:

- `dev/docs/specifications/spec-17-mmc-engine.md`: the engine API, the `path[1].P` mapping, the two-node/swap
  rule contract, the acceptance comparator and fast-exp, the proposal-symmetry/degeneracy convention **including
  the summed selection total and the rule-filtered effective transition total over both endpoints**, the sliding
  break-check interval, the **zero-lattice-energy and exact-zero-sum guards** (both documented deviations and the
  original quirk they replace), the **block-boundary warning emission and two-bit pending set** that keep
  `run_cycle` allocation-free without coalescing one guard away, the counter mapping, the goal/abort/state-write
  cadence, the separate state/progress seams, the determinism draw order, and the 17C/Step 18 boundary. The
  spec-17 acceptance wording for the flat landscape is updated to the zero-sum guard. This is always-code and
  gets the normal completion review.
- `AGENTS.md` §1: the current-state sentence after 17A/17B (the MMC engine is implemented; the `.mcs` MMC
  writer/reader and Step 19 run path are still next).
- `dev/docs/development/solver-architecture.md`: the MMC engine paragraph, the module layout, the shared
  `Clock`/pool-draw/target cursor, the separate seams, and the Step 18 boundary.
- `dev/docs/development/code-structure.md`: the `mmc/` module and the promoted `clock.rs`/`write_targets.rs` in
  the solver module tree.
- `GLOSSARY.md` only if the owner wants settled terms for "MMC exchange", "equilibrium break", or "energy
  sample"; otherwise the spec-17 wording is sufficient.
- The KMC documentation/comments for the shared `Clock` re-export and the pool-draw helper; no KMC behaviour
  change.
- `dev/docs/specifications/spec-18-tracking-statistics-and-state-writer.md` is **not** changed by this engine
  change; the MMC `.mcs` shape/reader amendment belongs to 17C/Step 18. The Step 18 `acceptedDeltaEv` field
  consumes the finite sample mean; the zero-accepted convention (`0.0`) is the engine contract, so spec-18's
  no-NaN/no-infinity acceptance is satisfied without a spec-18 change here.

No new ADR is required for the preserved original scheme (resolved O-1). The zero-sum guard (O-4) is also not an
ADR-level decision: it is a break-check stop-policy deviation, not a change to the energy model, proposal, state
format, or per-cycle transition. It only changes the stop decision on a flat window. It is reversible (removing
the guard restores the original inequality), fully specified in spec-17 §5 with the original quirk and the
flat-landscape acceptance, and pinned by the named zero-sum/flat-landscape tests. A future change to the
inequality itself (for example a nonzero tolerance floor) would need an ADR. A future Hastings correction or
degeneracy weight would be a scientific change and needs a new ADR/superseding decision; the design does not
implement one.

## 14. Implementation order and freeze checklist

1. Freeze this design note (this commit).
2. Owner decisions O-1–O-9 are recorded as resolved in §12; the design review is working-only at
   `.tmp/reviews/17-mmc-engine.md`.
3. 17A: shared `Clock`/pool-draw helper; `mmc` module and `run_cycle`; named 17A tests; spec-17 and development
   documentation updates.
4. 17B: `BreakCheck`, `MmcStatistics`, `MmcProgress`/`MmcStateSink`, the block loop, goals/aborts/write targets;
   named 17B tests; the remaining spec-17/development updates.
5. The design branch is synced to `main` at `c436dc9` (the 25A1 energy-editor merge); re-merge current `main` if
   it moves, run `./tools/verify.sh all --require`, and freeze the completion commit.
6. One fresh completion review at `.tmp/reviews/17-mmc-engine.md`; a Blocker/Major means a new commit, a new
   freeze, and a fresh review. No committed review record.
7. Delete this design note before the merge. No merge/tag/push is performed by the builder.
8. 17C (MMC `.mcs` shape/reader) is a separate Step 18 change after this engine change.

No production code or tests are part of this design commit; the note is the working design artifact. The
implementation starts only after the design review. The owner decisions are already recorded in §12.
