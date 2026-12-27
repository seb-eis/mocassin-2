// SPDX-License-Identifier: MIT

//! KMC extension hook integration tests (spec 19C).

mod support;

use std::cell::RefCell;
use std::path::PathBuf;
use std::rc::Rc;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use mocassin_extension::{
    Extension, ExtensionCycleFacts, ExtensionError, ExtensionHost, ExtensionJobMetadata,
    ExtensionRunner, ExtensionSession, ExtensionSimulationKind,
};
use mocassin_rng::seed_hash;
use mocassin_solver::context::{
    ContextOptions, InitOutcome, NormalizationState, ResumePhase, ResumeState, SimulationContext,
};
use mocassin_solver::kmc::{
    JumpHistogram, JumpStatistics, KmcAbort, KmcEngine, KmcError, KmcOptions, KmcProgress,
    KmcResumeState, KmcSummary, LiveTrackerValues, ProgressSink, StatePhase, StateSink,
    StateSinkError, StateSnapshot,
};
use mocassin_types::{ExitCode, JobPackage, SolverJobFlags};

use support::initialize;
use support::kmc::{
    FailOn, FailingStateSink, ManualClock, RecordingProgress, RecordingStateSink, StepClock,
    enable_prerun, force_direction, minimal_job, reversible_pair_job, set_raw_s1_kt,
};

fn metadata(job: &JobPackage) -> ExtensionJobMetadata {
    ExtensionJobMetadata::new(
        job.job_id,
        ExtensionSimulationKind::Kmc,
        job.model.signature.clone(),
        job.settings.temperature_k,
        job.settings.break_tolerance.unwrap_or(0.0),
        job.settings.target_mcsp,
        seed_hash(&job.seed),
        PathBuf::from("/safe/shard"),
        format!("{:04}", job.job_id),
    )
}

struct TestExtension {
    name: String,
    events: Rc<RefCell<Vec<String>>>,
    fail: Option<&'static str>,
    panic: Option<&'static str>,
    probe_host: bool,
    mmc_probe: bool,
    request_save: bool,
    request_save_initialize: bool,
    request_save_every_cycle_until: u64,
    requested_save: bool,
    cancel_after_first: Option<Arc<AtomicBool>>,
    fail_finalize: bool,
}

impl TestExtension {
    fn new(name: &str, events: &Rc<RefCell<Vec<String>>>) -> Self {
        Self {
            name: name.to_owned(),
            events: Rc::clone(events),
            fail: None,
            panic: None,
            probe_host: false,
            mmc_probe: false,
            request_save: false,
            request_save_initialize: false,
            request_save_every_cycle_until: 0,
            requested_save: false,
            cancel_after_first: None,
            fail_finalize: false,
        }
    }

    fn record(&self, event: impl Into<String>) {
        self.events.borrow_mut().push(event.into());
    }
}

impl Extension for TestExtension {
    fn name(&self) -> &str {
        &self.name
    }
    fn version(&self) -> &str {
        "1.0"
    }
    fn initialize(
        &mut self,
        host: &mut ExtensionHost<'_>,
        config: &[u8],
    ) -> Result<(), ExtensionError> {
        self.record(format!("{}.initialize", self.name));
        if self.probe_host {
            let meta = host.job_metadata();
            let state = host.state();
            let dims = host.lattice_dimensions();
            let particle = host.particle_at(0);
            let facts = host.cycle_facts();
            self.record(format!(
                "meta:job={} kind={:?} model={} temp={} break={} target={} seed={} shard={} prefix={} config={} dims={:?} env={} particles={} particle0={:?} state_phase={:?} state_cycles={} state_mcs={} facts_outcome={:?} facts_cycles={} facts_mcs={}",
                meta.job_id,
                meta.kind,
                meta.model_signature,
                meta.temperature_k,
                meta.break_tolerance,
                meta.target_mcsp,
                meta.seed_hash,
                meta.shard_dir.display(),
                meta.job_prefix,
                String::from_utf8_lossy(config),
                dims,
                host.environment_count(),
                host.particle_count(),
                particle,
                state.phase,
                state.cycles,
                state.mcs,
                facts.outcome,
                facts.cycles,
                facts.mcs
            ));
        }
        if self.mmc_probe {
            let scale = host.set_acceptance_scale(0.5);
            let owns = host.owns_completion(true);
            let complete = host.request_completion();
            self.record(format!(
                "mmc:scale={scale:?} owns={owns:?} complete={complete:?}"
            ));
        }
        if self.request_save_initialize {
            let result = host.request_state_save();
            self.record(format!("save:{result:?}"));
        }
        if self.fail == Some("initialize") {
            self.record(format!("{}.fail:initialize", self.name));
            return Err(ExtensionError::hook(&self.name, "initialize", "requested"));
        }
        if self.panic == Some("initialize") {
            self.record(format!("{}.panic:initialize", self.name));
            panic!("boom initialize");
        }
        Ok(())
    }

    fn before_cycle(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        let _ = host;
        self.record(format!("{}.before_cycle", self.name));
        if self.fail == Some("before_cycle") {
            self.record(format!("{}.fail:before_cycle", self.name));
            return Err(ExtensionError::hook(
                &self.name,
                "before_cycle",
                "requested",
            ));
        }
        if self.panic == Some("before_cycle") {
            self.record(format!("{}.panic:before_cycle", self.name));
            panic!("boom before_cycle");
        }
        Ok(())
    }

    fn after_cycle(
        &mut self,
        host: &mut ExtensionHost<'_>,
        facts: &ExtensionCycleFacts,
    ) -> Result<(), ExtensionError> {
        self.record(format!(
            "{}.after_cycle:outcome={:?}:cycles={}:mcs={}:delta={}:has_delta={}",
            self.name,
            facts.outcome,
            facts.cycles,
            facts.mcs,
            facts.delta_energy_ev,
            facts.has_delta_energy
        ));
        if self.request_save_every_cycle_until > 0
            && facts.cycles <= self.request_save_every_cycle_until
        {
            let result = host.request_state_save();
            self.record(format!("save:{result:?}"));
        } else if self.request_save && !self.requested_save {
            self.requested_save = true;
            let result = host.request_state_save();
            self.record(format!("save:{result:?}"));
        }
        if let Some(cancel) = &self.cancel_after_first {
            cancel.store(true, Ordering::SeqCst);
        }
        if self.fail == Some("after_cycle") {
            self.record(format!("{}.fail:after_cycle", self.name));
            return Err(ExtensionError::hook(&self.name, "after_cycle", "requested"));
        }
        if self.panic == Some("after_cycle") {
            self.record(format!("{}.panic:after_cycle", self.name));
            panic!("boom after_cycle");
        }
        Ok(())
    }

    fn before_block(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        let _ = host;
        self.record(format!("{}.before_block", self.name));
        if self.fail == Some("before_block") {
            self.record(format!("{}.fail:before_block", self.name));
            return Err(ExtensionError::hook(
                &self.name,
                "before_block",
                "requested",
            ));
        }
        if self.panic == Some("before_block") {
            self.record(format!("{}.panic:before_block", self.name));
            panic!("boom before_block");
        }
        Ok(())
    }

    fn after_block(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        let _ = host;
        self.record(format!("{}.after_block", self.name));
        if self.fail == Some("after_block") {
            self.record(format!("{}.fail:after_block", self.name));
            return Err(ExtensionError::hook(&self.name, "after_block", "requested"));
        }
        if self.panic == Some("after_block") {
            self.record(format!("{}.panic:after_block", self.name));
            panic!("boom after_block");
        }
        Ok(())
    }

    fn finalize(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        let state = host.state();
        self.record(format!(
            "{}.finalize:phase={:?}:cycles={}:mcs={}",
            self.name, state.phase, state.cycles, state.mcs
        ));
        if self.fail == Some("finalize") || self.fail_finalize {
            self.record(format!("{}.fail:finalize", self.name));
            return Err(ExtensionError::hook(&self.name, "finalize", "requested"));
        }
        if self.panic == Some("finalize") {
            self.record(format!("{}.panic:finalize", self.name));
            panic!("boom finalize");
        }
        Ok(())
    }
}

struct EventSink {
    events: Rc<RefCell<Vec<String>>>,
}

impl StateSink for EventSink {
    fn write(&mut self, snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError> {
        self.events.borrow_mut().push(format!(
            "sink:{:?}:{}:final={}",
            snapshot.phase, snapshot.abort_reason, snapshot.is_final
        ));
        Ok(())
    }
}

struct EventProgress {
    events: Rc<RefCell<Vec<String>>>,
    entries: usize,
    cancel: Option<Arc<AtomicBool>>,
    cancel_at: Option<usize>,
}

impl EventProgress {
    fn new(events: &Rc<RefCell<Vec<String>>>) -> Self {
        Self {
            events: Rc::clone(events),
            entries: 0,
            cancel: None,
            cancel_at: None,
        }
    }
}

impl ProgressSink for EventProgress {
    fn on_progress(&mut self, progress: &KmcProgress) {
        self.entries += 1;
        self.events.borrow_mut().push(format!(
            "progress:{:?}:{}:mcs={}",
            progress.phase, self.entries, progress.mcs
        ));
        if let (Some(cancel), Some(cancel_at)) = (&self.cancel, self.cancel_at)
            && self.entries == cancel_at
        {
            cancel.store(true, Ordering::SeqCst);
        }
    }

    fn on_finish(&mut self, summary: &KmcSummary) {
        self.events
            .borrow_mut()
            .push(format!("finish:{:?}", summary.abort));
    }
}

fn assert_finalize_before_error_state(
    events: &Rc<RefCell<Vec<String>>>,
    name: &str,
    error_state: &str,
) {
    let log = events.borrow();
    let finalize = log
        .iter()
        .position(|event| event.starts_with(&format!("{name}.finalize:")))
        .expect("finalize hook");
    let failure = log
        .iter()
        .position(|event| event == &format!("{name}.fail:finalize"))
        .expect("finalize failure");
    let error_state_index = log
        .iter()
        .position(|event| event == error_state)
        .expect("error state write");
    assert!(
        finalize < failure && failure < error_state_index,
        "finalize must precede the primary error state: {log:#?}"
    );
    assert_eq!(
        log.iter().filter(|event| *event == error_state).count(),
        1,
        "one error state write: {log:#?}"
    );
}

fn build_session(job: &JobPackage, extensions: Vec<Box<dyn Extension>>) -> ExtensionSession {
    let mut runner = ExtensionRunner::new();
    for extension in extensions {
        runner
            .push_builtin(extension, b"{}".to_vec())
            .expect("push builtin");
    }
    ExtensionSession::new(runner, metadata(job))
}

fn short_job(pre_run: bool) -> JobPackage {
    let mut job = reversible_pair_job(1e-16);
    job.settings.target_mcsp = 1;
    job.settings.write_out_count = 0;
    if pre_run {
        enable_prerun(&mut job, 1);
    }
    job
}

#[test]
fn hook_order_counts_host_observation_and_observer_identity() {
    let job = short_job(true);
    let metadata_job = job.clone();
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("obs", &events);
    ext.probe_host = true;
    ext.mmc_probe = true;
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    let recorded = events.borrow();
    assert_eq!(
        recorded
            .iter()
            .filter(|event| event.as_str() == "obs.initialize")
            .count(),
        1
    );
    let before_cycles = recorded
        .iter()
        .filter(|event| event.as_str() == "obs.before_cycle")
        .count();
    let after_cycles = recorded
        .iter()
        .filter(|event| event.as_str().starts_with("obs.after_cycle:"))
        .count();
    let before_blocks = recorded
        .iter()
        .filter(|event| event.as_str() == "obs.before_block")
        .count();
    let after_blocks = recorded
        .iter()
        .filter(|event| event.as_str() == "obs.after_block")
        .count();
    let finalizes = recorded
        .iter()
        .filter(|event| event.as_str().starts_with("obs.finalize:"))
        .count();
    assert_eq!(u64::try_from(before_cycles).expect("count"), summary.cycles);
    assert_eq!(after_cycles, before_cycles);
    assert!(before_blocks > 0);
    assert_eq!(
        after_blocks,
        before_blocks - 1,
        "terminal boundary skips after_block"
    );
    assert_eq!(finalizes, 1);
    assert!(recorded[0] == "obs.initialize");
    assert!(recorded[1].starts_with("meta:job=1 kind=Kmc model="));
    let joined = recorded.join("\n");
    assert!(joined.contains(&format!("temp={}", metadata_job.settings.temperature_k)));
    assert!(joined.contains(&format!("target={}", metadata_job.settings.target_mcsp)));
    assert!(joined.contains("shard=/safe/shard prefix=0001"));
    assert!(joined.contains("config={}"));
    assert!(joined.contains("facts_outcome=Unknown"));
    assert!(
        joined
            .contains("mmc:scale=Err(Unavailable) owns=Err(Unavailable) complete=Err(Unavailable)")
    );
    assert!(joined.contains("after_cycle:outcome=Accepted"));
    assert!(joined.contains("has_delta=false"));

    // No-extension control run has the same trajectory.
    let job2 = metadata_job.clone();
    let mut ctx2 = initialize(job2);
    let mut sink2 = RecordingStateSink::default();
    let mut progress2 = RecordingProgress::new();
    let cancel2 = AtomicBool::new(false);
    let summary2 = {
        let mut engine = KmcEngine::new(
            &mut ctx2,
            KmcOptions {
                frequency_precheck: false,
                ..KmcOptions::default()
            },
        )
        .expect("engine2");
        engine
            .run(&cancel2, &mut progress2, &mut sink2, &clock)
            .expect("run2")
    };
    assert_eq!(summary.abort, summary2.abort);
    assert_eq!(summary.cycles, summary2.cycles);
    assert_eq!(summary.mcs, summary2.mcs);
    assert_eq!(summary.simulated_time_s, summary2.simulated_time_s);
    assert_eq!(summary.goals, summary2.goals);
    assert_eq!(
        sink.writes.len(),
        sink2.writes.len(),
        "observer extension must not add or remove state writes"
    );
    let observer_reasons: Vec<_> = sink
        .writes
        .iter()
        .map(|write| (write.phase, write.reason, write.is_final))
        .collect();
    let baseline_reasons: Vec<_> = sink2
        .writes
        .iter()
        .map(|write| (write.phase, write.reason, write.is_final))
        .collect();
    assert_eq!(
        observer_reasons, baseline_reasons,
        "observer extension must not change the state-write sequence"
    );
    for (observer, baseline) in sink.writes.iter().zip(&sink2.writes) {
        assert_eq!(observer.phase, baseline.phase);
        assert_eq!(observer.reason, baseline.reason);
        assert_eq!(observer.is_final, baseline.is_final);
        assert_eq!(observer.wall_time_s, baseline.wall_time_s);
        assert_eq!(observer.goals, baseline.goals);
        assert_eq!(observer.mcs, baseline.mcs);
        assert_eq!(observer.cycles, baseline.cycles);
        assert_eq!(observer.time_s, baseline.time_s);
        assert_eq!(observer.k_auto, baseline.k_auto);
        assert_eq!(observer.k_norm, baseline.k_norm);
        assert_eq!(observer.raw_max, baseline.raw_max);
        assert_eq!(observer.histogram_total, baseline.histogram_total);
    }
}

#[test]
fn block_hooks_bracket_boundary_actions_without_terminal_after_block() {
    // Normal run: pre-run checkpoints and main target writes bracket block hooks.
    let mut job = short_job(true);
    job.settings.write_out_count = 3;
    let events = Rc::new(RefCell::new(Vec::new()));
    let ext = TestExtension::new("bracket", &events);
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = EventSink {
        events: Rc::clone(&events),
    };
    let mut progress = EventProgress::new(&events);
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    let log = events.borrow().clone();
    let before_blocks = log
        .iter()
        .filter(|event| *event == "bracket.before_block")
        .count();
    let after_blocks = log
        .iter()
        .filter(|event| *event == "bracket.after_block")
        .count();
    let prerun_progress = log
        .iter()
        .filter(|event| event.starts_with("progress:Prerun:"))
        .count();
    let main_progress = log
        .iter()
        .filter(|event| event.starts_with("progress:Main:"))
        .count();
    assert!(prerun_progress > 0, "{log:#?}");
    assert!(main_progress > 0, "{log:#?}");
    assert_eq!(before_blocks, prerun_progress + main_progress, "{log:#?}");
    assert_eq!(
        after_blocks,
        before_blocks - 1,
        "only the terminal boundary omits after_block: {log:#?}"
    );
    let prerun_writes = log
        .iter()
        .filter(|event| *event == "sink:Prerun:prerun:final=false")
        .count();
    let target_writes = log
        .iter()
        .filter(|event| *event == "sink:Main:running:final=false")
        .count();
    let final_writes = log
        .iter()
        .filter(|event| *event == "sink:Main:completed:final=true")
        .count();
    assert_eq!(prerun_writes, prerun_progress, "{log:#?}");
    assert_eq!(target_writes, 3, "{log:#?}");
    assert_eq!(final_writes, 1, "{log:#?}");

    let mut block = 0;
    for (index, event) in log.iter().enumerate() {
        if event != "bracket.before_block" {
            continue;
        }
        block += 1;
        let progress_index = (index + 1..log.len())
            .find(|&position| log[position].starts_with("progress:"))
            .expect("progress after before_block");
        for between in &log[index + 1..progress_index] {
            assert!(
                between.starts_with("sink:"),
                "only boundary writes may occur between before_block and progress: {between}; {log:#?}"
            );
        }
        if block == before_blocks {
            assert!(
                !log.iter()
                    .skip(progress_index + 1)
                    .any(|event| event == "bracket.after_block"),
                "terminal boundary must omit after_block: {log:#?}"
            );
        } else {
            assert_eq!(
                log[progress_index + 1],
                "bracket.after_block",
                "after_block follows progress for continuing boundaries: {log:#?}"
            );
        }
    }

    // Cancellation set from the progress callback aborts before after_block.
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let ext = TestExtension::new("bracket_cancel", &events);
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = EventSink {
        events: Rc::clone(&events),
    };
    let cancel = Arc::new(AtomicBool::new(false));
    let mut progress = EventProgress::new(&events);
    progress.cancel = Some(Arc::clone(&cancel));
    progress.cancel_at = Some(1);
    let clock = ManualClock::default();
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(cancel.as_ref(), &mut progress, &mut sink, &clock)
            .expect("cancel run")
    };
    assert_eq!(summary.abort, KmcAbort::Cancelled);
    let log = events.borrow().clone();
    let before_block = log
        .iter()
        .position(|event| event == "bracket_cancel.before_block")
        .expect("before_block");
    let progress = log
        .iter()
        .position(|event| event.starts_with("progress:Main:"))
        .expect("progress");
    let final_state = log
        .iter()
        .position(|event| event == "sink:Main:cancelled:final=true")
        .expect("cancelled state");
    let finish = log
        .iter()
        .position(|event| event == "finish:Cancelled")
        .expect("finish");
    assert!(before_block < progress && progress < final_state && final_state < finish);
    assert!(
        !log.iter()
            .any(|event| event == "bracket_cancel.after_block"),
        "cancelled boundary skips after_block: {log:#?}"
    );

    // before_block failure aborts before boundary actions.
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("bracket_fail_before", &events);
    ext.fail = Some("before_block");
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = EventSink {
        events: Rc::clone(&events),
    };
    let mut progress = EventProgress::new(&events);
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("before_block failure")
    };
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    let log = events.borrow().clone();
    let before_block = log
        .iter()
        .position(|event| event == "bracket_fail_before.before_block")
        .expect("before_block");
    let failure = log
        .iter()
        .position(|event| event == "bracket_fail_before.fail:before_block")
        .expect("before_block failure");
    let finalize = log
        .iter()
        .position(|event| event.starts_with("bracket_fail_before.finalize:"))
        .expect("finalize");
    let error_state = log
        .iter()
        .position(|event| event == "sink:Main:error:final=true")
        .expect("error state");
    assert!(before_block < failure && failure < finalize && finalize < error_state);
    assert!(
        !log.iter().any(|event| event.starts_with("progress:")
            || event == "sink:Prerun:prerun:final=false"
            || event == "sink:Main:running:final=false"
            || event == "bracket_fail_before.after_block"),
        "before_block failure must skip boundary writes and progress: {log:#?}"
    );

    // after_block failure aborts after boundary actions.
    let job = short_job(true);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("bracket_fail_after", &events);
    ext.fail = Some("after_block");
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = EventSink {
        events: Rc::clone(&events),
    };
    let mut progress = EventProgress::new(&events);
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("after_block failure")
    };
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    let log = events.borrow().clone();
    let before_block = log
        .iter()
        .position(|event| event == "bracket_fail_after.before_block")
        .expect("before_block");
    let checkpoint = log
        .iter()
        .position(|event| event == "sink:Prerun:prerun:final=false")
        .expect("pre-run checkpoint");
    let progress = log
        .iter()
        .position(|event| event.starts_with("progress:Prerun:"))
        .expect("progress");
    let after_block = log
        .iter()
        .position(|event| event == "bracket_fail_after.after_block")
        .expect("after_block");
    let failure = log
        .iter()
        .position(|event| event == "bracket_fail_after.fail:after_block")
        .expect("after_block failure");
    let finalize = log
        .iter()
        .position(|event| event.starts_with("bracket_fail_after.finalize:"))
        .expect("finalize");
    let error_state = log
        .iter()
        .position(|event| event == "sink:Prerun:error:final=true")
        .expect("error state");
    assert!(
        before_block < checkpoint
            && checkpoint < progress
            && progress < after_block
            && after_block < failure
            && failure < finalize
            && finalize < error_state,
        "after_block failure must follow boundary actions: {log:#?}"
    );
}

#[test]
fn before_cycle_error_aborts_before_cycle_and_saves_error_state() {
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("before", &events);
    ext.fail = Some("before_cycle");
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("extension error")
    };
    assert!(matches!(error, KmcError::Extension(_)));
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    assert_eq!(error.exit_code().code(), 17);
    let final_write = sink.writes.last().expect("final error state");
    assert!(final_write.is_final);
    assert_eq!(final_write.reason, "error");
    assert_eq!(final_write.phase, StatePhase::Main);
    assert_eq!(final_write.cycles, 0);
    assert_eq!(final_write.mcs, 0);
    let recorded = events.borrow();
    assert_eq!(
        recorded
            .iter()
            .filter(|event| event.as_str() == "before.before_cycle")
            .count(),
        1
    );
    assert_eq!(
        recorded
            .iter()
            .filter(|event| event.as_str().starts_with("before.finalize:"))
            .count(),
        1
    );
}

#[test]
fn after_cycle_error_aborts_after_commit_and_records_finalize_before_state() {
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("after", &events);
    ext.fail = Some("after_cycle");
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("extension error")
    };
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    let final_write = sink.writes.last().expect("final error state");
    assert_eq!(final_write.reason, "error");
    assert_eq!(final_write.cycles, 1);
    assert_eq!(final_write.mcs, 1);
    let recorded = events.borrow();
    assert!(
        recorded
            .iter()
            .any(|event| event.starts_with("after.after_cycle:"))
    );
    assert!(
        recorded
            .iter()
            .any(|event| event.starts_with("after.finalize:"))
    );
    let after_index = recorded
        .iter()
        .position(|event| event.starts_with("after.after_cycle:"))
        .expect("after");
    let finalize_index = recorded
        .iter()
        .position(|event| event.starts_with("after.finalize:"))
        .expect("finalize");
    assert!(after_index < finalize_index);
}

#[test]
fn initialize_failure_finalizes_previous_and_skips_hooks() {
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let first = TestExtension::new("first", &events);
    let mut second = TestExtension::new("second", &events);
    second.fail = Some("initialize");
    let mut session = build_session(&job, vec![Box::new(first), Box::new(second)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("initialization error")
    };
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    let recorded = events.borrow();
    assert!(recorded.iter().any(|event| event == "second.initialize"));
    assert!(
        recorded
            .iter()
            .any(|event| event == "second.fail:initialize")
    );
    assert!(!recorded.iter().any(|event| event == "first.before_cycle"));
    assert!(!recorded.iter().any(|event| event == "second.finalize"));
    let first_finalize = recorded
        .iter()
        .position(|event| event.as_str().starts_with("first.finalize:"))
        .expect("first finalize");
    let second_fail = recorded
        .iter()
        .position(|event| event == "second.fail:initialize")
        .expect("second fail");
    assert!(second_fail < first_finalize);
    assert_eq!(sink.writes.last().expect("final").reason, "error");
}

#[test]
fn panic_in_hooks_is_contained_as_exit_17() {
    for hook in [
        "initialize",
        "before_cycle",
        "after_cycle",
        "before_block",
        "after_block",
        "finalize",
    ] {
        let job = short_job(false);
        let events = Rc::new(RefCell::new(Vec::new()));
        let mut ext = TestExtension::new("panicky", &events);
        ext.panic = Some(hook);
        let mut session = build_session(&job, vec![Box::new(ext)]);
        let mut ctx = initialize(job);
        let mut sink = RecordingStateSink::default();
        let mut progress = RecordingProgress::new();
        let clock = ManualClock::default();
        let cancel = AtomicBool::new(false);
        let error = {
            let mut engine = KmcEngine::new(
                &mut ctx,
                KmcOptions {
                    frequency_precheck: false,
                    extensions: Some(&mut session),
                    ..KmcOptions::default()
                },
            )
            .expect("engine");
            engine
                .run(&cancel, &mut progress, &mut sink, &clock)
                .expect_err("panic contained")
        };
        assert_eq!(error.exit_code(), ExitCode::ExtensionError, "{hook}");
        let summary = error.to_string();
        assert!(summary.contains("panicked"), "{hook}: {summary}");
        assert!(summary.contains(hook), "{hook}: {summary}");
        let final_write = sink.writes.last().expect("error write");
        assert_eq!(final_write.reason, "error", "{hook}");
    }
}

#[test]
fn finalize_failure_overrides_success_limit_and_cancel_to_exit_17() {
    // Completion path.
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("fin", &events);
    ext.fail_finalize = true;
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("finalize failure")
    };
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    let final_write = sink.writes.last().expect("error state");
    assert_eq!(final_write.reason, "error");
    assert!(final_write.is_final);
    let recorded = events.borrow();
    assert_eq!(
        recorded
            .iter()
            .filter(|event| event.as_str() == "fin.fail:finalize")
            .count(),
        1,
        "finalize is idempotent"
    );
    drop(recorded);

    // Limit path.
    let mut limit_job = short_job(false);
    limit_job.settings.time_limit_s = Some(1);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("limit", &events);
    ext.fail_finalize = true;
    let mut session = build_session(&limit_job, vec![Box::new(ext)]);
    let mut ctx = initialize(limit_job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = StepClock::new(Duration::from_secs(2));
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("limit finalize failure")
    };
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    let final_write = sink.writes.last().expect("limit error state");
    assert_eq!(final_write.reason, "error");
    assert!(final_write.is_final);
    assert_eq!(
        events
            .borrow()
            .iter()
            .filter(|event| event.as_str() == "limit.fail:finalize")
            .count(),
        1
    );

    // Cancellation path.
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let cancel = Arc::new(AtomicBool::new(false));
    let mut ext = TestExtension::new("cancel_fin", &events);
    ext.fail_finalize = true;
    ext.cancel_after_first = Some(Arc::clone(&cancel));
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(cancel.as_ref(), &mut progress, &mut sink, &clock)
            .expect_err("cancel finalize failure")
    };
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    let final_write = sink.writes.last().expect("cancel error state");
    assert_eq!(final_write.reason, "error");
    assert!(final_write.is_final);
    assert_eq!(
        events
            .borrow()
            .iter()
            .filter(|event| event.as_str() == "cancel_fin.fail:finalize")
            .count(),
        1
    );
}

#[test]
fn finalize_runs_before_final_state_on_cancel_and_time_limit() {
    // Cancellation set by the extension during its first after_cycle hook.
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let cancel = Arc::new(AtomicBool::new(false));
    let mut ext = TestExtension::new("cancel", &events);
    ext.cancel_after_first = Some(Arc::clone(&cancel));
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(cancel.as_ref(), &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Cancelled);
    assert_eq!(summary.exit_code(), ExitCode::Cancelled);
    assert_eq!(sink.writes.last().expect("final").reason, "cancelled");
    assert!(
        events
            .borrow()
            .iter()
            .any(|event| event.starts_with("cancel.finalize:"))
    );

    // Time limit with a stepping clock.
    let mut job = short_job(false);
    job.settings.time_limit_s = Some(1);
    let events = Rc::new(RefCell::new(Vec::new()));
    let ext = TestExtension::new("fin", &events);
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = StepClock::new(Duration::from_secs(2));
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::TimeLimit);
    assert_eq!(summary.exit_code(), ExitCode::LimitAborted);
    assert_eq!(sink.writes.last().expect("final").reason, "timeLimit");
    assert!(
        events
            .borrow()
            .iter()
            .any(|event| event.starts_with("fin.finalize:"))
    );
}

#[test]
fn extension_error_with_no_saving_skips_state_write_and_returns_17() {
    let mut job = short_job(false);
    job.settings.flags = job.settings.flags.union(SolverJobFlags::NO_SAVING);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("nosave", &events);
    ext.fail = Some("before_cycle");
    ext.request_save_initialize = true;
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("extension error")
    };
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    assert!(sink.writes.is_empty());
    let recorded = events.borrow();
    let joined = recorded.join("\n");
    assert!(joined.contains("save:Err(Unavailable)"), "{joined}");
    assert!(joined.contains("nosave.finalize:"));
}

#[test]
fn state_save_request_is_deferred_coalesced_and_ignored_when_no_saving() {
    // One deferred request writes one extra "running" state at the next block boundary.
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("save", &events);
    ext.request_save = true;
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    let reasons: Vec<&str> = sink.writes.iter().map(|write| write.reason).collect();
    assert_eq!(reasons, ["running", "completed"], "{reasons:?}");
    assert!(!sink.writes[0].is_final);
    assert!(sink.writes[1].is_final);
    let recorded = events.borrow();
    assert_eq!(
        recorded
            .iter()
            .filter(|event| *event == "save:Ok(())")
            .count(),
        1,
        "{recorded:?}"
    );
    drop(recorded);

    // Two requests in one block coalesce to one extra boundary write.
    let mut coalescing_job = short_job(false);
    coalescing_job.settings.target_mcsp = 100;
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("coalesce", &events);
    ext.request_save_every_cycle_until = 2;
    let mut session = build_session(&coalescing_job, vec![Box::new(ext)]);
    let mut ctx = initialize(coalescing_job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    let reasons: Vec<&str> = sink.writes.iter().map(|write| write.reason).collect();
    assert_eq!(reasons, ["running", "completed"], "{reasons:?}");
    let recorded = events.borrow();
    assert_eq!(
        recorded
            .iter()
            .filter(|event| *event == "save:Ok(())")
            .count(),
        2,
        "both requests must occur before the single boundary write: {recorded:?}"
    );
    drop(recorded);

    // A pre-run checkpoint satisfies and clears a pending request so main emits no extra write.
    let pre_run_job = short_job(true);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("prerun_save", &events);
    ext.request_save = true;
    let mut session = build_session(&pre_run_job, vec![Box::new(ext)]);
    let mut ctx = initialize(pre_run_job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    let reasons: Vec<&str> = sink.writes.iter().map(|write| write.reason).collect();
    assert!(reasons.contains(&"prerun"), "{reasons:?}");
    assert!(!reasons.contains(&"running"), "{reasons:?}");
    assert_eq!(reasons.last(), Some(&"completed"));
    assert_eq!(
        events
            .borrow()
            .iter()
            .filter(|event| *event == "save:Ok(())")
            .count(),
        1
    );

    // Under NoSaving a deferred after_cycle request is refused and writes nothing.
    let mut no_save_job = short_job(false);
    no_save_job.settings.flags = no_save_job.settings.flags.union(SolverJobFlags::NO_SAVING);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("nosave_deferred", &events);
    ext.request_save = true;
    let mut session = build_session(&no_save_job, vec![Box::new(ext)]);
    let mut ctx = initialize(no_save_job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    assert!(sink.writes.is_empty());
    let recorded = events.borrow();
    assert!(
        recorded
            .iter()
            .any(|event| event == "save:Err(Unavailable)"),
        "{recorded:?}"
    );
}

#[test]
fn error_state_write_failure_keeps_exit_17() {
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("writefail", &events);
    ext.fail = Some("before_cycle");
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = FailingStateSink::new(FailOn::Final);
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("extension error")
    };
    assert_eq!(error.exit_code(), ExitCode::ExtensionError);
    assert!(sink.attempted_final);
}

#[test]
fn non_extension_state_sink_error_finalizes_best_effort() {
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let ext = TestExtension::new("best", &events);
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = FailingStateSink::new(FailOn::Final);
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("sink error")
    };
    assert_eq!(error.exit_code(), ExitCode::IoError);
    assert!(
        events
            .borrow()
            .iter()
            .any(|event| event.starts_with("best.finalize:"))
    );
}

#[test]
fn non_extension_error_finalizes_best_effort_and_preserves_primary_code() {
    // Exit 12 model/context cycle error.
    let mut cycle_job = minimal_job(&[2, 0, 1]);
    force_direction(&mut cycle_job, 0, 0, 2);
    set_raw_s1_kt(&mut cycle_job, 1e-16);
    cycle_job.settings.target_mcsp = 100;
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("primary12", &events);
    ext.fail_finalize = true;
    let mut session = build_session(&cycle_job, vec![Box::new(ext)]);
    let mut ctx = initialize(cycle_job);
    let mut sink = EventSink {
        events: Rc::clone(&events),
    };
    let mut progress = EventProgress::new(&events);
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("model/context error")
    };
    assert_eq!(error.exit_code().code(), 12);
    assert_eq!(error.exit_code(), ExitCode::ModelError);
    assert_finalize_before_error_state(&events, "primary12", "sink:Main:error:final=true");

    // Exit 13 normalization/invariant error at a pre-run boundary.
    let mut normalization_job = reversible_pair_job(1e-16);
    enable_prerun(&mut normalization_job, 10);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("primary13", &events);
    ext.fail_finalize = true;
    let mut session = build_session(&normalization_job, vec![Box::new(ext)]);
    let mut ctx = initialize(normalization_job);
    // Test-only corruption: the chunk-boundary recomputation fails closed after the first pre-run chunk.
    ctx.normalization.k_fix = f64::NAN;
    let mut sink = EventSink {
        events: Rc::clone(&events),
    };
    let mut progress = EventProgress::new(&events);
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let error = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect_err("normalization error")
    };
    assert_eq!(error.exit_code().code(), 13);
    assert_eq!(error.exit_code(), ExitCode::InternalError);
    assert_finalize_before_error_state(&events, "primary13", "sink:Prerun:error:final=true");
}

#[test]
fn long_run_initializes_and_finalizes_once_across_blocks() {
    let mut job = short_job(false);
    job.settings.target_mcsp = 100;
    let events = Rc::new(RefCell::new(Vec::new()));
    let ext = TestExtension::new("res", &events);
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    let recorded = events.borrow();
    assert_eq!(
        recorded
            .iter()
            .filter(|event| event.as_str() == "res.initialize")
            .count(),
        1
    );
    assert_eq!(
        recorded
            .iter()
            .filter(|event| event.as_str().starts_with("res.finalize:"))
            .count(),
        1
    );
}

#[test]
fn initial_facts_report_current_counters_and_energy_before_first_cycle() {
    let job = short_job(false);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("facts", &events);
    ext.probe_host = true;
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut ctx = initialize(job);
    ctx.counters.cycles = 7;
    ctx.counters.mcs = 3;
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    let recorded = events.borrow();
    let init = recorded
        .iter()
        .find(|event| event.starts_with("meta:"))
        .expect("metadata probe");
    assert!(init.contains("state_cycles=7 state_mcs=3"), "{init}");
    assert!(init.contains("facts_outcome=Unknown"), "{init}");
    assert!(init.contains("facts_cycles=7 facts_mcs=3"), "{init}");
}

#[test]
fn resumed_kmc_run_initializes_and_finalizes_once() {
    let job = short_job(false);
    let fresh = initialize(job.clone());
    let particles = fresh.lattice.particles().to_vec();
    let ascending: Vec<u32> = particles
        .iter()
        .enumerate()
        .filter(|(_, particle)| particle.get() != 0)
        .map(|(environment, _)| environment as u32)
        .collect();
    let resume_state = ResumeState {
        phase: ResumePhase::Run,
        model_signature: job.model.signature.clone(),
        seed_hash: seed_hash(&job.seed),
        job_id: job.job_id,
        kind: job.kind,
        lattice_size: job.lattice.lattice_size,
        position_count: job.lattice.position_count,
        particle_count: fresh.dimensions.pc(),
        particles,
        counters: fresh.counters.per_particle.clone(),
        cycles: 0,
        mcs: 0,
        simulated_time_s: 0.0,
        normalization: NormalizationState {
            k_fix: fresh.normalization.k_fix,
            k_auto: fresh.normalization.k_auto,
            raw_max: fresh.normalization.raw_max,
            k_norm: fresh.normalization.k_norm,
        },
        rng_state: fresh.rng.export_state(),
        state_flags: fresh.state_flags,
        mobile_positions: Some(ascending),
    };
    let payload = KmcResumeState {
        phase: ResumePhase::Run,
        prerun_goal: 0,
        total_goal: fresh.goals.total,
        wall_time_s: 0.0,
        mobile_positions: fresh.mobile_positions().to_vec(),
        trackers: LiveTrackerValues {
            global: vec![[0.0; 3]; fresh.trackers.global_tracker_count as usize],
            mobile: vec![[0.0; 3]; fresh.trackers.mobile_count() as usize],
            static_: vec![[0.0; 3]; fresh.trackers.static_tracker_count as usize],
        },
        jump_statistics: Some(
            (0..fresh.trackers.global_tracker_count)
                .map(|_| JumpStatistics {
                    edge: JumpHistogram::new(0.0, 5.0, 1000),
                    positive_conf: JumpHistogram::new(0.0, 5.0, 1000),
                    negative_conf: JumpHistogram::new(0.0, 5.0, 1000),
                    total: JumpHistogram::new(0.0, 5.0, 1000),
                    accepted_count: 0,
                })
                .collect(),
        ),
    };
    let options = ContextOptions {
        resume: Some(resume_state),
        ..ContextOptions::default()
    };
    let mut ctx = match SimulationContext::initialize(job.clone(), &options, None).expect("resume")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("not completed"),
    };
    let events = Rc::new(RefCell::new(Vec::new()));
    let ext = TestExtension::new("res", &events);
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut sink = RecordingStateSink::default();
    let mut progress = RecordingProgress::new();
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = KmcEngine::new(
            &mut ctx,
            KmcOptions {
                frequency_precheck: false,
                resume: Some(payload),
                extensions: Some(&mut session),
                ..KmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Completed);
    let recorded = events.borrow();
    assert_eq!(
        recorded
            .iter()
            .filter(|event| event.as_str() == "res.initialize")
            .count(),
        1
    );
    assert_eq!(
        recorded
            .iter()
            .filter(|event| event.as_str().starts_with("res.finalize:"))
            .count(),
        1
    );
}
