# Spec 05 — Energy Model

## Purpose

Let a user define the interaction model that the compiler samples into pair and cluster tables. The definition is
geometric and symbolic; energy values are supplied later by parameterization templates. This specification fixes
the environment, filter, and cluster model, the site-energy slot/validity semantics, the derived pair-interaction
identity, the cost preview, and the diagnostic set.

## Scope

In scope: stable and unstable interaction environments, cutoff filters, multi-body clusters, site-energy slot
semantics (the numeric values are template-owned by spec-09), cost previews, derived chiral pair identity,
validation, editing, and the public energy query.

Out of scope:

- compiled pair/cluster tables, occupation codes, and canonical indices (spec-08);
- parameterization values, template creation, site-energy storage, and chiral value binding (spec-09);
- the solver energy engine and total-lattice-energy convention (spec-15);
- lattice, doping, and simulation definitions (spec-06);
- the energy, cluster, and site-energy GUI editors;
- emission and consolidated documentation of the cross-domain `ENM018` KMC path warning (spec-07);
- legacy `.mocprj`/`.msl`/`.mcs` compatibility (the clean break stands).

### Original reference

- `IStableEnvironmentInfo`: maximum interaction range, radial filters, and defect (site) energies. Default range
  1.0 Å.
- `IUnstableEnvironment`: one per unstable site, with its own range, filters, pair interactions, and group
  interactions.
- `IInteractionFilter`: centre/partner site, start/end radius, applicability.
- Pair interactions are **auto-sampled** from the environment; users do not add them directly. Each pair has a
  distance, chirality flag, chiral partner, and energy entries.
- `IGroupInteraction`: centre site plus 2–8 surrounding offsets (3–9 positions total), symmetry-reduced
  occupation-state energies. `GroupSize` counts the surrounding positions, not the centre.
- `IDefectEnergy`: site × particle × energy in eV. These are the site energies; the original kept them inside the
  stable environment/model, which is corrected by [ADR 0020](../adr/0020-site-energies-are-parameterization-values.md):
  site energies are interchangeable numerical values owned by parameterization templates.
- Limits: positions per stable environment warn 500 / max 5000; per unstable environment warn 100 / max 1000; group
  permutation count warn 500 / max 5000; pair/group energy −100..100 eV; group size 2..8.
- Known issue: pair interactions between distinct sublattices can require asymmetric `A-B` versus `B-A` values, but the
  original forces them to be symmetry-equivalent. The new model makes chirality explicit while restoring the
  original reference-site shell reduction, P1 multiplicity, and stable particle-exchange symmetry.
- Known issue: the solver's total lattice energy was half the sum of position energies, valid only for pair
  interactions; cluster contributions need a consistent counting convention. The solver must document and test its
  convention (spec-15).

## Design

### 1. Model composition and persistence

`ModelDefinition` gains the flat energy sections:

```csharp
public sealed record ModelDefinition
{
    // particle, structure, transition, lattice, simulation sections omitted
    StableEnvironment StableEnvironment { get; init; }
    ImmutableArray<UnstableEnvironment> UnstableEnvironments { get; init; }
    ImmutableArray<Cluster> Clusters { get; init; }
}
```

- Persisted paths: `model.stableEnvironment`, `model.unstableEnvironments`, `model.clusters`. Site energies are
  template-owned values persisted under `parameterizations[].siteEnergies` (spec-09); the model has no
  `siteEnergies` section and no `SiteEnergySet`/`SiteEnergyEntry` records.
- `ModelDefinitionJsonConverter` reads and writes the energy sections; the `ProjectJsonContext` nested type is
  extended in `Project/ProjectJson.cs`. An old `model.siteEnergies` property is rejected as an unknown model property.
- `ProjectJson.CanonicalizeModel` must:
  - replace a default/absent `StableEnvironment` with `StableEnvironment.Default`;
  - normalize default `ImmutableArray` values to empty arrays;
  - sort `UnstableEnvironments` by `SiteId`, and each environment's filters by `(Start, End, SiteAId, SiteBId)`;
  - sort `Clusters` by `Id`, preserving each `OffsetVectors` definition order.
  `ProjectJsonConverter.Write` already replaces the model with `CanonicalizeModel`, and `ProjectStore.SaveAsync` uses
  that converter, so the sections are persisted rather than dropped.
- `ProjectHasher.Compute` (model hash) and `ComputeDocument` include the model energy sections (and the document
  includes parameterization templates). `ProjectHasher.ComputeEnergy(model)` hashes only the canonical energy
  geometry projection (default environment, unstable environments, clusters). It is the producer for the compiler's
  "energy model hash + structure hash" cache key and is invariant to structure, transition, and template
  site-energy value edits.
- A missing `stableEnvironment` loads `StableEnvironment.Default`: cutoff 1.0 Å, no filters. The default is omitted on
  write when equal to the default, and empty `unstableEnvironments` and `clusters` arrays are omitted when empty.
  This keeps existing project and document hashes unchanged for models that author no energy geometry data.
- Semantic array order: only `Cluster.OffsetVectors` — definition order relative to the centre; never re-sorted.
  Everything else is sorted as listed above.
- The energy sections are additive and the project `schemaVersion` remains 1 under the pre-release v1 convention
  (ADR 0020 records the non-additive site-energy ownership correction). The manifest `status`/`notes` are updated,
  the generated schema and fixtures refreshed, and the first released format starts normal version-bump discipline.
- Pair interactions, cost previews, and derived chiral links are computed data and are never persisted.

### 2. Environments

```csharp
public sealed record StableEnvironment(LengthAngstrom Cutoff, ImmutableArray<InteractionFilter> Filters);
public sealed record UnstableEnvironment(
    CellSiteId SiteId, LengthAngstrom Cutoff, ImmutableArray<InteractionFilter> Filters);
public sealed record InteractionFilter(
    LengthAngstrom Start, LengthAngstrom End, CellSiteId SiteAId, CellSiteId SiteBId);
```

- One stable environment defines the sampling range for all stable sites. `StableEnvironment.Default` is cutoff 1.0 Å,
  no filters.
- Each unstable site has an optional environment; if omitted, it inherits the stable cutoff but samples
  unstable-stable pairs only.
- `Cutoff` must be positive and finite for **every** environment. There is no half-cell size guard; the original
  validator has none. Large cutoffs are allowed, and the sampled-position warning/hard limits (`ENM017`/`ENM019`)
  guard the actual position count so filters can keep a large cutoff practical.
- A filter removes pair interactions whose centre-to-partner distance is inside the inclusive range $[Start, End]$.
  Boundary comparisons use `GeometryTolerances.DistanceEqualityTolerance` (1e-5 Å), matching the original inclusive
  behaviour. `Start` must be non-negative and `End` must not exceed the owning environment's cutoff.
- Stable-environment filters are symmetric: `(SiteA, SiteB)` removes both `A→B` and `B→A`. Unstable-environment
  filters are one-directional: `SiteAId` must equal the environment's `SiteId` (the centre is implicit) and
  `SiteBId` is the partner. The same `InteractionFilter` record stores both cases.
- A filter may use the same site for `SiteAId` and `SiteBId`, including the physical A–A case; the original
  `StableInteractionFilter` has no identical-site rejection and validates range and uniqueness only.
- Filters must lie within the cutoff; overlapping filters are allowed but redundant ones (identical after canonical
  sorting) warn. Filter order is not semantic.
- Filters are part of the model signature; changing one invalidates pair/cluster parameterizations.

### 3. Clusters

```csharp
public sealed record Cluster(
    ClusterId Id, string Name, CellSiteId CenterSiteId, ImmutableArray<Fractional3> OffsetVectors);
```

- The centre is an existing stable or unstable reference site; an unstable centre requires its unstable environment.
  Only the surrounding positions must be stable. Offsets are absolute fractional vectors relative to the centre.
  `OffsetVectors` contains the **surrounding** positions only.
- Between 2 and 8 offsets (3–9 positions including the centre), matching the original `AtomsPerGroup` 2..8 setting.
  One offset is rejected as degenerate; more than eight is rejected because the 6-bit occupation code supports at most
  nine sites.
- Offsets may be outside $[0,1)$.
- Duplicate and centre-equivalence checks use the **raw** authored geometry, matching the original
  `GroupInteractionValidator.AddGeometricDuplicateValidation` and `GeometryGroupAnalyzer.ContainsRing`: compare the
  raw offsets and the full raw geometry (centre plus offsets) with `GeometryTolerances.PathMatchTolerance`. Do not use
  `UnitCellVectorEncoder` periodic identity for duplicates. Periodic images of one position are distinct raw
  positions and are not duplicates merely because they describe the same periodic image.
- The symmetry layer still resolves each offset to one canonical P1 position to determine its stable reference site,
  its filters, and its minimum-image distance from the centre. Resolution is not the duplicate identity.
- `ENM009` rejects two offsets that name the same raw surrounding position. `ENM011` rejects centre-equivalent
  positions and any other duplicate in the full raw geometry (centre + offsets), including a zero offset. The two
  codes do not double-report: `ENM009` owns a surrounding-surrounding duplicate pair, and `ENM011` adds
  centre-involving cases. This is the operational definition of the original "ring" check; a star of distinct raw
  positions is valid.
- Every surrounding position must resolve to an existing **stable** site and must not be removed by a filter of the
  centre's environment. Unresolvable, unstable, or filtered surrounding positions are `ENM010` geometry errors.
- The maximum minimum-image distance from the centre to every offset must not exceed the centre environment's cutoff
  (`ENM010`).
- The cluster is symmetry-expanded as an entity; permutations related by the induced permutation group $P$ share one
  energy.
- A cluster contributes only to the energy of its centre site. To model the same cluster from another surrounding
  position, define another cluster with that position as centre.

### 4. Site energies

Site energies are interchangeable numerical parameterization values, not model data (ADR 0020). The model retains
only the site/particle semantics that define the valid slots; the values are stored on the parameterization template
(spec-09) as flat sparse `{siteId, particleId, energyEv}` entries.

- Default is 0 eV for every valid particle/site combination; missing template entries mean zero and an explicit
  zero entry is a real value.
- A template contains at most one entry per `(siteId, particleId)`; duplicate keys are `PRM014`, unknown or forbidden
  targets are `PRM008` warnings and are ignored, and values outside −100..100 eV or non-finite are `PRM004`.
- The identity is per reference site and particle, not per P1 position; apply maps an entry to every compiled P1
  position owned by that reference site.
- Site energies are a local offset and are also the mechanism for fixed migration barriers on unstable sites.
- There is no model-level site-energy background and no template override layer; templates own complete sparse
  assignments and the implicit default build applies all-zero site energies.

### 5. Pair interactions (derived, not authored)

Pair interactions are discovered by the compiler with **reference-site-level symmetry reduction**:

- stable-stable pairs are sampled once per unordered pair of stable reference sites. For a distinct pair the
  canonical origin is the lower reference-site ID and the inverse direction is merged into the same shell; for a
  same-site pair the forward and inverse reference-site orbits are merged as one reciprocal chiral shell pair.
  Target images are reduced under the origin reference-site stabilizer, and the result is canonicalized to one
  canonical P1 centre per reference site, so every space-group-equivalent P1 copy shares one reference-site pair
  interaction set;
- unstable-stable pairs are sampled once per unstable reference site and remain directed around that centre; their
  P1 copies share one reference-site interaction set but never merge the reverse direction;
- filters are applied symmetrically for stable pairs and one-directionally for unstable pairs;
- directed P1 shells remain the runtime geometry/multiplicity units: each preview entry keeps its `centerP`,
  `partnerP`, `RepresentativeOffset`, and `EquivalentImages`, and compiled links are expanded per image.

Chirality is a property of the shared reference-site shell, not of an arbitrary P1 representative:

- a same-site stable shell is chiral when its canonical forward and inverse reference-site orbit keys differ; a
  self-inverse orbit (forward and inverse keys equal) is achiral;
- a distinct-site stable shell is chiral when both directed shell orbits are locally chiral (the inverse direction is
  outside both centres' $G_0$ orbits) and reciprocal; if either centre's stabilizer maps the inverse onto the forward
  direction, the pair is symmetric and has no chiral partner;
- a one-way orbit match is not a chiral pair and stays achiral; all directed geometries in one shared table have the
  same `IsChiral` value;
- group chirality is the order-independent intersection over every candidate in the shared shell: a group with
  fewer than two directed geometries, any locally achiral member, or (for distinct sites) a missing direction stays
  achiral; every member of a chiral group has a reciprocal partner in the same table;
- unstable-stable pairs are asymmetric by nature and never chiral.

This is an orbit relationship, not physical chirality; in P1 every directed pair is its own orbit. Reciprocal chiral
partners share one `EnergyId` and one energy table, so independent A→B/B→A values remain unrepresentable.

Every directed pair candidate gets two stable identifiers:

- `GeometryId` is a lowercase SHA-256 over the domain-separated canonical projection of
  `(centerSiteId, centerP, partnerSiteId, partnerP, offsetA, offsetB, offsetC, distanceBucketFm)`. `centerP` and
  `partnerP` are the canonical P1 position indices from the `Vector4I` encoding; they are required because one
  reference site can expand to several P1 positions. Omitting them would let two distinct shells with the same site
  pair, cell offset, and distance bucket collide and silently merge parameterization values. The ID identifies one
  directed geometry and survives recompilation while the geometry is unchanged.
- `EnergyId` is the shared energy-table identity: the lexicographically smallest `GeometryId` among all directed
  geometries in the reference-site pair shell. That includes every symmetry-equivalent P1 copy; for stable pairs it
  also includes both directions and reciprocal chiral partners, and for unstable-stable pairs it includes every P1
  copy of the unstable centre. Every geometry in the set maps to exactly one compiled table and parameterization
  set. The compiled model records each direction's `GeometryId`, its shared `EnergyId`, and, for a chiral shell, the
  reciprocal partner's `ChiralPartnerGeometryId`.

Stable pair tables are symmetric under particle exchange `(p, q) ↔ (q, p)` in one shared table; the template stores
the smaller particle-ID orientation. Unstable-stable tables are ordered and asymmetric. `EnergyId` is the pair-set
identity used by the compiler and by parameterization templates; one value is stored per reference-site pair shell.

The model exposes a preview with one entry per directed P1 shell with counts, distances, `GeometryId`, `EnergyId`,
`RepresentativeOffset`, `EquivalentImages`, and the chiral partner geometry ID; entries sharing an `EnergyId` are
P1 multiplicity copies of one reference-site interaction. The compiled interaction sets are produced by the
compiler.

### 6. Cost preview

Before compilation, compute and show:

- `StableP1PositionCount` — P1 positions from every stable reference-site orbit, not the number of reference sites; the
  stable subset of the total P1 position count;
- number of pair images within the cutoff;
- number of unique pair interactions after symmetry reduction;
- expected raw cluster permutations per cluster: $centerParticleCount \times \prod(surroundingParticleSetSize)$ — the
  centre factor is required and matches the original `GetGroupPermutationCount`;
- unique permutations after symmetry reduction: the number of orbits of the induced permutation group $P$ on the raw
  state set (Burnside count in `long`; do not enumerate the full set);
- estimated memory for energy tables: pair tables $uniquePairInteractions \times particleCount^2 \times 8$, cluster
  tables $uniquePermutationCount \times 8$; `EstimatedMemoryBytes` is the `long` sum;
- the warning/hard limits below, surfaced as diagnostics.

All count fields are `long`. The largest legal case (63 centre particles and eight 63-particle surroundings) is about
$63^9 \approx 1.6 \times 10^{16}$, which fits in `long`.

The preview uses the same sampling kernel as compilation. That kernel is
`Mocassin.Symmetry.Energy.IEnergyGeometrySampler`/`EnergyGeometrySampler`; it samples pair images, applies filters, and
builds unique pair geometries without allocating energy tables. Cluster permutation reduction uses the
`PointGroup`/`SitePermutation` utilities, so preview and compiler share the reduction. The preview caches by
`(ComputeEnergy(model), ComputeStructure(structure), full canonical model hash, A, B, C, catalogue version, symmetry
contract version)`.

#### Limits

| Limit | Warning | Hard |
| --- | ---: | ---: |
| Stable-environment positions | 500 (`ENM017`) | 5000 (`ENM019`) |
| Unstable-environment positions | 100 (`ENM017`) | 1000 (`ENM019`) |
| Cluster raw permutations | 500 (`ENM012`) | 5000 (`ENM013`) |
| Clusters per centre site | 4 (`ENM020`) | 10 (`ENM021`) |
| Cluster surrounding offsets | — | 2..8 (`ENM008`) |

Position-count estimates use the same pair-image sampling as the preview. An environment with zero positions also
warns (`ENM017`) because it defines no interaction. The default empty model suppresses sampling warnings until it has
at least one site, so a placeholder 1 Å cell does not warn.

### 7. Validation rules

| Code | Severity | Owner | Rule |
| --- | --- | --- | --- |
| `ENM001` | Error | Core | Any environment cutoff ≤ 0 or non-finite |
| `ENM003` | Error | Core | Filter start < 0, start > end, or end outside the owning cutoff |
| `ENM004` | Error | Core | Filter references an unknown site, or (unstable) a `SiteAId` other than the environment site; a same-site filter is allowed |
| `ENM005` | Warning | Core | Duplicate/redundant filter after canonical sorting |
| `ENM006` | Error | Core | Unstable environment on a stable site or duplicate environment per site |
| `ENM007` | Error | Core | Cluster centre unknown, not a reference site, or an unstable centre without an unstable environment |
| `ENM008` | Error | Core | Fewer than 2 or more than 8 surrounding offsets |
| `ENM009` | Error | Symmetry | Duplicate raw surrounding offset after the model fractional-tolerance comparison |
| `ENM010` | Error | Symmetry | Surrounding position unknown, unstable, or removed by a centre filter, or cluster exceeds the centre cutoff |
| `ENM011` | Error | Symmetry | Full raw geometry has a centre-equivalent position or another duplicate not reported by `ENM009` |
| `ENM012` | Warning | Symmetry | Cluster raw permutation count > 500 |
| `ENM013` | Error | Symmetry | Cluster raw permutation count > 5000 |
| `ENM014` | Reserved | — | Retired: site energies are template values; duplicate keys/unknown references are `PRM014`/`PRM008` |
| `ENM015` | Reserved | — | Retired: site-energy range is `PRM004` |
| `ENM016` | Reserved | — | Retired: forbidden site-energy occupancy is `PRM008` |
| `ENM017` | Warning | Symmetry | Sampling estimate below 1 or above the warning limit (stable 500, unstable 100) |
| `ENM018` | Warning | Cross-domain (spec-07) | A KMC transition path leaves the relevant environment cutoff |
| `ENM019` | Error | Symmetry | Sampling estimate exceeds the hard limit (stable 5000, unstable 1000) |
| `ENM020` | Warning | Core | More than 4 clusters share one centre site |
| `ENM021` | Error | Core | More than 10 clusters share one centre site |

- `Mocassin.Core.Model.Energy.EnergyModelValidator` owns `ENM001`, `ENM003`–`ENM008`, `ENM020`, `ENM021`.
  `Mocassin.Symmetry.Energy.EnergyGeometryValidator` owns `ENM009`–`ENM013`, `ENM017`, `ENM019`.
  `ProjectValidationService` composes both. `ProjectEditor` is constructed with that composed validator when energy
  editing needs geometry errors to block an edit. `ENM014`–`ENM016` are reserved/retired and never emitted; site
  energies are validated by the template validator/parameterization service under `PRM004`/`PRM008`/`PRM014`.
- The `ENM` codes are defined once in `Mocassin.Core.Diagnostics.EnergyDiagnosticCodes`; Symmetry references that
  class.
- `ENM018` is emitted by the cross-domain stage (spec-07) because it relates transition paths to energy cutoffs. This
  specification defines the constant and help anchor only.
- The sampling warnings are suppressed while the model has no sites.

#### Deliberate deviations from the original

The original validator reported many model-breaking conditions as warnings and did not range-check site energies.
This specification promotes model-breaking warnings to errors and adds explicit v1 checks so `validate` and `build`
fail closed instead of proceeding with unusable energy data. Advisory and performance conditions stay warnings.

| Condition | Original | Here | Rationale |
| --- | --- | --- | --- |
| Environment cutoff non-positive/non-finite | no rule | `ENM001` error | every environment needs a usable range |
| Filter range outside the cutoff | warning | `ENM003` error | the filter cannot be applied deterministically |
| Unknown filter site, or unstable filter not centred on the environment site | warning / not checked | `ENM004` error | the filter cannot be resolved or applied in the intended direction; a same-site filter is allowed |
| Unstable environment on a stable site / duplicate per site | warning | `ENM006` error | unusable or ambiguous |
| Unknown cluster centre or missing unstable environment | warning | `ENM007` error | no owner or no applicable environment |
| Offset count outside 2..8 | warning | `ENM008` error | degenerate or exceeds the 6-bit/9-site code |
| Duplicate raw surrounding offsets | warning | `ENM009` error | ambiguous geometry |
| Invalid surrounding position or cluster outside the cutoff | warning | `ENM010` error | invalid geometry |
| Full raw-geometry duplicate or centre-equivalent position | warning | `ENM011` error | the original "ring" check finds degenerate geometry |
| Cluster raw permutations > 5000 | warning | `ENM013` error | the original maximum is exceeded |
| Duplicate site-energy entry | warning | `PRM014` error (template) | ambiguous |
| Site energy for a forbidden particle | warning | `PRM008` warning and ignored (template) | invalid state but not structurally ambiguous |
| Unknown site/particle in a site-energy entry | partly structural | `PRM008` warning and ignored (template) | stale template data cannot be resolved |
| Site energy non-finite | warning | `PRM004` error (template) | cannot be used |
| Site energy outside −100..100 eV | no check | `PRM004` error (template) | site energies are also migration barriers |
| Sampling hard limits | warning | `ENM019` error | cannot be compiled within budget |
| More than 10 clusters per centre | warning | `ENM021` error | budget exceeded |

The inclusive filter boundary, the 2..8 surrounding-offset range, and the stable-or-unstable centre rule match the
original semantics; they are not deviations. The raw-geometry duplicate/ring comparison and the absence of a
half-cell cutoff guard also match the original; they are corrections, not deviations.

### 8. Editing operations

- Update stable environment cutoff and filters.
- Add/update/remove unstable environments.
- Add/update/remove clusters and offsets.
- Set/clear template site energies through the template editor operations (spec-09); the model energy editor owns no
  site-energy state.
- Changing the structure (sites) invalidates environments and clusters that reference removed sites and invalidates
  parameterization templates through the compiled-model signature; the model energy editor offers cascade removal or
  rebase for model energy references, and template site entries are rebased/dropped explicitly (spec-09).
- Energy operations live in a partial `ProjectEditor.Energy.cs` file so the editor stays below the 800-line limit. The
  partial uses the composed Core + Symmetry validator when the edit depends on geometry.

### 9. Public API

```csharp
// Mocassin.Core
public interface IEnergyQuery
{
    StableEnvironment StableEnvironment { get; }
    ImmutableArray<UnstableEnvironment> UnstableEnvironments { get; }
    ImmutableArray<Cluster> Clusters { get; }

    UnstableEnvironment? FindEnvironment(CellSiteId siteId);
    Cluster? FindCluster(ClusterId id);
}

public interface IProjectQuery : IParticleQuery, IStructureQuery, ITransitionQuery, IEnergyQuery;

public static class EnergyLimits
{
    public const int StablePositionsWarning = 500;
    public const int StablePositionsHard = 5000;
    public const int UnstablePositionsWarning = 100;
    public const int UnstablePositionsHard = 1000;
    public const int ClusterPermutationsWarning = 500;
    public const int ClusterPermutationsHard = 5000;
    public const int ClustersPerPositionWarning = 4;
    public const int ClustersPerPositionHard = 10;
    public const int ClusterOffsetsMin = 2;
    public const int ClusterOffsetsMax = 8;
    public static EnergyEv MinEnergy { get; } = new(-100.0);
    public static EnergyEv MaxEnergy { get; } = new(100.0);
}

// Mocassin.Symmetry
public sealed record ClusterCostPreview(
    ClusterId ClusterId, long RawPermutationCount, long UniquePermutationCount, long EstimatedBytes);

public sealed record EnergyCostPreview(
    long StableP1PositionCount,
    long PairImageCount,
    long UniquePairInteractionCount,
    ImmutableArray<ClusterCostPreview> ClusterCosts,
    long EstimatedMemoryBytes);

public sealed record PairInteractionPreview(
    string GeometryId, string EnergyId,
    CellSiteId SiteAId, int CenterP, CellSiteId SiteBId, int PartnerP,
    double DistanceAngstrom, bool IsChiral, string? ChiralPartnerGeometryId,
    ImmutableArray<Vector4I> EquivalentImages = default)
{
    public Vector4I RepresentativeOffset { get; init; }
}

public interface IEnergyGeometrySampler
{
    bool TrySamplePairs(
        ModelDefinition model, int cellCountA, int cellCountB, int cellCountC,
        out ImmutableArray<PairInteractionPreview> pairs, out ImmutableArray<Diagnostic> diagnostics);
}

public interface IEnergyPreviewService
{
    EnergyCostPreview? TryCreatePreview(
        ModelDefinition model, int cellCountA, int cellCountB, int cellCountC,
        out ImmutableArray<Diagnostic> diagnostics);

    ImmutableArray<PairInteractionPreview>? TryCreatePairPreview(
        ModelDefinition model, int cellCountA, int cellCountB, int cellCountC,
        out ImmutableArray<Diagnostic> diagnostics);
}
```

- `IProjectQuery` gains `IEnergyQuery` so one immutable `Project` snapshot exposes particles, structure, transitions,
  and energy.
- `EnergyLimits` exposes energy bounds as `EnergyEv`; count limits stay `int`.
- `IEnergyPreviewService` and `IEnergyGeometrySampler` live in `Mocassin.Symmetry`; Core never references Symmetry.
  `TryCreatePreview`/`TrySamplePairs` return `null`/`false` with diagnostics on invalid user data and never throw.
- `IEnergyGeometrySampler` is shared by the preview service and the compiler. It samples pair images, applies filters,
  performs reference-site-level symmetry reduction, and builds unique directed pair geometries without allocating
  energy tables. `TrySamplePairs` returns `false` with an empty pair array and diagnostics on invalid input. It
  populates `RepresentativeOffset` from the sampled shell representative and `EquivalentImages` with every periodic
  image in the shell, including that representative; equivalent P1 shells share `EnergyId`.
- `EnergyPreviewService` caches by the energy hash, structure hash, full canonical model hash (so particle and set
  edits invalidate), requested $(A, B, C)$, catalogue version, and symmetry contract version.
- Derived pair interactions use `GeometryId`, the shared `EnergyId`, and `ChiralPartnerGeometryId`; preview is
  advisory and compiled tables are authoritative.

## Interfaces and contracts

- Persisted paths: `model.stableEnvironment`, `model.unstableEnvironments`, `model.clusters`. Site energies are
  persisted only as `parameterizations[].siteEnergies` (spec-09).
- Only `Cluster.OffsetVectors` preserves authored order; every other collection canonicalizes.
- Missing/empty energy geometry data is omitted and preserves pre-existing model/document hashes.
- `ComputeEnergy` is the energy-geometry hash (environments/clusters) used as part of the compilation cache key;
  template site-energy edits do not change it.
- `GeometryId` includes `centerP`/`partnerP`; `EnergyId` is the shared reference-site pair-table identity
  (minimum `GeometryId` across the shell's P1 multiplicity, directions, and reciprocal chiral partner);
  `ChiralPartnerGeometryId` exists only for a reciprocal chiral link.
- Stable pair tables are symmetric under particle exchange; unstable-stable tables are ordered. Reference-site
  reduction keeps all P1 multiplicity/image metadata (`RepresentativeOffset`, `EquivalentImages`, compiled links).
- `ENM018` is a cross-domain constant defined here and emitted in spec-07.

## Acceptance criteria

- Ceria's stable environment and oxygen migration-edge cluster validate.
- A stable filter that removes a specific sublattice pair is applied symmetrically; a same-site filter, including
  the physical A–A case, is accepted; an unstable filter is one-directional and keeps `SiteAId` equal to the
  environment site.
- Filter boundaries are inclusive and use the 1e-5 Å distance tolerance.
- A cluster with 2 or 8 offsets is accepted; 1 or 9 offsets are rejected (`ENM008`).
- Raw offsets that differ, including periodic images such as `[1,0,0]`/`[-1,0,0]` and
  `[-0.5,-0.5,0]`/`[0.5,0.5,0]` around the origin, are accepted. Genuine raw duplicates, centre-equivalent,
  unknown/unstable/filtered-surrounding, ring/degenerate, and out-of-range clusters are rejected with paths
  (`ENM009`–`ENM011`).
- A cutoff above half the smallest cell dimension is accepted; the actual sampling count drives `ENM017`/`ENM019`.
- The cost preview reports pair counts and permutation counts matching a brute-force oracle, including the
  centre-particle factor and `long` overflow-safe limits.
- `GeometryId` includes `centerP`/`partnerP`, so distinct P1 shells with the same site pair, offset, and distance
  bucket do not collide.
- Ceria compiles to one stable Ce–O pair table shared by its 4 Ce→O and 8 O→Ce P1 directed shells and one unstable
  table shared by its 24 P1 copies; all `EquivalentImages` and representative offsets remain intact. Barium zirconate
  reduces to four reference-site pair tables (one H–O and three self-inverse H–H shells), none chiral.
- Stable pair tables are symmetric under particle exchange: one shared value per unordered particle pair, with
  mirrored template entries normalized/folded and conflicting duplicates rejected as `PRM014`.
- Reciprocal chiral pair partners are preserved (P1/P4mm/Step 11 fixtures), share one `EnergyId`, and expose
  `ChiralPartnerGeometryId`; independent A→B/B→A energy values are unrepresentable.
- The energy sections round-trip through the project JSON context; the default `stableEnvironment` loads the 1.0 Å/
  no-filter default; empty sections are omitted; semantic arrays preserve order; old `model.siteEnergies` is
  rejected.
- Canonical ordering and `ComputeEnergy` are stable under array shuffles and change when energy geometry changes,
  not when template site energies change.
- The generated project schema accepts the energy sections, rejects `model.siteEnergies`, and fixtures cover empty
  and populated models.
- Every active `ENM` code has a positive or negative test as applicable, including the `ENM018` boundary.
  `ENM002` and `ENM014`–`ENM016` are retired and are not emitted.
- Public API files and the ApiCompat baseline are current.

## Test strategy

Tiers: PR-fast for Core model, validation, canonicalization, hash, and schema round-trip; PR-medium for Symmetry
geometry/preview, sample validation, brute-force oracles, and diagnostic composition; nightly/release for the
cost-preview benchmark, large-cell stress, and overflow/limit tests.

| Test | Assertion | Tier |
| --- | --- | --- |
| Filters | Inclusive boundaries with 1e-5 Å tolerance, stable symmetry, same-site acceptance, unstable one-directionality, overlap warnings | PR-fast |
| Cluster geometry | 2/8 accepted; 1/9 rejected; raw duplicate/periodic-image distinction, centre-equivalent zero offset, unknown/unstable/filtered surroundings, cutoff | PR-medium |
| Site energies | Model has no site energies; template slot ownership, sparse defaults, target/occupancy rules tested in spec-09 | PR-fast |
| Core diagnostics | Positive/negative coverage for `ENM001`, `ENM003`–`ENM008`, `ENM020`, `ENM021`; `ENM014`–`ENM016` never emitted | PR-fast |
| Symmetry diagnostics | Positive/negative coverage for `ENM009`–`ENM013`, `ENM017`, `ENM019` | PR-medium |
| ENM018 boundary | The cross-domain path warning is documented; this model defines the constant and help anchor | PR-fast |
| Default environment | Missing/`{}` model loads the 1.0 Å/no-filter default; default omitted on write; empty sections omitted | PR-fast |
| Model envelope | Empty, energy-only, and combined models round-trip; offset order preserved; sorted collections stable | PR-fast |
| Hash | Model/document hashes include energy geometry; template site energies affect document/hash only as spec-09 defines; `ComputeEnergy` is invariant to shuffle, unrelated edits, and template site-energy values | PR-fast |
| Schema | Generated schema accepts the energy sections and rejects unknown fields; empty/populated fixtures | PR-fast |
| Pair preview | Counts and distances match brute-force sampling for random cells | PR-medium |
| Geometry identity | Multi-P1-site pairs with the same site pair, offset, and distance bucket but different `centerP`/`partnerP` produce distinct `GeometryId` values | PR-medium |
| Reference-site reduction | Ceria has one stable Ce–O table across 12 P1 directed shells and one unstable table across 24 P1 copies; equivalent P1 links use the same table and preserve `EquivalentImages`/representative offsets; `NearestGeometry` rebase is unique for ceria | PR-medium |
| Exchange symmetry | Stable pair tables mirror `(p,q)` and `(q,p)`; reversed template orientation applies one shared value; conflicting mirrored entries are `PRM014`; unstable–stable stays ordered | PR-medium |
| Chiral pairs | Known chiral/achiral geometries (P1/P4mm/Step 11); shared `EnergyId`; `ChiralPartnerGeometryId`; no independent values; self-inverse shells stay achiral | PR-medium |
| Permutations | Centre factor included; `long` values; Burnside unique count matches brute force; $63^9$ does not overflow | PR-medium/nightly |
| Cost limits | Warning/hard thresholds for stable, unstable, cluster permutations, and clusters per position | PR-medium |
| Preview diagnostics | `TryCreatePreview` returns `null` plus diagnostics on invalid data and never throws | PR-medium |
| Invalidation | Removing a site cascades or reports dependents | PR-fast |
| Benchmark | Ceria preview ≤ 100 ms and BZO ≤ 250 ms on the reference runner; record actuals | Nightly/release |
| Public API | `PublicAPI.Unshipped.txt` and the ApiCompat baseline are current | PR-fast |

## Dependencies

- Depends on spec-03 (sites, particle sets, encoder) and spec-02 (P1 order, pair/cluster reduction primitives).
- Constrains spec-06 (lattice/simulations do not read energy fields), spec-07 (`ENM018` emission and the diagnostic
  catalogue), spec-08 (shared sampler, `ComputeEnergy`, `GeometryId`/`EnergyId`), spec-09 (pair-set identity is
  `EnergyId`; one value per reference-site pair shell; stable exchange symmetry; site energies are template-owned by
  ADR 0020), and spec-15 (compiled tables).
- Open question: the total-lattice-energy convention for clusters is a solver concern (spec-15); this model only
  defines contribution ownership at the centre.
- Open question: the exact memory estimate coefficients are guardrail constants and may be tuned when the compiler
  and package limits are fixed.

## Risks

| Risk | Mitigation |
| --- | --- |
| Energy data dropped by canonical save or missing from the model hash | Extend `CanonicalizeModel`, add `ComputeEnergy`, test save/load/hash |
| Core validation cannot implement catalogue/cell rules | Split Core and Symmetry validators; compose and test |
| Chiral identity or reference-site reduction diverges between preview, compiler, and templates | One shared `EnergyId`/shell-grouping implementation consumed downstream; ceria/BZO parity and chiral fixtures pinned |
| Per-P1 tables fragment a reference-site interaction | Reference-site grouping assigns one `EnergyId` to all P1 copies and directions; tests assert table/geometry counts and exchange symmetry |
| Cost preview overflows or undercounts permutations | `long` counts, explicit centre factor, Burnside unique count, $63^9$ tests |
| Preview and compiler sampling diverge | One sampler kernel used by both; explicit preview/compiler count cross-check |
| Cluster explosion | Hard limits, preview, UI warnings before compilation |
| Duplicate detection diverges from the original raw geometry | Compare raw offsets/full geometry with the model fractional tolerance; test periodic-image acceptance and genuine duplicates |
| Energy sections change existing project hashes | Omit the default environment and empty sections; hash-stability test |
| Site-energy ownership split leaves stale data in the model or template | Remove `model.siteEnergies`; reject old fields; test template-only resolution and clean-break failure |
