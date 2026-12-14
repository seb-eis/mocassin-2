// SPDX-License-Identifier: MIT

//! `tracing` initialization and the job/process log tee.

use std::io::{self, Write};
use std::sync::{Arc, Mutex};

use tracing_subscriber::fmt;
use tracing_subscriber::fmt::MakeWriter;

use crate::cli::{LogFormat, LogLevel};

/// A cloneable writer that fans one record out to every configured sink.
#[derive(Clone)]
pub struct SharedWriter {
    sinks: Arc<Mutex<Vec<Box<dyn Write + Send>>>>,
}

impl SharedWriter {
    /// Creates a writer over the given sinks.
    #[must_use]
    pub fn new(sinks: Vec<Box<dyn Write + Send>>) -> Self {
        Self {
            sinks: Arc::new(Mutex::new(sinks)),
        }
    }
}

impl Write for SharedWriter {
    fn write(&mut self, buffer: &[u8]) -> io::Result<usize> {
        let mut sinks = self.sinks.lock().expect("log sinks");
        let mut first_error = None;
        for sink in sinks.iter_mut() {
            if let Err(error) = sink.write_all(buffer) {
                first_error.get_or_insert(error);
            }
        }
        first_error.map_or(Ok(buffer.len()), Err)
    }

    fn flush(&mut self) -> io::Result<()> {
        let mut sinks = self.sinks.lock().expect("log sinks");
        let mut first_error = None;
        for sink in sinks.iter_mut() {
            if let Err(error) = sink.flush() {
                first_error.get_or_insert(error);
            }
        }
        first_error.map_or(Ok(()), Err)
    }
}

impl<'a> MakeWriter<'a> for SharedWriter {
    type Writer = Self;

    fn make_writer(&'a self) -> Self::Writer {
        self.clone()
    }
}

/// Installs a stderr-only subscriber.
pub fn init_stderr(level: LogLevel, format: LogFormat) {
    install(
        SharedWriter::new(vec![Box::new(io::stderr())]),
        level,
        format,
    );
}

/// Installs a subscriber over the given writer.
pub fn init_with(writer: SharedWriter, level: LogLevel, format: LogFormat) {
    install(writer, level, format);
}

fn install(writer: SharedWriter, level: LogLevel, format: LogFormat) {
    let level = level.tracing_level();
    let _ = match format {
        LogFormat::Human => fmt()
            .with_writer(writer)
            .with_max_level(level)
            .with_target(false)
            .with_ansi(false)
            .try_init(),
        LogFormat::Json => fmt()
            .with_writer(writer)
            .with_max_level(level)
            .with_target(false)
            .with_ansi(false)
            .json()
            .with_current_span(false)
            .with_span_list(false)
            .try_init(),
    };
}
