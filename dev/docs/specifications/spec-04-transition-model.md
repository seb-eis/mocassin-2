# Spec 04 — Transition Model

## Purpose

Let a user describe every supported transport mechanism abstractly, bind it to symmetry-reduced reference geometry,
and validate that the definition is physically meaningful before rule generation. This specification fixes the state
change, group, chain, kinetic-transition, and Metropolis-transition model, the path-resolution rules, the diagnostic
set, and the preview contract.

## Scope

In scope: state changes, state-change groups, transition chains and patterns, kinetic and Metropolis transitions,
`TransitionRef`, reference-path resolution and stability checking, reverse links, validation, editing, and
`TransitionPreview`.

Out of scope:

- compiled transition rules, rule deduplication, inverse/dependent rule pairing, conservation filtering (spec-08);
- simulation ownership, transition assignment, attempt frequencies, run settings (spec-06);
- interaction cutoffs, environments, energy values (spec-05);
- full-supercell symmetry expansion and package encoding (spec-02, spec-08);
- transition-preview persistence (the preview is derived and never written);
- GUI implementation;
- legacy `.mocprj` transition import and WPF-compatible connector strings beyond the explicit `D`/`S` grammar.

### Original reference

- `IStateExchangePair` — donor and acceptor particles; exactly one vacancy for a vacancy pair; acceptor is void for an
  unstable-position pair.
- `IStateExchangeGroup` — a set of pairs with the same role in a chain; may not mix physical exchange and charge-state
  exchange.
- `IAbstractTransition` — a chain of state-change groups with `StateCount` and `StateCount − 1` connectors of type
  `Dynamic` or `Static`; `IsMetropolis` when `StateCount == 2`; `IsAssociation` flag.
- `IKineticTransition` — an abstract chain plus a 3D reference path; geometry count equals state count; endpoints
  stable, every unstable path position unstable, no ring, no consecutive unstable positions.
- `IMetropolisTransition` — an abstract chain (2-site) plus two reference cell sites; selecting the same site twice
  means an intra-sublattice exchange.
- Original connector patterns: `D` (2-site Metropolis), `D-D+` (basic kinetic migration, 3 sites), `D+ SS D+` (normal
  vehicle, 5 sites), `DD (S DD)+` (split vehicle, 6 sites).
- Original supported mechanisms: 2-site MMC, 3-site migration, 5-site interstitialcy, 7-site interstitialcy, 5-site
  2-species vehicle, 6-site 2-species vehicle, charge transfer/polaron hop.
- Original limits: 100 transitions, 2–8 positions per chain.
- Original defects: empty-list indexing in normal-vehicle validation, disabled self-exchange check, ambiguous
  end-state selection, conservation enforced only during rule generation.

## Design

### 1. Model composition and persistence

`ModelDefinition` gains the flat transition sections alongside the particle and structure sections:

```csharp
public sealed record ModelDefinition
{
    ImmutableArray<Particle> Particles { get; init; }
    ImmutableArray<ParticleSet> ParticleSets { get; init; }
    StructureModel Structure { get; init; }

    ImmutableArray<StateChange> StateChanges { get; init; }
    ImmutableArray<StateChangeGroup> StateChangeGroups { get; init; }
    ImmutableArray<TransitionChain> Chains { get; init; }
    ImmutableArray<KineticTransition> KineticTransitions { get; init; }
    ImmutableArray<MetropolisTransition> MetropolisTransitions { get; init; }
}
```

- The model stays flat on disk: `model.stateChanges`, `model.stateChangeGroups`, `model.chains`,
  `model.kineticTransitions`, `model.metropolisTransitions`. There is no nested `model.transitions` object; the
  earlier placeholder is replaced by these flat sections, as with `particles`, `particleSets`, and `structure`.
- The parameterless `ModelDefinition` constructor initializes every new collection to empty, so
  `ModelDefinition.Empty` and a persisted `"model": {}` load without transition data. Missing sections load as empty
  arrays; unknown or duplicate properties are rejected.
- `ModelDefinitionJsonConverter` reads and writes the new sections; the nested `ProjectJsonContext` lives in
  `Project/ProjectJson.cs`.
- `ProjectJson.CanonicalizeModel` is extended to rebuild and canonicalize all model sections. This is contract, not
  implementation detail: `ProjectJsonConverter.Write`, `ProjectStore.SaveAsync`, and `ProjectHasher.Compute` all
  consume the canonical model. Without it the new sections would be dropped on save and transition edits would
  compare equal to the previous document hash.
- `TransitionPattern`, `TransitionLinker`, `TransitionKind`, and `SiteStability` serialize as camelCase strings
  through `CamelCaseEnumJsonConverter<T>`. Unknown, numeric, or empty enum strings are rejected with
  `JsonException`; there is no numeric fallback.
- Semantic array order:
  - `StateChangeGroup.StateChangeIds` — group role order;
  - `TransitionChain.GroupIds` and `TransitionChain.Linkers` — position order;
  - `KineticTransition.ReferencePath` — position order;
  - simulation transition lists — authored order (spec-06).
  Every other collection is sorted by `id` in the canonical model. Canonical sorting never re-sorts a semantic
  array.
- The project `schemaVersion` remains 1 because the transition sections are additive and the format is still
  pre-release. The manifest `status`/`notes` are updated, the generated schema and fixtures refreshed, and the first
  released format starts normal version-bump discipline.
- `TransitionPreview` is derived data and is never persisted.

### 2. State changes

```csharp
public sealed record StateChange(
    StateChangeId Id, string Name, ParticleId DonorParticleId, ParticleId AcceptorParticleId);

public sealed record StateChangeGroup(
    StateChangeGroupId Id, string Name, ImmutableArray<StateChangeId> StateChangeIds);
```

- `[D, A]` is an interchangeable state-change pair. At a stable position it may be applied as `D → A` or `A → D`;
  the donor/acceptor field order is retained for display and defines the unstable-role convention. When a chain
  already references both `[D, A]` and `[A, D]` as separate state changes, each position keeps its authored
  direction and no implicit reverse is added; when only one direction is referenced, the reverse is generated at
  every stable position that uses the pair. A pair involving the implicit void is never mirrored.
- The void particle is a valid acceptor. A void donor is allowed only for an explicit reverse vacancy pair; it is
  never valid at an unstable position. An unstable-position pair `[D, ∅]` always uses `∅` in S0/S2 and `D` in S1
  and is never interchangeable.
- A group is a set of state changes with the same role. It may contain one or many pairs (for example all halides
  migrating into a vacancy).
- A group must not mix a physical exchange (donor and acceptor symbols differ) with a charge-state exchange (same
  symbol, different charge). This is an unconditional group rule. Charge-transfer chains therefore use homogeneous
  charge-state groups; there is no group-level "charge-transfer chain" exception. A chain-level check (`TRN006`)
  reports a mixed group at the chain reference when the group itself is invalid.
- A self state change (donor == acceptor) is accepted only at an interior stable spectator position with unstable
  neighbours, where it leaves that site unchanged; elsewhere it is `TRN002`.
- A state change where both donor and acceptor are void is rejected (`TRN003`).
- `StateChange`, `StateChangeGroup`, `TransitionChain`, `KineticTransition`, and `MetropolisTransition` names are
  unique within their own collection, case-insensitively. Kinetic and Metropolis transition names may coincide
  because they are different kinds.

### 3. Chains

```csharp
public enum TransitionPattern
{
    Metropolis2, Migration3, Interstitialcy5, Interstitialcy7, Vehicle5, Vehicle6, Custom
}

public enum TransitionLinker { Dynamic, Static }

public sealed record TransitionChain(
    TransitionChainId Id,
    string Name,
    TransitionPattern Pattern,
    ImmutableArray<StateChangeGroupId> GroupIds,
    ImmutableArray<TransitionLinker> Linkers,
    bool GeneratesReverse);
```

| Pattern | Positions | Linkers | Stability sequence | Reverse generated |
| --- | ---: | --- | --- | --- |
| `Metropolis2` | 2 | `D` | S, S | Yes (required) |
| `Migration3` | 3 | `D,D` | S, U, S | Yes (required) |
| `Interstitialcy5` | 5 | `D,D,D,D` | S, U, S, U, S | No |
| `Interstitialcy7` | 7 | `D,D,D,D,D,D` | S, U, S, U, S, U, S | No |
| `Vehicle5` | 5 | `D,S,S,D` | S, S, U, S, S | No |
| `Vehicle6` | 6 | `D,D,S,D,D` | S, U, S, S, U, S | No |
| `Custom` | 2–8 | validated `D`/`S` sequence | inferred from the resolved reference path | No; explicit reverse only |

(S = stable, U = unstable.)

- `Linkers.Length = GroupIds.Length − 1`. A `Static` linker means "no exchange at this connector"; it is a geometric
  offset to the next position, not a state change. Static connectors appear only inside a vehicle-shaped sequence;
  never at either end.
- `Custom` generalizes the original regex-validated connector grammar without hard-coding only the six common names:
  - a 2-position custom chain is a Metropolis chain: `S,S` with one `D` linker, usable only by a
    `MetropolisTransition`; there is no reference path to infer;
  - a 3–8-position custom chain is a kinetic chain and must match either all-dynamic `D{2,7}` or the vehicle-shaped
    `D+ S+ D+` grammar, with at least one dynamic linker on each side of the static run;
  - the single-static `D S D` sequence is explicitly invalid (`TRN009`). A single static connector between two
    single dynamic connectors links two transitions without the intermediate arrangement the vehicle shapes require;
  - the broader `D+ S+ D+` grammar is intentional, so `D D S S D D` and similar sequences are accepted even though
    they are not one of the original regex names. Compilation must support or reject every accepted shape;
  - a kinetic custom chain's stability sequence is inferred from the resolved reference path after site matching,
    then checked against the chain groups;
  - endpoints are stable, at least one position is unstable, and no two unstable positions are consecutive.
- `GeneratesReverse` is persisted and user-visible but constrained: `true` for `Metropolis2` and `Migration3`,
  `false` for every other pattern; any mismatch is `TRN024`.
- Complex mechanisms never generate an inverse automatically. The user may link an explicit reverse transition with
  `ReverseTransitionId`; `TRN018` is emitted on each kinetic or Metropolis transition whose chain is complex and whose
  reverse link is null. The reverse link is a separate transition, not an inverse rule generated inside the forward
  transition.
- A chain may reference a group more than once (for example the same `[A,V]` group at both ends).
- A group's stability role is fixed by its pairs: every state change must be stable-role (acceptor not void) or every
  one must be unstable-role (`[D, ∅]`); mixing the two in one group is `TRN025`. A stable position must use a
  stable-role group and an unstable position an unstable-role group (`TRN012`), so a group used at both kinds of
  position fails at one of those uses.

### 4. Transition references

```csharp
public enum TransitionKind { Kinetic, Metropolis }

[JsonConverter(typeof(TransitionRefJsonConverter))]
public readonly record struct TransitionRef(TransitionKind Kind, Guid Id)
{
    public static TransitionRef From(KineticTransitionId id);
    public static TransitionRef From(MetropolisTransitionId id);
    public bool IsKinetic { get; }
}
```

- `TransitionRef` is the common in-memory reference for simulations and previews, defined in
  `Mocassin.Core.Model.Transitions`. Spec-06 uses it for `Simulation.TransitionIds`.
- Project JSON keeps the existing simulation shape: `kineticTransitionIds` and `metropolisTransitionIds`.
  `TransitionRef` is an in-memory composition, not a new persisted project field.
- A `TransitionRef` serialized on its own uses `{ "kind": "kinetic", "id": "…" }`; `TransitionKind` follows the
  camelCase enum rules.
- `TransitionRef` never points across kinds. Spec-06 maps `SimulationKind.Kmc` to `TransitionKind.Kinetic` and
  `SimulationKind.Mmc` to `TransitionKind.Metropolis`.

### 5. Kinetic and Metropolis transitions

```csharp
public sealed record KineticTransition(
    KineticTransitionId Id,
    string Name,
    TransitionChainId ChainId,
    ImmutableArray<Fractional3> ReferencePath,
    KineticTransitionId? ReverseTransitionId);

public sealed record MetropolisTransition(
    MetropolisTransitionId Id,
    string Name,
    TransitionChainId ChainId,
    CellSiteId SiteAId,
    CellSiteId SiteBId,
    MetropolisTransitionId? ReverseTransitionId);
```

- `ReferencePath` length equals the chain position count for kinetic transitions.
- The path is in unit-cell fractional coordinates and may leave $[0,1)$. Persisted points are never wrapped; wrapping
  is used only for site matching and ring detection as defined in §7.
- The path's stability sequence must match the pattern's stability sequence in the table. In particular, vehicles are
  not simple `S,U,S` migrations: `Vehicle5` is `S,S,U,S,S` and `Vehicle6` is `S,U,S,S,U,S`.
- Endpoints must be stable. Every unstable position must map to an unstable reference site and use an unstable
  group; every stable position must map to a stable reference site and use a stable group. Intermediate positions
  need not be unstable: `Vehicle5` has stable intermediates.
- The path must not contain a repeated position. Ring detection compares the full encoded position of every pair of
  points, so an interior return or a literal endpoint repeat is rejected; a different periodic cell is a distinct
  position.
- Metropolis transitions use exactly two reference sites. `SiteA == SiteB` means an exchange within one sublattice
  and is valid. Both sites must exist and be stable.
- A transition name is unique within its kind. A transition may be referenced by multiple simulations.
- `ReverseTransitionId` is optional, same-kind, and symmetric: if A points to B, B must point to A. Self-links are
  rejected. The reverse link is a model-authoring relationship, not an automatically generated rule.

### 6. Symmetry extension and preview

- The model stores one reference path or site pair; compilation generates all symmetry-equivalent paths and rules.
- The preview API (`TransitionPreview`) shows the transition reference and chain; the reference path in fractional
  coordinates and the resolved reference-site IDs/stabilities; the symmetry-expanded paths (count and endpoints;
  for MMC these are expanded site pairs); the state-change matrices for the chain; the number of expected rules
  before conservation filtering; and the requested $(A, B, C)$ cell counts.
- Preview is advisory; the compiled model is authoritative.

### 7. Path resolution and stability

```csharp
public sealed record ResolvedPathPosition(
    CellSiteId SiteId, int P, Vector4I Encoding, SiteStability Stability, Fractional3 CanonicalPosition);

public sealed record ResolvedTransitionPath(ImmutableArray<ResolvedPathPosition> Positions);
```

- `TransitionPathResolver` lives in `Mocassin.Symmetry.Transitions`, not Core, because it expands the structure with
  the symmetry engine. It builds a `UnitCellVectorEncoder` from the resolved setting and authored reference sites,
  then maps every `ReferencePath` point to a canonical P1 position and its owning reference site. Core cannot
  reference Symmetry, so this boundary is mandatory. Its public API includes whole-transition `TryResolve` plus
  point/path `TryResolvePoint`/`TryResolvePath`; compilation uses the point/path entry for symmetry-expanded
  directions, and `TryResolve` delegates to it.
- `ResolvedPathPosition.P` is the canonical per-cell position index; `Encoding` is the full `Vector4I` (cell offset
  plus P). `SiteId` is the reference site whose P1 orbit owns the position; `CanonicalPosition` is the exact encoded
  fractional coordinate, not the raw authored value.
- Matching: each finite coordinate is first checked for finiteness (`TRN020` otherwise). For every
  `UnitCellVectorEncoder.Positions` entry $p$, and for each component, the resolver considers every integer shift
  $n$ and computes $|x - (p + n)|$. The candidate is the pair $(p, n)$ whose component differences are all at most
  `GeometryTolerances.PathMatchTolerance = 1e-6` fractional units. The cell offset is the minimizing shift $n$; ties
  resolve toward zero. The encoded position is $(n_A, n_B, n_C, P)$ and `CanonicalPosition` is $p$. This is the only
  offset convention: the raw integer part, `TrimToUnitCell`, and the minimizing shift are not interchangeable. The
  persisted path point is unchanged.
- A point at 0.9999995 therefore matches $p = 0.0$ with $n = 1$ (the nearest periodic image), while a point at 0.25
  with $p = 0.25$ has $n = 0$. A point in a different periodic cell has a different `Encoding` and is a distinct
  physical position, not a duplicate.
- Exactly one $(P, \text{cell offset})$ candidate must match each point. Zero matches is `TRN020` with the path index;
  more than one is also `TRN020` with the competing P indices in `Related`. Structure overlap validation should make
  ambiguity impossible, but the check is explicit and defensive.
- Stability is taken from the owning reference site's `CellSite.Stability`. The chain's group at the same index must
  agree: stable site → stable group (acceptor not void); unstable site → unstable group (exactly one `[D, ∅]` pair,
  `TRN026`).
- Pattern stability: the resolved stability sequence of a built-in kinetic pattern must equal the table sequence
  (`TRN028`). This is stricter than endpoint/consecutive checks alone: an `Interstitialcy5` path of `S,S,U,S,S` is
  rejected even though it has stable endpoints and no consecutive unstable positions.
- Ring detection compares every pair of full `Encoding` values. Two positions with the same P and the same cell offset
  are a duplicate (`TRN014`), so `0→1→0→2` is rejected. A point in a different periodic cell has a different encoding
  and is a distinct physical position.
- Consecutive unstable positions are compared from the resolved path (`TRN013`). A kinetic chain with no unstable
  position is `TRN022`.
- MMC transitions do not use `ReferencePath`; their preview path is derived from `SiteAId` and `SiteBId`, and both
  sites are validated directly.

#### Validation ownership

- `Mocassin.Core.Model.Transitions.TransitionModelValidator` owns the definition-level rules that need only the model:
  `TRN001`–`TRN009`, `TRN017`–`TRN019`, and `TRN021`–`TRN027`. `TRN018` is here because it needs only the chain
  pattern and the transition's reverse link.
- `Mocassin.Symmetry.Transitions.TransitionPathValidator` owns the resolved-path and site rules: `TRN010`–`TRN016`,
  `TRN020`, and `TRN028`. It uses the same `TransitionPathResolver` as the preview service.
- `ProjectValidationService` composes Core and Symmetry diagnostics. `ProjectEditor` is constructed with that
  composed validator when transition editing needs path errors to block an edit.
- The `TRN` codes are defined once in Core's `TransitionDiagnosticCodes`; Symmetry references that constants class.

### 8. Validation rules

| Code | Severity | Rule |
| --- | --- | --- |
| `TRN001` | Error | State change references an unknown particle |
| `TRN002` | Error | Donor equals acceptor (outside the interior stable spectator case) |
| `TRN003` | Error | Both donor and acceptor are void |
| `TRN004` | Warning | Acceptor is charged and donor is void (likely an implicit reverse pair) |
| `TRN005` | Error | Group is empty or references an unknown state change |
| `TRN006` | Error | Group mixes physical and charge-state exchanges |
| `TRN007` | Error | Chain group count/linker count mismatch |
| `TRN008` | Error | Chain pattern has the wrong number of positions |
| `TRN009` | Error | Linker sequence invalid for the pattern or custom grammar |
| `TRN010` | Error | Kinetic path length ≠ chain position count |
| `TRN011` | Error | Kinetic path endpoint is not stable |
| `TRN012` | Error | Kinetic path position has the wrong group stability |
| `TRN013` | Error | Consecutive unstable positions |
| `TRN014` | Error | Path contains a repeated full encoded position (ring or self-intersection) |
| `TRN015` | Error | Metropolis transition does not use `Metropolis2` or a 2-position `Custom` chain |
| `TRN016` | Error | Metropolis site reference is unknown, unstable, or invalid |
| `TRN017` | Error | Duplicate name within a named collection |
| `TRN018` | Warning | Complex transition without an explicit reverse link |
| `TRN019` | Error | More than 100 transitions in total (kinetic + Metropolis) |
| `TRN020` | Error | Path point does not match exactly one P1 position/owning site, or is non-finite |
| `TRN021` | Error | Chain references an unknown state-change group |
| `TRN022` | Error | Kinetic chain has no unstable position |
| `TRN023` | Error | Kinetic transition uses `Metropolis2` or a 2-position `Custom` chain |
| `TRN024` | Error | `GeneratesReverse` disagrees with the pattern |
| `TRN025` | Error | Group mixes stable-role and unstable-role state changes |
| `TRN026` | Error | An unstable position's group does not contain exactly one `[D, ∅]` state change |
| `TRN027` | Error | Reverse link is unknown, cross-kind, asymmetric, or self-referential |
| `TRN028` | Error | Resolved path stability sequence does not match the built-in pattern sequence |

- All definition-level inconsistencies are errors; only `TRN004` and `TRN018` are advisory warnings. This is an
  intentional severity change from the original validator, which warned for many unbuildable models.
- Conservation of mass and charge is checked during rule generation (spec-08), where the full state triplet is
  known. This specification checks only definition-level consistency.
- Interaction-range validation ("the path leaves the relevant environment cutoff") is not a rule here because the
  cutoffs are energy data and the energy model depends on this one. It is deferred to the cross-domain validation
  stage as `ENM018` (warning), specified in spec-07.
- The validator reports the exact position index, group index, path index, and related object IDs.

### 9. Editing operations

- Add/update/remove state change, group, chain, kinetic transition, Metropolis transition.
- Removing an object referenced by another produces a diagnostic and a list of dependents; the editor offers
  "remove dependents" as an explicit operation.
- Duplicating a chain/transition creates new IDs, keeps references consistent, and does not copy reverse links by
  accident; the duplicate starts with no reverse link until the user links it.
- `ProjectEditor.MakeStateChangeGroup` is a single editor operation; the state-change-group editor's Add command
  invokes it.
- Transition editing lives in partial `ProjectEditor` aspect files under `Editing/` so no editor file approaches the
  800-line limit.

### 10. Public API

```csharp
// Mocassin.Core
public interface ITransitionQuery
{
    ImmutableArray<StateChange> StateChanges { get; }
    ImmutableArray<StateChangeGroup> StateChangeGroups { get; }
    ImmutableArray<TransitionChain> Chains { get; }
    ImmutableArray<KineticTransition> KineticTransitions { get; }
    ImmutableArray<MetropolisTransition> MetropolisTransitions { get; }

    StateChange? Find(StateChangeId id);
    StateChangeGroup? Find(StateChangeGroupId id);
    TransitionChain? Find(TransitionChainId id);
    KineticTransition? Find(KineticTransitionId id);
    MetropolisTransition? Find(MetropolisTransitionId id);
}

public interface IProjectQuery : IParticleQuery, IStructureQuery, ITransitionQuery { }

// Mocassin.Symmetry
public sealed record TransitionPreview(
    TransitionRef Transition,
    TransitionChain Chain,
    ImmutableArray<ParticleId> ParticleOrder,
    ImmutableArray<Fractional3> ReferencePath,
    ImmutableArray<ResolvedPathPosition> ResolvedPath,
    ImmutableArray<ImmutableArray<Fractional3>> ExpandedPaths,
    ImmutableArray<ImmutableArray<int>> StateChangeMatrices,
    int ExpectedRuleCount,
    int CellCountA, int CellCountB, int CellCountC);

public interface ITransitionPreviewService
{
    TransitionPreview? TryCreatePreview(
        KineticTransition transition, IProjectQuery project,
        int cellCountA, int cellCountB, int cellCountC, out ImmutableArray<Diagnostic> diagnostics);

    TransitionPreview? TryCreatePreview(
        MetropolisTransition transition, IProjectQuery project,
        int cellCountA, int cellCountB, int cellCountC, out ImmutableArray<Diagnostic> diagnostics);
}
```

- `IProjectQuery` is the read-only, same-snapshot composition of `IParticleQuery`, `IStructureQuery`, and
  `ITransitionQuery`. `Project` implements it. Passing one query object guarantees that the transition, particle
  order, and structure come from the same immutable snapshot.
- `ITransitionPreviewService` lives in `Mocassin.Symmetry`; Core never references Symmetry. It receives the full
  `IProjectQuery` so it can resolve the chain, groups, state changes, particles, and structure; a transition alone
  exposes only `ChainId`.
- The preview service never throws for invalid model data. Non-positive $(A, B, C)$ counts are programmer contract
  violations and throw `ArgumentOutOfRangeException`; an invalid transition or structure returns `null` and
  diagnostics, never a partial preview.
- The preview echoes the requested counts and the transition reference, so it cannot be confused with another
  supercell or another transition sharing the same chain.
- The preview is cached by `(transitionRef, transitionModelHash, structureHash, A, B, C, catalogDataVersion,
  catalogDataSha256, symmetryContractVersion)`, where `transitionModelHash` is a SHA-256 of the canonical closure
  (transition, chain, groups, state changes, and the full `ParticleOrder`, including unreferenced particles and the
  void particle) computed by `ProjectHasher.ComputeTransition`. The full particle order is included because it
  determines the `StateChangeMatrices` dimensions and indexing. The cache is service-scoped, bounded, and
  thread-safe.
- `StateChangeMatrices` contract:
  - `Length` equals the chain position count (2 for `Metropolis2`);
  - `ParticleOrder` is the canonical particle order supplied by `IProjectQuery`: `Particles` sorted by ID, followed
    by `VoidParticle`; `ParticleCount = ParticleOrder.Length`;
  - each matrix is dense row-major with `ParticleCount * ParticleCount` entries; the entry at
    `donorIndex * ParticleCount + acceptorIndex` is `1` when the position's effective directed pair includes that
    `[donor, acceptor]` and `0` otherwise;
  - a stable position expands each interchangeable pair to both directions unless the chain already references the
    reverse direction as a separate state change, in which case the authored directions are kept; a self pair
    contributes one entry and a void pair is never mirrored;
  - an unstable position must have exactly one `1`, at `[donor, void]`; a stable position must have at least one
    `1`; an empty or default matrix array means the chain is invalid and is never returned by a successful preview.
  - `ExpectedRuleCount` is the product of the effective directed-pair entry count over the chain positions times the
    number of expanded paths (or site pairs), before conservation filtering.
- `StateChangeMatrices` are the per-position effective donor/acceptor sets used by rule generation and the GUI
  S0/S1/S2 preview.

### 11. Omitted and derived original fields

- `IsMetropolis` is derived from `Pattern == Metropolis2` (or a 2-position `Custom` chain) and is not persisted.
- `StateCount` is derived from `GroupIds.Length` and is not persisted.
- `IsAssociation` is intentionally not persisted. Compilation derives association/dissociation and vehicle movement
  flags from the state triplet and connector sequence, avoiding a second source of truth.
- The original `IsVacancyPair` and `IsUnstablePositionPair` are derived helpers on `StateChange`, not persisted
  fields.
- Original defects are corrected as follows:

| Original defect | Rule |
| --- | --- |
| Empty-list indexing in normal-vehicle validation | Validate counts before indexing; a vehicle with an empty side is `TRN009`, not an exception |
| Disabled self-exchange check | `MetropolisTransition` with `SiteA == SiteB` is a valid intra-sublattice exchange; `TRN016` checks existence/stability, not inequality |
| Ambiguous end-state selection | S2 is derived deterministically from the group sequence; consecutive unstable positions are `TRN013` and a no-unstable kinetic chain is `TRN022` |
| Conservation only during rule generation | Definition-level validation here; mass/charge conservation remains a build gate |
| Original warnings for unbuildable definitions | Definition errors are now errors; only `TRN004`/`TRN018` remain warnings |
| Multiple pairs on a single unstable position | `TRN026` requires exactly one `[D, ∅]` state change per unstable position; it does not limit the number of unstable positions (so `Vehicle6` is valid) |
| Charge-transfer ambient ambiguity | Homogeneous groups plus total-charge conservation at rule generation |

## Interfaces and contracts

- Persisted model paths: `model.stateChanges`, `model.stateChangeGroups`, `model.chains`, `model.kineticTransitions`,
  `model.metropolisTransitions`.
- Semantic arrays (group IDs, linkers, reference path, simulation transition lists) preserve authored order; all
  other collections canonicalize by ID.
- `TransitionRef` is in-memory only; project JSON keeps the kind-specific ID arrays.
- The path offset convention is the minimizing periodic shift toward zero with `1e-6` fractional tolerance; it is the
  only offset rule.
- `StateChangeMatrices` dimensions and encoding are a public preview contract.
- Forward/inverse rule generation and `GeneratesReverse` are specified here; actual rules are spec-08.

## Acceptance criteria

- Ceria oxygen migration can be defined as a 3-site chain with `[O,V_O]`, `[O,∅]`, `[O,V_O]` and a
  stable-unstable-stable path whose endpoints are symmetry-equivalent O orbit members, not only the single authored
  O representative.
- A 2-site MMC exchange `[A,B]` can be defined and previewed, including a same-site exchange.
- A single authored stable `[D,A]` pair previews with the same matrices, expected count, and both directed
  outcomes as an equivalent explicit `[D,A]` plus `[A,D]` pair.
- An explicit forward/reverse state-change pair produces no duplicate matrix entries, expected-count options, or
  rules and no `CMP004`; stable void pairs and self pairs contribute only their authored direction, while a
  same-symbol/different-charge pair mirrors both directions by particle ID.
- A 5-site vehicle with five chain groups (`[A,V_A]`, `[A,V_A]`, `[AB,∅]`, `[B,V_B]`, `[B,V_B]`), a `D,S,S,D` chain,
  and an `S,S,U,S,S` reference path validates.
- A 5-site interstitialcy with an `S,U,S,U,S` path validates.
- Invalid paths (unstable endpoint, consecutive unstable, pattern-sequence mismatch, any repeated encoded position,
  unmatched point) are rejected with precise diagnostics.
- A complex transition without a reverse link warns `TRN018`; adding a symmetric reverse link clears it.
- `GeneratesReverse` set inconsistently with the pattern is rejected with `TRN024`.
- The preview enumerates the expected symmetry-equivalent paths and echoes $(A, B, C)$ and the transition reference.
- An invalid transition returns `null` and diagnostics from `TryCreatePreview`; no partial preview.
- `StateChangeMatrices` has the documented dimensions, particle order, binary encoding, and stable/unstable
  cardinality.
- The transition sections round-trip through save/load, the project JSON context, and canonicalization; semantic
  arrays preserve order and transition edits change the document hash.
- The generated project schema accepts the transition sections, and fixtures cover empty and populated models.
- Public API files and the ApiCompat baseline are current.

## Test strategy

Tiers: PR-fast for unit/acceptance/contract tests; PR-medium for random property sweeps; nightly/release for the
preview benchmark (not a PR-fast wall-clock gate).

| Test | Assertion | Tier |
| --- | --- | --- |
| State changes | Donor/acceptor/void validation, including donor-void reverse pairs | PR-fast |
| Pair symmetry | Single authored stable pair matches the explicit forward/reverse preview matrices and expected count; void/self pairs do not mirror; same-symbol/different-charge pairs mirror by particle ID; explicit pairs stay deduplicated with no `CMP004` | PR-fast |
| Groups | Mixed physical/charge exchange rejected; homogeneous charge-state group accepted; mixed role group rejected | PR-fast |
| Patterns | Every built-in pattern accepts only its valid linker sequence | PR-fast |
| Custom | Valid/invalid 2-position and 3–8-position chains; static placement; `D S D` rejected; `D+ S+ D+` accepted | PR-fast |
| Paths | Stability, length, no-unstable, pattern-sequence mismatch, repeated encoded position, consecutive-unstable | PR-fast |
| Path matching | Orbit members match their owning site; boundary points match the nearest image within `PathMatchTolerance`; minimizing-shift offset recorded; same P with a different offset is not a duplicate; zero/ambiguous matches are `TRN020` | PR-fast |
| Metropolis | Same-site and different-site exchanges; unknown/unstable sites rejected | PR-fast |
| Reverse links | Symmetric same-kind link accepted; unknown/cross-kind/asymmetric/self rejected; `TRN018` warning | PR-fast |
| Preview | Symmetry-expanded path count matches brute force; MMC pair expansion; `(A,B,C)` echo | PR-fast |
| Preview failure/cache | Invalid input returns null + diagnostics; cache keys separate `(A,B,C)`, structure hash, transition hash, and catalogue/contract versions | PR-fast |
| State-change matrices | Dimensions, particle order, binary cells, unstable cardinality | PR-fast |
| Editing | Add/update/remove/duplicate/make-group keep references valid; dependents reported | PR-fast |
| Model envelope | Empty, transition-only, and combined models round-trip | PR-fast |
| Persistence/canonical hash | Save/load preserves transitions; edits change `ComputeDocument`; semantic arrays do not re-sort | PR-fast |
| Schema | Generated schema accepts the transition sections and rejects unknown fields | PR-fast |
| Contract fixtures | Transition-minimal and transition-populated fixtures load and round-trip | PR-fast |
| Samples | Ceria and vehicle fixtures validate | PR-fast |
| Property tests | Random models round-trip canonically; random paths match a brute-force site/stability oracle | PR-medium |
| Performance | `TransitionPreviewCeria` records a baseline; mean under 100 ms on the benchmark runner class | Nightly/release |

## Dependencies

- Depends on spec-03 (particles, structure, cell sites) and spec-02 (P1 encoder, path resolution).
- Constrains spec-05 (`ENM018` reads resolved paths), spec-06 (simulations reference transitions), and spec-08 (rule
  generation consumes chains, groups, and `GeneratesReverse`).
- Open question: the original charge-transfer "ambient" semantics are represented only by homogeneous groups plus
  total-charge conservation at rule generation. If a mechanism needs an ambient reservoir, it must be modelled as an
  explicit particle; no implicit ambient is specified.
- Open question: equivalent-start orbit reduction for centred groups is a compilation concern (spec-08); this
  specification defines only the reference path.

## Risks

| Risk | Mitigation |
| --- | --- |
| Canonicalization drops transition data | Explicit `CanonicalizeModel` extension, save/load test, document-hash edit test |
| Ambiguous vehicle semantics | Encode documented unidirectional behaviour; golden vehicle model and `Vehicle5` acceptance case |
| Custom chains create unsupported mechanisms | Restrict to the documented `D`/`S` grammar (including `D S D` rejection); compilation supports or rejects every accepted shape |
| Reverse-generation confusion | Constrained `GeneratesReverse`, explicit reverse links, `TRN018`, compilation test |
| Path stability mismatch with energy model | Resolve paths against reference sites with a named tolerance; revalidate against the structure at compilation |
| Charge-transfer groups mix semantics | Unconditional homogeneous-group rule and total-charge conservation test |
| Preview cache returns stale data | Cache key includes transition closure hash (with full particle order), structure hash, `(A,B,C)`, and catalogue/contract versions |
| Interaction-range warning is misowned | Deferred to `ENM018` in spec-07; this model does not read energy cutoffs |
