# Review: 16-kmc-engine
Change: change/16-kmc-engine
## Design review
Frozen commit: ba0d1fef7768808720536989e77e76dc98bfda1a | Design note: dev/docs/design/16-kmc-engine.md | Reviewer: DeepSeek V4.1 Flash 1017 | Verdict: pass
## Findings
| ID | Axis | Severity | Finding | Evidence |
| --- | --- | --- | --- | --- |
## Evidence
The frozen design commit is `ba0d1fe`; `dev/docs/design/16-kmc-engine.md` is present at that commit, and the implementation branch declares that commit as its design pin.

`./tools/verify.sh docs --require` passed at the frozen design commit (`GATE_DOCS`: `check_docs_links.py` 146 files and `check_doc_math.py` 135 files, plus `git diff --check`). No production code or tests are in the design commit; the change is documentation-only.

The prior round's Blocker and Majors were fixed in the re-freeze and verified against the original solver: the exact `RawMax` early return (B1), the cumulative pre-run overshoot model with `total = initial_total + overshoot` (B2), cumulative MCS/s rate and ETA over the run-wide clock (M1), and the neutral `mocassin-state` reader with the solver-side `FileStateSource`/`ResumeAdapter` and no reverse dependency (M2). The amended specs 06/14/15/16/18/19, `data-contracts.md`, `architecture.md`, `quality-strategy.md`, and `development/solver-architecture.md` agree on the cycle table, cumulative counters, goals, resume hand-off, statistics cap, write policy, and exit 18. No Blocker or Major remains in the design; the completion review is a separate block at the implementation commit.
## Completion review

Frozen commit: cd63d5efc22c509f171607ea6d66bc1f147f4efd | Reviewer: DeepSeek V4.1 Flash 1017 | Verdict: pass

This is the completion review of the slice-1 final commit. The prior reviewed commit is
`df5e50caf1df7b37991ef775222a0699c037d8ca`; the merge base is `244125ad328c8502b0e4cd7cee3c54feb241b5a2`; the
branch was renamed from `change/16-kmc-engine-core` to `change/16-kmc-engine`, so the merge slug now matches the
reviewed design note `dev/docs/design/16-kmc-engine.md` at `ba0d1fe`. The delta is `df5e50c..cd63d5e` (8 files):
the `advance_time` fix, the strengthened and added KMC tests, and the exit-code/duplicate-rule documentation fixes.
I inspected the delta and the new tests, re-checked the prior findings, and ran the affected tests plus the full
local gate. The prior completion review's F0-F5 are resolved and I found no new defect.

## Findings

| ID | Axis | Severity | Finding | Evidence |
| --- | --- | --- | --- | --- |

## Evidence

- Frozen commit: `git rev-parse HEAD` = `cd63d5efc22c509f171607ea6d66bc1f147f4efd`; `git log -1 --format=%P`
  = `df5e50c`; `git merge-base main HEAD` = `244125ad328c8502b0e4cd7cee3c54feb241b5a2`; branch
  `change/16-kmc-engine`; design note at `ba0d1fe` = `dev/docs/design/16-kmc-engine.md`; the design note is absent
  at the tip; no `dev/docs/design`, `dev/docs/reviews`, or `dev/docs/changes` path is present at the tip; the
  working tree is clean.
- `git diff --name-only df5e50c..cd63d5e` = `quality-strategy.md`, spec-13, spec-19, `engine.rs`,
  `kmc_allocation.rs`, `kmc_cycle.rs`, `support/kmc.rs`, and `mocassin-types/src/lib.rs`; `git diff --check` is
  clean. The design note and any existing review record are untouched.
- `cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_cycle --test kmc_allocation`
  passed: `kmc_cycle` 18 passed and `kmc_allocation` 1 passed, including `duplicate_state_codes_resolve_to_the_lowest_rule_id`,
  `a_selectable_count_change_refreshes_dt_for_the_next_cycle_only`,
  `the_compensated_time_sum_matches_the_exact_total_and_beats_the_naive_sum`,
  `the_centered_fixture_rule_is_valid_only_along_its_own_direction`, and the strengthened
  `the_exact_occupation_precheck_rejects_an_invalid_state_particle`.
- `./tools/verify.sh all --require` passed (exit 0, `Merge readiness: OK (HEAD at cd63d5e)`): `GATE_CODE`;
  `GATE_LINT` (`dotnet format`, `cargo fmt --check`, `cargo clippy --workspace --all-targets -- -D warnings`,
  `compileall`); `GATE_TEST` (`dotnet test`, `cargo test --workspace`, `pytest`); `GATE_DOCS` (145 files);
  `GATE_SECURITY` (1853 files); `GATE_DEPENDENCIES` (no manifest changed; audit not required); `GATE_HISTORY`.
  The Rust log shows `kmc_cycle` 18 passed and `kmc_allocation` 1 passed.
- F1 (prior Major, compensated time) is fixed. `KmcEngine` now holds an uncompensated `time_sum` and a separate
  `time_compensation`; `advance_time` calls `neumaier_add` and exposes only `neumaier_total(sum, compensation)` in
  `ctx.time_s`, so the correction is never fed back into the next addition. The 1,000,000-step unit test checks the
  helper against the exact product and the naive sum; the 100,000-cycle engine test runs `run_cycle` and checks the
  exposed `ctx.time_s` against the exact and naive totals. The old double-count produced 100000.0390339622 for
  1,000,000 x 0.1 and 9999.999558525744 for 100,000 x 0.1, both outside the 1e-9 assertion, so the engine test is
  the real regression pin.
- F2 (prior Minor, duplicate wording) is fixed. `quality-strategy` §9.13 now says a legacy duplicate
  `(collection, StateCode0)` keeps the lowest rule id instead of failing and notes that `CMP004` rejects ambiguity
  in newly written packages; the exit ranges are 0/5/10-18 and the §9.13 error list no longer claims duplicate rule
  code is exit 12. This matches spec-16 and data-contracts.
- F3 (prior Minor, duplicate test evidence) is fixed. `duplicate_state_codes_resolve_to_the_lowest_rule_id` uses the
  real populated model through `forced_job`/`minimal_job` (both derive from `populated_kmc` via `one_cell`). It
  asserts rule 0 for the start state 4098 (rules 0/1 duplicate) and rule 2 for the start state 8193 (rules 2/3
  duplicate), so keeping the highest id would fail.
- F4 (prior Minor, test sensitivity) is fixed. The exact-occupation test now sets the rule frequency to 0 with a
  cap of 1.0 and a seed whose pre-check draw is in (0,1), so a wrong occupation-before-frequency order would return
  `Skipped` instead of the expected exit-12 `rule occupation` error. The centered fixture now has a KMC own-direction
  test. The new dt-refresh test asserts the cycle keeps the captured dt while the next dt doubles after the
  selectable count falls from 2 to 1. The allocation proof now also measures a real `StartUnstable` commit path and
  asserts zero allocations.
- F5 (prior Minor, stale exit mirrors) is fixed. `mocassin-types/src/lib.rs` says 0/5/10-18; spec-13 and
  `quality-strategy` say 10-18 with 17/18 reserved for spec-19/spec-16; spec-19 says 10-18 and attributes 17/18
  correctly. The docs-drift test still passes.
- F0 (prior Blocker, record slug) is resolved by the branch rename. The design note at `ba0d1fe` is
  `dev/docs/design/16-kmc-engine.md`, and the merge slug is `16-kmc-engine`. I simulated the final record with the
  design reviewer's block at `ba0d1fe` plus this completion block using the `check_record_history.py` parser for
  slug `16-kmc-engine`; it returns no errors (design `pass`, completion `pass`). This working document intentionally
  has no design block; the design reviewer owns the design block at `ba0d1fe`.
- The original-solver and fixture checks from the prior round still hold: `MainRoutines.c:787-801` scans the active
  collection's rule list and returns the first `StateCode0` match (the lowest id for the checked-in
  `[0,1,2,3]` collection order), and the populated and ceria models carry the duplicate keys 4098/8193 and the
  different charge vectors. The completion commit does not touch the design note, the prior review records, or any
  path outside the delta above.
- No new regression or weakened test found. The existing outcome, frequency, trace, statistics-cap, real-package,
  and allocation tests are unchanged apart from the strengthened exact-occupation test; the new tests are additive
  and pass in the full gate.

## Verdict

`pass` — F0-F5 from the prior completion review are resolved against `cd63d5e`, the new tests are sensitive to the
fixed defects, and the full local gate passes. No Blocker or Major remains.
