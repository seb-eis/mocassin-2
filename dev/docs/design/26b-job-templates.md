# 26B — Job-template editor, expansion preview, and create-from-simulation wiring

**Slug:** `26b-job-templates`. **Base:** `main` `29c49df3309bb942cf8e8c024f6d5b9c14331f8c` (current `main` is
`6925d3f8e6a1d43b182d3f4895393f8847908e7a`, which merges 19C and leaves spec 26 unchanged; the change branch is synced
before implementation per the workflow). **Extras:** `design-review`. This note is frozen before implementation,
reviewed working-only, and deleted before the merge. It is not a review record. This revision resolves the round-1
design review (`changes-required`) findings F1–F7 and folds the reviewer-confirmed answers to the previous open
questions 1–12 into the decisions below; no implementation was present or added.

This design is the second slice of spec 26: the **job-template authoring surface** over the existing spec-10 job and
supercell library. It adds the GUI master-detail/tree editor for jobs (`JobTemplate` → `JobCollection` → `JobConfig`
with `JobSettings` inheritance, lattice requests, dopings, selection optimizers, seeds, and summaries), the job
expansion preview over the shared Packages expansion/preview path, the lattice/doping preview inside a configuration,
and the completion of the 25C "create job template from this simulation" shortcut. It builds on the existing Core
model (`Mocassin.Core.Model.Jobs`), the Core structural `JOB001`–`JOB020` validation, the Packages supercell/lattice/job
preview services (`SupercellGenerator`, `JobTemplateExpander`, `LatticePreviewService`, `LatticePreviewHost`,
`BuildPreviewBuilder`, `JobTemplateValidationStage`), the 24A/25B2/25C editor framework, and the 26A workspace
composition pattern. It introduces no schema/format change, no model/compiler/solver change, no CLI output change, no
new diagnostic code, no new dependency, and no build-template/build/deploy UI.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md),
[`process/README.md`](../process/README.md), [`workflow.md`](../process/workflow.md), [`reviews.md`](../process/reviews.md),
[`discovery.md`](../process/discovery.md), [`codebase-design.md`](../process/codebase-design.md),
[`tdd.md`](../process/tdd.md), [`gates.md`](../process/gates.md), [`security.md`](../process/security.md),
[`spec 26`](../specifications/spec-26-parameterization-job-templates-and-build-ui.md),
[`spec 10`](../specifications/spec-10-job-templates-and-supercells.md),
[`spec 12`](../specifications/spec-12-build-orchestration-and-cli.md),
[`spec 25`](../specifications/spec-25-model-editors-energy-lattice-simulations.md),
[`spec 24A`](../specifications/spec-24a-model-editors-particles-and-structure.md),
[`spec 24B`](../specifications/spec-24b-model-editors-transitions.md),
[`spec 09`](../specifications/spec-09-parameterization-templates.md),
[`spec 06`](../specifications/spec-06-lattice-and-simulation-models.md),
[`spec 07`](../specifications/spec-07-validation-and-diagnostics.md),
[`spec 28`](../specifications/spec-28-run-monitoring-and-mmcfe-ui.md),
[`data-contracts.md`](../specifications/data-contracts.md), [`spec 26A status`](../specifications/spec-26-parameterization-job-templates-and-build-ui.md),
[`ADR 0020`](../adr/0020-site-energies-are-parameterization-values.md), [`ADR 0013`](../adr/0013-format-compatibility-and-api-versioning.md),
[`ADR 0005`](../adr/0005-statistical-parity-and-rng.md), [`ui-architecture.md`](../development/ui-architecture.md),
[`ui-interaction-contract.md`](../development/ui-interaction-contract.md),
[`ui-visual-contract.md`](../development/ui-visual-contract.md), [`quality-strategy.md`](../specifications/quality-strategy.md),
[`parity-matrix.md`](../specifications/parity-matrix.md), [`diagnostics.md`](../../../docs/reference/diagnostics.md),
[`project-format.md`](../../../docs/reference/project-format.md), and
[`job-templates.md`](../../../docs/user-guide/job-templates.md).

## 1. Change boundary, spec-26 slicing, and sequencing

### Spec-26 slices and this change's boundary

Spec 26 remains three separate merged slices:

- **26A — parameterization workspace (implemented, `29c49df`):** template lifecycle/list, signature compatibility,
  site-energy consolidation, pair/group/frequency editors, completeness/quality, rebase, JSON/CSV exchange.
- **26B — job-template editor (this change, `change/26b-job-templates`):** the `model.jobTemplates` document and tree /
  detail editor; collection/config structural actions; settings inheritance and overrides; lattice, doping, optimizer,
  seed, and summary editing; config lattice/doping preview; job-expansion preview; validation/Problems/navigation/usage/
  inspector/read-only/undo/redo/recovery/refresh; the 25C create-job-template shortcut and navigation; the exact
  26C interface; and no build/deploy UI.
- **26C — build template, build UI, deploy, and remote helpers (deferred):** build-template editor/selection/default;
  build panel (preflight/progress/cancel/log/stage/result/job table/history); package writing/inspection/verify; local
  deploy and folder/script helpers; optional remote SSH/SFTP and SLURM/PBS script helper; the build-action 99,999-job
  guard; GUI-vs-CLI payload-hash acceptance.

Also explicitly deferred: spec 19/20/22/27/28/31; any project schema, manifest, contract, package, state, solver, or CLI
change; any new `JOB`/`PROJ`/other diagnostic code; extension/MMCFE editing (owned by the extension/28 layer); rebuild
or cascade of build templates; automatic template selection for a build; remote deploy or credential storage.

### Decision: one reviewable change with two ordered implementation commits

26B is one reviewable change on `change/26b-job-templates` with two ordered, independently buildable commits:

- **26B1 — Core/Packages editing, recovery, and preview seam:** additive `ProjectEditor.UpdateJobTemplate` /
  `RemoveJobTemplate` / `RemoveJobTemplates` / `RecoverJobTemplates` final-candidate APIs; additive `BuildPreview`
  job-id range and seed fingerprint with default initializers (`0`/`0`/`string.Empty`); the Packages
  `JobTemplateWorkspaceService` (model-only compile, summary/effective counts, settings inheritance hints, full
  expansion preview, owner-aware per-config diagnostic attribution and path remapping, staged config lattice preview,
  `long` advisory package-size estimate) with its internal shared compiled-check helper, tests, and API baselines. No
  App or View changes; CLI output stays unchanged.
- **26B2 — App editor, recovery session, views, wiring, and completion:** the `model.jobTemplates`
  document/descriptor/explorer/command, job-template view models and views (virtualized flat tree-list with hierarchy
  state + node detail forms + expansion preview + config preview + atomic recovery session), the `JobTemplate`
  document factory and view factory, the `JobTemplates` navigation provider (owning `jobTemplate`, `jobCollection`,
  `jobConfig`) plus the `project/{id}/jobTemplates` route, `ModelUsageIndex` edges/navigability, Problems/inspector/
  read-only/undo/refresh, the `jobTemplates` icon, the 25C create-job-template shell navigation via the existing
  `NavigationRequested` seam and post-save-limitation removal, app composition, headless tests, visual baselines, and
  the documentation/status updates above.

The ordered cut exists because the Core/Packages seam is testable without any UI and the UI must not re-derive preview
counts, inheritance precedence, seed derivation, or diagnostic remapping. It is not split into two merged changes: both
commits serve one editor and share one service, tree, selection, selection/preview contract, and acceptance suite; a
merge after 26B1 would add a public service with no consumer, and a merge after 26B2 without 26B1 would force the
preview semantics into view models. The owner/reviewer may request two merged changes using the same 26B1/26B2 cut.

### Decision: exact 26C interface and inert UI boundary

The 26C boundary is explicit and testable:

1. **Build shortcut seam.** The job-template editor exposes one build request action (`Build this template`) backed by
   an app-internal `IBuildTemplateShortcut` seam: `bool IsAvailable`, `Task<bool> RequestAsync(JobTemplateId templateId)`.
   In 26B the default `UnavailableBuildTemplateShortcut` is registered; the button is **visible but disabled** in the
   job-expansion preview with the text "Package building arrives with build templates and the build panel in spec 26C."
   and an accessible name/help stating the same. Clicking/forced invocation performs no navigation, no project
   mutation, and creates no undo entry. 26C registers a real implementation that opens the build panel/build-template
   flow with the selected `JobTemplateId`; no 26B editor edits are required for that seam. 26C may not promote the 26B
   advisory package-size estimate into preflight or the CLI contract without an owner/data-contracts contract decision.
2. **Build-template usage.** `ModelUsageIndex` adds the `BuildTemplate → JobTemplate` edge (blocking, not navigable in
   26B because the build-template editor is 26C). Deleting a job template referenced by a build template is blocked in
   the editor and names the build template(s); Core `ProjectValidator` independently rejects the dangling
   `buildTemplate.jobTemplateId` reference (`PROJ010`). 26C makes that usage entry navigable and owns build-template
   editing/deletion.
3. **Selection/navigation reuse.** 26B exposes the `jobTemplate/{templateId}` navigation path and the
   `JobTemplateEditorViewModel.RequestSelection`/node-selection API so 26C can open the editor from a build template or
   build result; 26B adds no build-template selector, default marker, output name, preflight, progress, deploy, or job
   table UI.
4. **Shared preview library reuse.** 26C consumes `JobTemplateWorkspaceService`, `BuildPreview` (including the new
   `FirstJobId`/`LastJobId`/`SeedFingerprint`), and the shared `ILatticePreviewService`/`BuildPreviewBuilder`; the 26B
   editor never adds a second expansion/count/seed path. The advisory package-size estimate stays outside the CLI
   `build-v1` contract until 26C decides the preflight contract.
5. **No other inert 26B UI.** Everything else added by 26B is live and tested; only `Build this template` is deliberately
   unavailable until 26C. There is no placeholder build-template field, disabled deploy action, or fake build history.

### Planned paths

- Core: `src/dotnet/Mocassin.Core/Editing/ProjectEditor.Jobs.cs` (add `UpdateJobTemplate`, `RemoveJobTemplate`,
  `RemoveJobTemplates`, `RecoverJobTemplates`), `PublicAPI.Unshipped.txt`. No change to model records,
  `JobTemplateValidator`, `JobTemplateCanonicalizer`, `ProjectValidator`, `JobDiagnosticCodes`, JSON, schema, or
  contracts.
- Packages:
  - `src/dotnet/Mocassin.Packages/Jobs/Preview/JobTemplateWorkspaceService.cs` and `JobTemplateWorkspaceModels.cs`
    (compile, summary/counts, settings hints, full preview with owner-aware diagnostics, config preview remap,
    `long` advisory estimate);
  - `src/dotnet/Mocassin.Packages/Jobs/Preview/JobTemplateCompiledChecks.cs` (internal shared compiled-bound check
    and owner-attribution helper used by `JobTemplateValidationStage` and `JobTemplateWorkspaceService`, preserving
    the stage's public flat behavior and paths);
  - `src/dotnet/Mocassin.Packages/Jobs/JobSeedFingerprint.cs` (internal helper used by preview builder/service);
  - `src/dotnet/Mocassin.Packages/Build/BuildPreview.cs` (additive init properties `FirstJobId { get; init; }`,
    `LastJobId { get; init; }`, `SeedFingerprint { get; init; } = string.Empty`) and
    `Build/Internal/BuildPreviewBuilder.cs` (fill them from selected descriptors);
  - `PublicAPI.Unshipped.txt`.
- App view models:
  - `src/dotnet/Mocassin.App.ViewModels/Editors/JobTemplates/`:
    `JobTemplateEditorViewModel.cs` (+ `Tree`, `Actions`, `Compile`, `Preview`, `Navigation`, `Refresh`, `Recovery`
    partials), `JobTemplateEditorViewModelFactory.cs`, `JobTemplateEditBuilder.cs` (pure candidate builder for
    structural actions, forms, duplicate/repair batches), `JobTemplateNodeRef.cs`,
    `JobTemplateTreeNodeViewModel.cs`, `JobTemplateTemplateDetailViewModel.cs`,
    `JobTemplateCollectionDetailViewModel.cs`, `JobTemplateConfigDetailViewModel.cs`,
    `JobTemplateSettingsFormViewModel.cs`, `JobTemplateOptimizerRowViewModel.cs`, `JobTemplateDopingRowViewModel.cs`,
    `JobTemplateExpansionPreviewViewModel.cs`, `JobTemplateRecoverySession.cs` (staged multi-template repair/removal
    overlay), `IJobTemplatePreviewSource.cs`, `JobTemplatePreviewSource.cs`, `IBuildTemplateShortcut.cs`,
    `UnavailableBuildTemplateShortcut.cs`;
  - `Editors/ModelEditorDomains.cs` (`JobTemplate`, `JobCollection`, `JobConfig`, `JobTemplatesEditor`,
    `AllJobTemplates`, additive `All`), `Documents/DocumentKinds.cs` (`ModelJobTemplates`),
    `Documents/JobTemplateEditorDocumentViewModel.cs`,
    `Editors/Navigation/ModelEditorDocumentViewModelFactory.cs` (special-case the job-template document),
    `Editors/Navigation/JobTemplateNavigationTargetProvider.cs`,
    `Editors/Navigation/IProjectNavigationRouteHandler.cs` and `Editors/Navigation/JobTemplateProjectRouteHandler.cs`
    (the `project/{projectId}/jobTemplates` route composed into `ProjectNavigationTargetProvider`),
    `Editors/Navigation/ProjectNavigationTargetProvider.cs` (optional composed project-property route handlers),
    `Editors/Usage/ModelUsageKind.cs` docs, `Editors/ModelUsageIndex.cs`, `Editors/ModelObjectRef.cs` (usage path
    helpers), `Icons/IconKeys.cs`;
  - `Editors/Simulations/SimulationDetailViewModel.Preview.cs`, `SimulationPreviewViewModel.cs`,
    `SimulationDetailViewModel.cs` and `SimulationEditorViewModel.cs` (only as needed to surface the existing
    `ModelEditorViewModel.RequestNavigation`/`NavigationRequested` shell navigation after create; no
    `INavigationService` injection); `Dialogs/` unchanged.
- App views:
  - `src/dotnet/Mocassin.App.Views/Editors/JobTemplates/JobTemplateEditorDocumentView.axaml(.cs)` (tree card, 4 px
    splitter, detail card, shared toolbar/banners/card rhythm) and detail/section views:
    `JobTemplateTemplateDetailView`, `JobTemplateCollectionDetailView`, `JobTemplateConfigDetailView`,
    `JobTemplateExpansionPreviewView`, `JobTemplateSettingsFormView`, `JobTemplateRecoveryBannerView` (views bind
    child view models through `ViewLocator`);
  - `Icons/Icons.axaml`, `Icons/IconsProvenance.md`, and `NOTICE.md` if required by the icon provenance row for the new
    `jobTemplates` glyph (`clipboard-text`).
- App composition:
  - `src/dotnet/Mocassin.App/Composition/AppServiceRegistration.cs` (register `JobTemplateWorkspaceService`,
    `IJobTemplatePreviewSource`, `IBuildTemplateShortcut` → `UnavailableBuildTemplateShortcut`, the editor factory,
    the job-template navigation provider, the project-property route handler, explorer root, command registrar; reuse
    the singleton `ILatticePreviewService`/`LatticePreviewHost`/`ModelStatisticsService`/`IProjectModelHasher`);
  - `src/dotnet/Mocassin.App/AppHost.cs` only if the new command registrar/explorer provider registration needs the
    existing enumerable registration (follow the existing explicit registrations).
- Tests and docs: §6 and §8 below.
- No production changes to `Mocassin.Cli`, `Mocassin.Compilation`, `Mocassin.Contracts`, `contracts/**`,
  `data-contracts.md`, project schema/fixtures, `.msl`/`.mcs`, or Rust/Python.

## 2. Domain/data and operation contracts

### Reused model and canonical rules

The GUI edits the existing project-resident records without a schema or field change:

- `JobTemplate(JobTemplateId Id, string Name)` with `Collections: ImmutableArray<JobCollection>?`
  (canonicalizer omits empty/null collections; Core `JOB001` requires at least one collection).
- `JobCollection(JobCollectionId Id, Name, SimulationId, BaseSettings?, JobCountPerConfig?, RngSeed?, Optimizers?,
  Configs?)` (authored order is expansion order; Core `JOB003` requires at least one configuration; `JOB002` requires
  an existing simulation; `JOB008` bounds effective count `1..1000`; `JOB020` caps).
- `JobConfig(JobConfigId Id, Name, LatticeRequest Lattice, JobSettings? Overrides, ImmutableArray<DopingValue>? Dopings)`
  (authored order is expansion order; `JOB004` bounds each cell `1..256`; canonicalizer sorts dopings by model doping
  priority then `DopingId`; `JOB006`/`JOB017` validate doping identity/duplicates; `JOB005` validates fraction
  `[0,1]`).
- `JobSettings` nullable overrides: `null` inherits, an explicit numeric `0`, `Flags = None`, or explicit instruction
  value is a real override; `Extensions = []` replaces inherited extensions with an empty list. The editor exposes the
  fields for the selected collection's simulation kind plus common fields; kind-mismatched loaded fields remain visible
  in a repair card and are never silently dropped.
- `SelectionOptimizer(CellSiteId SiteId, ParticleId ParticleId)` removes a KMC start option; site must be stable and
  the particle allowed at that site (`JOB009`), duplicates are `JOB017`.
- IDs: new user-created objects use the existing typed `New()` UUIDv7 constructors (`JobTemplateId.New()`,
  `JobCollectionId.New()`, `JobConfigId.New()`); existing IDs are stable across edits and undo/redo.
- Canonicalization stays owned by Core (`JobTemplateCanonicalizer`, `ProjectJson`): templates sort by `JobTemplateId`,
  collections/configs/optimizers keep authored order, dopings sort by resolved model priority then ID, extensions sort
  by ID, empty collection/config/doping arrays omit, empty collection seed and empty instruction become `null`.
  The editor builds candidates that already follow those rules and never re-implements serialization; `ProjectEditor`
  validates and hashes the candidate.

### Fidelity to the existing Core/Packages inheritance and settings rules

- Inheritance order is simulation defaults → collection `BaseSettings` → config `Overrides` → duplicate job (seed
  only). The completed preview resolves settings through the existing `JobSettingsResolver.Resolve` on the compiled
  simulation; the inherited-value hints in the forms use the new Packages `ResolveSettingsHints` helper (authored
  simulation + base + override, no compiled model), so the hint and the build path share the same field precedence.
- Settings field rules mirror `JobSettingsValidator`/spec 10 without inventing new codes or ranges:
  - common: `temperatureK` (finite `0.1..10000`), `targetMcsp` (`1..1,000,000`), `writeOutCount` (`0..1000`),
    `timeLimitSeconds` (`>0` when present), `minSuccessRate` (finite `0..int.MaxValue`, explicit `0` is a real
    override for job templates and is **not** canonicalized to `null`), `flags` (only authored bits; a nullable
    override with an explicit `None` is distinguishable from inherit), `instruction` (multiline; empty becomes `null`;
    an empty string cannot override a non-null inherited instruction in v1 — displayed as a documented limitation in
    the inherited hint);
  - KMC-only: `preRunMcsp` (`0..1,000,000`), `electricFieldModulusVm` (finite `>=0`), `electricFieldDirection`
    (three finite components; presets `[100]`/`[010]`/`[001]`/`[110]`/`[111]` and custom like 25C),
    `normalizationEnergyEv` (finite `>=0`; explicit `0` is preserved as an override), `maxAttemptFrequencyHz`
    (finite `>0`);
  - MMC-only: `breakTolerance` (`0..1`), `breakSampleLengthMcsp` (`0..100,000`),
    `breakSampleIntervalMcsp` (`1..1000`), `resultSampleMcsp` (`0..1,000,000`);
  - `extensions`: read-only in 26B (no extension/MMCFE schema editor; concrete schema belongs to specs 19/27/28).
    A loaded extension list is preserved verbatim (including an explicit empty list) on every editor commit; an
    extension count/inheritance summary is shown, `JOB018` diagnostics are shown inline, and a staged **Clear
    extensions** repair sets that layer's `Extensions` to `null` (inherit) when invalid. No extension content is
    invented or regenerated.
- Explicit null vs zero canonicalization agreement is pinned by tests: the form maps blank text to `null`, keeps a
  typed `0` as `0` for job overrides, keeps a checked flags override with no bits as `Flags.None`, maps empty
  instruction/collection seed to `null`, and preserves loaded `Extensions`.
- `JobCountPerConfig` blank → `null` (inherit `Simulation.JobCount`); a typed value must parse as an integer
  `1..1000`; effective count is shown from the shared Packages summary/preview, never recomputed in the UI.
- `RngSeed`: blank/empty → `null` (inherit simulation/project seed); any non-empty text is accepted; the editor does
  not add a length cap because Core does not validate one for collection seeds (no new code). The inherited seed
  source is shown from the shared helper (`collection` / `simulation` / `project`). No build or editor action ever
  creates or persists a random seed.

### Additive Core API

Additive public operations in `Mocassin.Core.Editing.ProjectEditor` (with `Mocassin.Core/PublicAPI.Unshipped.txt`):

- `UpdateJobTemplate(Project, JobTemplate)`: rejects an unknown template ID through the existing `Unknown` result
  (`PROJ010`), replaces the template with the candidate, and runs the normal `ProjectEditor.Apply` candidate
  validation/hash check. A same-value candidate returns no change (no undo entry). Core validation remains authoritative
  for `JOB` structural rules, duplicate IDs, the template cap, unknown simulation/doping/optimizer references, and
  `PROJ020` empty template name.
- `RemoveJobTemplate(Project, JobTemplateId)`: rejects an unknown ID; removes only the addressed template and validates
  the candidate. A dangling `BuildTemplate.JobTemplateId` is rejected by the existing `ProjectValidator` reference
  check; the editor additionally pre-checks through `ModelUsageIndex` and blocks before calling Core so the refusal
  names the build template and leaves undo untouched.
- `RemoveJobTemplates(Project, ImmutableArray<JobTemplateId>)`: final-candidate batch removal mirroring 26A's
  `RemoveParameterizationTemplates`. Throws `ArgumentException` for an empty/default or duplicate-ID array (a
  programmer error, as in 26A); returns `Unknown` (`PROJ010`) for any missing ID without mutating; otherwise removes all
  addressed templates in one `Apply` candidate named `"Remove job templates"`, so a single validation and one undo
  entry cover the batch. A residual error anywhere in the candidate (including another invalid template, a dangling
  `BuildTemplate` reference, or an unrelated model/parameterization/build-template error) rejects the whole batch with
  the Core diagnostics and no change.
- `RecoverJobTemplates(Project, ImmutableArray<JobTemplate> updatedTemplates,
  ImmutableArray<JobTemplateId> removedTemplateIds)`: final-candidate atomic repair/removal for the recovery session.
  Requires at least one update or removal; updated and removed arrays may individually be default/empty; duplicate
  update IDs or duplicate removal IDs throw `ArgumentException`; an ID present in both arrays, an unknown update ID, or
  an unknown removal ID returns `Unknown`/invalid (`PROJ010`/`PROJ020` path as appropriate) without mutating. The
  mutation replaces each updated template in its existing position (authored array order preserved) and removes every
  removed ID, then runs one `Apply(..., "Recover job templates", ...)` over the final candidate. It does **not**
  bypass `ProjectValidator`: it succeeds only when the final candidate has no error diagnostics, returns one change/one
  undo entry, and rejects with the residual diagnostics and no change otherwise.

No `JobTemplate` model/validator/canonicalizer/schema change is needed. All collection/config operations (add,
remove, duplicate, reorder, rename, settings/override edit, lattice/doping/optimizer/seed edit) are represented as a
whole-template candidate built by the app-side `JobTemplateEditBuilder` and committed by one `UpdateJobTemplate` or
`AddJobTemplate` through `ProjectEditCoordinator.Apply`; normal batch deletion uses `RemoveJobTemplates`; the
recovery session uses `RecoverJobTemplates` (a whole-template update for every changed template plus removal of every
removed template in one candidate). This gives the required one-edit/one-undo semantics, keeps Core's validation as the
single authority, and avoids a large per-field public editor API. Tests assert local pre-checks agree with Core
rejection (`JOB001`–`JOB020`/`PROJ020`/`PROJ010`).

### Structural, identity, uniqueness, and delete contracts

| Operation | Identity/name rules | Commit/undo | Blocking/pre-check |
| --- | --- | --- | --- |
| New template | New `JobTemplateId.New()`, collection `JobCollectionId.New()`, config `JobConfigId.New()`; generated unique template name `Job template`, `Job template 2`, … (case-insensitive); collection/config names `Default`; requires an existing simulation; default config lattice `10×10×10`; no base/override settings, seed, dopings, or optimizers | One `AddJobTemplate`, one undo; uncommitted form is local until Apply; Revert/Cancel changes nothing | Apply disabled without a simulation, in read-only, or when the current project already has structural errors (candidate would fail Core); no template is created from an uncommitted simulation form |
| New collection | New `JobCollectionId.New()`, new `JobConfigId.New()`; unique collection name (`Collection`, `Collection 2`, …) and config `Default`; requires existing simulation; default config lattice `10×10×10` | One `UpdateJobTemplate`, one undo; uncommitted form local until Apply | Must include the initial config (a collection without configs is `JOB003`); no empty intermediate commit |
| New config | New `JobConfigId.New()`; unique config name (`Config 1`, `Config 2`, …) within the collection; default lattice `10×10×10`; no overrides/dopings | One `UpdateJobTemplate`, one undo; appended at the end of the collection's configs; selects it | Collection cap (`JOB020`) and Core validation; no empty template/collection state |
| Duplicate template | New template ID and fresh IDs for every collection and config; copied names preserve validity within the new template; template name `<name> copy`, `<name> copy 2`, … (case-insensitive unique) | One `AddJobTemplate`, one undo; selects the copy | Same project-validity gate as add; deep copy preserves settings/optimizers/seeds/dopings/lattice/overrides/extensions |
| Duplicate collection | New collection ID and new config IDs; unique collection name `<name> copy`, `<name> copy 2`, … within the template; config names preserved (unique in the copied collection); copied base settings/job count/seed/optimizers/config values | One `UpdateJobTemplate`, one undo; inserted immediately after the source (authored order/job IDs change); selects the copy | Collection/config caps and Core validation; preserves authored config order |
| Duplicate config | New config ID; unique config name `<name> copy`, `<name> copy 2`, … within the collection; copied overrides/lattice/dopings | One `UpdateJobTemplate`, one undo; inserted immediately after the source; selects the copy | Config cap and Core validation; doping duplicate references are already unique |
| Rename template/collection/config | Template name must be non-empty (`PROJ020`); collection/config names must be non-empty and unique case-insensitively within template/collection (`JOB007`); template names are not required to be project-unique by Core, so rename allows duplicates while add/duplicate generate unique names; IDs unchanged | Template root/collection/config detail form Apply, one `UpdateJobTemplate`, one undo per Apply | Inline empty/duplicate error before commit and Core agreement; read-only disables |
| Move collection up/down | Swap adjacent sibling collections; names/IDs unchanged | One `UpdateJobTemplate`, one undo; selection follows the moved node; expansion order and job IDs change | Disabled at ends/read-only; no template reorder (templates are canonical sorted by ID and have no move action) |
| Move config up/down | Swap adjacent sibling configs; names/IDs unchanged | One `UpdateJobTemplate`, one undo; selection follows the moved node | Disabled at ends/read-only |
| Remove config | Per-node confirmation through the shared pending-removal card | One `UpdateJobTemplate`, one undo; selects the previous/next surviving sibling | Last config in a collection is blocked locally with `JOB003` explanation; Core rejects the candidate too |
| Remove collection | Per-node confirmation through the shared pending-removal card | One `UpdateJobTemplate`, one undo; selects next surviving collection/template or empty state | Last collection in a template is blocked locally with `JOB001`; Core rejects too; no cascade into other objects |
| Remove template | Per-node confirmation through the shared pending-removal card | One `RemoveJobTemplate`, one undo; selects the next template or empty state | Blocked when any `BuildTemplate` references it (usage pre-check + Core `PROJ010`); names the build template(s); no cascade |
| Settings/override/lattice/doping/seed/optimizer edit | Node detail form stages all values; IDs unchanged | One `UpdateJobTemplate` per Apply, one undo; Revert restores committed values; same-value Apply no-ops | Local field/key checks mirror `JobSettingsValidator`/`JobTemplateValidator`; Core authoritative; no partial commit |

- **One-edit/one-undo semantics.** In the normal (structurally valid job-template) state, structural tree actions
  commit immediately as one undo entry and each node detail form is staged and commits its whole node as one undo entry
  on **Apply**, with **Revert** restoring the last committed node and no undo entry. In recovery mode (§2, "Loaded-invalid
  recovery") tree and
  form changes stage in the recovery overlay and one **Apply recovery** commits every staged update/removal together
  as one final-candidate undo entry; Revert/Discard changes nothing. A rejected/read-only/same-value commit changes
  nothing. The dirty marker and save point stay owned by `ProjectDocument`.
- **Name generation** uses the same case-insensitive suffix algorithm across template/collection/config; duplicate
  names generated by the editor are therefore always accepted by Core, and hand-edited duplicates are blocked inline
  and by Core.

### Loaded-invalid recovery: atomic repair and batch removal

A loaded project may contain structurally invalid job templates (one template with errors in several nodes, or
several invalid templates), including a template referenced by a `BuildTemplate`, or another structural error
elsewhere in the project. Because `ProjectEditor.Apply` validates the whole candidate, per-node commits and
single-template updates/deletes cannot clear an invalid project when more than one error exists. The editor therefore
has an explicit **Recovery session** mirroring 26A's final-candidate/batch recovery, plus honest blocked behavior for
errors outside its ownership:

- **Trigger and overlay.** When the current shared structural validation snapshot contains any error whose path
  belongs to the job-template domains (`jobTemplate`, `jobCollection`, `jobConfig`, including `PROJ020` empty template
  name) or a structural `JOB` diagnostic, the editor enters recovery mode and shows a persistent banner naming the
  invalid job template(s) and error count. All tree structural actions and node form Applies in recovery mode mutate an
  immutable in-memory `Project` overlay (`JobTemplateRecoverySession`) rather than calling the coordinator; the tree,
  expansion, selection, forms, diagnostics preview, and node badges project the overlay + current shared diagnostics
  for the overlay candidate (local structural check via the same `ProjectValidator.Validate` through the session;
  no coordinator write, dirty state, or undo entry). Compile/preview is disabled in recovery mode with "Apply recovery
  to preview." Staged changes can span multiple nodes and multiple templates: rename/settings/overrides/lattice/dopings/
  optimizers/seeds, add collection/config to fix `JOB001`/`JOB003`, duplicate/move, remove nodes/collections/templates,
  and build-template-referenced delete attempts (blocked with the build template named). New **template** add/duplicate
  is disabled in recovery mode because it cannot clear existing errors; adding children to an existing invalid template
  is allowed in the overlay.
- **Atomic commit.** **Apply recovery** computes `updates` = every overlay template whose value differs from the
  committed project and `removed` = every committed template ID absent from the overlay, and calls
  `Coordinator.Apply("Recover job templates", (editor, project) => editor.RecoverJobTemplates(project, updates, removed))`.
  Core validates the **final candidate** once. On acceptance the project/undo/save point change in one undo entry;
  recovery mode exits when the validation coordinator no longer reports job-template structural errors, and the
  normal editor/preview resumes. On rejection (a residual job-template error, another invalid template, a dangling
  build-template reference, or an unrelated structural error) the project and undo are unchanged, the staged overlay
  and selection remain, and the Core diagnostics are shown inline/by node and in the recovery banner. **Discard
  recovery** drops the overlay. **Stage removal of all invalid unreferenced templates** is a convenience action that
  stages removal of every currently invalid template not referenced by a build template; it is a batch removal (empty
  `updates`, non-empty `removed`) and commits through the same `RecoverJobTemplates`/`RemoveJobTemplates` final
  candidate, naming any excluded build-template-referenced template. `RemoveJobTemplates` is also the API for a direct
  multi-template batch deletion when no edits are staged.
- **Coverage of cases:**
  - *One template with errors in several nodes (the only error source):* the recovery overlay stages all node fixes
    and/or removes the template; one final-candidate commit succeeds even though no individual node fix would.
  - *Several invalid templates:* the overlay stages all needed fixes/removals across them; **Apply recovery** commits
    them together. If only removals are needed, **Stage removal of all invalid unreferenced templates** +
    **Apply recovery**/`RemoveJobTemplates` clears all in one undo. No single-template operation is relied on for
    multi-invalid recovery.
  - *Build-template-referenced invalid template:* deletion remains **blocked** in 26B (usage pre-check + Core
    `PROJ010`; the build template is named because build-template editing/deletion is 26C). Repair is reachable: the
    template can be edited across all its nodes in the overlay while keeping the build-template reference valid; once
    its errors (and any other staged errors) are fixed, `RecoverJobTemplates` accepts the update. If the user's only
    desired action is deletion, the honest 26B path is repair or wait for 26C; the UI states this.
  - *Unrelated structural error elsewhere in the project* (model/structure/parameterization/build-template/SIM/`PROJ`
    error outside the job-template domains, including a build-template error or duplicate-ID/null-element project
    error): **all** job-template commits (normal edits and recovery) are rejected by Core while it remains, because
    Core validates the whole project. The recovery banner names the blocker domain/codes from the current validation
    snapshot and points to Problems/the owning editor; 26B does not repair model/parameterization/build-template
    errors or bypass validation. If the unrelated error is a `BuildTemplate` error (for example a dangling
    `jobTemplateId`), 26B states that 26C owns its repair; repair of a referenced job template alone cannot be
    committed until that error is gone. Malformed JSON is rejected at load and never reaches this editor. Project-level
    duplicate IDs or null elements are reported in Problems and are not job-template repair targets (no invented
    auto-repair).
- **26A precedent reconciliation.** 26A gates mutations while structural errors exist and uses batch
  `RemoveParameterizationTemplates` as recovery, with single-template value edits blocked for `Incompatible`
  templates; its multi-invalid tests prove batch removal and residual-error rejection. 26B uses the same
  final-candidate validation and batch-removal idea, and adds `RecoverJobTemplates` because a job template is a
  multi-node tree whose `JOB` errors can span nodes and because build-template-referenced invalid job templates need a
  repair path. Both slices agree that Core validation is never bypassed, residual/unrelated errors reject with no
  change, and repair/delete is not claimed for errors owned by other domains or by 26C. 26A's single-invalid recovery
  remains delete-only for incompatible templates; 26B's stronger repair path is additive and explicitly scoped.
- **Undo semantics after recovery.** Undoing the recovery commit restores the previously loaded invalid project
  (Core's `ProjectDocument` undo stack is content-based); the editor re-enters recovery mode from that snapshot and
  re-reports the diagnostics. This is honest and pinned by a test; saving/export remains the normal store path.

### New-template form and identity flow

To avoid a `JOB001`/`JOB003` invalid intermediate state and model-background surprises:

- **New template** opens an uncommitted detail form (like the 25C new-simulation form): template name (prefilled with
  the unique generated name), simulation picker listing only existing KMC/MMC simulations with a visible kind badge,
  initial collection name fixed `Default`, initial config name fixed `Default`, and lattice A/B/C (default `10×10×10`,
  explicit visible fields). Apply creates one complete valid template (`AddJobTemplate`) and selects the new template
  root (collection expanded, config visible); Revert/Cancel discards the form. If the project has no simulations the
  form shows an empty-state explanation with an "Open Simulations" link and Apply stays disabled; no simulation is
  fabricated. The user edits the collection base settings/seed/optimizers and config overrides/dopings after creation
  in their node forms (another undo per Apply).
- **New collection** opens an uncommitted collection form (unique name, simulation picker, initial config name
  `Default`, lattice A/B/C `10×10×10`) and commits the collection plus its initial config in one edit. **New config**
  appends a valid config immediately (unique name, default `10×10×10` lattice, no dopings/overrides) in one undo and
  selects/focuses it for editing.
- No form reads compiled-model state to seed a value; all defaults are the documented `10×10×10`/empty-inherit values,
  visible in the form before Apply.

## 3. Editor UX, layout, and behaviours

### Document, descriptor, explorer, command, icon

- `DocumentKinds.ModelJobTemplates = "model.jobTemplates"`.
- `ModelEditorDomains` gains `JobTemplate = "jobTemplate"`, `JobCollection = "jobCollection"`,
  `JobConfig = "jobConfig"` (the existing diagnostic domains), descriptor `JobTemplatesEditor`:
  - domain `jobTemplate`, document kind `model.jobTemplates`, title **Job templates**, object noun
    `job template`, empty message "No job templates yet — add a KMC or MMC job template that selects a simulation and a
    supercell.", shape master-detail/tree documented below;
  - icon key `jobTemplates` (new glyph `clipboard-text` vendored under the existing Phosphor provenance rules and
    checksum table); description "Define job collections, configurations, overrides, dopings, optimizers, seeds, and
    preview job expansion.".
- `ModelEditorDomains.AllJobTemplates` contains only this descriptor; `All` concatenates it for lookup. The explorer
  gets one new root **Job templates** (key `jobTemplates`, icon `jobTemplates`) with the single child **Job
  templates** (key `model.jobTemplate`); the generic explorer provider/command registrar claim the descriptor set. The
  new command id is `model.open.jobTemplate` (title "Job templates", menu Model, description from the descriptor),
  registered by its own `ModelEditorCommandRegistrar` so existing descriptor sets keep disjoint domain ownership.
- `ModelEditorNavigationTargetProvider` is not used for the job domains because one document owns three diagnostic
  domains. A new `JobTemplateNavigationTargetProvider` claims exactly `jobTemplate`, `jobCollection`, `jobConfig`;
  `CreateAsync` resolves the single Job-templates factory, opens/reuses the document, and delegates `TryNavigate`.
  `JobTemplateEditorDocumentViewModel : ModelEditorDocumentViewModel` is created by the document-view-model factory
  for `model.jobTemplates`; `JobTemplateEditorDocumentView` renders the tree/detail document. The `project` domain
  stays owned by `ProjectNavigationTargetProvider`; it composes `JobTemplateProjectRouteHandler` for
  `project/{projectId}/jobTemplates` so the `project` domain has one provider while the template-cap `JOB020` opens the
  job-template editor (§5).

### Layout (shared card rhythm, tree/detail split)

- The document uses the model-editor card language: uniform 4 px outer inset, 4 px inter-card gap, toolbar card with
  the validation summary/Show usages/Open Problems and template-level actions (**New template**, **Compile model**/
  **Cancel**, compile status), conditional usage/read-only/pending-remove banners, then the body.
- Body: **left tree card** (default 0.42 share, 280 px minimum) and **right detail card** (0.58 share), separated by the
  standard focusable 4 px `EditorSplitter` (`EditorFraction` behavior, keyboard-resizable, `Home`/`End`/`Tab` path).
  No new splitter except this shared one; no second fixed width beside a star track; no `DataGrid`/`TreeDataGrid`/
  third-party grid.
- The left card is a **virtualized flat tree-list** over the visible nodes, using the shared selection-surface
  contract:
  - Nodes: template roots, collection children, config children; indentation 16 px per depth; each row carries a
    type glyph/label (`Template`, `Collection`, `Configuration`), the name, a secondary detail (simulation kind/name,
    effective job count, lattice/positions summary; config rows show doping count), and a text status/severity badge
    (`Error`/`Warning`). Status is always text/glyph plus word, never colour-only. Because the selection surface is a
    `ListBox` (no native `TreeItem` role), every row's accessible name explicitly carries the hierarchy: node kind,
    name, **depth** (for example "depth 1"), parent kind/name, and **expanded/collapsed state** for expandable nodes
    (for example "Collection T773, depth 1 of Template Ceria sweep, expanded"), and its HelpText names expand/collapse
    and depth; the accessible root/list name identifies the flat tree-list. A summary line above the list announces
    the expanded/collapsed counts and the selected node's full hierarchy path; tests pin names, state text, and
    keyboard expand/collapse.
  - Expansion state is per template/collection ID, preserved across edits/undo/redo/refresh; templates start expanded
    and collections start collapsed (except the selected path, newly created children, navigation targets, and
    created-from-simulation paths, which auto-expand). Only expanded visible nodes are projected into the list; a
    collapsed collection materializes none of its configs. The visible list stays virtualized by `ListBox`, so even
    1,000 expanded configs realize only viewport rows. The tree is one tab stop; row containers are not tab stops;
    arrows move selection, `Right`/`Left` expand/collapse (or move to child/parent), `Home`/`End` jump,
    `Enter`/double-click selects the node and focuses the detail's first actionable field, `Ctrl+N` runs the
    contextual Add action, `Delete` runs Remove (pending confirmation), `Ctrl+D` duplicates, `Escape` reverts a staged
    detail form (when focus is in the form) or clears pending removal.
  - Under the tree list (one 4 px gap) is the ordered shared action row `Add, Remove, Duplicate, Move up, Move down`
    with contextual labels/help, plus a toolbar **New template** action always available (not a row action) so a
    second template can be created while a collection/config is selected. `Add` creates a child of the selected
    context: no selection/empty → new template; template → new collection; collection/config → new config (config
    adds to its owning collection). `Remove`/`Duplicate` act on the selected node; `Move up`/`Move down` are enabled
    only for collections/configs. Row buttons and the tree share the same `EditableListAction` descriptors and
    context menu.
  - Empty project tree shows the descriptor empty message and a reachable **Add**/**New template** action; no
    selection shows totals (template/collection/config counts, total jobs from summary) and the diagnostic summary in
    the detail/empty card. Read-only shows the shared banner and disables all action-row/toolbar mutations while
    keeping selection, expansion, search/navigation, and inspector.
- The right detail card is one scrollable card (`scroll-gutter-right`) whose content is bound to the selected node's
  detail view model; the selected node kind resolves to its view through `ViewLocator`. The detail header includes
  breadcrumb/type/ID and node severity; the body is the node form/preview below. The toolbar also shows a compact
  template preview strip when a template is selected: total jobs, job-id range, short seed fingerprint (full value in
  the explicit truncated/full-value tooltip and accessible name), warning/error count, compile/preview state, and a
  "Pending apply" indicator when the open detail has uncommitted changes. This keeps counts/warnings visible while
  editing any node; the full Job-expansion preview card lives in the template-root detail.
- At narrow widths (down to the shared ~760 px capture and narrower) the tree/detail splitter stays ≥280 px tree with
  the detail scroll; forms wrap labels/values (label column collapses/wraps rather than clipping); tables scroll
  horizontally inside their card with the standard gutter; toolbar/preview actions wrap without clipping. Visual
  baselines cover light/dark/high-contrast/narrow.

### Template-root detail

- **Overview:** template Name (staged; Apply/Revert), template ID (read-only text), collection count, configuration
  count, total expanded jobs (from the shared summary/preview), build-template usage names/count (read-only, names the
  26C boundary for build-template editing), validation summary.
- **Collection summary list** (read-only/derived compact rows): collection name, simulation kind/name, config count,
  effective jobs, optimizer count, seed source (`collection` / `simulation` / `project`), status; clicking/Enter
  selects the collection node.
- **Job expansion preview card** (below the overview, full detail): see §4. It contains total jobs, job-id range
  (`1–N` or `—`), seed fingerprint (full lowercase hex text; the explicit truncated/full-value tooltip is allowed on
  the value), per-collection and per-configuration counts/ranges, collection optimizer effects and dual-DOF state,
  per-config lattice/positions/charge/neutrality/doping requested-vs-applied rows, warnings/diagnostics (linked to
  nodes/fields), the advisory package-size estimate (labelled), and the disabled-until-26C **Build this template**
  button with its explanation. Preview is read-only, not a tab stop; diagnostics rows are navigable.
- **Compile/preview actions:** explicit **Compile model** (disabled while running) and **Cancel** in the toolbar;
  compile status (not compiled/compiling/compiled/validation or compile failure/model changed) and diagnostics inline.
  Model-only compile can run read-only.

### Collection detail (staged form, Apply/Revert)

Sections in one scrollable form with focusable non-tab-stop section targets (like 25C):

1. **General:** collection Name (staged; uniqueness validated against sibling collections, `JOB007`), ID read-only,
   simulation picker (existing KMC/MMC simulations only; each option shows name + kind; an empty project shows "Open
   Simulations"). Changing to a simulation of another kind updates the visible kind-specific fields and shows an
   inline notice; incompatible loaded settings remain in the **Incompatible overrides (JOB015)** repair card with an
   explicit **Clear incompatible fields** action. Config overrides are not silently changed: the form lists every
   configuration with kind-incompatible overrides, each row naming the config, the offending fields, and an **Open
   config** action that selects that config node, while Apply stays disabled with `JOB015` until the incompatible
   overrides are cleared. Because a staged collection kind change is not committed yet, that list also offers an
   explicit **Clear incompatible overrides in these configurations** action that stages clearing only those
   old-kind override fields in the listed configs (with a confirmation naming the configs/fields); the collection
   Apply then commits the collection change and cleared config overrides together in one `UpdateJobTemplate`/one undo.
   Without that explicit action the user opens each config, clears its overrides, applies it, and then applies the
   collection; there is no deadlock and no silent cascade. The action is unavailable when clearing would leave an
   empty/invalid required field; loaded mismatched fields are shown in the config's own `JOB015` repair card too.
2. **Base settings (inherits simulation):** Temperature (K), Target MCSP, Write-out count, Time limit (s), Minimum
   success rate (MCS/s), Execution flags (an **Override execution flags** toggle: off = `null` inherits, on shows the
   four authored bits; all off while override is on = explicit `Flags.None`), Instruction (multiline; plain Enter
   inserts a newline, `Ctrl+Enter` applies; empty → `null`), and kind-specific KMC fields (pre-run MCSP, normalization
   mode + energy, max attempt frequency, field modulus, fractional direction with presets + derived field preview) or
   MMC fields (break tolerance, sample length, sample interval, result sample) for the selected simulation kind.
   Each optional input uses the shared numeric expression parser with unit labels; blank = inherit, explicit zero is
   preserved. Next to every field an **inherited value** hint shows the resolved value from the simulation (or
   simulation + base for config forms), with `None`/`—` for inherited nulls; hints refresh after the simulation/base
   changes. Extensions appear as a read-only row (`Inherit` / `N configured`) with `JOB018` diagnostics and a staged
   **Clear extensions** repair when present/invalid; no extension content editor. The instruction field's HelpText and
   inherited hint state the v1 limitation that an empty instruction means inherit and cannot override a non-null
   inherited instruction (Core canonicalizes empty to `null`); tests pin the help and behavior.
3. **Job count and seed:** Job count per config (blank inherits `Simulation.JobCount`; integer `1..1000`); optional
   collection RNG seed (blank inherits); effective seed source text; **Duplicate seed** action (below): its exact
   accessible HelpText is "Copy the inherited effective seed text into this collection as an explicit seed; this does
   not generate a random seed." It copies the current effective inherited seed text (collection seed if set, else
   simulation seed, else project master seed) into the staged collection seed field, pinning it explicitly; it is
   disabled with an explanation when the collection already has its own explicit seed, never generates a random value,
   and never writes until Apply. Staged Apply commits the field too.
4. **Selection optimizers:** for KMC collections (MMC shows an informational "MMC ignores selection optimizers" note
   and disables add; loaded optimizers remain visible/removable): a virtualized/row table of `(site, particle)` rows
   with site name/ID, particle name/ID, status, and **Removed start options** (target count/removed count and dual-DOF
   effect populated from the committed preview after Apply, with a "Apply to refresh effects" note while staged).
   Add uses a stable-site picker (direct/reference picker with search when the site count warrants it) and a particle
   picker filtered to the site's particle set (direct drop-down, no search); the row stages; duplicate pairs are
   rejected locally and by `JOB017`; unstable/unknown sites or disallowed particles show `JOB009` and block local
   staging. Remove stages the row removal; all rows commit in the collection Apply (one undo). Loaded invalid optimizer
   references stay visible in a repair list with explicit remove.
5. **Summary:** configuration count, effective job count for this collection (service-computed), share of template
   jobs, estimated variable job-data size (advisory, labelled) and warnings for this collection/for its configs.
   Section layout: one vertical card group; actions Apply/Revert at the top and bottom of the form (safe action on
   initial focus rules); no table beside a star track.

### Configuration detail (staged form, Apply/Revert)

Sections in one scrollable form:

1. **General:** configuration Name (staged; uniqueness within collection, `JOB007`), ID read-only, owning collection
   breadcrumb; lattice A/B/C fields (three numeric inputs, integer `1..256`, default `10×10×10`), read-only **Total
   positions** and **Estimated energy-table memory (advisory)** (the shared `ModelStatistics.EstimatedMemoryBytes`
   value at these cell counts, labelled exactly as in 25C and explicitly the model energy-table estimate, not lattice/
   job/package memory; from the shared statistics service when compiled, else "Compile to preview"; no UI formula), and
   a warning when the supercell exceeds 100,000 positions (`JOB014`) or the hard limit (`JOB004`).
2. **Overrides (blank inherits the collection/base settings):** the same common/KMC/MMC field family and inherited
   hint as collection base settings, showing the inherited resolved value from collection base → simulation; blank =
   inherit, explicit zero/`Flags.None` preserved; kind-mismatch repair card, multiline instruction, read-only
   extensions + clear repair as above. Changing the owning collection's simulation kind surfaces `JOB015` here until
   incompatible overrides are cleared.
3. **Dopings:** a priority-ordered virtualized table of this configuration's configured dopings, ordered by the model
   doping priority then ID (order is canonical and not reorderable here; model priority is edited in the Doping
   editor). Columns: Doping (name/priority, or raw ID with `JOB006` if unknown), Fraction (staged text/expression,
   finite `[0,1]`, blank invalid, invariant formatting), Requested primary, Applied primary, Applied dependent,
   Effective fraction, Charge balance/neutrality contribution, Status/inline warnings. Actions above/under the table
   use the shared row vocabulary `Add, Remove` (doping duplicates are impossible; no Move/Duplicate) in a
   `NestedEditorScope`: **Add** picks an unused existing project doping via a reference picker (direct when small,
   searchable when many) and stages a row with fraction `0` (valid); **Remove** stages removal; loaded duplicate/unknown
   rows show the relevant `JOB006`/`JOB017` error and explicit remove/repair; no silent deletion of a row with an
   invalid fraction. Fractions stage until Apply; the staged config preview (§4) updates the requested/applied rows
   live for the current form values (marked "Pending apply" while uncommitted).
4. **Config preview:** two-column responsive panel (controls/outputs like 25B2) inside this form: request summary
   (lattice A/B/C, dopings/fractions), explicit **Compile model** (if no current compiled handle) / busy progress /
   cancel, and outputs: requested vs applied counts per doping, dependent counts, effective fraction, remaining
   particle populations, total charge before/after, neutrality, charge-balance summary, shared service warnings
   (`JOB010`/`JOB011`/`JOB012`/`JOB014`/`JOB016`/`JOB005`/`JOB006`), and failure diagnostics with no partial result.
   The preview is derived from the staged lattice/fractions against the current project + compiled handle; values are
   never recomputed in the view model.
5. **Duplicate action:** the tree action row duplicates the config; no separate form duplicate button is required.
   Summary card: job count for this config (effective count × 1), job-id range share when previewed, lattice positions,
   warnings.

### Inspector, selection, refresh, read-only, conflicts

- **Inspector:** selected template: name/ID, collection/config counts, total jobs (summary/preview), seed fingerprint
  when previewed, compile/preview state/model signature, build-template usage names/count, validation summary;
  selected collection: simulation name/kind, config count, effective jobs, base override count + seed source,
  optimizer count/effects, validation summary; selected config: owning collection, lattice/positions, doping count and
  requested/applied summary/charge state when previewed, validation summary; empty selection: tree totals + diagnostic
  summary.
- **Selection preservation:** selection by `JobTemplateNodeRef` (kind + GUID) across edits/undo/redo; expansion state
  preserved; selected node removed elsewhere selects nearest surviving sibling/parent or empty; stale navigation target
  returns `false` so the shell reports it. New-node flows select/expand the created node.
- **Own vs foreign edits:** own detail Apply reloads that node without marking a conflict; a foreign edit to the open
  node reloads an unmodified form or marks conflict on a dirty form (Apply keeps the staged value, Revert reloads the
  committed value). A removed open node marks removed/releases the detail and clears the preview for it.
- **Refresh table:**

| Change | Job-template editor response |
| --- | --- |
| Own structural action / node Apply | One coordinator refresh; tree nodes/labels/counts update; selection/expansion preserved; detail reloads committed node; if the model hash is unchanged the compiled handle stays valid and the debounced preview recomputes; otherwise compile is invalidated (normally only model edits change the hash) |
| Undo/redo | Same as own edit; selection by node ref restored when present; forms reload committed values; preview recomputes |
| Foreign template/collection/config edit (JSON reload, import, other editor) | Tree rebuilt preserving expanded IDs and selection; open form conflicts if dirty, otherwise reloads; usage/inspector/preview refresh |
| Model edit (structure/particles/energy/transitions/simulations/model settings) | `IProjectModelHasher.ComputeModel` changes → compiled handle invalidated/cleared, previews cleared, "The model changed — compile to preview again." banner, compile action visible; template edits remain editable; no automatic silent compile |
| Save (`Saved`) | No invalidation/recompute; compiled handle and preview stay current; dirty marker updates via base |
| Reload/recovery `Replaced` | Clear compiled handle/preview and transient state; rebuild tree from the new project; preserve valid selection/expansion only; revalidate; recovery mode re-enters if structural job-template errors remain |
| Recovery overlay staging / Apply recovery | Overlay updates tree/forms/local diagnostics with no coordinator write/undo; Apply recovery commits all staged updates/removals via `RecoverJobTemplates`/`RemoveJobTemplates` in one undo; acceptance exits recovery and restores preview, rejection keeps overlay and shows Core diagnostics |
| Simulation/doping/optimizer reference deleted elsewhere | Existing Core validation reports `JOB002`/`JOB006`/`JOB009`; node/badge/inline diagnostics update; dangling references stay visible for repair; no silent remap |

- **Read-only:** all tree mutations, forms Apply/Revert, compile? (compile permitted read-only like 25C/26A), preview,
  navigation, expansion, inspector, search remain available; compile and preview are allowed; direct forced coordinator
  calls return `ReadOnly` and leave undo/dirty untouched. Shared read-only banner shown.
- **Accessibility and interaction contract:** tree one tab stop, row activation on Enter/double-click, `Home`/`End`/
  arrows/Left/Right, action-row tab path; contextual action row labels/automation names include the object kind; every
  control has an accessible name/role and explicit HelpText metadata; no generic tooltips (only the permitted
  truncated/full-value seed fingerprint/short path hints and diagnostic hints); detail forms use single-line TextBox for
  one value and multiline + `Ctrl+Enter` for instruction; Apply/Revert are the only default/cancel semantics inside the
  form (no ambiguous `IsDefault` buttons; plain Enter in a field does not submit the whole form); nested doping and
  optimizer lists use `NestedEditorScope`; confirmation uses the shared pending-removal card; the checkboxes/combos/
  numeric fields follow the 25C focus/keyboard rules; body and caption typography/density/high-contrast use existing
  tokens only; no literal colours/sizes. Focus requested fields by diagnostic property (below).

## 4. Preview contracts

### One compile session and one shared preview seam

The editor owns one explicit compiled-model session keyed by `IProjectModelHasher.ComputeModel(project)`:

- **Packages `JobTemplateWorkspaceService`** (singleton, consumes the shared singleton `ILatticePreviewService` and
  the existing validation/compiler/statistics services):
  - `Compile(Project project, CancellationToken)` returns the existing opaque `LatticePreviewCompilation` handle by
    validating and compiling a **model-only snapshot** (`project with { Parameterizations = [], JobTemplates = [],
    BuildTemplates = [] }`), matching 26A's template-free compile decision. The model/compiler signature and
    `ProjectHasher.Compute(project)` are invariant to those templates; an unrelated invalid template or
    parameterization therefore does not block compiling the model to preview or repair job templates. Structural or
    compiler errors of the model return a failed handle with diagnostics. Compile never mutates the project.
  - `ResolveSettingsHints(Project, JobCollection, JobConfig?)` returns per-field resolved authored values from
    simulation → collection base → config overrides (with source labels and kind applicability) for the form hints;
    it never applies overrides to the project and never throws for user data.
  - `Describe(Project, JobTemplate)` returns a `JobTemplateSummary`: collection/config counts, per-collection effective
    job count (`JobCountPerConfig ?? simulation.JobCount`) and config allocation, per-config job/lattice summary,
    total jobs, structural diagnostics for the template, and total-job warning/error indicators where the authored
    counts already decide them; it requires no compile and never computes a count in the UI.
  - `TryCreatePreview(Project, LatticePreviewCompilation, JobTemplate, CancellationToken, out diagnostics)` validates
    the selected template, expands/previews all jobs through the shared path, and returns diagnostics that already
    carry the owning config/collection/template path. The public result remains `JobTemplatePreview?` plus ordinary
    `ImmutableArray<Diagnostic>` (no public owned-diagnostic type); ownership is internal to Packages and deterministic:
    - **Shared compiled-check helper (`JobTemplateCompiledChecks`, internal).** Extract the existing per-template
      compiled-bound checks (total jobs `JOB013`/`JOB019`, total positions/cell `JOB004`/`JOB014`, optimizer
      `JOB009`, and per-config `ILatticePreviewService.TryCreatePreview` warnings/errors) into one internal helper used
      by both `JobTemplateValidationStage.Validate` and `JobTemplateWorkspaceService`. The helper returns
      `OwnedJobDiagnostic` entries `(Diagnostic original, JobTemplateId templateId, JobCollectionId? collectionId,
      JobConfigId? configId, JobDiagnosticTarget target)`. The stage projects them back to the existing flat
      diagnostics/paths/messages/order so the public `JobTemplateValidationStage` and CLI validation behavior are
      unchanged. The workspace service projects the same entries with paths remapped:
      `JOB013`/`JOB019` → `jobTemplate/{templateId}/collections`; `JOB004`/`JOB014` →
      `jobConfig/{configId}/lattice`; `JOB009` → `jobCollection/{collectionId}/selectionOptimizers`; every diagnostic
      returned from the per-config `TryCreatePreview` call is attributed to that call's `configId` (never parsed from
      the message or doping id) and its path is remapped by the original preview-path suffix:
      `project/{projectId}/latticePreview/lattice` → `jobConfig/{configId}/lattice`,
      `project/{projectId}/latticePreview/dopings` → `jobConfig/{configId}/dopings`; if a preview diagnostic has an
      unexpected/absent path, fall back deterministically by code (`JOB004`/`JOB014` → `lattice`; `JOB005`/`JOB006`/
      `JOB010`/`JOB011`/`JOB012`/`JOB016` → `dopings`; otherwise the config general path `jobConfig/{configId}`).
      The preview cache still stores canonical preview-path diagnostics; remapping copies each diagnostic after cache
      lookup and never mutates the cache, key, or generator. Duplicate doping IDs across configs are unambiguous
      because each preview call has its own owner context: two configs sharing a doping ID each get a diagnostic with
      their own `jobConfig/{configId}/dopings` path; `JOB016` (no doping identity in its message) is attributed to the
      config whose preview call produced it.
    - **Gate/filter order (explicit).** (1) Recovery mode or no successful compiled handle → no preview call. (2)
      Structural gate: validate the isolated snapshot `project with { Parameterizations = [], JobTemplates =
      [selectedTemplate], BuildTemplates = [] }` through `ProjectValidator.Validate` and keep only diagnostics whose
      path **domain** is `jobTemplate`, `jobCollection`, or `jobConfig` **and** whose owner belongs to the selected
      template (template id match, or collection/config id resolves in the selected template; `jobTemplate/Guid.Empty`
      document-level entries are not attributable to one template and stay in shared Problems). This is a path-domain/
      owner filter, not a code filter: it keeps `JOB001`–`JOB020` job-template diagnostics **and** `PROJ020` empty
      template name (`jobTemplate/{id}/name`), while excluding model/structure/parameterization/build-template/
      unrelated project diagnostics. If any kept diagnostic is an error, return `null` with those diagnostics; do not
      expand. (3) Compiled-bound gate: run `JobTemplateCompiledChecks` for the selected template with the compiled
      model and the shared `ILatticePreviewService` (per-config preview calls occur here, in collection/config order).
      If any error is present, return `null` with the structural + compiled diagnostics; warnings are retained. (4)
      Expansion: call `JobTemplateExpander.Expand(project, model, selectedTemplate)`; map its diagnostics to owners by
      their existing `jobTemplate`/`jobCollection`/`jobConfig` paths (or template for `project/jobTemplates`? expansion
      does not emit project paths), and return `null` on errors. (5) Preview payload: call the existing internal
      `BuildPreviewBuilder.Build` with all expanded descriptors and the same `ILatticePreviewService` instance. Its
      `BuildPreview` payload is reused unchanged; its flat diagnostics are **not** merged as a second source because
      the owner-aware per-config calls in step 3 already produced every preview diagnostic with the right owner (the
      builder reuses the same cache/generator). If the builder nevertheless returns `null`, return `null` with the
      collected owner-mapped diagnostics (any error that caused it was already collected) and no partial payload. (6)
      Merge structural + compiled + expansion diagnostics, deduplicate by `(code, path, message)` using the build
      merger rules, and order severity-first; if any error remains return `null`, otherwise return the preview with the
      warning diagnostics. No diagnostic code or message is invented.
    - The service adds overall and per-configuration job-id ranges from the expanded `JobId` values (full template
      `1..N`, per config contiguous `min..max`; partial-preview consistency comes from the builder's selected
      descriptors), the seed fingerprint (`JobSeedFingerprint`, also filled by `BuildPreviewBuilder`), and the
      advisory package-size estimate (below); it never computes preview semantics in the view model.
    - Cancellation checks occur before/after compile/validation/expansion and between collections/configs; results are
      applied only if the caller's snapshot/token is current. The model-only compile snapshot is an intentional
      divergence from whole-project CLI validation when unrelated templates/parameterizations/build templates are
      invalid: the compile/preview card and help state "Preview compiles the model only; it does not validate unrelated
      parameterization, job, or build templates," while the shared Problems channel and recovery banner still show
      the project-wide structural errors.
  - `TryCreateConfigPreview(Project, LatticePreviewCompilation, JobConfigId, LatticeRequest, ImmutableArray<DopingValue>,
    out diagnostics)` delegates to the shared `ILatticePreviewService.TryCreatePreview` (same generator/cache), copies
    every returned diagnostic and remaps its preview-path suffix to `jobConfig/{configId}/lattice` or
    `jobConfig/{configId}/dopings` using the same fallback rule as above; return type is the existing `LatticePreview`
    or `null` + diagnostics. It never compiles, never mutates the cache, and never generates lattices with a second
    path.

- **App seam `IJobTemplatePreviewSource`** (in App.ViewModels, implemented by `JobTemplatePreviewSource` over
  `JobTemplateWorkspaceService` and registered in AppServiceRegistration; tests inject a configurable fake for
  failure/discriminating values) exposes the same calls: `Compile`, `Describe`, `TryCreatePreview`,
  `TryCreateConfigPreview`, `ResolveSettingsHints`. The view-model assembly never names `Compilation`/`ProjectHasher`;
  the existing 25C/26A hashing boundary test continues to guard this.
- **Compile/staleness behavior:** `Compile model` runs off the UI thread with cancellation/progress; compile success
  stores the handle, `ModelSignature`, and `ProjectModelHash`, and enables previews. A model edit changes the model hash
  → clear the handle/preview, mark all previews unavailable, show the model-changed banner and compile action. A
  template/collection/config edit (including undo/redo) leaves the model hash unchanged: the handle stays valid and
  the preview recomputes (debounced ~250 ms through `PreviewScheduler`, off the UI thread with a per-request version
  token and cancellation) over the new committed snapshot; a late result for an older snapshot is discarded. `Saved`
  never invalidates. `Replaced`/reload clears the handle/preview. Preview requests are read-only and never mutate the
  project.
- **Staged detail previews:** the config's lattice/doping preview reflects the staged lattice/fractions (converted to
  `LatticeRequest`/`DopingValue[]`) against the current project + compiled handle and is visibly marked "Pending
  apply" while uncommitted. The job-expansion preview always reflects the **committed** selected template and is marked
  "Pending apply" while its open detail has uncommitted changes; Apply triggers its recompute. Both use the same
  service/generator, so once applied the staged preview equals the build preview for the same values.

### Shared `BuildPreview` additions and seed fingerprint

`BuildPreview` gains additive init properties (constructor and `Deconstruct` unchanged; existing positional
constructors observe deterministic defaults, not `null`/ambiguous zeros; API baseline updated):

- `public int FirstJobId { get; init; }` — defaults to `0` (0 when no selected jobs, otherwise the smallest selected
  `JobId`; full template = 1);
- `public int LastJobId { get; init; }` — defaults to `0` (0 when none, otherwise the largest selected `JobId`; full
  template = total jobs);
- `public string SeedFingerprint { get; init; } = string.Empty;` — defaults to `string.Empty` (empty when no selected
  jobs).

`BuildPreviewBuilder` fills them from the selected descriptors in full-expansion order:
`FirstJobId`/`LastJobId` are min/max `JobDescriptor.JobId` (partial `--jobs` builds/previews keep gaps, matching the
CLI job-selection contract). The seed fingerprint is defined once in Packages (`JobSeedFingerprint`):

```text
seed_fingerprint = SHA-256(
  UTF8("mocassin/job-seed-fingerprint/v1") ||
  u32_le(selected_job_count) ||
  for each selected job in ascending JobId order: job_seed[32]
) -> lowercase 64-character hex
```

It hashes the actual 32-byte derived job seeds (domain separation and fixed-width count make the sequence unambiguous),
so changing a collection seed, simulation seed, project master seed, collection/config index, or duplicate index
changes the fingerprint, and reordering collections/configs changes it. It is preview-only metadata: never persisted,
never included in a project/document/model/parameterization/lattice signature or package payload, and the CLI
`build-v1` report stays unchanged (the mapper does not emit the new properties in 26B). A golden-vector test and an
independent hashing test pin the formula.

### Job-expansion preview content and warnings

- **Shown values:** total expanded jobs; first–last job-id range; seed fingerprint; for each collection: simulation
  kind/name, effective job count, config count, optimizer rows (target count, removed start options, dual-DOF cleared or
  active); for each configuration: job count, job-id range, lattice A×B×C, total positions, charge before/after,
  neutrality, and requested vs applied/dependent counts/effective fraction per doping. Values are projections of
  `JobTemplatePreview`/`BuildPreview`; the view model never computes a count, range, seed, or applied fraction.
- **Warnings/errors:** `JOB013` above 10,000 jobs, `JOB019` above 99,999, `JOB014` above 100,000 supercell positions,
  `JOB004` cell/total-position errors, `JOB010` unrealizable doping (0 applied), `JOB011` effective fraction differs,
  `JOB012` impossible/unbalanced compensation, `JOB016` non-neutral uncompensated lattice, `JOB005`/`JOB006`/`JOB017`
  doping validation, `JOB009` optimizer invalid/removes-all, `JOB015` inherited settings invalid/kind mismatch,
  `JOB002`/`JOB003`/`JOB007`/`JOB008`/`JOB018`/`JOB020` structural errors, and `PROJ020` empty name. Warnings do not
  block a successful preview; errors produce `null` preview + diagnostics, clearing previous counts/ranges/fingerprint
  rather than showing stale or partial numbers.
- **Advisory package-size estimate:** shown in the template/collection summary and preview as a `long`
  `EstimatedPackageBytes` computed in `JobTemplateWorkspaceService` from the previewed configs:
  `64L + 512L * collectionCount + 1024L * configCount + Σ_configs((long)jobCount_c * ((long)positionCount_c + 256L))`,
  checked and saturated at `long.MaxValue` on overflow (no exception for user data; `long` avoids `int` overflow at
  the 1,000-config/1,000-job/500,000-position caps). It is an unscientific upper-bound estimate (uncompressed, no
  lattice dedup, excludes the shared compiled-model and parameterization payloads; the arbitrary constants are not
  validated against package encoding). It is labelled "Advisory estimate of variable job/lattice package data
  (uncompressed, no lattice reuse; excludes shared model payload); measured exactly after a build." It is
  deterministic, not persisted, never affects preview success/failure or hashes, and is not in `build-v1`
  (data-contracts §5.7.3 keeps preview size-neutral). It must **not** be promoted into 26C preflight or the CLI/report
  contract without an owner/data-contracts contract decision; 26C may adopt it only under that decision. Parity with
  the CLI/library in 26B is therefore over the shared counts/positions/seed/range diagnostics; the estimator consumes
  the shared `BuildPreview` inputs and lives in Packages (no UI-only formula).
- **Cancellation/debouncing:** preview runs off the UI thread, debounced on committed template changes, cancelled by a
  newer request or editor dispose; compile uses a cancellable CTS and separate progress. A job-template preview at
  the 99,999-job boundary builds descriptors once and never materializes per-job UI rows; the fingerprint streams the
  seeds; the preview card shows collections/configs only.

### Config lattice/doping preview details

- Uses the same compiled handle (requires `Compile model` when absent/invalidated). Inputs are the staged lattice
  A/B/C and staged doping rows (fraction must be finite `0..1`; blank/invalid rows block preview with an inline field
  error; unknown doping/duplicate rows show `JOB006`/`JOB017`). Calls `TryCreateConfigPreview` (shared
  `ILatticePreviewService.TryCreatePreview` over the supercell generator); empty dopings still produce a fresh
  base-lattice preview with total positions/charge/populations.
- Outputs: requested vs applied counts, dependent counts, effective fraction, remaining particle populations per
  site (void excluded, deterministic order from the service), total charge before/after, `IsChargeNeutral`,
  charge-balance text/ratio data from the model doping definitions (display only; the service report is
  authoritative), and diagnostics (`JOB010`/`JOB011`/`JOB012`/`JOB014`/`JOB016` etc.) linked to the owning config
  sections/doping rows. A failed preview shows diagnostics and clears stale result rows (no partial preview).
- Total positions and memory estimate: the config form shows total positions from the preview report (or
  `A×B×C × compiled P1 position count` exposed through the compiled handle/service when no doping preview has run) and
  the shared **Estimated energy-table memory (advisory)** value — `ModelStatistics.EstimatedMemoryBytes` at the
  config's A/B/C from `ModelStatisticsService`, the same estimate and wording 25C uses, explicitly the model energy
  table and not lattice/job/package memory; neither is recomputed in the view model. Without a compiled handle both
  show "Compile to preview".

### 25C "Create job template from this simulation" semantics

The 25C shortcut is completed, not redesigned:

- **Availability:** enabled only for an existing committed simulation record (the uncommitted new-simulation form is
  disabled with the existing "Save the simulation to preview" wording), editable session, and non-read-only. It does
  not require the project file to be written to disk; the project snapshot containing the committed simulation is
  enough. Forced invocation in read-only/unsaved/no-simulation returns without change.
- **Creation:** one `AddJobTemplate` with `JobTemplateId.New()`, a case-insensitive unique name
  `<simulation name> jobs`, `<simulation name> jobs 2`, … (`NextTemplateName`), one collection `Default` bound to the
  simulation (base settings/job count/seed null, no optimizers), and one configuration `Default` with lattice
  `10×10×10`, no overrides/dopings. No model/compiled data is consulted; no random seed is created. One undo entry.
- **Navigation:** on success, the existing simulation detail calls its inherited `ModelDetailViewModel.RequestNavigation(new ModelPath("jobTemplate", template.Id.Value))`
  (which raises `ModelDetailViewModel.NavigationRequested` → `ModelEditorViewModel.OnDetailNavigationRequested` →
  `ModelEditorViewModel.RequestNavigation` → `ModelEditorDocumentViewModel.NavigationRequested` →
  `ShellViewModel.OnEditorNavigationRequested` → `INavigationService`). No `INavigationService` is injected into
  `SimulationEditorViewModel`, `SimulationEditorViewModelFactory`, `SimulationDetailViewModel`, or
  `SimulationPreviewViewModel`; the dependency graph stays acyclic. Affected files are
  `Editors/Simulations/SimulationDetailViewModel.Preview.cs` (raise navigation after a successful commit) and only
  small message/refresh adjustments in `SimulationPreviewViewModel.cs`/`SimulationDetailViewModel.cs`; the existing
  document/editor/detail wiring and `ShellViewModel` subscription are reused unchanged. Shell integration opens/activates
  the job-template editor selecting the new template root, expanding its collection and showing the config node; the
  existing simulation-preview sheet/list still refreshes and selects the template if the user returns. The shortcut
  failure path remains the inline diagnostics/message on the simulation preview when Core rejects (for example
  structural errors), with no change/undo. If the new template is later undone while the job-template editor is open,
  its selection moves to the next template or empty state; the simulation remains editable and becomes deletable
  again. Existing `Editors/Simulations/SimulationPreviewTests.cs` shortcut/navigation tests are updated and new
  `SimulationCreateJobTemplateTests` observe the raised `editor.NavigationRequested`/shell navigation without DI
  changes.
- **Duplicate/ID rules:** same generated-name uniqueness; new IDs for template/collection/config; Core validation
  authoritative.
- **Post-save limitation removed:** after 26B, a created template is editable and removable in the Job templates editor
  after saving and reopening, and the simulation's delete block can be cleared by deleting the template or editing its
  collection to another simulation (Core validation still blocks dangling references). The 25C user-guide
  "Post-save limitation" paragraph and the spec-25 status sentence are updated to state this completion (the shortcut
  previously had no editor/removal path).
- **Read-only/undo:** creation is one undo entry; read-only disables it; undo restores project/undo/save point per
  `ProjectDocument`.

## 5. Validation, diagnostics, Problems, usage, and gates

### Diagnostics ownership and paths

No new diagnostic code is introduced. All codes are already registered (`JOB001`–`JOB020` in
[`CoreDiagnosticCatalog`](../../../src/dotnet/Mocassin.Core/Diagnostics/CoreDiagnosticCatalog.cs), `PROJ010`/`PROJ020` in
`ProjectDiagnosticCodes`, and the `SIM`/model codes owned by their domains). The existing ownership split stays:

- **Core structural (`JobTemplateValidator`, `ProjectValidator`)** runs on every committed project state through the
  shared `ValidationCoordinator`/`ProjectValidationPipeline` (no compile): `JOB001`–`JOB003`, `JOB005`–`JOB008`,
  `JOB009` reference-half, `JOB015`, `JOB017`, `JOB018`, `JOB020`, the cell-range part of `JOB004`, and `PROJ020`
  empty template name / `PROJ010` dangling build-template reference. It populates the shared Problems channel, row/node
  severity, and inline node diagnostics. The editor does not run a second structural validator; local field guards
  only pre-check the same rules for immediate feedback and are tested against Core rejection.
- **Packages compiled-bound (`JobTemplateCompiledChecks` shared by `JobTemplateValidationStage` and
  `JobTemplateWorkspaceService`)** runs only through the editor's explicit compiled preview (no compile in
  `ProjectValidationPipeline` outside the build/editor preview): total-position `JOB004`, optimizer removes-all
  `JOB009`, `JOB010`–`JOB014`, `JOB016`, `JOB019`, and preview diagnostics, attributed to their owning
  template/collection/config by `JobTemplateCompiledChecks` and remapped to the owning paths (see §4). They appear in
  the editor's Job-expansion preview/config preview diagnostics and inline on the mapped collection/config fields;
  they are not injected into the shared Problems channel (same boundary as 26A compiled diagnostics, confirmed in
  design review; a compiled job-template Problems contributor is deferred, e.g. to 26C). `Open Problems` continues to
  activate the shared channel for structural/model diagnostics, and the preview/help explains that compiled
  diagnostics are preview-scoped. Structural diagnostics and recovery diagnostics stay in the shared channel.
- **Path mapping and property grammar:** Core validator paths are `jobTemplate/{templateId}/{property}`,
  `jobCollection/{collectionId}/{property}`, `jobConfig/{configId}/{property}`;
  `JobSettingsValidator` preserves `baseSettings.<field>`, `overrides.<field>`, `extensions...` inside the property
  string. Nested identifiers inside a property use one grammar everywhere (diagnostics, usage, navigation):
  `collections/{collectionId}` and `configs/{configId}` (plural, matching the project JSON arrays), for example
  `jobTemplate/{templateId}/collections/{collectionId}/configs/{configId}/dopings`; no singular `collection/` or
  `config/` form exists. The preview service's owner-aware remap maps lattice-preview diagnostics to
  `jobConfig/{configId}/lattice` or `/dopings`; structural `jobTemplate`/`jobCollection`/`jobConfig` paths stay.
  Diagnostics are deduplicated by `(code, path, message)` and ordered severity-first. The editor renders each
  diagnostic with code, severity, message, and path (and navigates on activation); no code or message is invented.
  The template-cap `JOB020` path `project/{projectId}/jobTemplates` is routed by the project-domain handler (§
  navigation) and `jobTemplate/Guid.Empty` document-level paths open the document without selecting a node; both
  behaviors are pinned by tests.

### Inline mapping and navigation

`JobTemplateNavigationTargetProvider` claims exactly `jobTemplate`, `jobCollection`, and `jobConfig`;
`ProjectNavigationTargetProvider` composes an app-internal `IProjectNavigationRouteHandler` list (new
`JobTemplateProjectRouteHandler` handles `project/{projectId}/jobTemplates`, delegating to the job-template
document/factory). Both resolve through `JobTemplateEditorViewModel.TryNavigate`, whose grammar is fixed:

| Domain / property | Target selection and focus |
| --- | --- |
| `jobTemplate/{templateId}` (Activate/SelectObject) | Open/activate document and select the template root node; unknown template returns `false`; `jobTemplate/Guid.Empty` (document-level null-element/project-level diagnostic) activates the document with no template selected and focuses the tree/status summary, returning `true` for activation/selection |
| `jobTemplate/{templateId}/name` | Template root, focus Name field |
| `jobTemplate/{templateId}/collections` (and `JOB001`/`JOB020` collection/config caps) | Template root, focus collections/preview section; select template |
| `jobTemplate/{templateId}/preview` or `buildShortcut` | Template root, focus preview card/build boundary |
| `jobTemplate/{templateId}/collections/{collectionId}[/...]` (usage property identical) | Expand template, select collection node; suffix `selectionOptimizers`/`baseSettings`/`baseSettings.<field>`/`name`/`simulationId`/`jobCountPerConfig`/`rngSeed` focuses the matching section/field; suffix `configs/{configId}[/...]` selects that config and maps its suffix |
| `jobCollection/{collectionId}` / `.../name` / `.../simulationId` / `.../baseSettings.<field>` / `.../jobCountPerConfig` / `.../rngSeed` / `.../selectionOptimizers` | Find owning template, expand/select collection, focus the corresponding field/section; unknown/stale collection ID returns `false`; unknown property focuses the collection general section |
| `jobConfig/{configId}` / `.../name` / `.../lattice` / `.../overrides.<field>` / `.../dopings` | Find owning template/collection, expand/select config, focus the matching field/section (dopings focuses the table/first row; lattice focuses A); unknown property falls back to general; stale ID returns `false` |
| `jobTemplate/{templateId}/collections/{collectionId}/configs/{configId}[/...]` (usage property) | Same selection; property maps as above |
| `project/{projectId}/jobTemplates` (template-cap `JOB020`) | `JobTemplateProjectRouteHandler` opens/activates the job-template document and focuses the template list/summary with no node selection (or preserves a valid existing selection); other `project` properties keep the existing Project Overview/JSON routing. The route is composed into `ProjectNavigationTargetProvider` so the `project` domain still has exactly one provider; malformed property falls back to Overview |

`ProjectValidator` duplicate-ID/null-element diagnostics use `jobTemplate/Guid.Empty` (document-level activation) or a
real `jobTemplate/{id}` (selects the first matching root deterministically; unknown/stale ID returns `false`); they
remain visible in shared Problems and are not recovery targets (no invented ID rewrite). No navigation focuses a
control in read-only mode (selection happens, focus request is not issued for disabled fields; the detail remains
visible). A malformed property never throws.

### Save/edit/preview gates and stale behavior

- **Edit/commit:** In the normal state, Apply/Revert and structural actions use the coordinator; local guards block
  clearly invalid input and Core candidate validation is authoritative. A rejected candidate leaves project/undo/save
  point/dirty unchanged and shows Core diagnostics inline and in the editor diagnostic list (structural ones also in
  shared Problems). Add/Duplicate gate on current structural project errors because the candidate cannot clear them.
  When structural job-template errors exist, the recovery session stages repairs/removals in its overlay and commits
  them atomically through `RecoverJobTemplates`/`RemoveJobTemplates` (§2 "Loaded-invalid recovery"); repair/delete of
  loaded invalid templates is reachable exactly under that contract, while non-job-template/unrelated errors remain
  blocked and named. Read-only disables commit paths and recovery Apply (the overlay may be viewed but not committed).
- **Preview:** requires a successful compiled handle for the current model hash (`Compile model` when absent, failed,
  or stale) and no active recovery mode ("Apply recovery to preview"). Preview itself never compiles and never writes.
  Any error in the selected template/expansion/lattice path (owner-aware gate order §4) yields `null` + diagnostics
  and clears stale result values; warnings allow a result. Structural errors are shown even before compile;
  compiled-bound errors appear after compile. A model-hash change clears the handle and previews; a
  template/config/settings/seed edit keeps the handle and recomputes (debounced/cancelled); `Saved` does nothing.
- **Save:** 26B adds no save gate; saving a valid or loaded project uses the existing store cap/validation path. The
  project JSON shape and canonicalization are unchanged; UI candidates serialize canonically (doping priority sort,
  extension order, empty arrays omitted).

### Usage edges

`ModelUsageIndex` (app affordance/pre-check; Core remains authoritative) gains/updates:

| Target | Dependent | Kind/description | Blocking | Navigable/property |
| --- | --- | --- | --- | --- |
| `Simulation` | `JobTemplate` (template/collection) | `JobTemplate`, "Job template (via collection)" | Yes (deleting a simulation referenced by a collection is `JOB002`; 25C delete block remains) | Yes → `jobTemplate/{templateId}`, property `collections/{collectionId}` |
| `Doping` | `JobTemplate` (template/config) | `JobTemplate`, "Job template (via doping)" | Yes (deleting a referenced doping is `JOB006`; pre-check names template; user repairs in the editor) | Yes → `jobTemplate/{templateId}`, property `collections/{collectionId}/configs/{configId}/dopings` |
| `CellSite` | `JobTemplate` (optimizer) | `JobTemplate`, "Job template (selection optimizer)" | Yes (`JOB009` rejects unknown/unstable site; pre-check names template) | Yes → `jobTemplate/{templateId}`, property `collections/{collectionId}/selectionOptimizers` |
| `Particle` | `JobTemplate` (optimizer) | `JobTemplate`, "Job template (selection optimizer)" | Yes (`JOB009` rejects unknown/disallowed particle; additive usage edge for optimizer references) | Yes → same property |
| `JobTemplate` | `BuildTemplate` (build template) | `BuildTemplate`, "Build template" | Yes (`PROJ010` dangling jobTemplateId; pre-check names build template; 26C owns editor) | No in 26B (26C makes it navigable); property empty for future `jobTemplate/{templateId}` |

Existing transition→simulation blocking usage remains; `GetTransitiveDependents` therefore reaches job templates from
transitions through the simulation edge. Doping→exchange/lattice usage remains blocking/navigable; the job-template
repair path means a doping still cannot be deleted from the Doping editor while referenced, but the usage name "Go"
now opens the owning job-template/config so the reference can be removed without JSON editing (documentation updated).
No new usage kind is required (`ModelUsageKind.JobTemplate`/`BuildTemplate` exist; docs updated).

## 6. Tests, named files/classes, and focused commands

All new tests use real temporary projects/session/store/validation/compiler/preview services and the real ceria/job
sample fixtures; doubles are limited to fixed clocks, UI/OS boundaries (dialog/storage/clipboard/dispatcher), and
configurable preview-source fakes for failure/discrimination. Test tiers follow the existing `[Trait("Tier", ...)]`
conventions (`PR-fast` for unit/headless editors, `PR-medium` for visual/screenshot baselines).

### Core (`src/dotnet/Mocassin.Core.Tests`)

- `Editing/ProjectEditorJobTemplateTests.cs` (`ProjectEditorJobTemplateTests`):
  - `UpdateJobTemplateReplacesExistingAndRejectsUnknownOrInvalidCandidates`
  - `UpdateJobTemplateSameValueIsNoOpAndInvalidLeavesProjectUndoUntouched`
  - `RemoveJobTemplateRemovesUnreferencedAndCoreRejectsDanglingBuildTemplateReference`
  - `UpdateRemovePreserveCanonicalDopingPriorityAndExtensionsOnWrite`
  - `UpdateJobTemplateRejectsMultiNodePartialRepairWhileAnotherErrorRemains`
  - `RemoveJobTemplatesBatchRemovesMultipleInvalidTemplatesInOneUndoAndRejectsResidualError`
  - `RemoveJobTemplatesValidatesArgumentsAndUnknownIdsWithoutMutation`
  - `RecoverJobTemplatesAppliesUpdatesAndRemovalsAtomicallyInOneUndo`
  - `RecoverJobTemplatesReplacesTemplatesInPlacePreservesOrderAndUndoesOnce`
  - `RecoverJobTemplatesRejectsResidualUnrelatedErrorAndLeavesProjectUndoUntouched`
  - `RecoverJobTemplatesValidatesDisjointDuplicateAndUnknownIds`

### Packages (`src/dotnet/Mocassin.Packages.Tests`)

- `Jobs/Preview/JobTemplateWorkspaceServiceTests.cs` (`JobTemplateWorkspaceServiceTests`):
  - `CompileUsesModelOnlySnapshotAndMatchesFullProjectCompileSignature`
  - `CompileAllowsPreviewWhileAnUnrelatedInvalidTemplateExists`
  - `DescribeReportsCollectionConfigAndEffectiveJobCountsWithoutCompilation`
  - `ResolveSettingsHintsFollowSimulationBaseOverridePrecedenceAndSourceLabels`
  - `PreviewExpandsCeriaSweepTotalsConfigCountsJobIdRangeAndSeedFingerprint`
  - `SeedFingerprintMatchesAnIndependentSha256OverOrderedJobSeedsAndChangesWithSeedOrIndices`
  - `PreviewReportsWarningsJob013Job014Job010Job011Job016AndFailsInvalidDopingWithNoPartial`
  - `PreviewAttributesLatticeAndDopingDiagnosticsToOwningConfigsAcrossMultipleConfigs`
  - `PreviewAttributesJOB016AndDuplicateDopingIdsToEachOwningConfigDeterministically`
  - `PreviewDiagnosticsExcludeUnrelatedProjectModelAndParameterizationDiagnostics`
  - `PreviewIncludesProj020EmptyTemplateNameAndJobTemplatePathDiagnostics`
  - `PreviewReportsOptimizerTargetsRemovedStartsAndDualDofState`
  - `PreviewMatchesSharedBuildPreviewBuilderAndPipelineForTheSameProject`
  - `ConfigPreviewUsesSharedLatticePreviewServiceAndRemapsDiagnostics`
  - `PreviewCancellationAndStaleSnapshotAreNotAppliedByCallers` (service cancellation; caller staleness covered in App)
  - `PackageSizeEstimateIsDeterministicAdvisoryLongSaturatingAndEntersNoHash`
- `Jobs/JobSeedFingerprintTests.cs` (`JobSeedFingerprintTests`):
  - `FingerprintMatchesGoldenVectorForSyntheticSeedsAndCount`
  - `FingerprintChangesWithJobOrderCountSeedBytesAndPartialSelection`
- `Build/BuildPreviewEqualityTests.cs` (update/add):
  - `BuildPreviewCarriesFirstLastJobIdAndSeedFingerprintForFullAndPartialSelection`
  - `PreviewBuilderCountsDopingsChargesAndFingerprintMatchTheJobTemplateWorkspacePreview`
- `Jobs/JobTemplateWorkspaceAcceptanceTests.cs` (`JobTemplateWorkspaceAcceptanceTests`):
  - `CeriaKmcTemplateWithDopingSweepPreviewsCorrectCountsJobIdsChargeBalanceAndFingerprint`
  - `EditingSeedSettingsLatticeAndOptimizersChangesPreviewWithoutChangingModelHash`
  - `InvalidCompensationFailsPreviewWithoutPartialResultAndDiagnosticsMatchValidation`
- Existing `Jobs/LatticePreviewServiceTests.cs`, `JobTemplateExpanderTests.cs`, `JobSettingsResolverTests.cs` remain
  unchanged except shared helpers if needed; `Projects/Validation/JobTemplateValidationStageTests.cs` remains the
  validation evidence and adds `StageStillEmitsFlatExistingPathsWhileWorkspaceRemapsOwnedDiagnostics` to pin that the
  shared `JobTemplateCompiledChecks` refactor leaves CLI/stage diagnostics/paths unchanged.

### CLI (`src/dotnet/Mocassin.Cli.Tests`)

- `Build/JobTemplatePreviewParityTests.cs` (`JobTemplatePreviewParityTests`):
  - `PreviewReportMatchesBuildPipelineAndWorkspacePreviewForCeriaSweep` (runs real `build --preview --json` on
    `samples/jobs/ceria-temperature-sweep.mocprj`, compares schema-valid report totals/collection/config counts,
    optimizer effects, doping requested/applied/effective counts, charge/neutrality to `BuildPipeline` and
    `JobTemplateWorkspaceService` preview; asserts the report schema/props remain unchanged and the workspace
    range/fingerprint match `BuildPreview`)
  - `PreviewWarningsAndErrorsMatchCliDiagnosticsForDopingAndLargeJobCases`

### App (`src/dotnet/Mocassin.App.Tests/Editors/JobTemplates` and `Editors/Simulations`)

- `JobTemplateTestSupport.cs` — real session/source/service builders, sample loaders, fake preview/source helpers.
- `JobTemplateTreeTests.cs` (`JobTemplateTreeTests`):
  - `TreeShowsTemplateCollectionConfigHierarchyWithExpansionAndStatusText`
  - `AddTemplateCollectionAndConfigCreateValidCompleteObjectsWithUniqueIdsAndNames`
  - `AddTemplateRequiresSimulationAndDisablesApplyWithoutOne`
  - `DuplicateTemplateCollectionConfigDeepCopiesWithNewIdsAndUniqueNames`
  - `MoveUpDownReordersCollectionsAndConfigsAndChangesJobIdsWithOneUndo`
  - `RenameTemplateCollectionConfigEnforcesNonEmptyAndUniqueNamesWithCoreAgreement`
  - `DeleteLastConfigAndLastCollectionBlockedWithJob003Job001AndCoreAgreement`
  - `DeleteTemplateBlockedByBuildTemplateNamesItAndAgreesWithCore`
  - `SelectionAndExpansionSurviveEditsUndoRedoAndRemovedNodeSelectsNext`
  - `CollapsedCollectionMaterializesNoConfigsAndLargeCollectionStaysVirtualized`
- `JobTemplateFormTests.cs` (`JobTemplateFormTests`):
  - `NewTemplateFormStagesDefaultsAndCommitsCompleteTemplateAsOneUndo`
  - `NewCollectionFormStagesInitialConfigAndCommitsAsOneUndo`
  - `NewConfigAddsDefaultLatticeOneUndoSelectsAndFocusesName`
  - `SimulationPickerListsOnlyExistingKmcAndMmcWithKind`
  - `SettingsFormsUseExpressionsUnitsBlankInheritAndExplicitZeroPreservation`
  - `FlagsOverrideToggleDistinguishesInheritFromExplicitNoneRoundTrip`
  - `InheritedHintsResolveSimulationThenBaseThenOverrideAndRefreshAfterApply`
  - `InstructionIsMultilineAndPlainEnterDoesNotSubmit`
  - `EmptyInstructionCannotOverrideInheritedInstructionAndHintExplainsLimitation`
  - `KindMismatchShowsJob015RepairClearsStagedFieldsAndBlocksApplyUntilConfigsRepair`
  - `KindMismatchCollectionListsIncompatibleConfigsLinksOpenConfigAndStagedClearCommitsAtomically`
  - `ExtensionsAreReadOnlyPreservedAndClearRepairRemovesJOB018Layer`
  - `ConfigOverridesAndCollectionBaseSettingsStageApplyOneUndoAndRevert`
  - `EmptyOptionalFieldsAndZeroCanonicalizationMatchCoreWrite`
- `JobTemplateSeedTests.cs` (`JobTemplateSeedTests`):
  - `EmptySeedCanonicalizesToNullAndShowsInheritedSource`
  - `DuplicateSeedCopiesEffectiveInheritedSeedIntoStagedFieldWithoutGeneratingRandomSeeds`
  - `DuplicateSeedDisabledWhenExplicitCollectionSeedExists`
- `JobTemplateOptimizerTests.cs` (`JobTemplateOptimizerTests`):
  - `OptimizerRowsAddRemoveStageAndCommitOneUndo`
  - `OptimizerPickersUseStableSitesAndSiteFilteredParticlesAndRejectDuplicates`
  - `OptimizerPreviewShowsTargetCountRemovedStartsAndDualDofEffect`
  - `LoadedInvalidOptimizersShowJob009AndExplicitRemoveRepair`
  - `MmcCollectionShowsOptimizerExplanationAndDisablesAdd`
- `JobTemplateLatticeDopingTests.cs` (`JobTemplateLatticeDopingTests`):
  - `LatticeFieldsValidateRangesAndShowTotalPositionsAndEnergyTableMemoryLabel`
  - `DopingTableOrdersByModelPriorityValidatesFractionAndRejectsDuplicates`
  - `ConfigPreviewShowsRequestedAppliedDependentCountsChargeNeutralityAndRemainingPopulations`
  - `ConfigPreviewUsesStagedLatticeAndFractionsAndMarksPendingApply`
  - `ImpossibleDopingShowsJob012NoPartialAndRemapsDiagnosticsToConfig`
  - `MultiConfigPreviewAttributesJob011AndJob016ToEachOwningConfig`
  - `AddRemoveDopingRowsStageWithConfigFormAndCommitOneUndo`
- `JobTemplateExpansionPreviewTests.cs` (`JobTemplateExpansionPreviewTests`):
  - `PreviewShowsTotalsPerCollectionConfigCountsJobIdRangesAndSeedFingerprint`
  - `PreviewShowsJob013Job014DopingWarningsWithoutBlockingAndClearsOnFailure`
  - `PreviewFailureShowsDiagnosticsAndNoPartialOrStaleCounts`
  - `CompileActionRunsOffThreadCancelsAndReportsFailureWithoutMutation`
  - `ModelOnlyCompileSnapshotNoteIsVisibleAndUnrelatedInvalidTemplateDoesNotBlockPreview`
  - `ModelEditInvalidatesCompileAndPreviewWhileTemplateEditsRecomputeWithoutRecompileAndSaveKeepsCurrent`
  - `PreviewMatchesPackagesAndCliForTheCeriaSweep`
  - `BuildThisTemplateIsVisibleDisabledWith26CBoundaryAndNeverMutates`
  - `PackageSizeEstimateIsAdvisoryDeterministicLongAndLabeled`
- `JobTemplateValidationProblemsTests.cs` (`JobTemplateValidationProblemsTests`):
  - `StructuralJobErrorsShowInlineRowProblemsAndSharedProblemsNavigation`
  - `CompiledDiagnosticsAppearInPreviewAndMapToCollectionConfigFields`
  - `CompiledDiagnosticsStayInEditorPreviewWhileStructuralDiagnosticsUseSharedProblems`
  - `ProblemsNavigationSelectsTemplateCollectionConfigAndFocusesField`
  - `ApplyRejectsInvalidCandidateWithCoreDiagnosticsAndNoUndo`
  - `DiagnosticCodesAreAllRegistered` (no unregistered codes emitted by editor/preview)
- `JobTemplateRecoveryTests.cs` (`JobTemplateRecoveryTests`):
  - `MultiNodeInvalidTemplateStagesNodeRepairsAndCommitsAtomicallyInOneUndo`
  - `MultipleInvalidTemplatesRepairAndRemoveTogetherInOneRecoveryCommit`
  - `BatchRemoveAllInvalidTemplatesClearsMultipleInvalidTemplatesInOneUndo`
  - `BuildTemplateReferencedInvalidTemplateCanBeRepairedButDeleteIsBlocked`
  - `UnrelatedStructuralErrorRejectsRecoveryAndNamesOwningDomain`
  - `RecoveryRejectsResidualInvalidTemplateWithDiagnosticsAndNoChange`
  - `RecoveryAddsMissingCollectionOrConfigToFixJob001Job003`
  - `RecoveryDiscardResetsOverlayAndUndoRestoresLoadedInvalidState`
  - `NormalEditingAfterRecoveryUsesSingleUndoPerNode`
  - `RecoveryModeDisablesPreviewAndAllowsCompileOnlyAfterCommit`
- `JobTemplateUsageTests.cs` (`JobTemplateUsageTests`):
  - `SimulationUsageIsBlockingNavigableAndNamesCollection`
  - `DopingUsageIsBlockingNavigableAndNamesConfig`
  - `OptimizerUsageBlocksSiteAndParticleDeleteAndNavigatesToCollection`
  - `BuildTemplateUsageBlocksJobTemplateDeleteNamesItAndIsNonNavigable`
  - `TransitiveUsageReachesJobTemplatesThroughSimulation`
- `JobTemplateNavigationTests.cs` (`JobTemplateNavigationTests`):
  - `DomainExplorerRootCommandAndDocumentFactoryOpenTheEditor`
  - `EveryJobTemplateCollectionConfigPathSelectsAndFocusesOrFallsBack`
  - `JobCollectionAndJobConfigDiagnosticDomainsRouteToTheEditor`
  - `ProjectJobTemplatesRouteOpensEditorForJOB020TemplateCapWithoutDuplicateProvider`
  - `TemplateGuidEmptyDocumentPathOpensWithoutNodeSelection`
  - `UsageAndDiagnosticPluralPropertyGrammarMatchesEverywhere`
  - `StaleIdsReturnFalseAndMalformedPropertyIsHarmless`
- `JobTemplateUndoTests.cs` (`JobTemplateUndoTests`):
  - `EveryStructuralActionAndNodeApplyIsOneUndoAndRedoRestoresSelectionAndPreview`
  - `SameValueApplyAndRevertAreNoOpsAndSavePointStaysCorrect`
- `JobTemplateReadOnlyTests.cs` (`JobTemplateReadOnlyTests`):
  - `ReadOnlyDisablesEditsButAllowsCompilePreviewNavigationAndInspector`
  - `ForcedOperationsReturnReadOnlyAndLeaveUndoDirtyUntouched`
- `JobTemplateRefreshTests.cs` (`JobTemplateRefreshTests`):
  - `ModelEditShowsBannerClearsHandleAndPreviewsAndRestoresOnCompile`
  - `ForeignTemplateEditRefreshesTreeFormsUsageAndConflictsOnlyDirtyForm`
  - `ReplacedProjectRebuildsPreservingValidSelectionOnly`
- `JobTemplateAccessibilityTests.cs` (`JobTemplateAccessibilityTests`) and `JobTemplateLayoutTests.cs`
  (`JobTemplateLayoutTests`):
  - `TreeIsOneTabStopWithHomeTabPathActionsAndDetailFocus`
  - `TreeExpandCollapseAndEnterActivateRows`
  - `TreeAccessibleNamesCarryKindDepthParentAndExpandedState`
  - `NestedDopingAndOptimizerScopesKeepDocumentKeysFromLeaking`
  - `EveryInteractiveControlHasNameStateIsTextAndNoGenericTooltips`
  - `FormGridsWrapAtNarrowWidthsAndTablesKeepScrollGutters`
  - `DocumentTabExplorerNodeAndIconMappingRealizeTheNewGlyph`
- `JobTemplateAcceptanceTests.cs` (`JobTemplateAcceptanceTests`):
  - `CeriaSweepTemplateEditsDopingSweepOptimizerSeedAndPreviewsCorrectCountsAndChargeBalance`
  - `CreateFromSimulationEditSaveReloadUndoAndDeleteCompleteFlow`
  - `ModelChangedStalePreviewRecompileAndPendingApplyFlow`
  - `BuildThisTemplateBoundaryUsageAndProblemsNavigation`
- `Editors/Simulations/SimulationCreateJobTemplateTests.cs` (`SimulationCreateJobTemplateTests`):
  - `CreateJobTemplateCreatesMinimalValidTemplateRaisesNavigationRequestedAndShellOpensEditor`
  - `CreateJobTemplateDisabledForNewSimulationReadOnlyAndForcedCallsAreNoOps`
  - `CreateJobTemplateUsesUniqueNameAndOneUndo`
  - `CreatedTemplateIsEditableAndDeletableAfterReopenAndSimulationStaysBlockedUntilRepair`
  - `SimulationUsageGoOpensTheJobTemplateEditor`
- Visual baselines: `Visual/JobTemplateScreenshotTests.cs` (`JobTemplateScreenshotTests`) registering
  `job-template-editor-light`, `-dark`, `-highcontrast`, `-narrow-light` (and a config-preview expanded capture if
  needed), plus updated `Visual/IconAssetTests.cs` (geometry list/checksum/consumer/node count), `Visual/EditorTypographyTests.cs`,
  `Views/ToolTipContractTests.cs` (add new views to the first-slice file list), `Visual/ScrollGutterTests.cs` (new
  views if enumerated), and `Editors/ListActions/EditorListActionContractTests.cs`/`LayoutTests` (job-template action
  row order and 4 px gap).

### Updated existing tests

- `Editors/Simulations/SimulationUsageIndexTests.cs`, `Editors/Lattice/LatticeUsageIndexTests.cs`,
  `Editors/Lattice/Dopings/DopingUsageIndexTests.cs`, `DopingNavigationTests.cs` update the job-template usage
  expectation from non-navigable to navigable (blocking unchanged), and cover the plural `collections/...`/
  `configs/...` property grammar.
- `Editors/Simulations/SimulationPreviewTests.cs` updates the existing create-job-template shortcut tests for the new
  shell navigation request (`RequestNavigation`/`NavigationRequested`) while confirming the command enablement,
  unique-name, undo, and failure behavior are unchanged; `SimulationTestSupport.cs`/`SimulationEditorGuardTests.cs`
  helpers are updated only if navigation-event observation is added.
- `Editors/Parameterization/ParameterizationWorkspaceLifecycleTests.cs` and build-template usage tests keep their
  parameterization build-template behavior; no change beyond shared helper updates if any.
- `Editors/ListActions/EditorListActionContractTests.cs` adds the job-template contextual tree action descriptor
  (`Add, Remove, Duplicate, Move up, Move down`) and `EditorListActionLayoutTests.cs` adds the tree action-row gap.
- `Visual/IconAssetTests.cs` (`TheApplicationAssembles...` explorer-node count 26 → 28 with the new root/child; add
  the `jobTemplates` `clipboard-text` geometry/checksum/consumer and update the geometry-name count 28 → 29 including
  `Missing`); `Visual/EditorTypographyTests.cs`; `Views/ToolTipContractTests.cs` (add the new job-template views);
  `Views/ExplorerPresentationTests.cs`/`ViewLocatorTests.cs` as needed for the new node/views; `Navigation` /
  `ProjectNavigationTargetProvider` tests update for the composed `project/jobTemplates` route;
  `Boundaries/PublicSurfaceTests.cs` unchanged (no new public app types); `AppBoundary` hashing-token test remains
  green because view models use `IProjectModelHasher` and `IJobTemplatePreviewSource`.
- `Core/Editing/ProjectEditorJobTemplateTests.cs` additions above; `Core/Jobs/JobTemplateValidatorTests.cs` unchanged.
- `Packages/Projects/Validation/JobTemplateValidationStageTests.cs` adds the flat-path compatibility test above; no
  diagnostic code/path change in Core/CLI validation.

### Guard-removal evidence

Tests that must fail if the named guard is removed: `DeleteTemplateBlockedByBuildTemplateNamesItAndAgreesWithCore`
(usage pre-check + Core reference agreement); `DeleteLastConfigAndLastCollectionBlocked...` (candidate completeness
guard); `Rename...EnforcesNonEmptyAndUniqueNamesWithCoreAgreement` and `CreateJobTemplateUsesUniqueName` (uniqueness
guard); `RecoverJobTemplatesAppliesUpdatesAndRemovalsAtomicallyInOneUndo` and
`MultiNodeInvalidTemplateStagesNodeRepairsAndCommitsAtomicallyInOneUndo` (atomic final-candidate recovery);
`RemoveJobTemplatesBatchRemovesMultipleInvalidTemplates...` and
`BatchRemoveAllInvalidTemplatesClearsMultipleInvalidTemplatesInOneUndo` (batch recovery);
`RecoveryRejectsResidualInvalidTemplateWithDiagnosticsAndNoChange` and
`UnrelatedStructuralErrorRejectsRecoveryAndNamesOwningDomain` (Core validation not bypassed);
`PreviewAttributes...AcrossMultipleConfigs` and `PreviewAttributesJOB016AndDuplicateDopingIds...` (owner-aware
attribution/deterministic remap); `SeedFingerprintMatchesAnIndependentSha256...` (fingerprint content/order);
`PreviewMatchesShared...` and `PreviewMatchesPackagesAndCli...` (single preview path, no UI recomputation);
`ModelEditInvalidates...` (model-hash staleness); `ConfigPreview...ImpossibleDopingShowsJob012NoPartial...` (no
partial/stale preview); `ReadOnly...`/`Undo...` (commit gates); `BuildThisTemplateIsVisibleDisabled...` (26C boundary);
`CreateJobTemplate...RaisesNavigationRequested...` (25C wiring); `ProjectJobTemplatesRoute...` (JOB020 routing);
`TreeAccessibleNamesCarryKindDepthParentAndExpandedState`/`EveryInteractiveControl...`/`NoGenericTooltips`/`Nested...`
(accessibility/interaction contract).

### Focused commands

```sh
dotnet test src/dotnet/Mocassin.Core.Tests/Mocassin.Core.Tests.csproj -c Release --filter "FullyQualifiedName~ProjectEditorJobTemplateTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateWorkspaceServiceTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~JobSeedFingerprintTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~BuildPreviewEqualityTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateWorkspaceAcceptanceTests"
dotnet test src/dotnet/Mocassin.Cli.Tests/Mocassin.Cli.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplatePreviewParityTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateTreeTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateFormTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateSeedTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateOptimizerTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateLatticeDopingTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateExpansionPreviewTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateValidationProblemsTests|FullyQualifiedName~JobTemplateRecoveryTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateUsageTests|FullyQualifiedName~JobTemplateNavigationTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateUndoTests|FullyQualifiedName~JobTemplateReadOnlyTests|FullyQualifiedName~JobTemplateRefreshTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateAccessibilityTests|FullyQualifiedName~JobTemplateLayoutTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateAcceptanceTests|FullyQualifiedName~SimulationCreateJobTemplateTests|FullyQualifiedName~SimulationPreviewTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateScreenshotTests|FullyQualifiedName~IconAssetTests|FullyQualifiedName~ToolTipContractTests|FullyQualifiedName~EditorListActionContractTests|FullyQualifiedName~EditorListActionLayoutTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationUsageIndexTests|FullyQualifiedName~LatticeUsageIndexTests|FullyQualifiedName~DopingUsageIndexTests"
./tools/verify.sh docs --require
```

The final implementation freeze merges current `main` and runs `./tools/verify.sh all --require` exactly once; the
design phase runs only the docs gate for this note. No `all` or code tests are run during this design freeze.

### Public API baselines and documentation updates

- Public API baselines updated in the implementation change: `Mocassin.Core/PublicAPI.Unshipped.txt`
  (`ProjectEditor.UpdateJobTemplate`, `ProjectEditor.RemoveJobTemplate`, `ProjectEditor.RemoveJobTemplates`,
  `ProjectEditor.RecoverJobTemplates`) and `Mocassin.Packages/PublicAPI.Unshipped.txt`
  (`BuildPreview.FirstJobId`/`LastJobId` init accessors defaulting to `0`, `BuildPreview.SeedFingerprint` defaulting
  to `string.Empty`; `JobTemplateWorkspaceService` + its DTOs/methods, including the `long` advisory estimate; no
  public owned-diagnostic type — `JobTemplateCompiledChecks` and `OwnedJobDiagnostic` are internal — and no
  change to `ILatticePreviewService`, `JobTemplateValidationStage`, `BuildPreviewBuilder`, or any shipped API).
  `Mocassin.App.ViewModels` and `Mocassin.App.Views` export only module types (PublicSurfaceTests unchanged).
- Documentation updated in the implementation change: `AGENTS.md` (current state: 26B implemented, 26C/later
  deferred); `dev/docs/specifications/spec-26-parameterization-job-templates-and-build-ui.md` (26B implementation
  status, atomic recovery + batch removal, model-only preview isolation, 26C boundary, no new contract codes);
  `dev/docs/specifications/spec-25-model-editors-energy-lattice-simulations.md` (25C create template shortcut now
  navigates through the document `NavigationRequested` seam and post-save limitation is resolved; 25B/25C usage
  navigability); `dev/docs/specifications/parity-matrix.md` (Job template editor row status, recovery, create-from-
  simulation, build/deploy still deferred); `dev/docs/development/ui-architecture.md` (Job templates editor
  document/tree/forms/preview/recovery/navigation/project route/service registration/create shortcut);
  `dev/docs/development/ui-interaction-contract.md` (new job-template tree/form/nested scopes/tooltip/focus rules,
  depth/expanded accessible names, recovery overlay); `dev/docs/development/ui-visual-contract.md` (`jobTemplates`
  icon row, tree/detail/preview layout, energy-table memory label, baselines); `docs/user-guide/job-templates.md`
  (GUI editing/forms/preview/recovery limitations/model-only preview note/create shortcut/26C boundary);
  `docs/user-guide/simulations.md` and `docs/user-guide/lattice.md` (post-save limitation/repair usage/open-template
  navigation); `docs/user-guide/parameterization.md` (remaining slice wording); `docs/user-guide/building.md` if the
  job-editor pointer changes; screenshot test names/baselines. No change to `data-contracts.md`, `contracts/**`,
  `docs/reference/project-format.md` shape, `docs/reference/diagnostics.md` codes, `docs/reference/cli.md` output
  contract, or any ADR in 26B; the design note is deleted before merge.

## 7. Non-goals, risks, and decisions

### Explicit deferred list

- Spec 26C: build-template editor (select parameterization + job template, name, default output name, signature/missing
  reference diagnostics, multiple templates + default), build panel/preflight/progress/cancel/log/stage/result/job
  table/build history, package writer/inspect/verify UI, local deploy/folder scripts, optional remote SSH/SFTP and
  SLURM/PBS helpers, and the build-action 99,999-job UI guard (26B reports `JOB019`/`JOB013` from shared validation but
  no build action exists).
- Spec 19 (extensions/CLI extensions), 20 (state/results/evaluation), 22 (Python), 27 (3D), 28 (run monitoring/MMCFE),
  31 (packaging/release), and any build/deploy orchestration outside 26C.
- No project schema/version/manifest/contract/JSON/`.msl`/`.mcs`/`.msr`/package/solver/CLI production change; no new
  diagnostic code; no new dependency/grid/chart/icon font; no extension/MMCFE config editor (extensions read-only).
- No template reorder (canonical ID sort), no automatic seed creation/persistence, no model-background defaults, no
  automatic template selection or parameterization binding (26C), no remote credentials, no cascade into build
  templates, and no automatic repair/auto-delete of loaded invalid data (recovery is always an explicit staged
  final-candidate commit/removal; non-job-template/unrelated errors stay blocked in their owning editor/26C).

### Risks

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Large trees/configs freeze the UI (up to 100 templates × 100 collections × 1,000 configs; 1,000 dopings/optimizers) | Builder | Collapsed collections materialize no configs; expanded rows in a virtualized `ListBox`; virtualized doping/optimizer tables; summary/preview off UI thread, debounced/cancelled; 99,999 jobs never materialized per-job; tests with large synthetic/sample project and collapsed-collection guard |
| Preview drift vs CLI/build library | Builder | One `JobTemplateWorkspaceService`/`BuildPreviewBuilder`/`JobTemplateExpander`/`ILatticePreviewService` path; UI projects DTOs only; owner-aware remap paths only; CLI/Packages/App parity tests compare totals/counts/dopings/charges/optimizers/ranges/fingerprint; model-only snapshot divergence explicitly labelled/help-tested |
| Diagnostic ownership/remap ambiguity (multi-config, duplicate doping IDs, `JOB016`, non-`JOB` filters) | Builder | Internal `JobTemplateCompiledChecks` returns owner-tagged diagnostics; per-config preview call context determines owner; switch on preview-path suffix/code fallback; structural filter by path domain/owner; stage keeps flat CLI paths; multi-config/duplicate-ID/`PROJ020`/unrelated-diagnostic tests; no public owned-diagnostic API |
| Loaded-invalid recovery unreachable across nodes/templates/references/other errors | Builder | Explicit recovery session stages across nodes/templates into an overlay and commits `RecoverJobTemplates`/`RemoveJobTemplates` final candidate once; build-template-referenced templates repairable but delete-blocked; unrelated non-job-template errors honestly blocked/named; multi-node/multi-invalid/batch/residual/undo tests; 26A precedent reconciled |
| Inheritance ambiguity / blank vs explicit zero/None/empty | Builder | Nullable settings with blank = inherit; explicit numeric 0 preserved for job overrides; flags override toggle with explicit `Flags.None`; instruction empty → null documented/tested limitation; extensions read-only preserved with clear repair; kind-change explicit staged clear transaction; Core canonicalizer/serializer tests and guard-removal tests |
| Seed identity/determinism and `duplicate-seed` semantics | Builder | No seed generated/persisted; effective seed source shown; `Duplicate seed` copy-HelpText pins inherited effective seed text only; domain-separated seed fingerprint over ordered job seeds with golden/independent tests; reviewer-confirmed decision recorded |
| Stale model/preview or late result | Builder | Model-hash keyed compiled handle; model-only compile; clear on model change; recompute on template edits; `Saved` no-op; snapshot/token discard; banner/compile action; tests pin invalidation |
| Undo/blocked-delete mistakes or unreachable invalid states | Builder | Whole-template candidate per commit, one undo; Core validation authoritative and tested against local guards; last config/collection and build-template deletion blocked with explanations; recovery overlay + final-candidate commit covers multi-node/multi-invalid; undo restores loaded invalid state and re-enters recovery; new template/collection forms always complete |
| Reachability/UX dead ends | Builder | New template/collection/config flows produce valid candidates; empty-simulation guidance; kind-change incompatible-config list links/atomic clear; created-from-simulation navigates via `NavigationRequested` to editor and is editable/deletable; Problems/usage/JOB020/Guid.Empty navigation reaches node/field or documented fallback; 25C post-save limitation removed; Build this template visibly disabled with 26C explanation |
| Advisory package-size estimate misleads or drifts from CLI | Builder | Clearly labelled `long` saturating upper-bound variable-payload estimate, Packages-owned formula on shared preview inputs, no report/hash/persist impact and no 26C/CLI promotion without owner/data-contracts contract decision; tests pin label/type/no-hash |
| Diagnostic/Problems boundary confusion | Builder | Structural `JOB`/`PROJ` in shared Problems and inline via coordinator; compiled `JOB` in editor preview and mapped inline paths with UI/help boundary note; no new codes; Open Problems action; reviewer-confirmed boundary |
| New public API baseline/compat drift | Builder | Minimal additions (`ProjectEditor.Update/Remove/RemoveJobTemplates/RecoverJobTemplates`, `BuildPreview` init props with defaults, `JobTemplateWorkspaceService` DTOs); internal owner-aware helper only; update `PublicAPI.Unshipped.txt`; ApiCompat/test gate; no shipped removal |
| Accessibility/icon/visual regressions | Builder | Follow interaction/visual contracts; vendored `clipboard-text` with provenance/checksum and node 26→28/geometry 28→29 updates; one-tab-stop virtualized tree with explicit depth/parent/expanded accessible names, nested scopes, focusable section targets, no generic tooltips, screenshots light/dark/HC/narrow; ToolTip/Typography/Icon tests |

### New dependencies and ADRs

No new NuGet/npm/Python/Rust dependency, no new library/grid/chart/icon package, no new contract/format. No new ADR is
needed: all choices reuse existing ADR 0003 (Avalonia/MVVM), ADR 0005 (seed derivation), ADR 0013 (versioning/public
API), and ADR 0020 (template ownership); the UI-only advisory estimate and the 26C shortcut seam are reversible
implementation decisions, not irreversible format/architecture decisions.

## 8. Round-1 review resolutions and remaining open questions

The first design review returned `changes-required` on `4408f91` (F1 Major, F2 Major, F3–F7 Minor) and confirmed
answers to the twelve prior open questions. This revision resolves all seven findings in the body:

| Finding | Resolution in this note |
| --- | --- |
| F1 loaded-invalid recovery unreachable | §2 "Loaded-invalid recovery": atomic recovery overlay (`JobTemplateRecoverySession`), Core `RemoveJobTemplates` batch final-candidate removal and `RecoverJobTemplates(updated, removed)` final-candidate atomic repair, `RecoverJobTemplates` never bypasses Core validation, explicit staged kind-change clear action, coverage of multi-node/multi-invalid/build-template-referenced/unrelated-error cases, honest blocked behavior for non-job-template/26C-owned errors, 26A precedent reconciliation, undo/save behavior, named `JobTemplateRecoveryTests` and Core tests, risk/docs updates |
| F2 diagnostic ownership/remapping unresolved | §4 "One compile session and one shared preview seam": internal owner-tagged `JobTemplateCompiledChecks` shared by stage and workspace service (stage keeps flat CLI paths), per-config preview call context attribution, path-suffix/code fallback remap, duplicate doping IDs/`JOB016` per-config disambiguation, explicit structural path-domain/owner filter and gate order keeping `PROJ020` while excluding unrelated/non-`JOB` diagnostics, builder payload-only reuse, multi-config/deterministic named tests, no public owned-diagnostic API/baseline change |
| F3 `JOB020` template-cap project path | §5 navigation: composed `JobTemplateProjectRouteHandler` (`IProjectNavigationRouteHandler`) in `ProjectNavigationTargetProvider` routes `project/{projectId}/jobTemplates` to the job-template editor with no duplicate `project` provider; `jobTemplate/Guid.Empty` and duplicate-ID paths documented/tested |
| F4 25C navigation seam/DI cycle | §4 25C "Navigation": reuses inherited `ModelDetailViewModel.RequestNavigation` → `NavigationRequested` → `ModelEditorViewModel.RequestNavigation` → document `NavigationRequested` → shell; no `INavigationService` injection into simulation editor/factory/detail/preview; affected files and updated `SimulationPreviewTests` named |
| F5 property grammar | §5: single plural grammar `collections/{collectionId}` / `configs/{configId}` in diagnostics, usage, and navigation; tests pin it |
| F6 memory label | §3 config detail and §4 config preview: **Estimated energy-table memory (advisory)** from `ModelStatistics.EstimatedMemoryBytes`, explicitly not lattice/job/package memory, same wording as 25C |
| F7 named evidence/planning gaps | One acceptance class `JobTemplateWorkspaceAcceptanceTests`; planned paths include `JobTemplateEditBuilder`, `IBuildTemplateShortcut`/`UnavailableBuildTemplateShortcut`, recovery session, project route handler, navigation seam; `SimulationPreviewTests` updated; `BuildPreview` defaults `0`/`0`/`string.Empty`; `long` saturating advisory estimate with no contract promotion; copy/pin `Duplicate seed` HelpText; kind-change link/atomic-clear route; flat tree accessible depth/parent/expanded state; node count 26→28 (geometry 28→29); model-only snapshot divergence note; extensions/empty-instruction limitations and tests |

The reviewer's confirmations are recorded as settled decisions:

1. **Review shape:** one change with ordered 26B1/26B2 commits under one completion review.
2. **`Duplicate seed`:** copy the effective inherited seed text into the staged explicit collection seed, never
   generate a seed; HelpText explicitly says so.
3. **Advisory package-size estimate:** `long`, clearly labelled, UI/Packages advisory only; never promoted to 26C
   preflight or CLI/report contract without an owner/data-contracts contract decision.
4. **Additive `BuildPreview` properties:** accepted with default initializers (`0`/`0`/`string.Empty`); CLI mapper
   unchanged.
5. **Model-only compile snapshot:** accepted for authoring/repair preview with explicit UI/help divergence note;
   project-wide structural errors remain in shared Problems.
6. **Compiled diagnostics home:** compiled-bound diagnostics stay in editor preview/inline; structural diagnostics
   stay in shared Problems; a compiled contributor is deferred (e.g. 26C).
7. **New forms:** uncommitted complete new-template/new-collection forms with explicit simulation and `10×10×10`
   defaults; valid new-config add; kind-change incompatible-config list links/atomically stages clearing.
8. **Extensions/instruction:** extensions read-only/preserved with clear repair; empty instruction cannot override a
   non-null inherited instruction (documented and tested limitation).
9. **Optimizer usage edges:** blocking/navigable `CellSite`/`Particle` usage accepted.
10. **Flat tree-list:** accepted with explicit accessible depth/parent/expanded-state names/help and tests.
11. **`Build this template`:** visible but disabled with the 26C explanation.
12. **Icon:** `jobTemplates` → Phosphor `clipboard-text` with provenance/checksum updates.

**Remaining open questions for the design reviewer:** none blocking. The round-2 review should verify the F1 atomic
recovery contract (especially the explicit kind-change clear overlay, build-template-referenced repair-only path,
and honest unrelated-error block) and the F2 owner-aware diagnostic mechanism/gate order; no decisions are deferred
to implementation beyond choosing the final wording of UI help strings and the exact vendored `clipboard-text`
checksum line.
