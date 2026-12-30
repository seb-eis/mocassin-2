// SPDX-License-Identifier: MIT

//! The observable outcome of one MMC cycle and the run-facing summary types.
//!
//! `MmcGoals`, `MmcAbort`, and `MmcSummary` land in 17A so the public types do not move between slices; the
//! `run` behaviour that produces them is 17B.

use mocassin_types::{ExitCode, JumpDirectionId, ParticleId, RuleId};

use crate::context::{ContextError, EnvId};

/// The three outcomes of one MMC cycle.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum MmcCycleOutcome {
    /// The exchange was accepted and committed.
    Accepted,
    /// The exchange was rejected by the Metropolis rule or was a same-position/identical-particle no-op.
    Rejected,
    /// No two-site rule matches the selected pair.
    SiteBlocked,
}

/// The selected two-site exchange of one cycle.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct SelectedExchange {
    /// The selected start environment.
    pub p0: EnvId,
    /// The selected partner environment.
    pub p1: EnvId,
    /// The pre-state particle at `p0`.
    pub particle0: ParticleId,
    /// The pre-state particle at `p1`.
    pub particle1: ParticleId,
    /// The resolved absolute MMC direction.
    pub direction: JumpDirectionId,
    /// The selectable relative direction index within the pool member.
    pub relative_direction: u32,
}

/// One completed MMC cycle.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct MmcOutcome {
    /// The cycle outcome.
    pub kind: MmcCycleOutcome,
    /// The selected two-site exchange.
    pub selected: SelectedExchange,
    /// The matched rule, or `None` for a no-op or blocked cycle.
    pub rule: Option<RuleId>,
    /// The exchange energy change in electronvolts, when an energy was evaluated.
    pub delta_energy_ev: Option<f64>,
}

/// The terminal result of an MMC run (17B).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum MmcAbort {
    /// The accepted-swap target was reached.
    Completed,
    /// The equilibrium break check stopped the run.
    EquilibriumReached,
    /// The wall-clock limit stopped the run.
    TimeLimit,
    /// The MCS/s rate stayed below the configured minimum.
    RateLimit,
    /// The caller's cancellation flag stopped the run.
    Cancelled,
    /// The target was already reached before any work.
    AlreadyCompleted,
}

impl MmcAbort {
    /// Returns the canonical solver exit code for the terminal result.
    #[must_use]
    pub const fn exit_code(self) -> ExitCode {
        match self {
            Self::Completed | Self::EquilibriumReached => ExitCode::Completed,
            Self::TimeLimit | Self::RateLimit => ExitCode::LimitAborted,
            Self::Cancelled => ExitCode::Cancelled,
            Self::AlreadyCompleted => ExitCode::AlreadyCompleted,
        }
    }

    /// Returns the state/statistics abort-reason string.
    #[must_use]
    pub const fn reason(self) -> &'static str {
        match self {
            Self::Completed | Self::AlreadyCompleted => "completed",
            Self::EquilibriumReached => "equilibrium",
            Self::TimeLimit => "timeLimit",
            Self::RateLimit => "rateLimit",
            Self::Cancelled => "cancelled",
        }
    }
}

/// The cumulative MMC goal arithmetic of one run (17B uses it; 17A computes it).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct MmcGoals {
    /// The job's target MCSP.
    pub target_mcsp: u64,
    /// The rounded accepted-swap target (`target_mcsp × mobile_count`, rounded up to 100).
    pub target_mcs: u64,
    /// The number of cycle attempts in one block.
    pub cycles_per_block: u64,
}

impl MmcGoals {
    /// Computes the MMC goals from the job target MCSP and the classified mobile environment count.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a zero mobile count or target, a product overflow, or a round-up overflow.
    pub fn for_mmc(target_mcsp: u64, mobile_count: u64) -> Result<Self, ContextError> {
        if mobile_count == 0 {
            return Err(ContextError::InvalidInput {
                what: "MMC mobile count",
                detail: "the MMC job has no mobile environment".to_owned(),
            });
        }
        if target_mcsp == 0 {
            return Err(ContextError::InvalidInput {
                what: "MMC target",
                detail: "target_mcsp must be positive for MMC".to_owned(),
            });
        }
        let base = target_mcsp
            .checked_mul(mobile_count)
            .ok_or_else(goal_overflow)?;
        let target_mcs = base
            .checked_add(99)
            .and_then(|value| value.checked_div(100))
            .and_then(|value| value.checked_mul(100))
            .ok_or_else(goal_overflow)?;
        Ok(Self {
            target_mcsp,
            target_mcs,
            cycles_per_block: (target_mcs / 100).max(1),
        })
    }
}

fn goal_overflow() -> ContextError {
    ContextError::InvalidInput {
        what: "MMC goal overflow",
        detail: "the target product or round-up exceeds u64".to_owned(),
    }
}

/// The summary of one completed or aborted MMC run (17B).
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct MmcSummary {
    /// The terminal result.
    pub abort: MmcAbort,
    /// The cumulative cycle attempts.
    pub cycles: u64,
    /// The cumulative accepted swaps.
    pub mcs: u64,
    /// The accepted-swap target.
    pub target_mcs: u64,
    /// The run-wide wall time in seconds.
    pub wall_time_s: f64,
    /// The cumulative accepted-swap rate in MCS/s.
    pub mcs_rate: f64,
    /// The cumulative attempt rate in cycles/s.
    pub cycle_rate: f64,
    /// The accepted-swap fraction.
    pub acceptance_rate: f64,
    /// The final lattice energy in electronvolts.
    pub lattice_energy_ev: f64,
    /// The mean sampled lattice energy in electronvolts.
    pub mean_lattice_energy_ev: f64,
    /// The number of emitted energy samples.
    pub energy_sample_count: u64,
    /// The number of one-time break-guard warnings emitted (0-2).
    pub break_warnings: u8,
    /// Whether the final state write succeeded (always false under `NoSaving`).
    pub final_state_written: bool,
}

impl MmcSummary {
    /// Returns the canonical solver exit code for this run.
    #[must_use]
    pub const fn exit_code(&self) -> ExitCode {
        self.abort.exit_code()
    }
}

#[cfg(test)]
mod tests {
    use super::MmcAbort;

    #[test]
    fn abort_exit_codes_and_reasons_are_distinct() {
        assert_eq!(MmcAbort::Completed.exit_code().code(), 0);
        assert_eq!(MmcAbort::EquilibriumReached.exit_code().code(), 0);
        assert_eq!(MmcAbort::TimeLimit.exit_code().code(), 14);
        assert_eq!(MmcAbort::RateLimit.exit_code().code(), 14);
        assert_eq!(MmcAbort::Cancelled.exit_code().code(), 15);
        assert_eq!(MmcAbort::AlreadyCompleted.exit_code().code(), 18);
        assert_eq!(MmcAbort::Completed.reason(), "completed");
        assert_eq!(MmcAbort::EquilibriumReached.reason(), "equilibrium");
        assert_eq!(MmcAbort::TimeLimit.reason(), "timeLimit");
        assert_eq!(MmcAbort::RateLimit.reason(), "rateLimit");
        assert_eq!(MmcAbort::Cancelled.reason(), "cancelled");
    }
}
