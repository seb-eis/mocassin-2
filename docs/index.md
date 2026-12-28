# MOCASSIN Documentation

MOCASSIN (*Monte Carlo for Solid State Ionics*) is a fixed-lattice MMC/KMC suite for defects and transport in
crystalline solids. This site documents the modern, cross-platform reimplementation.

## Getting started

- [Overview](getting-started/index.md) — what MOCASSIN does and how the pieces fit.
- [Installation](getting-started/installation.md) — prerequisites and the development image.
- [Quickstart](getting-started/quickstart.md) — create, validate, and build a first project.
- [Your first project](getting-started/first-project.md) — a guided walkthrough.

## User guide

- [User guide](user-guide/index.md) — the authoring, validation, build, run, and analysis workflow.
- [Workspace, tabs, and commands](user-guide/workspace.md)
- [Projects and lifecycle](user-guide/projects.md)
- [Particles and particle sets](user-guide/particles.md)
- [Crystal structure](user-guide/structure.md)
- [Transitions](user-guide/transitions.md)
- [Energy model](user-guide/energy.md)
- [Parameterization](user-guide/parameterization.md)
- [Lattice and doping](user-guide/lattice.md)
- [Simulations](user-guide/simulations.md)
- [Job templates and supercells](user-guide/job-templates.md)
- [Building a simulation package](user-guide/building.md)

## Reference

- [Reference](reference/index.md) — CLI, formats, diagnostics, and repository layout.
- [Repository and file layout](reference/file-layout.md)
- [Simulation package format](reference/msl-format.md)
- [Result state format (.mcs)](reference/mcs-format.md)
- [Results store format (.msr)](reference/msr-format.md)
- [Project format](reference/project-format.md)
- [Transitions](reference/transitions.md)
- [Energy](reference/energy.md)
- [CLI](reference/cli.md)
- [Diagnostics](reference/diagnostics.md)

## API

- [API](api/index.md) — generated .NET, Rust, and Python reference documentation.
- [.NET API](api/dotnet/index.md)
- [Rust API](api/rust/index.md)
- [Python API](api/python/index.md)

## Physics

- [Physics](physics/index.md) — MMC/KMC, symmetry, energies, transport, and tracking.
- [Symmetry and geometry](physics/symmetry.md)
- [Energy contributions](physics/energies.md)
- [Monte Carlo methods](physics/monte-carlo.md)
- [Kinetic Monte Carlo](physics/kmc.md)
- [Metropolis Monte Carlo](physics/mmc.md)

## Examples

- [Examples](examples/index.md) — sample models and expected results.

## Troubleshooting

- [Troubleshooting](troubleshooting/index.md) — installation, startup, and validation errors.
- [Installation and startup](troubleshooting/installation.md)
- [Validation errors](troubleshooting/errors.md)

## More

- [Tutorials](tutorials/index.md)
- [Performance and HPC](performance/index.md)
- [Migration](migration/index.md)
- [Glossary, notation, and units](glossary/index.md)

## Engineering documentation

Specifications, architecture decision records, workflow rules, and development guides are maintained outside this
site in [`dev/docs/`](https://github.com/seb-eis/mocassin-2/blob/main/dev/docs/README.md).

## Design at a glance

```mermaid
flowchart LR
  P[Project JSON] --> C[Compiled model]
  C --> M[Immutable .msl package]
  M --> S[Rust solver]
  S --> J[Job folder: .mcs + logs]
  J --> R[.msr results store]
  R --> E[.NET and Python evaluation]
```

The editing model, compiled package, solver, and results store are separate contracts. The Rust solver consumes
only the compiled `.msl` package; it never reads project JSON. Results live in a separate `.msr` store so the
package stays immutable.
