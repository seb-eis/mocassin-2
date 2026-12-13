// SPDX-License-Identifier: MIT

//! The committed `.mcs` contract fixtures and their safe canonical summaries.

use std::fs;
use std::path::{Path, PathBuf};

use mocassin_state::{McsPhase, McsState, McsTrackerCounts, StateReader};
use mocassin_types::SimulationKind;

fn contracts() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../../tests/contracts")
}

fn fixture(name: &str) -> McsState {
    StateReader::new()
        .read_path(&contracts().join(name))
        .expect("fixture reads")
}

#[test]
fn state_v1_kmc_fixture_matches_its_canonical_summary() {
    let state = fixture("state-v1.mcs");
    assert_eq!(
        state.metadata.model_signature,
        "abbd7062c53dd66a42009c52ffd7169e75645d78dac3c4cf7d5f94f7bddb2e79"
    );
    assert_eq!(state.metadata.job_id, 1);
    assert_eq!(state.metadata.kind, SimulationKind::Kmc);
    assert_eq!(state.metadata.phase, McsPhase::Run);
    assert_eq!(state.metadata.lattice_size, [1, 1, 1]);
    assert_eq!(state.metadata.position_count, 3);
    assert_eq!(state.metadata.particle_count, 4);
    assert_eq!(state.metadata.target_mcsp, 20);
    assert_eq!(state.metadata.cycle_count, 100);
    assert_eq!(state.metadata.mcs_count, 100);
    assert_eq!(state.metadata.total_goal, 100);
    assert_eq!(state.metadata.abort_reason, "completed");
    assert_eq!(
        state.metadata.seed_hash,
        "ac25163171b032250569004ff1aa0307814a944ba04dc138b16690216d590862"
    );
    assert_eq!(
        state.metadata.tracker_counts,
        McsTrackerCounts {
            global: 2,
            mobile: 2,
            static_: 9,
        }
    );
    assert_eq!(state.counters.len(), 4);
    assert_eq!(
        state
            .counters
            .iter()
            .map(|counter| counter.success)
            .collect::<Vec<_>>(),
        [0, 0, 100, 0]
    );
    let identities = state
        .jump_statistics
        .as_ref()
        .expect("KMC jump statistics")
        .iter()
        .map(|entry| {
            (
                entry.global_tracker_index,
                entry.particle_index,
                entry.transition_index,
                entry.accepted_count,
            )
        })
        .collect::<Vec<_>>();
    assert_eq!(identities, [(0, 1, 0, 100), (1, 2, 0, 100)]);
    for entry in state.jump_statistics.as_ref().expect("jump statistics") {
        assert_eq!(
            entry.edge.bins.iter().sum::<u64>() + entry.edge.underflow + entry.edge.overflow,
            100
        );
        assert_eq!(
            entry.positive_configuration.bins.iter().sum::<u64>()
                + entry.positive_configuration.underflow
                + entry.positive_configuration.overflow,
            100
        );
        assert_eq!(
            entry.negative_configuration.bins.iter().sum::<u64>()
                + entry.negative_configuration.underflow
                + entry.negative_configuration.overflow,
            100
        );
        assert_eq!(
            entry.total.bins.iter().sum::<u64>() + entry.total.underflow + entry.total.overflow,
            100
        );
    }
}

#[test]
fn state_v1_mmc_fixture_matches_its_canonical_summary() {
    let state = fixture("state-v1-mmc.mcs");
    assert_eq!(state.metadata.model_signature, "a".repeat(64));
    assert_eq!(state.metadata.job_id, 1);
    assert_eq!(state.metadata.kind, SimulationKind::Mmc);
    assert_eq!(state.metadata.phase, McsPhase::Run);
    assert_eq!(state.metadata.lattice_size, [1, 1, 1]);
    assert_eq!(state.metadata.position_count, 3);
    assert_eq!(state.metadata.particle_count, 3);
    assert_eq!(state.metadata.target_mcsp, 10);
    assert_eq!(state.metadata.cycle_count, 147);
    assert_eq!(state.metadata.mcs_count, 100);
    assert_eq!(state.metadata.tracker_counts, McsTrackerCounts::zeroed());
    assert_eq!(state.metadata.simulated_time_s, 0.0);
    assert_eq!(state.metadata.normalization_factor, 1.0);
    assert_eq!(state.metadata.fixed_normalization_factor, 1.0);
    assert_eq!(state.metadata.raw_max_jump_probability, 0.0);
    assert_eq!(state.metadata.prerun_goal, 0);
    assert_eq!(state.metadata.total_goal, 0);
    assert_eq!(
        state
            .counters
            .iter()
            .map(|counter| (counter.success, counter.rejected))
            .collect::<Vec<_>>(),
        [(0, 0), (49, 0), (51, 47)]
    );
    assert!(state.global_trackers.is_none());
    assert!(state.mobile_trackers.is_none());
    assert!(state.static_trackers.is_none());
    assert!(state.mobile_mapping.is_none());
    assert!(state.jump_statistics.is_none());
    assert_eq!(state.energy_samples.len(), 1);
    assert_eq!(state.energy_samples[0].mcs, 100);
    assert_eq!(state.energy_samples[0].lattice_energy_ev, 0.0);
    assert_eq!(state.energy_samples[0].accepted_delta_ev, 0.0);
}

#[test]
fn golden_summaries_are_well_formed_and_have_the_contract_keys() {
    for name in ["state-v1.json", "state-v1-mmc.json"] {
        let text = fs::read_to_string(contracts().join(name)).expect("summary");
        assert!(
            text.trim_start().starts_with('{'),
            "{name} must be an object"
        );
        assert!(
            text.trim_end().ends_with('}'),
            "{name} must close its object"
        );
        assert_eq!(
            text.matches('{').count(),
            text.matches('}').count(),
            "{name} must have balanced braces"
        );
        assert_eq!(
            text.matches('"').count() % 2,
            0,
            "{name} must have balanced quotes"
        );
        let mut previous = 0;
        for key in [
            "\"format\"",
            "\"formatVersion\"",
            "\"metadata\"",
            "\"counters\"",
            "\"trackerCounts\"",
            "\"histogramTotals\"",
        ] {
            let position = text.find(key).expect("top-level key");
            assert!(position >= previous, "{name} key order at {key}");
            previous = position;
        }
    }
}

#[test]
fn golden_summaries_exclude_rng_state_and_wall_time() {
    for name in ["state-v1.json", "state-v1-mmc.json"] {
        let text = fs::read_to_string(contracts().join(name)).expect("summary");
        for forbidden in [
            "\"rngState\"",
            "\"wallTimeS\"",
            "\"createdUtc\"",
            "\"solverVersion\"",
            "\"runner\"",
        ] {
            assert!(
                !text.contains(forbidden),
                "{name} must not contain {forbidden}"
            );
        }
        for required in ["\"seedHash\"", "\"rngAlgorithm\"", "\"metadata\""] {
            assert!(text.contains(required), "{name} must contain {required}");
        }
    }
}
