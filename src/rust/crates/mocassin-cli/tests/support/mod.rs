// SPDX-License-Identifier: MIT

//! Shared helpers for the `mocassin-sim` process tests.

#![allow(dead_code)]

use std::fs;
use std::path::{Path, PathBuf};
use std::process::{Command, Output};
use std::sync::atomic::{AtomicU64, Ordering};

static COUNTER: AtomicU64 = AtomicU64::new(0);

/// A unique temporary directory that removes itself on drop.
pub struct TempDir {
    path: PathBuf,
}

impl TempDir {
    /// Creates a unique directory under the system temporary directory.
    pub fn new(label: &str) -> Self {
        let unique = COUNTER.fetch_add(1, Ordering::Relaxed);
        let path = std::env::temp_dir().join(format!(
            "mocassin-cli-test-{label}-{}-{unique}",
            std::process::id()
        ));
        fs::create_dir_all(&path).expect("create the temporary directory");
        Self { path }
    }

    /// Returns the directory path.
    pub fn path(&self) -> &Path {
        &self.path
    }

    /// Joins a name onto the directory.
    pub fn join(&self, name: &str) -> PathBuf {
        self.path.join(name)
    }
}

impl Drop for TempDir {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.path);
    }
}

/// Returns the workspace `tests/contracts/packages` directory.
pub fn packages_dir() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../../tests/contracts/packages")
}

/// Returns the `msl-v1` package path.
pub fn fixture_package() -> PathBuf {
    packages_dir().join("msl-v1/ceria-temperature-sweep.msl")
}

/// Returns the `mocassin-sim` binary path.
pub fn binary() -> &'static str {
    env!("CARGO_BIN_EXE_mocassin-sim")
}

/// Builds a clean command with the test-only environment removed.
pub fn command() -> Command {
    let mut command = Command::new(binary());
    command.env_remove("RUST_LOG");
    command.env_remove("MOCASSIN_SIM_TEST_PANIC");
    command
}

/// Runs the binary and returns its output.
pub fn run(arguments: &[&str]) -> Output {
    command()
        .args(arguments)
        .output()
        .expect("run mocassin-sim")
}

/// Copies the fixture package into a temporary directory.
pub fn copy_package(directory: &TempDir) -> PathBuf {
    let target = directory.join("copy.msl");
    fs::copy(fixture_package(), &target).expect("copy the package");
    target
}

/// Copies a named contract package into a temporary directory.
pub fn copy_named_package(directory: &TempDir, name: &str) -> PathBuf {
    let target = directory.path().join(format!("{name}.msl"));
    fs::copy(
        packages_dir().join(name).join(format!("{name}.msl")),
        &target,
    )
    .expect("copy the package");
    target
}

/// Copies the low-barrier 19A package and rewrites job 1's settings for fast tests.
pub fn tuned_package(
    directory: &TempDir,
    target_mcsp: u64,
    pre_run_mcsp: u64,
    write_out_count: u32,
    time_limit_s: Option<u64>,
) -> PathBuf {
    tuned_package_with_rate(
        directory,
        target_mcsp,
        pre_run_mcsp,
        write_out_count,
        time_limit_s,
        None,
    )
}

/// Copies the low-barrier 19A package and rewrites job 1's settings, including the minimum rate.
pub fn tuned_package_with_rate(
    directory: &TempDir,
    target_mcsp: u64,
    pre_run_mcsp: u64,
    write_out_count: u32,
    time_limit_s: Option<u64>,
    min_success_rate: Option<f64>,
) -> PathBuf {
    let path = copy_named_package(directory, "19a-cli");
    let connection = rusqlite::Connection::open(&path).expect("open the package copy");
    let compressed: Vec<u8> = connection
        .query_row("SELECT payload FROM jobs WHERE job_id = 1", [], |row| {
            row.get(0)
        })
        .expect("job payload");
    let limits = mocassin_types::ReaderLimits::default();
    let payload_bytes =
        mocassin_msl::decompress_payload("job", &compressed, limits.max_job_payload_bytes)
            .expect("decompress job");
    let mut job: mocassin_types::payload::JobPayload =
        mocassin_msl::decode_job_payload(&payload_bytes, &limits).expect("decode job");
    job.target_mcsp = target_mcsp;
    job.pre_run_mcsp = pre_run_mcsp;
    job.write_out_count = write_out_count;
    job.time_limit_s = time_limit_s;
    job.min_success_rate = min_success_rate;
    job.temperature_k = 1.0e9;
    job.flags = (job.flags & !2) | 8;

    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&job, &mut serializer).expect("encode job");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress job");
    connection
        .execute(
            "UPDATE jobs SET target_mcsp = ?1, pre_run_mcsp = ?2, write_out_count = ?3,
             time_limit_s = ?4, temperature_k = ?5, flags = ?6, min_success_rate = ?7,
             payload = ?8 WHERE job_id = 1",
            rusqlite::params![
                target_mcsp as i64,
                pre_run_mcsp as i64,
                i64::from(write_out_count),
                time_limit_s.map(|value| value as i64),
                job.temperature_k,
                i64::from(job.flags),
                min_success_rate,
                compressed
            ],
        )
        .expect("rewrite job settings");
    path
}

/// Copies the tuned package and renumbers job 1 to `job_id`; optionally renumbers job 2 to `max_job_id`.
pub fn rekey_package(directory: &TempDir, job_id: u32, max_job_id: u32) -> PathBuf {
    let path = tuned_package(directory, 1, 0, 0, None);
    let connection = rusqlite::Connection::open(&path).expect("open rekey package");
    connection
        .execute("UPDATE jobs SET job_id = ?1 WHERE job_id = 1", [job_id])
        .expect("rekey job 1");
    if max_job_id != job_id {
        connection
            .execute("UPDATE jobs SET job_id = ?1 WHERE job_id = 2", [max_job_id])
            .expect("rekey job 2");
    }
    path
}
