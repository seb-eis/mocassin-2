// SPDX-License-Identifier: MIT

//! The solver-side KMC resume payload, validation, and restore.
//!
//! Step 16 performs no file I/O. The Step 18B `state::ResumeAdapter` builds [`KmcResumeState`] from the neutral
//! `.mcs` document; this module validates and restores it into the engine/context, including the live mobile
//! identity and live statistics. The `.mcs` schema, bytes, writer, and reader are Step 18A; the source/adapter are
//! Step 18B.

use crate::context::{ContextError, EnvId, NO_MOBILE_TRACKER, ResumePhase, SimulationContext};

use super::outcome::{KmcGoals, KmcPhase};
use super::statistics::{JUMP_HISTOGRAM_BINS, JumpHistogram, JumpStatistics, StatisticsCollector};

/// The live tracker arrays of one KMC state.
#[derive(Clone, Debug, PartialEq)]
pub struct LiveTrackerValues {
    /// Fractional displacement per global tracker.
    pub global: Vec<[f64; 3]>,
    /// Fractional displacement per mobile tracker id.
    pub mobile: Vec<[f64; 3]>,
    /// Fractional displacement per static tracker id.
    pub static_: Vec<[f64; 3]>,
}

/// The solver-side resume payload consumed by [`KmcEngine`](super::KmcEngine).
#[derive(Clone, Debug, PartialEq)]
pub struct KmcResumeState {
    /// The phase at the checkpoint.
    pub phase: ResumePhase,
    /// The cumulative pre-run target in accepted MCS.
    pub prerun_goal: u64,
    /// The effective cumulative completion target.
    pub total_goal: u64,
    /// Cumulative wall time before this invocation.
    pub wall_time_s: f64,
    /// Live mobile id -> absolute environment mapping, not sorted.
    pub mobile_positions: Vec<u32>,
    /// Live tracker values.
    pub trackers: LiveTrackerValues,
    /// Jump histograms per global tracker, or `None` under `NoJumpLogging`.
    pub jump_statistics: Option<Vec<JumpStatistics>>,
}

/// The validated phase/goal/wall values used to finish construction.
#[derive(Clone, Copy, Debug, PartialEq)]
pub(crate) struct ResumeRestore {
    pub start_phase: KmcPhase,
    pub resume_phase: ResumePhase,
    pub already_completed: bool,
    pub total: u64,
    pub wall_time_s: f64,
}

/// Validates the resume payload against the context, job-derived goals, and engine options.
///
/// The complete payload is checked before the caller mutates the context or statistics.
///
/// # Errors
///
/// Returns [`ContextError::ResumeMismatch`] (exit 12) for every malformed or inconsistent field.
pub(crate) fn validate(
    ctx: &SimulationContext,
    resume: &KmcResumeState,
    goals: &KmcGoals,
    jump_logging: bool,
    jump_log_max_ev: f64,
) -> Result<ResumeRestore, ContextError> {
    let mismatch = |what: &'static str| ContextError::ResumeMismatch { what };

    if resume.prerun_goal != goals.pre_run {
        return Err(mismatch("prerun goal"));
    }
    if resume.total_goal < goals.initial_total {
        return Err(mismatch("total goal"));
    }
    match resume.phase {
        ResumePhase::Prerun if goals.pre_run == 0 => return Err(mismatch("phase")),
        ResumePhase::Run if ctx.counters.mcs < goals.pre_run => {
            return Err(mismatch("run phase"));
        }
        _ => {}
    }
    if ctx.counters.cycles < ctx.counters.mcs {
        return Err(mismatch("cycles"));
    }
    if !resume.wall_time_s.is_finite() || resume.wall_time_s < 0.0 {
        return Err(mismatch("wall time"));
    }

    validate_trackers(ctx, resume)?;
    validate_mobile_mapping(ctx, resume)?;
    if jump_logging {
        validate_histograms(ctx, resume, jump_log_max_ev)?;
    }

    let (start_phase, total, already_completed) = match resume.phase {
        ResumePhase::Prerun => (KmcPhase::Prerun, goals.initial_total, false),
        ResumePhase::Run => (KmcPhase::Main, resume.total_goal, false),
        ResumePhase::Completed => (KmcPhase::Main, resume.total_goal, true),
    };
    Ok(ResumeRestore {
        start_phase,
        resume_phase: resume.phase,
        already_completed,
        total,
        wall_time_s: resume.wall_time_s,
    })
}

fn validate_trackers(ctx: &SimulationContext, resume: &KmcResumeState) -> Result<(), ContextError> {
    let mismatch = |what: &'static str| ContextError::ResumeMismatch { what };
    if resume.trackers.global.len() != ctx.trackers.global_tracker_count as usize
        || resume.trackers.mobile.len() != ctx.trackers.mobile_count() as usize
        || resume.trackers.static_.len() != ctx.trackers.static_tracker_count as usize
    {
        return Err(mismatch("tracker length"));
    }
    if !resume
        .trackers
        .global
        .iter()
        .chain(&resume.trackers.mobile)
        .chain(&resume.trackers.static_)
        .all(|value| value.iter().all(|component| component.is_finite()))
    {
        return Err(mismatch("tracker value"));
    }
    Ok(())
}

fn validate_mobile_mapping(
    ctx: &SimulationContext,
    resume: &KmcResumeState,
) -> Result<(), ContextError> {
    let mismatch = |what: &'static str| ContextError::ResumeMismatch { what };
    if resume.mobile_positions.len() != ctx.trackers.mobile_count() as usize {
        return Err(mismatch("mobile mapping"));
    }
    for &environment in &resume.mobile_positions {
        if environment >= ctx.dimensions.environment_count()
            || ctx.lattice.particle(EnvId::new(environment)).get() == 0
        {
            return Err(mismatch("mobile mapping"));
        }
    }
    // The live mapping is identity data, not a classification of the resumed lattice: a tracker identity may
    // follow its particle into a non-void destination whose branch is immobile (for example a stable void-donor
    // reverse move). Require distinct non-void environments of the fixed initial-lattice mobile count.
    let mut sorted = resume.mobile_positions.clone();
    sorted.sort_unstable();
    if sorted.windows(2).any(|pair| pair[0] == pair[1]) {
        return Err(mismatch("mobile mapping"));
    }
    Ok(())
}

fn validate_histograms(
    ctx: &SimulationContext,
    resume: &KmcResumeState,
    jump_log_max_ev: f64,
) -> Result<(), ContextError> {
    let mismatch = |what: &'static str| ContextError::ResumeMismatch { what };
    let Some(histograms) = resume.jump_statistics.as_deref() else {
        return Err(mismatch("jump statistics length"));
    };
    if histograms.len() != ctx.trackers.global_tracker_count as usize {
        return Err(mismatch("jump statistics length"));
    }
    for statistics in histograms {
        for histogram in [
            &statistics.edge,
            &statistics.positive_conf,
            &statistics.negative_conf,
            &statistics.total,
        ] {
            if !histogram.min_ev.is_finite()
                || !histogram.max_ev.is_finite()
                || !histogram.inverse_step.is_finite()
            {
                return Err(mismatch("jump statistics value"));
            }
            if histogram.bins.len() != JUMP_HISTOGRAM_BINS
                || !histogram_step_matches(histogram, jump_log_max_ev)
            {
                return Err(mismatch("jump statistics range"));
            }
        }
    }
    Ok(())
}

/// Restores a validated payload into the context and statistics.
///
/// All lengths and values have been validated; this function does not fail. It copies the live tracker values
/// and histograms, installs the live mobile identity/inverse, and leaves counter/time/normalization/RNG state
/// untouched (the context restored those).
pub(crate) fn restore(
    ctx: &mut SimulationContext,
    stats: &mut StatisticsCollector,
    resume: &KmcResumeState,
) {
    stats.restore(&resume.trackers, resume.jump_statistics.as_deref());

    for environment in 0..ctx.dimensions.environment_count() {
        let env = EnvId::new(environment);
        ctx.lattice.set_mobile_tracker(env, NO_MOBILE_TRACKER);
        ctx.lattice.set_has_mobile_tracker(env, false);
    }
    for (id, &environment) in resume.mobile_positions.iter().enumerate() {
        let env = EnvId::new(environment);
        ctx.lattice.set_mobile_tracker(env, id as u32);
        ctx.lattice.set_has_mobile_tracker(env, true);
    }
    ctx.trackers.mobile_positions = resume.mobile_positions.clone();
}

/// Returns whether a histogram has the fixed bin layout and the expected zero-based range/step.
#[must_use]
pub(crate) fn histogram_step_matches(histogram: &JumpHistogram, max_ev: f64) -> bool {
    let expected = JUMP_HISTOGRAM_BINS as f64 / max_ev;
    histogram.min_ev == 0.0
        && histogram.max_ev == max_ev
        && histogram.inverse_step > 0.0
        && (histogram.inverse_step - expected).abs() <= 1e-12 * expected.abs().max(1.0)
}
