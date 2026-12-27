// SPDX-License-Identifier: MIT

//! The built-in `mmcfe` extension, its shared runtime/checkpoint handle, and the CLI registry provider.

use std::path::PathBuf;
use std::sync::{Arc, Mutex};
use std::time::Instant;

use mocassin_extension::{
    Extension, ExtensionCycleFacts, ExtensionError, ExtensionHost, ExtensionJobMetadata, LogLevel,
};
use mocassin_solver::kmc::StateSink;
use mocassin_solver::mmc::MmcCycleOutcome;
use mocassin_types::ExitCode;

use crate::extensions::BuiltinProvider;

use super::db::MmcfeDb;
use super::schedule::{MmcfePhase, MmcfeSchedule};
use super::{MmcfeAlphaRow, MmcfeConfig, MmcfeFailure, MmcfeResult, MmcfeResume};

pub(crate) type MmcfeRuntimeHandle = Arc<Mutex<MmcfeRuntime>>;

/// How the MMCFE database is opened after context/engine construction.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum MmcfeDbPlan {
    /// Create a new database file and insert the fresh run row.
    CreateFresh,
    /// Insert a fresh run row into an existing valid database with no run row.
    InsertIntoNoRun,
    /// Reopen an existing matching run row for continuation.
    Resume { run_id: i64 },
}

/// Preflight state needed by the extension runtime and post-engine DB open.
pub(crate) struct MmcfePreflight {
    pub(crate) config: MmcfeConfig,
    pub(crate) plan: MmcfeDbPlan,
    pub(crate) resume: Option<MmcfeResume>,
    pub(crate) direct_commit: bool,
    pub(crate) temperature_k: f64,
    pub(crate) shard_dir: PathBuf,
    pub(crate) prefix: String,
    pub(crate) job_id: u32,
    pub(crate) seed_hash: String,
}

/// Shared MMCFE runtime state, held by the built-in extension and the CLI checkpoint wrapper.
pub(crate) struct MmcfeRuntime {
    pub(crate) preflight: Option<MmcfePreflight>,
    pub(crate) db: Option<MmcfeDb>,
    pub(crate) schedule: Option<MmcfeSchedule>,
    pub(crate) pending_rows: Vec<MmcfeAlphaRow>,
    pub(crate) last_error: Option<String>,
    pub(crate) deferred_exit: Option<(ExitCode, String)>,
    pub(crate) started: Option<Instant>,
}

impl MmcfeRuntime {
    fn new() -> Self {
        Self {
            preflight: None,
            db: None,
            schedule: None,
            pending_rows: Vec::new(),
            last_error: None,
            deferred_exit: None,
            started: None,
        }
    }
}

/// CLI built-in registry containing only `mmcfe`.
#[derive(Clone)]
pub(crate) struct MmcfeBuiltins {
    runtime: MmcfeRuntimeHandle,
}

impl Default for MmcfeBuiltins {
    fn default() -> Self {
        Self::new()
    }
}

impl MmcfeBuiltins {
    pub(crate) fn new() -> Self {
        Self {
            runtime: Arc::new(Mutex::new(MmcfeRuntime::new())),
        }
    }

    /// Configures the runtime after MMCFE preflight and before engine construction.
    pub(crate) fn configure_mmcfe(&self, preflight: MmcfePreflight) {
        let mut runtime = self.runtime.lock().expect("mmcfe runtime");
        runtime.preflight = Some(preflight);
        runtime.db = None;
        runtime.schedule = None;
        runtime.pending_rows.clear();
        runtime.last_error = None;
        runtime.deferred_exit = None;
        runtime.started = None;
    }

    /// Opens/creates the run database after context and engine construction succeed.
    pub(crate) fn open_mmcfe_db(&self) -> MmcfeResult<()> {
        let mut runtime = self.runtime.lock().expect("mmcfe runtime");
        let preflight = runtime.preflight.as_ref().ok_or_else(|| {
            MmcfeFailure::extension("MMCFE runtime was not configured".to_owned())
        })?;
        let path = preflight
            .shard_dir
            .join(format!("{}-mmcfe.db", preflight.prefix));
        let started_utc = MmcfeDb::timestamp();
        let db = match preflight.plan {
            MmcfeDbPlan::CreateFresh => MmcfeDb::create_fresh(
                &preflight.shard_dir,
                &preflight.prefix,
                false,
                preflight.job_id,
                &preflight.config,
                &preflight.seed_hash,
                &started_utc,
            )?,
            MmcfeDbPlan::InsertIntoNoRun => MmcfeDb::create_fresh(
                &preflight.shard_dir,
                &preflight.prefix,
                true,
                preflight.job_id,
                &preflight.config,
                &preflight.seed_hash,
                &started_utc,
            )?,
            MmcfeDbPlan::Resume { run_id } => MmcfeDb::open_existing_running(&path, run_id)?,
        };
        runtime.db = Some(db);
        runtime.started = Some(Instant::now());
        Ok(())
    }

    /// Records and commits a checkpoint after a successful `.mcs` write.
    pub(crate) fn checkpoint_after_state_write(
        &self,
        abort_reason: &str,
        cycles: u64,
        mcs: u64,
    ) -> Result<(), String> {
        let mut runtime = self.runtime.lock().expect("mmcfe runtime");
        #[cfg(debug_assertions)]
        if std::env::var_os("MOCASSIN_SIM_TEST_MMCFE_FAIL_CHECKPOINT").is_some() {
            return Err("injected MMCFE checkpoint commit failure".to_owned());
        }
        if runtime.preflight.is_none() || runtime.db.is_none() {
            return Ok(());
        }
        if runtime
            .preflight
            .as_ref()
            .is_some_and(|preflight| preflight.direct_commit)
        {
            return Ok(());
        }
        let temperature_k = runtime
            .preflight
            .as_ref()
            .map_or(0.0, |preflight| preflight.temperature_k);
        let mut rows = std::mem::take(&mut runtime.pending_rows);
        if let Some(schedule) = &runtime.schedule {
            match schedule.partial_row(temperature_k) {
                Ok(Some(row)) => {
                    if !rows
                        .iter()
                        .any(|pending| pending.alpha_index == row.alpha_index)
                    {
                        rows.push(row);
                    }
                }
                Ok(None) => {}
                Err(failure) => {
                    runtime.pending_rows = rows;
                    return Err(failure.message);
                }
            }
        }
        let resume = runtime
            .schedule
            .as_ref()
            .map(|schedule| schedule.resume_payload(cycles, mcs));
        let (status, completed_utc, error_message) =
            status_for_abort(abort_reason, runtime.last_error.clone());
        let result = match runtime.db.as_mut() {
            Some(db) => db
                .commit_checkpoint(
                    &rows,
                    resume.as_ref(),
                    status,
                    completed_utc.as_deref(),
                    error_message.as_deref(),
                )
                .map_err(|failure| failure.message),
            None => Ok(()),
        };
        if result.is_ok() {
            runtime.pending_rows.clear();
        } else {
            runtime.pending_rows = rows;
        }
        result
    }

    /// Commits the no-`.mcs` terminal status/alpha rows (used under `--no-state`/authored `NoSaving`).
    pub(crate) fn finish_direct(
        &self,
        abort_reason: &str,
        error_message: Option<&str>,
    ) -> Result<(), String> {
        let mut runtime = self.runtime.lock().expect("mmcfe runtime");
        #[cfg(debug_assertions)]
        if std::env::var_os("MOCASSIN_SIM_TEST_MMCFE_FAIL_TERMINAL_COMMIT").is_some() {
            return Err("injected MMCFE terminal commit failure".to_owned());
        }
        if runtime.preflight.is_none() {
            return Ok(());
        }
        let direct = runtime
            .preflight
            .as_ref()
            .is_some_and(|preflight| preflight.direct_commit);
        if !direct {
            return Ok(());
        }
        let temperature_k = runtime
            .preflight
            .as_ref()
            .map_or(0.0, |preflight| preflight.temperature_k);
        let mut rows = std::mem::take(&mut runtime.pending_rows);
        if let Some(schedule) = &runtime.schedule {
            match schedule.partial_row(temperature_k) {
                Ok(Some(row)) => {
                    if !rows
                        .iter()
                        .any(|pending| pending.alpha_index == row.alpha_index)
                    {
                        rows.push(row);
                    }
                }
                Ok(None) => {}
                Err(failure) => {
                    runtime.pending_rows = rows;
                    return Err(failure.message);
                }
            }
        }
        let error_message = error_message
            .map(str::to_owned)
            .or_else(|| runtime.last_error.clone());
        let (status, completed_utc, message) = status_for_abort(abort_reason, error_message);
        let result = match runtime.db.as_mut() {
            Some(db) => db
                .commit_checkpoint(
                    &rows,
                    None,
                    status,
                    completed_utc.as_deref(),
                    message.as_deref(),
                )
                .map_err(|failure| failure.message),
            None => Ok(()),
        };
        if result.is_ok() {
            runtime.pending_rows.clear();
        }
        result
    }

    /// Returns and clears any deferred non-hook exit (for direct DB commit failures).
    pub(crate) fn take_deferred_exit(&self) -> Option<(ExitCode, String)> {
        self.runtime
            .lock()
            .expect("mmcfe runtime")
            .deferred_exit
            .take()
    }

    /// Records the final error message and updates a failed DB row when possible (best effort).
    pub(crate) fn record_error(&self, message: &str) {
        let mut runtime = self.runtime.lock().expect("mmcfe runtime");
        runtime.last_error = Some(message.to_owned());
        if runtime.preflight.is_none() {
            return;
        }
        let direct = runtime
            .preflight
            .as_ref()
            .is_some_and(|preflight| preflight.direct_commit);
        if direct {
            #[cfg(debug_assertions)]
            if std::env::var_os("MOCASSIN_SIM_TEST_MMCFE_FAIL_ERROR_COMMIT").is_some() {
                tracing::warn!("injected MMCFE direct error status commit failure");
                return;
            }
            let temperature_k = runtime
                .preflight
                .as_ref()
                .map_or(0.0, |preflight| preflight.temperature_k);
            let mut rows = std::mem::take(&mut runtime.pending_rows);
            if let Some(schedule) = &runtime.schedule
                && let Ok(Some(row)) = schedule.partial_row(temperature_k)
                && !rows
                    .iter()
                    .any(|pending| pending.alpha_index == row.alpha_index)
            {
                rows.push(row);
            }
            let error_message = Some(message.to_owned());
            let (status, completed_utc, msg) = status_for_abort("error", error_message);
            if let Some(db) = runtime.db.as_mut()
                && let Err(failure) = db.commit_checkpoint(
                    &rows,
                    None,
                    status,
                    completed_utc.as_deref(),
                    msg.as_deref(),
                )
            {
                tracing::warn!(error = %failure.message, "MMCFE direct error status commit failed");
            }
        } else if let Some(db) = runtime.db.as_mut()
            && let Err(failure) = db.update_failed_message(message)
        {
            tracing::warn!(error = %failure.message, "MMCFE failed status update failed");
        }
    }
}

fn status_for_abort(
    abort_reason: &str,
    last_error: Option<String>,
) -> (&'static str, Option<String>, Option<String>) {
    let now = MmcfeDb::timestamp();
    match abort_reason {
        "running" => ("running", None, None),
        "completed" => ("completed", Some(now), None),
        "cancelled" => ("cancelled", Some(now), None),
        "timeLimit" => ("failed", Some(now), Some("time limit reached".to_owned())),
        "rateLimit" => ("failed", Some(now), Some("rate limit reached".to_owned())),
        "error" => (
            "failed",
            Some(now),
            Some(last_error.unwrap_or_else(|| "run error".to_owned())),
        ),
        other => ("failed", Some(now), Some(format!("run ended: {other}"))),
    }
}

impl BuiltinProvider for MmcfeBuiltins {
    fn resolve(&self, name: &str) -> bool {
        name == "mmcfe"
    }

    fn create(
        &self,
        name: &str,
        _metadata: &ExtensionJobMetadata,
    ) -> Result<Box<dyn Extension>, ExtensionError> {
        if name != "mmcfe" {
            return Err(ExtensionError::selection(format!(
                "unknown built-in extension \"{name}\""
            )));
        }
        Ok(Box::new(MmcfeExtension {
            name: "mmcfe",
            version: env!("CARGO_PKG_VERSION"),
            runtime: Arc::clone(&self.runtime),
        }))
    }

    fn wrap_state_sink(&self, inner: Box<dyn StateSink>) -> Box<dyn StateSink> {
        inner
    }
}

/// The built-in `mmcfe` extension object.
pub(crate) struct MmcfeExtension {
    name: &'static str,
    version: &'static str,
    runtime: MmcfeRuntimeHandle,
}

impl Extension for MmcfeExtension {
    fn name(&self) -> &str {
        self.name
    }

    fn version(&self) -> &str {
        self.version
    }

    fn initialize(
        &mut self,
        host: &mut ExtensionHost<'_>,
        _config: &[u8],
    ) -> Result<(), ExtensionError> {
        let metadata = host.job_metadata();
        if metadata.kind != mocassin_extension::ExtensionSimulationKind::Mmc {
            return Err(ExtensionError::hook(
                "mmcfe",
                "initialize",
                "MMCFE requires an MMC job",
            ));
        }
        if metadata.break_tolerance != 0.0 {
            return Err(ExtensionError::hook(
                "mmcfe",
                "initialize",
                "MMCFE cannot run with a non-zero MMC break tolerance",
            ));
        }
        let result = {
            let mut runtime = self.runtime.lock().expect("mmcfe runtime");
            let Some(preflight) = runtime.preflight.as_ref() else {
                return Err(ExtensionError::hook(
                    "mmcfe",
                    "initialize",
                    "MMCFE runtime was not configured",
                ));
            };
            let config = preflight.config.clone();
            let resume = preflight.resume.clone();
            let temperature_k = preflight.temperature_k;
            let direct_commit = preflight.direct_commit;
            if runtime.schedule.is_none() {
                let (schedule, pending) = match resume.as_ref() {
                    Some(resume) => {
                        match MmcfeSchedule::from_resume(config.clone(), resume, temperature_k) {
                            Ok(schedule) => schedule,
                            Err(failure) => {
                                runtime.last_error = Some(failure.message.clone());
                                return Err(failure.into_extension("initialize"));
                            }
                        }
                    }
                    None => (MmcfeSchedule::fresh(config.clone()), Vec::new()),
                };
                runtime.pending_rows.extend(pending);
                runtime.schedule = Some(schedule);
                runtime.started = Some(Instant::now());
            }
            let mut commit_failure: Option<String> = None;
            if direct_commit && !runtime.pending_rows.is_empty() {
                let rows = std::mem::take(&mut runtime.pending_rows);
                let mut failed = None;
                #[cfg(debug_assertions)]
                let injected =
                    std::env::var_os("MOCASSIN_SIM_TEST_MMCFE_FAIL_INIT_COMMIT").is_some();
                #[cfg(not(debug_assertions))]
                let injected = false;
                if injected {
                    failed = Some("injected MMCFE initial commit failure".to_owned());
                } else if let Some(db) = runtime.db.as_mut() {
                    for row in &rows {
                        if let Err(failure) = db.commit_alpha_row(row) {
                            failed = Some(failure.message);
                            break;
                        }
                    }
                }
                if let Some(message) = failed {
                    runtime.pending_rows = rows;
                    runtime.last_error = Some(message.clone());
                    runtime.deferred_exit = Some((ExitCode::IoError, message.clone()));
                    commit_failure = Some(message);
                }
            }
            let schedule = runtime.schedule.as_ref().expect("schedule set");
            let alpha = schedule.current_alpha();
            let message = format!(
                "MMCFE schedule {} at alphaIndex={} alpha={alpha} phase={} phaseCycles={} cycles={} accepted={} bins={} etaS=0.000",
                if resume.is_some() {
                    "resumed"
                } else {
                    "initialized"
                },
                schedule.alpha_index,
                schedule.phase.as_str(),
                schedule.phase_cycles,
                schedule.phase_cycles,
                schedule.log_accepted,
                schedule.config.histogram_size,
            );
            (alpha, message, commit_failure)
        };
        let (alpha, message, commit_failure) = result;
        host.log(LogLevel::Info, &message);
        if let Some(message) = commit_failure {
            return Err(ExtensionError::hook("mmcfe", "initialize", &message));
        }
        host.owns_completion(true)
            .map_err(|_| ExtensionError::hook("mmcfe", "initialize", "owns_completion failed"))?;
        host.set_acceptance_scale(alpha).map_err(|_| {
            ExtensionError::hook("mmcfe", "initialize", "set_acceptance_scale failed")
        })?;
        Ok(())
    }

    fn before_cycle(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        let (alpha, done) = {
            let runtime = self.runtime.lock().expect("mmcfe runtime");
            let Some(schedule) = runtime.schedule.as_ref() else {
                return Err(ExtensionError::hook(
                    "mmcfe",
                    "before_cycle",
                    "MMCFE schedule is not initialized",
                ));
            };
            (schedule.current_alpha(), schedule.done)
        };
        if done {
            host.request_completion().map_err(|_| {
                ExtensionError::hook("mmcfe", "before_cycle", "request_completion failed")
            })?;
            return Ok(());
        }
        host.set_acceptance_scale(alpha).map_err(|_| {
            ExtensionError::hook("mmcfe", "before_cycle", "set_acceptance_scale failed")
        })
    }

    fn after_cycle(
        &mut self,
        host: &mut ExtensionHost<'_>,
        facts: &ExtensionCycleFacts,
    ) -> Result<(), ExtensionError> {
        let (done, alpha_completed, histogram_info, alpha_info) = {
            let mut runtime = self.runtime.lock().expect("mmcfe runtime");
            let temperature_k = runtime
                .preflight
                .as_ref()
                .map_or(0.0, |preflight| preflight.temperature_k);
            let direct = runtime
                .preflight
                .as_ref()
                .is_some_and(|preflight| preflight.direct_commit);
            let Some(schedule) = runtime.schedule.as_mut() else {
                return Err(ExtensionError::hook(
                    "mmcfe",
                    "after_cycle",
                    "MMCFE schedule is not initialized",
                ));
            };
            if facts.outcome == mocassin_extension::ExtensionCycleOutcome::SiteBlocked {
                return Ok(());
            }
            let outcome = match facts.outcome {
                mocassin_extension::ExtensionCycleOutcome::Accepted => MmcCycleOutcome::Accepted,
                mocassin_extension::ExtensionCycleOutcome::Rejected => MmcCycleOutcome::Rejected,
                other => {
                    return Err(ExtensionError::hook(
                        "mmcfe",
                        "after_cycle",
                        &format!("unexpected MMC cycle outcome {other:?}"),
                    ));
                }
            };
            let phase_before = schedule.phase;
            let alpha_before = schedule.alpha_index;
            let relax_sum_before = schedule.relax_sum_ev;
            let relax_count_before = schedule.relax_sample_count;
            let rows = schedule
                .record_cycle(outcome, facts.lattice_energy_ev, temperature_k)
                .map_err(|failure| failure.into_extension("after_cycle"))?;
            let alpha_completed = !rows.is_empty();
            let completed_row = rows.first().cloned();
            let mut record_failure = None;
            for row in rows {
                if direct {
                    #[cfg(debug_assertions)]
                    let injected =
                        std::env::var_os("MOCASSIN_SIM_TEST_MMCFE_FAIL_ALPHA_COMMIT").is_some();
                    #[cfg(not(debug_assertions))]
                    let injected = false;
                    if injected {
                        record_failure = Some("injected MMCFE alpha commit failure".to_owned());
                        runtime.deferred_exit = Some((
                            ExitCode::IoError,
                            "injected MMCFE alpha commit failure".to_owned(),
                        ));
                        break;
                    }
                    if let Some(db) = runtime.db.as_mut() {
                        match db.commit_alpha_row(&row) {
                            Ok(()) => {}
                            Err(failure) => {
                                record_failure = Some(failure.message.clone());
                                runtime.deferred_exit = Some((ExitCode::IoError, failure.message));
                                break;
                            }
                        }
                    }
                } else {
                    runtime.pending_rows.push(row);
                }
            }
            #[cfg(debug_assertions)]
            if record_failure.is_none()
                && let Ok(value) = std::env::var("MOCASSIN_SIM_TEST_MMCFE_FAIL_CYCLE")
                && let Ok(limit) = value.parse::<u64>()
                && facts.cycles >= limit
            {
                record_failure = Some(format!("injected MMCFE failure at cycle {}", facts.cycles));
            }
            if let Some(message) = record_failure {
                runtime.last_error = Some(message.clone());
                return Err(ExtensionError::hook("mmcfe", "after_cycle", &message));
            }
            let schedule = runtime.schedule.as_ref().expect("schedule still set");
            let elapsed = runtime
                .started
                .map_or(0.0, |start| start.elapsed().as_secs_f64());
            let total = schedule.config.alpha_points()
                * (schedule.config.relax_cycles + schedule.config.log_cycles);
            let completed = u64::from(schedule.alpha_index)
                * (schedule.config.relax_cycles + schedule.config.log_cycles)
                + schedule.phase_cycles;
            let remaining = total.saturating_sub(completed);
            let rate = if elapsed > 0.0 {
                completed as f64 / elapsed
            } else {
                0.0
            };
            let eta = if rate > 0.0 {
                remaining as f64 / rate
            } else {
                0.0
            };
            let histogram_info = if phase_before == MmcfePhase::Relax
                && schedule.phase == MmcfePhase::Log
            {
                let mean = if relax_count_before > 0 {
                    relax_sum_before / relax_count_before as f64
                } else {
                    0.0
                };
                Some(format!(
                    "MMCFE histogram prepared alphaIndex={} alpha={} phase=log meanEv={mean:.6} centerEv={:.6} minEv={:.6} maxEv={:.6} bins={} etaS={eta:.3}",
                    alpha_before,
                    schedule.config.alpha_at(u64::from(alpha_before)),
                    mean.round(),
                    schedule.histogram_min_ev,
                    schedule.histogram_max_ev,
                    schedule.config.histogram_size,
                ))
            } else {
                None
            };
            let alpha_info = completed_row.map(|row| {
                format!(
                    "MMCFE alpha complete alphaIndex={} alpha={} phase={} cycles={} accepted={} bins={} underflow={} overflow={} energyEv={:.6} mcs={} etaS={eta:.3}",
                    row.alpha_index,
                    row.alpha,
                    schedule.phase.as_str(),
                    row.cycles,
                    row.accepted,
                    row.bin_count,
                    row.underflow,
                    row.overflow,
                    facts.lattice_energy_ev,
                    facts.mcs,
                )
            });
            (schedule.done, alpha_completed, histogram_info, alpha_info)
        };
        if let Some(info) = histogram_info {
            host.log(LogLevel::Info, &info);
        }
        if let Some(info) = alpha_info {
            host.log(LogLevel::Info, &info);
        }
        if done {
            host.log(LogLevel::Info, "MMCFE schedule complete");
        }
        if done {
            host.request_completion().map_err(|_| {
                ExtensionError::hook("mmcfe", "after_cycle", "request_completion failed")
            })?;
        } else if alpha_completed
            && let Err(error) = host.request_state_save()
            && error == mocassin_extension::HostOperationError::InvalidArgument
        {
            return Err(ExtensionError::hook(
                "mmcfe",
                "after_cycle",
                "request_state_save failed",
            ));
        }
        Ok(())
    }

    fn after_block(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        let info = {
            let runtime = self.runtime.lock().expect("mmcfe runtime");
            let Some(schedule) = runtime.schedule.as_ref() else {
                return Ok(());
            };
            let elapsed = runtime
                .started
                .map_or(0.0, |start| start.elapsed().as_secs_f64());
            let total = schedule.config.alpha_points()
                * (schedule.config.relax_cycles + schedule.config.log_cycles);
            let completed = u64::from(schedule.alpha_index)
                * (schedule.config.relax_cycles + schedule.config.log_cycles)
                + schedule.phase_cycles;
            let remaining = total.saturating_sub(completed);
            let rate = if elapsed > 0.0 {
                completed as f64 / elapsed
            } else {
                0.0
            };
            let eta = if rate > 0.0 {
                remaining as f64 / rate
            } else {
                0.0
            };
            format!(
                "MMCFE block alphaIndex={} alpha={} phase={} phaseCycles={} accepted={} bins={} etaS={eta:.3}",
                schedule.alpha_index,
                schedule.current_alpha(),
                schedule.phase.as_str(),
                schedule.phase_cycles,
                schedule.log_accepted,
                schedule.config.histogram_size,
            )
        };
        host.log(LogLevel::Debug, &info);
        Ok(())
    }

    fn finalize(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> {
        let info = {
            let runtime = self.runtime.lock().expect("mmcfe runtime");
            runtime.schedule.as_ref().map_or_else(
                || "MMCFE finalized".to_owned(),
                |schedule| {
                    format!(
                        "MMCFE finalized alphaIndex={} phase={} phaseCycles={} accepted={} bins={} done={}",
                        schedule.alpha_index,
                        schedule.phase.as_str(),
                        schedule.phase_cycles,
                        schedule.log_accepted,
                        schedule.config.histogram_size,
                        schedule.done
                    )
                },
            )
        };
        host.log(LogLevel::Info, &info);
        Ok(())
    }
}
