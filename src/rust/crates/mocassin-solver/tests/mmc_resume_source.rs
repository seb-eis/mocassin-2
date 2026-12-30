// SPDX-License-Identifier: MIT

//! 17C MMC source, adapter, validation, and error-mapping acceptance tests.

mod support;

use std::fs;
use std::sync::Arc;
use std::sync::atomic::AtomicBool;

use mocassin_solver::context::{
    ContextError, ContextOptions, InitOutcome, ResumePhase, ResumeState, SimulationContext,
};
use mocassin_solver::kmc::{KmcEngine, KmcOptions};
use mocassin_solver::mmc::{MmcAbort, MmcEngine, MmcGoals, MmcOptions, MmcResumePhase};
use mocassin_solver::state::{
    FileStateSink, FileStateSource, MmcFileStateSink, MmcResumePayload, ResumeAdapter,
    StateSourceError,
};
use mocassin_state::{McsState, McsTrackerCounts, StateError};
use mocassin_types::{JobPackage, SimulationKind};

use support::initialize;
use support::kmc::{ManualClock, NoopProgress, reversible_pair_job};
use support::mmc::{
    NoopMmcProgress, NoopMmcStateSink, RecordingMmcProgress, one_way_swap_job, set_break_settings,
    set_target_mcsp, three_site,
};
use support::state::{TestDir, read};

fn valid_signature(mut job: JobPackage) -> JobPackage {
    Arc::make_mut(&mut job.model).signature = "a".repeat(64);
    job
}

fn completed_job() -> JobPackage {
    let mut job = valid_signature(three_site(false, 0.0, [1, 2, 2], 1000.0, 3));
    set_target_mcsp(&mut job, 10);
    job
}

fn equilibrium_job() -> JobPackage {
    let mut job = valid_signature(three_site(true, 0.1, [1, 2, 2], 300.0, 5));
    set_break_settings(&mut job, Some(100.0), Some(1), Some(1));
    job
}

fn run_mmc(
    job: JobPackage,
    sink: &mut MmcFileStateSink,
) -> (mocassin_solver::mmc::MmcSummary, SimulationContext) {
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = NoopMmcProgress;
    let summary = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(&cancel, &mut progress, sink, &clock)
            .expect("run")
    };
    (summary, context)
}

fn completed_state(directory: &TestDir) -> McsState {
    let mut sink = MmcFileStateSink::new(directory.path());
    let (summary, _context) = run_mmc(completed_job(), &mut sink);
    assert_eq!(summary.abort, MmcAbort::Completed);
    read(&directory.path().join("run.mcs"))
}

fn cancelled_state(directory: &TestDir) -> McsState {
    let mut context = initialize(completed_job());
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut sink = MmcFileStateSink::new(directory.path());
    let mut progress = RecordingMmcProgress::new();
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(1);
    let summary = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, MmcAbort::Cancelled);
    read(&directory.path().join("run.mcs"))
}

fn adapt(job: &JobPackage, state: &McsState) -> Result<MmcResumePayload, StateError> {
    ResumeAdapter::new(job).adapt_mmc(state)
}

fn resume_context(
    job: &JobPackage,
    resume: ResumeState,
) -> Result<SimulationContext, ContextError> {
    match SimulationContext::initialize(
        job.clone(),
        &ContextOptions {
            resume: Some(resume),
            ..ContextOptions::default()
        },
        None,
    )? {
        InitOutcome::Ready(context) => Ok(*context),
        InitOutcome::AlreadyCompleted { .. } => panic!("unexpectedly completed"),
    }
}

#[test]
fn mmc_state_contains_lattice_counters_only_without_time_or_kmc_fields() {
    let directory = TestDir::new("mmc-shape");
    let state = completed_state(&directory);
    assert!(!state.lattice.is_empty());
    assert_eq!(state.counters.len(), state.metadata.particle_count as usize);
    assert!(state.global_trackers.is_none());
    assert!(state.mobile_trackers.is_none());
    assert!(state.static_trackers.is_none());
    assert!(state.mobile_mapping.is_none());
    assert!(state.jump_statistics.is_none());
    assert_eq!(state.metadata.tracker_counts, McsTrackerCounts::zeroed());
    assert_eq!(state.metadata.simulated_time_s, 0.0);
    assert_eq!(state.metadata.normalization_factor, 1.0);
    assert_eq!(state.metadata.fixed_normalization_factor, 1.0);
    assert_eq!(state.metadata.raw_max_jump_probability, 0.0);
    assert_eq!(state.metadata.prerun_goal, 0);
    assert_eq!(state.metadata.total_goal, 0);
    assert_eq!(state.metadata.phase, mocassin_state::McsPhase::Run);
    assert_eq!(state.metadata.kind, SimulationKind::Mmc);
}

#[test]
fn load_mmc_reads_run_mcs_and_never_falls_back_to_prerun() {
    let directory = TestDir::new("mmc-no-prerun-fallback");
    let mut sink = MmcFileStateSink::new(directory.path());
    run_mmc(completed_job(), &mut sink);
    let run_bytes = fs::read(directory.path().join("run.mcs")).expect("run bytes");
    fs::write(directory.path().join("prerun.mcs"), &run_bytes).expect("prerun copy");
    fs::remove_file(directory.path().join("run.mcs")).expect("remove run");

    let error = FileStateSource::new(directory.path())
        .load_mmc(&completed_job())
        .expect_err("only prerun.mcs exists");
    assert!(matches!(error, StateSourceError::NoMmcStateFile { .. }));
    assert_eq!(error.exit_code().code(), 16);

    fs::write(directory.path().join("run.mcs"), &run_bytes).expect("restore run");
    let loaded = FileStateSource::new(directory.path())
        .load_mmc(&completed_job())
        .expect("run loads");
    assert_eq!(loaded.path, directory.path().join("run.mcs"));
}

#[test]
fn load_mmc_reads_a_prefixed_run_state() {
    let directory = TestDir::new("mmc-prefixed");
    let mut sink = MmcFileStateSink::new(directory.path());
    run_mmc(completed_job(), &mut sink);
    let bytes = fs::read(directory.path().join("run.mcs")).expect("run bytes");
    let prefixed = directory.path().join("0001-run.mcs");
    fs::write(&prefixed, bytes).expect("prefixed run");
    // Leave an invalid unprefixed file alongside the prefixed one: a prefixed source must ignore it.
    fs::write(directory.path().join("run.mcs"), b"\xc1").expect("unprefixed decoy");

    let loaded = FileStateSource::with_prefix(directory.path(), "0001")
        .load_mmc(&completed_job())
        .expect("prefixed loads");
    assert_eq!(loaded.path, prefixed);
}

#[test]
fn adapter_maps_every_mmc_resume_field() {
    let directory = TestDir::new("mmc-map-fields");
    let state = cancelled_state(&directory);
    let job = completed_job();
    let payload = adapt(&job, &state).expect("adapts");

    assert!(payload.resume.mobile_positions.is_none());
    assert_eq!(payload.resume.phase, ResumePhase::Run);
    assert_eq!(payload.resume.particles.len(), state.lattice.len());
    assert_eq!(payload.resume.counters.len(), state.counters.len());
    assert_eq!(payload.resume.cycles, state.metadata.cycle_count);
    assert_eq!(payload.resume.mcs, state.metadata.mcs_count);
    assert_eq!(
        payload.resume.rng_state.to_bytes().as_slice(),
        state.metadata.rng_state.as_ref()
    );
    assert_eq!(payload.resume.state_flags, state.metadata.flags);
    assert_eq!(payload.resume.normalization.k_fix, 1.0);
    assert_eq!(payload.resume.normalization.k_auto, 1.0);
    assert_eq!(payload.resume.normalization.raw_max, 0.0);
    assert_eq!(payload.resume.normalization.k_norm, 1.0);
    assert_eq!(payload.mmc.phase, MmcResumePhase::Run);
    assert_eq!(
        payload.mmc.goals,
        MmcGoals::for_mmc(job.settings.target_mcsp, 3).expect("goals")
    );
    assert_eq!(
        payload.mmc.wall_time_s,
        state.metadata.wall_time_s.expect("wall time")
    );
    assert_eq!(payload.mmc.energy_samples.len(), state.energy_samples.len());
    for (mapped, wire) in payload.mmc.energy_samples.iter().zip(&state.energy_samples) {
        assert_eq!(mapped.mcs, wire.mcs);
        assert_eq!(mapped.lattice_energy_ev, wire.lattice_energy_ev);
        assert_eq!(mapped.mean_accepted_delta_ev, wire.accepted_delta_ev);
    }
    let restored = resume_context(&job, payload.resume).expect("context resumes");
    assert!(restored.trackers.mobile_positions.is_empty());
}

#[test]
fn adapter_classifies_every_mmc_reason_and_phase() {
    let directory = TestDir::new("mmc-classify");
    let completed = completed_state(&directory);
    let cancelled = cancelled_state(&directory);
    let equilibrium_dir = TestDir::new("mmc-classify-eq");
    let mut eq_job = equilibrium_job();
    set_target_mcsp(&mut eq_job, 100);
    let mut sink = MmcFileStateSink::new(equilibrium_dir.path());
    let (summary, _ctx) = run_mmc(eq_job.clone(), &mut sink);
    assert_eq!(summary.abort, MmcAbort::EquilibriumReached);
    let equilibrium = read(&equilibrium_dir.path().join("run.mcs"));

    let job = completed_job();
    assert_eq!(
        adapt(&job, &completed).expect("completed").mmc.phase,
        MmcResumePhase::Completed
    );
    assert_eq!(
        adapt(&job, &completed).expect("completed").resume.phase,
        ResumePhase::Completed
    );
    assert_eq!(
        adapt(&eq_job, &equilibrium).expect("equilibrium").mmc.phase,
        MmcResumePhase::Equilibrium
    );
    assert_eq!(
        adapt(&eq_job, &equilibrium)
            .expect("equilibrium")
            .resume
            .phase,
        ResumePhase::Run
    );

    for reason in ["running", "timeLimit", "rateLimit", "cancelled", "error"] {
        let mut state = cancelled.clone();
        state.metadata.abort_reason = reason.to_owned();
        let payload = adapt(&job, &state).expect("reason classifies as Run");
        assert_eq!(payload.mmc.phase, MmcResumePhase::Run);
        assert_eq!(payload.resume.phase, ResumePhase::Run);
    }
    for reason in ["prerun", "unknown"] {
        let mut state = cancelled.clone();
        state.metadata.abort_reason = reason.to_owned();
        assert!(matches!(
            adapt(&job, &state),
            Err(StateError::Metadata {
                field: "abortReason",
                ..
            })
        ));
    }
}

#[test]
fn adapter_rejects_a_false_completed_state() {
    let directory = TestDir::new("mmc-false-completed");
    let mut state = cancelled_state(&directory);
    state.metadata.abort_reason = "completed".to_owned();
    let error = adapt(&completed_job(), &state).expect_err("false completed");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "mcsCount",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_contradictory_equilibrium_state() {
    let directory = TestDir::new("mmc-contradictory-equilibrium");
    let mut completed = completed_state(&directory);
    completed.metadata.abort_reason = "equilibrium".to_owned();
    let error = adapt(&completed_job(), &completed).expect_err("at/above target");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "mcsCount",
            ..
        }
    ));

    let wrong_dir = TestDir::new("mmc-equilibrium-disabled");
    let mut state = cancelled_state(&wrong_dir);
    state.metadata.abort_reason = "equilibrium".to_owned();
    let error = adapt(&completed_job(), &state).expect_err("break disabled");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "abortReason",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_counter_inconsistency() {
    let directory = TestDir::new("mmc-counter-inconsistency");
    let state = cancelled_state(&directory);
    let job = completed_job();

    let mut skip = state.clone();
    skip.counters[0].skip = 1;
    assert!(matches!(
        adapt(&job, &skip),
        Err(StateError::Metadata {
            field: "counters",
            ..
        })
    ));

    let mut unstable = state.clone();
    unstable.counters[0].start_unstable = 1;
    assert!(matches!(
        adapt(&job, &unstable),
        Err(StateError::Metadata {
            field: "counters",
            ..
        })
    ));

    let mut success = state.clone();
    if let Some(counter) = success
        .counters
        .iter_mut()
        .find(|counter| counter.success > 0)
    {
        counter.success -= 1;
    } else {
        success.counters[0].success += 1;
    }
    assert!(matches!(
        adapt(&job, &success),
        Err(StateError::Metadata {
            field: "counters",
            ..
        })
    ));

    let mut total = state;
    total.counters[0].rejected += 1;
    assert!(matches!(
        adapt(&job, &total),
        Err(StateError::Metadata {
            field: "counters",
            ..
        })
    ));
}

#[test]
fn adapter_rejects_lattice_particle_count_changes() {
    let directory = TestDir::new("mmc-lattice-counts");
    let state = cancelled_state(&directory);
    let mut changed = state;
    let entry = changed
        .lattice
        .iter()
        .position(|&particle| particle == 1)
        .expect("a particle-1 environment");
    changed.lattice[entry] = 2;
    let error = adapt(&completed_job(), &changed).expect_err("counts changed");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "lattice",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_target_mcsp_mismatch_and_goal_errors() {
    let directory = TestDir::new("mmc-target");
    let state = cancelled_state(&directory);
    let job = completed_job();
    let mut mismatch = state.clone();
    mismatch.metadata.target_mcsp = job.settings.target_mcsp + 1;
    assert!(matches!(
        adapt(&job, &mismatch),
        Err(StateError::Metadata {
            field: "targetMcsp",
            ..
        })
    ));

    let mut zero_job = job.clone();
    set_target_mcsp(&mut zero_job, 0);
    let mut zero = state.clone();
    zero.metadata.target_mcsp = 0;
    assert!(matches!(
        adapt(&zero_job, &zero),
        Err(StateError::Metadata { field: "goal", .. })
    ));

    let mut huge_job = job;
    set_target_mcsp(&mut huge_job, u64::MAX);
    let mut huge = state;
    huge.metadata.target_mcsp = u64::MAX;
    assert!(matches!(
        adapt(&huge_job, &huge),
        Err(StateError::Metadata { field: "goal", .. })
    ));
}

#[test]
fn adapter_rejects_model_signature_mismatch() {
    let directory = TestDir::new("mmc-binding-signature");
    let mut state = cancelled_state(&directory);
    state.metadata.model_signature = "b".repeat(64);
    let error = adapt(&completed_job(), &state).expect_err("signature mismatch");
    assert!(matches!(
        error,
        StateError::Binding {
            field: "modelSignature",
            ..
        }
    ));
}

#[test]
fn adapter_rejects_seed_hash_job_id_kind_dimension_and_particle_mismatches() {
    let directory = TestDir::new("mmc-binding-others");
    let state = cancelled_state(&directory);
    let job = completed_job();

    let mut seed = state.clone();
    seed.metadata.seed_hash = "d".repeat(64);
    assert!(matches!(
        adapt(&job, &seed),
        Err(StateError::Binding {
            field: "seedHash",
            ..
        })
    ));

    let mut id = state.clone();
    id.metadata.job_id += 1;
    assert!(matches!(
        adapt(&job, &id),
        Err(StateError::Binding { field: "jobId", .. })
    ));

    let mut kind_job = job.clone();
    kind_job.kind = SimulationKind::Kmc;
    assert!(matches!(
        adapt(&kind_job, &state),
        Err(StateError::Binding { field: "kind", .. })
    ));

    let mut lattice_job = job.clone();
    lattice_job.lattice.lattice_size = [2, 1, 1];
    assert!(matches!(
        adapt(&lattice_job, &state),
        Err(StateError::Binding {
            field: "latticeSize",
            ..
        })
    ));

    let mut position_job = job.clone();
    position_job.lattice.position_count += 1;
    assert!(matches!(
        adapt(&position_job, &state),
        Err(StateError::Binding {
            field: "positionCount",
            ..
        })
    ));

    let mut particle_job = job;
    Arc::make_mut(&mut particle_job.model).counts.particle_count += 1;
    assert!(matches!(
        adapt(&particle_job, &state),
        Err(StateError::Binding {
            field: "particleCount",
            ..
        })
    ));
}

#[test]
fn adapter_rejects_a_missing_wall_time_and_bad_rng_blob() {
    let directory = TestDir::new("mmc-wall-rng");
    let state = cancelled_state(&directory);
    let job = completed_job();

    let mut missing = state.clone();
    missing.metadata.wall_time_s = None;
    assert!(matches!(
        adapt(&job, &missing),
        Err(StateError::MissingWallTime)
    ));

    let mut non_finite = state.clone();
    non_finite.metadata.wall_time_s = Some(f64::NAN);
    let _error = adapt(&job, &non_finite).expect_err("non-finite wall time");

    let mut bad_rng = state;
    bad_rng.metadata.rng_state = mocassin_state::ByteBuf::from(vec![0_u8; 64]);
    let error = adapt(&job, &bad_rng).expect_err("bad rng");
    assert!(matches!(error, StateError::RngState { .. }));
}

#[test]
fn adapter_rejects_duplicate_energy_sample_mcs() {
    let directory = TestDir::new("mmc-duplicate-samples");
    let mut state = cancelled_state(&directory);
    let sample = *state
        .energy_samples
        .last()
        .unwrap_or(&mocassin_state::McsEnergySample {
            mcs: 0,
            lattice_energy_ev: 0.0,
            accepted_delta_ev: 0.0,
        });
    state.energy_samples.push(sample);
    let error = adapt(&completed_job(), &state).expect_err("duplicate sample");
    assert!(matches!(
        error,
        StateError::Metadata {
            field: "energySamples",
            ..
        }
    ));
}

#[test]
fn load_mmc_rejects_corrupt_run_mcs_without_fallback() {
    let directory = TestDir::new("mmc-corrupt-run");
    let mut sink = MmcFileStateSink::new(directory.path());
    run_mmc(completed_job(), &mut sink);
    let valid = fs::read(directory.path().join("run.mcs")).expect("valid bytes");
    fs::write(directory.path().join("prerun.mcs"), &valid).expect("prerun");
    fs::write(directory.path().join("run.mcs"), b"\xc1").expect("corrupt run");
    let error = FileStateSource::new(directory.path())
        .load_mmc(&completed_job())
        .expect_err("corrupt run");
    match error {
        StateSourceError::Read { path, source } => {
            assert_eq!(path, directory.path().join("run.mcs"));
            assert!(matches!(source, StateError::Decode { .. }));
        }
        other => panic!("unexpected error {other}"),
    }
}

#[test]
fn adapt_mmc_rejects_a_document_that_carries_kmc_fields_or_time() {
    let directory = TestDir::new("mmc-invalid-shape");
    let state = cancelled_state(&directory);
    let job = completed_job();
    let error = adapt(&job, &{
        let mut mutated = state.clone();
        mutated.global_trackers = Some(vec![[0.0; 3]]);
        mutated
    })
    .expect_err("kmc field");
    assert!(matches!(error, StateError::TrackerCount { .. }));

    let mut time = state.clone();
    time.metadata.simulated_time_s = 1.0;
    assert!(matches!(
        adapt(&job, &time),
        Err(StateError::Metadata {
            field: "simulatedTimeS",
            ..
        })
    ));
}

#[test]
fn adapt_mmc_rejects_a_kmc_document() {
    let directory = TestDir::new("mmc-adapt-kmc-doc");
    let kmc_job = reversible_pair_job(1e-16);
    let mut context = initialize(kmc_job.clone());
    let mut sink = FileStateSink::new(directory.path());
    let clock = ManualClock::default();
    {
        let mut engine = KmcEngine::new(
            &mut context,
            KmcOptions {
                frequency_precheck: false,
                ..KmcOptions::default()
            },
        )
        .expect("kmc engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopProgress,
                &mut sink,
                &clock,
            )
            .expect("kmc run");
    }
    let kmc_state = read(&directory.path().join("run.mcs"));
    assert_eq!(kmc_state.metadata.kind, SimulationKind::Kmc);

    let error = ResumeAdapter::new(&kmc_job)
        .adapt_mmc(&kmc_state)
        .expect_err("kmc job + kmc document");
    assert!(matches!(error, StateError::Metadata { field: "kind", .. }));

    let mut mmc_job = kmc_job;
    mmc_job.kind = SimulationKind::Mmc;
    let error = ResumeAdapter::new(&mmc_job)
        .adapt_mmc(&kmc_state)
        .expect_err("mmc job + kmc document");
    assert!(matches!(error, StateError::Binding { field: "kind", .. }));
}

#[test]
fn source_and_adapter_mmc_errors_map_to_documented_exit_codes() {
    let directory = TestDir::new("mmc-exit-codes");
    let missing = FileStateSource::new(directory.path())
        .load_mmc(&completed_job())
        .expect_err("missing");
    assert_eq!(missing.exit_code().code(), 16);

    let probe = StateSourceError::Probe {
        path: directory.path().join("run.mcs"),
        source: std::io::Error::new(std::io::ErrorKind::PermissionDenied, "denied"),
    };
    assert_eq!(probe.exit_code().code(), 16);

    let read_decode = StateSourceError::Read {
        path: directory.path().join("run.mcs"),
        source: StateError::Decode {
            message: "bad".to_owned(),
        },
    };
    assert_eq!(read_decode.exit_code().code(), 12);

    let read_io = StateSourceError::Read {
        path: directory.path().join("run.mcs"),
        source: StateError::Io {
            path: directory.path().join("run.mcs"),
            stage: "read",
            source: std::io::Error::other("io"),
        },
    };
    assert_eq!(read_io.exit_code().code(), 16);

    let rejected_binding = StateSourceError::Rejected {
        path: directory.path().join("run.mcs"),
        source: StateError::Binding {
            field: "modelSignature",
            expected: "a".repeat(64),
            found: "b".repeat(64),
        },
    };
    assert_eq!(rejected_binding.exit_code().code(), 12);

    let rejected_rng = StateSourceError::Rejected {
        path: directory.path().join("run.mcs"),
        source: StateError::RngState {
            detail: "bad".to_owned(),
        },
    };
    assert_eq!(rejected_rng.exit_code().code(), 13);

    let mismatch = StateSourceError::PhaseFileMismatch {
        path: directory.path().join("run.mcs"),
        expected: mocassin_state::McsPhase::Run,
        found: mocassin_state::McsPhase::Prerun,
    };
    assert_eq!(mismatch.exit_code().code(), 12);
}

#[test]
fn mmc_errors_name_the_path_and_field_without_the_rng_blob() {
    let directory = TestDir::new("mmc-error-text");
    let mut state = cancelled_state(&directory);
    state.metadata.model_signature = "b".repeat(64);
    let _error = adapt(&completed_job(), &state).expect_err("binding");

    let mut sink = MmcFileStateSink::new(directory.path());
    run_mmc(completed_job(), &mut sink);
    let mut wrong_job = completed_job();
    Arc::make_mut(&mut wrong_job.model).signature = "c".repeat(64);
    let source_error = FileStateSource::new(directory.path())
        .load_mmc(&wrong_job)
        .expect_err("binding through source");
    let text = source_error.to_string();
    assert!(text.contains("run.mcs"));
    assert!(text.contains("modelSignature"));
    assert!(!text.contains("MCR1"));
}

#[test]
fn one_way_mmc_swap_then_resume_keeps_initial_lattice_goals_and_break_window() {
    let mut job = valid_signature(one_way_swap_job(&[1, 2, 1, 2], [2, 1, 1], 60, 7));
    set_break_settings(&mut job, Some(1.0), Some(1), Some(1));
    let initial_goals = MmcGoals::for_mmc(60, 2).expect("initial-lattice goals");
    assert_eq!(initial_goals.target_mcs, 200);

    let directory = TestDir::new("mmc-one-way-swap-resume");
    let mut context = initialize(job.clone());
    assert_eq!(context.lattice.mobile_count(), 2);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut sink = MmcFileStateSink::new(directory.path());
    let mut progress = RecordingMmcProgress::new();
    progress.cancel = Some(&cancel);
    progress.cancel_on = Some(1);
    let summary = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("interrupted run")
    };
    assert_eq!(summary.abort, MmcAbort::Cancelled);
    let state = read(&directory.path().join("run.mcs"));
    assert!(
        state.metadata.mcs_count >= 1,
        "at least one accepted one-way swap must precede the checkpoint"
    );
    let remaining_a = (0..2).filter(|cell| state.lattice[cell * 2] == 1).count();
    assert!(
        remaining_a < 2,
        "the saved lattice must have a swapped P0 that is no longer classified mobile"
    );

    let loaded = FileStateSource::new(directory.path())
        .load_mmc(&job)
        .expect("the one-way swap checkpoint adapts from the initial-lattice classification");
    assert_eq!(loaded.mmc.goals, initial_goals);
    assert_eq!(loaded.mmc.goals.target_mcs, 200);

    let mut resumed = resume_context(&job, loaded.resume).expect("the checkpoint resumes");
    let mut engine = MmcEngine::new(
        &mut resumed,
        MmcOptions {
            resume: Some(loaded.mmc),
            ..MmcOptions::default()
        },
    )
    .expect("the resumed engine uses the fixed initial-lattice goals and break window");
    assert_eq!(engine.goals(), initial_goals);

    let cancel_resumed = AtomicBool::new(false);
    let mut progress_resumed = RecordingMmcProgress::new();
    progress_resumed.cancel = Some(&cancel_resumed);
    progress_resumed.cancel_on = Some(1);
    let mut sink_resumed = NoopMmcStateSink;
    let resumed_summary = engine
        .run(
            &cancel_resumed,
            &mut progress_resumed,
            &mut sink_resumed,
            &clock,
        )
        .expect("the resumed block runs");
    assert_eq!(resumed_summary.abort, MmcAbort::Cancelled);
    assert_eq!(resumed_summary.target_mcs, 200);
}

#[test]
fn mmc_resume_rejects_some_mobile_positions_and_wrong_mapping() {
    let directory = TestDir::new("mmc-mobile-none");
    let state = cancelled_state(&directory);
    let job = completed_job();
    let payload = adapt(&job, &state).expect("adapts");
    assert!(payload.resume.mobile_positions.is_none());
    let restored = resume_context(&job, payload.resume.clone()).expect("none resumes");
    assert!(restored.trackers.mobile_positions.is_empty());

    let mut wrong = payload.resume.clone();
    wrong.mobile_positions = Some(vec![0; 3]);
    assert!(matches!(
        resume_context(&job, wrong),
        Err(ContextError::ResumeMismatch {
            what: "mobile mapping"
        })
    ));

    let mut ascending = payload.resume;
    ascending.mobile_positions = Some(
        ascending
            .particles
            .iter()
            .enumerate()
            .filter_map(|(environment, particle)| {
                (particle.get() != 0).then_some(environment as u32)
            })
            .collect(),
    );
    assert!(matches!(
        resume_context(&job, ascending),
        Err(ContextError::ResumeMismatch {
            what: "mobile mapping"
        })
    ));
}

#[test]
fn mmc_resume_state_rejects_a_wrong_particle_count_engine_check() {
    let directory = TestDir::new("mmc-engine-count-check");
    let state = cancelled_state(&directory);
    let job = completed_job();
    let payload = adapt(&job, &state).expect("adapts");
    let mut context = resume_context(&job, payload.resume.clone()).expect("context");
    // Tamper the resumed context lattice after initialization but before engine construction.
    let env = context
        .lattice
        .particles()
        .iter()
        .position(|particle| particle.get() == 1)
        .expect("particle 1");
    context.set_particle(
        mocassin_solver::context::EnvId::new(env as u32),
        mocassin_solver::context::ParticleId::new(2),
    );
    let error = MmcEngine::new(
        &mut context,
        MmcOptions {
            resume: Some(payload.mmc),
            ..MmcOptions::default()
        },
    )
    .expect_err("particle counts changed");
    assert!(matches!(
        error,
        mocassin_solver::mmc::MmcError::Context(ContextError::ResumeMismatch {
            what: "particle counts"
        })
    ));
}
