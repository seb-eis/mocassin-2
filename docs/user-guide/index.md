# User Guide

The user guide covers the complete workflow, from project creation to analysis.

## Workflow

1. **Create or open a project.** A project is versioned UTF-8 JSON (`.mocprj`) containing the model,
   parameterizations, job templates, and build templates.
2. **Define the model.** Particles, crystal structure, transitions, energy environments, lattice/doping
   definitions, and simulation definitions.
3. **Validate.** Fix errors and review warnings before compiling.
4. **Parameterize.** Enter energies and attempt frequencies against a stable model signature.
5. **Build.** Compile the model, expand jobs, generate supercells, and write an immutable `.msl` package.
6. **Run.** Execute `mocassin-sim` jobs locally or on an HPC scheduler (the GUI run queue/monitoring is deferred
   to spec 28).
7. **Collect.** Read job folders and write a separate `.msr` results store.
8. **Analyse.** Evaluate particle statistics, transport, tracking, and energy data with the CLI (the GUI analysis
   dashboard and MMCFE UI are deferred to spec 28; the Python API/analysis specs 21–22 are not implemented).

## Workspace and projects

- [Workspace, tabs, and commands](workspace.md)
- [Projects and lifecycle](projects.md)
- [Settings and appearance](settings.md)

## Model sections

- [Particles and particle sets](particles.md)
- [Crystal structure](structure.md)
- [Transitions](transitions.md)
  - [Transition chains](transition-chains.md)
  - [KMC transitions](transition-kmc.md)
  - [MMC transitions](transition-mmc.md)
  - [Summary and compiler preview](transition-preview.md)
- [Energy model](energy.md)
- [Parameterization](parameterization.md)
- [Lattice and doping](lattice.md)
- [Simulations](simulations.md)
- [Job templates and supercells](job-templates.md)
- [Building a simulation package](building.md)
- [3D viewer and visualization](viewer.md)
- Project lifecycle and model editors
- Validation and diagnostics
- Building and running simulations
- [Results, collection, and evaluation](results.md) (CLI; the Python API/analysis specs 21–22 are not implemented,
  and the GUI run monitor, analysis dashboard, MMCFE UI, and lattice-recycle tool are deferred to spec 28)

See the [tutorials](../tutorials/index.md) for executable workflows and the [reference](../reference/index.md)
for field, diagnostic, and format details.
