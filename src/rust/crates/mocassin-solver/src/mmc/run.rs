// SPDX-License-Identifier: MIT

//! The MMC block loop, aborts, progress, samples, and state-write decisions.

use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use mocassin_types::SimulationKind;

use crate::clock::Clock;
use crate::context::ContextError;
use crate::write_targets::TargetCursor;

use super::break_check::BreakWarnings;
use super::engine::MmcEngine;
use super::error::MmcError;
use super::outcome::{MmcAbort, MmcSummary};
use super::progress::{MmcProgress, MmcProgressSink};
use super::resume::MmcResumePhase;
use super::sink::{MmcStateSink, MmcStateSnapshot};

impl MmcEngine<'_> {
    /// Runs the MMC block loop to completion or a terminal abort.
    ///
    /// # Errors
    ///
    /// A context data/numerical error or an engine invariant stops the run with its own exit code and attempts
    /// one final `"error"` state write. A sink failure stops the run with exit 16 and is never retried. A
    /// completed run, a configured limit, and cancellation are normal summaries, not errors.
    pub fn run(
        &mut self,
        cancel: &AtomicBool,
        progress: &mut dyn MmcProgressSink,
        state_sink: &mut dyn MmcStateSink,
        clock: &dyn Clock,
    ) -> Result<MmcSummary, MmcError> {
        if self.ctx.kind != SimulationKind::Mmc {
            return Err(ContextError::InvalidInput {
                what: "MMC run",
                detail: "the context is not an MMC simulation".to_owned(),
            }
            .into());
        }

        let wall_start = clock.elapsed();
        let mut block_start = wall_start;
        let entry = Boundary::new(
            wall_start,
            wall_start,
            block_start,
            self.ctx.counters.mcs,
            self.ctx.counters.cycles,
            self.wall_time_base_s,
        );
        if matches!(self.resume_phase, Some(MmcResumePhase::Completed)) {
            return self.entry_terminal(MmcAbort::AlreadyCompleted, entry, progress);
        }
        if matches!(self.resume_phase, Some(MmcResumePhase::Equilibrium)) {
            return self.entry_terminal(MmcAbort::EquilibriumReached, entry, progress);
        }
        if self.ctx.counters.mcs >= self.goals.target_mcs {
            return self.entry_terminal(MmcAbort::AlreadyCompleted, entry, progress);
        }
        if self.terminal_equilibrium {
            return self.finish(MmcAbort::EquilibriumReached, entry, state_sink, progress);
        }

        let mut targets = TargetCursor::new(
            0,
            self.goals.target_mcs,
            self.settings.write_out_count,
            self.ctx.counters.mcs,
        );
        loop {
            for _ in 0..self.goals.cycles_per_block {
                if let Err(error) = self.run_cycle() {
                    let boundary = Boundary::new(
                        clock.elapsed(),
                        wall_start,
                        block_start,
                        self.ctx.counters.mcs,
                        self.ctx.counters.cycles,
                        self.wall_time_base_s,
                    );
                    return self.cycle_error(error, boundary, state_sink);
                }
            }

            let now = clock.elapsed();
            let boundary = Boundary::new(
                now,
                wall_start,
                block_start,
                self.ctx.counters.mcs,
                self.ctx.counters.cycles,
                self.wall_time_base_s,
            );
            block_start = now;
            self.drain_break_warnings();
            if let Err(error) = self.append_periodic_sample() {
                return self.cycle_error(error, boundary, state_sink);
            }
            while targets.next(self.ctx.counters.mcs).is_some() {
                if !self.settings.no_saving {
                    self.write_state(state_sink, "running", false, boundary.elapsed_s)?;
                }
            }
            progress.on_progress(&self.progress(boundary));

            if cancel.load(Ordering::Relaxed) {
                return self.finish(MmcAbort::Cancelled, boundary, state_sink, progress);
            }
            if self.ctx.counters.mcs >= self.goals.target_mcs {
                return self.finish(MmcAbort::Completed, boundary, state_sink, progress);
            }
            if self.terminal_equilibrium {
                return self.finish(MmcAbort::EquilibriumReached, boundary, state_sink, progress);
            }
            if self.time_limit_triggered(boundary) {
                return self.finish(MmcAbort::TimeLimit, boundary, state_sink, progress);
            }
            if self.rate_limit_triggered(boundary) {
                return self.finish(MmcAbort::RateLimit, boundary, state_sink, progress);
            }
        }
    }

    fn entry_terminal(
        &self,
        abort: MmcAbort,
        boundary: Boundary,
        progress: &mut dyn MmcProgressSink,
    ) -> Result<MmcSummary, MmcError> {
        let summary = self.summary(abort, boundary, false);
        progress.on_finish(&summary);
        Ok(summary)
    }

    fn finish(
        &mut self,
        abort: MmcAbort,
        boundary: Boundary,
        state_sink: &mut dyn MmcStateSink,
        progress: &mut dyn MmcProgressSink,
    ) -> Result<MmcSummary, MmcError> {
        self.drain_break_warnings();
        if let Err(error) = self.append_final_sample() {
            return self.cycle_error(error, boundary, state_sink);
        }
        let mut final_written = false;
        if !self.settings.no_saving {
            self.write_state(state_sink, abort.reason(), true, boundary.elapsed_s)?;
            final_written = true;
        }
        let summary = self.summary(abort, boundary, final_written);
        progress.on_finish(&summary);
        Ok(summary)
    }

    fn cycle_error(
        &mut self,
        error: MmcError,
        boundary: Boundary,
        state_sink: &mut dyn MmcStateSink,
    ) -> Result<MmcSummary, MmcError> {
        self.drain_break_warnings();
        if !self.settings.no_saving {
            self.write_state(state_sink, "error", true, boundary.elapsed_s)?;
        }
        Err(error)
    }

    fn summary(
        &self,
        abort: MmcAbort,
        boundary: Boundary,
        final_state_written: bool,
    ) -> MmcSummary {
        MmcSummary {
            abort,
            cycles: self.ctx.counters.cycles,
            mcs: self.ctx.counters.mcs,
            target_mcs: self.goals.target_mcs,
            wall_time_s: boundary.elapsed_s,
            mcs_rate: boundary.mcs_rate,
            cycle_rate: boundary.cycle_rate,
            acceptance_rate: self.stats.acceptance_rate(),
            lattice_energy_ev: self.ctx.lattice_energy_ev,
            mean_lattice_energy_ev: self
                .stats
                .mean_lattice_energy_ev()
                .unwrap_or(self.ctx.lattice_energy_ev),
            energy_sample_count: self.stats.energy_samples().len() as u64,
            break_warnings: self.break_warnings,
            final_state_written,
        }
    }

    fn progress(&self, boundary: Boundary) -> MmcProgress {
        let eta_s = if boundary.mcs_rate > 0.0 {
            Some(
                (self.goals.target_mcs.saturating_sub(self.ctx.counters.mcs) as f64)
                    / boundary.mcs_rate,
            )
        } else {
            None
        };
        MmcProgress {
            mcs: self.ctx.counters.mcs,
            target_mcs: self.goals.target_mcs,
            cycles: self.ctx.counters.cycles,
            elapsed_s: boundary.elapsed_s,
            mcs_rate: boundary.mcs_rate,
            cycle_rate: boundary.cycle_rate,
            eta_s,
            acceptance_rate: self.stats.acceptance_rate(),
            lattice_energy_ev: self.ctx.lattice_energy_ev,
            mean_lattice_energy_ev: self
                .stats
                .mean_lattice_energy_ev()
                .unwrap_or(self.ctx.lattice_energy_ev),
            equilibrium_reached: self.terminal_equilibrium,
        }
    }

    fn write_state(
        &self,
        state_sink: &mut dyn MmcStateSink,
        abort_reason: &'static str,
        is_final: bool,
        wall_time_s: f64,
    ) -> Result<(), MmcError> {
        state_sink
            .write(MmcStateSnapshot {
                abort_reason,
                is_final,
                wall_time_s,
                goals: self.goals,
                context: &*self.ctx,
                statistics: &self.stats,
            })
            .map_err(MmcError::StateSink)
    }

    fn append_periodic_sample(&mut self) -> Result<(), MmcError> {
        self.stats
            .maybe_sample(self.ctx.counters.mcs, self.ctx.lattice_energy_ev)
            .map_err(MmcError::Context)
    }

    fn append_final_sample(&mut self) -> Result<(), MmcError> {
        self.stats
            .finish_sample(self.ctx.counters.mcs, self.ctx.lattice_energy_ev)
            .map_err(MmcError::Context)
    }

    fn drain_break_warnings(&mut self) {
        drain_pending_warnings(&mut self.pending_break_warnings, &mut self.break_warnings);
    }

    fn time_limit_triggered(&self, boundary: Boundary) -> bool {
        self.settings.time_limit_s.is_some_and(|limit| {
            boundary.elapsed_s >= 1.0 && boundary.elapsed_s + boundary.batch_s > limit as f64
        })
    }

    fn rate_limit_triggered(&self, boundary: Boundary) -> bool {
        self.settings
            .min_success_rate
            .is_some_and(|rate| rate > 0.0 && boundary.elapsed_s > 0.0 && boundary.mcs_rate < rate)
    }
}

fn drain_pending_warnings(pending: &mut BreakWarnings, emitted: &mut u8) {
    let pending = core::mem::take(pending);
    if pending.contains(BreakWarnings::ZERO_ENERGY) {
        *emitted = emitted.saturating_add(1);
        tracing::warn!(
            "MMC equilibrium break skipped: the lattice energy is below the zero-energy floor"
        );
    }
    if pending.contains(BreakWarnings::ZERO_SUM) {
        *emitted = emitted.saturating_add(1);
        tracing::warn!("MMC equilibrium break skipped: the accepted-delta sum is exactly zero");
    }
}

/// One computed boundary used for progress, ETA, and the abort checks.
#[derive(Clone, Copy, Debug)]
struct Boundary {
    elapsed_s: f64,
    batch_s: f64,
    mcs_rate: f64,
    cycle_rate: f64,
}

impl Boundary {
    fn new(
        now: Duration,
        wall_start: Duration,
        block_start: Duration,
        mcs: u64,
        cycles: u64,
        wall_time_base_s: f64,
    ) -> Self {
        let elapsed_s = wall_time_base_s + now.saturating_sub(wall_start).as_secs_f64();
        let batch_s = now.saturating_sub(block_start).as_secs_f64();
        let (mcs_rate, cycle_rate) = if elapsed_s > 0.0 {
            (mcs as f64 / elapsed_s, cycles as f64 / elapsed_s)
        } else {
            (0.0, 0.0)
        };
        Self {
            elapsed_s,
            batch_s,
            mcs_rate,
            cycle_rate,
        }
    }
}

#[cfg(test)]
mod tests {
    use std::path::Path;
    use std::sync::atomic::AtomicBool;
    use std::time::Duration;

    use mocassin_msl::Package;
    use mocassin_types::ReaderLimits;

    use super::{MmcEngine, drain_pending_warnings};
    use crate::clock::Clock;
    use crate::context::{ContextOptions, InitOutcome, SimulationContext};
    use crate::mmc::{
        BreakWarnings, MmcOptions, MmcProgress, MmcProgressSink, MmcStateSink, MmcStateSinkError,
        MmcStateSnapshot, MmcSummary,
    };

    #[test]
    fn mmc_break_warnings_both_guards_drain_once() {
        let mut pending = BreakWarnings::ZERO_ENERGY.union(BreakWarnings::ZERO_SUM);
        let mut emitted = 0;
        drain_pending_warnings(&mut pending, &mut emitted);
        assert_eq!(emitted, 2);
        assert!(pending.is_empty());
        drain_pending_warnings(&mut pending, &mut emitted);
        assert_eq!(emitted, 2);
    }

    struct ZeroClock;
    impl Clock for ZeroClock {
        fn elapsed(&self) -> Duration {
            Duration::ZERO
        }
    }

    struct Sink {
        writes: usize,
    }
    impl MmcStateSink for Sink {
        fn write(&mut self, _snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError> {
            self.writes += 1;
            Ok(())
        }
    }

    struct Progress {
        finished: Option<MmcSummary>,
    }
    impl MmcProgressSink for Progress {
        fn on_progress(&mut self, _progress: &MmcProgress) {}
        fn on_finish(&mut self, summary: &MmcSummary) {
            self.finished = Some(*summary);
        }
    }

    #[test]
    fn mmc_entry_equilibrium_drains_pending_warning_and_samples() {
        let path = Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../../../tests/contracts/packages/step-13-populated/step-13-populated.msl");
        let job = Package::open_readonly(path, ReaderLimits::default())
            .expect("fixture opens")
            .load_job(2)
            .expect("MMC job maps");
        let mut ctx = match SimulationContext::initialize(job, &ContextOptions::default(), None)
            .expect("context initializes")
        {
            InitOutcome::Ready(context) => *context,
            InitOutcome::AlreadyCompleted { .. } => panic!("fresh MMC job is not completed"),
        };
        let mut engine = MmcEngine::new(&mut ctx, MmcOptions::default()).expect("engine");
        engine.terminal_equilibrium = true;
        engine.pending_break_warnings = BreakWarnings::ZERO_ENERGY;
        let mut sink = Sink { writes: 0 };
        let mut progress = Progress { finished: None };
        let cancel = AtomicBool::new(false);
        let summary = engine
            .run(&cancel, &mut progress, &mut sink, &ZeroClock)
            .expect("entry equilibrium run");
        assert_eq!(summary.abort, crate::mmc::MmcAbort::EquilibriumReached);
        assert_eq!(summary.break_warnings, 1);
        assert_eq!(summary.energy_sample_count, 1);
        assert_eq!(sink.writes, 1);
        assert_eq!(progress.finished, Some(summary));
    }
}
