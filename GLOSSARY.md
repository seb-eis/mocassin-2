# MOCASSIN glossary

The project's **ubiquitous language**: the short, opinionated vocabulary that humans and agents use for change,
review, and product concepts. It is not a specification or a scratch pad. Read it before discussing behaviour or
naming code, and update it in the same change that resolves a term.

Scientific, model, notation, and unit terms are defined once in the
[scientific glossary](docs/glossary/index.md). This file holds change, review, and project terms; do not duplicate a
term in both.

## Change and record terms

| Term | Meaning |
| --- | --- |
| **Change** | One unit of work on a `change/<slug>` branch, merged with `--no-ff`. Its durable artifact is the merge commit. |
| **Slug** | Lowercase kebab-case, identical in the branch and the merge subject. |
| **Specification** | The design and acceptance record for one step at `dev/docs/specifications/spec-NN-<slug>.md`. Always-code; a specification change is never docs-only. |
| **Engineering path** | The ordered specifications 00–31 that state what to build, in what order, and how acceptance is proven. |
| **Merge grammar** | The subject `change(<slug>): <summary>` plus the `Scope`, `Verified`, optional `Reviewed`, `Approved-by`, and `Extras` trailers. |
| **Reviewed** | The full 40-hex frozen completion commit; the second parent by default, or every persisted completion block's frozen commit. |
| **Docs-only change** | A path-classified change with no review, record, design note, or tag; every path is `.md`, none always-code, no `dev/docs/reviews/`, `dev/docs/design/`, or `dev/docs/changes/` path changes, and no retained artifact is deleted. |
| **Always-code** | `AGENTS.md`, `GLOSSARY.md`, `SECURITY.md`, `dev/docs/process/**`, `dev/docs/specifications/**`, `dev/docs/adr/**`, `contracts/**`, and `.opencode/**`. A `.md` change there is non-docs-only. |
| **Working review** | `.tmp/reviews/<slug>.md`: the reviewer's uncommitted working document. Not history. |
| **Persisted review** | `dev/docs/reviews/<slug>.md`: an optional, immutable copy of the working review. |
| **Extras** | The optional `design-review`, `persisted-review`, `second-reviewer`, and `platform-ci` values. |
| **Retained artifact** | A persisted review, ADR, research note, `GLOSSARY.md`, or `dev/docs/learnings.md`; deleting one is never docs-only. |
| **Strict revert** | A `git revert -m 1` commit whose message names a merge and whose tree equals that merge's first parent; the only commit that may remove record content. |

## Working terms

| Term | Meaning |
| --- | --- |
| **Discipline** | A task-level practice page under `dev/docs/process/` — discovery, domain language, codebase design, TDD, bug diagnosis, prototypes, or research. Read the matching one before starting. |
| **Review axis** | The label that says which question a finding answers: **Spec** (does it implement the frozen specification?) or **Standards** (does it follow the repository's documented standards?). |
| **Prototype** | Throwaway code built to answer one design question, kept under `.tmp/prototypes/` or on a clearly named throwaway branch, then recorded and deleted or parked. |
| **Research note** | A cited answer to one bounded question from primary sources at `dev/docs/research/<slug>.md`. |

## Product terms

| Term | Meaning |
| --- | --- |
| **Project** | A versioned UTF-8 JSON document (`.mocprj`) holding the model, parameterizations, job templates, and build templates. |
| **Simulation package** | An immutable SQLite package (`.msl`) compiled from a project and consumed by the solver; it never contains results. |
| **Results store** | A separate SQLite store (`.msr`) written when job folders are collected, so the simulation package stays immutable. |
| **Solver** | The Rust process that reads an `.msl` package, runs MMC/KMC jobs, and writes state and statistics into job folders. |
| **Analysis API** | The read-only Python package `mocassin-analysis`, which reads `.mcs` and `.msr` data for basic multi-file evaluation. |

## Roles

| Term | Meaning |
| --- | --- |
| **Human owner** | The person who approves a merge, a release tag, or a history rewrite. |
| **Copilot** | The default primary interactive binding and the user's direct agent door; follows the process by default and may bypass it only with explicit owner approval, recording a merged bypass. |
| **Lead** | Coordinates a gated change; routes work, edits docs-only pages, copies a persisted review verbatim, executes an approved merge. |
| **Builder** | Designs and implements a change, writes a design note only for `design-review`, and copies a persisted review; never reviews or merges. |
| **Reviewer** | A fresh context that writes the working review and never fixes a finding. |
| **Second reviewer** | An independent extra reviewer declared with `second-reviewer`; requires `persisted-review`, and the record carries two labels. |

## Gates and verdicts

| Term | Meaning |
| --- | --- |
| **Design review** | An optional extra for a contract-bearing change; it freezes a design note before implementation and deletes it before merge. |
| **Completion review** | The one fresh review every non-docs-only change gets before merge. |
| **Blocker / Major** | Findings that block a persisted merge; the owner may override them on a default working review. |
| **Minor / Note** | Findings that do not block and do not buy another round. |
| **Verdict** | `pass`, `pass-with-notes`, or `changes-required`; a design review uses only `pass` or `changes-required`. |
| **Gate mode** | `all`, `fast`, `code`, `docs`, or `policy` in `tools/verify.sh`. |
| **Main CI** | The automatic Ubuntu run on a push to `main` with the pushed history range. |
| **Platform CI** | One manual dispatch on a change branch when `platform-ci` is declared. |
| **Release tag** | An annotated `v<major>.<minor>.<patch>` tag on a green post-rewrite commit after owner approval. |
