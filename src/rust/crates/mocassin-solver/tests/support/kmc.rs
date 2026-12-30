// SPDX-License-Identifier: MIT

//! Real-fixture builders and recording doubles for the Step 16 slice-1 KMC tests.

use std::cell::Cell;
use std::collections::VecDeque;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use mocassin_rng::Rng;
use mocassin_solver::context::{K_B_EV, SimulationContext};
use mocassin_solver::kmc::{
    Clock, CycleTrace, JumpStatistics, KmcGoals, KmcPhase, KmcProgress, KmcSummary, ProgressSink,
    StatePhase, StateSink, StateSinkError, StateSnapshot, StatisticsCollector, TraceSink,
};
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

/// Builds the reversible two-direction KMC fixture with both barriers set to `barrier_kt`.
///
/// The forward direction is `(P0, particle 2, direction 0)`; the reverse direction is `(P2, particle 2,
/// direction 1)`, the populated model's real reverse path. The real rules carry `state1 = 64` (midpoint
/// particle 1), so setting the P1 particle-1 site background to `barrier_kt` and leaving the P0/P2 backgrounds
/// zero gives `b01 = b10 = barrier_kt` and `conf = 0` in both directions. Use `1e-16` for an in-principle
/// all-accepted fixture: `exp(-1e-16)` rounds to exactly `1.0`, so no acceptance draw can reject.
pub fn reversible_pair_job(barrier_kt: f64) -> JobPackage {
    let mut job = minimal_job(&[2, 0, 1]);
    force_directions(&mut job, &[(0, 2, 0), (2, 2, 1)]);
    set_site_kt(&mut job, 1, 1, barrier_kt);
    job
}

/// Enables the KMC pre-run with the given MCSP target.
pub fn enable_prerun(job: &mut JobPackage, pre_run_mcsp: u64) {
    job.settings.flags = job.settings.flags.union(SolverJobFlags::USE_PRERUN);
    job.settings.pre_run_mcsp = pre_run_mcsp;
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

/// Sets the direction field geometry so the selected rule's endpoint charge changes produce `transport`.
pub fn set_rule_transport(job: &mut JobPackage, rule: usize, transport: [f64; 3]) {
    let model = Arc::make_mut(&mut job.model);
    let rule_data = model.transitions.rules[rule].clone();
    let collection = rule_data.collection_id.get() as usize;
    let direction_ids = model.transitions.collections[collection]
        .direction_ids
        .clone();
    let cell = model.structure.cell_vectors_ang;
    let determinant = cell[0][0] * (cell[1][1] * cell[2][2] - cell[1][2] * cell[2][1])
        - cell[0][1] * (cell[1][0] * cell[2][2] - cell[1][2] * cell[2][0])
        + cell[0][2] * (cell[1][0] * cell[2][1] - cell[1][1] * cell[2][0]);
    assert!(determinant.abs() > 1e-12, "cell must be invertible");
    let inverse = [
        [
            (cell[1][1] * cell[2][2] - cell[1][2] * cell[2][1]) / determinant,
            (cell[0][2] * cell[2][1] - cell[0][1] * cell[2][2]) / determinant,
            (cell[0][1] * cell[1][2] - cell[0][2] * cell[1][1]) / determinant,
        ],
        [
            (cell[1][2] * cell[2][0] - cell[1][0] * cell[2][2]) / determinant,
            (cell[0][0] * cell[2][2] - cell[0][2] * cell[2][0]) / determinant,
            (cell[0][2] * cell[1][0] - cell[0][0] * cell[1][2]) / determinant,
        ],
        [
            (cell[1][0] * cell[2][1] - cell[1][1] * cell[2][0]) / determinant,
            (cell[0][1] * cell[2][0] - cell[0][0] * cell[2][1]) / determinant,
            (cell[0][0] * cell[1][1] - cell[0][1] * cell[1][0]) / determinant,
        ],
    ];
    let state0 = rule_data.state0;
    let state2 = rule_data.state2;
    let node_count = model.transitions.directions[direction_ids[0].get() as usize]
        .path
        .len();
    let mut changed_node = None;
    let mut delta_charge = 0.0;
    for node in 0..node_count {
        let start = state0.node(node) as usize;
        let end = state2.node(node) as usize;
        let delta = model.particle.charges[end] - model.particle.charges[start];
        if delta != 0.0 {
            changed_node = Some(node);
            delta_charge = delta;
            break;
        }
    }
    let changed_node = changed_node.expect("rule needs a node with nonzero charge change");
    // Production uses the cell-row convention cartesian[axis] = sum_k fractional[k] * cell[k][axis], so
    // fractional = (cell^-1)^T * transport / delta_charge.
    let fractional = [
        (inverse[0][0] * transport[0]
            + inverse[1][0] * transport[1]
            + inverse[2][0] * transport[2])
            / delta_charge,
        (inverse[0][1] * transport[0]
            + inverse[1][1] * transport[1]
            + inverse[2][1] * transport[2])
            / delta_charge,
        (inverse[0][2] * transport[0]
            + inverse[1][2] * transport[1]
            + inverse[2][2] * transport[2])
            / delta_charge,
    ];
    for direction_id in direction_ids {
        let direction = &mut model.transitions.directions[direction_id.get() as usize];
        if direction.node_displacements.len() != direction.path.len() {
            direction.node_displacements = vec![[0.0; 3]; direction.path.len()];
        }
        direction.node_displacements.fill([0.0; 3]);
        direction.node_displacements[changed_node] = fractional;
    }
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

/// Finds a seed whose first `attempts` draws at acceptance probability `p` contain exactly `accepted` accepts.
///
/// The reversible-pair fixture has one selectable member throughout, so each attempt consumes
/// `next_bounded(1)` for selection and `next_f64()` for the acceptance decision.
#[must_use]
pub fn seed_with_accepts_in_attempts(attempts: u32, accepted: u32, p: f64) -> [u8; 32] {
    for value in 0_u32..4_000_000 {
        let mut seed = [0_u8; 32];
        seed[..4].copy_from_slice(&value.to_le_bytes());
        let mut rng = Rng::from_seed(seed);
        let mut count = 0_u32;
        for _ in 0..attempts {
            let _ = rng.next_bounded(1);
            let draw = rng.next_f64();
            if p >= draw {
                count += 1;
            }
        }
        if count == accepted {
            return seed;
        }
    }
    panic!("no seed with {accepted} accepts in {attempts} attempts at p={p}");
}

/// One recorded state write.
#[derive(Clone, Debug)]
pub struct RecordedWrite {
    pub phase: StatePhase,
    pub reason: &'static str,
    pub is_final: bool,
    pub wall_time_s: f64,
    pub goals: KmcGoals,
    pub mcs: u64,
    pub cycles: u64,
    pub time_s: f64,
    pub k_auto: f64,
    pub k_norm: f64,
    pub raw_max: f64,
    pub histogram_total: u64,
}

impl RecordedWrite {
    fn from_snapshot(snapshot: &StateSnapshot<'_>) -> Self {
        Self {
            phase: snapshot.phase,
            reason: snapshot.abort_reason,
            is_final: snapshot.is_final,
            wall_time_s: snapshot.wall_time_s,
            goals: snapshot.goals,
            mcs: snapshot.context.counters.mcs,
            cycles: snapshot.context.counters.cycles,
            time_s: snapshot.context.time_s(),
            k_auto: snapshot.context.normalization.k_auto,
            k_norm: snapshot.context.normalization.k_norm,
            raw_max: snapshot.context.normalization.raw_max,
            histogram_total: histogram_total(snapshot.statistics),
        }
    }
}

/// Sums the attempt counts of the total-barrier histograms in a collector.
#[must_use]
pub fn histogram_total(statistics: &StatisticsCollector) -> u64 {
    statistics
        .jump_statistics()
        .map(|jump| {
            jump.iter()
                .map(|entry| {
                    entry.total.bins.iter().sum::<u64>()
                        + entry.total.underflow
                        + entry.total.overflow
                })
                .sum()
        })
        .unwrap_or(0)
}

/// A recording state sink.
#[derive(Default)]
pub struct RecordingStateSink {
    pub writes: Vec<RecordedWrite>,
}

impl StateSink for RecordingStateSink {
    fn write(&mut self, snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError> {
        self.writes.push(RecordedWrite::from_snapshot(&snapshot));
        Ok(())
    }
}

/// Which state-write call fails.
#[derive(Clone, Copy, Debug)]
pub enum FailOn {
    /// Fail on the first call.
    First,
    /// Fail on the Nth call (1-based).
    Call(usize),
    /// Fail on the final call.
    Final,
}

/// A state sink that fails once at a selected call and then succeeds.
pub struct FailingStateSink {
    pub fail_on: FailOn,
    pub calls: usize,
    pub attempted_final: bool,
    pub writes: Vec<RecordedWrite>,
}

impl FailingStateSink {
    #[must_use]
    pub fn new(fail_on: FailOn) -> Self {
        Self {
            fail_on,
            calls: 0,
            attempted_final: false,
            writes: Vec::new(),
        }
    }
}

impl StateSink for FailingStateSink {
    fn write(&mut self, snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError> {
        self.calls += 1;
        self.attempted_final |= snapshot.is_final;
        let fail = match self.fail_on {
            FailOn::First => self.calls == 1,
            FailOn::Call(call) => self.calls == call,
            FailOn::Final => snapshot.is_final,
        };
        if fail {
            return Err(StateSinkError::new(format!(
                "sink failure at call {} (final={})",
                self.calls, snapshot.is_final
            )));
        }
        self.writes.push(RecordedWrite::from_snapshot(&snapshot));
        Ok(())
    }
}

/// A no-op state sink.
#[derive(Default)]
pub struct NoopStateSink;

impl StateSink for NoopStateSink {
    fn write(&mut self, _snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError> {
        Ok(())
    }
}

/// A manually advanced monotonic clock.
#[derive(Debug, Default)]
pub struct ManualClock {
    now: Cell<Duration>,
}

impl ManualClock {
    #[must_use]
    pub fn new(initial: Duration) -> Self {
        Self {
            now: Cell::new(initial),
        }
    }

    pub fn advance(&self, duration: Duration) {
        self.now.set(self.now.get() + duration);
    }
}

impl Clock for ManualClock {
    fn elapsed(&self) -> Duration {
        self.now.get()
    }
}

/// A clock that returns the current value and then advances by a fixed step.
///
/// Unlike `ManualClock`, this makes every clock read observable without a progress callback, which the
/// error path does not emit.
#[derive(Debug)]
pub struct StepClock {
    now: Cell<Duration>,
    step: Duration,
}

impl StepClock {
    /// Creates a clock at zero that advances by `step` on every read.
    #[must_use]
    pub fn new(step: Duration) -> Self {
        Self {
            now: Cell::new(Duration::ZERO),
            step,
        }
    }
}

impl Clock for StepClock {
    fn elapsed(&self) -> Duration {
        let value = self.now.get();
        self.now.set(value + self.step);
        value
    }
}

/// A recording progress sink with an optional clock-advance schedule and cancellation trigger.
pub struct RecordingProgress<'a> {
    pub entries: Vec<KmcProgress>,
    pub finished: Option<KmcSummary>,
    pub clock: Option<&'a ManualClock>,
    pub advances: VecDeque<Duration>,
    pub cancel: Option<&'a AtomicBool>,
    pub cancel_on: Option<usize>,
}

impl<'a> RecordingProgress<'a> {
    #[must_use]
    pub fn new() -> Self {
        Self {
            entries: Vec::new(),
            finished: None,
            clock: None,
            advances: VecDeque::new(),
            cancel: None,
            cancel_on: None,
        }
    }

    #[must_use]
    pub fn with_clock(clock: &'a ManualClock, advances: &[Duration]) -> Self {
        let mut progress = Self::new();
        progress.clock = Some(clock);
        progress.advances = advances.iter().copied().collect();
        progress
    }
}

impl Default for RecordingProgress<'_> {
    fn default() -> Self {
        Self::new()
    }
}

impl ProgressSink for RecordingProgress<'_> {
    fn on_progress(&mut self, progress: &KmcProgress) {
        self.entries.push(*progress);
        if let Some(clock) = self.clock
            && let Some(advance) = self.advances.pop_front()
        {
            clock.advance(advance);
        }
        if let (Some(cancel), Some(index)) = (self.cancel, self.cancel_on)
            && self.entries.len() == index
        {
            cancel.store(true, Ordering::Relaxed);
        }
    }

    fn on_finish(&mut self, summary: &KmcSummary) {
        self.finished = Some(*summary);
    }
}

/// A no-op progress sink.
#[derive(Default)]
pub struct NoopProgress;

impl ProgressSink for NoopProgress {
    fn on_progress(&mut self, _progress: &KmcProgress) {}

    fn on_finish(&mut self, _summary: &KmcSummary) {}
}

/// Returns the total attempt counts of the first `count` histogram entries (test helper).
#[must_use]
pub fn entry_total(entry: &JumpStatistics) -> u64 {
    entry.total.bins.iter().sum::<u64>() + entry.total.underflow + entry.total.overflow
}

/// Returns the live tracker values of a context as a flat vector (test helper).
#[must_use]
pub fn global_trackers(statistics: &StatisticsCollector) -> Vec<[f64; 3]> {
    statistics.global().to_vec()
}

/// Returns the mobile tracker values of a context as a flat vector (test helper).
#[must_use]
pub fn mobile_trackers(statistics: &StatisticsCollector) -> Vec<[f64; 3]> {
    statistics.mobile().to_vec()
}

/// Test helper: the classified mobile environment count of a context.
#[must_use]
pub fn mobile_count(context: &SimulationContext) -> u32 {
    context.lattice.mobile_count()
}

/// Test helper: the `KmcPhase` of a summary.
#[must_use]
pub fn phase(summary: &KmcSummary) -> KmcPhase {
    summary.phase
}
