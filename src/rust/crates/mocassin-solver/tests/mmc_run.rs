// SPDX-License-Identifier: MIT

//! 17B MMC run-loop, abort, write, progress, and state-snapshot tests.

mod support;

use std::sync::atomic::AtomicBool;
use std::time::Duration;

use mocassin_solver::context::{ContextError, SimulationContext};
use mocassin_solver::mmc::{MmcAbort, MmcEngine, MmcError, MmcOptions, MmcSummary};

use support::initialize;
use support::kmc::{FailOn, ManualClock};
use support::mmc::{
    FailingMmcStateSink, NoopMmcProgress, NoopMmcStateSink, RecordingMmcProgress,
    RecordingMmcStateSink, force_direction, mmc_one_cell, set_break_settings, set_min_success_rate,
    set_no_saving, set_result_sample, set_target_mcsp, set_time_limit, set_write_out_count,
    three_site, with_zero_background, without_clusters,
};

fn engine(ctx: &mut SimulationContext) -> MmcEngine<'_> {
    MmcEngine::new(ctx, MmcOptions::default()).expect("MMC engine constructs")
}

fn run_with_sink(
    ctx: &mut SimulationContext,
    sink: &mut dyn mocassin_solver::mmc::MmcStateSink,
    progress: &mut dyn mocassin_solver::mmc::MmcProgressSink,
    clock: &ManualClock,
) -> Result<MmcSummary, MmcError> {
    let cancel = AtomicBool::new(false);
    engine(ctx).run(&cancel, progress, sink, clock)
}

fn completed_summary(job: mocassin_types::JobPackage) -> (MmcSummary, SimulationContext) {
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    (summary, ctx)
}

#[test]
fn mmc_run_completes_at_target() {
    let job = three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    let (summary, ctx) = completed_summary(job);
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert!(summary.mcs >= summary.target_mcs);
    assert!(summary.mcs <= summary.target_mcs + summary.target_mcs / 100 + 1);
    assert_eq!(ctx.time_s, 0.0);
    assert_eq!(summary.exit_code().code(), 0);
    let success: u64 = ctx
        .counters
        .per_particle
        .iter()
        .map(|counter| counter.success)
        .sum();
    assert_eq!(success, ctx.counters.mcs);
    assert!(ctx.counters.per_particle.iter().all(|counter| {
        counter.skip == 0 && counter.start_unstable == 0 && counter.end_unstable == 0
    }));
}

#[test]
fn mmc_run_equilibrium_stops_early() {
    let mut job = three_site(true, 0.1, [1, 2, 2], 300.0, 5);
    set_break_settings(&mut job, Some(100.0), Some(1), Some(1));
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::EquilibriumReached);
    assert!(summary.mcs < summary.target_mcs);
    assert_eq!(summary.exit_code().code(), 0);
    let write = sink.writes.last().expect("final write");
    assert_eq!(write.reason, "equilibrium");
    assert!(write.is_final);
}

#[test]
fn mmc_run_time_limit() {
    let mut job = mmc_one_cell(&[1, 0, 1]);
    set_time_limit(&mut job, Some(1));
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let clock = ManualClock::default();
    let mut progress = RecordingMmcProgress::with_clock(&clock, &[Duration::from_secs(2)]);
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::TimeLimit);
    assert_eq!(summary.exit_code().code(), 14);
    assert!(sink.writes.last().is_some_and(|write| write.is_final));
}

#[test]
fn mmc_run_rate_limit() {
    let mut job = mmc_one_cell(&[1, 0, 1]);
    set_min_success_rate(&mut job, Some(1.0));
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let clock = ManualClock::new(Duration::from_secs(10));
    let mut progress = RecordingMmcProgress::with_clock(&clock, &[Duration::from_secs(10)]);
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::RateLimit);
    assert_eq!(summary.exit_code().code(), 14);
}

#[test]
fn mmc_run_cancel() {
    let mut ctx = initialize(mmc_one_cell(&[1, 0, 1]));
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(1);
    let clock = ManualClock::default();
    let summary = engine(&mut ctx)
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("run");
    assert_eq!(summary.abort, MmcAbort::Cancelled);
    assert_eq!(summary.exit_code().code(), 15);
    assert!(sink.writes.last().is_some_and(|write| write.is_final));
}

#[test]
fn mmc_run_already_completed_calls_on_finish_once() {
    let mut ctx = initialize(mmc_one_cell(&[2, 0, 1]));
    ctx.counters.mcs = 200;
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::AlreadyCompleted);
    assert_eq!(summary.exit_code().code(), 18);
    assert!(sink.writes.is_empty());
    assert!(progress.finished.is_some());
    assert_eq!(progress.entries.len(), 0);
}

#[test]
fn mmc_run_cycle_error_writes_one_final_error_state() {
    let mut job = with_zero_background(mmc_one_cell(&[2, 0, 1]));
    force_direction(&mut job, 2, 0, 2);
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let error = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock)
        .expect_err("the emptied pool is terminal");
    assert_eq!(error.exit_code().code(), 12);
    assert!(matches!(error, MmcError::NoSelectableDirections));
    assert_eq!(sink.writes.len(), 1);
    assert_eq!(sink.writes[0].reason, "error");
    assert!(sink.writes[0].is_final);
    assert!(progress.finished.is_none());
}

#[test]
fn mmc_run_numerical_error_writes_final_error_state() {
    let mut job = mmc_one_cell(&[2, 0, 1]);
    force_direction(&mut job, 2, 0, 2);
    let mut ctx = initialize(job);
    ctx.energy.kt_ev = f64::NAN;
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let error = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock)
        .expect_err("the non-finite delta is an invariant");
    assert_eq!(error.exit_code().code(), 13);
    assert!(matches!(error, MmcError::Invariant { .. }));
    assert_eq!(sink.writes.len(), 1);
    assert_eq!(sink.writes[0].reason, "error");
    assert!(sink.writes[0].is_final);
    assert!(progress.finished.is_none());
}

#[test]
fn mmc_run_error_path_sink_failure_exits_16() {
    let mut job = with_zero_background(mmc_one_cell(&[2, 0, 1]));
    force_direction(&mut job, 2, 0, 2);
    let mut ctx = initialize(job);
    let mut sink = FailingMmcStateSink::new(FailOn::Final);
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let error = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock)
        .expect_err("the error write fails");
    assert_eq!(error.exit_code().code(), 16);
    assert!(matches!(error, MmcError::StateSink(_)));
    assert_eq!(sink.calls, 1);
    assert!(sink.writes.is_empty());
    assert!(progress.finished.is_none());
}

#[test]
fn mmc_run_final_write_sink_failure_exits_16() {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 9);
    set_write_out_count(&mut job, 0);
    let mut ctx = initialize(job);
    let mut sink = FailingMmcStateSink::new(FailOn::Final);
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let error = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock)
        .expect_err("the final write fails");
    assert_eq!(error.exit_code().code(), 16);
    assert!(matches!(error, MmcError::StateSink(_)));
    assert_eq!(sink.calls, 1);
    assert!(sink.attempted_final);
    assert!(sink.writes.is_empty());
    assert!(progress.finished.is_none());
}

#[test]
fn mmc_run_direct_cycle_equilibrium_entry_writes_final() {
    let mut job = three_site(true, 0.1, [1, 2, 2], 300.0, 11);
    set_break_settings(&mut job, Some(100.0), Some(1), Some(1));
    let mut ctx = initialize(job);
    let mut direct = engine(&mut ctx);
    for _ in 0..5_000 {
        direct.run_cycle().expect("direct cycle");
        if direct.equilibrium_reached() {
            break;
        }
    }
    assert!(
        direct.equilibrium_reached(),
        "direct cycles reach equilibrium"
    );
    drop(direct);

    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::EquilibriumReached);
    assert_eq!(summary.exit_code().code(), 0);
    assert_eq!(sink.writes.len(), 1);
    assert_eq!(sink.writes[0].reason, "equilibrium");
    assert!(sink.writes[0].is_final);
    assert_eq!(summary.energy_sample_count, 1);
    assert!(progress.finished.is_some());
}

#[test]
fn mmc_run_entry_equilibrium_no_saving() {
    let mut job = three_site(true, 0.1, [1, 2, 2], 300.0, 12);
    set_break_settings(&mut job, Some(100.0), Some(1), Some(1));
    set_no_saving(&mut job, true);
    let mut ctx = initialize(job);
    let mut direct = engine(&mut ctx);
    for _ in 0..5_000 {
        direct.run_cycle().expect("direct cycle");
        if direct.equilibrium_reached() {
            break;
        }
    }
    assert!(direct.equilibrium_reached());
    drop(direct);

    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::EquilibriumReached);
    assert!(sink.writes.is_empty());
    assert!(!summary.final_state_written);
    assert_eq!(summary.energy_sample_count, 1);
    assert!(progress.finished.is_some());
}

#[test]
fn mmc_run_cycle_error_no_saving_returns_error() {
    let mut job = with_zero_background(mmc_one_cell(&[2, 0, 1]));
    force_direction(&mut job, 2, 0, 2);
    set_no_saving(&mut job, true);
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let error = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock)
        .expect_err("the emptied pool is terminal");
    assert_eq!(error.exit_code().code(), 12);
    assert!(sink.writes.is_empty());
    assert!(progress.finished.is_none());
}

#[test]
fn mmc_write_out_count_zero_writes_final_only() {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 13);
    set_write_out_count(&mut job, 0);
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert_eq!(sink.writes.len(), 1);
    assert_eq!(sink.writes[0].reason, "completed");
    assert!(sink.writes[0].is_final);
}

#[test]
fn mmc_write_out_count_n_writes_intermediates_plus_final() {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 14);
    set_write_out_count(&mut job, 3);
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert_eq!(sink.writes.len(), 4);
    assert!(
        sink.writes[..3]
            .iter()
            .all(|write| write.reason == "running" && !write.is_final)
    );
    assert_eq!(sink.writes[3].reason, "completed");
    assert!(sink.writes[3].is_final);
    assert!(
        sink.writes
            .windows(2)
            .all(|pair| pair[0].mcs <= pair[1].mcs)
    );
}

#[test]
fn mmc_no_saving_writes_nothing() {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 15);
    set_no_saving(&mut job, true);
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert!(sink.writes.is_empty());
    assert!(!summary.final_state_written);
    assert!(progress.finished.is_some());
    assert!(summary.energy_sample_count > 0);
}

#[test]
fn mmc_progress_eta_uses_mcs_rate() {
    let job = three_site(false, 0.0, [1, 2, 2], 1000.0, 16);
    let mut ctx = initialize(job);
    let mut sink = NoopMmcStateSink;
    let clock = ManualClock::default();
    let mut progress = RecordingMmcProgress::with_clock(&clock, &[Duration::from_secs(1)]);
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    for entry in &progress.entries {
        if entry.mcs_rate > 0.0 {
            let expected = (entry.target_mcs.saturating_sub(entry.mcs) as f64) / entry.mcs_rate;
            let actual = entry.eta_s.expect("ETA");
            assert!((actual - expected).abs() < 1e-9);
        } else {
            assert!(entry.eta_s.is_none());
        }
    }
    assert_eq!(progress.finished, Some(summary));
}

#[test]
fn mmc_state_snapshot_has_no_kmc_fields() {
    let job = three_site(false, 0.0, [1, 2, 2], 1000.0, 17);
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    let write = sink.writes.last().expect("final write");
    assert_eq!(write.kind, mocassin_types::SimulationKind::Mmc);
    assert_eq!(write.time_s, 0.0);
    assert_eq!(write.reason, "completed");
    assert!(write.is_final);
    assert!(write.sample_count > 0);
    assert_eq!(write.goals.target_mcs, summary.target_mcs);
    assert!(ctx.pools.is_empty());
    assert!(ctx.jumps.is_empty());
    assert!(ctx.trackers.mobile_positions.is_empty());
    assert_eq!(ctx.goals, mocassin_solver::context::Goals::zeroed());
    assert_eq!(ctx.normalization.k_fix, 1.0);
    assert_eq!(ctx.normalization.k_norm, 1.0);
    assert_eq!(ctx.normalization.raw_max, 0.0);
    assert_eq!(ctx.time_s, 0.0);
}

#[test]
fn mmc_state_snapshot_contains_lattice_counters_goals_samples_abort_wall_time() {
    let job = three_site(false, 0.0, [1, 2, 2], 1000.0, 18);
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    let write = sink.writes.last().expect("final write");
    assert_eq!(write.particles, ctx.lattice.particles());
    assert_eq!(write.counters, ctx.counters.per_particle);
    assert_eq!(write.goals.target_mcs, summary.target_mcs);
    assert!(write.sample_count > 0);
    assert_eq!(write.reason, "completed");
    assert!(write.is_final);
    assert!(write.wall_time_s.is_finite());
    assert_eq!(
        write.accepted + write.rejected + write.blocked,
        write.cycles
    );
}

#[test]
fn mmc_run_is_deterministic() {
    type DeterministicRun = (MmcSummary, Vec<u8>, u64, Vec<(u64, f64, f64)>);
    fn run(job: mocassin_types::JobPackage) -> DeterministicRun {
        let mut ctx = initialize(job);
        let mut sink = NoopMmcStateSink;
        let mut progress = NoopMmcProgress;
        let clock = ManualClock::default();
        let cancel = AtomicBool::new(false);
        let mut engine = engine(&mut ctx);
        let summary = engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run");
        let particles = engine
            .context()
            .lattice
            .particles()
            .iter()
            .map(|particle| particle.get())
            .collect();
        let mcs = engine.context().counters.mcs;
        let samples = engine
            .statistics()
            .energy_samples()
            .iter()
            .map(|sample| {
                (
                    sample.mcs,
                    sample.lattice_energy_ev,
                    sample.mean_accepted_delta_ev,
                )
            })
            .collect();
        drop(engine);
        (summary, particles, mcs, samples)
    }
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 19);
    set_result_sample(&mut job, Some(1));
    assert_eq!(run(job.clone()), run(job));
}

#[test]
fn mmc_break_warning_is_emitted_at_block_boundary() {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 20);
    set_break_settings(&mut job, Some(0.05), Some(1), Some(1));
    let mut ctx = initialize(job);
    let mut direct = engine(&mut ctx);
    for _ in 0..10 {
        direct.run_cycle().expect("direct cycle");
    }
    assert_eq!(direct.break_warnings(), 0);
    drop(direct);

    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.break_warnings, 1);
}

#[test]
fn mmc_run_zero_tolerance_disables_break_check() {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 21);
    set_break_settings(&mut job, Some(0.0), None, None);
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert_eq!(summary.break_warnings, 0);
    assert_eq!(summary.exit_code().code(), 0);
}

#[test]
fn mmc_run_real_two_site_zero_sum_guard_warns() {
    let mut job = mmc_one_cell(&[2, 0, 1]);
    set_break_settings(&mut job, Some(0.05), Some(1), Some(1));
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let summary = run_with_sink(&mut ctx, &mut sink, &mut progress, &clock).expect("run");
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert_eq!(summary.break_warnings, 1);
    assert_eq!(summary.exit_code().code(), 0);
    assert_eq!(ctx.time_s, 0.0);
    assert!(sink.writes.last().is_some_and(|write| write.is_final));
    assert!(summary.acceptance_rate.is_finite());
}

#[test]
fn mmc_run_negative_or_non_finite_tolerance_is_exit_12() {
    for tolerance in [-0.1, f64::NAN, f64::INFINITY] {
        let mut job = three_site(false, 0.1, [1, 2, 2], 1000.0, 22);
        set_break_settings(&mut job, Some(tolerance), Some(1), Some(1));
        let mut ctx = initialize(job);
        let error = MmcEngine::new(&mut ctx, MmcOptions::default()).expect_err("invalid tolerance");
        assert_eq!(error.exit_code().code(), 12);
        assert!(matches!(
            error,
            MmcError::Context(ContextError::InvalidInput {
                what: "break_tolerance",
                ..
            })
        ));
    }
}

#[test]
fn mmc_zero_tolerance_is_not_rejected_by_the_engine() {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 23);
    set_break_settings(&mut job, Some(0.0), Some(0), Some(0));
    let mut ctx = initialize(job);
    let _engine = MmcEngine::new(&mut ctx, MmcOptions::default()).expect("disabled check");
}

#[test]
fn mmc_target_uses_the_original_mobile_classification_in_run() {
    let job = without_clusters(mmc_one_cell(&[3, 0, 1]));
    let mut ctx = initialize(job);
    let engine = engine(&mut ctx);
    assert_eq!(engine.goals().target_mcsp, 100);
    assert_eq!(engine.goals().target_mcs, 100);
    assert_eq!(engine.selectable_count(), 1);
}

#[test]
fn mmc_set_result_sample_is_used_by_the_engine() {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 24);
    set_result_sample(&mut job, Some(1));
    set_target_mcsp(&mut job, 10);
    let (summary, _ctx) = completed_summary(job);
    assert!(summary.energy_sample_count > 1);
}
