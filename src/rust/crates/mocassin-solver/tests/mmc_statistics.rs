// SPDX-License-Identifier: MIT

//! 17B MMC energy-sample, statistics, and dump-format tests.

mod support;

use std::sync::atomic::AtomicBool;
use std::time::Duration;

use mocassin_solver::mmc::{MmcAbort, MmcEngine, MmcOptions, MmcSummary, format_statistics_dump};

use support::initialize;
use support::kmc::ManualClock;
use support::mmc::{
    RecordingMmcProgress, RecordingMmcStateSink, mmc_one_cell, set_result_sample, set_time_limit,
    three_site,
};

fn engine(ctx: &mut mocassin_solver::context::SimulationContext) -> MmcEngine<'_> {
    MmcEngine::new(ctx, MmcOptions::default()).expect("MMC engine constructs")
}

fn synthetic_summary(abort: MmcAbort, mcs: u64) -> MmcSummary {
    MmcSummary {
        abort,
        cycles: 10,
        mcs,
        target_mcs: 200,
        wall_time_s: 12.0,
        mcs_rate: 4.0,
        cycle_rate: 5.0,
        acceptance_rate: 0.5,
        lattice_energy_ev: 0.0,
        mean_lattice_energy_ev: 0.0,
        energy_sample_count: 1,
        break_warnings: 0,
        final_state_written: true,
    }
}

#[test]
fn mmc_energy_samples_are_monotonic_and_mean_correct() {
    let mut job = mmc_one_cell(&[2, 0, 1]);
    set_result_sample(&mut job, Some(1));
    let mut ctx = initialize(job);
    let initial_energy = ctx.lattice_energy_ev;
    let mut engine = engine(&mut ctx);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("run");
    assert_eq!(summary.abort, MmcAbort::Completed);
    let samples = engine.statistics().energy_samples().to_vec();
    assert!(samples.len() > 1);
    let mut previous_mcs = 0;
    let mut previous_energy = initial_energy;
    for sample in samples {
        assert!(sample.mcs > previous_mcs);
        let accepted = sample.mcs - previous_mcs;
        let expected = (sample.lattice_energy_ev - previous_energy) / accepted as f64;
        assert!(
            (sample.mean_accepted_delta_ev - expected).abs() < 1e-9,
            "sample mean {} != energy difference {expected}",
            sample.mean_accepted_delta_ev
        );
        previous_mcs = sample.mcs;
        previous_energy = sample.lattice_energy_ev;
    }
    assert_eq!(previous_mcs, summary.mcs);
}

#[test]
fn mmc_energy_samples_zero_accepted_stay_finite() {
    let mut job = mmc_one_cell(&[1, 0, 1]);
    set_time_limit(&mut job, Some(1));
    let mut ctx = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    progress.clock = Some(&clock);
    progress.advances.push_back(Duration::from_secs(2));
    let mut engine = engine(&mut ctx);
    let summary = engine
        .run(&AtomicBool::new(false), &mut progress, &mut sink, &clock)
        .expect("run");
    assert_eq!(summary.abort, MmcAbort::TimeLimit);
    assert_eq!(summary.mcs, 0);
    let last = engine
        .statistics()
        .energy_samples()
        .last()
        .expect("the final sample exists");
    assert_eq!(last.mcs, 0);
    assert_eq!(last.mean_accepted_delta_ev, 0.0);
    assert!(last.lattice_energy_ev.is_finite());
    assert!(summary.mean_lattice_energy_ev.is_finite());
    assert!(summary.lattice_energy_ev.is_finite());
}

#[test]
fn mmc_energy_samples_cap_is_checked_before_allocation() {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    set_result_sample(&mut job, Some(1));
    let mut ctx = initialize(job);
    let error = MmcEngine::new(
        &mut ctx,
        MmcOptions {
            max_energy_samples: 1,
            ..MmcOptions::default()
        },
    )
    .expect_err("the sample plan exceeds the cap");
    assert_eq!(error.exit_code().code(), 12);
}

#[test]
fn mmc_statistics_acceptance_rate_and_state_shape() {
    let mut ctx = initialize(three_site(false, 0.0, [1, 2, 2], 1000.0, 4));
    let mut engine = engine(&mut ctx);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = RecordingMmcProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let _summary = engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("run");
    let stats = engine.statistics();
    let context = engine.context();
    assert_eq!(stats.accepted(), context.counters.mcs);
    assert_eq!(stats.attempts(), context.counters.cycles);
    let rejected: u64 = context
        .counters
        .per_particle
        .iter()
        .map(|counter| counter.rejected)
        .sum();
    let blocked: u64 = context
        .counters
        .per_particle
        .iter()
        .map(|counter| counter.blocked)
        .sum();
    assert_eq!(stats.rejected(), rejected);
    assert_eq!(stats.blocked(), blocked);
    assert!(
        (stats.acceptance_rate() - stats.accepted() as f64 / stats.attempts() as f64).abs() < 1e-12
    );
    assert!(context.counters.per_particle.iter().all(|counter| {
        counter.skip == 0 && counter.start_unstable == 0 && counter.end_unstable == 0
    }));
}

#[test]
fn mmc_statistics_dump_uses_na_for_kmc_only_fields() {
    let mut ctx = initialize(three_site(false, 0.0, [1, 2, 2], 1000.0, 5));
    let engine = engine(&mut ctx);
    let summary = synthetic_summary(MmcAbort::Completed, 50);
    let dump = format_statistics_dump(&summary, engine.statistics(), engine.context());
    assert!(dump.starts_with("<STATISTICS_DUMP>\n"));
    assert!(dump.contains("Status => Pre run completion       : n/a"));
    assert!(dump.contains("Time => Simulated                  : n/a"));
    assert!(dump.contains("Time => Per cycle                  : n/a"));
    assert!(dump.contains("Probability => Norm. Factor        : n/a"));
    assert!(dump.contains("Movement => Total Tracked count"));
    assert!(dump.lines().any(|line| {
        line.starts_with("Diffusion => Total D_Tracer (R^3)") && line.ends_with(": n/a")
    }));
    assert!(dump.contains("Particle => 0 void (charge 0) :"));
    assert!(dump.ends_with("<END_STATISTICS_DUMP>\n"));
    assert!(dump.contains("Final => Summary"));
    assert!(dump.contains("SIMULATED_TIME_S=n/a"));
    assert!(dump.contains("STATE_RUN=null"));
    assert!(dump.contains("STATE_PRERUN=null"));
    assert!(!dump.contains("NaN"));
    assert!(!dump.contains("nan"));
    assert!(!dump.contains("inf"));
}

#[test]
fn mmc_statistics_dump_preserves_numeric_completion_eta() {
    let mut ctx = initialize(three_site(false, 0.0, [1, 2, 2], 1000.0, 8));
    let engine = engine(&mut ctx);
    let dump = format_statistics_dump(
        &synthetic_summary(MmcAbort::Completed, 50),
        engine.statistics(),
        engine.context(),
    );
    let eta = dump
        .lines()
        .find(|line| line.starts_with("Time => Completion ETA"))
        .expect("completion ETA line");
    assert!(eta.ends_with(": P00DT00H00M37S"), "{eta}");
}

#[test]
fn mmc_statistics_dump_pins_numeric_format() {
    let mut ctx = initialize(three_site(false, 0.0, [1, 2, 2], 1000.0, 6));
    let engine = engine(&mut ctx);
    let summary = synthetic_summary(MmcAbort::Completed, 50);
    let dump = format_statistics_dump(&summary, engine.statistics(), engine.context());
    assert!(dump.contains("Status => Completion               : 50 / 200 (+2.500e+001%)"));
    assert!(dump.contains("Time => Program running            : P00DT00H00M12S"));
    assert!(dump.contains("Energy => Lattice                  : +0.000000000000e+000"));
    assert!(dump.contains(
        "Particle => 0 void (charge 0) : skip 0 success 0 rejected 0 blocked 0 startUnstable 0 endUnstable 0"
    ));
    assert!(dump.contains("Rate => Acceptance                 : +5.000e+001%"));
}

#[test]
fn mmc_statistics_dump_guards_non_finite_acceptance_and_negative_zero() {
    let mut ctx = initialize(three_site(false, 0.0, [1, 2, 2], 1000.0, 9));
    let engine = engine(&mut ctx);
    for (acceptance_rate, expected) in [
        (f64::NAN, "n/a"),
        (f64::INFINITY, "n/a"),
        (f64::NEG_INFINITY, "n/a"),
        (f64::MAX, "n/a"),
        (-0.0, "+0.000e+000%"),
    ] {
        let mut summary = synthetic_summary(MmcAbort::Completed, 50);
        summary.acceptance_rate = acceptance_rate;
        let dump = format_statistics_dump(&summary, engine.statistics(), engine.context());
        let line = dump
            .lines()
            .find(|line| line.starts_with("Rate => Acceptance"))
            .expect("acceptance line");
        assert_eq!(
            line,
            format!("Rate => Acceptance                 : {expected}"),
            "{acceptance_rate}"
        );
        assert!(!dump.contains("NaN"), "{dump}");
        assert!(!dump.to_ascii_lowercase().contains("nan"), "{dump}");
        assert!(!dump.contains("inf"), "{dump}");
    }
}

#[test]
fn mmc_statistics_dump_reports_equilibrium_and_completed_reasons() {
    let mut ctx = initialize(three_site(false, 0.0, [1, 2, 2], 1000.0, 7));
    let engine = engine(&mut ctx);
    let completed = format_statistics_dump(
        &synthetic_summary(MmcAbort::Completed, 50),
        engine.statistics(),
        engine.context(),
    );
    let equilibrium = format_statistics_dump(
        &synthetic_summary(MmcAbort::EquilibriumReached, 50),
        engine.statistics(),
        engine.context(),
    );
    assert!(completed.contains("Abort => Reason                    : completed"));
    assert!(equilibrium.contains("Abort => Reason                    : equilibrium"));
    assert!(completed.contains("Abort => Exit code                 : 0"));
    assert!(equilibrium.contains("Abort => Exit code                 : 0"));
}
