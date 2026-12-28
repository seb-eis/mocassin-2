# Specifications

The specifications are the normative description of the reimplementation: what each component must do, the
contracts it exposes, and the evidence that it is complete. They replace the former planning pages.

## Cross-cutting specifications

| Specification | Covers |
| --- | --- |
| [Scope and principles](scope-and-principles.md) | Product definition, decisions, goals, non-goals, functional scope, quality attributes |
| [Architecture](architecture.md) | Repository layout, project and crate boundaries, runtime data flow, process model, technology choices, cross-cutting concerns |
| [Data contracts](data-contracts.md) | Identifiers, hashes, signatures, project JSON, `.msl`, `.msr`, `.mcs`, job folders, events, CLI reports |
| [Quality strategy](quality-strategy.md) | Testing trophy, doubles policy, fixtures, property and acceptance tests, tiers, domain strategy, statistical parity |
| [Toolchain](toolchain.md) | Required image, platform packages, language toolchains, documentation and release tooling, image strategy |
| [Reference build](reference-build.md) | Verified original-solver and model-builder build, package generation, reproducibility |
| [Parity matrix](parity-matrix.md) | Feature-by-feature coverage against the original |
| [Original inventory](original-inventory.md) | Original solution layout and its mapping to the new modules |
| [Open decisions](open-decisions.md) | Decisions still open, gated, or deferred |

## Specification map

A specification is implemented only when its code, tests, and user documentation exist. The detailed acceptance
criteria live in each page.

| Phase | Specification | Outcome |
| --- | --- | --- |
| A. Foundations | [00 — Repository, toolchain, and CI](spec-00-repository-toolchain-and-ci.md) | Monorepo, solution, CI, ADRs, docs skeleton, fixtures |
| A. Foundations | [01 — Domain kernel and project format](spec-01-domain-kernel-and-project-format.md) | Immutable domain kernel, IDs, units, diagnostics, JSON project v1 |
| A. Foundations | [02 — Symmetry and geometry](spec-02-symmetry-and-geometry.md) | Space groups, coordinate systems, P1 expansion, orbit reduction |
| B. Model definition | [03 — Particle and structure models](spec-03-particle-and-structure-models.md) | Particles, sets, cell, sites, dummies, structure preview |
| B. Model definition | [04 — Transition model](spec-04-transition-model.md) | State changes, groups, chains, KMC/MMC transitions |
| B. Model definition | [05 — Energy model](spec-05-energy-model.md) | Environments, filters, clusters, site energies |
| B. Model definition | [06 — Lattice and simulation models](spec-06-lattice-and-simulation-models.md) | Occupation exchanges, dopings, MMC/KMC definitions |
| B. Model definition | [07 — Validation and diagnostics](spec-07-validation-and-diagnostics.md) | Validation pipeline, diagnostic catalog, model statistics |
| C. Compilation | [08 — Model compilation pipeline](spec-08-model-compilation-pipeline.md) | P1 extension, environments, interactions, compiled model |
| C. Compilation | [09 — Parameterization templates](spec-09-parameterization-templates.md) | Templates, stable identities, apply/rebase, signatures |
| C. Compilation | [10 — Job templates and supercells](spec-10-job-templates-and-supercells.md) | Job expansion, inheritance, doping-aware supercells |
| C. Compilation | [11 — Simulation package and `.msl` writer](spec-11-simulation-package-and-msl-writer.md) | Immutable SQLite package, payloads, verification, fixtures |
| C. Compilation | [12 — Build orchestration and CLI](spec-12-build-orchestration-and-cli.md) | Build pipeline and the `mocassin` command surface |
| D. Solver | [13 — Rust solver foundation and package reader](spec-13-rust-solver-foundation-and-package-reader.md) | Rust workspace, `.msl` reader, RNG, job model, dry-run CLI |
| D. Solver | [14 — Simulation context initialization](spec-14-simulation-context-initialization.md) | Arenas, neighbour links, clusters, pools, jump status, goals |
| D. Solver | [15 — Energy engine](spec-15-energy-engine.md) | S0/S1/S2 deltas, state application, exchange energies, field terms |
| D. Solver | [16 — KMC engine](spec-16-kmc-engine.md) | Rejection KMC, normalization, time evolution, aborts |
| D. Solver | [17 — MMC engine](spec-17-mmc-engine.md) | Metropolis MMC, exchanges, equilibrium break |
| D. Solver | [18 — Tracking, statistics, and state writer](spec-18-tracking-statistics-and-state-writer.md) | Trackers, histograms, statistics, `.mcs` writer |
| D. Solver | [19 — Solver CLI, HPC, and extensions](spec-19-solver-cli-hpc-and-extensions.md) | Production CLI, batch/HPC helpers, extension ABI |
| E. Results | [20 — State reader and evaluation API](spec-20-state-reader-and-evaluation-api.md) | `.mcs` reader, `.msr` collection, evaluation queries |
| E. Results | [21 — Analysis, plots, and reports](spec-21-analysis-plots-and-reports.md) | Aggregation, fits, exports, reports |
| E. Results | [22 — Python analysis API](spec-22-python-analysis-api.md) | Read-only Python reader and evaluations |
| F. GUI | [23A — Workspace and project lifecycle](spec-23a-workspace-and-project-lifecycle.md) | Shell, workspace, settings, project lifecycle |
| F. GUI | [23B — Editing, diagnostics, and recovery](spec-23b-editing-diagnostics-and-recovery.md) | Edit/undo, validation surface, autosave, recovery |
| F. GUI | [24A — Model editors: particles and structure](spec-24a-model-editors-particles-and-structure.md) | Editor framework, particles, structure, sites, dummies |
| F. GUI | [24B — Model editors: transitions](spec-24b-model-editors-transitions.md) | State changes, chains, KMC/MMC editors, compile preview |
| F. GUI | [25 — Energy, lattice, and simulation editors](spec-25-model-editors-energy-lattice-simulations.md) | Energy, lattice, and simulation editors |
| F. GUI | [26 — Parameterization, job templates, and build UI](spec-26-parameterization-job-templates-and-build-ui.md) | Parameterization, job templates, build/deploy UI |
| F. GUI | [27 — 3D viewer and visualization](spec-27-3d-viewer-and-visualization.md) | Cross-platform 3D viewer and overlays |
| F. GUI | [28 — Run monitoring and MMCFE UI](spec-28-run-monitoring-and-mmcfe-ui.md) | Run queue, charts, analysis dashboards, MMCFE |
| G. Release | [29 — Validation, parity, performance, and hardening](spec-29-validation-parity-and-performance.md) | Statistical parity, performance, fuzzing, hardening |
| G. Release | [30 — Standalone documentation](spec-30-standalone-documentation.md) | Documentation completion and generated API references |
| G. Release | [31 — Packaging and release](spec-31-packaging-and-release.md) | Binaries, packages, docs artifact, release process |

## Implementation boundary

Implemented through spec 15, spec 16 slices 1–3, spec 17 slices 17A, 17B, and 17C, spec 18 slices 18A, 18B, and
18C, spec 19A, 19B, 19C, and 19D, GUI
specs 23A, 23B, 24A, and 24B slices 1–6, spec 25 slices 25A1, 25A2, 25A3, 25B1, 25B2, and 25C, and spec 26
slice 26A. Spec 16 slices 1–3
are the KMC cycle engine, pre-run, main run loop, aborts, live statistics, and the direct solver-side KMC resume
contract. Spec 17 slice 17A is the MMC cycle engine: selection, two-site path/rule/energy, Metropolis acceptance,
the shared exchange commit, and counters. Spec 17 slice 17B adds the MMC run loop, break check, energy samples,
statistics, progress, and in-memory state snapshot. Spec 17 slice 17C adds the solver-side MMC resume payload,
`load_mmc`/`adapt_mmc`, context/engine restore, completed/equilibrium/aborted outcomes, and deterministic
continuation from the restored state. Spec 18 slice 18A adds the neutral `.mcs` document, canonical
MessagePack reader/writer and validation, atomic file writer, and the solver-side `FileStateSink`/
`MmcFileStateSink`; 18B adds the solver-side `FileStateSource`/`ResumeAdapter`, `run.mcs` precedence, the
`KmcResumeState` construction and real continuation/completion evidence, the S-1 `prerunGoal <= totalGoal` reader
check, and the histogram keying/empty-statistics rules. Spec 19A is implemented: the single-job `mocassin-sim`
KMC run path, 1000-job sharded output with job-prefixed files, prefix-capable state sink/source, `--no-state`,
`--seed`, `--validate-only`, `--dry-run`, signals, sharded logs, atomic `solver.json`, and exit codes
0/10/11/12/13/14/15/16/18. Spec 18 slice 18C adds the solver-side derived transport statistics, shared
KMC/MMC statistics dump, per-phase ~1 % progress cadence, final summary line, and `sim.*` JSON Lines events on
`--log-format json`. Spec 19B is implemented: `mocassin-sim batch` (selector validation/normalization, one
`--job` child process per job in a bounded pool, `--io-root`, `--parallel`, continue-on-error/fail-fast,
exit-code aggregation including 5/15/18, signals, human progress, and the `--json` JSONL events plus final
summary with the documented force-exit/hard-crash exemption) and the thin `tools/hpc/` SLURM/PBS/MPI wrappers.
Spec 19C is implemented: the unified v1 extension ABI/header/types and six hooks, Rust `Extension`
trait/host/session/runner, native loader/path policy/panic containment, KMC hook integration with exit 17 and
error-state saving, CLI path/`builtin:<name>` selector and name-keyed config map with `--no-extensions` pure run,
built-in registry seam (empty in 19C; 19D adds `mmcfe`), sample/reference cdylib fixtures, and header parity tests.
Spec 19D is implemented: the single-job MMC run/resume path (prefixed `load_mmc`, MMC state writer,
`MmcCompletionRule`, MMC host/hooks, entry/initialize ordering, statistics dump/events/signals/batch/HPC
integration) and the built-in `mmcfe` extension (`builtin:mmcfe`) with the `<p>-mmcfe.db` log database. Spec 20
is implemented: the safe `.mcs` reader, `ResultPackage`/`.msr` read and collection contracts, all 14 evaluation
queries/MMCFE/coordination, `collect`/`evaluate` CLI with `collect-v1`/`evaluation-v1`, the additive optional
`.msl` `fractional` member, and `package-v1` real-writer/real-solver fixtures. The spec 22 Python reader and
spec 29 fuzzing remain unimplemented; spec 22 consumes the shared `formula-vectors-v1.json` fixture unchanged. Spec 24B slices
1–6 are the state-change and state-change-group editors, the transition-chain builder with the derived automatic
inverse and the read-only per-position matrix control, the KMC-transition editor with the ordered reference path,
resolved stability coding, 2D projection, and synchronous path gate, the MMC-transition editor with the same-site
explanation and exchange-matrix preview, the transition summary plus real-compiler rule preview, and the final
acceptance tutorial and release checks. Spec 24B is complete. Spec 25 slice 25A1 is the stable/unstable energy
environments, filters, radial shell, and advisory cost-panel foundation; 25A2 is the cluster editor, cluster
geometry/mini preview, permutation preview, and the shared advisory/compiled cost preview; 25A3 is the site-energy
form, shared editable matrix, paging/filters, row/column zero, TSV paste, full-snapshot CSV, invalid-card gate and
repair, Problems navigation, usage, and inspector. 25A1/25A2/25A3 also include the energy-editor corrections:
same-site filters are valid, `ENM002` is retired, duplicate/ring checks compare raw geometry while periodic images
remain distinct, cluster offsets are direct fractional entries with inferred sites, and the add form clears the
stale table selection. Spec 25A is complete. 25B1 is implemented: the read-only default-building-block
master-detail document and the editable occupation-exchange master-detail document, the `AllLattice` descriptor
set and `Lattice` explorer root, raw-id filtered pickers, derived charge delta/usage, `LAT001`–`LAT005`/`LAT011`
evidence, advisories, undo/redo, and read-only gates. 25B2 is implemented: the priority-ordered dopings editor
with reorder, sequence, job-template usage, blocked delete, the below-editor sequence/preview panel over the shared
`ILatticePreviewService`/compiler, model-hash staleness, `JobCountPreview`, and the ceria doping acceptance; 25B
is complete. 25C is implemented: the `model.simulations` master-detail document with the uncommitted KMC/MMC add
form, immutable kind, common/KMC/MMC settings and expressions, defaults, execution flags, instruction, usage edges,
blocked deletion, inspector, read-only/undo/redo, the app-local dependency hasher, additive `AddJobTemplate`, the
kind-filtered transition assignment with conditional search and loaded-invalid repair, the shared-service preview
with job-count/runtime/memory projections and the create-job-template shortcut, `SIM039` Problems navigation, and
ceria acceptance; spec 25 is complete. Spec 26 slice 26A is implemented: the `parameterization.workspace`
master-detail document with explicit compile/signature status, template lifecycle and recovery, hosted site-energy
matrix (removing the standalone site-energy document/picker host), stable/unstable pair, group, and kinetic-rule
frequency editors, completeness/quality panel, rebase dialog with per-item nearest selection, JSON `.mocprj`
fragment exchange, document-size preflight/save cap, and the additive Core final-candidate batch delete. Job
templates and build UI are implemented in 26B and 26C. The 24B read-only matrix shares the
`MatrixViewModel`/`MatrixControl` with the workspace site-energy section. Spec 27 is implemented: the reusable
`model.viewer` document (including job-lattice occupancy, resizable settings/legend, configurable PNG export) and
embedded previews replace the old 2D previews; `Mocassin.Rendering` provides the model-free scene/camera/CPU-picker
contracts, deterministic software 2D projection fallback, and native Vulkan backend for Windows/Linux
(`Silk.NET.Vulkan` offscreen compositing with instanced draws and cached static meshes); MSAA/FXAA/SSAO flags are
compatibility-only/deferred; macOS uses the normal software 2D mode and Metal remains deferred behind
backend-neutral seams; hardware GPU validation is deferred/unverified per ADR 0023 and `platform-checklist.md`.
Spec 18 is complete through 18C; spec 19A, 19B, 19C, and 19D are implemented; spec 20 (results API/collection/
evaluation) is implemented; analysis and Python specifications 21–22 and 28–31 remain specified but not implemented
(remote deploy remains deferred).

The superseded combined steps 23 and 24 were split into the dependency-ordered A/B pairs shown above; no separate
specification page exists for the combined step.

## Dependency order

```text
00 ─► 01 ─► 02 ─► 03 ─► 04 ─► 05 ─► 06 ─► 07 ─► 08 ─► 09 ─► 10 ─► 11 ─► 12
                                                        │
                                                        └─► 13 ─► 14 ─► 15 ─► 16 ─► 17 ─► 18 ─► 19
                                                                                          │
                    22 ◄─ 21 ◄─ 20 ◄───────────────────────────────────────────────────────┘

23A ─► 23B ─► 24A ─► 24B ─► 25 ─► 26 ─► 27 ─► 28
                         │      │
                         └──────┴─► 29 ─► 30 ─► 31

23A can start after 01, 03–07, and 12; later GUI specifications consume 08–11 and 20 as they land.
24B also consumes 02, 04, 05, 06, and 08 read-only. 26 consumes 09–12. 27 consumes 03–05. 28 consumes 19–21.
29 consumes the solver and results track (16–22). 30 consumes 19, 21, 22, and 28. 31 consumes 22, 29, and 30.
```

## How a specification is refined

A specification is the starting contract, not a frozen implementation script. During design review the builder
resolves ambiguities in the page, narrows or extends acceptance criteria with the owner, and records any change
that affects a public contract or an irreversible convention in an ADR before implementation starts. A change
discovered during implementation updates the affected specification in the same change and, when it alters a
format, signature, or published behaviour, is treated as a contract change rather than a silent deviation.
