# 26A — Parameterization workspace

**Slug:** `26a-parameterization`. **Base:** `main` `a48462a450d1ad0b3ccfd6bc34c5c8f434a37892`. **Extras:** `design-review`. This
note is frozen before implementation, reviewed working-only, and deleted before the merge. It is not a review record.

This design is the first slice of spec 26: the **parameterization workspace** that owns template lifecycle, model-signature
compatibility, bulk/value editing for every template value family, completeness/quality reporting, explicit rebase, and
JSON/CSV exchange. It builds on the existing spec-09 library (`ParameterizationTemplate`, `ParameterizationTemplateEditor`,
`ParameterizationService`, `ParameterizationFactory`, `ParameterizationTemplateCreationService`), ADR 0020 template-owned
site energies, the spec-24A editor framework, and the Track D site-energy host. It introduces no separate template
envelope, no schema change, no compiler/model change, no solver/CLI change, no new package or grid dependency, and no
job-template or build UI.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md),
[`README.md`](../process/README.md), [`workflow.md`](../process/workflow.md), [`reviews.md`](../process/reviews.md),
[`gates.md`](../process/gates.md), [`discovery.md`](../process/discovery.md), [`codebase-design.md`](../process/codebase-design.md),
[`tdd.md`](../process/tdd.md), [`security.md`](../process/security.md),
[`spec 26`](../specifications/spec-26-parameterization-job-templates-and-build-ui.md),
[`spec 09`](../specifications/spec-09-parameterization-templates.md),
[`spec 05`](../specifications/spec-05-energy-model.md),
[`spec 08`](../specifications/spec-08-model-compilation-pipeline.md),
[`spec 25`](../specifications/spec-25-model-editors-energy-lattice-simulations.md),
[`spec 24A`](../specifications/spec-24a-model-editors-particles-and-structure.md),
[`data-contracts.md`](../specifications/data-contracts.md),
[`ADR 0020`](../adr/0020-site-energies-are-parameterization-values.md),
[`ui-architecture.md`](../development/ui-architecture.md),
[`ui-interaction-contract.md`](../development/ui-interaction-contract.md), and
[`ui-visual-contract.md`](../development/ui-visual-contract.md).

## 1. Change boundary, spec-26 slicing, and review shape

### Spec-26 slices

Spec 26 is delivered as three separate slices/merges:

- **26A — parameterization workspace (this change, `change/26a-parameterization`):** template lifecycle/list, compiled
  model signature compatibility, site-energy consolidation, stable/unstable pair, group, and transition-rule frequency
  editors, completeness/quality reporting, explicit rebase, JSON fragment exchange, and CSV exchange for energies and
  frequencies.
- **26B — job-template editor:** collections/configs, settings/overrides, optimizer/lattice/doping configuration, job
  expansion preview, create-from-simulation completion. Deferred.
- **26C — build template, build UI, deploy, and remote helpers:** build-template editor/selection, build panel,
  progress/cancel/log/result summary, build history, local deploy, optional remote deploy/HPC script helper, 99,999-job
  guard. Deferred.

Spec 27 (3D viewer), 28 (run monitoring/MMCFE), 31 (packaging/release), spec 19B/19C/19D, the solver and CLI, schema or
data-contract changes, and a separate template format are also deferred.

### Decision: 26A is one reviewable change with two ordered implementation commits

26A stays one reviewable change on `change/26a-parameterization`, implemented as two ordered, independently buildable
commits under one completion review:

- **26A1 — workspace, lifecycle, compatibility, site energies, completeness, rebase, and JSON exchange:**
  - the `parameterization.workspace` master-detail document over templates;
  - the consolidated template list/lifecycle (new from model, duplicate, rename, delete with build-template usage,
    compile-model action, signature status, selection/inspector/undo/read-only);
  - the compiled-model review host and build-template-safe model-only signature compatibility model;
  - the move of the site-energy matrix form into the workspace as the template's Site energies section, removing the
    Track D minimal picker/create host (no model background, no reset-to-model);
  - the completeness/quality panel with counts, fill-unset-with-defaults, export report, and show problems;
  - the explicit rebase dialog with diff, strategies, tolerance, per-item nearest confirmation, report, and confirmation;
  - JSON project-fragment export/import through the normal project validator;
  - navigation/usage/inspector/Problems paths, and the Packages workspace service/read model.
- **26A2 — pair, group, and frequency editors, their bulk/CSV controls, and full ceria acceptance:**
  - stable and unstable pair-energy editors (grouped pair sets, particle-permutation matrix, chiral indicator/linkage,
    filters, bulk row/column/block/all, CSV);
  - group-energy editors (cluster/center grouping, occupation states, symmetry-equivalent expansion counts, filters,
    bulk, CSV);
  - transition-rule frequency editor (grouped by transition, rule columns, filters, bulk 10^13/scale/copy transition set,
    distribution summary and histogram, CSV);
  - the ceria end-to-end acceptance across creation, editing, completeness, rebase, exchange, undo/redo, and the
    apply-seam acceptance.

It is **not** split into two merged changes. Every surface above is one template detail and shares one compiled-model
session, selection, undo path, usage/inspector, signature status, and quality panel. A merge after 26A1 would already
replace the existing site-energy document and consolidate the Track D host, then the follow-up would edit the same
detail view model, factory, host interface, and tests again; a merge after only lifecycle without value editing would
also leave a template workspace that cannot edit the values it exists to edit. Splitting is a clean cut only if the
owner/reviewer explicitly wants two reviews; the ordered commit boundary in this design is that cut (see §10).

### In scope and why it is reviewable

26A crosses five testable seams:

1. **Core editing seam:** existing typed `ProjectEditor.Add/Update/RemoveParameterizationTemplate`, one additive
   final-candidate batch `ProjectEditor.RemoveParameterizationTemplates` (one validation/one undo for multi-select
   Delete), and pure `ParameterizationTemplateEditor` operations.
2. **Packages compiled-model seam:** a new `ParameterizationWorkspaceService` that compiles once, projects compiled
   catalog/slot read models, validates, diffs, rebases, fills unset defaults, and produces the quality report without
   exposing `CompiledModel` to view models; one additive `ParameterizationRebaseOptions` selection property for per-item
   nearest confirmation.
3. **Packages exchange seam:** `ParameterizationTemplateExchange` formats/parses a valid `.mocprj` project fragment and
   validates through `ProjectJson` + the normal project validation/editor paths.
4. **App editor seam:** one workspace document/detail over the shared 24A framework, `ProjectEditCoordinator`, versioned
   `IProjectModelHasher`, dialog overlay, and storage/clipboard/dispatcher boundaries.
5. **Navigation/usage seam:** existing domain/explorer/command/navigation registrars, Problems channel, and
   `ModelUsageIndex` (build-template usage edge and navigable template usage).

All scientific/value semantics stay in Core/Packages services; the UI projects their data and never re-derives compiled
masks, occupations, rule states, effective values, signatures, or migration decisions.

### Planned paths

- Core/Compilation/model/schema/contracts: **no model/compiler/schema/contracts changes**. One additive Core editing
  operation `ProjectEditor.RemoveParameterizationTemplates(Project, ImmutableArray<ParameterizationId>)` that removes a
  selected batch by constructing the final candidate once and letting the existing `Apply`/`ProjectValidator` validate
  that one candidate (final-candidate whole-project validation, no bypass); update
  `src/dotnet/Mocassin.Core/Editing/ProjectEditor.Parameterization.cs`, `Mocassin.Core/PublicAPI.Unshipped.txt`, and
  Core tests. No change to `ParameterizationTemplate`, `ParameterizationTemplateEditor`, `ProjectValidator`,
  `ProjectEditor.Apply` semantics, compiler, `ProjectHasher`, `ParameterizationService.Apply`, `ProjectJson`,
  `ProjectSchema`, diagnostics, `contracts/**`, or any `.msl`/`.mcs` format.
- Packages:
  - new `src/dotnet/Mocassin.Packages/Parameterization/ParameterizationWorkspaceService.cs` and
    `ParameterizationWorkspaceModels.cs` (compiled handle, catalog/slot read models, summary/report/diff methods,
    fill-unset-defaults, validate, create-from-model, candidate-document size preflight against an injected effective
    `maxDocumentBytes`/`ProjectStoreOptions`);
  - new `src/dotnet/Mocassin.Packages/Parameterization/ParameterizationTemplateExchange.cs` (same injected effective
    document cap);
  - `ParameterizationDiff.cs` (`ParameterizationRebaseOptions.DescriptorMatchSelection` and
    `ParameterizationDescriptorMatchKey`), `ParameterizationRebaseBuilder.cs` (honor the selection and adjust report
    counts), `PublicAPI.Unshipped.txt`;
  - `src/dotnet/Mocassin.Packages/Projects/ProjectStore.cs` (save/autosave enforce the existing
    `ProjectStoreOptions.MaxDocumentBytes` cap; no new public API); `ProjectStoreOptions` remains the source of truth
    (`new ProjectStoreOptions().MaxDocumentBytes` is the default expression, no `ProjectStoreOptions.Default` member).
- App view models:
  - `src/dotnet/Mocassin.App.ViewModels/Editors/Parameterization/`:
    `ParameterizationWorkspaceEditorViewModel.cs` (partials for compile/session, lifecycle, navigation, refresh),
    `ParameterizationWorkspaceEditorViewModelFactory.cs`,
    `ParameterizationCompiledModelState.cs` (session + cached analysis), `IParameterizationWorkspaceSource.cs`,
    `ParameterizationWorkspaceSource.cs`, `ParameterizationTemplateDetailViewModel.cs`,
    `ParameterizationSectionSelector.cs`, `PairEnergyEditorViewModel.cs`, `GroupEnergyEditorViewModel.cs`,
    `TransitionFrequencyEditorViewModel.cs`, `ParameterizationValueTable.cs`, `ParameterizationValueCsv.cs`,
    `ParameterizationReportFormatter.cs`, `ParameterizationHistogramViewModel.cs`;
  - `Editors/Energy/SiteEnergies/`: keep `SiteEnergyMatrixViewModel*`, `SiteEnergyTable.cs`, `SiteEnergyCsv.cs`,
    `SiteEnergyInvalidEntryViewModel.cs`, `SiteEnergyImportPreviewViewModel.cs`; replace
    `EnergySiteEnergiesEditorViewModel` with the hosted `SiteEnergiesSectionViewModel` and remove its template
    picker/create-template/create-template-service code. Remove the standalone document class, view, and
    `EnergySiteEnergiesEditorViewModelFactory` from the workspace path;
  - `Editors/ModelEditorDomains.cs` (replace `SiteEnergiesEditor` with the workspace descriptor; keep domain
    `parameterization`), `Documents/DocumentKinds.cs` (`ParameterizationWorkspace` replacing
    `ParameterizationSiteEnergies`), `Editors/Navigation/ModelEditorDocumentViewModelFactory.cs` (remove the
    site-energy form special case), `Editors/ModelTable/ModelTableCell.cs` (optional tone + explicit absence flag),
    `Editors/ModelTable/ModelTableRow.cs` and `ModelTableViewModel.cs` (sort absence-last and hidden
    `SearchText`/template-id search), `Editors/ModelTable/ModelColumn.cs` (`AbsentSortsLast`),
    `Editors/Usage/ModelUsageKind.cs` (`BuildTemplate`), `Editors/Usage/ModelUsageEntry.cs` (optional usage
    property/section path and centralized `ToPath()`), `Editors/ModelObjectRef.cs` (template domain + build-template
    ref), `Editors/ModelUsageIndex.cs` (build-template usage, navigable template usage with section property, null
    guards), `Editors/ModelEditorViewModel.cs` (`OpenUsageCommand` uses `ModelUsageEntry.ToPath()`),
    `Editors/Sites/CellSiteDetailViewModel.cs` (`OpenDependentCommand` uses `ModelUsageEntry.ToPath()`),
    `Editors/Matrix/MatrixCellViewModel.cs` (`IsExplicit`);
  - `Dialogs/IDialogService.cs`, `Dialogs/Requests/RebaseDialogRequest.cs`, `Dialogs/RebaseDialogViewModel.cs`.
- App views:
  - new `src/dotnet/Mocassin.App.Views/Editors/Parameterization/ParameterizationTemplateDetailView.axaml(.cs)` and
    any small section views; remove the standalone `EnergySiteEnergiesEditorDocumentView`;
  - new `src/dotnet/Mocassin.App.Views/Dialogs/RebaseDialogView.axaml(.cs)`;
  - update `ModelTableSurface.axaml(.cs)` for the additive cell-tone badge presentation and row announcement carrying
    the hidden template-id search text, and `Editors/Matrix/MatrixControl.axaml(.cs)` for the explicit-entry marker
    and `", template-edited"` accessible name suffix.
- App composition: `src/dotnet/Mocassin.App/Composition/AppServiceRegistration.cs` (register the workspace service,
  source, and factory with the effective configured `ProjectStoreOptions`/`MaxDocumentBytes` shared with `ProjectStore`;
  dialog service gains the rebase dialog method; existing `IProjectModelHasher` reused).
- Tests: new files under `src/dotnet/Mocassin.App.Tests/Editors/Parameterization/`,
  `src/dotnet/Mocassin.Packages.Tests/Parameterization/`, and updated shared tests listed in §8.
- Docs updated in the implementation change: `AGENTS.md` (current state),
  `dev/docs/specifications/README.md` (26A implementation status/boundary),
  `dev/docs/specifications/spec-26-parameterization-job-templates-and-build-ui.md` (26A status),
  `dev/docs/specifications/spec-25-model-editors-energy-lattice-simulations.md` (site-energy editor now hosted in the
  workspace), `dev/docs/specifications/parity-matrix.md` (template editing/rebase UI status), `ui-architecture.md`,
  `ui-interaction-contract.md`, `ui-visual-contract.md`, `docs/user-guide/parameterization.md`,
  `docs/user-guide/energy.md`, `docs/user-guide/workspace.md`, `docs/reference/energy.md`,
  `docs/tutorials/ceria-model.md`, and the visual baselines/screenshot test names. The user-guide/reference/tutorial
  updates rewrite the stale "later release", "minimal picker/create template", and
  `Parameterizations → Site energies` wording to the workspace flow, not only links. No change to
  `data-contracts.md`, `docs/reference/project-format.md` shapes, `docs/reference/diagnostics.md`, or any ADR; the design
  note is deleted before merge.

## 2. Template list, lifecycle, and signature status

### Document, descriptor, explorer, and commands

- Domain stays `parameterization` (all diagnostics already use `ModelPath("parameterization", templateId, property)`).
- Document kind: `DocumentKinds.ParameterizationWorkspace = "parameterization.workspace"`; the old
  `parameterization.siteEnergies` document kind is removed.
- Descriptor `ModelEditorDomains.ParameterizationWorkspaceEditor`:
  - Domain `parameterization`, document kind `parameterization.workspace`, title **Parameterization templates**, object
    noun `parameterization template`, empty message
    `"No parameterization templates yet — compile the model and create a template, or open a parameterization sample."`;
  - icon key `parameterizations` (existing; no new vendored glyph); shape master-detail (default);
  - description `"Manage parameterization templates, their values, signature compatibility, and migration."`
- `ModelEditorDomains.AllParameterizations` still contains exactly one descriptor with domain `parameterization`, so the
  existing generic navigation provider, explorer provider, and command registrar claim it unchanged. The explorer root
  stays `Parameterizations` and now has one child, **Parameterization templates** (key `model.parameterization`); the
  command stays `model.open.parameterization`. The tab uses the `parameterizations` icon; `ui-visual-contract` updates the
  icon consumer row (the `siteEnergies` glyph stays vendored and is not used by a document tab).
- The command title changes from "Site energies" to "Parameterization templates"; tests that assert only the command id
  and domain continue to work; title assertions update.

### Template list

The selection card is the shared `ModelTableSurface` over templates, one tab stop, rows not tab stops, content-height
list with the shared **Add / Remove / Duplicate** action row one 4 px gap below the rows. Multi-select is enabled for
duplicate/delete/export (Ctrl/Shift), preserving the existing framework rules; clicking a row selects it and Enter or
double-click focuses the detail's first actionable field.

Columns, in order:

| Column | Content | Sort |
| --- | --- | --- |
| Name | `template.Name` | typed Text |
| Signature | `Current` / `Stale` / `Unknown` / `Incompatible` with tone badge and text | typed Text |
| Created | `template.CreatedUtc` formatted invariant UTC (`yyyy-MM-dd HH:mm:ss UTC`) | typed Number (ticks) |
| Modified (session) | session-local last accepted edit time for this template, else `—` | typed Number (ticks; absent sorts last) |
| Completeness | `set/required (pct)` when compiled and Current; `—` otherwise | typed Number (ratio; absent sorts last) |
| Usage | number of `BuildTemplate` entries whose `ParameterizationId` equals the template ID (from `ModelUsageIndex`) | typed Number |

- **Modified decision.** The v1 template shape has only `CreatedUtc`; there is no per-template modification timestamp and
  26A adds no schema field. The visible column header is **`Modified (session)`** with accessible header
  `"Modified in this session (not stored in the project)"`; the detail also labels it `"Modified (session, not
  persisted)"`. It shows the injected-clock UTC timestamp of the last accepted coordinator edit that changed this
  template **in the current session**, and `—` after a reload. It never displays the project `modifiedUtc` as a template
  timestamp. This keeps the column useful without inventing data or changing the schema; see §10.
- **Absent-last sorting and search.** The shared table comparer currently maps an absent numeric key to `0`. Additive
  `ModelColumn.AbsentSortsLast` plus `ModelTableCell.IsAbsent` make Modified/Completeness `—` rows sort after present
  values (in both ascending and descending order, implemented in `ModelTableViewModel`'s comparer), without changing any
  existing column. Additive `ModelTableRow.SearchText` lets template search match the template ID as well as the
  visible name/status cells (`ModelTableViewModel` search checks `SearchText` or any cell text); the row's accessible
  announcement includes the template ID.
- **Completeness column.** The denominator and numerator are the `ParameterizationSummary` counts for the current
  compiled model. While no successful compiled session exists, or the template is Stale/Incompatible, the cell is `—`
  and the row severity/status explains why; the detail banner and rebase entry give the actionable reason. A template
  with `RequiredSlotCount == 0` shows `0/0 (100%)` when Current. Values come from the workspace host; the table never
  computes required slots.
- **Usage column and blockers.** `ModelUsageIndex` gains `ModelUsageKind.BuildTemplate` and
  `ModelObjectRef.BuildTemplate(id)`, and attributes each `BuildTemplate` to `ModelObjectRef.ParameterizationTemplate`
  (`BuildTemplate` usage, blocking, non-navigable because the build-template editor is deferred to 26C); the index
  filters null templates/sets/entries and guards the new build-template loop so an Incompatible project with null nested
  elements still builds the workspace rows. The template delete pre-check blocks when any build template names the
  template, names the build template(s) in the blocked-delete message/banner, and leaves the coordinator untouched; Core
  `ProjectValidator` independently rejects the dangling `buildTemplate.parameterizationId` reference with the existing
  unknown-reference error so pre-check and Core agree.
- Search filters by template name/id/status (the ID via the hidden `SearchText` path above); the shared severity filter
  applies to row severity. Row severity is Error when the template has a structural `PRM`/`PROJ020` error or is
  Incompatible; Warning when Stale, when validation has a template warning, or when the name is a duplicate (`PRM010`);
  otherwise None. Status is always text, never colour-only.

### Signature status and compilation

The workspace owns one compiled-model session. Compilation is explicit and never runs on document open.

- **Compile action.** A `Compile model` button/status card is visible whenever there is no successful compiled session
  for the current model (never compiled, compile failed, or the model changed since compile). It runs validation +
  compilation through the workspace service off the UI thread with a per-operation cancellation token; a Cancellable
  `Cancel` button, busy text, and progress indicator are shown. No project mutation occurs. Failure shows the validation
  or compiler diagnostics in the banner and keeps signatures `Unknown`; success stores the opaque compiled handle,
  `ModelSignature`, and `ProjectModelHash`, and refreshes the template list/detail. Compile is allowed in read-only
  sessions.
- **Compile snapshot decision (build-template-safe).** The host compiles/validates a **model-only project snapshot**
  `project with { Parameterizations = [], JobTemplates = [], BuildTemplates = [] }`. Clearing `BuildTemplates` is
  required: validating a snapshot with `Parameterizations = []` but live build templates makes every
  `BuildTemplate.ParameterizationId` dangling and `ProjectValidator.ValidateTemplates` emits `PROJ010`, failing compile
  and creation in normal projects with build templates (including
  `tests/contracts/project-parameterization-warning.mocprj`). Clearing `JobTemplates`/`BuildTemplates` also prevents
  unrelated job-template or build-template diagnostics from blocking a model-signature check; their validation remains
  in the normal project validation/Problems channel. The snapshot still validates project metadata, model structures,
  symmetries, references, and model geometry with the existing `ProjectValidationService.Validate`; only template/job/
  build sections are withheld. Structural template checks are evaluated separately per template, and project-level
  template diagnostics come from normal `ProjectValidator.Validate(project)` (§5, §6).
  - **Exact invariance claim.** `ModelCompiler` reads the model structures/simulations, not parameterizations, job
    templates, or build templates; the compiled `CompiledModel`, `ModelSignature`/signing projection, stage products,
    and cache keys keyed by model/structure/energy/transition/active-selection hashes are invariant between the snapshot
    and the original project (all are derived from `project.Model` / simulation selections only). This is **not** a
    claim about the whole `CompilationReport`: `CompilationReport.InputHashes.Simulations` is
    `ProjectHasher.ComputeDocument(project)` and therefore differs because the snapshot's document omits the
    parameterizations/job/build arrays; timings/cache statistics also differ. The workspace consumes only the
    `ModelSignature`, compiler diagnostics, and opaque compiled handle from the snapshot, never `DocumentHash`/
    `InputHashes.Simulations`.
  - Tests compile the real `tests/contracts/project-parameterization-warning.mocprj` (which has a build template
    referencing a parameterization) through the workspace and direct `ModelCompiler`, asserting equal compiled
    signatures, successful creation/status classification, no `PROJ010`, and no template/job/build validation required
    for the signature check. A second case adds a structurally invalid template and asserts compile still succeeds and
    classifies `Incompatible`, while edit operations remain subject to Core whole-project validation (§2 recovery
    contract).
- **Status classification.** Apply in this precedence order: `Incompatible` → `Unknown` → `Stale`/`Current`.
  `Incompatible` is computed from the template itself and wins even when no compiled session exists.

| Status | Tone | Condition | Action |
| --- | --- | --- | --- |
| `Incompatible` | red (`ErrorForeground`/`ErrorBackground`) | template has a structural `PRM` error (`PRM004`/`PRM005`/`PRM013`/`PRM014`/null elements), an empty name/signature (`PROJ020`/project-level), or a malformed signature (not 64 lowercase hex) | Show diagnostics/Problems; workspace read-only for this template; editing, rebase, rename, duplicate, bulk/CSV and export JSON disabled; delete is the only recovery action when Core permits (§ recovery contract) |
| `Unknown` | neutral (`ForegroundMutedBrush`/`CardBackground`) | template is not Incompatible and no successful compiled session exists for the current model (not compiled, compile failed, or model changed) | `Compile model`; site energies/rename/import/export available only when the project has no Core structural errors; model-derived sections and fill/rebase disabled |
| `Stale` | amber (`WarningForeground`/`WarningBackground`) | compiled session success; template structurally and signature-valid; signatures differ | Show stale banner + added/removed/matched/geometry-changed counts; `Review rebase…`; value editors disabled for pair/group/frequency; site energies remain usable |
| `Current` | green (`SuccessForeground`/`SuccessBackground` border) | compiled session success; template structurally and signature-valid; signatures equal | Edit all sections; fill defaults; CSV |

- **Structural-error recovery contract (whole-project validation, final-candidate batch Delete).**
  `ProjectEditor.Apply` validates the **whole candidate project** with `ProjectValidator.Validate` and rejects any
  candidate with an error. 26A keeps that contract and adds no tolerant Core validator or bypass:
  - While the project contains **any** structural validation error (including an Incompatible template's `PRM`/`PROJ`
    error), every workspace mutation that keeps that error in the candidate — Add, Duplicate, Rename, Import, site-energy
    edits, bulk/CSV/fill defaults, and rebase — is rejected by Core. The workspace mirrors this: it shows the blocking
    project diagnostics (from the validation coordinator/`ProjectValidator`) in a banner and disables those actions with
    an explanation; tests assert the UI gates and Core rejection agree for every such action, including bulk/CSV/fill
    and rebase. This is stricter than checking only the selected row and matches Core's actual predicate.
  - **Delete is the only recovery action, and uses one final-candidate batch operation.** The workspace does **not**
    compose `RemoveParameterizationTemplate` steps with `BulkEditComposer` for Delete: each single-template step would
    validate a still-invalid intermediate candidate and reject, making two invalid templates (T1/T2) or a mixed
    valid/invalid batch impossible to delete. Instead add the typed Core operation
    `ProjectEditor.RemoveParameterizationTemplates(Project project, ImmutableArray<ParameterizationId> ids)`: one
    `Apply` mutation filters all selected ids from `Parameterizations` once, validates the final candidate once with
    the existing whole-project validator, records one `ProjectChange`/undo entry, and takes no bypass path. Deleting
    all offending templates together (T1/T2) succeeds atomically when the final candidate is error-free and none is
    build-referenced; a mixed batch is order-independent (one final candidate); any batch that leaves another
    structural error in the final candidate is rejected with that candidate's diagnostics and changes nothing. Core
    tests cover single/multi/mixed/remaining-error cases; the workspace UI/Core agreement tests cover the same
    behaviour.
  - **Build-template-referenced invalid template:** delete is blocked by the build-template usage pre-check (naming the
    build template(s)) and Core would reject the dangling `buildTemplate.parameterizationId`; 26A cannot repair,
    replace, or unlink it, and the workspace says so explicitly with a link to the Problems diagnostics. Build-template
    editing/removal and any template-repair workflow are deferred to 26C (or an external project-file correction); the
    workspace never silently drops or rewrites the build template. Do not promise Add/rename/import/site-energy recovery
    for this state.
  - **Malformed-signature-only Incompatible template** (non-empty but not 64 lowercase hex) passes Core's current
    `ProjectValidator` (which checks only non-whitespace). The workspace still treats it read-only (no rename/value/
    bulk/rebase/export/duplicate) as above; Delete is allowed when unreferenced; structurally valid sibling templates can
    be edited in that project because Core accepts the candidate, and the workspace gates by actual `ProjectEditor`
    validation, surfacing any Core rejection rather than claiming success.
  - **Export and Import with invalid state:** export refuses any Incompatible selected template (both structural errors
    and malformed signatures) with its diagnostics, so exported fragments always pass the normal validator; import is
    disabled read-only or while current project validation has structural errors (the candidate would still contain
    them) and refuses fragments that fail normal project/fragment validation.
- "Incompatible or newer format" is red at load/import: an unknown/newer schema is rejected by `ProjectJson`/the normal
  validator before a template can enter the workspace and is reported as a load/import error; inside a loaded project,
  red is the structural/malformed-signature case above. `PRM010` duplicate names are warnings (when no structural error
  blocks Core validation) and do not block Create, Duplicate, Rename, or Import.
- **Badge presentation.** `ModelTableCell` gains an optional additive `ModelCellTone` (`None`, `Neutral`, `Success`,
  `Warning`, `Error`) rendered by `ModelTableSurface` as a text badge using existing `Mocassin.*` roles; existing cells
  with `None` are unchanged. The detail header shows the same badge with text and the template/target signatures. No new
  colour tokens, no generic tooltips; the badge text is the accessible status.
- **Stale entry.** Selecting a Stale row shows the banner with the compiled target signature, the template signature, and
  the diff counts from the host `Diff` (computed against the compiled handle, off the UI thread if large). The banner's
  `Review rebase…` button opens the rebase dialog; the toolbar `Rebase…` action mirrors it. The badge cell itself
  remains a status cell; double-click/Enter selects the row and the banner action opens the dialog (no click-only
  colour affordance).
- **Model-change invalidation.** The workspace stores the `ProjectModelHash` of the compiled session and compares
  `IProjectModelHasher.Compute(project)` on `Edited`/`Undo`/`Redo`/`Replaced`. A template, site-energy, metadata,
  view, job-template, or build-template edit leaves the model hash unchanged and keeps the compiled session and statuses.
  A model-hash change immediately marks the compiled session stale/unknown, clears catalog caches, shows the
  "The model changed; compile the model to compare templates." banner, sets all statuses to Unknown, disables
  model-derived editors/rebase/fill, and leaves the selected template/name-site energy editor available (with current
  project sites/particles). `Saved` never invalidates. `Replaced` discards the compiled session and all caches.

### Lifecycle actions

- **Add = New from model** (shared action row, `Ctrl+N`). Runs the workspace service's create operation: validate/compile
  the model-only snapshot, then `ParameterizationFactory` creates a header-only template with a new UUIDv7, UTC
  timestamp, compiled signature, and a case-insensitively unique generated name (`Parameters`, `Parameters 2`, …). On
  success, preflight the candidate document size (§5/§6), commit `AddParameterizationTemplate` as one undo entry, select
  the new row, and open its detail. The **compile/classification** of the model is independent of template structural
  errors (snapshot validation); the **mutation** still passes Core's whole-project candidate validation: if the current
  project has any structural validation error (including an Incompatible template), Add is disabled and re-shown as
  blocked with the Core/validation diagnostics, and a forced Core attempt is rejected with those diagnostics and no undo
  entry. Add is also disabled while busy, read-only, compile/create in flight, or when the model snapshot validation
  fails. On compile/validation failure nothing is added and diagnostics are shown with `Open Problems` available.
- **Remove = Delete** (shared action row, `Delete` with confirmation; multi-select batch all-or-nothing). Pre-check through
  `ModelUsageIndex`; if any selected template is referenced by a build template, refuse the whole batch, name the
  build template(s), and change nothing. Otherwise one call to the typed Core
  `RemoveParameterizationTemplates(project, selectedIds)` builds the final candidate once, validates that final
  candidate once with `ProjectValidator` (whole-project, no bypass), and records one undo entry; selection moves to the
  next surviving template or empty state. Delete is the recovery action for Incompatible templates: deleting all
  offending templates together (T1/T2) or in a mixed valid/invalid batch succeeds when the final candidate has no
  structural errors and none is build-referenced; if any structural error remains or a build template references one,
  Core rejects the final candidate with its diagnostics and nothing changes. A structurally invalid template referenced
  by a build template is **not deletable or repairable in 26A**; the blocked message names the build template(s) and
  explains the 26C limitation instead of promising recovery. No cascade into build templates exists in 26A.
- **Duplicate** (shared action row, `Ctrl+D`; single or multi-select). Copies the template value with a new UUIDv7,
  UTC `CreatedUtc`, same `ModelSignature`, same set headers/entries/site energies/rule sets, and a unique generated name
  (`<name> copy`, `<name> copy 2`, …), preserving `IsChiral`/canonical ordering. One undo entry per batch; selects the
  first copy. Duplicate is enabled only when the project has no structural validation errors and the selected templates
  are not Incompatible (Current/Stale/Unknown structurally valid templates are allowed; it does not compile); value
  editors follow the copy's status. It preflights the candidate document size before committing.
- **Rename.** The detail's name field is a single-line input committing on `Enter`/focus loss as one undo entry through
  `ParameterizationTemplateEditor.Rename` + `UpdateParameterizationTemplate`. Empty/whitespace is rejected with `PROJ020`
  and the inline error; a duplicate name is allowed with the `PRM010` warning shown inline when Core accepts the
  candidate. A pending/uncommitted rename keeps its field; a foreign change to the same template's name shows the
  conflict message, Apply keeps the field value, and Revert reloads the committed value. Rename is disabled
  read-only/removed, for Incompatible templates, or while the project has structural validation errors; Core rejection is
  shown inline if forced.
- **Rebase…** (toolbar and stale banner): enabled only when a compiled session exists, the template is structurally and
  signature-valid, the project has no structural validation errors, and its status is Stale; opens the modal rebase
  dialog (§5). Read-only sessions disable the action.
- **Import JSON… / Export JSON…** (toolbar; export acts on the current multi-selection, one or more selected templates):
  open/save through `IStorageService` text pickers with `.mocprj`, use the fragment exchange in §5. Export is allowed
  read-only only for structurally/signature-valid (not Incompatible) templates and refuses Incompatible rows with their
  diagnostics; Import is disabled read-only, while the project has structural validation errors, or while the fragment/
  candidate is invalid. Empty selection disables Export with an inline message.
- **Compile model / Cancel.** As above.
- Every lifecycle action is one undo entry and one typed coordinator operation; a same-value no-op creates no undo entry
  through Core's document-hash check. The save point and dirty state remain owned by `ProjectDocument`.

### Empty, read-only, selection, inspector, undo

- **Empty project template list:** empty state text names the next action ("No parameterization templates yet — compile
  the model and create a template, or open a parameterization sample."); Add remains keyboard reachable (`Ctrl+N`) and
  the detail shows a concise empty card with `Compile model` if no compiled session exists. A project with no templates
  is legal (implicit default build applies all zero site energies and compiled rule defaults; 26A does not create a
  template automatically).
- **No sites / no particles:** site-energy section keeps the existing guided hints (`Open Sites`, `Open Particle sets`);
  pair/group/frequency sections show the model-derived empty/gated state.
- **Read-only:** Add/Remove/Duplicate/Rename/Delete/Rebase confirm/Import/Fill unset defaults/all value edits/all CSV
  imports disabled; Compile model, Export JSON/CSV/report, viewing, search/filter/sort, selection, navigation, and
  inspector remain available. The shared read-only banner is shown; forced coordinator calls return `ReadOnly` and leave
  undo/dirty untouched.
- **Selection/inspector:** selection is preserved by template id across edits/undo/redo and by the selected section
  name; a removed selected template selects the next row or clears the detail. Inspector shows the selected template's
  name/id, signature status plus both signatures, created/modified, build-template usage names/count, completeness
  summary counts, chiral-linkage status, and the selected section's context (selected site, pair set, group table/row,
  transition/rule) plus the domain validation summary. Empty selection shows list totals and workspace diagnostic
  summary.
- **Template detail conflict rule.** The workspace derives from the untyped `ModelEditorViewModel` rather than the
  generic helper so parameterization-only edits do not trigger the base's whole-form conflict banner on every cell
  commit. The detail owns the rename field's committed/dirty/conflict rules; immediate section editors refresh from the
  new snapshot and report only foreign removals/replacements. This is the same shared framework's extension point, not a
  second editor framework.

## 3. Site-energy integration and workspace hosting

### One workspace, one template picker/create host

The Track D minimal picker/create-template host is consolidated into the workspace and removed from the site-energy
surface:

- The standalone `parameterization.siteEnergies` document, its descriptor, its form view/document wrapper, its factory,
  and its top-level explorer node are removed. The workspace document is the only `parameterization` document.
- The workspace template list and Add action are the **only** template picker/create host. The site-energy section has
  no `Templates` list, `SelectedTemplate` picker, `Create template` button, or `ParameterizationTemplateCreationService`
  dependency. Selecting a template row supplies the active template to every section; template creation is Add = New
  from model in the workspace. The old form doc and factory are deleted rather than kept as aliases.
- `SiteEnergyMatrixViewModel`, `SiteEnergyTable`, `SiteEnergyCsv`, the invalid-entry card, and the shared
  `MatrixViewModel`/`MatrixControl` stay as the matrix implementation, now owned by `SiteEnergiesSectionViewModel`
  inside the template detail. Existing behavior is retained:
  - matrix rows are reference sites, columns are used particles (`UsedParticles`: valid set members excluding void),
    cells in eV, valid combinations only; 50-site paging; site-name search; stability filter; non-zero-only filter;
  - row→0 and column→0, rectangular selection, copy/paste TSV, clear-selection, full-snapshot CSV
    `siteId,siteName,<particle names>` import/export;
  - invalid-entries card (`PRM004`/`PRM008`/`PRM014`), editing/export gated while non-empty, explicit
    `Remove invalid entries` repair; explicit empty/GUID repair navigation; Problems cell focus and read-only
    reporting;
  - one undo entry per cell/row/column/paste/remove-all/import; cell commit avoids a page rebuild.
- **Clear-to-zero and no model background.** There is no model-site-energy background and no reset-to-model action.
  Committing or pasting `0`/blank clears the template entry to the sparse default `0 eV` (existing 25A3 behavior);
  clearing a row/column/selection removes those entries; explicit zero entries loaded from JSON are preserved until
  edited and are displayed as explicit entries. No code reads or writes model site energies (none exist, ADR 0020).
- **Template-edited and non-zero badges.** A cell carries two independent derived facts: explicit (the selected
  template stores a `(siteId, particleId)` entry, including an explicit `0 eV`) and non-zero (value differs from 0).
  `MatrixCellViewModel` gains additive `IsExplicit`; `MatrixControl.axaml(.cs)` renders a small text/glyph marker for
  explicit entries and appends `", template-edited"` to the cell's accessible name (including selected-state
  suffixes); non-zero stays bold/highlighted and unstable-site non-zero stays the amber barrier state. The site table
  adds an `Explicit` count column (sortable number) beside `Non-zero`; the legend names all states in words (no
  colour-only). Inspector counts explicit, non-zero, barrier, and invalid entries. `SiteEnergyAccessibilityTests`
  updates its exact `MatrixControl` cell accessible-name and rendered-name assertions for explicit cells (the
  existing 25A3 behavior assertions stay; the exact names gain the new marker).
- **Navigation.** The workspace `TryNavigate` owns the `parameterization` domain:
  - `Activate` opens/activates the workspace.
  - `SelectObject` with a template id selects that template; `Guid.Empty` activates; a stale template id returns
    `false` and the shell reports it.
  - `FocusProperty` accepts the spec-09 paths:
    - `parameterization/{templateId}/name` → overview name field;
    - `parameterization/{templateId}/modelSignature` → signature banner/rebase action;
    - `parameterization/{templateId}/siteEnergies/{siteId}/{particleId}/energyEv` → select template, Site energies
      section, select site/particle, focus the matrix cell (or report the read-only unavailable cell);
    - `parameterization/{templateId}/stablePairSets|unstablePairSets/{energyId}/entries/{centerParticleId}/{partnerParticleId}/energyEv`
      → select template, the matching pair section, pair set, and cell;
    - `parameterization/{templateId}/groupSets/{clusterEnergyId}/entries/{occupation...}/energyEv` → select template,
      Group energies section, cluster table, page/row and focus energy editor;
    - `parameterization/{templateId}/transitionRuleSets/{transitionKind}/{transitionId}/{ruleGeometryId}/frequencyHz`
      → select template, Transition frequencies section, transition filter/page, rule row and focus frequency editor.
  - A malformed property or unknown sub-path selects the template and returns to the overview without throwing; a
    missing template/row returns `false`. Properties are parsed by split/prefix on stable IDs, never delimiter-free
    guessing.
- **Usage.** Existing `ModelUsageIndex` attribution is kept: template `GroupSets` contribute advisory usage to their
  `ClusterId`; template `SiteEnergies` contribute advisory usage to their `CellSiteId`; both remain non-blocking (ADR
  0020, 24A). Those `ParameterizationTemplate` usage entries become navigable to the workspace (`IsNavigable: true`,
  `ModelObjectRef.ParameterizationTemplate` uses domain `parameterization` and object id = template id). To select the
  owning section, `ModelUsageEntry` gains an optional additive `string? Property` and a centralized
  `ModelPath ToPath() => Reference.ToPath(Property)`; the group-set template usage sets `"groupSets"` and the
  site-energy template usage sets `"siteEnergies"`. Both usage call sites —
  `ModelEditorViewModel.OpenUsageCommand` and `CellSiteDetailViewModel.OpenDependentCommand` (Sites detail
  `Dependents` list) — navigate through `entry.ToPath()` (existing entries with null property keep the old path). The
  workspace `TryNavigate` treats a section property (`siteEnergies`/`groupSets`) as select-template + select-section
  (and, when the diagnostic/usage path names a site or cluster, selects that row; the usage path can carry
  `siteEnergies/{siteId}`/`groupSets/{clusterEnergyId}` if the target is known). Tests cover opening template site
  usage from both the workspace's usage banner and the Sites detail. Also harden
  `ModelUsageIndex.AddEnergyUses` to skip null templates, null group sets, and null site-energy entries, and the new
  build-template loop to skip null templates/entries, so an Incompatible loaded project still builds rows/usage instead
  of throwing (`IncompatibleTemplateWithNullElementsDoesNotCrashUsageIndex`). Build-template usage remains blocking and
  non-navigable as in §2. Template deletion never cascades into model or build data.
- **Problems.** Structural template diagnostics remain in the shared Problems channel from the existing validation
  coordinator/project validator; `PRM`/`PROJ` paths use the workspace navigation above. Compiled-bound template
  diagnostics are produced only by the workspace service (§5) and shown in the template's Completeness and quality
  panel; 26A adds no parameterization validation stage to `ProjectValidationPipeline` (spec-09 forbids recompiling
  there). The workspace distinguishes the quality-panel `Show problems` action (structural + project-level +
  compiled-bound template diagnostics, with "Compile model needed for compiled-bound checks" wording when no session
  exists) from `Open Problems` (activates the shared channel for validation/model diagnostics). This boundary follows
  the review guidance and is stated in the UI labels.

## 4. Energy editors: 26A2, shared seams, and exact behavior

26A1 ships the workspace/lifecycle/site-energy/completeness/rebase/JSON exchange. The three remaining value families
are implemented in 26A2 in the same change, using the same detail/section and Packages catalog seams. Pair, group, and
frequency editors are **disabled** (with a clear gated message naming the required action) whenever the selected
template is not Current: Unknown requires `Compile model`; Stale requires `Review rebase…`; Incompatible requires
diagnostic review and is read-only (delete-only recovery where Core permits, §2). Site energies remain available for
Unknown/Stale templates using the current project sites/particles when the project has no structural Core errors;
Incompatible templates and any project-wide structural error leave the workspace mutation-gated/read-only as described
in §2's recovery contract. No claim of editing/import recovery while a structural error remains.

### Shared catalog/slot read model and scale

The workspace service projects compiled data so the UI never touches `CompiledModel`, `CompiledModelContract`, or
`ParameterizationEntryWalker` internals:

- `DescribePairSets(project, compilation, template)` returns one catalog entry per compiled pair table + template-set
  match: kind (stable/unstable), `EnergyId`, center/partner site IDs, distance bucket, `IsChiral`, chiral partner
  descriptor(s) from all compiled geometries sharing `EnergyId`, required slot count, explicit/non-zero counts, and
  has-unset. `GetPairSetSlots(...)` returns the center/partner particle IDs from compiled masks and the canonical
  required slots (unordered for chiral) with template value/explicit flags. A pair set has at most 4,096 cells (63×63
  non-void), so one set's slots are bounded.
- `DescribeGroupSets(...)` returns cluster/center definitions, occupation count, explicit/non-zero counts, and
  has-unset. `GetGroupSetSlots(..., clusterEnergyId, offset, count)` pages canonical occupations (offset/count with a
  cap) with resolved particle IDs in site order, equivalent-configuration count from
  `CompiledClusterOccupation.Expansions.Length`, template value/explicit flags, and total count. A table can have up to
  1,000,000 occupations; the UI pages at 50 rows and never materializes all slots.
- `DescribeRuleSets(...)` returns kinetic transition kind/id, rule count, explicit/non-default counts, has-unset.
  `GetRuleSetSlots(..., transitionKind, transitionId, offset, count)` pages compiled rules in compiled rule order with
  `RuleGeometryId`, representative `DirectionIndex`, `DirectionIndices.Length`, `DependentCount =
  max(0, DirectionIndices.Length - 1)` (the compilation-pipeline "dependent rules" definition), `IsInverse`, decoded
  S0/S1/S2 particles per node (void as ∅), compiled default frequency,
  effective frequency (template value or compiled default), explicit/non-default flags, and a Packages-computed
  semantic copy key for §"Copy transition set" (hash of nodes, per-node movement, representative direction
  movement/path, and inverse flag ignoring transition identity). The host also computes the distribution summary
  (min/median/max over kinetic parameterizable effective frequencies) and fixed histogram buckets.
- `Inspect` returns the quality report: `ParameterizationSummary`, merged diagnostics (template-structural from
  `ValidateTemplate`, project-level template diagnostics from `ProjectValidator.Validate(project)` filtered to
  `parameterization` paths including `PRM010`/`PROJ020`, compiled-bound from `ParameterizationService.Validate`, and
  the workspace's retained `PRM009` rebase-result diagnostic when applicable), explicit-zero counts (pair/group/site),
  chiral pair-table count and chiral-linkage conflict count (mirrored chiral entries with differing values counted with
  the same rule as `PRM014`, without parsing messages), and frequency histogram. Build-template reference diagnostics
  have `buildTemplate/{id}/parameterizationId` paths, so the `parameterization` path filter intentionally excludes them
  from template quality; they remain in the shared Problems channel and the blocked-delete banner. `Validate` does not
  emit `PRM009`; `ParameterizationRebaseBuilder.Rebuild` returns it in `ParameterizationRebaseResult.Diagnostics`, and
  the workspace retains the last rebase result/diagnostic per template until the template changes or the session is
  replaced.
- Catalog/listing calls are cheap metadata walks; slots are loaded on demand per selected set/table/page. Compile,
  summarize, inspect, diff/rebase, fill defaults, and validation run through the workspace source with cancellation;
  results are cached by the immutable `(project snapshot, compiled session, template reference)` and a late result is
  discarded if the snapshot/session changed (monotonic token). List summaries may compute in the background with
  coalescing; until ready the Completeness cell shows `…`, never a wrong count. No compile occurs on open or selection.

### Stable pair energies (two sections: Stable pair energies, Unstable pair energies)

- **Grouping/list.** A filterable list of compiled pair tables (one template set per `EnergyId`) sorted by center site
  name/id, partner site name/id, then distance bucket ascending; each row shows center site, partner site, distance in
  Å (bucket fm / 100 000; exact invariant display plus fm), chiral indicator (`Chiral`/`Achiral`), explicit/required
  slots, status (e.g. `Unset`, `Non-default`, `Invalid`). Filters: **site** (All or a site matching either center or
  partner), **distance** (All or one distinct compiled bucket), **value** (All / Unset / Non-zero). The list is the
  shared virtualized/paged table (`ModelTableSurface`/`ModelTableViewModel` with multi-select off; no new grid). The
  selected set drives the matrix card; selection is preserved by `EnergyId` across refresh/undo/redo.
- **Particle matrix.** The selected pair table is rendered by the shared editable `MatrixControl`/`MatrixViewModel`
  with an `IMatrixEditHandler`:
  - achiral/unstable–stable: rows are particles in `CenterMask` (excluding void), columns are particles in
    `PartnerMask` (excluding void), in compiled particle-index order; only ordered required cells are editable, others
    are disabled `—`;
  - chiral: rows and columns are the sorted union of admissible particles; a cell is a required slot when its unordered
    pair is required; the mirror cell of a shared pair shows the same value and is linked through the same `EnergyId`.
    Editing either orientation normalizes to the smaller particle-ID orientation and updates the single entry; the
    template cannot store independent A→B/B→A values. A caption/badge names the counterpart direction descriptor(s)
    from the host (e.g. `Chiral shared pair: centre A → partner B and centre B → partner A use one value`), and the
    row status shows `Chiral`/`Shared`. Loaded `PRM014` chiral conflicts are reported in the quality Problems list and
    prevent value edits until resolved/deleted/imported; the matrix never offers a direction value switch.
  - Cell display: required unset cells show `0` (implicit default); explicit entries carry the explicit marker and
    accessible `", template-edited"`; non-zero is highlighted; energy values are in eV, finite, within −100..100
    (`PRM004`). Cell commit on `Enter`/focus loss uses `ParameterizationTemplateEditor.SetPairEnergy` (or
    `ClearPairEnergy` for a cleared/blank cell) and commits one `UpdateParameterizationTemplate`; a same-value commit
    is no-op. Following spec-09 sparse semantics, a typed `0` in a pair cell is a real explicit `0 eV` entry while an
    empty cell or a Clear action removes the entry; this deliberately differs from the site-energy matrix's existing
    clear-on-zero behavior, which is retained unchanged (§3). Tests pin both behaviors.
- **Bulk.** All operations are one undo entry, all-or-nothing, over required cells of the selected set/visible
  selection:
  - `Set all to 0 eV` writes explicit `0 eV` entries for every required cell of the selected pair set (not
    non-required cells); `Clear entries` removes explicit entries for the selected cells;
  - `Row → 0` / `Column → 0` remove entries in the selected matrix row/column (sparse default), matching the shared
    matrix and site-energy vocabulary; `Clear selection` removes entries in the selected rectangle;
  - `Copy` copies the rectangular selection as headerless TSV via the shared `MatrixClipboard` (disabled cells blank);
    `Paste block` validates size/occupancy/energy/chiral normalization and applies the block atomically; a non-zero
    paste into a disabled cell or any invalid value rejects the whole block;
  - single-cell edits and bulk validation agree with Core `ParameterizationTemplateEditor` (chiral orientation,
    unknown/forbidden slots, range); app-local bulk tables canonicalize with an agreement test, then commit one
    `UpdateParameterizationTemplate`. Entry limits (`PairEntriesPerSet`, total explicit) are guarded and `PRM013` is
    shown inline.
- **CSV.** Explicit-column sparse snapshot of the selected template's pair entries (both kinds in one file), exact
  header:
  `kind,energyId,centerSiteId,partnerSiteId,distanceBucketFm,isChiral,centerParticleId,partnerParticleId,energyEv`.
  Export requires Current and writes one row per explicit entry (including explicit zeros) in canonical order, header
  always present; import validates the exact header/order, `kind` (`stable`/`unstable`) as part of the key, 64-hex
  IDs, GUIDs, descriptor agreement with the compiled catalog, admissible ordered/unordered particle pair, finite
  energy −100..100, duplicate key rejection (`PRM014`), preview summary, then replaces **all pair entries** of the
  template in one undo entry; other families/site energies are untouched. Errors report line, column, and `PRM` code;
  no partial application.

### Group energies

- **Grouping/list.** A filterable list of compiled cluster tables sorted by cluster name/id then center site
  name/id; columns cluster (name/id), center site, occupation count, explicit/non-zero counts, status. Filters: site
  (center site), value (All / Unset / Non-zero), and search by cluster/center text. Selecting a cluster table shows its
  occupation rows.
- **Occupation table.** Rows are the compiled canonical occupations in compiled table order (paged 50 rows, bounded
  slot-page fetch): columns `#`, `Center` particle, `Surrounding 1..N` particle slots in site order (void displayed as
  ∅), `Energy (eV)` (editable field/cell), `Equivalent configs` (the number of symmetry-equivalent raw occupations the
  canonical row represents, from compiled expansions), status (`Unset`, `Non-default`, `Explicit`, invalid). Symmetry-
  equivalent rows are shown together as the single canonical row with its equivalent count; no duplicate equivalent
  rows are rendered. The tuple is shown in site order with the center first and maps directly to
  `GroupEnergyEntry.OccupationParticleIds`. Loaded unknown/ignored group entries appear only through validation
  (`PRM002`) in Problems/quality; the canonical table does not invent rows.
- **Edit and bulk.** Editing a row's energy uses `ParameterizationTemplateEditor.SetGroupEnergy` /
  `ClearGroupEnergy` semantics (finite −100..100 eV, `PRM004`; typed `0` is explicit, empty/clear removes the entry)
  through one `UpdateParameterizationTemplate`; selection by occupation tuple survives refresh/undo/redo. Bulk actions
  apply one undo and all-or-nothing: `Set selected/filtered
  to 0 eV` writes explicit `0 eV` for the selected rows or all rows matching the current filter; `Clear selected
  entries` removes entries; `Paste value` adds a single validated value to selected rows; a typed occupancy/energy TSV
  paste is not invented (group CSV covers snapshots). Limits (`GroupEntriesPerSet`, total explicit) are guarded.
- **CSV.** Exact header:
  `clusterEnergyId,clusterId,centerSiteId,occupationParticleIds,energyEv`, where `occupationParticleIds` is the
  semicolon-separated site-order GUID list (center first). Export writes every explicit entry in canonical order;
  import validates exact header, stable IDs/GUIDs, descriptor agreement with the compiled cluster table, occupation
  length and allowed particles for each slot, energy range, duplicate occupation rejection, and replaces all group
  entries in one undo entry; other families/site energies untouched.

### Transition rule frequencies

- **Grouping/list and filters.** A filter bar offers a **Transition** combo (`All transitions` or one compiled kinetic
  transition) and a **Value** combo (`All` / `Unset` / `Non-default`), plus optional text search over transition name/rule
  id. The rule table is grouped/sorted by transition (project kinetic transition name id, then compiled collection
  order) and paginated/virtualized in 50-row pages per selected transition or across all transitions; columns:
  - `Transition` (visible in All transitions mode; name/id),
  - `Rule id` (64-hex stable id; truncated display with full value in accessible name and the permitted
    truncated/full-value tooltip),
  - `S0`, `S1`, `S2` (particle names per path node joined by ` / ` in node order; void as ∅),
  - `Direction` (representative direction index; integer sort),
  - `Frequency (Hz)` (editable; effective value or explicit value; editable field/cell),
  - `Flags` (derived text tokens: `inverse` when `IsInverse`, `merged` when `DependentCount > 0`; `—` when none),
  - `Dependent count` (`max(0, DirectionIndices.Length - 1)`, integer sort),
  - `Status` (`Unset`/`Explicit default`/`Non-default`/`Invalid`).
  Filter semantics: Unset means no explicit template entry for the rule; Non-default means explicit frequency differs
  from the compiled default; both filters show the matching rows in the selected transition scope. Metropolis rule
  collections are not parameterizable; they are reported only in the quality panel (`NonParameterizableRuleSetCount`,
  `PRM011` when a template contains one), never offered for editing.
- **Editing and validation.** The frequency field accepts an invariant number/expression parsed by the shared
  `NumericExpression` grammar (so `1e13`, `2.5e13` work) with unit label Hz; the result must be finite, `> 0`, and
  survive 12-decimal quantization (`PRM005`), otherwise the field shows inline error and does not commit. A valid value
  commits `ParameterizationTemplateEditor.SetRuleFrequency` → one `UpdateParameterizationTemplate` (one undo); clearing
  removes the entry to the compiled default. Out-of-plausible-band values are accepted with the `PRM016` warning shown
  in quality/Problems. Cell commit preserves page/filter/row selection.
- **Bulk actions** (one undo, all-or-nothing; all verify limits and `PRM005` before committing; scope is the current
  filter/selected transition or visible rule selection, stated in the action label/status):
  - `Fill 10^13 Hz` writes explicit `1e13 Hz` (`CompiledJumpRule.DefaultFrequencyHz`) for every required kinetic rule in
    the current scope;
  - `Scale by factor` accepts a finite positive expression factor and multiplies each rule's **effective** frequency in
    the current scope, writing the result as explicit entries; if any result is invalid/non-positive/non-quantizable,
    nothing is written and the offending rule is reported;
  - `Clear entries` removes explicit frequencies in the current scope;
  - `Copy transition set…` chooses a source kinetic transition and copies the source transition's **effective**
    frequencies to the target transition's rules paired by the host-computed semantic copy key (nodes, movement,
    direction movement/path, inverse flag); only pairs unique on both sides are copied as explicit target entries.
    Because effective source frequencies are copied, an unset source rule at the compiled default materializes an
    explicit `1e13 Hz` target entry, so target explicit/completeness counts change (stated in the action/report).
    Unmatched target rules keep their existing entries, unmatched source rules are skipped, and the result reports
    copied/unmatched counts; if there are no unique pairs the action refuses with an inline explanation and no undo
    entry. This is the review-confirmed semantic reading; it avoids ambiguous identity reuse and is testable with real
    compiled transitions.
- **Distribution.** The frequency section shows a distribution card for kinetic parameterizable effective frequencies:
  min, median, max from the host (same median convention as summary), and a text-and-bar histogram. Buckets are fixed
  and host-computed: `< 1e-3`, then `[10^-3, 10^-2)` through `[10^17, 10^18)` in one-decade intervals, and `>= 1e18`
  Hz; each bucket carries label, count, and an accessible text alternative (`"1e12–1e13: N rule(s)"`), rendered with
  existing theme tokens and no chart dependency/colour-only state. Summary's all-compiled-rule range is shown in the
  quality panel labelled "All compiled rules"; the frequency card labels its distribution "Kinetic parameterizable
  rules".
- **CSV.** Exact header `transitionKind,transitionId,ruleGeometryId,frequencyHz`. Export writes every explicit kinetic
  rule entry in canonical order; import validates exact header, `transitionKind = kinetic` (a Metropolis set is rejected
  with `PRM011` semantics as non-parameterizable), GUID/64-hex IDs, rule belongs to the transition collection,
  frequency finite/positive/quantizable (`PRM005`), duplicate rule rejection, and replaces all kinetic rule-frequency
  entries in one undo entry; other families/site energies untouched. Explicit `1e13` rows are preserved.

## 5. Completeness, quality report, rebase, and import/export

### Completeness and quality panel

The template detail shows a **Completeness and quality** view (selector entry; overview card shows a condensed summary):

- **Counts** (all from host `Inspect`/`ParameterizationSummary`; labels name the source):
  - sets/rules: stable pair tables, unstable pair tables, chiral pair tables, group tables, kinetic rule sets,
    non-parameterizable Metropolis rule sets;
  - required, set, unset, and non-default values with pair/group/rule breakdown; explicit zero energy count (pair,
    group, site) and explicit site-energy count;
  - effective energy min/max and frequency min/median/max;
  - chiral-linkage status: chiral pair-table count and conflict count (0 = shared `EnergyId` with no independent
    mirror; nonzero names `PRM014` conflicts and links to Problems);
  - signature status and both signatures; estimated applied value bytes; uniform-value share (`PRM015` threshold data).
- **Actions:**
  - `Fill unset with defaults`: enabled when editable, compiled session successful, signature Current, and the project
    has no structural validation errors. Pre-checks structural/compiled diagnostics; refuses with those diagnostics if
    any structural error or ignored-warning entry (`PRM002`/`PRM008`/`PRM011`/`PRM012`) exists or if the resulting
    explicit-entry count would exceed `ParameterizationLimits.TotalExplicitValueEntriesPerTemplate` (and per-set/name
    limits), materializing nothing on refusal. Before returning, the host computes the exact serialized candidate
    project size (same `ProjectJson.SerializeToUtf8Bytes(candidate, indented: true)` bytes as save) and refuses with
    `PRM013` (no undo entry) if it exceeds the injected effective document cap (the configured `ProjectStoreOptions`
    cap, default `new ProjectStoreOptions().MaxDocumentBytes` = 64 MiB); it never relies on the load-time cap.
    Otherwise the host rebuilds the template's compiled headers (preserving id/name/created/
    modelSignature and existing valid entries), fills every unset required pair/group slot with explicit `0 eV`, every
    unset kinetic rule with the compiled default frequency (`1e13 Hz`), leaves site energies sparse/untouched (not
    required slots), and returns the candidate; the workspace commits one `UpdateParameterizationTemplate` (one undo
    entry). It suppresses `PRM003`/`PRM006` and does not trigger `PRM015` because defaults are not non-default values.
  - `Export report`: formats a deterministic invariant UTF-8 Markdown report via `ParameterizationReportFormatter`
    (template name/id/created, signature status + template/compiled signatures, completeness counts, chiral-linkage
    status, frequency distribution, merged diagnostics with code/severity/message/path, build-template usage, and
    last/current diff summary if any) and saves through `IStorageService.PickSaveTextAsync("Export parameterization
    report", "<safe-template-name>-report.md", "md")`; writes only the chosen file, never mutates the project; allowed
    read-only; write errors show inline status.
  - `Show problems`: reveals/focuses the quality Problems list containing merged diagnostics for the selected template:
    (1) template-structural diagnostics from `ProjectValidator.ValidateTemplate(template)` (`PRM004`/`PRM005`/`PRM013`/
    `PRM014`/null elements — it does **not** emit `PRM010`/`PROJ020`); (2) project-level diagnostics from
    `ProjectValidator.Validate(project)`/the session's validation coordinator **whose paths are under
    `parameterization`** (`PRM010` duplicate names, `PROJ020` empty name/signature, duplicate IDs, template cap, etc.);
    (3) compiled-bound diagnostics from host `ParameterizationService.Validate` (`PRM001`–`PRM008`, `PRM011`, `PRM012`,
    `PRM015`, `PRM016`; it does not emit `PRM009`); and (4) the workspace's retained `PRM009` diagnostic from the last
    `ParameterizationRebaseBuilder`/rebase result when applicable. Never invented codes. `Inspect` merges these sources
    (deduplicated stable order). Diagnostics whose paths are `buildTemplate/{id}/parameterizationId` are **not** merged
    into template quality; they remain in the shared Problems channel and the blocked-delete banner. Each row shows
    code, severity, message, and path; activating a row navigates to the owning field/section/cell through the
    workspace's `TryNavigate`; no navigation for a diagnostic without a resolvable path is a harmless notice.
    Structural/model diagnostics also remain in the shared Problems channel (`Open Problems` activates it). When no
    compiled session exists the panel explicitly states "Compile model needed for compiled-bound checks" while still
    showing structural and project-level diagnostics.

### Rebase dialog

- **Entry and modal.** Toolbar `Rebase…` and the stale banner's `Review rebase…` call
  `IDialogService.ShowRebaseAsync(request)`. `RebaseDialogViewModel : DialogViewModel` is rendered by
  `Mocassin.App.Views.Dialogs.RebaseDialogView` through `ViewLocator`; the request carries the template name, original
  and target signatures, the host diff, a pure preview function `Func<ParameterizationRebaseOptions,
  ParameterizationRebaseResult>`, and `CanConfirm`. The dialog never holds the session or mutates the project.
- **Content.** Title `Rebase parameterization template`; accessible name from the title; template name and both
  signatures; strategy choices `Keep matching` (default), `Nearest geometry`, `Reset`; tolerance field in fm default
  `100` (enabled only for Nearest geometry, invariant integer ≥ 0, invalid value inline); diff sections with counts and
  rows: **Unchanged** (`Matched`), **Added** (compiled slots with no template entry; values default), **Removed**
  (template entries with no compiled slot; values dropped), **Geometry changed** (`GeometryChanges` with reason),
  plus **Nearest geometry matches** when the source template has unique pair descriptors within tolerance; each match
  shows source key/descriptor/value/distance, target key/descriptor/distance, and a checkbox defaulting checked.
  **Migration report** summary shows copied, defaulted, dropped, ambiguous, descriptor matches, and the `PRM009`
  message; every copied/dropped/changed value is represented in the lists.
- **Strategies and per-item confirmation.** Keep matching copies exact stable-identity matches only; Nearest geometry
  additionally proposes unique pair descriptor matches within `NearestDistanceToleranceFm` (same unordered center/partner
  sites and chiral flag, same kind/particle pair, achiral only; groups/rules/site energies exact-only; changed chiral
  links never match); Reset returns headers and no values. Unchecked nearest candidates are not copied: they become
  dropped/defaulted and the report updates. Ambiguous candidates copy nothing and are reported.
  Changing strategy/tolerance/checkbox selection calls the preview function (off the UI thread if needed, with
  cancellation/status) and updates the report; nothing is written until confirm.
- **API addition.** `ParameterizationRebaseOptions` gains nullable
  `ImmutableHashSet<ParameterizationDescriptorMatchKey>? DescriptorMatchSelection { get; init; }` and the record
  `ParameterizationDescriptorMatchKey(ParameterizationValueKey RemovedKey, ParameterizationValueKey AddedKey)`.
  `null` preserves today's "all unique matches" behavior; a set restricts nearest copies to those keys; unknown keys
  are ignored (they simply match nothing); an empty set copies no nearest matches. `ParameterizationRebaseBuilder`
  applies only selected copies, keeps `DescriptorMatchDetails` to applied nearest copies, and reports unselected
  candidates as dropped/defaulted; `AmbiguousMatches` stays the number of ambiguous nearest candidates. Existing library
  tests remain valid; new tests cover subsets/empty/child selection.
- **Confirm, snapshot guard, focus.** Buttons `Cancel` and `Apply rebase`; initial focus is Cancel
  (`DialogFocus.InitialFocus`), `Escape` cancels, `Apply` is the one default button so focused Cancel still handles its
  own Enter and a focused checkbox/form maps Enter per the interaction contract; no generic tooltips; focus is captured
  and restored by the dialog host. `Apply rebase` is disabled in read-only or while previewing; applying returns the
  selected options and rebased template to the workspace. Before committing, the workspace verifies the captured project
  snapshot, compiled model signature, and template value are still current and the template exists; if the project or
  model changed while the dialog was open, it refuses to apply, closes/selections safely, and asks the user to reopen
  rebase (never silently rebases). On success, `UpdateParameterizationTemplate` commits the new template with the same
  id/name/created, new compiled signature/headers, and the rebased values in one undo entry; the template becomes
  Current, selection/section stay, and `PRM009` is surfaced in the quality/detail status. Cancel or closing changes
  nothing and adds no undo entry.

### JSON project-fragment exchange

- **Format.** JSON template exchange uses the existing project envelope, never a custom file format, template envelope,
  or version. Export builds a **valid `.mocprj` project fragment** using the embedded blank starter envelope (current
  `schemaVersion`, blank `ModelDefinition`, empty `jobTemplates`/`buildTemplates`, default `viewSettings`, valid fixed
  fragment metadata with a non-empty id/master seed/name/timestamps that pass `ProjectValidator`, and
  `parameterizations` containing exactly the selected templates, canonicalized by `ProjectJson`'s normal write rules).
  Every selected template keeps its id, name, `modelSignature`, `createdUtc`, and exact values; no other project
  templates/model content are included. Export requires every selected template to be structurally valid and not
  `Incompatible` (64-hex signature) and runs `ProjectValidationService.Validate(fragment)`; any error refuses export
  with diagnostics so a structurally invalid or malformed-signature template is never written as a "valid" fragment.
  Export writes UTF-8 no-BOM indented JSON via `ProjectJson.Serialize` to the chosen `.mocprj` path through
  `IStorageService`.
- **Import.** Reads the chosen text, refuses a fragment larger than `MaxDocumentBytes`, parses through
  `ProjectJson.Deserialize` (rejects malformed JSON, wrong/newer `schemaVersion`, unknown properties including old
  `model.siteEnergies`/`siteEnergyOverrides`), validates the fragment project through the normal project validation
  (`ProjectValidationService.Validate`), and takes only its `parameterizations` array; an empty array is refused.
  Non-parameterization sections in a picked `.mocprj` are ignored after fragment validation, so a picked full project
  with an unrelated validation error in a non-parameterization section is refused as a whole (conservative) and a
  fragment with an invalid template is refused by the same validator. Import is gated on the current project having no
  structural validation errors; each imported template is then added through the normal `ProjectEditor` validation
  path by composing `AddParameterizationTemplate` steps with `BulkEditComposer` (one coordinator apply, one undo entry,
  all-or-nothing) after the candidate document-size preflight. The combined candidate's normal `ProjectValidator`
  rejects duplicate template IDs (including collisions with the current project), structural `PRM004`/`PRM005`/
  `PRM013`/`PRM014` errors, and the template cap; `PRM010` duplicate names are allowed with the warning shown;
  signatures are preserved (a template from another model is imported and classified Stale/Current after compile,
  never silently rebased). On success, selects the first imported template; on failure, nothing is added and
  diagnostics are shown inline; read-only import is disabled.
- **Round trip.** Export selected → import into the same/another project preserves ids, names, created times,
  signatures, headers, explicit zeros, chiral orientation/canonical order, and values; re-export produces canonical
  equal JSON for the same selection. Tests pin field order/keys, schema version, and absence of any extra template
  envelope.

### CSV exchange summary

- Site-energy CSV remains the existing full-snapshot `siteId,siteName,<particle names>` form (§3), independent of the
  compiled session.
- Pair, group, and frequency CSV use the explicit headers in §4, require a Current template/compiled session, are
  sparse full snapshots of one value family (explicit entries including explicit zeros), validate every row with preview
  and line/column/`PRM` errors, and replace only that family in one undo entry. They use the shared quote/invariant
  parser; no positional column guessing; unknown/missing/duplicate columns, duplicate keys, unknown identities, bad
  particles/slots, non-finite/out-of-range values, and non-quantizable frequencies are rejected all-or-nothing. Every
  candidate that grows the document (including site-energy paste/CSV, bulk value edits, pair/group/frequency CSV,
  fill-defaults, duplicate, and JSON import) passes the exact candidate-size preflight below before commit.

### Candidate document-size preflight and save-side cap

- **Effective limit source.** `ProjectStoreOptions` has no `Default` member; the real default is the instance
  initializer `new ProjectStoreOptions().MaxDocumentBytes` (64 MiB). `ParameterizationWorkspaceService` and
  `ParameterizationTemplateExchange` accept an injected effective limit (`ProjectStoreOptions` or
  `long maxDocumentBytes`, defaulting to `new ProjectStoreOptions().MaxDocumentBytes`). `AppServiceRegistration`
  registers one `ProjectStoreOptions` instance (the `ValidateOnLoad = false` options used to create `ProjectStore`)
  and injects the same effective cap into the workspace service/exchange, so workspace preflight, exchange preflight,
  and the configured `ProjectStore` save/autosave check agree; tests construct the service/exchange with a small cap
  (e.g. `new ProjectStoreOptions { MaxDocumentBytes = 1024 }`) without generating huge documents.
- **Workspace preflight.** `ParameterizationWorkspaceService.ValidateDocumentSize(Project candidate)` serializes the
  candidate with the save formatter (`ProjectJson.SerializeToUtf8Bytes(candidate, indented: true)`), compares its
  exact byte length against the injected effective cap, and returns a `PRM013` error diagnostic (path
  `parameterization/{templateId}` or `parameterization/{Guid.Empty}` for multi-template candidates) when over. Every
  template mutation that can grow the document is checked before commit and refuses with the inline `PRM013`/quality
  message and **no undo entry** when over: New from model, Duplicate, Fill unset with defaults,
  site-energy/pair/group/frequency bulk, paste and CSV apply, JSON import, rebase confirm, single-cell/value edits, and
  Rename (bounded by the 200-character name limit); Delete shrinks and skips it. The canonical save bytes are the
  bound, not an estimate and not the load-time cap; `MaxAppliedValueBytes` remains a separate apply-time limit.
- **Preflight cost and threading.** Exact full-project serialization is not run synchronously on every single-cell
  edit:
  - Bulk/growth commands (New from model, Duplicate, Fill defaults, bulk/paste/CSV apply, JSON import, rebase confirm)
    can await, so their exact candidate serialization and `ValidateDocumentSize` run off the UI thread with
    cancellation/status before the coordinator commit.
  - Cell edits and Rename use a cached serialized byte length for the current immutable `Project` snapshot (computed
    off-thread/cancellable after load/commit and refreshed after accepted commits) plus a conservative upper-bound
    serialized delta for the candidate entry/name (bounded JSON field/GUID/invariant-number overhead and the
    200-character name cap). When `cachedBytes + upperBound <= maxDocumentBytes`, the mutation proceeds without a
    full serialization. When the bound could cross the cap or the cached length is not yet available, the workspace
    runs the exact `ValidateDocumentSize` preflight (off-thread where the command can await; for the rare immediate
    matrix cell commit it shows busy and runs the exact check before committing, refusing with `PRM013` and no undo
    if over). No path accepts a candidate without either the safe bound or an exact check. Tests cover cached-bound
    fast path, near-cap exact fallback, off-thread bulk cancellation, and a configured small cap.
- **Save and autosave enforcement (Packages fix).** `ProjectStore.SaveAsync` and `WriteAutosaveAsync` also enforce
  their configured `ProjectStoreOptions.MaxDocumentBytes` on the bytes they are about to write: if the serialized
  bytes exceed the cap, return a failed result with `ProjectDiagnosticCodes.InvalidDocument` ("Project document
  exceeds the configured … byte limit and was not saved.") and leave the existing file/sidecar untouched, instead of
  writing an unopenable file. This closes the pre-existing load-only cap gap for every save path, not just the
  workspace, and adds no public API. Tests cover save and autosave over-cap refusal and a near-cap workspace action
  with no undo entry.

## 6. Model operations, undo, validation, signatures, and Packages additions

### Operations and undo

| Operation | Service/operation | Undo entries |
| --- | --- | --- |
| New from model | host validate/compile model-only snapshot + `ParameterizationFactory`; size preflight; `AddParameterizationTemplate` | 1 (0 on failure/no-op/over-cap) |
| Duplicate | copy with new id/name/created; size preflight; composed `AddParameterizationTemplate` steps | 1 per batch |
| Rename | `ParameterizationTemplateEditor.Rename`; size preflight; `UpdateParameterizationTemplate` | 1 per commit |
| Delete | pre-check build usage; `ProjectEditor.RemoveParameterizationTemplates` builds/validates the final candidate once | 1 per batch |
| Single cell edit | `ParameterizationTemplateEditor.Set/Clear*`; cached-bound/near-cap exact size preflight; `UpdateParameterizationTemplate` | 1 per committed field; same value 0 |
| Bulk/paste/CSV/fill defaults | one validated candidate template; size preflight; `UpdateParameterizationTemplate` | 1, all-or-nothing |
| Rebase confirm | `ParameterizationRebaseResult.Template`; size preflight; `UpdateParameterizationTemplate` | 1; cancel 0 |
| Import JSON | normal fragment validation; candidate size preflight; composed `AddParameterizationTemplate` steps | 1 per fragment; failure 0 |
| Export/report/compile/filter/navigation | no project mutation | 0 |

All writes go through `ProjectEditCoordinator.Apply(description, Func<ProjectEditor, Project, ProjectEditResult>)`
(the 24A Core overload); view models never build a `ProjectChange` or mutate a `Project`/template in place. Every
candidate — including the final batch-removal candidate — is validated by `ProjectEditor`/`ProjectValidator` before
acceptance (whole-project validation is kept; there is no tolerant/partial-validation bypass), and rejected or
read-only edits leave project, undo/redo, save point, and dirty state untouched. The §2 structural-error recovery
contract governs when Core rejects a candidate because an unrelated/pre-existing template error remains.

### Validation and diagnostics

- **Core template-structural** (`PRM004`, `PRM005`, `PRM013`, `PRM014`, null elements) runs through
  `ProjectValidator.ValidateTemplate(template)`. It does **not** emit `PRM010` or `PROJ020`.
- **Core project-level diagnostics** (`PRM010` duplicate names, `PROJ020` empty name/signature, duplicate IDs across
  domains, template cap, build-template reference errors) run through `ProjectValidator.Validate(project)` and the
  shared validation coordinator. `Inspect` merges only those project diagnostics whose paths are under
  `parameterization` (so `PRM010`/`PROJ020`/duplicate-ID/template-cap diagnostics are included). Build-template
  reference diagnostics have paths `buildTemplate/{id}/parameterizationId`, so they are **not** merged into template
  quality; they remain in the shared Problems channel and the blocked-delete banner.
- **Packages compiled-bound** (`PRM001`, `PRM002`, `PRM003`, `PRM006`, `PRM008`, `PRM011`, `PRM012`, `PRM015`, `PRM016`)
  runs only through `ParameterizationService.Validate` via the workspace host and is shown in the selected template's
  quality Problems list with exact paths. `PRM009` is **not** emitted by `Validate`; it is emitted by
  `ParameterizationRebaseBuilder.Rebuild` in `ParameterizationRebaseResult.Diagnostics`, and the workspace retains
  the last rebase result/diagnostic per template for `Inspect`/the quality panel until the template changes or the
  session is replaced (tested after confirm). The global validation pipeline gains no parameterization stage and never
  compiles there. `PRM007` remains retired; `ENM014`–`ENM016` remain retired; no new diagnostic code.
- **Inline guards** mirror service rules for immediate feedback (finite energy −100..100, frequency finite/positive/
  quantizable, unknown template state, stale/read-only/limit/existing-structural-error/over-cap gates), but
  Core/Packages validation remains authoritative; every local guard has a test that Core/Packages rejects the same
  candidate (guard-removal evidence in §8).

### Signature, canonicalization, and hashing semantics

- Template edits change only the canonical document hash (`ProjectHasher.ComputeDocument`), never the model hash
  (`ProjectHasher.Compute`) or compiled model signature; the workspace's compiled session survives value/name/lifecycle
  edits and only model-hash changes invalidate it. The compiled session's `CompilationReport.InputHashes.Simulations`
  (document hash) is snapshot-local and is not projected/used; `CompiledModel`, `ModelSignature`, stage products, and
  model/structure/energy/transition cache keys are invariant to withheld templates/job/build sections.
- `ParameterizationTemplateCanonicalizer` remains authoritative at write time for ordering, suffix/chiral folding, and
  signed-zero normalization; UI candidates are canonicalized by the serializer/validation and tests assert canonical
  order after edits/import/rebase. `-0.0` never appears in output.
- Site-energy changes are value-only per ADR 0020; changing template site energies leaves the compiled signature and
  model hash unchanged. Applying the selected template still uses the existing `ParameterizationService.Apply` at the
  build seam; 26A adds no second signature/apply implementation and no UI-side parameterization signature.
- Rebase preserves template id/name/`CreatedUtc`, updates `ModelSignature` to the compiled signature, copies only
  reported values, and emits `PRM009`; reset keeps identity/name and writes headers with no values.

### Minimal additive Core/Packages operations (justified)

No model/compiler/schema/contracts changes are needed. Additive public surface, recorded in
`Mocassin.Core/PublicAPI.Unshipped.txt` and `Mocassin.Packages/PublicAPI.Unshipped.txt`:

1. **Core** `ProjectEditor.RemoveParameterizationTemplates(Project, ImmutableArray<ParameterizationId>)`: one typed
   final-candidate batch removal that lets the existing whole-project `Apply` validator run once on the final
   candidate and records one undo entry. It requires a non-empty batch of distinct ids; an empty/duplicate id list is a
   caller contract error, and an unknown id returns the existing unknown-reference diagnostic with the project unchanged
   (matching `RemoveParameterizationTemplate`). This is required because composing per-template
   `RemoveParameterizationTemplate` steps through `BulkEditComposer` validates invalid intermediate candidates and
   cannot recover two or more structural errors or mixed batches; no validation bypass or tolerant validator is
   introduced.
2. `ParameterizationWorkspaceService` (with the compilation handle, catalog/slot read models, quality report, and
   create/describe/inspect/validate/fill/defaults/document-size methods, constructed with the injected effective
   document cap): gives the UI one compile and one compiled-model seam without exposing `Compilation` types, avoids
   re-deriving masks/occupations/rules/signatures in view models, and mirrors the accepted `LatticePreviewHost` pattern.
   It calls the existing validation/compiler/parameterization services.
3. `ParameterizationTemplateExchange`: owns valid `.mocprj` fragment formatting/parsing and validator hand-off so the
   format behavior is testable at a library seam; introduces no new format/version; takes the same injected effective
   document cap.
4. `ParameterizationRebaseOptions.DescriptorMatchSelection` and `ParameterizationDescriptorMatchKey`: additive nullable
   selection for per-item nearest confirmation demanded by spec 26, preserving default behavior when null; implemented
   in `ParameterizationRebaseBuilder` with report count tests.
5. `ParameterizationWorkspaceService.FillUnsetDefaults`/`Inspect`/`ValidateDocumentSize`: keeps required-slot
   enumeration, explicit-default construction, limit checks, chiral conflict counts, histogram computation, merged
   project-level template diagnostics, and candidate document-size preflight in Packages instead of duplicating
   compiled/validation/size semantics in the UI.
6. `ProjectStore.SaveAsync`/`WriteAutosaveAsync` cap enforcement: uses the existing `ProjectStoreOptions.MaxDocumentBytes`
   and `ProjectDiagnosticCodes.InvalidDocument`, adding no public API or diagnostic code; closes the load-only cap gap
   so no save path can persist a file that `LoadAsync` refuses as `TooLarge`.

`IParameterizationService`, `ParameterizationService`, `Apply`, `Diff` defaults, `ProjectValidator`,
`ProjectEditor.Apply` semantics, `ProjectStoreOptions`, and all model/DTO/compiled shapes stay source-compatible; no
new external dependency is added. The `ProjectStore` behavior change is limited to refusing over-cap saves/autosaves
with diagnostics.

## 7. UI seams, scale, cross-editor behavior, and accessibility

### Seams and reuse

- **Documents/views:** one master-detail `ModelEditorDocumentViewModel` hosts `ParameterizationWorkspaceEditorViewModel`
  using the shared selection card/table/splitter/detail template. The detail view model
  (`ParameterizationTemplateDetailViewModel : ModelDetailViewModel`) resolves through `ViewLocator` to
  `ParameterizationTemplateDetailView`; the shared detail scroll uses `scroll-gutter-right`. Section views bind child
  view models; no new document tab/registry/splitter is added. Existing document tab strip overflow/reorder behavior is
  inherited unchanged.
- **Framework:** `ModelTableViewModel`/`ModelTableSurface` for the template list and filterable set/rule lists, with
  the additive tone badge, absent-last sorting (`ModelColumn.AbsentSortsLast`/`ModelTableCell.IsAbsent`), and hidden
  template-id search (`ModelTableRow.SearchText`); `MatrixViewModel`/`MatrixControl` + `IMatrixEditHandler` for site
  and pair matrices, with the additive `MatrixCellViewModel.IsExplicit` marker/accessible-name suffix;
  `MatrixClipboard` for TSV; `NumericExpression` for frequency/scale/tolerance fields; `ReferencePickerViewModel` only
  where a searchable picker is warranted (small site/distance/transition lists are direct combos/drop-downs with no
  search box); `EditableListAction`/`ListActions` for the template Add/Remove/Duplicate row
  (Renames/Rebase/Compile/Import/Export are toolbar/detail actions, `Show usages` remains toolbar-only);
  `IStorageService` for JSON/CSV/report pickers; `IClipboardService` for matrix/TSV; `IUiDispatcher` and cancellation
  for background work; existing `IProjectModelHasher` for model staleness (the view-model assembly never names
  `ProjectHasher`); `ModelUsageIndex` for usage/blockers with optional `ModelUsageEntry.Property` carried by
  `OpenUsageCommand`; `IDialogService`/`DialogHost` for the rebase dialog.
- **Composition:** `AppServiceRegistration` registers `ParameterizationWorkspaceService`,
  `ParameterizationWorkspaceSource`, `ParameterizationWorkspaceEditorViewModelFactory`, and the dialog method. No
  scanning/service locator; view models receive explicit constructor dependencies.
- **Layout:** template selection card left at the shared editor fraction (default 0.42, splitter 4 px focusable,
  `Home`/`End` + `Tab` reach the action row then detail); detail right with top summary/banner cards and one scrollable
  card containing overview/name, section selector (buttons/list, one tab stop, arrow/Enter behavior consistent with the
  interaction contract; not a nested Fluent TabControl), and selected section. Filters/actions wrap at 684/510 px
  centre widths; section tables/matrices scroll inside their cards with the standard gutter; no fixed width beside a
  star track; no `DataGrid`/`TreeDataGrid`/third-party grid.
- **Large-table scale:** template list virtualized by `ModelTableSurface`; pair list virtualized; pair matrix bounded
  by ≤4,096 required cells; group/frequency tables paged 50 rows through host offset/count slot APIs; filter/search
  applied to catalog/page data, not by materializing every occupation/rule; summaries cached/background; compile,
  inspect, diff, rebase preview, fill defaults, export/import validation cancellable and off the UI thread where
  non-trivial; results keyed by immutable snapshot/session/template and late results discarded.
- **Cross-editor refresh:** table of behavior:

| Change | Workspace response |
| --- | --- |
| Own template edit / site-energy cell | one coordinator refresh; list row status/completeness updates; detail/section preserves selection, filter, page and active cell; no compiled invalidation |
| Other template/parameterization edit (undo/redo/import) | reload rows preserving selected template id/section; refresh section catalog/values; conflict only for a dirty rename field |
| Model edit (structure/particles/energy/transitions/simulations/runtime) | `IProjectModelHasher` changes → compiled session invalidated, model-changed banner, signatures Unknown, model-derived sections gated; site-energy section refreshes against current sites/particles; selection/section preserved |
| Metadata/view/job/build template edit | model hash unchanged; no compiled invalidation; usage column/inspector refresh; `Saved` never rebuilds/invalidates |
| Template removed elsewhere/deleted | select next surviving template or empty state; close/disable detail if removed; no silent rebase |
| Reload/recovery `Replaced` | discard compiled session, summaries, filters/section state as required; rebuild rows from new project; keep valid selection if present |

- **Read-only and accessibility:** read-only banner; edit commands disabled and coordinator never called; every
  actionable control has an automation name/role; statuses are text/glyph + word (signature tone, explicit/non-zero/
  barrier, severity, histogram bars with text alternative); table/list surfaces are one tab stop with rows not tab
  stops; matrix is one tab stop with roving cell/cell-editor scope; section selector/checkbox filters keyboard reachable;
  dialog has initial focus Cancel, Escape cancel, Enter mapping, accessible name, focus restoration; no generic
  tooltips on menus/buttons/rows/headers/selectors/splitters; only explicit truncated/full-value hints (stable IDs) and
  matrix/validation diagnostic hints are allowed; widths/font scale/density/high contrast obey the visual contract and
  existing theme tokens; no literals in views. Visual baselines for the workspace (light/dark/high-contrast/narrow)
  replace the old site-energy document baselines.

## 8. Tests, acceptance evidence, and focused commands

All tests use real temporary projects/store/compiler/validation/preview services; doubles are limited to fixed
clocks, UI/OS boundaries (storage, clipboard, dialog, dispatcher), and configurable workspace-source factories for
failure/discrimination. Test files/classes:

- `src/dotnet/Mocassin.Core.Tests/Editing/ProjectEditorParameterizationTests.cs` (existing class, new cases)
  - `RemoveParameterizationTemplatesBuildsFinalCandidateOnceAndValidatesOnce` (one change/undo)
  - `RemoveT1AndT2InvalidTogetherSucceedsWhenFinalCandidateIsErrorFree`
  - `MixedValidAndInvalidBatchDeleteIsOrderIndependentAndOneUndo`
  - `RemoveBatchLeavingAnotherStructuralErrorIsRejectedWithNoChange`
  - `RemoveBatchWithUnknownIdIsRejectedConsistentlyAndDoesNotMutate`
- `src/dotnet/Mocassin.Packages.Tests/Parameterization/ParameterizationWorkspaceServiceTests.cs` —
  `ParameterizationWorkspaceServiceTests`
  - `CompileValidatesModelOnlySnapshotAndMatchesDirectCompileWithBuildTemplate` (uses
    `tests/contracts/project-parameterization-warning.mocprj`; asserts no `PROJ010`, equal model signature, and that
    build-template/parameterization sections are withheld from the snapshot)
  - `CompileStillSucceedsWithStructurallyInvalidTemplateAndClassifiesIncompatible`
  - `CompileReportDocumentHashIsSnapshotLocalAndNotUsed` (asserts model signature equal while
    `InputHashes.Simulations` differs from a full-project compile)
  - `CreateTemplateWritesHeadersAndSummaryMatchingTheCompiledModel`
  - `CatalogDescribesPairGroupAndRuleSetsWithCompiledMasksOccupationsAndRuleStates`
  - `PairSlotsAreOrderedForAchiralAndUnorderedForChiralTables`
  - `GroupSlotsPageCanonicalOccupationsWithEquivalentCounts`
  - `RuleSlotsPageS0S1S2DirectionFlagsDependentCountAndCopyKey`
  - `InspectMergesProjectLevelPrm010Proj020WithStructuralAndCompiledDiagnostics`
  - `InspectExcludesBuildTemplateReferenceDiagnosticsAndMergesRetainedPrm009`
  - `InspectCountsExplicitZerosChiralConflictsAndFrequencyHistogram`
  - `FillUnsetDefaultsFillsPairGroupAndRuleDefaultsIncludingExplicitZerosAndLimits`
  - `ValidateDocumentSizeUsesInjectedConfiguredCapAndRejectsOverCapCandidateWithPrm013` (constructs the service with
    a small `ProjectStoreOptions.MaxDocumentBytes`; no large synthetic project)
  - `ValidateProjectsCompiledDiagnosticsWithoutApplyingAndDoesNotEmitPrm009`
  - `ModelSignatureIsInvariantToTemplateEdits`
- `src/dotnet/Mocassin.Packages.Tests/ProjectStoreTests.cs` (existing class, new cases)
  - `SaveRejectsDocumentOverMaxDocumentBytesWithoutWritingOrReplacingTheFile`
  - `WriteAutosaveRejectsDocumentOverMaxDocumentBytesWithoutWritingTheSidecar`
- `src/dotnet/Mocassin.Packages.Tests/Parameterization/ParameterizationRebaseSelectionTests.cs` —
  `ParameterizationRebaseSelectionTests`
  - `DefaultNullSelectionCopiesEveryUniqueNearestMatch`
  - `SelectedNearestSubsetCopiesOnlyChosenMatchesAndDropsOthers`
  - `EmptySelectionCopiesNoNearestMatchesAndReportsDefaults`
  - `UnknownSelectionKeysMatchNothingAndReportCountsStayConsistent`
  - `AmbiguousNearestCandidatesNeverCopyAndAreCounted`
- `src/dotnet/Mocassin.Packages.Tests/Parameterization/ParameterizationTemplateExchangeTests.cs` —
  `ParameterizationTemplateExchangeTests`
  - `ExportWritesValidProjectFragmentWithOnlySelectedTemplates`
  - `ExportRefusesIncompatibleAndStructurallyInvalidTemplates`
  - `FragmentRoundTripPreservesIdsSignaturesCreatedAndExplicitValues`
  - `ImportRejectsMalformedJsonSchemaUnknownFieldsAndOldSiteEnergyProperties`
  - `ImportRejectsFullProjectWithUnrelatedValidationErrorAndOversizeFragment`
  - `ImportValidatesStructuralPrmErrorsAndCombinedDuplicateIds`
  - `ImportAllowsDuplicateNamesAsWarningAndRespectsTemplateCap`
  - `ExportCanonicalizesOrderChiralFoldingAndSignedZero`
- `src/dotnet/Mocassin.Packages.Tests/Parameterization/ParameterizationWorkspaceAcceptanceTests.cs` —
  `ParameterizationWorkspaceAcceptanceTests`
  - `CeriaTemplateCreatedEditedIncludingSiteEnergiesAndAppliedMatchesTheCorePath`
  - `EditedTemplateAppliesWithExpectedSignatureAndValues` (loads ceria-parameters/ceria-kmc; edits pair/group/site/
    kinetic rule; applies through `ParameterizationService` and asserts effective values and signature; edited
    frequency is absolute)
  - `WorkspaceWithBuildTemplateCompilesCreatesAndPreparesAnApply` (uses the build-template fixture; verifies the
    model-only snapshot path does not block create/status)
- `src/dotnet/Mocassin.App.Tests/Editors/Parameterization/ParameterizationTestSupport.cs` — shared real
  `ParameterizationWorkspaceSource`/fake source, ceria/ceria-parameters/job-sample loaders, workspace editor builder.
- `.../ParameterizationWorkspaceLifecycleTests.cs` — `ParameterizationWorkspaceLifecycleTests`
  - `AddFromModelCreatesHeaderOnlyTemplateSelectsItAndUndoes`
  - `AddWithBuildTemplateProjectCreatesWithoutProj010` (workspace source over
    `tests/contracts/project-parameterization-warning.mocprj`)
  - `AddRefusesInvalidModelAndCompileFailureWithoutUndoOrRejectedEdit`
  - `DuplicateCopiesValuesWithNewIdCreatedUtcAndUniqueName`
  - `RenameCommitsOneUndoRejectsEmptyAndWarnsDuplicateName`
  - `DeleteUnreferencedIsOneUndoAndMultiSelectBatchIsAllOrNothing`
  - `DeleteBlockedByBuildTemplateNamesItAndAgreesWithCore`
  - `SelectionInspectorAndUsageShowTemplateFacts`
- `.../ParameterizationWorkspaceSignatureTests.cs` — `ParameterizationWorkspaceSignatureTests`
  - `SignatureStatusesClassifyCurrentStaleUnknownAndIncompatibleWithTones`
  - `IncompatiblePrecedenceWinsOverUnknownBeforeCompile`
  - `CompileActionRunsOffThreadCancelsAndReportsFailuresWithoutMutation`
  - `StaleBannerShowsDiffCountsAndOpensRebaseEntry`
  - `ModelEditInvalidatesCompiledSessionWhileTemplateRenameValueEditAndSaveDoNot`
  - `IncompatibleStructuralAndMalformedSignatureTemplatesShowDiagnostics`
- `.../ParameterizationWorkspaceRecoveryTests.cs` — `ParameterizationWorkspaceRecoveryTests`
  - `AddDuplicateRenameImportAndSiteEnergyEditAreRejectedWhileStructuralErrorExistsAgreeingWithCore`
  - `BulkValueEditsAndAllCsvImportsAreBlockedWhileStructuralErrorExistsAgreeingWithCore` (site-energy/pair/group/
    frequency bulk, paste, and CSV apply; tests UI gates and forced Core rejection)
  - `FillUnsetDefaultsAndRebaseAreBlockedWhileStructuralErrorExistsAgreeingWithCore` (Fill disabled/refused, Rebase
    disabled, forced Update rejected; covers the previously unnamed fills/rebase recovery gates)
  - `DeleteInvalidUnreferencedTemplateRecoversAndUndoesOneEntry`
  - `DeleteOtherTemplateIsRejectedWhileInvalidTemplateRemains`
  - `MultiInvalidTemplatesDeleteTogetherRecoversAtomicallyInOneUndo` (T1/T2 via
    `RemoveParameterizationTemplates`, one final candidate validated once, one undo)
  - `MixedValidAndInvalidBatchDeleteIsOrderIndependentAndOneUndo`
  - `MultiInvalidBatchLeavingAnotherErrorIsRejectedWithNoChange`
  - `InvalidTemplateReferencedByBuildTemplateCannotBeDeletedOrRepairedAndIsExplained`
  - `MalformedSignatureTemplateIsReadOnlyInWorkspaceWithoutBlockingCoreValidSiblings`
  - `ExportRefusesIncompatibleTemplates`
  - `IncompatibleTemplateWithNullElementsDoesNotCrashUsageIndex`
- `.../ParameterizationWorkspaceLimitsTests.cs` — `ParameterizationWorkspaceLimitsTests`
  - `FillDefaultsRefusesOverCapCandidateWithPrm013AndNoUndo`
  - `DuplicateImportBulkPasteAndCsvRefuseOverCapCandidatesWithNoUndo`
  - `ConfiguredSmallDocumentCapReachesWorkspaceExchangeAndStoreConsistently`
  - `SingleCellEditUsesCachedBoundFastPathAndExactNearCapFallback`
  - `BulkPreflightRunsOffUiThreadAndHonoursCancellation`
  - `AppliedValueByteLimitRemainsSeparateFromDocumentByteCap`
- `.../ParameterizationSiteEnergyIntegrationTests.cs` — `ParameterizationSiteEnergyIntegrationTests`
  - `WorkspaceTemplateListReplacesTheMinimalSiteEnergyTemplatePickerAndCreateHost`
  - `SiteEnergyCellRowColumnPasteAndCsvEditTheSelectedTemplateAndUndoOnceEach`
  - `ClearToZeroRemovesEntriesAndNoResetToModelActionExists`
  - `ExplicitTemplateEntriesAndNonZeroAndBarrierStatesHaveTextBadges` (includes the explicit marker and accessible
    `", template-edited"` suffix)
  - `SiteEnergyCsvLeavesOtherFamiliesAndTemplatesUntouched`
  - `NoTemplateEmptyStateDisablesEditingAndAddIsReachable`
  - `SiteEnergyNavigationAndReadOnlyBehaviourMoveIntoTheWorkspace`
  - `StructuralErrorElsewhereBlocksSiteEnergyMutationsAgreeingWithCore`
- `.../ParameterizationPairEnergyEditorTests.cs` — `ParameterizationPairEnergyEditorTests`
  - `PairSetsGroupByCenterPartnerDistanceAndFilterBySiteDistanceUnsetAndNonZero`
  - `ParticleMatrixShowsOnlyRequiredSlotsAndCommitsOneUndoPerCell`
  - `ChiralMirrorCellsShareOneEntryAndShowPartnerDescriptor`
  - `InvalidChiralConflictIsReportedAndBlocksEditing`
  - `SetAllZeroRowColumnClearCopyPasteAreAllOrNothingOneUndoEach`
  - `PairCsvRoundTripsExplicitColumnsAndRejectsInvalidRows`
  - `PairEditorsAreGatedWhenTemplateIsNotCurrent`
- `.../ParameterizationGroupEnergyEditorTests.cs` — `ParameterizationGroupEnergyEditorTests`
  - `GroupsListByClusterAndCenterWithOccupationsAndEquivalentConfigCounts`
  - `GroupTablePagesLargeOccupationSetsAndPreservesRowSelection`
  - `FiltersBySiteUnsetAndNonZeroAndBulkFillClearUndoOnce`
  - `GroupCsvRoundTripsExplicitColumnsAndRejectsBadTupleOrEnergy`
- `.../ParameterizationFrequencyEditorTests.cs` — `ParameterizationFrequencyEditorTests`
  - `RulesGroupByTransitionAndShowIdS0S1S2DirectionFrequencyFlagsDependentCount`
  - `FiltersByTransitionUnsetAndNonDefault`
  - `EditingValidatesFrequencyAndPreservesSelection`
  - `BulkFillDefaultScaleAndCopyTransitionSetFollowRulesAndUndoOnceEach`
  - `DistributionMinMedianMaxAndHistogramMatchTheHostBuckets`
  - `FrequencyCsvRoundTripsExplicitColumnsAndRejectsInvalidRows`
- `.../ParameterizationCompletenessPanelTests.cs` — `ParameterizationCompletenessPanelTests`
  - `QualityPanelCountsSetsRulesUnsetZeroFrequencyRangeChiralStatusAndSignature`
  - `FillUnsetWithDefaultsIsOneUndoAndRefusesStaleReadOnlyWarningsAndLimits`
  - `ExportReportWritesDeterministicContentAndIsAllowedReadOnly`
  - `ShowProblemsListsCompiledAndStructuralDiagnosticsAndNavigates`
  - `ShowProblemsIncludesProjectLevelPrm010AndProj020AndDistinguishesOpenProblems`
  - `RebaseConfirmRetainsPrm009InQualityProblemsUntilTemplateChanges`
  - `ShowProblemsExcludesBuildTemplateReferenceDiagnosticsThatStayInSharedProblems`
  - `CompileModelNeededStateIsVisibleWhenNoCompiledSessionExists`
  - `CompiledWarningsPrm003Prm006Prm015Prm016AppearInQualityProblems`
- `.../ParameterizationRebaseDialogTests.cs` — `ParameterizationRebaseDialogTests`
  - `DialogShowsDiffCategoriesReportAndInitialCancelFocus`
  - `EachStrategyProducesTheExpectedReportAndConfirmIsOneUndo`
  - `NearestToleranceAndPerItemCheckboxChangeTheReportWithoutMutation`
  - `CancelEscapeAndCloseLeaveProjectAndUndoUntouched`
  - `ProjectOrModelChangeDuringDialogRefusesConfirm`
  - `ReadOnlyDisablesConfirmAndKeepMatchingDefaultRemainsSafe`
- `.../ParameterizationWorkspaceNavigationTests.cs` — `ParameterizationWorkspaceNavigationTests`
  - `DomainExplorerAndCommandOpenTheWorkspace`
  - `EverySitePairGroupAndRuleDiagnosticPathSelectsSectionAndCell`
  - `ProblemsClickNavigationAndUsageNavigationReachTheTemplate`
  - `UsageNavigationSelectsSiteEnergiesAndGroupEnergiesSections`
  - `SitesDetailOpenDependentTemplateUsageSelectsSiteEnergiesSection` (covers
    `CellSiteDetailViewModel.OpenDependentCommand` through centralized `ModelUsageEntry.ToPath()`)
  - `StaleTemplateOrRowIdReturnsFalseAndMalformedPathIsPredicted`
  - `ReadOnlyNavigationReportsUnavailableCellsWithoutFocusing`
- `.../ParameterizationWorkspaceUndoTests.cs` — `ParameterizationWorkspaceUndoTests`
  - `EveryLifecycleEditBulkImportRebaseFillCsvIsOneUndoEntry`
  - `UndoRedoPreservesTemplateSelectionSectionFiltersAndActiveCell`
  - `SameValueCommitIsNoOpAndSavePointStaysCorrect`
- `.../ParameterizationWorkspaceReadOnlyTests.cs` — `ParameterizationWorkspaceReadOnlyTests`
  - `ReadOnlyDisablesAllEditsAndImportsButAllowsCompileExportsAndNavigation`
  - `ForcedOpsReturnReadOnlyAndLeaveUndoStackUntouched`
- `.../ParameterizationWorkspaceRefreshTests.cs` — `ParameterizationWorkspaceRefreshTests`
  - `ModelEditShowsBannerInvalidatesSessionAndGatesModelDerivedSections`
  - `TemplateEditAndSaveKeepCompiledSessionWhileForeignEditRefreshesDetail`
  - `ReplacedProjectRebuildsAndPreservesValidSelectionOnly`
- `.../ParameterizationWorkspaceAccessibilityTests.cs` — `ParameterizationWorkspaceAccessibilityTests`
  - `EveryInteractiveControlHasNameAndStateIsTextNotColourOnly`
  - `TemplateTableIsOneTabStopWithHomeTabPathToActionsAndDetail`
  - `SectionSelectorMatricesAndFiltersAreKeyboardComplete`
  - `RebaseDialogFocusEscapeEnterAndFocusRestore`
  - `NoGenericTooltipsAreAttachedToWorkspaceControls`
  - `NarrowWidthsKeepFiltersCardsAndDialogContained` (684/510 px centres; gutter/scroll)
- `.../ParameterizationAcceptanceTests.cs` — `ParameterizationAcceptanceTests`
  - `CeriaWorkspaceCreatesEditsSiteEnergiesPairGroupAndFrequencyValuesAndUndoesAll`
  - `CeriaStaleSignatureIsVisibleAndRebaseProducesAReport`
  - `CeriaChiralPairIsEditedOnceThroughTheSharedEnergyId`
  - `CeriaBulkFillCsvAndJsonExchangeValidateAndRoundTrip`
  - `CeriaCompletenessReportAndFillDefaultsMatchThePackagesSummary`
- Updated existing tests:
  - All 14 `src/dotnet/Mocassin.App.Tests/Editors/Energy/SiteEnergies/SiteEnergy*Tests.cs`
    (`SiteEnergyEditorTests`, `SiteEnergyBulkTests`, `SiteEnergyCsvTests`, `SiteEnergyEditorAcceptanceTests`,
    `SiteEnergyInspectorTests`, `SiteEnergyNavigationTests`, `SiteEnergyPerformanceTests`, `SiteEnergyReadOnlyTests`,
    `SiteEnergyRefreshTests`, `SiteEnergyTableTests`, `SiteEnergyUndoTests`, `SiteEnergyUsageIndexTests`,
    `SiteEnergyAccessibilityTests`, `SiteEnergyMatrixControlTests`) construct the workspace/section instead of the
    removed standalone editor and expect workspace navigation/inspector/read-only. Matrix/CSV/table behavior assertions
    remain, but `SiteEnergyAccessibilityTests` **updates its exact cell accessible names and rendered names** for the
    explicit marker and `", template-edited"` suffix (plus adds a rendered-marker/explicit-zero case); this is not an
    "unchanged assertions" claim. `SiteEnergyUsageIndexTests` updates the template usage `IsNavigable` and property
    expectations. `SiteEnergyMatrixControlTests`/`Visual/MatrixThemeTests` cover the explicit marker rendering.
  - `Editors/ListActions/EditorListActionContractTests.cs` / `LayoutTests` add the workspace template row and 4 px
    bottom gap; `Editors/ModelTableViewModelTests.cs`/`ModelTableSurfaceTests.cs` cover absent-last sorting (`—` after
    values in both directions), hidden template-id search, and unchanged existing sort/search behavior;
    `Views/ToolTipContractTests.cs` covers the new detail/dialog/xaml files; `Visual/EditorTypographyTests.cs`,
    `EnergyEditorScreenshotTests.cs`, `ModelEditorScreenshotTests.cs`, `IconAssetTests.cs` register/refresh the
    workspace baselines and icon consumer mapping.
  - `Editors/ModelUsageIndexTests.cs`/`LatticeUsageIndexTests.cs`/navigation tests cover `BuildTemplate` usage,
    navigable template usage with `siteEnergies`/`groupSets` properties, and null template/set/entry resilience;
    `Boundaries`/`PublicSurfaceTests` cover the unchanged view-model hashing rule and the new Packages public API
    baseline.
  - `TransitionEditorNavigationTests.cs` continues to pin the one `parameterization` descriptor/domain.
  - Core/Packages existing parameterization tests add the Core batch-removal cases, rebase-selection cases, and
    `ProjectStore` save/autosave cap tests; no existing Core/Packages shape is rewritten.

**Guard-removal evidence (new tests must fail if removed):** `CompileValidatesModelOnlySnapshotAndMatchesDirectCompileWithBuildTemplate`
fails if the snapshot keeps build templates or uses full project validation (`PROJ010`); `AddWithBuildTemplateProjectCreatesWithoutProj010`
fails if creation/full validation regresses; `AddDuplicateRenameImportAndSiteEnergyEditAreRejectedWhileStructuralErrorExistsAgreeingWithCore`,
`BulkValueEditsAndAllCsvImportsAreBlockedWhileStructuralErrorExistsAgreeingWithCore`,
`FillUnsetDefaultsAndRebaseAreBlockedWhileStructuralErrorExistsAgreeingWithCore`, and
`DeleteInvalidUnreferencedTemplateRecovers...` fail if the structural recovery gates or recovery operation are removed;
`RemoveT1AndT2InvalidTogetherSucceeds...`/`MixedValidAndInvalidBatchDelete...`/`MultiInvalidBatchLeavingAnotherError...`
and the matching app tests fail if batch removal falls back to per-template `RemoveParameterizationTemplate` validation
or loses one-final-candidate/one-undo semantics; `DeleteBlockedByBuildTemplateNamesItAndAgreesWithCore`/
`InvalidTemplateReferencedByBuildTemplateCannotBeDeletedOrRepaired...` fail if the usage edge/pre-check or blocked-repair
message is removed; `IncompatiblePrecedenceWinsOverUnknownBeforeCompile` fails if red does not win over unknown;
`SiteEnergyAccessibilityTests`/`ExplicitTemplateEntries...` fail if the explicit marker/accessible suffix is missing;
`SiteEnergyUsageIndexTests`/`UsageNavigationSelectsSiteEnergiesAndGroupEnergiesSections`/
`SitesDetailOpenDependentTemplateUsageSelectsSiteEnergiesSection` fail if centralized `ModelUsageEntry.ToPath()` or the
usage property/section path is missing; `IncompatibleTemplateWithNullElementsDoesNotCrashUsageIndex` fails if the null
guards are removed; `ShowProblemsIncludesProjectLevelPrm010AndProj020...`/
`RebaseConfirmRetainsPrm009InQualityProblemsUntilTemplateChanges`/
`ShowProblemsExcludesBuildTemplateReferenceDiagnosticsThatStayInSharedProblems` fail if the diagnostic merge/filter or
retained rebase diagnostic is wrong; `FillDefaultsRefusesOverCapCandidateWithPrm013AndNoUndo`,
`ConfiguredSmallDocumentCapReachesWorkspaceExchangeAndStoreConsistently`,
`SingleCellEditUsesCachedBoundFastPathAndExactNearCapFallback`, and
`SaveRejectsDocumentOverMaxDocumentBytes...` fail if effective-cap threading, cached-bound/exact preflight, or save-side
cap enforcement is removed; `ChiralMirrorCellsShareOneEntry...` fails if either orientation is stored independently;
`SelectedNearestSubsetCopiesOnlyChosenMatches...` fails if per-item selection is ignored;
`PairCsvRoundTrips...`/`GroupCsv...`/`FrequencyCsv...` fail if explicit columns/validation are bypassed;
`FillUnsetWithDefaultsIsOneUndoAndRefuses...` fails if preconditions/limits are removed;
`ExportWritesValid...`/`ExportRefusesIncompatible...` fail if other project content leaks or invalid templates export;
`NoGenericTooltips...` and `RebaseDialogFocus...` fail if the interaction/accessibility contract regresses.

### Focused commands

```sh
dotnet test src/dotnet/Mocassin.Core.Tests/Mocassin.Core.Tests.csproj -c Release --filter "FullyQualifiedName~ProjectEditorParameterizationTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceServiceTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationRebaseSelectionTests|FullyQualifiedName~ParameterizationRebaseTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationTemplateExchangeTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceAcceptanceTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~ProjectStoreTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceLifecycleTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceSignatureTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceRecoveryTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceLimitsTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationSiteEnergyIntegrationTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationPairEnergyEditorTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationGroupEnergyEditorTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationFrequencyEditorTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationCompletenessPanelTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationRebaseDialogTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceNavigationTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceUndoTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceReadOnlyTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceRefreshTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationWorkspaceAccessibilityTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ParameterizationAcceptanceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SiteEnergy"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~EditorListActionContractTests|FullyQualifiedName~EditorListActionLayoutTests|FullyQualifiedName~ModelTableViewModelTests|FullyQualifiedName~ModelTableSurfaceTests|FullyQualifiedName~ToolTipContractTests|FullyQualifiedName~EditorTypographyTests|FullyQualifiedName~IconAssetTests|FullyQualifiedName~EnergyEditorScreenshotTests"
./tools/verify.sh docs --require
```

The implementation freeze merges current `main`, then runs `./tools/verify.sh all --require` exactly once; the design
phase runs only the docs gate for this note. The final freeze also checks `PublicAPI.Unshipped.txt`/ApiCompat for the
Packages additions and the view-model source-token boundary.

## 9. Non-goals and risks

### Explicit deferred list

- Spec 26B: job-template editor (collections/configs/overrides/optimizers/lattice/doping template config, job expansion
  preview and full create-from-simulation), job-template deletion/repair, and build-template editing.
- Spec 26C: build template editor/selection/default, build panel (preflight/progress/cancel/log/stage list/result/job
  table/history), package writing/inspection/verify, local deploy/folder scripts, optional remote SSH/SFTP/HPC helper,
  99,999-job UI guard, and GUI-vs-CLI payload-hash acceptance.
- Spec 27 (3D), 28 (run monitoring/MMCFE), 31 (packaging/release), spec 19B/19C/19D, solver/CLI/results/analysis.
- No job-template/build-template/parameterization schema/envelope/version change; no model/compiler change; no
  `ProjectHasher`/signature/MessagePack/package format change; no new diagnostic codes; no after-release migration.
  Core changes stay limited to the additive final-candidate `ProjectEditor.RemoveParameterizationTemplates` operation
  and its PublicAPI baseline; Packages changes stay limited to the workspace host/exchange/read models, additive rebase
  selection, and the existing-cap `ProjectStore` save/autosave guard.
- No remote deploy or credential handling; no new dependency, grid, chart library, icon font, or template format.
- No site-energy model background/reset-to-model; no automatic rebase; no cascade deletion of templates from build jobs;
  no template auto-creation; no automatic template selection in a build (26C).

### Risks

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Huge energy tables freeze/slow the UI | Builder | Bounded pair matrix (≤4,096 cells), host paged catalog/slot APIs, virtualized lists, paged 50-row group/rule tables, filters, no full slot expansion on list load, background/cancellable analysis with snapshot keys; tests with large synthetic/large sample models. |
| Rebase data loss or stale reuse | Builder | Explicit diff first, no automatic rebase, per-item nearest confirmation, tolerance bounds, explicit Reset warning, snapshot/model-change guard at confirm, `PRM009` report, one undo, cancel no mutation. |
| GUI/CLI or UI/Packages drift in signatures/values | Builder | One compile/validation/parameterization path through Packages; host read models project only; no UI-side signature/effective-value/occupation calculation; acceptance applies edited templates through `ParameterizationService` and compares model signature; guard-removal tests. |
| Chiral independent-value conflict | Builder | One `EnergyId`/set entry; Core editor normalization and canonicalizer; chiral matrix mirrors linked to one entry; no direction field; loaded conflicts reported `PRM014`; tests edit both orientations. |
| Import permits malformed/unknown/old data | Builder | Normal `ProjectJson` schema/unknown-field rejection, normal fragment validation (including fragment size and all sections), normal `ProjectEditor` candidate validation, explicit headers/row validation, limits, export refuses Incompatible templates; no partial apply; tests reject old site-energy fields, wrong schema, duplicate IDs, bad rows. |
| Stale template applied or edited silently | Builder | Compiled session keyed by model hash, top-level compile action, status badges/banner, model-changed banner, model-derived editors gated unless Current, rebase explicit; build-time enforcement remains in 26C; tests pin invalidation. |
| Structural-error state traps the workspace | Builder | Documented recovery contract (§2): compile/classification uses the build-template-safe model-only snapshot; Core whole-project validation is not bypassed; workspace mirrors Core gates and diagnostics for Add/Duplicate/Rename/Import/site/bulk/CSV/fill/rebase; Delete uses one additive Core final-candidate batch `RemoveParameterizationTemplates` (T1/T2 and mixed batches recover atomically with one validation/one undo when the final candidate is error-free); any remaining error or build-template reference rejects with diagnostics; build-template-referenced invalid template remains explicitly unrecoverable in 26A (26C/external repair), covered by UI/Core agreement and limit tests. |
| Conflict with existing site-energy host and tests | Builder | Consolidate Track D host into workspace; remove duplicate picker/document, keep matrix/CSV/table internals; adapt the 14 site-energy tests (including `SiteEnergyAccessibilityTests` exact names for the explicit marker) and visual baselines in the same change; MatrixControl/ModelTable additive paths listed; Problems path compatibility tests; no model background. |
| Copy-transition-set ambiguity causes wrong value reuse | Builder | Review-confirmed unique compiled semantic pairing ignoring transition identity; effective values copy, unset `1e13` source rules materialize explicit target entries (documented); report unmatched counts; refuse when zero pairs; tests pin. |
| Compiled-bound template diagnostics not in global Problems | Builder / Reviewer | Structural/project-level diagnostics stay in shared Problems; `Inspect` merges only project diagnostics under `parameterization` paths (PRM010/PROJ020) plus template-structural, compiled `Validate` diagnostics (not PRM009), and the retained rebase-result PRM009; build-template reference diagnostics (`buildTemplate/...`) remain in shared Problems/blocked-delete; compiled diagnostics live in workspace quality Problems with navigation and explicit `Show problems` vs `Open Problems`/compile-needed wording; no validation-pipeline compile. |
| Modified timestamp absent in v1 shape | Builder / Owner | No schema change; column labelled `Modified (session)` with accessible non-persisted wording and detail note; `—` after reload never project `modifiedUtc`; additive absent-last sort support and tests. |
| Large document actions produce an unopenable project | Builder | Not relying on the load cap: one injected effective `MaxDocumentBytes` source (`new ProjectStoreOptions().MaxDocumentBytes` default, shared registered `ProjectStoreOptions`); workspace/exchange preflight returns `PRM013` with no undo; growth commands run exact serialized-candidate preflight off the UI thread/cancellable; single-cell/rename use cached serialized baseline + conservative upper-bound delta and exact near-cap fallback instead of full serialization per edit; `ProjectStore.SaveAsync`/`WriteAutosaveAsync` enforce the configured cap (`InvalidDocument`, no file change); tests cover configured small caps, near/over cap, cancellation, and save/autosave refusal; `MaxAppliedValueBytes` stays separate. |
| Large report/CSV/rebase output or limits | Builder | Bounded by the enforced configured document cap and parameterization limits; explicit-entry limits pre-checked before materializing; file picker/try-catch to inline status; invariant culture; tests for limit refusal and partial-write safety. |
| Core/Packages public surface/API baseline drift | Builder / Reviewer | Keep additions minimal and justified in §6: Core final-candidate batch `RemoveParameterizationTemplates`; Packages `ParameterizationWorkspaceService`/models, exchange, additive rebase option, `ProjectStore` existing-cap behavior; update both `PublicAPI.Unshipped.txt`/ApiCompat baselines and tests; no model/compiler/format change. |
| Dialog/keyboard/accessibility regressions | Builder | Follow interaction contract: modal layer, initial focus Cancel, Escape, one default, focus restore, captions/roles, no generic tooltips, headless tests and narrow-width layout test. |

## 10. Resolved review decisions and remaining challenges

The first design review returned `changes-required` on `5f9ff89` and the second returned `changes-required` on
`343dadc`; this revision resolves round-1 F1–F7 and round-2 R2-F1–R2-F5:

- **R2-F1:** multi-select Delete now uses one typed final-candidate Core operation
  `ProjectEditor.RemoveParameterizationTemplates` (validated once on the final candidate, one undo), replacing the
  impossible `BulkEditComposer` promise; T1/T2, mixed-batch, and remaining-error cases are tested in Core and App.
- **R2-F2:** usage path construction is centralized in `ModelUsageEntry.ToPath()`; both
  `ModelEditorViewModel.OpenUsageCommand` and `CellSiteDetailViewModel.OpenDependentCommand` use it; Sites-detail
  usage navigation test added.
- **R2-F3:** the effective cap comes from the configured `ProjectStoreOptions`/`new ProjectStoreOptions().MaxDocumentBytes`
  (no `ProjectStoreOptions.Default`), injected into workspace/exchange and shared with the registered `ProjectStore`;
  exact preflight runs off-thread for growth commands, while cell/rename edits use a cached serialized baseline plus
  conservative bound with exact near-cap fallback.
- **R2-F4:** `PRM009` is attributed to `ParameterizationRebaseBuilder.Rebuild`/the retained rebase result, not
  `ParameterizationService.Validate`; `Inspect` merges only `parameterization`-path project diagnostics, while
  `buildTemplate/...` reference diagnostics remain in shared Problems/blocked-delete; tests named.
- **R2-F5:** recovery tests now cover bulk/CSV/fill/rebase gates and multi-invalid/mixed batch Delete.

The round-1 answers to the seven questions remain incorporated:

1. **Review shape:** confirmed by review round 1 — one `change/26a-parameterization` with ordered, independently
   buildable 26A1/26A2 commits under one completion review; no split into two merges.
2. **Modified timestamp:** confirmed with stronger labelling — visible header `Modified (session)`, accessible header
   `"Modified in this session (not stored in the project)"`, detail labels, `—` after reload, never projecting
   `project.modifiedUtc`, plus additive absent-last sorting/`ModelTableCell.IsAbsent`/`ModelColumn.AbsentSortsLast`.
3. **Copy transition set:** confirmed — source effective frequencies copy to target rules paired by the host-computed
   semantic key ignoring transition identity, only unique pairs, unmatched counts reported, refusal when zero pairs;
   effective copying materializes explicit `1e13 Hz` entries for unset source rules (stated in action/report).
4. **Compiled diagnostics home:** confirmed — structural/project-level diagnostics stay in the shared Problems channel
   (with `ProjectValidator.Validate(project)` merged into `Inspect` for `PRM010`/`PROJ020`), compiled-bound checks stay
   in the workspace quality Problems list with exact paths, no parameterization validation stage/compile is added to
   `ProjectValidationPipeline`; UI wording distinguishes `Show problems`, `Open Problems`, and the
   "Compile model needed for compiled-bound checks" state. No compiled-diagnostic contributor is added in 26A.
5. **Rebase selection API:** confirmed — additive nullable
   `ParameterizationRebaseOptions.DescriptorMatchSelection`/`ParameterizationDescriptorMatchKey`, with subset/empty/
   unknown/ambiguous tests and `PublicAPI.Unshipped.txt`/ApiCompat updates; no Core/Compiled type exposed.
6. **Site-energy host replacement:** confirmed — remove the internal standalone document/title/factory, keep the
   `siteEnergies` glyph vendored but unconsumed by a tab, move the matrix into the workspace; usage navigation carries
   the section property (`siteEnergies`/`groupSets`) and the docs/tests listed in §1/§8 update.
7. **Fragment import/export scope:** confirmed — export writes the blank-envelope fragment with only selected
   `parameterizations`; export requires selected templates to be structurally valid and not Incompatible, and validates
   the fragment through `ProjectValidationService.Validate`; import validates the whole picked project fragment and
   takes only `parameterizations`, so a full project with an unrelated error in a non-parameterization section is refused
   as a whole (conservative), an invalid template fragment is refused, an empty array is refused, and >64 MiB fragments
   are refused.

Remaining points for the new design review (settled decisions, not deferred scope):

1. **Structural-error build-template dead end (only remaining unrecoverable case):** multi-invalid and mixed-batch
   Delete now recover through the single final-candidate batch operation; with no validation bypass, an Incompatible
   template referenced by a build template still cannot be repaired or deleted in 26A, and §2/§9 explain that
   limitation and point to 26C/external repair. Confirm this qualification is acceptable.
2. **Core/Packages additive footprint and effective cap:** confirm the additive Core batch operation
   `RemoveParameterizationTemplates`, the additive Packages rebase selection option/workspace models/exchange,
   the `ProjectStore` save/autosave existing-cap refusal, and the injected effective `ProjectStoreOptions` cap shared by
   workspace/exchange/store/tests are acceptable within the revised no-model/compiler/schema boundary.
3. **Snapshot invariant wording:** confirmed by round 2 — invariance is claimed only for compiled
   model/signature/stage/model-hash inputs, explicitly excluding `CompilationReport.InputHashes.Simulations`/document
   hash and timings while keeping the build-template-safe model-only snapshot.
