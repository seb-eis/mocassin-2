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
  ],
  "siteEnergies": [
    { "siteId": "…", "entries": [{ "particleId": "…", "energyEv": -0.5 }] }
  ]
}
```

## Defaults and ordering

- A missing `stableEnvironment` loads `1.0 Å` with no filters.
- An unstable site without an authored environment inherits the stable cutoff for pair sampling but still
  requires an explicit environment when it is a cluster centre.
- The default environment is omitted on write when it equals the default. Empty `unstableEnvironments`,
  `clusters`, and `siteEnergies` arrays are omitted.
- A model with no energy sections therefore keeps its previous canonical JSON and hashes.
- `offsetVectors` is semantic and never re-sorted.
- `unstableEnvironments` sort by `siteId`, `clusters` by `id`, and `siteEnergies` by `siteId`.
- Filters sort by `(start, end, siteAId, siteBId)`; site-energy entries sort by `particleId`.
- `ProjectJson.CanonicalizeModel` applies these rules before save and hashing.
- `ProjectHasher.ComputeEnergy(ModelDefinition)` hashes only the canonical energy projection and is invariant
  to particle, structure, and transition edits.

## Limits

| Limit | Warning | Hard |
| --- | ---: | ---: |
| Stable positions | 500 | 5000 |
| Unstable positions | 100 | 1000 |
| Cluster raw permutations | 500 | 5000 |
| Clusters per centre | 4 | 10 |
| Cluster surrounding offsets | — | 2..8 |

Site energies must be finite and within `-100..100 eV`. All cost counts are `long`; the largest legal
cluster (`63⁹`) fits without overflow.

## Site-energy matrix and CSV exchange

The site-energy form is a matrix: rows are reference sites, columns are the custom particles used by at least one
site's occupation set, and values are eV. The implicit void particle is never a column or a used-particle member.
The form pages 50 sites and narrows the page with a site-name filter, a stability filter, and a non-zero filter.

Cell, row/column-zero, rectangular paste, and CSV import operations are one undo entry each. A cell is editable
only for a valid site/particle combination; the invalid card lists duplicate sets/entries, unknown references,
out-of-range values, forbidden occupations, and a set containing void. While that card is non-empty, matrix edits
and export are disabled; the card's single remove-all action drops the listed invalid site-energy entries in one
undo entry. A void set is repaired in the **Particle sets** document, not by the site-energy remove-all.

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
  A non-zero value on an invalid site/particle combination is `ENM016` and rejects the file; an out-of-range or
  non-finite value is `ENM015`.
- Export is UTF-8 without a BOM with `\n` line endings and RFC 4180 quoting; import accepts a BOM and
  `\n`/`\r\n`/`\r`. The file has no unit column; every value is eV.
- Import replaces the complete authored site-energy table after confirmation; it is all-or-nothing. Export is
  disabled while the invalid card is non-empty.

## Identities

For every directed pair candidate:

- `GeometryId` is a lowercase SHA-256 over the domain-separated canonical projection of
  `(centerSiteId, centerP, partnerSiteId, partnerP, offsetA, offsetB, offsetC, distanceBucketFm)`.
  The P1 indices distinguish shells that share a site pair, cell offset, and distance bucket.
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
