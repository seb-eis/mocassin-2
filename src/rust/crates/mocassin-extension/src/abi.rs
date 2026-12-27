// SPDX-License-Identifier: MIT

//! Versioned C ABI v1 types, constants, and descriptor validation.

use core::ffi::{c_char, c_void};
use std::ffi::CStr;

/// Extension ABI major version supported by this host.
pub const MOCASSIN_EXTENSION_ABI_VERSION: u32 = 1;

/// Host callback status: success.
pub const MOCASSIN_EXTENSION_OK: i32 = 0;
/// Host callback status: invalid argument or unavailable input.
pub const MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT: i32 = 1;
/// Host callback status: operation unavailable for this engine/state.
pub const MOCASSIN_EXTENSION_ERR_UNAVAILABLE: i32 = 2;

/// Log level: error.
pub const MOCASSIN_LOG_ERROR: i32 = 0;
/// Log level: warning.
pub const MOCASSIN_LOG_WARN: i32 = 1;
/// Log level: info.
pub const MOCASSIN_LOG_INFO: i32 = 2;
/// Log level: debug.
pub const MOCASSIN_LOG_DEBUG: i32 = 3;
/// Log level: trace.
pub const MOCASSIN_LOG_TRACE: i32 = 4;

/// Simulation phase: KMC pre-run.
pub const MOCASSIN_PHASE_PRERUN: u32 = 0;
/// Simulation phase: KMC main run.
pub const MOCASSIN_PHASE_MAIN: u32 = 1;
/// Simulation phase: MMC run.
pub const MOCASSIN_PHASE_MMC: u32 = 2;

/// Simulation kind: KMC.
pub const MOCASSIN_KIND_KMC: u32 = 0;
/// Simulation kind: MMC.
pub const MOCASSIN_KIND_MMC: u32 = 1;

/// Cycle outcome: no completed cycle yet.
pub const MOCASSIN_CYCLE_OUTCOME_UNKNOWN: u32 = 0;
/// Cycle outcome: accepted.
pub const MOCASSIN_CYCLE_OUTCOME_ACCEPTED: u32 = 1;
/// Cycle outcome: rejected.
pub const MOCASSIN_CYCLE_OUTCOME_REJECTED: u32 = 2;
/// Cycle outcome: skipped.
pub const MOCASSIN_CYCLE_OUTCOME_SKIPPED: u32 = 3;
/// Cycle outcome: site blocked.
pub const MOCASSIN_CYCLE_OUTCOME_SITE_BLOCKED: u32 = 4;
/// Cycle outcome: start unstable.
pub const MOCASSIN_CYCLE_OUTCOME_START_UNSTABLE: u32 = 5;
/// Cycle outcome: end unstable.
pub const MOCASSIN_CYCLE_OUTCOME_END_UNSTABLE: u32 = 6;

/// Maximum UTF-8 byte length of an extension name or version string.
pub const EXTENSION_STRING_MAX_BYTES: usize = 64;

/// Maximum effective config or CLI config map size in bytes (256 KiB).
pub const MAX_CONFIG_BYTES: usize = 262_144;

/// Minimum valid JSON object config size in bytes (`{}`).
pub const MIN_CONFIG_BYTES: usize = 2;

/// ABI struct: current simulation state.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct MocassinSimulationStateV1 {
    /// Caller-provided struct size in bytes; the host requires the v1 minimum.
    pub size: u32,
    /// Phase: 0 pre-run, 1 main KMC, 2 MMC.
    pub phase: u32,
    /// Cumulative cycle attempts.
    pub cycles: u64,
    /// Cumulative accepted steps.
    pub mcs: u64,
    /// Phase goal.
    pub goal: u64,
    /// Simulated time in seconds.
    pub simulated_time_s: f64,
    /// Current lattice energy in electronvolts.
    pub lattice_energy_ev: f64,
}

/// Minimum `size` for a v1 `MocassinSimulationStateV1`.
pub const MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE: usize =
    core::mem::offset_of!(MocassinSimulationStateV1, lattice_energy_ev)
        + core::mem::size_of::<f64>();

/// ABI struct: facts for the completed cycle (or the most recent completed cycle).
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct MocassinCycleFactsV1 {
    /// Struct size in bytes.
    pub size: u32,
    /// Simulation kind: 0 KMC, 1 MMC.
    pub kind: u32,
    /// Cycle outcome code.
    pub outcome: u32,
    /// 1 when `delta_energy_ev` was evaluated for this cycle; otherwise 0.
    pub has_delta_energy: u32,
    /// Cumulative cycle attempts.
    pub cycles: u64,
    /// Cumulative accepted steps.
    pub mcs: u64,
    /// MMC exchange energy in electronvolts when `has_delta_energy` is 1.
    pub delta_energy_ev: f64,
    /// Lattice energy in electronvolts.
    pub lattice_energy_ev: f64,
}

/// Minimum `size` for a v1 `MocassinCycleFactsV1`.
pub const MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE: usize =
    core::mem::offset_of!(MocassinCycleFactsV1, lattice_energy_ev) + core::mem::size_of::<f64>();

/// ABI struct: immutable job metadata.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct MocassinJobInfoV1 {
    /// Caller-provided struct size in bytes.
    pub size: u32,
    /// Simulation kind: 0 KMC, 1 MMC.
    pub kind: u32,
    /// Package job id.
    pub job_id: u32,
    /// Reserved, must be zero.
    pub reserved: u32,
    /// Job target MCSP.
    pub target_mcsp: u64,
    /// Resolved temperature in kelvin.
    pub temperature_k: f64,
    /// MMC break tolerance; 0.0 when unset/zero.
    pub break_tolerance: f64,
    /// Borrowed model signature string.
    pub model_signature: *const c_char,
    /// Borrowed seed hash string.
    pub seed_hash: *const c_char,
    /// Borrowed UTF-8 shard directory path.
    pub shard_dir: *const c_char,
    /// Borrowed job prefix string.
    pub job_prefix: *const c_char,
}

/// Minimum `size` for a v1 `MocassinJobInfoV1`.
pub const MOCASSIN_JOB_INFO_V1_MIN_SIZE: usize =
    core::mem::offset_of!(MocassinJobInfoV1, job_prefix) + core::mem::size_of::<*const c_char>();

/// Initialize hook function pointer type.
pub type MocassinInitializeFn = unsafe extern "C" fn(
    host: *mut MocassinExtensionHostV1,
    config: *const u8,
    config_len: usize,
) -> i32;
/// Cycle hook function pointer type.
pub type MocassinCycleHookFn = unsafe extern "C" fn(host: *mut MocassinExtensionHostV1) -> i32;
/// After-cycle hook function pointer type.
pub type MocassinAfterCycleHookFn = unsafe extern "C" fn(
    host: *mut MocassinExtensionHostV1,
    facts: *const MocassinCycleFactsV1,
) -> i32;

/// ABI descriptor returned by `mocassin_extension_entry`.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct MocassinExtensionV1 {
    /// ABI version; must be 1 and is read first.
    pub abi_version: u32,
    /// Nullable extension name pointer (required non-null UTF-8, 1..=64 bytes).
    pub name: *const c_char,
    /// Nullable extension version pointer (required non-null UTF-8, 1..=64 bytes).
    pub version: *const c_char,
    /// Required initialize hook.
    pub initialize: Option<MocassinInitializeFn>,
    /// Optional before-cycle hook.
    pub before_cycle: Option<MocassinCycleHookFn>,
    /// Optional after-cycle hook with cycle facts.
    pub after_cycle: Option<MocassinAfterCycleHookFn>,
    /// Optional before-block hook.
    pub before_block: Option<MocassinCycleHookFn>,
    /// Optional after-block hook.
    pub after_block: Option<MocassinCycleHookFn>,
    /// Optional finalize hook.
    pub finalize: Option<MocassinCycleHookFn>,
}

/// Host callback for extension logging.
pub type MocassinLogFn =
    unsafe extern "C" fn(user_data: *mut c_void, level: i32, message: *const c_char);
/// Host callback for reading the current extension config.
pub type MocassinConfigFn = unsafe extern "C" fn(
    user_data: *mut c_void,
    out_data: *mut *const u8,
    out_len: *mut usize,
) -> i32;
/// Host callback for environment count.
pub type MocassinCountFn = unsafe extern "C" fn(user_data: *mut c_void) -> u32;
/// Host callback for lattice dimensions.
pub type MocassinLatticeDimensionsFn =
    unsafe extern "C" fn(user_data: *mut c_void, out_dimensions: *mut u32) -> i32;
/// Host callback for reading a particle at an environment.
pub type MocassinParticleAtFn =
    unsafe extern "C" fn(user_data: *mut c_void, environment: u32, out_particle: *mut u8) -> i32;
/// Host callback for reading simulation state.
pub type MocassinReadStateFn =
    unsafe extern "C" fn(user_data: *mut c_void, out_state: *mut MocassinSimulationStateV1) -> i32;
/// Host callback for reading job metadata.
pub type MocassinReadJobFn =
    unsafe extern "C" fn(user_data: *mut c_void, out_job: *mut MocassinJobInfoV1) -> i32;
/// Host callback for reading cycle facts.
pub type MocassinReadCycleFactsFn =
    unsafe extern "C" fn(user_data: *mut c_void, out_facts: *mut MocassinCycleFactsV1) -> i32;
/// Host callback for requesting a deferred state save.
pub type MocassinRequestStateSaveFn = unsafe extern "C" fn(user_data: *mut c_void) -> i32;
/// Host callback for setting the MMC acceptance scale.
pub type MocassinSetAcceptanceScaleFn =
    unsafe extern "C" fn(user_data: *mut c_void, scale: f64) -> i32;
/// Host callback for setting MMC completion ownership.
pub type MocassinOwnsCompletionFn =
    unsafe extern "C" fn(user_data: *mut c_void, enabled: u8) -> i32;
/// Host callback for requesting MMC completion.
pub type MocassinRequestCompletionFn = unsafe extern "C" fn(user_data: *mut c_void) -> i32;

/// Versioned host callback table passed to every extension hook.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct MocassinExtensionHostV1 {
    /// `sizeof(MocassinExtensionHostV1)` for this host build.
    pub size: u32,
    /// Host ABI version (1).
    pub abi_version: u32,
    /// Opaque host context passed unchanged to callbacks.
    pub user_data: *mut c_void,
    /// Logging callback (required non-null).
    pub log: Option<MocassinLogFn>,
    /// Config access callback (required non-null).
    pub config: Option<MocassinConfigFn>,
    /// Environment count callback (required non-null).
    pub environment_count: Option<MocassinCountFn>,
    /// Particle count callback (required non-null).
    pub particle_count: Option<MocassinCountFn>,
    /// Lattice dimensions callback (required non-null).
    pub lattice_dimensions: Option<MocassinLatticeDimensionsFn>,
    /// Particle-at callback (required non-null).
    pub particle_at: Option<MocassinParticleAtFn>,
    /// Read-state callback (required non-null).
    pub read_state: Option<MocassinReadStateFn>,
    /// Read-job callback (required non-null).
    pub read_job: Option<MocassinReadJobFn>,
    /// Read-cycle-facts callback (required non-null).
    pub read_cycle_facts: Option<MocassinReadCycleFactsFn>,
    /// Request-state-save callback (required non-null).
    pub request_state_save: Option<MocassinRequestStateSaveFn>,
    /// Set-acceptance-scale callback (required non-null).
    pub set_acceptance_scale: Option<MocassinSetAcceptanceScaleFn>,
    /// Owns-completion callback (required non-null).
    pub owns_completion: Option<MocassinOwnsCompletionFn>,
    /// Request-completion callback (required non-null).
    pub request_completion: Option<MocassinRequestCompletionFn>,
}

/// Field identifiers for the host-table append-only size check.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum HostV1Field {
    /// `log` callback.
    Log,
    /// `config` callback.
    Config,
    /// `environment_count` callback.
    EnvironmentCount,
    /// `particle_count` callback.
    ParticleCount,
    /// `lattice_dimensions` callback.
    LatticeDimensions,
    /// `particle_at` callback.
    ParticleAt,
    /// `read_state` callback.
    ReadState,
    /// `read_job` callback.
    ReadJob,
    /// `read_cycle_facts` callback.
    ReadCycleFacts,
    /// `request_state_save` callback.
    RequestStateSave,
    /// `set_acceptance_scale` callback.
    SetAcceptanceScale,
    /// `owns_completion` callback.
    OwnsCompletion,
    /// `request_completion` callback.
    RequestCompletion,
}

/// Returns the byte offset of a v1 host-table field.
#[must_use]
pub const fn host_field_offset(field: HostV1Field) -> usize {
    match field {
        HostV1Field::Log => core::mem::offset_of!(MocassinExtensionHostV1, log),
        HostV1Field::Config => core::mem::offset_of!(MocassinExtensionHostV1, config),
        HostV1Field::EnvironmentCount => {
            core::mem::offset_of!(MocassinExtensionHostV1, environment_count)
        }
        HostV1Field::ParticleCount => {
            core::mem::offset_of!(MocassinExtensionHostV1, particle_count)
        }
        HostV1Field::LatticeDimensions => {
            core::mem::offset_of!(MocassinExtensionHostV1, lattice_dimensions)
        }
        HostV1Field::ParticleAt => core::mem::offset_of!(MocassinExtensionHostV1, particle_at),
        HostV1Field::ReadState => core::mem::offset_of!(MocassinExtensionHostV1, read_state),
        HostV1Field::ReadJob => core::mem::offset_of!(MocassinExtensionHostV1, read_job),
        HostV1Field::ReadCycleFacts => {
            core::mem::offset_of!(MocassinExtensionHostV1, read_cycle_facts)
        }
        HostV1Field::RequestStateSave => {
            core::mem::offset_of!(MocassinExtensionHostV1, request_state_save)
        }
        HostV1Field::SetAcceptanceScale => {
            core::mem::offset_of!(MocassinExtensionHostV1, set_acceptance_scale)
        }
        HostV1Field::OwnsCompletion => {
            core::mem::offset_of!(MocassinExtensionHostV1, owns_completion)
        }
        HostV1Field::RequestCompletion => {
            core::mem::offset_of!(MocassinExtensionHostV1, request_completion)
        }
    }
}

/// Returns the byte size of a v1 host-table field.
#[must_use]
pub const fn host_field_size(field: HostV1Field) -> usize {
    match field {
        HostV1Field::Log => core::mem::size_of::<Option<MocassinLogFn>>(),
        HostV1Field::Config => core::mem::size_of::<Option<MocassinConfigFn>>(),
        HostV1Field::EnvironmentCount | HostV1Field::ParticleCount => {
            core::mem::size_of::<Option<MocassinCountFn>>()
        }
        HostV1Field::LatticeDimensions => {
            core::mem::size_of::<Option<MocassinLatticeDimensionsFn>>()
        }
        HostV1Field::ParticleAt => core::mem::size_of::<Option<MocassinParticleAtFn>>(),
        HostV1Field::ReadState => core::mem::size_of::<Option<MocassinReadStateFn>>(),
        HostV1Field::ReadJob => core::mem::size_of::<Option<MocassinReadJobFn>>(),
        HostV1Field::ReadCycleFacts => core::mem::size_of::<Option<MocassinReadCycleFactsFn>>(),
        HostV1Field::RequestStateSave => core::mem::size_of::<Option<MocassinRequestStateSaveFn>>(),
        HostV1Field::SetAcceptanceScale => {
            core::mem::size_of::<Option<MocassinSetAcceptanceScaleFn>>()
        }
        HostV1Field::OwnsCompletion => core::mem::size_of::<Option<MocassinOwnsCompletionFn>>(),
        HostV1Field::RequestCompletion => {
            core::mem::size_of::<Option<MocassinRequestCompletionFn>>()
        }
    }
}

/// Returns whether `size` covers a v1 host-table field.
#[must_use]
pub const fn host_has_field(size: u32, field: HostV1Field) -> bool {
    size as usize >= host_field_offset(field) + host_field_size(field)
}

/// Copies the v1 descriptor fields after validating the version and required fields.
#[derive(Clone, Debug)]
pub(crate) struct DescriptorInfo {
    pub(crate) name: String,
    pub(crate) version: String,
    pub(crate) initialize: MocassinInitializeFn,
    pub(crate) before_cycle: Option<MocassinCycleHookFn>,
    pub(crate) after_cycle: Option<MocassinAfterCycleHookFn>,
    pub(crate) before_block: Option<MocassinCycleHookFn>,
    pub(crate) after_block: Option<MocassinCycleHookFn>,
    pub(crate) finalize: Option<MocassinCycleHookFn>,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) enum DescriptorError {
    AbiVersion(u32),
    NullDescriptor,
    NullRequired(&'static str),
    String(&'static str, &'static str),
}

impl DescriptorError {
    pub(crate) fn summary(&self) -> String {
        match self {
            Self::AbiVersion(found) => {
                format!(
                    "incompatible extension ABI version {found}; expected {MOCASSIN_EXTENSION_ABI_VERSION}"
                )
            }
            Self::NullDescriptor => {
                "mocassin_extension_entry returned a null descriptor".to_owned()
            }
            Self::NullRequired(what) => format!("required extension field {what} is null"),
            Self::String(what, why) => format!("extension {what} is invalid: {why}"),
        }
    }
}

/// Validates a descriptor pointer. The version is checked before any other field is read.
///
/// # Safety
///
/// `ptr` must be null or point to a readable descriptor whose first field is a `u32` `abi_version`; when
/// the version is 1, the remaining descriptor fields and string pointers must be readable according to the v1
/// ABI contract.
pub(crate) unsafe fn validate_descriptor_ptr(
    ptr: *const MocassinExtensionV1,
) -> Result<DescriptorInfo, DescriptorError> {
    if ptr.is_null() {
        return Err(DescriptorError::NullDescriptor);
    }
    let abi_version = unsafe { ptr.cast::<u32>().read() };
    if abi_version != MOCASSIN_EXTENSION_ABI_VERSION {
        return Err(DescriptorError::AbiVersion(abi_version));
    }
    let descriptor = unsafe { ptr.read() };
    let name = unsafe { read_string(descriptor.name, "name")? };
    let version = unsafe { read_string(descriptor.version, "version")? };
    let Some(initialize) = descriptor.initialize else {
        return Err(DescriptorError::NullRequired("initialize"));
    };
    Ok(DescriptorInfo {
        name,
        version,
        initialize,
        before_cycle: descriptor.before_cycle,
        after_cycle: descriptor.after_cycle,
        before_block: descriptor.before_block,
        after_block: descriptor.after_block,
        finalize: descriptor.finalize,
    })
}

unsafe fn read_string(ptr: *const c_char, what: &'static str) -> Result<String, DescriptorError> {
    if ptr.is_null() {
        return Err(DescriptorError::NullRequired(what));
    }
    let bytes = unsafe { CStr::from_ptr(ptr) }.to_bytes();
    if bytes.is_empty() || bytes.len() > EXTENSION_STRING_MAX_BYTES {
        return Err(DescriptorError::String(what, "length must be 1..=64 bytes"));
    }
    let value = core::str::from_utf8(bytes)
        .map_err(|_| DescriptorError::String(what, "not valid UTF-8"))?;
    Ok(value.to_owned())
}

/// Validates a name or version string used by built-in entries.
pub(crate) fn validate_owned_string(
    value: &str,
    what: &'static str,
) -> Result<(), DescriptorError> {
    if value.is_empty() || value.len() > EXTENSION_STRING_MAX_BYTES {
        return Err(DescriptorError::String(what, "length must be 1..=64 bytes"));
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CString;
    use std::ptr;

    fn initialized() -> unsafe extern "C" fn(*mut MocassinExtensionHostV1, *const u8, usize) -> i32
    {
        unsafe extern "C" fn init(_: *mut MocassinExtensionHostV1, _: *const u8, _: usize) -> i32 {
            0
        }
        init
    }

    #[test]
    fn abi_layout_matches_v1_offsets_pointer_width_and_size_fields_first() {
        assert_eq!(core::mem::offset_of!(MocassinExtensionV1, abi_version), 0);
        assert_eq!(core::mem::offset_of!(MocassinSimulationStateV1, size), 0);
        assert_eq!(core::mem::offset_of!(MocassinCycleFactsV1, size), 0);
        assert_eq!(core::mem::offset_of!(MocassinJobInfoV1, size), 0);
        assert_eq!(core::mem::offset_of!(MocassinExtensionHostV1, size), 0);
        assert_eq!(
            core::mem::offset_of!(MocassinExtensionHostV1, abi_version),
            core::mem::size_of::<u32>()
        );
        assert_eq!(
            MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE,
            core::mem::size_of::<MocassinSimulationStateV1>()
        );
        assert_eq!(
            MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE,
            core::mem::size_of::<MocassinCycleFactsV1>()
        );
        assert_eq!(
            MOCASSIN_JOB_INFO_V1_MIN_SIZE,
            core::mem::size_of::<MocassinJobInfoV1>()
        );
        assert!(host_has_field(
            core::mem::size_of::<MocassinExtensionHostV1>() as u32,
            HostV1Field::RequestCompletion
        ));
        assert!(!host_has_field(
            core::mem::offset_of!(MocassinExtensionHostV1, request_completion) as u32,
            HostV1Field::RequestCompletion
        ));
    }

    #[test]
    fn abi_version_major_is_checked_before_other_fields() {
        let descriptor = MocassinExtensionV1 {
            abi_version: 2,
            name: ptr::null(),
            version: ptr::null(),
            initialize: None,
            before_cycle: None,
            after_cycle: None,
            before_block: None,
            after_block: None,
            finalize: None,
        };
        let error = unsafe { validate_descriptor_ptr(&descriptor) }.expect_err("major 2 rejected");
        assert_eq!(error, DescriptorError::AbiVersion(2));
        assert!(error.summary().contains("expected 1"));

        let null = unsafe { validate_descriptor_ptr(ptr::null()) }.expect_err("null rejected");
        assert_eq!(null, DescriptorError::NullDescriptor);
    }

    #[test]
    fn descriptor_required_optional_fields_and_strings_validate() {
        let name = CString::new("sample").expect("name");
        let version = CString::new("1.0").expect("version");
        let good = MocassinExtensionV1 {
            abi_version: 1,
            name: name.as_ptr(),
            version: version.as_ptr(),
            initialize: Some(initialized()),
            before_cycle: None,
            after_cycle: None,
            before_block: None,
            after_block: None,
            finalize: None,
        };
        let info = unsafe { validate_descriptor_ptr(&good) }.expect("valid");
        assert_eq!(info.name, "sample");
        assert_eq!(info.version, "1.0");
        assert!(info.before_cycle.is_none());
        assert!(info.finalize.is_none());

        let mut bad = good;
        bad.initialize = None;
        assert_eq!(
            unsafe { validate_descriptor_ptr(&bad) }.expect_err("init required"),
            DescriptorError::NullRequired("initialize")
        );
        let empty = CString::new("").expect("empty");
        let mut bad_name = good;
        bad_name.name = empty.as_ptr();
        assert!(matches!(
            unsafe { validate_descriptor_ptr(&bad_name) },
            Err(DescriptorError::String("name", _))
        ));
        let mut null_name = good;
        null_name.name = ptr::null();
        assert_eq!(
            unsafe { validate_descriptor_ptr(&null_name) }.expect_err("name non-null"),
            DescriptorError::NullRequired("name")
        );
        let long = CString::new("x".repeat(65)).expect("long");
        let mut long_name = good;
        long_name.name = long.as_ptr();
        assert!(matches!(
            unsafe { validate_descriptor_ptr(&long_name) },
            Err(DescriptorError::String("name", _))
        ));
        let invalid_utf8 = [0xff_u8, 0];
        let mut bad_utf8 = good;
        bad_utf8.name = invalid_utf8.as_ptr().cast::<c_char>();
        assert!(matches!(
            unsafe { validate_descriptor_ptr(&bad_utf8) },
            Err(DescriptorError::String("name", _))
        ));
    }
}
