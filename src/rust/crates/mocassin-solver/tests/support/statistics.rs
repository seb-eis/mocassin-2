// SPDX-License-Identifier: MIT

//! Helpers for constructing live KMC tracker states for the derived-statistics tests.

use std::sync::Arc;

use mocassin_solver::context::{
    ContextOptions, NormalizationState, ParticleCounters, ResumePhase, ResumeState,
    SimulationContext,
};
use mocassin_solver::kmc::{KmcEngine, KmcOptions, KmcResumeState, LiveTrackerValues};
use mocassin_solver::statistics::{DerivedStatistics, derive_statistics};
use mocassin_types::{JobPackage, ParticleId, SolverJobFlags};

/// A synthetic KMC fixture used to pin the derived-statistics contract.
pub struct StatisticsFixture {
    /// The job; the lattice particle vector must have `lattice_size` x P entries.
    pub job: JobPackage,
    /// The simulated time in seconds.
    pub time_s: f64,
    /// Per-particle counters indexed by compiled particle id.
    pub counters: Vec<ParticleCounters>,
    /// Fractional mobile tracker displacements by live mobile id.
    pub mobile: Vec<[f64; 3]>,
    /// Optional global tracker values; zeroed when absent.
    pub global: Option<Vec<[f64; 3]>>,
    /// Optional static tracker values; zeroed when absent.
    pub static_: Option<Vec<[f64; 3]>>,
    /// Optional live mobile id -> environment mapping; ascending when absent.
    pub mobile_positions: Option<Vec<u32>>,
}

/// Builds a one-cell KMC job with the real populated-model geometry, a chosen lattice, and particle data.
#[must_use]
pub fn job(
    particles: impl AsRef<[u8]>,
    lattice_size: [u32; 3],
    charges: [f64; 4],
    vacancies: [bool; 4],
) -> JobPackage {
    let mut job = super::kmc::minimal_job(&[0, 0, 0]);
    job.lattice.lattice_size = lattice_size;
    job.lattice.particles = particles
        .as_ref()
        .iter()
        .copied()
        .map(ParticleId::new)
        .collect();
    job.settings.temperature_k = 800.0;
    job.settings.electric_field_vm = 1.0e7;
    job.settings.electric_field_direction = [1.0, 0.0, 0.0];
    let model = Arc::make_mut(&mut job.model);
    model.particle.charges = charges.to_vec();
    model.particle.symbols = vec![
        "void".to_owned(),
        "O2-".to_owned(),
        "Li+".to_owned(),
        "Neutral".to_owned(),
    ];
    model.particle.is_vacancy = vacancies.to_vec();
    model.structure.cell_vectors_ang = [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]];
    job
}

/// Derives statistics from a synthetic resumed KMC engine state.
#[must_use]
pub fn derive(fixture: StatisticsFixture) -> DerivedStatistics {
    derive_with_context(fixture).1
}

/// Derives statistics and returns the initialized context alongside them.
#[must_use]
pub fn derive_with_context(fixture: StatisticsFixture) -> (SimulationContext, DerivedStatistics) {
    let StatisticsFixture {
        job,
        time_s,
        counters,
        mobile,
        global,
        static_,
        mobile_positions,
    } = fixture;
    let base = super::initialize(job.clone());
    let pc = base.dimensions.pc() as usize;
    assert_eq!(counters.len(), pc, "counter vector length");
    let ascending = base.mobile_positions().to_vec();
    let mobile_positions = mobile_positions.unwrap_or_else(|| ascending.clone());
    assert_eq!(mobile.len(), ascending.len(), "mobile tracker length");
    let mcs_total = counters
        .iter()
        .map(|counter| counter.success)
        .fold(0_u64, u64::saturating_add);
    let resume = ResumeState {
        phase: ResumePhase::Run,
        model_signature: base.job.model.signature.clone(),
        seed_hash: mocassin_rng::seed_hash(&base.job.seed),
        job_id: base.job.job_id,
        kind: base.job.kind,
        lattice_size: base.job.lattice.lattice_size,
        position_count: base.job.lattice.position_count,
        particle_count: base.dimensions.pc(),
        particles: base.lattice.particles().to_vec(),
        counters: counters.clone(),
        cycles: mcs_total,
        mcs: mcs_total,
        simulated_time_s: time_s,
        normalization: NormalizationState {
            k_fix: base.normalization.k_fix,
            k_auto: base.normalization.k_auto,
            raw_max: base.normalization.raw_max,
            k_norm: base.normalization.k_norm,
        },
        rng_state: base.rng.export_state(),
        state_flags: base.state_flags,
        mobile_positions: Some(ascending),
    };
    let options = ContextOptions {
        resume: Some(resume),
        ..ContextOptions::default()
    };
    let mut context = super::initialize_with(job, &options);
    let global_count = context.trackers.global_tracker_count as usize;
    let static_count = context.trackers.static_tracker_count as usize;
    let global = global.unwrap_or_else(|| vec![[0.0; 3]; global_count]);
    let static_ = static_.unwrap_or_else(|| vec![[0.0; 3]; static_count]);
    assert_eq!(global.len(), global_count, "global tracker length");
    assert_eq!(static_.len(), static_count, "static tracker length");
    let payload = KmcResumeState {
        phase: ResumePhase::Run,
        prerun_goal: 0,
        total_goal: context.goals.total,
        wall_time_s: 0.0,
        mobile_positions,
        trackers: LiveTrackerValues {
            global,
            mobile,
            static_,
        },
        jump_statistics: None,
    };
    let derived = {
        let engine = KmcEngine::new(
            &mut context,
            KmcOptions {
                frequency_precheck: false,
                jump_logging: false,
                resume: Some(payload),
                ..KmcOptions::default()
            },
        )
        .expect("resumed statistics engine");
        derive_statistics(engine.context(), engine.statistics())
    };
    (context, derived)
}

/// Returns one counter with the supplied success count.
#[must_use]
pub fn success(success: u64) -> ParticleCounters {
    ParticleCounters {
        success,
        ..ParticleCounters::default()
    }
}

/// Returns the counter vector with the supplied success counts for indices 0..counts.len().
#[must_use]
pub fn counters(counts: &[u64]) -> Vec<ParticleCounters> {
    let mut values = vec![ParticleCounters::default(); 4];
    for (index, count) in counts.iter().copied().enumerate() {
        values[index] = success(count);
    }
    values
}

/// Ensures the fixture job keeps the KMC kind.
pub fn assert_kmc(job: &JobPackage) {
    assert!(job.settings.flags.contains(SolverJobFlags::KMC_SIMULATION));
}
