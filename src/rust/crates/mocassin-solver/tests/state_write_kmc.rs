// SPDX-License-Identifier: MIT

//! Real-run KMC `.mcs` acceptance for the 18A file sink.

mod support;

use std::sync::atomic::AtomicBool;

use mocassin_solver::context::{ParticleCounters, SimulationContext};
use mocassin_solver::kmc::{JumpStatistics, KmcAbort, KmcEngine, KmcError, KmcOptions, KmcSummary};
use mocassin_solver::state::FileStateSink;
use mocassin_state::{McsPhase, McsState};
use mocassin_types::{JobPackage, SimulationKind, SolverJobFlags};

use support::initialize;
use support::kmc::{ManualClock, NoopProgress, enable_prerun, reversible_pair_job};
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

struct Captured {
    lattice: Vec<u8>,
    counters: Vec<ParticleCounters>,
    global: Vec<[f64; 3]>,
    mobile: Vec<[f64; 3]>,
    static_: Vec<[f64; 3]>,
    mapping: Vec<u32>,
    jump: Option<Vec<JumpStatistics>>,
}

struct Run {
    summary: KmcSummary,
    context: SimulationContext,
    captured: Captured,
}

fn run_to_completion(job: JobPackage, sink: &mut FileStateSink) -> Run {
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = NoopProgress;
    let (summary, captured) = {
        let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
        let summary = engine
            .run(&cancel, &mut progress, sink, &clock)
            .expect("run");
        let captured = Captured {
            lattice: engine
                .context()
                .lattice
                .particles()
                .iter()
                .map(|particle| particle.get())
                .collect(),
            counters: engine.context().counters.per_particle.clone(),
            global: engine.statistics().global().to_vec(),
            mobile: engine.statistics().mobile().to_vec(),
            static_: engine.statistics().static_().to_vec(),
            mapping: engine.context().mobile_positions().to_vec(),
            jump: engine
                .statistics()
                .jump_statistics()
                .map(|entries| entries.to_vec()),
        };
        (summary, captured)
    };
    Run {
        summary,
        context,
        captured,
    }
}

fn assert_identities(state: &McsState, context: &SimulationContext) -> Result<(), String> {
    let pc = context.dimensions.pc() as usize;
    let global = context.trackers.global_tracker_count as usize;
    let mapping = context.global_tracker_mapping();
    if pc == 0 || !mapping.len().is_multiple_of(pc) {
        return Err("invalid mapping shape".to_owned());
    }
    let collection_count = mapping.len() / pc;
    let mut expected: Vec<Option<(u32, u32)>> = vec![None; global];
    for collection in 0..collection_count {
        for particle in 0..pc {
            let index = mapping[collection * pc + particle];
            if index < 0 {
                continue;
            }
            let index = index as usize;
            if index >= global {
                return Err("mapping index out of range".to_owned());
            }
            if expected[index].is_some() {
                return Err("mapping index duplicated".to_owned());
            }
            expected[index] = Some((particle as u32, collection as u32));
        }
    }
    let entries = state
        .jump_statistics
        .as_deref()
        .ok_or_else(|| "jumpStatistics missing".to_owned())?;
    if entries.len() != global {
        return Err("jumpStatistics length".to_owned());
    }
    let mut seen = vec![false; global];
    for entry in entries {
        let index = entry.global_tracker_index as usize;
        if index >= global || seen[index] {
            return Err("globalTrackerIndex uniqueness/range".to_owned());
        }
        seen[index] = true;
        let (particle, transition) =
            expected[index].ok_or_else(|| "missing expected mapping".to_owned())?;
        if entry.particle_index != particle {
            return Err(format!("particleIndex at {index}"));
        }
        if entry.transition_index != transition {
            return Err(format!("transitionIndex at {index}"));
        }
    }
    if seen.iter().any(|value| !value) {
        return Err("mapping one-cover".to_owned());
    }
    Ok(())
}

fn assert_histogram(
    wire: &mocassin_state::McsHistogram,
    live: &mocassin_solver::kmc::JumpHistogram,
) {
    assert_eq!(wire.min_ev, live.min_ev);
    assert_eq!(wire.max_ev, live.max_ev);
    assert_eq!(wire.bins, live.bins);
    assert_eq!(wire.underflow, live.underflow);
    assert_eq!(wire.overflow, live.overflow);
}

#[test]
fn real_kmc_run_writes_a_readable_run_state() {
    let directory = TestDir::new("kmc-readable");
    let mut sink = FileStateSink::new(directory.path());
    let run = run_to_completion(job(), &mut sink);
    assert_eq!(run.summary.abort, KmcAbort::Completed);
    let path = directory.path().join("run.mcs");
    assert!(path.exists());
    let state = read(&path);
    assert_eq!(state.metadata.phase, McsPhase::Run);
    assert_eq!(state.metadata.kind, SimulationKind::Kmc);
    assert_eq!(state.metadata.mcs_count, run.summary.mcs);
    assert_eq!(state.metadata.wall_time_s, Some(run.summary.wall_time_s));
    assert!(state.energy_samples.is_empty());
}

#[test]
fn live_payload_matches_the_context_and_collector() {
    let directory = TestDir::new("kmc-live");
    let mut sink = FileStateSink::new(directory.path());
    let run = run_to_completion(job(), &mut sink);
    let state = read(&directory.path().join("run.mcs"));

    assert_eq!(state.lattice.as_ref(), run.captured.lattice.as_slice());
    assert_eq!(state.counters.len(), run.captured.counters.len());
    for (index, (wire, live)) in state
        .counters
        .iter()
        .zip(&run.captured.counters)
        .enumerate()
    {
        assert_eq!(wire.particle_index, index as u32);
        assert_eq!(wire.skip, live.skip);
        assert_eq!(wire.success, live.success);
        assert_eq!(wire.rejected, live.rejected);
        assert_eq!(wire.blocked, live.blocked);
        assert_eq!(wire.start_unstable, live.start_unstable);
        assert_eq!(wire.end_unstable, live.end_unstable);
    }
    assert_eq!(
        state.global_trackers.as_deref(),
        Some(run.captured.global.as_slice())
    );
    assert_eq!(
        state.mobile_trackers.as_deref(),
        Some(run.captured.mobile.as_slice())
    );
    assert_eq!(
        state.static_trackers.as_deref(),
        Some(run.captured.static_.as_slice())
    );
    assert_eq!(
        state.mobile_mapping.as_deref(),
        Some(run.captured.mapping.as_slice())
    );
    assert_eq!(state.metadata.cycle_count, run.context.counters.cycles);
    assert_eq!(state.metadata.mcs_count, run.context.counters.mcs);
}

#[test]
fn jump_statistics_match_the_live_collector() {
    let directory = TestDir::new("kmc-histograms");
    let mut sink = FileStateSink::new(directory.path());
    let run = run_to_completion(job(), &mut sink);
    let state = read(&directory.path().join("run.mcs"));
    let live = run.captured.jump.as_ref().expect("jump logging on");
    let wire = state.jump_statistics.as_ref().expect("jump statistics");
    assert_eq!(wire.len(), live.len());
    for (wire, live) in wire.iter().zip(live) {
        assert_eq!(wire.accepted_count, live.accepted_count);
        assert_histogram(&wire.edge, &live.edge);
        assert_histogram(&wire.positive_configuration, &live.positive_conf);
        assert_histogram(&wire.negative_configuration, &live.negative_conf);
        assert_histogram(&wire.total, &live.total);
    }
}

#[test]
fn jump_statistics_identity_matches_the_live_mapping() {
    let directory = TestDir::new("kmc-identity");
    let mut sink = FileStateSink::new(directory.path());
    let run = run_to_completion(job(), &mut sink);
    let state = read(&directory.path().join("run.mcs"));
    assert_identities(&state, &run.context).expect("identity triples");
}

#[test]
fn jump_statistics_identity_swapped_label_is_rejected() {
    let directory = TestDir::new("kmc-identity-negative");
    let mut sink = FileStateSink::new(directory.path());
    let run = run_to_completion(job(), &mut sink);
    let state = read(&directory.path().join("run.mcs"));
    let mut swapped_particle = state.clone();
    let entries = swapped_particle
        .jump_statistics
        .as_mut()
        .expect("jump statistics");
    let first = &mut entries[0];
    let particle_count = swapped_particle.metadata.particle_count;
    first.particle_index = (first.particle_index + 1) % particle_count;
    assert!(assert_identities(&swapped_particle, &run.context).is_err());

    let mut swapped_transition = state;
    swapped_transition
        .jump_statistics
        .as_mut()
        .expect("jump statistics")[0]
        .transition_index += 1;
    assert!(assert_identities(&swapped_transition, &run.context).is_err());
}

#[test]
fn invalid_global_tracker_mapping_fails_closed() {
    let mut job = job();
    let model = std::sync::Arc::make_mut(&mut job.model);
    let mut changed = false;
    for value in &mut model.transitions.global_tracker_mapping {
        if *value >= 0 {
            *value = -1;
            changed = true;
            break;
        }
    }
    assert!(changed, "the fixture must contain a global tracker mapping");
    let directory = TestDir::new("kmc-invalid-map");
    let mut sink = FileStateSink::new(directory.path());
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = NoopProgress;
    let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
    let error = engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect_err("invalid mapping must fail");
    assert!(matches!(error, KmcError::StateSink(_)));
    assert!(!directory.path().join("run.mcs").exists());
}

#[test]
fn prerun_and_main_writes_use_their_phase_files() {
    let directory = TestDir::new("kmc-phases");
    let mut job = job();
    enable_prerun(&mut job, 10);
    job.settings.target_mcsp = 1;
    let mut sink = FileStateSink::new(directory.path());
    let run = run_to_completion(job, &mut sink);
    assert_eq!(run.summary.abort, KmcAbort::Completed);
    assert!(directory.path().join("prerun.mcs").exists());
    let prerun = read(&directory.path().join("prerun.mcs"));
    let run_state = read(&directory.path().join("run.mcs"));
    assert_eq!(prerun.metadata.phase, McsPhase::Prerun);
    assert_eq!(run_state.metadata.phase, McsPhase::Run);
    assert_eq!(prerun.metadata.prerun_goal, run.summary.goals.pre_run);
    assert_eq!(prerun.metadata.total_goal, run.summary.goals.initial_total);
    assert_eq!(run_state.metadata.total_goal, run.summary.goals.total);
    assert_eq!(run_state.metadata.mcs_count, run.summary.mcs);
}

#[test]
fn written_metadata_matches_the_job_and_context() {
    let directory = TestDir::new("kmc-metadata");
    let mut sink = FileStateSink::new(directory.path());
    let run = run_to_completion(job(), &mut sink);
    let state = read(&directory.path().join("run.mcs"));
    let context = &run.context;
    assert_eq!(state.metadata.model_signature, context.job.model.signature);
    assert_eq!(state.metadata.job_id, context.job.job_id);
    assert_eq!(
        state.metadata.lattice_size,
        context.dimensions.lattice_size()
    );
    assert_eq!(state.metadata.position_count, context.dimensions.p());
    assert_eq!(state.metadata.particle_count, context.dimensions.pc());
    assert_eq!(
        state.metadata.temperature_k,
        context.job.settings.temperature_k
    );
    assert_eq!(state.metadata.target_mcsp, context.job.settings.target_mcsp);
    assert_eq!(
        state.metadata.seed_hash,
        mocassin_rng::seed_hash(&context.job.seed)
    );
    assert_eq!(state.metadata.flags, context.state_flags);
    assert_eq!(
        state.metadata.rng_state.as_ref(),
        context.rng.export_state().to_bytes().as_slice()
    );
}

#[test]
fn no_jump_logging_writes_empty_jump_statistics() {
    let directory = TestDir::new("kmc-no-jump-log");
    let mut job = job();
    job.settings.flags = job.settings.flags.union(SolverJobFlags::NO_JUMP_LOGGING);
    let mut sink = FileStateSink::new(directory.path());
    let run = run_to_completion(job, &mut sink);
    assert_eq!(run.summary.abort, KmcAbort::Completed);
    let state = read(&directory.path().join("run.mcs"));
    assert!(state.jump_statistics.as_ref().is_some_and(Vec::is_empty));
    assert!(state.global_trackers.is_some());
    assert!(state.mobile_trackers.is_some());
    assert!(state.static_trackers.is_some());
}

#[test]
fn write_out_count_and_final_guarantee_produce_the_expected_files() {
    let directory = TestDir::new("kmc-write-out");
    let mut job = job();
    job.settings.write_out_count = 1;
    let mut sink = FileStateSink::new(directory.path());
    let run = run_to_completion(job, &mut sink);
    assert_eq!(run.summary.abort, KmcAbort::Completed);
    assert!(run.summary.final_state_written);
    assert!(directory.path().join("run.mcs").exists());
}

#[test]
fn no_saving_never_calls_the_file_sink() {
    let directory = TestDir::new("kmc-no-saving");
    let mut job = job();
    job.settings.flags = job.settings.flags.union(SolverJobFlags::NO_SAVING);
    let missing = directory.path().join("missing");
    let mut sink = FileStateSink::new(&missing);
    let run = run_to_completion(job, &mut sink);
    assert_eq!(run.summary.abort, KmcAbort::Completed);
    assert!(!missing.exists());
}

#[test]
fn a_failed_file_sink_stops_the_run_with_exit_16() {
    let directory = TestDir::new("kmc-sink-failure");
    let missing = directory.path().join("missing");
    let mut sink = FileStateSink::new(&missing);
    let mut job = job();
    job.settings.target_mcsp = 1;
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = NoopProgress;
    let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
    let error = engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect_err("missing directory must fail");
    assert!(matches!(error, KmcError::StateSink(_)));
}
