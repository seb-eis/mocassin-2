// SPDX-License-Identifier: MIT

//! The solver-side `.mcs` file source for KMC resume.
//!
//! [`FileStateSource`] selects `run.mcs` over `prerun.mcs`, decodes one document with the neutral
//! [`StateReader`], checks the file-name/phase agreement, and delegates the job binding and resume mapping to
//! [`ResumeAdapter`]. It never parses MessagePack itself and never depends on a solver type in
//! `mocassin-state`.

use std::fs;
use std::io::ErrorKind;
use std::path::{Path, PathBuf};

use mocassin_state::{McsPhase, StateError, StateReader};
use mocassin_types::{ExitCode, JobPackage};

use super::resume::{MmcResumePayload, ResumeAdapter, ResumePayload};
use crate::mmc::MmcCompletionRule;

/// One validated KMC resume loaded from a `.mcs` file.
#[derive(Clone, Debug, PartialEq)]
pub struct LoadedResume {
    /// The selected file (`run.mcs` or `prerun.mcs`).
    pub path: PathBuf,
    /// The spec-14 context resume state.
    pub resume: crate::context::ResumeState,
    /// The spec-16 KMC resume payload.
    pub kmc: crate::kmc::KmcResumeState,
}

/// One validated MMC resume loaded from a `run.mcs` file.
#[derive(Clone, Debug, PartialEq)]
pub struct LoadedMmcResume {
    /// The selected file (`run.mcs` or `<prefix>-run.mcs`).
    pub path: PathBuf,
    /// The spec-14 context resume state (`mobile_positions = None` for MMC).
    pub resume: crate::context::ResumeState,
    /// The spec-17 MMC payload.
    pub mmc: crate::mmc::MmcResumeState,
}

/// A failure while selecting, reading, or adapting a `.mcs` resume source.
#[derive(Debug, thiserror::Error)]
pub enum StateSourceError {
    /// Neither the run nor the pre-run state file exists in the directory.
    #[error("no .mcs state to resume in {directory}; expected {run} or {prerun}")]
    NoStateFile {
        /// The directory that was searched.
        directory: PathBuf,
        /// The expected main-run file name.
        run: String,
        /// The expected pre-run file name.
        prerun: String,
    },

    /// No MMC run state file exists in the directory.
    #[error("no MMC .mcs state to resume in {directory}; expected {run}")]
    NoMmcStateFile {
        /// The directory that was searched.
        directory: PathBuf,
        /// The expected main-run file name.
        run: String,
    },

    /// A metadata probe failed for a reason other than "not found".
    #[error("could not inspect {path} for a resume state: {source}")]
    Probe {
        /// The probed path.
        path: PathBuf,
        /// The underlying I/O error.
        #[source]
        source: std::io::Error,
    },

    /// The selected file could not be read or decoded by the neutral reader.
    #[error("could not read the resume state {path}: {source}")]
    Read {
        /// The selected path.
        path: PathBuf,
        /// The neutral reader failure.
        #[source]
        source: StateError,
    },

    /// The decoded document could not be adapted to this job.
    #[error("could not resume from {path}: {source}")]
    Rejected {
        /// The selected path.
        path: PathBuf,
        /// The adapter/binding failure.
        #[source]
        source: StateError,
    },

    /// The file name and the document phase disagree.
    #[error("{path} contains phase {found:?}; expected {expected:?} for that file name")]
    PhaseFileMismatch {
        /// The selected path.
        path: PathBuf,
        /// The phase implied by the file name.
        expected: McsPhase,
        /// The phase stored in the document.
        found: McsPhase,
    },
}

impl StateSourceError {
    /// Returns the canonical solver exit code for this failure.
    ///
    /// A completed state is not an error: the caller maps `ResumePhase::Completed` to exit 18.
    #[must_use]
    pub fn exit_code(&self) -> ExitCode {
        match self {
            Self::NoStateFile { .. } | Self::NoMmcStateFile { .. } | Self::Probe { .. } => {
                ExitCode::IoError
            }
            Self::Read { source, .. } | Self::Rejected { source, .. } => match source {
                StateError::Io { .. } => ExitCode::IoError,
                StateError::RngState { .. } => ExitCode::InternalError,
                _ => ExitCode::ModelError,
            },
            Self::PhaseFileMismatch { .. } => ExitCode::ModelError,
        }
    }
}

/// Selects and reads `run.mcs`/`prerun.mcs` from one directory.
#[derive(Clone, Debug)]
pub struct FileStateSource {
    directory: PathBuf,
    run_name: String,
    prerun_name: String,
    reader: StateReader,
}

impl FileStateSource {
    /// Creates a source using the default 4 GiB reader cap and the default names.
    #[must_use]
    pub fn new(directory: impl Into<PathBuf>) -> Self {
        Self::with_names(directory, "run.mcs", "prerun.mcs", StateReader::new())
    }

    /// Creates a source with an explicit neutral reader and the default names.
    #[must_use]
    pub fn with_reader(directory: impl Into<PathBuf>, reader: StateReader) -> Self {
        Self::with_names(directory, "run.mcs", "prerun.mcs", reader)
    }

    /// Creates a source using the default reader and `<prefix>-run.mcs`/`<prefix>-prerun.mcs` names.
    ///
    /// The prefix is the job-id prefix used by the shard contract. It is a bare file-name prefix; the caller
    /// validates it before constructing the source.
    #[must_use]
    pub fn with_prefix(directory: impl Into<PathBuf>, prefix: &str) -> Self {
        Self::with_prefix_and_reader(directory, prefix, StateReader::new())
    }

    /// Creates a source with an explicit reader and `<prefix>-run.mcs`/`<prefix>-prerun.mcs` names.
    #[must_use]
    pub fn with_prefix_and_reader(
        directory: impl Into<PathBuf>,
        prefix: &str,
        reader: StateReader,
    ) -> Self {
        Self::with_names(
            directory,
            format!("{prefix}-run.mcs"),
            format!("{prefix}-prerun.mcs"),
            reader,
        )
    }

    fn with_names(
        directory: impl Into<PathBuf>,
        run_name: impl Into<String>,
        prerun_name: impl Into<String>,
        reader: StateReader,
    ) -> Self {
        Self {
            directory: directory.into(),
            run_name: run_name.into(),
            prerun_name: prerun_name.into(),
            reader,
        }
    }

    /// Returns the directory this source reads from.
    #[must_use]
    pub fn directory(&self) -> &Path {
        &self.directory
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

    /// Selects `run.mcs` first, then `prerun.mcs`.
    ///
    /// # Errors
    ///
    /// Returns [`StateSourceError::Probe`] (exit 16) when a path cannot be inspected for a reason other than
    /// "not found". A missing directory or both files absent returns `Ok(None)`.
    pub fn select(&self) -> Result<Option<PathBuf>, StateSourceError> {
        for path in [self.run_path(), self.prerun_path()] {
            if probe(&path)? {
                return Ok(Some(path));
            }
        }
        Ok(None)
    }

    /// Selects, reads, and adapts one KMC `.mcs` document.
    ///
    /// `run.mcs` is preferred; a corrupt or mismatched `run.mcs` fails instead of falling back to `prerun.mcs`.
    ///
    /// # Errors
    ///
    /// Returns [`StateSourceError::NoStateFile`] (16), a probe/read I/O error (16), a decode/schema/binding/
    /// goal/phase/completion error (12), a malformed RNG blob (13), or a file-name/phase mismatch (12).
    pub fn load_kmc(&self, job: &JobPackage) -> Result<LoadedResume, StateSourceError> {
        let Some(path) = self.select()? else {
            return Err(StateSourceError::NoStateFile {
                directory: self.directory.clone(),
                run: self.run_name.clone(),
                prerun: self.prerun_name.clone(),
            });
        };
        let state = self
            .reader
            .read_path(&path)
            .map_err(|source| StateSourceError::Read {
                path: path.clone(),
                source,
            })?;

        let expected = if path == self.run_path() {
            McsPhase::Run
        } else {
            McsPhase::Prerun
        };
        if state.metadata.phase != expected {
            return Err(StateSourceError::PhaseFileMismatch {
                path,
                expected,
                found: state.metadata.phase,
            });
        }

        let ResumePayload { resume, kmc } =
            ResumeAdapter::new(job)
                .adapt_kmc(&state)
                .map_err(|source| StateSourceError::Rejected {
                    path: path.clone(),
                    source,
                })?;
        Ok(LoadedResume { path, resume, kmc })
    }

    /// Reads and adapts one MMC `run.mcs` document.
    ///
    /// Only the run path is probed (prefixed when constructed with a prefix); there is no fallback to
    /// `prerun.mcs`, and a corrupt run file fails instead of being replaced.
    ///
    /// # Errors
    ///
    /// Returns [`StateSourceError::NoMmcStateFile`] (16), a probe/read I/O error (16), a decode/schema/binding/
    /// lattice/target/goal/phase/completion/counter/sample error (12), a malformed RNG blob (13), or a
    /// file-name/phase mismatch (12).
    pub fn load_mmc(&self, job: &JobPackage) -> Result<LoadedMmcResume, StateSourceError> {
        self.load_mmc_with_rule(job, MmcCompletionRule::Normal)
    }

    /// Reads and adapts one MMC `run.mcs` document with an explicit completion rule.
    ///
    /// # Errors
    ///
    /// Same as [`Self::load_mmc`], with the completion rule deciding whether a completed state below the MMC
    /// target is accepted.
    pub fn load_mmc_with_rule(
        &self,
        job: &JobPackage,
        completion_rule: MmcCompletionRule,
    ) -> Result<LoadedMmcResume, StateSourceError> {
        let path = self.run_path();
        if !probe(&path)? {
            return Err(StateSourceError::NoMmcStateFile {
                directory: self.directory.clone(),
                run: self.run_name.clone(),
            });
        }
        let state = self
            .reader
            .read_path(&path)
            .map_err(|source| StateSourceError::Read {
                path: path.clone(),
                source,
            })?;
        if state.metadata.phase != McsPhase::Run {
            return Err(StateSourceError::PhaseFileMismatch {
                path,
                expected: McsPhase::Run,
                found: state.metadata.phase,
            });
        }
        let MmcResumePayload { resume, mmc } = ResumeAdapter::new(job)
            .adapt_mmc_with_rule(&state, completion_rule)
            .map_err(|source| StateSourceError::Rejected {
                path: path.clone(),
                source,
            })?;
        Ok(LoadedMmcResume { path, resume, mmc })
    }
}

fn probe(path: &Path) -> Result<bool, StateSourceError> {
    match fs::symlink_metadata(path) {
        Ok(metadata) if metadata.file_type().is_symlink() => Err(StateSourceError::Probe {
            path: path.to_path_buf(),
            source: std::io::Error::new(
                ErrorKind::InvalidInput,
                "refusing to read a symlinked state file",
            ),
        }),
        Ok(_) => Ok(true),
        Err(source) if source.kind() == ErrorKind::NotFound => Ok(false),
        Err(source) => Err(StateSourceError::Probe {
            path: path.to_path_buf(),
            source,
        }),
    }
}
