#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
#
# SLURM array wrapper for one MOCASSIN job per array task.
# Usage:
#   sbatch --array=1-N tools/hpc/slurm-array.sbatch <package.msl>
#   sbatch --array=0-(N-1) tools/hpc/slurm-array.sbatch <package.msl> <job-list>
#
# Module loading is site-specific; load the solver before submission or set
# MOCASSIN_SIM to the executable path, for example:
#   module load mocassin
#   export MOCASSIN_SIM=/path/to/mocassin-sim
# The script never invokes module itself. Job output goes to
# $SLURM_SUBMIT_DIR/<1000-job-shard>/<job-prefix>-<file>.
#SBATCH --job-name=mocassin
#SBATCH --output=mocassin-%A_%a.out
#SBATCH --error=mocassin-%A_%a.err

set -euo pipefail

usage() {
    echo "usage: slurm-array.sbatch <package.msl> [<job-list>]" >&2
    exit 2
}

[ "$#" -ge 1 ] && [ "$#" -le 2 ] || usage
DB="$1"
JOB_LIST=""
if [ "$#" -eq 2 ]; then
    JOB_LIST="$2"
fi

if [ -z "${SLURM_ARRAY_TASK_ID:-}" ]; then
    echo "error: SLURM_ARRAY_TASK_ID is not set" >&2
    exit 2
fi
if [ -z "${SLURM_SUBMIT_DIR:-}" ]; then
    echo "error: SLURM_SUBMIT_DIR is not set" >&2
    exit 2
fi

raw="$SLURM_ARRAY_TASK_ID"
# Validate the raw task id before any arithmetic expansion or sed lookup.
if [[ ! "$raw" =~ ^(0|[1-9][0-9]{0,4})$ ]]; then
    echo "error: invalid SLURM_ARRAY_TASK_ID `$raw`" >&2
    exit 2
fi

if [ -n "$JOB_LIST" ]; then
    if [ ! -f "$JOB_LIST" ] || [ ! -r "$JOB_LIST" ]; then
        echo "error: cannot read job list $JOB_LIST" >&2
        exit 2
    fi
    if [ "$raw" = "0" ]; then
        index=0
    else
        index=$((10#$raw))
    fi
    if [ "$index" -gt 99998 ]; then
        echo "error: array index $index is out of range" >&2
        exit 2
    fi
    line=$((index + 1))
    job_id="$(sed -n "${line}p" -- "$JOB_LIST" | tr -d '\r')"
    job_id="${job_id#"${job_id%%[![:space:]]*}"}"
    job_id="${job_id%"${job_id##*[![:space:]]}"}"
    if [[ ! "$job_id" =~ ^[1-9][0-9]{0,4}$ ]]; then
        echo "error: job list $JOB_LIST line $line is not a valid job id" >&2
        exit 2
    fi
else
    if [[ ! "$raw" =~ ^[1-9][0-9]{0,4}$ ]]; then
        echo "error: invalid direct job id `$raw`" >&2
        exit 2
    fi
    job_id="$raw"
fi

SIM="${MOCASSIN_SIM:-mocassin-sim}"
exec "$SIM" --db "$DB" --job "$job_id" --io-root "$SLURM_SUBMIT_DIR"
