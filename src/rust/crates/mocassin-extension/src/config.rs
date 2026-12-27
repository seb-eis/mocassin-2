// SPDX-License-Identifier: MIT

//! Bounded JSON extension configuration validation and per-name source selection.

use std::borrow::Cow;
use std::collections::{BTreeMap, BTreeSet};
use std::fmt;

use serde_json::Value;

pub use crate::abi::{MAX_CONFIG_BYTES, MIN_CONFIG_BYTES};

/// Where an extension's effective configuration came from.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ConfigSource {
    /// A key in the CLI `--extension-config` map.
    Cli,
    /// The job package `extensions[]` entry matched by extension name.
    Job,
    /// The built-in empty object default `{}`.
    Default,
}

impl ConfigSource {
    /// Returns the lowercase log label.
    #[must_use]
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Cli => "cli",
            Self::Job => "job",
            Self::Default => "default",
        }
    }
}

/// Configuration validation/selection error (path-free message).
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ConfigError {
    /// Input is shorter than the minimum `{}` object.
    TooSmall {
        /// Actual byte length.
        len: usize,
    },
    /// Input exceeds the 256 KiB cap.
    TooLarge {
        /// Actual byte length.
        len: usize,
        /// Maximum allowed bytes.
        max: usize,
    },
    /// Input is not valid UTF-8.
    InvalidUtf8,
    /// Input is not valid JSON.
    InvalidJson(String),
    /// Top-level JSON value is not an object.
    NotObject,
    /// A CLI map value is not an object.
    CliValueNotObject(String),
    /// A CLI map key does not name an explicitly selected extension.
    UnknownKey(String),
    /// A matched package config is invalid.
    Package {
        /// Extension name.
        extension: String,
        /// Underlying validation reason.
        reason: String,
    },
}

impl fmt::Display for ConfigError {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::TooSmall { len } => {
                write!(
                    formatter,
                    "extension config is empty or truncated ({len} bytes)"
                )
            }
            Self::TooLarge { len, max } => {
                write!(
                    formatter,
                    "extension config is {len} bytes; the maximum is {max}"
                )
            }
            Self::InvalidUtf8 => formatter.write_str("extension config is not valid UTF-8"),
            Self::InvalidJson(detail) => {
                write!(formatter, "extension config is not valid JSON: {detail}")
            }
            Self::NotObject => formatter.write_str("extension config must be a JSON object"),
            Self::CliValueNotObject(key) => {
                write!(
                    formatter,
                    "extension config value for \"{key}\" must be a JSON object"
                )
            }
            Self::UnknownKey(key) => write!(
                formatter,
                "extension config key \"{key}\" does not match any selected extension"
            ),
            Self::Package { extension, reason } => {
                write!(
                    formatter,
                    "package config for extension \"{extension}\" is invalid: {reason}"
                )
            }
        }
    }
}

impl std::error::Error for ConfigError {}

/// Checks UTF-8, size bounds, JSON syntax, and top-level object shape.
///
/// # Errors
///
/// Returns a [`ConfigError`] for any violated bound or JSON rule.
pub fn validate_config(bytes: &[u8]) -> Result<(), ConfigError> {
    if bytes.len() > MAX_CONFIG_BYTES {
        return Err(ConfigError::TooLarge {
            len: bytes.len(),
            max: MAX_CONFIG_BYTES,
        });
    }
    if bytes.len() < MIN_CONFIG_BYTES {
        return Err(ConfigError::TooSmall { len: bytes.len() });
    }
    let text = core::str::from_utf8(bytes).map_err(|_| ConfigError::InvalidUtf8)?;
    let value: Value =
        serde_json::from_str(text).map_err(|error| ConfigError::InvalidJson(error.to_string()))?;
    if !value.is_object() {
        return Err(ConfigError::NotObject);
    }
    Ok(())
}

/// Parses a CLI `--extension-config` document: a bounded object mapping names to objects.
///
/// Each value is serialized as compact JSON object bytes for the extension's effective config.
///
/// # Errors
///
/// Returns a [`ConfigError`] for size, UTF-8, JSON, or shape violations.
pub fn parse_config_map(input: &str) -> Result<BTreeMap<String, Vec<u8>>, ConfigError> {
    let bytes = input.as_bytes();
    if bytes.len() > MAX_CONFIG_BYTES {
        return Err(ConfigError::TooLarge {
            len: bytes.len(),
            max: MAX_CONFIG_BYTES,
        });
    }
    if bytes.len() < MIN_CONFIG_BYTES {
        return Err(ConfigError::TooSmall { len: bytes.len() });
    }
    let value: Value =
        serde_json::from_str(input).map_err(|error| ConfigError::InvalidJson(error.to_string()))?;
    let Value::Object(map) = value else {
        return Err(ConfigError::NotObject);
    };
    let mut result = BTreeMap::new();
    for (name, value) in map {
        if !value.is_object() {
            return Err(ConfigError::CliValueNotObject(name));
        }
        let bytes = serde_json::to_vec(&value)
            .map_err(|error| ConfigError::InvalidJson(error.to_string()))?;
        validate_config(&bytes)?;
        result.insert(name, bytes);
    }
    Ok(result)
}

/// Rejects CLI config map keys that do not name an explicitly selected extension.
///
/// # Errors
///
/// Returns [`ConfigError::UnknownKey`] for the first unknown key.
pub fn validate_config_keys<'a>(
    cli: Option<&BTreeMap<String, Vec<u8>>>,
    selected_names: impl IntoIterator<Item = &'a str>,
) -> Result<(), ConfigError> {
    let Some(cli) = cli else {
        return Ok(());
    };
    let selected: BTreeSet<&str> = selected_names.into_iter().collect();
    for key in cli.keys() {
        if !selected.contains(key.as_str()) {
            return Err(ConfigError::UnknownKey(key.clone()));
        }
    }
    Ok(())
}

/// Selected effective configuration for one extension.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SelectedConfig<'a> {
    /// Validated JSON object bytes passed to `initialize` and `config`.
    pub bytes: Cow<'a, [u8]>,
    /// Where the bytes came from.
    pub source: ConfigSource,
}

/// Selects per-name configuration with `CLI map key > package entry > {}` precedence.
///
/// A missing CLI key falls through to the package entry; an invalid matched package entry is an error.
///
/// # Errors
///
/// Returns [`ConfigError::Package`] when a matched package entry is not a valid bounded JSON object.
pub fn select_effective_config<'a>(
    cli: Option<&'a BTreeMap<String, Vec<u8>>>,
    package_entries: &'a [(String, String)],
    name: &str,
) -> Result<SelectedConfig<'a>, ConfigError> {
    if let Some(cli) = cli
        && let Some(bytes) = cli.get(name)
    {
        return Ok(SelectedConfig {
            bytes: Cow::Borrowed(bytes.as_slice()),
            source: ConfigSource::Cli,
        });
    }
    if let Some((_, config_json)) = package_entries.iter().find(|(id, _)| id == name) {
        let bytes = config_json.as_bytes();
        validate_config(bytes).map_err(|error| ConfigError::Package {
            extension: name.to_owned(),
            reason: error.to_string(),
        })?;
        return Ok(SelectedConfig {
            bytes: Cow::Borrowed(bytes),
            source: ConfigSource::Job,
        });
    }
    Ok(SelectedConfig {
        bytes: Cow::Borrowed(b"{}".as_slice()),
        source: ConfigSource::Default,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn config_validation_enforces_object_json_and_bounds() {
        assert!(validate_config(b"{}").is_ok());
        assert!(validate_config(b" \n { \"a\": 1 } \t").is_ok());
        assert!(validate_config(b"").is_err());
        assert!(validate_config(b"[]").is_err());
        assert!(validate_config(b"\"x\"").is_err());
        assert!(validate_config(b"null").is_err());
        assert!(validate_config(b"{").is_err());
        assert!(validate_config(&[0xff, 0x00]).is_err());
        let too_large = vec![b' '; MAX_CONFIG_BYTES + 1];
        assert!(matches!(
            validate_config(&too_large),
            Err(ConfigError::TooLarge { .. })
        ));
        let mut exact = vec![b' '; MAX_CONFIG_BYTES];
        exact[0] = b'{';
        exact[MAX_CONFIG_BYTES - 1] = b'}';
        assert!(validate_config(&exact).is_ok());
    }

    #[test]
    fn config_map_validation_enforces_value_objects_and_total_cap() {
        let map = parse_config_map(r#"{"sample":{"a":1},"other":{"b":1.0}}"#).expect("map");
        assert_eq!(map.len(), 2);
        assert_eq!(map["sample"], br#"{"a":1}"#);
        assert_eq!(map["other"], br#"{"b":1.0}"#);
        assert!(matches!(
            parse_config_map(r#"{"sample":[]}"#),
            Err(ConfigError::CliValueNotObject(_))
        ));
        assert!(matches!(
            parse_config_map("[]"),
            Err(ConfigError::NotObject)
        ));
        assert!(matches!(
            parse_config_map("{}trailing"),
            Err(ConfigError::InvalidJson(_))
        ));
        assert!(parse_config_map("{}").expect("empty map").is_empty());
        let big = format!(r#"{{"sample":{{"x":"{}"}}}}"#, "a".repeat(MAX_CONFIG_BYTES));
        assert!(matches!(
            parse_config_map(&big),
            Err(ConfigError::TooLarge { .. })
        ));
    }

    #[test]
    fn config_source_precedence_is_cli_then_package_then_default() {
        let cli = parse_config_map(r#"{"sample":{"from":"cli"}}"#).expect("cli map");
        let package = vec![
            ("sample".to_owned(), r#"{"from":"job","n":1.0}"#.to_owned()),
            ("second".to_owned(), r#"{"from":"job2"}"#.to_owned()),
        ];
        let cli_selected = select_effective_config(Some(&cli), &package, "sample").expect("sample");
        assert_eq!(cli_selected.source, ConfigSource::Cli);
        assert_eq!(cli_selected.bytes.as_ref(), br#"{"from":"cli"}"#);

        let job_selected = select_effective_config(Some(&cli), &package, "second").expect("second");
        assert_eq!(job_selected.source, ConfigSource::Job);
        assert_eq!(job_selected.bytes.as_ref(), br#"{"from":"job2"}"#);

        let default_selected =
            select_effective_config(Some(&cli), &package, "third").expect("third");
        assert_eq!(default_selected.source, ConfigSource::Default);
        assert_eq!(default_selected.bytes.as_ref(), b"{}");

        let package_exact = select_effective_config(None, &package, "sample").expect("package");
        assert_eq!(package_exact.bytes.as_ref(), br#"{"from":"job","n":1.0}"#);

        let bad_package = vec![("bad".to_owned(), "[]".to_owned())];
        assert!(matches!(
            select_effective_config(None, &bad_package, "bad"),
            Err(ConfigError::Package { .. })
        ));
    }

    #[test]
    fn unknown_cli_config_keys_are_rejected() {
        let cli = parse_config_map(r#"{"sample":{},"extra":{}}"#).expect("cli map");
        assert!(validate_config_keys(Some(&cli), ["sample", "second"]).is_err());
        assert!(validate_config_keys(Some(&cli), ["sample", "extra"]).is_ok());
        assert!(validate_config_keys(None, ["sample"]).is_ok());
    }
}
