// SPDX-License-Identifier: MIT

//! Real-run MMC `.mcs` acceptance for the 18A file sink.

mod support;

use std::sync::Arc;
use std::sync::atomic::AtomicBool;

use mocassin_solver::context::ParticleCounters;
use mocassin_solver::mmc::{MmcAbort, MmcEngine, MmcOptions, MmcSummary};
use mocassin_solver::state::MmcFileStateSink;
use mocassin_state::McsPhase;
use mocassin_types::{JobPackage, SimulationKind};

use support::initialize;
use support::kmc::ManualClock;
use support::mmc::{
    NoopMmcProgress, set_break_settings, set_no_saving, set_target_mcsp, set_write_out_count,
    three_site,
};
use support::state::{TestDir, read};

fn with_valid_signature(mut job: JobPackage) -> JobPackage {
    // `three_site` is a synthetic engine fixture; the `.mcs` model signature is the parameterized identity
    // string and version 1 requires a 64-character lowercase hexadecimal value.
    Arc::make_mut(&mut job.model).signature = "a".repeat(64);
    job
}

fn job() -> JobPackage {
    let mut job = with_valid_signature(three_site(false, 0.0, [1, 2, 2], 1000.0, 3));
    set_target_mcsp(&mut job, 10);
    set_write_out_count(&mut job, 0);
    job
}

struct Captured {
    lattice: Vec<u8>,
    counters: Vec<ParticleCounters>,
    samples: Vec<mocassin_solver::mmc::MmcEnergySample>,
}

struct Run {
    summary: MmcSummary,
    captured: Captured,
}

fn run_to_completion(job: JobPackage, sink: &mut MmcFileStateSink) -> Run {
    let mut context = initialize(job);
    let cancel = AtomicBool::new(false);
    let clock = ManualClock::default();
    let mut progress = NoopMmcProgress;
    let (summary, captured) = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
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
            samples: engine.statistics().energy_samples().to_vec(),
        };
        (summary, captured)
    };
    Run { summary, captured }
}

#[test]
fn real_mmc_run_writes_a_readable_run_state() {
    let directory = TestDir::new("mmc-readable");
    let mut sink = MmcFileStateSink::new(directory.path());
    let run = run_to_completion(job(), &mut sink);
    assert_eq!(run.summary.abort, MmcAbort::Completed);
    let path = directory.path().join("run.mcs");
    let state = read(&path);
    assert_eq!(state.metadata.kind, SimulationKind::Mmc);
    assert_eq!(state.metadata.phase, McsPhase::Run);
    assert_eq!(state.metadata.mcs_count, run.summary.mcs);
}

#[test]
fn live_payload_matches_the_context_and_counters() {
    let directory = TestDir::new("mmc-live");
    let mut sink = MmcFileStateSink::new(directory.path());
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
    assert!(state.global_trackers.is_none());
    assert!(state.mobile_trackers.is_none());
    assert!(state.static_trackers.is_none());
    assert!(state.mobile_mapping.is_none());
    assert!(state.jump_statistics.is_none());
}

#[test]
fn mmc_state_has_no_kmc_trackers_and_zero_time() {
    let directory = TestDir::new("mmc-shape");
    let mut sink = MmcFileStateSink::new(directory.path());
    let run = run_to_completion(job(), &mut sink);
    let state = read(&directory.path().join("run.mcs"));
    assert_eq!(
        state.metadata.tracker_counts,
        mocassin_state::McsTrackerCounts::zeroed()
    );
    assert_eq!(state.metadata.simulated_time_s, 0.0);
    assert_eq!(state.metadata.normalization_factor, 1.0);
    assert_eq!(state.metadata.fixed_normalization_factor, 1.0);
    assert_eq!(state.metadata.raw_max_jump_probability, 0.0);
    assert_eq!(state.metadata.prerun_goal, 0);
    assert_eq!(state.metadata.total_goal, 0);
    assert_eq!(state.metadata.mcs_count, run.summary.mcs);
}

#[test]
fn mmc_energy_samples_round_trip() {
    let directory = TestDir::new("mmc-samples");
    let mut sink = MmcFileStateSink::new(directory.path());
    let run = run_to_completion(job(), &mut sink);
    let state = read(&directory.path().join("run.mcs"));
    assert_eq!(state.energy_samples.len(), run.captured.samples.len());
    for (wire, live) in state.energy_samples.iter().zip(&run.captured.samples) {
        assert_eq!(wire.mcs, live.mcs);
        assert_eq!(wire.lattice_energy_ev, live.lattice_energy_ev);
        assert_eq!(wire.accepted_delta_ev, live.mean_accepted_delta_ev);
    }
}

#[test]
fn mmc_equilibrium_abort_reason_is_written() {
    let directory = TestDir::new("mmc-equilibrium");
    let mut job = with_valid_signature(three_site(true, 0.1, [1, 2, 2], 300.0, 5));
    set_break_settings(&mut job, Some(100.0), Some(1), Some(1));
    let mut sink = MmcFileStateSink::new(directory.path());
    let run = run_to_completion(job, &mut sink);
    assert_eq!(run.summary.abort, MmcAbort::EquilibriumReached);
    let state = read(&directory.path().join("run.mcs"));
    assert_eq!(state.metadata.abort_reason, "equilibrium");
}

#[test]
fn mmc_no_saving_never_calls_the_file_sink() {
    let directory = TestDir::new("mmc-no-saving");
    let mut job = job();
    set_no_saving(&mut job, true);
    let missing = directory.path().join("missing");
    let mut sink = MmcFileStateSink::new(&missing);
    let run = run_to_completion(job, &mut sink);
    assert_eq!(run.summary.abort, MmcAbort::Completed);
    assert!(!missing.exists());
}
