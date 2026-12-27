// SPDX-License-Identifier: MIT

//! Process tests for the `mocassin-sim batch` supervisor.

mod support;

use std::collections::BTreeSet;
use std::fs;
use std::path::Path;
use std::process::Output;

use serde_json::Value;

use support::{
    TempDir, command, corrupt_job_payload, mmc_package, retarget_job, run, ten_job_tuned_package,
    tiny_tuned_package, tuned_all_package,
};

fn stdout(output: &Output) -> String {
    String::from_utf8_lossy(&output.stdout).into_owned()
}

fn stderr(output: &Output) -> String {
    String::from_utf8_lossy(&output.stderr).into_owned()
}

fn code(output: &Output) -> i32 {
    output.status.code().expect("normal exit")
}

fn batch_args<'a>(package: &'a str, selector: &'a str, root: &'a str) -> Vec<&'a str> {
    vec![
        "batch",
        "--db",
        package,
        "--jobs",
        selector,
        "--io-root",
        root,
        "--log-level",
        "error",
    ]
}

fn summary(root: &Path, job_id: u32) -> Value {
    let text = fs::read_to_string(
        root.join("0000-0999")
            .join(format!("{job_id:04}-solver.json")),
    )
    .expect("solver.json");
    serde_json::from_str(&text).expect("parse solver.json")
}

fn job_lines(text: &str) -> Vec<&str> {
    text.lines()
        .filter(|line| line.starts_with("job "))
        .collect()
}

#[test]
fn batch_ten_job_ceria_acceptance_runs_with_parallel_four() {
    let temp = TempDir::new("batch-ten-acceptance");
    let package = ten_job_tuned_package(&temp);
    let root = temp.join("jobs");
    let package_text = package.to_str().expect("utf8");
    let root_text = root.to_str().expect("utf8");
    let output = run(&[
        "batch",
        "--db",
        package_text,
        "--jobs",
        "1-10",
        "--parallel",
        "4",
        "--io-root",
        root_text,
        "--log-level",
        "error",
    ]);
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let out = stdout(&output);
    let lines = job_lines(&out);
    assert_eq!(lines.len(), 10, "{out}");
    for job_id in 1..=10 {
        assert!(
            lines
                .iter()
                .any(|line| line.starts_with(&format!("job {job_id} completed "))),
            "missing completion line for {job_id}: {out}"
        );
    }
    assert!(
        out.lines().any(|line| {
            line.starts_with("batch finished total=10 succeeded=10 alreadyCompleted=0")
                && line.contains("exitCode=0")
        }),
        "{out}"
    );
    let mut hashes = BTreeSet::new();
    for job_id in 1..=10 {
        let value = summary(&root, job_id);
        assert_eq!(value["exitCode"], 0);
        hashes.insert(value["seedHash"].as_str().expect("seed hash").to_owned());
    }
    assert_eq!(hashes.len(), 10, "seeds must be independent");
}

#[test]
fn batch_continue_on_error_runs_all_selected_jobs_and_exits_zero() {
    let temp = TempDir::new("batch-continue");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = run(&batch_args(
        package.to_str().expect("utf8"),
        "1-3",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    for job_id in 1..=3 {
        assert_eq!(summary(&root, job_id)["exitCode"], 0);
    }
    assert_eq!(job_lines(&stdout(&output)).len(), 3);
}

#[test]
fn batch_parallel_runs_each_job_once_and_deduplicates_the_selector() {
    let temp = TempDir::new("batch-dedupe");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = run(&[
        "batch",
        "--db",
        package.to_str().expect("utf8"),
        "--jobs",
        "3,1,1,2,3",
        "--parallel",
        "2",
        "--io-root",
        root.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let out = stdout(&output);
    let lines = job_lines(&out);
    assert_eq!(lines.len(), 3, "{out}");
    let ids: BTreeSet<String> = lines
        .iter()
        .map(|line| line.split_whitespace().nth(1).expect("id").to_owned())
        .collect();
    assert_eq!(
        ids,
        ["1", "2", "3"].into_iter().map(str::to_owned).collect()
    );
}

#[test]
fn batch_human_stdout_has_one_completion_line_per_job_and_a_final_summary() {
    let temp = TempDir::new("batch-human");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = run(&[
        "batch",
        "--db",
        package.to_str().expect("utf8"),
        "--jobs",
        "1-3",
        "--parallel",
        "2",
        "--io-root",
        root.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let out = stdout(&output);
    assert_eq!(job_lines(&out).len(), 3, "{out}");
    let final_line = out
        .lines()
        .find(|line| line.starts_with("batch finished "))
        .expect("final line");
    assert!(final_line.contains("total=3"));
    assert!(final_line.contains("succeeded=3"));
    assert!(final_line.contains("exitCode=0"));
}

#[test]
fn batch_human_periodic_progress_line_appears_for_a_slow_job() {
    let temp = TempDir::new("batch-periodic-human");
    let package = tiny_tuned_package(&temp, 100_000, 0, false);
    let root = temp.join("jobs");
    let output = run(&batch_args(
        package.to_str().expect("utf8"),
        "1",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let out = stdout(&output);
    assert!(
        out.lines()
            .any(|line| line.starts_with("progress completed=")),
        "{out}"
    );
    assert!(
        out.lines().any(|line| line.starts_with("batch finished ")),
        "{out}"
    );
}

#[test]
fn batch_human_stderr_reports_a_failure_diagnostic_without_child_trace_copy() {
    let temp = TempDir::new("batch-human-stderr");
    let package = tuned_all_package(&temp, 1, 0);
    corrupt_job_payload(&package, 2);
    let root = temp.join("jobs");
    let output = run(&batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 5, "{}", stderr(&output));
    let err = stderr(&output);
    assert!(
        err.contains("error: job 2 failed with exit code 11"),
        "{err}"
    );
    assert!(!err.contains("job loaded"), "child tracing leaked: {err}");
    let out = stdout(&output);
    assert!(out.contains("job 1 completed exit=0"), "{out}");
    assert!(out.contains("job 2 failed exit=11"), "{out}");
}

#[test]
fn batch_continue_on_error_records_a_failing_job_and_exits_five() {
    let temp = TempDir::new("batch-partial");
    let package = tuned_all_package(&temp, 1, 0);
    corrupt_job_payload(&package, 2);
    let root = temp.join("jobs");
    let output = run(&batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 5, "{}", stderr(&output));
    assert_eq!(summary(&root, 1)["exitCode"], 0);
    assert!(!root.join("0000-0999/0002-solver.json").exists());
    let out = stdout(&output);
    assert!(out.contains("succeeded=1"), "{out}");
    assert!(out.contains("failed=1"), "{out}");
}

#[test]
fn batch_all_failed_continue_on_error_still_exits_five() {
    let temp = TempDir::new("batch-all-failed");
    let package = tuned_all_package(&temp, 1, 0);
    corrupt_job_payload(&package, 1);
    corrupt_job_payload(&package, 2);
    let root = temp.join("jobs");
    let output = run(&batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 5, "{}", stderr(&output));
    let out = stdout(&output);
    assert!(out.contains("succeeded=0"), "{out}");
    assert!(out.contains("failed=2"), "{out}");
}

#[test]
fn batch_fail_fast_stops_scheduling_and_exits_the_first_failure_code() {
    let temp = TempDir::new("batch-fail-fast");
    let package = tuned_all_package(&temp, 1, 0);
    corrupt_job_payload(&package, 1);
    let root = temp.join("jobs");
    let output = run(&[
        "batch",
        "--db",
        package.to_str().expect("utf8"),
        "--jobs",
        "1-3",
        "--io-root",
        root.to_str().expect("utf8"),
        "--parallel",
        "1",
        "--fail-fast",
        "--log-level",
        "error",
    ]);
    assert_eq!(code(&output), 11, "{}", stderr(&output));
    assert!(!root.join("0000-0999/0002-solver.json").exists());
    assert!(!root.join("0000-0999/0003-solver.json").exists());
    let out = stdout(&output);
    assert!(out.contains("job 1 failed exit=11"), "{out}");
    assert!(out.contains("skipped=2"), "{out}");
    assert!(out.contains("exitCode=11"), "{out}");
}

#[test]
fn batch_fail_fast_waits_for_a_running_job_without_cancelling_it() {
    let temp = TempDir::new("batch-fail-fast-wait");
    let package = tuned_all_package(&temp, 1, 0);
    retarget_job(&package, 2, 20_000, 0);
    corrupt_job_payload(&package, 1);
    let root = temp.join("jobs");
    let output = run(&[
        "batch",
        "--db",
        package.to_str().expect("utf8"),
        "--jobs",
        "1-2",
        "--io-root",
        root.to_str().expect("utf8"),
        "--parallel",
        "2",
        "--fail-fast",
        "--log-level",
        "error",
    ]);
    assert_eq!(code(&output), 11, "{}", stderr(&output));
    let out = stdout(&output);
    assert!(out.contains("job 1 failed exit=11"), "{out}");
    assert!(
        out.contains("job 2 completed exit=0"),
        "running job was not allowed to finish: {out}"
    );
    assert_eq!(summary(&root, 2)["exitCode"], 0);
}

#[test]
fn batch_already_completed_rerun_exits_eighteen_and_preserves_state() {
    let temp = TempDir::new("batch-18");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let args = batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        root.to_str().expect("utf8"),
    );
    assert_eq!(code(&run(&args)), 0);
    let state_path = root.join("0000-0999/0001-run.mcs");
    let before = fs::read(&state_path).expect("state");
    let second = run(&args);
    assert_eq!(code(&second), 18, "{}", stderr(&second));
    assert_eq!(fs::read(&state_path).expect("state"), before);
    assert_eq!(summary(&root, 1)["exitCode"], 18);
    let out = stdout(&second);
    assert!(out.contains("job 1 already-completed exit=18"), "{out}");
    assert!(out.contains("alreadyCompleted=2"), "{out}");
    assert!(out.contains("exitCode=18"), "{out}");
}

#[test]
fn batch_mixed_new_and_already_completed_jobs_exits_zero_with_both_counts() {
    let temp = TempDir::new("batch-mixed-18");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let one = batch_args(
        package.to_str().expect("utf8"),
        "1",
        root.to_str().expect("utf8"),
    );
    assert_eq!(code(&run(&one)), 0);
    let both = batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        root.to_str().expect("utf8"),
    );
    let output = run(&both);
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let out = stdout(&output);
    assert!(out.contains("succeeded=1"), "{out}");
    assert!(out.contains("alreadyCompleted=1"), "{out}");
    assert_eq!(summary(&root, 1)["exitCode"], 18);
    assert_eq!(summary(&root, 2)["exitCode"], 0);
}

#[test]
fn batch_already_completed_does_not_trigger_fail_fast() {
    let temp = TempDir::new("batch-18-fail-fast");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let one = batch_args(
        package.to_str().expect("utf8"),
        "1",
        root.to_str().expect("utf8"),
    );
    assert_eq!(code(&run(&one)), 0);
    let both = [
        "batch",
        "--db",
        package.to_str().expect("utf8"),
        "--jobs",
        "1-2",
        "--io-root",
        root.to_str().expect("utf8"),
        "--parallel",
        "1",
        "--fail-fast",
        "--log-level",
        "error",
    ];
    let output = run(&both);
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let out = stdout(&output);
    assert!(out.contains("job 1 already-completed exit=18"), "{out}");
    assert!(out.contains("job 2 completed exit=0"), "{out}");
}

#[test]
fn batch_independent_job_seeds_match_package_seeds_and_differ() {
    let temp = TempDir::new("batch-seeds");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = run(&batch_args(
        package.to_str().expect("utf8"),
        "1-3",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let connection = rusqlite::Connection::open(&package).expect("open package");
    let mut expected = BTreeSet::new();
    for job_id in 1..=3_u32 {
        let seed: Vec<u8> = connection
            .query_row("SELECT seed FROM jobs WHERE job_id = ?1", [job_id], |row| {
                row.get(0)
            })
            .expect("seed");
        let seed: [u8; 32] = seed.try_into().expect("32 bytes");
        let hash = mocassin_rng::seed_hash(&seed);
        expected.insert(hash.clone());
        assert_eq!(
            summary(&root, job_id)["seedHash"].as_str(),
            Some(hash.as_str())
        );
    }
    assert_eq!(expected.len(), 3);
}

#[test]
fn batch_job_result_matches_the_single_job_result_for_the_same_seed() {
    let temp = TempDir::new("batch-single-match");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let single_shard = temp.join("single");
    let single = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        single_shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(code(&single), 0, "{}", stderr(&single));
    let batch = run(&batch_args(
        package.to_str().expect("utf8"),
        "1",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&batch), 0, "{}", stderr(&batch));
    let single_summary: Value = serde_json::from_str(
        &fs::read_to_string(single_shard.join("0001-solver.json")).expect("single summary"),
    )
    .expect("json");
    let batch_summary = summary(&root, 1);
    for field in ["seedHash", "abortReason", "simulatedTimeS", "counters"] {
        assert_eq!(single_summary[field], batch_summary[field], "{field}");
    }
    let single_state = mocassin_state::StateReader::new()
        .read_path(&single_shard.join("0001-run.mcs"))
        .expect("single state");
    let batch_state = mocassin_state::StateReader::new()
        .read_path(&root.join("0000-0999/0001-run.mcs"))
        .expect("batch state");
    assert_eq!(single_state.lattice, batch_state.lattice);
    assert_eq!(single_state.counters, batch_state.counters);
    assert_eq!(single_state.global_trackers, batch_state.global_trackers);
    assert_eq!(single_state.jump_statistics, batch_state.jump_statistics);
}

#[test]
fn batch_no_state_applies_to_every_job_and_ignores_completed_state() {
    let temp = TempDir::new("batch-no-state");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let normal = batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        root.to_str().expect("utf8"),
    );
    assert_eq!(code(&run(&normal)), 0);
    let state1 = fs::read(root.join("0000-0999/0001-run.mcs")).expect("state 1");
    let state2 = fs::read(root.join("0000-0999/0002-run.mcs")).expect("state 2");
    let no_state = [
        "batch",
        "--db",
        package.to_str().expect("utf8"),
        "--jobs",
        "1-2",
        "--io-root",
        root.to_str().expect("utf8"),
        "--no-state",
        "--log-level",
        "error",
    ];
    let output = run(&no_state);
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    assert_eq!(
        fs::read(root.join("0000-0999/0001-run.mcs")).expect("state 1"),
        state1
    );
    assert_eq!(
        fs::read(root.join("0000-0999/0002-run.mcs")).expect("state 2"),
        state2
    );
    for job_id in 1..=2 {
        let value = summary(&root, job_id);
        assert_eq!(value["exitCode"], 0);
        assert!(value["state"]["run"].is_null());
        assert!(value["state"]["prerun"].is_null());
    }
}

#[cfg(debug_assertions)]
#[test]
fn batch_panic_in_one_child_is_contained_and_other_jobs_run() {
    let temp = TempDir::new("batch-child-panic");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = command()
        .args(batch_args(
            package.to_str().expect("utf8"),
            "1-2",
            root.to_str().expect("utf8"),
        ))
        .env("MOCASSIN_SIM_TEST_PANIC_JOB", "2")
        .output()
        .expect("run batch");
    assert_eq!(code(&output), 5, "{}", stderr(&output));
    assert_eq!(summary(&root, 1)["exitCode"], 0);
    assert!(!root.join("0000-0999/0002-solver.json").exists());
    let out = stdout(&output);
    assert!(out.contains("job 1 completed exit=0"), "{out}");
    assert!(out.contains("job 2 failed exit=13"), "{out}");
}

#[cfg(debug_assertions)]
#[test]
fn batch_fail_fast_stops_after_a_panicking_job_with_thirteen() {
    let temp = TempDir::new("batch-panic-fail-fast");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = command()
        .args([
            "batch",
            "--db",
            package.to_str().expect("utf8"),
            "--jobs",
            "1-3",
            "--io-root",
            root.to_str().expect("utf8"),
            "--parallel",
            "1",
            "--fail-fast",
            "--log-level",
            "error",
        ])
        .env("MOCASSIN_SIM_TEST_PANIC_JOB", "1")
        .output()
        .expect("run batch");
    assert_eq!(code(&output), 13, "{}", stderr(&output));
    assert!(!root.join("0000-0999/0002-solver.json").exists());
    let out = stdout(&output);
    assert!(out.contains("job 1 failed exit=13"), "{out}");
    assert!(out.contains("skipped=2"), "{out}");
}

#[cfg(debug_assertions)]
#[test]
fn batch_supervisor_panic_kills_and_reaps_running_children() {
    let temp = TempDir::new("batch-supervisor-panic");
    let package = tiny_tuned_package(&temp, 50_000, 0, false);
    let root = temp.join("jobs");
    let pid_file = temp.join("child.pid");
    let output = command()
        .args(batch_args(
            package.to_str().expect("utf8"),
            "1",
            root.to_str().expect("utf8"),
        ))
        .env("MOCASSIN_SIM_TEST_BATCH_PANIC", "1")
        .env("MOCASSIN_SIM_TEST_PID_FILE", &pid_file)
        .output()
        .expect("run batch");
    assert_eq!(code(&output), 13, "{}", stderr(&output));
    let pid_text = fs::read_to_string(&pid_file).expect("pid file");
    let pid: i32 = pid_text.trim().parse().expect("pid");
    assert!(pid > 0);
    #[cfg(unix)]
    {
        let result = unsafe { libc::kill(pid, 0) };
        assert_eq!(result, -1, "child {pid} still alive");
        let errno = std::io::Error::last_os_error().raw_os_error();
        assert_eq!(errno, Some(libc::ESRCH), "child {pid} still alive");
    }
}

#[cfg(debug_assertions)]
#[test]
fn batch_large_child_stderr_is_drained_and_bounded() {
    let temp = TempDir::new("batch-large-stderr");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = command()
        .args([
            "batch",
            "--db",
            package.to_str().expect("utf8"),
            "--jobs",
            "1",
            "--io-root",
            root.to_str().expect("utf8"),
            "--log-level",
            "error",
            "--json",
        ])
        .env("MOCASSIN_SIM_TEST_STDERR_BYTES", "131072")
        .output()
        .expect("run batch");
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let err = stderr(&output);
    assert!(err.len() < 10_000, "stderr too large: {}", err.len());
    assert!(
        !err.contains("xxxxxxxxxx"),
        "captured payload leaked: {err}"
    );
    let out = stdout(&output);
    let final_line = out.lines().last().expect("final line");
    let value: Value = serde_json::from_str(final_line).expect("final JSON");
    assert_eq!(value["exitCode"], 0);
    assert_eq!(value["succeeded"], 1);
}

#[cfg(debug_assertions)]
#[test]
fn batch_spawn_failure_after_start_is_a_failed_job_sixteen() {
    let temp = TempDir::new("batch-spawn-fail");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = command()
        .args(batch_args(
            package.to_str().expect("utf8"),
            "1-2",
            root.to_str().expect("utf8"),
        ))
        .env("MOCASSIN_SIM_TEST_SPAWN_FAIL_JOB", "2")
        .output()
        .expect("run batch");
    assert_eq!(code(&output), 5, "{}", stderr(&output));
    assert_eq!(summary(&root, 1)["exitCode"], 0);
    assert!(!root.join("0000-0999/0002-solver.json").exists());
    let out = stdout(&output);
    assert!(out.contains("job 2 failed exit=16"), "{out}");
    assert!(out.contains("failed=1"), "{out}");
    assert!(stderr(&output).contains("job 2 failed with exit code 16"));
}

#[cfg(debug_assertions)]
#[test]
fn batch_fail_fast_stops_on_a_spawn_failure_with_sixteen() {
    let temp = TempDir::new("batch-spawn-fail-fast");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = command()
        .args([
            "batch",
            "--db",
            package.to_str().expect("utf8"),
            "--jobs",
            "1-3",
            "--io-root",
            root.to_str().expect("utf8"),
            "--parallel",
            "1",
            "--fail-fast",
            "--log-level",
            "error",
        ])
        .env("MOCASSIN_SIM_TEST_SPAWN_FAIL_JOB", "2")
        .output()
        .expect("run batch");
    assert_eq!(code(&output), 16, "{}", stderr(&output));
    assert_eq!(summary(&root, 1)["exitCode"], 0);
    assert!(!root.join("0000-0999/0003-solver.json").exists());
    let out = stdout(&output);
    assert!(out.contains("skipped=1"), "{out}");
    assert!(out.contains("exitCode=16"), "{out}");
}

#[test]
fn batch_io_root_defaults_to_the_current_directory() {
    let temp = TempDir::new("batch-default-root");
    let package = tuned_all_package(&temp, 1, 0);
    let output = command()
        .current_dir(temp.path())
        .args([
            "batch",
            "--db",
            package.to_str().expect("utf8"),
            "--jobs",
            "1",
            "--parallel",
            "1",
            "--log-level",
            "error",
        ])
        .output()
        .expect("run batch");
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    assert!(temp.path().join("0000-0999/0001-solver.json").is_file());
}

#[test]
fn batch_unusable_io_root_is_sixteen_before_scheduling() {
    let temp = TempDir::new("batch-bad-root");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("not-a-directory");
    fs::write(&root, b"x").expect("file");
    let output = run(&batch_args(
        package.to_str().expect("utf8"),
        "1",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 16, "{}", stderr(&output));
    assert_eq!(fs::read(root).expect("file unchanged"), b"x");
}

#[test]
fn batch_run_does_not_modify_the_package_or_create_an_msr() {
    let temp = TempDir::new("batch-immutable");
    let package = tuned_all_package(&temp, 1, 0);
    let before = fs::read(&package).expect("package bytes");
    let root = temp.join("jobs");
    let output = run(&batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    assert_eq!(fs::read(&package).expect("package bytes"), before);
    for entry in fs::read_dir(temp.path()).expect("temp dir") {
        let entry = entry.expect("entry");
        let name = entry.file_name().to_string_lossy().into_owned();
        assert!(!name.ends_with(".msr"), "unexpected results store: {name}");
    }
    for suffix in ["-wal", "-shm"] {
        assert!(!Path::new(&format!("{}{suffix}", package.display())).exists());
    }
}

#[test]
fn batch_runs_an_mmc_job_without_extensions_and_preserves_exit_codes() {
    let temp = TempDir::new("batch-mmc");
    let config = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":2,"histogramSize":4,"histogramRange":10.0}"#;
    let package = mmc_package(&temp, 1, 0, None, None, &[("mmcfe", config)]);
    let root = temp.join("jobs");
    let args = batch_args(
        package.to_str().expect("utf8"),
        "2",
        root.to_str().expect("utf8"),
    );
    let first = run(&args);
    assert_eq!(code(&first), 0, "{}", stderr(&first));
    let shard = root.join("0000-0999");
    assert!(shard.join("0002-run.mcs").is_file());
    assert!(shard.join("0002-solver.json").is_file());
    assert!(!shard.join("0002-mmcfe.db").exists());
    assert_eq!(summary(&root, 2)["exitCode"], 0);
    assert_eq!(summary(&root, 2)["abortReason"], "completed");

    // Completed MMC rerun preserves exit 18 and the existing state.
    let state = fs::read(shard.join("0002-run.mcs")).expect("state");
    let second = run(&args);
    assert_eq!(code(&second), 18, "{}", stderr(&second));
    assert_eq!(summary(&root, 2)["exitCode"], 18);
    assert_eq!(fs::read(shard.join("0002-run.mcs")).expect("state"), state);

    // A failing MMC child (time limit) preserves its exit code.
    let failing_dir = TempDir::new("batch-mmc-fail");
    let failing_package = support::mmc_package(&failing_dir, 1_000_000, 0, Some(1), None, &[]);
    let failing_root = failing_dir.join("jobs");
    let failing = run(&batch_args(
        failing_package.to_str().expect("utf8"),
        "2",
        failing_root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&failing), 5, "{}", stderr(&failing));
    assert_eq!(summary(&failing_root, 2)["exitCode"], 14);
    assert_eq!(summary(&failing_root, 2)["abortReason"], "timeLimit");
}

#[test]
fn batch_still_rejects_extension_selection_before_creating_shards() {
    let temp = TempDir::new("batch-extension");
    let config = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":2,"histogramSize":4,"histogramRange":10.0}"#;
    let package = mmc_package(&temp, 1, 0, None, None, &[("mmcfe", config)]);
    let root = temp.join("jobs");
    for extra in [
        vec!["--extension", "builtin:mmcfe"],
        vec!["--extension-config", "{}"],
    ] {
        let mut args = vec![
            "batch",
            "--db",
            package.to_str().expect("utf8"),
            "--jobs",
            "2",
            "--io-root",
            root.to_str().expect("utf8"),
        ];
        args.extend(extra);
        let output = run(&args);
        assert_eq!(code(&output), 10, "{}", stderr(&output));
        assert!(!root.exists());
    }
}
