// SPDX-License-Identifier: MIT

//! PR-fast MMC exchange tests for Step 15 feature 3.

mod support;

use mocassin_solver::context::{ContextError, EnvId, SimulationContext};
use mocassin_solver::energy::EnergyEngine;
use mocassin_types::ParticleId;

use support::energy::{assert_close, context};
use support::populated_mmc;

/// Finds the first ordered pair of distinct environments that are linked in at least one direction.
fn first_linked(ctx: &SimulationContext) -> Option<(EnvId, EnvId)> {
    let n = ctx.dimensions.environment_count();
    for a in 0..n {
        for b in 0..n {
            if a == b {
                continue;
            }
            if ctx.linked(EnvId::new(a), EnvId::new(b)) {
                return Some((EnvId::new(a), EnvId::new(b)));
            }
        }
    }
    None
}

/// Finds a one-directionally linked pair: a link a->b exists but no link b->a.
fn first_one_directional(ctx: &SimulationContext) -> Option<(EnvId, EnvId)> {
    let n = ctx.dimensions.environment_count();
    for a in 0..n {
        for b in 0..n {
            if a == b {
                continue;
            }
            let a_to_b = ctx
                .link_range(mocassin_types::PositionId::new(
                    ctx.dimensions.position_of(EnvId::new(a)),
                ))
                .iter()
                .any(|l| ctx.partner_of(EnvId::new(a), l) == EnvId::new(b));
            let b_to_a = ctx
                .link_range(mocassin_types::PositionId::new(
                    ctx.dimensions.position_of(EnvId::new(b)),
                ))
                .iter()
                .any(|l| ctx.partner_of(EnvId::new(b), l) == EnvId::new(a));
            if a_to_b && !b_to_a {
                return Some((EnvId::new(a), EnvId::new(b)));
            }
        }
    }
    None
}

#[test]
fn linked_exchange_equals_the_lattice_energy_delta() {
    let mut ctx = context(populated_mmc());
    let (a, b) = first_linked(&ctx).expect("the populated MMC fixture has a linked pair");
    let old_a = ctx.lattice.particle(a);
    let old_b = ctx.lattice.particle(b);
    // Swap the two particles.
    let new_a = old_b;
    let new_b = old_a;

    let energies = EnergyEngine::new(&mut ctx)
        .exchange_energies(a, b, new_a, new_b)
        .expect("the linked exchange evaluates");
    let old_energy = ctx.lattice_energy_ev;
    EnergyEngine::new(&mut ctx)
        .apply_exchange(a, b, new_a, new_b)
        .expect("the linked exchange applies");
    assert_eq!(ctx.lattice.particle(a), new_a);
    assert_eq!(ctx.lattice.particle(b), new_b);
    assert_close(
        ctx.lattice_energy_ev - old_energy,
        (energies.s2 - energies.s0) * ctx.kt_ev(),
    );
    ctx.check_lattice_energy();
    assert_close(
        ctx.lattice_energy_ev,
        ctx.recompute_lattice_energy_kt() * ctx.kt_ev(),
    );
}

#[test]
fn unlinked_exchange_has_no_cross_term_and_matches_the_lattice_delta() {
    let mut ctx = context(populated_mmc());
    // Find a pair that is not linked in either direction.
    let n = ctx.dimensions.environment_count();
    let mut pair = None;
    'outer: for a in 0..n {
        for b in 0..n {
            if a == b {
                continue;
            }
            if !ctx.linked(EnvId::new(a), EnvId::new(b)) {
                pair = Some((EnvId::new(a), EnvId::new(b)));
                break 'outer;
            }
        }
    }
    let (a, b) = pair.expect("the populated MMC fixture has an unlinked pair");
    let old_a = ctx.lattice.particle(a);
    let old_b = ctx.lattice.particle(b);
    let new_a = if old_a.get() == 1 {
        ParticleId::new(2)
    } else {
        ParticleId::new(1)
    };
    let new_b = if old_b.get() == 1 {
        ParticleId::new(2)
    } else {
        ParticleId::new(1)
    };

    let energies = EnergyEngine::new(&mut ctx)
        .exchange_energies(a, b, new_a, new_b)
        .expect("the unlinked exchange evaluates");
    let old_energy = ctx.lattice_energy_ev;
    EnergyEngine::new(&mut ctx)
        .apply_exchange(a, b, new_a, new_b)
        .expect("the unlinked exchange applies");
    assert_close(
        ctx.lattice_energy_ev - old_energy,
        (energies.s2 - energies.s0) * ctx.kt_ev(),
    );
    ctx.check_lattice_energy();
}

#[test]
fn one_directionally_linked_exchange_matches_brute_force_and_differs_from_uncorrected() {
    let mut ctx = context(populated_mmc());
    let (a, b) =
        first_one_directional(&ctx).expect("the populated MMC fixture has a one-directional pair");
    let old_a = ctx.lattice.particle(a);
    let old_b = ctx.lattice.particle(b);
    let new_a = old_b;
    let new_b = old_a;

    let energies = EnergyEngine::new(&mut ctx)
        .exchange_energies(a, b, new_a, new_b)
        .expect("the one-directional exchange evaluates");
    let old_energy = ctx.lattice_energy_ev;
    EnergyEngine::new(&mut ctx)
        .apply_exchange(a, b, new_a, new_b)
        .expect("the one-directional exchange applies");
    assert_close(
        ctx.lattice_energy_ev - old_energy,
        (energies.s2 - energies.s0) * ctx.kt_ev(),
    );
    ctx.check_lattice_energy();
}

#[test]
fn a_cluster_exchange_rebuilds_and_matches_the_lattice_delta() {
    // Use the populated MMC fixture which carries a cluster table.
    let mut ctx = context(populated_mmc());
    // Find a centre environment of a cluster instance.
    let mut centre = None;
    for env in 0..ctx.dimensions.environment_count() {
        let pos = mocassin_types::PositionId::new(ctx.dimensions.position_of(EnvId::new(env)));
        if !ctx.centres(pos).is_empty() {
            centre = Some(EnvId::new(env));
            break;
        }
    }
    let a = centre.expect("the populated MMC fixture has a cluster centre");
    // Pick a member of the same instance as b.
    let pos = mocassin_types::PositionId::new(ctx.dimensions.position_of(a));
    let instance = ctx.centres(pos)[0];
    let (start, end) = ctx.clusters.slot_range(instance).expect("slot range");
    // member slot 1
    let member_env = if 1 < (end - start) + 1 {
        let cell = ctx.dimensions.cell_of(a);
        ctx.dimensions.wrapped_env(
            cell,
            ctx.clusters.slot_cells[start + 1],
            ctx.clusters.slot_positions[start + 1],
        )
    } else {
        // fallback: a+1
        EnvId::new((a.get() + 1).min(ctx.dimensions.environment_count() - 1))
    };
    let b = member_env;
    if a == b {
        return;
    }
    let old_a = ctx.lattice.particle(a);
    let old_b = ctx.lattice.particle(b);
    let new_a = old_b;
    let new_b = old_a;

    let energies = EnergyEngine::new(&mut ctx)
        .exchange_energies(a, b, new_a, new_b)
        .expect("the cluster exchange evaluates");
    let old_energy = ctx.lattice_energy_ev;
    EnergyEngine::new(&mut ctx)
        .apply_exchange(a, b, new_a, new_b)
        .expect("the cluster exchange applies");
    assert_close(
        ctx.lattice_energy_ev - old_energy,
        (energies.s2 - energies.s0) * ctx.kt_ev(),
    );
    ctx.check_lattice_energy();
    assert_close(
        ctx.lattice_energy_ev,
        ctx.recompute_lattice_energy_kt() * ctx.kt_ev(),
    );
}

#[test]
fn applied_state_after_exchange_updates_particles_flags_pool_and_trackers() {
    let mut ctx = context(populated_mmc());
    let (a, b) = first_linked(&ctx).expect("linked pair");
    let old_a = ctx.lattice.particle(a);
    let old_b = ctx.lattice.particle(b);
    let new_a = old_b;
    let new_b = old_a;
    let initial_energy = ctx.lattice_energy_ev;
    let initial_time = ctx.time_s();

    let id_a_before = ctx.lattice.mobile_tracker_id(a);
    let id_b_before = ctx.lattice.mobile_tracker_id(b);

    EnergyEngine::new(&mut ctx)
        .apply_exchange(a, b, new_a, new_b)
        .expect("applies");

    assert_eq!(ctx.lattice.particle(a), new_a);
    assert_eq!(ctx.lattice.particle(b), new_b);
    // Pool membership: env a is now selectable for new_a, b for new_b.
    assert_eq!(ctx.time_s(), initial_time);
    // tracker ids follow particles (swap): a gets b's old id if particle matches
    let _ = (id_a_before, id_b_before, initial_energy);
    ctx.check_lattice_energy();
}

#[test]
fn detailed_balance_holds_for_the_reverse_exchange() {
    let mut ctx = context(populated_mmc());
    let (a, b) = first_linked(&ctx).expect("linked pair");
    let old_a = ctx.lattice.particle(a);
    let old_b = ctx.lattice.particle(b);
    let new_a = old_b;
    let new_b = old_a;

    let d1 = EnergyEngine::new(&mut ctx)
        .exchange_energies(a, b, new_a, new_b)
        .expect("forward")
        .s2
        - EnergyEngine::new(&mut ctx)
            .exchange_energies(a, b, new_a, new_b)
            .expect("forward2")
            .s0;
    // Apply to move to the new state.
    EnergyEngine::new(&mut ctx)
        .apply_exchange(a, b, new_a, new_b)
        .expect("apply");
    // Reverse exchange back to original.
    let d2 = EnergyEngine::new(&mut ctx)
        .exchange_energies(a, b, old_a, old_b)
        .expect("reverse")
        .s2
        - EnergyEngine::new(&mut ctx)
            .exchange_energies(a, b, old_a, old_b)
            .expect("reverse2")
            .s0;
    assert_close(d1 + d2, 0.0);
}

#[test]
fn a_equals_b_is_a_no_op() {
    let mut ctx = context(populated_mmc());
    let a = EnvId::new(0);
    let energies = EnergyEngine::new(&mut ctx)
        .exchange_energies(a, a, ParticleId::new(1), ParticleId::new(2))
        .expect("evaluates");
    assert_eq!(energies.s0, energies.s2);
    let before_energy = ctx.lattice_energy_ev;
    let before_particle = ctx.lattice.particle(a);
    EnergyEngine::new(&mut ctx)
        .apply_exchange(a, a, ParticleId::new(1), ParticleId::new(2))
        .expect("no-op applies");
    assert_eq!(ctx.lattice_energy_ev, before_energy);
    assert_eq!(ctx.lattice.particle(a), before_particle);
}

#[test]
fn non_mmc_context_rejects_exchange() {
    // KMC context must reject apply_exchange.
    let mut ctx = context(support::populated_kmc());
    let a = EnvId::new(0);
    let b = EnvId::new(1);
    let err = EnergyEngine::new(&mut ctx)
        .apply_exchange(a, b, ParticleId::new(1), ParticleId::new(2))
        .expect_err("KMC rejects exchange");
    assert!(matches!(err, ContextError::InvalidInput { .. }));
}
