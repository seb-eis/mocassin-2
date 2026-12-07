// SPDX-License-Identifier: MIT

//! The run-progress seam and the injected clock.

use super::outcome::{KmcPhase, KmcSummary};

/// One progress update emitted at a pre-run chunk or main block boundary.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct KmcProgress {
    /// The current phase.
    pub phase: KmcPhase,
    /// The cumulative accepted steps.
    pub mcs: u64,
    /// The current phase target (`pre_run` in the pre-run, `total` in the main run).
    pub goal: u64,
    /// The cumulative cycle attempts.
    pub cycles: u64,
    /// The run-wide elapsed wall time in seconds.
    pub elapsed_s: f64,
    /// The post-reset simulated time in seconds.
    pub simulated_time_s: f64,
    /// The cumulative accepted-step rate in MCS/s.
    pub mcs_rate: f64,
    /// The cumulative attempt rate in cycles/s.
    pub cycle_rate: f64,
    /// The estimated remaining time, or `None` when the rate is not positive.
    pub eta_s: Option<f64>,
    /// The effective normalization factor.
    pub k_norm: f64,
    /// The observed raw maximum jump probability.
    pub raw_max: f64,
}

/// Receives run progress and the final summary.
pub trait ProgressSink {
    /// Receives one boundary update.
    fn on_progress(&mut self, progress: &KmcProgress);

    /// Receives the final summary exactly once for an `Ok` run.
    fn on_finish(&mut self, summary: &KmcSummary);
}
