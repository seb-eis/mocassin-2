# Notation, Identifiers, and Units

This page records the identifier, notation, and unit conventions used by the project and package formats.

## Identifiers

| Convention | Meaning |
| --- | --- |
| `ParticleId`, `ParticleSetId`, `CellSiteId`, … | Strongly typed wrappers over `Guid`. |
| UUIDv7 | Default generator for new project objects; sortable by creation time. |
| lowercase hyphenated UUID | JSON representation of every project identifier. |
| reserved ID | Fixed GUID for an implicit object such as the void particle or empty particle set. |
| `ParticleIndex`, `PositionIndex`, `RuleIndex` | Dense compiled indices; valid only inside one compiled package and never stored in `.mocprj`. |

References use typed IDs, not array positions. Non-semantic arrays are sorted by ID when serialized.

## Units

| Quantity | Type | Input unit | Transport/output |
| --- | --- | --- | --- |
| Length | `LengthAngstrom` | ångström (Å) | Å where shown; SI for transport calculations |
| Energy | `EnergyEv` | electronvolt (eV) | eV in the physics core |
| Temperature | `TemperatureKelvin` | kelvin (K) | K |
| Charge | `ChargeElementary` | elementary charge | elementary charge in the model; SI where required |
| Time | `TimeSeconds` | second (s) | s |
| Frequency | `FrequencyHz` | hertz (Hz) | Hz |
| Electric field | `ElectricFieldVm` | volt per metre (V/m) | V/m |
| Angle | `AngleDegrees` | degree | degrees in the model |

Rules:

- Unit structs validate finiteness and their allowed range.
- There are no implicit conversions between unit types; wrapping a bare `double` is explicit.
- JSON stores a plain number; the field name or schema description carries the unit.
- Unit-cell counts are `A*B*C`, never `A+B+C`.
- The solver uses \(kT_eV = k_B T\) internally. Model pair/cluster tables stay in eV and each direct read is
  multiplied by `ev_to_kt = 1 / kT_eV` exactly once; output lattice energies convert back to eV.
- The field factor is \(\texttt{field\_scale} = |E|\,10^{-10}/kT_eV\) for \(E\) in V/m and displacement in Å.
  The transition term is
  \(-\tfrac12\,\texttt{field\_scale}(\mathrm{transport}\cdot\hat e)\),
  where \(\mathrm{transport}=\sum_i(q(S2_i)-q(S0_i))\,\mathrm{ToCartesian}(\texttt{node\_displacements}_i)\)
  combines the selected direction's field geometry with the rule's endpoint charges; a positive charge displacement
  along the field lowers the forward barrier.

## Fractional coordinates

- The project stores fractional coordinates as decimal numbers.
- Symmetry expands and orders positions on an internal exact grid with denominator `24 × 10^12`.
- The grid exactly represents any input decimal with up to 12 fractional digits and is closed under all
  crystallographic operations.
- Inputs with more than 12 fractional digits are rounded to the nearest grid point and may produce a warning.
- Fractional coordinates are converted to Cartesian coordinates only at the geometry boundary.
- Grid conversion uses `MidpointRounding.AwayFromZero`; non-finite values are rejected; finite magnitudes below
  half a grid step underflow to zero.

## Cell geometry

- Cell lengths are in ångström and must be in `0.1..1000 Å`.
- Cell angles are in degrees and must satisfy `0 < α, β, γ < 180°` and a positive Gram determinant.
- Crystal-system constraints fix equal lengths/angles, 90°/120° values, the monoclinic unique axis, and the
  rhombohedral angle range.
- Cell vectors use the standard right-handed convention: a along x, b in the xy-plane, and c with a positive
  z-component.
- Inconsistent parameters are rejected; the model never silently normalizes user input.
- `CellConditionLimit = 1e12` rejects ill-conditioned cells even when the Gram determinant is positive.

## P1 positions

- P1 positions are sorted by exact fractional-grid coordinates; `P` is the per-cell index in `[0, Pcount)`.
- `Vector4I(cellA, cellB, cellC, P)` combines a cell offset with the per-cell P index.
- The linear lattice index is
  `P + cellC*Pcount + cellB*Pcount*Ccount + cellA*Pcount*Ccount*Bcount`.
- The index is a signed 32-bit integer; the total lattice position count is checked in 64-bit and must not
  exceed `2,147,483,647`.
- Negative cell offsets are relative-path coordinates, not linear indices.

## Symmetry reduction

For a center site `c` and ordered site sequence `S = (s0, ..., sN-1)`:

- `G0` — center stabilizer: operations that map `c` to itself modulo lattice translation.
- `Gset` — setwise stabilizer: operations in `G0` that map the unordered set `{S}` onto itself.
- `Gseq` — pointwise stabilizer: operations in `G0` that fix every `si` individually.
- `P ≅ Gset / Gseq` — induced permutation group on the site indices.

`Gseq` is normal in `Gset`, and `Gseq ⊆ Gset ⊆ G0`.

Legacy names from the original implementation map as follows:

- `OrderPreservingUniqueSequenceOperations` = a transversal of `G0 / Gseq`.
- `OrderIgnoringUniqueSequenceOperations` = a transversal of `G0 / Gset`.
- `OrderIgnoringSelfProjectionOperations` = `Gset`.
- `SelfProjectionOrders` = the induced site permutations in `P`.

A **chiral partner** is the representative of the inverse orbit when the inverse direction is not in the same
`G0` orbit and the reciprocal relation is one-to-one. This is an orbit relationship, not physical chirality; in P1
every directed pair is its own orbit. At the energy layer, space-group-equivalent P1 shells share one reference-site
pair interaction set; a self-inverse shell is achiral, and stable pair tables are symmetric under particle exchange.

## Periodic geometry

- The cell matrix `M` has columns a, b, c; `G = MᵀM` is the metric tensor.
- `GetMinimumImage` returns the shortest periodic image and its offset; `RadialSearch` returns every image
  within the cutoff.
- The search box uses the interplanar spacings `d_a = V/|b×c|`, `d_b = V/|c×a|`, and `d_c = V/|a×b|`.
- Distances use `d² = dfᵀGdf`.
- Pair and cluster distance buckets are integer femtometres (`1 fm = 1e-5 Å`); the cutoff includes candidates
  up to the cutoff bucket with a 1 fm margin.
- Negative cell offsets remain explicit; no implicit wrapping.
- `GetPositionsInBox` is half-open: `min` is inclusive and `max` is exclusive.

## Symmetry contract

- `SymmetryContract.Version = "symmetry-1"` covers the fractional grid, canonical P order, pair-shell order,
  `1 fm` bucket, cluster canonicalization, and reduction semantics.
- `SymmetryContract.FractionalGridDenominator = 24,000,000,000,000`.
- The compiled payload records the contract version, catalog data version, and catalog SHA-256; changing a
  covered rule bumps the version.
- In-memory caches are scoped per compilation. Persisted IDs use SHA-256, never `string.GetHashCode()`.
- The project envelope may carry optional `spaceGroupDataVersion`, `spaceGroupDataSha256`, and
  `symmetryContractVersion`; a mismatch warns `PROJ034`. The compiled payload records the authoritative
  versions.

## Space-group catalog

- The embedded catalog has 230 groups in 274 settings: 186 standard, 48 origin-choice, 26 monoclinic
  unique-axis B/C, and 14 rhombohedral.
- Data version: `spglib-2.8.0/catalog-1`. The SHA-256 covers the canonical settings payload.
- The committed JSON is compact and positional:
  `setting = [number, hermannMauguin, hallSymbol, crystalSystem, axis, origin, operations]`,
  `operation = [a11..a33, tA, tB, tC]` with translation numerators over 24.
- Settings are sorted by `(number, axis, origin)`; operations by linear row-major then translation numerators.
- The catalog is a resource, not a runtime database; normal builds never need spglib.

## Time and seeds

- `createdUtc` and `modifiedUtc` are ISO-8601 UTC timestamps.
- Canonical output uses seven fractional digits and a trailing `Z`.
- `masterSeed` is exactly 32 bytes encoded as 64 lowercase hexadecimal characters.
- SHA-256 is used for content hashes and deterministic seed derivation. `string.GetHashCode()` is never used
  for persisted identity.

## Diagnostics

Diagnostic codes are stable uppercase strings with a domain prefix and three digits:

| Prefix | Area |
| --- | --- |
| `PROJ` | Project format, migration, persistence, locking |
| `PAR` | Particles |
| `STR` | Structure |
| `SYM` | Symmetry |
| `JOB` | Job templates and supercells |
| `PRM` | Parameterization |

The project format defines `PROJ001`–`PROJ033`; The model adds `PROJ034` for project symmetry-metadata mismatch, the
`PAR001`–`PAR012` particle codes, and the `STR001`–`STR015` structure codes (`PAR003`, `STR008`, and `STR011`
are unused). The complete catalogue and help anchors are finalized in validation.

## JSON notation

- Property names use camelCase.
- Enums use camelCase strings (`"perspective"`, `"orthographic"`).
- Space-group enums use `none`, `uniqueAxisB`, `uniqueAxisC`, `hexagonal`, `rhombohedral`, and `originChoice1`,
  `originChoice2`. `uniqueAxisA` is reserved for a future catalog extension and is rejected in v1.
- Unknown properties are rejected at the project envelope and known nested objects; the per-object style map
  explicitly permits additional primitive keys.
- JSON is UTF-8, LF-only, without a byte-order mark.
