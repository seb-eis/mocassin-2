// SPDX-License-Identifier: MIT

//! The live tracker values and jump histograms owned by the KMC engine.
//!
//! The tracker keys come from the Step 14 context index space: `global` is indexed by the compiled global
//! tracker id, `mobile` by the classified mobile tracker id, and `static_` by the `cell · static-per-cell` id. The
//! jump histograms are per global tracker and are updated by the cycle; `NoJumpLogging` allocates no histogram
//! storage and records nothing, while the tracker values still update because they feed evaluation.

use core::mem::size_of;

use crate::context::{ContextError, SimulationContext};

use super::resume::LiveTrackerValues;

/// The default number of jump-histogram bins.
pub const JUMP_HISTOGRAM_BINS: usize = 1000;

/// One linear jump histogram in electronvolts.
#[derive(Clone, Debug, PartialEq)]
pub struct JumpHistogram {
    /// The lower edge in electronvolts.
    pub min_ev: f64,
    /// The upper edge in electronvolts; values at or above it increment [`JumpHistogram::overflow`].
    pub max_ev: f64,
    /// `bins.len() / (max_ev - min_ev)`.
    pub inverse_step: f64,
    /// Values below [`JumpHistogram::min_ev`].
    pub underflow: u64,
    /// Values at or above [`JumpHistogram::max_ev`].
    pub overflow: u64,
    /// The bin counts.
    pub bins: Vec<u64>,
}

impl JumpHistogram {
    /// Builds a zeroed histogram over `[min_ev, max_ev)` with `bins` bins.
    ///
    /// # Panics
    ///
    /// Panics when `bins` is zero, when the range is not finite and positive, or when the inverse step is not
    /// finite. Callers pass the validated `jump_log_max_ev`; the fixed minimum is zero.
    #[must_use]
    pub fn new(min_ev: f64, max_ev: f64, bins: usize) -> Self {
        assert!(bins > 0, "a histogram needs at least one bin");
        let width = max_ev - min_ev;
        assert!(
            width.is_finite() && width > 0.0,
            "histogram range must be finite and positive"
        );
        let inverse_step = bins as f64 / width;
        assert!(
            inverse_step.is_finite(),
            "histogram inverse step must be finite"
        );
        Self {
            min_ev,
            max_ev,
            inverse_step,
            underflow: 0,
            overflow: 0,
            bins: vec![0; bins],
        }
    }

    /// Resets every count, preserving the bin layout and edges.
    pub(crate) fn reset(&mut self) {
        self.underflow = 0;
        self.overflow = 0;
        self.bins.fill(0);
    }

    /// Records one value in electronvolts.
    pub fn record(&mut self, value_ev: f64) {
        if value_ev < self.min_ev {
            self.underflow = self.underflow.saturating_add(1);
            return;
        }
        let scaled = (value_ev - self.min_ev) * self.inverse_step;
        if !scaled.is_finite() {
            self.overflow = self.overflow.saturating_add(1);
            return;
        }
        let index = scaled as usize;
        match self.bins.get_mut(index) {
            Some(bin) => *bin = bin.saturating_add(1),
            None => self.overflow = self.overflow.saturating_add(1),
        }
    }
}

/// The four histograms and accepted count of one global tracker.
#[derive(Clone, Debug, PartialEq)]
pub struct JumpStatistics {
    /// Raw S1 contribution: site+pair vectors plus every path-node centre cluster term (node 0 excluded).
    pub edge: JumpHistogram,
    /// Positive `S2 - S0` conformation term.
    pub positive_conf: JumpHistogram,
    /// Absolute negative `S2 - S0` conformation term.
    pub negative_conf: JumpHistogram,
    /// The total forward barrier including the field term.
    pub total: JumpHistogram,
    /// Accepted and start-unstable transitions for this global tracker.
    pub accepted_count: u64,
}

impl JumpStatistics {
    fn new(max_ev: f64) -> Self {
        Self {
            edge: JumpHistogram::new(0.0, max_ev, JUMP_HISTOGRAM_BINS),
            positive_conf: JumpHistogram::new(0.0, max_ev, JUMP_HISTOGRAM_BINS),
            negative_conf: JumpHistogram::new(0.0, max_ev, JUMP_HISTOGRAM_BINS),
            total: JumpHistogram::new(0.0, max_ev, JUMP_HISTOGRAM_BINS),
            accepted_count: 0,
        }
    }

    fn record_attempt(&mut self, values: [f64; 4], accepted: bool) {
        self.edge.record(values[0]);
        self.positive_conf.record(values[1]);
        self.negative_conf.record(values[2]);
        self.total.record(values[3]);
        if accepted {
            self.accepted_count = self.accepted_count.saturating_add(1);
        }
    }

    fn reset(&mut self) {
        self.edge.reset();
        self.positive_conf.reset();
        self.negative_conf.reset();
        self.total.reset();
        self.accepted_count = 0;
    }
}

/// The live tracker values and, unless disabled, jump histograms.
#[derive(Clone, Debug, PartialEq)]
pub struct StatisticsCollector {
    global: Vec<[f64; 3]>,
    mobile: Vec<[f64; 3]>,
    static_: Vec<[f64; 3]>,
    jump: Option<Vec<JumpStatistics>>,
}

impl StatisticsCollector {
    /// Plans and allocates the live statistics once from the context index space.
    ///
    /// The tracker arrays always allocate. The jump histograms allocate only when `jump_logging` is true.
    /// `jump_log_max_ev` must be finite and positive. The planned `size_of`-based byte count is compared with
    /// `max_statistics_bytes` before the first allocation; an over-cap job returns
    /// [`ContextError::LimitExceeded`] with `what = "KMC statistics bytes"` (exit 12).
    ///
    /// # Errors
    ///
    /// Returns exit 12 for a non-finite/non-positive `jump_log_max_ev` or an over-cap plan.
    pub fn new(
        ctx: &SimulationContext,
        jump_logging: bool,
        jump_log_max_ev: f64,
        max_statistics_bytes: u64,
    ) -> Result<Self, ContextError> {
        if !jump_log_max_ev.is_finite() || jump_log_max_ev <= 0.0 {
            return Err(ContextError::InvalidInput {
                what: "jump_log_max_ev",
                detail: format!(
                    "the histogram upper edge must be finite and positive, found {jump_log_max_ev}"
                ),
            });
        }
        if !(JUMP_HISTOGRAM_BINS as f64 / jump_log_max_ev).is_finite() {
            return Err(ContextError::InvalidInput {
                what: "jump_log_max_ev",
                detail: format!(
                    "the histogram upper edge {jump_log_max_ev} does not yield a finite bin width"
                ),
            });
        }

        let global = u64::from(ctx.trackers.global_tracker_count);
        let mobile = u64::from(ctx.trackers.mobile_count());
        let static_ = u64::from(ctx.trackers.static_tracker_count);
        let planned = planned_statistics_bytes(global, mobile, static_, jump_logging)
            .ok_or_else(|| over_cap(max_statistics_bytes))?;
        if planned > max_statistics_bytes {
            return Err(ContextError::LimitExceeded {
                what: "KMC statistics bytes",
                value: planned,
                limit: max_statistics_bytes,
            });
        }

        let global_values = vec![[0.0_f64; 3]; global as usize];
        let mobile_values = vec![[0.0_f64; 3]; mobile as usize];
        let static_values = vec![[0.0_f64; 3]; static_ as usize];
        let jump = jump_logging.then(|| {
            (0..global)
                .map(|_| JumpStatistics::new(jump_log_max_ev))
                .collect()
        });

        Ok(Self {
            global: global_values,
            mobile: mobile_values,
            static_: static_values,
            jump,
        })
    }

    /// Returns the global tracker displacement values.
    #[must_use]
    pub fn global(&self) -> &[[f64; 3]] {
        &self.global
    }

    /// Returns the mobile tracker displacement values.
    #[must_use]
    pub fn mobile(&self) -> &[[f64; 3]] {
        &self.mobile
    }

    /// Returns the static tracker displacement values.
    #[must_use]
    pub fn static_(&self) -> &[[f64; 3]] {
        &self.static_
    }

    /// Returns the jump histograms, or `None` under `NoJumpLogging`.
    #[must_use]
    pub fn jump_statistics(&self) -> Option<&[JumpStatistics]> {
        self.jump.as_deref()
    }

    /// Zeroes every tracker value, histogram, and accepted count for the pre-run reset.
    pub(crate) fn reset(&mut self) {
        self.global.fill([0.0; 3]);
        self.mobile.fill([0.0; 3]);
        self.static_.fill([0.0; 3]);
        if let Some(jump) = &mut self.jump {
            for statistics in jump {
                statistics.reset();
            }
        }
    }

    /// Restores validated live tracker values and histograms by id.
    ///
    /// Lengths and histogram ranges are validated by the resume module. Under `NoJumpLogging` the collector has
    /// no histogram storage and the supplied list is ignored.
    pub(crate) fn restore(
        &mut self,
        values: &LiveTrackerValues,
        histograms: Option<&[JumpStatistics]>,
    ) {
        self.global.clone_from(&values.global);
        self.mobile.clone_from(&values.mobile);
        self.static_.clone_from(&values.static_);
        if let Some(target) = &mut self.jump
            && let Some(source) = histograms
        {
            for (target, source) in target.iter_mut().zip(source) {
                *target = source.clone();
            }
        }
    }

    /// Adds one departure-point movement vector to the present tracker targets.
    pub(crate) fn add_movement(
        &mut self,
        static_id: Option<u32>,
        mobile_id: Option<u32>,
        global_id: Option<u8>,
        movement: [f64; 3],
    ) {
        if let Some(id) = static_id
            && let Some(value) = self.static_.get_mut(id as usize)
        {
            add(value, movement);
        }
        if let Some(id) = mobile_id
            && let Some(value) = self.mobile.get_mut(id as usize)
        {
            add(value, movement);
        }
        if let Some(id) = global_id
            && let Some(value) = self.global.get_mut(usize::from(id))
        {
            add(value, movement);
        }
    }

    /// Records one attempt in the global tracker's histograms.
    pub(crate) fn record_attempt(&mut self, global_id: u8, values: [f64; 4], accepted: bool) {
        let Some(jump) = &mut self.jump else {
            return;
        };
        let Some(statistics) = jump.get_mut(usize::from(global_id)) else {
            debug_assert!(
                false,
                "the rule tracker index was validated at construction"
            );
            return;
        };
        statistics.record_attempt(values, accepted);
    }
}

/// Adds `movement` component-wise to one tracker value.
fn add(target: &mut [f64; 3], movement: [f64; 3]) {
    target[0] += movement[0];
    target[1] += movement[1];
    target[2] += movement[2];
}

/// Returns the checked planned byte count for the live statistics.
fn planned_statistics_bytes(
    global: u64,
    mobile: u64,
    static_: u64,
    jump_logging: bool,
) -> Option<u64> {
    let mut total = (size_of::<Vec<[f64; 3]>>() as u64).checked_mul(3)?;
    let trackers = global.checked_add(mobile)?.checked_add(static_)?;
    total = total.checked_add(trackers.checked_mul(size_of::<[f64; 3]>() as u64)?)?;
    if jump_logging {
        let bins = JUMP_HISTOGRAM_BINS as u64;
        let bin_bytes = bins.checked_mul(size_of::<u64>() as u64)?.checked_mul(4)?;
        let per_tracker = (size_of::<JumpStatistics>() as u64).checked_add(bin_bytes)?;
        total = total.checked_add(size_of::<Vec<JumpStatistics>>() as u64)?;
        total = total.checked_add(global.checked_mul(per_tracker)?)?;
    }
    Some(total)
}

fn over_cap(limit: u64) -> ContextError {
    ContextError::LimitExceeded {
        what: "KMC statistics bytes",
        value: u64::MAX,
        limit,
    }
}
