// SPDX-License-Identifier: MIT

//! PR-fast acceptance tests for the Step 16 slice-1 KMC cycle and live statistics.

mod support;

use std::mem::size_of;
use std::sync::Arc;

use mocassin_rng::Rng;
use mocassin_solver::context::{
    ContextError, ContextOptions, EnvId, InitOutcome, NormalizationState, ResumePhase, ResumeState,
    SimulationContext,
};
use mocassin_solver::energy::acceptance_exponential;
use mocassin_solver::kmc::{CycleOutcome, KmcEngine, KmcError, KmcOptions};
use mocassin_types::{ParticleId, SolverJobFlags};

use support::energy::{cluster_only_job, state_code};
use support::kmc::{
    RecordingTrace, acceptance_draw, all_members_match_lattice, centered_kmc_job, force_direction,
    force_directions, minimal_job, particle_counts, seed_with_draw_between,
    seed_with_first_bounded_zero, set_cap, set_conf_kt, set_flags, set_raw_s1_kt,
    set_rule_frequency, set_rule_state0, set_rule_state1, set_seed, set_site_kt, total_charge,
};
use support::{ceria, initialize, populated_kmc, with_model};

fn forced_job() -> mocassin_types::JobPackage {
    let mut job = minimal_job(&[2, 0, 1]);
    force_direction(&mut job, 0, 0, 2);
    job
}

#[test]
fn a_single_barrier_cycle_advances_the_analytic_time_step() {
    let mut job = forced_job();
    set_raw_s1_kt(&mut job, 1e-9);
    let dt_expected = 1.0 / 1e13;

    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let outcome = engine.run_cycle().expect("cycle");

    assert_eq!(outcome.kind, CycleOutcome::Accepted);
    assert!((outcome.time_advance_s - dt_expected).abs() <= 1e-30);
    assert!((engine.context().time_s() - dt_expected).abs() <= 1e-30);
    assert_eq!(engine.context().counters.cycles, 1);
    assert_eq!(engine.context().counters.mcs, 1);
    assert_eq!(engine.context().counters.per_particle[2].success, 1);
}

#[test]
fn a_three_site_migration_conserves_mass_and_charge_and_never_reverses_time() {
    let mut job = minimal_job(&[2, 0, 1]);
    set_raw_s1_kt(&mut job, 1e-9);
    let mut ctx = initialize(job);
    let initial_counts = particle_counts(&ctx);
    let initial_charge = total_charge(&ctx);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let mut previous_time = 0.0;

    for _ in 0..20 {
        let outcome = engine.run_cycle().expect("cycle");
        assert_eq!(outcome.kind, CycleOutcome::Accepted);
        assert!(engine.context().time_s() >= previous_time);
        previous_time = engine.context().time_s();
        assert_eq!(particle_counts(engine.context()), initial_counts);
        assert!((total_charge(engine.context()) - initial_charge).abs() <= 1e-12);
        assert!(all_members_match_lattice(engine.context()));
    }
}

#[test]
fn selection_is_uniform_over_the_taken_directions_and_matches_the_lattice() {
    let mut job = minimal_job(&[2, 0, 1]);
    set_raw_s1_kt(&mut job, -1.0);
    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let mut forward = 0_u32;
    let mut backward = 0_u32;

    for _ in 0..4_000 {
        let outcome = engine.run_cycle().expect("cycle");
        assert_eq!(outcome.kind, CycleOutcome::EndUnstable);
        assert_eq!(
            engine.context().lattice.particle(outcome.selected.env),
            outcome.selected.particle
        );
        match outcome.selected.direction.get() {
            0 => forward += 1,
            1 => backward += 1,
            other => panic!("unexpected direction {other}"),
        }
    }

    assert!(forward > 1_600 && forward < 2_400, "forward = {forward}");
    assert!(
        backward > 1_600 && backward < 2_400,
        "backward = {backward}"
    );
}

#[test]
fn a_stale_pool_member_is_repaired_and_the_draw_retried() {
    let mut job = minimal_job(&[2, 0, 1]);
    set_raw_s1_kt(&mut job, -1.0);
    set_seed(&mut job, seed_with_first_bounded_zero());
    let mut ctx = initialize(job);
    assert_eq!(ctx.pools.selectable_jump_count, 2);

    // Simulate an external lattice change that did not update the pool.
    ctx.set_particle(EnvId::new(0), ParticleId::new(0));
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let outcome = engine.run_cycle().expect("repair then draw");

    assert_eq!(outcome.selected.env, EnvId::new(2));
    assert_eq!(outcome.selected.particle, ParticleId::new(1));
    assert_eq!(engine.context().pools.selectable_jump_count, 1);
    assert!(all_members_match_lattice(engine.context()));
}

#[test]
fn the_exact_occupation_precheck_rejects_an_invalid_state_particle() {
    let mut job = forced_job();
    set_rule_state1(&mut job, 0, &[0, 3, 0]);
    set_raw_s1_kt(&mut job, -1.0);
    // A zero frequency factor would skip before energy if the frequency pre-check ran first. The exact check
    // must still reject the data error, so this pins occupation-before-frequency ordering.
    set_rule_frequency(&mut job, 0, 0.0);
    set_cap(&mut job, 1.0);
    set_seed(&mut job, seed_with_draw_between(0.0, 1.0));
    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");

    let error = engine
        .run_cycle()
        .expect_err("particle 3 is outside the P1 mask");
    assert_eq!(error.exit_code().code(), 12);
    match error {
        KmcError::Context(ContextError::InvalidInput { what, .. }) => {
            assert_eq!(what, "rule occupation");
        }
        other => panic!("unexpected error: {other}"),
    }
    assert_eq!(engine.context().counters.cycles, 0);
}

#[test]
fn void_is_exempt_and_a_valid_rule_is_accepted() {
    let mut job = forced_job();
    set_rule_state1(&mut job, 0, &[0, 0, 0]);
    set_raw_s1_kt(&mut job, -1.0);
    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let outcome = engine.run_cycle().expect("void is allowed");
    assert_eq!(outcome.kind, CycleOutcome::EndUnstable);
    assert_eq!(outcome.rule, Some(mocassin_types::RuleId::new(0)));

    let mut job = forced_job();
    set_raw_s1_kt(&mut job, 1e-9);
    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let outcome = engine.run_cycle().expect("own-direction rule is allowed");
    assert_eq!(outcome.kind, CycleOutcome::Accepted);
}

#[test]
fn the_centered_fixture_rule_is_valid_only_along_its_own_direction() {
    let mut job = centered_kmc_job();
    force_direction(&mut job, 0, 0, 2);
    set_site_kt(&mut job, 1, 0, 1e-9);
    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let outcome = engine
        .run_cycle()
        .expect("the centered forward rule is accepted");
    assert_eq!(outcome.kind, CycleOutcome::Accepted);
    assert_eq!(outcome.rule, Some(mocassin_types::RuleId::new(0)));
    assert_eq!(outcome.selected.direction.get(), 0);
    assert_eq!(outcome.selected.position.get(), 0);
    assert!(outcome.energies.is_some());
}

#[test]
fn centered_kmc_cross_bucket_start_translates_path_nodes_and_commits_the_swap() {
    let mut job = centered_kmc_job();
    let positions = job.model.counts.position_count as usize;
    let cells = job.lattice.particles.len() / positions;
    for cell in 0..cells {
        let base = cell * positions;
        job.lattice.particles[base..base + positions].fill(ParticleId::new(0));
        job.lattice.particles[base + 2] = ParticleId::new(2);
        job.lattice.particles[base + 3] = ParticleId::new(1);
    }
    force_direction(&mut job, 3, 2, 2);
    set_site_kt(&mut job, 3, 0, 1e-9);

    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let mut accepted = None;
    for _ in 0..100 {
        let outcome = engine.run_cycle().expect("cycle");
        if outcome.kind == CycleOutcome::Accepted {
            accepted = Some(outcome);
            break;
        }
        assert_eq!(outcome.kind, CycleOutcome::SiteBlocked);
    }
    let outcome = accepted.expect("the translated cross-bucket rule is accepted");
    assert_eq!(outcome.rule, Some(mocassin_types::RuleId::new(0)));
    assert_eq!(outcome.selected.position.get(), 2);
    let selected = outcome.selected.env;
    let cell = engine.context().dimensions.cell_of(selected);
    let partner = engine.context().dimensions.cell_env(cell, 3);
    assert_eq!(
        engine.context().lattice.particle(selected),
        ParticleId::new(1)
    );
    assert_eq!(
        engine.context().lattice.particle(partner),
        ParticleId::new(2)
    );
    assert_eq!(
        engine
            .context()
            .lattice
            .particle(engine.context().dimensions.cell_env(cell, 7)),
        ParticleId::new(0),
        "the representative P7 partner must be untouched"
    );
}

#[test]
fn duplicate_state_codes_resolve_to_the_lowest_rule_id() {
    let mut job = forced_job();
    set_raw_s1_kt(&mut job, -1.0);
    let job = with_model(job, |model| {
        let collection = model.transitions.rules[0].collection_id;
        let duplicate_state0 = model.transitions.rules[0].state0;
        let duplicate = model
            .transitions
            .rules
            .iter_mut()
            .skip(1)
            .find(|rule| rule.collection_id == collection)
            .expect("the KMC collection needs a second rule to collide with");
        duplicate.state0 = duplicate_state0;
    });
    let collection = job.model.transitions.rules[0].collection_id;
    let duplicate_state0 = job.model.transitions.rules[0].state0;
    assert_eq!(
        job.model
            .transitions
            .rules
            .iter()
            .filter(|rule| rule.collection_id == collection && rule.state0 == duplicate_state0)
            .count(),
        2,
        "the synthetic job must carry two rules with the same state0 key"
    );

    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let outcome = engine.run_cycle().expect("cycle");
    assert_eq!(outcome.kind, CycleOutcome::EndUnstable);
    assert_eq!(outcome.rule, Some(mocassin_types::RuleId::new(0)));
}

#[test]
fn a_selectable_count_change_refreshes_dt_for_the_next_cycle_only() {
    let mut job = minimal_job(&[2, 0, 1]);
    // Use the reverse direction at P2 so every mapped start is its representative start; forcing the forward
    // direction into P2 would be a non-equivalent cross-bucket mapping without matching fractional geometry.
    force_directions(&mut job, &[(0, 2, 0), (2, 1, 1), (2, 2, 1)]);
    set_raw_s1_kt(&mut job, 1e-9);
    set_seed(&mut job, seed_with_first_bounded_zero());
    let mut ctx = initialize(job);
    let dt_before = ctx.dt();
    assert_eq!(ctx.pools.selectable_jump_count, 2);

    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    let outcome = engine.run_cycle().expect("cycle");
    assert_eq!(outcome.kind, CycleOutcome::Accepted);
    assert_eq!(outcome.time_advance_s, dt_before);
    assert_eq!(engine.context().pools.selectable_jump_count, 1);
    let dt_after = engine.context().dt();
    assert!(
        (dt_after - 2.0 * dt_before).abs() <= 1e-30,
        "dt before {dt_before}, after {dt_after}"
    );
    assert!((engine.context().time_s() - dt_before).abs() <= 1e-30);
}

#[test]
fn the_compensated_time_sum_matches_the_exact_total_and_beats_the_naive_sum() {
    let mut job = forced_job();
    set_rule_state0(&mut job, 0, &[3, 0, 1]);
    set_rule_state0(&mut job, 1, &[3, 0, 1]);
    set_cap(&mut job, 10.0);
    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    assert_eq!(engine.context().dt(), 0.1);

    let steps: u32 = 100_000;
    for _ in 0..steps {
        let outcome = engine.run_cycle().expect("site-blocked cycle");
        assert_eq!(outcome.kind, CycleOutcome::SiteBlocked);
    }
    let exact = f64::from(steps) * 0.1;
    let mut naive = 0.0_f64;
    for _ in 0..steps {
        naive += 0.1;
    }
    let actual = engine.context().time_s();
    assert!(
        (actual - exact).abs() <= 1e-9,
        "compensated {actual} is not the exact {exact}"
    );
    assert!(
        (actual - exact).abs() < (naive - exact).abs(),
        "compensated {actual} did not beat the naive {naive}"
    );
    assert_eq!(engine.context().counters.cycles, u64::from(steps));
}

#[test]
fn all_six_outcomes_follow_the_documented_counter_time_and_statistics_rows() {
    let cases = build_outcome_cases();

    for (expected, job, time_advances, has_histograms) in cases {
        let mut ctx = initialize(job);
        let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
        let dt = engine.context().dt();
        let before_time = engine.context().time_s();
        let before_cycles = engine.context().counters.cycles;
        let before_mcs = engine.context().counters.mcs;
        let before_counter = engine.context().counters.per_particle[2];

        let outcome = engine.run_cycle().expect("cycle");
        assert_eq!(outcome.kind, expected);
        assert_eq!(outcome.selected.particle, ParticleId::new(2));

        let after = &engine.context().counters;
        assert_eq!(after.cycles, before_cycles + 1);
        assert_eq!(
            after.mcs,
            before_mcs + u64::from(expected == CycleOutcome::Accepted)
        );
        let counter = after.per_particle[2];
        match expected {
            CycleOutcome::Accepted => {
                assert_eq!(counter.success - before_counter.success, 1);
            }
            CycleOutcome::Rejected => {
                assert_eq!(counter.rejected - before_counter.rejected, 1);
            }
            CycleOutcome::Skipped => {
                assert_eq!(counter.skip - before_counter.skip, 1);
            }
            CycleOutcome::SiteBlocked => {
                assert_eq!(counter.blocked - before_counter.blocked, 1);
            }
            CycleOutcome::StartUnstable => {
                assert_eq!(counter.start_unstable - before_counter.start_unstable, 1);
            }
            CycleOutcome::EndUnstable => {
                assert_eq!(counter.end_unstable - before_counter.end_unstable, 1);
            }
        }

        let expected_advance = if time_advances { dt } else { 0.0 };
        assert_eq!(outcome.time_advance_s, expected_advance);
        assert!((engine.context().time_s() - before_time - expected_advance).abs() <= 1e-30);

        match expected {
            CycleOutcome::SiteBlocked => {
                assert_eq!(outcome.rule, None);
                assert_eq!(outcome.energies, None);
            }
            CycleOutcome::Skipped => {
                assert_eq!(outcome.rule, Some(mocassin_types::RuleId::new(0)));
                assert_eq!(outcome.energies, None);
            }
            _ => {
                assert_eq!(outcome.rule, Some(mocassin_types::RuleId::new(0)));
                assert!(outcome.energies.is_some());
            }
        }

        let jump = engine
            .statistics()
            .jump_statistics()
            .expect("jump logging is enabled");
        let histogram_total: u64 = jump
            .iter()
            .map(|s| s.total.bins.iter().sum::<u64>() + s.total.underflow + s.total.overflow)
            .sum();
        let accepted_total: u64 = jump.iter().map(|s| s.accepted_count).sum();
        if has_histograms {
            assert_eq!(histogram_total, 2, "{expected:?}");
            let accepted = matches!(
                expected,
                CycleOutcome::Accepted | CycleOutcome::StartUnstable
            );
            assert_eq!(accepted_total, if accepted { 2 } else { 0 }, "{expected:?}");
        } else {
            assert_eq!(histogram_total, 0, "{expected:?}");
            assert_eq!(accepted_total, 0, "{expected:?}");
        }

        let movement = matches!(
            expected,
            CycleOutcome::Accepted | CycleOutcome::StartUnstable
        );
        let stats = engine.statistics();
        if movement {
            assert_eq!(stats.global()[1][0], 0.5);
            assert_eq!(stats.global()[0][0], -0.5);
            assert_eq!(stats.mobile()[0][0], 0.5);
            assert_eq!(stats.mobile()[1][0], -0.5);
            assert_eq!(stats.static_()[1][0], 0.5);
            assert_eq!(stats.static_()[6][0], -0.5);
        } else {
            assert!(stats.global().iter().all(|value| *value == [0.0; 3]));
            assert!(stats.mobile().iter().all(|value| *value == [0.0; 3]));
            assert!(stats.static_().iter().all(|value| *value == [0.0; 3]));
        }

        if matches!(
            expected,
            CycleOutcome::Accepted | CycleOutcome::StartUnstable
        ) {
            let error = engine
                .run_cycle()
                .expect_err("the committed transition emptied the pool");
            assert_eq!(error.exit_code().code(), 12);
        }
    }
}

fn build_outcome_cases() -> Vec<(CycleOutcome, mocassin_types::JobPackage, bool, bool)> {
    let mut accepted = forced_job();
    set_raw_s1_kt(&mut accepted, 1e-9);

    let mut rejected = forced_job();
    set_raw_s1_kt(&mut rejected, 50.0);

    let mut skipped = forced_job();
    set_rule_frequency(&mut skipped, 0, 0.0);
    set_cap(&mut skipped, 1.0);

    let mut blocked = forced_job();
    set_rule_state0(&mut blocked, 0, &[3, 0, 1]);
    set_rule_state0(&mut blocked, 1, &[3, 0, 1]);

    let mut start_unstable = forced_job();
    set_conf_kt(&mut start_unstable, -2.0);

    let mut end_unstable = forced_job();
    set_conf_kt(&mut end_unstable, 2.0);

    vec![
        (CycleOutcome::Accepted, accepted, true, true),
        (CycleOutcome::Rejected, rejected, true, true),
        (CycleOutcome::Skipped, skipped, true, false),
        (CycleOutcome::SiteBlocked, blocked, true, false),
        (CycleOutcome::StartUnstable, start_unstable, false, true),
        (CycleOutcome::EndUnstable, end_unstable, true, true),
    ]
}

#[test]
fn the_frequency_precheck_uses_one_draw_and_deterministic_removes_it() {
    let mut job = forced_job();
    set_rule_frequency(&mut job, 0, 0.0);
    set_cap(&mut job, 1.0);
    set_conf_kt(&mut job, -2.0);

    let mut precheck_ctx = initialize(job.clone());
    let selectable = u32::try_from(precheck_ctx.pools.selectable_jump_count).expect("u32");
    let before = precheck_ctx.rng.export_state();
    let mut reference = Rng::from_state(&before).expect("restore");
    let _ = reference.next_bounded(selectable);
    let _ = reference.next_f64();
    let expected_after_precheck = reference.export_state();

    let mut precheck_engine =
        KmcEngine::new(&mut precheck_ctx, KmcOptions::default()).expect("engine");
    let outcome = precheck_engine.run_cycle().expect("cycle");
    assert_eq!(outcome.kind, CycleOutcome::Skipped);
    assert_eq!(
        precheck_engine.context().rng.export_state(),
        expected_after_precheck
    );
    assert_eq!(precheck_engine.context().counters.per_particle[2].skip, 1);
    assert_eq!(precheck_engine.context().dt(), 1.0);

    let mut deterministic_job = job.clone();
    set_flags(
        &mut deterministic_job,
        SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::DETERMINISTIC),
    );
    let mut deterministic_ctx = initialize(deterministic_job);
    let before = deterministic_ctx.rng.export_state();
    let mut reference = Rng::from_state(&before).expect("restore");
    let _ = reference.next_bounded(selectable);
    let expected_deterministic = reference.export_state();
    let mut engine = KmcEngine::new(&mut deterministic_ctx, KmcOptions::default())
        .expect("deterministic engine");
    let outcome = engine.run_cycle().expect("cycle");
    assert_eq!(outcome.kind, CycleOutcome::StartUnstable);
    assert_eq!(engine.context().rng.export_state(), expected_deterministic);
    assert_eq!(engine.context().counters.per_particle[2].start_unstable, 1);

    let mut option_off_ctx = initialize(job);
    let before = option_off_ctx.rng.export_state();
    let mut reference = Rng::from_state(&before).expect("restore");
    let _ = reference.next_bounded(selectable);
    let expected_option_off = reference.export_state();
    let mut engine = KmcEngine::new(
        &mut option_off_ctx,
        KmcOptions {
            frequency_precheck: false,
            ..KmcOptions::default()
        },
    )
    .expect("precheck-off engine");
    let outcome = engine.run_cycle().expect("cycle");
    assert_eq!(outcome.kind, CycleOutcome::StartUnstable);
    assert_eq!(engine.context().rng.export_state(), expected_option_off);
}

#[test]
fn no_jump_logging_allocates_no_histograms_but_trackers_still_update() {
    let mut job = forced_job();
    set_raw_s1_kt(&mut job, 1e-9);
    set_flags(
        &mut job,
        SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::NO_JUMP_LOGGING),
    );
    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("engine");
    assert!(engine.statistics().jump_statistics().is_none());

    let outcome = engine.run_cycle().expect("cycle");
    assert_eq!(outcome.kind, CycleOutcome::Accepted);
    assert_eq!(engine.statistics().global()[1][0], 0.5);
    assert_eq!(engine.statistics().global()[0][0], -0.5);
    assert_eq!(engine.statistics().mobile()[0][0], 0.5);
    assert_eq!(engine.context().counters.mcs, 1);
}

#[test]
fn the_fast_exponential_flag_changes_an_acceptance_decision_at_the_boundary() {
    let barrier = 1.0;
    let p_fast = acceptance_exponential(barrier, true);
    let p_slow = acceptance_exponential(barrier, false);
    assert_ne!(p_fast, p_slow);
    assert_eq!(p_slow, (-barrier).exp());

    let seed = seed_with_draw_between(p_fast, p_slow);
    let draw = acceptance_draw(seed);
    assert!(draw > p_fast.min(p_slow) && draw < p_fast.max(p_slow));

    let mut fast_job = forced_job();
    set_raw_s1_kt(&mut fast_job, barrier);
    set_seed(&mut fast_job, seed);
    set_flags(
        &mut fast_job,
        SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::USE_FAST_EXP),
    );
    let mut slow_job = fast_job.clone();
    set_flags(&mut slow_job, SolverJobFlags::KMC_SIMULATION);

    let mut fast_ctx = initialize(fast_job);
    let mut fast_engine = KmcEngine::new(&mut fast_ctx, KmcOptions::default()).expect("fast");
    let fast_outcome = fast_engine.run_cycle().expect("cycle");

    let mut slow_ctx = initialize(slow_job);
    let mut slow_engine = KmcEngine::new(&mut slow_ctx, KmcOptions::default()).expect("slow");
    let slow_outcome = slow_engine.run_cycle().expect("cycle");

    let fast_accepts = draw <= p_fast;
    let slow_accepts = draw <= p_slow;
    assert_ne!(fast_accepts, slow_accepts);
    assert_eq!(
        fast_outcome.kind,
        if fast_accepts {
            CycleOutcome::Accepted
        } else {
            CycleOutcome::Rejected
        }
    );
    assert_eq!(
        slow_outcome.kind,
        if slow_accepts {
            CycleOutcome::Accepted
        } else {
            CycleOutcome::Rejected
        }
    );
}

#[test]
fn the_statistics_cap_and_jump_log_max_ev_are_validated_before_allocation() {
    let mut ctx = initialize(forced_job());
    let error = match KmcEngine::new(
        &mut ctx,
        KmcOptions {
            max_statistics_bytes: 1,
            ..KmcOptions::default()
        },
    ) {
        Ok(_) => panic!("a one-byte cap is too small"),
        Err(error) => error,
    };
    assert_eq!(error.exit_code().code(), 12);
    assert!(matches!(
        error,
        KmcError::Context(ContextError::LimitExceeded {
            what: "KMC statistics bytes",
            ..
        })
    ));

    let mut ctx = initialize(forced_job());
    let engine = KmcEngine::new(
        &mut ctx,
        KmcOptions {
            jump_log_max_ev: 10.0,
            ..KmcOptions::default()
        },
    )
    .expect("engine");
    let jump = engine.statistics().jump_statistics().expect("jump logging");
    assert_eq!(jump[0].total.max_ev, 10.0);
    assert_eq!(jump[0].total.inverse_step, 100.0);

    let mut ctx = initialize(forced_job());
    let error = match KmcEngine::new(
        &mut ctx,
        KmcOptions {
            jump_log_max_ev: f64::NAN,
            ..KmcOptions::default()
        },
    ) {
        Ok(_) => panic!("NaN is not a histogram edge"),
        Err(error) => error,
    };
    assert_eq!(error.exit_code().code(), 12);

    let mut ctx = initialize(forced_job());
    let error = match KmcEngine::new(
        &mut ctx,
        KmcOptions {
            jump_log_max_ev: f64::MIN_POSITIVE,
            ..KmcOptions::default()
        },
    ) {
        Ok(_) => panic!("a subnormal edge has no finite bin width"),
        Err(error) => error,
    };
    assert_eq!(error.exit_code().code(), 12);

    let mut ctx = initialize(forced_job());
    let tracker_bytes = 3 * size_of::<Vec<[f64; 3]>>() as u64
        + (u64::from(ctx.trackers.global_tracker_count)
            + u64::from(ctx.trackers.mobile_count())
            + u64::from(ctx.trackers.static_tracker_count))
            * size_of::<[f64; 3]>() as u64;
    let error = match KmcEngine::new(
        &mut ctx,
        KmcOptions {
            max_statistics_bytes: tracker_bytes,
            jump_logging: true,
            ..KmcOptions::default()
        },
    ) {
        Ok(_) => panic!("the histogram term is over the cap"),
        Err(error) => error,
    };
    assert_eq!(error.exit_code().code(), 12);

    let mut ctx = initialize(forced_job());
    let engine = KmcEngine::new(
        &mut ctx,
        KmcOptions {
            max_statistics_bytes: tracker_bytes,
            jump_logging: false,
            ..KmcOptions::default()
        },
    )
    .expect("without histograms the tracker bytes fit");
    assert!(engine.statistics().jump_statistics().is_none());
}

#[test]
fn the_optional_trace_records_the_pre_draw_state_and_the_cycle() {
    let mut job = forced_job();
    set_raw_s1_kt(&mut job, 1e-9);
    let mut ctx = initialize(job);
    let before = ctx.rng.export_state();
    let mut trace = RecordingTrace::default();
    let outcome = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                trace: Some(&mut trace),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine.run_cycle().expect("cycle")
    };

    assert_eq!(trace.entries.len(), 1);
    let entry = &trace.entries[0];
    assert_eq!(entry.rng_before, before);
    assert_eq!(entry.selected, outcome.selected);
    assert_eq!(entry.rule, outcome.rule);
    assert_eq!(entry.energies, outcome.energies);
    assert_eq!(entry.outcome, outcome.kind);
    assert_eq!(entry.time_advance_s, outcome.time_advance_s);
    assert_eq!(entry.mcs, 1);
}

#[test]
fn the_engine_rejects_a_resumed_context_without_the_resume_payload() {
    let fresh = initialize(forced_job());
    let resume = ResumeState {
        phase: ResumePhase::Run,
        model_signature: fresh.job.model.signature.clone(),
        seed_hash: mocassin_rng::seed_hash(&fresh.job.seed),
        job_id: fresh.job.job_id,
        kind: fresh.job.kind,
        lattice_size: fresh.job.lattice.lattice_size,
        position_count: fresh.job.lattice.position_count,
        particle_count: fresh.dimensions.pc(),
        particles: fresh.lattice.particles().to_vec(),
        counters: fresh.counters.per_particle.clone(),
        cycles: fresh.counters.cycles,
        mcs: fresh.counters.mcs,
        simulated_time_s: fresh.time_s,
        normalization: NormalizationState {
            k_fix: fresh.normalization.k_fix,
            k_auto: fresh.normalization.k_auto,
            raw_max: fresh.normalization.raw_max,
            k_norm: fresh.normalization.k_norm,
        },
        rng_state: fresh.rng.export_state(),
        state_flags: 0,
        mobile_positions: Some(fresh.mobile_positions().to_vec()),
    };
    let options = ContextOptions {
        resume: Some(resume),
        ..ContextOptions::default()
    };
    let mut resumed = match SimulationContext::initialize(fresh.job.clone(), &options, None)
        .expect("the direct resume initializes")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("a Run state is not completed"),
    };
    let error = match KmcEngine::new(&mut resumed, KmcOptions::default()) {
        Ok(_) => panic!("a resumed context needs the resume payload"),
        Err(error) => error,
    };
    assert_eq!(error.exit_code().code(), 12);
}

#[test]
fn the_real_populated_and_ceria_packages_run_short_cycles() {
    let mut ctx = initialize(populated_kmc());
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("populated engine");
    for _ in 0..10 {
        let outcome = engine.run_cycle().expect("populated cycle");
        assert!(outcome.time_advance_s.is_finite());
    }
    assert_eq!(engine.context().counters.cycles, 10);
    assert!(engine.context().time_s().is_finite());

    let mut ctx = initialize(ceria());
    let mut engine = KmcEngine::new(&mut ctx, KmcOptions::default()).expect("ceria engine");
    for _ in 0..5 {
        let outcome = engine.run_cycle().expect("ceria cycle");
        assert!(outcome.time_advance_s.is_finite());
    }
    assert_eq!(engine.context().counters.cycles, 5);
    assert!(engine.context().time_s().is_finite());
    assert!(engine.statistics().jump_statistics().is_none());
}

#[test]
fn cluster_at_unstable_centre_contributes_to_raw_s1_barriers_and_edge_histogram() {
    let mut job = cluster_only_job(&[2, 1, 1]);
    let model = Arc::make_mut(&mut job.model);
    // The populated cluster is centred at the unstable midpoint P1. Give the S1 particle2 site row
    // 1 eV and every cluster code 1 eV so raw S1 must be (1 + 1) eV, not the site+pair-only 1 eV.
    model.energy.defect_background[4 + 2] = 1.0;
    model.energy.cluster_tables[0].energies.fill(1.0);
    model.transitions.rules[0].state0 = state_code(&[2, 1, 1]);
    model.transitions.rules[0].state1 = state_code(&[0, 2, 0]);
    model.transitions.rules[0].state2 = state_code(&[1, 1, 2]);
    force_direction(&mut job, 0, 0, 2);

    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(
        &mut ctx,
        KmcOptions {
            frequency_precheck: false,
            jump_logging: true,
            ..KmcOptions::default()
        },
    )
    .expect("engine");
    let outcome = engine.run_cycle().expect("cycle");
    assert_eq!(outcome.kind, CycleOutcome::Rejected);
    let energies = outcome.energies.expect("energies evaluate");
    let expected = 2.0 * engine.context().ev_to_kt();
    assert!(
        (energies.raw_s1() - expected).abs() <= 1e-12 * (1.0 + expected),
        "raw_s1 {} expected {expected}, s0 {} s2 {} s1 {}",
        energies.raw_s1(),
        energies.s0,
        energies.s2,
        energies.s1
    );
    assert!((energies.barrier_forward - expected).abs() <= 1e-12 * (1.0 + expected));
    assert!((energies.barrier_backward - expected).abs() <= 1e-12 * (1.0 + expected));

    let statistics = engine.statistics().jump_statistics().expect("jump logging");
    let entries: Vec<_> = statistics
        .iter()
        .filter(|entry| {
            entry.edge.bins.iter().sum::<u64>() + entry.edge.underflow + entry.edge.overflow == 1
        })
        .collect();
    assert_eq!(
        entries.len(),
        2,
        "the rejected attempt logs one edge value in each of the rule's two global trackers"
    );
    for entry in entries {
        assert_eq!(
            entry.edge.bins[399..=400].iter().sum::<u64>(),
            1,
            "2 eV on the default [0, 5) eV histogram lands at bin 400"
        );
        assert_eq!(entry.accepted_count, 0);
        let total =
            entry.total.bins.iter().sum::<u64>() + entry.total.underflow + entry.total.overflow;
        assert_eq!(total, 1, "the total barrier is also 2 eV");
    }
}
