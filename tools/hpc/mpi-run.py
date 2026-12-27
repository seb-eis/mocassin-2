#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
"""Print or run one MOCASSIN job per MPI rank through mpiexec or srun."""

from __future__ import annotations

import argparse
import os
import shlex
import sqlite3
import subprocess
import sys
from pathlib import Path

MAX_SELECTOR_FILE_BYTES = 1_048_576
MAX_JOB_ID = 99_999
MAX_EXPANDED_IDS = MAX_JOB_ID
RANK_ENV = (
    "OMPI_COMM_WORLD_RANK",
    "PMIX_RANK",
    "PMI_RANK",
    "SLURM_PROCID",
    "MV2_COMM_WORLD_RANK",
)
ALLOWED_FLAGS = {"--no-state", "--no-extensions"}
ALLOWED_VALUES = {"--threads", "--jump-log-max-ev", "--log-level", "--log-format"}


def fail(message: str) -> int:
    print(f"error: {message}", file=sys.stderr)
    return 2


def parse_job_id(text: str) -> int:
    if not text or not text.isascii() or not text.isdigit():
        raise ValueError(f"`{text}` is not a valid 1-based job id")
    value = int(text)
    if value < 1 or value > MAX_JOB_ID:
        raise ValueError(f"job id {value} is outside 1..={MAX_JOB_ID}")
    return value


def parse_expression(text: str, max_ids: int = MAX_EXPANDED_IDS) -> tuple[bool, list[int]]:
    raw = text.strip()
    if not raw:
        raise ValueError("the job selection is empty")
    if raw == "all":
        return True, []
    ids: list[int] = []
    for raw_item in raw.split(","):
        item = raw_item.strip()
        if not item:
            raise ValueError("the job selection contains an empty item")
        dash = item.find("-")
        if dash < 0:
            job_id = parse_job_id(item)
            if len(ids) >= max_ids:
                raise ValueError(f"the job selection expands to more than {MAX_EXPANDED_IDS} ids")
            ids.append(job_id)
            continue
        if "-" in item[dash + 1 :]:
            raise ValueError(f"`{item}` is not a valid job range")
        start = parse_job_id(item[:dash].strip())
        end = parse_job_id(item[dash + 1 :].strip())
        if start > end:
            raise ValueError(f"the job range `{item}` is descending")
        length = end - start + 1
        if len(ids) + length > max_ids:
            raise ValueError(f"the job selection expands to more than {MAX_EXPANDED_IDS} ids")
        ids.extend(range(start, end + 1))
    return False, ids


def parse_selector(raw: str) -> tuple[bool, list[int]]:
    if raw.startswith("@"):
        path_text = raw[1:]
        if not path_text:
            raise ValueError("the job selector `@` needs a file path")
        path = Path(path_text)
        try:
            metadata = path.stat()
        except OSError as error:
            raise ValueError(f"cannot read selector file {path}: {error}") from error
        if not path.is_file():
            raise ValueError(f"the selector file {path} is not a regular file")
        if metadata.st_size > MAX_SELECTOR_FILE_BYTES:
            raise ValueError(f"the selector file {path} exceeds 1 MiB")
        try:
            data = path.read_bytes()
        except OSError as error:
            raise ValueError(f"cannot read selector file {path}: {error}") from error
        if len(data) > MAX_SELECTOR_FILE_BYTES:
            raise ValueError(f"the selector file {path} exceeds 1 MiB")
        if data.startswith(b"\xef\xbb\xbf"):
            data = data[3:]
        try:
            text = data.decode("utf-8")
        except UnicodeDecodeError as error:
            raise ValueError(f"the selector file {path} is not valid UTF-8") from error
        any_all = False
        ids: list[int] = []
        remaining = MAX_EXPANDED_IDS
        for index, line in enumerate(text.splitlines(), start=1):
            stripped = line.strip()
            if not stripped or stripped.startswith("#"):
                continue
            try:
                line_all, line_ids = parse_expression(stripped, remaining)
            except ValueError as error:
                raise ValueError(f"selector file {path} line {index}: {error}") from error
            remaining -= len(line_ids)
            any_all |= line_all
            ids.extend(line_ids)
        if not any_all and not ids:
            raise ValueError(f"the selector file {path} selects no jobs")
        return any_all, ids
    return parse_expression(raw)


def read_package_job_ids(db: Path) -> list[int]:
    if not db.is_file():
        raise ValueError(f"the package {db} is not a regular file")
    try:
        connection = sqlite3.connect(f"{db.resolve().as_uri()}?mode=ro", uri=True)
    except sqlite3.Error as error:
        raise ValueError(f"cannot open package {db}: {error}") from error
    try:
        rows = connection.execute("SELECT job_id FROM jobs ORDER BY job_id").fetchall()
    except sqlite3.Error as error:
        raise ValueError(f"cannot read jobs from package {db}: {error}") from error
    finally:
        connection.close()
    ids: list[int] = []
    for (value,) in rows:
        if not isinstance(value, int) or value < 1 or value > MAX_JOB_ID:
            raise ValueError(f"the package contains an invalid job id {value!r}")
        ids.append(value)
    return ids


def resolve_selector(raw: str, package_ids: list[int]) -> list[int]:
    if not package_ids:
        raise ValueError("the package contains no jobs")
    any_all, ids = parse_selector(raw)
    known = set(package_ids)
    for job_id in ids:
        if job_id not in known:
            raise ValueError(f"job id {job_id} is not present in the package")
    if any_all:
        return sorted(known)
    selected = sorted(set(ids))
    if not selected:
        raise ValueError("the job selection is empty")
    return selected


def assign_jobs(ids: list[int], ranks: int, assignment: str) -> list[list[int]]:
    if assignment == "contiguous":
        base, extra = divmod(len(ids), ranks)
        result: list[list[int]] = []
        start = 0
        for rank in range(ranks):
            count = base + (1 if rank < extra else 0)
            result.append(ids[start : start + count])
            start += count
        return result
    return [ids[rank::ranks] for rank in range(ranks)]


def validate_extra_args(extra: list[str]) -> list[str]:
    result: list[str] = []
    index = 0
    while index < len(extra):
        token = extra[index]
        if token in ALLOWED_FLAGS:
            result.append(token)
            index += 1
            continue
        if token in ALLOWED_VALUES:
            if index + 1 >= len(extra):
                raise ValueError(f"{token} needs a value")
            result.extend([token, extra[index + 1]])
            index += 2
            continue
        if token.startswith("--") and "=" in token:
            name, value = token.split("=", 1)
            if name in ALLOWED_VALUES and value:
                result.append(token)
                index += 1
                continue
        raise ValueError(f"unsupported argument `{token}`")
    return result


def normalize_code(returncode: int) -> int:
    if returncode in (0, 18, 15):
        return returncode
    if 10 <= returncode <= 17 and returncode != 15:
        return returncode
    return 13


def state_for_code(code: int) -> str:
    if code == 0:
        return "completed"
    if code == 18:
        return "alreadyCompleted"
    if code == 15:
        return "cancelled"
    return "failed"


def rank_from_environment() -> int:
    for name in RANK_ENV:
        if name in os.environ:
            value = os.environ[name]
            if not value.isascii() or not value.isdigit():
                raise ValueError(f"{name} is not an unsigned decimal rank")
            return int(value)
    raise ValueError("no MPI rank environment variable is set")


def shard_prefix(job_id: int, package_max: int) -> str:
    width = max(4, len(str(max(package_max, 1))))
    return f"{job_id:0{width}d}"


def worker_main(args: argparse.Namespace, extra: list[str]) -> int:
    solver = args.solver or os.environ.get("MOCASSIN_SIM") or "mocassin-sim"
    try:
        rank = rank_from_environment()
        if rank < 0 or rank >= args.ranks:
            raise ValueError(f"rank {rank} is outside 0..{args.ranks - 1}")
        package_ids = read_package_job_ids(Path(args.db))
        selected = resolve_selector(args.jobs, package_ids)
        package_max = max(package_ids)
    except ValueError as error:
        return fail(str(error))
    assignment = assign_jobs(selected, args.ranks, args.assignment)[rank]
    first_failure: int | None = None
    ran = 0
    all_eighteen = True
    for job_id in assignment:
        prefix = shard_prefix(job_id, package_max)
        command = [
            solver,
            "--db",
            args.db,
            "--job",
            str(job_id),
            "--io-root",
            args.io_root,
            "--stdout",
            f"{prefix}-stdout.log",
            "--log-file",
            f"{prefix}-stderr.log",
            *extra,
        ]
        try:
            result = subprocess.run(command, check=False)
            code = normalize_code(result.returncode)
        except OSError as error:
            print(f"error: cannot run solver for job {job_id}: {error}", file=sys.stderr)
            code = 16
        ran += 1
        all_eighteen = all_eighteen and code == 18
        if code != 0 and code != 18 and first_failure is None:
            first_failure = code
        print(f"job {job_id} {state_for_code(code)} exit={code}", flush=True)
    if first_failure is not None:
        return first_failure
    if ran > 0 and all_eighteen:
        return 18
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Print or run one MOCASSIN job per MPI rank."
    )
    parser.add_argument("--db", required=True, help="The immutable .msl package")
    parser.add_argument("--jobs", required=True, help="Job selector or @file")
    parser.add_argument("--io-root", default=".", help="Jobs root")
    parser.add_argument("--ranks", type=int, default=1, help="MPI rank count (1..=1024)")
    parser.add_argument(
        "--launcher", choices=("mpiexec", "srun"), default="mpiexec", help="MPI launcher"
    )
    parser.add_argument(
        "--assignment",
        choices=("contiguous", "round-robin"),
        default="round-robin",
        help="Job-to-rank assignment",
    )
    parser.add_argument("--solver", help="Solver executable (default MOCASSIN_SIM or mocassin-sim)")
    parser.add_argument("--run", action="store_true", help="Run the launcher command")
    parser.add_argument("--worker", action="store_true", help=argparse.SUPPRESS)
    return parser


def split_double_dash(argv: list[str]) -> tuple[list[str], list[str]]:
    if "--" in argv:
        index = argv.index("--")
        return argv[:index], argv[index + 1 :]
    return argv, []


def main(argv: list[str] | None = None) -> int:
    raw = list(sys.argv[1:] if argv is None else argv)
    main_argv, extra_raw = split_double_dash(raw)
    parser = build_parser()
    args = parser.parse_args(main_argv)
    if not (1 <= args.ranks <= 1024):
        return fail(f"the rank count {args.ranks} is outside 1..=1024")
    try:
        extra = validate_extra_args(extra_raw)
    except ValueError as error:
        return fail(str(error))
    if args.worker:
        return worker_main(args, extra)

    solver = args.solver or os.environ.get("MOCASSIN_SIM") or "mocassin-sim"
    try:
        package_ids = read_package_job_ids(Path(args.db))
        selected = resolve_selector(args.jobs, package_ids)
    except ValueError as error:
        return fail(str(error))
    del selected

    worker_jobs = args.jobs
    if worker_jobs.startswith("@"):
        worker_jobs = f"@{Path(worker_jobs[1:]).resolve()}"
    script = Path(__file__).resolve()
    launcher = "mpiexec" if args.launcher == "mpiexec" else "srun"
    command = [
        launcher,
        "-n",
        str(args.ranks),
        sys.executable,
        str(script),
        "--worker",
        "--db",
        args.db,
        "--jobs",
        worker_jobs,
        "--io-root",
        args.io_root,
        "--ranks",
        str(args.ranks),
        "--assignment",
        args.assignment,
        "--solver",
        solver,
        "--",
        *extra,
    ]
    print(shlex.join(command), flush=True)
    if not args.run:
        return 0
    try:
        result = subprocess.run(command, check=False)
    except OSError as error:
        return fail(f"cannot run {launcher}: {error}")
    return result.returncode


if __name__ == "__main__":
    raise SystemExit(main())
