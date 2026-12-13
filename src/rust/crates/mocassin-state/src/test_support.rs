// SPDX-License-Identifier: MIT

//! Internal test fixtures for the state crate's unit tests.

use mocassin_rng::Rng;
use serde_bytes::ByteBuf;

use crate::document::{
    MCS_FORMAT, MCS_FORMAT_VERSION, MCS_JUMP_HISTOGRAM_BINS, McsCounter, McsHistogram,
    McsJumpStatistics, McsMetadata, McsPhase, McsState, McsTrackerCounts, McsUnits,
};
use mocassin_types::SimulationKind;

pub(crate) fn histogram() -> McsHistogram {
    McsHistogram {
        min_ev: 0.0,
        max_ev: 5.0,
        bins: vec![0; MCS_JUMP_HISTOGRAM_BINS],
        underflow: 0,
        overflow: 0,
    }
}

pub(crate) fn kmc_state() -> McsState {
    let rng_state = Rng::from_seed([7_u8; 32])
        .export_state()
        .to_bytes()
        .to_vec();
    McsState {
        format: MCS_FORMAT.to_owned(),
        format_version: MCS_FORMAT_VERSION,
        metadata: McsMetadata {
            solver_version: "0.1.0".to_owned(),
            model_signature: "a".repeat(64),
            job_id: 1,
            kind: SimulationKind::Kmc,
            phase: McsPhase::Run,
            created_utc: "2026-12-13T11:23:15Z".to_owned(),
            lattice_size: [1, 1, 2],
            position_count: 1,
            particle_count: 3,
            cell_vectors_angstrom: [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]],
            particle_charges: vec![0.0, 1.0, -1.0],
            particle_symbols: vec!["V".to_owned(), "A".to_owned(), "B".to_owned()],
            particle_vacancy_flags: vec![true, false, false],
            temperature_k: 300.0,
            electric_field_vm: 0.0,
            electric_field_direction: [0.0, 0.0, 0.0],
            tracker_counts: McsTrackerCounts {
                global: 1,
                mobile: 1,
                static_: 1,
            },
            cycle_count: 10,
            mcs_count: 5,
            target_mcsp: 10,
            simulated_time_s: 1.5,
            wall_time_s: Some(2.0),
            normalization_factor: 1.0,
            fixed_normalization_factor: 1.0,
            raw_max_jump_probability: 0.0,
            prerun_goal: 0,
            total_goal: 10,
            lattice_energy_ev: 0.0,
            flags: 0,
            rng_algorithm: mocassin_rng::RNG_ALGORITHM.to_owned(),
            rng_state: ByteBuf::from(rng_state),
            abort_reason: "completed".to_owned(),
            seed_hash: "b".repeat(64),
            units: McsUnits::v1(),
            runner: None,
        },
        lattice: ByteBuf::from(vec![1_u8, 0_u8]),
        counters: (0..3)
            .map(|index| McsCounter {
                particle_index: index,
                skip: 0,
                success: u64::from(index),
                rejected: 0,
                blocked: 0,
                start_unstable: 0,
                end_unstable: 0,
            })
            .collect(),
        global_trackers: Some(vec![[1.0, 2.0, 3.0]]),
        mobile_trackers: Some(vec![[4.0, 5.0, 6.0]]),
        static_trackers: Some(vec![[7.0, 8.0, 9.0]]),
        mobile_mapping: Some(vec![0]),
        jump_statistics: Some(vec![McsJumpStatistics {
            global_tracker_index: 0,
            particle_index: 1,
            transition_index: 0,
            accepted_count: 2,
            edge: histogram(),
            positive_configuration: histogram(),
            negative_configuration: histogram(),
            total: histogram(),
        }]),
        energy_samples: Vec::new(),
        particle_positions: None,
    }
}
