# 0017 — Retire persisted reviews

- **Status:** Accepted
- **Date:** 2026-12-06
- **Owner:** Sebastian Eisele
- **Supersedes:** 0016 (the persisted-review and second-reviewer extras only)

## Context

ADR 0016 adopted the streamlined workflow but left an optional `persisted-review` extra: the reviewer's working
document was copied verbatim into `dev/docs/reviews/<slug>.md` and committed as a second immutable review artifact.
In practice that copy became boilerplate. It duplicated the working review, needed its own commit, `[skip ci]`
requirement, one-file rule, and add-only rule, and accumulated until an owner-approved cleanup was needed. The merge
commit already records the change, the owner approval, the gate result, and the reviewed SHA.

## Decision

- **One working review.** Every non-docs-only change gets one fresh completion review at
  `.tmp/reviews/<slug>.md`. It stays untracked and local.
- **No committed record.** No `dev/docs/reviews/` file is created, added, or edited. The `persisted-review` and
  `second-reviewer` extras are retired; `Extras` allows only `design-review` and `platform-ci`.
- **`Reviewed`.** Every non-docs-only merge after this ADR uses `Reviewed` equal to the second parent. The
  historical persisted merge `2305e71` predates the retirement and keeps its legacy completion-block pin; the legacy
  persisted-record validation remains in `check_record_history.py` only for historical merges scanned in `--range`
  mode.
- **Durable artifacts.** The merge commit is the durable artifact. The working review is the reviewer's evidence
  while the change is open; it is not history. A design note under `design-review` is frozen, reviewed, and deleted
  before the merge, so only branch history and the merge commit survive.
- **One-time removal.** The single existing record `dev/docs/reviews/16-kmc-engine.md` is deleted in this change. Its
  text remains in git history. No placeholder is created. The checker allows exactly that path to be deleted once,
  only by the change that adds this ADR; it rejects any other review-path deletion and any addition or edit, and a
  non-legacy merged tree must contain no `dev/docs/reviews/` file.
- **Enforcement.** `check_record_history.py` rejects the retired extras and any review-path addition or edit in
  `--branch` and `--message` mode; in `--range` mode it keeps the legacy shape for merges that predate this change.
  The hooks keep the direct-`main` block and the reviewed-merge `[skip ci]` rule.

## Consequences

### Positive

- One review artifact instead of two, so the working review and the merge commit cannot drift apart.
- Less boilerplate: no copy commit, no `[skip ci]` record commit, and no one-file or add-only record rule.
- The durable decision and the reviewed SHA stay in the merge commit.

### Negative

- The review evidence is not portable to a fresh clone. It was already unverifiable, and the owner accepts that the
  merge commit pins only the reviewed SHA.
- A historical persisted merge is accepted by the range scan, so the checker keeps legacy code for that path.

### Neutral

- `design-review` stays a working-only extra; it still freezes a note before implementation and deletes it before
  merge.

## Alternatives

- **Keep persisted reviews.** Rejected: the copy was boilerplate and the cause of the cleanup this change performs.
- **Keep persistence but make it opt-in with a lighter format.** Rejected: two copies still drift and still need
  their own rules; the merge commit already carries the durable facts.
- **Drop the completion review entirely.** Rejected: a fresh review still catches defects before merge; only the
  committed copy is retired.

## References

- Superseded decision: [0016](0016-adopt-streamlined-workflow.md).
- Process rules: [`reviews.md`](../process/reviews.md), [`workflow.md`](../process/workflow.md).
