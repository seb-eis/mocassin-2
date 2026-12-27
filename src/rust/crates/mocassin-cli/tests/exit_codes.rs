// SPDX-License-Identifier: MIT

//! Exit-code fixtures for the 19A run path.

mod support;

use std::fs;
use std::path::Path;
use std::process::Output;

use support::{TempDir, command, copy_package, run, tuned_package, tuned_package_with_rate};

fn exit_code(output: &Output) -> i32 {
    output.status.code().expect("normal exit")
}

fn stderr(output: &Output) -> String {
    String::from_utf8_lossy(&output.stderr).into_owned()
}

fn summary(shard: &Path) -> serde_json::Value {
    let text = fs::read_to_string(shard.join("0001-solver.json")).expect("solver.json");
    serde_json::from_str(&text).expect("solver.json parses")
}

fn args<'a>(package: &'a str, shard: &'a str) -> Vec<&'a str> {
    vec![
        "--db",
        package,
        "--job",
        "1",
        "--io",
        shard,
        "--log-level",
        "error",
    ]
}

#[test]
fn exit_00_completed_run() {
    let temp = TempDir::new("exit-0");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    let output = run(&args(
        package.to_str().expect("utf8"),
        shard.to_str().expect("utf8"),
    ));
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert_eq!(summary(&shard)["exitCode"], 0);
}

#[test]
fn exit_10_bad_arguments_unknown_job_and_traversal() {
    let temp = TempDir::new("exit-10");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    let base = args(
        package.to_str().expect("utf8"),
        shard.to_str().expect("utf8"),
    );

    let unknown = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "999",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&unknown), 10);

    let mut traversal = base;
    traversal.extend(["--stdout", "../x.log"]);
    assert_eq!(exit_code(&run(&traversal)), 10);
}

#[test]
fn exit_11_corrupt_package() {
    let temp = TempDir::new("exit-11");
    let package = copy_package(&temp);
    let connection = rusqlite::Connection::open(&package).expect("open");
    connection
        .execute("UPDATE models SET payload = x'00';", [])
        .expect("corrupt");
    drop(connection);
    let shard = temp.join("shard");
    let output = run(&args(
        package.to_str().expect("utf8"),
        shard.to_str().expect("utf8"),
    ));
    assert_eq!(exit_code(&output), 11, "{}", stderr(&output));
}

#[test]
fn exit_12_signature_or_resume_mismatch() {
    let temp = TempDir::new("exit-12");
    let package = copy_package(&temp);
    let connection = rusqlite::Connection::open(&package).expect("open");
    connection
        .execute(
            "UPDATE models SET signature = 'dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd';",
            [],
        )
        .expect("signature mutation");
    drop(connection);
    let shard = temp.join("shard");
    let output = run(&args(
        package.to_str().expect("utf8"),
        shard.to_str().expect("utf8"),
    ));
    assert_eq!(exit_code(&output), 12, "{}", stderr(&output));
}

#[test]
fn exit_13_caught_panic() {
    let temp = TempDir::new("exit-13");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    let output = command()
        .args([
            "--db",
            package.to_str().expect("utf8"),
            "--job",
            "1",
            "--io",
            shard.to_str().expect("utf8"),
            "--log-level",
            "error",
        ])
        .env("MOCASSIN_SIM_TEST_PANIC", "1")
        .output()
        .expect("run");
    assert_eq!(exit_code(&output), 13, "{}", stderr(&output));
}

#[test]
fn exit_14_time_limit_abort() {
    let temp = TempDir::new("exit-14");
    let package = tuned_package(&temp, 1_000_000, 0, 0, Some(1));
    let shard = temp.join("shard");
    let output = run(&args(
        package.to_str().expect("utf8"),
        shard.to_str().expect("utf8"),
    ));
    assert_eq!(exit_code(&output), 14, "{}", stderr(&output));
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 14);
    assert_eq!(summary["abortReason"], "timeLimit");
}

#[test]
fn exit_16_missing_package_or_unusable_shard() {
    let temp = TempDir::new("exit-16");
    let shard = temp.join("shard");
    let missing = temp.join("missing.msl");
    let output = run(&args(
        missing.to_str().expect("utf8"),
        shard.to_str().expect("utf8"),
    ));
    assert_eq!(exit_code(&output), 16, "{}", stderr(&output));

    let package = tuned_package(&temp, 1, 0, 0, None);
    let file = temp.join("not-a-directory");
    fs::write(&file, b"x").expect("file");
    let output = run(&args(
        package.to_str().expect("utf8"),
        file.join("child").to_str().expect("utf8"),
    ));
    assert_eq!(exit_code(&output), 16);
}

#[test]
fn exit_17_extension_error_and_05_is_batch_partial_success() {
    let temp = TempDir::new("exit-unused");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    let extension = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--extension",
        "x.so",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&extension), 17, "{}", stderr(&extension));

    let bare_batch = run(&["batch"]);
    assert_eq!(exit_code(&bare_batch), 10);

    let batch_package = support::tuned_all_package(&temp, 1, 0);
    support::corrupt_job_payload(&batch_package, 2);
    let root = temp.join("batch-jobs");
    let partial = run(&[
        "batch",
        "--db",
        batch_package.to_str().expect("utf8"),
        "--jobs",
        "1-2",
        "--io-root",
        root.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&partial), 5, "{}", stderr(&partial));
}

#[test]
fn exit_18_completed_rerun() {
    let temp = TempDir::new("exit-18");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    let arguments = args(
        package.to_str().expect("utf8"),
        shard.to_str().expect("utf8"),
    );
    assert_eq!(exit_code(&run(&arguments)), 0);
    assert_eq!(exit_code(&run(&arguments)), 18);
    assert_eq!(summary(&shard)["exitCode"], 18);
}

#[test]
fn exit_12_prefixed_corrupt_and_wrong_seed_resume() {
    let temp = TempDir::new("exit-12-resume");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    let output = run(&args(
        package.to_str().expect("utf8"),
        shard.to_str().expect("utf8"),
    ));
    assert_eq!(exit_code(&output), 0);
    let seed = "00".repeat(32);
    let wrong_seed = run(&[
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
    assert_eq!(exit_code(&wrong_seed), 12, "{}", stderr(&wrong_seed));
    assert_eq!(summary(&shard)["exitCode"], 12);

    let temp2 = TempDir::new("exit-12-corrupt");
    let shard2 = temp2.join("shard");
    let aborted = tuned_package_with_rate(&temp2, 1, 1, 0, None, Some(1.0e9));
    let first = run(&[
        "--db",
        aborted.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard2.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&first), 14, "{}", stderr(&first));
    assert!(shard2.join("0001-prerun.mcs").is_file());
    fs::write(shard2.join("0001-run.mcs"), b"not a state").expect("corrupt run state");
    let resumable = tuned_package_with_rate(&temp2, 1, 1, 0, None, None);
    let corrupt = run(&[
        "--db",
        resumable.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard2.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&corrupt), 12, "{}", stderr(&corrupt));
    let summary = summary(&shard2);
    assert_eq!(summary["exitCode"], 12);
    assert!(summary["error"].as_str().is_some());
}

#[test]
fn exit_10_mmcfe_selector_config_and_write_free_rules() {
    let temp = TempDir::new("exit-10-mmcfe");
    let config =
        r#"{"alphaCount":1,"relaxCycles":1,"logCycles":1,"histogramSize":4,"histogramRange":10.0}"#;
    let package = support::mmc_package(&temp, 1, 0, None, None, &[("mmcfe", config)]);
    let shard = temp.join("shard");
    let package_text = package.to_str().expect("utf8");
    let shard_text = shard.to_str().expect("utf8");
    let unknown = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard_text,
        "--extension",
        "builtin:missing",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&unknown), 10);
    assert!(!shard.exists());
    let bad_config = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard_text,
        "--extension",
        "builtin:mmcfe",
        "--extension-config",
        r#"{"mmcfe":{"alphaMin":-1}}"#,
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&bad_config), 17);
    assert!(shard.join("0002-solver.json").is_file());
    let write_free = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard_text,
        "--extension",
        "builtin:mmcfe",
        "--validate-only",
    ]);
    assert_eq!(exit_code(&write_free), 10);
}

#[test]
fn exit_12_mmcfe_state_and_db_mismatch() {
    let temp = TempDir::new("exit-12-mmcfe");
    let config = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":2,"histogramSize":4,"histogramRange":10.0}"#;
    let package = support::mmc_package(&temp, 100, 0, None, None, &[("mmcfe", config)]);
    let shard = temp.join("shard");
    let first = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        shard.to_str().expect("utf8"),
        "--extension",
        "builtin:mmcfe",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&first), 0, "{}", stderr(&first));
    let mismatch = temp.join("mismatch");
    fs::create_dir(&mismatch).expect("mismatch");
    fs::copy(shard.join("0002-run.mcs"), mismatch.join("0002-run.mcs")).expect("state");
    let rejected = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        mismatch.to_str().expect("utf8"),
        "--extension",
        "builtin:mmcfe",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&rejected), 12, "{}", stderr(&rejected));
    assert!(!mismatch.join("0002-mmcfe.db").exists());
}
