// SPDX-License-Identifier: MIT

//! Monte Carlo solver core for MOCASSIN simulation packages.
//!
//! The crate is built around one [`context::SimulationContext`] per job: a deterministic, allocation-bounded
//! runtime state built once from a validated [`mocassin_types::JobPackage`]. The context owns the lattice and
//! environment arenas, the neighbour-link and cluster runtimes, the energy tables, the selection pools, the KMC
//! jump status, the tracker index space, the counters, and the goals/normalization state. Steps 15–18 consume it;
//! this crate never reads a package, never writes a package, and never opens SQLite.
//!
//! Step 14 builds the context. Step 15 adds the read-only transition-energy evaluator, fixed-order state
//! application, and acceptance-exponential kernel. Step 16 adds the KMC cycle engine, its live tracker and
//! jump-histogram values, the pre-run/block orchestration, the state-write seam, and the direct solver-side resume
//! contract; the persistent `.mcs` writer/reader remains Step 18 and the CLI/HPC run path remains Step 19. Step 17
//! slice 17A adds the MMC cycle engine: selection, the two-site path/rule/energy, Metropolis acceptance, the shared
//! exchange commit, and counters. The MMC run loop, break check, samples, statistics, and state sink remain 17B;
//! the MMC `.mcs` shape/reader remains 17C/Step 18.

#![forbid(unsafe_op_in_unsafe_fn)]

pub mod clock;
pub mod context;
pub mod energy;
pub mod kmc;
pub mod mmc;
pub(crate) mod write_targets;
