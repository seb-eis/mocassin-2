// SPDX-License-Identifier: MIT

//! Header parity checks: the canonical C header must match the Rust v1 ABI definitions.

use std::collections::BTreeMap;
use std::fs;
use std::path::PathBuf;
use std::process::Command;

use mocassin_extension::{
    MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE, MOCASSIN_CYCLE_OUTCOME_ACCEPTED,
    MOCASSIN_CYCLE_OUTCOME_END_UNSTABLE, MOCASSIN_CYCLE_OUTCOME_REJECTED,
    MOCASSIN_CYCLE_OUTCOME_SITE_BLOCKED, MOCASSIN_CYCLE_OUTCOME_SKIPPED,
    MOCASSIN_CYCLE_OUTCOME_START_UNSTABLE, MOCASSIN_CYCLE_OUTCOME_UNKNOWN,
    MOCASSIN_EXTENSION_ABI_VERSION, MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT,
    MOCASSIN_EXTENSION_ERR_UNAVAILABLE, MOCASSIN_EXTENSION_OK, MOCASSIN_JOB_INFO_V1_MIN_SIZE,
    MOCASSIN_KIND_KMC, MOCASSIN_KIND_MMC, MOCASSIN_LOG_DEBUG, MOCASSIN_LOG_ERROR,
    MOCASSIN_LOG_INFO, MOCASSIN_LOG_TRACE, MOCASSIN_LOG_WARN, MOCASSIN_PHASE_MAIN,
    MOCASSIN_PHASE_MMC, MOCASSIN_PHASE_PRERUN, MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE,
    MocassinCycleFactsV1, MocassinExtensionHostV1, MocassinExtensionV1, MocassinJobInfoV1,
    MocassinSimulationStateV1,
};

const HEADER: &str = include_str!(concat!(
    env!("CARGO_MANIFEST_DIR"),
    "/include/mocassin_extension.h"
));

fn struct_body(name: &str) -> String {
    let start_marker = format!("typedef struct {name} {{");
    let start = HEADER
        .find(&start_marker)
        .unwrap_or_else(|| panic!("missing struct start {name}"))
        + start_marker.len();
    let end_marker = format!("}} {name};");
    let end = HEADER[start..]
        .find(&end_marker)
        .unwrap_or_else(|| panic!("missing struct end {name}"))
        + start;
    let body = &HEADER[start..end];
    // Remove block comments from struct bodies if added later.
    let mut stripped = String::new();
    let mut rest = body;
    while let Some(open) = rest.find("/*") {
        stripped.push_str(&rest[..open]);
        if let Some(close) = rest[open + 2..].find("*/") {
            rest = &rest[open + 2 + close + 2..];
        } else {
            rest = "";
        }
    }
    stripped.push_str(rest);
    stripped
}

fn declarations(body: &str) -> Vec<String> {
    body.split(';')
        .map(|part| part.split_whitespace().collect::<Vec<_>>().join(" "))
        .filter(|part| !part.is_empty())
        .collect()
}

fn define_u64(name: &str) -> u64 {
    for line in HEADER.lines() {
        let trimmed = line.trim();
        if let Some(rest) = trimmed.strip_prefix("#define ") {
            let mut parts = rest.split_whitespace();
            if parts.next() == Some(name) {
                let value = parts.next().expect("define value");
                return value
                    .trim_end_matches('u')
                    .trim_end_matches('U')
                    .parse()
                    .unwrap_or_else(|_| panic!("non-numeric define {name}: {value}"));
            }
        }
    }
    panic!("missing numeric define {name}");
}

#[test]
fn header_parity_matches_v1_structs_constants_hooks_and_macros() {
    let expected_state = [
        "uint32_t size",
        "uint32_t phase",
        "uint64_t cycles",
        "uint64_t mcs",
        "uint64_t goal",
        "double simulated_time_s",
        "double lattice_energy_ev",
    ];
    assert_eq!(
        declarations(&struct_body("MocassinSimulationStateV1")),
        expected_state
    );

    let expected_facts = [
        "uint32_t size",
        "uint32_t kind",
        "uint32_t outcome",
        "uint32_t has_delta_energy",
        "uint64_t cycles",
        "uint64_t mcs",
        "double delta_energy_ev",
        "double lattice_energy_ev",
    ];
    assert_eq!(
        declarations(&struct_body("MocassinCycleFactsV1")),
        expected_facts
    );

    let expected_job = [
        "uint32_t size",
        "uint32_t kind",
        "uint32_t job_id",
        "uint32_t reserved",
        "uint64_t target_mcsp",
        "double temperature_k",
        "double break_tolerance",
        "const char* model_signature",
        "const char* seed_hash",
        "const char* shard_dir",
        "const char* job_prefix",
    ];
    assert_eq!(
        declarations(&struct_body("MocassinJobInfoV1")),
        expected_job
    );

    let expected_extension = [
        "uint32_t abi_version",
        "const char* name",
        "const char* version",
        "int32_t (*initialize)(MocassinExtensionHostV1* host, const uint8_t* config, size_t config_len)",
        "int32_t (*before_cycle)(MocassinExtensionHostV1* host)",
        "int32_t (*after_cycle)(MocassinExtensionHostV1* host, const MocassinCycleFactsV1* facts)",
        "int32_t (*before_block)(MocassinExtensionHostV1* host)",
        "int32_t (*after_block)(MocassinExtensionHostV1* host)",
        "int32_t (*finalize)(MocassinExtensionHostV1* host)",
    ];
    assert_eq!(
        declarations(&struct_body("MocassinExtensionV1")),
        expected_extension
    );

    let expected_host = [
        "uint32_t size",
        "uint32_t abi_version",
        "void* user_data",
        "void (*log)(void* user_data, int32_t level, const char* message)",
        "int32_t (*config)(void* user_data, const uint8_t** out_data, size_t* out_len)",
        "uint32_t (*environment_count)(void* user_data)",
        "uint32_t (*particle_count)(void* user_data)",
        "int32_t (*lattice_dimensions)(void* user_data, uint32_t* out_dimensions)",
        "int32_t (*particle_at)(void* user_data, uint32_t environment, uint8_t* out_particle)",
        "int32_t (*read_state)(void* user_data, MocassinSimulationStateV1* out_state)",
        "int32_t (*read_job)(void* user_data, MocassinJobInfoV1* out_job)",
        "int32_t (*read_cycle_facts)(void* user_data, MocassinCycleFactsV1* out_facts)",
        "int32_t (*request_state_save)(void* user_data)",
        "int32_t (*set_acceptance_scale)(void* user_data, double scale)",
        "int32_t (*owns_completion)(void* user_data, uint8_t enabled)",
        "int32_t (*request_completion)(void* user_data)",
    ];
    assert_eq!(
        declarations(&struct_body("MocassinExtensionHostV1")),
        expected_host
    );

    let numeric = [
        (
            "MOCASSIN_EXTENSION_ABI_VERSION",
            u64::from(MOCASSIN_EXTENSION_ABI_VERSION),
        ),
        ("MOCASSIN_EXTENSION_OK", MOCASSIN_EXTENSION_OK as u64),
        (
            "MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT",
            MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT as u64,
        ),
        (
            "MOCASSIN_EXTENSION_ERR_UNAVAILABLE",
            MOCASSIN_EXTENSION_ERR_UNAVAILABLE as u64,
        ),
        ("MOCASSIN_LOG_ERROR", MOCASSIN_LOG_ERROR as u64),
        ("MOCASSIN_LOG_WARN", MOCASSIN_LOG_WARN as u64),
        ("MOCASSIN_LOG_INFO", MOCASSIN_LOG_INFO as u64),
        ("MOCASSIN_LOG_DEBUG", MOCASSIN_LOG_DEBUG as u64),
        ("MOCASSIN_LOG_TRACE", MOCASSIN_LOG_TRACE as u64),
        ("MOCASSIN_PHASE_PRERUN", u64::from(MOCASSIN_PHASE_PRERUN)),
        ("MOCASSIN_PHASE_MAIN", u64::from(MOCASSIN_PHASE_MAIN)),
        ("MOCASSIN_PHASE_MMC", u64::from(MOCASSIN_PHASE_MMC)),
        ("MOCASSIN_KIND_KMC", u64::from(MOCASSIN_KIND_KMC)),
        ("MOCASSIN_KIND_MMC", u64::from(MOCASSIN_KIND_MMC)),
        (
            "MOCASSIN_CYCLE_OUTCOME_UNKNOWN",
            u64::from(MOCASSIN_CYCLE_OUTCOME_UNKNOWN),
        ),
        (
            "MOCASSIN_CYCLE_OUTCOME_ACCEPTED",
            u64::from(MOCASSIN_CYCLE_OUTCOME_ACCEPTED),
        ),
        (
            "MOCASSIN_CYCLE_OUTCOME_REJECTED",
            u64::from(MOCASSIN_CYCLE_OUTCOME_REJECTED),
        ),
        (
            "MOCASSIN_CYCLE_OUTCOME_SKIPPED",
            u64::from(MOCASSIN_CYCLE_OUTCOME_SKIPPED),
        ),
        (
            "MOCASSIN_CYCLE_OUTCOME_SITE_BLOCKED",
            u64::from(MOCASSIN_CYCLE_OUTCOME_SITE_BLOCKED),
        ),
        (
            "MOCASSIN_CYCLE_OUTCOME_START_UNSTABLE",
            u64::from(MOCASSIN_CYCLE_OUTCOME_START_UNSTABLE),
        ),
        (
            "MOCASSIN_CYCLE_OUTCOME_END_UNSTABLE",
            u64::from(MOCASSIN_CYCLE_OUTCOME_END_UNSTABLE),
        ),
    ];
    for (name, expected) in numeric {
        assert_eq!(define_u64(name), expected, "constant {name}");
    }

    for required in [
        "MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE",
        "MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE",
        "MOCASSIN_JOB_INFO_V1_MIN_SIZE",
        "MOCASSIN_HOST_V1_HAS_FIELD",
        "MOCASSIN_EXPORT",
        "mocassin_extension_entry",
        "MocassinExtensionHostV1",
        "const MocassinExtensionV1* mocassin_extension_entry(void)",
    ] {
        assert!(HEADER.contains(required), "header missing {required}");
    }
    assert!(HEADER.contains("SPDX-License-Identifier: MIT"));
    assert!(
        HEADER
            .contains("(offsetof(MocassinSimulationStateV1, lattice_energy_ev) + sizeof(double))")
    );
    assert!(
        HEADER.contains("(offsetof(MocassinCycleFactsV1, lattice_energy_ev) + sizeof(double))")
    );
    assert!(HEADER.contains("(offsetof(MocassinJobInfoV1, job_prefix) + sizeof(const char*))"));

    // The Rust sizes and minimum macros must agree with the Rust structs.
    assert_eq!(
        MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE,
        core::mem::size_of::<MocassinSimulationStateV1>()
    );
    assert_eq!(
        MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE,
        core::mem::size_of::<MocassinCycleFactsV1>()
    );
    assert_eq!(
        MOCASSIN_JOB_INFO_V1_MIN_SIZE,
        core::mem::size_of::<MocassinJobInfoV1>()
    );
    assert_eq!(core::mem::offset_of!(MocassinExtensionV1, abi_version), 0);
    assert_eq!(core::mem::offset_of!(MocassinExtensionHostV1, size), 0);
}

fn find_c_compiler() -> Option<String> {
    if let Some(cc) = std::env::var_os("CC")
        && !cc.is_empty()
    {
        return Some(cc.to_string_lossy().into_owned());
    }
    for candidate in ["cc", "clang", "gcc"] {
        if Command::new(candidate).arg("--version").output().is_ok() {
            return Some(candidate.to_owned());
        }
    }
    None
}

#[test]
fn header_parity_compiled_layout_matches_rust_when_a_c_compiler_is_available() {
    let Some(compiler) = find_c_compiler() else {
        eprintln!("skipping optional compiled header layout probe: no C compiler available");
        return;
    };
    let include_dir = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("include");
    let temp = std::env::temp_dir().join(format!(
        "mocassin-header-parity-{}-{}",
        std::process::id(),
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map_or(0, |duration| duration.as_nanos())
    ));
    fs::create_dir_all(&temp).expect("probe temp dir");
    let source = temp.join("probe.c");
    let binary = temp.join("probe");
    let mut c = String::from(
        "#include <stdio.h>\n#include <stddef.h>\n#include \"mocassin_extension.h\"\n#define P(t, f) printf(\"%s.%s=%zu\\n\", #t, #f, offsetof(t, f))\nint main(void) {\n",
    );
    for (name, fields) in [
        (
            "MocassinSimulationStateV1",
            vec![
                "size",
                "phase",
                "cycles",
                "mcs",
                "goal",
                "simulated_time_s",
                "lattice_energy_ev",
            ],
        ),
        (
            "MocassinCycleFactsV1",
            vec![
                "size",
                "kind",
                "outcome",
                "has_delta_energy",
                "cycles",
                "mcs",
                "delta_energy_ev",
                "lattice_energy_ev",
            ],
        ),
        (
            "MocassinJobInfoV1",
            vec![
                "size",
                "kind",
                "job_id",
                "reserved",
                "target_mcsp",
                "temperature_k",
                "break_tolerance",
                "model_signature",
                "seed_hash",
                "shard_dir",
                "job_prefix",
            ],
        ),
        (
            "MocassinExtensionV1",
            vec![
                "abi_version",
                "name",
                "version",
                "initialize",
                "before_cycle",
                "after_cycle",
                "before_block",
                "after_block",
                "finalize",
            ],
        ),
        (
            "MocassinExtensionHostV1",
            vec![
                "size",
                "abi_version",
                "user_data",
                "log",
                "config",
                "environment_count",
                "particle_count",
                "lattice_dimensions",
                "particle_at",
                "read_state",
                "read_job",
                "read_cycle_facts",
                "request_state_save",
                "set_acceptance_scale",
                "owns_completion",
                "request_completion",
            ],
        ),
    ] {
        for field in fields {
            c.push_str(&format!("P({name}, {field});\n"));
        }
        c.push_str(&format!(
            "printf(\"sizeof({name})=%zu\\n\", sizeof({name}));\n"
        ));
    }
    c.push_str("return 0;\n}\n");
    fs::write(&source, c).expect("write probe source");
    let compile = Command::new(&compiler)
        .arg("-std=c11")
        .arg("-I")
        .arg(&include_dir)
        .arg(&source)
        .arg("-o")
        .arg(&binary)
        .output()
        .expect("run C compiler");
    assert!(
        compile.status.success(),
        "C compiler failed: {}\n{}",
        String::from_utf8_lossy(&compile.stdout),
        String::from_utf8_lossy(&compile.stderr)
    );
    let run = Command::new(&binary).output().expect("run probe");
    assert!(run.status.success(), "probe failed");
    let mut observed = BTreeMap::new();
    let text = String::from_utf8(run.stdout).expect("probe stdout");
    for line in text.lines() {
        let (key, value) = line.split_once('=').expect("probe line");
        observed.insert(
            key.to_owned(),
            value.parse::<usize>().expect("probe number"),
        );
    }

    let mut expected = BTreeMap::new();
    macro_rules! offsets {
        ($name:literal, $type:ty, [$($field:ident),+]) => {
            $(expected.insert(format!("{}.{}", $name, stringify!($field)), core::mem::offset_of!($type, $field));)+
            expected.insert(format!("sizeof({})", $name), core::mem::size_of::<$type>());
        };
    }
    offsets!(
        "MocassinSimulationStateV1",
        MocassinSimulationStateV1,
        [
            size,
            phase,
            cycles,
            mcs,
            goal,
            simulated_time_s,
            lattice_energy_ev
        ]
    );
    offsets!(
        "MocassinCycleFactsV1",
        MocassinCycleFactsV1,
        [
            size,
            kind,
            outcome,
            has_delta_energy,
            cycles,
            mcs,
            delta_energy_ev,
            lattice_energy_ev
        ]
    );
    offsets!(
        "MocassinJobInfoV1",
        MocassinJobInfoV1,
        [
            size,
            kind,
            job_id,
            reserved,
            target_mcsp,
            temperature_k,
            break_tolerance,
            model_signature,
            seed_hash,
            shard_dir,
            job_prefix
        ]
    );
    offsets!(
        "MocassinExtensionV1",
        MocassinExtensionV1,
        [
            abi_version,
            name,
            version,
            initialize,
            before_cycle,
            after_cycle,
            before_block,
            after_block,
            finalize
        ]
    );
    offsets!(
        "MocassinExtensionHostV1",
        MocassinExtensionHostV1,
        [
            size,
            abi_version,
            user_data,
            log,
            config,
            environment_count,
            particle_count,
            lattice_dimensions,
            particle_at,
            read_state,
            read_job,
            read_cycle_facts,
            request_state_save,
            set_acceptance_scale,
            owns_completion,
            request_completion
        ]
    );
    assert_eq!(observed, expected);
    let _ = fs::remove_dir_all(&temp);
}
