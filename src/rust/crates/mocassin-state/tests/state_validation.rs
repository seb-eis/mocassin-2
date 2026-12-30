// SPDX-License-Identifier: MIT

//! Reader validation, compatibility, and cap acceptance for the neutral `.mcs` document.

mod support;

use std::fs;

use mocassin_state::{
    MCS_JUMP_HISTOGRAM_BINS, McsBinding, McsCounter, McsHistogram, McsMetadata, McsState,
    McsVector3, StateError, StateLimits, StateReader,
};
use mocassin_types::SimulationKind;
use serde::Serialize;
use serde_bytes::ByteBuf;

use support::{TestDir, encode, mmc_state, state};

fn read_bytes(state: &McsState) -> Result<McsState, StateError> {
    StateReader::new().read_bytes(&encode(state))
}

#[test]
fn unknown_format_and_major_are_rejected() {
    let mut document = state();
    document.format = "other".to_owned();
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::Format { .. })
    ));

    let mut document = state();
    document.format_version = 2;
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::UnsupportedVersion {
            found: 2,
            supported: 1
        })
    ));

    let mut document = state();
    document.format_version = 0;
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::UnsupportedVersion {
            found: 0,
            supported: 1
        })
    ));
}

#[test]
fn missing_wall_time_is_rejected_fail_closed() {
    let mut document = state();
    document.metadata.wall_time_s = None;
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::MissingWallTime)
    ));
}

#[test]
fn bad_wall_time_values_are_rejected() {
    for value in [-1.0, f64::NAN, f64::INFINITY] {
        let mut document = state();
        document.metadata.wall_time_s = Some(value);
        assert!(
            matches!(read_bytes(&document), Err(StateError::NonFinite { .. })),
            "wall time {value} must be rejected"
        );
    }
}

#[test]
fn created_utc_accepts_iso8601_utc_variants() {
    for value in [
        "2026-12-13T11:23:15Z",
        "2026-12-13T11:23:15.1234567Z",
        "2026-12-13T11:23:15.1234567+00:00",
        "2024-02-29T23:59:59Z",
    ] {
        let mut document = state();
        document.metadata.created_utc = value.to_owned();
        assert!(
            read_bytes(&document).is_ok(),
            "createdUtc {value} must validate"
        );
    }
}

#[test]
fn created_utc_rejects_non_utc_offsets_and_malformed_values() {
    for value in [
        "2026-12-13T11:23:15+01:00",
        "2026-02-30T11:23:15Z",
        "2026-12-13T11:23:15",
        "not-a-date",
        "2026-12-13T11:23:15.",
    ] {
        let mut document = state();
        document.metadata.created_utc = value.to_owned();
        assert!(
            matches!(
                read_bytes(&document),
                Err(StateError::Metadata {
                    field: "createdUtc",
                    ..
                })
            ),
            "createdUtc {value} must be rejected"
        );
    }
}

#[test]
fn lattice_length_particle_index_and_cell_vectors_are_validated() {
    let mut document = state();
    document.lattice = ByteBuf::from(vec![1_u8]);
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::LatticeLength { .. })
    ));

    let mut document = state();
    document.lattice = ByteBuf::from(vec![3_u8, 0_u8]);
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::ParticleIndex { value: 3, .. })
    ));

    let mut document = state();
    document.metadata.cell_vectors_angstrom = [[0.0; 3]; 3];
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::Metadata {
            field: "cellVectorsAngstrom",
            ..
        })
    ));

    let mut document = state();
    document.metadata.cell_vectors_angstrom[0][0] = f64::NAN;
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::Metadata {
            field: "cellVectorsAngstrom",
            ..
        })
    ));
}

#[test]
fn metadata_vector_lengths_and_tracker_counts_are_validated() {
    let mut document = state();
    document.metadata.particle_charges.pop();
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::TrackerCount {
            field: "particleCharges",
            ..
        })
    ));

    let mut document = state();
    document.global_trackers = Some(Vec::new());
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::TrackerCount {
            field: "globalTrackers",
            ..
        })
    ));

    let mut document = state();
    document.mobile_trackers = Some(Vec::new());
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::TrackerCount {
            field: "mobileTrackers",
            ..
        })
    ));
}

#[test]
fn electric_field_direction_must_be_normalized_when_the_field_is_nonzero() {
    let mut valid = state();
    valid.metadata.electric_field_vm = 1.0;
    valid.metadata.electric_field_direction = [1.0, 0.0, 0.0];
    assert!(read_bytes(&valid).is_ok());

    let mut zero = state();
    zero.metadata.electric_field_vm = 1.0;
    zero.metadata.electric_field_direction = [0.0, 0.0, 0.0];
    assert!(matches!(
        read_bytes(&zero),
        Err(StateError::Metadata {
            field: "electricFieldDirection",
            ..
        })
    ));

    let mut unnormalized = state();
    unnormalized.metadata.electric_field_vm = 1.0;
    unnormalized.metadata.electric_field_direction = [2.0, 0.0, 0.0];
    assert!(matches!(
        read_bytes(&unnormalized),
        Err(StateError::Metadata {
            field: "electricFieldDirection",
            ..
        })
    ));
}

#[test]
fn particle_charges_must_be_finite() {
    for value in [f64::NAN, f64::INFINITY] {
        let mut document = state();
        document.metadata.particle_charges[1] = value;
        assert!(matches!(
            read_bytes(&document),
            Err(StateError::NonFinite {
                field: "particleCharges"
            })
        ));
    }
}

#[test]
fn mobile_mapping_is_a_distinct_subset_of_non_void_environments() {
    let mut duplicate = state();
    duplicate.metadata.tracker_counts.mobile = 2;
    duplicate.mobile_trackers = Some(vec![[0.0; 3]; 2]);
    duplicate.mobile_mapping = Some(vec![0, 0]);
    assert!(matches!(
        read_bytes(&duplicate),
        Err(StateError::MobileMapping { .. })
    ));

    let mut out_of_range = state();
    out_of_range.mobile_mapping = Some(vec![2]);
    assert!(matches!(
        read_bytes(&out_of_range),
        Err(StateError::MobileMapping { .. })
    ));

    let mut void_target = state();
    void_target.mobile_mapping = Some(vec![1]);
    assert!(matches!(
        read_bytes(&void_target),
        Err(StateError::MobileMapping { .. })
    ));

    let mut subset = state();
    subset.lattice = ByteBuf::from(vec![1_u8, 2_u8]);
    subset.metadata.tracker_counts.mobile = 1;
    subset.mobile_trackers = Some(vec![[0.0; 3]]);
    subset.mobile_mapping = Some(vec![0]);
    assert!(
        read_bytes(&subset).is_ok(),
        "a mobile subset of the non-void environments is valid"
    );
}

#[test]
fn jump_statistics_indices_histograms_and_finite_values_are_validated() {
    let mut duplicate = state();
    duplicate.metadata.tracker_counts.global = 2;
    duplicate.global_trackers = Some(vec![[0.0; 3]; 2]);
    duplicate.jump_statistics = Some(vec![
        duplicate.jump_statistics.as_ref().expect("jump")[0].clone(),
        duplicate.jump_statistics.as_ref().expect("jump")[0].clone(),
    ]);
    assert!(matches!(
        read_bytes(&duplicate),
        Err(StateError::Histogram {
            field: "globalTrackerIndex",
            ..
        })
    ));

    let mut out_of_range = state();
    out_of_range.jump_statistics.as_mut().expect("jump")[0].global_tracker_index = 5;
    assert!(matches!(
        read_bytes(&out_of_range),
        Err(StateError::Histogram {
            field: "globalTrackerIndex",
            ..
        })
    ));

    let mut bad_range = state();
    bad_range.jump_statistics.as_mut().expect("jump")[0]
        .edge
        .max_ev = 0.0;
    assert!(matches!(
        read_bytes(&bad_range),
        Err(StateError::Histogram { field: "edge", .. })
    ));

    let mut nan_tracker = state();
    nan_tracker.global_trackers = Some(vec![[f64::NAN, 0.0, 0.0]]);
    assert!(matches!(
        read_bytes(&nan_tracker),
        Err(StateError::NonFinite { field: "trackers" })
    ));
}

#[test]
fn histogram_bin_count_must_be_exactly_1000() {
    for bins in [MCS_JUMP_HISTOGRAM_BINS - 1, MCS_JUMP_HISTOGRAM_BINS + 1] {
        let mut document = state();
        document.jump_statistics.as_mut().expect("jump")[0].edge = McsHistogram {
            min_ev: 0.0,
            max_ev: 5.0,
            bins: vec![0; bins],
            underflow: 0,
            overflow: 0,
        };
        assert!(matches!(
            read_bytes(&document),
            Err(StateError::Histogram { field: "edge", .. })
        ));
    }
}

#[test]
fn energy_samples_are_finite_and_within_the_mcs_count() {
    let mut late = state();
    late.energy_samples = vec![mocassin_state::McsEnergySample {
        mcs: 6,
        lattice_energy_ev: 0.0,
        accepted_delta_ev: 0.0,
    }];
    assert!(matches!(
        read_bytes(&late),
        Err(StateError::Metadata {
            field: "energySamples",
            ..
        })
    ));

    let mut decreasing = state();
    decreasing.metadata.mcs_count = 10;
    decreasing.energy_samples = vec![
        mocassin_state::McsEnergySample {
            mcs: 5,
            lattice_energy_ev: 0.0,
            accepted_delta_ev: 0.0,
        },
        mocassin_state::McsEnergySample {
            mcs: 4,
            lattice_energy_ev: 0.0,
            accepted_delta_ev: 0.0,
        },
    ];
    assert!(matches!(
        read_bytes(&decreasing),
        Err(StateError::Metadata {
            field: "energySamples",
            ..
        })
    ));

    let mut nan = state();
    nan.energy_samples = vec![mocassin_state::McsEnergySample {
        mcs: 5,
        lattice_energy_ev: f64::NAN,
        accepted_delta_ev: 0.0,
    }];
    assert!(matches!(
        read_bytes(&nan),
        Err(StateError::NonFinite {
            field: "energySamples"
        })
    ));
}

#[test]
fn energy_samples_mcs_must_be_strictly_increasing() {
    let mut first_zero = state();
    first_zero.metadata.mcs_count = 10;
    first_zero.energy_samples = vec![mocassin_state::McsEnergySample {
        mcs: 0,
        lattice_energy_ev: 0.0,
        accepted_delta_ev: 0.0,
    }];
    assert!(
        read_bytes(&first_zero).is_ok(),
        "a first sample at zero is valid"
    );

    for samples in [vec![0, 0], vec![5, 5], vec![5, 4]] {
        let mut document = state();
        document.metadata.mcs_count = 10;
        document.energy_samples = samples
            .into_iter()
            .map(|mcs| mocassin_state::McsEnergySample {
                mcs,
                lattice_energy_ev: 0.0,
                accepted_delta_ev: 0.0,
            })
            .collect();
        assert!(
            matches!(
                read_bytes(&document),
                Err(StateError::Metadata {
                    field: "energySamples",
                    ..
                })
            ),
            "duplicate or decreasing sample mcs must be rejected"
        );
    }
}

#[test]
fn missing_energy_samples_decodes_to_empty() {
    let document = state();
    let mirror = StateWithoutEnergy {
        format: &document.format,
        format_version: document.format_version,
        metadata: &document.metadata,
        lattice: &document.lattice,
        counters: &document.counters,
        global_trackers: &document.global_trackers,
        mobile_trackers: &document.mobile_trackers,
        static_trackers: &document.static_trackers,
        mobile_mapping: &document.mobile_mapping,
        jump_statistics: &document.jump_statistics,
        particle_positions: &document.particle_positions,
    };
    let bytes = rmp_serde::to_vec_named(&mirror).expect("encode");
    let decoded = StateReader::new().read_bytes(&bytes).expect("decode");
    assert!(decoded.energy_samples.is_empty());
}

#[test]
fn abort_reason_must_be_known() {
    let mut document = state();
    document.metadata.abort_reason = "paused".to_owned();
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::Metadata {
            field: "abortReason",
            ..
        })
    ));
}

#[test]
fn mmc_rejects_non_empty_kmc_fields() {
    let mut global = mmc_state();
    global.global_trackers = Some(vec![[0.0; 3]]);
    assert!(matches!(
        read_bytes(&global),
        Err(StateError::TrackerCount {
            field: "globalTrackers",
            ..
        })
    ));

    let mut mapping = mmc_state();
    mapping.mobile_mapping = Some(vec![0]);
    assert!(matches!(
        read_bytes(&mapping),
        Err(StateError::TrackerCount {
            field: "mobileMapping",
            ..
        })
    ));

    let mut jump = mmc_state();
    jump.jump_statistics = Some(Vec::new());
    assert!(read_bytes(&jump).is_ok());
    jump.jump_statistics = Some(vec![state().jump_statistics.expect("jump")[0].clone()]);
    assert!(matches!(
        read_bytes(&jump),
        Err(StateError::TrackerCount {
            field: "jumpStatistics",
            ..
        })
    ));
}

#[test]
fn kmc_prerun_goal_must_not_exceed_total_goal() {
    let mut document = state();
    document.metadata.prerun_goal = 11;
    document.metadata.total_goal = 10;
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::Metadata {
            field: "prerunGoal",
            ..
        })
    ));

    let mut equal = state();
    equal.metadata.prerun_goal = 10;
    equal.metadata.total_goal = 10;
    assert!(read_bytes(&equal).is_ok(), "equal goals must validate");
}

#[test]
fn mmc_rejects_nonzero_time_normalization_and_goals() {
    let mutations: [fn(&mut McsState); 7] = [
        |state: &mut McsState| state.metadata.simulated_time_s = 1.0,
        |state: &mut McsState| state.metadata.normalization_factor = 2.0,
        |state: &mut McsState| state.metadata.fixed_normalization_factor = 2.0,
        |state: &mut McsState| state.metadata.raw_max_jump_probability = 1.0,
        |state: &mut McsState| state.metadata.prerun_goal = 1,
        |state: &mut McsState| state.metadata.total_goal = 1,
        |state: &mut McsState| state.metadata.phase = mocassin_state::McsPhase::Prerun,
    ];
    for mutate in mutations {
        let mut document = mmc_state();
        mutate(&mut document);
        assert!(matches!(
            read_bytes(&document),
            Err(StateError::Metadata { .. })
        ));
    }
}

#[test]
fn invalid_particle_positions_and_runner_are_rejected() {
    let mut length = state();
    length.particle_positions = Some(vec![0, 0]);
    assert!(matches!(
        read_bytes(&length),
        Err(StateError::TrackerCount {
            field: "particlePositions",
            ..
        })
    ));

    let mut range = state();
    range.particle_positions = Some(vec![9]);
    assert!(matches!(
        read_bytes(&range),
        Err(StateError::MobileMapping { .. })
    ));

    let mut runner = state();
    runner.metadata.runner = Some(mocassin_state::McsRunner {
        os: String::new(),
        arch: "x86_64".to_owned(),
        rust_version: "1.99.1".to_owned(),
    });
    assert!(matches!(
        read_bytes(&runner),
        Err(StateError::Metadata {
            field: "runner.os",
            ..
        })
    ));
}

#[test]
fn reader_default_input_cap_is_4_gib() {
    assert_eq!(
        StateReader::new().max_encoded_bytes(),
        4 * 1024 * 1024 * 1024
    );
}

#[test]
fn input_above_the_configured_cap_is_rejected_before_decode() {
    let reader = StateReader::with_limits(StateLimits {
        max_encoded_bytes: 10,
    });
    assert!(matches!(
        reader.read_bytes(&[0_u8; 11]),
        Err(StateError::SizeCap {
            limit: 10,
            observed: 11
        })
    ));

    let directory = TestDir::new("read-cap");
    let path = directory.path().join("run.mcs");
    fs::write(&path, [0_u8; 11]).expect("write");
    assert!(matches!(
        reader.read_path(&path),
        Err(StateError::SizeCap {
            limit: 10,
            observed: 11
        })
    ));
}

#[test]
fn rng_algorithm_and_state_blob_are_validated() {
    let mut algorithm = state();
    algorithm.metadata.rng_algorithm = "other".to_owned();
    assert!(matches!(
        read_bytes(&algorithm),
        Err(StateError::RngState { .. })
    ));

    let mut length = state();
    length.metadata.rng_state = ByteBuf::from(vec![0_u8; 63]);
    assert!(matches!(
        read_bytes(&length),
        Err(StateError::RngState { .. })
    ));

    let mut magic = state();
    magic.metadata.rng_state = ByteBuf::from(vec![0_u8; 64]);
    assert!(matches!(
        read_bytes(&magic),
        Err(StateError::RngState { .. })
    ));

    let mut version = state();
    let mut bytes = version.metadata.rng_state.to_vec();
    bytes[4] = 2;
    version.metadata.rng_state = ByteBuf::from(bytes);
    assert!(matches!(
        read_bytes(&version),
        Err(StateError::RngState { .. })
    ));
}

#[test]
fn unknown_fields_are_ignored() {
    let document = state();
    let mirror = StateWithoutEnergy {
        format: &document.format,
        format_version: document.format_version,
        metadata: &document.metadata,
        lattice: &document.lattice,
        counters: &document.counters,
        global_trackers: &document.global_trackers,
        mobile_trackers: &document.mobile_trackers,
        static_trackers: &document.static_trackers,
        mobile_mapping: &document.mobile_mapping,
        jump_statistics: &document.jump_statistics,
        particle_positions: &document.particle_positions,
    };
    let bytes = rmp_serde::to_vec_named(&WithUnknown {
        state: mirror,
        unknown_field: 7,
    })
    .expect("encode");
    let decoded = StateReader::new().read_bytes(&bytes).expect("decode");
    assert_eq!(decoded.metadata.job_id, document.metadata.job_id);
}

#[test]
fn truncated_and_corrupt_messagepack_is_rejected_with_context() {
    assert!(matches!(
        StateReader::new().read_bytes(&[0xc1]),
        Err(StateError::Decode { .. })
    ));
    let bytes = encode(&state());
    assert!(matches!(
        StateReader::new().read_bytes(&bytes[..bytes.len() / 2]),
        Err(StateError::Decode { .. })
    ));
    let mut trailing = bytes;
    trailing.push(0);
    assert!(matches!(
        StateReader::new().read_bytes(&trailing),
        Err(StateError::TrailingBytes)
    ));
}

#[test]
fn binding_mismatch_is_rejected() {
    let document = state();
    let binding = McsBinding {
        model_signature: &document.metadata.model_signature,
        seed_hash: &document.metadata.seed_hash,
        job_id: document.metadata.job_id,
        kind: document.metadata.kind,
        lattice_size: document.metadata.lattice_size,
        position_count: document.metadata.position_count,
        particle_count: document.metadata.particle_count,
    };
    document
        .validate_against(&binding)
        .expect("matching binding");

    for field in [
        "modelSignature",
        "seedHash",
        "jobId",
        "kind",
        "latticeSize",
        "positionCount",
        "particleCount",
    ] {
        let mut wrong = binding;
        let wrong_string = "c".repeat(64);
        let wrong_seed = "d".repeat(64);
        match field {
            "modelSignature" => wrong.model_signature = &wrong_string,
            "seedHash" => wrong.seed_hash = &wrong_seed,
            "jobId" => wrong.job_id += 1,
            "kind" => wrong.kind = SimulationKind::Mmc,
            "latticeSize" => wrong.lattice_size = [2, 1, 1],
            "positionCount" => wrong.position_count += 1,
            "particleCount" => wrong.particle_count += 1,
            _ => unreachable!(),
        }
        assert!(
            matches!(
                document.validate_against(&wrong),
                Err(StateError::Binding { .. })
            ),
            "binding field {field} must be checked"
        );
    }
}

#[test]
fn validation_guard_rejects_an_inconsistent_document() {
    let mut document = state();
    document.lattice = ByteBuf::from(vec![1_u8]);
    assert!(matches!(
        read_bytes(&document),
        Err(StateError::LatticeLength { .. })
    ));
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct StateWithoutEnergy<'a> {
    format: &'a str,
    format_version: u32,
    metadata: &'a McsMetadata,
    lattice: &'a ByteBuf,
    counters: &'a [McsCounter],
    global_trackers: &'a Option<Vec<McsVector3>>,
    mobile_trackers: &'a Option<Vec<McsVector3>>,
    static_trackers: &'a Option<Vec<McsVector3>>,
    mobile_mapping: &'a Option<Vec<u32>>,
    jump_statistics: &'a Option<Vec<mocassin_state::McsJumpStatistics>>,
    particle_positions: &'a Option<Vec<u32>>,
}

#[derive(Serialize)]
struct WithUnknown<'a> {
    #[serde(flatten)]
    state: StateWithoutEnergy<'a>,
    #[serde(rename = "unknownField")]
    unknown_field: u32,
}
