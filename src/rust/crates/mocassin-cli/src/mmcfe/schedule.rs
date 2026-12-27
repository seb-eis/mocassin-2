// SPDX-License-Identifier: MIT

//! The MMCFE alpha/relax/log schedule, histogram, and `log_dos` state machine.

use mocassin_solver::mmc::MmcCycleOutcome;

use super::resume::{RESUME_FORMAT, RESUME_FORMAT_VERSION, expected_log_dos};
use super::{MmcfeAlphaRow, MmcfeConfig, MmcfeFailure, MmcfeResult, MmcfeResume};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum MmcfePhase {
    Relax,
    Log,
}

impl MmcfePhase {
    pub(crate) fn as_str(self) -> &'static str {
        match self {
            Self::Relax => "relax",
            Self::Log => "log",
        }
    }
}

/// One live MMCFE schedule state.
#[derive(Clone, Debug, PartialEq)]
pub(crate) struct MmcfeSchedule {
    pub(crate) config: MmcfeConfig,
    pub(crate) alpha_index: u32,
    pub(crate) phase: MmcfePhase,
    pub(crate) phase_cycles: u64,
    pub(crate) relax_sum_ev: f64,
    pub(crate) relax_sample_count: u64,
    pub(crate) histogram_min_ev: f64,
    pub(crate) histogram_max_ev: f64,
    pub(crate) histogram: Vec<u64>,
    pub(crate) underflow: u64,
    pub(crate) overflow: u64,
    pub(crate) log_accepted: u64,
    pub(crate) done: bool,
}

impl MmcfeSchedule {
    /// Creates a fresh schedule at alpha 0 in relax.
    pub(crate) fn fresh(config: MmcfeConfig) -> Self {
        let hist = vec![0_u64; config.histogram_size as usize];
        Self {
            config,
            alpha_index: 0,
            phase: MmcfePhase::Relax,
            phase_cycles: 0,
            relax_sum_ev: 0.0,
            relax_sample_count: 0,
            histogram_min_ev: 0.0,
            histogram_max_ev: 1.0,
            histogram: hist,
            underflow: 0,
            overflow: 0,
            log_accepted: 0,
            done: false,
        }
    }

    /// Restores a schedule from a validated resume payload and normalizes pending boundary bookkeeping.
    ///
    /// Returns the schedule and any alpha row completed by boundary normalization.
    pub(crate) fn from_resume(
        config: MmcfeConfig,
        resume: &MmcfeResume,
        temperature_k: f64,
    ) -> MmcfeResult<(Self, Vec<MmcfeAlphaRow>)> {
        let phase = match resume.phase.as_str() {
            "relax" => MmcfePhase::Relax,
            "log" => MmcfePhase::Log,
            other => {
                return Err(MmcfeFailure::data(format!(
                    "unknown MMCFE resume phase {other:?}"
                )));
            }
        };
        let mut schedule = Self {
            config: config.clone(),
            alpha_index: resume.alpha_index,
            phase,
            phase_cycles: resume.phase_cycles,
            relax_sum_ev: resume.relax_energy_sum_ev,
            relax_sample_count: resume.relax_sample_count,
            histogram_min_ev: resume.histogram_min_ev,
            histogram_max_ev: resume.histogram_max_ev,
            histogram: resume.histogram_bins.clone(),
            underflow: resume.underflow,
            overflow: resume.overflow,
            log_accepted: resume.log_accepted,
            done: false,
        };
        let mut pending = Vec::new();
        if schedule.phase == MmcfePhase::Relax
            && schedule.phase_cycles == schedule.config.relax_cycles
        {
            schedule.prepare_histogram()?;
        }
        if schedule.phase == MmcfePhase::Log && schedule.phase_cycles == schedule.config.log_cycles
        {
            let row = schedule.finalize_alpha_row(temperature_k)?;
            pending.push(row);
            schedule.advance_after_log();
        }
        if schedule.done {
            // A non-completed run reaching the final alpha boundary is a mismatch; the preflight rejects it
            // before engine construction, so reaching here is defensive.
            return Err(MmcfeFailure::data(
                "MMCFE resume state reached the final alpha boundary but is not completed"
                    .to_owned(),
            ));
        }
        Ok((schedule, pending))
    }

    /// Returns the current alpha value.
    pub(crate) fn current_alpha(&self) -> f64 {
        self.config.alpha_at(u64::from(self.alpha_index))
    }

    /// Returns `(completed_cycles, total_cycles)` for schedule progress/ETA.
    pub(crate) fn progress_counts(&self) -> (u64, u64) {
        let per_alpha = self
            .config
            .relax_cycles
            .saturating_add(self.config.log_cycles);
        let in_alpha = match self.phase {
            MmcfePhase::Relax => self.phase_cycles,
            MmcfePhase::Log => self.config.relax_cycles.saturating_add(self.phase_cycles),
        };
        let completed = u64::from(self.alpha_index)
            .saturating_mul(per_alpha)
            .saturating_add(in_alpha);
        let total = self.config.alpha_points().saturating_mul(per_alpha);
        (completed, total)
    }

    /// Applies one completed non-blocked cycle.
    pub(crate) fn record_cycle(
        &mut self,
        outcome: MmcCycleOutcome,
        lattice_energy_ev: f64,
        temperature_k: f64,
    ) -> MmcfeResult<Vec<MmcfeAlphaRow>> {
        if outcome == MmcCycleOutcome::SiteBlocked || self.done {
            return Ok(Vec::new());
        }
        if !lattice_energy_ev.is_finite() {
            return Err(MmcfeFailure::extension(
                "MMC lattice energy is not finite during MMCFE".to_owned(),
            ));
        }
        match self.phase {
            MmcfePhase::Relax => {
                self.phase_cycles = self.phase_cycles.checked_add(1).ok_or_else(|| {
                    MmcfeFailure::extension("MMCFE relax cycle counter overflows u64".to_owned())
                })?;
                let sum = self.relax_sum_ev + lattice_energy_ev;
                if !sum.is_finite() {
                    return Err(MmcfeFailure::extension(
                        "MMCFE relax energy sum is not finite".to_owned(),
                    ));
                }
                self.relax_sum_ev = sum;
                self.relax_sample_count =
                    self.relax_sample_count.checked_add(1).ok_or_else(|| {
                        MmcfeFailure::extension("MMCFE relax sample count overflows u64".to_owned())
                    })?;
                if self.relax_sample_count != self.phase_cycles {
                    return Err(MmcfeFailure::data(
                        "MMCFE relax sample count diverged from phase cycles".to_owned(),
                    ));
                }
                if self.phase_cycles == self.config.relax_cycles {
                    self.prepare_histogram()?;
                }
                Ok(Vec::new())
            }
            MmcfePhase::Log => {
                self.phase_cycles = self.phase_cycles.checked_add(1).ok_or_else(|| {
                    MmcfeFailure::extension("MMCFE log cycle counter overflows u64".to_owned())
                })?;
                let step = self.histogram_step()?;
                if lattice_energy_ev < self.histogram_min_ev {
                    self.underflow = self.underflow.checked_add(1).ok_or_else(|| {
                        MmcfeFailure::extension("MMCFE underflow counter overflows u64".to_owned())
                    })?;
                } else {
                    let index = (lattice_energy_ev - self.histogram_min_ev) / step;
                    if !index.is_finite() || index < 0.0 {
                        return Err(MmcfeFailure::extension(
                            "MMCFE histogram bin index is not finite".to_owned(),
                        ));
                    }
                    let bin = index.floor();
                    if bin >= self.config.histogram_size as f64 {
                        self.overflow = self.overflow.checked_add(1).ok_or_else(|| {
                            MmcfeFailure::extension(
                                "MMCFE overflow counter overflows u64".to_owned(),
                            )
                        })?;
                    } else {
                        let bin = bin as usize;
                        let slot = self.histogram.get_mut(bin).ok_or_else(|| {
                            MmcfeFailure::data(format!("MMCFE histogram bin {bin} is out of range"))
                        })?;
                        *slot = slot.checked_add(1).ok_or_else(|| {
                            MmcfeFailure::extension(
                                "MMCFE histogram bin count overflows u64".to_owned(),
                            )
                        })?;
                    }
                }
                if outcome == MmcCycleOutcome::Accepted {
                    self.log_accepted = self.log_accepted.checked_add(1).ok_or_else(|| {
                        MmcfeFailure::extension("MMCFE accepted counter overflows u64".to_owned())
                    })?;
                }
                if self.phase_cycles == self.config.log_cycles {
                    let row = self.finalize_alpha_row(temperature_k)?;
                    self.advance_after_log();
                    Ok(vec![row])
                } else {
                    Ok(Vec::new())
                }
            }
        }
    }

    /// Returns the current partial log alpha row (if in log with any progress).
    pub(crate) fn partial_row(&self, temperature_k: f64) -> MmcfeResult<Option<MmcfeAlphaRow>> {
        if self.phase != MmcfePhase::Log || self.done || self.phase_cycles == 0 {
            return Ok(None);
        }
        Ok(Some(self.build_alpha_row(temperature_k)?))
    }

    /// Encodes the current schedule state into a resume payload at the given `.mcs` counters.
    pub(crate) fn resume_payload(
        &self,
        checkpoint_cycles: u64,
        checkpoint_mcs: u64,
    ) -> MmcfeResume {
        let log_cycles = if self.phase == MmcfePhase::Log {
            self.phase_cycles
        } else {
            0
        };
        let log_accepted = if self.phase == MmcfePhase::Log {
            self.log_accepted
        } else {
            0
        };
        MmcfeResume {
            format: RESUME_FORMAT.to_owned(),
            format_version: RESUME_FORMAT_VERSION,
            config: self.config.clone(),
            alpha_index: self.alpha_index,
            phase: self.phase.as_str().to_owned(),
            phase_cycles: self.phase_cycles,
            relax_energy_sum_ev: self.relax_sum_ev,
            relax_sample_count: self.relax_sample_count,
            histogram_min_ev: self.histogram_min_ev,
            histogram_max_ev: self.histogram_max_ev,
            histogram_bins: self.histogram.clone(),
            underflow: self.underflow,
            overflow: self.overflow,
            log_cycles,
            log_accepted,
            checkpoint_cycles,
            checkpoint_mcs,
        }
    }

    fn prepare_histogram(&mut self) -> MmcfeResult<()> {
        if self.relax_sample_count == 0 || self.relax_sample_count != self.phase_cycles {
            return Err(MmcfeFailure::extension(
                "MMCFE relax phase has no consistent energy samples".to_owned(),
            ));
        }
        let mean = self.relax_sum_ev / self.relax_sample_count as f64;
        if !mean.is_finite() {
            return Err(MmcfeFailure::extension(
                "MMCFE relax mean energy is not finite".to_owned(),
            ));
        }
        let center = mean.round();
        if !center.is_finite() {
            return Err(MmcfeFailure::extension(
                "MMCFE relax center energy is not finite".to_owned(),
            ));
        }
        let min = center - self.config.histogram_range;
        let max = center + self.config.histogram_range;
        let width = max - min;
        let step = width / self.config.histogram_size as f64;
        if !min.is_finite()
            || !max.is_finite()
            || !width.is_finite()
            || width <= 0.0
            || !step.is_finite()
            || step <= 0.0
            || !max.is_finite()
        {
            return Err(MmcfeFailure::extension(
                "MMCFE derived histogram bounds are not finite with positive width/step".to_owned(),
            ));
        }
        self.histogram_min_ev = min;
        self.histogram_max_ev = max;
        self.histogram = vec![0_u64; self.config.histogram_size as usize];
        self.underflow = 0;
        self.overflow = 0;
        self.phase = MmcfePhase::Log;
        self.phase_cycles = 0;
        self.log_accepted = 0;
        Ok(())
    }

    fn histogram_step(&self) -> MmcfeResult<f64> {
        let width = self.histogram_max_ev - self.histogram_min_ev;
        let step = width / self.config.histogram_size as f64;
        if !width.is_finite() || width <= 0.0 || !step.is_finite() || step <= 0.0 {
            return Err(MmcfeFailure::extension(
                "MMCFE histogram step is not finite and positive".to_owned(),
            ));
        }
        Ok(step)
    }

    fn build_alpha_row(&self, temperature_k: f64) -> MmcfeResult<MmcfeAlphaRow> {
        let alpha = self.current_alpha();
        let log_dos = expected_log_dos(
            self.histogram_min_ev,
            self.histogram_max_ev,
            alpha,
            &self.histogram,
            temperature_k,
        );
        for (index, value) in log_dos.iter().enumerate() {
            if self.histogram[index] > 0 && !value.is_finite() {
                return Err(MmcfeFailure::extension(
                    "MMCFE log_dos is not finite for an occupied bin".to_owned(),
                ));
            }
        }
        Ok(MmcfeAlphaRow {
            alpha_index: self.alpha_index,
            alpha,
            cycles: self.phase_cycles,
            accepted: self.log_accepted,
            energy_min_ev: self.histogram_min_ev,
            energy_max_ev: self.histogram_max_ev,
            bin_count: self.config.histogram_size,
            histogram: self.histogram.clone(),
            log_dos,
            underflow: self.underflow,
            overflow: self.overflow,
        })
    }

    fn finalize_alpha_row(&self, temperature_k: f64) -> MmcfeResult<MmcfeAlphaRow> {
        self.build_alpha_row(temperature_k)
    }

    fn advance_after_log(&mut self) {
        if u64::from(self.alpha_index) >= self.config.alpha_count {
            self.done = true;
            return;
        }
        self.alpha_index += 1;
        self.phase = MmcfePhase::Relax;
        self.phase_cycles = 0;
        self.relax_sum_ev = 0.0;
        self.relax_sample_count = 0;
        self.histogram_min_ev = 0.0;
        self.histogram_max_ev = 1.0;
        self.histogram = vec![0_u64; self.config.histogram_size as usize];
        self.underflow = 0;
        self.overflow = 0;
        self.log_accepted = 0;
    }
}

#[cfg(test)]
mod tests {
    use mocassin_solver::mmc::MmcCycleOutcome;

    use super::{MmcfeConfig, MmcfePhase, MmcfeSchedule};
    use crate::mmcfe::resume::{
        MmcfeResume, RESUME_FORMAT, RESUME_FORMAT_VERSION, expected_log_dos,
    };

    fn resume_payload(config: &MmcfeConfig) -> MmcfeResume {
        MmcfeResume {
            format: RESUME_FORMAT.to_owned(),
            format_version: RESUME_FORMAT_VERSION,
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

    fn config(log: u64, relax: u64) -> MmcfeConfig {
        MmcfeConfig::parse(
            format!(
                r#"{{"histogramSize":4,"histogramRange":2.0,"alphaCount":1,"relaxCycles":{relax},"logCycles":{log}}}"#
            )
            .as_bytes(),
        )
        .expect("config")
    }

    #[test]
    fn alpha_grid_has_alpha_count_plus_one_points_and_exact_max() {
        let cfg = MmcfeConfig::parse(br#"{"alphaCount":2,"alphaMin":0.1,"alphaMax":0.9}"#)
            .expect("config");
        assert_eq!(cfg.alpha_points(), 3);
        assert_eq!(cfg.alpha_at(0), 0.1);
        assert!((cfg.alpha_at(1) - 0.5).abs() < 1e-12);
        assert_eq!(cfg.alpha_at(2), 0.9);
    }

    #[test]
    fn relax_mean_rounds_and_centers_the_histogram() {
        let cfg = config(1, 2);
        let mut schedule = MmcfeSchedule::fresh(cfg);
        schedule
            .record_cycle(MmcCycleOutcome::Rejected, -10.4, 300.0)
            .expect("cycle");
        schedule
            .record_cycle(MmcCycleOutcome::Rejected, -9.4, 300.0)
            .expect("cycle");
        // mean = -9.9 -> round -10, range 2 -> [-12,-8].
        assert_eq!(schedule.phase, MmcfePhase::Log);
        assert_eq!(schedule.histogram_min_ev, -12.0);
        assert_eq!(schedule.histogram_max_ev, -8.0);
    }

    #[test]
    fn derived_finite_and_overflow_guards_reject_bad_range_mean_and_step() {
        let bad = MmcfeConfig::parse(
            br#"{"histogramSize":4,"histogramRange":1e308,"alphaCount":1,"relaxCycles":1,"logCycles":1}"#,
        )
        .expect("config bounds accept finite positive");
        let mut schedule = MmcfeSchedule::fresh(bad);
        let err = schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
            .expect_err("infinite width/step");
        assert_eq!(err.exit.code(), 17);
    }

    #[test]
    fn log_phase_bins_underflow_overflow_and_computes_log_dos() {
        let cfg = config(4, 1);
        let mut schedule = MmcfeSchedule::fresh(cfg.clone());
        schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
            .expect("relax");
        // bounds [-2,2], step 1: bins [-2,-1),[-1,0),[0,1),[1,2).
        let rows = schedule
            .record_cycle(MmcCycleOutcome::Accepted, -3.0, 300.0)
            .expect("log underflow");
        assert!(rows.is_empty());
        assert_eq!(schedule.underflow, 1);
        let rows = schedule
            .record_cycle(MmcCycleOutcome::Rejected, 2.0, 300.0)
            .expect("log overflow");
        assert!(rows.is_empty());
        assert_eq!(schedule.overflow, 1);
        schedule
            .record_cycle(MmcCycleOutcome::Rejected, -1.5, 300.0)
            .expect("bin0");
        let rows = schedule
            .record_cycle(MmcCycleOutcome::Accepted, 0.5, 300.0)
            .expect("bin2 final");
        assert_eq!(rows.len(), 1);
        let row = &rows[0];
        assert_eq!(row.cycles, 4);
        assert_eq!(row.accepted, 2);
        assert_eq!(row.histogram, vec![1, 0, 1, 0]);
        assert_eq!(row.underflow, 1);
        assert_eq!(row.overflow, 1);
        let expected = expected_log_dos(-2.0, 2.0, 0.0, &row.histogram, 300.0);
        assert_eq!(row.log_dos, expected);
        assert_eq!(row.log_dos[0], 0.0);
        assert_eq!(row.log_dos[1], f64::NEG_INFINITY);
        assert_eq!(schedule.alpha_index, 1);
        assert_eq!(schedule.phase, MmcfePhase::Relax);
    }

    #[test]
    fn site_blocked_cycles_do_not_advance_mmcfe_phases() {
        let cfg = config(1, 1);
        let mut schedule = MmcfeSchedule::fresh(cfg);
        schedule
            .record_cycle(MmcCycleOutcome::SiteBlocked, 0.0, 300.0)
            .expect("blocked");
        assert_eq!(schedule.phase_cycles, 0);
        assert_eq!(schedule.relax_sample_count, 0);
    }

    #[test]
    fn schedule_completion_requests_engine_completion() {
        let cfg = config(1, 1);
        let mut schedule = MmcfeSchedule::fresh(cfg);
        for alpha in 0..2 {
            schedule
                .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
                .expect("relax");
            let rows = schedule
                .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
                .expect("log");
            assert_eq!(rows.len(), 1);
            assert_eq!(rows[0].alpha_index, alpha);
            if alpha == 0 {
                assert!(!schedule.done);
            }
        }
        assert!(schedule.done);
        let done = schedule.resume_payload(4, 0);
        assert!(done.is_boundary_done(&schedule.config));
    }

    #[test]
    fn log_dos_nonfinite_for_occupied_bin_fails_17() {
        let cfg = MmcfeConfig::parse(
            br#"{"histogramSize":4,"histogramRange":1.0,"alphaCount":1,"alphaMin":0.5,"alphaMax":1.0,"relaxCycles":1,"logCycles":1}"#,
        )
        .expect("config");
        let mut schedule = MmcfeSchedule::fresh(cfg);
        schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 0.0)
            .expect("relax");
        let error = schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 0.0)
            .expect_err("zero temperature produces non-finite log_dos");
        assert_eq!(error.exit.code(), 17);
    }

    #[test]
    fn from_resume_normalizes_relax_phase_boundary_to_log_with_computed_bounds() {
        let cfg = MmcfeConfig::parse(
            br#"{"histogramSize":4,"histogramRange":2.0,"alphaCount":1,"relaxCycles":2,"logCycles":2}"#,
        )
        .expect("config");
        let mut value = resume_payload(&cfg);
        value.phase_cycles = 2;
        value.relax_sample_count = 2;
        value.relax_energy_sum_ev = -19.8; // mean -9.9 -> center -10, bounds [-12, -8]
        assert!(value.validate(&cfg).is_ok());
        let (mut schedule, pending) =
            MmcfeSchedule::from_resume(cfg.clone(), &value, 300.0).expect("relax boundary");
        assert!(pending.is_empty());
        assert_eq!(schedule.alpha_index, 0);
        assert_eq!(schedule.phase, MmcfePhase::Log);
        assert_eq!(schedule.phase_cycles, 0);
        assert_eq!(schedule.histogram_min_ev, -12.0);
        assert_eq!(schedule.histogram_max_ev, -8.0);
        assert_eq!(schedule.histogram, vec![0, 0, 0, 0]);
        assert_eq!(schedule.relax_sample_count, 2);
        assert_eq!(schedule.relax_sum_ev, -19.8);
        assert_eq!(schedule.underflow, 0);
        assert_eq!(schedule.overflow, 0);
        assert_eq!(schedule.log_accepted, 0);
        let rows = schedule
            .record_cycle(MmcCycleOutcome::Rejected, -11.5, 300.0)
            .expect("first log cycle");
        assert!(rows.is_empty());
        assert_eq!(schedule.histogram, vec![1, 0, 0, 0]);
        assert_eq!(schedule.phase_cycles, 1);
    }

    #[test]
    fn from_resume_normalizes_nonfinal_log_boundary_and_returns_pending_row() {
        let cfg = MmcfeConfig::parse(
            br#"{"histogramSize":4,"histogramRange":2.0,"alphaCount":2,"relaxCycles":2,"logCycles":2}"#,
        )
        .expect("config");
        let mut value = resume_payload(&cfg);
        value.phase = "log".to_owned();
        value.phase_cycles = 2;
        value.relax_sample_count = 2;
        value.relax_energy_sum_ev = 0.0;
        value.histogram_min_ev = -1.0;
        value.histogram_max_ev = 1.0;
        value.histogram_bins = vec![0, 2, 0, 0];
        value.log_cycles = 2;
        value.log_accepted = 1;
        assert!(value.validate(&cfg).is_ok());
        let (schedule, pending) =
            MmcfeSchedule::from_resume(cfg.clone(), &value, 300.0).expect("log boundary");
        assert_eq!(pending.len(), 1);
        let row = &pending[0];
        assert_eq!(row.alpha_index, 0);
        assert_eq!(row.alpha, cfg.alpha_at(0));
        assert_eq!(row.cycles, 2);
        assert_eq!(row.accepted, 1);
        assert_eq!(row.energy_min_ev, -1.0);
        assert_eq!(row.energy_max_ev, 1.0);
        assert_eq!(row.bin_count, 4);
        assert_eq!(row.histogram, vec![0, 2, 0, 0]);
        assert_eq!(
            row.log_dos,
            expected_log_dos(-1.0, 1.0, cfg.alpha_at(0), &[0, 2, 0, 0], 300.0)
        );
        assert_eq!(schedule.alpha_index, 1);
        assert_eq!(schedule.phase, MmcfePhase::Relax);
        assert_eq!(schedule.phase_cycles, 0);
        assert_eq!(schedule.relax_sum_ev, 0.0);
        assert_eq!(schedule.relax_sample_count, 0);
        assert_eq!(schedule.histogram, vec![0, 0, 0, 0]);
        assert_eq!(schedule.histogram_min_ev, 0.0);
        assert_eq!(schedule.histogram_max_ev, 1.0);
        assert_eq!(schedule.underflow, 0);
        assert_eq!(schedule.overflow, 0);
        assert_eq!(schedule.log_accepted, 0);
        assert!(!schedule.done);
    }

    #[test]
    fn from_resume_rejects_final_log_boundary_on_non_completed_state() {
        let cfg = MmcfeConfig::parse(
            br#"{"histogramSize":4,"histogramRange":2.0,"alphaCount":1,"relaxCycles":2,"logCycles":2}"#,
        )
        .expect("config");
        let mut value = resume_payload(&cfg);
        value.alpha_index = cfg.alpha_count as u32;
        value.phase = "log".to_owned();
        value.phase_cycles = 2;
        value.relax_sample_count = 2;
        value.relax_energy_sum_ev = 0.0;
        value.histogram_min_ev = -1.0;
        value.histogram_max_ev = 1.0;
        value.histogram_bins = vec![2, 0, 0, 0];
        value.log_cycles = 2;
        assert!(value.validate(&cfg).is_ok());
        assert!(value.is_boundary_done(&cfg));
        let error = MmcfeSchedule::from_resume(cfg, &value, 300.0)
            .expect_err("final boundary cannot be a non-completed schedule");
        assert_eq!(error.exit.code(), 12);
        assert!(error.message.contains("final alpha boundary"));
    }

    #[test]
    fn progress_counts_include_current_alpha_relax_cycles_during_log() {
        let cfg = MmcfeConfig::parse(
            br#"{"histogramSize":4,"histogramRange":2.0,"alphaCount":1,"relaxCycles":3,"logCycles":4}"#,
        )
        .expect("config");
        let mut schedule = MmcfeSchedule::fresh(cfg);
        assert_eq!(schedule.progress_counts(), (0, 14));
        for _ in 0..3 {
            schedule
                .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
                .expect("relax");
        }
        assert_eq!(schedule.phase, MmcfePhase::Log);
        assert_eq!(schedule.progress_counts(), (3, 14));
        schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
            .expect("log1");
        assert_eq!(schedule.progress_counts(), (4, 14));
        schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
            .expect("log2");
        assert_eq!(schedule.progress_counts(), (5, 14));
        let rows = schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
            .expect("log3");
        assert!(rows.is_empty());
        let rows = schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
            .expect("log4");
        assert_eq!(rows.len(), 1);
        assert_eq!(schedule.alpha_index, 1);
        assert_eq!(schedule.phase, MmcfePhase::Relax);
        assert_eq!(schedule.progress_counts(), (7, 14));
        for _ in 0..3 {
            schedule
                .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
                .expect("alpha1 relax");
        }
        assert_eq!(schedule.phase, MmcfePhase::Log);
        schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
            .expect("alpha1 log1");
        assert_eq!(schedule.progress_counts(), (11, 14));
        for _ in 0..3 {
            schedule
                .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
                .expect("alpha1 log finish");
        }
        assert!(schedule.done);
        assert_eq!(schedule.progress_counts(), (14, 14));
    }

    #[test]
    fn non_empty_zero_relax_sum_is_valid() {
        let cfg = config(1, 1);
        let mut schedule = MmcfeSchedule::fresh(cfg);
        schedule
            .record_cycle(MmcCycleOutcome::Rejected, 0.0, 300.0)
            .expect("relax");
        assert_eq!(schedule.relax_sum_ev, 0.0);
        assert_eq!(schedule.phase, MmcfePhase::Log);
    }
}
