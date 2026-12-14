// SPDX-License-Identifier: MIT

//! The stable 19A human statistics dump.

use std::io::Write;

use mocassin_solver::kmc::{KmcPhase, KmcProgress, KmcSummary};

use crate::logging::SharedWriter;
use crate::solver_json::StatePaths;

const BEGIN: &str = "<STATISTICS_DUMP>\n";
const END: &str = "<END_STATISTICS_DUMP>\n";

/// Writes the human statistics dump to every configured sink.
pub struct StatisticsWriter {
    writer: SharedWriter,
}

impl StatisticsWriter {
    /// Creates a writer over the configured sinks.
    #[must_use]
    pub fn new(writer: SharedWriter) -> Self {
        Self { writer }
    }

    /// Writes one progress dump.
    pub fn write_progress(&mut self, progress: &KmcProgress, state: &StatePaths) {
        let mut out = String::new();
        out.push_str(BEGIN);
        let (completion, pre_run) = match progress.phase {
            KmcPhase::Prerun => (
                "n/a".to_owned(),
                format!(
                    "{} / {} ({})",
                    progress.mcs,
                    progress.goal,
                    percent(progress.mcs, progress.goal)
                ),
            ),
            KmcPhase::Main => (
                format!(
                    "{} / {} ({})",
                    progress.mcs,
                    progress.goal,
                    percent(progress.mcs, progress.goal)
                ),
                "n/a".to_owned(),
            ),
        };
        push_line(&mut out, "Status => Completion", &completion);
        push_line(&mut out, "Status => Pre run completion", &pre_run);
        push_line(&mut out, "Cycles => Total", &progress.cycles.to_string());
        push_line(&mut out, "Cycles => Success", &progress.mcs.to_string());
        push_line(
            &mut out,
            "Time => Program running",
            &duration(progress.elapsed_s),
        );
        push_line(
            &mut out,
            "Time => Completion ETA",
            &progress.eta_s.map_or_else(|| "n/a".to_owned(), duration),
        );
        push_line(
            &mut out,
            "Time => Simulated",
            &number(progress.simulated_time_s),
        );
        push_line(&mut out, "Rate => Mcs", &number(progress.mcs_rate));
        push_line(&mut out, "Rate => Cycle", &number(progress.cycle_rate));
        push_line(
            &mut out,
            "Probability => Norm. Factor",
            &number(progress.k_norm),
        );
        push_line(
            &mut out,
            "Probability => Raw Max",
            &number(progress.raw_max),
        );
        push_line(&mut out, "ERR_CODE =>", "pending");
        push_line(
            &mut out,
            "ABORT_REASON =>",
            match progress.phase {
                KmcPhase::Prerun => "prerun",
                KmcPhase::Main => "running",
            },
        );
        push_line(
            &mut out,
            "STATE_RUN =>",
            state.run.as_deref().unwrap_or("null"),
        );
        push_line(
            &mut out,
            "STATE_PRERUN =>",
            state.prerun.as_deref().unwrap_or("null"),
        );
        out.push_str(END);
        let _ = self.writer.write_all(out.as_bytes());
        let _ = self.writer.flush();
    }

    /// Writes the final dump.
    pub fn write_final(&mut self, summary: &KmcSummary, state: &StatePaths, exit_code: i32) {
        let mut out = String::new();
        out.push_str(BEGIN);
        push_line(
            &mut out,
            "Status => Completion",
            &format!(
                "{} / {} ({})",
                summary.mcs,
                summary.goals.total,
                percent(summary.mcs, summary.goals.total)
            ),
        );
        let pre_run = if summary.goals.pre_run == 0 {
            "n/a".to_owned()
        } else if summary.phase == KmcPhase::Prerun {
            format!(
                "{} / {} ({})",
                summary.mcs,
                summary.goals.pre_run,
                percent(summary.mcs, summary.goals.pre_run)
            )
        } else {
            format!(
                "{} / {} ({})",
                summary.goals.pre_run,
                summary.goals.pre_run,
                percent(summary.goals.pre_run, summary.goals.pre_run)
            )
        };
        push_line(&mut out, "Status => Pre run completion", &pre_run);
        push_line(&mut out, "Cycles => Total", &summary.cycles.to_string());
        push_line(&mut out, "Cycles => Success", &summary.mcs.to_string());
        push_line(
            &mut out,
            "Time => Program running",
            &duration(summary.wall_time_s),
        );
        push_line(&mut out, "Time => Completion ETA", "n/a");
        push_line(
            &mut out,
            "Time => Simulated",
            &number(summary.simulated_time_s),
        );
        push_line(&mut out, "Rate => Mcs", &number(summary.mcs_rate));
        push_line(&mut out, "Rate => Cycle", &number(summary.cycle_rate));
        push_line(
            &mut out,
            "Probability => Norm. Factor",
            &number(summary.k_norm),
        );
        push_line(&mut out, "Probability => Raw Max", &number(summary.raw_max));
        push_line(&mut out, "ERR_CODE =>", &exit_code.to_string());
        push_line(&mut out, "ABORT_REASON =>", summary.abort.reason());
        push_line(
            &mut out,
            "STATE_RUN =>",
            state.run.as_deref().unwrap_or("null"),
        );
        push_line(
            &mut out,
            "STATE_PRERUN =>",
            state.prerun.as_deref().unwrap_or("null"),
        );
        out.push_str(END);
        let _ = self.writer.write_all(out.as_bytes());
        let _ = self.writer.flush();
    }
}

fn push_line(out: &mut String, label: &str, value: &str) {
    use std::fmt::Write as _;
    let _ = writeln!(out, "{label:<35}: {value}");
}

fn percent(mcs: u64, goal: u64) -> String {
    if goal == 0 {
        return "n/a".to_owned();
    }
    percent_scientific(mcs as f64 * 100.0 / goal as f64)
}

fn number(value: f64) -> String {
    if value.is_finite() {
        scientific(value)
    } else {
        "n/a".to_owned()
    }
}

fn scientific(value: f64) -> String {
    pad_exponent(&format!("{value:+.12e}"))
}

fn percent_scientific(percent: f64) -> String {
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

#[cfg(test)]
mod tests {
    use super::{duration, number, percent};

    #[test]
    fn percentages_and_numbers_are_stable() {
        assert_eq!(percent(5, 10), "+5.000e+001%");
        assert_eq!(percent(0, 0), "n/a");
        assert_eq!(number(f64::NAN), "n/a");
        assert_eq!(number(1.5), "+1.500000000000e+000");
    }

    #[test]
    fn durations_are_iso_like() {
        assert_eq!(duration(0.0), "P00DT00H00M00S");
        assert_eq!(duration(3_661.0), "P00DT01H01M01S");
        assert_eq!(duration(f64::INFINITY), "n/a");
    }
}
