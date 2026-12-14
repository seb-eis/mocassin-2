# Tutorials

Each tutorial is executable against the checked-in samples and is validated in CI.

| Tutorial | Exercises |
| --- | --- |
| Create a blank project | Project lifecycle and validation |
| [Author the ceria model in the GUI](ceria-model.md) | Particles, sets, space group, cell, sites, P1 preview, dummies, summary |
| [Author the ceria KMC migration in the GUI](ceria-kmc.md) | State changes, groups, chain builder, KMC path, summary, compile preview |
| Build and validate the ceria model | Particles, structure, transitions, energy, simulations |
| Parameterize and build a KMC package | Templates, supercells, `.msl` writer |
| Run a KMC job | Solver, sharded job folders, state, `solver.json`; `.msr` collection follows with spec 20 |
| Analyse transport from Python | `.mcs`/`.msr` reader and NumPy evaluations |
| Run a parameter sweep on SLURM | HPC helpers |

The canonical sample directories are `samples/ceria/`, `samples/blank/`, and the additional models provided with
the tutorials.
