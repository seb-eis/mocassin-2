# Spec 17 — Metropolis Monte Carlo Engine

## Purpose

Implement the equilibrium sampler used for defect distributions, annealing, and initial states. It must obey
detailed balance, converge to the Boltzmann distribution for simple systems, and share the energy/state machinery
with KMC without inheriting KMC-only concepts such as simulated time, electric field, or rate normalization.

## Scope

In scope: the MMC cycle, uniform direction and offset-cell selection, the two-site path, two-site energy,
Metropolis acceptance, state application, equilibrium break detection, energy samples, blocks/goals/aborts,
statistics layout, determinism, and the MMC-specific state shape. Out of scope: KMC normalization and time
(spec-16), tracking histograms (spec-18), and CLI (spec-19).

**Implementation status — 17A/17B/17C/18C/19D.** The 17A cycle and the 17B run/instrumentation slice are implemented in
`mocassin-solver::mmc`: `MmcEngine::new`, `run_cycle`, the engine-owned MMC selection pool, the active-MMC rule
index, the two-site `path[1].P` path, the shared `EnergyEngine::exchange_energies` evaluation, Metropolis
acceptance, `EnergyEngine::apply_exchange`, the per-particle/global counters, and the 17B `run` block loop,
`MmcStatistics`, `BreakCheck`, energy samples, progress, the `MmcStateSnapshot`/`MmcStateSink` seam, and the
statistics dump formatter; since 18C that formatter delegates to `mocassin-solver::statistics` and emits all
KMC-only derived lines as `n/a` while retaining the numeric completion ETA and final summary line. Spec 18A/18B
provide the neutral MMC `.mcs` writer/reader and file sink; 17C adds the
solver-side MMC resume (`MmcResumeState`/`MmcResumePhase`, `MmcOptions::resume`, `ResumeAdapter::adapt_mmc`,
`FileStateSource::load_mmc`, context/engine restore, completed/equilibrium/continuation outcomes, and the
deterministic-from-restored-state guarantee). 19D implements the spec-19 single-job CLI/HPC MMC run/resume path
and the MMC extension host/hooks: `MmcOptions` takes an optional `ExtensionSession` and `MmcCompletionRule`,
`MmcHostState` implements the 19C host view (`set_acceptance_scale`, `owns_completion`, `request_completion`,
`request_state_save`, logging/metadata/state/facts), the extension-owned completion rule is applied only on a
normal run with active `mmcfe`, `initialize`/ownership runs before the MMC entry target/equilibrium checks, and
`MmcProgressSink::on_statistics`/`MmcStatisticsSnapshot` expose the live block statistics. Sections 5–7 below are
the implemented 17B contract (extended by the 19D hook/order rules above); the 17A cycle is sections 1–4 and 8.

### Original reference

- MMC uses the same uniform pool selection as KMC plus a uniform offset cell over the whole supercell.
- Path: `p0` is the selected environment; `p1` is the environment at
  `(offset_cell.A, offset_cell.B, offset_cell.C, JumpSequence[0].D)`. Only the target sublattice index comes from
  the jump vector; the partner cell is uniform over the supercell.
- Rule lookup is by `StateCode0`. `S0 = E[p0][code0_0] + E[p1][code0_1]`.
- If both positions are within the interaction range and linked both ways, apply both pair/cluster deltas, read
  `S2`, and restore backups; otherwise read `S2` directly because each environment energy already includes its
  independent neighborhood.
- Acceptance is $P = \exp(-(S2 - S0))$; accept when $P \ge U[0,1)$. There is no normalization, field, or unstable
  handling.
- Accepted cycles append $\Delta E$ to the abort buffer, increment MCS, update both positions and all links, and
  update pools. MMC never advances simulated time.
- Break check: `CurrentSum` is the sum of accepted $\Delta E$ in the sample window in eV; abort when
  `|LatticeEnergy * AbortTolerance| >= |CurrentSum|`. `AbortSequenceLength` and `AbortSampleInterval` were unused;
  the original evaluated its reset-on-fill sample buffer differently from the new sliding window (see §9).
- Counters per start particle: skip, MCS, rejection, site blocking, unstable start, unstable end.
- Known quirks: no pre-run, no time, subtle abort-buffer semantics, and no energy trace in the state by default.

## Design

### 1. Engine API

```rust
pub struct MmcEngine<'a> { /* private: ctx, model Arc, rule index, selection pool, goals, run settings, statistics, optional break check, warning state, fast-exp flag */ }

pub struct MmcOptions {
    pub max_energy_samples: u64,
    pub max_break_window_mcs: u64,
    pub zero_energy_floor_ev: f64,
}

pub enum MmcCycleOutcome { Accepted, Rejected, SiteBlocked }

pub struct SelectedExchange {
    pub p0: EnvId, pub p1: EnvId,
    pub particle0: ParticleId, pub particle1: ParticleId,
    pub direction: JumpDirectionId, pub relative_direction: u32,
}

pub struct MmcOutcome {
    pub kind: MmcCycleOutcome,
    pub selected: SelectedExchange,
    pub rule: Option<RuleId>,
    pub delta_energy_ev: Option<f64>,
}

pub enum MmcError { Context(ContextError), NoSelectableDirections, Invariant { what: &'static str }, StateSink(MmcStateSinkError) }

impl MmcEngine<'_> {
    pub fn new(ctx: &mut SimulationContext, options: MmcOptions) -> Result<MmcEngine<'_>, MmcError>;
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

- `run_cycle` is deterministic and allocation-free on its success path. It never calls `tracing`; 17B queues
  break-guard warnings and emits them at a block boundary.
- **17B implements** `run`, `statistics`, `equilibrium_reached`, `break_warnings`, the state/progress seams, the
  block loop, break check, energy samples, and the in-memory state snapshot. `MmcGoals`/`MmcAbort`/`MmcSummary`
  types landed in 17A.
- `MmcError` 17A variants are `Context` (exit 12 or 13; `ContextError::Cancelled` is initialization-only and is
  not reachable from the MMC engine), `NoSelectableDirections` (12), and `Invariant` (13). 17B adds the state-sink
  variant (16). `MmcAbort::EquilibriumReached` is exit 0 with reason `"equilibrium"`,
  distinct from `"completed"`.

### 2. Selection and path

- The engine owns a run-scoped MMC `SelectionPools` built with `apply_optimizers = false`; the context's MMC pools
  stay empty. The pool is checked against `max_pool_bytes` before allocation and updated by the two-call
  `set_selectable` form after an accepted swap.
- Draw a uniform selectable `(environment, active MMC direction)` slot, then a uniform offset cell
  `rng.next_bounded(cell_count)`.
- `p0` is the selected environment. `p1` is the environment at the uniform offset cell and the direction's
  target P1 position: `direction.path[1].P` for the representative start, or the translated
  `node_displacements[1]` position for a cross-bucket start (the original `JumpSequence[0].D`); the target's cell
  offset is ignored. Every active MMC direction must have exactly two path nodes, or construction fails with
  exit 12; cross-bucket translation geometry is validated at context initialization.
- If `p0 == p1` or the two particles are identical, the exchange is a rejected no-op before rule lookup; no state
  changes are applied. This is a deliberate deviation from the original, which looked up the rule first and either
  counted `SiteBlocked` (no rule) or evaluated the matching rule normally (see §9).
- Build the two-site `StateCode0` from current particles. Rule lookup is by `(direction.collection_id, StateCode0)`;
  duplicate keys keep the lowest rule id; `state1` must be zero and `state2` must equal the swap. No rule means
  `SiteBlocked`.

**Proposal probability (17A).** Let `S` be the total selectable direction slots and `C` the cell count. For an
ordered pair `(p0,p1)` with current particles `(a,b)`, let `d0` count selectable directions at `p0` with particle
`a` targeting `pos(p1)`, and `d1` the corresponding count at `p1` with particle `b` targeting `pos(p0)`. The
selection probability is `(d0+d1)/S · 1/C`: either endpoint can be drawn. Let `r0`/`r1` mark whether the
two-site state at each endpoint has a rule in that direction's collection; the effective transition proposal is
`q_old→new = (r0·d0 + r1·d1)/S · 1/C`. A blocked endpoint is a `SiteBlocked` self-loop and does not enter the
transition kernel. The reverse is the same expression in the post-swap state with `S'`; `1/C` cancels. The
detailed-balance equation is `π_old q_old→new P = π_new q_new→old P'`, and the actual ratio is
`(q_old→new/q_new→old) · exp(-βΔE)`. The tests compute the selection total and the effective total; the
one-orientation toy is the asymmetric evidence. With one active MMC collection the per-collection rule flag is a
scalar; with several, `r0·d0` is the sum over each direction's collection.

### 3. Energy and acceptance

- 17A uses the read-only shared `EnergyEngine::exchange_energies(a, b, new_a, new_b)`, which returns `{s0, s2}` in
  kT. It does not use the original backup/apply/restore scheme; the shared engine implements the same owner-major
  pair/cluster deltas read-only (spec 15 §7).
- `Δ = S2 - S0`; `delta_ev = Δ · kT_eV`. Reject a non-finite `s0`, `s2`, or `Δ` with exit 13.
- Accept when `Δ <= 0` without a draw. Otherwise draw one `rng.next_f64()` and accept when
  `acceptance_exponential(Δ, use_fast_exp) >= U[0,1)`. `useFastExp` is the shared spec-15 kernel; it is off by
  default. Omitting the draw for `Δ <= 0` is a deliberate deviation from the original, which always drew one uniform
  for every rule-evaluated cycle (see §9).
- There is no electric field, no normalization, and no S1; MMC never advances simulated time.
- Metropolis criterion: $P_{accept} = \min(1, \exp(-(E_{new} - E_{old})))$.
- The engine samples **configurations**. A symmetric proposal yields the Boltzmann distribution over
  configurations; a macrostate with `g` configurations therefore has total occupation `g·exp(-βE)/Z`, so the
  `(g_new/g_old)` factor is observed, not added as an acceptance weight. An asymmetric proposal yields the actual
  effective-total ratio above; 17A does not apply a Hastings correction.
- The detailed-balance, Boltzmann, degeneracy-macrostate, and one-orientation-asymmetric evidence is named in the
  test strategy.

### 4. State application

On accept, 17A calls the shared `EnergyEngine::apply_exchange(p0, p1, new0, new1)`, which commits particles, flags,
mobile ids, owner-major pair vectors, cluster codes/rows, and the exact `ΔU` in the frozen spec-15 order. It
deliberately does not touch the context's empty MMC pools, so the engine then performs the **two-call** update per
site for its own selection pool:

- `set_selectable(dimensions, env, old, current = new)` removes the departed member;
- `set_selectable(dimensions, env, new, current = new)` adds the arrived member.

A debug assertion checks the pool against the committed lattice after both sites. A zero selectable count is
terminal: the accepted cycle is returned, and the next `run_cycle` returns `NoSelectableDirections` (exit 12).

The per-particle counter is keyed by the pre-state `p0` particle: `success` for accepted, `rejected` for a
Metropolis rejection or no-op, and `blocked` for no rule. `skip`, `start_unstable`, and `end_unstable` stay zero.
`cycles` increments per attempt; `mcs` per accepted swap. The 17A cycle does not append to a break-check window,
update statistics, or write a state; those are 17B.

If positions coincide or particles are identical, no state changes occur; the cycle is `Rejected` before rule
lookup.

### 5. Break check

**17B contract; implemented.** The zero-sum guard is the second documented deviation (O-4).

- Goal: stop when the system reaches thermal equilibrium or a user-defined sample indicates it.
- Configuration:
  - `break_tolerance` (relative energy tolerance; `None`/0 disables);
  - `break_sample_length_mcsp`: sample window `L = break_sample_length_mcsp × mobile_count` accepted swaps;
  - `break_sample_interval_mcsp`: `I = break_sample_interval_mcsp × mobile_count` accepted swaps between checks;
    `None`/0 means one check per window; `mobile_count` is the fixed job-initial-lattice classification count of
    §6 (not recomputed from a resumed/swapped lattice);
  - `result_sample_mcsp`: energy-sample interval.
- Maintain a fixed ring buffer of the last `L` accepted $\Delta E$ values. A check sums the buffer oldest-to-newest;
  `threshold = |lattice_energy_ev × tolerance|`; equilibrium when `threshold >= |sum|`.
- Preserve the original inequality and document the sign convention. The window is sliding: with `I = L` the
  windows are effectively non-overlapping. Activating `break_sample_interval_mcsp` is a deliberate deviation: the
  original ignored `AbortSampleInterval` and evaluated its fixed reset-on-fill buffer (see §9).
- **Zero-energy guard:** if `|lattice_energy_ev|` is below the configured floor (default $10^{-12}$ eV), skip the
  check for that window; this is the first documented deviation.
- **Zero-sum guard (O-4):** if the accepted-delta sum is exactly zero (`sum == 0.0`), skip the check; this is the
  second documented deviation and prevents the original inequality from declaring immediate equilibrium on a flat
  landscape. A tiny nonzero sum is still compared with the tolerance.
- A skipped check consumes the interval. Each guard has one one-time warning per engine, emitted by `run` at the
  next block boundary (never inside `run_cycle`); `MmcSummary.break_warnings` counts each guard kind once (0–2).
- Emit an `EnergySample` (MCS, lattice energy, mean accepted $\Delta E$) for the result state and plots.
- The break check must not allocate per cycle; size the ring buffer at initialization.
- The mean accepted $\Delta E$ is `0.0` when the final sample has no accepted deltas; a periodic sample always has
  a positive denominator because `mcs` advances only on accepted swaps.

### 6. Blocks, goals, and aborts

**17B contract; implemented.**

- Goal: `target_mcsp * mobile_count` accepted swaps, rounded up to a multiple of 100; `mobile_count` is the
  job's **initial-lattice** count from the spec-14 active-simulation mobility classification, matching the original
  fixed `NumberOfMobiles`. It is not recomputed from a swapped or resumed lattice, so MMC goals, sampling intervals,
  and the break-check window remain unchanged across resume even when a valid one-directional/asymmetric swap changes
  the resumed-lattice classification; `.mcs totalGoal` stays 0 for MMC.
- `cycles_per_block = max(1, total_goal / 100)`.
- The classification branches are state-code based: passive path species are included, a KMC stable-path branch marks
  every non-void particle at that node mobile, and particles matched by no active branch are excluded.
- Each block runs cycles, writes an intermediate `run.mcs` only when a `writeOutCount` target is reached (or an
  extension `request_state_save` is pending) and `NoSaving` is clear, prints statistics, checks aborts, and reports
  progress. The final terminal state is written unless `NoSaving`/`AlreadyCompleted`. `writeOutCount = 0` writes
  only the final state. This target-based main-run cadence is a deliberate deviation from the original's
  block-boundary save independent of `WriteOutCount` (see §9). `NoSaving` suppresses writes only; it does not
  disable reading/resuming an existing `<p>-run.mcs` (only the CLI `--no-state` starts fresh with no reads).
- Aborts:
  - MCSP target → completed;
  - time limit → timeout;
  - MCS rate below minimum → rate abort, defined as MCS/s;
  - equilibrium break → completed with `EquilibriumReached`;
  - cancellation → cancelled;
  - numerical failure → error.
- MMC has no pre-run and no simulated time; `simulated_time` remains 0 in the state.
- The MMC state contains lattice and counters; KMC-only trackers and histograms are absent or empty.

### 7. Statistics

**17B contract; implemented.** The per-particle counter layout, `MmcGoals`/`MmcSummary`, and the run/statistics
behaviour are implemented; 19D adds the additive block statistics snapshot and the MMCFE/extension logging and
completion hooks.

- Per-particle counters: attempts, accepted, rejected, blocked, start-unstable, end-unstable. The last two remain
  zero for MMC but keep the same layout for the result reader.
- Lattice energy, mean energy, acceptance rate, and energy samples.
- No conductivity, mobility, or diffusion output because there is no time or field.
- Print the shared `<STATISTICS_DUMP>` structure as KMC where fields apply, using `n/a` for KMC-only values,
  keeping the existing numeric completion ETA, and ending with `<END_STATISTICS_DUMP>` plus
  `Final => Summary` (`SIMULATED_TIME_S=n/a`, null state paths). The formatter lives in
  `mocassin-solver::statistics`; 17B `format_statistics_dump` keeps its signature as a delegate.

### 8. Determinism

- Draw order per 17A cycle:
  1. `next_bounded(selectable_count)` for member/direction selection;
  2. `next_bounded(cell_count)` for the offset cell;
  3. optional `next_f64` for acceptance, only when $\Delta_{\mathrm{eff}} = \text{scale}\cdot\Delta > 0$ (equivalently $\Delta > 0$ with a positive extension acceptance scale).
- No other RNG calls. Pool iteration, pool-member order, rule lookup, and link order are deterministic. The
  conditional acceptance draw is a recorded deviation from the original unconditional draw (§9).
- The same seed produces the same trajectory and counters.
- `run_cycle` is allocation-free on its success path; it never calls `tracing`. Guard warnings are emitted by the
  17B `run` boundary. A stale-pool repair retries the member/direction draw; it is an invariant path.

### 9. Recorded deviations from the original

- **Conditional acceptance draw.** The original always consumes one uniform random for every rule-evaluated MMC
  cycle, including `Δ <= 0`; the new engine accepts `Δ <= 0` without drawing (and the 19D extension scale path
  likewise accepts `Δ_eff <= 0` without a draw). The Boltzmann stationary distribution for ordinary exchange rules is
  unchanged, but the RNG stream and draw counts differ; tests and parity comparisons must not assume original
  draw-by-draw equality.
- **Same-position / identical-particle shortcut.** The original looks up the rule before any equality shortcut and
  then evaluates/draws or counts `SiteBlocked`; the new engine returns `Rejected` immediately without a lookup. This
  changes the `rejected` vs `blocked` counters and suppresses a valid identical-particle exchange rule; the existing
  boundary tests cover the new outcome contract.
- **Break-check window, interval, and guards.** The original ignored `AbortSampleInterval`/`AbortSequenceLength`
  metadata and used a reset-on-fill sample buffer; the new check uses a sliding fixed window, activates
  `break_sample_interval_mcsp`, and adds the zero-lattice-energy and exact-zero-sum guards. These change the abort
  boundary and logged warnings; the guard tests in `tests/mmc_break_check.rs` cover them.
- **Write-out cadence.** The original saved state at every outer MMC block unless `NoSaving`; the new run writes
  intermediate `run.mcs` states only at `writeOutCount` targets (plus the final state). No trajectory or energy
  changes, but checkpoint count and restart points differ.
- **Fast exponential kernel.** When `useFastExp` is set, MMC shares the spec-15 range-reduced cubic-residual kernel
  rather than the original `FastExp32RmsError`; acceptance probabilities differ for that flag (spec-15 §8).
- **One-directionally linked exchange.** MMC applies each direction's own owner-major delta (spec-15 D-7) instead of
  the original's both-or-nothing local update; the exact per-side rule is tested and documented in spec-15.

## Interfaces and contracts

- Consumes `SimulationContext` (spec-14) for the lattice, dimensions, counters, RNG, and the active-MMC direction
  tables; consumes `EnergyEngine` (spec-15) for `exchange_energies` and `apply_exchange`.
- 17A emits `MmcCycleOutcome`/`MmcOutcome` per cycle. `Accepted` carries the energy delta; `Rejected` carries it
  when an energy was evaluated, and `None` for a no-op.
- 17B adds (implemented) `run`, `MmcSummary`, the break check, energy samples, statistics, progress, and the
  in-memory state snapshot; the spec-18 writer/reader owns the MMC `.mcs` shape and the 17B snapshot carries
  lattice, counters, goals, energy samples, abort reason, and wall time, with no KMC tracker/histogram fields.
- 17C adds (implemented, library-only) `MmcResumeState`/`MmcResumePhase`, `MmcOptions::resume` with the
  origin/payload presence rule, `ResumeAdapter::adapt_mmc`/`MmcResumePayload`, and
  `FileStateSource::load_mmc`/`LoadedMmcResume` (`run.mcs` only, no `prerun.mcs` fallback). The MMC context
  `ResumeState.mobile_positions` is `None`; the adapter and engine check the resumed lattice's per-particle-id
  counts against `job.lattice.particles`; the neutral reader rejects duplicate/decreasing `energySamples` MCS
  values (a first sample may be 0).
- Completed MMC resume returns `AlreadyCompleted` (exit 18, no write); an equilibrium-terminal resume returns
  `EquilibriumReached` (exit 0, distinct reason, no write); in-progress/aborted resumes continue with cumulative
  wall time, initial-lattice-derived goals and break window, restored counters/samples, and a fresh empty break
  check.
- MMC resume is deterministic **from the restored state** (same checkpoint/job/seed/options/clock gives identical
  continuation), not uninterrupted-equivalent: selection-pool member order is history-dependent and is rebuilt in
  fresh ascending-environment order because the `.mcs` does not persist it. Break-check window/equilibrium/warning
  state restarts, aggregate counters are recomputed, and sample means have the documented bridging limitation;
  19D wires the spec-19 CLI MMC run/resume path and the MMC extension hooks.
- The abort reason `EquilibriumReached` is distinct from `Completed` in the statistics dump and `solver.json`.
- No simulated time is written and no normalization factor exists; evaluation must treat MMC transport values as
  `n/a`.
- 19D adds (implemented) `MmcOptions::completion_rule` (`MmcCompletionRule::Normal`/`ExtensionOwned`) and
  `MmcOptions::extensions`, `MmcEngine` hook dispatch in the 19C order (initialize before MMC entry target/
  equilibrium checks; completion checked after each hook group; block hooks bracket boundary work; finalize
  reverse before terminal state), `MmcHostState` with acceptance scaling (`Δ_eff = alpha·(S2−S0)`, zero scale
  accepts without an acceptance draw, non-finite product exit 13) and completion ownership/request/save controls,
  `MmcError::Extension` (exit 17) with one best-effort error state, `MmcFileStateSink::with_prefix`, prefixed
  `load_mmc_with_rule`/`adapt_mmc_with_rule`, and `MmcProgressSink::on_statistics`.
- Exit codes: 17A emits 12, 13, and 15 (context cancellation is only during initialization); 17B adds 0, 14, 16,
  and 18; 19D adds 17 for extension errors/panics. Exit 15 is not reachable from `run_cycle`/`run`; the block
  loop treats cancellation as a summary.

## Acceptance criteria

17A (implemented):
- A two-state system converges to the expected Boltzmann ratio.
- A small Ising-like lattice reaches the known ground state at low temperature.
- Detailed balance and the actual asymmetric-proposal ratio hold for the named two-state evidence.
- The same seed produces identical trajectories.
- The cycle loop performs no heap allocation.
- Boundaries (same position, identical particles, zero delta), rule lookup/blocked, swap-only rules, and the
  real ceria acceptance/energy distribution are covered.
- Energy conservation: the incremental lattice energy equals the full recomputation after accepted swaps.

17B (implemented):
- The break check stops a converging system at the configured tolerance.
- A zero or near-zero lattice energy, and a flat nonzero-energy window, do not cause immediate false equilibrium;
  both guards warn.
- The run loop, blocks/goals/aborts, energy samples, statistics, progress, and state-write decisions.
- Evidence: `tests/mmc_run.rs`, `tests/mmc_break_check.rs`, `tests/mmc_statistics.rs`, and
  `tests/mmc_allocation.rs`; the KMC regression set remains unchanged.

17C (implemented):
- MMC state files contain lattice and counters only, with no time or KMC trackers.
- A mid-run MMC `run.mcs` resumes deterministically from the restored state; repeated resumes from one checkpoint
  produce identical outcomes, and the guarantee does not claim uninterrupted-equivalent selection order. A
  schema-valid one-directional/asymmetric swap that changes the resumed-lattice mobile classification still
  resumes with goals/break window from the initial-lattice count.
- Completed states return `AlreadyCompleted` (exit 18, no write); equilibrium states return
  `EquilibriumReached` (exit 0, no write); `cancelled`/`timeLimit`/`rateLimit`/`error` states continue.
- Real `error` checkpoints whose sample boundary was crossed without a sample resume with the next target above
  the checkpoint; duplicate/decreasing sample MCS values and changed lattice particle counts are rejected.
- Evidence: `tests/mmc_resume_source.rs`, `tests/mmc_resume_continuation.rs`, `tests/mmc_cycle.rs`,
  `tests/mmc_allocation.rs`, `src/mmc/resume.rs` and `statistics.rs` unit tests, and the neutral state tests.

19D (implemented):
- Prefixed MMC sink/source round-trip and symlink rejection; the normal vs extension-owned completion rule accepts
  completed-below-target only with `ExtensionOwned`; bad binding/non-completed reasons stay rejected.
- Hook order/facts, acceptance scale effect with no zero-scale acceptance RNG draw, owned completion suppression
  through `request_completion`, resumed owned `Run` above target continuing, unowned session at/above target
  initializing/finalizing and returning `AlreadyCompleted`, before-cycle/after-cycle completion boundaries,
  exit 17 error state/finalize order, and save coalescing/`NoSaving` unavailability.
- Evidence: `tests/mmc_extensions.rs`, `tests/mmc_resume_extension.rs`, `tests/state_prefixed_names.rs`,
  `tests/statistics_dump.rs`, and `src/mmc/{extension,run,engine}.rs` unit tests.

## Test strategy

| Test | Assertion |
| --- | --- |
| MMC property (17A) | Detailed balance across random two-state gaps/temperatures, with the selection total and effective transition total; the one-orientation asymmetric toy measures the actual proposal ratio |
| Acceptance (17A) | The real populated-MMC two-site subsystem reaches the expected Boltzmann ratio; the real ceria acceptance/energy distribution is monotone in temperature |
| Boltzmann ratio (17A) | Two-state occupation versus $\exp(-\Delta E/kT)$ |
| Detailed balance (17A) | Forward and reverse transition equations agree |
| Degeneracy (17A) | Macrostate ratio `(g_new/g_old)` is observed, not weighted |
| Ground state (17A) | Low-temperature convergence to the known three-site ground state |
| Boundaries (17A) | Same position, identical particles, zero delta (no draw / pre-rule shortcut), rule lookup/blocked, swap-only and non-two-node/nonzero-state1 errors |
| Determinism/allocation (17A) | Same seed trajectory; zero allocations in `run_cycle` |
| Energy conservation (17A) | Incremental lattice energy equals full recomputation |
| Break check (17B, implemented) | Stops at tolerance; zero-energy and zero-sum guards prevent immediate abort; no false positive on a flat landscape |
| State file (18A/17C) | MMC layout and offsets; KMC fields absent; round-trip |
| MMC resume (17C) | Source `run.mcs`-only/prefixed loading; adapter classification/mapping/binding/counter/lattice/sample validation; completed/equilibrium/aborted continuation; deterministic-from-checkpoint repeated resumes; break-check/sample restart; error-checkpoint sample boundary; allocation; error exit 12/13/16 |
| MMC extensions and CLI path (19D) | Hook order/facts, acceptance scale/zero-draw, completion ownership/request/entry ordering, save coalescing/`NoSaving`, exit 17; prefixed MMC CLI run/resume, no-state vs NoSaving, MMC dumps/events/signals/batch, MMCFE integration |

## Dependencies

- Depends on spec-14 for the simulation context, lattice/dimensions/counters/RNG, and the active-MMC direction
  tables.
- Depends on spec-15 for the read-only two-site exchange energies and the shared state-application kernel.
- 17A does not depend on spec-18. 17B consumes spec-18 for counters, energy samples, statistics, and the state
  snapshot; 18A/18B own the `.mcs` document/reader and file adapters; 17C consumes them for the solver-side MMC
  resume payload and continuation. 19D adds the 19C extension session/host seam (`mocassin-extension`) and wires
  the spec-19 CLI MMC run/resume path.
- Shares the `SimulationContext` and state machinery with spec-16 but keeps a separate engine and no time/field
  concepts, no mobile tracker identity, and no persistence of break-check or pool-order history.
- Resolved O-1: the engine samples configurations; a symmetric proposal is Boltzmann, an asymmetric proposal uses
  the actual effective-total ratio, and a macrostate degeneracy is observed rather than silently weighted.

## Risks

| Risk | Mitigation |
| --- | --- |
| Proposal asymmetry | Selection-total plus effective-total tests, a one-orientation asymmetric toy, and the symmetric real fixture |
| Break check too aggressive (17B) | Configurable sliding window/tolerance, zero-energy and zero-sum guards, and tests |
| Energy drift | Incremental versus full recomputation checks |
| Degeneracy mishandled | Document and test the macrostate occupation ratio |
| MMC/KMC code divergence | Shared energy/state/pool code with separate engines |
| Abort-buffer ambiguity (17B) | Fixed ring buffer and explicit window semantics |
| MMC resume pool-order divergence | Selection-pool order is rebuilt ascending; the 17C guarantee is deterministic from the restored state, not uninterrupted-equivalent; documented and tested |
| MMC resume unpersisted break check/sample accumulator | Fresh empty break check, reconstructed/reported sample limitations, and explicit checkpoint/validation tests |
