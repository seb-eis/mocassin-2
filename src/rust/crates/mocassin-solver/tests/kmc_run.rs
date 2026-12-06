// SPDX-License-Identifier: MIT

//! Acceptance tests for the Step 16 slice-2 KMC run orchestration.

mod support;

use std::sync::atomic::AtomicBool;
use std::time::Duration;

use mocassin_solver::kmc::{KmcAbort, KmcEngine, KmcError, KmcOptions, KmcPhase, StatePhase};
use mocassin_types::{ExitCode, SolverJobFlags};

use support::initialize;
use support::kmc::{
    ManualClock, NoopStateSink, RecordingProgress, RecordingStateSink, RecordingTrace,
    enable_prerun, minimal_job, reversible_pair_job, seed_with_accepts_in_attempts, set_flags,
    set_rule_transport, set_seed,
};

fn run_options<'a>() -> KmcOptions<'a> {
    KmcOptions {
        frequency_precheck: false,
        ..KmcOptions::default()
    }
}

fn approx(actual: f64, expected: f64, tolerance: f64) {
    assert!(
        (actual - expected).abs() <= tolerance,
        "expected {expected}, got {actual}"
    );
}

#[test]
fn pre_run_below_one_hundred_cycles_uses_a_one_cycle_chunk_and_completes() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 1);
    job.settings.target_mcsp = 100;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(summary.phase, KmcPhase::Main);
    assert_eq!(summary.goals.pre_run, 2);
    assert_eq!(summary.goals.initial_total, 300);
    assert_eq!(summary.goals.total, 300);
    let prerun: Vec<_> = sink
        .writes
        .iter()
        .filter(|write| write.phase == StatePhase::Prerun)
        .collect();
    assert_eq!(prerun.len(), 2);
    assert!(
        prerun
            .iter()
            .all(|write| !write.is_final && write.reason == "prerun")
    );
    let final_write = sink.writes.last().expect("final write");
    assert_eq!(final_write.phase, StatePhase::Main);
    assert_eq!(final_write.reason, "completed");
    assert!(final_write.is_final);
}

#[test]
fn the_pre_run_writes_one_checkpoint_per_attempt_chunk_at_a_known_mixed_rate() {
    let seed = seed_with_accepts_in_attempts(12, 5, 0.5);
    let mut job = reversible_pair_job(std::f64::consts::LN_2);
    enable_prerun(&mut job, 100);
    job.settings.target_mcsp = 100;
    set_seed(&mut job, seed);
    let mut ctx = initialize(job);
    // Keep the normalization fixed at 1 so the known p = 0.5 window survives the chunk recomputation.
    ctx.normalization.raw_max = 1.0;
    ctx.normalization.k_auto = 1.0;
    ctx.normalization.k_norm = ctx.normalization.k_fix;
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(6);
    let clock = ManualClock::default();
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Cancelled);
    assert_eq!(summary.phase, KmcPhase::Prerun);
    assert_eq!(summary.exit_code().code(), 15);
    let prerun: Vec<_> = sink
        .writes
        .iter()
        .filter(|write| write.phase == StatePhase::Prerun && !write.is_final)
        .collect();
    assert_eq!(prerun.len(), 6);
    assert_eq!(prerun.last().expect("checkpoint").cycles, 12);
    assert_eq!(prerun.last().expect("checkpoint").mcs, 5);
    assert_eq!(sink.writes.last().expect("final").reason, "cancelled");
}

#[test]
fn rejected_cycles_do_not_advance_pre_run_mcs() {
    let mut job = reversible_pair_job(1000.0);
    enable_prerun(&mut job, 100);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(3);
    let clock = ManualClock::default();
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Cancelled);
    assert_eq!(summary.phase, KmcPhase::Prerun);
    let prerun: Vec<_> = sink
        .writes
        .iter()
        .filter(|write| write.phase == StatePhase::Prerun && !write.is_final)
        .collect();
    assert_eq!(prerun.len(), 3);
    assert_eq!(
        prerun
            .iter()
            .map(|write| (write.mcs, write.cycles))
            .collect::<Vec<_>>(),
        vec![(0, 2), (0, 4), (0, 6)]
    );
    assert_eq!(sink.writes.last().expect("final").reason, "cancelled");
}

#[test]
fn a_fully_accepted_pre_run_writes_one_checkpoint_per_chunk() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 100);
    job.settings.target_mcsp = 100;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    let prerun_count = sink
        .writes
        .iter()
        .filter(|write| write.phase == StatePhase::Prerun && !write.is_final)
        .count();
    assert_eq!(prerun_count, 100);
    assert_eq!(sink.writes.last().expect("final").reason, "completed");
}

#[test]
fn the_pre_run_reset_zeroes_per_particle_state_and_preserves_cumulative_totals() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 10);
    job.settings.target_mcsp = 100;
    job.settings.write_out_count = 179;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let clock = ManualClock::new(Duration::ZERO);
    let cancel = AtomicBool::new(false);
    let mut progress = RecordingProgress::with_clock(&clock, &[]);
    for _ in 0..21 {
        progress.advances.push_back(Duration::from_secs(1));
    }
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(21);
    let mut trace = RecordingTrace::default();
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                trace: Some(&mut trace),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Cancelled);
    let prerun: Vec<_> = sink
        .writes
        .iter()
        .filter(|write| write.phase == StatePhase::Prerun && !write.is_final)
        .collect();
    assert_eq!(prerun.len(), 20);
    let last_prerun = prerun.last().expect("last pre-run checkpoint");
    assert_eq!(last_prerun.mcs, 20);
    assert_eq!(last_prerun.cycles, 20);
    let main = sink
        .writes
        .iter()
        .find(|write| write.phase == StatePhase::Main && !write.is_final)
        .expect("first main intermediate");
    assert_eq!(main.mcs, 23);
    assert_eq!(main.cycles, 23);
    assert_eq!(main.histogram_total, 6);
    assert!(main.time_s > 0.0);
    let main_steps: f64 = trace
        .entries
        .iter()
        .rev()
        .take(3)
        .map(|entry| entry.time_advance_s)
        .sum();
    approx(main.time_s, main_steps, 1e-15);
    assert!(main.time_s < last_prerun.time_s + 1.0);
    assert!(main.mcs > summary.goals.pre_run);
    assert!(summary.final_state_written);
}

#[test]
fn the_pre_run_overshoot_is_added_to_the_total_exactly_once() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 100);
    job.settings.target_mcsp = 100;
    let mut ctx = initialize(job);
    ctx.counters.mcs = 199;
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.goals.total, 401);
    let last_prerun_mcs = progress
        .entries
        .iter()
        .take_while(|entry| entry.phase == KmcPhase::Prerun)
        .last()
        .expect("pre-run progress")
        .mcs;
    assert_eq!(last_prerun_mcs, 201);
    assert_eq!(summary.abort, KmcAbort::Completed);
    assert!(summary.mcs >= 401 && summary.mcs <= 401 + summary.goals.cycles_per_block);
}

#[test]
fn raw_max_converges_and_k_norm_is_stable() {
    let mut job = reversible_pair_job(1.0);
    enable_prerun(&mut job, 10);
    job.settings.target_mcsp = 100;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    let expected = mocassin_solver::energy::acceptance_exponential(1.0, false);
    let prerun: Vec<_> = sink
        .writes
        .iter()
        .filter(|write| write.phase == StatePhase::Prerun && !write.is_final)
        .collect();
    assert!(!prerun.is_empty());
    assert!(prerun.last().expect("last pre-run checkpoint").mcs >= 20);
    approx(prerun[0].raw_max, expected, 1e-12);
    assert!(
        prerun
            .windows(2)
            .all(|pair| pair[1].raw_max >= pair[0].raw_max)
    );
    approx(summary.raw_max, expected, 1e-12);
    approx(summary.k_auto, 1.0 / expected, 1e-12);
    approx(summary.k_norm, summary.k_fix * summary.k_auto, 1e-12);
    assert_eq!(summary.abort, KmcAbort::Completed);
}

#[test]
fn a_forward_raw_above_one_returns_before_updating_raw_max() {
    let mut job = reversible_pair_job(1.0);
    enable_prerun(&mut job, 1);
    job.settings.electric_field_vm = 1e11;
    job.settings.electric_field_direction = [1.0, 0.0, 0.0];
    set_rule_transport(&mut job, 0, [1.0, 0.0, 0.0]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let mut trace = RecordingTrace::default();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(1);
    let clock = ManualClock::default();
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                trace: Some(&mut trace),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.phase, KmcPhase::Prerun);
    assert_eq!(summary.abort, KmcAbort::Cancelled);
    let first = trace.entries.first().expect("first traced cycle");
    assert_eq!(first.outcome, mocassin_solver::kmc::CycleOutcome::Accepted);
    let energies = first
        .energies
        .expect("the early-return cycle was energy-evaluated");
    assert!(
        energies.barrier_forward < 0.0,
        "expected a negative with-field forward barrier, got {}",
        energies.barrier_forward
    );
    let checkpoint = sink.writes.first().expect("checkpoint");
    assert_eq!(checkpoint.mcs, 1);
    assert_eq!(checkpoint.cycles, 1);
    assert_eq!(checkpoint.raw_max, 0.0);
    assert_eq!(checkpoint.k_auto, 1.0);
    assert_eq!(sink.writes.last().expect("final").raw_max, 0.0);
}

#[test]
fn a_pre_seeded_completed_context_returns_already_completed_without_writing() {
    let mut ctx = initialize(minimal_job(&[2, 0, 1]));
    ctx.counters.mcs = ctx.goals.total;
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::AlreadyCompleted);
    assert_eq!(summary.phase, KmcPhase::Main);
    assert_eq!(summary.exit_code().code(), 18);
    assert!(!summary.final_state_written);
    assert!(sink.writes.is_empty());
    assert!(progress.entries.is_empty());
    assert_eq!(progress.finished, Some(summary));
}

#[test]
fn the_summary_maps_every_abort_to_its_exit_code() {
    assert_eq!(KmcAbort::Completed.exit_code().code(), 0);
    assert_eq!(KmcAbort::AlreadyCompleted.exit_code().code(), 18);
    assert_eq!(KmcAbort::TimeLimit.exit_code().code(), 14);
    assert_eq!(KmcAbort::RateLimit.exit_code().code(), 14);
    assert_eq!(KmcAbort::Cancelled.exit_code().code(), 15);
    let sink_error = KmcError::StateSink(mocassin_solver::kmc::StateSinkError::new("disk"));
    assert_eq!(sink_error.exit_code().code(), 16);
    assert_eq!(ExitCode::Cancelled.code(), 15);
}

#[test]
fn completion_wins_over_timeout() {
    let mut job = completion_job();
    job.settings.time_limit_s = Some(5);
    let mut ctx = initialize(job);
    ctx.counters.mcs = 196;
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::with_clock(&clock, &[Duration::from_secs(10)]);
    let mut sink = RecordingStateSink::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(summary.phase, KmcPhase::Main);
    assert_eq!(summary.exit_code().code(), 0);
    assert!(summary.final_state_written);
    let final_write = sink.writes.last().expect("final write");
    assert_eq!(final_write.reason, "completed");
    assert!(final_write.is_final);
    assert_eq!(progress.entries.len(), 2);
    approx(progress.entries[1].elapsed_s, 10.0, 1e-12);
}

#[test]
fn cancellation_wins_over_completion() {
    let job = completion_job();
    let mut ctx = initialize(job);
    ctx.counters.mcs = 196;
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::new();
    let mut sink = RecordingStateSink::default();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(2);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Cancelled);
    assert_eq!(summary.phase, KmcPhase::Main);
    assert_eq!(summary.exit_code().code(), 15);
    assert_eq!(summary.mcs, 200);
    let final_write = sink.writes.last().expect("final write");
    assert_eq!(final_write.reason, "cancelled");
    assert!(final_write.is_final);
}

#[test]
fn the_time_limit_aborts_after_one_second_with_at_most_one_block_overshoot() {
    let mut job = completion_job();
    job.settings.time_limit_s = Some(5);
    let mut ctx = initialize(job);
    let clock = ManualClock::default();
    let mut progress =
        RecordingProgress::with_clock(&clock, &[Duration::from_secs(1), Duration::from_secs(6)]);
    let mut sink = RecordingStateSink::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::TimeLimit);
    assert_eq!(summary.phase, KmcPhase::Main);
    assert_eq!(summary.exit_code().code(), 14);
    assert_eq!(summary.mcs, 6);
    approx(summary.wall_time_s, 7.0, 1e-12);
    assert!(summary.wall_time_s <= 5.0 + 6.0);
    assert_eq!(progress.entries.len(), 3);
    assert_eq!(sink.writes.last().expect("final").reason, "timeLimit");
}

#[test]
fn the_rate_limit_uses_cumulative_mcs_over_the_run_wide_clock() {
    let seed = seed_with_accepts_in_attempts(4, 2, 0.5);
    let mut first_job = reversible_pair_job(std::f64::consts::LN_2);
    first_job.settings.target_mcsp = 100;
    set_seed(&mut first_job, seed);
    let mut first_ctx = initialize(first_job);
    first_ctx.normalization.raw_max = 1.0;
    first_ctx.normalization.k_auto = 1.0;
    first_ctx.normalization.k_norm = first_ctx.normalization.k_fix;
    let first_clock = ManualClock::default();
    let mut first_progress = RecordingProgress::with_clock(&first_clock, &[Duration::from_secs(1)]);
    let first_cancel = AtomicBool::new(false);
    first_progress.cancel = Some(&first_cancel);
    first_progress.cancel_on = Some(2);
    let first_summary = {
        let mut engine = KmcEngine::new(&mut first_ctx, run_options()).expect("engine");
        engine
            .run(
                &first_cancel,
                &mut first_progress,
                &mut NoopStateSink,
                &first_clock,
            )
            .expect("first run")
    };
    assert_eq!(first_summary.abort, KmcAbort::Cancelled);
    assert_eq!(first_summary.mcs, 2);
    assert_eq!(first_summary.cycles, 4);
    approx(first_summary.wall_time_s, 1.0, 1e-12);
    approx(first_summary.mcs_rate, 2.0, 1e-12);
    approx(first_summary.cycle_rate, 4.0, 1e-12);

    let mut second_job = reversible_pair_job(std::f64::consts::LN_2);
    second_job.settings.target_mcsp = 100;
    second_job.settings.min_success_rate = Some(3.0);
    set_seed(&mut second_job, seed);
    let mut second_ctx = initialize(second_job);
    second_ctx.normalization.raw_max = 1.0;
    second_ctx.normalization.k_auto = 1.0;
    second_ctx.normalization.k_norm = second_ctx.normalization.k_fix;
    let second_clock = ManualClock::default();
    let mut second_progress =
        RecordingProgress::with_clock(&second_clock, &[Duration::from_secs(1)]);
    let second_cancel = AtomicBool::new(false);
    let mut second_sink = RecordingStateSink::default();
    let second_summary = {
        let mut engine = KmcEngine::new(&mut second_ctx, run_options()).expect("engine");
        engine
            .run(
                &second_cancel,
                &mut second_progress,
                &mut second_sink,
                &second_clock,
            )
            .expect("second run")
    };
    assert_eq!(second_summary.abort, KmcAbort::RateLimit);
    assert_eq!(second_summary.phase, KmcPhase::Main);
    assert_eq!(second_summary.exit_code().code(), 14);
    assert_eq!(second_summary.mcs, 2);
    assert_eq!(second_summary.cycles, 4);
    assert_eq!(
        second_sink.writes.last().expect("final").reason,
        "rateLimit"
    );
}

#[test]
fn the_eta_uses_cumulative_mcs_over_the_run_wide_clock() {
    let seed = seed_with_accepts_in_attempts(4, 2, 0.5);
    let mut job = reversible_pair_job(std::f64::consts::LN_2);
    job.settings.target_mcsp = 100;
    set_seed(&mut job, seed);
    let mut ctx = initialize(job);
    ctx.normalization.raw_max = 1.0;
    ctx.normalization.k_auto = 1.0;
    ctx.normalization.k_norm = ctx.normalization.k_fix;
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::with_clock(&clock, &[Duration::from_secs(1)]);
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(2);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut NoopStateSink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Cancelled);
    for entry in &progress.entries {
        let expected = if entry.mcs_rate > 0.0 {
            Some((entry.goal as f64 - entry.mcs as f64) / entry.mcs_rate)
        } else {
            None
        };
        match (entry.eta_s, expected) {
            (Some(actual), Some(expected)) => approx(actual, expected, 1e-12),
            (None, None) => {}
            other => panic!("unexpected eta: {other:?}"),
        }
    }
}

#[test]
fn progress_and_finish_are_emitted_with_the_documented_fields() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 10);
    job.settings.target_mcsp = 100;
    let mut ctx = initialize(job);
    let clock = ManualClock::new(Duration::ZERO);
    let mut progress = RecordingProgress::with_clock(&clock, &[]);
    for _ in 0..30 {
        progress.advances.push_back(Duration::from_secs(1));
    }
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut NoopStateSink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(progress.finished, Some(summary));
    assert!(!progress.entries.is_empty());
    let last = progress.entries.last().expect("last progress");
    assert_eq!(last.phase, KmcPhase::Main);
    assert_eq!(last.goal, summary.goals.total);
    assert!(last.mcs_rate.is_finite());
    assert!(last.cycle_rate.is_finite());
    assert!(last.k_norm.is_finite());
    assert!(last.raw_max.is_finite());
}

#[test]
fn the_pre_run_does_not_bias_the_rate_or_eta() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 10);
    job.settings.target_mcsp = 100;
    let mut ctx = initialize(job);
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::with_clock(&clock, &[]);
    for _ in 0..200 {
        progress.advances.push_back(Duration::from_secs(1));
    }
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut NoopStateSink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    let first_main = progress
        .entries
        .iter()
        .find(|entry| entry.phase == KmcPhase::Main)
        .expect("first main progress");
    assert!(first_main.mcs >= summary.goals.pre_run);
    assert!(first_main.elapsed_s >= 20.0);
    approx(
        first_main.mcs_rate,
        first_main.mcs as f64 / first_main.elapsed_s,
        1e-12,
    );
    approx(
        first_main.eta_s.expect("eta"),
        (first_main.goal as f64 - first_main.mcs as f64) / first_main.mcs_rate,
        1e-12,
    );
}

#[test]
fn the_eta_is_signed_when_the_pre_run_overshoots() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 100);
    job.settings.target_mcsp = 100;
    let mut ctx = initialize(job);
    ctx.counters.mcs = 197;
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::with_clock(&clock, &[Duration::from_secs(1)]);
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(2);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut NoopStateSink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Cancelled);
    assert_eq!(progress.entries.len(), 2);
    let overshoot = &progress.entries[1];
    assert_eq!(overshoot.phase, KmcPhase::Prerun);
    assert_eq!(overshoot.mcs, 201);
    assert_eq!(overshoot.goal, 200);
    approx(overshoot.elapsed_s, 1.0, 1e-12);
    approx(overshoot.mcs_rate, 201.0, 1e-12);
    approx(overshoot.eta_s.expect("eta"), -1.0 / 201.0, 1e-15);
}

#[test]
fn no_saving_suppresses_every_write_but_keeps_progress_and_statistics() {
    let mut job = reversible_pair_job(1e-16);
    // Set NO_SAVING first, then add USE_PRERUN: `set_flags` replaces the whole flag word.
    set_flags(
        &mut job,
        SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::NO_SAVING),
    );
    enable_prerun(&mut job, 10);
    job.settings.target_mcsp = 100;
    job.settings.write_out_count = 3;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, run_options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert!(!summary.final_state_written);
    assert!(sink.writes.is_empty());
    assert_eq!(progress.finished, Some(summary));
    assert!(
        progress
            .entries
            .iter()
            .any(|entry| entry.phase == KmcPhase::Prerun)
    );
    assert!(
        progress
            .entries
            .iter()
            .any(|entry| entry.phase == KmcPhase::Main)
    );
    assert!(summary.cycles > 0);
    assert!(summary.mcs >= summary.goals.total);
    assert!(summary.simulated_time_s > 0.0);
}

fn completion_job() -> mocassin_types::JobPackage {
    let mut job = reversible_pair_job(1e-16);
    job.settings.target_mcsp = 100;
    job
}

#[test]
fn the_dual_dof_flag_doubles_the_run_time_step() {
    let mut single = reversible_pair_job(1e-16);
    single.settings.target_mcsp = 100;
    let mut dual = single.clone();
    set_flags(
        &mut dual,
        SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::USE_DUAL_DOF_CORRECTION),
    );
    let mut single_ctx = initialize(single);
    let mut dual_ctx = initialize(dual);
    let mut single_engine = KmcEngine::new(&mut single_ctx, run_options()).expect("single");
    let mut dual_engine = KmcEngine::new(&mut dual_ctx, run_options()).expect("dual");
    let single_outcome = single_engine.run_cycle().expect("single cycle");
    let dual_outcome = dual_engine.run_cycle().expect("dual cycle");
    approx(
        dual_outcome.time_advance_s,
        2.0 * single_outcome.time_advance_s,
        1e-30,
    );
}
