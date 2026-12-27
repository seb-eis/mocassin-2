// SPDX-License-Identifier: MIT

//! The `mocassin-sim batch` supervisor and its pure policy helpers.

use std::collections::VecDeque;
use std::fs;
use std::io::{self, Read, Write};
use std::path::Path;
use std::process::{Child, Command, ExitStatus, Stdio};
use std::sync::atomic::Ordering;
use std::sync::{Arc, Mutex};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

use mocassin_msl::Package;
use mocassin_types::{ExitCode, ReaderLimits};
use serde::Deserialize;

use crate::cli::BatchCli;
use crate::events::{self, BatchEvents, BatchSummary};
use crate::selector;
use crate::shard;
use crate::signal::SignalGuard;

const POLL_INTERVAL: Duration = Duration::from_millis(50);
const MAX_CAPTURED_STDERR: usize = 64 * 1024;
const PROGRESS_INTERVAL: Duration = Duration::from_secs(1);

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
struct Tally {
    succeeded: u32,
    already_completed: u32,
    cancelled: u32,
    failed: u32,
    first_failure_code: Option<i32>,
    stop_scheduling: bool,
}

impl Tally {
    fn record(&mut self, code: i32, fail_fast: bool) {
        match code {
            0 => self.succeeded = self.succeeded.saturating_add(1),
            18 => self.already_completed = self.already_completed.saturating_add(1),
            15 => self.cancelled = self.cancelled.saturating_add(1),
            _ => self.failed = self.failed.saturating_add(1),
        }
        let failure = code != 0 && code != 18;
        if failure && self.first_failure_code.is_none() {
            self.first_failure_code = Some(code);
        }
        if failure && fail_fast {
            self.stop_scheduling = true;
        }
    }

    fn finished(self) -> u32 {
        self.succeeded
            .saturating_add(self.already_completed)
            .saturating_add(self.cancelled)
            .saturating_add(self.failed)
    }
}

struct ProgressReporter {
    interval: Duration,
    last: Option<Instant>,
}

impl ProgressReporter {
    fn new(interval: Duration) -> Self {
        Self {
            interval,
            last: None,
        }
    }

    fn due(&mut self, now: Instant, active: bool) -> bool {
        if !active {
            return false;
        }
        match self.last {
            None => {
                self.last = Some(now);
                false
            }
            Some(last) => {
                if now.duration_since(last) >= self.interval {
                    self.last = Some(now);
                    true
                } else {
                    false
                }
            }
        }
    }
}

fn effective_parallel(requested: Option<u16>, job_count: usize) -> usize {
    let cpu = thread::available_parallelism()
        .map(std::num::NonZeroUsize::get)
        .unwrap_or(1);
    match requested {
        Some(parallel) => usize::from(parallel).min(job_count).max(1),
        None => cpu.min(job_count).max(1),
    }
}

fn should_launch(
    running: usize,
    pending: usize,
    parallel: usize,
    stop_scheduling: bool,
    cancel_requested: bool,
) -> bool {
    !stop_scheduling && !cancel_requested && pending > 0 && running < parallel
}

fn normalize_child_code(code: Option<i32>) -> i32 {
    match code {
        Some(0) => 0,
        Some(18) => 18,
        Some(15) => 15,
        Some(value @ (10..=14 | 16..=17)) => value,
        _ => 13,
    }
}

fn code_to_exit(code: i32) -> ExitCode {
    match u8::try_from(code) {
        Ok(value) if value != 5 => ExitCode::try_from(value).unwrap_or(ExitCode::InternalError),
        _ => ExitCode::InternalError,
    }
}

#[allow(clippy::too_many_arguments)]
fn aggregate_exit_code(
    succeeded: u32,
    already_completed: u32,
    cancelled: u32,
    failed: u32,
    total: u32,
    fail_fast: bool,
    first_failure_code: Option<i32>,
    cancelled_by_signal: bool,
) -> ExitCode {
    if cancelled_by_signal {
        return ExitCode::Cancelled;
    }
    if fail_fast && failed.saturating_add(cancelled) > 0 {
        return first_failure_code.map_or(ExitCode::InternalError, code_to_exit);
    }
    if failed.saturating_add(cancelled) > 0 {
        return ExitCode::PartialSuccess;
    }
    if total > 0 && already_completed == total && succeeded == 0 {
        return ExitCode::AlreadyCompleted;
    }
    ExitCode::Completed
}

fn human_state(code: i32) -> &'static str {
    match code {
        0 => "completed",
        18 => "already-completed",
        15 => "cancelled",
        _ => "failed",
    }
}

fn count(value: usize) -> u32 {
    u32::try_from(value).unwrap_or(u32::MAX)
}

#[derive(Default)]
struct RunningGuard {
    children: Vec<RunningChild>,
    pids: Option<Arc<Mutex<Vec<u32>>>>,
}

struct RunningChild {
    job_id: u32,
    prefix: String,
    pid: u32,
    started: Instant,
    child: Child,
    stderr_reader: Option<JoinHandle<Vec<u8>>>,
}

impl RunningGuard {
    fn new(pids: Arc<Mutex<Vec<u32>>>) -> Self {
        Self {
            children: Vec::new(),
            pids: Some(pids),
        }
    }

    fn push(&mut self, child: RunningChild) {
        if let Some(pids) = &self.pids
            && let Ok(mut pids) = pids.lock()
        {
            pids.push(child.pid);
        }
        self.children.push(child);
    }

    fn len(&self) -> usize {
        self.children.len()
    }

    fn is_empty(&self) -> bool {
        self.children.is_empty()
    }

    fn iter_mut(&mut self) -> impl Iterator<Item = &mut RunningChild> {
        self.children.iter_mut()
    }

    fn remove(&mut self, index: usize) -> RunningChild {
        let child = self.children.remove(index);
        if let Some(pids) = &self.pids
            && let Ok(mut pids) = pids.lock()
            && let Some(position) = pids.iter().position(|pid| *pid == child.pid)
        {
            pids.remove(position);
        }
        child
    }

    fn pids(&self) -> Vec<u32> {
        self.children.iter().map(|child| child.pid).collect()
    }
}

impl Drop for RunningGuard {
    fn drop(&mut self) {
        for child in &mut self.children {
            let _ = child.child.kill();
        }
        for child in &mut self.children {
            let _ = child.child.wait();
            if let Some(handle) = child.stderr_reader.take() {
                let _ = handle.join();
            }
        }
        if let Some(pids) = &self.pids
            && let Ok(mut pids) = pids.lock()
        {
            pids.clear();
        }
    }
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct SolverSummaryRead {
    job_id: Option<u32>,
    abort_reason: Option<String>,
    wall_time_s: Option<f64>,
    error: Option<String>,
}

fn read_solver_summary(shard_dir: &Path, prefix: &str, job_id: u32) -> Option<SolverSummaryRead> {
    let path = shard_dir.join(format!("{prefix}-solver.json"));
    let text = fs::read_to_string(path).ok()?;
    let parsed: SolverSummaryRead = serde_json::from_str(&text).ok()?;
    if parsed.job_id.is_some_and(|id| id != job_id) {
        return None;
    }
    Some(parsed)
}

fn first_stderr_line(captured: &str) -> Option<String> {
    captured
        .lines()
        .map(str::trim)
        .find(|line| !line.is_empty())
        .map(str::to_owned)
}

fn abort_reason_for(code: i32, summary: Option<&SolverSummaryRead>) -> String {
    if let Some(reason) = summary.and_then(|summary| summary.abort_reason.as_deref())
        && !reason.is_empty()
    {
        return reason.to_owned();
    }
    match code {
        0 | 18 => "completed".to_owned(),
        15 => "cancelled".to_owned(),
        _ => "error".to_owned(),
    }
}

fn finished_wall_time(summary: Option<&SolverSummaryRead>, measured: f64) -> f64 {
    summary
        .and_then(|summary| summary.wall_time_s)
        .filter(|value| value.is_finite() && *value >= 0.0)
        .unwrap_or(measured)
}

fn preflight_error(json: bool, code: ExitCode, message: impl Into<String>) -> ExitCode {
    let message = message.into();
    if json {
        let summary = BatchSummary {
            exit_code: i32::from(code.code()),
            wall_time_s: 0.0,
            total: 0,
            succeeded: 0,
            already_completed: 0,
            cancelled: 0,
            failed: 0,
            skipped: 0,
            error: Some(message),
        };
        let bytes = events::batch_finished_line(&summary);
        let mut stderr = io::stderr();
        let _ = stderr.write_all(&bytes);
        let _ = stderr.flush();
        let mut stdout = io::stdout();
        let _ = stdout.write_all(&bytes);
        let _ = stdout.flush();
    } else {
        eprintln!("error: {message}");
    }
    code
}

fn debug_spawn_failure_job() -> Option<u32> {
    #[cfg(debug_assertions)]
    {
        std::env::var("MOCASSIN_SIM_TEST_SPAWN_FAIL_JOB")
            .ok()
            .and_then(|value| value.parse::<u32>().ok())
    }
    #[cfg(not(debug_assertions))]
    {
        None
    }
}

#[cfg(debug_assertions)]
fn debug_batch_panic_after_spawn() {
    if std::env::var_os("MOCASSIN_SIM_TEST_BATCH_PANIC").is_some() {
        if let Some(path) = std::env::var_os("MOCASSIN_SIM_TEST_PID_FILE") {
            let start = Instant::now();
            while start.elapsed() < Duration::from_secs(5) && !Path::new(&path).exists() {
                thread::sleep(Duration::from_millis(10));
            }
        } else {
            thread::sleep(Duration::from_millis(100));
        }
        panic!("MOCASSIN_SIM_TEST_BATCH_PANIC");
    }
}

fn captured_stderr_reader(mut stderr: impl Read + Send + 'static) -> JoinHandle<Vec<u8>> {
    thread::spawn(move || {
        let mut kept = Vec::new();
        let mut buffer = [0_u8; 8192];
        loop {
            match stderr.read(&mut buffer) {
                Ok(0) | Err(_) => break,
                Ok(read) => {
                    if kept.len() < MAX_CAPTURED_STDERR {
                        let remaining = MAX_CAPTURED_STDERR - kept.len();
                        let take = remaining.min(read);
                        kept.extend_from_slice(&buffer[..take]);
                    }
                }
            }
        }
        kept
    })
}

fn child_arguments(options: &BatchCli, job_id: u32, prefix: &str) -> Vec<std::ffi::OsString> {
    let mut arguments: Vec<std::ffi::OsString> = Vec::new();
    arguments.push("--db".into());
    arguments.push(options.db.clone().into_os_string());
    arguments.push("--job".into());
    arguments.push(job_id.to_string().into());
    arguments.push("--io-root".into());
    arguments.push(options.io_root.clone().into_os_string());
    arguments.push("--stdout".into());
    arguments.push(format!("{prefix}-stdout.log").into());
    arguments.push("--log-file".into());
    arguments.push(format!("{prefix}-stderr.log").into());
    if options.no_state {
        arguments.push("--no-state".into());
    }
    if let Some(threads) = options.threads {
        arguments.push("--threads".into());
        arguments.push(threads.to_string().into());
    }
    if let Some(limit) = options.jump_log_max_ev {
        arguments.push("--jump-log-max-ev".into());
        arguments.push(format!("{limit}").into());
    }
    arguments.push("--log-level".into());
    arguments.push(options.log_level.as_str().into());
    arguments.push("--log-format".into());
    arguments.push(options.log_format.as_str().into());
    if options.no_extensions {
        arguments.push("--no-extensions".into());
    }
    arguments
}

fn spawn_child(
    executable: &Path,
    options: &BatchCli,
    job_id: u32,
    prefix: &str,
) -> Result<(Child, JoinHandle<Vec<u8>>), String> {
    if debug_spawn_failure_job() == Some(job_id) {
        return Err("injected spawn failure".to_owned());
    }
    let mut command = Command::new(executable);
    command.args(child_arguments(options, job_id, prefix));
    command.stdin(Stdio::null());
    command.stdout(Stdio::null());
    command.stderr(Stdio::piped());
    #[cfg(unix)]
    {
        use std::os::unix::process::CommandExt;
        command.process_group(0);
    }
    let mut child = command
        .spawn()
        .map_err(|error| format!("could not spawn mocassin-sim: {error}"))?;
    let stderr = child
        .stderr
        .take()
        .ok_or_else(|| "the child stderr pipe was unavailable".to_owned())?;
    Ok((child, captured_stderr_reader(stderr)))
}

#[allow(clippy::too_many_arguments)]
fn emit_outcome(
    json: bool,
    events: &mut Option<BatchEvents>,
    stdout: &mut io::Stdout,
    job_id: u32,
    code: i32,
    abort_reason: &str,
    wall_time_s: f64,
    error: Option<&str>,
) {
    if json {
        if let Some(events) = events {
            events.sim_finished(job_id, code, abort_reason, wall_time_s);
        }
    } else {
        let _ = writeln!(
            stdout,
            "job {job_id} {} exit={code} wall={wall_time_s:.3}s",
            human_state(code)
        );
        let _ = stdout.flush();
    }
    if code != 0 && code != 18 && code != 15 && !json {
        let detail = error
            .filter(|text| !text.is_empty())
            .map_or_else(|| format!("exited with code {code}"), str::to_owned);
        eprintln!("error: job {job_id} failed with exit code {code}: {detail}");
    }
}

fn emit_progress(
    json: bool,
    events: &mut Option<BatchEvents>,
    stdout: &mut io::Stdout,
    tally: Tally,
    total: u32,
    running: u32,
    started: Instant,
) {
    let completed = tally.finished();
    let failed = tally.failed;
    if json {
        if let Some(events) = events {
            let eta_s = if completed > 0 && completed < total {
                let elapsed = started.elapsed().as_secs_f64();
                let remaining = f64::from(total - completed);
                let estimate = elapsed / f64::from(completed) * remaining;
                estimate.is_finite().then_some(estimate)
            } else {
                None
            };
            events.progress(completed, total, running, failed, tally.cancelled, eta_s);
        }
    } else {
        let _ = writeln!(
            stdout,
            "progress completed={completed} total={total} running={running} failed={failed}"
        );
        let _ = stdout.flush();
    }
}

/// Runs the batch supervisor.
#[must_use]
pub fn execute(cli: &BatchCli) -> ExitCode {
    let started = Instant::now();
    if !cli.extension.is_empty() || cli.extension_config.is_some() {
        return preflight_error(
            cli.json,
            ExitCode::InvalidArguments,
            "unsupported: extension selection and --extension-config are not accepted in batch",
        );
    }
    if cli.seed.is_some() {
        return preflight_error(
            cli.json,
            ExitCode::InvalidArguments,
            "batch uses each package job's own seed; --seed is only valid with --job",
        );
    }
    let _ = cli.continue_on_error;

    let parsed = match selector::parse(&cli.jobs) {
        Ok(parsed) => parsed,
        Err(message) => return preflight_error(cli.json, ExitCode::InvalidArguments, message),
    };
    let package = match Package::open_readonly(&cli.db, ReaderLimits::default()) {
        Ok(package) => package,
        Err(error) => return preflight_error(cli.json, error.exit_code(), error.to_string()),
    };
    let job_ids = match package.job_ids() {
        Ok(ids) => ids,
        Err(error) => return preflight_error(cli.json, error.exit_code(), error.to_string()),
    };
    drop(package);
    let selected = match selector::resolve(&parsed, &job_ids) {
        Ok(selected) => selected,
        Err(message) => return preflight_error(cli.json, ExitCode::InvalidArguments, message),
    };
    let package_max = job_ids.last().copied().unwrap_or(0);

    if let Ok(metadata) = fs::metadata(&cli.io_root)
        && !metadata.is_dir()
    {
        return preflight_error(
            cli.json,
            ExitCode::IoError,
            format!("the jobs root {} is not a directory", cli.io_root.display()),
        );
    }
    if let Err(error) = fs::create_dir_all(&cli.io_root) {
        return preflight_error(
            cli.json,
            ExitCode::IoError,
            format!(
                "could not create the jobs root {}: {error}",
                cli.io_root.display()
            ),
        );
    }
    let executable = match std::env::current_exe() {
        Ok(path) => path,
        Err(error) => {
            return preflight_error(
                cli.json,
                ExitCode::IoError,
                format!("could not locate the mocassin-sim executable: {error}"),
            );
        }
    };

    let total = count(selected.len());
    let parallel = effective_parallel(cli.parallel, selected.len());
    let parallel_count = count(parallel);
    let pids: Arc<Mutex<Vec<u32>>> = Arc::new(Mutex::new(Vec::new()));
    let force_pids = Arc::clone(&pids);
    let force: Arc<dyn Fn() + Send + Sync> = Arc::new(move || {
        #[cfg(unix)]
        {
            if let Ok(pids) = force_pids.lock() {
                for pid in pids.iter() {
                    // SAFETY: the pid came from a live Child in the running guard.
                    unsafe {
                        libc::kill(*pid as i32, libc::SIGKILL);
                    }
                }
            }
        }
        #[cfg(not(unix))]
        {
            let _ = &force_pids;
        }
    });
    let signals = match SignalGuard::install_with_force(Some(force)) {
        Ok(signals) => signals,
        Err(error) => {
            return preflight_error(
                cli.json,
                ExitCode::InternalError,
                format!("could not install signal handlers: {error}"),
            );
        }
    };
    let dump_flag = signals.dump_flag();

    let mut events = if cli.json {
        Some(BatchEvents::new(Box::new(io::stderr())))
    } else {
        None
    };
    if let Some(events) = &mut events {
        events.started(total, parallel_count, cli.fail_fast);
    }

    let mut stdout = io::stdout();
    let mut pending: VecDeque<u32> = selected.into_iter().collect();
    let mut running = RunningGuard::new(Arc::clone(&pids));
    let mut tally = Tally::default();
    let mut reporter = ProgressReporter::new(PROGRESS_INTERVAL);
    let mut cancel_signal_seen = false;
    #[cfg(debug_assertions)]
    let mut batch_panic_armed = true;

    loop {
        if !cancel_signal_seen && signals.cancel_requested() {
            cancel_signal_seen = true;
            tally.stop_scheduling = true;
            for pid in running.pids() {
                #[cfg(unix)]
                {
                    // SAFETY: the pid came from a live Child in the running guard.
                    unsafe {
                        libc::kill(pid as i32, libc::SIGTERM);
                    }
                }
                #[cfg(not(unix))]
                {
                    let _ = pid;
                }
            }
        }
        if dump_flag.swap(false, Ordering::SeqCst) {
            for pid in running.pids() {
                #[cfg(unix)]
                {
                    // SAFETY: the pid came from a live Child in the running guard.
                    unsafe {
                        libc::kill(pid as i32, libc::SIGUSR1);
                    }
                }
                #[cfg(not(unix))]
                {
                    let _ = pid;
                }
            }
        }

        let mut exited = Vec::new();
        for (index, child) in running.iter_mut().enumerate() {
            match child.child.try_wait() {
                Ok(Some(status)) => exited.push((index, status)),
                Ok(None) => {}
                Err(error) => {
                    let _ = child.child.kill();
                    exited.push((index, status_from_error(&error)));
                }
            }
        }
        for (index, status) in exited.into_iter().rev() {
            let running_child = running.remove(index);
            let RunningChild {
                job_id,
                prefix,
                pid: _,
                started: child_started,
                child: _,
                stderr_reader,
            } = running_child;
            let captured = stderr_reader
                .and_then(|handle| handle.join().ok())
                .map(|bytes| String::from_utf8_lossy(&bytes).into_owned())
                .unwrap_or_default();
            let code = normalize_child_code(status.code());
            let measured = child_started.elapsed().as_secs_f64();
            let shard = shard::resolve(None, Some(&cli.io_root), job_id, package_max).ok();
            let summary = shard
                .as_ref()
                .and_then(|shard| read_solver_summary(&shard.directory, &prefix, job_id));
            let abort_reason = abort_reason_for(code, summary.as_ref());
            let wall_time_s = finished_wall_time(summary.as_ref(), measured);
            let error = first_stderr_line(&captured)
                .or_else(|| summary.as_ref().and_then(|summary| summary.error.clone()));
            emit_outcome(
                cli.json,
                &mut events,
                &mut stdout,
                job_id,
                code,
                &abort_reason,
                wall_time_s,
                error.as_deref(),
            );
            tally.record(code, cli.fail_fast);
        }

        while should_launch(
            running.len(),
            pending.len(),
            parallel,
            tally.stop_scheduling,
            cancel_signal_seen,
        ) {
            let Some(job_id) = pending.pop_front() else {
                break;
            };
            let prefix = shard::job_prefix(job_id, package_max);
            if let Some(events) = &mut events {
                events.sim_started(job_id);
            }
            match spawn_child(&executable, cli, job_id, &prefix) {
                Ok((child, stderr_reader)) => {
                    let child_started = Instant::now();
                    let pid = child.id();
                    running.push(RunningChild {
                        job_id,
                        prefix,
                        pid,
                        started: child_started,
                        child,
                        stderr_reader: Some(stderr_reader),
                    });
                    #[cfg(debug_assertions)]
                    if batch_panic_armed {
                        batch_panic_armed = false;
                        debug_batch_panic_after_spawn();
                    }
                }
                Err(error) => {
                    let abort_reason = "error";
                    emit_outcome(
                        cli.json,
                        &mut events,
                        &mut stdout,
                        job_id,
                        16,
                        abort_reason,
                        0.0,
                        Some(&error),
                    );
                    tally.record(16, cli.fail_fast);
                }
            }
        }

        let active = !running.is_empty()
            || should_launch(
                running.len(),
                pending.len(),
                parallel,
                tally.stop_scheduling,
                cancel_signal_seen,
            );
        if reporter.due(Instant::now(), active) {
            emit_progress(
                cli.json,
                &mut events,
                &mut stdout,
                tally,
                total,
                count(running.len()),
                started,
            );
        }

        if running.is_empty() && (pending.is_empty() || tally.stop_scheduling || cancel_signal_seen)
        {
            break;
        }
        thread::sleep(POLL_INTERVAL);
    }

    if !cancel_signal_seen && signals.cancel_requested() {
        cancel_signal_seen = true;
    }

    let exit_code = aggregate_exit_code(
        tally.succeeded,
        tally.already_completed,
        tally.cancelled,
        tally.failed,
        total,
        cli.fail_fast,
        tally.first_failure_code,
        cancel_signal_seen,
    );
    let skipped = count(pending.len());
    let summary = BatchSummary {
        exit_code: i32::from(exit_code.code()),
        wall_time_s: started.elapsed().as_secs_f64(),
        total,
        succeeded: tally.succeeded,
        already_completed: tally.already_completed,
        cancelled: tally.cancelled,
        failed: tally.failed,
        skipped,
        error: None,
    };
    if cli.json {
        let bytes = events::batch_finished_line(&summary);
        if let Some(events) = &mut events {
            events.write_finished_bytes(&bytes);
        }
        let _ = stdout.write_all(&bytes);
        let _ = stdout.flush();
    } else {
        let _ = writeln!(
            stdout,
            "batch finished total={} succeeded={} alreadyCompleted={} cancelled={} failed={} skipped={} exitCode={} wall={:.3}s",
            summary.total,
            summary.succeeded,
            summary.already_completed,
            summary.cancelled,
            summary.failed,
            summary.skipped,
            summary.exit_code,
            summary.wall_time_s
        );
        let _ = stdout.flush();
    }
    exit_code
}

fn status_from_error(_error: &io::Error) -> ExitStatus {
    #[cfg(unix)]
    {
        use std::os::unix::process::ExitStatusExt;
        ExitStatus::from_raw(13 << 8)
    }
    #[cfg(windows)]
    {
        use std::os::windows::process::ExitStatusExt;
        ExitStatus::from_raw(13)
    }
}

#[cfg(test)]
mod tests {
    use std::time::{Duration, Instant};

    use mocassin_types::ExitCode;

    use clap::Parser;

    use super::{
        ProgressReporter, Tally, aggregate_exit_code, child_arguments, effective_parallel,
        normalize_child_code, should_launch,
    };
    use crate::cli::BatchCli;
    use crate::events::state_for_exit_code;

    #[test]
    fn spawn_child_arguments_forward_job_redirects_and_shared_options() {
        let options = BatchCli::try_parse_from([
            "batch",
            "--db",
            "p.db",
            "--jobs",
            "1",
            "--io-root",
            "/jobs",
            "--no-state",
            "--threads",
            "2",
            "--jump-log-max-ev",
            "2.5",
            "--log-level",
            "warn",
            "--log-format",
            "json",
            "--no-extensions",
        ])
        .expect("parse batch options");
        let arguments: Vec<String> = child_arguments(&options, 7, "0007")
            .iter()
            .map(|value| value.to_string_lossy().into_owned())
            .collect();
        assert_eq!(
            arguments,
            [
                "--db",
                "p.db",
                "--job",
                "7",
                "--io-root",
                "/jobs",
                "--stdout",
                "0007-stdout.log",
                "--log-file",
                "0007-stderr.log",
                "--no-state",
                "--threads",
                "2",
                "--jump-log-max-ev",
                "2.5",
                "--log-level",
                "warn",
                "--log-format",
                "json",
                "--no-extensions",
            ]
        );
    }

    #[test]
    fn effective_parallel_is_min_of_cpu_and_selected_jobs_and_one_at_least() {
        assert_eq!(effective_parallel(Some(4), 2), 2);
        assert_eq!(effective_parallel(Some(4), 10), 4);
        assert_eq!(effective_parallel(None, 1), 1);
        assert_eq!(effective_parallel(None, 0), 1);
    }

    #[test]
    fn scheduler_never_exceeds_the_parallel_bound_and_stops_on_fail_fast_or_cancel() {
        assert!(should_launch(0, 1, 2, false, false));
        assert!(!should_launch(2, 1, 2, false, false));
        assert!(!should_launch(0, 1, 2, true, false));
        assert!(!should_launch(0, 1, 2, false, true));
        assert!(!should_launch(0, 0, 2, false, false));
    }

    #[test]
    fn job_state_maps_zero_eighteen_fifteen_and_failures() {
        assert_eq!(state_for_exit_code(0), "completed");
        assert_eq!(state_for_exit_code(18), "alreadyCompleted");
        assert_eq!(state_for_exit_code(15), "cancelled");
        assert_eq!(state_for_exit_code(10), "failed");
        assert_eq!(state_for_exit_code(16), "failed");
    }

    #[test]
    fn child_exit_normalizes_unknown_five_and_signaled_to_thirteen() {
        assert_eq!(normalize_child_code(Some(0)), 0);
        assert_eq!(normalize_child_code(Some(18)), 18);
        assert_eq!(normalize_child_code(Some(15)), 15);
        assert_eq!(normalize_child_code(Some(11)), 11);
        assert_eq!(normalize_child_code(Some(5)), 13);
        assert_eq!(normalize_child_code(Some(1)), 13);
        assert_eq!(normalize_child_code(None), 13);
    }

    #[test]
    fn spawn_failure_is_a_failed_job_sixteen_and_follows_the_policy() {
        let mut tally = Tally::default();
        tally.record(16, false);
        assert_eq!(tally.failed, 1);
        assert_eq!(tally.first_failure_code, Some(16));
        assert!(!tally.stop_scheduling);
        let mut fail_fast = Tally::default();
        fail_fast.record(16, true);
        assert!(fail_fast.stop_scheduling);
    }

    #[test]
    fn continue_on_error_exit_is_five_on_any_failure_zero_on_zero_or_mixed_eighteen_and_eighteen_when_all_eighteen()
     {
        let completed = aggregate_exit_code(1, 0, 0, 0, 1, false, None, false);
        assert_eq!(completed, ExitCode::Completed);
        assert_eq!(
            aggregate_exit_code(1, 1, 0, 0, 2, false, None, false),
            ExitCode::Completed
        );
        assert_eq!(
            aggregate_exit_code(0, 2, 0, 0, 2, false, None, false),
            ExitCode::AlreadyCompleted
        );
        assert_eq!(
            aggregate_exit_code(1, 0, 0, 1, 2, false, Some(11), false),
            ExitCode::PartialSuccess
        );
        assert_eq!(
            aggregate_exit_code(0, 0, 0, 1, 1, false, Some(11), false),
            ExitCode::PartialSuccess
        );
    }

    #[test]
    fn fail_fast_exit_is_the_first_failure_code_not_the_latest() {
        assert_eq!(
            aggregate_exit_code(0, 0, 0, 2, 2, true, Some(11), false),
            ExitCode::PackageError
        );
        assert_eq!(
            aggregate_exit_code(0, 0, 1, 0, 2, true, Some(15), false),
            ExitCode::Cancelled
        );
    }

    #[test]
    fn cancellation_exit_fifteen_overrides_partial_and_first_failure_codes() {
        assert_eq!(
            aggregate_exit_code(0, 0, 0, 1, 2, true, Some(11), true),
            ExitCode::Cancelled
        );
        assert_eq!(
            aggregate_exit_code(1, 0, 0, 1, 2, false, Some(11), true),
            ExitCode::Cancelled
        );
    }

    #[test]
    fn progress_reporter_emits_at_most_once_per_interval_and_not_on_zero_jobs() {
        let start = Instant::now();
        let mut reporter = ProgressReporter::new(Duration::from_secs(1));
        assert!(!reporter.due(start, false));
        assert!(!reporter.due(start, true));
        assert!(!reporter.due(start + Duration::from_millis(999), true));
        assert!(reporter.due(start + Duration::from_secs(1), true));
        assert!(!reporter.due(start + Duration::from_millis(1500), true));
        assert!(reporter.due(start + Duration::from_secs(2), true));
    }

    #[test]
    fn summary_counts_satisfy_the_total_identity() {
        let mut tally = Tally::default();
        tally.record(0, false);
        tally.record(18, false);
        tally.record(15, false);
        tally.record(11, false);
        let skipped = 2_u32;
        let total = tally.finished() + skipped;
        assert_eq!(
            total,
            tally.succeeded + tally.already_completed + tally.cancelled + tally.failed + skipped
        );
    }
}
