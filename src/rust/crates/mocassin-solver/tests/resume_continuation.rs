// SPDX-License-Identifier: MIT

//! Real write -> read -> resume continuation acceptance for 18B.

mod support;

use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use mocassin_solver::context::{
    ContextError, ContextOptions, InitOutcome, ResumePhase, SimulationContext,
};
use mocassin_solver::kmc::{
    Clock, JumpStatistics, KmcAbort, KmcEngine, KmcError, KmcOptions, KmcPhase, KmcProgress,
    KmcSummary, ProgressSink, StateSink,
};
use mocassin_solver::state::{FileStateSink, FileStateSource};
use mocassin_types::JobPackage;

use support::initialize;
use support::kmc::{
    ManualClock, NoopProgress, RecordingProgress, RecordingStateSink, enable_prerun,
    reversible_pair_job,
};
use support::state::{TestDir, read};

fn options<'a>() -> KmcOptions<'a> {
    KmcOptions {
        frequency_precheck: false,
        ..KmcOptions::default()
    }
}

fn job() -> JobPackage {
    let mut job = reversible_pair_job(1e-16);
    job.settings.target_mcsp = 100;
    job.settings.write_out_count = 0;
    job.settings.pre_run_mcsp = 0;
    job.settings.time_limit_s = None;
    job.settings.min_success_rate = None;
    job.settings.normalization_energy_ev = None;
    job
}

fn prerun_job() -> JobPackage {
    let mut job = job();
    enable_prerun(&mut job, 10);
    job
}

#[derive(Debug)]
struct Stats {
    global: Vec<[f64; 3]>,
    mobile: Vec<[f64; 3]>,
    static_: Vec<[f64; 3]>,
    jump: Option<Vec<JumpStatistics>>,
}

fn stats(engine: &KmcEngine<'_>) -> Stats {
    Stats {
        global: engine.statistics().global().to_vec(),
        mobile: engine.statistics().mobile().to_vec(),
        static_: engine.statistics().static_().to_vec(),
        jump: engine
            .statistics()
            .jump_statistics()
            .map(|entries| entries.to_vec()),
    }
}

fn run_engine(
    job: JobPackage,
    sink: &mut dyn StateSink,
    cancel: &AtomicBool,
    progress: &mut dyn ProgressSink,
    clock: &dyn Clock,
) -> (KmcSummary, SimulationContext, Stats) {
    let mut context = initialize(job);
    let (summary, stats) = {
        let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
        let summary = engine.run(cancel, progress, sink, clock).expect("run");
        (summary, stats(&engine))
    };
    (summary, context, stats)
}

fn reference(job: JobPackage) -> (KmcSummary, SimulationContext, Stats) {
    let mut sink = RecordingStateSink::default();
    run_engine(
        job,
        &mut sink,
        &AtomicBool::new(false),
        &mut NoopProgress,
        &ManualClock::default(),
    )
}

fn approx(actual: f64, expected: f64, tolerance: f64) {
    assert!(
        (actual - expected).abs() <= tolerance,
        "expected {expected}, got {actual}"
    );
}

fn assert_vec3(actual: &[[f64; 3]], expected: &[[f64; 3]]) {
    assert_eq!(actual.len(), expected.len());
    for (actual, expected) in actual.iter().zip(expected) {
        for (actual, expected) in actual.iter().zip(expected) {
            approx(*actual, *expected, 1e-12);
        }
    }
}

fn counter_total(counters: &[mocassin_solver::context::ParticleCounters]) -> u64 {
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

fn ascending(lattice: &[u8]) -> Vec<u32> {
    lattice
        .iter()
        .enumerate()
        .filter_map(|(environment, &particle)| (particle != 0).then_some(environment as u32))
        .collect()
}

fn resumed_context(
    job: &JobPackage,
    loaded: &mocassin_solver::state::LoadedResume,
) -> SimulationContext {
    let options = ContextOptions {
        resume: Some(loaded.resume.clone()),
        ..ContextOptions::default()
    };
    match SimulationContext::initialize(job.clone(), &options, None).expect("resume initializes") {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("a non-completed state must resume"),
    }
}

fn assert_restored(
    resumed: &Stats,
    interrupted: &Stats,
    context: &SimulationContext,
    live: &[u32],
) {
    assert_eq!(context.mobile_positions(), live);
    assert_eq!(resumed.global, interrupted.global);
    assert_eq!(resumed.mobile, interrupted.mobile);
    assert_eq!(resumed.static_, interrupted.static_);
    assert_eq!(resumed.jump, interrupted.jump);
}

fn assert_final_matches_reference(
    summary: &KmcSummary,
    context: &SimulationContext,
    stats: &Stats,
    reference: &(KmcSummary, SimulationContext, Stats),
) {
    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(context.counters, reference.1.counters);
    assert_eq!(context.rng.export_state(), reference.1.rng.export_state());
    assert_eq!(context.normalization, reference.1.normalization);
    assert_eq!(context.mobile_positions(), reference.1.mobile_positions());
    approx(context.time_s, reference.1.time_s, 1e-12);
    assert_vec3(&stats.global, &reference.2.global);
    assert_vec3(&stats.mobile, &reference.2.mobile);
    assert_vec3(&stats.static_, &reference.2.static_);
    assert_eq!(stats.jump, reference.2.jump);
}

struct CancelAtPreRunGoal<'a> {
    cancel: &'a AtomicBool,
}

impl ProgressSink for CancelAtPreRunGoal<'_> {
    fn on_progress(&mut self, progress: &KmcProgress) {
        if progress.phase == KmcPhase::Prerun && progress.mcs >= progress.goal {
            self.cancel.store(true, Ordering::Relaxed);
        }
    }

    fn on_finish(&mut self, _summary: &KmcSummary) {}
}

fn zero_global_tracker_job() -> JobPackage {
    let mut job = job();
    let model = Arc::make_mut(&mut job.model);
    model.structure.global_tracker_count = 0;
    model.counts.global_tracker_count = 0;
    model.transitions.global_tracker_mapping.fill(-1);
    for rule in &mut model.transitions.rules {
        rule.tracker_order.fill(0xff);
    }
    job
}

#[test]
fn a_real_interrupted_run_resumes_from_run_mcs_and_continues_identically() {
    let directory = TestDir::new("resume-continuation-core");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::new();
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(21);
    let (interrupted, interrupted_context, interrupted_stats) =
        run_engine(job.clone(), &mut sink, &cancel, &mut progress, &clock);
    assert_eq!(interrupted.abort, KmcAbort::Cancelled);
    assert_eq!(interrupted.phase, KmcPhase::Main);
    let live = interrupted_context.mobile_positions().to_vec();
    let state = read(&directory.path().join("run.mcs"));
    assert_ne!(live, ascending(state.lattice.as_ref()));

    let reference = reference(job.clone());
    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the interrupted run loads");
    assert_eq!(loaded.resume.phase, ResumePhase::Run);
    assert_eq!(loaded.kmc.mobile_positions, live);
    assert_eq!(
        loaded.resume.mobile_positions,
        Some(ascending(state.lattice.as_ref()))
    );

    let mut context = resumed_context(&job, &loaded);
    let mut sink = FileStateSink::new(directory.path());
    let (summary, resumed_stats) = {
        let mut engine = KmcEngine::new(
            &mut context,
            KmcOptions {
                resume: Some(loaded.kmc),
                ..options()
            },
        )
        .expect("resumed engine");
        let restored = stats(&engine);
        assert_restored(&restored, &interrupted_stats, engine.context(), &live);
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut NoopProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run");
        (summary, stats(&engine))
    };

    assert_final_matches_reference(&summary, &context, &resumed_stats, &reference);
    let final_state = read(&directory.path().join("run.mcs"));
    assert_eq!(final_state.metadata.mcs_count, summary.mcs);
    assert_eq!(final_state.metadata.total_goal, summary.goals.total);
}

#[test]
fn a_resumed_run_restores_the_live_mobile_identity_and_trackers() {
    let directory = TestDir::new("resume-continuation-identity");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::new();
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(21);
    let (_interrupted, interrupted_context, interrupted_stats) =
        run_engine(job.clone(), &mut sink, &cancel, &mut progress, &clock);
    let live = interrupted_context.mobile_positions().to_vec();
    let state = read(&directory.path().join("run.mcs"));
    assert_ne!(live, ascending(state.lattice.as_ref()));

    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the interrupted run loads");
    let mut context = resumed_context(&job, &loaded);
    let engine = KmcEngine::new(
        &mut context,
        KmcOptions {
            resume: Some(loaded.kmc),
            ..options()
        },
    )
    .expect("resumed engine");
    assert_eq!(engine.context().mobile_positions(), live);
    assert_eq!(stats(&engine).mobile, interrupted_stats.mobile);
    assert_eq!(stats(&engine).jump, interrupted_stats.jump);
}

#[test]
fn a_real_pre_run_checkpoint_continues_through_the_reset_to_completion() {
    let directory = TestDir::new("resume-continuation-prerun");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::new();
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(1);
    let (interrupted, _context, _stats) =
        run_engine(job.clone(), &mut sink, &cancel, &mut progress, &clock);
    assert_eq!(interrupted.abort, KmcAbort::Cancelled);
    assert_eq!(interrupted.phase, KmcPhase::Prerun);
    assert!(!directory.path().join("run.mcs").exists());

    let reference = reference(job.clone());
    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the pre-run checkpoint loads");
    assert_eq!(loaded.resume.phase, ResumePhase::Prerun);
    assert_eq!(loaded.kmc.phase, ResumePhase::Prerun);
    let mut context = resumed_context(&job, &loaded);
    let mut sink = FileStateSink::new(directory.path());
    let (summary, stats) = {
        let mut engine = KmcEngine::new(
            &mut context,
            KmcOptions {
                resume: Some(loaded.kmc),
                ..options()
            },
        )
        .expect("resumed engine");
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut NoopProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run");
        (summary, stats(&engine))
    };

    assert_final_matches_reference(&summary, &context, &stats, &reference);
}

#[test]
fn a_real_pre_run_overshoot_is_added_once() {
    let directory = TestDir::new("resume-continuation-overshoot");
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 199);
    job.settings.target_mcsp = 1;
    let mut sink = FileStateSink::new(directory.path());
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = CancelAtPreRunGoal { cancel: &cancel };
    let (interrupted, _context, _stats) =
        run_engine(job.clone(), &mut sink, &cancel, &mut progress, &clock);
    assert_eq!(interrupted.abort, KmcAbort::Cancelled);
    assert_eq!(interrupted.phase, KmcPhase::Prerun);
    assert!(!directory.path().join("run.mcs").exists());
    let state = read(&directory.path().join("prerun.mcs"));
    assert!(state.metadata.mcs_count >= state.metadata.prerun_goal);

    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the pre-run crossing loads");
    assert_eq!(loaded.kmc.prerun_goal, state.metadata.prerun_goal);
    assert_eq!(loaded.kmc.total_goal, state.metadata.total_goal);
    let interrupted_mcs = loaded.resume.mcs;
    let overshoot = interrupted_mcs - loaded.kmc.prerun_goal;
    let initial = loaded.kmc.total_goal;
    assert_eq!(initial, 400);
    let expected_total = initial + overshoot;

    let mut context = resumed_context(&job, &loaded);
    let mut sink = FileStateSink::new(directory.path());
    let summary = {
        let mut engine = KmcEngine::new(
            &mut context,
            KmcOptions {
                resume: Some(loaded.kmc),
                ..options()
            },
        )
        .expect("resumed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    assert_eq!(summary.goals.total, expected_total);
    assert!(summary.mcs >= expected_total);
    assert!(summary.mcs - expected_total < 4);
    assert_eq!(
        counter_total(&context.counters.per_particle),
        summary.mcs - interrupted_mcs
    );
    let final_state = read(&directory.path().join("run.mcs"));
    assert_eq!(final_state.metadata.mcs_count, summary.mcs);
    assert_eq!(final_state.metadata.total_goal, summary.goals.total);
    assert_eq!(final_state.metadata.prerun_goal, state.metadata.prerun_goal);
}

#[test]
fn a_completed_run_state_is_already_completed() {
    let directory = TestDir::new("resume-continuation-completed");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    let (summary, _context, _stats) = run_engine(
        job.clone(),
        &mut sink,
        &AtomicBool::new(false),
        &mut NoopProgress,
        &ManualClock::default(),
    );
    assert_eq!(summary.abort, KmcAbort::Completed);
    let before = std::fs::read(directory.path().join("run.mcs")).expect("read before");
    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the completed state loads");
    assert_eq!(loaded.resume.phase, ResumePhase::Completed);
    assert_eq!(loaded.kmc.phase, ResumePhase::Completed);
    assert_eq!(loaded.kmc.total_goal, summary.goals.total);

    let options = ContextOptions {
        resume: Some(loaded.resume),
        ..ContextOptions::default()
    };
    match SimulationContext::initialize(job, &options, None).expect("completed initializes") {
        InitOutcome::AlreadyCompleted { mcs, total_goal } => {
            assert_eq!(mcs, summary.mcs);
            assert_eq!(total_goal, summary.goals.total);
        }
        InitOutcome::Ready(_) => panic!("a completed state must not resume"),
    }
    let after = std::fs::read(directory.path().join("run.mcs")).expect("read after");
    assert_eq!(before, after, "the completed path writes no state");
}

#[test]
fn a_resumed_run_uses_the_cumulative_wall_clock_base() {
    let directory = TestDir::new("resume-continuation-wall");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    let cancel = AtomicBool::new(false);
    let interrupted_clock = ManualClock::default();
    let mut progress =
        RecordingProgress::with_clock(&interrupted_clock, &[Duration::from_secs(1); 30]);
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(2);
    let (interrupted, _context, _stats) = run_engine(
        job.clone(),
        &mut sink,
        &cancel,
        &mut progress,
        &interrupted_clock,
    );
    assert_eq!(interrupted.abort, KmcAbort::Cancelled);
    assert!(interrupted.wall_time_s > 0.0);

    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the interrupted state loads");
    let base = loaded.kmc.wall_time_s;
    assert_eq!(base, interrupted.wall_time_s);
    let mut context = resumed_context(&job, &loaded);
    let mut sink = FileStateSink::new(directory.path());
    let summary = {
        let mut engine = KmcEngine::new(
            &mut context,
            KmcOptions {
                resume: Some(loaded.kmc),
                ..options()
            },
        )
        .expect("resumed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    approx(summary.wall_time_s, base, 1e-12);
    let final_state = read(&directory.path().join("run.mcs"));
    approx(final_state.metadata.wall_time_s.expect("wall"), base, 1e-12);
}

#[test]
fn a_zero_global_tracker_job_resumes_with_empty_histograms() {
    let directory = TestDir::new("resume-continuation-zero-trackers");
    let job = zero_global_tracker_job();
    let mut sink = FileStateSink::new(directory.path());
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::new();
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(2);
    let (interrupted, _context, _stats) =
        run_engine(job.clone(), &mut sink, &cancel, &mut progress, &clock);
    assert_eq!(interrupted.abort, KmcAbort::Cancelled);
    let state = read(&directory.path().join("run.mcs"));
    assert_eq!(state.metadata.tracker_counts.global, 0);
    assert!(state.jump_statistics.as_ref().is_some_and(Vec::is_empty));

    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the zero-tracker state loads");
    assert_eq!(
        loaded.kmc.jump_statistics,
        Some(Vec::<JumpStatistics>::new())
    );
    let mut context = resumed_context(&job, &loaded);
    let mut sink = FileStateSink::new(directory.path());
    let summary = {
        let mut engine = KmcEngine::new(
            &mut context,
            KmcOptions {
                resume: Some(loaded.kmc),
                ..options()
            },
        )
        .expect("the empty histogram set is accepted for zero trackers");
        assert!(
            engine
                .statistics()
                .jump_statistics()
                .is_some_and(|entries| entries.is_empty())
        );
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
}

#[test]
fn a_resumed_run_rejects_a_different_jump_log_max_ev() {
    let directory = TestDir::new("resume-continuation-max-ev");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::new();
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(21);
    let (_interrupted, _context, _stats) =
        run_engine(job.clone(), &mut sink, &cancel, &mut progress, &clock);
    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the interrupted state loads");
    let mut context = resumed_context(&job, &loaded);
    let error = match KmcEngine::new(
        &mut context,
        KmcOptions {
            resume: Some(loaded.kmc),
            jump_log_max_ev: 10.0,
            ..options()
        },
    ) {
        Ok(_) => panic!("a different histogram range is rejected"),
        Err(error) => error,
    };
    match error {
        KmcError::Context(ContextError::ResumeMismatch { what }) => {
            assert_eq!(what, "jump statistics range");
        }
        other => panic!("unexpected error {other}"),
    }
}
