// SPDX-License-Identifier: MIT

//! The solver-side `.mcs` file sinks.

use std::fs;
use std::path::{Path, PathBuf};
use std::time::SystemTime;

use mocassin_state::{StateError, StateWriter};

use crate::kmc::{StatePhase, StateSink, StateSinkError, StateSnapshot};
use crate::mmc::{MmcStateSink, MmcStateSinkError, MmcStateSnapshot};

/// Writes KMC snapshots to `prerun.mcs`/`run.mcs` in one directory.
pub struct FileStateSink {
    directory: PathBuf,
    run_name: String,
    prerun_name: String,
    writer: StateWriter,
}

impl FileStateSink {
    /// Creates a sink using the default writer policy and the default `run.mcs`/`prerun.mcs` names.
    #[must_use]
    pub fn new(directory: impl Into<PathBuf>) -> Self {
        Self::with_names(directory, "run.mcs", "prerun.mcs", StateWriter::new())
    }

    /// Creates a sink with an explicit writer policy and the default names.
    #[must_use]
    pub fn with_writer(directory: impl Into<PathBuf>, writer: StateWriter) -> Self {
        Self::with_names(directory, "run.mcs", "prerun.mcs", writer)
    }

    /// Creates a sink using the default writer policy and `<prefix>-run.mcs`/`<prefix>-prerun.mcs` names.
    ///
    /// The prefix is the job-id prefix used by the shard contract. It is a bare file-name prefix; the caller
    /// validates it before constructing the sink.
    #[must_use]
    pub fn with_prefix(directory: impl Into<PathBuf>, prefix: &str) -> Self {
        Self::with_prefix_and_writer(directory, prefix, StateWriter::new())
    }

    /// Creates a sink with an explicit writer policy and `<prefix>-run.mcs`/`<prefix>-prerun.mcs` names.
    #[must_use]
    pub fn with_prefix_and_writer(
        directory: impl Into<PathBuf>,
        prefix: &str,
        writer: StateWriter,
    ) -> Self {
        Self::with_names(
            directory,
            format!("{prefix}-run.mcs"),
            format!("{prefix}-prerun.mcs"),
            writer,
        )
    }

    fn with_names(
        directory: impl Into<PathBuf>,
        run_name: impl Into<String>,
        prerun_name: impl Into<String>,
        writer: StateWriter,
    ) -> Self {
        Self {
            directory: directory.into(),
            run_name: run_name.into(),
            prerun_name: prerun_name.into(),
            writer,
        }
    }

    /// Returns the main-run state path.
    #[must_use]
    pub fn run_path(&self) -> PathBuf {
        self.directory.join(&self.run_name)
    }

    /// Returns the pre-run state path.
    #[must_use]
    pub fn prerun_path(&self) -> PathBuf {
        self.directory.join(&self.prerun_name)
    }

    /// Returns the directory this sink writes into.
    #[must_use]
    pub fn directory(&self) -> &Path {
        &self.directory
    }
}

impl StateSink for FileStateSink {
    fn write(&mut self, snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError> {
        let path = match snapshot.phase {
            StatePhase::Prerun => self.prerun_path(),
            StatePhase::Main => self.run_path(),
        };
        reject_symlink(&path)?;
        let state = super::map::kmc_state(&snapshot, super::map::format_utc(SystemTime::now()))
            .map_err(|error| StateSinkError::new(format_state_error(&path, &error)))?;
        self.writer
            .write_path(&state, &path)
            .map_err(|error| StateSinkError::new(format_state_error(&path, &error)))
    }
}

/// Writes MMC snapshots to `run.mcs` (or `<prefix>-run.mcs`) in one directory.
pub struct MmcFileStateSink {
    directory: PathBuf,
    run_name: String,
    writer: StateWriter,
}

impl MmcFileStateSink {
    /// Creates a sink using the default writer policy and `run.mcs`.
    #[must_use]
    pub fn new(directory: impl Into<PathBuf>) -> Self {
        Self::with_writer(directory, StateWriter::new())
    }

    /// Creates a sink with an explicit writer policy and `run.mcs`.
    #[must_use]
    pub fn with_writer(directory: impl Into<PathBuf>, writer: StateWriter) -> Self {
        Self::with_names(directory, "run.mcs", writer)
    }

    /// Creates a sink using the default writer policy and `<prefix>-run.mcs`.
    #[must_use]
    pub fn with_prefix(directory: impl Into<PathBuf>, prefix: &str) -> Self {
        Self::with_prefix_and_writer(directory, prefix, StateWriter::new())
    }

    /// Creates a sink with an explicit writer policy and `<prefix>-run.mcs`.
    #[must_use]
    pub fn with_prefix_and_writer(
        directory: impl Into<PathBuf>,
        prefix: &str,
        writer: StateWriter,
    ) -> Self {
        Self::with_names(directory, format!("{prefix}-run.mcs"), writer)
    }

    fn with_names(
        directory: impl Into<PathBuf>,
        run_name: impl Into<String>,
        writer: StateWriter,
    ) -> Self {
        Self {
            directory: directory.into(),
            run_name: run_name.into(),
            writer,
        }
    }

    /// Returns the main-run state path.
    #[must_use]
    pub fn run_path(&self) -> PathBuf {
        self.directory.join(&self.run_name)
    }

    /// Returns the directory this sink writes into.
    #[must_use]
    pub fn directory(&self) -> &Path {
        &self.directory
    }
}

impl MmcStateSink for MmcFileStateSink {
    fn write(&mut self, snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError> {
        let path = self.run_path();
        if let Ok(metadata) = fs::symlink_metadata(&path)
            && metadata.file_type().is_symlink()
        {
            return Err(MmcStateSinkError::new(format!(
                "refusing to write through symlinked state file {}",
                path.display()
            )));
        }
        let state = super::map::mmc_state(&snapshot, super::map::format_utc(SystemTime::now()));
        self.writer
            .write_path(&state, &path)
            .map_err(|error| MmcStateSinkError::new(format_state_error(&path, &error)))
    }
}

fn reject_symlink(path: &Path) -> Result<(), StateSinkError> {
    if let Ok(metadata) = fs::symlink_metadata(path)
        && metadata.file_type().is_symlink()
    {
        return Err(StateSinkError::new(format!(
            "refusing to write through symlinked state file {}",
            path.display()
        )));
    }
    Ok(())
}

fn format_state_error(path: &Path, error: &StateError) -> String {
    format!("write {}: {error}", path.display())
}
