# Gates and CI

Local gates are the development loop; CI confirms the same result. The checker enforces the merge grammar and the
tracked persisted record. Branch and tag protection remain the controls that do not depend on agent behaviour.

## 1. Local gates

| Mode | Gates |
| --- | --- |
| `all` | code, docs, and policy (use before the completion review) |
| `fast` | code, lint, and test |
| `code` | build, lint, and test |
| `docs` | link check |
| `policy` | secrets, licence headers, dependency policy, and history |

- **Full gate.** The builder merges current `main` into the change branch and runs `./tools/verify.sh all
  --require` before the freeze. On a change branch the history gate runs `check_record_history.py --branch`: it
  checks the exact `main` tip, the branch name, the docs-only classification, the absence of `dev/docs/design/` and
  `dev/docs/changes/` at the tip, and the persisted record shape when one is present.
- **Message gate.** Before the merge the lead writes the message and runs
  `python3 tools/check_record_history.py --branch --message <file>`. That adds the grammar, `Extras`, `Reviewed`,
  and persisted-record consistency checks before the merge exists.
- **Required gate.** A gate listed in `REQUIRED_GATES` that is unconfigured fails `--require`, and a skipped gate is
  not a pass.
- **Gate modes.** The `code` gate runs build, lint, and tests; `docs` runs the link check; `policy` runs secrets,
  licence headers, dependency policy, and history.
- **Dependency.** A new dependency needs a recorded justification in the merge message's `Scope` or free text, or an
  ADR, and a passing dependency gate.
- **CI sync.** A CI check missing from `tools/gates.env` is a process defect fixed in the same change.

`tools/gates.env` runs the history gate in both modes: `--branch` on a change branch and `--range` on `main`.
`verify.sh` selects the mode from the current branch, so a local main run needs an explicit
`RECORD_HISTORY_RANGE=<base>..<head>` (the same explicit range CI supplies). An empty or unreachable range fails
closed.

## 2. CI

- **CI mirror.** `tools/gates.env` contains every gate that CI runs.
- **Main CI.** Automatic CI runs only on a push to `main`, on Ubuntu, with path filters, and the history gate checks
  the pushed range. A push uses `event.before..event.sha`; a manual dispatch uses its `history_range` input, or the
  last reachable tag when the input is empty. A force-push or any other empty range on `main` fails closed before
  the gate runs.
- **No branch CI.** A change runs no automatic CI on its branch.
- **Platform CI.** A change declaring `platform-ci` may run one manual dispatch on its branch and records
  `platform-ci:<targets> -> pass` in `Verified`. There is no new job or gate.
- **Docs-only CI.** A docs-only commit or merge uses `[skip ci]` and creates no workflow run.
- **Merge CI.** A reviewed (non-docs-only) merge must not carry `[skip ci]`; only a docs-only merge may. The
  automatic `main` run for a reviewed merge is not skippable, and the branch is deleted only after it passes.

## 3. Hooks and the history check

| Control | Covers | Residual |
| --- | --- | --- |
| `.githooks/pre-commit` | Direct `main`; a persisted review record mixed with other files | Bypassable with `--no-verify` |
| `.githooks/commit-msg` | `[skip ci]` on a persisted-record commit; no `[skip ci]` on a reviewed merge | Bypassable |
| `check_record_history.py --range` | First-parent scan, merge grammar, extras, persisted records | Runs after the fact |
| `check_record_history.py --branch` | Branch shape, docs-only path, persisted record, `--message` grammar | Local execution is procedural |
| Branch and tag protection | Direct pushes, force-pushes, tag moves | Configured in the hosting provider |

- **Pre-commit.** The hook blocks a direct commit on `main` and a commit that mixes a `dev/docs/reviews/*.md` file with
  any other file. A merge or squash commit is exempt from the one-file rule because the record travels with the
  change. There is no `ALLOW_MAIN_COMMIT` escape. The bootstrap is not a runtime escape: `bootstrap.sh` creates the
  initial `main` commit before it installs the hooks, and `--no-commit` leaves the hooks uninstalled until the
  user's first commit; the user then runs `tools/setup_hooks.sh` before any later commit.
- **Commit-msg.** The hook requires `[skip ci]` on a non-merge commit that touches `dev/docs/reviews/*.md`. On a merge
  or squash commit it allows `[skip ci]` only when the diff against the first parent is docs-only: every path
  `.md`, none always-code, no `dev/docs/changes/`, `dev/docs/reviews/`, or `dev/docs/design/` path, and no deleted
  `dev/docs/research/`, `GLOSSARY.md`, or `dev/docs/learnings.md`. A reviewed merge that carries `[skip ci]` fails.
- **Range check.** `check_record_history.py --range <base>..<head>` walks `main`'s first-parent commits. Each
  commit's first parent must equal the previous commit. A merge has two parents and a tree equal to its second
  parent; its message matches the grammar and `Extras`; a non-docs-only merge's `Reviewed` equals the second parent
  or the persisted completion block; a docs-only merge has `Extras: none`, no `Reviewed`, and no
  `dev/docs/reviews/`, `dev/docs/design/`, or `dev/docs/changes/` path. A persisted-record merge adds exactly
  `dev/docs/reviews/<slug>.md`, which must be new at the first parent; an existing record for the same slug is never
  updated, and every later commit may change only that record. A single-parent commit must be a strict revert.
- **Strict revert.** A strict revert is a `git revert -m 1` commit whose message names a merge and whose tree
  equals that merge's first parent. It may remove record content. Any other single-parent commit, squash,
  fast-forward, bad first parent, or merge-tree difference fails.
- **Branch check.** `--branch` requires `git merge-base main HEAD` to equal `git rev-parse main`, the branch name
  `change/<slug>`, the docs-only classification or a valid persisted record at the tip, and no `dev/docs/design/` or
  `dev/docs/changes/` file at the tip. With `--message`, it also checks the grammar, `Extras`, `Reviewed`, and the
  persisted record against the proposed message.

## 4. Enforcement boundary

- **Procedural boundary.** The checker cannot verify reviewer freshness or independence, owner identity or approval
  timing, the one-sentence `Scope`, gate execution and `Verified` truth, `design-review` when it is not persisted,
  `platform-ci`, branch protection, tag protection, or a forged message/record pair that agrees with itself.
- **Tracked record only.** The default working review at `.tmp/reviews/<slug>.md` is untracked and unverifiable.
  `Reviewed` proves only the claimed frozen SHA.
- **No bypass.** A hook or checker failure is fixed by correcting the commit or the content, never by relaxing the
  check or using `--no-verify`.
- **Bypass incident.** A hook bypass is a process failure reported to the owner. The owner's acceptance is part of
  the merge approval, not a new trailer.
- **No new gate.** This revision adds no CI job and no gate. `platform-ci` is one manual dispatch whose result is
  recorded in `Verified`.
