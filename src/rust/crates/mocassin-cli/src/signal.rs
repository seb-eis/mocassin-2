// SPDX-License-Identifier: MIT

//! Graceful cancellation, the batch force callback, and the Unix `SIGUSR1` statistics flag.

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

/// Applies one signal action: sets cancellation once, or runs the force callback on every later signal.
pub fn apply_signal(
    first: &AtomicBool,
    cancel: &AtomicBool,
    force: Option<&(dyn Fn() + Send + Sync)>,
) -> SignalAction {
    match next_action(first) {
        SignalAction::Graceful => {
            cancel.store(true, Ordering::SeqCst);
            SignalAction::Graceful
        }
        SignalAction::ForceExit => {
            if let Some(force) = force {
                force();
            }
            SignalAction::ForceExit
        }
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
        #[cfg(debug_assertions)]
        let ignore_graceful = std::env::var_os("MOCASSIN_SIM_TEST_IGNORE_GRACEFUL_TERM").is_some();
        #[cfg(not(debug_assertions))]
        let ignore_graceful = false;
        Self::install_inner(None, ignore_graceful)
    }

    /// Installs the signal handlers with a callback run before the second-signal immediate exit.
    ///
    /// # Errors
    ///
    /// Returns an I/O error when a handler cannot be installed.
    pub fn install_with_force(force: Option<Arc<dyn Fn() + Send + Sync>>) -> io::Result<Self> {
        Self::install_inner(force, false)
    }

    fn install_inner(
        force: Option<Arc<dyn Fn() + Send + Sync>>,
        ignore_graceful: bool,
    ) -> io::Result<Self> {
        let cancel = Arc::new(AtomicBool::new(false));
        let dump = Arc::new(AtomicBool::new(false));
        let first = Arc::new(AtomicBool::new(false));

        let handler_cancel = Arc::clone(&cancel);
        let handler_first = Arc::clone(&first);
        ctrlc::set_handler(move || {
            let action = if ignore_graceful {
                match next_action(&handler_first) {
                    SignalAction::Graceful => SignalAction::Graceful,
                    SignalAction::ForceExit => {
                        if let Some(force) = force.as_deref() {
                            force();
                        }
                        SignalAction::ForceExit
                    }
                }
            } else {
                apply_signal(&handler_first, &handler_cancel, force.as_deref())
            };
            if action == SignalAction::ForceExit {
                std::process::exit(15);
            }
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
    use std::sync::Arc;
    use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};

    use super::{SignalAction, apply_signal, next_action};

    #[test]
    fn first_signal_sets_cancel_and_second_requests_immediate_exit() {
        let first = AtomicBool::new(false);
        assert_eq!(next_action(&first), SignalAction::Graceful);
        assert_eq!(next_action(&first), SignalAction::ForceExit);
        assert_eq!(next_action(&first), SignalAction::ForceExit);
    }

    #[test]
    fn batch_first_signal_sets_cancel_and_second_calls_force_then_exits() {
        let first = AtomicBool::new(false);
        let cancel = AtomicBool::new(false);
        let calls = Arc::new(AtomicUsize::new(0));
        let calls_clone = Arc::clone(&calls);
        let force = move || {
            calls_clone.fetch_add(1, Ordering::SeqCst);
        };
        assert_eq!(
            apply_signal(&first, &cancel, Some(&force)),
            SignalAction::Graceful
        );
        assert!(cancel.load(Ordering::SeqCst));
        assert_eq!(calls.load(Ordering::SeqCst), 0);
        assert_eq!(
            apply_signal(&first, &cancel, Some(&force)),
            SignalAction::ForceExit
        );
        assert_eq!(calls.load(Ordering::SeqCst), 1);
        assert_eq!(
            apply_signal(&first, &cancel, Some(&force)),
            SignalAction::ForceExit
        );
        assert_eq!(calls.load(Ordering::SeqCst), 2);
    }

    #[test]
    fn sigusr1_flag_is_consumed_once() {
        let dump = AtomicBool::new(true);
        assert!(dump.swap(false, Ordering::SeqCst));
        assert!(!dump.swap(false, Ordering::SeqCst));
    }
}
