// SPDX-License-Identifier: MIT

//! KMC live-statistics hook and unchanged-state-write acceptance tests.

mod support;

use std::sync::atomic::AtomicBool;

use mocassin_solver::kmc::{
    KmcEngine, KmcOptions, KmcPhase, KmcProgress, KmcStatisticsSnapshot, KmcSummary, ProgressSink,
};
use mocassin_solver::statistics::{DerivedStatistics, derive_statistics};
use mocassin_types::SolverJobFlags;

use support::initialize;
use support::kmc::{
    ManualClock, NoopStateSink, RecordingStateSink, enable_prerun, force_direction, minimal_job,
    reversible_pair_job, set_flags, set_raw_s1_kt,
};

struct HookProgress {
    progress: Vec<KmcProgress>,
    snapshots: Vec<(KmcProgress, DerivedStatistics)>,
    finished: Option<KmcSummary>,
}

impl HookProgress {
    fn new() -> Self {
        Self {
            progress: Vec::new(),
            snapshots: Vec::new(),
            finished: None,
        }
    }
}

impl ProgressSink for HookProgress {
    fn on_progress(&mut self, progress: &KmcProgress) {
        self.progress.push(*progress);
    }

    fn on_statistics(&mut self, snapshot: KmcStatisticsSnapshot<'_>) {
        let derived = derive_statistics(snapshot.context, snapshot.statistics);
        assert_eq!(derived.time_s, snapshot.context.time_s);
        self.snapshots.push((*snapshot.progress, derived));
    }

    fn on_finish(&mut self, summary: &KmcSummary) {
        self.finished = Some(*summary);
    }
}

#[test]
fn progress_sink_receives_live_context_and_statistics_at_every_progress_boundary() {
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
    .expect("engine");
    let mut sink = NoopStateSink;
    let mut progress = HookProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("run");
    assert_eq!(progress.finished, Some(summary));
    assert!(!progress.progress.is_empty());
    assert_eq!(progress.snapshots.len(), progress.progress.len());
    assert!(
        progress
            .snapshots
            .iter()
            .all(|(_, derived)| !derived.species.is_empty())
    );
    assert!(
        progress
            .snapshots
            .iter()
            .any(|(snapshot, _)| snapshot.phase == KmcPhase::Prerun)
    );
    assert!(
        progress
            .snapshots
            .iter()
            .any(|(snapshot, _)| snapshot.phase == KmcPhase::Main)
    );
    for (_, derived) in &progress.snapshots {
        assert!(derived.species.iter().all(|species| {
            [species.ensemble.tracer_diffusion_m2_s]
                .into_iter()
                .flatten()
                .all(f64::is_finite)
        }));
    }
}

#[test]
fn statistics_hook_does_not_change_state_writes_or_pre_run_reset() {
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
    .expect("engine");
    let mut sink = RecordingStateSink::default();
    let mut progress = HookProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = engine
        .run(&cancel, &mut progress, &mut sink, &clock)
        .expect("run");
    assert_eq!(summary.abort.reason(), "completed");
    assert!(!sink.writes.is_empty());
    assert_eq!(progress.snapshots.len(), progress.progress.len());
    assert!(
        sink.writes
            .windows(2)
            .all(|pair| pair[0].mcs <= pair[1].mcs)
    );

    let mut no_log = reversible_pair_job(1e-16);
    no_log.settings.target_mcsp = 10;
    set_flags(
        &mut no_log,
        SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::NO_JUMP_LOGGING),
    );
    let mut context = initialize(no_log);
    let mut engine = KmcEngine::new(
        &mut context,
        KmcOptions {
            frequency_precheck: false,
            ..KmcOptions::default()
        },
    )
    .expect("no-jump engine");
    let mut sink = NoopStateSink;
    let mut progress = HookProgress::new();
    let cancel = AtomicBool::new(false);
    engine
        .run(&cancel, &mut progress, &mut sink, &ManualClock::default())
        .expect("no-jump run");
    assert!(
        progress
            .snapshots
            .iter()
            .any(|(_, derived)| derived.total.migration_rate_hz.is_some())
    );

    let mut no_save = reversible_pair_job(1e-16);
    no_save.settings.target_mcsp = 10;
    set_flags(
        &mut no_save,
        SolverJobFlags::KMC_SIMULATION.union(SolverJobFlags::NO_SAVING),
    );
    let mut context = initialize(no_save);
    let mut engine = KmcEngine::new(
        &mut context,
        KmcOptions {
            frequency_precheck: false,
            ..KmcOptions::default()
        },
    )
    .expect("no-save engine");
    let mut sink = RecordingStateSink::default();
    let mut progress = HookProgress::new();
    engine
        .run(
            &AtomicBool::new(false),
            &mut progress,
            &mut sink,
            &ManualClock::default(),
        )
        .expect("no-save run");
    assert!(sink.writes.is_empty());
    assert!(!progress.snapshots.is_empty());
}

#[test]
fn derived_statistics_reflect_live_counters_and_mcs_not_global_tracker_counts() {
    let mut job = minimal_job(&[2, 0, 1]);
    force_direction(&mut job, 0, 0, 2);
    set_raw_s1_kt(&mut job, 1e-9);
    let mut context = initialize(job);
    let mut engine = KmcEngine::new(&mut context, KmcOptions::default()).expect("engine");
    let outcome = engine.run_cycle().expect("accepted cycle");
    assert_eq!(outcome.kind, mocassin_solver::kmc::CycleOutcome::Accepted);
    let derived = derive_statistics(engine.context(), engine.statistics());
    let total_mcs: u64 = derived
        .species
        .iter()
        .map(|species| species.ensemble.mcs)
        .sum();
    assert_eq!(total_mcs, engine.context().counters.mcs);
    assert_eq!(derived.species[2].ensemble.mcs, 1);
    let accepted_count: u64 = engine
        .statistics()
        .jump_statistics()
        .expect("jump logging")
        .iter()
        .map(|entry| entry.accepted_count)
        .sum();
    assert!(accepted_count > total_mcs);
}
