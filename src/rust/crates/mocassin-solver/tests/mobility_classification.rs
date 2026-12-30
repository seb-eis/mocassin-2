// SPDX-License-Identifier: MIT

//! Regression tests for the original-equivalent mobile classification and the inert-species contract.

mod support;

use std::sync::Arc;

use mocassin_solver::context::{
    ContextError, ContextOptions, EnvId, ParticleId, SimulationContext,
};
use mocassin_solver::kmc::{
    CycleOutcome, KmcEngine, KmcGoals, KmcOptions, StatePhase, StateSink, StateSnapshot,
};
use mocassin_solver::state::FileStateSink;
use mocassin_solver::statistics::derive_statistics;
use mocassin_state::StateReader;
use mocassin_types::{
    EnergyModel, EnvironmentModel, InitialLattice, JobPackage, JobSettings, JumpCollection,
    JumpCollectionId, JumpDirection, JumpDirectionId, JumpRule, ModelCounts, ParameterizedModel,
    ParticleTable, Position, RuleId, SimulationKind, SimulationModel, SimulationSettings,
    SolverJobFlags, StateCode, StructureModel, TrackerModels, TransitionModel,
};
use support::kmc::centered_kmc_job;
use support::state::TestDir;
use support::{amend1_net10, amend2, initialize, pre_map};

fn state_code(nodes: &[u8]) -> StateCode {
    let mut raw = 0_u64;
    for (node, particle) in nodes.iter().copied().enumerate() {
        raw |= u64::from(particle) << (6 * node as u32);
    }
    StateCode::new(raw)
}

#[allow(clippy::too_many_arguments)]
fn toy_job(
    initial: &[u8],
    direction_start: u32,
    path_positions: [i32; 3],
    state0: &[u8],
    state2: &[u8],
    jump_position: u32,
    jump_particle: u8,
) -> JobPackage {
    let positions = 4_usize;
    let particles = 4_usize;
    let positions_vec: Vec<Position> = (0..positions)
        .map(|index| Position {
            vector4: [0, 0, 0, index as i32],
            site_index: index as u32,
            stable: index != 1,
            allowed_mask: 0b1110,
            fractional: None,
        })
        .collect();
    let environments: Vec<EnvironmentModel> = (0..positions)
        .map(|_| EnvironmentModel {
            selection_particle_mask: 0b1110,
            pairs: Vec::new(),
            clusters: Vec::new(),
            update_particle_ids: vec![1, 2, 3],
        })
        .collect();
    let direction = JumpDirection {
        object_id: "mobility-direction".to_owned(),
        position_id: direction_start,
        collection_id: JumpCollectionId::new(0),
        path: path_positions
            .iter()
            .map(|position| [0, 0, 0, *position])
            .collect(),
        movement: vec![[0.0; 3]; 3],
        path_vector: [0.0; 3],
        length: 0.0,
        is_inverse: false,
        node_displacements: Vec::new(),
    };
    let rule = JumpRule {
        rule_id: RuleId::new(0),
        collection_id: JumpCollectionId::new(0),
        state0: state_code(state0),
        state1: state_code(&[0, 1, 0]),
        state2: state_code(state2),
        frequency_hz: 1.0e13,
        static_correction: None,
        tracker_order: vec![0xFF; 3],
        mobile_tracker_order: Some(vec![2, 1, 0]),
    };
    let static_trackers_per_cell = (positions * (particles - 1)) as u32;
    let mut jump_count = vec![0_u32; positions * particles];
    jump_count[jump_position as usize * particles + jump_particle as usize] = 1;
    let mut jump_offsets = vec![0_u32; jump_count.len() + 1];
    for (index, count) in jump_count.iter().copied().enumerate() {
        jump_offsets[index + 1] = jump_offsets[index] + count;
    }
    let mut defect_background = vec![0.0; positions * particles];
    // A tiny positive S1 energy keeps the barrier above zero so an accepted cycle is a real state advance.
    defect_background[particles + 1] = 1.0e-12;
    let model = ParameterizedModel {
        format_version: 1,
        signature: "a".repeat(64),
        model_signature: "b".repeat(64),
        symmetry_contract_version: "symmetry-1".to_owned(),
        space_group_data_version: "toy".to_owned(),
        space_group_data_sha256: "0".repeat(64),
        particle: ParticleTable {
            charges: vec![0.0, -2.0, 2.0, 0.0],
            symbols: vec![
                "void".to_owned(),
                "O".to_owned(),
                "Li".to_owned(),
                "H".to_owned(),
            ],
            is_vacancy: vec![false; particles],
        },
        structure: StructureModel {
            cell_vectors_ang: [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]],
            positions: positions_vec,
            site_count: positions as u32,
            environments,
            interaction_range: [1, 1, 1, 0],
            static_trackers_per_cell,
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
                transition_id: "mobility".to_owned(),
                mobile_particle_mask: 0b110,
                rule_ids: vec![RuleId::new(0)],
                direction_ids: vec![JumpDirectionId::new(0)],
            }],
            directions: vec![direction],
            rules: vec![rule],
            jump_count,
            jump_offsets,
            jump_mapping: vec![0],
            static_tracker_mapping: vec![-1; positions * particles],
            global_tracker_mapping: vec![-1; particles],
        },
        simulations: vec![SimulationModel {
            id: "mobility-simulation".to_owned(),
            kind: SimulationKind::Kmc,
            jump_collection_ids: vec![0],
            default_settings: SimulationSettings {
                temperature_k: 1000.0,
                target_mcsp: 10,
                write_out_count: 0,
                pre_run_mcsp: 2,
                time_limit_s: None,
                min_success_rate: None,
                electric_field_vm: 0.0,
                electric_field_direction: [1.0, 0.0, 0.0],
                normalization_energy_ev: None,
                max_attempt_frequency_hz: Some(1.0e13),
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
            particle_count: particles as u32,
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
            static_trackers_per_cell,
        },
    };
    JobPackage {
        job_id: 1,
        kind: SimulationKind::Kmc,
        model: Arc::new(model),
        lattice: InitialLattice {
            signature: "mobility-lattice".to_owned(),
            lattice_size: [1, 1, 1],
            position_count: positions as u32,
            particles: initial.iter().copied().map(ParticleId::new).collect(),
        },
        settings: JobSettings {
            simulation_index: 0,
            temperature_k: 1000.0,
            target_mcsp: 10,
            write_out_count: 0,
            pre_run_mcsp: 2,
            time_limit_s: None,
            min_success_rate: None,
            electric_field_vm: 0.0,
            electric_field_direction: [1.0, 0.0, 0.0],
            normalization_energy_ev: None,
            max_attempt_frequency_hz: Some(1.0e13),
            break_tolerance: None,
            break_sample_length_mcsp: None,
            break_sample_interval_mcsp: None,
            result_sample_mcsp: None,
            flags: SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::USE_PRERUN),
        },
        seed: [7; 32],
        optimizers: Vec::new(),
        extensions: Vec::new(),
        instruction: None,
        doping_info: String::new(),
    }
}

fn inert_of_path_job() -> JobPackage {
    // P0=O, P1=void, P2=Li, P3=H (P3 is a non-void inert position absent from every active path).
    toy_job(&[2, 0, 1, 3], 0, [0, 1, 2], &[2, 0, 1], &[1, 0, 2], 0, 2)
}

fn passive_on_path_job() -> JobPackage {
    // P0=H is a passive species on a stable path node (no rule selects it), P2=O is selectable.
    toy_job(&[3, 0, 1, 0], 2, [2, 1, 0], &[1, 0, 2], &[2, 0, 1], 2, 1)
}

fn mmc_unchanged_end_job() -> JobPackage {
    let mut job = toy_job(&[1, 2, 0, 0], 0, [0, 1, 2], &[1, 2, 0], &[2, 2, 0], 0, 1);
    job.kind = SimulationKind::Mmc;
    job.settings.flags = SolverJobFlags::MMC_SIMULATION;
    job.settings.pre_run_mcsp = 0;
    let model = Arc::make_mut(&mut job.model);
    model.simulations[0].kind = SimulationKind::Mmc;
    model.transitions.collections[0].kind = SimulationKind::Mmc;
    model.transitions.rules[0].state1 = StateCode::new(0);
    job
}

fn translated_mmc_end_job(with_fractional: bool, with_displacements: bool) -> JobPackage {
    let mut job = mmc_unchanged_end_job();
    let model = Arc::make_mut(&mut job.model);
    let fractionals = [
        [0.0, 0.0, 0.0],
        [0.25, 0.0, 0.0],
        [0.5, 0.0, 0.0],
        [0.75, 0.0, 0.0],
    ];
    for (position, fractional) in model.structure.positions.iter_mut().zip(fractionals) {
        position.fractional = with_fractional.then_some(fractional);
    }
    if with_displacements {
        model.transitions.directions[0].node_displacements =
            vec![[0.0, 0.0, 0.0], [0.25, 0.0, 0.0], [0.5, 0.0, 0.0]];
    } else {
        model.transitions.directions[0].node_displacements.clear();
    }
    let particles = model.counts.particle_count as usize;
    let positions = model.counts.position_count as usize;
    let mut jump_count = vec![0_u32; positions * particles];
    jump_count[3 * particles + 1] = 1; // cross-bucket start P3 for particle 1
    jump_count[1] = 1; // representative start P0 for particle 1
    let mut jump_offsets = vec![0_u32; jump_count.len() + 1];
    for (index, count) in jump_count.iter().copied().enumerate() {
        jump_offsets[index + 1] = jump_offsets[index] + count;
    }
    model.transitions.jump_count = jump_count;
    model.transitions.jump_offsets = jump_offsets;
    model.transitions.jump_mapping = vec![0, 0];
    job
}

fn translated_kmc_job(with_fractional: bool) -> JobPackage {
    let mut job = toy_job(&[1, 0, 0, 2], 0, [0, 2, 0], &[1, 0, 0], &[2, 0, 0], 0, 1);
    let model = Arc::make_mut(&mut job.model);
    model.transitions.rules[0].state1 = state_code(&[0, 2, 0]);
    let fractionals = [
        [0.0, 0.0, 0.0],
        [0.5, 0.0, 0.0],
        [0.25, 0.0, 0.0],
        [0.75, 0.0, 0.0],
    ];
    for (position, fractional) in model.structure.positions.iter_mut().zip(fractionals) {
        position.fractional = with_fractional.then_some(fractional);
    }
    model.transitions.directions[0].node_displacements = vec![[0.0; 3], [0.25, 0.0, 0.0], [0.0; 3]];
    let particles = model.counts.particle_count as usize;
    let mut jump_count = vec![0_u32; 4 * particles];
    jump_count[particles + 1] = 1; // cross-bucket start P1 for particle 1
    jump_count[1] = 1; // representative start P0 for particle 1
    let mut jump_offsets = vec![0_u32; jump_count.len() + 1];
    for (index, count) in jump_count.iter().copied().enumerate() {
        jump_offsets[index + 1] = jump_offsets[index] + count;
    }
    model.transitions.jump_count = jump_count;
    model.transitions.jump_offsets = jump_offsets;
    model.transitions.jump_mapping = vec![0, 0];
    job
}

fn assert_mobility_failure(job: JobPackage, expected: &[&str]) {
    let error = SimulationContext::initialize(job, &ContextOptions::default(), None)
        .expect_err("the job must fail closed with a mobility classification error");
    assert!(
        matches!(
            &error,
            ContextError::InvalidInput {
                what: "mobility classification",
                ..
            }
        ),
        "{error:?}"
    );
    let text = error.to_string();
    assert!(text.contains("rebuild"), "{text}");
    for needle in expected {
        assert!(text.contains(needle), "expected `{needle}` in `{text}`");
    }
}

fn heterogeneous_rule_kmc_job(with_fractional: bool) -> JobPackage {
    let mut job = translated_kmc_job(with_fractional);
    let model = Arc::make_mut(&mut job.model);
    let mut second = model.transitions.rules[0].clone();
    second.rule_id = RuleId::new(1);
    second.state1 = StateCode::new(0);
    model.transitions.rules.push(second);
    model.transitions.collections[0]
        .rule_ids
        .push(RuleId::new(1));
    model.counts.rule_count = 2;
    job
}

#[test]
fn multi_rule_collection_accumulates_node_use_across_rules() {
    let context = initialize(heterogeneous_rule_kmc_job(true));
    assert!(
        context.lattice.is_mobile_particle(3, ParticleId::new(2)),
        "the earlier rule's translated node classification survives a later rule that does not use node 1"
    );
    assert_eq!(context.lattice.mobile_count(), 2);
    assert_eq!(context.mobile_positions(), &[0, 3]);

    assert_mobility_failure(heterogeneous_rule_kmc_job(false), &["fractional"]);
}

#[test]
fn fail_closed_reports_each_translation_geometry_failure() {
    let mut missing_displacements = translated_kmc_job(true);
    Arc::make_mut(&mut missing_displacements.model)
        .transitions
        .directions[0]
        .node_displacements
        .clear();
    assert_mobility_failure(missing_displacements, &["node_displacements"]);

    let mut incomplete_fractional = translated_kmc_job(true);
    Arc::make_mut(&mut incomplete_fractional.model)
        .structure
        .positions[0]
        .fractional = None;
    assert_mobility_failure(incomplete_fractional, &["incomplete"]);

    let mut non_finite_displacement = translated_kmc_job(true);
    Arc::make_mut(&mut non_finite_displacement.model)
        .transitions
        .directions[0]
        .node_displacements[1] = [f64::NAN, 0.0, 0.0];
    assert_mobility_failure(non_finite_displacement, &["not finite"]);

    let mut non_finite_fractional = translated_kmc_job(true);
    Arc::make_mut(&mut non_finite_fractional.model)
        .structure
        .positions[1]
        .fractional = Some([f64::INFINITY, 0.0, 0.0]);
    assert_mobility_failure(non_finite_fractional, &["not finite"]);

    let mut ambiguous = translated_kmc_job(true);
    Arc::make_mut(&mut ambiguous.model).structure.positions[2].fractional = Some([0.75, 0.0, 0.0]);
    assert_mobility_failure(ambiguous, &["multiple"]);

    let mut unmatched = translated_kmc_job(true);
    Arc::make_mut(&mut unmatched.model).transitions.directions[0].node_displacements[1] =
        [0.125, 0.0, 0.0];
    assert_mobility_failure(unmatched, &["no P1 position matches"]);
}

#[test]
fn inconsistent_finite_node_displacements_fail_closed_even_when_they_match_a_position() {
    for displacement in [[0.0, 0.0, 0.0], [0.5, 0.0, 0.0]] {
        let mut job = translated_kmc_job(true);
        Arc::make_mut(&mut job.model).transitions.directions[0].node_displacements[1] =
            displacement;
        assert_mobility_failure(job, &["node_displacements", "inconsistent"]);
    }
}

#[test]
fn mmc_cross_bucket_unchanged_end_translation_marks_the_translated_end_node() {
    let context = initialize(translated_mmc_end_job(true, true));
    assert!(
        context.lattice.is_mobile_particle(0, ParticleId::new(2)),
        "the cross-bucket start P3 translates the unchanged end P1 onto P0"
    );
    assert!(
        context.lattice.is_mobile_particle(1, ParticleId::new(2)),
        "the representative end P1 stays mobile"
    );
    assert!(context.lattice.is_mobile_particle(0, ParticleId::new(1)));
    assert!(!context.lattice.is_mobile_particle(1, ParticleId::new(1)));
    assert_eq!(context.lattice.mobile_count(), 2);
}

#[test]
fn mmc_cross_bucket_end_translation_geometry_failures_are_closed() {
    assert_mobility_failure(translated_mmc_end_job(false, true), &["fractional"]);
    assert_mobility_failure(translated_mmc_end_job(true, false), &["node_displacements"]);
}

#[test]
fn kmc_multi_node_cross_bucket_path_resolution_translates_every_node() {
    let context = initialize(translated_kmc_job(true));
    let direction = &context.job.model.transitions.directions[0];
    let selected = context.dimensions.cell_env(0, 1);
    let mut path = [EnvId::new(0); 10];
    assert_eq!(context.resolve_path(selected, direction, &mut path), 3);
    assert_eq!(
        &path[..3],
        &[
            context.dimensions.cell_env(0, 1),
            context.dimensions.cell_env(0, 3),
            context.dimensions.cell_env(0, 1),
        ]
    );

    let representative = context.dimensions.cell_env(0, 0);
    assert_eq!(
        context.resolve_path(representative, direction, &mut path),
        3
    );
    assert_eq!(
        &path[..3],
        &[
            context.dimensions.cell_env(0, 0),
            context.dimensions.cell_env(0, 2),
            context.dimensions.cell_env(0, 0),
        ]
    );
}

#[test]
fn kmc_transition_node_marks_only_the_s1_particle_at_an_unstable_position() {
    let context = initialize(inert_of_path_job());
    assert!(
        context.lattice.is_mobile_particle(1, ParticleId::new(1)),
        "the transition node's S1 particle is mobile"
    );
    assert!(
        !context.lattice.is_mobile_particle(1, ParticleId::new(2)),
        "the S1 branch must not mark unrelated particles"
    );
    assert!(!context.lattice.is_mobile_particle(1, ParticleId::new(3)));
}

#[test]
fn mmc_unchanged_node_one_marks_the_end_particle_at_the_end_position() {
    let context = initialize(mmc_unchanged_end_job());
    assert!(
        context.lattice.is_mobile_particle(0, ParticleId::new(1)),
        "the changed node-0 particle is mobile at the start"
    );
    assert!(!context.lattice.is_mobile_particle(0, ParticleId::new(2)));
    assert!(
        context.lattice.is_mobile_particle(1, ParticleId::new(2)),
        "the unchanged node-1 particle is mobile at the end position"
    );
    assert!(!context.lattice.is_mobile_particle(1, ParticleId::new(1)));
    assert_eq!(context.lattice.mobile_count(), 2);
}

#[test]
fn centered_fractional_translation_marks_the_translated_path_node() {
    let context = initialize(translated_kmc_job(true));
    assert!(
        context.lattice.is_mobile_particle(2, ParticleId::new(2)),
        "the representative path node carries the S1 particle"
    );
    assert!(
        context.lattice.is_mobile_particle(3, ParticleId::new(2)),
        "the cross-bucket start's translated path node carries the S1 particle"
    );
    assert!(
        !context.lattice.is_mobile_particle(3, ParticleId::new(1)),
        "the translated transition node must not acquire the all-particle stable mask"
    );
    assert_eq!(context.lattice.mobile_count(), 2);
    assert_eq!(context.mobile_positions(), &[0, 3]);
}

#[test]
fn legacy_cross_bucket_package_without_fractional_fails_closed() {
    for job in [translated_kmc_job(false), {
        let mut centered = centered_kmc_job();
        for position in &mut Arc::make_mut(&mut centered.model).structure.positions {
            position.fractional = None;
        }
        centered
    }] {
        let error = SimulationContext::initialize(job, &ContextOptions::default(), None)
            .expect_err("a cross-bucket classification without fractional must fail closed");
        assert!(
            matches!(
                &error,
                ContextError::InvalidInput {
                    what: "mobility classification",
                    ..
                }
            ),
            "{error:?}"
        );
        let text = error.to_string();
        assert!(text.contains("fractional"), "{text}");
        assert!(text.contains("rebuild"), "{text}");
    }
}

#[test]
fn legacy_fixtures_without_cross_bucket_classification_dependencies_still_initialize() {
    for job in [amend1_net10(), amend2(), pre_map()] {
        let context = initialize(job);
        assert!(
            context.lattice.mobile_count() > 0,
            "the legacy fixture still classifies its mobile environments"
        );
    }
}

#[test]
fn inert_non_void_species_is_immobile_and_excluded_from_goals_trackers_and_state_statistics() {
    let mut context = initialize(inert_of_path_job());
    assert_eq!(
        context.lattice.mobile_count(),
        2,
        "P0 particle2 and P2 particle1 are mobile; P3 H is immobile"
    );
    assert_eq!(context.mobile_positions(), &[0, 2]);
    assert_eq!(
        context
            .lattice
            .mobile_tracker_id(mocassin_solver::context::EnvId::new(0)),
        Some(0)
    );
    assert_eq!(
        context
            .lattice
            .mobile_tracker_id(mocassin_solver::context::EnvId::new(2)),
        Some(1)
    );
    assert_eq!(
        context
            .lattice
            .mobile_tracker_id(mocassin_solver::context::EnvId::new(3)),
        None
    );
    assert!(
        !context
            .lattice
            .is_mobile(mocassin_solver::context::EnvId::new(3))
    );
    assert!(!context.lattice.is_mobile_particle(3, ParticleId::new(3)));
    assert_eq!(
        context.goals,
        mocassin_solver::context::Goals {
            prerun: 4,
            main: 20,
            total: 100,
            cycles_per_block: 1,
        }
    );
    assert_eq!(context.pools.member_count(), 1);

    let mut engine = KmcEngine::new(
        &mut context,
        KmcOptions {
            frequency_precheck: false,
            jump_logging: true,
            ..KmcOptions::default()
        },
    )
    .expect("the toy KMC engine constructs");
    let outcome = engine.run_cycle().expect("the toy cycle runs");
    assert_eq!(outcome.kind, CycleOutcome::Accepted);
    assert_eq!(engine.context().lattice.particles()[3], ParticleId::new(3));

    let snapshot = StateSnapshot {
        phase: StatePhase::Main,
        abort_reason: "running",
        is_final: false,
        wall_time_s: 0.0,
        goals: KmcGoals {
            pre_run: 4,
            main_base: 20,
            initial_total: 100,
            total: 100,
            cycles_per_block: 1,
        },
        context: engine.context(),
        statistics: engine.statistics(),
    };
    let derived = derive_statistics(engine.context(), engine.statistics());
    assert_eq!(derived.species[1].ensemble.tracked_count, 1);
    assert_eq!(derived.species[2].ensemble.tracked_count, 1);
    assert_eq!(
        derived.species[3].ensemble.tracked_count, 0,
        "an inert non-void species has no mobile tracker"
    );
    assert_eq!(derived.total.tracked_count, 2);

    let directory = TestDir::new("inert-mobile-state");
    let mut sink = FileStateSink::new(directory.path());
    sink.write(snapshot).expect("the state writes");
    let state = StateReader::new()
        .read_path(&directory.path().join("run.mcs"))
        .expect("the subset mobileMapping is accepted");
    assert_eq!(state.metadata.tracker_counts.mobile, 2);
    let mapping = state.mobile_mapping.expect("mobile mapping");
    assert_eq!(mapping.len(), 2);
    assert!(mapping.contains(&0) && mapping.contains(&2));
    assert!(!mapping.contains(&3));
    assert_eq!(state.mobile_trackers.expect("mobile trackers").len(), 2);
}

#[test]
fn passive_path_species_is_mobile_and_tracked_but_not_selectable() {
    let context = initialize(passive_on_path_job());
    assert_eq!(context.lattice.mobile_count(), 2);
    assert_eq!(context.mobile_positions(), &[0, 2]);
    assert_eq!(
        context
            .lattice
            .mobile_tracker_id(mocassin_solver::context::EnvId::new(0)),
        Some(0),
        "the passive H on the stable path node is tracked"
    );
    assert!(
        context
            .lattice
            .is_mobile(mocassin_solver::context::EnvId::new(0))
    );
    let member = &context.pools.pools[0].members;
    assert_eq!(member.len(), 1);
    assert_eq!(member[0].env, mocassin_solver::context::EnvId::new(2));
    assert_eq!(member[0].particle, ParticleId::new(1));
}

#[test]
fn inert_species_at_a_stable_path_node_is_mobile_by_the_state_code_branch() {
    let job = passive_on_path_job();
    assert!(
        job.model.transitions.rules.iter().all(|rule| {
            (0..3).all(|node| {
                rule.state0.node(node) != 3
                    && rule.state1.node(node) != 3
                    && rule.state2.node(node) != 3
            })
        }),
        "H particle 3 is inert: it appears in no rule state code"
    );
    let context = initialize(job);
    assert!(
        context.lattice.is_mobile_particle(0, ParticleId::new(3)),
        "the stable-path state-code branch marks every non-void particle at P0 mobile"
    );
    assert_eq!(context.lattice.mobile_count(), 2);
    assert_eq!(context.mobile_positions(), &[0, 2]);
}

#[test]
fn is_mobile_particle_rejects_out_of_range_particle_indices_without_shifting() {
    let context = initialize(inert_of_path_job());
    assert!(!context.lattice.is_mobile_particle(0, ParticleId::new(64)));
    assert!(
        !context
            .lattice
            .is_mobile_particle(0, ParticleId::new(u8::MAX))
    );
}
