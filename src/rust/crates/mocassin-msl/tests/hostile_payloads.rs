// SPDX-License-Identifier: MIT

//! Hostile and malformed payload tests: the reader must fail cleanly and within its bounds.

mod support;

use std::fs;

use mocassin_msl::{
    PackageError, decode_lattice_payload, decode_model_payload, decompress_payload,
};
use mocassin_types::{ErrorClass, ReaderLimits};

use support::{msgpack, payloads, raw_payload};

fn expect_package_error(error: &mocassin_msl::PackageError) {
    assert_eq!(error.kind(), ErrorClass::Package);
}

#[test]
fn a_duplicate_known_key_is_rejected() {
    let mut bytes = msgpack::map(2);
    bytes.extend(msgpack::string("format_version"));
    bytes.extend(msgpack::uint(1));
    bytes.extend(msgpack::string("format_version"));
    bytes.extend(msgpack::uint(1));

    let error = decode_model_payload(&bytes, &ReaderLimits::default()).expect_err("duplicate key");
    expect_package_error(&error);
    assert!(error.to_string().contains("duplicate key"));
}

fn model_with_direction_mutation(
    mutate: impl FnOnce(&mut mocassin_types::payload::JumpDirectionPayload),
) -> Vec<u8> {
    let raw = fs::read(raw_payload("model-1.bin")).expect("read model payload");
    let mut model = decode_model_payload(&raw, &ReaderLimits::default()).expect("decode fixture");
    mutate(&mut model.transitions.jump_directions[0]);
    rmp_serde::to_vec_named(&model).expect("re-encode model payload")
}

fn model_with_first_fractional(fractional: Option<Vec<f64>>) -> Vec<u8> {
    let raw = fs::read(raw_payload("model-1.bin")).expect("read model payload");
    let mut model = decode_model_payload(&raw, &ReaderLimits::default()).expect("decode fixture");
    model.structure.positions[0].fractional = fractional;
    rmp_serde::to_vec_named(&model).expect("re-encode model payload")
}

fn replace_first_fractional_value(bytes: &[u8], replacement: &[u8]) -> Vec<u8> {
    let key = msgpack::string("fractional");
    let key_start = bytes
        .windows(key.len())
        .position(|window| window == key.as_slice())
        .expect("a serialized fractional key");
    let value_start = key_start + key.len();
    assert_eq!(bytes[value_start], 0x93, "three fractional coordinates");
    let value_len = 1 + 3 * 9;
    assert_eq!(bytes[value_start + 1], 0xcb, "first f64 marker");
    assert_eq!(bytes[value_start + 10], 0xcb, "second f64 marker");
    assert_eq!(bytes[value_start + 19], 0xcb, "third f64 marker");
    let value_end = value_start + value_len;
    let mut patched = Vec::with_capacity(bytes.len() + replacement.len() - value_len);
    patched.extend_from_slice(&bytes[..value_start]);
    patched.extend_from_slice(replacement);
    patched.extend_from_slice(&bytes[value_end..]);
    patched
}

#[test]
fn explicit_nil_fractional_is_accepted_like_absence() {
    let bytes = model_with_first_fractional(Some(vec![0.1, 0.2, 0.3]));
    let patched = replace_first_fractional_value(&bytes, &[0xc0]);
    let decoded = decode_model_payload(&patched, &ReaderLimits::default())
        .expect("explicit nil fractional matches the absent legacy member");
    assert!(decoded.structure.positions[0].fractional.is_none());
}

#[test]
fn declared_present_fractional_arrays_except_three_values_are_rejected_at_scan() {
    for values in [Vec::new(), vec![0.1, 0.2], vec![0.1, 0.2, 0.3, 0.4]] {
        let expected_found = values.len();
        let bytes = model_with_first_fractional(Some(values));
        let error = decode_model_payload(&bytes, &ReaderLimits::default())
            .expect_err("the scan must reject a non-three-value fractional array before decode");
        expect_package_error(&error);
        match error {
            PackageError::Scan { section, detail } => {
                assert_eq!(section, "model");
                assert!(
                    detail.contains("fractional") && detail.contains("must have 3 values"),
                    "{detail}"
                );
                assert!(
                    detail.contains(&format!("found {expected_found}")),
                    "{detail}"
                );
            }
            other => panic!("expected a scan error, found {other:?}"),
        }
    }
}

#[test]
fn an_oversized_fractional_array_is_rejected_by_the_bounded_scan() {
    let bytes = model_with_first_fractional(Some(vec![0.1, 0.2, 0.3]));
    let patched = replace_first_fractional_value(&bytes, &[0xdd, 0x00, 0x10, 0x00, 0x00]);
    let error = decode_model_payload(&patched, &ReaderLimits::default())
        .expect_err("an oversized fractional array must fail the bounded scan");
    expect_package_error(&error);
    match error {
        PackageError::Scan { detail, .. } => {
            assert!(detail.contains("declared length"), "{detail}");
        }
        other => panic!("expected a scan error, found {other:?}"),
    }
}

#[test]
fn a_present_empty_node_displacements_is_rejected_at_scan() {
    let bytes = model_with_direction_mutation(|direction| {
        direction.node_displacements = Some(Vec::new());
    });
    let error = decode_model_payload(&bytes, &ReaderLimits::default())
        .expect_err("the scan must reject a present empty member");
    expect_package_error(&error);
    assert!(error.to_string().contains("node_displacements"), "{error}");
}

#[test]
fn a_node_displacements_length_mismatch_is_rejected_at_scan() {
    let bytes = model_with_direction_mutation(|direction| {
        direction.node_displacements = Some(vec![[0.0; 3]; 2]);
    });
    let error = decode_model_payload(&bytes, &ReaderLimits::default())
        .expect_err("the scan must reject a path-length mismatch");
    expect_package_error(&error);
    assert!(error.to_string().contains("node_displacements"), "{error}");
}

#[test]
fn explicit_nil_node_displacements_is_accepted_like_absence() {
    let bytes = model_with_direction_mutation(|direction| {
        direction.node_displacements = None;
    });
    assert!(
        bytes
            .windows(b"node_displacements".len())
            .any(|window| window == b"node_displacements"),
        "the serialized member must be an explicit nil, not an omitted key"
    );
    let decoded = decode_model_payload(&bytes, &ReaderLimits::default())
        .expect("explicit nil matches the absent legacy member");
    assert!(
        decoded.transitions.jump_directions[0]
            .node_displacements
            .is_none()
    );
}

#[test]
fn a_mobile_tracker_order_with_the_wrong_path_length_is_rejected_at_scan() {
    let raw = fs::read(raw_payload("model-1.bin")).expect("read model payload");
    let mut model = decode_model_payload(&raw, &ReaderLimits::default()).expect("decode fixture");
    model.transitions.jump_rules[0]
        .mobile_tracker_order
        .as_mut()
        .expect("fixture has the additive member")
        .pop();
    let bytes = rmp_serde::to_vec_named(&model).expect("re-encode model payload");
    let error = decode_model_payload(&bytes, &ReaderLimits::default())
        .expect_err("the scan must reject the path-length mismatch");
    expect_package_error(&error);
    assert!(
        error.to_string().contains("mobile_tracker_order"),
        "{error}"
    );
}

#[test]
fn a_missing_required_key_is_rejected() {
    let error = decode_model_payload(&msgpack::map(0), &ReaderLimits::default())
        .expect_err("an empty map has no required keys");
    expect_package_error(&error);
    assert!(error.to_string().contains("required key"));
}

#[test]
fn a_non_map_document_is_rejected() {
    let error = decode_model_payload(&[0x01], &ReaderLimits::default())
        .expect_err("the document is not a map");
    expect_package_error(&error);
    assert!(error.to_string().contains("expected a map"));
}

#[test]
fn trailing_bytes_are_rejected() {
    let mut model = fs::read(raw_payload("model-1.bin")).expect("read model payload");
    model.push(0x00);

    let error = decode_model_payload(&model, &ReaderLimits::default()).expect_err("trailing byte");
    expect_package_error(&error);
    assert!(error.to_string().contains("trailing bytes"));
}

#[test]
fn a_truncated_payload_is_rejected() {
    let model = fs::read(raw_payload("model-1.bin")).expect("read model payload");
    let half = &model[..model.len() / 2];

    let error = decode_model_payload(half, &ReaderLimits::default()).expect_err("truncated input");
    expect_package_error(&error);
}

#[test]
fn a_declared_length_beyond_the_input_is_rejected() {
    let mut bytes = msgpack::map(1);
    bytes.extend(msgpack::string("unknown"));
    bytes.extend(msgpack::array(u32::MAX));

    let error = decode_model_payload(&bytes, &ReaderLimits::default())
        .expect_err("the array declares more values than the input holds");
    expect_package_error(&error);
    assert!(error.to_string().contains("declared length"));
}

#[test]
fn excessive_nesting_is_rejected() {
    let mut bytes = msgpack::map(1);
    bytes.extend(msgpack::string("unknown"));
    bytes.extend(core::iter::repeat_n(0x91, 20));
    bytes.push(0x00);

    let error =
        decode_model_payload(&bytes, &ReaderLimits::default()).expect_err("nesting is too deep");
    expect_package_error(&error);
    assert!(error.to_string().contains("nesting depth"));
}

#[test]
fn the_element_budget_is_enforced() {
    let model = fs::read(raw_payload("model-1.bin")).expect("read model payload");
    let limits = ReaderLimits {
        max_model_elements: 8,
        ..ReaderLimits::default()
    };

    let error = decode_model_payload(&model, &limits).expect_err("budget");
    assert!(matches!(
        error,
        mocassin_msl::PackageError::ElementBudgetExceeded { .. }
    ));
    expect_package_error(&error);
}

#[test]
fn the_depth_limit_is_configurable() {
    let model = fs::read(raw_payload("model-1.bin")).expect("read model payload");
    let limits = ReaderLimits {
        max_messagepack_depth: 2,
        ..ReaderLimits::default()
    };

    let error = decode_model_payload(&model, &limits).expect_err("depth limit");
    expect_package_error(&error);
}

#[test]
fn a_decompression_bomb_is_rejected_before_allocation() {
    let bomb = zstd::bulk::compress(&vec![0_u8; 4 * 1024 * 1024], 19).expect("compress the bomb");
    let limit = 1024;

    let error = decompress_payload("model", &bomb, limit).expect_err("the declared size is huge");
    assert!(matches!(
        error,
        mocassin_msl::PackageError::PayloadTooLarge {
            declared,
            limit: 1024,
            ..
        } if declared == 4 * 1024 * 1024
    ));
    expect_package_error(&error);
}

#[test]
fn a_frame_without_a_content_size_is_streamed_with_a_hard_limit() {
    let payload = vec![0_u8; 100_000];
    let frame = zstd::stream::encode_all(&payload[..], 3).expect("encode a streaming frame");
    assert!(
        zstd::decompressed_size(&frame).is_none(),
        "the streaming encoder omits the content size"
    );

    let error =
        decompress_payload("model", &frame, 10_000).expect_err("the output exceeds the limit");
    assert!(matches!(
        error,
        mocassin_msl::PackageError::PayloadTooLarge { .. }
    ));

    let decoded = decompress_payload("model", &frame, 200_000).expect("the output fits");
    assert_eq!(decoded, payload);
}

#[test]
fn a_truncated_frame_and_an_empty_frame_are_rejected() {
    let raw = fs::read(raw_payload("model-1.bin")).expect("read model payload");
    let frame = zstd::bulk::compress(&raw, 3).expect("compress the model payload");
    let truncated = &frame[..frame.len() - 8];

    let error = decompress_payload("model", truncated, 512 * 1024 * 1024)
        .expect_err("the frame is truncated");
    expect_package_error(&error);
    assert!(error.to_string().contains("invalid model payload frame"));

    let empty = decompress_payload("model", &[], 512 * 1024 * 1024).expect_err("empty payload");
    expect_package_error(&empty);
}

#[test]
fn the_lattice_guard_rejects_an_oversized_supercell() {
    let payload = payloads::lattice(256, 256, 256, &[0x04], &[], true);

    let error = decode_lattice_payload(&payload, &ReaderLimits::default())
        .expect_err("the supercell exceeds max_positions");
    expect_package_error(&error);
    assert!(error.to_string().contains("exceeds the reader limit"));
}

#[test]
fn the_lattice_particle_count_must_match_the_size_product() {
    let payload = payloads::lattice(1, 1, 2, &[0x02], &[0, 1, 2], true);

    let error = decode_lattice_payload(&payload, &ReaderLimits::default())
        .expect_err("three particles cannot fill four sites");
    expect_package_error(&error);
    assert!(error.to_string().contains("expected 4"));
}

#[test]
fn a_lattice_particle_above_a_byte_is_rejected() {
    let mut payload = payloads::lattice(1, 1, 1, &[0x01], &[], false);
    // The particle array is the last map value: replace the empty array with one element holding 256.
    assert_eq!(payload.last(), Some(&0x90), "an empty array is expected");
    payload.pop();
    payload.extend(msgpack::array(1));
    payload.extend(msgpack::uint(256));

    let error = decode_lattice_payload(&payload, &ReaderLimits::default())
        .expect_err("a particle above u8::MAX is rejected");
    expect_package_error(&error);
}

#[test]
fn every_per_field_count_cap_is_enforced() {
    let bytes = fs::read(support::fixture_file(
        "step-13-populated/payloads",
        "model-1.bin",
    ))
    .expect("read the populated model payload");
    let defaults = ReaderLimits::default();
    assert!(
        decode_model_payload(&bytes, &defaults).is_ok(),
        "the fixture is within the documented defaults"
    );

    let cases = [
        (
            "jump rules",
            ReaderLimits {
                max_rules: 3,
                ..defaults
            },
        ),
        (
            "jump directions",
            ReaderLimits {
                max_directions: 3,
                ..defaults
            },
        ),
        (
            "jump collections",
            ReaderLimits {
                max_collections: 1,
                ..defaults
            },
        ),
        (
            "pair tables",
            ReaderLimits {
                max_pair_tables: 3,
                ..defaults
            },
        ),
        (
            "cluster tables",
            ReaderLimits {
                max_cluster_tables: 0,
                ..defaults
            },
        ),
        (
            "pair-link total",
            ReaderLimits {
                max_pair_links: 5,
                ..defaults
            },
        ),
        (
            "pair links per position",
            ReaderLimits {
                max_pair_links_per_position: 1,
                ..defaults
            },
        ),
        (
            "cluster links per position",
            ReaderLimits {
                max_cluster_links_per_position: 0,
                ..defaults
            },
        ),
    ];

    for (field, limits) in cases {
        let error = decode_model_payload(&bytes, &limits)
            .expect_err("the lowered cap must reject the fixture");
        assert!(
            error.to_string().contains(field) && error.to_string().contains("reader limit"),
            "{field}: {error}"
        );
    }

    let raised = ReaderLimits {
        max_rules: 4,
        max_directions: 4,
        max_collections: 2,
        max_pair_tables: 4,
        max_cluster_tables: 1,
        max_pair_links: 6,
        max_pair_links_per_position: 2,
        max_cluster_links_per_position: 1,
        ..defaults
    };
    assert!(
        decode_model_payload(&bytes, &raised).is_ok(),
        "raised limits must accept the same payload"
    );
}
