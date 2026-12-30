# Architecture of the Domain Kernel

Spec-01 introduces the immutable domain kernel and the first persisted format. The guiding rule is that the
kernel describes data and invariants; it does not perform file I/O, SQL, UI work, or simulation.

## Dependency direction

```mermaid
flowchart LR
  Symmetry[Mocassin.Symmetry] --> Core[Mocassin.Core]
  Compilation[Mocassin.Compilation] --> Symmetry
  Compilation --> Core
  Contracts[Mocassin.Contracts] --> Compilation
  Packages[Mocassin.Packages] --> Contracts
  Packages --> Compilation
  Results[Mocassin.Results] --> Contracts
  Results --> Core
  Cli[Mocassin.Cli] --> Packages
  Cli --> Results
```

Arrows point from a project to the project it depends on.

`Mocassin.Core` depends only on the base class library. `Mocassin.Packages.Projects` owns project
persistence and depends on `Core`; the kernel never calls the store.

## Kernel namespaces

| Namespace | Responsibility |
| --- | --- |
| `Mocassin.Core.Ids` | Strongly typed UUID identifiers, UUIDv7 generation, reserved IDs, JSON converters. |
| `Mocassin.Core.Geometry` | Fractional/Cartesian primitives, `Vector4I`, public generic vector/matrix math (`Vector3<T>`, `Vector4<T>`, `Matrix3<T>`, `Matrix4<T>`), named geometry tolerances, trim policy. |
| `Mocassin.Core.Units` | Unit value structs, range/finiteness validation, JSON converters. |
| `Mocassin.Core.Diagnostics` | `Diagnostic`, `DiagnosticSeverity`, `ModelPath`, and stable-sorting `DiagnosticBag`. |
| `Mocassin.Core.Model` | Flat particle, particle-set, and structure envelope, template identities, view settings, and `CellParameters`. Later steps add transition, energy, lattice, and simulation sections. |
| `Mocassin.Core.Model.Particles` | `Particle`, `ParticleSet`, in-memory `ParticleModel`, and `IParticleQuery`. |
| `Mocassin.Core.Model.Structure` | `StructureModel`, `SpaceGroupRef`, `CellSite`, `CellDummyPosition`, `SiteStability`, and `IStructureQuery`. |
| `Mocassin.Core.Project` | Project envelope, project/symmetry metadata, JSON context, canonicalizer, model/document/structure hashers, migrations, Core validator. |
| `Mocassin.Core.Editing` | Validated mutations, typed particle/structure edits, undo/redo changes, dirty tracking, autosave timing. |
| `Mocassin.Core.Symmetry` | Persisted `AxisSetting`/`OriginChoice` vocabulary and catalog-derived `CrystalSystem`. |

`Mocassin.Packages.Projects` adds:

| Type | Responsibility |
| --- | --- |
| `ProjectStore` | Load/migrate/validate, atomic save, lock acquisition, autosave recovery files. |
| `ProjectValidationService` | Composes Core, Symmetry, `PROJ034`, and cross-domain `PAR004` validation. |
| `ProjectValidationPipeline` | Load/model/cross-domain/feasibility pipeline; adds `ENM018`, feasibility diagnostics, optional statistics, and the `ValidationResult` consumed by CLI/GUI. Its file entry owns the `Load` stage and disables store validation-on-load. |
| `DiagnosticCatalog` | Stable registry of every diagnostic code, owner, help text, and documentation anchor. |
| `ModelStatistics` | Advisory unit-cell/supercell counts and compile-cost estimates from the preview services. |
| `ProjectFileLock` | A held editing lock that removes itself only if it still owns the lock file. |
| `ProjectStoreOptions` | Size cap, backup, stale-lock timeout, autosave interval, and `ValidateOnLoad`. |

`Mocassin.Contracts` owns the generated format version constants and the contract manifest reader/checks.
`contracts/manifest.json` remains the source for field names, types, and versions; the project JSON Schema is
generated from it.

## Data flow

```mermaid
flowchart LR
  File[.mocprj] --> Store[ProjectStore]
  Store --> Validate[ProjectValidationService]
  Validate --> Document[ProjectDocument]
  Document --> Editor[ProjectEditor]
  Editor --> Change[ProjectChange]
  Change --> Document
  Document -->|MarkSaved| Store
  Store -->|atomic replace| File
```

1. `ProjectStore.LoadAsync` reads and bounds the file, verifies UTF-8/no BOM, migrates the JSON node, and
   deserializes a `Project`. `ProjectStoreOptions.ValidateOnLoad` (default `true`) controls the store's own
   validation step; the CLI/GUI pipeline file entry sets it to `false` and validates exactly once.
2. `ProjectValidationService` composes the Core `ProjectValidator`, the Symmetry `StructureValidator`, the
   `PROJ034` metadata comparison, and the cross-domain `PAR004` warning. `ProjectValidationPipeline` adds
   load-stage reporting, cross-domain, feasibility, and optional statistics stages and returns one
   `ValidationResult`. Validation diagnostics do not throw; a project with errors is still returned for
   inspection.
3. `ProjectDocument` wraps the loaded value as both current and last-saved. `ProjectEditor.Apply` validates a
   candidate mutation and returns a new immutable project plus one `ProjectChange`.
4. The application saves the current project through `ProjectStore` and calls `MarkSaved` with the returned
   value, which includes the updated `modifiedUtc`.

## Symmetry foundation (spec-02)

`Mocassin.Core` owns the persisted symmetry vocabulary (`AxisSetting`, `OriginChoice`), the catalog-derived
`CrystalSystem`, and the coordinate primitives. `Mocassin.Symmetry` owns the catalog, exact operations, cell
geometry, P1 encoding, reduction, and periodic geometry. Core never references Symmetry.

The Symmetry project is grouped by responsibility: `Contracts/` (version records), `SpaceGroups/` (catalog,
operations, orbit helpers), `Geometry/` (cell, grid, encoder, periodic geometry), `Reduction/` (point groups,
pair and cluster reduction), `Diagnostics/`, and `Caching/`.

### Catalog generation and embedding

The committed catalog is generated from pinned spglib by `tools/symmetry/generate_space_groups.py`. Normal
builds embed `src/dotnet/Mocassin.Symmetry/Data/space-groups.json` and its SHA-256 as resources; they never
run Python, spglib, or network access. The loader verifies the checksum, schema version, data version, 230/274
counts, identity, determinants, and normalized translations at startup. The Contracts and policy CI job
regenerates the canonical payload and fails on drift. Provenance and licensing are in `Data/README.md` and
`NOTICE.md`.

### Exact grid and P1 order

Discrete symmetry uses the internal `24 × 10^12` grid. The canonical P1 order is a format contract: expand,
trim, exact-grid deduplicate, sort by fractional `(a, b, c)`, and assign `P`. The encoder owns the linear-index
cap and exact `Vector4I` mapping. See [Compilation Pipeline](compilation-pipeline.md) and
[Symmetry and Geometry](../../../docs/physics/symmetry.md).

### Caches and versions

Compilation caches are scoped to one compilation and keyed by catalog version, contract version, setting
identity, and operation inputs. `SymmetryContract.Version = "symmetry-1"` covers grid, P1 order, reduction,
buckets, and codes. Compiled packages record the contract version, catalog data version, and catalog SHA-256
through `SymmetryVersionInfo`; the project may carry advisory metadata that warns `PROJ034` on mismatch. The
structure-preview cache is scoped to the preview service and keyed by the canonical structure hash, the
authored reference-site order, the requested cell counts, the catalog data version/SHA-256, and the contract
version.

## Compilation pipeline (spec-08)

`Mocassin.Compilation` is a pure library with no file I/O, SQLite, Avalonia, or `Mocassin.Packages`/
`Mocassin.Contracts` dependency. It depends on `Mocassin.Core` and `Mocassin.Symmetry` and exposes a
synchronous `IModelCompiler` with a `CancellationToken`; spec-12 wraps it in async build orchestration.

```text
Mocassin.Compilation/
  CompilationModule.cs
  Compiler/          # IModelCompiler, ModelCompiler, options, result, stage orchestrator
  Context/           # resolved catalog/cell/encoder/particle/site context
  Structure/         # P1 structure, environments, tracker definitions
  Energy/            # pair/cluster tables, links, stable geometry IDs
  Transitions/       # direction expansion, state triplets, rules, conservation, ambiguity
  Simulations/       # collections, directions, mappings, derived intent
  Indexing/          # dense indices and stable-ID maps
  Signatures/        # canonical projection and CompiledModelJson
  Diagnostics/       # CMP codes and descriptors
  Caching/           # bounded, thread-safe stage cache
```

The public compiler contract lives in `Mocassin.Compilation.Compiler` (`IModelCompiler`, `ModelCompiler`,
`CompilationOptions`, `CompilationResult`, `CompiledModel`, and the report and stage records); the cache
contracts live in `Mocassin.Compilation.Caching`, and the immutable stage input lives in
`Mocassin.Compilation.Context`. The folder namespaces follow the repository structure policy.

The compiler assumes a project that passed `ProjectValidationPipeline`; it does not run validation and does not
expose an `IValidationStage`, because those types live in `Mocassin.Packages`. Spec-12 owns the Build-stage
adapter and maps compile failures to the build error model.

`CompiledModel` is the internal pure result. Spec-09 adds parameterization values and the parameterization
signature; spec-10 adds jobs and lattices; spec-11 maps the model to the Contracts `.msl` payload and composes
`SolverJobFlags`; spec-18 owns mutable tracker state. The model signature (geometry/rules/encoding) and the
parameterization signature (model identity + applied values) are distinct. Stable geometry/rule IDs, expansion
maps, timings, and diagnostics are JSON-inspection only and are not persisted in `.msl`.

Spec-09's ownership follows the project graph: `Mocassin.Core` owns the project-resident template and value
records; `Mocassin.Contracts` owns the applied `ParameterizationValues` and the values-only
`ParameterizationSignatureV1`; `Mocassin.Packages.Parameterization` owns the factory, apply, validation, diff,
and rebase and returns a build-time `ParameterizedModel`. `Mocassin.Compilation` gains no parameterization
type or dependency. Site energies are owned only by the parameterization template (ADR 0020); spec-09 resolves
the selected template's sparse `(siteId, particleId)` entries onto the dense background (the compiler does not
compile site energies), and spec-11 persists it as `energy.defect_background`.

## Particle and structure model (spec-03)

`Mocassin.Core` owns the persisted particle and structure model:

- `Particle`, `ParticleSet`, and the in-memory `ParticleModel` grouping;
- `StructureModel`, `SpaceGroupRef`, `CellSite`, `CellDummyPosition`, and `SiteStability`;
- `ModelDefinition` with flat `particles`, `particleSets`, and `structure` sections;
- `IParticleQuery`/`IStructureQuery` implemented by the immutable `Project` snapshot;
- typed `ProjectEditor` operations for particles, sets, structure name, space group, cell parameters, sites,
  and dummies.

`Mocassin.Symmetry` owns the catalog-dependent work:

- resolving `(number, axis, origin)` against the embedded catalog;
- cell and crystal-system validation;
- P1 expansion and exact-grid orbit overlap;
- `StructurePreview`, `StructurePreviewService`, and `StructureValidator`.

Core never references Symmetry. `Mocassin.Packages.Projects.ProjectValidationService` composes Core
validation, Symmetry structure validation, the `PROJ034` metadata comparison, and the cross-domain `PAR004`
warning into one stable diagnostic list. `ProjectStore` uses that composed validator by default; the editor
keeps the Core-only default and the UI/CLI pass the composed validator explicitly.

The project JSON stores `Fractional3` as `[a, b, c]`, writes enums as camelCase strings, omits the computed
`isVoid` field, and sorts `particles`, `particleSets`, `sites`, and `dummyPositions` by ID in canonical form.
`ParticleSet.ParticleIds` order remains semantic. `ModelDefinition.Empty` supplies the default structure for
`"model": {}` and for missing model sections. See [Project Format](../../../docs/reference/project-format.md) and
[Symmetry and Geometry](../../../docs/physics/symmetry.md).

## Editing and immutability

Project data uses records and `ImmutableArray<T>`. Editing never mutates a project in place:

- a mutation is a pure `Project -> Project` function;
- the candidate is validated before it is committed;
- errors leave the document unchanged;
- a successful edit clears the redo stack and records one undo step;
- bulk operations are a single mutation and therefore one undo step.

`ProjectEditor.Apply` remains the generic validated path. Spec-03 adds typed helpers such as `AddParticle`,
`UpdateCellSite`, `SetSpaceGroup`, and `AddDummyPosition`, which use the same validation/commit path. A failed
typed edit returns the unchanged project with diagnostics; missing update/remove identifiers produce
`PROJ010`.

## Errors

- User-data problems produce `Diagnostic` values with stable codes and `ModelPath` locations.
- Exceptions are reserved for programmer errors, I/O faults, and contract violations.
- The project store converts I/O failures into `PROJ030`/`PROJ031`/`PROJ033` diagnostics and never truncates a
  valid file.

## Format ownership

The project format is a cross-language contract even though only .NET writes it. Rust and Python never read
`.mocprj`; they consume compiled packages and states. The project schema is therefore owned by the .NET model
builder and documented in [Project Format](../../../docs/reference/project-format.md).

The compiled simulation package is a cross-language contract in both directions: .NET writes and reads it, and
the Rust solver reads it. Its schema, payloads, and verification rules are documented in
[Simulation Package Format](../../../docs/reference/msl-format.md).

## Simulation package boundary (spec-11)

The package stack has two runtime halves separated by a one-way dependency wall:

| Project | Owns | Must not |
| --- | --- | --- |
| `Mocassin.Contracts` | Payload DTOs, format constants, canonical projection shapes, and the `PKG` diagnostic descriptors | Perform I/O, SQLite, or compression |
| `Mocassin.Packages` | Project persistence (`Projects`) and the package writer, schema, and payload mappers (`SimulationPackage`) | Reference `Mocassin.Results` |
| `Mocassin.Results` | The read-only reader, inspector, verifier, `package-summary-v1`, and bounded decoding | Reference `Mocassin.Packages`, or write anything |

`Mocassin.Contracts` is the only shared vocabulary, so the reader cannot call writer code and the writer cannot
call the verifier. The writer's decode-before-insert self-check uses its own encoder/decoder only.

Payload mapping is one-way and explicit:

```mermaid
flowchart LR
  Param[ParameterizedModel] --> Model[ModelPayload]
  Lattice[GeneratedLattice] --> LatticePayload[LatticePayload]
  Job[JobDescriptor + cell vectors + doping] --> JobPayload[JobPayload]
  Model --> Encoder[PayloadEncoder]
  LatticePayload --> Encoder
  JobPayload --> Encoder
  Encoder -->|MessagePack then Zstd frame| Blob[(SQLite payload blob)]
```

Signatures are canonical MessagePack projections (ADR 0010), never compressed bytes. Lattice rows are
content-addressed by `LatticeSignatureV1` and shared by every job with the same particle array; jobs reference
the model and lattice rows. The `PKG` descriptors live in Contracts and are composed into
`DiagnosticCatalog.Default` by Packages, while Results builds the same diagnostics directly from the Contracts
descriptors and still references only `Core` and `Contracts`.

The reader is the trust boundary: it checks the declared decompressed size against the guard before allocating,
bounds lattice payloads from the referencing job and model, rejects an empty payload or a malformed frame, and
reports a `PKG` diagnostic instead of throwing for untrusted package data. The writer always declares the exact
size and never uses a dictionary, checksum, long-distance matching, or custom framing.

Publication and immutability are described in [Repository and file layout](../../../docs/reference/file-layout.md): a
published package is never mutated, results belong in a separate `.msr` store, and publication is an atomic
rename after the file and Unix directory are fsynced. Windows skips the directory fsync and relies on the file
fsync plus atomic replace.

The toolchain is .NET 11 with the in-box `System.IO.Compression` Zstandard API and no third-party codec. The
managed API and runtime are MIT; the native zstd implementation they wrap is BSD-3-Clause and is not
redistributed by this framework-dependent repository. A self-contained or NativeAOT artifact must carry the
runtime's third-party notices (spec-31).

## Testing

- `Mocassin.Core.Tests` covers IDs, units, diagnostics, canonical JSON, migrations, validation, editing, and
  schema/property tests.
- `Mocassin.Packages.Tests` uses real temporary directories and files for atomic save, failure injection,
  lock contention, stale-lock recovery, and autosave.
- Contract fixtures are generated by the real writer and validated against the generated JSON Schema.
