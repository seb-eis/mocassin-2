// SPDX-License-Identifier: MIT

//! The solver-side MMC resume payload, validation, and restore helpers.
//!
//! Step 18A owns the neutral `.mcs` document; the Step 18B `state::ResumeAdapter` owns the KMC mapping. This
//! module owns the MMC payload and the shared validation rules used by both the adapter and the engine.

use mocassin_types::ParticleId;

use crate::context::ParticleCounters;

use super::outcome::MmcGoals;
use super::statistics::MmcEnergySample;

/// The completion rule applied to a `.mcs` `completed` state relative to the MMC target.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum MmcCompletionRule {
    /// Normal 17C rule: `completed` requires `mcs >= target_mcs`.
    #[default]
    Normal,
    /// Extension-owned completion: a `completed` state below the target is accepted for a normal
    /// run with active MMCFE and a matching completed `mmcfe.db`.
    ExtensionOwned,
}

/// The resume phase derived from the writer's `abortReason` and the job configuration.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum MmcResumePhase {
    /// An in-progress or aborted run that continues from the restored state.
    Run,
    /// The target was completed; the context returns `AlreadyCompleted`.
    Completed,
    /// The equilibrium break check terminated the run; the engine returns `EquilibriumReached`.
    Equilibrium,
}

/// The solver-side resume payload consumed by [`super::MmcEngine`].
#[derive(Clone, Debug, PartialEq)]
pub struct MmcResumeState {
    /// The classified resume phase.
    pub phase: MmcResumePhase,
    /// The derived MMC goals (`target_mcsp × initial-lattice classified mobile count`, rounded up to 100).
    pub goals: MmcGoals,
    /// Cumulative wall time before this invocation.
    pub wall_time_s: f64,
    /// Restored energy samples, strictly increasing in `mcs`.
    pub energy_samples: Vec<MmcEnergySample>,
}

/// Validates the per-particle MMC counters against the run totals.
///
/// Returns a short reason string on failure; the adapter maps it to a metadata error and the engine to
/// `ResumeMismatch { what: "counters" }`.
pub(crate) fn validate_counters(
    counters: &[ParticleCounters],
    cycles: u64,
    mcs: u64,
) -> Result<(), &'static str> {
    let mut success = 0_u64;
    let mut rejected = 0_u64;
    let mut blocked = 0_u64;
    for counter in counters {
        if counter.skip != 0 || counter.start_unstable != 0 || counter.end_unstable != 0 {
            return Err("MMC counters must keep skip/startUnstable/endUnstable zero");
        }
        success = success
            .checked_add(counter.success)
            .ok_or("MMC success counter sum overflows u64")?;
        rejected = rejected
            .checked_add(counter.rejected)
            .ok_or("MMC rejected counter sum overflows u64")?;
        blocked = blocked
            .checked_add(counter.blocked)
            .ok_or("MMC blocked counter sum overflows u64")?;
    }
    if success != mcs {
        return Err("MMC success counter sum must equal mcsCount");
    }
    let total = success
        .checked_add(rejected)
        .and_then(|value| value.checked_add(blocked))
        .ok_or("MMC counter total overflows u64")?;
    if total != cycles {
        return Err("MMC counter total must equal cycleCount");
    }
    Ok(())
}

/// Validates the energy-sample series: finite values, strictly increasing `mcs`, and within `mcs_count`.
pub(crate) fn validate_samples(
    samples: &[MmcEnergySample],
    mcs_count: u64,
) -> Result<(), &'static str> {
    let mut previous: Option<u64> = None;
    for sample in samples {
        if !sample.lattice_energy_ev.is_finite() || !sample.mean_accepted_delta_ev.is_finite() {
            return Err("MMC energy samples must be finite");
        }
        if sample.mcs > mcs_count {
            return Err("MMC energy sample mcs must not exceed mcsCount");
        }
        if previous.is_some_and(|previous| sample.mcs <= previous) {
            return Err("MMC energy sample mcs values must be strictly increasing");
        }
        previous = Some(sample.mcs);
    }
    Ok(())
}

/// Returns whether the resumed lattice has the same per-particle-id counts as the job's initial lattice.
pub(crate) fn lattice_counts_match_particles(
    lattice: &[ParticleId],
    initial: &[ParticleId],
    particle_count: u32,
) -> bool {
    counts_match(
        lattice.iter().map(|particle| particle.get()),
        initial.iter().map(|particle| particle.get()),
        particle_count,
    )
}

/// Returns whether the decoded encoded lattice has the same per-particle-id counts as the job's initial lattice.
pub(crate) fn lattice_counts_match_bytes(
    lattice: &[u8],
    initial: &[ParticleId],
    particle_count: u32,
) -> bool {
    counts_match(
        lattice.iter().copied(),
        initial.iter().map(|particle| particle.get()),
        particle_count,
    )
}

fn counts_match(
    lattice: impl Iterator<Item = u8>,
    initial: impl Iterator<Item = u8>,
    particle_count: u32,
) -> bool {
    let Ok(pc) = usize::try_from(particle_count) else {
        return false;
    };
    if pc == 0 {
        return false;
    }
    let mut counts = vec![0_u64; pc];
    for particle in lattice {
        let Some(slot) = counts.get_mut(usize::from(particle)) else {
            return false;
        };
        *slot = slot.saturating_add(1);
    }
    for particle in initial {
        let Some(slot) = counts.get_mut(usize::from(particle)) else {
            return false;
        };
        if *slot == 0 {
            return false;
        }
        *slot -= 1;
    }
    counts.iter().all(|&count| count == 0)
}

#[cfg(test)]
mod tests {
    use mocassin_types::ParticleId;

    use super::{validate_counters, validate_samples};
    use crate::context::ParticleCounters;
    use crate::mmc::MmcEnergySample;

    fn counter(success: u64, rejected: u64, blocked: u64) -> ParticleCounters {
        ParticleCounters {
            skip: 0,
            success,
            rejected,
            blocked,
            start_unstable: 0,
            end_unstable: 0,
        }
    }

    #[test]
    fn mmc_counter_validation_rejects_each_inconsistency() {
        assert!(validate_counters(&[counter(2, 1, 1)], 4, 2).is_ok());

        let mut skip = counter(2, 1, 1);
        skip.skip = 1;
        assert!(validate_counters(&[skip], 4, 2).is_err());
        let mut unstable = counter(2, 1, 1);
        unstable.start_unstable = 1;
        assert!(validate_counters(&[unstable], 4, 2).is_err());
        let mut end = counter(2, 1, 1);
        end.end_unstable = 1;
        assert!(validate_counters(&[end], 4, 2).is_err());
        assert!(validate_counters(&[counter(1, 1, 1)], 3, 2).is_err());
        assert!(validate_counters(&[counter(2, 1, 0)], 4, 2).is_err());
    }

    #[test]
    fn mmc_lattice_count_validation_rejects_each_particle_count_mismatch() {
        let initial = [ParticleId::new(0), ParticleId::new(1), ParticleId::new(2)];
        let same = [ParticleId::new(2), ParticleId::new(0), ParticleId::new(1)];
        let changed = [ParticleId::new(2), ParticleId::new(2), ParticleId::new(1)];
        assert!(super::lattice_counts_match_particles(&same, &initial, 3));
        assert!(!super::lattice_counts_match_particles(
            &changed, &initial, 3
        ));
        assert!(!super::lattice_counts_match_bytes(&[2, 2, 1], &initial, 3));
        assert!(!super::lattice_counts_match_bytes(&[0, 1, 9], &initial, 3));
    }

    #[test]
    fn mmc_energy_sample_validation_requires_strict_increasing_mcs() {
        let sample = |mcs| MmcEnergySample {
            mcs,
            lattice_energy_ev: 0.0,
            mean_accepted_delta_ev: 0.0,
        };
        assert!(validate_samples(&[sample(0)], 10).is_ok());
        assert!(validate_samples(&[sample(0), sample(0)], 10).is_err());
        assert!(validate_samples(&[sample(5), sample(5)], 10).is_err());
        assert!(validate_samples(&[sample(5), sample(4)], 10).is_err());
        assert!(validate_samples(&[sample(11)], 10).is_err());
        let mut bad = sample(1);
        bad.lattice_energy_ev = f64::NAN;
        assert!(validate_samples(&[bad], 10).is_err());
    }
}
