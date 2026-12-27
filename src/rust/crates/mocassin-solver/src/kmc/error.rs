// SPDX-License-Identifier: MIT

//! The KMC error contract and its exit-code mapping.

use mocassin_extension::ExtensionError;
use mocassin_types::ExitCode;

use crate::context::ContextError;

use super::sink::StateSinkError;

/// A failure while constructing or running the KMC engine.
///
/// A context data/numerical error is delegated unchanged. An engine invariant violation is exit 13. A state-sink
/// failure is exit 16 and stops the run without a summary.
#[derive(Debug, thiserror::Error)]
pub enum KmcError {
    /// A Step 14 context or Step 15 energy error (exit 12, 13, or 15).
    #[error(transparent)]
    Context(#[from] ContextError),
    /// The engine's own internal invariant (exit 13).
    #[error("KMC invariant violated: {what}")]
    Invariant {
        /// The invariant that failed.
        what: &'static str,
    },
    /// The state sink failed (exit 16).
    #[error("state sink failed: {0}")]
    StateSink(#[from] StateSinkError),
    /// An extension failed, panicked, or returned non-zero (exit 17).
    #[error(transparent)]
    Extension(#[from] ExtensionError),
}

impl KmcError {
    /// Returns the canonical solver process exit code for this error.
    #[must_use]
    pub const fn exit_code(&self) -> ExitCode {
        match self {
            Self::Context(error) => error.exit_code(),
            Self::Invariant { .. } => ExitCode::InternalError,
            Self::StateSink(_) => ExitCode::IoError,
            Self::Extension(_) => ExitCode::ExtensionError,
        }
    }
}

#[cfg(test)]
mod tests {
    use mocassin_types::ExitCode;

    use super::KmcError;
    use crate::context::ContextError;

    #[test]
    fn context_errors_delegate_their_exit_code() {
        let error = KmcError::Context(ContextError::InvalidInput {
            what: "rule occupation",
            detail: "particle outside the mask".to_owned(),
        });
        assert_eq!(error.exit_code(), ExitCode::ModelError);
        assert_eq!(error.exit_code().code(), 12);

        let error = KmcError::Context(ContextError::NonFiniteFactor { what: "dt" });
        assert_eq!(error.exit_code(), ExitCode::InternalError);
        assert_eq!(error.exit_code().code(), 13);
    }

    #[test]
    fn extensions_map_to_exit_17() {
        let error = KmcError::Extension(mocassin_extension::ExtensionError::hook(
            "sample",
            "initialize",
            "failed",
        ));
        assert_eq!(error.exit_code(), ExitCode::ExtensionError);
        assert_eq!(error.exit_code().code(), 17);
        assert!(error.to_string().contains("initialize"));
    }

    #[test]
    fn invariants_map_to_exit_13() {
        let error = KmcError::Invariant {
            what: "selection pool walk",
        };
        assert_eq!(error.exit_code(), ExitCode::InternalError);
        assert_eq!(error.exit_code().code(), 13);
    }
}
