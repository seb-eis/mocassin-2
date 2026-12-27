// SPDX-License-Identifier: MIT

//! Versioned extension ABI v1, safe built-in trait/host/runner, config/path policy, and native loader.
//!
//! The canonical C header is `include/mocassin_extension.h`. The crate defines the C ABI types, the Rust
//! [`Extension`] trait for built-ins, [`ExtensionRunner`]/[`ExtensionSession`] lifecycle orchestration,
//! [`ExtensionHostView`] host access types, and the native loader. All C calls are wrapped in
//! `catch_unwind`; host callback trampolines catch panics and return error codes. Extensions are full-trust
//! in-process code (ADR 0014 and ADR 0021).

#![forbid(unsafe_op_in_unsafe_fn)]

mod abi;
mod config;
mod error;
mod host;
mod path_policy;
mod platform;
mod runner;

pub use abi::{
    EXTENSION_STRING_MAX_BYTES, HostV1Field, MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE,
    MOCASSIN_CYCLE_OUTCOME_ACCEPTED, MOCASSIN_CYCLE_OUTCOME_END_UNSTABLE,
    MOCASSIN_CYCLE_OUTCOME_REJECTED, MOCASSIN_CYCLE_OUTCOME_SITE_BLOCKED,
    MOCASSIN_CYCLE_OUTCOME_SKIPPED, MOCASSIN_CYCLE_OUTCOME_START_UNSTABLE,
    MOCASSIN_CYCLE_OUTCOME_UNKNOWN, MOCASSIN_EXTENSION_ABI_VERSION,
    MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT, MOCASSIN_EXTENSION_ERR_UNAVAILABLE,
    MOCASSIN_EXTENSION_OK, MOCASSIN_JOB_INFO_V1_MIN_SIZE, MOCASSIN_KIND_KMC, MOCASSIN_KIND_MMC,
    MOCASSIN_LOG_DEBUG, MOCASSIN_LOG_ERROR, MOCASSIN_LOG_INFO, MOCASSIN_LOG_TRACE,
    MOCASSIN_LOG_WARN, MOCASSIN_PHASE_MAIN, MOCASSIN_PHASE_MMC, MOCASSIN_PHASE_PRERUN,
    MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE, MocassinAfterCycleHookFn, MocassinConfigFn,
    MocassinCountFn, MocassinCycleFactsV1, MocassinCycleHookFn, MocassinExtensionHostV1,
    MocassinExtensionV1, MocassinInitializeFn, MocassinJobInfoV1, MocassinLatticeDimensionsFn,
    MocassinLogFn, MocassinOwnsCompletionFn, MocassinParticleAtFn, MocassinReadCycleFactsFn,
    MocassinReadJobFn, MocassinReadStateFn, MocassinRequestCompletionFn,
    MocassinRequestStateSaveFn, MocassinSetAcceptanceScaleFn, MocassinSimulationStateV1,
    host_field_offset, host_field_size, host_has_field,
};
pub use config::{
    ConfigError, ConfigSource, MAX_CONFIG_BYTES, MIN_CONFIG_BYTES, SelectedConfig,
    parse_config_map, select_effective_config, validate_config, validate_config_keys,
};
pub use error::ExtensionError;
pub use host::{
    ExtensionCycleFacts, ExtensionCycleOutcome, ExtensionHost, ExtensionHostView,
    ExtensionJobMetadata, ExtensionPhase, ExtensionSimulationKind, ExtensionState,
    HostOperationError, LogLevel,
};
pub use path_policy::{platform_suffix, validate_extension_path};
pub use runner::{Extension, ExtensionRunner, ExtensionSession, NativeExtension, load_native};
