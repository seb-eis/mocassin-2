// SPDX-License-Identifier: MIT

//! The kinetic Monte Carlo engine.
//!
//! Step 16 slices 1–2 provide the error-capable cycle state machine, the live statistics, and the run
//! orchestration. The engine owns no package or file I/O: it borrows one
//! [`SimulationContext`](crate::context::SimulationContext), reads the transition rules through a cheap `Arc`
//! clone of the validated parameterized model, and returns one [`KmcOutcome`] per cycle. Selection, path/rule
//! lookup, the exact occupation pre-check, the frequency pre-check, energy evaluation, acceptance, state
//! application, counters, time advancement, tracker values, jump histograms, the pre-run, the main block loop,
//! aborts, progress/ETA, and the state-write decision points all live here.
//!
//! Resume (`KmcResumeState`) and the persistent `.mcs` format are the remaining slice 3/Step 18 hand-off; this
//! module exposes the [`StateSink`]/[`StateSnapshot`] seam those steps plug into. The engine is constructed once,
//! [`KmcEngine::run_cycle`] is deterministic and allocation-free on its success path, and the live
//! [`StatisticsCollector`] is inspected through its accessors.

mod clock;
mod engine;
mod error;
mod outcome;
mod progress;
mod rules;
mod selection;
mod sink;
mod statistics;
mod trace;

pub use clock::{Clock, SystemClock};
pub use engine::{KmcEngine, KmcOptions};
pub use error::KmcError;
pub use outcome::{
    CycleOutcome, KmcAbort, KmcGoals, KmcOutcome, KmcPhase, KmcSummary, SelectedJump,
};
pub use progress::{KmcProgress, ProgressSink};
pub use sink::{StatePhase, StateSink, StateSinkError, StateSnapshot};
pub use statistics::{JumpHistogram, JumpStatistics, StatisticsCollector};
pub use trace::{CycleTrace, TraceSink};
