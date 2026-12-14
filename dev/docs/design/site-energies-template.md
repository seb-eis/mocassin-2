# Design — Site energies in parameterization templates

- **Change:** `change/site-energies-template`
- **Date:** 2026-12-14
- **Status:** Frozen for design review (`design-review` extra)
- **ADR:** [ADR 0020](../adr/0020-site-energies-are-parameterization-values.md)
- **Affected normative pages:** [spec-01](../specifications/spec-01-domain-kernel-and-project-format.md),
  [spec-05](../specifications/spec-05-energy-model.md),
  [spec-07](../specifications/spec-07-validation-and-diagnostics.md),
  [spec-08](../specifications/spec-08-model-compilation-pipeline.md),
  [spec-09](../specifications/spec-09-parameterization-templates.md),
  [spec-12](../specifications/spec-12-build-orchestration-and-cli.md),
  [spec-24a](../specifications/spec-24a-model-editors-particles-and-structure.md),
  [spec-25](../specifications/spec-25-model-editors-energy-lattice-simulations.md),
  [spec-26](../specifications/spec-26-parameterization-job-templates-and-build-ui.md),
  [architecture](../specifications/architecture.md),
  [data-contracts](../specifications/data-contracts.md),
  [quality-strategy](../specifications/quality-strategy.md),
  [parity-matrix](../specifications/parity-matrix.md),
  [original-inventory](../specifications/original-inventory.md)

## 1. Problem and contract decision

The UI audit identified a domain defect: site energies (`IDefectEnergy`; per-site, per-particle energies in eV,
which also express fixed barriers on unstable sites) are interchangeable numerical parameterization values, not
model geometry or semantics. The original application stored them inside the model/stable environment and could
not edit them through a customization template. The current implementation kept them in
`model.siteEnergies` and added `parameterization.siteEnergyOverrides` on top.

That placement is wrong for the same reasons pair and cluster energies are not in the model:

- the same structural model is run with different fitted, computed, or sensitivity-study site energies;
- a parameterization template is supposed to be a complete numerical parameterization of one compiled model;
- an override layer over a model background gives two owners for one value, makes a template incomplete, and
  forces a model edit to start a new site-energy parameter set;
- editing a site-energy value in the model changes the model hash and the energy cache key even though the
  compiler never consumes site energies;
- two templates cannot hold different complete site-energy assignments without editing the model.

**Decision (ADR 0020):**

1. **The model loses site energies.** Remove `ModelDefinition.SiteEnergies`, `SiteEnergySet`,
   `SiteEnergyEntry`, `IEnergyQuery.SiteEnergies`, and `IEnergyQuery.FindSiteEnergies`, and `model.siteEnergies`
   from project JSON and the manifest. The model keeps what defines valid slots: reference sites, stability,
   particle sets, and occupation rules. No numeric site-energy data remains in the model.
2. **The parameterization template owns site energies.** Replace
   `ParameterizationTemplate.SiteEnergyOverrides : ImmutableArray<SiteEnergyOverride>` with
   `ParameterizationTemplate.SiteEnergies : ImmutableArray<SiteEnergyValue>`, where
   `SiteEnergyValue(CellSiteId SiteId, ParticleId ParticleId, EnergyEv Energy)`. JSON is
   `"siteEnergies": [{ "siteId": "…", "particleId": "…", "energyEv": 0.0 }]`. It is a flat sparse array of
   per-site/per-particle entries (the former override entry shape, renamed and re-owned); there is no per-site
   wrapper and no empty-set header.
3. **Sparse semantics.** A missing `(siteId, particleId)` entry is `0 eV`; an explicit `0 eV` is a real entry
   ("reviewed and left zero"). There is no model background, no "override", and no "reset to model": clearing an
   entry returns it to the sparse default `0 eV`. The implicit default build (no template selected) applies all
   zero site energies.
4. **Identity.** A site-energy entry is keyed by `(siteId, particleId)` per reference site, not per P1 position.
   It maps to every compiled P1 position owned by that reference site. A template's site energies are not
   checked against compiled dense indices; stable IDs are used until apply.
5. **Per-job scope.** Job templates do not carry site energies or any other parameterization values. A build
   selects one parameterization template; all jobs in that package share its applied dense site energies. To
   vary site energies across jobs, use separate parameterization/build artifacts. "Per-job/parameterization
   override" therefore becomes "the selected template is the only site-energy source".
6. **Compiled model, package, engine, evaluation.** The compiler does not compile site energies (unchanged).
   `ParameterizationService.Apply` resolves the selected template's entries onto the dense
   `[position][particle]` table; the package writer stores it in the existing
   `energy.defect_background` payload member (`Mocassin.Contracts.Packages.EnergyPayload`); the Rust energy
   engine, results/evaluation, and Python analysis read the package only and are unchanged. The `.msl` format
   version and the six-field `ParameterizationSignatureV1` projection do not change; `defect_background` is
   already the fifth signed field `siteEnergies`.
7. **Templates, apply, rebase, signature.**
   - `Apply`/`Validate`/`Describe` read site energies only from the template (never from the project model). The
     project/compiled-model pair precondition remains for the parameterization service API; it no longer supplies
     a site-energy background.
   - Site entries whose site/particle is unknown or forbidden are `PRM008` warnings and are ignored, matching
     the existing compiled-bound template behavior; they do not alter applied values or the signature.
   - `KeepMatching` rebase preserves exact `(siteId, particleId)` entries; removed entries drop, new slots
     default to `0 eV`. `NearestGeometry` stays pair-only; `Reset` clears site energies too. A geometry model
     change still fails first with `PRM001`.
   - Template site-energy edits are value-only: the parameterization signature and canonical document hash
     change; the compiled model signature does not. Project model hash (`ProjectHasher.Compute`) and energy
     hash (`ProjectHasher.ComputeEnergy`) no longer include site energies.
   - `ParameterizationTemplateEditor` gets `SetSiteEnergy`/`ClearSiteEnergy` (renamed from the override
     operations); `ClearValues` clears site entries. `ParameterizationValueKind.SiteEnergy` replaces
     `SiteEnergyOverride` (same numeric value 4); summary/diff/rebase use the new name.
   - **Public API breaks** (in addition to removing the model records): `Project.SiteEnergies` and
     `Project.FindSiteEnergies`; `ProjectEditor.SetSiteEnergies`, `ReplaceSiteEnergies`, and `ClearSiteEnergies`
     (and the site-energy-set part of `RemoveCellSiteAndEnergyReferences`/`RebaseEnergyReferences`, which keeps
     model filters/cluster centres only); `ParameterizationLimits.SiteOverridesPerTemplate` renamed to
     `SiteEnergiesPerTemplate`; `ParameterizationSummary.SiteEnergyOverrideCount` renamed to
     `SiteEnergyCount`; `ParameterizationTemplateEditor.SetSiteEnergyOverride`/`RemoveSiteEnergyOverride`;
     `SiteEnergyOverride` and `ParameterizationTemplate.SiteEnergyOverrides`; the model-editor
     `siteEnergySet`/`siteEnergyEntry` domains and `ModelObjectRef.SiteEnergySet`. Public API baselines are
     updated in slice 1.

## 2. Schema, format, migration, hashing

- **Project JSON model.** Delete `model.siteEnergies` from `ModelDefinitionJsonConverter`,
  `ProjectJson.CanonicalizeModel`, the manifest model fields, generated schema, and fixtures. An old
  `model.siteEnergies` property is rejected as an unknown model property (`PROJ002` malformed/invalid content),
  not silently ignored.
- **Project JSON template.** Rename `parameterizations[].siteEnergyOverrides` to `siteEnergies`; each item is
  `{siteId, particleId, energyEv}`. Missing loads empty; canonical write sorts by `(siteId, particleId)`,
  formats invariantly, normalizes `-0.0` to `0.0`, and preserves explicit `0.0`. An old `siteEnergyOverrides`
  property is rejected as an unknown template property.
- **Manifest / generated artifacts.** Replace the `siteEnergyOverrides` project-template field with
  `siteEnergies` (same item fields) and remove `model.siteEnergies`; regenerate
  `contracts/generated/schema/project-v1.schema.json`, descriptors, constants if affected, and fixtures. The
  manifest notes record the pre-release non-additive correction. `verify.sh contracts` must pass.
- **Signatures and hashing.** The compiled `ModelSignature` projection is unchanged. The parameterization
  signature projection is unchanged (`siteEnergies` dense array). `ProjectHasher.ComputeEnergy(ModelDefinition)`
  now hashes only stable environment, unstable environments, and clusters; `ProjectHasher.Compute(project)`
  hashes the model without site energies; `ProjectHasher.ComputeDocument(project)` changes when template site
  energies change because `parameterizations` is in the document. The compiler energy cache key therefore does
  not invalidate on a site-energy value edit. In the same slice, narrow `StageCacheKeys.Encoding` from
  `ProjectHasher.ComputeDocument` to `ProjectHasher.Compute` (canonical model content and runtime simulation
  settings, excluding parameterization/job/build templates, view settings, and metadata), matching spec-08's
  documented encoding inputs; the encoding output and compiled signature are unchanged. All cached stages
  (`structure`, `rules`, `encoding`, `signing`) therefore reuse across a template site-energy edit while the
  non-cached energy stages recompute the identical compiled pair/cluster tables.
- **Version and migration: clean break of unreleased v1.** No `.mocprj` schema has been released; the project
  format is pre-release `schemaVersion = 1`. A pure Core migration cannot create a valid replacement template
  when an old project has nonzero `model.siteEnergies` and no parameterization template, because creating a
  template requires the compiled `modelSignature` (not available to a pure JSON migration). We therefore make a
  clean break under the existing pre-release v1 convention: keep `schemaVersion = 1` (schema URI and artifact
  path `project-v1`), register no migration, reject old pre-release files that carry `model.siteEnergies` or
  `siteEnergyOverrides` with the unknown-field failure, and update every checked-in fixture and sample. Old
  pre-release files must be recreated/edited by their owner; no scientific values are silently dropped or moved.
  The normal version-bump/migration discipline starts with the first released format. `ProjectMigrations.All`
  stays empty. ADR 0020 records this exception to ADR 0009's generic version-bump rule.
- **Fixture/sample migration rule.** The checked-in projects split into two explicit classes:
  1. **Value-preserving projects (gain or update a template).** Every project with `model.siteEnergies` moves its
     values into a parameterization template whose recorded `modelSignature` is the real compiled model
     signature (for the validation-only `project-ceria-validation-bad.mocprj`, which is never compiled/applied,
     carry the matching ceria model signature and keep its unrelated invalid site `particleSetId` invalid),
     preserving the effective dense table and parameterization signature. Where a project already has a
     template, each existing template's effective site energies are materialized as old background merged with
     its old `siteEnergyOverrides` (override wins; explicit zeros from old background/overrides are carried as
     explicit entries), and `siteEnergyOverrides` is renamed to `siteEnergies`. The value-preserving set is:
     `samples/ceria/ceria.mocprj`, `samples/barium-zirconate/barium-zirconate.mocprj`,
     `samples/step-11-cluster-expansion/step-11-cluster-expansion.mocprj`,
     `samples/step-13-populated/step-13-populated.mocprj`,
     `samples/parameterizations/ceria-parameters.mocprj`,
     `samples/parameterizations/barium-zirconate-parameters.mocprj`, mirrored
     `tests/contracts/project-ceria.mocprj`, `project-barium-zirconate.mocprj`,
     `project-energy-populated.mocprj`, and `project-ceria-validation-bad.mocprj`, the embedded ceria starter
     asset `src/dotnet/Mocassin.Packages/Projects/Templates/Assets/ceria.mocprj` (kept byte-identical to the
     updated ceria sample, gaining the same parameterization template with its site energies and compiled
     model signature), plus the existing template fixtures whose `siteEnergyOverrides` are renamed/merged:
     `project-parameterizations-populated.mocprj`, `project-chiral-p1.mocprj`,
     `project-parameterization-warning.mocprj`, and `tests/contracts/packages/19a-cli/19a-cli-source.mocprj`.
  2. **Template-free all-zero projects (implicit-default coverage).** Projects with no `model.siteEnergies` and
     no parameterization template stay `parameterizations: []`: `samples/simulations/ceria-kmc.mocprj`,
     `samples/simulations/ceria-mmc.mocprj`, `samples/jobs/ceria-temperature-sweep.mocprj`,
     `samples/step-13-centered/step-13-centered.mocprj`, `samples/step-14-ceria-10x10x10/…`,
     `samples/step-14-multi-centre-cluster/…`, and the other no-energy fixtures. They keep all-zero site
     energies and their golden summaries/signatures unchanged. `samples/barium-zirconate` is no longer an
     implicit-default fixture; the implicit-default barium check uses a template-free test copy of that model
     (`project with { Parameterizations = [] }`).
  - **Golden and package rebuild evidence.** For value-preserving projects, existing parameterization and model
    golden signatures remain identical. The package fixture builders for the Step 11 cluster-expansion sample
    (`ClusterExpansionPackageFixtureBuilder`) and Step 13 populated sample (`PopulatedPackageFixtureBuilder`)
    change from `Apply(..., template: null)` to selecting the sample's single parameterization template; their
    checked-in `package-summary-v1.json` goldens and signatures remain identical, proven by
    `ClusterExpansionPackageFixtureTests.RebuildReproducesTheFixtureSummary` and
    `PopulatedPackageFixtureTests.RebuildReproducesTheFixtureSummary`. Template-free builders (`PackageFixtureBuilder`,
    `CenteredPackageFixtureBuilder`, `Step14CeriaFixtureBuilder`, `Step14MultiCentreFixtureBuilder`) keep
    `template: null`. The `ClusterExpansionPayloadTests`/`ModelPayloadEncodingTests` helpers select the single
    project template when one exists (or accept a template-free sample), so payload/golden assertions stay
    value-preserving.
  - **Embedded ceria starter.** `src/dotnet/Mocassin.Packages/Projects/Templates/Assets/ceria.mocprj` is the
    third byte-identical copy of `samples/ceria/ceria.mocprj`/`project-ceria.mocprj`; it gains the same ceria
    parameterization template (so `ProjectTemplateFactory.LoadAll` no longer fails the clean break and the
    starter keeps `-0.5 eV` and the explicit `0` entry). `CreateProject` continues to replace only project
    identity/seed/name/timestamps and copies the parameterization template content unchanged—including its
    `ParameterizationId`, `CreatedUtc`, `modelSignature`, and `siteEnergies`—because template IDs are
    project-scoped and the starter is an immutable asset. `ProjectTemplateTests` and
    `NewProjectCommandTests.CeriaStarterMatchesTheAuthoredModel` prove the starter loads, validates, keeps the
    model hash equal to the sample, and preserves the ceria template site energies; the asset is added to
    `ProjectSchemaTests.fixturePaths` (and `FixturesUseTemplateSiteEnergies`).
- **Data contracts.** Update §1 ordering/§1.3 signature note, §2.2 Energy (remove site energies; update hashes and
  energy sections), §2.3 Parameterization templates (field, sparse semantics, identities, canonical order,
  versioning/clean break, validation). The `.msl` payload contract, `energy.defect_background`, and signature
  projections are unchanged.

## 3. Compilation, apply, and evaluation

- **Compiler.** `ModelCompiler` and the compiled energy model are unchanged: pairs and clusters are geometry,
  site energies are not compiled. Removing site energies from `ProjectHasher.ComputeEnergy` makes the
  environments/pairs/clusters cache key invariant to site-energy value edits. The cached `structure`, `rules`,
  and `signing` keys are already independent of parameterization templates; narrowing `StageCacheKeys.Encoding`
  from `ComputeDocument` to `Compute` (canonical model hash) makes the `encoding` key independent too. All
  compiler output and the compiled model signature stay byte-identical across template site-energy edits; the
  pair/cluster stages are not currently cached and recompute the same tables.
- **Parameterization.** `ParameterizationEntryWalker` allocates the dense zero table and writes each template
  site-energy entry to `P * particleCount + particleIndex` for every position owned by the site (void index 0 and
  particles outside the site's allowed mask stay zero). There is no `ResolveAuthoredBackground` pass and no
  second overlay. The same `[position][particle]` table is quantized to 12 decimals, signed in
  `ParameterizationValues.SiteEnergies`, and returned by `Apply`.
- **Summary/diff/rebase/factory.** Summary site slots are derived from compiled site masks; explicit/non-default
  counts and energy min/max come from the template entries only. Empty templates have no site headers. Diff and
  rebase treat explicit `(siteId, particleId)` entries as exact-ID site values; `NearestGeometry` never copies
  them. The factory creates a template with no site entries (same effective values as an unparameterized build).
- **Per-job/override.** Job expansion and job configs consume the `ParameterizedModel`; no job/lattice override
  changes site energies. One selected template per package.
- **Package/evaluation.** `EnergyPayloadMapper` writes `values.SiteEnergies` to `energy.defect_background`
  unchanged; package version stays 1; verification, the Rust solver's context/energy engine, `.msr`/evaluation
  and Python analysis are unchanged. The package parameterization signature covers the applied dense site
  energies; changing template site energies changes `models.signature` but not `model_signature`.

## 4. Validation and diagnostics

- **Retire ENM site-energy codes.** `ENM014`, `ENM015`, and `ENM016` become reserved/retired like `ENM002`:
  keep the constants/descriptors with a reserved wording (or a documented retired status) but never emit them;
  remove `EnergyModelValidator.ValidateSiteEnergies`. The model no longer has site energies to validate.
- **Use the existing PRM family** (no new codes):
  - `PRM004` error: site-energy value non-finite or outside `-100..100 eV`, emitted by Core template
    validation on load/save/edit and repeated defensively by apply/validate.
  - `PRM008` warning: site-energy entry names an unknown site, unknown particle, or a particle the site cannot
    occupy; emitted by the compiled-bound analyzer, ignored, does not change applied values/signature. Update
    wording/help to remove "override/background".
  - `PRM014` error: duplicate `(siteId, particleId)` entry (structural), alongside the existing malformed
    stable-key/duplicate-key/empty-template-ID rules. Malformed UUIDs remain parse errors (`PROJ002`).
  - `PRM013` error: template site-entry count cap (`SiteEnergiesPerTemplate`, 1,000,000) and total explicit
    entry cap (2,000,000).
  - `PRM003` warning: required pair/group/kinetic-rule slots unset; site energies are **not** required slots
    (dense valid slot space is large and zero is the legitimate default; templates are sparse).
  - `PRM006` warning: explicit template with no explicit entries at all; an explicit site entry counts as an
    explicit value and suppresses `PRM006`. `PRM015` remains pair/group only (unchanged).
  - `ENM001`–`ENM013`, `ENM017`–`ENM021` (including the cross-domain `ENM018`) remain unchanged.
- **Paths and homes.** Structural template checks live in Core `ParameterizationTemplateValidator` with paths
  `ModelPath("parameterization", templateId, "siteEnergies/{siteId}/{particleId}/energyEv")`; compiled-bound
  checks live in `Mocassin.Packages.Parameterization`. `ProjectValidator.ValidateTemplate` and
  `ProjectValidator.Validate(project)` run structural checks; apply/validate run compiled-bound `PRM008`. No
  duplicate emission: `ENM014`–`ENM016` disappear from `EnergyModelValidator`; the edit-time UI invalid card
  computes its own local target/occupancy display using the project model and maps failures to the same PRM
  codes.

## 5. UI impact

The existing site-energy editor already has the right authoring mechanics: paged site×particle matrix,
row/column zero, TSV paste, full-snapshot CSV, invalid card/remove-all, undo/redo, read-only export, usage and
inspector. It must change its target and location:

- **Edits a template, not the model.** `SiteEnergyTable`, `SiteEnergyCsv`, `SiteEnergyMatrixViewModel`, and
  `EnergySiteEnergiesEditorViewModel` operate on a selected `ParameterizationTemplate.SiteEnergies` (converting
  to/from flat entries) and commit through template update operations in one coordinator edit/undo entry.
  `SiteEnergyTable.Value`/`IsValidCombination` take the project for site/occupation semantics and the selected
  template for values. CSV import replaces only the selected template's site-energy entries; zero/blank removes
  an entry; upstream/downstream pair/group/frequency values are untouched.
- **Template selection and creation.** The form gets a template picker over `project.Parameterizations`. When
  the project has no template, it shows a guided empty state and, when editable, a minimal "Create
  parameterization template" action that compiles the model (using the existing compile seam) and adds a
  factory-created template via `ProjectEditor.AddParameterizationTemplate`. A project with no template cannot
  edit site energies (there is no model fallback). Editing a stale-signature template is allowed (values are
  project data); the template remains stale until rebase/apply rejects with `PRM001`.
- **Navigation and site deletion.** Retire the model domains `siteEnergySet`/`siteEnergyEntry` and their
  model-scoped `ModelObjectRef`/explorer entries. The site-energy editor becomes a parameterization-owned form
  document. Spec-24a's site usage/deletion contract is updated to match: blocking dependents remain MMC/KMC
  transitions, occupation exchanges/dopings, and model energy references (environment filters and cluster
  centres); template site-energy entries are advisory/non-blocking usage entries and are not cascaded by
  `ProjectEditor.RemoveCellSiteAndEnergyReferences` (a model site deletion leaves them stale; `PRM001`/explicit
  template rebase handles them).
  Diagnostic/navigation paths for template site energies use the spec-09 path
  `parameterization/{templateId}/siteEnergies/{siteId}/{particleId}/energyEv`; Problems focus opens the editor
  for that template, selects the site and particle, and focuses the cell. Existing site/particle links remain.
- **Usage index.** Remove model `SiteEnergySet` usage; for each template's `SiteEnergies`, attribute a
  non-blocking `ParameterizationTemplate` usage entry (`Parameterization template (site energies)`) to the
  referenced `CellSite` (and keep its existing template usage on group sets). Removing a model site no longer
  cascades template site entries automatically: the model signature changes, `PRM001` flags the template, and
  explicit rebase drops removed entries; the usage index is advisory.
- **Read-only / invalid card / codes.** Read-only sessions still allow export and disable import/edit/remove-all
  and template creation. The invalid card lists duplicate `(siteId, particleId)` keys (`PRM014`), out-of-range
  values (`PRM004`), unknown site/particle or forbidden occupation (`PRM008`), and omits the retired duplicate-
  set/void-set rows. Remove-all rewrites the selected template's site energies to the valid subset in one undo
  entry.
- **Placement and slice boundary.** The full home is the spec-26 parameterization workspace/template editor.
  Because spec-26 UI is not implemented, the first slice includes the minimal template picker/create host and
  moves/renames the site-energy document out of the model Energy explorer into a parameterization surface so the
  25A3 capability remains available. The full template list/create/rename/duplicate/delete/rebase/diff/import UI,
  pair/group/frequency editors, and final workspace layout remain the spec-26 follow-on slice.

## 6. Acceptance and tests

Named tests below are the acceptance surface; existing tests that use the old model field are updated or
replaced rather than deleted. Tests run with the real project store, real compiler, real apply service, and
quantization/signature code; UI tests use the existing headless App host.

| Behaviour | Named test(s) / evidence |
| --- | --- |
| Template JSON round-trip, canonical order, explicit zero, missing arrays, unknown fields | `TemplateSiteEnergyPersistenceTests.TemplateSiteEnergiesRoundTripCanonicalAndPreserveExplicitZero`; `TemplateSiteEnergyPersistenceTests.MissingSiteEnergiesLoadsEmpty`; `TemplateSiteEnergyPersistenceTests.LegacySiteEnergyOverridesIsRejected`; `ProjectJsonTests.ModelSiteEnergiesIsRejectedAsUnknownProperty` |
| Schema/manifest | `ProjectSchemaTests.GeneratedSchemaRejectsModelSiteEnergiesAndAcceptsTemplateSiteEnergies`; `ProjectSchemaTests.FixturesUseTemplateSiteEnergies` (fixture list includes `src/dotnet/Mocassin.Packages/Projects/Templates/Assets/ceria.mocprj`); `verify.sh contracts` |
| Ceria starter asset | `ProjectTemplateTests.EmbeddedCeriaModelMatchesTheAuthoredSample`; `ProjectTemplateTests.CeriaTemplateIsAModelStarterWithoutAJobTemplate`; `ProjectTemplateTests.CreateProjectChangesIdentitySeedNameAndTimestampsButNotTheModel`; `ProjectTemplateTests.CreateProjectPreservesCeriaParameterizationTemplateSiteEnergiesAndIdentity` (template ID/CreatedUtc/modelSignature/site energies preserved, project metadata refreshed); `NewProjectCommandTests.CeriaStarterMatchesTheAuthoredModel` (also asserts the created project carries the template with `-0.5 eV`/explicit `0`); `ProjectTemplateFactory.LoadAll` succeeds for both starters |
| Structural validation | `TemplateSiteEnergyValidationTests.DuplicateSiteEnergyKeyIsPrm014`; `TemplateSiteEnergyValidationTests.OutOfRangeAndNonFiniteSiteEnergyIsPrm004`; `TemplateSiteEnergyValidationTests.SiteEntryLimitIsPrm013`; `EnergyDiagnosticCodeTests.RetiredSiteEnergyEnmCodesAreNotEmitted` |
| Model/energy/document hashes and cache | `EnergyHashTests.ComputeEnergyIsInvariantToTemplateSiteEnergies`; `ProjectHasherTests.TemplateSiteEnergyEditChangesDocumentHashOnly`; `CompilationCacheTests.TemplateSiteEnergyEditReusesStructureRulesEncodingAndSigningCaches` (asserts cached keys reuse and the compiled model/JSON is byte-identical); `CompilationCacheTests.EncodingKeyReusesOnParameterizationEditAndMissesOnModelOrRuntimeEdit` (proves the narrowed key retains invalidation on model/runtime changes) |
| Apply sparse default and owned positions | `ParameterizationSiteEnergyTests.TemplateSiteEnergiesAreCopiedToEveryOwnedPosition`; `ParameterizationSiteEnergyTests.MissingAndExplicitZeroAreDistinguishedInSummary`; `ParameterizationSiteEnergyTests.ImplicitDefaultBuildHasZeroSiteEnergies`; `ParameterizationSiteEnergyTests.VoidAndForbiddenParticlesStayZero` |
| Invalid/stale targets | `ParameterizationSiteEnergyTests.UnknownAndForbiddenTargetsArePrm008WarningsAndIgnored` |
| Completeness | `ParameterizationSiteEnergyTests.SiteEntriesCountAsExplicitForPrm006ButNotRequiredSlots` |
| Equivalence with today's model site energies | `ParameterizationSiteEnergyEquivalenceTests.CeriaTemplateSiteEnergiesReproduceTheLegacyDenseBackgroundAndSignature` (uses a hand-written literal dense table and the checked-in pre-change parameterization signature golden; the moved ceria entries produce the identical dense values and signature); `ParameterizationSiteEnergyEquivalenceTests.MovedBariumZirconateSiteEnergiesReproduceLegacyAppliedValues`; `ParameterizationSiteEnergyEquivalenceTests.TemplateOverridesMergedIntoEffectiveSiteEnergiesPreserveGoldenSignatures` (ceria-parameters and barium-zirconate-parameters); `ParameterizationGoldenFixtureTests.ParameterizationFixturesAreCurrent` (unchanged golden values/signatures) |
| Package fixture rebuilds after sample migration | `ClusterExpansionPackageFixtureBuilder` and `PopulatedPackageFixtureBuilder` select the single parameterization template; `ClusterExpansionPackageFixtureTests.RebuildReproducesTheFixtureSummary`; `PopulatedPackageFixtureTests.RebuildReproducesTheFixtureSummary`; `ClusterExpansionPackageFixtureTests.FixtureVerifiesAndMatchesTheCanonicalSummary`; `PopulatedPackageFixtureTests.FixtureVerifiesAndMatchesTheCanonicalSummary`; `ClusterExpansionPayloadTests.NonSingletonClusterEmitsTheCompleteEightToSixMap`; `ClusterExpansionPayloadTests.SingletonClusterEmitsNull`; template-free builders keep `template: null` and their `RebuildReproducesTheFixtureSummary` tests stay unchanged |
| Implicit-default coverage | `ParameterizationApplyTests.ImplicitDefaultAppliesZeroEnergiesOnTemplateFreeSamples` (ceria-kmc and a template-free barium-zirconate copy: all defaults/all-zero site energies); `ParameterizationValidationTests.ImplicitDefaultEmitsNeitherPrm003NorPrm006` uses a template-free sample/copy; `ParameterizationApplyTests`/`ParameterizationValidationTests` tests that need ceria/barium values select the single template |
| Signatures and package | `ParameterizationSiteEnergyTests.TemplateSiteEnergyEditChangesParameterizationNotModelSignature`; `ExplicitParameterizationPackageTests.SelectedTemplateSiteEnergiesReachPackageDefectBackground`; existing `ParameterizationSignatureV1Tests` and Rust reader projection tests unchanged |
| Diff/rebase/factory/summary | `ParameterizationDiffTests.SiteEnergyEntriesUseExactSiteParticleIdentity`; `ParameterizationRebaseTests.SiteEnergiesSurviveExactMatchAndDropRemovedSite`; `ParameterizationFactoryTests.CreatedTemplateHasNoSiteEntries`; `ParameterizationSummaryTests.SiteCountsComeFromTemplateOnly` |
| Clean-break evidence | `ProjectStoreTests.PreReleaseModelSiteEnergiesFailsClosedAsInvalidContent`; `ProjectMigrationsTests.NoMigrationIsRegisteredForThePreReleaseSiteEnergyMove`; updated fixtures/samples parse, validate, compile, and apply |
| UI slice 1 | `SiteEnergyEditorAcceptanceTests.TemplateSiteEnergiesCanBeAuthoredInTheMatrixAndUndone` (adapted from ceria); `SiteEnergyEditorTests.TemplatePickerSelectsTargetAndCreateTemplateAddsOneUndoEntry`; `SiteEnergyCsvTests.ImportReplacesOnlySelectedTemplateSiteEnergies`; `SiteEnergyReadOnlyTests.NoTemplateShowsEmptyStateAndDisablesEdits`; `SiteEnergyNavigationTests.ParameterizationSiteEnergyPathOpensTemplateEditorAndFocusesCell`; `SiteEnergyUsageIndexTests.TemplateSiteEnergyIsAttributedToTheReferencedSiteAndNonBlocking`; `CellSiteEditorTests` (spec-24a: blocking model energy references only, template site entries advisory and untouched by `RemoveCellSiteAndEnergyReferences`); existing matrix/bulk/undo/inspector/refresh/performance tests adapted |

Equivalence evidence is intentionally independent: the expected dense table and the parameterization signature
are literals/checked-in pre-change golden values, not recomputed by the new code. Every retired ENM code gets a
negative test proving it is not emitted; the diagnostics catalogue/docs-drift tests are updated in the same
implementation change.

## 7. Scope and slicing

**First implementation slice (what this design review approves):**

- Contract/format/ADR/spec/data-contract updates and the clean break described above.
- Core: remove model site energies and old types; add template `SiteEnergies`/`SiteEnergyValue`; canonicalizer,
  validator, editor operations, project JSON/source-gen context/hasher/manifest/schema/fixtures/samples.
- Packages: parameterization analyzer/apply/summary/diff/rebase/factory/editor, `PRM` diagnostics mapping,
  package payload path unchanged; equivalence and cache tests.
- Compilation/evaluation: `ComputeEnergy` removal of site energies; narrow `StageCacheKeys.Encoding` from
  `ComputeDocument` to `Compute` with cache-key and compiled-output tests; keep the compiler free of
  parameterization types; confirm no compiled-model signature or `.msl`/Rust/evaluation change.
- App slice 1: adapt the existing site-energy editor/matrix/CSV/TSV/undo/invalid card/read-only/usage/navigation
  to edit a selected template, with minimal template picker + create-template action under a parameterization
  surface; update the spec-24a usage index/site deletion contract and tests (model energy references remain
  blocking/cascaded; template entries are advisory and untouched); no full spec-26 workspace.
- Fixtures/tests: apply the explicit value-preserving vs template-free migration rule (including the embedded
  ceria starter asset and its schema/starter/CLI tests), update the Step 11/13 package fixture builders to select
  the template, and prove golden summaries/signatures and implicit-default coverage as listed in §6.
- Documentation: all affected normative specs/data-contracts (updated here at design freeze), published
  `docs/reference/project-format.md`, `docs/reference/energy.md`, `docs/reference/diagnostics.md`,
  `docs/user-guide/parameterization.md`, `docs/user-guide/energy.md`, UI docs, and
  `dev/docs/development/{architecture,compilation-pipeline,design-decisions,ui-architecture}.md` updated in the
  implementation change.

**Follow-on slice (separate change, spec-26):**

- Full parameterization workspace UI: template list/lifecycle, create/duplicate/rename/delete/rebase/diff/import/
  export, pair/group/frequency editors, completeness/quality panels, and consolidation of the site-energy editor
  into the final template workspace. No further contract/format change is expected.

**Explicit non-goals of slice 1:** no `.mocprj` or `.msl` version bump; no project migration tool; no solver,
evaluation, or Python changes; no per-job site-energy override; no standalone template file format; no change to
pair/group/chiral/rebase strategies; no spec-26 template workspace UI beyond the minimal host needed to keep
25A3 authoring functional.

## 8. Risks and reviewer focus

- **Clean-break acceptance:** old pre-release files with `model.siteEnergies`/`siteEnergyOverrides` fail closed.
  The reviewer should confirm the no-migration rationale (missing compiled `modelSignature` for a created
  template) and the `schemaVersion = 1` pre-release exception in ADR 0020.
- **Usage/delete contract coherence:** spec-24a now distinguishes blocking model energy references (environment
  filters and cluster centres) from advisory template site-energy usage; the implementation must keep
  `ModelUsageIndex` and `ProjectEditor.RemoveCellSiteAndEnergyReferences` aligned with that split.
- **Golden equivalence:** moving ceria/barium-zirconate values into templates must preserve dense background and
  parameterization signature; the equivalence test pins this independently.
- **UI host boundary:** slice 1 keeps the 25A3 site-energy surface functional by adding a minimal template picker
  and create-template action; full parameterization UI stays spec-26. The reviewer should confirm this boundary is
  acceptable rather than requiring spec-26 in this change.
- **Diagnostic migration:** retiring `ENM014`–`ENM016` and reusing `PRM004`/`PRM008`/`PRM014` changes the
  reported code for authored site-energy errors; catalogue/docs/UI code mappings must change in the same slice.
- **Fixture churn and package rebuilds:** every fixture/sample with the old section/template field follows the
  explicit two-class rule; ceria/barium/step-11/step-13 and the embedded ceria starter asset gain or update
  templates preserving values while template-free samples keep implicit-default coverage. The embedded starter
  must stay byte-identical to the ceria sample and pass `ProjectTemplateFactory.LoadAll`; `ProjectSchemaTests`
  fixture coverage must include the asset. The Step 11 and Step 13 package fixtures must switch to selecting
  their template so `RebuildReproducesTheFixtureSummary` and the checked-in summaries/signatures stay identical;
  tests relying on ceria's old implicit nonzero background select the template or use a template-free copy for
  implicit-default assertions.
- **Cache-key scope:** the slice includes the `StageCacheKeys.Encoding` narrowing (document hash to canonical
  model hash). The cache test must prove both reuse on template site-energy edits and a miss on model/runtime
  edits so the key change does not weaken invalidation.
