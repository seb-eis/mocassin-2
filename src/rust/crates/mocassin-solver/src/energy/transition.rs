// SPDX-License-Identifier: MIT

//! Read-only KMC transition-energy evaluation.

use mocassin_types::{JumpDirectionId, JumpRule, ParticleId, PositionId};

use super::commit;
use super::path::{MAX_PATH_NODES, resolve_rule_path};
use crate::context::{ContextError, EnvId, SimulationContext};

/// The transition-energy view over one simulation context.
///
/// The engine owns no allocation or scratch arena. Callers construct it per operation with
/// `EnergyEngine::new(&mut *context)` so the context has exactly one mutable borrower.
#[derive(Debug)]
pub struct EnergyEngine<'a> {
    ctx: &'a mut SimulationContext,
}

impl<'a> EnergyEngine<'a> {
    /// Borrows the context mutably for evaluation and, in later features, commit operations.
    #[must_use]
    pub const fn new(ctx: &'a mut SimulationContext) -> Self {
        Self { ctx }
    }

    /// Commits the rule's S2 occupations and updates the exact incremental lattice energy.
    ///
    /// Every affected final cluster tuple is resolved before the first mutation. The operation does not draw,
    /// accept/reject, update counters/histograms/tracker values, or advance time.
    ///
    /// # Errors
    ///
    /// Returns the Step 14 cluster-code and input errors before mutation, and an invariant error for a
    /// non-finite computed delta. A failed resolve leaves the context unchanged.
    pub fn apply_state_change(
        &mut self,
        selected: EnvId,
        direction: JumpDirectionId,
        rule: &JumpRule,
    ) -> Result<(), ContextError> {
        commit::apply_state_change(self.ctx, selected, direction, rule)
    }

    /// Commits an MMC two-site exchange through the same fixed sequence as `apply_state_change`.
    ///
    /// `a == b` is a no-op. The operation does not touch counters, histograms, tracker values, or time.
    ///
    /// # Errors
    ///
    /// Returns the Step 14 cluster-code and input errors before mutation, and an invariant error for a
    /// non-finite computed delta. A failed resolve leaves the context unchanged.
    pub fn apply_exchange(
        &mut self,
        a: EnvId,
        b: EnvId,
        new_a: ParticleId,
        new_b: ParticleId,
    ) -> Result<(), ContextError> {
        commit::apply_exchange(self.ctx, a, b, new_a, new_b)
    }

    /// Evaluates one MMC two-site exchange without mutating the context.
    ///
    /// Returns `s0` and `s2` in kT; `s2 - s0` is the exchange delta. `a == b` is a no-op (`s0 == s2`).
    ///
    /// # Errors
    ///
    /// Returns the Step 14 cluster-code errors and exit 13 for a non-finite computed energy.
    pub fn exchange_energies(
        &self,
        a: EnvId,
        b: EnvId,
        new_a: ParticleId,
        new_b: ParticleId,
    ) -> Result<ExchangeEnergies, ContextError> {
        let old_a = self.ctx.lattice.particle(a).get();
        let old_b = self.ctx.lattice.particle(b).get();
        let new_a_u8 = new_a.get();
        let new_b_u8 = new_b.get();

        if a == b {
            let s0 = self.ctx.node_energy(a, ParticleId::new(old_a))
                + self.exchange_cluster_s0_single(a);
            return Ok(ExchangeEnergies { s0, s2: s0 });
        }

        // Pair deltas at each site's own links whose partner is the other site.
        let delta_a = self.exchange_pair_delta(a, b, new_a_u8, old_b, new_b_u8)?;
        let delta_b = self.exchange_pair_delta(b, a, new_b_u8, old_a, new_a_u8)?;

        let s0 = self.ctx.node_energy(a, ParticleId::new(old_a))
            + self.ctx.node_energy(b, ParticleId::new(old_b))
            + self.exchange_cluster_s0(a, b);

        let cluster_s2 = self.exchange_cluster_s2(a, b, new_a_u8, new_b_u8)?;
        let s2 = self.ctx.node_energy(a, ParticleId::new(new_a_u8))
            + delta_a
            + self.ctx.node_energy(b, ParticleId::new(new_b_u8))
            + delta_b
            + cluster_s2;

        for (what, value) in [("s0", s0), ("s2", s2)] {
            if !value.is_finite() {
                return Err(ContextError::Invariant { what });
            }
        }
        Ok(ExchangeEnergies { s0, s2 })
    }

    /// Evaluates one KMC rule application without mutating the context.
    ///
    /// All returned energies and barriers are in kT. The caller resolves the rule from the current start
    /// occupation; this method evaluates the supplied state codes and does not draw, accept, or apply a state.
    ///
    /// # Errors
    ///
    /// Returns exit 12 for an invalid direction/rule pairing or a present v1 `static_correction`, the Step 14
    /// cluster-code errors when they are reached, and exit 13 for a non-finite field term or computed energy.
    pub fn transition_energies(
        &self,
        selected: EnvId,
        direction: JumpDirectionId,
        rule: &JumpRule,
    ) -> Result<TransitionEnergies, ContextError> {
        let resolved = resolve_rule_path(self.ctx, selected, direction, rule)?;
        let path = resolved.nodes();
        let s0_particles = resolved.state0();
        let s1_particles = resolved.state1();
        let s2_particles = resolved.state2();
        let length = resolved.len();

        let mut s0 = 0.0_f64;
        let mut s0_clusters = 0.0_f64;
        for node in 0..length {
            let particle = ParticleId::new(s0_particles[node]);
            s0 += self.ctx.node_energy(path[node], particle);
            s0_clusters += self.cluster_s0(path[node], particle);
        }
        s0 += s0_clusters;

        let mut raw_s1 = 0.0_f64;
        for node in 1..length {
            raw_s1 += self
                .ctx
                .node_energy(path[node], ParticleId::new(s1_particles[node]));
        }

        let mut s2 = 0.0_f64;
        let mut s2_clusters = 0.0_f64;
        for node in 0..length {
            let receiver = path[node];
            let position = PositionId::new(self.ctx.dimensions.position_of(receiver));
            let mut value = self
                .ctx
                .node_energy(receiver, ParticleId::new(s2_particles[node]));
            for link in self.ctx.link_range(position) {
                let partner = self.ctx.partner_of(receiver, link);
                let Some(partner_node) = path.iter().position(|candidate| *candidate == partner)
                else {
                    continue;
                };
                if s0_particles[partner_node] == s2_particles[partner_node] {
                    continue;
                }
                let table = self
                    .ctx
                    .job
                    .model
                    .energy
                    .pair_tables
                    .get(link.pair_id as usize)
                    .ok_or(ContextError::Invariant {
                        what: "pair table index",
                    })?;
                let particles = self.ctx.dimensions.pc() as usize;
                let row = usize::from(s2_particles[node]);
                let old = usize::from(s0_particles[partner_node]);
                let new = usize::from(s2_particles[partner_node]);
                value += (table.energies[row * particles + new]
                    - table.energies[row * particles + old])
                    * self.ctx.ev_to_kt();
            }
            s2_clusters += self.cluster_s2(path[node], path, s2_particles)?;
            s2 += value;
        }
        s2 += s2_clusters;

        let field_term = self.field_term(rule)?;
        let conf = s2 - s0;
        let s1 = s0 + raw_s1 + 0.5 * conf;
        let barrier_forward = (s1 - s0) + field_term;
        let barrier_backward = (s1 - s2) - field_term;

        for (what, value) in [
            ("s0", s0),
            ("raw s1", raw_s1),
            ("s2", s2),
            ("s1", s1),
            ("barrier_forward", barrier_forward),
            ("barrier_backward", barrier_backward),
        ] {
            if !value.is_finite() {
                return Err(ContextError::Invariant { what });
            }
        }

        Ok(TransitionEnergies {
            s0,
            s1,
            s2,
            barrier_forward,
            barrier_backward,
            field_term,
        })
    }

    fn cluster_s0(&self, centre: EnvId, particle: ParticleId) -> f64 {
        let position = PositionId::new(self.ctx.dimensions.position_of(centre));
        let cell = self.ctx.dimensions.cell_of(centre);
        let mut total = 0.0_f64;
        for &instance in self.ctx.centres(position) {
            total += self.ctx.cluster_energy(instance, cell, particle);
        }
        total
    }

    fn cluster_s2(
        &self,
        centre: EnvId,
        path: &[EnvId],
        s2_particles: &[u8],
    ) -> Result<f64, ContextError> {
        let position = PositionId::new(self.ctx.dimensions.position_of(centre));
        let cell = self.ctx.dimensions.cell_of(centre);
        let mut total = 0.0_f64;

        for &instance in self.ctx.centres(position) {
            let instance_data =
                self.ctx
                    .clusters
                    .instance(instance)
                    .ok_or(ContextError::Invariant {
                        what: "cluster instance index",
                    })?;
            let (start, _) =
                self.ctx
                    .clusters
                    .slot_range(instance)
                    .ok_or(ContextError::Invariant {
                        what: "cluster slot range",
                    })?;
            let mut overrides = [(0_u8, ParticleId::new(0)); MAX_PATH_NODES];
            let mut override_count = 0_usize;

            for slot in 0..instance_data.slot_count as usize {
                let member = if slot == 0 {
                    centre
                } else {
                    self.ctx.dimensions.wrapped_env(
                        cell,
                        self.ctx.clusters.slot_cells[start + slot],
                        self.ctx.clusters.slot_positions[start + slot],
                    )
                };
                if let Some(path_node) = path.iter().position(|candidate| *candidate == member) {
                    overrides[override_count] =
                        (slot as u8, ParticleId::new(s2_particles[path_node]));
                    override_count += 1;
                }
            }

            let raw = self
                .ctx
                .occupation_code(instance, cell, &overrides[..override_count]);
            let slot_count = instance_data.slot_count;
            if (0..slot_count).any(|slot| (raw >> (u32::from(slot) * 6)) & 0x3F == 0) {
                continue;
            }
            let centre_particle = ParticleId::new((raw & 0x3F) as u8);
            if self.ctx.cluster_row(instance, centre_particle).is_none() {
                continue;
            }

            let canonical = self.ctx.cluster_lookup(instance, raw)?;
            let table = self
                .ctx
                .job
                .model
                .energy
                .cluster_tables
                .get(instance_data.table as usize)
                .ok_or(ContextError::Invariant {
                    what: "cluster table index",
                })?;
            let energy = table
                .energies
                .get(canonical as usize)
                .ok_or(ContextError::Invariant {
                    what: "cluster energy index",
                })?
                * self.ctx.ev_to_kt();
            if !energy.is_finite() {
                return Err(ContextError::Invariant {
                    what: "cluster energy",
                });
            }
            total += energy;
        }

        Ok(total)
    }

    fn exchange_pair_delta(
        &self,
        receiver: EnvId,
        partner: EnvId,
        row_particle: u8,
        old_partner: u8,
        new_partner: u8,
    ) -> Result<f64, ContextError> {
        let position = PositionId::new(self.ctx.dimensions.position_of(receiver));
        let mut total = 0.0_f64;
        for link in self.ctx.link_range(position) {
            if self.ctx.partner_of(receiver, link) != partner {
                continue;
            }
            let table = self
                .ctx
                .job
                .model
                .energy
                .pair_tables
                .get(link.pair_id as usize)
                .ok_or(ContextError::Invariant {
                    what: "pair table index",
                })?;
            let particles = self.ctx.dimensions.pc() as usize;
            let delta = (table.energies[row_particle as usize * particles + new_partner as usize]
                - table.energies[row_particle as usize * particles + old_partner as usize])
                * self.ctx.ev_to_kt();
            if !delta.is_finite() {
                return Err(ContextError::Invariant { what: "pair delta" });
            }
            total += delta;
        }
        Ok(total)
    }

    fn exchange_cluster_s0_single(&self, env: EnvId) -> f64 {
        let position = PositionId::new(self.ctx.dimensions.position_of(env));
        let cell = self.ctx.dimensions.cell_of(env);
        let particle = self.ctx.lattice.particle(env);
        let mut total = 0.0_f64;
        for &instance in self.ctx.centres(position) {
            total += self.ctx.cluster_energy(instance, cell, particle);
        }
        total
    }

    fn exchange_cluster_s0(&self, a: EnvId, b: EnvId) -> f64 {
        let mut total = self.exchange_cluster_s0_single(a);
        // Avoid double counting when a and b are the same environment (handled earlier, but guard anyway).
        if a != b {
            total += self.exchange_cluster_s0_single(b);
        }
        total
    }

    fn exchange_cluster_s2(
        &self,
        a: EnvId,
        b: EnvId,
        new_a: u8,
        new_b: u8,
    ) -> Result<f64, ContextError> {
        let mut total = 0.0_f64;
        // Instances centred at a.
        total += self.exchange_cluster_s2_one(a, b, new_a, new_b)?;
        if a != b {
            // Instances centred at b.
            total += self.exchange_cluster_s2_one(b, a, new_b, new_a)?;
        }
        Ok(total)
    }

    fn exchange_cluster_s2_one(
        &self,
        centre_env: EnvId,
        other_env: EnvId,
        new_centre: u8,
        new_other: u8,
    ) -> Result<f64, ContextError> {
        let position = PositionId::new(self.ctx.dimensions.position_of(centre_env));
        let cell = self.ctx.dimensions.cell_of(centre_env);
        let mut total = 0.0_f64;
        for &instance in self.ctx.centres(position) {
            let instance_data =
                self.ctx
                    .clusters
                    .instance(instance)
                    .ok_or(ContextError::Invariant {
                        what: "cluster instance index",
                    })?;
            let (start, _) =
                self.ctx
                    .clusters
                    .slot_range(instance)
                    .ok_or(ContextError::Invariant {
                        what: "cluster slot range",
                    })?;
            let mut overrides = [(0_u8, ParticleId::new(0)); 9];
            let mut count = 0_usize;
            for slot in 0..instance_data.slot_count as usize {
                let member = if slot == 0 {
                    centre_env
                } else {
                    self.ctx.dimensions.wrapped_env(
                        cell,
                        self.ctx.clusters.slot_cells[start + slot],
                        self.ctx.clusters.slot_positions[start + slot],
                    )
                };
                if member == centre_env {
                    overrides[count] = (slot as u8, ParticleId::new(new_centre));
                    count += 1;
                } else if member == other_env {
                    overrides[count] = (slot as u8, ParticleId::new(new_other));
                    count += 1;
                }
            }

            let raw = self
                .ctx
                .occupation_code(instance, cell, &overrides[..count]);
            let slot_count = instance_data.slot_count;
            if (0..slot_count).any(|slot| (raw >> (u32::from(slot) * 6)) & 0x3F == 0) {
                continue;
            }
            let centre_particle = ParticleId::new((raw & 0x3F) as u8);
            if self.ctx.cluster_row(instance, centre_particle).is_none() {
                continue;
            }
            let canonical = self.ctx.cluster_lookup(instance, raw)?;
            let table = self
                .ctx
                .job
                .model
                .energy
                .cluster_tables
                .get(instance_data.table as usize)
                .ok_or(ContextError::Invariant {
                    what: "cluster table index",
                })?;
            let energy = table
                .energies
                .get(canonical as usize)
                .ok_or(ContextError::Invariant {
                    what: "cluster energy index",
                })?
                * self.ctx.ev_to_kt();
            if !energy.is_finite() {
                return Err(ContextError::Invariant {
                    what: "cluster energy",
                });
            }
            total += energy;
        }
        Ok(total)
    }

    fn field_term(&self, rule: &JumpRule) -> Result<f64, ContextError> {
        let scale = self.ctx.field_scale();
        if scale == 0.0 {
            return Ok(0.0);
        }
        let direction = self.ctx.field_direction();
        let transport = rule.charge_transport_vector;
        let term = -0.5
            * scale
            * (transport[0] * direction[0]
                + transport[1] * direction[1]
                + transport[2] * direction[2]);
        if !term.is_finite() {
            return Err(ContextError::NonFiniteFactor { what: "field term" });
        }
        Ok(term)
    }
}

/// The KMC transition energies of one resolved rule application, in kT.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct TransitionEnergies {
    /// The current-state path energy, including separate cluster terms at path centres.
    pub s0: f64,
    /// The full midpoint state energy `s0 + raw_s1 + 0.5 * (s2 - s0)`.
    pub s1: f64,
    /// The final-state path energy after every path node's owner-major corrections.
    pub s2: f64,
    /// `b01 = (s1 - s0) + field_term`.
    pub barrier_forward: f64,
    /// `b10 = (s1 - s2) - field_term`.
    pub barrier_backward: f64,
    /// `-0.5 * field_scale * (charge_transport_vector · field_direction)`.
    pub field_term: f64,
}

impl TransitionEnergies {
    /// Returns the raw S1 site+pair contribution (node 0 excluded) used by the edge histogram.
    ///
    /// The full S1 is `s0 + raw_s1 + 0.5 * (s2 - s0)`; this accessor recovers the raw contribution without
    /// re-deriving that formula in the KMC engine.
    #[must_use]
    pub fn raw_s1(&self) -> f64 {
        self.s1 - self.s0 - 0.5 * (self.s2 - self.s0)
    }

    /// Returns the no-field forward barrier used by start-unstable classification.
    #[must_use]
    pub const fn barrier_forward_no_field(self) -> f64 {
        self.s1 - self.s0
    }

    /// Returns the no-field backward barrier used by end-unstable classification.
    #[must_use]
    pub const fn barrier_backward_no_field(self) -> f64 {
        self.s1 - self.s2
    }
}

/// The MMC two-site exchange energies, in kT. `delta = s2 - s0`.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct ExchangeEnergies {
    /// The current-state two-site energy.
    pub s0: f64,
    /// The proposed-state two-site energy after the exchange.
    pub s2: f64,
}
