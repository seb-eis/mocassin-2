// SPDX-License-Identifier: MIT

//! Process tests for the batch `--json` event stream and final summary.

mod support;

use std::fs;
use std::path::Path;
use std::process::Output;

use serde_json::Value;

use support::{TempDir, corrupt_job_payload, run, tiny_tuned_package, tuned_all_package};

fn stdout(output: &Output) -> String {
    String::from_utf8_lossy(&output.stdout).into_owned()
}

fn stderr(output: &Output) -> String {
    String::from_utf8_lossy(&output.stderr).into_owned()
}

fn code(output: &Output) -> i32 {
    output.status.code().expect("normal exit")
}

fn events(text: &str) -> Vec<Value> {
    text.lines()
        .filter(|line| !line.trim().is_empty())
        .map(|line| serde_json::from_str::<Value>(line).expect("each stderr line is JSON"))
        .collect()
}

fn summary(root: &Path, job_id: u32) -> Value {
    let text = fs::read_to_string(
        root.join("0000-0999")
            .join(format!("{job_id:04}-solver.json")),
    )
    .expect("solver.json");
    serde_json::from_str(&text).expect("parse solver.json")
}

fn json_batch_args<'a>(package: &'a str, selector: &'a str, root: &'a str) -> Vec<&'a str> {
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
        "--json",
    ]
}

#[test]
fn batch_json_stderr_is_json_lines_only_and_stdout_is_one_final_object() {
    let temp = TempDir::new("batch-json-shape");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = run(&json_batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let out = stdout(&output);
    let lines: Vec<&str> = out.lines().collect();
    assert_eq!(lines.len(), 1, "stdout must be one JSON object: {out}");
    let out_value: Value = serde_json::from_str(lines[0]).expect("stdout JSON");
    assert_eq!(out_value["event"], "batch.finished");

    let err = stderr(&output);
    let parsed = events(&err);
    assert!(!parsed.is_empty());
    for event in &parsed {
        assert_eq!(event["schemaVersion"], 1);
        assert!(event["event"].is_string());
    }
    let last_stderr = err.lines().last().expect("last stderr line");
    assert_eq!(last_stderr, lines[0], "stdout and last stderr line differ");
    assert_eq!(
        output.stdout,
        format!("{last_stderr}\n").into_bytes(),
        "stdout bytes must equal the last stderr line"
    );
    assert!(!err.contains("job 1 completed"), "human line leaked");
}

#[test]
fn batch_json_emits_started_sim_events_progress_and_finished_events_with_schema_version_one() {
    let temp = TempDir::new("batch-json-events");
    let package = tiny_tuned_package(&temp, 100_000, 0, false);
    let root = temp.join("jobs");
    let output = run(&json_batch_args(
        package.to_str().expect("utf8"),
        "1",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let parsed = events(&stderr(&output));
    let names: Vec<&str> = parsed
        .iter()
        .map(|event| event["event"].as_str().expect("event"))
        .collect();
    assert_eq!(names.first(), Some(&"batch.started"));
    assert!(names.contains(&"sim.started"), "{names:?}");
    assert!(names.contains(&"batch.progress"), "{names:?}");
    assert!(names.contains(&"sim.finished"), "{names:?}");
    assert_eq!(names.last(), Some(&"batch.finished"));
    for event in &parsed {
        assert_eq!(event["schemaVersion"], 1);
    }
    let started = parsed
        .iter()
        .find(|event| event["event"] == "batch.started")
        .expect("started");
    assert_eq!(started["total"], 1);
    assert_eq!(started["parallel"], 1);
    let sim_started = parsed
        .iter()
        .find(|event| event["event"] == "sim.started")
        .expect("sim started");
    assert_eq!(sim_started["jobId"], 1);
    let sim_finished = parsed
        .iter()
        .find(|event| event["event"] == "sim.finished")
        .expect("sim finished");
    assert_eq!(sim_finished["jobId"], 1);
    assert_eq!(sim_finished["exitCode"], 0);
    assert_eq!(sim_finished["abortReason"], "completed");
    assert_eq!(sim_finished["state"], "completed");
    assert!(sim_finished["wallTimeS"].is_number());
}

#[test]
fn batch_json_finished_counts_and_exit_code_match_the_human_summary() {
    let temp = TempDir::new("batch-json-human-match");
    let package = tuned_all_package(&temp, 1, 0);
    let human_root = temp.join("human");
    let json_root = temp.join("json");
    let human = run(&[
        "batch",
        "--db",
        package.to_str().expect("utf8"),
        "--jobs",
        "1-2",
        "--io-root",
        human_root.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(code(&human), 0, "{}", stderr(&human));
    let json = run(&json_batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        json_root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&json), 0, "{}", stderr(&json));
    let human_final = stdout(&human)
        .lines()
        .find(|line| line.starts_with("batch finished "))
        .expect("human final")
        .to_owned();
    assert!(human_final.contains("total=2"));
    assert!(human_final.contains("succeeded=2"));
    assert!(human_final.contains("alreadyCompleted=0"));
    assert!(human_final.contains("cancelled=0"));
    assert!(human_final.contains("failed=0"));
    assert!(human_final.contains("skipped=0"));
    assert!(human_final.contains("exitCode=0"));
    let json_final: Value =
        serde_json::from_str(stdout(&json).lines().next().expect("json final")).expect("json");
    assert_eq!(json_final["total"], 2);
    assert_eq!(json_final["succeeded"], 2);
    assert_eq!(json_final["alreadyCompleted"], 0);
    assert_eq!(json_final["cancelled"], 0);
    assert_eq!(json_final["failed"], 0);
    assert_eq!(json_final["skipped"], 0);
    assert_eq!(json_final["exitCode"], 0);
}

#[test]
fn batch_json_stdout_object_is_byte_identical_to_the_last_stderr_batch_finished() {
    let temp = TempDir::new("batch-json-identical");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = run(&json_batch_args(
        package.to_str().expect("utf8"),
        "1",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let err = stderr(&output);
    let last = err.lines().last().expect("last stderr");
    assert_eq!(stdout(&output), format!("{last}\n"));
    assert_eq!(output.stdout, format!("{last}\n").into_bytes());
}

#[test]
fn batch_json_completed_and_mixed_results_report_completed_and_already_completed_states() {
    let temp = TempDir::new("batch-json-states");
    let package = tuned_all_package(&temp, 1, 0);
    let mixed_root = temp.join("mixed");
    let mixed = run(&[
        "batch",
        "--db",
        package.to_str().expect("utf8"),
        "--jobs",
        "1",
        "--io-root",
        mixed_root.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(code(&mixed), 0, "{}", stderr(&mixed));
    let json_mixed = run(&json_batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        mixed_root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&json_mixed), 0, "{}", stderr(&json_mixed));
    let parsed = events(&stderr(&json_mixed));
    let finished: Vec<&Value> = parsed
        .iter()
        .filter(|event| event["event"] == "sim.finished")
        .collect();
    assert_eq!(finished.len(), 2);
    let job1 = finished
        .iter()
        .find(|event| event["jobId"] == 1)
        .expect("job 1");
    let job2 = finished
        .iter()
        .find(|event| event["jobId"] == 2)
        .expect("job 2");
    assert_eq!(job1["exitCode"], 18);
    assert_eq!(job1["state"], "alreadyCompleted");
    assert_eq!(job2["exitCode"], 0);
    assert_eq!(job2["state"], "completed");
    let final_mixed: Value =
        serde_json::from_str(stdout(&json_mixed).lines().next().expect("final")).expect("json");
    assert_eq!(final_mixed["succeeded"], 1);
    assert_eq!(final_mixed["alreadyCompleted"], 1);
    assert_eq!(final_mixed["exitCode"], 0);

    let all_root = temp.join("all-18");
    let first = run(&[
        "batch",
        "--db",
        package.to_str().expect("utf8"),
        "--jobs",
        "1-2",
        "--io-root",
        all_root.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(code(&first), 0, "{}", stderr(&first));
    let second = run(&json_batch_args(
        package.to_str().expect("utf8"),
        "1-2",
        all_root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&second), 18, "{}", stderr(&second));
    let final_all: Value =
        serde_json::from_str(stdout(&second).lines().next().expect("final")).expect("json");
    assert_eq!(final_all["alreadyCompleted"], 2);
    assert_eq!(final_all["succeeded"], 0);
    assert_eq!(final_all["exitCode"], 18);

    let fail_root = temp.join("failed");
    let fail_package = temp.join("fail.msl");
    fs::copy(&package, &fail_package).expect("copy");
    corrupt_job_payload(&fail_package, 2);
    let failed = run(&json_batch_args(
        fail_package.to_str().expect("utf8"),
        "1-2",
        fail_root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&failed), 5, "{}", stderr(&failed));
    assert_eq!(summary(&fail_root, 1)["exitCode"], 0);
    let parsed_failed = events(&stderr(&failed));
    let failed_event = parsed_failed
        .iter()
        .find(|event| event["event"] == "sim.finished" && event["jobId"] == 2)
        .expect("failed event");
    assert_eq!(failed_event["state"], "failed");
    assert_eq!(failed_event["exitCode"], 11);
}

#[test]
fn batch_json_preflight_error_writes_one_stdout_summary_with_error_and_exit_code() {
    let temp = TempDir::new("batch-json-preflight");
    let package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("jobs");
    let output = run(&json_batch_args(
        package.to_str().expect("utf8"),
        "99",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 10, "{}", stderr(&output));
    let out = stdout(&output);
    let err = stderr(&output);
    let out_lines: Vec<&str> = out.lines().collect();
    let err_lines: Vec<&str> = err.lines().collect();
    assert_eq!(out_lines.len(), 1, "{out}");
    assert_eq!(err_lines.len(), 1, "{err}");
    assert_eq!(out_lines[0], err_lines[0]);
    let value: Value = serde_json::from_str(out_lines[0]).expect("json");
    assert_eq!(value["event"], "batch.finished");
    assert_eq!(value["exitCode"], 10);
    assert_eq!(value["total"], 0);
    assert!(
        value["error"]
            .as_str()
            .is_some_and(|text| text.contains("99"))
    );
    assert!(!root.exists());
}

#[test]
fn batch_json_periodic_progress_has_completed_total_running_failed_fields() {
    let temp = TempDir::new("batch-json-progress");
    let package = tiny_tuned_package(&temp, 100_000, 0, false);
    let root = temp.join("jobs");
    let output = run(&json_batch_args(
        package.to_str().expect("utf8"),
        "1",
        root.to_str().expect("utf8"),
    ));
    assert_eq!(code(&output), 0, "{}", stderr(&output));
    let parsed = events(&stderr(&output));
    let progress = parsed
        .iter()
        .find(|event| event["event"] == "batch.progress")
        .expect("batch.progress");
    assert!(progress["completed"].is_u64());
    assert_eq!(progress["total"], 1);
    assert!(progress["running"].is_u64());
    assert!(progress["failed"].is_u64());
    assert!(progress["cancelled"].is_u64());
}

#[cfg(unix)]
#[test]
fn batch_json_first_signal_cancellation_writes_the_final_summary_with_exit_fifteen_and_cancelled_counts()
 {
    use std::process::Stdio;
    use std::thread;
    use std::time::{Duration, Instant};

    let temp = TempDir::new("batch-json-cancel");
    let package = tiny_tuned_package(&temp, 50_000, 0, false);
    let root = temp.join("jobs");
    let mut child = support::command()
        .args(json_batch_args(
            package.to_str().expect("utf8"),
            "1",
            root.to_str().expect("utf8"),
        ))
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()
        .expect("spawn batch");
    let stdout_log = root.join("0000-0999/0001-stdout.log");
    let start = Instant::now();
    while start.elapsed() < Duration::from_secs(30) {
        if fs::read_to_string(&stdout_log)
            .map(|text| text.contains("<STATISTICS_DUMP>"))
            .unwrap_or(false)
        {
            break;
        }
        thread::sleep(Duration::from_millis(50));
    }
    let status = unsafe { libc::kill(child.id() as i32, libc::SIGINT) };
    assert_eq!(status, 0);
    let start = Instant::now();
    let output = loop {
        if let Some(status) = child.try_wait().expect("try_wait") {
            let mut stdout = String::new();
            let mut stderr = String::new();
            use std::io::Read;
            if let Some(mut pipe) = child.stdout.take() {
                let _ = pipe.read_to_string(&mut stdout);
            }
            if let Some(mut pipe) = child.stderr.take() {
                let _ = pipe.read_to_string(&mut stderr);
            }
            break (status, stdout, stderr);
        }
        assert!(
            start.elapsed() < Duration::from_secs(30),
            "batch did not exit"
        );
        thread::sleep(Duration::from_millis(50));
    };
    let (status, out, err) = output;
    assert_eq!(status.code(), Some(15), "{err}");
    let out_lines: Vec<&str> = out.lines().collect();
    assert_eq!(out_lines.len(), 1, "{out}");
    let out_value: Value = serde_json::from_str(out_lines[0]).expect("json");
    assert_eq!(out_value["event"], "batch.finished");
    assert_eq!(out_value["exitCode"], 15);
    assert_eq!(out_value["total"], 1);
    assert_eq!(out_value["cancelled"], 1);
    assert_eq!(out_value["succeeded"], 0);
    assert_eq!(out_value["failed"], 0);
    assert_eq!(out_value["skipped"], 0);
    let err_lines: Vec<&str> = err.lines().collect();
    assert_eq!(err_lines.last(), Some(&out_lines[0]), "{err}");
    assert_eq!(out, format!("{}\n", out_lines[0]));
    let solved: Value = serde_json::from_str(
        &fs::read_to_string(root.join("0000-0999/0001-solver.json")).expect("solver"),
    )
    .expect("json");
    assert_eq!(solved["exitCode"], 15);
    let _ = child.kill();
}
