// SPDX-License-Identifier: MIT

//! The `mocassin-sim` argument surface.

use std::path::PathBuf;

use clap::{Parser, ValueEnum};

fn long_version() -> &'static str {
    let profile = if cfg!(debug_assertions) {
        "debug"
    } else {
        "release"
    };
    let format = mocassin_msl::SUPPORTED_FORMAT_VERSION;
    Box::leak(
        format!(
            "{}\ngit: {}\npackage-format: {format} (supported {format})\nprofile: {profile}",
            env!("CARGO_PKG_VERSION"),
            option_env!("MOCASSIN_GIT_SHA").unwrap_or("unknown")
        )
        .into_boxed_str(),
    )
}

/// Command-line options for the MOCASSIN solver.
#[derive(Debug, Parser)]
#[command(
    name = "mocassin-sim",
    version,
    long_version = long_version(),
    about = "MOCASSIN Monte Carlo solver",
    after_help = "Subcommands:\n  batch  Run a selected set of jobs with a bounded worker pool\n\nUse `mocassin-sim batch --help` for batch options."
)]
pub struct Cli {
    /// The immutable `.msl` package to inspect or run.
    #[arg(long, value_name = "path")]
    pub db: PathBuf,

    /// The 1-based job id.
    #[arg(long, value_name = "id", value_parser = parse_job)]
    pub job: u32,

    /// The exact shard output directory; used verbatim.
    #[arg(long, value_name = "shard-dir", conflicts_with = "io_root")]
    pub io: Option<PathBuf>,

    /// The jobs root; the 1000-job shard is computed from the job id.
    #[arg(long, value_name = "jobs-root", conflicts_with = "io")]
    pub io_root: Option<PathBuf>,

    /// Redirect the process statistics dump to a job-prefixed shard file.
    #[arg(long, value_name = "file", conflicts_with_all = ["dry_run", "validate_only"])]
    pub stdout: Option<PathBuf>,

    /// Override the effective seed for this process (exactly 64 hexadecimal characters).
    #[arg(long, value_name = "hex32", value_parser = parse_seed)]
    pub seed: Option<[u8; 32]>,

    /// Worker threads in 1..=256; only 1 is effective in 19A.
    #[arg(long, value_name = "n", value_parser = parse_threads)]
    pub threads: Option<u16>,

    /// Jump-log energy threshold in eV.
    #[arg(long, value_name = "ev", value_parser = parse_jump_log)]
    pub jump_log_max_ev: Option<f64>,

    /// Explicit extension selector: a filesystem path or `builtin:<name>`; repeatable.
    #[arg(
        long,
        value_name = "selector",
        action = clap::ArgAction::Append,
        conflicts_with = "no_extensions"
    )]
    pub extension: Vec<PathBuf>,

    /// Name-keyed JSON extension configuration map; requires `--extension`.
    #[arg(
        long,
        value_name = "json",
        requires = "extension",
        conflicts_with = "no_extensions"
    )]
    pub extension_config: Option<String>,

    /// Disable all extensions and package extension configuration; guarantees a pure run.
    #[arg(long)]
    pub no_extensions: bool,

    /// Log level (the only filter; `RUST_LOG` is ignored).
    #[arg(long, value_enum, default_value = "info")]
    pub log_level: LogLevel,

    /// Log format.
    #[arg(long, value_enum, default_value = "human")]
    pub log_format: LogFormat,

    /// Redirect the process structured log to a job-prefixed shard file.
    #[arg(long, value_name = "file", conflicts_with_all = ["dry_run", "validate_only"])]
    pub log_file: Option<PathBuf>,

    /// Load, validate, and print the summary; write nothing.
    #[arg(long, conflicts_with_all = ["validate_only", "no_state", "stdout", "log_file"])]
    pub dry_run: bool,

    /// Validate the package/job and phase-0/phase-1 context binding; write nothing.
    #[arg(long, conflicts_with_all = ["dry_run", "stdout", "log_file"])]
    pub validate_only: bool,

    /// Do not read or write `.mcs` state; benchmark mode.
    #[arg(long, conflicts_with = "dry_run")]
    pub no_state: bool,
}

/// The `--log-level` values.
#[derive(Debug, Clone, Copy, PartialEq, Eq, ValueEnum)]
pub enum LogLevel {
    /// Errors only.
    Error,
    /// Warnings and errors.
    Warn,
    /// Informational messages; the default.
    Info,
    /// Debug diagnostics.
    Debug,
    /// Trace diagnostics.
    Trace,
}

impl LogLevel {
    /// Maps the CLI level to a [`tracing::Level`].
    #[must_use]
    pub const fn tracing_level(self) -> tracing::Level {
        match self {
            Self::Error => tracing::Level::ERROR,
            Self::Warn => tracing::Level::WARN,
            Self::Info => tracing::Level::INFO,
            Self::Debug => tracing::Level::DEBUG,
            Self::Trace => tracing::Level::TRACE,
        }
    }

    /// Returns the lowercase CLI spelling.
    #[must_use]
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Error => "error",
            Self::Warn => "warn",
            Self::Info => "info",
            Self::Debug => "debug",
            Self::Trace => "trace",
        }
    }
}

/// The `--log-format` values.
#[derive(Debug, Clone, Copy, PartialEq, Eq, ValueEnum)]
pub enum LogFormat {
    /// Human-readable log lines.
    Human,
    /// JSON log records.
    Json,
}

impl LogFormat {
    /// Returns the lowercase CLI spelling.
    #[must_use]
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Human => "human",
            Self::Json => "json",
        }
    }
}

/// Command-line options for `mocassin-sim batch`.
#[derive(Debug, Parser)]
#[command(
    name = "batch",
    bin_name = "mocassin-sim batch",
    about = "Run a selected set of jobs with a bounded worker pool"
)]
pub struct BatchCli {
    /// The immutable `.msl` package to run.
    #[arg(long, value_name = "path")]
    pub db: PathBuf,

    /// The job selector (`all`, `N`, `A-B`, comma lists, or `@file`).
    #[arg(long, value_name = "selector|file")]
    pub jobs: String,

    /// The jobs root; shards are computed from job ids.
    #[arg(long, value_name = "jobs-root", default_value = ".")]
    pub io_root: PathBuf,

    /// Worker processes in 1..=256; default is min(CPU count, selected jobs).
    #[arg(long, value_name = "n", value_parser = parse_parallel)]
    pub parallel: Option<u16>,

    /// Stop scheduling new jobs on the first failure and return its code.
    #[arg(long, conflicts_with = "continue_on_error")]
    pub fail_fast: bool,

    /// Record failures, continue, and exit 5 if any job failed (the default).
    #[arg(long, conflicts_with = "fail_fast")]
    pub continue_on_error: bool,

    /// Emit JSON Lines events on stderr and one final summary object on stdout.
    #[arg(long)]
    pub json: bool,

    /// Do not read or write `.mcs` state for any job; benchmark mode.
    #[arg(long)]
    pub no_state: bool,

    /// Worker threads per job in 1..=256; only 1 is effective in 19A/19B.
    #[arg(long, value_name = "n", value_parser = parse_threads)]
    pub threads: Option<u16>,

    /// Jump-log energy threshold in eV for every job.
    #[arg(long, value_name = "ev", value_parser = parse_jump_log)]
    pub jump_log_max_ev: Option<f64>,

    /// Log level for every job's structured log.
    #[arg(long, value_enum, default_value = "info")]
    pub log_level: LogLevel,

    /// Log format for every job's structured log.
    #[arg(long, value_enum, default_value = "human")]
    pub log_format: LogFormat,

    /// Disable all extensions for every child; guarantees pure runs.
    #[arg(long)]
    pub no_extensions: bool,

    /// Extension selection is not accepted in batch mode (exit 10).
    #[arg(
        long,
        value_name = "selector",
        action = clap::ArgAction::Append,
        conflicts_with = "no_extensions"
    )]
    pub extension: Vec<PathBuf>,

    /// Extension config map is not accepted in batch mode (exit 10).
    #[arg(long, value_name = "json", requires = "extension")]
    pub extension_config: Option<String>,

    /// Override the job seed; rejected in batch mode.
    #[arg(long, value_name = "hex32", value_parser = parse_seed)]
    pub seed: Option<[u8; 32]>,
}

/// Parses a batch worker count in `1..=256`.
fn parse_parallel(value: &str) -> Result<u16, String> {
    let parallel = value
        .parse::<u16>()
        .map_err(|_| format!("the parallel count \"{value}\" is not an integer"))?;
    if !(1..=256).contains(&parallel) {
        return Err(format!("the parallel count {parallel} is outside 1..=256"));
    }
    Ok(parallel)
}

/// Parses a 1-based job id.
fn parse_job(value: &str) -> Result<u32, String> {
    let job = value
        .parse::<u32>()
        .map_err(|_| format!("the job id \"{value}\" is not an unsigned 32-bit integer"))?;
    if job == 0 {
        return Err("the job id is 1-based; 0 is not a job".to_owned());
    }
    Ok(job)
}

/// Parses a 64-character hexadecimal seed, case-insensitively.
fn parse_seed(value: &str) -> Result<[u8; 32], String> {
    if value.len() != 64 {
        return Err(format!(
            "the seed must contain exactly 64 hexadecimal characters, found {}",
            value.len()
        ));
    }
    if !value.is_ascii() {
        return Err("the seed must be ASCII hexadecimal".to_owned());
    }

    let mut seed = [0_u8; 32];
    for (index, chunk) in value.as_bytes().as_chunks::<2>().0.iter().enumerate() {
        let text = core::str::from_utf8(chunk).expect("ASCII bytes");
        seed[index] = u8::from_str_radix(text, 16)
            .map_err(|_| format!("the seed contains a non-hexadecimal pair \"{text}\""))?;
    }
    Ok(seed)
}

/// Parses a thread count in `1..=256`.
fn parse_threads(value: &str) -> Result<u16, String> {
    let threads = value
        .parse::<u16>()
        .map_err(|_| format!("the thread count \"{value}\" is not an integer"))?;
    if !(1..=256).contains(&threads) {
        return Err(format!("the thread count {threads} is outside 1..=256"));
    }
    Ok(threads)
}

/// Parses a finite jump-log threshold greater than zero.
fn parse_jump_log(value: &str) -> Result<f64, String> {
    let limit = value
        .parse::<f64>()
        .map_err(|_| format!("the jump-log threshold \"{value}\" is not a number"))?;
    if !limit.is_finite() || limit <= 0.0 {
        return Err("the jump-log threshold must be finite and greater than zero".to_owned());
    }
    Ok(limit)
}

#[cfg(test)]
mod tests {
    use clap::CommandFactory;
    use clap::Parser;

    use super::{Cli, LogFormat, LogLevel, parse_job, parse_jump_log, parse_seed, parse_threads};

    fn parse(arguments: &[&str]) -> Result<Cli, clap::Error> {
        Cli::try_parse_from(arguments)
    }

    #[test]
    fn the_parser_definition_is_valid() {
        Cli::command().debug_assert();
    }

    #[test]
    fn a_job_id_is_positive() {
        assert_eq!(parse_job("1"), Ok(1));
        assert!(parse_job("0").is_err());
        assert!(parse_job("x").is_err());
    }

    #[test]
    fn a_seed_is_case_insensitive_hexadecimal() {
        let lower = parse_seed(&"ab".repeat(32)).expect("lowercase hex");
        let upper = parse_seed(&"AB".repeat(32)).expect("uppercase hex");
        assert_eq!(lower, upper);
        assert_eq!(lower[0], 0xab);
        assert_eq!(lower[31], 0xab);
    }

    #[test]
    fn a_bad_seed_is_rejected() {
        assert!(parse_seed("00").is_err());
        assert!(parse_seed(&"gg".repeat(32)).is_err());
        assert!(parse_seed(&"é".repeat(32)).is_err());
    }

    #[test]
    fn thread_counts_are_limited_to_one_through_256() {
        assert_eq!(parse_threads("1"), Ok(1));
        assert_eq!(parse_threads("256"), Ok(256));
        assert!(parse_threads("0").is_err());
        assert!(parse_threads("257").is_err());
        assert!(parse_threads("x").is_err());
    }

    #[test]
    fn jump_log_thresholds_are_finite_and_positive() {
        assert_eq!(parse_jump_log("1.5"), Ok(1.5));
        assert!(parse_jump_log("0").is_err());
        assert!(parse_jump_log("-1").is_err());
        assert!(parse_jump_log("NaN").is_err());
        assert!(parse_jump_log("inf").is_err());
    }

    #[test]
    fn the_defaults_are_info_and_human() {
        let cli = parse(&["mocassin-sim", "--db", "p.msl", "--job", "1"]).expect("parse");
        assert_eq!(cli.log_level, LogLevel::Info);
        assert_eq!(cli.log_format, LogFormat::Human);
        assert!(!cli.dry_run);
        assert!(!cli.validate_only);
        assert!(!cli.no_state);
        assert!(cli.extension.is_empty());
    }

    #[test]
    fn extensions_conflict_with_no_extensions() {
        let error = parse(&[
            "mocassin-sim",
            "--db",
            "p.msl",
            "--job",
            "1",
            "--extension",
            "x.so",
            "--no-extensions",
        ])
        .expect_err("the options conflict");
        assert_eq!(error.kind(), clap::error::ErrorKind::ArgumentConflict);
    }

    #[test]
    fn extension_config_requires_extension() {
        let error = parse(&[
            "mocassin-sim",
            "--db",
            "p.msl",
            "--job",
            "1",
            "--extension-config",
            "{}",
        ])
        .expect_err("extension-config requires extension");
        assert_eq!(
            error.kind(),
            clap::error::ErrorKind::MissingRequiredArgument
        );
    }

    #[test]
    fn io_and_io_root_conflict() {
        let error = parse(&[
            "mocassin-sim",
            "--db",
            "p.msl",
            "--job",
            "1",
            "--io",
            "a",
            "--io-root",
            "b",
        ])
        .expect_err("the output options conflict");
        assert_eq!(error.kind(), clap::error::ErrorKind::ArgumentConflict);
    }

    #[test]
    fn write_free_modes_conflict_with_redirects_and_each_other() {
        for arguments in [
            vec![
                "mocassin-sim",
                "--db",
                "p.msl",
                "--job",
                "1",
                "--dry-run",
                "--validate-only",
            ],
            vec![
                "mocassin-sim",
                "--db",
                "p.msl",
                "--job",
                "1",
                "--dry-run",
                "--stdout",
                "x",
            ],
            vec![
                "mocassin-sim",
                "--db",
                "p.msl",
                "--job",
                "1",
                "--validate-only",
                "--log-file",
                "x",
            ],
            vec![
                "mocassin-sim",
                "--db",
                "p.msl",
                "--job",
                "1",
                "--dry-run",
                "--no-state",
            ],
        ] {
            assert!(parse(&arguments).is_err(), "{arguments:?}");
        }
    }

    #[test]
    fn a_bad_thread_value_is_a_parse_error() {
        let error = parse(&[
            "mocassin-sim",
            "--db",
            "p.msl",
            "--job",
            "1",
            "--threads",
            "0",
        ])
        .expect_err("the thread count is invalid");
        assert_eq!(error.kind(), clap::error::ErrorKind::ValueValidation);
    }
}
