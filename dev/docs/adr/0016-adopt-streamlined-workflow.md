# 0016 — Adopt the streamlined workflow

- **Status:** Accepted
- **Date:** 2026-12-04
- **Owner:** Sebastian Eisele
- **Supersedes:** — (replaces the planning tree and its process records)
- **Superseded by:** 0017 (the persisted-review and second-reviewer extras only)

## Context

The repository accumulated a layered planning and review apparatus. Its records duplicated one another and
drifted from the code. The owner settled a smaller workflow: one process for every change, a design
review only for a contract-bearing change, one fresh completion review, and status derived from git tags and the
merge commit rather than a dashboard.

## Decision

- **Template source.** The workflow is adopted from `/workspace/opencode-workflow` at commit `7a43868`.
- **Process homes.** The normative process pages are `dev/docs/process/`; architecture decisions are in
  `dev/docs/adr/`; specifications are in `dev/docs/specifications/`; craft guidance remains in
  `dev/docs/development/` and `dev/docs/process/`. The former planning tree is deleted.
- **Roles.** Human owner, lead, builder, and reviewer. The builder designs and implements; the reviewer is a fresh
  context and writes only the working review. The lead coordinates and executes an approved merge. Model choice is
  binding configuration, not a gate.
- **Change paths.** Docs-only changes take the short path with no review record. Every non-docs-only change gets
  one completion review. A design review is added only when the change touches a public contract, format or
  schema, dependency, security or data boundary, migration, or an irreversible release-facing decision.
- **One-time history rewrite.** The repository history is rewritten to an orphan root so the old planning and
  process commits and their tags are not part of the new lineage. This is a one-time, owner-approved exception;
  no later rewrite or tag move is licensed.
- **Backup.** The pre-rewrite repository is archived at
  `/workspace/mocassin-pre-rewrite-2026-12-04.tar.gz`.
- **Code identity invariant.** The rewrite changes history and documentation only. Of 1,631 frozen files, 1,616
  are byte-identical. The 15 exceptions were approved as link, prose, doc-comment, or note edits: the READMEs, the
  Rust exit-code drift test paths and marker, two Rust doc comments, the benchmark JSON note, the tool documentation
  paths, and `tools/check_doc_math.py` (behaviour updated for published `docs/` versus internal `dev/docs/` math
  conventions). No product logic changed, and the build and test results are unchanged.
- **Branch check and history gate.** `./tools/verify.sh all --require` passes on the properly named
  `change/rewrite-verification` branch at `fac5f3e`. The force-push of the orphan-root rewrite to `main` is a
  different path: the range history gate fails there by design, because the push replaces the old lineage. The old
  `main` tip was `2ab407a5aba69dc7db0280908d5c50e9d22694cd`; the last pre-rewrite `main` CI run was 46727900593
  (green, on parent `c0969637`, because the tip commit itself was docs-only and used `[skip ci]`).
- **Tags and branches.** Old planning, process, step, and release-candidate tags and their branches are deleted.
  New history starts at the rewritten root; step numbers remain as specification identifiers, not git tags.
- **Status.** Implementation status is the implementation-boundary paragraph in
  [`dev/docs/specifications/README.md`](../specifications/README.md) plus git history; there is no per-spec status
  column.

### Salvage and open work

- No 24B production or UI implementation exists in any branch, PR, stash, or worktree. One unreachable test-only
  Step 24 layout spike exists (commit `65eb4b3`, under `src/dotnet/Mocassin.App.Tests/LayoutSpike/`) that exercises
  transition-editor layout, but it is not a 24B implementation and it is not in `main`. 24B remains design-only
  with its design frozen; 24A is implemented.
- The only unmerged code is the visual-test work from `fix/editor-visual-baselines`. It is preserved after the
  rewrite on the clean salvage branch `salvage/editor-visual-baselines`, with the code, comparer tests, interim
  baselines, and the technical note. Its code/test patch and its `dev/docs/development/platform-checklist.md` hunk
  apply to the rewritten tree. Its old `docs/development/testing-and-parity.md` hunk does not apply: the rewritten
  `dev/docs/development/testing-and-parity.md` is a 104-line page without the old screenshot/visual section, so the
  old page is not force-patched. The visual-baseline details are folded into the new technical note
  `dev/docs/development/visual-baseline-gap.md`. The `docs/planning` maintenance record must not return. It is not
  merged into `main` and is not claimed as approved visual acceptance.
- The GUI palette-freeze finding is preserved at
  [`dev/docs/research/gui-palette-freeze.md`](../research/gui-palette-freeze.md).

## Consequences

### Positive

- One rule home, one review artifact, and no duplicated status surface.
- The repository history matches the documentation that remains.
- Specifications keep the technical substance; process ceremony is gone.

### Negative

- The rewrite is irreversible without the backup archive.
- A contract-bearing Markdown file outside the always-code set can be misclassified; the always-code set must be
  extended in the same change that introduces such a file.

### Neutral

- Step numbers survive only as stable specification identifiers; they no longer denote branches or tags.

## References

- Workflow template: `/workspace/opencode-workflow` at `7a43868`.
- Process rules: [`dev/docs/process/`](../process/README.md).
- Specifications: [`dev/docs/specifications/`](../specifications/README.md).
