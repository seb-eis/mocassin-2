// SPDX-License-Identifier: MIT

//! Pure derived transport statistics over the live KMC context and tracker values.

use crate::context::SimulationContext;
use crate::kmc::StatisticsCollector;

/// The elementary charge in coulombs.
pub const ELEMENTARY_CHARGE_C: f64 = 1.602_176_634e-19;

/// The Boltzmann constant in joules per kelvin.
pub const BOLTZMANN_J_PER_K: f64 = 1.380_649e-23;

/// Conversion factor from ångström to metres.
pub const ANGSTROM_TO_M: f64 = 1.0e-10;

/// Conversion factor from cubic ångström to cubic metres.
pub const CUBIC_ANGSTROM_TO_M3: f64 = 1.0e-30;

/// The derived statistics of one tracked ensemble (a species or the carrier total).
#[derive(Clone, Debug, PartialEq)]
pub struct EnsembleStatistics {
    /// The tracked ensemble count `N` (number of mobile identities).
    pub tracked_count: u64,
    /// The matching accepted step count `MCS_s` for the ensemble.
    pub mcs: u64,
    /// The ensemble displacement sum `R` in metres.
    pub ensemble_displacement_m: Option<[f64; 3]>,
    /// The component-wise squared displacement sum `R²` in m².
    pub ensemble_squared_displacement_m2: Option<[f64; 3]>,
    /// The mean displacement `<R>` in metres.
    pub mean_displacement_m: Option<[f64; 3]>,
    /// The per-axis mean squared displacement `<R²>` in m².
    pub mean_squared_displacement_m2: Option<[f64; 3]>,
    /// The per-axis diffusion coefficients `D_x, D_y, D_z` in m²/s.
    pub diffusion_axis_m2_s: Option<[f64; 3]>,
    /// The origin-based total tracer diffusion coefficient in m²/s.
    pub tracer_diffusion_m2_s: Option<f64>,
    /// The field-projected mobility in m²/(V·s).
    pub field_mobility_m2_vs: Option<f64>,
    /// The field-direction conductivity in S/m.
    pub conductivity_s_m: Option<f64>,
    /// The Nernst–Einstein diffusion coefficient in m²/s.
    pub nernst_einstein_m2_s: Option<f64>,
    /// The Haven ratio (dimensionless).
    pub haven_ratio: Option<f64>,
    /// The average migration rate in Hz.
    pub migration_rate_hz: Option<f64>,
}

/// The derived statistics of one compiled particle species.
#[derive(Clone, Debug, PartialEq)]
pub struct SpeciesStatistics {
    /// The compiled particle index (`0` is void).
    pub particle_id: u8,
    /// The species charge number `z_s`.
    pub charge: f64,
    /// Whether the particle represents a vacancy.
    pub is_vacancy: bool,
    /// The species number density `n_s = N_s / V` in m^-3.
    pub density_m3: Option<f64>,
    /// The ensemble values for this species.
    pub ensemble: EnsembleStatistics,
}

/// All derived statistics for one live KMC state.
#[derive(Clone, Debug, PartialEq)]
pub struct DerivedStatistics {
    /// The simulated time in seconds copied from the context.
    pub time_s: f64,
    /// The supercell volume in m³, when the cell vectors are valid.
    pub volume_m3: Option<f64>,
    /// Per-species values indexed by compiled particle id (including void at 0).
    pub species: Vec<SpeciesStatistics>,
    /// The charge-carrier total ensemble.
    pub total: EnsembleStatistics,
}

#[derive(Clone, Copy)]
struct Accumulator {
    count: u64,
    r: [f64; 3],
    r2: [f64; 3],
    finite: bool,
}

impl Accumulator {
    const fn new() -> Self {
        Self {
            count: 0,
            r: [0.0; 3],
            r2: [0.0; 3],
            finite: true,
        }
    }

    fn add(&mut self, displacement: Option<[f64; 3]>) {
        self.count = self.count.saturating_add(1);
        match displacement {
            Some(value) if value.iter().all(|component| component.is_finite()) => {
                for (axis, component) in value.iter().copied().enumerate() {
                    self.r[axis] += component;
                    self.r2[axis] += component * component;
                }
                if !self.r.iter().all(|component| component.is_finite())
                    || !self.r2.iter().all(|component| component.is_finite())
                {
                    self.finite = false;
                }
            }
            _ => self.finite = false,
        }
    }
}

struct BaseEnsemble {
    ensemble: EnsembleStatistics,
}

/// Computes the derived statistics from the live KMC context and tracker values.
///
/// The calculation is pure over the borrowed context and collector. It never mutates either and never panics
/// on missing/out-of-range optional model entries; undefined values are represented as `None`.
#[must_use]
pub fn derive_statistics(
    context: &SimulationContext,
    statistics: &StatisticsCollector,
) -> DerivedStatistics {
    let time_s = context.time_s;
    let valid_time = time_s.is_finite() && time_s > 0.0;
    let field_modulus = context.job.settings.electric_field_vm;
    let field_direction = context.field_direction();
    let valid_field = field_modulus.is_finite()
        && field_modulus > 0.0
        && field_direction
            .iter()
            .all(|component| component.is_finite());
    let temperature = context.job.settings.temperature_k;
    let valid_temperature = temperature.is_finite() && temperature > 0.0;
    let kt_joules = BOLTZMANN_J_PER_K * temperature;
    let volume_m3 = super::volume_m3(context);
    let cell_vectors = context.job.model.structure.cell_vectors_ang;

    let particle_count = context.dimensions.pc() as usize;
    let particles = &context.job.model.particle;
    let charges = &particles.charges;
    let vacancies = &particles.is_vacancy;
    let mobile_positions = context.mobile_positions();
    let mobile_values = statistics.mobile();

    let mut accumulators = vec![Accumulator::new(); particle_count];
    let mut total_accumulator = Accumulator::new();
    let mut carrier_flags = vec![false; particle_count];
    for (particle, flag) in carrier_flags.iter_mut().enumerate().skip(1) {
        let charge = charges.get(particle).copied().unwrap_or(0.0);
        let is_vacancy = vacancies.get(particle).copied().unwrap_or(false);
        *flag = !is_vacancy && charge.is_finite() && charge != 0.0;
    }

    let lattice_particles = context.lattice.particles();
    for (id, displacement) in mobile_values.iter().enumerate() {
        let Some(&environment) = mobile_positions.get(id) else {
            continue;
        };
        let Some(particle) = lattice_particles
            .get(environment as usize)
            .map(|particle| particle.get())
        else {
            continue;
        };
        let species = usize::from(particle);
        if species == 0 || species >= particle_count {
            continue;
        }
        let cartesian = fractional_to_cartesian_m(*displacement, &cell_vectors);
        accumulators[species].add(cartesian);
        if carrier_flags[species] {
            total_accumulator.add(cartesian);
        }
    }

    let mut species = Vec::with_capacity(particle_count);
    for particle in 0..particle_count {
        let charge = charges.get(particle).copied().unwrap_or(0.0);
        let is_vacancy = vacancies.get(particle).copied().unwrap_or(false);
        let mcs = context
            .counters
            .per_particle
            .get(particle)
            .map_or(0, |counter| counter.success);
        if particle == 0 {
            species.push(SpeciesStatistics {
                particle_id: 0,
                charge,
                is_vacancy,
                density_m3: None,
                ensemble: empty_ensemble(),
            });
            continue;
        }
        let accumulator = accumulators[particle];
        let density = volume_m3
            .map(|volume| accumulator.count as f64 / volume)
            .filter(|density| density.is_finite());
        let base = base_ensemble(accumulator.count, mcs, accumulator, valid_time, time_s);
        let mut ensemble = base.ensemble;
        let is_carrier = carrier_flags[particle];
        ensemble.field_mobility_m2_vs = if is_carrier {
            field_mobility(
                ensemble.mean_displacement_m,
                field_direction,
                field_modulus,
                valid_field,
                valid_time,
                time_s,
            )
        } else {
            None
        };
        ensemble.conductivity_s_m = if is_carrier {
            conductivity(ensemble.field_mobility_m2_vs, charge, density)
        } else {
            None
        };
        ensemble.nernst_einstein_m2_s = if is_carrier {
            nernst_einstein(
                ensemble.conductivity_s_m,
                charge,
                density,
                kt_joules,
                valid_temperature,
            )
        } else {
            None
        };
        ensemble.haven_ratio = haven_ratio(
            ensemble.tracer_diffusion_m2_s,
            ensemble.nernst_einstein_m2_s,
        );
        species.push(SpeciesStatistics {
            particle_id: particle as u8,
            charge,
            is_vacancy,
            density_m3: density,
            ensemble,
        });
    }

    let total_mcs: u64 = species
        .iter()
        .enumerate()
        .filter(|(particle, _)| carrier_flags.get(*particle).copied().unwrap_or(false))
        .map(|(_, value)| value.ensemble.mcs)
        .fold(0_u64, u64::saturating_add);
    let mut total = base_ensemble(
        total_accumulator.count,
        total_mcs,
        total_accumulator,
        valid_time,
        time_s,
    )
    .ensemble;
    total.field_mobility_m2_vs = field_mobility(
        total.mean_displacement_m,
        field_direction,
        field_modulus,
        valid_field,
        valid_time,
        time_s,
    );
    total.conductivity_s_m = if valid_field && valid_time && total.tracked_count > 0 {
        let mut sum = 0.0_f64;
        let mut any = false;
        let mut ok = true;
        for (particle, value) in species.iter().enumerate() {
            if !carrier_flags.get(particle).copied().unwrap_or(false)
                || value.ensemble.tracked_count == 0
            {
                continue;
            }
            any = true;
            match value.ensemble.conductivity_s_m {
                Some(sigma) if sigma.is_finite() => sum += sigma,
                _ => {
                    ok = false;
                    break;
                }
            }
        }
        (ok && any && sum.is_finite()).then_some(sum)
    } else {
        None
    };
    total.nernst_einstein_m2_s = if valid_temperature && total.conductivity_s_m.is_some() {
        let mut denominator = 0.0_f64;
        let mut ok = true;
        for (particle, value) in species.iter().enumerate() {
            if !carrier_flags.get(particle).copied().unwrap_or(false) {
                continue;
            }
            let Some(density) = value.density_m3.filter(|density| density.is_finite()) else {
                ok = false;
                break;
            };
            let z_e = value.charge * ELEMENTARY_CHARGE_C;
            let term = density * z_e * z_e;
            if !term.is_finite() {
                ok = false;
                break;
            }
            denominator += term;
            if !denominator.is_finite() {
                ok = false;
                break;
            }
        }
        if ok && denominator > 0.0 && kt_joules.is_finite() && kt_joules > 0.0 {
            total
                .conductivity_s_m
                .and_then(|sigma| finite(sigma * kt_joules / denominator))
        } else {
            None
        }
    } else {
        None
    };
    total.haven_ratio = haven_ratio(total.tracer_diffusion_m2_s, total.nernst_einstein_m2_s);

    DerivedStatistics {
        time_s,
        volume_m3,
        species,
        total,
    }
}

fn base_ensemble(
    count: u64,
    mcs: u64,
    accumulator: Accumulator,
    valid_time: bool,
    time_s: f64,
) -> BaseEnsemble {
    let movement_ok = count > 0 && accumulator.finite;
    let (r, r2, mean_r, mean_r2) = if movement_ok {
        let divisor = count as f64;
        let r = finite_vec3(accumulator.r);
        let r2 = finite_vec3(accumulator.r2);
        let mean_r = r.and_then(|value| finite_vec3(value.map(|v| v / divisor)));
        let mean_r2 = r2.and_then(|value| finite_vec3(value.map(|v| v / divisor)));
        (r, r2, mean_r, mean_r2)
    } else {
        (None, None, None, None)
    };
    let diffusion_axis = if valid_time {
        mean_r2.and_then(|value| finite_vec3(value.map(|component| component / (2.0 * time_s))))
    } else {
        None
    };
    let tracer = if valid_time {
        mean_r2.and_then(|value| finite((value[0] + value[1] + value[2]) / (6.0 * time_s)))
    } else {
        None
    };
    let migration = if valid_time && count > 0 {
        finite(mcs as f64 / (time_s * count as f64))
    } else {
        None
    };
    BaseEnsemble {
        ensemble: EnsembleStatistics {
            tracked_count: count,
            mcs,
            ensemble_displacement_m: r,
            ensemble_squared_displacement_m2: r2,
            mean_displacement_m: mean_r,
            mean_squared_displacement_m2: mean_r2,
            diffusion_axis_m2_s: diffusion_axis,
            tracer_diffusion_m2_s: tracer,
            field_mobility_m2_vs: None,
            conductivity_s_m: None,
            nernst_einstein_m2_s: None,
            haven_ratio: None,
            migration_rate_hz: migration,
        },
    }
}

fn empty_ensemble() -> EnsembleStatistics {
    EnsembleStatistics {
        tracked_count: 0,
        mcs: 0,
        ensemble_displacement_m: None,
        ensemble_squared_displacement_m2: None,
        mean_displacement_m: None,
        mean_squared_displacement_m2: None,
        diffusion_axis_m2_s: None,
        tracer_diffusion_m2_s: None,
        field_mobility_m2_vs: None,
        conductivity_s_m: None,
        nernst_einstein_m2_s: None,
        haven_ratio: None,
        migration_rate_hz: None,
    }
}

fn field_mobility(
    mean_r: Option<[f64; 3]>,
    field_direction: [f64; 3],
    field_modulus: f64,
    valid_field: bool,
    valid_time: bool,
    time_s: f64,
) -> Option<f64> {
    if !valid_field || !valid_time {
        return None;
    }
    let mean_r = mean_r?;
    let dot = mean_r[0] * field_direction[0]
        + mean_r[1] * field_direction[1]
        + mean_r[2] * field_direction[2];
    let denominator = field_modulus * time_s;
    if !denominator.is_finite() || denominator <= 0.0 {
        return None;
    }
    finite(dot / denominator)
}

fn conductivity(mobility: Option<f64>, charge: f64, density: Option<f64>) -> Option<f64> {
    let mobility = mobility?;
    let density = density?;
    if !charge.is_finite() || !density.is_finite() {
        return None;
    }
    finite(mobility * charge * density * ELEMENTARY_CHARGE_C)
}

fn nernst_einstein(
    conductivity: Option<f64>,
    charge: f64,
    density: Option<f64>,
    kt_joules: f64,
    valid_temperature: bool,
) -> Option<f64> {
    let conductivity = conductivity?;
    let density = density?;
    if !valid_temperature || !kt_joules.is_finite() || kt_joules <= 0.0 {
        return None;
    }
    if !charge.is_finite() || charge == 0.0 || !density.is_finite() || density <= 0.0 {
        return None;
    }
    let z_e = charge * ELEMENTARY_CHARGE_C;
    let denominator = density * z_e * z_e;
    if !denominator.is_finite() || denominator <= 0.0 {
        return None;
    }
    finite(conductivity * kt_joules / denominator)
}

fn haven_ratio(tracer: Option<f64>, nernst_einstein: Option<f64>) -> Option<f64> {
    let tracer = tracer?;
    let nernst_einstein = nernst_einstein?;
    if !tracer.is_finite() || !nernst_einstein.is_finite() || nernst_einstein == 0.0 {
        return None;
    }
    finite(tracer / nernst_einstein)
}

fn finite(value: f64) -> Option<f64> {
    value.is_finite().then_some(value)
}

fn finite_vec3(value: [f64; 3]) -> Option<[f64; 3]> {
    value
        .iter()
        .all(|component| component.is_finite())
        .then_some(value)
}

fn fractional_to_cartesian_m(
    fractional: [f64; 3],
    cell_vectors: &[[f64; 3]; 3],
) -> Option<[f64; 3]> {
    if !fractional.iter().all(|component| component.is_finite())
        || !cell_vectors
            .iter()
            .all(|vector| vector.iter().all(|component| component.is_finite()))
    {
        return None;
    }
    let mut cartesian = [0.0_f64; 3];
    for (axis, component) in cartesian.iter_mut().enumerate() {
        *component = (fractional[0] * cell_vectors[0][axis]
            + fractional[1] * cell_vectors[1][axis]
            + fractional[2] * cell_vectors[2][axis])
            * ANGSTROM_TO_M;
        if !component.is_finite() {
            return None;
        }
    }
    Some(cartesian)
}

#[cfg(test)]
mod tests {
    use super::{finite, haven_ratio};

    #[test]
    fn haven_ratio_rejects_a_zero_or_non_finite_denominator() {
        assert_eq!(haven_ratio(Some(1.0), Some(0.0)), None);
        assert_eq!(haven_ratio(Some(1.0), None), None);
        assert_eq!(haven_ratio(None, Some(1.0)), None);
        assert_eq!(haven_ratio(Some(2.0), Some(4.0)), Some(0.5));
        assert_eq!(haven_ratio(Some(f64::NAN), Some(1.0)), None);
        assert_eq!(finite(f64::INFINITY), None);
    }
}
