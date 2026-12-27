// SPDX-License-Identifier: MIT

//! Native loader integration tests using rustc-built cdylib fixtures.

use std::collections::BTreeMap;
use std::fs;
use std::path::PathBuf;
use std::process::Command;
use std::sync::{Mutex, OnceLock};

use mocassin_extension::{
    ExtensionCycleFacts, ExtensionCycleOutcome, ExtensionError, ExtensionHostView,
    ExtensionJobMetadata, ExtensionPhase, ExtensionRunner, ExtensionSimulationKind, ExtensionState,
    HostOperationError, LogLevel, NativeExtension, load_native,
};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Fixture {
    Sample,
    Second,
    IncompatibleAbi,
    MissingEntry,
    NullEntry,
}

impl Fixture {
    fn source(self) -> &'static str {
        match self {
            Self::Sample | Self::Second => "sample_extension.rs",
            Self::IncompatibleAbi => "incompatible_abi.rs",
            Self::MissingEntry => "missing_entry.rs",
            Self::NullEntry => "null_entry.rs",
        }
    }

    fn key(self) -> &'static str {
        match self {
            Self::Sample => "sample",
            Self::Second => "second",
            Self::IncompatibleAbi => "incompatible_abi",
            Self::MissingEntry => "missing_entry",
            Self::NullEntry => "null_entry",
        }
    }
}

static CACHE: OnceLock<Mutex<BTreeMap<&'static str, PathBuf>>> = OnceLock::new();

fn fixture_library(kind: Fixture) -> PathBuf {
    let cache = CACHE.get_or_init(|| Mutex::new(BTreeMap::new()));
    let mut cache = cache.lock().expect("fixture cache");
    if let Some(path) = cache.get(kind.key()) {
        return path.clone();
    }
    let dir = PathBuf::from(env!("CARGO_TARGET_TMPDIR")).join("mocassin-extension-fixtures");
    fs::create_dir_all(&dir).expect("create fixture dir");
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        let mut permissions = fs::metadata(&dir).expect("dir metadata").permissions();
        permissions.set_mode(0o700);
        fs::set_permissions(&dir, permissions).expect("chmod fixture dir");
    }
    let source = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("tests/fixtures")
        .join(kind.source());
    let stem = match kind {
        Fixture::Sample => "sample_extension",
        Fixture::Second => "second_extension",
        Fixture::IncompatibleAbi => "incompatible_abi",
        Fixture::MissingEntry => "missing_entry",
        Fixture::NullEntry => "null_entry",
    };
    let output = dir.join(format!(
        "{}{stem}{}",
        std::env::consts::DLL_PREFIX,
        std::env::consts::DLL_SUFFIX
    ));
    let rustc = std::env::var_os("RUSTC").unwrap_or_else(|| "rustc".into());
    let mut command = Command::new(rustc);
    command
        .arg("--edition=2024")
        .arg("--crate-type=cdylib")
        .arg("-O")
        .arg("--crate-name")
        .arg(stem);
    if kind == Fixture::Second {
        command.arg("--cfg").arg("second_extension");
    }
    command.arg(&source).arg("-o").arg(&output);
    let output_result = command.output().expect("run rustc for fixture");
    assert!(
        output_result.status.success(),
        "fixture build failed for {:?}: {}\n{}",
        kind,
        String::from_utf8_lossy(&output_result.stdout),
        String::from_utf8_lossy(&output_result.stderr)
    );
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        let mut permissions = fs::metadata(&output)
            .expect("fixture metadata")
            .permissions();
        permissions.set_mode(0o755);
        fs::set_permissions(&output, permissions).expect("chmod fixture");
    }
    cache.insert(kind.key(), output.clone());
    output
}

fn metadata(kind: ExtensionSimulationKind) -> ExtensionJobMetadata {
    let shard = std::env::temp_dir().join("mocassin-native-test-shard");
    ExtensionJobMetadata::new(
        1,
        kind,
        "model-signature".to_owned(),
        300.0,
        0.25,
        100,
        "ab".repeat(32),
        shard,
        "0001".to_owned(),
    )
}

struct TestHost {
    events: Vec<String>,
    metadata: ExtensionJobMetadata,
    state: ExtensionState,
    facts: ExtensionCycleFacts,
    mmc_available: bool,
    scale: f64,
    owns: bool,
    completion_requested: bool,
    save_requested: bool,
}

impl TestHost {
    fn new(kind: ExtensionSimulationKind, mmc_available: bool) -> Self {
        let phase = if kind == ExtensionSimulationKind::Mmc {
            ExtensionPhase::Mmc
        } else {
            ExtensionPhase::Main
        };
        Self {
            events: Vec::new(),
            metadata: metadata(kind),
            state: ExtensionState {
                phase,
                cycles: 2,
                mcs: 1,
                goal: 10,
                simulated_time_s: 0.5,
                lattice_energy_ev: -1.25,
            },
            facts: ExtensionCycleFacts {
                kind,
                outcome: ExtensionCycleOutcome::Accepted,
                has_delta_energy: kind == ExtensionSimulationKind::Mmc,
                delta_energy_ev: if kind == ExtensionSimulationKind::Mmc {
                    -0.5
                } else {
                    0.0
                },
                cycles: 2,
                mcs: 1,
                lattice_energy_ev: -1.25,
            },
            mmc_available,
            scale: 1.0,
            owns: false,
            completion_requested: false,
            save_requested: false,
        }
    }
}

impl ExtensionHostView for TestHost {
    fn log(&mut self, extension: &str, level: LogLevel, message: &str) {
        self.events.push(format!("{extension}:{level:?}:{message}"));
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
        self.state
    }
    fn job_metadata(&self) -> &ExtensionJobMetadata {
        &self.metadata
    }
    fn cycle_facts(&self) -> ExtensionCycleFacts {
        self.facts
    }
    fn request_state_save(&mut self) -> Result<(), HostOperationError> {
        self.save_requested = true;
        Ok(())
    }
    fn set_acceptance_scale(&mut self, scale: f64) -> Result<(), HostOperationError> {
        if !self.mmc_available {
            return Err(HostOperationError::Unavailable);
        }
        if !scale.is_finite() || scale < 0.0 {
            return Err(HostOperationError::InvalidArgument);
        }
        self.scale = scale;
        Ok(())
    }
    fn owns_completion(&mut self, enabled: bool) -> Result<(), HostOperationError> {
        if !self.mmc_available {
            return Err(HostOperationError::Unavailable);
        }
        self.owns = enabled;
        Ok(())
    }
    fn request_completion(&mut self) -> Result<(), HostOperationError> {
        if !self.mmc_available {
            return Err(HostOperationError::Unavailable);
        }
        if !self.owns {
            return Err(HostOperationError::InvalidArgument);
        }
        self.completion_requested = true;
        Ok(())
    }
}

fn load(kind: Fixture) -> NativeExtension {
    load_native(&fixture_library(kind)).unwrap_or_else(|error| panic!("load {:?}: {error}", kind))
}

#[test]
fn sample_and_second_versions_load_log_observe_and_lifecycle() {
    let sample_path = fixture_library(Fixture::Sample);
    let native = load_native(&sample_path).expect("sample loads");
    assert_eq!(native.name(), "sample");
    assert_eq!(native.version(), "1.0.0");
    assert_eq!(
        native.path(),
        fs::canonicalize(&sample_path).expect("canonical")
    );

    let second = load(Fixture::Second);
    assert_eq!(second.name(), "second");
    assert_eq!(second.version(), "1.0.0");
    assert_ne!(second.path(), native.path());

    let mut runner = ExtensionRunner::new();
    runner
        .push_native(native, br#"{"verbose":true}"#.to_vec())
        .expect("push sample");
    runner
        .push_native(second, b"{}".to_vec())
        .expect("push second");
    let mut host = TestHost::new(ExtensionSimulationKind::Kmc, false);
    let facts = host.facts;
    runner.initialize(&mut host).expect("initialize");
    runner.before_cycle(&mut host).expect("before cycle");
    runner.after_cycle(&mut host, &facts).expect("after cycle");
    runner.before_block(&mut host).expect("before block");
    runner.after_block(&mut host).expect("after block");
    runner.finalize(&mut host).expect("finalize");

    let events = host.events.join("\n");
    assert!(
        events.contains("sample:Info:sample: initialize name=sample"),
        "{events}"
    );
    assert!(events.contains("env=4 particles=3"), "{events}");
    assert!(
        events.contains("dims_status=0 dims=[1, 1, 1, 4]"),
        "{events}"
    );
    assert!(events.contains("particle_status=0 particle0=0"), "{events}");
    assert!(
        events.contains("phase=1 cycles=2 mcs=1 goal=10 energy=-1.25"),
        "{events}"
    );
    assert!(
        events.contains("job=1 kind=0 target=100 temp=300"),
        "{events}"
    );
    assert!(events.contains("prefix=0001"), "{events}");
    assert!(
        events.contains("facts_status=0 facts_outcome=1"),
        "{events}"
    );
    assert!(
        events.contains("sample:Debug:sample: before_cycle"),
        "{events}"
    );
    assert!(
        events.contains("sample:Debug:sample: after_cycle outcome=1"),
        "{events}"
    );
    assert!(
        events.contains("sample:Info:sample: before_block"),
        "{events}"
    );
    assert!(
        events.contains("sample:Info:sample: after_block"),
        "{events}"
    );
    assert!(events.contains("sample:Info:sample: finalize"), "{events}");
    assert!(
        events.contains("second:Info:second: initialize name=second"),
        "{events}"
    );
    assert!(events.contains("second:Info:second: finalize"), "{events}");
}

#[test]
fn incompatible_abi_rejected_before_hooks() {
    let path = fixture_library(Fixture::IncompatibleAbi);
    let error = match load_native(&path) {
        Ok(_) => panic!("compatible ABI accepted"),
        Err(error) => error,
    };
    assert_error(&error, "incompatible extension ABI version 2");
    assert!(error.summary().contains("expected 1"));
    assert!(!error.summary().contains(&path.display().to_string()));
    assert!(error.diagnostic().contains(&path.display().to_string()));
}

#[test]
fn missing_entry_and_null_entry_rejected() {
    let missing_path = fixture_library(Fixture::MissingEntry);
    let error = match load_native(&missing_path) {
        Ok(_) => panic!("missing entry accepted"),
        Err(error) => error,
    };
    assert_error(&error, "missing or unreadable mocassin_extension_entry");
    assert!(
        !error
            .summary()
            .contains(&missing_path.display().to_string())
    );

    let null_path = fixture_library(Fixture::NullEntry);
    let error = match load_native(&null_path) {
        Ok(_) => panic!("null entry accepted"),
        Err(error) => error,
    };
    assert_error(&error, "returned a null descriptor");
    assert!(!error.summary().contains(&null_path.display().to_string()));
}

fn assert_error(error: &ExtensionError, needle: &str) {
    assert!(
        error.summary().contains(needle),
        "summary {:?} missing {needle}",
        error.summary()
    );
}

#[test]
fn native_hook_failures_and_caught_panics_map_to_extension_error() {
    let path = fixture_library(Fixture::Sample);
    let cases = [
        ("fail_initialize", "initialize"),
        ("fail_before_cycle", "before_cycle"),
        ("fail_after_cycle", "after_cycle"),
        ("fail_before_block", "before_block"),
        ("fail_after_block", "after_block"),
        ("fail_finalize", "finalize"),
        ("panic_initialize", "initialize"),
        ("panic_before_cycle", "before_cycle"),
        ("panic_after_cycle", "after_cycle"),
        ("panic_before_block", "before_block"),
        ("panic_after_block", "after_block"),
        ("panic_finalize", "finalize"),
    ];
    for (mode, hook) in cases {
        let config = format!("{{\"{mode}\":true}}").into_bytes();
        let mut runner = ExtensionRunner::new();
        runner
            .push_native(load_native(&path).expect("load"), config)
            .expect("push");
        let mut host = TestHost::new(ExtensionSimulationKind::Kmc, false);
        let facts = host.facts;
        let init = runner.initialize(&mut host);
        let result = match hook {
            "initialize" => init,
            "before_cycle" => init.and_then(|()| runner.before_cycle(&mut host)),
            "after_cycle" => init.and_then(|()| runner.after_cycle(&mut host, &facts)),
            "before_block" => init.and_then(|()| runner.before_block(&mut host)),
            "after_block" => init.and_then(|()| runner.after_block(&mut host)),
            "finalize" => init.and_then(|()| runner.finalize(&mut host)),
            _ => unreachable!(),
        };
        let error = result.expect_err("configured failure");
        assert!(
            error.summary().contains(hook) || error.summary().contains("before_block"),
            "{mode}: {error}"
        );
        assert!(error.summary().contains("sample"), "{mode}: {error}");
        let _ = runner.finalize(&mut host);
    }
}

#[test]
fn native_state_save_config_and_mmc_callback_contract() {
    let path = fixture_library(Fixture::Sample);
    let mut runner = ExtensionRunner::new();
    runner
        .push_native(
            load_native(&path).expect("load"),
            br#"{"request_save":true,"mmc_callbacks":true}"#.to_vec(),
        )
        .expect("push");
    let mut host = TestHost::new(ExtensionSimulationKind::Kmc, false);
    runner.initialize(&mut host).expect("initialize");
    assert!(host.save_requested);
    let events = host.events.join("\n");
    assert!(events.contains("request_state_save status=0"), "{events}");
    assert!(
        events.contains("mmc_callbacks scale=2 owns=2 complete=2"),
        "{events}"
    );
    runner.finalize(&mut host).expect("finalize");

    let mut mmc_host = TestHost::new(ExtensionSimulationKind::Mmc, true);
    let mut mmc_runner = ExtensionRunner::new();
    mmc_runner
        .push_native(
            load_native(&path).expect("load"),
            br#"{"mmc_callbacks":true}"#.to_vec(),
        )
        .expect("push");
    mmc_runner.initialize(&mut mmc_host).expect("initialize");
    let events = mmc_host.events.join("\n");
    assert!(
        events.contains("mmc_callbacks scale=0 owns=0 complete=0"),
        "{events}"
    );
    assert_eq!(mmc_host.scale, 0.5);
    assert!(mmc_host.owns);
    assert!(mmc_host.completion_requested);
    let facts = mmc_host.facts;
    mmc_runner
        .after_cycle(&mut mmc_host, &facts)
        .expect("after");
    mmc_runner.finalize(&mut mmc_host).expect("finalize");
}
