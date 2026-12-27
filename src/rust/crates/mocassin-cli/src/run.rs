// SPDX-License-Identifier: MIT

//! The single-job KMC run and validate-only paths.

use std::fs::{self, File, OpenOptions};
use std::io::{self, Write};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};
use std::time::Instant;

use mocassin_extension::{ExtensionError, ExtensionJobMetadata, ExtensionSession};
use mocassin_msl::Package;
use mocassin_rng::seed_hash;
use mocassin_solver::clock::SystemClock;
use mocassin_solver::context::{
    ContextOptions, InitOutcome, ParticleCounters, SimulationContext, ValidationOutcome,
};
use mocassin_solver::kmc::{
    KmcEngine, KmcError, KmcOptions, KmcPhase, KmcProgress, KmcStatisticsSnapshot, KmcSummary,
    ProgressSink, StatePhase, StateSink, StateSnapshot,
};
use mocassin_solver::state::{FileStateSink, FileStateSource};
use mocassin_types::{ExitCode, ReaderLimits, SimulationKind, SolverJobFlags};

use crate::cli::{Cli, LogFormat};
use crate::events::EventWriter;
use crate::extensions::{self, BuiltinProvider, NoBuiltins, PendingExtension, PreloadError};
use crate::logging::{self, SharedWriter};
use crate::shard::{self, Redirect, Shard};
use crate::signal::SignalGuard;
use crate::solver_json::{self, CountersSummary, SolverSummary, StatePaths};
use crate::statistics::{DumpCadence, StatisticsWriter};

/// Rejects extension options and bad job ids in the write-free paths (`--dry-run`, `--validate-only`).
#[must_use]
pub fn reject_unsupported(cli: &Cli) -> Option<ExitCode> {
    if !cli.extension.is_empty() || cli.extension_config.is_some() {
        eprintln!("error: extension options are not allowed with --dry-run or --validate-only");
        return Some(ExitCode::InvalidArguments);
    }
    if !shard::valid_job_id(cli.job) {
        eprintln!("error: the job id must be in 1..=99999");
        return Some(ExitCode::InvalidArguments);
    }
    None
}

fn validate_job_id(cli: &Cli) -> Option<ExitCode> {
    if !shard::valid_job_id(cli.job) {
        eprintln!("error: the job id must be in 1..=99999");
        return Some(ExitCode::InvalidArguments);
    }
    None
}

/// Runs one KMC job.
pub fn execute(cli: &Cli) -> ExitCode {
    execute_with_builtins(cli, &NoBuiltins)
}

/// Runs one KMC job with the supplied built-in extension registry (19D registers `mmcfe`).
pub(crate) fn execute_with_builtins(cli: &Cli, builtins: &dyn BuiltinProvider) -> ExitCode {
    #[cfg(debug_assertions)]
    {
        if let Ok(path) = std::env::var("MOCASSIN_SIM_TEST_PID_FILE") {
            let _ = fs::write(path, std::process::id().to_string());
        }
        if let Ok(count) = std::env::var("MOCASSIN_SIM_TEST_STDERR_BYTES")
            && let Ok(count) = count.parse::<usize>()
        {
            let payload = vec![b'x'; count];
            let mut stderr = io::stderr();
            let _ = stderr.write_all(&payload);
            let _ = stderr.flush();
        }
        if std::env::var("MOCASSIN_SIM_TEST_PANIC_JOB")
            .ok()
            .and_then(|value| value.parse::<u32>().ok())
            == Some(cli.job)
        {
            panic!("MOCASSIN_SIM_TEST_PANIC_JOB");
        }
    }
    let started = Instant::now();
    if let Some(code) = validate_job_id(cli) {
        return code;
    }
    let cli_config = match extensions::parse_cli_config(cli.extension_config.as_deref()) {
        Ok(config) => config,
        Err(error) => {
            eprintln!("error: {error}");
            return ExitCode::InvalidArguments;
        }
    };
    let selectors = match cli
        .extension
        .iter()
        .map(|path| extensions::parse_selector(path))
        .collect::<Result<Vec<_>, _>>()
    {
        Ok(selectors) => selectors,
        Err(message) => {
            eprintln!("error: {message}");
            return ExitCode::InvalidArguments;
        }
    };
    if cli.io.is_none() && cli.io_root.is_none() {
        eprintln!("error: a run needs --io <shard-dir> or --io-root <jobs-root>");
        return ExitCode::InvalidArguments;
    }

    let signals = match SignalGuard::install() {
        Ok(signals) => signals,
        Err(error) => {
            eprintln!("error: could not install signal handlers: {error}");
            return ExitCode::InternalError;
        }
    };

    let package = match Package::open_readonly(&cli.db, ReaderLimits::default()) {
        Ok(package) => package,
        Err(error) => {
            eprintln!("error: {error}");
            return error.exit_code();
        }
    };
    let job_ids = match package.job_ids() {
        Ok(ids) => ids,
        Err(error) => {
            eprintln!("error: {error}");
            return error.exit_code();
        }
    };
    let package_max = job_ids.last().copied().unwrap_or(0);

    let mut job = match package.load_job_with_seed(cli.job, cli.seed) {
        Ok(job) => job,
        Err(error) => {
            eprintln!("error: {error}");
            return error.exit_code();
        }
    };
    let job_id = job.job_id;
    let seed_hash = seed_hash(&job.seed);
    if signals.cancel_requested() {
        eprintln!("cancelled before the run");
        return ExitCode::Cancelled;
    }
    if job.kind == SimulationKind::Mmc {
        eprintln!(
            "error: unsupported: the 19A run path implements KMC only; the MMC run path and CLI MMC resume are 19D"
        );
        return ExitCode::InvalidArguments;
    }

    let shard = match shard::resolve(
        cli.io.as_deref(),
        cli.io_root.as_deref(),
        job_id,
        package_max,
    ) {
        Ok(shard) => shard,
        Err(message) => {
            eprintln!("error: {message}");
            return ExitCode::InvalidArguments;
        }
    };
    let redirects = match resolve_redirects(cli, &shard) {
        Ok(redirects) => redirects,
        Err(message) => {
            eprintln!("error: {message}");
            return ExitCode::InvalidArguments;
        }
    };
    let extensions_requested = !selectors.is_empty();
    let mut extension_metadata: Option<ExtensionJobMetadata> = None;
    let mut pending_extensions: Vec<PendingExtension> = Vec::new();
    let mut deferred_extension_error: Option<ExtensionError> = None;
    if extensions_requested {
        if let Err(message) = extensions::ensure_utf8_shard_dir(&shard) {
            eprintln!("error: {message}");
            return ExitCode::InvalidArguments;
        }
        if let Err(message) = extensions::validate_builtin_selectors(&selectors, builtins) {
            eprintln!("error: {message}");
            return ExitCode::InvalidArguments;
        }
        extension_metadata = Some(extensions::build_job_metadata(&job, &shard));
        pending_extensions = extensions::pending_slots(&selectors);
        match extensions::preload_for_config(&mut pending_extensions, cli_config.as_ref()) {
            Ok(()) => {}
            Err(PreloadError::InvalidArguments(message)) => {
                eprintln!("error: {message}");
                return ExitCode::InvalidArguments;
            }
            Err(PreloadError::Extension(error)) => {
                deferred_extension_error = Some(error);
            }
        }
    }
    if let Err(error) = fs::create_dir_all(&shard.directory) {
        eprintln!(
            "error: could not create the shard {}: {error}",
            shard.directory.display()
        );
        return ExitCode::IoError;
    }

    let job_stdout = shard.directory.join(format!("{}-stdout.log", shard.prefix));
    let job_stderr = shard.directory.join(format!("{}-stderr.log", shard.prefix));
    let job_stdout_sink = match open_append(&job_stdout) {
        Ok(file) => file,
        Err(error) => {
            return finish_io_setup_failure(
                &shard,
                job_id,
                &seed_hash,
                format!("could not open {}: {error}", job_stdout.display()),
                started,
            );
        }
    };
    let job_stderr_sink = match open_append(&job_stderr) {
        Ok(file) => file,
        Err(error) => {
            return finish_io_setup_failure(
                &shard,
                job_id,
                &seed_hash,
                format!("could not open {}: {error}", job_stderr.display()),
                started,
            );
        }
    };
    let process_stdout = match redirects.stdout.as_deref() {
        Some(path) if path == job_stdout => None,
        Some(path) => match open_append(path) {
            Ok(file) => Some(Box::new(file) as Box<dyn Write + Send>),
            Err(error) => {
                return finish_io_setup_failure(
                    &shard,
                    job_id,
                    &seed_hash,
                    format!("could not open {}: {error}", path.display()),
                    started,
                );
            }
        },
        None => Some(Box::new(io::stdout()) as Box<dyn Write + Send>),
    };
    let process_stderr = match redirects.log.as_deref() {
        Some(path) if path == job_stderr => None,
        Some(path) => match open_append(path) {
            Ok(file) => Some(Box::new(file) as Box<dyn Write + Send>),
            Err(error) => {
                return finish_io_setup_failure(
                    &shard,
                    job_id,
                    &seed_hash,
                    format!("could not open {}: {error}", path.display()),
                    started,
                );
            }
        },
        None => Some(Box::new(io::stderr()) as Box<dyn Write + Send>),
    };

    let mut log_sinks: Vec<Box<dyn Write + Send>> = vec![Box::new(job_stderr_sink)];
    if let Some(sink) = process_stderr {
        log_sinks.push(sink);
    }
    let log_writer = SharedWriter::new(log_sinks);
    let events = if cli.log_format == LogFormat::Json {
        EventWriter::new(log_writer.clone(), job_id)
    } else {
        EventWriter::disabled(job_id)
    };
    logging::init_with(log_writer, cli.log_level, cli.log_format);
    events.started();
    let mut stat_sinks: Vec<Box<dyn Write + Send>> = vec![Box::new(job_stdout_sink)];
    if let Some(sink) = process_stdout {
        stat_sinks.push(sink);
    }
    let mut stats = StatisticsWriter::new(SharedWriter::new(stat_sinks));

    tracing::info!(
        job_id,
        kind = "kmc",
        model_signature = %job.model.signature,
        seed_hash = %seed_hash,
        shard = %shard.directory.display(),
        prefix = %shard.prefix,
        "job loaded"
    );
    if cli.threads.is_some_and(|threads| threads > 1) {
        tracing::info!(
            threads = cli.threads,
            "parallel initialization is not implemented; the trajectory is single-threaded"
        );
    }
    if cli.no_extensions {
        tracing::debug!("--no-extensions guarantees a pure run");
    }
    if let Some(limit) = cli.jump_log_max_ev {
        tracing::debug!(limit, "jump-log histogram upper edge");
    }
    check_free_space(&shard.directory);

    let mut extension_session: Option<ExtensionSession> = None;
    if extensions_requested {
        if let Some(error) = deferred_extension_error.take() {
            return finish_extension_setup_failure(
                &shard,
                job_id,
                &seed_hash,
                error,
                started,
                Some(&events),
            );
        }
        let metadata = extension_metadata
            .take()
            .expect("extension metadata is built when an extension is selected");
        match extensions::build_extension_session(
            &mut pending_extensions,
            cli_config.as_ref(),
            &job,
            metadata,
            builtins,
        ) {
            Ok(session) => extension_session = Some(session),
            Err(error) => {
                return finish_extension_setup_failure(
                    &shard,
                    job_id,
                    &seed_hash,
                    error,
                    started,
                    Some(&events),
                );
            }
        }
    }

    let mut loaded = None;
    let state = Arc::new(Mutex::new(StatePaths::default()));
    if !cli.no_state {
        let source = FileStateSource::with_prefix(&shard.directory, &shard.prefix);
        match source.select() {
            Ok(Some(path)) => {
                {
                    let mut current = state.lock().expect("state paths");
                    if path == source.run_path() {
                        current.run = Some(format!("{}-run.mcs", shard.prefix));
                    } else if path == source.prerun_path() {
                        current.prerun = Some(format!("{}-prerun.mcs", shard.prefix));
                    }
                }
                match source.load_kmc(&job) {
                    Ok(loaded_resume) => {
                        tracing::info!(path = %path.display(), "resume state selected");
                        loaded = Some(loaded_resume);
                    }
                    Err(error) => {
                        return finish_failure(
                            &shard,
                            job_id,
                            error.exit_code(),
                            "error",
                            &seed_hash,
                            error.to_string(),
                            &state_snapshot(&state),
                            started,
                            Some(&events),
                        );
                    }
                }
            }
            Ok(None) => tracing::debug!("no resume state; starting fresh"),
            Err(error) => {
                tracing::error!(%error, "resume selection failed");
                return finish_failure(
                    &shard,
                    job_id,
                    error.exit_code(),
                    "error",
                    &seed_hash,
                    error.to_string(),
                    &state_snapshot(&state),
                    started,
                    Some(&events),
                );
            }
        }
    }

    if cli.no_state {
        job.settings.flags = job.settings.flags.union(SolverJobFlags::NO_SAVING);
    }
    let resume = loaded.as_ref().map(|loaded| loaded.resume.clone());
    let options = ContextOptions {
        resume,
        ..ContextOptions::default()
    };
    let outcome = match SimulationContext::initialize(job, &options, Some(signals.cancel())) {
        Ok(outcome) => outcome,
        Err(error) => {
            tracing::error!(%error, "context initialization failed");
            return finish_failure(
                &shard,
                job_id,
                error.exit_code(),
                "error",
                &seed_hash,
                error.to_string(),
                &state_snapshot(&state),
                started,
                Some(&events),
            );
        }
    };

    match outcome {
        InitOutcome::AlreadyCompleted { .. } => {
            let counters = loaded.as_ref().map(|loaded| {
                counters_from_slice(
                    &loaded.resume.counters,
                    loaded.resume.cycles,
                    loaded.resume.mcs,
                )
            });
            let simulated_time_s = loaded
                .as_ref()
                .map_or(0.0, |loaded| loaded.resume.simulated_time_s);
            tracing::info!("run is already complete");
            finish_success(
                &shard,
                job_id,
                ExitCode::AlreadyCompleted,
                "completed",
                &seed_hash,
                counters,
                simulated_time_s,
                0.0,
                &state_snapshot(&state),
                Some(&events),
            )
        }
        InitOutcome::Ready(mut context) => {
            let engine_options = KmcOptions {
                jump_log_max_ev: cli.jump_log_max_ev.unwrap_or(5.0),
                resume: loaded.as_ref().map(|loaded| loaded.kmc.clone()),
                extensions: extension_session.as_mut(),
                ..KmcOptions::default()
            };
            let mut engine = match KmcEngine::new(&mut context, engine_options) {
                Ok(engine) => engine,
                Err(error) => {
                    tracing::error!(%error, "engine construction failed");
                    return finish_failure(
                        &shard,
                        job_id,
                        error.exit_code(),
                        "error",
                        &seed_hash,
                        error.to_string(),
                        &state_snapshot(&state),
                        started,
                        Some(&events),
                    );
                }
            };
            let mut sink = builtins.wrap_state_sink(Box::new(RecordingSink::new(
                FileStateSink::with_prefix(&shard.directory, &shard.prefix),
                shard.prefix.clone(),
                Arc::clone(&state),
            )));
            let dump = signals.dump_flag();
            let result;
            let counters;
            {
                let mut progress = CliProgress::new(&mut stats, dump, Arc::clone(&state), &events);
                result = engine.run(
                    signals.cancel(),
                    &mut progress,
                    sink.as_mut(),
                    &SystemClock::new(),
                );
                counters = counters_from_context(engine.context());
            }
            let final_state = state_snapshot(&state);
            match result {
                Ok(summary) => {
                    stats.write_final(
                        &summary,
                        engine.context(),
                        engine.statistics(),
                        &final_state,
                        i32::from(summary.exit_code().code()),
                    );
                    finish_success(
                        &shard,
                        job_id,
                        summary.exit_code(),
                        summary.abort.reason(),
                        &seed_hash,
                        Some(counters),
                        summary.simulated_time_s,
                        summary.wall_time_s,
                        &final_state,
                        Some(&events),
                    )
                }
                Err(error) => {
                    stats.write_final_error(
                        &error,
                        engine.context(),
                        engine.statistics(),
                        &final_state,
                        started.elapsed().as_secs_f64(),
                    );
                    tracing::error!(%error, "KMC run failed");
                    let solver_error = match &error {
                        KmcError::Extension(extension_error) => {
                            extension_error.summary().to_owned()
                        }
                        _ => error.to_string(),
                    };
                    finish_failure(
                        &shard,
                        job_id,
                        error.exit_code(),
                        "error",
                        &seed_hash,
                        solver_error,
                        &final_state,
                        started,
                        Some(&events),
                    )
                }
            }
        }
    }
}

/// Runs the phase-0/1 validation only.
pub fn validate_only(cli: &Cli) -> ExitCode {
    if let Some(code) = reject_unsupported(cli) {
        return code;
    }
    let signals = match SignalGuard::install() {
        Ok(signals) => signals,
        Err(error) => {
            eprintln!("error: could not install signal handlers: {error}");
            return ExitCode::InternalError;
        }
    };
    let package = match Package::open_readonly(&cli.db, ReaderLimits::default()) {
        Ok(package) => package,
        Err(error) => {
            eprintln!("error: {error}");
            return error.exit_code();
        }
    };
    let job_ids = match package.job_ids() {
        Ok(ids) => ids,
        Err(error) => {
            eprintln!("error: {error}");
            return error.exit_code();
        }
    };
    let package_max = job_ids.last().copied().unwrap_or(0);
    let job = match package.load_job_with_seed(cli.job, cli.seed) {
        Ok(job) => job,
        Err(error) => {
            eprintln!("error: {error}");
            return error.exit_code();
        }
    };
    if signals.cancel_requested() {
        eprintln!("cancelled before validation");
        return ExitCode::Cancelled;
    }

    let mut resume = None;
    if !cli.no_state
        && job.kind == SimulationKind::Kmc
        && (cli.io.is_some() || cli.io_root.is_some())
    {
        let shard = match shard::resolve(
            cli.io.as_deref(),
            cli.io_root.as_deref(),
            job.job_id,
            package_max,
        ) {
            Ok(shard) => shard,
            Err(message) => {
                eprintln!("error: {message}");
                return ExitCode::InvalidArguments;
            }
        };
        let source = FileStateSource::with_prefix(&shard.directory, &shard.prefix);
        match source.select() {
            Ok(Some(_)) => match source.load_kmc(&job) {
                Ok(loaded) => resume = Some(loaded.resume),
                Err(error) => {
                    eprintln!("error: {error}");
                    return error.exit_code();
                }
            },
            Ok(None) => {}
            Err(error) => {
                eprintln!("error: {error}");
                return error.exit_code();
            }
        }
    }

    let options = ContextOptions {
        resume,
        ..ContextOptions::default()
    };
    match SimulationContext::validate(job, &options, Some(signals.cancel())) {
        Ok(ValidationOutcome::Valid) => {
            println!("validation: ok");
        }
        Ok(ValidationOutcome::AlreadyCompleted { .. }) => {
            println!("validation: already-completed");
        }
        Err(error) => {
            eprintln!("error: {error}");
            return error.exit_code();
        }
    }
    println!(
        "validation: phase-0/1 only; a run may still fail in engine/resume checks or later context phases"
    );
    ExitCode::Completed
}

struct Redirects {
    stdout: Option<PathBuf>,
    log: Option<PathBuf>,
}

fn resolve_redirects(cli: &Cli, shard: &Shard) -> Result<Redirects, String> {
    let stdout = cli
        .stdout
        .as_deref()
        .map(|name| {
            shard::validate_redirect(name, shard, Redirect::Stdout, cli.log_file.as_deref())
                .map(|name| shard.directory.join(name))
        })
        .transpose()?;
    let log = cli
        .log_file
        .as_deref()
        .map(|name| {
            shard::validate_redirect(name, shard, Redirect::Log, cli.stdout.as_deref())
                .map(|name| shard.directory.join(name))
        })
        .transpose()?;
    Ok(Redirects { stdout, log })
}

fn open_append(path: &Path) -> io::Result<File> {
    if let Ok(metadata) = fs::symlink_metadata(path)
        && metadata.file_type().is_symlink()
    {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "refusing to write through a symlinked job file",
        ));
    }
    OpenOptions::new().append(true).create(true).open(path)
}

fn low_space_warning(total_bytes: u64, available_bytes: u64) -> bool {
    total_bytes > 0 && u128::from(available_bytes) * 10 < u128::from(total_bytes)
}

fn check_free_space(path: &Path) {
    match (fs4::total_space(path), fs4::available_space(path)) {
        (Ok(total), Ok(available)) => {
            if low_space_warning(total, available) {
                tracing::warn!(
                    total_bytes = total,
                    available_bytes = available,
                    "free space is below 10%; the run continues without deleting anything"
                );
            }
        }
        (Err(error), _) | (_, Err(error)) => {
            tracing::debug!(%error, "free-space statistic unavailable");
        }
    }
}

fn finish_extension_setup_failure(
    shard: &Shard,
    job_id: u32,
    seed_hash: &str,
    error: ExtensionError,
    started: Instant,
    events: Option<&EventWriter>,
) -> ExitCode {
    tracing::error!(extension_error = %error.diagnostic(), "extension error");
    finish_failure(
        shard,
        job_id,
        ExitCode::ExtensionError,
        "error",
        seed_hash,
        error.summary().to_owned(),
        &StatePaths::default(),
        started,
        events,
    )
}

struct RecordingSink {
    inner: FileStateSink,
    prefix: String,
    state: Arc<Mutex<StatePaths>>,
}

impl RecordingSink {
    fn new(inner: FileStateSink, prefix: String, state: Arc<Mutex<StatePaths>>) -> Self {
        Self {
            inner,
            prefix,
            state,
        }
    }
}

fn state_snapshot(state: &Arc<Mutex<StatePaths>>) -> StatePaths {
    state.lock().expect("state paths").clone()
}

impl StateSink for RecordingSink {
    fn write(
        &mut self,
        snapshot: StateSnapshot<'_>,
    ) -> Result<(), mocassin_solver::kmc::StateSinkError> {
        let phase = snapshot.phase;
        let abort_reason = snapshot.abort_reason;
        let is_final = snapshot.is_final;
        self.inner.write(snapshot)?;
        tracing::debug!(
            phase = match phase {
                StatePhase::Prerun => "prerun",
                StatePhase::Main => "main",
            },
            reason = abort_reason,
            is_final,
            "state written"
        );
        let mut state = self.state.lock().expect("state paths");
        match phase {
            StatePhase::Prerun => {
                if state.prerun.is_none() {
                    state.prerun = Some(format!("{}-prerun.mcs", self.prefix));
                }
            }
            StatePhase::Main => {
                if state.run.is_none() {
                    state.run = Some(format!("{}-run.mcs", self.prefix));
                }
            }
        }
        Ok(())
    }
}

struct CliProgress<'a> {
    stats: &'a mut StatisticsWriter,
    dump: Arc<AtomicBool>,
    state: Arc<Mutex<StatePaths>>,
    cadence: DumpCadence,
    events: &'a EventWriter,
}

impl<'a> CliProgress<'a> {
    fn new(
        stats: &'a mut StatisticsWriter,
        dump: Arc<AtomicBool>,
        state: Arc<Mutex<StatePaths>>,
        events: &'a EventWriter,
    ) -> Self {
        Self {
            stats,
            dump,
            state,
            cadence: DumpCadence::default(),
            events,
        }
    }
}

impl ProgressSink for CliProgress<'_> {
    fn on_progress(&mut self, progress: &KmcProgress) {
        tracing::debug!(
            stage = match progress.phase {
                KmcPhase::Prerun => "prerun",
                KmcPhase::Main => "main",
            },
            cycle = progress.cycles,
            mcs = progress.mcs,
            goal = progress.goal,
            elapsed_s = progress.elapsed_s,
            mcs_rate = progress.mcs_rate,
            eta_s = progress.eta_s,
            k_norm = progress.k_norm,
            raw_max = progress.raw_max,
            "KMC progress"
        );
    }

    fn on_statistics(&mut self, snapshot: KmcStatisticsSnapshot<'_>) {
        let dump_requested = self.dump.swap(false, Ordering::SeqCst);
        if !self.cadence.should_emit(
            snapshot.progress.phase,
            snapshot.progress.mcs,
            snapshot.progress.goal,
            dump_requested,
        ) {
            return;
        }
        let state = self.state.lock().expect("state paths").clone();
        self.stats.write_progress(&snapshot, &state);
        let rate = if snapshot.progress.mcs_rate.is_finite() {
            snapshot.progress.mcs_rate
        } else {
            0.0
        };
        self.events
            .progress(snapshot.progress.mcs, snapshot.progress.goal, rate);
    }

    fn on_finish(&mut self, summary: &KmcSummary) {
        tracing::info!(
            stage = "summary",
            abort = summary.abort.reason(),
            cycles = summary.cycles,
            mcs = summary.mcs,
            wall_time_s = summary.wall_time_s,
            simulated_time_s = summary.simulated_time_s,
            "KMC finished"
        );
    }
}

fn counters_from_context(context: &SimulationContext) -> CountersSummary {
    counters_from_slice(
        &context.counters.per_particle,
        context.counters.cycles,
        context.counters.mcs,
    )
}

fn counters_from_slice(counters: &[ParticleCounters], cycles: u64, mcs: u64) -> CountersSummary {
    let mut summary = CountersSummary {
        cycles,
        mcs,
        ..CountersSummary::default()
    };
    for counter in counters {
        summary.success = summary.success.saturating_add(counter.success);
        summary.rejected = summary.rejected.saturating_add(counter.rejected);
        summary.blocked = summary.blocked.saturating_add(counter.blocked);
    }
    summary
}

#[allow(clippy::too_many_arguments)]
fn finish_success(
    shard: &Shard,
    job_id: u32,
    code: ExitCode,
    reason: &'static str,
    seed_hash: &str,
    counters: Option<CountersSummary>,
    simulated_time_s: f64,
    wall_time_s: f64,
    state: &StatePaths,
    events: Option<&EventWriter>,
) -> ExitCode {
    let summary = SolverSummary::new(
        job_id,
        i32::from(code.code()),
        reason,
        wall_time_s,
        simulated_time_s,
        state.clone(),
        seed_hash,
        counters,
        None,
    );
    if let Some(events) = events {
        events.finished(i32::from(code.code()), reason, wall_time_s);
    }
    write_summary(shard, &summary, code)
}

#[allow(clippy::too_many_arguments)]
fn finish_failure(
    shard: &Shard,
    job_id: u32,
    code: ExitCode,
    reason: &'static str,
    seed_hash: &str,
    error: String,
    state: &StatePaths,
    started: Instant,
    events: Option<&EventWriter>,
) -> ExitCode {
    let reason = if code == ExitCode::Cancelled {
        "cancelled"
    } else {
        reason
    };
    let wall_time_s = started.elapsed().as_secs_f64();
    let summary = SolverSummary::new(
        job_id,
        i32::from(code.code()),
        reason,
        wall_time_s,
        0.0,
        state.clone(),
        seed_hash,
        None,
        Some(error),
    );
    if let Some(events) = events {
        events.finished(i32::from(code.code()), reason, wall_time_s);
    }
    write_summary(shard, &summary, code)
}

fn finish_io_setup_failure(
    shard: &Shard,
    job_id: u32,
    seed_hash: &str,
    message: String,
    started: Instant,
) -> ExitCode {
    eprintln!("error: {message}");
    finish_failure(
        shard,
        job_id,
        ExitCode::IoError,
        "error",
        seed_hash,
        message,
        &StatePaths::default(),
        started,
        None,
    )
}

fn write_summary(shard: &Shard, summary: &SolverSummary, code: ExitCode) -> ExitCode {
    let path = shard
        .directory
        .join(format!("{}-solver.json", shard.prefix));
    match solver_json::write_atomic(&path, summary) {
        Ok(()) => code,
        Err(error) => {
            eprintln!("error: could not write {}: {error}", path.display());
            ExitCode::IoError
        }
    }
}

#[cfg(test)]
mod tests {
    use super::{counters_from_slice, low_space_warning};
    use mocassin_solver::context::ParticleCounters;

    #[test]
    fn counters_are_summed_across_particles() {
        let counters = [
            ParticleCounters {
                success: 2,
                rejected: 3,
                blocked: 1,
                ..ParticleCounters::default()
            },
            ParticleCounters {
                success: 5,
                rejected: 1,
                blocked: 4,
                ..ParticleCounters::default()
            },
        ];
        let summary = counters_from_slice(&counters, 10, 7);
        assert_eq!(summary.success, 7);
        assert_eq!(summary.rejected, 4);
        assert_eq!(summary.blocked, 5);
        assert_eq!(summary.cycles, 10);
        assert_eq!(summary.mcs, 7);
    }

    #[test]
    fn cancellation_failure_writes_the_cancelled_reason() {
        use std::fs;
        use std::time::Instant;

        use mocassin_types::ExitCode;

        use super::{Shard, StatePaths, finish_failure};

        let directory = std::env::temp_dir().join(format!(
            "mocassin-cli-cancel-summary-{}",
            std::process::id()
        ));
        fs::create_dir_all(&directory).expect("temp dir");
        let shard = Shard {
            directory: directory.clone(),
            prefix: "0001".to_owned(),
            name: "0000-0999".to_owned(),
        };
        let code = finish_failure(
            &shard,
            1,
            ExitCode::Cancelled,
            "error",
            "seed",
            "cancelled".to_owned(),
            &StatePaths::default(),
            Instant::now(),
            None,
        );
        assert_eq!(code, ExitCode::Cancelled);
        let text = fs::read_to_string(directory.join("0001-solver.json")).expect("summary");
        assert!(text.contains("\"abortReason\": \"cancelled\""), "{text}");
        let _ = fs::remove_dir_all(&directory);
    }

    #[test]
    fn low_space_warning_is_true_at_ninety_percent() {
        assert!(!low_space_warning(1000, 110));
        assert!(!low_space_warning(1000, 100));
        assert!(low_space_warning(1000, 90));
        assert!(!low_space_warning(0, 0));
    }
}
