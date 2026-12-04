# Records

There is no planning tree. The merge commit is the durable artifact of a default change; a review or design note
exists only when an extra asks for it. Status is derived from git, not a header or a dashboard.

| Path | Holds | Created | Retained |
| --- | --- | --- | --- |
| `.tmp/reviews/<slug>.md` | The working completion review | By the reviewer, every non-docs-only change | No; ignored and uncommitted |
| `dev/docs/reviews/<slug>.md` | The persisted review record | Only when the merge declares `persisted-review` | Yes |
| `dev/docs/design/<slug>.md` | A design note | Only when the merge declares `design-review` | No; deleted before merge |
| `dev/docs/adr/NNNN-<slug>.md` | A hard-to-reverse decision | When the decision is made | Yes |
| `dev/docs/research/<slug>.md` | A cited note from primary sources | Only when an external fact blocks a decision | Yes |
| `dev/docs/learnings.md` | Durable lessons | When a failure suggests a rule | Yes |
| `GLOSSARY.md` | Settled domain terms | When a term is resolved | Yes |

- **Replace planning.** The planning tree is deleted. The project brief moves to `AGENTS.md` §1, lessons to
  `dev/docs/learnings.md`, and incidents and rollback to `dev/docs/process/workflow.md`.
- **No old artifacts.** No work package, feature list, assurance profile, closeout, audit, dashboard, change header,
  or cross-cutting record is created.
- **Working review.** The working document is not history. It may be lost on a fresh clone; ask for
  `persisted-review` when the evidence matters.
- **Persisted review.** A persisted record is copied verbatim from the working document and committed alone with
  `[skip ci]`. `dev/docs/reviews/` is created on demand and has no tracked placeholder.
- **Design note.** A design note is a working design artifact, not a record. It is deleted before merge; only a
  persisted design block preserves its frozen commit.
- **Retain.** Persisted reviews, ADRs, research notes, `GLOSSARY.md`, and `dev/docs/learnings.md` are retained. The
  docs-only classifier treats every `dev/docs/specifications/**` change and a deletion of `dev/docs/adr/**`,
  `dev/docs/research/**`, `GLOSSARY.md`, or `dev/docs/learnings.md` as non-docs-only.
- **Append-only.** A persisted review and an accepted ADR are immutable after merge; a correction is a new record
  or a superseding ADR. The only ADR edit is the `Status` and `Superseded by` metadata when a later ADR supersedes
  it. A strict revert of a record-bearing merge is the only removal.
- **ADR criteria.** An ADR is written only for a decision that is hard to reverse, surprising without context, and a
  real trade-off.
- **Glossary.** `GLOSSARY.md` is updated in the same change that resolves a domain term.
- **Learnings.** A `dev/docs/learnings.md` entry names the failure, the rule, and where the rule is enforced.
- **Research.** A research note lives at `dev/docs/research/<slug>.md`, cites a primary source, and is created only when
  an external fact blocks a decision.
- **No pre-seed.** No record is created before the work it records starts.
- **Supersede.** A superseded ADR is marked `Superseded by NNNN` in its metadata and kept.

## Retention examples

- A merged default change keeps its merge commit; its working review is gone unless `persisted-review` was declared.
- A persisted review is immutable; a later correction is a new change and, if requested, a new record.
- A design note is deleted before the merge; only the persisted design block names its frozen commit.
- A superseded ADR stays in place with a new `Superseded by` line; the replacement is a new file.
- A one-off investigation becomes a research note only if a later decision cites it.
- A lesson is promoted to `dev/docs/learnings.md` only when it names the failure, the rule, and the enforcement.
