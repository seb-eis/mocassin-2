// SPDX-License-Identifier: MIT

//! The 17A Metropolis Monte Carlo cycle engine.

use core::mem::size_of;
use std::sync::Arc;

use mocassin_types::{ParameterizedModel, ParticleId, SimulationKind, SolverJobFlags, StateCode};

use crate::context::{
    CancelProbe, ContextError, ContextOrigin, EnvId, PoolMember, SelectionPool, SelectionPools,
    SimulationContext, pool_shape,
};
use crate::energy::{EnergyEngine, acceptance_exponential};

use super::error::MmcError;
use super::outcome::{MmcCycleOutcome, MmcGoals, MmcOutcome};
use super::rules::MmcRuleIndex;
use super::selection;

/// The options of one MMC engine construction.
///
/// The caps and the zero-energy floor are consumed by 17B's break-check/sample plans; 17A validates them so a
/// bad option is rejected at construction and the 17B plan cannot inherit an invalid value.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct MmcOptions {
    /// Maximum number of emitted energy samples; must be positive.
    pub max_energy_samples: u64,
    /// Maximum break-check ring length in accepted swaps; must be positive.
    pub max_break_window_mcs: u64,
    /// Lattice-energy floor below which the break check is skipped; finite and non-negative, 0 disables.
    pub zero_energy_floor_ev: f64,
}

impl Default for MmcOptions {
    fn default() -> Self {
        Self {
            max_energy_samples: 1_000_000,
            max_break_window_mcs: 10_000_000,
            zero_energy_floor_ev: 1e-12,
        }
    }
}

/// The 17A Metropolis Monte Carlo cycle engine over one MMC simulation context.
///
/// The engine owns the MMC selection pool and the active-MMC rule index. It draws a member/direction, a uniform
/// offset cell, resolves the two-site path, evaluates the exchange with the shared energy engine, applies the
/// Metropolis rule, and commits accepted exchanges through the shared `apply_exchange`.
///
/// The run loop, break check, energy samples, statistics, and state sink are 17B and are not part of this type
/// yet. `MmcGoals`, `MmcAbort`, and `MmcSummary` are landed early so the public types do not move between
/// slices.
#[derive(Debug)]
pub struct MmcEngine<'a> {
    ctx: &'a mut SimulationContext,
    model: Arc<ParameterizedModel>,
    rules: MmcRuleIndex,
    selection: SelectionPools,
    goals: MmcGoals,
    use_fast_exp: bool,
    terminal_zero_selectable: bool,
}

impl<'a> MmcEngine<'a> {
    /// Builds the engine, its active-MMC rule index, its selection pool, and its goal arithmetic.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a non-MMC context, a resumed MMC context (MMC resume is 17C/Step 18), an invalid
    /// option, an invalid active direction/rule, a zero mobile/target, a goal overflow, an over-cap pool plan,
    /// or a zero selectable count.
    pub fn new(ctx: &'a mut SimulationContext, options: MmcOptions) -> Result<Self, MmcError> {
        if ctx.kind != SimulationKind::Mmc {
            return Err(ContextError::InvalidInput {
                what: "MMC engine",
                detail: "the context is not an MMC simulation".to_owned(),
            }
            .into());
        }
        if ctx.origin == ContextOrigin::Resumed {
            return Err(ContextError::InvalidInput {
                what: "MMC resume",
                detail: "MMC resume is not implemented in 17A; Step 18/19 own the resume payload"
                    .to_owned(),
            }
            .into());
        }
        validate_options(&options)?;

        let model = Arc::clone(&ctx.job.model);
        let rules = MmcRuleIndex::build(ctx, &model)?;

        let planned = selection_plan_bytes(&ctx.job, &ctx.dimensions)?;
        if planned > ctx.limits.max_pool_bytes {
            return Err(ContextError::LimitExceeded {
                what: "MMC selection bytes",
                value: planned,
                limit: ctx.limits.max_pool_bytes,
            }
            .into());
        }

        let selection = match SelectionPools::build(
            &ctx.job,
            &ctx.dimensions,
            &ctx.lattice,
            false,
            &ctx.limits,
            &CancelProbe::new(None),
        ) {
            Ok(selection) => selection,
            Err(ContextError::NoSelectableJumps) => return Err(MmcError::NoSelectableDirections),
            Err(error) => return Err(error.into()),
        };

        let goals = compute_goals(ctx)?;
        let use_fast_exp = ctx
            .job
            .settings
            .flags
            .contains(SolverJobFlags::USE_FAST_EXP);

        Ok(Self {
            ctx,
            model,
            rules,
            selection,
            goals,
            use_fast_exp,
            terminal_zero_selectable: false,
        })
    }

    /// Returns the borrowed simulation context.
    #[must_use]
    pub fn context(&self) -> &SimulationContext {
        self.ctx
    }

    /// Returns the computed MMC goal arithmetic.
    #[must_use]
    pub const fn goals(&self) -> MmcGoals {
        self.goals
    }

    /// Returns the current total selectable direction slots.
    #[must_use]
    pub fn selectable_count(&self) -> u64 {
        self.selection.selectable_jump_count
    }

    /// Runs one deterministic, allocation-free-on-success MMC cycle.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a non-MMC context, a zero selectable count, an invalid pair state, or a context data
    /// error; exit 13 for a path/direction/energy invariant. A failed energy/commit leaves the context
    /// unchanged and returns before any counter update.
    pub fn run_cycle(&mut self) -> Result<MmcOutcome, MmcError> {
        if self.ctx.kind != SimulationKind::Mmc {
            return Err(ContextError::InvalidInput {
                what: "MMC cycle",
                detail: "the context is not an MMC simulation".to_owned(),
            }
            .into());
        }
        if self.terminal_zero_selectable || self.selection.selectable_jump_count == 0 {
            self.terminal_zero_selectable = true;
            return Err(MmcError::NoSelectableDirections);
        }

        let selected = selection::draw_exchange(self.ctx, &mut self.selection)?;
        let particle0 = selected.particle0;
        let particle1 = selected.particle1;

        if selected.p0 == selected.p1 || particle0 == particle1 {
            self.bump_counter(particle0, MmcCycleOutcome::Rejected)?;
            return Ok(MmcOutcome {
                kind: MmcCycleOutcome::Rejected,
                selected,
                rule: None,
                delta_energy_ev: None,
            });
        }

        let direction = self
            .model
            .transitions
            .directions
            .get(selected.direction.get() as usize)
            .ok_or(MmcError::Invariant {
                what: "selected MMC direction data",
            })?;
        let state0 = StateCode::new(
            u64::from(particle0.get()) | (u64::from(particle1.get()) << StateCode::BITS_PER_NODE),
        );
        let Some(rule_id) = self.rules.lookup(direction.collection_id, state0) else {
            self.bump_counter(particle0, MmcCycleOutcome::SiteBlocked)?;
            return Ok(MmcOutcome {
                kind: MmcCycleOutcome::SiteBlocked,
                selected,
                rule: None,
                delta_energy_ev: None,
            });
        };

        let rule = self
            .model
            .transitions
            .rules
            .get(rule_id.get() as usize)
            .ok_or(MmcError::Invariant {
                what: "MMC rule data",
            })?;
        let new0 = ParticleId::new(rule.state2.node(0));
        let new1 = ParticleId::new(rule.state2.node(1));
        debug_assert_eq!(new0, particle1);
        debug_assert_eq!(new1, particle0);

        let energies = EnergyEngine::new(&mut *self.ctx).exchange_energies(
            selected.p0,
            selected.p1,
            new0,
            new1,
        )?;
        let delta_kt = energies.s2 - energies.s0;
        if !delta_kt.is_finite() {
            return Err(MmcError::Invariant {
                what: "MMC exchange delta",
            });
        }
        let delta_ev = delta_kt * self.ctx.kt_ev();
        if !delta_ev.is_finite() {
            return Err(MmcError::Invariant {
                what: "MMC exchange delta ev",
            });
        }

        let accepted = if delta_kt <= 0.0 {
            true
        } else {
            let probability = acceptance_exponential(delta_kt, self.use_fast_exp);
            probability >= self.ctx.rng.next_f64()
        };

        if accepted {
            EnergyEngine::new(&mut *self.ctx).apply_exchange(
                selected.p0,
                selected.p1,
                new0,
                new1,
            )?;
            self.update_selection(selected.p0, particle0, new0);
            self.update_selection(selected.p1, particle1, new1);
            debug_assert!(
                self.selection
                    .is_consistent(&self.ctx.dimensions, &self.ctx.lattice),
                "the MMC selection pool must match the committed lattice"
            );
            if self.selection.selectable_jump_count == 0 {
                self.terminal_zero_selectable = true;
            }
            self.bump_counter(particle0, MmcCycleOutcome::Accepted)?;
            Ok(MmcOutcome {
                kind: MmcCycleOutcome::Accepted,
                selected,
                rule: Some(rule_id),
                delta_energy_ev: Some(delta_ev),
            })
        } else {
            self.bump_counter(particle0, MmcCycleOutcome::Rejected)?;
            Ok(MmcOutcome {
                kind: MmcCycleOutcome::Rejected,
                selected,
                rule: Some(rule_id),
                delta_energy_ev: Some(delta_ev),
            })
        }
    }

    fn update_selection(&mut self, env: EnvId, old: ParticleId, new: ParticleId) {
        let current = self.ctx.lattice.particle(env);
        self.selection
            .set_selectable(&self.ctx.dimensions, env, old, current);
        self.selection
            .set_selectable(&self.ctx.dimensions, env, new, current);
    }

    fn bump_counter(
        &mut self,
        particle: ParticleId,
        kind: MmcCycleOutcome,
    ) -> Result<(), MmcError> {
        let counter = self
            .ctx
            .counters
            .per_particle
            .get_mut(particle.get() as usize)
            .ok_or(MmcError::Invariant {
                what: "MMC particle counter",
            })?;
        match kind {
            MmcCycleOutcome::Accepted => {
                counter.success = counter.success.saturating_add(1);
            }
            MmcCycleOutcome::Rejected => {
                counter.rejected = counter.rejected.saturating_add(1);
            }
            MmcCycleOutcome::SiteBlocked => {
                counter.blocked = counter.blocked.saturating_add(1);
            }
        }
        self.ctx.counters.cycles = self.ctx.counters.cycles.saturating_add(1);
        if kind == MmcCycleOutcome::Accepted {
            self.ctx.counters.mcs = self.ctx.counters.mcs.saturating_add(1);
        }
        Ok(())
    }
}

fn validate_options(options: &MmcOptions) -> Result<(), ContextError> {
    if options.max_energy_samples == 0 {
        return Err(ContextError::InvalidInput {
            what: "max_energy_samples",
            detail: "the sample cap must be positive".to_owned(),
        });
    }
    if options.max_break_window_mcs == 0 {
        return Err(ContextError::InvalidInput {
            what: "max_break_window_mcs",
            detail: "the break-window cap must be positive".to_owned(),
        });
    }
    if !options.zero_energy_floor_ev.is_finite() || options.zero_energy_floor_ev < 0.0 {
        return Err(ContextError::InvalidInput {
            what: "zero_energy_floor_ev",
            detail: "the zero-energy floor must be finite and non-negative".to_owned(),
        });
    }
    Ok(())
}

fn compute_goals(ctx: &SimulationContext) -> Result<MmcGoals, ContextError> {
    let mobile_count = u64::from(ctx.lattice.mobile_count());
    if mobile_count == 0 {
        return Err(ContextError::InvalidInput {
            what: "MMC mobile count",
            detail: "the MMC job has no non-void environment".to_owned(),
        });
    }
    let target_mcsp = ctx.job.settings.target_mcsp;
    if target_mcsp == 0 {
        return Err(ContextError::InvalidInput {
            what: "MMC target",
            detail: "target_mcsp must be positive for MMC".to_owned(),
        });
    }
    let base = target_mcsp
        .checked_mul(mobile_count)
        .ok_or_else(goal_overflow)?;
    let target_mcs = round_up_100(base).ok_or_else(goal_overflow)?;
    Ok(MmcGoals {
        target_mcsp,
        target_mcs,
        cycles_per_block: (target_mcs / 100).max(1),
    })
}

fn round_up_100(value: u64) -> Option<u64> {
    value.checked_add(99)?.checked_div(100)?.checked_mul(100)
}

fn goal_overflow() -> ContextError {
    ContextError::InvalidInput {
        what: "MMC goal overflow",
        detail: "the target product or round-up exceeds u64".to_owned(),
    }
}

fn selection_plan_bytes(
    job: &mocassin_types::JobPackage,
    dimensions: &crate::context::Dimensions,
) -> Result<u64, ContextError> {
    let shape = pool_shape(job, dimensions)?;
    let headers = (shape.counts.len() as u64)
        .checked_mul(size_of::<SelectionPool>() as u64)
        .ok_or_else(plan_overflow)?;
    let members = shape
        .counts
        .values()
        .try_fold(0_u64, |total, count| total.checked_add(*count))
        .ok_or_else(plan_overflow)?
        .checked_mul(size_of::<PoolMember>() as u64)
        .ok_or_else(plan_overflow)?;
    let environments = u64::from(dimensions.environment_count())
        .checked_mul(u64::from(dimensions.pc()))
        .and_then(|value| value.checked_mul(4))
        .ok_or_else(plan_overflow)?;
    let pool_of = u64::from(dimensions.p())
        .checked_mul(u64::from(dimensions.pc()))
        .and_then(|value| value.checked_mul(4))
        .ok_or_else(plan_overflow)?;
    headers
        .checked_add(members)
        .and_then(|total| total.checked_add(environments))
        .and_then(|total| total.checked_add(pool_of))
        .ok_or_else(plan_overflow)
}

fn plan_overflow() -> ContextError {
    ContextError::LimitExceeded {
        what: "MMC selection bytes",
        value: u64::MAX,
        limit: u64::MAX,
    }
}

#[cfg(test)]
mod tests {
    use super::round_up_100;

    #[test]
    fn goals_round_up_to_a_hundred() {
        assert_eq!(round_up_100(0), Some(0));
        assert_eq!(round_up_100(1), Some(100));
        assert_eq!(round_up_100(100), Some(100));
        assert_eq!(round_up_100(101), Some(200));
        assert!(round_up_100(u64::MAX - 99).is_some());
        assert_eq!(round_up_100(u64::MAX - 98), None);
    }
}
