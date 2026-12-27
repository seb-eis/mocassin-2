// SPDX-License-Identifier: MIT

//! Built-in MMCFE extension, database, resume, and CLI lifecycle tests (spec 19D).

mod support;

use std::fs;
use std::path::{Path, PathBuf};
use std::process::Output;

use mocassin_state::{StateReader, StateWriter};
use serde_json::Value;
use support::extensions::{Fixture, fixture_library};
use support::{
    TempDir, command, mmc_package, rewrite_mmc_flags, rewrite_mmc_min_success_rate, run,
    tuned_package,
};

type AlphaRowTuple = (i64, i64, i64, f64, f64, i64, Vec<u8>, Vec<u8>, i64, i64);

const FAST_CONFIG: &str = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":2,"histogramSize":4,"histogramRange":10.0}"#;
const RESUME_CONFIG: &str = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":200,"histogramSize":4,"histogramRange":10.0}"#;
const LOG_CONFIG: &str = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":2,"histogramSize":4,"histogramRange":2.0}"#;
const ABOVE_TARGET_CONFIG: &str = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":200,"logCycles":200,"histogramSize":4,"histogramRange":10.0}"#;

fn exit_code(output: &Output) -> i32 {
    output.status.code().expect("normal exit")
}

fn text(output: &Output, stream: bool) -> String {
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

fn run_mmcfe(package: &Path, shard: &Path, config: Option<&str>, extra: &[&str]) -> Output {
    let package = package.to_str().expect("utf8");
    let shard = shard.to_str().expect("utf8");
    let mut args = vec![
        "--db",
        package,
        "--job",
        "2",
        "--io",
        shard,
        "--extension",
        "builtin:mmcfe",
        "--log-level",
        "info",
    ];
    let config_arg;
    if let Some(config) = config {
        config_arg = format!(r#"{{"mmcfe":{config}}}"#);
        args.extend(["--extension-config", &config_arg]);
    }
    args.extend_from_slice(extra);
    run(&args)
}

fn run_mmcfe_env(
    package: &Path,
    shard: &Path,
    config: Option<&str>,
    key: &str,
    value: &str,
) -> Output {
    let package = package.to_str().expect("utf8");
    let shard = shard.to_str().expect("utf8");
    let mut args = vec![
        "--db",
        package,
        "--job",
        "2",
        "--io",
        shard,
        "--extension",
        "builtin:mmcfe",
        "--log-level",
        "info",
    ];
    let config_arg;
    if let Some(config) = config {
        config_arg = format!(r#"{{"mmcfe":{config}}}"#);
        args.extend(["--extension-config", &config_arg]);
    }
    command()
        .args(&args)
        .env(key, value)
        .output()
        .expect("run mocassin-sim")
}

fn fast_package(temp: &TempDir, target_mcsp: u64) -> PathBuf {
    mmc_package(temp, target_mcsp, 0, None, None, &[("mmcfe", FAST_CONFIG)])
}

fn open_db(shard: &Path) -> rusqlite::Connection {
    rusqlite::Connection::open(shard.join("0002-mmcfe.db")).expect("open mmcfe db")
}

fn count_rows(connection: &rusqlite::Connection) -> (i64, i64, i64) {
    let runs = connection
        .query_row("SELECT COUNT(*) FROM mmcfe_runs", [], |row| row.get(0))
        .expect("runs");
    let alphas = connection
        .query_row("SELECT COUNT(*) FROM mmcfe_alpha", [], |row| row.get(0))
        .expect("alphas");
    let resumes = connection
        .query_row("SELECT COUNT(*) FROM mmcfe_resume", [], |row| row.get(0))
        .expect("resumes");
    (runs, alphas, resumes)
}

#[test]
fn mmcfe_builtin_registered_in_19c_registry_and_runs_schedule() {
    let temp = TempDir::new("mmcfe-basic");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(shard.join("0002-run.mcs").is_file());
    assert!(shard.join("0002-mmcfe.db").is_file());
    assert!(!shard.join("mmcfelog.db").exists());
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 0);
    assert_eq!(summary["abortReason"], "completed");
    let (runs, alphas, resumes) = count_rows(&open_db(&shard));
    assert_eq!((runs, alphas, resumes), (1, 2, 1));
}

#[test]
fn mmcfe_database_matches_contract_shape_row_semantics_and_no_legacy_db() {
    let temp = TempDir::new("mmcfe-shape");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let connection = open_db(&shard);
    let tables: Vec<String> = {
        let mut statement = connection
            .prepare("SELECT name FROM sqlite_master WHERE type='table' ORDER BY name")
            .expect("prepare");
        statement
            .query_map([], |row| row.get(0))
            .expect("query")
            .collect::<Result<_, _>>()
            .expect("collect")
    };
    assert_eq!(
        tables,
        vec!["mmcfe_alpha", "mmcfe_resume", "mmcfe_runs", "schema_info"]
    );
    let (job_id, variant, alpha_count, alpha_min, alpha_max, cycles_per_alpha, relax_cycles, status, error): (i64, String, i64, f64, f64, i64, i64, String, Option<String>) = connection
        .query_row(
            "SELECT job_id, variant, alpha_count, alpha_min, alpha_max, cycles_per_alpha, relax_cycles, status, error_message FROM mmcfe_runs WHERE run_id = 1",
            [],
            |row| {
                Ok((
                    row.get(0)?, row.get(1)?, row.get(2)?, row.get(3)?, row.get(4)?, row.get(5)?,
                    row.get(6)?, row.get(7)?, row.get(8)?,
                ))
            },
        )
        .expect("run row");
    assert_eq!((job_id, variant.as_str(), alpha_count), (2, "total", 1));
    assert_eq!((alpha_min, alpha_max), (0.0, 1.0));
    assert_eq!((cycles_per_alpha, relax_cycles), (2, 1));
    assert_eq!(status, "completed");
    assert!(error.is_none());
    let (seed_hash, started, completed): (String, String, Option<String>) = connection
        .query_row(
            "SELECT seed_hash, started_utc, completed_utc FROM mmcfe_runs WHERE run_id = 1",
            [],
            |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?)),
        )
        .expect("run fields");
    assert_eq!(
        seed_hash,
        summary(&shard)["seedHash"].as_str().expect("seed")
    );
    assert!(!started.is_empty());
    assert!(completed.is_some());
    let mut rows = Vec::new();
    {
        let mut statement = connection
            .prepare(
                "SELECT alpha_index, alpha, cycles, accepted, energy_min_ev, energy_max_ev, bin_count, histogram, log_dos, underflow, overflow FROM mmcfe_alpha WHERE run_id = 1 ORDER BY alpha_index",
            )
            .expect("prepare");
        let mapped = statement
            .query_map([], |row| {
                Ok((
                    row.get::<_, i64>(0)?,
                    row.get::<_, f64>(1)?,
                    row.get::<_, i64>(2)?,
                    row.get::<_, i64>(3)?,
                    row.get::<_, f64>(4)?,
                    row.get::<_, f64>(5)?,
                    row.get::<_, i64>(6)?,
                    row.get::<_, Vec<u8>>(7)?,
                    row.get::<_, Vec<u8>>(8)?,
                    row.get::<_, i64>(9)?,
                    row.get::<_, i64>(10)?,
                ))
            })
            .expect("query");
        for row in mapped {
            rows.push(row.expect("alpha row"));
        }
    }
    assert_eq!(rows.len(), 2);
    for (index, row) in rows.iter().enumerate() {
        let (
            alpha_index,
            alpha,
            cycles,
            accepted,
            min_ev,
            max_ev,
            bin_count,
            hist_raw,
            dos_raw,
            underflow,
            overflow,
        ) = row;
        assert_eq!(*alpha_index, i64::try_from(index).expect("index"));
        assert!((*alpha - index as f64).abs() < 1e-12);
        assert_eq!((*cycles, *bin_count), (2, 4));
        assert!(*accepted >= 0 && *accepted <= *cycles);
        assert!(*min_ev < *max_ev && min_ev.is_finite() && max_ev.is_finite());
        let histogram: Vec<u64> = rmp_serde::from_slice(hist_raw).expect("hist");
        let log_dos: Vec<f64> = rmp_serde::from_slice(dos_raw).expect("dos");
        assert_eq!(histogram.len(), 4);
        assert_eq!(log_dos.len(), 4);
        let sum: u64 = histogram.iter().sum::<u64>() + *underflow as u64 + *overflow as u64;
        assert_eq!(sum, *cycles as u64);
    }
    let (state, hash): (Vec<u8>, String) = connection
        .query_row(
            "SELECT state, state_sha256 FROM mmcfe_resume WHERE run_id = 1",
            [],
            |row| Ok((row.get(0)?, row.get(1)?)),
        )
        .expect("resume");
    assert_eq!(hash, mmcfe_resume_hash(&state));
    assert!(shard.join("0002-mmcfe.db").is_file());
    assert!(!shard.join("mmcfelog.db").exists());
    assert!(!shard.join("0002-mmcfe.db-wal").exists());
    assert!(!shard.join("0002-mmcfe.db-shm").exists());
}

fn mmcfe_resume_hash(bytes: &[u8]) -> String {
    use sha2::Digest as _;
    let digest = sha2::Sha256::digest(bytes);
    digest.iter().map(|byte| format!("{byte:02x}")).collect()
}

#[test]
fn mmcfe_package_config_is_inert_without_explicit_selection() {
    let temp = TempDir::new("mmcfe-inert");
    let package = mmc_package(&temp, 1, 0, None, None, &[("mmcfe", "{\"alphaCount\":0}")]);
    let shard = temp.join("shard");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(shard.join("0002-run.mcs").is_file());
    assert!(!shard.join("0002-mmcfe.db").exists());
    let pure = temp.join("pure");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        pure.to_str().expect("utf8"),
        "--no-extensions",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(!pure.join("0002-mmcfe.db").exists());
}

#[test]
fn mmcfe_package_config_is_used_and_cli_name_map_overrides_it() {
    let temp = TempDir::new("mmcfe-config-precedence");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let output = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let (_, alphas, _) = count_rows(&open_db(&shard));
    assert_eq!(alphas, 2);

    let override_config = r#"{"alphaCount":2,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":1,"histogramSize":4,"histogramRange":10.0}"#;
    let override_shard = temp.join("override");
    let output = run_mmcfe(&package, &override_shard, Some(override_config), &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let (_, alphas, _) = count_rows(&open_db(&override_shard));
    assert_eq!(alphas, 3);
}

#[test]
fn mmcfe_extension_config_map_shape_cap_unknown_key_and_missing_extension_exit_10() {
    let temp = TempDir::new("mmcfe-config-errors");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let package_text = package.to_str().expect("utf8");
    let shard_text = shard.to_str().expect("utf8");
    for (config_arg, extra_args) in [
        (
            r#"{"other":{}}"#.to_owned(),
            vec!["--extension", "builtin:mmcfe"],
        ),
        (
            r#"{"mmcfe":[]}"#.to_owned(),
            vec!["--extension", "builtin:mmcfe"],
        ),
        (
            r#"{"mmcfe":{}}"#.to_owned(),
            vec!["--extension", "builtin:missing"],
        ),
    ] {
        let mut args = vec![
            "--db",
            package_text,
            "--job",
            "2",
            "--io",
            shard_text,
            "--extension-config",
            &config_arg,
        ];
        args.extend(extra_args);
        let output = run(&args);
        assert_eq!(
            exit_code(&output),
            10,
            "{config_arg}: {}",
            text(&output, false)
        );
        assert!(!shard.exists(), "{config_arg}");
    }
    let output = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard_text,
        "--extension",
        "builtin:mmcfe",
        "--extension-config",
        "not json",
    ]);
    assert_eq!(exit_code(&output), 10);
}

#[test]
fn mmcfe_unknown_builtin_and_extension_selection_in_write_free_or_batch_exit_10() {
    let temp = TempDir::new("mmcfe-write-free");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let package_text = package.to_str().expect("utf8");
    let shard_text = shard.to_str().expect("utf8");
    for extra in [vec!["--dry-run"], vec!["--validate-only"]] {
        let mut args = vec![
            "--db",
            package_text,
            "--job",
            "2",
            "--io",
            shard_text,
            "--extension",
            "builtin:mmcfe",
        ];
        args.extend(extra.clone());
        let output = run(&args);
        assert_eq!(exit_code(&output), 10, "{extra:?}");
        assert!(!shard.exists());
    }
    let batch_root = temp.join("batch");
    let output = run(&[
        "batch",
        "--db",
        package_text,
        "--jobs",
        "2",
        "--io-root",
        batch_root.to_str().expect("utf8"),
        "--extension",
        "builtin:mmcfe",
    ]);
    assert_eq!(exit_code(&output), 10, "{}", text(&output, false));
    assert!(!batch_root.exists());
}

#[test]
fn mmcfe_no_extensions_conflicts_and_runs_pure_mmc() {
    let temp = TempDir::new("mmcfe-no-extensions");
    let package = fast_package(&temp, 1);
    let shard = temp.join("shard");
    let package_text = package.to_str().expect("utf8");
    let shard_text = shard.to_str().expect("utf8");
    let conflict = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard_text,
        "--extension",
        "builtin:mmcfe",
        "--no-extensions",
    ]);
    assert_eq!(exit_code(&conflict), 10);
    assert!(!shard.exists());
    let pure = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard_text,
        "--no-extensions",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&pure), 0, "{}", text(&pure, false));
    assert!(shard.join("0002-run.mcs").is_file());
    assert!(!shard.join("0002-mmcfe.db").exists());
}

#[test]
fn mmcfe_duplicate_name_or_path_and_invalid_package_config_exit_17_after_shard() {
    let temp = TempDir::new("mmcfe-duplicate");
    let package = fast_package(&temp, 100);
    let sample = fixture_library(Fixture::Sample);
    let package_text = package.to_str().expect("utf8");
    let shard = temp.join("shard");
    let shard_text = shard.to_str().expect("utf8");
    let duplicate_name = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard_text,
        "--extension",
        "builtin:mmcfe",
        "--extension",
        "builtin:mmcfe",
        "--log-level",
        "error",
    ]);
    assert_eq!(
        exit_code(&duplicate_name),
        17,
        "{}",
        text(&duplicate_name, false)
    );
    assert!(shard.join("0002-solver.json").is_file());
    assert!(!shard.join("0002-mmcfe.db").exists());
    assert!(!shard.join("0002-run.mcs").exists());

    let shard2 = temp.join("shard2");
    let sample_text = sample.to_str().expect("utf8");
    let duplicate_path = run(&[
        "--db",
        package_text,
        "--job",
        "2",
        "--io",
        shard2.to_str().expect("utf8"),
        "--extension",
        sample_text,
        "--extension",
        sample_text,
        "--log-level",
        "error",
    ]);
    assert_eq!(
        exit_code(&duplicate_path),
        17,
        "{}",
        text(&duplicate_path, false)
    );
    assert!(shard2.join("0002-solver.json").is_file());

    let invalid_pkg = mmc_package(&temp, 100, 0, None, None, &[("mmcfe", "{not json")]);
    let shard3 = temp.join("shard3");
    let invalid = run(&[
        "--db",
        invalid_pkg.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        shard3.to_str().expect("utf8"),
        "--extension",
        "builtin:mmcfe",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&invalid), 17, "{}", text(&invalid, false));
    assert!(shard3.join("0002-solver.json").is_file());
    assert!(!shard3.join("0002-mmcfe.db").exists());
    assert!(!shard3.join("0002-run.mcs").exists());
}

#[test]
fn mmcfe_mixed_builtin_native_invalid_package_config_exits_17_before_resume_and_18() {
    let temp = TempDir::new("mmcfe-mixed");
    let package = mmc_package(
        &temp,
        1,
        0,
        None,
        None,
        &[("mmcfe", FAST_CONFIG), ("sample", "{not json")],
    );
    let sample = fixture_library(Fixture::Sample);
    let shard = temp.join("shard");
    // Seed a completed plain-MC state (no DB) so 18 would otherwise be possible.
    let initial = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&initial), 0, "{}", text(&initial, false));
    // Rewrite package extensions to include the invalid native sample config, keeping model/lattice.
    let package2 = support::copy_named_package(&temp, "step-13-populated");
    support::rewrite_lattice_pattern(&package2, &[1, 2, 2]);
    support::rewrite_mmc_job(
        &package2,
        1,
        0,
        None,
        None,
        &[("mmcfe", FAST_CONFIG), ("sample", "{not json")],
    );
    let output = run(&[
        "--db",
        package2.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        shard.to_str().expect("utf8"),
        "--extension",
        "builtin:mmcfe",
        "--extension",
        sample.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 17, "{}", text(&output, false));
    assert!(shard.join("0002-solver.json").is_file());
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 17);
    assert!(!shard.join("0002-mmcfe.db").exists());
    assert_eq!(
        StateReader::new()
            .read_path(&shard.join("0002-run.mcs"))
            .expect("state")
            .metadata
            .abort_reason,
        "completed"
    );
}

#[test]
fn mmcfe_semantic_config_kmc_job_and_break_tolerance_exit_17_without_db_or_state() {
    let temp = TempDir::new("mmcfe-semantic");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let output = run_mmcfe(&package, &shard, Some(r#"{"alphaMin":-1.0}"#), &[]);
    assert_eq!(exit_code(&output), 17, "{}", text(&output, false));
    assert!(shard.join("0002-solver.json").is_file());
    assert!(!shard.join("0002-mmcfe.db").exists());
    assert!(!shard.join("0002-run.mcs").exists());

    let break_pkg = mmc_package(&temp, 100, 0, None, Some(0.1), &[("mmcfe", FAST_CONFIG)]);
    let shard_break = temp.join("break");
    let output = run_mmcfe(&break_pkg, &shard_break, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&output), 17, "{}", text(&output, false));
    assert!(!shard_break.join("0002-mmcfe.db").exists());
    assert!(!shard_break.join("0002-run.mcs").exists());

    let kmc = tuned_package(&temp, 1, 0, 0, None);
    let shard_kmc = temp.join("kmc");
    let output = run(&[
        "--db",
        kmc.to_str().expect("utf8"),
        "--job",
        "1",
        "--io",
        shard_kmc.to_str().expect("utf8"),
        "--extension",
        "builtin:mmcfe",
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&output), 17, "{}", text(&output, false));
    assert!(!shard_kmc.join("0001-mmcfe.db").exists());
    assert!(!shard_kmc.join("0001-run.mcs").exists());
    assert!(!shard_kmc.join("0001-prerun.mcs").exists());
}

#[test]
fn mmcfe_context_init_or_engine_construction_failure_creates_no_db_run_row() {
    let temp = TempDir::new("mmcfe-pre-engine");
    let package = fast_package(&temp, 100);
    for (key, shard_name) in [
        ("MOCASSIN_SIM_TEST_MMC_FAIL_CONTEXT", "ctx"),
        ("MOCASSIN_SIM_TEST_MMC_FAIL_ENGINE", "eng"),
    ] {
        let shard = temp.join(shard_name);
        let output = run_mmcfe_env(&package, &shard, Some(FAST_CONFIG), key, "1");
        assert_eq!(exit_code(&output), 13, "{key}: {}", text(&output, false));
        assert!(!shard.join("0002-mmcfe.db").exists(), "{key}");
        assert!(!shard.join("0002-run.mcs").exists(), "{key}");
    }
}

#[test]
fn mmcfe_fresh_row_inserted_after_engine_construction_and_resume_reopens_it() {
    let temp = TempDir::new("mmcfe-resume-row");
    let package = mmc_package(&temp, 100, 0, None, None, &[("mmcfe", RESUME_CONFIG)]);
    rewrite_mmc_min_success_rate(&package, Some(1e12));
    let shard = temp.join("shard");
    let first = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&first), 14, "{}", text(&first, false));
    let run_id: i64 = open_db(&shard)
        .query_row("SELECT run_id FROM mmcfe_runs", [], |row| row.get(0))
        .expect("run_id");
    let status: String = open_db(&shard)
        .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
        .expect("status");
    assert_eq!(status, "failed");
    let resume_count: i64 = open_db(&shard)
        .query_row(
            "SELECT COUNT(*) FROM mmcfe_resume WHERE run_id = ?1",
            [run_id],
            |row| row.get(0),
        )
        .expect("resume");
    assert_eq!(resume_count, 1);

    rewrite_mmc_min_success_rate(&package, None);
    let second = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&second), 0, "{}", text(&second, false));
    let connection = open_db(&shard);
    let runs: Vec<i64> = {
        let mut statement = connection
            .prepare("SELECT run_id FROM mmcfe_runs ORDER BY run_id")
            .expect("prepare");
        statement
            .query_map([], |row| row.get(0))
            .expect("query")
            .collect::<Result<_, _>>()
            .expect("collect")
    };
    assert_eq!(runs, vec![run_id]);
    let (status, completed, error): (String, Option<String>, Option<String>) = connection
        .query_row(
            "SELECT status, completed_utc, error_message FROM mmcfe_runs WHERE run_id = ?1",
            [run_id],
            |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?)),
        )
        .expect("run row");
    assert_eq!(status, "completed");
    assert!(completed.is_some());
    assert!(error.is_none());
}

#[test]
fn mmcfe_resume_continues_mid_schedule_and_mid_alpha_without_duplicate_rows() {
    let temp = TempDir::new("mmcfe-resume-mid");
    let package = mmc_package(&temp, 100, 0, None, None, &[("mmcfe", RESUME_CONFIG)]);
    rewrite_mmc_min_success_rate(&package, Some(1e12));
    let shard = temp.join("shard");
    let first = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&first), 14, "{}", text(&first, false));
    let state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(state.metadata.abort_reason, "rateLimit");
    let partial_rows: i64 = open_db(&shard)
        .query_row("SELECT COUNT(*) FROM mmcfe_alpha", [], |row| row.get(0))
        .expect("alpha");
    assert_eq!(partial_rows, 1);
    let partial_cycles: i64 = open_db(&shard)
        .query_row(
            "SELECT cycles FROM mmcfe_alpha WHERE alpha_index = 0",
            [],
            |row| row.get(0),
        )
        .expect("cycles");
    assert!(partial_cycles > 0 && partial_cycles < 200);

    rewrite_mmc_min_success_rate(&package, None);
    let second = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&second), 0, "{}", text(&second, false));
    let connection = open_db(&shard);
    let (runs, alphas, resumes) = count_rows(&connection);
    assert_eq!((runs, alphas, resumes), (1, 2, 1));
    let cycles: Vec<i64> = {
        let mut statement = connection
            .prepare("SELECT cycles FROM mmcfe_alpha ORDER BY alpha_index")
            .expect("prepare");
        statement
            .query_map([], |row| row.get(0))
            .expect("query")
            .collect::<Result<_, _>>()
            .expect("collect")
    };
    assert_eq!(cycles, vec![200, 200]);
    let status: String = connection
        .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
        .expect("status");
    assert_eq!(status, "completed");
}

#[test]
fn mmcfe_resumed_cancelled_run_with_mcs_at_or_above_target_completes_schedule_not_18() {
    let temp = TempDir::new("mmcfe-above-target");
    let package = mmc_package(&temp, 1, 0, None, None, &[("mmcfe", ABOVE_TARGET_CONFIG)]);
    let shard = temp.join("shard");
    // Stop mid-schedule; the job target is 100 MCS while the schedule continues far beyond it.
    let first = run_mmcfe_env(
        &package,
        &shard,
        None,
        "MOCASSIN_SIM_TEST_MMCFE_FAIL_CYCLE",
        "300",
    );
    assert_eq!(exit_code(&first), 17, "{}", text(&first, false));
    let state_path = shard.join("0002-run.mcs");
    let mut state = StateReader::new().read_path(&state_path).expect("state");
    assert_eq!(state.metadata.abort_reason, "error");
    assert!(
        state.metadata.mcs_count >= 100,
        "mcs={}",
        state.metadata.mcs_count
    );
    // Represent the same checkpoint as a cancelled run (Run phase with mcs >= target).
    state.metadata.abort_reason = "cancelled".to_owned();
    StateWriter::new()
        .write_path(&state, &state_path)
        .expect("write cancelled");
    open_db(&shard)
        .execute(
            "UPDATE mmcfe_runs SET status = 'cancelled', error_message = NULL WHERE run_id = 1",
            [],
        )
        .expect("mark cancelled");
    let second = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&second), 0, "{}", text(&second, false));
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 0);
    assert_eq!(summary["abortReason"], "completed");
    let status: String = open_db(&shard)
        .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
        .expect("status");
    assert_eq!(status, "completed");
    let (_, alphas, _) = count_rows(&open_db(&shard));
    assert_eq!(alphas, 2);
}

#[test]
fn mmcfe_completed_rerun_exits_18_and_requires_matching_completed_db_at_or_below_target() {
    let temp = TempDir::new("mmcfe-completed");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let first = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&first), 0, "{}", text(&first, false));
    let state_bytes = fs::read(shard.join("0002-run.mcs")).expect("state");
    let state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert!(state.metadata.mcs_count < 2400);
    let db_bytes = fs::read(shard.join("0002-mmcfe.db")).expect("db");
    // Clear logs to verify a completed rerun does not run extension hooks.
    let _ = fs::remove_file(shard.join("0002-stderr.log"));
    let second = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&second), 18, "{}", text(&second, false));
    assert_eq!(summary(&shard)["exitCode"], 18);
    assert_eq!(
        fs::read(shard.join("0002-run.mcs")).expect("state"),
        state_bytes
    );
    assert_eq!(fs::read(shard.join("0002-mmcfe.db")).expect("db"), db_bytes);
    let stderr = fs::read_to_string(shard.join("0002-stderr.log")).unwrap_or_default();
    assert!(!stderr.contains("MMCFE schedule"), "{stderr}");
    assert!(!stderr.contains("MMCFE finalized"), "{stderr}");

    // Completed state below target without a matching completed DB fails 12.
    let broken_shard = temp.join("broken");
    fs::create_dir(&broken_shard).expect("broken shard");
    fs::copy(
        shard.join("0002-run.mcs"),
        broken_shard.join("0002-run.mcs"),
    )
    .expect("copy state");
    let without_db = run_mmcfe(&package, &broken_shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&without_db), 12, "{}", text(&without_db, false));
    assert!(!broken_shard.join("0002-mmcfe.db").exists());

    // Completed state with a non-completed DB run row also fails 12 before modification.
    let mismatch = temp.join("mismatch");
    fs::create_dir(&mismatch).expect("mismatch shard");
    fs::copy(shard.join("0002-run.mcs"), mismatch.join("0002-run.mcs")).expect("copy state");
    fs::copy(shard.join("0002-mmcfe.db"), mismatch.join("0002-mmcfe.db")).expect("copy db");
    let connection = open_db(&mismatch);
    connection
        .execute(
            "UPDATE mmcfe_runs SET status = 'failed', completed_utc = NULL, error_message = 'x'",
            [],
        )
        .expect("downgrade");
    connection
        .execute("DELETE FROM mmcfe_alpha WHERE alpha_index = 1", [])
        .expect("delete alpha");
    drop(connection);
    let before = fs::read(mismatch.join("0002-mmcfe.db")).expect("db");
    let rejected = run_mmcfe(&package, &mismatch, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&rejected), 12, "{}", text(&rejected, false));
    assert_eq!(
        fs::read(mismatch.join("0002-mmcfe.db")).expect("db"),
        before
    );
}

#[test]
fn mmcfe_missing_pair_or_schedule_mismatch_exits_12() {
    let temp = TempDir::new("mmcfe-mismatch");
    let package = mmc_package(&temp, 100, 0, None, None, &[("mmcfe", RESUME_CONFIG)]);
    rewrite_mmc_min_success_rate(&package, Some(1e12));
    let shard = temp.join("shard");
    let first = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&first), 14, "{}", text(&first, false));
    // Existing DB run row without .mcs is rejected 12 before modification.
    let no_state = temp.join("no-state");
    fs::create_dir(&no_state).expect("no-state");
    fs::copy(shard.join("0002-mmcfe.db"), no_state.join("0002-mmcfe.db")).expect("db");
    let before = fs::read(no_state.join("0002-mmcfe.db")).expect("db");
    let output = run_mmcfe(&package, &no_state, None, &[]);
    assert_eq!(exit_code(&output), 12, "{}", text(&output, false));
    assert_eq!(
        fs::read(no_state.join("0002-mmcfe.db")).expect("db"),
        before
    );

    // Changing the effective schedule config disagrees with the stored DB row.
    let different = r#"{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":100,"histogramSize":4,"histogramRange":10.0}"#;
    let output = run_mmcfe(&package, &shard, Some(different), &[]);
    assert_eq!(exit_code(&output), 12, "{}", text(&output, false));

    // A .mcs Run state without any DB run row is rejected 12.
    let state_only = temp.join("state-only");
    fs::create_dir(&state_only).expect("state-only");
    fs::copy(shard.join("0002-run.mcs"), state_only.join("0002-run.mcs")).expect("state");
    let output = run_mmcfe(&package, &state_only, Some(RESUME_CONFIG), &[]);
    assert_eq!(exit_code(&output), 12, "{}", text(&output, false));
    assert!(!state_only.join("0002-mmcfe.db").exists());
}

#[test]
fn mmcfe_no_state_fresh_logs_without_resume_and_rejects_existing_db_run() {
    let temp = TempDir::new("mmcfe-no-state");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &["--no-state"]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(!shard.join("0002-run.mcs").exists());
    let summary = summary(&shard);
    assert!(summary["state"]["run"].is_null());
    let connection = open_db(&shard);
    let (runs, alphas, resumes) = count_rows(&connection);
    assert_eq!((runs, alphas, resumes), (1, 2, 0));
    let status: String = connection
        .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
        .expect("status");
    assert_eq!(status, "completed");
    drop(connection);
    let before = fs::read(shard.join("0002-mmcfe.db")).expect("db");
    let rejected = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &["--no-state"]);
    assert_eq!(exit_code(&rejected), 12, "{}", text(&rejected, false));
    assert_eq!(fs::read(shard.join("0002-mmcfe.db")).expect("db"), before);
    assert!(!shard.join("0002-run.mcs").exists());
}

#[test]
fn mmcfe_no_state_writes_alpha_rows_and_completed_status_without_resume() {
    let temp = TempDir::new("mmcfe-no-state-rows");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &["--no-state"]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let connection = open_db(&shard);
    let (runs, alphas, resumes) = count_rows(&connection);
    assert_eq!((runs, alphas, resumes), (1, 2, 0));
    let (status, error): (String, Option<String>) = connection
        .query_row("SELECT status, error_message FROM mmcfe_runs", [], |row| {
            Ok((row.get(0)?, row.get(1)?))
        })
        .expect("row");
    assert_eq!(status, "completed");
    assert!(error.is_none());
    let cycles: Vec<i64> = {
        let mut statement = connection
            .prepare("SELECT cycles FROM mmcfe_alpha ORDER BY alpha_index")
            .expect("prepare");
        statement
            .query_map([], |row| row.get(0))
            .expect("query")
            .collect::<Result<_, _>>()
            .expect("collect")
    };
    assert_eq!(cycles, vec![2, 2]);
}

#[test]
fn mmcfe_no_state_ignores_existing_completed_mc_and_rejects_existing_db_run() {
    let temp = TempDir::new("mmcfe-no-state-mcs");
    let package = fast_package(&temp, 1);
    let shard = temp.join("shard");
    let plain = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        shard.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(exit_code(&plain), 0, "{}", text(&plain, false));
    let state_bytes = fs::read(shard.join("0002-run.mcs")).expect("state");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &["--no-state"]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert_eq!(
        fs::read(shard.join("0002-run.mcs")).expect("state"),
        state_bytes
    );
    assert_eq!(count_rows(&open_db(&shard)), (1, 2, 0));
    let before = fs::read(shard.join("0002-mmcfe.db")).expect("db");
    let rejected = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &["--no-state"]);
    assert_eq!(exit_code(&rejected), 12, "{}", text(&rejected, false));
    assert_eq!(fs::read(shard.join("0002-mmcfe.db")).expect("db"), before);
}

#[test]
fn mmcfe_authored_no_saving_skips_mcs_write_and_resume_update_while_logging() {
    let temp = TempDir::new("mmcfe-no-saving");
    let package = mmc_package(&temp, 100, 0, None, None, &[("mmcfe", RESUME_CONFIG)]);
    rewrite_mmc_min_success_rate(&package, Some(1e12));
    let shard = temp.join("shard");
    let first = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&first), 14, "{}", text(&first, false));
    let state_bytes = fs::read(shard.join("0002-run.mcs")).expect("state");
    let resume_bytes: Vec<u8> = open_db(&shard)
        .query_row(
            "SELECT state FROM mmcfe_resume WHERE run_id = 1",
            [],
            |row| row.get(0),
        )
        .expect("resume");
    let resume_count: i64 = open_db(&shard)
        .query_row("SELECT COUNT(*) FROM mmcfe_resume", [], |row| row.get(0))
        .expect("resume count");
    assert_eq!(resume_count, 1);

    rewrite_mmc_min_success_rate(&package, None);
    rewrite_mmc_flags(&package, 0x89);
    let second = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&second), 0, "{}", text(&second, false));
    assert_eq!(
        fs::read(shard.join("0002-run.mcs")).expect("state"),
        state_bytes
    );
    let connection = open_db(&shard);
    let (runs, alphas, resumes) = count_rows(&connection);
    assert_eq!((runs, alphas, resumes), (1, 2, 1));
    let after_resume: Vec<u8> = connection
        .query_row(
            "SELECT state FROM mmcfe_resume WHERE run_id = 1",
            [],
            |row| row.get(0),
        )
        .expect("resume");
    assert_eq!(after_resume, resume_bytes);
    let status: String = connection
        .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
        .expect("status");
    assert_eq!(status, "completed");
    let summary = summary(&shard);
    assert_eq!(summary["state"]["run"], "0002-run.mcs");
    let stderr = fs::read_to_string(shard.join("0002-stderr.log")).expect("stderr");
    assert!(stderr.contains("MMCFE"), "{stderr}");
}

#[test]
fn mmcfe_authored_no_saving_writes_alpha_rows_and_completed_status_without_resume_update() {
    let temp = TempDir::new("mmcfe-no-saving-fresh");
    let package = mmc_package(&temp, 100, 0, None, None, &[("mmcfe", FAST_CONFIG)]);
    rewrite_mmc_flags(&package, 0x89);
    let shard = temp.join("shard");
    let output = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    assert!(!shard.join("0002-run.mcs").exists());
    let connection = open_db(&shard);
    let (runs, alphas, resumes) = count_rows(&connection);
    assert_eq!((runs, alphas, resumes), (1, 2, 0));
    let status: String = connection
        .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
        .expect("status");
    assert_eq!(status, "completed");
}

#[test]
fn mmcfe_authored_no_saving_existing_db_without_state_fails_12() {
    let temp = TempDir::new("mmcfe-no-saving-fail");
    let package = mmc_package(&temp, 100, 0, None, None, &[("mmcfe", FAST_CONFIG)]);
    rewrite_mmc_flags(&package, 0x89);
    let shard = temp.join("shard");
    let first = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&first), 0, "{}", text(&first, false));
    assert!(!shard.join("0002-run.mcs").exists());
    let before = fs::read(shard.join("0002-mmcfe.db")).expect("db");
    // Stateful rerun: DB has a run row but there is no .mcs pair.
    rewrite_mmc_flags(&package, 0x88);
    let second = run_mmcfe(&package, &shard, None, &[]);
    assert_eq!(exit_code(&second), 12, "{}", text(&second, false));
    assert_eq!(fs::read(shard.join("0002-mmcfe.db")).expect("db"), before);
}

#[test]
fn mmcfe_no_state_and_no_saving_failure_marks_failed_status() {
    let temp = TempDir::new("mmcfe-no-state-fail");
    let package = mmc_package(&temp, 100, 0, None, None, &[("mmcfe", RESUME_CONFIG)]);
    rewrite_mmc_flags(&package, 0x89);
    let shard = temp.join("shard");
    let output = run_mmcfe_env(
        &package,
        &shard,
        None,
        "MOCASSIN_SIM_TEST_MMCFE_FAIL_CYCLE",
        "1",
    );
    assert_eq!(exit_code(&output), 17, "{}", text(&output, false));
    assert!(!shard.join("0002-run.mcs").exists());
    let connection = open_db(&shard);
    let (status, error): (String, Option<String>) = connection
        .query_row("SELECT status, error_message FROM mmcfe_runs", [], |row| {
            Ok((row.get(0)?, row.get(1)?))
        })
        .expect("row");
    assert_eq!(status, "failed");
    assert!(
        error
            .as_deref()
            .is_some_and(|message| message.contains("injected"))
    );
    let resumes: i64 = connection
        .query_row("SELECT COUNT(*) FROM mmcfe_resume", [], |row| row.get(0))
        .expect("resumes");
    assert_eq!(resumes, 0);
}

#[test]
fn mmcfe_runtime_failure_exits_17_saves_error_state_marks_db_failed_and_sanitizes_error() {
    let temp = TempDir::new("mmcfe-runtime-fail");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let output = run_mmcfe_env(
        &package,
        &shard,
        Some(FAST_CONFIG),
        "MOCASSIN_SIM_TEST_MMCFE_FAIL_CYCLE",
        "1",
    );
    assert_eq!(exit_code(&output), 17, "{}", text(&output, false));
    let state = StateReader::new()
        .read_path(&shard.join("0002-run.mcs"))
        .expect("state");
    assert_eq!(state.metadata.abort_reason, "error");
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 17);
    assert_eq!(summary["abortReason"], "error");
    let error = summary["error"].as_str().expect("error");
    assert!(error.contains("mmcfe"), "{error}");
    assert!(
        !error.contains(temp.path().to_str().expect("utf8")),
        "{error}"
    );
    let connection = open_db(&shard);
    let (status, message): (String, Option<String>) = connection
        .query_row("SELECT status, error_message FROM mmcfe_runs", [], |row| {
            Ok((row.get(0)?, row.get(1)?))
        })
        .expect("row");
    assert_eq!(status, "failed");
    assert!(
        message
            .as_deref()
            .is_some_and(|message| message.contains("injected")
                && !message.contains(temp.path().to_str().expect("utf8")))
    );
    let stderr = fs::read_to_string(shard.join("0002-stderr.log")).expect("stderr");
    assert!(stderr.contains("MMC extension error"), "{stderr}");
}

#[test]
fn mmcfe_db_corrupt_schema_version_rows_or_hash_exit_12_without_side_effects() {
    let temp = TempDir::new("mmcfe-db-corrupt");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let first = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&first), 0, "{}", text(&first, false));
    let state_bytes = fs::read(shard.join("0002-run.mcs")).expect("state");
    let db_path = shard.join("0002-mmcfe.db");
    let original = fs::read(&db_path).expect("db");

    // Future schema version.
    {
        let connection = open_db(&shard);
        connection
            .execute(
                "UPDATE schema_info SET value = '2' WHERE key = 'format_version'",
                [],
            )
            .expect("version");
    }
    let mutated = fs::read(&db_path).expect("db");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&output), 12, "{}", text(&output, false));
    assert_eq!(fs::read(&db_path).expect("db"), mutated);
    assert_eq!(
        fs::read(shard.join("0002-run.mcs")).expect("state"),
        state_bytes
    );
    // Restore.
    fs::write(&db_path, &original).expect("restore");

    // Bad resume hash.
    open_db(&shard)
        .execute(
            "UPDATE mmcfe_resume SET state_sha256 = ?1",
            ["0".repeat(64)],
        )
        .expect("hash");
    let mutated = fs::read(&db_path).expect("db");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&output), 12, "{}", text(&output, false));
    assert_eq!(fs::read(&db_path).expect("db"), mutated);
    fs::write(&db_path, &original).expect("restore2");

    // Invalid status row (bypass CHECK for the test).
    let connection = open_db(&shard);
    connection
        .execute_batch(
            "PRAGMA ignore_check_constraints = ON; UPDATE mmcfe_runs SET status = 'bogus';",
        )
        .expect("status");
    drop(connection);
    let mutated = fs::read(&db_path).expect("db");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&output), 12, "{}", text(&output, false));
    assert_eq!(fs::read(&db_path).expect("db"), mutated);
    fs::write(&db_path, &original).expect("restore3");

    // Corrupt SQLite bytes.
    fs::write(&db_path, b"not a database").expect("corrupt db");
    let corrupt = fs::read(&db_path).expect("corrupt");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&output), 12, "{}", text(&output, false));
    assert_eq!(fs::read(&db_path).expect("corrupt"), corrupt);
    assert_eq!(
        fs::read(shard.join("0002-run.mcs")).expect("state"),
        state_bytes
    );
}

#[test]
fn mmcfe_db_symlink_or_io_lock_failure_exits_16_without_side_effects() {
    #[cfg(unix)]
    {
        use std::os::unix::fs::symlink;
        let temp = TempDir::new("mmcfe-db-symlink");
        let package = fast_package(&temp, 100);
        let shard = temp.join("shard");
        fs::create_dir_all(&shard).expect("shard");
        let target = temp.join("target");
        fs::write(&target, b"untouched").expect("target");
        symlink(&target, shard.join("0002-mmcfe.db")).expect("symlink");
        let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
        assert_eq!(exit_code(&output), 16, "{}", text(&output, false));
        assert_eq!(fs::read(&target).expect("target"), b"untouched");
        assert!(!shard.join("0002-run.mcs").exists());

        let temp = TempDir::new("mmcfe-db-dir");
        let package = fast_package(&temp, 100);
        let shard = temp.join("shard");
        fs::create_dir_all(shard.join("0002-mmcfe.db")).expect("db dir");
        let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
        assert_eq!(exit_code(&output), 16, "{}", text(&output, false));
        assert!(!shard.join("0002-run.mcs").exists());
    }
}

#[test]
fn mmcfe_same_seed_produces_identical_alpha_rows_and_log_dos() {
    let temp = TempDir::new("mmcfe-determinism");
    let package = fast_package(&temp, 100);
    let first_shard = temp.join("first");
    let second_shard = temp.join("second");
    for shard in [&first_shard, &second_shard] {
        let output = run_mmcfe(&package, shard, Some(FAST_CONFIG), &[]);
        assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    }
    let read_rows = |shard: &Path| -> Vec<AlphaRowTuple> {
        let connection = open_db(shard);
        let mut statement = connection
            .prepare("SELECT alpha_index, cycles, accepted, energy_min_ev, energy_max_ev, bin_count, histogram, log_dos, underflow, overflow FROM mmcfe_alpha ORDER BY alpha_index")
            .expect("prepare");
        statement
            .query_map([], |row| {
                Ok((
                    row.get(0)?,
                    row.get(1)?,
                    row.get(2)?,
                    row.get(3)?,
                    row.get(4)?,
                    row.get(5)?,
                    row.get(6)?,
                    row.get(7)?,
                    row.get(8)?,
                    row.get(9)?,
                ))
            })
            .expect("query")
            .collect::<Result<Vec<_>, _>>()
            .expect("collect")
    };
    assert_eq!(read_rows(&first_shard), read_rows(&second_shard));
    assert_eq!(
        summary(&first_shard)["counters"],
        summary(&second_shard)["counters"]
    );
}

#[test]
fn mmcfe_logs_contain_alpha_phase_progress_and_eta() {
    let temp = TempDir::new("mmcfe-logs");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let stderr = fs::read_to_string(shard.join("0002-stderr.log")).expect("stderr");
    assert!(stderr.contains("MMCFE"), "{stderr}");
    assert!(stderr.contains("alphaIndex="), "{stderr}");
    assert!(stderr.contains("phase="), "{stderr}");
    assert!(stderr.contains("etaS="), "{stderr}");
    assert!(stderr.contains("MMCFE finalized"), "{stderr}");
    assert!(stderr.contains("mmcfe"), "{stderr}");
}

#[test]
fn mmcfe_writes_nothing_outside_shard_no_legacy_mmcfelog_and_leftover_temp_cleanup() {
    let temp = TempDir::new("mmcfe-files");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let root_before: Vec<String> = fs::read_dir(temp.path())
        .expect("root")
        .filter_map(|entry| entry.ok())
        .map(|entry| entry.file_name().to_string_lossy().into_owned())
        .collect();
    let output = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let root_after: Vec<String> = fs::read_dir(temp.path())
        .expect("root")
        .filter_map(|entry| entry.ok())
        .map(|entry| entry.file_name().to_string_lossy().into_owned())
        .collect();
    let mut expected = root_before.clone();
    expected.push("shard".to_owned());
    let mut sorted_after = root_after.clone();
    let mut sorted_expected = expected.clone();
    sorted_after.sort();
    sorted_expected.sort();
    assert_eq!(sorted_after, sorted_expected);
    let mut entries: Vec<String> = fs::read_dir(&shard)
        .expect("shard")
        .filter_map(|entry| entry.ok())
        .map(|entry| entry.file_name().to_string_lossy().into_owned())
        .collect();
    entries.sort();
    for name in &entries {
        assert!(name.starts_with("0002-"), "unexpected file {name}");
        assert!(!name.contains(".tmp"), "leftover temp {name}");
        assert_ne!(name, "mmcfelog.db");
    }
    for required in [
        "0002-mmcfe.db",
        "0002-run.mcs",
        "0002-solver.json",
        "0002-stdout.log",
        "0002-stderr.log",
    ] {
        assert!(
            entries.iter().any(|name| name == required),
            "missing {required}"
        );
    }
    assert!(!shard.join("mmcfelog.db").exists());
    assert!(!shard.join("0002-mmcfe.db-wal").exists());
    assert!(!shard.join("0002-mmcfe.db-shm").exists());
}

#[test]
fn mmcfe_no_state_direct_alpha_and_terminal_commit_failures_exit_16() {
    let temp = TempDir::new("mmcfe-direct-commit-fail");
    let package = fast_package(&temp, 100);
    for key in [
        "MOCASSIN_SIM_TEST_MMCFE_FAIL_ALPHA_COMMIT",
        "MOCASSIN_SIM_TEST_MMCFE_FAIL_TERMINAL_COMMIT",
    ] {
        let shard = temp.join(key);
        let shard_text = shard.to_str().expect("utf8");
        let args = vec![
            "--db",
            package.to_str().expect("utf8"),
            "--job",
            "2",
            "--io",
            shard_text,
            "--extension",
            "builtin:mmcfe",
            "--extension-config",
            r#"{"mmcfe":{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":2,"histogramSize":4,"histogramRange":10.0}}"#,
            "--no-state",
            "--log-level",
            "error",
        ];
        let output = command()
            .args(&args)
            .env(key, "1")
            .output()
            .expect("run mocassin-sim");
        assert_eq!(exit_code(&output), 16, "{key}: {}", text(&output, false));
        assert!(!shard.join("0002-run.mcs").exists(), "{key}");
        assert_eq!(summary(&shard)["exitCode"], 16, "{key}");
        assert!(shard.join("0002-mmcfe.db").is_file(), "{key}");
        let stdout = fs::read_to_string(shard.join("0002-stdout.log")).expect("stdout dump");
        assert!(stdout.contains("<STATISTICS_DUMP>"), "{key}: {stdout}");
        assert!(
            stdout
                .lines()
                .any(|line| line.starts_with("Abort => Exit code") && line.ends_with(": 16")),
            "{key}: {stdout}"
        );
        assert!(stdout.contains("Final => Summary"), "{key}: {stdout}");
        assert!(stdout.contains("ERR_CODE=16"), "{key}: {stdout}");
        assert!(stdout.contains("ABORT_REASON=error"), "{key}: {stdout}");
        assert!(stdout.contains("STATE_RUN=null"), "{key}: {stdout}");
    }
}

#[test]
fn mmcfe_extension_error_retains_17_when_db_checkpoint_or_error_commit_fails() {
    let temp = TempDir::new("mmcfe-17-retention");
    let package = fast_package(&temp, 100);
    // Stateful path: the error state write succeeds but its DB checkpoint fails.
    let stateful_shard = temp.join("stateful");
    let output = command()
        .args([
            "--db",
            package.to_str().expect("utf8"),
            "--job",
            "2",
            "--io",
            stateful_shard.to_str().expect("utf8"),
            "--extension",
            "builtin:mmcfe",
            "--extension-config",
            r#"{"mmcfe":{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":2,"histogramSize":4,"histogramRange":10.0}}"#,
            "--log-level",
            "info",
        ])
        .env("MOCASSIN_SIM_TEST_MMCFE_FAIL_CYCLE", "1")
        .env("MOCASSIN_SIM_TEST_MMCFE_FAIL_CHECKPOINT", "1")
        .output()
        .expect("run");
    assert_eq!(exit_code(&output), 17, "{}", text(&output, false));
    let state = StateReader::new()
        .read_path(&stateful_shard.join("0002-run.mcs"))
        .expect("error state");
    assert_eq!(state.metadata.abort_reason, "error");
    let summary_stateful = summary(&stateful_shard);
    assert_eq!(summary_stateful["exitCode"], 17);
    let status: String = open_db(&stateful_shard)
        .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
        .expect("status");
    assert_eq!(status, "failed");

    // No-.mcs path: the direct error status commit also fails; primary 17 is retained.
    let direct_shard = temp.join("direct");
    let output = command()
        .args([
            "--db",
            package.to_str().expect("utf8"),
            "--job",
            "2",
            "--io",
            direct_shard.to_str().expect("utf8"),
            "--extension",
            "builtin:mmcfe",
            "--extension-config",
            r#"{"mmcfe":{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":2,"histogramSize":4,"histogramRange":10.0}}"#,
            "--no-state",
            "--log-level",
            "info",
        ])
        .env("MOCASSIN_SIM_TEST_MMCFE_FAIL_CYCLE", "1")
        .env("MOCASSIN_SIM_TEST_MMCFE_FAIL_ERROR_COMMIT", "1")
        .output()
        .expect("run");
    assert_eq!(exit_code(&output), 17, "{}", text(&output, false));
    assert_eq!(summary(&direct_shard)["exitCode"], 17);
    assert!(!direct_shard.join("0002-run.mcs").exists());
    let status: String = open_db(&direct_shard)
        .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
        .expect("status");
    assert_eq!(status, "running");
}

#[test]
fn mmcfe_final_boundary_resume_preflight_rejects_non_completed_state_with_12() {
    let temp = TempDir::new("mmcfe-final-boundary");
    let package = fast_package(&temp, 100);
    let shard = temp.join("shard");
    let first = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&first), 0, "{}", text(&first, false));

    // Convert the completed pair into a non-completed Run state whose resume payload is still at the
    // final alpha boundary.
    let state_path = shard.join("0002-run.mcs");
    let mut state = StateReader::new().read_path(&state_path).expect("state");
    assert_eq!(state.metadata.abort_reason, "completed");
    state.metadata.abort_reason = "cancelled".to_owned();
    StateWriter::new()
        .write_path(&state, &state_path)
        .expect("write cancelled state");
    open_db(&shard)
        .execute(
            "UPDATE mmcfe_runs SET status = 'cancelled', error_message = NULL WHERE run_id = 1",
            [],
        )
        .expect("mark cancelled");
    let state_before = fs::read(&state_path).expect("state");
    let db_before = fs::read(shard.join("0002-mmcfe.db")).expect("db");

    let rejected = run_mmcfe(&package, &shard, Some(FAST_CONFIG), &[]);
    assert_eq!(exit_code(&rejected), 12, "{}", text(&rejected, false));
    let summary = summary(&shard);
    assert_eq!(summary["exitCode"], 12);
    assert!(
        summary["error"]
            .as_str()
            .is_some_and(|error| error.contains("final alpha boundary")),
        "{summary}"
    );
    assert_eq!(fs::read(&state_path).expect("state"), state_before);
    assert_eq!(
        fs::read(shard.join("0002-mmcfe.db")).expect("db"),
        db_before
    );
}

#[test]
fn mmcfe_log_mean_matches_post_cycle_center_and_progress_includes_log_relax_cycles() {
    let temp = TempDir::new("mmcfe-log-arithmetic");
    let package = mmc_package(&temp, 1, 0, None, None, &[("mmcfe", LOG_CONFIG)]);
    let shard = temp.join("shard");
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        "2",
        "--io",
        shard.to_str().expect("utf8"),
        "--extension",
        "builtin:mmcfe",
        "--log-level",
        "debug",
    ]);
    assert_eq!(exit_code(&output), 0, "{}", text(&output, false));
    let stderr = fs::read_to_string(shard.join("0002-stderr.log")).expect("stderr");
    let field = |line: &str, key: &str| -> f64 {
        let prefix = format!("{key}=");
        line.split_whitespace()
            .find_map(|token| token.strip_prefix(&prefix))
            .unwrap_or_else(|| panic!("missing {key} in {line}"))
            .parse::<f64>()
            .unwrap_or_else(|error| panic!("bad {key} in {line}: {error}"))
    };
    let prepared = stderr
        .lines()
        .find(|line| line.contains("MMCFE histogram prepared"))
        .unwrap_or_else(|| panic!("missing histogram prepared log:\n{stderr}"));
    let mean = field(prepared, "meanEv");
    let center = field(prepared, "centerEv");
    let min = field(prepared, "minEv");
    let max = field(prepared, "maxEv");
    assert!((mean.round() - center).abs() < 1.0e-6, "{prepared}");
    assert!((min - (center - 2.0)).abs() < 1.0e-5, "{prepared}");
    assert!((max - (center + 2.0)).abs() < 1.0e-5, "{prepared}");
    assert!(prepared.contains("completed=1 total=6"), "{prepared}");

    let log_block = stderr
        .lines()
        .find(|line| {
            line.contains("MMCFE block")
                && line.contains("phase=log")
                && line.contains("phaseCycles=1")
        })
        .unwrap_or_else(|| panic!("missing log-phase block log:\n{stderr}"));
    assert!(log_block.contains("completed=2 total=6"), "{log_block}");
    let alpha_done = stderr
        .lines()
        .find(|line| line.contains("MMCFE alpha complete") && line.contains("alphaIndex=0"))
        .unwrap_or_else(|| panic!("missing alpha complete log:\n{stderr}"));
    assert!(alpha_done.contains("completed=3 total=6"), "{alpha_done}");
}
