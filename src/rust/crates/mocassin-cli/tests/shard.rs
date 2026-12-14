// SPDX-License-Identifier: MIT

//! CLI shard-boundary and width process tests.

mod support;

use support::{TempDir, rekey_package, run};

fn run_job(job: u32, package: &std::path::Path, root: &std::path::Path) {
    let output = run(&[
        "--db",
        package.to_str().expect("utf8"),
        "--job",
        &job.to_string(),
        "--io-root",
        root.to_str().expect("utf8"),
        "--log-level",
        "error",
    ]);
    assert_eq!(
        output.status.code(),
        Some(0),
        "{}",
        String::from_utf8_lossy(&output.stderr)
    );
}

#[test]
fn job_999_lands_in_0000_0999() {
    let temp = TempDir::new("shard-999");
    let package = rekey_package(&temp, 999, 999);
    let root = temp.join("jobs");
    run_job(999, &package, &root);
    assert!(root.join("0000-0999").join("0999-run.mcs").is_file());
    assert!(root.join("0000-0999").join("0999-solver.json").is_file());
}

#[test]
fn job_1000_lands_in_1000_1999() {
    let temp = TempDir::new("shard-1000");
    let package = rekey_package(&temp, 1000, 1000);
    let root = temp.join("jobs");
    run_job(1000, &package, &root);
    assert!(root.join("1000-1999").join("1000-run.mcs").is_file());
    assert!(root.join("1000-1999").join("1000-solver.json").is_file());
}

#[test]
fn job_1001_stays_in_1000_1999() {
    let temp = TempDir::new("shard-1001");
    let package = rekey_package(&temp, 1001, 1001);
    let root = temp.join("jobs");
    run_job(1001, &package, &root);
    assert!(root.join("1000-1999").join("1001-run.mcs").is_file());
    assert!(root.join("1000-1999").join("1001-solver.json").is_file());
}

#[test]
fn sparse_job_1500_uses_1000_1999() {
    let temp = TempDir::new("shard-1500");
    let package = rekey_package(&temp, 1500, 1500);
    let root = temp.join("jobs");
    run_job(1500, &package, &root);
    assert!(root.join("1000-1999").join("1500-run.mcs").is_file());
    assert!(!root.join("1500-2499").exists());
}

#[test]
fn five_digit_package_widens_names_uniformly() {
    let temp = TempDir::new("shard-width");
    let package = rekey_package(&temp, 999, 10_000);
    let root = temp.join("jobs");
    run_job(999, &package, &root);
    assert!(root.join("00000-00999").join("00999-run.mcs").is_file());
    assert!(root.join("00000-00999").join("00999-solver.json").is_file());
}
