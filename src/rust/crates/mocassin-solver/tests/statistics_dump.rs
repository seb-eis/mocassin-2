// SPDX-License-Identifier: MIT

//! Shared `<STATISTICS_DUMP>` formatter acceptance tests.

mod support;

use mocassin_solver::context::SimulationContext;
use mocassin_solver::kmc::{
    KmcAbort, KmcError, KmcGoals, KmcPhase, KmcProgress, KmcSummary, StatisticsCollector,
};
use mocassin_solver::statistics::format::{percent_scientific, scientific};
use mocassin_solver::statistics::{
    DerivedStatistics, OutputPaths, StatisticsDump, derive_statistics,
};
use mocassin_types::SolverJobFlags;
use support::initialize;
use support::statistics::job;

fn fixture(
    job: mocassin_types::JobPackage,
) -> (SimulationContext, StatisticsCollector, DerivedStatistics) {
    let mut context = initialize(job);
    context.time_s = 1.0;
    context.counters.cycles = 2;
    context.counters.mcs = 2;
    context.counters.per_particle[2].success = 2;
    let statistics =
        StatisticsCollector::new(&context, false, 5.0, 256 * 1024 * 1024).expect("collector");
    let derived = derive_statistics(&context, &statistics);
    (context, statistics, derived)
}

fn progress() -> KmcProgress {
    KmcProgress {
        phase: KmcPhase::Main,
        mcs: 50,
        goal: 100,
        cycles: 60,
        elapsed_s: 12.0,
        simulated_time_s: 1.0,
        mcs_rate: 4.0,
        cycle_rate: 5.0,
        eta_s: Some(12.5),
        k_norm: 1.0,
        raw_max: 1.0,
    }
}

fn summary() -> KmcSummary {
    KmcSummary {
        abort: KmcAbort::Completed,
        phase: KmcPhase::Main,
        cycles: 60,
        mcs: 50,
        simulated_time_s: 1.0,
        wall_time_s: 12.0,
        mcs_rate: 4.0,
        cycle_rate: 5.0,
        goals: KmcGoals {
            pre_run: 0,
            main_base: 100,
            initial_total: 100,
            total: 100,
            cycles_per_block: 1,
        },
        k_fix: 1.0,
        k_auto: 1.0,
        k_norm: 1.0,
        raw_max: 1.0,
        final_state_written: true,
    }
}

#[test]
fn kmc_dump_contains_extended_lines_units_and_per_particle_blocks() {
    let (context, statistics, derived) = fixture(job(
        [2, 0, 1, 2, 3, 0],
        [2, 1, 1],
        [0.0, -2.0, 2.0, 0.0],
        [false; 4],
    ));
    let dump = StatisticsDump::from_kmc_progress(
        &progress(),
        &context,
        &statistics,
        &derived,
        OutputPaths {
            run: Some("0001-run.mcs"),
            prerun: None,
        },
    )
    .format();
    assert!(dump.starts_with("<STATISTICS_DUMP>\n"));
    assert!(dump.ends_with("<END_STATISTICS_DUMP>\n"));
    assert!(dump.contains("Movement => Total Tracked count"));
    assert!(dump.contains("Movement => Total Ensemble R       :"));
    assert!(dump.contains("[m]"));
    assert!(dump.contains("Diffusion => Total D_Tracer (R^3)"));
    assert!(dump.contains("[m^2 s^-1]"));
    assert!(dump.contains("Mobility => Total Field direction"));
    assert!(dump.contains("[m^2 V^-1 s^-1]"));
    assert!(dump.contains("Conductivity => Total Field direction"));
    assert!(dump.contains("[S m^-1]"));
    assert!(dump.contains("Haven => Total Ratio"));
    assert!(dump.contains("Migration => Total Average rate"));
    assert!(dump.contains("[Hz]"));
    assert!(dump.contains(
        "Particle => 0 void (charge 0) : skip 0 success 0 rejected 0 blocked 0 startUnstable 0 endUnstable 0"
    ));
    assert!(dump.contains("Particle => 2 Li+ (charge 2)"));
    assert!(dump.contains("Particle => 3 Neutral (charge 0)"));
    assert!(dump.contains("Particle => 0 Tracked count"));
    assert!(dump.contains("Tracked count"));
    assert!(dump.contains("Particle density"));
    // Neutral species has n/a charge transport while its movement block remains present.
    let neutral_block = dump
        .lines()
        .filter(|line| line.starts_with("Particle => 3 "))
        .collect::<Vec<_>>()
        .join("\n");
    assert!(neutral_block.contains("Mobility => Field direction"));
    assert!(neutral_block.contains(": n/a"));
    assert!(dump.contains("ERR_CODE =>"));
}

#[test]
fn scientific_formatting_matches_17b_19a_conventions() {
    assert_eq!(scientific(1.5), "+1.500000000000e+000");
    assert_eq!(scientific(0.0), "+0.000000000000e+000");
    assert_eq!(scientific(-0.0), "+0.000000000000e+000");
    assert_eq!(scientific(-2.0e-5), "-2.000000000000e-005");
    assert_eq!(percent_scientific(50.0), "+5.000e+001%");
    assert_eq!(percent_scientific(0.0), "+0.000e+000%");
}

#[test]
fn final_line_reports_exit_code_state_flags_abort_wall_simulated_and_paths() {
    let (context, statistics, derived) =
        fixture(job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]));
    let dump = StatisticsDump::from_kmc_final(
        &summary(),
        &context,
        &statistics,
        &derived,
        OutputPaths {
            run: Some("0001-run.mcs"),
            prerun: Some("0001-prerun.mcs"),
        },
        0,
    )
    .format();
    let final_line = dump
        .lines()
        .find(|line| line.starts_with("Final => Summary"))
        .expect("final summary line");
    assert!(final_line.contains("ERR_CODE=0"));
    assert!(final_line.contains("STATE_FLAGS=0"));
    assert!(final_line.contains("ABORT_REASON=completed"));
    assert!(final_line.contains("WALL_TIME_S=+1.200000000000e+001"));
    assert!(final_line.contains("SIMULATED_TIME_S=+1.000000000000e+000"));
    assert!(final_line.contains("STATE_RUN=0001-run.mcs"));
    assert!(final_line.contains("STATE_PRERUN=0001-prerun.mcs"));
    assert!(!dump.contains("NaN"));
    assert!(!dump.contains("inf"));
}

#[test]
fn engine_already_completed_summary_emits_exit_18_final_dump() {
    let (context, statistics, derived) =
        fixture(job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]));
    let mut completed = summary();
    completed.abort = KmcAbort::AlreadyCompleted;
    let dump = StatisticsDump::from_kmc_final(
        &completed,
        &context,
        &statistics,
        &derived,
        OutputPaths::default(),
        18,
    )
    .format();
    assert!(
        dump.lines()
            .any(|line| line.starts_with("ERR_CODE =>") && line.ends_with(": 18"))
    );
    let final_line = dump
        .lines()
        .find(|line| line.starts_with("Final => Summary"))
        .expect("final summary line");
    assert!(final_line.contains("ERR_CODE=18"), "{final_line}");
    assert!(
        final_line.contains("ABORT_REASON=completed"),
        "{final_line}"
    );
}

#[test]
fn kmc_error_dump_reports_error_headers_and_state() {
    let (mut context, statistics, _) =
        fixture(job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]));
    context.counters.cycles = 7;
    context.counters.mcs = 3;
    let error = KmcError::Invariant {
        what: "statistics test",
    };
    let dump = StatisticsDump::from_kmc_error(
        &error,
        &context,
        &statistics,
        15.0,
        OutputPaths {
            run: None,
            prerun: Some("0001-prerun.mcs"),
        },
    )
    .format();
    assert!(dump.contains("Abort => Reason                    : error"));
    assert!(dump.contains("Abort => Exit code                 : 13"));
    assert!(
        dump.lines()
            .any(|line| line.starts_with("ERR_CODE =>") && line.ends_with(": 13"))
    );
    assert!(
        dump.lines()
            .any(|line| line.starts_with("ABORT_REASON =>") && line.ends_with(": error"))
    );
    assert!(dump.contains("Cycles => Total                    : 7"));
    assert!(dump.contains("Rate => Mcs                        : n/a"));
    let final_line = dump
        .lines()
        .find(|line| line.starts_with("Final => Summary"))
        .expect("final summary line");
    assert!(final_line.contains("ERR_CODE=13"));
    assert!(final_line.contains("ABORT_REASON=error"));
    assert!(final_line.contains("WALL_TIME_S=+1.500000000000e+001"));
    assert!(final_line.contains("STATE_PRERUN=0001-prerun.mcs"));
}

#[test]
fn kmc_error_phase_ignores_prerun_goal_without_use_prerun_flag() {
    let mut job_value = job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]);
    job_value.settings.pre_run_mcsp = 100;
    assert!(
        !job_value
            .settings
            .flags
            .contains(SolverJobFlags::USE_PRERUN)
    );
    let (context, statistics, _) = fixture(job_value);
    let error = KmcError::Invariant { what: "phase test" };
    let dump =
        StatisticsDump::from_kmc_error(&error, &context, &statistics, 1.0, OutputPaths::default())
            .format();
    assert!(dump.contains("Status => Completion"));
    assert!(
        !dump
            .lines()
            .any(|line| line.starts_with("Status => Completion") && line.ends_with(": n/a")),
        "a main run without USE_PRERUN must not be labelled as pre-run: {dump}"
    );
    assert!(dump.contains("Status => Pre run completion       : n/a"));

    let mut flag_job = job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]);
    flag_job.settings.pre_run_mcsp = 100;
    flag_job.settings.flags = flag_job.settings.flags.union(SolverJobFlags::USE_PRERUN);
    let (context, statistics, _) = fixture(flag_job);
    let dump =
        StatisticsDump::from_kmc_error(&error, &context, &statistics, 1.0, OutputPaths::default())
            .format();
    assert!(
        dump.lines()
            .any(|line| line.starts_with("Status => Completion") && line.ends_with(": n/a")),
        "a pre-run error must show n/a completion: {dump}"
    );
    assert!(dump.contains("Status => Pre run completion"));
}

#[test]
fn progress_dump_omits_final_line_and_reports_pending_exit_code() {
    let (context, statistics, derived) =
        fixture(job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]));
    let dump = StatisticsDump::from_kmc_progress(
        &progress(),
        &context,
        &statistics,
        &derived,
        OutputPaths::default(),
    )
    .format();
    assert!(
        dump.lines()
            .any(|line| line.starts_with("ERR_CODE =>") && line.ends_with(": pending"))
    );
    assert!(
        dump.lines()
            .any(|line| line.starts_with("ABORT_REASON =>") && line.ends_with(": running"))
    );
    assert!(!dump.contains("Final => Summary"));
}

#[test]
fn zero_field_kmc_dump_contains_no_nan_or_inf() {
    let mut job_value = job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]);
    job_value.settings.electric_field_vm = 0.0;
    let (context, statistics, derived) = fixture(job_value);
    let dump = StatisticsDump::from_kmc_final(
        &summary(),
        &context,
        &statistics,
        &derived,
        OutputPaths::default(),
        0,
    )
    .format();
    assert!(!dump.contains("NaN"));
    assert!(!dump.to_ascii_lowercase().contains("nan"));
    assert!(!dump.contains("inf"));
    assert!(dump.contains("Diffusion => D_Tracer (R^3)"));
    assert!(
        dump.lines().any(|line| line.starts_with("Particle => 2 ")
            && line.contains("Mobility => Field direction"))
    );
}

#[test]
fn retained_lines_keep_value_tokens_and_canonical_order() {
    let (context, statistics, derived) =
        fixture(job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]));
    let dump = StatisticsDump::from_kmc_progress(
        &progress(),
        &context,
        &statistics,
        &derived,
        OutputPaths::default(),
    )
    .format();
    let cycle = dump
        .find("Rate => Cycle                      :")
        .expect("cycle rate");
    let mcs = dump
        .find("Rate => Mcs                        :")
        .expect("mcs rate");
    assert!(cycle < mcs);
    let simulated = dump
        .lines()
        .find(|line| line.starts_with("Time => Simulated"))
        .expect("simulated line");
    assert!(simulated.ends_with(": +1.000000000000e+000"));
    assert!(!simulated.contains('['));
    let lattice = dump
        .lines()
        .find(|line| line.starts_with("Energy => Lattice"))
        .expect("energy line");
    assert!(!lattice.contains('['));
}
