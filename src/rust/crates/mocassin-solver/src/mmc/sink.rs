// SPDX-License-Identifier: MIT

//! The borrowed MMC state-write seam.
//!
//! 17B decides when to write; a caller supplies the adapter. The engine never sees a path or
//! serialized bytes. Step 18 provides the `.mcs` adapter; 17B only supplies this in-memory snapshot.

use super::outcome::MmcGoals;
use super::statistics::MmcStatistics;
use crate::context::SimulationContext;

/// A borrowed view of one MMC state-write point.
pub struct MmcStateSnapshot<'a> {
    /// The abort reason: `running`, `completed`, `equilibrium`, `timeLimit`, `rateLimit`, `cancelled`, or
    /// `error`.
    pub abort_reason: &'static str,
    /// Whether this is the run's final state write.
    pub is_final: bool,
    /// The cumulative run wall time in seconds at this write.
    pub wall_time_s: f64,
    /// The effective MMC goals.
    pub goals: MmcGoals,
    /// The live context, including the lattice, counters, and zero simulated time.
    pub context: &'a SimulationContext,
    /// The live MMC statistics and energy samples.
    pub statistics: &'a MmcStatistics,
}

/// Receives one MMC state snapshot at a write point.
pub trait MmcStateSink {
    /// Writes one snapshot. A failure stops the run with exit 16 and is never retried.
    ///
    /// # Errors
    ///
    /// Returns an adapter-specific error.
    fn write(&mut self, snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError>;
}

/// The error returned by an MMC state sink.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct MmcStateSinkError {
    /// The adapter's diagnostic.
    pub message: String,
}

impl MmcStateSinkError {
    /// Creates a state-sink error from a message.
    #[must_use]
    pub fn new(message: impl Into<String>) -> Self {
        Self {
            message: message.into(),
        }
    }
}

impl core::fmt::Display for MmcStateSinkError {
    fn fmt(&self, formatter: &mut core::fmt::Formatter<'_>) -> core::fmt::Result {
        formatter.write_str(&self.message)
    }
}

impl std::error::Error for MmcStateSinkError {}
