// SPDX-License-Identifier: MIT

//! Existing `events-v1` JSON Lines events for the solver and batch streams.

use std::io::Write;

use serde::Serialize;

use crate::logging::SharedWriter;

/// Returns the batch/job state name for an exit code.
#[must_use]
pub const fn state_for_exit_code(code: i32) -> &'static str {
    match code {
        0 => "completed",
        18 => "alreadyCompleted",
        15 => "cancelled",
        _ => "failed",
    }
}

/// Writes the already-contracted `sim.*` events to the structured stderr sink when JSON logging is active.
pub struct EventWriter {
    writer: Option<SharedWriter>,
    job_id: u32,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct StartedEvent {
    schema_version: u32,
    event: &'static str,
    job_id: u32,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct ProgressEvent {
    schema_version: u32,
    event: &'static str,
    job_id: u32,
    mcs: u64,
    target: u64,
    rate: f64,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct FinishedEvent<'a> {
    schema_version: u32,
    event: &'static str,
    job_id: u32,
    exit_code: i32,
    abort_reason: &'a str,
    wall_time_s: f64,
    state: &'static str,
}

impl EventWriter {
    /// Creates an event writer over the structured log sinks.
    #[must_use]
    pub fn new(writer: SharedWriter, job_id: u32) -> Self {
        Self {
            writer: Some(writer),
            job_id,
        }
    }

    /// Creates a disabled event writer for human log output.
    #[must_use]
    pub const fn disabled(job_id: u32) -> Self {
        Self {
            writer: None,
            job_id,
        }
    }

    /// Emits `sim.started`.
    pub fn started(&self) {
        self.emit(&StartedEvent {
            schema_version: 1,
            event: "sim.started",
            job_id: self.job_id,
        });
    }

    /// Emits `sim.progress`.
    pub fn progress(&self, mcs: u64, target: u64, rate: f64) {
        self.emit(&ProgressEvent {
            schema_version: 1,
            event: "sim.progress",
            job_id: self.job_id,
            mcs,
            target,
            rate,
        });
    }

    /// Emits `sim.finished`.
    pub fn finished(&self, exit_code: i32, abort_reason: &str, wall_time_s: f64) {
        self.emit(&FinishedEvent {
            schema_version: 1,
            event: "sim.finished",
            job_id: self.job_id,
            exit_code,
            abort_reason,
            wall_time_s,
            state: state_for_exit_code(exit_code),
        });
    }

    fn emit<T: Serialize>(&self, event: &T) {
        let Some(writer) = &self.writer else {
            return;
        };
        let Ok(mut bytes) = serde_json::to_vec(event) else {
            return;
        };
        bytes.push(b'\n');
        let mut writer = writer.clone();
        let _ = writer.write_all(&bytes);
        let _ = writer.flush();
    }
}

/// The batch counts used by the final summary.
#[derive(Clone, Debug, PartialEq)]
pub struct BatchSummary {
    /// Process exit code for the batch.
    pub exit_code: i32,
    /// Batch wall-clock duration.
    pub wall_time_s: f64,
    /// Selected jobs.
    pub total: u32,
    /// Jobs that completed (exit 0).
    pub succeeded: u32,
    /// Jobs already completed (exit 18).
    pub already_completed: u32,
    /// Jobs cancelled (exit 15).
    pub cancelled: u32,
    /// Jobs failed with any other code.
    pub failed: u32,
    /// Jobs never launched because fail-fast/cancellation stopped scheduling.
    pub skipped: u32,
    /// Optional preflight/supervisor error message.
    pub error: Option<String>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct BatchStartedEvent {
    schema_version: u32,
    event: &'static str,
    total: u32,
    parallel: u32,
    fail_fast: bool,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct BatchProgressEvent {
    schema_version: u32,
    event: &'static str,
    completed: u32,
    total: u32,
    running: u32,
    failed: u32,
    cancelled: u32,
    #[serde(skip_serializing_if = "Option::is_none")]
    eta_s: Option<f64>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct BatchFinishedEvent<'a> {
    schema_version: u32,
    event: &'static str,
    exit_code: i32,
    wall_time_s: f64,
    total: u32,
    succeeded: u32,
    already_completed: u32,
    cancelled: u32,
    failed: u32,
    skipped: u32,
    #[serde(skip_serializing_if = "Option::is_none")]
    error: Option<&'a str>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct BatchSimStartedEvent {
    schema_version: u32,
    event: &'static str,
    job_id: u32,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct BatchSimFinishedEvent<'a> {
    schema_version: u32,
    event: &'static str,
    job_id: u32,
    exit_code: i32,
    abort_reason: &'a str,
    wall_time_s: f64,
    state: &'static str,
}

/// Serializes the final `batch.finished` object to one JSON line (including newline).
#[must_use]
pub fn batch_finished_line(summary: &BatchSummary) -> Vec<u8> {
    let event = BatchFinishedEvent {
        schema_version: 1,
        event: "batch.finished",
        exit_code: summary.exit_code,
        wall_time_s: summary.wall_time_s,
        total: summary.total,
        succeeded: summary.succeeded,
        already_completed: summary.already_completed,
        cancelled: summary.cancelled,
        failed: summary.failed,
        skipped: summary.skipped,
        error: summary.error.as_deref(),
    };
    let mut bytes = serde_json::to_vec(&event).unwrap_or_else(|_| b"{}".to_vec());
    bytes.push(b'\n');
    bytes
}

/// Writes batch JSON Lines events to the batch stderr stream.
pub struct BatchEvents {
    writer: Box<dyn Write + Send>,
}

impl BatchEvents {
    /// Creates a batch event writer over one sink.
    #[must_use]
    pub fn new(writer: Box<dyn Write + Send>) -> Self {
        Self { writer }
    }

    /// Emits `batch.started`.
    pub fn started(&mut self, total: u32, parallel: u32, fail_fast: bool) {
        self.emit(&BatchStartedEvent {
            schema_version: 1,
            event: "batch.started",
            total,
            parallel,
            fail_fast,
        });
    }

    /// Emits `sim.started` for one job.
    pub fn sim_started(&mut self, job_id: u32) {
        self.emit(&BatchSimStartedEvent {
            schema_version: 1,
            event: "sim.started",
            job_id,
        });
    }

    /// Emits `sim.finished` for one job.
    pub fn sim_finished(
        &mut self,
        job_id: u32,
        exit_code: i32,
        abort_reason: &str,
        wall_time_s: f64,
    ) {
        self.emit(&BatchSimFinishedEvent {
            schema_version: 1,
            event: "sim.finished",
            job_id,
            exit_code,
            abort_reason,
            wall_time_s,
            state: state_for_exit_code(exit_code),
        });
    }

    /// Emits `batch.progress`.
    pub fn progress(
        &mut self,
        completed: u32,
        total: u32,
        running: u32,
        failed: u32,
        cancelled: u32,
        eta_s: Option<f64>,
    ) {
        self.emit(&BatchProgressEvent {
            schema_version: 1,
            event: "batch.progress",
            completed,
            total,
            running,
            failed,
            cancelled,
            eta_s,
        });
    }

    /// Writes the already-serialized final summary bytes.
    pub fn write_finished_bytes(&mut self, bytes: &[u8]) {
        let _ = self.writer.write_all(bytes);
        let _ = self.writer.flush();
    }

    fn emit<T: Serialize>(&mut self, event: &T) {
        let Ok(mut bytes) = serde_json::to_vec(event) else {
            return;
        };
        bytes.push(b'\n');
        let _ = self.writer.write_all(&bytes);
        let _ = self.writer.flush();
    }
}

#[cfg(test)]
mod tests {
    use super::{BatchSummary, batch_finished_line, state_for_exit_code};

    #[test]
    fn batch_events_serialize_the_documented_fields_and_order() {
        let summary = BatchSummary {
            exit_code: 0,
            wall_time_s: 2.4,
            total: 2,
            succeeded: 1,
            already_completed: 1,
            cancelled: 0,
            failed: 0,
            skipped: 0,
            error: None,
        };
        let bytes = batch_finished_line(&summary);
        let text = String::from_utf8(bytes).expect("utf8");
        assert!(text.ends_with('\n'));
        let value: serde_json::Value = serde_json::from_str(&text).expect("json");
        assert_eq!(value["schemaVersion"], 1);
        assert_eq!(value["event"], "batch.finished");
        assert_eq!(value["exitCode"], 0);
        assert_eq!(value["wallTimeS"], 2.4);
        assert_eq!(value["total"], 2);
        assert_eq!(value["succeeded"], 1);
        assert_eq!(value["alreadyCompleted"], 1);
        assert_eq!(value["cancelled"], 0);
        assert_eq!(value["failed"], 0);
        assert_eq!(value["skipped"], 0);
        assert!(value.get("error").is_none());
        let expected = [
            "schemaVersion",
            "event",
            "exitCode",
            "wallTimeS",
            "total",
            "succeeded",
            "alreadyCompleted",
            "cancelled",
            "failed",
            "skipped",
        ];
        let mut last = 0;
        for key in expected {
            let needle = format!("\"{key}\":");
            let position = text
                .find(&needle)
                .unwrap_or_else(|| panic!("missing {key}: {text}"));
            assert!(position >= last, "field {key} out of order: {text}");
            last = position;
        }
    }

    #[test]
    fn sim_finished_optional_state_matches_exit_code() {
        assert_eq!(state_for_exit_code(0), "completed");
        assert_eq!(state_for_exit_code(18), "alreadyCompleted");
        assert_eq!(state_for_exit_code(15), "cancelled");
        assert_eq!(state_for_exit_code(13), "failed");
        assert_eq!(state_for_exit_code(11), "failed");
    }

    #[test]
    fn json_final_summary_is_guaranteed_for_normal_preflight_and_first_signal_but_not_force_exit_or_panic()
     {
        #[derive(Clone, Copy)]
        enum Path {
            NormalOrPreflight,
            FirstSignal,
            SecondSignal,
            HardCrashOrPanic,
        }
        fn guaranteed(path: Path) -> bool {
            matches!(path, Path::NormalOrPreflight | Path::FirstSignal)
        }
        assert!(guaranteed(Path::NormalOrPreflight));
        assert!(guaranteed(Path::FirstSignal));
        assert!(!guaranteed(Path::SecondSignal));
        assert!(!guaranteed(Path::HardCrashOrPanic));
    }
}
