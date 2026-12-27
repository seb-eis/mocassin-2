// SPDX-License-Identifier: MIT

//! The MMC error contract and its exit-code mapping.

use mocassin_extension::ExtensionError;
use mocassin_types::ExitCode;

use crate::context::ContextError;

use super::sink::MmcStateSinkError;

/// A failure while constructing or running the MMC cycle engine.
///
/// A context data/numerical error is delegated unchanged. A zero-selectable state is a model/data error; an
/// engine invariant is exit 13; a state-sink failure is exit 16.
#[derive(Debug, thiserror::Error)]
pub enum MmcError {
    /// A Step 14 context or Step 15 energy error (exit 12 or 13).
    ///
    /// The MMC cycle and run do not poll cancellation, so `ContextError::Cancelled` (exit 15) is
    /// initialization-only and is not reachable from this engine; the delegation is retained for type
    /// completeness.
    #[error(transparent)]
    Context(#[from] ContextError),
    /// No MMC direction is selectable before a cycle or after a state change (exit 12).
    #[error("the MMC job has no selectable exchange directions")]
    NoSelectableDirections,
    /// The engine's own internal invariant (exit 13).
    #[error("MMC invariant violated: {what}")]
    Invariant {
        /// The invariant that failed.
        what: &'static str,
    },
    /// The caller's state sink failed (exit 16).
    #[error("MMC state sink: {0}")]
    StateSink(#[from] MmcStateSinkError),
    /// An extension failed, panicked, or returned non-zero (exit 17).
    #[error(transparent)]
    Extension(#[from] ExtensionError),
}

impl MmcError {
    /// Returns the canonical solver process exit code for this error.
    #[must_use]
    pub const fn exit_code(&self) -> ExitCode {
        match self {
            Self::Context(error) => error.exit_code(),
            Self::NoSelectableDirections => ExitCode::ModelError,
            Self::Invariant { .. } => ExitCode::InternalError,
            Self::StateSink(_) => ExitCode::IoError,
            Self::Extension(_) => ExitCode::ExtensionError,
        }
    }
}

#[cfg(test)]
mod tests {
    use mocassin_types::ExitCode;

    use super::MmcError;
    use crate::context::ContextError;

    #[test]
    fn context_errors_delegate_their_exit_code() {
        let error = MmcError::Context(ContextError::InvalidInput {
            what: "MMC direction",
            detail: "not two nodes".to_owned(),
        });
        assert_eq!(error.exit_code(), ExitCode::ModelError);
        assert_eq!(error.exit_code().code(), 12);
    }

    #[test]
    fn a_zero_selectable_state_is_a_model_error() {
        assert_eq!(
            MmcError::NoSelectableDirections.exit_code(),
            ExitCode::ModelError
        );
    }

    #[test]
    fn invariants_map_to_exit_13() {
        let error = MmcError::Invariant {
            what: "selection pool walk",
        };
        assert_eq!(error.exit_code(), ExitCode::InternalError);
        assert_eq!(error.exit_code().code(), 13);
    }

    #[test]
    fn extension_errors_map_to_exit_17() {
        let error = MmcError::Extension(mocassin_extension::ExtensionError::hook(
            "mmcfe",
            "initialize",
            "failed",
        ));
        assert_eq!(error.exit_code(), ExitCode::ExtensionError);
        assert_eq!(error.exit_code().code(), 17);
    }
}
