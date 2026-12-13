// SPDX-License-Identifier: MIT

//! Encoded-size limits for the `.mcs` reader and writer.

/// The default maximum encoded `.mcs` size a writer will produce (3.5 GiB).
pub const DEFAULT_WRITE_BYTES: u64 = 3_758_096_384;

/// The default maximum encoded `.mcs` size a reader accepts (4 GiB).
pub const DEFAULT_READ_BYTES: u64 = 4_294_967_296;

/// A configured encoded-byte limit.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct StateLimits {
    /// The maximum encoded byte count.
    pub max_encoded_bytes: u64,
}

impl StateLimits {
    /// Returns the writer default (3.5 GiB).
    #[must_use]
    pub const fn write_default() -> Self {
        Self {
            max_encoded_bytes: DEFAULT_WRITE_BYTES,
        }
    }

    /// Returns the reader default (4 GiB).
    #[must_use]
    pub const fn read_default() -> Self {
        Self {
            max_encoded_bytes: DEFAULT_READ_BYTES,
        }
    }
}

impl Default for StateLimits {
    fn default() -> Self {
        Self::read_default()
    }
}
