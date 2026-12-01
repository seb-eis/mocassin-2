// SPDX-License-Identifier: MIT

//! Step 15 energy-engine benchmark.
//!
//! Two scenarios share one runner class: the real-writer populated `step-13-populated` model on its native
//! 2×2×2 lattice, and the same model cloned onto a hand-built 10×10×10 lattice. Setup (job cloning and
//! context initialization) is outside the measured region. See Step 15 §10 and `tests/reference/bench/`.

use std::path::Path;

use criterion::{BatchSize, Criterion, criterion_group, criterion_main};
use mocassin_msl::Package;
use mocassin_solver::context::{ContextOptions, InitOutcome, SimulationContext};
use mocassin_solver::energy::EnergyEngine;
use mocassin_types::{InitialLattice, JobPackage, ParticleId, ReaderLimits};
use std::hint::black_box;

fn load(package: &str, file: &str, job_id: u32) -> JobPackage {
    let path = Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../../../tests/contracts/packages")
        .join(package)
        .join(file);
    Package::open_readonly(path, ReaderLimits::default())
        .expect("the fixture opens")
        .load_job(job_id)
        .expect("the fixture job maps")
}

fn populated_2x2x2() -> JobPackage {
    load("step-13-populated", "step-13-populated.msl", 1)
}

fn populated_10x10x10_clone() -> JobPackage {
    let job = load("step-13-populated", "step-13-populated.msl", 1);
    let positions = job.lattice.position_count as usize;
    let particles = vec![ParticleId::new(1); 10 * 10 * 10 * positions];
    JobPackage {
        lattice: InitialLattice {
            signature: "step-15-populated-10x10x10-clone".to_owned(),
            lattice_size: [10, 10, 10],
            position_count: job.lattice.position_count,
            particles,
        },
        ..job
    }
}

fn transition_energy_once(context: &mut SimulationContext) {
    let rule = context.job.model.transitions.rules[0].clone();
    let _ = black_box(EnergyEngine::new(context).transition_energies(
        mocassin_solver::context::EnvId::new(0),
        mocassin_types::JumpDirectionId::new(0),
        &rule,
    ));
}

fn benchmark(criterion: &mut Criterion) {
    let mut group = criterion.benchmark_group("energy");

    let job2 = populated_2x2x2();
    group.bench_function("populated_2x2x2", |bencher| {
        bencher.iter_batched(
            || {
                let ctx =
                    SimulationContext::initialize(job2.clone(), &ContextOptions::default(), None)
                        .expect("init");
                let InitOutcome::Ready(ctx) = ctx else {
                    panic!("completed")
                };
                ctx
            },
            |mut ctx| transition_energy_once(&mut ctx),
            BatchSize::SmallInput,
        );
    });

    let job10 = populated_10x10x10_clone();
    group.bench_function("populated_clone_10x10x10", |bencher| {
        bencher.iter_batched(
            || {
                let ctx =
                    SimulationContext::initialize(job10.clone(), &ContextOptions::default(), None)
                        .expect("init");
                let InitOutcome::Ready(ctx) = ctx else {
                    panic!("completed")
                };
                ctx
            },
            |mut ctx| transition_energy_once(&mut ctx),
            BatchSize::SmallInput,
        );
    });
    group.finish();
}

criterion_group!(benches, benchmark);
criterion_main!(benches);
