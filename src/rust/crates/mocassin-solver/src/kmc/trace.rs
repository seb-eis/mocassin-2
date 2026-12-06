// SPDX-License-Identifier: MIT

//! The engine's optional per-cycle trace seam.

use mocassin_rng::RngStateV1;
use mocassin_types::RuleId;

use crate::energy::TransitionEnergies;

use super::outcome::{CycleOutcome, SelectedJump};

/// One recorded cycle.
///
/// `rng_before` is the exported RNG state before the selection draw. The remaining fields echo the returned
/// [`KmcOutcome`](super::KmcOutcome) and the cumulative successful-step count after the cycle.
#[derive(Clone, Debug, PartialEq)]
pub struct CycleTrace {
    /// The RNG state before the selection draw.
    pub rng_before: RngStateV1,
    /// The selected start environment, particle, and direction.
    pub selected: SelectedJump,
    /// The matched rule.
    pub rule: Option<RuleId>,
    /// The evaluated energies.
    pub energies: Option<TransitionEnergies>,
    /// The cycle outcome.
    pub outcome: CycleOutcome,
    /// The simulated time advanced by this cycle.
    pub time_advance_s: f64,
    /// The cumulative successful-step count after the cycle.
    pub mcs: u64,
}

/// Receives one [`CycleTrace`] per successful cycle when tracing is enabled.
///
/// A sink may allocate; the engine does not allocate on the trace path itself when tracing is off (the default)
/// and only constructs the trace value when a sink is installed. Tracing never changes the draw sequence, the
/// state, or the counters.
pub trait TraceSink {
    /// Records one completed cycle.
    fn record(&mut self, trace: &CycleTrace);
}
