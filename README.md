# MOCASSIN

A modern, cross-platform reimplementation of **MOCASSIN** (*Monte Carlo for Solid State Ionics*), the
Markov-chain Monte Carlo suite for defect thermodynamics and transport in crystalline solids originally developed
by Sebastian Eisele and Steffen Neitzel-Grieshammer at Forschungszentrum Jülich / RWTH Aachen.

The reimplementation preserves the scientific model — particles, crystal structures, transitions, energy
environments, lattices and dopings, MMC/KMC simulations, compiled packages, and result evaluation — while replacing
the Windows-only WPF/DirectX application and hand-written C solver with .NET 11, Avalonia, and Rust. It is a clean
break: new versioned formats, no compatibility with the original `.mocprj`, `.msl`, or `.mcs` files, and
statistical rather than bit-exact parity.

> **Status.** Steps 00–15, spec 16 slices 1–3 (KMC cycle, run loop, and direct resume), spec 17 slices 17A, 17B,
> and 17C (MMC cycle, run/instrumentation, and solver-side MMC resume), spec 18 slices 18A, 18B, and 18C (the
> neutral `.mcs` document, reader/writer, validation, atomic writer, solver file sinks, `FileStateSource`/
> `ResumeAdapter`, KMC file resume, derived transport statistics/output, and the shared statistics dump), spec 19A
> (the single-job `mocassin-sim` KMC run path, 1000-job sharded output, prefix-capable state adapters, signals,
> logs, and `solver.json`) and 19B (the `mocassin-sim batch` supervisor and thin `tools/hpc/` SLURM/PBS/MPI
> wrappers), spec 19C (extension ABI v1/loader/host seam, KMC hooks, CLI selector/config contract, exit 17/
> error-state behavior, and sample/reference fixtures), spec 19D (single-job MMC run/resume, MMC host/hooks,
> built-in `mmcfe`, and `<p>-mmcfe.db`), GUI specifications 23A, 23B, 24A, and 24B, spec 25 slices
> 25A1, 25A2, 25A3, 25B1, 25B2, and 25C, and spec 26 slices 26A, 26B, and 26C are implemented, including the
> energy filter/cluster corrections, the complete 25A energy editor, the default-building-block/occupation-exchange
> lattice editors, the dopings editor with its shared-service preview, the simulation editor with transition
> assignment and the shared-service preview, the parameterization workspace with template lifecycle, hosted
> site-energy/pair/group/frequency editors, completeness/quality, rebase, and JSON project-fragment exchange, the
> job-template tree/detail editor with shared preview/recovery, and the Build workspace with build templates,
> shared preflight, in-memory package build, six-stage progress/log/result/job table, local deploy and SLURM/PBS
> helpers, build history, Problems build diagnostics, and F5/Shift+F5/Ctrl+Shift+B commands. Spec 25 is complete;
> spec 26 slices 26A, 26B, and 26C are implemented. Spec 17C, 18B, 18C, 19A, 19B, 19C, and 19D are implemented
> (17C is library-only; 19D wires the CLI MMC run/resume path and the built-in MMCFE extension). Remote SSH/SFTP
> deploy, the Python API/analysis (specs 21–22), run monitoring/MMCFE UI/lattice recycle (spec 28), and
> packaging/release (spec 31) are not implemented; do not assume a documented workflow is runnable until its step
> is complete.

## Current state

| Area | State |
| --- | --- |
| Repository, toolchain, and CI (00); domain kernel and `.mocprj` (01); symmetry and geometry (02) | Implemented |
| Particle, structure, transition, energy, lattice, and simulation models (03–06) | Implemented |
| Validation, diagnostics, and model statistics (07) | Implemented |
| Compilation, parameterization, job templates and supercells, `.msl` package, and `mocassin` CLI (08–12) | Implemented |
| Rust solver foundation and package reader (13); simulation context (14); energy engine (15) | Implemented |
| KMC engine (16), MMC cycle/run/resume (17A/17B/17C), tracking and state writer (18), solver CLI and HPC (19) | KMC and MMC implemented; 17C MMC resume and continuation implemented; 18A `.mcs` document/reader/writer/file sinks, 18B `FileStateSource`/resume adapter, and 18C derived statistics/output implemented; 19A single-job `mocassin-sim` KMC run path and 19B `mocassin-sim batch` plus `tools/hpc/` wrappers implemented; 19C extension ABI v1/loader/KMC hooks/CLI extension flags and sample fixtures implemented; 19D CLI MMC run/resume, MMC host/hooks, built-in `mmcfe`, and `<p>-mmcfe.db` implemented |
| Results API (20) | Implemented: safe `.mcs` reader, `.msr` collection/binding, `ResultPackage`/`JobContext`, all 14 evaluation queries, MMCFE/coordination, `collect`/`evaluate` CLI with `collect-v1`/`evaluation-v1`, additive `.msl` `fractional`, and `package-v1` real-writer/real-solver fixtures |
| Analysis and Python API (21–22) | Not started |
| Avalonia shell and project lifecycle (23A); editing, diagnostics, and recovery (23B) | Implemented |
| Model editors: framework, particles, structure, sites, and dummies (24A) | Implemented |
| Transition editors (24B) | Implemented: state changes, groups, chain builder, KMC/MMC editors, summary and real-compiler preview |
| Energy editors (25A1/25A2/25A3) | Implemented: environments, filters, clusters, site-energy matrix/CSV, invalid-card repair, navigation/usage/inspector; 25A complete |
| Lattice editors (25B1/25B2) | Implemented: default building block (read-only), occupation exchanges (raw-id pickers, charge delta, usage, `LAT001`–`LAT005`/`LAT011`, undo/redo, read-only), dopings (priority/reorder, sequence, job-template usage, blocked delete), and the doping preview (shared compiler/generator, model-hash staleness, `JobCountPreview`, ceria acceptance); 25B complete |
| Simulation editor (25C) | Implemented: `model.simulations` master-detail, uncommitted KMC/MMC add form, immutable kind, common/KMC/MMC settings with expressions and canonicalization, execution flags, instruction, usage edges, blocked job-template deletion, transition assignment with conditional search/repair, shared-service preview with job counts/runtime/memory and create-job-template shortcut, `SIM039` navigation, undo/redo/read-only; 25C complete |
| Parameterization workspace (26A) | Implemented: `parameterization.workspace` master-detail document, explicit compile/signature status, template lifecycle and recovery, hosted site-energy matrix, stable/unstable pair, group, and kinetic-rule frequency editors, completeness/quality panel, rebase dialog, JSON `.mocprj` fragment exchange, document-size preflight/save cap, and additive Core batch removal; 26A complete |
| Job template editor (26B) | Implemented: `model.jobTemplates` virtualized tree and detail forms, settings/inheritance/overrides, lattice/doping/optimizer/seed authoring, shared config and job-expansion previews, Problems/navigation/usage, atomic recovery and batch removal, create-from-simulation navigation, and the enabled Build this template shortcut |
| Build/deploy UI (26C) | Implemented: `build.workspace` build-template master-detail, shared preflight and in-memory build execution, six-stage progress/log/result/job table, local deploy with shell-safe SLURM/PBS helpers and jobs root, app-local build history, Problems build source, notifications, F5/Shift+F5/Ctrl+Shift+B commands with reload on Ctrl+R; remote deploy deferred |
| 3D viewer (27) | Implemented: reusable full `model.viewer` document (job-lattice occupancy selector, resizable settings/legend panel, configurable PNG export) + embedded previews in Sites/KMC/cluster/stable-unstable/Doping; cell/atoms/transitions/pairs/clusters/energy overlays, camera/picking/selection sync, styles/settings, PNG and JSON export, accessibility, CPU software 2D fallback; native Vulkan backend for Windows/Linux (`Silk.NET.Vulkan` offscreen, instanced draws) and deferred/unverified hardware validation; MSAA/FXAA/SSAO flags are compatibility-only/deferred (capabilities report unsupported); macOS normal software mode and deferred Metal; result-lattice loading, job-template/simulation 3D previews, trajectory/video, and 3D editing deferred |
| Run monitoring (28) | Not started: run queue/monitoring, analysis dashboard, MMCFE GUI workflow, and lattice-recycle tool are deferred; the corresponding parity entries are marked `N` |
| Parity and performance (29), documentation (30), packaging and release (31) | Not started |

The engineering sequence, design, and acceptance criteria are in
[`dev/docs/specifications/README.md`](dev/docs/specifications/README.md). That directory is always-code: a
specification change is never a docs-only change.

## Target stack

| Component | Technology |
| --- | --- |
| Model building system | C# / .NET 11, platform-portable class libraries and CLI |
| Desktop GUI | C# / Avalonia UI, MVVM, cross-platform (Windows, Linux, macOS) |
| Solver | Rust, native cross-platform binaries |
| Shared contracts | Versioned JSON project files, immutable SQLite packages, SQLite results stores, MessagePack state files |
| Python analysis | `mocassin-analysis` read-only `.mcs`/`.msr` reader with basic NumPy evaluations, pytest |
| Documentation | Zensical narrative site, DocFX (.NET API), rustdoc (Rust API), mkdocstrings (Python API) |

## Quick start

The repository is developed and validated inside the dedicated image
[`dev/mocassin.containerfile`](dev/mocassin.containerfile). The same tools can be installed directly on a
workstation; OpenCode is not required.

| Tool | Required version | Used for |
| --- | --- | --- |
| .NET SDK | `11.0.100` (pinned in `global.json`) | Libraries, CLI, Avalonia app, tests |
| Rust stable | `1.99.1` with `rustfmt` and `clippy` | Solver workspace |
| Python | `3.11`–`3.13` | Python package, docs, contract tooling |
| Zensical | `0.1.1` (pinned in `tools/docs/requirements.txt`) | Narrative documentation |
| DocFX | `2.81.0` (pinned in `.config/dotnet-tools.json`) | .NET API documentation |
| `cargo-deny` | `0.20.2` (configuration in `deny.toml`) | Rust licence and advisory checks |

Build the development image only if you do not already have the tools:

```sh
# In a checkout of https://github.com/seb-eis/opencode-container:
make base

# In this repository:
podman build -f dev/mocassin.containerfile -t opencode:mocassin .
```

Then restore, build, and test:

```sh
dotnet restore Mocassin.slnx
dotnet build Mocassin.slnx -c Release
dotnet test Mocassin.slnx -c Release
```

Run `./tools/verify.sh all --require` for the full local gate. The underlying commands are in
[Build and test](#build-and-test).

## Repository layout

```text
docs/                 Published Zensical site: user guide, reference, physics, tutorials, and API
dev/docs/             Internal engineering docs: specifications, process, ADRs, development guides, learnings
dev/mocassin.containerfile
                      Reproducible development image
src/dotnet/           .NET solution: core model, symmetry, compilation, contracts, packages, results, CLI, app
src/rust/             Rust workspace: solver, package reader, RNG, state, extension, CLI
src/python/           `mocassin-analysis`: read-only .mcs/.msr reader with basic evaluations
samples/              Small example projects and reference inputs
tests/                Cross-language integration and statistical validation assets
contracts/            Machine-readable package/results/state contract manifest and generated checks
tools/                Contract generation, local gates, documentation build, API config, HPC helpers
zensical.toml         Zensical site configuration
```

## Documentation

`docs/` is the published Zensical site and stays self-contained. Internal engineering documentation is in
`dev/docs/` and is not part of the site.

| Area | Start here |
| --- | --- |
| User guide — model building, build, run, and analysis (published) | [`docs/user-guide/index.md`](docs/user-guide/index.md) |
| Reference — CLI, formats, diagnostics, and repository layout (published) | [`docs/reference/index.md`](docs/reference/index.md) |
| API — generated .NET, Rust, and Python reference (published) | [`docs/api/index.md`](docs/api/index.md) |
| Specifications — the engineering plan and acceptance criteria (internal) | [`dev/docs/specifications/README.md`](dev/docs/specifications/README.md) |
| Development — architecture, code structure, and testing (internal) | [`dev/docs/development/index.md`](dev/docs/development/index.md) |
| Process — branches, reviews, gates, and records (internal) | [`dev/docs/process/README.md`](dev/docs/process/README.md) |
| ADRs — architecture decision records (internal) | [`dev/docs/adr/README.md`](dev/docs/adr/README.md) |

Contributor expectations are in [`CONTRIBUTING.md`](CONTRIBUTING.md); agent entry rules are in
[`AGENTS.md`](AGENTS.md).

## Build and test

Run commands from the repository root.

```sh
# .NET
dotnet restore Mocassin.slnx
dotnet build Mocassin.slnx -c Release
dotnet test Mocassin.slnx -c Release
dotnet format Mocassin.slnx --verify-no-changes

# Rust
cargo fmt --manifest-path src/rust/Cargo.toml --all --check
cargo clippy --manifest-path src/rust/Cargo.toml --workspace --all-targets -- -D warnings
cargo test --manifest-path src/rust/Cargo.toml --workspace
cargo build --manifest-path src/rust/Cargo.toml --workspace --release

# Python package and tests
python -m pytest src/python/tests
python -m build src/python

# Contracts, policy, API compatibility, and docs
python tools/contracts/generate.py --check
python tools/check_license_headers.py
python tools/check_no_secrets.py
./tools/check-api-compat.sh
zensical build --strict
./tools/docs/build-docs.sh      # bash
./tools/docs/build-docs.ps1     # PowerShell
dotnet tool restore
dotnet docfx tools/docfx/docfx.json -o artifacts/docfx
cargo doc --manifest-path src/rust/Cargo.toml --workspace --no-deps
```

Local documentation preview:

```sh
./tools/docs/serve.sh
# or
./tools/docs/serve.ps1
```

End-to-end commands that depend on a later step are marked in the specification and user guide; do not treat
them as available until the step is implemented.

## Lineage, licence, and citation

This project is an independent reimplementation of [`seb-eis/mocassin`](https://github.com/seb-eis/mocassin). New
code and documentation are licensed under the **MIT License**; the original project remains under
GPL-3.0-or-later and is attributed in [`NOTICE.md`](NOTICE.md). See [`LICENSE`](LICENSE).

If you use MOCASSIN in scientific work, the original authors request that you cite:

> S. Eisele and S. Neitzel-Grieshammer, *J. Comput. Chem.* **2021**, 42, 737–748.
> <https://doi.org/10.1002/jcc.26418>

The reimplementation targets the model concepts and numerical behaviour of the original, not its source code.
