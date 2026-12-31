// SPDX-License-Identifier: MIT

//! The Metropolis Monte Carlo cycle engine and its 17B construction plans.

use core::mem::size_of;
use std::sync::Arc;

use mocassin_extension::{ExtensionCycleFacts, ExtensionSession};
use mocassin_types::{ParameterizedModel, ParticleId, SimulationKind, SolverJobFlags, StateCode};

use crate::context::{
    CancelProbe, ContextError, ContextOrigin, EnvId, PoolMember, SelectionPool, SelectionPools,
    SimulationContext, pool_shape,
};
use crate::energy::{EnergyEngine, acceptance_exponential};

use super::break_check::{BreakCheck, BreakStatus, BreakWarnings};
use super::error::MmcError;
use super::extension::initial_mmc_facts;
use super::outcome::{MmcCycleOutcome, MmcGoals, MmcOutcome};
use super::resume::{MmcCompletionRule, MmcResumePhase, MmcResumeState};
use super::rules::MmcRuleIndex;
use super::selection;
use super::statistics::MmcStatistics;

/// The immutable run settings copied from the job at construction.
#[derive(Clone, Copy, Debug)]
pub(super) struct MmcRunSettings {
    pub(super) no_saving: bool,
    pub(super) write_out_count: u32,
    pub(super) time_limit_s: Option<u64>,
    pub(super) min_success_rate: Option<f64>,
}

/// The options of one MMC engine construction.
///
/// The caps and the zero-energy floor are consumed by 17B's break-check/sample plans; 17A validates them so a
/// bad option is rejected at construction and the 17B plan cannot inherit an invalid value. `resume` must be
/// present exactly when the context origin is `Resumed`.
pub struct MmcOptions<'a> {
    /// Maximum number of emitted energy samples; must be positive.
    pub max_energy_samples: u64,
    /// Maximum break-check ring length in accepted swaps; must be positive.
    pub max_break_window_mcs: u64,
    /// Lattice-energy floor below which the break check is skipped; finite and non-negative, 0 disables.
    pub zero_energy_floor_ev: f64,
    /// The solver-side MMC resume payload; required for a `Resumed` context and absent for a fresh one.
    pub resume: Option<MmcResumeState>,
    /// Completion rule for a completed `.mcs` state relative to the MMC target.
    pub completion_rule: MmcCompletionRule,
    /// Optional extension session; `None` skips all extension hook work.
    pub extensions: Option<&'a mut ExtensionSession>,
}

impl Default for MmcOptions<'_> {
    fn default() -> Self {
        Self {
            max_energy_samples: 1_000_000,
            max_break_window_mcs: 10_000_000,
            zero_energy_floor_ev: 1e-12,
            resume: None,
            completion_rule: MmcCompletionRule::Normal,
            extensions: None,
        }
    }
}

/// The Metropolis Monte Carlo cycle and run engine over one MMC simulation context.
///
/// The engine owns the MMC selection pool, the active-MMC rule index, the run settings, the break check, and
/// the statistics. `run_cycle` is the deterministic cycle; `run` owns blocks, aborts, progress, samples, and
/// state writes.
pub struct MmcEngine<'a> {
    pub(super) ctx: &'a mut SimulationContext,
    pub(super) model: Arc<ParameterizedModel>,
    pub(super) rules: MmcRuleIndex,
    pub(super) selection: SelectionPools,
    pub(super) settings: MmcRunSettings,
    pub(super) stats: MmcStatistics,
    pub(super) break_check: Option<BreakCheck>,
    pub(super) pending_break_warnings: BreakWarnings,
    pub(super) break_warnings: u8,
    pub(super) goals: MmcGoals,
    pub(super) terminal_equilibrium: bool,
    pub(super) terminal_zero_selectable: bool,
    pub(super) use_fast_exp: bool,
    pub(super) wall_time_base_s: f64,
    pub(super) resume_phase: Option<MmcResumePhase>,
    pub(super) extensions: Option<&'a mut ExtensionSession>,
    pub(super) extension_facts: ExtensionCycleFacts,
    pub(super) acceptance_scale: f64,
    pub(super) owns_completion: bool,
    pub(super) completion_requested: bool,
    pub(super) pending_save_request: bool,
}

impl core::fmt::Debug for MmcEngine<'_> {
    fn fmt(&self, formatter: &mut core::fmt::Formatter<'_>) -> core::fmt::Result {
        formatter
            .debug_struct("MmcEngine")
            .field("goals", &self.goals)
            .field("acceptance_scale", &self.acceptance_scale)
            .field("owns_completion", &self.owns_completion)
            .finish_non_exhaustive()
    }
}

impl<'a> MmcEngine<'a> {
    /// Builds the engine, its active-MMC rule index, its selection pool, and its goal arithmetic.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a non-MMC context, a resume origin/payload mismatch, a malformed resume payload
    /// (goals, phase, wall time, counters, samples, particle counts, capacity), an invalid option, an invalid
    /// active direction/rule, a zero mobile/target, a goal overflow, an over-cap pool plan, or a zero selectable
    /// count.
    pub fn new(ctx: &'a mut SimulationContext, options: MmcOptions<'a>) -> Result<Self, MmcError> {
        if ctx.kind != SimulationKind::Mmc {
            return Err(ContextError::InvalidInput {
                what: "MMC engine",
                detail: "the context is not an MMC simulation".to_owned(),
            }
            .into());
        }
        let resumed = ctx.origin == ContextOrigin::Resumed;
        if resumed != options.resume.is_some() {
            return Err(ContextError::ResumeMismatch {
                what: "resume presence",
            }
            .into());
        }
        validate_options(&options)?;
        let completion_rule = options.completion_rule;
        if resumed
            && !super::lattice_counts_match_particles(
                ctx.lattice.particles(),
                &ctx.job.lattice.particles,
                ctx.dimensions.pc(),
            )
        {
            return Err(ContextError::ResumeMismatch {
                what: "particle counts",
            }
            .into());
        }

        // The original fixes `NumberOfMobiles` once from the job's initial lattice; MMC goals, sampling
        // intervals, and the break-check window use that count rather than the resumed/swapped lattice.
        let mobile_count = u64::from(crate::context::mobility::initial_mobile_count(&ctx.job)?);
        let goals = MmcGoals::for_mmc(ctx.job.settings.target_mcsp, mobile_count)?;
        let break_check = build_break_check(ctx, mobile_count, &options)?;
        if let Some(resume) = &options.resume {
            validate_resume(ctx, goals, resume, break_check.is_some(), completion_rule)?;
        }
        let settings = MmcRunSettings {
            no_saving: ctx.job.settings.flags.contains(SolverJobFlags::NO_SAVING),
            write_out_count: ctx.job.settings.write_out_count,
            time_limit_s: ctx.job.settings.time_limit_s,
            min_success_rate: ctx.job.settings.min_success_rate,
        };
        let stats = match &options.resume {
            Some(resume) => MmcStatistics::resumed(
                &ctx.counters.per_particle,
                ctx.counters.cycles,
                ctx.counters.mcs,
                ctx.lattice_energy_ev,
                goals.target_mcs,
                goals.cycles_per_block,
                mobile_count,
                ctx.job.settings.result_sample_mcsp,
                options.max_energy_samples,
                &resume.energy_samples,
            )?,
            None => MmcStatistics::new(
                goals.target_mcs,
                goals.cycles_per_block,
                mobile_count,
                ctx.job.settings.result_sample_mcsp,
                options.max_energy_samples,
            )?,
        };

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

        let use_fast_exp = ctx
            .job
            .settings
            .flags
            .contains(SolverJobFlags::USE_FAST_EXP);
        let resume_phase = options.resume.as_ref().map(|resume| resume.phase);
        let wall_time_base_s = options
            .resume
            .as_ref()
            .map_or(0.0, |resume| resume.wall_time_s);
        let terminal_equilibrium = matches!(resume_phase, Some(MmcResumePhase::Equilibrium));
        let extension_facts = initial_mmc_facts(ctx);

        Ok(Self {
            ctx,
            model,
            rules,
            selection,
            settings,
            stats,
            break_check,
            pending_break_warnings: BreakWarnings::default(),
            break_warnings: 0,
            goals,
            terminal_equilibrium,
            terminal_zero_selectable: false,
            use_fast_exp,
            wall_time_base_s,
            resume_phase,
            extensions: options.extensions,
            extension_facts,
            acceptance_scale: 1.0,
            owns_completion: false,
            completion_requested: false,
            pending_save_request: false,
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

    /// Returns the live MMC statistics and energy samples.
    #[must_use]
    pub fn statistics(&self) -> &MmcStatistics {
        &self.stats
    }

    /// Returns `true` when the equilibrium break check has fired.
    #[must_use]
    pub const fn equilibrium_reached(&self) -> bool {
        self.terminal_equilibrium
    }

    /// Returns the number of one-time break-guard warnings emitted by `run` (0-2).
    #[must_use]
    pub const fn break_warnings(&self) -> u8 {
        self.break_warnings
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

        let scaled = delta_kt * self.acceptance_scale;
        if !scaled.is_finite() {
            return Err(ContextError::NonFiniteFactor {
                what: "MMC acceptance scale",
            }
            .into());
        }
        let accepted = if scaled <= 0.0 {
            true
        } else {
            let probability = acceptance_exponential(scaled, self.use_fast_exp);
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
            if !self.ctx.lattice_energy_ev.is_finite() {
                return Err(MmcError::Invariant {
                    what: "MMC lattice energy",
                });
            }
            self.bump_counter(particle0, MmcCycleOutcome::Accepted)?;
            self.stats.record_accepted_delta(delta_ev);
            if let Some(check) = &mut self.break_check {
                let lattice_energy_ev = self.ctx.lattice_energy_ev;
                let status = check.record(delta_ev, lattice_energy_ev);
                self.pending_break_warnings = self
                    .pending_break_warnings
                    .union(check.take_pending_warnings());
                match status {
                    BreakStatus::NonFinite => {
                        return Err(MmcError::Invariant {
                            what: "MMC break energy",
                        });
                    }
                    BreakStatus::Checked {
                        equilibrium: true, ..
                    } => {
                        self.terminal_equilibrium = true;
                    }
                    _ => {}
                }
            }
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
        self.stats.record_cycle(kind);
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

fn validate_resume(
    ctx: &SimulationContext,
    goals: MmcGoals,
    resume: &MmcResumeState,
    break_check_enabled: bool,
    completion_rule: MmcCompletionRule,
) -> Result<(), ContextError> {
    let mismatch = |what: &'static str| ContextError::ResumeMismatch { what };
    if resume.goals != goals {
        return Err(mismatch("goal"));
    }
    match resume.phase {
        MmcResumePhase::Completed => {
            if ctx.counters.mcs < goals.target_mcs && completion_rule == MmcCompletionRule::Normal {
                return Err(mismatch("phase"));
            }
        }
        MmcResumePhase::Equilibrium => {
            if ctx.counters.mcs >= goals.target_mcs || !break_check_enabled {
                return Err(mismatch("phase"));
            }
        }
        MmcResumePhase::Run => {}
    }
    if !resume.wall_time_s.is_finite() || resume.wall_time_s < 0.0 {
        return Err(mismatch("wall time"));
    }
    super::validate_counters(
        &ctx.counters.per_particle,
        ctx.counters.cycles,
        ctx.counters.mcs,
    )
    .map_err(|_| mismatch("counters"))?;
    super::validate_samples(&resume.energy_samples, ctx.counters.mcs)
        .map_err(|_| mismatch("energy samples"))?;
    Ok(())
}

fn build_break_check(
    ctx: &SimulationContext,
    mobile_count: u64,
    options: &MmcOptions,
) -> Result<Option<BreakCheck>, ContextError> {
    let Some(tolerance) = ctx.job.settings.break_tolerance else {
        return Ok(None);
    };
    if !tolerance.is_finite() || tolerance < 0.0 {
        return Err(ContextError::InvalidInput {
            what: "break_tolerance",
            detail: "the break tolerance must be finite and non-negative".to_owned(),
        });
    }
    if tolerance == 0.0 {
        return Ok(None);
    }
    let length =
        ctx.job
            .settings
            .break_sample_length_mcsp
            .ok_or_else(|| ContextError::InvalidInput {
                what: "MMC break window",
                detail: "break_sample_length_mcsp must be positive when break_tolerance is set"
                    .to_owned(),
            })?;
    if length == 0 {
        return Err(ContextError::InvalidInput {
            what: "MMC break window",
            detail: "break_sample_length_mcsp must be positive when break_tolerance is set"
                .to_owned(),
        });
    }
    let window = length.checked_mul(mobile_count).ok_or_else(goal_overflow)?;
    let interval_mcsp = ctx.job.settings.break_sample_interval_mcsp.unwrap_or(0);
    let interval = interval_mcsp
        .checked_mul(mobile_count)
        .ok_or_else(goal_overflow)?;
    BreakCheck::new(
        tolerance,
        window,
        interval,
        options.zero_energy_floor_ev,
        options.max_break_window_mcs,
    )
    .map(Some)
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
    use super::MmcGoals;

    #[test]
    fn goals_round_up_to_a_hundred() {
        assert_eq!(MmcGoals::for_mmc(1, 1).expect("goals").target_mcs, 100);
        assert_eq!(MmcGoals::for_mmc(1, 2).expect("goals").target_mcs, 100);
        assert_eq!(MmcGoals::for_mmc(1, 101).expect("goals").target_mcs, 200);
        assert!(MmcGoals::for_mmc(1, u64::MAX).is_err());
        assert!(MmcGoals::for_mmc(0, 1).is_err());
        assert!(MmcGoals::for_mmc(1, 0).is_err());
    }
}
