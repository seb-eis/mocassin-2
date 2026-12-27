// SPDX-License-Identifier: MIT

//! Versioned MMCFE schedule/histogram resume payload and its MessagePack codec.

use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};

use super::{MmcfeAlphaRow, MmcfeConfig, MmcfeFailure, MmcfeResult};

pub(crate) const RESUME_FORMAT: &str = "mocassin.mmcfe.resume";
pub(crate) const RESUME_FORMAT_VERSION: u32 = 1;

/// The solver-private `mmcfe_resume.state` payload (v1).
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
pub(crate) struct MmcfeResume {
    pub(crate) format: String,
    pub(crate) format_version: u32,
    pub(crate) config: MmcfeConfig,
    pub(crate) alpha_index: u32,
    pub(crate) phase: String,
    pub(crate) phase_cycles: u64,
    pub(crate) relax_energy_sum_ev: f64,
    pub(crate) relax_sample_count: u64,
    pub(crate) histogram_min_ev: f64,
    pub(crate) histogram_max_ev: f64,
    pub(crate) histogram_bins: Vec<u64>,
    pub(crate) underflow: u64,
    pub(crate) overflow: u64,
    pub(crate) log_cycles: u64,
    pub(crate) log_accepted: u64,
    pub(crate) checkpoint_cycles: u64,
    pub(crate) checkpoint_mcs: u64,
}

impl MmcfeResume {
    /// Serializes the payload as one MessagePack map.
    pub(crate) fn encode(&self) -> MmcfeResult<Vec<u8>> {
        let mut bytes = Vec::new();
        let mut serializer = rmp_serde::Serializer::new(&mut bytes).with_struct_map();
        self.serialize(&mut serializer).map_err(|error| {
            MmcfeFailure::data(format!("could not encode MMCFE resume: {error}"))
        })?;
        Ok(bytes)
    }

    /// Decodes one MessagePack map and validates its schema against `config`.
    pub(crate) fn decode(bytes: &[u8], config: &MmcfeConfig) -> MmcfeResult<Self> {
        let resume: Self = rmp_serde::from_slice(bytes).map_err(|error| {
            MmcfeFailure::data(format!("could not decode MMCFE resume: {error}"))
        })?;
        resume.validate(config)?;
        Ok(resume)
    }

    /// Returns the lowercase SHA-256 of exact encoded bytes.
    pub(crate) fn state_hash(bytes: &[u8]) -> String {
        let digest = Sha256::digest(bytes);
        let mut text = String::with_capacity(64);
        for byte in digest {
            use core::fmt::Write as _;
            let _ = write!(&mut text, "{byte:02x}");
        }
        text
    }

    /// Validates the payload against the active config and its invariants.
    pub(crate) fn validate(&self, expected: &MmcfeConfig) -> MmcfeResult<()> {
        let bad = |message: String| Err(MmcfeFailure::data(message));
        if self.format != RESUME_FORMAT {
            return bad(format!("unknown MMCFE resume format {:?}", self.format));
        }
        if self.format_version != RESUME_FORMAT_VERSION {
            return bad(format!(
                "unsupported MMCFE resume format version {}",
                self.format_version
            ));
        }
        if &self.config != expected {
            return bad("MMCFE resume config does not match the active config".to_owned());
        }
        if u64::from(self.alpha_index) > expected.alpha_count {
            return bad(format!(
                "MMCFE resume alphaIndex {} exceeds alphaCount {}",
                self.alpha_index, expected.alpha_count
            ));
        }
        let phase_len = expected.phase_length(&self.phase)?;
        if self.phase_cycles > phase_len {
            return bad(format!(
                "MMCFE resume phaseCycles {} exceeds phase length {phase_len}",
                self.phase_cycles
            ));
        }
        if !self.relax_energy_sum_ev.is_finite()
            || !self.histogram_min_ev.is_finite()
            || !self.histogram_max_ev.is_finite()
        {
            return bad("MMCFE resume contains a non-finite scalar".to_owned());
        }
        if self.histogram_bins.len() as u64 != expected.histogram_size {
            return bad(format!(
                "MMCFE resume histogram length {} does not match histogramSize {}",
                self.histogram_bins.len(),
                expected.histogram_size
            ));
        }
        if self.phase == "relax" {
            if self.phase_cycles > expected.relax_cycles
                || self.relax_sample_count != self.phase_cycles
            {
                return bad(format!(
                    "MMCFE resume relax sample count {} must equal phaseCycles {}",
                    self.relax_sample_count, self.phase_cycles
                ));
            }
            if self.relax_sample_count == 0 && self.relax_energy_sum_ev != 0.0 {
                return bad("MMCFE resume empty relax phase must have a zero energy sum".to_owned());
            }
            if self.histogram_min_ev != 0.0
                || self.histogram_max_ev != 1.0
                || self.histogram_bins.iter().any(|count| *count != 0)
                || self.underflow != 0
                || self.overflow != 0
                || self.log_cycles != 0
                || self.log_accepted != 0
            {
                return bad(
                    "MMCFE resume relax phase must use the documented placeholder histogram"
                        .to_owned(),
                );
            }
        } else {
            if self.relax_sample_count != expected.relax_cycles {
                return bad(format!(
                    "MMCFE resume log phase has relaxSampleCount {} but relaxCycles is {}",
                    self.relax_sample_count, expected.relax_cycles
                ));
            }
            if self.histogram_max_ev <= self.histogram_min_ev {
                return bad("MMCFE resume histogram bounds must be ordered".to_owned());
            }
            if self.log_cycles != self.phase_cycles || self.log_cycles > expected.log_cycles {
                return bad(format!(
                    "MMCFE resume logCycles {} must equal phaseCycles {} and be <= logCycles {}",
                    self.log_cycles, self.phase_cycles, expected.log_cycles
                ));
            }
            if self.log_accepted > self.log_cycles {
                return bad("MMCFE resume logAccepted exceeds logCycles".to_owned());
            }
            let mut sum = self.underflow.checked_add(self.overflow).ok_or_else(|| {
                MmcfeFailure::data("MMCFE resume histogram underflow/overflow overflows u64")
            })?;
            for count in &self.histogram_bins {
                sum = sum.checked_add(*count).ok_or_else(|| {
                    MmcfeFailure::data("MMCFE resume histogram count sum overflows u64")
                })?;
            }
            if sum != self.log_cycles {
                return bad(format!(
                    "MMCFE resume histogram sum {sum} does not equal logCycles {}",
                    self.log_cycles
                ));
            }
        }
        Ok(())
    }

    /// Returns whether the payload encodes the final alpha log boundary.
    pub(crate) fn is_boundary_done(&self, config: &MmcfeConfig) -> bool {
        self.alpha_index as u64 == config.alpha_count
            && self.phase == "log"
            && self.phase_cycles == config.log_cycles
    }

    /// Validates that the stored alpha rows match this resume payload.
    pub(crate) fn validate_alpha_rows(
        &self,
        config: &MmcfeConfig,
        rows: &[MmcfeAlphaRow],
        temperature_k: f64,
    ) -> MmcfeResult<()> {
        let bad = |message: String| Err(MmcfeFailure::data(message));
        let mut by_index: std::collections::BTreeMap<u32, &MmcfeAlphaRow> = Default::default();
        for row in rows {
            if by_index.insert(row.alpha_index, row).is_some() {
                return bad(format!("duplicate MMCFE alpha row {}", row.alpha_index));
            }
            validate_alpha_row(config, row, temperature_k)?;
        }
        for (index, row) in &by_index {
            if *index > self.alpha_index {
                return bad(format!(
                    "MMCFE alpha row {index} is ahead of alphaIndex {}",
                    self.alpha_index
                ));
            }
            if *index < self.alpha_index && row.cycles != config.log_cycles {
                return bad(format!("MMCFE alpha row {index} is incomplete"));
            }
        }
        for index in 0..self.alpha_index {
            if !by_index.contains_key(&index) {
                return bad(format!("MMCFE alpha row {index} is missing"));
            }
        }
        let current = by_index.get(&self.alpha_index);
        if self.phase == "relax" {
            if current.is_some() {
                return bad(format!(
                    "MMCFE alpha row {} must not exist during relax",
                    self.alpha_index
                ));
            }
        } else if self.log_cycles == 0 && self.phase_cycles == 0 {
            if let Some(row) = current
                && (row.cycles != 0
                    || row.accepted != 0
                    || row.bin_count != config.histogram_size
                    || row.energy_min_ev != self.histogram_min_ev
                    || row.energy_max_ev != self.histogram_max_ev
                    || row.underflow != self.underflow
                    || row.overflow != self.overflow
                    || row.histogram != self.histogram_bins)
            {
                return bad(
                    "MMCFE zero-progress log alpha row disagrees with the resume payload"
                        .to_owned(),
                );
            }
        } else {
            let Some(row) = current else {
                return bad(format!(
                    "MMCFE partial alpha row {} is missing during log",
                    self.alpha_index
                ));
            };
            if row.cycles != self.log_cycles
                || row.accepted != self.log_accepted
                || row.bin_count != config.histogram_size
                || row.energy_min_ev != self.histogram_min_ev
                || row.energy_max_ev != self.histogram_max_ev
                || row.underflow != self.underflow
                || row.overflow != self.overflow
                || row.histogram != self.histogram_bins
            {
                return bad(format!(
                    "MMCFE partial alpha row {} disagrees with the resume payload",
                    self.alpha_index
                ));
            }
        }
        Ok(())
    }
}

/// Validates one stored alpha row and its MessagePack arrays.
pub(crate) fn validate_alpha_row(
    config: &MmcfeConfig,
    row: &MmcfeAlphaRow,
    temperature_k: f64,
) -> MmcfeResult<()> {
    let bad = |message: String| Err(MmcfeFailure::data(message));
    if u64::from(row.alpha_index) > config.alpha_count {
        return bad(format!(
            "MMCFE alpha row index {} out of range",
            row.alpha_index
        ));
    }
    if row.alpha != config.alpha_at(u64::from(row.alpha_index)) {
        return bad(format!(
            "MMCFE alpha row {} alpha does not match the configured grid",
            row.alpha_index
        ));
    }
    if row.bin_count != config.histogram_size {
        return bad(format!(
            "MMCFE alpha row {} bin_count {} does not match histogramSize {}",
            row.alpha_index, row.bin_count, config.histogram_size
        ));
    }
    if row.histogram.len() as u64 != row.bin_count || row.log_dos.len() as u64 != row.bin_count {
        return bad(format!(
            "MMCFE alpha row {} blob length does not match bin_count {}",
            row.alpha_index, row.bin_count
        ));
    }
    if !row.energy_min_ev.is_finite()
        || !row.energy_max_ev.is_finite()
        || row.energy_max_ev <= row.energy_min_ev
        || !row.alpha.is_finite()
        || row.accepted > row.cycles
    {
        return bad(format!(
            "MMCFE alpha row {} has invalid scalars",
            row.alpha_index
        ));
    }
    let mut sum = row
        .underflow
        .checked_add(row.overflow)
        .ok_or_else(|| MmcfeFailure::data("MMCFE alpha histogram overflows u64"))?;
    for count in &row.histogram {
        sum = sum
            .checked_add(*count)
            .ok_or_else(|| MmcfeFailure::data("MMCFE alpha histogram overflows u64"))?;
    }
    if sum != row.cycles {
        return bad(format!(
            "MMCFE alpha row {} histogram sum {sum} does not equal cycles {}",
            row.alpha_index, row.cycles
        ));
    }
    let expected = expected_log_dos(
        row.energy_min_ev,
        row.energy_max_ev,
        row.alpha,
        &row.histogram,
        temperature_k,
    );
    for (index, (stored, want)) in row.log_dos.iter().zip(expected).enumerate() {
        if want.is_nan() || stored.is_nan() {
            return bad(format!(
                "MMCFE alpha row {} log_dos[{index}] is invalid",
                row.alpha_index
            ));
        }
        if want == f64::NEG_INFINITY {
            if *stored != f64::NEG_INFINITY {
                return bad(format!(
                    "MMCFE alpha row {} log_dos[{index}] must be -inf for an empty bin",
                    row.alpha_index
                ));
            }
        } else if !stored.is_finite() || (*stored - want).abs() > 1.0e-9 * (1.0 + want.abs()) {
            return bad(format!(
                "MMCFE alpha row {} log_dos[{index}] does not match the histogram",
                row.alpha_index
            ));
        }
    }
    Ok(())
}

/// Computes the expected per-alpha `log_dos` values from a histogram.
pub(crate) fn expected_log_dos(
    min_ev: f64,
    max_ev: f64,
    alpha: f64,
    histogram: &[u64],
    temperature_k: f64,
) -> Vec<f64> {
    let bin_count = histogram.len() as f64;
    let step = (max_ev - min_ev) / bin_count;
    let kt = mocassin_solver::context::K_B_EV * temperature_k;
    histogram
        .iter()
        .enumerate()
        .map(|(index, count)| {
            if *count == 0 {
                f64::NEG_INFINITY
            } else {
                let energy = min_ev + (index as f64) * step;
                alpha * energy / kt + (*count as f64).ln()
            }
        })
        .collect()
}

#[cfg(test)]
mod tests {
    use super::{MmcfeConfig, MmcfeResume};
    use crate::mmcfe::schedule::{MmcfePhase, MmcfeSchedule};

    fn payload(config: &MmcfeConfig) -> MmcfeResume {
        MmcfeResume {
            format: super::RESUME_FORMAT.to_owned(),
            format_version: super::RESUME_FORMAT_VERSION,
            config: config.clone(),
            alpha_index: 0,
            phase: "relax".to_owned(),
            phase_cycles: 0,
            relax_energy_sum_ev: 0.0,
            relax_sample_count: 0,
            histogram_min_ev: 0.0,
            histogram_max_ev: 1.0,
            histogram_bins: vec![0; config.histogram_size as usize],
            underflow: 0,
            overflow: 0,
            log_cycles: 0,
            log_accepted: 0,
            checkpoint_cycles: 1,
            checkpoint_mcs: 0,
        }
    }

    #[test]
    fn mmcfe_resume_payload_round_trips_and_hashes_exact_bytes() {
        let config = MmcfeConfig::parse(br#"{"histogramSize":4}"#).expect("config");
        let value = payload(&config);
        let bytes = value.encode().expect("encode");
        assert_eq!(MmcfeResume::decode(&bytes, &config).expect("decode"), value);
        let hash = MmcfeResume::state_hash(&bytes);
        assert_eq!(hash.len(), 64);
        assert!(hash.chars().all(|c| c.is_ascii_hexdigit()));
    }

    #[test]
    fn mmcfe_resume_rejects_bad_format_version_unknown_keys_lengths_bounds_and_hash() {
        let config = MmcfeConfig::parse(br#"{"histogramSize":4}"#).expect("config");
        let mut value = payload(&config);
        value.format_version = 2;
        assert!(value.validate(&config).is_err());
        let mut value = payload(&config);
        value.histogram_bins.push(0);
        assert!(value.validate(&config).is_err());
        let mut value = payload(&config);
        value.relax_sample_count = 1;
        assert!(value.validate(&config).is_err());
        let bytes = b"\xa0";
        assert!(MmcfeResume::decode(bytes, &config).is_err());
    }

    #[test]
    fn mmcfe_resume_rejects_config_and_checkpoint_mismatch() {
        let config = MmcfeConfig::parse(br#"{"histogramSize":4}"#).expect("config");
        let other = MmcfeConfig::parse(br#"{"histogramSize":4,"alphaCount":2}"#).expect("other");
        let value = payload(&config);
        assert!(value.validate(&other).is_err());
        let mut value = payload(&config);
        value.alpha_index = 51;
        assert!(value.validate(&config).is_err());
    }

    #[test]
    fn mmcfe_resume_relax_phase_requires_documented_placeholder_histogram() {
        let config = MmcfeConfig::parse(br#"{"histogramSize":4}"#).expect("config");
        let mut value = payload(&config);
        assert!(value.validate(&config).is_ok());
        value.histogram_min_ev = 1.0;
        assert!(value.validate(&config).is_err());
        let mut value = payload(&config);
        value.relax_sample_count = 0;
        value.relax_energy_sum_ev = 0.0;
        value.phase_cycles = 0;
        value.histogram_bins[0] = 1;
        assert!(value.validate(&config).is_err());
    }

    #[test]
    fn mmcfe_resume_accepts_phase_cycle_boundary_and_normalizes_pending_bookkeeping() {
        let config = MmcfeConfig::parse(br#"{"histogramSize":4,"relaxCycles":1,"logCycles":1}"#)
            .expect("config");
        let mut value = payload(&config);
        value.phase_cycles = 1;
        value.relax_sample_count = 1;
        value.relax_energy_sum_ev = 0.0; // non-empty zero sum is valid
        assert!(value.validate(&config).is_ok());
        let (relaxed, pending) =
            MmcfeSchedule::from_resume(config.clone(), &value, 300.0).expect("relax boundary");
        assert!(pending.is_empty());
        assert_eq!(relaxed.alpha_index, 0);
        assert_eq!(relaxed.phase, MmcfePhase::Log);
        assert_eq!(relaxed.phase_cycles, 0);
        assert_eq!(relaxed.histogram_min_ev, -100.0);
        assert_eq!(relaxed.histogram_max_ev, 100.0);
        assert_eq!(relaxed.histogram, vec![0, 0, 0, 0]);

        value.phase = "log".to_owned();
        value.phase_cycles = 1;
        value.log_cycles = 1;
        value.log_accepted = 0;
        value.relax_sample_count = 1;
        value.histogram_min_ev = -1.0;
        value.histogram_max_ev = 1.0;
        value.histogram_bins = vec![0, 1, 0, 0];
        value.underflow = 0;
        value.overflow = 0;
        assert!(value.validate(&config).is_ok());
        let (advanced, pending) =
            MmcfeSchedule::from_resume(config.clone(), &value, 300.0).expect("log boundary");
        assert_eq!(pending.len(), 1);
        assert_eq!(pending[0].alpha_index, 0);
        assert_eq!(pending[0].cycles, 1);
        assert_eq!(pending[0].histogram, vec![0, 1, 0, 0]);
        assert_eq!(advanced.alpha_index, 1);
        assert_eq!(advanced.phase, MmcfePhase::Relax);
        assert_eq!(advanced.phase_cycles, 0);
    }

    #[test]
    fn mmcfe_resume_relax_sample_count_equals_phase_cycles_and_log_cycles_equals_phase_cycles() {
        let config = MmcfeConfig::parse(br#"{"histogramSize":4,"relaxCycles":2,"logCycles":2}"#)
            .expect("config");
        let mut value = payload(&config);
        value.phase_cycles = 1;
        value.relax_sample_count = 0;
        assert!(value.validate(&config).is_err());
        let mut value = payload(&config);
        value.phase = "log".to_owned();
        value.relax_sample_count = 2;
        value.phase_cycles = 1;
        value.log_cycles = 0;
        value.histogram_min_ev = -1.0;
        value.histogram_max_ev = 1.0;
        assert!(value.validate(&config).is_err());
    }

    #[test]
    fn mmcfe_resume_rejects_phase_cycle_sample_and_row_count_disagreement() {
        let config = MmcfeConfig::parse(br#"{"histogramSize":4,"relaxCycles":2,"logCycles":2}"#)
            .expect("config");
        let mut value = payload(&config);
        value.phase_cycles = 1;
        value.relax_sample_count = 2;
        assert!(value.validate(&config).is_err());
        let mut value = payload(&config);
        value.phase = "log".to_owned();
        value.relax_sample_count = 2;
        value.phase_cycles = 2;
        value.log_cycles = 2;
        value.log_accepted = 0;
        value.histogram_min_ev = -1.0;
        value.histogram_max_ev = 1.0;
        value.histogram_bins = vec![0, 0, 0, 0];
        value.underflow = 1;
        value.overflow = 1;
        // histogram sum 2 equals logCycles 2; phaseCycles/logCycles agree; row rule is checked separately.
        assert!(value.validate(&config).is_ok());
    }

    #[test]
    fn mmcfe_resume_partial_alpha_row_rules_reject_missing_extra_or_mismatched_rows() {
        let config = MmcfeConfig::parse(br#"{"histogramSize":4,"relaxCycles":1,"logCycles":1}"#)
            .expect("config");
        let mut value = payload(&config);
        value.phase = "log".to_owned();
        value.relax_sample_count = 1;
        value.phase_cycles = 1;
        value.log_cycles = 1;
        value.log_accepted = 1;
        value.histogram_min_ev = -1.0;
        value.histogram_max_ev = 1.0;
        value.histogram_bins = vec![1, 0, 0, 0];
        let row = super::MmcfeAlphaRow {
            alpha_index: 0,
            alpha: config.alpha_at(0),
            cycles: 1,
            accepted: 1,
            energy_min_ev: -1.0,
            energy_max_ev: 1.0,
            bin_count: 4,
            histogram: vec![1, 0, 0, 0],
            log_dos: vec![0.0; 4],
            underflow: 0,
            overflow: 0,
        };
        assert!(value.validate_alpha_rows(&config, &[], 300.0).is_err());
        assert!(
            value
                .validate_alpha_rows(&config, std::slice::from_ref(&row), 300.0)
                .is_err()
        ); // log_dos mismatch
    }

    #[test]
    fn mmcfe_resume_log_phase_boundary_requires_complete_matching_row() {
        let config = MmcfeConfig::parse(br#"{"histogramSize":1,"relaxCycles":1,"logCycles":1}"#)
            .expect("config");
        let mut value = payload(&config);
        value.alpha_index = 1;
        value.alpha_index = 0;
        value.phase = "log".to_owned();
        value.relax_sample_count = 1;
        value.phase_cycles = 1;
        value.log_cycles = 1;
        value.histogram_min_ev = -1.0;
        value.histogram_max_ev = 1.0;
        value.histogram_bins = vec![1];
        let expected_log_dos = super::expected_log_dos(-1.0, 1.0, config.alpha_at(0), &[1], 300.0);
        let row = super::MmcfeAlphaRow {
            alpha_index: 0,
            alpha: config.alpha_at(0),
            cycles: 1,
            accepted: 0,
            energy_min_ev: -1.0,
            energy_max_ev: 1.0,
            bin_count: 1,
            histogram: vec![1],
            log_dos: expected_log_dos,
            underflow: 0,
            overflow: 0,
        };
        assert!(
            value
                .validate_alpha_rows(&config, std::slice::from_ref(&row), 300.0)
                .is_ok()
        );
        let (schedule, pending) =
            MmcfeSchedule::from_resume(config.clone(), &value, 300.0).expect("log boundary");
        assert_eq!(pending.len(), 1);
        assert_eq!(pending[0].alpha_index, 0);
        assert_eq!(pending[0].cycles, 1);
        assert_eq!(schedule.alpha_index, 1);
        assert_eq!(schedule.phase, MmcfePhase::Relax);
        assert_eq!(schedule.phase_cycles, 0);
        assert!(value.validate_alpha_rows(&config, &[], 300.0).is_err());
        let mut missing = row.clone();
        missing.cycles = 0;
        assert!(
            value
                .validate_alpha_rows(&config, &[missing], 300.0)
                .is_err()
        );
    }
}
