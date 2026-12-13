// SPDX-License-Identifier: MIT

//! The solver-side `.mcs` file sinks.

use std::path::{Path, PathBuf};
use std::time::SystemTime;

use mocassin_state::{StateError, StateWriter};

use crate::kmc::{StatePhase, StateSink, StateSinkError, StateSnapshot};
use crate::mmc::{MmcStateSink, MmcStateSinkError, MmcStateSnapshot};

/// Writes KMC snapshots to `prerun.mcs`/`run.mcs` in one directory.
pub struct FileStateSink {
    directory: PathBuf,
    writer: StateWriter,
}

impl FileStateSink {
    /// Creates a sink using the default writer policy.
    #[must_use]
    pub fn new(directory: impl Into<PathBuf>) -> Self {
        Self::with_writer(directory, StateWriter::new())
    }

    /// Creates a sink with an explicit writer policy.
    #[must_use]
    pub fn with_writer(directory: impl Into<PathBuf>, writer: StateWriter) -> Self {
        Self {
            directory: directory.into(),
            writer,
        }
    }

    /// Returns the main-run state path.
    #[must_use]
    pub fn run_path(&self) -> PathBuf {
        self.directory.join("run.mcs")
    }

    /// Returns the pre-run state path.
    #[must_use]
    pub fn prerun_path(&self) -> PathBuf {
        self.directory.join("prerun.mcs")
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
        let state = super::map::kmc_state(&snapshot, super::map::format_utc(SystemTime::now()))
            .map_err(|error| StateSinkError::new(format_state_error(&path, &error)))?;
        self.writer
            .write_path(&state, &path)
            .map_err(|error| StateSinkError::new(format_state_error(&path, &error)))
    }
}

/// Writes MMC snapshots to `run.mcs` in one directory.
pub struct MmcFileStateSink {
    directory: PathBuf,
    writer: StateWriter,
}

impl MmcFileStateSink {
    /// Creates a sink using the default writer policy.
    #[must_use]
    pub fn new(directory: impl Into<PathBuf>) -> Self {
        Self::with_writer(directory, StateWriter::new())
    }

    /// Creates a sink with an explicit writer policy.
    #[must_use]
    pub fn with_writer(directory: impl Into<PathBuf>, writer: StateWriter) -> Self {
        Self {
            directory: directory.into(),
            writer,
        }
    }

    /// Returns the main-run state path.
    #[must_use]
    pub fn run_path(&self) -> PathBuf {
        self.directory.join("run.mcs")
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
        let state = super::map::mmc_state(&snapshot, super::map::format_utc(SystemTime::now()));
        self.writer
            .write_path(&state, &path)
            .map_err(|error| MmcStateSinkError::new(format_state_error(&path, &error)))
    }
}

fn format_state_error(path: &Path, error: &StateError) -> String {
    format!("write {}: {error}", path.display())
}
