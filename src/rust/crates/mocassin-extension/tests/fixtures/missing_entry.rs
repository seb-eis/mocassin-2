// SPDX-License-Identifier: MIT
// Deliberately exports no mocassin_extension_entry symbol.

#[unsafe(no_mangle)]
pub extern "C" fn unrelated_symbol() -> u32 {
    7
}
