// SPDX-License-Identifier: MIT

//! End-to-end CLI tests for 19C extension selection, config, loading, error paths, and host hooks.

mod support;

use std::fs;
use std::path::{Path, PathBuf};
use std::process::Output;

use mocassin_state::StateReader;
use serde_json::Value;

use support::extensions::{Fixture, fixture_library, set_job_extensions};
use support::{TempDir, command, run, tuned_all_package, tuned_package};

fn stderr(output: &Output) -> String {
    String::from_utf8_lossy(&output.stderr).into_owned()
}

fn stdout(output: &Output) -> String {
    String::from_utf8_lossy(&output.stdout).into_owned()
}

fn exit_code(output: &Output) -> i32 {
    output.status.code().expect("normal exit")
}

fn solver_json(shard: &Path) -> Value {
    let text = fs::read_to_string(shard.join("0001-solver.json")).expect("solver.json");
    serde_json::from_str(&text).expect("solver json")
}

fn job_log(shard: &Path) -> String {
    fs::read_to_string(shard.join("0001-stderr.log")).unwrap_or_default()
}

fn state(path: &Path) -> mocassin_state::McsState {
    StateReader::new().read_path(path).expect("state reads")
}

fn mcs_files(shard: &Path) -> Vec<String> {
    let mut names: Vec<String> = fs::read_dir(shard)
        .expect("read shard")
        .filter_map(|entry| entry.ok())
        .map(|entry| entry.file_name().to_string_lossy().into_owned())
        .filter(|name| name.ends_with(".mcs"))
        .collect();
    names.sort();
    names
}

fn state_write_events(shard: &Path) -> Vec<(String, String, bool)> {
    job_log(shard)
        .lines()
        .filter_map(|line| serde_json::from_str::<Value>(line).ok())
        .filter(|value| value["fields"]["message"] == "state written")
        .map(|value| {
            let fields = &value["fields"];
            (
                fields["phase"].as_str().expect("phase").to_owned(),
                fields["reason"].as_str().expect("reason").to_owned(),
                fields["is_final"].as_bool().expect("is_final"),
            )
        })
        .collect()
}

#[cfg(unix)]
fn chmod(path: &Path, mode: u32) {
    use std::os::unix::fs::PermissionsExt;
    let mut permissions = fs::metadata(path).expect("metadata").permissions();
    permissions.set_mode(mode);
    fs::set_permissions(path, permissions).expect("set permissions");
}

fn safe_temp(label: &str) -> TempDir {
    let temp = TempDir::new(label);
    #[cfg(unix)]
    chmod(temp.path(), 0o755);
    temp
}

fn run_with_args(package: &Path, shard: &Path, extra: &[&str]) -> Output {
    let mut arguments = vec![
        "--db".to_owned(),
        package.to_string_lossy().into_owned(),
        "--job".to_owned(),
        "1".to_owned(),
        "--io".to_owned(),
        shard.to_string_lossy().into_owned(),
    ];
    arguments.extend(extra.iter().map(|value| (*value).to_owned()));
    let refs: Vec<&str> = arguments.iter().map(String::as_str).collect();
    run(&refs)
}

#[test]
fn sample_extension_loads_logs_observes_with_name_keyed_config() {
    let temp = safe_temp("sample");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample);
    let sample_text = sample.to_string_lossy().into_owned();
    let config = r#"{"sample":{"verbose":true}}"#;
    let shard = temp.join("shard");
    let output = run_with_args(
        &package,
        &shard,
        &[
            "--extension",
            &sample_text,
            "--extension-config",
            config,
            "--log-level",
            "info",
        ],
    );
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert!(shard.join("0001-run.mcs").is_file());
    assert!(shard.join("0001-stdout.log").is_file());
    assert!(shard.join("0001-stderr.log").is_file());
    assert!(stdout(&output).contains("<STATISTICS_DUMP>"));
    let log = job_log(&shard);
    assert!(log.contains("extension loaded"), "{log}");
    assert!(log.contains("extension=\"sample\""), "{log}");
    assert!(log.contains("sample: initialize name=sample"), "{log}");
    assert!(log.contains("sample: finalize"), "{log}");
    assert!(log.contains("config={\"verbose\":true}"), "{log}");
    assert!(log.contains("env="), "{log}");
    assert!(log.contains("job=1"), "{log}");
    let summary = solver_json(&shard);
    assert_eq!(summary["exitCode"], 0);
    assert_eq!(summary["abortReason"], "completed");
    let summary_text = fs::read_to_string(shard.join("0001-solver.json")).expect("summary");
    assert!(!summary_text.contains(&sample_text), "{summary_text}");
    assert!(!summary_text.contains("verbose"), "{summary_text}");
    assert!(!summary_text.contains("001c"), "{summary_text}");
    let before_package = fs::read(&package).expect("package");
    assert!(!package.with_extension("msr").exists());
    assert!(!shard.join("0001.msr").exists());

    // Baseline without extensions has identical trajectory/state fields.
    let baseline_shard = temp.join("baseline");
    let baseline = run_with_args(&package, &baseline_shard, &["--log-level", "error"]);
    assert_eq!(exit_code(&baseline), 0, "{}", stderr(&baseline));
    let ext_state = state(&shard.join("0001-run.mcs"));
    let base_state = state(&baseline_shard.join("0001-run.mcs"));
    assert_eq!(ext_state.counters, base_state.counters);
    assert_eq!(ext_state.metadata.rng_state, base_state.metadata.rng_state);
    assert_eq!(ext_state.global_trackers, base_state.global_trackers);
    assert_eq!(ext_state.mobile_trackers, base_state.mobile_trackers);
    assert_eq!(ext_state.static_trackers, base_state.static_trackers);
    assert_eq!(ext_state.jump_statistics, base_state.jump_statistics);
    assert_eq!(
        solver_json(&shard)["counters"],
        solver_json(&baseline_shard)["counters"]
    );
    assert_eq!(
        mcs_files(&shard),
        mcs_files(&baseline_shard),
        "observer extension must leave the state file set unchanged"
    );
    assert_eq!(mcs_files(&shard), ["0001-run.mcs"]);

    // Debug state-write records expose every write even when they overwrite the same file.
    let debug_shard = temp.join("debug-observer");
    let debug_output = run_with_args(
        &package,
        &debug_shard,
        &[
            "--extension",
            &sample_text,
            "--extension-config",
            config,
            "--log-format",
            "json",
            "--log-level",
            "debug",
        ],
    );
    assert_eq!(exit_code(&debug_output), 0, "{}", stderr(&debug_output));
    let debug_baseline_shard = temp.join("debug-baseline");
    let debug_baseline = run_with_args(
        &package,
        &debug_baseline_shard,
        &["--log-format", "json", "--log-level", "debug"],
    );
    assert_eq!(exit_code(&debug_baseline), 0, "{}", stderr(&debug_baseline));
    let observer_writes = state_write_events(&debug_shard);
    let baseline_writes = state_write_events(&debug_baseline_shard);
    assert_eq!(
        observer_writes, baseline_writes,
        "observer extension must not add or change state writes"
    );
    assert_eq!(
        observer_writes,
        vec![("main".to_owned(), "completed".to_owned(), true)],
        "observer run should write only the final state"
    );
    assert_eq!(fs::read(&package).expect("package"), before_package);
}

#[test]
fn second_extension_selects_distinct_name_and_order() {
    let temp = safe_temp("two");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample)
        .to_string_lossy()
        .into_owned();
    let second = fixture_library(Fixture::Second)
        .to_string_lossy()
        .into_owned();
    let shard = temp.join("shard");
    let config = r#"{"sample":{"verbose":false},"second":{"verbose":false}}"#;
    let output = run_with_args(
        &package,
        &shard,
        &[
            "--extension",
            &sample,
            "--extension",
            &second,
            "--extension-config",
            config,
            "--log-level",
            "info",
        ],
    );
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    let log = job_log(&shard);
    let sample_init = log
        .find("sample: initialize name=sample")
        .expect("sample init");
    let second_init = log
        .find("second: initialize name=second")
        .expect("second init");
    assert!(sample_init < second_init, "{log}");
    let sample_final = log.find("sample: finalize").expect("sample finalize");
    let second_final = log.find("second: finalize").expect("second finalize");
    assert!(second_final < sample_final, "{log}");
}

#[test]
fn builtin_selector_syntax_and_unknown_builtin_exit_10_before_shard() {
    let temp = safe_temp("builtin");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    for selector in [
        "builtin:",
        "builtin:missing",
        "builtin:this_name_is_definitely_much_longer_than_the_sixty_four_byte_extension_contract_limit_1234567890",
    ] {
        let output = run_with_args(&package, &shard, &["--extension", selector]);
        assert_eq!(exit_code(&output), 10, "{selector}: {}", stderr(&output));
        assert!(stderr(&output).contains("builtin") || stderr(&output).contains("extension"));
        assert!(!shard.exists(), "{selector}: shard must not be created");
    }
}

#[test]
fn incompatible_abi_missing_symbol_and_null_entry_exit_17_after_shard() {
    let temp = safe_temp("bad-abi");
    let package = tuned_package(&temp, 1, 0, 0, None);
    for (index, kind) in [
        Fixture::IncompatibleAbi,
        Fixture::MissingEntry,
        Fixture::NullEntry,
    ]
    .into_iter()
    .enumerate()
    {
        let fixture = fixture_library(kind);
        let fixture_text = fixture.to_string_lossy().into_owned();
        let shard = temp.path().join(format!("shard-{index}"));
        let output = run_with_args(
            &package,
            &shard,
            &["--extension", &fixture_text, "--log-format", "json"],
        );
        assert_eq!(exit_code(&output), 17, "{kind:?}: {}", stderr(&output));
        assert!(shard.join("0001-solver.json").is_file(), "{kind:?}");
        assert!(shard.join("0001-stderr.log").is_file(), "{kind:?}");
        assert!(!shard.join("0001-run.mcs").exists(), "{kind:?}");
        let summary = solver_json(&shard);
        assert_eq!(summary["exitCode"], 17, "{kind:?}");
        assert_eq!(summary["abortReason"], "error", "{kind:?}");
        let error = summary["error"].as_str().expect("error string");
        assert!(
            !error.contains(&fixture_text)
                && !error.contains(&fixture.parent().unwrap().display().to_string()),
            "{kind:?}: solver.json leaked path: {error}"
        );
        let log = job_log(&shard);
        assert!(
            log.contains(&fixture_text),
            "{kind:?}: log missing path: {log}"
        );
        let events: Vec<Value> = log
            .lines()
            .filter_map(|line| serde_json::from_str::<Value>(line).ok())
            .filter(|value| value.get("event").is_some())
            .collect();
        let finished = events
            .iter()
            .find(|value| value["event"] == "sim.finished")
            .expect("sim.finished");
        assert_eq!(finished["exitCode"], 17, "{kind:?}");
        assert_eq!(finished["state"], "failed", "{kind:?}");
    }
}

#[test]
fn config_map_shape_bounds_and_unknown_keys_exit_10_before_shard() {
    let temp = safe_temp("config-map");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample)
        .to_string_lossy()
        .into_owned();
    let shard = temp.join("shard");
    for config in [
        "{".to_owned(),
        "[]".to_owned(),
        r#""x""#.to_owned(),
        r#"{"sample":[]}"#.to_owned(),
        r#"{"other":{}}"#.to_owned(),
    ] {
        let output = run_with_args(
            &package,
            &shard,
            &["--extension", &sample, "--extension-config", &config],
        );
        assert_eq!(exit_code(&output), 10, "{config}: {}", stderr(&output));
        assert!(!shard.exists(), "{config}: shard must not be created");
    }
    // Config without extension and config with --no-extensions are parser errors.
    let no_extension = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--extension-config",
        "{}",
    ]);
    assert_eq!(exit_code(&no_extension), 10);
    let conflict = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard.to_str().expect("utf8"),
        "--extension",
        &sample,
        "--extension-config",
        "{}",
        "--no-extensions",
    ]);
    assert_eq!(exit_code(&conflict), 10);
}

#[test]
fn oversized_extension_config_exits_10_before_shard() {
    let temp = safe_temp("config-oversized");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample)
        .to_string_lossy()
        .into_owned();
    let shard = temp.join("shard");
    let package_text = package.to_string_lossy().into_owned();
    let shard_text = shard.to_string_lossy().into_owned();
    // Linux caps one argv string at 128 KiB, below the 256 KiB config cap, so the binary's
    // debug-only test hook materializes the oversized value inside the same process path.
    let output = command()
        .args([
            "--db",
            package_text.as_str(),
            "--job",
            "1",
            "--io",
            shard_text.as_str(),
            "--extension",
            sample.as_str(),
            "--extension-config",
            "{}",
        ])
        .env(
            "MOCASSIN_SIM_TEST_OVERSIZED_EXTENSION_CONFIG_BYTES",
            "262145",
        )
        .output()
        .expect("run oversized config");
    assert_eq!(exit_code(&output), 10, "{}", stderr(&output));
    assert!(
        stderr(&output).contains("maximum is 262144"),
        "{}",
        stderr(&output)
    );
    assert!(!shard.exists());
}

#[test]
fn config_per_name_precedence_cli_then_package_then_defaults() {
    let temp = safe_temp("precedence");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample)
        .to_string_lossy()
        .into_owned();
    let second = fixture_library(Fixture::Second)
        .to_string_lossy()
        .into_owned();
    let package_marker = temp.join("package-marker");
    let cli_marker = temp.join("cli-marker");
    let package_config = format!(
        r#"{{"marker":"{}","verbose":false}}"#,
        package_marker.display()
    );
    set_job_extensions(&package, 1, &[("sample", &package_config)]);

    // CLI key overrides the package entry.
    let shard_cli = temp.join("shard-cli");
    let cli_config = format!(r#"{{"sample":{{"marker":"{}"}}}}"#, cli_marker.display());
    let output = run_with_args(
        &package,
        &shard_cli,
        &["--extension", &sample, "--extension-config", &cli_config],
    );
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert!(cli_marker.is_file());
    assert!(!package_marker.exists());
    assert!(job_log(&shard_cli).contains("config_source=\"cli\""));

    // Missing CLI key falls back to the package entry for that name.
    let shard_package = temp.join("shard-package");
    let output = run_with_args(
        &package,
        &shard_package,
        &[
            "--extension",
            &sample,
            "--extension",
            &second,
            "--extension-config",
            r#"{"second":{}}"#,
        ],
    );
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert!(package_marker.is_file());
    assert!(job_log(&shard_package).contains("config_source=\"job\""));

    // No package entry and no CLI key uses {} defaults.
    let temp_default = safe_temp("precedence-default");
    let package_default = tuned_package(&temp_default, 1, 0, 0, None);
    let sample_default = fixture_library(Fixture::Sample)
        .to_string_lossy()
        .into_owned();
    let shard_default = temp_default.join("shard");
    let output = run_with_args(
        &package_default,
        &shard_default,
        &["--extension", &sample_default],
    );
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    let log = job_log(&shard_default);
    assert!(log.contains("config_source=\"default\""), "{log}");
    assert!(log.contains("config={}"), "{log}");

    // Invalid matched package config is exit 17 after shard setup.
    let shard_bad = temp.join("shard-bad-package");
    let bad_package = tuned_package(&temp, 1, 0, 0, None);
    set_job_extensions(&bad_package, 1, &[("sample", "[]")]);
    let output = run_with_args(&bad_package, &shard_bad, &["--extension", &sample]);
    assert_eq!(exit_code(&output), 17, "{}", stderr(&output));
    assert!(shard_bad.join("0001-solver.json").is_file());
    assert!(!shard_bad.join("0001-run.mcs").exists());

    // Unmatched package entries are inert.
    let inert_package = tuned_package(&temp, 1, 0, 0, None);
    set_job_extensions(&inert_package, 1, &[("unused", "[]")]);
    let shard_inert = temp.join("shard-inert");
    let output = run_with_args(
        &inert_package,
        &shard_inert,
        &["--extension", &sample_default],
    );
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
}

#[test]
fn no_extension_and_no_extensions_never_auto_load_or_scan() {
    let temp = safe_temp("no-auto");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let marker = temp.join("marker");
    let config = format!(r#"{{"marker":"{}"}}"#, marker.display());
    set_job_extensions(&package, 1, &[("sample", &config)]);
    let sample = fixture_library(Fixture::Sample);
    let local_copy = temp.path().join(format!(
        "{}sample_lib{}",
        std::env::consts::DLL_PREFIX,
        std::env::consts::DLL_SUFFIX
    ));
    fs::copy(&sample, &local_copy).expect("copy fixture into cwd/package dir");
    #[cfg(unix)]
    chmod(&local_copy, 0o755);

    let shard = temp.join("shard");
    let run_with = |extra: &[&str], shard: &Path| {
        let mut args = vec![
            "--db".to_owned(),
            package.to_string_lossy().into_owned(),
            "--job".to_owned(),
            "1".to_owned(),
            "--io".to_owned(),
            shard.to_string_lossy().into_owned(),
            "--log-level".to_owned(),
            "info".to_owned(),
        ];
        args.extend(extra.iter().map(|value| (*value).to_owned()));
        let refs: Vec<&str> = args.iter().map(String::as_str).collect();
        command()
            .current_dir(temp.path())
            .args(&refs)
            .output()
            .expect("run")
    };
    let pure = run_with(&[], &shard);
    assert_eq!(exit_code(&pure), 0, "{}", stderr(&pure));
    assert!(
        !marker.exists(),
        "package extension entry must not auto-load"
    );
    assert!(!job_log(&shard).contains("sample: initialize"));

    let no_ext = run_with(&["--no-extensions"], &temp.join("shard-no-ext"));
    assert_eq!(exit_code(&no_ext), 0, "{}", stderr(&no_ext));
    assert!(!marker.exists(), "--no-extensions must not load");
    assert!(!job_log(&temp.join("shard-no-ext")).contains("sample: initialize"));

    let explicit = run_with(
        &["--extension", &sample.to_string_lossy()],
        &temp.join("shard-explicit"),
    );
    assert_eq!(exit_code(&explicit), 0, "{}", stderr(&explicit));
    assert!(
        marker.is_file(),
        "explicit --extension should apply the matched package config"
    );
}

#[test]
fn extension_path_policy_guards_exit_17() {
    let temp = safe_temp("path-policy");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample);
    let copy_sample = |name: &str| -> PathBuf {
        let path = temp.join(name);
        fs::copy(&sample, &path).expect("copy fixture");
        #[cfg(unix)]
        chmod(&path, 0o755);
        path
    };
    let valid = copy_sample(&format!("libsample{}", std::env::consts::DLL_SUFFIX));
    let suffix = format!(
        "libsample.{}",
        std::env::consts::DLL_SUFFIX.trim_start_matches('.')
    );
    let wrong = copy_sample("libsample.txt");
    let traversal = temp
        .join("sub")
        .join("..")
        .join(format!("libsample{}", std::env::consts::DLL_SUFFIX));
    let missing = temp
        .path()
        .join(format!("missing{}", std::env::consts::DLL_SUFFIX));
    let directory = temp
        .path()
        .join(format!("dir{}", std::env::consts::DLL_SUFFIX));
    fs::create_dir(&directory).expect("dir with suffix");
    let duplicate = valid.clone();
    let mut cases: Vec<(String, PathBuf)> = vec![
        ("traversal".to_owned(), traversal),
        ("missing".to_owned(), missing),
        ("directory".to_owned(), directory),
        ("suffix".to_owned(), wrong),
        ("duplicate".to_owned(), duplicate),
    ];
    #[cfg(unix)]
    {
        let link = temp
            .path()
            .join(format!("link{}", std::env::consts::DLL_SUFFIX));
        std::os::unix::fs::symlink(&sample, &link).expect("symlink");
        cases.push(("symlink".to_owned(), link));

        let world_file = copy_sample(&format!("worldfile{}", std::env::consts::DLL_SUFFIX));
        chmod(&world_file, 0o666);
        cases.push(("world-file".to_owned(), world_file));

        let world_dir = temp.join("world");
        fs::create_dir(&world_dir).expect("world dir");
        chmod(&world_dir, 0o777);
        let inside = world_dir.join(format!("inside{}", std::env::consts::DLL_SUFFIX));
        fs::copy(&sample, &inside).expect("copy inside");
        chmod(&inside, 0o755);
        cases.push(("world-dir".to_owned(), inside));
    }
    let _ = suffix;
    for (index, (label, path)) in cases.into_iter().enumerate() {
        let shard = temp.path().join(format!("shard-{index}"));
        let path_text = path.to_string_lossy().into_owned();
        let output = if label == "duplicate" {
            run_with_args(
                &package,
                &shard,
                &["--extension", &path_text, "--extension", &path_text],
            )
        } else {
            run_with_args(&package, &shard, &["--extension", &path_text])
        };
        assert_eq!(exit_code(&output), 17, "{label}: {}", stderr(&output));
        assert!(shard.join("0001-solver.json").is_file(), "{label}");
        assert!(!shard.join("0001-run.mcs").exists(), "{label}");
        let summary = solver_json(&shard);
        let error = summary["error"].as_str().expect("error");
        assert!(
            !error.contains(&temp.path().display().to_string()),
            "{label}: solver.json leaked temp path: {error}"
        );
        let log = job_log(&shard);
        assert!(log.contains("extension error"), "{label}: {log}");
        if label == "duplicate" {
            assert!(
                error.contains("duplicate extension path"),
                "duplicate canonical path must hit the path guard: {error}"
            );
        }
    }

    // A safe path succeeds.
    let shard = temp.join("shard-safe");
    let valid_text = valid.to_string_lossy().into_owned();
    let output = run_with_args(&package, &shard, &["--extension", &valid_text]);
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));

    #[cfg(unix)]
    {
        use std::ffi::OsString;
        use std::os::unix::ffi::OsStringExt;
        let non_utf8 = temp
            .path()
            .join(OsString::from_vec(vec![b'x', 0xff, b'.', b's', b'o']));
        let shard = temp.join("shard-non-utf8");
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
            .arg("--extension")
            .arg(&non_utf8)
            .output()
            .expect("run non-utf8 path");
        assert_eq!(exit_code(&output), 17, "{}", stderr(&output));
    }
}

#[cfg(unix)]
#[test]
fn non_utf8_shard_with_extension_selection_exits_10() {
    use std::ffi::OsString;
    use std::os::unix::ffi::OsStringExt;

    let temp = safe_temp("non-utf8-shard");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample);
    let shard = temp.path().join(OsString::from_vec(b"shard-\xff".to_vec()));
    let output = command()
        .arg("--db")
        .arg(&package)
        .arg("--job")
        .arg("1")
        .arg("--io")
        .arg(&shard)
        .arg("--extension")
        .arg(&sample)
        .arg("--log-level")
        .arg("error")
        .output()
        .expect("run non-utf8 shard");
    assert_eq!(exit_code(&output), 10, "{}", stderr(&output));
    assert!(stderr(&output).contains("UTF-8"), "{}", stderr(&output));
    assert!(!shard.exists());
}

#[test]
fn duplicate_extension_name_exits_17_after_shard() {
    let temp = safe_temp("duplicate-name");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample);
    let first = temp.path().join(format!(
        "{}first{}",
        std::env::consts::DLL_PREFIX,
        std::env::consts::DLL_SUFFIX
    ));
    let second = temp.path().join(format!(
        "{}second{}",
        std::env::consts::DLL_PREFIX,
        std::env::consts::DLL_SUFFIX
    ));
    fs::copy(&sample, &first).expect("copy first fixture");
    fs::copy(&sample, &second).expect("copy second fixture");
    #[cfg(unix)]
    {
        chmod(&first, 0o755);
        chmod(&second, 0o755);
    }
    let first_text = first.to_string_lossy().into_owned();
    let second_text = second.to_string_lossy().into_owned();
    let shard = temp.join("shard");
    let output = run_with_args(
        &package,
        &shard,
        &[
            "--extension",
            &first_text,
            "--extension",
            &second_text,
            "--log-level",
            "info",
        ],
    );
    assert_eq!(exit_code(&output), 17, "{}", stderr(&output));
    assert!(shard.join("0001-solver.json").is_file());
    assert!(!shard.join("0001-run.mcs").exists());
    let summary = solver_json(&shard);
    assert_eq!(summary["exitCode"], 17);
    assert_eq!(summary["abortReason"], "error");
    let error = summary["error"].as_str().expect("error");
    assert!(error.contains("duplicate extension name"), "{error}");
    assert!(
        !error.contains(&temp.path().display().to_string()),
        "solver.json leaked path: {error}"
    );
    let log = job_log(&shard);
    assert!(log.contains("extension loaded"), "{log}");
    assert!(log.contains(&first_text), "{log}");
    assert!(log.contains(&second_text), "{log}");
}

#[test]
fn extension_error_saves_state_when_possible_and_writes_exit_17() {
    let temp = safe_temp("ext-error");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample)
        .to_string_lossy()
        .into_owned();
    let shard = temp.join("shard");
    let config = r#"{"sample":{"fail_before_cycle":true}}"#;
    let output = run_with_args(
        &package,
        &shard,
        &[
            "--extension",
            &sample,
            "--extension-config",
            config,
            "--log-format",
            "json",
            "--log-level",
            "info",
        ],
    );
    assert_eq!(exit_code(&output), 17, "{}", stderr(&output));
    let run_state = shard.join("0001-run.mcs");
    assert!(run_state.is_file(), "error state must be written");
    let run_state_doc = state(&run_state);
    assert_eq!(run_state_doc.metadata.abort_reason, "error");
    assert_eq!(run_state_doc.metadata.cycle_count, 0);
    let summary = solver_json(&shard);
    assert_eq!(summary["exitCode"], 17);
    assert_eq!(summary["abortReason"], "error");
    assert_eq!(summary["state"]["run"], "0001-run.mcs");
    let error = summary["error"].as_str().expect("error");
    assert!(error.contains("before_cycle"), "{error}");
    assert!(!error.contains(&sample), "{error}");
    let log = job_log(&shard);
    assert!(log.contains(&sample), "{log}");
    assert!(log.contains("KMC run failed"), "{log}");
    assert!(stdout(&output).contains("<STATISTICS_DUMP>"));
    assert!(stdout(&output).contains("ERR_CODE=17"));
    let events: Vec<Value> = log
        .lines()
        .filter_map(|line| serde_json::from_str::<Value>(line).ok())
        .filter(|value| value.get("event").is_some())
        .collect();
    let finished = events
        .iter()
        .find(|value| value["event"] == "sim.finished")
        .expect("sim.finished");
    assert_eq!(finished["exitCode"], 17);
    assert_eq!(finished["state"], "failed");

    // --no-state suppresses the error state write but still exits 17.
    let shard_no_state = temp.join("shard-no-state");
    let output = run_with_args(
        &package,
        &shard_no_state,
        &[
            "--extension",
            &sample,
            "--extension-config",
            config,
            "--no-state",
            "--log-level",
            "error",
        ],
    );
    assert_eq!(exit_code(&output), 17, "{}", stderr(&output));
    assert!(!shard_no_state.join("0001-run.mcs").exists());
    assert!(!shard_no_state.join("0001-prerun.mcs").exists());
    let summary = solver_json(&shard_no_state);
    assert_eq!(summary["exitCode"], 17);
    assert!(summary["state"]["run"].is_null());

    // Finalize failure after completion writes an error state and exits 17.
    let shard_finalize = temp.join("shard-finalize");
    let output = run_with_args(
        &package,
        &shard_finalize,
        &[
            "--extension",
            &sample,
            "--extension-config",
            r#"{"sample":{"fail_finalize":true}}"#,
            "--log-level",
            "error",
        ],
    );
    assert_eq!(exit_code(&output), 17, "{}", stderr(&output));
    let final_state = state(&shard_finalize.join("0001-run.mcs"));
    assert_eq!(final_state.metadata.abort_reason, "error");
    assert_eq!(solver_json(&shard_finalize)["exitCode"], 17);

    // Block-hook failures also write an error state and exit 17.
    for (label, mode, hook) in [
        ("before-block", "fail_before_block", "before_block"),
        ("after-block", "fail_after_block", "after_block"),
    ] {
        let shard = temp.path().join(format!("shard-{label}"));
        let config = format!(r#"{{"sample":{{"{mode}":true}}}}"#);
        let output = run_with_args(
            &package,
            &shard,
            &[
                "--extension",
                &sample,
                "--extension-config",
                &config,
                "--log-format",
                "json",
                "--log-level",
                "info",
            ],
        );
        assert_eq!(exit_code(&output), 17, "{label}: {}", stderr(&output));
        let run_state = shard.join("0001-run.mcs");
        assert!(run_state.is_file(), "{label}: error state must be written");
        let document = state(&run_state);
        assert_eq!(document.metadata.abort_reason, "error", "{label}");
        assert!(document.metadata.cycle_count >= 1, "{label}");
        let summary = solver_json(&shard);
        assert_eq!(summary["exitCode"], 17, "{label}");
        assert_eq!(summary["abortReason"], "error", "{label}");
        let error = summary["error"].as_str().expect("error");
        assert!(error.contains(hook), "{label}: {error}");
        assert!(!error.contains(&sample), "{label}: {error}");
        let log = job_log(&shard);
        assert!(log.contains(&sample), "{label}: {log}");
        assert!(log.contains(hook), "{label}: {log}");
        assert!(stdout(&output).contains("ERR_CODE=17"), "{label}");
    }
}

#[test]
fn host_metadata_and_mmc_callbacks_in_kmc() {
    let temp = safe_temp("metadata");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample)
        .to_string_lossy()
        .into_owned();
    let shard = temp.join("shard");
    let output = run_with_args(
        &package,
        &shard,
        &[
            "--extension",
            &sample,
            "--extension-config",
            r#"{"sample":{"mmc_callbacks":true,"verbose":true}}"#,
            "--log-level",
            "info",
        ],
    );
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    let log = job_log(&shard);
    assert!(log.contains("job=1 kind=0"), "{log}");
    assert!(log.contains("prefix=0001"), "{log}");
    assert!(log.contains("shard="), "{log}");
    assert!(
        log.contains("mmc_callbacks scale=2 owns=2 complete=2"),
        "{log}"
    );
    assert!(log.contains("sample: before_block"), "{log}");
    assert!(log.contains("sample: after_block"), "{log}");
}

#[test]
fn extension_flags_rejected_in_write_free_modes_and_batch() {
    let temp = safe_temp("modes");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let sample = fixture_library(Fixture::Sample)
        .to_string_lossy()
        .into_owned();
    for extra in [
        vec!["--dry-run", "--extension", sample.as_str()],
        vec!["--validate-only", "--extension", sample.as_str()],
        vec!["--dry-run", "--extension", "builtin:missing"],
    ] {
        let shard = temp.join("disabled");
        let output = run_with_args(&package, &shard, &extra);
        assert_eq!(exit_code(&output), 10, "{extra:?}");
        assert!(!shard.exists());
    }
    let root = temp.join("batch-root");
    for extra in [
        vec!["--extension", sample.as_str()],
        vec!["--extension", "builtin:missing"],
        vec!["--extension-config", "{}"],
    ] {
        let mut args = vec![
            "batch".to_owned(),
            "--db".to_owned(),
            package.to_string_lossy().into_owned(),
            "--jobs".to_owned(),
            "1".to_owned(),
            "--io-root".to_owned(),
            root.to_string_lossy().into_owned(),
        ];
        args.extend(extra.iter().map(|value| (*value).to_owned()));
        let refs: Vec<&str> = args.iter().map(String::as_str).collect();
        let output = run(&refs);
        assert_eq!(exit_code(&output), 10, "{extra:?}: {}", stderr(&output));
        assert!(!root.exists());
    }
    // Batch --no-extensions is accepted and runs pure (children reject extension flags).
    let batch_package = tuned_all_package(&temp, 1, 0);
    let root = temp.join("batch-pure");
    let output = run(&[
        "batch",
        "--db",
        batch_package.to_str().expect("utf8"),
        "--jobs",
        "1",
        "--io-root",
        root.to_str().expect("utf8"),
        "--no-extensions",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", stderr(&output));
    assert!(root.join("0000-0999/0001-run.mcs").is_file());
}
#[test]
fn builtin_mmcfe_is_registered_in_19d_and_reaches_mmc_job_preflight() {
    let temp = safe_temp("builtin-mmcfe");
    let package = tuned_package(&temp, 1, 0, 0, None);
    let shard = temp.join("shard");
    let output = run_with_args(
        &package,
        &shard,
        &["--extension", "builtin:mmcfe", "--log-level", "info"],
    );
    // The registered built-in reaches extension setup/lifecycle (exit 17 for a KMC job), not unknown-builtin 10.
    assert_eq!(exit_code(&output), 17, "{}", stderr(&output));
    assert!(!stderr(&output).contains("unknown built-in extension"));
    assert!(shard.join("0001-solver.json").is_file());
    let summary = solver_json(&shard);
    assert_eq!(summary["exitCode"], 17);
    assert!(
        summary["error"]
            .as_str()
            .is_some_and(|error| error.contains("MMCFE requires an MMC job"))
    );
    assert!(!shard.join("0001-run.mcs").exists());
    assert!(!shard.join("0001-mmcfe.db").exists());
}
