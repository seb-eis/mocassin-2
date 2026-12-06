// SPDX-License-Identifier: MIT

//! The observable outcome of one KMC cycle and the run summary.

use mocassin_types::{ExitCode, JumpDirectionId, ParticleId, PositionId, RuleId};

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

/// The phase of a KMC run.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum KmcPhase {
    /// The normalization pre-run.
    Prerun,
    /// The main production run.
    Main,
}

/// The terminal result of a KMC run.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum KmcAbort {
    /// The cumulative MCS target was reached.
    Completed,
    /// The target was already reached before any work.
    AlreadyCompleted,
    /// The predictive wall-clock limit stopped the run.
    TimeLimit,
    /// The cumulative MCS/s rate stayed below the configured minimum.
    RateLimit,
    /// The caller's cancellation flag stopped the run.
    Cancelled,
}

impl KmcAbort {
    /// Returns the canonical solver exit code for the terminal result.
    #[must_use]
    pub const fn exit_code(self) -> ExitCode {
        match self {
            Self::Completed => ExitCode::Completed,
            Self::AlreadyCompleted => ExitCode::AlreadyCompleted,
            Self::TimeLimit | Self::RateLimit => ExitCode::LimitAborted,
            Self::Cancelled => ExitCode::Cancelled,
        }
    }

    /// Returns the `.mcs` abort-reason string for this result.
    #[must_use]
    pub const fn reason(self) -> &'static str {
        match self {
            Self::Completed | Self::AlreadyCompleted => "completed",
            Self::TimeLimit => "timeLimit",
            Self::RateLimit => "rateLimit",
            Self::Cancelled => "cancelled",
        }
    }
}

/// The cumulative KMC goal arithmetic of one run.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct KmcGoals {
    /// The pre-run target in accepted MCS, or zero when the pre-run is skipped.
    pub pre_run: u64,
    /// The main-run base target in accepted MCS.
    pub main_base: u64,
    /// The rounded initial total (`pre_run + main_base`), used for the block size.
    pub initial_total: u64,
    /// The effective cumulative completion target (`initial_total + pre-run overshoot`).
    pub total: u64,
    /// The number of cycle attempts in one main block.
    pub cycles_per_block: u64,
}

/// The summary of one completed or aborted KMC run.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct KmcSummary {
    /// The terminal result.
    pub abort: KmcAbort,
    /// The phase at the terminal boundary.
    pub phase: KmcPhase,
    /// The cumulative cycle attempts across the pre-run and main run.
    pub cycles: u64,
    /// The cumulative accepted steps across the pre-run and main run.
    pub mcs: u64,
    /// The post-reset simulated time in seconds.
    pub simulated_time_s: f64,
    /// The run-wide wall time in seconds, including the pre-run.
    pub wall_time_s: f64,
    /// The cumulative accepted-step rate in MCS/s.
    pub mcs_rate: f64,
    /// The cumulative attempt rate in cycles/s.
    pub cycle_rate: f64,
    /// The effective cumulative goals.
    pub goals: KmcGoals,
    /// The fixed normalization factor.
    pub k_fix: f64,
    /// The automatic normalization factor.
    pub k_auto: f64,
    /// The effective normalization factor.
    pub k_norm: f64,
    /// The observed raw maximum jump probability.
    pub raw_max: f64,
    /// Whether the final state write succeeded (always false under `NoSaving`).
    pub final_state_written: bool,
}

impl KmcSummary {
    /// Returns the canonical solver exit code for this run.
    #[must_use]
    pub const fn exit_code(&self) -> ExitCode {
        self.abort.exit_code()
    }
}
