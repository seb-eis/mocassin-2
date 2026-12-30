// SPDX-License-Identifier: MIT

//! The solver-side `.mcs` resume adapter.
//!
//! The neutral reader in `mocassin-state` decodes and schema-validates one document. This module binds that
//! document to a job, enforces the resume-specific phase/goal/completion rules, and builds the spec-14
//! [`ResumeState`] and spec-16 [`KmcResumeState`] separately. It does no file I/O; [`super::FileStateSource`]
//! selects and reads the file.

use mocassin_rng::RngStateV1;
use mocassin_state::{
    McsBinding, McsHistogram, McsJumpStatistics, McsMetadata, McsPhase, McsState, StateError,
};
use mocassin_types::{JobPackage, ParticleId, SimulationKind, SolverJobFlags};

use crate::context::{Goals, NormalizationState, ParticleCounters, ResumePhase, ResumeState};
use crate::kmc::{JumpHistogram, JumpStatistics, KmcResumeState, LiveTrackerValues};
use crate::mmc::{
    MmcCompletionRule, MmcEnergySample, MmcGoals, MmcResumePhase, MmcResumeState,
    lattice_counts_match_bytes, validate_counters,
};

/// The two resume values built from one KMC `.mcs` document.
#[derive(Clone, Debug, PartialEq)]
pub struct ResumePayload {
    /// The spec-14 context resume state.
    pub resume: ResumeState,
    /// The spec-16 KMC payload.
    pub kmc: KmcResumeState,
}

/// The two resume values built from one MMC `.mcs` document.
#[derive(Clone, Debug, PartialEq)]
pub struct MmcResumePayload {
    /// The spec-14 context resume state (`mobile_positions = None` for MMC).
    pub resume: ResumeState,
    /// The spec-17 MMC payload.
    pub mmc: MmcResumeState,
}

/// Adapts one decoded `.mcs` document to the KMC resume contract for one job.
#[derive(Clone, Copy, Debug)]
pub struct ResumeAdapter<'a> {
    job: &'a JobPackage,
}

impl<'a> ResumeAdapter<'a> {
    /// Creates an adapter bound to one validated job.
    #[must_use]
    pub const fn new(job: &'a JobPackage) -> Self {
        Self { job }
    }

    /// Builds the spec-14 and spec-16 resume values from a decoded document.
    ///
    /// The document is re-validated against the job even when it was already decoded by the neutral reader, so
    /// this function is safe to call directly. The engine remains the authority for the payload-vs-context checks
    /// (tracker lengths, the distinct mobile-mapping subset whose sorted value set equals the classified
    /// mobile environment set, and the histogram range/step).
    ///
    /// # Errors
    ///
    /// Returns a [`StateError`] for a schema, binding, KMC-only, goal, phase/reason, completion, wall-time, or RNG
    /// failure. A valid MMC document is rejected with a metadata error pointing to [`Self::adapt_mmc`].
    pub fn adapt_kmc(&self, state: &McsState) -> Result<ResumePayload, StateError> {
        let seed_hash = mocassin_rng::seed_hash(&self.job.seed);
        let binding = McsBinding {
            model_signature: &self.job.model.signature,
            seed_hash: &seed_hash,
            job_id: self.job.job_id,
            kind: self.job.kind,
            lattice_size: self.job.lattice.lattice_size,
            position_count: self.job.lattice.position_count,
            particle_count: self.job.model.counts.particle_count,
        };
        state.validate_against(&binding)?;

        if state.metadata.kind != SimulationKind::Kmc {
            return Err(metadata_error(
                "kind",
                "the KMC resume adapter cannot adapt an MMC state; use the MMC resume adapter",
            ));
        }

        let mobile_count = mobile_count(self.job, state.lattice.as_ref())?;
        let raw_goals = Goals::for_job(self.job, mobile_count).map_err(|error| {
            metadata_error(
                "goal",
                format!("the job's KMC goals are not usable: {error}"),
            )
        })?;
        let use_prerun = self.job.settings.flags.contains(SolverJobFlags::USE_PRERUN)
            && self.job.settings.pre_run_mcsp > 0;
        let job_pre_run = if use_prerun { raw_goals.prerun } else { 0 };
        let job_initial_total = if job_pre_run > 0 {
            raw_goals.total
        } else {
            round_up_100(raw_goals.main)
                .ok_or_else(|| metadata_error("goal", "the rounded main-run goal overflows u64"))?
        };
        let max_overshoot = if job_pre_run > 0 {
            (job_pre_run / 100).max(1)
        } else {
            0
        };

        let phase = classify_phase(&state.metadata)?;
        check_goals(
            &state.metadata,
            phase,
            job_pre_run,
            job_initial_total,
            max_overshoot,
        )?;

        let wall_time_s = state
            .metadata
            .wall_time_s
            .ok_or(StateError::MissingWallTime)?;
        let rng_state =
            RngStateV1::from_bytes(state.metadata.rng_state.as_ref()).map_err(|error| {
                StateError::RngState {
                    detail: error.to_string(),
                }
            })?;

        let raw_max = state.metadata.raw_max_jump_probability;
        let k_auto = if raw_max.is_finite() && raw_max > 0.0 {
            1.0 / raw_max
        } else {
            1.0
        };
        let particles = state
            .lattice
            .as_ref()
            .iter()
            .copied()
            .map(ParticleId::new)
            .collect();
        let counters = state
            .counters
            .iter()
            .map(|counter| ParticleCounters {
                skip: counter.skip,
                success: counter.success,
                rejected: counter.rejected,
                blocked: counter.blocked,
                start_unstable: counter.start_unstable,
                end_unstable: counter.end_unstable,
            })
            .collect();
        let resume = ResumeState {
            phase,
            model_signature: state.metadata.model_signature.clone(),
            seed_hash,
            job_id: state.metadata.job_id,
            kind: state.metadata.kind,
            lattice_size: state.metadata.lattice_size,
            position_count: state.metadata.position_count,
            particle_count: state.metadata.particle_count,
            particles,
            counters,
            cycles: state.metadata.cycle_count,
            mcs: state.metadata.mcs_count,
            simulated_time_s: state.metadata.simulated_time_s,
            normalization: NormalizationState {
                k_fix: state.metadata.fixed_normalization_factor,
                k_auto,
                raw_max,
                k_norm: state.metadata.normalization_factor,
            },
            rng_state,
            state_flags: state.metadata.flags,
            mobile_positions: Some(ascending_environments(self.job, state.lattice.as_ref())?),
        };

        let counts = state.metadata.tracker_counts;
        let global = state
            .global_trackers
            .as_deref()
            .ok_or_else(|| missing_tracker("globalTrackers", counts.global))?
            .to_vec();
        let mobile = state
            .mobile_trackers
            .as_deref()
            .ok_or_else(|| missing_tracker("mobileTrackers", counts.mobile))?
            .to_vec();
        let static_ = state
            .static_trackers
            .as_deref()
            .ok_or_else(|| missing_tracker("staticTrackers", counts.static_))?
            .to_vec();
        let mobile_positions = state
            .mobile_mapping
            .as_deref()
            .ok_or_else(|| missing_tracker("mobileMapping", counts.mobile))?
            .to_vec();
        let histograms = state
            .jump_statistics
            .as_deref()
            .ok_or_else(|| missing_tracker("jumpStatistics", counts.global))?;
        let kmc = KmcResumeState {
            phase,
            prerun_goal: state.metadata.prerun_goal,
            total_goal: state.metadata.total_goal,
            wall_time_s,
            mobile_positions,
            trackers: LiveTrackerValues {
                global,
                mobile,
                static_,
            },
            jump_statistics: Some(map_jump_statistics(histograms, counts.global)?),
        };

        Ok(ResumePayload { resume, kmc })
    }

    /// Builds the spec-14 and spec-17 resume values from a decoded MMC document.
    ///
    /// The document is re-validated against the job even when it was already decoded by the neutral reader, so
    /// this function is safe to call directly. The engine remains the authority for the payload-vs-context
    /// checks (goal equality, counters, samples, phase inequalities, and wall time).
    ///
    /// # Errors
    ///
    /// Returns a [`StateError`] for a schema, binding, MMC-only, lattice particle-count, target/goal, phase/
    /// reason, completion, counter, wall-time, sample, or RNG failure.
    pub fn adapt_mmc(&self, state: &McsState) -> Result<MmcResumePayload, StateError> {
        self.adapt_mmc_with_rule(state, MmcCompletionRule::Normal)
    }

    /// Builds the spec-14 and spec-17 resume values with an explicit completion rule.
    ///
    /// # Errors
    ///
    /// Same as [`Self::adapt_mmc`], plus the selected completion rule decides whether a completed state below
    /// `target_mcs` is accepted.
    pub fn adapt_mmc_with_rule(
        &self,
        state: &McsState,
        completion_rule: MmcCompletionRule,
    ) -> Result<MmcResumePayload, StateError> {
        let seed_hash = mocassin_rng::seed_hash(&self.job.seed);
        let binding = McsBinding {
            model_signature: &self.job.model.signature,
            seed_hash: &seed_hash,
            job_id: self.job.job_id,
            kind: self.job.kind,
            lattice_size: self.job.lattice.lattice_size,
            position_count: self.job.lattice.position_count,
            particle_count: self.job.model.counts.particle_count,
        };
        state.validate_against(&binding)?;

        if state.metadata.kind != SimulationKind::Mmc {
            return Err(metadata_error(
                "kind",
                "the MMC resume adapter cannot adapt a KMC state",
            ));
        }
        if state.metadata.phase != McsPhase::Run {
            return Err(metadata_error(
                "phase",
                "MMC documents must be in the run phase",
            ));
        }
        if !lattice_counts_match_bytes(
            state.lattice.as_ref(),
            &self.job.lattice.particles,
            self.job.model.counts.particle_count,
        ) {
            return Err(metadata_error(
                "lattice",
                "particle counts must match the job's initial lattice",
            ));
        }
        if state.metadata.target_mcsp != self.job.settings.target_mcsp {
            return Err(metadata_error(
                "targetMcsp",
                format!(
                    "stored target MCSP {} does not match the job's target {}",
                    state.metadata.target_mcsp, self.job.settings.target_mcsp
                ),
            ));
        }
        let mobile_count =
            crate::context::mobility::initial_mobile_count(self.job).map_err(|error| {
                metadata_error(
                    "goal",
                    format!("the job's initial MMC mobile count is not usable: {error}"),
                )
            })?;
        let goals = MmcGoals::for_mmc(state.metadata.target_mcsp, u64::from(mobile_count))
            .map_err(|error| metadata_error("goal", error.to_string()))?;
        let mmc_phase = classify_mmc_phase(&state.metadata, self.job, goals, completion_rule)?;
        let phase = match mmc_phase {
            MmcResumePhase::Completed => ResumePhase::Completed,
            MmcResumePhase::Run | MmcResumePhase::Equilibrium => ResumePhase::Run,
        };

        let counters: Vec<ParticleCounters> = state
            .counters
            .iter()
            .map(|counter| ParticleCounters {
                skip: counter.skip,
                success: counter.success,
                rejected: counter.rejected,
                blocked: counter.blocked,
                start_unstable: counter.start_unstable,
                end_unstable: counter.end_unstable,
            })
            .collect();
        validate_counters(
            &counters,
            state.metadata.cycle_count,
            state.metadata.mcs_count,
        )
        .map_err(|detail| metadata_error("counters", detail))?;

        let wall_time_s = state
            .metadata
            .wall_time_s
            .ok_or(StateError::MissingWallTime)?;
        if !wall_time_s.is_finite() || wall_time_s < 0.0 {
            return Err(StateError::NonFinite { field: "wallTimeS" });
        }
        let rng_state =
            RngStateV1::from_bytes(state.metadata.rng_state.as_ref()).map_err(|error| {
                StateError::RngState {
                    detail: error.to_string(),
                }
            })?;
        let raw_max = state.metadata.raw_max_jump_probability;
        let k_auto = if raw_max.is_finite() && raw_max > 0.0 {
            1.0 / raw_max
        } else {
            1.0
        };
        let particles = state
            .lattice
            .as_ref()
            .iter()
            .copied()
            .map(ParticleId::new)
            .collect();
        let resume = ResumeState {
            phase,
            model_signature: state.metadata.model_signature.clone(),
            seed_hash,
            job_id: state.metadata.job_id,
            kind: state.metadata.kind,
            lattice_size: state.metadata.lattice_size,
            position_count: state.metadata.position_count,
            particle_count: state.metadata.particle_count,
            particles,
            counters,
            cycles: state.metadata.cycle_count,
            mcs: state.metadata.mcs_count,
            simulated_time_s: state.metadata.simulated_time_s,
            normalization: NormalizationState {
                k_fix: state.metadata.fixed_normalization_factor,
                k_auto,
                raw_max,
                k_norm: state.metadata.normalization_factor,
            },
            rng_state,
            state_flags: state.metadata.flags,
            mobile_positions: None,
        };
        let energy_samples = state
            .energy_samples
            .iter()
            .map(|sample| MmcEnergySample {
                mcs: sample.mcs,
                lattice_energy_ev: sample.lattice_energy_ev,
                mean_accepted_delta_ev: sample.accepted_delta_ev,
            })
            .collect();
        let mmc = MmcResumeState {
            phase: mmc_phase,
            goals,
            wall_time_s,
            energy_samples,
        };
        Ok(MmcResumePayload { resume, mmc })
    }
}

fn classify_mmc_phase(
    metadata: &McsMetadata,
    job: &JobPackage,
    goals: MmcGoals,
    completion_rule: MmcCompletionRule,
) -> Result<MmcResumePhase, StateError> {
    match metadata.abort_reason.as_str() {
        "running" | "timeLimit" | "rateLimit" | "cancelled" | "error" => Ok(MmcResumePhase::Run),
        "completed" => {
            if metadata.mcs_count < goals.target_mcs
                && completion_rule != MmcCompletionRule::ExtensionOwned
            {
                return Err(metadata_error(
                    "mcsCount",
                    format!(
                        "a completed MMC state has mcs {} below its target {}",
                        metadata.mcs_count, goals.target_mcs
                    ),
                ));
            }
            Ok(MmcResumePhase::Completed)
        }
        "equilibrium" => {
            if metadata.mcs_count >= goals.target_mcs {
                return Err(metadata_error(
                    "mcsCount",
                    format!(
                        "an equilibrium MMC state has mcs {} at or above its target {}",
                        metadata.mcs_count, goals.target_mcs
                    ),
                ));
            }
            let break_enabled = job
                .settings
                .break_tolerance
                .is_some_and(|tolerance| tolerance.is_finite() && tolerance > 0.0)
                && job
                    .settings
                    .break_sample_length_mcsp
                    .is_some_and(|length| length > 0);
            if !break_enabled {
                return Err(metadata_error(
                    "abortReason",
                    "an equilibrium MMC state requires an enabled job break check",
                ));
            }
            Ok(MmcResumePhase::Equilibrium)
        }
        other => Err(metadata_error(
            "abortReason",
            format!("{other:?} is not a valid MMC run-phase reason"),
        )),
    }
}

/// Classifies the writer's phase/reason pair once for both resume structs.
fn classify_phase(metadata: &McsMetadata) -> Result<ResumePhase, StateError> {
    match metadata.phase {
        McsPhase::Prerun => match metadata.abort_reason.as_str() {
            "prerun" | "timeLimit" | "rateLimit" | "cancelled" | "error" => Ok(ResumePhase::Prerun),
            other => Err(phase_error(other, "pre-run")),
        },
        McsPhase::Run => match metadata.abort_reason.as_str() {
            "completed" => Ok(ResumePhase::Completed),
            "running" | "timeLimit" | "rateLimit" | "cancelled" | "error" => Ok(ResumePhase::Run),
            other => Err(phase_error(other, "run")),
        },
    }
}

fn phase_error(reason: &str, phase: &str) -> StateError {
    metadata_error(
        "abortReason",
        format!("{reason:?} is not a valid {phase}-phase reason for a KMC state"),
    )
}

fn check_goals(
    metadata: &McsMetadata,
    phase: ResumePhase,
    job_pre_run: u64,
    job_initial_total: u64,
    max_overshoot: u64,
) -> Result<(), StateError> {
    if metadata.prerun_goal != job_pre_run {
        return Err(metadata_error(
            "prerunGoal",
            format!(
                "stored pre-run goal {} does not match the job's effective pre-run target {job_pre_run}",
                metadata.prerun_goal
            ),
        ));
    }

    match phase {
        ResumePhase::Prerun => {
            if metadata.total_goal != job_initial_total {
                return Err(metadata_error(
                    "totalGoal",
                    format!(
                        "a pre-run state must store the pre-reset total {job_initial_total}, found {}",
                        metadata.total_goal
                    ),
                ));
            }
            // The reset uses mcs - prerun_goal; a corrupt pre-run mcs must not become an unbounded overshoot.
            let max_pre_run_mcs = job_pre_run.checked_add(max_overshoot).ok_or_else(|| {
                metadata_error("mcsCount", "the pre-run crossing bound overflows u64")
            })?;
            if metadata.mcs_count > max_pre_run_mcs {
                return Err(metadata_error(
                    "mcsCount",
                    format!(
                        "pre-run mcs {} exceeds the one-chunk crossing bound {max_pre_run_mcs}",
                        metadata.mcs_count
                    ),
                ));
            }
        }
        ResumePhase::Run | ResumePhase::Completed => {
            let upper = job_initial_total
                .checked_add(max_overshoot)
                .ok_or_else(|| {
                    metadata_error("totalGoal", "the effective total bound overflows u64")
                })?;
            if metadata.total_goal < job_initial_total || metadata.total_goal > upper {
                return Err(metadata_error(
                    "totalGoal",
                    format!(
                        "stored total goal {} is outside [{job_initial_total}, {upper}]",
                        metadata.total_goal
                    ),
                ));
            }
            if phase == ResumePhase::Completed && metadata.mcs_count < metadata.total_goal {
                return Err(metadata_error(
                    "mcsCount",
                    format!(
                        "a completed state has mcs {} below its total goal {}",
                        metadata.mcs_count, metadata.total_goal
                    ),
                ));
            }
        }
    }

    Ok(())
}

/// Maps the wire entries into one slot per declared global tracker, in ascending tracker-index order.
fn map_jump_statistics(
    entries: &[McsJumpStatistics],
    tracker_count: u32,
) -> Result<Vec<JumpStatistics>, StateError> {
    if entries.is_empty() {
        return Ok(Vec::new());
    }
    let count = tracker_count as usize;
    let mut slots: Vec<Option<JumpStatistics>> = vec![None; count];
    for entry in entries {
        let index = entry.global_tracker_index as usize;
        if index >= count || slots[index].is_some() {
            return Err(StateError::Histogram {
                tracker: index,
                field: "globalTrackerIndex",
                detail: format!(
                    "duplicate or out-of-range global tracker index in a {count}-tracker document"
                ),
            });
        }
        slots[index] = Some(map_jump_statistics_entry(entry));
    }
    let mut mapped = Vec::with_capacity(count);
    for (index, slot) in slots.into_iter().enumerate() {
        mapped.push(slot.ok_or_else(|| StateError::Histogram {
            tracker: index,
            field: "globalTrackerIndex",
            detail: "the jumpStatistics entries do not cover every global tracker".to_owned(),
        })?);
    }
    Ok(mapped)
}

fn map_jump_statistics_entry(entry: &McsJumpStatistics) -> JumpStatistics {
    JumpStatistics {
        edge: map_histogram(&entry.edge),
        positive_conf: map_histogram(&entry.positive_configuration),
        negative_conf: map_histogram(&entry.negative_configuration),
        total: map_histogram(&entry.total),
        accepted_count: entry.accepted_count,
    }
}

fn map_histogram(histogram: &McsHistogram) -> JumpHistogram {
    JumpHistogram {
        min_ev: histogram.min_ev,
        max_ev: histogram.max_ev,
        inverse_step: histogram.bins.len() as f64 / (histogram.max_ev - histogram.min_ev),
        underflow: histogram.underflow,
        overflow: histogram.overflow,
        bins: histogram.bins.clone(),
    }
}

fn mobility_masks(job: &JobPackage) -> Result<Vec<u64>, StateError> {
    crate::context::mobility::masks_for_job(job)
        .map_err(|error| metadata_error("trackerCounts", error.to_string()))
}

fn mobile_count(job: &JobPackage, lattice: &[u8]) -> Result<u32, StateError> {
    let masks = mobility_masks(job)?;
    let positions = job.model.counts.position_count as usize;
    if positions == 0 {
        return Ok(0);
    }
    let mut count = 0_u32;
    for (environment, &particle) in lattice.iter().enumerate() {
        let position = environment % positions;
        if particle != 0
            && usize::from(particle) < 64
            && masks
                .get(position)
                .is_some_and(|mask| mask & (1_u64 << particle) != 0)
        {
            count = count.checked_add(1).ok_or_else(|| {
                metadata_error(
                    "trackerCounts",
                    "the mobile environment count does not fit u32",
                )
            })?;
        }
    }
    Ok(count)
}

fn ascending_environments(job: &JobPackage, lattice: &[u8]) -> Result<Vec<u32>, StateError> {
    let masks = mobility_masks(job)?;
    let positions = job.model.counts.position_count as usize;
    if positions == 0 {
        return Ok(Vec::new());
    }
    Ok(lattice
        .iter()
        .enumerate()
        .filter_map(|(environment, &particle)| {
            let position = environment % positions;
            let mobile = particle != 0
                && usize::from(particle) < 64
                && masks
                    .get(position)
                    .is_some_and(|mask| mask & (1_u64 << particle) != 0);
            mobile.then_some(environment as u32)
        })
        .collect())
}

fn round_up_100(value: u64) -> Option<u64> {
    value.checked_add(99)?.checked_div(100)?.checked_mul(100)
}

fn missing_tracker(field: &'static str, expected: u32) -> StateError {
    StateError::TrackerCount {
        field,
        expected,
        found: 0,
    }
}

fn metadata_error(field: &'static str, detail: impl Into<String>) -> StateError {
    StateError::Metadata {
        field,
        detail: detail.into(),
    }
}

#[cfg(test)]
mod tests {
    use mocassin_state::{McsHistogram, McsJumpStatistics};

    use super::map_jump_statistics;

    fn histogram() -> McsHistogram {
        McsHistogram {
            min_ev: 0.0,
            max_ev: 5.0,
            bins: vec![0; 1000],
            underflow: 0,
            overflow: 0,
        }
    }

    fn entry(index: u32) -> McsJumpStatistics {
        McsJumpStatistics {
            global_tracker_index: index,
            particle_index: 1,
            transition_index: 0,
            accepted_count: u64::from(index),
            edge: histogram(),
            positive_configuration: histogram(),
            negative_configuration: histogram(),
            total: histogram(),
        }
    }

    #[test]
    fn duplicate_and_out_of_range_histogram_slots_are_rejected() {
        let duplicate = [entry(0), entry(0)];
        assert!(map_jump_statistics(&duplicate, 2).is_err());

        let out_of_range = [entry(2)];
        assert!(map_jump_statistics(&out_of_range, 2).is_err());
    }

    #[test]
    fn a_missing_histogram_slot_is_rejected() {
        let gap = [entry(0)];
        assert!(map_jump_statistics(&gap, 2).is_err());
    }

    #[test]
    fn permuted_histogram_entries_are_keyed_by_index() {
        let mut first = entry(0);
        first.accepted_count = 111;
        let mut second = entry(1);
        second.accepted_count = 222;
        let mapped = map_jump_statistics(&[second, first], 2).expect("one-cover permuted entries");
        assert_eq!(mapped[0].accepted_count, 111);
        assert_eq!(mapped[1].accepted_count, 222);
    }

    #[test]
    fn an_empty_histogram_array_maps_to_an_empty_vector() {
        assert_eq!(
            map_jump_statistics(&[], 0).expect("empty"),
            Vec::<super::JumpStatistics>::new()
        );
    }
}
