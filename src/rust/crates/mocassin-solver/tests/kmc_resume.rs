// SPDX-License-Identifier: MIT

//! Acceptance tests for the Step 16 slice-3 KMC resume contract.

mod support;

use std::sync::atomic::AtomicBool;
use std::time::Duration;

use mocassin_solver::context::{
    ContextError, ContextOptions, InitOutcome, NormalizationState, ParticleCounters, ResumePhase,
    ResumeState, SimulationContext,
};
use mocassin_solver::kmc::{
    JumpHistogram, JumpStatistics, KmcAbort, KmcEngine, KmcError, KmcGoals, KmcOptions, KmcPhase,
    KmcResumeState, LiveTrackerValues, StatePhase,
};
use mocassin_types::{JobPackage, ParticleId, SolverJobFlags};

use support::initialize;
use support::kmc::{
    ManualClock, RecordingProgress, RecordingStateSink, StepClock, enable_prerun, minimal_job,
    reversible_pair_job, set_flags, set_raw_s1_kt,
};

const HISTOGRAM_MAX_EV: f64 = 5.0;
const HISTOGRAM_BINS: usize = 1000;

fn options<'a>() -> KmcOptions<'a> {
    KmcOptions {
        frequency_precheck: false,
        ..KmcOptions::default()
    }
}

fn resume_options<'a>(resume: KmcResumeState) -> KmcOptions<'a> {
    KmcOptions {
        frequency_precheck: false,
        resume: Some(resume),
        ..KmcOptions::default()
    }
}

fn approx(actual: f64, expected: f64, tolerance: f64) {
    assert!(
        (actual - expected).abs() <= tolerance,
        "expected {expected}, got {actual}"
    );
}

fn ascending_positions(particles: &[ParticleId]) -> Vec<u32> {
    particles
        .iter()
        .enumerate()
        .filter(|(_, particle)| particle.get() != 0)
        .map(|(environment, _)| environment as u32)
        .collect()
}

fn resume_state_from_context(ctx: &SimulationContext, phase: ResumePhase) -> ResumeState {
    ResumeState {
        phase,
        model_signature: ctx.job.model.signature.clone(),
        seed_hash: mocassin_rng::seed_hash(&ctx.job.seed),
        job_id: ctx.job.job_id,
        kind: ctx.job.kind,
        lattice_size: ctx.job.lattice.lattice_size,
        position_count: ctx.job.lattice.position_count,
        particle_count: ctx.dimensions.pc(),
        particles: ctx.lattice.particles().to_vec(),
        counters: ctx.counters.per_particle.clone(),
        cycles: ctx.counters.cycles,
        mcs: ctx.counters.mcs,
        simulated_time_s: ctx.time_s,
        normalization: NormalizationState {
            k_fix: ctx.normalization.k_fix,
            k_auto: ctx.normalization.k_auto,
            raw_max: ctx.normalization.raw_max,
            k_norm: ctx.normalization.k_norm,
        },
        rng_state: ctx.rng.export_state(),
        state_flags: ctx.state_flags,
        mobile_positions: Some(ascending_positions(ctx.lattice.particles())),
    }
}

fn zero_trackers(ctx: &SimulationContext) -> LiveTrackerValues {
    LiveTrackerValues {
        global: vec![[0.0; 3]; ctx.trackers.global_tracker_count as usize],
        mobile: vec![[0.0; 3]; ctx.trackers.mobile_count() as usize],
        static_: vec![[0.0; 3]; ctx.trackers.static_tracker_count as usize],
    }
}

fn valid_histograms(ctx: &SimulationContext) -> Vec<JumpStatistics> {
    (0..ctx.trackers.global_tracker_count)
        .map(|_| JumpStatistics {
            edge: JumpHistogram::new(0.0, HISTOGRAM_MAX_EV, HISTOGRAM_BINS),
            positive_conf: JumpHistogram::new(0.0, HISTOGRAM_MAX_EV, HISTOGRAM_BINS),
            negative_conf: JumpHistogram::new(0.0, HISTOGRAM_MAX_EV, HISTOGRAM_BINS),
            total: JumpHistogram::new(0.0, HISTOGRAM_MAX_EV, HISTOGRAM_BINS),
            accepted_count: 0,
        })
        .collect()
}

fn payload(
    ctx: &SimulationContext,
    phase: ResumePhase,
    prerun_goal: u64,
    total_goal: u64,
    wall_time_s: f64,
) -> KmcResumeState {
    KmcResumeState {
        phase,
        prerun_goal,
        total_goal,
        wall_time_s,
        mobile_positions: ctx.mobile_positions().to_vec(),
        trackers: zero_trackers(ctx),
        jump_statistics: Some(valid_histograms(ctx)),
    }
}

fn payload_from_engine(
    engine: &KmcEngine<'_>,
    phase: ResumePhase,
    wall_time_s: f64,
) -> KmcResumeState {
    let ctx = engine.context();
    let goals = engine.goals();
    let statistics = engine.statistics();
    KmcResumeState {
        phase,
        prerun_goal: goals.pre_run,
        total_goal: if phase == ResumePhase::Prerun {
            goals.initial_total
        } else {
            goals.total
        },
        wall_time_s,
        mobile_positions: ctx.mobile_positions().to_vec(),
        trackers: LiveTrackerValues {
            global: statistics.global().to_vec(),
            mobile: statistics.mobile().to_vec(),
            static_: statistics.static_().to_vec(),
        },
        jump_statistics: statistics
            .jump_statistics()
            .map(|histograms| histograms.to_vec()),
    }
}

fn resumed_context(job: &JobPackage, resume: ResumeState) -> SimulationContext {
    let options = ContextOptions {
        resume: Some(resume),
        ..ContextOptions::default()
    };
    match SimulationContext::initialize(job.clone(), &options, None)
        .expect("the resume initializes")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("a non-completed state is not completed"),
    }
}

fn counter_total(counters: &[ParticleCounters]) -> u64 {
    counters
        .iter()
        .map(|counter| {
            counter.skip
                + counter.success
                + counter.rejected
                + counter.blocked
                + counter.start_unstable
                + counter.end_unstable
        })
        .sum()
}

fn kmc_goals_of(ctx: &SimulationContext) -> KmcGoals {
    KmcGoals {
        pre_run: ctx.goals.prerun,
        main_base: ctx.goals.main,
        initial_total: ctx.goals.total,
        total: ctx.goals.total,
        cycles_per_block: ctx.goals.cycles_per_block,
    }
}

fn prerun_run_fixture() -> JobPackage {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 10);
    job.settings.target_mcsp = 100;
    job
}

#[test]
fn a_pre_run_resume_below_the_goal_continues_to_completion() {
    let job = prerun_run_fixture();
    let mut interrupted_ctx = initialize(job.clone());
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(1);
    let clock = ManualClock::default();
    let (resume_state, kmc_resume) = {
        let mut engine = KmcEngine::new(&mut interrupted_ctx, options()).expect("engine");
        let summary = engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("interrupted run");
        assert_eq!(summary.abort, KmcAbort::Cancelled);
        assert_eq!(summary.phase, KmcPhase::Prerun);
        (
            resume_state_from_context(engine.context(), ResumePhase::Prerun),
            payload_from_engine(&engine, ResumePhase::Prerun, 0.0),
        )
    };

    let mut reference_ctx = initialize(job.clone());
    let reference = {
        let mut engine = KmcEngine::new(&mut reference_ctx, options()).expect("engine");
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut RecordingStateSink::default(),
                &ManualClock::default(),
            )
            .expect("reference run");
        (
            summary,
            engine.context().counters.clone(),
            engine.context().time_s,
            engine.context().rng.export_state(),
            engine.statistics().global().to_vec(),
            engine
                .statistics()
                .jump_statistics()
                .map(|jump| jump.to_vec()),
        )
    };

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let resumed = {
        let mut engine =
            KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume)).expect("resumed engine");
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut RecordingStateSink::default(),
                &ManualClock::default(),
            )
            .expect("resumed run");
        (
            summary,
            engine.context().counters.clone(),
            engine.context().time_s,
            engine.context().rng.export_state(),
            engine.statistics().global().to_vec(),
            engine
                .statistics()
                .jump_statistics()
                .map(|jump| jump.to_vec()),
        )
    };

    assert_eq!(resumed.0.abort, KmcAbort::Completed);
    assert_eq!(resumed.1, reference.1);
    assert_eq!(resumed.3, reference.3);
    assert_eq!(resumed.5, reference.5);
    approx(resumed.2, reference.2, 1e-12);
    for (actual, expected) in resumed.4.iter().zip(&reference.4) {
        for (actual, expected) in actual.iter().zip(expected) {
            approx(*actual, *expected, 1e-12);
        }
    }
}

#[test]
fn a_pre_run_resume_at_the_goal_resets_and_enters_main() {
    let job = {
        let mut job = reversible_pair_job(1e-16);
        enable_prerun(&mut job, 1);
        job.settings.target_mcsp = 100;
        job
    };
    let mut interrupted_ctx = initialize(job.clone());
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(2);
    let clock = ManualClock::default();
    let (mut resume_state, mut kmc_resume) = {
        let mut engine = KmcEngine::new(&mut interrupted_ctx, options()).expect("engine");
        let summary = engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("interrupted run");
        assert_eq!(summary.abort, KmcAbort::Cancelled);
        assert_eq!(engine.context().counters.mcs, 2);
        (
            resume_state_from_context(engine.context(), ResumePhase::Prerun),
            payload_from_engine(&engine, ResumePhase::Prerun, 10.0),
        )
    };

    // Sentinels that cannot occur in the main block must disappear at the reset.
    for counter in &mut resume_state.counters {
        counter.skip = 1_000;
        counter.success = 2_000;
        counter.rejected = 3_000;
        counter.blocked = 4_000;
        counter.start_unstable = 5_000;
        counter.end_unstable = 6_000;
    }
    resume_state.simulated_time_s = 5.0;
    kmc_resume.trackers.global.fill([100.0, 200.0, 300.0]);
    kmc_resume.trackers.mobile.fill([400.0, 500.0, 600.0]);
    kmc_resume.trackers.static_.fill([700.0, 800.0, 900.0]);
    for histogram in kmc_resume.jump_statistics.as_mut().expect("logging") {
        histogram.accepted_count = 9_999;
        histogram.total.underflow = 7;
        histogram.total.overflow = 8;
        histogram.total.bins.fill(11);
    }

    let mut reference_ctx = initialize(job.clone());
    let reference = {
        let mut engine = KmcEngine::new(&mut reference_ctx, options()).expect("engine");
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut RecordingStateSink::default(),
                &ManualClock::default(),
            )
            .expect("reference run");
        (
            summary,
            engine.context().counters.clone(),
            engine.context().time_s,
            engine.statistics().mobile().to_vec(),
            engine
                .statistics()
                .jump_statistics()
                .map(|jump| jump.to_vec()),
        )
    };

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let mut resumed_sink = RecordingStateSink::default();
    let resumed = {
        let mut engine =
            KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume)).expect("resumed engine");
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut resumed_sink,
                &ManualClock::default(),
            )
            .expect("resumed run");
        (
            summary,
            engine.context().counters.clone(),
            engine.context().time_s,
            engine.statistics().mobile().to_vec(),
            engine
                .statistics()
                .jump_statistics()
                .map(|jump| jump.to_vec()),
        )
    };

    assert_eq!(resumed.0.abort, KmcAbort::Completed);
    assert_eq!(resumed.0.goals.total, reference.0.goals.total);
    assert_eq!(resumed.1, reference.1);
    assert_eq!(resumed.4, reference.4);
    approx(resumed.2, reference.2, 1e-12);
    for (actual, expected) in resumed.3.iter().zip(&reference.3) {
        for (actual, expected) in actual.iter().zip(expected) {
            approx(*actual, *expected, 1e-12);
        }
    }
    assert!(
        resumed_sink
            .writes
            .iter()
            .all(|write| write.phase == StatePhase::Main)
    );
    let final_write = resumed_sink.writes.last().expect("final write");
    assert_eq!(final_write.reason, "completed");
    approx(final_write.wall_time_s, 10.0, 1e-12);
    approx(resumed.0.wall_time_s, 10.0, 1e-12);
}

#[test]
fn a_pre_run_resume_with_overshoot_adds_it_once() {
    let job = prerun_run_fixture();
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Prerun);
    resume_state.mcs = 21;
    resume_state.cycles = 21;
    let kmc_resume = payload(
        &fresh,
        ResumePhase::Prerun,
        fresh.goals.prerun,
        fresh.goals.total,
        0.0,
    );

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let summary = {
        let mut engine =
            KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume)).expect("resumed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut RecordingStateSink::default(),
                &ManualClock::default(),
            )
            .expect("resumed run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(summary.goals.total, fresh.goals.total + 1);
    // From the restored mcs = 21, blocks of 3 accepted attempts reach 303, at most one block above 301.
    assert_eq!(summary.mcs, 303);
    assert_eq!(summary.cycles, 303, "cumulative cycles are not reset");
}

#[test]
fn a_pre_run_resume_overshoot_reaching_the_pre_reset_total_resets_and_completes() {
    let job = {
        let mut job = reversible_pair_job(1e-16);
        enable_prerun(&mut job, 199);
        job.settings.target_mcsp = 1;
        job
    };
    let fresh = initialize(job.clone());
    assert_eq!(fresh.goals.prerun, 398);
    assert_eq!(fresh.goals.total, 400);
    assert_eq!(fresh.goals.cycles_per_block, 4);

    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Prerun);
    resume_state.mcs = 400;
    resume_state.cycles = 400;
    resume_state.simulated_time_s = 5.0;
    for counter in &mut resume_state.counters {
        counter.skip = 1_000;
        counter.success = 2_000;
        counter.rejected = 3_000;
        counter.blocked = 4_000;
        counter.start_unstable = 5_000;
        counter.end_unstable = 6_000;
    }

    let mut kmc_resume = payload(&fresh, ResumePhase::Prerun, 398, 400, 10.0);
    kmc_resume.trackers.global.fill([100.0, 200.0, 300.0]);
    kmc_resume.trackers.mobile.fill([400.0, 500.0, 600.0]);
    for histogram in kmc_resume.jump_statistics.as_mut().expect("logging") {
        histogram.accepted_count = 9_999;
        histogram.total.bins.fill(11);
    }

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let mut sink = RecordingStateSink::default();
    let summary = {
        let mut engine = KmcEngine::new(
            &mut resumed_ctx,
            KmcOptions {
                jump_log_max_ev: HISTOGRAM_MAX_EV,
                ..resume_options(kmc_resume)
            },
        )
        .expect("resumed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_ne!(summary.abort, KmcAbort::AlreadyCompleted);
    assert_eq!(summary.goals.total, 402);
    assert_eq!(summary.mcs, 404);
    assert_eq!(counter_total(&resumed_ctx.counters.per_particle), 4);
    assert_eq!(sink.writes.len(), 1);
    let final_write = &sink.writes[0];
    assert_eq!(final_write.reason, "completed");
    assert!(final_write.is_final);
    assert_eq!(final_write.mcs, 404);
    assert_eq!(final_write.histogram_total, 8);
    approx(final_write.wall_time_s, 10.0, 1e-12);
    assert_eq!(summary.goals.cycles_per_block, 4);
}

#[test]
fn a_direct_zero_main_pre_run_reset_finishes_completed_with_the_reset_boundary() {
    let job = {
        let mut job = reversible_pair_job(1e-16);
        enable_prerun(&mut job, 50);
        job.settings.target_mcsp = 0;
        job
    };
    let fresh = initialize(job.clone());
    assert_eq!(fresh.goals.prerun, 100);
    assert_eq!(fresh.goals.total, 100);

    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Prerun);
    resume_state.mcs = 100;
    resume_state.cycles = 100;
    resume_state.simulated_time_s = 5.0;
    let kmc_resume = payload(&fresh, ResumePhase::Prerun, 100, 100, 10.0);

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let mut sink = RecordingStateSink::default();
    let summary = {
        let mut engine =
            KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume)).expect("resumed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run")
    };

    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(summary.mcs, 100);
    assert_eq!(summary.goals.total, 100);
    approx(summary.wall_time_s, 10.0, 1e-12);
    assert_eq!(sink.writes.len(), 1);
    assert_eq!(sink.writes[0].reason, "completed");
    assert_eq!(sink.writes[0].phase, StatePhase::Main);
    assert_eq!(sink.writes[0].mcs, 100);
    approx(sink.writes[0].wall_time_s, 10.0, 1e-12);
}

#[test]
fn a_run_resume_skips_earlier_targets_and_writes_the_remaining_sequence() {
    let job = {
        let mut job = prerun_run_fixture();
        job.settings.write_out_count = 100;
        job
    };
    let mut interrupted_ctx = initialize(job.clone());
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(21);
    let clock = ManualClock::default();
    let (resume_state, kmc_resume) = {
        let mut engine = KmcEngine::new(&mut interrupted_ctx, options()).expect("engine");
        let summary = engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("interrupted run");
        assert_eq!(summary.abort, KmcAbort::Cancelled);
        assert_eq!(engine.context().counters.mcs, 23);
        (
            resume_state_from_context(engine.context(), ResumePhase::Run),
            payload_from_engine(&engine, ResumePhase::Run, 0.0),
        )
    };
    let interrupted_running: Vec<_> = sink
        .writes
        .iter()
        .filter(|write| write.reason == "running")
        .collect();
    assert_eq!(interrupted_running.len(), 1);
    assert_eq!(interrupted_running[0].mcs, 23);

    let mut reference_ctx = initialize(job.clone());
    let reference = {
        let mut engine = KmcEngine::new(&mut reference_ctx, options()).expect("engine");
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut RecordingStateSink::default(),
                &ManualClock::default(),
            )
            .expect("reference run");
        (
            summary,
            engine.context().counters.clone(),
            engine.context().rng.export_state(),
            engine.statistics().global().to_vec(),
        )
    };

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let mut resumed_sink = RecordingStateSink::default();
    let mut resumed_progress = RecordingProgress::new();
    let resumed = {
        let mut engine =
            KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume)).expect("resumed engine");
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut resumed_progress,
                &mut resumed_sink,
                &ManualClock::default(),
            )
            .expect("resumed run");
        (
            summary,
            engine.context().counters.clone(),
            engine.context().rng.export_state(),
            engine.statistics().global().to_vec(),
        )
    };

    assert_eq!(resumed.0.abort, KmcAbort::Completed);
    assert!(
        resumed_progress
            .entries
            .iter()
            .all(|entry| entry.phase == KmcPhase::Main)
    );
    assert_eq!(resumed.1, reference.1);
    assert_eq!(resumed.2, reference.2);
    for (actual, expected) in resumed.3.iter().zip(&reference.3) {
        for (actual, expected) in actual.iter().zip(expected) {
            approx(*actual, *expected, 1e-12);
        }
    }
    let running: Vec<_> = resumed_sink
        .writes
        .iter()
        .filter(|write| write.reason == "running")
        .collect();
    assert_eq!(running.len(), 99);
    assert_eq!(running.first().expect("first running write").mcs, 26);
    assert_eq!(running.last().expect("last running write").mcs, 299);
    assert!(running.iter().all(|write| write.mcs >= 26));
    assert!(running.windows(2).all(|pair| pair[0].mcs <= pair[1].mcs));
    let final_write = resumed_sink.writes.last().expect("final write");
    assert_eq!(final_write.reason, "completed");
    assert!(final_write.is_final);
}

#[test]
fn a_completed_resume_returns_already_completed_before_the_engine() {
    let fresh = initialize(reversible_pair_job(1e-16));
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Completed);
    resume_state.mcs = fresh.goals.total;
    resume_state.cycles = fresh.goals.total;
    let options = ContextOptions {
        resume: Some(resume_state),
        ..ContextOptions::default()
    };
    let outcome = SimulationContext::initialize(fresh.job.clone(), &options, None)
        .expect("the completed state is recognized");
    match outcome {
        InitOutcome::AlreadyCompleted { mcs, total_goal } => {
            assert_eq!(mcs, fresh.goals.total);
            assert_eq!(total_goal, fresh.goals.total);
        }
        InitOutcome::Ready(_) => panic!("a completed state must not resume"),
    }
}

#[test]
fn a_direct_completed_resume_engine_returns_already_completed() {
    let job = prerun_run_fixture();
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = 100;
    resume_state.cycles = 100;
    let kmc_resume = payload(&fresh, ResumePhase::Completed, 20, 300, 10.0);

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let summary = {
        let mut engine =
            KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume)).expect("resumed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut progress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run")
    };

    assert_eq!(summary.abort, KmcAbort::AlreadyCompleted);
    assert_eq!(summary.phase, KmcPhase::Main);
    assert_eq!(summary.exit_code().code(), 18);
    assert!(!summary.final_state_written);
    assert!(sink.writes.is_empty());
    assert!(progress.entries.is_empty());
    assert_eq!(progress.finished, Some(summary));
    approx(summary.wall_time_s, 10.0, 1e-12);
}

#[test]
fn a_run_phase_at_the_total_returns_already_completed_without_writing() {
    let job = prerun_run_fixture();
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = 300;
    resume_state.cycles = 300;
    let kmc_resume = payload(&fresh, ResumePhase::Run, 20, 300, 10.0);

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let summary = {
        let mut engine =
            KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume)).expect("resumed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut progress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run")
    };

    assert_eq!(summary.abort, KmcAbort::AlreadyCompleted);
    assert_eq!(summary.exit_code().code(), 18);
    assert!(!summary.final_state_written);
    assert!(sink.writes.is_empty());
    assert!(progress.entries.is_empty());
    assert_eq!(progress.finished, Some(summary));
    approx(summary.wall_time_s, 10.0, 1e-12);
}

#[test]
fn a_resumed_run_uses_the_cumulative_wall_clock() {
    let job = {
        let mut job = reversible_pair_job(1e-16);
        job.settings.time_limit_s = Some(11);
        job
    };
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = 100;
    resume_state.cycles = 100;
    let kmc_resume = payload(&fresh, ResumePhase::Run, 0, 200, 10.0);

    let mut ctx = resumed_context(&job, resume_state);
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::with_clock(&clock, &[Duration::from_secs(1)]);
    let mut sink = RecordingStateSink::default();
    let summary = {
        let mut engine =
            KmcEngine::new(&mut ctx, resume_options(kmc_resume)).expect("resumed engine");
        engine
            .run(&AtomicBool::new(false), &mut progress, &mut sink, &clock)
            .expect("resumed run")
    };

    // The base is 10 s; the first boundary reads the clock at 0 and the second at 1 s, so the
    // predictive limit sees 11 + 1 > 11. Without the base it would not trigger.
    approx(progress.entries[0].elapsed_s, 10.0, 1e-12);
    assert_eq!(summary.abort, KmcAbort::TimeLimit);
    approx(summary.wall_time_s, 11.0, 1e-12);
    assert_eq!(sink.writes.last().expect("final").reason, "timeLimit");
    approx(sink.writes.last().expect("final").wall_time_s, 11.0, 1e-12);
}

#[test]
fn a_resumed_run_rate_abort_uses_cumulative_mcs_and_wall_time() {
    let job = {
        let mut job = prerun_run_fixture();
        job.settings.min_success_rate = Some(10.4);
        job.settings.write_out_count = 0;
        job
    };
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = 100;
    resume_state.cycles = 100;
    let kmc_resume = payload(&fresh, ResumePhase::Run, 20, 300, 10.0);

    let mut ctx = resumed_context(&job, resume_state);
    let mut sink = RecordingStateSink::default();
    let summary = {
        let mut engine =
            KmcEngine::new(&mut ctx, resume_options(kmc_resume)).expect("resumed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run")
    };

    assert_eq!(summary.abort, KmcAbort::RateLimit);
    assert_eq!(summary.phase, KmcPhase::Main);
    assert_eq!(summary.exit_code().code(), 14);
    assert_eq!(summary.mcs, 103);
    approx(summary.mcs_rate, 10.3, 1e-12);
    approx(summary.wall_time_s, 10.0, 1e-12);
    assert_eq!(sink.writes.len(), 1);
    assert_eq!(sink.writes[0].reason, "rateLimit");
    assert!(sink.writes[0].is_final);
}

#[test]
fn resume_preserves_cumulative_counters_time_normalization_rng_and_identity() {
    let job = prerun_run_fixture();
    let mut interrupted_ctx = initialize(job.clone());
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(21);
    let clock = ManualClock::default();
    let (resume_state, kmc_resume, interrupted) = {
        let mut engine = KmcEngine::new(&mut interrupted_ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("interrupted run");
        let ctx = engine.context();
        let stats = engine.statistics();
        (
            resume_state_from_context(ctx, ResumePhase::Run),
            payload_from_engine(&engine, ResumePhase::Run, 7.0),
            (
                ctx.counters.clone(),
                ctx.time_s,
                ctx.normalization,
                ctx.rng.export_state(),
                ctx.state_flags,
                ctx.mobile_positions().to_vec(),
                ctx.lattice.mobile_tracker().to_vec(),
                stats.global().to_vec(),
                stats.mobile().to_vec(),
                stats.static_().to_vec(),
                stats.jump_statistics().map(|jump| jump.to_vec()),
            ),
        )
    };
    assert_ne!(
        interrupted.5,
        ascending_positions(resume_state.particles.as_slice()),
        "the interrupted state must carry a non-ascending live mobile identity"
    );

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let engine =
        KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume)).expect("resumed engine");
    let ctx = engine.context();
    assert_eq!(ctx.counters, interrupted.0);
    approx(ctx.time_s, interrupted.1, 0.0);
    assert_eq!(ctx.normalization, interrupted.2);
    assert_eq!(ctx.rng.export_state(), interrupted.3);
    assert_eq!(ctx.state_flags, interrupted.4);
    assert_eq!(ctx.mobile_positions(), interrupted.5.as_slice());
    assert_eq!(ctx.lattice.mobile_tracker(), interrupted.6.as_slice());
    assert_eq!(engine.statistics().global(), interrupted.7.as_slice());
    assert_eq!(engine.statistics().mobile(), interrupted.8.as_slice());
    assert_eq!(engine.statistics().static_(), interrupted.9.as_slice());
    assert_eq!(
        engine
            .statistics()
            .jump_statistics()
            .map(|jump| jump.to_vec()),
        interrupted.10
    );
}

#[test]
fn a_resume_restores_a_permuted_live_mobile_identity() {
    let job = reversible_pair_job(1e-16);
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = 100;
    resume_state.cycles = 100;
    let mut kmc_resume = payload(&fresh, ResumePhase::Run, 0, 200, 0.0);
    assert_eq!(kmc_resume.mobile_positions, vec![0, 2]);
    kmc_resume.mobile_positions = vec![2, 0];

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let engine = KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume))
        .expect("the valid permutation is accepted");
    assert_eq!(engine.context().mobile_positions(), &[2, 0]);
    let env0 = mocassin_solver::context::EnvId::new(0);
    let env2 = mocassin_solver::context::EnvId::new(2);
    assert_eq!(engine.context().lattice.mobile_tracker_id(env2), Some(0));
    assert_eq!(engine.context().lattice.mobile_tracker_id(env0), Some(1));
}

#[test]
fn a_resumed_run_preserves_the_compensated_time_sum() {
    let job = prerun_run_fixture();
    let mut interrupted_ctx = initialize(job.clone());
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let cancel = AtomicBool::new(false);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(21);
    let clock = ManualClock::default();
    let (resume_state, kmc_resume) = {
        let mut engine = KmcEngine::new(&mut interrupted_ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("interrupted run");
        (
            resume_state_from_context(engine.context(), ResumePhase::Run),
            payload_from_engine(&engine, ResumePhase::Run, 0.0),
        )
    };

    let mut reference_ctx = initialize(job.clone());
    let reference_time = {
        let mut engine = KmcEngine::new(&mut reference_ctx, options()).expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut RecordingStateSink::default(),
                &ManualClock::default(),
            )
            .expect("reference run");
        engine.context().time_s
    };

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let resumed_time = {
        let mut engine =
            KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume)).expect("resumed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut RecordingProgress::new(),
                &mut RecordingStateSink::default(),
                &ManualClock::default(),
            )
            .expect("resumed run");
        engine.context().time_s
    };
    approx(resumed_time, reference_time, 1e-12);
}

#[test]
fn resume_ignores_histograms_under_no_jump_logging() {
    let mut job = reversible_pair_job(1e-16);
    set_flags(
        &mut job,
        SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::NO_JUMP_LOGGING),
    );
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = 100;
    resume_state.cycles = 100;
    let mut kmc_resume = payload(&fresh, ResumePhase::Run, 0, 200, 0.0);
    kmc_resume.jump_statistics = Some(Vec::new());

    let mut resumed_ctx = resumed_context(&job, resume_state);
    let mut engine = KmcEngine::new(&mut resumed_ctx, resume_options(kmc_resume))
        .expect("histograms are ignored");
    assert!(engine.statistics().jump_statistics().is_none());
    let before = engine.statistics().mobile().to_vec();
    engine.run_cycle().expect("one accepted cycle");
    assert_ne!(engine.statistics().mobile(), before.as_slice());
}

#[test]
fn a_resumed_cycle_error_snapshot_uses_the_error_boundary_wall_time() {
    let mut job = minimal_job(&[2, 0, 1]);
    support::kmc::force_direction(&mut job, 0, 0, 2);
    set_raw_s1_kt(&mut job, 1e-16);
    job.settings.target_mcsp = 100;
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = 0;
    resume_state.cycles = 0;
    let kmc_resume = payload(&fresh, ResumePhase::Run, 0, 200, 10.0);

    let mut ctx = resumed_context(&job, resume_state);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = StepClock::new(Duration::from_secs(1));
    let error = {
        let mut engine =
            KmcEngine::new(&mut ctx, resume_options(kmc_resume)).expect("resumed engine");
        engine
            .run(&AtomicBool::new(false), &mut progress, &mut sink, &clock)
            .expect_err("the pool empties after one accepted cycle")
    };

    assert_eq!(error.exit_code().code(), 12);
    assert!(progress.entries.is_empty());
    assert_eq!(sink.writes.len(), 1);
    let error_write = &sink.writes[0];
    assert_eq!(error_write.reason, "error");
    assert!(error_write.is_final);
    approx(error_write.wall_time_s, 11.0, 1e-12);
}

#[test]
fn resume_requires_the_option_and_origin_to_agree() {
    let job = prerun_run_fixture();
    let fresh = initialize(job.clone());
    let payload = payload(&fresh, ResumePhase::Run, 20, 300, 0.0);
    let mut fresh_ctx = initialize(job.clone());
    let error = match KmcEngine::new(
        &mut fresh_ctx,
        KmcOptions {
            resume: Some(payload),
            ..options()
        },
    ) {
        Ok(_) => panic!("a fresh context cannot carry a resume payload"),
        Err(error) => error,
    };
    match error {
        KmcError::Context(ContextError::ResumeMismatch { what }) => {
            assert_eq!(what, "resume presence");
        }
        other => panic!("unexpected error {other}"),
    }

    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = 100;
    resume_state.cycles = 100;
    let mut resumed = resumed_context(&job, resume_state);
    let error = match KmcEngine::new(&mut resumed, options()) {
        Ok(_) => panic!("a resumed context needs a resume payload"),
        Err(error) => error,
    };
    match error {
        KmcError::Context(ContextError::ResumeMismatch { what }) => {
            assert_eq!(what, "resume presence");
        }
        other => panic!("unexpected error {other}"),
    }
}

fn expect_mismatch(
    job: &JobPackage,
    resume_state: ResumeState,
    mutate: impl FnOnce(&mut KmcResumeState),
    what: &'static str,
) {
    let mut ctx = resumed_context(job, resume_state);
    let prerun_goal = ctx.goals.prerun;
    let total_goal = ctx.goals.total;
    let mut kmc_resume = payload_from_context(&ctx, ResumePhase::Run, prerun_goal, total_goal);
    mutate(&mut kmc_resume);
    let error = match KmcEngine::new(
        &mut ctx,
        KmcOptions {
            resume: Some(kmc_resume),
            ..options()
        },
    ) {
        Ok(_) => panic!("the resume is rejected"),
        Err(error) => error,
    };
    match error {
        KmcError::Context(ContextError::ResumeMismatch { what: actual }) => {
            assert_eq!(actual, what);
        }
        other => panic!("unexpected error {other}"),
    }
}

fn payload_from_context(
    ctx: &SimulationContext,
    phase: ResumePhase,
    prerun_goal: u64,
    total_goal: u64,
) -> KmcResumeState {
    KmcResumeState {
        phase,
        prerun_goal,
        total_goal,
        wall_time_s: 0.0,
        mobile_positions: ctx.mobile_positions().to_vec(),
        trackers: zero_trackers(ctx),
        jump_statistics: Some(valid_histograms(ctx)),
    }
}

fn run_fixture() -> JobPackage {
    prerun_run_fixture()
}

fn run_resume_state(job: &JobPackage) -> ResumeState {
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = 100;
    resume_state.cycles = 100;
    resume_state
}

fn good_payload() -> (JobPackage, ResumeState, u64) {
    let job = run_fixture();
    let resume_state = run_resume_state(&job);
    let fresh = initialize(job.clone());
    let total = kmc_goals_of(&fresh).initial_total;
    (job, resume_state, total)
}

#[test]
fn resume_rejects_a_prerun_goal_mismatch() {
    let (job, resume_state, _) = good_payload();
    expect_mismatch(
        &job,
        resume_state,
        |payload| payload.prerun_goal += 1,
        "prerun goal",
    );
}

#[test]
fn resume_rejects_a_total_goal_below_initial() {
    let (job, resume_state, total) = good_payload();
    expect_mismatch(
        &job,
        resume_state,
        |payload| payload.total_goal = total - 1,
        "total goal",
    );
}

#[test]
fn resume_rejects_a_run_phase_below_the_prerun_goal() {
    let job = run_fixture();
    let mut resume_state = run_resume_state(&job);
    resume_state.mcs = 19;
    resume_state.cycles = 19;
    expect_mismatch(&job, resume_state, |_| {}, "run phase");
}

#[test]
fn resume_rejects_a_prerun_phase_without_a_pre_run() {
    let job = reversible_pair_job(1e-16);
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Prerun);
    resume_state.mcs = 0;
    resume_state.cycles = 0;
    expect_mismatch(
        &job,
        resume_state,
        |payload| {
            payload.phase = ResumePhase::Prerun;
            payload.prerun_goal = 0;
            payload.total_goal = fresh.goals.total;
        },
        "phase",
    );
}

#[test]
fn resume_rejects_tracker_length_mismatches() {
    let (job, resume_state, _) = good_payload();
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| payload.trackers.global.push([0.0; 3]),
        "tracker length",
    );
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| payload.trackers.mobile.push([0.0; 3]),
        "tracker length",
    );
    expect_mismatch(
        &job,
        resume_state,
        |payload| payload.trackers.static_.push([0.0; 3]),
        "tracker length",
    );
}

#[test]
fn resume_rejects_a_nonfinite_tracker_value() {
    let (job, resume_state, _) = good_payload();
    expect_mismatch(
        &job,
        resume_state,
        |payload| payload.trackers.mobile[0][0] = f64::NAN,
        "tracker value",
    );
}

#[test]
fn resume_rejects_mobile_mapping_corruption() {
    let (job, resume_state, _) = good_payload();
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| {
            payload.mobile_positions =
                vec![payload.mobile_positions[0]; payload.mobile_positions.len()]
        },
        "mobile mapping",
    );
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| payload.mobile_positions[0] = 1,
        "mobile mapping",
    );
    expect_mismatch(
        &job,
        resume_state,
        |payload| payload.mobile_positions[0] = 1_000,
        "mobile mapping",
    );
}

#[test]
fn resume_rejects_a_live_mapping_set_mismatch() {
    let job = support::populated_kmc();
    let fresh = initialize(job.clone());
    let mut resume_state = resume_state_from_context(&fresh, ResumePhase::Run);
    resume_state.mcs = fresh.goals.prerun;
    resume_state.cycles = fresh.goals.prerun;
    expect_mismatch(
        &job,
        resume_state,
        |payload| {
            payload.mobile_positions = vec![0; payload.mobile_positions.len()];
        },
        "mobile mapping",
    );
}

#[test]
fn resume_rejects_histogram_presence_and_length_mismatches() {
    let (job, resume_state, _) = good_payload();
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| payload.jump_statistics = None,
        "jump statistics length",
    );
    expect_mismatch(
        &job,
        resume_state,
        |payload| {
            let entry = payload.jump_statistics.as_ref().expect("logging")[0].clone();
            payload
                .jump_statistics
                .as_mut()
                .expect("logging")
                .push(entry);
        },
        "jump statistics length",
    );
}

#[test]
fn resume_rejects_histogram_range_and_inverse_step_mismatches() {
    let (job, resume_state, _) = good_payload();
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| {
            payload.jump_statistics.as_mut().expect("logging")[0]
                .edge
                .min_ev = 1.0
        },
        "jump statistics range",
    );
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| {
            payload.jump_statistics.as_mut().expect("logging")[0]
                .edge
                .bins
                .pop();
        },
        "jump statistics range",
    );
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| {
            payload.jump_statistics.as_mut().expect("logging")[0]
                .edge
                .inverse_step = 0.0;
        },
        "jump statistics range",
    );
    expect_mismatch(
        &job,
        resume_state,
        |payload| {
            payload.jump_statistics.as_mut().expect("logging")[0]
                .edge
                .inverse_step += 1.0;
        },
        "jump statistics range",
    );
}

#[test]
fn resume_rejects_a_nonfinite_histogram_value_before_the_range_check() {
    let (job, resume_state, _) = good_payload();
    expect_mismatch(
        &job,
        resume_state,
        |payload| {
            payload.jump_statistics.as_mut().expect("logging")[0]
                .edge
                .max_ev = f64::NAN
        },
        "jump statistics value",
    );
}

#[test]
fn resume_rejects_cycles_below_mcs() {
    let (job, mut resume_state, _) = good_payload();
    resume_state.cycles = resume_state.mcs - 1;
    expect_mismatch(&job, resume_state, |_| {}, "cycles");
}

#[test]
fn resume_rejects_a_negative_or_nonfinite_wall_time() {
    let (job, resume_state, _) = good_payload();
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| payload.wall_time_s = -1.0,
        "wall time",
    );
    expect_mismatch(
        &job,
        resume_state.clone(),
        |payload| payload.wall_time_s = f64::NAN,
        "wall time",
    );
    expect_mismatch(
        &job,
        resume_state,
        |payload| payload.wall_time_s = f64::INFINITY,
        "wall time",
    );
}

#[test]
fn a_malformed_resume_preempts_the_statistics_cap() {
    let (job, resume_state, total) = good_payload();
    let mut ctx = resumed_context(&job, resume_state);
    let mut kmc_resume = payload_from_context(&ctx, ResumePhase::Run, 20, total);
    kmc_resume.total_goal = total - 1;
    let error = match KmcEngine::new(
        &mut ctx,
        KmcOptions {
            max_statistics_bytes: 1,
            resume: Some(kmc_resume),
            ..options()
        },
    ) {
        Ok(_) => panic!("the malformed resume is rejected"),
        Err(error) => error,
    };
    match error {
        KmcError::Context(ContextError::ResumeMismatch { what }) => {
            assert_eq!(what, "total goal");
        }
        other => panic!("unexpected error {other}"),
    }
}

#[test]
fn an_invalid_jump_log_max_ev_preempts_a_histogram_resume_mismatch() {
    let (job, resume_state, total) = good_payload();
    let mut ctx = resumed_context(&job, resume_state);
    let mut kmc_resume = payload_from_context(&ctx, ResumePhase::Run, 20, total);
    kmc_resume.jump_statistics.as_mut().expect("logging")[0]
        .edge
        .min_ev = 1.0;
    let error = match KmcEngine::new(
        &mut ctx,
        KmcOptions {
            jump_log_max_ev: 0.0,
            resume: Some(kmc_resume),
            ..options()
        },
    ) {
        Ok(_) => panic!("the invalid option is rejected"),
        Err(error) => error,
    };
    match error {
        KmcError::Context(ContextError::InvalidInput { what, .. }) => {
            assert_eq!(what, "jump_log_max_ev");
        }
        other => panic!("unexpected error {other}"),
    }
}
