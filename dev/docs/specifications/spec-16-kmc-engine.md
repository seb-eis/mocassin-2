# Spec 16 — Kinetic Monte Carlo Engine

## Purpose

Implement the time-dependent rejection KMC solver that reproduces the original MOCASSIN physics: select a possible
event, look up its rule, compute the barrier, accept or reject against normalized Boltzmann statistics, advance
time, and track the system until the target MCSP or an abort condition. The engine consumes the simulation context
built by spec-14 and the energy evaluation built by spec-15.

Step 16 is **library-only**. It adds no `mocassin-sim` run path, job-folder I/O, signal handling, or production
logging; spec-19 owns those. It also does not implement the `.mcs` schema, writer, or reader; spec-18 owns those.
The design-review note (deleted before the merge) records the detailed rationale; this page is the normative
contract.

## Scope

In scope: the KMC engine module, the KMC cycle state machine, direction selection, path construction and rule
lookup, the exact occupation pre-check, the frequency pre-check, energy/acceptance handling, all cycle outcomes,
the time step, pre-run normalization, the block loop, abort conditions, completion, deterministic seeding, **live
tracker values and jump-histogram updates**, and the state-write decision points behind the `StateSink` seam. Out
of scope: energy model internals (spec-15), `.mcs` persistence and the full resume reader (spec-18), production
solver CLI/HPC (spec-19), MMC (spec-17), and evaluation (spec-20).

### Original reference

- A rejection KMC loop in blocks of approximately 1 % of the total MCSP.
- Selection draws a uniform integer over `SelectableJumpCount`, walks direction-count pools ascending, and picks
  an environment and relative direction uniformly over selectable **directions**, not rate-weighted.
- The path is the periodic-trimmed `JumpSequence`; the rule is the one whose `StateCode0` matches the path start
  state. No rule means the site is blocked.
- At job initialization the original stores `AttemptFrequencyFraction = rule.frequency_hz / simulation.MaxAttemptFrequency`
  from the database builder, where `MaxAttemptFrequency` is the maximum over the simulation's transition rules; the
  job's separate `BaseFrequency`/`AttemptFrequencyModulus` (default: the same rule maximum, or a user override) is
  used only in `dt`. If `FrequencyFactor < 1 - ε` and less than a fresh uniform draw, the cycle is skipped without
  energy work. The new solver instead uses the job `nu_max` for both `dt` and the pre-check factor (recorded
  deviation, §12).
- Energies are S0/S1/S2 plus field terms. `P_raw = exp(-b01)` and `P_norm = P_raw * K_norm`.
- Outcomes: end-unstable (`b10_noField ≤ 0`), start-unstable (`b01_noField ≤ 0`), accepted, rejected, blocked,
  skipped. Only start-unstable advances state without advancing time; end-unstable advances time without changing
  state.
- `dt = dof * K_norm / (νmax * selectable_count)`.
- Pre-run runs chunks of `PreRunMcsp * mobiles / 100`; after each chunk `K_auto = 1 / RawMax`, with the original
  back-jump-safe update. Before the pre-run `RawMax = 0`, so only `K_fix` applies.
- Aborts are pre-run target, timeout after at least 1 s when ETA exceeds the limit, cycle rate below
  `MinimalSuccessRate`, and completion at `McsCount ≥ TotalGoal`.
- Known original quirks: `MinimalSuccessRate` compares cycles/s rather than MCS/s; a pre-run below 100 cycles can
  hang; abort checks occur between blocks so overshoot is possible; `RawMax` is not reset on resume; the
  `WriteOutCount` setting did not drive the block saver.

This specification corrects the rate to MCS/s, gives `writeOutCount` a precise meaning, uses the original
back-jump-safe `RawMax`, and documents the failure of a reachable state with no selectable jump.

## Design

### 1. Engine API

```rust
pub struct KmcEngine<'a> {
    // private: ctx, model Arc, settings, rule index, goals, StatisticsCollector,
    // compensated-time residual, optional trace sink, zero-selectable terminal flag
}

pub struct KmcOptions<'a> {
    pub frequency_precheck: bool, // default true; forced false by `deterministic`
    pub jump_logging: bool,       // default true; forced false by `noJumpLogging`
    pub jump_log_max_ev: f64,     // default 5.0; finite and positive
    pub max_statistics_bytes: u64, // default 256 MiB; fail closed before allocation
    pub trace: Option<&'a mut dyn TraceSink>,
    pub resume: Option<KmcResumeState>,
}

impl<'a> Default for KmcOptions<'a> { /* the defaults above, trace/resume None */ }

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

pub enum CycleOutcome { Accepted, Rejected, Skipped, SiteBlocked, StartUnstable, EndUnstable }

pub struct SelectedJump {
    pub env: EnvId,
    pub position: PositionId,
    pub particle: ParticleId,
    pub relative_direction: u32,
    pub direction: JumpDirectionId,
}

pub struct KmcOutcome {
    pub kind: CycleOutcome,
    pub selected: SelectedJump,
    pub rule: Option<RuleId>,
    pub energies: Option<TransitionEnergies>,
    pub time_advance_s: f64,
}

pub enum KmcPhase { Prerun, Main }

pub enum KmcAbort { Completed, AlreadyCompleted, TimeLimit, RateLimit, Cancelled }

pub struct KmcGoals {
    pub pre_run: u64,
    pub main_base: u64,
    pub initial_total: u64, // rounded-up pre-run + main base; block-size source
    pub total: u64,         // effective cumulative target (initial_total + pre-run overshoot)
    pub cycles_per_block: u64,
}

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

- **`run_cycle` is error-capable.** Path resolution, the exact occupation check, transition energies, cluster
  lookup, the field term, and state application can return `ContextError` (exit 12 or 13). A non-`Result`
  signature would panic or hide those errors, so the cycle returns `Result<KmcOutcome, KmcError>`. A run-time
  limit abort and a cancellation are normal summaries, not errors.
- `KmcError` is `Context(ContextError)` (exit 12/13/15), `Invariant { what }` (13), or `StateSink` (16). The
  summary maps `Completed -> 0`, `AlreadyCompleted -> 18`, `TimeLimit`/`RateLimit -> 14`, `Cancelled -> 15`.
  `mocassin-types::ExitCode` gains `AlreadyCompleted = 18`; exit 17 remains spec-19's extension error.
- `KmcEngine::new` clones the context's `Arc<ParameterizedModel>` once. Rule and direction data are read through
  that `Arc`, while `EnergyEngine::new(&mut *self.ctx)` receives the single mutable context borrow. No struct
  stores both the context and an `EnergyEngine`.
- `KmcEngine::new` requires `KmcOptions::resume` exactly when the context origin is `Resumed`; a mismatch is exit
  12. It builds the rule index and frequency factors, allocates the live statistics once, and rejects an invalid
  `tracker_order` length/range, a missing or non-permutation `mobile_tracker_order` on a KMC rule, or a non-KMC context
  with exit 12. A duplicate `(collection, StateCode0)` keeps the
  lowest rule id, matching the original linear search; the compiler's `CMP004` prevents ambiguity in newly written
  packages, while legacy pre-amendment fixtures still carry shadowed duplicate rules.
- `KmcSummary.mcs` and `cycles` are cumulative across the pre-run and main run; `simulated_time_s` is the
  post-reset simulated time, while `wall_time_s` includes the pre-run. `KmcGoals.total` is the effective
  cumulative completion target.
- `run_cycle` is deterministic and allocation-free on the success path. `run` owns blocks, pre-run, aborts,
  statistics, progress, and state-write decisions. The state sink and progress sink may allocate; the engine
  block loop does not.
- A per-cycle trace mode records the RNG state before selection, selected direction, rule, energies, outcome,
  time advance, and MCS. It is off by default and never changes the draw sequence.

### 2. Selection

- `SelectableJumpCount` is maintained by the simulation context. The engine checks it is positive and converts it
  to `u32` (checked; the context limit keeps it at or below `u32::MAX`).
- Draw `r = rng.next_bounded(selectable_count)`.
- Walk direction pools in ascending `direction_count` order. Each pool weight is
  `members.len() * direction_count`: a member is a supercell environment and all its directions are selectable.
- Subtract each pool weight from `r` until `r < weight`, then:
  - `member = pool.members[r / direction_count]`;
  - `env = member.env`;
  - `rel = r % direction_count`.
- `member.particle` must equal the lattice particle at `env`; this is the context pool invariant.
- Members carry absolute `EnvId` values, so the formula addresses any cell. Two members in different cells are
  distinct members with distinct slots.
- If the selected `(env, particle)` is stale, repair the pool (`ctx.set_selectable(env, member.particle)` removes
  the stale member) and retry. This is an invariant violation, not a normal path. A zero count after repair is
  `NoSelectableJumps` (exit 12).
- Selection is uniform over directions. Do not switch to rate-weighted selection: it would change the rejection
  algorithm and normalization semantics.
- Record collection, direction, particle, and position for counters, tracking, and trace.
- A zero selectable count after a state change is a model/data condition: the transition that produced it returns
  its outcome, the next `run_cycle` returns `ContextError::NoSelectableJumps` (exit 12), and `run` stops
  immediately. The engine checks the zero count **before** recomputing `dt`, so the documented exit 12 is not
  replaced by a divide-by-zero exit 13. The engine never draws from zero.

### 3. Path and rule lookup

- Build the path from the direction's **relative-to-start** offsets:
  `node[0] = selected environment`; for `i ≥ 1`,
  `node[i] = ctx.resolve_node(selected, direction, i)`, equivalent to
  `trim(cell(selected) + path[i].cellA/B/C) * P + path[i].P`.
- Compiled `path[i]` entries are offsets from node 0 (`absolute[i] - absolute[0]`), not successive hops. A
  cumulative `path[i] = trim(path[i-1] + offset[i-1])` double-counts the cell. `resolve_node` is the single
  implementation; do not duplicate the rule.
- Pack the path's current particles into a six-bit-per-node `StateCode0` and look up the active collection's
  `StateCode0 -> rule` index. The index is built once at engine construction and is a sorted flat
  `(collection, StateCode0) -> rule` table; lookup is `O(log R)`, not a scan. The compiler rejects ambiguous
  `StateCode0` in newly written packages. The engine keeps the lowest rule id for a duplicate key (the original
  linear search); legacy pre-amendment fixtures predate the compiler check and still contain shadowed
  duplicates.
- No matching rule means `SiteBlocked`. There is no energy work, no exact check, and no frequency draw.
- **Exact occupation pre-check.** After the rule is found and before the frequency pre-check, resolve the rule's
  path once with the shared `resolve_rule_path` helper (the same helper the energy engine uses). The KMC module
  consumes it through a crate-visible re-export from `energy/mod.rs` (`pub(crate) use path::resolve_rule_path;`).
  Validate every non-void particle in the rule's `state0`, `state1`, and `state2` at each path node against the
  resolved path position's allowed mask. Void is the empty occupation and is always allowed; masks do not list
  void. A mismatch is a model/data error (exit 12), not `SiteBlocked` and not a silent skip. The selected
  direction and its path make the check exact, so a rule valid only along its own direction is not rejected.
  Running the check before the frequency pre-check prevents a random skip from masking a data error.
- The real-writer centered package fixture carries cross-bucket equivalent starts and the per-node mask
  difference; it is the contract fixture for this check.

### 4. Frequency pre-check

- Build `frequency_factor = rule.frequency_hz / nu_max` once at job initialization. The denominator is the job's
  configured cap or the maximum model frequency (`ctx.normalization.nu_max`). This deliberately differs from the
  original when `max_attempt_frequency_hz` overrides the simulation maximum: the original pre-check fraction still
  used the simulation maximum, while only `dt` used the job base frequency (recorded deviation, §12). When the cap is
  `null` or equals the active-rule maximum, the factors coincide.
- If the pre-check is enabled and `frequency_factor < 1 - 10^-12`, draw `u = rng.next_f64()`. If `u > factor`,
  increment the selected particle's skip, increment cycles, advance time, and return `Skipped` without energy
  work. The pre-check uses exactly one RNG draw and occurs before any energy computation.
- The pre-check is optional (`KmcOptions::frequency_precheck`, default enabled). Disabling it changes the
  trajectory but not the long-time distribution. The `deterministic` job flag forces it off so the RNG stream
  does not depend on the shortcut. `useFastExp` is independent and remains as authored.

### 5. Energy, acceptance, outcomes, and live statistics

- Compute `TransitionEnergies` (spec-15). The field term is included in both barriers.
- Acceptance:
  - $p_{raw} = \exp(-b_{01})$ via the spec-15 kernel with the `useFastExp` flag;
  - $p_{norm} = p_{raw} \cdot K_{norm}$;
  - accept when $p_{norm} \ge \text{rng.next\_f64}()$.
- Outcome order matches the original:
  1. $b_{10,noField} \le 0$ -> `EndUnstable`;
  2. $b_{01,noField} \le 0$ -> `StartUnstable`;
  3. otherwise draw the uniform and accept or reject.
- The acceptance draw is exactly one `next_f64` on the accepted/rejected path and none on either unstable path.

| Outcome | State commit | `mcs`/success | Time | Trackers | Attempt histogram | Counter |
| --- | --- | ---: | --- | --- | --- | --- |
| `Accepted` | yes | +1 | +dt | movement + accepted | yes | `success` |
| `Rejected` | no | 0 | +dt | no | yes | `rejected` |
| `Skipped` | no | 0 | +dt | no | no | `skip` |
| `SiteBlocked` | no | 0 | +dt | no | no | `blocked` |
| `StartUnstable` | yes | 0 | 0 | movement + accepted | yes | `start_unstable` |
| `EndUnstable` | no | 0 | +dt | no | yes | `end_unstable` |

- **Commit order.** For `Accepted` and `StartUnstable`, capture the pre-state path particles, mobile ids, and
  mobile/stable flags in fixed scratch arrays, then call `EnergyEngine::apply_state_change`. The apply may fail on
  a cluster code; the state is then unchanged and the cycle returns the error without counters or tracker
  updates. On success, add movement and histograms from the captured pre-state.
- **Tracker values.** Movement is added for a path node when its pre-state particle is mobile and
  `direction.movement[i]` is non-zero: to the static tracker of `(cell, position, particle)` and the mobile
  tracker id of the pre-state environment. The global tracker is `rule.tracker_order[i]` when it is not `0xFF`.
  This is the departure-point accumulation; the committed state change moves the mobile ids afterwards through
  `rule.mobile_tracker_order`. `tracker_order[i]` is a per-node **global** tracker index; `mobile_tracker_order`
  is the independent compiled state-flow identity permutation (including spectators and explicit reverse rules).
- **Attempt histograms.** Use the pre-state path particle's `tracker_order[i]` global tracker for every
  energy-evaluated outcome (accepted, rejected, start-unstable, end-unstable). A `0xFF` node records no histogram.
  Accepted and start-unstable also increment that tracker's accepted count. Values are in eV using `ctx.kt_ev()`:
  edge = `TransitionEnergies::raw_s1()` (site+pair plus path-centre cluster terms, spec-15), positive conformation =
  `max(0, s2-s0)`, negative conformation = `max(0, s0-s2)`, total = `barrier_forward`. The default histograms are 1000 bins on $[0,5)$ eV with
  `stepping_inverse = 200`; below-min values increment underflow, at-or-above-max values increment overflow.
- **`NoJumpLogging`.** No histogram storage is allocated and no attempt/accepted histogram is recorded. Tracker
  values still update because they feed evaluation.
- A state whose selectable count becomes zero after the commit: see §2. The zero check happens before any `dt`
  recompute, the transition outcome is returned, the next cycle fails closed, and `run` stops with exit 12.

### 6. Time step

$$dt = \frac{dof \cdot K_{norm}}{\nu_{max} \cdot N_{selectable}}$$

- $dof = 2$ when the `.msl` job flag `useDualDofCorrection` (bit 4) is set, otherwise 1.
- $\nu_{max}$ is the maximum attempt frequency of the active rules, or the job's optional
  `max_attempt_frequency_hz` cap; the context validates and exposes it as `normalization.nu_max`. A zero or
  non-finite value is `ContextError::NonFiniteFactor` (exit 13).
- The cycle captures `dt` at selection and advances time with that value. Recompute `dt` at construction, after
  each pre-run chunk, and after a state change when the selectable count changed. A state change in the same
  cycle does not retroactively change that cycle's step.
- Time advances on every outcome except `StartUnstable`; accumulate `simulated_time_s` with a Neumaier compensated
  sum in the engine and write the running total to `ctx.time_s`. The residual starts at zero fresh and on resume
  and is cleared by the pre-run reset.
- Consistency test: for one barrier and one direction, $dt = 1 / (\nu_0 \exp(-\Delta E/kT))$ after normalization.

### 7. Pre-run and normalization

- Let `m` be the job's initial-lattice `mobile_count` (the fixed original `NumberOfMobiles`, not recomputed from a
  resumed/swapped lattice). The pre-run target is `pre_run_mcsp * m` when the `usePrerun` flag is set, else 0.
  The main base is `target_mcsp * m`; the initial total is `round_up_100(pre_run + main_base)` and
  `cycles_per_block = max(1, initial_total / 100)`. If the pre-run is skipped, recompute the initial total from
  the main base and set `total = initial_total`; the context's rounded total includes the skipped pre-run.
  `mcs` and `cycles` are **cumulative** across the whole run; the pre-run reset does not clear them.
- Pre-run runs chunks of `max(1, pre_run / 100)` cycle attempts, at least one cycle per chunk. Each cycle uses the
  normal selection/energy/acceptance logic. Pre-run `mcs` counts toward the pre-run goal.
- After each chunk:
  - `k_auto = 1 / RawMax` when finite and positive, else 1;
  - `k_norm = K_fix * K_auto` when finite and positive, else `K_fix`;
  - recompute `dt`;
  - write a `prerun.mcs` checkpoint with phase `prerun`, reason `"prerun"`, and `is_final = false`, unless
    `NoSaving`;
  - emit progress and evaluate cancellation, completion, timeout, and rate.
- **`RawMax` update.** On every energy-evaluated pre-run cycle (not skipped or blocked):
  - compute `raw_forward = acceptance_exponential(b01, use_fast_exp)`;
  - if `raw_forward > 1.0`, return without updating `RawMax` (the original `MC_CONST_JUMPLIMIT_MAX` early
    return, so the reverse term is not reached);
  - otherwise set `RawMax = max(RawMax, raw_forward)`, then if `b01 < b10` also set
    `RawMax = max(RawMax, acceptance_exponential(b10, use_fast_exp))` (the kernel is `exp(-barrier)`, so this is
    the reverse `exp(-b10)` term).
  This is the exact original back-jump-safe rule. `RawMax` is monotone and is never updated in the main run.
- At pre-run completion:
  - `overshoot = mcs - pre_run_goal` (saturating);
  - reset the **per-particle** counters, simulated time, the engine time residual, tracker values, histograms, and
    accepted counts; keep the cumulative `cycles`/`mcs` and the run-wide wall clock;
  - `total = initial_total + overshoot`; keep `RawMax`, `K_auto`, and `K_norm`; recompute `dt`;
  - clear the pre-run flag and enter the main loop.
  The cumulative `mcs` at reset is `pre_run_goal + overshoot`, so the main run adds
  `total - (pre_run_goal + overshoot) = initial_total - pre_run_goal` accepted steps and the overshoot is counted
  exactly once.
- A pre-run abort (timeout, rate, cancel, or error) does not reset; it writes a final `prerun.mcs` checkpoint with
  the terminal reason and returns a summary with phase `Prerun`. A resumed state whose `mcs >= pre_run_goal`
  performs the reset and enters the main loop.
- If `pre_run_goal` is 0 or `usePrerun` is off, there is no pre-run, no reset, and no `prerun.mcs`.
- Pre-run checkpoints are not controlled by `writeOutCount`; a checkpoint follows each attempt-based pre-run
  chunk of `max(1, pre_run / 100)` cycle attempts. Only accepted cycles advance the MCS target, so the number of
  chunks and checkpoints depends on the realised accepted/skipped/rejected outcomes and has no static upper
  bound. The pre-run stops at the MCS target, cancellation, the time limit, the rate limit, or a cycle error.
  `NoSaving` suppresses the checkpoints.

### 8. Main loop, blocks, write-out, and aborts

- The main loop runs blocks of `cycles_per_block` **attempts**; the goal is cumulative MCS. Completion is checked
  at block boundaries, so the run may overshoot `total` by at most one block. The engine-side loop allocates
  nothing.
- At the end of each block: read the wall clock once; compute run-wide elapsed, block duration, MCS/s, cycles/s,
  and ETA (`(total - mcs) / mcs_rate`); write an intermediate state if a target is crossed; emit progress;
  evaluate aborts; on a terminal abort write the final state and return. The wall clock is not reset by the
  pre-run reset or by resume; `KmcResumeState.wall_time_s` supplies the cumulative base.
- **`writeOutCount`.** Let `N = job.settings.write_out_count`; the main run spans cumulative MCS
  `[pre_run, total]`.
  - `N == 0`: no intermediate main writes; only the final state.
  - `N > 0`: for `k = 1..=N`, target
    `t_k = pre_run + floor(k * (total - pre_run) / (N + 1))`. At a block boundary, if `mcs >= t_k`,
    `t_k > last_target`, and `t_k < total`, write an intermediate `run.mcs` with phase `run`, reason `"running"`,
    and `is_final = false`. Targets that collapse to zero distance, to the same value, or to the final goal are
    coalesced; a run with `N` distinct targets writes exactly `N` intermediates plus the final, and a shorter run
    writes up to `N` intermediates plus the final.
  - The final write is always requested after the last block, even if that block also crossed a target; it is a
    separate call with `is_final = true` and the terminal reason.
  - On resume, take the first `t_k > mcs` as the next target; earlier targets are not rewritten.
  - `NoSaving` suppresses all writes; `AlreadyCompleted` writes nothing.
  - Pre-run checkpoints are governed by §7, not by `writeOutCount`.
- **Final-write guarantee.** Unless `NoSaving`, completion, timeout, rate abort, cancellation, and a data/numeric
  cycle error attempt one final state write. A state-sink failure stops the run with exit 16. `AlreadyCompleted`
  and `NoSaving` are the only non-error paths with no final write.
- **Abort order.**
  1. `cancelled`: the atomic flag is set; reason `"cancelled"`, exit 15.
  2. `completed`: `mcs >= total`; reason `"completed"`, exit 0.
  3. `timeLimit`: `time_limit_s` is set, `elapsed >= 1.0`, and `elapsed + last_block_duration > limit`; reason
     `"timeLimit"`, exit 14. The predictive rule allows at most one block of overshoot.
  4. `rateLimit`: `min_success_rate` is set and positive, `elapsed > 0`, and cumulative `mcs / elapsed < rate`;
     reason `"rateLimit"`, exit 14. The rate is **MCS/s**, the deliberate correction of the original cycles/s.
     Cumulative `mcs`/`cycles` over run-wide elapsed keeps the pre-run from biasing the rate or ETA.
- Completion wins over timeout and rate; cancellation wins over everything. Cancellation is checked only between
  blocks. There is no equilibrium abort in KMC.
- **Progress and ETA.** `KmcProgress` carries phase, MCS, goal, cycles, elapsed, simulated time, MCS/s, cycles/s,
  ETA (`remaining / mcs_rate` when the rate is positive), normalization, and `RawMax`. The engine emits progress
  after each block/chunk and `on_finish(summary)` on an `Ok` summary. ETA/injection is deterministic with the
  injected `Clock`.
- **`AlreadyCompleted`.** The context's `InitOutcome::AlreadyCompleted` is the primary path; the engine also
  returns a summary with `KmcAbort::AlreadyCompleted` (exit 18) and no write if a resumed context already meets
  `total`.

### 9. Resume and completion

- Step 16 performs no file I/O. It consumes the context's `ResumeState` (lattice, counters, cumulative cycles/MCS,
  time, normalization, RNG, flags) from spec-14 and a `KmcResumeState` supplied by Step 18/19. The state crate
  exposes the neutral `McsState` reader; the solver-side `FileStateSource`/`ResumeAdapter` (Step 18, in
  `mocassin-solver`) builds the two resume values. The state crate does not depend on the solver.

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
```

- Validate the origin/`resume` presence pairing, tracker lengths against the fixed initial-lattice context index
  space, the live mobile mapping as a distinct non-void subset of `trackerCounts.mobile` environments (it need not
  equal the resumed-lattice classification because an identity may follow its particle into an immobile non-void
  destination), the phase/goal consistency, and the wall time (finite, non-negative). Mismatches are `ResumeMismatch` (exit 12). The stored `prerun_goal` must equal the job-derived
  pre-run target. For a `Run` resume, the stored `total_goal` must be at least `initial_total`; for a `Prerun`
  resume it is recomputed at the reset. A missing histogram set when jump logging is enabled is a mismatch; under
  `NoJumpLogging`, histograms are ignored. A restored histogram's `inverse_step` must equal
  `JUMP_HISTOGRAM_BINS / (max_ev - min_ev)` within a relative tolerance of `1e-12` (scaled by at least 1); a
  non-finite field is a value error and is checked before the range/step comparison.
- Validate the whole payload before allocating the live statistics or mutating the context. `jump_log_max_ev` is
  a constructor option check before the payload comparison, so an invalid option is not reported as a resume
  histogram error; the statistics byte cap is checked after payload validation and cannot preempt a malformed
  resume.
- Restore `ctx.lattice.mobile_tracker` (environment -> id), `HAS_MOBILE_TRACKER` ownership, and
  `ctx.trackers.mobile_positions` (id -> environment) from `mobile_positions`, tracker values by id, and
  histograms. The live mapping is **not** the ascending environment list and can include a non-void immobile
  destination; `ResumeState.mobile_positions` remains the optional **initial-lattice** ascending-set cross-check in
  spec-14. Cumulative `cycles`/`mcs`, simulated time, normalization factors, RNG, and the run-wide wall clock are
  not reset on resume; only the derived `dt` is refreshed. `time_sum` restarts at the restored `ctx.time_s` with
  zero compensation.
- `ResumePhase::Completed` or a run-phase `mcs >= total_goal` -> `AlreadyCompleted`, exit 18, no write. A fresh
  zero-length context (`total == 0`, `mcs == 0`) remains the defensive `Completed` path; a directly seeded fresh
  context at/above its total is `AlreadyCompleted`.
- A pre-run state with `mcs >= prerun_goal` resets immediately (using its overshoot,
  `total = initial_total.checked_add(overshoot)`, exit 12 on overflow) and enters the main loop. A pre-run state
  below the goal continues the pre-run with the restored `RawMax`/`K_norm`, trackers, and histograms.
- A run state skips the pre-run and continues with the stored `total_goal`; a stored goal below `initial_total` is
  exit 12.
- `RawMax` is preserved through every resume and through the pre-run reset. The caller (spec-19) chooses
  `run.mcs` over `prerun.mcs` when both exist; a complete `run.mcs` is `AlreadyCompleted`.

### 10. Determinism and flags

- Use one RNG stream seeded from the job seed with domain separation.
- Draw order per cycle:
  1. `next_bounded(selectable_count)` for selection (plus any internal Lemire rejection words);
  2. optional `next_f64` for the frequency pre-check;
  3. optional `next_f64` for acceptance.
- No other RNG calls occur in the cycle. A stale-pool repair retries selection; it is an invariant path.
- Pool iteration order, path-node order, link order, and tracker order are deterministic; floating-point operation
  order is fixed and FMA contraction/fast-math is avoided. The only approximation is `useFastExp`.
- Same package, binary, platform, and seed produce identical counters, trackers, histograms, RNG, and time.
  Cross-platform bit equality of floating-point energies is not a gate (ADR 0005); cross-platform determinism is
  statistical parity, with integer counters and draw sequences identical unless a decision is within rounding
  distance of a boundary.
- Flag effects:

| Flag | Effect |
| --- | --- |
| `noSaving` | No state writes; `final_state_written = false`. Statistics/progress still run. |
| `noJumpLogging` | No histogram allocation or recording; trackers still update. |
| `useFastExp` | Fast acceptance kernel for `p_raw` and the `RawMax` reverse term. Off by default. |
| `deterministic` | Forces the frequency pre-check off; the RNG stream does not depend on the skip shortcut. |
| `useDualDofCorrection` | `dof = 2`, else 1. |
| `usePrerun` | Run the pre-run when set and `pre_run_mcsp > 0`; otherwise skip it. |

### 11. Live statistics and the state-write seam

- The engine owns a concrete `StatisticsCollector`. It allocates the global, mobile, and static tracker arrays
  once from the context index space, and, unless `noJumpLogging`, one `JumpStatistics` per global tracker with
  1000 bins on $[0,\texttt{jump\_log\_max\_ev})$ eV. `jump_log_max_ev` defaults to 5.0, must be finite and
  positive, and is passed from Step 19's `--jump-log-max-ev`. Tests inspect the collector through `global()`,
  `mobile()`, `static_()`, and `jump_statistics()`; the collector is not mocked.
- The live statistics are outside the context memory plan. Before allocating, compute a planned byte count using
  `size_of` (including the `Vec` headers) plus the bin arrays:
  `3 * size_of::<Vec<[f64; 3]>>() + (global + mobile + static) * size_of::<[f64; 3]>()` for the tracker arrays,
  and, when logging, `size_of::<Vec<JumpStatistics>>() + global * (size_of::<JumpStatistics>() +
  4 * bins * size_of::<u64>())` for the histogram vectors and their headers. Compute in checked `u64`, compare
  with `KmcOptions::max_statistics_bytes` (default 256 MiB), and return
  `LimitExceeded { what: "KMC statistics bytes" }` (12) if over. `NoJumpLogging` drops the histogram term. This
  is a pre-run representation limit, not a run-time abort.
- The state sink is the Step 16/18 seam:

```rust
pub enum StatePhase { Prerun, Main }

pub struct StateSnapshot<'a> {
    pub phase: StatePhase,
    pub abort_reason: &'static str, // running, prerun, completed, timeLimit, rateLimit, cancelled, error
    pub is_final: bool,
    pub wall_time_s: f64,           // cumulative run wall time at this write
    pub goals: KmcGoals,
    pub context: &'a SimulationContext,
    pub statistics: &'a StatisticsCollector,
}

pub trait StateSink {
    fn write(&mut self, snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError>;
}

pub struct StateSinkError { pub message: String }
```

- Step 16 decides **when** to write and passes a borrowed snapshot. `StatePhase::Prerun` writes
  `metadata.phase = "prerun"`; `StatePhase::Main` writes `"run"`. `StateSnapshot.wall_time_s` is the cumulative
  wall time at the write point; Step 18 persists it as `metadata.wallTimeS` and populates
  `KmcResumeState.wall_time_s` from it. An old state that omits the field must be rejected fail-closed under
  ADR 0013 unless the owner separately approves a documented compatibility default; Step 16 assumes none.
  Step 18 adds the `.mcs` schema, writer, reader,
  a `FileStateSink` adapter, and a `FileStateSource`/`ResumeAdapter` read adapter, all inside `mocassin-solver`
  (the state crate exposes only the neutral `McsState` document and does not depend on the solver). Step 19 wires
  both adapters to job-folder paths and owns `--no-state`, `--jump-log-max-ev`, signals, and logging. Step 16
  tests use recording, failing, and no-op sinks and never inspect `.mcs` bytes.
- Counters live in the context; Step 16 increments them and Step 18 serializes them. Step 16 never writes bytes.

### 12. Recorded deviations from the original

- **Frequency pre-check denominator.** The original derives the pre-check `AttemptFrequencyFraction` from the
  simulation-maximum frequency and uses the job `BaseFrequency` only in `dt`; the new solver uses one `nu_max` (job
  cap when present, else the active-rule maximum) for both. A job cap distinct from the simulation maximum changes
  the pre-check skip probability. Default jobs without an override coincide.
- **Fast exponential kernel.** With `useFastExp`, the solver uses a range-reduced cubic-residual bit-trick
  kernel with libm outside `[-700, 700]` rather than the original `FastExp32RmsError`; acceptance probabilities and
  pre-run `RawMax` can differ for that flag. The default libm path is unchanged.
- **Dense static tracker layout.** The static tracker index space is dense `P × (pc − 1)` per cell rather
  than the original sparse compiled static mapping with `StaticTrackerMappingTable`; virtual/static target consumers
  must read the new mapping (spec-18). Per-species mobile transport is unaffected.
- **Existing corrections.** The rate abort is MCS/s rather than cycles/s, `writeOutCount` is given the main-run target
  meaning of §8, and `RawMax` preserves its monotone back-jump-safe rule as documented in ADR 0018.

## Interfaces and contracts

- Consumes `SimulationContext` from spec-14: `SelectableJumpCount`, `resolve_node`, pool repair, state
  application, `normalization.nu_max`, `K_fix`, `RawMax`, trackers, and counters.
- Consumes `EnergyEngine` and `TransitionEnergies` from spec-15 without owning a second mutable view; the engine's
  own `Arc` model splits the borrow.
- Emits `KmcOutcome` per cycle and `KmcSummary` at completion; all six outcomes are part of the observable
  contract.
- Owns live tracker values, jump histograms, and accepted counts; Step 18 owns the `.mcs` schema, writer, reader,
  derived statistics, and full resume validation.
- Exit codes: 0 completed, 12 model/data inconsistency, 13 numerical failure or invariant, 14 aborted by a
  configured limit, 15 cancelled, 16 I/O (state sink), 18 already completed. Exit 17 is the Step 19 extension
  error and is not emitted here.
- `run_cycle` is allocation-free and has a fixed RNG draw order; this is a testable performance and determinism
  contract.
- A zero selectable count after a state change is exit 12 after the outcome is returned; `run` stops before the
  next draw.

## Acceptance criteria

- A single-barrier system reproduces the analytic residence time within 1%.
- A 3-site migration runs to completion and conserves mass and charge.
- The exact per-direction occupation pre-check rejects a deliberately invalid state particle at the selected
  direction's path position; void is exempt; a rule valid only along its own direction is accepted.
- All six outcomes are exercised by targeted fixtures, with the counter/time/tracker/histogram row of §5.
- The frequency pre-check uses one draw and is disabled by `deterministic`.
- Normalization converges and $K_{norm}$ is stable; the back-jump-safe `RawMax` rule is covered, including that a
  forward raw value above 1.0 returns before both updates.
- Pre-run reset zeroes per-particle counters, simulated time, tracker values, and histograms but preserves
  `RawMax` and the cumulative `mcs`/`cycles`/wall clock; the pre-run overshoot is added to `total` exactly once.
- The pre-run chunk floor prevents a below-100-cycle hang.
- Abort conditions trigger at the expected boundaries, including one-block overshoot and completion precedence.
- The rate abort is MCS/s using cumulative MCS over the run-wide clock, so a pre-run does not bias it or the ETA;
  a resumed run restores the cumulative wall-time base and uses the same cumulative rate for the rate abort and
  ETA.
- `writeOutCount` produces exactly `N` intermediate main writes plus the final state when the run has `N` distinct
  targets, up to `N` plus the final state for a shorter run; `0` gives only the final state; `NoSaving` gives
  none; the final-write guarantee holds for completion, limits, and cancellation.
- Direct Step 16 resume (`ResumeState` + `KmcResumeState`) continues correctly and preserves `RawMax`, cumulative
  MCS/wall clock, simulated time, normalization, RNG, tracker values/histograms/accepted counts, and the live
  tracker identity; the real `.mcs` round-trip is Step 18's integration test. The `wall_time_s` payload field is
  restored and added to the invocation clock, and a resumed run uses the cumulative base for rates, ETA, the rate
  abort, and the time limit.
- The same seed produces identical counters, trackers, histograms, and state on the same platform.
- The cycle loop performs no heap allocation.
- An over-cap live-statistics plan fails with exit 12 before allocation; `NoJumpLogging` removes the histogram
  term; `jump_log_max_ev` is validated and used.
- The state sink/progress/clock seams are exercised by substituted test doubles; the engine emits no output itself.

## Test strategy

Fixtures: the existing real-writer packages are consumed unchanged (`msl-v1` ceria, the populated 3-position KMC
and MMC fixture, the centered fixture, the cluster-code-expansion fixture, the multi-centre fixture, and the
10x10x10 ceria fixture). No new committed package: hand-built rule/lattice variants are constructed in-process as
the context and energy tests do. There are no mocks; the accepted doubles are the recording/failing/no-op state
sink, recording progress sink, `ManualClock`, `StepClock`, recording trace sink, and the counting global
allocator.

| Test | Assertion |
| --- | --- |
| KMC property | Accepted sequences preserve mass/charge and never yield negative time |
| Residence time | Matches $1/(\nu \exp(-\Delta E/kT))$ within 1% after normalization |
| Selection | Uniform over directions; pool updates are correct; stale member repair |
| Occupation precheck | Exact selected-direction occupation resolves the `(collection, state0)` rule; void exempt; direction/rule geometry split cases accepted; mismatch exits 12 |
| Outcomes | Forced barriers/state codes produce each of the six outcomes with the documented counters/time |
| Frequency pre-check | One draw and skip; `deterministic` removes it |
| Normalization | `K_auto`, `K_fix`, combined behavior, and the back-jump-safe `RawMax`; a negative-forward cycle leaves `RawMax` unchanged, a positive-forward reverse case applies the reverse term |
| Pre-run | Chunk floor, reset, overshoot, cumulative counters/time across a resumed pre-run/main boundary, `RawMax` preservation, `prerun.mcs` checkpoints |
| Time | `dt` and compensated total for a known system |
| Aborts | MCSP, timeout (at least 1 s, one-block overshoot), cumulative MCS/s rate, cancellation, completion precedence, pre-run + rate/ETA, resumed cumulative rate/time |
| writeOutCount | `0`, `N`, `main <= N`, and `NoSaving` write counts; final-write guarantee; resume target |
| Resume | Direct `ResumeState` + `KmcResumeState` state/counters/trackers/histograms/identity restored, cumulative MCS/wall clock and `RawMax` preserved, pre-run/main/completed continuation, resumed cumulative rate/time, completed is 18; an accepted one-way move into an immobile non-void destination resumes with initial-lattice goals/tracker space and live mapping preserved; `.mcs` round-trip is Step 18 |
| Determinism | Identical trace and counters for a seed on the same platform |
| Flags | `noSaving`, `noJumpLogging`, `useFastExp`, `deterministic`, `usePrerun`, dual DOF |
| Conservation | Mass and charge after every accepted step |
| Allocation | Cycle loop allocation count remains zero |
| Statistics cap | Low `max_statistics_bytes` override (or large static-tracker count) exits 12 before allocation; `NoJumpLogging` drops the histogram term; `jump_log_max_ev` changes the bin range |
| Real package acceptance | `step-13-populated` and `msl-v1` short KMC runs complete with finite counters/time and a final snapshot |
| Trace | Off by default; a forced trace records the exact draw/state sequence |
| Benchmark | Criterion `kmc` medians with a `rustKmc` baseline |

## Dependencies

- Depends on spec-14 for the simulation context, pools, selection count, node resolution, counters, goals,
  normalization, and the `ResumeState` hook.
- Depends on spec-15 for transition energies, the acceptance kernel, state application, and the `raw_s1()`
  accessor.
- Defines the live tracker/histogram data in the spec-18 contract; spec-18 owns the `.mcs` schema, writer, reader,
  derived statistics, and full resume validation. Spec-18's state crate exposes the neutral document reader; the
  solver-side `FileStateSink`/`FileStateSource` adapters live in `mocassin-solver`, and a dependency-direction test
  keeps the state crate independent. Spec-19 owns the production run path and wires both adapters.
- Consumes the package/job contract in [`data-contracts.md`](data-contracts.md) and the solver architecture in
  [`../development/solver-architecture.md`](../development/solver-architecture.md).
- Constrains spec-19 (CLI/HPC) and spec-20 (evaluation).
- Depends on [`../adr/0005-statistical-parity-and-rng.md`](../adr/0005-statistical-parity-and-rng.md).

## Risks

| Risk | Mitigation |
| --- | --- |
| Normalization/time-step mismatch | Analytic tests, fixed update cadence, and per-cycle trace |
| Selection bias | Uniform-direction tests and long-run statistics |
| Outcome ordering drift | Explicit state machine and forced-barrier fixtures |
| `RawMax` over/under-normalization | Exact back-jump-safe rule and a negative-forward-barrier fixture |
| Pre-run edge cases | Chunk-size floor, zero/very-small pre-run, and reset tests |
| Abort overshoot/flakiness | Injected clock, block-boundary tests, and completion precedence |
| Exit 12 versus 14 confusion | Zero selectable is data; time/rate are limit aborts |
| Resume identity/mapping corruption | Live mapping in `KmcResumeState`, permutation validation, uninterrupted comparison |
| Write-out off-by-one | Target formula, coalescing rule, and exact sink-count tests |
| Borrow conflicts with the energy engine | Engine-owned `Arc` model and short-lived mutable context reborrow |
| Numerical drift over long runs | Compensated time sum and fixed operation order |
| State-layer coupling | Sink trait/snapshot in 16; adapter and state crate in 18; no reverse crate dependency |
