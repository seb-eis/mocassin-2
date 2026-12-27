// SPDX-License-Identifier: MIT

//! Scheduler-harness tests for the thin shell wrappers under `tools/hpc/`.

#![cfg(unix)]

mod support;

use std::fs;
use std::os::unix::fs::PermissionsExt;
use std::path::{Path, PathBuf};
use std::process::{Command, Output};

use support::{TempDir, tuned_all_package};

fn script(name: &str) -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../../../tools/hpc")
        .join(name)
}

fn run_script(script_name: &str, args: &[&str], env: &[(&str, String)]) -> Output {
    let mut command = Command::new("bash");
    command.arg(script(script_name));
    command.args(args);
    for (key, value) in env {
        command.env(key, value);
    }
    command.output().expect("run HPC script")
}

fn fake_solver(directory: &TempDir, log: &Path) -> PathBuf {
    let path = directory.join("fake-solver");
    let content = format!(
        "#!/usr/bin/env bash\nprintf '%s\\n' \"$@\" > \"{}\"\n",
        log.display()
    );
    fs::write(&path, content).expect("write fake solver");
    let mut permissions = fs::metadata(&path).expect("metadata").permissions();
    permissions.set_mode(0o755);
    fs::set_permissions(&path, permissions).expect("chmod fake solver");
    path
}

fn stdout(output: &Output) -> String {
    String::from_utf8_lossy(&output.stdout).into_owned()
}

#[test]
fn slurm_array_runs_the_ceria_sample_into_the_computed_shard() {
    let temp = TempDir::new("hpc-slurm-ceria");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = run_script(
        "slurm-array.sbatch",
        &[package.to_str().expect("utf8")],
        &[
            (
                "MOCASSIN_SIM",
                env!("CARGO_BIN_EXE_mocassin-sim").to_owned(),
            ),
            ("SLURM_ARRAY_TASK_ID", "1".to_owned()),
            ("SLURM_SUBMIT_DIR", root.to_str().expect("utf8").to_owned()),
        ],
    );
    assert_eq!(
        output.status.code(),
        Some(0),
        "{}",
        String::from_utf8_lossy(&output.stderr)
    );
    let shard = root.join("0000-0999");
    assert!(shard.join("0001-run.mcs").is_file());
    assert!(shard.join("0001-solver.json").is_file());
    assert!(shard.join("0001-stdout.log").is_file());
    assert!(shard.join("0001-stderr.log").is_file());
}

#[test]
fn slurm_array_list_mode_maps_zero_based_task_id_and_direct_mode_uses_job_id() {
    let temp = TempDir::new("hpc-slurm-modes");
    let package = tuned_all_package(&temp, 1, 0);
    let package_text = package.to_str().expect("utf8").to_owned();
    let direct_root = temp.join("direct");
    let direct = run_script(
        "slurm-array.sbatch",
        &[&package_text],
        &[
            (
                "MOCASSIN_SIM",
                env!("CARGO_BIN_EXE_mocassin-sim").to_owned(),
            ),
            ("SLURM_ARRAY_TASK_ID", "2".to_owned()),
            (
                "SLURM_SUBMIT_DIR",
                direct_root.to_str().expect("utf8").to_owned(),
            ),
        ],
    );
    assert_eq!(direct.status.code(), Some(0), "{direct:?}");
    assert!(direct_root.join("0000-0999/0002-solver.json").is_file());
    assert!(!direct_root.join("0000-0999/0001-solver.json").exists());

    let list = temp.join("jobs.txt");
    fs::write(&list, "1\n2\n3\n").expect("write list");
    let list_root = temp.join("list");
    let list_output = run_script(
        "slurm-array.sbatch",
        &[&package_text, list.to_str().expect("utf8")],
        &[
            (
                "MOCASSIN_SIM",
                env!("CARGO_BIN_EXE_mocassin-sim").to_owned(),
            ),
            ("SLURM_ARRAY_TASK_ID", "1".to_owned()),
            (
                "SLURM_SUBMIT_DIR",
                list_root.to_str().expect("utf8").to_owned(),
            ),
        ],
    );
    assert_eq!(list_output.status.code(), Some(0), "{list_output:?}");
    assert!(list_root.join("0000-0999/0002-solver.json").is_file());
    assert!(!list_root.join("0000-0999/0001-solver.json").exists());
}

#[test]
fn slurm_array_rejects_malformed_raw_task_ids_before_arithmetic_or_line_lookup() {
    let temp = TempDir::new("hpc-slurm-bad-id");
    let log = temp.join("solver.log");
    let solver = fake_solver(&temp, &log);
    let marker = temp.join("injected");
    let list = temp.join("jobs.txt");
    fs::write(&list, "1\n2\n").expect("write list");
    for raw in [
        "abc".to_owned(),
        "0+1".to_owned(),
        format!("1+$(touch {})", marker.display()),
        "-1".to_owned(),
        "+1".to_owned(),
        "01".to_owned(),
        String::new(),
        "100000".to_owned(),
    ] {
        for extra in [vec![], vec![list.to_str().expect("utf8")]] {
            let mut args = vec!["package.msl"];
            args.extend(extra.iter().copied());
            let output = run_script(
                "slurm-array.sbatch",
                &args,
                &[
                    ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
                    ("SLURM_ARRAY_TASK_ID", raw.clone()),
                    (
                        "SLURM_SUBMIT_DIR",
                        temp.path().to_str().expect("utf8").to_owned(),
                    ),
                ],
            );
            assert_eq!(output.status.code(), Some(2), "{raw} {args:?}");
            assert!(!log.exists(), "{raw} {args:?}");
            assert!(!marker.exists(), "{raw} {args:?}");
        }
    }
    let direct_zero = run_script(
        "slurm-array.sbatch",
        &["package.msl"],
        &[
            ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
            ("SLURM_ARRAY_TASK_ID", "0".to_owned()),
            (
                "SLURM_SUBMIT_DIR",
                temp.path().to_str().expect("utf8").to_owned(),
            ),
        ],
    );
    assert_eq!(direct_zero.status.code(), Some(2));
    let past_end = run_script(
        "slurm-array.sbatch",
        &["package.msl", list.to_str().expect("utf8")],
        &[
            ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
            ("SLURM_ARRAY_TASK_ID", "2".to_owned()),
            (
                "SLURM_SUBMIT_DIR",
                temp.path().to_str().expect("utf8").to_owned(),
            ),
        ],
    );
    assert_eq!(past_end.status.code(), Some(2));
}

#[test]
fn slurm_array_rejects_invalid_job_list_lines_and_paths_without_calling_the_solver() {
    let temp = TempDir::new("hpc-slurm-bad-list");
    let log = temp.join("solver.log");
    let solver = fake_solver(&temp, &log);
    for (name, contents) in [
        ("empty", ""),
        ("comment", "# comment\n"),
        ("invalid", "abc\n"),
        ("zero", "0\n"),
        ("leading", "01\n"),
    ] {
        let list = temp.path().join(format!("{name}.txt"));
        fs::write(&list, contents).expect("write list");
        let output = run_script(
            "slurm-array.sbatch",
            &["package.msl", list.to_str().expect("utf8")],
            &[
                ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
                ("SLURM_ARRAY_TASK_ID", "0".to_owned()),
                (
                    "SLURM_SUBMIT_DIR",
                    temp.path().to_str().expect("utf8").to_owned(),
                ),
            ],
        );
        assert_eq!(output.status.code(), Some(2), "{name}");
        assert!(!log.exists(), "{name}");
    }
    let missing = run_script(
        "slurm-array.sbatch",
        &["package.msl", "missing-list.txt"],
        &[
            ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
            ("SLURM_ARRAY_TASK_ID", "0".to_owned()),
            (
                "SLURM_SUBMIT_DIR",
                temp.path().to_str().expect("utf8").to_owned(),
            ),
        ],
    );
    assert_eq!(missing.status.code(), Some(2));
    assert!(!log.exists());
}

#[test]
fn pbs_array_maps_pbs_arrayid_index_and_job_list_without_a_scheduler() {
    let temp = TempDir::new("hpc-pbs");
    let log = temp.join("solver.log");
    let solver = fake_solver(&temp, &log);
    let workdir = temp.join("work");
    fs::create_dir_all(&workdir).expect("workdir");
    let work = workdir.to_str().expect("utf8").to_owned();
    for variable in ["PBS_ARRAYID", "PBS_ARRAY_INDEX"] {
        let output = run_script(
            "pbs-array.pbs",
            &[],
            &[
                ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
                ("MOCASSIN_DB", "package.msl".to_owned()),
                ("PBS_O_WORKDIR", work.clone()),
                (variable, "3".to_owned()),
            ],
        );
        assert_eq!(output.status.code(), Some(0), "{variable} {output:?}");
        let args = fs::read_to_string(&log).expect("solver log");
        let args: Vec<&str> = args.lines().collect();
        assert_eq!(
            args,
            [
                "--db",
                "package.msl",
                "--job",
                "3",
                "--io-root",
                work.as_str()
            ]
        );
        fs::remove_file(&log).expect("clear log");
    }
    let list = temp.join("jobs.txt");
    fs::write(&list, "1\n5\n9\n").expect("write list");
    let output = run_script(
        "pbs-array.pbs",
        &[],
        &[
            ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
            ("MOCASSIN_DB", "package.msl".to_owned()),
            ("PBS_O_WORKDIR", work.clone()),
            ("PBS_ARRAY_INDEX", "1".to_owned()),
            ("MOCASSIN_JOB_LIST", list.to_str().expect("utf8").to_owned()),
        ],
    );
    assert_eq!(output.status.code(), Some(0), "{output:?}");
    let args = fs::read_to_string(&log).expect("solver log");
    let args: Vec<&str> = args.lines().collect();
    assert_eq!(args[3], "5");
}

#[test]
fn pbs_array_rejects_malformed_raw_array_ids_before_arithmetic_or_line_lookup() {
    let temp = TempDir::new("hpc-pbs-bad-id");
    let log = temp.join("solver.log");
    let solver = fake_solver(&temp, &log);
    let marker = temp.join("injected");
    let list = temp.join("jobs.txt");
    fs::write(&list, "1\n2\n").expect("write list");
    for raw in [
        "abc".to_owned(),
        "0+1".to_owned(),
        format!("1+$(touch {})", marker.display()),
        "-1".to_owned(),
        "+1".to_owned(),
        "01".to_owned(),
        String::new(),
        "100000".to_owned(),
    ] {
        for variable in ["PBS_ARRAYID", "PBS_ARRAY_INDEX"] {
            let output = run_script(
                "pbs-array.pbs",
                &[],
                &[
                    ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
                    ("MOCASSIN_DB", "package.msl".to_owned()),
                    (
                        "PBS_O_WORKDIR",
                        temp.path().to_str().expect("utf8").to_owned(),
                    ),
                    (variable, raw.clone()),
                ],
            );
            assert_eq!(output.status.code(), Some(2), "{variable} {raw}");
            assert!(!log.exists());
            assert!(!marker.exists());
        }
    }
    let conflicting = run_script(
        "pbs-array.pbs",
        &[],
        &[
            ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
            ("MOCASSIN_DB", "package.msl".to_owned()),
            (
                "PBS_O_WORKDIR",
                temp.path().to_str().expect("utf8").to_owned(),
            ),
            ("PBS_ARRAY_INDEX", "1".to_owned()),
            ("PBS_ARRAYID", "2".to_owned()),
        ],
    );
    assert_eq!(conflicting.status.code(), Some(2));
    assert!(!log.exists());

    let malformed_list = temp.join("bad-list.txt");
    fs::write(&malformed_list, "1\nnot-a-job\n").expect("write list");
    let bad_line = run_script(
        "pbs-array.pbs",
        &[],
        &[
            ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
            ("MOCASSIN_DB", "package.msl".to_owned()),
            (
                "PBS_O_WORKDIR",
                temp.path().to_str().expect("utf8").to_owned(),
            ),
            ("PBS_ARRAYID", "1".to_owned()),
            (
                "MOCASSIN_JOB_LIST",
                malformed_list.to_str().expect("utf8").to_owned(),
            ),
        ],
    );
    assert_eq!(bad_line.status.code(), Some(2));
    assert!(!log.exists());
}

#[test]
fn slurm_array_rejects_missing_environment_without_invoking_the_solver() {
    let temp = TempDir::new("hpc-slurm-env");
    let log = temp.join("solver.log");
    let solver = fake_solver(&temp, &log);
    let output = run_script(
        "slurm-array.sbatch",
        &["package.msl"],
        &[
            ("MOCASSIN_SIM", solver.to_str().expect("utf8").to_owned()),
            ("SLURM_ARRAY_TASK_ID", "1".to_owned()),
        ],
    );
    assert_eq!(output.status.code(), Some(2));
    assert!(!log.exists());
    assert!(stdout(&output).is_empty());
    let path = script("slurm-array.sbatch");
    assert!(path.is_file());
}
