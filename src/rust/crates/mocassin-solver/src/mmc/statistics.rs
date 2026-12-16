// SPDX-License-Identifier: MIT

//! The MMC statistics, preallocated energy samples, and the statistics dump.

use crate::context::{ContextError, ParticleCounters, SimulationContext};

use super::outcome::{MmcCycleOutcome, MmcSummary};
use super::resume::{validate_counters, validate_samples};

/// One emitted MMC energy sample.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct MmcEnergySample {
    /// The accepted-swap count at which the sample was taken.
    pub mcs: u64,
    /// The lattice energy in electronvolts.
    pub lattice_energy_ev: f64,
    /// The mean accepted energy change since the previous sample in electronvolts.
    pub mean_accepted_delta_ev: f64,
}

/// The aggregate MMC counters and preallocated energy samples.
#[derive(Clone, Debug, PartialEq)]
pub struct MmcStatistics {
    attempts: u64,
    accepted: u64,
    rejected: u64,
    blocked: u64,
    delta_sum: f64,
    delta_compensation: f64,
    accepted_since_sample: u64,
    samples: Vec<MmcEnergySample>,
    sample_interval_mcs: Option<u64>,
    next_sample_mcs: Option<u64>,
}

impl MmcStatistics {
    /// Plans and allocates the statistics for one MMC engine.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for an overflow in the sample interval/plan or an over-cap sample vector.
    pub(crate) fn new(
        target_mcs: u64,
        cycles_per_block: u64,
        mobile_count: u64,
        result_sample_mcsp: Option<u64>,
        max_energy_samples: u64,
    ) -> Result<Self, ContextError> {
        let sample_interval_mcs =
            match result_sample_mcsp {
                Some(value) if value > 0 => {
                    Some(value.checked_mul(mobile_count).ok_or_else(|| {
                        ContextError::InvalidInput {
                            what: "MMC sample interval",
                            detail: "the result sample interval overflows u64".to_owned(),
                        }
                    })?)
                }
                _ => None,
            };
        let planned = match sample_interval_mcs {
            Some(interval) => {
                let span = target_mcs.checked_add(cycles_per_block).ok_or_else(|| {
                    ContextError::InvalidInput {
                        what: "MMC sample plan",
                        detail: "the target plus one block overflows u64".to_owned(),
                    }
                })?;
                let count = span.div_ceil(interval).checked_add(2).ok_or_else(|| {
                    ContextError::InvalidInput {
                        what: "MMC sample plan",
                        detail: "the sample count overflows u64".to_owned(),
                    }
                })?;
                if count > max_energy_samples {
                    return Err(ContextError::LimitExceeded {
                        what: "MMC energy samples",
                        value: count,
                        limit: max_energy_samples,
                    });
                }
                count
            }
            None => 1,
        };
        let capacity = usize::try_from(planned).map_err(|_| ContextError::LimitExceeded {
            what: "MMC energy samples",
            value: planned,
            limit: max_energy_samples,
        })?;
        Ok(Self {
            attempts: 0,
            accepted: 0,
            rejected: 0,
            blocked: 0,
            delta_sum: 0.0,
            delta_compensation: 0.0,
            accepted_since_sample: 0,
            samples: Vec::with_capacity(capacity),
            sample_interval_mcs,
            next_sample_mcs: sample_interval_mcs,
        })
    }

    /// Restores the statistics for a resumed MMC engine.
    ///
    /// Aggregate counters come from the restored per-particle counters; stored samples become the prefix; the
    /// next periodic target is the first interval multiple strictly above `max(last sample MCS, checkpoint MCS)`;
    /// and the capacity is replanned for the remaining span plus one final sample.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for counter/sample inconsistency, a sample-plan overflow, or an over-cap sample vector.
    #[allow(clippy::too_many_arguments)]
    pub(crate) fn resumed(
        counters: &[ParticleCounters],
        cycles: u64,
        mcs: u64,
        current_lattice_energy_ev: f64,
        target_mcs: u64,
        cycles_per_block: u64,
        mobile_count: u64,
        result_sample_mcsp: Option<u64>,
        max_energy_samples: u64,
        restored: &[MmcEnergySample],
    ) -> Result<Self, ContextError> {
        validate_counters(counters, cycles, mcs)
            .map_err(|_| ContextError::ResumeMismatch { what: "counters" })?;
        validate_samples(restored, mcs).map_err(|_| ContextError::ResumeMismatch {
            what: "energy samples",
        })?;
        if !current_lattice_energy_ev.is_finite() {
            return Err(ContextError::NonFiniteFactor {
                what: "MMC lattice energy",
            });
        }
        let sample_interval_mcs =
            match result_sample_mcsp {
                Some(value) if value > 0 => {
                    Some(value.checked_mul(mobile_count).ok_or_else(|| {
                        ContextError::InvalidInput {
                            what: "MMC sample interval",
                            detail: "the result sample interval overflows u64".to_owned(),
                        }
                    })?)
                }
                _ => None,
            };
        let accepted = counters.iter().map(|counter| counter.success).sum::<u64>();
        let rejected = counters.iter().map(|counter| counter.rejected).sum::<u64>();
        let blocked = counters.iter().map(|counter| counter.blocked).sum::<u64>();
        let last_sample_mcs = restored.last().map(|sample| sample.mcs);
        let next_sample_mcs = match sample_interval_mcs {
            Some(interval) => {
                let base = last_sample_mcs.map_or(mcs, |last| last.max(mcs));
                Some(next_multiple_above(base, interval).ok_or_else(|| {
                    ContextError::InvalidInput {
                        what: "MMC sample plan",
                        detail: "the next sample target overflows u64".to_owned(),
                    }
                })?)
            }
            None => None,
        };
        let planned = match sample_interval_mcs {
            Some(interval) => {
                let end = target_mcs.checked_add(cycles_per_block).ok_or_else(|| {
                    ContextError::InvalidInput {
                        what: "MMC sample plan",
                        detail: "the target plus one block overflows u64".to_owned(),
                    }
                })?;
                let base = last_sample_mcs.map_or(mcs, |last| last.max(mcs));
                let future = (end / interval)
                    .saturating_sub(base / interval)
                    .checked_add(1)
                    .ok_or_else(|| ContextError::InvalidInput {
                        what: "MMC sample plan",
                        detail: "the sample count overflows u64".to_owned(),
                    })?;
                let count = (restored.len() as u64).checked_add(future).ok_or_else(|| {
                    ContextError::InvalidInput {
                        what: "MMC sample plan",
                        detail: "the sample count overflows u64".to_owned(),
                    }
                })?;
                if count > max_energy_samples {
                    return Err(ContextError::LimitExceeded {
                        what: "MMC energy samples",
                        value: count,
                        limit: max_energy_samples,
                    });
                }
                count
            }
            None => {
                let count = (restored.len() as u64).checked_add(1).ok_or_else(|| {
                    ContextError::InvalidInput {
                        what: "MMC sample plan",
                        detail: "the sample count overflows u64".to_owned(),
                    }
                })?;
                if count > max_energy_samples {
                    return Err(ContextError::LimitExceeded {
                        what: "MMC energy samples",
                        value: count,
                        limit: max_energy_samples,
                    });
                }
                count
            }
        };
        let capacity = usize::try_from(planned).map_err(|_| ContextError::LimitExceeded {
            what: "MMC energy samples",
            value: planned,
            limit: max_energy_samples,
        })?;
        let mut samples = Vec::with_capacity(capacity);
        samples.extend_from_slice(restored);
        let (delta_sum, accepted_since_sample) = match restored.last() {
            Some(last) => {
                let delta = current_lattice_energy_ev - last.lattice_energy_ev;
                if !delta.is_finite() {
                    return Err(ContextError::NonFiniteFactor {
                        what: "MMC energy sample",
                    });
                }
                (delta, mcs - last.mcs)
            }
            None => (0.0, 0),
        };
        Ok(Self {
            attempts: cycles,
            accepted,
            rejected,
            blocked,
            delta_sum,
            delta_compensation: 0.0,
            accepted_since_sample,
            samples,
            sample_interval_mcs,
            next_sample_mcs,
        })
    }

    /// Returns the emitted energy samples.
    #[must_use]
    pub fn energy_samples(&self) -> &[MmcEnergySample] {
        &self.samples
    }

    /// Returns the aggregate attempt count.
    #[must_use]
    pub const fn attempts(&self) -> u64 {
        self.attempts
    }

    /// Returns the aggregate accepted-swap count.
    #[must_use]
    pub const fn accepted(&self) -> u64 {
        self.accepted
    }

    /// Returns the aggregate rejected count.
    #[must_use]
    pub const fn rejected(&self) -> u64 {
        self.rejected
    }

    /// Returns the aggregate blocked count.
    #[must_use]
    pub const fn blocked(&self) -> u64 {
        self.blocked
    }

    /// Returns the accepted fraction, or `0.0` when no cycle ran.
    #[must_use]
    pub fn acceptance_rate(&self) -> f64 {
        if self.attempts == 0 {
            0.0
        } else {
            self.accepted as f64 / self.attempts as f64
        }
    }

    /// Returns the mean emitted lattice energy, or `None` when no sample exists.
    #[must_use]
    pub fn mean_lattice_energy_ev(&self) -> Option<f64> {
        if self.samples.is_empty() {
            return None;
        }
        let sum: f64 = self
            .samples
            .iter()
            .map(|sample| sample.lattice_energy_ev)
            .sum();
        Some(sum / self.samples.len() as f64)
    }

    pub(crate) fn record_cycle(&mut self, kind: MmcCycleOutcome) {
        self.attempts = self.attempts.saturating_add(1);
        match kind {
            MmcCycleOutcome::Accepted => self.accepted = self.accepted.saturating_add(1),
            MmcCycleOutcome::Rejected => self.rejected = self.rejected.saturating_add(1),
            MmcCycleOutcome::SiteBlocked => self.blocked = self.blocked.saturating_add(1),
        }
    }

    pub(crate) fn record_accepted_delta(&mut self, delta_ev: f64) {
        let total = self.delta_sum + delta_ev;
        if self.delta_sum.abs() >= delta_ev.abs() {
            self.delta_compensation += (self.delta_sum - total) + delta_ev;
        } else {
            self.delta_compensation += (delta_ev - total) + self.delta_sum;
        }
        self.delta_sum = total;
        self.accepted_since_sample = self.accepted_since_sample.saturating_add(1);
    }

    /// Emits a periodic sample if the next interval was reached.
    ///
    /// # Errors
    ///
    /// Returns exit 13 for a non-finite accumulator/mean and exit 12 if the preallocated sample
    /// capacity is exhausted (a plan mismatch that must not silently allocate).
    pub(crate) fn maybe_sample(
        &mut self,
        mcs: u64,
        lattice_energy_ev: f64,
    ) -> Result<(), ContextError> {
        let Some(next) = self.next_sample_mcs else {
            return Ok(());
        };
        if mcs < next {
            return Ok(());
        }
        self.push_sample(mcs, lattice_energy_ev)?;
        self.next_sample_mcs = self
            .sample_interval_mcs
            .and_then(|interval| next_multiple_above(mcs, interval));
        Ok(())
    }

    /// Appends the final sample unless one already exists at the final MCS.
    ///
    /// # Errors
    ///
    /// Returns exit 13 for a non-finite accumulator/mean and exit 12 if the preallocated sample
    /// capacity is exhausted.
    pub(crate) fn finish_sample(
        &mut self,
        mcs: u64,
        lattice_energy_ev: f64,
    ) -> Result<(), ContextError> {
        if self.samples.last().map(|sample| sample.mcs) == Some(mcs) {
            return Ok(());
        }
        self.push_sample(mcs, lattice_energy_ev)
    }

    fn push_sample(&mut self, mcs: u64, lattice_energy_ev: f64) -> Result<(), ContextError> {
        let sum = self.delta_sum + self.delta_compensation;
        let mean = if self.accepted_since_sample == 0 {
            0.0
        } else {
            sum / self.accepted_since_sample as f64
        };
        if !sum.is_finite() || !mean.is_finite() || !lattice_energy_ev.is_finite() {
            return Err(ContextError::NonFiniteFactor {
                what: "MMC energy sample",
            });
        }
        if self.samples.len() >= self.samples.capacity() {
            return Err(ContextError::LimitExceeded {
                what: "MMC energy samples",
                value: self.samples.len() as u64 + 1,
                limit: self.samples.capacity() as u64,
            });
        }
        self.samples.push(MmcEnergySample {
            mcs,
            lattice_energy_ev,
            mean_accepted_delta_ev: mean,
        });
        self.delta_sum = 0.0;
        self.delta_compensation = 0.0;
        self.accepted_since_sample = 0;
        Ok(())
    }
}

/// Returns the next multiple of `interval` strictly above `mcs`.
fn next_multiple_above(mcs: u64, interval: u64) -> Option<u64> {
    let remainder = mcs % interval;
    (mcs - remainder).checked_add(interval)
}

/// Renders the stable MMC statistics dump.
#[must_use]
pub fn format_statistics_dump(
    summary: &MmcSummary,
    _statistics: &MmcStatistics,
    context: &SimulationContext,
) -> String {
    let completion_percent = if summary.target_mcs == 0 {
        0.0
    } else {
        100.0 * summary.mcs as f64 / summary.target_mcs as f64
    };
    let acceptance_percent = 100.0 * summary.acceptance_rate;
    let eta = if summary.mcs_rate > 0.0 {
        iso_duration((summary.target_mcs.saturating_sub(summary.mcs)) as f64 / summary.mcs_rate)
    } else {
        "n/a".to_owned()
    };
    let mut output = String::new();
    output.push_str("<STATISTICS_DUMP>\n");
    output.push_str(&format!(
        "Status => Completion               : {} / {} ({})\n",
        summary.mcs,
        summary.target_mcs,
        percent_scientific(completion_percent)
    ));
    output.push_str("Status => Pre run completion       : n/a\n");
    output.push_str(&format!(
        "Cycles => Total                    : {}\n",
        summary.cycles
    ));
    output.push_str(&format!(
        "Cycles => Success                  : {}\n",
        summary.mcs
    ));
    output.push_str(&format!(
        "Time => Program running            : {}\n",
        iso_duration(summary.wall_time_s)
    ));
    output.push_str(&format!("Time => Completion ETA             : {eta}\n"));
    output.push_str("Time => Simulated                  : n/a\n");
    output.push_str("Time => Per cycle                  : n/a\n");
    output.push_str(&format!(
        "Rate => Cycle                      : {}\n",
        scientific(summary.cycle_rate)
    ));
    output.push_str(&format!(
        "Rate => Mcs                        : {}\n",
        scientific(summary.mcs_rate)
    ));
    output.push_str(&format!(
        "Rate => Acceptance                 : {}\n",
        percent_scientific(acceptance_percent)
    ));
    output.push_str(&format!(
        "Energy => Lattice                  : {}\n",
        scientific(summary.lattice_energy_ev)
    ));
    output.push_str(&format!(
        "Energy => Mean lattice             : {}\n",
        scientific(summary.mean_lattice_energy_ev)
    ));
    output.push_str(&format!(
        "Energy => Samples                  : {}\n",
        summary.energy_sample_count
    ));
    output.push_str("Probability => Norm. Factor        : n/a\n");
    output.push_str(&format!(
        "Abort => Reason                    : {}\n",
        summary.abort.reason()
    ));
    output.push_str(&format!(
        "Abort => Exit code                 : {}\n",
        summary.exit_code().code()
    ));
    output.push_str(&format!(
        "Warnings => Break guards           : {}\n",
        summary.break_warnings
    ));
    for (index, counters) in context.counters.per_particle.iter().enumerate() {
        let symbol = context
            .job
            .model
            .particle
            .symbols
            .get(index)
            .map_or("?", String::as_str);
        let charge = context
            .job
            .model
            .particle
            .charges
            .get(index)
            .copied()
            .unwrap_or(0.0);
        output.push_str(&format!(
            "Particle => {index} {symbol} (charge {charge}) : skip {} success {} rejected {} blocked {} startUnstable {} endUnstable {}\n",
            counters.skip,
            counters.success,
            counters.rejected,
            counters.blocked,
            counters.start_unstable,
            counters.end_unstable
        ));
    }
    output
}

/// Formats a value with 12 fractional digits and a three-digit signed exponent.
#[must_use]
pub fn scientific(value: f64) -> String {
    pad_exponent(&format!("{value:+.12e}"))
}

/// Formats a percentage with three fractional digits and a three-digit signed exponent.
#[must_use]
pub fn percent_scientific(percent: f64) -> String {
    format!("{}%", pad_exponent(&format!("{percent:+.3e}")))
}

fn pad_exponent(value: &str) -> String {
    let Some(index) = value.find('e') else {
        return value.to_owned();
    };
    let exponent = &value[index + 1..];
    let (sign, digits) = if let Some(rest) = exponent.strip_prefix('-') {
        ('-', rest)
    } else if let Some(rest) = exponent.strip_prefix('+') {
        ('+', rest)
    } else {
        ('+', exponent)
    };
    format!("{}e{sign}{digits:0>3}", &value[..index])
}

fn iso_duration(seconds: f64) -> String {
    let total = if seconds.is_finite() && seconds > 0.0 {
        seconds as u64
    } else {
        0
    };
    let days = total / 86_400;
    let hours = (total % 86_400) / 3_600;
    let minutes = (total % 3_600) / 60;
    let seconds = total % 60;
    format!("P{days:02}DT{hours:02}H{minutes:02}M{seconds:02}S")
}

#[cfg(test)]
mod tests {
    use super::{MmcEnergySample, MmcStatistics};
    use crate::context::ParticleCounters;

    fn counter(success: u64) -> ParticleCounters {
        ParticleCounters {
            skip: 0,
            success,
            rejected: 0,
            blocked: 0,
            start_unstable: 0,
            end_unstable: 0,
        }
    }

    fn sample(mcs: u64, energy: f64) -> MmcEnergySample {
        MmcEnergySample {
            mcs,
            lattice_energy_ev: energy,
            mean_accepted_delta_ev: 0.0,
        }
    }

    #[test]
    fn a_non_finite_accumulator_is_rejected_before_a_sample() {
        let mut statistics = MmcStatistics::new(100, 1, 1, None, 10).expect("statistics");
        statistics.delta_sum = f64::INFINITY;
        let error = statistics
            .finish_sample(0, 0.0)
            .expect_err("the non-finite accumulator is rejected");
        assert_eq!(error.exit_code().code(), 13);
        assert!(statistics.energy_samples().is_empty());
    }

    #[test]
    fn restoring_samples_replans_capacity_without_overflow_or_silent_growth() {
        let restored = [sample(2, 1.0)];
        let statistics = MmcStatistics::resumed(
            &[counter(5)],
            5,
            5,
            2.0,
            100,
            10,
            1,
            Some(2),
            100,
            &restored,
        )
        .expect("restored statistics");
        assert_eq!(statistics.energy_samples().len(), 1);
        assert!(statistics.samples.capacity() >= 1);
        let error =
            MmcStatistics::resumed(&[counter(5)], 5, 5, 2.0, 100, 10, 1, Some(2), 1, &restored)
                .expect_err("over cap");
        assert_eq!(error.exit_code().code(), 12);
    }

    #[test]
    fn restoring_without_a_prior_sample_resets_the_delta_accumulator() {
        let statistics =
            MmcStatistics::resumed(&[counter(5)], 5, 5, 2.0, 100, 1, 1, Some(3), 100, &[])
                .expect("restored statistics");
        assert_eq!(statistics.delta_sum, 0.0);
        assert_eq!(statistics.accepted_since_sample, 0);
        assert_eq!(statistics.attempts, 5);
        assert_eq!(statistics.accepted, 5);
        assert_eq!(statistics.next_sample_mcs, Some(6));
    }

    #[test]
    fn restoring_with_a_prior_sample_seeds_delta_from_energy_and_mcs() {
        let restored = [sample(2, 1.5)];
        let statistics =
            MmcStatistics::resumed(&[counter(5)], 5, 5, 2.0, 100, 1, 1, Some(2), 100, &restored)
                .expect("restored statistics");
        assert!((statistics.delta_sum - 0.5).abs() < 1e-12);
        assert_eq!(statistics.accepted_since_sample, 3);
        assert_eq!(statistics.next_sample_mcs, Some(6));
    }

    #[test]
    fn next_sample_mcs_is_strictly_after_the_checkpoint_and_last_sample() {
        let restored = [sample(5, 1.0)];
        let statistics =
            MmcStatistics::resumed(&[counter(7)], 7, 7, 1.0, 100, 1, 1, Some(3), 100, &restored)
                .expect("restored statistics");
        assert_eq!(statistics.next_sample_mcs, Some(9));

        let overdue =
            MmcStatistics::resumed(&[counter(7)], 7, 7, 1.0, 100, 1, 1, Some(3), 100, &[])
                .expect("overdue error checkpoint");
        assert_eq!(overdue.next_sample_mcs, Some(9));

        let offset = MmcStatistics::resumed(&[counter(9)], 9, 9, 1.0, 100, 1, 1, Some(3), 100, &[])
            .expect("offset checkpoint");
        assert_eq!(offset.next_sample_mcs, Some(12));

        let duplicate = MmcStatistics::resumed(
            &[counter(5)],
            5,
            5,
            1.0,
            100,
            1,
            1,
            Some(3),
            100,
            &[sample(2, 1.0), sample(2, 1.0)],
        )
        .expect_err("duplicate samples");
        assert_eq!(duplicate.exit_code().code(), 12);
    }
}
