// SPDX-License-Identifier: MIT

//! Prefixed `.mcs` file-name acceptance for the solver-side state adapters.

mod support;

use std::fs;
use std::sync::atomic::AtomicBool;

use mocassin_solver::context::ResumePhase;
use mocassin_solver::kmc::{KmcAbort, KmcEngine, KmcError, KmcOptions, KmcSummary, StateSink};
use mocassin_solver::state::{FileStateSink, FileStateSource, StateSourceError};
use mocassin_types::{ExitCode, JobPackage};

use support::initialize;
use support::kmc::{ManualClock, NoopProgress, enable_prerun, reversible_pair_job};
use support::state::TestDir;

fn options<'a>() -> KmcOptions<'a> {
    KmcOptions {
        frequency_precheck: false,
        ..KmcOptions::default()
    }
}

fn job() -> JobPackage {
    let mut job = reversible_pair_job(1e-16);
    job.settings.target_mcsp = 100;
    job.settings.write_out_count = 0;
    job.settings.pre_run_mcsp = 0;
    job.settings.time_limit_s = None;
    job.settings.min_success_rate = None;
    job.settings.normalization_energy_ev = None;
    job
}

fn prerun_job() -> JobPackage {
    let mut job = job();
    enable_prerun(&mut job, 10);
    job
}

fn run_complete(job: JobPackage, sink: &mut dyn StateSink) -> KmcSummary {
    let mut context = initialize(job);
    let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
    engine
        .run(
            &AtomicBool::new(false),
            &mut NoopProgress,
            sink,
            &ManualClock::default(),
        )
        .expect("run")
}

#[test]
fn prefixed_sink_writes_prefixed_run_and_prerun_files() {
    let directory = TestDir::new("prefixed-sink");
    let mut sink = FileStateSink::with_prefix(directory.path(), "00123");
    run_complete(prerun_job(), &mut sink);

    assert!(directory.path().join("00123-run.mcs").is_file());
    assert!(directory.path().join("00123-prerun.mcs").is_file());
    assert!(!directory.path().join("run.mcs").exists());
    assert!(!directory.path().join("prerun.mcs").exists());
}

#[test]
fn prefixed_source_selects_run_before_prerun() {
    let directory = TestDir::new("prefixed-select");
    let mut sink = FileStateSink::with_prefix(directory.path(), "00123");
    run_complete(prerun_job(), &mut sink);

    let source = FileStateSource::with_prefix(directory.path(), "00123");
    assert_eq!(source.select().expect("select"), Some(source.run_path()));
    assert_eq!(source.run_path(), directory.path().join("00123-run.mcs"));
    assert_eq!(
        source.prerun_path(),
        directory.path().join("00123-prerun.mcs")
    );
}

#[test]
fn prefixed_source_loads_a_prefixed_state() {
    let directory = TestDir::new("prefixed-load");
    let mut sink = FileStateSink::with_prefix(directory.path(), "00123");
    run_complete(prerun_job(), &mut sink);

    let job = prerun_job();
    let loaded = FileStateSource::with_prefix(directory.path(), "00123")
        .load_kmc(&job)
        .expect("prefixed state loads");
    assert_eq!(loaded.path, directory.path().join("00123-run.mcs"));
    assert_eq!(loaded.resume.job_id, job.job_id);
}

#[test]
fn prefixed_source_rejects_a_phase_file_mismatch() {
    let directory = TestDir::new("prefixed-mismatch");
    let mut sink = FileStateSink::with_prefix(directory.path(), "00123");
    run_complete(prerun_job(), &mut sink);
    fs::copy(
        directory.path().join("00123-run.mcs"),
        directory.path().join("00123-prerun.mcs"),
    )
    .expect("copy run state over prerun");
    fs::remove_file(directory.path().join("00123-run.mcs")).expect("remove run state");

    let error = FileStateSource::with_prefix(directory.path(), "00123")
        .load_kmc(&prerun_job())
        .expect_err("phase mismatch");
    assert!(matches!(error, StateSourceError::PhaseFileMismatch { .. }));
    assert_eq!(error.exit_code(), ExitCode::ModelError);
}

#[test]
fn prefixed_source_names_the_expected_files_when_missing() {
    let directory = TestDir::new("prefixed-missing");
    let error = FileStateSource::with_prefix(directory.path(), "00123")
        .load_kmc(&job())
        .expect_err("missing state");
    let text = error.to_string();
    assert!(text.contains("00123-run.mcs"), "{text}");
    assert!(text.contains("00123-prerun.mcs"), "{text}");
}

#[test]
fn unprefixed_constructors_keep_the_default_names() {
    let directory = TestDir::new("unprefixed-names");
    let sink = FileStateSink::new(directory.path());
    assert_eq!(sink.run_path(), directory.path().join("run.mcs"));
    assert_eq!(sink.prerun_path(), directory.path().join("prerun.mcs"));

    let source = FileStateSource::new(directory.path());
    assert_eq!(source.run_path(), directory.path().join("run.mcs"));
    assert_eq!(source.prerun_path(), directory.path().join("prerun.mcs"));
}

#[test]
fn prefixed_source_loads_a_cancelled_prefixed_state() {
    let directory = TestDir::new("prefixed-cancelled");
    let job = prerun_job();
    let mut context = initialize(job.clone());
    let cancel = AtomicBool::new(true);
    let mut sink = FileStateSink::with_prefix(directory.path(), "00123");
    let summary = {
        let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
        engine
            .run(
                &cancel,
                &mut NoopProgress,
                &mut sink,
                &ManualClock::default(),
            )
            .expect("run")
    };
    assert_eq!(summary.abort, KmcAbort::Cancelled);
    assert!(directory.path().join("00123-prerun.mcs").is_file());
    assert!(!directory.path().join("00123-run.mcs").exists());

    let loaded = FileStateSource::with_prefix(directory.path(), "00123")
        .load_kmc(&job)
        .expect("cancelled prerun loads");
    assert_eq!(loaded.path, directory.path().join("00123-prerun.mcs"));
    assert_eq!(loaded.resume.phase, ResumePhase::Prerun);
}

#[cfg(unix)]
#[test]
fn prefixed_sink_rejects_a_symlinked_state_file() {
    use std::os::unix::fs::symlink;

    let directory = TestDir::new("prefixed-symlink");
    let outside = directory.path().join("outside.mcs");
    symlink(&outside, directory.path().join("00123-run.mcs")).expect("symlink");
    let mut context = initialize(job());
    let mut sink = FileStateSink::with_prefix(directory.path(), "00123");
    let result = {
        let mut engine = KmcEngine::new(&mut context, options()).expect("engine");
        engine.run(
            &AtomicBool::new(false),
            &mut NoopProgress,
            &mut sink,
            &ManualClock::default(),
        )
    };
    assert!(matches!(result, Err(KmcError::StateSink(_))));
    assert!(!outside.exists());
}

fn mmc_prefixed_job() -> JobPackage {
    let mut job = support::mmc::three_site(false, 0.0, [1, 2, 2], 1000.0, 3);
    std::sync::Arc::make_mut(&mut job.model).signature = "a".repeat(64);
    job.settings.target_mcsp = 1;
    job.settings.write_out_count = 0;
    job
}

fn run_prefixed_mmc(
    job: JobPackage,
    directory: &support::state::TestDir,
    prefix: &str,
) -> mocassin_solver::mmc::MmcSummary {
    let mut context = support::initialize(job);
    let mut sink = mocassin_solver::state::MmcFileStateSink::with_prefix(directory.path(), prefix);
    let mut engine = mocassin_solver::mmc::MmcEngine::new(
        &mut context,
        mocassin_solver::mmc::MmcOptions::default(),
    )
    .expect("engine");
    engine
        .run(
            &std::sync::atomic::AtomicBool::new(false),
            &mut support::mmc::NoopMmcProgress,
            &mut sink,
            &support::kmc::ManualClock::default(),
        )
        .expect("run")
}

#[test]
fn prefixed_mmc_sink_writes_prefixed_run_file() {
    let directory = support::state::TestDir::new("prefixed-mmc-sink");
    let summary = run_prefixed_mmc(mmc_prefixed_job(), &directory, "00123");
    assert_eq!(summary.abort, mocassin_solver::mmc::MmcAbort::Completed);
    assert!(directory.path().join("00123-run.mcs").is_file());
    assert!(!directory.path().join("run.mcs").exists());
    assert!(!directory.path().join("00123-prerun.mcs").exists());
}

#[test]
fn prefixed_mmc_source_loads_prefixed_run_without_prerun_fallback() {
    let directory = support::state::TestDir::new("prefixed-mmc-source");
    run_prefixed_mmc(mmc_prefixed_job(), &directory, "00123");
    let job = mmc_prefixed_job();
    let source = FileStateSource::with_prefix(directory.path(), "00123");
    let loaded = source.load_mmc(&job).expect("prefixed run loads");
    assert_eq!(loaded.path, directory.path().join("00123-run.mcs"));
    assert_eq!(
        loaded.mmc.phase,
        mocassin_solver::mmc::MmcResumePhase::Completed
    );

    let bytes = fs::read(directory.path().join("00123-run.mcs")).expect("run bytes");
    fs::write(directory.path().join("00123-prerun.mcs"), &bytes).expect("prerun copy");
    fs::remove_file(directory.path().join("00123-run.mcs")).expect("remove run");
    let error = source.load_mmc(&job).expect_err("no prerun fallback");
    assert!(matches!(error, StateSourceError::NoMmcStateFile { .. }));
}

#[test]
fn prefixed_mmc_sink_rejects_a_symlinked_state_file() {
    #[cfg(unix)]
    {
        use std::os::unix::fs::symlink;
        let directory = support::state::TestDir::new("prefixed-mmc-symlink");
        let target = directory.path().join("target");
        fs::write(&target, b"untouched").expect("target");
        symlink(&target, directory.path().join("00123-run.mcs")).expect("symlink");
        let mut context = support::initialize(mmc_prefixed_job());
        let mut sink =
            mocassin_solver::state::MmcFileStateSink::with_prefix(directory.path(), "00123");
        let mut engine = mocassin_solver::mmc::MmcEngine::new(
            &mut context,
            mocassin_solver::mmc::MmcOptions::default(),
        )
        .expect("engine");
        let error = engine
            .run(
                &std::sync::atomic::AtomicBool::new(false),
                &mut support::mmc::NoopMmcProgress,
                &mut sink,
                &support::kmc::ManualClock::default(),
            )
            .expect_err("symlink rejected");
        assert_eq!(error.exit_code().code(), 16);
        assert_eq!(fs::read(&target).expect("target bytes"), b"untouched");
    }
}
