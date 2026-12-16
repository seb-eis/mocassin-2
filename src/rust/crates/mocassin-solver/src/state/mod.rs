// SPDX-License-Identifier: MIT

//! Solver-side `.mcs` file adapters.
//!
//! Step 16/17 decide when to write; the sinks in this module map the borrowed snapshot into
//! [`mocassin_state::McsState`]. The neutral document, codec, validation, and atomic file writer live in
//! `mocassin-state`; this module never re-implements them.
//!
//! Step 18B adds the read half: [`FileStateSource`] selects `run.mcs` over `prerun.mcs` and decodes it through the
//! neutral [`mocassin_state::StateReader`]; [`ResumeAdapter`] binds the document to the job and builds the spec-14
//! [`ResumeState`](crate::context::ResumeState) and spec-16 [`KmcResumeState`](crate::kmc::KmcResumeState).
//! Spec 17C adds the MMC read half ([`FileStateSource::load_mmc`], [`ResumeAdapter::adapt_mmc`],
//! [`LoadedMmcResume`], [`MmcResumePayload`], and [`MmcResumeState`](crate::mmc::MmcResumeState)).

mod file_sink;
mod map;
mod resume;
mod source;

pub use file_sink::{FileStateSink, MmcFileStateSink};
pub use map::{format_utc, kmc_state, mmc_state};
pub use resume::{MmcResumePayload, ResumeAdapter, ResumePayload};
pub use source::{FileStateSource, LoadedMmcResume, LoadedResume, StateSourceError};
