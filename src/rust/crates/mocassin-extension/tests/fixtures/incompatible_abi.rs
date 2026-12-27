// SPDX-License-Identifier: MIT
// Deliberately incompatible ABI major descriptor.

use std::os::raw::c_char;

#[repr(C)]
struct ExtensionV1 {
    abi_version: u32,
    name: *const c_char,
    version: *const c_char,
    initialize: Option<unsafe extern "C" fn(*mut core::ffi::c_void, *const u8, usize) -> i32>,
    before_cycle: Option<unsafe extern "C" fn(*mut core::ffi::c_void) -> i32>,
    after_cycle: Option<unsafe extern "C" fn(*mut core::ffi::c_void, *const core::ffi::c_void) -> i32>,
    before_block: Option<unsafe extern "C" fn(*mut core::ffi::c_void) -> i32>,
    after_block: Option<unsafe extern "C" fn(*mut core::ffi::c_void) -> i32>,
    finalize: Option<unsafe extern "C" fn(*mut core::ffi::c_void) -> i32>,
}

struct SyncDescriptor(ExtensionV1);
unsafe impl Sync for SyncDescriptor {}
static DESCRIPTOR: SyncDescriptor = SyncDescriptor(ExtensionV1 {
    abi_version: 2,
    name: core::ptr::null(),
    version: core::ptr::null(),
    initialize: None,
    before_cycle: None,
    after_cycle: None,
    before_block: None,
    after_block: None,
    finalize: None,
});

#[unsafe(no_mangle)]
pub extern "C" fn mocassin_extension_entry() -> *const ExtensionV1 {
    &DESCRIPTOR.0
}
