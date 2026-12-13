// SPDX-License-Identifier: MIT

//! Mapping the solver snapshots to the neutral `.mcs` document.

use std::time::{SystemTime, UNIX_EPOCH};

use mocassin_state::{
    ByteBuf, MCS_FORMAT, MCS_FORMAT_VERSION, McsCounter, McsEnergySample, McsHistogram,
    McsJumpStatistics, McsMetadata, McsPhase, McsState, McsTrackerCounts, McsUnits, StateError,
};
use mocassin_types::SimulationKind;

use crate::context::SimulationContext;
use crate::kmc::{JumpHistogram, JumpStatistics, StateSnapshot};
use crate::mmc::MmcStateSnapshot;

/// Maps one live KMC snapshot to a complete version-1 document.
///
/// # Errors
///
/// Returns a state error if the solver's live values cannot be labelled with the model's global tracker mapping.
pub fn kmc_state(
    snapshot: &StateSnapshot<'_>,
    created_utc: String,
) -> Result<McsState, StateError> {
    let ctx = snapshot.context;
    let metadata = McsMetadata {
        solver_version: env!("CARGO_PKG_VERSION").to_owned(),
        model_signature: ctx.job.model.signature.clone(),
        job_id: ctx.job.job_id,
        kind: SimulationKind::Kmc,
        phase: match snapshot.phase {
            crate::kmc::StatePhase::Prerun => McsPhase::Prerun,
            crate::kmc::StatePhase::Main => McsPhase::Run,
        },
        created_utc,
        lattice_size: ctx.dimensions.lattice_size(),
        position_count: ctx.dimensions.p(),
        particle_count: ctx.dimensions.pc(),
        cell_vectors_angstrom: ctx.job.model.structure.cell_vectors_ang,
        particle_charges: ctx.job.model.particle.charges.clone(),
        particle_symbols: ctx.job.model.particle.symbols.clone(),
        particle_vacancy_flags: ctx.job.model.particle.is_vacancy.clone(),
        temperature_k: ctx.job.settings.temperature_k,
        electric_field_vm: ctx.job.settings.electric_field_vm,
        electric_field_direction: if ctx.job.settings.electric_field_vm == 0.0 {
            [0.0, 0.0, 0.0]
        } else {
            ctx.job.settings.electric_field_direction
        },
        tracker_counts: McsTrackerCounts {
            global: ctx.trackers.global_tracker_count,
            mobile: ctx.trackers.mobile_count(),
            static_: ctx.trackers.static_tracker_count,
        },
        cycle_count: ctx.counters.cycles,
        mcs_count: ctx.counters.mcs,
        target_mcsp: ctx.job.settings.target_mcsp,
        simulated_time_s: ctx.time_s,
        wall_time_s: Some(snapshot.wall_time_s),
        normalization_factor: ctx.normalization.k_norm,
        fixed_normalization_factor: ctx.normalization.k_fix,
        raw_max_jump_probability: ctx.normalization.raw_max,
        prerun_goal: snapshot.goals.pre_run,
        total_goal: snapshot.goals.total,
        lattice_energy_ev: ctx.lattice_energy_ev,
        flags: ctx.state_flags,
        rng_algorithm: mocassin_rng::RNG_ALGORITHM.to_owned(),
        rng_state: ByteBuf::from(ctx.rng.export_state().to_bytes().to_vec()),
        abort_reason: snapshot.abort_reason.to_owned(),
        seed_hash: mocassin_rng::seed_hash(&ctx.job.seed),
        units: McsUnits::v1(),
        runner: None,
    };

    let lattice = ByteBuf::from(
        ctx.lattice
            .particles()
            .iter()
            .map(|particle| particle.get())
            .collect::<Vec<u8>>(),
    );
    let counters = ctx
        .counters
        .per_particle
        .iter()
        .enumerate()
        .map(|(index, counter)| McsCounter {
            particle_index: index as u32,
            skip: counter.skip,
            success: counter.success,
            rejected: counter.rejected,
            blocked: counter.blocked,
            start_unstable: counter.start_unstable,
            end_unstable: counter.end_unstable,
        })
        .collect();
    let jump_statistics = match snapshot.statistics.jump_statistics() {
        Some(entries) => Some(map_jump_statistics(ctx, entries)?),
        None => Some(Vec::new()),
    };

    Ok(McsState {
        format: MCS_FORMAT.to_owned(),
        format_version: MCS_FORMAT_VERSION,
        metadata,
        lattice,
        counters,
        global_trackers: Some(snapshot.statistics.global().to_vec()),
        mobile_trackers: Some(snapshot.statistics.mobile().to_vec()),
        static_trackers: Some(snapshot.statistics.static_().to_vec()),
        mobile_mapping: Some(ctx.trackers.mobile_positions.clone()),
        jump_statistics,
        energy_samples: Vec::new(),
        particle_positions: None,
    })
}

/// Maps one live MMC snapshot to a complete version-1 document.
pub fn mmc_state(snapshot: &MmcStateSnapshot<'_>, created_utc: String) -> McsState {
    let ctx = snapshot.context;
    let metadata = McsMetadata {
        solver_version: env!("CARGO_PKG_VERSION").to_owned(),
        model_signature: ctx.job.model.signature.clone(),
        job_id: ctx.job.job_id,
        kind: SimulationKind::Mmc,
        phase: McsPhase::Run,
        created_utc,
        lattice_size: ctx.dimensions.lattice_size(),
        position_count: ctx.dimensions.p(),
        particle_count: ctx.dimensions.pc(),
        cell_vectors_angstrom: ctx.job.model.structure.cell_vectors_ang,
        particle_charges: ctx.job.model.particle.charges.clone(),
        particle_symbols: ctx.job.model.particle.symbols.clone(),
        particle_vacancy_flags: ctx.job.model.particle.is_vacancy.clone(),
        temperature_k: ctx.job.settings.temperature_k,
        electric_field_vm: ctx.job.settings.electric_field_vm,
        electric_field_direction: if ctx.job.settings.electric_field_vm == 0.0 {
            [0.0, 0.0, 0.0]
        } else {
            ctx.job.settings.electric_field_direction
        },
        tracker_counts: McsTrackerCounts::zeroed(),
        cycle_count: ctx.counters.cycles,
        mcs_count: ctx.counters.mcs,
        target_mcsp: ctx.job.settings.target_mcsp,
        simulated_time_s: ctx.time_s,
        wall_time_s: Some(snapshot.wall_time_s),
        normalization_factor: ctx.normalization.k_norm,
        fixed_normalization_factor: ctx.normalization.k_fix,
        raw_max_jump_probability: ctx.normalization.raw_max,
        prerun_goal: 0,
        total_goal: 0,
        lattice_energy_ev: ctx.lattice_energy_ev,
        flags: ctx.state_flags,
        rng_algorithm: mocassin_rng::RNG_ALGORITHM.to_owned(),
        rng_state: ByteBuf::from(ctx.rng.export_state().to_bytes().to_vec()),
        abort_reason: snapshot.abort_reason.to_owned(),
        seed_hash: mocassin_rng::seed_hash(&ctx.job.seed),
        units: McsUnits::v1(),
        runner: None,
    };

    let lattice = ByteBuf::from(
        ctx.lattice
            .particles()
            .iter()
            .map(|particle| particle.get())
            .collect::<Vec<u8>>(),
    );
    let counters = ctx
        .counters
        .per_particle
        .iter()
        .enumerate()
        .map(|(index, counter)| McsCounter {
            particle_index: index as u32,
            skip: counter.skip,
            success: counter.success,
            rejected: counter.rejected,
            blocked: counter.blocked,
            start_unstable: counter.start_unstable,
            end_unstable: counter.end_unstable,
        })
        .collect();
    let energy_samples = snapshot
        .statistics
        .energy_samples()
        .iter()
        .map(|sample| McsEnergySample {
            mcs: sample.mcs,
            lattice_energy_ev: sample.lattice_energy_ev,
            accepted_delta_ev: sample.mean_accepted_delta_ev,
        })
        .collect();

    McsState {
        format: MCS_FORMAT.to_owned(),
        format_version: MCS_FORMAT_VERSION,
        metadata,
        lattice,
        counters,
        global_trackers: None,
        mobile_trackers: None,
        static_trackers: None,
        mobile_mapping: None,
        jump_statistics: None,
        energy_samples,
        particle_positions: None,
    }
}

fn map_jump_statistics(
    ctx: &SimulationContext,
    entries: &[JumpStatistics],
) -> Result<Vec<McsJumpStatistics>, StateError> {
    let global_count = ctx.trackers.global_tracker_count as usize;
    if entries.len() != global_count {
        return Err(StateError::TrackerMapping {
            detail: format!(
                "jump statistics has {} entries but the context has {global_count} global trackers",
                entries.len()
            ),
        });
    }
    let particle_count = ctx.dimensions.pc() as usize;
    if particle_count == 0 {
        return Err(StateError::TrackerMapping {
            detail: "the context has no compiled particles".to_owned(),
        });
    }
    let mapping = ctx.global_tracker_mapping();
    if !mapping.len().is_multiple_of(particle_count) {
        return Err(StateError::TrackerMapping {
            detail: format!(
                "global_tracker_mapping length {} is not a multiple of particleCount {particle_count}",
                mapping.len()
            ),
        });
    }
    let mut identities: Vec<Option<(u32, u32)>> = vec![None; global_count];
    for (collection, chunk) in mapping.chunks(particle_count).enumerate() {
        for (particle, &index) in chunk.iter().enumerate() {
            if index < 0 {
                continue;
            }
            let index = index as usize;
            if index >= global_count {
                return Err(StateError::TrackerMapping {
                    detail: format!(
                        "collection {collection} particle {particle} maps to tracker {index}, outside 0..{global_count}"
                    ),
                });
            }
            if identities[index].is_some() {
                return Err(StateError::TrackerMapping {
                    detail: format!("tracker {index} is mapped more than once"),
                });
            }
            identities[index] = Some((particle as u32, collection as u32));
        }
    }
    identities
        .into_iter()
        .enumerate()
        .map(|(tracker, identity)| {
            let (particle, transition) = identity.ok_or_else(|| StateError::TrackerMapping {
                detail: format!("global tracker {tracker} has no (collection, particle) mapping"),
            })?;
            let source = &entries[tracker];
            Ok(McsJumpStatistics {
                global_tracker_index: tracker as u32,
                particle_index: particle,
                transition_index: transition,
                accepted_count: source.accepted_count,
                edge: histogram(&source.edge),
                positive_configuration: histogram(&source.positive_conf),
                negative_configuration: histogram(&source.negative_conf),
                total: histogram(&source.total),
            })
        })
        .collect()
}

fn histogram(source: &JumpHistogram) -> McsHistogram {
    McsHistogram {
        min_ev: source.min_ev,
        max_ev: source.max_ev,
        bins: source.bins.clone(),
        underflow: source.underflow,
        overflow: source.overflow,
    }
}

/// Formats a `SystemTime` as the fixed 20-character UTC form used by the writer.
#[must_use]
pub(crate) fn format_utc(now: SystemTime) -> String {
    let seconds = now.duration_since(UNIX_EPOCH).unwrap_or_default().as_secs();
    let days = (seconds / 86_400) as i64;
    let day_seconds = seconds % 86_400;
    let (year, month, day) = civil_from_days(days);
    let hour = day_seconds / 3_600;
    let minute = (day_seconds % 3_600) / 60;
    let second = day_seconds % 60;
    format!("{year:04}-{month:02}-{day:02}T{hour:02}:{minute:02}:{second:02}Z")
}

fn civil_from_days(days: i64) -> (i64, u32, u32) {
    let z = days + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let day_of_era = z - era * 146_097;
    let year_of_era =
        (day_of_era - day_of_era / 1_460 + day_of_era / 36_524 - day_of_era / 146_096) / 365;
    let year = year_of_era + era * 400;
    let day_of_year = day_of_era - (365 * year_of_era + year_of_era / 4 - year_of_era / 100);
    let month_part = (5 * day_of_year + 2) / 153;
    let day = day_of_year - (153 * month_part + 2) / 5 + 1;
    let month = month_part + if month_part < 10 { 3 } else { -9 };
    let year = year + i64::from(month <= 2);
    (year, month as u32, day as u32)
}

#[cfg(test)]
mod tests {
    use std::time::{Duration, UNIX_EPOCH};

    use super::format_utc;

    #[test]
    fn format_utc_matches_known_epochs() {
        assert_eq!(format_utc(UNIX_EPOCH), "1970-01-01T00:00:00Z");
        assert_eq!(
            format_utc(UNIX_EPOCH + Duration::from_secs(1_767_225_795)),
            "2026-01-01T00:03:15Z"
        );
        assert_eq!(
            format_utc(UNIX_EPOCH + Duration::from_secs(951_782_400)),
            "2000-02-29T00:00:00Z"
        );
    }
}
