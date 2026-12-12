# Gates and CI

Local gates are the development loop; CI confirms the same result. The checker enforces the merge grammar and the
docs-only classification; no committed review record exists. Branch and tag protection remain the controls that do
not depend on agent behaviour.

## 1. Local gates

| Mode | Gates |
| --- | --- |
| `all` | code, docs, and policy (the final freeze gate) |
| `fast` | code, lint, and test |
| `code` | build, lint, and test |
| `docs` | link check |
| `policy` | secrets, licence headers, dependency policy, and history |

- **Full gate.** The builder merges current `main` into the change branch and runs `./tools/verify.sh all
  --require` exactly once at the final freeze. On a change branch the history gate runs
  `check_record_history.py --branch`: it checks the exact `main` tip, the branch name, the docs-only
  classification, the absence of `dev/docs/design/`, `dev/docs/changes/`, and `dev/docs/reviews/` at the tip, and
  the retirement of the persisted-review extras.
- **Serialization.** `all`, `fast`, and `code` take one host-wide exclusive lock across worktrees
  (`${TMPDIR:-/tmp}/mocassin-verify.lock`, override `MOCASSIN_VERIFY_LOCK`) because they run the full test suite;
  two agents cannot run them at the same time. `docs` and `policy` stay unlocked, so focused work is never
  serialized. A waiting run prints one line. The lock releases on success, failure, or interrupt; `flock` is used
  where available, with an atomic-directory fallback and stale-owner cleanup where it is not.
- **Message gate.** Before the merge the lead writes the message and runs
  `python3 tools/check_record_history.py --branch --message <file>`. That adds the grammar, `Extras`, `Reviewed`,
  and review-path checks before the merge exists.
- **Required gate.** A gate listed in `REQUIRED_GATES` that is unconfigured fails `--require`, and a skipped gate is
  not a pass.
- **Gate modes.** The `code` gate runs build, lint, and tests; `docs` runs the link check; `policy` runs secrets,
  licence headers, dependency policy, and history.
- **Dependency.** A new dependency needs a recorded justification in the merge message's `Scope` or free text, or an
  ADR, and a passing dependency gate.
- **CI sync.** A CI check missing from `tools/gates.env` is a process defect fixed in the same change.

### Focused verification

Red/green iteration and intermediate fixes use the narrowest affected command, not the full gate:

| Scope | Focused command |
| --- | --- |
| One .NET project and test | `dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~<TestOrClass>` |
| One Rust crate or test binary | `cargo test --manifest-path src/rust/Cargo.toml -p <crate> --lib`; `cargo test --manifest-path src/rust/Cargo.toml -p <crate> --test <binary>` |
| One Python test file | `python3 -m pytest src/python/tests/<file>.py` |
| Documentation | `./tools/verify.sh docs --require` |
| Policy, history, or secrets | `./tools/verify.sh policy --require` |
| Targeted format or lint | `dotnet format Mocassin.slnx --verify-no-changes --include <path>`; `cargo fmt --manifest-path src/rust/Cargo.toml -p <crate> -- --check`; `cargo clippy --manifest-path src/rust/Cargo.toml -p <crate> --all-targets -- -D warnings` |

- **Freeze gate.** Run `./tools/verify.sh all --require` exactly once at the final freeze, after merging current
  `main`. Do not run `all` after every edit or fix. If it fails, fix the failure, run only the failing test or
  check, then run one final `all --require` on the corrected tree.
- **Reviewer.** A completion reviewer runs the new or affected tests plus one gate (`docs` or `policy`) appropriate
  to the diff. Run `all` only when the change touches a gate, checker, hook, security control, or the final
  acceptance explicitly requires it.
- **Not a substitute.** Focused tests and a reviewer's single gate do not replace the builder's freeze gate. A
  skipped gate is not a pass.
- **Known flakes.** `EnergyCompileCancellationTests.TwoPanelsCompileIndependentlyAndOneCancelLeavesTheOtherRunning`
  (timing-sensitive) and the Rust `kmc_allocation` tests (allocation-count and timing-sensitive) have failed
  intermittently without a product defect. Run the isolated test, not the full suite:
  `dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter
  FullyQualifiedName~EnergyCompileCancellationTests` or `cargo test --manifest-path src/rust/Cargo.toml -p
  mocassin-solver --test kmc_allocation`. A flake is not a waiver: the final freeze still requires one passing
  `all --require`.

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
| `.githooks/pre-commit` | A direct commit on `main` | Bypassable with `--no-verify` |
| `.githooks/commit-msg` | No `[skip ci]` on a reviewed merge | Bypassable |
| `check_record_history.py --range` | First-parent scan, merge grammar, extras, review-path retirement | Runs after the fact |
| `check_record_history.py --branch` | Branch shape, docs-only path, review-path retirement, `--message` grammar | Local execution is procedural |
| Branch and tag protection | Direct pushes, force-pushes, tag moves | Configured in the hosting provider |

- **Pre-commit.** The hook blocks a direct commit on `main`. There is no persisted-record file rule. There is no
  `ALLOW_MAIN_COMMIT` escape. The bootstrap is not a runtime escape: `bootstrap.sh` creates the initial `main`
  commit before it installs the hooks, and `--no-commit` leaves the hooks uninstalled until the user's first commit;
  the user then runs `tools/setup_hooks.sh` before any later commit.
- **Commit-msg.** On a merge or squash commit the hook allows `[skip ci]` only when the diff against the first parent
  is docs-only: every path `.md`, none always-code, no `dev/docs/changes/`, `dev/docs/reviews/`, or
  `dev/docs/design/` path, and no deleted `dev/docs/research/`, `GLOSSARY.md`, or `dev/docs/learnings.md`. A
  reviewed merge that carries `[skip ci]` fails. There is no record-commit `[skip ci]` rule.
- **Range check.** `check_record_history.py --range <base>..<head>` walks `main`'s first-parent commits. Each
  commit's first parent must equal the previous commit. A merge has two parents and a tree equal to its second
  parent; its message matches the grammar and `Extras`; a non-docs-only merge after ADR 0017 has `Reviewed` equal to
  the second parent; a docs-only merge has `Extras: none`, no `Reviewed`, and no `dev/docs/reviews/`,
  `dev/docs/design/`, or `dev/docs/changes/` path. A non-legacy merged tree must contain no `dev/docs/reviews/` path.
  A new merge must not add or edit one; the only allowed deletion is `dev/docs/reviews/16-kmc-engine.md`, once, by
  the change that adds ADR 0017. For a historical merge that does not contain ADR 0017, the retired extras, the
  legacy record grammar, and the inherited record are still accepted so old history keeps its meaning. A
  single-parent commit must be a strict revert.
- **Strict revert.** A strict revert is a `git revert -m 1` commit whose message names a merge and whose tree
  equals that merge's first parent. It may remove retained content. Any other single-parent commit, squash,
  fast-forward, bad first parent, or merge-tree difference fails.
- **Branch check.** `--branch` requires `git merge-base main HEAD` to equal `git rev-parse main`, the branch name
  `change/<slug>`, the docs-only classification, and no `dev/docs/reviews/`, `dev/docs/design/`, or
  `dev/docs/changes/` file at the tip. It rejects a new review-path addition or edit and allows deleting the one
  legacy record only in the change that adds ADR 0017. With `--message`, it also checks the grammar, `Extras`, and
  `Reviewed` against the proposed message.

## 4. Enforcement boundary

- **Procedural boundary.** The checker cannot verify reviewer freshness or independence, owner identity or approval
  timing, the one-sentence `Scope`, gate execution and `Verified` truth, `design-review`, `platform-ci`, branch
  protection, tag protection, or a forged message that agrees with itself.
- **Working review only.** The review at `.tmp/reviews/<slug>.md` is untracked and unverifiable. `Reviewed` proves
  only the claimed frozen SHA. No committed record exists to cross-check.
- **No bypass.** A hook or checker failure is fixed by correcting the commit or the content, never by relaxing the
  check or using `--no-verify`.
- **Bypass incident.** A hook bypass is a process failure reported to the owner. The owner's acceptance is part of
  the merge approval, not a new trailer.
- **No new gate.** This revision adds no CI job and no gate. `platform-ci` is one manual dispatch whose result is
  recorded in `Verified`.
