# Spec 02 — Symmetry and Geometry

## Purpose

Provide the mathematical foundation for every model domain: a validated space-group catalogue, exact symmetry
operations, cell geometry, coordinate systems, P1 expansion with a canonical position order, orbit/stabilizer and
permutation reduction, and periodic geometry kernels. The implementation must be exact where crystallography is
discrete, deterministic in index assignment, and fast enough to expand large cells and sample interaction
environments.

## Scope

In scope: the embedded space-group catalogue and its generation, `SymmetryOperation`, crystal systems and cell
parameters, coordinate types and the exact fractional grid, P1 encoding, orbit/stabilizer/point-group reduction, pair
and cluster reduction, periodic geometry (minimum image, radial search, bounding boxes), caching, determinism, and the
symmetry contract version. Out of scope: the project model that consumes these types, compiled tables, and solver
geometry.

### Original reference

`ICon.Framework.Symmetry` (5,299 lines) held the space-group SQLite database, symmetry operations, crystal systems,
coordinate systems, orbit generation, point groups, and radial sampling. The database has 230 international groups,
**274 settings**, and **5,420 operations**, including origin choices, monoclinic unique-axis variants, and
rhombohedral/hexagonal axis variants.

Known defects: group 47 (`Pmmm`) is structurally invalid (degenerate z-row, missing identity/inversion); translations
are not normalized modulo 1; origin choice is encoded only as a free-text `Specifier` string; the
triclinic/rhombohedral cell-vector formula omits a factor $c$ in the C-vector y-component; tolerance comparers in
sorted dictionaries break transitivity; `Vector4I.P` assignment depends on DB operation order and tolerance dedup.

The new implementation keeps the crystallographic definitions but regenerates the catalogue from spglib, fixes the
schema, uses exact integer operations, and defines a canonical position order.

## Design

### 1. Space-group catalogue

```csharp
public sealed record SpaceGroupSetting(
    int Number, string HermannMauguin, string HallSymbol, CrystalSystem System,
    AxisSetting Axis, OriginChoice Origin, ImmutableArray<SymmetryOperation> Operations);

public enum AxisSetting { None, UniqueAxisA, UniqueAxisB, UniqueAxisC, Hexagonal, Rhombohedral }
public enum OriginChoice { None, OriginChoice1, OriginChoice2 }
```

- Enum member names are chosen so the default camelCase serializer emits `none`, `uniqueAxisB`, `uniqueAxisC`,
  `hexagonal`, `rhombohedral`, `originChoice1`, `originChoice2`. `uniqueAxisA` is reserved only and is rejected by the
  v1 project validator (`STR001`).
- `AxisSetting` and `OriginChoice` are persisted Core vocabulary; `CrystalSystem` is Core vocabulary but
  catalogue-derived and never serialized. `SpaceGroupSetting`/`SymmetryOperation` are Symmetry types. Symmetry may
  reference Core; Core never references Symmetry.
- The project persists `SpaceGroupRef(number, axis, origin)`. The resolved setting supplies previews and compilation;
  its HM/Hall symbols, crystal system, operations, and data version are not persisted.
- The catalogue is an **embedded immutable resource** generated from a pinned source, not a runtime SQLite database.
  Generated data is committed with its checksum and provenance; normal builds need no source database or Python.
- **Source:** spglib, pinned to an exact release and commit (BSD-3-Clause). International Tables is a scientific
  reference, not a copied data source. The original MOCASSIN SQLite database is GPL-3.0-or-later and is never copied;
  it is only a local cross-check. The v1 pin is `spglib==2.8.0`; the commit is recorded in `Data/README.md` and
  asserted by the generator.
- Startup validation is cheap and fail-fast: checksum and schema version match; 230 groups and 274 settings are
  present; identity is present; every determinant is ±1; every translation is normalized to $[0,1)$.
- Test/CI validation is exhaustive: every operation has an inverse; closure under composition modulo lattice
  translations; group-law and orbit property tests; golden counts for all 230 groups and 274 settings. Full startup
  validation may be enabled in Debug only.
- Group 47 is corrected from spglib; the regression test expects the full `Pmmm` set (8 operations, identity and
  inversion present, no degenerate row) rather than the original 4-operation set.
- Lookup is by number+axis+origin, Hall symbol, or HM symbol. An HM lookup may return several settings; callers
  disambiguate with axis/origin.

#### 274-setting selection

| Category | spglib selection | Count |
| --- | --- | ---: |
| Standard setting | `choice = ""` for the 186 groups with a single standard setting | 186 |
| Origin choices | `choice = "1"` and `"2"` for the 24 groups with two origins | 48 |
| Monoclinic unique axis B/C | `"b"`/`"b1"` for axis B, `"c"`/`"c1"` for axis C, for the 13 monoclinic groups | 26 |
| Rhombohedral axes | `"H"` and `"R"` for the 7 rhombohedral groups | 14 |
| **Total** | | **274** |

- Apply the category by group type so each group contributes exactly one. The generator asserts $186+48+26+14=274$
  and that all 230 group numbers are present.
- Primitive monoclinic groups 3, 4, 6, 10, 11 use `b`/`c`; cell-choice groups 5, 7–9, 12–15 use `b1`/`c1`. The
  generator asserts exactly 26 monoclinic settings and two selected settings per monoclinic group.
- Unique axis A, monoclinic cell choices 2/3, orthorhombic axis permutations, and other non-standard settings are not
  in v1. They are a documented extension requiring a `CellChoice`/`Choice` field and a project-format decision.
- `DataVersion = spglib-2.8.0/catalog-1`; `catalog-1` is the generator/schema version, bumped when the selection rule,
  encoding, or schema changes. The SHA-256 checksum covers the canonical settings payload, not the whole file and not
  a timestamp; the loader recomputes it and treats a mismatch as a build error.

#### Generation and packaging

- `Data/space-groups.json` (compact positional encoding), `Data/space-groups.sha256`, `Data/README.md` (provenance,
  selection rule, regeneration, deviations), `tools/symmetry/generate_space_groups.py`, and
  `requirements.txt` (`spglib==2.8.0`).
- JSON is UTF-8 without BOM, LF-only, deterministic compact, no timestamps. Root metadata: `schemaVersion`,
  `dataVersion`, `source`, `sourceVersion`, `selection`, `settings`.
- Settings sort by `(number, axis, origin)`. Each setting is
  `[number, hermannMauguin, hallSymbol, crystalSystem, axis, origin, operations]`; each operation is
  `[a11..a33, tA, tB, tC]`. Translation numerators are exact over denominator 24, normalized to $[0,24)$.
- Operations sort canonically by linear matrix row-major, then by the three normalized translation numerators; this
  fixes the checksum across spglib iteration order.
- The generator asserts 230 groups, 274 settings, the 186/48/26/14 split, no duplicate `(number, axis, origin)`,
  determinant ±1, normalized translations, and group 47's 8-operation set.
- Catalogue DTOs are internal; a source-generated JSON context keeps trimming/AOT viable and DTOs non-public.
- The drift check regenerates in memory with `--check` and fails if the committed settings or checksum differ.
- The compiled package records `space_group_data_version`, `space_group_data_sha256`, and
  `symmetry_contract_version`. The project envelope may carry optional advisory metadata; a mismatch emits `PROJ034`;
  the compiled payload remains authoritative.

### 2. Exact symmetry operations

```csharp
public readonly record struct SymmetryOperation(Int3x3 Linear, Rational3 Translation);
```

Integer arithmetic for composition, inversion, and closure. Denominator 24 covers all crystallographic translations
(1/2, 1/3, 1/4, 1/6). Operations apply to `GridFractional3`; because the grid denominator is a multiple of 24, every
result stays on the grid. Conversion to `double` happens only at the geometry boundary. API: `Transform`,
`Compose`, `Inverse`, `Determinant`, `FlipsOrientation`, `NormalizeTranslation`, `ToAffineMatrix`. `"x,y,z"` notation
may be parsed for diagnostics/tests, but the catalogue stores numeric operations.

### 3. Crystal systems and cell parameters

- Seven systems: triclinic (no fixed lengths/angles); monoclinic (unique axis B/C maps to β/γ, other angles 90°; unique
  axis A reserved and rejected in v1); orthorhombic (α=β=γ=90°); tetragonal (a=b, all 90°); trigonal hexagonal axes
  (a=b, α=β=90°, γ=120°), used by both the standard trigonal-P settings with `axis: none` and the explicit
  `axis: hexagonal` settings; trigonal rhombohedral axes (`axis: rhombohedral`, a=b=c, α=β=γ, 0<α<120°); hexagonal
  (a=b, α=β=90°, γ=120°); cubic (a=b=c, all 90°).
- Angle validity: $0<\alpha,\beta,\gamma<180°$; the Gram determinant is strictly positive:

$$\det G = 1 - \cos^2\alpha - \cos^2\beta - \cos^2\gamma + 2\cos\alpha\cos\beta\cos\gamma > 0$$

  equivalently $\alpha+\beta+\gamma<360°$, $\alpha+\beta>\gamma$, $\alpha+\gamma>\beta$, $\beta+\gamma>\alpha$;
  near-degenerate cells below `CellDeterminantTolerance` are rejected.
- Length limits 0.1–1000 Å (`STR002`), no warning band in v1.
- **Correct, numerically stable cell-vector formula:**

$$\begin{aligned}
A &= (a, 0, 0)\\
B &= (b\cos\gamma,\; b\sin\gamma,\; 0)\\
C &= \left(c\cos\beta,\; c\frac{\cos\alpha - \cos\beta\cos\gamma}{\sin\gamma},\;
      c\frac{\sqrt{\det G}}{\sin\gamma}\right)
\end{aligned}$$

  Validate $\det G>0$ before the square root; the positive z-component makes the cell right-handed. Volume is
  $abc\sqrt{\det G}$. The $C_y$ term keeps the factor $c$; that is the original defect.
- Named tolerances: `CellLengthTolerance = 1e-3 Å`; `CellAngleTolerance = 1e-3°`; `CellDeterminantTolerance = 1e-12`;
  `GeometricEqualityTolerance = 1e-6 Å`; `FractionalTrimTolerance = 1e-10`.
- `CellConditionLimit = 1e12`; a cell whose condition number
  $\lVert M\rVert_\infty\cdot\lVert M^{-1}\rVert_\infty$ exceeds it is rejected with `STR003` even when $\det G$ is
  above the cutoff.
- Cell-parameter inconsistency is `STR003`; the API never silently overwrites input. The UI may lock dependent fields.
- Triclinic regression fixture: $a=5$, $b=6$, $c=7$ Å, α=80°, β=85°, γ=95°; compare vectors and volume against an
  independent determinant.

### 4. Coordinate types and encoding

```csharp
// Mocassin.Core.Geometry
public readonly record struct Fractional3(double A, double B, double C);
public readonly record struct Cartesian3(double X, double Y, double Z);
public readonly record struct Vector4I(int A, int B, int C, int P);
```

The primitive coordinate types live in Core so the domain model can use them without Core depending on Symmetry.
`AxisSetting`, `OriginChoice`, and `CrystalSystem` also live in Core because `SpaceGroupRef`/`CellParameters` are part
of the project model. The catalogue, `SymmetryOperation`, the encoder, and the algorithms remain in Symmetry.

**Generic math.** `Fractional3`, `Cartesian3`, and `Vector4I` remain semantic, non-generic types; do **not** constrain
them to `INumber<T>`. The public primitives are separate: `Vector3<T>`/`Vector4<T>` (`unmanaged, INumber<T>`),
`Matrix3<T>`/`Matrix4<T>` (`unmanaged, IFloatingPointIeee754<T>`), with exact integer matrices as `Int3x3`.
`CellGeometry` uses `Matrix3<double>`. Persisted fields stay `double`/`int`; generic math is not a persistence format.
`decimal` is not part of `IFloatingPointIeee754<T>`.

- `Fractional3.TrimToUnitCell()` maps to $[0,1)$ with boundary rounding within `1e-10` of an integer. This is a
  user-input convenience before grid conversion, not the deduplication criterion, and may move a point many grid
  steps.
- `Vector4I(cellA, cellB, cellC, P)` encodes an integer cell offset and the per-cell canonical P1 index,
  $P\in[0,P_{count})$; base positions use `(0,0,0,P)`.
- Linear index, row-major with `P` fastest:

$$i = P + c_C P_{count} + c_B P_{count} C_{count} + c_A P_{count} C_{count} B_{count}$$

- The linear index is a signed 32-bit `int`. The total $A B C P$ is computed in 64-bit and must not exceed
  `int.MaxValue`; a larger lattice is rejected, never wrapped or truncated. Negative cell offsets are relative-path
  coordinates, converted to an explicit in-supercell offset before linearizing.
- `UnitCellVectorEncoder` maps fractional ↔ `Vector4I`, owns the canonical P1 list, validates `P` and offsets, and is
  immutable/thread-safe.
- **Canonical position order** (package contract): expand each reference site to its P1 orbit; trim to $[0,1)$;
  deduplicate by exact grid coordinates; sort ascending by fractional $(f_a,f_b,f_c)$ with $f_a$ most significant;
  assign $P=0\ldots P_{count}-1$. Exact ties should not occur; if one does, order by reference-site stable ID then orbit
  member index (defensive determinism only).

#### Exact fractional grid

The discrete path does not use binary floating point. `Mocassin.Symmetry` converts each `Fractional3` to an internal
`GridFractional3` with three `long` components scaled by $D = 24\times10^{12} = 24{,}000{,}000{,}000{,}000$.

- 24 is divisible by every crystallographic translation denominator in the catalogue (2, 3, 4, 6, 8, 12, 24);
  $10^{12}$ preserves any input decimal with up to 12 fractional digits exactly.
- An integer rotation and a translation $m/24$ map grid points to grid points: $R x+t$ is exactly closed.
- Conversion uses the canonical shortest round-trip decimal of the `double`, parsed with invariant culture and
  `decimal`, scaled by $D$, rounded `AwayFromZero`. Do not multiply the binary `double` directly (platform-sensitive
  near boundaries).
- Non-finite components are rejected with a diagnostic. A finite magnitude below half a grid step ($0.5/D$) underflows
  to zero; values below `decimal`'s range are zero, not an error. `-0.0` normalizes to `0.0`. More than 12 fractional
  digits rounds to the nearest grid point and warns when the difference exceeds half a step.
- Orbit expansion, trimming, deduplication, sorting, encoding, and overlap detection use the grid. Cartesian
  positions, distances, cell vectors, and radial search remain `double`.
- The grid denominator and conversion rule are part of the canonical position-order contract. Changing either bumps
  `SymmetryContractVersion` (not `catalog-N`); `catalog-N` changes only for catalogue payload/selection/encoding
  changes.
- Ordering is independent of input and operation order; golden tests freeze P for every sample site. `Vector4I`
  decoding validates `P`; compiled data is bounds-checked on load.

### 5. Orbit, stabilizer, and reduction

For centre site $c$ and ordered sequence $S=(s_0,\ldots,s_{N-1})$: $G_0$ is the **centre stabilizer** (maps $c$ to
itself modulo lattice translation); $G_{set}$ is the **setwise stabilizer** (in $G_0$, maps $\{S\}$ onto itself);
$G_{seq}$ is the **pointwise stabilizer** (fixes every $s_i$); $G_{seq}\subseteq G_{set}\subseteq G_0$ with $G_{seq}$
normal; $P\cong G_{set}/G_{seq}$ is the **induced permutation group**.

Old names: `OrderPreservingUniqueSequenceOperations` = transversal of $G_0/G_{seq}$;
`OrderIgnoringUniqueSequenceOperations` = transversal of $G_0/G_{set}$; `OrderIgnoringSelfProjectionOperations` =
$G_{set}$; `SelfProjectionOrders` = the induced permutations. Use the standard terms; keep old names only as glossary
parity aliases.

```csharp
public sealed record PointGroup(
    ImmutableArray<SymmetryOperation> CenterStabilizer,
    ImmutableArray<SymmetryOperation> SetwiseStabilizer,
    ImmutableArray<SymmetryOperation> PointwiseStabilizer,
    ImmutableArray<SitePermutation> InducedPermutations);
```

`SitePermutation` is an immutable index mapping; identity is `[0..N-1]`.

- `ExpandOrbit(setting, site)`: apply every operation, trim, exact-grid deduplicate, sort canonically.
- `GetStabilizer` returns $G_0$. `GetPointGroup` returns $G_0$, $G_{set}$, $G_{seq}$, $P$; expose the ordered orbit
  $G_0\cdot S$ with $|G_0\cdot S|=|G_0|/|G_{seq}|$, the set orbit with $|G_0\cdot\{S\}|=|G_0|/|G_{set}|$, and $P$.

**Pair reduction.** Enumerate periodic images within the cutoff, excluding zero-distance self-images; compute the
distance and an integer femtometre bucket; sort candidates by `(distanceBucket, targetP, cellA, cellB, cellC)`; take
the first unassigned candidate as the shell representative; apply $G_0$ and mark every candidate in the same bucket and
orbit assigned. The shell records representative, distance, and equivalent offsets. Chirality: compute $-d$; if it is
not in the same $G_0$ orbit the shell is chiral, and the inverse orbit's representative is its chiral partner. This is
an orbit relationship, not physical chirality; in P1 every directed pair is its own chiral orbit, so both directions
are represented. Cache by `(catalogDataVersion, settingKey, centerP, cutoffBucket, cellParametersHash)`; the pair-shell
order is the canonical pair-table order. The energy sampler canonicalizes these center shells to one canonical P1
centre per reference site and reduces target images under that reference-site stabilizer, so space-group-equivalent P1
center shells share one reference-site pair interaction set while the directed P1 shells remain as multiplicity/image
metadata. A self-inverse reference-site orbit (forward and inverse canonical orbit keys equal) is achiral.

**Cluster reduction.** Build $G_0$, $G_{set}$, $G_{seq}$, $P$; enumerate allowed occupation tuples from the per-site
particle sets, pruning empty/duplicate occupations; compute each tuple's orbit under $P$ and choose the
lexicographically smallest tuple in site order; store canonical tuple, occupation code, and expansion map. Encode as
`ulong`, 6 bits per site, site 0 least significant, up to 9 sites (54 bits), high bits zero. Preserve chiral
distinctions unless the mirror permutation is in $P$. Cache by
`(catalogDataVersion, settingKey, centerP, clusterOffsetsHash, allowedOccupationHash)`. Use `ulong` masks, never
`1 << id` on a 32-bit `int`. Complexity targets: orbit $O(|G|\log|G|)$; pair $O(C|G_0|)$ after bucketing; cluster
$O(T|P|)$ with pruning.

### 6. Periodic geometry

- Precompute $M$ (columns $a,b,c$), $M^{-1}$, $G=M^T M$, $V=a\cdot(b\times c)$. Precompute only base P1 Cartesian
  positions ($P_{count}$); no dense $A\times B\times C\times P$ array.
- Neighbour at $(c_A,c_B,c_C)$ is $base[P] + c_A a + c_B b + c_C c$. Fractional→Cartesian $x=M f$; inverse
  $f=M^{-1}x$; $d^2 = df^T G\,df$.

```csharp
public readonly record struct MinimumImageResult(Vector4I Offset, double DistanceAngstrom, int DistanceBucketFm);
public readonly record struct NeighborImage(Vector4I Offset, double DistanceAngstrom, int DistanceBucketFm);

public MinimumImageResult GetMinimumImage(Vector4I center, Vector4I target);
public ImmutableArray<NeighborImage> RadialSearch(Vector4I center, double cutoffAngstrom);
```

`GetMinimumImage` returns exactly one shortest image with its offset for arbitrary signed cell offsets; the
encoded cell offsets are periodic and do not change the minimum distance. `RadialSearch` returns every image
within the cutoff, including multiple images of the same `P`. Neither wraps implicitly; callers always receive
the offset.

**Bounding box.** With $d_a=V/|b\times c|$, $d_b=V/|c\times a|$, $d_c=V/|a\times b|$, enumerate
$|c_A|\le\lceil r/d_a\rceil+1$ (likewise B, C); the extra cell covers the centre's position and boundary candidates.
For minimum image use $R_{cover}\le 0.5(|a|+|b|+|c|)$, enumerate the zero-centred box (reducing any encoded
cell-offset difference modulo the lattice instead of centring on it), and choose the shortest image. This keeps
large positive/negative offsets and signed 32-bit extremes exact without overflow. Test against brute force for
skewed triclinic cells and large offsets; a reduced/Niggli basis is a later optimization.

**Distance buckets.** `PairDistanceBucket = 1 fm = 1e-5 Å`; $bucket=round(distance/1\,\text{fm})$ away-from-zero; pair
and cluster reduction compare integer buckets; enumerate with a $cutoff+1\,\text{fm}$ margin and include
$bucket\le cutoffBucket$. The exact $24\times10^{12}$ grid remains the fractional dedup mechanism; no tolerance
comparer is used in sorted dictionaries or hash sets.

| Constant | Value | Use |
| --- | --- | --- |
| `PairDistanceBucket` | 1 fm | Discrete pair/cluster shells |
| `DistanceEqualityTolerance` | 1e-5 Å | Continuous distance predicates |
| `GeometricEqualityTolerance` | 1e-6 Å | Cartesian equality |
| `FractionalTrimTolerance` | 1e-10 | Boundary snapping |
| `CellLengthTolerance` | 1e-3 Å | Length equality |
| `CellAngleTolerance` | 1e-3° | Angle equality |
| `CellDeterminantTolerance` | 1e-12 | Degenerate cutoff |

**Tie-breaking and box queries.** Minimum-image ties choose the smallest `(cellA, cellB, cellC)` then smallest `P`.
`GetPositionsInBox(min,max)` is half-open (min inclusive, max exclusive); periodic images filter independently,
duplicates with different offsets stay distinct, results sort by `(P, cellA, cellB, cellC)`. `GetCellVolume`,
`ToCartesian`, `ToFractional`, and direct `GetDistance` remain available.

### 7. Caching, determinism, contracts, performance

- `SpaceGroupCatalog` is immutable and process-shareable; all other caches are scoped to a symmetry service or
  compilation instance, not static. Use immutable record keys; use SHA-256 of canonical bytes for persisted/cross-run
  identity, never `string.GetHashCode()`.
- Cache keys: cell geometry `cellParametersHash`; orbit/stabilizer `(catalogDataVersion, settingKey, gridCenter)`;
  point group `(catalogDataVersion, settingKey, centerP, orderedSiteSequenceHash)`; pair shells as above; cluster
  reduction as above; canonical P1 `(catalogDataVersion, symmetryContractVersion, structureHash)`. Bound cache size; a
  breach is a diagnostic or bounded failure, never OOM.
- Parallelize only independent orbit/pair/cluster work with local buffers; merge and sort canonically before assigning
  IDs; never use parallel floating-point reductions; insertion order must not affect results.
- `SymmetryContractVersion = "symmetry-1"` covers the grid, canonical P1 order and tie-break, pair-shell order and
  1 fm bucket, cluster canonicalization and 6-bit codes, and stabilizer/reduction semantics. Changing any covered rule
  bumps it and updates golden fixtures/signatures. The compiled payload records it plus the catalogue version/SHA;
  the project envelope may carry advisory metadata (`PROJ034` on mismatch).
- Public: `Vector3/4<T>`, `Matrix3/4<T>`, `SpaceGroupCatalog/Setting`, `SymmetryOperation`, `PointGroup`,
  `SitePermutation`, `ExpandedSite`, `SiteOrbitInfo`, `CellGeometry`, `UnitCellVectorEncoder`,
  `MinimumImageResult/NeighborImage`, and pair/cluster result types. Internal: `GridFractional3`, JSON DTOs, cache
  keys, hashing helpers, reduction scratch.
- A corrupt/missing catalogue is a build error, not a user diagnostic; invalid user cell/setting/site data produces
  structured diagnostics. Limits: 9 cluster sites, 63 particles, 10,000 P1 positions, signed 32-bit linear index.
  Diagnostics sort deterministically.

## Interfaces and contracts

- `SpaceGroupRef(number, axis, origin)` is the persisted identity; the resolved setting is never stored.
- The canonical P1 order (expand, trim, grid-dedup, sort by $(a,b,c)$, assign P), the `Vector4I` linear index, and the
  $24\times10^{12}$ grid are package contracts; changing them bumps `SymmetryContractVersion`.
- Discrete symmetry comparisons use exact grid/bucket values; continuous geometry uses the named tolerances.
- The public API surface is fixed by the list above; internal DTOs and cache types never leak.

## Acceptance criteria

All 230 groups and 274 settings load; every setting passes identity, inverse, closure, determinant, and
translation-normalization checks; every catalogue setting validates a cell consistent with its crystal system and
axis setting (including standard trigonal-P settings with `axis: none` and hexagonal geometry); group 47 matches
spglib's `Pmmm`; general-position multiplicities match International Tables; P1 expansion matches brute force;
canonical order is stable across runs/OS/input order; the triclinic test produces the correct C vector and angles;
pair/cluster reduction matches brute force; the
64-position × 20×20×20 `P1Expansion20Cubed` benchmark meets mean-under-1-second on the recorded runner class; the
version record is produced here and persisted by the package writer; golden indices/shells/codes match across
operating systems; cache scope and parallel determinism pass.

## Test strategy

Property/group-law tests for orbit membership, associativity, inverses, and catalog integrity; golden counts for all
230/274; canonical-order shuffle invariance and P1 goldens; coordinate round-trips, linear-index boundaries
(`int.MaxValue` accepted, `int.MaxValue+1` rejected), generic-math equivalence; all seven cell systems, both trigonal
descriptions (standard `none`/`hexagonal` and `rhombohedral`) plus a sweep over all 274 catalogue settings with a
consistent cell, unique-axis B/C, volume, right-handedness, triclinic regression; pair/cluster brute-force oracles and
6-bit code round-trips; minimum image (including large positive/negative and 32-bit extreme offsets), radial search,
bounding box, multiplicities, buckets, and half-open box queries against brute force; grid invalid input, boundary
trimming, conditioning; cache scope, parallel determinism, contract
version; thread safety; assembly boundary; catalogue checksum and drift; setting identity; grid conversion/closure/
dedup/precision.

Tiers: PR-fast covers catalogue group-law checks, goldens, property subsets, encoder, and minimum-image tests (target
under 10 minutes); PR-medium covers larger random sweeps, cross-language fixtures, and full reduction suites;
nightly/release covers full random suites, 20×20×20 stress, benchmark regression, the macOS golden run, and the memory
profile. Failures print the seed and canonical geometry hash.

## Dependencies

Depends on spec-01 (typed IDs, units, diagnostics, exact-grid contract). Constrains specs 03–08, which reuse the P1
order, `Vector4I` encoding, tolerances, and cache-key components. Depends on `../adr/0004-package-and-state-encoding.md`
and `../adr/0010-canonical-messagepack-signatures.md`. Open question: whether a reduced/Niggli basis is ever required
for highly skewed cells; the plane-distance box with the covering-radius bound is the v1 guarantee.

## Risks

| Risk | Mitigation |
| --- | --- |
| Space-group data errors | spglib source, committed checksum, group-law tests, independent multiplicity checks |
| Catalogue source/version drift | Pinned spglib, committed data, `--check`, provenance check per pin change |
| Ambiguous setting identity | Persist `(number, axis, origin)`; derive HM/Hall |
| Exact-arithmetic performance | Small structs, integer ops, double only at boundaries |
| Canonical-order or grid drift | Version the contract, golden P-index tests on all platforms |
| Tolerance bugs | Exact grid for discrete symmetry; named tolerances for continuous geometry |
| Near-degenerate/ill-conditioned cells | Positive Gram determinant and `STR003` condition-number rejection |
| Large orbit/permutation counts | Bound counts, warn, prune, parallelize |
| Linear-index overflow | `int` index, 64-bit total, `int.MaxValue` cap, boundary tests |
| Relative-offset misuse | Negative offsets are relative-path coordinates; explicit conversion and bounds checks |
| Chirality/orbit ambiguity | Standard terms, exact orbit tests, explicit documentation |
| Skewed-cell minimum image | Plane-distance box, covering-radius bound, brute-force tests |
| Distance-bucket boundary drift | Fixed 1 fm bucket, symmetric rounding, 1 fm margin |
| Dense Cartesian memory | Base P1 positions only |
| Hash instability | SHA-256 for persisted IDs; no `string.GetHashCode()` |
| API leakage | Internal DTOs/cache types; public baseline and XML docs |
