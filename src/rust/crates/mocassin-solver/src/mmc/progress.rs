// SPDX-License-Identifier: MIT

//! The MMC run-progress seam.

use crate::context::SimulationContext;

use super::outcome::MmcSummary;
use super::statistics::MmcStatistics;

/// One progress update emitted at a block boundary.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct MmcProgress {
    /// The cumulative accepted swaps.
    pub mcs: u64,
    /// The accepted-swap completion target.
    pub target_mcs: u64,
    /// The cumulative cycle attempts.
    pub cycles: u64,
    /// The run-wide elapsed wall time in seconds.
    pub elapsed_s: f64,
    /// The cumulative accepted-swap rate in MCS/s.
    pub mcs_rate: f64,
    /// The cumulative attempt rate in cycles/s.
    pub cycle_rate: f64,
    /// The estimated remaining time, or `None` when the rate is not positive.
    pub eta_s: Option<f64>,
    /// The accepted-swap fraction.
    pub acceptance_rate: f64,
    /// The current lattice energy in electronvolts.
    pub lattice_energy_ev: f64,
    /// The mean emitted lattice energy in electronvolts.
    pub mean_lattice_energy_ev: f64,
    /// Whether the equilibrium break check has fired.
    pub equilibrium_reached: bool,
}

/// A borrowed view of the MMC context and statistics at a block boundary.
pub struct MmcStatisticsSnapshot<'a> {
    /// The progress values for this boundary.
    pub progress: &'a MmcProgress,
    /// The live simulation context.
    pub context: &'a SimulationContext,
    /// The live MMC statistics.
    pub statistics: &'a MmcStatistics,
}

/// Receives run progress and the final summary.
pub trait MmcProgressSink {
    /// Receives one boundary update.
    fn on_progress(&mut self, progress: &MmcProgress);

    /// Receives the live context and statistics at the same boundary as [`Self::on_progress`].
    ///
    /// The default is a no-op for test and compatibility sinks.
    fn on_statistics(&mut self, _snapshot: &MmcStatisticsSnapshot<'_>) {}

    /// Receives the final summary exactly once for an `Ok` run.
    fn on_finish(&mut self, summary: &MmcSummary);
}
