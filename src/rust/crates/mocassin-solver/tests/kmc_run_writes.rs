// SPDX-License-Identifier: MIT

//! Acceptance tests for the Step 16 slice-2 state-write decision points.

mod support;

use std::sync::atomic::AtomicBool;
use std::time::Duration;

use mocassin_solver::kmc::{KmcAbort, KmcEngine, KmcError, KmcOptions, KmcPhase, StatePhase};
use mocassin_types::JobPackage;

use support::initialize;
use support::kmc::{
    FailOn, FailingStateSink, ManualClock, RecordingProgress, RecordingStateSink, enable_prerun,
    force_direction, minimal_job, reversible_pair_job, seed_with_accepts_in_attempts,
    set_raw_s1_kt, set_seed,
};

fn options<'a>() -> KmcOptions<'a> {
    KmcOptions {
        frequency_precheck: false,
        ..KmcOptions::default()
    }
}

fn completion_job() -> JobPackage {
    let mut job = reversible_pair_job(1e-16);
    job.settings.target_mcsp = 100;
    job
}

fn count_reason(writes: &[support::kmc::RecordedWrite], reason: &str) -> usize {
    writes.iter().filter(|write| write.reason == reason).count()
}

#[test]
fn write_out_count_zero_writes_only_the_final_state() {
    let mut job = completion_job();
    job.settings.write_out_count = 0;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(sink.writes.len(), 1);
    let write = &sink.writes[0];
    assert_eq!(write.phase, StatePhase::Main);
    assert_eq!(write.reason, "completed");
    assert!(write.is_final);
    assert!(summary.final_state_written);
}

#[test]
fn write_out_count_n_writes_n_distinct_intermediates_and_one_final() {
    let mut job = completion_job();
    job.settings.write_out_count = 3;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(sink.writes.len(), 4);
    for (write, target) in sink.writes[..3].iter().zip([50, 100, 150]) {
        assert_eq!(write.phase, StatePhase::Main);
        assert_eq!(write.reason, "running");
        assert!(!write.is_final);
        assert!(
            write.mcs >= target,
            "write mcs {} < target {target}",
            write.mcs
        );
    }
    assert!(sink.writes[0].mcs < sink.writes[1].mcs);
    assert!(sink.writes[1].mcs < sink.writes[2].mcs);
    assert_eq!(sink.writes[3].reason, "completed");
    assert!(sink.writes[3].is_final);
    assert!(summary.final_state_written);
}

#[test]
fn write_out_count_coalesces_duplicate_and_terminal_targets() {
    let mut job = completion_job();
    job.settings.write_out_count = 1000;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(sink.writes.len(), 200);
    assert_eq!(count_reason(&sink.writes, "running"), 199);
    assert_eq!(count_reason(&sink.writes, "completed"), 1);
    assert!(sink.writes[..199].iter().all(|write| !write.is_final));
    assert!(sink.writes[199].is_final);
    assert!(
        sink.writes
            .windows(2)
            .all(|pair| pair[0].mcs <= pair[1].mcs)
    );
}

#[test]
fn a_short_run_writes_at_most_n_intermediates_plus_the_final() {
    let mut job = completion_job();
    job.settings.write_out_count = 100;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(1);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Cancelled);
    assert_eq!(summary.mcs, 2);
    assert_eq!(sink.writes.len(), 2);
    assert_eq!(sink.writes[0].reason, "running");
    assert!(!sink.writes[0].is_final);
    assert_eq!(sink.writes[0].mcs, 2);
    assert_eq!(sink.writes[1].reason, "cancelled");
    assert!(sink.writes[1].is_final);
}

#[test]
fn the_final_write_guarantee_holds_for_completion_time_limit_rate_and_cancellation() {
    // Completion.
    let mut job = completion_job();
    job.settings.write_out_count = 0;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut RecordingProgress::new(), &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(sink.writes.last().expect("final").reason, "completed");
    assert!(summary.final_state_written);

    // Time limit.
    let mut job = completion_job();
    job.settings.time_limit_s = Some(5);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let clock = ManualClock::default();
    let mut progress =
        RecordingProgress::with_clock(&clock, &[Duration::from_secs(1), Duration::from_secs(6)]);
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::TimeLimit);
    assert_eq!(sink.writes.last().expect("final").reason, "timeLimit");
    assert!(summary.final_state_written);

    // Rate limit.
    let seed = seed_with_accepts_in_attempts(4, 2, 0.5);
    let mut job = reversible_pair_job(std::f64::consts::LN_2);
    job.settings.target_mcsp = 100;
    job.settings.min_success_rate = Some(3.0);
    set_seed(&mut job, seed);
    let mut ctx = initialize(job);
    ctx.normalization.raw_max = 1.0;
    ctx.normalization.k_auto = 1.0;
    ctx.normalization.k_norm = ctx.normalization.k_fix;
    let mut sink = RecordingStateSink::default();
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::with_clock(&clock, &[Duration::from_secs(1)]);
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::RateLimit);
    assert_eq!(sink.writes.last().expect("final").reason, "rateLimit");
    assert!(summary.final_state_written);

    // Cancellation at the second boundary.
    let mut job = completion_job();
    job.settings.write_out_count = 0;
    let mut ctx = initialize(job);
    ctx.counters.mcs = 196;
    let mut sink = RecordingStateSink::default();
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::new();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(2);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Cancelled);
    assert_eq!(sink.writes.last().expect("final").reason, "cancelled");
    assert!(summary.final_state_written);
}

#[test]
fn a_prerun_terminal_chunk_writes_a_checkpoint_then_a_final_state() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 10);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(1);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };

    assert_eq!(summary.abort, KmcAbort::Cancelled);
    assert_eq!(summary.phase, KmcPhase::Prerun);
    assert_eq!(sink.writes.len(), 2);
    assert_eq!(sink.writes[0].phase, StatePhase::Prerun);
    assert_eq!(sink.writes[0].reason, "prerun");
    assert!(!sink.writes[0].is_final);
    assert_eq!(sink.writes[1].reason, "cancelled");
    assert!(sink.writes[1].is_final);
}

#[test]
fn a_cycle_error_writes_one_final_error_state_and_returns_the_error() {
    let mut job = minimal_job(&[2, 0, 1]);
    force_direction(&mut job, 0, 0, 2);
    set_raw_s1_kt(&mut job, 1e-16);
    job.settings.target_mcsp = 100;
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("cycle error")
    };

    assert_eq!(error.exit_code().code(), 12);
    assert!(matches!(error, KmcError::Context(_)));
    assert_eq!(sink.writes.len(), 1);
    let final_write = &sink.writes[0];
    assert_eq!(final_write.phase, StatePhase::Main);
    assert_eq!(final_write.reason, "error");
    assert!(final_write.is_final);
    assert!(progress.finished.is_none());
}

#[test]
fn a_normalization_error_writes_a_final_error_state() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 10);
    let mut ctx = initialize(job);
    // Test-only corruption: the chunk-boundary recomputation must fail closed after the first pre-run chunk.
    ctx.normalization.k_fix = f64::NAN;
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("normalization error")
    };

    assert_eq!(error.exit_code().code(), 13);
    assert_eq!(sink.writes.len(), 1);
    assert_eq!(sink.writes[0].phase, StatePhase::Prerun);
    assert_eq!(sink.writes[0].reason, "error");
    assert!(sink.writes[0].is_final);
    assert!(progress.finished.is_none());
}

#[test]
fn a_state_sink_failure_stops_the_run_with_exit_16() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 10);
    let mut ctx = initialize(job);
    let mut sink = FailingStateSink::new(FailOn::First);
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("sink failure")
    };

    assert_eq!(error.exit_code().code(), 16);
    assert!(matches!(error, KmcError::StateSink(_)));
    assert_eq!(sink.calls, 1);
    assert!(sink.writes.is_empty());
}

#[test]
fn a_state_sink_failure_on_the_final_write_is_not_retried() {
    let mut job = completion_job();
    job.settings.write_out_count = 0;
    let mut ctx = initialize(job);
    let mut sink = FailingStateSink::new(FailOn::Final);
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("final sink failure")
    };

    assert_eq!(error.exit_code().code(), 16);
    assert!(matches!(error, KmcError::StateSink(_)));
    assert_eq!(sink.calls, 1);
    assert!(sink.attempted_final);
    assert!(sink.writes.is_empty());
    assert!(progress.finished.is_none());
}

#[test]
fn a_state_sink_failure_during_error_handling_returns_exit_16() {
    let mut job = minimal_job(&[2, 0, 1]);
    force_direction(&mut job, 0, 0, 2);
    set_raw_s1_kt(&mut job, 1e-16);
    job.settings.target_mcsp = 100;
    let mut ctx = initialize(job);
    let mut sink = FailingStateSink::new(FailOn::Final);
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("error-path sink failure")
    };

    assert_eq!(error.exit_code().code(), 16);
    assert!(matches!(error, KmcError::StateSink(_)));
    assert!(sink.attempted_final);
}
