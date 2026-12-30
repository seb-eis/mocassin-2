// SPDX-License-Identifier: MIT

//! Acceptance tests over the real-writer C-centered package with equivalent starts and a mask difference.

mod support;

use std::fs;

use mocassin_msl::{Package, decode_model_payload};
use mocassin_types::{ReaderLimits, SimulationKind};

use support::fixture_dir;

fn package_path() -> std::path::PathBuf {
    fixture_dir("step-13-centered").join("step-13-centered.msl")
}

#[test]
fn the_centered_package_maps_and_exposes_equivalent_starts() {
    let package = Package::open_readonly(package_path(), ReaderLimits::default())
        .expect("the centered fixture opens");
    assert_eq!(package.job_ids().expect("ids"), vec![1]);

    let job = package.load_job(1).expect("the centered job maps");
    assert_eq!(job.kind, SimulationKind::Mmc);
    assert_eq!(job.model.counts.particle_count, 4);
    assert_eq!(job.model.counts.position_count, 8);
    assert_eq!(job.model.counts.site_count, 2);
    assert_eq!(job.model.counts.pair_table_count, 4);
    assert_eq!(job.model.counts.cluster_table_count, 0);
    assert_eq!(job.model.counts.collection_count, 1);
    assert_eq!(job.model.counts.direction_count, 4);
    assert_eq!(job.model.counts.rule_count, 2);
    assert_eq!(
        job.model.signature,
        "57a5d066ea660420c7d78d6764d495db4e44195d11e0f9d69a5a979b046d9b57"
    );
    assert_eq!(
        job.model.model_signature,
        "db6120527ff127429b23dc076e141a2c013a59a5316d1e1137af3c27e42c5310"
    );
    assert_eq!(
        job.lattice.signature,
        "0d4701d7f242fdb36348681c72066f0fe02ac2d84c3fc836857e375ed8306f29"
    );
    assert_eq!(job.lattice.lattice_size, [2, 2, 2]);
    assert_eq!(job.lattice.len(), 64);

    let particle_count = job.model.counts.particle_count;
    let mut cross_buckets = Vec::new();
    for position in 0..job.model.counts.position_count {
        for particle in 0..particle_count {
            let bucket = position * particle_count + particle;
            let offset = job.model.transitions.jump_offsets[bucket as usize] as usize;
            let end = job.model.transitions.jump_offsets[bucket as usize + 1] as usize;
            for direction in &job.model.transitions.jump_mapping[offset..end] {
                let direction = &job.model.transitions.directions[*direction as usize];
                if direction.position_id != position {
                    cross_buckets.push((position, direction.position_id));
                }
            }
        }
    }

    assert!(cross_buckets.contains(&(2, 6)), "{cross_buckets:?}");
    assert!(cross_buckets.contains(&(3, 7)), "{cross_buckets:?}");
    assert!(cross_buckets.contains(&(4, 0)), "{cross_buckets:?}");
    assert!(cross_buckets.contains(&(5, 1)), "{cross_buckets:?}");
}

#[test]
fn the_centered_package_maps_the_optional_fractional_coordinates() {
    let package = Package::open_readonly(package_path(), ReaderLimits::default())
        .expect("the centered fixture opens");
    let job = package.load_job(1).expect("the centered job maps");
    for position in &job.model.structure.positions {
        assert!(
            position.fractional.is_some(),
            "the current writer emits fractional for every position"
        );
    }
    let fractional = job.model.structure.positions[0]
        .fractional
        .expect("P0 fractional");
    assert!((fractional[0] - 0.1).abs() < 1e-12);
    assert!((fractional[1] - 0.2).abs() < 1e-12);
    assert!((fractional[2] - 0.3).abs() < 1e-12);

    let legacy = Package::open_readonly(
        support::fixture_file("amend-1-net10", "ceria-temperature-sweep.msl"),
        ReaderLimits::default(),
    )
    .expect("the legacy fixture opens");
    let legacy_job = legacy.load_job(1).expect("the legacy job maps");
    assert!(
        legacy_job
            .model
            .structure
            .positions
            .iter()
            .all(|position| position.fractional.is_none()),
        "pre-change packages omit fractional"
    );
}

#[test]
fn the_centered_package_has_a_per_node_mask_difference() {
    let package = Package::open_readonly(package_path(), ReaderLimits::default())
        .expect("the centered fixture opens");
    let job = package.load_job(1).expect("the centered job maps");
    let model = &job.model;
    let mut differing = Vec::new();

    for collection in &model.transitions.collections {
        let node_count = collection
            .direction_ids
            .iter()
            .map(|direction| {
                model.transitions.directions[direction.get() as usize]
                    .path
                    .len()
            })
            .max()
            .unwrap_or(0);
        for node in 0..node_count {
            let mut masks = Vec::new();
            for direction in &collection.direction_ids {
                let path = &model.transitions.directions[direction.get() as usize].path;
                if let Some(encoding) = path.get(node) {
                    masks.push(model.structure.positions[encoding[3] as usize].allowed_mask);
                }
            }
            if masks.windows(2).any(|pair| pair[0] != pair[1]) {
                differing.push((collection.kind, node, masks));
            }
        }
    }

    assert!(
        !differing.is_empty(),
        "the centered real-writer fixture must carry a per-node mask difference"
    );
}

#[test]
fn the_centered_raw_model_payload_decodes() {
    let payload = fs::read(
        fixture_dir("step-13-centered")
            .join("payloads")
            .join("model-1.bin"),
    )
    .expect("read the centered model payload");
    let model = decode_model_payload(&payload, &ReaderLimits::default())
        .expect("the centered model payload decodes");
    assert_eq!(model.particle.count, 4);
    assert_eq!(model.structure.position_count, 8);
    assert_eq!(model.structure.site_count, 2);
    assert_eq!(model.energy.pair_tables.len(), 4);
    assert_eq!(model.energy.cluster_tables.len(), 0);
    assert_eq!(model.transitions.jump_collections.len(), 1);
    assert_eq!(model.transitions.jump_directions.len(), 4);
    assert_eq!(model.transitions.jump_rules.len(), 2);
}
