# Spec 16 — Kinetic Monte Carlo Engine

## Purpose

Implement the time-dependent rejection KMC solver that reproduces the original MOCASSIN physics: select a possible
event, look up its rule, compute the barrier, accept or reject against normalized Boltzmann statistics, advance
time, and track the system until the target MCSP or an abort condition. The engine consumes the simulation context
built by spec-14 and the energy evaluation built by spec-15.

## Scope

In scope: the KMC cycle state machine, direction selection, path construction and rule lookup, the frequency
pre-check, energy/acceptance handling, all cycle outcomes, the time step, pre-run normalization, block loop,
abort conditions, resume, completion, and deterministic seeding. Out of scope: energy model internals (spec-15),
tracking/state persistence (spec-18), solver CLI/HPC (spec-19), and evaluation (spec-20).

### Original reference

- A rejection KMC loop in blocks of approximately 1 % of the total MCSP.
- Selection draws a uniform integer over `SelectableJumpCount`, walks direction-count pools ascending, and picks
  an environment and relative direction uniformly over selectable **directions**, not rate-weighted.
- The path is the periodic-trimmed `JumpSequence`; the rule is the one whose `StateCode0` matches the path start
  state. No rule means the site is blocked.
- At job initialization the original derives `FrequencyFactor = rule.frequency_hz / job.max_attempt_frequency_hz`;
  when the job cap is `null` it uses the maximum absolute model frequency. If `FrequencyFactor < 1 - ε` and less
  than a fresh uniform draw, the cycle is skipped without energy work.
- Energies are S0/S1/S2 plus field terms. `P_raw = exp(-b01)` and `P_norm = P_raw * K_norm`.
- Outcomes: end-unstable (`b10_noField ≤ 0`), start-unstable (`b01_noField ≤ 0`), accepted, rejected, blocked,
  skipped. Only start-unstable advances state without advancing time; end-unstable advances time without changing
  state.
- `dt = dof * K_norm / (νmax * selectable_count)`.
- Pre-run runs chunks of `PreRunMcsp * mobiles / 100`; after each chunk `K_auto = 1 / RawMax`, ignoring values
  above 1 with a back-jump safety term. Before the pre-run `RawMax = 0`, so only `K_fix` applies.
- Aborts are pre-run target, timeout after at least 1 s when ETA exceeds the limit, cycle rate below
  `MinimalSuccessRate`, and completion at `McsCount ≥ TotalGoal`.
- Known originals quirks: `MinimalSuccessRate` compares cycles/s rather than MCS/s; a pre-run below 100 cycles
  can hang; abort checks occur between blocks so overshoot is possible; `RawMax` is not reset on resume.

## Design

### 1. Engine API

```rust
pub struct KmcEngine<'a> {
    ctx: &'a mut SimulationContext,
    stats: StatisticsCollector,
    // No stored EnergyEngine: it would hold a second mutable borrow of ctx.
}

pub struct KmcOutcome {
    pub kind: CycleOutcome,
    pub selected: SelectedJump,
    pub energies: Option<TransitionEnergies>,
    pub accepted: bool,
    pub time_advance_s: f64,
}

pub enum CycleOutcome {
    Accepted,
    Rejected,
    Skipped,
    SiteBlocked,
    StartUnstable,
    EndUnstable,
}

impl KmcEngine<'_> {
    pub fn run(&mut self, cancel: &AtomicBool, progress: &mut dyn ProgressSink) -> Result<KmcSummary>;
    pub fn run_cycle(&mut self) -> KmcOutcome;
}
```

- `run_cycle` is deterministic and allocation-free.
- `run` owns blocks, pre-run, aborts, statistics, progress, and state saving.
- `KmcEngine` creates a short-lived `EnergyEngine::new(&mut *self.ctx)` around each energy or state-change call.
  The view is zero-sized and the reborrow is free. Storing `EnergyEngine<'a>` beside `ctx: &'a mut ...` would be
  two mutable borrows and must not be attempted.
- A per-cycle trace mode records RNG state, selected direction, energies, and outcome for debugging; it is off by
  default.

### 2. Selection

- `SelectableJumpCount` is maintained by the simulation context.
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
- If the selected `(env, particle)` is stale, repair the pool and retry. This is an invariant violation, not a
  normal path.
- Selection is uniform over directions. Do not switch to rate-weighted selection: it would change the rejection
  algorithm and normalization semantics.
- Record collection, direction, particle, and position for counters and tracking.

### 3. Path and rule lookup

- Build the path from the direction's **relative-to-start** offsets:
  `node[0] = selected environment`; for `i ≥ 1`,
  `node[i] = ctx.resolve_node(selected, direction, i)`, equivalent to
  `trim(cell(selected) + path[i].cellA/B/C) * P + path[i].P`.
- Compiled `path[i]` entries are offsets from node 0 (`absolute[i] - absolute[0]`), not successive hops. A
  cumulative `path[i] = trim(path[i-1] + offset[i-1])` double-counts the cell. `resolve_node` is the single
  implementation; do not duplicate the rule.
- Decode the start state code from the path's current particles.
- Build a per-collection `StateCode0 → rule index` map at initialization. Lookup is O(1)/O(log R), not a scan.
  The compiler rejects ambiguous `StateCode0`; the solver asserts the invariant.
- No matching rule means `SiteBlocked`.
- **Exact occupation precheck.** After the rule is found and before energy work, validate every non-void particle
  in the rule's `state0`/`state1`/`state2` at each path node against the resolved path position's allowed mask.
  Void is the empty occupation and is always allowed; masks do not list void. A mismatch is a model/data error
  (exit 12), not `SiteBlocked` and not a silent skip. The selected direction and its path make the check exact,
  so a rule valid only along its own direction is not rejected.
- The real-writer centered package fixture carries cross-bucket equivalent starts and the per-node mask difference;
  it is the contract fixture for this check.

### 4. Frequency pre-check

- Build `frequency_factor = rule.frequency_hz / max_attempt_frequency_hz` once at job initialization. The
  denominator is the job's configured cap or the maximum model frequency.
- If `frequency_factor < 1 - 10^-12`, draw `u = rng.next_f64()`. If `u > frequency_factor`, increment skip and
  time and return `Skipped` without energy work. The pre-check uses exactly one RNG draw and occurs before any
  energy computation.
- The pre-check is optional (`UseFrequencyPrecheck`, default enabled). Disabling it changes the trajectory but not
  the long-time distribution. The `Deterministic` job flag disables it so the RNG stream does not depend on the
  shortcut.

### 5. Energy and acceptance

- Compute `TransitionEnergies` (spec-15). The field term is included in both barriers.
- Acceptance:
  - $p_{raw} = \exp(-b_{01})$;
  - $p_{norm} = p_{raw} \cdot K_{norm}$;
  - accept when $p_{norm} \ge \text{rng.next\_f64}()$.
- Outcome order matches the original:
  1. $b_{10,noField} \le 0$ → `EndUnstable`;
  2. $b_{01,noField} \le 0$ → `StartUnstable`;
  3. otherwise draw the uniform and accept or reject.
- `StartUnstable` applies the state change, increments the unstable-start counter, and updates the pool, but does
  **not** increment MCS and does **not** advance time.
- `EndUnstable` changes no state, increments the unstable-end counter, logs histograms, and advances time.
- `Rejected`, `SiteBlocked`, and `Skipped` advance time and increment their counters.
- `Accepted` applies the state change, advances time, increments MCS, and updates trackers.

### 6. Time step

$$dt = \frac{dof \cdot K_{norm}}{\nu_{max} \cdot N_{selectable}}$$

- $dof = 2$ when the `.msl` job flag `useDualDofCorrection` (bit 4) is set, otherwise 1. The original used this to
  account for forward and backward directions.
- $\nu_{max}$ is the maximum attempt frequency of the active rules, or the job's optional
  `max_attempt_frequency_hz` cap. The `.msl` persists only that optional cap, not the original's derived
  `AttemptFrequencyModulus`/`BaseFrequency`; the derived maximum is computed once at initialization and exposed
  as `normalization.nu_max`. A zero or non-finite value is `ContextError::NonFiniteFactor` (exit 13).
- Recompute `dt` when $K_{norm}$ changes during normalization and when the selectable count changes after a state
  change or pool update.
- Time advances on every outcome except `StartUnstable`; accumulate `simulated_time_s` as `f64` and use a
  compensated sum if long runs need it.
- Consistency test: for one barrier and one direction, $dt = 1 / (\nu_0 \exp(-\Delta E/kT))$ after normalization.

### 7. Pre-run and normalization

- Pre-run runs `PreRunMcsp * mobile_count` cycles in 100 chunks, at least one cycle per chunk.
- Each cycle uses the normal selection/energy/acceptance logic but does not count toward the main MCS goal.
- After each chunk:
  - compute the observed raw maximum acceptance probability;
  - update `RawMax = max(RawMax, observed)` (never decrease);
  - `K_auto = 1 / RawMax` when finite and positive;
  - `K_norm = K_fix * K_auto`;
  - recompute `dt`.
- The raw maximum includes a safety term for reverse/back-jump probability; use the original conservative bound
  or document the chosen bound.
- At completion:
  - reset counters, histograms, trackers, and simulated time;
  - clear the pre-run flag;
  - add overshoot (`pre_run_cycles - pre_run_goal`) to the main goal;
  - save `prerun.mcs` unless `NoSaving`.
- If `PreRunMcsp * mobile_count < 100`, use a chunk size of 1 and log a warning to avoid the original hang.
- A pre-run of 0 disables normalization; $K_{norm} = K_{fix}$.

### 8. Main loop, blocks, and aborts

- `total_goal = pre_run_goal + target_mcsp * mobile_count`, rounded up to a multiple of 100.
- `cycles_per_block = total_goal / 100`; the round-up makes it at least 1. A zero total is rejected at
  initialization with exit 12.
- Each block runs its cycles, then saves state unless `NoSaving`, prints statistics, checks aborts, and reports
  progress.
- Aborts:
  - `mcs >= main_goal` → completed;
  - wall time over `time_limit_s`, checked after at least 1 s → timeout;
  - MCS/s below `min_success_rate` → rate abort. This deliberately defines the rate as MCS/s, correcting the
    original cycles/s comparison;
  - cancellation token → cancelled;
  - NaN energy or invalid state → error.
- Abort checks occur between blocks, allowing up to one block of overshoot; this is documented and tested.
- The main loop must not allocate; statistics use preallocated buffers.

### 9. Resume and completion

- If `run.mcs` exists and is complete, return `AlreadyCompleted` with its distinct exit code and message.
- If `prerun.mcs` exists, resume the pre-run or move to the main run according to flags.
- Resume restores lattice and environment state, counters, trackers, histograms, RNG state, simulated time,
  $K_{norm}$, `RawMax`, and `K_fix`. Never reset `RawMax` on resume.
- Validate the state against the package and job: the `.mcs` parameterized `modelSignature`, `seedHash`, job id,
  kind, dimensions, counts, and the re-derived mobile mapping. There is no lattice-signature validation: the
  `.mcs` has no lattice signature field, and the state-package binding is the parameterized signature plus the
  seed hash. Do not invent one.

### 10. Determinism

- Use one RNG stream seeded from the job seed with domain separation.
- Draw order per cycle:
  1. `next_bounded(selectable_count)` for selection;
  2. optional `next_f64` for the frequency pre-check;
  3. optional `next_f64` for acceptance.
- No other RNG calls occur in the cycle.
- Pool iteration order and link order are deterministic; floating-point operation order is fixed and FMA
  contraction is avoided.
- Same package, binary, platform, and seed produce identical state content (lattice, counters, trackers, RNG,
  time). Provenance timestamps may differ.

## Interfaces and contracts

- Consumes `SimulationContext` from spec-14: `SelectableJumpCount`, `resolve_node`, pool repair, state
  application, `normalization.nu_max`, `K_fix`, `RawMax`, trackers, and counters.
- Consumes `EnergyEngine` and `TransitionEnergies` from spec-15 without owning a second mutable view.
- Emits `KmcOutcome` per cycle and `KmcSummary` at completion; all six outcomes are part of the observable
  contract.
- Writes `run.mcs`/`prerun.mcs` through the state writer of spec-18 and uses its metadata for resume validation.
- Exit codes: 0 completed, 12 model/data inconsistency, 13 numerical failure, 14 aborted by limit, 15 cancelled,
  16 I/O error, 18 already completed.
- `run_cycle` is allocation-free and has a fixed RNG draw order; this is a testable performance and determinism
  contract.

## Acceptance criteria

- A single-barrier system reproduces the analytic residence time within 1 %.
- A 3-site migration runs to completion and conserves mass and charge.
- The exact per-direction occupation precheck rejects a deliberately invalid state particle at the selected
  direction's path position; void is exempt; a rule valid only along its own direction is accepted.
- All six outcomes are exercised by targeted fixtures.
- Normalization converges and $K_{norm}$ is stable.
- Pre-run reset zeroes time, counters, and trackers but preserves `RawMax`.
- Abort conditions trigger at the expected boundaries, including one-block overshoot.
- Resume from `prerun.mcs` continues correctly and preserves `RawMax`.
- The same seed produces identical counters and state across runs and platforms.
- The cycle loop performs no heap allocation.

## Test strategy

| Test | Assertion |
| --- | --- |
| KMC property | Accepted sequences preserve mass/charge and never yield negative time |
| Acceptance | A real package runs a short KMC job within analytic toy selection/time bounds |
| Residence time | Matches $1/(\nu \exp(-\Delta E/kT))$ |
| Selection | Uniform over directions; pool updates are correct |
| Occupation precheck | Exact rule/direction check; void exempt; own-direction-only rule accepted; mismatch exits 12 |
| Outcomes | Forced barriers produce each of the six outcomes |
| Normalization | `K_auto`, `K_fix`, and combined behavior |
| Pre-run | Reset plus `RawMax` preservation |
| Time | `dt` and total time for a known system |
| Aborts | MCSP, timeout, rate, cancellation |
| Resume | State and counters restored, `RawMax` preserved |
| Determinism | Identical trace and counters for a seed |
| Conservation | Mass and charge after every accepted step |
| Allocation | Cycle loop allocation count remains zero |

## Dependencies

- Depends on spec-14 for the simulation context, pools, selection count, and node resolution.
- Depends on spec-15 for transition energies and field terms.
- Depends on spec-18 for trackers, histograms, statistics, and `.mcs` persistence.
- Consumes the package/job contract in [`data-contracts.md`](data-contracts.md) and the solver architecture in
  [`../development/solver-architecture.md`](../development/solver-architecture.md).
- Constrains spec-19 (CLI/HPC) and spec-20 (evaluation).
- Open question: the exact conservative reverse-jump safety term in `RawMax` may be chosen during implementation
  as long as normalization remains monotone and the analytic tests pass.

## Risks

| Risk | Mitigation |
| --- | --- |
| Normalization/time-step mismatch | Analytic tests and per-cycle trace |
| Selection bias | Uniform-direction tests and long-run statistics |
| Outcome ordering drift | Explicit state machine and forced-barrier fixtures |
| Pre-run edge cases | Chunk-size floor and zero/very-small pre-run tests |
| Abort overshoot | Document and test block boundaries |
| Resume corruption | Signature, seed-hash, count, and mobile-mapping validation |
| Borrow conflicts with the energy engine | Short-lived reborrow instead of storing a second engine |
| Numerical drift over long runs | Compensated time sum and fixed operation order |
