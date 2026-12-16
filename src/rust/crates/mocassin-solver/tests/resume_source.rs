// SPDX-License-Identifier: MIT

//! Acceptance tests for the 18B `.mcs` source and KMC resume adapter.

mod support;

use std::fs;
use std::io::ErrorKind;
use std::path::Path;
use std::sync::Arc;
use std::sync::atomic::AtomicBool;

use mocassin_rng::seed_hash;
use mocassin_solver::context::{
    ContextError, ContextOptions, ParticleCounters, ResumePhase, SimulationContext,
};
use mocassin_solver::kmc::{
    JumpStatistics, KmcAbort, KmcEngine, KmcOptions, KmcSummary, StateSink,
};
use mocassin_solver::mmc::{MmcEngine, MmcOptions, MmcSummary};
use mocassin_solver::state::{
    FileStateSink, FileStateSource, MmcFileStateSink, ResumeAdapter, StateSourceError,
};
use mocassin_state::{McsPhase, McsState, StateError, StateWriter};
use mocassin_types::{ExitCode, JobPackage, ParticleId, SimulationKind, SolverJobFlags};

use support::initialize;
use support::kmc::{
    ManualClock, NoopProgress, RecordingProgress, enable_prerun, reversible_pair_job,
};
use support::mmc::{NoopMmcProgress, set_target_mcsp, set_write_out_count, three_site};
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

fn run_complete(job: JobPackage, sink: &mut dyn StateSink) -> KmcSummary {
    let mut context = initialize(job);
    let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
    engine
        .run(
            &AtomicBool::new(false),
            &mut NoopProgress,
            sink,
            &ManualClock::default(),
        )
        .expect("run")
}

struct Captured {
    summary: KmcSummary,
    context: SimulationContext,
    global: Vec<[f64; 3]>,
    mobile: Vec<[f64; 3]>,
    static_: Vec<[f64; 3]>,
    jump: Option<Vec<JumpStatistics>>,
}

fn run_capture(job: JobPackage, sink: &mut dyn StateSink) -> Captured {
    let mut context = initialize(job);
    let (summary, global, mobile, static_, jump) = {
        let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
        let summary = engine
            .run(
                &AtomicBool::new(false),
                &mut NoopProgress,
                sink,
                &ManualClock::default(),
            )
            .expect("run");
        (
            summary,
            engine.statistics().global().to_vec(),
            engine.statistics().mobile().to_vec(),
            engine.statistics().static_().to_vec(),
            engine
                .statistics()
                .jump_statistics()
                .map(|entries| entries.to_vec()),
        )
    };
    Captured {
        summary,
        context,
        global,
        mobile,
        static_,
        jump,
    }
}

fn run_interrupted(job: JobPackage, sink: &mut dyn StateSink, cancel_on: usize) -> Captured {
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = RecordingProgress::new();
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(cancel_on);
    let (summary, global, mobile, static_, jump) = {
        let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
        let summary = engine
            .run(&cancel, &mut progress, sink, &clock)
            .expect("interrupted run");
        (
            summary,
            engine.statistics().global().to_vec(),
            engine.statistics().mobile().to_vec(),
            engine.statistics().static_().to_vec(),
            engine
                .statistics()
                .jump_statistics()
                .map(|entries| entries.to_vec()),
        )
    };
    assert_eq!(summary.abort, KmcAbort::Cancelled);
    Captured {
        summary,
        context,
        global,
        mobile,
        static_,
        jump,
    }
}

fn ascending(lattice: &[u8]) -> Vec<u32> {
    lattice
        .iter()
        .enumerate()
        .filter_map(|(environment, &particle)| (particle != 0).then_some(environment as u32))
        .collect()
}

fn read_state(path: &Path) -> McsState {
    read(path)
}

fn complete_state(directory: &TestDir) -> McsState {
    read_state(&directory.path().join("run.mcs"))
}

fn adapt(job: &JobPackage, state: &McsState) -> mocassin_solver::state::ResumePayload {
    ResumeAdapter::new(job)
        .adapt_kmc(state)
        .expect("the document adapts")
}

#[test]
fn run_state_is_preferred_over_a_pre_run_state() {
    let directory = TestDir::new("resume-precedence");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    let summary = run_complete(job.clone(), &mut sink);
    assert_eq!(summary.abort, KmcAbort::Completed);
    assert!(directory.path().join("run.mcs").is_file());
    assert!(directory.path().join("prerun.mcs").is_file());

    let source = FileStateSource::new(directory.path());
    assert_eq!(
        source.select().expect("selection"),
        Some(directory.path().join("run.mcs"))
    );
    let loaded = source.load_kmc(&job).expect("the run state loads");
    assert_eq!(loaded.path, directory.path().join("run.mcs"));
    assert_eq!(loaded.resume.phase, ResumePhase::Completed);
    assert_eq!(
        read_state(&directory.path().join("prerun.mcs"))
            .metadata
            .phase,
        McsPhase::Prerun
    );
}

#[test]
fn a_pre_run_only_directory_loads_the_pre_run_state() {
    let directory = TestDir::new("resume-prerun-only");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    fs::remove_file(directory.path().join("run.mcs")).expect("remove run");

    let source = FileStateSource::new(directory.path());
    assert_eq!(
        source.select().expect("selection"),
        Some(directory.path().join("prerun.mcs"))
    );
    let loaded = source.load_kmc(&job).expect("the pre-run state loads");
    assert_eq!(loaded.path, directory.path().join("prerun.mcs"));
    assert_eq!(loaded.resume.phase, ResumePhase::Prerun);
    assert_eq!(loaded.kmc.phase, ResumePhase::Prerun);
}

#[test]
fn a_missing_state_directory_reports_no_state() {
    let directory = TestDir::new("resume-missing");
    let source = FileStateSource::new(directory.path().join("missing"));
    assert_eq!(source.select().expect("selection"), None);
    let error = source
        .load_kmc(&job())
        .expect_err("a missing directory has no state");
    assert!(matches!(error, StateSourceError::NoStateFile { .. }));
    assert_eq!(error.exit_code(), ExitCode::IoError);
    assert_eq!(error.exit_code().code(), 16);
}

#[test]
fn a_corrupt_run_state_is_rejected_without_falling_back_to_prerun() {
    let directory = TestDir::new("resume-corrupt-run");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    fs::write(directory.path().join("run.mcs"), [0xc1]).expect("write corrupt");

    let error = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect_err("the corrupt run state fails");
    match error {
        StateSourceError::Read { path, source } => {
            assert_eq!(path, directory.path().join("run.mcs"));
            assert!(matches!(source, StateError::Decode { .. }));
        }
        other => panic!("unexpected error {other}"),
    }
}

#[test]
fn a_run_file_with_a_pre_run_phase_is_rejected() {
    let directory = TestDir::new("resume-phase-mismatch");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    fs::copy(
        directory.path().join("prerun.mcs"),
        directory.path().join("run.mcs"),
    )
    .expect("copy pre-run over run");

    let error = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect_err("the run name cannot carry a pre-run phase");
    match error {
        StateSourceError::PhaseFileMismatch {
            expected, found, ..
        } => {
            assert_eq!(expected, McsPhase::Run);
            assert_eq!(found, McsPhase::Prerun);
        }
        other => panic!("unexpected error {other}"),
    }

    // Reverse direction: a valid run document named prerun.mcs is rejected too.
    let completed = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(completed.clone(), &mut sink);
    fs::copy(
        directory.path().join("run.mcs"),
        directory.path().join("prerun.mcs"),
    )
    .expect("copy run over pre-run");
    fs::remove_file(directory.path().join("run.mcs")).expect("remove run");
    let error = FileStateSource::new(directory.path())
        .load_kmc(&completed)
        .expect_err("the pre-run name cannot carry a run phase");
    match error {
        StateSourceError::PhaseFileMismatch {
            expected, found, ..
        } => {
            assert_eq!(expected, McsPhase::Prerun);
            assert_eq!(found, McsPhase::Run);
        }
        other => panic!("unexpected error {other}"),
    }
}

#[test]
fn adapter_maps_every_resume_state_field() {
    let directory = TestDir::new("resume-fields");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    let run = run_capture(job.clone(), &mut sink);
    let state = complete_state(&directory);
    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the completed state loads");
    assert_eq!(loaded.path, directory.path().join("run.mcs"));
    assert_eq!(loaded.resume.phase, ResumePhase::Completed);
    assert_eq!(loaded.kmc.phase, ResumePhase::Completed);

    assert_eq!(
        loaded.resume.model_signature,
        state.metadata.model_signature
    );
    assert_eq!(loaded.resume.seed_hash, seed_hash(&job.seed));
    assert_eq!(loaded.resume.job_id, state.metadata.job_id);
    assert_eq!(loaded.resume.kind, SimulationKind::Kmc);
    assert_eq!(loaded.resume.lattice_size, state.metadata.lattice_size);
    assert_eq!(loaded.resume.position_count, state.metadata.position_count);
    assert_eq!(loaded.resume.particle_count, state.metadata.particle_count);
    let particles: Vec<ParticleId> = state
        .lattice
        .as_ref()
        .iter()
        .copied()
        .map(ParticleId::new)
        .collect();
    assert_eq!(loaded.resume.particles, particles);
    let counters: Vec<ParticleCounters> = state
        .counters
        .iter()
        .map(|counter| ParticleCounters {
            skip: counter.skip,
            success: counter.success,
            rejected: counter.rejected,
            blocked: counter.blocked,
            start_unstable: counter.start_unstable,
            end_unstable: counter.end_unstable,
        })
        .collect();
    assert_eq!(loaded.resume.counters, counters);
    assert_eq!(loaded.resume.cycles, state.metadata.cycle_count);
    assert_eq!(loaded.resume.mcs, state.metadata.mcs_count);
    assert_eq!(
        loaded.resume.simulated_time_s,
        state.metadata.simulated_time_s
    );
    assert_eq!(
        loaded.resume.normalization.k_fix,
        state.metadata.fixed_normalization_factor
    );
    assert_eq!(
        loaded.resume.normalization.k_norm,
        state.metadata.normalization_factor
    );
    assert_eq!(
        loaded.resume.normalization.raw_max,
        state.metadata.raw_max_jump_probability
    );
    let expected_k_auto = if state.metadata.raw_max_jump_probability > 0.0 {
        1.0 / state.metadata.raw_max_jump_probability
    } else {
        1.0
    };
    assert_eq!(loaded.resume.normalization.k_auto, expected_k_auto);
    assert_eq!(
        loaded.resume.rng_state.to_bytes().as_slice(),
        state.metadata.rng_state.as_ref()
    );
    assert_eq!(loaded.resume.state_flags, state.metadata.flags);
    assert_eq!(
        loaded.resume.mobile_positions,
        Some(ascending(state.lattice.as_ref()))
    );

    assert_eq!(
        loaded.kmc.prerun_goal, run.summary.goals.pre_run,
        "the pre-run goal is the engine's value"
    );
    assert_eq!(loaded.kmc.total_goal, run.summary.goals.total);
    assert_eq!(
        loaded.kmc.wall_time_s, run.summary.wall_time_s,
        "the wall time is the cumulative write value"
    );
    assert_eq!(
        loaded.kmc.mobile_positions,
        state.mobile_mapping.clone().expect("live mapping")
    );
    assert_eq!(loaded.kmc.trackers.global, run.global);
    assert_eq!(loaded.kmc.trackers.mobile, run.mobile);
    assert_eq!(loaded.kmc.trackers.static_, run.static_);
    assert_eq!(loaded.kmc.jump_statistics, run.jump);
}

#[test]
fn adapter_maps_the_live_mobile_mapping_and_the_ascending_context_cross_check() {
    let directory = TestDir::new("resume-live-mapping");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    let run = run_interrupted(job.clone(), &mut sink, 21);
    let live = run.context.mobile_positions().to_vec();
    let state = read_state(&directory.path().join("run.mcs"));
    let ascending_set = ascending(state.lattice.as_ref());
    assert_ne!(
        live, ascending_set,
        "the interrupted state must carry a non-ascending live identity"
    );

    let payload = adapt(&job, &state);
    assert_eq!(payload.kmc.mobile_positions, live);
    assert_eq!(payload.resume.mobile_positions, Some(ascending_set));

    let mut wrong = payload.resume.clone();
    wrong.mobile_positions = Some(payload.kmc.mobile_positions.clone());
    let options = ContextOptions {
        resume: Some(wrong),
        ..ContextOptions::default()
    };
    let error = SimulationContext::initialize(job, &options, None)
        .expect_err("the live vector is not the ascending cross-check");
    match error {
        ContextError::ResumeMismatch { what } => assert_eq!(what, "mobile mapping"),
        other => panic!("unexpected error {other}"),
    }
}

#[test]
fn adapter_maps_cumulative_goals_wall_time_and_histograms() {
    let directory = TestDir::new("resume-goals-histograms");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    let run = run_interrupted(job.clone(), &mut sink, 21);
    let state = read_state(&directory.path().join("run.mcs"));
    let payload = adapt(&job, &state);

    assert_eq!(payload.kmc.prerun_goal, state.metadata.prerun_goal);
    assert_eq!(payload.kmc.total_goal, state.metadata.total_goal);
    assert_eq!(
        payload.kmc.wall_time_s,
        state.metadata.wall_time_s.expect("wall")
    );
    assert_eq!(payload.kmc.prerun_goal, run.summary.goals.pre_run);
    assert_eq!(payload.kmc.total_goal, run.summary.goals.total);

    let live = run.jump.as_deref().expect("jump logging on");
    let mapped = payload
        .kmc
        .jump_statistics
        .as_deref()
        .expect("jump statistics");
    assert_eq!(mapped.len(), live.len());
    for (mapped, live) in mapped.iter().zip(live) {
        assert_eq!(mapped.accepted_count, live.accepted_count);
        assert_eq!(mapped.edge.min_ev, live.edge.min_ev);
        assert_eq!(mapped.edge.max_ev, live.edge.max_ev);
        assert_eq!(mapped.edge.inverse_step, live.edge.inverse_step);
        assert_eq!(mapped.edge.bins, live.edge.bins);
        assert_eq!(mapped.edge.underflow, live.edge.underflow);
        assert_eq!(mapped.edge.overflow, live.edge.overflow);
        assert_eq!(mapped.total.bins, live.total.bins);
    }
}

#[test]
fn histogram_entries_are_keyed_by_global_tracker_index() {
    let directory = TestDir::new("resume-histogram-order");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = complete_state(&directory);
    let entries = state.jump_statistics.as_mut().expect("jump statistics");
    assert_eq!(entries.len(), 2, "the fixture has two global trackers");
    entries[0].accepted_count = 111;
    entries[1].accepted_count = 222;
    entries[0].edge.bins[0] = 11;
    entries[1].edge.bins[0] = 22;
    entries.swap(0, 1);

    let swapped_directory = TestDir::new("resume-histogram-order-swapped");
    StateWriter::new()
        .write_path(&state, &swapped_directory.path().join("run.mcs"))
        .expect("the permuted one-cover document is reader-valid");
    let loaded = FileStateSource::new(swapped_directory.path())
        .load_kmc(&job)
        .expect("the permuted document loads");
    let mapped = loaded.kmc.jump_statistics.expect("jump statistics");
    assert_eq!(mapped[0].accepted_count, 111);
    assert_eq!(mapped[1].accepted_count, 222);
    assert_eq!(mapped[0].edge.bins[0], 11);
    assert_eq!(mapped[1].edge.bins[0], 22);
}

#[test]
fn adapter_keeps_empty_jump_statistics_as_an_empty_set() {
    let directory = TestDir::new("resume-empty-histograms");
    let mut job = job();
    job.settings.flags = job.settings.flags.union(SolverJobFlags::NO_JUMP_LOGGING);
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let state = complete_state(&directory);
    assert!(state.jump_statistics.as_ref().is_some_and(Vec::is_empty));
    let payload = adapt(&job, &state);
    assert_eq!(
        payload.kmc.jump_statistics,
        Some(Vec::<JumpStatistics>::new())
    );
}

#[test]
fn adapter_classifies_every_writer_abort_reason() {
    let directory = TestDir::new("resume-reasons");
    let mut sink = FileStateSink::new(directory.path());
    run_complete(prerun_job(), &mut sink);
    let prerun_state = read_state(&directory.path().join("prerun.mcs"));
    let completed_state = complete_state(&directory);

    for reason in ["prerun", "timeLimit", "rateLimit", "cancelled", "error"] {
        let mut state = prerun_state.clone();
        state.metadata.abort_reason = reason.to_owned();
        let payload = adapt(&prerun_job(), &state);
        assert_eq!(payload.resume.phase, ResumePhase::Prerun, "{reason}");
        assert_eq!(payload.kmc.phase, ResumePhase::Prerun, "{reason}");
    }
    for reason in ["running", "timeLimit", "rateLimit", "cancelled", "error"] {
        let mut state = completed_state.clone();
        state.metadata.abort_reason = reason.to_owned();
        let payload = adapt(&prerun_job(), &state);
        assert_eq!(payload.resume.phase, ResumePhase::Run, "{reason}");
        assert_eq!(payload.kmc.phase, ResumePhase::Run, "{reason}");
    }
    let payload = adapt(&prerun_job(), &completed_state);
    assert_eq!(payload.resume.phase, ResumePhase::Completed);
}

#[test]
fn adapter_rejects_a_model_signature_mismatch() {
    let directory = TestDir::new("resume-binding-signature");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = complete_state(&directory);
    state.metadata.model_signature = "c".repeat(64);
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&state)
        .expect_err("signature mismatch");
    assert!(matches!(
        error,
        StateError::Binding {
            field: "modelSignature",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_a_seed_hash_mismatch() {
    let directory = TestDir::new("resume-binding-seed");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = complete_state(&directory);
    state.metadata.seed_hash = "d".repeat(64);
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&state)
        .expect_err("seed mismatch");
    assert!(matches!(
        error,
        StateError::Binding {
            field: "seedHash",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_a_job_id_mismatch() {
    let directory = TestDir::new("resume-binding-job");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = complete_state(&directory);
    state.metadata.job_id = state.metadata.job_id.wrapping_add(1);
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&state)
        .expect_err("job mismatch");
    assert!(matches!(error, StateError::Binding { field: "jobId", .. }));
}

#[test]
fn adapter_rejects_a_kind_mismatch() {
    let directory = TestDir::new("resume-binding-kind");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let state = complete_state(&directory);
    let mut mmc_job = job;
    mmc_job.kind = SimulationKind::Mmc;
    let error = ResumeAdapter::new(&mmc_job)
        .adapt_kmc(&state)
        .expect_err("kind mismatch");
    assert!(matches!(error, StateError::Binding { field: "kind", .. }));
}

#[test]
fn adapter_rejects_a_lattice_size_mismatch() {
    let directory = TestDir::new("resume-binding-lattice");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let state = complete_state(&directory);
    let mut wrong_job = job;
    wrong_job.lattice.lattice_size = [2, 1, 1];
    let error = ResumeAdapter::new(&wrong_job)
        .adapt_kmc(&state)
        .expect_err("lattice mismatch");
    assert!(matches!(
        error,
        StateError::Binding {
            field: "latticeSize",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_a_position_count_mismatch() {
    let directory = TestDir::new("resume-binding-position");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let state = complete_state(&directory);
    let mut wrong_job = job;
    wrong_job.lattice.position_count += 1;
    let error = ResumeAdapter::new(&wrong_job)
        .adapt_kmc(&state)
        .expect_err("position mismatch");
    assert!(matches!(
        error,
        StateError::Binding {
            field: "positionCount",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_a_particle_count_mismatch() {
    let directory = TestDir::new("resume-binding-particle");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let state = complete_state(&directory);
    let mut wrong_job = job;
    Arc::make_mut(&mut wrong_job.model).counts.particle_count += 1;
    let error = ResumeAdapter::new(&wrong_job)
        .adapt_kmc(&state)
        .expect_err("particle mismatch");
    assert!(matches!(
        error,
        StateError::Binding {
            field: "particleCount",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_an_mmc_document_for_an_mmc_job() {
    let directory = TestDir::new("resume-mmc-kind");
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    Arc::make_mut(&mut job.model).signature = "a".repeat(64);
    set_target_mcsp(&mut job, 10);
    set_write_out_count(&mut job, 0);
    let mut sink = MmcFileStateSink::new(directory.path());
    let mut context = initialize(job.clone());
    let summary: MmcSummary = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopMmcProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("mmc run")
    };
    assert_eq!(summary.abort, mocassin_solver::mmc::MmcAbort::Completed);
    let state = read_state(&directory.path().join("run.mcs"));
    assert_eq!(state.metadata.kind, SimulationKind::Mmc);
    let error = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect_err("the KMC adapter rejects an MMC document");
    match error {
        StateSourceError::Rejected { source, .. } => {
            assert!(matches!(source, StateError::Metadata { field: "kind", .. }));
        }
        other => panic!("unexpected error {other}"),
    }
}

#[test]
fn adapter_rejects_a_missing_wall_time() {
    let directory = TestDir::new("resume-missing-wall");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = complete_state(&directory);
    state.metadata.wall_time_s = None;
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&state)
        .expect_err("missing wall time");
    assert!(matches!(error, StateError::MissingWallTime));
}

#[test]
fn adapter_rejects_a_false_completed_state() {
    let directory = TestDir::new("resume-false-completed");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = complete_state(&directory);
    state.metadata.mcs_count = state.metadata.total_goal.saturating_sub(1);
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&state)
        .expect_err("false completion");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "mcsCount",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_a_job_goal_mismatch() {
    let directory = TestDir::new("resume-goal-mismatch");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let state = complete_state(&directory);

    let mut wrong_prerun = state.clone();
    wrong_prerun.metadata.prerun_goal = 1;
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&wrong_prerun)
        .expect_err("pre-run goal mismatch");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "prerunGoal",
            ..
        }
    ));

    let mut below_initial = state;
    below_initial.metadata.total_goal = 0;
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&below_initial)
        .expect_err("total below the job initial");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "totalGoal",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_a_prerun_total_above_the_initial_total() {
    let directory = TestDir::new("resume-prerun-total");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = read_state(&directory.path().join("prerun.mcs"));
    state.metadata.total_goal = state.metadata.total_goal.saturating_add(1);
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&state)
        .expect_err("pre-run total above initial");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "totalGoal",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_a_total_goal_above_the_pre_run_overshoot_bound() {
    let directory = TestDir::new("resume-total-bound");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = complete_state(&directory);
    let initial = state.metadata.total_goal;
    let max_overshoot = (job.settings.pre_run_mcsp * 2 / 100).max(1);
    state.metadata.total_goal = initial + max_overshoot + 1;
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&state)
        .expect_err("total above the overshoot bound");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "totalGoal",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_a_prerun_mcs_above_the_chunk_bound() {
    let directory = TestDir::new("resume-prerun-mcs");
    let job = prerun_job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = read_state(&directory.path().join("prerun.mcs"));
    let max_overshoot = (state.metadata.prerun_goal / 100).max(1);
    state.metadata.mcs_count = state.metadata.prerun_goal + max_overshoot + 1;
    state.metadata.cycle_count = state.metadata.mcs_count;
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&state)
        .expect_err("pre-run mcs above the chunk bound");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "mcsCount",
            ..
        }
    ));
}

#[test]
fn adapter_accepts_a_disabled_pre_run_with_a_zero_goal() {
    let directory = TestDir::new("resume-disabled-prerun");
    let mut job = job();
    job.settings.pre_run_mcsp = 10; // set but the USE_PRERUN flag stays off
    job.settings.flags = SolverJobFlags::KMC_SIMULATION;
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let state = complete_state(&directory);
    assert_eq!(state.metadata.prerun_goal, 0);
    let mobile = u64::from(
        state
            .lattice
            .as_ref()
            .iter()
            .filter(|&&particle| particle != 0)
            .count() as u32,
    );
    let expected_total = (job.settings.target_mcsp * mobile).div_ceil(100) * 100;
    assert_eq!(state.metadata.total_goal, expected_total);
    let payload = adapt(&job, &state);
    assert_eq!(payload.kmc.prerun_goal, 0);
    assert_eq!(payload.kmc.total_goal, expected_total);
}

#[test]
fn adapter_rejects_a_phase_reason_mismatch() {
    let directory = TestDir::new("resume-phase-reason");
    let mut sink = FileStateSink::new(directory.path());
    run_complete(prerun_job(), &mut sink);
    let prerun_state = read_state(&directory.path().join("prerun.mcs"));
    let completed_state = complete_state(&directory);

    for reason in ["running", "completed"] {
        let mut state = prerun_state.clone();
        state.metadata.abort_reason = reason.to_owned();
        let error = ResumeAdapter::new(&prerun_job())
            .adapt_kmc(&state)
            .expect_err("pre-run reason");
        assert!(matches!(
            error,
            StateError::Metadata {
                field: "abortReason",
                ..
            }
        ));
    }
    for reason in ["prerun", "equilibrium"] {
        let mut state = completed_state.clone();
        state.metadata.abort_reason = reason.to_owned();
        let error = ResumeAdapter::new(&job())
            .adapt_kmc(&state)
            .expect_err("run reason");
        assert!(matches!(
            error,
            StateError::Metadata {
                field: "abortReason",
                ..
            }
        ));
    }
}

#[test]
fn adapter_rejects_a_mobile_mapping_that_is_not_a_permutation() {
    let directory = TestDir::new("resume-mobile-mapping");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let state = complete_state(&directory);

    let mut duplicate = state.clone();
    let mapping = duplicate.mobile_mapping.as_mut().expect("mapping");
    mapping[1] = mapping[0];
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&duplicate)
        .expect_err("duplicate mapping");
    assert!(matches!(error, StateError::MobileMapping { .. }));

    let mut out_of_range = state;
    out_of_range.mobile_mapping.as_mut().expect("mapping")[0] = 1_000;
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&out_of_range)
        .expect_err("out-of-range mapping");
    assert!(matches!(error, StateError::MobileMapping { .. }));
}

#[test]
fn adapter_rejects_a_histogram_with_the_wrong_bin_count() {
    let directory = TestDir::new("resume-histogram-bins");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let state = complete_state(&directory);
    for count in [999_usize, 1001] {
        let mut wrong = state.clone();
        let entry = &mut wrong.jump_statistics.as_mut().expect("jump statistics")[0];
        entry.edge.bins = vec![0; count];
        let error = ResumeAdapter::new(&job)
            .adapt_kmc(&wrong)
            .expect_err("wrong bin count");
        assert!(matches!(error, StateError::Histogram { .. }));
    }
}

#[test]
fn adapter_rejects_a_bad_rng_blob_with_exit_13() {
    let directory = TestDir::new("resume-bad-rng");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut state = complete_state(&directory);
    state.metadata.rng_state = mocassin_state::ByteBuf::from(vec![0_u8; 64]);
    let error = ResumeAdapter::new(&job)
        .adapt_kmc(&state)
        .expect_err("bad RNG blob");
    assert!(matches!(error, StateError::RngState { .. }));
    let source_error = StateSourceError::Rejected {
        path: directory.path().join("run.mcs"),
        source: error,
    };
    assert_eq!(source_error.exit_code(), ExitCode::InternalError);
    assert_eq!(source_error.exit_code().code(), 13);
}

#[test]
fn source_and_adapter_errors_map_to_the_documented_exit_codes() {
    let path = std::path::PathBuf::from("/tmp/state.mcs");
    let io = || StateError::Io {
        path: path.clone(),
        stage: "read",
        source: std::io::Error::new(ErrorKind::PermissionDenied, "denied"),
    };
    let cases: [(StateSourceError, u8); 7] = [
        (
            StateSourceError::NoStateFile {
                directory: path.clone(),
                run: "run.mcs".to_owned(),
                prerun: "prerun.mcs".to_owned(),
            },
            16,
        ),
        (
            StateSourceError::Probe {
                path: path.clone(),
                source: std::io::Error::new(ErrorKind::PermissionDenied, "denied"),
            },
            16,
        ),
        (
            StateSourceError::Read {
                path: path.clone(),
                source: StateError::Decode {
                    message: "bad".to_owned(),
                },
            },
            12,
        ),
        (
            StateSourceError::Read {
                path: path.clone(),
                source: io(),
            },
            16,
        ),
        (
            StateSourceError::Rejected {
                path: path.clone(),
                source: StateError::Binding {
                    field: "modelSignature",
                    expected: "a".repeat(64),
                    found: "b".repeat(64),
                },
            },
            12,
        ),
        (
            StateSourceError::Rejected {
                path: path.clone(),
                source: StateError::RngState {
                    detail: "bad".to_owned(),
                },
            },
            13,
        ),
        (
            StateSourceError::PhaseFileMismatch {
                path: path.clone(),
                expected: McsPhase::Run,
                found: McsPhase::Prerun,
            },
            12,
        ),
    ];
    for (error, expected) in cases {
        assert_eq!(error.exit_code().code(), expected, "{error}");
    }
}

#[test]
fn errors_name_the_path_and_field_without_the_rng_blob() {
    let directory = TestDir::new("resume-error-context");
    let job = job();
    let mut sink = FileStateSink::new(directory.path());
    run_complete(job.clone(), &mut sink);
    let mut wrong_job = job;
    wrong_job.seed = [9_u8; 32];
    let error = FileStateSource::new(directory.path())
        .load_kmc(&wrong_job)
        .expect_err("seed mismatch");
    let message = error.to_string();
    assert!(message.contains(&directory.path().join("run.mcs").display().to_string()));
    assert!(message.contains("seedHash"));
    assert!(!message.contains("rngState"));
    assert!(!message.contains(&"0".repeat(64)));
}
