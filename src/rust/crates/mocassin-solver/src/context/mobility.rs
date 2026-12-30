// SPDX-License-Identifier: MIT

//! The original-equivalent mobility classification of the active simulation.
//!
//! The original model builder derived a per-`(position, particle)` mobility type from the active
//! simulation's local jump models: `KineticLocalJumpModel.GetMobilityType` for KMC and
//! `MetropolisLocalJumpModel.GetMobilityType` for MMC. `LatticeDbEntityBuilder.CountNumberOfMobiles`
//! counted only `Mobile` and `Selectable` environments, and `CopyDefaultMobileTrackersToMainState`
//! assigned mobile tracker ids to those environments only. The clean-break `.msl` payload does not
//! persist that classification, so it is derived here from the active collections' directions, rules,
//! path positions, and state codes. The rule reproduces the original branches:
//!
//! - KMC: a path node whose `state0`/`state2` are void and whose `state1` is a particle makes that
//!   particle mobile at the node position; a path node whose `state0` is non-void and whose `state1`
//!   is void makes every non-void particle mobile at the node position. `jump_mapping` supplies every
//!   symmetry/translation-equivalent start position of an active direction, and the optional additive
//!   `fractional` P1 coordinates reconstruct translated non-start nodes. A legacy package that needs
//!   translated positions for classification but lacks the required geometry fails closed with an
//!   actionable rebuild error instead of silently omitting those positions.
//! - MMC: a rule node-0 particle that changes in `state2` is mobile at every active direction start
//!   position; an unchanged node-1 particle is mobile at the active direction end positions.
//!
//! A position/particle pair absent from the active transitions is immobile. The mask stores the mobile
//! particles of each P1 position; `Mobile` and `Selectable` both count as mobile because goals,
//! mobile trackers, and MMC targets count `Mobile` + `Selectable`, while the KMC selection pools keep
//! their separate active-direction count and selection mask.

use mocassin_types::{JobPackage, SimulationKind};

use super::dimensions::Dimensions;
use super::error::ContextError;

/// Mobile particle mask for every canonical P1 position.
pub(crate) type MobilityMasks = Vec<u64>;

/// Returns the mobile masks for the job's active simulation.
///
/// # Errors
///
/// Returns exit-12 input errors for a missing simulation/collection/rule/direction reference, a bad
/// path position, or a legacy package whose cross-bucket classification needs absent `fractional`/
/// `node_displacements` geometry; cancellation is handled by the caller.
pub(crate) fn masks_for_job(job: &JobPackage) -> Result<MobilityMasks, ContextError> {
    let positions = job.model.counts.position_count;
    let particles = job.model.counts.particle_count;
    if job.model.structure.positions.len() != positions as usize {
        return Err(ContextError::InvalidInput {
            what: "position count",
            detail: format!(
                "the model counts declare {positions} positions but the structure has {}",
                job.model.structure.positions.len()
            ),
        });
    }
    build_masks(job, positions, particles)
}

/// Builds the position masks from the active simulation and model.
pub(crate) fn build_masks(
    job: &JobPackage,
    positions: u32,
    particles: u32,
) -> Result<MobilityMasks, ContextError> {
    let position_count = positions as usize;
    let particle_count = particles as usize;
    let words = position_count.div_ceil(64).max(1);
    let transitions = &job.model.transitions;
    let simulation = job
        .model
        .simulations
        .get(job.settings.simulation_index as usize)
        .ok_or(ContextError::InvalidInput {
            what: "simulation index",
            detail: format!(
                "job declares simulation {} but the model has {}",
                job.settings.simulation_index,
                job.model.simulations.len()
            ),
        })?;

    let mut active_collection = vec![false; transitions.collections.len()];
    for collection_id in &simulation.jump_collection_ids {
        let index = *collection_id as usize;
        if index >= transitions.collections.len() {
            return Err(ContextError::InvalidInput {
                what: "simulation collection",
                detail: format!(
                    "collection {collection_id} is outside the {} compiled collections",
                    transitions.collections.len()
                ),
            });
        }
        active_collection[index] = true;
    }

    // Collect the expanded start positions of active directions from the payload's jump table. The
    // payload table is a union over collections; only entries whose direction belongs to an active
    // collection contribute.
    let mut start_bits: Vec<Option<Vec<u64>>> = vec![None; transitions.collections.len()];
    for (index, active) in active_collection.iter().copied().enumerate() {
        if active {
            start_bits[index] = Some(vec![0_u64; words]);
        }
    }
    let mut cross_pairs: Vec<(u32, u32)> = Vec::new();
    let keys = position_count * particle_count;
    if transitions.jump_count.len() < keys
        || transitions.jump_offsets.len() != transitions.jump_count.len() + 1
    {
        return Err(ContextError::InvalidInput {
            what: "jump count table",
            detail: "the jump count/offset lengths are inconsistent".to_owned(),
        });
    }
    for key in 0..keys {
        let position = (key / particle_count) as u32;
        let count = transitions.jump_count[key] as usize;
        let offset = transitions.jump_offsets[key] as usize;
        let end = offset
            .checked_add(count)
            .ok_or(ContextError::InvalidInput {
                what: "jump mapping",
                detail: "the mapping range overflows".to_owned(),
            })?;
        let mapping =
            transitions
                .jump_mapping
                .get(offset..end)
                .ok_or(ContextError::InvalidInput {
                    what: "jump mapping",
                    detail: "the mapping range is outside the table".to_owned(),
                })?;
        for &direction_index in mapping {
            let direction = transitions.directions.get(direction_index as usize).ok_or(
                ContextError::InvalidInput {
                    what: "jump mapping",
                    detail: format!("direction {direction_index} is outside the model"),
                },
            )?;
            let collection_index = direction.collection_id.get() as usize;
            let Some(active) = active_collection.get(collection_index).copied() else {
                return Err(ContextError::InvalidInput {
                    what: "jump direction collection",
                    detail: format!("direction {direction_index} names a missing collection"),
                });
            };
            if !active {
                continue;
            }
            if let Some(bits) = &mut start_bits[collection_index] {
                set_bit(bits, position);
            }
            let representative = direction
                .path
                .first()
                .and_then(|node| u32::try_from(node[3]).ok());
            if representative != Some(position) {
                cross_pairs.push((direction_index, position));
            }
        }
    }
    cross_pairs.sort_unstable();
    cross_pairs.dedup();

    let all_particles = if particle_count >= 64 {
        !1
    } else {
        ((1_u64 << particle_count) - 1) & !1
    };
    let mut masks = vec![0_u64; position_count];

    for (collection_index, collection) in transitions.collections.iter().enumerate() {
        if !active_collection[collection_index] {
            continue;
        }
        let starts = start_bits[collection_index]
            .as_ref()
            .expect("active collections have start bits");
        let mut directions = Vec::with_capacity(collection.direction_ids.len());
        for direction_id in &collection.direction_ids {
            let index = direction_id.get() as usize;
            let direction =
                transitions
                    .directions
                    .get(index)
                    .ok_or(ContextError::InvalidInput {
                        what: "collection direction",
                        detail: format!("direction {index} is outside the model"),
                    })?;
            if direction.collection_id.get() as usize != collection_index {
                return Err(ContextError::InvalidInput {
                    what: "collection direction",
                    detail: format!(
                        "direction {index} belongs to collection {} but is listed in collection {collection_index}",
                        direction.collection_id.get()
                    ),
                });
            }
            directions.push(index as u32);
        }
        let mut rules = Vec::with_capacity(collection.rule_ids.len());
        for rule_id in &collection.rule_ids {
            let index = rule_id.get() as usize;
            if transitions.rules.get(index).is_none() {
                return Err(ContextError::InvalidInput {
                    what: "collection rule",
                    detail: format!("rule {index} is outside the model"),
                });
            }
            rules.push(index);
        }
        if directions.is_empty() || rules.is_empty() {
            continue;
        }

        // Representative start positions are valid even if a synthetic payload's jump table omits them.
        let mut starts_owned = starts.clone();
        for &direction_index in &directions {
            let direction = &transitions.directions[direction_index as usize];
            let start =
                path_position(direction.path.first(), position_count, "jump path position")?;
            set_bit(&mut starts_owned, start);
        }

        if job.kind == SimulationKind::Kmc {
            let max_nodes = directions
                .iter()
                .map(|&index| transitions.directions[index as usize].path.len())
                .max()
                .unwrap_or(0)
                .min(mocassin_types::StateCode::MAX_NODES);
            let mut node_used = vec![false; max_nodes];
            for &rule_index in &rules {
                let rule = &transitions.rules[rule_index];
                for (node, used) in node_used.iter_mut().enumerate().skip(1) {
                    let state0 = rule.state0.node(node);
                    let state1 = rule.state1.node(node);
                    let state2 = rule.state2.node(node);
                    *used |=
                        (state0 == 0 && state2 == 0 && state1 != 0) || (state0 != 0 && state1 == 0);
                }
            }
            let mut node_bits: Vec<Vec<u64>> = vec![vec![0_u64; words]; max_nodes];
            if max_nodes > 0 {
                node_bits[0] = starts_owned.clone();
            }
            for &direction_index in &directions {
                let direction = &transitions.directions[direction_index as usize];
                let representative_start =
                    path_position(direction.path.first(), position_count, "jump path position")?;
                let node_count = direction.path.len();
                let mut cross = cross_pairs_for(&cross_pairs, direction_index);
                cross.retain(|position| *position != representative_start);
                for node in 1..node_count.min(node_bits.len()) {
                    let position = path_position(
                        direction.path.get(node),
                        position_count,
                        "jump path position",
                    )?;
                    set_bit(&mut node_bits[node], position);
                    if cross.is_empty() || !node_used.get(node).copied().unwrap_or(false) {
                        continue;
                    }
                    let displacement =
                        direction
                            .node_displacements
                            .get(node)
                            .copied()
                            .ok_or_else(|| {
                                missing_translation_geometry(
                                    direction_index,
                                    node,
                                    cross[0],
                                    "direction.node_displacements is absent",
                                )
                            })?;
                    for &start in &cross {
                        let translated =
                            translated_position(job, start, displacement).map_err(|reason| {
                                missing_translation_geometry(direction_index, node, start, &reason)
                            })?;
                        set_bit(&mut node_bits[node], translated);
                    }
                }
            }
            for &rule_index in &rules {
                let rule = &transitions.rules[rule_index];
                for (node, bits) in node_bits.iter().enumerate() {
                    let state0 = rule.state0.node(node);
                    let state1 = rule.state1.node(node);
                    let state2 = rule.state2.node(node);
                    if state0 == 0 && state2 == 0 && state1 != 0 {
                        let bit = particle_bit(state1, particles)?;
                        apply_mask(&mut masks, bits, bit);
                    } else if state0 != 0 && state1 == 0 {
                        apply_mask(&mut masks, bits, all_particles);
                    }
                }
            }
        } else {
            let end_used = rules.iter().any(|&rule_index| {
                let rule = &transitions.rules[rule_index];
                let p1 = rule.state0.node(1);
                let p2_node1 = rule.state2.node(1);
                p1 != 0 && p1 == p2_node1
            });
            let mut end_bits = vec![0_u64; words];
            for &direction_index in &directions {
                let direction = &transitions.directions[direction_index as usize];
                if direction.path.len() < 2 {
                    continue;
                }
                let representative_start =
                    path_position(direction.path.first(), position_count, "jump path position")?;
                let end =
                    path_position(direction.path.get(1), position_count, "jump path position")?;
                set_bit(&mut end_bits, end);
                let mut cross = cross_pairs_for(&cross_pairs, direction_index);
                cross.retain(|position| *position != representative_start);
                if cross.is_empty() || !end_used {
                    continue;
                }
                let displacement =
                    direction
                        .node_displacements
                        .get(1)
                        .copied()
                        .ok_or_else(|| {
                            missing_translation_geometry(
                                direction_index,
                                1,
                                cross[0],
                                "direction.node_displacements is absent",
                            )
                        })?;
                for &start in &cross {
                    let translated =
                        translated_position(job, start, displacement).map_err(|reason| {
                            missing_translation_geometry(direction_index, 1, start, &reason)
                        })?;
                    set_bit(&mut end_bits, translated);
                }
            }
            for &rule_index in &rules {
                let rule = &transitions.rules[rule_index];
                let state0 = rule.state0;
                let state2 = rule.state2;
                let p0 = state0.node(0);
                let p2 = state2.node(0);
                if p0 != 0 && p0 != p2 {
                    let bit = particle_bit(p0, particles)?;
                    apply_mask(&mut masks, &starts_owned, bit);
                }
                let p1 = state0.node(1);
                let p2_node1 = state2.node(1);
                if p1 != 0 && p1 == p2_node1 {
                    let bit = particle_bit(p1, particles)?;
                    apply_mask(&mut masks, &end_bits, bit);
                }
            }
        }
    }
    Ok(masks)
}

/// Computes the mobile environment count for one particle array in ascending environment order.
pub(crate) fn mobile_count(
    masks: &[u64],
    dimensions: &Dimensions,
    particles: &[mocassin_types::ParticleId],
) -> u32 {
    let position_count = dimensions.p() as usize;
    let mut count = 0_u32;
    for (environment, particle) in particles.iter().enumerate() {
        let position = environment % position_count;
        let particle_id = particle.get();
        if particle_id != 0
            && usize::from(particle_id) < 64
            && masks
                .get(position)
                .is_some_and(|mask| mask & (1_u64 << particle_id) != 0)
        {
            count = count.saturating_add(1);
        }
    }
    count
}

/// Returns the ascending environments that carry a mobile particle.
pub(crate) fn mobile_environments(
    masks: &[u64],
    dimensions: &Dimensions,
    particles: &[mocassin_types::ParticleId],
) -> Vec<u32> {
    let position_count = dimensions.p() as usize;
    particles
        .iter()
        .enumerate()
        .filter_map(|(environment, particle)| {
            let position = environment % position_count;
            let particle_id = particle.get();
            let mobile = particle_id != 0
                && usize::from(particle_id) < 64
                && masks
                    .get(position)
                    .is_some_and(|mask| mask & (1_u64 << particle_id) != 0);
            mobile.then_some(environment as u32)
        })
        .collect()
}

fn cross_pairs_for(pairs: &[(u32, u32)], direction: u32) -> Vec<u32> {
    let start = pairs.partition_point(|pair| pair.0 < direction);
    let end = pairs.partition_point(|pair| pair.0 <= direction);
    let mut unique = Vec::with_capacity(end - start);
    for &(_, position) in &pairs[start..end] {
        if unique.last().copied() != Some(position) {
            unique.push(position);
        }
    }
    unique
}

fn path_position(
    node: Option<&[i32; 4]>,
    positions: usize,
    what: &'static str,
) -> Result<u32, ContextError> {
    let node = node.ok_or(ContextError::InvalidInput {
        what,
        detail: "a jump path has no node".to_owned(),
    })?;
    let position = node[3];
    if position < 0 || position as usize >= positions {
        return Err(ContextError::InvalidInput {
            what,
            detail: format!("path position {position} is outside 0..{positions}"),
        });
    }
    Ok(position as u32)
}

fn particle_bit(particle: u8, particles: u32) -> Result<u64, ContextError> {
    if particle == 0 || u32::from(particle) >= particles || particles > 64 {
        return Err(ContextError::InvalidInput {
            what: "mobile particle",
            detail: format!("particle {particle} is outside the particle table"),
        });
    }
    Ok(1_u64 << particle)
}

fn missing_translation_geometry(
    direction: u32,
    node: usize,
    start: u32,
    reason: &str,
) -> ContextError {
    ContextError::InvalidInput {
        what: "mobility classification",
        detail: format!(
            "direction {direction} maps translation-equivalent start P{start} and needs translated path node {node}, but {reason}; rebuild the package with the current writer (mobility classification requires direction.node_displacements and structure.positions[].fractional)"
        ),
    }
}

fn translated_position(
    job: &JobPackage,
    start: u32,
    displacement: [f64; 3],
) -> Result<u32, String> {
    let start_fractional = job
        .model
        .structure
        .positions
        .get(start as usize)
        .ok_or_else(|| format!("start P{start} is outside the structure"))?
        .fractional
        .ok_or_else(|| "structure.positions[].fractional is absent".to_owned())?;
    let mut target = [0.0_f64; 3];
    for axis in 0..3 {
        let value = start_fractional[axis] + displacement[axis];
        if !value.is_finite() {
            return Err("the translated P1 coordinate is not finite".to_owned());
        }
        let mut wrapped = value.rem_euclid(1.0);
        if (wrapped - 1.0).abs() <= 1e-9 || wrapped.abs() <= 1e-9 {
            wrapped = 0.0;
        }
        target[axis] = wrapped;
    }
    let mut found = None;
    for (index, position) in job.model.structure.positions.iter().enumerate() {
        let fractional = position
            .fractional
            .ok_or_else(|| "structure.positions[].fractional is incomplete".to_owned())?;
        if fractional_close(fractional, target) {
            if found.is_some() {
                return Err("the translated P1 coordinate matches multiple positions".to_owned());
            }
            found = Some(index as u32);
        }
    }
    found.ok_or_else(|| "no P1 position matches the translated coordinate".to_owned())
}

fn fractional_close(left: [f64; 3], right: [f64; 3]) -> bool {
    left.iter().zip(right).all(|(left, right)| {
        let diff = (left - right).abs();
        diff.min((1.0 - diff).abs()) <= 1e-6
    })
}

fn set_bit(bits: &mut [u64], position: u32) {
    let index = position as usize;
    bits[index / 64] |= 1_u64 << (index % 64);
}

fn apply_mask(masks: &mut [u64], positions: &[u64], particle_bits: u64) {
    let count = masks.len().min(positions.len() * 64);
    for position in 0..count {
        if positions[position / 64] & (1_u64 << (position % 64)) != 0 {
            masks[position] |= particle_bits;
        }
    }
}
