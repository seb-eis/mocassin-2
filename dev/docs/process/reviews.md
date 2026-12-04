# Reviews

The default change has one working completion review and no committed review artifact. A review becomes durable
only when the owner asks for it through an extra. Design review is also an extra, not a default gate.

## 1. The working review

- **Required.** Every non-docs-only change gets one fresh completion review before owner approval. A docs-only
  change gets no review.
- **Scope.** The review covers the frozen commit and its diff from the merge base, the tests and documentation that
  diff changes, and the rules those changes state. Every other path is out of scope; a pre-existing defect is
  reported only when the change depends on it or makes it worse, and then in one line.
- **Brief.** The lead gives the reviewer the frozen commit, the diff from the merge base, the changed paths and the
  normative pages the diff changes, the tests the diff adds or changes, the builder's evidence, the proposed
  `Extras`, and the design note and verdict when `design-review` applies. The brief also gives three to five neutral
  risk questions the review should answer, and the prior working document and the delta for a later round. It never
  names a desired verdict.
- **Depth.** A gate, checker, hook, permission rule set, or security control gets a deep review: adversarial cases,
  a patched copy to prove a new test fails without its guard, and at most one live probe where static evidence cannot
  settle a permission question. A prose or instruction change to a role-binding file is a standard review; only a
  change to its permission rules is deep. Ordinary code, tests, and process pages get a standard review: the diff,
  the changed tests, the changed statements, and one gate run. A Minor or Note is evidenced from the code and the
  rule; it does not justify a scratch reproduction, a clone, or a mutation run.
- **Working document.** The reviewer writes `.tmp/reviews/<slug>.md`. `.tmp/` is ignored by git, so the working
  document is uncommitted by default and the repository stays clean.
- **Portability.** The working document survives a context reset on the same machine. It is not portable to a fresh
  clone and is not part of history.
- **Verdict.** A completion review returns `pass`, `pass-with-notes`, or `changes-required`; a design review returns
  `pass` or `changes-required`. A Blocker or Major blocks.
- **Default override.** A default `changes-required` is advisory to the owner, who may still approve the merge. The
  approval is the explicit override. A persisted `changes-required` blocks.
- **Residual risk.** Freshness, independence, the findings, and the verdict are unverifiable. `Reviewed` proves only
  the claimed frozen SHA. Use `persisted-review` when the evidence matters.

## 2. Findings and verdicts

- **Axes.** Every finding is labelled `Spec` or `Standards`.
- **Severity.** A Blocker is a correctness, safety, contract, acceptance, or missing-gate failure; a Major is a
  material quality, evidence, documentation, or maintainability failure; a Minor is a small defect; a Note is an
  observation.
- **Blocking.** Blocker and Major block. Minor and Note do not buy another review round.
- **Persisted verdict.** In a persisted record, every completion block must be passing and every design block must
  be passing. There is no waiver trailer and no waiver-ID match in this revision; a persisted `changes-required`
  simply blocks.
- **Stop rule.** A round ends when no Blocker or Major remains. Finish the findings already open, but do not open a
  new line of investigation for a Note, and prefer one demonstrated finding over three speculative ones.

| Severity | Meaning | Blocks a default merge | Blocks a persisted merge |
| --- | --- | --- | --- |
| Blocker | Correctness, safety, contract, acceptance, or missing-gate failure | Owner may override | Yes |
| Major | Material quality, evidence, documentation, or maintainability failure | Owner may override | Yes |
| Minor | Small defect or hygiene issue | No | No |
| Note | Observation | No | No |

| Verdict | Meaning |
| --- | --- |
| `pass` | No Blocker or Major |
| `pass-with-notes` | No Blocker or Major; notes accepted |
| `changes-required` | A Blocker or Major remains; advisory by default, blocking when persisted |

## 3. Extras

`Extras` is `none` by default. The canonical order is `design-review`, `persisted-review`, `second-reviewer`,
`platform-ci`.

| Value | Applies when | Adds |
| --- | --- | --- |
| `design-review` | The owner explicitly requests a design gate | `dev/docs/design/<slug>.md`, frozen before implementation, freshly reviewed, deleted before merge; with `persisted-review` a design block, otherwise working-only |
| `persisted-review` | The owner wants durable evidence | The working document copied verbatim to `dev/docs/reviews/<slug>.md` |
| `second-reviewer` | Extra assurance | A second fresh completion reviewer on the same `Reviewed` commit; requires `persisted-review` |
| `platform-ci` | A platform run is needed | One manual dispatch on the branch; the `platform-ci:<targets> -> pass` entry appears in `Verified`; no new job |

`design-review` and `persisted-review` combine: the persisted record has a design block and a completion block.
Without persistence, the design note's commit survives only in branch history and the review is working-only.
`platform-ci` combines with any value. `second-reviewer` is deliberately not available ephemerally: without a
tracked record the two labels cannot be checked.

## 4. Design review

- **Note.** `design-review` writes `dev/docs/design/<slug>.md` and freezes it before any implementation commit.
- **Review.** A fresh reviewer checks that contracts are resolved, acceptance is testable with named evidence,
  non-goals and irreversible decisions are explicit, scope fits one change, and risks have owners.
- **Fix.** A Blocker or Major is fixed at a new frozen design commit and a fresh review.
- **Delete.** The builder deletes the design note before the merge. The merged tree has no `dev/docs/design/` file.
- **Persist.** With `persisted-review`, the record's design block names the note and its frozen commit; the checker
  requires the note at that commit. A persisted design `changes-required` blocks.
- **ADR.** A hard-to-reverse decision is recorded in `dev/docs/adr/` as a new or superseding ADR.

## 5. Persisted record format

```text
# Review: <slug>
Change: change/<slug>
## Design review
Frozen commit: <40-hex> | Design note: dev/docs/design/<slug>.md | Reviewer: <label> | Verdict: <pass|changes-required>
## Findings
| ID | Axis | Severity | Finding | Evidence |
## Evidence
## Completion review
Frozen commit: <40-hex> | Reviewer: <label> | Verdict: <pass|pass-with-notes|changes-required>
## Findings
| ID | Axis | Severity | Finding | Evidence |
## Evidence
```

The design block appears only with `design-review`; the completion block always appears. The working document may
use the same shape. The Findings table has `ID`, `Axis`, `Severity`, `Finding`, and `Evidence` columns.

## 6. Persistence rules

- **Copy only.** The builder or lead copies the reviewer's working document verbatim to `dev/docs/reviews/<slug>.md`,
  never altering reviewer text. The lead's tracked-path allowance is copy-only.
- **One file, one commit.** The copy is committed alone with `[skip ci]`. A commit that mixes the record with
  another file is invalid.
- **Presence.** No `dev/docs/reviews/<slug>.md` may exist for a merge that does not declare `persisted-review`. A
  declaring merge adds exactly that file, which must be new at the first parent; an existing record for the same
  slug is never updated, and no other `dev/docs/reviews/**` path may change.
- **Immutability.** A merged persisted record is never edited or deleted. A correction is a new change and, if the
  owner asks for persistence, a new record. A strict revert of a record-bearing merge is the only removal.
- **On demand.** `dev/docs/reviews/` is created only for `persisted-review`. There is no tracked placeholder.

## 7. Sequence

1. The builder implements, merges current `main`, runs `./tools/verify.sh all --require`, and freezes.
2. The lead spawns one fresh completion reviewer with the §1 brief.
3. The reviewer writes `.tmp/reviews/<slug>.md` and returns the verdict.
4. A blocking finding means a new commit, a new freeze, and a fresh review; the new reviewer gets the prior working
   document and the delta (§1). A default `changes-required` may be overridden by the owner.
5. With `persisted-review`, the builder or lead copies the document verbatim and commits only that file `[skip ci]`.
6. The owner approves; the lead writes the message and runs `check_record_history.py --branch --message` before the
   merge.

## 8. Removed guards

This revision removes the waiver trailer and waiver-ID matching, append-only numbered rounds, the post-freeze header
delta, and the change header. The losses are accepted: a default working review is unverifiable, a default
`changes-required` is advisory, and `design-review` without persistence leaves only the trailer. The controls are
the owner's judgement, `persisted-review` when evidence matters, and the merge grammar's `Reviewed` pin.
