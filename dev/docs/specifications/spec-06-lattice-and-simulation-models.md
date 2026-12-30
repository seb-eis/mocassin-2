# Spec 06 — Lattice and Simulation Models

## Purpose

Complete the user-authored model: describe how supercells are doped and which transitions and settings define each
simulation. This specification fixes occupation exchanges, ordered dopings, the derived default building block, the
KMC/MMC simulation definitions, their defaults and limits, and the model-level validation. These definitions feed job
expansion and supercells (spec-10) and simulation encoding (spec-08).

## Scope

In scope: occupation exchanges, dopings with optional charge compensation, the derived default building block,
`Simulation`/`KineticSimulation`/`MetropolisSimulation`, `SimulationKind`, `ExecutionFlags`, model-level limits and
defaults, and editing/query APIs.

Out of scope:

- lattice generation, doping-fraction application, integer truncation, charge-compensation counts, lattice preview
  (spec-10 owns the single supercell generator and its preview);
- job-template expansion, effective job counts, total-job preview, package encoding (spec-10, spec-11);
- compiled transition rules, rule deduplication, inverse/dependent pairing, conservation filtering (spec-08);
- transition definition and path validation (spec-04);
- energy/interaction model (spec-05);
- GUI editors;
- legacy `.mocprj` lattice/simulation import and persistence of derived previews, building blocks, or effective job
  counts.

### Original reference

Lattice model:

- `IBuildingBlock` — default cell entries (implicitly the first particle of each stable site and void on unstable
  sites).
- `IDoping` — primary and counter doping, building block, priority, `UseCounterDoping`. The original `Priority`
  property is documented as a simultaneous-doping group ID, but the generator orders by `Priority` and applies the
  entries sequentially.
- `IDopingCombination` — dopant, dopable, site, charge delta.
- `FastDopedByteLatticeSource` builds `byte[a,b,c,P]` lattices from a population table; the primary count is
  $floor(fraction \times available)$ and the dependent count is rounded and then reduced until the charge balance holds
  within 1e-6.
- Dopings are applied in ascending priority; each applies to the particles remaining after earlier entries.
- The original counter-doping validator emits a critical warning when the primary and counter charge deltas have the
  same sign; it does not reject the pair.

Simulation model:

- `ISimulation` — custom RNG seed, temperature, target MCSP, `WriteOutCount`, job count, save-run time limit, lower
  success-rate limit.
- `IKineticSimulation` adds pre-run MCSP, electric-field vector/magnitude, normalization energy, and transitions. The
  max attempt frequency is the KMC job-configuration base frequency (spec-10); this model keeps an optional
  simulation-level default for job templates to inherit.
- `IMetropolisSimulation` adds break tolerance, break sample length/interval, result sample MCSP, transitions.
- Original UI defaults: temperature 1000 K, target MCSP 1000, write-out count 100, job count 12, time limit P1Y, KMC
  pre-run 100, field 1e7 V/m along (1,0,0), normalization 0, MMC break tolerance 0, break sample length 1000, break
  sample interval 100, result sample 200.
- Original ranges: temperature 0.1–10,000 K (recommended 100–5000); target MCSP 1–1,000,000 (recommended up to 1000);
  job count 1–1000 (recommended 5–100); write-out count 0–1000 (recommended 5–100); pre-run MCSP −1–1,000,000
  (recommended up to 1000); field modulus 0–`double.MaxValue` (recommended 1e4–1e9 V/m); normalization
  −1–`double.MaxValue` (recommended up to 10); break tolerance 0–1 (recommended up to 0.1); break sample length
  0–100,000 (recommended up to 10,000); break sample interval 1–1000 (recommended up to 100); result sample
  0–1,000,000 (recommended up to 10,000); transition count 0–100 per authored simulation (recommended 1–10; a build
  requires at least one); seed string at most 100 characters; lower success rate 0–`int.MaxValue` (recommended at
  least 10 MCS/s).
- Empty RNG seeds were replaced by a GUID; the new implementation derives them from the project/job seed (ADR 0005).
- Known issues: the default building block is read-only and implicit; duplicate priorities have no defined tie-break;
  doping integer truncation must account for dependent-exchange ratios; charge compensation can reduce the applied
  fraction below the requested value. Spec-10 owns truncation and compensation-count semantics.

## Design

### 1. Model composition and persistence

`ModelDefinition` gains the flat lattice and simulation sections:

```csharp
public sealed record ModelDefinition
{
    // earlier sections omitted
    ImmutableArray<OccupationExchange> OccupationExchanges { get; init; }
    ImmutableArray<Doping> Dopings { get; init; }
    ImmutableArray<Simulation> Simulations { get; init; }
}
```

- Persisted paths: `model.occupationExchanges`, `model.dopings`, `model.simulations`.
- `ModelDefinitionJsonConverter`, the nested `ProjectJsonContext`, `ProjectJson.CanonicalizeModel`, `ProjectValidator`,
  and `ProjectHasher` are extended. Canonical persistence is contract:
  - `CanonicalizeModel` rebuilds and canonicalizes all model sections;
  - `ProjectJsonConverter.Write` and `ProjectStore.SaveAsync` consume the canonical model, so the sections are
    written rather than dropped;
  - `ProjectHasher.Compute` hashes the canonical model, so lattice/simulation edits change the model and document
    hashes;
  - `ProjectEditor.Apply` therefore sees a changed document hash instead of a no-op.
- Empty lattice/simulation arrays are omitted on write, matching optional transition and energy arrays. Missing arrays
  load as empty, and `CanonicalizeModel` treats default arrays as empty. A project created before these sections
  existed keeps its canonical model/document hash; a hash-stability fixture and test prove this.
- `ProjectSchema` needs no change while `schemaVersion` remains 1; it owns only version constants.
- Semantic ordering:
  - `Dopings` are serialized in ascending `Priority`; priorities are unique.
  - `OccupationExchanges` and `Simulations` are sorted by `id`.
  - `ExecutionFlags` are serialized as an array sorted by flag value; `None` is the empty array.
  - `TransitionIds` preserve authored order. The persisted `kineticTransitionIds` and `metropolisTransitionIds`
    arrays preserve that order and are never re-sorted. Assignment order is not physically significant, but it is
    user-visible and must not change silently.
- The project `schemaVersion` remains 1 because the sections are additive and the format is pre-release. The manifest
  `status`/`notes` are updated, generated schema/descriptors/fixtures refreshed, and the first released format resumes
  normal version-bump discipline.
- Defaults: no occupation exchanges, dopings, or simulations; the default building block is derived, not stored; a new
  simulation uses the defaults in §3.
- Lattice previews, job-count previews, effective job counts, and applied-doping reports are derived and never
  persisted.

### 2. Lattice model

```csharp
public sealed record OccupationExchange(
    OccupationExchangeId Id, string Name, CellSiteId SiteId,
    ParticleId SourceParticleId, ParticleId TargetParticleId);

public sealed record Doping(
    DopingId Id, string Name, int Priority,
    OccupationExchangeId PrimaryExchangeId, OccupationExchangeId? DependentExchangeId,
    bool ChargeCompensation);

public sealed record BuildingBlockEntry(CellSiteId SiteId, ParticleId ParticleId);
```

- The default building block is derived, not stored: stable site → first particle of its particle set; unstable site →
  `ParticleId.Void`. It is exposed as `ILatticeQuery.DefaultBuildingBlock` and recomputed from the immutable snapshot.
- `OccupationExchange`:
  - `SiteId` must be an existing stable site;
  - `SourceParticleId` and `TargetParticleId` must be members of the site's particle set;
  - source and target must differ;
  - the exchange is a reusable pool item with no effect until referenced by a doping;
  - the charge delta is `target.charge − source.charge` and is derived, not stored.
- `Doping`:
  - `Priority` is unique and in 0..9999; ties are rejected so application order is deterministic.
  - When `ChargeCompensation` is false, `DependentExchangeId` must be null and the primary exchange may have any charge
    delta, including zero for an isovalent substitution.
  - When true, the dependent exchange is required, both deltas must be non-zero, and they must have opposite signs. The
    integer ratio/realizability is a job-expansion check because it depends on the supercell and fraction.
  - The primary exchange defines the requested fraction; the dependent exchange is applied automatically to maintain
    charge neutrality.
  - Doping and occupation-exchange names are unique case-insensitively within their collection.
- This model validates only the model-level definition; it does not know a fraction or supercell. Spec-10 owns:
  - fraction range and unknown-doping references (`JOB005`/`JOB006`);
  - requested-versus-applied counts, truncation, and compensation ratios (`JOB010`–`JOB012`);
  - the same-site application sequence and effective fraction (`JOB011`);
  - supercell and job-count limits (`JOB004`/`JOB008`/`JOB013`/`JOB014`).
- Deliberate deviations from the original:
  - priorities must be unique (the original allowed duplicate group IDs with dictionary-order tie-breaks);
  - a wrong-sign dependent exchange is an error, not a warning, because the pair cannot compensate charge;
  - occupation-exchange and doping names are unique case-insensitively;
  - the model stores one derived building block instead of a read-only `IBuildingBlock` object;
  - negative normalization energy is rejected; the original treated −1/0 as "no normalization", so the new model uses
    `null` for that state.
- There is no lattice preview here; spec-10 owns the single lattice preview service and shared supercell generator.

### 3. Simulation model

```csharp
public abstract record Simulation
{
    public required SimulationId Id { get; init; }
    public required string Name { get; init; }
    public abstract SimulationKind Kind { get; }
    public double TemperatureK { get; init; } = 1000.0;
    public long TargetMcsp { get; init; } = 1000;
    public int WriteOutCount { get; init; } = 100;
    public long? TimeLimitSeconds { get; init; } = 31_536_000;
    public double? MinSuccessRate { get; init; }
    public int JobCount { get; init; } = 12;
    public string? RngSeed { get; init; }
    public ExecutionFlags Flags { get; init; }
    public string? Instruction { get; init; }
    public ImmutableArray<TransitionRef> TransitionIds { get; init; } = [];
}

public sealed record KineticSimulation : Simulation
{
    public override SimulationKind Kind => SimulationKind.Kmc;
    public long PreRunMcsp { get; init; } = 100;
    public double ElectricFieldModulusVm { get; init; } = 1.0e7;
    public Fractional3 ElectricFieldDirection { get; init; } = new(1.0, 0.0, 0.0);
    public double? NormalizationEnergyEv { get; init; }
    public double? MaxAttemptFrequencyHz { get; init; }
}

public sealed record MetropolisSimulation : Simulation
{
    public override SimulationKind Kind => SimulationKind.Mmc;
    public double BreakTolerance { get; init; }
    public long BreakSampleLengthMcsp { get; init; } = 1000;
    public long BreakSampleIntervalMcsp { get; init; } = 100;
    public long ResultSampleMcsp { get; init; } = 200;
}

[Flags]
public enum ExecutionFlags { None = 0, NoSaving = 1, NoJumpLogging = 2, UseFastExp = 4, Deterministic = 8 }
```

- `Kind` is derived from the concrete record type and is not settable. The persisted DTO carries `kind` so the reader
  can select the concrete type; a `kind` that disagrees with the kind-specific fields is `SIM023`. Switching kind is a
  delete-and-create editor operation with reference checks.
- `TransitionRef` (spec-04) carries `TransitionKind` (`Kinetic`/`Metropolis`) and the referenced ID. The mapping is
  exact: `SimulationKind.Kmc` ↔ `TransitionKind.Kinetic`, `SimulationKind.Mmc` ↔ `TransitionKind.Metropolis`; a
  simulation rejects a reference of the other kind (`SIM002`). The persisted DTO writes only the matching
  `kineticTransitionIds` or `metropolisTransitionIds` array.
- `TransitionIds` is an authored-order array; duplicates of the same `(kind, id)` are rejected (`SIM022`). A simulation
  may reference transitions also used by other simulations.
- `TargetMcsp` is the number of successful steps per mobile particle for the main run.
- `WriteOutCount` is the number of intermediate **main-run** data-out calls for KMC and MMC; 0 writes only the final
  main state. `N > 0` writes up to `N` evenly spaced intermediate main states plus the final state (exactly `N`
  when the run has `N` distinct targets). KMC pre-run checkpoints are written at the normalisation chunks and are
  not controlled by this count (spec-16 §7/§8). It is the original `ISimulation.WriteOutCount` / UI "simulation
  block count", given a precise main-run meaning; for MMC the original saved at every block boundary independently
  of this count (recorded deviation, spec-17 §9).
- `TimeLimitSeconds` is the wall-clock run limit; null means no limit; the default is P1Y (31,536,000 s).
- `MinSuccessRate` is the lower abort rate in MCS/s (the solver defines the abort); null or 0 disables it, and 0
  canonicalizes to null so equivalent settings hash identically. It is deliberately not a fraction.
- `RngSeed` is optional; null or empty means derive from the project/job seed, and empty canonicalizes to null. A
  non-empty seed is preserved verbatim and limited to 100 characters (`SIM020`).
- KMC:
  - `PreRunMcsp` is the relaxation/normalization pre-run; 0 disables it (the original used −1 as the disabled
    sentinel; the new format uses 0 so the field can stay unsigned).
  - `ElectricFieldDirection` is a fractional vector. The package writer converts it to the normalized Cartesian unit
    vector stored in the `.msl` job payload, and the solver consumes that vector. A zero vector with a non-zero modulus
    is invalid (`SIM007`).
  - `NormalizationEnergyEv` null means no normalization (the original default 0); `0.0` is accepted and canonicalizes
    to null; a positive value enables fixed normalization.
  - `MaxAttemptFrequencyHz` null means use the maximum from the transition rules; a positive value is the job's
    attempt-frequency denominator `nu_max`. The model's absolute rule frequencies are not rescaled: the solver
    derives the per-job `dt` denominator and the KMC frequency pre-check factor from `frequency_hz` and this value.
    This is a simulation-level default for the KMC job configuration (the original job `BaseFrequency`); using it for
    the pre-check as well as `dt` is a recorded deviation from the original simulation-maximum pre-check factor
    (spec-16 §12).
- MMC:
  - `BreakTolerance` 0 disables the equilibrium break check.
  - Sample lengths/intervals and the result sample are MCSP counts.
- `Flags` contains `NoSaving`, `NoJumpLogging`, `UseFastExp`, `Deterministic`; the project JSON persists camelCase flag
  names, while the `.msl` job payload uses the `u32` bitmask.
  - `NoSaving` skips `.mcs` state/checkpoint writes.
  - `NoJumpLogging` disables the KMC jump histogram.
  - `UseFastExp` selects the solver's range-reduced cubic-residual approximation instead of libm `exp`; this is a
    recorded deviation from the original `FastExp32RmsError` (spec-15 §8).
  - `Deterministic` selects the canonical RNG-consumption path by disabling the solver's frequency pre-check and any
    optional shortcut that skips or reorders RNG draws. Baseline reproducibility is already guaranteed by ADR 0005;
    this flag changes the trajectory by disabling the pre-check, not the long-time distribution. The default `None`
    leaves the pre-check enabled. It is a new flag with no original counterpart.
  - `KmcSimulation`/`MmcSimulation` are derived from `Kind`, `UsePrerun` from `PreRunMcsp > 0`, and
    `UseDualDofCorrection` is a compiler/optimizer-derived KMC time-stepping flag. They must not appear in the project
    `executionFlags` array (`SIM035`).
  - The `.msl` word is a separate `SolverJobFlags` contract in `Mocassin.Contracts`, not the user-authored
    `ExecutionFlags` enum. `Mocassin.Compilation` does not reference Contracts: the compiler/job builder carries the
    derived intent (`Kind`, `PreRunMcsp`, `UseDualDofCorrection`) on the job descriptor, and `Mocassin.Packages`
    composes the `SolverJobFlags` word when writing the `.msl` payload. The solver reads the resulting bits.
- `Instruction` is an extension/routine instruction (MMCFE). The structured `extensions` configuration is a
  job-template override and is preferred, but the string is preserved for advanced/legacy jobs.
- Defaults: temperature 1000 K; target MCSP 1000; write-out count 100; time limit 31,536,000 s; min success rate null;
  job count 12; KMC pre-run 100; KMC field 1e7 V/m along (1,0,0); KMC normalization null; KMC max attempt frequency
  null; MMC break tolerance 0; MMC break sample length 1000, interval 100, result sample 200.
- Simulation names are unique case-insensitively within the project (`SIM009`).
- Multiple simulations may share transitions; a transition can be active in several simulations.
- `Simulation.JobCount` is the default duplicate count. Job collection may override it, computes the effective count,
  and owns total-job and package limits; this model does not compute effective counts.

### 4. Validation rules

| Owner | Rules |
| --- | --- |
| This model | `LAT001`–`LAT011`, `SIM001`–`SIM037`: definition-level references, ranges, names, kind compatibility, defaults, shape |
| Transition model | `TRN001`–`TRN028`: transition definition and resolved-path validity |
| Validation specification | feasibility: every simulation's transition set is non-empty at build time, zero-mobile checks, cross-domain preconditions |
| Job expansion | `JOB001`–`JOB020`: template structure, fractions, supercell/job limits, same-site application, truncation, charge compensation, extensions, effective counts; structural codes run in `validate`, compiled-bound codes in the build stage |

| Code | Severity | Rule |
| --- | --- | --- |
| `LAT001` | Error | Occupation exchange references an unknown site or particle |
| `LAT002` | Error | Site is unstable |
| `LAT003` | Error | Source particle is not in the site's particle set |
| `LAT004` | Error | Target particle is not in the site's particle set |
| `LAT005` | Error | Source equals target |
| `LAT006` | Error | Doping priority duplicated |
| `LAT007` | Error | Doping references an unknown occupation exchange |
| `LAT008` | Error | Dependent exchange and `ChargeCompensation` disagree |
| `LAT009` | Error | When compensation is on, the dependent exchange does not compensate: a zero delta or same-sign deltas |
| `LAT010` | Error | Doping priority outside 0..9999 |
| `LAT011` | Error | Occupation-exchange or doping name empty or duplicated (case-insensitive) |
| `SIM001` | Error | Simulation references an unknown transition |
| `SIM002` | Error | MMC simulation references a KMC transition (or vice versa) |
| `SIM003` | Warning | Simulation has no transitions; it cannot be built until feasibility passes |
| `SIM004` | Error | Temperature non-finite or outside 0.1–10,000 K |
| `SIM005` | Error | Target MCSP outside 1–1,000,000 |
| `SIM006` | Error | Job count outside 1–1000 |
| `SIM007` | Error | KMC field direction has a non-finite component, or is zero while the modulus is non-zero |
| `SIM008` | Error | KMC pre-run MCSP outside 0–1,000,000 |
| `SIM009` | Error | Simulation name empty, whitespace-only, or duplicated (case-insensitive) |
| `SIM010` | Error | Write-out count outside 0–1000 |
| `SIM011` | Error | Time limit present but not positive |
| `SIM012` | Error | Min success rate negative, non-finite, or above `int.MaxValue` |
| `SIM013` | Error | KMC field modulus negative or non-finite |
| `SIM014` | Error | KMC normalization energy negative or non-finite |
| `SIM015` | Error | KMC max attempt frequency zero, negative, or non-finite |
| `SIM016` | Error | MMC break tolerance non-finite or outside 0–1 |
| `SIM017` | Error | MMC break sample length outside 0–100,000 |
| `SIM018` | Error | MMC break sample interval outside 1–1000 |
| `SIM019` | Error | MMC result sample outside 0–1,000,000 |
| `SIM020` | Error | RNG seed longer than 100 characters |
| `SIM021` | Error | A simulation references more than 100 transitions |
| `SIM022` | Error | A simulation references the same `(kind, id)` transition more than once |
| `SIM023` | Error | `kind`, the kind-specific array/settings, and the concrete record disagree |
| `SIM024` | Warning | Temperature outside the recommended 100–5000 K |
| `SIM025` | Warning | Target MCSP above the recommended 1000 |
| `SIM026` | Warning | Job count outside the recommended 5–100 |
| `SIM027` | Warning | KMC pre-run above the recommended 1000 |
| `SIM028` | Warning | Write-out count outside the recommended 5–100 (0 is allowed) |
| `SIM029` | Warning | KMC field modulus outside the recommended 1e4–1e9 V/m |
| `SIM030` | Warning | MMC break tolerance above the recommended 0.1 |
| `SIM031` | Warning | MMC break sample length above the recommended 10,000 |
| `SIM032` | Warning | MMC break sample interval above the recommended 100 |
| `SIM033` | Warning | MMC result sample above the recommended 10,000 |
| `SIM034` | Warning | KMC normalization energy above the recommended 10 eV |
| `SIM035` | Error | The project execution-flag array contains a duplicate or a derived/compiler-owned flag |
| `SIM036` | Warning | A simulation references 11–100 transitions (recommended 1–10) |
| `SIM037` | Warning | Min success rate positive but below 10 MCS/s |

- `LAT011` replaces an earlier draft's same-site application-order rule. That rule needs counts and a supercell, so it
  is `JOB011`; this model does not duplicate it.
- Original warning-only settings checks become hard errors at the original minimum/maximum, while recommended bands
  remain warnings: a value that cannot be built is an error, and an unusual but buildable value is a warning.
- All numeric range rules treat NaN and infinities as errors; non-finite values are checked before comparisons.
  `ElectricFieldDirection` must contain three finite components.
- The original wrong-sign counter-doping warning becomes `LAT009` error. The interpretation is recorded and tested; it
  is not a silent scientific correction.
- A newly created simulation has no transitions (`SIM003`), matching the original transition-count minimum of 0; the
  validation and job stages block a build until the set is non-empty.
- `Mocassin.Core.Model.Lattice.LatticeModelValidator` owns `LAT001`–`LAT011`.
  `Mocassin.Core.Model.Simulations.SimulationModelValidator` owns `SIM001`–`SIM037`. Both need only the model graph and
  primitive types. `ProjectValidationService` composes them with the existing Core/Symmetry validators.
- Every used code has a positive and negative test; each carries a stable `ModelPath`, a hint, and a help anchor
  documented by the validation specification.

### 5. Editing operations

- Add/update/remove occupation exchanges and dopings.
- Reorder doping priorities with a single operation that renumbers deterministically.
- Add/update/remove simulations; switching kind is delete-and-create with reference checks.
- Assign transitions through a multi-select view model; the editor preserves the user's assignment order.
- Duplicate a simulation with new IDs, the same settings, and a copied authored-order transition list.
- Editing lives in partial `ProjectEditor.Lattice.cs` and `ProjectEditor.Simulations.cs` files so the editor stays
  below the 800-line limit.

### 6. Public API

```csharp
public interface ILatticeQuery
{
    ImmutableArray<OccupationExchange> OccupationExchanges { get; }
    ImmutableArray<Doping> Dopings { get; }
    ImmutableArray<BuildingBlockEntry> DefaultBuildingBlock { get; }

    OccupationExchange? Find(OccupationExchangeId id);
    Doping? Find(DopingId id);
}

public interface ISimulationQuery
{
    ImmutableArray<Simulation> Simulations { get; }
    Simulation? Find(SimulationId id);
}

public interface IProjectQuery :
    IParticleQuery, IStructureQuery, ITransitionQuery, IEnergyQuery, ILatticeQuery, ISimulationQuery { }
```

- `ILatticeQuery` and `ISimulationQuery` are implemented by the immutable `Project` snapshot and added to
  `IProjectQuery`, so compilation, preview, and the GUI consume one same-snapshot object.
- `DefaultBuildingBlock` is derived from the snapshot; invalid or missing sets are reported by the validator rather
  than throwing.
- The lattice preview, job-count preview, applied-doping report, and effective job counts are job-expansion contracts.
  This model deliberately exposes no preview service, avoiding a second truncation/compensation implementation.

## Interfaces and contracts

- Persisted paths: `model.occupationExchanges`, `model.dopings`, `model.simulations`.
- Dopings serialize in ascending priority; priorities unique in 0..9999. Occupation exchanges and simulations sort by
  ID. Execution flags serialize as a sorted camelCase array; `None` is empty.
- Authored-order transition arrays are preserved and never re-sorted.
- Equivalent settings canonicalize before hashing: `minSuccessRate` 0 → null, empty `rngSeed` → null,
  `normalizationEnergyEv` 0.0 → null.
- The project flag enum is user-authored only; `SolverJobFlags` is a separate contracts word composed by the package
  writer from authored flags plus derived intent.
- Field direction is fractional in the project and normalized by the package writer; the solver consumes a unit
  vector.

## Acceptance criteria

- The ceria reduction doping (Ce⁴⁺→Ce³⁺ primary, O²⁻→V_O dependent) validates at the model level: both deltas are
  non-zero and opposite in sign, and the derived building block is exposed.
- An isovalent doping without a dependent exchange validates.
- A dependent exchange with the wrong charge sign is rejected with `LAT009`.
- Doping priorities are unique, in 0..9999, and serialize in ascending order; duplicates are `LAT006`.
- A KMC simulation cannot select an MMC transition, and vice versa (`SIM002`).
- All original simulation settings are represented: temperature, target MCSP, write-out count, time limit, min success
  rate, job count, RNG seed, execution flags, KMC pre-run/field/normalization/max frequency, and MMC break
  tolerance/sample length/interval/result sample.
- New simulations use the documented defaults, and every hard range and recommended band has a diagnostic and a
  boundary test.
- The lattice/simulation sections round-trip through the project JSON context, the canonical model, save, and load;
  dopings preserve priority order and simulations preserve kind-specific settings and authored-order transition arrays.
- Lattice/simulation edits change `Compute` and `ComputeDocument`; no section is dropped by canonicalization, empty
  arrays are omitted, and a pre-existing project keeps its canonical hash.
- The generated project schema accepts the flat lattice/simulation sections and rejects unknown fields; fixtures cover
  empty and populated models.
- Public API files and the ApiCompat baseline are current.

## Test strategy

Tiers: PR-fast for unit/acceptance/contract tests; PR-medium for random property sweeps. Lattice preview and job-count
preview tests belong to job expansion; there is no benchmark target here.

| Test | Assertion | Tier |
| --- | --- | --- |
| Charge delta | Primary/dependent deltas, signs, zero-delta rejection, isovalent acceptance | PR-fast |
| Priority | Unique, 0..9999, ascending serialization, duplicate and out-of-range diagnostics | PR-fast |
| Names | Empty/duplicate occupation-exchange and doping names | PR-fast |
| Building block | Stable site uses the first set particle; unstable site uses void; derived only | PR-fast |
| Compensation shape | Dependent without compensation, compensation without dependent, wrong sign | PR-fast |
| Simulation defaults | Every documented default, including write-out, time limit, field, normalization (0.0 → null), MMC samples | PR-fast |
| Simulation limits | Boundary values for every hard range and recommended band in `SIM004`–`SIM037` | PR-fast |
| Kind compatibility | MMC/KMC mixing, duplicate references, `kind`/record/array disagreement | PR-fast |
| Execution flags | CamelCase names, sorted array, `None` empty, duplicate and derived-bit rejection, `SolverJobFlags` mapping | PR-fast |
| Model envelope | Empty, lattice-only, simulation-only, and combined models round-trip | PR-fast |
| Persistence/hash | Save/load preserves sections; edits change model/document hashes; canonicalization does not drop them; empty arrays omitted; a pre-existing project keeps its hash | PR-fast |
| Canonical equivalence | `minSuccessRate` 0/null, `rngSeed` empty/null, `normalizationEnergyEv` 0.0/null produce the same hashes | PR-fast |
| Schema | Generated schema accepts the sections and rejects unknown fields; empty/populated fixtures | PR-fast |
| Ordering | Doping priority and authored-order transition arrays survive serialization; no silent re-sort | PR-fast |
| Queries | `Project` implements `ILatticeQuery`/`ISimulationQuery`; the default building block matches the model | PR-fast |
| Editing | Reorder/duplicate/remove/switch-kind keeps references valid or reports dependents | PR-fast |
| Diagnostics | Positive/negative case for every `LAT001`–`LAT011` and `SIM001`–`SIM037` code | PR-fast |
| Property tests | Random valid doping/simulation models round-trip canonically and preserve order | PR-medium |
| Samples | Ceria reduction, BZO doping, KMC, and MMC samples validate | PR-fast |

## Dependencies

- Depends on spec-03 (sites, particle sets) and spec-04 (`TransitionRef`, transition kinds).
- Constrains spec-08 (simulation encoding and derived solver intent) and spec-10 (job expansion, truncation,
  compensation counts, effective job counts, total-job limits).
- Depends on [`../adr/0005-statistical-parity-and-rng.md`](../adr/0005-statistical-parity-and-rng.md) for deterministic
  seed derivation.
- Open question: the original simultaneous-doping "group ID" semantics are replaced by sequential ascending-priority
  application with unique priorities. If a future mechanism needs simultaneous groups, it requires a format decision.
- Open question: `MinSuccessRate` units (MCS/s) are fixed here, but the solver's abort implementation is specified by
  spec-16.

## Risks

| Risk | Mitigation |
| --- | --- |
| Canonicalization drops lattice/simulation data | Explicit `CanonicalizeModel` extension, save/load and document-hash tests |
| Defaults or limits drift from the original | Documented defaults/ranges, boundary tests, original-reference table |
| Charge compensation reduces fractions unexpectedly | Job-expansion preview and report; this model validates only sign/zero invariants |
| Multiple dopings on the same site interact | Job expansion applies them in priority order and reports zero/truncated applications; this model rejects only unknown references and duplicate priorities |
| Simulation settings drift from job templates | Single inheritance model; job templates only override; job expansion owns effective counts |
| Field/units confusion | Explicit unit suffixes, fractional direction normalization in the package writer, boundary tests |
| Two lattice generators diverge | No generator here; job expansion owns the single generator and preview |
| Transition-list order changes silently | Authored-order persistence, no canonical re-sort, order-preservation test |
| Manifest/schema shape drifts | Flat DTO fields, manifest status/notes/fixtures, generated-schema freshness check |
