// SPDX-License-Identifier: MIT

//! The atomic `.mcs` writer.

use std::ffi::OsString;
use std::fs::{self, File, OpenOptions};
use std::io::{self, BufWriter, Write};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};

use serde::Serialize;

use crate::document::McsState;
use crate::error::StateError;
use crate::limits::StateLimits;

static TEMP_SEQUENCE: AtomicU64 = AtomicU64::new(0);

/// The internal filesystem seam used by the atomic writer and its failure tests.
trait FileOps {
    fn open_temp(&self, path: &Path) -> io::Result<File>;
    fn sync_all(&self, file: &File) -> io::Result<()>;
    fn rename(&self, from: &Path, to: &Path) -> io::Result<()>;
    fn remove_file(&self, path: &Path) -> io::Result<()>;
    fn sync_dir(&self, path: &Path) -> io::Result<()>;
    fn supports_atomic_replace(&self) -> bool;
}

struct SystemFileOps;

impl FileOps for SystemFileOps {
    fn open_temp(&self, path: &Path) -> io::Result<File> {
        OpenOptions::new().write(true).create_new(true).open(path)
    }

    fn sync_all(&self, file: &File) -> io::Result<()> {
        file.sync_all()
    }

    fn rename(&self, from: &Path, to: &Path) -> io::Result<()> {
        fs::rename(from, to)
    }

    fn remove_file(&self, path: &Path) -> io::Result<()> {
        fs::remove_file(path)
    }

    fn sync_dir(&self, path: &Path) -> io::Result<()> {
        sync_dir(path)
    }

    fn supports_atomic_replace(&self) -> bool {
        cfg!(unix)
    }
}

/// The atomic `.mcs` writer.
pub struct StateWriter {
    limits: StateLimits,
    keep_backup: bool,
    ops: Box<dyn FileOps>,
}

impl StateWriter {
    /// Creates a writer with the 3.5 GiB default cap and backup enabled.
    #[must_use]
    pub fn new() -> Self {
        Self {
            limits: StateLimits::write_default(),
            keep_backup: true,
            ops: Box::new(SystemFileOps),
        }
    }

    /// Creates a writer with explicit limits.
    #[must_use]
    pub fn with_limits(limits: StateLimits) -> Self {
        Self {
            limits,
            ..Self::new()
        }
    }

    /// Enables or disables the previous-target `.bak`.
    #[must_use]
    pub fn with_backup(mut self, keep_backup: bool) -> Self {
        self.keep_backup = keep_backup;
        self
    }

    /// Returns the configured encoded-size cap.
    #[must_use]
    pub const fn max_encoded_bytes(&self) -> u64 {
        self.limits.max_encoded_bytes
    }

    #[cfg(test)]
    fn with_ops(limits: StateLimits, keep_backup: bool, ops: Box<dyn FileOps>) -> Self {
        Self {
            limits,
            keep_backup,
            ops,
        }
    }

    /// Validates and encodes one document to bytes.
    ///
    /// # Errors
    ///
    /// Returns a validation, size-cap, or encoding error.
    pub fn write_bytes(&self, state: &McsState) -> Result<Vec<u8>, StateError> {
        state.validate()?;
        let (buffer, _) = self.encode(state, Vec::new())?;
        Ok(buffer)
    }

    /// Validates, encodes, and atomically writes one document.
    ///
    /// # Errors
    ///
    /// Returns a validation, size-cap, encoding, or I/O error. A failed write never leaves a partial target.
    pub fn write_path(&self, state: &McsState, path: &Path) -> Result<(), StateError> {
        state.validate()?;
        let file_name = path.file_name().ok_or_else(|| StateError::Io {
            path: path.to_path_buf(),
            stage: "target path",
            source: io::Error::new(
                io::ErrorKind::InvalidInput,
                "the target path has no file name",
            ),
        })?;
        let directory = path.parent().unwrap_or_else(|| Path::new("."));
        let temp_path = temp_path(directory, file_name);
        let mut guard = TempGuard::new(temp_path.clone());

        let file = self
            .ops
            .open_temp(&temp_path)
            .map_err(|source| StateError::Io {
                path: temp_path.clone(),
                stage: "create temp",
                source,
            })?;
        let (mut buffered, _) = self.encode(state, BufWriter::new(file))?;
        buffered.flush().map_err(|source| StateError::Io {
            path: temp_path.clone(),
            stage: "flush",
            source,
        })?;
        let file = buffered.into_inner().map_err(|error| StateError::Io {
            path: temp_path.clone(),
            stage: "flush",
            source: error.into_error(),
        })?;
        self.ops.sync_all(&file).map_err(|source| StateError::Io {
            path: temp_path.clone(),
            stage: "fsync",
            source,
        })?;

        let target_exists = path.exists();
        let backup_path = backup_path(path);
        let mut backup_moved = false;
        if target_exists && self.keep_backup {
            remove_if_exists(self.ops.as_ref(), &backup_path).map_err(|source| StateError::Io {
                path: backup_path.clone(),
                stage: "remove old backup",
                source,
            })?;
            self.ops
                .rename(path, &backup_path)
                .map_err(|source| StateError::Io {
                    path: path.to_path_buf(),
                    stage: "move previous target to backup",
                    source,
                })?;
            backup_moved = true;
        } else if target_exists && !self.ops.supports_atomic_replace() {
            self.ops
                .remove_file(path)
                .map_err(|source| StateError::Io {
                    path: path.to_path_buf(),
                    stage: "remove target before rename",
                    source,
                })?;
        }

        if let Err(source) = self.ops.rename(&temp_path, path) {
            if backup_moved {
                let _ = self.ops.rename(&backup_path, path);
            }
            return Err(StateError::Io {
                path: path.to_path_buf(),
                stage: "rename temp to target",
                source,
            });
        }
        guard.commit();
        self.ops
            .sync_dir(directory)
            .map_err(|source| StateError::Io {
                path: directory.to_path_buf(),
                stage: "fsync directory",
                source,
            })?;
        Ok(())
    }

    fn encode<W: Write>(&self, state: &McsState, writer: W) -> Result<(W, u64), StateError> {
        let mut capped = CappedWriter::new(writer, self.limits.max_encoded_bytes);
        let result = {
            let mut serializer = rmp_serde::Serializer::new(&mut capped).with_struct_map();
            state.serialize(&mut serializer)
        };
        match result {
            Ok(()) => {
                let written = capped.written;
                Ok((capped.into_inner(), written))
            }
            Err(_) if capped.overflowed => Err(StateError::SizeCap {
                limit: self.limits.max_encoded_bytes,
                observed: capped.written,
            }),
            Err(error) => Err(StateError::Encode {
                message: error.to_string(),
            }),
        }
    }
}

impl Default for StateWriter {
    fn default() -> Self {
        Self::new()
    }
}

struct CappedWriter<W> {
    inner: W,
    limit: u64,
    written: u64,
    overflowed: bool,
}

impl<W> CappedWriter<W> {
    fn new(inner: W, limit: u64) -> Self {
        Self {
            inner,
            limit,
            written: 0,
            overflowed: false,
        }
    }

    fn into_inner(self) -> W {
        self.inner
    }
}

impl<W: Write> Write for CappedWriter<W> {
    fn write(&mut self, buffer: &[u8]) -> io::Result<usize> {
        let next = self
            .written
            .checked_add(buffer.len() as u64)
            .ok_or_else(|| io::Error::other(".mcs encoded size overflow"))?;
        if next > self.limit {
            self.overflowed = true;
            return Err(io::Error::other(format!(
                ".mcs encoded size exceeds the {} byte cap",
                self.limit
            )));
        }
        let written = self.inner.write(buffer)?;
        self.written += written as u64;
        Ok(written)
    }

    fn flush(&mut self) -> io::Result<()> {
        self.inner.flush()
    }
}

struct TempGuard {
    path: Option<PathBuf>,
}

impl TempGuard {
    fn new(path: PathBuf) -> Self {
        Self { path: Some(path) }
    }

    fn commit(&mut self) {
        self.path = None;
    }
}

impl Drop for TempGuard {
    fn drop(&mut self) {
        if let Some(path) = self.path.take() {
            let _ = fs::remove_file(path);
        }
    }
}

fn temp_path(directory: &Path, file_name: &std::ffi::OsStr) -> PathBuf {
    let sequence = TEMP_SEQUENCE.fetch_add(1, Ordering::Relaxed);
    let mut name = OsString::from(".");
    name.push(file_name);
    name.push(format!(".{}.{}.tmp", std::process::id(), sequence));
    directory.join(name)
}

fn backup_path(path: &Path) -> PathBuf {
    let mut name = path.as_os_str().to_os_string();
    name.push(".bak");
    PathBuf::from(name)
}

fn remove_if_exists(ops: &dyn FileOps, path: &Path) -> io::Result<()> {
    match ops.remove_file(path) {
        Ok(()) => Ok(()),
        Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(()),
        Err(error) => Err(error),
    }
}

#[cfg(unix)]
fn sync_dir(path: &Path) -> io::Result<()> {
    File::open(path)?.sync_all()
}

#[cfg(not(unix))]
fn sync_dir(_path: &Path) -> io::Result<()> {
    Ok(())
}

#[cfg(test)]
mod tests {
    use std::sync::atomic::AtomicU64;

    use super::*;

    static TEST_SEQUENCE: AtomicU64 = AtomicU64::new(0);

    struct TestDir(PathBuf);

    impl TestDir {
        fn new(name: &str) -> Self {
            let path = std::env::temp_dir().join(format!(
                "mocassin-state-{}-{}-{}",
                std::process::id(),
                name,
                TEST_SEQUENCE.fetch_add(1, Ordering::Relaxed)
            ));
            fs::create_dir_all(&path).expect("test directory");
            Self(path)
        }

        fn path(&self) -> &Path {
            &self.0
        }
    }

    impl Drop for TestDir {
        fn drop(&mut self) {
            let _ = fs::remove_dir_all(&self.0);
        }
    }

    struct FailingRenameOps {
        atomic: bool,
    }

    impl FileOps for FailingRenameOps {
        fn open_temp(&self, path: &Path) -> io::Result<File> {
            SystemFileOps.open_temp(path)
        }

        fn sync_all(&self, file: &File) -> io::Result<()> {
            SystemFileOps.sync_all(file)
        }

        fn rename(&self, _from: &Path, _to: &Path) -> io::Result<()> {
            Err(io::Error::other("injected final rename failure"))
        }

        fn remove_file(&self, path: &Path) -> io::Result<()> {
            SystemFileOps.remove_file(path)
        }

        fn sync_dir(&self, path: &Path) -> io::Result<()> {
            SystemFileOps.sync_dir(path)
        }

        fn supports_atomic_replace(&self) -> bool {
            self.atomic
        }
    }

    fn no_temp_files(directory: &Path) -> bool {
        fs::read_dir(directory).expect("read dir").all(|entry| {
            !entry
                .expect("entry")
                .file_name()
                .to_string_lossy()
                .ends_with(".tmp")
        })
    }

    #[test]
    fn without_backup_final_rename_failure_keeps_the_old_target() {
        let directory = TestDir::new("atomic-rename");
        let target = directory.path().join("run.mcs");
        let state = crate::test_support::kmc_state();
        StateWriter::new()
            .with_backup(false)
            .write_path(&state, &target)
            .expect("initial write");
        let previous = fs::read(&target).expect("previous");

        let writer = StateWriter::with_ops(
            StateLimits::write_default(),
            false,
            Box::new(FailingRenameOps { atomic: true }),
        );
        let error = writer
            .write_path(&state, &target)
            .expect_err("rename must fail");
        assert!(matches!(
            error,
            StateError::Io {
                stage: "rename temp to target",
                ..
            }
        ));
        assert_eq!(fs::read(&target).expect("target remains"), previous);
        assert!(no_temp_files(directory.path()));
    }

    #[test]
    fn without_backup_remove_then_rename_failure_leaves_the_target_absent() {
        let directory = TestDir::new("windows-rename");
        let target = directory.path().join("run.mcs");
        let state = crate::test_support::kmc_state();
        StateWriter::new()
            .with_backup(false)
            .write_path(&state, &target)
            .expect("initial write");

        let writer = StateWriter::with_ops(
            StateLimits::write_default(),
            false,
            Box::new(FailingRenameOps { atomic: false }),
        );
        let error = writer
            .write_path(&state, &target)
            .expect_err("rename must fail");
        assert!(matches!(
            error,
            StateError::Io {
                stage: "rename temp to target",
                ..
            }
        ));
        assert!(!target.exists());
        assert!(no_temp_files(directory.path()));
    }
}
