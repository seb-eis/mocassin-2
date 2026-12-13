// SPDX-License-Identifier: MIT

//! The cumulative-MCS write-target cursor shared by the KMC and MMC run loops.

/// The cumulative-MCS cursor over the `writeOutCount` targets.
#[derive(Clone, Copy, Debug)]
pub(crate) struct TargetCursor {
    next_index: u64,
    count: u64,
    base: u64,
    span: u64,
    total: u64,
    last: u64,
}

impl TargetCursor {
    /// Creates a cursor for `count` targets in `[base, total)`, skipping targets already reached at `mcs`.
    pub(crate) fn new(base: u64, total: u64, write_out_count: u32, mcs: u64) -> Self {
        let count = u64::from(write_out_count);
        let mut cursor = Self {
            next_index: 1,
            count,
            base,
            span: total.saturating_sub(base),
            total,
            last: mcs,
        };
        while cursor.next_index <= cursor.count {
            let target = cursor.value(cursor.next_index);
            if target >= cursor.total {
                cursor.next_index = cursor.count.saturating_add(1);
                break;
            }
            if target > mcs {
                break;
            }
            cursor.last = target;
            cursor.next_index += 1;
        }
        cursor
    }

    /// Returns the next target reached at `mcs`, or `None`.
    pub(crate) fn next(&mut self, mcs: u64) -> Option<u64> {
        loop {
            if self.next_index > self.count {
                return None;
            }
            let target = self.value(self.next_index);
            if target >= self.total {
                self.next_index = self.count.saturating_add(1);
                return None;
            }
            if target > mcs {
                return None;
            }
            self.next_index += 1;
            if target <= self.last {
                continue;
            }
            self.last = target;
            return Some(target);
        }
    }

    fn value(&self, index: u64) -> u64 {
        let numerator = u128::from(index) * u128::from(self.span);
        let denominator = u128::from(self.count) + 1;
        self.base + (numerator / denominator) as u64
    }
}

#[cfg(test)]
mod tests {
    use super::TargetCursor;

    #[test]
    fn zero_count_has_no_targets() {
        let mut cursor = TargetCursor::new(0, 200, 0, 0);
        assert_eq!(cursor.next(0), None);
    }

    #[test]
    fn targets_are_the_documented_formula_and_coalesce() {
        let mut cursor = TargetCursor::new(0, 200, 3, 0);
        assert_eq!(cursor.next(49), None);
        assert_eq!(cursor.next(50), Some(50));
        assert_eq!(cursor.next(100), Some(100));
        assert_eq!(cursor.next(150), Some(150));
        assert_eq!(cursor.next(200), None);
    }

    #[test]
    fn targets_already_passed_are_skipped() {
        let mut cursor = TargetCursor::new(0, 200, 3, 120);
        assert_eq!(cursor.next(120), None);
        assert_eq!(cursor.next(150), Some(150));
    }
}
