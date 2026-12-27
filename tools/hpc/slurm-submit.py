#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
"""Print or submit a SLURM array for a MOCASSIN package job selection."""

from __future__ import annotations

import argparse
import shlex
import sqlite3
import subprocess
import sys
from pathlib import Path

MAX_SELECTOR_FILE_BYTES = 1_048_576
MAX_JOB_ID = 99_999
MAX_EXPANDED_IDS = MAX_JOB_ID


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


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Print or submit a SLURM array for MOCASSIN batch jobs."
    )
    parser.add_argument("--db", required=True, help="The immutable .msl package")
    parser.add_argument("--jobs", required=True, help="Job selector or @file")
    parser.add_argument("--parallel", type=int, help="SLURM array throttle (1..=256)")
    parser.add_argument("--job-list", help="Where non-contiguous job ids are written")
    parser.add_argument("--account", help="SLURM account")
    parser.add_argument("--partition", help="SLURM partition")
    parser.add_argument("--time", help="SLURM time limit")
    parser.add_argument("--mem", help="SLURM memory")
    parser.add_argument("--submit", action="store_true", help="Execute sbatch")
    return parser


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    if args.parallel is not None and not (1 <= args.parallel <= 256):
        return fail(f"the parallel throttle {args.parallel} is outside 1..=256")
    for name in ("account", "partition", "time", "mem"):
        value = getattr(args, name)
        if value is not None and not value:
            return fail(f"--{name} must not be empty")

    try:
        package_ids = read_package_job_ids(Path(args.db))
        selected = resolve_selector(args.jobs, package_ids)
    except ValueError as error:
        return fail(str(error))

    contiguous = selected == list(range(selected[0], selected[-1] + 1))
    job_list: Path | None = None
    if contiguous:
        array_spec = f"{selected[0]}-{selected[-1]}"
    else:
        if args.job_list:
            job_list = Path(args.job_list)
        else:
            job_list = Path.cwd() / f"{Path(args.db).stem}.jobs.txt"
        try:
            with job_list.open("w", encoding="utf-8", newline="\n") as handle:
                for job_id in selected:
                    handle.write(f"{job_id}\n")
        except OSError as error:
            return fail(f"cannot write job list {job_list}: {error}")
        array_spec = f"0-{len(selected) - 1}"
    if args.parallel is not None:
        array_spec = f"{array_spec}%{args.parallel}"

    script = Path(__file__).resolve().with_name("slurm-array.sbatch")
    command = ["sbatch"]
    if args.account:
        command.append(f"--account={args.account}")
    if args.partition:
        command.append(f"--partition={args.partition}")
    if args.time:
        command.append(f"--time={args.time}")
    if args.mem:
        command.append(f"--mem={args.mem}")
    command.append(f"--array={array_spec}")
    command.append(str(script))
    command.append(args.db)
    if job_list is not None:
        command.append(str(job_list))

    print(shlex.join(command), flush=True)
    if not args.submit:
        return 0
    try:
        result = subprocess.run(command, check=False)
    except OSError as error:
        return fail(f"cannot run sbatch: {error}")
    return result.returncode


if __name__ == "__main__":
    raise SystemExit(main())
