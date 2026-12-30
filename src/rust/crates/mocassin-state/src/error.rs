// SPDX-License-Identifier: MIT

//! Errors returned by the `.mcs` reader, writer, and semantic validation.

use std::io;
use std::path::PathBuf;

/// A failure while reading, validating, encoding, or writing one `.mcs` document.
#[derive(Debug, thiserror::Error)]
pub enum StateError {
    /// The top-level `format` is not the supported document format.
    #[error("unsupported .mcs format {found:?}; expected \"mocassin.mcs\"")]
    Format {
        /// The value that was found.
        found: String,
    },

    /// The top-level `formatVersion` is not supported by this reader.
    #[error("unsupported .mcs formatVersion {found}; this reader supports {supported}")]
    UnsupportedVersion {
        /// The version that was found.
        found: u32,
        /// The version supported by this reader.
        supported: u32,
    },

    /// `metadata.wallTimeS` is absent.
    ///
    /// ADR 0013 requires a fail-closed rejection rather than a silent default.
    #[error(
        ".mcs metadata.wallTimeS is missing; an old state must be re-run or rejected (ADR 0013)"
    )]
    MissingWallTime,

    /// A required metadata field is missing, malformed, or inconsistent.
    #[error(".mcs metadata field {field:?} is invalid: {detail}")]
    Metadata {
        /// The metadata field.
        field: &'static str,
        /// The reason the field is invalid.
        detail: String,
    },

    /// The lattice length is not `A * B * C * P`.
    #[error(".mcs lattice has {found} bytes; expected {expected}")]
    LatticeLength {
        /// The expected byte count.
        expected: u64,
        /// The found byte count.
        found: usize,
    },

    /// A lattice entry is not a particle index.
    #[error(
        ".mcs lattice environment {environment} holds particle {value} but particleCount is {particle_count}"
    )]
    ParticleIndex {
        /// The linearized environment index.
        environment: usize,
        /// The stored particle value.
        value: u8,
        /// The declared particle count.
        particle_count: u32,
    },

    /// A counter block or tracker array has the wrong length.
    #[error(".mcs {field} has {found} entries; expected {expected}")]
    TrackerCount {
        /// The field name.
        field: &'static str,
        /// The expected entry count.
        expected: u32,
        /// The found entry count.
        found: usize,
    },

    /// The live mobile mapping is not a valid distinct set of non-void environments.
    #[error(".mcs mobileMapping is invalid: {detail}")]
    MobileMapping {
        /// The reason the mapping is invalid.
        detail: String,
    },

    /// The global tracker mapping cannot label the serialized jump statistics.
    #[error("the global tracker mapping is invalid: {detail}")]
    TrackerMapping {
        /// The reason the mapping is invalid.
        detail: String,
    },

    /// A jump histogram is malformed.
    #[error(".mcs jumpStatistics[{tracker}].{field} is invalid: {detail}")]
    Histogram {
        /// The global tracker index.
        tracker: usize,
        /// The histogram field.
        field: &'static str,
        /// The reason the histogram is invalid.
        detail: String,
    },

    /// A numeric field that must be finite is not.
    #[error(".mcs field {field:?} must be finite")]
    NonFinite {
        /// The field name.
        field: &'static str,
    },

    /// The document does not belong to the job it is being bound to.
    #[error(".mcs binding field {field:?} is {found:?}; expected {expected:?}")]
    Binding {
        /// The bound field.
        field: &'static str,
        /// The expected value.
        expected: String,
        /// The found value.
        found: String,
    },

    /// The RNG algorithm or state blob is malformed.
    #[error(".mcs RNG state is invalid: {detail}")]
    RngState {
        /// The reason the RNG state is invalid.
        detail: String,
    },

    /// The MessagePack decoder rejected the document.
    #[error("invalid .mcs MessagePack: {message}")]
    Decode {
        /// The decoder diagnostic.
        message: String,
    },

    /// The MessagePack encoder failed.
    #[error("could not encode the .mcs document: {message}")]
    Encode {
        /// The encoder diagnostic.
        message: String,
    },

    /// Bytes remain after the one MessagePack document.
    #[error(".mcs contains trailing bytes after the document")]
    TrailingBytes,

    /// The encoded document exceeds the configured cap.
    #[error(".mcs exceeds the configured size cap of {limit} bytes; observed {observed}")]
    SizeCap {
        /// The configured cap.
        limit: u64,
        /// The observed or attempted encoded size.
        observed: u64,
    },

    /// A filesystem operation failed.
    #[error(".mcs I/O failed during {stage} for {path}: {source}")]
    Io {
        /// The path involved.
        path: PathBuf,
        /// The operation stage.
        stage: &'static str,
        /// The underlying error.
        #[source]
        source: io::Error,
    },
}
