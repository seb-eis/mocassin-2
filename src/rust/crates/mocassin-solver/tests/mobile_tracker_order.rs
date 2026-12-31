// SPDX-License-Identifier: MIT

//! Regression tests for original mobile-tracker identity transfer across multi-node mechanisms.
//!
//! These tests use small, real `JobPackage` values constructed in-process (the same shape as the toy MMC
//! fixtures) so they cover the public context, energy-commit, KMC-engine, and `.mcs` mapping seams without a
//! package-writer round trip. The expected permutations follow the rule's actual S0->S2 state flow in path
//! order (matching the compiler's state-flow pairing), including explicit reverse transitions.

mod support;

use std::sync::Arc;

use mocassin_solver::context::{
    ContextOptions, EnvId, HAS_MOBILE_TRACKER, InitOutcome, SimulationContext,
};
use mocassin_solver::energy::EnergyEngine;
use mocassin_solver::kmc::{
    CycleOutcome, KmcEngine, KmcGoals, KmcOptions, StatePhase, StateSink, StateSnapshot,
};
use mocassin_solver::state::{FileStateSink, FileStateSource};
use mocassin_types::{
    EnergyModel, EnvironmentModel, InitialLattice, JobPackage, JobSettings, JumpCollection,
    JumpCollectionId, JumpDirection, JumpDirectionId, JumpRule, ModelCounts, ParameterizedModel,
    ParticleId, ParticleTable, Position, RuleId, SimulationKind, SimulationModel,
    SimulationSettings, SolverJobFlags, StateCode, StructureModel, TrackerModels, TransitionModel,
};
use support::kmc::{RecordingTrace, force_direction, seed_with_draw_between};

fn state_code(nodes: &[u8]) -> StateCode {
    let mut raw = 0_u64;
    for (node, particle) in nodes.iter().copied().enumerate() {
        raw |= u64::from(particle) << (6 * node as u32);
    }
    StateCode::new(raw)
}

/// Builds a one-cell KMC toy mechanism with one direction and one rule.
#[allow(clippy::too_many_arguments)]
fn mechanism_job(
    positions: usize,
    stable: &[bool],
    particles_count: u32,
    symbols: &[&str],
    charges: &[f64],
    initial: &[u8],
    state0: &[u8],
    state1: &[u8],
    state2: &[u8],
    movement: &[[f64; 3]],
    mobile_order: &[u8],
) -> JobPackage {
    let pc = particles_count as usize;
    let particle_count_mask = if particles_count >= 64 {
        u64::MAX
    } else {
        ((1_u64 << particles_count) - 1) & !1
    };
    let structure_positions: Vec<Position> = (0..positions)
        .map(|index| Position {
            vector4: [0, 0, 0, index as i32],
            site_index: index as u32,
            stable: stable[index],
            allowed_mask: particle_count_mask,
            fractional: None,
        })
        .collect();
    let environments: Vec<EnvironmentModel> = (0..positions)
        .map(|_| EnvironmentModel {
            selection_particle_mask: particle_count_mask,
            pairs: Vec::new(),
            clusters: Vec::new(),
            update_particle_ids: (1..particles_count as u8).collect(),
        })
        .collect();
    let mut defect_background = vec![0.0; positions * pc];
    // A tiny positive S1 site energy at every unstable node keeps both barriers positive so one KMC cycle is
    // accepted without changing any state or movement semantics.
    for position in 0..positions {
        if !stable[position] {
            let donor = state1[position] as usize;
            if donor != 0 {
                defect_background[position * pc + donor] = 1.0e-9;
            }
        }
    }

    let direction = JumpDirection {
        object_id: "mechanism-direction".to_owned(),
        position_id: 0,
        collection_id: JumpCollectionId::new(0),
        path: (0..positions)
            .map(|position| [0, 0, 0, position as i32])
            .collect(),
        movement: movement.to_vec(),
        path_vector: [0.0; 3],
        length: 0.0,
        is_inverse: false,
        node_displacements: Vec::new(),
    };
    let rule = JumpRule {
        rule_id: RuleId::new(0),
        collection_id: JumpCollectionId::new(0),
        state0: state_code(state0),
        state1: state_code(state1),
        state2: state_code(state2),
        frequency_hz: 1.0,
        static_correction: None,
        tracker_order: vec![0xFF; positions],
        mobile_tracker_order: Some(mobile_order.to_vec()),
    };
    let start_particle = state0[0];
    let mut jump_count = vec![0_u32; positions * pc];
    jump_count[start_particle as usize] = 1;
    let mut jump_offsets = vec![0_u32; positions * pc + 1];
    for (index, count) in jump_count.iter().copied().enumerate() {
        jump_offsets[index + 1] = jump_offsets[index] + count;
    }
    let static_trackers_per_cell = positions * (pc - 1);
    let static_tracker_mapping: Vec<i32> = (0..positions * pc)
        .map(|key| {
            let position = key / pc;
            let particle = key % pc;
            if particle == 0 {
                -1
            } else {
                (position * (pc - 1) + (particle - 1)) as i32
            }
        })
        .collect();

    let model = ParameterizedModel {
        format_version: 1,
        signature: "toy-kmc-signature".to_owned(),
        model_signature: "toy-kmc-model".to_owned(),
        symmetry_contract_version: "symmetry-1".to_owned(),
        space_group_data_version: "toy".to_owned(),
        space_group_data_sha256: "0".repeat(64),
        particle: ParticleTable {
            charges: charges.to_vec(),
            symbols: symbols.iter().map(|symbol| (*symbol).to_owned()).collect(),
            is_vacancy: std::iter::once(false)
                .chain((1..pc).map(|_| false))
                .collect(),
        },
        structure: StructureModel {
            cell_vectors_ang: [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]],
            positions: structure_positions,
            site_count: positions as u32,
            environments,
            interaction_range: [1, 1, 1, 0],
            static_trackers_per_cell: static_trackers_per_cell as u32,
            global_tracker_count: 0,
        },
        energy: EnergyModel {
            pair_tables: Vec::new(),
            cluster_tables: Vec::new(),
            defect_background,
        },
        transitions: TransitionModel {
            collections: vec![JumpCollection {
                kind: SimulationKind::Kmc,
                transition_id: "mechanism".to_owned(),
                mobile_particle_mask: particle_count_mask,
                rule_ids: vec![RuleId::new(0)],
                direction_ids: vec![JumpDirectionId::new(0)],
            }],
            directions: vec![direction],
            rules: vec![rule],
            jump_count,
            jump_offsets,
            jump_mapping: vec![0],
            static_tracker_mapping,
            global_tracker_mapping: vec![-1; pc],
        },
        simulations: vec![SimulationModel {
            id: "mechanism-simulation".to_owned(),
            kind: SimulationKind::Kmc,
            jump_collection_ids: vec![0],
            default_settings: SimulationSettings {
                temperature_k: 773.0,
                target_mcsp: 1,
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
            pair_table_count: 0,
            cluster_table_count: 0,
            collection_count: 1,
            direction_count: 1,
            rule_count: 1,
            simulation_count: 1,
            global_tracker_count: 0,
            static_trackers_per_cell: static_trackers_per_cell as u32,
        },
    };

    JobPackage {
        job_id: 1,
        kind: SimulationKind::Kmc,
        model: Arc::new(model),
        lattice: InitialLattice {
            signature: "toy-kmc-lattice".to_owned(),
            lattice_size: [1, 1, 1],
            position_count: positions as u32,
            particles: initial.iter().copied().map(ParticleId::new).collect(),
        },
        settings: JobSettings {
            simulation_index: 0,
            temperature_k: 773.0,
            target_mcsp: 1,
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
            flags: SolverJobFlags::KMC_SIMULATION,
        },
        seed: [7; 32],
        optimizers: Vec::new(),
        extensions: Vec::new(),
        instruction: None,
        doping_info: String::new(),
    }
}

/// Adds a second active collection with a selectable `P1 -> P0` direction that marks no mobile environment.
///
/// The stable void-donor forward move leaves `[void, A]` with the tracker identity at immobile P1; this extra
/// selectable slot keeps the checkpoint's resumed selection non-empty without reclassifying P1 as mobile.
fn void_donor_resume_job() -> JobPackage {
    let mut job = mechanism_job(
        2,
        &[true, true],
        2,
        &["void", "A"],
        &[0.0, 0.0],
        &[1, 0],
        &[1, 0],
        &[0, 0],
        &[0, 1],
        &[[0.2, 0.0, 0.0], [0.0; 3]],
        &[1, 0],
    );
    Arc::make_mut(&mut job.model).energy.defect_background[2] = 1.0e-9;
    let model = Arc::make_mut(&mut job.model);
    model.transitions.directions.push(JumpDirection {
        object_id: "void-donor-return".to_owned(),
        position_id: 1,
        collection_id: JumpCollectionId::new(1),
        path: vec![[0, 0, 0, 1], [0, 0, 0, 0]],
        movement: vec![[0.0; 3]; 2],
        path_vector: [0.0; 3],
        length: 0.0,
        is_inverse: false,
        node_displacements: Vec::new(),
    });
    model.transitions.rules.push(JumpRule {
        rule_id: RuleId::new(1),
        collection_id: JumpCollectionId::new(1),
        state0: state_code(&[1, 0]),
        state1: state_code(&[1, 0]),
        state2: state_code(&[0, 1]),
        frequency_hz: 1.0,
        static_correction: None,
        tracker_order: vec![0xFF; 2],
        mobile_tracker_order: Some(vec![1, 0]),
    });
    model.transitions.collections.push(JumpCollection {
        kind: SimulationKind::Kmc,
        transition_id: "void-donor-extra".to_owned(),
        mobile_particle_mask: 0b10,
        rule_ids: vec![RuleId::new(1)],
        direction_ids: vec![JumpDirectionId::new(1)],
    });
    model.counts.collection_count = 2;
    model.counts.direction_count = 2;
    model.counts.rule_count = 2;
    model.simulations[0].jump_collection_ids.push(1);
    model.transitions.jump_count = vec![0, 1, 0, 1];
    model.transitions.jump_offsets = vec![0, 0, 1, 1, 2];
    model.transitions.jump_mapping = vec![0, 1];
    model.transitions.global_tracker_mapping =
        vec![-1; model.counts.collection_count as usize * model.counts.particle_count as usize];
    model.signature = "a".repeat(64);
    job
}

struct StepResult {
    context: SimulationContext,
    mobile_positions: Vec<u32>,
    mobile_displacements: Vec<[f64; 3]>,
    mcs_mobile_mapping: Option<Vec<u32>>,
}

fn run_one_accepted_cycle(job: JobPackage) -> StepResult {
    let mut context = support::initialize(job);
    let mut engine = KmcEngine::new(
        &mut context,
        KmcOptions {
            jump_logging: false,
            ..KmcOptions::default()
        },
    )
    .expect("the toy KMC engine constructs");
    let outcome = engine.run_cycle().expect("one KMC cycle runs");
    assert_eq!(outcome.kind, CycleOutcome::Accepted);
    let mobile_positions = engine.context().mobile_positions().to_vec();
    let mobile_displacements = engine.statistics().mobile().to_vec();
    let snapshot = StateSnapshot {
        phase: StatePhase::Main,
        abort_reason: "running",
        is_final: false,
        wall_time_s: 0.0,
        goals: KmcGoals {
            pre_run: 0,
            main_base: 1,
            initial_total: 100,
            total: 100,
            cycles_per_block: 1,
        },
        context: engine.context(),
        statistics: engine.statistics(),
    };
    let state = mocassin_solver::state::kmc_state(&snapshot, "2026-11-09T12:00:00Z".to_owned())
        .expect("the snapshot maps to a state document");
    let mcs_mobile_mapping = state.mobile_mapping.clone();
    drop(engine);
    StepResult {
        context,
        mobile_positions,
        mobile_displacements,
        mcs_mobile_mapping,
    }
}

#[test]
fn interstitialcy5_transfers_spectator_identity_along_the_original_movement_pairs() {
    // Movement pairs (0, 2), (2, 4) give [2, 1, 4, 3, 0]: old 0 -> new 2, old 2 -> new 4, old 4 -> new 0.
    let job = mechanism_job(
        5,
        &[true, false, true, false, true],
        3,
        &["void", "O", "Vc"],
        &[0.0, -2.0, 0.0],
        &[1, 0, 1, 0, 2],
        &[1, 0, 1, 0, 2],
        &[0, 1, 0, 1, 0],
        &[2, 0, 1, 0, 1],
        &[
            [0.2, 0.0, 0.0],
            [0.0; 3],
            [0.2, 0.0, 0.0],
            [0.0; 3],
            [-0.4, 0.0, 0.0],
        ],
        &[2, 1, 4, 3, 0],
    );
    let result = run_one_accepted_cycle(job);

    // Initial mobile ids: env 0 -> id 0, env 2 -> id 1, env 4 -> id 2. The spectator at env 2 moves
    // its identity to env 4, env 4's vacancy identity moves to env 0, and env 0's oxygen moves to env 2.
    assert_eq!(result.mobile_positions, vec![2, 4, 0]);
    assert_eq!(
        result.mcs_mobile_mapping.as_deref(),
        Some([2, 4, 0].as_slice())
    );
    assert_eq!(
        result
            .context
            .lattice
            .particles()
            .iter()
            .map(|particle| particle.get())
            .collect::<Vec<_>>(),
        vec![2, 0, 1, 0, 1]
    );
    assert_eq!(result.mobile_displacements[0], [0.2, 0.0, 0.0]);
    assert_eq!(result.mobile_displacements[1], [0.2, 0.0, 0.0]);
    assert_eq!(result.mobile_displacements[2], [-0.4, 0.0, 0.0]);
    // Tracker ids remain attached to their identities at the committed environments.
    assert_eq!(
        result.context.lattice.mobile_tracker_id(EnvId::new(2)),
        Some(0)
    );
    assert_eq!(
        result.context.lattice.mobile_tracker_id(EnvId::new(4)),
        Some(1)
    );
    assert_eq!(
        result.context.lattice.mobile_tracker_id(EnvId::new(0)),
        Some(2)
    );
}

#[test]
fn explicit_reverse_interstitialcy5_transfers_identities_in_reverse_flow() {
    // Reverse flow S0=[Vac,0,O,0,O] -> S2=[O,0,O,0,Vac] pairs O path-order 2->0, 4->2 and Vac 0->4:
    // permutation [4,1,0,3,2] with movement [0.4, 0, -0.2, 0, -0.2].
    let job = mechanism_job(
        5,
        &[true, false, true, false, true],
        3,
        &["void", "O", "Vc"],
        &[0.0, -2.0, 0.0],
        &[2, 0, 1, 0, 1],
        &[2, 0, 1, 0, 1],
        &[0, 1, 0, 1, 0],
        &[1, 0, 1, 0, 2],
        &[
            [0.4, 0.0, 0.0],
            [0.0; 3],
            [-0.2, 0.0, 0.0],
            [0.0; 3],
            [-0.2, 0.0, 0.0],
        ],
        &[4, 1, 0, 3, 2],
    );
    let result = run_one_accepted_cycle(job);

    // Initial mobile ids: env 0 (Vac) -> id 0, env 2 (O) -> id 1, env 4 (O) -> id 2.
    assert_eq!(result.mobile_positions, vec![4, 0, 2]);
    assert_eq!(
        result.mcs_mobile_mapping.as_deref(),
        Some([4, 0, 2].as_slice())
    );
    assert_eq!(
        result
            .context
            .lattice
            .particles()
            .iter()
            .map(|particle| particle.get())
            .collect::<Vec<_>>(),
        vec![1, 0, 1, 0, 2]
    );
    assert_eq!(result.mobile_displacements[0], [0.4, 0.0, 0.0]);
    assert_eq!(result.mobile_displacements[1], [-0.2, 0.0, 0.0]);
    assert_eq!(result.mobile_displacements[2], [-0.2, 0.0, 0.0]);
    assert_eq!(
        result.context.lattice.mobile_tracker_id(EnvId::new(4)),
        Some(0)
    );
    assert_eq!(
        result.context.lattice.mobile_tracker_id(EnvId::new(0)),
        Some(1)
    );
    assert_eq!(
        result.context.lattice.mobile_tracker_id(EnvId::new(2)),
        Some(2)
    );
}

#[test]
fn vehicle5_transfers_identities_along_the_original_movement_pairs() {
    // Movement pairs (0, 1), (3, 4) give [1, 0, 2, 4, 3]. Both vacancy species share particle index 3, so
    // path-order symbol pairing distinguishes the two vacancy occurrences and transfers both identities.
    let job = mechanism_job(
        5,
        &[true, true, false, true, true],
        4,
        &["void", "A", "B", "Vc"],
        &[0.0, 1.0, -1.0, 0.0],
        &[1, 3, 0, 2, 3],
        &[1, 3, 0, 2, 3],
        &[0, 0, 1, 0, 0],
        &[3, 1, 0, 3, 2],
        &[
            [0.2, 0.0, 0.0],
            [-0.2, 0.0, 0.0],
            [0.0; 3],
            [0.2, 0.0, 0.0],
            [-0.2, 0.0, 0.0],
        ],
        &[1, 0, 2, 4, 3],
    );
    let result = run_one_accepted_cycle(job);

    assert_eq!(result.mobile_positions, vec![1, 0, 4, 3]);
    assert_eq!(
        result.mcs_mobile_mapping.as_deref(),
        Some([1, 0, 4, 3].as_slice())
    );
    assert_eq!(
        result
            .context
            .lattice
            .particles()
            .iter()
            .map(|particle| particle.get())
            .collect::<Vec<_>>(),
        vec![3, 1, 0, 3, 2]
    );
    assert_eq!(result.mobile_displacements[0], [0.2, 0.0, 0.0]);
    assert_eq!(result.mobile_displacements[1], [-0.2, 0.0, 0.0]);
    assert_eq!(result.mobile_displacements[2], [0.2, 0.0, 0.0]);
    assert_eq!(result.mobile_displacements[3], [-0.2, 0.0, 0.0]);
}

#[test]
fn symmetric_three_site_migration_keeps_its_endpoint_swap() {
    // Movement pair (0, 2) gives [2, 1, 0]: the two stable endpoints swap identities and the middle
    // unstable node keeps its absent id.
    let job = mechanism_job(
        3,
        &[true, false, true],
        3,
        &["void", "O", "Vc"],
        &[0.0, -2.0, 0.0],
        &[1, 0, 2],
        &[1, 0, 2],
        &[0, 1, 0],
        &[2, 0, 1],
        &[[0.2, 0.0, 0.0], [0.0; 3], [-0.2, 0.0, 0.0]],
        &[2, 1, 0],
    );
    let result = run_one_accepted_cycle(job);

    assert_eq!(result.mobile_positions, vec![2, 0]);
    assert_eq!(
        result.mcs_mobile_mapping.as_deref(),
        Some([2, 0].as_slice())
    );
    assert_eq!(
        result
            .context
            .lattice
            .particles()
            .iter()
            .map(|particle| particle.get())
            .collect::<Vec<_>>(),
        vec![2, 0, 1]
    );
    assert_eq!(result.mobile_displacements[0], [0.2, 0.0, 0.0]);
    assert_eq!(result.mobile_displacements[1], [-0.2, 0.0, 0.0]);
}

#[test]
fn a_stable_void_donor_move_keeps_the_tracker_identity_at_the_immobile_non_void_destination() {
    // Path P0 -> P1: the stable-path branch marks P0 mobile (S0 non-void, S1 void), while P1 is a
    // stable void-donor node (S0 void, S1 void, S2 particle) and is classified immobile. The identity
    // follows the particle to P1 as in the original, keeping the id space, inverse mapping, and
    // HAS_MOBILE_TRACKER bit consistent after the cycle.
    let mut job = mechanism_job(
        2,
        &[true, true],
        2,
        &["void", "A"],
        &[0.0, 0.0],
        &[1, 0],
        &[1, 0],
        &[0, 0],
        &[0, 1],
        &[[0.2, 0.0, 0.0], [0.0; 3]],
        &[1, 0],
    );
    Arc::make_mut(&mut job.model).energy.defect_background[2] = 1.0e-9;
    let result = run_one_accepted_cycle(job);

    let context = &result.context;
    assert_eq!(
        context.lattice.particles(),
        &[ParticleId::new(0), ParticleId::new(1)]
    );
    assert!(!context.lattice.is_mobile(EnvId::new(1)));
    assert_eq!(context.lattice.mobile_tracker_id(EnvId::new(0)), None);
    assert_eq!(context.lattice.mobile_tracker_id(EnvId::new(1)), Some(0));
    assert_eq!(result.mobile_positions, vec![1]);
    assert_eq!(result.mcs_mobile_mapping.as_deref(), Some([1].as_slice()));
    assert_eq!(context.lattice.mobile_count(), 1);

    let mut owned = 0_u32;
    for environment in 0..2_u32 {
        let env = EnvId::new(environment);
        let has_id = context.lattice.mobile_tracker_id(env).is_some();
        assert_eq!(
            context.lattice.flags_at(env) & HAS_MOBILE_TRACKER != 0,
            has_id,
            "HAS_MOBILE_TRACKER must match live id ownership at env {environment}"
        );
        if has_id {
            owned += 1;
        }
    }
    assert_eq!(owned, context.lattice.mobile_count());
}

#[test]
fn a_void_donor_void_destination_checkpoint_resumes_with_initial_goals_and_live_mapping() {
    let job = void_donor_resume_job();
    let fresh = support::initialize(job.clone());
    let initial_goals = fresh.goals;
    assert_eq!(fresh.lattice.mobile_count(), 1);
    assert_eq!(fresh.mobile_positions(), &[0]);
    drop(fresh);

    let mut context = support::initialize(job.clone());
    let mut engine = KmcEngine::new(
        &mut context,
        KmcOptions {
            frequency_precheck: false,
            jump_logging: false,
            ..KmcOptions::default()
        },
    )
    .expect("the one-way KMC engine constructs");
    let outcome = engine.run_cycle().expect("one accepted void-donor cycle");
    assert_eq!(outcome.kind, CycleOutcome::Accepted);
    assert_eq!(engine.context().lattice.particles()[0].get(), 0);
    assert_eq!(engine.context().lattice.particles()[1].get(), 1);
    assert!(!engine.context().lattice.is_mobile(EnvId::new(1)));
    assert_eq!(engine.context().mobile_positions(), &[1]);
    let goals = engine.goals();

    let directory = support::state::TestDir::new("void-donor-void-destination-resume");
    let snapshot = StateSnapshot {
        phase: StatePhase::Main,
        abort_reason: "cancelled",
        is_final: false,
        wall_time_s: 0.0,
        goals,
        context: engine.context(),
        statistics: engine.statistics(),
    };
    let mut sink = FileStateSink::new(directory.path());
    sink.write(snapshot).expect("the checkpoint writes");
    drop(engine);

    let loaded = FileStateSource::new(directory.path())
        .load_kmc(&job)
        .expect("the checkpoint adapts");
    assert_eq!(loaded.kmc.mobile_positions, vec![1]);
    assert_eq!(loaded.resume.mobile_positions, Some(vec![0]));

    let mut resumed = match SimulationContext::initialize(
        job,
        &ContextOptions {
            resume: Some(loaded.resume),
            ..ContextOptions::default()
        },
        None,
    )
    .expect("the checkpoint context resumes")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("a cancelled checkpoint is not completed"),
    };
    assert_eq!(resumed.lattice.mobile_count(), 1);
    assert_eq!(resumed.goals, initial_goals);

    let resumed_engine = KmcEngine::new(
        &mut resumed,
        KmcOptions {
            frequency_precheck: false,
            jump_logging: false,
            resume: Some(loaded.kmc),
            ..KmcOptions::default()
        },
    )
    .expect("the checkpoint engine resumes");
    assert_eq!(resumed_engine.goals().total, goals.total);
    assert_eq!(resumed_engine.context().mobile_positions(), &[1]);
    assert_eq!(resumed_engine.context().lattice.mobile_count(), 1);
    assert_eq!(
        resumed_engine
            .context()
            .lattice
            .mobile_tracker_id(EnvId::new(0)),
        None
    );
    assert_eq!(
        resumed_engine
            .context()
            .lattice
            .mobile_tracker_id(EnvId::new(1)),
        Some(0)
    );
    assert_eq!(
        resumed_engine.context().lattice.flags_at(EnvId::new(0)) & HAS_MOBILE_TRACKER,
        0
    );
    assert_eq!(
        resumed_engine.context().lattice.flags_at(EnvId::new(1)) & HAS_MOBILE_TRACKER,
        HAS_MOBILE_TRACKER
    );
}

#[test]
fn a_legacy_rule_without_mobile_tracker_order_fails_closed_at_kmc_use() {
    let mut job = mechanism_job(
        5,
        &[true, false, true, false, true],
        3,
        &["void", "O", "Vc"],
        &[0.0, -2.0, 0.0],
        &[1, 0, 1, 0, 2],
        &[1, 0, 1, 0, 2],
        &[0, 1, 0, 1, 0],
        &[2, 0, 1, 0, 1],
        &[
            [0.2, 0.0, 0.0],
            [0.0; 3],
            [0.2, 0.0, 0.0],
            [0.0; 3],
            [-0.4, 0.0, 0.0],
        ],
        &[2, 1, 4, 3, 0],
    );
    Arc::make_mut(&mut job.model).transitions.rules[0].mobile_tracker_order = None;
    let mut context = support::initialize(job);
    let rule = context.job.model.transitions.rules[0].clone();
    let apply_error = EnergyEngine::new(&mut context)
        .apply_state_change(EnvId::new(0), JumpDirectionId::new(0), &rule)
        .expect_err("missing legacy permutation must fail closed");
    assert!(
        apply_error.to_string().contains("mobile_tracker_order")
            && apply_error.to_string().contains("rebuild"),
        "{apply_error}"
    );
    let build_error = KmcEngine::new(&mut context, KmcOptions::default())
        .err()
        .expect("the engine must reject the legacy rule");
    assert!(
        build_error.to_string().contains("mobile_tracker_order")
            && build_error.to_string().contains("rebuild"),
        "{build_error}"
    );
}

#[test]
fn the_byte_fixed_legacy_package_fails_closed_at_kmc_use() {
    let job = support::pre_map();
    assert!(!job.model.transitions.rules.is_empty());
    assert!(
        job.model
            .transitions
            .rules
            .iter()
            .all(|rule| rule.mobile_tracker_order.is_none())
    );
    let mut context = support::initialize(job);
    let build_error = KmcEngine::new(&mut context, KmcOptions::default())
        .err()
        .expect("the legacy package must not start KMC identity tracking");
    assert!(
        build_error.to_string().contains("mobile_tracker_order")
            && build_error.to_string().contains("rebuild"),
        "{build_error}"
    );
}

#[test]
fn malformed_mobile_tracker_orders_fail_closed_before_mutation() {
    let cases: [(Option<Vec<u8>>, &str); 5] = [
        (None, "rebuild"),
        (Some(Vec::new()), "entries"),
        (Some(vec![2, 1, 4, 3]), "entries"),
        (Some(vec![2, 1, 2, 3, 0]), "permutation"),
        (Some(vec![2, 1, 5, 3, 0]), "outside"),
    ];
    for (order, expected) in cases {
        let mut job = mechanism_job(
            5,
            &[true, false, true, false, true],
            3,
            &["void", "O", "Vc"],
            &[0.0, -2.0, 0.0],
            &[1, 0, 1, 0, 2],
            &[1, 0, 1, 0, 2],
            &[0, 1, 0, 1, 0],
            &[2, 0, 1, 0, 1],
            &[
                [0.2, 0.0, 0.0],
                [0.0; 3],
                [0.2, 0.0, 0.0],
                [0.0; 3],
                [-0.4, 0.0, 0.0],
            ],
            &[2, 1, 4, 3, 0],
        );
        Arc::make_mut(&mut job.model).transitions.rules[0].mobile_tracker_order = order;
        let mut context = support::initialize(job);
        let rule = context.job.model.transitions.rules[0].clone();
        let particles_before = context.lattice.particles().to_vec();

        let apply_error = EnergyEngine::new(&mut context)
            .apply_state_change(EnvId::new(0), JumpDirectionId::new(0), &rule)
            .expect_err("a malformed mobile order must fail state application");
        assert!(
            apply_error.to_string().contains("mobile_tracker_order")
                && apply_error.to_string().contains(expected),
            "{expected}: {apply_error}"
        );
        assert_eq!(context.lattice.particles(), particles_before.as_slice());

        let engine_error = KmcEngine::new(&mut context, KmcOptions::default())
            .err()
            .expect("the engine must reject a malformed mobile order");
        assert!(
            engine_error.to_string().contains("mobile_tracker_order")
                && engine_error.to_string().contains(expected),
            "{expected}: {engine_error}"
        );
    }
}

#[test]
fn apply_state_change_uses_the_rule_mobile_permutation_not_the_global_tracker_order() {
    let mut job = mechanism_job(
        5,
        &[true, false, true, false, true],
        3,
        &["void", "O", "Vc"],
        &[0.0, -2.0, 0.0],
        &[1, 0, 1, 0, 2],
        &[1, 0, 1, 0, 2],
        &[0, 1, 0, 1, 0],
        &[2, 0, 1, 0, 1],
        &[
            [0.2, 0.0, 0.0],
            [0.0; 3],
            [0.2, 0.0, 0.0],
            [0.0; 3],
            [-0.4, 0.0, 0.0],
        ],
        &[2, 1, 4, 3, 0],
    );
    let model = Arc::make_mut(&mut job.model);
    model.transitions.rules[0].tracker_order = vec![0, 0, 0, 0, 0];
    let mut context = support::initialize(job);
    let rule = context.job.model.transitions.rules[0].clone();
    EnergyEngine::new(&mut context)
        .apply_state_change(EnvId::new(0), JumpDirectionId::new(0), &rule)
        .expect("the state applies");
    assert_eq!(context.mobile_positions(), &[2, 4, 0]);
    assert_eq!(context.lattice.mobile_tracker_id(EnvId::new(0)), Some(2));
    assert_eq!(context.lattice.mobile_tracker_id(EnvId::new(2)), Some(0));
    assert_eq!(context.lattice.mobile_tracker_id(EnvId::new(4)), Some(1));
}

#[test]
fn two_directions_share_one_rule_with_direction_specific_field_and_spectator_movement() {
    let mut job = mechanism_job(
        5,
        &[true, false, true, false, true],
        3,
        &["void", "O", "Vc"],
        &[0.0, -2.0, 0.0],
        &[1, 0, 1, 0, 2],
        &[1, 0, 1, 0, 2],
        &[0, 1, 0, 1, 0],
        &[2, 0, 1, 0, 1],
        &[
            [0.2, 0.0, 0.0],
            [0.0; 3],
            [0.2, 0.0, 0.0],
            [0.0; 3],
            [-0.4, 0.0, 0.0],
        ],
        &[2, 1, 4, 3, 0],
    );
    let model = Arc::make_mut(&mut job.model);
    model.structure.cell_vectors_ang = [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]];
    model.transitions.directions[0].node_displacements = vec![
        [0.0, 0.0, 0.0],
        [0.2, 0.0, 0.0],
        [0.4, 0.0, 0.0],
        [0.6, 0.0, 0.0],
        [0.8, 0.0, 0.0],
    ];
    let mut second = model.transitions.directions[0].clone();
    second.object_id = "mechanism-direction-y".to_owned();
    second.movement = vec![
        [0.0, 0.2, 0.0],
        [0.0; 3],
        [0.0, 0.3, 0.0],
        [0.0; 3],
        [0.0, -0.5, 0.0],
    ];
    second.node_displacements = vec![
        [0.0, 0.0, 0.0],
        [0.0, 0.2, 0.0],
        [0.0, 0.4, 0.0],
        [0.0, 0.6, 0.0],
        [0.0, 0.8, 0.0],
    ];
    model.transitions.directions.push(second);
    model.transitions.collections[0]
        .direction_ids
        .push(JumpDirectionId::new(1));
    model.counts.direction_count = 2;

    // Field term: endpoint charge change (+2 at node 0 and -2 at node 4) projected on the direction
    // node-displacement geometry. With a 1 Å cubic cell and +x field, direction 0 gives -0.5*scale*(-1.6)
    // and direction 1 is perpendicular (zero), even though both select the same abstract rule.
    job.settings.electric_field_vm = 1.0e7;
    job.settings.electric_field_direction = [1.0, 0.0, 0.0];
    job.seed = seed_with_draw_between(0.0, 0.5);
    let mut ctx = support::initialize(job.clone());
    let rule = ctx.job.model.transitions.rules[0].clone();
    let scale = ctx.field_scale();
    let first = EnergyEngine::new(&mut ctx)
        .transition_energies(EnvId::new(0), JumpDirectionId::new(0), &rule)
        .expect("direction 0 evaluates");
    let second = EnergyEngine::new(&mut ctx)
        .transition_energies(EnvId::new(0), JumpDirectionId::new(1), &rule)
        .expect("direction 1 evaluates");
    assert!((first.field_term - (0.8 * scale)).abs() <= 1e-12 * (1.0 + scale));
    assert_eq!(second.field_term, 0.0);

    // Rotate the field to +y: the same shared rule now has a nonzero term only along direction 1.
    let mut y_job = job.clone();
    y_job.settings.electric_field_direction = [0.0, 1.0, 0.0];
    let mut y_ctx = support::initialize(y_job);
    let y_rule = y_ctx.job.model.transitions.rules[0].clone();
    let y_scale = y_ctx.field_scale();
    let y_first = EnergyEngine::new(&mut y_ctx)
        .transition_energies(EnvId::new(0), JumpDirectionId::new(0), &y_rule)
        .expect("direction 0 evaluates under y field");
    let y_second = EnergyEngine::new(&mut y_ctx)
        .transition_energies(EnvId::new(0), JumpDirectionId::new(1), &y_rule)
        .expect("direction 1 evaluates under y field");
    assert_eq!(y_first.field_term, 0.0);
    assert!((y_second.field_term - (0.8 * y_scale)).abs() <= 1e-12 * (1.0 + y_scale));

    // KMC cycles: both directions resolve the same rule 0, carry their own field term, and record the
    // spectator node's direction movement (node 2) in the mobile tracker displacement.
    for (direction, expected_field_factor, expected_spectator) in [
        (0_u32, 0.8_f64, [0.2_f64, 0.0, 0.0]),
        (1_u32, 0.0_f64, [0.0, 0.3, 0.0]),
    ] {
        let mut run_job = job.clone();
        force_direction(&mut run_job, direction, 0, 1);
        let mut context = support::initialize(run_job);
        let expected_field = expected_field_factor * context.field_scale();
        let mut trace = RecordingTrace::default();
        let mut engine = KmcEngine::new(
            &mut context,
            KmcOptions {
                trace: Some(&mut trace),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        let outcome = engine.run_cycle().expect("cycle");
        let mobile = engine.statistics().mobile().to_vec();
        drop(engine);
        assert_eq!(outcome.kind, CycleOutcome::Accepted);
        assert_eq!(outcome.rule, Some(RuleId::new(0)));
        let energies = trace.entries[0].energies.expect("cycle energies");
        assert!(
            (energies.field_term - expected_field).abs() <= 1e-12 * (1.0 + expected_field.abs())
        );
        assert_eq!(mobile[1], expected_spectator);
    }
}
