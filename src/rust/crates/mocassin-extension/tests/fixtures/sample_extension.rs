// SPDX-License-Identifier: MIT
// Self-contained reference extension compiled by tests as a cdylib.

#![allow(dead_code)]

use std::collections::HashMap;
use std::ffi::{CStr, CString};
use std::os::raw::{c_char, c_void};
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::sync::{Mutex, OnceLock};

const ABI_VERSION: u32 = 1;
const OK: i32 = 0;
const ERR_INVALID: i32 = 1;

const NAME: &str = if cfg!(second_extension) { "second" } else { "sample" };
const NAME_C: &[u8] = if cfg!(second_extension) {
    b"second\0"
} else {
    b"sample\0"
};
const VERSION_C: &[u8] = b"1.0.0\0";

#[repr(C)]
struct SimulationStateV1 {
    size: u32,
    phase: u32,
    cycles: u64,
    mcs: u64,
    goal: u64,
    simulated_time_s: f64,
    lattice_energy_ev: f64,
}
#[repr(C)]
struct CycleFactsV1 {
    size: u32,
    kind: u32,
    outcome: u32,
    has_delta_energy: u32,
    cycles: u64,
    mcs: u64,
    delta_energy_ev: f64,
    lattice_energy_ev: f64,
}
#[repr(C)]
struct JobInfoV1 {
    size: u32,
    kind: u32,
    job_id: u32,
    reserved: u32,
    target_mcsp: u64,
    temperature_k: f64,
    break_tolerance: f64,
    model_signature: *const c_char,
    seed_hash: *const c_char,
    shard_dir: *const c_char,
    job_prefix: *const c_char,
}
#[repr(C)]
struct HostV1 {
    size: u32,
    abi_version: u32,
    user_data: *mut c_void,
    log: Option<unsafe extern "C" fn(*mut c_void, i32, *const c_char)>,
    config: Option<unsafe extern "C" fn(*mut c_void, *mut *const u8, *mut usize) -> i32>,
    environment_count: Option<unsafe extern "C" fn(*mut c_void) -> u32>,
    particle_count: Option<unsafe extern "C" fn(*mut c_void) -> u32>,
    lattice_dimensions: Option<unsafe extern "C" fn(*mut c_void, *mut u32) -> i32>,
    particle_at: Option<unsafe extern "C" fn(*mut c_void, u32, *mut u8) -> i32>,
    read_state: Option<unsafe extern "C" fn(*mut c_void, *mut SimulationStateV1) -> i32>,
    read_job: Option<unsafe extern "C" fn(*mut c_void, *mut JobInfoV1) -> i32>,
    read_cycle_facts: Option<unsafe extern "C" fn(*mut c_void, *mut CycleFactsV1) -> i32>,
    request_state_save: Option<unsafe extern "C" fn(*mut c_void) -> i32>,
    set_acceptance_scale: Option<unsafe extern "C" fn(*mut c_void, f64) -> i32>,
    owns_completion: Option<unsafe extern "C" fn(*mut c_void, u8) -> i32>,
    request_completion: Option<unsafe extern "C" fn(*mut c_void) -> i32>,
}
#[repr(C)]
struct ExtensionV1 {
    abi_version: u32,
    name: *const c_char,
    version: *const c_char,
    initialize: Option<unsafe extern "C" fn(*mut HostV1, *const u8, usize) -> i32>,
    before_cycle: Option<unsafe extern "C" fn(*mut HostV1) -> i32>,
    after_cycle: Option<unsafe extern "C" fn(*mut HostV1, *const CycleFactsV1) -> i32>,
    before_block: Option<unsafe extern "C" fn(*mut HostV1) -> i32>,
    after_block: Option<unsafe extern "C" fn(*mut HostV1) -> i32>,
    finalize: Option<unsafe extern "C" fn(*mut HostV1) -> i32>,
}

#[derive(Clone, Copy)]
struct Flags {
    fail_initialize: bool,
    fail_before_cycle: bool,
    fail_after_cycle: bool,
    fail_before_block: bool,
    fail_after_block: bool,
    fail_finalize: bool,
    panic_initialize: bool,
    panic_before_cycle: bool,
    panic_after_cycle: bool,
    panic_before_block: bool,
    panic_after_block: bool,
    panic_finalize: bool,
    request_save: bool,
    mmc_callbacks: bool,
    verbose: bool,
}
impl Flags {
    const fn none() -> Self {
        Self {
            fail_initialize: false,
            fail_before_cycle: false,
            fail_after_cycle: false,
            fail_before_block: false,
            fail_after_block: false,
            fail_finalize: false,
            panic_initialize: false,
            panic_before_cycle: false,
            panic_after_cycle: false,
            panic_before_block: false,
            panic_after_block: false,
            panic_finalize: false,
            request_save: false,
            mmc_callbacks: false,
            verbose: false,
        }
    }
}
fn flags_table() -> &'static Mutex<HashMap<Vec<u8>, Flags>> {
    static FLAGS: OnceLock<Mutex<HashMap<Vec<u8>, Flags>>> = OnceLock::new();
    FLAGS.get_or_init(|| Mutex::new(HashMap::new()))
}

fn host_flags(host: *mut HostV1) -> Flags {
    if host.is_null() {
        return Flags::none();
    }
    let table = unsafe { &*host };
    if table.abi_version != ABI_VERSION || (table.size as usize) < core::mem::size_of::<HostV1>() {
        return Flags::none();
    }
    let Some(callback) = table.config else {
        return Flags::none();
    };
    let mut pointer: *const u8 = core::ptr::null();
    let mut len = 0usize;
    if unsafe { callback(table.user_data, &mut pointer, &mut len) } != OK
        || (pointer.is_null() && len > 0)
    {
        return Flags::none();
    }
    let config = if len == 0 {
        b"{}".as_slice()
    } else {
        unsafe { core::slice::from_raw_parts(pointer, len) }
    };
    flags_table()
        .lock()
        .ok()
        .and_then(|flags| flags.get(config).copied())
        .unwrap_or_else(Flags::none)
}

fn has(config: &[u8], key: &str) -> bool {
    let needle = format!("\"{key}\"");
    let Ok(text) = std::str::from_utf8(config) else {
        return false;
    };
    if let Some(position) = text.find(&needle) {
        let rest = &text[position + needle.len()..];
        let rest = rest.trim_start();
        if let Some(rest) = rest.strip_prefix(':') {
            let rest = rest.trim_start();
            return rest.starts_with("true");
        }
    }
    false
}

fn extract_marker(config: &[u8]) -> Option<String> {
    let text = std::str::from_utf8(config).ok()?;
    let position = text.find("\"marker\"")?;
    let rest = &text[position + "\"marker\"".len()..];
    let rest = rest.trim_start().strip_prefix(':')?.trim_start().strip_prefix('"')?;
    let end = rest.find('"')?;
    Some(rest[..end].to_owned())
}

fn log(host: *mut HostV1, level: i32, message: &str) {
    if host.is_null() {
        return;
    }
    let table = unsafe { &*host };
    if table.abi_version != ABI_VERSION || (table.size as usize) < core::mem::size_of::<HostV1>() {
        return;
    }
    let Some(callback) = table.log else {
        return;
    };
    let relabeled = message
        .strip_prefix("sample: ")
        .map(|rest| format!("{NAME}: {rest}"));
    let message = relabeled.as_deref().unwrap_or(message);
    if let Ok(c_message) = CString::new(message) {
        unsafe {
            callback(table.user_data, level, c_message.as_ptr());
        }
    }
}

fn guard(host: *mut HostV1, hook: &str, body: impl FnOnce(*mut HostV1) -> i32) -> i32 {
    match catch_unwind(AssertUnwindSafe(|| body(host))) {
        Ok(status) => status,
        Err(_) => {
            log(host, 0, &format!("sample: {hook}: caught panic"));
            99
        }
    }
}

fn marker_write(config: &[u8]) {
    if let Some(path) = extract_marker(config) {
        let _ = std::fs::write(path, b"loaded\n");
    }
}

unsafe extern "C" fn initialize(host: *mut HostV1, config: *const u8, len: usize) -> i32 {
    guard(host, "initialize", |host| {
        if host.is_null() {
            return ERR_INVALID;
        }
        let table = unsafe { &*host };
        if table.abi_version != ABI_VERSION || (table.size as usize) < core::mem::size_of::<HostV1>() {
            return ERR_INVALID;
        }
        if config.is_null() && len > 0 {
            return ERR_INVALID;
        }
        let config = if len == 0 {
            b"{}".as_slice()
        } else {
            unsafe { core::slice::from_raw_parts(config, len) }
        };
        marker_write(config);
        let flags = Flags {
            fail_initialize: has(config, "fail_initialize"),
            fail_before_cycle: has(config, "fail_before_cycle"),
            fail_after_cycle: has(config, "fail_after_cycle"),
            fail_before_block: has(config, "fail_before_block"),
            fail_after_block: has(config, "fail_after_block"),
            fail_finalize: has(config, "fail_finalize"),
            panic_initialize: has(config, "panic_initialize"),
            panic_before_cycle: has(config, "panic_before_cycle"),
            panic_after_cycle: has(config, "panic_after_cycle"),
            panic_before_block: has(config, "panic_before_block"),
            panic_after_block: has(config, "panic_after_block"),
            panic_finalize: has(config, "panic_finalize"),
            request_save: has(config, "request_save"),
            mmc_callbacks: has(config, "mmc_callbacks"),
            verbose: has(config, "verbose"),
        };
        flags_table()
            .lock()
            .expect("flags")
            .insert(config.to_vec(), flags);
        let flags_snapshot = (
            flags.fail_initialize,
            flags.panic_initialize,
            flags.request_save,
            flags.mmc_callbacks,
        );
        if flags_snapshot.0 {
            log(host, 0, "sample: initialize requested failure");
            return 7;
        }
        if flags_snapshot.1 {
            panic!("sample initialize panic");
        }

        let config_text = String::from_utf8_lossy(config);
        let config_preview: String = config_text.chars().take(160).collect();
        let env = table.environment_count.map_or(0, |f| unsafe { f(table.user_data) });
        let particles = table.particle_count.map_or(0, |f| unsafe { f(table.user_data) });
        let mut dims = [0u32; 4];
        let dims_status = table.lattice_dimensions.map_or(ERR_INVALID, |f| unsafe {
            f(table.user_data, dims.as_mut_ptr())
        });
        let mut particle = 255u8;
        let particle_status = table.particle_at.map_or(ERR_INVALID, |f| unsafe {
            f(table.user_data, 0, &mut particle)
        });
        let mut state = SimulationStateV1 {
            size: core::mem::size_of::<SimulationStateV1>() as u32,
            phase: 0,
            cycles: 0,
            mcs: 0,
            goal: 0,
            simulated_time_s: 0.0,
            lattice_energy_ev: 0.0,
        };
        let state_status = table.read_state.map_or(ERR_INVALID, |f| unsafe {
            f(table.user_data, &mut state)
        });
        let mut job = JobInfoV1 {
            size: core::mem::size_of::<JobInfoV1>() as u32,
            kind: 0,
            job_id: 0,
            reserved: 0,
            target_mcsp: 0,
            temperature_k: 0.0,
            break_tolerance: 0.0,
            model_signature: core::ptr::null(),
            seed_hash: core::ptr::null(),
            shard_dir: core::ptr::null(),
            job_prefix: core::ptr::null(),
        };
        let job_status = table.read_job.map_or(ERR_INVALID, |f| unsafe {
            f(table.user_data, &mut job)
        });
        let job_text = if job_status == OK {
            let model = unsafe { CStr::from_ptr(job.model_signature) }.to_string_lossy();
            let prefix = unsafe { CStr::from_ptr(job.job_prefix) }.to_string_lossy();
            let shard = unsafe { CStr::from_ptr(job.shard_dir) }.to_string_lossy();
            format!(
                "job={} kind={} target={} temp={} break={} prefix={} shard={} model={}",
                job.job_id, job.kind, job.target_mcsp, job.temperature_k, job.break_tolerance,
                prefix, shard, model
            )
        } else {
            format!("job_status={job_status}")
        };
        let mut facts = CycleFactsV1 {
            size: core::mem::size_of::<CycleFactsV1>() as u32,
            kind: 0,
            outcome: 0,
            has_delta_energy: 0,
            cycles: 0,
            mcs: 0,
            delta_energy_ev: 0.0,
            lattice_energy_ev: 0.0,
        };
        let facts_status = table.read_cycle_facts.map_or(ERR_INVALID, |f| unsafe {
            f(table.user_data, &mut facts)
        });
        log(
            host,
            2,
            &format!(
                "sample: initialize name={NAME} env={env} particles={particles} dims_status={dims_status} dims={dims:?} particle_status={particle_status} particle0={particle} state_status={state_status} phase={} cycles={} mcs={} goal={} energy={} {job_text} facts_status={facts_status} facts_outcome={} config={config_preview}",
                state.phase, state.cycles, state.mcs, state.goal, state.lattice_energy_ev, facts.outcome
            ),
        );

        if flags_snapshot.2 {
            let status = table.request_state_save.map_or(ERR_INVALID, |f| unsafe { f(table.user_data) });
            log(host, 2, &format!("sample: request_state_save status={status}"));
        }
        if flags_snapshot.3 {
            let scale = table.set_acceptance_scale.map_or(ERR_INVALID, |f| unsafe {
                f(table.user_data, 0.5)
            });
            let owns = table.owns_completion.map_or(ERR_INVALID, |f| unsafe {
                f(table.user_data, 1)
            });
            let complete = table.request_completion.map_or(ERR_INVALID, |f| unsafe {
                f(table.user_data)
            });
            log(
                host,
                2,
                &format!(
                    "sample: mmc_callbacks scale={scale} owns={owns} complete={complete}"
                ),
            );
        }
        OK
    })
}

unsafe extern "C" fn before_cycle(host: *mut HostV1) -> i32 {
    guard(host, "before_cycle", |host| {
        let flags = host_flags(host);
        let (fail, panic_now, verbose) = (
            flags.fail_before_cycle,
            flags.panic_before_cycle,
            flags.verbose,
        );
        if fail {
            log(host, 0, "sample: before_cycle requested failure");
            return 8;
        }
        if panic_now {
            panic!("sample before_cycle panic");
        }
        if verbose {
            log(host, 3, "sample: before_cycle");
        }
        OK
    })
}

unsafe extern "C" fn after_cycle(host: *mut HostV1, facts: *const CycleFactsV1) -> i32 {
    guard(host, "after_cycle", |host| {
        let flags = host_flags(host);
        let (fail, panic_now, verbose) = (
            flags.fail_after_cycle,
            flags.panic_after_cycle,
            flags.verbose,
        );
        if fail {
            log(host, 0, "sample: after_cycle requested failure");
            return 9;
        }
        if panic_now {
            panic!("sample after_cycle panic");
        }
        if verbose && !facts.is_null() {
            let facts = unsafe { &*facts };
            log(
                host,
                3,
                &format!(
                    "sample: after_cycle outcome={} has_delta={} cycles={} mcs={} energy={} delta={}",
                    facts.outcome,
                    facts.has_delta_energy,
                    facts.cycles,
                    facts.mcs,
                    facts.lattice_energy_ev,
                    facts.delta_energy_ev
                ),
            );
        }
        OK
    })
}

unsafe extern "C" fn before_block(host: *mut HostV1) -> i32 {
    guard(host, "before_block", |host| {
        let flags = host_flags(host);
        let (fail, panic_now, verbose) = (
            flags.fail_before_block,
            flags.panic_before_block,
            flags.verbose,
        );
        if fail {
            log(host, 0, "sample: before_block requested failure");
            return 10;
        }
        if panic_now {
            panic!("sample before_block panic");
        }
        if verbose {
            log(host, 2, "sample: before_block");
        }
        OK
    })
}

unsafe extern "C" fn after_block(host: *mut HostV1) -> i32 {
    guard(host, "after_block", |host| {
        let flags = host_flags(host);
        let (fail, panic_now, verbose) = (
            flags.fail_after_block,
            flags.panic_after_block,
            flags.verbose,
        );
        if fail {
            log(host, 0, "sample: after_block requested failure");
            return 11;
        }
        if panic_now {
            panic!("sample after_block panic");
        }
        if verbose {
            log(host, 2, "sample: after_block");
        }
        OK
    })
}

unsafe extern "C" fn finalize(host: *mut HostV1) -> i32 {
    guard(host, "finalize", |host| {
        let flags = host_flags(host);
        let (fail, panic_now) = (flags.fail_finalize, flags.panic_finalize);
        log(host, 2, "sample: finalize");
        if fail {
            log(host, 0, "sample: finalize requested failure");
            return 12;
        }
        if panic_now {
            panic!("sample finalize panic");
        }
        OK
    })
}

const DESCRIPTOR: ExtensionV1 = ExtensionV1 {
    abi_version: ABI_VERSION,
    name: NAME_C.as_ptr().cast::<c_char>(),
    version: VERSION_C.as_ptr().cast::<c_char>(),
    initialize: Some(initialize),
    before_cycle: Some(before_cycle),
    after_cycle: Some(after_cycle),
    before_block: Some(before_block),
    after_block: Some(after_block),
    finalize: Some(finalize),
};
struct SyncDescriptor(ExtensionV1);
unsafe impl Sync for SyncDescriptor {}
static SYNC_DESCRIPTOR: SyncDescriptor = SyncDescriptor(DESCRIPTOR);

#[unsafe(no_mangle)]
pub extern "C" fn mocassin_extension_entry() -> *const ExtensionV1 {
    let _ = NAME;
    &SYNC_DESCRIPTOR.0
}
