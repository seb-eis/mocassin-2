// SPDX-License-Identifier: MIT

//! Host access types, safe Rust host wrapper, and C callback trampolines.

use core::ffi::{c_char, c_void};
use std::ffi::{CStr, CString};
use std::path::{Path, PathBuf};
use std::sync::OnceLock;

use crate::abi::{
    MAX_CONFIG_BYTES, MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE, MOCASSIN_CYCLE_OUTCOME_ACCEPTED,
    MOCASSIN_CYCLE_OUTCOME_END_UNSTABLE, MOCASSIN_CYCLE_OUTCOME_REJECTED,
    MOCASSIN_CYCLE_OUTCOME_SITE_BLOCKED, MOCASSIN_CYCLE_OUTCOME_SKIPPED,
    MOCASSIN_CYCLE_OUTCOME_START_UNSTABLE, MOCASSIN_CYCLE_OUTCOME_UNKNOWN,
    MOCASSIN_EXTENSION_ABI_VERSION, MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT,
    MOCASSIN_EXTENSION_ERR_UNAVAILABLE, MOCASSIN_EXTENSION_OK, MOCASSIN_JOB_INFO_V1_MIN_SIZE,
    MOCASSIN_LOG_DEBUG, MOCASSIN_LOG_ERROR, MOCASSIN_LOG_TRACE, MOCASSIN_LOG_WARN,
    MOCASSIN_PHASE_MAIN, MOCASSIN_PHASE_MMC, MOCASSIN_PHASE_PRERUN,
    MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE, MocassinCycleFactsV1, MocassinExtensionHostV1,
    MocassinJobInfoV1, MocassinSimulationStateV1,
};

/// Extension log severity.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum LogLevel {
    /// Error level.
    Error,
    /// Warning level.
    Warn,
    /// Informational level.
    Info,
    /// Debug level.
    Debug,
    /// Trace level.
    Trace,
}

impl LogLevel {
    fn from_i32(value: i32) -> Self {
        match value {
            MOCASSIN_LOG_ERROR => Self::Error,
            MOCASSIN_LOG_WARN => Self::Warn,
            MOCASSIN_LOG_DEBUG => Self::Debug,
            MOCASSIN_LOG_TRACE => Self::Trace,
            _ => Self::Info,
        }
    }
}

/// Simulation kind exposed to extensions.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ExtensionSimulationKind {
    /// Kinetic Monte Carlo.
    Kmc,
    /// Metropolis Monte Carlo.
    Mmc,
}

impl ExtensionSimulationKind {
    fn to_u32(self) -> u32 {
        match self {
            Self::Kmc => 0,
            Self::Mmc => 1,
        }
    }
}

/// Simulation phase exposed in state snapshots.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ExtensionPhase {
    /// KMC pre-run.
    Prerun,
    /// KMC main run.
    Main,
    /// MMC run.
    Mmc,
}

impl ExtensionPhase {
    fn to_u32(self) -> u32 {
        match self {
            Self::Prerun => MOCASSIN_PHASE_PRERUN,
            Self::Main => MOCASSIN_PHASE_MAIN,
            Self::Mmc => MOCASSIN_PHASE_MMC,
        }
    }
}

/// Cycle outcome exposed in cycle facts.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ExtensionCycleOutcome {
    /// No completed cycle yet.
    Unknown,
    /// Accepted.
    Accepted,
    /// Rejected.
    Rejected,
    /// Skipped.
    Skipped,
    /// Site blocked.
    SiteBlocked,
    /// Start unstable.
    StartUnstable,
    /// End unstable.
    EndUnstable,
}

impl ExtensionCycleOutcome {
    fn to_u32(self) -> u32 {
        match self {
            Self::Unknown => MOCASSIN_CYCLE_OUTCOME_UNKNOWN,
            Self::Accepted => MOCASSIN_CYCLE_OUTCOME_ACCEPTED,
            Self::Rejected => MOCASSIN_CYCLE_OUTCOME_REJECTED,
            Self::Skipped => MOCASSIN_CYCLE_OUTCOME_SKIPPED,
            Self::SiteBlocked => MOCASSIN_CYCLE_OUTCOME_SITE_BLOCKED,
            Self::StartUnstable => MOCASSIN_CYCLE_OUTCOME_START_UNSTABLE,
            Self::EndUnstable => MOCASSIN_CYCLE_OUTCOME_END_UNSTABLE,
        }
    }
}

/// Snapshot of the current simulation state.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct ExtensionState {
    /// Current phase.
    pub phase: ExtensionPhase,
    /// Cumulative cycle attempts.
    pub cycles: u64,
    /// Cumulative accepted steps.
    pub mcs: u64,
    /// Current phase goal.
    pub goal: u64,
    /// Simulated time in seconds.
    pub simulated_time_s: f64,
    /// Lattice energy in electronvolts.
    pub lattice_energy_ev: f64,
}

/// Facts for the most recently completed cycle.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct ExtensionCycleFacts {
    /// Simulation kind.
    pub kind: ExtensionSimulationKind,
    /// Cycle outcome.
    pub outcome: ExtensionCycleOutcome,
    /// Whether `delta_energy_ev` was evaluated.
    pub has_delta_energy: bool,
    /// MMC exchange energy `Δ = S2 - S0` converted to electronvolts (`delta_kt * kt_ev`).
    pub delta_energy_ev: f64,
    /// Cumulative cycle attempts.
    pub cycles: u64,
    /// Cumulative accepted steps.
    pub mcs: u64,
    /// Lattice energy in electronvolts.
    pub lattice_energy_ev: f64,
}

/// Immutable job metadata exposed to extensions.
#[derive(Debug)]
pub struct ExtensionJobMetadata {
    /// Package job id.
    pub job_id: u32,
    /// Simulation kind.
    pub kind: ExtensionSimulationKind,
    /// Model signature string.
    pub model_signature: String,
    /// Resolved temperature in kelvin.
    pub temperature_k: f64,
    /// MMC break tolerance; 0.0 when unset/zero.
    pub break_tolerance: f64,
    /// Job target MCSP.
    pub target_mcsp: u64,
    /// Effective seed hash (64 lowercase hex).
    pub seed_hash: String,
    /// Resolved shard directory.
    pub shard_dir: PathBuf,
    /// Zero-padded job prefix.
    pub job_prefix: String,
    c_strings: OnceLock<Option<JobInfoCStrings>>,
}

#[derive(Debug)]
struct JobInfoCStrings {
    model_signature: CString,
    seed_hash: CString,
    shard_dir: CString,
    job_prefix: CString,
}

impl ExtensionJobMetadata {
    /// Creates validated job metadata for one extension run.
    #[allow(clippy::too_many_arguments)]
    #[must_use]
    pub fn new(
        job_id: u32,
        kind: ExtensionSimulationKind,
        model_signature: String,
        temperature_k: f64,
        break_tolerance: f64,
        target_mcsp: u64,
        seed_hash: String,
        shard_dir: PathBuf,
        job_prefix: String,
    ) -> Self {
        Self {
            job_id,
            kind,
            model_signature,
            temperature_k,
            break_tolerance,
            target_mcsp,
            seed_hash,
            shard_dir,
            job_prefix,
            c_strings: OnceLock::new(),
        }
    }

    fn ffi_strings(&self) -> Option<&JobInfoCStrings> {
        self.c_strings
            .get_or_init(|| {
                let shard_text = self.shard_dir.to_str()?;
                let model_signature = CString::new(self.model_signature.as_str()).ok()?;
                let seed_hash = CString::new(self.seed_hash.as_str()).ok()?;
                let shard_dir = CString::new(shard_text).ok()?;
                let job_prefix = CString::new(self.job_prefix.as_str()).ok()?;
                Some(JobInfoCStrings {
                    model_signature,
                    seed_hash,
                    shard_dir,
                    job_prefix,
                })
            })
            .as_ref()
    }

    /// Returns the resolved shard directory.
    #[must_use]
    pub fn shard_path(&self) -> &Path {
        &self.shard_dir
    }
}

/// Error from a host operation callback.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum HostOperationError {
    /// The argument was invalid for the operation.
    InvalidArgument,
    /// The operation is unavailable for this engine/state.
    Unavailable,
}

impl HostOperationError {
    pub(crate) fn code(self) -> i32 {
        match self {
            Self::InvalidArgument => MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT,
            Self::Unavailable => MOCASSIN_EXTENSION_ERR_UNAVAILABLE,
        }
    }
}

/// Solver-side host state interface implemented by the KMC host (19C), MMC host (19D), and tests.
pub trait ExtensionHostView {
    /// Logs one message attributed to `extension`.
    fn log(&mut self, extension: &str, level: LogLevel, message: &str);
    /// Returns the number of absolute environments.
    fn environment_count(&self) -> u32;
    /// Returns the compiled particle count.
    fn particle_count(&self) -> u32;
    /// Returns `[a, b, c, positions_per_cell]`.
    fn lattice_dimensions(&self) -> [u32; 4];
    /// Returns the current particle at an absolute environment index.
    fn particle_at(&self, environment: u32) -> Option<u8>;
    /// Returns the current state snapshot.
    fn state(&self) -> ExtensionState;
    /// Returns immutable job metadata.
    fn job_metadata(&self) -> &ExtensionJobMetadata;
    /// Returns the latest completed cycle facts (or current counters/energy before the first cycle).
    fn cycle_facts(&self) -> ExtensionCycleFacts;
    /// Requests a deferred state save.
    fn request_state_save(&mut self) -> Result<(), HostOperationError>;
    /// Sets the MMC acceptance scale (MMC only).
    fn set_acceptance_scale(&mut self, scale: f64) -> Result<(), HostOperationError>;
    /// Sets MMC completion ownership (MMC only).
    fn owns_completion(&mut self, enabled: bool) -> Result<(), HostOperationError>;
    /// Requests MMC completion (MMC only; requires ownership).
    fn request_completion(&mut self) -> Result<(), HostOperationError>;
}

/// Safe host access wrapper passed to a built-in extension hook.
pub struct ExtensionHost<'a> {
    view: &'a mut dyn ExtensionHostView,
    extension: &'a str,
    config: &'a [u8],
}

impl<'a> ExtensionHost<'a> {
    pub(crate) fn new(
        view: &'a mut dyn ExtensionHostView,
        extension: &'a str,
        config: &'a [u8],
    ) -> Self {
        Self {
            view,
            extension,
            config,
        }
    }

    /// Logs a message through the host at the given level.
    pub fn log(&mut self, level: LogLevel, message: &str) {
        self.view.log(self.extension, level, message);
    }

    /// Returns the extension's effective config bytes, borrowed for the current hook/call only.
    #[must_use]
    pub fn config(&self) -> &[u8] {
        self.config
    }

    /// Returns the number of absolute environments.
    #[must_use]
    pub fn environment_count(&self) -> u32 {
        self.view.environment_count()
    }

    /// Returns the compiled particle count.
    #[must_use]
    pub fn particle_count(&self) -> u32 {
        self.view.particle_count()
    }

    /// Returns `[a, b, c, positions_per_cell]`.
    #[must_use]
    pub fn lattice_dimensions(&self) -> [u32; 4] {
        self.view.lattice_dimensions()
    }

    /// Returns the particle at an absolute environment index.
    #[must_use]
    pub fn particle_at(&self, environment: u32) -> Option<u8> {
        self.view.particle_at(environment)
    }

    /// Returns the current state snapshot.
    #[must_use]
    pub fn state(&self) -> ExtensionState {
        self.view.state()
    }

    /// Returns the immutable job metadata.
    #[must_use]
    pub fn job_metadata(&self) -> &ExtensionJobMetadata {
        self.view.job_metadata()
    }

    /// Returns the latest completed cycle facts.
    #[must_use]
    pub fn cycle_facts(&self) -> ExtensionCycleFacts {
        self.view.cycle_facts()
    }

    /// Requests a deferred state save.
    ///
    /// # Errors
    ///
    /// Returns [`HostOperationError::Unavailable`] when saving is disabled.
    pub fn request_state_save(&mut self) -> Result<(), HostOperationError> {
        self.view.request_state_save()
    }

    /// Sets the MMC acceptance scale.
    ///
    /// # Errors
    ///
    /// Returns [`HostOperationError::InvalidArgument`] for negative/non-finite values or
    /// [`HostOperationError::Unavailable`] in KMC.
    pub fn set_acceptance_scale(&mut self, scale: f64) -> Result<(), HostOperationError> {
        self.view.set_acceptance_scale(scale)
    }

    /// Sets MMC completion ownership.
    ///
    /// # Errors
    ///
    /// Returns [`HostOperationError::Unavailable`] in KMC.
    pub fn owns_completion(&mut self, enabled: bool) -> Result<(), HostOperationError> {
        self.view.owns_completion(enabled)
    }

    /// Requests MMC completion (requires ownership).
    ///
    /// # Errors
    ///
    /// Returns [`HostOperationError::InvalidArgument`] without ownership or
    /// [`HostOperationError::Unavailable`] in KMC/finalize.
    pub fn request_completion(&mut self) -> Result<(), HostOperationError> {
        self.view.request_completion()
    }
}

/// Per-hook stack context referenced by the C `user_data` pointer.
pub(crate) struct HostCallContext<'a> {
    view: &'a mut dyn ExtensionHostView,
    config_ptr: *const u8,
    config_len: usize,
    extension_ptr: *const u8,
    extension_len: usize,
}

impl<'a> HostCallContext<'a> {
    pub(crate) fn new(view: &'a mut dyn ExtensionHostView, config: &[u8], extension: &str) -> Self {
        Self {
            view,
            config_ptr: config.as_ptr(),
            config_len: config.len(),
            extension_ptr: extension.as_ptr(),
            extension_len: extension.len(),
        }
    }

    fn view(&mut self) -> &mut dyn ExtensionHostView {
        self.view
    }

    fn config(&self) -> &[u8] {
        if self.config_ptr.is_null() || self.config_len == 0 {
            &[]
        } else {
            // SAFETY: the config slice is borrowed for the duration of the hook call.
            unsafe { core::slice::from_raw_parts(self.config_ptr, self.config_len) }
        }
    }
}

unsafe fn context_mut<'a>(user_data: *mut c_void) -> &'a mut HostCallContext<'a> {
    // SAFETY: callbacks receive `user_data` pointing to the stack `HostCallContext` created for this hook.
    unsafe { &mut *user_data.cast::<HostCallContext<'a>>() }
}

fn guard_status(
    user_data: *mut c_void,
    callback: impl FnOnce(&mut HostCallContext<'_>) -> i32,
) -> i32 {
    std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        if user_data.is_null() {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        let context = unsafe { context_mut(user_data) };
        callback(context)
    }))
    .unwrap_or(MOCASSIN_EXTENSION_ERR_UNAVAILABLE)
}

unsafe extern "C" fn callback_log(user_data: *mut c_void, level: i32, message: *const c_char) {
    let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        if user_data.is_null() || message.is_null() {
            return;
        }
        // SAFETY: `user_data` is the active hook's stack context and `message` is a NUL-terminated C string
        // according to the ABI contract (trust boundary for invalid pointers).
        let context = unsafe { context_mut(user_data) };
        let bytes = unsafe { CStr::from_ptr(message) }.to_bytes();
        let level = LogLevel::from_i32(level);
        let Ok(text) = core::str::from_utf8(bytes) else {
            let name = unsafe {
                core::slice::from_raw_parts(context.extension_ptr, context.extension_len)
            };
            let name = core::str::from_utf8(name).unwrap_or("");
            context.view().log(
                name,
                LogLevel::Warn,
                "extension log message was not valid UTF-8",
            );
            return;
        };
        let name_bytes =
            unsafe { core::slice::from_raw_parts(context.extension_ptr, context.extension_len) };
        let name = core::str::from_utf8(name_bytes).unwrap_or("");
        if text.len() > 4096 {
            let mut end = 4096;
            while end > 0 && !text.is_char_boundary(end) {
                end -= 1;
            }
            let truncated = format!("{}... (truncated)", &text[..end]);
            context.view().log(name, level, &truncated);
        } else {
            context.view().log(name, level, text);
        }
    }));
}

unsafe extern "C" fn callback_config(
    user_data: *mut c_void,
    out_data: *mut *const u8,
    out_len: *mut usize,
) -> i32 {
    guard_status(user_data, |context| {
        if out_data.is_null() || out_len.is_null() {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        let config = context.config();
        if config.is_empty() || config.len() > MAX_CONFIG_BYTES {
            return MOCASSIN_EXTENSION_ERR_UNAVAILABLE;
        }
        // SAFETY: non-null out pointers were checked above.
        unsafe {
            *out_data = config.as_ptr();
            *out_len = config.len();
        }
        MOCASSIN_EXTENSION_OK
    })
}

unsafe extern "C" fn callback_environment_count(user_data: *mut c_void) -> u32 {
    std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        if user_data.is_null() {
            return 0;
        }
        let context = unsafe { context_mut(user_data) };
        context.view().environment_count()
    }))
    .unwrap_or(0)
}

unsafe extern "C" fn callback_particle_count(user_data: *mut c_void) -> u32 {
    std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        if user_data.is_null() {
            return 0;
        }
        let context = unsafe { context_mut(user_data) };
        context.view().particle_count()
    }))
    .unwrap_or(0)
}

unsafe extern "C" fn callback_lattice_dimensions(
    user_data: *mut c_void,
    out_dimensions: *mut u32,
) -> i32 {
    guard_status(user_data, |context| {
        if out_dimensions.is_null() {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        let dimensions = context.view().lattice_dimensions();
        // SAFETY: the caller supplies space for 4 u32 values.
        unsafe {
            core::ptr::copy_nonoverlapping(dimensions.as_ptr(), out_dimensions, 4);
        }
        MOCASSIN_EXTENSION_OK
    })
}

unsafe extern "C" fn callback_particle_at(
    user_data: *mut c_void,
    environment: u32,
    out_particle: *mut u8,
) -> i32 {
    guard_status(user_data, |context| {
        if out_particle.is_null() {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        match context.view().particle_at(environment) {
            Some(particle) => {
                // SAFETY: out_particle was checked non-null.
                unsafe {
                    *out_particle = particle;
                }
                MOCASSIN_EXTENSION_OK
            }
            None => MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT,
        }
    })
}

unsafe fn write_prefix<T>(out: *mut T, value: &T, output_size: usize) {
    debug_assert!(output_size <= core::mem::size_of::<T>());
    // SAFETY: `output_size <= size_of::<T>()` and the caller guarantees `output_size` writable bytes
    // start at `out`; `value` is a live local whose prefix is copied.
    unsafe {
        core::ptr::copy_nonoverlapping(
            core::ptr::from_ref(value).cast::<u8>(),
            out.cast::<u8>(),
            output_size,
        );
    }
}

unsafe extern "C" fn callback_read_state(
    user_data: *mut c_void,
    out_state: *mut MocassinSimulationStateV1,
) -> i32 {
    guard_status(user_data, |context| {
        if out_state.is_null() {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        // SAFETY: the extension initializes the size field of the output struct.
        let input_size = unsafe { (*out_state).size } as usize;
        if input_size < MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        let state = context.view().state();
        let output_size = input_size.min(core::mem::size_of::<MocassinSimulationStateV1>());
        let value = MocassinSimulationStateV1 {
            size: output_size as u32,
            phase: state.phase.to_u32(),
            cycles: state.cycles,
            mcs: state.mcs,
            goal: state.goal,
            simulated_time_s: state.simulated_time_s,
            lattice_energy_ev: state.lattice_energy_ev,
        };
        // SAFETY: the caller supplied `input_size` writable bytes and `output_size <= input_size`.
        unsafe {
            write_prefix(out_state, &value, output_size);
        }
        MOCASSIN_EXTENSION_OK
    })
}

unsafe extern "C" fn callback_read_job(
    user_data: *mut c_void,
    out_job: *mut MocassinJobInfoV1,
) -> i32 {
    guard_status(user_data, |context| {
        if out_job.is_null() {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        // SAFETY: the extension initializes the size field of the output struct.
        let input_size = unsafe { (*out_job).size } as usize;
        if input_size < MOCASSIN_JOB_INFO_V1_MIN_SIZE {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        let metadata = context.view().job_metadata();
        let Some(strings) = metadata.ffi_strings() else {
            return MOCASSIN_EXTENSION_ERR_UNAVAILABLE;
        };
        let output_size = input_size.min(core::mem::size_of::<MocassinJobInfoV1>());
        let value = MocassinJobInfoV1 {
            size: output_size as u32,
            kind: metadata.kind.to_u32(),
            job_id: metadata.job_id,
            reserved: 0,
            target_mcsp: metadata.target_mcsp,
            temperature_k: metadata.temperature_k,
            break_tolerance: metadata.break_tolerance,
            model_signature: strings.model_signature.as_ptr(),
            seed_hash: strings.seed_hash.as_ptr(),
            shard_dir: strings.shard_dir.as_ptr(),
            job_prefix: strings.job_prefix.as_ptr(),
        };
        // SAFETY: the caller supplied `input_size` writable bytes and `output_size <= input_size`.
        unsafe {
            write_prefix(out_job, &value, output_size);
        }
        MOCASSIN_EXTENSION_OK
    })
}

unsafe extern "C" fn callback_read_cycle_facts(
    user_data: *mut c_void,
    out_facts: *mut MocassinCycleFactsV1,
) -> i32 {
    guard_status(user_data, |context| {
        if out_facts.is_null() {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        // SAFETY: the extension initializes the size field of the output struct.
        let input_size = unsafe { (*out_facts).size } as usize;
        if input_size < MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        let facts = context.view().cycle_facts();
        let output_size = input_size.min(core::mem::size_of::<MocassinCycleFactsV1>());
        let value = MocassinCycleFactsV1 {
            size: output_size as u32,
            kind: facts.kind.to_u32(),
            outcome: facts.outcome.to_u32(),
            has_delta_energy: u32::from(facts.has_delta_energy),
            cycles: facts.cycles,
            mcs: facts.mcs,
            delta_energy_ev: facts.delta_energy_ev,
            lattice_energy_ev: facts.lattice_energy_ev,
        };
        // SAFETY: the caller supplied `input_size` writable bytes and `output_size <= input_size`.
        unsafe {
            write_prefix(out_facts, &value, output_size);
        }
        MOCASSIN_EXTENSION_OK
    })
}

unsafe extern "C" fn callback_request_state_save(user_data: *mut c_void) -> i32 {
    guard_status(user_data, |context| {
        match context.view().request_state_save() {
            Ok(()) => MOCASSIN_EXTENSION_OK,
            Err(error) => error.code(),
        }
    })
}

unsafe extern "C" fn callback_set_acceptance_scale(user_data: *mut c_void, scale: f64) -> i32 {
    guard_status(user_data, |context| {
        match context.view().set_acceptance_scale(scale) {
            Ok(()) => MOCASSIN_EXTENSION_OK,
            Err(error) => error.code(),
        }
    })
}

unsafe extern "C" fn callback_owns_completion(user_data: *mut c_void, enabled: u8) -> i32 {
    guard_status(user_data, |context| {
        if enabled > 1 {
            return MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT;
        }
        match context.view().owns_completion(enabled == 1) {
            Ok(()) => MOCASSIN_EXTENSION_OK,
            Err(error) => error.code(),
        }
    })
}

unsafe extern "C" fn callback_request_completion(user_data: *mut c_void) -> i32 {
    guard_status(user_data, |context| {
        match context.view().request_completion() {
            Ok(()) => MOCASSIN_EXTENSION_OK,
            Err(error) => error.code(),
        }
    })
}

pub(crate) fn build_host_table(context: &mut HostCallContext<'_>) -> MocassinExtensionHostV1 {
    MocassinExtensionHostV1 {
        size: core::mem::size_of::<MocassinExtensionHostV1>() as u32,
        abi_version: MOCASSIN_EXTENSION_ABI_VERSION,
        user_data: (context as *mut HostCallContext<'_>).cast::<c_void>(),
        log: Some(callback_log),
        config: Some(callback_config),
        environment_count: Some(callback_environment_count),
        particle_count: Some(callback_particle_count),
        lattice_dimensions: Some(callback_lattice_dimensions),
        particle_at: Some(callback_particle_at),
        read_state: Some(callback_read_state),
        read_job: Some(callback_read_job),
        read_cycle_facts: Some(callback_read_cycle_facts),
        request_state_save: Some(callback_request_state_save),
        set_acceptance_scale: Some(callback_set_acceptance_scale),
        owns_completion: Some(callback_owns_completion),
        request_completion: Some(callback_request_completion),
    }
}

#[cfg(test)]
mod tests {
    use super::write_prefix;

    #[repr(C)]
    #[derive(Clone, Copy)]
    struct Extended {
        size: u32,
        value: u32,
        appended: u64,
    }

    #[test]
    fn prefix_write_never_writes_past_requested_size() {
        let value = Extended {
            size: 16,
            value: 7,
            appended: 0x1122_3344_5566_7788,
        };
        let mut storage = [0xA5A5_A5A5_A5A5_A5A5u64; 2];
        let output_size = 12;
        assert!(output_size < core::mem::size_of::<Extended>());
        // SAFETY: `storage` is aligned and large enough for the full struct, and the prefix size is
        // smaller than the struct; the guard checks bytes past the prefix stay untouched.
        unsafe {
            write_prefix(storage.as_mut_ptr().cast::<Extended>(), &value, output_size);
        }
        let written = unsafe { core::slice::from_raw_parts(storage.as_ptr().cast::<u8>(), 16) };
        let source =
            unsafe { core::slice::from_raw_parts(core::ptr::from_ref(&value).cast::<u8>(), 16) };
        assert_eq!(&written[..output_size], &source[..output_size]);
        assert_eq!(&written[output_size..], &[0xA5; 4]);
    }
}
