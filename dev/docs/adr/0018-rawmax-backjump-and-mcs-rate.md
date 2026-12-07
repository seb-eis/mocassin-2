# 0018 — Preserve the KMC RawMax back-jump rule and abort on MCS/s

- **Status:** Accepted
- **Date:** 2026-12-06
- **Owner:** Sebastian Eisele
- **Supersedes:** —

## Context

The KMC pre-run derives the automatic normalization from the largest raw jump probability observed on an
energy-evaluated attempt. The original solver's `UpdateMaxJumpProbabilityBackjumpSafe` returns immediately when
the forward raw probability exceeds the jump-limit constant, folds the forward probability into `RawMax`, and then
folds `exp(-b10)` only when `b01 < b10`. `RawMax` feeds `K_auto = 1 / RawMax`, `K_norm = K_fix · K_auto`, and
`dt`; changing the rule therefore changes every simulated time and transport observable.

The original rate abort in `UpdateAndEvaluateRateAbortConditions` compares the run's **cycle rate** (cycles/s)
with the job's `MinimalSuccessRate`. The job setting is named as a success rate, and a rejected or skipped cycle
still advances time and consumes attempts but does not advance the accepted state. A cycles/s comparison can
therefore stay high while the physical simulation has stopped making accepted progress.

Spec-16 §7 states the exact RawMax rule and §8 states the MCS/s rate abort. The owner approved both corrections
before the slice-2 implementation. This record makes the decision durable because reversing either would change
the scientific trajectory and the run contract.

## Decision

- **Keep the original RawMax control flow exactly.** On every energy-evaluated pre-run cycle (accepted, rejected,
  start-unstable, or end-unstable; not skipped or blocked):
  1. compute `raw_forward = acceptance_exponential(b01, use_fast_exp)`;
  2. if `raw_forward > 1.0`, return without updating `RawMax`; the reverse term is not reached;
  3. otherwise set `RawMax = max(RawMax, raw_forward)`;
  4. then, if `b01 < b10`, set `RawMax = max(RawMax, acceptance_exponential(b10, use_fast_exp))` — the
     kernel is `exp(-barrier)`, so this is the reverse `exp(-b10)` term.
- `RawMax` is monotone, is updated only during the pre-run, is preserved through the pre-run reset, and is
  restored unchanged on resume. The main run never updates it.
- **Preserve the early return and the reverse branch.** The early return is the original over-normalization guard:
  a probability above one must not be used to normalize the acceptance comparison. The reverse branch is part of
  the same original guard. Under `b01 < b10` the reverse value is dominated by the forward value already folded in,
  so the branch is observationally stable in exact arithmetic; keeping it preserves the original control flow
  without inventing a corrected rule.
- **Abort on MCS/s.** With `min_success_rate = Some(rate)`, `rate > 0`, and `elapsed > 0`, abort when
  `cumulative_mcs / elapsed < rate`. `mcs` and `elapsed` are run-wide and cumulative, so the pre-run is in both
  the numerator and the denominator. The abort reason is `"rateLimit"` and the exit code is 14.

## Consequences

### Positive

- The normalization and time-step semantics remain the original's; same-host trajectories are not silently moved
  by a "fixed" back-jump rule.
- The rate abort measures accepted physical progress, not attempt churn, and uses the same run-wide basis as the
  ETA.
- The rule and the unit are pinned by tests: a forward value above one leaves `RawMax` unchanged, a finite
  forward value and the `b01 < b10` reverse case follow the stated order, and a rate threshold between the MCS/s
  and cycles/s values aborts only on MCS/s.

### Negative

- A high-rejection or high-skip run can abort where the original cycles/s comparison would have continued. That is
  the intended correction, not a regression.
- The reverse branch is mathematically redundant under the stated ordering. It is retained deliberately for exact
  original parity; a future change to the branch would need a new owner decision and a superseding ADR.

### Neutral

- `RawMax` remains a preserved resume value; the pre-run reset does not clear it.
- The summary and CLI report the rate in MCS/s.

## Alternatives

- **Correct the reverse branch to `b01 > b10`.** Rejected: it would raise `RawMax` in exactly the cases the
  original leaves alone, changing `K_auto`, `K_norm`, `dt`, and every downstream time/transport result. That is a
  scientific change, not a bug fix, and it needs a separate owner decision.
- **Remove the reverse branch as dead work.** Rejected: it is dominated in exact arithmetic, but removing it would
  diverge from the original control flow and the existing package/fixture evidence for no observable gain.
- **Keep the original cycles/s rate abort.** Rejected: it can hide a stalled simulation behind rejected/skipped
  attempts and contradicts the setting's success-rate meaning.
- **Compare main-run MCS over main-run time only.** Rejected: it would make the rate and ETA depend on where the
  pre-run boundary fell and would double-count the reset's cumulative model.

## References

- Specification: [`spec-16-kmc-engine.md`](../specifications/spec-16-kmc-engine.md) §7 (pre-run and
  normalization) and §8 (main loop and aborts).
- Statistical-parity policy: [`0005-statistical-parity-and-rng.md`](0005-statistical-parity-and-rng.md).
- Original control flow: `UpdateMaxJumpProbabilityBackjumpSafe` and
  `UpdateAndEvaluateRateAbortConditions` in the original solver's `MainRoutines.c`.
