// SPDX-License-Identifier: MIT

//! Spec-18 18C derived-statistics acceptance tests.

mod support;

use std::sync::Arc;

use mocassin_solver::kmc::StatisticsCollector;
use mocassin_solver::statistics::{
    BOLTZMANN_J_PER_K, DerivedStatistics, ELEMENTARY_CHARGE_C, EnsembleStatistics,
    derive_statistics,
};
use support::initialize;
use support::statistics::{StatisticsFixture, counters, derive, job};

fn approx(actual: f64, expected: f64) {
    let tolerance = 1e-12 * (1.0 + expected.abs());
    assert!(
        (actual - expected).abs() <= tolerance,
        "expected {expected}, got {actual}"
    );
}

fn assert_ensemble_finite(ensemble: &EnsembleStatistics) {
    for value in [
        ensemble.tracer_diffusion_m2_s,
        ensemble.field_mobility_m2_vs,
        ensemble.conductivity_s_m,
        ensemble.nernst_einstein_m2_s,
        ensemble.haven_ratio,
        ensemble.migration_rate_hz,
    ]
    .into_iter()
    .flatten()
    {
        assert!(value.is_finite(), "non-finite value {value}");
    }
    for vector in [
        ensemble.ensemble_displacement_m,
        ensemble.ensemble_squared_displacement_m2,
        ensemble.mean_displacement_m,
        ensemble.mean_squared_displacement_m2,
        ensemble.diffusion_axis_m2_s,
    ]
    .into_iter()
    .flatten()
    {
        assert!(
            vector.iter().all(|value| value.is_finite()),
            "non-finite vector {vector:?}"
        );
    }
}

fn assert_derived_finite(derived: &DerivedStatistics) {
    assert_ensemble_finite(&derived.total);
    for species in &derived.species {
        assert_ensemble_finite(&species.ensemble);
        if let Some(density) = species.density_m3 {
            assert!(density.is_finite());
        }
    }
}

#[test]
fn analytic_1d_random_walk_msd_and_diffusion() {
    let fixture = StatisticsFixture {
        job: job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]),
        time_s: 2.0,
        counters: counters(&[0, 0, 1]),
        mobile: vec![[1.0, 0.0, 0.0]],
        global: None,
        static_: None,
        mobile_positions: None,
    };
    let derived = derive(fixture);
    let species = &derived.species[2];
    assert_eq!(species.ensemble.tracked_count, 1);
    assert_eq!(species.ensemble.mcs, 1);
    approx(species.ensemble.ensemble_displacement_m.unwrap()[0], 1e-10);
    approx(species.ensemble.ensemble_displacement_m.unwrap()[1], 0.0);
    approx(species.ensemble.ensemble_displacement_m.unwrap()[2], 0.0);
    approx(
        species.ensemble.ensemble_squared_displacement_m2.unwrap()[0],
        1e-20,
    );
    approx(
        species.ensemble.ensemble_squared_displacement_m2.unwrap()[1],
        0.0,
    );
    approx(
        species.ensemble.ensemble_squared_displacement_m2.unwrap()[2],
        0.0,
    );
    approx(
        species.ensemble.mean_squared_displacement_m2.unwrap()[0],
        1e-20,
    );
    approx(species.ensemble.diffusion_axis_m2_s.unwrap()[0], 2.5e-21);
    approx(species.ensemble.diffusion_axis_m2_s.unwrap()[1], 0.0);
    approx(species.ensemble.diffusion_axis_m2_s.unwrap()[2], 0.0);
    approx(
        species.ensemble.tracer_diffusion_m2_s.unwrap(),
        1e-20 / 12.0,
    );
    approx(species.ensemble.migration_rate_hz.unwrap(), 0.5);
    assert_derived_finite(&derived);
}

#[test]
fn analytic_3d_random_walk_msd_and_diffusion() {
    let fixture = StatisticsFixture {
        job: job([2, 0, 2], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]),
        time_s: 1.0,
        counters: counters(&[0, 0, 2]),
        mobile: vec![[1.0, 0.0, 0.0], [0.0, 2.0, 1.0]],
        global: None,
        static_: None,
        mobile_positions: None,
    };
    let derived = derive(fixture);
    let species = &derived.species[2];
    assert_eq!(species.ensemble.tracked_count, 2);
    let displacement = species.ensemble.ensemble_displacement_m.unwrap();
    approx(displacement[0], 1e-10);
    approx(displacement[1], 2e-10);
    approx(displacement[2], 1e-10);
    let r2 = species.ensemble.ensemble_squared_displacement_m2.unwrap();
    approx(r2[0], 1e-20);
    approx(r2[1], 4e-20);
    approx(r2[2], 1e-20);
    let mean_r2 = species.ensemble.mean_squared_displacement_m2.unwrap();
    approx(mean_r2[0], 5e-21);
    approx(mean_r2[1], 2e-20);
    approx(mean_r2[2], 5e-21);
    let diffusion = species.ensemble.diffusion_axis_m2_s.unwrap();
    approx(diffusion[0], 2.5e-21);
    approx(diffusion[1], 1e-20);
    approx(diffusion[2], 2.5e-21);
    approx(species.ensemble.tracer_diffusion_m2_s.unwrap(), 3e-20 / 6.0);
    assert_derived_finite(&derived);
}

#[test]
fn conductivity_matches_nernst_einstein_identity() {
    let fixture = StatisticsFixture {
        job: job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]),
        time_s: 2.0,
        counters: counters(&[0, 0, 1]),
        mobile: vec![[1.0, 0.0, 0.0]],
        global: None,
        static_: None,
        mobile_positions: None,
    };
    let derived = derive(fixture);
    let species = &derived.species[2];
    let mobility = 1e-10 / (1e7 * 2.0);
    approx(species.ensemble.field_mobility_m2_vs.unwrap(), mobility);
    approx(
        species.ensemble.conductivity_s_m.unwrap(),
        mobility * 2.0 * 1e30 * ELEMENTARY_CHARGE_C,
    );
    let expected_d_sigma = species.ensemble.conductivity_s_m.unwrap() * BOLTZMANN_J_PER_K * 800.0
        / (1e30 * (2.0 * ELEMENTARY_CHARGE_C).powi(2));
    approx(
        species.ensemble.nernst_einstein_m2_s.unwrap(),
        expected_d_sigma,
    );
    approx(
        species.ensemble.nernst_einstein_m2_s.unwrap(),
        mobility * BOLTZMANN_J_PER_K * 800.0 / (2.0 * ELEMENTARY_CHARGE_C),
    );
    approx(
        species.ensemble.haven_ratio.unwrap(),
        species.ensemble.tracer_diffusion_m2_s.unwrap() / expected_d_sigma,
    );
    assert_derived_finite(&derived);
}

#[test]
fn per_species_and_total_conductivity_and_haven_match_hand_calculation() {
    let fixture = StatisticsFixture {
        job: job(
            [2, 0, 1, 2, 0, 3],
            [2, 1, 1],
            [0.0, -2.0, 2.0, 0.0],
            [false; 4],
        ),
        time_s: 2.0,
        counters: counters(&[0, 2, 4, 1]),
        // ids 0,1,2,3 map to environments 0(species 2), 2(species 1), 3(species 2), 5(species 3).
        mobile: vec![
            [1.0, 0.0, 0.0],
            [1.0, 0.0, 0.0],
            [2.0, 0.0, 0.0],
            [0.0, 0.0, 1.0],
        ],
        global: None,
        static_: None,
        mobile_positions: None,
    };
    let derived = derive(fixture);
    assert!(derived.volume_m3.is_some());
    approx(derived.volume_m3.unwrap(), 2e-30);

    let species_2 = &derived.species[2];
    assert_eq!(species_2.ensemble.tracked_count, 2);
    assert_eq!(species_2.ensemble.mcs, 4);
    approx(species_2.density_m3.unwrap(), 1e30);
    approx(
        species_2.ensemble.ensemble_displacement_m.unwrap()[0],
        3e-10,
    );
    let species_2_d = species_2.ensemble.diffusion_axis_m2_s.unwrap();
    approx(species_2_d[0], 2.5e-20 / (2.0 * 2.0));
    approx(
        species_2.ensemble.tracer_diffusion_m2_s.unwrap(),
        2.5e-20 / (6.0 * 2.0),
    );
    approx(
        species_2.ensemble.field_mobility_m2_vs.unwrap(),
        1.5e-10 / (1e7 * 2.0),
    );

    let species_1 = &derived.species[1];
    assert_eq!(species_1.ensemble.tracked_count, 1);
    assert_eq!(species_1.ensemble.mcs, 2);
    approx(species_1.density_m3.unwrap(), 5e29);
    approx(
        species_1.ensemble.ensemble_displacement_m.unwrap()[0],
        1e-10,
    );
    approx(
        species_1.ensemble.tracer_diffusion_m2_s.unwrap(),
        1e-20 / (6.0 * 2.0),
    );
    approx(
        species_1.ensemble.field_mobility_m2_vs.unwrap(),
        1e-10 / (1e7 * 2.0),
    );

    let sigma_2 = species_2.ensemble.conductivity_s_m.unwrap();
    let sigma_1 = species_1.ensemble.conductivity_s_m.unwrap();
    let expected_sigma_2 = (1.5e-10 / (1e7 * 2.0)) * 2.0 * 1e30 * ELEMENTARY_CHARGE_C;
    let expected_sigma_1 = (1e-10 / (1e7 * 2.0)) * (-2.0) * 5e29 * ELEMENTARY_CHARGE_C;
    approx(sigma_2, expected_sigma_2);
    approx(sigma_1, expected_sigma_1);
    let sigma_total = derived.total.conductivity_s_m.unwrap();
    approx(sigma_total, expected_sigma_2 + expected_sigma_1);
    // 1.5e13 e + (-5e12 e) = 1e13 e S/m: the total is positive and does not cancel.
    approx(sigma_total, 1e13 * ELEMENTARY_CHARGE_C);
    assert_eq!(derived.total.tracked_count, 3);

    let neutral = &derived.species[3];
    assert_eq!(neutral.ensemble.tracked_count, 1);
    approx(
        neutral.ensemble.tracer_diffusion_m2_s.unwrap(),
        1e-20 / 12.0,
    );
    approx(neutral.ensemble.migration_rate_hz.unwrap(), 0.5);
    assert_eq!(neutral.ensemble.field_mobility_m2_vs, None);
    assert_eq!(neutral.ensemble.conductivity_s_m, None);
    assert_eq!(neutral.ensemble.nernst_einstein_m2_s, None);
    assert_eq!(neutral.ensemble.haven_ratio, None);

    // Total diffusion uses only the two charge-carrying species and their tracked counts.
    approx(derived.total.ensemble_displacement_m.unwrap()[0], 4e-10);
    approx(
        derived.total.ensemble_squared_displacement_m2.unwrap()[0],
        6e-20,
    );
    let mean_r2_total = 6e-20 / 3.0;
    approx(
        derived.total.mean_squared_displacement_m2.unwrap()[0],
        mean_r2_total,
    );
    approx(
        derived.total.tracer_diffusion_m2_s.unwrap(),
        mean_r2_total / 12.0,
    );
    approx(
        derived.total.field_mobility_m2_vs.unwrap(),
        4e-10 / 3.0 / (1e7 * 2.0),
    );
    approx(derived.total.migration_rate_hz.unwrap(), 6.0 / (2.0 * 3.0));

    // The carrier-only denominator sums both charged species and excludes the neutral species 3.
    let density_2 = species_2.density_m3.unwrap();
    let density_1 = species_1.density_m3.unwrap();
    let charge_2 = 2.0 * ELEMENTARY_CHARGE_C;
    let charge_1 = -2.0 * ELEMENTARY_CHARGE_C;
    let expected_denominator = density_2 * charge_2 * charge_2 + density_1 * charge_1 * charge_1;
    approx(expected_denominator, 6e30 * ELEMENTARY_CHARGE_C.powi(2));
    let expected_d_sigma_total = sigma_total * BOLTZMANN_J_PER_K * 800.0 / expected_denominator;
    approx(
        derived
            .total
            .nernst_einstein_m2_s
            .expect("carrier-total Nernst-Einstein is defined"),
        expected_d_sigma_total,
    );
    approx(
        derived.total.nernst_einstein_m2_s.unwrap(),
        (1e13 * ELEMENTARY_CHARGE_C * BOLTZMANN_J_PER_K * 800.0)
            / (6e30 * ELEMENTARY_CHARGE_C * ELEMENTARY_CHARGE_C),
    );
    let expected_haven_total =
        derived.total.tracer_diffusion_m2_s.unwrap() / expected_d_sigma_total;
    approx(
        derived
            .total
            .haven_ratio
            .expect("carrier-total Haven is defined"),
        expected_haven_total,
    );
    assert_derived_finite(&derived);
}

#[test]
fn tracked_ensemble_count_is_not_total_particle_count() {
    let fixture = StatisticsFixture {
        job: job(
            [2, 0, 1, 2, 0, 0],
            [2, 1, 1],
            [0.0, -2.0, 2.0, 0.0],
            [false; 4],
        ),
        time_s: 1.0,
        counters: counters(&[0, 1, 2]),
        mobile: vec![[1.0, 0.0, 0.0], [2.0, 0.0, 0.0], [3.0, 0.0, 0.0]],
        global: None,
        static_: None,
        mobile_positions: None,
    };
    let derived = derive(fixture);
    assert_eq!(derived.species[2].ensemble.tracked_count, 2);
    assert_eq!(derived.species[1].ensemble.tracked_count, 1);
    assert_eq!(derived.species[3].ensemble.tracked_count, 0);
    assert_eq!(derived.species[3].density_m3, Some(0.0));
    approx(derived.species[2].density_m3.unwrap(), 2.0 / 2e-30);
    assert_eq!(derived.species[3].ensemble.tracer_diffusion_m2_s, None);
    assert_eq!(derived.total.tracked_count, 3);
    assert_derived_finite(&derived);
}

#[test]
fn origin_msd_uses_origin_cumulative_mobile_displacements() {
    let job_value = job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]);
    let base = initialize(job_value.clone());
    let global_count = base.trackers.global_tracker_count as usize;
    let static_count = base.trackers.static_tracker_count as usize;
    let make = |global: Option<Vec<[f64; 3]>>, static_: Option<Vec<[f64; 3]>>| {
        derive(StatisticsFixture {
            job: job_value.clone(),
            time_s: 4.0,
            counters: counters(&[0, 0, 3]),
            mobile: vec![[2.0, 0.0, 0.0]],
            global,
            static_,
            mobile_positions: None,
        })
    };
    let first = make(None, None);
    let disturbed = make(
        Some(vec![[99.0, 0.0, 0.0]; global_count]),
        Some(vec![[-99.0, 0.0, 0.0]; static_count]),
    );
    assert_eq!(first.species[2].ensemble, disturbed.species[2].ensemble);
    // Origin-based displacement of the single particle is 2 Å = 2e-10 m.
    approx(
        first.species[2].ensemble.ensemble_displacement_m.unwrap()[0],
        2e-10,
    );
    approx(
        first.species[2]
            .ensemble
            .ensemble_squared_displacement_m2
            .unwrap()[0],
        4e-20,
    );
    approx(
        first.species[2]
            .ensemble
            .mean_squared_displacement_m2
            .unwrap()[0],
        4e-20,
    );
    approx(
        first.species[2].ensemble.diffusion_axis_m2_s.unwrap()[0],
        4e-20 / 8.0,
    );
    approx(
        first.species[2].ensemble.tracer_diffusion_m2_s.unwrap(),
        4e-20 / 24.0,
    );
}

#[test]
fn neutral_and_vacancy_species_have_na_transport_but_tracer_values() {
    let fixture = StatisticsFixture {
        job: job(
            [2, 0, 1, 3, 0, 0],
            [2, 1, 1],
            [0.0, -2.0, 2.0, 0.0],
            [false, true, false, false],
        ),
        time_s: 2.0,
        counters: counters(&[0, 1, 4, 2]),
        mobile: vec![[1.0, 0.0, 0.0], [2.0, 0.0, 0.0], [0.0, 3.0, 0.0]],
        global: None,
        static_: None,
        mobile_positions: None,
    };
    let derived = derive(fixture);
    for index in [1, 3] {
        let species = &derived.species[index];
        assert!(species.ensemble.ensemble_displacement_m.is_some());
        assert!(species.ensemble.tracer_diffusion_m2_s.is_some());
        assert!(species.ensemble.migration_rate_hz.is_some());
        assert_eq!(species.ensemble.field_mobility_m2_vs, None);
        assert_eq!(species.ensemble.conductivity_s_m, None);
        assert_eq!(species.ensemble.nernst_einstein_m2_s, None);
        assert_eq!(species.ensemble.haven_ratio, None);
    }
    assert_eq!(derived.total.tracked_count, 1);
    assert!(derived.total.conductivity_s_m.is_some());
    assert_derived_finite(&derived);
}

#[test]
fn zero_time_and_zero_field_return_none_never_nan_or_inf() {
    let zero_time = derive(StatisticsFixture {
        job: job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]),
        time_s: 0.0,
        counters: counters(&[0, 0, 1]),
        mobile: vec![[1.0, 0.0, 0.0]],
        global: None,
        static_: None,
        mobile_positions: None,
    });
    let species = &zero_time.species[2];
    assert!(species.ensemble.ensemble_displacement_m.is_some());
    assert!(species.ensemble.diffusion_axis_m2_s.is_none());
    for value in [
        species.ensemble.tracer_diffusion_m2_s,
        species.ensemble.field_mobility_m2_vs,
        species.ensemble.conductivity_s_m,
        species.ensemble.nernst_einstein_m2_s,
        species.ensemble.haven_ratio,
        species.ensemble.migration_rate_hz,
    ] {
        assert!(value.is_none());
    }
    assert_derived_finite(&zero_time);

    let mut zero_field_job = job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]);
    zero_field_job.settings.electric_field_vm = 0.0;
    let zero_field = derive(StatisticsFixture {
        job: zero_field_job,
        time_s: 2.0,
        counters: counters(&[0, 0, 1]),
        mobile: vec![[1.0, 0.0, 0.0]],
        global: None,
        static_: None,
        mobile_positions: None,
    });
    let species = &zero_field.species[2];
    assert!(species.ensemble.tracer_diffusion_m2_s.is_some());
    assert!(species.ensemble.migration_rate_hz.is_some());
    assert_eq!(species.ensemble.field_mobility_m2_vs, None);
    assert_eq!(species.ensemble.conductivity_s_m, None);
    assert_eq!(species.ensemble.nernst_einstein_m2_s, None);
    assert_eq!(species.ensemble.haven_ratio, None);
    assert_derived_finite(&zero_field);
}

#[test]
fn zero_tracked_count_and_zero_charge_denominator_are_na() {
    let fixture = StatisticsFixture {
        job: job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]),
        time_s: 2.0,
        counters: counters(&[0, 0, 0]),
        // Transverse displacement: field mobility and conductivity are zero and Haven has a zero denominator.
        mobile: vec![[0.0, 1.0, 0.0]],
        global: None,
        static_: None,
        mobile_positions: None,
    };
    let derived = derive(fixture);
    let species = &derived.species[2];
    assert_eq!(species.ensemble.field_mobility_m2_vs, Some(0.0));
    assert_eq!(species.ensemble.conductivity_s_m, Some(0.0));
    assert_eq!(species.ensemble.nernst_einstein_m2_s, Some(0.0));
    assert_eq!(species.ensemble.haven_ratio, None);
    assert!(species.ensemble.tracer_diffusion_m2_s.is_some());
    assert_eq!(derived.species[3].ensemble.tracked_count, 0);
    assert_eq!(derived.species[3].ensemble.tracer_diffusion_m2_s, None);
    assert_derived_finite(&derived);
}

#[test]
fn zero_carrier_system_reports_total_count_zero_and_na_ratios() {
    let fixture = StatisticsFixture {
        job: job(
            [1, 0, 3, 0, 0, 0],
            [2, 1, 1],
            [0.0, -2.0, 2.0, 0.0],
            [false, true, false, false],
        ),
        time_s: 1.0,
        counters: counters(&[0, 1, 0, 2]),
        mobile: vec![[1.0, 0.0, 0.0], [0.0, 1.0, 0.0]],
        global: None,
        static_: None,
        mobile_positions: None,
    };
    let derived = derive(fixture);
    assert_eq!(derived.total.tracked_count, 0);
    assert_eq!(derived.total.mcs, 0);
    assert_eq!(derived.total.ensemble_displacement_m, None);
    assert_eq!(derived.total.ensemble_squared_displacement_m2, None);
    assert_eq!(derived.total.tracer_diffusion_m2_s, None);
    assert_eq!(derived.total.field_mobility_m2_vs, None);
    assert_eq!(derived.total.conductivity_s_m, None);
    assert_eq!(derived.total.nernst_einstein_m2_s, None);
    assert_eq!(derived.total.haven_ratio, None);
    assert_eq!(derived.total.migration_rate_hz, None);
    assert!(derived.species[1].ensemble.tracer_diffusion_m2_s.is_some());
    assert!(derived.species[3].ensemble.tracer_diffusion_m2_s.is_some());
    assert_derived_finite(&derived);
}

#[test]
fn invalid_volume_keeps_field_mobility_but_removes_density_and_conductivity() {
    let mut context = initialize(job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]));
    context.time_s = 1.0;
    let statistics =
        StatisticsCollector::new(&context, false, 5.0, 256 * 1024 * 1024).expect("collector");
    let valid = derive_statistics(&context, &statistics);
    assert!(valid.species[2].density_m3.is_some());
    assert!(valid.species[2].ensemble.field_mobility_m2_vs.is_some());

    let model = Arc::make_mut(&mut context.job.model);
    model.structure.cell_vectors_ang = [[0.0, 0.0, 0.0]; 3];
    let invalid = derive_statistics(&context, &statistics);
    let species = &invalid.species[2];
    assert_eq!(invalid.volume_m3, None);
    assert_eq!(species.density_m3, None);
    assert!(species.ensemble.field_mobility_m2_vs.is_some());
    assert_eq!(species.ensemble.conductivity_s_m, None);
    assert_eq!(species.ensemble.nernst_einstein_m2_s, None);
    assert_eq!(species.ensemble.haven_ratio, None);
    assert!(species.ensemble.tracer_diffusion_m2_s.is_some());
    assert!(species.ensemble.migration_rate_hz.is_some());
    assert_derived_finite(&invalid);
}

#[test]
fn non_positive_temperature_removes_nernst_einstein_and_haven_only() {
    for temperature in [0.0, -10.0] {
        let mut context = initialize(job([2, 0, 0], [1, 1, 1], [0.0, 0.0, 2.0, 0.0], [false; 4]));
        context.time_s = 1.0;
        let statistics =
            StatisticsCollector::new(&context, false, 5.0, 256 * 1024 * 1024).expect("collector");
        let valid = derive_statistics(&context, &statistics);
        assert!(valid.species[2].ensemble.nernst_einstein_m2_s.is_some());

        context.job.settings.temperature_k = temperature;
        let invalid = derive_statistics(&context, &statistics);
        let species = &invalid.species[2];
        assert!(species.ensemble.field_mobility_m2_vs.is_some());
        assert!(species.ensemble.conductivity_s_m.is_some());
        assert_eq!(species.ensemble.nernst_einstein_m2_s, None);
        assert_eq!(species.ensemble.haven_ratio, None);
        assert!(species.ensemble.tracer_diffusion_m2_s.is_some());
        assert!(species.ensemble.migration_rate_hz.is_some());
        assert_derived_finite(&invalid);
    }
}
