// SPDX-License-Identifier: MIT

//! 17B break-check policy tests.

use mocassin_solver::mmc::{BreakCheck, BreakStatus, BreakWarnings};

const MAX: u64 = 1_000;

fn check(tolerance: f64, window: u64, interval: u64) -> BreakCheck {
    BreakCheck::new(tolerance, window, interval, 1e-12, MAX).expect("break check")
}

#[test]
fn mmc_break_check_stops_at_tolerance() {
    let mut check = check(0.05, 4, 4);
    for _ in 0..3 {
        assert_eq!(check.record(0.01, 1.0), BreakStatus::Collecting);
    }
    match check.record(0.01, 1.0) {
        BreakStatus::Checked {
            sum_ev,
            threshold_ev,
            equilibrium,
        } => {
            assert!((sum_ev - 0.04).abs() < 1e-12);
            assert!((threshold_ev - 0.05).abs() < 1e-12);
            assert!(equilibrium);
        }
        other => panic!("expected Checked, got {other:?}"),
    }
    assert!(check.equilibrium());
}

#[test]
fn mmc_break_check_does_not_fire_below_tolerance() {
    let mut check = check(0.05, 4, 4);
    for _ in 0..3 {
        assert_eq!(check.record(0.015, 1.0), BreakStatus::Collecting);
    }
    match check.record(0.015, 1.0) {
        BreakStatus::Checked {
            sum_ev,
            threshold_ev,
            equilibrium,
        } => {
            assert!((sum_ev - 0.06).abs() < 1e-12);
            assert!((threshold_ev - 0.05).abs() < 1e-12);
            assert!(!equilibrium);
        }
        other => panic!("expected Checked, got {other:?}"),
    }
    assert!(!check.equilibrium());
    assert_eq!(
        check.record(0.0, 1.0),
        BreakStatus::Collecting,
        "the next window is collected"
    );
}

#[test]
fn mmc_break_check_window_not_full_does_not_fire() {
    let mut check = check(0.05, 4, 4);
    for _ in 0..3 {
        assert_eq!(check.record(0.01, 1.0), BreakStatus::Collecting);
    }
    assert!(!check.equilibrium());
    assert!(check.take_pending_warnings().is_empty());
}

#[test]
fn mmc_break_check_interval_zero_checks_each_window() {
    let mut check = check(0.01, 4, 0);
    for _ in 0..3 {
        assert_eq!(check.record(0.001, 1.0), BreakStatus::Collecting);
    }
    assert!(matches!(
        check.record(0.001, 1.0),
        BreakStatus::Checked { .. }
    ));
    for _ in 0..3 {
        assert_eq!(check.record(0.001, 1.0), BreakStatus::Collecting);
    }
    assert!(matches!(
        check.record(0.001, 1.0),
        BreakStatus::Checked { .. }
    ));
}

#[test]
fn mmc_break_check_interval_slides() {
    let mut check = check(0.01, 4, 2);
    for value in [0.01, 0.02, 0.03] {
        assert_eq!(check.record(value, 1.0), BreakStatus::Collecting);
    }
    match check.record(0.04, 1.0) {
        BreakStatus::Checked {
            sum_ev,
            threshold_ev,
            equilibrium,
        } => {
            assert!((sum_ev - 0.10).abs() < 1e-12);
            assert!((threshold_ev - 0.01).abs() < 1e-12);
            assert!(!equilibrium);
        }
        other => panic!("expected Checked, got {other:?}"),
    }
    assert_eq!(check.record(0.05, 1.0), BreakStatus::Collecting);
    match check.record(0.06, 1.0) {
        BreakStatus::Checked {
            sum_ev,
            threshold_ev,
            equilibrium,
        } => {
            assert!((sum_ev - 0.18).abs() < 1e-12);
            assert!((threshold_ev - 0.01).abs() < 1e-12);
            assert!(!equilibrium);
        }
        other => panic!("expected Checked, got {other:?}"),
    }
}

#[test]
fn mmc_break_check_zero_energy_guard_skips_and_warns_once() {
    let mut check = BreakCheck::new(0.05, 1, 1, 1e-12, MAX).expect("break check");
    assert_eq!(check.record(0.0, 0.0), BreakStatus::ZeroEnergySkipped);
    assert!(!check.equilibrium());
    assert!(check.zero_energy_warned());
    assert_eq!(check.take_pending_warnings(), BreakWarnings::ZERO_ENERGY);
    assert_eq!(check.record(0.0, 0.0), BreakStatus::ZeroEnergySkipped);
    assert!(check.take_pending_warnings().is_empty());
}

#[test]
fn mmc_break_check_zero_sum_guard_skips_flat_nonzero_energy() {
    let mut check = BreakCheck::new(1.0, 2, 2, 1e-12, MAX).expect("break check");
    assert_eq!(check.record(0.5, 1.0), BreakStatus::Collecting);
    assert_eq!(check.record(-0.5, 1.0), BreakStatus::ZeroSumSkipped);
    assert!(!check.equilibrium());
    assert!(check.zero_sum_warned());
    assert_eq!(check.take_pending_warnings(), BreakWarnings::ZERO_SUM);
}

#[test]
fn mmc_break_check_tiny_nonzero_sum_is_compared() {
    let mut check = BreakCheck::new(1.0, 2, 2, 1e-12, MAX).expect("break check");
    assert_eq!(check.record(0.5, 1.0), BreakStatus::Collecting);
    assert!(matches!(
        check.record(-0.499_999_999_999_999, 1.0),
        BreakStatus::Checked {
            equilibrium: true,
            ..
        }
    ));
}

#[test]
fn mmc_break_check_negative_energy_uses_absolute_threshold() {
    let mut check = BreakCheck::new(0.05, 2, 2, 1e-12, MAX).expect("break check");
    assert_eq!(check.record(-0.02, -1.0), BreakStatus::Collecting);
    match check.record(-0.02, -1.0) {
        BreakStatus::Checked {
            sum_ev,
            threshold_ev,
            equilibrium,
        } => {
            assert!((sum_ev + 0.04).abs() < 1e-12);
            assert!((threshold_ev - 0.05).abs() < 1e-12);
            assert!(equilibrium);
        }
        other => panic!("expected Checked, got {other:?}"),
    }
}

#[test]
fn mmc_break_check_skipped_check_consumes_interval() {
    let mut check = BreakCheck::new(0.05, 2, 2, 1e-12, MAX).expect("break check");
    assert_eq!(check.record(0.0, 0.0), BreakStatus::Collecting);
    assert_eq!(check.record(0.0, 0.0), BreakStatus::ZeroEnergySkipped);
    assert_eq!(check.record(0.1, 1.0), BreakStatus::Collecting);
    assert!(matches!(
        check.record(0.1, 1.0),
        BreakStatus::Checked { .. }
    ));
}

#[test]
fn mmc_break_check_no_accepted_swaps_never_fires() {
    let check = check(0.05, 2, 2);
    assert!(!check.equilibrium());
    assert!(!check.zero_energy_warned());
    assert!(!check.zero_sum_warned());
}

#[test]
fn mmc_break_check_new_rejects_zero_tolerance() {
    let error = BreakCheck::new(0.0, 2, 2, 1e-12, MAX).expect_err("zero tolerance");
    assert_eq!(error.exit_code().code(), 12);
}

#[test]
fn mmc_break_check_rejects_invalid_window_or_floor() {
    for error in [
        BreakCheck::new(0.05, 0, 0, 1e-12, MAX).expect_err("zero window"),
        BreakCheck::new(0.05, 2, 2, 1e-12, 1).expect_err("over cap"),
        BreakCheck::new(0.05, 2, 2, f64::NAN, MAX).expect_err("non-finite floor"),
    ] {
        assert_eq!(error.exit_code().code(), 12);
    }
}

#[test]
fn mmc_break_check_warnings_are_two_independent_bits() {
    let mut check = BreakCheck::new(0.05, 1, 1, 1e-12, MAX).expect("break check");
    assert_eq!(check.record(0.0, 0.0), BreakStatus::ZeroEnergySkipped);
    let first = check.take_pending_warnings();
    assert!(first.contains(BreakWarnings::ZERO_ENERGY));
    assert!(!first.contains(BreakWarnings::ZERO_SUM));
    assert_eq!(first.count(), 1);
    let both = BreakWarnings::ZERO_ENERGY.union(BreakWarnings::ZERO_SUM);
    assert_eq!(both.count(), 2);
}
