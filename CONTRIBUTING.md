# Contributing

This repository uses an explicit, merge-commit-based workflow. Read [`AGENTS.md`](AGENTS.md) and
[`dev/docs/process/README.md`](dev/docs/process/README.md) before changing anything. Direct work may start with the
copilot, the default interactive agent; a gated change is coordinated by the lead.

## Pick the path

- **A typo or link in ordinary documentation** (not always-code) is a docs-only change: the copilot or the lead
  edits, runs `./tools/verify.sh docs --require` and `./tools/verify.sh policy --require`, and the lead merges
  after owner approval with `Extras: none` and no `Reviewed`. A typo in always-code documentation (`AGENTS.md`,
  `GLOSSARY.md`, `SECURITY.md`, `dev/docs/process/**`, `dev/docs/specifications/**`, `dev/docs/adr/**`, `.opencode/**`,
  `contracts/**`) takes the builder path.
- **A feature, fix, dependency, or configuration change** is a default non-docs-only change: the builder
  implements, freezes, and requests one fresh completion review. The owner approves and the lead merges.
- **An extra** is an owner choice: `design-review` or `platform-ci`. The retired `persisted-review` and
  `second-reviewer` values fail.

## The default non-docs-only change

1. Start from `main` on `change/<slug>`.
2. For `design-review` only, write `dev/docs/design/<slug>.md` and freeze it before implementation.
3. Implement the approved scope, with tests and documentation in the same branch. Update the affected
   specification in `dev/docs/specifications/` when the contract or acceptance criteria change.
4. Merge current `main`, run `./tools/verify.sh all --require`, and freeze the completion commit.
5. Ask for one fresh completion review; the reviewer writes `.tmp/reviews/<slug>.md`.
6. After the verdict and owner approval, the lead writes the merge message, runs
   `python3 tools/check_record_history.py --branch --message <file>`, merges with `--no-ff`, waits for `main` CI,
   and deletes the branch.

A change creates no tag, header, or tracked review record. The reviewer's working document stays at
`.tmp/reviews/<slug>.md`; no committed copy is ever created.

## Local gates

```sh
./tools/verify.sh fast          # code, lint, and test
./tools/verify.sh docs          # link check
./tools/verify.sh policy        # secrets, licence headers, dependencies, history
./tools/verify.sh all --require # before the completion review
```

The commands come from [`tools/gates.env`](tools/gates.env). If you add a CI check, add it there in the same
change. The underlying .NET, Rust, Python, and documentation commands are in [`README.md`](README.md#build-and-test).

## Branches and commits

- `change/<slug>` — one change, including docs-only.
- `change/<slug>/<part>` — an optional sub-branch, squashed before merge.
- Use lowercase kebab-case and imperative commit messages scoped to the change.
- Never commit directly to `main`. Never add or edit a `dev/docs/reviews/` path; only the retirement change deletes
  `dev/docs/reviews/16-kmc-engine.md` once.
- The merge subject is `change(<slug>): <summary>`; the trailers are in
  [`dev/docs/process/workflow.md`](dev/docs/process/workflow.md).

## Security

Do not commit secrets, tokens, private keys, customer data, or internal URLs. Run
`./tools/verify.sh policy` before pushing. See [`SECURITY.md`](SECURITY.md) for reporting a vulnerability, and
[`dev/docs/process/security.md`](dev/docs/process/security.md) for the agent threat model.

## Review

A review verdict, merge, or release tag is not ready for approval until the request includes the diff and the
evidence. Do not approve from prose alone. See [`dev/docs/process/reviews.md`](dev/docs/process/reviews.md) for the
review and extras rules.
