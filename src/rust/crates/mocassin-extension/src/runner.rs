// SPDX-License-Identifier: MIT

//! Rust `Extension` trait, native loader, runner lifecycle, and session.

use core::ffi::c_void;
use std::any::Any;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::{Path, PathBuf};

use crate::abi::{
    MocassinCycleFactsV1, MocassinExtensionHostV1, MocassinExtensionV1, validate_descriptor_ptr,
    validate_owned_string,
};
use crate::config::validate_config;
use crate::error::ExtensionError;
use crate::host::{
    ExtensionCycleFacts, ExtensionHost, ExtensionHostView, ExtensionJobMetadata, HostCallContext,
    build_host_table,
};
use crate::path_policy::validate_extension_path;
use crate::platform::Library;

/// A built-in or test extension sharing the v1 hook contract.
pub trait Extension {
    /// Stable extension name (1..=64 UTF-8 bytes; also the config key).
    fn name(&self) -> &str;
    /// Extension version string (1..=64 UTF-8 bytes).
    fn version(&self) -> &str;
    /// Initializes the extension once before the first cycle.
    ///
    /// # Errors
    ///
    /// Returns an [`ExtensionError`] to abort the job with exit 17.
    fn initialize(
        &mut self,
        host: &mut ExtensionHost<'_>,
        config: &[u8],
    ) -> Result<(), ExtensionError>;
    /// Hook called before each cycle.
    ///
    /// # Errors
    ///
    /// Returns an [`ExtensionError`] to abort the job with exit 17.
    fn before_cycle(&mut self, _host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        Ok(())
    }
    /// Hook called after each completed cycle, with its facts.
    ///
    /// # Errors
    ///
    /// Returns an [`ExtensionError`] to abort the job with exit 17.
    fn after_cycle(
        &mut self,
        _host: &mut ExtensionHost<'_>,
        _facts: &ExtensionCycleFacts,
    ) -> Result<(), ExtensionError> {
        Ok(())
    }
    /// Hook called at a block boundary before boundary checks/writes.
    ///
    /// # Errors
    ///
    /// Returns an [`ExtensionError`] to abort the job with exit 17.
    fn before_block(&mut self, _host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        Ok(())
    }
    /// Hook called at a block boundary after non-terminal boundary checks.
    ///
    /// # Errors
    ///
    /// Returns an [`ExtensionError`] to abort the job with exit 17.
    fn after_block(&mut self, _host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        Ok(())
    }
    /// Hook called once at termination before the terminal state write.
    ///
    /// # Errors
    ///
    /// Returns an [`ExtensionError`] to abort/upgrade the job to exit 17.
    fn finalize(&mut self, _host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        Ok(())
    }
}

/// A validated native extension library loaded into the process.
pub struct NativeExtension {
    _library: Library,
    name: String,
    version: String,
    path: PathBuf,
    initialize: unsafe extern "C" fn(*mut MocassinExtensionHostV1, *const u8, usize) -> i32,
    before_cycle: Option<unsafe extern "C" fn(*mut MocassinExtensionHostV1) -> i32>,
    after_cycle: Option<
        unsafe extern "C" fn(*mut MocassinExtensionHostV1, *const MocassinCycleFactsV1) -> i32,
    >,
    before_block: Option<unsafe extern "C" fn(*mut MocassinExtensionHostV1) -> i32>,
    after_block: Option<unsafe extern "C" fn(*mut MocassinExtensionHostV1) -> i32>,
    finalize: Option<unsafe extern "C" fn(*mut MocassinExtensionHostV1) -> i32>,
}

impl NativeExtension {
    /// Returns the descriptor name.
    #[must_use]
    pub fn name(&self) -> &str {
        &self.name
    }

    /// Returns the descriptor version.
    #[must_use]
    pub fn version(&self) -> &str {
        &self.version
    }

    /// Returns the canonical library path.
    #[must_use]
    pub fn path(&self) -> &Path {
        &self.path
    }

    fn call_initialize(
        &self,
        view: &mut dyn ExtensionHostView,
        config: &[u8],
    ) -> Result<(), ExtensionError> {
        let mut context = HostCallContext::new(view, config, &self.name);
        let mut table = build_host_table(&mut context);
        let function = self.initialize;
        let config_ptr = config.as_ptr();
        let config_len = config.len();
        let result = catch_unwind(AssertUnwindSafe(|| unsafe {
            function(
                &mut table as *mut MocassinExtensionHostV1,
                config_ptr,
                config_len,
            )
        }));
        map_native_result(result, &self.name, "initialize")
    }

    fn call_cycle(
        &self,
        view: &mut dyn ExtensionHostView,
        config: &[u8],
        hook: &'static str,
        function: Option<unsafe extern "C" fn(*mut MocassinExtensionHostV1) -> i32>,
    ) -> Result<(), ExtensionError> {
        let Some(function) = function else {
            return Ok(());
        };
        let mut context = HostCallContext::new(view, config, &self.name);
        let mut table = build_host_table(&mut context);
        let result = catch_unwind(AssertUnwindSafe(|| unsafe {
            function(&mut table as *mut MocassinExtensionHostV1)
        }));
        map_native_result(result, &self.name, hook)
    }

    fn call_after_cycle(
        &self,
        view: &mut dyn ExtensionHostView,
        config: &[u8],
        facts: &ExtensionCycleFacts,
    ) -> Result<(), ExtensionError> {
        let Some(function) = self.after_cycle else {
            return Ok(());
        };
        let facts = MocassinCycleFactsV1 {
            size: core::mem::size_of::<MocassinCycleFactsV1>() as u32,
            kind: match facts.kind {
                crate::host::ExtensionSimulationKind::Kmc => 0,
                crate::host::ExtensionSimulationKind::Mmc => 1,
            },
            outcome: match facts.outcome {
                crate::host::ExtensionCycleOutcome::Unknown => 0,
                crate::host::ExtensionCycleOutcome::Accepted => 1,
                crate::host::ExtensionCycleOutcome::Rejected => 2,
                crate::host::ExtensionCycleOutcome::Skipped => 3,
                crate::host::ExtensionCycleOutcome::SiteBlocked => 4,
                crate::host::ExtensionCycleOutcome::StartUnstable => 5,
                crate::host::ExtensionCycleOutcome::EndUnstable => 6,
            },
            has_delta_energy: u32::from(facts.has_delta_energy),
            cycles: facts.cycles,
            mcs: facts.mcs,
            delta_energy_ev: facts.delta_energy_ev,
            lattice_energy_ev: facts.lattice_energy_ev,
        };
        let mut context = HostCallContext::new(view, config, &self.name);
        let mut table = build_host_table(&mut context);
        let result = catch_unwind(AssertUnwindSafe(|| unsafe {
            function(
                &mut table as *mut MocassinExtensionHostV1,
                &facts as *const MocassinCycleFactsV1,
            )
        }));
        map_native_result(result, &self.name, "after_cycle")
    }
}

/// Loads and validates a native extension from an explicitly selected path.
///
/// # Errors
///
/// Returns an [`ExtensionError`] for path policy, dynamic loading, symbol resolution, ABI version, or
/// descriptor validation failures.
pub fn load_native(path: &Path) -> Result<NativeExtension, ExtensionError> {
    let canonical = validate_extension_path(path)?;
    let library =
        Library::load(&canonical).map_err(|reason| ExtensionError::load(&canonical, &reason))?;
    let symbol = library
        .symbol(c"mocassin_extension_entry")
        .map_err(|reason| {
            ExtensionError::abi(
                Some(&canonical),
                "missing or unreadable mocassin_extension_entry symbol",
                format!("missing or unreadable mocassin_extension_entry symbol: {reason}"),
            )
        })?;
    // SAFETY: the symbol was resolved from the platform library and the contract fixes its signature.
    let entry: unsafe extern "C" fn() -> *const MocassinExtensionV1 = unsafe {
        core::mem::transmute::<*mut c_void, unsafe extern "C" fn() -> *const MocassinExtensionV1>(
            symbol,
        )
    };
    let descriptor_ptr =
        catch_unwind(AssertUnwindSafe(|| unsafe { entry() })).map_err(|payload| {
            ExtensionError::abi(
                Some(&canonical),
                "extension entry point panicked",
                format!("extension entry point panicked: {}", panic_message(payload)),
            )
        })?;
    if descriptor_ptr.is_null() {
        return Err(ExtensionError::abi(
            Some(&canonical),
            "mocassin_extension_entry returned a null descriptor",
            "mocassin_extension_entry returned a null descriptor",
        ));
    }
    // SAFETY: the descriptor pointer was returned by the extension and is validated field by field.
    let info = unsafe { validate_descriptor_ptr(descriptor_ptr) }.map_err(|error| {
        let summary = error.summary();
        ExtensionError::abi(Some(&canonical), summary.clone(), summary)
    })?;
    Ok(NativeExtension {
        _library: library,
        name: info.name,
        version: info.version,
        path: canonical,
        initialize: info.initialize,
        before_cycle: info.before_cycle,
        after_cycle: info.after_cycle,
        before_block: info.before_block,
        after_block: info.after_block,
        finalize: info.finalize,
    })
}

enum EntryKind {
    Builtin(Box<dyn Extension>),
    Native(NativeExtension),
}

struct ExtensionEntry {
    name: String,
    _version: String,
    config: Vec<u8>,
    initialized: bool,
    finalized: bool,
    kind: EntryKind,
}

impl ExtensionEntry {
    fn call_initialize(&mut self, view: &mut dyn ExtensionHostView) -> Result<(), ExtensionError> {
        let name = self.name.as_str();
        let config = self.config.as_slice();
        match &mut self.kind {
            EntryKind::Builtin(extension) => {
                let mut host = ExtensionHost::new(view, name, config);
                let result =
                    catch_unwind(AssertUnwindSafe(|| extension.initialize(&mut host, config)));
                map_builtin_result(result, name, "initialize")
            }
            EntryKind::Native(native) => native.call_initialize(view, config),
        }
    }

    fn call_before_cycle(
        &mut self,
        view: &mut dyn ExtensionHostView,
    ) -> Result<(), ExtensionError> {
        let name = self.name.as_str();
        let config = self.config.as_slice();
        match &mut self.kind {
            EntryKind::Builtin(extension) => {
                let mut host = ExtensionHost::new(view, name, config);
                let result = catch_unwind(AssertUnwindSafe(|| extension.before_cycle(&mut host)));
                map_builtin_result(result, name, "before_cycle")
            }
            EntryKind::Native(native) => {
                native.call_cycle(view, config, "before_cycle", native.before_cycle)
            }
        }
    }

    fn call_after_cycle(
        &mut self,
        view: &mut dyn ExtensionHostView,
        facts: &ExtensionCycleFacts,
    ) -> Result<(), ExtensionError> {
        let name = self.name.as_str();
        let config = self.config.as_slice();
        match &mut self.kind {
            EntryKind::Builtin(extension) => {
                let mut host = ExtensionHost::new(view, name, config);
                let result =
                    catch_unwind(AssertUnwindSafe(|| extension.after_cycle(&mut host, facts)));
                map_builtin_result(result, name, "after_cycle")
            }
            EntryKind::Native(native) => native.call_after_cycle(view, config, facts),
        }
    }

    fn call_before_block(
        &mut self,
        view: &mut dyn ExtensionHostView,
    ) -> Result<(), ExtensionError> {
        let name = self.name.as_str();
        let config = self.config.as_slice();
        match &mut self.kind {
            EntryKind::Builtin(extension) => {
                let mut host = ExtensionHost::new(view, name, config);
                let result = catch_unwind(AssertUnwindSafe(|| extension.before_block(&mut host)));
                map_builtin_result(result, name, "before_block")
            }
            EntryKind::Native(native) => {
                native.call_cycle(view, config, "before_block", native.before_block)
            }
        }
    }

    fn call_after_block(&mut self, view: &mut dyn ExtensionHostView) -> Result<(), ExtensionError> {
        let name = self.name.as_str();
        let config = self.config.as_slice();
        match &mut self.kind {
            EntryKind::Builtin(extension) => {
                let mut host = ExtensionHost::new(view, name, config);
                let result = catch_unwind(AssertUnwindSafe(|| extension.after_block(&mut host)));
                map_builtin_result(result, name, "after_block")
            }
            EntryKind::Native(native) => {
                native.call_cycle(view, config, "after_block", native.after_block)
            }
        }
    }

    fn call_finalize(&mut self, view: &mut dyn ExtensionHostView) -> Result<(), ExtensionError> {
        let name = self.name.as_str();
        let config = self.config.as_slice();
        match &mut self.kind {
            EntryKind::Builtin(extension) => {
                let mut host = ExtensionHost::new(view, name, config);
                let result = catch_unwind(AssertUnwindSafe(|| extension.finalize(&mut host)));
                map_builtin_result(result, name, "finalize")
            }
            EntryKind::Native(native) => {
                native.call_cycle(view, config, "finalize", native.finalize)
            }
        }
    }

    fn native_path(&self) -> Option<&Path> {
        match &self.kind {
            EntryKind::Native(native) => Some(native.path()),
            EntryKind::Builtin(_) => None,
        }
    }
}

/// Ordered, configured extension instances with one-run lifecycle management.
pub struct ExtensionRunner {
    entries: Vec<ExtensionEntry>,
}

impl Default for ExtensionRunner {
    fn default() -> Self {
        Self::new()
    }
}

impl ExtensionRunner {
    /// Creates an empty runner.
    #[must_use]
    pub fn new() -> Self {
        Self {
            entries: Vec::new(),
        }
    }

    /// Returns true when no extension is configured.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.entries.is_empty()
    }

    /// Returns the configured extension names in invocation order.
    pub fn names(&self) -> impl Iterator<Item = &str> {
        self.entries.iter().map(|entry| entry.name.as_str())
    }

    /// Adds a built-in extension with its validated effective config.
    ///
    /// # Errors
    ///
    /// Returns an [`ExtensionError`] for invalid name/version/config or duplicate names.
    pub fn push_builtin(
        &mut self,
        extension: Box<dyn Extension>,
        config: Vec<u8>,
    ) -> Result<(), ExtensionError> {
        let name = extension.name().to_owned();
        let version = extension.version().to_owned();
        validate_owned_string(&name, "name")
            .map_err(|error| ExtensionError::config(&name, &error.summary()))?;
        validate_owned_string(&version, "version")
            .map_err(|error| ExtensionError::config(&name, &error.summary()))?;
        validate_config(&config)
            .map_err(|error| ExtensionError::config(&name, &error.to_string()))?;
        if self.entries.iter().any(|entry| entry.name == name) {
            return Err(ExtensionError::config(
                &name,
                "duplicate extension name in one invocation",
            ));
        }
        self.entries.push(ExtensionEntry {
            name,
            _version: version,
            config,
            initialized: false,
            finalized: false,
            kind: EntryKind::Builtin(extension),
        });
        Ok(())
    }

    /// Adds a loaded native extension with its validated effective config.
    ///
    /// # Errors
    ///
    /// Returns an [`ExtensionError`] for invalid config, duplicate names, or duplicate canonical paths.
    pub fn push_native(
        &mut self,
        native: NativeExtension,
        config: Vec<u8>,
    ) -> Result<(), ExtensionError> {
        let name = native.name.clone();
        let version = native.version.clone();
        validate_owned_string(&name, "name")
            .map_err(|error| ExtensionError::config(&name, &error.summary()))?;
        validate_owned_string(&version, "version")
            .map_err(|error| ExtensionError::config(&name, &error.summary()))?;
        validate_config(&config)
            .map_err(|error| ExtensionError::config(&name, &error.to_string()))?;
        if self
            .entries
            .iter()
            .any(|entry| entry.native_path() == Some(native.path()))
        {
            return Err(ExtensionError::duplicate_path(native.path()));
        }
        if self.entries.iter().any(|entry| entry.name == name) {
            return Err(ExtensionError::config(
                &name,
                "duplicate extension name in one invocation",
            ));
        }
        self.entries.push(ExtensionEntry {
            name,
            _version: version,
            config,
            initialized: false,
            finalized: false,
            kind: EntryKind::Native(native),
        });
        Ok(())
    }

    /// Runs `initialize` on every not-yet-initialized entry in insertion order.
    ///
    /// # Errors
    ///
    /// Stops at the first failing entry and returns its [`ExtensionError`]; earlier entries stay active.
    pub fn initialize(&mut self, view: &mut dyn ExtensionHostView) -> Result<(), ExtensionError> {
        for entry in &mut self.entries {
            if entry.initialized || entry.finalized {
                continue;
            }
            entry.call_initialize(view)?;
            entry.initialized = true;
        }
        Ok(())
    }

    /// Runs `before_cycle` on active entries in insertion order.
    ///
    /// # Errors
    ///
    /// Stops at the first failing entry.
    pub fn before_cycle(&mut self, view: &mut dyn ExtensionHostView) -> Result<(), ExtensionError> {
        for entry in &mut self.entries {
            if entry.initialized && !entry.finalized {
                entry.call_before_cycle(view)?;
            }
        }
        Ok(())
    }

    /// Runs `after_cycle` on active entries in insertion order.
    ///
    /// # Errors
    ///
    /// Stops at the first failing entry.
    pub fn after_cycle(
        &mut self,
        view: &mut dyn ExtensionHostView,
        facts: &ExtensionCycleFacts,
    ) -> Result<(), ExtensionError> {
        for entry in &mut self.entries {
            if entry.initialized && !entry.finalized {
                entry.call_after_cycle(view, facts)?;
            }
        }
        Ok(())
    }

    /// Runs `before_block` on active entries in insertion order.
    ///
    /// # Errors
    ///
    /// Stops at the first failing entry.
    pub fn before_block(&mut self, view: &mut dyn ExtensionHostView) -> Result<(), ExtensionError> {
        for entry in &mut self.entries {
            if entry.initialized && !entry.finalized {
                entry.call_before_block(view)?;
            }
        }
        Ok(())
    }

    /// Runs `after_block` on active entries in insertion order.
    ///
    /// # Errors
    ///
    /// Stops at the first failing entry.
    pub fn after_block(&mut self, view: &mut dyn ExtensionHostView) -> Result<(), ExtensionError> {
        for entry in &mut self.entries {
            if entry.initialized && !entry.finalized {
                entry.call_after_block(view)?;
            }
        }
        Ok(())
    }

    /// Finalizes all initialized entries in reverse insertion order; continues after failures.
    ///
    /// Returns the first finalize error if any. Calling again is a no-op.
    ///
    /// # Errors
    ///
    /// Returns the first finalize failure after attempting every remaining active entry.
    pub fn finalize(&mut self, view: &mut dyn ExtensionHostView) -> Result<(), ExtensionError> {
        let mut first_error = None;
        for index in (0..self.entries.len()).rev() {
            let entry = &mut self.entries[index];
            if !entry.initialized || entry.finalized {
                continue;
            }
            entry.finalized = true;
            if let Err(error) = entry.call_finalize(view)
                && first_error.is_none()
            {
                first_error = Some(error);
            }
        }
        match first_error {
            Some(error) => Err(error),
            None => Ok(()),
        }
    }
}

fn map_native_result(
    result: Result<i32, Box<dyn Any + Send>>,
    name: &str,
    hook: &'static str,
) -> Result<(), ExtensionError> {
    match result {
        Ok(0) => Ok(()),
        Ok(status) => Err(ExtensionError::hook(
            name,
            hook,
            &format!("returned non-zero status {status}"),
        )),
        Err(payload) => Err(ExtensionError::panic(name, hook, &panic_message(payload))),
    }
}

fn map_builtin_result(
    result: Result<Result<(), ExtensionError>, Box<dyn Any + Send>>,
    name: &str,
    hook: &'static str,
) -> Result<(), ExtensionError> {
    match result {
        Ok(Ok(())) => Ok(()),
        Ok(Err(error)) => Err(ExtensionError::hook(name, hook, error.summary())),
        Err(payload) => Err(ExtensionError::panic(name, hook, &panic_message(payload))),
    }
}

fn panic_message(payload: Box<dyn Any + Send>) -> String {
    if let Some(message) = payload.downcast_ref::<&str>() {
        (*message).to_owned()
    } else if let Some(message) = payload.downcast_ref::<String>() {
        message.clone()
    } else {
        "non-string panic payload".to_owned()
    }
}

/// One extension run: ordered runner plus immutable job metadata.
pub struct ExtensionSession {
    runner: ExtensionRunner,
    metadata: ExtensionJobMetadata,
}

impl ExtensionSession {
    /// Creates a session from a configured runner and validated metadata.
    #[must_use]
    pub fn new(runner: ExtensionRunner, metadata: ExtensionJobMetadata) -> Self {
        Self { runner, metadata }
    }

    /// Returns immutable job metadata.
    #[must_use]
    pub fn metadata(&self) -> &ExtensionJobMetadata {
        &self.metadata
    }

    /// Returns mutable access to the runner (for lifecycle calls).
    pub fn runner_mut(&mut self) -> &mut ExtensionRunner {
        &mut self.runner
    }

    /// Splits the session into metadata and runner borrows so a host view can hold metadata while the engine
    /// drives the runner.
    pub fn parts(&mut self) -> (&ExtensionJobMetadata, &mut ExtensionRunner) {
        (&self.metadata, &mut self.runner)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::abi::{MocassinJobInfoV1, MocassinSimulationStateV1};
    use crate::host::{
        ExtensionCycleFacts, ExtensionCycleOutcome, ExtensionPhase, ExtensionSimulationKind,
        ExtensionState, HostOperationError, LogLevel,
    };
    use std::cell::RefCell;
    use std::ffi::{CStr, CString};
    use std::rc::Rc;

    struct FakeHost {
        events: Rc<RefCell<Vec<String>>>,
        metadata: ExtensionJobMetadata,
        scale: f64,
        owns: bool,
        completion_requested: bool,
        save_requested: bool,
    }

    impl FakeHost {
        fn new() -> Self {
            Self {
                events: Rc::new(RefCell::new(Vec::new())),
                metadata: ExtensionJobMetadata::new(
                    1,
                    ExtensionSimulationKind::Kmc,
                    "model".to_owned(),
                    300.0,
                    0.0,
                    100,
                    "seed".to_owned(),
                    PathBuf::from("/safe/shard"),
                    "0001".to_owned(),
                ),
                scale: 1.0,
                owns: false,
                completion_requested: false,
                save_requested: false,
            }
        }
    }

    impl ExtensionHostView for FakeHost {
        fn log(&mut self, extension: &str, level: LogLevel, message: &str) {
            self.events
                .borrow_mut()
                .push(format!("{extension}:{level:?}:{message}"));
        }
        fn environment_count(&self) -> u32 {
            4
        }
        fn particle_count(&self) -> u32 {
            3
        }
        fn lattice_dimensions(&self) -> [u32; 4] {
            [1, 1, 1, 4]
        }
        fn particle_at(&self, environment: u32) -> Option<u8> {
            (environment < 4).then_some((environment % 3) as u8)
        }
        fn state(&self) -> ExtensionState {
            ExtensionState {
                phase: ExtensionPhase::Main,
                cycles: 5,
                mcs: 2,
                goal: 100,
                simulated_time_s: 1.5,
                lattice_energy_ev: -2.0,
            }
        }
        fn job_metadata(&self) -> &ExtensionJobMetadata {
            &self.metadata
        }
        fn cycle_facts(&self) -> ExtensionCycleFacts {
            ExtensionCycleFacts {
                kind: ExtensionSimulationKind::Kmc,
                outcome: ExtensionCycleOutcome::Accepted,
                has_delta_energy: false,
                delta_energy_ev: 0.0,
                cycles: 5,
                mcs: 2,
                lattice_energy_ev: -2.0,
            }
        }
        fn request_state_save(&mut self) -> Result<(), HostOperationError> {
            self.save_requested = true;
            Ok(())
        }
        fn set_acceptance_scale(&mut self, scale: f64) -> Result<(), HostOperationError> {
            if !scale.is_finite() || scale < 0.0 {
                return Err(HostOperationError::InvalidArgument);
            }
            self.scale = scale;
            Ok(())
        }
        fn owns_completion(&mut self, enabled: bool) -> Result<(), HostOperationError> {
            self.owns = enabled;
            Ok(())
        }
        fn request_completion(&mut self) -> Result<(), HostOperationError> {
            if !self.owns {
                return Err(HostOperationError::InvalidArgument);
            }
            self.completion_requested = true;
            Ok(())
        }
    }

    struct Recorder {
        name: String,
        fail_hook: Option<&'static str>,
        panic_hook: Option<&'static str>,
        calls: Rc<RefCell<Vec<String>>>,
    }

    impl Extension for Recorder {
        fn name(&self) -> &str {
            &self.name
        }
        fn version(&self) -> &str {
            "1.0"
        }
        fn initialize(
            &mut self,
            host: &mut ExtensionHost<'_>,
            config: &[u8],
        ) -> Result<(), ExtensionError> {
            self.calls
                .borrow_mut()
                .push(format!("{}.initialize", self.name));
            host.log(
                LogLevel::Info,
                &format!(
                    "config={} env={} part={:?} job={}",
                    String::from_utf8_lossy(config),
                    host.environment_count(),
                    host.particle_at(0),
                    host.job_metadata().job_id
                ),
            );
            if self.fail_hook == Some("initialize") {
                return Err(ExtensionError::hook(
                    &self.name,
                    "initialize",
                    "requested failure",
                ));
            }
            if self.panic_hook == Some("initialize") {
                panic!("boom initialize");
            }
            Ok(())
        }
        fn before_cycle(&mut self, _host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
            self.calls
                .borrow_mut()
                .push(format!("{}.before_cycle", self.name));
            if self.fail_hook == Some("before_cycle") {
                return Err(ExtensionError::hook(
                    &self.name,
                    "before_cycle",
                    "requested failure",
                ));
            }
            if self.panic_hook == Some("before_cycle") {
                panic!("boom before");
            }
            Ok(())
        }
        fn after_cycle(
            &mut self,
            host: &mut ExtensionHost<'_>,
            facts: &ExtensionCycleFacts,
        ) -> Result<(), ExtensionError> {
            self.calls
                .borrow_mut()
                .push(format!("{}.after_cycle", self.name));
            let _ = host.cycle_facts();
            let _ = facts.outcome;
            if self.fail_hook == Some("after_cycle") {
                return Err(ExtensionError::hook(
                    &self.name,
                    "after_cycle",
                    "requested failure",
                ));
            }
            if self.panic_hook == Some("after_cycle") {
                panic!("boom after");
            }
            Ok(())
        }
        fn before_block(&mut self, _host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
            self.calls
                .borrow_mut()
                .push(format!("{}.before_block", self.name));
            if self.fail_hook == Some("before_block") {
                return Err(ExtensionError::hook(
                    &self.name,
                    "before_block",
                    "requested failure",
                ));
            }
            Ok(())
        }
        fn after_block(&mut self, _host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
            self.calls
                .borrow_mut()
                .push(format!("{}.after_block", self.name));
            if self.fail_hook == Some("after_block") {
                return Err(ExtensionError::hook(
                    &self.name,
                    "after_block",
                    "requested failure",
                ));
            }
            Ok(())
        }
        fn finalize(&mut self, _host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
            self.calls
                .borrow_mut()
                .push(format!("{}.finalize", self.name));
            if self.fail_hook == Some("finalize") {
                return Err(ExtensionError::hook(
                    &self.name,
                    "finalize",
                    "requested failure",
                ));
            }
            if self.panic_hook == Some("finalize") {
                panic!("boom finalize");
            }
            Ok(())
        }
    }

    fn recorder(
        name: &str,
        calls: &Rc<RefCell<Vec<String>>>,
        fail_hook: Option<&'static str>,
        panic_hook: Option<&'static str>,
    ) -> Box<dyn Extension> {
        Box::new(Recorder {
            name: name.to_owned(),
            fail_hook,
            panic_hook,
            calls: Rc::clone(calls),
        })
    }

    #[test]
    fn built_in_runner_lifecycle_order_and_hooks() {
        let calls = Rc::new(RefCell::new(Vec::new()));
        let mut runner = ExtensionRunner::new();
        runner
            .push_builtin(recorder("a", &calls, None, None), b"{}".to_vec())
            .expect("a");
        runner
            .push_builtin(recorder("b", &calls, None, None), b"{}".to_vec())
            .expect("b");
        let mut host = FakeHost::new();
        let facts = host.cycle_facts();
        runner.initialize(&mut host).expect("init");
        runner.before_cycle(&mut host).expect("before");
        runner.after_cycle(&mut host, &facts).expect("after");
        runner.before_block(&mut host).expect("before block");
        runner.after_block(&mut host).expect("after block");
        runner.finalize(&mut host).expect("finalize");
        assert_eq!(
            calls.borrow().as_slice(),
            [
                "a.initialize",
                "b.initialize",
                "a.before_cycle",
                "b.before_cycle",
                "a.after_cycle",
                "b.after_cycle",
                "a.before_block",
                "b.before_block",
                "a.after_block",
                "b.after_block",
                "b.finalize",
                "a.finalize",
            ]
        );
        assert!(runner.finalize(&mut host).is_ok(), "finalize idempotent");
        assert_eq!(calls.borrow().len(), 12);
    }

    #[test]
    fn runner_error_selector_and_panic_containment() {
        let calls = Rc::new(RefCell::new(Vec::new()));
        let mut runner = ExtensionRunner::new();
        runner
            .push_builtin(
                recorder("a", &calls, Some("before_cycle"), None),
                b"{}".to_vec(),
            )
            .expect("a");
        runner
            .push_builtin(recorder("b", &calls, None, None), b"{}".to_vec())
            .expect("b");
        let mut host = FakeHost::new();
        runner.initialize(&mut host).expect("init");
        let error = runner.before_cycle(&mut host).expect_err("a fails");
        assert!(error.summary().contains("before_cycle"));
        assert!(
            calls
                .borrow()
                .iter()
                .all(|call| !call.starts_with("b.before_cycle"))
        );
        runner.finalize(&mut host).expect("finalize continues");

        let calls = Rc::new(RefCell::new(Vec::new()));
        let mut panicky = ExtensionRunner::new();
        panicky
            .push_builtin(
                recorder("p", &calls, None, Some("after_cycle")),
                b"{}".to_vec(),
            )
            .expect("p");
        panicky.initialize(&mut host).expect("init");
        let facts = host.cycle_facts();
        let error = panicky
            .after_cycle(&mut host, &facts)
            .expect_err("panic caught");
        assert!(error.summary().contains("panicked"));
        assert!(error.summary().contains("after_cycle"));
        panicky.finalize(&mut host).expect("finalize after panic");
    }

    unsafe extern "C" fn dummy_initialize(
        _host: *mut MocassinExtensionHostV1,
        _config: *const u8,
        _config_len: usize,
    ) -> i32 {
        crate::abi::MOCASSIN_EXTENSION_OK
    }

    fn synthetic_native(name: &str, path: &str) -> NativeExtension {
        NativeExtension {
            _library: crate::platform::Library::for_test(),
            name: name.to_owned(),
            version: "1.0".to_owned(),
            path: PathBuf::from(path),
            initialize: dummy_initialize,
            before_cycle: None,
            after_cycle: None,
            before_block: None,
            after_block: None,
            finalize: None,
        }
    }

    #[test]
    fn duplicate_paths_and_names_are_rejected() {
        let calls = Rc::new(RefCell::new(Vec::new()));
        let mut builtins = ExtensionRunner::new();
        builtins
            .push_builtin(recorder("a", &calls, None, None), b"{}".to_vec())
            .expect("a");
        let error = builtins
            .push_builtin(recorder("a", &calls, None, None), b"{}".to_vec())
            .expect_err("duplicate builtin name");
        assert!(error.summary().contains("duplicate extension name"));

        let mut paths = ExtensionRunner::new();
        paths
            .push_native(
                synthetic_native("first", "/safe/libsame.so"),
                b"{}".to_vec(),
            )
            .expect("first native");
        let error = paths
            .push_native(
                synthetic_native("second", "/safe/libsame.so"),
                b"{}".to_vec(),
            )
            .expect_err("duplicate canonical path");
        assert!(error.summary().contains("duplicate extension path"));
        assert!(error.diagnostic().contains("/safe/libsame.so"));

        let mut names = ExtensionRunner::new();
        names
            .push_native(synthetic_native("same", "/safe/liba.so"), b"{}".to_vec())
            .expect("first native");
        let error = names
            .push_native(synthetic_native("same", "/safe/libb.so"), b"{}".to_vec())
            .expect_err("duplicate native name");
        assert!(error.summary().contains("duplicate extension name"));
    }

    struct PanicHost;
    impl ExtensionHostView for PanicHost {
        fn log(&mut self, _extension: &str, _level: LogLevel, _message: &str) {
            panic!("log panics");
        }
        fn environment_count(&self) -> u32 {
            panic!("count panics");
        }
        fn particle_count(&self) -> u32 {
            panic!("count panics");
        }
        fn lattice_dimensions(&self) -> [u32; 4] {
            panic!("dims panic");
        }
        fn particle_at(&self, _environment: u32) -> Option<u8> {
            panic!("particle panic");
        }
        fn state(&self) -> ExtensionState {
            panic!("state panic");
        }
        fn job_metadata(&self) -> &ExtensionJobMetadata {
            panic!("metadata panic");
        }
        fn cycle_facts(&self) -> ExtensionCycleFacts {
            panic!("facts panic");
        }
        fn request_state_save(&mut self) -> Result<(), HostOperationError> {
            panic!("save panic");
        }
        fn set_acceptance_scale(&mut self, _scale: f64) -> Result<(), HostOperationError> {
            panic!("scale panic");
        }
        fn owns_completion(&mut self, _enabled: bool) -> Result<(), HostOperationError> {
            panic!("owns panic");
        }
        fn request_completion(&mut self) -> Result<(), HostOperationError> {
            panic!("complete panic");
        }
    }

    #[test]
    fn host_trampoline_panics_never_escape_callbacks() {
        let mut host = PanicHost;
        let mut context = HostCallContext::new(&mut host, b"{}", "panic");
        let table = build_host_table(&mut context);
        let message = CString::new("x").expect("cstring");
        unsafe {
            (table.log.expect("log"))(table.user_data, 2, message.as_ptr());
            assert_eq!(
                (table.environment_count.expect("count"))(table.user_data),
                0
            );
            assert_eq!((table.particle_count.expect("count"))(table.user_data), 0);
            let mut dims = [0u32; 4];
            assert_ne!(
                (table.lattice_dimensions.expect("dims"))(table.user_data, dims.as_mut_ptr()),
                0
            );
            assert_ne!(
                (table.particle_at.expect("particle"))(table.user_data, 0, &mut 0u8),
                0
            );
            let mut state = MocassinSimulationStateV1 {
                size: core::mem::size_of::<MocassinSimulationStateV1>() as u32,
                phase: 0,
                cycles: 0,
                mcs: 0,
                goal: 0,
                simulated_time_s: 0.0,
                lattice_energy_ev: 0.0,
            };
            assert_ne!(
                (table.read_state.expect("state"))(table.user_data, &mut state),
                0
            );
            let mut facts = MocassinCycleFactsV1 {
                size: core::mem::size_of::<MocassinCycleFactsV1>() as u32,
                kind: 0,
                outcome: 0,
                has_delta_energy: 0,
                cycles: 0,
                mcs: 0,
                delta_energy_ev: 0.0,
                lattice_energy_ev: 0.0,
            };
            assert_ne!(
                (table.read_cycle_facts.expect("facts"))(table.user_data, &mut facts),
                0
            );
            assert_ne!(
                (table.request_state_save.expect("save"))(table.user_data),
                0
            );
            assert_ne!(
                (table.set_acceptance_scale.expect("scale"))(table.user_data, 1.0),
                0
            );
            assert_ne!(
                (table.owns_completion.expect("owns"))(table.user_data, 1),
                0
            );
            assert_ne!(
                (table.request_completion.expect("complete"))(table.user_data),
                0
            );
        }
    }
    #[test]
    fn host_trampolines_handle_bad_arguments_and_panics() {
        let mut host = FakeHost::new();
        let mut context = HostCallContext::new(&mut host, b"{}", "sample");
        let table = build_host_table(&mut context);
        assert_eq!(table.abi_version, 1);
        assert_eq!(
            table.size as usize,
            core::mem::size_of::<MocassinExtensionHostV1>()
        );
        assert!(table.log.is_some());
        assert!(table.config.is_some());
        assert!(table.read_job.is_some());
        assert!(table.read_cycle_facts.is_some());
        assert!(table.set_acceptance_scale.is_some());
        assert!(table.owns_completion.is_some());
        assert!(table.request_completion.is_some());

        let config = table.config.expect("config");
        unsafe {
            assert_eq!(
                config(
                    core::ptr::null_mut(),
                    core::ptr::null_mut(),
                    core::ptr::null_mut()
                ),
                1
            );
            let mut ptr = core::ptr::null();
            let mut len = 0usize;
            assert_eq!(config(table.user_data, &mut ptr, &mut len), 0);
            assert_eq!(len, 2);
            assert_eq!(core::slice::from_raw_parts(ptr, len), b"{}");
        }
        let dims = table.lattice_dimensions.expect("dims");
        unsafe {
            assert_eq!(dims(table.user_data, core::ptr::null_mut()), 1);
            let mut out = [0u32; 4];
            assert_eq!(dims(table.user_data, out.as_mut_ptr()), 0);
            assert_eq!(out, [1, 1, 1, 4]);
        }
        let particle = table.particle_at.expect("particle");
        unsafe {
            assert_eq!(particle(table.user_data, 9, &mut 0u8), 1);
            let mut p = 0xffu8;
            assert_eq!(particle(table.user_data, 1, &mut p), 0);
            assert_eq!(p, 1);
        }
        let read_job = table.read_job.expect("job");
        unsafe {
            let mut job = MocassinJobInfoV1 {
                size: 8,
                kind: 0,
                job_id: 0,
                reserved: 0,
                target_mcsp: 0,
                temperature_k: 0.0,
                break_tolerance: 0.0,
                model_signature: core::ptr::null(),
                seed_hash: core::ptr::null(),
                shard_dir: core::ptr::null(),
                job_prefix: core::ptr::null(),
            };
            assert_eq!(read_job(table.user_data, &mut job), 1);
            job.size = core::mem::size_of::<MocassinJobInfoV1>() as u32;
            assert_eq!(read_job(table.user_data, &mut job), 0);
            assert_eq!(job.kind, 0);
            assert_eq!(job.job_id, 1);
            assert_eq!(job.target_mcsp, 100);
            assert_eq!(job.temperature_k, 300.0);
            assert_eq!(CStr::from_ptr(job.model_signature).to_str(), Ok("model"));
        }
        let read_facts = table.read_cycle_facts.expect("facts");
        unsafe {
            let mut facts = MocassinCycleFactsV1 {
                size: 4,
                kind: 0,
                outcome: 0,
                has_delta_energy: 0,
                cycles: 0,
                mcs: 0,
                delta_energy_ev: 0.0,
                lattice_energy_ev: 0.0,
            };
            assert_eq!(read_facts(table.user_data, &mut facts), 1);
            facts.size = core::mem::size_of::<MocassinCycleFactsV1>() as u32;
            assert_eq!(read_facts(table.user_data, &mut facts), 0);
            assert_eq!(facts.outcome, crate::abi::MOCASSIN_CYCLE_OUTCOME_ACCEPTED);
        }
        let scale = table.set_acceptance_scale.expect("scale");
        unsafe {
            assert_eq!(scale(table.user_data, -1.0), 1);
            assert_eq!(scale(table.user_data, f64::NAN), 1);
            assert_eq!(scale(table.user_data, 0.0), 0);
        }
        let owns = table.owns_completion.expect("owns");
        let complete = table.request_completion.expect("complete");
        unsafe {
            assert_eq!(owns(table.user_data, 2), 1);
            assert_eq!(complete(table.user_data), 1);
            assert_eq!(owns(table.user_data, 1), 0);
            assert_eq!(complete(table.user_data), 0);
        }
        let save = table.request_state_save.expect("save");
        unsafe {
            assert_eq!(save(table.user_data), 0);
        }
    }
}
