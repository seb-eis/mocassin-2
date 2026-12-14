# Spec 01 — Domain Kernel and Project Format

## Purpose

Define the immutable data model that every later specification builds on: stable typed identities, physical unit
types, a diagnostic channel, the versioned JSON project document, canonical serialization, migrations, and atomic
persistence. A project must round-trip losslessly, serialize deterministically, validate references, and evolve
through explicit schema migrations. The kernel is free of UI, SQL, and solver dependencies.

## Scope

In scope: the `Project` envelope, typed IDs, unit structs, diagnostics, canonical JSON and hashing, migration
framework, project store (load/save/locking/autosave), the editing model, and view settings.

Out of scope: domain sections (particles, structure, transitions, energy, lattice, simulations) specified from
spec-03 onward, and any file other than `.mocprj`.

### Original reference

- Persistence was SQLite table `MocassinProjectGraphs(Id, Name, ProjectGuid, ProjectName, ProjectJson)`; the JSON
  graph used Newtonsoft.Json `$id`, `$ref`, and assembly-qualified `$type`.
- Model objects were mutable `ModelObject` instances with a settable `Index` and string `Key`; references were
  stubs resolved by `ModelDataTracker`.
- `MocassinProject.Version` was informational only; there was no migration pipeline.
- Customisation compatibility used `ModelHash = ProjectModelData.Json.GetHashCode()`, which is process-randomized
  on modern .NET and therefore unusable.

The new design replaces the graph serializer with a plain JSON document, stable IDs, and content hashes.

## Design

### 1. Project document

```csharp
public sealed record Project(
    int SchemaVersion,
    ProjectMetadata Metadata,
    ModelDefinition Model,
    ImmutableArray<ParameterizationTemplate> Parameterizations,
    ImmutableArray<JobTemplate> JobTemplates,
    ImmutableArray<BuildTemplate> BuildTemplates,
    ViewSettings ViewSettings);
```

- One `.mocprj` file contains one project. The application's "workspace" is the set of open project files and
  recent files, not a multi-project database.
- All collections are `ImmutableArray<T>` in the kernel; editing produces a new `Project` value.
- `ProjectMetadata` holds `ProjectId` (UUIDv7), `MasterSeed` (32-byte hex; generated at creation when absent),
  name, description, created/modified timestamps, and optional author/notes.
- `ViewSettings` holds camera, render box, visibility flags, and per-object style. It is UI state but belongs to the
  project so a shared project opens with the same view.
- Later specifications add model sections directly at the model root; `Parameterizations`, `JobTemplates`, and
  `BuildTemplates` are added by their own specifications but are part of the envelope from the start.

### 2. Identity

Strongly typed IDs are `readonly record struct` wrappers over `Guid`:

```csharp
public readonly record struct ParticleId(Guid Value);
public readonly record struct ParticleSetId(Guid Value);
public readonly record struct CellSiteId(Guid Value);
public readonly record struct StateChangeId(Guid Value);
public readonly record struct StateChangeGroupId(Guid Value);
public readonly record struct TransitionChainId(Guid Value);
public readonly record struct KineticTransitionId(Guid Value);
public readonly record struct MetropolisTransitionId(Guid Value);
public readonly record struct ClusterId(Guid Value);
public readonly record struct OccupationExchangeId(Guid Value);
public readonly record struct DopingId(Guid Value);
public readonly record struct SimulationId(Guid Value);
public readonly record struct ParameterizationId(Guid Value);
public readonly record struct JobTemplateId(Guid Value);
public readonly record struct BuildTemplateId(Guid Value);
```

- IDs are generated with UUIDv7 for sortability.
- JSON serializes IDs as strings; converters reject non-UUID values.
- References are typed IDs; a `ParticleSetId` cannot be used where a `CellSiteId` is expected.
- The implicit void particle and empty particle set use fixed, well-known reserved IDs documented in the schema.
- Compiled dense indices are separate types (`ParticleIndex`, `PositionIndex`, `RuleIndex`, …) and never appear in
  the project file.

### 3. Units

Explicit unit structs at API and serialization boundaries:

```csharp
public readonly record struct LengthAngstrom(double Value);
public readonly record struct EnergyEv(double Value);
public readonly record struct TemperatureKelvin(double Value);
public readonly record struct ChargeElementary(double Value);
public readonly record struct TimeSeconds(double Value);
public readonly record struct FrequencyHz(double Value);
public readonly record struct ElectricFieldVm(double Value);
public readonly record struct AngleDegrees(double Value);
```

- Each validates finiteness and allowed range in its constructor or a `TryCreate`.
- JSON converters write plain numbers; the property name or schema description carries the unit.
- Internal solver physics uses eV and kT; the .NET compilation layer converts where required.
- No implicit conversions between unit types. A `double` must be wrapped explicitly.

### 4. Diagnostics

```csharp
public enum DiagnosticSeverity { Info, Warning, Error }

public sealed record Diagnostic(
    string Code,
    DiagnosticSeverity Severity,
    string Message,
    ModelPath? Path = null,
    string? Hint = null,
    ImmutableArray<ModelPath> Related = default);

public sealed record ModelPath(string Domain, Guid ObjectId, string? Property = null);
```

- `DiagnosticBag` accumulates diagnostics and exposes `HasErrors`, `Errors`, `Warnings`, and a stable sort
  (severity, code, domain, object, property, message).
- Codes are stable strings (`MODEL001`, `SYM002`, `JOB010`, …) and are documented in
  `../../../docs/reference/diagnostics.md` by the validation specification.
- Validation never throws for user data. Exceptions are reserved for contract violations, I/O failures, and
  cancellation.

### 5. Canonical JSON

- `System.Text.Json` with a source-generated `JsonSerializerContext`.
- `JsonSerializerOptions`:
  - `PropertyNamingPolicy = camelCase`;
  - `WriteIndented = true` for files, `false` for hashing;
  - `DefaultIgnoreCondition = WhenWritingNull`;
  - `NumberHandling = Strict`;
  - `UnmappedMemberHandling = Disallow`;
  - invariant culture (JSON is culture-independent).
- Arrays of model objects are sorted by `Id` before writing, except semantically ordered arrays (chain groups,
  linkers, doping priority, job configs, transition lists).
- Enums are serialized as camelCase strings, not numbers.
- `ProjectCanonicalizer.ToCanonicalJson(project)` produces a stable byte sequence for hashing and tests.
- `ProjectHasher.Compute(project)` returns the SHA-256 of the canonical model section, used for dirty tracking and
  as input to the compiled-model signature. It is distinct from the compiled-model signature defined by the
  compilation specification.
- `ProjectHasher.ComputeDocument(project)` hashes the whole canonical document, including envelope metadata.
  Later specifications add narrower entry points (`ComputeStructure`, `ComputeEnergy`, `ComputeTransition`).
- Floats are written in shortest round-trip form and normalized (`-0.0` to `0.0`); no timestamps, file names, or
  cache state enter the canonical form.

### 6. Migrations

- `IProjectMigration` has `int FromVersion`, `int ToVersion`, and `JsonNode Apply(JsonNode document)`.
- `ProjectMigrations` applies migrations in order until `SchemaVersion` is current.
- A migration must be pure, deterministic, and covered by a fixture from the old version.
- Readers reject documents newer than the current schema with a clear diagnostic and the application version that
  supports them.
- The first released schema is `schemaVersion = 1`; the framework exists from day one. Additive sections added
  before the first release keep version 1 and record the reasoning, as the domain specifications do. A non-additive
  pre-release shape correction may also be a clean break under an ADR while no version has been released: old
  pre-release documents fail closed as malformed/unknown fields, no migration is registered, and the checked-in
  fixtures are updated (ADR 0020 moves site energies from the model into parameterization templates). The normal
  version-bump and migration discipline starts with the first released format.

### 7. Persistence (`Mocassin.Packages.Projects`)

`ProjectStore` lives in `Mocassin.Packages`, not `Mocassin.Core`, so the kernel stays I/O-free.

- `ProjectStore.LoadAsync(path, ct)` reads, validates UTF-8, parses, migrates, and validates references.
  `ProjectLoadResult` exposes a structured `ProjectLoadFailureKind` (`None`, `NotFound`, `TooLarge`, `Io`,
  `InvalidContent`).
- `ProjectStore.SaveAsync(project, path, ct)`:
  1. serialize to a temp file in the same directory;
  2. flush and fsync;
  3. atomically replace the target (an optional `.bak` of the previous file);
  4. update `modifiedUtc`.
- A failed save never truncates the existing project.
- A project lock file (`.mocprj.lock`) prevents two application instances from editing the same file; stale locks
  are detected by PID/host and a timeout.
- Autosave writes a recovery file (`.mocprj.autosave`) every N minutes when dirty.
- `ProjectStoreOptions.ValidateOnLoad` defaults to `true`; the read-only validation command uses a parse-only store.

### 8. Editing model

- The kernel is immutable. `ProjectEditor` applies a mutation to a copy and returns a new `Project`.
- `ProjectDocument` holds the current project, the last saved project, and an undo/redo stack of `ProjectChange`
  records.
- Edits are validated before commit; a failed edit leaves the document unchanged and returns diagnostics.
- Bulk operations (create from template, duplicate, paste) are single undoable changes.
- Editing operations are typed (`AddParticle`, `SetCellParameters`, …) and live in partial editor files by domain
  so no file approaches the size limit.

### 9. View settings

- Store camera position/target/up, projection mode, FOV, near/far, render box, background, and per-object style
  keys (visible, colour, material, quality, scale, wireframe).
- Unknown style keys survive a round-trip but are not interpreted.
- Defaults are provided when settings are missing.

## Interfaces and contracts

- `.mocprj` is versioned UTF-8 JSON with exactly one project per file.
- `Project` is the immutable root; `ProjectStore` is the only component that touches the file system.
- Canonicalization sorts every non-semantic collection by ID and preserves every semantic array verbatim.
- The project hash (model section) and document hash (whole document) are separate and stable across processes and
  operating systems.
- IDs serialise as UUID strings; units serialise as plain numbers with the unit carried by the property/schema.
- A schema change requires a migration, a fixture for the old version, a version-appropriate schema update, and a
  test proving the migration is deterministic.

## Acceptance criteria

- A `Project` round-trips through JSON with no loss for all sample projects.
- Canonical serialization is byte-identical after reordering collections.
- Invalid references (unknown IDs, wrong-domain IDs) produce diagnostics with paths.
- A future `schemaVersion` is rejected with a clear message.
- A v1 fixture loads and saves without changes.
- A failed save (simulated I/O error) leaves the original file intact.
- A lock file prevents concurrent edits and recovers from a stale lock.
- The JSON Schema validates all fixtures.
- Hash values are identical across processes and operating systems.

## Test strategy

| Test | Assertion |
| --- | --- |
| Round-trip | `Load(Save(project)) == project` for blank, ceria, and a template-heavy fixture |
| Canonical bytes | Shuffled collections produce identical canonical JSON |
| Hash stability | Same model produces the same hash across processes and operating systems |
| Migration | Each historical fixture migrates to the current version |
| Future version | Reader rejects with `PROJ001` |
| Reference validation | Unknown/wrong-domain IDs produce `PROJ01x` diagnostics |
| Atomic save | Fail during save; the original remains valid |
| Locking | Second writer is rejected; a stale lock is reclaimed |
| Fuzz | Random JSON does not crash the parser or allocate unbounded memory |
| Unit values | Out-of-range and non-finite values are rejected at construction |
| ID converters | Non-UUID strings are rejected; wrong-domain IDs fail type checking |

## Dependencies

- Depends on spec-00 for the toolchain, gates, and contract manifest.
- Depends on [`../adr/0001-clean-break-file-formats.md`](../adr/0001-clean-break-file-formats.md) (no legacy
  formats) and [`../adr/0009-contract-manifest-and-contracts-library.md`](../adr/0009-contract-manifest-and-contracts-library.md)
  (manifest as the contract source).
- Constrains every later specification: all model sections are added at the model root and must extend
  canonicalization and hashing.
- Open question: the precise `.mocprj.lock` staleness timeout and autosave interval are implementation constants;
  the format guarantee is only that a stale lock is recoverable and autosave never overwrites the saved project.

## Risks

| Risk | Mitigation |
| --- | --- |
| Immutable editing is awkward in the UI | `ProjectEditor` helpers and undo/redo; view models never mutate records |
| Schema churn | Freeze v1 before the first public release; later changes require a migration and an ADR |
| ID confusion across domains | Strongly typed IDs and analyzer tests |
| Unit conversion mistakes | Unit structs, no implicit conversions, boundary tests |
| Canonicalization bugs | Property-based and golden tests from day one |
| Hash instability | SHA-256 over canonical bytes; no `string.GetHashCode()` |
| Partial canonicalization drops sections | Every new section must extend `CanonicalizeModel` with a save/load/hash test |
| File corruption on failure | Temp file + fsync + atomic replace; never truncate a valid file |
