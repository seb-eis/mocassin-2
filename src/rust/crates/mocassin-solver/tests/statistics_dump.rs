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
use support::statistics::{StatisticsFixture, counters, derive_with_context, job};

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

fn carrier_fixture() -> (SimulationContext, DerivedStatistics) {
    derive_with_context(StatisticsFixture {
        job: job(
            [2, 0, 1, 2, 0, 3],
            [2, 1, 1],
            [0.0, -2.0, 2.0, 0.0],
            [false; 4],
        ),
        time_s: 2.0,
        counters: counters(&[0, 2, 4, 1]),
        mobile: vec![
            [1.0, 0.0, 0.0],
            [1.0, 0.0, 0.0],
            [2.0, 0.0, 0.0],
            [0.0, 0.0, 1.0],
        ],
        global: None,
        static_: None,
        mobile_positions: None,
    })
}

fn line_value<'a>(dump: &'a str, label: &str) -> &'a str {
    dump.lines()
        .find_map(|line| {
            let (line_label, value) = line.split_once(": ")?;
            (line_label.trim_end() == label).then_some(value)
        })
        .unwrap_or_else(|| panic!("missing statistics line {label:?} in:\n{dump}"))
}

fn line_position(dump: &str, label: &str) -> usize {
    dump.lines()
        .position(|line| {
            line.split_once(": ")
                .is_some_and(|(line_label, _)| line_label.trim_end() == label)
        })
        .unwrap_or_else(|| panic!("missing statistics line {label:?} in:\n{dump}"))
}

fn line_text<'a>(dump: &'a str, label: &str) -> &'a str {
    dump.lines()
        .find(|line| {
            line.split_once(": ")
                .is_some_and(|(line_label, _)| line_label.trim_end() == label)
        })
        .unwrap_or_else(|| panic!("missing statistics line {label:?} in:\n{dump}"))
}

fn assert_numeric_unit(label: &str, value: &str, unit: Option<&str>) {
    assert_ne!(value, "n/a", "{label}");
    match unit {
        Some(unit) => assert!(
            value.ends_with(&format!("[{unit}]")),
            "{label}: expected [{unit}], got {value}"
        ),
        None => assert!(
            value.chars().all(|character| character.is_ascii_digit()),
            "{label}: expected integer, got {value}"
        ),
    }
}

#[test]
fn kmc_dump_contains_extended_lines_units_and_per_particle_blocks() {
    let (context, derived) = carrier_fixture();
    let statistics = StatisticsCollector::new(&context, false, 5.0, 256 * 1024 * 1024)
        .expect("statistics collector");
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
    assert!(!dump.contains("NaN"));
    assert!(!dump.to_ascii_lowercase().contains("nan"));
    assert!(!dump.contains("inf"));

    let total_expectations = [
        ("Movement => Total Tracked count", None),
        ("Movement => Total Ensemble R", Some("m")),
        ("Movement => Total Ensemble R2", Some("m^2")),
        ("Movement => Total Mean <R>", Some("m")),
        ("Movement => Total Mean <R2>", Some("m^2")),
        ("Diffusion => Total D_Tracer (x,y,z)", Some("m^2 s^-1")),
        ("Diffusion => Total D_Tracer (R^3)", Some("m^2 s^-1")),
        ("Mobility => Total Field direction", Some("m^2 V^-1 s^-1")),
        ("Conductivity => Total Field direction", Some("S m^-1")),
        ("Diffusion => Total D_Sigma (R^3)", Some("m^2 s^-1")),
        ("Haven => Total Ratio", Some("1")),
        ("Migration => Total Average rate", Some("Hz")),
    ];
    let mut previous = line_position(&dump, "STATE_PRERUN =>");
    for (label, unit) in total_expectations {
        let position = line_position(&dump, label);
        assert!(position > previous, "total line {label} out of order");
        previous = position;
        let value = line_value(&dump, label);
        if label == "Movement => Total Tracked count" {
            assert_eq!(value, "3", "{label}");
        } else {
            assert_numeric_unit(label, value, unit);
        }
    }

    let detail_expectations = [
        ("Tracked count", None),
        ("Particle density", Some("m^-3")),
        ("Movement => Ensemble R", Some("m")),
        ("Movement => Ensemble R2", Some("m^2")),
        ("Movement => Mean <R>", Some("m")),
        ("Movement => Mean <R2>", Some("m^2")),
        ("Diffusion => D_Tracer (x,y,z)", Some("m^2 s^-1")),
        ("Diffusion => D_Tracer (R^3)", Some("m^2 s^-1")),
        ("Mobility => Field direction", Some("m^2 V^-1 s^-1")),
        ("Conductivity => Field direction", Some("S m^-1")),
        ("Diffusion => D_Sigma (R^3)", Some("m^2 s^-1")),
        ("Haven => Ratio", Some("1")),
        ("Migration => Average rate", Some("Hz")),
    ];
    let headers = [
        (
            "Particle => 0 void (charge 0)",
            "Particle => 0 void (charge 0) : skip 0 success 0 rejected 0 blocked 0 startUnstable 0 endUnstable 0",
        ),
        (
            "Particle => 1 O2- (charge -2)",
            "Particle => 1 O2- (charge -2) : skip 0 success 2 rejected 0 blocked 0 startUnstable 0 endUnstable 0",
        ),
        (
            "Particle => 2 Li+ (charge 2)",
            "Particle => 2 Li+ (charge 2) : skip 0 success 4 rejected 0 blocked 0 startUnstable 0 endUnstable 0",
        ),
        (
            "Particle => 3 Neutral (charge 0)",
            "Particle => 3 Neutral (charge 0) : skip 0 success 1 rejected 0 blocked 0 startUnstable 0 endUnstable 0",
        ),
    ];
    let charge_transport = [
        "Mobility => Field direction",
        "Conductivity => Field direction",
        "Diffusion => D_Sigma (R^3)",
        "Haven => Ratio",
    ];
    for (id, (header_label, expected_header)) in headers.into_iter().enumerate() {
        let header_position = line_position(&dump, header_label);
        assert!(
            header_position > previous,
            "particle {id} block out of order"
        );
        assert_eq!(line_text(&dump, header_label), expected_header);
        previous = header_position;
        for (suffix, unit) in detail_expectations {
            let label = format!("Particle => {id} {suffix}");
            let position = line_position(&dump, &label);
            assert!(position > previous, "detail line {label} out of order");
            previous = position;
            let value = line_value(&dump, &label);
            match id {
                0 => assert_eq!(value, "n/a", "void detail {label} must be n/a"),
                1 | 2 => assert_numeric_unit(&label, value, unit),
                3 if charge_transport.contains(&suffix) => {
                    assert_eq!(value, "n/a", "neutral detail {label} must be n/a");
                }
                3 => assert_numeric_unit(&label, value, unit),
                _ => unreachable!("known particle ids"),
            }
        }
    }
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
    assert_eq!(percent_scientific(-0.0), "+0.000e+000%");
    assert_eq!(percent_scientific(f64::NAN), "n/a");
    assert_eq!(percent_scientific(f64::INFINITY), "n/a");
    assert_eq!(percent_scientific(f64::NEG_INFINITY), "n/a");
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

    let (mut limit_context, limit_statistics, limit_derived) =
        fixture(job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]));
    limit_context.state_flags = 7;
    let mut limit_summary = summary();
    limit_summary.abort = KmcAbort::TimeLimit;
    limit_summary.wall_time_s = 34.5;
    limit_summary.simulated_time_s = 2.5;
    let limit_dump = StatisticsDump::from_kmc_final(
        &limit_summary,
        &limit_context,
        &limit_statistics,
        &limit_derived,
        OutputPaths {
            run: None,
            prerun: Some("0001-prerun.mcs"),
        },
        i32::from(limit_summary.exit_code().code()),
    )
    .format();
    let limit_final = limit_dump
        .lines()
        .find(|line| line.starts_with("Final => Summary"))
        .expect("limit final summary line");
    assert!(limit_final.contains("ERR_CODE=14"), "{limit_final}");
    assert!(limit_final.contains("STATE_FLAGS=7"), "{limit_final}");
    assert!(
        limit_final.contains("ABORT_REASON=timeLimit"),
        "{limit_final}"
    );
    assert!(
        limit_final.contains("WALL_TIME_S=+3.450000000000e+001"),
        "{limit_final}"
    );
    assert!(
        limit_final.contains("SIMULATED_TIME_S=+2.500000000000e+000"),
        "{limit_final}"
    );
    assert!(limit_final.contains("STATE_RUN=null"), "{limit_final}");
    assert!(
        limit_final.contains("STATE_PRERUN=0001-prerun.mcs"),
        "{limit_final}"
    );
    assert!(!limit_dump.contains("NaN"));
    assert!(!limit_dump.contains("inf"));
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
    assert!(final_line.contains("STATE_RUN=null"), "{final_line}");
    assert!(final_line.contains("STATE_PRERUN=null"), "{final_line}");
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

#[test]
fn mmc_progress_and_error_dumps_use_na_transport_and_actual_state_paths() {
    use mocassin_solver::mmc::{MmcEngine, MmcError, MmcOptions, MmcProgress};
    let mut job = support::mmc::three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    job.settings.target_mcsp = 1;
    job.settings.write_out_count = 0;
    let mut context = initialize(job);
    let stats_owned = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(
                &std::sync::atomic::AtomicBool::new(false),
                &mut support::mmc::NoopMmcProgress,
                &mut support::mmc::RecordingMmcStateSink::default(),
                &support::kmc::ManualClock::default(),
            )
            .expect("run");
        engine.statistics().clone()
    };
    let progress = MmcProgress {
        mcs: 50,
        target_mcs: 100,
        cycles: 60,
        elapsed_s: 12.0,
        mcs_rate: 4.0,
        cycle_rate: 5.0,
        eta_s: Some(12.5),
        acceptance_rate: 0.5,
        lattice_energy_ev: -3.0,
        mean_lattice_energy_ev: -2.5,
        equilibrium_reached: false,
    };
    let paths = OutputPaths {
        run: Some("0001-run.mcs"),
        prerun: None,
    };
    let progress_dump =
        StatisticsDump::from_mmc_progress(&progress, &stats_owned, &context, paths).format();
    assert_eq!(line_value(&progress_dump, "Time => Simulated"), "n/a");
    assert!(line_value(&progress_dump, "Time => Completion ETA").starts_with("P00DT"));
    assert_eq!(
        line_value(&progress_dump, "Rate => Acceptance"),
        "+5.000e+001%"
    );
    assert!(progress_dump.contains("Movement => Total Tracked count"));
    assert!(progress_dump.contains("Particle => 0"));
    assert_eq!(line_value(&progress_dump, "STATE_RUN =>"), "0001-run.mcs");
    assert_eq!(line_value(&progress_dump, "STATE_PRERUN =>"), "null");
    assert_eq!(line_value(&progress_dump, "ERR_CODE =>"), "pending");
    assert!(!progress_dump.contains("Final => Summary"));

    let error = MmcError::Invariant { what: "probe" };
    let error_dump =
        StatisticsDump::from_mmc_error(&error, &context, &stats_owned, 1.5, paths).format();
    assert_eq!(line_value(&error_dump, "Time => Simulated"), "n/a");
    assert_eq!(line_value(&error_dump, "Time => Completion ETA"), "n/a");
    assert_eq!(line_value(&error_dump, "Rate => Mcs"), "n/a");
    assert_eq!(line_value(&error_dump, "Rate => Acceptance"), "n/a");
    assert_eq!(line_value(&error_dump, "Abort => Reason"), "error");
    assert_eq!(line_value(&error_dump, "Abort => Exit code"), "13");
    assert_eq!(line_value(&error_dump, "STATE_RUN =>"), "0001-run.mcs");
    let final_line = error_dump
        .lines()
        .find(|line| line.starts_with("Final => Summary"))
        .expect("final line");
    assert!(final_line.contains("ERR_CODE=13"));
    assert!(final_line.contains("ABORT_REASON=error"));
    assert!(final_line.contains("STATE_RUN=0001-run.mcs"));
}

#[test]
fn mmc_final_dump_keeps_numeric_eta_and_final_summary() {
    use mocassin_solver::mmc::{MmcAbort, MmcEngine, MmcOptions, MmcProgress, MmcSummary};
    let mut job = support::mmc::three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    job.settings.target_mcsp = 1;
    job.settings.write_out_count = 0;
    let mut context = initialize(job);
    let statistics = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(
                &std::sync::atomic::AtomicBool::new(false),
                &mut support::mmc::NoopMmcProgress,
                &mut support::mmc::RecordingMmcStateSink::default(),
                &support::kmc::ManualClock::default(),
            )
            .expect("run");
        engine.statistics().clone()
    };
    let summary = MmcSummary {
        abort: MmcAbort::Completed,
        cycles: 200,
        mcs: 50,
        target_mcs: 100,
        wall_time_s: 12.5,
        mcs_rate: 4.0,
        cycle_rate: 16.0,
        acceptance_rate: 0.25,
        lattice_energy_ev: -3.0,
        mean_lattice_energy_ev: -2.0,
        energy_sample_count: 2,
        break_warnings: 0,
        final_state_written: true,
    };
    let dump = StatisticsDump::from_mmc_with_paths(
        &summary,
        &statistics,
        &context,
        OutputPaths {
            run: Some("0001-run.mcs"),
            prerun: None,
        },
    )
    .format();
    assert_eq!(
        line_value(&dump, "Status => Completion"),
        "50 / 100 (+5.000e+001%)"
    );
    assert_eq!(
        line_value(&dump, "Time => Completion ETA"),
        "P00DT00H00M12S"
    );
    assert_eq!(line_value(&dump, "Time => Simulated"), "n/a");
    assert_eq!(line_value(&dump, "STATE_RUN =>"), "0001-run.mcs");
    let final_line = dump
        .lines()
        .find(|line| line.starts_with("Final => Summary"))
        .expect("final line");
    assert!(final_line.contains("ERR_CODE=0"));
    assert!(final_line.contains("ABORT_REASON=completed"));
    assert!(final_line.contains("STATE_RUN=0001-run.mcs"));
    assert!(final_line.contains("STATE_PRERUN=null"));
    let _ = MmcProgress {
        mcs: 0,
        target_mcs: 0,
        cycles: 0,
        elapsed_s: 0.0,
        mcs_rate: 0.0,
        cycle_rate: 0.0,
        eta_s: None,
        acceptance_rate: 0.0,
        lattice_energy_ev: 0.0,
        mean_lattice_energy_ev: 0.0,
        equilibrium_reached: false,
    };
}

#[test]
fn mmc_progress_statistics_snapshot_matches_final_counters() {
    use mocassin_solver::mmc::{
        MmcEngine, MmcOptions, MmcProgress, MmcProgressSink, MmcStatistics, MmcStatisticsSnapshot,
        MmcSummary,
    };
    struct Capture {
        last: Option<(MmcProgress, MmcStatistics)>,
        finished: Option<MmcSummary>,
        snapshots: usize,
    }
    impl MmcProgressSink for Capture {
        fn on_progress(&mut self, _progress: &MmcProgress) {}
        fn on_statistics(&mut self, snapshot: &MmcStatisticsSnapshot<'_>) {
            self.snapshots += 1;
            self.last = Some((*snapshot.progress, snapshot.statistics.clone()));
        }
        fn on_finish(&mut self, summary: &MmcSummary) {
            self.finished = Some(*summary);
        }
    }
    let mut job = support::mmc::three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    job.settings.target_mcsp = 1;
    job.settings.write_out_count = 0;
    let mut context = initialize(job);
    let mut progress = Capture {
        last: None,
        finished: None,
        snapshots: 0,
    };
    let final_stats = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(
                &std::sync::atomic::AtomicBool::new(false),
                &mut progress,
                &mut support::mmc::RecordingMmcStateSink::default(),
                &support::kmc::ManualClock::default(),
            )
            .expect("run");
        engine.statistics().clone()
    };
    let summary = progress.finished.expect("finish");
    let (last_progress, last_stats) = progress.last.expect("snapshot");
    assert!(progress.snapshots >= 1);
    assert_eq!(last_progress.mcs, summary.mcs);
    assert_eq!(last_progress.cycles, summary.cycles);
    assert_eq!(last_progress.mcs, context.counters.mcs);
    assert_eq!(last_progress.cycles, context.counters.cycles);
    assert_eq!(last_stats.accepted(), final_stats.accepted());
    assert_eq!(last_stats.attempts(), final_stats.attempts());
    assert_eq!(last_stats.rejected(), final_stats.rejected());
    assert_eq!(last_stats.blocked(), final_stats.blocked());
}
