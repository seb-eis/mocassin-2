# Architecture

## 1. Architectural principles

1. **The model is data, not a service graph.** A project is an immutable-ish aggregate that can be
   serialized, validated, diffed, and compiled without a UI or database.
2. **Compilation is an explicit pipeline.** User model → validated model → compiled model → simulation
   package. Each stage has typed inputs/outputs, diagnostics, and cacheable content hashes.
3. **One contract, three languages.** .NET writes packages and reads results; Rust reads packages and writes
   state; Python reads state for analysis. No Rust code reads project JSON and no .NET code participates in
   the Monte Carlo loop.
4. **UI is a consumer.** The Avalonia app uses the same public APIs as the CLI. No scientific logic lives in
   view models.
5. **Data-oriented solver.** The Rust solver uses flat arrays, dense integer IDs, and precomputed tables.
   Object graphs are a build-time concern.
6. **Diagnostics over exceptions.** User errors produce structured diagnostics with object paths; exceptions
   are reserved for programmer errors, I/O failures, and contract violations.
7. **Version everything that crosses a process or language boundary.** Project, package, state, and CLI
   output each carry an explicit schema version.
8. **No legacy compatibility debt.** New formats are designed for the new architecture; legacy files are
   not parsed.

## 2. Repository layout

```text
mocassin/
├── README.md
├── LICENSE
├── NOTICE.md
├── Directory.Build.props            # shared .NET settings (nullable, analyzers, deterministic build)
├── Directory.Packages.props         # central NuGet versions
├── global.json                      # pins .NET SDK 10.x
├── Mocassin.slnx                    # root solution over src/dotnet projects
├── zensical.toml                    # Zensical site config (docs_dir = "docs")
├── docs/                            # published site; user-facing documentation only
│   ├── index.md
│   ├── getting-started/
│   ├── user-guide/
│   ├── physics/
│   ├── tutorials/
│   ├── reference/                   # CLI, formats, diagnostics, extension ABI
│   ├── performance/
│   ├── troubleshooting/
│   ├── migration/
│   ├── examples/
│   ├── glossary/
│   ├── javascripts/                 # KaTeX configuration for the published site
│   └── api/                         # landing + placeholders; DocFX/rustdoc/mkdocstrings output
├── dev/
│   ├── mocassin.containerfile       # development image (depends on opencode:base)
│   └── docs/                        # internal engineering documentation; never published
│       ├── README.md
│       ├── specifications/          # normative component and contract specifications
│       ├── process/                 # normative workflow and craft guidance
│       ├── adr/                     # architecture decision records
│       ├── development/             # architecture, code structure, design decisions, testing
│       ├── learnings.md             # durable lessons and where each rule is enforced
│       ├── design/                  # on-demand design notes; not tracked until used
│       ├── research/                # on-demand research notes
│       └── changes/                 # on-demand change records
├── src/
│   ├── dotnet/
│   │   ├── Mocassin.Core/           # domain model, IDs, units, primitive geometry, diagnostics
│   │   ├── Mocassin.Symmetry/       # space groups, cell geometry, encoding, symmetry algorithms
│   │   ├── Mocassin.Compilation/    # P1 extension, environments, rules, compiled model
│   │   ├── Mocassin.Contracts/      # package/state DTOs, schema versions, contract manifest reader
│   │   ├── Mocassin.Packages/       # project persistence, templates, supercells, package encoding, .msl writer
│   │   ├── Mocassin.Results/        # .msl/.msr/.mcs readers, collection, evaluation
│   │   ├── Mocassin.Cli/            # `mocassin` headless CLI
│   │   ├── Mocassin.App/            # Avalonia application shell
│   │   ├── Mocassin.App.ViewModels/
│   │   ├── Mocassin.App.Views/
│   │   ├── Mocassin.Rendering/      # model-free 3D abstraction, software/Vulkan backends + Avalonia host in Views
│   │   └── Mocassin.*.Tests/        # unit/integration/property/golden tests
│   ├── python/
│   │   ├── pyproject.toml           # `mocassin-analysis` package
│   │   ├── mocassin/                # read-only .mcs reader + basic evaluations
│   │   └── tests/                   # pytest
│   └── rust/
│       ├── Cargo.toml               # workspace
│       ├── crates/
│       │   ├── mocassin-types/      # package/state schema types shared with .NET contract
│       │   ├── mocassin-msl/        # SQLite package reader
│       │   ├── mocassin-rng/        # deterministic RNG streams
│       │   ├── mocassin-solver/     # context, energy, KMC, MMC, tracking
│       │   ├── mocassin-state/      # MessagePack .mcs writer/reader
│       │   ├── mocassin-extension/  # extension ABI and MMCFE-compatible hooks
│       │   └── mocassin-cli/        # `mocassin-sim`
│       └── benches/
├── samples/
│   ├── ceria/
│   ├── barium-zirconate/
│   └── vehicle-demo/
├── tests/
│   ├── contracts/                   # cross-language .msl/.msr/.mcs fixtures
│   └── reference/                   # reference observables for statistical parity
├── contracts/
│   ├── manifest.json                # single source for format fields/types/versions
│   └── generated/                   # generated schemas/checks/docs fragments
└── tools/
    ├── contracts/                   # manifest validator/generator
    ├── format/                      # schema generation and validation
    ├── docfx/                       # DocFX configuration for the .NET API
    ├── docs/                        # Zensical/DocFX/rustdoc build and serve scripts
    └── hpc/                         # SLURM/PBS templates and wrappers
```

## 3. .NET project graph

```text
Mocassin.Core
   ▲
Mocassin.Symmetry
   ▲
Mocassin.Compilation
   ▲
Mocassin.Contracts
   ▲             ▲
Mocassin.Packages  Mocassin.Results
   ▲             ▲
   └──── Mocassin.Cli ────┘
             │
             └──► Mocassin.Compilation (read-only compile consumer)
             ▲
Mocassin.App ──► Mocassin.App.Views ──► Mocassin.App.ViewModels
     │                                      │
     │                                      └──► Contracts/Packages/Results
     └──► Mocassin.Rendering (Avalonia-free scene/camera/picking/backends; host in App.Views)
```

Rules:

- `Core` has no dependency on SQLite, Avalonia, or EF Core. Only BCL.
- `Core` must not reference `Symmetry`. Persisted vocabulary (`AxisSetting`, `OriginChoice`) and the
  catalog-derived `CrystalSystem` live in `Core`; the catalog, resolved settings, previews, and
  catalog-dependent validation are `Symmetry` services that accept Core model types.
- `Symmetry` may depend on `Core` and the committed, embedded space-group JSON catalog. It must not require
  a runtime database or a build-time Python/spglib dependency.
- `Compilation` depends on `Core` + `Symmetry`; it has no I/O and no UI.
- `Contracts` depends on `Compilation`; it owns versioned package/state DTOs and schema constants and does not
  depend on `Packages` or `Results`.
- `Packages` depends on `Compilation` + `Contracts`; it owns project serialization, templates, supercells,
  `.msl` writing, and build orchestration. Parameterization follows the same direction: the persisted template
  and value records are in `Core`, the applied `ParameterizationValues` and signature projection are in
  `Contracts`, and the factory, apply, validation, diff, and rebase services are in `Packages`. `Compilation`
  never sees a template or an energy/frequency value. `.msl` structural reading and verification live in
  `Results`, so one reader serves the build CLI, evaluation, and external tools. `Packages` does not reference
  `Results`; post-build verification is composed by the caller.
- `Results` depends on `Core` + `Contracts` (not `Packages`/`Compilation`/`Symmetry`) and owns `.msl`/`.msr`/
  `.mcs` reading, structural package inspection/verification, result collection, and evaluation. Its namespaces
  are `State` (`.mcs` reader), `Store` (`.msr` schema/binding/lock), `Packages` (lightweight header + lazy
  package/results join), `Context` (validated model/geometry/job views), `Collection` (sharded ADR 0019 collector),
  and `Evaluation` (pure per-job evaluation classes, formulas, coordination, MMCFE). `Models` are read-only
  evaluation views over decoded package DTOs; `ResultPackage` caches decoded models by parameterized signature.
- The compiled-model payload carries the per-cluster occupation **expansion map** produced by the
  symmetry/compilation reduction: every raw slot-tuple code resolves to its canonical occupation index and applied energy. The
  solver performs a sorted-array lookup and never re-runs symmetry; `ClusterReduction` remains the only place
  that computes orbits.
- Package-verification diagnostics (`PKG`) are Contracts-owned descriptors. CLI diagnostics (`CLI`) are also
  Contracts-owned so `Packages` composes them into its `DiagnosticCatalog` for the docs-drift check and the
  CLI constructs them without a reverse edge. `Results` constructs its diagnostics from the same descriptors
  and must not reference `Mocassin.Packages` or its catalog.
- `Cli` depends on `Packages` + `Results`; it may launch the Rust solver. It also references
  `Mocassin.Compilation` read-only for `mocassin compile` and the `compiled-inspection-v1` writer. It owns
  command parsing, build sequencing, progress rendering, JSON/report formatting, and exit-code policy only.

- `App` is the composition root and references views, view models, and rendering. Views reference view models;
  view models depend on public library APIs and never reference views or controls.
- `Rendering` is independent of the project model; it consumes render primitives.

### 3.1 Responsibilities

| Project | Owns | Must not own |
| --- | --- | --- |
| `Mocassin.Core` | IDs, units, primitive geometry (`Fractional3`, `Cartesian3`, `Vector4I`), persisted symmetry vocabulary (`AxisSetting`, `OriginChoice`), catalog-derived `CrystalSystem`, model objects (`SpaceGroupRef`, `CellParameters`, `CellSite`, `StructureModel`), parameterization template records (including site energies), project aggregate, diagnostics, validation contracts, undo/redo primitives | File I/O, SQL, UI, solver data, catalog-dependent preview/validation, applied parameterization values |
| `Mocassin.Symmetry` | Space-group catalog, `SpaceGroupSetting`, `SymmetryOperation`, exact operations, cell geometry transforms, unit-cell encoding, orbit/permutation reduction, structure preview, catalog-dependent structure validation | Model semantics, persistence, Core model ownership |
| `Mocassin.Compilation` | P1 extension, environment sampling, interaction discovery, transition rule generation, index assignment, compiled model | Job templates, supercells, parameterization values (including template site energies), I/O |
| `Mocassin.Contracts` | Package/results/state DTOs (`ParameterizationValues`, compiled-model payload, job/lattice payloads, `.mcs` document types, job-folder/solver/event contracts), the parameterization and lattice signature projections, schema versions, package and CLI diagnostic descriptors, manifest reader | Build logic, SQL, UI, solver execution |
| `Mocassin.Packages` | Project JSON persistence, composed project validation (Core + Symmetry + `PROJ034`), parameterization factory/apply/validation/rebase, job-template expansion, supercell/doping generation and preview, package encoding, immutable `.msl` writing, build orchestration (stage sequencing, selection, progress events, job selection, and the typed `BuildPreview` payload) | Solver execution, UI, `.msl`/`.msr` reading, post-publication verification |
| `Mocassin.Results` | `.msl` structural reading/inspection/verification, `.msr`/`.mcs` parsing, result collection, evaluation queries, derived quantities, exporters | Simulation execution, package building/writing |
| `Mocassin.Cli` | Command parsing, build/preview/compile/inspect/verify/doctor/clean sequencing, mapping the library’s `BuildResult.Preview`, process launch, progress/logging, JSON reports, exit-code policy | Scientific algorithms, package encoding/decoding, verification logic, a second preview implementation |
| `Mocassin.App*` | Presentation, commands, navigation, dialogs | Scientific algorithms |
| `Mocassin.Rendering` | Model-free scene graph, math/camera, CPU picking, software 2D projection, native Vulkan backend (Windows/Linux), PNG/summary export, backend-neutral session/frame contracts; references only BCL + Silk.NET.Vulkan (MIT) | Model validation, project JSON, Avalonia/UI types, OpenGL/Metal packages |

### 3.2 UI composition and state ownership

The Avalonia track is a consumer of the same public library APIs as the CLI. The workspace specification fixes
its composition, dependency direction, workspace, settings, and project lifecycle; the editing specification
adds the edit pipeline, validation surface, and recovery; the first model-editor specification adds the
editor framework and the first direct `Mocassin.Symmetry` reference (structure preview/validation and
transition-path resolution); the later editor, build, 3D, and run-monitoring specifications add their surfaces
through registration seams without changing the shell.

```text
Mocassin.App  ──►  Mocassin.App.Views  ──►  Mocassin.App.ViewModels  ──►  Packages / Results / Contracts / Core / Symmetry
      │                                                                  (public library APIs only)
      ├──► Avalonia, Microsoft.Extensions.*, Serilog
      └──► Mocassin.Rendering (Avalonia-free scene/camera/picking/backends; host in App.Views)
```

| Project | Owns | Must not own |
| --- | --- | --- |
| `Mocassin.App` | `Program`, `App`, `ViewLocator`, the composition root (`AppHost`, registration, startup options, app paths, logging setup, crash boundary), startup coordination, and the app-local I/O implementations: the settings store and project file probe, the recovery store, and log retention | View models, views, or scientific logic |
| `Mocassin.App.ViewModels` | shell and region view models, document model, navigation service and target registry, project session, settings model and pure validator/migrations, theme contracts, command catalog and palette, dialog/picker/dispatcher contracts, edit coordinator, validation coordinator, recovery contracts, model-editor framework, table/column policy, reference picker, numeric expression, and the usage index; all virtualization of library values for binding | Any Avalonia or control type, views, `System.IO`/`Environment`/`Application`/resource dictionaries, scientific algorithms, a second store/validator/hash/catalog |
| `Mocassin.App.Views` | Shell window and views, region hosts, dialog overlay host, console/problems views, settings and palette views, theme/density/high-contrast resource dictionaries, the theme applier, the storage-picker and dispatcher implementations | Library calls, scientific logic, persistence decisions |

Rules:

- `Mocassin.App.ViewModels` references `CommunityToolkit.Mvvm` and the public libraries only; it has no
  Avalonia, view, or control reference. `Mocassin.App.Views` may use controls but never constructs domain
  state. `Mocassin.App` is the only project that resolves the DI container.
- **I/O boundary.** `Mocassin.App.ViewModels` may call public library APIs that perform I/O
  (`ProjectStore`, `ProjectValidationPipeline`, `ProjectTemplateFactory`) because those are the contracts the
  CLI also uses. It must not use `System.IO`, `Environment`, `Application`, or resource dictionaries. App-local
  files and theme application go through ViewModels contracts implemented in `Mocassin.App`
  (`IAppSettingsStore`, `IProjectFileProbe`, `AppPaths`, `IRecoveryStore`) and `Mocassin.App.Views`
  (`IThemeApplier`, `IStorageService`, `IUiDispatcher`). A whole-identifier token test with `using static`
  detection, a positive control, and a documented limitation enforces the ban as a tripwire; the direct
  reference check and review remain the primary enforcement.
- The GUI never references `Mocassin.Cli`. Behaviour the GUI needs must live in a library; the CLI and the GUI
  share `ProjectStore`, `ProjectTemplateFactory`, `ProjectPathRules`, `ProjectDocument`, and the validation
  pipeline.
- **Model-editor library references and services.** `Mocassin.App.ViewModels` gains a direct
  `Mocassin.Symmetry` project reference (an in-repo project reference, not a package or external dependency) for
  `IStructurePreviewService`, `IStructureValidator`, and `TransitionPathResolver`. The Symmetry preview and
  validator services are registered as singletons in `AddMocassinModelEditors`; the app consumes them and never
  re-derives exact symmetry, resolved paths, or cell geometry. The "scientific algorithms" prohibition means the
  view models do not own an algorithm, not that they cannot call a symmetry service.
- One writer per project: `ProjectEditCoordinator` over the `ProjectDocument`. View models never mutate a
  `Project` or a domain object, never compute a project hash, and never build a `ProjectChange`. The additive
  `ProjectDocument.Apply(string, Func<ProjectEditor, Project, ProjectEditResult>)` overload is the permitted place
  that records the canonical change for a typed or composed bulk operation; a mid-batch rejection returns the
  document value with a null change and the accumulated diagnostics. Nothing is editable until the editing
  specification lands. A read-only session refuses edits with the app-level
  `EditApplyOutcome.ReadOnly` message; this is not a Core diagnostic code. The recovery comparison uses
  `ProjectDocument.CreateRecovered(...).IsDirty` after normalizing `ModifiedUtc`; the hash stays in Core.
- Validation handoff: the workspace performs one internal load-validation pass and retains
  `ProjectSession.Validation`; the edit pipeline consumes that result as its initial state and does not revalidate
  on open. Revalidation after an edit is debounced, runs off-thread over an immutable snapshot, and is applied
  only when its document hash is current.
- Recovery sources: New writes the project file immediately, so there is no untitled session. The editing layer
  uses the `<file>.autosave` sidecar as the primary snapshot and `<app-data>/recovery/` (manifest plus snapshot)
  as the location-independent crash/fallback snapshot; it introduces no second project store or untitled
  lifecycle.
- App-scoped UI state (theme, density, layout, recent files, session) is stored in the application settings
  file; document-scoped view state (camera, visibility, per-object style) is stored in the project
  `viewSettings`. There are no ad-hoc UI state files.
- Shell state is UI-thread confined. Project edits happen on the UI thread; validation runs on an immutable
  snapshot off-thread and is applied only when it is not stale.
- Contribution seams (navigation providers, explorer nodes, inspector content, menu items, console channels,
  status-bar items) are explicit interfaces in `Mocassin.App.ViewModels`, registered in the composition root.
  No assembly scanning, no reflection-based discovery, no service locator.
- **Visibility.** The pre-existing public `AppViewModelsModule`/`AppViewsModule` markers
  (`PublicAPI.Shipped.txt`, ApiCompat-checked) and `Program` stay public. The workspace specification adds
  `public sealed class App : Application` and `App.axaml(.cs)`; `Mocassin.App` is not in
  `tools/api-projects.txt` and has no `PublicAPI` list or baseline, so that addition is not a compatibility
  change. Every other new app type is `internal` with `InternalsVisibleTo("Mocassin.App.Tests")`. The
  ApiCompat-checked App assemblies (`Mocassin.App.ViewModels`, `Mocassin.App.Views`) keep their `PublicAPI.*` and
  `tests/contracts/api-baseline/net11.0/*.dll` unchanged. Making a marker internal or adding a public type to an
  ApiCompat project is a recorded public-API change with a baseline refresh.
- A later specification adds a provider and a registration call; it does not edit the shell. If a later
  specification needs a new seam, it adds the interface, registers it, and documents the change in its own page.

## 4. Rust workspace

```text
mocassin-cli
   ├──► mocassin-msl ──► mocassin-types
   ├──► mocassin-rng
   ├──► mocassin-types
   ├──► mocassin-solver
   ├──► mocassin-extension
   ├──► rusqlite (workspace-pinned; <p>-mmcfe.db only)
   ├──► rmp-serde (workspace-pinned; MMCFE row/resume blobs)
   └──► sha2 (workspace-pinned; MMCFE state/payload hashes)
mocassin-solver
   ├──► mocassin-state
   ├──► mocassin-rng
   ├──► mocassin-msl (dev-dependency: fixtures only)
   ├──► mocassin-types
   └──► mocassin-extension
mocassin-extension (leaf: thiserror, serde_json, tracing, libc on Unix)
```

| Crate | Responsibility |
| --- | --- |
| `mocassin-types` | `serde` payload DTOs for the compiled package and state metadata, typed dense IDs, the validated runtime model/job/lattice types, `ReaderLimits`; no I/O |
| `mocassin-msl` | Read `.msl` SQLite read-only, verify schema/version/provenance and model/lattice signatures, boundedly decode model/job/lattice payloads, re-encode canonical projections |
| `mocassin-rng` | Deterministic, platform-independent ChaCha12 streams; SHA-256 seed derivation; bounded draws; 64-byte `RngStateV1` |
| `mocassin-solver` | Simulation context, energy engine, KMC, MMC, trackers, statistics, prefix-capable `.mcs` sink/source |
| `mocassin-state` | MessagePack `.mcs` schema, writer, and reader |
| `mocassin-extension` | Extension ABI v1 types/header, Rust trait/host/session/runner, config/path policy, native loader, sample fixture |
| `mocassin-cli` | `mocassin-sim` argument parsing, single-job KMC and MMC run/resume paths, sharded job output, built-in `mmcfe` extension and `<p>-mmcfe.db`, logging, signals, `solver.json`, exit codes |

The solver core must be usable as a library without the CLI, so tests and future embedding (e.g. a
long-running worker) do not need to spawn processes. The CLI uses `mocassin-msl` and `mocassin-rng` directly
for inspection and the single-job run path's package/seed wiring; there is only one package-reader
implementation. The 19A run path composes the existing context, KMC engine, state adapters, progress, and clock.

Rules:

- `mocassin-types` has no SQLite, Zstd, tracing, CLI, or file I/O dependency; it is the shared vocabulary for
  the reader, CLI, and engine.
- `mocassin-msl` is the only crate that opens the `.msl` package SQLite database, decodes Zstd/MessagePack, and
  re-encodes canonical projections; it never writes a database. The CLI's `mmcfe` module owns the job-prefixed
  `<p>-mmcfe.db` SQLite database (data-contracts §5.4) through workspace-pinned `rusqlite`, `rmp-serde`, and
  `sha2`; no other crate writes a database.
- `mocassin-rng` is the only crate that names `rand_chacha` state APIs. The `RngStateV1` bytes are a
  first-party format, not a third-party memory layout.
- The CLI keeps its `mocassin-solver` dependency for the 19A run path; the dry-run inspection path calls
  `mocassin-msl`/`mocassin-rng` directly, and `--validate-only` calls the solver's phase-0/phase-1 validator.
- The CLI and solver depend on `mocassin-extension`; 19C owns its ABI/header/runner and 19D consumes it without
  changing ABI definitions (the CLI registers the `mmcfe` built-in and owns MMCFE persistence; the solver
  implements the MMC host view/hooks and extension-owned completion).
- `Package` is not `Sync`; keep one package per thread/process, and a future batch worker opens its own
  package/connection.

### 4.1 Solver context build

The solver builds one **simulation context** per job from the validated `JobPackage`; it never re-reads the
package and never reads project JSON. Initialization is pure, single-threaded, and allocation-bounded: a
pre-allocation memory plan checks every derived array against per-array caps and a total cap, every hot array is
sized once, and no hot structure grows during a run. The context holds the lattice and environment arenas, a
**translation-compact owner-major per-P1 neighbour-link CSR** (one forward list per canonical P1 position, with
the periodic image stored as a relative cell offset and the partner resolved at use) **plus a compact inverse
index** (partner P1 position → owners) so a changed environment finds the vectors it updates, the cluster
instances/centre index/codes, the site+pair environment energy vectors and the per-centre cluster energy vectors,
the supercell-addressed KMC selection pools and per-`(P1, direction)` receiver-major jump status, the tracker
index space, counters, goals, normalization, the RNG, and the resume hook. The energy engine owns deltas; the
KMC/MMC engines own selection, acceptance, time, and aborts; the tracking layer owns tracker values and `.mcs`.

Cluster interactions are counted once at their centre, and the site background once; only pair interactions are
summed from both ends and corrected by the 0.5 factor. The original's uniform `0.5 × Σ` also halved the site and
cluster contributions; that is recorded as a corrected convention, not reproduced.

## 5. Runtime data flow

```text
Project JSON (.mocprj)
        │  load + migrate schema
        ▼
Validated model  ──► diagnostics ──► GUI / CLI
        │  compile (P1, environments, interactions, rules)
        ▼
Compiled model + parameterization + job template
        │  expand jobs, generate supercells
        ▼
Simulation package (.msl, immutable SQLite)
        │  job id + CLI args
        ▼
Rust solver (mocassin-sim) ──► shard: <p>-run.mcs/<p>-prerun.mcs, <p>-solver.json, <p>- logs
        │  collect (reads shards)
        ▼
Results store (.msr, SQLite) ──► .NET evaluation API ──► tables/plots/CSV/JSON
        │
        └──► run.mcs/prerun.mcs and .msr ──► Python `mocassin` API ──► NumPy arrays / evaluations
```

### 5.1 Process model

- The GUI and CLI run in .NET; the Python analysis API runs in its own Python process.
- A build is in-process and parallelised across jobs (bounded by CPU count).
- A simulation is a separate `mocassin-sim` process. This gives isolation, simple cancellation, clean
  memory reclamation between jobs, and natural HPC scheduling. `mocassin-sim batch` uses one child
  `mocassin-sim --job` process per job in a bounded pool; its supervisor shares no mutable solver state.
- The GUI may run multiple solver processes (local run queue) with a configurable concurrency.
- The CLI may launch a range of jobs sequentially or with a worker pool (`batch --parallel`).
- `.msl` is immutable and never written after build; solver and readers open it read-only.
- Results are collected by reading job folders and writing to `.msr` in a transaction. One collector owns a
  results store at a time.

### 5.2 Determinism and seeds

- A project has an optional master seed. Each job derives a stable 256-bit seed from
  `(master_seed, domain, collection_index, config_index, job_index)` using a documented hash (SHA-256); the
  job domain is the fixed `mocassin/job/v1` string.
- The solver uses ChaCha12 (or a later documented PRNG) seeded from that value, with separate streams for
  lattice generation and simulation. The solver foundation fixes the derivation byte order, the `chacha12-v1` draw
  semantics, and the 64-byte `RngStateV1` resume blob.
- The simulation stream is continuous across a KMC pre-run and its main run; the pre-run state carries the RNG
  state the main run resumes. The v1 extension host exposes no solver RNG: KMC extensions are observation-only and
  cannot perturb the trajectory; MMC extensions may request only the documented acceptance-scale/completion
  controls, and acceptance uses the existing MMC draw rule. A future per-extension RNG fork requires an append-only
  host callback/ADR and must never advance the core stream.
- Supercell generation uses its own deterministic stream, so changing simulation settings does not change
  the generated lattice for the same job coordinates.
- Same package + same solver version + same platform must reproduce the same state content (excluding
  timestamp/runner metadata). Cross-platform results must agree statistically; the test suite checks both
  properties.

### 5.3 Concurrency and threading

| Area | Policy |
| --- | --- |
| UI thread | View-model property changes and command state updates happen on the UI thread. Project edits (`ProjectEditCoordinator` → `ProjectDocument`) are UI-thread confined; validation runs off-thread over an immutable snapshot and is applied only when its document hash is still current. Background work returns through the dispatcher; no blocking waits in commands. |
| Build | Bounded `Parallel.ForEachAsync`/worker pool; immutable inputs; per-stage caches are thread-safe; cancellation stops scheduling new work. |
| Solver | One process per job. Monte Carlo trajectories are sequential; job-level parallelism only. The GUI run queue caps concurrent processes. |
| Project files | One writer per project via `.mocprj.lock`; readers use an immutable snapshot; autosave is atomic. |
| `.msl` | Immutable after publication; any number of readers and solver processes may open it read-only. |
| `.msr` | Single collector via `.msr.lock`; readers use read-only snapshots; collection is transactional. |
| SQLite | Explicit `busy_timeout` and retry policy; no WAL dependence for published `.msl`; `.msr` uses `journal_mode=DELETE`. |
| Logging | Thread-safe sinks; no UI-thread blocking; bounded channels for progress events. |

The detailed file-sharing rules are in ADR 0011.

## 6. Technology choices

| Concern | Choice | Rationale |
| --- | --- | --- |
| Runtime | .NET 11 (STS) | Required target; modern C#, nullable, source generators, performance |
| GUI | Avalonia 12.x (pinned 12.1.6) | Current cross-platform XAML UI, MVVM friendly, active ecosystem |
| MVVM | CommunityToolkit.Mvvm | Source-generated observable properties/commands, minimal ceremony |
| Model editor layout | Master-detail table/list + type-specific editor; layout spike | No paid grid or third-party grid dependency; final layout chosen from owner-reviewed POCs |
| DI/hosting | Microsoft.Extensions.* | Standard configuration, logging, DI, lifetime management |
| JSON | System.Text.Json | Built-in, source-generated contexts, trimming/AOT friendly |
| CLI parsing (.NET) | `System.CommandLine` 3.0.0 | Stable, MIT, CLI-only, no transitive dependency on `net10.0+`; AOT/trim-verified on `linux-x64`; typed binding and the library help action without a hand-written parser; the CLI supplies the root-only `--version` action. Bounded `@file` response files are CLI-owned. No shell-script generation; `[suggest]` is not a contract |
| SQLite (.NET) | Microsoft.Data.Sqlite | Lightweight, no EF Core required for `.msl`/`.msr` |
| SQLite (Rust) | `rusqlite` with `bundled` | Reproducible builds, no system dependency; reads `.msl` and `mmcfe.db` |
| Package encoding | MessagePack + Zstd | Compact, schema-friendly, fast; shared conceptually with Rust |
| State encoding | MessagePack | Same ecosystem as package payloads; no custom container; < 4 GiB workload |
| Contract source | `contracts/manifest.json` + generator | One field/type/version source for C#, Rust, Python, docs, and fixtures |
| Rust serialization | `serde` + `rmp-serde` | Matches package and state schema |
| Rust CLI | `clap` | Ergonomic, shell completions, validation |
| Rust errors | `thiserror` | Typed errors at crate boundaries |
| Rust logging | `tracing` + `tracing-subscriber` | Structured logs, JSON output option |
| Rust parallelism | `rayon` for build/analysis helpers; process-per-job for MC | MC chains are sequential; job-level parallelism is the right granularity |
| Rust RNG | `rand_chacha` | Reproducible, high-quality, portable |
| Charts | LiveCharts2 (`LiveChartsCore.SkiaSharpView.Avalonia`) | Scientific plotting, cross-platform, SkiaSharp rendering/export; verify Avalonia 12 compatibility before the 3D viewer |
| Narrative docs | Zensical | Markdown-first, MkDocs-compatible, navigation/search, strict link validation |
| .NET API docs | DocFX | XML-doc/assembly metadata, .NET navigation and cross-references |
| Rust API docs | rustdoc (`cargo doc`) | Canonical Rust docs, intra-doc links, doc tests |
| Python API docs | mkdocstrings | Native Zensical integration, docstrings/type hints, no separate site |
| Python tests | pytest | Standard scientific Python test framework |
| Docs validation | Zensical `--strict`, DocFX, rustdoc, mkdocstrings | Broken links and missing API docs/docstrings block CI |
| 3D | `Mocassin.Rendering` scene/camera/picking + native Vulkan (Windows/Linux, Silk.NET.Vulkan 2.23.0) + software 2D projection fallback; Avalonia `WriteableBitmap` host; Metal deferred | Offscreen targets avoid swapchain/window-surface complexity and work headlessly; macOS uses normal software mode until Metal is separately approved |
| Testing (.NET) | xUnit + FluentAssertions + FsCheck | Standard, property-based geometry tests |
| Testing (Rust) | built-in + `proptest` + `criterion` + `insta` | Unit, property, benchmarks, snapshots |
| CI | GitHub Actions matrix | Windows/Linux/macOS, .NET 11, stable Rust |

### 6.1 Modern .NET/C# usage

Use modern features where they remove real duplication, allocations, or ambiguity; keep public scientific
types explicit.

| Feature | Where it fits | Why |
| --- | --- | --- |
| `readonly record struct`, `required`, `init` | IDs, units, DTOs, immutable model records | Value semantics, non-null initialization, less boilerplate |
| Generic math (`INumber<T>`, `IFloatingPointIeee754<T>`) | Public vector/matrix math (`Vector3<T>`, `Vector4<T>`, `Matrix3<T>`, `Matrix4<T>`), internal numeric helpers | Shared arithmetic without collapsing semantic public coordinate types; floating-point matrices exclude `decimal`; exact integer 3×3 remains `Int3x3` |
| `FrozenDictionary` / `FrozenSet` | Compiled particle/site/rule index maps, lookup tables | Fast immutable lookups after compilation |
| `System.Numerics.Tensors` (`TensorPrimitives`) | MSD, displacement, correlation, and array reductions in Results | Vectorized reductions without hand-written SIMD |
| `System.Threading.Lock` | Shared caches, session state, package-writer coordination | Cheaper, clearer mutual exclusion than `lock(object)` |
| `TimeProvider` | Build/run timestamps, tests, deterministic clock injection | Avoid static `DateTime.UtcNow`; make time testable |
| `Parallel.ForEachAsync` / `Channel<T>` | Job expansion, build stages, progress pipelines | Bounded parallelism and backpressure without thread-blocking |
| `SearchValues<T>` / `[GeneratedRegex]` | Space-group literal parsing, connector strings, filter expressions | Allocation-light parsing with compile-time regexes |
| `SHA256.HashData` / `IncrementalHash` | Result integrity, package verification, manifests | Standard hashing without custom checksum code |
| `LoggerMessage` / `Meter` / `ActivitySource` | Build, solver orchestration, evaluation | Structured, low-overhead logs and metrics |
| `CollectionsMarshal.AsSpan` / `MemoryMarshal` | Tight loops over compiled arrays after profiling | Avoid copies; keep `Span` scoped to synchronous code |
| `BitOperations` | Particle masks and bitmask validation | Correct 64-bit operations and popcounts |
| `PublishAot` / single-file publish | CLI and helper tools, if dependencies allow | Smaller, faster-starting tools; not a requirement for the GUI |

**Do not use**

- `INumber<T>` on coordinate vectors; vectors are not scalar numbers.
- `System.Numerics.Vector3` for geometry; it is `float`, not `double`.
- `dynamic`, reflection-based dispatch, or service locators in new code.
- `Span<T>`/`ref struct` across `await` boundaries.
- `record` types with mutable collection properties; use `ImmutableArray`/frozen collections.
- SIMD or generic math complexity before profiling shows a need.

## 7. Cross-cutting concerns

### 7.1 Diagnostics

```csharp
public enum DiagnosticSeverity { Info, Warning, Error }

public sealed record Diagnostic(
    string Code,                 // e.g. "MODEL001"
    DiagnosticSeverity Severity,
    string Message,
    ModelObjectPath? Path,       // domain + object id + property
    string? Hint);
```

- Validation returns `IReadOnlyList<Diagnostic>`; it never throws for user data.
- Diagnostic codes are stable and documented; the GUI maps them to help links.
- Compilation refuses to run with errors and reports warnings that affect results.

### 7.2 Units

Use explicit unit types at API boundaries to prevent Å/eV/K mix-ups:

- `Length` (meters internally), `Energy` (eV internally), `Temperature` (K), `Charge` (elementary charge),
  `Time` (seconds), `Frequency` (Hz), `ElectricField` (V/m).
- JSON uses human-friendly units with explicit suffixes: `"a": 5.41` in Å documented by the schema, and
  `"energyEv"` fields. Do not rely on implicit unit conventions.
- The solver converts to SI internally for transport quantities; energies remain eV in the physics core.

### 7.3 Error handling and exit codes

- .NET CLI: `0` success, `1` validation/model/package-invalid/unhealthy-doctor, `2` usage error, `3` I/O
  error, `4` compilation/parameterization error, `5` partial success (reserved for multi-job commands;
  `build` is all-or-nothing), `6` cancelled, `10` unexpected internal error. `validate` keeps its
  0/1/2/3 subset. See `data-contracts.md` §5.7.6. The CLI parser library's own parse-error exit code (1)
  is remapped to `CLI001`/2; help and version exit 0. Response-file (`@file`) errors are usage errors
  (`CLI001`/2), not I/O errors (`CLI002`/3).
- Rust solver: `0` completed, `5` partial success for multi-job/batch commands (at least one job failed
  under `--continue-on-error`), `10` invalid arguments, `11` package error, `12` model/data error,
  `13` numerical failure **or internal invariant violation** (a caught panic is reported here), `14` aborted by
  limit, `15` cancelled, `16` I/O error, `17` extension error (spec-19C/19D), `18` already completed (spec-16 engine
  summary; spec-19 CLI). Parse errors (unknown option, bad enum value, missing value) are `10`,
  not the parser library's default; help and `--version` exit 0. Step 16 is library-only and emits only 0 and
  12–16/18 through its summary/error contract; the production CLI activates 5, 17, and the process mapping in
  spec-19.
- **12 versus 14.** `14` is a **run-time** abort by a configured limit (cycle target, wall clock, minimal rate)
  raised while a run is in progress. A job whose *context* cannot be represented — a package/limit combination
  the solver cannot allocate or index exactly — is a model/data error detected before the first cycle and is
  `12`. A context `LimitExceeded` is therefore `12`; a run-time KMC abort is `14`. Do not merge the two.
- The solver table is the `mocassin-sim` process contract. It is separate from the .NET `mocassin` table; do not
  reuse the .NET table for solver exit codes. `5` is the one intentional shared meaning (partial success for
  multi-job/batch), and the production CLI will activate it. `docs/reference/cli.md` and the solver pages mirror this
  table and must not redefine a code.
- The GUI surfaces the same CLI codes for build/collect operations and the solver codes for solver failures,
  plus a human-readable abort reason.

### 7.4 Logging and observability

- .NET: `Microsoft.Extensions.Logging` with console + rolling file sinks; structured properties include
  project id, build id, job id.
- Rust: `tracing` with human and JSON formats; `--log-level`, `--log-file`.
- Solver stdout is reserved for the human-readable statistics dump; structured events go to stderr/JSON.
  Batch human stdout is the per-job completion/periodic/final summary stream; batch `--json` puts JSON Lines
  events on stderr and one final `batch.finished` JSON object on stdout (second-signal/hard-crash paths are
  exempt from the summary guarantee).
- The JSONL event catalog in `data-contracts.md` §5.5 is versioned. Consumers ignore unknown events and
  fields; a future event schema major is rejected.
- Logs are local only. Default retention is 14 days or 100 MB (whichever first); projects, packages, results,
  and job folders are never auto-deleted.
- Log records must not contain credentials or full remote-deploy secrets. Paths may be logged; user names and
  hostnames are optional and can be redacted.
- Metrics (`Meter`/`ActivitySource`) are local diagnostics, not telemetry; no remote exporter is enabled by
  default.

### 7.5 Security and robustness

**Threat model.** Project, package, state, event, and log files are untrusted input. Extensions are untrusted
native code running in-process. The solver process and the remote-deploy transport are additional trust
boundaries. There is no server component and no remote telemetry.

- Bound counts, validate every index/length, reject NaN/Inf where invalid, cap allocations, and fuzz all
  parsers.
- No arbitrary code execution from project/package/state files.
- Extensions are loaded only when explicitly requested (`--extension <path|builtin:name>`), with the ADR 0014/0021
  v1 ABI, explicit path policy in `mocassin-extension`, panic containment on both sides, no auto-scan or package
  loading, a GUI warning in spec 28, and a `--no-extensions` pure-run option. Linux/Unix path policy is tested;
  Windows ACL/loader handling is compile-only/assumed on Linux gates unless `platform-ci` runs.
- Reject path traversal, symlinks, and zip-slip in job-folder, import, and deploy paths before writing.
- Bound Zstd decompression and MessagePack array/map sizes; reject decompression bombs before allocation.
  The Rust reader additionally enforces a non-allocating MessagePack element budget, nesting-depth limit, and
  per-field count caps before typed decoding (see the package-reader bounds in
  [Data contracts §3.4](data-contracts.md#solver-read-bounds-mocassin-msl)).
- Open SQLite inputs read-only and validate schema/version before trusting page content. The MMCFE database is
  read-only in preflight, rejects symlinks, and is opened read-write only after context/engine construction and
  schema/row validation; fresh creation uses a temp file, fsync, and atomic rename.
- Remote-deploy credentials come from an agent/key store and are never written to a project or log.
- Atomic file writes: write to a temporary file in the same directory, fsync, rename. `.msl` and `.msr`
  writes use a transaction and a schema/version check.
- Residual risk: an in-process extension can crash or compromise the solver. This is accepted for v1 and
  documented for users.

### 7.6 Versioning

| Artifact | Version field | Compatibility rule |
| --- | --- | --- |
| Project JSON | `schemaVersion` integer | New reader accepts older versions via in-memory migrations; rejects newer major |
| `.msl` package | `format_version` + `app_version` | Immutable; reader supports current and previous major (ADR 0013) |
| `.msr` results | `format_version` + package signature | Reader supports current and previous major; bound to one package |
| Compiled payload | `format_version` | Tied to `.msl`; independent of project schema |
| `.mcs` state | `format` + `formatVersion` | Current major only; old states require the release that wrote them |
| `solver.json` | `format` + `formatVersion` | Current and previous major |
| MMCFE log DB | `format_version` | Current and previous major |
| CLI JSON/events | `schemaVersion` | One version per report id and for the event stream; additive changes only within a major version |
| .NET libraries | NuGet SemVer | No breaking public API within a major; `ApiCompat` gate |
| Python package | `__version__` + declared format range | New format major requires a package major; wheel per release |

Additive **optional** payload members are allowed within a major version when every existing field keeps its
meaning, absence has a defined safe behaviour, the reader ignores unknown fields, and no canonical signature
projection changes ([ADR 0013](../adr/0013-format-compatibility-and-api-versioning.md) addendum). A new required
field, a changed field meaning, or a new signature input is a major change with a previous-major reader.

## 8. Architecture decision records

| ADR | Decision |
| --- | --- |
| [0001](../adr/0001-clean-break-file-formats.md) | Clean-break, versioned file formats |
| [0002](../adr/0002-rust-solver-boundary.md) | Rust solver consumes only compiled packages |
| [0003](../adr/0003-avalonia-mvvm-stack.md) | Avalonia + CommunityToolkit.Mvvm + MS.Extensions |
| [0004](../adr/0004-package-and-state-encoding.md) | MessagePack/Zstd package, MessagePack state |
| [0005](../adr/0005-statistical-parity-and-rng.md) | Statistical parity and deterministic RNG policy |
| [0006](../adr/0006-3d-rendering.md) | 3D renderer abstraction and backend choice (superseded by 0023) |
| [0023](../adr/0023-viewer-embedding-and-render-backend.md) | Reusable embedded viewer, Vulkan Windows/Linux + software 2D fallback, deferred Metal/hardware validation |
| [0007](../adr/0007-mit-license.md) | MIT license for the reimplementation; original GPL attribution |
| [0008](../adr/0008-standalone-documentation-toolchain.md) | Zensical narrative docs; DocFX/rustdoc/Python APIs under one site |
| [0009](../adr/0009-contract-manifest-and-contracts-library.md) | Shared contract manifest and `Mocassin.Contracts` |
| [0010](../adr/0010-canonical-messagepack-signatures.md) | Canonical MessagePack projection for signatures |
| [0011](../adr/0011-immutable-package-and-results-store.md) | Immutable `.msl` package and separate `.msr` results store |
| [0012](../adr/0012-transport-and-msd-definitions.md) | Origin-based MSD and per-species transport definitions |
| [0013](../adr/0013-format-compatibility-and-api-versioning.md) | Format compatibility and public API versioning |
| [0014](../adr/0014-extension-abi-and-trust-boundary.md) | Extension ABI and in-process trust boundary |
| [0015](../adr/0015-cli-parser-system-commandline.md) | `System.CommandLine` 3.0.0 for the CLI; parse-error remap; bounded `@file`; no completion command |
