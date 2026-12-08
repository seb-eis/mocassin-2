// SPDX-License-Identifier: MIT

//! Uniform selection over the selectable jump directions.
//!
//! The pools are stored in ascending `direction_count` order. Within one pool a member is an absolute
//! environment and every one of its selectable directions is equally likely, so a member occupies
//! `direction_count` contiguous slots. The draw is exactly one `next_bounded` call on the normal path; a stale
//! pool member is repaired and the draw is retried (an invariant repair, not normal behaviour). The pool walk
//! itself lives in `SelectionPools::draw_slot` and is shared with the MMC engine.

use mocassin_types::PositionId;

use crate::context::SimulationContext;

use super::error::KmcError;
use super::outcome::SelectedJump;

/// Draws one selectable jump, repairing a stale pool member if the lattice and pool disagree.
///
/// # Errors
///
/// Returns `ContextError::NoSelectableJumps` (12) for a zero count before or after a repair,
/// `ContextError::LimitExceeded` (12) when the checked `u32` conversion fails, or
/// [`KmcError::Invariant`] (13) when the pool walk or the direction mapping cannot resolve.
pub(crate) fn draw_selection(ctx: &mut SimulationContext) -> Result<SelectedJump, KmcError> {
    loop {
        let (member, relative) = ctx.pools.draw_slot(&mut ctx.rng)?;

        if ctx.lattice.particle(member.env) != member.particle {
            // The pool holds a combination the lattice no longer carries. Removing it is the invariant repair;
            // the next iteration draws again (and fails closed if the repair emptied the pool).
            ctx.set_selectable(member.env, member.particle);
            continue;
        }

        let position = PositionId::new(ctx.dimensions.position_of(member.env));
        let direction = ctx
            .direction_for(position, member.particle, relative)
            .ok_or(KmcError::Invariant {
                what: "selected direction",
            })?;
        return Ok(SelectedJump {
            env: member.env,
            position,
            particle: member.particle,
            relative_direction: relative,
            direction,
        });
    }
}
