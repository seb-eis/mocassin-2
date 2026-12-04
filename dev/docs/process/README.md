# Process

This directory holds the six normative pages. They are the rules; the ADR under `dev/docs/adr/` records why the
workflow has this shape, and the other pages in this directory are craft guidance. If a sentence here conflicts
with another page, this set wins and the other page is corrected.

## Reading order

Read these six in order before changing anything:

1. [`AGENTS.md`](../../../AGENTS.md) — the entry pointer and short project brief.
2. This page — roles, write scopes, and the index.
3. [`workflow.md`](workflow.md) — branches, the merge grammar, the docs-only path, the non-docs-only order, and
   history.
4. The matching craft page below.
5. The specification under [`dev/docs/specifications/`](../specifications/README.md) for the area being changed.
6. [`security.md`](security.md) — secrets, prompt injection, the shell boundary, and worktrees.

## Roles

| Role | Owns | Must not |
| --- | --- | --- |
| **Human owner** | Approval of a merge, a release tag, or a history rewrite | — |
| **Lead** | Change coordination; routing to a builder or reviewer; docs-only edits; copying a persisted review verbatim; executing an approved merge | Design, implementation, review, approval, altering reviewer text, or an unapproved merge |
| **Builder** | Design and implementation, the design note when `design-review` applies, and the persisted copy when `persisted-review` applies | Review its own work, merge, tag, or push `main` |
| **Reviewer** | The working review document | Fix a finding, edit another file, merge, tag, push `main`, or delete a branch |

- **Owner approval.** The human owner is the only role that approves a merge, a release tag, or a history rewrite.
- **Copilot.** The copilot is the default primary binding and the user's direct agent door. It follows this process
  and `AGENTS.md` by default, and may bypass it only with explicit owner approval; it states the bypass and the
  reason, proceeds, and records a merged bypass in the merge commit body. It is not a fourth gate role; the lead
  coordinates a gated change.
- **Lead coordination.** The lead coordinates a gated change and routes each request to a builder or a reviewer; the
  user may also talk to the copilot directly.
- **Lead docs edits.** The lead may edit non-always-code documentation other than a reviewer's text, including
  links and typos, and must run `./tools/verify.sh docs --require` and `./tools/verify.sh policy --require` before
  committing such an edit. The lead's `dev/docs/reviews/*.md` allowance is copy-only for a declared `persisted-review`.
- **Lead prohibitions.** The lead must not edit code, tests, configuration, `tools/checks/`, checker scripts,
  contracts, always-code documentation (`AGENTS.md`, `GLOSSARY.md`, `SECURITY.md`, `dev/docs/learnings.md`,
  `dev/docs/process/**`, `dev/docs/specifications/**`, `dev/docs/adr/**`, `.opencode/**`), a design note, or a
  reviewer's text. An always-code edit belongs to the builder and gets the normal completion review.
- **Lead execution.** The lead executes a merge or push to `main` only after the owner's explicit approval.
- **Builder scope.** The builder owns design and implementation, writes `dev/docs/design/<slug>.md` only for
  `design-review`, and never merges, tags, or pushes `main`.
- **Builder record access.** The builder may copy the working review verbatim to `dev/docs/reviews/<slug>.md` when
  `persisted-review` is declared and never otherwise edits reviewer text.
- **Reviewer independence.** The reviewer is a fresh context with no shared conversation with the builder or the
  lead, writes the working document at `.tmp/reviews/<slug>.md`, and never fixes a finding, merges, tags, pushes
  `main`, or deletes a branch.
- **Reviewer contamination.** A reviewer who edits anything outside the review document becomes a builder and cannot
  review that change again.
- **Second reviewer.** A declared second reviewer is independent of the first reviewer and of the builder; it
  requires `persisted-review`, and the record carries two distinct completion reviewer labels on the same
  `Reviewed` commit.
- **Model configuration.** Model choice is binding configuration, not a gate, and a role may run on any model the
  owner configures.
- **One rule home.** The six pages are normative; the ADR is a decision record that summarizes them. `AGENTS.md`
  is a pointer summary and duplicates only the role table and the reading order.

## The six normative pages

| Page | Rules |
| --- | --- |
| [`README.md`](README.md) | Roles, write scopes, and this index |
| [`workflow.md`](workflow.md) | Branches, the merge grammar, docs-only, the non-docs-only order, tags, and history |
| [`reviews.md`](reviews.md) | The working review, verdicts, extras, and the persisted record |
| [`gates.md`](gates.md) | Local gates, CI, hooks, and the checker boundary |
| [`security.md`](security.md) | Secrets, injection, the shell boundary, and worktrees |
| [`records.md`](records.md) | What replaces planning, and retention |

## Craft pages

[`discovery.md`](discovery.md), [`domain-language.md`](domain-language.md), [`codebase-design.md`](codebase-design.md),
[`tdd.md`](tdd.md), [`diagnosing-bugs.md`](diagnosing-bugs.md), [`research.md`](research.md), and
[`prototypes.md`](prototypes.md) are retained discipline, not workflow gates.
