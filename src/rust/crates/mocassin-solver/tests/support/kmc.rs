// SPDX-License-Identifier: MIT

//! Real-fixture builders and recording doubles for the Step 16 slice-1 KMC tests.

use std::sync::Arc;

use mocassin_rng::Rng;
use mocassin_solver::context::K_B_EV;
use mocassin_solver::kmc::{CycleTrace, TraceSink};
use mocassin_types::{JobPackage, ParticleId, SimulationKind, SolverJobFlags, StateCode};

use super::energy::{clear_energies, site_only_job, state_code};

/// Returns the thermal energy of a job in electronvolts.
#[must_use]
pub fn kt_ev(job: &JobPackage) -> f64 {
    K_B_EV * job.settings.temperature_k
}

/// Normalizes a fixture into a minimal single-direction KMC test job.
pub fn minimal_job(particles: &[u8]) -> JobPackage {
    let mut job = site_only_job(particles);
    job.settings.flags = SolverJobFlags::KMC_SIMULATION;
    job.settings.max_attempt_frequency_hz = Some(1e13);
    job.settings.normalization_energy_ev = None;
    job.settings.pre_run_mcsp = 0;
    job.settings.target_mcsp = 100;
    job.settings.write_out_count = 0;
    job.settings.time_limit_s = None;
    job.settings.min_success_rate = None;
    job.optimizers.clear();
    job
}

/// Restricts the KMC selection space to the given `(position, particle, direction)` keys.
pub fn force_directions(job: &mut JobPackage, keys: &[(u32, u8, u32)]) {
    let particles = job.model.counts.particle_count as usize;
    let positions = job.model.counts.position_count as usize;
    let mut counts = vec![0_u32; positions * particles];
    let mut directions = vec![0_u32; positions * particles];
    for &(position, particle, direction) in keys {
        let key = position as usize * particles + particle as usize;
        counts[key] = 1;
        directions[key] = direction;
    }
    let mut offsets = vec![0_u32; counts.len() + 1];
    for (index, count) in counts.iter().copied().enumerate() {
        offsets[index + 1] = offsets[index] + count;
    }
    let mapping = (0..counts.len())
        .filter(|key| counts[*key] == 1)
        .map(|key| directions[key])
        .collect();
    let model = Arc::make_mut(&mut job.model);
    model.transitions.jump_count = counts;
    model.transitions.jump_offsets = offsets;
    model.transitions.jump_mapping = mapping;
}

/// Restricts the selection space to one direction at one `(position, particle)`.
pub fn force_direction(job: &mut JobPackage, direction: u32, position: u32, particle: u8) {
    force_directions(job, &[(position, particle, direction)]);
}

/// Builds a KMC job from the real-writer centered fixture geometry and masks.
///
/// The checked-in job is MMC; this clones the model and flips the job, simulation, and collection kind to KMC,
/// clears the applied energies, and places particle 2 at the P0 start so the first forward rule matches.
pub fn centered_kmc_job() -> JobPackage {
    let mut job = super::centered();
    job.kind = SimulationKind::Kmc;
    job.settings.flags = SolverJobFlags::KMC_SIMULATION;
    job.settings.target_mcsp = 100;
    job.settings.pre_run_mcsp = 0;
    job.settings.write_out_count = 0;
    job.settings.max_attempt_frequency_hz = Some(1e13);
    job.settings.normalization_energy_ev = None;
    job.settings.electric_field_vm = 0.0;
    job.optimizers.clear();

    let simulation_index = job.settings.simulation_index as usize;
    let model = Arc::make_mut(&mut job.model);
    if let Some(simulation) = model.simulations.get_mut(simulation_index) {
        simulation.kind = SimulationKind::Kmc;
    }
    for collection in &mut model.transitions.collections {
        collection.kind = SimulationKind::Kmc;
    }
    clear_energies(model);
    job.lattice.particles[0] = ParticleId::new(2);
    job
}

/// Sets a rule's three six-bit state codes.
pub fn set_rule_state(job: &mut JobPackage, rule: usize, s0: &[u8], s1: &[u8], s2: &[u8]) {
    let model = Arc::make_mut(&mut job.model);
    model.transitions.rules[rule].state0 = state_code(s0);
    model.transitions.rules[rule].state1 = state_code(s1);
    model.transitions.rules[rule].state2 = state_code(s2);
}

/// Sets one rule's `state0` only.
pub fn set_rule_state0(job: &mut JobPackage, rule: usize, s0: &[u8]) {
    let model = Arc::make_mut(&mut job.model);
    model.transitions.rules[rule].state0 = state_code(s0);
}

/// Sets one rule's `state1` only.
pub fn set_rule_state1(job: &mut JobPackage, rule: usize, s1: &[u8]) {
    let model = Arc::make_mut(&mut job.model);
    model.transitions.rules[rule].state1 = state_code(s1);
}

/// Sets one rule's applied frequency.
pub fn set_rule_frequency(job: &mut JobPackage, rule: usize, frequency_hz: f64) {
    Arc::make_mut(&mut job.model).transitions.rules[rule].frequency_hz = frequency_hz;
}

/// Sets the job's attempt-frequency cap.
pub fn set_cap(job: &mut JobPackage, cap: f64) {
    job.settings.max_attempt_frequency_hz = Some(cap);
}

/// Replaces the composed job flags.
pub fn set_flags(job: &mut JobPackage, flags: SolverJobFlags) {
    job.settings.flags = flags;
}

/// Sets the seed.
pub fn set_seed(job: &mut JobPackage, seed: [u8; 32]) {
    job.seed = seed;
}

/// Sets the raw S1 site+pair contribution in kT at the populated rule's midpoint node.
pub fn set_raw_s1_kt(job: &mut JobPackage, value_kt: f64) {
    set_site_kt(job, 1, 1, value_kt);
}

/// Sets the `S2 - S0` conformation term in kT for the populated three-site rule.
///
/// The three-site rule's S0 is `[2, 0, 1]` and S2 is `[1, 0, 2]`, so the difference is the P0 `1` site minus
/// the P0 `2` site.
pub fn set_conf_kt(job: &mut JobPackage, value_kt: f64) {
    set_site_kt(job, 0, 1, value_kt);
    set_site_kt(job, 0, 2, 0.0);
}

/// Sets one site background in kT.
pub fn set_site_kt(job: &mut JobPackage, position: usize, particle: usize, value_kt: f64) {
    let particles = job.model.counts.particle_count as usize;
    let kt = kt_ev(job);
    Arc::make_mut(&mut job.model).energy.defect_background[position * particles + particle] =
        value_kt * kt;
}

/// Returns the total charge of the live lattice.
#[must_use]
pub fn total_charge(ctx: &mocassin_solver::context::SimulationContext) -> f64 {
    let charges = &ctx.job.model.particle.charges;
    ctx.lattice
        .particles()
        .iter()
        .map(|particle| charges[particle.get() as usize])
        .sum()
}

/// Returns the count of every compiled particle in the live lattice.
#[must_use]
pub fn particle_counts(ctx: &mocassin_solver::context::SimulationContext) -> Vec<usize> {
    let mut counts = vec![0_usize; ctx.job.model.particle.charges.len()];
    for particle in ctx.lattice.particles() {
        counts[particle.get() as usize] += 1;
    }
    counts
}

/// Returns `true` when every pool member matches the live lattice.
#[must_use]
pub fn all_members_match_lattice(ctx: &mocassin_solver::context::SimulationContext) -> bool {
    ctx.pools.as_slice().iter().all(|pool| {
        pool.members
            .iter()
            .all(|member| ctx.lattice.particle(member.env) == member.particle)
    })
}

/// A recording trace sink.
#[derive(Default)]
pub struct RecordingTrace {
    /// The recorded cycles in call order.
    pub entries: Vec<CycleTrace>,
}

impl TraceSink for RecordingTrace {
    fn record(&mut self, trace: &CycleTrace) {
        self.entries.push(trace.clone());
    }
}

/// Returns the first acceptance draw after a one-slot selection for a seed.
#[must_use]
pub fn acceptance_draw(seed: [u8; 32]) -> f64 {
    let mut rng = Rng::from_seed(seed);
    let _ = rng.next_bounded(1);
    rng.next_f64()
}

/// Finds a seed whose first one-slot selection draw is zero.
#[must_use]
pub fn seed_with_first_bounded_zero() -> [u8; 32] {
    for value in 0_u32..1_000_000 {
        let mut seed = [0_u8; 32];
        seed[..4].copy_from_slice(&value.to_le_bytes());
        let mut rng = Rng::from_seed(seed);
        if rng.next_bounded(2) == 0 {
            return seed;
        }
    }
    panic!("no seed with a zero first bounded draw");
}

/// Finds a seed whose acceptance draw lies strictly between two probabilities.
#[must_use]
pub fn seed_with_draw_between(low: f64, high: f64) -> [u8; 32] {
    let (low, high) = if low <= high {
        (low, high)
    } else {
        (high, low)
    };
    for value in 0_u32..4_000_000 {
        let mut seed = [0_u8; 32];
        seed[..4].copy_from_slice(&value.to_le_bytes());
        let draw = acceptance_draw(seed);
        if draw > low && draw < high {
            return seed;
        }
    }
    panic!("no seed with an acceptance draw between {low} and {high}");
}

/// Builds a state code from particles (re-exported for tests that mutate rules directly).
#[must_use]
pub fn packed_state(nodes: &[u8]) -> StateCode {
    state_code(nodes)
}

/// A particle id from a raw index.
#[must_use]
pub fn particle(value: u8) -> ParticleId {
    ParticleId::new(value)
}
