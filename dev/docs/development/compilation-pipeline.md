# Compilation Pipeline

Compilation is a pure, staged pipeline. Each stage has explicit inputs, outputs, and cache boundaries; no stage
performs file I/O or UI work. Spec-02 owns the symmetry kernels, spec-04 the transition input, spec-05 the
energy input and shared sampling kernel, spec-06 the simulation input, and spec-07 the validation gate. Spec-08
adds the compiler that composes those inputs into a deterministic `CompiledModel`.

## Stage order

```text
validated Project
  → resolve (catalog, setting, cell, encoder, sorted particles/sites, simulations)
  → structure / P1 expansion
  → environments and pair-image sampling
  → pair reduction, chirality, pair tables
  → cluster geometry and permissible reduction
  → transition direction expansion and rule generation
  → simulation encoding (collections, directions, rules, mappings, trackers, intent)
  → dense indexing and stable IDs
  → canonical model signature
  → report
```

Spec-09 adds parameterization values and the parameterization signature; spec-10 adds jobs/lattices; spec-11
writes the `.msl` package and composes the `SolverJobFlags` word; spec-12 owns build orchestration and the
`mocassin` CLI. Spec-09 does not change the compiler: it consumes the compiled identities and tables.

## Compiler API and purity

```csharp
namespace Mocassin.Compilation;

public interface IModelCompiler
{
    CompilationResult Compile(
        Project project,
        CompilationOptions? options = null,
        CancellationToken cancellationToken = default);
}
```

- Compilation is CPU-bound and synchronous. It returns a complete `CompilationResult` and takes a
  `CancellationToken`. Spec-12 wraps it in the async build event stream. `Mocassin.Compilation` has no
  `Task`, file path, stream, serializer-to-file, or `Mocassin.Packages`/`Mocassin.Contracts` dependency.
- User-data problems produce `Diagnostic` values and `Status = Failed`; programmer errors, contract
  violations, and cancellation throw. Cancellation returns no partial model.
- The compiler assumes a project that passed `ProjectValidationPipeline`. It does not run the validation
  pipeline, does not consume `ValidationResult`, and does not expose an `IValidationStage`. Spec-12 owns the
  Build validation stage and maps compilation failures to the build error model.
- Stage services may reject invalid input defensively; the compiler then emits `CMP001` and copies the source
  `STR`/`TRN`/`ENM`/`SIM` diagnostics into `Related` instead of re-authoring them.
- The GUI energy compile preview (`Mocassin.Packages.Energy.EnergyCompilePreviewService`) runs
  `ProjectValidationService.Validate` first and then this same `ModelCompiler`; it adds no stage, writes nothing,
  and returns the compiler's `CompilationReport.ModelSignature` (or null with diagnostics on failure).

## Stage details

### Resolve and structure

- Resolve the catalog setting with `IStructurePreviewService.TryResolve`, the cell with
  `CellGeometry.TryCreate`, and the encoder with `UnitCellVectorEncoder.TryCreate`.
- Reference sites are sorted by `CellSiteId` before encoding, so `ExpandedSite.ReferenceSiteIndex` is stable.
  Particle index `0` is void; authored particles are sorted by `ParticleId`.
- The canonical P1 order remains the spec-02 contract: expand, trim, exact-grid deduplicate, sort by
  fractional `(a,b,c)`, assign `P`.
- The compiled structure records the cell vectors, P1 positions `[cellA, cellB, cellC, P]`, owning site index,
  stability, allowed-particle mask, orbit membership, environments, interaction range, and tracker counts. Each P1
  position also carries its exact canonical fractional coordinate; the `.msl` writer emits it as the additive
  optional `fractional` member, which the solver uses to reconstruct translated equivalent path-node positions for
  mobile classification. A legacy cross-bucket package whose classification needs those translated nodes but lacks
  `fractional`/`node_displacements` fails closed at solver initialization with a rebuild error.

### Environments and pairs

- One stable environment plus effective unstable environments (authored or inherited stable cutoff).
- Pair sampling uses `IEnergyGeometrySampler`/`EnergyGeometrySampler` with unit-cell counts. That kernel owns
  radial search, `1 fm` buckets, the `cutoff + 1 fm` margin, filters, `G0` reduction, reference-site-level shell
  grouping (one interaction set across equivalent P1 copies and stable directions), and chiral linking; stable
  tables are symmetric under particle exchange and preserve the directed P1 shells as multiplicity/image metadata.
- The compiler allocates pair tables, maps directed geometries to shared `EnergyId` values, and re-sorts the
  tables into canonical shell order `(distanceBucket, targetP, cellA, cellB, cellC)`, then center/partner site
  index. Table order is not derived from the preview's display order. Each compiled geometry keeps the sampled
  shell representative offset from the preview (`PairInteractionPreview.RepresentativeOffset`); it does not
  recompute a minimum image from the base positions, because a multi-image shell can have a representative offset
  that differs from that minimum image and must still match its `GeometryId` and distance bucket.
- Pair tables are `n_particles × n_particles` row-major in eV, one per shared reference-site `EnergyId`
  (`EnergyId` is the smallest member `GeometryId`). Invalid particle combinations are zero; the position's
  allowed-particle mask is authoritative.
- Spec-08 does not call the preview service at runtime. A test cross-checks compiled pair-image, unique-table,
  cluster, and permutation counts against `EnergyCostPreview`/`TryCreatePairPreview`. This closes the spec-05
  consistency follow-up without adding a second implementation.

### Clusters

- Resolve the center and ordered offsets to canonical P1 positions and their stable reference sites.
- Call `ClusterReduction.Reduce` with the ordered full geometry and allowed particle indices. The reducer
  owns `G0`, `Gset`, `Gseq`, induced permutations, canonical tuples, 6-bit codes, and expansion maps.
- The center factor is mandatory; raw combinations are `centerParticleCount × Π(surroundingSetSize)`.
  Compute the raw count with saturating `long` arithmetic and emit `CMP006` before calling the reducer when it
  exceeds the configured limit or the reducer's fixed 1,000,000-tuple ceiling.
- Occupation codes use 6 bits per site, site 0 least significant, up to 9 sites. Particle indices must be
  `<= 63`.
- One cluster table is shared by symmetry-equivalent centers. It is keyed by the stable cluster energy ID and
  stores sorted occupation codes, energies (default `0.0`), and a center-particle row mapping.
- Cluster contributions are counted at the center. The environment link records the table and the byte
  position used for incremental code updates.

### Transition directions and rules

- `TransitionPathResolver` resolves the authored reference path to canonical `(P, cell offset)` positions.
  Point/path expansion uses the additive public `TryResolvePoint`/`TryResolvePath` API; the compiler does not
  duplicate the private nearest-image or tie logic.
- Expand every setting operation, re-resolve with `TryResolvePath`, and deduplicate exact relative encodings
  (including the `G0` images that leave the relative path unchanged). Then merge paths that are the same jump
  direction up to a pure lattice translation of the centered setting: the fractional displacement sequence
  `x(i) - x(0)` must match, and the start positions must be related by a setting operation whose linear part is
  the identity. Rotational or mirror images stay distinct directions because they change the relative path in
  the P1 frame. The representative is a deterministic catalog-order expansion; every merged start is recorded
  in `EquivalentStartPositions`.
- A direction stores the representative start P, relative path encodings, per-node fractional tracking
  movement, the Cartesian path vector/length, the per-node fractional field geometry `node_displacements = x_i -
  x_0`, and an inverse flag. It records every translation-equivalent start in `EquivalentStartPositions`; a
  single-start direction keeps the empty list so its signature is unchanged. The direction stores no field scalar
  and an abstract rule stores no geometry or Cartesian field vector; spec-15 derives the field term from the
  selected direction's `node_displacements` and the selected rule's endpoint charge changes.
- For each compiled transition collection, enumerate the state-change combinations over its path nodes once;
  the rule set does not depend on direction geometry:
  - stable nodes: the start particle in S0 and the other side of the interchangeable pair in S2; a stable
    `[D, A]` contributes both `D -> A` and `A -> D`, is not mirrored again when the chain explicitly authors both
    directions, and is never mirrored when either side is void;
  - unstable nodes: void in S0/S2, transition species in S1;
  - stable nodes: void in S1;
  - MMC has no S1.
- Reject combinations that fail mass or total-charge conservation. Charge-transfer mechanisms must preserve
  the carrier-symbol multiset across the full path. Report rejected counts by reason.
- Abstract rules are generated per collection independent of direction geometry. Forward rules cover every
  accepted state-change combination; inverse rules are installed only for `GeneratesReverse` chains
  (`Metropolis2`, `Migration3`) and never for an authored explicit reverse transition. Rules key and deduplicate
  by `(collection, state0)` and the full abstract outcome
  `(state0, state1, state2, mobileTrackerOrder)`; movement, field geometry, and tracker order (derived later)
  are deliberately not part of the key. A shared `state0` with a differing outcome is `CMP004`. Symmetry-expanded rotational or
  translation-equivalent directions sharing a start and `state0` all reference the same abstract rule; extra
  direction instances are reported as dependent counts rather than duplicate rules.
- Rule lookup is guaranteed unambiguous: within one collection, a `state0` maps to at most one abstract rule.
  A collision with a different outcome is `CMP004`.
- Rule IDs in the payload are dense `u32`; stable rule geometry IDs are domain-separated SHA-256 strings
  (`mocassin/rule-geometry-id/v2` over transition kind/id, pattern, and state triplet) used by templates and
  inspection, not table indices; direction geometry is not an input.
- Default attempt frequency is `1e13 Hz`; spec-09 supplies parameterized values. Static S2 corrections are
  deferred; v1 stores `null`/NaN and uses the dynamic S2 path.
- The solver derives each direction/rule charge transport vector at evaluation from the direction's fractional
  `node_displacements` (`x_i - x_0`) and the rule's endpoint charge changes:
  `Σ_nodes (q(S2,node) - q(S0,node)) * ToCartesian(node_displacements[node])`, which equals
  `Σ_nodes (q(S2,node) - q(S0,node)) * x(node)` by charge conservation. For balanced particle counts this equals
  the particle-identity sum `Σ_p q_p * (x_p(S2) - x_p(S0))`; the moment form also covers charge-state changes.
  Spec-15 computes `field = -0.5*(|E|/kT)*(transport·ê)`, which is exact for non-collinear paths and gives the
  correct single-charge/vacancy/exchange signs and direction-specific fields for one rule shared by rotational
  directions. The direction's `movement`/`pathVector` remain tracking/display geometry only.
- Movement follows the physical species flow in path order. Identical species (including different charge
  states of one symbol) are paired in path order, so an interior stable spectator site can remain chemically
  unchanged while its particle still moves physically.

### Simulation encoding

- One collection per distinct transition used by a simulation, shared across simulations. KMC collections
  carry rules/directions; MMC collections are two-site exchanges with uniform partner-cell selection.
- `jumpCount[position][particle]` and `jumpMapping[position][particle]` list only selectable directions and
  resolve the solver's uniform direction selection. Zero means blocked.
- Tracker **definitions** and index mappings are compiled:
  - global: `(collection, particle)`, excluding void;
  - static: `position * (particleCount - 1) + (particle - 1)`, excluding void; this dense per-cell layout is the v1
    contract and a deliberate deviation from the original sparse compiled static mapping (spec-14 D-13);
  - `tracker_order` per rule is the global tracker index at each path node or `0xFF` for a non-mobile node;
  - `mobile_tracker_order` per rule is the state-flow identity permutation derived from the actual S0->S2
    endpoint states: within each particle symbol, source and target path nodes are paired in ascending order,
    exact particle ids are paired first in path order when their endpoint multisets match, and structural-void
    nodes pair in path order. Entry `i` is the destination that receives node `i`'s pre-state identity.
    Explicit reverse transitions therefore get the inverse orientation directly, and auto-generated inverse
    rules are derived from their swapped endpoints. Interstitialcy5 forward/reverse produce `[2,1,4,3,0]`/
    `[4,1,0,3,2]`, vehicle5 produces `[1,0,2,4,3]`, and a polaron charge-state exchange produces `[1,0]`; a
    spectator whose particle value is unchanged still transfers identity.
  Spec-18 owns mutable tracker values, mobile-tracker assignment, identity transfer, and `.mcs` output. Mobile
  tracker assignment follows the solver's active-simulation mobility classification (spec-14), not the union
  `jump_count` table: `jump_count` conflates the original's `-1` immobile and `0` passive counts, so the compiler
  persists the rule/path geometry and the solver derives the original-equivalent mobile set. MMC has no trackers.
- MMC `interaction_range` is the `[maxCellA, maxCellB, maxCellC, 0]` local-update cube derived from the
  maximum cutoff and interplanar spacings.
- `CompiledSolverIntent` carries `Kind`, `UsePrerun = Kmc && PreRunMcsp > 0`, and
  `UseDualDofCorrection = Kind == Kmc` by default, matching the original job builder. Spec-10 may clear it only
  through a documented and tested selection-optimizer rule. Spec-10 copies the intent to `JobDescriptor`;
  spec-11 composes the `SolverJobFlags` word. `Mocassin.Compilation` never references `SolverJobFlags`.

### Job expansion and supercells

Job expansion and lattice generation are build-time steps after compilation and parameterization. They live in
`Mocassin.Packages.Jobs`, not in `Mocassin.Compilation`: the compiler never sees a job template, a doping
fraction, a lattice request, or an optimizer, which keeps the `Packages -> Compilation` dependency direction
intact.

```text
validated project + CompiledModel
  → expand collections/configurations/duplicates
  → resolve effective settings
  → assign 1-based JobIds and job seeds
  → resolve selection-optimizer targets and dual-DOF intent
  → derive lattice request hash and lattice seed
  → generate the base supercell and apply dopings
  → DopingReport + compact DopingInfo
```

`JobTemplateExpander.Expand(project, compiledModel, template)` resolves each collection by `SimulationId` and
keeps authored collection/configuration order. The effective job count is `jobCountPerConfig` or the compiled
simulation default. Every configuration is resolved and validated before the first descriptor is emitted, so
invalid data returns diagnostics and an empty list, never a partial expansion. The resulting `JobDescriptor`
carries the job/collection/configuration/duplicate indices, authored names, simulation id and compiled index,
kind, dual-DOF flag, resolved settings, lattice request, dopings, compiled optimizers, and 32-byte seed. Spec-11
maps a descriptor plus its `GeneratedLattice` to the `.msl` job and lattice payloads.

Seeds are derived, never stored. The master seed text is the first non-empty of the collection seed, the
simulation seed, and the project master seed. A 64-character lowercase hexadecimal text decodes to 32 bytes;
every other text is hashed with `SHA-256("mocassin/seed-text/v1" || UTF8(text))`. The job seed is
`SHA-256(master[32] || u32_le(collection) || u32_le(config) || u32_le(job) || UTF8("mocassin/job/v1"))`.
`JobSeedDeriverTests` pins the two documented golden vectors, so spec-13 can reproduce the same bytes.

The lattice seed is `SHA-256("mocassin/lattice/v1" || job_seed[32] || lattice_request_hash[32])`. The request
hash is deliberately parameterization-independent: it covers the structure hash, the canonical particle and
particle-set projection, the canonical occupation-exchange/doping projection, the cell counts, the requested
fractions in ascending resolved priority, and the symmetry catalog/contract versions. It excludes
temperatures, energies, frequencies, transitions, and other runtime settings, so a simulation-only edit does
not change a job's lattice. `LatticeRequestHasherTests`, `LatticeSeedDeriverTests`, and `LatticeSamplerTests`
pin the request hash, lattice seed, and sampler vectors.

The build-side sampler is a deterministic SHA-256 counter stream:

```text
block_i = SHA-256("mocassin/lattice-rng/v1" || lattice_seed[32] || u64_le(counter++))
next_u64 = little_endian_u64(block_i[0..8])
```

`NextBounded(upper)` uses Lemire's 64-bit multiply-and-reject method with a 128-bit intermediate. Sampling
without replacement is an in-place Fisher–Yates shuffle over candidate positions sorted by ascending linear
index. This is a build-only stream; the ADR 0005 ChaCha12 solver stream is unchanged.

`SupercellGenerator` replicates the compiled P1 cell in row-major order,
`index = ((a * B + b) * C + c) * position_count + P`, defaults a stable site to the first particle of its
authored set and an unstable site to compiled void index `0`, then applies dopings sequentially in ascending
priority to the current lattice. Each application counts the remaining source population, truncates
`floor(fraction × available)`, and, when compensation is active, searches the primary count downward until the
dependent count is an integer within the named `1e-6` tolerance and fits the dependent population. The
dependent application always follows the primary and recomputes its candidate positions. Same-site dopings see
only what earlier applications left. The final scan checks site masks and unstable-site voids; user-data
failures return diagnostics and no lattice, while a project/compiled-model mismatch is a contract violation
and throws.

A `DopingReport` carries each application's requested/available/applied counts and effective fraction, plus
the total charge before/after and the neutrality flag. `DopingInfo` is its compact persisted form:
`v1:{dopingId}:{priority}:{requested}:{appliedPrimary}:{appliedDependent}:{effectiveFraction:R}`, joined by `;`
in priority order and empty only when no doping is configured. The full report stays build-time/preview data.

`LatticePreviewService` shares the same generator with the build through an internal overload. It returns the
request echo, the identical `DopingReport`, and per-site remaining populations; unknown dopings, invalid
fractions, invalid supercells, and impossible compensation return `null` plus diagnostics and are never
partially built or cached. `TryCreateJobCountPreview` reports the simulation default, effective collection
count, and whole-template total without generating a lattice. The cache is instance-scoped, thread-safe, and
bounded to eight entries and 256 MiB of estimated payload with LRU eviction; its key combines the project model
hash, lattice-request hash, canonical doping list, space-group data version/SHA-256, and symmetry contract
version.

### Selection optimizers (spec-10)

`Mocassin.Packages.Jobs.Optimization.SelectionOptimizerResolver` turns each authored `(siteId, particleId)`
optimizer into one `(positionId, particleId)` target per canonical P1 position owned by the compiled site. The
targets are sorted by position and particle index and stored on the build-time `JobDescriptor`; spec-11 encodes
them and spec-14 removes them from the runtime selection pool. The lattice generator ignores them entirely.

Dual-DOF starts from `CompiledSimulation.Intent.UseDualDofCorrection`. An environment is reduced when an
optimizer target lies on a position with that environment index and the optimizer particle is allowed there.
The flag is cleared only when at least one optimizer exists and every compiled environment is reduced; MMC
keeps it clear. The compiled model and its masks are never mutated. The `JOB009` removes-all check uses the
compiled `jumpCount[position][particle]` table and each active KMC collection's mobile-particle mask. If that
table is unavailable, the plan records `StartOptionCheckEvaluated = false` and a precise limitation instead of
claiming the check ran.

## Compiled model and package boundary

The internal `CompiledModel` is a `Mocassin.Compilation` record with typed IDs and immutable arrays. It is not
the persisted DTO.

- **Persisted in `.msl`:** compiled geometry/rules/encoding, parameterized energy/frequency values, symmetry
  contract/catalog versions, and both signatures. Spec-09 returns a build-time
  `Mocassin.Packages.Parameterization.ParameterizedModel` wrapping `CompiledModel` + the Contracts
  `ParameterizationValues`; spec-11 maps those to the data-contract §3.3 payload. The Contracts type is not
  the whole payload and does not embed the compiler's internal record.
- **Inspection only:** stable geometry/rule IDs, expansion maps, equivalent images, input hashes, timings,
  diagnostics, cache statistics, derived flags, and the index→ID mapping. `CompiledModelJson` emits these as
  `compiled-inspection-v1`; it is not a `.msl` contract.
- **Composed later:** parameterization values/signature (spec-09), jobs/lattices/selection optimizers (the job and package specifications
  10–11), `.msl` flags (spec-11), tracking state/`.mcs` metadata (spec-18).

## Parameterization (spec-09)

- A parameterization template is Core project data (`Project.parameterizations`), not a compiled artifact. It
  stores a `ModelSignature`, sparse values keyed by `EnergyId`, `ClusterEnergyId`, `RuleGeometryId`, and
  `(siteId, particleId)`, plus compact display descriptors. It never stores dense indices or the compiled
  tables.
- `ParameterizationFactory.Create` writes set headers for every compiled pair table, cluster table, and
  transition collection and no values. `ParameterizationService.Describe` enumerates required slots and
  quality metrics.
- `ParameterizationService.Apply` rejects a model-signature mismatch (`PRM001`), maps template values to dense
  compiled tables, defaults missing pair/group values to `0 eV`, missing frequencies to the compiled `1e13 Hz`,
  and missing site-energy entries to `0 eV` (the implicit default applies all-zero site energies). It quantizes
  to 12 decimals before storage and signing and returns a build-time `ParameterizedModel`.
- The dense site-energy background is **not** part of `CompiledModel`; spec-09 resolves the selected
  template's sparse `(siteId, particleId)` entries onto every owned `[position][particle]` slot, and spec-11
  persists it as `energy.defect_background`. Spec-15 consumes that table unchanged.
- Structural `PRM` checks run in Core `ProjectValidator`; compiled-bound checks run in
  `ParameterizationService.Validate`, which spec-12 calls after compilation. Spec-09 adds no
  `IValidationStage` because `ValidationContext` has no compiled model and compiling inside validation would
  duplicate spec-12. There is no `mocassin parameterize` command.
- Diff/rebase is explicit. `Diff` classifies every pair, group, kinetic-rule, and site-energy slot as
  `Matched`, `Added`, or `Removed` by stable identity and reports related geometry changes as display-only
  information. `KeepMatching` copies only exact stable IDs; `NearestGeometry` copies only unique, reported
  **pair** descriptor matches (it is pair-only); `Reset` copies nothing. Values are never silently reused
  across changed geometry, and a changed chiral link drops the shared value. Rebase preserves the template
  identity and creation time, adopts the new model signature and headers, never mutates its inputs, and emits
  `PRM009` with the copied/defaulted/dropped/ambiguous counts.

### Rebase flow

1. The template stores the `ModelSignature` it was created against. A changed model makes `Apply`/`Validate`
   return `PRM001` before any stable ID is matched. `Diff` remains usable on the stale template.
2. Inspect `ParameterizationDiff`: `Added` slots would default, `Removed` entries would be ignored, and
   `Matched` entries keep their values. A pair or group removed/added pair with the same logical descriptor is
   listed under `GeometryChanges`, but that is not permission to copy a value.
3. Choose a strategy. `KeepMatching` is the safe default when IDs survive a catalog/contract change.
   `NearestGeometry` is opt-in for a pair geometry change and copies only a unique candidate with the same
   unordered site pair, chiral flag, stability kind, particle pair, and a distance bucket within
   `NearestDistanceToleranceFm`. Ambiguous candidates copy nothing and are counted. Groups, kinetic rules, and
   site energies require exact IDs; a changed group identity defaults rather than copying.
4. Review `ParameterizationRebaseReport` before committing the returned template. `DescriptorMatchDetails`
   lists every nearest copy with its source/target buckets; `CopiedValues` equals exact matches plus
   `DescriptorMatches`. A changed chiral link has no exact ID and is excluded from nearest copying, so the old
   shared value is dropped and the new slots default.
5. Persist only the template the caller chooses, through the project editor. The service does not save.

### Golden fixtures

The checked-in golden templates are applied through the real `ModelCompiler` and `ParameterizationService.Apply`
by `ParameterizationGoldenFixtureTests`. That test writes and checks:

- `tests/contracts/parameterizations/*.json` — the full applied reference-site pair/group/site/rule values and
  signature (ceria: one stable + one unstable pair set; barium zirconate: four achiral pair sets);
- `tests/contracts/projections/parameterization/*.bin/.json` — the canonical projection bytes and metadata.

`ParameterizationChiralFixtureTests` generates and checks the P1/P4mm link-change projects and proves that a
P4mm chiral value is dropped rather than copied by a P1 rebase. To regenerate fixtures intentionally:

```sh
MOCASSIN_UPDATE_GOLDENS=1 dotnet test src/dotnet/Mocassin.Packages.Tests \
  --filter "FullyQualifiedName~ParameterizationGoldenFixtureTests|FullyQualifiedName~ParameterizationChiralFixtureTests"
python tools/contracts/generate.py
```

Then update the matching `contracts/manifest.json` `fixtures.signatureVectors.vectors` entries and run
`./tools/verify.sh contracts`. The Python checker re-encodes every `.bin` from the generated
`parameterization-v1` descriptor; `generate.py --check` keeps `signature-vectors.json` current. Never
hand-edit a generated fixture or `signature-vectors.json`.


## Signatures

```text
CompiledModel.ModelSignature
  = SHA-256("mocassin/model-signature/v1" || 0x00 || canonical compiled projection)

ParameterizedModel.Signature
  = SHA-256("mocassin/parameterization-signature/v1" || 0x00 ||
            canonical(model signature + energy/frequency values))
```

- The spec-08 projection covers particles, structure/P1, environments, pair/cluster geometry and table
  shapes, transitions/rules, jump encoding, tracker definitions, active-collection selection, indexing rules,
  the symmetry contract version, and the catalog version/SHA-256.
- It excludes runtime simulation settings, parameterization values, timings, diagnostics, file names, and
  cache state.
- The projection follows ADR 0010 and the full nested `signatures.model` manifest schema: arrays in fixed
  field order, fixed-width `uint64`/`int64`, float64, normalized `-0.0`, domain separation, and no
  compression/timestamps. `Mocassin.Compilation` owns a small `CanonicalProjectionWriter` built on the
  centrally pinned `MessagePack` 3.1.12 package; it writes fixed-width scalars and forced canonical headers.
- All projected float64 values are quantized to 12 decimal places with round-half-away-from-zero on the
  binary64 product. Energy values, runtime settings, display distances, `pathLength`, and `StaticCorrection`
  (null in v1) are excluded.
- `tests/contracts/projections/*.bin` are the canonical byte fixtures for ceria KMC, ceria MMC, vehicle5,
  interstitialcy5, and BaZrO₃; `tools/contracts/check_model_projection.py` independently re-encodes them from
  the generated descriptor in `verify.sh contracts`. Spec-11 reuses the same manifest entry and projection.
- Spec-09 treats the model signature as opaque and computes the parameterization signature in
  `Mocassin.Contracts` from `modelSignature` + `ParameterizationValues`. `ParameterizationSignatureV1` is a
  fixed six-field array: `formatVersion`, `modelSignature`, `pairTables`, `groupSets`, `siteEnergies`, and
  `transitionRules`. Values are in dense compiled table/rule order; `modelSignature` binds identity and order,
  so no stable IDs are projected and spec-13 can re-encode from the `.msl` payload alone. Template metadata,
  set headers, unset markers, and runtime settings are excluded. The applied values are quantized before
  storage, so the persisted payload and the signature cannot drift.
- `Mocassin.Compilation.Signatures.CanonicalProjectionWriter` is public and reused by Contracts, so the model
  and parameterization projections share one fixed-width header, string, and quantization implementation.
  `ParameterizationSignatureV1.Compute` streams the projection through an `IncrementalHash`-backed
  `IBufferWriter<byte>`; `ComputeProjection` materializes bytes only for golden fixtures and diagnostics.
- `tests/contracts/projections/parameterization/*.bin` are the canonical parameterization byte fixtures for
  ceria, ceria KMC, barium zirconate, and the generated P1 chiral link-change project. They live in a
  subdirectory so the model checker's `projections/*.bin` glob does not consume them.
  `tools/contracts/check_parameterization_projection.py` independently re-encodes them from the generated
  `parameterization-v1` descriptor in `verify.sh contracts`, and the `signatures.parameterization` entry is
  `final` in the manifest.
- `models.signature` is the parameterization signature; `models.payload.model_signature` is the spec-08
  signature. A value-only change changes the former, not the latter.

## Caches and determinism

- Default stage caches are per compilation and released on return. `CompilationOptions.Cache` allows a
  caller-owned, thread-safe, bounded cache for repeated builds; there is no static/process-wide cache.
- Keys include catalog version/SHA-256, symmetry contract version, and stage-specific content hashes. The cheap
  resolve stage always runs and is not keyed by the whole-model hash. Pair/cluster work keys on energy +
  structure hashes; rules key on the active-transition-set hash + transition closures + structure; encoding
  keys on the canonical model hash (`ProjectHasher.Compute`, excluding parameterization/job/build templates,
  view settings, and metadata); indexing includes the energy and simulation hashes and rebuilds for runtime-only
  edits; signing uses the canonical projection and excludes energy values and runtime settings.
  `ProjectHasher.ComputeSimulationSelection` hashes the referenced simulation transition set so adding/removing
  a reference invalidates rules; template site-energy edits reuse structure, rules, encoding, and signing.
- Editing structure invalidates everything; editing energy rebuilds environments/pairs/clusters/encoding/indexing
  and reuses structure and rules. Editing a parameterization template's site energies reuses the cached
  structure, rules, encoding, and signing stages because encoding keys on the canonical model hash and signing
  excludes energy values; the non-cached energy stages recompute identical compiled tables. Editing transitions
  rebuilds rules/encoding but reuses geometry; changing a simulation's active-transition set rebuilds
  rules/encoding, while changing runtime settings rebuilds the encoding defaults and the indexed runtime
  snapshot but not the signature. Tests use a recording cache to prove the graph.
- Output order is fixed independently of parallelism, cache insertion, or hash iteration. No parallel
  floating-point reductions. All projected floating-point values are quantized with
  round-half-away-from-zero on the binary64 product before persistence/signing.
- Same project/options/versions produce byte-identical `CompiledModelJson` and the same signature across runs
  and supported platforms. Golden fixtures are generated by the real compiler.

## Diagnostics

- Compilation reuses `Diagnostic`, `ModelPath`, `DiagnosticBag`, and `DiagnosticDescriptor`.
- `CMP001`–`CMP012` are owned by `Mocassin.Compilation.Diagnostics`. `CompilationDiagnosticCatalog` registers
  them; `DiagnosticCatalog.Default` composes Core + Symmetry + Compilation + spec-07.
- `CMP001` wraps a failed precondition, adds the source diagnostic to `Diagnostics`, and preserves its path
  in `Related`. `CMP004` is rule ambiguity, `CMP005` is no valid rules, `CMP006` is a compile limit, `CMP007`
  is path expansion, `CMP008` is conservation evaluation, `CMP009` is an unused transition warning, `CMP010`
  is an advisory budget warning, `CMP011` is a signature failure, and `CMP012` is a defensive cache-integrity
  warning.
- Catalog completeness, duplicate detection, and docs drift are tests. Spec-08 adds the `CMP` rows/anchors to
  `docs/reference/diagnostics.md` in its diagnostics feature.

## Test tiers

- **PR-fast:** P1/pair/cluster golden counts, small rule-generation cases, conservation, tracker mappings,
  derived intent, signature vectors, cancellation, `CMP` emission.
- **PR-medium:** randomized pair/cluster/rule property tests, preview cross-checks, cache invalidation,
  determinism.
- **Nightly/release:** 10k-position performance/memory, cross-platform golden runs, larger random suites,
  fuzzed project inputs.
