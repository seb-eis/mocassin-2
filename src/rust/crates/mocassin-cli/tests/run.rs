// SPDX-License-Identifier: MIT

//! KMC run-path process tests for 19A.

mod support;

use std::fs;
use std::path::{Path, PathBuf};
use std::process::Output;

use mocassin_rng::seed_hash;
use mocassin_state::{McsState, StateReader, StateWriter};
use serde_json::Value;

use support::{TempDir, run, tuned_package, tuned_package_with_rate};

fn text(output: &Output, stream: bool) -> String {
    let bytes = if stream {
        &output.stdout
    } else {
        &output.stderr
    };
    String::from_utf8_lossy(bytes).into_owned()
}

fn exit_code(output: &Output) -> i32 {
    output.status.code().expect("normal exit")
}

fn summary(shard: &Path) -> Value {
    let text = fs::read_to_string(shard.join("0001-solver.json")).expect("solver.json");
    serde_json::from_str(&text).expect("solver.json parses")
}

fn state(path: &Path) -> McsState {
    StateReader::new().read_path(path).expect("state reads")
}

fn shard_dir(temp: &TempDir) -> PathBuf {
    temp.join("shard")
}

fn run_path(shard: &Path) -> PathBuf {
    shard.join("0001-run.mcs")
}

fn prerun_path(shard: &Path) -> PathBuf {
    shard.join("0001-prerun.mcs")
}

fn fast_package(temp: &TempDir, pre_run: u64) -> PathBuf {
    tuned_package(temp, 1, pre_run, 0, None)
}

fn text_of(path: &Path) -> String {
    fs::read_to_string(path).unwrap_or_default()
}

#[test]
fn a_kmc_run_writes_prefixed_run_logs_and_solver_json() {
    let temp = TempDir::new("run-files");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "info",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(run_path(&shard).is_file());
    assert!(shard.join("0001-stdout.log").is_file());
    assert!(shard.join("0001-stderr.log").is_file());
    assert!(shard.join("0001-solver.json").is_file());
    assert!(!shard.join("run.mcs").exists());
    assert!(!shard.join("prerun.mcs").exists());
    assert!(!shard.join("Job00001").exists());

    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 0);
    assert_eq!(summary["state"]["run"], "0001-run.mcs");
    assert!(summary["state"]["prerun"].is_null());
    assert_eq!(summary["abortReason"], "completed");
    assert!(text_of(&shard.join("0001-stdout.log")).contains("<STATISTICS_DUMP>"));
    assert!(text_of(&shard.join("0001-stderr.log")).contains("job loaded"));
}

#[test]
fn solver_json_state_names_match_the_prefixed_state_files() {
    let temp = TempDir::new("state-names");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let summary = summary(&shard);
    assert_eq!(summary["state"]["run"], "0001-run.mcs");
    assert!(summary["state"]["prerun"].is_null());
    assert_eq!(summary["seedHash"].as_str().expect("hash").len(), 64);
}

#[test]
fn completed_prefixed_rerun_exits_18_without_rewriting_the_state() {
    let temp = TempDir::new("rerun");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let args = [
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ];
    let first = run(&args);
    assert_eq!(exit_code(&first), 0, "{}", text(&first, false));
    let before = fs::read(run_path(&shard)).expect("run state");

    let second = run(&args);
    assert_eq!(exit_code(&second), 18, "{}", text(&second, false));
    assert_eq!(fs::read(run_path(&shard)).expect("run state"), before);
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 18);
    assert_eq!(summary["abortReason"], "completed");
    assert_eq!(summary["state"]["run"], "0001-run.mcs");
}

#[test]
fn completed_prefixed_rerun_writes_a_fresh_solver_json_with_exit_code_18() {
    let temp = TempDir::new("rerun-summary");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let args = [
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ];
    assert_eq!(exit_code(&run(&args)), 0);
    let first = summary(&shard);
    assert_eq!(first["exitCode"], 0);
    assert_eq!(exit_code(&run(&args)), 18);
    let second = summary(&shard);
    assert_eq!(second["exitCode"], 18);
    assert_eq!(second["state"]["run"], "0001-run.mcs");
    assert_eq!(second["wallTimeS"], 0.0);
    assert!(second["error"].is_null());
}

#[test]
fn no_state_writes_no_mcs_and_null_state_paths() {
    let temp = TempDir::new("no-state");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--no-state",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(!run_path(&shard).exists());
    assert!(!prerun_path(&shard).exists());
    let summary = summary(&shard);
    assert!(summary["state"]["run"].is_null());
    assert!(summary["state"]["prerun"].is_null());
}

#[test]
fn no_state_ignores_a_completed_run_mcs_and_runs_fresh() {
    let temp = TempDir::new("no-state-completed");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let args = [
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ];
    assert_eq!(exit_code(&run(&args)), 0);
    let completed = fs::read(run_path(&shard)).expect("completed state");

    let fresh = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--no-state",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&fresh), 0, "{}", text(&fresh, false));
    assert_eq!(fs::read(run_path(&shard)).expect("state"), completed);
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 0);
    assert!(summary["state"]["run"].is_null());
}

#[test]
fn validate_only_writes_nothing_and_does_not_create_the_shard() {
    let temp = TempDir::new("validate-only");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--validate-only",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(!shard.exists());
    assert!(text(&output, true).contains("validation: ok"));
    assert!(text(&output, true).contains("phase-0/1 only"));
}

#[test]
fn seed_override_is_recorded_in_solver_json_and_state() {
    let temp = TempDir::new("seed");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let seed = "00".repeat(32);
    let expected = seed_hash(&[0_u8; 32]);
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--seed",
        &seed,
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert_eq!(
        summary(&shard)["seedHash"].as_str(),
        Some(expected.as_str())
    );
    assert_eq!(state(&run_path(&shard)).metadata.seed_hash, expected);
}

#[test]
fn jump_log_max_ev_sets_the_serialized_histogram_max() {
    let temp = TempDir::new("jump-log");
    let package = tuned_package(&temp, 20, 0, 0, None);
    let shard = shard_dir(&temp);
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--jump-log-max-ev",
        "10",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let state = state(&run_path(&shard));
    let entries = state.jump_statistics.as_deref().expect("histograms");
    assert!(!entries.is_empty());
    assert_eq!(entries[0].total.max_ev, 10.0);
    assert_eq!(entries[0].edge.max_ev, 10.0);
}

#[test]
fn same_seed_produces_identical_counters_trackers_histograms_and_rng() {
    let temp = TempDir::new("same-seed");
    let package = tuned_package(&temp, 20, 0, 0, None);
    let seed = "11".repeat(32);
    let run_once = |name: &str| {
        let shard = temp.join(name);
        let output = run(&[
            "--db",
            package.to_str().expect("utf8"),
            "--job",
            "1",
            "--io",
            shard.to_str().expect("utf8"),
            "--seed",
            &seed,
            "--log-level",
            "error",
        ]);
        assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
        let summary = summary(&shard);
        let state = state(&run_path(&shard));
        (summary, state)
    };
    let (first_summary, first_state) = run_once("first");
    let (second_summary, second_state) = run_once("second");
    assert_eq!(first_summary["counters"], second_summary["counters"]);
    assert_eq!(first_summary["seedHash"], second_summary["seedHash"]);
    assert_eq!(
        first_state.metadata.rng_state,
        second_state.metadata.rng_state
    );
    assert_eq!(first_state.counters, second_state.counters);
    assert_eq!(first_state.global_trackers, second_state.global_trackers);
    assert_eq!(first_state.mobile_trackers, second_state.mobile_trackers);
    assert_eq!(first_state.static_trackers, second_state.static_trackers);
    assert_eq!(first_state.jump_statistics, second_state.jump_statistics);
}

#[test]
fn a_run_does_not_modify_the_package_or_create_a_msr() {
    let temp = TempDir::new("package-immutable");
    let package = fast_package(&temp, 0);
    let before = fs::read(&package).expect("package bytes");
    let shard = shard_dir(&temp);
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert_eq!(fs::read(&package).expect("package bytes"), before);
    assert!(!package.with_extension("msr").exists());
    assert!(!shard.join("0001.msr").exists());
}

#[test]
fn solver_json_and_state_writes_leave_no_temporary_files() {
    let temp = TempDir::new("tmp");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(fs::read_dir(&shard).expect("shard").all(|entry| {
        !entry
            .expect("entry")
            .file_name()
            .to_string_lossy()
            .ends_with(".tmp")
    }));
}

#[test]
fn stdout_and_log_file_redirect_only_the_process_copy() {
    let temp = TempDir::new("tee");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    fs::create_dir_all(&shard).expect("shard");
    fs::write(shard.join("0001-stdout.log"), "sentinel-stdout\n").expect("sentinel");
    fs::write(shard.join("0001-stderr.log"), "sentinel-stderr\n").expect("sentinel");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--stdout",
        "0001-extra-stats.log",
        "--log-file",
        "0001-extra.log",
        "--log-level",
        "info",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let job_out = text_of(&shard.join("0001-stdout.log"));
    let job_err = text_of(&shard.join("0001-stderr.log"));
    assert!(job_out.starts_with("sentinel-stdout"));
    assert!(job_out.contains("<STATISTICS_DUMP>"));
    assert!(job_err.starts_with("sentinel-stderr"));
    assert!(job_err.contains("job loaded"));
    assert!(text_of(&shard.join("0001-extra-stats.log")).contains("<STATISTICS_DUMP>"));
    assert!(text_of(&shard.join("0001-extra.log")).contains("job loaded"));
}

#[test]
fn reserved_and_cross_stream_redirect_names_are_rejected_without_touching_state() {
    let temp = TempDir::new("reserved");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    fs::create_dir_all(&shard).expect("shard");
    fs::write(shard.join("0001-solver.json"), "sentinel\n").expect("sentinel");
    for (option, name) in [
        ("--stdout", "0001-solver.json"),
        ("--stdout", "0001-run.mcs"),
        ("--stdout", "0001-stderr.log"),
        ("--log-file", "0001-stdout.log"),
        ("--log-file", "0001-run.mcs.bak"),
    ] {
        let output = run(&[
            "--db",
            package.to_str().expect("utf8"),
            "--job",
            "1",
            "--io",
            shard.to_str().expect("utf8"),
            option,
            name,
            "--log-level",
            "error",
        ]);
        assert_eq!(exit_code(&output), 10, "{option} {name}");
    }
    assert_eq!(text_of(&shard.join("0001-solver.json")), "sentinel\n");
}

#[test]
fn io_root_writes_into_the_computed_shard() {
    let temp = TempDir::new("io-root");
    let package = fast_package(&temp, 0);
    let root = temp.join("jobs");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io-root",
        root.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(root.join("0000-0999").join("0001-run.mcs").is_file());
}

#[test]
fn in_place_io_writes_into_the_named_shard_without_a_job_directory() {
    let temp = TempDir::new("in-place");
    let package = fast_package(&temp, 0);
    let shard = temp.join("run1");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(shard.join("0001-run.mcs").is_file());
    assert!(!shard.join("Job00001").exists());
}

#[test]
fn path_traversal_redirect_is_rejected_and_writes_nothing_outside() {
    let temp = TempDir::new("traversal");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    let outside = temp.join("outside.log");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--stdout",
        "../outside.log",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 10);
    assert!(!outside.exists());
}

#[cfg(unix)]
#[test]
fn a_symlinked_job_file_is_rejected() {
    use std::os::unix::fs::symlink;

    let temp = TempDir::new("symlink");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    fs::create_dir_all(&shard).expect("shard");
    let outside = temp.join("outside.log");
    symlink(&outside, shard.join("0001-stdout.log")).expect("symlink");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 16, "{}", text(&output, false));
    assert!(!outside.exists());
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 16);
    assert!(summary["error"].as_str().is_some());
}

#[cfg(unix)]
#[test]
fn a_symlinked_state_file_is_rejected_with_a_summary() {
    use std::os::unix::fs::symlink;

    let temp = TempDir::new("state-symlink");
    let package = fast_package(&temp, 0);
    let shard = shard_dir(&temp);
    fs::create_dir_all(&shard).expect("shard");
    let outside = temp.join("outside.mcs");
    symlink(&outside, run_path(&shard)).expect("symlink state");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 16, "{}", text(&output, false));
    assert!(!outside.exists());
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 16);
    assert!(summary["error"].as_str().is_some());
}

#[test]
fn mmc_job_run_exits_10_but_dry_run_and_validate_only_are_allowed() {
    let temp = TempDir::new("mmc");
    let package = support::packages_dir().join("step-13-centered/step-13-centered.msl");
    let shard = shard_dir(&temp);
    let run_output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&run_output), 10);
    assert!(text(&run_output, false).contains("KMC only"));

    let dry = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--dry-run",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&dry), 0, "{}", text(&dry, false));
    let validate = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--validate-only",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&validate), 0, "{}", text(&validate, false));
}

#[test]
fn a_kmc_run_writes_prefixed_prerun_state_on_rate_abort() {
    let temp = TempDir::new("prerun-write");
    let shard = temp.join("shard");
    let aborted = tuned_package_with_rate(&temp, 1, 1, 0, None, Some(1.0e9));
    let first = run(&[
        "--db",
        aborted.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&first), 14, "{}", text(&first, false));
    assert!(prerun_path(&shard).is_file());
    assert!(!run_path(&shard).exists());
    let first_summary = summary(&shard);
    assert_eq!(first_summary["state"]["prerun"], "0001-prerun.mcs");
    assert!(first_summary["state"]["run"].is_null());
    let stdout = text_of(&shard.join("0001-stdout.log"));
    assert!(stdout.contains("Status => Pre run completion"), "{stdout}");
    assert!(stdout.contains("0001-prerun.mcs"), "{stdout}");
}

#[test]
fn resumes_from_a_prefixed_prerun_state() {
    let temp_a = TempDir::new("prerun-resume-write");
    let temp_b = TempDir::new("prerun-resume-read");
    let shard = temp_a.join("shard");
    let aborted = tuned_package_with_rate(&temp_a, 1, 1, 0, None, Some(1.0e9));
    let first = run(&[
        "--db",
        aborted.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&first), 14, "{}", text(&first, false));

    // Advance the rate-aborted pre-run state to the pre-run goal so the resumed engine resets into the main run
    // immediately, avoiding a slow 100-chunk pre-run in this process test.
    let reader = StateReader::new();
    let mut state = reader
        .read_path(&prerun_path(&shard))
        .expect("prerun state");
    let goal = state.metadata.prerun_goal;
    state.metadata.mcs_count = goal;
    state.metadata.cycle_count = goal;
    StateWriter::new()
        .with_backup(false)
        .write_path(&state, &prerun_path(&shard))
        .expect("rewrite prerun state");

    let resumable = tuned_package_with_rate(&temp_b, 1, 1, 0, None, None);
    let second = run(&[
        "--db",
        resumable.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&second), 0, "{}", text(&second, false));
    assert!(run_path(&shard).is_file());
    let second_summary = summary(&shard);
    assert_eq!(second_summary["state"]["run"], "0001-run.mcs");
    assert_eq!(second_summary["state"]["prerun"], "0001-prerun.mcs");
    assert!(!shard.join("run.mcs").exists());
    assert!(!shard.join("prerun.mcs").exists());
}
