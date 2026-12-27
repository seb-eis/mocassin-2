// SPDX-License-Identifier: MIT

//! MMCFE configuration defaults, bounds, strict parsing, and the alpha grid.

use serde::{Deserialize, Serialize};

use super::{MmcfeFailure, MmcfeResult};

/// Validated MMCFE configuration.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
pub(crate) struct MmcfeConfig {
    pub(crate) histogram_size: u64,
    pub(crate) histogram_range: f64,
    pub(crate) alpha_count: u64,
    pub(crate) alpha_min: f64,
    pub(crate) alpha_max: f64,
    pub(crate) relax_cycles: u64,
    pub(crate) log_cycles: u64,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
struct RawConfig {
    histogram_size: Option<u64>,
    histogram_range: Option<f64>,
    alpha_count: Option<u64>,
    alpha_min: Option<f64>,
    alpha_max: Option<f64>,
    relax_cycles: Option<u64>,
    log_cycles: Option<u64>,
}

impl Default for MmcfeConfig {
    fn default() -> Self {
        Self {
            histogram_size: 10_000,
            histogram_range: 100.0,
            alpha_count: 50,
            alpha_min: 0.0,
            alpha_max: 1.0,
            relax_cycles: 20_000_000,
            log_cycles: 100_000_000,
        }
    }
}

impl MmcfeConfig {
    /// Parses and validates the effective config object bytes.
    pub(crate) fn parse(bytes: &[u8]) -> MmcfeResult<Self> {
        let value: serde_json::Value = serde_json::from_slice(bytes).map_err(|error| {
            MmcfeFailure::extension(format!("invalid MMCFE configuration: {error}"))
        })?;
        let object = value.as_object().ok_or_else(|| {
            MmcfeFailure::extension("invalid MMCFE configuration: expected a JSON object")
        })?;
        const FIELDS: [&str; 7] = [
            "histogramSize",
            "histogramRange",
            "alphaCount",
            "alphaMin",
            "alphaMax",
            "relaxCycles",
            "logCycles",
        ];
        for (field, value) in object {
            if !FIELDS.contains(&field.as_str()) {
                return Err(MmcfeFailure::extension(format!(
                    "invalid MMCFE configuration: unknown field `{field}`"
                )));
            }
            if value.is_null() {
                return Err(MmcfeFailure::extension(format!(
                    "invalid MMCFE configuration: field `{field}` must not be null"
                )));
            }
        }
        let raw: RawConfig = serde_json::from_value(value).map_err(|error| {
            MmcfeFailure::extension(format!("invalid MMCFE configuration: {error}"))
        })?;
        let defaults = Self::default();
        let config = Self {
            histogram_size: raw.histogram_size.unwrap_or(defaults.histogram_size),
            histogram_range: raw.histogram_range.unwrap_or(defaults.histogram_range),
            alpha_count: raw.alpha_count.unwrap_or(defaults.alpha_count),
            alpha_min: raw.alpha_min.unwrap_or(defaults.alpha_min),
            alpha_max: raw.alpha_max.unwrap_or(defaults.alpha_max),
            relax_cycles: raw.relax_cycles.unwrap_or(defaults.relax_cycles),
            log_cycles: raw.log_cycles.unwrap_or(defaults.log_cycles),
        };
        config.validate()?;
        Ok(config)
    }

    /// Validates the field bounds and the cross-field bin budget.
    pub(crate) fn validate(&self) -> MmcfeResult<()> {
        let fail = |message: String| Err(MmcfeFailure::extension(message));
        if !(1..=100_000).contains(&self.histogram_size) {
            return fail(format!(
                "MMCFE histogramSize {} is outside 1..=100000",
                self.histogram_size
            ));
        }
        if !self.histogram_range.is_finite() || self.histogram_range <= 0.0 {
            return fail("MMCFE histogramRange must be finite and greater than zero".to_owned());
        }
        if !(1..=1_000).contains(&self.alpha_count) {
            return fail(format!(
                "MMCFE alphaCount {} is outside 1..=1000",
                self.alpha_count
            ));
        }
        if !self.alpha_min.is_finite() || !self.alpha_max.is_finite() {
            return fail("MMCFE alphaMin/alphaMax must be finite".to_owned());
        }
        if self.alpha_min < 0.0 || self.alpha_max > 1.0 || self.alpha_min >= self.alpha_max {
            return fail(format!(
                "MMCFE alpha range must satisfy 0 <= alphaMin < alphaMax <= 1 (found {}..{})",
                self.alpha_min, self.alpha_max
            ));
        }
        if self.relax_cycles == 0 || self.relax_cycles > i64::MAX as u64 {
            return fail(format!(
                "MMCFE relaxCycles {} is outside 1..=i64::MAX",
                self.relax_cycles
            ));
        }
        if self.log_cycles == 0 || self.log_cycles > i64::MAX as u64 {
            return fail(format!(
                "MMCFE logCycles {} is outside 1..=i64::MAX",
                self.log_cycles
            ));
        }
        let points = self.alpha_count + 1;
        let bins = u128::from(points) * u128::from(self.histogram_size);
        if bins > 10_000_000 {
            return fail(format!("MMCFE bin budget {} exceeds 10000000", bins));
        }
        Ok(())
    }

    /// Number of alpha grid points (`alphaCount + 1`).
    pub(crate) fn alpha_points(&self) -> u64 {
        self.alpha_count + 1
    }

    /// Returns the alpha for a zero-based grid index.
    pub(crate) fn alpha_at(&self, index: u64) -> f64 {
        if index >= self.alpha_count {
            self.alpha_max
        } else {
            self.alpha_min
                + (index as f64) * (self.alpha_max - self.alpha_min) / (self.alpha_count as f64)
        }
    }

    /// Phase length for a phase label (`relax`/`log`).
    pub(crate) fn phase_length(&self, phase: &str) -> MmcfeResult<u64> {
        match phase {
            "relax" => Ok(self.relax_cycles),
            "log" => Ok(self.log_cycles),
            other => Err(MmcfeFailure::data(format!(
                "unknown MMCFE resume phase {other:?}"
            ))),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::MmcfeConfig;

    #[test]
    fn mmcfe_config_defaults_match_contract() {
        let config = MmcfeConfig::parse(b"{}").expect("defaults");
        assert_eq!(config, MmcfeConfig::default());
        assert_eq!(config.alpha_points(), 51);
        assert_eq!(config.alpha_at(0), 0.0);
        assert_eq!(config.alpha_at(50), 1.0);
        assert_eq!(config.alpha_at(25), 0.5);
    }

    #[test]
    fn mmcfe_config_accepts_the_data_contract_example() {
        let config =
            MmcfeConfig::parse(br#"{"alphaCount":50,"relaxCycles":20000000}"#).expect("example");
        assert_eq!(config.alpha_count, 50);
        assert_eq!(config.relax_cycles, 20_000_000);
        assert_eq!(config.histogram_size, 10_000);
    }

    #[test]
    fn mmcfe_config_rejects_unknown_fields_wrong_types_nonfinite_and_out_of_range() {
        for bad in [
            &br#"{"unknown":true}"#[..],
            &br#"{"histogramSize":0}"#[..],
            &br#"{"histogramSize":1.0}"#[..],
            &br#"{"histogramSize":null}"#[..],
            &br#"{"histogramRange":0}"#[..],
            &br#"{"histogramRange":null}"#[..],
            &br#"{"alphaCount":null}"#[..],
            &br#"{"alphaMin":-0.1}"#[..],
            &br#"{"alphaMin":null}"#[..],
            &br#"{"alphaMin":0.5,"alphaMax":0.5}"#[..],
            &br#"{"alphaMax":1.1}"#[..],
            &br#"{"alphaMax":null}"#[..],
            &br#"{"relaxCycles":0}"#[..],
            &br#"{"relaxCycles":null}"#[..],
            &br#"{"logCycles":0}"#[..],
            &br#"{"logCycles":null}"#[..],
        ] {
            let error =
                MmcfeConfig::parse(bad).expect_err(&format!("{:?}", String::from_utf8_lossy(bad)));
            assert_eq!(error.exit.code(), 17, "{:?}", String::from_utf8_lossy(bad));
        }
    }

    #[test]
    fn mmcfe_config_enforces_the_bin_budget_and_cycle_i64_limit() {
        let budget = br#"{"histogramSize":100000,"alphaCount":1000}"#;
        assert!(MmcfeConfig::parse(budget).is_err());
        let ok = br#"{"histogramSize":100000,"alphaCount":99}"#;
        assert!(MmcfeConfig::parse(ok).is_ok());
        let overflow = br#"{"logCycles":9223372036854775808}"#;
        assert!(MmcfeConfig::parse(overflow).is_err());
    }
}
