# Design 16 — KMC resume (slice 3)

Status: **design-review, frozen before implementation.** This is a design-only change for
`change/16-kmc-resume`. It adds no production code, no tests, and no package/format change. This change declares
`design-review` only; the working review is `.tmp/reviews/16-kmc-resume.md`; no committed review record is
created; the design note is deleted before the merge. The freeze is on top of `main` at `5e5a306`.

This note resolves the slice-3 resume decisions left open by spec-16 §9: the `KmcOptions`/`KmcEngine::new` API,
the `KmcResumeState`/`LiveTrackerValues` contract, validation and restore order, the pre-run/main/completed phase
continuation, live mobile identity, tracker/histogram restore, wall-time preservation, the `AlreadyCompleted`
branch, and the exact acceptance evidence. It also records the Step 18 boundary for the `.mcs` schema and the
Step 19 caller.

## 1. Scope, slice assessment, and non-goals

### 1.1 In scope

- `KmcOptions::resume`, `KmcResumeState`, and `LiveTrackerValues`.
- Resume validation: phase/goal consistency, tracker lengths and finite values, live mobile mapping, histogram
  presence/range, and the context-origin/presence pairing.
- Restore order for the live mobile identity, tracker values, jump histograms/accepted counts, cumulative goals,
  cumulative wall time, and the engine's simulated-time residual.
- Phase continuation:
  - pre-run checkpoint below the goal;
  - pre-run checkpoint at or above the goal (immediate reset and overshoot);
  - run checkpoint (skip the pre-run, use the stored `total_goal`);
  - completed state / run-phase `mcs >= total_goal` (`AlreadyCompleted`, exit 18, no write).
- Preservation of cumulative cycles/MCS, simulated time, `RawMax`/`K_auto`/`K_norm`, RNG, trackers/histograms,
  accepted counts, live mobile identity, and the cumulative wall clock.
- Direct-resume tests using `ResumeState` + `KmcResumeState`; no `.mcs` bytes.

### 1.2 Out of scope

- The `.mcs` schema, MessagePack writer/reader, atomic file I/O, state hash, `FileStateSource`, and
  `ResumeAdapter` — Step 18.
- CLI/HPC, signals, logging, `--no-state`, and job-folder wiring — Step 19.
- MMC — spec 17; evaluation — spec 20; `.msr` — spec 20.
- Any `.msl`/payload/compiler change, any new external crate, or any context memory-plan entry.
- A new scientific convention or a change to the slice-1/slice-2 cycle and run semantics. Resume continues the
  existing state machine; it does not replay the pre-run or reset the main run by default.

### 1.3 Slice assessment

Slice 3 fits one reviewable change. It adds one resume module and a small set of engine entry/phase branches,
plus the statistics restore method, the `KmcOptions` field, and focused direct-resume tests. It is comparable to
slice 2 and does not need a further split: pre-run, run, and completed resume share the same validation and
restore path, and splitting them would duplicate the payload contract and leave a half-resumed engine that no
caller can use. The wall-time field and the `.mcs` schema hand-off are an owner-approved, resolved Step 18
contract dependency, not a separate slice-3 implementation.

### 1.4 Normative pages in the implementation change

The implementation commit updates:

- `dev/docs/specifications/spec-16-kmc-engine.md` §9 and §11: add `KmcResumeState.wall_time_s`, the validation
  and restore order, the phase continuation, the saved/restored tracker/mapping payload, and the
  `StateSnapshot.wall_time_s` field. It also corrects the pre-run/wall-time wording where needed.
- `dev/docs/specifications/spec-18-tracking-statistics-and-state-writer.md` and `data-contracts.md` **only as a
  Step 18 requirement note**: the owner has approved the additive `.mcs` metadata field `metadata.wallTimeS`, and
  Step 18 owns the writer/reader and schema text. Step 18's `FileStateSource` populates
  `KmcResumeState.wall_time_s` from it; old states without the field use Step 18's documented default. Slice 3
  does not define bytes, inspect bytes, or implement this field.
- `AGENTS.md` §1 and `dev/docs/specifications/README.md` only if the implementation completes the engine-side
  spec-16 work: report spec 16 slices 1–3 implemented, with the Step 18 `.mcs` writer/reader and Step 19 CLI/HPC
  still open. Do not claim full spec 16 or full `.mcs` resume.
- `src/rust/crates/mocassin-solver/src/kmc/mod.rs`: slice 3 is current; Step 18 `.mcs` persistence and Step 19
  wiring remain.

The design commit contains only this note. It does not edit spec-16, spec-18, the status prose, or an ADR. ADR
0018 remains unchanged. No new ADR is required for the resume contract; the only new persistent field is a
Step 18 schema hand-off, not a new scientific convention.

## 2. Settled decisions

These are fixed and are not reopened by this design:

| # | Decision |
| --- | --- |
| 1 | The live mobile id-to-environment mapping is the identity source. It is never replaced by the ascending environment list; the context's ascending mapping is only the set cross-check. |
| 2 | A pre-run resume below `prerun_goal` continues the pre-run. A pre-run resume at or above `prerun_goal` performs the reset immediately, adds the overshoot once to `total`, and enters the main loop. |
| 3 | A run resume skips the pre-run and continues from the stored cumulative MCS and `total_goal`. |
| 4 | `ResumePhase::Completed`, or a run-phase `mcs >= total_goal`, returns `AlreadyCompleted` (exit 18) with no sink write. The context's `InitOutcome::AlreadyCompleted` is the primary completed-state path; the engine branch is the defensive/direct path. |
| 5 | Cumulative cycles/MCS, simulated time, `RawMax`/`K_auto`/`K_norm`, RNG, trackers/histograms/accepted counts, and the live mobile identity are restored, never reset by resume. Only the pre-run reset (when due) resets the per-particle counters, simulated time, residual, and statistics; cumulative counters and the wall clock are kept. |
| 6 | `KmcResumeState` carries the cumulative wall time before the current invocation, and `StateSnapshot` carries the cumulative wall time at a write. The engine adds the invocation's injected-clock delta to that base. `KmcSummary.wall_time_s`, `KmcProgress.elapsed_s`, the MCS/s rate, the rate abort, ETA, and the time limit are cumulative. The owner approved the additive `.mcs` `metadata.wallTimeS` field on 2026-12-07; Step 18 owns the writer/reader and schema text, and old states without it use Step 18's documented default. |
| 7 | Resume validation is fail-closed with exit 12 (`ResumeMismatch`); no partial restore mutates the context before every payload check has passed. |
| 8 | The `.mcs` schema, bytes, writer/reader, and `FileStateSource` remain Step 18. Slice 3 freezes only the solver-side payload and snapshot fields. |

## 3. Module layout and public API

```text
kmc/mod.rs        re-exports the resume types
kmc/resume.rs     LiveTrackerValues, KmcResumeState, validation and restore helpers
kmc/engine.rs     KmcOptions::resume, construction, start-phase/already-complete state, run continuation
kmc/statistics.rs StatisticsCollector::restore
kmc/sink.rs       StateSnapshot.wall_time_s (new field)
kmc/outcome.rs    KmcSummary/KmcGoals unchanged in shape; wall time becomes cumulative
kmc/progress.rs   KmcProgress.elapsed_s becomes cumulative
```

### 3.1 Options and resume payload

```rust
pub struct LiveTrackerValues {
    pub global: Vec<[f64; 3]>,
    pub mobile: Vec<[f64; 3]>,
    pub static_: Vec<[f64; 3]>,
}

pub struct KmcResumeState {
    pub phase: ResumePhase,              // Prerun, Run, or Completed
    pub prerun_goal: u64,                // cumulative pre-run target
    pub total_goal: u64,                 // effective cumulative completion target
    pub wall_time_s: f64,                // cumulative wall time before this invocation
    pub mobile_positions: Vec<u32>,      // live mobile id -> absolute environment, not sorted
    pub trackers: LiveTrackerValues,
    pub jump_statistics: Option<Vec<JumpStatistics>>,
}

pub struct KmcOptions<'a> {
    pub frequency_precheck: bool,
    pub jump_logging: bool,
    pub jump_log_max_ev: f64,
    pub max_statistics_bytes: u64,
    pub trace: Option<&'a mut dyn TraceSink>,
    pub resume: Option<KmcResumeState>,
}

impl Default for KmcOptions<'_> {
    fn default() -> Self {
        Self {
            frequency_precheck: true,
            jump_logging: true,
            jump_log_max_ev: 5.0,
            max_statistics_bytes: 256 * 1024 * 1024,
            trace: None,
            resume: None,
        }
    }
}
```

`KmcResumeState` and `LiveTrackerValues` derive `Clone, Debug, PartialEq` (the histogram type already does).
The `resume` field is moved into `KmcEngine::new`; the trace borrow remains independent.

`StateSnapshot` gains:

```rust
pub struct StateSnapshot<'a> {
    pub phase: StatePhase,
    pub abort_reason: &'static str,
    pub is_final: bool,
    pub wall_time_s: f64,   // cumulative run wall time at this write
    pub goals: KmcGoals,
    pub context: &'a SimulationContext,
    pub statistics: &'a StatisticsCollector,
}
```

This is an additive seam field. The owner has approved the `.mcs` `metadata.wallTimeS` field; Step 18 owns the
writer, reader, schema text, and the default for old states that omit it. Step 18's `FileStateSource` populates
`KmcResumeState.wall_time_s` from it. Slice 3 tests use a recording sink and direct values; they do not inspect
`.mcs` bytes.

### 3.2 Engine fields and construction

`KmcEngine` gains:

```rust
start_phase: KmcPhase,       // Prerun for a fresh/resumed pre-run, Main otherwise
already_completed: bool,     // Completed resume or run-phase mcs >= total_goal
wall_time_base_s: f64,       // 0 fresh, resume.wall_time_s on resume
wall_time_s: f64,            // latest cumulative boundary value for snapshots
```

`KmcEngine::new` order:

1. Check `ctx.kind == Kmc`; check the origin/options pairing:
   - `ContextOrigin::Fresh` with `resume: Some` -> `ResumeMismatch("resume presence")` (12).
   - `ContextOrigin::Resumed` with `resume: None` -> `ResumeMismatch("resume presence")` (12).
2. Copy the model `Arc`, flags, frequency-precheck/logging/fast-exp options, and run settings.
3. Compute the job-derived `KmcGoals` (`pre_run`, `main_base`, `initial_total`, `total = initial_total`,
   `cycles_per_block`) exactly as slice 2.
4. Build the rule index and allocate the live statistics (zeroed, with histograms only when logging is enabled).
5. If resuming, validate the whole payload (section 4) and produce a prevalidated `ResumeRestore`:
   `start_phase`, `already_completed`, effective `total`, wall-time base. No context mutation happens here.
6. Restore the validated payload (section 5).
7. Set `time_sum = ctx.time_s`, `time_compensation = 0`, `wall_time_s = wall_time_base_s`, then `refresh_dt()`.
8. Return the engine.

The engine never stores a second mutable context or an `EnergyEngine`. The resumed payload is validated before
`ctx.trackers.mobile_positions`, `ctx.lattice` tracker ids, or the statistics are mutated; a validation failure
leaves the context as the caller provided it.

## 4. Validation

All failures are `ContextError::ResumeMismatch { what }` (exit 12) unless noted. The validation order is fixed so
the first failure is deterministic:

1. **Origin/presence pairing.** As in §3.2 step 1.
2. **Pre-run goal.** `resume.prerun_goal == goals.pre_run`; otherwise `"prerun goal"`. This is the cumulative
   pre-run target derived from `pre_run_mcsp * mobile_count` when the pre-run is enabled, else 0.
3. **Total goal.** `resume.total_goal >= goals.initial_total`; otherwise `"total goal"`. Every phase carries the
   initial rounded total or a larger effective total. For `Prerun`, the stored value is not authoritative (the
   reset recomputes it); a value at or above the initial total is accepted and ignored. For `Run` and
   `Completed`, it is the effective target.
4. **Phase consistency.**
   - `Prerun` requires `goals.pre_run > 0`; otherwise `"phase"`.
   - `Run` requires `ctx.counters.mcs >= goals.pre_run`; otherwise `"run phase"`.
   - `Completed` is accepted; the engine marks `already_completed` regardless of `mcs`.
   - `ctx.counters.cycles >= ctx.counters.mcs`; otherwise `"cycles"`.
5. **Wall time.** `resume.wall_time_s` finite and non-negative; otherwise `"wall time"`.
6. **Tracker lengths and values.**
   - `trackers.global.len() == ctx.trackers.global_tracker_count`;
   - `trackers.mobile.len() == ctx.trackers.mobile_count()`;
   - `trackers.static_.len() == ctx.trackers.static_tracker_count`;
   - every component finite. Any failure is `"tracker values"` (or the specific length name).
7. **Live mobile mapping.**
   - `mobile_positions.len() == ctx.trackers.mobile_count()`;
   - every value is a valid environment index, its particle is non-void, and no value repeats;
   - the sorted live list equals `ctx.trackers.mobile_positions` (the context's re-derived ascending set).
   Any failure is `"mobile mapping"`.
   The context's optional `ResumeState.mobile_positions` cross-check is the ascending set and has already been
   validated by spec-14; the engine's sorted comparison is the independent live-map/set cross-check. The two
   lists are intentionally not equal: one is id -> environment, the other is ascending environment -> position.
8. **Histograms.**
   - If jump logging is enabled for the engine, `jump_statistics` must be `Some`, its length must equal
     `ctx.trackers.global_tracker_count`, and every entry must contain four `JumpHistogram`s with exactly
     `JUMP_HISTOGRAM_BINS` bins, `min_ev == 0`, `max_ev == options.jump_log_max_ev`, a finite positive
     `inverse_step` consistent with the bin count and range, and finite numeric fields. Any failure is
     `"jump statistics"`.
   - If jump logging is disabled (`NoJumpLogging` or the option), any `jump_statistics` value is ignored,
     including a malformed one. The tracker values are still required and restored.
9. **Statistics allocation.** The ordinary live-statistics cap and `jump_log_max_ev` checks run before/while the
   collector is allocated, as in slice 2; an over-cap job is the existing exit-12 limit error.

The payload check is complete before step 6 of §3.2; a validation error must not leave a partially remapped
context. The tests in §8 mutate one field at a time from a known-good payload.

## 5. Restore order

After validation succeeds, in this exact order:

1. **Tracker values and histograms.** `StatisticsCollector::restore(&resume.trackers, resume.jump_statistics)`
   copies the global/mobile/static arrays by id, the four histogram bin counts, underflow/overflow, and
   `accepted_count`. Under `NoJumpLogging`, the collector has no histogram storage and the supplied histogram
   list is ignored.
2. **Live mobile identity.** Clear every environment's `lattice.mobile_tracker` id, then for each
   `(id, environment)` in `mobile_positions` set that environment's tracker id to `id`. Replace
   `ctx.trackers.mobile_positions` with the live id-to-environment list. This is the inverse mapping; do not sort
   it and do not rebuild it from the ascending environment order.
3. **Effective goals and phase.** Set `goals.total` from the validated restore:
   - `Prerun`: `initial_total` (the reset will add the overshoot);
   - `Run`: stored `total_goal`;
   - `Completed`: stored `total_goal` and `already_completed = true`.
   Set `start_phase = Prerun` only for a pre-run resume; otherwise `Main`.
4. **Wall time.** `wall_time_base_s = resume.wall_time_s`; `wall_time_s = wall_time_base_s`.
5. **Simulated-time residual.** `time_sum = ctx.time_s`; `time_compensation = 0`. The context's `time_s` is
   already the restored post-reset simulated time; resume starts a new compensation residual from that value.
6. **Terminal/derived state.** `terminal_zero_selectable = false`; `refresh_dt()` using the restored
   `K_norm`, `nu_max`, `dof`, and selectable count.
7. **No counter/statistics reset.** `ctx.counters`, `ctx.time_s`, `ctx.normalization`, `ctx.rng`,
   `ctx.state_flags`, the lattice particles, pools, and energy state are not changed by resume.

The only subsequent reset is the pre-run reset in §6 when the resumed pre-run is at/above its goal. It zeroes the
per-particle counters, `ctx.time_s`, the engine residual, tracker values, histograms, and accepted counts; it
keeps cumulative `cycles`/`mcs`, the wall-time base, `RawMax`, `K_auto`, `K_norm`, the live mapping, and the RNG.

## 6. Phase continuation and `run`

`run` keeps its slice-2 signature and seams:

```rust
pub fn run(
    &mut self,
    cancel: &AtomicBool,
    progress: &mut dyn ProgressSink,
    state_sink: &mut dyn StateSink,
    clock: &dyn Clock,
) -> Result<KmcSummary, KmcError>;
```

The cumulative wall time at a boundary is:

```text
elapsed_s = wall_time_base_s + (clock.elapsed() - wall_start)
batch_s   = clock.elapsed() - block_start
```

`wall_start` and `block_start` are captured at `run` entry. `batch_s` is only the current invocation's batch; the
predictive timeout compares the cumulative `elapsed_s + batch_s` to the limit, so a resumed run does not reset
its wall clock. The pre-run reset does not change `wall_time_base_s`, `wall_start`, or `block_start`. A write
snapshot exposes the latest `elapsed_s` as `wall_time_s`.

The state machine is:

```text
run:
    wall_start = clock.elapsed()
    if already_completed || ctx.counters.mcs >= goals.total:
        return entry_completed(...)                         # AlreadyCompleted, no sink write
    phase = start_phase
    if phase == Prerun:
        if ctx.counters.mcs >= goals.pre_run:
            reset_pre_run()?                                # resumed at/above goal; no pre-run write
            phase = Main
        else:
            run pre-run chunks from the current mcs; on mcs >= pre_run:
                reset_pre_run()?; phase = Main
            on cancel/time/rate: finish with phase Prerun
    targets = TargetCursor::new(pre_run, total, write_out_count, ctx.mcs)
    if ctx.counters.mcs >= goals.total:
        return finish(Completed, Main, last_boundary, ...)
    loop main blocks: cycles_per_block attempts; boundary; targets; progress; abort order
```

Exact continuation rules:

- **Fresh context.** `start_phase = Prerun` when `goals.pre_run > 0`, else `Main`; `wall_time_base_s = 0`,
  `already_completed = false`. This is the existing slice-2 behaviour.
- **Pre-run resume below the goal.** `start_phase = Prerun`; the pre-run loop starts from the restored
  `mcs`/`cycles`, `RawMax`, `K_norm`, tracker values, histograms, and live identity. It runs the normal attempt-
  based chunk, writes checkpoints unless `NoSaving`, emits progress, and evaluates cancellation, completion,
  timeout, and rate in the existing order. It does not reset anything at `run` entry.
- **Pre-run resume at or above the goal.** `start_phase = Prerun`; at `run` entry, `mcs >= goals.pre_run`, so the
  engine calls `reset_pre_run` immediately, before any cycle, checkpoint, or progress. The overshoot is
  `mcs.saturating_sub(pre_run)`; `total = initial_total + overshoot`; the per-particle counters, simulated time,
  residual, trackers, histograms, and accepted counts are zeroed; cumulative `cycles`/`mcs` and the wall-time
  base are kept; the effective `total` is used for the main loop. No pre-run checkpoint is written for this
  reset; the existing `prerun.mcs` is the resume source.
- **Run resume.** `start_phase = Main`; the pre-run is skipped entirely. `goals.total` is the stored
  `total_goal`; the main loop starts from the restored `mcs`/`cycles`, state, normalization, RNG, trackers, and
  live identity. `TargetCursor::new` skips every write target at or below the current cumulative `mcs`, so
  earlier `run.mcs` targets are not rewritten; the next block resumes the target sequence.
- **Completed resume.** `ResumePhase::Completed` is returned by spec-14 as `InitOutcome::AlreadyCompleted` before
  a context exists, so the normal caller never constructs an engine. If a direct caller passes a resumed context
  plus `KmcResumeState { phase: Completed, .. }`, `KmcEngine::new` validates the payload and sets
  `already_completed = true`; `run` returns `AlreadyCompleted`. A run-phase state with `mcs >= total_goal` takes
  the same entry branch even when `phase == Run`.
- **Main completion.** A run resume with `mcs < total_goal` continues; completion is still checked at block
  boundaries and may overshoot by at most one block. A pre-run reset that immediately satisfies `mcs >= total`
  finishes `Completed` with the reset boundary and a final write, without running a main block (defensive
  zero-main case).
- **Abort order.** Cancellation -> completion -> time limit -> rate limit, unchanged. Cancellation and limits
  use cumulative `mcs`/`cycles` and cumulative wall time. The pre-run reset keeps the wall-time base and the
  run-wide cumulative counters.
- **`AlreadyCompleted`.** `run` returns a summary with `abort = AlreadyCompleted`, `phase = Main`,
  `final_state_written = false`, no sink call, and exactly one `on_finish`; it emits no `on_progress`.
  `KmcSummary.wall_time_s` is the wall-time base (no new invocation time), and the cumulative `mcs`/`cycles`
  are the restored values. `KmcSummary::exit_code()` is 18.
- **Zero-length fresh Completed.** A fresh context with `total == 0` and `mcs == 0` remains the slice-2
  defensive `Completed` path with one final write unless `NoSaving`; it is not `AlreadyCompleted`.

## 7. Wall clock, summary, and progress

- `KmcResumeState.wall_time_s` is the cumulative wall time before this invocation. It is finite and
  non-negative; a resume with a bad value is exit 12.
- `StateSnapshot.wall_time_s` is the cumulative wall time at the write point. The recording/failing sink
  doubles copy it; Step 18's writer persists it and the reader populates `KmcResumeState.wall_time_s`.
- `KmcSummary.wall_time_s`, `KmcProgress.elapsed_s`, `mcs_rate`, `cycle_rate`, ETA, the rate abort, and the
  time limit all use the cumulative wall time. `mcs_rate = cumulative_mcs / cumulative_elapsed`; ETA is
  `(goal - mcs) / mcs_rate` (signed, as corrected in slice 2). The pre-run reset does not reset the wall base.
- The cumulative wall clock is preserved through the `KmcResumeState.wall_time_s` value supplied by the caller.
  The owner approved the additive `.mcs` `metadata.wallTimeS` field; Step 18 owns its writer, reader, schema text,
  and the documented default for old states that omit it. Step 18's `FileStateSource` supplies the value; slice 3
  tests supply it directly and pin the cumulative behaviour. Slice 3 does not inspect `.mcs` bytes and does not
  define the field's encoding.
- Simulated time is separate: `ctx.time_s` is restored from `ResumeState`; it is not derived from the wall clock.
  The engine's `time_sum`/`time_compensation` residual starts at that restored value and zero, not at a stored
  residual.

## 8. Tests and acceptance evidence

No mocks. The fixtures are the slice-2 `reversible_pair_job(barrier_kt)` and the existing real packages. Direct
resume values are built from the context/statistics; no `.mcs` bytes are inspected. Doubles:

- `RecordingStateSink`/`FailingStateSink`/`NoopStateSink`, extended to record `StateSnapshot.wall_time_s`.
- `RecordingProgress`/`NoopProgress` and `ManualClock`, as in slice 2.
- A resume fixture helper that builds `ResumeState` from the context (lattice particles, counters, cumulative
  cycles/MCS, time, normalization, RNG, state flags, ascending environment set) and `KmcResumeState` from the
  engine (phase, goals, cumulative wall time, live mobile mapping, tracker values, histograms).
- A test-only `resume_context` helper calls `SimulationContext::initialize` with
  `ContextOptions { resume: Some(ResumeState), .. }` and then `KmcEngine::new` with
  `KmcOptions { resume: Some(KmcResumeState), .. }`.

### 8.1 Positive continuation

| Test | Fixture / setup | Assertion |
| --- | --- | --- |
| `a_pre_run_resume_below_the_goal_continues_to_completion` | `reversible_pair_job(1e-16)`, `USE_PRERUN`, `pre_run_mcsp = 10` (pre-run 20), `target_mcsp = 100`; interrupt after the first pre-run `on_progress` with a recording sink/progress; build direct resume values; resume and run | No reset at resume entry; the pre-run continues from the restored `mcs`/`cycles`; final counters, trackers, histograms, simulated time, RNG state, goals, and summary equal the uninterrupted same-seed run; `Completed` |
| `a_pre_run_resume_at_the_goal_resets_and_enters_main` | `pre_run_mcsp = 1` (pre-run 2), interrupt after the second pre-run progress before the reset; resume phase `Prerun` | The restore keeps cumulative `mcs`/`cycles` and `RawMax`; `run` resets immediately; per-particle counters/time/trackers/histograms are zeroed; `total = initial_total + overshoot`; final state/summary equal the uninterrupted run; no extra `prerun.mcs` write for the reset |
| `a_pre_run_resume_with_overshoot_adds_it_once` | Direct `ResumeState` with `mcs = prerun_goal + 1`, phase `Prerun`; `KmcResumeState.prerun_goal` = goal, `total_goal = initial_total` | `reset_pre_run` at run entry uses overshoot 1; `summary.goals.total == initial_total + 1`; final `mcs` equals the uninterrupted total; cumulative counters are not reset |
| `a_run_resume_skips_the_pre_run_and_continues_main` | `pre_run = 20`, `target = 100`, `write_out_count = 1`; interrupt after the first main `on_progress`; resume phase `Run` with the effective `total_goal` | No pre-run progress/checkpoint after resume; `start_phase == Main`; `TargetCursor` skips targets <= restored `mcs`; final counters/trackers/histograms/time/RNG/summary equal the uninterrupted run; `Completed` |
| `a_completed_resume_returns_already_completed_before_the_engine` | `ResumeState { phase: Completed, mcs >= total, .. }` | `SimulationContext::initialize` returns `InitOutcome::AlreadyCompleted { mcs, total_goal }`; no engine is constructed; exit 18 mapping is the Step 19 path |
| `a_run_phase_at_the_total_returns_already_completed_without_writing` | Direct resumed context with phase `Run`, `mcs >= total_goal`; recording sink/progress | `run` returns `AlreadyCompleted`, phase `Main`, exit 18, no sink write, `final_state_written = false`, one `on_finish`, no `on_progress`; `wall_time_s` is the stored wall base |
| `a_resumed_run_uses_the_cumulative_wall_clock` | Run resume with `wall_time_s = 10`, `ManualClock` starting at 0, `time_limit_s = 11`; first boundary advances 1 s | First progress `elapsed_s >= 10`; the time limit is evaluated on the cumulative elapsed + batch; rates/ETA use cumulative MCS/cumulative elapsed; the resumed summary wall time includes the base; without the base the limit would trigger a boundary later |
| `resume_preserves_cumulative_counters_time_normalization_rng_and_identity` | Interrupted pre-run or run state; inspect the resumed engine before running | Context `counters` (per-particle, cycles, mcs), `time_s`, `normalization` (`RawMax`, `K_auto`, `K_norm`, `dof`, `nu_max`, `dt`), RNG state, and `state_flags` equal the interrupted context; tracker values/histograms/accepted counts equal the captured `LiveTrackerValues`/`JumpStatistics`; live `mobile_positions` and the inverse `lattice.mobile_tracker` ids equal the captured mapping |
| `resume_ignores_histograms_under_no_jump_logging` | `NoJumpLogging` engine; `KmcResumeState.jump_statistics = Some(malformed sentinel)`; tracker values valid | `KmcEngine::new` succeeds; `statistics().jump_statistics() == None`; tracker values are still restored; a later accepted cycle still updates trackers |
| `a_resumed_run_preserves_the_compensated_time_sum` | Interrupt and resume a time-accumulating run; compare the final `ctx.time_s` with the uninterrupted run | Equal within the slice-2 tolerance; the resume starts the residual at `ctx.time_s` with zero compensation, and no time is double-counted |

### 8.2 Negative validation

| Test | Mutation from the known-good payload | Assertion |
| --- | --- | --- |
| `resume_requires_the_option_and_origin_to_agree` | Fresh context + `resume: Some`; resumed context + `resume: None` | `ResumeMismatch("resume presence")`, exit 12 |
| `resume_rejects_a_prerun_goal_mismatch` | `prerun_goal + 1` | `ResumeMismatch("prerun goal")`, exit 12 |
| `resume_rejects_a_total_goal_below_initial` | Run resume with `total_goal = initial_total - 1` | `ResumeMismatch("total goal")`, exit 12 |
| `resume_rejects_a_run_phase_below_the_prerun_goal` | Phase `Run`, `mcs = pre_run - 1` | `ResumeMismatch("run phase")`, exit 12 |
| `resume_rejects_a_prerun_phase_without_a_pre_run` | Phase `Prerun`, job pre-run disabled | `ResumeMismatch("phase")`, exit 12 |
| `resume_rejects_a_global_tracker_length_mismatch` | `trackers.global.pop()` or push | `ResumeMismatch("tracker values")`, exit 12 |
| `resume_rejects_mobile_and_static_tracker_length_mismatches` | Same for mobile/static arrays | `ResumeMismatch("tracker values")`, exit 12 |
| `resume_rejects_a_duplicate_mobile_environment` | Repeat one live mapping value | `ResumeMismatch("mobile mapping")`, exit 12 |
| `resume_rejects_a_void_or_out_of_range_mobile_environment` | Map an id to a void or `>= environment_count` value | `ResumeMismatch("mobile mapping")`, exit 12 |
| `resume_rejects_a_live_mapping_set_mismatch` | Replace one id with a different non-void environment | Sorted live set differs from the context ascending set; `ResumeMismatch("mobile mapping")`, exit 12 |
| `resume_rejects_a_missing_histogram_set_when_logging_is_enabled` | `jump_statistics = None` with logging enabled | `ResumeMismatch("jump statistics")`, exit 12 |
| `resume_rejects_a_histogram_length_or_range_mismatch` | Wrong bin count, `min_ev != 0`, or `max_ev != jump_log_max_ev` | `ResumeMismatch("jump statistics")`, exit 12 |
| `resume_rejects_nonfinite_tracker_or_histogram_values` | Set one tracker component or histogram edge to `NaN`/`Inf` | `ResumeMismatch`, exit 12 |
| `resume_rejects_a_cycles_below_mcs` | `cycles < mcs` | `ResumeMismatch("cycles")`, exit 12 |
| `resume_rejects_a_negative_or_nonfinite_wall_time` | `wall_time_s < 0`, `NaN`, or `Inf` | `ResumeMismatch("wall time")`, exit 12 |

Each negative test starts from a payload that initializes successfully through spec-14, mutates exactly one
field, and asserts that `KmcEngine::new` returns the named mismatch without mutating the live mapping/statistics
(the context is dropped).

### 8.3 Acceptance mapping

| Spec-16 acceptance row | Named evidence |
| --- | --- |
| Direct `ResumeState` + `KmcResumeState` continues correctly and preserves `RawMax`, cumulative MCS/wall clock, live tracker identity | `a_pre_run_resume_below_the_goal_continues_to_completion`, `a_pre_run_resume_at_the_goal_resets_and_enters_main`, `a_pre_run_resume_with_overshoot_adds_it_once`, `a_run_resume_skips_the_pre_run_and_continues_main`, `resume_preserves_cumulative_counters_time_normalization_rng_and_identity`, `a_resumed_run_uses_the_cumulative_wall_clock` |
| Pre-run overshoot is added once at the reset | `a_pre_run_resume_at_the_goal_resets_and_enters_main`, `a_pre_run_resume_with_overshoot_adds_it_once` |
| Run resume skips the pre-run and uses the stored total | `a_run_resume_skips_the_pre_run_and_continues_main` |
| Complete state is already completed; no write | `a_completed_resume_returns_already_completed_before_the_engine`, `a_run_phase_at_the_total_returns_already_completed_without_writing` |
| Tracker values, histograms, accepted counts, and live identity restored | `resume_preserves_cumulative_counters_time_normalization_rng_and_identity`, `resume_ignores_histograms_under_no_jump_logging` |
| Validation errors are exit 12 | all §8.2 tests |
| `.mcs` round-trip | Step 18; not tested here (no bytes) |
| Same seed continues identically | the uninterrupted-vs-resumed comparisons in §8.1 |

## 9. What is preserved vs reset

| State | Fresh/restore | Pre-run reset (when due) |
| --- | --- | --- |
| per-particle counters | restored | zeroed |
| cumulative `cycles`/`mcs` | restored | kept |
| `ctx.time_s` | restored | zeroed |
| engine `time_sum`/compensation | `ctx.time_s` / 0 | 0 / 0 |
| `RawMax`, `K_auto`, `K_norm`, `dof`, `nu_max` | restored; `dt` refreshed | kept; `dt` refreshed |
| RNG | restored by spec-14 | kept |
| `state_flags` | restored by spec-14; opaque to engine | kept |
| tracker values/histograms/accepted counts | restored | zeroed |
| live mobile mapping and inverse ids | restored | kept |
| lattice/pools/energy/particles | restored by spec-14 | kept |
| cumulative wall-time base | restored from `KmcResumeState` | kept |
| `goals.total` | `initial_total` for Prerun; stored for Run/Completed | `initial_total + overshoot` |
| `terminal_zero_selectable` | false | false |

## 10. Irreversible decisions and risks

### 10.1 Irreversible decisions

1. **Live mobile identity wins.** `KmcResumeState.mobile_positions` drives `lattice.mobile_tracker` and the live
   inverse mapping; the ascending environment list is only a set cross-check. Re-deriving identity would corrupt
   every per-particle tracker value after a moved particle.
2. **Pre-run reset at the resume boundary.** A pre-run state at/above its MCS goal resets immediately and uses the
   overshoot; this preserves the slice-2 cumulative-total model and avoids replaying accepted steps.
3. **Run resume uses the stored effective `total_goal`.** The stored goal is not recomputed from the current
   mobile count; it is the cumulative target written at the checkpoint.
4. **Cumulative wall time is an explicit payload field.** `KmcResumeState.wall_time_s` and
   `StateSnapshot.wall_time_s` are the solver-side contract. The owner approved the additive `.mcs`
   `metadata.wallTimeS` field on 2026-12-07; Step 18 owns its writer, reader, schema text, and the default for
   old states. A per-invocation wall-time fallback is rejected for slice 3.
5. **Fail-closed validation.** No partial restore on a malformed payload; exit 12 is the only resume-data error.

### 10.2 Risks and owners

| Risk | Mitigation | Owner |
| --- | --- | --- |
| Wall-time field is new to the `.mcs` schema | Owner approved the additive `metadata.wallTimeS` field; Step 18 owns the writer/reader, schema text, and the default for old states. Slice 3 freezes the solver-side fields and direct tests; it does not inspect bytes. | Builder for slice 3; Step 18 owner for the schema |
| Live mapping permutation/identity corruption | Validate length, non-void/range/uniqueness, sorted-set equality; restore the inverse and live list; compare uninterrupted vs resumed tracker movements | Builder; reviewer checks the negative tests |
| Tracker/histogram mismatch | Length/finite/range validation; accepted counts restored with the histograms; `NoJumpLogging` ignores histograms | Builder |
| Pre-run overshoot double count | Reset at the resume boundary; `total = initial_total + overshoot`; cumulative counters kept; overshoot test | Builder |
| Wrong phase/goal continuation | Explicit state machine; run-phase `mcs >= pre_run`; stored total validation; per-phase tests | Builder |
| `.mcs`/Step 18 coupling | Solver-side payload only; no state bytes; dependency direction unchanged; Step 18 adapter listed as the hand-off | Builder; Step 18 owner |
| Completed-state silent success | Context `InitOutcome::AlreadyCompleted` and engine `AlreadyCompleted` exit 18, no write | Builder |
| Wall-clock/rate bias after resume | Cumulative MCS over cumulative wall time; base restored; time-limit test | Builder |
| Residual double count | `time_sum = ctx.time_s`, compensation 0 on resume; uninterrupted-vs-resumed time equality | Builder |

## 11. Resolved decisions and residual notes

1. **Wall time in `.mcs` (resolved).** The owner approved the additive `.mcs` `metadata.wallTimeS` field on
   2026-12-07. Step 18 owns the writer/reader, schema text, and the default for old states that omit it.
   `StateSnapshot.wall_time_s` supplies the value to Step 18; `FileStateSource` populates
   `KmcResumeState.wall_time_s`; slice 3 tests supply it directly and do not inspect `.mcs` bytes. A
   per-invocation wall-time fallback is rejected.
2. **Completed phase direct engine construction.** Normal callers get spec-14's `InitOutcome::AlreadyCompleted`
   before an engine exists. `KmcEngine::new` also accepts a direct `Completed` payload on a resumed context and
   marks the engine completed, so the documented branch is not unreachable in a direct test. This is defensive;
   Step 19 uses the context outcome.
3. **Pre-run stored total goal.** A pre-run payload's `total_goal` is required to be at least `initial_total` but
   is not authoritative; the reset recomputes it from the overshoot. This accepts a valid writer's initial total
   and does not trust a stale value.
4. **Histogram range.** The engine requires the restored histograms to match `jump_log_max_ev` and the fixed
   1000-bin layout. Step 19 must pass the same `--jump-log-max-ev` used for the written state; a mismatch is exit
   12 rather than mixing incompatible histograms.
5. **`RawMax`/normalization.** Spec-14 restores them; slice 3 does not recompute or reset them. The pre-run reset
   keeps them. No new decision.

No production code or tests are part of this design commit; this note is the working design artifact. The
implementation starts only after the design review.
