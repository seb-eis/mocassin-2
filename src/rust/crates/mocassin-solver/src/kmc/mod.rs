// SPDX-License-Identifier: MIT

//! The kinetic Monte Carlo engine.
//!
//! Step 16 slice 1 provides the error-capable cycle state machine and its live statistics. The engine owns no
//! package or file I/O: it borrows one [`SimulationContext`](crate::context::SimulationContext), reads the
//! transition rules through a cheap `Arc` clone of the validated parameterized model, and returns one
//! [`KmcOutcome`] per cycle. Selection, path/rule lookup, the exact occupation pre-check, the frequency
//! pre-check, energy evaluation, acceptance, state application, counters, time advancement, tracker values and
//! jump histograms all live here.
//!
//! The run orchestration (pre-run, `RawMax`, blocks, aborts, the state sink) is slice 2; resume and the
//! persistent state format are slice 3/Step 18. Slice 1 exposes only the seams those slices need: the engine is
//! constructed once, [`KmcEngine::run_cycle`] is deterministic and allocation-free on its success path, and the
//! live [`StatisticsCollector`] is inspected through its accessors.

mod engine;
mod error;
mod outcome;
mod rules;
mod selection;
mod statistics;
mod trace;

pub use engine::{KmcEngine, KmcOptions};
pub use error::KmcError;
pub use outcome::{CycleOutcome, KmcOutcome, SelectedJump};
pub use statistics::{JumpHistogram, JumpStatistics, StatisticsCollector};
pub use trace::{CycleTrace, TraceSink};
