# Spec 09 — Parameterization Templates

## Purpose

Separate model definition (geometry and semantics) from numerical values (interaction energies, site energies, and
attempt frequencies). A user must be able to create a template from a compiled model, edit values, reuse it across
builds, and know when the model has changed enough to invalidate it.

## Scope

In scope: immutable template records, project JSON persistence, canonical ordering, structural validation; factory
creation and description; apply/defaulting/quantization, template-owned site energies, and `ParameterizedModel`; the
`ParameterizationSignatureV1` projection and golden vectors; `PRM001`–`PRM016` diagnostics; diff and rebase
strategies with a report; pure template editing; performance targets.

Out of scope: any in-place mutation of a compiled model, project, or template; `.msl` writing, job expansion,
supercells, doping, state files, solver execution, results; the CLI and build orchestration (library API only — there is
no `parameterize` command); the GUI editor/import/export; any new package/state format; any change to the compiler
beyond making its canonical projection writer reusable.

### Original reference

`ProjectCustomizationTemplate` contained stable/unstable pair energy sets, group energy sets, and kinetic transition
rule sets with attempt frequencies. `PairEnergySetData` held centre/partner position, distance, start/end vectors,
interaction counts, chiral partner index, model index, and pair entries. `GroupEnergySetData` held the group
interaction, centre position, base geometry, extension count, and entries with centre particle + occupation state.
`KineticRuleSetData`/`KineticRuleData` held transition, rule index, flags, start/transition/final states, attempt
frequency, and dependency count. Default frequency was 1e13 Hz. `ModelHash` was `string.GetHashCode()`, randomized on
modern .NET. Site energies could not be edited through a template because they lived in the model/stable
environment; ADR 0020 moves them into the template as `siteEnergies`. Chiral sets were mirrored. A "migration
tool" copied values by geometric/occupation matching and reported the result.

The new design keeps the concepts — stable/unstable pair values, group values, site energies, rule frequencies,
shared chiral values, a migration report — but replaces the random hash, mirrored sets, dense default-filled
tables, duplicated geometry, and string errors with content identities, one value per shared `EnergyId`, sparse
defaults, computed descriptors, and the `PRM` family.

## Design

### 1. Ownership

```text
Core <- Symmetry <- Compilation <- Contracts <- Packages <- Cli
```

| Concern | Home |
| --- | --- |
| Template and value records | `Mocassin.Core.Model` (part of the immutable project aggregate) |
| Project persistence/canonical JSON | `Mocassin.Core.Project` + `Mocassin.Packages.Projects` |
| Structural validation (`PRM004/005/010/013/014`) | `Mocassin.Core.Project.ProjectValidator` |
| Applied values and signature projection | `Mocassin.Contracts.Parameterization` |
| Factory, service, compiled-bound validation, diff/rebase, summaries | `Mocassin.Packages.Parameterization` |
| `PRM` codes/descriptors | `Mocassin.Core.Diagnostics` |

The compiler gains no template/value/diagnostics dependency; its only change is making the canonical
projection writer and quantizer public for Contracts reuse. Contracts may reference Compilation but not Packages or
Results. `ParameterizationValues` contains no compiled-model type. The compiled model remains the only compiled
geometry/rules/encoding truth; the template stores stable IDs, display descriptors, and values.

**Compiler boundary correction.** The compiled energy model contains pair geometries, pair tables, and cluster tables;
it does not compile site energies. This layer resolves the selected template's `siteEnergies` directly onto the
compiled `[position][particle]` background and hands the result to the package writer. The model has no site-energy
section or background (ADR 0020).

### 2. Persistence, versioning, identity

- Site energies are part of the template record; there is no model site-energy section or background.

- A template lives in the `.mocprj` `parameterizations` array; there is no separate file, sidecar, or second
  serialization path in v1. A build selects one template by `ParameterizationId`.
- `ParameterizationId` is a Core typed UUIDv7 assigned at creation, never derived from the model, and preserved by
  rebase so build templates keep working. A user copy gets a new ID; the embedded ceria starter asset is the
  documented exception, copied unchanged (including its project-scoped ID) when a new project is created
  (spec-12).
- Canonical JSON sorts `parameterizations` by `Id.Value`. Within a template, write-time normalization sorts
  sets/entries by stable keys and normalizes `-0.0` to `+0.0`; the serializer is authoritative so `with`-based edits
  cannot bypass it.
- Names are labels compared case-insensitively; duplicates warn (`PRM010`); empty names are `PROJ020`.
- There is no template-level `formatVersion` in v1; the shape is part of the project `schemaVersion`. It is extended
  before the first release, so `schemaVersion` stays 1. After release, any semantic change bumps the schema and adds
  a pure migration; never reinterpret a field.
- **Pre-release clean break for site energies (ADR 0020).** This slice removes `model.siteEnergies` and renames
  `siteEnergyOverrides` to `siteEnergies`. Because no `.mocprj` schema has been released and a pure migration cannot
  create a valid template (its compiled `modelSignature` is unavailable) for an old project with nonzero model site
  energies and no template, there is no v1 migration: `schemaVersion` stays 1, all fixtures/samples are updated, and
  old pre-release files with either old property fail closed as unknown fields.
- JSON exchange uses a project fragment containing only the selected `parameterizations`; it reuses the project schema.
  A standalone template format would need its own manifest entry and ADR.

### 3. Record shape

```csharp
public sealed record ParameterizationTemplate
{
    public ParameterizationId Id { get; init; }
    public string Name { get; init; }
    public string ModelSignature { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
    public ImmutableArray<PairEnergySet> StablePairSets { get; init; }
    public ImmutableArray<PairEnergySet> UnstablePairSets { get; init; }
    public ImmutableArray<GroupEnergySet> GroupSets { get; init; }
    public ImmutableArray<SiteEnergyValue> SiteEnergies { get; init; }
    public ImmutableArray<TransitionRuleSet> TransitionRuleSets { get; init; }
}

public sealed record PairEnergySet(
    string EnergyId, CellSiteId CenterSiteId, CellSiteId PartnerSiteId,
    int DistanceBucketFm, bool IsChiral, ImmutableArray<PairEnergyEntry> Entries);
public sealed record PairEnergyEntry(
    ParticleId CenterParticleId, ParticleId PartnerParticleId,
    [property: JsonPropertyName("energyEv")] EnergyEv Energy);
public sealed record GroupEnergySet(
    string ClusterEnergyId, ClusterId ClusterId, CellSiteId CenterSiteId,
    ImmutableArray<GroupEnergyEntry> Entries);
public sealed record GroupEnergyEntry(
    ImmutableArray<ParticleId> OccupationParticleIds,
    [property: JsonPropertyName("energyEv")] EnergyEv Energy);
public sealed record SiteEnergyValue(
    CellSiteId SiteId, ParticleId ParticleId,
    [property: JsonPropertyName("energyEv")] EnergyEv Energy);
public sealed record TransitionRuleSet(
    TransitionKind TransitionKind, Guid TransitionId, ImmutableArray<RuleFrequencyEntry> Rules);
public sealed record RuleFrequencyEntry(
    string RuleGeometryId, [property: JsonPropertyName("frequencyHz")] FrequencyHz Frequency);
```

- `PairEnergySet` descriptor is display/rebase metadata; identity is `EnergyId`. The descriptor comes from the
  representative geometry whose `GeometryId` equals the shared `EnergyId`; stable tables may contain both
  site-pair directions and P1 multiplicity copies, and the inverse chiral direction is the same set.
  Unstable–stable tables agree on the directed descriptor.
- `GroupEnergySet` identity is `ClusterEnergyId` plus the canonical `OccupationParticleIds` tuple.
- `TransitionRuleSet` identity is `(TransitionKind, TransitionId)`, carried together because kinds may share a GUID.
- `RuleFrequencyEntry` identity is `RuleGeometryId`; the dense `.msl` `rule_id` is never a template identity.
  The compiled identity is abstract: one rule per `(collection, state0)` over transition kind/id, pattern, and
  the state triplet (`mocassin/rule-geometry-id/v2`). Rotational/symmetry-expanded directions sharing that rule
  share its frequency; auto-generated inverse outcomes with a distinct state triplet are individually
  addressable and merge into the existing forward entry when identical. MMC rules are not parameterizable and a
  Metropolis set is ignored with `PRM011`.
- `SiteEnergyValue` identity is `(SiteId, ParticleId)` — per reference site, not per P1 position. Site energies are
  template-owned complete values, not overrides over a model background (ADR 0020); there is no model site-energy
  default.
- `EnergyEv`/`FrequencyHz` are typed units; non-finite values cannot be constructed through the typed API, but range
  and positivity are still validated for JSON/programmatic input.
- `CreatedUtc` is UTC-normalized and excluded from the signature. JSON names `energyEv`/`frequencyHz` are pinned so
  omitting them cannot silently emit `energy`/`frequency`.

#### Sparse values and defaults

Absence means "not parameterized": missing pair/group value → 0 eV; missing rule frequency → the compiled 1e13 Hz;
missing site energy → 0 eV. An explicit 0 eV or 1e13 Hz is a real entry, distinguishing "reviewed and left default"
from "unset"; there is no model site-energy background.

Creation writes one **set header** per compiled pair table, cluster table, and **kinetic** transition collection, with
no value entries. Site-energy headers are not written because the slot space is large and zero is the sparse default;
site energies are flat `(siteId, particleId)` entries. `Describe` enumerates every required slot, including
individual kinetic rules; site energies are not required slots because zero is the legitimate sparse default.
Rule frequencies are kinetic only; `ParameterizationValues.TransitionRuleFrequencies` still has one entry per compiled
rule in rule order (MMC = the compiled default), so the writer and signature have a uniform array.

#### Stable identities and geometry changes

| Value | Identity | Derived from |
| --- | --- | --- |
| Pair value | `EnergyId` | Shared reference-site pair identity: the smallest `GeometryId` among the shell's P1 multiplicity, directions, and reciprocal chiral partner |
| Group value | `ClusterEnergyId` + canonical tuple | Cluster energy ID; tuple in site order as `ParticleId`s |
| Rule frequency | `RuleGeometryId` | Rule geometry ID |
| Site energy | `(SiteId, ParticleId)` | Authored reference site/particle |
| Rule set | `(TransitionKind, TransitionId)` | Compiled collection transition |

- IDs are lowercase 64-hex strings; a malformed or duplicate key is `PRM014`. IDs survive recompilation while
  geometry, particle order, transition semantics, and hash domains are unchanged. Dense indices are never identities.
- A geometry change (site coordinate, cell, cutoff, cluster offsets, chain/state changes, particle insertion that
  shifts compiled indices, catalogue/contract change) changes the model signature; `Apply` rejects the template with
  `PRM001` before ID matching. Rebase is explicit and reported.
- When an ID changes, the old entry is `Removed`, the new slot `Added`, and the value defaults. Values are never
  silently reused across changed geometry; the only cross-ID copying is explicit `NearestGeometry`, and every match is
  reported.
- **Stable symmetry and chiral links.** Every stable pair table (chiral or achiral) is symmetric under particle
  exchange `(p,q) ↔ (q,p)` and stores one value per `EnergyId`; the template stores the smaller
  `(ParticleId, ParticleId)` orientation. No API/JSON/editor field can express independent mirrored values. A
  reciprocal chiral pair shares one `EnergyId`, one table, and one value, and its geometries keep the reciprocal
  `ChiralPartnerGeometryId`; self-inverse reference-site shells are achiral. A same-value mirrored duplicate folds at
  write time; a conflicting duplicate is `PRM014`. If a chiral link changes or breaks, the shared ID changes, the old
  value is removed, and new slots default. `PRM007` is retired and never registered.
- Unstable–stable pairs stay in `UnstablePairSets`, are ordered/asymmetric, use `GeometryId`-based shared reference-site
  identity (the smallest `GeometryId` across P1 multiplicity), have no chiral partner, and are parameterized once.

#### Canonical ordering and JSON

Order: pair sets by `EnergyId` then entries by `(centerParticleId, partnerParticleId)`; group sets by `ClusterEnergyId`
then entries by the occupation GUID sequence; site energies by `(SiteId, ParticleId)`; rule sets by
`(TransitionKind, TransitionId)` then rules by `RuleGeometryId`.

```json
{
  "id": "018f…", "name": "Ceria parameters", "modelSignature": "812a…",
  "createdUtc": "2026-01-01T00:00:00Z",
  "stablePairSets": [{ "energyId": "…", "centerSiteId": "…", "partnerSiteId": "…",
    "distanceBucketFm": 248, "isChiral": false,
    "entries": [{ "centerParticleId": "…", "partnerParticleId": "…", "energyEv": 0.0 }] }],
  "unstablePairSets": [],
  "groupSets": [{ "clusterEnergyId": "…", "clusterId": "…", "centerSiteId": "…",
    "entries": [{ "occupationParticleIds": ["…","…"], "energyEv": 0.48 }] }],
  "siteEnergies": [{ "siteId": "…", "particleId": "…", "energyEv": 0.0 }],
  "transitionRuleSets": [{ "transitionKind": "kinetic", "transitionId": "…",
    "rules": [{ "ruleGeometryId": "…", "frequencyHz": 1.0e13 }] }]
}
```

UTF-8 without BOM, two-space indent, `\n`, invariant numbers, `-0.0` → `0.0`. Template values are not rounded on
save; `Apply` quantizes to 12 decimals. Two templates differing only beyond the 12th decimal therefore have different
document hashes but the same applied values/signature — the signature identifies the effective model, not the text.
Unknown properties are rejected; missing arrays load as empty. The serializer normalizes order/signed zero but does
not throw for out-of-range values; `ProjectValidator` reports those as `PRM` diagnostics so a bad template stays
loadable. The manifest's `parameterizations.itemFields` (with nested fields and `itemAdditionalProperties: false`) is
updated, the generated schema and fixtures are regenerated, and the persisted types are added to the project JSON
context.

#### Compiled-model bindings

Pair table values come from `PairTables[i].Values` row-major; the set descriptor from the representative geometry whose
`PairTableIndex` matches (chiral: the one whose `GeometryId == EnergyId`). Group values come from
`ClusterTables[i].Energies` in occupation order; the descriptor from `ClusterEnergyId`, `ClusterId`, and
`CenterSiteIndex` (the site ID from the compiled site table). Rule frequencies come from
`CompiledTransitionModel.Rules[i].FrequencyHz` with the rule's `RuleGeometryId`; rule sets from the collection's
`TransitionRef`. Particles map through the compiled particle table (index 0 void), sites through the compiled site
table, allowed slots through `CompiledPosition.AllowedParticleMask` (void excluded), and site energies through the
template's own `SiteEnergies`.

#### Editing

`ProjectEditor` gains `AddParameterizationTemplate`, `UpdateParameterizationTemplate`, and
`RemoveParameterizationTemplate`, validated through `ProjectValidator` and returning `ProjectEditResult`.
`ParameterizationTemplateEditor` owns pure template operations (`Rename`, `Set/ClearPairEnergy`,
`Set/ClearGroupEnergy`, `Set/ClearRuleFrequency`, `SetSiteEnergy`, `ClearSiteEnergy`, `ClearValues`);
each returns a new template plus diagnostics and never mutates its input. Bulk fill, import/export, and the filterable
table UI are GUI conveniences built on these operations.

### 4. Creating a template

```csharp
public sealed record ParameterizationTemplateOptions
{
    public required string Name { get; init; }
    public ParameterizationId? Id { get; init; }
    public DateTimeOffset? CreatedUtc { get; init; }
    public static ParameterizationTemplateOptions Default { get; } = new() { Name = "Parameters" };
}

public sealed record TemplateCreationResult(
    ParameterizationTemplate Template, ParameterizationSummary Summary,
    ImmutableArray<Diagnostic> Diagnostics);

public sealed class ParameterizationFactory(TimeProvider? timeProvider = null)
{
    public TemplateCreationResult Create(
        Project project, CompiledModel model, ParameterizationTemplateOptions options);
}
```

The factory is pure and synchronous. It takes the same `Project`/`CompiledModel` pair (the slots are derived from the
compiled model), so its summary equals `Describe(project, model, null)`. It assigns a UUIDv7 (or supplied ID), a UTC
creation time (or supplied value), records `model.ModelSignature`, and creates set headers with empty entries; rule
headers are kinetic only and no site-energy entries are written. It warns on a duplicate name (`PRM010`) but does
not mutate the project.

It partitions pair tables by the centre site's stability, using the representative geometry whose `GeometryId`
equals `EnergyId` for the display descriptor. It validates compiled-model invariants with `InvalidOperationException`
(compiler-owned data): every pair table has **at least one** geometry; all geometries share the centre stability;
stable tables share one unordered site pair and distance bucket (allowing swapped directions), while unstable–stable
tables share the directed site pair; a chiral table has a valid reciprocal partner link and its geometries all carry
`IsChiral`; table lengths are $n^2$; occupation/rule arrays are consistent. A new template applies the same effective
values as an unparameterized build: zero pair/cluster energies, 1e13 Hz, and zero site energies.

### 5. Applying a template

```csharp
public sealed record ParameterizationResult(
    ParameterizedModel? Model, ImmutableArray<Diagnostic> Diagnostics,
    ParameterizationSummary Summary, ParameterizationDiff? Diff)
{ public bool IsSuccess => Model is not null
    && !Diagnostics.Any(static d => d.Severity == DiagnosticSeverity.Error); }

public sealed record ParameterizedModel(
    CompiledModel CompiledModel, ParameterizationValues Values, string Signature)
{ public string ModelSignature => CompiledModel.ModelSignature; }

public interface IParameterizationService
{
    ParameterizationResult Apply(Project project, CompiledModel model,
        ParameterizationTemplate? template = null, ParameterizationOptions? options = null,
        CancellationToken cancellationToken = default);
    ImmutableArray<Diagnostic> Validate(Project project, CompiledModel model,
        ParameterizationTemplate? template = null, ParameterizationOptions? options = null,
        CancellationToken cancellationToken = default);
    ParameterizationSummary Describe(Project project, CompiledModel model,
        ParameterizationTemplate? template = null, CancellationToken cancellationToken = default);
    ParameterizationDiff Diff(Project project, CompiledModel model,
        ParameterizationTemplate? template = null, CancellationToken cancellationToken = default);
    ParameterizationRebaseResult Rebase(Project project, CompiledModel model,
        ParameterizationTemplate template, ParameterizationRebaseOptions options,
        CancellationToken cancellationToken = default);
}

public sealed record ParameterizationOptions
{
    public bool EmitCompletenessWarnings { get; init; } = true;
    public ParameterizationQualityOptions Quality { get; init; } = new();
    public long MaxAppliedValueBytes { get; init; } = ParameterizationLimits.MaxAppliedValueBytes;
    public static ParameterizationOptions Default { get; } = new();
}

public sealed record ParameterizationQualityOptions
{
    public FrequencyHz MinimumPlausibleFrequency { get; init; } = new(1e-3);
    public FrequencyHz MaximumPlausibleFrequency { get; init; } = new(1e18);
    public int IdenticalValueMinimumCount { get; init; } = 20;
    public double IdenticalValueShareThreshold { get; init; } = 0.90;
}
```

`Validate` is a preflight with no dense tables and no signature: it checks signature, IDs, descriptors, ranges, limits,
and completeness, returning diagnostics only (no diff). `Apply` performs the full build and repeats checks
defensively.

`Apply` requires the same project/compiled-model pair; the compiled model does not persist a project hash, so a
mismatch is a caller contract violation, not a user path. A stale template site-energy entry that does not map is
`PRM008` warning and ignored; a structural mismatch that changes the signature is `PRM001` and no model is produced.
Site energies are read only from the supplied template; the project model supplies no site-energy background.

Algorithm:

1. Null template selects the implicit default; non-null is validated as user data. Programmer misuse throws; bad
   template data does not.
2. Compare signatures. On mismatch return `PRM001` with the diff, `Model = null`, and no partial result. Never rebase
   implicitly.
3. Build lookup maps: `EnergyId`→pair table, `ClusterEnergyId`→cluster table, `RuleGeometryId`→rule,
   `ParticleId`→compiled index, `CellSiteId`→site index.
4. Allocate dense tables: pair values $n^2$ per table row-major; group values per table in occupation order; rule
   frequencies per compiled rule in order; site energies $positionCount\times particleCount$ row-major,
   position-major.
5. Fill defaults, then overlay entries. Unknown particles, forbidden particles, or unknown sets are
   `PRM002`/`PRM012` and ignored; unknown rules are `PRM002`; template site energies write the value at every P1
   position owned by the reference site (zero elsewhere), and unknown/forbidden targets are `PRM008`.
6. Validate every effective value: finite energy in −100..100 eV (`PRM004`), finite frequency > 0 that survives the
   12-decimal scaling (`PRM005`), plausible range (`PRM016` warning), resource limits (`PRM013`).
7. Quantize to 12 decimals round-half-away-from-zero and normalize `-0.0`. Quantized values are what the values object
   stores and the writer persists, so re-encoding reproduces the signature.
8. Compute the signature from the model signature and values.
9. Return the parameterized model plus summary and diagnostics; never mutate inputs.

Defaulting/warnings: missing values default as above. For an explicit template, `PRM003` warns once when required
slots are unset and `PRM006` warns when there are no explicit entries; an explicit 0 eV/1e13 Hz suppresses `PRM006` but
not `PRM003` for other slots. The implicit default reports no explicit values but suppresses both. Warnings do not
block a build; signature mismatch, resource-limit errors, and invalid effective values fail. Entries ignored by
`PRM002`/`PRM008`/`PRM011`/`PRM012` do not change applied values or the signature; they appear in diagnostics and the
diff. The signature identifies the effective model, not stale template text.

**Site energies.** Resolve each template `SiteEnergyValue` by site and particle; copy the value to every P1 position
owned by that site. Void and particles outside the allowed mask stay 0 eV. Missing entries stay 0 eV; an explicit
zero entry is stored as zero. The table is dense `[position][particle]` row-major, matching the package field and the
solver's per-position consumption. An unmapped or forbidden entry is `PRM008` warning and ignored; a structural
mismatch is `PRM001`. There is no model background and no override layer: clearing an entry returns it to `0 eV`.
A test pins the applied table equals template entries mapped through site ownership and zero elsewhere.

**Downstream consumption.** Job expansion receives the project and compiled model only; the parameterized model is the
writer's input. The writer stores the parameterization signature as `models.signature`, the compiled signature as the
payload `model_signature`, applied pair/cluster/site values, and each rule's absolute `frequency_hz`; it writes no
relative factor, and package verification/Rust decoding re-encode from those absolute values. Build orchestration
calls `Validate` then `Apply` after compilation. One selected template determines every site energy in a package;
job templates and job configs carry no site-energy override, so varying site energies across jobs requires separate
parameterization templates/build artifacts.

#### Implicit default build

Projects with `parameterizations: []` must remain buildable.

`ParameterizationTemplateDefaults.CreateDefault(modelSignature)` returns an in-memory template with the reserved empty
ID, name `"Default parameters"`, `CreatedUtc = UnixEpoch`, the current signature, and no headers/values. It is never
persisted; `ProjectValidator` rejects a persisted template with the reserved ID (`PRM014`).

`Apply`/`Validate`/`Diff` accept null, meaning all pair/group values 0 eV, kinetic frequencies 1e13 Hz, MMC rules the
compiled default, and all-zero site energies. The default summary reports all slots unset and no explicit values
but suppresses `PRM003`/`PRM006`; it still applies range/limit checks to the effective values and emits no `PRM001`.
An **explicit** empty template emits both warnings. Selection: a build template or `--parameterization` selects one;
with exactly one project template it is used; with none the implicit default; with several and no selection an explicit
error lists the IDs. The default build is still parameterized in the package sense (its signature covers defaults and
the all-zero site energies). `Diff(null)` lists every required slot as added; `Rebase` requires an explicit template.

### 6. Parameterization signature

```csharp
public sealed record ParameterizationValues(
    ImmutableArray<ImmutableArray<double>> PairTables,
    ImmutableArray<ImmutableArray<double>> GroupSets,
    ImmutableArray<double> SiteEnergies,
    ImmutableArray<double> TransitionRuleFrequencies);
```

Do not assert record equality for templates or values (nested arrays compare by reference); compare canonical JSON
bytes, array contents, and signatures.

$$\text{Signature} = \mathrm{SHA256}(\text{"mocassin/parameterization-signature/v1"} \,\|\, 0x00 \,\|\, \text{projection})$$

```text
[ formatVersion: uint64 = 1,
  modelSignature: string,                          // compiled-model signature
  pairTables:      [ [float64 × nParticles²] × pairTableCount ],
  groupSets:       [ [float64 × occupationCount] × clusterTableCount ],
  siteEnergies:    [float64 × (positionCount × particleCount)],
  transitionRules: [float64 × ruleCount] ]
```

- Pair tables are in ascending compiled index, row-major `[center][partner]`, including void; stable/unstable ordering
  is a template/UI concern. Group sets are in ascending cluster-table index in occupation order. Site energies are
  dense `[position][particle]` ascending P, void at column 0. Rule frequencies are in ascending rule index, the
  effective absolute hertz persisted as `jump_rules[].frequency_hz`; no relative factor or job maximum is signed.
- No stable IDs are projected; `modelSignature` cryptographically binds table/rule order and geometry. This also lets
  the Rust reader re-encode from the package payload, which does not persist rule geometry IDs.
- Every float is `float64`, quantized to 12 decimals round-half-away-from-zero, `-0.0` normalized to `+0.0`, NaN/Inf
  rejected; a finite value whose ×1e12 scaling overflows is rejected too. Strings are UTF-8; every field is present;
  arrays use forced canonical headers; domain separation precedes hashing.
- The model payload stores absolute rule frequencies; per-job factors are solver-derived.
- Excluded: template ID, name, creation time, set headers, sparse markers, descriptors, diagnostics, summaries,
  timings, file names, cache state, job/lattice/run settings, temperature, MCSP, field, seeds, solver output.
- Finalizing the `signatures.parameterization` manifest entry moves it from skeleton to final, sets
  `ParameterizationSignatureV1`, and replaces placeholder fields with the six typed fields above (the two placeholder
  pair fields collapse into `pairTables`; the other three become typed arrays). No second signature entry is added.
  The pre-release signature-layout exception covers this; after the first release a field/type change needs a version
  bump and a new ADR.
- `CanonicalProjectionWriter` is public, generalized to `IBufferWriter<byte>`, and reused by Contracts, guaranteeing
  one quantization/header/string implementation. `Compute` streams through an incremental hash; `ComputeProjection`
  remains for golden fixtures; `Quantize` is public so `Apply` uses the same algorithm (storing unquantized values
  would let payload and signature drift).

Relationship to the compiled signature: a value-only change changes the parameterization signature but not the model
signature (templates stay valid). Changing template site energies is value-only. Adding/removing a simulation or its
active set changes both and invalidates templates. Runtime-only setting changes change neither. The package
`models.signature` and state `metadata.modelSignature` are the parameterization signature; the payload
`model_signature` is the compiled signature. Verification re-encodes the same six-field projection from the decoded
payload. Cross-language reproduction is a package-writer/reader acceptance item.

### 7. Validation and diagnostics

| Code | Severity | Emitted by | Rule |
| --- | --- | --- | --- |
| `PRM001` | Error | Packages | Model signature does not match the compiled model |
| `PRM002` | Warning | Packages | Unknown pair/group/rule ID or descriptor disagreement; entry ignored |
| `PRM003` | Warning | Packages | Required pair/group/kinetic-rule slots unset; defaults applied; one diagnostic with counts |
| `PRM004` | Error | Core + Packages | Energy non-finite or outside −100..100 eV |
| `PRM005` | Error | Core + Packages | Frequency non-positive, non-finite, or too large to quantize |
| `PRM006` | Warning | Packages | No explicit entries in an explicit template; suppressed for the implicit default |
| `PRM007` | Reserved | — | Retired; chiral values share one `EnergyId`; never registered or emitted |
| `PRM008` | Warning | Packages | Site-energy entry targets an unknown or forbidden site/particle; ignored |
| `PRM009` | Info | Packages | Rebase report: N copied, M defaulted, K dropped, A ambiguous |
| `PRM010` | Warning | Core | Duplicate template name (case-insensitive) |
| `PRM011` | Warning | Packages | Metropolis rule set present; ignored, MMC default remains |
| `PRM012` | Warning | Packages | Pair/group entry names a forbidden particle; ignored |
| `PRM013` | Error | Core + Packages | Template/apply resource limit exceeded |
| `PRM014` | Error | Core + Packages | Malformed stable ID, duplicate key, or empty template ID |
| `PRM015` | Warning | Packages | Suspiciously uniform non-default values (≥20 entries, ≥90 % identical) |
| `PRM016` | Warning | Packages | Frequency outside the plausible 1e-3..1e18 Hz band but positive and finite |

Structural codes (`PRM004/005/010/013/014`) run in the Core project validator on load/save/edit; `Apply`/`Validate`
also run `ProjectValidator.ValidateTemplate` on a directly supplied template so a malformed key is reported as
`PRM013/014`, not as `PRM002`. The compiled-bound codes need the model or rebase result and run in Packages. The
parameterization catalogue registers every non-retired descriptor and is composed into the default catalogue;
the docs-drift test requires exact set equality with the diagnostics page, and `PRM007` must not appear as a token.

Paths are `ModelPath("parameterization", template.Id.Value, property)`. Set-level properties are the set/name/signature
names; entry-level properties identify the stable key (for example
`stablePairSets/{energyId}/entries/{centerParticleId}/{partnerParticleId}/energyEv`,
`groupSets/{clusterEnergyId}/entries/{occupation}/energyEv`,
`transitionRuleSets/{kind}/{transitionId}/{ruleGeometryId}/frequencyHz`, or
`siteEnergies/{siteId}/{particleId}/energyEv`). `Apply` returns the diff on `PRM001`; `Validate` puts the
mismatch summary in the message. `PRM009` carries rebase counts. Structural site-energy checks are duplicate
`(siteId, particleId)` keys (`PRM014`) and range/non-finite values (`PRM004`); unknown/forbidden targets are the
compiled-bound `PRM008` warning. Site energies are no longer model data, so `ENM014`–`ENM016` are retired and never
emitted (spec-05).

**Build-stage integration.** There is no parameterization validation stage: the validation context has no compiled
model, so such a stage would either recompile or be unable to check compiled-bound codes. The service exposes
`Validate`, and build orchestration calls it after compilation and before `Apply`. Structural checks still run in
`validate`; stale signatures are detected only by `build`/GUI builds. There is no `parameterize` command. The service
is stateless and safe to reuse concurrently.

### 8. Diff and rebase

```csharp
public enum ParameterizationRebaseStrategy { KeepMatching = 0, NearestGeometry = 1, Reset = 2 }

public sealed record ParameterizationRebaseOptions
{
    public ParameterizationRebaseStrategy Strategy { get; init; } = ParameterizationRebaseStrategy.KeepMatching;
    public int NearestDistanceToleranceFm { get; init; } = 100; // 1 fm bucket; 100 fm = 0.001 Å
    public static ParameterizationRebaseOptions Default { get; } = new();
}

public enum ParameterizationValueKind
{
    StablePair = 0, UnstablePair = 1, Group = 2, RuleFrequency = 3, SiteEnergy = 4
}

public sealed record ParameterizationValueKey(
    ParameterizationValueKind Kind, string? SetId, TransitionKind? TransitionKind,
    Guid? TransitionId, string? EntryId, CellSiteId? SiteId, ParticleId? ParticleId);
public sealed record ParameterizationDiffEntry(
    ParameterizationValueKey Key, double? TemplateValue, string? Descriptor);
public sealed record ParameterizationGeometryChange(
    ParameterizationValueKind Kind, ParameterizationValueKey RemovedKey,
    ParameterizationValueKey AddedKey, string Reason);
public sealed record ParameterizationDiff(
    string TemplateModelSignature, string ModelSignature,
    ImmutableArray<ParameterizationDiffEntry> Added,
    ImmutableArray<ParameterizationDiffEntry> Removed,
    ImmutableArray<ParameterizationDiffEntry> Matched,
    ImmutableArray<ParameterizationGeometryChange> GeometryChanges);
public sealed record ParameterizationRebaseReport(
    ParameterizationRebaseStrategy Strategy, ParameterizationDiff Diff,
    int CopiedValues, int DefaultedValues, int DroppedValues,
    int AmbiguousMatches, int DescriptorMatches);
public sealed record ParameterizationRebaseResult(
    ParameterizationTemplate Template, ParameterizationRebaseReport Report,
    ImmutableArray<Diagnostic> Diagnostics);
```

`ParameterizationValueKey` is structured so kind, set, and entry never collide. For pair/group entries `SetId` is the
energy/cluster ID and `EntryId` is the canonical entry key (pair `center/partner` GUIDs; group the comma-joined
occupation GUIDs in site order). For rules, `SetId`/kind/transition identify the set and `EntryId` is the rule geometry
ID. For site energies, site and particle are set. `TemplateValue` is a display-only union (eV or Hz by kind);
`Descriptor` is a short geometry/occupation summary. Tests compare keys by record equality; no delimiter parsing.

The diff compares by stable identity: `Matched` (key exists and descriptor agrees), `Added` (compiled slot without a
template entry), `Removed` (template entry without a slot), and `GeometryChanges` (a removed/added pair sharing a
conservative logical descriptor: same unordered centre/partner sites, or same cluster and centre site; rules are
reported inside their set). Geometry changes are display information and do not authorise copying.

Strategies:

- **`KeepMatching` (default)** copies only exact-ID matches. New slots default, removed entries drop, site energies
  survive only if their `(siteId, particleId)` is still present (cleared entries default to `0 eV`). Safe when a
  catalogue/contract change keeps IDs.
- **`NearestGeometry` (opt-in)** additionally copies removed **pair** entries to a unique added slot with the same
  logical descriptor and acceptable bucket distance. Pair matching requires the same unordered centre/partner sites and
  chiral flag, bucket difference within `NearestDistanceToleranceFm`, the same stable/unstable kind and particle pair,
  and excludes chiral entries; more than one candidate copies nothing and counts as `AmbiguousMatches`. Groups, rules,
  and site energies are exact-ID only; a changed group geometry defaults. A changed chiral link never matches across
  the break.
- **`Reset`** returns the same ID/name with the new signature, new headers, and no values; a genuinely new
  template uses the factory and a new ID.

Guarantees: rebase never mutates inputs; values are never silently reused; ID and `CreatedUtc` are preserved, the
signature updated, and `PRM009` emitted. `CopiedValues` covers exact and nearest copies; `DescriptorMatches` is the
nearest subset; `DefaultedValues` are slots left default; `DroppedValues` are entries with no target; `AmbiguousMatches`
are nearest groups with several candidates. The GUI shows the report before saving; the service does not save.

### 9. Completeness and quality

`ParameterizationSummary` reports stable/unstable pair table counts, admissible and explicitly set pair slots; group
table/slot/value counts; kinetic rule-set/parameterizable-rule/set-frequency counts; site-energy valid-slot and
explicit-entry counts; chiral pair tables; required slots (pair + group + kinetic rule), set/unset/non-default counts;
effective
energy min/max and frequency min/median/max; estimated applied bytes; identical-value share and non-parameterizable
MMC rule-set count; and `HasExplicitValues` (explicit defaults count).

| Signal | Diagnostic | Threshold |
| --- | --- | --- |
| Required values unset | `PRM003` warning | `UnsetValueCount > 0`; one summary |
| No explicit entries | `PRM006` warning | explicit template with no entries; suppressed for the implicit default |
| Implausible frequency | `PRM016` warning | < 1e-3 or > 1e18 Hz but > 0 |
| Metropolis rule set | `PRM011` warning | any Metropolis set |
| Uniform values | `PRM015` warning | ≥20 explicit pair/group values and ≥90 % identical non-default |
| Invalid energy/frequency | `PRM004`/`PRM005` error | range/positivity |
| Resource limit | `PRM013` error | count/string/byte limit |

Required pair slots are distinct unordered particle pairs for every stable table (chiral or achiral), deduplicated
when masks overlap; unstable–stable tables require $|centerMask|\times|partnerMask|$ ordered pairs. Group slots are the
canonical occupation count; kinetic rule
slots are the kinetic rule count; site energies are not required slots. Explicit site entries count as explicit
values for `HasExplicitValues`/`PRM006`. The editor can filter unset/non-zero/chiral/template-edited/changed; this
layer supplies the data.

### 10. Determinism, security, performance

- Canonical JSON: fixed order, sorted sets, invariant formatting, `\n`, UTF-8 no BOM, `-0.0` → `0.0`; tests run under a
  comma-decimal culture.
- Signature: fixed-order arrays, fixed-width integers, float64, 12-decimal quantization, normalized signed zero,
  domain separation, no compression/timestamps/IDs; same inputs give byte-identical output on every platform.
- Apply is single-threaded over immutable tables; no parallel floating-point reduction; dictionary ordering uses
  ordinal comparison and GUID ordering, never `string.GetHashCode()`. Values are quantized before storage.
- `CreatedUtc` uses the injected clock and is excluded from the signature.
- **Limits** (checked before allocation): 256 templates/project; 100,000 pair sets, 100,000 group sets, 100,000 rule
  sets/template; 4,096 pair cells/set (at most 63² non-void entries); 1,000,000 group entries/set, site-energy
  entries/template, and rule entries/set; 2,000,000 total explicit entries; 64-hex stable IDs; 200-character names;
  2 GiB applied values.
  The project file is already bounded at 64 MiB.
- IDs are opaque strings, never paths/filenames/globs/SQL. No template content selects a file or executes code. Counts
  use 64-bit arithmetic checked against `int.MaxValue` and the byte cap; products are overflow-checked. NaN/Inf,
  duplicate keys, unknown properties, and over-limit strings fail closed.
- A focused property/fuzz test feeds structurally valid template JSON through load/validation and asserts no uncaught
  exception, no unbounded allocation, and a diagnostic per rejection. Full parser fuzzing is a release concern.
- Targets (benchmark laptop class): create + summary < 20 ms; apply + signature < 50 ms; template JSON round-trip
  < 100 ms; synthetic 1,000-position/4-particle/100-table/10,000-rule model < 2 s and < 256 MiB; signature throughput
  ≥ 100 MB/s single-threaded streaming.

## Interfaces and contracts

- `parameterizations` is project-resident; IDs are stable across rebase; a build references one ID.
- Site energies are template-owned `siteEnergies` entries keyed by `(siteId, particleId)`; the model has no
  site-energy section, and the implicit default applies all-zero site energies (ADR 0020).
- Sparse entries: absence means default; an explicit default is a real entry.
- Identities are the content hashes from the energy and compilation layers; dense indices are never identities.
- Stable pairs (chiral or achiral) share one `EnergyId`/table/value per reference-site shell and are symmetric under
  particle exchange; mirrored same-value duplicates fold, conflicting ones are `PRM014`; unstable–stable stays ordered.
  Reciprocal chiral pairs remain distinguishable and keep their partner links.
- The parameterization signature is a six-field, values-only, fixed-order MessagePack projection with a domain prefix.
- `PRM` codes are stable API; `PRM007` is retired.
- Structural checks live in Core, compiled-bound checks in the service, build orchestration owns the build adapter.
- No CLI command is added by this layer.

## Acceptance criteria

Creating a template from the ceria compiled model produces exactly the expected reference-site sets/rules: one stable
Ce–O set shared across 12 P1 directed geometries and one unstable set shared across 24 P1 copies (headers equal
compiled tables/collections by ID; kinetic rule counts equal compiled kinetic rules). Applying it to the same model
succeeds and yields the same values; an empty template gives zero pair/group/site values and compiled default
frequencies. A changed model produces a signature mismatch with a useful diff (`PRM001`, null model,
changed/removed/added IDs). Rebase copies unchanged values, defaults new ones, and reports removed ones without
silent reuse; `NearestGeometry` on ceria is unique and non-ambiguous. Stable pair tables are symmetric under particle
exchange for every stable set; reciprocal chiral partners share one `EnergyId` and value, independent A→B/B→A values
are unrepresentable, and self-inverse shells stay achiral. Template site
energies apply to every owned P1 position; clearing returns to `0 eV`; stale/forbidden targets warn (`PRM008`) and
leave other values unchanged; the implicit default applies zero site energies. Missing/zero values produce warnings,
not silent success. Template JSON is canonical and
round-trips including culture, `-0.0`, unknown-field rejection, and additive missing arrays. The parameterization
signature is deterministic, finalized in the manifest, and reproduced by the checked-in projection vector and Python
checker. Untrusted-template limits reject oversized input before allocation.

## Test strategy

Tests use real projects, the real compiler, real project-store files, and real domains; the only doubles are a fixed
clock and, where needed, a deliberately corrupt values object.

| Test | Assertion |
| --- | --- |
| Factory | Headers/IDs and summary counts match the compiled model; reference-site tables partition by centre stability; descriptor from the `GeometryId == EnergyId` representative |
| Apply | Values map to the correct tables; sparse defaults and template site energies exact; quantization and signed zero |
| Signature | Mismatch rejected (`PRM001`); golden projection/signature matches; culture independence; values-only relationship |
| Rebase | Keep/nearest/reset and report; no silent reuse; ambiguous nearest copies nothing; ceria nearest is unique; groups/rules/site energies exact-only |
| Exchange symmetry | Stable tables mirror `(p,q)/(q,p)` for all stable sets; reversed entries apply one shared value; conflicting mirrored entries `PRM014`; unstable–stable ordered |
| Chiral | Shared `EnergyId` and value; reciprocal links preserved (P1/P4mm/Step 11); symmetric table; no independent-value path; link-change fixture drops and defaults; self-inverse shells achiral |
| Site energies | Applied to every owned P1 position, clear returns to zero, implicit default all-zero, invalid/stale target `PRM008`, duplicate key `PRM014`, range `PRM004` |
| Legacy equivalence | Moved ceria/barium-zirconate values reproduce the pre-change dense background and parameterization signature |
| Clean break | Old `model.siteEnergies`/`siteEnergyOverrides` rejected; updated fixtures/samples round-trip |
| Completeness | `PRM003`/`PRM006`/`PRM015`/`PRM016` thresholds; implicit default suppresses the first two |
| Round-trip | Canonical JSON stable; culture/`-0.0`/unknown-field behaviour; additive missing arrays |
| Limits | Oversized counts/strings/values fail with `PRM013`; duplicate/malformed keys `PRM014` |
| Diagnostics | Every `PRM` constant registered once and documented; `PRM007` absent |
| Property | Sparse apply equals dense apply; rebase copies only exact/reported descriptors; apply never mutates; signature invariant under entry order and culture |
| Golden fixtures | Ceria, ceria-KMC, barium zirconate, and chiral P1 projections regenerate with the real compiler and signature |
| Performance | Ceria create/apply targets; synthetic medium case; streaming throughput |

## Dependencies

Depends on spec-08 (`CompiledModel`, signatures, energy/cluster/rule IDs), spec-05 (pair identity, one value per
chiral pair, template-owned site-energy slots), and spec-01 (persistence, canonicalization, typed units). Constrains
spec-10 (job expansion consumes the parameterized model), spec-11 (writer maps values and absolute frequencies),
spec-12 (build calls `Validate` then `Apply`), and spec-13 (reader re-encodes the six-field projection). Depends on
`../adr/0010-canonical-messagepack-signatures.md` for the pre-release signature-layout exception and projection
rules, and `../adr/0020-site-energies-are-parameterization-values.md` for template-owned site energies and the
pre-release clean break.

Open question: a future standalone template file format would need its own manifest entry and ADR. Open question: the
`NearestGeometry` conservative additions (same kind, same particle pair, chiral entries excluded) are recorded
readings; widening them is a behaviour change needing a test and documentation update.

## Risks

| Risk | Mitigation |
| --- | --- |
| Stable IDs change unexpectedly | Content hashes, never list order; assert IDs equal compiled identities; model-signature change invalidates before ID matching |
| Users lose values on model edits | Sparse templates, explicit diff/rebase, exact-ID `KeepMatching`, opt-in unique reported `NearestGeometry`, no automatic rebase |
| Chiral divergence | One `EnergyId` and value per chiral pair; no direction field; `PRM007` retired; link-change tests |
| Template proliferation | Stable ID, case-insensitive names, model signature, rebase preserving identity, one build reference |
| Huge or malicious templates | Limits, 64 MiB project cap, 64-bit checks, 2 GiB value cap, no path/code interpretation, fuzz/property tests |
| Site energies silently wrong | Resolve only validated template entries, map by site/particle, test every owned position and implicit zero default, pin solver consumption |
| Pre-release clean break rejected by old fixtures | Update all fixtures/samples, reject old fields, add equivalence test against pre-change golden values |
| Signature drift between .NET and readers | Values-only fixed-order projection, quantize before storage, domain separation, golden vectors, Python re-encoding, Rust reproduction |
| Two validation homes | Structural in Core, compiled-bound in the service, one `PRM` catalogue and docs-drift test, no second compile |
| Scope creep into CLI/build/GUI | Library-only layer; orchestration owns CLI; the GUI owns the editor/import/export |
