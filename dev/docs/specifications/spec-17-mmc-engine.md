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
  `|LatticeEnergy * AbortTolerance| >= |CurrentSum|`. `AbortSequenceLength` and `AbortSampleInterval` were unused.
- Counters per start particle: skip, MCS, rejection, site blocking, unstable start, unstable end.
- Known quirks: no pre-run, no time, subtle abort-buffer semantics, and no energy trace in the state by default.

## Design

### 1. Engine API

```rust
pub struct MmcEngine<'a> {
    ctx: &'a mut SimulationContext,
    energy: EnergyEngine<'a>,
    stats: StatisticsCollector,
    break_check: BreakCheck,
}

pub enum MmcOutcome {
    Accepted { delta_energy: f64 },
    Rejected,
    SiteBlocked,
}

impl MmcEngine<'_> {
    pub fn run(&mut self, cancel: &AtomicBool, progress: &mut dyn ProgressSink) -> Result<MmcSummary>;
    pub fn run_cycle(&mut self) -> MmcOutcome;
}
```

- `run_cycle` is deterministic and allocation-free.
- `run` handles blocks, break checks, aborts, statistics, and state saving.

### 2. Selection and path

- Draw a uniform direction from the selectable pool using the KMC selection rules.
- Draw a uniform offset cell index over all supercell cells: `rng.next_bounded(cell_count)`.
- `p0` is the selected position.
- `p1 = trim(offset_cell, target_sublattice_from_direction)`.
- If `p0 == p1`, the exchange is a no-op and counts as rejected; no state changes are applied.
- Build the two-site state code from current particles. Rule lookup is by `StateCode0`; no rule means
  `SiteBlocked`.

### 3. Energy and acceptance

- $S_0 = E[p_0][code0_0] + E[p_1][code0_1]$.
- Compute $S_2$:
  - if `p0` and `p1` are within interaction range and linked in both directions, apply both position deltas, read
    $S_2$, then restore the backups;
  - otherwise compute each position's energy after its own particle change independently, with no cross-term.
- $\Delta = S_2 - S_0$.
- Accept when $\Delta \le 0$ or `rng.next_f64() < exp(-delta)`.
- There is no electric field, no normalization, and no S1.
- The pair/cluster delta logic is the same code KMC uses (spec-15).
- Metropolis criterion: $P_{accept} = \min(1, \exp(-(E_{new} - E_{old})))$.
- Proposal symmetry: exchanging A at `p0` with B at `p1` must have the same proposal probability as the reverse
  exchange. The uniform-direction plus uniform-offset scheme must be tested for symmetry.
- For a two-state system with degeneracy $g$, the equilibrium occupation ratio is
  $(g_{new}/g_{old}) \exp(-\Delta E/kT)$. The rule/selection must account for degeneracy; if it does not, the
  actual ratio is documented and tested. The acceptance boundary uses one consistent convention.

### 4. State application

On accept:

- swap or assign particles at `p0` and `p1`;
- update flags, tracker ids (MMC keeps counters but no mobile trackers), and pool membership;
- apply energy deltas to all linked neighbors;
- update cluster codes;
- update lattice energy by `delta`;
- increment counters and append `delta` to the break-check window.

Update order is fixed and deterministic. If positions coincide or particles are identical, no state changes; count
the cycle as rejected.

### 5. Break check

- Goal: stop when the system reaches thermal equilibrium or a user-defined sample indicates it.
- Configuration:
  - `break_tolerance` (relative energy tolerance; 0 disables);
  - `break_sample_length_mcsp`: MCS in a sample window;
  - `break_sample_interval_mcsp`: MCS between checks;
  - `result_sample_mcsp`: how often to write an energy sample.
- Maintain a fixed ring buffer of accepted $\Delta E$ values for the current window. At the end of a window,
  `sum = Σ ΔE` in eV; if `|lattice_energy_ev * tolerance| >= |sum|`, declare equilibrium and stop; otherwise
  start a new window.
- Preserve the original inequality and document the sign convention.
- **Zero-energy guard:** if `|lattice_energy_ev|` is below a small floor (default $10^{-12}$ eV, configurable),
  skip the break check for that window and log a one-time warning. Otherwise a zero-energy lattice would declare
  equilibrium immediately. This is a deliberate, documented deviation; normal non-zero-energy behavior is
  unchanged.
- `break_sample_interval` controls check frequency; zero checks every window.
- Emit an `EnergySample` (MCS, lattice energy, mean accepted $\Delta E$) for the result state and plots.
- The break check must not allocate per cycle; size the ring buffer at initialization.

### 6. Blocks, goals, and aborts

- Goal: `target_mcsp * mobile_count` accepted swaps, rounded up to a multiple of 100.
- `cycles_per_block = max(1, total_goal / 100)`.
- Each block runs cycles, saves state unless `NoSaving`, prints statistics, checks aborts, and reports progress.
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

- Per-particle counters: attempts, accepted, rejected, blocked, start-unstable, end-unstable. The last two remain
  zero for MMC but keep the same layout for the result reader.
- Lattice energy, mean energy, acceptance rate, and energy samples.
- No conductivity, mobility, or diffusion output because there is no time or field.
- Print the same `<STATISTICS_DUMP>` structure as KMC where fields apply, using `n/a` for KMC-only values.

### 8. Determinism

- Draw order per cycle:
  1. `next_bounded(selectable_count)` for direction/pool selection;
  2. `next_bounded(cell_count)` for the offset cell;
  3. optional `next_f64` for acceptance, only when $\Delta > 0$.
- No other RNG calls. Pool iteration and link order are deterministic.
- The same seed produces the same trajectory and counters.

## Interfaces and contracts

- Consumes `SimulationContext` (spec-14) for pools, `resolve_node`, state application, counters, and energy
  hooks; consumes `EnergyEngine` (spec-15) for two-site energies and deltas.
- Emits `MmcOutcome` per cycle and `MmcSummary`; `Accepted` carries the delta used by the break check.
- Writes an MMC `.mcs` through spec-18 with no KMC fields; the reader treats missing KMC fields as empty.
- The abort reason `EquilibriumReached` is distinct from `Completed` in the statistics dump and `solver.json`.
- No simulated time is written and no normalization factor exists; evaluation must treat MMC transport values as
  `n/a`.
- Exit codes follow the solver table: 0, 12, 13, 14, 15, 16, 18.

## Acceptance criteria

- A two-state system converges to the expected Boltzmann ratio.
- A small Ising-like lattice reaches the known ground state at low temperature.
- Detailed balance holds for random pair exchanges.
- The break check stops a converging system at the configured tolerance.
- A zero or near-zero lattice energy does not cause immediate false equilibrium; the guard logs a warning.
- MMC state files contain lattice and counters only, with no time or KMC trackers.
- The same seed produces identical trajectories.
- The cycle loop performs no heap allocation.
- Acceptance rate and energy trace are physically sensible across temperatures.

## Test strategy

| Test | Assertion |
| --- | --- |
| MMC property | Detailed balance across random two-state gaps and temperatures |
| Acceptance | A real ceria MMC run reaches the expected energy distribution on a small system |
| Boltzmann ratio | Two-state occupation versus $\exp(-\Delta E/kT)$ |
| Detailed balance | Forward and reverse transition rates agree |
| Ground state | Low-temperature convergence to the known state |
| Break check | Stops at tolerance; zero-energy guard prevents immediate abort; no false positive on a flat landscape |
| Energy conservation | Incremental lattice energy equals full recomputation |
| State file | MMC layout and offsets; KMC fields absent |
| Determinism | Identical trace for a seed |
| Boundaries | Same position, identical particles, zero delta |
| Allocation | Cycle loop allocation count remains zero |

## Dependencies

- Depends on spec-14 for the simulation context and pools.
- Depends on spec-15 for two-site energies and the shared pair/cluster delta logic.
- Depends on spec-18 for counters, energy samples, and `.mcs` persistence.
- Shares the `SimulationContext` and state machinery with spec-16 but keeps a separate engine and no time/field
  concepts.
- Open question: degenerate-state proposal handling is tested against the actual ratio; if the first release does
  not weight by degeneracy, the deviation is documented rather than silently corrected.

## Risks

| Risk | Mitigation |
| --- | --- |
| Proposal asymmetry | Explicit forward/reverse rate tests |
| Break check too aggressive | Configurable tolerance/interval and tests |
| Energy drift | Incremental versus full recomputation checks |
| Degeneracy mishandled | Document and test occupation ratios |
| MMC/KMC code divergence | Shared energy/state/pool code with separate engines |
| Abort-buffer ambiguity | Fixed ring buffer and explicit window semantics |
