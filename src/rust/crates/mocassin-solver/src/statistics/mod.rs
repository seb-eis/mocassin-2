// SPDX-License-Identifier: MIT

//! Derived transport statistics and the shared human statistics dump.
//!
//! [`derive`] computes the per-species and charge-carrier total values from the live KMC context and
//! [`StatisticsCollector`](crate::kmc::StatisticsCollector). [`format`] renders the shared
//! `<STATISTICS_DUMP>` block for KMC and MMC without performing I/O.

pub mod derive;
pub mod format;

pub use derive::{
    ANGSTROM_TO_M, BOLTZMANN_J_PER_K, CUBIC_ANGSTROM_TO_M3, DerivedStatistics, ELEMENTARY_CHARGE_C,
    EnsembleStatistics, SpeciesStatistics, derive_statistics,
};
pub use format::{OutputPaths, StatisticsDump};

use crate::context::SimulationContext;

/// Returns the supercell volume in cubic metres, or `None` when the cell vectors are invalid.
pub(crate) fn volume_m3(context: &SimulationContext) -> Option<f64> {
    let [a, b, c] = context.job.model.structure.cell_vectors_ang;
    if !a
        .iter()
        .chain(&b)
        .chain(&c)
        .all(|component| component.is_finite())
    {
        return None;
    }
    let cross = [
        b[1] * c[2] - b[2] * c[1],
        b[2] * c[0] - b[0] * c[2],
        b[0] * c[1] - b[1] * c[0],
    ];
    let determinant = a[0] * cross[0] + a[1] * cross[1] + a[2] * cross[2];
    if !determinant.is_finite() {
        return None;
    }
    let volume =
        determinant.abs() * f64::from(context.dimensions.cell_count()) * CUBIC_ANGSTROM_TO_M3;
    if volume.is_finite() && volume > 0.0 {
        Some(volume)
    } else {
        None
    }
}
