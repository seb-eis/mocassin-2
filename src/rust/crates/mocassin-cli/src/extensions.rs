// SPDX-License-Identifier: MIT

//! CLI extension selector parsing, built-in registry seam, config validation, and job metadata.

use std::collections::BTreeMap;
use std::path::{Path, PathBuf};

use mocassin_extension::{
    ConfigError, Extension, ExtensionError, ExtensionJobMetadata, ExtensionRunner,
    ExtensionSession, ExtensionSimulationKind, NativeExtension, load_native, parse_config_map,
    select_effective_config, validate_config_keys,
};
use mocassin_rng::seed_hash;
use mocassin_solver::kmc::StateSink;
use mocassin_types::JobPackage;

use crate::shard::Shard;

/// A parsed `--extension` selector.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) enum ExtensionSelector {
    /// A filesystem path (validated by the extension loader).
    Path(PathBuf),
    /// A built-in extension name (`builtin:<name>`).
    Builtin(String),
}

/// CLI-side built-in extension registry seam.
///
/// The 19D production implementation (`MmcfeBuiltins`) registers `mmcfe` with its shared checkpoint runtime;
/// `create` may capture the shared runtime in the provider implementation.
pub(crate) trait BuiltinProvider {
    /// Returns whether `name` is registered.
    fn resolve(&self, name: &str) -> bool;
    /// Constructs a built-in extension by registered name.
    fn create(
        &self,
        name: &str,
        metadata: &ExtensionJobMetadata,
    ) -> Result<Box<dyn Extension>, mocassin_extension::ExtensionError>;
    /// Optionally wraps the job state sink (19D uses this to commit an extension-owned checkpoint after each
    /// successful `.mcs` write while sharing the same runtime handle with the built-in).
    fn wrap_state_sink(&self, inner: Box<dyn StateSink>) -> Box<dyn StateSink> {
        inner
    }
}

/// The empty 19C built-in registry.
#[cfg(test)]
pub(crate) struct NoBuiltins;

#[cfg(test)]
impl BuiltinProvider for NoBuiltins {
    fn resolve(&self, _name: &str) -> bool {
        false
    }

    fn create(
        &self,
        name: &str,
        _metadata: &ExtensionJobMetadata,
    ) -> Result<Box<dyn Extension>, mocassin_extension::ExtensionError> {
        Err(mocassin_extension::ExtensionError::selection(format!(
            "unknown built-in extension \"{name}\""
        )))
    }
}

/// Parses one `--extension` value (OS path; `builtin:<name>` on ASCII prefix).
///
/// A non-UTF-8 path remains a `Path` selector so it reaches path policy (exit 17); a non-UTF-8 or malformed
/// `builtin:` name is a malformed-selection error (exit 10).
pub(crate) fn parse_selector(path: &Path) -> Result<ExtensionSelector, String> {
    let builtin_bytes = os_bytes(path);
    let Some(builtin_bytes) = builtin_bytes else {
        return Ok(ExtensionSelector::Path(path.to_path_buf()));
    };
    if let Some(rest) = builtin_bytes.strip_prefix(b"builtin:") {
        let name = std::str::from_utf8(rest)
            .map_err(|_| "the builtin: selector name is not valid UTF-8".to_owned())?;
        validate_builtin_name(name)?;
        return Ok(ExtensionSelector::Builtin(name.to_owned()));
    }
    Ok(ExtensionSelector::Path(path.to_path_buf()))
}

#[cfg(unix)]
fn os_bytes(path: &Path) -> Option<Vec<u8>> {
    use std::os::unix::ffi::OsStrExt;
    Some(path.as_os_str().as_bytes().to_vec())
}

#[cfg(windows)]
fn os_bytes(path: &Path) -> Option<Vec<u8>> {
    use std::os::windows::ffi::OsStrExt;
    let wide: Vec<u16> = path.as_os_str().encode_wide().collect();
    if wide.iter().all(|unit| u32::from(*unit) < 128) {
        Some(wide.into_iter().map(|unit| unit as u8).collect())
    } else if path.to_str().is_none() {
        // Non-UTF-8 Windows paths cannot carry the ASCII builtin: prefix expectation; send them to path policy.
        None
    } else {
        Some(path.as_os_str().to_string_lossy().into_owned().into_bytes())
    }
}

#[cfg(not(any(unix, windows)))]
fn os_bytes(path: &Path) -> Option<Vec<u8>> {
    path.to_str().map(|text| text.as_bytes().to_vec())
}

fn validate_builtin_name(name: &str) -> Result<(), String> {
    if name.is_empty() {
        return Err("the builtin: selector needs a non-empty name".to_owned());
    }
    if name.len() > 64 {
        return Err("the builtin: selector name must be at most 64 bytes".to_owned());
    }
    Ok(())
}

/// One selected extension slot awaiting native loading/built-in creation.
pub(crate) enum PendingExtension {
    /// A registered built-in selected by name.
    Builtin {
        /// Registered built-in name.
        name: String,
    },
    /// A native path selected explicitly; `loaded` caches the pre-shard descriptor resolution.
    Native {
        /// Selector path as supplied.
        path: PathBuf,
        /// Deferred load result when a CLI config map required pre-shard name resolution.
        loaded: Option<Result<NativeExtension, ExtensionError>>,
    },
}

/// Error from pre-shard extension config-key validation.
pub(crate) enum PreloadError {
    /// CLI/selection error (exit 10) before the shard is created.
    InvalidArguments(String),
    /// Extension validation error (exit 17) deferred until after shard/log setup.
    Extension(ExtensionError),
}

/// Builds ordered pending slots from parsed selectors.
pub(crate) fn pending_slots(selectors: &[ExtensionSelector]) -> Vec<PendingExtension> {
    selectors
        .iter()
        .map(|selector| match selector {
            ExtensionSelector::Builtin(name) => PendingExtension::Builtin { name: name.clone() },
            ExtensionSelector::Path(path) => PendingExtension::Native {
                path: path.clone(),
                loaded: None,
            },
        })
        .collect()
}

/// When a CLI config map is present, loads native descriptors to learn selected names and validates the map
/// keys. Path/load/ABI/duplicate errors are returned as [`PreloadError::Extension`] (reported after shard
/// setup); unknown keys are [`PreloadError::InvalidArguments`] (exit 10 before shard).
pub(crate) fn preload_for_config(
    slots: &mut [PendingExtension],
    cli_config: Option<&BTreeMap<String, Vec<u8>>>,
) -> Result<(), PreloadError> {
    let Some(cli_config) = cli_config else {
        return Ok(());
    };
    let mut names: Vec<String> = Vec::new();
    let mut paths: Vec<PathBuf> = Vec::new();
    for slot in slots.iter_mut() {
        match slot {
            PendingExtension::Builtin { name } => names.push(name.clone()),
            PendingExtension::Native { path, loaded } => {
                if loaded.is_none() {
                    *loaded = Some(load_native(path));
                }
                match loaded.as_ref() {
                    Some(Ok(native)) => {
                        names.push(native.name().to_owned());
                        paths.push(native.path().to_path_buf());
                    }
                    Some(Err(error)) => return Err(PreloadError::Extension(error.clone())),
                    None => unreachable!(),
                }
            }
        }
    }
    for (index, name) in names.iter().enumerate() {
        if names[..index].iter().any(|previous| previous == name) {
            return Err(PreloadError::Extension(ExtensionError::duplicate_name(
                name,
            )));
        }
    }
    for (index, path) in paths.iter().enumerate() {
        if paths[..index].iter().any(|previous| previous == path) {
            return Err(PreloadError::Extension(ExtensionError::duplicate_path(
                path,
            )));
        }
    }
    if let Err(error) = validate_config_keys(Some(cli_config), names.iter().map(String::as_str)) {
        return Err(PreloadError::InvalidArguments(error.to_string()));
    }
    Ok(())
}

/// Loads/creates all selected extensions in order, selects their per-name config, and builds a session.
///
/// # Errors
///
/// Returns a path-sanitized-summary [`ExtensionError`] for load/ABI/built-in/config/duplicate failures.
pub(crate) fn build_extension_session(
    slots: &mut [PendingExtension],
    cli_config: Option<&BTreeMap<String, Vec<u8>>>,
    job: &JobPackage,
    metadata: ExtensionJobMetadata,
    builtins: &dyn BuiltinProvider,
) -> Result<ExtensionSession, ExtensionError> {
    let package_entries: Vec<(String, String)> = job
        .extensions
        .iter()
        .map(|entry| (entry.id.clone(), entry.config_json.clone()))
        .collect();
    let mut runner = ExtensionRunner::new();
    for slot in slots.iter_mut() {
        match slot {
            PendingExtension::Builtin { name } => {
                let extension = builtins.create(name, &metadata)?;
                let version = extension.version().to_owned();
                let selected = select_effective_config(cli_config, &package_entries, name)
                    .map_err(|error| {
                        ExtensionError::selection(format!(
                            "invalid configuration for extension \"{name}\": {error}"
                        ))
                    })?;
                tracing::info!(
                    extension = %name,
                    version = %version,
                    path = %format!("builtin:{name}"),
                    config_source = selected.source.as_str(),
                    "extension loaded"
                );
                runner.push_builtin(extension, selected.bytes.to_vec())?;
            }
            PendingExtension::Native { path, loaded } => {
                let native = match loaded.take() {
                    Some(result) => result?,
                    None => load_native(path)?,
                };
                let name = native.name().to_owned();
                let version = native.version().to_owned();
                let canonical = native.path().to_path_buf();
                let selected = select_effective_config(cli_config, &package_entries, &name)
                    .map_err(|error| {
                        ExtensionError::selection(format!(
                            "invalid configuration for extension \"{name}\": {error}"
                        ))
                    })?;
                tracing::info!(
                    extension = %name,
                    version = %version,
                    path = %canonical.display(),
                    config_source = selected.source.as_str(),
                    "extension loaded"
                );
                runner.push_native(native, selected.bytes.to_vec())?;
            }
        }
    }
    Ok(ExtensionSession::new(runner, metadata))
}

/// Parses the optional CLI `--extension-config` document into a name-keyed map.
pub(crate) fn parse_cli_config(
    input: Option<&str>,
) -> Result<Option<BTreeMap<String, Vec<u8>>>, ConfigError> {
    // Debug-only hook: Linux caps one argv string at 128 KiB, below the 256 KiB CLI cap, so the
    // process-level CLI test uses this hook to exercise the real oversize path in the binary.
    #[cfg(debug_assertions)]
    if input.is_some()
        && let Ok(value) = std::env::var("MOCASSIN_SIM_TEST_OVERSIZED_EXTENSION_CONFIG_BYTES")
        && let Ok(padding) = value.parse::<usize>()
    {
        let oversized = format!(r#"{{"sample":{{"pad":"{}"}}}}"#, "x".repeat(padding));
        return Some(parse_config_map(&oversized)).transpose();
    }
    input.map(parse_config_map).transpose()
}

/// Validates selector syntax and unknown built-in names against the provider.
pub(crate) fn validate_builtin_selectors(
    selectors: &[ExtensionSelector],
    provider: &dyn BuiltinProvider,
) -> Result<(), String> {
    for selector in selectors {
        if let ExtensionSelector::Builtin(name) = selector
            && !provider.resolve(name)
        {
            return Err(format!("unknown built-in extension \"{name}\""));
        }
    }
    Ok(())
}

/// Builds immutable job metadata for one extension run after the shard is resolved.
pub(crate) fn build_job_metadata(job: &JobPackage, shard: &Shard) -> ExtensionJobMetadata {
    let kind = match job.kind {
        mocassin_types::SimulationKind::Kmc => ExtensionSimulationKind::Kmc,
        mocassin_types::SimulationKind::Mmc => ExtensionSimulationKind::Mmc,
    };
    ExtensionJobMetadata::new(
        job.job_id,
        kind,
        job.model.signature.clone(),
        job.settings.temperature_k,
        job.settings.break_tolerance.unwrap_or(0.0),
        job.settings.target_mcsp,
        seed_hash(&job.seed),
        shard.directory.clone(),
        shard.prefix.clone(),
    )
}

/// Ensures the resolved shard directory is UTF-8 when an extension is selected (C ABI metadata string).
pub(crate) fn ensure_utf8_shard_dir(shard: &Shard) -> Result<(), String> {
    if shard.directory.to_str().is_some() {
        Ok(())
    } else {
        Err(
            "the resolved shard directory must be valid UTF-8 when an extension is selected"
                .to_owned(),
        )
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn builtin_selector_syntax_and_path_distinction() {
        assert_eq!(
            parse_selector(Path::new("builtin:mmcfe")).expect("builtin"),
            ExtensionSelector::Builtin("mmcfe".to_owned())
        );
        assert_eq!(
            parse_selector(Path::new("./builtin:mmcfe")).expect("path"),
            ExtensionSelector::Path(PathBuf::from("./builtin:mmcfe"))
        );
        assert!(parse_selector(Path::new("builtin:")).is_err());
        assert!(parse_selector(Path::new(&format!("builtin:{}", "x".repeat(65)))).is_err());
        assert_eq!(
            parse_selector(Path::new("/opt/libx.so")).expect("path"),
            ExtensionSelector::Path(PathBuf::from("/opt/libx.so"))
        );
        #[cfg(unix)]
        {
            use std::os::unix::ffi::OsStringExt;
            let non_utf8 =
                PathBuf::from(std::ffi::OsString::from_vec(vec![0xff, b'.', b's', b'o']));
            assert_eq!(
                parse_selector(&non_utf8).expect("path selector"),
                ExtensionSelector::Path(non_utf8)
            );
            let bad_builtin = PathBuf::from(std::ffi::OsString::from_vec(
                b"builtin:".iter().copied().chain([0xff]).collect(),
            ));
            assert!(parse_selector(&bad_builtin).is_err());
        }
    }

    #[test]
    fn oversized_cli_config_is_rejected_before_parsing() {
        let oversized = format!(r#"{{"sample":{{"x":"{}"}}}}"#, "a".repeat(262_144));
        let error = parse_cli_config(Some(&oversized)).expect_err("oversized");
        assert!(matches!(error, ConfigError::TooLarge { .. }));
        assert!(parse_cli_config(None).expect("none").is_none());
    }

    #[test]
    fn builtin_registry_resolves_and_unknown_is_rejected() {
        struct Fake;
        impl BuiltinProvider for Fake {
            fn resolve(&self, name: &str) -> bool {
                name == "fake"
            }
            fn create(
                &self,
                _name: &str,
                _metadata: &ExtensionJobMetadata,
            ) -> Result<Box<dyn Extension>, mocassin_extension::ExtensionError> {
                Err(mocassin_extension::ExtensionError::selection("test"))
            }
        }
        let fake = Fake;
        assert!(
            validate_builtin_selectors(&[ExtensionSelector::Builtin("fake".to_owned())], &fake)
                .is_ok()
        );
        assert!(
            validate_builtin_selectors(&[ExtensionSelector::Builtin("missing".to_owned())], &fake)
                .is_err()
        );
        assert!(!NoBuiltins.resolve("mmcfe"));
    }
}
