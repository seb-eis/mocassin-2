# Learnings

Durable lessons behind the workflow. Each names the failure, the rule, and where the rule is enforced. Add an entry
only when a failure suggests a rule; keep it short and concrete.

## 1. Paperwork grows until it blocks the work

**Failure.** A work-package tree, dashboard, closeout JSON, and cumulative approval report took eight review rounds;
the last two audits blocked only on a stale status row.

**Rule.** The merge commit is the durable artifact. Planning records are replaced by a working review, ADRs, and
research notes; no review record is committed.

**Enforced by.** `dev/docs/process/records.md`; the deleted planning tree.

## 2. A review that covers a moving commit covers nothing

**Failure.** Code landed after the reviewed commit while the record still named the old one, so the review did not
cover what merged.

**Rule.** The reviewer pins a full 40-hex frozen commit. Every non-docs-only merge after ADR 0017 uses `Reviewed`
equal to the second parent; the historical persisted merge keeps its legacy completion-block pin.

**Enforced by.** `check_record_history.py` merge checks; `dev/docs/process/workflow.md`.

## 3. Fresh context is the review's only real independence

**Failure.** The same context that wrote the change also wrote the review, so it repeated its own assumptions.

**Rule.** The reviewer is a fresh context with no shared conversation, writes only the working review, and never
fixes a finding.

**Enforced by.** `dev/docs/process/README.md` and the review binding; freshness itself stays procedural.

## 4. A record that can be edited cannot be trusted

**Failure.** A later commit rewrote an earlier verdict and a merge conflict resolution dropped a finding.

**Rule.** The merge commit pins the reviewed SHA. The working review is uncommitted and is not claimed as durable
history; there is no second editable copy.

**Enforced by.** `check_record_history.py` merge and strict-revert checks; `dev/docs/process/reviews.md`.

## 5. A "type" field is a promise the checker cannot keep

**Failure.** A self-declared docs-only type let a change skip a gate it actually needed.

**Rule.** The docs-only decision is path-classified against the always-code set and the retained artifacts; the
checker never reads a declared type.

**Enforced by.** `check_record_history.py` classification; `dev/docs/process/workflow.md`.

## 6. Direct commits to `main` are detected, not prevented

**Failure.** A direct commit bypassed the branch model; history alone could not stop it.

**Rule.** The pre-commit hook blocks a direct commit, and the ranged first-parent scan detects one after the fact.
Branch protection is the preventive control.

**Enforced by.** `.githooks/pre-commit`, `check_record_history.py --range`, and hosting-provider branch protection.

## 7. A skipped CI run is a silent gap

**Failure.** A reviewed merge carried `[skip ci]`, so the automatic run the merge waited for never happened.

**Rule.** Only a docs-only commit or merge may carry `[skip ci]`; a reviewed merge must run CI.

**Enforced by.** `.githooks/commit-msg`; `dev/docs/process/gates.md`.

## 8. A waiver that cannot be checked is not a guard

**Failure.** A reviewer wrote a waiver into the verdict, the builder rewrote it, and no one could tell who
approved what.

**Rule.** This revision has no waiver trailer and no waiver-ID match. A persisted `changes-required` blocks; a
default `changes-required` is advisory to the owner, and the approval is the explicit override.

**Enforced by.** `dev/docs/process/reviews.md`; the persisted-record verdict check.

## 9. One rule needs one home

**Failure.** The same rule lived in `AGENTS.md`, a planning page, and a template; they drifted and a reviewer had to
choose which copy was true.

**Rule.** The six process pages are normative; `AGENTS.md` duplicates only the role table and reading order; the ADR
summarizes and does not restate.

**Enforced by.** `dev/docs/process/README.md` and the link checker; drift in prose stays a review finding.

## 10. CI should confirm, not discover

**Failure.** Per-push branch CI spent minutes re-running what the local gate already covered.

**Rule.** Automatic CI runs only on `main` with path filters; a branch runs one manual platform dispatch only when
the merge declares `platform-ci`.

**Enforced by.** `.github/workflows/ci.yml`; `dev/docs/process/gates.md`.

## 11. A history rewrite is a one-time, owner-approved exception

**Failure.** A curated rewrite of `main` replaces append-only history with a linear chain. The range check rejects
the rewrite commits on the rewrite push, so the rewrite tip is red even though the tree is unchanged and green.

**Rule.** A history rewrite needs explicit owner approval and records the old tip and the CI run. The history guard
firing on the rewrite push is expected: it is the force-push detector, not a tree defect. The next change starts
from the new base and is checked normally. Never repeat a rewrite.

**Enforced by.** The owner approval, ADR 0016, and the ranged history check in `tools/check_record_history.py`.

## 12. A working review is not a durable record

**Failure.** A local review file was treated as evidence after a fresh clone, where it no longer existed.

**Rule.** A working review is ignored, uncommitted, and local. The merge commit is the durable artifact; no copy is
committed.

**Enforced by.** `dev/docs/process/reviews.md` and the retired review-path checks.

## 13. A view-model command test is not a UI-binding test

**Failure.** Every model editor exposed `AddCommand`, so tests executed it directly and passed. No view or gesture
was bound to it, and users could not add a particle, set, site, dummy, state change, or state-change group.

**Rule.** A user-facing command needs a headless test through the rendered control or the real key gesture. A
view-model test proves the behaviour behind the seam, not that the seam is reachable.

**Enforced by.** The Add-button and `Ctrl+N` tests in `EditorKeyboardTests`, the read-only Add/Ctrl+N guard in
`EditorReadOnlyTests`, and the New Project gesture test in `CommandCatalogTests`.

## 14. A second immutable copy becomes boilerplate

**Failure.** The optional persisted review copied the working review into `dev/docs/reviews/` and needed its own
commit, `[skip ci]` rule, one-file rule, and add-only rule. The duplicate drifted from the review it copied and
accumulated until an owner-approved cleanup deleted the legacy record.

**Rule.** One working review; no committed record. The merge commit is the durable artifact, and `Reviewed` equals
the second parent after ADR 0017. The `persisted-review` and `second-reviewer` extras are retired.

**Enforced by.** The retired-extra, review-path, and merged-tree checks in `check_record_history.py`,
`dev/docs/process/reviews.md`, `dev/docs/process/gates.md`, and
[ADR 0017](adr/0017-retire-persisted-reviews.md). The hooks keep only the direct-`main` and reviewed-merge
`[skip ci]` rules.
