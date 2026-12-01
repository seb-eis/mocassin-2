# Spec 10 — Job Templates and Supercells

## Purpose

Turn one parameterized model into a reproducible set of simulation jobs and initial lattices. A user must be able to
define a parameter sweep, preview the effective settings and doping counts, and get identical lattices for the same
seed. This specification fixes the job-template records, settings inheritance, deterministic expansion and seeds,
supercell generation with sequential doping and charge compensation, the seed-independent preview, and selection
optimizers.

## Scope

In scope: job template/collection/config records, `JobSettings` inheritance, deterministic job expansion and seed
derivation, supercell generation (base replication, sequential doping, truncation, charge compensation, validation),
the doping report and `DopingInfo`, the shared lattice/job-count preview, selection optimizers, and the `JOB`
diagnostic family.

Out of scope:

- package writing, `.msl` encoding, job payload mapping (spec-11);
- the full `build` command, `--jobs`, parallelism, partial builds, progress (spec-12);
- solver-side lattice decode and runtime pool construction (specs 13–14);
- GUI editors and partial-build orchestration;
- new physics or a second lattice generator.

The build-time chain starts from the parameterized model (`CompiledModel` + applied values + parameterization
signature), not project JSON. Job expansion needs the project and the compiled model, not the parameterization values;
lattice generation is deliberately parameterization-independent. The lattice request hash therefore excludes
parameterization values, so changing energies or frequencies does not change a lattice for the same job coordinates.

### Original reference

`ProjectJobSetTemplate` contained KMC and MMC job package descriptions. `JobPackageData` held an RNG seed,
`JobCountPerConfig`, selection optimizers, a simulation reference, a base job description, and per-config overrides.
`JobConfigData` stored all numeric fields as strings so empty meant inherit: execution flags, target MCSP, time limit,
temperature, minimal success rate, lattice configuration (size A/B/C + doping values), and an instruction string. KMC
configs added pre-run MCSP, electric field modulus, normalization energy, and max attempt frequency; MMC configs added
break tolerance/sample length/interval/result sample.

`JobPackageDataProvider` seeded a `PcgRandom32` from the collection or simulation seed, then for each config created
`jobCount` duplicates with 16 random bytes for RNG state/increment. Doping fractions were applied in priority order,
each to the remaining particles; integer truncation was adjusted downward until the dependent exchange could be
expressed as an integer. The original capped a package at 99,999 jobs. Selection optimizers removed a particle at a
reference site from the KMC start pool.

## Design

### 1. Job template model

```csharp
public sealed record JobTemplate(
    JobTemplateId Id, string Name, ImmutableArray<JobCollection> Collections);

public sealed record JobCollection(
    JobCollectionId Id,
    string Name,
    SimulationId SimulationId,
    JobSettings BaseSettings,
    int? JobCountPerConfig,
    string? RngSeed,
    ImmutableArray<SelectionOptimizer> Optimizers,
    ImmutableArray<JobConfig> Configs);

public sealed record JobConfig(
    JobConfigId Id,
    string Name,
    JobSettings? Overrides,
    LatticeRequest Lattice,
    ImmutableArray<DopingValue> Dopings);

public sealed record LatticeRequest(int A, int B, int C);
public sealed record DopingValue(DopingId DopingId, double Fraction);
public sealed record SelectionOptimizer(CellSiteId SiteId, ParticleId ParticleId);
```

- `JobSettings` is a partial record with nullable fields; `null` means inherit.
- Inheritance order: simulation defaults → collection `BaseSettings` → config `Overrides` → duplicate job
  (seed only).
- `JobCountPerConfig` overrides the simulation's default job count.
- `RngSeed` is optional; if absent, derive from the project/job seed.
- Config names are unique within a collection; collection names unique within a template.

### 2. Job expansion

```csharp
public sealed record JobDescriptor(
    int JobId, int CollectionIndex, int ConfigIndex, int JobIndex,
    string CollectionName, string ConfigName,
    SimulationId SimulationId, int SimulationIndex, SimulationKind Kind,
    bool UseDualDofCorrection,
    ResolvedJobSettings Settings,
    LatticeRequest Lattice,
    ImmutableArray<DopingValue> Dopings,
    ImmutableArray<SelectionOptimizer> Optimizers,
    ImmutableArray<byte> Seed);

public sealed record GeneratedLattice(
    int SizeA, int SizeB, int SizeC, int PositionCount,
    ImmutableArray<byte> Particles, DopingReport Report, string DopingInfo);
```

- Expand collections in order, configs in order, duplicates in ascending `JobIndex`.
- `JobId` is 1-based and deterministic; it is the solver's `--job` argument. `JobIndex` is the 0-based duplicate index
  within a config.
- The package writer wraps a `JobDescriptor` plus its `GeneratedLattice` into a `JobPackage` and maps the lattice to
  the serialized `InitialLattice` DTO.
- `UseDualDofCorrection` is set by the compiler/optimizer stage for KMC jobs; it is not a user setting. The compiler
  keeps the original default (every KMC job true); this layer clears it only when the selection optimizer reduces
  **every** environment selection mask, and keeps it when any mask is unchanged (including the mixed case), matching
  the original `JumpSelectionOptimizer.Run` accumulation. `Mocassin.Packages`, which references Contracts, composes
  the `.msl` `SolverJobFlags` word from `Kind`, the authored execution flags, `PreRunMcsp > 0`, and this boolean.
  `Mocassin.Compilation` does not reference Contracts.
- Every configuration is resolved and every count validated before the first descriptor is emitted, so invalid user
  data returns diagnostics and an empty job list instead of a partial expansion.

#### Master seed and job seed

Resolve `seedText` as the first non-empty of: collection `RngSeed`, simulation `RngSeed`, project `masterSeed`. The
project seed is required and is 32 bytes of lowercase hexadecimal. Any seed text that is exactly 64 lowercase hex
characters is decoded; every other explicit seed text is UTF-8 hashed with
`SHA-256("mocassin/seed-text/v1" || UTF8(seedText))`. The rule never depends on whether another seed changed. The build
never creates or persists a seed.

$$\text{job\_seed} = \mathrm{SHA256}\big(\text{master}[32] \,\|\, u32_{le}(c) \,\|\, u32_{le}(k) \,\|\, u32_{le}(j) \,\|\, \text{UTF8("mocassin/job/v1")}\big)$$

with collection index $c$, config index $k$, and duplicate index $j$. Fields are fixed-width except the terminal
purpose string, so no length framing is needed. The Rust helper hashes the same byte order; its parameter order is only
a Rust API convenience.

Golden vectors:

- master `000102…1e1f`, indices 0/0/0 →
  `884a9517b16620af2257945215f5552c1f5af0580ed2c911456b1a29a4f54ce7`;
- seed text `ceria-seed-1`, indices 0/0/0 →
  `b6d2d1614b2b819445764523ef5613a47b7712a218e303d1a3d2cdb4f71a5c2e`.

#### Lattice request hash

The projection is parameterization-independent and uses only:

```text
structure_hash = ProjectHasher.ComputeStructure(project.Model.Structure)
particle_hash  = SHA-256(canonical JSON of particles sorted by id and particleSets sorted by id)
lattice_hash   = SHA-256(canonical JSON of occupationExchanges sorted by id and dopings sorted by priority, then id)

lattice_request_hash = SHA-256(
  "mocassin/lattice-request/v1" ||
  structure_hash[32] || particle_hash[32] || lattice_hash[32] ||
  u32_le(A) || u32_le(B) || u32_le(C) ||
  u32_le(doping_count) ||
  for each request doping in ascending resolved priority, then DopingId:
      doping_id[16] (RFC 4122 big-endian) || f64_le(fraction) ||
  u32_le(UTF8_length(space_group_data_version)) || UTF8(space_group_data_version) ||
  space_group_data_sha256[32] ||
  u32_le(UTF8_length(symmetry_contract_version)) || UTF8(symmetry_contract_version))
```

Every `[32]` input is a SHA-256 digest decoded from its canonical lowercase hex form; version strings are UTF-8 with a
`u32_le` length prefix. `ProjectHasher.ComputeParticles` and `ComputeLattice` canonicalize the particle/particle-set
and lattice/doping definitions exactly once. The hash excludes transitions, parameterization values, temperatures, and
other runtime settings.

A synthetic request-hash vector fixes the projection: structure/particle/lattice hashes `00..1f`, `20..3f`, `40..5f`;
`A=B=C=10`; one doping `00112233-4455-6677-8899-aabbccddeeff` at 0.01; space-group data version `2026.1` with digest
`60..7f`; symmetry contract `symmetry-1`. Expected request hash:
`5719de5efea8b57ef6960229bf2248de0da3bb497c2f29507d1742157f878295`.

#### Lattice seed and build-side RNG

$$\text{lattice\_seed} = \mathrm{SHA256}\big(\text{"mocassin/lattice/v1"} \,\|\, \text{job\_seed}[32] \,\|\,
\text{lattice\_request\_hash}[32]\big)$$

The build-side sampler is a deterministic SHA-256 counter DRBG:

```text
block_i   = SHA-256("mocassin/lattice-rng/v1" || lattice_seed[32] || u64_le(counter++))
next_u64  = little_endian_u64(block_i[0..8])
```

`NextBounded(upper)` uses Lemire's 64-bit multiply-and-reject method with a 128-bit intermediate; the implementation is
normative and has no platform-dependent path. Sampling without replacement is a Fisher–Yates shuffle over the
candidate list sorted by ascending linear position: for $i = 0 \ldots k-1$, $j = i + NextBounded(n-i)$, then swap $i$
and $j$. Reservoir sampling is not used. This is a build-side stream only; the solver's ChaCha12 stream is unchanged,
and no new dependency is introduced.

Golden vectors: with the job seed above and `lattice_request_hash` set to 32 zero bytes, the lattice seed is
`7f601350f114b61ba560fa983218cfd41e41df83953072ff415eafa21adbf394`; for a ten-element candidate list and $k = 3$,
the selected indices are `[1, 7, 2]`. With the synthetic request hash above and the custom job seed, the lattice seed
is `a497141d26d005eb5caa17025b3c1e3564f31f8d46518a7a36d311623be464d2`. The same job descriptor always produces the
same lattice.

### 3. Supercell generation

Inputs: base structure, particle sets, occupation exchanges/dopings, lattice size, doping fractions, seed.

1. Build the base lattice: replicate the unit cell $A \times B \times C$; stable site default = first particle of its
   set; unstable site default = void.
2. For each doping in ascending priority, applied to the **current** lattice after all higher-priority dopings:
   1. Resolve the primary exchange: site, source particle, target particle.
   2. $available =$ count of source particles on the exchanged site in the current lattice.
   3. $requested = \lfloor fraction \times available\rfloor$ using a finite fraction; reject NaN/infinity as `JOB005`.
   4. If $available = 0$ or $requested = 0$, apply zero and record `JOB010` only when the requested fraction was
      positive and no source particle exists. This is not a `JOB012` failure because no compensation was required by a
      nonzero primary application.
   5. If charge compensation is active and $requested > 0$:
      - $\Delta q_p = q_{target,p} - q_{source,p}$ and $\Delta q_d = q_{target,d} - q_{source,d}$;
      - required ratio $ratio = -\Delta q_p / \Delta q_d$; the model guarantees nonzero opposite-sign deltas;
      - for $n_p$ from $requested$ downward to 1, compute $n_d^{real} = n_p \cdot ratio$; accept the first $n_p$ where
        $|n_d^{real} - round(n_d^{real})| \le 1e-6$ and $0 \le round(n_d^{real}) \le dependent\_available$;
      - if no such $n_p$ exists, the lattice is not buildable: emit `JOB012` error and stop. The preview returns
        `null` with the same diagnostic. The tolerance is the named
        `ChargeNeutralityToleranceElementary = 1e-6`, matching the original dependent-count reduction tolerance.
   6. Sample $n_p$ positions uniformly without replacement from the current source positions and replace the source
      with the target. Candidate positions are sorted by linear index before sampling.
   7. If compensation is active, recompute the dependent source positions on the current lattice, then sample $n_d$
      positions and replace. The dependent exchange is always applied after the primary.
   8. Record requested, available, applied primary, applied dependent, and effective fraction.
3. Validate the final lattice:
   - no particle is outside its site's set;
   - unstable sites are void (they are always void in the initial state);
   - doping counts match the report at application time;
   - every applied compensated pair satisfies
     $|n_p \Delta q_p + n_d \Delta q_d| \le 1e-6 \cdot \max(1, n_p+n_d)$; otherwise `JOB012` fails the build;
   - track `hasUncompensatedCharge`, true when an applied doping has compensation off and a nonzero charge delta
     (isovalent/zero-delta dopings excluded);
   - a non-neutral **base** lattice is a model property: reported through `TotalChargeBefore`/`IsChargeNeutral` but
     never triggers `JOB012` or `JOB016` by itself. The model has no base-neutrality invariant, so this layer does not
     invent one;
   - if `hasUncompensatedCharge` and the final lattice is non-neutral, report `JOB016` warning and
     `IsChargeNeutral = false`; this also covers a mixed config with one compensated and one intentionally
     non-compensated charged doping;
   - `JOB012` is only the unrealizable/unbalanced compensated-pair failure above; it is never used for a pre-existing
     base charge.
4. Return the lattice plus a `DopingReport`.

- Same-site dopings are ordinary sequential dopings: after a partial $A \to B$, a later $A \to C$ applies to the
  remaining $A$ particles. There is no "must be the result of the earlier doping" restriction; the remaining-particle
  rule is authoritative. The algorithm does not place dopants in zones or gradients; that limitation is documented.
- Supercell limits: A/B/C 1–256; total positions ≤ 500,000 (warning above 100,000). `JOB019` caps total expanded jobs
  at 99,999 (the original limit).

### 4. Doping report

```csharp
public sealed record DopingReport(
    ImmutableArray<DopingApplication> Applications,
    int TotalPositions, double TotalChargeBefore, double TotalChargeAfter, bool IsChargeNeutral);

public sealed record DopingApplication(
    DopingId DopingId, int Priority,
    int AvailablePrimary, int RequestedPrimary, int AppliedPrimary, int AppliedDependent,
    double EffectiveFraction);
```

- $EffectiveFraction = AvailablePrimary == 0 ? 0.0 : AppliedPrimary / AvailablePrimary$.
- $IsChargeNeutral = |TotalChargeAfter| \le 1e-6 \cdot \max(1, TotalPositions)$. This predicate describes the absolute
  final lattice; a non-neutral base can therefore set it false without any diagnostic. `JOB016` requires both
  `hasUncompensatedCharge` and `IsChargeNeutral == false`.
- The full `DopingReport` is build-time/preview data, not a package field. The package stores the compact `DopingInfo`
  summary, which is sufficient to reconstruct the displayed counts but not the per-site state. The GUI shows the full
  report from the same preview/build service.
- `DopingInfo` is machine-readable and identifies each doping:
  `"v1:{dopingId}:{priority}:{requestedPrimary}:{appliedPrimary}:{appliedDependent}:{effectiveFraction:R}"`, joined by
  `;`, ordered by ascending priority, invariant culture, canonical lowercase hyphenated GUID. A template with no
  doping values has an empty string. A template whose entries all apply zero counts still carries the entries, so "no
  doping configured" and "doping applied zero" remain distinguishable.
- The build fails with `JOB012` if any compensation-requested doping cannot realize a positive pair, or if the applied
  pair itself is not charge-balanced within tolerance. It warns with `JOB011` if the effective fraction differs from
  the requested fraction.

### 5. Lattice and job-count preview

```csharp
public sealed record ParticlePopulation(ParticleId ParticleId, int Count);
public sealed record SitePopulation(CellSiteId SiteId, ImmutableArray<ParticlePopulation> Particles);

public sealed record LatticePreview(
    LatticeRequest Request, ImmutableArray<DopingValue> Dopings,
    DopingReport Report, ImmutableArray<SitePopulation> RemainingPopulations);

public sealed record JobCountPreview(
    SimulationId SimulationId, int DefaultJobCount, int EffectiveJobCount, long TotalJobs);

public interface ILatticePreviewService
{
    LatticePreview? TryCreatePreview(
        Project project, CompiledModel model, LatticeRequest request,
        ImmutableArray<DopingValue> dopings, out ImmutableArray<Diagnostic> diagnostics);

    JobCountPreview? TryCreateJobCountPreview(
        Project project, JobTemplate template, SimulationId simulationId,
        out ImmutableArray<Diagnostic> diagnostics);
}
```

- The service takes the current `Project` and its `CompiledModel`: the project supplies the authored model/hash, the
  compiled model supplies P1 positions, sites, particle indices, and selection masks. A preview never triggers a
  compilation.
- The service and the generator live in `Mocassin.Packages.Jobs`, not `Mocassin.Compilation`. `Compilation` stays a
  pure model compiler with no job-template or supercell knowledge.
- `TryCreatePreview` echoes the requested $(A, B, C)$ and doping list, so a preview cannot be confused with a
  different supercell or fraction set. `Report` is the same `DopingReport` returned by generation.
- `RemainingPopulations` gives the per-site remaining particle counts required by the editor: exclude the implicit
  void particle, include only positive counts, order sites by ascending `CellSiteId` and particles by ascending
  compiled particle index, and retain a doping-targeted site even when its population is empty.
- Unknown dopings, non-finite fractions, fractions outside $[0,1]$, $(A,B,C)$ outside 1–256, and impossible
  compensation return `null` plus diagnostics. A null project, model, or request is a programmer error and throws; all
  project/user-data problems are diagnostics, matching the earlier preview boundary.
- `TryCreateJobCountPreview` is scoped by `simulationId`: `DefaultJobCount` is that simulation's `JobCount`;
  `EffectiveJobCount` is the job total for template collections bound to that simulation after collection/config
  overrides; `TotalJobs` is the whole-template total across all simulations. It does not generate lattices and has no
  separate count-override parameter. An unknown requested or collection simulation is `JOB002`; an effective count
  outside 1–1000 is `JOB008`; either failure returns `null`. A template with invalid lattice requests or doping values
  still produces a complete job-count preview, which pins the no-generation boundary.
- The preview uses the same generator/doping path as the build. A test generates the same request and asserts the
  preview report and the lattice's `DopingReport` are identical. The preview samples with a fixed 32-byte zero seed
  because it exposes only the seed-independent report counts, charges, effective fractions, and populations.
- The preview cache is an LRU bounded to 8 entries and 256 MiB, keyed by `(project model hash, lattice request hash,
  canonical resolved doping list, space-group data version and SHA-256, symmetry contract version)`, and is
  thread-safe. A single preview larger than the byte budget is still returned but not cached. An edit to any key
  component cannot reuse a stale preview.
- The GUI keeps the last successful `CompiledModel` keyed by the project model hash; when the model changes it marks
  the compiled model stale, clears the preview, and either recompiles through the shared compiler with
  cancellation/debounce or disables the preview with a "compile to preview" action. The preview service never
  compiles.

### 6. Selection optimizers

- An optimizer removes a `(site, particle)` start option from the KMC selection pool. It does not remove the particle
  from the lattice; it only prevents it from being selected as a transition start.
- **P1 mapping.** One project optimizer `(siteId, particleId)` expands to one `.msl` optimizer entry for every
  canonical P1 position owned by that site (`CompiledSite.PositionIndices`), using the compiled particle index. Entries
  are sorted by `(position_id, particle_id)`. This removes the particle at every periodic image of the reference site,
  not only the canonical image.
- **Compensation masks and dual DOF.** Start from `CompiledSimulation.Intent.UseDualDofCorrection`. The environment
  set is **every** compiled structure environment, not the active jump collections (those own rules/directions, not
  environments). For each environment $e$:
  - original mask = `e.AllowedParticleMask`;
  - $e$ is *reduced* when at least one optimizer targets a site that owns a P1 position with
    `CompiledPosition.EnvironmentIndex == e` and the optimizer particle is allowed at that position;
  - the compiled model is immutable; no mask is mutated. The predicate is computed per job.
  Clear `UseDualDofCorrection` only when at least one optimizer exists and **every** environment is reduced; keep it
  when no optimizer exists, when any environment is unchanged (including the mixed case), or when the bit was already
  clear. This reproduces the original `isReducedMask |= optimizedMask == originalMask` accumulation. A test with three
  environments covers one, some, and all reduced. MMC always keeps the flag false.
- Optimizers are applied after compilation and before job encoding. A KMC simulation with no selectable start option
  for any of its transitions after optimization is `JOB009` error; MMC ignores optimizers.
- Validation: the site exists and is stable; the particle exists and can occupy the site; no duplicate
  `(site, particle)`; the optimizer does not remove all start options for a required mechanism (`JOB009`). The
  removes-all check uses the compiled jump-count table and each active KMC collection's mobile-particle mask and
  reports `JOB009` only when an optimizer actually removes a selectable start option and no other selectable start
  remains. When the jump table is missing or unsized, or the simulation has no active collection, the plan records the
  precise limitation and does not pretend the check ran.
- The build report shows how many start options each optimizer removed and whether dual-DOF was cleared.

### 7. Job template validation

| Code | Severity | Rule |
| --- | --- | --- |
| `JOB001` | Error | Template has no collections |
| `JOB002` | Error | Collection references an unknown simulation |
| `JOB003` | Error | Collection has no configs |
| `JOB004` | Error | Cell size outside 1–256, or total positions > 500,000 |
| `JOB005` | Error | Doping fraction non-finite or outside [0,1] |
| `JOB006` | Error | Doping reference unknown |
| `JOB007` | Error | Duplicate collection/config name |
| `JOB008` | Error | Job count outside 1–1000 |
| `JOB009` | Error | Optimizer reference invalid or removes every usable start option for a required mechanism |
| `JOB010` | Warning | Requested doping cannot be realized; 0 applied |
| `JOB011` | Warning | Effective doping fraction differs from requested |
| `JOB012` | Error | Compensation pair cannot be realized, or an applied compensated pair is not charge-balanced |
| `JOB013` | Warning | Total jobs exceed 10,000 |
| `JOB014` | Warning | Supercell positions exceed 100,000 |
| `JOB015` | Error | Inherited settings missing a required value or not applicable to the simulation kind |
| `JOB016` | Warning | Final lattice is not charge-neutral because an uncompensated charged doping was applied (including a mixed config) |
| `JOB017` | Error | Duplicate doping reference in a config, or duplicate `(site, particle)` optimizer |
| `JOB018` | Error | Extension id empty/duplicated, config not a JSON object, or an extension bound exceeded |
| `JOB019` | Error | Total expanded jobs exceed 99,999 |
| `JOB020` | Error | Template/collection/config/optimizer/doping count exceeds a structural cap |

Validation ownership is split so `validate` catches project-level problems without a compiled model:

| Owner | Codes | Runs in |
| --- | --- | --- |
| Core `JobTemplateValidator` | `JOB001`–`JOB003`, `JOB005`–`JOB008`, `JOB009` (reference check only), `JOB015`, `JOB017`, `JOB018`, `JOB020`; cell-range part of `JOB004` | `ProjectValidator` on load, save, and edit; also inside build validation |
| Packages `JobTemplateValidationStage` (`IValidationStage`) | total-position part of `JOB004`, `JOB009` removes-all check, `JOB010`–`JOB014`, `JOB016`, `JOB019` | validation `Build` stage when a compiled model is supplied |

Duplicate `(site, particle)` optimizers are owned only by `JOB017`; `JOB009` does not duplicate that rule.

### 8. Build-stage validation

`ValidationContext` carries an optional `CompiledModel? CompiledModel` property (additive; defaults to null). The
`JobTemplateValidationStage` is the job-template `IValidationStage` (`Stage = Build`); it delegates to the Core
validator first, then runs the compiled-bound checks. It runs only when `RunBuildStage` is true, the context carries a
compiled model, and earlier stages have no error.

- `validate` keeps `RunBuildStage = false`; it still runs the Core `JobTemplateValidator` through `ProjectValidator`,
  so structural `JOB` errors appear without a compile. The compiled-bound stage owns `JOB013` and `JOB019`, so
  `validate` reports them only through `build`/`build --preview`, while the Core validator keeps the structural caps.
- `mocassin build --preview` compiles the project first, then calls the validation pipeline with the compiled model,
  `RunBuildStage = true`, and the stage registered. The full `build` command reuses the same pipeline wiring and
  appends its package/build stages.
- Build stages are recorded as skipped, not run, when `RunBuildStage` is false or the compiled model is absent.
- `JOB001`–`JOB020` are registered in the diagnostic catalogue; the earlier validation specification does not stub
  them.

### 9. Job settings, inheritance, and persistence

```csharp
public sealed record JobSettings
{
    public double? TemperatureK { get; init; }
    public long? TargetMcsp { get; init; }
    public int? WriteOutCount { get; init; }
    public long? TimeLimitSeconds { get; init; }
    public double? MinSuccessRate { get; init; }
    public ExecutionFlags? Flags { get; init; }
    public string? Instruction { get; init; }

    public long? PreRunMcsp { get; init; }
    public double? ElectricFieldModulusVm { get; init; }
    public Fractional3? ElectricFieldDirection { get; init; }
    public double? NormalizationEnergyEv { get; init; }
    public double? MaxAttemptFrequencyHz { get; init; }

    public double? BreakTolerance { get; init; }
    public long? BreakSampleLengthMcsp { get; init; }
    public long? BreakSampleIntervalMcsp { get; init; }
    public long? ResultSampleMcsp { get; init; }

    public ImmutableArray<JobExtension>? Extensions { get; init; }
}

public sealed record JobExtension(string Id, JsonElement Config);

public sealed record ResolvedJobSettings(
    double TemperatureK, long TargetMcsp, int WriteOutCount, long? TimeLimitSeconds,
    double? MinSuccessRate, ExecutionFlags Flags, string? Instruction,
    long PreRunMcsp, double ElectricFieldModulusVm, Fractional3 ElectricFieldDirection,
    double? NormalizationEnergyEv, double? MaxAttemptFrequencyHz,
    double BreakTolerance, long BreakSampleLengthMcsp, long BreakSampleIntervalMcsp, long ResultSampleMcsp,
    ImmutableArray<JobExtension> Extensions);
```

- Effective settings are resolved from compiled runtime settings (simulation defaults), then collection
  `BaseSettings`, then config `Overrides`. A duplicate job changes only its seed, never its settings.
  `JobCollection.JobCountPerConfig` is `int?`; null inherits `Simulation.JobCount`.
- KMC-only overrides on an MMC collection (or vice versa) are `JOB015` errors. Effective values are validated against
  the simulation ranges before expansion.
- `Extensions` is a nullable, ordered array of `{id, config}` objects, serialized inside `baseSettings`/`overrides`
  (not as a config sibling). Null inherits; a non-null array **replaces** the inherited list as a whole. Validate a
  non-empty unique `id` (≤ 64 chars), an object-valued `config` of at most 64 KiB, at most 16 extensions and 256 KiB
  total per effective settings list. Preserve the config as canonical JSON (sorted property names, array order and
  number tokens preserved verbatim) so project hashes are deterministic without binary64 rounding. The concrete
  extension schema and semantic validation are owned by the extension/MMCFE specifications; this layer does not invent
  one. Invalid content/bounds are `JOB018`.
- **Hard limits.** At most 100 job templates per project, 100 collections per template, 1,000 configs per collection,
  1,000 dopings per config, 1,000 optimizers per collection, and 99,999 total expanded jobs. `JobId` is a 1-based
  `int` in 1..99,999. Count violations are `JOB020`; total-job overflow is `JOB019`. These bounds make a malformed
  project fail during validation rather than during expansion.
- `JobTemplate`, `JobCollection`, `JobConfig`, `JobSettings`, `LatticeRequest`, `DopingValue`, and
  `SelectionOptimizer` live in `Mocassin.Core.Model.Jobs`; `JobCollectionId` and `JobConfigId` are new typed IDs. The
  project JSON/canonical converter sorts templates by `JobTemplateId`, keeps collections/configs in authored order,
  orders dopings by ascending resolved priority (ties rejected), keeps optimizer arrays in authored order, and sorts
  extensions by `Id`. Empty arrays are omitted on write.
- The project format remains `schemaVersion = 1` (additive pre-release change). The manifest `jobTemplates.itemFields`,
  generated project schema, and project fixtures are updated together.
- `doping_info` is a pre-implementation `.msl` field defined here and written by the package writer. Because `.msl` is
  not implemented yet, this is a contract update without a schema-version bump; no published package is affected and
  no `.msr`/`.mcs` change is made.

### 10. Build-time types and lattice layout

- Build-time `JobDescriptor`, `ResolvedJobSettings`, `GeneratedLattice`, `SupercellGenerator`, `JobTemplateExpander`,
  and `ILatticePreviewService` live in `Mocassin.Packages.Jobs`.
- `JobDescriptor` carries `SimulationId` and the compiled `SimulationIndex`; `Settings` is the resolved, non-nullable
  effective settings. `UseDualDofCorrection` is copied from the compiled simulation intent and may be cleared only by
  the documented optimizer rule.
- `GeneratedLattice` carries the particle byte array, its `DopingReport`, and the canonical `DopingInfo` summary. The
  serialized `InitialLattice` DTO is produced by the package writer from `GeneratedLattice`; it is not a compilation
  type.
- `Mocassin.Compilation` is unchanged: it never sees a job template, doping fraction, optimizer, or lattice request.
  This keeps the `Packages -> Compilation` dependency direction intact.
- A supercell is $A \times B \times C$ compiled P1 cells. The flat particle array uses row-major cell order:

$$index = ((a \cdot B + b) \cdot C + c) \cdot PositionCount + P$$

  with $a$ outermost and $P$ in canonical P1 order; `PositionCount` is the compiled per-unit-cell position count. The
  same layout is used by the preview, the `.msl` lattice DTO, and the Rust reader.
- Stable sites default to the first particle of their authored set; unstable sites default to void index 0. Doping
  replaces particles only within the referenced exchange's site and particle set.
- The applied count is $\lfloor fraction \times available\rfloor$; the compensation search reduces $n_p$ from the
  requested value until the dependent count is an integer within tolerance and fits. Requested, available, applied
  primary, and applied dependent counts are always reported.

### 11. `build --preview` boundary

This layer adds only the preview path: load → validate → compile → parameterize → expand → preview. It never opens,
writes, or replaces a package and never invokes the package writer. Build orchestration owns the full `build` command,
package writing, `--jobs`, `--parallel`, `--force`, partial builds, and progress events, and reuses the same expansion
and preview services. A project with several templates requires `--template`; an ambiguous implicit selection is a
usage error. The human and `build-preview-v1` JSON forms report the template and job counts, each collection's
dual-DOF flag and optimizer target/removed-start counts, and each configuration's lattice size, position count,
requested/applied doping counts, effective fraction, charge before/after, and neutrality. The `build-preview-v1`
report is an interim shape until the full build report is formalised.

## Interfaces and contracts

- `JobTemplate` is project-resident and canonicalized; collections/configs keep authored order, dopings use resolved
  priority, extensions sort by ID, empty arrays are omitted.
- `JobId` is the deterministic 1-based solver argument; `JobIndex` is the 0-based duplicate index.
- Job and lattice seeds are the documented SHA-256 constructions; the lattice request hash excludes
  parameterization values and runtime settings.
- The supercell layout formula is a cross-language contract (preview, package, reader).
- The doping report is preview/build data; only `DopingInfo` is persisted.
- Lattice generation and the preview share one generator; no second implementation exists.
- Selection optimizers map to every P1 image of the target site and never remove lattice particles.
- `JOB` codes are stable API; structural codes are Core-checkable, compiled-bound codes require the build stage.

## Acceptance criteria

- The ceria KMC sample expands to the expected number of jobs with deterministic IDs.
- For a 10×10×10 ceria cell and 1 % Ce doping, the applied counts and vacancy compensation are correct.
- A requested fraction that cannot be realized is adjusted downward and reported.
- An impossible charge compensation fails with `JOB012`.
- The lattice preview echoes the request, reports requested/applied counts, per-site remaining populations, total
  charge before/after, and neutrality, and matches the generated lattice's report for the same request.
- The preview returns `null` plus diagnostics for an unknown doping, a non-finite or out-of-range fraction, an invalid
  supercell, or impossible compensation; it never returns a partial preview.
- The job-count preview reports the default, effective, and total job counts without generating lattices.
- Same job descriptor + seed produces an identical lattice across runs and operating systems, and the documented
  job-seed/lattice-seed/sampler golden vectors match.
- Changing a simulation-only setting does not change the lattice for the same job.
- A same-site sequential doping applies to the particles remaining after earlier dopings.
- A non-compensated charged lattice (including a mixed compensated/non-compensated config) is permitted with `JOB016`
  when `IsChargeNeutral` is false; an unrealizable/unbalanced compensated pair is `JOB012`. `IsChargeNeutral` uses
  $1e-6 \cdot \max(1, totalPositions)$ and never fails a pre-existing base charge by itself.
- `validate` reports structural `JOB001`–`JOB008`, the `JOB009` reference check, `JOB015`, `JOB017`, `JOB018`, and
  `JOB020` without a compiled model; the `JOB009` removes-all check and the other compiled-bound codes require the
  build stage.
- The 99,999-job cap and the structural count caps fail with `JOB019`/`JOB020`.
- Optimizers remove only start options at every P1 image of the target site, never lattice particles, and clear
  dual-DOF only under the documented all-masks rule.

## Test strategy

Tiers: PR-fast for JSON, expansion, matching, report, preview, validation, optimizers, and limits; PR-medium for
sampling, doping, charge, and property tests; nightly for later writer/reader integration.

| Test | Assertion | Tier |
| --- | --- | --- |
| Project JSON round-trip | Nested templates canonicalize, sort, reject unknown properties, preserve authored IDs/order | PR-fast |
| Persistence hashes | Template/doping/extension edits change the hashes; empty arrays omitted | PR-fast |
| Expansion | Counts/IDs/names match template order and the 99,999 cap | PR-fast |
| Inheritance | Base/config/job overrides, optional job count, extension replacement | PR-fast |
| Seeds | Job-seed/lattice-seed golden vectors; independent index changes change the seed | PR-fast |
| Sampling | Fisher–Yates golden vector; uniform without replacement; deterministic per seed | PR-medium |
| Supercell | Default occupations, replication order, row-major index formula | PR-fast |
| Doping | Counts, truncation, priority order, multiple/same-site sequential dopings | PR-medium |
| Charge | Integer/fractional ratios, 1e-6 tolerance, `JOB016` only with an applied uncompensated charged doping, compensated `JOB012`, pre-existing base charge sets `IsChargeNeutral=false` with no diagnostic | PR-medium |
| Doping report | Available/requested/applied counts, `EffectiveFraction`, `DopingInfo` round-trip, no-doping vs zero-applied | PR-fast |
| Doping property | Random dopings stay within available bounds and are deterministic per seed | PR-medium |
| Lattice preview | Request/doping echo, applied counts, populations, charge, neutrality | PR-fast |
| Preview failure | Unknown doping, non-finite/out-of-range fraction, invalid supercell, impossible compensation → null + diagnostics, no partial preview | PR-fast |
| Preview/build equality | Preview report equals the generated lattice's `DopingReport` | PR-fast |
| Preview cache | Keys separate model, request, doping list, and catalogue/contract versions; 8-entry/256-MiB eviction | PR-fast |
| Job-count preview | Simulation-scoped default/effective counts, whole-template total, overrides, no lattice generation | PR-fast |
| Validation | `validate` catches structural `JOB` errors; `build` catches compiled-bound `JOB` errors | PR-fast |
| Optimizers | Every P1 position removed; lattice unchanged; dual-DOF one/some/all reduction; `JOB009`; duplicate `JOB017` | PR-fast |
| Limits | Collection/config/doping/optimizer/extension caps and `JOB019`/`JOB020` | PR-fast |
| Edge cases | 0 %, 100 %, tiny cell, impossible ratio, NaN/Inf | PR-fast |
| Performance | $10^4$ small jobs expand within a 30 s smoke bound | PR-medium |

The performance test is a non-flaky expansion smoke bound; measured generation wall-clock and peak-memory targets
(< 10 s and < 1 GiB on the reference runner) are deferred to release performance work. The 30 s bound has the same
shared-runner exposure as the 10k compile test; adjust it the same way if it flakes.

## Dependencies

- Depends on spec-06 (dopings, simulations), spec-08 (compiled structure, particle indices, jump tables, intent), and
  spec-09 (parameterized model and applied values).
- Constrains spec-11 (package writer maps `JobDescriptor`/`GeneratedLattice`), spec-12 (full build reuses the
  expansion/preview wiring), spec-13 (lattice layout and seed reproduction), and spec-14 (runtime optimizer pool).
- Depends on [`../adr/0005-statistical-parity-and-rng.md`](../adr/0005-statistical-parity-and-rng.md) for the seed
  tuple order and byte encoding.
- Open question: the `build-preview-v1` report is interim; the full build report is formalised by the build
  specification.
- Open question: doping zones/gradients are not modelled; the sequential remaining-particle model is the documented
  limitation.

## Risks

| Risk | Mitigation |
| --- | --- |
| Charge-compensation rounding surprises users | Preview report; explicit requested vs applied; documented 1e-6 tolerance |
| Fractional/charge-inconsistent dopings | Downward compensation search and neutral-compensated check; non-compensated `JOB016` |
| Multiple/same-site dopings interact unpredictably | Sequential remaining-particle application; preview sequence; property tests |
| Preview and generated lattice diverge | One generator; preview/build equality test |
| Preview cache returns stale data | Key includes project model hash, request, doping list, catalogue/contract versions; bounded LRU |
| Non-deterministic sampling | Golden seeds/vectors; sorted candidates; fixed SHA-256 counter stream |
| Cross-language seed mismatch | Fixed tuple order, byte encoding, golden vectors shared with the reader |
| Memory for huge lattices/jobs | 99,999-job cap, structural caps, lazy streaming, cancellation |
| Optimizer over/under-removal | Explicit P1 image expansion and all-masks dual-DOF test |
