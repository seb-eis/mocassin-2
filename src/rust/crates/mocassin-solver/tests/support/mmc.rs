// SPDX-License-Identifier: MIT

//! Builders and small fixtures for the Step 17A MMC tests.

use std::sync::Arc;

use mocassin_solver::context::{ContextOptions, ResumePhase, ResumeState, SimulationContext};
use mocassin_types::{
    EnergyModel, EnvironmentModel, InitialLattice, JobPackage, JobSettings, JumpCollection,
    JumpCollectionId, JumpDirection, JumpDirectionId, JumpRule, ModelCounts, PairLink, PairTable,
    ParameterizedModel, ParticleId, ParticleTable, Position, PositionId, RuleId, SimulationKind,
    SimulationModel, SimulationSettings, SolverJobFlags, StateCode, StructureModel, TrackerModels,
    TransitionModel,
};

use super::energy::one_cell;
use super::kmc::force_directions;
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
        charge_transport_vector: [0.0; 3],
        static_correction: None,
        tracker_order: vec![0xFF; 2],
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
