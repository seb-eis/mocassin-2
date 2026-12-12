# Energy Model

The energy model describes which interactions are sampled, which clusters exist, and which site energies
apply. It is geometric and symbolic: parameter values are supplied later by parameterization templates.

## Stable environment

The stable environment defines one cutoff and optional filters for every stable site.

- The default cutoff is `1.0 Å` with no filters when a project has no `stableEnvironment` section.
- The cutoff must be positive and finite. Large cutoffs are allowed; sampling-count warnings (`ENM017`) and the
  hard sampling limit (`ENM019`) guard the actual position count, so filters can keep a large cutoff practical.
- The environment defines the maximum distance for stable–stable pair sampling.

## Unstable environments

Each unstable site may define its own environment with its own cutoff and filters. If an unstable site has no
environment, pair sampling inherits the stable cutoff but samples unstable–stable pairs only. Clusters centred
on an unstable site still require an explicit unstable environment (`ENM007`).

## Filters

A filter removes pair interactions whose centre-to-partner distance lies in the inclusive range
`[start, end]`:

- stable filters are symmetric: `(A, B)` removes both `A → B` and `B → A`;
- a filter may use the same site for `siteAId` and `siteBId`, including the physical A–A case;
- unstable filters are one-directional: `siteAId` must equal the environment site, and `siteBId` is the
  partner;
- filter boundaries use the `1e-5 Å` distance-equality tolerance;
- `start` must not exceed `end`, and `end` must stay inside the environment cutoff (`ENM003`);
- a duplicate or mirrored stable filter is a redundant-filter warning (`ENM005`).

## Clusters

A cluster is a multi-body interaction centred on one reference site.

- `offsetVectors` contains only the surrounding positions, in definition order. The centre is implicit.
- A cluster must have 2–8 surrounding offsets (3–9 positions including the centre); one or more than eight is
  `ENM008`.
- Offsets are raw fractional vectors and may lie outside `[0, 1)`. Periodic images remain distinct positions and
  are not duplicates merely because they describe the same periodic image. The site is inferred from the offset.
- Every surrounding position must resolve to a stable position, must not be removed by a filter of the centre
  environment, and must stay inside the centre environment cutoff (`ENM010`). Two offsets that name the same raw
  surrounding position are `ENM009`; an offset that is the same raw position as the centre is `ENM011`.
- A cluster contributes to the energy of its centre only. To model the same geometry from another site,
  create another cluster with that site as centre.
- Raw permutations are `centreParticleCount × Π(surroundingParticleSetSize)`. More than 500 raw permutations
  warns (`ENM012`); more than 5000 is an error (`ENM013`).
- More than four clusters on one centre warns (`ENM020`); more than ten is an error (`ENM021`).

To fix an oversized cluster, reduce the number or size of the surrounding occupation sets, split the cluster,
or use a shorter-range environment. The cost preview reports raw and symmetry-reduced permutations before
compilation.

## Site energies

Site energies are sparse per site and particle:

- missing entries mean `0 eV`;
- a `(siteId, particleId)` pair may appear once (`ENM014`);
- values must be finite and within `-100..100 eV` (`ENM015`);
- an entry for a particle the site cannot occupy is a warning (`ENM016`).

Site energies act as local offsets and can represent fixed migration barriers on unstable sites. A
[parameterization template](parameterization.md#site-energy-overrides-and-reset) may override the model value;
the authored value remains the default.

## Costs and limits

| Quantity | Warning | Hard error |
| --- | ---: | ---: |
| Stable-environment pair positions | 500 | 5000 |
| Unstable-environment pair positions | 100 | 1000 |
| Cluster raw permutations | 500 | 5000 |
| Clusters per centre site | 4 | 10 |

The preview also reports the stable P1 position count, pair-image count, unique pair energy tables
(distinct `EnergyId` values), per-cluster permutation counts, and estimated energy-table memory.

See the [ceria sample](https://github.com/seb-eis/mocassin-2/blob/main/samples/ceria/README.md) for a stable
environment plus an oxygen migration-edge cluster. The complete diagnostic catalog and consolidated
troubleshooting guidance are added with validation.

## Authoring environments and clusters in the GUI (25A1/25A2)

The Energy explorer root opens **Stable environment** and **Unstable environments**. The stable form edits the
cutoff, a staged filter list, a radial shell, and the live stable totals; the advisory cost panel shows the shared
preview counts, labelled per unit cell (1,1,1), and shows **Preview unavailable** rather than zeros when the
environment has no valid preview. The unstable table lists every unstable reference site as `Custom` or
`Inherited`; the detail customizes, inherits, or copies an environment, shows the fixed-centre radial shell, and
reports the sampled unstable–stable pair count for the effective custom or inherited environment. Copying from
another site stages the values; **Apply** creates the environment in one undo entry. **Inherit stable cutoff**
asks for confirmation before removing the custom environment.

- A filter row's **Enabled** flag is staged in the form. Disabled rows remain visible for comparison but are not
  saved; only enabled rows are committed.
- Selecting a filter highlights the affected site pair in the radial shell. The numeric filter table, not the
  diagram, is the authoritative representation.
- A non-positive cutoff or an invalid filter blocks Apply; large cutoffs are accepted, and the sampling-count
  guard reports the actual position count.
- Apply commits one undo entry. Foreign structure, particle, or site edits refresh the forms; an environment edit
  from another document marks an open unstable detail as conflicted.

**Clusters** opens the cluster table. The detail edits the name, centre, and ordered 2–8 offsets; offsets are
entered directly as fractional expressions, and the table shows the inferred resolved site, distance, and
duplicate/ring/filter status. The 2D mini preview is read-only and the numeric offset table is authoritative. The
permutation preview shows raw/unique counts, table size, and too-large suggestions; the add form never commits a
half-valid cluster. Template usage is informational and does not block deletion. **Duplicate** copies the cluster
with a new id and a generated display name; cluster names are not uniqueness keys.

The cluster document also hosts the compiled-model panel. **Compile preview** runs the shared validation and the
real `ModelCompiler` and shows the compiled counts and actual rule count; a failed request shows diagnostics and
no partial counts, and a stale request shows "Stale — compile again." without old counts. The advisory panel remains the per-unit-cell preview. The site-energy form,
editable matrix/CSV workflow, and the 24B read-only matrix integration are the 25A3 slice and are not part of this
GUI revision; use the existing CLI/build path for site energies until 25A3 lands.
