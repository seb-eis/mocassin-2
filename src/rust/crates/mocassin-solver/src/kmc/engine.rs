// SPDX-License-Identifier: MIT

//! The KMC engine and its single-cycle state machine.

use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use mocassin_extension::{
    ExtensionCycleFacts, ExtensionCycleOutcome, ExtensionError, ExtensionPhase, ExtensionSession,
    ExtensionSimulationKind,
};
use mocassin_rng::RngStateV1;
use mocassin_types::{
    JumpDirection, JumpRule, ParameterizedModel, ParticleId, RuleId, SimulationKind,
    SolverJobFlags, StateCode,
};

use crate::context::{
    ContextError, ContextOrigin, EnvId, ParticleCounters, ResumePhase, SimulationContext,
};
use crate::energy::{
    EnergyEngine, MAX_PATH_NODES, TransitionEnergies, acceptance_exponential, resolve_rule_path,
};
use crate::extension::{KmcHostState, initial_kmc_facts};

use super::error::KmcError;
use super::outcome::{
    CycleOutcome, KmcAbort, KmcGoals, KmcOutcome, KmcPhase, KmcSummary, SelectedJump,
};
use super::progress::{KmcProgress, KmcStatisticsSnapshot, ProgressSink};
use super::resume::{self, KmcResumeState};
use super::rules::RuleIndex;
use super::selection::draw_selection;
use super::sink::{StatePhase, StateSink, StateSnapshot};
use super::statistics::{JUMP_HISTOGRAM_BINS, StatisticsCollector};
use super::trace::{CycleTrace, TraceSink};
use crate::clock::Clock;
use crate::write_targets::TargetCursor;

const NO_GLOBAL_TRACKER: u8 = 0xFF;

/// The immutable run settings copied from the job at construction.
#[derive(Clone, Copy, Debug)]
struct KmcRunSettings {
    use_prerun: bool,
    no_saving: bool,
    write_out_count: u32,
    time_limit_s: Option<u64>,
    min_success_rate: Option<f64>,
}

/// The options of one KMC engine construction.
///
/// The job flags force the frequency pre-check off (`deterministic`) and jump logging off (`noJumpLogging`) even
/// when the option says otherwise. `resume` must be present exactly when the context origin is `Resumed`.
pub struct KmcOptions<'a> {
    /// Run the frequency pre-check. Default true; forced false by the `deterministic` job flag.
    pub frequency_precheck: bool,
    /// Allocate and record jump histograms. Default true; forced false by the `noJumpLogging` job flag.
    pub jump_logging: bool,
    /// The histogram upper edge in electronvolts; default 5.0 and required finite and positive.
    pub jump_log_max_ev: f64,
    /// The live-statistics byte cap; default 256 MiB.
    pub max_statistics_bytes: u64,
    /// An optional per-cycle trace sink; off by default and never production output.
    pub trace: Option<&'a mut dyn TraceSink>,
    /// The solver-side resume payload; required for a `Resumed` context and absent for a fresh one.
    pub resume: Option<KmcResumeState>,
    /// Optional extension session; `None` skips all extension hook work.
    pub extensions: Option<&'a mut ExtensionSession>,
}

impl Default for KmcOptions<'_> {
    fn default() -> Self {
        Self {
            frequency_precheck: true,
            jump_logging: true,
            jump_log_max_ev: 5.0,
            max_statistics_bytes: 256 * 1024 * 1024,
            trace: None,
            resume: None,
            extensions: None,
        }
    }
}

/// The kinetic Monte Carlo cycle engine over one simulation context.
///
/// The engine clones the context's `Arc<ParameterizedModel>` once so rule and direction data can be read while
/// `EnergyEngine::new(&mut *ctx)` takes the one mutable context borrow. No struct holds both the context and an
/// `EnergyEngine`.
pub struct KmcEngine<'a> {
    ctx: &'a mut SimulationContext,
    model: Arc<ParameterizedModel>,
    rules: RuleIndex,
    stats: StatisticsCollector,
    goals: KmcGoals,
    settings: KmcRunSettings,
    start_phase: KmcPhase,
    resume_phase: Option<ResumePhase>,
    already_completed: bool,
    wall_time_base_s: f64,
    time_sum: f64,
    time_compensation: f64,
    trace: Option<&'a mut dyn TraceSink>,
    terminal_zero_selectable: bool,
    frequency_precheck: bool,
    use_fast_exp: bool,
    extensions: Option<&'a mut ExtensionSession>,
    extension_facts: ExtensionCycleFacts,
    current_phase: KmcPhase,
    pending_save_request: bool,
}

impl<'a> KmcEngine<'a> {
    /// Builds the engine, its rule index, and its live statistics.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a non-KMC context, a resume origin/payload mismatch or malformed resume payload, an
    /// invalid rule index/tracker order, an invalid statistics option, an over-cap live-statistics plan, or a
    /// zero selectable count at construction; exit 13 for an invalid recomputed time step.
    pub fn new(ctx: &'a mut SimulationContext, options: KmcOptions<'a>) -> Result<Self, KmcError> {
        let KmcOptions {
            frequency_precheck: option_frequency,
            jump_logging: option_jump_logging,
            jump_log_max_ev,
            max_statistics_bytes,
            trace,
            resume,
            extensions,
        } = options;

        if ctx.kind != SimulationKind::Kmc {
            return Err(ContextError::InvalidInput {
                what: "KMC engine",
                detail: "the context is not a KMC simulation".to_owned(),
            }
            .into());
        }
        let resumed = ctx.origin == ContextOrigin::Resumed;
        if resumed != resume.is_some() {
            return Err(ContextError::ResumeMismatch {
                what: "resume presence",
            }
            .into());
        }

        let model = Arc::clone(&ctx.job.model);
        let flags = ctx.job.settings.flags;
        let frequency_precheck = option_frequency && !flags.contains(SolverJobFlags::DETERMINISTIC);
        let jump_logging = option_jump_logging && !flags.contains(SolverJobFlags::NO_JUMP_LOGGING);
        let use_fast_exp = flags.contains(SolverJobFlags::USE_FAST_EXP);
        let settings = KmcRunSettings {
            use_prerun: flags.contains(SolverJobFlags::USE_PRERUN)
                && ctx.job.settings.pre_run_mcsp > 0,
            no_saving: flags.contains(SolverJobFlags::NO_SAVING),
            write_out_count: ctx.job.settings.write_out_count,
            time_limit_s: ctx.job.settings.time_limit_s,
            min_success_rate: ctx.job.settings.min_success_rate,
        };
        let mut goals = compute_goals(ctx, &settings)?;

        let rules = RuleIndex::build(ctx, &model)?;
        validate_jump_log_max_ev(jump_log_max_ev)?;
        let resume_plan = match resume.as_ref() {
            Some(payload) => Some(resume::validate(
                ctx,
                payload,
                &goals,
                jump_logging,
                jump_log_max_ev,
            )?),
            None => None,
        };
        let mut stats =
            StatisticsCollector::new(ctx, jump_logging, jump_log_max_ev, max_statistics_bytes)?;

        let (start_phase, resume_phase, already_completed, wall_time_base_s) =
            if let Some(plan) = resume_plan {
                resume::restore(ctx, &mut stats, resume.as_ref().expect("validated payload"));
                goals.total = plan.total;
                (
                    plan.start_phase,
                    Some(plan.resume_phase),
                    plan.already_completed,
                    plan.wall_time_s,
                )
            } else {
                let phase = if goals.pre_run > 0 {
                    KmcPhase::Prerun
                } else {
                    KmcPhase::Main
                };
                (phase, None, false, 0.0)
            };

        let time_sum = ctx.time_s;
        let extension_facts = initial_kmc_facts(ctx);
        let mut engine = Self {
            ctx,
            model,
            rules,
            stats,
            goals,
            settings,
            start_phase,
            resume_phase,
            already_completed,
            wall_time_base_s,
            time_sum,
            time_compensation: 0.0,
            trace,
            terminal_zero_selectable: false,
            frequency_precheck,
            use_fast_exp,
            extensions,
            extension_facts,
            current_phase: start_phase,
            pending_save_request: false,
        };
        engine.refresh_dt()?;
        Ok(engine)
    }

    /// Returns the borrowed simulation context.
    #[must_use]
    pub fn context(&self) -> &SimulationContext {
        self.ctx
    }

    /// Returns the live tracker values and jump histograms.
    #[must_use]
    pub fn statistics(&self) -> &StatisticsCollector {
        &self.stats
    }

    /// Returns the effective cumulative goals of this run.
    #[must_use]
    pub const fn goals(&self) -> KmcGoals {
        self.goals
    }

    /// Runs the pre-run and main loop, writing state, progress, and extension hooks through the supplied seams.
    ///
    /// # Errors
    ///
    /// A context data/numerical error or an engine invariant stops the run with its own exit code and attempts
    /// one final `"error"` state write. An extension error/panic/non-zero return stops with exit 17 and attempts
    /// one final `"error"` state write when saving is possible. A sink failure stops the run with exit 16 and is
    /// never retried. A completed run, a configured limit, and cancellation are normal summaries, not errors.
    pub fn run(
        &mut self,
        cancel: &AtomicBool,
        progress: &mut dyn ProgressSink,
        state_sink: &mut dyn StateSink,
        clock: &dyn Clock,
    ) -> Result<KmcSummary, KmcError> {
        let result = self.run_inner(cancel, progress, state_sink, clock);
        if result.is_err() {
            let phase = self.current_phase;
            if let Err(error) = self.finalize_extensions(phase) {
                tracing::warn!(error = %error, "extension finalize failed on error path");
            }
        }
        result
    }

    fn run_inner(
        &mut self,
        cancel: &AtomicBool,
        progress: &mut dyn ProgressSink,
        state_sink: &mut dyn StateSink,
        clock: &dyn Clock,
    ) -> Result<KmcSummary, KmcError> {
        if self.ctx.kind != SimulationKind::Kmc {
            return Err(ContextError::InvalidInput {
                what: "KMC run",
                detail: "the context is not a KMC simulation".to_owned(),
            }
            .into());
        }
        self.current_phase = self.start_phase;

        let wall_start = clock.elapsed();
        let mut block_start = wall_start;
        let entry_boundary = Boundary::new(
            wall_start,
            wall_start,
            block_start,
            self.ctx.counters.mcs,
            self.ctx.counters.cycles,
            self.wall_time_base_s,
        );
        let mut last_boundary = entry_boundary;
        let mut final_written = false;

        if self.already_completed {
            return self.entry_completed(
                KmcAbort::AlreadyCompleted,
                entry_boundary,
                state_sink,
                progress,
            );
        }
        if self.resume_phase == Some(ResumePhase::Run) && self.ctx.counters.mcs >= self.goals.total
        {
            return self.entry_completed(
                KmcAbort::AlreadyCompleted,
                entry_boundary,
                state_sink,
                progress,
            );
        }
        if self.resume_phase.is_none()
            && self.start_phase == KmcPhase::Main
            && self.ctx.counters.mcs >= self.goals.total
        {
            // Preserve the slice-2 defensive entry: only the fresh zero-length case is `Completed`; a
            // directly seeded fresh context at/above its total is `AlreadyCompleted` with no write.
            let abort = if self.goals.total == 0 && self.ctx.counters.mcs == 0 {
                KmcAbort::Completed
            } else {
                KmcAbort::AlreadyCompleted
            };
            return self.entry_completed(abort, entry_boundary, state_sink, progress);
        }

        let mut extensions_initialized = false;
        if self.start_phase == KmcPhase::Prerun {
            if self.ctx.counters.mcs >= self.goals.pre_run {
                last_boundary = entry_boundary;
                if let Err(error) = self.reset_pre_run() {
                    return self.cycle_error(
                        error,
                        KmcPhase::Prerun,
                        state_sink,
                        entry_boundary.elapsed_s,
                    );
                }
                self.current_phase = KmcPhase::Main;
            } else {
                self.current_phase = KmcPhase::Prerun;
                if let Err(error) = self.initialize_extensions(KmcPhase::Prerun) {
                    let wall_time = self.wall_time_since(clock, wall_start);
                    return self.extension_error(error, KmcPhase::Prerun, state_sink, wall_time);
                }
                extensions_initialized = true;
                let chunk = self.goals.pre_run.saturating_div(100).max(1);
                loop {
                    for _ in 0..chunk {
                        if let Err(error) = self.invoke_before_cycle(KmcPhase::Prerun) {
                            let wall_time = self.wall_time_since(clock, wall_start);
                            return self.extension_error(
                                error,
                                KmcPhase::Prerun,
                                state_sink,
                                wall_time,
                            );
                        }
                        match self.run_cycle() {
                            Ok(outcome) => {
                                self.observe_raw_max(&outcome);
                                if self.extensions.is_some() {
                                    self.update_extension_facts(&outcome);
                                    let facts = self.extension_facts;
                                    if let Err(error) =
                                        self.invoke_after_cycle(KmcPhase::Prerun, facts)
                                    {
                                        let wall_time = self.wall_time_since(clock, wall_start);
                                        return self.extension_error(
                                            error,
                                            KmcPhase::Prerun,
                                            state_sink,
                                            wall_time,
                                        );
                                    }
                                }
                            }
                            Err(error) => {
                                let error_boundary = Boundary::new(
                                    clock.elapsed(),
                                    wall_start,
                                    block_start,
                                    self.ctx.counters.mcs,
                                    self.ctx.counters.cycles,
                                    self.wall_time_base_s,
                                );
                                return self.cycle_error(
                                    error,
                                    KmcPhase::Prerun,
                                    state_sink,
                                    error_boundary.elapsed_s,
                                );
                            }
                        }
                    }

                    let now = clock.elapsed();
                    let boundary = Boundary::new(
                        now,
                        wall_start,
                        block_start,
                        self.ctx.counters.mcs,
                        self.ctx.counters.cycles,
                        self.wall_time_base_s,
                    );
                    block_start = now;
                    last_boundary = boundary;
                    if let Err(error) = self.invoke_before_block(KmcPhase::Prerun) {
                        return self.extension_error(
                            error,
                            KmcPhase::Prerun,
                            state_sink,
                            boundary.elapsed_s,
                        );
                    }
                    if let Err(error) = self.recompute_normalization() {
                        return self.cycle_error(
                            error,
                            KmcPhase::Prerun,
                            state_sink,
                            boundary.elapsed_s,
                        );
                    }
                    if !self.settings.no_saving {
                        self.write_state(
                            state_sink,
                            StatePhase::Prerun,
                            "prerun",
                            false,
                            boundary.elapsed_s,
                        )?;
                    }
                    // The pre-run per-chunk checkpoint satisfies any save request at this boundary.
                    self.pending_save_request = false;
                    let progress_value =
                        self.progress(KmcPhase::Prerun, self.goals.pre_run, boundary);
                    progress.on_progress(&progress_value);
                    progress.on_statistics(KmcStatisticsSnapshot {
                        progress: &progress_value,
                        context: &*self.ctx,
                        statistics: &self.stats,
                    });

                    if cancel.load(Ordering::Relaxed) {
                        return self.finish(
                            KmcAbort::Cancelled,
                            KmcPhase::Prerun,
                            boundary,
                            state_sink,
                            progress,
                            &mut final_written,
                        );
                    }
                    if self.ctx.counters.mcs >= self.goals.pre_run {
                        if let Err(error) = self.reset_pre_run() {
                            return self.cycle_error(
                                error,
                                KmcPhase::Prerun,
                                state_sink,
                                boundary.elapsed_s,
                            );
                        }
                        self.current_phase = KmcPhase::Main;
                        if let Err(error) = self.invoke_after_block(KmcPhase::Main) {
                            return self.extension_error(
                                error,
                                KmcPhase::Main,
                                state_sink,
                                boundary.elapsed_s,
                            );
                        }
                        break;
                    }
                    if self.time_limit_triggered(boundary) {
                        return self.finish(
                            KmcAbort::TimeLimit,
                            KmcPhase::Prerun,
                            boundary,
                            state_sink,
                            progress,
                            &mut final_written,
                        );
                    }
                    if self.rate_limit_triggered(boundary) {
                        return self.finish(
                            KmcAbort::RateLimit,
                            KmcPhase::Prerun,
                            boundary,
                            state_sink,
                            progress,
                            &mut final_written,
                        );
                    }
                    if let Err(error) = self.invoke_after_block(KmcPhase::Prerun) {
                        return self.extension_error(
                            error,
                            KmcPhase::Prerun,
                            state_sink,
                            boundary.elapsed_s,
                        );
                    }
                }
            }
        }

        if !extensions_initialized {
            self.current_phase = KmcPhase::Main;
            if let Err(error) = self.initialize_extensions(KmcPhase::Main) {
                let wall_time = self.wall_time_since(clock, wall_start);
                return self.extension_error(error, KmcPhase::Main, state_sink, wall_time);
            }
        }

        // The cursor skips targets already reached by the pre-run overshoot.
        let mut targets = TargetCursor::new(
            self.goals.pre_run,
            self.goals.total,
            self.settings.write_out_count,
            self.ctx.counters.mcs,
        );
        if self.ctx.counters.mcs >= self.goals.total {
            return self.finish(
                KmcAbort::Completed,
                KmcPhase::Main,
                last_boundary,
                state_sink,
                progress,
                &mut final_written,
            );
        }

        loop {
            for _ in 0..self.goals.cycles_per_block {
                if let Err(error) = self.invoke_before_cycle(KmcPhase::Main) {
                    let wall_time = self.wall_time_since(clock, wall_start);
                    return self.extension_error(error, KmcPhase::Main, state_sink, wall_time);
                }
                match self.run_cycle() {
                    Ok(outcome) => {
                        if self.extensions.is_some() {
                            self.update_extension_facts(&outcome);
                            let facts = self.extension_facts;
                            if let Err(error) = self.invoke_after_cycle(KmcPhase::Main, facts) {
                                let wall_time = self.wall_time_since(clock, wall_start);
                                return self.extension_error(
                                    error,
                                    KmcPhase::Main,
                                    state_sink,
                                    wall_time,
                                );
                            }
                        }
                    }
                    Err(error) => {
                        let error_boundary = Boundary::new(
                            clock.elapsed(),
                            wall_start,
                            block_start,
                            self.ctx.counters.mcs,
                            self.ctx.counters.cycles,
                            self.wall_time_base_s,
                        );
                        return self.cycle_error(
                            error,
                            KmcPhase::Main,
                            state_sink,
                            error_boundary.elapsed_s,
                        );
                    }
                }
            }

            let now = clock.elapsed();
            let boundary = Boundary::new(
                now,
                wall_start,
                block_start,
                self.ctx.counters.mcs,
                self.ctx.counters.cycles,
                self.wall_time_base_s,
            );
            block_start = now;
            if let Err(error) = self.invoke_before_block(KmcPhase::Main) {
                return self.extension_error(error, KmcPhase::Main, state_sink, boundary.elapsed_s);
            }
            while targets.next(self.ctx.counters.mcs).is_some() {
                if !self.settings.no_saving {
                    self.write_state(
                        state_sink,
                        StatePhase::Main,
                        "running",
                        false,
                        boundary.elapsed_s,
                    )?;
                }
            }
            if self.pending_save_request {
                self.pending_save_request = false;
                if !self.settings.no_saving {
                    self.write_state(
                        state_sink,
                        StatePhase::Main,
                        "running",
                        false,
                        boundary.elapsed_s,
                    )?;
                }
            }
            let progress_value = self.progress(KmcPhase::Main, self.goals.total, boundary);
            progress.on_progress(&progress_value);
            progress.on_statistics(KmcStatisticsSnapshot {
                progress: &progress_value,
                context: &*self.ctx,
                statistics: &self.stats,
            });

            if cancel.load(Ordering::Relaxed) {
                return self.finish(
                    KmcAbort::Cancelled,
                    KmcPhase::Main,
                    boundary,
                    state_sink,
                    progress,
                    &mut final_written,
                );
            }
            if self.ctx.counters.mcs >= self.goals.total {
                return self.finish(
                    KmcAbort::Completed,
                    KmcPhase::Main,
                    boundary,
                    state_sink,
                    progress,
                    &mut final_written,
                );
            }
            if self.time_limit_triggered(boundary) {
                return self.finish(
                    KmcAbort::TimeLimit,
                    KmcPhase::Main,
                    boundary,
                    state_sink,
                    progress,
                    &mut final_written,
                );
            }
            if self.rate_limit_triggered(boundary) {
                return self.finish(
                    KmcAbort::RateLimit,
                    KmcPhase::Main,
                    boundary,
                    state_sink,
                    progress,
                    &mut final_written,
                );
            }
            if let Err(error) = self.invoke_after_block(KmcPhase::Main) {
                return self.extension_error(error, KmcPhase::Main, state_sink, boundary.elapsed_s);
            }
        }
    }

    fn extension_goal(&self, phase: KmcPhase) -> u64 {
        match phase {
            KmcPhase::Prerun => self.goals.pre_run,
            KmcPhase::Main => self.goals.total,
        }
    }

    fn wall_time_since(&self, clock: &dyn Clock, wall_start: Duration) -> f64 {
        let now = clock.elapsed();
        self.wall_time_base_s + now.saturating_sub(wall_start).as_secs_f64()
    }

    fn initialize_extensions(&mut self, phase: KmcPhase) -> Result<(), ExtensionError> {
        if self.extensions.is_none() {
            return Ok(());
        }
        let goal = self.extension_goal(phase);
        let saving = !self.settings.no_saving;
        let facts = self.extension_facts;
        let (result, save) = {
            let Some(session) = self.extensions.as_deref_mut() else {
                return Ok(());
            };
            let (metadata, runner) = session.parts();
            let mut host = KmcHostState::new(
                &*self.ctx,
                metadata,
                extension_phase(phase),
                goal,
                saving,
                facts,
            );
            let result = runner.initialize(&mut host);
            (result, host.save_requested())
        };
        if save {
            self.pending_save_request = true;
        }
        result
    }

    fn invoke_before_cycle(&mut self, phase: KmcPhase) -> Result<(), ExtensionError> {
        if self.extensions.is_none() {
            return Ok(());
        }
        let goal = self.extension_goal(phase);
        let saving = !self.settings.no_saving;
        let facts = self.extension_facts;
        let (result, save) = {
            let Some(session) = self.extensions.as_deref_mut() else {
                return Ok(());
            };
            let (metadata, runner) = session.parts();
            let mut host = KmcHostState::new(
                &*self.ctx,
                metadata,
                extension_phase(phase),
                goal,
                saving,
                facts,
            );
            let result = runner.before_cycle(&mut host);
            (result, host.save_requested())
        };
        if save {
            self.pending_save_request = true;
        }
        result
    }

    fn invoke_after_cycle(
        &mut self,
        phase: KmcPhase,
        hook_facts: ExtensionCycleFacts,
    ) -> Result<(), ExtensionError> {
        if self.extensions.is_none() {
            return Ok(());
        }
        let goal = self.extension_goal(phase);
        let saving = !self.settings.no_saving;
        let (result, save) = {
            let Some(session) = self.extensions.as_deref_mut() else {
                return Ok(());
            };
            let (metadata, runner) = session.parts();
            let mut host = KmcHostState::new(
                &*self.ctx,
                metadata,
                extension_phase(phase),
                goal,
                saving,
                hook_facts,
            );
            let result = runner.after_cycle(&mut host, &hook_facts);
            (result, host.save_requested())
        };
        if save {
            self.pending_save_request = true;
        }
        result
    }

    fn invoke_before_block(&mut self, phase: KmcPhase) -> Result<(), ExtensionError> {
        if self.extensions.is_none() {
            return Ok(());
        }
        let goal = self.extension_goal(phase);
        let saving = !self.settings.no_saving;
        let facts = self.extension_facts;
        let (result, save) = {
            let Some(session) = self.extensions.as_deref_mut() else {
                return Ok(());
            };
            let (metadata, runner) = session.parts();
            let mut host = KmcHostState::new(
                &*self.ctx,
                metadata,
                extension_phase(phase),
                goal,
                saving,
                facts,
            );
            let result = runner.before_block(&mut host);
            (result, host.save_requested())
        };
        if save {
            self.pending_save_request = true;
        }
        result
    }

    fn invoke_after_block(&mut self, phase: KmcPhase) -> Result<(), ExtensionError> {
        if self.extensions.is_none() {
            return Ok(());
        }
        let goal = self.extension_goal(phase);
        let saving = !self.settings.no_saving;
        let facts = self.extension_facts;
        let (result, save) = {
            let Some(session) = self.extensions.as_deref_mut() else {
                return Ok(());
            };
            let (metadata, runner) = session.parts();
            let mut host = KmcHostState::new(
                &*self.ctx,
                metadata,
                extension_phase(phase),
                goal,
                saving,
                facts,
            );
            let result = runner.after_block(&mut host);
            (result, host.save_requested())
        };
        if save {
            self.pending_save_request = true;
        }
        result
    }

    fn finalize_extensions(&mut self, phase: KmcPhase) -> Result<(), ExtensionError> {
        if self.extensions.is_none() {
            return Ok(());
        }
        let goal = self.extension_goal(phase);
        let saving = !self.settings.no_saving;
        let facts = self.extension_facts;
        {
            let Some(session) = self.extensions.as_deref_mut() else {
                return Ok(());
            };
            let (metadata, runner) = session.parts();
            let mut host = KmcHostState::new(
                &*self.ctx,
                metadata,
                extension_phase(phase),
                goal,
                saving,
                facts,
            );
            runner.finalize(&mut host)
        }
    }

    fn update_extension_facts(&mut self, outcome: &KmcOutcome) {
        let mapped = match outcome.kind {
            CycleOutcome::Accepted => ExtensionCycleOutcome::Accepted,
            CycleOutcome::Rejected => ExtensionCycleOutcome::Rejected,
            CycleOutcome::Skipped => ExtensionCycleOutcome::Skipped,
            CycleOutcome::SiteBlocked => ExtensionCycleOutcome::SiteBlocked,
            CycleOutcome::StartUnstable => ExtensionCycleOutcome::StartUnstable,
            CycleOutcome::EndUnstable => ExtensionCycleOutcome::EndUnstable,
        };
        self.extension_facts = ExtensionCycleFacts {
            kind: ExtensionSimulationKind::Kmc,
            outcome: mapped,
            has_delta_energy: false,
            delta_energy_ev: 0.0,
            cycles: self.ctx.counters.cycles,
            mcs: self.ctx.counters.mcs,
            lattice_energy_ev: self.ctx.lattice_energy_ev,
        };
    }

    fn write_error_state_best_effort(
        &self,
        state_sink: &mut dyn StateSink,
        phase: KmcPhase,
        wall_time_s: f64,
    ) {
        if self.settings.no_saving {
            return;
        }
        if let Err(error) =
            self.write_state(state_sink, state_phase(phase), "error", true, wall_time_s)
        {
            tracing::warn!(error = %error, "extension error state write failed");
        }
    }

    fn extension_error(
        &mut self,
        error: ExtensionError,
        phase: KmcPhase,
        state_sink: &mut dyn StateSink,
        wall_time_s: f64,
    ) -> Result<KmcSummary, KmcError> {
        if let Err(secondary) = self.finalize_extensions(phase) {
            tracing::warn!(error = %secondary, "extension finalize failed after extension error");
        }
        self.write_error_state_best_effort(state_sink, phase, wall_time_s);
        Err(KmcError::Extension(error))
    }

    fn entry_completed(
        &self,
        abort: KmcAbort,
        boundary: Boundary,
        state_sink: &mut dyn StateSink,
        progress: &mut dyn ProgressSink,
    ) -> Result<KmcSummary, KmcError> {
        let mut final_written = false;
        if abort == KmcAbort::Completed && !self.settings.no_saving {
            self.write_state(
                state_sink,
                StatePhase::Main,
                "completed",
                true,
                boundary.elapsed_s,
            )?;
            final_written = true;
        }
        let summary = self.summary(abort, KmcPhase::Main, boundary, final_written);
        progress.on_finish(&summary);
        Ok(summary)
    }

    fn cycle_error(
        &mut self,
        error: KmcError,
        phase: KmcPhase,
        state_sink: &mut dyn StateSink,
        wall_time_s: f64,
    ) -> Result<KmcSummary, KmcError> {
        if let Err(secondary) = self.finalize_extensions(phase) {
            tracing::warn!(error = %secondary, "extension finalize failed after engine error");
        }
        if !self.settings.no_saving {
            self.write_state(state_sink, state_phase(phase), "error", true, wall_time_s)?;
        }
        Err(error)
    }

    fn finish(
        &mut self,
        abort: KmcAbort,
        phase: KmcPhase,
        boundary: Boundary,
        state_sink: &mut dyn StateSink,
        progress: &mut dyn ProgressSink,
        final_written: &mut bool,
    ) -> Result<KmcSummary, KmcError> {
        if let Err(error) = self.finalize_extensions(phase) {
            self.write_error_state_best_effort(state_sink, phase, boundary.elapsed_s);
            return Err(KmcError::Extension(error));
        }
        if !self.settings.no_saving {
            self.write_state(
                state_sink,
                state_phase(phase),
                abort.reason(),
                true,
                boundary.elapsed_s,
            )?;
            *final_written = true;
        }
        let summary = self.summary(abort, phase, boundary, *final_written);
        progress.on_finish(&summary);
        Ok(summary)
    }

    fn summary(
        &self,
        abort: KmcAbort,
        phase: KmcPhase,
        boundary: Boundary,
        final_state_written: bool,
    ) -> KmcSummary {
        KmcSummary {
            abort,
            phase,
            cycles: self.ctx.counters.cycles,
            mcs: self.ctx.counters.mcs,
            simulated_time_s: self.ctx.time_s,
            wall_time_s: boundary.elapsed_s,
            mcs_rate: boundary.mcs_rate,
            cycle_rate: boundary.cycle_rate,
            goals: self.goals,
            k_fix: self.ctx.normalization.k_fix,
            k_auto: self.ctx.normalization.k_auto,
            k_norm: self.ctx.normalization.k_norm,
            raw_max: self.ctx.normalization.raw_max,
            final_state_written,
        }
    }

    fn progress(&self, phase: KmcPhase, goal: u64, boundary: Boundary) -> KmcProgress {
        let eta_s = if boundary.mcs_rate > 0.0 {
            Some((goal as f64 - self.ctx.counters.mcs as f64) / boundary.mcs_rate)
        } else {
            None
        };
        KmcProgress {
            phase,
            mcs: self.ctx.counters.mcs,
            goal,
            cycles: self.ctx.counters.cycles,
            elapsed_s: boundary.elapsed_s,
            simulated_time_s: self.ctx.time_s,
            mcs_rate: boundary.mcs_rate,
            cycle_rate: boundary.cycle_rate,
            eta_s,
            k_norm: self.ctx.normalization.k_norm,
            raw_max: self.ctx.normalization.raw_max,
        }
    }

    fn write_state(
        &self,
        state_sink: &mut dyn StateSink,
        phase: StatePhase,
        abort_reason: &'static str,
        is_final: bool,
        wall_time_s: f64,
    ) -> Result<(), KmcError> {
        state_sink
            .write(StateSnapshot {
                phase,
                abort_reason,
                is_final,
                wall_time_s,
                goals: self.goals,
                context: &*self.ctx,
                statistics: &self.stats,
            })
            .map_err(KmcError::StateSink)
    }

    fn observe_raw_max(&mut self, outcome: &KmcOutcome) {
        let Some(energies) = outcome.energies else {
            return;
        };
        self.ctx.normalization.raw_max = update_raw_max(
            self.ctx.normalization.raw_max,
            energies.barrier_forward,
            energies.barrier_backward,
            self.use_fast_exp,
        );
    }

    fn recompute_normalization(&mut self) -> Result<(), KmcError> {
        let raw_max = self.ctx.normalization.raw_max;
        let k_auto = if raw_max.is_finite() && raw_max > 0.0 {
            1.0 / raw_max
        } else {
            1.0
        };
        let k_fix = self.ctx.normalization.k_fix;
        let k_norm = k_fix * k_auto;
        let k_norm = if k_norm.is_finite() && k_norm > 0.0 {
            k_norm
        } else {
            k_fix
        };
        if !k_norm.is_finite() || k_norm <= 0.0 {
            return Err(ContextError::NonFiniteFactor { what: "K_norm" }.into());
        }
        self.ctx.normalization.k_auto = k_auto;
        self.ctx.normalization.k_norm = k_norm;
        self.refresh_dt()
    }

    fn reset_pre_run(&mut self) -> Result<(), KmcError> {
        let overshoot = self.ctx.counters.mcs.saturating_sub(self.goals.pre_run);
        self.goals.total = self
            .goals
            .initial_total
            .checked_add(overshoot)
            .ok_or_else(|| ContextError::InvalidInput {
                what: "goal overflow",
                detail: "the pre-run overshoot exceeds the cumulative goal capacity".to_owned(),
            })?;
        for counter in &mut self.ctx.counters.per_particle {
            *counter = ParticleCounters::default();
        }
        self.ctx.time_s = 0.0;
        self.time_sum = 0.0;
        self.time_compensation = 0.0;
        self.stats.reset();
        self.terminal_zero_selectable = false;
        self.refresh_dt()
    }

    fn time_limit_triggered(&self, boundary: Boundary) -> bool {
        self.settings.time_limit_s.is_some_and(|limit| {
            boundary.elapsed_s >= 1.0 && boundary.elapsed_s + boundary.batch_s > limit as f64
        })
    }

    fn rate_limit_triggered(&self, boundary: Boundary) -> bool {
        self.settings
            .min_success_rate
            .is_some_and(|rate| rate > 0.0 && boundary.elapsed_s > 0.0 && boundary.mcs_rate < rate)
    }

    /// Runs one deterministic, allocation-free-on-success KMC cycle.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a non-KMC context, a zero selectable count, an invalid rule occupation, or a context
    /// data error; exit 13 for a path/direction/state invariant, a non-finite time step, or a post-commit
    /// normalization failure. A state-application error leaves the context unchanged and returns before any
    /// counter, tracker, histogram, or time update.
    pub fn run_cycle(&mut self) -> Result<KmcOutcome, KmcError> {
        if self.ctx.kind != SimulationKind::Kmc {
            return Err(ContextError::InvalidInput {
                what: "KMC cycle",
                detail: "the context is not a KMC simulation".to_owned(),
            }
            .into());
        }
        if self.terminal_zero_selectable || self.ctx.pools.selectable_jump_count == 0 {
            self.terminal_zero_selectable = true;
            return Err(ContextError::NoSelectableJumps.into());
        }

        let rng_before = if self.trace.is_some() {
            Some(self.ctx.rng.export_state())
        } else {
            None
        };

        let selected = draw_selection(self.ctx)?;
        let dt = self.ctx.normalization.dt;
        if !dt.is_finite() || dt <= 0.0 {
            return Err(KmcError::Invariant { what: "dt" });
        }

        let model = Arc::clone(&self.model);
        let direction = model
            .transitions
            .directions
            .get(selected.direction.get() as usize)
            .ok_or(KmcError::Invariant {
                what: "selected direction",
            })?;
        let length = direction.path.len();
        if length == 0 || length > MAX_PATH_NODES {
            return Err(KmcError::Invariant {
                what: "jump path length",
            });
        }

        let mut path = [EnvId::new(0); MAX_PATH_NODES];
        if self.ctx.resolve_path(selected.env, direction, &mut path) != length {
            return Err(KmcError::Invariant { what: "jump path" });
        }
        let mut raw_state = 0_u64;
        for (node, env) in path.iter().enumerate().take(length) {
            raw_state |= u64::from(self.ctx.lattice.particle(*env).get())
                << (StateCode::BITS_PER_NODE * node as u32);
        }
        let start_state = StateCode::new(raw_state);

        let Some(rule_id) = self.rules.lookup(direction.collection_id, start_state) else {
            let outcome = self.finish_plain(CycleOutcome::SiteBlocked, selected, None, None, dt)?;
            self.emit_trace(rng_before, &outcome);
            return Ok(outcome);
        };

        let rule = model
            .transitions
            .rules
            .get(rule_id.get() as usize)
            .ok_or(KmcError::Invariant { what: "rule index" })?;

        let resolved = resolve_rule_path(self.ctx, selected.env, selected.direction, rule)?;
        for node in 0..resolved.len() {
            let mask = self.ctx.allowed_mask_of(resolved.nodes()[node]);
            for particle in [
                resolved.state0()[node],
                resolved.state1()[node],
                resolved.state2()[node],
            ] {
                if particle != 0 && mask & (1_u64 << particle) == 0 {
                    return Err(ContextError::InvalidInput {
                        what: "rule occupation",
                        detail: format!(
                            "path node {node} has particle {particle} outside the allowed mask {mask:#x}"
                        ),
                    }
                    .into());
                }
            }
        }

        let frequency_factor = self.rules.frequency_factor(rule_id)?;
        if self.frequency_precheck && frequency_factor < 1.0 - 1e-12 {
            let draw = self.ctx.rng.next_f64();
            if draw > frequency_factor {
                let outcome =
                    self.finish_plain(CycleOutcome::Skipped, selected, Some(rule_id), None, dt)?;
                self.emit_trace(rng_before, &outcome);
                return Ok(outcome);
            }
        }

        let energies = EnergyEngine::new(&mut *self.ctx).transition_energies(
            selected.env,
            selected.direction,
            rule,
        )?;

        let p_raw = acceptance_exponential(energies.barrier_forward, self.use_fast_exp);
        let p_norm = p_raw * self.ctx.normalization.k_norm;
        let kind = if energies.barrier_backward_no_field() <= 0.0 {
            CycleOutcome::EndUnstable
        } else if energies.barrier_forward_no_field() <= 0.0 {
            CycleOutcome::StartUnstable
        } else {
            let draw = self.ctx.rng.next_f64();
            if p_norm >= draw {
                CycleOutcome::Accepted
            } else {
                CycleOutcome::Rejected
            }
        };

        match kind {
            CycleOutcome::Accepted | CycleOutcome::StartUnstable => {
                let selectable_before = self.ctx.pools.selectable_jump_count;
                let pre = capture_pre_state(self.ctx, resolved.nodes());
                EnergyEngine::new(&mut *self.ctx).apply_state_change(
                    selected.env,
                    selected.direction,
                    rule,
                )?;
                self.record_movement(&pre, direction, rule);
                self.record_attempt(
                    &pre.particles[..pre.len],
                    &rule.tracker_order,
                    &energies,
                    true,
                );
                self.bump_counter(selected.particle, kind)?;
                let time_advance_s = if kind == CycleOutcome::StartUnstable {
                    0.0
                } else {
                    self.advance_time(dt);
                    dt
                };

                let selectable_after = self.ctx.pools.selectable_jump_count;
                if selectable_after == 0 {
                    self.terminal_zero_selectable = true;
                } else if selectable_after != selectable_before {
                    self.refresh_dt()?;
                }

                let outcome = KmcOutcome {
                    kind,
                    selected,
                    rule: Some(rule_id),
                    energies: Some(energies),
                    time_advance_s,
                };
                self.emit_trace(rng_before, &outcome);
                Ok(outcome)
            }
            CycleOutcome::Rejected | CycleOutcome::EndUnstable => {
                self.record_attempt(resolved.state0(), &rule.tracker_order, &energies, false);
                self.bump_counter(selected.particle, kind)?;
                self.advance_time(dt);
                let outcome = KmcOutcome {
                    kind,
                    selected,
                    rule: Some(rule_id),
                    energies: Some(energies),
                    time_advance_s: dt,
                };
                self.emit_trace(rng_before, &outcome);
                Ok(outcome)
            }
            CycleOutcome::Skipped | CycleOutcome::SiteBlocked => unreachable!(),
        }
    }

    /// Completes a cycle that carries no energies.
    fn finish_plain(
        &mut self,
        kind: CycleOutcome,
        selected: SelectedJump,
        rule: Option<RuleId>,
        energies: Option<TransitionEnergies>,
        dt: f64,
    ) -> Result<KmcOutcome, KmcError> {
        self.bump_counter(selected.particle, kind)?;
        self.advance_time(dt);
        Ok(KmcOutcome {
            kind,
            selected,
            rule,
            energies,
            time_advance_s: dt,
        })
    }

    /// Adds the departure-point movement of a committed state change.
    fn record_movement(&mut self, pre: &PreState, direction: &JumpDirection, rule: &JumpRule) {
        for node in 0..pre.len {
            if !pre.mobile[node] {
                continue;
            }
            let Some(movement) = direction.movement.get(node).copied() else {
                continue;
            };
            if movement == [0.0, 0.0, 0.0] {
                continue;
            }
            let global_id = rule
                .tracker_order
                .get(node)
                .copied()
                .filter(|value| *value != NO_GLOBAL_TRACKER);
            let static_id = self
                .ctx
                .static_tracker_id(pre.nodes[node], ParticleId::new(pre.particles[node]));
            let mobile_id = pre.mobile_id[node];
            self.stats
                .add_movement(static_id, mobile_id, global_id, movement);
        }
    }

    /// Records one attempt in every path node's global tracker histograms.
    fn record_attempt(
        &mut self,
        particles: &[u8],
        tracker_order: &[u8],
        energies: &TransitionEnergies,
        accepted: bool,
    ) {
        let kt_ev = self.ctx.kt_ev();
        let values = [
            energies.raw_s1() * kt_ev,
            (energies.s2 - energies.s0).max(0.0) * kt_ev,
            (energies.s0 - energies.s2).max(0.0) * kt_ev,
            energies.barrier_forward * kt_ev,
        ];
        for (node, &global) in tracker_order.iter().enumerate() {
            if node >= particles.len() {
                break;
            }
            if global == NO_GLOBAL_TRACKER {
                continue;
            }
            self.stats.record_attempt(global, values, accepted);
        }
    }

    /// Increments the selected particle's outcome counter, `cycles`, and `mcs`.
    fn bump_counter(&mut self, particle: ParticleId, kind: CycleOutcome) -> Result<(), KmcError> {
        let Some(counter) = self
            .ctx
            .counters
            .per_particle
            .get_mut(particle.get() as usize)
        else {
            return Err(KmcError::Invariant {
                what: "particle counter",
            });
        };
        match kind {
            CycleOutcome::Accepted => counter.success = counter.success.saturating_add(1),
            CycleOutcome::Rejected => counter.rejected = counter.rejected.saturating_add(1),
            CycleOutcome::Skipped => counter.skip = counter.skip.saturating_add(1),
            CycleOutcome::SiteBlocked => counter.blocked = counter.blocked.saturating_add(1),
            CycleOutcome::StartUnstable => {
                counter.start_unstable = counter.start_unstable.saturating_add(1);
            }
            CycleOutcome::EndUnstable => {
                counter.end_unstable = counter.end_unstable.saturating_add(1);
            }
        }
        self.ctx.counters.cycles = self.ctx.counters.cycles.saturating_add(1);
        if kind == CycleOutcome::Accepted {
            self.ctx.counters.mcs = self.ctx.counters.mcs.saturating_add(1);
        }
        Ok(())
    }

    /// Advances the simulated time by `dt` with a Neumaier compensated sum.
    ///
    /// `time_sum` is the un-compensated running sum and `time_compensation` the Neumaier correction; the
    /// correction is never folded back into the next sum, so `ctx.time_s` exposes only `sum + compensation`.
    fn advance_time(&mut self, dt: f64) {
        neumaier_add(&mut self.time_sum, &mut self.time_compensation, dt);
        self.ctx.time_s = neumaier_total(self.time_sum, self.time_compensation);
    }

    /// Recomputes the time step after the selectable count or normalization changed.
    fn refresh_dt(&mut self) -> Result<(), KmcError> {
        let selectable = self.ctx.pools.selectable_jump_count;
        if selectable == 0 {
            return Err(ContextError::NoSelectableJumps.into());
        }
        let normalization = &self.ctx.normalization;
        let dt = f64::from(normalization.dof) * normalization.k_norm
            / (normalization.nu_max * selectable as f64);
        if !dt.is_finite() || dt <= 0.0 {
            return Err(KmcError::Invariant { what: "dt" });
        }
        self.ctx.normalization.dt = dt;
        Ok(())
    }

    fn emit_trace(&mut self, rng_before: Option<RngStateV1>, outcome: &KmcOutcome) {
        let Some(rng_before) = rng_before else {
            return;
        };
        let Some(trace) = self.trace.as_deref_mut() else {
            return;
        };
        trace.record(&CycleTrace {
            rng_before,
            selected: outcome.selected,
            rule: outcome.rule,
            energies: outcome.energies,
            outcome: outcome.kind,
            time_advance_s: outcome.time_advance_s,
            mcs: self.ctx.counters.mcs,
        });
    }
}

/// One computed boundary used for progress, ETA, and the abort checks.
#[derive(Clone, Copy, Debug)]
struct Boundary {
    elapsed_s: f64,
    batch_s: f64,
    mcs_rate: f64,
    cycle_rate: f64,
}

impl Boundary {
    fn new(
        now: Duration,
        wall_start: Duration,
        block_start: Duration,
        mcs: u64,
        cycles: u64,
        wall_time_base_s: f64,
    ) -> Self {
        let elapsed_s = wall_time_base_s + now.saturating_sub(wall_start).as_secs_f64();
        let batch_s = now.saturating_sub(block_start).as_secs_f64();
        let (mcs_rate, cycle_rate) = if elapsed_s > 0.0 {
            (mcs as f64 / elapsed_s, cycles as f64 / elapsed_s)
        } else {
            (0.0, 0.0)
        };
        Self {
            elapsed_s,
            batch_s,
            mcs_rate,
            cycle_rate,
        }
    }
}

fn state_phase(phase: KmcPhase) -> StatePhase {
    match phase {
        KmcPhase::Prerun => StatePhase::Prerun,
        KmcPhase::Main => StatePhase::Main,
    }
}

fn extension_phase(phase: KmcPhase) -> ExtensionPhase {
    match phase {
        KmcPhase::Prerun => ExtensionPhase::Prerun,
        KmcPhase::Main => ExtensionPhase::Main,
    }
}

fn validate_jump_log_max_ev(value: f64) -> Result<(), ContextError> {
    if !value.is_finite() || value <= 0.0 {
        return Err(ContextError::InvalidInput {
            what: "jump_log_max_ev",
            detail: format!("the histogram upper edge must be finite and positive, found {value}"),
        });
    }
    if !(JUMP_HISTOGRAM_BINS as f64 / value).is_finite() {
        return Err(ContextError::InvalidInput {
            what: "jump_log_max_ev",
            detail: format!("the histogram upper edge {value} does not yield a finite bin width"),
        });
    }
    Ok(())
}

fn compute_goals(ctx: &SimulationContext, settings: &KmcRunSettings) -> Result<KmcGoals, KmcError> {
    let pre_run = if settings.use_prerun {
        ctx.goals.prerun
    } else {
        0
    };
    let main_base = ctx.goals.main;
    let initial_total = if pre_run > 0 {
        ctx.goals.total
    } else {
        round_up_100(main_base).ok_or_else(goal_overflow)?
    };
    Ok(KmcGoals {
        pre_run,
        main_base,
        initial_total,
        total: initial_total,
        cycles_per_block: initial_total.saturating_div(100).max(1),
    })
}

fn round_up_100(value: u64) -> Option<u64> {
    value.checked_add(99)?.checked_div(100)?.checked_mul(100)
}

fn goal_overflow() -> KmcError {
    ContextError::InvalidInput {
        what: "goal overflow",
        detail: "the KMC goal arithmetic exceeds u64".to_owned(),
    }
    .into()
}

/// Applies the exact original back-jump-safe `RawMax` update to one energy-evaluated pre-run cycle.
fn update_raw_max(raw_max: f64, b01: f64, b10: f64, use_fast_exp: bool) -> f64 {
    update_raw_max_inner(raw_max, b01, b10, use_fast_exp).0
}

/// The update and a test-visible flag that the reverse branch was entered.
fn update_raw_max_inner(raw_max: f64, b01: f64, b10: f64, use_fast_exp: bool) -> (f64, bool) {
    let raw_forward = acceptance_exponential(b01, use_fast_exp);
    if raw_forward > 1.0 {
        return (raw_max, false);
    }
    let mut raw = raw_max.max(raw_forward);
    let mut reverse_applied = false;
    if b01 < b10 {
        reverse_applied = true;
        // `acceptance_exponential(barrier)` is `exp(-barrier)`, so the reverse `exp(-b10)` is called with `b10`.
        raw = raw.max(acceptance_exponential(b10, use_fast_exp));
    }
    (raw, reverse_applied)
}

/// Adds one value to a running Neumaier sum and its correction.
///
/// The running sum stays un-compensated; callers expose `sum + compensation` at the boundary. This is the
/// standard Neumaier loop and avoids feeding the correction back into the next addition.
fn neumaier_add(sum: &mut f64, compensation: &mut f64, value: f64) {
    let total = *sum + value;
    if sum.abs() >= value.abs() {
        *compensation += (*sum - total) + value;
    } else {
        *compensation += (value - total) + *sum;
    }
    *sum = total;
}

/// Returns the exposed compensated total.
const fn neumaier_total(sum: f64, compensation: f64) -> f64 {
    sum + compensation
}

/// The pre-state path occupations and mobile identities captured before a commit.
#[derive(Clone, Copy)]
struct PreState {
    nodes: [EnvId; MAX_PATH_NODES],
    particles: [u8; MAX_PATH_NODES],
    mobile: [bool; MAX_PATH_NODES],
    mobile_id: [Option<u32>; MAX_PATH_NODES],
    len: usize,
}

impl PreState {
    const fn empty() -> Self {
        Self {
            nodes: [EnvId::new(0); MAX_PATH_NODES],
            particles: [0; MAX_PATH_NODES],
            mobile: [false; MAX_PATH_NODES],
            mobile_id: [None; MAX_PATH_NODES],
            len: 0,
        }
    }
}

/// Captures the path particles, mobile flags, and mobile ids before a state change.
fn capture_pre_state(ctx: &SimulationContext, nodes: &[EnvId]) -> PreState {
    let mut pre = PreState::empty();
    pre.len = nodes.len().min(MAX_PATH_NODES);
    for (index, &env) in nodes.iter().enumerate().take(pre.len) {
        pre.nodes[index] = env;
        pre.particles[index] = ctx.lattice.particle(env).get();
        pre.mobile[index] = ctx.lattice.is_mobile(env);
        pre.mobile_id[index] = ctx.lattice.mobile_tracker_id(env);
    }
    pre
}

#[cfg(test)]
mod tests {
    use super::{neumaier_add, neumaier_total, update_raw_max, update_raw_max_inner};

    #[test]
    fn the_back_jump_rule_is_exact() {
        let e1 = (-1.0_f64).exp();
        let e2 = (-2.0_f64).exp();
        let (forward_dominates, reverse) = update_raw_max_inner(0.0, 1.0, 2.0, false);
        assert!(reverse, "b01 < b10 must enter the reverse branch");
        assert!((forward_dominates - e1).abs() <= 1e-15);
        let (no_reverse, reverse) = update_raw_max_inner(0.0, 2.0, 1.0, false);
        assert!(!reverse, "b01 >= b10 must not enter the reverse branch");
        assert!((no_reverse - e2).abs() <= 1e-15);
        assert_eq!(update_raw_max(0.5, 1.0, 2.0, false), 0.5);
        assert_eq!(update_raw_max(0.0, -1.0, 5.0, false), 0.0);
    }

    #[test]
    fn the_compensated_sum_beats_the_naive_sum_and_matches_the_exact_total() {
        let steps = 1_000_000;
        let step = 0.1;
        let exact = steps as f64 * step;
        let mut naive = 0.0_f64;
        let mut sum = 0.0_f64;
        let mut compensation = 0.0_f64;
        for _ in 0..steps {
            naive += step;
            neumaier_add(&mut sum, &mut compensation, step);
        }
        let compensated = neumaier_total(sum, compensation);
        assert!(
            (compensated - exact).abs() <= 1e-9,
            "compensated {compensated} is not the exact {exact}"
        );
        assert!(
            (compensated - exact).abs() < (naive - exact).abs(),
            "compensated {compensated} did not beat the naive {naive}"
        );
    }
}
