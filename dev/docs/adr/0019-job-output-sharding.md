# ADR 0019 — Sharded job output

- **Status:** Accepted
- **Date:** 2026-12-13
- **Deciders:** Project owner

## Context

The original solver wrote one directory per job (`Job%05d`). That layout is unsuitable for campaigns with
thousands of jobs: it creates one directory and one metadata entry per job, makes collection enumerate an
unbounded number of siblings, and turns a sparse job selection into a large empty-tree problem. The solver output
is a job-folder contract consumed by collection (spec 20), the run queue (spec 28), packaging/HPC wrappers
(spec 31), and the .NET clean dry run (spec 12), so changing it is expensive to reverse.

Spec 19 needs a deterministic layout that is stable for a single job, a batch, and a resume of the same immutable
package. The layout must not depend on invocation flags, the selected subset, or the current run's concurrency.

## Decision

- Job output is written into contiguous, non-overlapping, inclusive **1000-job-id buckets** directly under the
  jobs root. There is no per-job directory.
- The bucket is chosen only by the job id:
  `bucket = job_id / 1000`, `start = bucket * 1000`, `end = start + 999`.
- The folder name is the bucket's **nominal full range**, even when the last bucket is partially populated or the
  job is sparse (job 1500 is in `1000-1999`; a 1500-max package still uses `1000-1999`, never `1000-1500`).
- The width is `max(4, decimal_digits(package_max_job_id))`. Every shard name in one package uses that width, so
  lexicographic order matches numeric order: `0000-0999`, `1000-1999`, and, for a package with a 10,000+ id,
  `00000-00999`, `01000-01999`, and so on.
- Files inside a shard use the same-width job-id prefix `<p>`:
  `<p>-run.mcs`, `<p>-prerun.mcs`, `<p>-stdout.log`, `<p>-stderr.log`, `<p>-solver.json`, and optional
  `<p>-mmcfe.db`. The `.mcs` writer's `.bak` sidecars are writer-managed.
- `--io` names the exact shard folder verbatim; `--io-root` computes `<jobs-root>/<shard_name>/`. Exactly one is
  required for a run. The 1000 size is fixed; there is no size option, because the folder name must be stable for
  resume and for every downstream reader.
- Resume probes `<p>-run.mcs` first, then `<p>-prerun.mcs`, in the same shard. A corrupt or mismatched
  `run.mcs` fails; it never falls back to `prerun.mcs`, another shard, or a legacy `Job%05d` folder.
- Two processes must not run the same job id in the same shard. Atomic writes prevent a partial `.mcs`; batch/HPC
  scheduling owns duplicate prevention.

## Consequences

### Positive

- A campaign has roughly one directory per 1000 jobs instead of one per job.
- The name is deterministic from the package and job id, so a single job, a batch worker, an HPC array task, and a
  resume compute the same folder without coordination.
- Sparse selections do not create empty per-job trees.
- Collection and the GUI can enumerate a bounded set of shard folders and select the job-prefixed files.

### Negative

- Every consumer of the old `Job%05d` layout must change: collection, run monitoring, clean dry run, and HPC
  examples. Until they land, the old and new layouts are not interchangeable.
- A shard is a shared directory. Concurrent runs of the same job id are unsupported, and there is no lock file in
  the first slice.
- The file-name width depends on the package's largest job id. Rebuilding a package with a larger id changes the
  names for every job in that package; this is acceptable because the package identity also changes.
- The fixed 1000 size cannot be tuned per filesystem. The trade-off is deliberate: a configurable size would make
  resume and collection names depend on invocation history.

## Alternatives

- **Keep one `Job%05d` directory per job.** Rejected: it is the layout this ADR replaces, and it does not scale to
  the documented 99,999-job package range.
- **Write every job file directly under one jobs root.** Rejected: it keeps one unbounded directory and makes
  directory operations and human inspection worse.
- **Make the shard size configurable (`--shard-size`/`--jobs-per-folder`).** Rejected: two invocations with
  different sizes would compute different folders for the same job, breaking resume and collection. The bucket is
  part of the output contract, not a runtime preference.
- **Shard by the selected batch range.** Rejected: a sparse job or a later batch would move an existing job to a
  different folder even though its id did not change.
- **Use the package job count or the selected maximum for the width.** Rejected: the name would change with the
  selected subset. The package's largest job id is stable for the immutable package.

## References

- Specification: [`spec-19-solver-cli-hpc-and-extensions.md`](../specifications/spec-19-solver-cli-hpc-and-extensions.md)
  §2.
- Contract: [`data-contracts.md`](../specifications/data-contracts.md) §5.3.
- Design note: `dev/docs/design/19a-solver-cli.md` (deleted before the merge).
- Downstream consumers: spec 12 (`clean --dry-run`), spec 20 (collection), spec 28 (run monitoring), and spec 31
  (packaging/HPC).
