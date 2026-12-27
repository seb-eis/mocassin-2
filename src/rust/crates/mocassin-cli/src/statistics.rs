// SPDX-License-Identifier: MIT

//! The stable human statistics dump writer and the CLI dump cadence state.

use std::io::Write;

use mocassin_solver::context::SimulationContext;
use mocassin_solver::kmc::{
    KmcError, KmcPhase, KmcStatisticsSnapshot, KmcSummary, StatisticsCollector,
};
use mocassin_solver::mmc::{MmcError, MmcStatistics, MmcStatisticsSnapshot, MmcSummary};
use mocassin_solver::statistics::{OutputPaths, StatisticsDump, derive_statistics};

use crate::logging::SharedWriter;
use crate::solver_json::StatePaths;

/// Tracks the per-phase ~1 % dump cadence for KMC progress snapshots.
#[derive(Debug, Default)]
pub(crate) struct DumpCadence {
    phase: Option<KmcPhase>,
    phase_start_mcs: u64,
    last_percent: Option<u64>,
}

impl DumpCadence {
    /// Returns whether this snapshot should emit a progress dump.
    ///
    /// The baseline resets on every Prerun↔Main transition. The first snapshot of a phase emits; later
    /// snapshots emit when the phase-relative integer percent advances by at least one or `dump_requested`
    /// (`SIGUSR1`) is set.
    pub(crate) fn should_emit(
        &mut self,
        phase: KmcPhase,
        mcs: u64,
        goal: u64,
        dump_requested: bool,
    ) -> bool {
        if self.phase != Some(phase) {
            self.phase = Some(phase);
            self.phase_start_mcs = mcs;
            self.last_percent = None;
        }
        let span = goal.saturating_sub(self.phase_start_mcs);
        let percent = if span == 0 {
            100
        } else {
            mcs.saturating_sub(self.phase_start_mcs)
                .saturating_mul(100)
                .checked_div(span)
                .unwrap_or(0)
                .min(100)
        };
        let emit = dump_requested
            || self.last_percent.is_none()
            || self
                .last_percent
                .is_some_and(|last| percent >= last.saturating_add(1));
        if emit {
            self.last_percent = Some(percent);
        }
        emit
    }
}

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

    /// Writes one KMC progress dump.
    pub fn write_progress(&mut self, snapshot: &KmcStatisticsSnapshot<'_>, state: &StatePaths) {
        let derived = derive_statistics(snapshot.context, snapshot.statistics);
        let dump = StatisticsDump::from_kmc_progress(
            snapshot.progress,
            snapshot.context,
            snapshot.statistics,
            &derived,
            output_paths(state),
        );
        self.write_text(&dump.format());
    }

    /// Writes the final KMC dump.
    pub fn write_final(
        &mut self,
        summary: &KmcSummary,
        context: &SimulationContext,
        statistics: &StatisticsCollector,
        state: &StatePaths,
        exit_code: i32,
    ) {
        let derived = derive_statistics(context, statistics);
        let dump = StatisticsDump::from_kmc_final(
            summary,
            context,
            statistics,
            &derived,
            output_paths(state),
            exit_code,
        );
        self.write_text(&dump.format());
    }

    /// Writes a final KMC error dump after engine construction.
    pub fn write_final_error(
        &mut self,
        error: &KmcError,
        context: &SimulationContext,
        statistics: &StatisticsCollector,
        state: &StatePaths,
        wall_time_s: f64,
    ) {
        let dump = StatisticsDump::from_kmc_error(
            error,
            context,
            statistics,
            wall_time_s,
            output_paths(state),
        );
        self.write_text(&dump.format());
    }

    /// Writes one MMC progress dump.
    pub fn write_mmc_progress(&mut self, snapshot: &MmcStatisticsSnapshot<'_>, state: &StatePaths) {
        let dump = StatisticsDump::from_mmc_progress(
            snapshot.progress,
            snapshot.statistics,
            snapshot.context,
            output_paths(state),
        );
        self.write_text(&dump.format());
    }

    /// Writes the final MMC dump with recorded state paths.
    pub fn write_mmc_final(
        &mut self,
        summary: &MmcSummary,
        context: &SimulationContext,
        statistics: &MmcStatistics,
        state: &StatePaths,
        _exit_code: i32,
    ) {
        let dump =
            StatisticsDump::from_mmc_with_paths(summary, statistics, context, output_paths(state));
        self.write_text(&dump.format());
    }

    /// Writes a post-construction MMC error dump.
    pub fn write_mmc_error(
        &mut self,
        error: &MmcError,
        context: &SimulationContext,
        statistics: &MmcStatistics,
        state: &StatePaths,
        wall_time_s: f64,
    ) {
        let dump = StatisticsDump::from_mmc_error(
            error,
            context,
            statistics,
            wall_time_s,
            output_paths(state),
        );
        self.write_text(&dump.format());
    }

    fn write_text(&mut self, text: &str) {
        let _ = self.writer.write_all(text.as_bytes());
        let _ = self.writer.flush();
    }
}

fn output_paths(state: &StatePaths) -> OutputPaths<'_> {
    OutputPaths {
        run: state.run.as_deref(),
        prerun: state.prerun.as_deref(),
    }
}

#[cfg(test)]
mod tests {
    use super::{DumpCadence, KmcPhase, output_paths};
    use crate::solver_json::StatePaths;

    #[test]
    fn dump_cadence_emits_on_each_one_percent_step_and_on_dump_flag() {
        let mut cadence = DumpCadence::default();
        assert!(cadence.should_emit(KmcPhase::Main, 0, 1000, false));
        assert!(!cadence.should_emit(KmcPhase::Main, 5, 1000, false));
        assert!(cadence.should_emit(KmcPhase::Main, 10, 1000, false));
        assert!(!cadence.should_emit(KmcPhase::Main, 15, 1000, false));
        assert!(cadence.should_emit(KmcPhase::Main, 10, 1000, true));
        assert!(!cadence.should_emit(KmcPhase::Main, 10, 1000, false));
        assert!(cadence.should_emit(KmcPhase::Main, 1000, 1000, false));
        assert!(cadence.should_emit(KmcPhase::Main, 1000, 1000, true));
        assert!(!cadence.should_emit(KmcPhase::Main, 1000, 1000, false));
    }

    #[test]
    fn dump_cadence_resets_at_phase_transition_and_emits_main_progress() {
        let mut cadence = DumpCadence::default();
        assert!(cadence.should_emit(KmcPhase::Prerun, 100, 1000, false));
        assert!(cadence.should_emit(KmcPhase::Prerun, 1000, 1000, false));
        // A pre-run can end with its cumulative baseline at 100 %. The main phase starts with cumulative MCS
        // near the pre-run goal, so an absolute percentage would be below the previous baseline.
        assert!(cadence.should_emit(KmcPhase::Main, 1100, 2000, false));
        assert!(cadence.should_emit(KmcPhase::Main, 1110, 2000, false));
        assert!(!cadence.should_emit(KmcPhase::Main, 1115, 2000, false));
        assert!(cadence.should_emit(KmcPhase::Main, 1120, 2000, false));
    }

    #[test]
    fn dump_cadence_handles_zero_span_and_sigusr1() {
        let mut cadence = DumpCadence::default();
        assert!(cadence.should_emit(KmcPhase::Main, 10, 10, false));
        assert!(cadence.should_emit(KmcPhase::Main, 10, 10, true));
        assert!(!cadence.should_emit(KmcPhase::Main, 10, 10, false));
    }

    #[test]
    fn output_paths_map_state_names_and_nulls() {
        let state = StatePaths {
            run: Some("0001-run.mcs".to_owned()),
            prerun: None,
        };
        let paths = output_paths(&state);
        assert_eq!(paths.run, Some("0001-run.mcs"));
        assert_eq!(paths.prerun, None);
    }
}
