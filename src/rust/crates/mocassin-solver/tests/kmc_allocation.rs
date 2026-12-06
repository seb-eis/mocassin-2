// SPDX-License-Identifier: MIT

//! Counting-allocator proof for the Step 16 slice-1 `run_cycle` success path.
//!
//! This file is its own test binary so the counting global allocator observes only this test's allocations. The
//! engine is constructed outside the measured region; the measured loop runs energy-evaluated end-unstable
//! cycles, which exercise selection, path/rule lookup, the exact occupation check, energy evaluation, the
//! histograms, the counters, and time advancement without changing the state.

use std::alloc::{GlobalAlloc, Layout, System};
use std::hint::black_box;
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

mod support;

use mocassin_solver::kmc::{KmcEngine, KmcOptions};

use support::initialize;
use support::kmc::{
    ManualClock, NoopProgress, NoopStateSink, enable_prerun, force_direction, minimal_job,
    reversible_pair_job, set_conf_kt, set_raw_s1_kt,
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

/// The allocator is process-global; serialize the measured tests so their allocations cannot interleave.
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
fn a_loop_of_successful_run_cycle_calls_allocates_nothing() {
    let _guard = MEASURED_TEST_LOCK.lock().expect("alloc test lock");
    let mut job = minimal_job(&[2, 0, 1]);
    force_direction(&mut job, 0, 0, 2);
    set_raw_s1_kt(&mut job, -1.0);

    let mut context = initialize(job);
    let mut engine = KmcEngine::new(&mut context, KmcOptions::default()).expect("engine");
    let _ = engine.run_cycle().expect("warm-up cycle");

    reset();
    for _ in 0..1_000 {
        let outcome = engine.run_cycle().expect("cycle");
        assert_eq!(
            outcome.kind,
            mocassin_solver::kmc::CycleOutcome::EndUnstable
        );
        black_box(outcome);
    }
    let (allocations, bytes) = counters();
    assert_eq!(
        (allocations, bytes),
        (0, 0),
        "run_cycle allocated on the success path"
    );
    assert_eq!(engine.context().counters.cycles, 1_001);

    // The commit path resolves clusters, applies the state, moves trackers, and records histograms. Build the
    // engine outside the measured region and measure the one start-unstable cycle that commits.
    let mut commit_job = minimal_job(&[2, 0, 1]);
    force_direction(&mut commit_job, 0, 0, 2);
    set_conf_kt(&mut commit_job, -2.0);
    let mut commit_context = initialize(commit_job);
    let mut commit_engine =
        KmcEngine::new(&mut commit_context, KmcOptions::default()).expect("commit engine");

    reset();
    let commit_outcome = commit_engine.run_cycle().expect("commit cycle");
    assert_eq!(
        commit_outcome.kind,
        mocassin_solver::kmc::CycleOutcome::StartUnstable
    );
    let (commit_allocations, commit_bytes) = counters();
    assert_eq!(
        (commit_allocations, commit_bytes),
        (0, 0),
        "the commit path allocated"
    );
}

#[test]
fn a_run_loop_to_completion_allocates_nothing() {
    let _guard = MEASURED_TEST_LOCK.lock().expect("alloc test lock");
    let mut job = reversible_pair_job(1e-16);
    enable_prerun(&mut job, 10);
    job.settings.target_mcsp = 100;
    let mut context = initialize(job);
    let mut engine = KmcEngine::new(
        &mut context,
        KmcOptions {
            frequency_precheck: false,
            ..KmcOptions::default()
        },
    )
    .expect("run engine");
    let mut sink = NoopStateSink;
    let mut progress = NoopProgress;
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);

    reset();
    let summary = engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("run");
    let (allocations, bytes) = counters();
    assert_eq!((allocations, bytes), (0, 0), "the run loop allocated");
    assert_eq!(summary.abort, mocassin_solver::kmc::KmcAbort::Completed);
}
