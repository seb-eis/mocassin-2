// SPDX-License-Identifier: MIT

//! Semantic validation of the neutral `.mcs` document.

use mocassin_rng::{RNG_ALGORITHM, RNG_STATE_BYTES, RngStateV1};
use mocassin_types::SimulationKind;

use crate::document::{
    MCS_FORMAT, MCS_FORMAT_VERSION, MCS_JUMP_HISTOGRAM_BINS, McsHistogram, McsPhase, McsState,
    McsTrackerCounts, McsUnits,
};
use crate::error::StateError;

/// The job values a decoded state is bound to before resume.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct McsBinding<'a> {
    /// The parameterized model signature.
    pub model_signature: &'a str,
    /// The SHA-256 of the job seed.
    pub seed_hash: &'a str,
    /// The package job id.
    pub job_id: u32,
    /// The job kind.
    pub kind: SimulationKind,
    /// The supercell size.
    pub lattice_size: [u32; 3],
    /// The P1 position count.
    pub position_count: u32,
    /// The compiled particle count.
    pub particle_count: u32,
}

impl McsState {
    /// Validates the document against the version-1 schema.
    ///
    /// # Errors
    ///
    /// Returns the first malformed or inconsistent field with actionable context.
    pub fn validate(&self) -> Result<(), StateError> {
        if self.format != MCS_FORMAT {
            return Err(StateError::Format {
                found: self.format.clone(),
            });
        }
        if self.format_version != MCS_FORMAT_VERSION {
            return Err(StateError::UnsupportedVersion {
                found: self.format_version,
                supported: MCS_FORMAT_VERSION,
            });
        }

        let metadata = &self.metadata;
        validate_created_utc(&metadata.created_utc)?;
        for (field, value) in [
            ("solverVersion", metadata.solver_version.as_str()),
            ("modelSignature", metadata.model_signature.as_str()),
            ("seedHash", metadata.seed_hash.as_str()),
        ] {
            if value.is_empty() {
                return Err(metadata_error(field, "must not be empty"));
            }
        }
        if !is_lower_hex_64(&metadata.model_signature) {
            return Err(metadata_error(
                "modelSignature",
                "must be 64 lowercase hexadecimal characters",
            ));
        }
        if !is_lower_hex_64(&metadata.seed_hash) {
            return Err(metadata_error(
                "seedHash",
                "must be 64 lowercase hexadecimal characters",
            ));
        }

        if !metadata.temperature_k.is_finite() || metadata.temperature_k <= 0.0 {
            return Err(StateError::NonFinite {
                field: "temperatureK",
            });
        }
        if !metadata.electric_field_vm.is_finite() || metadata.electric_field_vm < 0.0 {
            return Err(StateError::NonFinite {
                field: "electricFieldVm",
            });
        }
        let direction_norm = metadata
            .electric_field_direction
            .iter()
            .map(|value| value * value)
            .sum::<f64>()
            .sqrt();
        if !direction_norm.is_finite() {
            return Err(StateError::NonFinite {
                field: "electricFieldDirection",
            });
        }
        if metadata.electric_field_vm > 0.0 && (direction_norm - 1.0).abs() > 1e-6 {
            return Err(metadata_error(
                "electricFieldDirection",
                "must be normalized when the field modulus is non-zero",
            ));
        }

        let [a, b, c] = metadata.lattice_size;
        if a == 0 || b == 0 || c == 0 {
            return Err(metadata_error("latticeSize", "axes must be non-zero"));
        }
        if metadata.position_count == 0 {
            return Err(metadata_error("positionCount", "must be non-zero"));
        }
        if metadata.particle_count == 0 {
            return Err(metadata_error("particleCount", "must be non-zero"));
        }
        let determinant = cell_determinant(&metadata.cell_vectors_angstrom);
        if !determinant.is_finite() || determinant == 0.0 {
            return Err(metadata_error(
                "cellVectorsAngstrom",
                "must be a finite, non-singular 3x3 matrix",
            ));
        }

        let particle_count = metadata.particle_count as usize;
        for (field, found) in [
            ("particleCharges", metadata.particle_charges.len()),
            ("particleSymbols", metadata.particle_symbols.len()),
            (
                "particleVacancyFlags",
                metadata.particle_vacancy_flags.len(),
            ),
        ] {
            if found != particle_count {
                return Err(StateError::TrackerCount {
                    field,
                    expected: metadata.particle_count,
                    found,
                });
            }
        }
        if metadata
            .particle_charges
            .iter()
            .any(|value| !value.is_finite())
        {
            return Err(StateError::NonFinite {
                field: "particleCharges",
            });
        }

        let environment_count = u64::from(a)
            .checked_mul(u64::from(b))
            .and_then(|value| value.checked_mul(u64::from(c)))
            .and_then(|value| value.checked_mul(u64::from(metadata.position_count)))
            .ok_or_else(|| metadata_error("latticeSize", "A*B*C*positionCount overflows u64"))?;
        let expected_lattice = usize::try_from(environment_count)
            .map_err(|_| metadata_error("latticeSize", "A*B*C*positionCount does not fit usize"))?;
        if self.lattice.len() != expected_lattice {
            return Err(StateError::LatticeLength {
                expected: environment_count,
                found: self.lattice.len(),
            });
        }
        for (environment, value) in self.lattice.iter().copied().enumerate() {
            if u32::from(value) >= metadata.particle_count {
                return Err(StateError::ParticleIndex {
                    environment,
                    value,
                    particle_count: metadata.particle_count,
                });
            }
        }

        if self.counters.len() != particle_count {
            return Err(StateError::TrackerCount {
                field: "counters",
                expected: metadata.particle_count,
                found: self.counters.len(),
            });
        }
        for (index, counter) in self.counters.iter().enumerate() {
            if counter.particle_index != index as u32 {
                return Err(metadata_error(
                    "counters",
                    "particleIndex must equal the array position",
                ));
            }
        }
        if metadata.mcs_count > metadata.cycle_count {
            return Err(metadata_error("mcsCount", "must not exceed cycleCount"));
        }

        require_finite_non_negative("simulatedTimeS", metadata.simulated_time_s)?;
        let wall_time_s = metadata.wall_time_s.ok_or(StateError::MissingWallTime)?;
        require_finite_non_negative("wallTimeS", wall_time_s)?;
        require_finite_positive("normalizationFactor", metadata.normalization_factor)?;
        require_finite_positive(
            "fixedNormalizationFactor",
            metadata.fixed_normalization_factor,
        )?;
        require_finite_non_negative("rawMaxJumpProbability", metadata.raw_max_jump_probability)?;
        if !metadata.lattice_energy_ev.is_finite() {
            return Err(StateError::NonFinite {
                field: "latticeEnergyEv",
            });
        }

        match metadata.kind {
            SimulationKind::Kmc => {
                self.validate_kmc(environment_count)?;
            }
            SimulationKind::Mmc => {
                self.validate_mmc()?;
            }
        }

        if let Some(positions) = &self.particle_positions {
            if positions.len() != metadata.tracker_counts.mobile as usize {
                return Err(StateError::TrackerCount {
                    field: "particlePositions",
                    expected: metadata.tracker_counts.mobile,
                    found: positions.len(),
                });
            }
            if positions
                .iter()
                .any(|position| u64::from(*position) >= environment_count)
            {
                return Err(StateError::MobileMapping {
                    detail: "particlePositions contains an out-of-range environment".to_owned(),
                });
            }
        }

        if metadata.rng_algorithm != RNG_ALGORITHM {
            return Err(StateError::RngState {
                detail: format!(
                    "rngAlgorithm is {:?}; expected {RNG_ALGORITHM:?}",
                    metadata.rng_algorithm
                ),
            });
        }
        if metadata.rng_state.len() != RNG_STATE_BYTES {
            return Err(StateError::RngState {
                detail: format!(
                    "rngState is {} bytes; expected {RNG_STATE_BYTES}",
                    metadata.rng_state.len()
                ),
            });
        }
        RngStateV1::from_bytes(&metadata.rng_state).map_err(|error| StateError::RngState {
            detail: error.to_string(),
        })?;
        match metadata.abort_reason.as_str() {
            "running" | "prerun" | "completed" | "equilibrium" | "timeLimit" | "rateLimit"
            | "cancelled" | "error" => {}
            other => {
                return Err(metadata_error(
                    "abortReason",
                    format!("unknown v1 reason {other:?}"),
                ));
            }
        }
        if metadata.units != McsUnits::v1() {
            return Err(metadata_error(
                "units",
                "must be energy=eV, time=s, length=angstrom, tracker=fractional",
            ));
        }
        if let Some(runner) = &metadata.runner {
            if runner.os.is_empty() {
                return Err(metadata_error("runner.os", "must not be empty"));
            }
            if runner.arch.is_empty() {
                return Err(metadata_error("runner.arch", "must not be empty"));
            }
        }

        Ok(())
    }

    /// Validates the document and its binding to a job.
    ///
    /// # Errors
    ///
    /// Returns a `Binding` error for the first mismatched identity field.
    pub fn validate_against(&self, binding: &McsBinding<'_>) -> Result<(), StateError> {
        self.validate()?;
        let metadata = &self.metadata;
        if metadata.model_signature != binding.model_signature {
            return Err(binding_error(
                "modelSignature",
                binding.model_signature,
                &metadata.model_signature,
            ));
        }
        if metadata.seed_hash != binding.seed_hash {
            return Err(binding_error(
                "seedHash",
                binding.seed_hash,
                &metadata.seed_hash,
            ));
        }
        if metadata.job_id != binding.job_id {
            return Err(binding_error(
                "jobId",
                &binding.job_id.to_string(),
                &metadata.job_id.to_string(),
            ));
        }
        if metadata.kind != binding.kind {
            return Err(binding_error(
                "kind",
                binding.kind.as_str(),
                metadata.kind.as_str(),
            ));
        }
        if metadata.lattice_size != binding.lattice_size {
            return Err(binding_error(
                "latticeSize",
                &format!("{:?}", binding.lattice_size),
                &format!("{:?}", metadata.lattice_size),
            ));
        }
        if metadata.position_count != binding.position_count {
            return Err(binding_error(
                "positionCount",
                &binding.position_count.to_string(),
                &metadata.position_count.to_string(),
            ));
        }
        if metadata.particle_count != binding.particle_count {
            return Err(binding_error(
                "particleCount",
                &binding.particle_count.to_string(),
                &metadata.particle_count.to_string(),
            ));
        }
        Ok(())
    }

    fn validate_kmc(&self, environment_count: u64) -> Result<(), StateError> {
        if self.metadata.prerun_goal > self.metadata.total_goal {
            return Err(metadata_error("prerunGoal", "must not exceed totalGoal"));
        }
        let counts = self.metadata.tracker_counts;
        let global = self
            .global_trackers
            .as_deref()
            .ok_or(StateError::TrackerCount {
                field: "globalTrackers",
                expected: counts.global,
                found: 0,
            })?;
        let mobile = self
            .mobile_trackers
            .as_deref()
            .ok_or(StateError::TrackerCount {
                field: "mobileTrackers",
                expected: counts.mobile,
                found: 0,
            })?;
        let static_ = self
            .static_trackers
            .as_deref()
            .ok_or(StateError::TrackerCount {
                field: "staticTrackers",
                expected: counts.static_,
                found: 0,
            })?;
        let mapping = self
            .mobile_mapping
            .as_deref()
            .ok_or(StateError::TrackerCount {
                field: "mobileMapping",
                expected: counts.mobile,
                found: 0,
            })?;
        let jump = self
            .jump_statistics
            .as_deref()
            .ok_or(StateError::TrackerCount {
                field: "jumpStatistics",
                expected: counts.global,
                found: 0,
            })?;

        for (field, expected, found) in [
            ("globalTrackers", counts.global, global.len()),
            ("mobileTrackers", counts.mobile, mobile.len()),
            ("staticTrackers", counts.static_, static_.len()),
            ("mobileMapping", counts.mobile, mapping.len()),
        ] {
            if expected as usize != found {
                return Err(StateError::TrackerCount {
                    field,
                    expected,
                    found,
                });
            }
        }
        if global
            .iter()
            .chain(mobile)
            .chain(static_)
            .any(|vector| vector.iter().any(|component| !component.is_finite()))
        {
            return Err(StateError::NonFinite { field: "trackers" });
        }
        validate_mobile_mapping(mapping, &self.lattice, counts.mobile)?;
        if jump.is_empty() {
            return validate_energy_samples(self, environment_count);
        }
        if jump.len() != counts.global as usize {
            return Err(StateError::TrackerCount {
                field: "jumpStatistics",
                expected: counts.global,
                found: jump.len(),
            });
        }
        let mut seen = vec![false; counts.global as usize];
        for (tracker, entry) in jump.iter().enumerate() {
            let index = entry.global_tracker_index as usize;
            if index >= seen.len() || seen[index] {
                return Err(StateError::Histogram {
                    tracker,
                    field: "globalTrackerIndex",
                    detail: "must be unique and below trackerCounts.global".to_owned(),
                });
            }
            seen[index] = true;
            if entry.particle_index >= self.metadata.particle_count {
                return Err(StateError::Histogram {
                    tracker,
                    field: "particleIndex",
                    detail: "must be below particleCount".to_owned(),
                });
            }
            validate_histogram(tracker, "edge", &entry.edge)?;
            validate_histogram(
                tracker,
                "positiveConfiguration",
                &entry.positive_configuration,
            )?;
            validate_histogram(
                tracker,
                "negativeConfiguration",
                &entry.negative_configuration,
            )?;
            validate_histogram(tracker, "total", &entry.total)?;
        }
        if seen.iter().any(|value| !value) {
            return Err(StateError::Histogram {
                tracker: 0,
                field: "globalTrackerIndex",
                detail: "jumpStatistics must cover every global tracker exactly once".to_owned(),
            });
        }

        validate_energy_samples(self, environment_count)?;
        Ok(())
    }

    fn validate_mmc(&self) -> Result<(), StateError> {
        if self.metadata.phase != McsPhase::Run {
            return Err(metadata_error("phase", "MMC documents must be \"run\""));
        }
        if self.metadata.tracker_counts != McsTrackerCounts::zeroed() {
            return Err(metadata_error(
                "trackerCounts",
                "MMC documents must have zero tracker counts",
            ));
        }
        reject_non_empty("globalTrackers", self.global_trackers.as_deref())?;
        reject_non_empty("mobileTrackers", self.mobile_trackers.as_deref())?;
        reject_non_empty("staticTrackers", self.static_trackers.as_deref())?;
        reject_non_empty("mobileMapping", self.mobile_mapping.as_deref())?;
        reject_non_empty("jumpStatistics", self.jump_statistics.as_deref())?;
        if self.metadata.prerun_goal != 0 {
            return Err(metadata_error("prerunGoal", "must be zero for MMC"));
        }
        if self.metadata.total_goal != 0 {
            return Err(metadata_error("totalGoal", "must be zero for MMC"));
        }
        if self.metadata.simulated_time_s != 0.0 {
            return Err(metadata_error("simulatedTimeS", "must be zero for MMC"));
        }
        if self.metadata.normalization_factor != 1.0 {
            return Err(metadata_error("normalizationFactor", "must be one for MMC"));
        }
        if self.metadata.fixed_normalization_factor != 1.0 {
            return Err(metadata_error(
                "fixedNormalizationFactor",
                "must be one for MMC",
            ));
        }
        if self.metadata.raw_max_jump_probability != 0.0 {
            return Err(metadata_error(
                "rawMaxJumpProbability",
                "must be zero for MMC",
            ));
        }
        validate_energy_samples(self, self.lattice.len() as u64)?;
        Ok(())
    }
}

fn binding_error(field: &'static str, expected: &str, found: &str) -> StateError {
    StateError::Binding {
        field,
        expected: expected.to_owned(),
        found: found.to_owned(),
    }
}

fn metadata_error(field: &'static str, detail: impl Into<String>) -> StateError {
    StateError::Metadata {
        field,
        detail: detail.into(),
    }
}

fn require_finite_non_negative(field: &'static str, value: f64) -> Result<(), StateError> {
    if !value.is_finite() || value < 0.0 {
        return Err(StateError::NonFinite { field });
    }
    Ok(())
}

fn require_finite_positive(field: &'static str, value: f64) -> Result<(), StateError> {
    if !value.is_finite() || value <= 0.0 {
        return Err(StateError::NonFinite { field });
    }
    Ok(())
}

fn cell_determinant(cell: &[[f64; 3]; 3]) -> f64 {
    let [a, b, c] = *cell;
    a[0] * (b[1] * c[2] - b[2] * c[1]) - a[1] * (b[0] * c[2] - b[2] * c[0])
        + a[2] * (b[0] * c[1] - b[1] * c[0])
}

fn is_lower_hex_64(value: &str) -> bool {
    value.len() == 64
        && value
            .bytes()
            .all(|byte| byte.is_ascii_digit() || (b'a'..=b'f').contains(&byte))
}

fn validate_histogram(
    tracker: usize,
    field: &'static str,
    histogram: &McsHistogram,
) -> Result<(), StateError> {
    if histogram.bins.len() != MCS_JUMP_HISTOGRAM_BINS {
        return Err(StateError::Histogram {
            tracker,
            field,
            detail: format!(
                "bins has {} entries; expected {MCS_JUMP_HISTOGRAM_BINS}",
                histogram.bins.len()
            ),
        });
    }
    if !histogram.min_ev.is_finite() || !histogram.max_ev.is_finite() {
        return Err(StateError::NonFinite { field });
    }
    if histogram.min_ev >= histogram.max_ev {
        return Err(StateError::Histogram {
            tracker,
            field,
            detail: "minEv must be less than maxEv".to_owned(),
        });
    }
    if !(histogram.max_ev - histogram.min_ev).is_finite() {
        return Err(StateError::Histogram {
            tracker,
            field,
            detail: "maxEv - minEv must be finite".to_owned(),
        });
    }
    Ok(())
}

fn validate_mobile_mapping(
    mapping: &[u32],
    lattice: &[u8],
    expected_mobile: u32,
) -> Result<(), StateError> {
    if mapping.len() != expected_mobile as usize {
        return Err(StateError::TrackerCount {
            field: "mobileMapping",
            expected: expected_mobile,
            found: mapping.len(),
        });
    }
    let environment_count = lattice.len();
    let mut seen = vec![false; environment_count];
    for &environment in mapping {
        let index = environment as usize;
        if index >= environment_count {
            return Err(StateError::MobileMapping {
                detail: format!("environment {environment} is out of range"),
            });
        }
        if seen[index] {
            return Err(StateError::MobileMapping {
                detail: format!("environment {environment} appears more than once"),
            });
        }
        if lattice[index] == 0 {
            return Err(StateError::MobileMapping {
                detail: format!("environment {environment} is void"),
            });
        }
        seen[index] = true;
    }
    for (environment, particle) in lattice.iter().copied().enumerate() {
        if particle != 0 && !seen[environment] {
            return Err(StateError::MobileMapping {
                detail: format!("non-void environment {environment} is missing"),
            });
        }
    }
    Ok(())
}

fn reject_non_empty<T>(field: &'static str, value: Option<&[T]>) -> Result<(), StateError> {
    if let Some(entries) = value
        && !entries.is_empty()
    {
        return Err(StateError::TrackerCount {
            field,
            expected: 0,
            found: entries.len(),
        });
    }
    Ok(())
}

fn validate_energy_samples(state: &McsState, environment_count: u64) -> Result<(), StateError> {
    let mut previous: Option<u64> = None;
    for sample in &state.energy_samples {
        if sample.mcs > state.metadata.mcs_count
            || previous.is_some_and(|previous| sample.mcs <= previous)
        {
            return Err(metadata_error(
                "energySamples",
                "mcs values must be strictly increasing and at most mcsCount",
            ));
        }
        previous = Some(sample.mcs);
        if !sample.lattice_energy_ev.is_finite() || !sample.accepted_delta_ev.is_finite() {
            return Err(StateError::NonFinite {
                field: "energySamples",
            });
        }
    }
    if let Some(positions) = &state.particle_positions
        && positions.len() == state.metadata.tracker_counts.mobile as usize
        && positions
            .iter()
            .any(|position| u64::from(*position) >= environment_count)
    {
        return Err(StateError::MobileMapping {
            detail: "particlePositions contains an out-of-range environment".to_owned(),
        });
    }
    Ok(())
}

/// Validates an ISO-8601 UTC timestamp with a `Z` or `+00:00` offset.
pub(crate) fn validate_created_utc(value: &str) -> Result<(), StateError> {
    let bytes = value.as_bytes();
    if bytes.len() < 20
        || bytes.get(4) != Some(&b'-')
        || bytes.get(7) != Some(&b'-')
        || bytes.get(10) != Some(&b'T')
        || bytes.get(13) != Some(&b':')
        || bytes.get(16) != Some(&b':')
    {
        return Err(metadata_error(
            "createdUtc",
            "must be an ISO-8601 UTC timestamp",
        ));
    }
    let year = parse_digits(bytes, 0, 4)?;
    let month = parse_digits(bytes, 5, 2)?;
    let day = parse_digits(bytes, 8, 2)?;
    let hour = parse_digits(bytes, 11, 2)?;
    let minute = parse_digits(bytes, 14, 2)?;
    let second = parse_digits(bytes, 17, 2)?;
    if !(1..=12).contains(&month)
        || day == 0
        || day > days_in_month(year, month)
        || hour > 23
        || minute > 59
        || second > 59
    {
        return Err(metadata_error(
            "createdUtc",
            "contains an out-of-range date or time field",
        ));
    }
    let mut index = 19;
    if bytes.get(index) == Some(&b'.') {
        index += 1;
        let start = index;
        while index < bytes.len() && bytes[index].is_ascii_digit() {
            index += 1;
        }
        if index == start {
            return Err(metadata_error(
                "createdUtc",
                "fractional seconds need at least one digit",
            ));
        }
    }
    match &value[index..] {
        "Z" | "+00:00" => Ok(()),
        _ => Err(metadata_error(
            "createdUtc",
            "must use Z or +00:00 and no non-UTC offset",
        )),
    }
}

fn parse_digits(bytes: &[u8], start: usize, length: usize) -> Result<i64, StateError> {
    let end = start + length;
    let Some(slice) = bytes.get(start..end) else {
        return Err(metadata_error("createdUtc", "timestamp is too short"));
    };
    let mut value = 0_i64;
    for &byte in slice {
        if !byte.is_ascii_digit() {
            return Err(metadata_error(
                "createdUtc",
                "timestamp field is not numeric",
            ));
        }
        value = value * 10 + i64::from(byte - b'0');
    }
    Ok(value)
}

fn days_in_month(year: i64, month: i64) -> i64 {
    match month {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => 31,
        4 | 6 | 9 | 11 => 30,
        2 if is_leap_year(year) => 29,
        2 => 28,
        _ => 0,
    }
}

fn is_leap_year(year: i64) -> bool {
    year % 4 == 0 && (year % 100 != 0 || year % 400 == 0)
}
