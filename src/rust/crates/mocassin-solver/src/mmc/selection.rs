// SPDX-License-Identifier: MIT

//! The MMC member/direction and offset-cell draw.

use mocassin_types::PositionId;

use crate::context::{ContextError, SelectionPools, SimulationContext};

use super::error::MmcError;
use super::outcome::SelectedExchange;

/// Draws one two-site MMC exchange from the engine-owned selection pool.
///
/// The draw is exactly one `next_bounded(selectable_count)` for the member/direction and one
/// `next_bounded(cell_count)` for the offset cell on the normal path. A stale pool member is repaired and the
/// selection draw is retried.
///
/// # Errors
///
/// Returns [`MmcError::NoSelectableDirections`] for a zero selectable count, a context error from the pool
/// walk, or an invariant error for a missing direction or target position.
pub(crate) fn draw_exchange(
    ctx: &mut SimulationContext,
    pools: &mut SelectionPools,
) -> Result<SelectedExchange, MmcError> {
    loop {
        let (member, relative) = match pools.draw_slot(&mut ctx.rng) {
            Ok(value) => value,
            Err(ContextError::NoSelectableJumps) => return Err(MmcError::NoSelectableDirections),
            Err(error) => return Err(error.into()),
        };

        if ctx.lattice.particle(member.env) != member.particle {
            let current = ctx.lattice.particle(member.env);
            pools.set_selectable(&ctx.dimensions, member.env, member.particle, current);
            if pools.selectable_jump_count == 0 {
                return Err(MmcError::NoSelectableDirections);
            }
            continue;
        }

        let position = PositionId::new(ctx.dimensions.position_of(member.env));
        let direction_id = ctx
            .direction_for(position, member.particle, relative)
            .ok_or(MmcError::Invariant {
                what: "selected MMC direction",
            })?;

        let target_position = {
            let direction = ctx
                .job
                .model
                .transitions
                .directions
                .get(direction_id.get() as usize)
                .ok_or(MmcError::Invariant {
                    what: "selected MMC direction data",
                })?;
            if direction.path.len() != 2 {
                return Err(MmcError::Invariant {
                    what: "MMC direction path",
                });
            }
            let translated = crate::context::translation::node_geometry(
                &ctx.job.model.structure.positions,
                position.get(),
                direction,
                1,
            )
            .map_err(|reason| {
                MmcError::Context(ContextError::InvalidInput {
                    what: "MMC target position",
                    detail: format!(
                        "direction {} cannot translate its target from P{}: {reason}; rebuild the package with current fractional/node_displacements geometry",
                        direction_id.get(),
                        position.get()
                    ),
                })
            })?
            .ok_or(MmcError::Invariant {
                what: "MMC target position",
            })?;
            translated.position
        };
        if target_position >= ctx.dimensions.p() {
            return Err(MmcError::Invariant {
                what: "MMC target position",
            });
        }

        let offset_cell = ctx.rng.next_bounded(ctx.dimensions.cell_count());
        let p1 = ctx.dimensions.cell_env(offset_cell, target_position);
        let particle1 = ctx.lattice.particle(p1);
        return Ok(SelectedExchange {
            p0: member.env,
            p1,
            particle0: member.particle,
            particle1,
            direction: direction_id,
            relative_direction: relative,
        });
    }
}
