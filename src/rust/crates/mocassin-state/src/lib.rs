// SPDX-License-Identifier: MIT

//! The neutral MessagePack `.mcs` state document for MOCASSIN.
//!
//! This crate is the version-1 wire contract from data contracts §4: [`McsState`] and its nested types, the
//! canonical `rmp-serde` reader/writer, semantic validation, and the atomic file writer. It never names the
//! solver, an engine, a simulation context, or a resume payload; the `mocassin-solver` crate owns the `StateSink`
//! adapters that build [`McsState`] from a live snapshot.
//!
//! ```
//! use mocassin_state::{McsState, StateReader, StateWriter};
//! # let _ = (std::mem::size_of::<McsState>(), std::mem::size_of::<StateReader>(), std::mem::size_of::<StateWriter>());
//! ```
//!
//! The reader loads the complete document into memory. The writer's default encoded-size cap is 3.5 GiB and the
//! reader's default input cap is 4 GiB; both are configurable through [`StateLimits`].

#![forbid(unsafe_op_in_unsafe_fn)]

mod document;
mod error;
mod limits;
mod read;
#[cfg(test)]
mod test_support;
mod validate;
mod write;

pub use document::{
    MCS_FORMAT, MCS_FORMAT_VERSION, MCS_JUMP_HISTOGRAM_BINS, McsCounter, McsEnergySample,
    McsHistogram, McsJumpStatistics, McsMetadata, McsPhase, McsRunner, McsState, McsTrackerCounts,
    McsUnits, McsVector3,
};
pub use error::StateError;
pub use limits::{DEFAULT_READ_BYTES, DEFAULT_WRITE_BYTES, StateLimits};
pub use read::StateReader;
pub use serde_bytes::ByteBuf;
pub use validate::McsBinding;
pub use write::StateWriter;
