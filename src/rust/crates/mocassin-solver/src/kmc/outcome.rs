// SPDX-License-Identifier: MIT

//! The observable outcome of one KMC cycle.

use mocassin_types::{JumpDirectionId, ParticleId, PositionId, RuleId};

use crate::context::EnvId;
use crate::energy::TransitionEnergies;

/// The six cycle outcomes.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum CycleOutcome {
    /// The transition was accepted, advanced state and time, and counted as a successful step.
    Accepted,
    /// The transition was rejected; time advanced and state did not.
    Rejected,
    /// The frequency pre-check skipped the attempt before any energy work.
    Skipped,
    /// No rule matches the selected path start state.
    SiteBlocked,
    /// The start state is unstable; state advanced but time did not.
    StartUnstable,
    /// The end state is unstable; time advanced but state did not.
    EndUnstable,
}

/// The selected start environment, particle, and relative/absolute direction of one cycle.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct SelectedJump {
    /// The selected absolute supercell environment.
    pub env: EnvId,
    /// The selected P1 position.
    pub position: PositionId,
    /// The selected start particle.
    pub particle: ParticleId,
    /// The selectable relative direction index within the pool member.
    pub relative_direction: u32,
    /// The resolved absolute jump direction.
    pub direction: JumpDirectionId,
}

/// One completed KMC cycle.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct KmcOutcome {
    /// The cycle outcome.
    pub kind: CycleOutcome,
    /// The selected start environment, particle, and direction.
    pub selected: SelectedJump,
    /// The matched rule, or `None` for a blocked site.
    pub rule: Option<RuleId>,
    /// The evaluated transition energies, or `None` when no energy work ran.
    pub energies: Option<TransitionEnergies>,
    /// The simulated time advanced by this cycle in seconds (zero for a start-unstable cycle).
    pub time_advance_s: f64,
}
