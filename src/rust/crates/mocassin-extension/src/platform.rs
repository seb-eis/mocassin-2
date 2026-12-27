// SPDX-License-Identifier: MIT

//! Platform dynamic loader boundary (Unix `dlopen`, Windows `LoadLibraryExW`).

use std::path::Path;

pub(crate) struct Library {
    handle: *mut core::ffi::c_void,
}

impl Library {
    pub(crate) fn load(path: &Path) -> Result<Self, String> {
        load_library(path).map(|handle| Self { handle })
    }

    #[cfg(test)]
    pub(crate) fn for_test() -> Self {
        Self {
            handle: core::ptr::null_mut(),
        }
    }

    pub(crate) fn symbol(&self, name: &core::ffi::CStr) -> Result<*mut core::ffi::c_void, String> {
        resolve_symbol(self.handle, name)
    }
}

impl Drop for Library {
    fn drop(&mut self) {
        if let Err(error) = close_library(self.handle) {
            tracing::warn!(%error, "failed to unload extension library");
        }
    }
}

#[cfg(unix)]
fn load_library(path: &Path) -> Result<*mut core::ffi::c_void, String> {
    use std::os::unix::ffi::OsStrExt;

    let path_bytes = path.as_os_str().as_bytes();
    let c_path = std::ffi::CString::new(path_bytes)
        .map_err(|_| "extension path contains an embedded NUL byte".to_owned())?;
    let handle = unsafe {
        // SAFETY: `c_path` is a valid NUL-terminated path for the duration of the call.
        libc::dlopen(c_path.as_ptr(), libc::RTLD_NOW | libc::RTLD_LOCAL)
    };
    if handle.is_null() {
        return Err(last_dl_error());
    }
    Ok(handle)
}

#[cfg(unix)]
fn resolve_symbol(
    handle: *mut core::ffi::c_void,
    name: &core::ffi::CStr,
) -> Result<*mut core::ffi::c_void, String> {
    unsafe {
        // SAFETY: `handle` is a live library handle and `name` is a valid NUL-terminated symbol name.
        let symbol = libc::dlsym(handle, name.as_ptr());
        if symbol.is_null() {
            return Err(last_dl_error());
        }
        Ok(symbol)
    }
}

#[cfg(unix)]
fn close_library(handle: *mut core::ffi::c_void) -> Result<(), String> {
    if handle.is_null() {
        return Ok(());
    }
    let result = unsafe {
        // SAFETY: `handle` was returned by `dlopen` and is closed exactly once.
        libc::dlclose(handle)
    };
    if result == 0 {
        Ok(())
    } else {
        Err(last_dl_error())
    }
}

#[cfg(unix)]
fn last_dl_error() -> String {
    let pointer = unsafe {
        // SAFETY: `dlerror` returns a thread-local nullable C string or null.
        libc::dlerror()
    };
    if pointer.is_null() {
        "dynamic loader error unavailable".to_owned()
    } else {
        unsafe { std::ffi::CStr::from_ptr(pointer) }
            .to_string_lossy()
            .into_owned()
    }
}

#[cfg(windows)]
mod windows {
    use core::ffi::{c_char, c_void};
    use std::os::windows::ffi::OsStrExt;
    use std::path::Path;

    type Handle = *mut c_void;
    type Dword = u32;
    type Bool = i32;

    const LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR: Dword = 0x0000_0100;
    const LOAD_LIBRARY_SEARCH_SYSTEM32: Dword = 0x0000_0800;

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn LoadLibraryExW(file_name: *const u16, file: Handle, flags: Dword) -> Handle;
        fn GetProcAddress(module: Handle, name: *const c_char) -> *mut c_void;
        fn FreeLibrary(module: Handle) -> Bool;
        fn GetLastError() -> Dword;
    }

    fn last_error() -> String {
        format!("Windows loader error {}", unsafe {
            // SAFETY: `GetLastError` has no preconditions.
            GetLastError()
        })
    }

    pub(super) fn load(path: &Path) -> Result<Handle, String> {
        let wide: Vec<u16> = path
            .as_os_str()
            .encode_wide()
            .chain(core::iter::once(0))
            .collect();
        let handle = unsafe {
            // SAFETY: `wide` is a valid NUL-terminated wide path.
            LoadLibraryExW(
                wide.as_ptr(),
                core::ptr::null_mut(),
                LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32,
            )
        };
        if handle.is_null() {
            return Err(last_error());
        }
        Ok(handle)
    }

    pub(super) fn symbol(handle: Handle, name: &core::ffi::CStr) -> Result<*mut c_void, String> {
        let symbol = unsafe {
            // SAFETY: `handle` is live and `name` is a NUL-terminated symbol name.
            GetProcAddress(handle, name.as_ptr())
        };
        if symbol.is_null() {
            return Err(last_error());
        }
        Ok(symbol)
    }

    pub(super) fn close(handle: Handle) -> Result<(), String> {
        if handle.is_null() {
            return Ok(());
        }
        let result = unsafe {
            // SAFETY: `handle` came from `LoadLibraryExW` and is freed exactly once.
            FreeLibrary(handle)
        };
        if result != 0 {
            Ok(())
        } else {
            Err(last_error())
        }
    }
}

#[cfg(windows)]
fn load_library(path: &Path) -> Result<*mut core::ffi::c_void, String> {
    windows::load(path)
}

#[cfg(windows)]
fn resolve_symbol(
    handle: *mut core::ffi::c_void,
    name: &core::ffi::CStr,
) -> Result<*mut core::ffi::c_void, String> {
    windows::symbol(handle, name)
}

#[cfg(windows)]
fn close_library(handle: *mut core::ffi::c_void) -> Result<(), String> {
    windows::close(handle)
}
