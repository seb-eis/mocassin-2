# Spec 08 — Model Compilation Pipeline

## Purpose

The scientific heart of the model builder: turn a validated `Project` into a deterministic, densely indexed
`CompiledModel` with a P1-extended structure, environments, pair/cluster tables, transition rules, and simulation
encoding. The compiler must be deterministic, explainable, cacheable, and independently testable. It performs no file
I/O, no CLI parsing, no GUI work, and no parameterization-value editing, and is consumed by parameterization, job
expansion, the package writer, and build orchestration.

## Scope

In scope: a pure `IModelCompiler` returning a `CompilationResult` with the compiled model, diagnostics, counts,
timings, signatures, and cache statistics; P1 expansion consumption, environments, pair/cluster reduction and tables,
transition rules, simulation encoding, dense indexing, stable IDs, signatures, per-stage caching; a canonical JSON
inspection projection; `CMP` diagnostics.

Out of scope: parameterization values (spec-09), job/supercell generation and optimizers (spec-10), `.msl` writing and
flags composition (spec-11), `build`/`compile` CLI and async orchestration (spec-12), solver execution and state
writing, any project mutation, any file I/O, and any dependency on the packages, contracts, results, or CLI
assemblies.

### Original reference

Two stages existed: lazy, event-invalidated cache ports inside `Mocassin.Model`, and `Mocassin.Model.Translator`'s
context builder, which built structure/energy/transition/simulation contexts in parallel, assigned dense `ModelId`
indices, and encoded arrays for the C solver. Key algorithms were P1/path extension, radial pair search with distance
buckets and centre-stabilizer $G_0$ reduction, point-group permutation reduction, transition-rule generation, and
energy/jump/mapping/tracker tables. Known performance issues were repeated point-group construction, linear lookups,
$O(R^2)$ inverse/dependent pairing, and whole-cache invalidation. Known defects were post-mutation conflict handling,
ambiguous end-state selection, and unused settings.

The new compiler keeps the decomposition (structure → environments → pair/cluster reduction → rules → encoding) but
uses content-keyed stage caches, hash-map pairing, and hard compile errors for ambiguity.

## Design

### 1. Compiler API and boundary

```csharp
public interface IModelCompiler
{
    CompilationResult Compile(
        Project project, CompilationOptions? options = null, CancellationToken cancellationToken = default);
}

public enum CompilationStatus { Succeeded = 0, Failed = 1 }

public sealed record CompilationResult(
    CompilationStatus Status, CompiledModel? Model,
    ImmutableArray<Diagnostic> Diagnostics, CompilationReport Report)
{ public bool IsSuccess => Status == CompilationStatus.Succeeded && Model is not null; }

public sealed record CompilationOptions
{
    public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;
    public bool EnableStageCache { get; init; } = true;
    public int StageCacheCapacity { get; init; } = 256;
    public long MaxRuleCount { get; init; } = 1_000_000;
    public long AdvisoryRuleCount { get; init; } = 100_000;
    public long MaxEnergyTableBytes { get; init; } = 2L * 1024 * 1024 * 1024;
    public long AdvisoryEnergyTableBytes { get; init; } = 512L * 1024 * 1024;
    public int MaxClusterTupleCount { get; init; } = 1_000_000;
    public bool EmitUnusedTransitionWarnings { get; init; } = true;
    public ICompilationCache? Cache { get; init; }
    public static CompilationOptions Default { get; } = new();
}

public interface ICompilationCache
{
    bool TryGet<T>(string key, out T? value) where T : class;
    T GetOrAdd<T>(string key, Func<T> factory) where T : class;
    CompilationCacheStatistics Statistics { get; }
}

public sealed record CompilationCacheStatistics(int Hits, int Misses, int Capacity);
```

- **Synchronous and pure.** Compilation is CPU-bound with no I/O; `Compile` is synchronous, takes a
  `CancellationToken`, and returns a complete result. No `Task`/`ValueTask`/`IAsyncEnumerable`/`TimeProvider`/file
  path/serializer-to-stream API is exposed.
- **Stateless service.** With `Cache` null the compiler holds no mutable state and may be reused concurrently;
  `ModelCompiler` is the default. `EnableStageCache = false` disables internal caching and ignores `Cache`.
- **Limits.** `MaxRuleCount`, `MaxEnergyTableBytes`, and `MaxClusterTupleCount` are hard limits failing with `CMP006`
  before allocation; `MaxClusterTupleCount` cannot raise the reducer's fixed 1,000,000-tuple ceiling. Advisory limits
  emit `CMP010`. Defaults are guardrails, not physics constants.
- **Exceptions only for programmer errors and cancellation.** Null project, invalid options, arithmetic/contract
  invariant violation, or a caller-cache contract violation throw; user-data problems return diagnostics with
  `Status = Failed` and `Model = null`. `Succeeded` with a model is valid with warning-only diagnostics. Cancellation
  never returns a partial result.
- **No contracts dependency.** The internal model uses typed IDs and immutable records; later layers map it to
  contract DTOs. Contracts may reference Compilation, never the reverse.

### 2. Validation boundary

- `Compile` assumes a project that passed the validation pipeline; it does not run validation, accept a validation
  result, or add a validation stage (that type lives in Packages, which Compilation must not reference). Build
  orchestration owns the build-stage adapter and maps a failure to the build error model (exit 4). `validate` never
  compiles.
- Compilation is still defensive: each stage calls the same narrow Core/Symmetry service the validator uses. If a
  service rejects input, the compiler fails closed with `CMP001`, adds the source diagnostics to `Diagnostics`, and
  their paths to `Related`. It does not re-author validation rules or emit a second validation report.
- Compile diagnostics are a separate list from validation diagnostics; build orchestration merges the two.
- Validation statistics remain advisory; the compilation report is authoritative for compiled counts.

### 3. Pipeline stages

Stages are pure functions over the immutable context; expensive independent work may run in parallel, but output order
is canonical.

| # | Stage | Output | Cache-key inputs | Diagnostics |
| ---: | --- | --- | --- | --- |
| 1 | Resolve | catalogue, setting, cell geometry, encoder, sorted particles/sites | not cached (cheap) | `CMP001`, `CMP002` |
| 2 | Structure/P1 | P1 positions, site mapping, orbits, stability partition, cell vectors, interaction range | catalogue, contract, structure hash | `CMP002`; forwarded `STR` |
| 3 | Environments | stable/unstable environments, pair-image candidates, applied filters | energy hash, structure hash, catalogue, contract | `CMP003`; forwarded `ENM` |
| 4 | Pairs | directed geometries, shared energy IDs, chiral links, pair links | energy hash, structure hash, catalogue, contract | `CMP003` |
| 5 | Clusters | point groups, canonical tuples/codes, tables, links | energy, structure, cluster IDs, allowed occupations | `CMP003`, `CMP006` |
| 6 | Rules | collections, materialized directions, abstract state-triplet rules, forward/inverse/dependent counts | active-transition-set hash, transition closure hashes, structure hash, particle order, catalogue, contract | `CMP004`–`CMP008` |
| 7 | Encoding | jump collections/directions/rules, count/mapping tables, tracker definitions, derived intent | canonical model hash (`ProjectHasher.Compute`, covering structure/particles/energy geometry/rules/simulations/runtime settings) + structure hash; no parameterization/document hash | `CMP006`, `CMP009`, `CMP010` |
| 8 | Indexing | dense indices, stable IDs, lookup maps, runtime-default snapshot | structure, particle, energy, table, rule, simulation hashes | `CMP006`, `CMP011` |
| 9 | Signing | `ModelSignature` | canonical projection bytes (runtime settings excluded) | `CMP011` |
| 10 | Report | counts, timings, input hashes, cache statistics, summary | — | — |

- `Resolve` is cheap and always runs; it is not cached by a whole-model hash, so energy/transition edits cannot force a
  misleading reuse.
- Structure calls the public preview service, `CellGeometry.TryCreate`, and `UnitCellVectorEncoder.TryCreate` with
  reference sites sorted by `CellSiteId`; it never re-sorts canonical P1 order.
- Environments, pairs, and clusters call the **same public Symmetry services as the energy preview**
  (`IEnergyGeometrySampler`, pair reduction, point group, cluster reduction); the compiler adds table allocation,
  canonical order, dense particle indices, and links.
- Rules use the public path resolver and the authored transition model; point-level expansion uses
  `TryResolvePoint`/`TryResolvePath`.
- Encoding and indexing are the only stages assigning dense indices; signing is a pure projection; the report never
  affects the signature.

### 4. Structure, pairs, and clusters

- **Particle index.** 0 = void, then ascending `ParticleId.Value`. This is deliberately not the preview's particle
  order; tests pin the mapping so state codes cannot diverge.
- **Position index** is the canonical P1 order; **site index** is ascending `CellSiteId.Value`, fed to the encoder so
  `ExpandedSite.ReferenceSiteIndex` is stable (`site_index` is the reference-site index, not P).
- Structure output: cell vectors in Å, P1 positions `[cellA, cellB, cellC, P]`, owning site index, stability,
  allowed-particle mask, orbit membership, and the reference-site table.
- Environments: one stable plus the effective unstable environments; each carries its selectable particle mask, pair
  links, cluster links, and update particle ids.
- Pair sampling calls the sampler with cell counts 1×1×1 (the model is per unit cell; counts affect only the cache
  key). The sampler applies cutoff, filters, 1 fm buckets, reference-site-level symmetry reduction (one interaction
  set per reference-site pair shell across all P1 copies and, for stable pairs, both directions), and chiral
  linking; the compiler re-sorts tables by `(distanceBucket, targetP, cellA, cellB, cellC)` then centre/partner
  index. Geometry IDs are content hashes, not table order.
- Pair geometries carry `GeometryId` (SHA-256 over centre/partner site and P, offset, distance bucket), `EnergyId`
  (shared table identity: the lexicographically smallest `GeometryId` among all directed geometries in the
  reference-site shell, including P1 copies and both directions/chiral partner), and `ChiralPartnerGeometryId`
  (reciprocal chiral links only). Each geometry's `Offset` is the sampled shell representative offset (exposed by
  `PairInteractionPreview.RepresentativeOffset`), never a fresh minimum image of the two base positions, so it
  agrees with the `GeometryId` projection, distance bucket, and runtime link images for multi-image shells.
  Stable tables (chiral or achiral) are symmetric under particle exchange `(p,q)↔(q,p)`; reciprocal chiral
  partners share one table; unstable–stable pairs are asymmetric, ordered, and compiled per unstable environment.
- The pair table is $n_{particles}^2$, row-major `[centerParticle][partnerParticle]` in eV; unrealisable combinations
  are zero and the environment mask is authoritative. One link per periodic image is emitted (the compiler expands
  `PairShell.EquivalentImages`), so the four-field link projection signs every image; multi-image shells change the
  signature fixtures. The solver applies the documented 0.5 pair correction.
- **Cluster compilation.** Resolve the centre and every offset to one canonical P1 position (minimizing-shift rule),
  and each surrounding position to its owning stable site and allowed set. Build `[center, offsets…]` and call the
  reducer, which owns $G_0$, $G_{set}$, $G_{seq}$, $P$, canonical tuples, 6-bit codes, and the expansion map. Map its
  invalid-input exception to `CMP003` and its bounded-enumeration exception to `CMP006`. Pre-check the raw tuple count
  with saturating arithmetic against `MaxClusterTupleCount` and the fixed 1,000,000 ceiling.
- Occupation codes are `ulong`, 6 bits per site, site 0 least significant, up to 9 sites, high bits zero; particle
  indices ≤ 63.
- A cluster table is shared by all symmetry-equivalent centres; stable ID is
  `SHA-256("mocassin/cluster-energy-id/v1" || clusterId || centerSiteId || canonical geometry hash)`. It stores
  `occupation_codes` ascending, `energies` (0.0 until parameterization), and `particle_table_mapping` (one row per
  allowed centre particle, ascending compiled index). Contributions are counted at the centre only; the environment
  link stores the table index and the owning byte position. Preserve chiral distinctions.

### 5. Transition rule compilation

For each kinetic/Metropolis transition referenced by at least one simulation:

1. Resolve the path (kinetic) or two sites (Metropolis); errors are `CMP007` with the source `TRN` diagnostic.
2. Build relative encodings `relative[i] = (encoding[i] − encoding[0])`; node 0 is `(0,0,0,P0)`.
3. Expand under every setting operation, re-resolve to canonical `(P, offset)`, and merge only paths whose
   fractional displacement sequences match and whose starts differ by a pure lattice translation of the setting
   (a centering operation whose linear part is the identity). Rotational and mirror images remain distinct
   materialized directions. The representative is the lexicographically smallest sequence.
4. Emit one materialized direction per orbit; record every merged start in `EquivalentStartPositions` and map the
   direction into every matching `jump_count`/`jump_mapping` bucket. Single-start directions keep the empty
   equivalent-start list so existing signatures are unchanged.
5. A direction owns its geometry: `movement[i]` is the fractional tracking displacement of the particle occupying
   path node `i`, `pathVector`/`length` are its Cartesian net vector/magnitude, and `node_displacements[i] = x_i −
   x_0` is the fractional P1 field geometry relative to the start node. `movement` is materialized from the
   collection movement pattern computed once from the authored chain/stability sequence (the chain's prototype
   species flow when it conserves the symbol multiset, otherwise the abstract connector/stability mapping) applied
   to the direction's absolute path nodes. Directions are deterministic and field-independent; they carry no
   field scalar.
6. `mobile_tracker_order` is the per-rule mobile identity permutation derived from the rule's actual S0->S2
   endpoint state flow in path order: within each particle symbol, source and target occurrences are paired in
   ascending path-node order, and when the endpoint multisets of individual particle ids match, occurrences of the
   same particle id are paired first (so distinct charge states exchanging sites keep their identities);
   structural-void nodes pair in path order. Entry `i` is the destination node that receives the pre-state
   identity of node `i`. Explicit reverse transitions therefore get the inverse orientation from their reversed
   states, and an automatically generated inverse rule is derived from its swapped S0/S2 endpoints. For example,
   interstitialcy5 forward yields `[2,1,4,3,0]`, its explicit reverse yields `[4,1,0,3,2]`, vehicle5 forward and
   reverse yield `[1,0,2,4,3]`, and a polaron charge-state exchange yields `[1,0]`. It is independent of the
   global-tracker `tracker_order` and follows physical identity through spectator nodes.

**State triplets and conservation.** Stable nodes choose one effective directed state-change option (S0 start, S2
end). A stable `[D, A]` pair is interchangeable: it contributes both `D → A` and `A → D`. When the chain already
references both directions as separate state changes, each position keeps its authored direction and is not mirrored
again; pairs involving the implicit void are never mirrored, and a void donor remains allowed only for an authored
reverse vacancy pair. Equivalent ordered options from duplicate reverse entries are deduplicated, so explicit
forward/reverse fixtures produce no duplicate rules or `CMP004`. Unstable nodes have S0/S2 void and S1 the single
`[D, ∅]` donor; stable nodes have S1 void. Mass conservation: the non-void symbol multiset in S0 equals S2. Charge
conservation: total S0 charge equals S2 within 1e-9. Rejected combinations are counted by reason and never emitted; a
transition with no valid rule emits `CMP005` and fails.

**Abstract rules and materialized directions.** Rule generation is per collection and independent of direction
geometry. An abstract rule owns the state triplet `(S0, S1, S2)`, frequency, global `tracker_order`, and
`mobile_tracker_order`; it never carries `movement`, path geometry, or a Cartesian field vector. The unique key is
`(collectionIndex, state0)`; a shared `state0` with a differing outcome (state triplet or mobile identity flow) is
`CMP004`, while identical outcomes merge into one rule shared by every compatible direction. Rule generation
expands the accepted state-change choices for the chain once per transition; `GeneratesReverse` adds the reversed
state triplets unless the reverse is an authored explicit transition that generates its own rules. A rule receives
`IsInverse = true` only when the automatic inverse orientation first introduces that abstract outcome; when an
inverse expansion coincides with a forward rule or direction, the deduplicated rule/direction keeps its forward
provenance. `Direction.IsInverse` records orientation provenance independently of the rule. Symmetry-expanded
rotational or orbital directions that share a start and `state0` therefore all resolve to the same abstract rule.
`rule_id` is a dense `u32`; `RuleGeometryId` is a domain-separated SHA-256 over transition kind/id, pattern, and
the three states (`mocassin/rule-geometry-id/v2`), with no direction-specific input. Every rule defaults to
`FrequencyHz = 1e13`; parameterization replaces it and the package writer stores the absolute `frequency_hz`.
Derived association/dissociation/vehicle flags are inspection-only. Extra direction instances sharing one abstract
rule are counted as dependents for reporting (`sum over rules of collection direction count − 1`); they are never
materialized as duplicate rules.

**Charge-transport convention.** The rule supplies node-wise endpoint charge changes and the selected direction
supplies the path geometry:

$$\begin{aligned}
\Delta q_i &= q(S2[i]) - q(S0[i]) &&(\text{void has charge }0)\\
d_i &= x_i - x_0 = \mathrm{node\_displacements}_i &&(\text{fractional P1, node 0 is }0)\\
\text{transport}(\text{direction}, \text{rule}) &= \sum_i \Delta q_i\,\mathrm{ToCartesian}(d_i) &&(e\cdot\text{Å})\\
\text{pathVector} &= \sum_i \mathrm{ToCartesian}(\text{movement}_i) &&(\text{direction display/tracking only})\\
\text{field} &= -\tfrac{1}{2}(|E|/kT)(\text{transport}\cdot\hat{e})
\end{aligned}$$

Because closed transitions conserve charge ($\sum_i \Delta q_i = 0$), using $x_i - x_0$ is identical to the
absolute-origin endpoint moment $\sum_i \Delta q_i x_i$ and is translation-invariant. Unchanged-charge nodes
contribute nothing; void contributes no charge. A single charge moving by $\Delta x$ gives $q\Delta x$; a
vacancy hop has the correct sign; an identical-ion exchange is zero; a distinct-charge exchange is non-zero; a
charge change at a fixed site contributes through the endpoint moments. One rule shared by different rotational
directions yields a different transport vector per direction, and arbitrary field directions are handled by the
dot product. `pathVector` is never used for the field. A package written before `node_displacements` existed
remains readable, but nonzero-field evaluation fails closed with a rebuild diagnostic instead of trusting a
stored vector.

### 6. Simulation encoding and derived intent

- One KMC collection per distinct kinetic transition used by a KMC simulation, shared across simulations; carries the
  transition ID, mobile particle mask, rule IDs, and direction IDs. One MMC collection per Metropolis transition;
  partner cell selected uniformly by the MMC engine; no field, pre-run, S1, or trackers.
- Directions carry `object_id` (stable SHA-256), representative `position_id`, `collection_id`, relative path,
  fractional movement, Cartesian path vector/length, fractional `node_displacements` field geometry, inverse flag,
  and equivalent-start provenance in inspection. Negative offsets are normalized by the solver.
- Rules carry dense `rule_id`, stable `rule_geometry_id`, collection, the three states, default frequency, null
  static correction, global `tracker_order` code, mobile identity `mobile_tracker_order` permutation, and
  inverse provenance. State codes use 6 bits per node, node 0 least significant; `tracker_order` uses `0xFF` for
  non-mobile nodes; `mobile_tracker_order` is a path-node identity permutation derived from the rule's S0->S2
  endpoint state flow. Rules carry no movement or field vector.
- `jumpCount[position][particle]` is the number of selectable directions; `jumpMapping` lists direction indices in
  relative-slot order; a direction appears only when at least one rule can start from that particle. Zero means
  blocked.
- Selection optimizers are exposed as compiled masks; job expansion binds them to `(position, particle)` and computes
  the dual-DOF predicate. Optimizers are not part of the model signature.
- MMC interaction range is `[maxCellA, maxCellB, maxCellC, 0]`, derived from the maximum cutoff and interplanar
  spacings plus one boundary cell.
- `CompiledSolverIntent(Kind, UseDualDofCorrection, UsePrerun, PreRunMcsp)` is stored per simulation.
  `UsePrerun = Kind == Kmc && PreRunMcsp > 0`; `UseDualDofCorrection = Kind == Kmc` by default (the original job
  builder's behaviour). Job expansion may clear it only with a recorded optimizer rule. The package writer composes
  the flag word; Compilation never references it.

### 7. Compiled model and data contract

```csharp
public sealed record CompiledModel(
    int FormatVersion, string ModelSignature, string SymmetryContractVersion,
    string SpaceGroupDataVersion, string SpaceGroupDataSha256,
    CompiledParticleTable Particles, CompiledStructureModel Structure,
    CompiledEnergyModel Energy, CompiledTransitionModel Transitions,
    ImmutableArray<CompiledSimulation> Simulations);
```

- Particles: symbols, charges, vacancy flags, count; index 0 void. Structure: cell vectors, P1 positions, site table,
  environments, interaction range, tracker counts. Energy: pair and cluster tables — site energies are **not**
  compiled here; they are template-owned values (spec-09/ADR 0020) that parameterization resolves per
  `[position][particle]` and the writer persists. Transitions: collections, directions, rules, jump count/mapping,
  tracker definitions/mappings.
  Simulations: ID, kind, active collection indices, runtime-default snapshot, solver intent, tracker models.
- Persisted in `.msl`: geometry/rules/encoding, parameterized values, symmetry/catalogue provenance, both signatures.
  JSON-inspectable only: stable geometry/rule IDs, expansion maps, equivalent-image lists, hashes, timings, cache
  statistics, derived flags, compiler version, index→stable-ID mapping.
- Data-contract clarifications: top-level `model_signature` is the compiled signature while `signature` is the
  parameterization signature; `frequency_hz` is the absolute parameterized value (per-job factors are solver-derived);
  direction movement/path vector/length and `node_displacements` are authoritative, while the rule stores the
  state triplet and charge-independent chemistry and the solver derives the per-direction transport vector at
  runtime;
  `tracker_models` are definitions; `interaction_range` is the MMC update cube and environments carry links/update
  particle ids.

### 8. Indexing, stable IDs, signatures, determinism

- `ParticleIndex`: 0 void then ascending ID. `PositionIndex`: canonical P1. `SiteIndex`: ascending site ID.
  `PairTableIndex`: canonical reference-site shell order then centre/partner; one table per `EnergyId` (the
  reference-site pair shell shared by all P1 multiplicity copies). `ClusterTableIndex`:
  ascending cluster ID then geometry hash then code. `TransitionIndex`: kinetic then Metropolis ascending ID.
  `JumpCollectionIndex`: transition order. `JumpDirectionIndex`: collection then canonical relative path.
  `RuleIndex`: collection then the three states. `GlobalTrackerIndex`:
  `(collection, particle)` ascending, no void. `StaticTrackerIndex`: `position·(particleCount−1)+(particle−1)`.
- All indices are dense from 0 with no gaps/reuse; lookup maps freeze after signing; dense indices are valid only
  inside one compiled package and are recorded with the signature.
- Stable IDs: pair `GeometryId`/`EnergyId`; cluster energy ID
  `SHA-256("mocassin/cluster-energy-id/v1" || clusterId || centerSiteId || geometry hash)`; rule `RuleGeometryId`
  `SHA-256("mocassin/rule-geometry-id/v2" || transitionKind || transitionId || pattern || state0 || state1 ||
  state2)`. Stable IDs are never table indices.
- Signatures:

$$\begin{aligned}
\text{ModelSignature} &= \mathrm{SHA256}(\text{"mocassin/model-signature/v1"}\,\|\,0x00\,\|\,\text{canonical
projection})\\
\text{Parameterized.Signature} &= \mathrm{SHA256}(\text{"mocassin/parameterization-signature/v1"}\,\|\,0x00\,\|\,
\text{canonical(ModelSignature, values)})
\end{aligned}$$

  The model projection covers particles, structure/P1, environments, pair/cluster geometry and table shapes, rules,
  jump encoding, tracker definitions, active-collection selection, indexing rules, the symmetry contract, and the
  catalogue version/SHA. It excludes runtime simulation settings, parameterization values, timings, diagnostics, file
  names, and cache state. Layout:

```text
[ format_version, symmetry_contract_version, space_group_data_version, space_group_data_sha256,
  particles, structure, energy, transitions, simulation_encodings ]
```

  The existing `signatures.model` (`model-v1`) entry is finalised with a golden vector; no second compiled-model entry
  is added. The encoder is hand-coded in Compilation because it cannot reference Contracts. `mobile_tracker_order`
  is emitted on compiled rules and in the payload but is not a new signature input: it is derived from the rule's
  actual S0->S2 endpoint state flow and the existing projection continues to bind the rule's global `tracker_order`
  and all state/path/movement fields.
- A model-signature change invalidates templates; a parameterization-only change changes the package model signature
  but not the compiled signature. Adding/removing a simulation or changing its active-transition set changes the
  compiled encoding and signature; runtime-only setting changes do not.
- Determinism: same project + options + versions ⇒ byte-identical inspection JSON and identical signature across runs
  and supported platforms. Canonical ordering, invariant formatting, normalized doubles, and stable sorting are
  mandatory. Distances are used only for 1 fm buckets and display; the signature records buckets and indices. All
  projected floats are quantized to 12 decimals with round-half-away-from-zero before persistence and signing; no
  parallel floating-point reduction, FMA-dependent accumulation, or hash-order iteration affects output. Windows/macOS
  golden runs are manual platform gates; Ubuntu is automatic.

### 9. Caching and invalidation

- Default cache lifetime is one `Compile` call; the compiler creates a bounded stage cache and releases it on return.
  An optional caller-owned cache may be kept per build/session; it is the caller's lifetime and must be thread-safe.
  The compiler never uses a static/process-wide cache.
- Thread safety: immutable entries, concurrent dictionary with single-flight insertion and bounded capacity;
  insertion order never affects results.
- Keys are `domain | catalogue version | catalogue SHA | symmetry contract | stage-specific content hashes`:
  structure hash; energy geometry hash (`ComputeEnergy`, environments/clusters only)+structure for
  environments/pairs; +cluster IDs+allowed occupations for clusters;
  active-transition-set + transition closure + structure + particle order for rules; canonical model hash
  (`ProjectHasher.Compute`, model content and runtime simulation settings, excluding parameterization templates,
  job/build templates, view settings, and metadata) + structure for encoding; +all table hashes for indexing;
  canonical bytes for signing.
- `ProjectHasher.ComputeSimulationSelection` hashes simulation IDs, kinds, and authored-order transition references;
  it is the cache input that makes a reference change alter the rule set.
- Invalidation graph: structure/particle edits rebuild everything; energy geometry edits (stable/unstable
  environments, filters, clusters) rebuild environments/pairs/clusters/encoding/indexing/signing but reuse structure
  and rules; template site-energy value edits change nothing in the compiled model or the energy cache key
  (`ProjectHasher.ComputeEnergy` covers environments and clusters only) and reuse the cached structure, rules,
  encoding, and signing stages (encoding keys on the canonical model hash, not the project document hash, so
  parameterization/template/view/metadata edits do not invalidate it); transition or active-set edits rebuild
  rules/encoding/indexing/signing; runtime-only settings rebuild encoding/indexing; catalogue/contract changes
  rebuild all.
- Cache statistics are never signed. A cached entry is accepted only when key echo, format version, lengths/bounds,
  and content hash match; a mismatch recomputes and emits `CMP012`.

### 10. Diagnostics, report, cancellation, performance

| Code | Severity | Rule |
| --- | --- | --- |
| `CMP001` | Error | Required precondition failed; source diagnostics forwarded |
| `CMP002` | Error | Structure cannot be encoded/P1-expanded |
| `CMP003` | Error | Pair/cluster geometry cannot be resolved |
| `CMP004` | Error | Two rules in one collection share `state0` but differ in outcome |
| `CMP005` | Error | A transition produces no valid rules after conservation filtering |
| `CMP006` | Error | A configured limit (rules, tuples, tables, indices, memory) is exceeded |
| `CMP007` | Error | A path cannot be expanded into compiled directions |
| `CMP008` | Error | Conservation cannot be evaluated (non-finite charge or missing particle) |
| `CMP009` | Warning | An unreferenced transition was not compiled; suppressible |
| `CMP010` | Warning | Advisory rule/table budget exceeded without the hard limit |
| `CMP011` | Error | The model cannot be signed |
| `CMP012` | Warning | A cached stage failed its integrity check and was recomputed |

`CompilationDiagnosticCodes` owns the constants and `CompilationDiagnosticCatalog` the descriptors; the composed
catalogue includes them. Tests prove every constant is registered once, the union has no duplicates, and docs cover
every code. `CMP001` wraps a source diagnostic without replacing its severity/path; `CMP004` names both identities.

`CompilationReport` contains compiler/model/symmetry/catalogue versions; input hashes (model, structure, energy,
transitions, simulations, active set); counts for particles, positions, stability partition, sites, environments, pair
images/geometries/tables, chiral pairs, clusters/tables/occupations, transitions, collections, directions, rules,
forward/inverse/dependent and rejected-by-reason counts, trackers, and estimated bytes; per-stage status/count/elapsed;
cache statistics; and a human summary. Timings, cache statistics, and summary are excluded from the signature and from
golden byte comparisons.

- Cancellation is checked at every stage boundary and before each top-level unit; the Symmetry services are atomic per
  call, so the 250 ms responsiveness target applies between checks.
- `MaxDegreeOfParallelism = 1` disables parallelism. Independent per-position pair/cluster work and per-transition
  direction/rule enumeration may run in parallel with local buffers; merge and sort before assigning indices; never
  parallelise floating-point reductions or signing.
- Enforce all hard limits before allocation with saturating arithmetic; a breach is a diagnostic, not an OOM.
- Benchmark class (8 cores, 32 GB, SSD, .NET Release, Ubuntu): ceria compiles in < 1 s; a 10k-position model in < 30 s
  with < 2 GiB managed memory. The gating CI test asserts a 90 s shared-runner smoke bound; the measured target stays a
  local benchmark result.

### 11. Compile ownership and JSON inspection

The compiler ships a library and test harness only; build orchestration owns the CLI. `CompiledModelJson.Write`
(pure, returns UTF-8) is the canonical `compiled-inspection-v1` projection containing stable IDs, counts, index maps,
and provenance that are not persisted; it is not a format contract. The `compile` command loads and validates, calls
the compiler, writes the inspection if requested, and maps failures to the build error model.

## Interfaces and contracts

- `Compile` is synchronous, pure, and returns `CompilationResult`; invalid user data yields `Failed` with null model.
- The stage order is fixed: Resolve always runs; Encoding/Indexing assign dense indices; Signing is canonical; Report
  is never signed.
- Dense index rules and stable ID formulas are package contracts.
- The model signature excludes runtime settings and parameterization values; the parameterization signature extends
  it with values.
- `CMP` codes, severities, and ownership are stable API.
- `CompiledModel` is internal to Compilation; the persisted payload is the parameterized contract DTO of spec-09/11.

## Acceptance criteria

Ceria compiles to the expected P1 positions, one stable Ce–O pair table across 12 P1 directed shells and one
unstable pair table across 24 P1 copies, the cluster set, and the oxygen migration rules; Barium zirconate compiles
to four reference-site pair tables (all achiral/self-inverse) and the P1/P4mm/Step 11 chiral fixtures keep their
reciprocal chiral links. A 2-site MMC
model compiles forward and inverse rules. A 3-site migration compiles forward/inverse rules including a chiral case and
keeps the KMC dual-DOF default. A single authored stable `[D,A]` pair compiles to the same signature, rule count, and
both directed occupancy outcomes as an equivalent explicit `[D,A]` plus `[A,D]` fixture. An explicit forward/reverse
state-change pair stays deduplicated and produces no duplicate rules or `CMP004`; stable void pairs and self pairs
contribute only their authored direction, while a same-symbol/different-charge pair mirrors both directions by
particle ID. A 5-site vehicle compiles unidirectional rules only. A 5-site interstitialcy with an
explicit spectator self state change at its interior stable centre compiles and keeps its explicit reverse. A
centred-group project merges only proven lattice-translation starts, keeps rotational variants distinct, maps into
every matching bucket, and leaves single-start signatures unchanged. Rule generation enforces the stability/void
pattern and conservation with reported rejection counts. Charge transport gives $q\Delta x$ for a single charge, the
correct vacancy sign, zero for identical-ion exchange, and non-zero for distinct-charge or non-collinear paths. Rotational/symmetry-expanded
directions sharing a start and `state0` map to one abstract rule; `CMP004` remains only for genuinely differing
abstract outcomes. Every direction/rule is reachable through the jump tables and uniquely selectable per
`(position, particle, slot)`. Trackers are emitted for KMC, absent for MMC. The model signature is stable, excludes
runtime/parameterization values, and changes exactly with geometry/rules/encoding. Recompilation yields byte-identical
JSON/signature on Ubuntu, with Windows/macOS manual gates. Stage caches reuse unaffected stages and never change
output. Ceria compiles < 1 s; 10k positions < 30 s/< 2 GiB with a 90 s CI smoke bound. Cancellation returns no partial
model and leaves the project unchanged. Every `CMP` code has a descriptor, docs anchor, and emission test.

## Test strategy

| Test | Assertion |
| --- | --- |
| P1/particle mapping | Compiled positions match the encoder; 0=void then authored-ascending indices map explicitly; preview matrix order never leaks into state codes |
| Pairs | Counts, distances, multiplicities, chiral links, table order match brute force; reference-site shells share one `EnergyId` across P1 copies/directions; stable tables are symmetric under particle exchange; equivalent images share buckets; boundary images included with the 1 fm margin; representative offsets match previews; counts equal the energy cost/pair preview |
| Clusters | Canonical tuples/codes match exhaustive oracles; expansion maps complete; rows, code order, mapping, and zero defaults exact |
| Rules | S0/S1/S2, stability roles, conservation, rejection counts, forward/inverse/dependent counts; ambiguity fails with both identities |
| Pair symmetry | Single authored stable pair matches the explicit forward/reverse signature and rules; explicit pairs produce no duplicates or `CMP004`; void and self pairs do not mirror; same-symbol charge pairs mirror by particle ID |
| Charge transport | Single charge → $q\Delta x$; vacancy sign; identical-ion zero; distinct-charge and non-collinear non-zero; rotational directions sharing one rule get direction-specific field terms for arbitrary field axes |
| Vehicle/interstitialcy | Unidirectional only; explicit reverse kept; KMC dual-DOF default; spectator self change accepted at an interior stable centre |
| Centred groups | Translation-equivalent starts merged, rotational variants distinct, cross-bucket mapping, single-start payload pinned |
| Rule/direction split | SG225 ceria compiles to 2 abstract rules and 12 directions with no `CMP004`; orthorhombic rotational directions share a start and `state0` with direction-specific field geometry; direction fields survive package/Rust solver round-trips |
| Intent/MMC | KMC default true, MMC false; two-site exchanges with no S1/field/pre-run/trackers |
| Encoding/trackers | Jump count/mapping/tracker tables dense and reachable; 3-site migration stays symmetric, interstitialcy5 forward/explicit-reverse carry `[2,1,4,3,0]`/`[4,1,0,3,2]`, vehicle5 carries `[1,0,2,4,3]`, and polaron exchange carries `[1,0]`; `tracker_order` remains the global tracker index |
| Signature | Known vectors; runtime and parameterization changes do not alter the model signature |
| Determinism | Byte-identical JSON/signature across runs; Ubuntu automatic, Windows/macOS manual golden |
| Cache | Recording cache proves the invalidation graph after a one-domain edit, including that a template site-energy edit reuses the structure/rules/encoding/signing keys and leaves the compiled model byte-identical |
| Diagnostics | Every `CMP` code has severity/path/hint/catalogue/docs coverage |
| Cancellation | Cancelled compile returns no model and does not mutate the project |
| Performance | Ceria < 1 s; 10k < 30 s/< 2 GiB (benchmark class; 90 s shared-runner smoke bound) |

## Dependencies

Depends on spec-02 (P1 encoder, reduction primitives), spec-03 (structure), spec-04 (transitions/path resolver),
spec-05 (sampler, energy hash, geometry/energy IDs), spec-06 (simulations), and spec-07 (validation boundary).
Constrains spec-09 (`CompiledModel`, signatures), spec-10 (compiled indices), spec-11 (payload), and spec-12
(orchestration). Depends on `../adr/0002-rust-solver-boundary.md`, `../adr/0010-canonical-messagepack-signatures.md`,
and `../adr/0012-transport-and-msd-definitions.md`.

Resolved by the transition rule/direction split: rotational/symmetry-expanded directions are full materialized
directions resolved to abstract `(collection, state0)` rules, and dependent direction instances are counted in
`CompilationCounts.DependentRules` without emitting duplicate rules. Open question: the package verifier's cluster
byte-position bound is a package-writer concern, not a compiler defect.

## Risks

| Risk | Mitigation |
| --- | --- |
| Rule combinatorics explode | Early conservation pruning, hard limits, cancellation, per-transition counts |
| Ambiguous `state0` lookup | Compile-time uniqueness check with both identities |
| Reduction diverges from preview | Shared sampler kernel and explicit count cross-check tests |
| Chiral handling | Reciprocal-orbit rule, shared `EnergyId`, explicit tests; self-inverse reference-site shells stay achiral |
| Per-P1 table fragmentation | Reference-site-level shell grouping shares one table across P1 multiplicity; ceria/BZO parity and exchange-symmetry tests |
| Signature boundary mixes geometry and values | Separate model and parameterization signatures with proof tests |
| Cache invalidation bugs | Content-hash keys, per-compilation default, recording-cache tests, no static cache |
| Charge-transport convention | Endpoint-moment vector with single-charge, vacancy, exchange, and non-collinear tests |
| Centred-group direction explosion | Merge only proven lattice-translation starts and record all equivalent starts |
| Dense index drift | Documented rules, golden JSON, signature covers index inputs |
| Compile-time budget | Pre-allocation estimates with saturating arithmetic and hard limits |
