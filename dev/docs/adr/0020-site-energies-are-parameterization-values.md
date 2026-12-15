# ADR 0020 — Site Energies Are Parameterization Values

- **Status:** Accepted
- **Date:** 2026-12-14
- **Deciders:** Project owner

## Context

MOCASSIN separates the structural/semantic model from the numerical values that parameterize it. Pair
interactions and cluster interactions are defined geometrically in the model and receive their energies from a
parameterization template; kinetic attempt frequencies are likewise template values.

Site energies were left in the model (`model.siteEnergies`, sparse per-site/particle entries). This is an
overlooked defect inherited from the original application. A site energy (a local offset and the mechanism for
fixed unstable-site migration barriers) is an interchangeable numerical parameter, not geometry or model
semantics:

- users run the same model with different fitted, computed, or sensitivity-study site energies;
- a template is supposed to be a complete, self-contained numerical parameterization of one compiled model;
- keeping a model-level background forced templates to carry only `siteEnergyOverrides` layered over the model,
  made site-energy value edits change the model hash, and prevented two templates from owning different complete
  site-energy assignments without editing the model;
- the original customization template could not edit site energies at all, and the new override layer was a
  partial patch around the misplaced ownership.

## Decision

1. **Site energies are owned only by parameterization templates.** `ModelDefinition` has no `siteEnergies`
   section, no `SiteEnergySet`/`SiteEnergyEntry` model records, and `IEnergyQuery` exposes no site energies.
   The model keeps the site occupation sets and site stability that define which `(siteId, particleId)` slots
   are valid; the numeric energy per slot is parameterization data.
2. **Template representation.** `ParameterizationTemplate` gains a sparse `siteEnergies` array of flat
   `{siteId, particleId, energyEv}` entries (the former `siteEnergyOverrides` shape is replaced and renamed).
   Identity is `(siteId, particleId)` per reference site, not per P1 position. Missing entries are `0 eV`; an
   explicit `0 eV` is a real entry. There is no model background and therefore no "override" or "reset to model":
   clearing an entry returns the value to `0 eV`. Entries are sorted by `(siteId, particleId)` in canonical JSON.
3. **Apply and signatures.** `ParameterizationService.Apply` maps each template site-energy entry to every
   compiled P1 position owned by its reference site, producing the dense `[position][particle]` background
   (`void` and forbidden particles stay `0 eV`). The implicit default template (no template selected) applies
   all-zero site energies. Unknown or forbidden targets are `PRM008` warnings and are ignored; range errors are
   `PRM004`, duplicate keys are `PRM014`, and limits are `PRM013`. Changing template site energies changes the
   parameterization signature and the document hash, but not the compiled model signature or compiled model.
4. **Compiler, package, engine, and evaluation.** The compiler still does not compile site energies. The package
   writer writes the applied dense table to the existing `.msl` payload member `energy.defect_background`; the
   solver and evaluation/analysis code are unchanged. The `.msl` format and the six-field parameterization
   signature projection do not change.
5. **Diagnostics.** `ENM014`, `ENM015`, and `ENM016` are retired and reserved (never emitted), like `ENM002`.
   Site-energy validation uses the existing `PRM` family (`PRM004`, `PRM008`, `PRM013`, `PRM014`); no new
   diagnostic codes are introduced.
6. **UI.** The existing site-energy matrix, CSV/TSV, invalid-card, undo/redo, and usage affordances are retained,
   but they edit the selected parameterization template's `siteEnergies` instead of the model. The site-energy
   editor moves conceptually to the parameterization surface; the first implementation slice provides a minimal
   template picker and create-template host, and the full parameterization workspace remains spec-26.
7. **Pre-release clean break.** No `.mocprj` schema has been released. Because a pure project migration cannot
   invent the compiled `modelSignature` required by a new template when an old project has model site energies
   and no template, this change is a clean break of the unreleased `schemaVersion = 1` shape: the old
   `model.siteEnergies` and `siteEnergyOverrides` properties are rejected as unknown fields, and all checked-in
   fixtures, samples, and the embedded ceria starter asset
   (`Mocassin.Packages/Projects/Templates/Assets/ceria.mocprj`) are updated to carry the old values in
   templates. `schemaVersion` stays `1` under the existing pre-release convention; the normal version-bump and
   migration discipline begins with the first released format. This ADR records the pre-release exception to
   ADR 0009's generic version-bump rule for this non-additive correction.

## Consequences

**Positive**

- A template is a complete numerical parameterization, including site energies; templates can be swapped
  without editing the model, and multiple templates can hold different site-energy sets for the same model.
- Model, structure, and energy-geometry hashes are invariant to site-energy value edits; value-only studies no
  longer invalidate geometry caches. The compiler's cached structure, rules, encoding, and signing stages reuse
  across a template site-energy edit: this slice narrows the `encoding` stage cache key from
  `ProjectHasher.ComputeDocument` to the canonical model hash (`ProjectHasher.Compute`), so parameterization,
  job-template, build-template, view, and metadata edits no longer miss it. The compiler output and compiled
  model signature are unchanged.
- One validation family (`PRM`) owns parameterization values; the model validator no longer duplicates checks.
- No `.msl` payload, signature projection, solver, or evaluation change is required.

**Negative**

- Pre-release project files containing `model.siteEnergies` or template `siteEnergyOverrides` fail closed and
  must be recreated/edited; no migration ships.
- The site-energy editor must gain template selection/creation and move out of the model energy navigation.
- API breaks: `ModelDefinition.SiteEnergies`, `SiteEnergySet`, `SiteEnergyEntry`, `IEnergyQuery.SiteEnergies`,
  `IEnergyQuery.FindSiteEnergies`, `Project.SiteEnergies`, `Project.FindSiteEnergies`,
  `ProjectEditor.SetSiteEnergies`/`ReplaceSiteEnergies`/`ClearSiteEnergies` (and the site-energy-set branch of
  `RemoveCellSiteAndEnergyReferences`/`RebaseEnergyReferences`), `SiteEnergyOverride`,
  `ParameterizationTemplate.SiteEnergyOverrides`, `ParameterizationTemplateEditor.SetSiteEnergyOverride`/
  `RemoveSiteEnergyOverride`, `ParameterizationLimits.SiteOverridesPerTemplate` (renamed
  `SiteEnergiesPerTemplate`), `ParameterizationSummary.SiteEnergyOverrideCount` (renamed `SiteEnergyCount`),
  the `SiteEnergyOverride` editor/value-kind names, the model-editor `siteEnergySet`/`siteEnergyEntry` domains,
  and `ModelObjectRef.SiteEnergySet` are renamed or removed.
- Existing projects with zero templates now build with all-zero site energies unless a template is selected;
  fixtures, samples, and the embedded ceria starter that need nonzero site energies carry a template, while
  template-free samples such as `ceria-kmc`, `ceria-temperature-sweep`, `step-13-centered`, the Step 14 samples,
  and the other no-energy fixtures keep implicit-default coverage. `step-13-populated` is value-preserving and
  carries its parameterization template.

## Alternatives considered

- **Keep the model background and template overrides:** rejected; it preserves the defect, makes a template
  incomplete, and prevents independent complete site-energy parameter sets.
- **Keep both model and template values with a precedence rule:** rejected; two sources of truth and stale
  interactions recreate the same ambiguity the split exists to remove.
- **Bump to `schemaVersion = 2` with a migration:** rejected before the first release. A migration can merge
  model background into existing templates, but it cannot create a valid template when the project has nonzero
  model site energies and no template, because the compiled model signature is not available in a pure JSON
  migration. A clean break of the unreleased shape is smaller and fails closed without silently dropping values.
- **Retire the ENM site-energy codes and replace them with a new code family:** rejected; the existing `PRM`
  codes already cover range, duplicate key, target validity, and limits.
