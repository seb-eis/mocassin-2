# 0022 — MMCFE Schedule, Acceptance, and History Contract

- **Status:** Accepted
- **Date:** 2026-12-27
- **Owner:** Sebastian Eisele
- **Supersedes:** —

## Context

The original MMCFE extension (`MmcfeExtension.c`, `MainRoutines.c`, `MmcfeEnergyEvaluator.cs`) is a
simulated-annealing MMC routine over an alpha schedule that logs energy histograms and resumes from a database.
The clean-break implementation in spec 19 slice 19D stores raw histograms and a new `log_dos` estimate in the
versioned `<p>-mmcfe.db` schema (data-contracts §5.4), exposes the acceptance scale and completion ownership
through the v1 extension seam, and rejects legacy `mmcfelog.db` and discovery mechanisms.

Several original implementation details are either unsafe as a durable contract or differ from the new clean
MMC rule: the original averaged a ring buffer of at most 100,000 relax energies, drew an acceptance random
number unconditionally for every rule-evaluated cycle, accepted negative `alphaMin` and zero relax/log cycle
counts without caps, used a `<= alphaMax + 1e-6` loop with endpoint drift, and had no `log_dos` field. Leaving
these differences only in a deleted design note would violate the project rule that scientific behaviour is
never silently corrected. This record makes the choices durable before implementation.

## Decision

The MMCFE v1 contract is the one in spec-19 §6.1 and data-contracts §5.4:

- **Exact relax mean.** For each alpha point, the relax-phase center is
  `round(exact sum / count of post-cycle lattice energies over all relaxCycles non-blocked cycles)` using
  Rust `f64::round`. It is not the original `min(relaxCycles, 100000)` ring-buffer average.
- **No acceptance draw when `Δ_eff <= 0`.** The acceptance scale is `Δ_eff = alpha * (S2 - S0)` in `kT_job`.
  When `Δ_eff <= 0` the exchange is accepted without calling the RNG; otherwise one `next_f64()` draw is taken
  and compared with `acceptance_exponential(Δ_eff, use_fast_exp)`. This matches the spec-17/19C MMC rule and
  differs from the original unconditional draw per rule-evaluated cycle. At `alpha = 0` every non-blocked
  exchange is accepted with no draw.
- **Alpha range, cycles, caps, and endpoint.** `alphaCount` is the number of intervals giving `alphaCount + 1`
  points `alpha_i = alphaMin + i*(alphaMax-alphaMin)/alphaCount`, with the final index set exactly to
  `alphaMax`. Validation requires finite `0 <= alphaMin < alphaMax <= 1`, `1 <= alphaCount <= 1000`,
  `1 <= relaxCycles`, `1 <= logCycles <= i64::MAX`, `1 <= histogramSize <= 100000`, finite
  `histogramRange > 0`, and `(alphaCount + 1) * histogramSize <= 10_000_000`. The original accepted negative
  `alphaMin`, zero cycle counts, and unbounded sizes and used a tolerance loop.
- **`log_dos` convention.** For each alpha row, `log_dos[b] = ln(histogram[b]) + alpha_i * E_b / (k_B T_job)`
  for occupied bins and `-inf` for empty bins, with left edge `E_b = min + b*step` and `k_B = 8.617333262e-5`
  eV/K. The raw histogram is authoritative; occupied-bin `log_dos` values must be finite. Non-finite energies,
  relax sums, derived bounds/width/step, or occupied-bin log values fail the schedule with exit 17.
- **Completion and break setting.** MMCFE owns run completion through the 19C MMC completion controls; nonzero
  job `break_tolerance` with active MMCFE is rejected with exit 17. A completed `.mcs` below the normal MMC
  target is accepted as completed only on a normal run with active MMCFE and a matching completed `mmcfe.db`;
  `--validate-only` cannot select extensions and uses the default rule.
- **No-state split.** Authored `NoSaving` suppresses `.mcs` writes only and still allows resume reads; CLI
  `--no-state` starts fresh with no `.mcs`/`mmcfe_resume` read or write and rejects an existing `mmcfe_runs` row
  for the job with exit 12.

## Consequences

### Positive

- The history/schedule contract is deterministic, bounded, and testable from the stored rows without a hidden
  ring buffer or endpoint tolerance.
- No acceptance RNG is consumed for non-positive `Δ_eff`, matching the new MMC engine's documented draw rule
  and making `alpha = 0` draw-free.
- The raw energy histogram and derived `log_dos` have explicit definitions, lengths, and failure modes.
- The deliberate differences from the archived original are recorded where future implementers and
  reviewers will find them after the design note is deleted.

### Negative

- Relax centers can differ slightly from an original run whose relax phase exceeded 100,000 cycles, because the
  original averaged only a bounded recent ring; results intended to match original trajectories should not be
  compared cycle-for-cycle.
- The acceptance RNG sequence differs from the original whenever a rule-evaluated cycle has `Δ_eff <= 0`.
- Alpha schedules authored with negative `alphaMin` or zero cycles are rejected instead of run.
- The new `-inf` entries in `log_dos` require readers to treat non-finite bins as empty and use the histogram
  for analysis.

### Neutral

- The alpha grid still has `alphaCount + 1` points and the original default values (`histogramSize=10000`,
  `histogramRange=100`, `alphaCount=50`, `alphaMin=0`, `alphaMax=1`, `relaxCycles=20,000,000`,
  `logCycles=100,000,000`); only the endpoint is set exactly.
- These choices do not change the Boltzmann/Valleau-Card free-energy definition; evaluation (spec 20) consumes
  the stored histograms and `log_dos` under its own normalization.

## Alternatives

- **Replicate the original 100,000-entry relax ring.** Rejected: it adds a large resume payload or a hidden
  history dependency, and the intended quantity is the relax-phase mean energy; the exact sum/count mean is
  deterministic and stateless to resume.
- **Always draw acceptance RNG as in the original.** Rejected: it would consume draws for `Δ_eff <= 0` and
  contradict the settled MMC draw rule (spec-17) and the extension determinism contract; cycle-indexed
  parity with the original is not a goal.
- **Accept the original validation ranges and tolerance endpoint.** Rejected: negative alpha, zero cycle
  counts, and unbounded histogram/alpha sizes are unsafe for a resumable database and an infinite/zero loop;
  the endpoint tolerance creates off-by-one alpha grids.
- **Store only histograms and compute `log_dos` in evaluation.** Rejected for v1 because data-contracts §5.4
  includes both columns and evaluation/UI can consume a consistent stored estimate; keeping the histogram
  authoritative preserves the raw data.

## References

- Specification: [`spec-19-solver-cli-hpc-and-extensions.md`](../specifications/spec-19-solver-cli-hpc-and-extensions.md)
  §6.1 and [`spec-17-mmc-engine.md`](../specifications/spec-17-mmc-engine.md) §3/§8.
- Data contract: [`data-contracts.md`](../specifications/data-contracts.md) §5.4.
- Parity matrix: [`parity-matrix.md`](../specifications/parity-matrix.md) §7.
- Original behavior checked in the archived original `src/McSolver/Extensions/MmcfeExtension.c`,
  `src/McSolver/Libraries/Simulator/Logic/Routines/MainRoutines.c`, and
  `src/ModelBuilder/Mocassin.Tools.Evaluation/Custom/Mmcfe/MmcfeEnergyEvaluator.cs`.
