# HPC helpers

Thin SLURM/PBS/MPI wrappers over [`mocassin-sim`](../../docs/reference/cli.md#mocassin-sim-rust-solver).
They consume an immutable `.msl` package and the `mocassin-sim` CLI; they never read project JSON, write
`.msl`/`.msr`, contain solver physics, or collect results. Collection remains the .NET `mocassin collect`
command.

All scripts are executable, carry the SPDX MIT header, and use only Python's standard library and Bash
built-ins/coreutils. Shell values are quoted, Python commands use argv + `shell=False`, and the Python
scripts print commands with `shlex.join` for inspection.

## Job selectors and shard output

Every wrapper accepts the same job selector grammar as `mocassin-sim batch --jobs`: `all`, `N`, `A-B`, comma
lists, mixed forms, whitespace around items/dashes, and `@file` (one selector per non-comment line, `#`
comments at line starts, 1 MiB limit, no recursive `@file`). Expansion is bounded while parsing: a selector
may expand at most 99,999 ids in total before dedupe, so repeated/overlapping ranges or an amplified `@file` are
rejected with exit 2 rather than expanded without bound. Duplicates/overlaps merge and ids are sorted. Selections
are validated against the package's `jobs.job_id` rows read-only with SQLite. An invalid selector, unknown id, or
unreadable package is a script usage error (exit 2).

Job output uses the ADR 0019 1000-job shard layout:

```text
bucket = job_id / 1000
start = bucket * 1000
end = start + 999
width = max(4, decimal_digits(package_max_job_id))
shard = <io-root>/<zero-padded start>-<zero-padded end>/
file  = <zero-padded job_id>-run.mcs | -prerun.mcs | -stdout.log | -stderr.log | -solver.json
```

There is no per-job directory. The wrappers pass `--io-root` (or use `--stdout`/`--log-file` job-prefixed
redirects in `mpi-run.py`) and never create shard folders themselves.

**Seed policy:** no batch or HPC wrapper accepts or forwards `--seed`; production runs use each package job's
derived seed. A single-job debug override is a direct `mocassin-sim --job <id> --seed <hex32>` invocation.

## `slurm-submit.py`

```text
slurm-submit.py --db <package.msl> --jobs <selector|@file>
                [--parallel <n>] [--job-list <path>]
                [--account <name>] [--partition <name>]
                [--time <hh:mm:ss>] [--mem <size>]
                [--submit]
```

- Prints a shell-quoted `sbatch` command; with `--submit` executes it via argv (no shell) and exits with the
  `sbatch` return code.
- Contiguous selections (e.g. `1-1000`) print `--array=<first>-<last>` and pass only the package path.
- Non-contiguous selections write sorted unique ids one per line to `--job-list` (default
  `<package-stem>.jobs.txt` in the current directory) and print `--array=0-<N-1>` with the job-list path.
- `--parallel <n>` (`1..=256`) is the SLURM array concurrency throttle (`%<n>`), not a `mocassin-sim` worker
  pool option.
- `--account`, `--partition`, `--time`, and `--mem` map to `sbatch --account=...` etc.

## `slurm-array.sbatch`

```text
sbatch --array=<...> [options] tools/hpc/slurm-array.sbatch <package.msl> [<job-list>]
```

- Direct mode (no job list): 1-based contiguous array (`--array=1-N`); the validated
  `SLURM_ARRAY_TASK_ID` is the job id.
- List mode: 0-based array; the validated raw task id selects line `task + 1` of the one-id-per-line list.
- The raw `SLURM_ARRAY_TASK_ID` is checked against `^(0|[1-9][0-9]{0,4})$` **before** any arithmetic or
  `sed` lookup; malformed, signed, leading-zero, expression/injection-like, or out-of-range values exit 2
  before invoking the solver. The selected line/job id is also validated.
- `--io-root` is `$SLURM_SUBMIT_DIR`. Module loading is site-specific: load the solver before submission or
  export `MOCASSIN_SIM` (for example `module load mocassin`); the script never invokes `module`. It executes
  `exec "$MOCASSIN_SIM" --db "$DB" --job "$JOB_ID" --io-root "$SLURM_SUBMIT_DIR"` and preserves the solver
  exit code (including 18).

## `pbs-array.pbs`

```text
MOCASSIN_DB=<package.msl> [MOCASSIN_JOB_LIST=<list>] [MOCASSIN_IO_ROOT=<dir>] [MOCASSIN_SIM=<path>] \
    qsub -t <0-(N-1) | 1-N> tools/hpc/pbs-array.pbs
```

- `MOCASSIN_DB` is required. `MOCASSIN_JOB_LIST` is optional; with it the array is 0-based and selects line
  `index + 1`; without it the 1-based id is the job id (`qsub -t 1-N`).
- The raw array id comes from `PBS_ARRAY_INDEX` (PBS Pro) or `PBS_ARRAYID` (Torque); if both are set and
  disagree the script exits 2. Validation before arithmetic and the job-id/line checks match
  `slurm-array.sbatch`.
- `MOCASSIN_IO_ROOT` defaults to `PBS_O_WORKDIR` (falling back to the current directory). The script changes
  to `PBS_O_WORKDIR` when set and `exec`s the solver.

## `mpi-run.py`

```text
mpi-run.py --db <package.msl> --jobs <selector|@file>
           [--io-root <dir>] [--ranks <n>] [--launcher mpiexec|srun]
           [--assignment contiguous|round-robin] [--solver <path>] [--run]
           [-- <solver arguments...>]
```

- There is no MPI library inside the solver. `mpi-run.py` prints the `mpiexec -n <ranks>` or `srun -n <ranks>`
  command that invokes itself in rank-worker mode; with `--run` it executes the launcher via argv and exits
  with the launcher's own return code.
- Ranks partition the sorted selected ids into balanced contiguous blocks (`contiguous`, default is
  `round-robin`) or round-robin (`i % ranks`). Each rank runs its assigned jobs sequentially, one
  `mocassin-sim --job` process per job, so every job runs exactly once.
- The worker reads its rank from the first present variable among `OMPI_COMM_WORLD_RANK`, `PMIX_RANK`,
  `PMI_RANK`, `SLURM_PROCID`, `MV2_COMM_WORLD_RANK`, and passes `--stdout <p>-stdout.log` /
  `--log-file <p>-stderr.log` (prefix width per ADR 0019) to keep MPI stdout clean.
- A rank continues through all assigned jobs after a failure and exits with the first failed job's normalized
  code; it exits 18 if every assigned job was 18 (and at least one ran), else 0. Per-job lines are
  `job <id> <state> exit=<code>`.
- `--` pass-through is an allow-list: `--no-state`, `--no-extensions`, `--threads <n>`,
  `--jump-log-max-ev <ev>`, `--log-level <level>`, `--log-format <format>` (both space and `=` forms for
  value options, supplied by `--name=value`). `--seed`/`--seed=...`, wrapper-owned `--db`, `--job`, `--io`,
  `--io-root`, `--stdout`, `--log-file` (both forms), `--dry-run`, `--validate-only`, `--extension`,
  `--extension-config`, `--help`, `--version`, unknown options, and positional tokens exit 2 before launching.

## Testing without a scheduler

`tools/tests/test_hpc_scripts.py` exercises the scripts with fake `sbatch`/`mpiexec`/`srun`/`mocassin-sim`
executables and simulated SLURM/PBS/MPI environment variables; `src/rust/crates/mocassin-cli/tests/hpc_scripts.rs`
runs `slurm-array.sbatch` with the built `mocassin-sim` against the ceria fixture.
