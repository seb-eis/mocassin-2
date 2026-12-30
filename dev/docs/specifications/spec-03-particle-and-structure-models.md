# Spec 03 — Particle and Structure Models

## Purpose

Specify the first two authored model domains and their invariants. A user must be able to define species, allowed
occupations, a crystal cell, and stable/unstable reference sites, and see the symmetry-expanded unit cell. This
specification fixes the persisted JSON shape, the Core/Symmetry boundary, the diagnostic set, the public query and
editing APIs, and the derived structure preview.

## Scope

In scope: `ModelDefinition` composition, particles, particle sets, `StructureModel`, space-group references, cell
parameters, cell sites, dummy positions, site stability, structure validation, and `StructurePreview`.

Out of scope: transition models (spec-04), energy (spec-05), lattice/simulations (spec-06), compilation (spec-08),
and the GUI editors.

### Original reference

- `Mocassin.Model.Particles`: `IParticle` (`Charge`, `Symbol`, `IsVacancy`, `IsVoid`), `IParticleSet` (ordered
  particles, bitmask), `OccupationState` (ordered particle list).
- `Mocassin.Model.Structures`: `ICellSite` (`Fractional3D Vector`, `IParticleSet OccupationSet`,
  `PositionStability Stability`), `ICellDummyPosition`, `ICellParameters`, `ISpaceGroupInfo`,
  `IStructureInfo`.
- Limits: 64 particles including void (63 custom), 100 particle sets, 1000 base positions, 10,000 total
  positions, cell lengths 0.1–1000 Å.
- Site validation: reference positions in $[0,1)$; no site may fall inside another site's P1/Wyckoff orbit.
- Default: P1, `a=b=c=1 Å`, all angles 90°, structure name "New Structure".
- Dummy positions are visual-only and have no simulation semantics.

## Design

### 1. Model composition

`ModelDefinition` is the root model envelope. This specification gives it the first three persisted sections:

```csharp
public sealed record ModelDefinition(
    ImmutableArray<Particle> Particles,
    ImmutableArray<ParticleSet> ParticleSets,
    StructureModel Structure);

public sealed record ParticleModel(
    ImmutableArray<Particle> Particles,
    ImmutableArray<ParticleSet> ParticleSets);
```

- `ModelDefinition` JSON shape is exactly `model.particles`, `model.particleSets`, and `model.structure`. Later
  specifications add transition, energy, lattice, and simulation sections directly at the model root.
- `ParticleModel` is an in-memory grouping for queries and tests. It is not a persisted property; persisting it
  would nest arrays under `model.particles.particles`.
- `ModelDefinition.Empty` is the default for a project with `"model": {}`: no particles or sets, and
  `StructureModel.Default` (P1, `a=b=c=1 Å`, all angles 90°, no sites or dummies, name `New Structure`). Missing
  model sections load as defaults; the project `schemaVersion` remains 1 because the fields are additive and the
  model shape is still pre-release. Use optional init properties or a parameterless factory so
  `System.Text.Json` can construct the default model from `{}`.
- `ProjectJsonContext`, `ProjectJson`, `ProjectSchema`, and `ProjectValidator` are extended for the new sections.
  The generated manifest/schema is the cross-language contract; `project-minimal.mocprj` and
  `samples/blank/blank.mocprj` must continue to load unchanged.

#### Persisted JSON mapping

- `Fractional3` is written as a three-number array `[a, b, c]` and read as exactly three finite numbers. It is not
  serialized as `{ "a": …, "b": …, "c": … }`.
- `AxisSetting`, `OriginChoice`, and `SiteStability` are written as camelCase strings through
  `CamelCaseEnumJsonConverter<T>`; no default numeric enum representation.
- `Particle.IsVoid` is a computed property marked `[JsonIgnore]`; it is never written or read.
- `ParticleId.Void` and `ParticleSetId.Empty` are reserved identifiers; authored objects must not use them.
- Canonical model JSON sorts `Particles`, `ParticleSets`, `Sites`, and `DummyPositions` by stable ID.
  `ParticleSet.ParticleIds` keeps its authored order because the first particle is the default occupation.
  `ProjectHasher.Compute` hashes this canonical shape, so shuffling authored arrays must not change the model hash.
- `ParticleSets` array order inside `ModelDefinition` is not semantic; only `ParticleSet.ParticleIds` order is.

#### Project envelope symmetry metadata

```csharp
public sealed record ProjectSymmetryMetadata(
    string? SpaceGroupDataVersion,
    string? SpaceGroupDataSha256,
    string? SymmetryContractVersion);
```

- `Project` gains `ProjectSymmetryMetadata? Symmetry`; `ProjectDto` gains an optional `symmetry` property.
  `ProjectJsonContext`, the reader/writer, and `ProjectCanonicalizer` include it.
- Missing `symmetry` is `null` and accepted. A present-but-partial object compares only the fields it contains.
- `ProjectHasher.ComputeDocument` includes the metadata; `ProjectHasher.Compute` hashes only the model section.
- `Mocassin.Core` stores and serializes the metadata but never reads the embedded catalogue.
  `Mocassin.Packages.Projects.ProjectValidationService` compares it with
  `SymmetryVersionInfo.FromCatalog(SpaceGroupCatalog.Default)` and emits `PROJ034` when a present value differs.

### 2. Particle model

```csharp
public sealed record Particle(
    ParticleId Id, string Name, string Symbol, ChargeElementary Charge, bool IsVacancy);

public sealed record ParticleSet(
    ParticleSetId Id, string Name, ImmutableArray<ParticleId> ParticleIds);
```

- The **void particle** is implicit, reserved, and not stored in `Particles`. It has the reserved `ParticleId.Void`,
  symbol `∅`, charge 0, and `IsVacancy = false`; `IsVoid` is computed. Compiled index 0 is assigned by the
  compiler, not the model.
- The **empty particle set** is implicit and reserved for internal use.
- An authored particle or particle set that reuses `ParticleId.Void` or `ParticleSetId.Empty` is `PAR010` error.
- `Particle.Symbol` is a short string used as a mass-conservation proxy. Species with the same symbol may exchange
  without violating mass conservation. The recommended v1 pattern is `^[A-Z][A-Za-z0-9+\-()]{0,10}$`; a mismatch is
  `PAR008` warning, not an error, so scientific labels remain usable.
- `IsVacancy` marks pseudo-particles that represent empty states. Validation warns if a vacancy and its default
  occupation both have non-zero charge (`PAR004`, emitted by the package validation service because it needs the
  default occupation).
- Particle names are unique case-insensitively; symbols need not be unique. Up to 63 custom particles; the 64th slot
  is void.
- `ParticleSet.ParticleIds` order is semantic: the first particle is the default occupation of a stable site. The
  containing array order is not semantic.
- Particle sets may not contain the void; unstable sites implicitly default to void. Names are unique
  case-insensitively; empty or duplicate names are `PAR011`; repeated IDs inside one set are `PAR012`.
- Two authored sets with the same ordered `ParticleIds` are allowed but warn `PAR009` (usually an editing mistake);
  they are not merged.
- Particle sets are immutable; editing produces a new set and revalidates references.

### 3. Structure model

```csharp
public sealed record StructureModel(
    string Name,
    SpaceGroupRef SpaceGroup,
    CellParameters Cell,
    ImmutableArray<CellSite> Sites,
    ImmutableArray<CellDummyPosition> DummyPositions);

public sealed record SpaceGroupRef(int Number, AxisSetting Axis, OriginChoice Origin);

public sealed record CellParameters(
    LengthAngstrom A, LengthAngstrom B, LengthAngstrom C,
    AngleDegrees Alpha, AngleDegrees Beta, AngleDegrees Gamma);

public sealed record CellSite(
    CellSiteId Id, string Name, Fractional3 Fractional,
    ParticleSetId ParticleSetId, SiteStability Stability);

public sealed record CellDummyPosition(CellDummyPositionId Id, string Name, Fractional3 Fractional);
```

All types in this block live in `Mocassin.Core`. `SpaceGroupRef` is the persisted reference; the resolved
`SpaceGroupSetting`, `StructurePreview`, and catalogue-dependent validation are Symmetry services.

- `StructureModel.Name` is persisted as `structure.name`; `New Structure` is the new-project/UI default (the original
  default was `Unnamed`). Empty or whitespace-only is `STR013`.
- `SiteStability` is `Stable` or `Unstable`; JSON is `"stability": "stable"` or `"unstable"`.
- `CellDummyPositionId` is a typed ID like the other persisted object IDs and reuses the generic converter.
- At most 1000 reference sites; more is `STR012`. This preserves the original `BasePositionCount` limit.
- Reference positions must be inside $[0,1)$ before trimming. A component within `FractionalTrimTolerance` (1e-10)
  of 0 or 1 is snapped and wrapped to the equivalent canonical value; outside the tolerance is `STR004`, not silent
  wrapping.
- Stable sites require a particle set. Unstable sites also require a set (the transition-state occupation options),
  but their default occupation is void. `ParticleSetId.Empty` or the default value emits `STR006`; an unresolvable
  ID is `PROJ010`.
- The space group is selected from the catalogue by `(number, axis, origin)`. Hermann–Mauguin, Hall, crystal system,
  operations, and the data version are derived and never stored.
- Reference positions remain `Fractional3` doubles in the project; Symmetry converts them to the exact
  $24 \times 10^{12}$ grid for P1 expansion, overlap detection, and canonical ordering.
- Cell parameters are validated against the crystal system. The UI may lock dependent fields; the API rejects
  inconsistent values with `STR003` and never silently overwrites input.
- Dummy positions are visual helpers, may coincide with sites, are excluded from compilation, and have unique
  case-insensitive names; empty or duplicate names are `STR015`.

### 4. Derived structure data (preview, not compiled)

```csharp
public sealed record StructurePreview(
    ImmutableArray<ExpandedSite> PositionList,
    UnitCellVectorEncoder Encoder,
    ImmutableArray<Cartesian3> CartesianPositions,
    double CellVolumeAngstrom3,
    ImmutableArray<SiteOrbitInfo> Orbits,
    int CellCountA, int CellCountB, int CellCountC);
```

`StructurePreview` and `UnitCellVectorEncoder` are Symmetry types. A Symmetry service builds the preview from a Core
`StructureModel` and the requested cell counts $(A, B, C)$; the Core model never holds a preview, a resolved setting,
or supercell dimensions.

- `PositionList` is the canonical P1 expansion in ascending P order. `ExpandedSite` exposes the P index and its
  `Vector4I` encoding; `Encoder` owns the fractional ↔ `Vector4I` mapping and the linear-index check.
- The preview takes the requested cell counts from its caller and rejects a structure whose total supercell product
  $A \cdot B \cdot C \cdot P$ exceeds the signed 32-bit index cap. The counts are echoed so a preview is
  self-describing.
- `structureHash` is `ProjectHasher.ComputeStructure(structure)`: SHA-256 over the canonical structure projection
  (name, space group, cell, sites, dummies) with the same ID sorting as the project hash.
- It is cached by `(structureHash, referenceSiteOrderHash, A, B, C, catalogDataVersion,
  catalogDataSha256, symmetryContractVersion)` and invalidated when any component changes.
  `referenceSiteOrderHash` is a SHA-256 over the authored-order reference sites because
  `ExpandedSite`/`SiteOrbitInfo.ReferenceSiteIndex` indexes the input `StructureModel.Sites` array; equivalent
  structures with reordered sites share `structureHash` but must not return each other's index mapping.
  `StructurePreviewService` accepts an optional `SymmetryVersionInfo` for tests. The cache is service-scoped,
  bounded, and thread-safe.
- The preview service never throws for invalid user data. `TryCreatePreview` returns diagnostics for an invalid
  space-group reference, cell, non-finite coordinate, or index-cap overflow; an invalid structure produces no
  partial preview. Index-cap overflow is `STR014`, checked with `UnitCellVectorEncoder.IsLatticeSizeSupported`
  before allocation.
- `StructurePreviewService` and `StructureValidator` use `StructureSiteReference(CellSiteId Id, Fractional3
  Position)` and an additive `UnitCellVectorEncoder.TryCreate` overload returning `OrbitOverlap(FirstSiteId,
  SecondSiteId, Fractional3 Position)`; the overload emits `STR007` with `ModelPath("cellSite", id)` and related
  paths, so validation never parses message text.
- Determinism is asserted on the canonical P1 list, orbit data, cell vectors, and cell counts. There is no persisted
  preview byte format.
- The UI shows orbit size, multiplicity, fractional/Cartesian coordinates, and stability per site. The preview is
  not the compiled model; compilation produces the authoritative structure.

#### Preview benchmark

`StructurePreviewCeria` and `StructurePreviewBariumZirconate` BenchmarkDotNet cases are added with the sample
structures. Command: `dotnet run -c Release --project src/dotnet/Mocassin.Benchmarks -- --filter
"*StructurePreview*"`. Target mean under 100 ms on the recorded `linux-x64-github-ubuntu-latest-dotnet10` runner
class; results are recorded in `tests/reference/bench/`. Tier: nightly/release; no PR-fast wall-clock assertion.

### 5. Validation rules

| Code | Severity | Rule |
| --- | --- | --- |
| `PAR001` | Error | Particle name empty or duplicate (case-insensitive) |
| `PAR002` | Error | More than 63 custom particles |
| `PAR004` | Warning | Vacancy and default occupation both charged |
| `PAR005` | Error | Particle set empty or contains void |
| `PAR006` | Error | Particle set references an unknown particle |
| `PAR007` | Error | More than 100 particle sets |
| `PAR008` | Warning | Particle symbol empty, too long, or not matching the recommended pattern |
| `PAR009` | Warning | Two authored particle sets have the same ordered particle list |
| `PAR010` | Error | Authored particle or set reuses `ParticleId.Void`/`ParticleSetId.Empty` |
| `PAR011` | Error | Particle-set name empty or duplicate (case-insensitive) |
| `PAR012` | Error | Particle set contains the same particle ID more than once |
| `STR001` | Error | Space-group number outside 1..230 or `(number, axis, origin)` not found |
| `STR002` | Error | Cell length outside 0.1..1000 Å |
| `STR003` | Error | Angles not strictly between 0° and 180°, Gram determinant not positive, condition number above 1e12, or crystal-system constraints fail |
| `STR004` | Error | Reference site outside $[0,1)$ before trim, beyond `FractionalTrimTolerance` |
| `STR005` | Error | Site name empty or duplicate (case-insensitive) |
| `STR006` | Error | Site has no particle set (`ParticleSetId.Empty` or the default value) |
| `STR007` | Error | Two sites occupy the same P1 orbit position |
| `STR009` | Warning | Total P1 positions exceed the 10,000-position performance budget |
| `STR010` | Error | Dummy position has non-finite coordinates or is outside $[0,1)$ before trim |
| `STR012` | Error | More than 1000 reference sites |
| `STR013` | Error | Structure name empty or whitespace-only |
| `STR014` | Error | Requested $A \cdot B \cdot C \cdot P$ exceeds the signed 32-bit linear-index cap |
| `STR015` | Error | Dummy position name empty or duplicate (case-insensitive) |
| `PROJ034` | Warning | Project symmetry metadata differs from the embedded catalogue/contract versions |

- `PAR003` is unused in v1. `ChargeElementary` enforces the −1000..1000 finite range, so an invalid charge is rejected
  by the JSON reader or typed constructor as `PROJ002`.
- `PAR006` no longer mentions deprecated particles: the model has no deprecation state.
- `PAR010` is the reserved-ID rule; the editor rejects reserved IDs before constructing an edit, and the validator
  still checks hand-written JSON and library callers.
- `STR008` and `STR011` are unused in v1 and are deliberately not renumbered. A single-site orbit cannot exceed the
  catalogue group order (maximum 192), and total-position pressure is `STR009`.
- `STR009` is a warning, not the original hard 10,000-position limit. The hard v1 limit is the signed 32-bit
  linear-index cap (`STR014`).
- `STR014` is emitted by the preview service; the encoder's `GetLinearIndex` exception remains a programmer-error
  guard.
- `PROJ034` is a project-level warning that does not block loading; the compiled payload records authoritatively.
- Diagnostic ownership follows the assembly boundary. Core emits `PAR001`, `PAR002`, `PAR005`–`PAR012`, `STR004`,
  `STR005`, `STR006`, `STR010`, `STR012`, `STR013`, `STR015`. `ProjectValidationService` emits `PAR004`. Symmetry
  emits `STR001`, `STR002`, `STR003`, `STR007`, `STR009`, `STR014`. A composed validator runs both and returns one
  sorted list.
- Site-overlap detection uses exact grid coordinates after P1 expansion, not tolerance hash sets. Duplicate detection
  compares the full orbit, not only the seed position. A site whose orbit overlaps another site is an error because
  particle assignment is ambiguous. Validation also computes statistics (orbit sizes, total positions, site counts)
  used by the validation specification.
- Deliberate deviations from the original: out-of-$[0,1)$ beyond tolerance is an error rather than a warning with
  silent wrapping; duplicate site/particle names are errors; duplicate particle sets warn instead of being critical;
  more than 10,000 P1 positions is a warning while the 32-bit cap is the hard limit; the symbol pattern is a warning.
- An unknown `axis`/`origin` enum string is malformed JSON (`PROJ002`), not an unsupported setting. `uniqueAxisA` is a
  known reserved value: the parser accepts it and the validator rejects it with `STR001`, reporting the allowed
  combinations when the catalogue can list them.

### 6. Public API

```csharp
public interface IParticleQuery
{
    ImmutableArray<Particle> Particles { get; }
    Particle VoidParticle { get; }
    Particle? Find(ParticleId id);
    ParticleSet? Find(ParticleSetId id);
}

public interface IStructureQuery
{
    StructureModel Structure { get; }
    CellSite? Find(CellSiteId id);
}

// Mocassin.Symmetry
public interface IStructurePreviewService
{
    SpaceGroupSetting? TryResolve(SpaceGroupRef reference, out ImmutableArray<Diagnostic> diagnostics);
    StructurePreview? TryCreatePreview(
        StructureModel structure, int cellCountA, int cellCountB, int cellCountC,
        out ImmutableArray<Diagnostic> diagnostics);
}

public interface IStructureValidator
{
    ImmutableArray<Diagnostic> Validate(StructureModel structure);
}

public readonly record struct StructureSiteReference(CellSiteId Id, Fractional3 Position);

public sealed record OrbitOverlap(
    CellSiteId FirstSiteId, CellSiteId SecondSiteId, Fractional3 Position);
```

- Core query interfaces are implemented by the immutable `Project` snapshot, not mutable managers.
- `IStructurePreviewService` and `IStructureValidator` are Symmetry services that accept a Core `StructureModel`,
  resolve `SpaceGroupRef`, and return a preview or diagnostics. `Try*` methods do not throw for invalid user data.
- `ProjectStore.LoadBytesCore` uses `ProjectValidationService.Validate` by default so loading returns Core,
  Symmetry, and `PROJ034` diagnostics. `ProjectStore` accepts an injected validator for tests; `ProjectEditor`
  keeps a Core-only default and the UI/CLI pass the composed validator explicitly.
- `ProjectEditor` exposes typed operations (`AddParticle`, `UpdateParticle`, `RemoveParticle`, `AddParticleSet`,
  `UpdateParticleSet`, `RemoveParticleSet`, `SetStructureName`, `SetSpaceGroup`, `SetCellParameters`, `AddCellSite`,
  `UpdateCellSite`, `RemoveCellSite`, `AddDummyPosition`, `UpdateDummyPosition`, `RemoveDummyPosition`). Each takes
  the current `Project`, the new value or typed ID, and returns a `ProjectEditResult`; a failed edit returns the
  unchanged project and diagnostics.
- `Project` exposes public `Particles`, `VoidParticle`, `Structure`, and `Find` query members.

## Interfaces and contracts

- `model.particles`, `model.particleSets`, `model.structure` are the persisted paths; `"model": {}` loads as
  `ModelDefinition.Empty`.
- Fractional positions are `[a,b,c]` arrays; enums are camelCase strings; `isVoid` is never persisted.
- Void and empty-set identifiers are reserved; `IsVoid` is computed.
- Persisted symmetry identity is `(number, axis, origin)` only; HM/Hall/system are derived.
- Three hash entry points: `Compute` (model), `ComputeDocument` (document), `ComputeStructure` (structure, for the
  preview cache).
- Core never references `Mocassin.Symmetry`; Symmetry services compose over Core model types.
- The composed validator order is Core → Symmetry → envelope metadata comparison, returning one stable sorted list.

## Acceptance criteria

- A user can define ceria through the public editing API: 225, $a=5.41$ Å, name "Ceria", Ce at (0,0,0), O at
  (0.25,0.25,0.25), and an unstable O site at (0.5,0.25,0.25).
- The preview shows the correct P1 orbit sizes for each site.
- Overlapping sites are rejected with a `CellSiteId` path to each offending site through the structured
  `OrbitOverlap` result; no message parsing.
- Crystal-system constraints are enforced without silently overwriting user input.
- The structure preview is deterministic and cached by
  `(structureHash, referenceSiteOrderHash, A, B, C, catalogDataVersion, catalogDataSha256,
  symmetryContractVersion)`, and reordering sites on a shared service keeps each preview's
  `ReferenceSiteIndex` mapped to the correct site name/stability and statistics.
- The ceria/BZO preview benchmark case and baseline are recorded with a mean under 100 ms target on the benchmark
  runner class, run in nightly/release.
- A preview request whose $A \cdot B \cdot C \cdot P$ exceeds `int.MaxValue` returns `STR014` and no preview.
- `"model": {}` still loads as `ModelDefinition.Empty`, and the existing minimal/ceria fixtures round-trip.
- JSON round-trips use `[a,b,c]` fractional arrays, camelCase enum strings, and no `isVoid` field.
- A project with `symmetry` metadata parses in Core, is included in the document hash, and is compared by the
  validation service; a mismatch emits `PROJ034`.
- `ProjectStore.LoadBytesCore` returns Core, Symmetry, and `PROJ034` diagnostics through the composed validator.
- Shuffling authored particles, sets, sites, or dummies does not change the canonical model hash.
- All diagnostics are returned by the composed public validation API.
- The generated project schema accepts the structure (including `name`), particles, and optional symmetry fields, and
  fixtures cover present, absent, default-empty, and mismatched metadata.
- Public API files and the ApiCompat baseline are current.

## Test strategy

PR-fast: model envelope, persisted JSON mapping, canonical hash, particle limits, structure name, base positions,
crystal systems, cell validity, site coordinates/overlap, preview, index cap, editing, composition, metadata,
assembly boundary, space-group reference, schema, sample P order. PR-medium: full random property sweeps.
Nightly/release: the `StructurePreview*` benchmark.

| Test | Assertion |
| --- | --- |
| Model envelope | Empty, particle-only, structure-only, and combined models round-trip; `"model": {}` loads as empty |
| Persisted JSON mapping | `[a,b,c]` arrays, camelCase enum strings, no `isVoid`; a hand-written fixture round-trips |
| Canonical model hash | Shuffling particles/sets/sites/dummies does not change `Compute`; `particleIds` order is semantic |
| Particle limits | 63 custom particles accepted; 64 rejected; more than 100 sets rejected |
| Particle names | Empty/duplicate names produce `PAR001`; case-insensitive |
| Void/reserved IDs | Void cannot be added to a set; reserved IDs cannot be authored (`PAR010`); `Find(Void)` returns void |
| Symbol/charge | Mass symbol preserved; out-of-range charge is `PROJ002`; malformed symbol emits `PAR008` |
| Particle sets | Empty/void/unknown members rejected; `PAR011`/`PAR012`; duplicate ordered sets warn `PAR009` |
| Structure name | Empty is `STR013`; default is `New Structure`; round-trips |
| Base positions | 1000 sites accepted; 1001 rejected with `STR012` |
| Crystal systems | Valid/invalid sets for all seven systems, both trigonal descriptions (standard `none`/`hexagonal` and `rhombohedral`), unique-axis B/C; `uniqueAxisA` rejected; standard trigonal-P settings (e.g. 143 and 162) validate and preview without `STR003` |
| Cell determinant | Near-degenerate/ill-conditioned cells rejected; valid cells have `det G > 0` and positive volume |
| Cell vectors | Triclinic regression, hexagonal γ=120°, rhombohedral α=60°, right-handedness |
| Site coordinates | Values within tolerance snap; outside $[0,1)$ beyond tolerance produce `STR004` and are not wrapped |
| Site overlap | Same orbit, special positions, near-boundary cases, exact grid equality, `OrbitOverlap` pairs and paths |
| Site/dummy names and sets | `STR005`, `STR006`, `STR010`, `STR015` |
| Preview | Orbit sizes and Cartesian positions match hand calculations; preview echoes `(A,B,C)` |
| Preview cache | Different `(A,B,C)`, catalogue/contract versions, or authored site order do not share a cache; reordered equivalent sites map `ReferenceSiteIndex` to the correct site name/stability and statistics; invalid input returns diagnostics and no partial preview |
| Determinism | Same structure and cell counts yield identical canonical P-list/orbit/cell data |
| P order | Preview positions are in canonical P order; shuffling input does not change P |
| Index cap | A supercell product above `int.MaxValue` returns `STR014` and no preview |
| Occupancy/budget warnings | `STR009` above 10,000 P1 positions; `PAR004` when vacancy and default occupation are charged |
| Editing | Add/update/remove operations produce a valid project or diagnostics; failed edits leave the project unchanged |
| Composition | `ProjectValidationService` merges Core, Symmetry, and `PROJ034`; the loader uses it by default |
| Project symmetry metadata | Optional object round-trips; document hash changes, model hash does not; missing/partial accepted |
| Assembly boundary | Core has no reference to Symmetry; preview/catalogue validation compose over Core models |
| Space-group reference | `(number, axis, origin)` round-trips; HM/Hall derived; unknown combinations `STR001`; `uniqueAxisA` rejected |
| Symmetry metadata | Matching versions silent; mismatch `PROJ034`; fixtures cover all cases |
| Property tests | Random models round-trip canonically; random site sets match a brute-force overlap/validation oracle |
| Performance | `StructurePreviewCeria`/`StructurePreviewBariumZirconate` record a baseline; mean under 100 ms; nightly/release |
| Sample P order | Ceria and barium-zirconate preview P indices are stable and match the symmetry conventions |

## Dependencies

- Depends on spec-01 (envelope, IDs, units, diagnostics, canonicalization) and spec-02 (catalogue, exact grid, P1
  order, encoder).
- Constrains spec-04 (transition geometries reference `CellSiteId`) and spec-08 (compiled structure).
- Open question: the original `IBuildingBlock` and doping semantics are not part of this specification; the default
  building block is derived in spec-06. No structure-level building block is persisted.
- Open question: the exact `PAR004` ownership (package validation service) is an implementation consequence of the
  assembly boundary, not a scientific decision.

## Risks

| Risk | Mitigation |
| --- | --- |
| JSON shape drifts from the contract | Flat `ModelDefinition`, explicit converters, `[JsonIgnore]`, contract fixtures |
| Existing v1 files stop loading | `ModelDefinition.Empty` defaults and tests for `"model": {}` and existing fixtures |
| Site overlap detection is expensive for large cells | Exact grid orbit dedup and early exit; cache keyed by structure hash, authored site order, and cell counts |
| Crystal-system coupling confuses users | UI locks dependent fields and explains constraints; API rejects inconsistent values |
| Particle symbol semantics are implicit | Document and warn; show mass-conservation groups in the editor |
| Preview diverges from compiled model | Compile from the same symmetry engine and compare in compilation tests |
| Redundant setting fields drift | Persist only `(number, axis, origin)`; derive the rest |
| P-index drift | Golden P-order tests, shuffle invariance, exact grid contract |
| Catalogue/contract mismatch | `PROJ034` from the validation service, no automatic rewrite, compiled payload records actual versions |
| Unreachable diagnostics | Every used code has a positive and negative test; unused codes documented |
| Composed validator bypassed by the loader | `ProjectStore.LoadBytesCore` uses the composed validator by default |
| Preview cache key incomplete | `ComputeStructure` plus catalogue/contract version injection and cache-key tests |
