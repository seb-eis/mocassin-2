// SPDX-License-Identifier: MIT

//! The MMC equilibrium break check: a fixed sliding window over accepted energy deltas.

use core::ops::BitOr;

use crate::context::ContextError;

/// The result of one break-check record.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum BreakStatus {
    /// The window is not full or the next interval is not due.
    Collecting,
    /// A due check was evaluated.
    Checked {
        /// The signed accepted-delta sum over the window in electronvolts.
        sum_ev: f64,
        /// The absolute lattice-energy tolerance threshold in electronvolts.
        threshold_ev: f64,
        /// Whether the threshold is at least the absolute sum.
        equilibrium: bool,
    },
    /// The zero-lattice-energy guard skipped the check.
    ZeroEnergySkipped,
    /// The exact-zero-sum guard skipped the check.
    ZeroSumSkipped,
    /// A delta, lattice energy, sum, or threshold was not finite.
    NonFinite,
}

/// Two independent pending guard-warning bits.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct BreakWarnings(u8);

impl BreakWarnings {
    /// The zero-lattice-energy guard bit.
    pub const ZERO_ENERGY: Self = Self(0b01);
    /// The exact-zero-sum guard bit.
    pub const ZERO_SUM: Self = Self(0b10);

    /// Returns `true` when no guard bit is set.
    #[must_use]
    pub const fn is_empty(self) -> bool {
        self.0 == 0
    }

    /// Returns `true` when this set contains every bit of `other`.
    #[must_use]
    pub const fn contains(self, other: Self) -> bool {
        self.0 & other.0 == other.0
    }

    /// Returns the union of two warning sets.
    #[must_use]
    pub const fn union(self, other: Self) -> Self {
        Self(self.0 | other.0)
    }

    /// Returns the number of set guard bits (0-2).
    #[must_use]
    pub const fn count(self) -> u8 {
        self.0.count_ones() as u8
    }
}

impl BitOr for BreakWarnings {
    type Output = Self;

    fn bitor(self, rhs: Self) -> Self::Output {
        self.union(rhs)
    }
}

/// A fixed sliding window of accepted deltas with the two documented guards.
#[derive(Clone, Debug)]
pub struct BreakCheck {
    ring: Vec<f64>,
    next: usize,
    filled: usize,
    since_check: u64,
    interval: u64,
    tolerance: f64,
    zero_floor: f64,
    equilibrium: bool,
    zero_energy_warned: bool,
    zero_sum_warned: bool,
    pending: BreakWarnings,
}

impl BreakCheck {
    /// Builds a break check with a ring of `window_len` accepted deltas.
    ///
    /// `interval == 0` means one check per window. The enabled check requires positive finite
    /// `tolerance`, positive `window_len`, `window_len <= max_window_mcs`, and finite non-negative
    /// `zero_energy_floor_ev`.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for an invalid value or an over-cap window.
    pub fn new(
        tolerance: f64,
        window_len: u64,
        interval: u64,
        zero_energy_floor_ev: f64,
        max_window_mcs: u64,
    ) -> Result<Self, ContextError> {
        if !tolerance.is_finite() || tolerance <= 0.0 {
            return Err(ContextError::InvalidInput {
                what: "MMC break tolerance",
                detail: "the enabled break tolerance must be finite and positive".to_owned(),
            });
        }
        if window_len == 0 {
            return Err(ContextError::InvalidInput {
                what: "MMC break window",
                detail: "the break sample length must be positive".to_owned(),
            });
        }
        if window_len > max_window_mcs {
            return Err(ContextError::LimitExceeded {
                what: "MMC break window",
                value: window_len,
                limit: max_window_mcs,
            });
        }
        let len = usize::try_from(window_len).map_err(|_| ContextError::LimitExceeded {
            what: "MMC break window",
            value: window_len,
            limit: max_window_mcs,
        })?;
        if !zero_energy_floor_ev.is_finite() || zero_energy_floor_ev < 0.0 {
            return Err(ContextError::InvalidInput {
                what: "zero_energy_floor_ev",
                detail: "the zero-energy floor must be finite and non-negative".to_owned(),
            });
        }
        let interval = if interval == 0 { window_len } else { interval };
        Ok(Self {
            ring: vec![0.0; len],
            next: 0,
            filled: 0,
            since_check: 0,
            interval,
            tolerance,
            zero_floor: zero_energy_floor_ev,
            equilibrium: false,
            zero_energy_warned: false,
            zero_sum_warned: false,
            pending: BreakWarnings::default(),
        })
    }

    /// Records one accepted delta and evaluates the check when due.
    #[must_use]
    pub fn record(&mut self, delta_ev: f64, lattice_energy_ev: f64) -> BreakStatus {
        if !delta_ev.is_finite() || !lattice_energy_ev.is_finite() {
            return BreakStatus::NonFinite;
        }
        let len = self.ring.len();
        self.ring[self.next] = delta_ev;
        self.next = (self.next + 1) % len;
        self.filled = (self.filled + 1).min(len);
        self.since_check = self.since_check.saturating_add(1);
        if self.filled < len || self.since_check < self.interval {
            return BreakStatus::Collecting;
        }
        self.since_check = 0;
        if self.zero_floor > 0.0 && lattice_energy_ev.abs() < self.zero_floor {
            self.note_zero_energy();
            return BreakStatus::ZeroEnergySkipped;
        }
        let mut sum = 0.0;
        for offset in 0..len {
            sum += self.ring[(self.next + offset) % len];
        }
        if !sum.is_finite() {
            return BreakStatus::NonFinite;
        }
        if sum == 0.0 {
            self.note_zero_sum();
            return BreakStatus::ZeroSumSkipped;
        }
        let threshold = (lattice_energy_ev * self.tolerance).abs();
        if !threshold.is_finite() {
            return BreakStatus::NonFinite;
        }
        let equilibrium = threshold >= sum.abs();
        if equilibrium {
            self.equilibrium = true;
        }
        BreakStatus::Checked {
            sum_ev: sum,
            threshold_ev: threshold,
            equilibrium,
        }
    }

    /// Returns and clears the pending guard-warning bits.
    pub fn take_pending_warnings(&mut self) -> BreakWarnings {
        core::mem::take(&mut self.pending)
    }

    /// Returns `true` when a check has declared equilibrium.
    #[must_use]
    pub const fn equilibrium(&self) -> bool {
        self.equilibrium
    }

    /// Returns `true` after the zero-energy guard first tripped.
    #[must_use]
    pub const fn zero_energy_warned(&self) -> bool {
        self.zero_energy_warned
    }

    /// Returns `true` after the exact-zero-sum guard first tripped.
    #[must_use]
    pub const fn zero_sum_warned(&self) -> bool {
        self.zero_sum_warned
    }

    fn note_zero_energy(&mut self) {
        if !self.zero_energy_warned {
            self.zero_energy_warned = true;
            self.pending = self.pending.union(BreakWarnings::ZERO_ENERGY);
        }
    }

    fn note_zero_sum(&mut self) {
        if !self.zero_sum_warned {
            self.zero_sum_warned = true;
            self.pending = self.pending.union(BreakWarnings::ZERO_SUM);
        }
    }
}
