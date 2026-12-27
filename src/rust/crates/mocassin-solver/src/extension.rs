// SPDX-License-Identifier: MIT

//! Solver-side KMC host view over `SimulationContext` for the extension ABI.

use mocassin_extension::{
    ExtensionCycleFacts, ExtensionHostView, ExtensionJobMetadata, ExtensionPhase,
    ExtensionSimulationKind, ExtensionState, HostOperationError, LogLevel,
};

use crate::context::SimulationContext;

/// KMC host state borrowed for one extension hook call.
pub(crate) struct KmcHostState<'a> {
    context: &'a SimulationContext,
    metadata: &'a ExtensionJobMetadata,
    phase: ExtensionPhase,
    goal: u64,
    saving_enabled: bool,
    last_facts: ExtensionCycleFacts,
    save_requested: bool,
}

impl<'a> KmcHostState<'a> {
    pub(crate) fn new(
        context: &'a SimulationContext,
        metadata: &'a ExtensionJobMetadata,
        phase: ExtensionPhase,
        goal: u64,
        saving_enabled: bool,
        last_facts: ExtensionCycleFacts,
    ) -> Self {
        Self {
            context,
            metadata,
            phase,
            goal,
            saving_enabled,
            last_facts,
            save_requested: false,
        }
    }

    pub(crate) const fn save_requested(&self) -> bool {
        self.save_requested
    }
}

impl ExtensionHostView for KmcHostState<'_> {
    fn log(&mut self, extension: &str, level: LogLevel, message: &str) {
        match level {
            LogLevel::Error => tracing::error!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "kmc",
                model_signature = %self.metadata.model_signature,
                "{}",
                message
            ),
            LogLevel::Warn => tracing::warn!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "kmc",
                model_signature = %self.metadata.model_signature,
                "{}",
                message
            ),
            LogLevel::Info => tracing::info!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "kmc",
                model_signature = %self.metadata.model_signature,
                "{}",
                message
            ),
            LogLevel::Debug => tracing::debug!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "kmc",
                model_signature = %self.metadata.model_signature,
                "{}",
                message
            ),
            LogLevel::Trace => tracing::trace!(
                extension = extension,
                job_id = self.metadata.job_id,
                kind = "kmc",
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
            phase: self.phase,
            cycles: self.context.counters.cycles,
            mcs: self.context.counters.mcs,
            goal: self.goal,
            simulated_time_s: self.context.time_s,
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

    fn set_acceptance_scale(&mut self, _scale: f64) -> Result<(), HostOperationError> {
        Err(HostOperationError::Unavailable)
    }

    fn owns_completion(&mut self, _enabled: bool) -> Result<(), HostOperationError> {
        Err(HostOperationError::Unavailable)
    }

    fn request_completion(&mut self) -> Result<(), HostOperationError> {
        Err(HostOperationError::Unavailable)
    }
}

/// The KMC kind descriptor used for initial cycle facts.
pub(crate) fn initial_kmc_facts(context: &SimulationContext) -> ExtensionCycleFacts {
    ExtensionCycleFacts {
        kind: ExtensionSimulationKind::Kmc,
        outcome: mocassin_extension::ExtensionCycleOutcome::Unknown,
        has_delta_energy: false,
        delta_energy_ev: 0.0,
        cycles: context.counters.cycles,
        mcs: context.counters.mcs,
        lattice_energy_ev: context.lattice_energy_ev,
    }
}
