// SPDX-License-Identifier: MIT

//! Solver-side MMC host view over `SimulationContext` for the extension ABI.

use mocassin_extension::{ExtensionCycleFacts, ExtensionHostView, ExtensionState};
use mocassin_extension::{
    ExtensionJobMetadata, ExtensionPhase, ExtensionSimulationKind, HostOperationError, LogLevel,
};

use crate::context::SimulationContext;

/// MMC host state borrowed for one extension hook call.
pub(crate) struct MmcHostState<'a> {
    context: &'a SimulationContext,
    metadata: &'a ExtensionJobMetadata,
    goal: u64,
    saving_enabled: bool,
    in_finalize: bool,
    last_facts: ExtensionCycleFacts,
    acceptance_scale: f64,
    completion_owned: bool,
    completion_requested: bool,
    save_requested: bool,
}

impl<'a> MmcHostState<'a> {
    #[allow(clippy::too_many_arguments)]
    pub(crate) fn new(
        context: &'a SimulationContext,
        metadata: &'a ExtensionJobMetadata,
        goal: u64,
        saving_enabled: bool,
        in_finalize: bool,
        last_facts: ExtensionCycleFacts,
        acceptance_scale: f64,
        completion_owned: bool,
    ) -> Self {
        Self {
            context,
            metadata,
            goal,
            saving_enabled,
            in_finalize,
            last_facts,
            acceptance_scale,
            completion_owned,
            completion_requested: false,
            save_requested: false,
        }
    }

    pub(crate) const fn acceptance_scale(&self) -> f64 {
        self.acceptance_scale
    }

    pub(crate) const fn completion_owned(&self) -> bool {
        self.completion_owned
    }

    pub(crate) const fn completion_requested(&self) -> bool {
        self.completion_requested
    }

    pub(crate) const fn save_requested(&self) -> bool {
        self.save_requested
    }
}

impl ExtensionHostView for MmcHostState<'_> {
    fn log(&mut self, extension: &str, level: LogLevel, message: &str) {
        match level {
            LogLevel::Error => tracing::error!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "mmc",
                model_signature = %self.metadata.model_signature,
                "{}",
                message
            ),
            LogLevel::Warn => tracing::warn!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "mmc",
                model_signature = %self.metadata.model_signature,
                "{}",
                message
            ),
            LogLevel::Info => tracing::info!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "mmc",
                model_signature = %self.metadata.model_signature,
                "{}",
                message
            ),
            LogLevel::Debug => tracing::debug!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "mmc",
                model_signature = %self.metadata.model_signature,
                "{}",
                message
            ),
            LogLevel::Trace => tracing::trace!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "mmc",
                model_signature = %self.metadata.model_signature,
                "{}",
                message
            ),
        }
    }

    fn environment_count(&self) -> u32 {
        u32::try_from(self.context.lattice.particles().len()).unwrap_or(u32::MAX)
    }

    fn particle_count(&self) -> u32 {
        self.context.dimensions.pc()
    }

    fn lattice_dimensions(&self) -> [u32; 4] {
        [
            self.context.dimensions.a(),
            self.context.dimensions.b(),
            self.context.dimensions.c(),
            self.context.dimensions.p(),
        ]
    }

    fn particle_at(&self, environment: u32) -> Option<u8> {
        self.context
            .lattice
            .particles()
            .get(environment as usize)
            .map(|particle| particle.get())
    }

    fn state(&self) -> ExtensionState {
        ExtensionState {
            phase: ExtensionPhase::Mmc,
            cycles: self.context.counters.cycles,
            mcs: self.context.counters.mcs,
            goal: self.goal,
            simulated_time_s: 0.0,
            lattice_energy_ev: self.context.lattice_energy_ev,
        }
    }

    fn job_metadata(&self) -> &ExtensionJobMetadata {
        self.metadata
    }

    fn cycle_facts(&self) -> ExtensionCycleFacts {
        self.last_facts
    }

    fn request_state_save(&mut self) -> Result<(), HostOperationError> {
        if !self.saving_enabled {
            return Err(HostOperationError::Unavailable);
        }
        self.save_requested = true;
        Ok(())
    }

    fn set_acceptance_scale(&mut self, scale: f64) -> Result<(), HostOperationError> {
        if self.in_finalize {
            return Err(HostOperationError::Unavailable);
        }
        if !scale.is_finite() || scale < 0.0 {
            return Err(HostOperationError::InvalidArgument);
        }
        self.acceptance_scale = scale;
        Ok(())
    }

    fn owns_completion(&mut self, enabled: bool) -> Result<(), HostOperationError> {
        if self.in_finalize {
            return Err(HostOperationError::Unavailable);
        }
        self.completion_owned = enabled;
        if !enabled {
            self.completion_requested = false;
        }
        Ok(())
    }

    fn request_completion(&mut self) -> Result<(), HostOperationError> {
        if self.in_finalize {
            return Err(HostOperationError::Unavailable);
        }
        if !self.completion_owned {
            return Err(HostOperationError::InvalidArgument);
        }
        self.completion_requested = true;
        Ok(())
    }
}

/// The MMC kind descriptor used for initial cycle facts.
pub(crate) fn initial_mmc_facts(context: &SimulationContext) -> ExtensionCycleFacts {
    ExtensionCycleFacts {
        kind: ExtensionSimulationKind::Mmc,
        outcome: mocassin_extension::ExtensionCycleOutcome::Unknown,
        has_delta_energy: false,
        delta_energy_ev: 0.0,
        cycles: context.counters.cycles,
        mcs: context.counters.mcs,
        lattice_energy_ev: context.lattice_energy_ev,
    }
}
