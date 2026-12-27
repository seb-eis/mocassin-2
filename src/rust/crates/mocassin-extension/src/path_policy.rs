// SPDX-License-Identifier: MIT

//! Extension filesystem path policy.

use std::fs;
use std::path::{Component, Path, PathBuf};

use crate::error::ExtensionError;

/// Platform shared-library suffix (`.so`, `.dylib`, or `.dll`).
#[must_use]
pub const fn platform_suffix() -> &'static str {
    if cfg!(windows) {
        ".dll"
    } else if cfg!(target_os = "macos") {
        ".dylib"
    } else {
        ".so"
    }
}

fn suffix_ok(name: &str) -> bool {
    let suffix = platform_suffix();
    if cfg!(windows) {
        name.len() > suffix.len() && name[name.len() - suffix.len()..].eq_ignore_ascii_case(suffix)
    } else {
        name.len() > suffix.len() && name.ends_with(suffix)
    }
}

/// Validates an explicitly selected native extension path and returns its canonical path.
///
/// The policy rejects non-UTF-8 paths, empty paths, `..` traversal, missing/directory/fifo/device targets,
/// final symlinks (and Windows reparse points), wrong platform suffixes, world-writable files or immediate
/// parent directories (Unix mode bits; Windows DACL ACE trustee inspection, compile-only on Linux gates), and
/// canonicalization failures.
///
/// # Errors
///
/// Returns an [`ExtensionError`] with a path-free summary and a path-bearing diagnostic.
pub fn validate_extension_path(path: &Path) -> Result<PathBuf, ExtensionError> {
    let Some(text) = path.to_str() else {
        return Err(ExtensionError::path_policy(
            path,
            "the extension path is not valid UTF-8",
        ));
    };
    if text.is_empty() || path.file_name().is_none() {
        return Err(ExtensionError::path_policy(
            path,
            "the extension path has no file name",
        ));
    }
    if path
        .components()
        .any(|component| matches!(component, Component::ParentDir))
    {
        return Err(ExtensionError::path_policy(
            path,
            "path traversal (`..`) is not allowed",
        ));
    }

    let metadata = match fs::symlink_metadata(path) {
        Ok(metadata) => metadata,
        Err(error) => {
            return Err(ExtensionError::path_policy(
                path,
                &format!(
                    "the extension file is missing or unreadable: {}",
                    error.kind()
                ),
            ));
        }
    };
    if metadata.file_type().is_symlink() {
        return Err(ExtensionError::path_policy(
            path,
            "the extension path is a symlink",
        ));
    }
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x400;
        if metadata.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT != 0 {
            return Err(ExtensionError::path_policy(
                path,
                "the extension path is a reparse point",
            ));
        }
    }
    if !metadata.file_type().is_file() {
        return Err(ExtensionError::path_policy(
            path,
            "the extension path is not a regular file",
        ));
    }
    let raw_name = path
        .file_name()
        .and_then(|name| name.to_str())
        .unwrap_or("");
    if !suffix_ok(raw_name) {
        return Err(ExtensionError::path_policy(
            path,
            &format!(
                "the extension file must have the {} suffix",
                platform_suffix()
            ),
        ));
    }

    let canonical = fs::canonicalize(path).map_err(|error| {
        ExtensionError::path_policy(
            path,
            &format!(
                "could not canonicalize the extension path: {}",
                error.kind()
            ),
        )
    })?;
    let canonical_metadata = fs::symlink_metadata(&canonical).map_err(|error| {
        ExtensionError::path_policy(
            path,
            &format!(
                "could not inspect the canonical extension path: {}",
                error.kind()
            ),
        )
    })?;
    if !canonical_metadata.file_type().is_file() {
        return Err(ExtensionError::path_policy(
            path,
            "the canonical extension path is not a regular file",
        ));
    }
    let canonical_name = canonical
        .file_name()
        .and_then(|name| name.to_str())
        .unwrap_or("");
    if !suffix_ok(canonical_name) {
        return Err(ExtensionError::path_policy(
            path,
            &format!(
                "the extension file must have the {} suffix",
                platform_suffix()
            ),
        ));
    }
    let parent = canonical.parent().ok_or_else(|| {
        ExtensionError::path_policy(path, "the extension file has no parent directory")
    })?;
    let parent_metadata = fs::symlink_metadata(parent).map_err(|error| {
        ExtensionError::path_policy(
            path,
            &format!(
                "could not inspect the extension directory: {}",
                error.kind()
            ),
        )
    })?;
    if !parent_metadata.file_type().is_dir() {
        return Err(ExtensionError::path_policy(
            path,
            "the extension parent path is not a directory",
        ));
    }

    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        if canonical_metadata.permissions().mode() & 0o002 != 0 {
            return Err(ExtensionError::path_policy(
                path,
                "the extension file is world-writable",
            ));
        }
        if parent_metadata.permissions().mode() & 0o002 != 0 {
            return Err(ExtensionError::path_policy(
                path,
                "the extension directory is world-writable",
            ));
        }
    }
    #[cfg(windows)]
    {
        if windows_acl::grants_public_write(&canonical) || windows_acl::grants_public_write(parent)
        {
            return Err(ExtensionError::path_policy(
                path,
                "the extension file or directory is writable by Everyone or Users",
            ));
        }
    }

    Ok(canonical)
}

#[cfg(windows)]
mod windows_acl {
    //! Windows DACL ACE/trustee inspection for Everyone and Builtin Users write grants.
    //!
    //! This module is compiled only on Windows and is assumed (not compiled or run on Linux gates).

    use core::ffi::c_void;
    use std::os::windows::ffi::OsStrExt;
    use std::path::Path;

    type Dword = u32;
    type Bool = i32;
    type Lpcwstr = *const u16;
    type Psid = *mut c_void;
    type Pacl = *mut c_void;
    type PsecurityDescriptor = *mut c_void;

    const SE_FILE_OBJECT: Dword = 1;
    const DACL_SECURITY_INFORMATION: Dword = 0x0000_0004;
    const ERROR_SUCCESS: Dword = 0;
    const ACL_SIZE_INFORMATION_CLASS: u32 = 2;
    const ACCESS_ALLOWED_ACE_TYPE: u8 = 0;
    const WRITE_MASK: Dword = 0x0000_0002 // FILE_WRITE_DATA
        | 0x0000_0004 // FILE_APPEND_DATA
        | 0x0000_0010 // FILE_WRITE_EA
        | 0x0000_0100 // FILE_WRITE_ATTRIBUTES
        | 0x0001_0000 // DELETE
        | 0x0004_0000 // WRITE_DAC
        | 0x0008_0000 // WRITE_OWNER
        | 0x4000_0000 // GENERIC_WRITE
        | 0x1000_0000; // GENERIC_ALL

    #[repr(C)]
    struct AclSizeInformation {
        ace_count: Dword,
        acl_bytes_in_use: Dword,
        acl_bytes_free: Dword,
    }

    #[repr(C)]
    struct AceHeader {
        ace_type: u8,
        ace_flags: u8,
        ace_size: u16,
    }

    #[repr(C)]
    struct AccessAllowedAce {
        header: AceHeader,
        mask: Dword,
        sid_start: Dword,
    }

    #[link(name = "advapi32")]
    unsafe extern "system" {
        fn GetNamedSecurityInfoW(
            object_name: Lpcwstr,
            object_type: Dword,
            security_info: Dword,
            sid_owner: *mut Psid,
            sid_group: *mut Psid,
            dacl: *mut Pacl,
            sacl: *mut Pacl,
            security_descriptor: *mut PsecurityDescriptor,
        ) -> Dword;
        fn GetAclInformation(
            acl: Pacl,
            information: *mut c_void,
            length: Dword,
            information_class: u32,
        ) -> Bool;
        fn GetAce(acl: Pacl, ace_index: Dword, ace: *mut *mut c_void) -> Bool;
        fn ConvertStringSidToSidW(string_sid: Lpcwstr, sid: *mut Psid) -> Bool;
        fn EqualSid(sid1: Psid, sid2: Psid) -> Bool;
    }

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn LocalFree(memory: *mut c_void) -> *mut c_void;
    }

    fn wide(value: &str) -> Vec<u16> {
        value.encode_utf16().chain(core::iter::once(0)).collect()
    }

    fn path_wide(path: &Path) -> Vec<u16> {
        path.as_os_str()
            .encode_wide()
            .chain(core::iter::once(0))
            .collect()
    }

    struct OwnedSid(Psid);

    impl Drop for OwnedSid {
        fn drop(&mut self) {
            if !self.0.is_null() {
                unsafe {
                    LocalFree(self.0);
                }
            }
        }
    }

    fn public_trustee_sids() -> Option<(OwnedSid, OwnedSid)> {
        let everyone = wide("S-1-1-0");
        let users = wide("S-1-5-32-545");
        let mut everyone_sid: Psid = core::ptr::null_mut();
        let mut users_sid: Psid = core::ptr::null_mut();
        let ok = unsafe {
            ConvertStringSidToSidW(everyone.as_ptr(), &mut everyone_sid) != 0
                && ConvertStringSidToSidW(users.as_ptr(), &mut users_sid) != 0
        };
        if !ok {
            if !everyone_sid.is_null() {
                unsafe {
                    LocalFree(everyone_sid);
                }
            }
            if !users_sid.is_null() {
                unsafe {
                    LocalFree(users_sid);
                }
            }
            return None;
        }
        Some((OwnedSid(everyone_sid), OwnedSid(users_sid)))
    }

    /// Returns true when `path`'s DACL is null or grants write rights to Everyone or Builtin Users.
    /// API failures fail closed (true).
    pub(super) fn grants_public_write(path: &Path) -> bool {
        let Some((everyone, users)) = public_trustee_sids() else {
            return true;
        };
        let wide_path = path_wide(path);
        let mut dacl: Pacl = core::ptr::null_mut();
        let mut descriptor: PsecurityDescriptor = core::ptr::null_mut();
        let status = unsafe {
            GetNamedSecurityInfoW(
                wide_path.as_ptr(),
                SE_FILE_OBJECT,
                DACL_SECURITY_INFORMATION,
                core::ptr::null_mut(),
                core::ptr::null_mut(),
                &mut dacl,
                core::ptr::null_mut(),
                &mut descriptor,
            )
        };
        if status != ERROR_SUCCESS {
            return true;
        }
        let result = if dacl.is_null() {
            // A null DACL grants everyone full access.
            true
        } else {
            let mut info = AclSizeInformation {
                ace_count: 0,
                acl_bytes_in_use: 0,
                acl_bytes_free: 0,
            };
            let info_size = core::mem::size_of::<AclSizeInformation>() as Dword;
            let info_ok = unsafe {
                GetAclInformation(
                    dacl,
                    (&mut info as *mut AclSizeInformation).cast::<c_void>(),
                    info_size,
                    ACL_SIZE_INFORMATION_CLASS,
                ) != 0
            };
            let mut grants = false;
            if info_ok {
                for index in 0..info.ace_count {
                    let mut ace_ptr: *mut c_void = core::ptr::null_mut();
                    if unsafe { GetAce(dacl, index, &mut ace_ptr) } == 0 || ace_ptr.is_null() {
                        grants = true;
                        break;
                    }
                    let header = unsafe { &*ace_ptr.cast::<AceHeader>() };
                    if header.ace_type != ACCESS_ALLOWED_ACE_TYPE
                        || header.ace_size < core::mem::size_of::<AccessAllowedAce>() as u16
                    {
                        continue;
                    }
                    let ace = unsafe { &*ace_ptr.cast::<AccessAllowedAce>() };
                    if ace.mask & WRITE_MASK == 0 {
                        continue;
                    }
                    let sid = (&ace.sid_start as *const Dword).cast::<c_void>();
                    let matches =
                        unsafe { EqualSid(sid, everyone.0) != 0 || EqualSid(sid, users.0) != 0 };
                    if matches {
                        grants = true;
                        break;
                    }
                }
            } else {
                grants = true;
            }
            grants
        };
        if !descriptor.is_null() {
            unsafe {
                LocalFree(descriptor);
            }
        }
        result
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::OsString;

    #[cfg(unix)]
    fn chmod(path: &Path, mode: u32) {
        use std::os::unix::fs::PermissionsExt;
        let mut permissions = fs::metadata(path).expect("metadata").permissions();
        permissions.set_mode(mode);
        fs::set_permissions(path, permissions).expect("set permissions");
    }

    fn test_dir(label: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!(
            "mocassin-ext-path-{label}-{}-{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map_or(0, |duration| duration.as_nanos())
        ));
        fs::create_dir_all(&dir).expect("create test dir");
        #[cfg(unix)]
        {
            chmod(&dir, 0o755);
        }
        dir
    }

    fn write_file(dir: &Path, name: &str, bytes: &[u8]) -> PathBuf {
        let path = dir.join(name);
        fs::write(&path, bytes).expect("write test file");
        #[cfg(unix)]
        {
            chmod(&path, 0o755);
        }
        path
    }

    #[test]
    fn path_policy_accepts_safe_platform_library_and_rejects_suffix_regular_and_traversal() {
        let dir = test_dir("basic");
        let safe = write_file(&dir, &format!("libx{}", platform_suffix()), b"x");
        assert!(validate_extension_path(&safe).is_ok());

        let wrong = write_file(&dir, "libx.txt", b"x");
        assert!(validate_extension_path(&wrong).is_err());
        let versioned = write_file(&dir, &format!("libx{}.1", platform_suffix()), b"x");
        assert!(validate_extension_path(&versioned).is_err());

        let sub = dir.join("sub");
        fs::create_dir_all(&sub).expect("subdir");
        let nested = write_file(&sub, &format!("liby{}", platform_suffix()), b"x");
        let traversal = sub.join("..").join(format!("liby{}", platform_suffix()));
        assert!(validate_extension_path(&traversal).is_err());
        assert!(validate_extension_path(&sub).is_err());
        assert!(validate_extension_path(&dir.join("missing.so")).is_err());
        assert!(validate_extension_path(Path::new("")).is_err());
        assert!(validate_extension_path(&nested).is_ok());

        #[cfg(unix)]
        {
            use std::os::unix::ffi::OsStringExt;
            let non_utf8 = dir.join(OsString::from_vec(vec![0x66, 0xff, 0x2e, 0x73, 0x6f]));
            assert!(validate_extension_path(&non_utf8).is_err());
        }

        let _ = fs::remove_dir_all(&dir);
    }

    #[cfg(unix)]
    #[test]
    fn path_policy_rejects_final_symlink_world_writable_file_and_parent() {
        let dir = test_dir("modes");
        let target = write_file(&dir, &format!("libtarget{}", platform_suffix()), b"x");
        let link = dir.join(format!("liblink{}", platform_suffix()));
        std::os::unix::fs::symlink(&target, &link).expect("symlink");
        assert!(validate_extension_path(&link).is_err());

        let world_file = write_file(&dir, &format!("libworldfile{}", platform_suffix()), b"x");
        chmod(&world_file, 0o666);
        assert!(validate_extension_path(&world_file).is_err());

        let world_dir = dir.join("world");
        fs::create_dir_all(&world_dir).expect("world dir");
        chmod(&world_dir, 0o777);
        let inside = write_file(&world_dir, &format!("libin{}", platform_suffix()), b"x");
        assert!(validate_extension_path(&inside).is_err());

        // A safe subdirectory under a world-writable ancestor is allowed (immediate parent is checked only).
        let ancestor = dir.join("world-ancestor");
        fs::create_dir_all(&ancestor).expect("ancestor dir");
        chmod(&ancestor, 0o777);
        let safe_sub = ancestor.join("safe");
        fs::create_dir_all(&safe_sub).expect("safe dir");
        chmod(&safe_sub, 0o755);
        let safe_file = write_file(&safe_sub, &format!("libsafe{}", platform_suffix()), b"x");
        assert!(validate_extension_path(&safe_file).is_ok());

        let _ = fs::remove_dir_all(&dir);
    }
}
