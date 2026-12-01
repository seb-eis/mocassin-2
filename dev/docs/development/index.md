# Development

Developer documentation for the reimplementation. The normative plan is in
[Specifications](../specifications/README.md); workflow, craft guidance, and security rules are in
[Process](../process/README.md).

## Architecture

The repository separates concerns into three languages and one set of contracts:

```mermaid
flowchart LR
  Symmetry --> Core
  Compilation --> Symmetry
  Contracts --> Compilation
  Packages --> Contracts
  Results --> Contracts
  Cli --> Packages
  Cli --> Results
  App[App + ViewModels + Views] --> Contracts
  App --> Packages
  App --> Results
  App --> Rendering
```

Arrows point from a project to the project it depends on.

- .NET owns the model builder, compilation, package writer, results API, CLI, and Avalonia application.
- Rust owns the solver, `.msl` reader, RNG, state writer, and solver CLI.
- Python owns the read-only analysis package.
- `contracts/manifest.json` is the machine-readable source for shared fields, types, and versions.

The full component specification is in [Architecture](../specifications/architecture.md); the repository layout
is summarized in [Reference → Repository and file layout](../../../docs/reference/file-layout.md).

## Guides

- [Architecture](architecture.md) — immutable domain kernel, dependency direction, project store/edit split.
- [UI architecture](ui-architecture.md) — App/Views/ViewModels split, composition root, I/O boundary, documents,
  navigation, sessions, settings, and the headless test harness.
- [UI interaction contract](ui-interaction-contract.md) — proportional panel layout, overlay focus and modality,
  and the `Enter`/`Escape` mapping for the shell, dialogs, and editors.
- [UI visual contract](ui-visual-contract.md) — token palette, typography, card chrome, interaction states,
  console tabs, and the contrast/focus floor for both themes.
- [Code structure](code-structure.md) — folder ownership, file naming, limits, and the structure test.
- [Design decisions](design-decisions.md) — stable IDs, explicit units, canonical hashing, locking, and schema
  ownership.
- [Compilation pipeline](compilation-pipeline.md) — symmetry, transitions, energy, lattice/simulation input, and
  how the package writer consumes it.
- [Solver architecture](solver-architecture.md) — Rust crates, bounded `.msl` reader, runtime model, RNG streams,
  and the `mocassin-sim` foundation.
- [Testing and parity](testing-and-parity.md) — testing trophy, doubles policy, fixtures, tiers, and references
  to the full quality strategy and parity matrix.
- [Platform checklist](platform-checklist.md) — automated Windows/macOS headless gates and the manual real-window
  checklist.

## Process and craft

Workflow, change paths, gates, review records, security, and craft guidance live under
[dev/docs/process/](../process/README.md). Start with [Process](../process/README.md), then follow the page that
matches the work: [workflow](../process/workflow.md), [reviews](../process/reviews.md), [gates](../process/gates.md),
[security](../process/security.md), and [records](../process/records.md). The craft pages are listed there.
