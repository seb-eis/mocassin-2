// SPDX-License-Identifier: MIT

//! The active-MMC `(collection, StateCode0) -> rule` index and the two-site contract validation.

use mocassin_types::{JumpCollectionId, ParameterizedModel, RuleId, SimulationKind, StateCode};

use crate::context::{ContextError, SimulationContext};

/// The two six-bit nodes of an MMC rule.
const MMC_NODES: usize = 2;

#[derive(Clone, Copy, Debug)]
struct RuleEntry {
    collection: u32,
    state0: u64,
    rule: u32,
}

/// The sorted rule index of one MMC job.
#[derive(Clone, Debug)]
pub(crate) struct MmcRuleIndex {
    entries: Vec<RuleEntry>,
}

impl MmcRuleIndex {
    /// Builds the index and validates the active MMC directions and rules.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a dense-id or collection mismatch, a non-MMC active collection, a direction that is
    /// not exactly two nodes, a rule with `state1 != 0`, a rule whose state codes exceed two nodes or carry a
    /// particle outside the particle table, or a rule whose `state2` is not the swap of `state0`.
    pub(crate) fn build(
        ctx: &SimulationContext,
        model: &ParameterizedModel,
    ) -> Result<Self, ContextError> {
        let simulation = model
            .simulations
            .get(ctx.job.settings.simulation_index as usize)
            .ok_or_else(|| ContextError::InvalidInput {
                what: "MMC simulation",
                detail: format!(
                    "the job names simulation {} but the model has {}",
                    ctx.job.settings.simulation_index,
                    model.simulations.len()
                ),
            })?;
        if simulation.kind != SimulationKind::Mmc {
            return Err(ContextError::InvalidInput {
                what: "MMC simulation",
                detail: "the selected simulation is not MMC".to_owned(),
            });
        }

        let mut active = vec![false; model.transitions.collections.len()];
        for collection_id in &simulation.jump_collection_ids {
            let index = *collection_id as usize;
            let collection = model.transitions.collections.get(index).ok_or_else(|| {
                ContextError::InvalidInput {
                    what: "MMC collection",
                    detail: format!(
                        "the simulation names collection {collection_id}, which does not exist"
                    ),
                }
            })?;
            if collection.kind != SimulationKind::Mmc {
                return Err(ContextError::InvalidInput {
                    what: "MMC collection",
                    detail: format!("active collection {collection_id} is not MMC"),
                });
            }
            active[index] = true;
        }

        for (index, direction) in model.transitions.directions.iter().enumerate() {
            if !ctx.direction_is_active(index as u32) {
                continue;
            }
            let collection = model
                .transitions
                .collections
                .get(direction.collection_id.get() as usize)
                .ok_or_else(|| ContextError::InvalidInput {
                    what: "MMC direction collection",
                    detail: format!("direction {index} names a missing collection"),
                })?;
            if collection.kind != SimulationKind::Mmc {
                return Err(ContextError::InvalidInput {
                    what: "MMC direction collection",
                    detail: format!("direction {index} is in a non-MMC collection"),
                });
            }
            validate_direction(ctx, index, direction)?;
        }

        let particles = ctx.dimensions.pc() as usize;
        let mut entries = Vec::new();
        for (index, rule) in model.transitions.rules.iter().enumerate() {
            if rule.rule_id.get() as usize != index {
                return Err(ContextError::InvalidInput {
                    what: "MMC rule id",
                    detail: format!("rule {index} stores id {}", rule.rule_id.get()),
                });
            }
            let collection_index = rule.collection_id.get() as usize;
            let collection = model
                .transitions
                .collections
                .get(collection_index)
                .ok_or_else(|| ContextError::InvalidInput {
                    what: "MMC rule collection",
                    detail: format!("rule {index} names a missing collection"),
                })?;
            if !active.get(collection_index).copied().unwrap_or(false) {
                continue;
            }
            if collection.kind != SimulationKind::Mmc {
                return Err(ContextError::InvalidInput {
                    what: "MMC rule collection",
                    detail: format!("active rule {index} is in a non-MMC collection"),
                });
            }
            validate_rule(index, rule, particles)?;
            entries.push(RuleEntry {
                collection: rule.collection_id.get(),
                state0: rule.state0.get(),
                rule: index as u32,
            });
        }

        entries.sort_unstable_by_key(|entry| (entry.collection, entry.state0, entry.rule));
        entries.dedup_by_key(|entry| (entry.collection, entry.state0));

        Ok(Self { entries })
    }

    /// Looks up the rule for one collection and packed two-site start state.
    #[must_use]
    pub(crate) fn lookup(&self, collection: JumpCollectionId, state0: StateCode) -> Option<RuleId> {
        let key = (collection.get(), state0.get());
        self.entries
            .binary_search_by(|entry| (entry.collection, entry.state0).cmp(&key))
            .ok()
            .map(|index| RuleId::new(self.entries[index].rule))
    }
}

fn validate_direction(
    ctx: &SimulationContext,
    index: usize,
    direction: &mocassin_types::JumpDirection,
) -> Result<(), ContextError> {
    if direction.path.len() != MMC_NODES {
        return Err(ContextError::InvalidInput {
            what: "MMC direction path",
            detail: format!(
                "active direction {index} has {} path nodes; MMC requires exactly {MMC_NODES}",
                direction.path.len()
            ),
        });
    }
    let target = direction.path[1][3];
    if target < 0 || target as u32 >= ctx.dimensions.p() {
        return Err(ContextError::InvalidInput {
            what: "MMC target position",
            detail: format!(
                "active direction {index} targets P1 position {target} outside 0..{}",
                ctx.dimensions.p()
            ),
        });
    }
    Ok(())
}

fn validate_rule(
    index: usize,
    rule: &mocassin_types::JumpRule,
    particles: usize,
) -> Result<(), ContextError> {
    if rule.state1.get() != 0 {
        return Err(ContextError::InvalidInput {
            what: "MMC rule state1",
            detail: format!("MMC rule {index} has a nonzero state1; MMC requires zero"),
        });
    }
    if !rule.state0.has_clear_bits_above(MMC_NODES) || !rule.state2.has_clear_bits_above(MMC_NODES)
    {
        return Err(ContextError::InvalidInput {
            what: "MMC rule state",
            detail: format!("MMC rule {index} sets bits above its two nodes"),
        });
    }
    for node in 0..MMC_NODES {
        for particle in [rule.state0.node(node), rule.state2.node(node)] {
            if usize::from(particle) >= particles {
                return Err(ContextError::InvalidInput {
                    what: "MMC rule particle",
                    detail: format!(
                        "MMC rule {index} node {node} names particle {particle}, but the table has {particles}"
                    ),
                });
            }
        }
    }
    if rule.state2.node(0) != rule.state0.node(1) || rule.state2.node(1) != rule.state0.node(0) {
        return Err(ContextError::InvalidInput {
            what: "MMC rule state2",
            detail: format!("MMC rule {index} is not a two-site swap"),
        });
    }
    Ok(())
}
