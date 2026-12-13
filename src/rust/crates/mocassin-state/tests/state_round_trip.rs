// SPDX-License-Identifier: MIT

//! Round-trip and atomic-writer acceptance for the neutral `.mcs` document.

mod support;

use std::fs;

use mocassin_state::{McsRunner, StateError, StateLimits, StateReader, StateWriter};

use support::{TestDir, mmc_state, state};

fn count_temp_files(directory: &std::path::Path) -> usize {
    fs::read_dir(directory)
        .expect("read directory")
        .filter(|entry| {
            entry
                .as_ref()
                .expect("entry")
                .file_name()
                .to_string_lossy()
                .ends_with(".tmp")
        })
        .count()
}

#[test]
fn writer_default_cap_is_3_5_gib() {
    assert_eq!(StateWriter::new().max_encoded_bytes(), 3_758_096_384);
}

#[test]
fn kmc_document_round_trips_through_a_file() {
    let directory = TestDir::new("kmc-round-trip");
    let path = directory.path().join("run.mcs");
    let document = state();
    StateWriter::new()
        .write_path(&document, &path)
        .expect("write");
    let decoded = StateReader::new().read_path(&path).expect("read");
    assert_eq!(decoded, document);
}

#[test]
fn mmc_document_round_trips_without_kmc_fields() {
    let directory = TestDir::new("mmc-round-trip");
    let path = directory.path().join("run.mcs");
    let document = mmc_state();
    StateWriter::new()
        .write_path(&document, &path)
        .expect("write");
    let decoded = StateReader::new().read_path(&path).expect("read");
    assert_eq!(decoded, document);
    assert!(decoded.global_trackers.is_none());
    assert!(decoded.mobile_trackers.is_none());
    assert!(decoded.static_trackers.is_none());
    assert!(decoded.mobile_mapping.is_none());
    assert!(decoded.jump_statistics.is_none());
    assert_eq!(
        decoded.metadata.tracker_counts,
        mocassin_state::McsTrackerCounts::zeroed()
    );
    assert_eq!(decoded.metadata.phase, mocassin_state::McsPhase::Run);
}

#[test]
fn mmc_document_accepts_empty_kmc_fields() {
    let directory = TestDir::new("mmc-empty-kmc-fields");
    let path = directory.path().join("run.mcs");
    let mut document = mmc_state();
    document.global_trackers = Some(Vec::new());
    document.mobile_trackers = Some(Vec::new());
    document.static_trackers = Some(Vec::new());
    document.mobile_mapping = Some(Vec::new());
    document.jump_statistics = Some(Vec::new());
    StateWriter::new()
        .write_path(&document, &path)
        .expect("write");
    let decoded = StateReader::new().read_path(&path).expect("read");
    assert_eq!(decoded, document);
}

#[test]
fn kmc_document_accepts_empty_jump_statistics() {
    let directory = TestDir::new("kmc-no-jump-logging");
    let path = directory.path().join("run.mcs");
    let mut document = state();
    document.jump_statistics = Some(Vec::new());
    StateWriter::new()
        .write_path(&document, &path)
        .expect("write");
    let decoded = StateReader::new().read_path(&path).expect("read");
    assert_eq!(decoded, document);
}

#[test]
fn encoded_document_is_deterministic() {
    let writer = StateWriter::new();
    let document = state();
    assert_eq!(
        writer.write_bytes(&document).expect("first"),
        writer.write_bytes(&document).expect("second")
    );
}

#[test]
fn previous_state_is_kept_as_run_mcs_bak() {
    let directory = TestDir::new("backup");
    let path = directory.path().join("run.mcs");
    let first = state();
    StateWriter::new()
        .write_path(&first, &path)
        .expect("first write");
    let first_bytes = fs::read(&path).expect("first bytes");

    let mut second = state();
    second.metadata.mcs_count = 6;
    StateWriter::new()
        .write_path(&second, &path)
        .expect("second write");
    let second_bytes = fs::read(&path).expect("second bytes");
    let backup = directory.path().join("run.mcs.bak");
    assert_eq!(fs::read(&backup).expect("backup"), first_bytes);
    assert_eq!(
        second_bytes,
        StateWriter::new().write_bytes(&second).expect("bytes")
    );
    assert_ne!(first_bytes, second_bytes);
}

#[test]
fn without_backup_replaces_the_target_and_writes_no_bak() {
    let directory = TestDir::new("no-backup");
    let path = directory.path().join("run.mcs");
    let mut first = state();
    StateWriter::new()
        .with_backup(false)
        .write_path(&first, &path)
        .expect("first write");
    first.metadata.mcs_count = 6;
    StateWriter::new()
        .with_backup(false)
        .write_path(&first, &path)
        .expect("second write");
    assert!(!directory.path().join("run.mcs.bak").exists());
    assert_eq!(StateReader::new().read_path(&path).expect("read"), first);
}

#[test]
fn size_cap_failure_leaves_the_previous_state_untouched() {
    let directory = TestDir::new("size-cap");
    let path = directory.path().join("run.mcs");
    let first = state();
    StateWriter::new()
        .write_path(&first, &path)
        .expect("first write");
    let first_bytes = fs::read(&path).expect("first bytes");
    let mut second = state();
    second.metadata.mcs_count = 6;
    let error = StateWriter::with_limits(StateLimits {
        max_encoded_bytes: 64,
    })
    .write_path(&second, &path)
    .expect_err("size cap must fail");
    assert!(matches!(error, StateError::SizeCap { .. }));
    assert_eq!(fs::read(&path).expect("target"), first_bytes);
    assert_eq!(count_temp_files(directory.path()), 0);
}

#[test]
fn write_validates_before_touching_the_target() {
    let directory = TestDir::new("validate-before-write");
    let path = directory.path().join("run.mcs");
    let mut document = state();
    document.lattice = serde_bytes::ByteBuf::from(vec![1_u8]);
    let error = StateWriter::new()
        .write_path(&document, &path)
        .expect_err("invalid lattice");
    assert!(matches!(error, StateError::LatticeLength { .. }));
    assert!(!path.exists());
    assert_eq!(count_temp_files(directory.path()), 0);
}

#[test]
fn kmc_document_emits_an_empty_energy_sample_array() {
    let bytes = StateWriter::new().write_bytes(&state()).expect("encode");
    assert!(
        bytes
            .windows(b"energySamples".len())
            .any(|window| window == b"energySamples"),
        "the KMC writer must emit the energySamples key"
    );
}

#[test]
fn particle_positions_and_runner_round_trip() {
    let directory = TestDir::new("optional-fields");
    let path = directory.path().join("run.mcs");
    let mut document = state();
    document.particle_positions = Some(vec![0]);
    document.metadata.runner = Some(McsRunner {
        os: "linux".to_owned(),
        arch: "x86_64".to_owned(),
        rust_version: "1.99.1".to_owned(),
    });
    StateWriter::new()
        .write_path(&document, &path)
        .expect("write");
    let decoded = StateReader::new().read_path(&path).expect("read");
    assert_eq!(decoded, document);
}
