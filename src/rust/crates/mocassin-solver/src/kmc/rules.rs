// SPDX-License-Identifier: MIT

//! The per-collection `StateCode0 -> rule` index and the precomputed frequency factors.
//!
//! The index is a sorted flat table keyed by `(collection, state0)`. Lookup is `O(log R)`. The compiler is
//! expected to reject an ambiguous `state0` in newly written packages. Two checked-in Step 13 fixtures still
//! carry shadowed duplicate rules (identical `state0`, different charge vectors); the original engine performs a
//! linear search and takes the first matching rule, so this index keeps the lowest rule id for a duplicate key
//! instead of failing. That keeps the real-package slice-1 acceptance runnable without changing the selection
//! result for correctly compiled packages.

use mocassin_types::{JumpCollectionId, ParameterizedModel, RuleId, SimulationKind, StateCode};

use crate::context::derivation::require_mobile_tracker_order;
use crate::context::{ContextError, SimulationContext};
use crate::energy::MAX_PATH_NODES;

use super::error::KmcError;

/// The no-global-tracker sentinel of a rule's `tracker_order`.
const NO_GLOBAL_TRACKER: u8 = 0xFF;

#[derive(Clone, Copy, Debug)]
struct RuleEntry {
    collection: u32,
    state0: u64,
    rule: u32,
}

/// The precomputed rule index and frequency factors of one KMC job.
#[derive(Clone, Debug)]
pub(crate) struct RuleIndex {
    entries: Vec<RuleEntry>,
    frequency_factors: Vec<f64>,
}

impl RuleIndex {
    /// Builds the KMC rule index and validates the per-rule tracker order.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a dense rule-id/collection mismatch, a tracker-order length/range mismatch, or a
    /// non-finite/negative frequency factor.
    pub(crate) fn build(
        ctx: &SimulationContext,
        model: &ParameterizedModel,
    ) -> Result<Self, ContextError> {
        let nu_max = ctx.normalization.nu_max;
        let global_trackers =
            usize::try_from(ctx.trackers.global_tracker_count).unwrap_or(usize::MAX);
        let mut factors = vec![0.0_f64; model.transitions.rules.len()];
        let mut entries = Vec::new();

        for (index, rule) in model.transitions.rules.iter().enumerate() {
            if rule.rule_id.get() as usize != index {
                return Err(ContextError::InvalidInput {
                    what: "rule id",
                    detail: format!("rule {index} stores id {}", rule.rule_id.get()),
                });
            }
            let collection = model
                .transitions
                .collections
                .get(rule.collection_id.get() as usize)
                .ok_or_else(|| ContextError::InvalidInput {
                    what: "rule collection",
                    detail: format!(
                        "rule {index} names collection {} which does not exist",
                        rule.collection_id.get()
                    ),
                })?;

            validate_tracker_order(
                model,
                collection,
                index,
                rule.tracker_order.as_slice(),
                global_trackers,
            )?;
            if collection.kind == SimulationKind::Kmc {
                let path_length = collection
                    .direction_ids
                    .iter()
                    .find_map(|direction| {
                        model
                            .transitions
                            .directions
                            .get(direction.get() as usize)
                            .map(|direction| direction.path.len())
                    })
                    .unwrap_or(0);
                require_mobile_tracker_order(
                    rule.mobile_tracker_order.as_deref(),
                    path_length,
                    index as u32,
                )?;
            }

            let factor = rule.frequency_hz / nu_max;
            if !factor.is_finite() || factor < 0.0 {
                return Err(ContextError::InvalidInput {
                    what: "frequency factor",
                    detail: format!(
                        "rule {index} has frequency {} above the normalization denominator {nu_max}",
                        rule.frequency_hz
                    ),
                });
            }
            factors[index] = factor;

            if collection.kind == SimulationKind::Kmc {
                entries.push(RuleEntry {
                    collection: rule.collection_id.get(),
                    state0: rule.state0.get(),
                    rule: index as u32,
                });
            }
        }

        entries.sort_unstable_by_key(|entry| (entry.collection, entry.state0, entry.rule));
        // Keep the lowest rule id for a duplicate key, matching the original linear search. The compiler's
        // `CMP004` prevents ambiguity in newly written packages; the Step 13 fixtures predate that check.
        entries.dedup_by_key(|entry| (entry.collection, entry.state0));

        Ok(Self {
            entries,
            frequency_factors: factors,
        })
    }

    /// Looks up the rule for one collection and packed start state.
    #[must_use]
    pub(crate) fn lookup(&self, collection: JumpCollectionId, state0: StateCode) -> Option<RuleId> {
        let key = (collection.get(), state0.get());
        self.entries
            .binary_search_by(|entry| (entry.collection, entry.state0).cmp(&key))
            .ok()
            .map(|index| RuleId::new(self.entries[index].rule))
    }

    /// Returns the precomputed `rule.frequency_hz / nu_max` factor.
    pub(crate) fn frequency_factor(&self, rule: RuleId) -> Result<f64, KmcError> {
        self.frequency_factors
            .get(rule.get() as usize)
            .copied()
            .ok_or(KmcError::Invariant {
                what: "rule frequency factor",
            })
    }
}

fn validate_tracker_order(
    model: &ParameterizedModel,
    collection: &mocassin_types::JumpCollection,
    rule_index: usize,
    tracker_order: &[u8],
    global_trackers: usize,
) -> Result<(), ContextError> {
    if tracker_order.is_empty() || tracker_order.len() > MAX_PATH_NODES {
        return Err(ContextError::InvalidInput {
            what: "tracker order length",
            detail: format!(
                "rule {rule_index} has {} tracker entries; the supported range is 1..={MAX_PATH_NODES}",
                tracker_order.len()
            ),
        });
    }
    for direction_id in &collection.direction_ids {
        let direction = model
            .transitions
            .directions
            .get(direction_id.get() as usize)
            .ok_or_else(|| ContextError::InvalidInput {
                what: "rule direction",
                detail: format!("direction {direction_id} does not exist"),
            })?;
        if direction.path.len() != tracker_order.len() {
            return Err(ContextError::InvalidInput {
                what: "tracker order length",
                detail: format!(
                    "rule {rule_index} has {} tracker entries but direction {direction_id} has {} path nodes",
                    tracker_order.len(),
                    direction.path.len()
                ),
            });
        }
    }
    for (node, value) in tracker_order.iter().copied().enumerate() {
        if value != NO_GLOBAL_TRACKER && usize::from(value) >= global_trackers {
            return Err(ContextError::InvalidInput {
                what: "tracker order index",
                detail: format!(
                    "rule {rule_index} node {node} names global tracker {value} but the model has {global_trackers}"
                ),
            });
        }
    }
    Ok(())
}
