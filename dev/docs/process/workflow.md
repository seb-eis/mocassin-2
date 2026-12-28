# Workflow

This page is the operating manual: branches, sharding for large changes, the merge grammar, the docs-only path, the
non-docs-only order, tags, and rollback. The merge commit is the durable artifact of a change.

## 1. Roles in practice

| Step | Who | What |
| --- | --- | --- |
| Route | Copilot or lead | Reads the request, recommends a discipline, and chooses the path (roles: [`README.md`](README.md)) |
| Design | Builder | Writes `dev/docs/design/<slug>.md` only when the change declares `design-review` |
| Implement | Builder | Code, tests, documentation, local gates |
| Freeze | Builder | Merges current `main`, runs the full gate, freezes the commit |
| Working review | Reviewer | A fresh context reviews the frozen commit and writes `.tmp/reviews/<slug>.md` |
| Post-merge audit | Lead, reviewer | Lead schedules a fresh reviewer when §3 triggers; reviewer writes `.tmp/audits/<slug>.md` |
| Approve and merge | Owner, lead | Owner approves; lead checks the message, merges, waits for CI, deletes the branch |

## 2. Branches

```text
main
└── change/<slug>                    one change, including docs-only
    └── change/<slug>/<part>         optional sub-branch, squashed into the change branch
```

- **Branch.** `main` is protected and advances only by merges. Every change starts from `main` on
  `change/<slug>`, including a docs-only change.
- **Slug.** The slug is lowercase kebab-case (`[a-z0-9]+(?:-[a-z0-9]+)*`).
- **Sub-branch.** An optional `change/<slug>/<part>` is squashed into its change branch and never merged to `main`.
- **Direct commits.** Direct commits on the change branch are allowed.
- **No record artifact.** A change has no header, no per-change tag, and no committed review record, ever.
- **Stop and ask.** Stop when scope, a public contract, a dependency, or a platform behaviour is ambiguous.
- **Sync.** If `main` moves, merge it into the change branch, re-run the gates, re-freeze, and review again; never
  resolve a conflict at merge time.

## 3. Shards for large changes

- **Shard plan.** A design that crosses multiple independently testable layers or slices must be split into
  separately merged shards before implementation. Typical triggers are changes that span a schema or Core
  contract, a library, backend, or renderer, UI or editor integration, bulk replacement of existing screens or
  baselines, or CLI, fixtures, docs, and CI; or an expected diff of roughly more than 100 changed files or 8,000
  added non-generated lines. The thresholds are guidance, not a rigid gate: work that cannot fit one fresh
  builder context is sharded even if smaller. Ordered commits inside one branch are not sharding when the work
  exceeds a fresh builder context.
- **Plan contents.** The shard plan orders the shards, names each shard's scope and independently testable
  outcome, and records the durable contract the next shard depends on. When `design-review` applies it is stated
  in `dev/docs/design/<slug>.md`; otherwise the lead's brief carries it. It is working context, not a new record.
- **Fresh context per shard.** Each shard is its own `change/<slug>` change from current `main` with a fresh builder
  context, its own freeze, completion review when non-docs-only, owner approval, merge, `main` CI where required,
  and branch cleanup; a docs-only shard follows the docs-only path in §5 instead. A dependent shard starts by
  syncing current `main`. `design-review` remains per shard and only when the owner requests it; a later shard never
  relies on a deleted design note from an earlier branch. The specification, an ADR, or the committed interface on
  `main` carries the contract the next shard needs.
- **Re-shard on scope change.** If a design revision changes the architecture, backend, or dependency scope
  substantially, or adds a major layer, the lead and builder re-evaluate and re-shard before implementation
  proceeds.
- **Context and compaction signal.** A builder tells the lead before continuing when its context is compacting or
  has compacted, when it has run long, or when the task is larger than its assigned shard. The lead pauses and
  splits the remaining work into a new branch and fresh builder context instead of letting quality degrade. A lead
  brief states the shard boundary, or declares a single change with no shard plan, and asks for that signal.
- **Post-merge quality audit.** When a change exceeded the shard or size guidance, or its builder reported context
  compaction, the lead schedules a post-merge audit of the merged diff and its specification by a fresh reviewer
  context. The audit treats `main` as read-only and is scoped in shards so it does not hit the same context limit.
  The reviewer fixes nothing, never merges, tags, pushes, or deletes a branch, and writes only working-only findings
  to `.tmp/audits/<slug>.md`, never a committed record; it checks acceptance and contracts, correctness and edge
  cases, test substance (no vacuous or skipped tests), code, XML-doc, formatting, and structure quality,
  compatibility and fixtures, and documentation truthfulness and scope, with severity and evidence. The owner and
  lead triage the findings; fixes use normal sharded branches with completion reviews. An audit adds no gate or job
  and never rewrites history.

## 4. The merge grammar

Every first-parent merge, docs-only or not, has this shape:

```text
change(<slug>): <summary>

[optional free text]

Scope: <one sentence>
Verified: <command> -> <result>(; <command> -> <result>)*
Reviewed: <40-hex>                    # non-docs-only only
Approved-by: <owner> <YYYY-MM-DD>
Extras: none | <extra>(, <extra>)*
```

- **Subject.** Exactly `change(<slug>): <summary>` on one line; the summary is non-empty.
- **Scope.** One non-empty line. "One sentence" is reviewer-judged.
- **Verified.** `; `-separated `<command> -> <result>` entries. A non-docs-only merge includes
  `./tools/verify.sh all --require -> pass` and `python3 tools/check_record_history.py --branch -> pass`.
  A docs-only merge includes `./tools/verify.sh docs --require -> pass`,
  `./tools/verify.sh policy --require -> pass`, and the same branch checker. `platform-ci` adds
  `platform-ci:<targets> -> pass`; extra entries are allowed and truth is procedural.
- **Reviewed.** A full 40-hex frozen completion commit, required for every non-docs-only merge; every merge after
  ADR 0017 uses the second parent. The historical persisted merge `2305e71` predates ADR 0017 and keeps its legacy
  completion-block pin in range validation.
- **Approved-by.** An owner token (`[A-Za-z0-9][A-Za-z0-9._-]*`), a space, and a valid ISO date. Identity and
  timing are procedural; the approval is the durable decision.
- **Extras.** `none` alone, or a comma-separated subset in canonical order: `design-review`, `platform-ci`.
  Duplicates, unknown values, and `none` combined with another value fail. The retired `persisted-review` and
  `second-reviewer` values fail every new branch and message.
- **Trailer block.** The five lines are last, one line each, in the order above. `Reviewed` is omitted for a
  docs-only merge. No line follows `Extras`.

## 5. Docs-only changes

- **Definition.** Every changed path ends in `.md`, no path is always-code (including every
  `dev/docs/specifications/**` path), no `dev/docs/reviews/`, `dev/docs/design/`, or `dev/docs/changes/` path changes, and no
  `dev/docs/adr/**`, `dev/docs/research/**`, `GLOSSARY.md`, or `dev/docs/learnings.md` is deleted. The classifier reads
  paths, never a declared type.
- **Always-code set.** `AGENTS.md`, `GLOSSARY.md`, `SECURITY.md`, `dev/docs/learnings.md`, `dev/docs/process/**`,
  `dev/docs/specifications/**`, `dev/docs/adr/**`, `contracts/**`, and `.opencode/**`.
- **Path.** The copilot or the lead edits (actor rules: [`README.md`](README.md)), syncs the branch with `main`, and
  runs the docs and policy gates plus the branch checker; the lead takes the owner's merge approval and merges with
  `Extras: none` and no `Reviewed`. No review runs. The merge tree equals the second parent's tree, so a record,
  design note, or header cannot appear at merge time.
- **Examples.** A new ordinary page or a typo in `README.md` is docs-only. A change to `AGENTS.md`, a deleted
  research note, or any `dev/docs/reviews/` path change is not.

## 6. Non-docs-only order

1. The builder implements tests and documentation. Only when the owner requests `design-review`, the builder writes
   `dev/docs/design/<slug>.md` and freezes it before implementation.
2. The builder merges current `main` into the change branch, runs `./tools/verify.sh all --require`, and freezes.
3. The lead spawns one fresh completion reviewer with the brief in [`reviews.md`](reviews.md) §1.
4. The reviewer writes `.tmp/reviews/<slug>.md` and returns a verdict. A Blocker or Major blocks.
5. After a passing review, the owner approves. The owner may still approve a `changes-required`; that is an
   explicit override.
6. The lead writes the merge message, runs `python3 tools/check_record_history.py --branch --message <file>`, and
   confirms `git merge-base main HEAD` equals `git rev-parse main`.
7. The lead merges with `--no-ff`, checks that the first parent is the old `main` tip and the merge tree equals the
   second parent, pushes `main`, and waits for the `main` CI run.
8. The lead deletes the change branch. No tag is created.

## 7. Branch readiness and merge

```sh
git switch main && git pull --ff-only
git switch -c change/<slug>
# implement; add dev/docs/design/<slug>.md only for design-review
git merge --no-ff main
./tools/verify.sh all --require
# freeze, run the fresh review, then write the message
python3 tools/check_record_history.py --branch --message /tmp/merge-message.txt
test "$(git merge-base main HEAD)" = "$(git rev-parse main)"
git switch main
git merge --no-ff change/<slug>
test "$(git rev-parse HEAD^1)" = "$(git rev-parse change/<slug>^1)"
git diff --quiet HEAD^2 HEAD
git push origin main
# wait for main CI, then:
git branch -d change/<slug>
```

The range check in CI is the after-the-fact backstop: `python3 tools/check_record_history.py --range
<before>..<after>` walks `main`'s first-parent line and requires every commit to be a merge or a strict revert.

## 8. Tags

- **No per-change tag.** A change is identified by its merge commit, not a tag.
- **Release tag.** A release is tagged with an annotated `v<major>.<minor>.<patch>` tag on a green post-rewrite
  commit after owner approval. Release tags are the only future tags.
- **Immutability.** A published tag is never moved or reused. The one history rewrite in ADR 0016 is the only
  exception for tags that point at rewritten commits.

## 9. History and rollback

- **History.** Published history is never rewritten or force-pushed, except the one owner-approved rewrite recorded
  in ADR 0016. No later rewrite is permitted.
- **Rollback.** Revert a bad merge with a strict `git revert -m 1 <merge>`. The revert is the only commit that may
  remove retained content, and its tree must equal the merge's first parent.
- **Later revert.** A revert after another commit changes the tree, so it is a normal change, not a strict revert.
