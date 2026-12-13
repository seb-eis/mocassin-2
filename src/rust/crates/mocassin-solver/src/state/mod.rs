// SPDX-License-Identifier: MIT

//! Solver-side adapters from live snapshots to the neutral `.mcs` document.
//!
//! Step 16/17 decide when to write; the sinks in this module decide how and map the borrowed snapshot into
//! [`mocassin_state::McsState`]. The neutral document, codec, validation, and atomic file writer live in
//! `mocassin-state`; this module never re-implements them.

mod file_sink;
mod map;

pub use file_sink::{FileStateSink, MmcFileStateSink};
pub use map::{kmc_state, mmc_state};
