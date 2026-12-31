// SPDX-License-Identifier: MIT

//! Per-environment derived-state refresh for committed particle changes.
//!
//! Step 14 derives the mobile classification from the active transition rules and assigns a sequential
//! mobile tracker id to every mobile environment. State application keeps the flags in step with the particle
//! (never a full-array scan) and permutes the ids through the rule's compiled `mobile_tracker_order`, the
//! state-flow identity permutation that matches the original movement mapping on canonical forward mechanisms
//! including spectators. Tracker values belong to Step 18; this module only maintains the context's id space
//! and its inverse mapping.

use mocassin_types::JobPackage;

use super::ContextError;
use super::dimensions::{Dimensions, EnvId};
use super::jumps::MAX_PATH_NODES;
use super::lattice::{HAS_MOBILE_TRACKER, LatticeState, MOBILE, NO_MOBILE_TRACKER, STABLE};

/// The fixed path capacity as a `usize` array length.
const MAX_NODES: usize = MAX_PATH_NODES as usize;

/// Refreshes one changed environment's flags from the committed particle.
///
/// The flags follow the Step 14 rules exactly: `STABLE` needs a stable compiled site and a non-void particle,
/// while `MOBILE` follows the original-equivalent `(position, particle)` mobility classification. The tracker id
/// and `HAS_MOBILE_TRACKER` ownership are finalized by the permutation pass and are not rewritten here, so
/// deriving the flags before the permutation cannot preserve a stale id.
pub(crate) fn derive_environment(
    job: &JobPackage,
    dimensions: &Dimensions,
    lattice: &mut LatticeState,
    env: EnvId,
) {
    let particle = lattice.particle(env);
    let position = dimensions.position_of(env);
    let is_void = particle.get() == 0;
    let stable = !is_void && job.model.structure.positions[position as usize].stable;
    let mobile = lattice.is_mobile_particle(position, particle);

    let mut flags = 0_u8;
    if stable {
        flags |= STABLE;
    }
    if mobile {
        flags |= MOBILE | HAS_MOBILE_TRACKER;
    }
    lattice.set_flags(env, flags);
}

/// Validates a rule's mobile tracker identity permutation against its path length.
///
/// An absent member is a legacy package that predates the additive `mobile_tracker_order` field; KMC identity
/// tracking fails closed with an actionable rebuild error instead of guessing a permutation from particle values.
pub(crate) fn require_mobile_tracker_order(
    order: Option<&[u8]>,
    length: usize,
    rule_index: u32,
) -> Result<&[u8], ContextError> {
    let Some(order) = order else {
        return Err(ContextError::InvalidInput {
            what: "mobile tracker order",
            detail: format!(
                "rule {rule_index} has no mobile_tracker_order (the package predates this member; rebuild the package)"
            ),
        });
    };
    if order.len() != length {
        return Err(ContextError::InvalidInput {
            what: "mobile tracker order",
            detail: format!(
                "rule {rule_index} mobile_tracker_order has {} entries but its path has {length} nodes",
                order.len()
            ),
        });
    }
    let mut seen = [false; MAX_NODES];
    for destination in order {
        let index = usize::from(*destination);
        if index >= length {
            return Err(ContextError::InvalidInput {
                what: "mobile tracker order",
                detail: format!(
                    "rule {rule_index} mobile_tracker_order destination {destination} is outside 0..{length}"
                ),
            });
        }
        if seen[index] {
            return Err(ContextError::InvalidInput {
                what: "mobile tracker order",
                detail: format!(
                    "rule {rule_index} mobile_tracker_order is not a permutation of the path nodes"
                ),
            });
        }
        seen[index] = true;
    }
    Ok(order)
}

/// Permutes the mobile tracker ids through the compiled state-flow identity permutation.
///
/// Entry `i` of `order` is the destination path node that receives path node `i`'s pre-state identity. This
/// follows the rule's S0->S2 identity flow (matching the original `TrackerOrderCode` movement on canonical
/// forward mechanisms), including spectators whose particle value is unchanged across the step. A non-void
/// destination keeps the assigned identity even when its `(position, particle)` branch is classified immobile
/// (the original tracker-follows-particle behaviour, reachable with a stable void-donor reverse rule); only a
/// void destination holds no id. `HAS_MOBILE_TRACKER` is written to match live id ownership on every path node.
pub(crate) fn permute_mobile_trackers(
    lattice: &mut LatticeState,
    path: &[EnvId],
    order: &[u8],
    final_particles: &[u8],
) {
    let length = path
        .len()
        .min(order.len())
        .min(final_particles.len())
        .min(MAX_NODES);

    let mut old_ids = [NO_MOBILE_TRACKER; MAX_NODES];
    let mut assigned = [NO_MOBILE_TRACKER; MAX_NODES];
    for node in 0..length {
        old_ids[node] = lattice
            .mobile_tracker_id(path[node])
            .unwrap_or(NO_MOBILE_TRACKER);
    }
    for (source, &destination) in order.iter().enumerate().take(length) {
        let destination = usize::from(destination);
        if destination < length {
            assigned[destination] = old_ids[source];
        }
    }
    for node in 0..length {
        let dest = path[node];
        let id = if final_particles[node] != 0 {
            assigned[node]
        } else {
            NO_MOBILE_TRACKER
        };
        lattice.set_mobile_tracker(dest, id);
        lattice.set_has_mobile_tracker(dest, id != NO_MOBILE_TRACKER);
    }
}

/// Keeps the historical particle-value permutation for MMC exchanges, which have no tracker identity contract.
///
/// MMC states omit `mobileMapping` and mobile tracker values, but the lattice arena still carries the mobile-id
/// field for its structural invariants. KMC state application never calls this fallback; ids are retained only for
/// destinations classified mobile.
pub(crate) fn permute_mobile_trackers_for_exchange(
    lattice: &mut LatticeState,
    path: &[EnvId],
    old: &[u8],
    final_particles: &[u8],
) {
    let length = path
        .len()
        .min(old.len())
        .min(final_particles.len())
        .min(MAX_NODES);

    let mut old_ids = [NO_MOBILE_TRACKER; MAX_NODES];
    let mut assigned = [NO_MOBILE_TRACKER; MAX_NODES];
    let mut changed = [false; MAX_NODES];
    let mut source_used = [false; MAX_NODES];
    let mut destination_filled = [false; MAX_NODES];

    for node in 0..length {
        old_ids[node] = lattice
            .mobile_tracker_id(path[node])
            .unwrap_or(NO_MOBILE_TRACKER);
        assigned[node] = old_ids[node];
        changed[node] = old[node] != final_particles[node];
    }

    for destination in 0..length {
        if !changed[destination] {
            continue;
        }
        let source = (0..length).find(|source| {
            changed[*source]
                && !source_used[*source]
                && old[*source] == final_particles[destination]
        });
        if let Some(source) = source {
            source_used[source] = true;
            destination_filled[destination] = true;
            assigned[destination] = old_ids[source];
        } else {
            assigned[destination] = NO_MOBILE_TRACKER;
        }
    }

    let mut next_source = 0_usize;
    for destination in 0..length {
        if !changed[destination] || destination_filled[destination] {
            continue;
        }
        while next_source < length && (!changed[next_source] || source_used[next_source]) {
            next_source += 1;
        }
        if next_source < length {
            source_used[next_source] = true;
            assigned[destination] = old_ids[next_source];
            next_source += 1;
        }
    }

    for node in 0..length {
        let dest = path[node];
        let id = if final_particles[node] != 0 {
            assigned[node]
        } else {
            NO_MOBILE_TRACKER
        };
        lattice.set_mobile_tracker(dest, id);
        lattice.set_has_mobile_tracker(dest, id != NO_MOBILE_TRACKER);
    }
}

/// Rebuilds the identity inverse after tracker ids have followed particle movement.
pub(crate) fn rebuild_mobile_positions(
    positions: &mut [u32],
    lattice: &LatticeState,
    path: &[EnvId],
) {
    for &environment in path {
        if let Some(id) = lattice.mobile_tracker_id(environment) {
            positions[id as usize] = environment.get();
        }
    }
}
