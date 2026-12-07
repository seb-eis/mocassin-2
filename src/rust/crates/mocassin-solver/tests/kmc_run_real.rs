// SPDX-License-Identifier: MIT

//! Real-package, determinism, and run-flag acceptance for the Step 16 slice-2 run loop.

mod support;

use std::sync::atomic::AtomicBool;

use mocassin_solver::kmc::{KmcAbort, KmcEngine, KmcOptions, KmcPhase};
use mocassin_types::{SimulationKind, SolverJobFlags};

use support::ceria;
use support::energy::one_cell;
use support::initialize;
use support::kmc::{
    ManualClock, NoopProgress, NoopStateSink, RecordingStateSink, enable_prerun, minimal_job,
    reversible_pair_job, set_flags, set_seed, set_site_kt,
};

fn options<'a>() -> KmcOptions<'a> {
    KmcOptions {
        frequency_precheck: false,
        ..KmcOptions::default()
    }
}

fn run_to_completion(
    job: mocassin_types::JobPackage,
    sink: &mut dyn mocassin_solver::kmc::StateSink,
) -> (
    mocassin_solver::kmc::KmcSummary,
    mocassin_solver::context::SimulationContext,
) {
    let mut ctx = initialize(job);
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let mut progress = NoopProgress;
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut progress, sink, &clock)
            .expect("run")
    };
    (summary, ctx)
}

#[test]
fn the_populated_and_ceria_packages_complete_a_short_run() {
    let mut populated = minimal_job(&[2, 0, 1]);
    populated.settings.target_mcsp = 1;
    populated.settings.pre_run_mcsp = 0;
    populated.settings.write_out_count = 0;
    set_site_kt(&mut populated, 1, 1, 1e-16);

    let mut ceria_job = one_cell(ceria(), &[0, 2, 0, 1]);
    ceria_job.kind = SimulationKind::Kmc;
    ceria_job.settings.flags = SolverJobFlags::KMC_SIMULATION;
    ceria_job.settings.target_mcsp = 1;
    ceria_job.settings.pre_run_mcsp = 0;
    ceria_job.settings.write_out_count = 0;
    ceria_job.settings.time_limit_s = None;
    ceria_job.settings.min_success_rate = None;
    ceria_job.settings.normalization_energy_ev = None;
    ceria_job.settings.electric_field_vm = 0.0;
    ceria_job.optimizers.clear();
    set_site_kt(&mut ceria_job, 2, 1, 1e-16);

    let mut populated_sink = RecordingStateSink::default();
    let (populated_summary, populated_ctx) = run_to_completion(populated, &mut populated_sink);
    assert_eq!(populated_summary.abort, KmcAbort::Completed);
    assert_eq!(populated_summary.phase, KmcPhase::Main);
    assert!(populated_summary.final_state_written);
    assert_eq!(populated_sink.writes.len(), 1);
    assert_eq!(populated_sink.writes[0].reason, "completed");
    assert_eq!(populated_ctx.counters.mcs, populated_summary.mcs);

    let mut ceria_sink = RecordingStateSink::default();
    let (ceria_summary, ceria_ctx) = run_to_completion(ceria_job, &mut ceria_sink);
    assert_eq!(ceria_summary.abort, KmcAbort::Completed);
    assert_eq!(ceria_summary.phase, KmcPhase::Main);
    assert!(ceria_summary.final_state_written);
    assert_eq!(ceria_sink.writes.len(), 1);
    assert_eq!(ceria_sink.writes[0].reason, "completed");
    assert!(ceria_ctx.counters.mcs >= 100);
    assert!(ceria_ctx.time_s().is_finite());
}

#[test]
fn the_same_seed_produces_identical_run_state_and_summary() {
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 10);
    job.settings.target_mcsp = 1;
    set_seed(&mut job, [7_u8; 32]);

    let mut first_sink = RecordingStateSink::default();
    let (first_summary, first_ctx) = run_to_completion(job.clone(), &mut first_sink);
    let mut second_sink = RecordingStateSink::default();
    let (second_summary, second_ctx) = run_to_completion(job, &mut second_sink);

    assert_eq!(first_summary, second_summary);
    assert_eq!(first_ctx.counters, second_ctx.counters);
    assert_eq!(first_ctx.time_s(), second_ctx.time_s());
    assert_eq!(first_ctx.normalization, second_ctx.normalization);
    assert_eq!(first_sink.writes.len(), second_sink.writes.len());
    assert_eq!(
        first_sink
            .writes
            .iter()
            .map(|write| (write.reason, write.is_final, write.mcs, write.cycles))
            .collect::<Vec<_>>(),
        second_sink
            .writes
            .iter()
            .map(|write| (write.reason, write.is_final, write.mcs, write.cycles))
            .collect::<Vec<_>>()
    );
}

#[test]
fn no_jump_logging_keeps_trackers_but_allocates_no_histograms() {
    let mut job = reversible_pair_job(1e-16);
    set_flags(
        &mut job,
        SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::NO_JUMP_LOGGING),
    );
    let mut ctx = initialize(job);
    let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
    let outcome = engine.run_cycle().expect("cycle");
    assert_eq!(outcome.kind, mocassin_solver::kmc::CycleOutcome::Accepted);
    assert!(engine.statistics().jump_statistics().is_none());
    assert!(
        engine
            .statistics()
            .global()
            .iter()
            .any(|value| *value != [0.0; 3])
    );
    assert!(
        engine
            .statistics()
            .mobile()
            .iter()
            .any(|value| *value != [0.0; 3])
    );
}

#[test]
fn run_loops_do_not_reuse_a_second_context_or_energy_engine() {
    // The engine is constructed, run, and dropped before the context is inspected. This is the borrow contract:
    // no stored `EnergyEngine` or second mutable context exists.
    let mut job = reversible_pair_job(1e-16);
    job.settings.target_mcsp = 1;
    let mut ctx = initialize(job);
    let mut sink = NoopStateSink;
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(&mut ctx, options()).expect("engine");
        engine
            .run(&cancel, &mut NoopProgress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    assert!(ctx.counters.mcs >= summary.goals.total);
}
