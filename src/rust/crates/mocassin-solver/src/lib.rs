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
//! contract. Step 17 slice 17A adds the MMC cycle engine; 17B adds the MMC run loop, break check, samples,
//! statistics, and state sink. Spec 18A adds [`state::FileStateSink`] and [`state::MmcFileStateSink`], which map
//! the live snapshots to the neutral `.mcs` document in `mocassin-state`; 18B adds [`state::FileStateSource`] and
//! [`state::ResumeAdapter`], which select and decode a state and build the spec-14/spec-16 resume values.
//! Spec 17C adds the solver-side MMC resume payload, adapter/source path, context/engine restore, and continuation.
//! The CLI/HPC run paths live in `mocassin-cli` (single-job KMC and MMC/MMCFE in 19A/19D, batch in 19B).

#![forbid(unsafe_op_in_unsafe_fn)]

pub mod clock;
pub mod context;
pub mod energy;
mod extension;
pub mod kmc;
pub mod mmc;
pub mod state;
pub mod statistics;
pub(crate) mod write_targets;
