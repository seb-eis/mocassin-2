// SPDX-License-Identifier: MIT

//! Unix signal tests for the batch supervisor.

#![cfg(unix)]

mod support;

use std::fs;
use std::path::{Path, PathBuf};
use std::process::{Child, ExitStatus, Stdio};
use std::thread;
use std::time::{Duration, Instant};

use serde_json::Value;

use support::{TempDir, corrupt_job_payload, retarget_job, tiny_tuned_package, tuned_all_package};

fn batch_command<'a>(
    package: &'a Path,
    selector: &'a str,
    root: &'a Path,
    extra: &[&'a str],
) -> std::process::Command {
    let mut command = support::command();
    command
        .arg("batch")
        .arg("--db")
        .arg(package)
        .arg("--jobs")
        .arg(selector)
        .arg("--io-root")
        .arg(root)
        .arg("--log-level")
        .arg("error");
    command.args(extra);
    command
}

fn spawn_batch(package: &Path, selector: &str, root: &Path, extra: &[&str]) -> Child {
    batch_command(package, selector, root, extra)
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()
        .expect("spawn batch")
}

fn kill(child: &Child, signal: i32) {
    let result = unsafe { libc::kill(child.id() as i32, signal) };
    assert_eq!(result, 0, "kill failed");
}

fn wait_for(path: &Path, needle: &str, timeout: Duration) {
    let start = Instant::now();
    while start.elapsed() < timeout {
        if let Ok(text) = fs::read_to_string(path)
            && text.contains(needle)
        {
            return;
        }
        thread::sleep(Duration::from_millis(50));
    }
    panic!("timed out waiting for {needle} in {}", path.display());
}

fn wait_for_exit(child: &mut Child, timeout: Duration) -> (ExitStatus, Vec<u8>, Vec<u8>) {
    let start = Instant::now();
    while start.elapsed() < timeout {
        if let Some(status) = child.try_wait().expect("try_wait") {
            use std::io::Read;
            let mut stdout = Vec::new();
            let mut stderr = Vec::new();
            if let Some(mut pipe) = child.stdout.take() {
                let _ = pipe.read_to_end(&mut stdout);
            }
            if let Some(mut pipe) = child.stderr.take() {
                let _ = pipe.read_to_end(&mut stderr);
            }
            return (status, stdout, stderr);
        }
        thread::sleep(Duration::from_millis(25));
    }
    let _ = child.kill();
    panic!("timed out waiting for batch exit");
}

fn solver_summary(root: &Path, job_id: u32) -> Value {
    let text = fs::read_to_string(
        root.join("0000-0999")
            .join(format!("{job_id:04}-solver.json")),
    )
    .expect("solver.json");
    serde_json::from_str(&text).expect("parse solver.json")
}

fn slow_batch_package(temp: &TempDir) -> PathBuf {
    tiny_tuned_package(temp, 1_000_000, 0, false)
}

#[cfg(debug_assertions)]
fn child_pid_from_file(path: &Path) -> i32 {
    let text = fs::read_to_string(path).expect("child PID file");
    let pid: i32 = text.trim().parse().expect("child PID");
    assert!(pid > 0, "invalid child PID {pid}");
    pid
}

#[cfg(debug_assertions)]
fn process_gone_or_zombie(pid: i32) -> bool {
    let result = unsafe { libc::kill(pid, 0) };
    if result == -1 && std::io::Error::last_os_error().raw_os_error() == Some(libc::ESRCH) {
        return true;
    }
    #[cfg(target_os = "linux")]
    if let Ok(stat) = fs::read_to_string(format!("/proc/{pid}/stat"))
        && let Some((_, rest)) = stat.rsplit_once(')')
    {
        return rest.trim_start().starts_with('Z');
    }
    false
}

#[cfg(debug_assertions)]
fn wait_for_child_gone(pid: i32, timeout: Duration) -> bool {
    let start = Instant::now();
    while start.elapsed() < timeout {
        if process_gone_or_zombie(pid) {
            return true;
        }
        thread::sleep(Duration::from_millis(25));
    }
    false
}

fn assert_graceful_batch_signal(signal: i32, label: &str) {
    let temp = TempDir::new(label);
    let package = slow_batch_package(&temp);
    let root = temp.join("jobs");
    let mut child = spawn_batch(&package, "1", &root, &[]);
    wait_for(
        &root.join("0000-0999/0001-stdout.log"),
        "<STATISTICS_DUMP>",
        Duration::from_secs(30),
    );
    kill(&child, signal);
    let (status, stdout, stderr) = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(
        status.code(),
        Some(15),
        "{} {}",
        label,
        String::from_utf8_lossy(&stderr)
    );
    let out = String::from_utf8_lossy(&stdout);
    assert!(out.contains("batch finished "), "{out}");
    assert!(out.contains("cancelled=1"), "{out}");
    assert!(out.contains("exitCode=15"), "{out}");
    let solved = solver_summary(&root, 1);
    assert_eq!(solved["exitCode"], 15);
    assert_eq!(solved["abortReason"], "cancelled");
    assert!(root.join("0000-0999/0001-run.mcs").is_file());
}

#[test]
fn batch_sigint_and_sigterm_stop_running_children_gracefully_and_exit_fifteen() {
    assert_graceful_batch_signal(libc::SIGINT, "batch-sigint");
    assert_graceful_batch_signal(libc::SIGTERM, "batch-sigterm");
}

#[test]
fn batch_sigint_does_not_double_deliver_a_second_signal_to_children() {
    let temp = TempDir::new("batch-single-delivery");
    let package = slow_batch_package(&temp);
    let root = temp.join("jobs");
    let mut child = spawn_batch(&package, "1", &root, &[]);
    wait_for(
        &root.join("0000-0999/0001-stdout.log"),
        "<STATISTICS_DUMP>",
        Duration::from_secs(30),
    );
    kill(&child, libc::SIGINT);
    let (status, _, stderr) = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(
        status.code(),
        Some(15),
        "{}",
        String::from_utf8_lossy(&stderr)
    );
    let solved = solver_summary(&root, 1);
    assert_eq!(solved["exitCode"], 15);
    assert_eq!(solved["abortReason"], "cancelled");
    assert!(
        root.join("0000-0999/0001-run.mcs").is_file(),
        "a second delivered signal would force-exit without state"
    );
}

#[cfg(debug_assertions)]
#[test]
fn batch_second_signal_exits_fifteen_immediately_without_a_summary_guarantee() {
    let temp = TempDir::new("batch-second-signal");
    // Long enough that a surviving child would still be running after the poll timeout.
    let package = tiny_tuned_package(&temp, 1_000_000, 0, false);
    let root = temp.join("jobs");
    let pid_file = temp.join("child.pid");
    let mut command = batch_command(&package, "1", &root, &["--json"]);
    let mut child = command
        .env("MOCASSIN_SIM_TEST_PID_FILE", &pid_file)
        .env("MOCASSIN_SIM_TEST_IGNORE_GRACEFUL_TERM", "1")
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()
        .expect("spawn batch");
    wait_for(
        &root.join("0000-0999/0001-stdout.log"),
        "<STATISTICS_DUMP>",
        Duration::from_secs(30),
    );
    let child_pid = child_pid_from_file(&pid_file);
    kill(&child, libc::SIGINT);
    // Let the first signal be observed before delivering the forcing second signal.
    thread::sleep(Duration::from_millis(200));
    kill(&child, libc::SIGINT);
    let (status, stdout, stderr) = wait_for_exit(&mut child, Duration::from_secs(10));
    assert_eq!(
        status.code(),
        Some(15),
        "{}",
        String::from_utf8_lossy(&stderr)
    );
    let out = String::from_utf8_lossy(&stdout);
    let err = String::from_utf8_lossy(&stderr);
    if !out.trim().is_empty() {
        assert_eq!(out.lines().count(), 1, "{out}");
        let value: Value = serde_json::from_str(out.lines().next().expect("line")).expect("json");
        assert_eq!(value["event"], "batch.finished");
        if let Some(last) = err.lines().last() {
            assert_eq!(last, out.lines().next().expect("line"));
        }
    }
    assert!(
        wait_for_child_gone(child_pid, Duration::from_secs(3)),
        "the second signal did not kill running child {child_pid}"
    );
}

#[cfg(debug_assertions)]
#[test]
fn batch_children_run_in_their_own_process_group_and_isolate_terminal_group_signals() {
    use std::os::unix::process::CommandExt;

    let temp = TempDir::new("batch-process-group");
    let package = slow_batch_package(&temp);
    let root = temp.join("jobs");
    let pid_file = temp.join("child.pid");
    let mut command = batch_command(&package, "1", &root, &[]);
    command.process_group(0);
    let mut child = command
        .env("MOCASSIN_SIM_TEST_PID_FILE", &pid_file)
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()
        .expect("spawn batch");
    wait_for(
        &root.join("0000-0999/0001-stdout.log"),
        "<STATISTICS_DUMP>",
        Duration::from_secs(30),
    );
    let supervisor_pid = i32::try_from(child.id()).expect("supervisor pid");
    let child_pid = child_pid_from_file(&pid_file);
    let supervisor_pgid = unsafe { libc::getpgid(supervisor_pid) };
    let child_pgid = unsafe { libc::getpgid(child_pid) };
    assert_eq!(supervisor_pgid, supervisor_pid, "supervisor group setup");
    assert_eq!(
        child_pgid, child_pid,
        "child must lead its own process group"
    );
    assert_ne!(
        child_pgid, supervisor_pgid,
        "child must not share supervisor group"
    );

    // Simulate a terminal Ctrl+C delivered to the supervisor's process group only.
    let result = unsafe { libc::kill(-supervisor_pgid, libc::SIGINT) };
    assert_eq!(result, 0, "group SIGINT failed");
    let (status, _, stderr) = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(
        status.code(),
        Some(15),
        "{}",
        String::from_utf8_lossy(&stderr)
    );
    let solved = solver_summary(&root, 1);
    assert_eq!(solved["exitCode"], 15);
    assert_eq!(solved["abortReason"], "cancelled");
    assert!(
        root.join("0000-0999/0001-run.mcs").is_file(),
        "child was double-signalled by the terminal group instead of receiving one forwarded signal"
    );
    assert!(wait_for_child_gone(child_pid, Duration::from_secs(5)));
}

#[test]
fn batch_sigusr1_forwards_a_dump_to_running_jobs_without_stopping() {
    let temp = TempDir::new("batch-sigusr1");
    let package = slow_batch_package(&temp);
    let root = temp.join("jobs");
    let mut child = spawn_batch(&package, "1", &root, &[]);
    let log = root.join("0000-0999/0001-stdout.log");
    wait_for(&log, "<STATISTICS_DUMP>", Duration::from_secs(30));
    let before = fs::read_to_string(&log)
        .expect("stdout log")
        .matches("<STATISTICS_DUMP>")
        .count();
    kill(&child, libc::SIGUSR1);
    let start = Instant::now();
    while start.elapsed() < Duration::from_secs(10) {
        let after = fs::read_to_string(&log)
            .expect("stdout log")
            .matches("<STATISTICS_DUMP>")
            .count();
        if after > before {
            break;
        }
        thread::sleep(Duration::from_millis(50));
    }
    let after = fs::read_to_string(&log)
        .expect("stdout log")
        .matches("<STATISTICS_DUMP>")
        .count();
    assert!(after > before, "SIGUSR1 was not forwarded");
    assert!(
        child.try_wait().expect("try_wait").is_none(),
        "batch stopped"
    );
    kill(&child, libc::SIGINT);
    let (status, _, _) = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(status.code(), Some(15));
}

fn fail_fast_running_package(temp: &TempDir) -> PathBuf {
    let package = tuned_all_package(temp, 1, 0);
    retarget_job(&package, 2, 5_000_000, 0);
    corrupt_job_payload(&package, 1);
    package
}

#[test]
fn batch_first_signal_during_fail_fast_sends_sigterm_to_running_jobs_records_cancelled_and_exits_fifteen()
 {
    let temp = TempDir::new("batch-fail-fast-signal");
    let package = fail_fast_running_package(&temp);
    let root = temp.join("jobs");
    let mut child = spawn_batch(
        &package,
        "1-3",
        &root,
        &["--parallel", "2", "--fail-fast", "--json"],
    );
    wait_for(
        &root.join("0000-0999/0002-stdout.log"),
        "<STATISTICS_DUMP>",
        Duration::from_secs(30),
    );
    kill(&child, libc::SIGINT);
    let (status, stdout, stderr) = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(
        status.code(),
        Some(15),
        "{}",
        String::from_utf8_lossy(&stderr)
    );
    let value: Value = serde_json::from_str(
        String::from_utf8_lossy(&stdout)
            .lines()
            .next()
            .expect("final line"),
    )
    .expect("json");
    assert_eq!(value["exitCode"], 15);
    assert_eq!(value["failed"], 1);
    assert_eq!(value["cancelled"], 1);
    assert_eq!(value["skipped"], 1);
    let job2 = solver_summary(&root, 2);
    assert_eq!(job2["exitCode"], 15);
    assert_eq!(job2["abortReason"], "cancelled");
    assert!(!root.join("0000-0999/0003-solver.json").exists());
}

#[test]
fn batch_prior_fail_fast_failure_does_not_override_signal_exit_fifteen() {
    let temp = TempDir::new("batch-fail-fast-prior-signal");
    let package = fail_fast_running_package(&temp);
    let root = temp.join("jobs");
    let mut child = spawn_batch(
        &package,
        "1-3",
        &root,
        &["--parallel", "2", "--fail-fast", "--json"],
    );
    wait_for(
        &root.join("0000-0999/0002-stdout.log"),
        "<STATISTICS_DUMP>",
        Duration::from_secs(30),
    );
    // Allow the fast job 1 failure to be observed and recorded before the signal.
    thread::sleep(Duration::from_millis(500));
    kill(&child, libc::SIGINT);
    let (status, stdout, stderr) = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(
        status.code(),
        Some(15),
        "{}",
        String::from_utf8_lossy(&stderr)
    );
    let value: Value = serde_json::from_str(
        String::from_utf8_lossy(&stdout)
            .lines()
            .next()
            .expect("final line"),
    )
    .expect("json");
    assert_eq!(value["exitCode"], 15);
    assert_eq!(value["failed"], 1);
    assert_eq!(value["cancelled"], 1);
    assert_eq!(value["skipped"], 1);
}
