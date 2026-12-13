// SPDX-License-Identifier: MIT

//! The neutral `.mcs` v1 wire document.
//!
//! The types in this module are the complete schema from data contracts §4. They are deliberately independent of
//! the solver: they name no engine, resume payload, or context type. The writer and reader in this crate preserve
//! the field order and map-form encoding below.

use serde::{Deserialize, Serialize};
use serde_bytes::ByteBuf;

use mocassin_types::SimulationKind;

/// The top-level `.mcs` format identifier.
pub const MCS_FORMAT: &str = "mocassin.mcs";

/// The `.mcs` format version written and read by version 1.
pub const MCS_FORMAT_VERSION: u32 = 1;

/// The fixed version-1 jump-histogram bin count.
pub const MCS_JUMP_HISTOGRAM_BINS: usize = 1000;

/// One fractional displacement vector `[x, y, z]`.
pub type McsVector3 = [f64; 3];

/// The persistence phase of a state document.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum McsPhase {
    /// The KMC pre-run phase.
    Prerun,
    /// The main production run or an MMC run.
    Run,
}

impl McsPhase {
    /// Returns the wire string.
    #[must_use]
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Prerun => "prerun",
            Self::Run => "run",
        }
    }
}

/// The per-particle counters of one `.mcs` document.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct McsCounter {
    /// The particle index; it equals the array position.
    pub particle_index: u32,
    /// Frequency-precheck skips.
    pub skip: u64,
    /// Accepted state advances.
    pub success: u64,
    /// Statistically rejected attempts.
    pub rejected: u64,
    /// No-rule or blocked-site attempts.
    pub blocked: u64,
    /// S0-unstable outcomes.
    pub start_unstable: u64,
    /// S2-unstable outcomes.
    pub end_unstable: u64,
}

/// One linear jump histogram.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct McsHistogram {
    /// The inclusive lower edge in electronvolts.
    pub min_ev: f64,
    /// The exclusive upper edge in electronvolts.
    pub max_ev: f64,
    /// The bin counts.
    pub bins: Vec<u64>,
    /// Values below `min_ev`.
    pub underflow: u64,
    /// Values at or above `max_ev`.
    pub overflow: u64,
}

/// The four histograms and accepted count of one global tracker.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct McsJumpStatistics {
    /// The global tracker index.
    pub global_tracker_index: u32,
    /// The tracked particle index.
    pub particle_index: u32,
    /// The dense compiled transition (collection) index.
    pub transition_index: u32,
    /// Accepted jumps for this tracker.
    pub accepted_count: u64,
    /// Raw `Σ E_i(S1)`.
    pub edge: McsHistogram,
    /// Positive `ΔE_conf`.
    pub positive_configuration: McsHistogram,
    /// Absolute negative `ΔE_conf`.
    pub negative_configuration: McsHistogram,
    /// Total barrier including the field term.
    pub total: McsHistogram,
}

/// One energy sample.
#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct McsEnergySample {
    /// The MCS at which the sample was taken.
    pub mcs: u64,
    /// The lattice energy in electronvolts.
    pub lattice_energy_ev: f64,
    /// The mean accepted energy change in the window.
    pub accepted_delta_ev: f64,
}

/// The tracker counts declared by the document.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct McsTrackerCounts {
    /// The global tracker count.
    pub global: u32,
    /// The mobile tracker count.
    pub mobile: u32,
    /// The static tracker count.
    #[serde(rename = "static")]
    pub static_: u32,
}

impl McsTrackerCounts {
    /// Returns the all-zero MMC counts.
    #[must_use]
    pub const fn zeroed() -> Self {
        Self {
            global: 0,
            mobile: 0,
            static_: 0,
        }
    }
}

/// The fixed v1 units map.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct McsUnits {
    /// Energy unit.
    pub energy: String,
    /// Time unit.
    pub time: String,
    /// Length unit.
    pub length: String,
    /// Tracker unit.
    pub tracker: String,
}

impl McsUnits {
    /// Returns the version-1 units.
    #[must_use]
    pub fn v1() -> Self {
        Self {
            energy: "eV".to_owned(),
            time: "s".to_owned(),
            length: "angstrom".to_owned(),
            tracker: "fractional".to_owned(),
        }
    }
}

/// Optional runner provenance.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct McsRunner {
    /// Operating system.
    pub os: String,
    /// Architecture.
    pub arch: String,
    /// Rust compiler version.
    pub rust_version: String,
}

/// The self-describing metadata block.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct McsMetadata {
    /// The `mocassin-sim` release version.
    pub solver_version: String,
    /// The parameterized model signature from the `.msl`.
    pub model_signature: String,
    /// The package job id.
    pub job_id: u32,
    /// The job kind.
    pub kind: SimulationKind,
    /// The persistence phase.
    pub phase: McsPhase,
    /// The ISO-8601 UTC creation timestamp.
    pub created_utc: String,
    /// The supercell `[A, B, C]`.
    pub lattice_size: [u32; 3],
    /// The P1 position count per unit cell.
    pub position_count: u32,
    /// The compiled particle count including void.
    pub particle_count: u32,
    /// The Cartesian cell vectors in ångström.
    pub cell_vectors_angstrom: [[f64; 3]; 3],
    /// The charge number per particle index.
    pub particle_charges: Vec<f64>,
    /// The symbol per particle index.
    pub particle_symbols: Vec<String>,
    /// The vacancy flag per particle index.
    pub particle_vacancy_flags: Vec<bool>,
    /// The temperature in kelvin.
    pub temperature_k: f64,
    /// The electric-field modulus in volts per metre.
    pub electric_field_vm: f64,
    /// The normalized Cartesian field direction.
    pub electric_field_direction: [f64; 3],
    /// The tracker counts.
    pub tracker_counts: McsTrackerCounts,
    /// The total attempt count.
    pub cycle_count: u64,
    /// The cumulative accepted state-advance count.
    pub mcs_count: u64,
    /// The target successful steps per mobile particle.
    pub target_mcsp: u64,
    /// The simulated KMC time in seconds.
    pub simulated_time_s: f64,
    /// The cumulative wall time at this write.
    pub wall_time_s: Option<f64>,
    /// `K_norm`.
    pub normalization_factor: f64,
    /// `K_fix`.
    pub fixed_normalization_factor: f64,
    /// The observed raw maximum jump probability.
    pub raw_max_jump_probability: f64,
    /// The pre-run target in accepted MCS.
    pub prerun_goal: u64,
    /// The effective cumulative completion target.
    pub total_goal: u64,
    /// The current total lattice energy in electronvolts.
    pub lattice_energy_ev: f64,
    /// The opaque solver state flags.
    pub flags: u64,
    /// The RNG algorithm string.
    pub rng_algorithm: String,
    /// The 64-byte `RngStateV1` blob.
    pub rng_state: ByteBuf,
    /// The abort reason.
    pub abort_reason: String,
    /// The SHA-256 of the job seed.
    pub seed_hash: String,
    /// The units map.
    pub units: McsUnits,
    /// Optional runner provenance.
    pub runner: Option<McsRunner>,
}

/// The complete version-1 `.mcs` document.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct McsState {
    /// The format identifier.
    pub format: String,
    /// The format version.
    pub format_version: u32,
    /// The metadata block.
    pub metadata: McsMetadata,
    /// The particle index per linearized environment.
    pub lattice: ByteBuf,
    /// One counter entry per particle.
    pub counters: Vec<McsCounter>,
    /// The global tracker values (KMC only).
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub global_trackers: Option<Vec<McsVector3>>,
    /// The mobile tracker values (KMC only).
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub mobile_trackers: Option<Vec<McsVector3>>,
    /// The static tracker values (KMC only).
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub static_trackers: Option<Vec<McsVector3>>,
    /// The live mobile id-to-environment mapping (KMC only).
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub mobile_mapping: Option<Vec<u32>>,
    /// The per-global-tracker jump statistics (KMC only).
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub jump_statistics: Option<Vec<McsJumpStatistics>>,
    /// The energy samples (empty for 18A KMC).
    #[serde(default)]
    pub energy_samples: Vec<McsEnergySample>,
    /// Optional diagnostic positions.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub particle_positions: Option<Vec<u32>>,
}
