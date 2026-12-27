// SPDX-License-Identifier: MIT
// Deliberately returns a null descriptor.

use std::os::raw::c_char;

#[repr(C)]
struct ExtensionV1 {
    abi_version: u32,
    name: *const c_char,
    version: *const c_char,
    initialize: Option<unsafe extern "C" fn(*mut core::ffi::c_void, *const u8, usize) -> i32>,
}

#[unsafe(no_mangle)]
pub extern "C" fn mocassin_extension_entry() -> *const ExtensionV1 {
    core::ptr::null()
}
