# Energy Model

The energy model describes which interactions are sampled, which clusters exist, and which reference
site/particle slots can carry site energies. It is geometric and symbolic: parameter values, including site
energies, are supplied later by parameterization templates.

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

Site energies are parameterization-template values, not model data. A template stores sparse flat entries keyed
by `(siteId, particleId)`:

- a missing entry means `0 eV`; an explicit `0 eV` entry is a preserved "reviewed and left zero" value;
- templates have no model background and there is no "override" or "reset to model" operation; clearing an entry
  returns it to `0 eV`;
- a `(siteId, particleId)` pair may appear once (`PRM014`); malformed keys are `PRM014`;
- values must be finite and within `-100..100 eV` (`PRM004`);
- a template entry for an unknown site/particle or a particle the site cannot occupy is a warning (`PRM008`)
  and is ignored without changing applied values or the signature;
- template limits are `PRM013`, and missing pair/group/kinetic-rule slots remain `PRM003` while site entries are
  optional sparse values rather than required slots.

Each entry applies to every compiled P1 position owned by its reference site; the void particle and forbidden
combinations stay `0 eV`. The implicit default build (no template selected) applies all-zero site energies.
Site energies act as local offsets and can represent fixed migration barriers on unstable sites. See
[parameterization templates](parameterization.md#site-energies) for editing, signatures, and the dense applied
table persisted as `energy.defect_background`.

## Costs and limits

| Quantity | Warning | Hard error |
| --- | ---: | ---: |
| Stable-environment pair positions | 500 | 5000 |
| Unstable-environment pair positions | 100 | 1000 |
| Cluster raw permutations | 500 | 5000 |
| Clusters per centre site | 4 | 10 |

The preview also reports the stable P1 position count, pair-image count, unique reference-site pair energy tables
(distinct `EnergyId` values shared across P1 multiplicity and stable directions), per-cluster permutation counts, and
estimated energy-table memory.

See the [ceria sample](https://github.com/seb-eis/mocassin-2/blob/main/samples/ceria/README.md) for a stable
environment plus an oxygen migration-edge cluster. The complete diagnostic catalog and consolidated
troubleshooting guidance are added with validation.

## Authoring environments and clusters in the GUI (25A1/25A2)

The Energy explorer root opens **Stable environment** and **Unstable environments**. The stable form edits the
cutoff, a staged filter list, a embedded radial-shell viewer, and the live stable totals; the advisory cost panel shows the shared
preview counts, labelled per unit cell (1,1,1), and shows **Preview unavailable** rather than zeros when the
environment has no valid preview. The unstable table lists every unstable reference site as `Custom` or
`Inherited`; the detail customizes, inherits, or copies an environment, shows the fixed-centre embedded radial-shell viewer, and
reports the sampled unstable–stable pair count for the effective custom or inherited environment. Copying from
another site stages the values; **Apply** creates the environment in one undo entry. **Inherit stable cutoff**
asks for confirmation before removing the custom environment.

- A filter row's **Enabled** flag is staged in the form. Disabled rows remain visible for comparison but are not
  saved; only enabled rows are committed.
- The embedded radial-shell viewer draws a 3D cutoff shell (three great-circle rings and cutoff box), highlights
  the selected filter, and uses the effective filter list to mark removed images with warning text. Selecting a
  filter highlights the affected site pair. The numeric filter table, not the diagram, is the authoritative
  representation.
- A non-positive cutoff or an invalid filter blocks Apply; large cutoffs are accepted, and the sampling-count
  guard reports the actual position count.
- Apply commits one undo entry. Foreign structure, particle, or site edits refresh the forms; an environment edit
  from another document marks an open unstable detail as conflicted.

**Clusters** opens the cluster table. The detail edits the name, centre, and ordered 2–8 offsets; offsets are
entered directly as fractional expressions, and the table shows the inferred resolved site, distance, and
duplicate/ring/filter status. The embedded viewer preview is read-only; it uses the cluster geometry encodings for periodic offsets and carries
energy/status metadata in tags and warnings. Clicking a surrounding point selects its offset row, and the numeric
offset table remains authoritative. The
permutation preview shows raw/unique counts, table size, and too-large suggestions; the add form never commits a
half-valid cluster. Template usage is informational and does not block deletion. **Duplicate** copies the cluster
with a new id and a generated display name; cluster names are not uniqueness keys.

The cluster document also hosts the compiled-model panel. **Compile preview** runs the shared validation and the
real `ModelCompiler` and shows the compiled counts and actual rule count; a failed request shows diagnostics and
no partial counts, and a stale request shows "Stale — compile again." without old counts. The advisory panel remains the per-unit-cell preview.

## Authoring site energies in the workspace (26A)

Open **Parameterizations → Parameterization templates** and select a template, or use **Add** to create a header-only
template from the compiled model. The template detail's **Site energies** section hosts the site-energy matrix;
there is no standalone **Site energies** document or template picker. A project with no template shows the workspace
empty state and cannot edit site energies until a template exists. Read-only sessions can compile and export but
cannot edit, add, delete, or remove invalid entries.

The section shows a site table with **Name**, **Stability**, **Non-zero**, and **Explicit** counts beside the matrix.
Rows are reference sites, columns are the custom particles used by at least one site's occupation set, and values
are electronvolt. The matrix pages 50 sites at a time; the site-name search, the `All`/`Stable`/`Unstable` filter,
and the **Non-zero only** toggle narrow the page without changing the model. Navigation from Problems and usage
entries uses `parameterization/{templateId}/siteEnergies/{siteId}/{particleId}/energyEv` and selects the template,
site, and exact particle cell in the workspace.

- A cell is editable only when the particle can occupy that site and the template is Current, Stale, or Unknown
  while the project has no structural validation errors; incompatible templates and structural project errors are
  read-only. Other cells show an em dash with a text reason.
- `Enter`/`F2` edits, `Enter` commits and moves down, `Escape` cancels, and arrow keys move the roving active cell.
  `Delete` clears the selected block. `Ctrl+C`/`Ctrl+V` copy and paste a rectangular TSV block; blank or `0` clears a
  sparse entry. A paste must fit the visible page and is all-or-nothing.
- **Row → 0** and **Column → 0** clear the selected rows or columns. A cell, row, column, paste, clear, or import is
  one undo entry.
- Leading `•` marks an explicit template entry (including an explicit `0 eV`), and the cell's accessible name ends
  with `, template-edited`. Bold/highlighted cells are non-zero; amber cells are non-zero site energies on unstable
  sites — fixed migration-barrier offsets, not computed total barriers. There is no model site-energy background and
  no reset-to-model action.
- Non-zero values must be finite and within `-100..100 eV` (`PRM004`); a stored particle that cannot occupy the site
  or an unknown site/particle is `PRM008`; a duplicate `(siteId, particleId)` key is `PRM014`.
- The **Invalid site-energy entries** card lists every stored item that cannot be a matrix cell: duplicate keys,
  out-of-range values, and unknown or forbidden site/particle targets. While it is non-empty, every matrix edit and
  Export are disabled. Use its single **Remove all invalid site-energy entries** action to rewrite the selected
  template's site energies to the valid subset in one undo entry. A template referenced by a build template cannot
  be repaired or deleted while referenced; the workspace names the build template(s), which can be edited or
  unlinked in the **Build** workspace first.
- **Import CSV** reads a full snapshot: `siteId,siteName,<particle names>` with positional metadata, UTF-8,
  invariant `.` decimals, and blank/`0` for no entry. Every current site and used particle must appear exactly
  once. The preview asks before replacing the selected template's complete site-energy array; malformed input
  changes nothing, other templates and pair/group/rule values are untouched. **Export CSV** writes the same full
  snapshot for the selected template and is disabled while the invalid card is non-empty. Import is available only
  in a writable workspace session; Export is available in a read-only session while the card is empty.
- The 24B read-only exchange matrices use the same control and remain read-only; only the workspace site-energy
  matrix is editable.
