// SPDX-License-Identifier: MIT

//! The atomic `solver.json` run summary.

use std::fs::{self, File, OpenOptions};
use std::io::{self, Write};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::SystemTime;

use serde::Serialize;

use mocassin_solver::state::format_utc;

static TEMP_SEQUENCE: AtomicU64 = AtomicU64::new(0);

/// The `state` map in `solver.json`.
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct StatePaths {
    /// The main-run state file, relative to the shard.
    pub run: Option<String>,
    /// The pre-run state file, relative to the shard.
    pub prerun: Option<String>,
}

/// The optional counters block.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct CountersSummary {
    /// Total cycle attempts.
    pub cycles: u64,
    /// Accepted state advances.
    pub mcs: u64,
    /// Accepted transitions.
    pub success: u64,
    /// Rejected transitions.
    pub rejected: u64,
    /// Blocked transitions.
    pub blocked: u64,
}

/// One `solver.json` document.
#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SolverSummary {
    /// The document format marker.
    pub format: String,
    /// The document format version.
    pub format_version: u32,
    /// The package job id.
    pub job_id: u32,
    /// The process exit code.
    pub exit_code: i32,
    /// The `.mcs` abort reason.
    pub abort_reason: String,
    /// Wall-clock run time.
    pub wall_time_s: f64,
    /// KMC simulated time.
    pub simulated_time_s: f64,
    /// The state files used by this invocation.
    pub state: StatePaths,
    /// SHA-256 of the effective job seed.
    pub seed_hash: String,
    /// Counters, when a run or completed resume supplied them.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub counters: Option<CountersSummary>,
    /// Human-readable failure message, when the exit code is non-zero.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub error: Option<String>,
    /// ISO-8601 UTC creation timestamp.
    pub created_utc: String,
}

impl SolverSummary {
    /// Creates a summary with the current UTC timestamp.
    #[allow(clippy::too_many_arguments)]
    #[must_use]
    pub fn new(
        job_id: u32,
        exit_code: i32,
        abort_reason: impl Into<String>,
        wall_time_s: f64,
        simulated_time_s: f64,
        state: StatePaths,
        seed_hash: impl Into<String>,
        counters: Option<CountersSummary>,
        error: Option<String>,
    ) -> Self {
        Self {
            format: "mocassin.solver".to_owned(),
            format_version: 1,
            job_id,
            exit_code,
            abort_reason: abort_reason.into(),
            wall_time_s,
            simulated_time_s,
            state,
            seed_hash: seed_hash.into(),
            counters,
            error,
            created_utc: format_utc(SystemTime::now()),
        }
    }
}

/// Writes one summary atomically.
///
/// # Errors
///
/// Returns an I/O or serialization error; a failed write leaves no temporary file.
pub fn write_atomic(path: &Path, summary: &SolverSummary) -> io::Result<()> {
    let bytes = serde_json::to_vec_pretty(summary).map_err(io::Error::other)?;
    let directory = path.parent().unwrap_or_else(|| Path::new("."));
    let file_name = path.file_name().ok_or_else(|| {
        io::Error::new(io::ErrorKind::InvalidInput, "solver.json has no file name")
    })?;
    let temp = temp_path(directory, file_name);
    let mut guard = TempGuard::new(temp.clone());

    let mut file = OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(&temp)?;
    file.write_all(&bytes)?;
    file.write_all(b"\n")?;
    file.flush()?;
    file.sync_all()?;
    drop(file);

    replace(&temp, path)?;
    guard.commit();
    sync_dir(directory)?;
    Ok(())
}

fn temp_path(directory: &Path, file_name: &std::ffi::OsStr) -> PathBuf {
    let sequence = TEMP_SEQUENCE.fetch_add(1, Ordering::Relaxed);
    let mut name = std::ffi::OsString::from(".");
    name.push(file_name);
    name.push(format!(".{}.{}.tmp", std::process::id(), sequence));
    directory.join(name)
}

fn replace(from: &Path, to: &Path) -> io::Result<()> {
    match fs::rename(from, to) {
        Ok(()) => Ok(()),
        Err(error) if cfg!(windows) && error.kind() == io::ErrorKind::AlreadyExists => {
            fs::remove_file(to)?;
            fs::rename(from, to)
        }
        Err(error) => Err(error),
    }
}

#[cfg(unix)]
fn sync_dir(path: &Path) -> io::Result<()> {
    File::open(path)?.sync_all()
}

#[cfg(not(unix))]
fn sync_dir(_path: &Path) -> io::Result<()> {
    Ok(())
}

struct TempGuard {
    path: Option<PathBuf>,
}

impl TempGuard {
    fn new(path: PathBuf) -> Self {
        Self { path: Some(path) }
    }

    fn commit(&mut self) {
        self.path = None;
    }
}

impl Drop for TempGuard {
    fn drop(&mut self) {
        if let Some(path) = self.path.take() {
            let _ = fs::remove_file(path);
        }
    }
}

#[cfg(test)]
mod tests {
    use std::fs;
    use std::path::Path;

    use super::{CountersSummary, SolverSummary, StatePaths, write_atomic};

    struct TestDir(std::path::PathBuf);

    impl TestDir {
        fn new(name: &str) -> Self {
            let path = std::env::temp_dir().join(format!(
                "mocassin-cli-summary-{}-{name}",
                std::process::id()
            ));
            fs::create_dir_all(&path).expect("test dir");
            Self(path)
        }
    }

    impl Drop for TestDir {
        fn drop(&mut self) {
            let _ = fs::remove_dir_all(&self.0);
        }
    }

    fn summary() -> SolverSummary {
        SolverSummary::new(
            7,
            15,
            "cancelled",
            1.25,
            2.5,
            StatePaths {
                run: Some("0007-run.mcs".to_owned()),
                prerun: None,
            },
            "ab".repeat(32),
            Some(CountersSummary {
                cycles: 10,
                mcs: 5,
                success: 5,
                rejected: 3,
                blocked: 2,
            }),
            Some("cancelled by signal".to_owned()),
        )
    }

    #[test]
    fn the_summary_has_the_contract_fields() {
        let text = serde_json::to_string_pretty(&summary()).expect("serialize");
        for field in [
            "\"format\": \"mocassin.solver\"",
            "\"formatVersion\": 1",
            "\"jobId\": 7",
            "\"exitCode\": 15",
            "\"abortReason\": \"cancelled\"",
            "\"wallTimeS\": 1.25",
            "\"simulatedTimeS\": 2.5",
            "\"run\": \"0007-run.mcs\"",
            "\"prerun\": null",
            "\"seedHash\":",
            "\"createdUtc\":",
        ] {
            assert!(text.contains(field), "missing {field}: {text}");
        }
        let run = text.find("\"run\"").expect("run");
        let prerun = text.find("\"prerun\"").expect("prerun");
        let seed = text.find("\"seedHash\"").expect("seed");
        assert!(run < prerun && prerun < seed);
    }

    #[test]
    fn state_paths_are_relative_and_have_no_parent_components() {
        let state = StatePaths {
            run: Some("0007-run.mcs".to_owned()),
            prerun: Some("0007-prerun.mcs".to_owned()),
        };
        for value in [state.run.as_deref(), state.prerun.as_deref()]
            .into_iter()
            .flatten()
        {
            assert_eq!(Path::new(value).components().count(), 1, "{value}");
            assert!(!value.contains(".."), "{value}");
        }
    }

    #[test]
    fn atomic_write_leaves_no_temp_on_success() {
        let directory = TestDir::new("success");
        let target = directory.0.join("0007-solver.json");
        write_atomic(&target, &summary()).expect("write");
        assert!(target.is_file());
        assert!(fs::read_dir(&directory.0).expect("dir").all(|entry| {
            !entry
                .expect("entry")
                .file_name()
                .to_string_lossy()
                .ends_with(".tmp")
        }));
    }

    #[test]
    fn atomic_write_removes_temp_on_a_rename_failure() {
        let directory = TestDir::new("failure");
        let target = directory.0.join("target-is-a-directory");
        fs::create_dir(&target).expect("target directory");
        assert!(write_atomic(&target, &summary()).is_err());
        assert!(fs::read_dir(&directory.0).expect("dir").all(|entry| {
            !entry
                .expect("entry")
                .file_name()
                .to_string_lossy()
                .ends_with(".tmp")
        }));
    }
}
