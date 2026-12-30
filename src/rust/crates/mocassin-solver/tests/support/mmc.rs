// SPDX-License-Identifier: MIT

//! Builders and small fixtures for the Step 17A MMC tests.

use std::collections::VecDeque;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use mocassin_solver::context::{
    ContextOptions, ParticleCounters, ResumePhase, ResumeState, SimulationContext,
};
use mocassin_solver::mmc::{
    MmcGoals, MmcProgress, MmcProgressSink, MmcStateSink, MmcStateSinkError, MmcStateSnapshot,
    MmcSummary,
};
use mocassin_types::{
    EnergyModel, EnvironmentModel, InitialLattice, JobPackage, JobSettings, JumpCollection,
    JumpCollectionId, JumpDirection, JumpDirectionId, JumpRule, ModelCounts, PairLink, PairTable,
    ParameterizedModel, ParticleId, ParticleTable, Position, PositionId, RuleId, SimulationKind,
    SimulationModel, SimulationSettings, SolverJobFlags, StateCode, StructureModel, TrackerModels,
    TransitionModel,
};

use super::energy::one_cell;
use super::kmc::{FailOn, ManualClock, force_directions};
use super::{initialize, populated_mmc, with_model};

/// Normalizes a populated-MMC job to one cell with the supplied per-position occupation.
#[must_use]
pub fn mmc_one_cell(particles: &[u8]) -> JobPackage {
    one_cell(populated_mmc(), particles)
}

/// Restricts the MMC selection space to one `(position, particle, direction)`.
pub fn force_direction(job: &mut JobPackage, direction: u32, position: u32, particle: u8) {
    force_directions(job, &[(position, particle, direction)]);
}

/// Replaces the model's defect background with zero while preserving every other real value.
#[must_use]
pub fn with_zero_background(job: JobPackage) -> JobPackage {
    with_model(job, |model| model.energy.defect_background.fill(0.0))
}

/// Removes every cluster interaction from the job while keeping the real rules, pair links, and background.
#[must_use]
pub fn without_clusters(job: JobPackage) -> JobPackage {
    with_model(job, |model| {
        for environment in &mut model.structure.environments {
            environment.clusters.clear();
        }
        model.energy.cluster_tables.clear();
        model.counts.cluster_table_count = 0;
    })
}

/// Sets one position/particle site background in electronvolts.
pub fn set_site_energy(job: &mut JobPackage, position: usize, particle: usize, value_ev: f64) {
    let pc = job.model.counts.particle_count as usize;
    let model = Arc::make_mut(&mut job.model);
    model.energy.defect_background[position * pc + particle] = value_ev;
}

/// Builds a fresh `ResumeState` from an initialized MMC context.
#[must_use]
pub fn fresh_resume(context: &SimulationContext) -> ResumeState {
    ResumeState {
        phase: ResumePhase::Run,
        model_signature: context.job.model.signature.clone(),
        seed_hash: mocassin_rng::seed_hash(&context.job.seed),
        job_id: context.job.job_id,
        kind: context.job.kind,
        lattice_size: context.job.lattice.lattice_size,
        position_count: context.job.lattice.position_count,
        particle_count: context.dimensions.pc(),
        particles: context.lattice.particles().to_vec(),
        counters: context.counters.per_particle.clone(),
        cycles: context.counters.cycles,
        mcs: context.counters.mcs,
        simulated_time_s: 0.0,
        normalization: mocassin_solver::context::NormalizationState {
            k_fix: context.normalization.k_fix,
            k_auto: context.normalization.k_auto,
            raw_max: context.normalization.raw_max,
            k_norm: context.normalization.k_norm,
        },
        rng_state: context.rng.export_state(),
        state_flags: 0,
        mobile_positions: None,
    }
}

/// Initializes a context from a fresh resume state.
#[must_use]
pub fn initialize_resumed(job: JobPackage) -> SimulationContext {
    let fresh = initialize(job.clone());
    let resume = fresh_resume(&fresh);
    match SimulationContext::initialize(
        job,
        &ContextOptions {
            resume: Some(resume),
            ..ContextOptions::default()
        },
        None,
    )
    .expect("the MMC resume initializes")
    {
        mocassin_solver::context::InitOutcome::Ready(context) => *context,
        mocassin_solver::context::InitOutcome::AlreadyCompleted { .. } => {
            panic!("a Run resume is not completed")
        }
    }
}

/// Builds a two-site one-orientation toy: only `(A,B) -> (B,A)` has a rule.
///
/// Direction counts are `pos0/A=1`, `pos0/B=1`, `pos1/A=2`, `pos1/B=2`; the old state `[A,B]` has
/// `S=3` with the `pos0/A` endpoint unblocked and the `pos1/B` endpoint blocked, and the new state has
/// `S=3` with the `pos1/A` endpoint unblocked and the `pos0/B` endpoint blocked. The effective proposal ratio
/// is `1/3 : 2/3`.
#[must_use]
pub fn two_site_one_orientation(particles: [u8; 2], temperature_k: f64, seed: u8) -> JobPackage {
    let positions: usize = 2;
    let particles_count: u32 = 3;
    let pc = particles_count as usize;
    let directions = vec![
        test_direction("d01", 0, 1),
        test_direction("d10", 1, 0),
        test_direction("d10b", 1, 0),
    ];
    let mut direction_ids = Vec::new();
    for index in 0..directions.len() {
        direction_ids.push(JumpDirectionId::new(index as u32));
    }
    let rules = vec![test_rule(0, 1, 2)];
    let mut counts = vec![0_u32; positions * pc];
    for direction in &directions {
        let start = direction.position_id as usize;
        counts[start * pc + 1] += 1;
        counts[start * pc + 2] += 1;
    }
    let (jump_count, jump_offsets, jump_mapping) = jump_tables(&counts, &directions);
    let pairs = vec![Vec::new(), Vec::new()];
    toy_job(
        positions,
        particles_count,
        directions,
        direction_ids,
        rules,
        counts,
        jump_count,
        jump_offsets,
        jump_mapping,
        pairs,
        vec![0.0; pc * pc],
        vec![0.0; positions * pc],
        particles.to_vec(),
        [1, 1, 1],
        temperature_k,
        seed,
    )
}

/// Builds a one-directional/asymmetric two-site MMC swap between particles A=1 and B=2.
///
/// Only the `P0 -> P1` direction and the `[A, B] -> [B, A]` rule exist; both `(P0, A)` and `(P0, B)` buckets
/// map to that direction so selection remains non-empty after a swap. Classification marks only `A` at `P0`,
/// so an accepted swap reduces the resumed-lattice mobile count while the initial-lattice count stays fixed.
#[must_use]
pub fn one_way_swap_job(
    particles: &[u8],
    lattice_size: [u32; 3],
    target_mcsp: u64,
    seed: u8,
) -> JobPackage {
    let positions = 2_usize;
    let particles_count = 3_u32;
    let pc = particles_count as usize;
    let directions = vec![test_direction("one-way-d01", 0, 1)];
    let direction_ids = vec![JumpDirectionId::new(0)];
    let rules = vec![test_rule(0, 1, 2)];
    let mut counts = vec![0_u32; positions * pc];
    counts[1] = 1; // (P0, A)
    counts[2] = 1; // (P0, B)
    let (jump_count, jump_offsets, jump_mapping) = jump_tables(&counts, &directions);
    let pairs = vec![Vec::new(), Vec::new()];
    let mut job = toy_job(
        positions,
        particles_count,
        directions,
        direction_ids,
        rules,
        counts,
        jump_count,
        jump_offsets,
        jump_mapping,
        pairs,
        Vec::new(),
        vec![0.0; positions * pc],
        particles.to_vec(),
        lattice_size,
        1000.0,
        seed,
    );
    job.settings.target_mcsp = target_mcsp;
    job
}

/// Builds a three-site toy with either the full ordered-pair direction set or the 0-1-2 chain.
#[must_use]
pub fn three_site(
    chain_only: bool,
    pair_energy_ev: f64,
    particles: [u8; 3],
    temperature_k: f64,
    seed: u8,
) -> JobPackage {
    let positions: usize = 3;
    let particles_count: u32 = 3;
    let pc = particles_count as usize;
    let pairs: Vec<Vec<PairLink>> = if chain_only {
        vec![
            vec![pair_link(1)],
            vec![pair_link(0), pair_link(2)],
            vec![pair_link(1)],
        ]
    } else {
        vec![
            vec![pair_link(1), pair_link(2)],
            vec![pair_link(0), pair_link(2)],
            vec![pair_link(0), pair_link(1)],
        ]
    };
    let direction_keys: Vec<(usize, usize)> = if chain_only {
        vec![(0, 1), (1, 0), (1, 2), (2, 1)]
    } else {
        vec![(0, 1), (0, 2), (1, 0), (1, 2), (2, 0), (2, 1)]
    };
    let directions: Vec<JumpDirection> = direction_keys
        .iter()
        .enumerate()
        .map(|(index, &(start, target))| test_direction(&format!("toy-d{index}"), start, target))
        .collect();
    let mut direction_ids = Vec::new();
    for index in 0..directions.len() {
        direction_ids.push(JumpDirectionId::new(index as u32));
    }
    let rules = vec![test_rule(0, 1, 2), test_rule(1, 2, 1)];
    let mut counts = vec![0_u32; positions * pc];
    for direction in &directions {
        let start = direction.position_id as usize;
        counts[start * pc + 1] += 1;
        counts[start * pc + 2] += 1;
    }
    let (jump_count, jump_offsets, jump_mapping) = jump_tables(&counts, &directions);

    let mut table = vec![0.0; pc * pc];
    if pair_energy_ev != 0.0 {
        table[pc + 1] = pair_energy_ev;
        table[2 * pc + 2] = pair_energy_ev;
        table[pc + 2] = -pair_energy_ev;
        table[2 * pc + 1] = -pair_energy_ev;
    }

    toy_job(
        positions,
        particles_count,
        directions,
        direction_ids,
        rules,
        counts,
        jump_count,
        jump_offsets,
        jump_mapping,
        pairs,
        table,
        vec![0.0; positions * pc],
        particles.to_vec(),
        [1, 1, 1],
        temperature_k,
        seed,
    )
}

fn pair_link(target: u32) -> PairLink {
    PairLink {
        target_position: PositionId::new(target),
        offset: [0, 0, 0],
        pair_id: 0,
    }
}

fn test_direction(object_id: &str, start: usize, target: usize) -> JumpDirection {
    JumpDirection {
        object_id: object_id.to_owned(),
        position_id: start as u32,
        collection_id: JumpCollectionId::new(0),
        path: vec![[0, 0, 0, start as i32], [0, 0, 0, target as i32]],
        movement: vec![[0.0; 3]; 2],
        path_vector: [0.0; 3],
        length: 0.0,
        is_inverse: false,
        node_displacements: Vec::new(),
    }
}

fn test_rule(id: u32, node0: u8, node1: u8) -> JumpRule {
    let state0 = u64::from(node0) | (u64::from(node1) << StateCode::BITS_PER_NODE);
    let state2 = u64::from(node1) | (u64::from(node0) << StateCode::BITS_PER_NODE);
    JumpRule {
        rule_id: RuleId::new(id),
        collection_id: JumpCollectionId::new(0),
        state0: StateCode::new(state0),
        state1: StateCode::new(0),
        state2: StateCode::new(state2),
        frequency_hz: 1.0,
        static_correction: None,
        tracker_order: vec![0xFF; 2],
        mobile_tracker_order: Some(vec![1, 0]),
    }
}

fn jump_tables(counts: &[u32], directions: &[JumpDirection]) -> (Vec<u32>, Vec<u32>, Vec<u32>) {
    let mut offsets = vec![0_u32; counts.len() + 1];
    for (index, count) in counts.iter().copied().enumerate() {
        offsets[index + 1] = offsets[index] + count;
    }
    let mut mapping = Vec::new();
    for (key, count) in counts.iter().enumerate() {
        if *count == 0 {
            continue;
        }
        let position = (key / 3) as u32;
        for (index, direction) in directions.iter().enumerate() {
            if direction.position_id == position {
                mapping.push(index as u32);
            }
        }
    }
    (counts.to_vec(), offsets, mapping)
}

#[allow(clippy::too_many_arguments)]
fn toy_job(
    positions: usize,
    particles_count: u32,
    directions: Vec<JumpDirection>,
    direction_ids: Vec<JumpDirectionId>,
    rules: Vec<JumpRule>,
    _counts: Vec<u32>,
    jump_count: Vec<u32>,
    jump_offsets: Vec<u32>,
    jump_mapping: Vec<u32>,
    pairs: Vec<Vec<PairLink>>,
    pair_table: Vec<f64>,
    defect_background: Vec<f64>,
    lattice_particles: Vec<u8>,
    lattice_size: [u32; 3],
    temperature_k: f64,
    seed: u8,
) -> JobPackage {
    let pc = particles_count as usize;
    let direction_count = directions.len() as u32;
    let structure_positions: Vec<Position> = (0..positions)
        .map(|index| Position {
            vector4: [0, 0, 0, index as i32],
            site_index: index as u32,
            stable: true,
            allowed_mask: 0b110,
            fractional: None,
        })
        .collect();
    let has_pairs = pairs.iter().any(|links| !links.is_empty());
    let environments: Vec<EnvironmentModel> = pairs
        .into_iter()
        .map(|links| EnvironmentModel {
            selection_particle_mask: 0b110,
            pairs: links,
            clusters: Vec::new(),
            update_particle_ids: vec![1, 2],
        })
        .collect();
    let pair_tables = if has_pairs {
        vec![PairTable {
            object_id: "toy-pair".to_owned(),
            energies: pair_table,
        }]
    } else {
        Vec::new()
    };
    let pair_table_count = pair_tables.len() as u32;
    let rule_count = rules.len() as u32;
    let model = ParameterizedModel {
        format_version: 1,
        signature: "toy-mmc-signature".to_owned(),
        model_signature: "toy-mmc-model".to_owned(),
        symmetry_contract_version: "symmetry-1".to_owned(),
        space_group_data_version: "toy".to_owned(),
        space_group_data_sha256: "0".repeat(64),
        particle: ParticleTable {
            charges: vec![0.0; pc],
            symbols: vec!["void".to_owned(), "A".to_owned(), "B".to_owned()],
            is_vacancy: vec![false; pc],
        },
        structure: StructureModel {
            cell_vectors_ang: [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]],
            positions: structure_positions,
            site_count: positions as u32,
            environments,
            interaction_range: [1, 1, 1, 0],
            static_trackers_per_cell: 0,
            global_tracker_count: 0,
        },
        energy: EnergyModel {
            pair_tables,
            cluster_tables: Vec::new(),
            defect_background,
        },
        transitions: TransitionModel {
            collections: vec![JumpCollection {
                kind: SimulationKind::Mmc,
                transition_id: "toy-mmc".to_owned(),
                mobile_particle_mask: 0b110,
                rule_ids: (0..rule_count).map(RuleId::new).collect(),
                direction_ids,
            }],
            directions,
            rules,
            jump_count,
            jump_offsets,
            jump_mapping,
            static_tracker_mapping: vec![-1; positions * pc],
            global_tracker_mapping: Vec::new(),
        },
        simulations: vec![SimulationModel {
            id: "toy-mmc-simulation".to_owned(),
            kind: SimulationKind::Mmc,
            jump_collection_ids: vec![0],
            default_settings: SimulationSettings {
                temperature_k,
                target_mcsp: 100,
                write_out_count: 0,
                pre_run_mcsp: 0,
                time_limit_s: None,
                min_success_rate: None,
                electric_field_vm: 0.0,
                electric_field_direction: [1.0, 0.0, 0.0],
                normalization_energy_ev: None,
                max_attempt_frequency_hz: None,
                break_tolerance: None,
                break_sample_length_mcsp: None,
                break_sample_interval_mcsp: None,
                result_sample_mcsp: None,
                flags: 0,
            },
            tracker_models: TrackerModels {
                global_tracker_indices: Vec::new(),
                static_tracker_indices: Vec::new(),
            },
        }],
        counts: ModelCounts {
            particle_count: particles_count,
            position_count: positions as u32,
            site_count: positions as u32,
            environment_count: positions as u32,
            pair_table_count,
            cluster_table_count: 0,
            collection_count: 1,
            direction_count,
            rule_count,
            simulation_count: 1,
            global_tracker_count: 0,
            static_trackers_per_cell: 0,
        },
    };

    JobPackage {
        job_id: 1,
        kind: SimulationKind::Mmc,
        model: Arc::new(model),
        lattice: InitialLattice {
            signature: "toy-mmc-lattice".to_owned(),
            lattice_size,
            position_count: positions as u32,
            particles: lattice_particles.into_iter().map(ParticleId::new).collect(),
        },
        settings: JobSettings {
            simulation_index: 0,
            temperature_k,
            target_mcsp: 100,
            write_out_count: 0,
            pre_run_mcsp: 0,
            time_limit_s: None,
            min_success_rate: None,
            electric_field_vm: 0.0,
            electric_field_direction: [1.0, 0.0, 0.0],
            normalization_energy_ev: None,
            max_attempt_frequency_hz: None,
            break_tolerance: None,
            break_sample_length_mcsp: None,
            break_sample_interval_mcsp: None,
            result_sample_mcsp: None,
            flags: SolverJobFlags::MMC_SIMULATION,
        },
        seed: [seed; 32],
        optimizers: Vec::new(),
        extensions: Vec::new(),
        instruction: None,
        doping_info: String::new(),
    }
}

/// Sets the MMC break-check settings on a job.
pub fn set_break_settings(
    job: &mut JobPackage,
    tolerance: Option<f64>,
    length_mcsp: Option<u64>,
    interval_mcsp: Option<u64>,
) {
    job.settings.break_tolerance = tolerance;
    job.settings.break_sample_length_mcsp = length_mcsp;
    job.settings.break_sample_interval_mcsp = interval_mcsp;
}

/// Sets the result-sample interval on a job.
pub fn set_result_sample(job: &mut JobPackage, value: Option<u64>) {
    job.settings.result_sample_mcsp = value;
}

/// Sets the write-out count on a job.
pub fn set_write_out_count(job: &mut JobPackage, value: u32) {
    job.settings.write_out_count = value;
}

/// Sets or clears the `NoSaving` job flag.
pub fn set_no_saving(job: &mut JobPackage, enabled: bool) {
    job.settings.flags = if enabled {
        job.settings.flags.union(SolverJobFlags::NO_SAVING)
    } else {
        SolverJobFlags::from_bits(job.settings.flags.bits() & !SolverJobFlags::NO_SAVING.bits())
    };
}

/// Sets the target MCSP on a job.
pub fn set_target_mcsp(job: &mut JobPackage, value: u64) {
    job.settings.target_mcsp = value;
}

/// Sets the time limit on a job.
pub fn set_time_limit(job: &mut JobPackage, value: Option<u64>) {
    job.settings.time_limit_s = value;
}

/// Sets the minimum success rate on a job.
pub fn set_min_success_rate(job: &mut JobPackage, value: Option<f64>) {
    job.settings.min_success_rate = value;
}

/// One recorded MMC state write.
#[derive(Clone, Debug)]
pub struct RecordedMmcWrite {
    pub reason: &'static str,
    pub is_final: bool,
    pub wall_time_s: f64,
    pub goals: MmcGoals,
    pub mcs: u64,
    pub cycles: u64,
    pub time_s: f64,
    pub kind: SimulationKind,
    pub sample_count: usize,
    pub accepted: u64,
    pub rejected: u64,
    pub blocked: u64,
    pub lattice_energy_ev: f64,
    pub particles: Vec<ParticleId>,
    pub counters: Vec<ParticleCounters>,
}

impl RecordedMmcWrite {
    fn from_snapshot(snapshot: &MmcStateSnapshot<'_>) -> Self {
        Self {
            reason: snapshot.abort_reason,
            is_final: snapshot.is_final,
            wall_time_s: snapshot.wall_time_s,
            goals: snapshot.goals,
            mcs: snapshot.context.counters.mcs,
            cycles: snapshot.context.counters.cycles,
            time_s: snapshot.context.time_s(),
            kind: snapshot.context.kind,
            sample_count: snapshot.statistics.energy_samples().len(),
            accepted: snapshot.statistics.accepted(),
            rejected: snapshot.statistics.rejected(),
            blocked: snapshot.statistics.blocked(),
            lattice_energy_ev: snapshot.context.lattice_energy_ev,
            particles: snapshot.context.lattice.particles().to_vec(),
            counters: snapshot.context.counters.per_particle.clone(),
        }
    }
}

/// A recording MMC state sink.
#[derive(Default)]
pub struct RecordingMmcStateSink {
    pub writes: Vec<RecordedMmcWrite>,
}

impl MmcStateSink for RecordingMmcStateSink {
    fn write(&mut self, snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError> {
        self.writes.push(RecordedMmcWrite::from_snapshot(&snapshot));
        Ok(())
    }
}

/// An MMC state sink that fails once at a selected call and then succeeds.
pub struct FailingMmcStateSink {
    pub fail_on: FailOn,
    pub calls: usize,
    pub attempted_final: bool,
    pub writes: Vec<RecordedMmcWrite>,
}

impl FailingMmcStateSink {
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

impl MmcStateSink for FailingMmcStateSink {
    fn write(&mut self, snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError> {
        self.calls += 1;
        self.attempted_final |= snapshot.is_final;
        let fail = match self.fail_on {
            FailOn::First => self.calls == 1,
            FailOn::Call(call) => self.calls == call,
            FailOn::Final => snapshot.is_final,
        };
        if fail {
            return Err(MmcStateSinkError::new(format!(
                "sink failure at call {} (final={})",
                self.calls, snapshot.is_final
            )));
        }
        self.writes.push(RecordedMmcWrite::from_snapshot(&snapshot));
        Ok(())
    }
}

/// A no-op MMC state sink.
#[derive(Default)]
pub struct NoopMmcStateSink;

impl MmcStateSink for NoopMmcStateSink {
    fn write(&mut self, _snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError> {
        Ok(())
    }
}

/// A recording MMC progress sink with an optional clock-advance schedule and cancellation trigger.
pub struct RecordingMmcProgress<'a> {
    pub entries: Vec<MmcProgress>,
    pub finished: Option<MmcSummary>,
    pub clock: Option<&'a ManualClock>,
    pub advances: VecDeque<Duration>,
    pub cancel: Option<&'a AtomicBool>,
    pub cancel_on: Option<usize>,
}

impl<'a> RecordingMmcProgress<'a> {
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

impl Default for RecordingMmcProgress<'_> {
    fn default() -> Self {
        Self::new()
    }
}

impl MmcProgressSink for RecordingMmcProgress<'_> {
    fn on_progress(&mut self, progress: &MmcProgress) {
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

    fn on_finish(&mut self, summary: &MmcSummary) {
        self.finished = Some(*summary);
    }
}

/// A no-op MMC progress sink.
#[derive(Default)]
pub struct NoopMmcProgress;

impl MmcProgressSink for NoopMmcProgress {
    fn on_progress(&mut self, _progress: &MmcProgress) {}

    fn on_finish(&mut self, _summary: &MmcSummary) {}
}
