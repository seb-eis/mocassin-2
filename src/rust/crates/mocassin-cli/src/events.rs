// SPDX-License-Identifier: MIT

//! Existing `events-v1` JSON Lines events for the solver structured stream.

use std::io::Write;

use serde::Serialize;

use crate::logging::SharedWriter;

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
