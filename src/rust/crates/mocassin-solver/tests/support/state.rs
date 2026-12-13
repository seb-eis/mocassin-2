// SPDX-License-Identifier: MIT

//! Shared helpers for the 18A state-file acceptance tests.

#![allow(dead_code)]

use std::fs;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};

use mocassin_state::{McsState, StateReader};

static TEST_SEQUENCE: AtomicU64 = AtomicU64::new(0);

/// A temporary directory removed on drop.
pub struct TestDir(PathBuf);

impl TestDir {
    pub fn new(name: &str) -> Self {
        let path = std::env::temp_dir().join(format!(
            "mocassin-solver-state-{}-{}-{}",
            std::process::id(),
            name,
            TEST_SEQUENCE.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir_all(&path).expect("test directory");
        Self(path)
    }

    pub fn path(&self) -> &Path {
        &self.0
    }
}

impl Drop for TestDir {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

/// Reads and validates a state file with the neutral reader.
pub fn read(path: &Path) -> McsState {
    StateReader::new().read_path(path).expect("state reads")
}
