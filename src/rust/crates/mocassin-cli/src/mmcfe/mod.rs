// SPDX-License-Identifier: MIT

//! Built-in MMCFE extension, its resumable SQLite log, and the MMC host/CLI integration.
//!
//! The extension consumes the 19C `Extension` trait/host seam, registers as `builtin:mmcfe`, and writes the
//! data-contracts §5.4 `<p>-mmcfe.db` database. It never loads the legacy `mmcfelog.db` or scans for libraries.

mod config;
mod db;
mod extension;
mod resume;
mod schedule;

pub(crate) use config::MmcfeConfig;
pub(crate) use db::{MmcfeDbClassification, inspect_existing};
pub(crate) use extension::{MmcfeBuiltins, MmcfeDbPlan, MmcfePreflight};
pub(crate) use resume::MmcfeResume;

use mocassin_extension::ExtensionError;
use mocassin_types::ExitCode;

/// One decoded `mmcfe_alpha` row.
#[derive(Clone, Debug, PartialEq)]
pub(crate) struct MmcfeAlphaRow {
    pub(crate) alpha_index: u32,
    pub(crate) alpha: f64,
    pub(crate) cycles: u64,
    pub(crate) accepted: u64,
    pub(crate) energy_min_ev: f64,
    pub(crate) energy_max_ev: f64,
    pub(crate) bin_count: u64,
    pub(crate) histogram: Vec<u64>,
    pub(crate) log_dos: Vec<f64>,
    pub(crate) underflow: u64,
    pub(crate) overflow: u64,
}

/// A path-free MMCFE failure with its canonical exit classification.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) struct MmcfeFailure {
    pub(crate) exit: ExitCode,
    pub(crate) message: String,
}

impl MmcfeFailure {
    pub(crate) fn extension(message: impl Into<String>) -> Self {
        Self {
            exit: ExitCode::ExtensionError,
            message: message.into(),
        }
    }

    pub(crate) fn data(message: impl Into<String>) -> Self {
        Self {
            exit: ExitCode::ModelError,
            message: message.into(),
        }
    }

    pub(crate) fn io(message: impl Into<String>) -> Self {
        Self {
            exit: ExitCode::IoError,
            message: message.into(),
        }
    }

    pub(crate) fn into_extension(self, hook: &'static str) -> ExtensionError {
        ExtensionError::hook("mmcfe", hook, &self.message)
    }
}

pub(crate) type MmcfeResult<T> = Result<T, MmcfeFailure>;
