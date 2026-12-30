// SPDX-License-Identifier: MIT

//! The compiled transition section of the model payload.

use serde::{Deserialize, Serialize};

/// The compiled transitions.
///
/// `jump_count` is in `[position][particle]` order and `jump_mapping` is the flat concatenation in
/// `[position][particle][relative]` order.
#[derive(Debug, Clone, PartialEq, Deserialize, Serialize)]
#[serde(rename_all = "snake_case")]
pub struct TransitionPayload {
    /// The compiled jump collections in dense index order.
    pub jump_collections: Vec<JumpCollectionPayload>,
    /// The compiled direction representatives in dense index order.
    pub jump_directions: Vec<JumpDirectionPayload>,
    /// The compiled rules in dense rule order.
    pub jump_rules: Vec<JumpRulePayload>,
    /// The selectable direction count per `(position, particle)`.
    pub jump_count: Vec<u32>,
    /// The selectable direction indices in relative-slot order.
    pub jump_mapping: Vec<u32>,
    /// The dense `[position][particle] → tracker offset` array with `-1` for "none".
    pub static_tracker_mapping: Vec<i32>,
    /// The dense `[collection][particle] → tracker index` array with `-1` for "none".
    pub global_tracker_mapping: Vec<i32>,
}

/// One compiled jump collection.
#[derive(Debug, Clone, PartialEq, Deserialize, Serialize)]
#[serde(rename_all = "snake_case")]
pub struct JumpCollectionPayload {
    /// The simulation kind that owns the collection (`"kmc"` or `"mmc"`).
    pub kind: String,
    /// The authored transition identifier.
    pub transition_id: String,
    /// The compiled mobile-particle mask.
    pub mobile_particle_mask: u64,
    /// The collection rule indices.
    pub rule_ids: Vec<u32>,
    /// The collection direction indices.
    pub direction_ids: Vec<u32>,
}

/// One compiled jump-direction representative.
#[derive(Debug, Clone, PartialEq, Deserialize, Serialize)]
#[serde(rename_all = "snake_case")]
pub struct JumpDirectionPayload {
    /// The stable compiled direction identity.
    pub object_id: String,
    /// The representative start canonical P1 index.
    pub position_id: u32,
    /// The owning collection index.
    pub collection_id: u32,
    /// The per-node relative encodings `[cellA, cellB, cellC, P]`; node zero is the start.
    pub path: Vec<[i32; 4]>,
    /// The per-node fractional tracking movement geometry. Entry `i` is the displacement of the particle
    /// occupying path node `i`; electric-field evaluation uses `node_displacements` instead.
    pub movement: Vec<[f64; 3]>,
    /// The Cartesian net path vector in ångström.
    pub path_vector: [f64; 3],
    /// The magnitude of `path_vector` in ångström.
    pub length: f64,
    /// Whether the direction is an automatically generated inverse.
    pub is_inverse: bool,
    /// Optional additive per-node fractional P1 coordinate displacement from the start node (`x_i - x_0`).
    ///
    /// New packages always emit it with length equal to `path`; legacy packages omit it (or write `nil`) and
    /// nonzero-field evaluation fails closed until rebuilt. A present empty or wrong-length array is rejected.
    #[serde(default)]
    pub node_displacements: Option<Vec<[f64; 3]>>,
}

/// One compiled jump rule.
#[derive(Debug, Clone, PartialEq, Deserialize, Serialize)]
#[serde(rename_all = "snake_case")]
pub struct JumpRulePayload {
    /// The dense persisted rule index.
    pub rule_id: u32,
    /// The owning collection index.
    pub collection_id: u32,
    /// The state-0 code, six bits per path node.
    pub state0: u64,
    /// The state-1 code; zero and ignored for MMC.
    pub state1: u64,
    /// The state-2 code.
    pub state2: u64,
    /// The absolute applied attempt frequency in hertz.
    pub frequency_hz: f64,
    /// The optional static S2 correction; `None` in v1.
    pub static_correction: Option<[f64; 3]>,
    /// One entry per path node: the global tracker index, or `0xFF` for a non-mobile node.
    pub tracker_order: Vec<u8>,
    /// The optional per-node mobile-tracker identity permutation derived from the rule's actual `S0 -> S2`
    /// endpoint state flow, including explicit reverse orientation.
    ///
    /// Entry `i` is the destination path node for the pre-state mobile identity at node `i`. An absent member
    /// marks a package written before this additive field; it remains readable but KMC tracking fails closed
    /// with an actionable rebuild error rather than guessing a permutation.
    #[serde(default)]
    pub mobile_tracker_order: Option<Vec<u8>>,
}
