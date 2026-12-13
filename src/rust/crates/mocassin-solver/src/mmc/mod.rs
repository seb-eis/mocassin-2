// SPDX-License-Identifier: MIT

//! The Metropolis Monte Carlo engine.
//!
//! 17A provides the cycle: an engine-owned MMC selection pool, the active-MMC `StateCode0` rule index, the
//! two-site `p0`/`p1` path from `direction.path[1].P`, the shared `EnergyEngine::exchange_energies` evaluation,
//! Metropolis acceptance, `EnergyEngine::apply_exchange`, and the per-particle/global counters. 17B adds the
//! run loop, break check, energy samples, statistics, progress, and the in-memory state snapshot. The
//! persistent `.mcs` writer/reader and MMC resume remain 17C/Step 18.
//!
//! The engine is library-only: it borrows one [`SimulationContext`](crate::context::SimulationContext), never
//! performs I/O, and never reads project JSON.

mod break_check;
mod engine;
mod error;
mod outcome;
mod progress;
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
pub use progress::{MmcProgress, MmcProgressSink};
pub use sink::{MmcStateSink, MmcStateSinkError, MmcStateSnapshot};
pub use statistics::{MmcEnergySample, MmcStatistics, format_statistics_dump};
