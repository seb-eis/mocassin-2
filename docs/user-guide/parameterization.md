# Parameterization Templates

A parameterization template supplies the numerical values that a compiled model leaves open: pair interaction
energies, cluster energies, site energies, and kinetic attempt frequencies. The model defines geometry and
semantics; the template defines the values that are applied to it.

Parameterization provides the library API and the graphical **Parameterization templates** workspace (spec 26A).
The `mocassin build` command selects a template with `--parameterization` or through a build template and applies it
after compilation. The job-template editor arrived in spec 26B and the Build workspace with build recipes, package
build, deploy, and history arrived in spec 26C; a build template can be edited or unlinked in the Build workspace.

## What a template contains

A template stores stable compiled identities, compact display descriptors, and sparse values:

- **Stable and unstable pair sets**, keyed by the shared reference-site pair `energyId`. Every stable pair table is
  symmetric under particle exchange `(p,q) ↔ (q,p)` and stores one shared value; reciprocal chiral partners share one
  `energyId`/table/value, while unstable–stable tables are ordered. Independent mirrored values do not exist.
- **Group sets**, keyed by `clusterEnergyId` plus the canonical particle occupation tuple.
- **Site energies**, keyed by `(siteId, particleId)`.
- **Kinetic transition rule sets**, keyed by `(transitionKind, transitionId)` and `ruleGeometryId`.

Creating a template writes one **set header** for every compiled pair table, cluster table, and kinetic
transition collection, but no values. Headers make the template self-describing for the editor and for a later
diff; values stay sparse.

Sparse means "not parameterized":

| Missing value | Effective default |
| --- | --- |
| Pair energy | `0 eV` |
| Group energy | `0 eV` |
| Kinetic rule frequency | the compiled default (`1e13 Hz` in v1) |
| Site energy | `0 eV` (missing entry; an explicit `0 eV` is a real entry) |

An explicit `0 eV` or an explicit default frequency is a real entry. It records that the value was reviewed,
which is different from leaving it unset.

Templates are stored in the project's `parameterizations` array. There is no separate template file. See
[Project format](../reference/project-format.md#parameterization-template-values) for the JSON shape,
canonical ordering, and limits.

## Creating a template

Template creation is available from the library (`ParameterizationFactory`) and from **Add** in the
**Parameterization templates** workspace. **Add** validates and compiles the model-only snapshot off the UI thread,
creates a header-only template with a UUIDv7 identifier, the current UTC time, the compiled signature, and a unique
generated name (`Parameters`, `Parameters 2`, …), and commits one undo entry after the document-size preflight. The
factory consumes the same project snapshot that produced the compiled model:

```csharp
var project = await store.LoadAsync("samples/ceria/ceria.mocprj");
var compilation = new ModelCompiler().Compile(project.Project!);
var factory = new ParameterizationFactory();

var result = factory.Create(
    project.Project!,
    compilation.Model!,
    new ParameterizationTemplateOptions { Name = "Ceria parameters" });

foreach (var diagnostic in result.Diagnostics)
{
    Console.WriteLine(diagnostic);
}
```

Creation:

- assigns a UUIDv7 identifier (or uses the supplied `Id`);
- records `TimeProvider.GetUtcNow()` (or the supplied `CreatedUtc`);
- records the compiled `ModelSignature`;
- partitions pair tables into stable and unstable sets by the centre reference site's stability;
- writes one header per compiled pair table, cluster table, and kinetic transition collection;
- writes no site-energy entries and never fills values;
- reports a case-insensitive duplicate name as the `PRM010` warning;
- does not mutate the project.

A newly created template therefore describes exactly the same effective values as an unparameterized build:
zero pair and group energies, compiled rule frequencies, and zero site energies.

The template name is a label, not a reference. Identifiers are what build templates use. Two templates may
target the same compiled model; a duplicate name is only a warning. Commit a template through
`ProjectEditor.AddParameterizationTemplate` and let project validation re-check its structure.

### Checked-in golden templates

Two populated project fixtures are checked in as worked examples:

- `samples/parameterizations/ceria-parameters.mocprj` — the ceria values with one stable Ce–O reference-site pair
  set shared across 12 P1 directed shells and one unstable set shared across 24 P1 copies, plus the cluster and
  site-energy values.
- `samples/parameterizations/barium-zirconate-parameters.mocprj` — the barium-zirconate values with four achiral
  reference-site pair sets (one H–O and three self-inverse H–H shells).

Both are ordinary projects: open one, compile its model, and apply its single template. Their applied values
and parameterization signatures are pinned by the golden fixtures under `tests/contracts/parameterizations/`
and `tests/contracts/projections/parameterization/`, which are regenerated through the real compiler and
apply path (`MOCASSIN_UPDATE_GOLDENS=1`). The generated P1/P4mm link-change fixtures
(`tests/contracts/project-chiral-p1.mocprj` and `project-chiral-p4mm.mocprj`) cover reciprocal chiral links and
the changed-chiral-link case; Step 11's distinct-site chiral tables provide an additional real-model case.

## Graphical parameterization workspace (26A)

Open **Parameterizations → Parameterization templates** (or the `model.open.parameterization` command). The
master-detail document lists every template in the project with **Name**, **Signature**, **Created**,
**Modified (session)**, **Completeness**, and **Usage** columns. Search matches the template name, signature text,
and hidden identifier; the shared severity filter and typed sorting apply, with absent session-modified and
completeness values sorting last. Multi-select supports duplicate, delete, and export. The template detail shows the
overview/name form, signature status and both signatures, created/modified facts, build-template usage,
completeness summary, and the selected section.

Compilation is explicit: opening the document or selecting a template never compiles. **Compile model** validates
and compiles a model-only snapshot (with parameterizations, job templates, and build templates withheld during the
model-signature check), shows cancellable busy progress, and stores the opaque compiled handle, model signature, and
model hash. A model edit invalidates that session immediately (banner: *The model changed; compile the model to
compare templates.*); template, site-energy, metadata, view, job-template, and build-template edits and saves keep
the session. Status precedence is **Incompatible** → **Unknown** → **Stale** → **Current**:

- **Current** (green) — the template signature equals the compiled model signature; all value sections are editable.
- **Stale** (amber) — signatures differ; the banner shows the diff counts and **Review rebase…** opens the modal
  rebase dialog. Pair, group, and frequency edits are disabled until rebase.
- **Unknown** (neutral) — no successful compiled session exists for the current model; compile to classify.
  Site energies and rename remain available when the project has no structural validation errors.
- **Incompatible** (red) — structural `PRM` errors, empty name/signature, or a malformed signature; the template is
  read-only. Delete is the recovery action when Core validation permits it. A structurally invalid template that a
  build template references cannot be deleted or repaired in 26A/26C while referenced; the workspace names the
  blocking build template(s), which can be edited or unlinked in the **Build** workspace first.

**Lifecycle.** **Add** creates a header-only template from the compiled model (see above). **Duplicate** copies the
full template with a new UUIDv7, creation time, same signature and values, and a unique `<name> copy` name in one
undo entry per batch. **Rename** commits on Enter/focus loss as one undo entry; empty names are rejected (`PROJ020`)
and duplicate names are accepted with the `PRM010` warning. **Delete** uses the Core final-candidate batch operation
`ProjectEditor.RemoveParameterizationTemplates`: the whole final project validates once, one undo entry is recorded,
and deleting several offending templates together recovers atomically when the remaining project is error-free. The
build-template usage pre-check blocks the whole batch and names the dependent build template(s) that must be edited
or unlinked in the Build workspace first. **Import JSON…** and
**Export JSON…** exchange a valid `.mocprj` project fragment containing only the selected `parameterizations`
(same project `schemaVersion` and template shape; no separate template file or envelope). Export is allowed
read-only, refuses incompatible/structurally invalid selection, and writes canonical indented UTF-8 without BOM.
Import validates the whole fragment and the combined destination project, allows duplicate names only as warnings,
rejects duplicate identifiers, and adds the templates through one all-or-nothing undo entry.

**Value sections.** Selecting a template row supplies the active template to every section:

- **Site energies** hosts the former spec-25 site-energy matrix inside the workspace. The template list is the only
  template picker/create host; there is no standalone **Site energies** document. Rows are reference sites, columns
  are used particles, cells are eV, and the site table adds an **Explicit** count beside **Non-zero**. Explicit
  entries (including explicit `0 eV`) carry the leading `•` marker and `, template-edited` accessible suffix;
  non-zero cells are highlighted and unstable-site barrier offsets use the amber barrier state. Editing `0` or blank
  clears the sparse entry; row/column zero, rectangular TSV paste, and full-snapshot `siteId,siteName,<particle
  names>` CSV remain one undo entry each. The invalid-entries card lists `PRM004`/`PRM008`/`PRM014` items, gates
  editing/export until repaired, and offers the explicit **Remove invalid entries** repair (when the template is not
  build-referenced). There is no model site-energy background and no reset-to-model action.
- **Stable pair energies** and **Unstable pair energies** list compiled pair tables filtered by site, distance, unset,
  or non-zero. The shared matrix shows required slots only; stable mirror cells share one normalized entry and show
  the symmetric descriptor, and reciprocal chiral tables also show the partner descriptor; unstable–stable tables
  remain ordered. Bulk set-all-zero writes explicit zeros, clear/row/column remove sparse entries,
  copy/paste uses headerless TSV with atomic validation, and explicit-column CSV uses
  `kind,energyId,centerSiteId,partnerSiteId,distanceBucketFm,isChiral,centerParticleId,partnerParticleId,energyEv`.
- **Group energies** list compiled cluster tables filtered by centre site, unset, or non-zero. Canonical occupations
  page 50 rows at a time with symmetry-equivalent counts; selected-row editing, bulk set-filtered-zero/paste/clear,
  and explicit-column CSV
  `clusterEnergyId,clusterId,centerSiteId,occupationParticleIds,energyEv` replace only the group family in one undo
  entry each.
- **Transition rule frequencies** group abstract kinetic rules by transition and page 50 rows at a time with rule
  id, S0/S1/S2 paths, representative direction (display only), flags (inverse/shared), dependent count
  (additional materialized directions sharing the rule), frequency, and status. Expressions use the shared numeric grammar; values
  must be finite, positive, and quantizable (`PRM005`). Bulk fill (`1e13 Hz`), scale by factor, clear, and copy a
  source transition set by unique semantic key are one undo entry each. The distribution card shows kinetic
  effective min/median/max and fixed-decade histogram buckets with accessible text alternatives.
- **Completeness and quality** shows host-computed counts (sets/rules, required/set/unset/non-default, explicit zeros,
  effective energy/frequency ranges, symmetric/chiral linkage and mirrored pair conflicts, signature status), **Fill unset with defaults** (one undo;
  refuses stale/read-only/compile-needed/warning entries/limits/over-cap candidates with `PRM013`),
  **Export report** (deterministic Markdown, allowed read-only), **Show problems**, and **Open Problems**. The
  quality list merges structural template diagnostics (`PRM004`, `PRM005`, `PRM013`, `PRM014`, null elements),
  project-level diagnostics under `parameterization` (`PRM010`, `PROJ020`, duplicate IDs/cap), all diagnostics
  returned by `ParameterizationService.Validate` — template-structural `PRM004`/`PRM005`/`PRM013`/`PRM014` and
  compiled-bound `PRM001`, `PRM002`, `PRM003`, `PRM006`, `PRM008`, `PRM011`, `PRM012`, `PRM015`, `PRM016` (it does
  not emit `PRM007` or `PRM009`) — and the retained `PRM009` rebase diagnostic from the last rebase until the
  template changes. Build-template reference diagnostics remain in the shared Problems channel and the
  blocked-delete banner. `PRM007` stays retired; no new diagnostic code is added.

**Rebase dialog.** Toolbar **Rebase…** and the stale banner open **Rebase parameterization template**. It shows
unchanged, added, removed, and geometry-changed rows, strategies **Keep matching** (default), **Nearest geometry**
(with a femtometre tolerance and per-item nearest-match checkboxes), and **Reset**, plus a migration report with
copied/defaulted/dropped/ambiguous counts and the `PRM009` message. Nothing is written until **Apply rebase**;
**Cancel** is the initial focus and Escape cancels. Before applying, the workspace verifies the captured project,
compiled signature, and template snapshot are still current; a concurrent project/model change refuses to apply and
asks the user to reopen rebase. A successful confirm updates the template signature/headers and values in one undo
entry and retains `PRM009` in quality until the template changes.

**Validation, limits, and read-only.** Every workspace mutation commits through the single edit coordinator and Core
whole-project validation; there is no validation bypass. Structural project errors disable Add, Duplicate, Rename,
Import, value/bulk/CSV edits, fill defaults, and rebase, while Delete remains the final-candidate recovery path.
Read-only sessions disable edits/imports and allow **Compile model**, exports (JSON, CSV, report), viewing, filters,
inspector, and navigation. **Compile model** also remains reachable from the empty/no-selection workspace card, so a
project with no templates can compile (including read-only) before creating or inspecting a template. The shared
Problems channel is wired through **Open Problems** in the detail and quality panel.
Every growing edit preflights the exact serialized save bytes against the configured
`ProjectStoreOptions.MaxDocumentBytes` cap. Single-cell edits and rename use a cached-bound fast path and run the
exact fallback check before committing when the bound could cross the cap. Growth commands — Add's model-only
compile/create, Duplicate, Import JSON, Rebase confirm, bulk/paste/CSV applies, and Fill unset defaults — run their
work and exact preflight off the UI thread with `IsBusy` progress and a **Cancel operation** action. Fill unset
defaults holds the same busy/cancel operation across both the default materialization (with the cancellation token
passed into `FillUnsetDefaults`) and its exact candidate-size preflight; cancellation leaves the project and undo stack
unchanged. Over-cap candidates are refused with `PRM013` and no undo entry.
`ProjectStore.SaveAsync` and `WriteAutosaveAsync` enforce the same cap, and `MaxAppliedValueBytes` remains the
separate dense apply-time limit.

## Editing values

`ParameterizationTemplateEditor` provides pure template mutations. Every operation validates the stable key,
returns a new template, and never mutates its input. The returned `ParameterizationTemplateEditResult` carries
the candidate template and any structural diagnostics.

```csharp
// Pair or group energy.
var pair = ParameterizationTemplateEditor.SetPairEnergy(
    template, energyId, centerParticleId, partnerParticleId, new EnergyEv(-0.5));

var group = ParameterizationTemplateEditor.SetGroupEnergy(
    template, clusterEnergyId, occupationParticleIds, new EnergyEv(0.48));

// Kinetic attempt frequency.
var rule = ParameterizationTemplateEditor.SetRuleFrequency(
    template, TransitionKind.Kinetic, transitionId, ruleGeometryId, new FrequencyHz(2.0e13));

// Site energy (eV); clear returns the sparse default 0 eV.
var site = ParameterizationTemplateEditor.SetSiteEnergy(
    template, siteId, particleId, new EnergyEv(-0.5));

// Clear a value: the slot falls back to its default.
var cleared = ParameterizationTemplateEditor.ClearPairEnergy(
    template, energyId, centerParticleId, partnerParticleId);

// Rename the label. The identifier is unchanged.
var renamed = ParameterizationTemplateEditor.Rename(template, "Ceria parameters v2");
```

- A `Clear*` operation removes the entry; it does not write the default value. The effective value then comes
  from the model defaults described above.
- `SetPairEnergy` normalizes every stable entry to the lexicographically smaller particle orientation and stores one
  shared value. Writing the mirrored orientation updates the same entry; reciprocal chiral links share the same
  table, while unstable–stable entries stay ordered.
- `SetGroupEnergy` identifies the entry by the canonical occupation tuple in site order.
- `ParameterizationTemplateEditor.ClearValues` removes every explicit value, including site-energy entries,
  while keeping the identity, name, model signature, and set headers.
- Look up stable keys in the template or the compiled model, not in authored array positions. Unknown keys are
  reported as diagnostics rather than silently creating a new identity.

The editor operations are the same ones the parameterization workspace drives from the GUI. Bulk fill, filtering,
and JSON exchange are editor conveniences; parameterization exposes only the pure operations and the
summary/diff data they need.

## Reading the summary

`ParameterizationFactory.Describe(project, model, template)` returns the same `ParameterizationSummary` type
that creation returns. Passing `null` describes the implicit default template. The summary reports:

- stable and unstable pair-table counts, the number of required pair slots, and the explicitly set pair values;
- group-table and group-slot counts, and explicitly set group values;
- kinetic rule-set and kinetic rule-slot counts, and explicitly set rule frequencies;
- site-energy slot and explicit site-energy entry counts;
- the chiral pair-table count;
- the total required, set, unset, and non-default value counts;
- effective energy and frequency ranges, including the effective site-energy values;
- the estimated dense applied-value size in bytes;
- the share of explicit pair/group values taken by their most frequent non-default value;
- the count of non-parameterizable Metropolis rule collections;
- `HasExplicitValues`, which is false for a template with only set headers.

Effective ranges are what applying the template would produce, not a copy of the authored template text. The
median frequency uses the middle value for an odd rule count and the mean of the two middle values for an even
count.

Required pair slots follow the compiled table:

- every stable table (chiral or achiral) requires the distinct unordered particle pairs, because the solver applies
  the symmetric shared table in both directions;
- an unstable–stable table requires `|centre mask| × |partner mask|` ordered values.

The summary is deterministic and culture-independent. It is a read-only view; it never applies, saves, or
mutates a template or project.

## Applying a template

`ParameterizationService.Apply` composes the compiled model and the applied values into a build-time
`ParameterizedModel`. It is a library operation; the build pipeline (`mocassin build`) calls it after
compilation, and the graphical workspace previews the same signature, diff, validation, and apply report.

```csharp
var service = new ParameterizationService();
var result = service.Apply(project, compilation.Model!, template);

if (!result.IsSuccess)
{
    foreach (var diagnostic in result.Diagnostics)
    {
        Console.WriteLine(diagnostic);
    }

    return;
}

ParameterizedModel applied = result.Model!;
Console.WriteLine(applied.Signature);
```

A template is applied as follows:

- A `null` template selects the **implicit default**. Projects such as
  `samples/simulations/ceria-kmc.mocprj` that have `parameterizations: []` therefore remain buildable: pair,
  group, and site energies are `0 eV`, and kinetic rule frequencies are the compiled default (`1e13 Hz` in v1).
- The template's `modelSignature` must equal the compiled `CompiledModel.ModelSignature`. A mismatch returns
  `PRM001`, no `ParameterizedModel`, and a `ParameterizationDiff` on the result that lists the added, removed,
  and matched stable keys and any related geometry changes. Values are never silently reused across a changed
  model; rebase is an explicit operation.
- Missing sparse values use the defaults. An explicit `0 eV` or explicit default frequency is a real entry.
- Every effective value is quantized to 12 decimal places with round-half-away-from-zero, and negative zero is
  normalized to positive zero. The quantized values are stored in `ParameterizationValues` and signed, so the
  package payload and the signature cannot drift.
- The result carries the completeness summary even when the apply fails with `PRM001` or a resource-limit
  error, so a caller can explain what would have been applied.
- Warnings do not fail an apply. A template entry with an unknown stable key or a particle a reference site
  cannot occupy is ignored with `PRM002` or `PRM012`; an invalid site-energy target is ignored with `PRM008`.
  The ignored entry does not change the applied values or the signature.

The parameterization signature is distinct from the compiled-model signature. A value-only change, including a
template site-energy change, changes `ParameterizedModel.Signature` but not `ModelSignature`; a geometry,
particle, transition, encoding, or catalog change invalidates the template.

`ParameterizationOptions.MaxAppliedValueBytes` bounds the dense applied-value arrays before allocation. A model
whose dense values exceed the limit returns `PRM013` and no `ParameterizedModel`.

`ParameterizationService.Describe` returns the same `ParameterizationSummary` as
`ParameterizationFactory.Describe`, including for the implicit default.

## Site energies

Site energies are template-owned numerical values. There is no model site-energy background, no override layer,
and no reset-to-model operation: a template stores a complete sparse site-energy array keyed by
`(siteId, particleId)`, and a missing entry means `0 eV`. An explicit `0 eV` entry is real data and records that
the value was reviewed; it is distinct from leaving the entry absent even though both apply `0 eV`.

```csharp
var edited = ParameterizationTemplateEditor.SetSiteEnergy(
    template,
    siteId,
    particleId,
    new EnergyEv(0.1));

var applied = service.Apply(project, model, edited.Template);
```

Each entry applies to every compiled P1 position owned by its reference site. Particle `0` (void) and particles
the site cannot occupy stay `0 eV`. Clearing an entry returns it to the sparse default:

```csharp
var cleared = ParameterizationTemplateEditor.ClearSiteEnergy(template, siteId, particleId);
```

An entry that names an unknown site or particle, or a particle the site cannot occupy, is a `PRM008` warning and
is ignored; it does not change applied values or the parameterization signature. Structural duplicate keys are
`PRM014`, out-of-range or non-finite energies are `PRM004`, and template limits are `PRM013`. The implicit
default (no template selected) applies all-zero site energies. Changing template site energies changes the
parameterization signature and document hash, but not the compiled model signature.

The applied site-energy table is the dense `[position][particle]` table in ascending P order, row-major, exactly
as the package writer writes it to `energy.defect_background` and the energy engine consumes it.

## Diff and rebase

A template stores the compiled-model signature it was created against. When the model changes, `Apply` rejects
the template with `PRM001` before any stable ID is matched. `ParameterizationService.Diff` explains the
difference without applying or saving anything:

```csharp
var diff = new ParameterizationService().Diff(project, model, template);
```

The diff classifies every pair, group, kinetic-rule, and site-energy slot:

- **Added** — the compiled model requires the slot, but the template has no entry; applying would use the
  default.
- **Removed** — the template has an entry, but the compiled model no longer has that stable identity; applying
  would ignore it. Site-energy entries use its exact `(siteId, particleId)` identity.
- **Matched** — the stable identity and the stored descriptor agree; the value is unchanged.
- **Geometry changes** — a removed and an added pair or group key share a conservative logical descriptor, such
  as the same unordered site pair. This is display information only. It does not authorize copying a value.

`Diff` with a `null` template describes the implicit default: every required compiled slot is **Added**, and
nothing is **Removed**. Diffs are deterministic and ordered by value kind and stable key.

### Rebase strategies

`ParameterizationService.Rebase` returns a new template, its report, and a `PRM009` informational diagnostic.
It never mutates the input template or model and never saves the result; the caller decides whether to commit
the returned template through the project editor.

| Strategy | Copy behavior | Use when |
| --- | --- | --- |
| `KeepMatching` (default) | Copy only exact stable-identity matches. New slots default and removed entries are dropped. | Catalog or contract changes where the stable IDs survive. |
| `NearestGeometry` | Do everything `KeepMatching` does, then copy a removed **pair** value into a unique added pair slot with the same logical site pair and chiral flag, the same particle pair, and a distance-bucket difference within `NearestDistanceToleranceFm`. | A cell or geometry change where the pair identity changes but the geometry is still recognizably the same. |
| `Reset` | Keep the template ID, name, and creation time, adopt the new model signature and set headers, and clear every value. | Start over without breaking build-template references. |

`NearestGeometry` is deliberately conservative:

- it matches pair values only — groups, kinetic rules, and site energies require exact IDs;
- a candidate must use the same particle pair; the strategy never copies a value between different particles;
- more than one candidate is ambiguous, is reported, and copies nothing; reference-site reduction makes ceria's
  stable and unstable pair sets unique, so a cell change no longer produces ambiguous ceria matches;
- chiral entries are exact-ID only. A changed chiral link or a changed chiral geometry drops the old shared
  value and defaults the new slots, because the template stores no reciprocal-link identity that could prove
  the link is unchanged.

`Reset` is not the same as creating a new template. `ParameterizationFactory.Create` assigns a new
`ParameterizationId`; `Reset` preserves the existing identity so build templates keep working.

### Reading the rebase report

`ParameterizationRebaseReport` reports:

- the strategy and the pre-rebase diff;
- `CopiedValues` — explicit values copied by exact identity or by a unique nearest descriptor;
- `DefaultedValues` — current required slots left unset, which therefore use defaults;
- `DroppedValues` — template entries discarded without a value copy (for `Reset`, every entry);
- `AmbiguousMatches` — nearest pairs with more than one candidate, or several stale entries competing for one
  target; nothing was copied for them;
- `DescriptorMatches` — the nearest-descriptor subset of the copies;
- `DescriptorMatchDetails` — every nearest copy, with the removed key, added key, value, and source/target
  distance buckets. The list length equals `DescriptorMatches`.

`PRM009` (info) carries the same counts in its message. Treat it as a review prompt, not a failure: inspect the
dropped and ambiguous counts before saving the rebound template, especially when the model geometry changed.

`Reset` preserves the template identity but reports every previous entry as dropped and every required slot as
defaulted, so a reset is visible in the report rather than looking like a silent loss.

## Limits and diagnostics

The structural template limits and malformed stable keys are reported by the `PRM` diagnostic family.
Apply reports `PRM001` for a stale model signature, `PRM002` for unknown keys or descriptor disagreements,
`PRM003` when required slots are unset, `PRM004`/`PRM005` for invalid effective energies or frequencies,
`PRM006` when an explicit template has no explicit values, `PRM008` for invalid site-energy targets,
`PRM011` for ignored Metropolis rule sets, `PRM012` for particles a reference site cannot occupy, `PRM013` for
resource limits, `PRM015` for suspiciously uniform values, and `PRM016` for implausible frequencies. Rebase
additionally reports `PRM009` with the copied, defaulted, dropped, and ambiguous counts.

See the [diagnostics reference](../reference/diagnostics.md) for the registered codes and the
[energy model](energy.md#site-energies) for how site energies act as local offsets and migration barriers.
