# Records

There is no planning tree. The merge commit is the durable artifact of a change; a design note exists only when an
extra asks for it. Status is derived from git, not a header or a dashboard.

| Path | Holds | Created | Retained |
| --- | --- | --- | --- |
| `.tmp/reviews/<slug>.md` | The working completion review | By the reviewer, every non-docs-only change | No; ignored and uncommitted |
| `.tmp/audits/<slug>.md` | Working post-merge audit findings | By a fresh reviewer when the lead schedules an audit under [`workflow.md`](workflow.md) §3 | No; ignored and uncommitted |
| `dev/docs/design/<slug>.md` | A design note | Only when the merge declares `design-review` | No; deleted before merge |
| `dev/docs/adr/NNNN-<slug>.md` | A hard-to-reverse decision | When the decision is made | Yes |
| `dev/docs/research/<slug>.md` | A cited note from primary sources | Only when an external fact blocks a decision | Yes |
| `dev/docs/learnings.md` | Durable lessons | When a failure suggests a rule | Yes |
| `GLOSSARY.md` | Settled domain terms | When a term is resolved | Yes |

- **Replace planning.** The planning tree is deleted. The project brief moves to `AGENTS.md` §1, lessons to
  `dev/docs/learnings.md`, and incidents and rollback to `dev/docs/process/workflow.md`.
- **No old artifacts.** No work package, feature list, assurance profile, closeout, audit record, dashboard, change
  header, or cross-cutting record is created.
- **No review record.** No `dev/docs/reviews/` file is added or edited; the retirement change deletes
  `dev/docs/reviews/16-kmc-engine.md` once. The working review is uncommitted and local, no copy is committed, and
  no placeholder is created. The `persisted-review` and `second-reviewer` extras are retired.
- **Working review.** The working document is not history. It may be lost on a fresh clone; the merge commit and the
  `Reviewed` pin are the durable record of the change.
- **Working audit.** A post-merge audit's findings stay at `.tmp/audits/<slug>.md`; they are uncommitted, local, and
  not a committed audit record. The merge commit and any fixing change are the durable artifacts.
- **Design note.** A design note is a working design artifact, not a record. It is deleted before merge; the merge
  commit and branch history preserve its frozen commit.
- **Retain.** ADRs, research notes, `GLOSSARY.md`, and `dev/docs/learnings.md` are retained. The docs-only classifier
  treats every `dev/docs/specifications/**` change and a deletion of `dev/docs/adr/**`, `dev/docs/research/**`,
  `GLOSSARY.md`, or `dev/docs/learnings.md` as non-docs-only.
- **Append-only.** An accepted ADR is immutable after merge; a correction is a superseding ADR. The only ADR edit is
  the `Status` and `Superseded by` metadata when a later ADR supersedes it.
- **ADR criteria.** An ADR is written only for a decision that is hard to reverse, surprising without context, and a
  real trade-off.
- **Glossary.** `GLOSSARY.md` is updated in the same change that resolves a domain term.
- **Learnings.** A `dev/docs/learnings.md` entry names the failure, the rule, and where the rule is enforced.
- **Research.** A research note lives at `dev/docs/research/<slug>.md`, cites a primary source, and is created only
  when an external fact blocks a decision.
- **No pre-seed.** No record is created before the work it records starts.
- **Supersede.** A superseded ADR is marked `Superseded by NNNN` in its metadata and kept.

## Retention examples

- A merged change keeps its merge commit; its working review is gone and was never committed.
- A design note is deleted before the merge; the merge commit and branch history name its frozen commit.
- A superseded ADR stays in place with a new `Superseded by` line; the replacement is a new file.
- A one-off investigation becomes a research note only if a later decision cites it.
- A lesson is promoted to `dev/docs/learnings.md` only when it names the failure, the rule, and the enforcement.
