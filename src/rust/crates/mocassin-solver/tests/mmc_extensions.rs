// SPDX-License-Identifier: MIT

//! MMC extension host and hook integration tests (spec 19D).

mod support;

use std::cell::RefCell;
use std::path::PathBuf;
use std::rc::Rc;
use std::sync::atomic::AtomicBool;

use mocassin_extension::{
    Extension, ExtensionCycleFacts, ExtensionError, ExtensionHost, ExtensionJobMetadata,
    ExtensionRunner, ExtensionSession, ExtensionSimulationKind,
};
use mocassin_rng::seed_hash;
use mocassin_solver::context::{ContextOptions, InitOutcome, SimulationContext};
use mocassin_solver::mmc::{
    MmcAbort, MmcCompletionRule, MmcEngine, MmcGoals, MmcOptions, MmcResumePhase, MmcResumeState,
    MmcStateSink, MmcStateSinkError, MmcStateSnapshot,
};
use support::initialize;
use support::kmc::ManualClock;
use support::mmc::{
    NoopMmcProgress, RecordingMmcStateSink, force_direction, fresh_resume, set_break_settings,
    three_site,
};

fn metadata(job: &mocassin_types::JobPackage) -> ExtensionJobMetadata {
    ExtensionJobMetadata::new(
        job.job_id,
        ExtensionSimulationKind::Mmc,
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
    owns: bool,
    scale: Option<f64>,
    request_completion_on: Option<(&'static str, u64)>,
    request_save_every_cycle_until: u64,
    fail_before_cycle: bool,
    panic_after_cycle: bool,
    fail_finalize: bool,
    seen_cycles: u64,
}

impl TestExtension {
    fn new(name: &str, events: &Rc<RefCell<Vec<String>>>) -> Self {
        Self {
            name: name.to_owned(),
            events: Rc::clone(events),
            owns: false,
            scale: None,
            request_completion_on: None,
            request_save_every_cycle_until: 0,
            fail_before_cycle: false,
            panic_after_cycle: false,
            fail_finalize: false,
            seen_cycles: 0,
        }
    }

    fn record(&self, event: impl Into<String>) {
        self.events.borrow_mut().push(event.into());
    }

    fn maybe_complete(&mut self, host: &mut ExtensionHost<'_>, hook: &'static str, count: u64) {
        if self.request_completion_on == Some((hook, count)) {
            let result = host.request_completion();
            self.record(format!(
                "{}.request_completion:{hook}:{result:?}",
                self.name
            ));
        }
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
        _config: &[u8],
    ) -> Result<(), ExtensionError> {
        let meta = host.job_metadata();
        let state = host.state();
        self.record(format!(
            "{}.initialize:kind={:?}:job={}:cycles={}:mcs={}:goal={}:temp={}:break={}:shard={}:prefix={}:env={}:particles={}:dims={:?}",
            self.name,
            meta.kind,
            meta.job_id,
            state.cycles,
            state.mcs,
            state.goal,
            meta.temperature_k,
            meta.break_tolerance,
            meta.shard_dir.display(),
            meta.job_prefix,
            host.environment_count(),
            host.particle_count(),
            host.lattice_dimensions(),
        ));
        let owns = host.owns_completion(self.owns);
        self.record(format!("{}.owns:{owns:?}", self.name));
        if let Some(scale) = self.scale {
            let result = host.set_acceptance_scale(scale);
            self.record(format!("{}.scale:{scale}:{result:?}", self.name));
        }
        self.maybe_complete(host, "initialize", 0);
        Ok(())
    }
    fn before_cycle(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        self.seen_cycles += 1;
        self.record(format!("{}.before_cycle:{}", self.name, self.seen_cycles));
        if self.fail_before_cycle {
            return Err(ExtensionError::hook(
                &self.name,
                "before_cycle",
                "requested",
            ));
        }
        if self.request_save_every_cycle_until > 0
            && self.seen_cycles <= self.request_save_every_cycle_until
        {
            let result = host.request_state_save();
            self.record(format!("{}.save:{result:?}", self.name));
        }
        self.maybe_complete(host, "before_cycle", self.seen_cycles);
        Ok(())
    }
    fn after_cycle(
        &mut self,
        host: &mut ExtensionHost<'_>,
        facts: &ExtensionCycleFacts,
    ) -> Result<(), ExtensionError> {
        self.record(format!(
            "{}.after_cycle:outcome={:?}:cycles={}:mcs={}:delta={}:has_delta={}:energy={}",
            self.name,
            facts.outcome,
            facts.cycles,
            facts.mcs,
            facts.delta_energy_ev,
            facts.has_delta_energy,
            facts.lattice_energy_ev
        ));
        if self.panic_after_cycle {
            panic!("boom after_cycle");
        }
        if self.request_save_every_cycle_until > 0
            && self.seen_cycles <= self.request_save_every_cycle_until
        {
            let result = host.request_state_save();
            self.record(format!("{}.save:{result:?}", self.name));
        }
        self.maybe_complete(host, "after_cycle", self.seen_cycles);
        Ok(())
    }
    fn before_block(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        self.record(format!("{}.before_block", self.name));
        if self.request_save_every_cycle_until > 0
            && self.seen_cycles <= self.request_save_every_cycle_until
        {
            let result = host.request_state_save();
            self.record(format!("{}.save_block:{result:?}", self.name));
        }
        self.maybe_complete(host, "before_block", 0);
        Ok(())
    }
    fn after_block(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        self.record(format!("{}.after_block", self.name));
        self.maybe_complete(host, "after_block", 0);
        Ok(())
    }
    fn finalize(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        let state = host.state();
        let scale = host.set_acceptance_scale(0.5);
        let owns = host.owns_completion(true);
        let complete = host.request_completion();
        let save = host.request_state_save();
        self.record(format!(
            "{}.finalize:cycles={}:mcs={}:controls={scale:?}/{owns:?}/{complete:?}/{save:?}",
            self.name, state.cycles, state.mcs
        ));
        if self.fail_finalize {
            return Err(ExtensionError::hook(&self.name, "finalize", "requested"));
        }
        Ok(())
    }
}

#[derive(Default)]
struct EventSink {
    events: Rc<RefCell<Vec<String>>>,
    writes: usize,
}
impl MmcStateSink for EventSink {
    fn write(&mut self, snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError> {
        self.writes += 1;
        self.events.borrow_mut().push(format!(
            "sink:{}:final={}:mcs={}:cycles={}",
            snapshot.abort_reason,
            snapshot.is_final,
            snapshot.context.counters.mcs,
            snapshot.context.counters.cycles
        ));
        Ok(())
    }
}

fn build_session(
    job: &mocassin_types::JobPackage,
    extensions: Vec<Box<dyn Extension>>,
) -> ExtensionSession {
    let mut runner = ExtensionRunner::new();
    for extension in extensions {
        runner
            .push_builtin(extension, b"{}".to_vec())
            .expect("push builtin");
    }
    ExtensionSession::new(runner, metadata(job))
}

fn job() -> mocassin_types::JobPackage {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    job.settings.target_mcsp = 1;
    job.settings.write_out_count = 0;
    job
}

#[test]
fn mmc_hook_order_initialize_cycle_blocks_finalize_and_facts() {
    let job = job();
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut session = build_session(&job, vec![Box::new(TestExtension::new("obs", &events))]);
    let mut context = initialize(job);
    let mut sink = EventSink {
        events: Rc::clone(&events),
        writes: 0,
    };
    let mut progress = NoopMmcProgress;
    let clock = ManualClock::default();
    let cancel = AtomicBool::new(false);
    let summary = {
        let mut engine = MmcEngine::new(
            &mut context,
            MmcOptions {
                extensions: Some(&mut session),
                ..MmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(&cancel, &mut progress, &mut sink, &clock)
            .expect("run")
    };
    assert_eq!(summary.abort, MmcAbort::Completed);
    let log = events.borrow().clone();
    assert_eq!(log[0].split(':').next(), Some("obs.initialize"));
    assert!(log[0].contains("kind=Mmc:job=1"));
    assert!(log[0].contains("shard=/safe/shard:prefix=0001:env=3:particles=3:dims=[1, 1, 1, 3]"));
    let before_cycles = log
        .iter()
        .filter(|event| event.starts_with("obs.before_cycle:"))
        .count();
    let after_cycles = log
        .iter()
        .filter(|event| event.starts_with("obs.after_cycle:"))
        .count();
    assert!(before_cycles > 0);
    assert_eq!(u64::try_from(before_cycles).expect("count"), summary.cycles);
    assert_eq!(after_cycles, before_cycles);
    let before_blocks = log
        .iter()
        .filter(|event| event.as_str() == "obs.before_block")
        .count();
    let after_blocks = log
        .iter()
        .filter(|event| event.as_str() == "obs.after_block")
        .count();
    assert!(before_blocks > 0);
    assert_eq!(after_blocks, before_blocks - 1);
    let finalize = log
        .iter()
        .filter(|event| event.starts_with("obs.finalize:"))
        .count();
    assert_eq!(finalize, 1);
    let finalize_index = log
        .iter()
        .position(|event| event.starts_with("obs.finalize:"))
        .expect("finalize");
    let sink_index = log
        .iter()
        .position(|event| event.starts_with("sink:completed:final=true"))
        .expect("terminal sink write");
    assert!(
        finalize_index < sink_index,
        "finalize precedes terminal state"
    );
    assert!(log.iter().any(
        |event| event.starts_with("obs.after_cycle:outcome=Accepted")
            || event.starts_with("obs.after_cycle:outcome=Rejected")
    ));
    assert!(log.iter().any(|event| event.contains("has_delta=true")));
    assert!(log.iter().any(|event| {
        event.contains("controls=Err(Unavailable)/Err(Unavailable)/Err(Unavailable)/Ok(())")
    }));
    assert_eq!(
        log.iter()
            .filter(|event| event.starts_with("sink:completed:final=true"))
            .count(),
        1
    );
}

#[test]
fn mmc_acceptance_scale_changes_acceptance_and_zero_scale_draws_no_rng() {
    let mut base = three_site(true, -0.01, [1, 2, 2], 300.0, 3);
    base.settings.target_mcsp = 1;
    base.settings.write_out_count = 0;
    // Force the first exchange to be the positive-barrier 0->1 swap.
    let mut forced = base.clone();
    force_direction(&mut forced, 0, 0, 1);
    let run_one = |job: &mocassin_types::JobPackage, scale: Option<f64>, owns: bool| {
        let events = Rc::new(RefCell::new(Vec::new()));
        let mut ext = TestExtension::new("scale", &events);
        ext.scale = scale;
        ext.owns = owns;
        if owns {
            ext.request_completion_on = Some(("after_cycle", 1));
        }
        let mut session = build_session(job, vec![Box::new(ext)]);
        let mut context = initialize(job.clone());
        let rng_before = context.rng.export_state();
        let mut sink = RecordingMmcStateSink::default();
        let summary = {
            let mut engine = MmcEngine::new(
                &mut context,
                MmcOptions {
                    extensions: Some(&mut session),
                    ..MmcOptions::default()
                },
            )
            .expect("engine");
            engine
                .run(
                    &AtomicBool::new(false),
                    &mut NoopMmcProgress,
                    &mut sink,
                    &ManualClock::default(),
                )
                .expect("run")
        };
        (summary, rng_before, context.rng.export_state(), events)
    };

    let (zero_one, zero_before, zero_after, zero_events) = run_one(&forced, Some(0.0), true);
    let (scaled_one, _, scaled_after, scale_events) = run_one(&forced, Some(1.0), true);
    assert_eq!(zero_one.cycles, 1);
    assert_eq!(scaled_one.cycles, 1);
    assert_ne!(zero_before, zero_after, "selection still consumes RNG");
    assert_ne!(
        zero_after, scaled_after,
        "zero scale must not consume the acceptance draw"
    );
    assert!(zero_one.mcs >= scaled_one.mcs);
    assert!(
        zero_events
            .borrow()
            .iter()
            .any(|event| event == "scale.scale:0:Ok(())")
    );
    assert!(scaled_one.mcs <= zero_one.mcs);
    assert!(
        scale_events
            .borrow()
            .iter()
            .any(|event| event.contains("has_delta=true"))
    );

    let (summary_zero, _, _, _) = run_one(&base, Some(0.0), false);
    let (baseline, _, _, _) = run_one(&base, None, false);
    assert_eq!(summary_zero.mcs, summary_zero.target_mcs);
    assert_eq!(baseline.mcs, baseline.target_mcs);
    assert!(
        summary_zero.cycles < baseline.cycles,
        "zero scale needs fewer cycles"
    );
    assert!(summary_zero.acceptance_rate > baseline.acceptance_rate);
}

#[test]
fn mmc_owns_completion_suppresses_target_and_equilibrium_until_request() {
    let mut job = job();
    // A break check that would normally stop a run much sooner.
    set_break_settings(&mut job, Some(1.0e9), Some(1), Some(1));
    job.settings.target_mcsp = 1000;
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("owner", &events);
    ext.owns = true;
    ext.request_completion_on = Some(("after_cycle", 5));
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut context = initialize(job);
    let mut sink = RecordingMmcStateSink::default();
    let mut progress = NoopMmcProgress;
    let summary = {
        let mut engine = MmcEngine::new(
            &mut context,
            MmcOptions {
                extensions: Some(&mut session),
                ..MmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut progress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("run")
    };
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert_eq!(summary.cycles, 5);
    assert!(summary.mcs < summary.target_mcs);
    assert_eq!(sink.writes.len(), 1);
    assert_eq!(sink.writes[0].reason, "completed");
    assert!(sink.writes[0].is_final);
    assert!(
        events
            .borrow()
            .iter()
            .any(|event| event.contains("owner.request_completion:after_cycle:Ok(())"))
    );
}

#[test]
fn resumed_owned_mmc_run_with_mcs_at_or_above_target_initializes_and_continues() {
    let base = job();
    let mut context = initialize(base.clone());
    let mut sink = RecordingMmcStateSink::default();
    let goals = {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopMmcProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("initial run");
        engine.goals()
    };
    assert!(context.counters.mcs >= goals.target_mcs);
    let resume = fresh_resume(&context);
    let mobile_count = context
        .lattice
        .particles()
        .iter()
        .filter(|particle| particle.get() != 0)
        .count() as u64;
    let mmc_resume = MmcResumeState {
        phase: MmcResumePhase::Run,
        goals: MmcGoals::for_mmc(base.settings.target_mcsp, mobile_count).expect("goals"),
        wall_time_s: 0.0,
        energy_samples: Vec::new(),
    };
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("resume", &events);
    ext.owns = true;
    ext.request_completion_on = Some(("after_cycle", 2));
    let mut session = build_session(&base, vec![Box::new(ext)]);
    let mut resumed = match SimulationContext::initialize(
        base.clone(),
        &ContextOptions {
            resume: Some(resume),
            ..ContextOptions::default()
        },
        None,
    )
    .expect("initialize resumed")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("Run resume must not be AlreadyCompleted"),
    };
    let start_cycles = resumed.counters.cycles;
    let summary = {
        let mut engine = MmcEngine::new(
            &mut resumed,
            MmcOptions {
                resume: Some(mmc_resume),
                completion_rule: MmcCompletionRule::ExtensionOwned,
                extensions: Some(&mut session),
                ..MmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopMmcProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("resumed run")
    };
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert_eq!(
        events
            .borrow()
            .iter()
            .filter(|e| e.as_str() == "resume.initialize" || e.starts_with("resume.initialize:"))
            .count(),
        1
    );
    assert_eq!(
        events
            .borrow()
            .iter()
            .filter(|e| e.as_str().starts_with("resume.after_cycle:"))
            .count(),
        2
    );
    assert_eq!(summary.cycles, start_cycles + 2);
    assert_eq!(
        events
            .borrow()
            .iter()
            .filter(|e| e.starts_with("resume.finalize:"))
            .count(),
        1
    );
}

#[test]
fn unowned_extension_session_at_or_above_target_initializes_finalizes_and_returns_already_completed()
 {
    let base = job();
    let mut context = initialize(base.clone());
    let mut sink = RecordingMmcStateSink::default();
    {
        let mut engine = MmcEngine::new(&mut context, MmcOptions::default()).expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopMmcProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("initial run");
    }
    let resume = fresh_resume(&context);
    let mobile_count = context
        .lattice
        .particles()
        .iter()
        .filter(|particle| particle.get() != 0)
        .count() as u64;
    let mmc_resume = MmcResumeState {
        phase: MmcResumePhase::Run,
        goals: MmcGoals::for_mmc(base.settings.target_mcsp, mobile_count).expect("goals"),
        wall_time_s: 0.0,
        energy_samples: Vec::new(),
    };
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("unowned", &events);
    ext.owns = false;
    let mut session = build_session(&base, vec![Box::new(ext)]);
    let mut resumed = match SimulationContext::initialize(
        base.clone(),
        &ContextOptions {
            resume: Some(resume),
            ..ContextOptions::default()
        },
        None,
    )
    .expect("initialize resumed")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("Run resume must not be AlreadyCompleted"),
    };
    let start_cycles = resumed.counters.cycles;
    let mut sink = EventSink {
        events: Rc::clone(&events),
        writes: 0,
    };
    let mut progress = NoopMmcProgress;
    let summary = {
        let mut engine = MmcEngine::new(
            &mut resumed,
            MmcOptions {
                resume: Some(mmc_resume),
                extensions: Some(&mut session),
                ..MmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut progress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("run")
    };
    assert_eq!(summary.abort, MmcAbort::AlreadyCompleted);
    assert_eq!(summary.cycles, start_cycles);
    let log = events.borrow();
    assert_eq!(
        log.iter()
            .filter(|e| e.starts_with("unowned.initialize"))
            .count(),
        1
    );
    assert_eq!(
        log.iter()
            .filter(|e| e.starts_with("unowned.finalize:"))
            .count(),
        1
    );
    assert_eq!(
        log.iter()
            .filter(|e| e.starts_with("unowned.before_cycle"))
            .count(),
        0
    );
    assert!(!log.iter().any(|e| e.starts_with("sink:")));
}

#[test]
fn mmc_completion_after_before_cycle_skips_cycle_and_after_cycle_includes_cycle() {
    for (hook, expected_cycles, expected_sink_reason) in [
        ("before_cycle", 0u64, "completed"),
        ("after_cycle", 1u64, "completed"),
    ] {
        let job = job();
        let events = Rc::new(RefCell::new(Vec::new()));
        let mut ext = TestExtension::new("early", &events);
        ext.owns = true;
        ext.request_completion_on = Some((hook, 1));
        let mut session = build_session(&job, vec![Box::new(ext)]);
        let mut context = initialize(job);
        let mut sink = RecordingMmcStateSink::default();
        let summary = {
            let mut engine = MmcEngine::new(
                &mut context,
                MmcOptions {
                    extensions: Some(&mut session),
                    ..MmcOptions::default()
                },
            )
            .expect("engine");
            engine
                .run(
                    &AtomicBool::new(false),
                    &mut NoopMmcProgress,
                    &mut sink,
                    &ManualClock::default(),
                )
                .expect("run")
        };
        assert_eq!(summary.abort, MmcAbort::Completed, "{hook}");
        assert_eq!(summary.cycles, expected_cycles, "{hook}");
        assert_eq!(sink.writes.len(), 1, "{hook}");
        assert_eq!(sink.writes[0].reason, expected_sink_reason, "{hook}");
        assert!(sink.writes[0].is_final);
        let log = events.borrow();
        let after = log
            .iter()
            .filter(|e| e.starts_with("early.after_cycle:"))
            .count();
        assert_eq!(
            after,
            usize::try_from(expected_cycles).expect("cycles"),
            "{hook}"
        );
    }
}

#[test]
fn mmc_extension_failure_exits_17_saves_error_state_and_finalizes_reverse() {
    let job = job();
    let events = Rc::new(RefCell::new(Vec::new()));
    let first = TestExtension::new("first", &events);
    let mut second = TestExtension::new("second", &events);
    second.panic_after_cycle = true;
    let mut session = build_session(&job, vec![Box::new(first), Box::new(second)]);
    let mut context = initialize(job);
    let mut sink = EventSink {
        events: Rc::clone(&events),
        writes: 0,
    };
    let error = {
        let mut engine = MmcEngine::new(
            &mut context,
            MmcOptions {
                extensions: Some(&mut session),
                ..MmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopMmcProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect_err("extension failure")
    };
    assert_eq!(error.exit_code().code(), 17);
    let log = events.borrow().clone();
    let init_first = log
        .iter()
        .position(|e| e.starts_with("first.initialize"))
        .expect("init first");
    let init_second = log
        .iter()
        .position(|e| e.starts_with("second.initialize"))
        .expect("init second");
    assert!(init_first < init_second);
    let finalize_first = log
        .iter()
        .position(|e| e.starts_with("first.finalize:"))
        .expect("finalize first");
    let finalize_second = log
        .iter()
        .position(|e| e.starts_with("second.finalize:"))
        .expect("finalize second");
    assert!(
        finalize_second < finalize_first,
        "finalize reverse: {log:#?}"
    );
    let error_state = log
        .iter()
        .position(|e| e.starts_with("sink:error:final=true"))
        .expect("error state");
    assert!(finalize_first < error_state);
    assert_eq!(
        log.iter()
            .filter(|e| e.starts_with("sink:error:final=true"))
            .count(),
        1
    );
}

#[test]
fn mmc_request_state_save_coalesces_and_is_unavailable_under_no_saving() {
    let mut job = job();
    job.settings.target_mcsp = 100;
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("saver", &events);
    ext.request_save_every_cycle_until = 3;
    let mut session = build_session(&job, vec![Box::new(ext)]);
    let mut context = initialize(job.clone());
    let mut sink = RecordingMmcStateSink::default();
    let summary = {
        let mut engine = MmcEngine::new(
            &mut context,
            MmcOptions {
                extensions: Some(&mut session),
                ..MmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopMmcProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("run")
    };
    assert_eq!(summary.abort, MmcAbort::Completed);
    let log = events.borrow();
    assert!(log.iter().any(|e| e == "saver.save:Ok(())"));
    // Multiple requests in the first block coalesce to one intermediate write plus the final write.
    assert_eq!(
        sink.writes.iter().filter(|write| !write.is_final).count(),
        1
    );
    assert_eq!(sink.writes.iter().filter(|write| write.is_final).count(), 1);

    let mut no_save = job;
    no_save.settings.flags = no_save
        .settings
        .flags
        .union(mocassin_types::SolverJobFlags::NO_SAVING);
    let events = Rc::new(RefCell::new(Vec::new()));
    let mut ext = TestExtension::new("nosave", &events);
    ext.request_save_every_cycle_until = 100;
    let mut session = build_session(&no_save, vec![Box::new(ext)]);
    let mut context = initialize(no_save);
    let mut sink = RecordingMmcStateSink::default();
    let summary = {
        let mut engine = MmcEngine::new(
            &mut context,
            MmcOptions {
                extensions: Some(&mut session),
                ..MmcOptions::default()
            },
        )
        .expect("engine");
        engine
            .run(
                &AtomicBool::new(false),
                &mut NoopMmcProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("no-saving run")
    };
    assert_eq!(summary.abort, MmcAbort::Completed);
    assert!(sink.writes.is_empty());
    assert!(
        events
            .borrow()
            .iter()
            .any(|e| e == "nosave.save:Err(Unavailable)")
    );
}
