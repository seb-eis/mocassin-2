# Results, Collection, and Evaluation

The solver writes ADR 0019 sharded job output (for example `0000-0999/0001-run.mcs`, `0001-solver.json`, logs,
and optional `0001-mmcfe.db`). The immutable `.msl` package stays read-only; results live in a separate `.msr`
SQLite store bound to the package SHA-256.

## Collect

```sh
mocassin collect package.msl --dir job-output --results package.msr
```

Collection validates `solver.json`, states, and logs before writing; reports `collected`, `failed`, `skipped`,
`missing`, and `invalid` outcomes; skips unchanged rows unless `--force`; supports `--jobs` and `--dry-run`; and
can write large states next to `.msr` under `<msr-stem>.states/` with `--external-states`. Legacy `Job%05d`
folders are never read. `--json` emits `collect-v1` plus JSON-Lines events on stderr.

## Evaluate

```sh
mocassin evaluate package.msl --results package.msr --query mobility --where 'temperature>=700 && kind=kmc' --format json
```

The 14 queries cover particle counts, lattice/ensemble metadata, displacement, MSD, diffusion, mobility,
transition mobility, correlation, Onsager, static tracking, jump statistics, coordination, and MMCFE. Filters use
the safe `--where` grammar; `--jobs` selects 1-based package ids; options include `--include-vacancies`,
`--yield-immobile`, and coordination/MMCFE settings. Results are written as complete 34-column sparse wide rows in
either CSV or `evaluation-v1` JSON with resolved `parameters` and quantity-keyed `units`; `-o` writes atomically
only when at least one selected job succeeds. Per-job failures are diagnostics with job ids and never stop later
jobs. State-less `--no-state` or `noSaving` jobs support lattice metadata and MMCFE; state-required queries fail
with `RES010`. Signed normalized conductivity retains the original parity `σ_norm = σ_s / z_s`.

See the [CLI reference](../reference/cli.md), [`.msr` format](../reference/msr-format.md), and
[`.mcs` format](../reference/mcs-format.md) for exact options, exit codes, and fields.
