# Tools

Local enforcement for the MOCASSIN repository. The same commands run in CI; a
local gate is the development loop, and the `main` run is the confirmation.

## Gate runner

```sh
./tools/verify.sh all --require
```

| Mode | Gates |
| --- | --- |
| `all` | code, lint, test, docs, security, dependencies, history |
| `fast` | code, lint, test |
| `code` | code, lint, test |
| `docs` | link check and math-delimiter check |
| `policy` | security, dependencies, history |

A gate that is empty in [`gates.env`](gates.env) is skipped and printed as `[skip]`; `--require` fails when a
required gate is unconfigured. A skipped gate is not a pass.

| Gate | Command |
| --- | --- |
| `GATE_CODE` | `dotnet build Mocassin.slnx -c Release` and the Rust workspace release build |
| `GATE_LINT` | `dotnet format`, `cargo fmt --check`, `cargo clippy -D warnings`, and `compileall` for `tools` |
| `GATE_TEST` | `dotnet test`, `cargo test`, and `pytest src/python/tests` |
| `GATE_DOCS` | `check_docs_links.py` and `check_doc_math.py` |
| `GATE_SECURITY` | `check_no_secrets.py` and `check_license_headers.py` |
| `GATE_DEPENDENCIES` | `check_dependency_policy.py` |
| `GATE_HISTORY` | `check_record_history.py --branch`, or `--range` on `main` |

The history gate runs `--branch` on a change branch and `--range` on `main`; a local `main` run needs
`RECORD_HISTORY_RANGE=<base>..<head>`, the same explicit range CI supplies.

## Focused verification

Red/green iteration and intermediate fixes run only the narrowest affected command. Run
`./tools/verify.sh all --require` exactly once at the final freeze; the normative rule and the known-flake list are
in [`dev/docs/process/gates.md`](../dev/docs/process/gates.md#focused-verification).

```sh
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~<Test>
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --lib
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_allocation
python3 -m pytest src/python/tests/test_smoke.py
./tools/verify.sh docs --require
./tools/verify.sh policy --require
```

`all`, `fast`, and `code` take one host-wide exclusive lock across worktrees because they run the full test
suite, so two agents cannot run them at once. The default lock path is `${TMPDIR:-/tmp}/mocassin-verify.lock`; override it with
`MOCASSIN_VERIFY_LOCK`. A waiting run prints one line. The lock is released on success, failure, or interrupt.
`flock` is used when available, with an atomic-directory fallback that reclaims a stale owner on hosts without it.
`docs` and `policy` stay unlocked.

## Built-in checks

| Check | Rules |
| --- | --- |
| [`check_record_history.py`](check_record_history.py) | Merge grammar, extras, the retired review paths, the docs-only classifier, and the ranged first-parent scan |
| [`checks/docs_links.py`](checks/docs_links.py) | Relative links, site-absolute links, and anchors in `docs/`, `dev/docs/`, and `.opencode/` Markdown |
| [`checks/secrets.py`](checks/secrets.py) | High-confidence secret patterns with a narrow allowlist |
| [`checks/license_headers.py`](checks/license_headers.py) | SPDX headers on the configured source globs |
| [`check_dependency_policy.py`](check_dependency_policy.py) | Audits dependencies when a manifest changed; fails when no audit is configured |
| [`check_doc_math.py`](check_doc_math.py) | Published `docs/` math uses `\(...\)` / `$$...$$`; internal `dev/docs/` math uses `$...$` / `$$...$$` |
| [`contracts/generate.py`](contracts/generate.py) | Contract-manifest drift, with the projection checks beside it |
| [`symmetry/generate_space_groups.py`](symmetry/generate_space_groups.py) | Space-group catalog drift |

`check_doc_math.py` and every path under `tools/contracts/`, `tools/symmetry/`,
`tools/docfx/`, `tools/docs/`, `tools/hpc/`, `tools/reference/`, plus the API
baseline and structure-policy files, are project-specific and are not part of
the workflow tooling. `tools/hpc/` holds the thin SLURM/PBS/MPI wrappers over
`mocassin-sim`; see [`hpc/README.md`](hpc/README.md). Their tests are
`tools/tests/test_hpc_scripts.py` (fake executables) and
`src/rust/crates/mocassin-cli/tests/hpc_scripts.rs` (real-binary harness), run by
the normal tool and Rust test discovery.

## Dependency policy

The dependency checker compares the change against the merge base with `main`
(or `HEAD^` on `main`, or `DEPENDENCY_BASE`) and audits only when a dependency
manifest moved. Built-in audits are:

- `dotnet list Mocassin.slnx package --vulnerable --include-transitive`;
- `cargo deny --manifest-path src/rust/Cargo.toml check`.

For another ecosystem, set `DEPENDENCY_AUDIT_COMMAND` to a real audit command
(for example `pip-audit`). A changed manifest with no available audit fails with
a "configure the audit" message; it never passes silently. A deleted manifest
does not trigger an audit because there is nothing left to audit.

## Hooks

```sh
bash tools/setup_hooks.sh
```

The installer sets `core.hooksPath=.githooks` for the clone. The hooks are
friction, not a sandbox.

| Hook | Rule |
| --- | --- |
| `.githooks/pre-commit` | Blocks a direct commit on `main` |
| `.githooks/commit-msg` | Forbids `[skip ci]` on a reviewed merge |

`dev/docs/specifications/**`, `dev/docs/process/**`, `dev/docs/adr/**`,
`dev/docs/learnings.md`, `AGENTS.md`, `GLOSSARY.md`, `SECURITY.md`, `contracts/**`,
and `.opencode/**` are always code for the docs-only classification. Review
records under `dev/docs/reviews/` are retired: a new merge may not add or edit
one, and the one-time deletion of a legacy record is the only change allowed.
Design notes live under `dev/docs/design/`, change records under
`dev/docs/changes/`, and research notes under `dev/docs/research/`; the
published `docs/` tree is never a write target for them.

## The history rule in one paragraph

Every first-parent commit on `main` is a two-parent merge whose tree equals its second parent, or a strict
`git revert -m 1` of a merge. Each merge message uses `change(<slug>): <summary>` with `Scope`, `Verified`,
`Approved-by`, and `Extras`; `Reviewed` is required for a non-docs-only merge, equals the second parent after ADR
0017, and is forbidden for docs-only. `Extras` is `none`, `design-review`, `platform-ci`, or a canonical
combination; the retired `persisted-review` and `second-reviewer` values fail a new branch or message. No new merge
adds or edits a `dev/docs/reviews/` path; the retirement change may delete only `dev/docs/reviews/16-kmc-engine.md`
once, a non-legacy merged tree contains no record, and a historical merge from before ADR 0017 keeps its legacy
record validation in `--range` mode. Everything else fails the scan, and branch protection is the preventive
control.

## CI boundary

`.github/workflows/ci.yml` runs automatically only on a push to `main`. A manual dispatch selects `ubuntu`,
`windows`, `macos`, or `all`, and may supply a `history_range`. The jobs are change detection, .NET, Rust, Python,
contracts and policy, documentation, public API compatibility, and the history gate.

- No automatic branch CI and no per-change tag.
- Docs-only commits and merges carry `[skip ci]`; a reviewed merge does not.
- `benchmark.yml` and `nightly.yml` are manual `workflow_dispatch` only; they have no schedule.
- The history gate fails closed when a `main` push has no usable `event.before` or when a manual dispatch has no
  range and no reachable tag. The one-time history rewrite may make that gate fail by design.

## Tests

```sh
python3 -m unittest discover -s tools/tests -t . -v
```
