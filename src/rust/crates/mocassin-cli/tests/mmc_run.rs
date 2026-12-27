// SPDX-License-Identifier: MIT

//! Single-job MMC run/resume acceptance tests.

mod support;

use std::fs;
use std::path::Path;

use mocassin_state::{McsPhase, StateReader};
use serde_json::Value;
use support::{
    TempDir, command, mmc_package, rewrite_mmc_flags, rewrite_mmc_min_success_rate, run,
};

fn exit_code(output: &std::process::Output) -> i32 {
    output.status.code().expect("normal exit")
}

fn text(output: &std::process::Output, stream: bool) -> String {
    if stream {
        String::from_utf8_lossy(&output.stdout).into_owned()
    } else {
        String::from_utf8_lossy(&output.stderr).into_owned()
    }
}

fn summary(shard: &Path) -> Value {
    let text = fs::read_to_string(shard.join("0002-solver.json")).expect("solver.json");
    serde_json::from_str(&text).expect("solver json")
}

fn mmc_args<'a>(package: &'a str, shard: &'a str, log_level: &'a str) -> Vec<&'a str> {
    vec![
        "--db",
        package,
        "--job",
        "2",
        "--io",
        shard,
        "--log-level",
        log_level,
    ]
}

fn run_mmc(package: &Path, shard: &Path, extra: &[&str]) -> std::process::Output {
    let package = package.to_str().expect("utf8");
    let shard = shard.to_str().expect("utf8");
    let mut args = mmc_args(package, shard, "error");
    args.extend_from_slice(extra);
    run(&args)
}

fn run_mmc_with_env(
    package: &Path,
    shard: &Path,
    extra: &[&str],
    key: &str,
    value: &str,
) -> std::process::Output {
    let package = package.to_str().expect("utf8");
    let shard = shard.to_str().expect("utf8");
    let mut args = mmc_args(package, shard, "info");
    args.extend_from_slice(extra);
    command()
        .args(&args)
        .env(key, value)
        .output()
        .expect("run mocassin-sim")
}

#[test]
fn mmc_run_writes_prefixed_run_state_logs_and_solver_json_without_kmc_fields() {
    let temp = TempDir::new("mmc-basic");
    let package = mmc_package(&temp, 1, 0, None, None, &[]);
    let shard = temp.join("shard");
    let output = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(shard.join("0002-run.mcs").is_file());
    assert!(!shard.join("0002-prerun.mcs").exists());
    assert!(shard.join("0002-stdout.log").is_file());
    assert!(shard.join("0002-stderr.log").is_file());
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 0);
    assert_eq!(summary["abortReason"], "completed");
    assert_eq!(summary["simulatedTimeS"], 0.0);
    assert_eq!(summary["state"]["run"], "0002-run.mcs");
    assert!(summary["state"]["prerun"].is_null());
    let stdout = fs::read_to_string(shard.join("0002-stdout.log")).expect("stdout");
    assert!(stdout.contains("<STATISTICS_DUMP>"));
    assert!(stdout.contains("Time => Simulated                  : n/a"));
    assert!(stdout.contains("Final => Summary"));
    assert!(stdout.contains("STATE_RUN=0002-run.mcs"));
    assert!(stdout.contains("Probability => Norm. Factor"));
    let state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(state.metadata.kind, mocassin_types::SimulationKind::Mmc);
    assert_eq!(state.metadata.phase, McsPhase::Run);
    assert_eq!(state.metadata.simulated_time_s, 0.0);
    assert_eq!(state.metadata.abort_reason, "completed");
    assert!(state.global_trackers.is_none());
}

#[test]
fn mmc_run_has_zero_simulated_time_and_no_prerun_state() {
    let temp = TempDir::new("mmc-zero-time");
    let package = mmc_package(&temp, 1, 0, None, None, &[]);
    let shard = temp.join("shard");
    let output = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let summary = summary(&shard);
    assert_eq!(summary["simulatedTimeS"], 0.0);
    assert!(summary["state"]["prerun"].is_null());
    assert!(!shard.join("0002-prerun.mcs").exists());
    let state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(state.metadata.simulated_time_s, 0.0);
    assert_eq!(state.metadata.prerun_goal, 0);
    assert_eq!(state.metadata.total_goal, 0);
}

#[test]
fn mmc_run_resumes_from_a_prefixed_run_state_and_continues() {
    let temp = TempDir::new("mmc-resume");
    let package = mmc_package(&temp, 100, 0, None, None, &[]);
    rewrite_mmc_min_success_rate(&package, Some(1e12));
    let shard = temp.join("shard");
    let first = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&first), 14, "{}", text(&first, false));
    let first_summary = summary(&shard);
    assert_eq!(first_summary["abortReason"], "rateLimit");
    let first_state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(first_state.metadata.abort_reason, "rateLimit");
    let first_mcs = first_state.metadata.mcs_count;
    let first_cycles = first_state.metadata.cycle_count;

    rewrite_mmc_min_success_rate(&package, None);
    let second = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&second), 0, "{}", text(&second, false));
    let second_summary = summary(&shard);
    assert_eq!(second_summary["exitCode"], 0);
    assert_eq!(second_summary["abortReason"], "completed");
    assert_eq!(second_summary["state"]["run"], "0002-run.mcs");
    assert!(second_summary["counters"]["mcs"].as_u64().expect("mcs") >= first_mcs);
    assert!(
        second_summary["counters"]["cycles"]
            .as_u64()
            .expect("cycles")
            >= first_cycles
    );
    let second_state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(second_state.metadata.abort_reason, "completed");
    assert!(second_state.metadata.mcs_count >= first_mcs);
}

#[test]
fn mmc_completed_prefixed_rerun_exits_18_without_rewriting_state() {
    let temp = TempDir::new("mmc-completed-rerun");
    let package = mmc_package(&temp, 1, 0, None, None, &[]);
    let shard = temp.join("shard");
    let first = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&first), 0, "{}", text(&first, false));
    let state_path = shard.join("0002-run.mcs");
    let before = fs::read(&state_path).expect("state bytes");
    let second = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&second), 18, "{}", text(&second, false));
    assert_eq!(fs::read(&state_path).expect("state bytes"), before);
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 18);
    assert_eq!(summary["state"]["run"], "0002-run.mcs");
    assert_eq!(summary["abortReason"], "completed");
    let state = StateReader::new().read_path(&state_path).expect("state");
    assert_eq!(state.metadata.abort_reason, "completed");
}

#[test]
fn mmc_equilibrium_state_exits_0_with_equilibrium_reason() {
    let temp = TempDir::new("mmc-equilibrium");
    let package = mmc_package(&temp, 1000, 0, None, Some(1e30), &[]);
    let shard = temp.join("shard");
    let output = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 0);
    assert_eq!(summary["abortReason"], "equilibrium");
    let state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(state.metadata.abort_reason, "equilibrium");
    let stdout = fs::read_to_string(shard.join("0002-stdout.log")).expect("stdout");
    assert!(stdout.contains("ABORT_REASON=equilibrium"));

    // Rerun on an equilibrium state: plain MMC returns equilibrium without writing a new state.
    let bytes = fs::read(shard.join("0002-run.mcs")).expect("state bytes");
    let rerun = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&rerun), 0, "{}", text(&rerun, false));
    assert_eq!(
        fs::read(shard.join("0002-run.mcs")).expect("state bytes"),
        bytes
    );
}

#[test]
fn mmc_no_state_starts_fresh_without_reading_or_writing_mcs() {
    let temp = TempDir::new("mmc-no-state");
    let package = mmc_package(&temp, 1, 0, None, None, &[]);
    let shard = temp.join("shard");
    fs::create_dir_all(&shard).expect("shard dir");
    let stale = shard.join("0002-run.mcs");
    fs::write(&stale, b"not a state").expect("stale state");
    let output = run_mmc(&package, &shard, &["--no-state"]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert_eq!(fs::read(&stale).expect("stale bytes"), b"not a state");
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 0);
    assert!(summary["state"]["run"].is_null());
    assert!(summary["state"]["prerun"].is_null());
    let stdout = fs::read_to_string(shard.join("0002-stdout.log")).expect("stdout");
    assert!(stdout.contains("STATE_RUN=null"));
    assert!(stdout.contains("ABORT_REASON=completed"));
}

#[test]
fn mmc_authored_no_saving_resumes_existing_state_without_writing_mcs() {
    let temp = TempDir::new("mmc-no-saving");
    let package = mmc_package(&temp, 100, 0, None, None, &[]);
    rewrite_mmc_min_success_rate(&package, Some(1e12));
    let shard = temp.join("shard");
    let first = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&first), 14, "{}", text(&first, false));
    let state_path = shard.join("0002-run.mcs");
    let before = fs::read(&state_path).expect("state bytes");

    rewrite_mmc_min_success_rate(&package, None);
    // Authored NoSaving (0x01) with MMC (0x80) and DETERMINISTIC (0x08).
    rewrite_mmc_flags(&package, 0x89);
    let second = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&second), 0, "{}", text(&second, false));
    assert_eq!(fs::read(&state_path).expect("state bytes"), before);
    let second_summary = summary(&shard);
    assert_eq!(second_summary["exitCode"], 0);
    assert_eq!(second_summary["abortReason"], "completed");
    assert_eq!(second_summary["state"]["run"], "0002-run.mcs");

    // A fresh authored NoSaving run writes no state at all.
    let fresh_shard = temp.join("fresh");
    let fresh = run_mmc(&package, &fresh_shard, &[]);
    assert_eq!(exit_code(&fresh), 0, "{}", text(&fresh, false));
    assert!(!fresh_shard.join("0002-run.mcs").exists());
    let fresh_summary = summary(&fresh_shard);
    assert!(fresh_summary["state"]["run"].is_null());
}

#[test]
fn mmc_seed_override_is_recorded_in_solver_json_and_state() {
    let temp = TempDir::new("mmc-seed");
    let package = mmc_package(&temp, 1, 0, None, None, &[]);
    let shard = temp.join("shard");
    let seed = "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff";
    let output = run_mmc(&package, &shard, &["--seed", seed]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let summary = summary(&shard);
    assert_eq!(
        summary["seedHash"],
        mocassin_rng::seed_hash(&{
            let bytes = (0..32)
                .map(|index| {
                    u8::from_str_radix(&seed[index * 2..index * 2 + 2], 16).expect("hex byte")
                })
                .collect::<Vec<_>>();
            let mut array = [0_u8; 32];
            array.copy_from_slice(&bytes);
            array
        })
    );
    let state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(
        state.metadata.seed_hash,
        summary["seedHash"].as_str().expect("seed")
    );
}

#[test]
fn mmc_validate_only_checks_prefixed_resume_and_writes_nothing() {
    let temp = TempDir::new("mmc-validate");
    let package = mmc_package(&temp, 1, 0, None, None, &[]);
    let shard = temp.join("shard");
    let run_output = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&run_output), 0, "{}", text(&run_output, false));
    let state_bytes = fs::read(shard.join("0002-run.mcs")).expect("state");
    for name in ["0002-solver.json", "0002-stdout.log", "0002-stderr.log"] {
        let _ = fs::remove_file(shard.join(name));
    }
    let output = run_mmc(&package, &shard, &["--validate-only"]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(text(&output, true).contains("validation: already-completed"));
    assert_eq!(
        fs::read(shard.join("0002-run.mcs")).expect("state"),
        state_bytes
    );
    for name in ["0002-solver.json", "0002-stdout.log", "0002-stderr.log"] {
        assert!(!shard.join(name).exists(), "{name} must not be written");
    }
}

#[test]
fn mmc_validate_only_completed_below_target_rejected_without_extension_selection() {
    let temp = TempDir::new("mmc-validate-below");
    let config = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":1,"histogramSize":4,"histogramRange":10.0}"#;
    let package = mmc_package(&temp, 100, 0, None, None, &[("mmcfe", config)]);
    let shard = temp.join("shard");
    let output = run_mmc(&package, &shard, &["--extension", "builtin:mmcfe"]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(state.metadata.abort_reason, "completed");
    assert!(state.metadata.mcs_count < 100);
    let db_bytes = fs::read(shard.join("0002-mmcfe.db")).expect("db bytes");
    let validate = run_mmc(&package, &shard, &["--validate-only"]);
    assert_eq!(exit_code(&validate), 12, "{}", text(&validate, false));
    assert_eq!(fs::read(shard.join("0002-mmcfe.db")).expect("db"), db_bytes);
}

#[test]
fn mmc_time_limit_exits_14_and_saves_resumable_state() {
    let temp = TempDir::new("mmc-time-limit");
    let package = mmc_package(&temp, 100_000, 0, Some(1), None, &[]);
    let shard = temp.join("shard");
    let output = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&output), 14, "{}", text(&output, false));
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 14);
    assert_eq!(summary["abortReason"], "timeLimit");
    let state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(state.metadata.phase, McsPhase::Run);
    assert_eq!(state.metadata.abort_reason, "timeLimit");
}

#[test]
fn mmc_jump_log_and_threads_are_accepted_no_ops() {
    let temp = TempDir::new("mmc-noops");
    let package = mmc_package(&temp, 1, 0, None, None, &[]);
    let shard = temp.join("shard");
    let package_text = package.to_str().expect("utf8");
    let shard_text = shard.to_str().expect("utf8");
    let output = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard_text,
        "--threads",
        "2",
        "--jump-log-max-ev",
        "3.5",
        "--log-level",
        "debug",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let stderr = text(&output, false);
    assert!(
        stderr.contains("parallel initialization is not implemented"),
        "{stderr}"
    );
    assert!(stderr.contains("jump-log histogram upper edge"), "{stderr}");
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 0);
}

#[test]
fn mmc_stdout_dump_has_na_transport_numeric_eta_actual_state_path_and_final_summary() {
    let temp = TempDir::new("mmc-dump");
    let package = mmc_package(&temp, 1000, 0, None, None, &[]);
    let shard = temp.join("shard");
    let output = run_mmc(&package, &shard, &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let stdout = fs::read_to_string(shard.join("0002-stdout.log")).expect("stdout");
    assert!(stdout.contains("Time => Simulated                  : n/a"));
    assert!(stdout.contains("Rate => Acceptance"));
    assert!(stdout.contains("Movement => Total Tracked count"));
    assert!(stdout.contains("Particle => 0"));
    assert!(stdout.contains("STATE_RUN=0002-run.mcs"));
    assert!(stdout.contains("STATE_PRERUN=null"));
    let final_line = stdout
        .lines()
        .find(|line| line.starts_with("Final => Summary"))
        .expect("final summary");
    assert!(final_line.contains("ERR_CODE=0"));
    assert!(final_line.contains("ABORT_REASON=completed"));
    assert!(final_line.contains("STATE_RUN=0002-run.mcs"));
    assert!(
        stdout
            .lines()
            .any(|line| line.starts_with("Time => Completion ETA") && !line.ends_with("n/a"))
    );
}

#[test]
fn mmc_json_events_and_logs_carry_job_model_kind_and_mcs_fields() {
    let temp = TempDir::new("mmc-json");
    let package = mmc_package(&temp, 1000, 0, None, None, &[]);
    let shard = temp.join("shard");
    let package_text = package.to_str().expect("utf8");
    let shard_text = shard.to_str().expect("utf8");
    let output = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard_text,
        "--log-format",
        "json",
        "--log-level",
        "info",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let stderr = fs::read_to_string(shard.join("0002-stderr.log")).expect("stderr");
    let mut saw_started = false;
    let mut saw_progress = false;
    let mut saw_finished = false;
    let mut saw_loaded = false;
    for line in stderr.lines() {
        let Ok(value) = serde_json::from_str::<Value>(line) else {
            continue;
        };
        if value["event"] == "sim.started" {
            saw_started = true;
            assert_eq!(value["jobId"], 2);
        }
        if value["event"] == "sim.progress" {
            saw_progress = true;
            assert_eq!(value["jobId"], 2);
            assert!(value["mcs"].is_u64());
            assert!(value["target"].is_u64());
            assert!(value["rate"].is_number());
        }
        if value["event"] == "sim.finished" {
            saw_finished = true;
            assert_eq!(value["exitCode"], 0);
            assert_eq!(value["abortReason"], "completed");
            assert_eq!(value["state"], "completed");
        }
        if value["fields"]["message"] == "job loaded" {
            saw_loaded = true;
            assert_eq!(value["fields"]["kind"], "mmc");
            assert!(value["fields"]["model_signature"].is_string());
        }
    }
    assert!(
        saw_started && saw_progress && saw_finished && saw_loaded,
        "{stderr}"
    );
}

#[test]
fn mmc_shard_and_redirect_names_reject_traversal_and_reserved_mmcfe_db() {
    let temp = TempDir::new("mmc-redirects");
    let package = mmc_package(&temp, 1, 0, None, None, &[]);
    let shard = temp.join("shard");
    let package_text = package.to_str().expect("utf8");
    let shard_text = shard.to_str().expect("utf8");
    for redirect in ["../0002-stdout.log", "0002-mmcfe.db", "0002-run.mcs"] {
        let output = run(&[
            "--db",
            package_text,
            "--job",
            "2",
            "--io",
            shard_text,
            "--stdout",
            redirect,
            "--log-level",
            "error",
        ]);
        assert_eq!(exit_code(&output), 10, "{redirect}");
        assert!(!shard.exists(), "{redirect}");
    }
}

#[test]
fn mmc_run_resume_with_injected_context_or_engine_failure_writes_no_state() {
    let temp = TempDir::new("mmc-fail-pre");
    let package = mmc_package(&temp, 1, 0, None, None, &[]);
    let shard = temp.join("shard");
    for (key, expected) in [
        ("MOCASSIN_SIM_TEST_MMC_FAIL_CONTEXT", 13),
        ("MOCASSIN_SIM_TEST_MMC_FAIL_ENGINE", 13),
    ] {
        let output = run_mmc_with_env(&package, &shard, &[], key, "1");
        assert_eq!(
            exit_code(&output),
            expected,
            "{key}: {}",
            text(&output, false)
        );
        assert!(!shard.join("0002-run.mcs").exists(), "{key}");
    }
}
