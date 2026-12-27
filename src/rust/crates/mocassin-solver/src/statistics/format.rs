// SPDX-License-Identifier: MIT

//! The shared human `<STATISTICS_DUMP>` formatter for KMC and MMC.

use crate::context::SimulationContext;
use crate::kmc::{KmcError, KmcPhase, KmcProgress, KmcSummary, StatisticsCollector};
use crate::mmc::{MmcError, MmcProgress, MmcStatistics, MmcSummary};
use mocassin_types::SolverJobFlags;

use super::derive::{DerivedStatistics, derive_statistics};

const BEGIN: &str = "<STATISTICS_DUMP>\n";
const END: &str = "<END_STATISTICS_DUMP>\n";

/// The relative state file names shown in the dump.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct OutputPaths<'a> {
    /// The main-run state file name, or `None` when no main state was recorded.
    pub run: Option<&'a str>,
    /// The pre-run state file name, or `None` when no pre-run state was recorded.
    pub prerun: Option<&'a str>,
}

/// A borrowed/owned view of one statistics dump block.
pub struct StatisticsDump<'a> {
    context: &'a SimulationContext,
    derived: Option<DerivedStatistics>,
    lines: Vec<(&'static str, String)>,
    final_line: Option<String>,
}

impl<'a> StatisticsDump<'a> {
    /// Builds a KMC progress dump view.
    #[must_use]
    pub fn from_kmc_progress(
        progress: &KmcProgress,
        context: &'a SimulationContext,
        _statistics: &StatisticsCollector,
        derived: &DerivedStatistics,
        paths: OutputPaths<'a>,
    ) -> Self {
        let (completion, pre_run) = match progress.phase {
            KmcPhase::Prerun => ("n/a".to_owned(), status_pair(progress.mcs, progress.goal)),
            KmcPhase::Main => (status_pair(progress.mcs, progress.goal), "n/a".to_owned()),
        };
        let abort_reason = match progress.phase {
            KmcPhase::Prerun => "prerun",
            KmcPhase::Main => "running",
        };
        let lines = vec![
            ("Status => Completion", completion),
            ("Status => Pre run completion", pre_run),
            ("Cycles => Total", progress.cycles.to_string()),
            ("Cycles => Success", progress.mcs.to_string()),
            ("Time => Program running", duration(progress.elapsed_s)),
            (
                "Time => Completion ETA",
                progress.eta_s.map_or_else(|| "n/a".to_owned(), duration),
            ),
            ("Time => Simulated", number(progress.simulated_time_s)),
            ("Time => Per cycle", per_cycle(progress.cycle_rate)),
            ("Rate => Cycle", number(progress.cycle_rate)),
            ("Rate => Mcs", number(progress.mcs_rate)),
            ("Rate => Acceptance", "n/a".to_owned()),
            ("Energy => Lattice", number(context.lattice_energy_ev)),
            ("Energy => Mean lattice", "n/a".to_owned()),
            ("Energy => Samples", "n/a".to_owned()),
            ("Probability => Norm. Factor", number(progress.k_norm)),
            ("Probability => Raw Max", number(progress.raw_max)),
            ("Abort => Reason", abort_reason.to_owned()),
            ("Abort => Exit code", "n/a".to_owned()),
            ("Warnings => Break guards", "n/a".to_owned()),
            ("ERR_CODE =>", "pending".to_owned()),
            ("ABORT_REASON =>", abort_reason.to_owned()),
            ("STATE_RUN =>", paths.run.unwrap_or("null").to_owned()),
            ("STATE_PRERUN =>", paths.prerun.unwrap_or("null").to_owned()),
        ];
        Self {
            context,
            derived: Some(derived.clone()),
            lines,
            final_line: None,
        }
    }

    /// Builds a KMC final dump view from a run summary.
    #[must_use]
    pub fn from_kmc_final(
        summary: &KmcSummary,
        context: &'a SimulationContext,
        _statistics: &StatisticsCollector,
        derived: &DerivedStatistics,
        paths: OutputPaths<'a>,
        exit_code: i32,
    ) -> Self {
        let completion = status_pair(summary.mcs, summary.goals.total);
        let pre_run = if summary.goals.pre_run == 0 {
            "n/a".to_owned()
        } else if summary.phase == KmcPhase::Prerun {
            status_pair(summary.mcs, summary.goals.pre_run)
        } else {
            status_pair(summary.goals.pre_run, summary.goals.pre_run)
        };
        let reason = summary.abort.reason();
        let lines = vec![
            ("Status => Completion", completion),
            ("Status => Pre run completion", pre_run),
            ("Cycles => Total", summary.cycles.to_string()),
            ("Cycles => Success", summary.mcs.to_string()),
            ("Time => Program running", duration(summary.wall_time_s)),
            ("Time => Completion ETA", "n/a".to_owned()),
            ("Time => Simulated", number(summary.simulated_time_s)),
            ("Time => Per cycle", per_cycle(summary.cycle_rate)),
            ("Rate => Cycle", number(summary.cycle_rate)),
            ("Rate => Mcs", number(summary.mcs_rate)),
            ("Rate => Acceptance", "n/a".to_owned()),
            ("Energy => Lattice", number(context.lattice_energy_ev)),
            ("Energy => Mean lattice", "n/a".to_owned()),
            ("Energy => Samples", "n/a".to_owned()),
            ("Probability => Norm. Factor", number(summary.k_norm)),
            ("Probability => Raw Max", number(summary.raw_max)),
            ("Abort => Reason", reason.to_owned()),
            ("Abort => Exit code", exit_code.to_string()),
            ("Warnings => Break guards", "n/a".to_owned()),
            ("ERR_CODE =>", exit_code.to_string()),
            ("ABORT_REASON =>", reason.to_owned()),
            ("STATE_RUN =>", paths.run.unwrap_or("null").to_owned()),
            ("STATE_PRERUN =>", paths.prerun.unwrap_or("null").to_owned()),
        ];
        Self {
            context,
            derived: Some(derived.clone()),
            lines,
            final_line: Some(final_line_value(
                exit_code,
                context.state_flags,
                reason,
                Some(summary.wall_time_s),
                Some(summary.simulated_time_s),
                paths,
            )),
        }
    }

    /// Builds a post-construction KMC error dump view.
    #[must_use]
    pub fn from_kmc_error(
        error: &KmcError,
        context: &'a SimulationContext,
        statistics: &StatisticsCollector,
        wall_time_s: f64,
        paths: OutputPaths<'a>,
    ) -> Self {
        let use_prerun = context
            .job
            .settings
            .flags
            .contains(SolverJobFlags::USE_PRERUN)
            && context.job.settings.pre_run_mcsp > 0;
        let in_prerun = use_prerun && context.counters.mcs < context.goals.prerun;
        let goal = if in_prerun {
            context.goals.prerun
        } else if use_prerun {
            context.goals.total
        } else {
            round_up_100(context.goals.main)
        };
        let completion = if in_prerun {
            "n/a".to_owned()
        } else {
            status_pair(context.counters.mcs, goal)
        };
        let pre_run = if use_prerun && context.goals.prerun > 0 {
            if in_prerun {
                status_pair(context.counters.mcs, context.goals.prerun)
            } else {
                status_pair(context.goals.prerun, context.goals.prerun)
            }
        } else {
            "n/a".to_owned()
        };
        let exit_code = i32::from(error.exit_code().code());
        let derived = derive_statistics(context, statistics);
        let lines = vec![
            ("Status => Completion", completion),
            ("Status => Pre run completion", pre_run),
            ("Cycles => Total", context.counters.cycles.to_string()),
            ("Cycles => Success", context.counters.mcs.to_string()),
            ("Time => Program running", duration(wall_time_s)),
            ("Time => Completion ETA", "n/a".to_owned()),
            ("Time => Simulated", number(context.time_s)),
            ("Time => Per cycle", "n/a".to_owned()),
            ("Rate => Cycle", "n/a".to_owned()),
            ("Rate => Mcs", "n/a".to_owned()),
            ("Rate => Acceptance", "n/a".to_owned()),
            ("Energy => Lattice", number(context.lattice_energy_ev)),
            ("Energy => Mean lattice", "n/a".to_owned()),
            ("Energy => Samples", "n/a".to_owned()),
            (
                "Probability => Norm. Factor",
                number(context.normalization.k_norm),
            ),
            (
                "Probability => Raw Max",
                number(context.normalization.raw_max),
            ),
            ("Abort => Reason", "error".to_owned()),
            ("Abort => Exit code", exit_code.to_string()),
            ("Warnings => Break guards", "n/a".to_owned()),
            ("ERR_CODE =>", exit_code.to_string()),
            ("ABORT_REASON =>", "error".to_owned()),
            ("STATE_RUN =>", paths.run.unwrap_or("null").to_owned()),
            ("STATE_PRERUN =>", paths.prerun.unwrap_or("null").to_owned()),
        ];
        Self {
            context,
            derived: Some(derived),
            lines,
            final_line: Some(final_line_value(
                exit_code,
                context.state_flags,
                "error",
                Some(wall_time_s),
                Some(context.time_s),
                paths,
            )),
        }
    }

    /// Builds an MMC final dump view with the library default null state paths.
    #[must_use]
    pub fn from_mmc(
        summary: &MmcSummary,
        statistics: &MmcStatistics,
        context: &'a SimulationContext,
    ) -> Self {
        Self::from_mmc_with_paths(summary, statistics, context, OutputPaths::default())
    }

    /// Builds an MMC final dump view with recorded state paths.
    #[must_use]
    pub fn from_mmc_with_paths(
        summary: &MmcSummary,
        _statistics: &MmcStatistics,
        context: &'a SimulationContext,
        paths: OutputPaths<'a>,
    ) -> Self {
        let completion_percent = if summary.target_mcs == 0 {
            0.0
        } else {
            100.0 * summary.mcs as f64 / summary.target_mcs as f64
        };
        let acceptance_percent = 100.0 * summary.acceptance_rate;
        let eta = if summary.mcs_rate > 0.0 {
            duration(summary.target_mcs.saturating_sub(summary.mcs) as f64 / summary.mcs_rate)
        } else {
            "n/a".to_owned()
        };
        let reason = summary.abort.reason();
        let exit_code = i32::from(summary.exit_code().code());
        let lines = vec![
            (
                "Status => Completion",
                format!(
                    "{} / {} ({})",
                    summary.mcs,
                    summary.target_mcs,
                    percent_scientific(completion_percent)
                ),
            ),
            ("Status => Pre run completion", "n/a".to_owned()),
            ("Cycles => Total", summary.cycles.to_string()),
            ("Cycles => Success", summary.mcs.to_string()),
            ("Time => Program running", duration(summary.wall_time_s)),
            ("Time => Completion ETA", eta),
            ("Time => Simulated", "n/a".to_owned()),
            ("Time => Per cycle", "n/a".to_owned()),
            ("Rate => Cycle", number(summary.cycle_rate)),
            ("Rate => Mcs", number(summary.mcs_rate)),
            ("Rate => Acceptance", percent_scientific(acceptance_percent)),
            ("Energy => Lattice", number(summary.lattice_energy_ev)),
            (
                "Energy => Mean lattice",
                number(summary.mean_lattice_energy_ev),
            ),
            ("Energy => Samples", summary.energy_sample_count.to_string()),
            ("Probability => Norm. Factor", "n/a".to_owned()),
            ("Probability => Raw Max", "n/a".to_owned()),
            ("Abort => Reason", reason.to_owned()),
            ("Abort => Exit code", exit_code.to_string()),
            (
                "Warnings => Break guards",
                summary.break_warnings.to_string(),
            ),
            ("ERR_CODE =>", exit_code.to_string()),
            ("ABORT_REASON =>", reason.to_owned()),
            ("STATE_RUN =>", paths.run.unwrap_or("null").to_owned()),
            ("STATE_PRERUN =>", paths.prerun.unwrap_or("null").to_owned()),
        ];
        Self {
            context,
            derived: None,
            lines,
            final_line: Some(final_line_value(
                exit_code,
                context.state_flags,
                reason,
                Some(summary.wall_time_s),
                None,
                paths,
            )),
        }
    }

    /// Builds an MMC progress dump view.
    #[must_use]
    pub fn from_mmc_progress(
        progress: &MmcProgress,
        _statistics: &MmcStatistics,
        context: &'a SimulationContext,
        paths: OutputPaths<'a>,
    ) -> Self {
        let completion_percent = if progress.target_mcs == 0 {
            0.0
        } else {
            100.0 * progress.mcs as f64 / progress.target_mcs as f64
        };
        let acceptance_percent = 100.0 * progress.acceptance_rate;
        let eta = progress.eta_s.map_or_else(|| "n/a".to_owned(), duration);
        let reason = if progress.equilibrium_reached {
            "equilibrium"
        } else {
            "running"
        };
        let lines = vec![
            (
                "Status => Completion",
                format!(
                    "{} / {} ({})",
                    progress.mcs,
                    progress.target_mcs,
                    percent_scientific(completion_percent)
                ),
            ),
            ("Status => Pre run completion", "n/a".to_owned()),
            ("Cycles => Total", progress.cycles.to_string()),
            ("Cycles => Success", progress.mcs.to_string()),
            ("Time => Program running", duration(progress.elapsed_s)),
            ("Time => Completion ETA", eta),
            ("Time => Simulated", "n/a".to_owned()),
            ("Time => Per cycle", "n/a".to_owned()),
            ("Rate => Cycle", number(progress.cycle_rate)),
            ("Rate => Mcs", number(progress.mcs_rate)),
            ("Rate => Acceptance", percent_scientific(acceptance_percent)),
            ("Energy => Lattice", number(progress.lattice_energy_ev)),
            (
                "Energy => Mean lattice",
                number(progress.mean_lattice_energy_ev),
            ),
            ("Energy => Samples", "n/a".to_owned()),
            ("Probability => Norm. Factor", "n/a".to_owned()),
            ("Probability => Raw Max", "n/a".to_owned()),
            ("Abort => Reason", reason.to_owned()),
            ("Abort => Exit code", "n/a".to_owned()),
            ("Warnings => Break guards", "n/a".to_owned()),
            ("ERR_CODE =>", "pending".to_owned()),
            ("ABORT_REASON =>", reason.to_owned()),
            ("STATE_RUN =>", paths.run.unwrap_or("null").to_owned()),
            ("STATE_PRERUN =>", paths.prerun.unwrap_or("null").to_owned()),
        ];
        Self {
            context,
            derived: None,
            lines,
            final_line: None,
        }
    }

    /// Builds an MMC post-construction error dump view.
    #[must_use]
    pub fn from_mmc_error(
        error: &MmcError,
        context: &'a SimulationContext,
        statistics: &MmcStatistics,
        wall_time_s: f64,
        paths: OutputPaths<'a>,
    ) -> Self {
        let exit_code = i32::from(error.exit_code().code());
        let completion = "n/a".to_owned();
        let lines = vec![
            ("Status => Completion", completion),
            ("Status => Pre run completion", "n/a".to_owned()),
            ("Cycles => Total", context.counters.cycles.to_string()),
            ("Cycles => Success", context.counters.mcs.to_string()),
            ("Time => Program running", duration(wall_time_s)),
            ("Time => Completion ETA", "n/a".to_owned()),
            ("Time => Simulated", "n/a".to_owned()),
            ("Time => Per cycle", "n/a".to_owned()),
            ("Rate => Cycle", "n/a".to_owned()),
            ("Rate => Mcs", "n/a".to_owned()),
            ("Rate => Acceptance", "n/a".to_owned()),
            ("Energy => Lattice", number(context.lattice_energy_ev)),
            (
                "Energy => Mean lattice",
                statistics
                    .mean_lattice_energy_ev()
                    .map_or_else(|| "n/a".to_owned(), number),
            ),
            ("Energy => Samples", "n/a".to_owned()),
            ("Probability => Norm. Factor", "n/a".to_owned()),
            ("Probability => Raw Max", "n/a".to_owned()),
            ("Abort => Reason", "error".to_owned()),
            ("Abort => Exit code", exit_code.to_string()),
            ("Warnings => Break guards", "n/a".to_owned()),
            ("ERR_CODE =>", exit_code.to_string()),
            ("ABORT_REASON =>", "error".to_owned()),
            ("STATE_RUN =>", paths.run.unwrap_or("null").to_owned()),
            ("STATE_PRERUN =>", paths.prerun.unwrap_or("null").to_owned()),
        ];
        Self {
            context,
            derived: None,
            lines,
            final_line: Some(final_line_value(
                exit_code,
                context.state_flags,
                "error",
                Some(wall_time_s),
                None,
                paths,
            )),
        }
    }

    /// Renders the complete `<STATISTICS_DUMP>` block.
    #[must_use]
    pub fn format(&self) -> String {
        let mut output = String::new();
        output.push_str(BEGIN);
        for (label, value) in &self.lines {
            push_line(&mut output, label, value);
        }
        self.push_total_derived_lines(&mut output);
        self.push_particle_blocks(&mut output);
        if let Some(final_line) = &self.final_line {
            push_line(&mut output, "Final => Summary", final_line);
        }
        output.push_str(END);
        output
    }

    fn push_total_derived_lines(&self, output: &mut String) {
        let total = self.derived.as_ref().map(|derived| &derived.total);
        let count = total.map(|value| value.tracked_count.to_string());
        push_line(
            output,
            "Movement => Total Tracked count",
            count.as_deref().unwrap_or("n/a"),
        );
        push_line(
            output,
            "Movement => Total Ensemble R",
            vector_value(total.and_then(|value| value.ensemble_displacement_m), "m").as_str(),
        );
        push_line(
            output,
            "Movement => Total Ensemble R2",
            vector_value(
                total.and_then(|value| value.ensemble_squared_displacement_m2),
                "m^2",
            )
            .as_str(),
        );
        push_line(
            output,
            "Movement => Total Mean <R>",
            vector_value(total.and_then(|value| value.mean_displacement_m), "m").as_str(),
        );
        push_line(
            output,
            "Movement => Total Mean <R2>",
            vector_value(
                total.and_then(|value| value.mean_squared_displacement_m2),
                "m^2",
            )
            .as_str(),
        );
        push_line(
            output,
            "Diffusion => Total D_Tracer (x,y,z)",
            vector_value(
                total.and_then(|value| value.diffusion_axis_m2_s),
                "m^2 s^-1",
            )
            .as_str(),
        );
        push_line(
            output,
            "Diffusion => Total D_Tracer (R^3)",
            scalar_value(
                total.and_then(|value| value.tracer_diffusion_m2_s),
                "m^2 s^-1",
            )
            .as_str(),
        );
        push_line(
            output,
            "Mobility => Total Field direction",
            scalar_value(
                total.and_then(|value| value.field_mobility_m2_vs),
                "m^2 V^-1 s^-1",
            )
            .as_str(),
        );
        push_line(
            output,
            "Conductivity => Total Field direction",
            scalar_value(total.and_then(|value| value.conductivity_s_m), "S m^-1").as_str(),
        );
        push_line(
            output,
            "Diffusion => Total D_Sigma (R^3)",
            scalar_value(
                total.and_then(|value| value.nernst_einstein_m2_s),
                "m^2 s^-1",
            )
            .as_str(),
        );
        push_line(
            output,
            "Haven => Total Ratio",
            scalar_value(total.and_then(|value| value.haven_ratio), "1").as_str(),
        );
        push_line(
            output,
            "Migration => Total Average rate",
            scalar_value(total.and_then(|value| value.migration_rate_hz), "Hz").as_str(),
        );
    }

    fn push_particle_blocks(&self, output: &mut String) {
        for (index, counters) in self.context.counters.per_particle.iter().enumerate() {
            let symbol = self
                .context
                .job
                .model
                .particle
                .symbols
                .get(index)
                .map_or("?", String::as_str);
            let charge = self
                .context
                .job
                .model
                .particle
                .charges
                .get(index)
                .copied()
                .unwrap_or(0.0);
            output.push_str(&format!(
                "Particle => {index} {symbol} (charge {charge}) : skip {} success {} rejected {} blocked {} startUnstable {} endUnstable {}\n",
                counters.skip,
                counters.success,
                counters.rejected,
                counters.blocked,
                counters.start_unstable,
                counters.end_unstable
            ));
            let species = self
                .derived
                .as_ref()
                .and_then(|derived| derived.species.get(index));
            let ensemble = (index != 0)
                .then_some(species)
                .flatten()
                .map(|species| &species.ensemble);
            let prefix = format!("Particle => {index} ");
            let tracked_count = ensemble.map(|value| value.tracked_count.to_string());
            push_line(
                output,
                &format!("{prefix}Tracked count"),
                if index == 0 {
                    "n/a"
                } else {
                    tracked_count.as_deref().unwrap_or("n/a")
                },
            );
            let density = species.and_then(|species| species.density_m3);
            push_line(
                output,
                &format!("{prefix}Particle density"),
                if index == 0 {
                    "n/a".to_owned()
                } else {
                    scalar_value(density, "m^-3")
                }
                .as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Movement => Ensemble R"),
                vector_value(
                    ensemble.and_then(|value| value.ensemble_displacement_m),
                    "m",
                )
                .as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Movement => Ensemble R2"),
                vector_value(
                    ensemble.and_then(|value| value.ensemble_squared_displacement_m2),
                    "m^2",
                )
                .as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Movement => Mean <R>"),
                vector_value(ensemble.and_then(|value| value.mean_displacement_m), "m").as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Movement => Mean <R2>"),
                vector_value(
                    ensemble.and_then(|value| value.mean_squared_displacement_m2),
                    "m^2",
                )
                .as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Diffusion => D_Tracer (x,y,z)"),
                vector_value(
                    ensemble.and_then(|value| value.diffusion_axis_m2_s),
                    "m^2 s^-1",
                )
                .as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Diffusion => D_Tracer (R^3)"),
                scalar_value(
                    ensemble.and_then(|value| value.tracer_diffusion_m2_s),
                    "m^2 s^-1",
                )
                .as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Mobility => Field direction"),
                scalar_value(
                    ensemble.and_then(|value| value.field_mobility_m2_vs),
                    "m^2 V^-1 s^-1",
                )
                .as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Conductivity => Field direction"),
                scalar_value(ensemble.and_then(|value| value.conductivity_s_m), "S m^-1").as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Diffusion => D_Sigma (R^3)"),
                scalar_value(
                    ensemble.and_then(|value| value.nernst_einstein_m2_s),
                    "m^2 s^-1",
                )
                .as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Haven => Ratio"),
                scalar_value(ensemble.and_then(|value| value.haven_ratio), "1").as_str(),
            );
            push_line(
                output,
                &format!("{prefix}Migration => Average rate"),
                scalar_value(ensemble.and_then(|value| value.migration_rate_hz), "Hz").as_str(),
            );
        }
    }
}

fn push_line(output: &mut String, label: &str, value: &str) {
    use std::fmt::Write as _;
    let _ = writeln!(output, "{label:<35}: {value}");
}

fn final_line_value(
    exit_code: i32,
    state_flags: u64,
    abort_reason: &str,
    wall_time_s: Option<f64>,
    simulated_time_s: Option<f64>,
    paths: OutputPaths<'_>,
) -> String {
    let wall = wall_time_s.map_or_else(|| "n/a".to_owned(), number);
    let simulated = simulated_time_s.map_or_else(|| "n/a".to_owned(), number);
    format!(
        "ERR_CODE={exit_code} STATE_FLAGS={state_flags} ABORT_REASON={abort_reason} WALL_TIME_S={wall} SIMULATED_TIME_S={simulated} STATE_RUN={} STATE_PRERUN={}",
        paths.run.unwrap_or("null"),
        paths.prerun.unwrap_or("null")
    )
}

fn status_pair(mcs: u64, goal: u64) -> String {
    format!("{mcs} / {goal} ({})", percent(mcs, goal))
}

fn percent(mcs: u64, goal: u64) -> String {
    if goal == 0 {
        "n/a".to_owned()
    } else {
        let value = mcs as f64 * 100.0 / goal as f64;
        if value.is_finite() {
            percent_scientific(value)
        } else {
            "n/a".to_owned()
        }
    }
}

fn per_cycle(cycle_rate: f64) -> String {
    if cycle_rate.is_finite() && cycle_rate > 0.0 {
        number(1.0 / cycle_rate)
    } else {
        "n/a".to_owned()
    }
}

fn number(value: f64) -> String {
    if value.is_finite() {
        scientific(value)
    } else {
        "n/a".to_owned()
    }
}

fn scalar_value(value: Option<f64>, unit: &str) -> String {
    match value.filter(|value| value.is_finite()) {
        Some(value) => format!("{} [{unit}]", scientific(value)),
        None => "n/a".to_owned(),
    }
}

fn vector_value(value: Option<[f64; 3]>, unit: &str) -> String {
    match value.filter(|value| value.iter().all(|component| component.is_finite())) {
        Some(value) => format!(
            "{} {} {} [{unit}]",
            scientific(value[0]),
            scientific(value[1]),
            scientific(value[2])
        ),
        None => "n/a".to_owned(),
    }
}

/// Formats a finite value with 12 fractional digits and a three-digit signed exponent.
#[must_use]
pub fn scientific(value: f64) -> String {
    let value = if value == 0.0 { 0.0 } else { value };
    pad_exponent(&format!("{value:+.12e}"))
}

/// Formats a percentage with three fractional digits and a three-digit signed exponent.
///
/// Non-finite values render as `n/a`, and negative zero is normalized to positive zero.
#[must_use]
pub fn percent_scientific(percent: f64) -> String {
    if !percent.is_finite() {
        return "n/a".to_owned();
    }
    let percent = if percent == 0.0 { 0.0 } else { percent };
    format!("{}%", pad_exponent(&format!("{percent:+.3e}")))
}

fn pad_exponent(value: &str) -> String {
    let Some(index) = value.find('e') else {
        return value.to_owned();
    };
    let exponent = &value[index + 1..];
    let (sign, digits) = if let Some(rest) = exponent.strip_prefix('-') {
        ('-', rest)
    } else if let Some(rest) = exponent.strip_prefix('+') {
        ('+', rest)
    } else {
        ('+', exponent)
    };
    format!("{}e{sign}{digits:0>3}", &value[..index])
}

fn duration(seconds: f64) -> String {
    if !seconds.is_finite() || seconds < 0.0 {
        return "n/a".to_owned();
    }
    let total = seconds as u64;
    let days = total / 86_400;
    let hours = (total % 86_400) / 3_600;
    let minutes = (total % 3_600) / 60;
    let seconds = total % 60;
    format!("P{days:02}DT{hours:02}H{minutes:02}M{seconds:02}S")
}

fn round_up_100(value: u64) -> u64 {
    value
        .checked_add(99)
        .and_then(|value| value.checked_div(100))
        .and_then(|value| value.checked_mul(100))
        .unwrap_or(value)
}
