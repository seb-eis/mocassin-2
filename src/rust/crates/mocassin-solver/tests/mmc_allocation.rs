// SPDX-License-Identifier: MIT

//! Counting-allocator proof for the 17A MMC `run_cycle` success path.
//!
//! This file is its own test binary so the counting global allocator observes only this test's allocations. The
//! engine is constructed outside the measured region; the measured loop exercises accepted swaps (selection,
//! energy evaluation, commit, pool update, and counters).

use std::alloc::{GlobalAlloc, Layout, System};
use std::hint::black_box;
use std::sync::Mutex;
use std::sync::atomic::{AtomicU64, Ordering};

mod support;

use std::sync::atomic::AtomicBool;

use mocassin_solver::context::{ContextOptions, InitOutcome, SimulationContext};
use mocassin_solver::mmc::{MmcEngine, MmcGoals, MmcOptions, MmcResumePhase, MmcResumeState};

use support::initialize;
use support::kmc::ManualClock;
use support::mmc::{
    NoopMmcProgress, NoopMmcStateSink, fresh_resume, mmc_one_cell, three_site, with_zero_background,
};

struct CountingAllocator;

static ALLOCATIONS: AtomicU64 = AtomicU64::new(0);
static BYTES: AtomicU64 = AtomicU64::new(0);

unsafe impl GlobalAlloc for CountingAllocator {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        ALLOCATIONS.fetch_add(1, Ordering::Relaxed);
        BYTES.fetch_add(layout.size() as u64, Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }

    unsafe fn dealloc(&self, pointer: *mut u8, layout: Layout) {
        unsafe { System.dealloc(pointer, layout) }
    }

    unsafe fn realloc(&self, pointer: *mut u8, layout: Layout, new_size: usize) -> *mut u8 {
        ALLOCATIONS.fetch_add(1, Ordering::Relaxed);
        BYTES.fetch_add(new_size as u64, Ordering::Relaxed);
        unsafe { System.realloc(pointer, layout, new_size) }
    }
}

#[global_allocator]
static GLOBAL: CountingAllocator = CountingAllocator;

static MEASURED_TEST_LOCK: Mutex<()> = Mutex::new(());

fn reset() {
    ALLOCATIONS.store(0, Ordering::Relaxed);
    BYTES.store(0, Ordering::Relaxed);
}

fn counters() -> (u64, u64) {
    (
        ALLOCATIONS.load(Ordering::Relaxed),
        BYTES.load(Ordering::Relaxed),
    )
}

#[test]
fn a_loop_of_accepted_mmc_cycles_allocates_nothing() {
    let _guard = MEASURED_TEST_LOCK.lock().expect("alloc test lock");
    let mut ctx = initialize(with_zero_background(mmc_one_cell(&[2, 0, 1])));
    let mut engine = MmcEngine::new(&mut ctx, MmcOptions::default()).expect("engine");
    let warm = engine.run_cycle().expect("warm-up cycle");
    assert!(warm.delta_energy_ev == Some(0.0));

    reset();
    for _ in 0..1_000 {
        let outcome = engine.run_cycle().expect("cycle");
        black_box(outcome);
    }
    let (allocations, bytes) = counters();
    assert_eq!(
        (allocations, bytes),
        (0, 0),
        "run_cycle allocated on the success path"
    );
    assert_eq!(engine.context().counters.mcs, 1_001);
}

#[test]
fn a_resumed_mmc_run_with_noop_seams_allocates_nothing() {
    let _guard = MEASURED_TEST_LOCK.lock().expect("alloc test lock");
    let job = three_site(false, 0.0, [1, 2, 2], 1000.0, 8);
    let fresh = initialize(job.clone());
    let resume = fresh_resume(&fresh);
    let goals = MmcGoals::for_mmc(
        job.settings.target_mcsp,
        u64::from(fresh.lattice.mobile_count()),
    )
    .expect("goals");
    let mut ctx = match SimulationContext::initialize(
        job,
        &ContextOptions {
            resume: Some(resume),
            ..ContextOptions::default()
        },
        None,
    )
    .expect("resumed context")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("not completed"),
    };
    let mut engine = MmcEngine::new(
        &mut ctx,
        MmcOptions {
            resume: Some(MmcResumeState {
                phase: MmcResumePhase::Run,
                goals,
                wall_time_s: 0.0,
                energy_samples: Vec::new(),
            }),
            ..MmcOptions::default()
        },
    )
    .expect("resumed engine");
    drop(fresh);
    let mut sink = NoopMmcStateSink;
    let mut progress = NoopMmcProgress;
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);

    reset();
    let summary = engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("resumed run");
    let (allocations, bytes) = counters();
    assert_eq!(
        (allocations, bytes),
        (0, 0),
        "the resumed MMC run loop allocated with no-op seams"
    );
    assert!(summary.mcs >= summary.target_mcs);
}

#[test]
fn a_full_mmc_run_with_noop_seams_allocates_nothing() {
    let _guard = MEASURED_TEST_LOCK.lock().expect("alloc test lock");
    let mut ctx = initialize(three_site(false, 0.0, [1, 2, 2], 1000.0, 7));
    let mut engine = MmcEngine::new(&mut ctx, MmcOptions::default()).expect("engine");
    let mut sink = NoopMmcStateSink;
    let mut progress = NoopMmcProgress;
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);

    reset();
    let summary = engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("run");
    let (allocations, bytes) = counters();
    assert_eq!(
        (allocations, bytes),
        (0, 0),
        "the MMC run loop allocated with no-op seams"
    );
    assert!(summary.mcs >= summary.target_mcs);
}
