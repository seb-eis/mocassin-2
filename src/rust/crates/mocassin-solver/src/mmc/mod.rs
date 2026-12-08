// SPDX-License-Identifier: MIT

//! The Metropolis Monte Carlo cycle engine.
//!
//! 17A provides the cycle: an engine-owned MMC selection pool, the active-MMC `StateCode0` rule index, the
//! two-site `p0`/`p1` path from `direction.path[1].P`, the shared `EnergyEngine::exchange_energies` evaluation,
//! Metropolis acceptance, `EnergyEngine::apply_exchange`, and the per-particle/global counters. The run loop,
//! break check, energy samples, statistics, progress, state sink, and `.mcs` persistence are 17B/17C and are not
//! part of this module yet.
//!
//! The engine is library-only: it borrows one [`SimulationContext`](crate::context::SimulationContext), never
//! performs I/O, and never reads project JSON. `MmcGoals`, `MmcAbort`, and `MmcSummary` land in 17A so the public
//! types do not move between slices; 17B adds the behaviour that uses them.

mod engine;
mod error;
mod outcome;
mod rules;
mod selection;

pub use engine::{MmcEngine, MmcOptions};
pub use error::MmcError;
pub use outcome::{MmcAbort, MmcCycleOutcome, MmcGoals, MmcOutcome, MmcSummary, SelectedExchange};
