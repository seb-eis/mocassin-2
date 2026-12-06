// SPDX-License-Identifier: MIT

//! The KMC engine and its single-cycle state machine.

use std::sync::Arc;

use mocassin_rng::RngStateV1;
use mocassin_types::{
    JumpDirection, JumpRule, ParameterizedModel, ParticleId, RuleId, SimulationKind,
    SolverJobFlags, StateCode,
};

use crate::context::{ContextError, ContextOrigin, EnvId, SimulationContext};
use crate::energy::{
    EnergyEngine, MAX_PATH_NODES, TransitionEnergies, acceptance_exponential, resolve_rule_path,
};

use super::error::KmcError;
use super::outcome::{CycleOutcome, KmcOutcome, SelectedJump};
use super::rules::RuleIndex;
use super::selection::draw_selection;
use super::statistics::StatisticsCollector;
use super::trace::{CycleTrace, TraceSink};

const NO_GLOBAL_TRACKER: u8 = 0xFF;

/// The options of one KMC engine construction.
///
/// The job flags force the frequency pre-check off (`deterministic`) and jump logging off (`noJumpLogging`) even
/// when the option says otherwise. `resume` belongs to the slice-3 hand-off and is not part of this slice.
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
}

impl Default for KmcOptions<'_> {
    fn default() -> Self {
        Self {
            frequency_precheck: true,
            jump_logging: true,
            jump_log_max_ev: 5.0,
            max_statistics_bytes: 256 * 1024 * 1024,
            trace: None,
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
    time_sum: f64,
    time_compensation: f64,
    trace: Option<&'a mut dyn TraceSink>,
    terminal_zero_selectable: bool,
    frequency_precheck: bool,
    use_fast_exp: bool,
}

impl<'a> KmcEngine<'a> {
    /// Builds the engine, its rule index, and its live statistics.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a non-KMC context, an invalid rule index/tracker order, an invalid statistics
    /// option, an over-cap live-statistics plan, or a zero selectable count at construction; exit 13 for an
    /// invalid recomputed time step.
    pub fn new(ctx: &'a mut SimulationContext, options: KmcOptions<'a>) -> Result<Self, KmcError> {
        if ctx.kind != SimulationKind::Kmc {
            return Err(ContextError::InvalidInput {
                what: "KMC engine",
                detail: "the context is not a KMC simulation".to_owned(),
            }
            .into());
        }
        if ctx.origin == ContextOrigin::Resumed {
            return Err(ContextError::InvalidInput {
                what: "KMC engine",
                detail: "resume support is not part of this slice".to_owned(),
            }
            .into());
        }

        let model = Arc::clone(&ctx.job.model);
        let flags = ctx.job.settings.flags;
        let frequency_precheck =
            options.frequency_precheck && !flags.contains(SolverJobFlags::DETERMINISTIC);
        let jump_logging = options.jump_logging && !flags.contains(SolverJobFlags::NO_JUMP_LOGGING);
        let use_fast_exp = flags.contains(SolverJobFlags::USE_FAST_EXP);

        let rules = RuleIndex::build(ctx, &model)?;
        let stats = StatisticsCollector::new(
            ctx,
            jump_logging,
            options.jump_log_max_ev,
            options.max_statistics_bytes,
        )?;

        let time_sum = ctx.time_s;
        let mut engine = Self {
            ctx,
            model,
            rules,
            stats,
            time_sum,
            time_compensation: 0.0,
            trace: options.trace,
            terminal_zero_selectable: false,
            frequency_precheck,
            use_fast_exp,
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
    use super::{neumaier_add, neumaier_total};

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
