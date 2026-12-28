# Reviews

Every non-docs-only change has one working completion review. No committed review record is created, ever: the
working document stays at `.tmp/reviews/<slug>.md` and the merge commit is the durable artifact. Design review is an
extra, not a default gate, and it too is working-only.

## 1. The working review

- **Required.** Every non-docs-only change gets one fresh completion review before owner approval. A docs-only
  change gets no review.
- **Scope.** The review covers the frozen commit and its diff from the merge base, the tests and documentation that
  diff changes, the rules those changes state, and whether the diff matches its declared boundary (single change or
  shard). For a completion review it also checks substantive code documentation and XML comments (no placeholder
  summaries and no new analyzer suppressions added to silence documentation warnings), and enforced formatting and
  structure-policy sanity. Every other path is out of scope; a pre-existing defect is reported only when the change
  depends on it or makes it worse, and then in one line.
- **Brief.** The lead gives the reviewer the frozen commit, the diff from the merge base, the changed paths and the
  normative pages the diff changes, the tests the diff adds or changes, the builder's evidence, the declared
  boundary (a single change with no shard plan, or a shard), the proposed `Extras`, and the design note and verdict
  when `design-review` applies. The brief asks the reviewer to check the documentation and XML-comment, formatting,
  structure-policy, and boundary scope above. The brief also gives three to five neutral risk questions the review
  should answer, and the prior working document and the delta for a later round. It never names a desired verdict.
- **Depth.** A gate, checker, hook, permission rule set, or security control gets a deep review: adversarial cases,
  a patched copy to prove a new test fails without its guard, and at most one live probe where static evidence cannot
  settle a permission question. A prose or instruction change to a role-binding file is a standard review; only a
  change to its permission rules is deep. Ordinary code, tests, and process pages get a standard review: the diff,
  the changed tests, the changed statements, and one gate run. A Minor or Note is evidenced from the code and the
  rule; it does not justify a scratch reproduction, a clone, or a mutation run.
- **Post-merge audit.** When [`workflow.md`](workflow.md) §3 requires an audit, the lead schedules a fresh reviewer
  context to review the merged diff and its specification in shards. It treats `main` as read-only, writes only
  `.tmp/audits/<slug>.md`, creates no committed record, and fixes nothing; it never merges, tags, pushes, or deletes
  a branch. The owner and lead triage the findings, which are fixed in normal sharded branches with completion
  reviews. It is not a completion review and adds no gate or job.
- **Working document.** The reviewer writes `.tmp/reviews/<slug>.md` (or `.tmp/audits/<slug>.md` for a post-merge
  audit). `.tmp/` is ignored by git, so the working document is uncommitted and the repository stays clean.
- **No committed record.** The reviewer, builder, and lead never copy a review or audit working document into the
  tree. No `dev/docs/reviews/` path is added or edited, and no placeholder is created; the one-time deletion of
  `dev/docs/reviews/16-kmc-engine.md` in the change that adds ADR 0017 is the only review-path change. The
  `persisted-review` and `second-reviewer` extras are retired.
- **Portability.** The working document survives a context reset on the same machine. It is not portable to a fresh
  clone and is not part of history.
- **Verdict.** A completion review returns `pass`, `pass-with-notes`, or `changes-required`; a design review returns
  `pass` or `changes-required`. A Blocker or Major blocks.
- **Override.** A `changes-required` is advisory to the owner, who may still approve the merge. The approval is the
  explicit override. There is no persisted verdict to block separately.
- **Residual risk.** Freshness, independence, the findings, and the verdict are unverifiable. `Reviewed` proves only
  the claimed frozen SHA. The owner accepts that the review evidence is not durable; the merge commit records the
  decision and the reviewed commit.

## 2. Findings and verdicts

- **Axes.** Every finding is labelled `Spec` or `Standards`.
- **Severity.** A Blocker is a correctness, safety, contract, acceptance, or missing-gate failure; a Major is a
  material quality, evidence, documentation, or maintainability failure; a Minor is a small defect; a Note is an
  observation.
- **Quality.** Placeholder code documentation, a new analyzer suppression masking documentation warnings, a
  violation of an enforced formatting or structure policy (including a gate failure), a completion diff outside its
  declared boundary, and an over-broad scope or missing required shard plan in a design review are Majors. A
  cosmetic formatting nit is a Minor.
- **Blocking.** Blocker and Major block. Minor and Note do not buy another review round.
- **Stop rule.** A round ends when no Blocker or Major remains. Finish the findings already open, but do not open a
  new line of investigation for a Note, and prefer one demonstrated finding over three speculative ones.

| Severity | Meaning | Blocks a merge |
| --- | --- | --- |
| Blocker | Correctness, safety, contract, acceptance, or missing-gate failure | Owner may override |
| Major | Material quality, evidence, documentation, or maintainability failure | Owner may override |
| Minor | Small defect or hygiene issue | No |
| Note | Observation | No |

| Verdict | Meaning |
| --- | --- |
| `pass` | No Blocker or Major |
| `pass-with-notes` | No Blocker or Major; notes accepted |
| `changes-required` | A Blocker or Major remains; advisory to the owner |

## 3. Extras

`Extras` is `none` by default. The canonical order is `design-review`, `platform-ci`. The retired `persisted-review`
and `second-reviewer` values fail every new branch and message.

| Value | Applies when | Adds |
| --- | --- | --- |
| `design-review` | The owner explicitly requests a design gate | `dev/docs/design/<slug>.md`, frozen before implementation, freshly reviewed, deleted before merge; working-only |
| `platform-ci` | A platform run is needed | One manual dispatch on the branch; the `platform-ci:<targets> -> pass` entry appears in `Verified`; no new job |

`design-review` and `platform-ci` combine. Nothing is persisted: the design note's commit survives only in branch
history, and the review stays in `.tmp/reviews/<slug>.md`.

## 4. Design review

- **Note.** `design-review` writes `dev/docs/design/<slug>.md` and freezes it before any implementation commit.
- **Review.** A fresh reviewer checks that contracts are resolved, acceptance is testable with named evidence,
  non-goals and irreversible decisions are explicit, scope fits one change or carries the shard plan required by
  [`workflow.md`](workflow.md) §3, and risks have owners.
- **Fix.** A Blocker or Major is fixed at a new frozen design commit and a fresh review.
- **Delete.** The builder deletes the design note before the merge. The merged tree has no `dev/docs/design/` file.
- **Working-only.** The design review stays in `.tmp/reviews/<slug>.md`. The frozen design commit survives only in
  branch history; no record of it is committed.
- **ADR.** A hard-to-reverse decision is recorded in `dev/docs/adr/` as a new or superseding ADR.

## 5. Sequence

1. The builder implements, merges current `main`, runs `./tools/verify.sh all --require`, and freezes.
2. The lead spawns one fresh completion reviewer with the §1 brief.
3. The reviewer writes `.tmp/reviews/<slug>.md` and returns the verdict.
4. A blocking finding means a new commit, a new freeze, and a fresh review; the new reviewer gets the prior working
   document and the delta (§1). A `changes-required` may be overridden by the owner.
5. The owner approves; the lead writes the message and runs `check_record_history.py --branch --message` before the
   merge.

## 6. Removed guards

This revision retires the persisted review and the second reviewer. A persisted record was a second immutable copy
of the working review; it needed its own commit, `[skip ci]` rule, one-file rule, and add-only rule, and it drifted
from the review it copied. The losses are accepted: a working review is unverifiable, `changes-required` is advisory,
and `design-review` leaves only branch history. The controls are the owner's judgement and the merge grammar's
`Reviewed` pin, which equals the second parent for every non-docs-only merge after ADR 0017; the historical persisted
merge keeps its legacy completion-block pin in range validation.
