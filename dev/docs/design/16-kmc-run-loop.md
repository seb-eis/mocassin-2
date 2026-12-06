# Design 16 — KMC run loop (slice 2)

Status: **design-review, frozen before implementation.** This is a design-only change for
`change/16-kmc-run-loop`. It adds no production code, no tests, and no package/format change. This change declares
`design-review` only; the working review is `.tmp/reviews/16-kmc-run-loop.md`; no committed review record is
created; the design note is deleted before the merge. The design freeze is on top of `main` at `0785d54`, the
landed process change.

This note resolves the slice-2 decisions left open by spec-16: the `KmcEngine::run` orchestration, goals and
overshoot, the pre-run reset order, the `RawMax` update, the block loop and `writeOutCount` arithmetic, abort
precedence, the `StateSink`/`ProgressSink`/`Clock` seams, the state-write decision points, the summary/exit
mapping, and the named acceptance evidence. It also records the RawMax ADR `0018`, written in this design commit.
ADR `0017` is the landed process change.

## 1. Scope, slice assessment, and non-goals

### 1.1 In scope

- `KmcEngine::run` and its block/pre-run orchestration.
- `KmcGoals` construction, cumulative `mcs`/`cycles`, pre-run overshoot, and the effective total.
- The exact `RawMax` update, `K_auto`, `K_norm`, and `dt` refresh at the pre-run boundaries.
- Pre-run chunking, the pre-run reset, `prerun.mcs` checkpoints, and the pre-run abort path.
- The main block loop, `writeOutCount` target arithmetic/coalescing, the final-write guarantee, and the
  cancellation/completion/time-limit/rate-limit order.
- `KmcSummary` completion fields and the exit-code mapping, including `AlreadyCompleted`.
- The `StateSink`/`StateSnapshot`, `ProgressSink`, and `Clock` seams and the recording/failing/no-op test doubles.
- The state-write decisions; no `.mcs` byte layout, writer, or reader.
- Tests: run orchestration, write counts, progress/ETA, abort boundaries, pre-run reset, `RawMax`, allocation, and
  the state-sink failure path.

### 1.2 Out of scope

- Resume (`KmcResumeState`, the resume validation/restore, and the resumed phase continuation) — slice 3. In
  slice 2 the engine-level `AlreadyCompleted` summary reports `phase = Main`; slice 3 replaces that with the
  stored resumed phase. The enum and the exit-18 mapping are slice-2 contract now.
- The `.mcs` schema, MessagePack writer/reader, atomic file I/O, state hash, and full resume validation — Step 18.
- The production `mocassin-sim` run path, job folders, signals, logging, `solver.json`, batch/HPC, and
  extensions — Step 19.
- MMC — spec-17. Evaluation and analysis — spec-20.
- Any `.msl`/payload/compiler change, any new external crate, and any context memory-plan entry for the engine's
  live statistics.
- Changing the slice-1 cycle semantics. Slice 2 calls the existing `run_cycle`; it does not move selection,
  energy, acceptance, counters, state application, or tracker/histogram updates.

### 1.3 Slice assessment

Slice 2 is one reviewable change. It adds three small seam modules (`sink.rs`, `progress.rs`, `clock.rs`), grows
the engine with the run loop and the summary types, adds one small `StatisticsCollector::reset`, and adds roughly
two dozen focused tests. That is comparable to slice 1 (the cycle engine plus live statistics). It does not need
a further split: pre-run and the main loop share the same `run` state machine, the same sink decisions, and the
same `KmcSummary`, and splitting them would duplicate the summary/goal/abort plumbing and leave a half-run engine
that no caller can use. The only natural sub-slice would be "write seam types without `run`", which has no
production value. Slice 2 is therefore kept whole.

### 1.4 Normative pages in this change

This design commit updates:

- `dev/docs/adr/0018-rawmax-backjump-and-mcs-rate.md` and its row in `dev/docs/adr/README.md`; ADR `0017` is the
  landed process change.

The implementation commit updates:

- `dev/docs/specifications/spec-16-kmc-engine.md` — only where this note resolves a wording ambiguity: the
  `writeOutCount` cursor rule at main start (skip targets already passed by pre-run overshoot), the pre-run
  terminal-checkpoint order, the sink-failure precedence, the `AlreadyCompleted` summary phase for slice 2, and
  the pre-run checkpoint-count bound. The formula `chunk = max(1, pre_run / 100)` is preserved unchanged; it
  implies up to 199 pre-run chunks for goals in `[100, 199]` and a different integer-division cadence above that.
  The spec's "at most 100 writes" is false. The implementation commit corrects that sentence, and any mirror in
  `spec-14-simulation-context-initialization.md`, `quality-strategy.md`, or `data-contracts.md`, to the exact
  bound stated in §7.4. The acceptance rows themselves are unchanged.
- `dev/docs/specifications/spec-18-tracking-statistics-and-state-writer.md` — only if the implementation confirms
  a `StateSnapshot` field or reason string; no schema change.
- `dev/docs/specifications/spec-19-solver-cli-hpc-and-extensions.md` — no change; it already owns the production
  wiring of the seams.
- `AGENTS.md` §1 and `dev/docs/specifications/README.md` "Implementation boundary" — the stale status prose is
  updated in the implementation commit, not in this design commit. It currently says spec 16 is next/not
  implemented; the implementation commit records spec 16 slices 1–2 as implemented and names resume as the
  remaining slice.
- `dev/docs/development/solver-architecture.md` — only if the implementation evidence changes the KMC paragraph.

The design commit contains only this note, ADR `0018`, and its index row. It does not touch the specifications,
the other ADRs, or the status prose.

## 2. Settled owner decisions

These are fixed and are not reopened by this design:

| # | Decision |
| --- | --- |
| 1 | `RawMax` follows the exact original back-jump-safe control flow in spec-16 §7: on every energy-evaluated pre-run cycle, a forward raw value above 1.0 returns before either update; otherwise the forward value is folded in, and the reverse `exp(-b10)` term is evaluated only when `b01 < b10`. `RawMax` is monotone, is preserved through the pre-run reset, and is never updated in the main run. |
| 2 | The rate abort is **MCS/s**, not the original cycles/s. It uses cumulative `mcs` over the run-wide elapsed clock, so the pre-run does not bias the rate or the ETA. |
| 3 | `writeOutCount = 0` writes only the final main state. `N > 0` writes up to `N` intermediate main states at the evenly spaced cumulative-MCS targets plus the final state. Pre-run checkpoints are separate and are not controlled by `writeOutCount`. |
| 4 | Step 16 remains library-only. The engine emits no output; Step 19 wires the sinks, clock, and job paths. |
| 5 | Slice 2 excludes resume. `KmcEngine::new` continues to reject a `Resumed` context with exit 12 until slice 3 supplies `KmcResumeState`. |
| 6 | The RawMax correction is recorded in ADR `0018-rawmax-backjump-and-mcs-rate.md`, written in this design commit; the process change takes `0017`. |

## 3. Module layout and public API

```text
kmc/mod.rs        re-exports the new types and traits
kmc/engine.rs     KmcEngine::new, run_cycle (unchanged), run, goals, pre-run/main helpers
kmc/outcome.rs    KmcOutcome (unchanged) plus KmcPhase, KmcAbort, KmcGoals, KmcSummary
kmc/error.rs      KmcError::StateSink and the exit-code mapping
kmc/sink.rs       StatePhase, StateSnapshot, StateSink, StateSinkError
kmc/progress.rs   KmcProgress, ProgressSink
kmc/clock.rs      Clock, SystemClock
kmc/statistics.rs StatisticsCollector::reset for the pre-run reset
kmc/rules.rs      unchanged
kmc/selection.rs  unchanged
kmc/trace.rs      unchanged
```

### 3.1 Engine and options

```rust
pub struct KmcEngine<'a> {
    ctx: &'a mut SimulationContext,
    model: Arc<ParameterizedModel>,
    rules: RuleIndex,
    stats: StatisticsCollector,
    goals: KmcGoals,
    // Immutable run settings copied at construction so the loop does not re-read the job.
    settings: KmcRunSettings,
    time_sum: f64,
    time_compensation: f64,
    trace: Option<&'a mut dyn TraceSink>,
    terminal_zero_selectable: bool,
    frequency_precheck: bool,
    use_fast_exp: bool,
}

pub struct KmcOptions<'a> {
    pub frequency_precheck: bool, // default true; forced false by `deterministic`
    pub jump_logging: bool,       // default true; forced false by `noJumpLogging`
    pub jump_log_max_ev: f64,     // default 5.0; finite and positive
    pub max_statistics_bytes: u64, // default 256 MiB; fail closed before allocation
    pub trace: Option<&'a mut dyn TraceSink>,
}

impl<'a> KmcEngine<'a> {
    pub fn new(ctx: &'a mut SimulationContext, options: KmcOptions<'a>) -> Result<Self, KmcError>;
    pub fn run_cycle(&mut self) -> Result<KmcOutcome, KmcError>; // unchanged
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

`KmcOptions` deliberately does **not** gain `resume` in slice 2. The spec's final API includes it; slice 3 adds
it together with the resume restore. `KmcEngine::new` computes `goals` before refreshing `dt`, so the first
`dt` already uses the effective `K_norm` of the fresh context.

`KmcRunSettings` is a private `Copy` snapshot:

```rust
#[derive(Clone, Copy)]
struct KmcRunSettings {
    use_prerun: bool,
    no_saving: bool,
    write_out_count: u32,
    time_limit_s: Option<u64>,
    min_success_rate: Option<f64>,
}
```

It is read once from `ctx.job.settings.flags` and `ctx.job.settings` in `new`. The engine never mutates the job
settings. `use_prerun` is true only when the flag is set and `pre_run_mcsp > 0`.

### 3.2 Summary and goal types

```rust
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
    pub main_base: u64,
    pub initial_total: u64,
    pub total: u64,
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
```

`KmcAbort::exit_code` maps `Completed -> 0`, `AlreadyCompleted -> 18`, `TimeLimit | RateLimit -> 14`,
`Cancelled -> 15`. `KmcSummary::exit_code` delegates to it. The state-sink error is an error (exit 16), not a
summary. `mocassin-types::ExitCode` already carries `AlreadyCompleted = 18`; slice 2 adds no enum variant.

`KmcGoals` is `Copy`; `total` is the only mutable field across the run. `KmcGoals` is exposed on the engine, the
summary, and the snapshot.

### 3.3 Error addition

```rust
pub enum KmcError {
    #[error(transparent)]
    Context(#[from] ContextError),          // 12, 13, or 15
    #[error("KMC invariant violated: {what}")]
    Invariant { what: &'static str },       // 13
    #[error("state sink failed: {0}")]
    StateSink(#[from] StateSinkError),      // 16
}
```

`KmcError::exit_code` returns 16 for `StateSink`, delegates for `Context`, and 13 for `Invariant`.

## 4. Borrow structure

The engine owns one `&mut SimulationContext` for its whole life. Rule and direction reads go through the engine's
`Arc<ParameterizedModel>`, so `EnergyEngine::new(&mut *self.ctx)` always gets the single mutable context borrow.
No struct stores both the context and an `EnergyEngine`.

`run` is a `&mut self` method with three independent borrowed seams: `progress: &mut dyn ProgressSink`,
`state_sink: &mut dyn StateSink`, and `clock: &dyn Clock`. The sink and progress implementations are not engine
fields, so they cannot conflict with the engine borrow.

A state write is a short immutable borrow:

```rust
fn write_state(
    &self,
    sink: &mut dyn StateSink,
    phase: StatePhase,
    abort_reason: &'static str,
    is_final: bool,
) -> Result<(), KmcError> {
    sink.write(StateSnapshot {
        phase,
        abort_reason,
        is_final,
        goals: self.goals,
        context: self.ctx,
        statistics: &self.stats,
    })
    .map_err(KmcError::StateSink)
}
```

`&self.ctx` is a reborrow of the mutable field; the immutable borrow ends when `write` returns. The block loop
then mutably calls `run_cycle`. A snapshot is never held across a cycle. This is the only supported order.

The clock is read only at a chunk/block boundary and at the start of `run`. `run` captures
`wall_start = clock.elapsed()` before any cycle; each boundary reads `clock.elapsed()` exactly once and derives
`elapsed` and the batch duration from it. The pre-run reset does not reset the wall clock or its origin.

## 5. Goals, phases, and the already-completed entry

### 5.1 Goal derivation

Let `m = ctx.lattice.mobile_count()` (the context's validated non-void environment count), and let
`pre_run = ctx.goals.prerun` when `settings.use_prerun` is true, else 0. `main_base = ctx.goals.main`.

```text
initial_total = round_up_100(pre_run + main_base)       # when pre_run > 0
initial_total = round_up_100(main_base)                 # when pre_run == 0
total         = initial_total
cycles_per_block = max(1, initial_total / 100)
```

`round_up_100` is `((value + 99) / 100) * 100` with checked `u64` arithmetic. The context has already validated
`pre_run + main_base` and its own rounded total; the engine recomputes only because the context's rounded total
includes a skipped pre-run. `main_base` is positive for a reader-validated KMC package (`target_mcsp > 0` and
`mobile_count > 0`), so `initial_total >= 100` and `cycles_per_block >= 1` in production. The engine still uses
`max(1, …)` and handles a zero `initial_total` defensively.

`KmcEngine::new` returns `ContextError::InvalidInput { what: "goal overflow" }` (exit 12) if the recomputation or
`initial_total + overshoot` overflows `u64`.

### 5.2 Phase

`phase` is a local `KmcPhase` in `run`, starting at `Prerun` when `goals.pre_run > 0` else `Main`. It is passed
to progress and mapped to `StatePhase` for writes. There is no persistent phase field in the engine; the slice-3
resume reads its own stored phase.

### 5.3 Already completed and the zero-length run

At `run` entry, before the pre-run, if `ctx.counters.mcs >= goals.total`:

- If `goals.total == 0` and `ctx.counters.mcs == 0`, this is a fresh zero-length run: return
  `abort = Completed`, `phase = Main`, write one final state unless `NoSaving`, and call `on_finish`. A reader-
  validated KMC package cannot reach this (`target_mcsp > 0`), but the branch is total and deterministic.
- Otherwise (`total > 0`, or a defensive `mcs > 0` with `total == 0`) return `abort = AlreadyCompleted`,
  `phase = Main`, `final_state_written = false`, no sink call, and `on_finish`.
- `AlreadyCompleted` is the only non-error path that writes nothing.

The context's `InitOutcome::AlreadyCompleted` is the primary completed-state path: Step 14 returns it before a
context exists, and Step 19 maps it to exit 18. The engine branch above covers the case where a context exists
and `mcs >= total` at `run` entry. Slice 2 tests the branch with a pre-seeded fresh context; slice 3 will reach it
through a resumed `Run`/`Completed` phase.

Because slice 2 rejects `ContextOrigin::Resumed` in `new`, the `AlreadyCompleted` summary's `phase` is `Main` in
this slice. Slice 3 replaces it with the stored phase. The enum and exit mapping are slice-2 contract now.

## 6. `run` orchestration

The top-level order is:

```text
run(cancel, progress, state_sink, clock):
    wall_start = clock.elapsed()
    block_start = wall_start
    last_boundary = Boundary::zero()
    final_written = false

    if mcs >= total: return entry_completed()          # §5.3

    phase = if goals.pre_run > 0 { Prerun } else { Main }

    if phase == Prerun:
        chunk = max(1, goals.pre_run / 100)
        loop:
            for _ in 0..chunk:
                outcome = run_cycle()?                   # on error -> final "error" write, Err
                observe_raw_max(&outcome)                # §7.1
            now = clock.elapsed()                        # one read per chunk
            boundary = boundary(now, wall_start, block_start); block_start = now
            last_boundary = boundary
            recompute_normalization()?                   # K_auto, K_norm, dt
            write_checkpoint(Prerun, "prerun", false)?   # unless NoSaving
            progress.on_progress(&progress(Prerun, goals.pre_run, boundary))
            if cancel.load(Relaxed): return finish(Cancelled, Prerun, boundary, &mut final_written)?
            if mcs >= goals.pre_run:
                reset_pre_run()?                         # §7.3
                phase = Main
                break
            if timeout(boundary): return finish(TimeLimit, Prerun, boundary, &mut final_written)?
            if rate_limit(boundary): return finish(RateLimit, Prerun, boundary, &mut final_written)?

    # Main. The target cursor starts after the pre-run overshoot (§8.2).
    targets = TargetCursor::new(goals.pre_run, goals.total, settings.write_out_count, mcs)
    if mcs >= goals.total:
        # Defensive zero-main run after a pre-run reset; only reachable with a malformed goal.
        return finish(Completed, Main, last_boundary, &mut final_written)

    loop:
        for _ in 0..goals.cycles_per_block:
            outcome = run_cycle()?                       # on error -> final "error" write, Err
        now = clock.elapsed()                            # one read per block
        boundary = boundary(now, wall_start, block_start); block_start = now
        last_boundary = boundary
        while let Some(target) = targets.next(mcs):
            write_checkpoint(Main, "running", false)?     # one call per crossed distinct target
        progress.on_progress(&progress(Main, goals.total, boundary))
        if cancel.load(Relaxed): return finish(Cancelled, Main, boundary, &mut final_written)?
        if mcs >= goals.total: return finish(Completed, Main, boundary, &mut final_written)?
        if timeout(boundary): return finish(TimeLimit, Main, boundary, &mut final_written)?
        if rate_limit(boundary): return finish(RateLimit, Main, boundary, &mut final_written)?
```

`finish` does not read the clock again. It uses the `boundary` already computed for the block/chunk, writes the
final state unless `NoSaving`, constructs the summary with `final_state_written`, calls
`progress.on_finish(&summary)`, and returns `Ok(summary)`. A sink failure in `finish` returns
`KmcError::StateSink` and no summary/`on_finish`.

The `run_cycle` error path is shared:

```text
cycle_error(error):
    write_final_if_saving(phase, "error")?   # a sink failure here replaces `error`
    return Err(error)
```

It does not emit `on_progress` or `on_finish`; the run is an error, not a summary. This is the only place a
data/numeric error is converted into a state write.

`Boundary` is a private `Copy` value:

```rust
struct Boundary {
    elapsed_s: f64,
    batch_s: f64,
    mcs_rate: f64,
    cycle_rate: f64,
}
```

`elapsed_s = (now - wall_start).as_secs_f64()`, `batch_s = (now - block_start).as_secs_f64()`, and the rates use
the cumulative counters over `elapsed_s` (zero when `elapsed_s == 0`). The wall clock is run-wide and is **not**
reset by the pre-run reset; `block_start` stays at the last chunk/block finish, so the first main block duration
is measured from the pre-run finish.

## 7. Pre-run

### 7.1 `RawMax`

`RawMax` starts at the context value (zero fresh, restored on resume in slice 3). In the pre-run loop, after each
`run_cycle` whose `KmcOutcome::energies` is `Some` (accepted, rejected, start-unstable, end-unstable), the engine
applies the exact rule:

```rust
fn observe_raw_max(&mut self, outcome: &KmcOutcome) {
    let Some(energies) = outcome.energies else { return; }; // skipped / blocked: no energy work
    let raw_forward = acceptance_exponential(energies.barrier_forward, self.use_fast_exp);
    if raw_forward > 1.0 {
        return; // original MC_CONST_JUMPLIMIT_MAX early return: neither update runs
    }
    let mut raw = self.ctx.normalization.raw_max.max(raw_forward);
    if energies.barrier_forward < energies.barrier_backward {
        raw = raw.max(acceptance_exponential(-energies.barrier_backward, self.use_fast_exp));
    }
    self.ctx.normalization.raw_max = raw;
}
```

The barriers are the with-field `b01`/`b10`. The early return is before the forward and reverse updates; the
reverse term is reached only for a forward raw value at or below 1.0. `RawMax` is monotone. It is never updated in
the main run and is not reset by the pre-run reset. The reverse branch is preserved exactly even though, as in the
original, it is dominated by the forward value in that branch; §14 records the ADR.

### 7.2 Chunk normalisation

After each chunk, before the reset or an abort check:

```text
k_auto = 1 / raw_max        if raw_max is finite and > 0, else 1
k_norm = k_fix * k_auto     if finite and > 0, else k_fix
if k_norm is not finite or <= 0: exit 13 (NonFiniteFactor "K_norm")
dt = dof * k_norm / (nu_max * selectable_count)
if dt is not finite or <= 0: exit 13
```

`nu_max`, `dof`, and `k_fix` are fixed at context construction. A zero selectable count is exit 12
(`NoSelectableJumps`) before the division. `K_auto`/`K_norm` are recomputed only at chunk boundaries, not every
cycle, so `dt` is constant inside a chunk. `K_fix` is validated by the context; the engine rechecks the combined
`K_norm`.

### 7.3 Pre-run completion and reset

On `mcs >= goals.pre_run` after a chunk (and after the ordinary checkpoint and progress), in this exact order:

1. `overshoot = mcs.saturating_sub(goals.pre_run)`.
2. `goals.total = goals.initial_total.checked_add(overshoot)`, exit 12 (`goal overflow`) on overflow.
3. Zero every `ctx.counters.per_particle` entry (`ParticleCounters::default()`), preserving `counters.cycles` and
   `counters.mcs`.
4. `ctx.time_s = 0.0`; `time_sum = 0.0`; `time_compensation = 0.0`.
5. `self.stats.reset()`: zero the global, mobile, and static tracker arrays, every histogram bin, every
   underflow/overflow counter, and every `accepted_count`. The reset uses `fill`/`iter_mut` and allocates
   nothing.
6. Keep `ctx.normalization.raw_max`, `k_auto`, and `k_norm`; recompute `dt` for the reset state.
7. Keep the cumulative `cycles`/`mcs` and the run-wide wall clock/origin; clear `terminal_zero_selectable` (the
   context did not fail; the cycle loop stopped because the pre-run goal was met, not because the pool emptied).
8. Switch `phase = Main`. If `mcs >= goals.total` immediately (a defensive zero-main run), finish `Completed`
   without running a main block.

The cumulative `mcs` at reset is `pre_run + overshoot`. The main run then adds
`initial_total + overshoot - (pre_run + overshoot) = initial_total - pre_run` accepted steps, so the overshoot is
counted exactly once and the final accepted count is `initial_total + overshoot` (plus any final block
overshoot).

`counters.per_particle` is reset, not `counters.cycles`/`counters.mcs`; `ctx.time_s` is reset, but the wall clock
and `wall_start` are not. `lattice_energy_ev`, the RNG, the lattice, the pools, and the normalization factors are
not reset.

### 7.4 Pre-run writes and aborts

- Every chunk writes a non-final `prerun.mcs` checkpoint (`StatePhase::Prerun`, reason `"prerun"`,
  `is_final = false`) unless `NoSaving`, including the chunk that completes the pre-run. This is the resume
  granularity and is not controlled by `writeOutCount`.
- The checkpoint count is a pure function of `pre_run` and is tested directly:

  ```text
  chunk_count(pre_run) = ceil(pre_run / max(1, pre_run / 100))
  ```

  - For `pre_run < 200` the floor gives `max(1, pre_run / 100) = 1`, so the count is exactly `pre_run`
    (up to 199). This is the floor that prevents the below-100-cycle hang.
  - For `pre_run >= 200` the count is `ceil(pre_run / floor(pre_run / 100))`; it is never above 199, and it is
    exactly 100 when `pre_run` is a positive multiple of 100.
  - The count is independent of `writeOutCount`, `NoSaving` suppresses all of the writes without changing the
    cadence, and the implementation commit replaces the false "at most 100 writes" sentence in spec-16 and its
    mirrors with this exact bound.

  A `pre_run_checkpoint_count` helper is covered by a table test (`2 -> 2`, `99 -> 99`, `100 -> 100`,
  `199 -> 199`, `200 -> 100`, `250 -> 125`, `299 -> 150`, `9999 -> 101`, `10_000 -> 100`) so the corrected prose
  is testable.
- Progress is emitted after the checkpoint.
- Abort order at the chunk boundary is: cancellation, pre-run completion, time limit, rate limit. Cancellation
  wins over completion; completion wins over the limits.
- A terminal pre-run abort does not reset. It writes a final `prerun.mcs` (`is_final = true`) with the terminal
  reason (`"cancelled"`, `"timeLimit"`, `"rateLimit"`), emits `on_finish`, and returns a summary with
  `phase = Prerun`. A cycle error writes a final `prerun.mcs` with reason `"error"` and returns the error.
- Because the ordinary checkpoint is written before the abort evaluation, a terminal chunk can produce two calls
  at the same boundary: the non-final `"prerun"` checkpoint and the final terminal checkpoint. This is the literal
  spec-16 §7 order and is harmless: the final write replaces the file in Step 18. The tests assert both reasons on
  a terminal chunk.
- `NoSaving` suppresses every pre-run write, including the final one; `final_state_written = false`.

## 8. Main loop, `writeOutCount`, and aborts

### 8.1 Block loop

A main block runs exactly `goals.cycles_per_block` cycle attempts. The loop is `for _ in 0..cycles_per_block`
(checked count), not a while on MCS; accepted steps are only one outcome. A cycle error ends the block early and
takes the shared error path. Completion is tested only at block boundaries, so the run may overshoot `total` by at
most one block of attempts.

At each boundary: read the clock once, compute `Boundary`, write crossed targets, emit progress, then evaluate
aborts in order. The engine-side loop performs no heap allocation; the sink and progress callbacks may allocate.

### 8.2 `writeOutCount` target arithmetic

Let `N = settings.write_out_count`, `base = goals.pre_run` (the pre-run target, not the effective total), and
`span = goals.total.saturating_sub(base)`.

- `N == 0` or `span == 0`: no intermediate targets; only the final write.
- `N > 0`: for `k = 1..=N`, `t_k = base + floor(k * span / (N + 1))`, computed in `u128` and converted back to
  `u64` (the result is bounded by `total`, so the conversion cannot fail; a failure is an invariant).
- At main start (after the pre-run reset, or immediately on a no-pre-run run), the cursor is initialized to the
  first `k` with `t_k > mcs`; `last_target = mcs`. Targets at or below the current cumulative `mcs` are **not**
  rewritten. This is the same rule spec-16 §8 states for resume, applied to the pre-run overshoot head start; it
  is why a run with a pre-run may write fewer than `N` intermediates.
- At each block boundary, advance the cursor over every `t_k <= mcs`:
  - if `t_k >= total`, all later targets are terminal or beyond; stop issuing targets for the rest of the run;
  - if `t_k <= last_target`, the target is a duplicate/zero-distance collapse; advance without a write;
  - otherwise write one intermediate `run.mcs` (`StatePhase::Main`, reason `"running"`, `is_final = false`) and
    set `last_target = t_k`.
- Several distinct targets may be crossed in one block; the engine writes one call per newly satisfied distinct
  target, in ascending order. This is what makes "exactly `N` intermediates when `N` distinct targets are crossed"
  true even for a large block size. The final state is always a separate call after the last block, even when
  that block also crossed the last target.
- A short run (completion, limit, cancel before all targets) writes only the targets it crossed, plus the final
  state. Targets that collapse to the same value, to `base`, or to `total` are coalesced by the cursor rule.

Examples (used by the tests):

| base | total | N | targets `t_k` | note |
| ---: | ---: | ---: | --- | --- |
| 0 | 200 | 0 | none | final only |
| 0 | 200 | 3 | 50, 100, 150 | exactly 3 + final |
| 0 | 200 | 199 | 1, 2, …, 199 | last target 199 is crossed at the terminal block |
| 20 | 200 | 179 | 21, 22, …, 199 | first target 21; the formula can never reach `total` |
| 0 | 200 | 1000 | 0, 0, 1, 1, …, 199 | duplicates coalesced; fewer than 1000 writes |

The floor formula gives `t_N < total` whenever `span > 0`, because `N < N + 1`; the `t_k >= total` guard is
defensive only. `writeOutCount` is not used for the pre-run and does not change the pre-run checkpoint count.

### 8.3 Abort order

At a main block boundary, after the intermediate writes and progress, evaluate in this exact order:

1. **Cancelled.** `cancel.load(Ordering::Relaxed)` is true. Reason `"cancelled"`, exit 15. Cancellation wins over
   completion and both limits.
2. **Completed.** `mcs >= goals.total`. Reason `"completed"`, exit 0. Completion wins over both limits.
3. **Time limit.** `time_limit_s = Some(limit)`, `elapsed_s >= 1.0`, and
   `elapsed_s + boundary.batch_s > limit as f64`. Reason `"timeLimit"`, exit 14. The rule is the original
   predictive ETA check: it never aborts before one second, and it can overshoot the limit by at most the block
   that runs after a passing check.
4. **Rate limit.** `min_success_rate = Some(rate)`, `rate > 0.0`, `elapsed_s > 0.0`, and
   `mcs as f64 / elapsed_s < rate`. Reason `"rateLimit"`, exit 14. `rate` is **MCS/s**; `mcs` and `elapsed_s`
   are cumulative/run-wide, so the pre-run is in both the numerator and the denominator. There is no
   cycles/s fallback and no main-only numerator.

`min_success_rate = Some(0.0)` is not a rate abort (the spec says "set and positive"). The reader already rejects
negative/non-finite rates. `time_limit_s = Some(0)` is reader-rejected. There is no equilibrium abort in KMC.

Cancellation is checked only between chunks/blocks; a block already running is completed. There is no mid-block
cancel.

### 8.4 Final-write guarantee

Unless `NoSaving`, the run attempts exactly one **final** state write (`is_final = true`) on every terminal
outcome:

| Outcome | Phase | Reason | Exit | Final write |
| --- | --- | --- | ---: | --- |
| Completion | Main | `"completed"` | 0 | yes |
| Pre-run completion | — | — | — | no; it resets and continues |
| Time limit | current | `"timeLimit"` | 14 | yes |
| Rate limit | current | `"rateLimit"` | 14 | yes |
| Cancellation | current | `"cancelled"` | 15 | yes |
| Cycle data/numeric error | current | `"error"` | 12/13 | yes, then return the error |
| State-sink failure | — | — | 16 | the failed call is the last call; no retry |
| Already completed | — | — | 18 | no |
| `NoSaving` | — | — | 0/14/15 | no; `final_state_written = false` |

The final write is a separate call from any intermediate just written at the same boundary. A sink failure on any
write, including the final one, stops the run immediately with `KmcError::StateSink` (exit 16); there is no retry
and no `on_finish`. If a final write fails while handling a cycle error or a terminal abort, the sink error wins
over the original error/summary because the state could not be saved.

`final_state_written` is true only after a successful final write; intermediate and pre-run checkpoints do not set
it.

## 9. State, progress, and clock seams

### 9.1 State sink

```rust
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum StatePhase { Prerun, Main }

pub struct StateSnapshot<'a> {
    pub phase: StatePhase,
    /// running, prerun, completed, timeLimit, rateLimit, cancelled, error
    pub abort_reason: &'static str,
    pub is_final: bool,
    pub goals: KmcGoals,
    pub context: &'a SimulationContext,
    pub statistics: &'a StatisticsCollector,
}

pub trait StateSink {
    fn write(&mut self, snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError>;
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct StateSinkError {
    pub message: String,
}

impl StateSinkError {
    pub fn new(message: impl Into<String>) -> Self;
}
impl core::fmt::Display for StateSinkError { /* message */ }
impl std::error::Error for StateSinkError {}
```

`StatePhase::Prerun` maps to `.mcs` `metadata.phase = "prerun"`; `StatePhase::Main` maps to `"run"`. `KmcPhase`
and `StatePhase` are intentionally distinct: `KmcPhase` is the engine/progress phase and `StatePhase` is the
persistence contract. Conversion is exhaustive (`Prerun -> Prerun`, `Main -> Main`).

Step 16 decides when to write; Step 18's solver-side adapter converts the borrowed snapshot into the wire
document and writes it atomically. Step 16 never writes bytes and never sees a path. Tests use a recording,
failing, or no-op sink; they inspect only the snapshot fields.

### 9.2 Progress

```rust
pub struct KmcProgress {
    pub phase: KmcPhase,
    pub mcs: u64,
    pub goal: u64,             // pre_run in the pre-run, total in the main run
    pub cycles: u64,
    pub elapsed_s: f64,
    pub simulated_time_s: f64,
    pub mcs_rate: f64,
    pub cycle_rate: f64,
    pub eta_s: Option<f64>,    // (goal - mcs) / mcs_rate when mcs_rate > 0
    pub k_norm: f64,
    pub raw_max: f64,
}

pub trait ProgressSink {
    fn on_progress(&mut self, progress: &KmcProgress);
    fn on_finish(&mut self, summary: &KmcSummary);
}
```

- `on_progress` is called after every pre-run chunk and every main block, including the terminal one, using the
  boundary already computed. The pre-run completion chunk emits `phase = Prerun`, `goal = pre_run` before the
  reset; the first main progress emits `phase = Main`, `goal = total`.
- `on_finish` is called exactly once on an `Ok` summary (including `AlreadyCompleted`), after the final write.
  It is not called on `Err`.
- ETA uses `mcs`/`goal` as cumulative values and `mcs_rate = mcs / elapsed_s`; `eta_s = None` when the rate is
  zero. The tests use this exact formula as the oracle.
- The engine emits no stdout/stderr/tracing itself. A sink may allocate; the engine loop does not.

### 9.3 Clock

```rust
pub trait Clock {
    fn elapsed(&self) -> Duration;
}

pub struct SystemClock {
    origin: Instant,
}

impl SystemClock {
    pub fn new() -> Self;
}
impl Default for SystemClock { /* new() */ }
impl Clock for SystemClock {
    fn elapsed(&self) -> Duration { self.origin.elapsed() }
}
```

`run` captures `wall_start = clock.elapsed()` at entry and reads the clock once per chunk/block boundary. The
elapsed values are relative to `wall_start`, so a `SystemClock` created before `run` and a `ManualClock` starting
at a non-zero duration both behave the same. `ManualClock` in tests uses interior mutability (`Cell<Duration>`) so
`elapsed()` can stay `&self`; a recording progress sink advances it on a fixed schedule. This makes timeout, rate,
and ETA deterministic without sleeping.

## 10. Exit codes and summary

| `KmcAbort` | Exit | Meaning |
| --- | ---: | --- |
| `Completed` | 0 | `mcs >= total` |
| `AlreadyCompleted` | 18 | the target was already reached; no work |
| `TimeLimit` | 14 | predictive wall-clock limit |
| `RateLimit` | 14 | cumulative MCS/s below the configured rate |
| `Cancelled` | 15 | the caller's flag was set between blocks |

`KmcError` maps `Context` by `ContextError::exit_code` (12/13/15), `Invariant` to 13, and `StateSink` to 16.

`KmcSummary` semantics:

- `cycles`, `mcs` are cumulative across the pre-run and main run; `phase` is the phase at the terminal boundary.
- `simulated_time_s` is the post-reset simulated time; a pre-run abort reports the pre-run time, and a main run
  reports only main-run time because the reset zeroed it.
- `wall_time_s` includes the pre-run and is `elapsed_s` at the terminal boundary.
- `mcs_rate`/`cycle_rate` are cumulative counters over `wall_time_s`; they are 0 when the clock has not advanced.
- `goals.total` is the effective cumulative target (`initial_total + overshoot` after a completed pre-run; the
  initial total on a pre-run abort or a no-pre-run run).
- `k_fix`/`k_auto`/`k_norm`/`raw_max` are the final normalized values (preserved through the reset).
- `final_state_written` is true only after a successful final write.

## 11. Tests and acceptance evidence

No mocks. Fixtures are the existing real-writer packages (`step-13-populated`, `msl-v1` ceria) and hand-built
in-process variants (`minimal_job`, `forced_job`, the centred KMC job, and field/rule mutations).

Long runs need a **reversible pair**: a forced forward direction at `(0, 2, 0)` plus the backward direction that
the forward rule's `S2` state makes selectable at `(0, 1, ...)`. The forward accepted step changes the start
particle from 2 to 1 and the commit swaps the pool member; the backward step restores it. This keeps
`selectable_jump_count > 0` and advances `mcs` on every accepted cycle, so a test can run to the target without
an absorbing zero-selectable state. The fixture sets both rules' barriers explicitly to the same known `b01`
(the forward and backward `state1`/site energies are set together), so the `RawMax` convergence oracle is
unambiguous and does not rely on an implicit model symmetry. A single forced direction that empties the pool is
used only for the cycle-error and no-retry sink tests. A hand-built self-loop or absorbing rule is not used; the
reversible pair is the real populated geometry and its real rules. Tests that assert exact counter/histogram
counts pass `KmcOptions { frequency_precheck: false, .. }` (or set the rule frequency equal to the cap) so every
cycle is energy-evaluated; the frequency pre-check itself is covered by slice 1.

Doubles:

- `RecordingStateSink { writes: Vec<RecordedWrite> }`, where `RecordedWrite` copies phase, reason, `is_final`,
  goals, `counters.mcs/cycles`, `time_s`, `normalization`, and the tracker/histogram totals from the snapshot.
- `FailingStateSink { fail_on: FailOn }` with `FailOn::Call(usize)`, `FailOn::Final`, or `FailOn::First`;
  it returns `StateSinkError`.
- `NoopStateSink`.
- `RecordingProgress { entries: Vec<KmcProgress>, finished: Option<KmcSummary>, clock: &ManualClock,
  advances: VecDeque<Duration> }`; `on_progress` records and advances the clock, and can set the shared cancel
  flag on the first `Main` entry.
- `ManualClock { now: Cell<Duration> }` with `advance`.
- The counting global allocator in its own test binary.

The tests are grouped by seam:

### 11.1 `tests/kmc_run.rs` — goals, pre-run, aborts, progress

| Test | Fixture / setup | Assertion |
| --- | --- | --- |
| `pre_run_below_one_hundred_cycles_uses_a_one_cycle_chunk_and_completes` | reversible pair, `pre_run_mcsp = 1` so `pre_run = 2`, `target_mcsp = 100` (main base 200); recording sink | Exactly two non-final `prerun` writes before the reset, then a `completed` final; `summary.goals.pre_run == 2`, `initial_total == 300` (round-up of 202), `total == 300`; the run terminates (no hang) |
| `the_pre_run_checkpoint_count_is_the_documented_bound` | pure `pre_run_checkpoint_count` table: `2, 99, 100, 199, 200, 250, 299, 9999, 10_000` | `2, 99, 100, 199, 100, 125, 150, 101, 100`; the count is `pre_run` below 200, at most 199, and exactly 100 at each positive multiple of 100 |
| `the_pre_run_reset_zeroes_per_particle_state_and_preserves_cumulative_totals` | `minimal_job` with the reversible forward/backward pair forced (`(0,2,0)` then the backward direction that becomes selectable), `pre_run = 20`, `target_mcsp = 100` (round-up total 300, block 3), `write_out_count = 179`, `frequency_precheck = false`, cancel scheduled after the first main block | Last pre-run checkpoint's per-particle `success` sum equals its cumulative `mcs` and `mcs >= pre_run`; positive time and nonzero trackers/histograms; first main intermediate (target 21) has per-particle `success` sum = `mcs - pre_run` (3), `time_s` equal to the three main-run steps only (not the pre-run total), histogram total = 6, and small trackers; `cycles` includes the pre-run, `elapsed_s` includes the pre-run |
| `the_pre_run_overshoot_is_added_to_the_total_exactly_once` | reversible pair; `pre_run_mcsp = 100` so `pre_run = 200`, `chunk = 2`, `target_mcsp = 100`; pre-seed `ctx.counters.mcs = pre_run - 1` before `KmcEngine::new` (test-only arithmetic setup) | The crossing chunk runs two accepted cycles and reaches `pre_run + 1`; `summary.goals.total == initial_total + 1`; `mcs` at reset is `pre_run + 1`; final `mcs` is `total` plus at most one block; no double count |
| `raw_max_converges_and_k_norm_is_stable` | one direction, `raw_s1 = 1.0 kT`, `pre_run = 20`; recording sink | `raw_max ≈ acceptance_exponential(1.0, false)` after the first chunk, non-decreasing across checkpoints, `k_auto ≈ 1/raw_max`, `k_norm ≈ k_fix·k_auto`, `dt` stable across the last pre-run chunks |
| `a_forward_raw_above_one_returns_before_updating_raw_max` | one forced direction with a positive no-field barrier and a field term making `b01 < 0` while `b01_noField > 0`; `pre_run = 2`, `chunk = 1`; progress sets the cancel flag after the first pre-run chunk | The single pre-run cycle is accepted; the non-final `prerun` checkpoint and the final `cancelled` snapshot both have `raw_max == 0`, `k_auto == 1.0`, `k_norm == k_fix`; the reverse term was not used |
| `the_back_jump_rule_is_exact` | private `update_raw_max` table: `(raw, b01, b10) -> raw'` | `(0, 1, 2) -> exp(-1)` (forward dominates after the reverse branch), `(0, 2, 1) -> exp(-2)` (no reverse branch), `(0.5, 1, 2) -> 0.5`, `(0, -1, 5) -> 0.0` (early return, neither update) |
| `a_pre_seeded_completed_context_returns_already_completed_without_writing` | fresh `minimal_job`, `pre_run = 0`, set `ctx.counters.mcs = ctx.goals.total` before `KmcEngine::new`; recording sink/progress | `summary.abort == AlreadyCompleted`, `summary.exit_code() == 18`, `phase == Main`, no sink calls, `final_state_written == false`, `on_finish` once, no `on_progress` |
| `the_summary_maps_every_abort_to_its_exit_code` | unit table on `KmcAbort`/`KmcSummary` | `Completed -> 0`, `AlreadyCompleted -> 18`, `TimeLimit -> 14`, `RateLimit -> 14`, `Cancelled -> 15`; `KmcError::StateSink -> 16` |
| `completion_wins_over_timeout` | `ManualClock` advances 100 s per progress; `time_limit_s = 1`; a run that completes in its first block | `summary.abort == Completed`, exit 0, final reason `"completed"`, not `TimeLimit` |
| `cancellation_wins_over_completion` | `cancel` set before `run`; a run that completes in its first block | The first block runs, then `summary.abort == Cancelled`, exit 15, final reason `"cancelled"`; not `Completed` |
| `the_time_limit_aborts_after_one_second_with_at_most_one_block_overshoot` | reversible pair, `pre_run = 0`, `target_mcsp = 100` so `total = 200` and block = 2; `ManualClock` advances 1 s, 2 s, 4 s on the first three progress callbacks; `time_limit_s = 5` | `TimeLimit` at the third boundary, `elapsed_s ≈ 7` (not before 1 s), `elapsed_s <= 5 + 4`, `mcs` is the block-boundary value; final reason `"timeLimit"` |
| `the_rate_limit_uses_cumulative_mcs_over_the_run_wide_clock` | two-pass: first run with `min_success_rate = None` on a job with rejected cycles and a fixed clock schedule, measuring `mcs/elapsed` and `cycles/elapsed` at a boundary; second run with a threshold strictly between them | The second run aborts `RateLimit`; a cycles/s implementation would not. With a pre-run included, `mcs`/`elapsed` at the abort include the pre-run, and the run does not spuriously abort when the threshold is below the cumulative MCS/s |
| `the_eta_uses_cumulative_mcs_over_the_run_wide_clock` | same two-pass fixture; recording progress | Every `KmcProgress.eta_s` equals `(goal - mcs) / (mcs / elapsed_s)` within 1e-12, or `None` when `mcs_rate == 0`; pre-run entries use `goal = pre_run`, main entries use `goal = total` |
| `the_pre_run_does_not_bias_the_rate_or_eta` | a job run with a pre-run and a matching no-pre-run main; recording progress | The cumulative `mcs/elapsed` after the pre-run is the same basis as the main entries; the ETA at the first main block matches `(total - mcs)/mcs_rate`; no `RateLimit`/`TimeLimit` is triggered by the pre-run alone when the main rate is healthy |
| `a_cycle_error_writes_one_final_error_state_and_returns_the_error` | a forced accepted direction that empties the selectable pool after the first accepted step; `target_mcsp` large; recording sink | The second `run_cycle` returns `NoSelectableJumps`; exactly one final write with reason `"error"` and `is_final = true`; `Err(KmcError::Context(...))` exit 12; no `on_finish` |
| `progress_and_finish_are_emitted_with_the_documented_fields` | a short completed run; recording progress | One `on_progress` per chunk/block plus one `on_finish`; the last progress phase/goal match the terminal phase; `on_finish` receives the same summary returned; fields are finite and `eta_s` follows the formula |

### 11.2 `tests/kmc_run_writes.rs` — write points and sink failure

| Test | Fixture / setup | Assertion |
| --- | --- | --- |
| `write_out_count_zero_writes_only_the_final_state` | `minimal_job`, `pre_run = 0`, `target_mcsp = 100`, `write_out_count = 0`, recording sink | Exactly one write: `Main`, `"completed"`, `is_final = true`; `final_state_written = true` |
| `write_out_count_n_writes_n_distinct_intermediates_and_one_final` | same, `write_out_count = 3`; targets 50, 100, 150 of total 200 | Exactly four writes: three `Main`/`"running"`/non-final with `mcs >= 50, 100, 150` and strictly increasing target order, then one `Main`/`"completed"`/final; `final_state_written = true` |
| `write_out_count_coalesces_duplicate_and_terminal_targets` | same, `write_out_count = 1000` (many duplicate targets); plus the private `write_target` table: `(N=3, base=0, total=200) -> 50,100,150`, `(N=199, base=0, total=200) -> last 199`, `(N=179, base=20, total=200) -> first 21`, `(N>0, base=total) -> none` | The run writes each distinct target at most once, never a target `>= total` as an intermediate, and fewer than 1000 intermediates; the helper table matches exactly |
| `a_short_run_writes_at_most_n_intermediates_plus_the_final` | `write_out_count = 100`, cancel flag set on the first main `on_progress` | Intermediate writes `<= 100`, in ascending order, followed by one final `"cancelled"`; `mcs` is below `total` |
| `the_final_write_guarantee_holds_for_completion_time_limit_rate_and_cancellation` | four subcases with the same recording sink | Each terminal outcome produces exactly one final write with the matching reason and phase; completion/time/rate/cancel summaries have `final_state_written = true` |
| `no_saving_suppresses_every_write_but_keeps_progress_and_statistics` | `NoSaving` flag; pre-run + main; recording sink/progress | Zero sink calls (pre-run, intermediate, final); `final_state_written = false`; `on_progress`/`on_finish` still run; counters/time/statistics advance |
| `a_prerun_terminal_chunk_writes_a_checkpoint_then_a_final_state` | `ManualClock`/cancel set at the first pre-run progress; recording sink | Two pre-run writes at the terminal chunk: non-final `"prerun"` and final `"cancelled"`; summary `phase = Prerun`, exit 15 |
| `a_state_sink_failure_stops_the_run_with_exit_16` | `FailingStateSink::First` on a normal run; no-op progress | `Err(KmcError::StateSink)`, exit 16; exactly one sink call; no `on_finish`; no retry |
| `a_state_sink_failure_on_the_final_write_is_not_retried` | `FailingStateSink::Final`; a completed run | All intermediate/pre-run writes succeed, the final call fails once, the run returns exit 16, and there is no second final call or summary |
| `a_state_sink_failure_during_error_handling_returns_exit_16` | a cycle error and `FailingStateSink::Final` | The error-path final write fails; the returned error is `StateSink` (16), not the original cycle error |

### 11.3 `tests/kmc_allocation.rs` — allocation

| Test | Setup | Assertion |
| --- | --- | --- |
| `a_run_loop_to_completion_allocates_nothing` | `minimal_job`, one forced accepted direction, `pre_run = 20`, `target_mcsp = 100`, `NoopStateSink`, `NoopProgress`, `ManualClock`; engine and doubles constructed outside the measured region | After warm-up, `run` to completion allocates zero bytes (counting global allocator); the summary is completed and finite |

The state/progress doubles and the `ManualClock` may allocate; they are constructed and their buffers reserved
before the measured `run`. The engine loop itself performs no `Vec`, `String`, `format!`, `Box`, or collection
growth. Errors are outside the allocation proof.

### 11.4 `tests/kmc_run_real.rs` — real-package acceptance

| Test | Fixture | Assertion |
| --- | --- | --- |
| `the_populated_and_ceria_packages_complete_a_short_run` | `populated_kmc()` and `ceria()`, `target_mcsp` reduced in-process, `pre_run_mcsp = 0`, recording sink | Both complete with `Completed`, finite `mcs`/`cycles`/`simulated_time_s`/`wall_time_s`, no NaN, one final snapshot with the right phase/reason; ceria also reports `jump_statistics() == None` |

### 11.5 Acceptance mapping

| Spec-16 acceptance row | Named evidence |
| --- | --- |
| Pre-run reset zeroes per-particle counters, time, trackers, histograms; preserves `RawMax` and cumulative `mcs`/`cycles`/wall clock; overshoot added once | `the_pre_run_reset_zeroes_per_particle_state_and_preserves_cumulative_totals`, `the_pre_run_overshoot_is_added_to_the_total_exactly_once` |
| Pre-run chunk floor prevents a below-100-cycle hang | `pre_run_below_one_hundred_cycles_uses_a_one_cycle_chunk_and_completes` |
| Normalization converges; back-jump-safe `RawMax`, including the above-1.0 early return | `raw_max_converges_and_k_norm_is_stable`, `a_forward_raw_above_one_returns_before_updating_raw_max`, `the_back_jump_rule_is_exact` |
| Aborts at expected boundaries, one-block overshoot, completion precedence | `completion_wins_over_timeout`, `the_time_limit_aborts_after_one_second_with_at_most_one_block_overshoot`, `cancellation_wins_over_completion` |
| Rate abort is cumulative MCS/s over the run-wide clock; pre-run does not bias rate/ETA | `the_rate_limit_uses_cumulative_mcs_over_the_run_wide_clock`, `the_eta_uses_cumulative_mcs_over_the_run_wide_clock`, `the_pre_run_does_not_bias_the_rate_or_eta` |
| `writeOutCount` exact/up-to-N, `0`, `NoSaving`, final-write guarantee | `write_out_count_zero_writes_only_the_final_state`, `write_out_count_n_writes_n_distinct_intermediates_and_one_final`, `write_out_count_coalesces_duplicate_and_terminal_targets`, `a_short_run_writes_at_most_n_intermediates_plus_the_final`, `the_final_write_guarantee_holds_for_completion_time_limit_rate_and_cancellation`, `no_saving_suppresses_every_write_but_keeps_progress_and_statistics` |
| Completion/`AlreadyCompleted` and exit 18 | `a_pre_seeded_completed_context_returns_already_completed_without_writing`, `the_summary_maps_every_abort_to_its_exit_code` |
| Allocation | `a_run_loop_to_completion_allocates_nothing` |
| State-sink failure path | `a_state_sink_failure_stops_the_run_with_exit_16`, `a_state_sink_failure_on_the_final_write_is_not_retried`, `a_state_sink_failure_during_error_handling_returns_exit_16` |
| Real package acceptance | `the_populated_and_ceria_packages_complete_a_short_run` |

The remaining spec-16 acceptance rows (residence time, selection, occupation pre-check, six outcomes, frequency
pre-check, determinism/trace, `.mcs` round-trip, benchmark) are owned by slice 1, slice 3, or Step 18/19. Slice 2
does not weaken them; it calls the unchanged `run_cycle`.

## 12. Allocation and performance

- `run` success performs no heap allocation with no-op sinks/progress. The target cursor is a small `Copy`
  struct; the boundary/summary/progress values are stack values; the loop has no `Vec`, `String`, `format!`, or
  `Box`.
- The pre-run reset uses `fill`/`iter_mut` on existing allocations; `StatisticsCollector::reset` never resizes.
- The state/progress callbacks may allocate; that is the adapter's cost, not the engine loop's.
- The engine does not add context arrays, memory-plan entries, or a second model/cache. The only new engine
  state is the `KmcGoals` and `KmcRunSettings` copies.
- A `kmc` Criterion benchmark and `rustKmc` baseline remain slice 3/hardening; slice 2 has no new benchmark
  budget beyond the allocation proof. The block loop's cycle count is the same as the existing cycle benchmark
  plus O(N) target arithmetic.

## 13. Irreversible decisions and risks

### 13.1 Irreversible decisions

1. **`RawMax` exact rule.** The early return and the `b01 < b10` reverse branch are fixed by owner approval and
   the follow-up ADR. Changing the branch or the ordering later changes normalization and `dt`, i.e. the
   scientific trajectory.
2. **Rate is MCS/s.** The rate abort's unit is part of the run contract and the state/CLI summary. Reverting to
   cycles/s would require an owner decision and an ADR; the tests pin the unit.
3. **`writeOutCount` means up to `N` intermediate main states plus the final.** Step 18 serializes the same
   decision; changing it changes the `.mcs` file count and resume points.
4. **`AlreadyCompleted = 18` and the summary/error split.** Exit 18 is already in `mocassin-types`; the engine
   keeps `AlreadyCompleted` as a summary (no write) and a sink failure as an error (16). Step 19 maps the
   context's `InitOutcome::AlreadyCompleted` to the same code.
5. **Seam shape.** `StateSnapshot` borrows the context and the live statistics; `StateSink` owns the write
   decision implementation; `ProgressSink` and `Clock` are injected. Reversing the dependency direction (state
   crate -> solver) is forbidden; Step 18 adds the adapter in `mocassin-solver`.

### 13.2 Risks and owners

| Risk | Mitigation | Owner |
| --- | --- | --- |
| `RawMax` normalization drift | Exact early-return/reverse table, real pre-run convergence test, field-driven above-1.0 test; ADR records the preserved original | Builder implements; reviewer verifies against spec 16/ADR |
| Pre-run overshoot double count | Cumulative `mcs`/`cycles`, `total = initial_total + overshoot`, reset test and seeded-overshoot test | Builder |
| Rate/ETA bias from the pre-run | Cumulative MCS over run-wide elapsed; two-pass rate test; ETA oracle | Builder |
| Timeout/rate flakiness | Injected `ManualClock`; one clock read per boundary; deterministic schedule; no sleeping | Builder |
| `writeOutCount` off-by-one or duplicate writes | Pure target table, per-target cursor, exact/up-to-N/coalescing tests, terminal-target case | Builder; reviewer checks the sink call sequence |
| Sink failure hides a data error or is retried | Sink error wins (16), one call, no retry; error-path test | Builder |
| Allocation regression in the block loop | Counting allocator test with no-op seams; reset uses `fill` | Builder |
| Stale implementation status | `AGENTS.md` §1 and specs README updated in the implementation commit | Builder; lead/reviewer check the status prose |
| ADR number collision with the process change | `0017` is the landed process change; `0018` is written in this design commit | Builder |
| Borrow conflict with `EnergyEngine` | Engine-owned `Arc` plus per-call `EnergyEngine::new(&mut *ctx)`; no stored energy engine | Builder |

## 14. Follow-up ADR 0018 (RawMax correction)

ADR `0017` is the landed process change. ADR `0018` is the RawMax correction and is written in this design
commit as `dev/docs/adr/0018-rawmax-backjump-and-mcs-rate.md`, with the matching row in
`dev/docs/adr/README.md`. Its content:

- **Context.** The original `UpdateMaxJumpProbabilityBackjumpSafe` (`MainRoutines.c`) returns immediately when
  the raw forward probability is above the jump-limit constant, then folds the forward probability into
  `RawMax`, then folds `exp(-b10)` only when `b01 < b10`. The pre-run uses this value for `K_auto = 1/RawMax`,
  `K_norm = K_fix·K_auto`, and `dt`. The original rate abort compares `CycleRate` (cycles/s) with
  `MinimalSuccessRate`.
- **Decision.** Preserve the original control flow exactly, including the above-1.0 early return and the
  `b01 < b10` reverse branch; do not "correct" the branch ordering. Use the cumulative MCS/s rate, not cycles/s.
- **Why preserve the early return and branch.** The project's contract is statistical parity, not a silent
  scientific correction (ADR 0005). The early return is the original's over-normalization guard; the reverse
  branch is part of the same guard. Changing either would change `RawMax`, `K_norm`, `dt`, and every downstream
  time/transport observable without an owner decision. The reverse branch is dominated by the forward value in
  exact arithmetic under `b01 < b10`, so preserving it is also observationally stable; removing it would be an
  unnecessary divergence from the original.
- **Why MCS/s.** `MinimalSuccessRate` is the job's accepted-success rate; MCS is the physical progress. Using
  cycles/s lets a high rejection/skip fraction mask a stalled simulation. Cumulative MCS over the run-wide clock
  also matches the ETA denominator and keeps the pre-run from biasing the main rate. The original cycles/s
  comparison is recorded as a known quirk corrected by spec-16.
- **Consequences.** Same-host trajectories follow the original normalization semantics; the rate abort is
  stricter for high-rejection runs; the summary/CLI reports MCS/s. The tests pin the early return, the reverse
  branch, and the MCS/s rate.
- **Alternatives.** Correcting the branch to `b01 > b10` (rejected: a scientific change), removing the reverse
  branch (rejected: unnecessary divergence), and keeping cycles/s (rejected: masks a stalled simulation and
  disagrees with the success-rate name).

## 15. Open questions and resolutions

There is one process-level open item and no blocking technical ambiguity:

1. **ADR number.** The process change takes ADR `0017`; the RawMax ADR is `0018` and is written in this design
   commit as `dev/docs/adr/0018-rawmax-backjump-and-mcs-rate.md`, with the index row.
2. **State-sink failure precedence.** Resolved: a sink failure always wins (exit 16), including during error
   handling, because the state could not be saved. No retry.
3. **`writeOutCount` and multiple targets in one block.** Resolved: one sink call per newly satisfied distinct
   target, in ascending order; this is what makes "exactly N distinct targets -> N intermediates" true. The
   final state is a separate call.
4. **`writeOutCount` after pre-run overshoot.** Resolved: the main-phase cursor starts at the first target above
   the current cumulative MCS, so targets already reached during the pre-run head start are not rewritten. This
   is the spec's resume rule applied at main start; it can reduce the intermediate count below `N`.
5. **Pre-run terminal checkpoint.** Resolved: follow spec-16 §7 literally — write the ordinary `"prerun"`
   non-final checkpoint, then the terminal final checkpoint at the same boundary. The final file wins in Step 18.
6. **`AlreadyCompleted` without resume.** Resolved: slice 2 implements the summary branch and exit 18; it is
   reachable only with a pre-seeded context in this slice. The primary path remains Step 14's
   `InitOutcome::AlreadyCompleted`, mapped by Step 19.
7. **Zero-length run.** Resolved defensively: `total == 0` fresh returns `Completed` and writes the final state;
   a reader-validated KMC package cannot reach it because `target_mcsp > 0`.
8. **`raw_max` reverse branch observability.** Resolved: the exact rule is tested by the private arithmetic table
   plus the real pre-run convergence/early-return tests; the branch is preserved as the ADR records.
9. **Pre-run overshoot test determinism.** Resolved: one test pre-seeds `ctx.counters.mcs` to `pre_run - 1` to
   force a one-cycle overshoot deterministically; a separate real pre-run test covers the normal reset. The
   pre-seeding is test setup, not a production path.
10. **`KmcOptions::resume`.** Resolved: not added in slice 2; slice 3 adds it with the resume restore. The
    engine continues to reject a `Resumed` context with exit 12.

No production code or tests are part of this design commit; this note and ADR `0018` are. The implementation
starts only after the design review.
