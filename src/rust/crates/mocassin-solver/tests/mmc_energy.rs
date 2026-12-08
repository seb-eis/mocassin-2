// SPDX-License-Identifier: MIT

//! Step 17A MMC physics evidence: detailed balance, Boltzmann/degeneracy, ground state, and energy conservation.

mod support;

use mocassin_solver::context::{EnvId, ParticleId};
use mocassin_solver::energy::EnergyEngine;
use mocassin_solver::mmc::{MmcCycleOutcome, MmcEngine, MmcOptions};

use support::energy::multi_cell;
use support::initialize;
use support::mmc::{
    mmc_one_cell, set_site_energy, three_site, two_site_one_orientation, with_zero_background,
};
use support::populated_mmc;

fn new_engine(ctx: &mut mocassin_solver::context::SimulationContext) -> MmcEngine<'_> {
    MmcEngine::new(ctx, MmcOptions::default()).expect("the MMC engine constructs")
}

#[test]
fn mmc_detailed_balance_two_state() {
    for gap in [0.0, 0.01, 0.05, 0.1, 0.25] {
        let mut job = with_zero_background(mmc_one_cell(&[1, 0, 2]));
        set_site_energy(&mut job, 2, 1, gap);
        let mut ctx = initialize(job);
        let energies = EnergyEngine::new(&mut ctx)
            .exchange_energies(
                EnvId::new(0),
                EnvId::new(2),
                ParticleId::new(2),
                ParticleId::new(1),
            )
            .expect("the exchange evaluates");
        let e0 = energies.s0;
        let e1 = energies.s2;
        let p01 = if e1 > e0 { (-(e1 - e0)).exp() } else { 1.0 };
        let p10 = if e0 > e1 { (-(e0 - e1)).exp() } else { 1.0 };
        let pi0 = (-e0).exp();
        let pi1 = (-e1).exp();
        // The real two-site subsystem has one direction per endpoint in both states (total selection q = 1).
        assert!(
            (pi0 * p01 - pi1 * p10).abs() < 1e-12,
            "detailed balance failed at gap {gap}"
        );
    }
}

#[test]
fn mmc_asymmetric_proposal_ratio_uses_the_effective_total() {
    let mut ctx = initialize(two_site_one_orientation([1, 2], 1000.0, 7));
    let mut engine = new_engine(&mut ctx);
    let mut high = 0_u64;
    let cycles = 20_000_u64;
    for _ in 0..cycles {
        let _ = engine.run_cycle().expect("the cycle runs");
        if engine.context().lattice.particle(EnvId::new(0)) == ParticleId::new(2) {
            high += 1;
        }
    }
    let low = cycles - high;
    let measured = high as f64 / low as f64;
    // One unblocked direction old->new and two unblocked directions new->old: q ratio 1/2.
    assert!(
        (measured - 0.5).abs() < 0.1,
        "measured {measured}, expected 0.5"
    );
}

#[test]
fn mmc_boltzmann_ratio_two_state() {
    let mut job = mmc_one_cell(&[1, 0, 2]);
    job.settings.temperature_k = 3000.0;
    let mut ctx = initialize(job);
    let energies = EnergyEngine::new(&mut ctx)
        .exchange_energies(
            EnvId::new(0),
            EnvId::new(2),
            ParticleId::new(2),
            ParticleId::new(1),
        )
        .expect("the exchange evaluates");
    let gap = energies.s2 - energies.s0;
    let expected = (-gap).exp();
    let mut engine = new_engine(&mut ctx);
    let mut high = 0_u64;
    let cycles = 20_000_u64;
    for _ in 0..cycles {
        let _ = engine.run_cycle().expect("the cycle runs");
        if engine.context().lattice.particle(EnvId::new(0)) == ParticleId::new(2) {
            high += 1;
        }
    }
    let low = cycles - high;
    let measured = high as f64 / low as f64;
    assert!(
        (measured - expected).abs() <= 0.1 * expected + 0.005,
        "measured {measured}, expected {expected}"
    );
}

#[test]
fn mmc_degeneracy_macrostate_ratio() {
    let mut ctx = initialize(three_site(false, 0.0, [1, 2, 2], 1000.0, 11));
    let mut engine = new_engine(&mut ctx);
    let mut at_zero = 0_u64;
    let cycles = 20_000_u64;
    for _ in 0..cycles {
        let _ = engine.run_cycle().expect("the cycle runs");
        if engine.context().lattice.particle(EnvId::new(0)) == ParticleId::new(1) {
            at_zero += 1;
        }
    }
    let elsewhere = cycles - at_zero;
    let ratio = elsewhere as f64 / at_zero as f64;
    // One configuration has A at site 0; two equivalent configurations have A elsewhere.
    assert!(
        (ratio - 2.0).abs() < 0.2,
        "measured macrostate ratio {ratio}, expected 2"
    );
}

#[test]
fn mmc_low_temperature_ground_state() {
    let mut ctx = initialize(three_site(true, 0.1, [1, 2, 2], 300.0, 13));
    let mut engine = new_engine(&mut ctx);
    for _ in 0..20_000 {
        let _ = engine.run_cycle().expect("the cycle runs");
    }
    let particles: Vec<u8> = engine
        .context()
        .lattice
        .particles()
        .iter()
        .map(|particle| particle.get())
        .collect();
    assert_eq!(particles, vec![2, 1, 2], "the B-A-B ground state");
    let expected = -0.2_f64;
    let actual = engine.context().lattice_energy_ev;
    assert!(
        (actual - expected).abs() <= 1e-9,
        "ground-state energy {actual}, expected {expected}"
    );
}

#[test]
fn mmc_energy_conservation_incremental_equals_full() {
    let job = multi_cell(populated_mmc(), &[&[2, 0, 1], &[1, 0, 2]]);
    let mut ctx = initialize(job);
    let mut engine = new_engine(&mut ctx);
    for _ in 0..200 {
        let outcome = engine.run_cycle().expect("the cycle runs");
        if outcome.kind == MmcCycleOutcome::Accepted {
            let full = engine.context().recompute_lattice_energy_kt() * engine.context().kt_ev();
            let stored = engine.context().lattice_energy_ev;
            assert!(
                (stored - full).abs() <= 1e-9 * (1.0 + full.abs()),
                "incremental {stored} != full {full}"
            );
        }
    }
}

fn run_real_ceria(job: mocassin_types::JobPackage) -> (f64, f64, f64) {
    let mut ctx = initialize(job);
    let mut engine = new_engine(&mut ctx);
    let cycles = 5_000_u64;
    let mut accepted = 0_u64;
    let mut high = 0_u64;
    let mut energy_sum = 0.0_f64;
    for _ in 0..cycles {
        let outcome = engine.run_cycle().expect("the cycle runs");
        if outcome.kind == MmcCycleOutcome::Accepted {
            accepted += 1;
        }
        if engine.context().lattice.particle(EnvId::new(0)) == ParticleId::new(2) {
            high += 1;
        }
        energy_sum += engine.context().lattice_energy_ev;
    }
    (
        accepted as f64 / cycles as f64,
        high as f64 / cycles as f64,
        energy_sum / cycles as f64,
    )
}

#[test]
fn mmc_real_ceria_acceptance_energy_distribution() {
    let mut cold = mmc_one_cell(&[2, 0, 1]);
    cold.settings.temperature_k = 1200.0;
    let mut hot = cold.clone();
    hot.settings.temperature_k = 3000.0;
    let (cold_acceptance, cold_high, cold_energy) = run_real_ceria(cold);
    let (hot_acceptance, hot_high, hot_energy) = run_real_ceria(hot);

    assert!(cold_acceptance > 0.0 && cold_acceptance < 1.0);
    assert!(hot_acceptance > 0.0 && hot_acceptance < 1.0);
    assert!(
        hot_high > cold_high,
        "hot high-state fraction {hot_high} must exceed cold {cold_high}"
    );
    assert!(
        hot_energy > cold_energy,
        "hot mean energy {hot_energy} must exceed cold {cold_energy}"
    );
    assert!(cold_energy.is_finite() && hot_energy.is_finite());
}
