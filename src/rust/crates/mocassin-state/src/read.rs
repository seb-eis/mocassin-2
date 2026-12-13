// SPDX-License-Identifier: MIT

//! The neutral `.mcs` reader.

use std::fs;
use std::io::{Cursor, Read};
use std::path::Path;

use serde::Deserialize;

use crate::document::{MCS_FORMAT, MCS_FORMAT_VERSION, McsState};
use crate::error::StateError;
use crate::limits::StateLimits;

/// The neutral MessagePack `.mcs` reader.
#[derive(Clone, Copy, Debug, Default)]
pub struct StateReader {
    limits: StateLimits,
}

impl StateReader {
    /// Creates a reader with the 4 GiB default input cap.
    #[must_use]
    pub fn new() -> Self {
        Self {
            limits: StateLimits::read_default(),
        }
    }

    /// Creates a reader with explicit limits.
    #[must_use]
    pub const fn with_limits(limits: StateLimits) -> Self {
        Self { limits }
    }

    /// Returns the configured input cap.
    #[must_use]
    pub const fn max_encoded_bytes(&self) -> u64 {
        self.limits.max_encoded_bytes
    }

    /// Reads and validates one `.mcs` file.
    ///
    /// # Errors
    ///
    /// Returns a size, I/O, decode, format/version, trailing-byte, or semantic validation error.
    pub fn read_path(&self, path: &Path) -> Result<McsState, StateError> {
        let metadata = fs::metadata(path).map_err(|source| StateError::Io {
            path: path.to_path_buf(),
            stage: "metadata",
            source,
        })?;
        if metadata.len() > self.limits.max_encoded_bytes {
            return Err(StateError::SizeCap {
                limit: self.limits.max_encoded_bytes,
                observed: metadata.len(),
            });
        }
        let file = fs::File::open(path).map_err(|source| StateError::Io {
            path: path.to_path_buf(),
            stage: "open",
            source,
        })?;
        let mut bytes = Vec::new();
        file.take(self.limits.max_encoded_bytes.saturating_add(1))
            .read_to_end(&mut bytes)
            .map_err(|source| StateError::Io {
                path: path.to_path_buf(),
                stage: "read",
                source,
            })?;
        if bytes.len() as u64 > self.limits.max_encoded_bytes {
            return Err(StateError::SizeCap {
                limit: self.limits.max_encoded_bytes,
                observed: bytes.len() as u64,
            });
        }
        self.read_bytes(&bytes).map_err(|error| match error {
            StateError::Decode { message } => StateError::Decode {
                message: format!("{}: {message}", path.display()),
            },
            StateError::TrailingBytes => StateError::Decode {
                message: format!("{}: trailing bytes after the document", path.display()),
            },
            other => other,
        })
    }

    /// Decodes and validates one `.mcs` byte slice.
    ///
    /// # Errors
    ///
    /// Returns a size, decode, format/version, trailing-byte, or semantic validation error.
    pub fn read_bytes(&self, bytes: &[u8]) -> Result<McsState, StateError> {
        if bytes.len() as u64 > self.limits.max_encoded_bytes {
            return Err(StateError::SizeCap {
                limit: self.limits.max_encoded_bytes,
                observed: bytes.len() as u64,
            });
        }

        let header: McsHeader =
            rmp_serde::from_slice(bytes).map_err(|error| StateError::Decode {
                message: error.to_string(),
            })?;
        if header.format != MCS_FORMAT {
            return Err(StateError::Format {
                found: header.format,
            });
        }
        if header.format_version != MCS_FORMAT_VERSION {
            return Err(StateError::UnsupportedVersion {
                found: header.format_version,
                supported: MCS_FORMAT_VERSION,
            });
        }

        let mut cursor = Cursor::new(bytes);
        let mut deserializer = rmp_serde::Deserializer::new(&mut cursor);
        let state =
            McsState::deserialize(&mut deserializer).map_err(|error| StateError::Decode {
                message: error.to_string(),
            })?;
        if cursor.position() != bytes.len() as u64 {
            return Err(StateError::TrailingBytes);
        }
        state.validate()?;
        Ok(state)
    }
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct McsHeader {
    format: String,
    format_version: u32,
}
