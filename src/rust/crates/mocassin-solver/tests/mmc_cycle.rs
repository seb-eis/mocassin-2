// SPDX-License-Identifier: MIT

//! Step 17A acceptance tests for the MMC cycle state machine.

mod support;

use mocassin_rng::Rng;
use mocassin_solver::context::{ContextError, EnvId, ParticleId};
use mocassin_solver::mmc::{
    MmcCycleOutcome, MmcEngine, MmcError, MmcGoals, MmcOptions, MmcResumePhase, MmcResumeState,
};
use mocassin_types::{SelectionOptimizer, StateCode};

use support::energy::clear_energies;
use support::mmc::{
    force_direction, initialize_resumed, mmc_one_cell, set_site_energy, with_zero_background,
    without_clusters,
};
use support::with_model;
use support::{centered, initialize};

fn new_engine(ctx: &mut mocassin_solver::context::SimulationContext) -> MmcEngine<'_> {
    MmcEngine::new(ctx, MmcOptions::default()).expect("the MMC engine constructs")
}

#[test]
fn mmc_cycle_applies_a_swap_and_updates_counters() {
    let mut job = mmc_one_cell(&[2, 0, 1]);
    force_direction(&mut job, 2, 0, 2);
    let mut ctx = initialize(job);
    let mut engine = new_engine(&mut ctx);

    let outcome = engine.run_cycle().expect("the cycle runs");
    assert_eq!(outcome.kind, MmcCycleOutcome::Accepted);
    assert_eq!(outcome.selected.p0, EnvId::new(0));
    assert_eq!(outcome.selected.p1, EnvId::new(2));
    assert_eq!(outcome.selected.particle0.get(), 2);
    assert_eq!(outcome.selected.particle1.get(), 1);
    assert!(outcome.delta_energy_ev.expect("delta") < 0.0);
    assert_eq!(
        engine.context().lattice.particle(EnvId::new(0)),
        ParticleId::new(1)
    );
    assert_eq!(
        engine.context().lattice.particle(EnvId::new(2)),
        ParticleId::new(2)
    );
    assert_eq!(engine.context().counters.mcs, 1);
    assert_eq!(engine.context().counters.cycles, 1);
    assert_eq!(engine.context().counters.per_particle[2].success, 1);
}

#[test]
fn mmc_same_position_is_rejected_without_state_change() {
    let job = mmc_one_cell(&[2, 0, 1]);
    let job = with_model(job, |model| {
        model.transitions.directions[2].path[1] = [0, 0, 0, 0];
    });
    let mut job = job;
    force_direction(&mut job, 2, 0, 2);
    let mut ctx = initialize(job);
    let before = ctx.lattice.particles().to_vec();
    let mut engine = new_engine(&mut ctx);

    let outcome = engine.run_cycle().expect("the cycle runs");
    assert_eq!(outcome.kind, MmcCycleOutcome::Rejected);
    assert!(outcome.rule.is_none());
    assert!(outcome.delta_energy_ev.is_none());
    assert_eq!(engine.context().lattice.particles(), before.as_slice());
    assert_eq!(engine.context().counters.mcs, 0);
    assert_eq!(engine.context().counters.cycles, 1);
    assert_eq!(engine.context().counters.per_particle[2].rejected, 1);
}

#[test]
fn mmc_identical_particles_are_rejected_without_energy_or_acceptance_draw() {
    let mut job = mmc_one_cell(&[1, 0, 1]);
    force_direction(&mut job, 2, 0, 1);
    let mut ctx = initialize(job);
    let before = ctx.lattice.particles().to_vec();
    let mut engine = new_engine(&mut ctx);

    let outcome = engine.run_cycle().expect("the cycle runs");
    assert_eq!(outcome.kind, MmcCycleOutcome::Rejected);
    assert!(outcome.rule.is_none());
    assert!(outcome.delta_energy_ev.is_none());
    assert_eq!(engine.context().lattice.particles(), before.as_slice());
    assert_eq!(engine.context().counters.mcs, 0);
    assert_eq!(engine.context().counters.cycles, 1);
    assert_eq!(engine.context().counters.per_particle[1].rejected, 1);
}

#[test]
fn mmc_zero_delta_is_accepted_and_updates_the_pool_and_counters() {
    let mut job = with_zero_background(mmc_one_cell(&[2, 0, 1]));
    force_direction(&mut job, 2, 0, 2);
    let mut ctx = initialize(job);
    let mut engine = new_engine(&mut ctx);

    let outcome = engine.run_cycle().expect("the cycle runs");
    assert_eq!(outcome.kind, MmcCycleOutcome::Accepted);
    assert_eq!(outcome.delta_energy_ev, Some(0.0));
    assert_eq!(engine.context().counters.mcs, 1);
    assert_eq!(engine.selectable_count(), 0);

    let error = engine
        .run_cycle()
        .expect_err("the emptied pool is terminal");
    assert!(matches!(error, MmcError::NoSelectableDirections));
}

#[test]
fn mmc_rule_lookup_is_by_state_code0_and_blocks_an_unknown_pair() {
    let mut job = without_clusters(mmc_one_cell(&[3, 0, 1]));
    force_direction(&mut job, 2, 0, 3);
    let mut ctx = initialize(job);
    let mut engine = new_engine(&mut ctx);

    let outcome = engine.run_cycle().expect("the cycle runs");
    assert_eq!(outcome.kind, MmcCycleOutcome::SiteBlocked);
    assert!(outcome.rule.is_none());
    assert!(outcome.delta_energy_ev.is_none());
    assert_eq!(engine.context().counters.mcs, 0);
    assert_eq!(engine.context().counters.cycles, 1);
    assert_eq!(engine.context().counters.per_particle[3].blocked, 1);
}

#[test]
fn mmc_swap_only_rule_state2_is_enforced() {
    let job = with_model(mmc_one_cell(&[2, 0, 1]), |model| {
        model.transitions.rules[2].state2 = StateCode::new(0);
    });
    let mut ctx = initialize(job);
    let error = MmcEngine::new(&mut ctx, MmcOptions::default()).expect_err("the rule is rejected");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::InvalidInput {
            what: "MMC rule state2",
            ..
        })
    ));
}

#[test]
fn mmc_non_two_node_direction_is_rejected() {
    let job = with_model(mmc_one_cell(&[2, 0, 1]), |model| {
        model.transitions.directions[2].path.push([0, 0, 0, 1]);
    });
    let mut ctx = initialize(job);
    let error =
        MmcEngine::new(&mut ctx, MmcOptions::default()).expect_err("the direction is rejected");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::InvalidInput {
            what: "MMC direction path",
            ..
        })
    ));
}

#[test]
fn mmc_nonzero_state1_is_rejected() {
    let job = with_model(mmc_one_cell(&[2, 0, 1]), |model| {
        model.transitions.rules[2].state1 = StateCode::new(64);
    });
    let mut ctx = initialize(job);
    let error = MmcEngine::new(&mut ctx, MmcOptions::default()).expect_err("the rule is rejected");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::InvalidInput {
            what: "MMC rule state1",
            ..
        })
    ));
}

#[test]
fn mmc_ignores_kmc_optimizers() {
    let mut job = mmc_one_cell(&[1, 0, 2]);
    job.optimizers.push(SelectionOptimizer {
        position_id: mocassin_types::PositionId::new(0),
        particle_id: ParticleId::new(1),
    });
    let mut ctx = initialize(job);
    let engine = new_engine(&mut ctx);
    assert_eq!(
        engine.selectable_count(),
        2,
        "the optimizer must not remove an MMC member"
    );
}

#[test]
fn mmc_selection_pool_tracks_accepted_swaps() {
    let mut ctx = initialize(mmc_one_cell(&[2, 0, 1]));
    let mut engine = new_engine(&mut ctx);
    let mut accepted = None;
    for _ in 0..50 {
        let outcome = engine.run_cycle().expect("the cycle runs");
        if outcome.kind == MmcCycleOutcome::Accepted {
            accepted = Some(outcome);
            break;
        }
    }
    let outcome = accepted.expect("the favorable real swap is accepted within one block");

    let p0 = outcome.selected.p0;
    let p1 = outcome.selected.p1;
    assert_eq!(
        engine.context().lattice.particle(p0),
        ParticleId::new(outcome.selected.particle1.get())
    );
    assert_eq!(
        engine.context().lattice.particle(p1),
        ParticleId::new(outcome.selected.particle0.get())
    );
    assert_eq!(engine.selectable_count(), 2);
}

#[test]
fn mmc_draw_order_is_direction_offset_then_optional_acceptance() {
    // Zero-delta accepted: only the two bounded draws are consumed.
    let mut job = with_zero_background(mmc_one_cell(&[2, 0, 1]));
    force_direction(&mut job, 2, 0, 2);
    let mut ctx = initialize(job);
    let before = ctx.rng.export_state();
    let selectable = {
        let engine = new_engine(&mut ctx);
        engine.selectable_count()
    };
    let cell_count = ctx.dimensions.cell_count();
    let mut engine = new_engine(&mut ctx);
    let outcome = engine.run_cycle().expect("the cycle runs");
    assert_eq!(outcome.kind, MmcCycleOutcome::Accepted);
    assert_eq!(outcome.delta_energy_ev, Some(0.0));
    let after = engine.context().rng.export_state();
    let mut replay = Rng::from_state(&before).expect("the state replays");
    replay.next_bounded(selectable as u32);
    replay.next_bounded(cell_count);
    assert_eq!(
        replay.export_state(),
        after,
        "a zero-delta cycle draws no acceptance"
    );

    // Positive-delta rejected: the two bounded draws plus one acceptance draw are consumed.
    let mut job = mmc_one_cell(&[1, 0, 2]);
    set_site_energy(&mut job, 2, 1, 5.0);
    let mut ctx = initialize(job);
    let before = ctx.rng.export_state();
    let selectable = {
        let engine = new_engine(&mut ctx);
        engine.selectable_count()
    };
    let cell_count = ctx.dimensions.cell_count();
    let mut engine = new_engine(&mut ctx);
    let outcome = engine.run_cycle().expect("the cycle runs");
    assert_eq!(outcome.kind, MmcCycleOutcome::Rejected);
    assert!(outcome.delta_energy_ev.expect("delta") > 0.0);
    let after = engine.context().rng.export_state();
    let mut replay = Rng::from_state(&before).expect("the state replays");
    replay.next_bounded(selectable as u32);
    replay.next_bounded(cell_count);
    replay.next_f64();
    assert_eq!(
        replay.export_state(),
        after,
        "a positive delta consumes one acceptance draw"
    );
}

#[test]
fn mmc_same_seed_produces_identical_trajectories() {
    fn run(
        job: mocassin_types::JobPackage,
    ) -> (Vec<mocassin_solver::mmc::MmcOutcome>, Vec<ParticleId>, u64) {
        let mut ctx = initialize(job);
        let mut engine = new_engine(&mut ctx);
        let mut outcomes = Vec::new();
        for _ in 0..100 {
            outcomes.push(engine.run_cycle().expect("the cycle runs"));
        }
        (
            outcomes,
            engine.context().lattice.particles().to_vec(),
            engine.context().counters.mcs,
        )
    }

    let job = mmc_one_cell(&[2, 0, 1]);
    let first = run(job.clone());
    let second = run(job);
    assert_eq!(first, second);
}

fn dummy_mmc_resume() -> MmcResumeState {
    MmcResumeState {
        phase: MmcResumePhase::Run,
        goals: MmcGoals::for_mmc(100, 2).expect("goals"),
        wall_time_s: 0.0,
        energy_samples: Vec::new(),
    }
}

#[test]
fn mmc_resumed_context_requires_a_resume_payload() {
    let mut ctx = initialize_resumed(mmc_one_cell(&[2, 0, 1]));
    let error =
        MmcEngine::new(&mut ctx, MmcOptions::default()).expect_err("the resume is rejected");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::ResumeMismatch {
            what: "resume presence"
        })
    ));
}

#[test]
fn mmc_fresh_context_rejects_a_resume_payload() {
    let mut ctx = initialize(mmc_one_cell(&[2, 0, 1]));
    let error = MmcEngine::new(
        &mut ctx,
        MmcOptions {
            resume: Some(dummy_mmc_resume()),
            ..MmcOptions::default()
        },
    )
    .expect_err("a fresh context rejects a resume payload");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::ResumeMismatch {
            what: "resume presence"
        })
    ));
}

#[test]
fn mmc_target_uses_the_original_mobile_classification() {
    // H at position 0 is non-void but absent from the MMC rules and is immobile; O at position 2 is mobile.
    let mut ctx = initialize(without_clusters(mmc_one_cell(&[3, 0, 1])));
    assert_eq!(ctx.lattice.mobile_count(), 1);
    assert!(!ctx.lattice.is_mobile(EnvId::new(0)));
    assert_eq!(ctx.lattice.mobile_tracker_id(EnvId::new(0)), None);
    assert!(ctx.lattice.is_mobile(EnvId::new(2)));
    let engine = new_engine(&mut ctx);
    assert_eq!(engine.goals().target_mcsp, 100);
    assert_eq!(engine.goals().target_mcs, 100);
    assert_eq!(engine.selectable_count(), 1);
}

#[test]
fn centered_mmc_directions_share_two_abstract_rules_and_resolve_by_state0() {
    let job = centered();
    assert_eq!(job.model.transitions.directions.len(), 4);
    assert_eq!(job.model.transitions.rules.len(), 2);
    assert_eq!(job.model.transitions.collections.len(), 1);
    // Both rules belong to the MMC collection and every direction geometry is shared by the collection;
    // the engine must resolve a rule by (collection, StateCode0) instead of pairing a rule to one direction.
    for rule in &job.model.transitions.rules {
        assert_eq!(rule.collection_id.get(), 0);
        let state0 = rule.state0.node(0);
        let state1 = rule.state0.node(1);
        assert_ne!(state0, state1);
        assert_eq!(rule.state2.node(0), state1);
        assert_eq!(rule.state2.node(1), state0);
    }
    let mut job = centered();
    let positions = job.model.counts.position_count as usize;
    for cell in 0..(job.lattice.particles.len() / positions) {
        job.lattice.particles[cell * positions] = ParticleId::new(2);
        job.lattice.particles[cell * positions + 1] = ParticleId::new(1);
    }
    force_direction(&mut job, 0, 0, 2);
    let mut ctx = initialize(job);
    let mut engine = new_engine(&mut ctx);
    let outcome = engine.run_cycle().expect("the centered MMC cycle runs");
    assert_eq!(outcome.kind, MmcCycleOutcome::Accepted);
    assert_eq!(outcome.rule, Some(mocassin_types::RuleId::new(0)));
    assert!(outcome.delta_energy_ev.is_some());
    assert_eq!(engine.context().counters.cycles, 1);
}

#[test]
fn centered_mmc_cross_bucket_start_targets_the_translated_end_position() {
    let mut job = with_model(centered(), clear_energies);
    let positions = job.model.counts.position_count as usize;
    let cells = job.lattice.particles.len() / positions;
    for cell in 0..cells {
        let base = cell * positions;
        job.lattice.particles[base..base + positions].fill(ParticleId::new(0));
        job.lattice.particles[base + 2] = ParticleId::new(2);
        job.lattice.particles[base + 3] = ParticleId::new(1);
    }
    force_direction(&mut job, 3, 2, 2);
    let mut ctx = initialize(job);
    let mut engine = new_engine(&mut ctx);
    let outcome = engine.run_cycle().expect("the cross-bucket MMC cycle runs");
    assert_eq!(outcome.kind, MmcCycleOutcome::Accepted);
    assert_eq!(outcome.selected.particle0, ParticleId::new(2));
    assert_eq!(outcome.selected.particle1, ParticleId::new(1));
    let dimensions = engine.context().dimensions;
    assert_eq!(dimensions.position_of(outcome.selected.p0), 2);
    assert_eq!(
        dimensions.position_of(outcome.selected.p1),
        3,
        "the cross-bucket start P2 targets the translated end P3, not representative P7"
    );
}
