// SPDX-License-Identifier: MIT

//! Extension error type with separate full diagnostics and path-free summaries.

use std::fmt;
use std::path::{Path, PathBuf};

/// An extension loading or runtime failure.
///
/// `summary()` is safe for `solver.json.error` and omits extension filesystem paths; `diagnostic()`/`Display`
/// carry the full context (including the path) for structured logs and process diagnostics.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ExtensionError {
    summary: String,
    detail: String,
    path: Option<PathBuf>,
}

impl ExtensionError {
    pub(crate) fn new(summary: impl Into<String>, detail: impl Into<String>) -> Self {
        Self {
            summary: summary.into(),
            detail: detail.into(),
            path: None,
        }
    }

    pub(crate) fn with_path(
        path: &Path,
        summary: impl Into<String>,
        detail: impl Into<String>,
    ) -> Self {
        Self {
            summary: summary.into(),
            detail: detail.into(),
            path: Some(path.to_path_buf()),
        }
    }

    pub(crate) fn path_policy(path: &Path, reason: &str) -> Self {
        Self::with_path(
            path,
            format!("extension path rejected: {reason}"),
            format!("extension path rejected: {reason}"),
        )
    }

    pub(crate) fn load(path: &Path, reason: &str) -> Self {
        Self::with_path(
            path,
            "failed to load extension library",
            format!("failed to load extension library: {reason}"),
        )
    }

    pub(crate) fn abi(
        path: Option<&Path>,
        summary: impl Into<String>,
        detail: impl Into<String>,
    ) -> Self {
        let summary = summary.into();
        let detail = detail.into();
        match path {
            Some(path) => Self::with_path(path, summary, detail),
            None => Self::new(summary, detail),
        }
    }

    pub(crate) fn config(extension: &str, reason: &str) -> Self {
        let summary = format!("invalid configuration for extension \"{extension}\": {reason}");
        Self::new(summary.clone(), summary)
    }

    /// Creates an extension selection error (path-free summary).
    #[must_use]
    pub fn selection(reason: impl Into<String>) -> Self {
        let reason = reason.into();
        let summary = format!("extension selection error: {reason}");
        Self::new(summary.clone(), summary)
    }

    /// Creates a duplicate-path error (summary omits the path; diagnostic carries it).
    #[must_use]
    pub fn duplicate_path(path: &Path) -> Self {
        Self::with_path(
            path,
            "duplicate extension path in one invocation",
            "duplicate extension path in one invocation",
        )
    }

    /// Creates a duplicate-name error.
    #[must_use]
    pub fn duplicate_name(name: &str) -> Self {
        let summary = format!("duplicate extension name \"{name}\" in one invocation");
        Self::new(summary.clone(), summary)
    }

    /// Creates a hook failure error for a built-in extension.
    #[must_use]
    pub fn hook(extension: &str, hook: &'static str, message: &str) -> Self {
        let summary = format!("extension \"{extension}\" failed in {hook}: {message}");
        Self::new(summary.clone(), summary)
    }

    pub(crate) fn panic(extension: &str, hook: &'static str, message: &str) -> Self {
        let summary = format!("extension \"{extension}\" panicked in {hook}: {message}");
        Self::new(summary.clone(), summary)
    }

    /// Returns the path-free summary suitable for `solver.json.error`.
    #[must_use]
    pub fn summary(&self) -> &str {
        &self.summary
    }

    /// Returns the full diagnostic including the path when known, for logs/stderr.
    #[must_use]
    pub fn diagnostic(&self) -> String {
        match &self.path {
            Some(path) => format!("{} (path: {})", self.detail, path.display()),
            None => self.detail.clone(),
        }
    }

    /// Returns the rejected/loaded path when this error is associated with one.
    #[must_use]
    pub fn path(&self) -> Option<&Path> {
        self.path.as_deref()
    }
}

impl fmt::Display for ExtensionError {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        formatter.write_str(&self.diagnostic())
    }
}

impl std::error::Error for ExtensionError {}
