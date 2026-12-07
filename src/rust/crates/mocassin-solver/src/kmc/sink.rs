// SPDX-License-Identifier: MIT

//! The borrowed state-write seam between the KMC engine and the state layer.
//!
//! Step 16 decides **when** to write; a sink supplied by the caller decides how. The engine never sees a file
//! path, a schema, or serialized bytes. Step 18 provides the solver-side adapter that turns this snapshot into a
//! `.mcs` document.

use super::outcome::KmcGoals;
use super::statistics::StatisticsCollector;
use crate::context::SimulationContext;

/// The persistence-facing phase of a state snapshot.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum StatePhase {
    /// The pre-run phase (`metadata.phase = "prerun"`).
    Prerun,
    /// The main run phase (`metadata.phase = "run"`).
    Main,
}

/// A borrowed view of one state-write point.
pub struct StateSnapshot<'a> {
    /// The phase at the write point.
    pub phase: StatePhase,
    /// The `.mcs` abort reason: `running`, `prerun`, `completed`, `timeLimit`, `rateLimit`, `cancelled`, or
    /// `error`.
    pub abort_reason: &'static str,
    /// Whether this is the run's final state write.
    pub is_final: bool,
    /// The cumulative run wall time in seconds at this write.
    pub wall_time_s: f64,
    /// The effective cumulative goals.
    pub goals: KmcGoals,
    /// The live context, including counters and normalization.
    pub context: &'a SimulationContext,
    /// The live tracker values and jump histograms.
    pub statistics: &'a StatisticsCollector,
}

/// Receives one state snapshot at a write point.
pub trait StateSink {
    /// Writes one snapshot. A failure stops the run with exit 16 and is never retried.
    ///
    /// # Errors
    ///
    /// Returns an adapter-specific state-sink error.
    fn write(&mut self, snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError>;
}

/// The error returned by a state sink.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct StateSinkError {
    /// The adapter's diagnostic.
    pub message: String,
}

impl StateSinkError {
    /// Creates a state-sink error from a message.
    #[must_use]
    pub fn new(message: impl Into<String>) -> Self {
        Self {
            message: message.into(),
        }
    }
}

impl core::fmt::Display for StateSinkError {
    fn fmt(&self, formatter: &mut core::fmt::Formatter<'_>) -> core::fmt::Result {
        formatter.write_str(&self.message)
    }
}

impl std::error::Error for StateSinkError {}
