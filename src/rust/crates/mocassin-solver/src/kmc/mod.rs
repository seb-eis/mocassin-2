// SPDX-License-Identifier: MIT

//! The kinetic Monte Carlo engine.
//!
//! Step 16 slices 1–3 provide the error-capable cycle state machine, the live statistics, the run orchestration,
//! and direct resume. The engine owns no package or file I/O: it borrows one
//! [`SimulationContext`](crate::context::SimulationContext), reads the transition rules through a cheap `Arc`
//! clone of the validated parameterized model, and returns one [`KmcOutcome`] per cycle. Selection, path/rule
//! lookup, the exact occupation pre-check, the frequency pre-check, energy evaluation, acceptance, state
//! application, counters, time advancement, tracker values, jump histograms, the pre-run, the main block loop,
//! aborts, progress/ETA, the state-write decision points, and resume phase continuation all live here.
//!
//! The persistent `.mcs` format/reader and the `FileStateSource`/`ResumeAdapter` live in Step 18A/18B; Step 19
//! wires the CLI. This module exposes the [`StateSink`]/[`StateSnapshot`] and [`KmcResumeState`] seams they plug
//! into. The engine is constructed once, [`KmcEngine::run_cycle`] is deterministic and allocation-free on its
//! success path, and the live [`StatisticsCollector`] is inspected through its accessors.

mod engine;
mod error;
mod outcome;
mod progress;
mod resume;
mod rules;
mod selection;
mod sink;
mod statistics;
mod trace;

pub use crate::clock::{Clock, SystemClock};
pub use engine::{KmcEngine, KmcOptions};
pub use error::KmcError;
pub use outcome::{
    CycleOutcome, KmcAbort, KmcGoals, KmcOutcome, KmcPhase, KmcSummary, SelectedJump,
};
pub use progress::{KmcProgress, KmcStatisticsSnapshot, ProgressSink};
pub use resume::{KmcResumeState, LiveTrackerValues};
pub use sink::{StatePhase, StateSink, StateSinkError, StateSnapshot};
pub use statistics::{JumpHistogram, JumpStatistics, StatisticsCollector};
pub use trace::{CycleTrace, TraceSink};
