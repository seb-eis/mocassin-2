// SPDX-License-Identifier: MIT

//! Real-writer generation of the canonical `.mcs` contract fixtures.

mod support;

use std::fmt::Write as _;
use std::fs;
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::sync::atomic::AtomicBool;

use mocassin_solver::kmc::{KmcEngine, KmcOptions};
use mocassin_solver::mmc::{MmcEngine, MmcOptions};
use mocassin_solver::state::{FileStateSink, MmcFileStateSink};
use mocassin_state::{MCS_FORMAT_VERSION, McsHistogram, McsState};

use support::initialize;
use support::kmc::{ManualClock, NoopProgress, reversible_pair_job};
use support::mmc::{NoopMmcProgress, set_target_mcsp, set_write_out_count, three_site};
use support::state::TestDir;

#[test]
#[ignore = "regenerates the committed tests/contracts/state-v1*.mcs fixtures"]
fn generate_state_v1_fixtures() {
    let directory = contracts_directory();
    fs::create_dir_all(&directory).expect("contracts directory");

    let kmc = generate_kmc();
    fs::write(directory.join("state-v1.mcs"), &kmc.0).expect("write KMC fixture");
    fs::write(directory.join("state-v1.json"), kmc.1).expect("write KMC summary");

    let mmc = generate_mmc();
    fs::write(directory.join("state-v1-mmc.mcs"), &mmc.0).expect("write MMC fixture");
    fs::write(directory.join("state-v1-mmc.json"), mmc.1).expect("write MMC summary");
}

fn contracts_directory() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../../tests/contracts")
}

fn generate_kmc() -> (Vec<u8>, String) {
    let mut job = reversible_pair_job(1e-16);
    job.settings.target_mcsp = 20;
    job.settings.write_out_count = 0;
    job.settings.pre_run_mcsp = 0;
    job.settings.time_limit_s = None;
    job.settings.min_success_rate = None;
    job.settings.normalization_energy_ev = None;
    let temp = TestDir::new("fixture-kmc");
    let mut sink = FileStateSink::new(temp.path());
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = NoopProgress;
    let mut engine = KmcEngine::new(
        &mut context,
        KmcOptions {
            frequency_precheck: false,
            ..KmcOptions::default()
        },
    )
    .expect("KMC engine");
    engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("KMC fixture run");
    let bytes = fs::read(temp.path().join("run.mcs")).expect("read KMC state");
    let state = mocassin_state::StateReader::new()
        .read_bytes(&bytes)
        .expect("read KMC fixture");
    let summary = summary(&state);
    (bytes, summary)
}

fn generate_mmc() -> (Vec<u8>, String) {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    Arc::make_mut(&mut job.model).signature = "a".repeat(64);
    set_target_mcsp(&mut job, 10);
    set_write_out_count(&mut job, 0);
    let temp = TestDir::new("fixture-mmc");
    let mut sink = MmcFileStateSink::new(temp.path());
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = NoopMmcProgress;
    let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("MMC engine");
    engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("MMC fixture run");
    let bytes = fs::read(temp.path().join("run.mcs")).expect("read MMC state");
    let state = mocassin_state::StateReader::new()
        .read_bytes(&bytes)
        .expect("read MMC fixture");
    let summary = summary(&state);
    (bytes, summary)
}

fn summary(state: &McsState) -> String {
    let metadata = &state.metadata;
    let mut out = String::new();
    writeln!(&mut out, "{{").expect("write");
    writeln!(&mut out, "  \"format\": {},", json("mocassin.mcs.summary")).expect("write");
    writeln!(&mut out, "  \"formatVersion\": {MCS_FORMAT_VERSION},").expect("write");
    writeln!(&mut out, "  \"metadata\": {{").expect("write");
    let metadata_fields: [(&str, String); 29] = [
        ("modelSignature", json(&metadata.model_signature)),
        ("jobId", metadata.job_id.to_string()),
        ("kind", json(metadata.kind.as_str())),
        ("phase", json(metadata.phase.as_str())),
        (
            "latticeSize",
            format!(
                "[{}, {}, {}]",
                metadata.lattice_size[0], metadata.lattice_size[1], metadata.lattice_size[2]
            ),
        ),
        ("positionCount", metadata.position_count.to_string()),
        ("particleCount", metadata.particle_count.to_string()),
        (
            "cellVectorsAngstrom",
            format!(
                "[[{}, {}, {}], [{}, {}, {}], [{}, {}, {}]]",
                number(metadata.cell_vectors_angstrom[0][0]),
                number(metadata.cell_vectors_angstrom[0][1]),
                number(metadata.cell_vectors_angstrom[0][2]),
                number(metadata.cell_vectors_angstrom[1][0]),
                number(metadata.cell_vectors_angstrom[1][1]),
                number(metadata.cell_vectors_angstrom[1][2]),
                number(metadata.cell_vectors_angstrom[2][0]),
                number(metadata.cell_vectors_angstrom[2][1]),
                number(metadata.cell_vectors_angstrom[2][2]),
            ),
        ),
        (
            "particleCharges",
            format!(
                "[{}]",
                metadata
                    .particle_charges
                    .iter()
                    .map(|value| number(*value))
                    .collect::<Vec<_>>()
                    .join(", ")
            ),
        ),
        (
            "particleSymbols",
            format!(
                "[{}]",
                metadata
                    .particle_symbols
                    .iter()
                    .map(|value| json(value))
                    .collect::<Vec<_>>()
                    .join(", ")
            ),
        ),
        (
            "particleVacancyFlags",
            format!(
                "[{}]",
                metadata
                    .particle_vacancy_flags
                    .iter()
                    .map(|value| value.to_string())
                    .collect::<Vec<_>>()
                    .join(", ")
            ),
        ),
        ("temperatureK", number(metadata.temperature_k)),
        ("electricFieldVm", number(metadata.electric_field_vm)),
        (
            "electricFieldDirection",
            format!(
                "[{}, {}, {}]",
                number(metadata.electric_field_direction[0]),
                number(metadata.electric_field_direction[1]),
                number(metadata.electric_field_direction[2])
            ),
        ),
        ("cycleCount", metadata.cycle_count.to_string()),
        ("mcsCount", metadata.mcs_count.to_string()),
        ("targetMcsp", metadata.target_mcsp.to_string()),
        ("simulatedTimeS", number(metadata.simulated_time_s)),
        ("normalizationFactor", number(metadata.normalization_factor)),
        (
            "fixedNormalizationFactor",
            number(metadata.fixed_normalization_factor),
        ),
        (
            "rawMaxJumpProbability",
            number(metadata.raw_max_jump_probability),
        ),
        ("prerunGoal", metadata.prerun_goal.to_string()),
        ("totalGoal", metadata.total_goal.to_string()),
        ("latticeEnergyEv", number(metadata.lattice_energy_ev)),
        ("flags", metadata.flags.to_string()),
        ("rngAlgorithm", json(&metadata.rng_algorithm)),
        ("abortReason", json(&metadata.abort_reason)),
        ("seedHash", json(&metadata.seed_hash)),
        (
            "units",
            format!(
                "{{ \"energy\": {}, \"time\": {}, \"length\": {}, \"tracker\": {} }}",
                json(&metadata.units.energy),
                json(&metadata.units.time),
                json(&metadata.units.length),
                json(&metadata.units.tracker)
            ),
        ),
    ];
    for (index, (key, value)) in metadata_fields.iter().enumerate() {
        let comma = if index + 1 == metadata_fields.len() {
            ""
        } else {
            ","
        };
        writeln!(&mut out, "    {}: {}{comma}", json(key), value).expect("write");
    }
    writeln!(&mut out, "  }},").expect("write");
    writeln!(&mut out, "  \"counters\": [").expect("write");
    for (index, counter) in state.counters.iter().enumerate() {
        let comma = if index + 1 == state.counters.len() {
            ""
        } else {
            ","
        };
        writeln!(
            &mut out,
            "    {{ \"particleIndex\": {}, \"skip\": {}, \"success\": {}, \"rejected\": {}, \"blocked\": {}, \"startUnstable\": {}, \"endUnstable\": {} }}{comma}",
            counter.particle_index,
            counter.skip,
            counter.success,
            counter.rejected,
            counter.blocked,
            counter.start_unstable,
            counter.end_unstable
        )
        .expect("write");
    }
    writeln!(&mut out, "  ],").expect("write");
    writeln!(
        &mut out,
        "  \"trackerCounts\": {{ \"global\": {}, \"mobile\": {}, \"static\": {} }},",
        metadata.tracker_counts.global,
        metadata.tracker_counts.mobile,
        metadata.tracker_counts.static_
    )
    .expect("write");
    writeln!(&mut out, "  \"histogramTotals\": [").expect("write");
    if let Some(entries) = &state.jump_statistics {
        for (index, entry) in entries.iter().enumerate() {
            let comma = if index + 1 == entries.len() { "" } else { "," };
            writeln!(
                &mut out,
                "    {{ \"globalTrackerIndex\": {}, \"acceptedCount\": {}, \"edgeTotal\": {}, \"positiveConfigurationTotal\": {}, \"negativeConfigurationTotal\": {}, \"totalTotal\": {} }}{comma}",
                entry.global_tracker_index,
                entry.accepted_count,
                total(&entry.edge),
                total(&entry.positive_configuration),
                total(&entry.negative_configuration),
                total(&entry.total)
            )
            .expect("write");
        }
    }
    writeln!(&mut out, "  ]").expect("write");
    writeln!(&mut out, "}}").expect("write");
    out
}

fn total(histogram: &McsHistogram) -> u64 {
    histogram
        .bins
        .iter()
        .copied()
        .sum::<u64>()
        .saturating_add(histogram.underflow)
        .saturating_add(histogram.overflow)
}

fn number(value: f64) -> String {
    format!("{value:?}")
}

fn json(value: &str) -> String {
    let mut out = String::from("\"");
    for character in value.chars() {
        match character {
            '"' => out.push_str("\\\""),
            '\\' => out.push_str("\\\\"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            character if character.is_control() => {
                write!(&mut out, "\\u{:04x}", character as u32).expect("write");
            }
            character => out.push(character),
        }
    }
    out.push('"');
    out
}
