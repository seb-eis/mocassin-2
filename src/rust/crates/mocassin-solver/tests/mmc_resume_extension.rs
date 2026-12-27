// SPDX-License-Identifier: MIT

//! Extension-owned MMC completion resume rule tests (spec 19D).

mod support;

use std::path::PathBuf;
use std::sync::Arc;
use std::sync::atomic::AtomicBool;

use mocassin_extension::{
    Extension, ExtensionCycleFacts, ExtensionError, ExtensionHost, ExtensionJobMetadata,
    ExtensionRunner, ExtensionSession, ExtensionSimulationKind,
};
use mocassin_rng::seed_hash;
use mocassin_solver::context::{ContextOptions, InitOutcome, ResumePhase, SimulationContext};
use mocassin_solver::mmc::{
    MmcAbort, MmcCompletionRule, MmcEngine, MmcGoals, MmcOptions, MmcResumePhase, MmcResumeState,
    MmcStateSink, MmcStateSinkError, MmcStateSnapshot,
};
use mocassin_solver::state::{FileStateSource, MmcFileStateSink, ResumeAdapter};
use mocassin_state::{McsPhase, StateReader, StateWriter};
use mocassin_types::{ExitCode, JobPackage};

use support::initialize;
use support::kmc::ManualClock;
use support::mmc::{NoopMmcProgress, RecordingMmcStateSink, three_site};
use support::state::TestDir;

struct EarlyComplete {
    owns: bool,
    requests: u8,
    completed: bool,
}
impl Extension for EarlyComplete {
    fn name(&self) -> &str {
        "early"
    }
    fn version(&self) -> &str {
        "1.0"
    }
    fn initialize(
        &mut self,
        host: &mut ExtensionHost<'_>,
        _config: &[u8],
    ) -> Result<(), ExtensionError> {
        host.owns_completion(self.owns)
            .map_err(|_| ExtensionError::hook("early", "initialize", "owns"))?;
        Ok(())
    }
    fn after_cycle(
        &mut self,
        host: &mut ExtensionHost<'_>,
        _facts: &ExtensionCycleFacts,
    ) -> Result<(), ExtensionError> {
        if self.requests > 0 && !self.completed {
            self.completed = true;
            host.request_completion()
                .map_err(|_| ExtensionError::hook("early", "after_cycle", "complete"))?;
        }
        Ok(())
    }
}

fn job() -> JobPackage {
    let mut job = three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    Arc::make_mut(&mut job.model).signature = "a".repeat(64);
    job.settings.target_mcsp = 10;
    job.settings.write_out_count = 0;
    job
}

fn metadata(job: &JobPackage) -> ExtensionJobMetadata {
    ExtensionJobMetadata::new(
        job.job_id,
        ExtensionSimulationKind::Mmc,
        job.model.signature.clone(),
        job.settings.temperature_k,
        job.settings.break_tolerance.unwrap_or(0.0),
        job.settings.target_mcsp,
        seed_hash(&job.seed),
        PathBuf::from("/safe/shard"),
        "0001".to_owned(),
    )
}

fn build_session(job: &JobPackage, owns: bool, requests: u8) -> ExtensionSession {
    let mut runner = ExtensionRunner::new();
    runner
        .push_builtin(
            Box::new(EarlyComplete {
                owns,
                requests,
                completed: false,
            }),
            b"{}".to_vec(),
        )
        .expect("push");
    ExtensionSession::new(runner, metadata(job))
}

/// Writes a `run.mcs` with `abort_reason=completed` and `mcs` below the job target.
fn early_completed_state(directory: &TestDir) -> (JobPackage, u64) {
    let job = job();
    let mut context = initialize(job.clone());
    let mut session = build_session(&job, true, 1);
    let mut sink = MmcFileStateSink::new(directory.path());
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
    assert!(
        summary.mcs < summary.target_mcs,
        "state must be below target"
    );
    (job, summary.mcs)
}

fn mutate_state(directory: &TestDir, mutate: impl FnOnce(&mut mocassin_state::McsState)) {
    let path = directory.path().join("run.mcs");
    let mut state = StateReader::new().read_path(&path).expect("read state");
    mutate(&mut state);
    StateWriter::new()
        .write_path(&state, &path)
        .expect("write state");
}

#[test]
fn completed_mmc_state_below_target_is_rejected_without_the_extension_option() {
    let directory = TestDir::new("mmc-ext-resume-normal");
    let (job, _mcs) = early_completed_state(&directory);
    let source = FileStateSource::new(directory.path());
    let error = source
        .load_mmc(&job)
        .expect_err("Normal rule rejects below target");
    assert_eq!(error.exit_code(), ExitCode::ModelError);
    let state = StateReader::new()
        .read_path(&directory.path().join("run.mcs"))
        .expect("state");
    assert!(ResumeAdapter::new(&job).adapt_mmc(&state).is_err());
    assert_eq!(state.metadata.abort_reason, "completed");
    assert!(state.metadata.mcs_count < 100);
}

#[test]
fn completed_mmc_state_below_target_is_accepted_with_the_extension_option() {
    let directory = TestDir::new("mmc-ext-resume-owned");
    let (job, _mcs) = early_completed_state(&directory);
    let loaded = FileStateSource::new(directory.path())
        .load_mmc_with_rule(&job, MmcCompletionRule::ExtensionOwned)
        .expect("ExtensionOwned accepts below target");
    assert_eq!(loaded.mmc.phase, MmcResumePhase::Completed);
    let state = StateReader::new()
        .read_path(&directory.path().join("run.mcs"))
        .expect("state");
    assert!(state.metadata.mcs_count < 100);
    let payload = ResumeAdapter::new(&job)
        .adapt_mmc_with_rule(&state, MmcCompletionRule::ExtensionOwned)
        .expect("adapter accepts ExtensionOwned");
    assert_eq!(payload.mmc.phase, MmcResumePhase::Completed);

    // Direct engine entry: a Completed MMC resume is rejected under Normal and returns AlreadyCompleted
    // under ExtensionOwned without running hooks or state writes.
    let mut run_resume = loaded.resume.clone();
    run_resume.phase = ResumePhase::Run;
    let mut context = match SimulationContext::initialize(
        job.clone(),
        &ContextOptions {
            resume: Some(run_resume),
            ..ContextOptions::default()
        },
        None,
    )
    .expect("context")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("Run-origin context"),
    };
    let options = |rule| MmcOptions {
        resume: Some(loaded.mmc.clone()),
        completion_rule: rule,
        ..MmcOptions::default()
    };
    assert!(MmcEngine::new(&mut context, options(MmcCompletionRule::Normal)).is_err());
    let mut engine = MmcEngine::new(&mut context, options(MmcCompletionRule::ExtensionOwned))
        .expect("ExtensionOwned engine");
    struct Count(usize);
    impl MmcStateSink for Count {
        fn write(&mut self, _snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError> {
            self.0 += 1;
            Ok(())
        }
    }
    let mut sink = Count(0);
    let summary = engine
        .run(
            &AtomicBool::new(false),
            &mut NoopMmcProgress,
            &mut sink,
            &ManualClock::default(),
        )
        .expect("entry completed");
    assert_eq!(summary.abort, MmcAbort::AlreadyCompleted);
    assert_eq!(sink.0, 0);
}

#[test]
fn extension_completion_option_does_not_accept_bad_binding_or_non_completed_reason() {
    let directory = TestDir::new("mmc-ext-resume-bad");
    let (_job, _mcs) = early_completed_state(&directory);
    // Bad binding (seed hash) still fails under ExtensionOwned.
    let bad_seed = TestDir::new("mmc-ext-resume-seed");
    let (seed_job, _) = early_completed_state(&bad_seed);
    mutate_state(&bad_seed, |state| {
        state.metadata.seed_hash = "0".repeat(64);
    });
    let error = FileStateSource::new(bad_seed.path())
        .load_mmc_with_rule(&seed_job, MmcCompletionRule::ExtensionOwned)
        .expect_err("bad binding");
    assert_eq!(error.exit_code(), ExitCode::ModelError);

    // Non-completed reason with break disabled is rejected, not misclassified as completed.
    let bad_reason = TestDir::new("mmc-ext-resume-reason");
    let (reason_job, _) = early_completed_state(&bad_reason);
    mutate_state(&bad_reason, |state| {
        state.metadata.abort_reason = "equilibrium".to_owned();
    });
    let error = FileStateSource::new(bad_reason.path())
        .load_mmc_with_rule(&reason_job, MmcCompletionRule::ExtensionOwned)
        .expect_err("equilibrium without break");
    assert_eq!(error.exit_code(), ExitCode::ModelError);

    // A run-phase reason remains a Run resume, never Completed.
    let run_phase = TestDir::new("mmc-ext-resume-run");
    let (run_job, _) = early_completed_state(&run_phase);
    mutate_state(&run_phase, |state| {
        state.metadata.abort_reason = "cancelled".to_owned();
    });
    let loaded = FileStateSource::new(run_phase.path())
        .load_mmc_with_rule(&run_job, MmcCompletionRule::ExtensionOwned)
        .expect("cancelled is Run");
    assert_eq!(loaded.mmc.phase, MmcResumePhase::Run);
}

#[test]
fn validate_only_default_rule_rejects_completed_below_target() {
    let directory = TestDir::new("mmc-ext-validate-only");
    let (job, _mcs) = early_completed_state(&directory);
    let error = FileStateSource::new(directory.path())
        .load_mmc(&job)
        .expect_err("validate-only uses Normal");
    assert_eq!(error.exit_code(), ExitCode::ModelError);
    let state = StateReader::new()
        .read_path(&directory.path().join("run.mcs"))
        .expect("state");
    assert_eq!(state.metadata.phase, McsPhase::Run);
    assert!(ResumeAdapter::new(&job).adapt_mmc(&state).is_err());

    // A Run-resume at/above target with a non-owning engine is AlreadyCompleted at entry.
    let mut above = three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    Arc::make_mut(&mut above.model).signature = "a".repeat(64);
    above.settings.target_mcsp = 1;
    above.settings.write_out_count = 0;
    let mut context = initialize(above.clone());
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
            .expect("complete");
    }
    let resume = support::mmc::fresh_resume(&context);
    let mobile_count = context
        .lattice
        .particles()
        .iter()
        .filter(|particle| particle.get() != 0)
        .count() as u64;
    let target_mcsp = above.settings.target_mcsp;
    let mmc_resume = MmcResumeState {
        phase: MmcResumePhase::Run,
        goals: MmcGoals::for_mmc(target_mcsp, mobile_count).expect("goals"),
        wall_time_s: 0.0,
        energy_samples: Vec::new(),
    };
    let mut resumed = match SimulationContext::initialize(
        above,
        &ContextOptions {
            resume: Some(resume),
            ..ContextOptions::default()
        },
        None,
    )
    .expect("resume")
    {
        InitOutcome::Ready(context) => *context,
        InitOutcome::AlreadyCompleted { .. } => panic!("Run resume"),
    };
    struct Count(usize);
    impl MmcStateSink for Count {
        fn write(&mut self, _snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError> {
            self.0 += 1;
            Ok(())
        }
    }
    let mut sink = Count(0);
    let summary = {
        let mut engine = MmcEngine::new(
            &mut resumed,
            MmcOptions {
                resume: Some(mmc_resume),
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
            .expect("already completed")
    };
    assert_eq!(summary.abort, MmcAbort::AlreadyCompleted);
    assert_eq!(sink.0, 0);
}
