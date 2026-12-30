// SPDX-License-Identifier: MIT

//! The Metropolis Monte Carlo engine.
//!
//! 17A provides the cycle: an engine-owned MMC selection pool, the active-MMC `StateCode0` rule index, the
//! two-site `p0`/`p1` path from `direction.path[1].P` for a representative start or the translated
//! `node_displacements[1]` position for a cross-bucket start, the shared `EnergyEngine::exchange_energies` evaluation,
//! Metropolis acceptance, `EnergyEngine::apply_exchange`, and the per-particle/global counters. 17B adds the
//! run loop, break check, energy samples, statistics, progress, and the in-memory state snapshot. 17C adds the
//! solver-side resume payload, validation, and restore; the persistent neutral `.mcs` document is spec 18A/18B.
//!
//! The engine is library-only: it borrows one [`SimulationContext`](crate::context::SimulationContext), never
//! performs I/O, and never reads project JSON.

mod break_check;
mod engine;
mod error;
mod extension;
mod outcome;
mod progress;
mod resume;
mod rules;
mod run;
mod selection;
mod sink;
mod statistics;

pub use crate::clock::Clock;
pub use break_check::{BreakCheck, BreakStatus, BreakWarnings};
pub use engine::{MmcEngine, MmcOptions};
pub use error::MmcError;
pub use outcome::{MmcAbort, MmcCycleOutcome, MmcGoals, MmcOutcome, MmcSummary, SelectedExchange};
pub use progress::{MmcProgress, MmcProgressSink, MmcStatisticsSnapshot};
pub use resume::{MmcCompletionRule, MmcResumePhase, MmcResumeState};
pub(crate) use resume::{
    lattice_counts_match_bytes, lattice_counts_match_particles, validate_counters, validate_samples,
};
pub use sink::{MmcStateSink, MmcStateSinkError, MmcStateSnapshot};
pub use statistics::{MmcEnergySample, MmcStatistics, format_statistics_dump};
