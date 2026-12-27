// SPDX-License-Identifier: MIT

//! Extension fixture compilation and package-extension setup for CLI process tests.

use std::collections::BTreeMap;
use std::fs;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::sync::{Mutex, OnceLock};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Fixture {
    Sample,
    Second,
    IncompatibleAbi,
    MissingEntry,
    NullEntry,
}

impl Fixture {
    fn source(self) -> &'static str {
        match self {
            Self::Sample | Self::Second => "sample_extension.rs",
            Self::IncompatibleAbi => "incompatible_abi.rs",
            Self::MissingEntry => "missing_entry.rs",
            Self::NullEntry => "null_entry.rs",
        }
    }
    fn stem(self) -> &'static str {
        match self {
            Self::Sample => "sample_extension",
            Self::Second => "second_extension",
            Self::IncompatibleAbi => "incompatible_abi",
            Self::MissingEntry => "missing_entry",
            Self::NullEntry => "null_entry",
        }
    }
    fn key(self) -> &'static str {
        match self {
            Self::Sample => "sample",
            Self::Second => "second",
            Self::IncompatibleAbi => "incompatible_abi",
            Self::MissingEntry => "missing_entry",
            Self::NullEntry => "null_entry",
        }
    }
}

static CACHE: OnceLock<Mutex<BTreeMap<&'static str, PathBuf>>> = OnceLock::new();

pub fn fixture_library(kind: Fixture) -> PathBuf {
    let cache = CACHE.get_or_init(|| Mutex::new(BTreeMap::new()));
    let mut cache = cache.lock().expect("fixture cache");
    if let Some(path) = cache.get(kind.key()) {
        return path.clone();
    }
    let dir = PathBuf::from(env!("CARGO_TARGET_TMPDIR")).join("mocassin-cli-extension-fixtures");
    fs::create_dir_all(&dir).expect("create fixture dir");
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        let mut permissions = fs::metadata(&dir).expect("dir metadata").permissions();
        permissions.set_mode(0o700);
        fs::set_permissions(&dir, permissions).expect("chmod fixture dir");
    }
    let fixture_dir =
        Path::new(env!("CARGO_MANIFEST_DIR")).join("../mocassin-extension/tests/fixtures");
    let source = fixture_dir.join(kind.source());
    let output = dir.join(format!(
        "{}{}{}",
        std::env::consts::DLL_PREFIX,
        kind.stem(),
        std::env::consts::DLL_SUFFIX
    ));
    let rustc = std::env::var_os("RUSTC").unwrap_or_else(|| "rustc".into());
    let mut command = Command::new(rustc);
    command
        .arg("--edition=2024")
        .arg("--crate-type=cdylib")
        .arg("-O")
        .arg("--crate-name")
        .arg(kind.stem());
    if kind == Fixture::Second {
        command.arg("--cfg").arg("second_extension");
    }
    command.arg(&source).arg("-o").arg(&output);
    let result = command.output().expect("run rustc for fixture");
    assert!(
        result.status.success(),
        "fixture build failed for {kind:?}: {}\n{}",
        String::from_utf8_lossy(&result.stdout),
        String::from_utf8_lossy(&result.stderr)
    );
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        let mut permissions = fs::metadata(&output)
            .expect("fixture metadata")
            .permissions();
        permissions.set_mode(0o755);
        fs::set_permissions(&output, permissions).expect("chmod fixture");
    }
    cache.insert(kind.key(), output.clone());
    output
}

/// Rewrites one job payload's `extensions` array (sorted by id).
pub fn set_job_extensions(path: &Path, job_id: u32, entries: &[(&str, &str)]) {
    let connection = rusqlite::Connection::open(path).expect("open package for extensions");
    let compressed: Vec<u8> = connection
        .query_row(
            "SELECT payload FROM jobs WHERE job_id = ?1",
            [i64::from(job_id)],
            |row| row.get(0),
        )
        .expect("job payload");
    let limits = mocassin_types::ReaderLimits::default();
    let payload_bytes =
        mocassin_msl::decompress_payload("job", &compressed, limits.max_job_payload_bytes)
            .expect("decompress job");
    let mut job: mocassin_types::payload::JobPayload =
        mocassin_msl::decode_job_payload(&payload_bytes, &limits).expect("decode job");
    let mut sorted: Vec<(String, String)> = entries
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
    serde::Serialize::serialize(&job, &mut serializer).expect("encode job");
    let compressed = zstd::bulk::compress(&encoded, 3).expect("compress job");
    connection
        .execute(
            "UPDATE jobs SET payload = ?1 WHERE job_id = ?2",
            rusqlite::params![compressed, i64::from(job_id)],
        )
        .expect("write job extensions");
}
