// SPDX-License-Identifier: MIT

//! 17C MMC real write -> read -> context -> engine continuation acceptance tests.

mod support;

use std::fs;
use std::path::PathBuf;
use std::sync::Arc;
use std::sync::atomic::AtomicBool;
use std::time::Duration;

use mocassin_solver::context::{
    ContextError, ContextOptions, InitOutcome, ResumePhase, SimulationContext,
};
use mocassin_solver::mmc;
use mocassin_solver::mmc::{
    MmcAbort, MmcEnergySample, MmcEngine, MmcError, MmcOptions, MmcOutcome, MmcProgress,
    MmcProgressSink, MmcResumePhase, MmcStateSink, MmcStateSinkError, MmcStateSnapshot, MmcSummary,
};
use mocassin_solver::state::{FileStateSource, LoadedMmcResume, MmcFileStateSink};
use mocassin_state::{McsState, StateWriter};
use mocassin_types::{JobPackage, SimulationKind};

use support::initialize;
use support::kmc::ManualClock;
use support::mmc::{
    NoopMmcProgress, RecordedMmcWrite, RecordingMmcProgress, RecordingMmcStateSink,
    set_break_settings, set_no_saving, set_result_sample, set_target_mcsp, set_time_limit,
    set_write_out_count, three_site,
};
use support::state::{TestDir, read};

fn valid_signature(mut job: JobPackage) -> JobPackage {
    Arc::make_mut(&mut job.model).signature = "a".repeat(64);
    job
}

fn job(seed: u8) -> JobPackage {
    let mut job = valid_signature(three_site(false, 0.0, [1, 2, 2], 1000.0, seed));
    set_target_mcsp(&mut job, 10);
    set_write_out_count(&mut job, 0);
    job
}

fn resumed_context(
    job: &JobPackage,
    resume: mocassin_solver::context::ResumeState,
) -> SimulationContext {
    match SimulationContext::initialize(
        job.clone(),
        &ContextOptions {
            resume: Some(resume),
            ..ContextOptions::default()
        },
        None,
    )
    .expect("resume initializes")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("a Run resume must initialize"),
    }
}

fn load(job: &JobPackage, directory: &TestDir) -> LoadedMmcResume {
    FileStateSource::new(directory.path())
        .load_mmc(job)
        .expect("MMC resume loads")
}

fn wait_for_checkpoint(job: JobPackage, directory: &TestDir, cancel_on: usize) -> McsState {
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut sink = MmcFileStateSink::new(directory.path());
    let mut progress = RecordingMmcProgress::new();
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(cancel_on);
    let summary = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("interrupted run")
    };
    assert!(
        matches!(summary.abort, MmcAbort::Cancelled | MmcAbort::TimeLimit),
        "unexpected abort {:?}",
        summary.abort
    );
    read(&directory.path().join("run.mcs"))
}

/// Captures the first intermediate `running` state write and still lets the run finish.
struct CapturingSink {
    inner: MmcFileStateSink,
    run_path: PathBuf,
    checkpoint_path: PathBuf,
    captured: bool,
}

impl CapturingSink {
    fn new(directory: &TestDir, checkpoint_path: PathBuf) -> Self {
        Self {
            inner: MmcFileStateSink::new(directory.path()),
            run_path: directory.path().join("run.mcs"),
            checkpoint_path,
            captured: false,
        }
    }
}

impl MmcStateSink for CapturingSink {
    fn write(&mut self, snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError> {
        let is_final = snapshot.is_final;
        self.inner.write(snapshot)?;
        if !is_final && !self.captured {
            fs::copy(&self.run_path, &self.checkpoint_path)
                .map_err(|error| MmcStateSinkError::new(error.to_string()))?;
            self.captured = true;
        }
        Ok(())
    }
}

fn make_running_checkpoint(
    job: JobPackage,
    source_dir: &TestDir,
    checkpoint_dir: &TestDir,
    advances: &[Duration],
) -> McsState {
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let checkpoint_path = checkpoint_dir.path().join("run.mcs");
    let mut sink = CapturingSink::new(source_dir, checkpoint_path.clone());
    let mut progress = RecordingMmcProgress::with_clock(&clock, advances);
    let summary = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, MmcAbort::Completed);
    read(&checkpoint_path)
}

fn run_resumed(
    job: &JobPackage,
    loaded: LoadedMmcResume,
    sink: &mut dyn MmcStateSink,
    clock: &ManualClock,
) -> (MmcSummary, SimulationContext, Vec<MmcEnergySample>, Vec<u8>) {
    let mut context = resumed_context(job, loaded.resume);
    let cancel = AtomicBool::new(false);
    let mut progress = NoopMmcProgress;
    let (summary, samples) = {
        let mut engine = MmcEngine::new(
            &mut context,
            MmcOptions {
                resume: Some(loaded.mmc),
                ..MmcOptions::default()
            },
        )
        .expect("resumed engine");
        let summary = engine
            .run(&cancel, &mut progress, sink, clock)
            .expect("resumed run");
        (summary, engine.statistics().energy_samples().to_vec())
    };
    let rng = context.rng.export_state().to_bytes().to_vec();
    (summary, context, samples, rng)
}

fn assert_writes_equal(left: &[RecordedMmcWrite], right: &[RecordedMmcWrite]) {
    assert_eq!(left.len(), right.len());
    for (left, right) in left.iter().zip(right) {
        assert_eq!(left.reason, right.reason);
        assert_eq!(left.is_final, right.is_final);
        assert_eq!(left.wall_time_s, right.wall_time_s);
        assert_eq!(left.goals, right.goals);
        assert_eq!(left.mcs, right.mcs);
        assert_eq!(left.cycles, right.cycles);
        assert_eq!(left.time_s, right.time_s);
        assert_eq!(left.kind, right.kind);
        assert_eq!(left.sample_count, right.sample_count);
        assert_eq!(left.accepted, right.accepted);
        assert_eq!(left.rejected, right.rejected);
        assert_eq!(left.blocked, right.blocked);
        assert_eq!(left.lattice_energy_ev, right.lattice_energy_ev);
        assert_eq!(left.particles, right.particles);
        assert_eq!(left.counters, right.counters);
    }
}

fn cycle_outcomes_from_resume(
    job: &JobPackage,
    loaded: LoadedMmcResume,
) -> (Vec<MmcOutcome>, SimulationContext) {
    let mut context = resumed_context(job, loaded.resume);
    let mut engine = MmcEngine::new(
        &mut context,
        MmcOptions {
            resume: Some(loaded.mmc),
            ..MmcOptions::default()
        },
    )
    .expect("resumed engine");
    let target = engine.goals().target_mcs;
    let mut outcomes = Vec::new();
    let mut attempts = 0_u64;
    while engine.context().counters.mcs < target {
        outcomes.push(engine.run_cycle().expect("cycle"));
        attempts += 1;
        assert!(
            attempts < 100_000,
            "run_cycle loop did not reach the target"
        );
    }
    drop(engine);
    (outcomes, context)
}

#[test]
fn a_real_interrupted_mmc_run_resumes_from_run_mcs_and_is_deterministic_from_the_checkpoint() {
    let job = job(3);
    let source_dir = TestDir::new("mmc-cont-checkpoint");
    let state = wait_for_checkpoint(job.clone(), &source_dir, 8);
    assert_eq!(state.metadata.abort_reason, "cancelled");
    let loaded = load(&job, &source_dir);
    assert_eq!(loaded.resume.phase, ResumePhase::Run);
    assert_eq!(loaded.mmc.phase, MmcResumePhase::Run);
    assert!(loaded.resume.mobile_positions.is_none());
    assert_eq!(
        loaded.mmc.goals.target_mcs,
        mmc::MmcGoals::for_mmc(job.settings.target_mcsp, 3)
            .expect("goals")
            .target_mcs
    );

    let restored = resumed_context(&job, loaded.resume.clone());
    let lattice: Vec<u8> = restored
        .lattice
        .particles()
        .iter()
        .map(|particle| particle.get())
        .collect();
    assert_eq!(lattice.as_slice(), state.lattice.as_ref());
    assert_eq!(restored.counters.cycles, state.metadata.cycle_count);
    assert_eq!(restored.counters.mcs, state.metadata.mcs_count);
    assert!(restored.trackers.mobile_positions.is_empty());
    assert_eq!(
        restored.rng.export_state().to_bytes().as_slice(),
        state.metadata.rng_state.as_ref()
    );
    drop(restored);

    // The selection pool is rebuilt in fresh ascending-environment order at resume; the live
    // swap_remove/append member order is not persisted or restored. This test therefore proves determinism
    // from the restored checkpoint, not uninterrupted-equivalent trajectory equality (design §3.6).
    let clock = ManualClock::default();
    let mut sink_a = RecordingMmcStateSink::default();
    let (summary_a, context_a, samples_a, rng_a) =
        run_resumed(&job, loaded.clone(), &mut sink_a, &clock);
    let mut sink_b = RecordingMmcStateSink::default();
    let (summary_b, context_b, samples_b, rng_b) =
        run_resumed(&job, loaded.clone(), &mut sink_b, &clock);

    assert_eq!(summary_a.abort, MmcAbort::Completed);
    assert_eq!(summary_a, summary_b);
    assert_eq!(context_a.counters, context_b.counters);
    assert_eq!(context_a.lattice.particles(), context_b.lattice.particles());
    assert_eq!(rng_a, rng_b);
    assert_eq!(samples_a, samples_b);
    assert_writes_equal(&sink_a.writes, &sink_b.writes);
    let final_a = sink_a.writes.last().expect("final write");
    let final_b = sink_b.writes.last().expect("final write");
    assert!(final_a.is_final && final_b.is_final);
    assert_eq!(final_a.reason, "completed");
    assert_eq!(final_a.mcs, summary_a.mcs);
    assert_eq!(final_a.sample_count, samples_a.len());
    assert_eq!(final_a.particles.as_slice(), context_a.lattice.particles());
    assert_eq!(final_a.counters, context_a.counters.per_particle);
    assert_eq!(
        final_a.accepted,
        final_a
            .counters
            .iter()
            .map(|counter| counter.success)
            .sum::<u64>()
    );
    assert!(summary_a.mcs >= summary_a.target_mcs);

    let (outcomes_a, cycle_context_a) = cycle_outcomes_from_resume(&job, loaded.clone());
    let (outcomes_b, cycle_context_b) = cycle_outcomes_from_resume(&job, loaded);
    assert!(!outcomes_a.is_empty());
    assert_eq!(outcomes_a, outcomes_b);
    assert_eq!(cycle_context_a.counters, cycle_context_b.counters);
    assert_eq!(
        cycle_context_a.lattice.particles(),
        cycle_context_b.lattice.particles()
    );
    assert_eq!(
        cycle_context_a.rng.export_state().to_bytes(),
        cycle_context_b.rng.export_state().to_bytes()
    );
}

#[test]
fn a_resumed_mmc_run_preserves_the_running_checkpoint_and_uses_cumulative_wall_time() {
    let mut job = job(9);
    set_write_out_count(&mut job, 1);
    let source_dir = TestDir::new("mmc-running-source");
    let checkpoint_dir = TestDir::new("mmc-running-checkpoint");
    let advances = vec![Duration::from_secs(1); 120];
    let state = make_running_checkpoint(job.clone(), &source_dir, &checkpoint_dir, &advances);
    assert_eq!(state.metadata.abort_reason, "running");
    let base = state.metadata.wall_time_s.expect("wall time");
    assert!(base > 0.0);

    let loaded = load(&job, &checkpoint_dir);
    assert_eq!(loaded.mmc.wall_time_s, base);
    let mut sink = RecordingMmcStateSink::default();
    let clock = ManualClock::default();
    let (summary, context, _samples, _rng) = run_resumed(&job, loaded, &mut sink, &clock);
    assert_eq!(summary.abort, MmcAbort::Completed);
    let _ = context;
    assert!((summary.wall_time_s - base).abs() < 1e-9);
    let last = sink.writes.last().expect("final write");
    assert!((last.wall_time_s - base).abs() < 1e-9);
    assert!((summary.mcs_rate - summary.mcs as f64 / base).abs() < 1e-9);
}

#[test]
fn a_resumed_mmc_run_restores_samples_and_continues_the_sample_schedule() {
    let mut job = job(11);
    set_result_sample(&mut job, Some(1));
    let source_dir = TestDir::new("mmc-samples-checkpoint");
    let state = wait_for_checkpoint(job.clone(), &source_dir, 8);
    assert!(!state.energy_samples.is_empty());
    let loaded = load(&job, &source_dir);
    let mut sink = RecordingMmcStateSink::default();
    let clock = ManualClock::default();
    let (summary, _context, samples, _rng) = run_resumed(&job, loaded, &mut sink, &clock);
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert_eq!(
        &samples[..state.energy_samples.len()],
        loaded_mmc_samples(&state).as_slice()
    );
    let mut previous_mcs: Option<u64> = None;
    for sample in &samples {
        if let Some(previous) = previous_mcs {
            assert!(sample.mcs > previous);
        }
        previous_mcs = Some(sample.mcs);
    }
    for window in samples.windows(2) {
        let previous = window[0];
        let current = window[1];
        let accepted = current.mcs - previous.mcs;
        let expected = (current.lattice_energy_ev - previous.lattice_energy_ev) / accepted as f64;
        assert!((current.mean_accepted_delta_ev - expected).abs() < 1e-8);
    }
}

fn loaded_mmc_samples(state: &McsState) -> Vec<MmcEnergySample> {
    state
        .energy_samples
        .iter()
        .map(|sample| MmcEnergySample {
            mcs: sample.mcs,
            lattice_energy_ev: sample.lattice_energy_ev,
            mean_accepted_delta_ev: sample.accepted_delta_ev,
        })
        .collect()
}

#[test]
fn a_resumed_mmc_run_without_a_prior_sample_starts_the_sample_window_at_resume() {
    let mut job = job(13);
    set_result_sample(&mut job, Some(1000));
    set_write_out_count(&mut job, 1);
    let source_dir = TestDir::new("mmc-nosample-source");
    let checkpoint_dir = TestDir::new("mmc-nosample-checkpoint");
    let state = make_running_checkpoint(job.clone(), &source_dir, &checkpoint_dir, &[]);
    assert!(state.energy_samples.is_empty());
    let checkpoint_energy = state.metadata.lattice_energy_ev;
    let checkpoint_mcs = state.metadata.mcs_count;
    let loaded = load(&job, &checkpoint_dir);
    let mut sink = RecordingMmcStateSink::default();
    let clock = ManualClock::default();
    let (summary, _context, samples, _rng) = run_resumed(&job, loaded, &mut sink, &clock);
    assert_eq!(summary.abort, MmcAbort::Completed);
    let final_sample = *samples.last().expect("final sample");
    assert!(final_sample.mcs > checkpoint_mcs);
    let accepted = final_sample.mcs - checkpoint_mcs;
    let expected = (final_sample.lattice_energy_ev - checkpoint_energy) / accepted as f64;
    assert!(final_sample.mean_accepted_delta_ev.is_finite());
    assert!((final_sample.mean_accepted_delta_ev - expected).abs() < 1e-8);
}

#[test]
fn a_resumed_mmc_run_restarts_the_break_check_window() {
    let mut job = valid_signature(three_site(true, 0.1, [1, 2, 2], 300.0, 15));
    set_break_settings(&mut job, Some(100.0), Some(21), Some(0));
    set_target_mcsp(&mut job, 100);
    let source_dir = TestDir::new("mmc-break-restart");
    let state = wait_for_checkpoint(job.clone(), &source_dir, 5);
    let checkpoint_mcs = state.metadata.mcs_count;
    assert!(state.metadata.abort_reason == "cancelled");
    let loaded = load(&job, &source_dir);
    assert_eq!(loaded.mmc.phase, MmcResumePhase::Run);
    let mut sink = RecordingMmcStateSink::default();
    let clock = ManualClock::default();
    let (summary, _context, _samples, _rng) = run_resumed(&job, loaded, &mut sink, &clock);
    assert_eq!(summary.abort, MmcAbort::EquilibriumReached);
    let window = 21 * 3;
    assert!(summary.mcs >= checkpoint_mcs + window);
}

#[test]
fn a_real_error_checkpoint_with_a_missed_sample_boundary_resumes() {
    let mut job = job(17);
    set_result_sample(&mut job, Some(1));
    set_target_mcsp(&mut job, 100);
    // Advance enough accepted swaps directly so the sample interval is already due without a sample.
    let mut context = initialize(job.clone());
    {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        for _ in 0..10 {
            let _ = engine.run_cycle();
        }
        assert!(engine.context().counters.mcs >= 3);
    }
    let old_mcs = context.counters.mcs;
    context.energy.kt_ev = f64::NAN;
    let source_dir = TestDir::new("mmc-error-checkpoint");
    let mut sink = MmcFileStateSink::new(source_dir.path());
    let mut progress = NoopMmcProgress;
    let clock = ManualClock::default();
    let error = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(&AtomicBool::new(false), &mut progress, &mut sink, &clock)
            .expect_err("induced numerical error")
    };
    assert!(
        matches!(
            error,
            MmcError::Context(ContextError::Invariant { .. }) | MmcError::Invariant { .. }
        ) || error.exit_code().code() == 13
    );
    let state = read(&source_dir.path().join("run.mcs"));
    assert_eq!(state.metadata.abort_reason, "error");
    assert_eq!(state.metadata.mcs_count, old_mcs);
    assert!(state.energy_samples.is_empty());

    let loaded = load(&job, &source_dir);
    assert_eq!(loaded.mmc.phase, MmcResumePhase::Run);
    let mut resumed_sink = RecordingMmcStateSink::default();
    let (summary, _context, samples, _rng) = run_resumed(&job, loaded, &mut resumed_sink, &clock);
    assert!(matches!(
        summary.abort,
        MmcAbort::Completed | MmcAbort::AlreadyCompleted
    ));
    for sample in &samples {
        assert!(sample.mcs > old_mcs);
    }
}

#[test]
fn a_completed_mmc_state_is_already_completed() {
    let directory = TestDir::new("mmc-completed-resume");
    let job = job(19);
    let mut sink = MmcFileStateSink::new(directory.path());
    let mut context = initialize(job.clone());
    let clock = ManualClock::default();
    let mut progress = NoopMmcProgress;
    let summary = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(&AtomicBool::new(false), &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, MmcAbort::Completed);
    let before = fs::read(directory.path().join("run.mcs")).expect("bytes");
    let loaded = load(&job, &directory);
    assert_eq!(loaded.mmc.phase, MmcResumePhase::Completed);
    assert_eq!(loaded.resume.phase, ResumePhase::Completed);
    assert!(loaded.mmc.goals.target_mcs > 0);
    let outcome = SimulationContext::initialize(
        job,
        &ContextOptions {
            resume: Some(loaded.resume),
            ..ContextOptions::default()
        },
        None,
    )
    .expect("completed initializes");
    match outcome {
        InitOutcome::AlreadyCompleted { mcs, total_goal } => {
            assert_eq!(mcs, summary.mcs);
            assert_eq!(total_goal, 0, "MMC context total goal is zeroed");
        }
        InitOutcome::Ready(_) => panic!("completed must not build a runtime"),
    }
    let after = fs::read(directory.path().join("run.mcs")).expect("bytes");
    assert_eq!(before, after);
}

#[test]
fn an_equilibrium_mmc_state_is_terminal_without_a_new_write() {
    let directory = TestDir::new("mmc-equilibrium-resume");
    let mut job = valid_signature(three_site(true, 0.1, [1, 2, 2], 300.0, 21));
    set_break_settings(&mut job, Some(100.0), Some(1), Some(1));
    set_target_mcsp(&mut job, 100);
    let mut sink = MmcFileStateSink::new(directory.path());
    let mut context = initialize(job.clone());
    let clock = ManualClock::default();
    let mut progress = NoopMmcProgress;
    let summary = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(&AtomicBool::new(false), &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, MmcAbort::EquilibriumReached);
    let before = fs::read(directory.path().join("run.mcs")).expect("bytes");
    let loaded = load(&job, &directory);
    assert_eq!(loaded.mmc.phase, MmcResumePhase::Equilibrium);
    assert_eq!(loaded.resume.phase, ResumePhase::Run);
    let mut context = resumed_context(&job, loaded.resume);
    let mut recording = RecordingMmcStateSink::default();
    let mut finished = None;
    struct Finish<'a>(&'a mut Option<MmcSummary>);
    impl MmcProgressSink for Finish<'_> {
        fn on_progress(&mut self, _progress: &MmcProgress) {}
        fn on_finish(&mut self, summary: &MmcSummary) {
            *self.0 = Some(*summary);
        }
    }
    let summary = {
        let mut engine = MmcEngine::new(
            &mut context,
            MmcOptions {
                resume: Some(loaded.mmc),
                ..MmcOptions::default()
            },
        )
        .expect("engine");
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut Finish(&mut finished),
                &mut recording,
                &clock,
            )
            .expect("terminal equilibrium");
        assert!(engine.equilibrium_reached());
        summary
    };
    assert_eq!(summary.abort, MmcAbort::EquilibriumReached);
    assert_eq!(summary.exit_code().code(), 0);
    assert!(!summary.final_state_written);
    assert!(recording.writes.is_empty());
    assert!(finished.is_some());
    let after = fs::read(directory.path().join("run.mcs")).expect("bytes");
    assert_eq!(before, after);
}

#[test]
fn an_aborted_mmc_state_continues() {
    let job = job(23);
    let cancelled_dir = TestDir::new("mmc-aborted-cancelled");
    let _ = wait_for_checkpoint(job.clone(), &cancelled_dir, 5);
    let loaded = load(&job, &cancelled_dir);
    let mut sink = RecordingMmcStateSink::default();
    let clock = ManualClock::default();
    let (summary, _context, _samples, _rng) = run_resumed(&job, loaded, &mut sink, &clock);
    assert_eq!(summary.abort, MmcAbort::Completed);

    let time_dir = TestDir::new("mmc-aborted-time");
    let mut time_job = job.clone();
    set_time_limit(&mut time_job, Some(1));
    let state = {
        let mut context = initialize(time_job.clone());
        let mut sink = MmcFileStateSink::new(time_dir.path());
        let clock = ManualClock::new(Duration::from_secs(10));
        let mut progress = RecordingMmcProgress::with_clock(&clock, &[Duration::from_secs(10)]);
        let cancel = AtomicBool::new(false);
        let summary = {
            let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
            engine
                .run(&cancel, &mut progress, &mut sink, &clock)
                .expect("run")
        };
        assert_eq!(summary.abort, MmcAbort::TimeLimit);
        read(&time_dir.path().join("run.mcs"))
    };
    assert_eq!(state.metadata.abort_reason, "timeLimit");
    let loaded = load(&job, &time_dir);
    let mut sink = RecordingMmcStateSink::default();
    let (summary, _context, _samples, _rng) =
        run_resumed(&job, loaded, &mut sink, &ManualClock::default());
    assert_eq!(summary.abort, MmcAbort::Completed);

    let base_dir = TestDir::new("mmc-aborted-cancelled-base");
    let base_state = wait_for_checkpoint(job.clone(), &base_dir, 5);
    for reason in ["rateLimit", "error"] {
        let dir = TestDir::new(&format!("mmc-aborted-{reason}"));
        let mut state = base_state.clone();
        state.metadata.abort_reason = reason.to_owned();
        StateWriter::new()
            .write_path(&state, &dir.path().join("run.mcs"))
            .expect("write synthetic abort state");
        let loaded = load(&job, &dir);
        let mut sink = RecordingMmcStateSink::default();
        let (summary, _context, _samples, _rng) =
            run_resumed(&job, loaded, &mut sink, &ManualClock::default());
        assert_eq!(summary.abort, MmcAbort::Completed);
    }
}

#[test]
fn a_resumed_mmc_run_uses_remaining_write_out_targets() {
    let mut job = job(25);
    set_write_out_count(&mut job, 3);
    let source_dir = TestDir::new("mmc-write-targets-source");
    let checkpoint_dir = TestDir::new("mmc-write-targets-checkpoint");
    let state = make_running_checkpoint(job.clone(), &source_dir, &checkpoint_dir, &[]);
    let checkpoint_mcs = state.metadata.mcs_count;
    assert_eq!(state.metadata.abort_reason, "running");
    assert_eq!(
        checkpoint_mcs, 25,
        "first target of writeOutCount=3 over 100"
    );
    let loaded = load(&job, &checkpoint_dir);
    let mut sink = RecordingMmcStateSink::default();
    let (summary, _context, _samples, _rng) =
        run_resumed(&job, loaded, &mut sink, &ManualClock::default());
    assert_eq!(summary.abort, MmcAbort::Completed);
    let intermediate: Vec<u64> = sink
        .writes
        .iter()
        .filter(|write| !write.is_final)
        .map(|write| write.mcs)
        .collect();
    assert_eq!(
        intermediate,
        vec![50, 75],
        "only the remaining targets may write; passed targets do not rewrite"
    );
    assert_eq!(
        sink.writes.len(),
        3,
        "two remaining targets plus the final write"
    );
    assert_eq!(sink.writes[0].reason, "running");
    assert_eq!(sink.writes[1].reason, "running");
    assert_eq!(sink.writes[2].reason, "completed");
    assert!(sink.writes.iter().all(|write| write.mcs > checkpoint_mcs));
    assert!(sink.writes[2].mcs >= summary.target_mcs);
}

#[test]
fn a_resumed_mmc_run_no_saving_writes_nothing() {
    let job = job(27);
    let directory = TestDir::new("mmc-resume-no-saving");
    let _ = wait_for_checkpoint(job.clone(), &directory, 5);
    let loaded = load(&job, &directory);
    let mut no_saving_job = job;
    set_no_saving(&mut no_saving_job, true);
    let mut sink = RecordingMmcStateSink::default();
    let (summary, _context, _samples, _rng) =
        run_resumed(&no_saving_job, loaded, &mut sink, &ManualClock::default());
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert!(!summary.final_state_written);
    assert!(sink.writes.is_empty());
}

#[test]
fn a_direct_engine_completed_resume_returns_already_completed_without_write() {
    let directory = TestDir::new("mmc-direct-completed");
    let job = job(33);
    let mut sink = MmcFileStateSink::new(directory.path());
    let mut source_context = initialize(job.clone());
    let mut progress = NoopMmcProgress;
    let clock = ManualClock::default();
    let completed = {
        let mut engine =
            MmcEngine::new(&mut source_context, MmcOptions::default()).expect("engine");
        engine
            .run(&AtomicBool::new(false), &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(completed.abort, MmcAbort::Completed);
    let loaded = load(&job, &directory);
    assert_eq!(loaded.mmc.phase, MmcResumePhase::Completed);
    assert_eq!(loaded.resume.phase, ResumePhase::Completed);

    let mut resume = loaded.resume;
    resume.phase = ResumePhase::Run;
    let mut context = resumed_context(&job, resume);
    let mut recording = RecordingMmcStateSink::default();
    let mut finished = RecordingMmcProgress::new();
    let summary = {
        let mut engine = MmcEngine::new(
            &mut context,
            MmcOptions {
                resume: Some(loaded.mmc),
                ..MmcOptions::default()
            },
        )
        .expect("direct completed engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut finished,
                &mut recording,
                &ManualClock::default(),
            )
            .expect("completed entry")
    };
    assert_eq!(summary.abort, MmcAbort::AlreadyCompleted);
    assert_eq!(summary.exit_code().code(), 18);
    assert!(!summary.final_state_written);
    assert!(recording.writes.is_empty());
    assert!(finished.entries.is_empty());
    assert_eq!(finished.finished, Some(summary));
}

#[test]
fn mmc_engine_rejects_invalid_resume_wall_time_and_samples() {
    let job = job(35);
    let directory = TestDir::new("mmc-engine-invalid-resume");
    let _ = wait_for_checkpoint(job.clone(), &directory, 5);
    let loaded = load(&job, &directory);

    let mut bad_wall = loaded.clone();
    bad_wall.mmc.wall_time_s = -1.0;
    let mut context = resumed_context(&job, bad_wall.resume);
    let error = MmcEngine::new(
        &mut context,
        MmcOptions {
            resume: Some(bad_wall.mmc),
            ..MmcOptions::default()
        },
    )
    .expect_err("negative wall time");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::ResumeMismatch { what: "wall time" })
    ));

    let mut bad_samples = loaded;
    bad_samples.mmc.energy_samples.push(MmcEnergySample {
        mcs: u64::MAX,
        lattice_energy_ev: 0.0,
        mean_accepted_delta_ev: 0.0,
    });
    let mut context = resumed_context(&job, bad_samples.resume);
    let error = MmcEngine::new(
        &mut context,
        MmcOptions {
            resume: Some(bad_samples.mmc),
            ..MmcOptions::default()
        },
    )
    .expect_err("sample mcs beyond checkpoint");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::ResumeMismatch {
            what: "energy samples"
        })
    ));
}

#[test]
fn a_resumed_mmc_run_rejects_a_too_small_sample_cap() {
    let mut job = job(29);
    set_result_sample(&mut job, Some(1));
    let directory = TestDir::new("mmc-resume-sample-cap");
    let state = wait_for_checkpoint(job.clone(), &directory, 8);
    assert!(!state.energy_samples.is_empty());
    let loaded = load(&job, &directory);
    let mut context = resumed_context(&job, loaded.resume);
    let error = MmcEngine::new(
        &mut context,
        MmcOptions {
            max_energy_samples: 1,
            resume: Some(loaded.mmc),
            ..MmcOptions::default()
        },
    )
    .expect_err("cap too small");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::LimitExceeded { .. })
    ));
}

#[test]
fn mmc_engine_presence_pairing_rejects_mismatches() {
    let warm = initialize(job(31));
    let payload = mocassin_solver::mmc::MmcResumeState {
        phase: MmcResumePhase::Run,
        goals: mmc::MmcGoals::for_mmc(10, 3).expect("goals"),
        wall_time_s: 0.0,
        energy_samples: Vec::new(),
    };
    let mut fresh = initialize(job(31));
    let error = MmcEngine::new(
        &mut fresh,
        MmcOptions {
            resume: Some(payload),
            ..MmcOptions::default()
        },
    )
    .expect_err("fresh with resume");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::ResumeMismatch {
            what: "resume presence"
        })
    ));

    let resume = mocassin_solver::context::ResumeState {
        phase: ResumePhase::Run,
        model_signature: warm.job.model.signature.clone(),
        seed_hash: mocassin_rng::seed_hash(&warm.job.seed),
        job_id: warm.job.job_id,
        kind: SimulationKind::Mmc,
        lattice_size: warm.job.lattice.lattice_size,
        position_count: warm.job.lattice.position_count,
        particle_count: warm.dimensions.pc(),
        particles: warm.lattice.particles().to_vec(),
        counters: warm.counters.per_particle.clone(),
        cycles: 0,
        mcs: 0,
        simulated_time_s: 0.0,
        normalization: mocassin_solver::context::NormalizationState {
            k_fix: 1.0,
            k_auto: 1.0,
            raw_max: 0.0,
            k_norm: 1.0,
        },
        rng_state: warm.rng.export_state(),
        state_flags: 0,
        mobile_positions: None,
    };
    let mut ctx = resumed_context(&job(31), resume);
    let error =
        MmcEngine::new(&mut ctx, MmcOptions::default()).expect_err("resumed without payload");
    assert!(matches!(
        error,
        MmcError::Context(ContextError::ResumeMismatch {
            what: "resume presence"
        })
    ));
}
