// SPDX-License-Identifier: MIT

//! `mocassin-sim` command-line entry point.

mod batch;
mod cli;
mod dry_run;
mod events;
mod extensions;
mod logging;
mod mmcfe;
mod run;
mod selector;
mod shard;
mod signal;
mod solver_json;
mod statistics;

use std::process::ExitCode as ProcessExitCode;

use clap::Parser;
use clap::error::ErrorKind;
use mocassin_types::ExitCode;

use cli::{BatchCli, Cli};

fn main() -> ProcessExitCode {
    match std::panic::catch_unwind(run) {
        Ok(code) => ProcessExitCode::from(code.code()),
        Err(_) => {
            eprintln!("error: internal error: the solver path panicked");
            tracing::error!("internal error: the solver path panicked");
            ProcessExitCode::from(ExitCode::InternalError.code())
        }
    }
}

fn run() -> ExitCode {
    let raw_args: Vec<std::ffi::OsString> = std::env::args_os().collect();
    if raw_args.get(1).and_then(|arg| arg.to_str()) == Some("batch") {
        let batch_args =
            std::iter::once(raw_args[0].clone()).chain(raw_args.iter().skip(2).cloned());
        let batch = match BatchCli::try_parse_from(batch_args) {
            Ok(batch) => batch,
            Err(error) => {
                let _ = error.print();
                return if matches!(
                    error.kind(),
                    ErrorKind::DisplayHelp | ErrorKind::DisplayVersion
                ) {
                    ExitCode::Completed
                } else {
                    ExitCode::InvalidArguments
                };
            }
        };
        return batch::execute(&batch);
    }

    let cli = match Cli::try_parse_from(raw_args) {
        Ok(cli) => cli,
        Err(error) => {
            let _ = error.print();
            return if matches!(
                error.kind(),
                ErrorKind::DisplayHelp | ErrorKind::DisplayVersion
            ) {
                ExitCode::Completed
            } else {
                ExitCode::InvalidArguments
            };
        }
    };

    // Debug-only hook so the CLI test can exercise the panic containment path.
    #[cfg(debug_assertions)]
    if std::env::var_os("MOCASSIN_SIM_TEST_PANIC").is_some() {
        panic!("MOCASSIN_SIM_TEST_PANIC");
    }

    if cli.dry_run {
        logging::init_stderr(cli.log_level, cli.log_format);
        return dry_run::run(&cli);
    }
    if cli.validate_only {
        logging::init_stderr(cli.log_level, cli.log_format);
        return run::validate_only(&cli);
    }
    run::execute(&cli)
}
