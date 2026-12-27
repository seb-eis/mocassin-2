// SPDX-License-Identifier: MIT

//! End-to-end process tests for `mocassin-sim`.

mod support;

use std::fs;
use std::path::{Path, PathBuf};
use std::process::Output;

use support::{TempDir, command, copy_package, fixture_package, run};

fn stdout(output: &Output) -> String {
    String::from_utf8_lossy(&output.stdout).into_owned()
}

fn stderr(output: &Output) -> String {
    String::from_utf8_lossy(&output.stderr).into_owned()
}

fn exit_code(output: &Output) -> i32 {
    output.status.code().expect("the process exited normally")
}

fn canonical_fixture() -> String {
    fs::canonicalize(fixture_package())
        .expect("canonicalize the fixture")
        .to_str()
        .expect("UTF-8 path")
        .to_owned()
}

fn golden(package: &str) -> String {
    let template = fs::read_to_string(
        Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../../../tests/contracts/packages/msl-v1/dry-run-v1.txt"),
    )
    .expect("read the checked-in dry-run golden");
    template
        .replace("{package}", package)
        .replace("{version}", env!("CARGO_PKG_VERSION"))
}

fn mutate(label: &str, sql: &str) -> (TempDir, PathBuf) {
    let temp = TempDir::new(label);
    let path = copy_package(&temp);
    let connection = rusqlite::Connection::open(&path).expect("open the copy");
    connection.execute_batch(sql).expect("apply the mutation");
    drop(connection);
    (temp, path)
}

#[test]
fn help_and_version_exit_zero() {
    let help = run(&["--help"]);
    assert_eq!(exit_code(&help), 0);
    assert!(stdout(&help).contains("Usage"));

    let version = run(&["--version"]);
    assert_eq!(exit_code(&version), 0);
    let text = stdout(&version);
    assert!(text.starts_with("mocassin-sim "));
    assert!(text.contains(env!("CARGO_PKG_VERSION")));
}

#[test]
fn missing_and_unknown_arguments_are_usage_errors() {
    let missing = run(&[]);
    assert_eq!(exit_code(&missing), 10);
    assert!(stderr(&missing).contains("error:"));

    let unknown = run(&["--db", "x.msl", "--job", "1", "--bogus"]);
    assert_eq!(exit_code(&unknown), 10);
    assert!(stderr(&unknown).contains("error:"));
}

#[test]
fn the_dry_run_summary_matches_the_frozen_format() {
    let package = canonical_fixture();
    let output = run(&[
        "--db",
        &package,
        "--job",
        "1",
        "--dry-run",
        "--log-level",
        "error",
    ]);

    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert_eq!(stdout(&output), golden(&package));
    assert!(output.stderr.is_empty(), "{}", stderr(&output));
}

#[test]
fn the_dry_run_writes_nothing() {
    let temp = TempDir::new("no-write");
    let package = copy_package(&temp);
    let package_text = package.to_str().expect("UTF-8 path").to_owned();
    let io = temp.join("io");
    let io_text = io.to_str().expect("UTF-8 path").to_owned();

    let output = run(&[
        "--db",
        &package_text,
        "--job",
        "1",
        "--io",
        &io_text,
        "--dry-run",
        "--log-level",
        "error",
    ]);

    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert!(!io.exists(), "the dry run must not create --io");
    let entries: Vec<String> = fs::read_dir(temp.path())
        .expect("read the temporary directory")
        .map(|entry| {
            entry
                .expect("directory entry")
                .file_name()
                .to_string_lossy()
                .into_owned()
        })
        .collect();
    assert_eq!(entries, vec!["copy.msl"]);
    for suffix in ["-wal", "-shm"] {
        let sidecar = format!("{}{suffix}", package.display());
        assert!(!Path::new(&sidecar).exists(), "no {suffix} sidecar");
    }
}

#[test]
fn without_dry_run_is_a_usage_error() {
    let package = canonical_fixture();
    let output = run(&["--db", &package, "--job", "1", "--log-level", "error"]);
    assert_eq!(exit_code(&output), 10);
    assert!(stderr(&output).contains("a run needs --io"));
    assert!(stdout(&output).is_empty());
}

#[test]
fn an_unknown_job_is_an_argument_error() {
    let package = canonical_fixture();
    let output = run(&[
        "--db",
        &package,
        "--job",
        "99",
        "--dry-run",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 10);
    assert!(stderr(&output).contains("job 99"));
}

#[test]
fn a_missing_or_directory_package_is_an_io_error() {
    let temp = TempDir::new("io-errors");
    let missing = temp.join("missing.msl");
    let output = run(&[
        "--db",
        missing.to_str().expect("UTF-8 path"),
        "--job",
        "1",
        "--dry-run",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 16);

    let directory = temp.path();
    let output = run(&[
        "--db",
        directory.to_str().expect("UTF-8 path"),
        "--job",
        "1",
        "--dry-run",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 16);
}

#[test]
fn a_corrupt_package_is_a_package_error() {
    let (_temp, path) = mutate("corrupt", "UPDATE models SET payload = x'00';");
    let output = run(&[
        "--db",
        path.to_str().expect("UTF-8 path"),
        "--job",
        "1",
        "--dry-run",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 11, "{}", stderr(&output));
    assert!(stderr(&output).contains("payload"));
}

#[test]
fn a_signature_mismatch_is_a_model_error() {
    let (_temp, path) = mutate(
        "signature",
        "UPDATE models SET signature = 'dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd';",
    );
    let output = run(&[
        "--db",
        path.to_str().expect("UTF-8 path"),
        "--job",
        "1",
        "--dry-run",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 12, "{}", stderr(&output));
    assert!(stderr(&output).contains("signature mismatch"));
}

#[test]
fn extension_requests_and_conflicts_are_usage_errors() {
    let package = canonical_fixture();

    let requested = run(&[
        "--db",
        &package,
        "--job",
        "1",
        "--dry-run",
        "--extension",
        "x.so",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&requested), 10);
    assert!(stderr(&requested).contains("extension"));

    let conflict = run(&[
        "--db",
        &package,
        "--job",
        "1",
        "--dry-run",
        "--extension",
        "x.so",
        "--no-extensions",
    ]);
    assert_eq!(exit_code(&conflict), 10);
}

#[test]
fn invalid_option_values_are_usage_errors() {
    let package = canonical_fixture();
    let package = package.as_str();
    for arguments in [
        vec!["--db", package, "--job", "1", "--seed", "zz"],
        vec!["--db", package, "--job", "1", "--threads", "0"],
        vec!["--db", package, "--job", "1", "--threads", "257"],
        vec!["--db", package, "--job", "1", "--jump-log-max-ev", "0"],
        vec!["--db", package, "--job", "1", "--jump-log-max-ev", "NaN"],
        vec!["--db", package, "--job", "1", "--log-level", "verbose"],
    ] {
        let with_dry_run: Vec<&str> = arguments.iter().copied().chain(["--dry-run"]).collect();
        let output = run(&with_dry_run);
        assert_eq!(exit_code(&output), 10, "{arguments:?}: {}", stderr(&output));
    }
}

#[test]
fn the_seed_override_is_reported_by_hash() {
    let package = canonical_fixture();
    let seed = "00".repeat(32);
    let output = run(&[
        "--db",
        &package,
        "--job",
        "1",
        "--dry-run",
        "--seed",
        &seed,
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert!(
        stdout(&output)
            .contains("seed_hash=66687aadf862bd776c8fc18b8e9f8e20089714856ee233b3902a591d0d5f2925"),
        "{}",
        stdout(&output)
    );
}

#[test]
fn log_level_and_format_control_stderr() {
    let package = canonical_fixture();

    let human = run(&["--db", &package, "--job", "1", "--dry-run"]);
    assert_eq!(exit_code(&human), 0);
    assert!(stderr(&human).contains("job loaded"), "{}", stderr(&human));
    assert!(stderr(&human).contains("INFO"), "{}", stderr(&human));

    let json = run(&[
        "--db",
        &package,
        "--job",
        "1",
        "--dry-run",
        "--log-format",
        "json",
    ]);
    assert_eq!(exit_code(&json), 0);
    assert!(
        stderr(&json).contains("\"message\":\"job loaded\""),
        "{}",
        stderr(&json)
    );

    let quiet = run(&[
        "--db",
        &package,
        "--job",
        "1",
        "--dry-run",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&quiet), 0);
    assert!(quiet.stderr.is_empty(), "{}", stderr(&quiet));

    // RUST_LOG is not consulted; --log-level is the only filter.
    let with_rust_log = command()
        .args([
            "--db",
            &package,
            "--job",
            "1",
            "--dry-run",
            "--log-level",
            "error",
        ])
        .env("RUST_LOG", "trace")
        .output()
        .expect("run mocassin-sim");
    assert_eq!(exit_code(&with_rust_log), 0);
    assert!(
        with_rust_log.stderr.is_empty(),
        "{}",
        stderr(&with_rust_log)
    );
}

#[test]
fn no_extensions_alone_is_accepted_as_a_pure_run() {
    let package = canonical_fixture();
    let output = run(&[
        "--db",
        &package,
        "--job",
        "1",
        "--dry-run",
        "--no-extensions",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0);
}

#[cfg(debug_assertions)]
#[test]
fn a_panic_is_an_internal_error() {
    let package = canonical_fixture();
    let output = command()
        .args([
            "--db",
            package.as_str(),
            "--job",
            "1",
            "--dry-run",
            "--log-level",
            "error",
        ])
        .env("MOCASSIN_SIM_TEST_PANIC", "1")
        .output()
        .expect("run mocassin-sim");

    assert_eq!(exit_code(&output), 13, "{}", stderr(&output));
    assert!(stderr(&output).contains("internal error"));
}

#[test]
fn version_reports_git_format_and_profile() {
    let version = run(&["--version"]);
    assert_eq!(exit_code(&version), 0);
    let text = stdout(&version);
    assert!(text.starts_with("mocassin-sim "), "{text}");
    assert!(text.contains("git: "), "{text}");
    assert!(text.contains("package-format: 1 (supported 1)"), "{text}");
    assert!(text.contains("profile: "), "{text}");
}

#[test]
fn io_and_io_root_conflict_and_a_run_needs_one() {
    let package = canonical_fixture();
    let both = run(&[
        "--db",
        &package,
        "--job",
        "1",
        "--io",
        "a",
        "--io-root",
        "b",
    ]);
    assert_eq!(exit_code(&both), 10);
    let neither = run(&["--db", &package, "--job", "1"]);
    assert_eq!(exit_code(&neither), 10);
    assert!(stderr(&neither).contains("a run needs --io"));
}

#[test]
fn dry_run_rejects_stdout_log_file_no_state_and_validate_only() {
    let package = canonical_fixture();
    for arguments in [
        vec![
            "--db",
            &package,
            "--job",
            "1",
            "--dry-run",
            "--stdout",
            "x.log",
        ],
        vec![
            "--db",
            &package,
            "--job",
            "1",
            "--dry-run",
            "--log-file",
            "x.log",
        ],
        vec!["--db", &package, "--job", "1", "--dry-run", "--no-state"],
        vec![
            "--db",
            &package,
            "--job",
            "1",
            "--dry-run",
            "--validate-only",
        ],
    ] {
        let output = run(&arguments);
        assert_eq!(exit_code(&output), 10, "{arguments:?}");
    }
}

#[test]
fn threads_above_one_is_accepted_and_logged_as_single_threaded() {
    let temp = TempDir::new("threads");
    let package = support::tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--threads",
        "4",
        "--log-level",
        "info",
    ]);
    assert_eq!(exit_code(&output), 0);
    let log = fs::read_to_string(shard.join("0001-stderr.log")).unwrap_or_default();
    assert!(
        log.contains("parallel initialization is not implemented"),
        "{log}"
    );
}

#[test]
fn batch_help_exits_zero_and_root_help_lists_batch() {
    let batch = run(&["batch", "--help"]);
    assert_eq!(exit_code(&batch), 0);
    assert!(
        stdout(&batch).contains("Usage: mocassin-sim batch"),
        "{}",
        stdout(&batch)
    );

    let root = run(&["--help"]);
    assert_eq!(exit_code(&root), 0);
    assert!(stdout(&root).contains("batch"), "{}", stdout(&root));
}

#[test]
fn batch_requires_db_and_jobs_and_rejects_bad_parallel_and_selector() {
    let missing = run(&["batch"]);
    assert_eq!(exit_code(&missing), 10);
    assert!(stderr(&missing).contains("--db"));

    let no_jobs = run(&["batch", "--db", "x.msl"]);
    assert_eq!(exit_code(&no_jobs), 10);
    assert!(stderr(&no_jobs).contains("--jobs"));

    for value in ["0", "257", "-1", "abc"] {
        let output = run(&["batch", "--db", "x.msl", "--jobs", "1", "--parallel", value]);
        assert_eq!(exit_code(&output), 10, "{value}: {}", stderr(&output));
    }

    let bad_selector = run(&["batch", "--db", "x.msl", "--jobs", "0"]);
    assert_eq!(exit_code(&bad_selector), 10);
    assert!(stderr(&bad_selector).contains("1-based"));
}

#[test]
fn batch_fail_fast_and_continue_on_error_conflict() {
    let output = run(&[
        "batch",
        "--db",
        "x.msl",
        "--jobs",
        "1",
        "--fail-fast",
        "--continue-on-error",
    ]);
    assert_eq!(exit_code(&output), 10);
    assert!(stderr(&output).contains("cannot be used with"));
}

#[test]
fn batch_rejects_seed_extension_extension_config_io_stdout_log_file_dry_run_and_validate_only_with_ten()
 {
    let temp = TempDir::new("batch-rejects");
    let package = support::tuned_all_package(&temp, 1, 0);
    let package_text = package.to_str().expect("utf8").to_owned();
    let root = temp.join("jobs");
    let root_text = root.to_str().expect("utf8").to_owned();
    let base = [
        "batch",
        "--db",
        &package_text,
        "--jobs",
        "1",
        "--io-root",
        &root_text,
    ];
    let seed = "00".repeat(32);

    let mut arguments = base.to_vec();
    arguments.extend(["--seed", &seed]);
    assert_eq!(exit_code(&run(&arguments)), 10);

    let mut arguments = base.to_vec();
    arguments.extend(["--extension", "x.so"]);
    assert_eq!(exit_code(&run(&arguments)), 10);

    let mut arguments = base.to_vec();
    arguments.extend(["--extension", "x.so", "--extension-config", "{}"]);
    assert_eq!(exit_code(&run(&arguments)), 10);

    let mut arguments = base.to_vec();
    arguments.extend(["--extension-config", "{}"]);
    assert_eq!(exit_code(&run(&arguments)), 10);

    for option in [
        vec!["--io", "x"],
        vec!["--stdout", "0001-stdout.log"],
        vec!["--log-file", "0001-stderr.log"],
        vec!["--dry-run"],
        vec!["--validate-only"],
        vec!["--version"],
    ] {
        let mut arguments = base.to_vec();
        arguments.extend(option);
        let output = run(&arguments);
        assert_eq!(exit_code(&output), 10, "{arguments:?}: {}", stderr(&output));
    }
    assert!(!root.exists(), "no jobs root may be created");
}

#[test]
fn batch_rejects_malformed_selector_file_and_unknown_jobs_before_creating_io_root() {
    let temp = TempDir::new("batch-selector-errors");
    let package = support::tuned_all_package(&temp, 1, 0);
    let package_text = package.to_str().expect("utf8").to_owned();
    let root = temp.join("jobs");
    let root_text = root.to_str().expect("utf8").to_owned();
    let base = ["batch", "--db", &package_text, "--io-root", &root_text];

    for selector in ["99", "1,,2", "3-1", "@"] {
        let mut arguments = base.to_vec();
        arguments.extend(["--jobs", selector]);
        let output = run(&arguments);
        assert_eq!(exit_code(&output), 10, "{selector}: {}", stderr(&output));
    }

    let malformed = temp.join("jobs.txt");
    fs::write(&malformed, "# only a comment\n").expect("selector file");
    let malformed_text = malformed.to_str().expect("utf8").to_owned();
    let at_file = format!("@{malformed_text}");
    let mut arguments = base.to_vec();
    arguments.extend(["--jobs", at_file.as_str()]);
    assert_eq!(exit_code(&run(&arguments)), 10);

    assert!(
        !root.exists(),
        "selector failure must not create the jobs root"
    );
}

#[test]
fn batch_supports_selector_lists_ranges_whitespace_and_at_file() {
    let temp = TempDir::new("batch-selectors");
    let package = support::tuned_all_package(&temp, 1, 0);
    let package_text = package.to_str().expect("utf8").to_owned();

    let root_a = temp.join("jobs-a");
    let output = run(&[
        "batch",
        "--db",
        &package_text,
        "--jobs",
        " 1 , 3 ",
        "--io-root",
        root_a.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert!(root_a.join("0000-0999/0001-solver.json").is_file());
    assert!(!root_a.join("0000-0999/0002-solver.json").exists());
    assert!(root_a.join("0000-0999/0003-solver.json").is_file());

    let list = temp.join("jobs.txt");
    fs::write(&list, "# header\n\n1 - 2\n").expect("selector file");
    let root_b = temp.join("jobs-b");
    let output = run(&[
        "batch",
        "--db",
        &package_text,
        "--jobs",
        &format!("@{}", list.display()),
        "--io-root",
        root_b.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert!(root_b.join("0000-0999/0001-solver.json").is_file());
    assert!(root_b.join("0000-0999/0002-solver.json").is_file());
    assert!(!root_b.join("0000-0999/0003-solver.json").exists());
}

#[test]
fn same_stream_redirect_names_deduplicate_and_do_not_truncate() {
    let temp = TempDir::new("same-stream");
    let package = support::tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    fs::create_dir_all(&shard).expect("shard");
    fs::write(shard.join("0001-stdout.log"), "sentinel-out\n").expect("sentinel");
    fs::write(shard.join("0001-stderr.log"), "sentinel-err\n").expect("sentinel");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--stdout",
        "0001-stdout.log",
        "--log-file",
        "0001-stderr.log",
        "--log-level",
        "info",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    let out = fs::read_to_string(shard.join("0001-stdout.log")).expect("out");
    let err = fs::read_to_string(shard.join("0001-stderr.log")).expect("err");
    assert!(out.starts_with("sentinel-out\n"));
    assert!(out.contains("<STATISTICS_DUMP>"));
    assert!(err.starts_with("sentinel-err\n"));
    assert!(err.contains("job loaded"));
    assert_eq!(err.matches("job loaded").count(), 1);
}
