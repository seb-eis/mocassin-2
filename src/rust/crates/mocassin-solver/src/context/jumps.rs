// SPDX-License-Identifier: MIT

//! The KMC jump-status CSR.
//!
//! One status is one `(P1 position, direction)` pair, indexed `status = direction · P + position`. The status is
//! translation-compact: the sender/receiver geometry is a property of the path shape and is resolved to absolute
//! environments at use. Each link names the sender and receiver path nodes explicitly and indexes the
//! **receiver's** owner-major forward link list; the receiver's cluster associations travel with that link, so
//! the energy engine never reverse-searches the path (Step 14 design §9).
//!
//! Only the directions of the job simulation's active collections are built; the `.msl` direction tables are a
//! union across every collection (see [`super::pools::active_direction_mask`]). Inactive statuses remain empty,
//! but the CSR keeps the global `direction · P + position` index space so Step 16 can address them by the
//! selected global direction id.

use mocassin_types::{
    JobPackage, JumpCollectionId, JumpDirection, JumpDirectionId, JumpLink, JumpRule, ParticleId,
    Position, PositionId, RuleId,
};

use super::CancelProbe;
use super::dimensions::{Dimensions, EnvId};
use super::error::ContextError;
use super::limits::{ContextLimits, MemoryEntry, MemoryPlan};
use super::links::LinkArena;
use super::translation;

/// The jump-status offsets and links grouped by ascending status index.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct JumpRuntime {
    /// Status offsets, length `S + 1`, with `S = P · D`.
    pub offsets: Vec<u32>,
    /// The receiver-major jump links grouped by status.
    pub links: Vec<JumpLink>,
}

impl JumpRuntime {
    /// Returns the empty jump status of a context that does not build it (MMC or a disabled option).
    #[must_use]
    pub fn empty() -> Self {
        Self::default()
    }

    /// Returns `true` when no offset or link is stored.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.offsets.is_empty() && self.links.is_empty()
    }

    /// Returns the status count `S = P · D` of a built table.
    #[must_use]
    pub fn status_count(&self) -> usize {
        self.offsets.len().saturating_sub(1)
    }

    /// Returns the links of one status; an out-of-range status is empty.
    #[must_use]
    pub fn status_links(&self, status: usize) -> &[JumpLink] {
        if status + 1 >= self.offsets.len() {
            return &[];
        }
        let start = self.offsets[status] as usize;
        let end = self.offsets[status + 1] as usize;
        &self.links[start..end]
    }

    /// Returns the links of `(position, direction)`.
    #[must_use]
    pub fn links_at(&self, position: PositionId, direction: u32, positions: u32) -> &[JumpLink] {
        if positions == 0 {
            return &[];
        }
        let status = direction as usize * positions as usize + position.get() as usize;
        self.status_links(status)
    }

    /// Returns the summed allocator capacity of the arena arrays.
    #[must_use]
    pub(crate) fn capacity_bytes(&self) -> u64 {
        self.offsets.capacity() as u64 * 4
            + self.links.capacity() as u64 * core::mem::size_of::<JumpLink>() as u64
    }

    /// Builds the receiver-major jump status for the job's active directions.
    ///
    /// The counting pass runs before the `links` vector is allocated; the caps and the plan are checked first.
    ///
    /// # Errors
    ///
    /// Returns [`ContextError::LimitExceeded`] for `max_status_count`, `max_jump_links`, or
    /// `max_jump_status_bytes`, [`ContextError::InvalidInput`] for an invalid path, and cancellation.
    pub(crate) fn build(
        job: &JobPackage,
        dimensions: &Dimensions,
        links: &LinkArena,
        plan: &mut MemoryPlan,
        limits: &ContextLimits,
        cancel: &CancelProbe<'_>,
    ) -> Result<Self, ContextError> {
        let active = super::pools::active_direction_mask(job)?;
        let positions = dimensions.p() as usize;
        let directions = job.model.transitions.directions.len();
        if directions != job.model.counts.direction_count as usize {
            return Err(ContextError::InvalidInput {
                what: "direction count",
                detail: "the model count and the direction vector disagree".to_owned(),
            });
        }
        let statuses = positions
            .checked_mul(directions)
            .ok_or(ContextError::LimitExceeded {
                what: "max_status_count",
                value: u64::MAX,
                limit: limits.max_status_count,
            })?;

        if statuses as u64 > limits.max_status_count {
            return Err(ContextError::LimitExceeded {
                what: "max_status_count",
                value: statuses as u64,
                limit: limits.max_status_count,
            });
        }

        for direction in &job.model.transitions.directions {
            if direction.path.is_empty()
                || direction.path.len() > usize::from(limits.max_path_nodes)
            {
                return Err(ContextError::InvalidInput {
                    what: "jump path",
                    detail: format!(
                        "direction {} has {} path nodes; the limit is {}",
                        direction.object_id,
                        direction.path.len(),
                        limits.max_path_nodes
                    ),
                });
            }
            if direction
                .path
                .iter()
                .any(|node| node[3] < 0 || node[3] as usize >= positions)
            {
                return Err(ContextError::InvalidInput {
                    what: "jump path position",
                    detail: format!(
                        "direction {} has a node position outside the unit cell",
                        direction.object_id
                    ),
                });
            }
        }

        let mut total_links = 0_u64;
        for (direction_index, direction) in job.model.transitions.directions.iter().enumerate() {
            if !active[direction_index] {
                continue;
            }
            for position in 0..positions {
                if (direction_index * positions + position).is_multiple_of(super::CANCEL_STRIDE) {
                    cancel.check()?;
                }
                let count = count_status_links(dimensions, links, job, direction, position as u32);
                let bound = direction.path.len() * direction.path.len().saturating_sub(1);
                if count > bound {
                    return Err(ContextError::Invariant {
                        what: "jump status bound",
                    });
                }
                total_links += count as u64;
            }
        }

        if total_links > limits.max_jump_links {
            return Err(ContextError::LimitExceeded {
                what: "max_jump_links",
                value: total_links,
                limit: limits.max_jump_links,
            });
        }

        let status_bytes = (statuses as u64 + 1)
            .checked_mul(4)
            .and_then(|bytes| {
                total_links
                    .checked_mul(core::mem::size_of::<JumpLink>() as u64)
                    .and_then(|links| bytes.checked_add(links))
            })
            .ok_or(ContextError::LimitExceeded {
                what: "max_jump_status_bytes",
                value: u64::MAX,
                limit: limits.max_jump_status_bytes,
            })?;
        if status_bytes > limits.max_jump_status_bytes {
            return Err(ContextError::LimitExceeded {
                what: "max_jump_status_bytes",
                value: status_bytes,
                limit: limits.max_jump_status_bytes,
            });
        }

        plan.set_entries(
            [
                MemoryEntry {
                    what: "jumps.offsets",
                    elements: statuses as u64 + 1,
                    bytes: (statuses as u64 + 1) * 4,
                },
                MemoryEntry {
                    what: "jumps.links",
                    elements: total_links,
                    bytes: total_links * core::mem::size_of::<JumpLink>() as u64,
                },
            ],
            limits,
        )?;

        let mut offsets = vec![0_u32; statuses + 1];
        for status in 0..statuses {
            let direction_index = status / positions;
            let position = (status % positions) as u32;
            let count = if active[direction_index] {
                count_status_links(
                    dimensions,
                    links,
                    job,
                    &job.model.transitions.directions[direction_index],
                    position,
                )
            } else {
                0
            };
            offsets[status + 1] =
                offsets[status]
                    .checked_add(count as u32)
                    .ok_or(ContextError::Invariant {
                        what: "jump status offset",
                    })?;
        }

        let mut runtime = Self {
            offsets,
            links: Vec::with_capacity(total_links as usize),
        };
        for status in 0..statuses {
            if status % super::CANCEL_STRIDE == 0 {
                cancel.check()?;
            }
            let direction_index = status / positions;
            if !active[direction_index] {
                continue;
            }
            let position = (status % positions) as u32;
            fill_status_links(
                dimensions,
                links,
                job,
                &job.model.transitions.directions[direction_index],
                position,
                &mut runtime.links,
            );
        }

        Ok(runtime)
    }

    /// Returns `true` when the CSR has a consistent shape for `statuses` statuses.
    #[must_use]
    pub(crate) fn has_valid_shape(&self, statuses: u64) -> bool {
        if self.offsets.is_empty() {
            return self.links.is_empty();
        }

        self.offsets.len() as u64 == statuses + 1
            && self.offsets.first() == Some(&0)
            && self.offsets.last().copied() == Some(self.links.len() as u32)
            && self.offsets.windows(2).all(|pair| pair[0] <= pair[1])
    }
}

/// Resolves the path node of a direction at the selected start environment.
///
/// The representative start position, and any status whose direction is not mapped into the selected bucket,
/// keeps the stored relative path encoding unchanged. A direction mapped into another translation-equivalent
/// start bucket reconstructs the node from the selected position's canonical fractional coordinate plus the
/// direction's `node_displacements`, including the integer cell offset, so a cross-bucket start resolves to its
/// translated partner rather than the representative path position.
pub(crate) fn resolve_node(
    dimensions: &Dimensions,
    positions: &[Position],
    selected: EnvId,
    direction: &JumpDirection,
    node: u8,
    translate_cross: bool,
) -> Option<EnvId> {
    let index = usize::from(node);
    if index >= direction.path.len() {
        return None;
    }
    if index == 0 {
        return Some(selected);
    }
    let selected_position = dimensions.position_of(selected);
    let translated = if translate_cross {
        translation::node_geometry(positions, selected_position, direction, index)
            .ok()
            .flatten()?
    } else {
        let encoding = direction.path[index];
        let position = u32::try_from(encoding[3])
            .ok()
            .filter(|position| (*position as usize) < dimensions.p() as usize)?;
        translation::TranslatedNode {
            position,
            cell: [encoding[0], encoding[1], encoding[2]],
        }
    };
    if translated.position >= dimensions.p() {
        return None;
    }
    Some(dimensions.wrapped_env(
        dimensions.cell_of(selected),
        translated.cell,
        translated.position,
    ))
}

/// Returns whether a direction is listed at the selected P1 start position in the payload jump mapping.
fn direction_mapped_at_position(job: &JobPackage, direction_index: u32, position: u32) -> bool {
    let particles = job.model.counts.particle_count as usize;
    let transitions = &job.model.transitions;
    for particle in 0..particles {
        let key = position as usize * particles + particle;
        let Some(&count) = transitions.jump_count.get(key) else {
            continue;
        };
        let Some(&offset) = transitions.jump_offsets.get(key) else {
            continue;
        };
        let Some(end) = offset.checked_add(count) else {
            continue;
        };
        let Some(mapping) = transitions.jump_mapping.get(offset as usize..end as usize) else {
            continue;
        };
        if mapping.contains(&direction_index) {
            return true;
        }
    }
    false
}

/// Finds the compiled index of a direction, preferring a mapped match at `position` for a structural clone.
fn direction_index_for(job: &JobPackage, direction: &JumpDirection, position: u32) -> Option<u32> {
    let directions = &job.model.transitions.directions;
    if let Some(index) = directions
        .iter()
        .position(|candidate| std::ptr::eq(candidate, direction))
    {
        return u32::try_from(index).ok();
    }
    let mut fallback = None;
    for (index, candidate) in directions.iter().enumerate() {
        if candidate != direction {
            continue;
        }
        let Ok(index_u32) = u32::try_from(index) else {
            continue;
        };
        if direction_mapped_at_position(job, index_u32, position) {
            return Some(index_u32);
        }
        fallback.get_or_insert(index_u32);
    }
    fallback
}

/// Returns whether the selected environment's bucket is a translated cross-bucket start of `direction`.
fn is_cross_start(job: &JobPackage, direction: &JumpDirection, selected_position: u32) -> bool {
    let Some(start) = direction.path.first() else {
        return false;
    };
    if start[3] < 0 || selected_position == start[3] as u32 {
        return false;
    }
    let Some(index) = direction_index_for(job, direction, selected_position) else {
        return false;
    };
    direction_mapped_at_position(job, index, selected_position)
}

/// The fixed path-node scratch bound of the jump-status build.
///
/// The build resolves a direction's nodes into a fixed `[Option<EnvId>; MAX_PATH_NODES]` scratch, so
/// [`ContextLimits::max_path_nodes`] may lower the accepted path length but never raise it above this bound; the
/// plan rejects a larger configured cap instead of silently truncating an 11+-node status.
pub(crate) const MAX_PATH_NODES: u8 = 10;

fn path_nodes(
    dimensions: &Dimensions,
    job: &JobPackage,
    selected: EnvId,
    direction: &JumpDirection,
) -> [Option<EnvId>; MAX_PATH_NODES as usize] {
    let selected_position = dimensions.position_of(selected);
    let translate_cross = is_cross_start(job, direction, selected_position);
    let mut nodes = [None; MAX_PATH_NODES as usize];
    for (node, _) in direction
        .path
        .iter()
        .enumerate()
        .take(MAX_PATH_NODES as usize)
    {
        nodes[node] = resolve_node(
            dimensions,
            &job.model.structure.positions,
            selected,
            direction,
            node as u8,
            translate_cross,
        );
    }
    nodes
}

fn count_status_links(
    dimensions: &Dimensions,
    links: &LinkArena,
    job: &JobPackage,
    direction: &JumpDirection,
    position: u32,
) -> usize {
    let selected = dimensions.cell_env(0, position);
    let nodes = path_nodes(dimensions, job, selected, direction);
    let length = direction.path.len();
    let mut count = 0_usize;

    for sender in 0..length {
        let Some(sender_env) = nodes[sender] else {
            continue;
        };
        if !is_stable(job, dimensions, sender_env) {
            continue;
        }
        for (receiver, receiver_env) in nodes.iter().enumerate().take(length) {
            if sender == receiver {
                continue;
            }
            let Some(receiver_env) = *receiver_env else {
                continue;
            };
            if !is_stable(job, dimensions, receiver_env) {
                continue;
            }
            if receiver_link(dimensions, links, receiver_env, sender_env).is_some() {
                count += 1;
            }
        }
    }

    count
}

fn fill_status_links(
    dimensions: &Dimensions,
    links: &LinkArena,
    job: &JobPackage,
    direction: &JumpDirection,
    position: u32,
    output: &mut Vec<JumpLink>,
) {
    let selected = dimensions.cell_env(0, position);
    let nodes = path_nodes(dimensions, job, selected, direction);
    let length = direction.path.len();

    for sender in 0..length {
        let Some(sender_env) = nodes[sender] else {
            continue;
        };
        if !is_stable(job, dimensions, sender_env) {
            continue;
        }
        for (receiver, receiver_env) in nodes.iter().enumerate().take(length) {
            if sender == receiver {
                continue;
            }
            let Some(receiver_env) = *receiver_env else {
                continue;
            };
            if !is_stable(job, dimensions, receiver_env) {
                continue;
            }
            if let Some(link_id) = receiver_link(dimensions, links, receiver_env, sender_env) {
                output.push(JumpLink {
                    sender_path_id: sender as u8,
                    receiver_path_id: receiver as u8,
                    link_id,
                });
            }
        }
    }
}

fn receiver_link(
    dimensions: &Dimensions,
    links: &LinkArena,
    receiver: EnvId,
    sender: EnvId,
) -> Option<u32> {
    let position = PositionId::new(dimensions.position_of(receiver));
    for (index, link) in links.owner_links(position).iter().enumerate() {
        if links.partner_of(dimensions, receiver, link) == sender {
            return Some(index as u32);
        }
    }
    None
}

fn is_stable(job: &JobPackage, dimensions: &Dimensions, env: EnvId) -> bool {
    job.model.structure.positions[dimensions.position_of(env) as usize].stable
}

/// Returns the state-code path length of a direction.
#[must_use]
pub fn path_len(direction: &JumpDirection) -> u8 {
    u8::try_from(direction.path.len()).unwrap_or(u8::MAX)
}

/// Step 14's Step 16 helpers on the context.
impl super::SimulationContext {
    /// Returns one compiled rule.
    #[must_use]
    pub fn rule(&self, rule_id: RuleId) -> Option<&JumpRule> {
        self.job.model.transitions.rules.get(rule_id.get() as usize)
    }

    /// Returns the rule ids of one collection.
    #[must_use]
    pub fn collection_rules(&self, collection_id: JumpCollectionId) -> Option<&[RuleId]> {
        self.job
            .model
            .transitions
            .collections
            .get(collection_id.get() as usize)
            .map(|collection| collection.rule_ids.as_slice())
    }

    /// Returns the position's allowed-particle mask (void is always allowed and is not in the mask).
    #[must_use]
    pub fn allowed_mask_of(&self, env: EnvId) -> u64 {
        self.job.model.structure.positions[self.dimensions.position_of(env) as usize].allowed_mask
    }

    /// Returns the relative-th active direction of `(position, particle)`.
    #[must_use]
    pub fn direction_for(
        &self,
        position: PositionId,
        particle: ParticleId,
        relative: u32,
    ) -> Option<JumpDirectionId> {
        let particles = self.dimensions.pc() as usize;
        let key = position.get() as usize * particles + particle.get() as usize;
        let count = *self.job.model.transitions.jump_count.get(key)?;
        let offset = *self.job.model.transitions.jump_offsets.get(key)? as usize;
        let mut seen = 0_u32;
        for direction in &self.job.model.transitions.jump_mapping[offset..offset + count as usize] {
            if !self.direction_is_active(*direction) {
                continue;
            }
            if seen == relative {
                return Some(JumpDirectionId::new(*direction));
            }
            seen += 1;
        }
        None
    }

    /// Returns `true` when a direction belongs to the job simulation's active collections.
    #[must_use]
    pub fn direction_is_active(&self, direction: u32) -> bool {
        let Some(direction) = self
            .job
            .model
            .transitions
            .directions
            .get(direction as usize)
        else {
            return false;
        };
        let Some(simulation) = self
            .job
            .model
            .simulations
            .get(self.job.settings.simulation_index as usize)
        else {
            return false;
        };
        simulation
            .jump_collection_ids
            .contains(&direction.collection_id.get())
    }

    /// Builds the absolute path of a direction from a selected start environment.
    ///
    /// Returns the number of nodes written; a slice shorter than the path writes nothing and returns 0.
    pub fn resolve_path(
        &self,
        selected: EnvId,
        direction: &JumpDirection,
        output: &mut [EnvId],
    ) -> usize {
        let length = direction.path.len();
        if output.len() < length {
            return 0;
        }
        let selected_position = self.dimensions.position_of(selected);
        let translate_cross = is_cross_start(&self.job, direction, selected_position);
        for (node, slot) in output.iter_mut().enumerate().take(length) {
            let Some(env) = resolve_node(
                &self.dimensions,
                &self.job.model.structure.positions,
                selected,
                direction,
                node as u8,
                translate_cross,
            ) else {
                return 0;
            };
            *slot = env;
        }
        length
    }

    /// Resolves one absolute path node of a direction.
    #[must_use]
    pub fn resolve_node(
        &self,
        selected: EnvId,
        direction: &JumpDirection,
        node: u8,
    ) -> Option<EnvId> {
        let selected_position = self.dimensions.position_of(selected);
        let translate_cross = is_cross_start(&self.job, direction, selected_position);
        resolve_node(
            &self.dimensions,
            &self.job.model.structure.positions,
            selected,
            direction,
            node,
            translate_cross,
        )
    }

    /// Returns the state-code path length of a direction.
    #[must_use]
    pub fn path_len(&self, direction: &JumpDirection) -> u8 {
        path_len(direction)
    }

    /// Returns the links of one `(position, direction)` jump status.
    #[must_use]
    pub fn jump_links(&self, position: PositionId, direction: u32) -> &[JumpLink] {
        self.jumps
            .links_at(position, direction, self.dimensions.p())
    }

    /// Returns the links of one raw status index.
    #[must_use]
    pub fn jump_status(&self, status: usize) -> &[JumpLink] {
        self.jumps.status_links(status)
    }
}

#[cfg(test)]
mod tests {
    use super::{JumpRuntime, path_len, resolve_node};
    use crate::context::Dimensions;
    use mocassin_types::JumpDirection;

    #[test]
    fn an_empty_status_is_valid_for_any_status_count() {
        let statuses = JumpRuntime::empty();
        assert!(statuses.is_empty());
        assert!(statuses.has_valid_shape(0));
        assert_eq!(statuses.status_count(), 0);
    }

    #[test]
    fn an_inconsistent_csr_is_rejected() {
        let statuses = JumpRuntime {
            offsets: vec![0, 1],
            links: Vec::new(),
        };
        assert!(!statuses.has_valid_shape(1));
    }

    #[test]
    fn path_resolution_replaces_node_zero_and_wraps_relative_cells() {
        let dimensions = Dimensions::new([2, 2, 2], 2, 2).expect("dimensions");
        let positions: Vec<mocassin_types::Position> = (0..2)
            .map(|index| mocassin_types::Position {
                vector4: [0, 0, 0, index],
                site_index: 0,
                stable: true,
                allowed_mask: 0b10,
                fractional: None,
            })
            .collect();
        let direction = JumpDirection {
            object_id: "test".to_owned(),
            position_id: 1,
            collection_id: mocassin_types::JumpCollectionId::new(0),
            path: vec![[0, 0, 0, 1], [1, 0, 0, 1], [0, -1, 0, 0]],
            movement: vec![[0.0; 3]; 3],
            path_vector: [0.0; 3],
            length: 0.0,
            is_inverse: false,
            node_displacements: Vec::new(),
        };
        let selected = dimensions.cell_env(0, 1);
        assert_eq!(
            resolve_node(&dimensions, &positions, selected, &direction, 0, false),
            Some(selected)
        );
        assert_eq!(
            resolve_node(&dimensions, &positions, selected, &direction, 1, false),
            Some(dimensions.cell_env(4, 1))
        );
        assert_eq!(
            resolve_node(&dimensions, &positions, selected, &direction, 2, false),
            Some(dimensions.cell_env(2, 0))
        );
        assert_eq!(
            resolve_node(&dimensions, &positions, selected, &direction, 3, false),
            None
        );
        assert_eq!(path_len(&direction), 3);
    }
}
