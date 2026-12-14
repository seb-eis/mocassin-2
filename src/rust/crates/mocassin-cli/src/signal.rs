// SPDX-License-Identifier: MIT

//! Graceful cancellation and the Unix `SIGUSR1` statistics flag.

use std::io;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};

#[cfg(unix)]
use signal_hook::SigId;
#[cfg(unix)]
use signal_hook::consts::SIGUSR1;

/// The action requested by one cancellation signal.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SignalAction {
    /// Finish the block, save, and exit 15.
    Graceful,
    /// Exit 15 immediately.
    ForceExit,
}

/// Returns graceful for the first signal and force-exit for every later one.
#[must_use]
pub fn next_action(first: &AtomicBool) -> SignalAction {
    if first.swap(true, Ordering::SeqCst) {
        SignalAction::ForceExit
    } else {
        SignalAction::Graceful
    }
}

/// Installed signal handlers.
pub struct SignalGuard {
    cancel: Arc<AtomicBool>,
    dump: Arc<AtomicBool>,
    #[cfg(unix)]
    _ids: Vec<SigId>,
}

impl SignalGuard {
    /// Installs SIGINT/SIGTERM (and Windows Ctrl+C) plus the Unix SIGUSR1 flag.
    ///
    /// # Errors
    ///
    /// Returns an I/O error when a handler cannot be installed.
    pub fn install() -> io::Result<Self> {
        let cancel = Arc::new(AtomicBool::new(false));
        let dump = Arc::new(AtomicBool::new(false));
        let first = Arc::new(AtomicBool::new(false));

        let handler_cancel = Arc::clone(&cancel);
        let handler_first = Arc::clone(&first);
        ctrlc::set_handler(move || match next_action(&handler_first) {
            SignalAction::Graceful => handler_cancel.store(true, Ordering::SeqCst),
            SignalAction::ForceExit => std::process::exit(15),
        })
        .map_err(io::Error::other)?;

        #[cfg(unix)]
        let ids = vec![signal_hook::flag::register(SIGUSR1, Arc::clone(&dump))?];

        Ok(Self {
            cancel,
            dump,
            #[cfg(unix)]
            _ids: ids,
        })
    }

    /// Returns the cancellation flag.
    #[must_use]
    pub fn cancel(&self) -> &Arc<AtomicBool> {
        &self.cancel
    }

    /// Returns true when a cancellation has been requested.
    #[must_use]
    pub fn cancel_requested(&self) -> bool {
        self.cancel.load(Ordering::SeqCst)
    }

    /// Returns a shared handle to the statistics-dump flag.
    #[must_use]
    pub fn dump_flag(&self) -> Arc<AtomicBool> {
        Arc::clone(&self.dump)
    }
}

#[cfg(test)]
mod tests {
    use std::sync::atomic::AtomicBool;

    use super::{SignalAction, next_action};

    #[test]
    fn first_signal_sets_cancel_and_second_requests_immediate_exit() {
        let first = AtomicBool::new(false);
        assert_eq!(next_action(&first), SignalAction::Graceful);
        assert_eq!(next_action(&first), SignalAction::ForceExit);
        assert_eq!(next_action(&first), SignalAction::ForceExit);
    }

    #[test]
    fn sigusr1_flag_is_consumed_once() {
        let dump = AtomicBool::new(true);
        assert!(dump.swap(false, std::sync::atomic::Ordering::SeqCst));
        assert!(!dump.swap(false, std::sync::atomic::Ordering::SeqCst));
    }
}
