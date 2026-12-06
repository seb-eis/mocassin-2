// SPDX-License-Identifier: MIT

//! The injected wall clock used for progress, ETA, and the time-limit abort.

use std::time::{Duration, Instant};

/// A monotonic wall clock. `elapsed` is measured from the clock's own origin.
pub trait Clock {
    /// Returns the time elapsed since this clock's origin.
    fn elapsed(&self) -> Duration;
}

/// The production clock backed by `std::time::Instant`.
#[derive(Clone, Copy, Debug)]
pub struct SystemClock {
    origin: Instant,
}

impl SystemClock {
    /// Creates a clock with its origin at the current instant.
    #[must_use]
    pub fn new() -> Self {
        Self {
            origin: Instant::now(),
        }
    }
}

impl Default for SystemClock {
    fn default() -> Self {
        Self::new()
    }
}

impl Clock for SystemClock {
    fn elapsed(&self) -> Duration {
        self.origin.elapsed()
    }
}
