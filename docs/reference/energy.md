# Energy Model Reference

This page defines the project section shape, defaults, limits, and identities of the energy model. It does
not duplicate the diagnostic catalog; the complete `ENM` reference is the [diagnostics page](diagnostics.md).

## Sections

The energy model is flat under `model`:

```json
{
  "stableEnvironment": {
    "cutoff": 2.7,
    "filters": [
      { "start": 0.0, "end": 1.0, "siteAId": "…", "siteBId": "…" }
    ]
  },
  "unstableEnvironments": [
    { "siteId": "…", "cutoff": 1.5, "filters": [] }
  ],
  "clusters": [
    {
      "id": "…",
      "name": "Oxygen migration edge",
      "centerSiteId": "…",
      "offsetVectors": [[-0.25, 0.0, 0.0], [0.25, 0.0, 0.0]]
    }
  ]
}
```

## Defaults and ordering

- A missing `stableEnvironment` loads `1.0 Å` with no filters.
- An unstable site without an authored environment inherits the stable cutoff for pair sampling but still
  requires an explicit environment when it is a cluster centre.
- The default environment is omitted on write when it equals the default. Empty `unstableEnvironments` and
  `clusters` arrays are omitted.
- A model with no energy sections therefore keeps its previous canonical JSON and hashes.
- `offsetVectors` is semantic and never re-sorted.
- `unstableEnvironments` sort by `siteId` and `clusters` by `id`.
- Filters sort by `(start, end, siteAId, siteBId)`.
- `ProjectJson.CanonicalizeModel` applies these rules before save and hashing.
- `ProjectHasher.ComputeEnergy(ModelDefinition)` hashes only the canonical stable environment, unstable
  environments, and clusters; it is invariant to particle, structure, transition, and template site-energy
  edits. Site energies are owned by the selected parameterization template (ADR 0020).

## Limits

| Limit | Warning | Hard |
| --- | ---: | ---: |
| Stable positions | 500 | 5000 |
| Unstable positions | 100 | 1000 |
| Cluster raw permutations | 500 | 5000 |
| Clusters per centre | 4 | 10 |
| Cluster surrounding offsets | — | 2..8 |

Template site-energy values must be finite and within `-100..100 eV` (`PRM004`). All cost counts are `long`;
the largest legal cluster (`63⁹`) fits without overflow.

## Site-energy matrix and CSV exchange

Site energies are parameterization-template values, stored sparsely per `(siteId, particleId)`. The
**Parameterization templates** workspace hosts the site-energy matrix in its template detail; there is no
standalone site-energy document or picker. Rows are reference sites, columns are the custom particles used by
at least one site's occupation set, and values are eV. The implicit void particle is never a column or a
used-particle member. A project with no parameterization template has no site-energy values to edit until a
template is created with **Add**; the implicit default build uses all-zero site energies. The workspace also shows
a site table with an **Explicit** count beside **Non-zero**.

The section pages 50 sites and narrows the page with a site-name filter, a stability filter, and a non-zero filter.
Cell, row/column-zero, rectangular paste, clear, and CSV import operations are one undo entry each. A cell is
editable only for a valid site/particle combination and a non-incompatible template in a project without structural
validation errors; a missing entry is `0 eV`, an explicit stored zero is a real entry, and a stored entry carries
the `•` marker and `, template-edited` accessible suffix. The invalid card lists duplicate `(siteId, particleId)`
keys (`PRM014`), out-of-range values (`PRM004`), and unknown site/particle or forbidden occupation entries
(`PRM008`). While that card is non-empty, matrix edits and export are disabled; the card's single remove-all action
rewrites the selected template's site energies to its valid subset in one undo entry when Core permits the
repaired candidate (a template referenced by a build template is not repairable in 26A).

The CSV is a full snapshot with two positional metadata columns and one column per used custom particle:

```text
siteId,siteName,<particle name 1>,<particle name 2>,...
<site GUID>,<site name>,<value or blank>,<value or blank>,...
```

- The first two fields are positional metadata; later fields are particles by position, so a particle legally
  named `siteId` or `siteName` is an ordinary later column. Duplicate particle columns are rejected.
- Every current reference site and every used custom particle must appear exactly once; a missing, extra, or
  duplicate row/column rejects the whole file.
- Values use invariant `.` decimals, optional sign/exponent, no thousands separators; `0` or blank means no entry.
  A non-zero value on an invalid site/particle combination is rejected with `PRM008`; an out-of-range or
  non-finite value is rejected with `PRM004`.
- Export is UTF-8 without a BOM with `\n` line endings and RFC 4180 quoting; import accepts a BOM and
  `\n`/`\r\n`/`\r`. The file has no unit column; every value is eV.
- Import replaces the complete site-energy array of the selected template after confirmation; it is
  all-or-nothing and leaves other templates, pair/group sets, and rule frequencies untouched. Export is
  disabled while the invalid card is non-empty.

## Identities

For every directed pair candidate:

- `GeometryId` is a lowercase SHA-256 over the domain-separated canonical projection of
  `(centerSiteId, centerP, partnerSiteId, partnerP, offsetA, offsetB, offsetC, distanceBucketFm)`.
  The P1 indices distinguish shells that share a site pair, cell offset, and distance bucket. The `offset` is the
  sampled shell representative offset, which compiled pair geometries and previews preserve even when it differs
  from the shortest minimum-image vector of the two base positions in a multi-image shell.
- `EnergyId` is the shared energy-table identity. For an achiral pair it equals `GeometryId`. For a chiral
  pair it is the lexicographically smaller of the two directions' `GeometryId` values.
- `ChiralPartnerGeometryId` is the inverse direction's `GeometryId` when a chiral partner exists.
- Chirality is a symmetric pair property: the inverse must be outside both directed centres' stabilizer
  orbits. If either centre maps the inverse onto the forward direction, the pair is achiral and each direction
  keeps `EnergyId == GeometryId`. Only reciprocal orbit-inverse matches are linked; a one-way match is left
  achiral.

The compiler uses `EnergyId` as the compiled `object_id`; parameterization stores one value per `EnergyId` (see
[parameterization template values](project-format.md#parameterization-template-values)).

## API surface

- `Mocassin.Core.Model.Energy` owns the records, `EnergyLimits`, and `IEnergyQuery`.
- `Mocassin.Symmetry.Energy` owns the sampler, geometry validator, cost preview, pair preview, and cluster
  geometry preview.
- `Mocassin.Packages.Energy.EnergyCompilePreviewService.Create(project, cancellationToken)` validates and compiles
  the whole project and returns a Packages-owned summary. `ModelSignature` is the successful compiler report
  signature; a validation/compiler failure returns null with diagnostics; cancellation throws and never returns a
  partial summary.
- `IEnergyPreviewService.TryCreatePreview(..., out diagnostics)` returns `null` on invalid user data and never
  throws for user data.
- The preview cache key includes the energy hash, structure hash, full canonical model hash (so particle and
  particle-set edits invalidate cached counts), requested cell counts, catalog version, and symmetry contract
  version.

The ceria and barium-zirconate sample projects include energy sections and mirror the contract fixtures.
