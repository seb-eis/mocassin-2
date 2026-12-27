// SPDX-License-Identifier: MIT

//! Unix graceful-signal tests for the 19A run path.

#![cfg(unix)]

mod support;

use std::fs;
use std::path::{Path, PathBuf};
use std::process::{Child, Command, ExitStatus};
use std::thread;
use std::time::{Duration, Instant};

use support::{TempDir, binary, mmc_package, tuned_package};

fn long_package(temp: &TempDir) -> PathBuf {
    // Large enough not to complete before the signal, small enough that the first ~1 % block emits a dump.
    tuned_package(temp, 50_000, 0, 0, None)
}

fn spawn(package: &Path, shard: &Path) -> Child {
    Command::new(binary())
        .args([
            "--db",
            package.to_str().expect("utf8"),
            "--job",
            "1",
            "--io",
            shard.to_str().expect("utf8"),
            "--log-level",
            "info",
        ])
        .spawn()
        .expect("spawn")
}

fn kill(child: &Child, signal: i32) {
    unsafe {
        libc::kill(child.id() as i32, signal);
    }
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

fn wait_for_exit(child: &mut Child, timeout: Duration) -> ExitStatus {
    let start = Instant::now();
    while start.elapsed() < timeout {
        if let Some(status) = child.try_wait().expect("try_wait") {
            return status;
        }
        thread::sleep(Duration::from_millis(50));
    }
    let _ = child.kill();
    panic!("timed out waiting for the child to exit");
}

fn summary(shard: &Path) -> serde_json::Value {
    let text = fs::read_to_string(shard.join("0001-solver.json")).expect("solver.json");
    serde_json::from_str(&text).expect("solver.json parses")
}

fn assert_graceful(signal: i32, label: &str) {
    let temp = TempDir::new(label);
    let package = long_package(&temp);
    let shard = temp.join("shard");
    let mut child = spawn(&package, &shard);
    wait_for(
        &shard.join("0001-stdout.log"),
        "<STATISTICS_DUMP>",
        Duration::from_secs(30),
    );
    kill(&child, signal);
    let status = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(status.code(), Some(15), "{label}");
    assert!(shard.join("0001-run.mcs").is_file(), "{label}");
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 15);
    assert_eq!(summary["abortReason"], "cancelled");
    assert_eq!(summary["state"]["run"], "0001-run.mcs");
    let stderr = fs::read_to_string(shard.join("0001-stderr.log")).expect("stderr log");
    assert!(stderr.contains("job loaded"));
    let stdout = fs::read_to_string(shard.join("0001-stdout.log")).expect("stdout log");
    assert!(stdout.contains("<END_STATISTICS_DUMP>"));
    assert!(
        stdout.contains("Movement => Total Tracked count"),
        "{stdout}"
    );
    assert!(stdout.contains("Final => Summary"), "{stdout}");
    let final_line = stdout
        .lines()
        .find(|line| line.starts_with("Final => Summary"))
        .expect("final summary line");
    assert!(final_line.contains("ERR_CODE=15"), "{final_line}");
    assert!(
        final_line.contains("ABORT_REASON=cancelled"),
        "{final_line}"
    );
}

#[test]
fn sigint_finishes_the_block_writes_resumable_state_and_exits_15() {
    assert_graceful(libc::SIGINT, "sigint");
}

#[test]
fn sigterm_finishes_the_block_writes_resumable_state_and_exits_15() {
    assert_graceful(libc::SIGTERM, "sigterm");
}

#[test]
fn a_resumed_cancelled_run_selects_prefixed_run_or_prerun_mcs() {
    let temp = TempDir::new("resume-cancelled");
    let package = long_package(&temp);
    let shard = temp.join("shard");
    let mut first = spawn(&package, &shard);
    wait_for(
        &shard.join("0001-stdout.log"),
        "<STATISTICS_DUMP>",
        Duration::from_secs(30),
    );
    kill(&first, libc::SIGINT);
    assert_eq!(
        wait_for_exit(&mut first, Duration::from_secs(30)).code(),
        Some(15)
    );

    let mut second = spawn(&package, &shard);
    wait_for(
        &shard.join("0001-stderr.log"),
        "resume state selected",
        Duration::from_secs(30),
    );
    kill(&second, libc::SIGINT);
    assert_eq!(
        wait_for_exit(&mut second, Duration::from_secs(30)).code(),
        Some(15)
    );
}

#[test]
fn second_signal_exits_15_immediately() {
    let temp = TempDir::new("second-signal");
    let package = long_package(&temp);
    let shard = temp.join("shard");
    let mut child = spawn(&package, &shard);
    wait_for(
        &shard.join("0001-stdout.log"),
        "<STATISTICS_DUMP>",
        Duration::from_secs(30),
    );
    kill(&child, libc::SIGINT);
    kill(&child, libc::SIGINT);
    let status = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(status.code(), Some(15));
}

#[test]
fn sigusr1_dumps_statistics_and_does_not_stop() {
    let temp = TempDir::new("sigusr1");
    let package = long_package(&temp);
    let shard = temp.join("shard");
    let mut child = spawn(&package, &shard);
    let stdout = shard.join("0001-stdout.log");
    wait_for(&stdout, "<STATISTICS_DUMP>", Duration::from_secs(30));
    let before = fs::read_to_string(&stdout)
        .expect("stdout")
        .matches("<STATISTICS_DUMP>")
        .count();
    kill(&child, libc::SIGUSR1);
    let start = Instant::now();
    while start.elapsed() < Duration::from_secs(10) {
        let after = fs::read_to_string(&stdout)
            .expect("stdout")
            .matches("<STATISTICS_DUMP>")
            .count();
        if after > before {
            break;
        }
        thread::sleep(Duration::from_millis(50));
    }
    let text = fs::read_to_string(&stdout).expect("stdout");
    let after = text.matches("<STATISTICS_DUMP>").count();
    assert!(after > before, "SIGUSR1 did not dump");
    assert!(text.contains("Diffusion => Total D_Tracer (R^3)"));
    assert!(
        child.try_wait().expect("try_wait").is_none(),
        "SIGUSR1 stopped the run"
    );
    kill(&child, libc::SIGINT);
    assert_eq!(
        wait_for_exit(&mut child, Duration::from_secs(30)).code(),
        Some(15)
    );
    let final_text = fs::read_to_string(&stdout).expect("stdout");
    let final_line = final_text
        .lines()
        .rev()
        .find(|line| line.starts_with("Final => Summary"))
        .expect("final summary line");
    assert!(final_line.contains("ERR_CODE=15"), "{final_line}");
    assert!(
        final_line.contains("ABORT_REASON=cancelled"),
        "{final_line}"
    );
}

fn spawn_mmc(package: &Path, shard: &Path, extra: &[&str]) -> Child {
    let mut command = Command::new(binary());
    command.args([
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "info",
    ]);
    command.args(extra);
    command.spawn().expect("spawn MMC")
}

fn wait_for_occurrences(path: &Path, needle: &str, count: usize, timeout: Duration) {
    let start = Instant::now();
    while start.elapsed() < timeout {
        if let Ok(text) = fs::read_to_string(path)
            && text.matches(needle).count() >= count
        {
            return;
        }
        thread::sleep(Duration::from_millis(20));
    }
    panic!(
        "timed out waiting for {count} {needle} in {}",
        path.display()
    );
}

fn summary_mmc(shard: &Path) -> serde_json::Value {
    let text = fs::read_to_string(shard.join("0002-solver.json")).expect("0002-solver.json");
    serde_json::from_str(&text).expect("0002-solver.json parses")
}

#[test]
fn mmc_sigterm_finishes_block_writes_prefixed_state_and_exits_15() {
    let temp = TempDir::new("mmc-sigterm");
    let package = mmc_package(&temp, 200_000, 0, None, None, &[]);
    let shard = temp.join("shard");
    let mut child = spawn_mmc(&package, &shard, &[]);
    wait_for_occurrences(
        &shard.join("0002-stdout.log"),
        "<STATISTICS_DUMP>",
        1,
        Duration::from_secs(30),
    );
    kill(&child, libc::SIGTERM);
    let status = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(status.code(), Some(15));
    assert!(shard.join("0002-run.mcs").is_file());
    let summary = summary_mmc(&shard);
    assert_eq!(summary["exitCode"], 15);
    assert_eq!(summary["abortReason"], "cancelled");
    assert_eq!(summary["state"]["run"], "0002-run.mcs");
    let state = support::read_mmc_state(&shard.join("0002-run.mcs"));
    assert_eq!(state.metadata.abort_reason, "cancelled");

    // Resume the cancelled run and verify progress continues past the checkpoint.
    let stdout = shard.join("0002-stdout.log");
    let before_dumps = fs::read_to_string(&stdout)
        .expect("stdout")
        .matches("<STATISTICS_DUMP>")
        .count();
    let before_mcs = state.metadata.mcs_count;
    let mut second = spawn_mmc(&package, &shard, &[]);
    wait_for_occurrences(
        &stdout,
        "<STATISTICS_DUMP>",
        before_dumps + 1,
        Duration::from_secs(30),
    );
    kill(&second, libc::SIGTERM);
    let status = wait_for_exit(&mut second, Duration::from_secs(30));
    assert_eq!(status.code(), Some(15));
    let resumed = support::read_mmc_state(&shard.join("0002-run.mcs"));
    assert!(resumed.metadata.mcs_count >= before_mcs);
    assert_eq!(resumed.metadata.abort_reason, "cancelled");
}

#[test]
fn mmc_sigusr1_dumps_mmc_statistics_without_stopping() {
    let temp = TempDir::new("mmc-sigusr1");
    let package = mmc_package(&temp, 200_000, 0, None, None, &[]);
    let shard = temp.join("shard");
    let mut child = spawn_mmc(&package, &shard, &[]);
    let stdout = shard.join("0002-stdout.log");
    wait_for_occurrences(&stdout, "<STATISTICS_DUMP>", 1, Duration::from_secs(30));
    let before = fs::read_to_string(&stdout)
        .expect("stdout")
        .matches("<STATISTICS_DUMP>")
        .count();
    kill(&child, libc::SIGUSR1);
    wait_for_occurrences(
        &stdout,
        "<STATISTICS_DUMP>",
        before + 1,
        Duration::from_secs(10),
    );
    assert!(child.try_wait().expect("try_wait").is_none());
    let text = fs::read_to_string(&stdout).expect("stdout");
    assert!(text.contains("Time => Simulated"));
    assert!(text.contains("<END_STATISTICS_DUMP>"));
    kill(&child, libc::SIGTERM);
    let status = wait_for_exit(&mut child, Duration::from_secs(30));
    assert_eq!(status.code(), Some(15));
}

#[test]
fn mmcfe_sigterm_marks_db_cancelled_and_resume_continues() {
    let temp = TempDir::new("mmcfe-sigterm");
    let config = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":5000000,"logCycles":5000000,"histogramSize":4,"histogramRange":10.0}"#;
    let package = mmc_package(&temp, 200_000, 0, None, None, &[("mmcfe", config)]);
    let shard = temp.join("shard");
    let args = ["--extension", "builtin:mmcfe"];
    let mut child = spawn_mmc(&package, &shard, &args);
    wait_for_occurrences(
        &shard.join("0002-stdout.log"),
        "<STATISTICS_DUMP>",
        1,
        Duration::from_secs(30),
    );
    kill(&child, libc::SIGTERM);
    assert_eq!(
        wait_for_exit(&mut child, Duration::from_secs(30)).code(),
        Some(15)
    );
    assert!(shard.join("0002-run.mcs").is_file());
    assert!(shard.join("0002-mmcfe.db").is_file());
    let connection = rusqlite::Connection::open(shard.join("0002-mmcfe.db")).expect("open db");
    let status: String = connection
        .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
        .expect("status");
    assert_eq!(status, "cancelled");
    let resume_count: i64 = connection
        .query_row("SELECT COUNT(*) FROM mmcfe_resume", [], |row| row.get(0))
        .expect("resume count");
    assert_eq!(resume_count, 1);
    drop(connection);
    let before_state = fs::read_to_string(shard.join("0002-stderr.log"))
        .expect("stderr")
        .matches("job loaded")
        .count();

    // Resume: the extension logs that the schedule resumed and continues past the checkpoint.
    let stdout = shard.join("0002-stdout.log");
    let before_dumps = fs::read_to_string(&stdout)
        .expect("stdout")
        .matches("<STATISTICS_DUMP>")
        .count();
    let mut second = spawn_mmc(&package, &shard, &args);
    let start = Instant::now();
    loop {
        let stderr = fs::read_to_string(shard.join("0002-stderr.log")).unwrap_or_default();
        if stderr.matches("job loaded").count() > before_state
            && stderr.contains("MMCFE schedule resumed")
        {
            break;
        }
        if start.elapsed() > Duration::from_secs(30) {
            let _ = second.kill();
            panic!("timed out waiting for resumed MMCFE log: {stderr}");
        }
        thread::sleep(Duration::from_millis(20));
    }
    wait_for_occurrences(
        &stdout,
        "<STATISTICS_DUMP>",
        before_dumps + 1,
        Duration::from_secs(30),
    );
    kill(&second, libc::SIGTERM);
    assert_eq!(
        wait_for_exit(&mut second, Duration::from_secs(30)).code(),
        Some(15)
    );
    assert!(shard.join("0002-mmcfe.db").is_file());
}
