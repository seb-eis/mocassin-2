# SPDX-License-Identifier: MIT
"""Tests for the thin HPC wrappers under tools/hpc/ without a scheduler."""

from __future__ import annotations

import json
import os
import shlex
import sqlite3
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
HPC = REPO / "tools" / "hpc"
SUBMIT = HPC / "slurm-submit.py"
SLURM = HPC / "slurm-array.sbatch"
PBS = HPC / "pbs-array.pbs"
MPI = HPC / "mpi-run.py"


def make_package(path: Path, job_ids: list[int]) -> Path:
    connection = sqlite3.connect(path)
    connection.execute("CREATE TABLE jobs (job_id INTEGER PRIMARY KEY)")
    connection.executemany("INSERT INTO jobs VALUES (?)", [(job_id,) for job_id in job_ids])
    connection.commit()
    connection.close()
    return path


def write_executable(path: Path, content: str) -> Path:
    path.write_text(content, encoding="utf-8")
    path.chmod(0o755)
    return path


FAKE_SOLVER = """#!/usr/bin/env python3
import json, os, sys
args = sys.argv[1:]
log = os.environ.get("FAKE_SOLVER_LOG")
if log:
    with open(log, "a", encoding="utf-8") as handle:
        handle.write(json.dumps({"args": args, "rank": os.environ.get("OMPI_COMM_WORLD_RANK")}) + "\\n")
job = None
for index, value in enumerate(args):
    if value == "--job" and index + 1 < len(args):
        job = args[index + 1]
mapping = {}
for part in os.environ.get("FAKE_EXIT_MAP", "").split(","):
    if part:
        key, value = part.split(":", 1)
        mapping[key] = int(value)
code = mapping.get(str(job), int(os.environ.get("FAKE_EXIT_DEFAULT", "0")))
raise SystemExit(code)
"""

FAKE_LOGGER = """#!/usr/bin/env python3
import json, os, sys
log = os.environ.get("FAKE_LAUNCHER_LOG")
if log:
    with open(log, "a", encoding="utf-8") as handle:
        handle.write(json.dumps(sys.argv[1:]) + "\\n")
raise SystemExit(int(os.environ.get("FAKE_LAUNCHER_EXIT", "0")))
"""


class HpcScriptTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.bin = self.root / "bin"
        self.bin.mkdir()
        self.solver = write_executable(self.bin / "fake-solver", FAKE_SOLVER)
        self.package = make_package(self.root / "pkg.msl", [1, 2, 3, 5, 6, 9])
        self.ten_package = make_package(self.root / "ten.msl", list(range(1, 11)))

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def run_cmd(
        self,
        args: list[str],
        *,
        env: dict[str, str] | None = None,
        cwd: Path | None = None,
    ) -> subprocess.CompletedProcess[str]:
        merged = os.environ.copy()
        merged.pop("MOCASSIN_SIM", None)
        if env:
            merged.update(env)
        return subprocess.run(
            args,
            capture_output=True,
            text=True,
            env=merged,
            cwd=str(cwd or self.root),
            check=False,
        )

    def submit(self, *args: str, cwd: Path | None = None, env: dict[str, str] | None = None):
        return self.run_cmd([sys.executable, str(SUBMIT), *args], cwd=cwd, env=env)

    # Selector and slurm-submit -----------------------------------------

    def test_selector_vectors_match_the_rust_grammar(self) -> None:
        for selector in ("all", "1,2,3", "5,2,2", "1-2,3-4", " 1 , 3 "):
            result = self.submit("--db", str(self.ten_package), "--jobs", selector)
            self.assertEqual(result.returncode, 0, (selector, result.stderr))
        for selector in ("", "0", "-1", "+1", "1-", "-2", "3-1", "1-2-3", "1,,2", "1,", "abc", "1.5", "ALL", "all,2", "1 2", "7"):
            result = self.submit("--db", str(self.package), "--jobs", selector)
            self.assertEqual(result.returncode, 2, (selector, result.stdout, result.stderr))
        selector_file = self.root / "jobs.txt"
        selector_file.write_text("\ufeff# header\n\n1-2\n 5\n# tail\n9\n", encoding="utf-8")
        result = self.submit("--db", str(self.package), "--jobs", f"@{selector_file}")
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_slurm_submit_contiguous_prints_sbatch_command_and_array_range(self) -> None:
        result = self.submit("--db", str(self.package), "--jobs", "1-3")
        self.assertEqual(result.returncode, 0, result.stderr)
        argv = shlex.split(result.stdout.strip())
        self.assertEqual(argv[0], "sbatch")
        self.assertIn("--array=1-3", argv)
        self.assertEqual(argv[-1], str(self.package))
        self.assertTrue(argv[-2].endswith("slurm-array.sbatch"))
        result = self.submit("--db", str(self.ten_package), "--jobs", "all")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("--array=1-10", shlex.split(result.stdout.strip()))

    def test_slurm_submit_non_contiguous_writes_sorted_unique_job_list_and_zero_based_array(
        self,
    ) -> None:
        job_list = self.root / "jobs.lst"
        result = self.submit(
            "--db",
            str(self.package),
            "--jobs",
            "9,5,2,2",
            "--job-list",
            str(job_list),
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(job_list.read_text(encoding="utf-8"), "2\n5\n9\n")
        argv = shlex.split(result.stdout.strip())
        self.assertIn("--array=0-2", argv)
        self.assertEqual(argv[-1], str(job_list))
        self.assertEqual(argv[-2], str(self.package))

    def test_slurm_submit_parallel_is_an_array_throttle_and_account_partition_time_mem_map_to_flags(
        self,
    ) -> None:
        result = self.submit(
            "--db",
            str(self.ten_package),
            "--jobs",
            "1-10",
            "--parallel",
            "4",
            "--account",
            "acct",
            "--partition",
            "gpu",
            "--time",
            "01:00:00",
            "--mem",
            "2G",
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        argv = shlex.split(result.stdout.strip())
        for token in (
            "--array=1-10%4",
            "--account=acct",
            "--partition=gpu",
            "--time=01:00:00",
            "--mem=2G",
        ):
            self.assertIn(token, argv, argv)

    def test_slurm_submit_quoting_and_no_shell_evaluation_with_spaces_and_metacharacters(
        self,
    ) -> None:
        weird_dir = self.root / "dir with spaces"
        weird_dir.mkdir()
        weird_pkg = make_package(weird_dir / "pkg $(touch pwned);.msl", [1, 2])
        fake_sbatch = write_executable(
            self.bin / "sbatch", "#!/usr/bin/env bash\nprintf '%s\\n' \"$@\" > \"$FAKE_LAUNCHER_LOG\"\n"
        )
        log = self.root / "sbatch.log"
        marker = self.root / "pwned"
        result = self.submit(
            "--db",
            str(weird_pkg),
            "--jobs",
            "1-2",
            "--account",
            "acct; touch pwned",
            "--submit",
            env={"PATH": f"{self.bin}:{os.environ['PATH']}", "FAKE_LAUNCHER_LOG": str(log)},
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertFalse(marker.exists(), "shell evaluated a metacharacter")
        logged = log.read_text(encoding="utf-8").splitlines()
        self.assertIn("--account=acct; touch pwned", logged)
        printed = shlex.split(result.stdout.strip())
        self.assertIn(str(weird_pkg), printed)
        self.assertEqual(fake_sbatch.exists(), True)

    def test_slurm_submit_submit_flag_uses_argv_with_a_fake_sbatch(self) -> None:
        log = self.root / "fake-sbatch.jsonl"
        write_executable(
            self.bin / "sbatch",
            FAKE_LOGGER,
        )
        result = self.submit(
            "--db",
            str(self.package),
            "--jobs",
            "1-2",
            "--submit",
            env={"PATH": f"{self.bin}:{os.environ['PATH']}", "FAKE_LAUNCHER_LOG": str(log)},
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        argv = json.loads(log.read_text(encoding="utf-8").strip().splitlines()[0])
        self.assertEqual(argv[0], "--array=1-2")
        self.assertEqual(argv[-1], str(self.package))
        self.assertTrue(argv[-2].endswith("slurm-array.sbatch"))

    def test_selector_rejects_repeated_amplified_ranges_and_huge_files(self) -> None:
        amplified = self.root / "amplified.txt"
        amplified.write_text("1-99999\n" * 20_000, encoding="utf-8")
        self.assertLess(amplified.stat().st_size, 1_048_576)
        huge = self.root / "huge.txt"
        huge.write_text("1\n" * 600_000, encoding="utf-8")
        self.assertGreater(huge.stat().st_size, 1_048_576)
        overlap = self.root / "overlap.txt"
        overlap.write_text("1-60000\n1-60000\n", encoding="utf-8")

        submit_cases = [
            ["--db", str(self.package), "--jobs", "1-99999,1-99999"],
            ["--db", str(self.package), "--jobs", f"@{amplified}"],
            ["--db", str(self.package), "--jobs", f"@{overlap}"],
            ["--db", str(self.package), "--jobs", f"@{huge}"],
        ]
        for args in submit_cases:
            result = subprocess.run(
                [sys.executable, str(SUBMIT), *args],
                capture_output=True,
                text=True,
                cwd=str(self.root),
                timeout=5,
                check=False,
            )
            self.assertEqual(result.returncode, 2, (args, result.stdout, result.stderr))

        mpi_cases = [
            ["--jobs", "1-99999,1-99999"],
            ["--jobs", f"@{amplified}"],
            ["--jobs", f"@{overlap}"],
            ["--jobs", f"@{huge}"],
        ]
        for args in mpi_cases:
            result = subprocess.run(
                [sys.executable, str(MPI), "--db", str(self.package), *args],
                capture_output=True,
                text=True,
                cwd=str(self.root),
                timeout=5,
                check=False,
            )
            self.assertEqual(result.returncode, 2, (args, result.stdout, result.stderr))

    def test_slurm_submit_rejects_bad_selector_unknown_jobs_empty_file_and_bad_parallel(self) -> None:
        for args in (
            ["--jobs", "0"],
            ["--jobs", "1", "--parallel", "0"],
            ["--jobs", "1", "--parallel", "257"],
            ["--jobs", "7"],
            ["--jobs", "@missing.txt"],
        ):
            result = self.submit("--db", str(self.package), *args)
            self.assertEqual(result.returncode, 2, (args, result.stdout, result.stderr))
        empty = self.root / "empty.txt"
        empty.write_text("# only a comment\n", encoding="utf-8")
        result = self.submit("--db", str(self.package), "--jobs", f"@{empty}")
        self.assertEqual(result.returncode, 2)

    # Slurm/PBS scripts ------------------------------------------------

    def test_slurm_array_sbatch_direct_and_list_modes_with_a_fake_solver(self) -> None:
        log = self.root / "solver.jsonl"
        env = {
            "MOCASSIN_SIM": str(self.solver),
            "FAKE_SOLVER_LOG": str(log),
            "SLURM_ARRAY_TASK_ID": "5",
            "SLURM_SUBMIT_DIR": str(self.root / "jobs"),
        }
        result = self.run_cmd(["bash", str(SLURM), "pkg.msl"], env=env)
        self.assertEqual(result.returncode, 0, result.stderr)
        args = json.loads(log.read_text(encoding="utf-8").splitlines()[0])["args"]
        self.assertEqual(args, ["--db", "pkg.msl", "--job", "5", "--io-root", env["SLURM_SUBMIT_DIR"]])

        job_list = self.root / "jobs.txt"
        job_list.write_text("1\n5\n9\n", encoding="utf-8")
        log.unlink()
        env["SLURM_ARRAY_TASK_ID"] = "1"
        result = self.run_cmd(["bash", str(SLURM), "pkg.msl", str(job_list)], env=env)
        self.assertEqual(result.returncode, 0, result.stderr)
        args = json.loads(log.read_text(encoding="utf-8").splitlines()[0])["args"]
        self.assertEqual(args[3], "5")

    def test_slurm_array_sbatch_rejects_malformed_and_injection_task_ids_without_side_effects(
        self,
    ) -> None:
        job_list = self.root / "jobs.txt"
        job_list.write_text("1\n5\n", encoding="utf-8")
        log = self.root / "solver.jsonl"
        marker = self.root / "injected"
        for raw in ("abc", "0+1", f"1+$(touch {marker})", "-1", "+1", "01", "", "100000"):
            for list_args in ([], [str(job_list)]):
                if log.exists():
                    log.unlink()
                env = {
                    "MOCASSIN_SIM": str(self.solver),
                    "FAKE_SOLVER_LOG": str(log),
                    "SLURM_ARRAY_TASK_ID": raw,
                    "SLURM_SUBMIT_DIR": str(self.root / "jobs"),
                }
                result = self.run_cmd(["bash", str(SLURM), "pkg.msl", *list_args], env=env)
                self.assertEqual(result.returncode, 2, (raw, list_args, result.stdout, result.stderr))
                self.assertFalse(log.exists(), (raw, list_args))
                self.assertFalse(marker.exists(), (raw, list_args))
        env = {
            "MOCASSIN_SIM": str(self.solver),
            "SLURM_ARRAY_TASK_ID": "0",
            "SLURM_SUBMIT_DIR": str(self.root / "jobs"),
        }
        self.assertEqual(self.run_cmd(["bash", str(SLURM), "pkg.msl"], env=env).returncode, 2)
        env["SLURM_ARRAY_TASK_ID"] = "2"
        self.assertEqual(
            self.run_cmd(["bash", str(SLURM), "pkg.msl", str(job_list)], env=env).returncode,
            2,
        )

    def test_pbs_array_maps_pbs_arrayid_pbs_array_index_and_pbs_o_workdir_with_a_fake_solver(
        self,
    ) -> None:
        log = self.root / "solver.jsonl"
        workdir = self.root / "pbs work"
        workdir.mkdir()
        base_env = {
            "MOCASSIN_SIM": str(self.solver),
            "FAKE_SOLVER_LOG": str(log),
            "MOCASSIN_DB": "pkg.msl",
            "PBS_O_WORKDIR": str(workdir),
        }
        for variable in ("PBS_ARRAYID", "PBS_ARRAY_INDEX"):
            env = dict(base_env, **{variable: "3"})
            result = self.run_cmd(["bash", str(PBS)], env=env)
            self.assertEqual(result.returncode, 0, (variable, result.stderr))
            args = json.loads(log.read_text(encoding="utf-8").splitlines()[0])["args"]
            self.assertEqual(args, ["--db", "pkg.msl", "--job", "3", "--io-root", str(workdir)])
            log.unlink()
        job_list = self.root / "jobs.txt"
        job_list.write_text("1\n5\n9\n", encoding="utf-8")
        env = dict(base_env, PBS_ARRAY_INDEX="1", MOCASSIN_JOB_LIST=str(job_list))
        result = self.run_cmd(["bash", str(PBS)], env=env)
        self.assertEqual(result.returncode, 0, result.stderr)
        args = json.loads(log.read_text(encoding="utf-8").splitlines()[0])["args"]
        self.assertEqual(args[3], "5")

    def test_pbs_array_rejects_malformed_and_injection_array_ids_and_conflicting_variables(
        self,
    ) -> None:
        job_list = self.root / "jobs.txt"
        job_list.write_text("1\n5\n", encoding="utf-8")
        log = self.root / "solver.jsonl"
        marker = self.root / "injected"
        for raw in ("abc", "0+1", f"1+$(touch {marker})", "-1", "+1", "01", "", "100000"):
            for variable in ("PBS_ARRAYID", "PBS_ARRAY_INDEX"):
                if log.exists():
                    log.unlink()
                env = {
                    "MOCASSIN_SIM": str(self.solver),
                    "FAKE_SOLVER_LOG": str(log),
                    "MOCASSIN_DB": "pkg.msl",
                    "PBS_O_WORKDIR": str(self.root),
                    variable: raw,
                }
                result = self.run_cmd(["bash", str(PBS)], env=env)
                self.assertEqual(result.returncode, 2, (variable, raw, result.stdout, result.stderr))
                self.assertFalse(log.exists())
                self.assertFalse(marker.exists())
        env = {
            "MOCASSIN_SIM": str(self.solver),
            "FAKE_SOLVER_LOG": str(log),
            "MOCASSIN_DB": "pkg.msl",
            "PBS_O_WORKDIR": str(self.root),
            "PBS_ARRAY_INDEX": "1",
            "PBS_ARRAYID": "2",
        }
        self.assertEqual(self.run_cmd(["bash", str(PBS)], env=env).returncode, 2)
        self.assertFalse(log.exists())

    # mpi-run ----------------------------------------------------------

    def test_mpi_run_prints_quoted_mpiexec_and_srun_commands(self) -> None:
        for launcher in ("mpiexec", "srun"):
            result = self.run_cmd(
                [
                    sys.executable,
                    str(MPI),
                    "--db",
                    str(self.package),
                    "--jobs",
                    "1-2",
                    "--ranks",
                    "2",
                    "--launcher",
                    launcher,
                    "--assignment",
                    "contiguous",
                ]
            )
            self.assertEqual(result.returncode, 0, result.stderr)
            argv = shlex.split(result.stdout.strip())
            self.assertEqual(argv[0], launcher)
            self.assertEqual(argv[1:3], ["-n", "2"])
            self.assertIn("--worker", argv)
            self.assertIn("--assignment", argv)

    def _worker_jobs(
        self,
        selector: str,
        ranks: int,
        assignment: str,
        package: Path,
        env_extra: dict[str, str] | None = None,
    ) -> tuple[list[list[int]], list[subprocess.CompletedProcess[str]]]:
        results = []
        assignments = []
        for rank in range(ranks):
            log = self.root / f"solver-{rank}.jsonl"
            if log.exists():
                log.unlink()
            env = {
                "OMPI_COMM_WORLD_RANK": str(rank),
                "FAKE_SOLVER_LOG": str(log),
                **(env_extra or {}),
            }
            result = self.run_cmd(
                [
                    sys.executable,
                    str(MPI),
                    "--worker",
                    "--db",
                    str(package),
                    "--jobs",
                    selector,
                    "--io-root",
                    str(self.root / "jobs"),
                    "--ranks",
                    str(ranks),
                    "--assignment",
                    assignment,
                    "--solver",
                    str(self.solver),
                ],
                env=env,
            )
            results.append(result)
            jobs = []
            if log.exists():
                for line in log.read_text(encoding="utf-8").splitlines():
                    args = json.loads(line)["args"]
                    jobs.append(int(args[args.index("--job") + 1]))
            assignments.append(jobs)
        return assignments, results

    def test_mpi_run_contiguous_and_round_robin_partitions_are_disjoint_and_complete(self) -> None:
        for assignment in ("contiguous", "round-robin"):
            assignments, results = self._worker_jobs("1-2,3,5,6,9", 4, assignment, self.package)
            for result in results:
                self.assertEqual(result.returncode, 0, result.stderr)
            combined = sorted(job for jobs in assignments for job in jobs)
            self.assertEqual(combined, [1, 2, 3, 5, 6, 9], (assignment, assignments))
            if assignment == "contiguous":
                self.assertEqual(assignments[0], [1, 2])
                self.assertEqual(assignments[1], [3, 5])

    def test_mpi_run_worker_uses_rank_env_and_shard_prefixed_redirects_for_four_and_five_digit_widths(
        self,
    ) -> None:
        four = make_package(self.root / "four.msl", [1, 999])
        log = self.root / "solver.jsonl"
        env = {"OMPI_COMM_WORLD_RANK": "0", "FAKE_SOLVER_LOG": str(log)}
        result = self.run_cmd(
            [
                sys.executable,
                str(MPI),
                "--worker",
                "--db",
                str(four),
                "--jobs",
                "1,999",
                "--io-root",
                str(self.root / "jobs"),
                "--ranks",
                "1",
                "--solver",
                str(self.solver),
            ],
            env=env,
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        logged = [json.loads(line)["args"] for line in log.read_text(encoding="utf-8").splitlines()]
        self.assertEqual(logged[0][logged[0].index("--stdout") + 1], "0001-stdout.log")
        self.assertEqual(logged[1][logged[1].index("--stdout") + 1], "0999-stdout.log")
        self.assertEqual(logged[1][logged[1].index("--log-file") + 1], "0999-stderr.log")

        five = make_package(self.root / "five.msl", [1, 10000])
        log.unlink()
        result = self.run_cmd(
            [
                sys.executable,
                str(MPI),
                "--worker",
                "--db",
                str(five),
                "--jobs",
                "1,10000",
                "--io-root",
                str(self.root / "jobs"),
                "--ranks",
                "1",
                "--solver",
                str(self.solver),
            ],
            env=env,
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        logged = [json.loads(line)["args"] for line in log.read_text(encoding="utf-8").splitlines()]
        self.assertEqual(logged[0][logged[0].index("--stdout") + 1], "00001-stdout.log")
        self.assertEqual(logged[1][logged[1].index("--stdout") + 1], "10000-stdout.log")

    def test_mpi_run_worker_continues_after_failure_and_returns_first_failure_code(self) -> None:
        log = self.root / "solver.jsonl"
        result = self.run_cmd(
            [
                sys.executable,
                str(MPI),
                "--worker",
                "--db",
                str(self.package),
                "--jobs",
                "1-3",
                "--ranks",
                "1",
                "--solver",
                str(self.solver),
            ],
            env={
                "OMPI_COMM_WORLD_RANK": "0",
                "FAKE_SOLVER_LOG": str(log),
                "FAKE_EXIT_MAP": "2:12,3:14",
            },
        )
        self.assertEqual(result.returncode, 12, result.stderr)
        lines = result.stdout.strip().splitlines()
        self.assertEqual(lines[0], "job 1 completed exit=0")
        self.assertEqual(lines[1], "job 2 failed exit=12")
        self.assertEqual(lines[2], "job 3 failed exit=14")
        run_jobs = [
            int(json.loads(line)["args"][json.loads(line)["args"].index("--job") + 1])
            for line in log.read_text(encoding="utf-8").splitlines()
        ]
        self.assertEqual(run_jobs, [1, 2, 3])

    def test_mpi_run_worker_treats_exit_fifteen_as_failure_and_continues(self) -> None:
        log = self.root / "solver.jsonl"
        result = self.run_cmd(
            [
                sys.executable,
                str(MPI),
                "--worker",
                "--db",
                str(self.package),
                "--jobs",
                "1-2",
                "--ranks",
                "1",
                "--solver",
                str(self.solver),
            ],
            env={
                "OMPI_COMM_WORLD_RANK": "0",
                "FAKE_SOLVER_LOG": str(log),
                "FAKE_EXIT_MAP": "1:15",
            },
        )
        self.assertEqual(result.returncode, 15, result.stderr)
        lines = result.stdout.strip().splitlines()
        self.assertEqual(lines[0], "job 1 cancelled exit=15")
        self.assertEqual(lines[1], "job 2 completed exit=0")
        ran = [
            int(json.loads(line)["args"][json.loads(line)["args"].index("--job") + 1])
            for line in log.read_text(encoding="utf-8").splitlines()
        ]
        self.assertEqual(ran, [1, 2])

    def test_mpi_run_worker_exit_rules_all_zero_all_eighteen_mixed_and_empty(self) -> None:
        def run(env_extra: dict[str, str], selector: str = "1-2", ranks: str = "1", rank: str = "0"):
            return self.run_cmd(
                [
                    sys.executable,
                    str(MPI),
                    "--worker",
                    "--db",
                    str(self.package),
                    "--jobs",
                    selector,
                    "--ranks",
                    ranks,
                    "--solver",
                    str(self.solver),
                ],
                env={"OMPI_COMM_WORLD_RANK": rank, **env_extra},
            )

        self.assertEqual(run({"FAKE_EXIT_DEFAULT": "0"}).returncode, 0)
        self.assertEqual(run({"FAKE_EXIT_DEFAULT": "18"}).returncode, 18)
        self.assertEqual(run({"FAKE_EXIT_MAP": "1:0,2:18"}).returncode, 0)
        empty = run({}, selector="1", ranks="2", rank="1")
        self.assertEqual(empty.returncode, 0)
        self.assertEqual(empty.stdout, "")

    def test_mpi_run_run_uses_argv_with_a_fake_launcher(self) -> None:
        log = self.root / "launcher.jsonl"
        write_executable(self.bin / "mpiexec", FAKE_LOGGER)
        marker = self.root / "pwned"
        weird = self.root / "pkg;touch pwned.msl"
        # Keep the package valid for the SQLite validation while containing shell metacharacters.
        connection = sqlite3.connect(weird)
        connection.execute("CREATE TABLE jobs (job_id INTEGER PRIMARY KEY)")
        connection.execute("INSERT INTO jobs VALUES (1)")
        connection.commit()
        connection.close()
        result = self.run_cmd(
            [
                sys.executable,
                str(MPI),
                "--db",
                str(weird),
                "--jobs",
                "1",
                "--run",
                "--",
                "--log-level",
                "error",
            ],
            env={"PATH": f"{self.bin}:{os.environ['PATH']}", "FAKE_LAUNCHER_LOG": str(log)},
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertFalse(marker.exists())
        argv = json.loads(log.read_text(encoding="utf-8").strip().splitlines()[0])
        self.assertEqual(argv[0], "-n")
        self.assertIn(str(weird), argv)
        self.assertEqual(argv[-2:], ["--log-level", "error"])

    def test_mpi_run_run_propagates_the_fake_launcher_return_code(self) -> None:
        write_executable(self.bin / "srun", FAKE_LOGGER)
        result = self.run_cmd(
            [
                sys.executable,
                str(MPI),
                "--db",
                str(self.package),
                "--jobs",
                "1",
                "--launcher",
                "srun",
                "--run",
            ],
            env={
                "PATH": f"{self.bin}:{os.environ['PATH']}",
                "FAKE_LAUNCHER_EXIT": "3",
            },
        )
        self.assertEqual(result.returncode, 3)

    def test_mpi_run_rejects_seed_and_forbidden_arguments_in_both_forms(self) -> None:
        log = self.root / "solver.jsonl"
        base = [
            sys.executable,
            str(MPI),
            "--db",
            str(self.package),
            "--jobs",
            "1",
            "--solver",
            str(self.solver),
            "--",
        ]
        forbidden = [
            ["--seed", "00" * 32],
            [f"--seed={'00' * 32}"],
            ["--db", "x"],
            ["--db=x"],
            ["--job", "1"],
            ["--job=1"],
            ["--io", "x"],
            ["--io=x"],
            ["--io-root", "x"],
            ["--io-root=x"],
            ["--stdout", "0001-stdout.log"],
            ["--stdout=0001-stdout.log"],
            ["--log-file", "0001-stderr.log"],
            ["--log-file=0001-stderr.log"],
            ["--dry-run"],
            ["--validate-only"],
            ["--extension", "x.so"],
            ["--extension-config", "{}"],
            ["--help"],
            ["--version"],
            ["--unknown"],
            ["positional"],
        ]
        for extra in forbidden:
            result = self.run_cmd([*base, *extra], env={"FAKE_SOLVER_LOG": str(log)})
            self.assertEqual(result.returncode, 2, (extra, result.stdout, result.stderr))
            self.assertFalse(log.exists(), extra)

    def test_mpi_run_allow_list_keeps_extension_selection_rejected_and_no_extensions_allowed(self) -> None:
        log = self.root / "solver.jsonl"
        base = [
            sys.executable,
            str(MPI),
            "--worker",
            "--db",
            str(self.package),
            "--jobs",
            "1",
            "--ranks",
            "1",
            "--solver",
            str(self.solver),
            "--",
        ]
        for extra in (
            ["--extension", "builtin:mmcfe"],
            ["--extension=builtin:mmcfe"],
            ["--extension-config", "{}"],
        ):
            result = self.run_cmd(
                [*base, *extra],
                env={"OMPI_COMM_WORLD_RANK": "0", "FAKE_SOLVER_LOG": str(log)},
            )
            self.assertEqual(result.returncode, 2, (extra, result.stdout, result.stderr))
            self.assertFalse(log.exists(), extra)
        result = self.run_cmd(
            [*base, "--no-extensions"],
            env={"OMPI_COMM_WORLD_RANK": "0", "FAKE_SOLVER_LOG": str(log)},
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(log.exists())
        args = json.loads(log.read_text(encoding="utf-8").splitlines()[0])["args"]
        self.assertIn("--no-extensions", args)

    def test_mpi_run_allows_valid_shared_options_and_forwards_them(self) -> None:
        log = self.root / "solver.jsonl"
        result = self.run_cmd(
            [
                sys.executable,
                str(MPI),
                "--worker",
                "--db",
                str(self.package),
                "--jobs",
                "1",
                "--ranks",
                "1",
                "--solver",
                str(self.solver),
                "--",
                "--no-state",
                "--no-extensions",
                "--threads",
                "2",
                "--threads=3",
                "--jump-log-max-ev",
                "2.5",
                "--log-level",
                "error",
                "--log-format=json",
            ],
            env={"OMPI_COMM_WORLD_RANK": "0", "FAKE_SOLVER_LOG": str(log)},
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        args = json.loads(log.read_text(encoding="utf-8").splitlines()[0])["args"]
        for token in (
            "--no-state",
            "--no-extensions",
            "--threads",
            "2",
            "--threads=3",
            "--jump-log-max-ev",
            "2.5",
            "--log-level",
            "error",
            "--log-format=json",
        ):
            self.assertIn(token, args)

    def test_hpc_scripts_have_spdx_headers_shebang_executable_bits_and_stdlib_only_imports(self) -> None:
        import ast

        for path in (SUBMIT, SLURM, PBS, MPI):
            self.assertTrue(path.is_file(), path)
            self.assertTrue(os.access(path, os.X_OK), f"{path} is not executable")
            head = "\n".join(path.read_text(encoding="utf-8").splitlines()[:5])
            self.assertIn("# SPDX-License-Identifier: MIT", head, path)
            self.assertTrue(path.read_text(encoding="utf-8").startswith("#!"), path)
        for path in (SUBMIT, MPI):
            tree = ast.parse(path.read_text(encoding="utf-8"))
            for node in ast.walk(tree):
                names = []
                if isinstance(node, ast.Import):
                    names = [alias.name.split(".")[0] for alias in node.names]
                elif isinstance(node, ast.ImportFrom) and node.module:
                    names = [node.module.split(".")[0]]
                for name in names:
                    self.assertIn(name, sys.stdlib_module_names, f"{path}: {name}")


if __name__ == "__main__":
    unittest.main()
