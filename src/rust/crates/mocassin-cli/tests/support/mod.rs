// SPDX-License-Identifier: MIT

//! Shared helpers for the `mocassin-sim` process tests.

#![allow(dead_code)]

pub mod extensions;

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
    command.env_remove("MOCASSIN_SIM_TEST_PANIC_JOB");
    command.env_remove("MOCASSIN_SIM_TEST_PID_FILE");
    command.env_remove("MOCASSIN_SIM_TEST_STDERR_BYTES");
    command.env_remove("MOCASSIN_SIM_TEST_BATCH_PANIC");
    command.env_remove("MOCASSIN_SIM_TEST_SPAWN_FAIL_JOB");
    command.env_remove("MOCASSIN_SIM_TEST_IGNORE_GRACEFUL_TERM");
    command.env_remove("MOCASSIN_SIM_TEST_OVERSIZED_EXTENSION_CONFIG_BYTES");
    command.env_remove("MOCASSIN_SIM_TEST_MMC_FAIL_CONTEXT");
    command.env_remove("MOCASSIN_SIM_TEST_MMC_FAIL_ENGINE");
    command.env_remove("MOCASSIN_SIM_TEST_MMCFE_FAIL_CHECKPOINT");
    command.env_remove("MOCASSIN_SIM_TEST_MMCFE_FAIL_TERMINAL_COMMIT");
    command.env_remove("MOCASSIN_SIM_TEST_MMCFE_FAIL_INIT_COMMIT");
    command.env_remove("MOCASSIN_SIM_TEST_MMCFE_FAIL_ALPHA_COMMIT");
    command.env_remove("MOCASSIN_SIM_TEST_MMCFE_FAIL_CYCLE");
    command.env_remove("MOCASSIN_SIM_TEST_MMCFE_FAIL_ERROR_COMMIT");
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

/// Copies the small populated package and rewrites job 1's run settings and optional field.
pub fn populated_package(
    directory: &TempDir,
    target_mcsp: u64,
    pre_run_mcsp: u64,
    zero_field: bool,
) -> PathBuf {
    let path = copy_named_package(directory, "step-13-populated");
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
    job.write_out_count = 0;
    job.time_limit_s = None;
    job.min_success_rate = None;
    job.temperature_k = 1.0e9;
    job.flags = (job.flags & !2) | 8;
    if zero_field {
        job.electric_field_vm = 0.0;
        job.electric_field_direction = [0.0, 0.0, 0.0];
    }
    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&job, &mut serializer).expect("encode job");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress job");
    connection
        .execute(
            "UPDATE jobs SET target_mcsp = ?1, pre_run_mcsp = ?2, write_out_count = ?3,
             time_limit_s = ?4, temperature_k = ?5, flags = ?6, electric_field_vm = ?7,
             min_success_rate = ?8, payload = ?9 WHERE job_id = 1",
            rusqlite::params![
                target_mcsp as i64,
                pre_run_mcsp as i64,
                0_i64,
                Option::<i64>::None,
                job.temperature_k,
                i64::from(job.flags),
                job.electric_field_vm,
                Option::<f64>::None,
                compressed
            ],
        )
        .expect("rewrite job settings");
    path
}

/// Copies the low-barrier 19A package, rewrites job 1, and shrinks the shared lattice to one unit cell.
pub fn tiny_tuned_package(
    directory: &TempDir,
    target_mcsp: u64,
    pre_run_mcsp: u64,
    zero_field: bool,
) -> PathBuf {
    let path = tuned_package(directory, target_mcsp, pre_run_mcsp, 0, None);
    let connection = rusqlite::Connection::open(&path).expect("open tiny package copy");
    let limits = mocassin_types::ReaderLimits::default();
    let (model_id, lattice_id): (i64, i64) = connection
        .query_row(
            "SELECT model_id, lattice_id FROM jobs WHERE job_id = 1",
            [],
            |row| Ok((row.get(0)?, row.get(1)?)),
        )
        .expect("job references");
    let compressed_model: Vec<u8> = connection
        .query_row(
            "SELECT payload FROM models WHERE model_id = ?1",
            [model_id],
            |row| row.get(0),
        )
        .expect("model payload");
    let model_bytes = mocassin_msl::decompress_payload(
        "model",
        &compressed_model,
        limits.max_model_payload_bytes,
    )
    .expect("decompress model");
    let model = mocassin_msl::decode_model_payload(&model_bytes, &limits).expect("decode model");
    let compressed_lattice: Vec<u8> = connection
        .query_row(
            "SELECT payload FROM lattices WHERE lattice_id = ?1",
            [lattice_id],
            |row| row.get(0),
        )
        .expect("lattice payload");
    let lattice_bytes = mocassin_msl::decompress_payload(
        "lattice",
        &compressed_lattice,
        limits.max_lattice_payload_bytes,
    )
    .expect("decompress lattice");
    let mut lattice =
        mocassin_msl::decode_lattice_payload(&lattice_bytes, &limits).expect("decode lattice");
    let positions = lattice.position_count as usize;
    let cell = lattice
        .lattice
        .chunks(positions)
        .find(|cell| cell.contains(&2))
        .or_else(|| lattice.lattice.chunks(positions).next())
        .expect("non-empty lattice")
        .to_vec();
    lattice.lattice_size = [1, 1, 1];
    lattice.lattice = cell;
    let initial = mocassin_types::InitialLattice {
        signature: String::new(),
        lattice_size: lattice.lattice_size,
        position_count: lattice.position_count,
        particles: lattice
            .lattice
            .iter()
            .map(|particle| mocassin_types::ParticleId::new(*particle))
            .collect(),
    };
    let signature = mocassin_msl::lattice_signature(&model.model_signature, &initial);
    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&lattice, &mut serializer).expect("encode lattice");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress lattice");
    connection
        .execute(
            "UPDATE lattices SET signature = ?1, payload = ?2 WHERE lattice_id = ?3",
            rusqlite::params![signature, compressed, lattice_id],
        )
        .expect("rewrite lattice");
    connection
        .execute(
            "UPDATE jobs SET lattice_a = 1, lattice_b = 1, lattice_c = 1 WHERE job_id = 1",
            [],
        )
        .expect("rewrite job lattice columns");
    if zero_field {
        let compressed: Vec<u8> = connection
            .query_row("SELECT payload FROM jobs WHERE job_id = 1", [], |row| {
                row.get(0)
            })
            .expect("job payload");
        let payload_bytes =
            mocassin_msl::decompress_payload("job", &compressed, limits.max_job_payload_bytes)
                .expect("decompress job");
        let mut job: mocassin_types::payload::JobPayload =
            mocassin_msl::decode_job_payload(&payload_bytes, &limits).expect("decode job");
        job.electric_field_vm = 0.0;
        job.electric_field_direction = [0.0, 0.0, 0.0];
        let mut encoded = Vec::new();
        let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
        serde::Serialize::serialize(&job, &mut serializer).expect("encode job");
        let compressed = zstd::bulk::compress(&encoded, 3).expect("compress job");
        connection
            .execute(
                "UPDATE jobs SET electric_field_vm = 0.0, payload = ?1 WHERE job_id = 1",
                rusqlite::params![compressed],
            )
            .expect("rewrite zero-field job");
    }
    path
}

/// Copies the low-barrier 19A package with a tiny one-cell lattice and clears job 1's electric field.
pub fn zero_field_package(directory: &TempDir) -> PathBuf {
    tiny_tuned_package(directory, 1, 0, true)
}

/// Copies the low-barrier 19A package with a tiny one-cell lattice and a tiny pre-run/main target.
pub fn small_prerun_package(directory: &TempDir) -> PathBuf {
    tiny_tuned_package(directory, 1, 1, false)
}

/// Copies the low-barrier 19A package with a tiny one-cell lattice and a tiny main target.
pub fn small_package(directory: &TempDir) -> PathBuf {
    tiny_tuned_package(directory, 1, 0, false)
}

/// Copies the low-barrier 19A package, tunes every job, and shrinks the shared lattice to one unit cell.
pub fn tuned_all_package(directory: &TempDir, target_mcsp: u64, pre_run_mcsp: u64) -> PathBuf {
    let path = copy_named_package(directory, "19a-cli");
    let connection = rusqlite::Connection::open(&path).expect("open package copy");
    let limits = mocassin_types::ReaderLimits::default();

    // Shrink lattice 1 to one unit cell and point every job at it.
    let compressed_lattice: Vec<u8> = connection
        .query_row(
            "SELECT payload FROM lattices WHERE lattice_id = 1",
            [],
            |row| row.get(0),
        )
        .expect("lattice payload");
    let lattice_bytes = mocassin_msl::decompress_payload(
        "lattice",
        &compressed_lattice,
        limits.max_lattice_payload_bytes,
    )
    .expect("decompress lattice");
    let mut lattice =
        mocassin_msl::decode_lattice_payload(&lattice_bytes, &limits).expect("decode lattice");
    let positions = lattice.position_count as usize;
    let cell = lattice
        .lattice
        .chunks(positions)
        .find(|cell| cell.contains(&2))
        .or_else(|| lattice.lattice.chunks(positions).next())
        .expect("non-empty lattice")
        .to_vec();
    lattice.lattice_size = [1, 1, 1];
    lattice.lattice = cell;
    let initial = mocassin_types::InitialLattice {
        signature: String::new(),
        lattice_size: lattice.lattice_size,
        position_count: lattice.position_count,
        particles: lattice
            .lattice
            .iter()
            .map(|particle| mocassin_types::ParticleId::new(*particle))
            .collect(),
    };
    let compressed_model: Vec<u8> = connection
        .query_row("SELECT payload FROM models WHERE model_id = 1", [], |row| {
            row.get(0)
        })
        .expect("model payload");
    let model_bytes = mocassin_msl::decompress_payload(
        "model",
        &compressed_model,
        limits.max_model_payload_bytes,
    )
    .expect("decompress model");
    let model = mocassin_msl::decode_model_payload(&model_bytes, &limits).expect("decode model");
    let signature = mocassin_msl::lattice_signature(&model.model_signature, &initial);
    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&lattice, &mut serializer).expect("encode lattice");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress lattice");
    connection
        .execute(
            "UPDATE lattices SET signature = ?1, payload = ?2 WHERE lattice_id = 1",
            rusqlite::params![signature, compressed],
        )
        .expect("rewrite lattice");

    let job_ids: Vec<u32> = {
        let mut statement = connection
            .prepare("SELECT job_id FROM jobs ORDER BY job_id")
            .expect("prepare job ids");
        statement
            .query_map([], |row| row.get::<_, u32>(0))
            .expect("query job ids")
            .map(|row| row.expect("job id"))
            .collect()
    };

    for job_id in job_ids {
        let compressed: Vec<u8> = connection
            .query_row(
                "SELECT payload FROM jobs WHERE job_id = ?1",
                [job_id],
                |row| row.get(0),
            )
            .expect("job payload");
        let payload_bytes =
            mocassin_msl::decompress_payload("job", &compressed, limits.max_job_payload_bytes)
                .expect("decompress job");
        let mut job: mocassin_types::payload::JobPayload =
            mocassin_msl::decode_job_payload(&payload_bytes, &limits).expect("decode job");
        job.target_mcsp = target_mcsp;
        job.pre_run_mcsp = pre_run_mcsp;
        job.write_out_count = 0;
        job.time_limit_s = None;
        job.min_success_rate = None;
        job.temperature_k = 1.0e9;
        job.flags = (job.flags & !2) | 8;
        let mut encoded = Vec::new();
        let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
        serde::Serialize::serialize(&job, &mut serializer).expect("encode job");
        let compressed = zstd::bulk::compress(&encoded, 3).expect("compress job");
        connection
            .execute(
                "UPDATE jobs SET model_id = 1, lattice_id = 1, kind = 'kmc',
                 target_mcsp = ?1, write_out_count = 0, pre_run_mcsp = ?2, time_limit_s = NULL,
                 min_success_rate = NULL, temperature_k = ?3, flags = ?4,
                 lattice_a = 1, lattice_b = 1, lattice_c = 1, payload = ?5
                 WHERE job_id = ?6",
                rusqlite::params![
                    target_mcsp as i64,
                    pre_run_mcsp as i64,
                    job.temperature_k,
                    i64::from(job.flags),
                    compressed,
                    job_id
                ],
            )
            .expect("rewrite job");
    }
    path
}

/// Copies the 19A package and derives a fast ten-job ceria package with distinct seeds.
pub fn ten_job_tuned_package(directory: &TempDir) -> PathBuf {
    let path = tuned_all_package(directory, 1, 0);
    let connection = rusqlite::Connection::open(&path).expect("open ten-job package");
    for job_id in 7_u32..=10 {
        let mut seed = [0_u8; 32];
        seed[0] = 0x5A;
        seed[31] = u8::try_from(job_id).expect("job id byte");
        connection
            .execute(
                "INSERT INTO jobs (
                    job_id, model_id, lattice_id, kind, collection_name, config_name,
                    collection_index, config_index, job_index, temperature_k, electric_field_vm,
                    target_mcsp, write_out_count, pre_run_mcsp, time_limit_s, min_success_rate,
                    lattice_a, lattice_b, lattice_c, doping_info, flags, seed, payload, created_utc)
                 SELECT ?1, model_id, lattice_id, kind, collection_name, config_name,
                    2, 0, ?3, temperature_k, electric_field_vm,
                    target_mcsp, write_out_count, pre_run_mcsp, time_limit_s, min_success_rate,
                    lattice_a, lattice_b, lattice_c, doping_info, flags, ?2, payload, created_utc
                 FROM jobs WHERE job_id = 1",
                rusqlite::params![i64::from(job_id), seed.to_vec(), i64::from(job_id - 7)],
            )
            .expect("insert extra job");
    }
    path
}

/// Replaces one job payload with invalid bytes so the job fails package decoding in its child.
pub fn corrupt_job_payload(path: &Path, job_id: u32) {
    let connection = rusqlite::Connection::open(path).expect("open corrupt job package");
    connection
        .execute(
            "UPDATE jobs SET payload = x'00' WHERE job_id = ?1",
            [job_id],
        )
        .expect("corrupt job payload");
}

/// Rewrites one job's target and pre-run MCSP in its row and payload.
pub fn retarget_job(path: &Path, job_id: u32, target_mcsp: u64, pre_run_mcsp: u64) {
    let connection = rusqlite::Connection::open(path).expect("open retarget package");
    let limits = mocassin_types::ReaderLimits::default();
    let compressed: Vec<u8> = connection
        .query_row(
            "SELECT payload FROM jobs WHERE job_id = ?1",
            [job_id],
            |row| row.get(0),
        )
        .expect("job payload");
    let payload_bytes =
        mocassin_msl::decompress_payload("job", &compressed, limits.max_job_payload_bytes)
            .expect("decompress job");
    let mut job: mocassin_types::payload::JobPayload =
        mocassin_msl::decode_job_payload(&payload_bytes, &limits).expect("decode job");
    job.target_mcsp = target_mcsp;
    job.pre_run_mcsp = pre_run_mcsp;
    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&job, &mut serializer).expect("encode job");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress job");
    connection
        .execute(
            "UPDATE jobs SET target_mcsp = ?1, pre_run_mcsp = ?2, payload = ?3 WHERE job_id = ?4",
            rusqlite::params![target_mcsp as i64, pre_run_mcsp as i64, compressed, job_id],
        )
        .expect("rewrite job target");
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

/// Copies the populated package and tunes job 2 (MMC) settings/extensions in a temporary copy.
pub fn mmc_package(
    directory: &TempDir,
    target_mcsp: u64,
    write_out_count: u32,
    time_limit_s: Option<u64>,
    break_tolerance: Option<f64>,
    extensions: &[(&str, &str)],
) -> PathBuf {
    let path = copy_named_package(directory, "step-13-populated");
    // Give the shared lattice an exchangeable O/Vc pattern (indices 1 and 2) so the MMC job can advance.
    rewrite_lattice_pattern(&path, &[1, 2, 2]);
    rewrite_mmc_job(
        &path,
        target_mcsp,
        write_out_count,
        time_limit_s,
        break_tolerance,
        extensions,
    );
    path
}

/// Rewrites lattice 1 with a repeated per-cell particle pattern and updates its signature.
pub fn rewrite_lattice_pattern(path: &Path, pattern: &[u8]) {
    let connection = rusqlite::Connection::open(path).expect("open lattice package copy");
    let limits = mocassin_types::ReaderLimits::default();
    let (model_id, lattice_id, model_signature): (i64, i64, String) = connection
        .query_row(
            "SELECT j.model_id, j.lattice_id, m.signature FROM jobs j JOIN models m ON m.model_id = j.model_id WHERE j.job_id = 2",
            [],
            |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?)),
        )
        .expect("job references");
    let compressed_lattice: Vec<u8> = connection
        .query_row(
            "SELECT payload FROM lattices WHERE lattice_id = ?1",
            [lattice_id],
            |row| row.get(0),
        )
        .expect("lattice payload");
    let lattice_bytes = mocassin_msl::decompress_payload(
        "lattice",
        &compressed_lattice,
        limits.max_lattice_payload_bytes,
    )
    .expect("decompress lattice");
    let mut lattice =
        mocassin_msl::decode_lattice_payload(&lattice_bytes, &limits).expect("decode lattice");
    let len = lattice.lattice.len();
    let cell_len = pattern.len();
    for (index, slot) in lattice.lattice.iter_mut().enumerate() {
        *slot = pattern[index % cell_len];
    }
    let _ = len;
    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&lattice, &mut serializer).expect("encode lattice");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress lattice");
    let _ = (model_id, model_signature);
    // Recompute the lattice signature using the decoded model signature and the modified lattice.
    let compressed_model: Vec<u8> = connection
        .query_row(
            "SELECT payload FROM models WHERE model_id = ?1",
            [model_id],
            |row| row.get(0),
        )
        .expect("model payload");
    let model_bytes = mocassin_msl::decompress_payload(
        "model",
        &compressed_model,
        limits.max_model_payload_bytes,
    )
    .expect("decompress model");
    let model = mocassin_msl::decode_model_payload(&model_bytes, &limits).expect("decode model");
    let initial = mocassin_types::InitialLattice {
        signature: String::new(),
        lattice_size: lattice.lattice_size,
        position_count: lattice.position_count,
        particles: lattice
            .lattice
            .iter()
            .map(|particle| mocassin_types::ParticleId::new(*particle))
            .collect(),
    };
    let signature = mocassin_msl::lattice_signature(&model.model_signature, &initial);
    connection
        .execute(
            "UPDATE lattices SET signature = ?1, payload = ?2 WHERE lattice_id = ?3",
            rusqlite::params![signature, compressed, lattice_id],
        )
        .expect("rewrite lattice");
}

/// Rewrites job 2 (MMC) settings in an existing package copy.
pub fn rewrite_mmc_job(
    path: &Path,
    target_mcsp: u64,
    write_out_count: u32,
    time_limit_s: Option<u64>,
    break_tolerance: Option<f64>,
    extensions: &[(&str, &str)],
) {
    let connection = rusqlite::Connection::open(path).expect("open MMC package copy");
    let compressed: Vec<u8> = connection
        .query_row("SELECT payload FROM jobs WHERE job_id = 2", [], |row| {
            row.get(0)
        })
        .expect("MMC job payload");
    let limits = mocassin_types::ReaderLimits::default();
    let payload_bytes =
        mocassin_msl::decompress_payload("job", &compressed, limits.max_job_payload_bytes)
            .expect("decompress MMC job");
    let mut job: mocassin_types::payload::JobPayload =
        mocassin_msl::decode_job_payload(&payload_bytes, &limits).expect("decode MMC job");
    job.target_mcsp = target_mcsp;
    job.write_out_count = write_out_count;
    job.time_limit_s = time_limit_s;
    job.min_success_rate = None;
    job.temperature_k = 1.0e9;
    job.break_tolerance = break_tolerance;
    job.break_sample_length_mcsp = if break_tolerance.is_some() {
        Some(1)
    } else {
        None
    };
    job.break_sample_interval_mcsp = if break_tolerance.is_some() {
        Some(1)
    } else {
        None
    };
    job.result_sample_mcsp = None;
    // MMC_SIMULATION (bit 7) + DETERMINISTIC (bit 3); no KMC-only bits.
    job.flags = (1 << 7) | (1 << 3);
    let mut sorted: Vec<(String, String)> = extensions
        .iter()
        .map(|(id, config)| ((*id).to_owned(), (*config).to_owned()))
        .collect();
    sorted.sort_by(|left, right| left.0.cmp(&right.0));
    sorted.dedup_by(|left, right| left.0 == right.0);
    job.extensions = sorted
        .into_iter()
        .map(|(id, config_json)| mocassin_types::payload::ExtensionPayload { id, config_json })
        .collect();
    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&job, &mut serializer).expect("encode MMC job");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress MMC job");
    connection
        .execute(
            "UPDATE jobs SET target_mcsp = ?1, write_out_count = ?2, time_limit_s = ?3,
             min_success_rate = NULL, temperature_k = ?4, flags = ?5, payload = ?6
             WHERE job_id = 2",
            rusqlite::params![
                target_mcsp as i64,
                i64::from(write_out_count),
                time_limit_s.map(|value| value as i64),
                job.temperature_k,
                i64::from(job.flags),
                compressed
            ],
        )
        .expect("rewrite MMC job settings");
}

/// Rewrites job 2's solver flag word (for authored `NoSaving` tests).
pub fn rewrite_mmc_flags(path: &Path, flags: u32) {
    let connection = rusqlite::Connection::open(path).expect("open MMC package for flags");
    let compressed: Vec<u8> = connection
        .query_row("SELECT payload FROM jobs WHERE job_id = 2", [], |row| {
            row.get(0)
        })
        .expect("MMC job payload");
    let limits = mocassin_types::ReaderLimits::default();
    let payload_bytes =
        mocassin_msl::decompress_payload("job", &compressed, limits.max_job_payload_bytes)
            .expect("decompress MMC job");
    let mut job: mocassin_types::payload::JobPayload =
        mocassin_msl::decode_job_payload(&payload_bytes, &limits).expect("decode MMC job");
    job.flags = flags;
    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&job, &mut serializer).expect("encode MMC job");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress MMC job");
    connection
        .execute(
            "UPDATE jobs SET flags = ?1, payload = ?2 WHERE job_id = 2",
            rusqlite::params![i64::from(flags), compressed],
        )
        .expect("rewrite MMC flags");
}

/// Rewrites job 2's temperature in the payload and column.
pub fn rewrite_mmc_temperature(path: &Path, temperature_k: f64) {
    let connection = rusqlite::Connection::open(path).expect("open MMC package for temperature");
    let compressed: Vec<u8> = connection
        .query_row("SELECT payload FROM jobs WHERE job_id = 2", [], |row| {
            row.get(0)
        })
        .expect("MMC job payload");
    let limits = mocassin_types::ReaderLimits::default();
    let payload_bytes =
        mocassin_msl::decompress_payload("job", &compressed, limits.max_job_payload_bytes)
            .expect("decompress MMC job");
    let mut job: mocassin_types::payload::JobPayload =
        mocassin_msl::decode_job_payload(&payload_bytes, &limits).expect("decode MMC job");
    job.temperature_k = temperature_k;
    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&job, &mut serializer).expect("encode MMC job");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress MMC job");
    connection
        .execute(
            "UPDATE jobs SET temperature_k = ?1, payload = ?2 WHERE job_id = 2",
            rusqlite::params![temperature_k, compressed],
        )
        .expect("rewrite MMC temperature");
}

/// Rewrites job 2's minimum success rate in the payload and column.
pub fn rewrite_mmc_min_success_rate(path: &Path, min_success_rate: Option<f64>) {
    let connection =
        rusqlite::Connection::open(path).expect("open MMC package for min success rate");
    let compressed: Vec<u8> = connection
        .query_row("SELECT payload FROM jobs WHERE job_id = 2", [], |row| {
            row.get(0)
        })
        .expect("MMC job payload");
    let limits = mocassin_types::ReaderLimits::default();
    let payload_bytes =
        mocassin_msl::decompress_payload("job", &compressed, limits.max_job_payload_bytes)
            .expect("decompress MMC job");
    let mut job: mocassin_types::payload::JobPayload =
        mocassin_msl::decode_job_payload(&payload_bytes, &limits).expect("decode MMC job");
    job.min_success_rate = min_success_rate;
    let mut encoded = Vec::new();
    let mut serializer = rmp_serde::Serializer::new(&mut encoded).with_struct_map();
    serde::Serialize::serialize(&job, &mut serializer).expect("encode MMC job");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress MMC job");
    connection
        .execute(
            "UPDATE jobs SET min_success_rate = ?1, payload = ?2 WHERE job_id = 2",
            rusqlite::params![min_success_rate, compressed],
        )
        .expect("rewrite MMC min success rate");
}

/// Reads and validates one MMC `.mcs` state file.
pub fn read_mmc_state(path: &Path) -> mocassin_state::McsState {
    mocassin_state::StateReader::new()
        .read_path(path)
        .expect("MMC state reads")
}
