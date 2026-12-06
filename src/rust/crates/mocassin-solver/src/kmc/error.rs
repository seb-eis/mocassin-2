// SPDX-License-Identifier: MIT

//! The KMC error contract and its exit-code mapping.

use mocassin_types::ExitCode;

use crate::context::ContextError;

/// A failure while constructing or running the KMC engine.
///
/// A context data/numerical error is delegated unchanged. An engine invariant violation is exit 13. The
/// state-sink variant arrives with the Step 16/18 persistence seam; slice 1 has no sink.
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
}

impl KmcError {
    /// Returns the canonical solver process exit code for this error.
    #[must_use]
    pub const fn exit_code(&self) -> ExitCode {
        match self {
            Self::Context(error) => error.exit_code(),
            Self::Invariant { .. } => ExitCode::InternalError,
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
    fn invariants_map_to_exit_13() {
        let error = KmcError::Invariant {
            what: "selection pool walk",
        };
        assert_eq!(error.exit_code(), ExitCode::InternalError);
        assert_eq!(error.exit_code().code(), 13);
    }
}
