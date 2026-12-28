# AGENTS.md

Guidance for AI coding agents and human contributors working in **MOCASSIN**.

This file is the entry point, not the full manual. The normative rules live in
[`dev/docs/process/`](dev/docs/process/README.md). If a sentence here conflicts with a process page, the process
page wins and this summary is corrected in the same change.

Published documentation lives under `docs/`. Internal engineering, process, and design documentation lives under
`dev/docs/`; the two trees follow different math conventions.

## 1. What this project is

MOCASSIN (*Monte Carlo for Solid State Ionics*) is a fixed-lattice Markov-chain Monte Carlo suite for defect
thermodynamics and transport in crystalline solids. It models particles, crystal structures, transitions, energy
environments, lattices and dopings, MMC/KMC simulations, compiled simulation packages, and result evaluation for
the desktop GUI, CLI, and Python analysis.

This repository is a clean-break reimplementation of the original 2018–2021 Windows/.NET Framework/C application.
It preserves the scientific model and its statistical behaviour, not the legacy file formats, unmanaged memory
layouts, or WPF interface. New formats are versioned and are not compatible with the original `.mocprj`, `.msl`,
or `.mcs` files.

- **Stack:** .NET 11/C# for the domain, model building, CLI, and Avalonia GUI; Rust for the solver; Python for the
  read-only `mocassin-analysis` package.
- **Licence:** MIT for the new code and documentation. The original remains GPL-3.0-or-later and is attributed in
  [`NOTICE.md`](NOTICE.md).
- **Parity:** statistical, not bit-exact trajectories; deterministic seeds; the same physics on Windows, Linux,
  and macOS.
- **Hard constraints:** the Rust solver consumes only the compiled `.msl` package and never reads project JSON;
  .NET never runs solver code in-process for production; scientific behaviour is never silently corrected. The
  ADRs in [`dev/docs/adr/`](dev/docs/adr/) are authoritative.
- **Current state:** steps 00–15, spec 16 slices 1–3 (the KMC cycle engine, pre-run, main run loop, aborts, live
  statistics, and direct KMC resume), spec 17 slices 17A, 17B, and 17C (the MMC cycle/run/instrumentation and
  solver-side MMC resume), spec 18
  slices 18A, 18B, and 18C (the neutral `.mcs` document, reader/writer, validation, atomic writer, solver file
  sinks, `FileStateSource`/`ResumeAdapter`, KMC file resume, derived transport statistics/output, and the shared
  statistics dump), spec 19A (the single-job `mocassin-sim` KMC run path,
  1000-job sharded output, prefix-capable state adapters, signals, logs, and `solver.json`), spec 19B
  (`mocassin-sim batch` selector/bounded child-process supervisor/exit policies/signals/`--json` and the thin
  `tools/hpc/` SLURM/PBS/MPI wrappers), spec 19C (the extension ABI v1/header/types, six hooks, Rust loader/host/
  session/runner, native path policy and panic containment, KMC hook integration with exit 17/error-state saving,
  CLI selector/config contract, and sample/reference fixtures), spec 19D (the single-job MMC run/resume path,
  the MMC extension host/hooks, the built-in `mmcfe` extension, and the prefixed `<p>-mmcfe.db` log database), GUI
  specs 23A, 23B, 24A, and 24B slices 1–6, spec 25 slices 25A1, 25A2, 25A3, 25B1, 25B2, and 25C, and spec 26
  slices 26A, 26B, and 26C are implemented: the model,
  compilation, package, and CLI; the Rust solver foundation, simulation context, energy engine, KMC run loop, and solver-side
  resume contract; the MMC cycle/selection/two-site exchange/acceptance/counter engine and the MMC run loop,
  break check, energy samples, statistics, progress, and in-memory state snapshot; the neutral `.mcs` state
  document, canonical MessagePack reader/writer, semantic validation, atomic file writer, the KMC/MMC file
  sinks, and the solver-side `.mcs` resume source/adapter with the real KMC and MMC continuation evidence; the Avalonia shell, project
  lifecycle, editing, diagnostics, and recovery; the shared editor framework, particles, structure, sites, and
  dummies; the 24B state-change, state-change-group, transition-chain, KMC-transition, and MMC-transition editors,
  including the derived automatic inverse, the read-only per-position matrix control, the ordered reference-path
  editor with resolved stability coding and the synchronous path gate, the same-site exchange explanation, and the
  summary plus real-compiler transition-rule preview; the 25A1 stable/unstable energy environments,
  filters, radial shell, and advisory cost panel; the 25A2 cluster editor, cluster geometry/mini preview,
  permutation preview, and the shared advisory/compiled cost preview; and the 25A3 site-energy form with the
  shared editable matrix, paging/filters, row/column zero, TSV paste, full-snapshot CSV, invalid-card repair,
  Problems cell focus, usage, and inspector; the 25B1 read-only default building block plus the editable
  occupation exchanges with filtered raw-id pickers, charge delta, usage, inline lattice diagnostics, and
  undo/redo; and the 25B2 priority-ordered dopings editor with reorder, sequence, job-template usage, blocked
  delete, and the full-width doping preview over the shared lattice preview service and compiler, including
  model-hash staleness and `JobCountPreview`; and the 25C simulation editor with the `model.simulations`
  master-detail document, uncommitted KMC/MMC add form, immutable kind, common/KMC/MMC settings with expressions
  and canonicalization, execution flags, instruction, usage edges, blocked job-template deletion, inspector,
  read-only/undo/redo, app-local dependency hasher, additive `AddJobTemplate`, kind-filtered transition assignment
  with search/repair, the shared-service preview with job-count/runtime/memory projections and create-job-template
  shortcut, `SIM039` navigation, and ceria acceptance; and the spec-26 slice 26A `parameterization.workspace`
  master-detail document with explicit compile/signature status, template lifecycle and recovery, hosted
  site-energy matrix, stable/unstable pair, group, and kinetic-rule frequency editors, completeness/quality panel,
  rebase dialog, JSON `.mocprj` fragment exchange, document-size preflight/save cap, and additive Core
  final-candidate batch removal. Spec 19C extensions and spec 19D MMCFE/CLI MMC run/resume are implemented. Spec 26B
  adds the `model.jobTemplates` tree/detail editor, settings inheritance and overrides,
  lattice/doping/optimizer/seed authoring, shared config and job-expansion previews, atomic recovery and
  batch removal, usage/navigation/Problems, and the 25C create-job-template navigation. Spec 26C adds the
  `build.workspace` build-template/workspace UI, shared preflight and in-memory build execution, six-stage
  progress/log/result/job table, the additive Results package job reader, local deploy and shell-safe SLURM/PBS
  helpers, the app-local settings build/history block, Problems build source, completion notifications,
  F5/Shift+F5/Ctrl+Shift+B commands with reload on Ctrl+R, the real Build this template shortcut, and the build
  glyph. Spec 25 is complete (25A, 25B, and 25C). Spec 26A, 26B, and 26C are implemented. Spec 17C, 18B, 18C,
  19A, 19B, 19C, and 19D are implemented.
  Spec 24B slices 1–6 are complete. The spec-20 results API and `collect`/`evaluate` CLI are implemented (see
  `dev/docs/specifications/spec-20-state-reader-and-evaluation-api.md`). The 25A energy surfaces also include the filter/cluster corrections: same-site
  filters are valid, `ENM002` is retired, duplicate/ring checks use raw geometry while periodic images stay
  distinct, cluster offsets are direct fractional entries with inferred sites, and Add clears the stale table
  selection. Spec 20 is implemented: the safe `.mcs` reader, `ResultPackage`/`JobContext` and `.msr` collection/
  binding, all 14 evaluation queries including MMCFE/coordination, `collect`/`evaluate` CLI with
  `collect-v1`/`evaluation-v1`, the additive optional `.msl` `fractional` member, and the real-writer/
  real-solver `package-v1` fixtures. Spec 27 is implemented: a reusable full `model.viewer` document (job-lattice
  occupancy selector, resizable settings/legend panel, configurable PNG export) plus embedded previews in Sites,
  KMC transition, cluster, stable/unstable energy, and Doping; model-free `Mocassin.Rendering` with
  scene/camera/CPU picking, software 2D projection fallback, native Vulkan backend for Windows/Linux using
  `Silk.NET.Vulkan` offscreen targets and instanced draws, PNG/scene-summary export, accessibility,
  styles/settings, and per-window session/lease device sharing with one context-loss recreation before fallback.
  MSAA/FXAA/SSAO flags are compatibility-only/deferred and capabilities report them unsupported. macOS uses normal
  software 2D mode and Metal remains deferred behind backend-neutral seams; result-lattice loading,
  job-template/simulation 3D previews, trajectory/video, and 3D editing are deferred; hardware GPU
  performance/validation is deferred/unverified per the durable platform-checklist runbook and ADR 0023. Analysis
  and the Python API (specs 21–22), remote deploy, run monitoring (spec 28), and packaging/release (spec 31) are
  not implemented.

**Operating model:** one to three people and one accountable human owner. The owner may also build; the reviewer
must still be a fresh context, and a solo review records its limits. The engineering sequence and acceptance
criteria are in [`dev/docs/specifications/README.md`](dev/docs/specifications/README.md); that directory is
always-code.

## 2. Read this first

Before changing anything, read these in order:

1. [`dev/docs/process/README.md`](dev/docs/process/README.md) — roles, write scopes, and the index.
2. [`dev/docs/process/workflow.md`](dev/docs/process/workflow.md) — branches, sharding for large changes, the
   merge grammar, the docs-only path, the non-docs-only order, tags, and history.
3. The matching task discipline in §2.1.
4. [`dev/docs/process/security.md`](dev/docs/process/security.md) — secrets, prompt injection, shell, and worktrees.
5. The specification for the area in [`dev/docs/specifications/`](dev/docs/specifications/README.md), and the ADRs
   it cites.

Then read the merge message or working review, and the code or design under change. The repository is the
memory, not the chat; a fresh context must be able to continue from the files alone.

### 2.1 Task disciplines

Read the matching discipline before starting the task.

| Situation | Read |
| --- | --- |
| The request, scope, priority, or contract is ambiguous | [`dev/docs/process/discovery.md`](dev/docs/process/discovery.md) |
| Naming a concept, updating `GLOSSARY.md`, or deciding on an ADR | [`dev/docs/process/domain-language.md`](dev/docs/process/domain-language.md) |
| Shaping a module, interface, seam, or structural refactor | [`dev/docs/process/codebase-design.md`](dev/docs/process/codebase-design.md) |
| Implementing a feature or adding a regression test | [`dev/docs/process/tdd.md`](dev/docs/process/tdd.md) |
| Diagnosing a bug or performance regression | [`dev/docs/process/diagnosing-bugs.md`](dev/docs/process/diagnosing-bugs.md) |
| Reviewing a design or a completion commit | [`dev/docs/process/reviews.md`](dev/docs/process/reviews.md) |
| A design question needs a runnable answer | [`dev/docs/process/prototypes.md`](dev/docs/process/prototypes.md) |
| An external fact, version, or source is needed | [`dev/docs/process/research.md`](dev/docs/process/research.md) |

## 3. Roles and write scopes

| Role | Owns | Must not |
| --- | --- | --- |
| **Lead** | Change coordination; routing; scheduling post-merge audits; docs-only edits; executing an approved merge | Design, implementation, review, approval, altering reviewer text, or an unapproved merge |
| **Builder** | Design and implementation and the design note | Review its own work, merge, tag, or push `main` |
| **Reviewer** | The working review document and scheduled post-merge audit findings | Fix a finding, edit another file, merge, tag, push `main`, or delete a branch |
| **Human owner** | Approval of a merge, a release tag, or a history rewrite | — |

The lead coordinates a gated change and spawns each role agent; the user may also talk to the copilot directly.
The copilot is the default primary binding and the direct agent door: it follows this protocol by default, and it
may bypass it only with explicit owner approval, recording a merged bypass in the merge body. It is not a fourth
gate role. The full role and write-scope rules, including the lead's exact documentation allowance, are in
[`dev/docs/process/README.md`](dev/docs/process/README.md).

## 4. Where the rules live

This file points to the rules; it does not restate them.

| Topic | Page |
| --- | --- |
| Branches, sharding, the merge grammar, docs-only, the non-docs-only order, tags, history and rollback, and stop-and-ask | [`dev/docs/process/workflow.md`](dev/docs/process/workflow.md) |
| The working review, post-merge audit, verdicts, and extras | [`dev/docs/process/reviews.md`](dev/docs/process/reviews.md) |
| Local gates, CI, hooks, and the checker boundary | [`dev/docs/process/gates.md`](dev/docs/process/gates.md) |
| Secrets, prompt injection, the shell boundary, worktrees, and high-risk approval | [`dev/docs/process/security.md`](dev/docs/process/security.md) |
| What replaces planning, retention, and the no-pre-seed rule | [`dev/docs/process/records.md`](dev/docs/process/records.md) |

The always-code set is `AGENTS.md`, `GLOSSARY.md`, `SECURITY.md`, `contracts/**`, `.opencode/**`,
`dev/docs/specifications/**`, `dev/docs/process/**`, `dev/docs/adr/**`, and `dev/docs/learnings.md`. A change to
any of these takes the builder path and a completion review, never the docs-only path.

## 5. Build and test

During red/green iteration and intermediate fixes, run only the narrowest affected command (a .NET project with
`--filter`, a Rust crate `--lib` or test binary, one Python file, or `./tools/verify.sh docs --require`). Run
`./tools/verify.sh all --require` exactly once at the final freeze, not after every edit or fix. The rule and the
known-flake list are in [`dev/docs/process/gates.md`](dev/docs/process/gates.md#focused-verification); the underlying
.NET, Rust, Python, and documentation commands are in [`README.md`](README.md#build-and-test) and
[`CONTRIBUTING.md`](CONTRIBUTING.md). Never claim a check you did not run; a skipped gate is not a pass.
