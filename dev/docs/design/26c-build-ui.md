# 26C — Build templates, package build/deploy UI, and build history

**Slug:** `26c-build-ui`. **Base:** `main` `aefe395f472fc5c96a1c160f083e91cf1330dae4` (includes 26A, 19C,
19D; does not yet contain 26B). **Extras:** `design-review`. This note is frozen before implementation, reviewed
working-only, and deleted before the merge. It is not a review record. This is the design phase only; no code was
added.

This design is the third slice of spec 26: the **build recipe, build execution, and local deploy surface** over
the existing spec-10/11/12 packages, job, compiler, parameterization, validation, writer, and verifier libraries.
It adds the build-template editor/selection/default, the shared preflight/build/preview panel, build history,
local deploy, HPC helpers, build diagnostics in Problems, the F5/Shift+F5/Ctrl+Shift+B commands, and the real
`IBuildTemplateShortcut` implementation. It introduces no project/package/state schema change, no model/compiler/
solver/CLI production change, no new diagnostic code, no new dependency, and no remote deploy. This revision
resolves the round-1 design review findings F1–F12 and records the owner decisions and reviewer confirmations.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md),
[`process/README.md`](../process/README.md), [`workflow.md`](../process/workflow.md),
[`reviews.md`](../process/reviews.md), [`discovery.md`](../process/discovery.md),
[`codebase-design.md`](../process/codebase-design.md), [`tdd.md`](../process/tdd.md),
[`gates.md`](../process/gates.md), [`security.md`](../process/security.md),
[`spec 26`](../specifications/spec-26-parameterization-job-templates-and-build-ui.md),
[`spec 10`](../specifications/spec-10-job-templates-and-supercells.md),
[`spec 11`](../specifications/spec-11-simulation-package-and-msl-writer.md),
[`spec 12`](../specifications/spec-12-build-orchestration-and-cli.md),
[`spec 07`](../specifications/spec-07-validation-and-diagnostics.md),
[`spec 19`](../specifications/spec-19-solver-cli-hpc-and-extensions.md),
[`spec 23A`](../specifications/spec-23a-workspace-and-project-lifecycle.md),
[`spec 25`](../specifications/spec-25-model-editors-energy-lattice-simulations.md),
[`spec 28`](../specifications/spec-28-run-monitoring-and-mmcfe-ui.md),
[`data-contracts.md`](../specifications/data-contracts.md), [`reference-build.md`](../specifications/reference-build.md),
[`quality-strategy.md`](../specifications/quality-strategy.md), [`parity-matrix.md`](../specifications/parity-matrix.md),
[`open-decisions.md`](../specifications/open-decisions.md),
[`ADR 0003`](../adr/0003-avalonia-mvvm-stack.md), [`ADR 0004`](../adr/0004-package-and-state-encoding.md),
[`ADR 0009`](../adr/0009-contract-manifest-and-contracts-library.md),
[`ADR 0011`](../adr/0011-immutable-package-and-results-store.md),
[`ADR 0013`](../adr/0013-format-compatibility-and-api-versioning.md),
[`ADR 0015`](../adr/0015-cli-parser-system-commandline.md),
[`ADR 0017`](../adr/0017-retire-persisted-reviews.md), [`ADR 0019`](../adr/0019-job-output-sharding.md),
[`ADR 0020`](../adr/0020-site-energies-are-parameterization-values.md),
[`ui-architecture.md`](../development/ui-architecture.md),
[`ui-interaction-contract.md`](../development/ui-interaction-contract.md),
[`ui-visual-contract.md`](../development/ui-visual-contract.md),
[`code-structure.md`](../development/code-structure.md), [`solver-architecture.md`](../development/solver-architecture.md),
`docs/reference/file-layout.md`, `README.md`, and the frozen 26B design note at
`cef5b50ae4caa02a54b069ea86d79d7b1597b22b` (`dev/docs/design/26b-job-templates.md`) plus the current 26B branch at
`6ada0f2` (ending as of `db61c2bea310038973f761f2e6ba81e08ec049a5` for the seam below).

## 1. Change boundary, sequencing, and 26B/25C integration

### Spec-26 slices and this change's boundary

Spec 26 remains three merged slices:

- **26A — parameterization workspace (implemented, `29c49df`):** template list/lifecycle, signature compatibility,
  site energies, pair/group/frequency editors, completeness/quality, rebase, JSON/CSV exchange. It still blocks
  deleting or repairing a build-template-referenced parameterization and names the 26C boundary.
- **26B — job-template editor (in progress on `change/26b-job-templates`; frozen design `cef5b50`, current branch
  `6ada0f2`, seam basis `db61c2b`):** the `model.jobTemplates` document/tree/detail editor, preview, recovery,
  navigation, usage, and 25C create-template navigation. Since `db61c2b` and still at `6ada0f2` it wires
  `JobTemplateExpansionPreviewViewModel.BuildTemplateAsync` to
  `IBuildTemplateShortcut.RequestAsync(selectedTemplateId)`, preserves untouched null entries in
  `RecoverJobTemplates`, and exposes `JobTemplateEditorViewModel.SelectNode`/`TryNavigate` plus the inherited
  `RequestSelection(Guid)`; its completion review fixes R3-1/R3-2 are in progress.
- **26C — build template, build/deploy UI, history (this change):**
  - the Core build-template CRUD/recovery operations and output-name stem validation;
  - the `build.workspace` document: build-template master-detail, signature/reference diagnostics, default
    marker, Build panel (preflight, options, monotonic stages/progress/ETA/cancel/log, success/failure/result,
    job table, inspect/verify/copy/open/log export), Deploy & history sections;
  - the shared GUI library path: additive in-memory `IBuildPipeline` entry points, `BuildTargetValidator`, a
    paged read-only package job reader in `Mocassin.Results`, and local deploy/HPC helpers in
    `Mocassin.Packages.Build.Deploy`;
  - the additive app-local `build` block in `mocassin.settings` (default build template and build history);
  - build diagnostics in Problems, completion notifications, the F5/Shift+F5/Ctrl+Shift+B commands, the reload
    gesture move, and the real `IBuildTemplateShortcut` registration;
  - usage-edge navigability for `JobTemplate → BuildTemplate` and `ParameterizationTemplate → BuildTemplate`;
  - all tests, API baselines, and documentation/status updates named in §6 and §7.

Explicitly deferred (not in 26C): remote SSH/SFTP deploy (kept deferred in `parity-matrix.md` and
`open-decisions.md`), spec 19 remote deploy, 26B job-template editing changes beyond the shortcut integration seam
described below, spec 27 (3D), spec 28 (run monitoring, notification center/actions, collection, analysis
dashboard, MMCFE UI, lattice recycle), spec 31 (packaging/release), any new solver/compiler/CLI production change,
any project/package/state/contract schema shape change, any new diagnostic code, result collection/`.msr` UI,
package append/rebuild, and any new dependency (NuGet, npm, Python, Rust, or icon package).

### Decision: dependency on 26B and the exact integration seam

The 26C implementation **must merge current `main` containing 26B before implementation/freeze**. 26C consumes
the merged 26B contracts and does not copy or re-implement them:

- **`JobTemplateWorkspaceService`** (`Mocassin.Packages.Jobs.Preview`) for model-only compile/signature state and
  the public `long` advisory `EstimatePackageBytes(BuildPreview)` (owner-approved for the 26C GUI preflight only,
  §3); `BuildPreview` including `FirstJobId`/`LastJobId`/`SeedFingerprint`; the shared
  `ILatticePreviewService`/`BuildPreviewBuilder`.
- **`IBuildTemplateShortcut`** (`App.ViewModels`, `bool IsAvailable`, `Task<bool> RequestAsync(JobTemplateId)`)
  and **`UnavailableBuildTemplateShortcut`**. At `db61c2b`/`6ada0f2`, `JobTemplateExpansionPreviewViewModel.
  BuildTemplateAsync` already invokes `buildShortcut.RequestAsync(selectedTemplateId)` when the preview is valid;
  26C therefore replaces only the DI registration with `BuildTemplateShortcut : IBuildTemplateShortcut`
  (`IsAvailable => true`), backed by the build workspace opener, and changes **no** 26B production file once the
  merged 26B has that wiring. If the final merged 26B still leaves the call as a no-op stub, 26C includes only the
  minimal call-site wiring (awaiting `RequestAsync(selectedTemplateId)` when `CanBuildTemplate`) and the 26C
  placeholder explanation/help text update in that one view model; it does not rework 26B editor behavior.
- **Shortcut semantics:** `RequestAsync(jobTemplateId)` returns `false` without opening anything when there is no
  active project. If one or more build templates reference that job template, it opens/activates the project's
  Build workspace, selects the default-marked matching template when present, else the first matching template in
  **canonical template order** (ascending `BuildTemplateId.Value`, the canonical project JSON order), switches to
  the **Build** section, and returns `true`; it does not mutate the project. If no build template references it,
  it opens/activates the Build workspace, switches to **Build template**, opens the uncommitted new-template form
  prefilled with that `JobTemplateId` and the sole project parameterization template when exactly one exists
  (otherwise blank with the picker/explanations), and returns `true`; nothing is committed or undone until the
  user applies the form.
- **`JobTemplateEditorViewModel` selection/navigation** uses the real `SelectNode`/`TryNavigate` seam and the
  inherited `RequestSelection(Guid)`/`jobTemplate/{templateId}` path; 26C assumes no new node-selection method.
  The project `project/{id}/jobTemplates` route handler (`IProjectNavigationRouteHandler`) is reused unchanged.
- **Recovery null preservation:** `db61c2b`/`6ada0f2` preserves untouched null job-template entries in
  `RecoverJobTemplates`; 26C mirrors that rule in `RecoverBuildTemplates` (§2/F7).
- **Usage edges:** 26B's `ModelUsageIndex` entries for `BuildTemplate → JobTemplate` and 26A's
  `BuildTemplate → ParameterizationTemplate` become `IsNavigable = true` with `ModelObjectRef.BuildTemplate(id)`
  paths; 26C does not change their blocking nature. 26B/A explanations that still say build-template editing is
  "deferred to 26C" are updated to point at the Build workspace; the owning job/parameterization editors still
  block deleting a referenced template (the user unlinks or edits it in Build first).
- **25C integration:** the created-from-simulation job template is editable in 26B and, after 26C, immediately
  buildable via the enabled **Build this template** button; the 25C usage edge (`simulation → job template`) and
  deletion block stay owned by 25C/26B. No 25C production code change is needed.
- **Sequencing:** 26B is not on `main` at this design freeze. Implementation begins only after
  `change/26b-job-templates` is merged to `main` and synced into `change/26c-build-ui`; if the final merged 26B
  public/app seam differs materially from `cef5b50`/`db61c2b`/`6ada0f2` (for example the shortcut signature/wiring,
  navigation path, or preview DTO shapes), revise and re-freeze this design note before implementing. The
  implementation freeze merges `main` again and runs `./tools/verify.sh all --require` once. This design phase
  runs only `./tools/verify.sh docs --require`.

### Decision: one Build workspace document with sections, not edits to 26A/26B workspaces

A project has **one** new editor document for the build surface, `build.workspace` (**Build**), owned by one
descriptor (`buildTemplate` domain, title "Build", object noun "build template"). Build templates are not embedded
in 26A's parameterization detail or 26B's job-template tree: a build recipe links templates from two other
authorship surfaces and also owns the non-project build options, progress, result, deploy, and history. The Build
workspace is a master-detail document with a virtualized build-template list and a sectioned detail:

- **Build template** section: selected/new build-template form, signature check, missing-reference diagnostics,
  default marker, links to the referenced job/parameterization editors;
- **Build** section: effective selection/preflight summary, options, stage list/progress/ETA/cancel, log, result,
  actions, and paged job table;
- **Deploy and history** section: local deploy, HPC helper, and the per-project history list.

Build runs are owned by an app-internal per-project build coordinator owned by the open Build workspace document
for that project (one `DocumentKey` per project, so there is at most one; not a modal progress dialog, and disposed
when the Build document closes, which cancels an active build and clears its transient build-diagnostics
contribution). It observes the session `EditCoordinator` so the Build section stays live while the user edits
other documents, and completion notifications can fire from the background. The document is a new custom document
view following the 26B tree/detail document pattern; it reuses the shared editor table, action row, splitter,
banners, toolbar, section-selector, and card language. The shell document tab strip stays the existing single-row
tabs; the Build workspace's internal navigation uses its section selector, not a new `TabControl` or tab variant.

### Planned paths (structure-policy compliant; single-type files)

All planned folders respect `maxFilesPerFolder: 20`, depth ≤ 4, max 800 lines/file, namespace = folder, and
single-type naming. Current counts are checked: `Settings/` and `Editors/Parameterization/` are already at 20
direct `.cs` files, so their new files go in named subfolders.

- **Core:**
  - `src/dotnet/Mocassin.Core/Editing/ProjectEditor.BuildTemplates.cs` (partial of `ProjectEditor`:
    `AddBuildTemplate`, `UpdateBuildTemplate`, `RemoveBuildTemplate`, `RemoveBuildTemplates`,
    `RecoverBuildTemplates`);
  - `src/dotnet/Mocassin.Core/Project/ProjectValidator.cs` (output-name stem validation with existing `PROJ020`);
  - `src/dotnet/Mocassin.Core/PublicAPI.Unshipped.txt`.
  - No change to `BuildTemplate`, `ProjectJson`, the `buildTemplate` JSON shape, the project schema, or the
    `PROJ` code set.
- **Packages:**
  - `src/dotnet/Mocassin.Packages/Build/IBuildPipeline.cs`, `Build/BuildPipeline.cs`: additive in-memory
    `BuildProjectAsync` and `BuildProjectToCompletionAsync` sharing every stage with the file entry; no change to
    `BuildRequest`, `BuildResult`, `BuildEvent`, `BuildSelection`, `BuildPreview`, `BuildSelectionResolver`,
    `BuildPathResolver`, or `BuildScheduler` shape;
  - `src/dotnet/Mocassin.Packages/Build/BuildTargetValidator.cs`, `Build/BuildTargetCheckResult.cs`: shared
    target-path pre-check for the GUI (direct `Build/` count 12 → 14);
  - `src/dotnet/Mocassin.Packages/Build/Deploy/` (8 direct single-type files, namespace
    `Mocassin.Packages.Build.Deploy`): `PackageDeploymentService.cs`, `PackageDeployRequest.cs`,
    `PackageDeployResult.cs`, `PackageDeployValidationResult.cs`, `HpcScriptGenerator.cs`,
    `HpcScriptRequest.cs`, `HpcScriptResult.cs`, `HpcScriptKind.cs`;
  - `src/dotnet/Mocassin.Packages/PublicAPI.Unshipped.txt`.
- **Results:**
  - `src/dotnet/Mocassin.Results/Packages/IMslPackageJobReader.cs`, `MslPackageJobReader.cs`,
    `PackageJobInfo.cs`, `PackageJobPage.cs` (direct count 5 → 9);
    `Packages/Internal/PackageJobReader.cs`; `PublicAPI.Unshipped.txt`. No change to `IMslPackageInspector`,
    `IPackageVerifier`, `PackageInspection`, `PKG` codes, or package verification behavior.
- **App view models — `Mocassin.App.ViewModels/Editors/Build/` (19 direct files, namespace
  `Mocassin.App.ViewModels.Editors.Build`):**
  - document/workspace/template composition: `BuildWorkspaceDocumentViewModel.cs` (F14: in the same
    `Editors.Build` namespace/folder as its view so `ViewLocator` resolves it by convention),
    `BuildWorkspaceEditorViewModel.cs` plus partials `BuildWorkspaceEditorViewModel.Templates.cs`,
    `.Compile.cs`, `.Preflight.cs`, `.Run.cs`, `.Refresh.cs`, `.Navigation.cs`, `.Recovery.cs` (8 files; all
    partials share the type's folder/namespace), `BuildWorkspaceEditorViewModelFactory.cs`,
    `BuildTemplateDetailViewModel.cs`, `BuildTemplateOptionViewModel.cs`, `BuildEditBuilder.cs`,
    `BuildRecoverySession.cs`;
  - seams/openers: `IBuildWorkspaceSource.cs`, `BuildWorkspaceSource.cs`, `IBuildWorkspaceOpener.cs`,
    `BuildWorkspaceOpener.cs`, `BuildTemplateShortcut.cs`;
  - subfolders (each under 20):
    - `Editors/Build/Preflight/` (namespace `...Editors.Build.Preflight`): `BuildPreflightViewModel.cs`;
    - `Editors/Build/Execution/` (namespace `...Editors.Build.Execution`): `ProjectBuildCoordinator.cs`,
      `BuildRunViewModel.cs`, `BuildStageViewModel.cs`, `BuildLogEntryViewModel.cs`,
      `BuildResultViewModel.cs`, `BuildJobTableViewModel.cs`, `BuildEtaEstimator.cs`, `BuildSummaryFormatter.cs`,
      `BuildLogFormatter.cs` (9 files);
    - `Editors/Build/Deploy/` (namespace `...Editors.Build.Deploy`): `BuildDeployViewModel.cs`,
      `BuildHistoryViewModel.cs`, `BuildHistoryEntryViewModel.cs` (3 files).
- **App view models — other folders:**
  - `Documents/DocumentKinds.cs` (`BuildWorkspace`); no document view model lives in `Documents/` in 26C because
    `ViewLocator` maps `.ViewModels.Documents.*` to `.Views.Documents.*` (F14); the Build document view model is
    `Editors/Build/BuildWorkspaceDocumentViewModel.cs` and its view is
    `Views/Editors/Build/BuildWorkspaceDocumentView`, so `ViewLocator` maps
    `Mocassin.App.ViewModels.Editors.Build.BuildWorkspaceDocumentViewModel` to
    `Mocassin.App.Views.Editors.Build.BuildWorkspaceDocumentView` with no ViewLocator/DataTemplate edit. 26B
    moved its own job-template document view under `Views/Documents` by `6ada0f2`; 26C still implements its own
    conforming `Editors/Build` document pair and relies on no 26B document-view detail.
  - `Editors/Navigation/ModelEditorDocumentViewModelFactory.cs` (special-case `build.workspace` to
    `BuildWorkspaceDocumentViewModel`, as 26B does for `model.jobTemplates`),
    `Editors/Navigation/BuildTemplateNavigationTargetProvider.cs`,
    `Editors/Navigation/BuildTemplateProjectRouteHandler.cs`,
    `Editors/Navigation/BuildCommandRegistrar.cs` (direct count 6 → 9);
  - `Editors/ModelEditorDomains.cs` (`BuildTemplate`, `BuildWorkspaceEditor`, `AllBuildTemplates`, `All`),
    `Editors/ModelUsageIndex.cs`/`ModelObjectRef.cs` (navigability/paths), `Editors/Parameterization` boundary
    text/tests; `Editors/Parameterization/Signatures/ParameterizationSignatureStatusClassifier.cs` (new
    subfolder; `Editors/Parameterization/` direct count remains 20) shared by 26A and 26C, with the existing 26A
    call sites updated to use it (`Editors/Parameterization/ParameterizationWorkspaceEditorViewModel.cs`,
    `ParameterizationWorkspaceEditorViewModel.Helpers.cs`, `ParameterizationTemplateDetailViewModel.cs`);
  - `Diagnostics/IBuildDiagnosticsService.cs`, `Diagnostics/BuildDiagnosticsService.cs` (direct count 11 → 13);
    updates to `Diagnostics/ProblemsChannelViewModel.cs`, `Diagnostics/DiagnosticItemViewModel.cs` (`build`
    source);
  - `Settings/Build/` (new subfolder, namespace `Mocassin.App.ViewModels.Settings.Build`, 6 single-type files):
    `BuildSettings.cs`, `BuildProjectSettings.cs`, `BuildHistoryEntry.cs`, `BuildHistoryOutcome.cs`,
    `IBuildSettingsService.cs`, `BuildSettingsService.cs`; existing `Settings/` direct files remain 20 and are
    edited in place (`AppSettings.cs`, `SettingsDefaults.cs`, `AppSettingsValidator.cs`,
    `Json/AppSettingsJsonReader.cs`, `ISettingsService.cs`, `SettingsService.cs`, `Dialog/SettingsViewModel.cs`);
  - other internal writers updated to `ISettingsService.MutateAsync` where they originate field-level updates:
    `Shell/ShellViewModel.Presentation.cs` (layout/theme and `project.reload` gesture), `Projects/
    ProjectSessionService.cs`, `Projects/RecentProjectsViewModel.cs`, `Views/Platform/AvaloniaStorageService.cs`
    (also adds `PickSavePackageAsync`), `Dialogs/IStorageService.cs` (adds `PickSavePackageAsync`);
  - `Icons/IconKeys.cs`; `Editors/JobTemplates/JobTemplateExpansionPreviewViewModel.cs` only if the merged 26B
    call-site check requires the permitted minimal wiring; `Editors/JobTemplates` and `Editors/Parameterization`
    usage/navigation tests.
- **App views — `Mocassin.App.Views/Editors/Build/` (6 views, namespace `Mocassin.App.Views.Editors.Build`):**
  `BuildWorkspaceDocumentView.axaml(.cs)`, `BuildTemplateDetailView.axaml(.cs)`,
  `BuildPanelView.axaml(.cs)`, `BuildDeployHistoryView.axaml(.cs)`, `BuildJobTableView.axaml(.cs)`,
  `BuildRecoveryBannerView.axaml(.cs)`. **F18 direct-composition decision:** `BuildWorkspaceDocumentView`
  directly composes the three section views with explicit bindings/visibility rather than resolving them through
  `ViewLocator` or a `ContentControl` DataTemplate: `BuildTemplateDetailView` is bound to the workspace's
  `Detail` (`BuildTemplateDetailViewModel`), `BuildPanelView` is bound to the workspace editor and its child
  regions bind `Editor.Preflight` (`BuildPreflightViewModel`), `Editor.Run` (`BuildRunViewModel`),
  `Editor.Result` (`BuildResultViewModel`), and `Editor.JobTable` (`BuildJobTableViewModel`), and
  `BuildDeployHistoryView` is bound to the workspace editor and its regions bind `Editor.Deploy`
  (`BuildDeployViewModel`) and `Editor.History` (`BuildHistoryViewModel`). No `BuildPanelViewModel` or
  `BuildDeployHistoryViewModel` types are added (so `Editors/Build` stays 19 direct files), and
  `BuildWorkspaceDocumentView` switches the three named section hosts by `IsVisible` bound to the selected
  section. `BuildJobTableView` is directly composed inside `BuildPanelView` (DataContext `Editor.JobTable` /
  `BuildJobTableViewModel`), and `BuildRecoveryBannerView` is directly composed in the document/panel (DataContext
  bound to the workspace recovery properties); neither is ViewLocator-resolved even though `BuildJobTableViewModel`
  lives in the `Execution` subfolder. The only ViewLocator-resolved pair remains the document
  (`BuildWorkspaceDocumentViewModel` ↔ `BuildWorkspaceDocumentView`). `Icons/Icons.axaml`, `Icons/IconsProvenance.md`, `NOTICE.md` for the `build`
  glyph (`hammer`); updated visual baselines.
- **App composition / test support:**
  - `src/dotnet/Mocassin.App/Composition/AppServiceRegistration.cs` (register `IBuildWorkspaceSource`/
    `BuildWorkspaceSource`, `IBuildDiagnosticsService`/`BuildDiagnosticsService`, `BuildWorkspaceOpener`/
    `IBuildWorkspaceOpener`, `PackageDeploymentService`, `HpcScriptGenerator`, `IMslPackageJobReader`/
    `MslPackageJobReader`, `IBuildSettingsService`/`BuildSettingsService`, `BuildTemplateShortcut` replacing
    `UnavailableBuildTemplateShortcut`, build editor factory, navigation provider, project route handler, builder
    explorer root, a generic `ModelEditorCommandRegistrar` registration for
    `ModelEditorDomains.AllBuildTemplates` (so its existing `model.open.buildTemplate` command is registered),
    and a concrete `BuildCommandRegistrar` for `build.run`/`build.cancel`/`build.pickTemplate`);
  - `src/dotnet/Mocassin.App/Composition/AppHost.cs` (keep the existing
    `GetServices<ModelEditorCommandRegistrar>()` registration loop, which now includes
    `AllBuildTemplates`; explicitly resolve and call `Register()` on the concrete `BuildCommandRegistrar`
    alongside it);
  - `src/dotnet/Mocassin.App.Views/Platform/AvaloniaStorageService.cs` (`PickSavePackageAsync` with `.msl` file
    type and last save directory) and `src/dotnet/Mocassin.App.Tests/TestSupport/FakeStorageService.cs` (same
    picker member and configurable path).
- **Tests / test doubles:** named in §6 (includes new `BuildTargetParityTests` in CLI tests, updated
  `src/dotnet/Mocassin.Cli.Tests/Build/ScriptedBuildPipeline.cs` implementing the two additive
  `IBuildPipeline` methods for preview/in-memory calls, updated `Editors/Transitions/TransitionEditorNavigationTests.cs`
  descriptor-set/`All` expectations for `AllBuildTemplates`, ViewLocator/shell render tests, and settings/deploy
  metacharacter tests). **Docs:** named in §7 (includes `README.md`, `spec-23a`, `docs/reference/file-layout.md`). No edit to
  `contracts/**`, `data-contracts.md` shape, `docs/reference/cli.md`, `.msl`/`.msr`/`.mcs` docs, or any ADR.

## 2. Domain, data, and operation contracts

### Reused build-template record and validation

The GUI edits the existing project-resident `BuildTemplate(BuildTemplateId Id, string Name, JobTemplateId
JobTemplateId, ParameterizationId ParameterizationId, string OutputName)` with **no field or schema change**.
`buildTemplates` remains canonical sorted by `BuildTemplateId`; IDs are `BuildTemplateId.New()` UUIDv7 for adds;
existing IDs are stable across edits/undo/redo.

Diagnostics use only existing codes:

| Rule | Code / path |
| --- | --- |
| Empty/whitespace name | `PROJ020` error, `buildTemplate/{id}/name` |
| Empty/whitespace output name or output name containing `/`, `\`, or `..` | `PROJ020` error, `buildTemplate/{id}/outputName` |
| Missing/unknown job template reference | `PROJ010` error, `buildTemplate/{id}/jobTemplateId` |
| Job template ID points to another domain | `PROJ011` error, `buildTemplate/{id}/jobTemplateId` |
| Missing/unknown parameterization reference | `PROJ010` error, `buildTemplate/{id}/parameterizationId` |
| Parameterization ID points to another domain | `PROJ011` error, `buildTemplate/{id}/parameterizationId` |
| Duplicate build-template ID | `PROJ003` error, `buildTemplate/{id}` |
| Null build-template element | `PROJ002` error, `buildTemplate/Guid.Empty` |

The output-name stem rule is an additive Core `ProjectValidator` check using the existing `PROJ020` metadata code
and matching `BuildPathResolver` exactly (separators and `..` are rejected, `.msl` suffix optional, spaces allowed).
No new diagnostic code is introduced. The Project JSON/manifest schema and `ProjectJson` shape do not change.

**Name/output-name uniqueness resolution.** Template names and output names are not project-unique in Core:
templates are selected by ID, and two recipes may intentionally use the same output name. Editor Add/Duplicate
generate case-insensitively unique names (`Build template`, `Build template 2`, …) and unique safe output stems
(`<project stem>`, `<project stem> 2` for Add; `<output>-copy`, `<output>-copy 2` for Duplicate), so generated
records are unambiguous; a manual duplicate name or output name is accepted (no invented error/warning code), and
an existing output target is caught as a build target conflict unless Overwrite is selected. The detail form shows
a non-blocking note when another build template uses the same output stem; it is not a diagnostic.

**Signature check.** The build-template editor's Signature column/status is derived from the referenced
parameterization template's stored `modelSignature` compared with the current compiled-model signature using the
same shared `ParameterizationSignatureStatusClassifier` as 26A (`Incompatible` if the template is structurally
invalid/incompatible; `Unknown` when no compiled session exists; `Current` on match; `Stale` on mismatch). The
Build workspace has an explicit model-only **Compile model**/**Cancel** action backed by the merged 26B
`JobTemplateWorkspaceService.Compile` (model-only snapshot with parameterizations/job templates/build templates
withheld), keyed by `IProjectModelHasher.ComputeModel`; a model change invalidates the compiled signature and shows
"The model changed — compile to check signatures." The signature status is not a diagnostic code; a stale
template's build failure is reported by the existing `PRM` diagnostics from the build pipeline's parameterization
stage. Missing referenced templates show the `PROJ010`/`PROJ011` diagnostics inline and in Problems.

### Additive Core operations

In `Mocassin.Core.Editing.ProjectEditor` (`PublicAPI.Unshipped.txt`), mirroring 26A/26B:

- `AddBuildTemplate(Project, BuildTemplate)`: one `Apply(..., "Add build template", ...)`; duplicate ID is
  rejected by Core `PROJ003`; same-value/duplicate candidates change nothing. One undo entry.
- `UpdateBuildTemplate(Project, BuildTemplate)`: unknown ID returns the existing `Unknown` result (`PROJ010` at
  `buildTemplate/{id}`); replaces the record with the candidate (authored array order preserved, canonical write
  sort by ID unchanged); same-value candidate is a no-op; one undo.
- `RemoveBuildTemplate(Project, BuildTemplateId)`: unknown ID returns `PROJ010`; removes only that record; nothing
  references a build template, so no block; one undo.
- `RemoveBuildTemplates(Project, ImmutableArray<BuildTemplateId>)`: non-empty distinct array required
  (`ArgumentException` on default/empty/duplicate, like `RemoveParameterizationTemplates`); unknown ID returns
  `PROJ010` without mutation; removes all addressed templates in one final-candidate `Apply` named
  "Remove build templates"; one undo; a residual candidate error rejects the whole batch.
- `RecoverBuildTemplates(Project, ImmutableArray<BuildTemplate> updated, ImmutableArray<BuildTemplateId>
  removed)`: final-candidate atomic repair/removal for the recovery session, same argument and residual rules as
  26B's `RecoverJobTemplates` at `db61c2b` (at least one update/removal; duplicate/null update IDs, duplicate
  removal IDs, or an ID in both arrays are programmer/validation errors; unknown update/removal IDs return
  `PROJ010`; replaces updates in place and removes the listed IDs, then one `Apply(..., "Recover build templates",
  ...)`; it does not bypass validation; one undo; residual diagnostics reject with no change). **Null-element
  preservation (F7):** the recovery array builder preserves every untouched entry including null entries
  (`builder.Add(template!)`), never silently dropping an unaddressed null element; no supported operation can
  address a null entry (it has no ID), so a null element is always preserved, still raises `PROJ002`, and rejects
  the final candidate. A null-element or duplicate-identity project is an identity blocker in the editor and is
  not a repair target.

All UI structural actions and form Applies are one `AddBuildTemplate`/`UpdateBuildTemplate`/`RemoveBuildTemplate`
(or `RecoverBuildTemplates` in recovery) commit through `ProjectEditCoordinator.Apply`: one edit, one undo, Core
authoritative, local pre-checks agree with Core rejection. Read-only sessions return `ReadOnly` and leave undo,
dirty state, and save point untouched.

### Build workspace recovery (loaded-invalid projects)

The editor uses the same final-candidate recovery pattern as 26B:

- **Trigger:** shared structural validation reports an error whose path is in the `buildTemplate` domain
  (including `PROJ020` name/output-name, `PROJ010`/`PROJ011` references). Duplicate build-template IDs (`PROJ003`)
  and null elements (`PROJ002`, `buildTemplate/Guid.Empty`) are project-identity blockers: the workspace enters a
  blocked/recovery banner naming them and points to Problems/JSON editing; it never invents an ID rewrite or
  silently removes duplicates, matching 26A/26B. In this view-only recovery state staging, Add/Remove/Duplicate,
  form Apply, and Apply recovery are disabled with the blocker named.
- **Overlay:** for repairable build-template errors, a `BuildRecoverySession` overlays the committed project;
  edits to existing template forms and staged removals of existing templates live in the overlay without
  coordinator writes, undo, or dirty state. **Whole-template Add and Duplicate are disabled in recovery mode**
  (they cannot clear existing errors), matching 26B. Build/preflight is disabled with "Apply recovery to build."
  **Apply recovery** computes `updates` and `removed` and calls the coordinator with
  `editor.RecoverBuildTemplates(project, updates, removed)`; acceptance commits all staged updates/removals in one
  undo and exits recovery; rejection (residual error, unrelated model/parameterization/job-template error, invalid
  identity) leaves project/undo untouched, keeps the overlay/selection, and shows the Core diagnostics inline/by
  row. **Discard recovery** drops the overlay. **Remove all invalid unreferenced build templates** stages removal
  of every invalid non-identity build template as one batch. Undo after recovery restores the loaded invalid state
  and re-enters recovery. A foreign edit, undo/redo, document replacement/reload, or validation change while an
  overlay is staged discards the overlay and rebuilding from the new project re-enters recovery if errors remain.
- **Unrelated errors:** because Core validates the whole project, a model/parameterization/job-template error
  rejects every build-template normal edit and recovery commit; the banner names the owning domain/codes and
  points to Problems/that editor. The build-template editor never bypasses Core and does not repair other domains.
  This mirrors 26B honestly.

### Default build template marker and build history storage (owner-confirmed, app-local)

**Decision (owner-confirmed via review): app-local, in the versioned `mocassin.settings` document; no
project/schema/ADR change.** The project file stays byte-shape identical, `viewSettings` is not misused (it is
camera/3D view state), and the CLI selection token space is unchanged. Add one additive top-level `build` block at
`schemaVersion = 1`:

```json
"build": {
  "projects": [
    {
      "projectId": "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f",
      "projectPath": "C:\\work\\ceria.mocprj",
      "lastUsedUtc": "2026-12-27T12:00:00.0000000Z",
      "defaultBuildTemplateId": "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d6b01",
      "history": [
        {
          "completedUtc": "2026-12-27T12:00:00.0000000Z",
          "outcome": "succeeded",
          "packagePath": "C:\\work\\ceria.msl",
          "buildTemplateId": "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d6b01",
          "buildTemplateName": "KMC build",
          "jobCount": 6,
          "sizeBytes": 12345,
          "durationMs": 842,
          "verification": "passed"
        }
      ]
    }
  ]
}
```

**Exact field contract (F4/F8):**

| Field | Type / rule |
| --- | --- |
| `build` | additive object; absent/empty loads as `{ projects: [] }`; always written on next settings write |
| `projects` | array, max **50**; canonical write order ascending `projectId` (`D` lowercase, ordinal `StringComparer.Ordinal`); older projects pruned by smallest `lastUsedUtc` |
| `projectId` | required UUID (`D` lowercase); duplicate project entries: later entry is dropped with a warning |
| `projectPath` | string or null (last known path, display only; not identity) |
| `lastUsedUtc` | canonical UTC timestamp serialized by `UtcDateTimeOffsetJsonConverter` as `yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'`; updated on default/history change; missing/invalid falls back to the newest history `completedUtc` or `DateTimeOffset.MinValue` with a warning |
| `defaultBuildTemplateId` | UUID string or null; invalid Guid falls back to null with a warning; app-local marker (§ below) |
| `history` | array, max **20 entries per project**, canonical newest-first by `completedUtc` descending (stable tie by prior order); oldest entries pruned beyond 20 |
| `history.completedUtc` | required canonical UTC timestamp, same `UtcDateTimeOffsetJsonConverter` `yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'` format; missing/invalid drops the entry with a warning |
| `history.outcome` | required string enum `succeeded`, `failed`, `cancelled`, `verificationFailed`; unknown drops the entry with a warning |
| `history.packagePath` | string or null; published path when published, resolved target path when known, null when unresolved; empty string normalizes to null with a warning |
| `history.buildTemplateId` | UUID string or null (identity snapshot; tells whether the template still exists; not used to resolve selection) |
| `history.buildTemplateName` | string or null (display snapshot at build time, retained after rename/deletion) |
| `history.jobCount` | integer ≥ 0 or null; invalid/negative falls back to null with a warning |
| `history.sizeBytes` | integer ≥ 0 or null; invalid/negative falls back to null with a warning |
| `history.durationMs` | integer ≥ 0 or null; invalid/negative falls back to null with a warning |
| `history.verification` | string enum `passed`, `failed`, `skipped`; writer always emits one of these (`skipped` when verification did not complete, including cancellation before or during verify); tolerant reader accepts null/unknown as `skipped` with a warning |

- **Serialization/caps/tolerance:** source-generated `AppSettingsJsonContext` camelCase, nulls emitted
  (`DefaultIgnoreCondition.Never`), UUID lowercase hyphenated, timestamps serialized by the existing
  `UtcDateTimeOffsetJsonConverter` (`yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'`: UTC with seven fractional digits and a
  literal `Z`; reader uses `DateTimeOffset.TryParse(... AssumeUniversal | AdjustToUniversal)` so offset inputs
  normalize to UTC), matching the settings JSON example and `RecentFile.LastOpenedUtc`; `SessionSettings.SavedUtc`
  is unchanged in 26C (no converter change). History is newest-first, projects sorted canonically by `projectId`
  after pruning. The existing atomic
  settings write, 4 MiB cap, and failure behavior apply. `AppSettingsJsonReader` reads the block tolerantly:
  missing block is empty; non-object block warns and clears; non-array `projects`/`history` warns and clears; wrong
  field types fall back/drop per the table; unknown keys are ignored; caps are enforced (warnings when capped);
  `AppSettingsValidator` normalizes and re-sorts. No schema bump (`schemaVersion` stays 1).
- **Shared settings write gate (F11):** `ISettingsService` gains an app-internal
  `Task<AppSettingsSaveResult> MutateAsync(Func<AppSettings, AppSettings> mutate, CancellationToken = default)`.
  `SettingsService` owns one `SemaphoreSlim` write gate shared by `UpdateAsync`, `MutateAsync`, and
  `AddRecentFileAsync`: `MutateAsync` reads `Current` inside the gate, applies the mutation to the latest document,
  normalizes, persists, updates `Current`, and raises `Changed`. `UpdateAsync` remains the whole-document write
  path for tests/imports and uses the same gate. `BuildSettingsService` uses `MutateAsync` for default/history
  updates and has no separate lock; `SettingsViewModel.SaveAsync` uses `MutateAsync(current => current with { its
  dialog fields, Build = current.Build, Session = current.Session, ... })`; every other internal field-level writer
  (`ShellViewModel.Presentation` layout/theme, `ProjectSessionService` session/recent fields,
  `RecentProjectsViewModel`, `AvaloniaStorageService` paths) uses `MutateAsync` too, so a settings-dialog save and
  a build completion cannot overwrite each other's block. Tests cover concurrent save/build updates with a
  blocking settings store and assert both survive.
- **Default marker semantics:** at most one default build-template ID per project. It is set only by the explicit
  **Set as default** action (or automatically when the first template of a project is created), is ignored/cleared
  when the referenced template no longer exists, and clearing/deleting it does not auto-promote another template
  (with exactly one remaining template that template is the effective fallback anyway). Project undo/redo does not
  restore or revert the marker; it is a UI preference, not an undoable project edit. In a read-only project,
  template edits are disabled but **Set as default** (local preference) and build/deploy remain allowed.
- **History semantics:** every terminal build attempt appends one entry with the injected clock time, the exact
  outcome, the package/target path when known, template ID and name snapshot, job count/size/duration when
  available, and verification result. Preflight/inspect/verify do not append history. History is loaded on
  workspace open, newest first, bounded to 20, and **not portable across machines or clones**; it is keyed by
  `projectId` (so Save As/reopen on the same machine finds it, and a missing package path is shown honestly with
  package actions disabled). A settings save failure is reported as a non-fatal inline/log warning and never
  changes the build outcome. `BuildSettingsService` updates `lastUsedUtc`, prunes caps, and preserves unrelated
  blocks atomically through `MutateAsync`.
- **Documentation (F4):** update `dev/docs/specifications/spec-23a-workspace-and-project-lifecycle.md` §6.1
  (normative `mocassin.settings` v1 JSON/table/rule, replacing the “There are no other keys or nesting levels in
  v1.” sentence with the additive `build` block and its rules), `docs/reference/file-layout.md` (`mocassin.settings
  v1` JSON/table/additive-fields note), `docs/user-guide/settings.md` (build/default/history behavior,
  non-portability, caps), `README.md` (current-state prose and area table), and `docs/user-guide/building.md`.
  `parity-matrix.md` keeps Build history optional (`N`) with the app-local note. No project schema extension, no
  new file store, no ADR is required (an additive application-local preference/history block under ADR 0003's
  settings rule, like `session` and `autosave`; a project-resident marker/schema field was rejected as
  cross-machine-contract churn and an unrequested format change).

### Selection resolution parity and GUI defaults

The GUI uses the same `BuildSelectionResolver`/`BuildPathResolver` as the CLI and never invents a second
selection rule. The Build workspace's effective selection is:

1. The explicitly selected build template row, if any and still present;
2. Else the valid app-local default marker for the project;
3. Else the single project build template (the CLI auto-select rule);
4. Else `null` — the resolver's own project-defaults path: the single project job template and the single project
   parameterization, or the implicit default parameterization when the project has none, or ambiguity.

**Canonical template order (F8):** where a deterministic "first" is needed (e.g., the build-template shortcut's
multiple matching templates), order is ascending `BuildTemplateId.Value` — the same canonical project JSON order.
The GUI passes the selected effective `BuildTemplateId` explicitly to `BuildRequest` when steps 1–3 yield a
template; otherwise it leaves `BuildTemplateId = null` so the resolver applies CLI project-default selection. GUI
has no per-run `--job-template`/`--parameterization` override pickers in 26C: the build template is the recipe, and
project defaults cover the no-build-template case (for example `samples/jobs/ceria-temperature-sweep.mocprj`, one
job template and zero parameterizations -> implicit default). `--template`/`--job-template`/`--parameterization`
CLI semantics and `data-contracts §5.7.1` are unchanged; in particular the app-local default marker does **not**
change CLI auto-selection (several build templates without `--template` remain `CLI004`). When several templates
exist and no marker/selection exists, GUI shows a selection message and disables Build until the user selects or
marks one; `Ctrl+Shift+B` opens the picker. The Build panel reports the **effective** selection from the pipeline result
(`BuildResult.Selection`), including implicit-default parameterization and `OutputName`; `BuildSelection` has no
resolved path field, so the effective target path is panel-computed via `BuildPathResolver` (for preflight/target
check) and a published full build shows `BuildResult.Package.Path` (F17, §3), matching `build-v1` effective
selection names.

### Build request options and output

The Build panel exposes exactly:

- **Output path:** text field + **Browse…** (`IStorageService.PickSavePackageAsync`, `.msl`); default is
  `BuildPathResolver`'s result (build template `OutputName` stem + `.msl` in the project directory, else
  `<project-stem>.msl`). Blank means the computed default; an explicit path is resolved by the same
  `BuildPathResolver.TryResolve(session.Path, panelOutputPathField, effectiveBuildTemplate, ...)` call with
  full-path resolution (same as CLI `-o`). The panel computes and shows this effective target path from the
  resolver (the pipeline result `BuildSelection` does not carry it, F17); the full-build request passes that
  resolved absolute path as `BuildRequest.TargetPath`, and the published result displays
  `BuildResult.Package.Path`.
- **Overwrite (force):** unchecked by default; maps to `BuildRequest.Overwrite`; the CLI `--force` behavior.
- **Compact Zstd:** unchecked by default; maps to `BuildRequest.Compact` (quality 9 + vacuum).
- **Partial job range:** text field default `all`; uses `JobSelection.ValidateSyntax` for immediate inline syntax
  feedback and the pipeline's full `JobSelection.Parse` after expansion; the effective canonical expression and
  expanded/selected counts come from `BuildResult` (never recomputed in the UI).
- **Parallelism:** integer expression field defaulting to the platform processor count supplied by the app (not
  `Environment` in ViewModels), `1..256`; maps to `BuildRequest.MaxDegreeOfParallelism` (compile and
  lattice-generation concurrency; output order and hashes stay identical for any value).

No `WarningsAsErrors` control is added in 26C (CLI-only flag; UI shows warnings rather than promoting them).
Preflight uses the shared pipeline preview request with `TargetPath = null` (see §3); changing output
path/overwrite/compact/parallelism does not re-run preflight. The target pre-check
(`BuildTargetValidator.Inspect(projectPath, targetPath, buildTemplate, overwrite)`) reports: invalid path / missing
parent directory / directory target / existing target without overwrite; GUI shows the message and blocks Build
until corrected (no new diagnostic code; no temp file created). **F12:** the CLI keeps its existing private
target pre-check unchanged; `BuildTargetValidator` duplicates the same four rules for the GUI, and a named
CLI/GUI parity test (`Mocassin.Cli.Tests/Build/BuildTargetParityTests.cs`) exercises the real CLI command and
`BuildTargetValidator` on the same invalid-path/missing-parent/directory/existing-with-and-without-overwrite cases
so drift fails a test. Any future CLI production change that deduplicates the rule is out of 26C.

## 3. Build orchestration, shared library, and additive APIs

### Decision: additive in-memory build pipeline entry (no second build path)

`IBuildPipeline` gains two additive methods (implemented by `BuildPipeline`; public API baseline):

```csharp
public interface IBuildPipeline
{
    // existing BuildAsync(BuildRequest, CancellationToken)
    // existing BuildToCompletionAsync(BuildRequest, CancellationToken)

    public IAsyncEnumerable<BuildEvent> BuildProjectAsync(
        Project project, BuildRequest request, CancellationToken cancellationToken = default);

    public Task<BuildResult> BuildProjectToCompletionAsync(
        Project project, BuildRequest request, CancellationToken cancellationToken = default);
}
```

- `project` is the immutable in-memory snapshot (the GUI passes the current `ProjectSession.Project`, including
  unsaved edits). `request.ProjectPath` remains required and is used only by `BuildSelectionResolver`/output-path
  resolution (the GUI passes `session.Path`); the in-memory entry **does not read or load the project file**.
  `request.TargetPath`/`Preview`/`Overwrite`/`Compact`/`JobSelection`/`MaxDegreeOfParallelism`/`CreatedUtc`/
  `Options` have the same meaning as the file entry.
- Both entries execute the identical shared stage implementation (`Select`, `Validate`, `Compile`,
  `ValidateBuild`, `Parameterize`, `ExpandJobs`, `Generate+Write`, `Publish`), the same validation pipeline with
  `JobTemplateValidationStage`/shared preview service, compiler, parameterization service, expander, scheduler,
  writer, diagnostic merger, and event channel. The only difference is that the file entry starts with `Load`
  and supplies load diagnostics, while the in-memory entry starts at `Select` (no `Load` timing/stage) using the
  provided project and empty load diagnostics. `BuildResult.Identity` is populated by the same stages and is
  identical for identical project content; preview/build choice, partial job selection, parallelism, compact,
  overwrite, events, cancellation cleanup, and failure kinds are unchanged. The CLI keeps using the file entry
  unchanged.
- The app seams `IBuildWorkspaceSource` (`BuildWorkspaceSource`) wrap this pipeline plus the other shared
  services; view models never implement compile/expand/write/preview logic:
  - `IAsyncEnumerable<BuildEvent> BuildAsync(Project, BuildRequest, CancellationToken)` →
    `IBuildPipeline.BuildProjectAsync`;
  - `LatticePreviewCompilation CompileModel(Project, CancellationToken)` →
    `JobTemplateWorkspaceService.Compile` (model-only signature check);
  - `long EstimatePackageBytes(BuildPreview)` →
    `JobTemplateWorkspaceService.EstimatePackageBytes` (owner-approved GUI preflight advisory, below);
  - `BuildTargetCheckResult CheckTarget(Project, BuildRequest, BuildTemplate?, bool overwrite)` →
    `BuildTargetValidator`;
  - `Task<PackageInspection> InspectAsync(string, CancellationToken)` → `IMslPackageInspector`;
  - `Task<PackageVerificationReport> VerifyAsync(string, CancellationToken)` → `IPackageVerifier`;
  - `Task<PackageJobPage> ReadJobsAsync(string, int offset, int count, CancellationToken)` →
    `IMslPackageJobReader`;
  - deployment/HPC methods → `PackageDeploymentService`/`HpcScriptGenerator` (`Mocassin.Packages.Build.Deploy`);
  - no `ProjectHasher`/`Compilation` type is named in the view-model assembly; the existing hashing boundary test
    remains green.
- The GUI's post-publication verification is composed exactly like the CLI: after a full build returns
  `Status == Succeeded` and `Package != null`, the coordinator calls `VerifyAsync(package.Path)` with default
  `PackageVerificationOptions`; verification is the sixth UI stage. It is not a pipeline stage (no Packages →
  Results dependency). Verification failure leaves the published package in place and is reported as a
  verification failure; pre-publication cancellation/failure deletes the temp file and leaves any existing package
  byte-identical (writer guarantee). No partial package is ever published.

### Order-preserving six-stage UI projection and event-faithful state machine (F1/F13)

The UI shows six stages named **Validate**, **Compile**, **Parameterize**, **Expand**, **Write**, **Verify**. It
maps the pipeline's actual event sequence monotonically, and it respects the emitted event contract: `BuildPipeline`
emits `BuildStageStarted` then `BuildStageCompleted` for every stage, and `StageAsync` emits `BuildStageCompleted`
in its `finally` block for a **failed stage as well**; the success/failure/cancellation decision arrives later in
`BuildFinished(BuildResult)` (with `Status`, `Failure`, `Diagnostics`, `Timings`, `Package`, `Preview`). Mapping
therefore uses **deferred completion**:

| UI stage | Underlying pipeline phase(s), in emitted order | Completion / failure rule |
| --- | --- | --- |
| **Validate** | `Load` (file entry only), `Select`, `Validate` | Starts at the first of those `BuildStageStarted`. Its `BuildStageCompleted` only records phase elapsed/detail; **Validate becomes Completed only when `BuildStageStarted` for Compile arrives** (or on `BuildFinished` success before any next stage). `Load`/`TemplateSelection`/pre-compile `Validation` failures reported by `BuildFinished` fail Validate with detail Load/Select/Validate. |
| **Compile** | `Compile`, then `ValidateBuild` (sub-step "Validate build") | Starts at `BuildStageStarted(Compile)`; stays Running through `BuildStageCompleted(Compile)` and `ValidateBuild`'s Started/Completed; **becomes Completed only when `BuildStageStarted(Parameterize)` arrives** (or on `BuildFinished` success). `Compilation` and `Validation` raised by `ValidateBuild` fail Compile with detail "Compile"/"Validate build" (never Complete first). |
| **Parameterize** | `Parameterize` | Starts at its Started event; its Completed event records detail only; becomes Completed at `BuildStageStarted(ExpandJobs)` or `BuildFinished` success; `Parameterization` failure fails Parameterize. |
| **Expand** | `ExpandJobs`, then post-expansion `JobSelection.Parse` (and preview evaluation for a preview run) | Starts at `BuildStageStarted(ExpandJobs)`; its Completed event does not complete the UI stage; becomes Completed at `BuildStageStarted(GenerateAndWriteJobs)` or `BuildFinished` success (preview success completes Expand at `BuildFinished`). `JobExpansion`, post-expansion `JobSelection`, and preview-evaluation failures fail Expand. |
| **Write** | `GenerateAndWriteJobs`, then `Publish` (sub-step "Publish") | Starts at `BuildStageStarted(GenerateAndWriteJobs)`; stays Running through both Completed events; becomes Completed on `BuildFinished` success. Failure kinds raised in this run (`LatticeGeneration`, writer `Io`/`PackageWrite`, `Internal` during a write phase) fail Write with the underlying detail. |
| **Verify** | Caller-composed `IPackageVerifier.VerifyAsync` | Not a pipeline stage; starts only after `BuildFinished` reports `Status == Succeeded` and `Package != null` (a full build). Completes/fails on the caller's verification task; `IsValid == false` fails Verify and keeps the published package; when verification never starts it ends **Skipped**, and when cancellation interrupts a started verification it ends **Cancelled** (history verification stays `"skipped"`). |

**Deferred-completion state machine (exact):**

1. Events are consumed in order. `BuildStageStarted(stage)` maps to the UI stage in the table; when the mapped
   UI stage differs from the currently Running UI stage, the previous UI stage transitions Running → **Completed**
   and the new UI stage transitions Pending → Running (phase detail updated). Multiple underlying phases mapped to
   the same UI stage keep that UI stage Running and only update its phase detail/elapsed.
2. `BuildStageCompleted(stage, elapsed)` records the phase elapsed/detail and emits a log phase-end line; it
   **never** changes a UI stage to Completed. This applies equally to a failed stage: `StageAsync`'s `finally`
   emits `BuildStageCompleted` before `BuildFinished`, so the UI stage must still be Running when `BuildFinished`
   arrives.
3. `BuildDiagnostic` events append diagnostics/log lines; `BuildProgress` updates progress/current job/ETA;
   `BuildStarted` records expanded/selected counts.
4. `BuildFinished(result)` is the single terminal event:
   - **Succeeded:** the currently Running UI stage (if any) becomes Completed; if no stage ran, Verify remains
     **Skipped**;
     for a full build (`Package != null`) start Verify, then mark it Completed/Failed/Cancelled from the caller's
     verification task. For a preview (`Preview != null`, used by preflight; preflight shows its own summary/progress
     card rather than the six-stage build list) the Expand stage completes at `BuildFinished`.
   - **Failed:** the currently Running UI stage becomes **Failed** with the failure detail from the exhaustive
     mapping below; stages already Completed stay Completed; later stages stay Pending. If no stage ever started
     (failure before the first `BuildStageStarted`, e.g. pre-run `Internal`), Validate becomes Failed with detail
     "Pre-run". A stage never transitions Completed → Failed because completion is deferred until a next distinct
     stage start or `BuildFinished` success.
   - **Cancelled:** if `Package != null` (cancellation after publication), Write becomes Completed (published),
     Verify becomes **Skipped** (terminal Verify-only state) when verification did not start, or **Cancelled**
     if cancellation hits during a started verification; the result shows the published package and the history
     `verification` field stays `"skipped"` in both cases (verification produced no passed/failed result);
     otherwise the currently Running UI stage becomes
     **Cancelled** (Validate if no stage started), no later stage runs, and no Completed → Cancelled transition
     occurs.
5. Stage statuses are strictly monotonic (Pending → Running → Completed/Failed/Cancelled; **Skipped** is a
   Verify-only terminal state used when verification never starts; later stages stay Pending); a stage detail and
   log line name the actual underlying phase (`load`, `select`, `validate`,
   `compile`, `validate-build`, `parameterize`, `expand`, `write`, `publish`, `verify`), so the six-stage
   requirement does not hide the real phases. Logs record phase end without asserting success and record the final
   Completed/Failed/Cancelled outcome only on the next stage transition or `BuildFinished`. If request validation
   throws before the event stream starts (no `BuildFinished` is emitted by `BuildPipeline.Start`), the coordinator
   catches it and applies the same no-stage Failed/Internal rule: Validate Failed with detail "Pre-run" and a plain
   message.

**Exhaustive failure mapping.** On `BuildFinished(Status == Failed)` the failure detail is chosen from
`BuildResult.Failure` plus the last started underlying phase (the current Running UI stage's phase; `Load`/`Select`
are Validate phases). If **no** `BuildStageStarted` has been observed (pre-event request validation exception,
pre-run failure), every failure kind maps to **Validate / Pre-run** regardless of kind; the phase rows below
apply only after at least one stage has started:

| `BuildFailureKind` | Condition/phase | UI stage / detail |
| --- | --- | --- |
| `None` | Failed with no kind (unexpected) | current Running stage (or Validate if none) / detail current phase or "Pre-run"; plain message |
| `Io` | last phase `Load` (file entry) | Validate / Load |
| `Io` | last phase `Select` (file path resolution) | Validate / Select |
| `Io` | last phase `GenerateAndWriteJobs` or `Publish` | Write / Write or Publish |
| `Load` | file entry load failed (or `Load` phase) | Validate / Load |
| `TemplateSelection` | selection/path selection failed in `Select` | Validate / Select |
| `JobSelection` | post-expansion job-selection parse/range outside `StageAsync` (Expand still Running) | Expand / Job selection |
| `Compilation` | `Compile` | Compile / Compile |
| `Validation` | last phase `Validate` (pre-compile, or Validate phase not `ValidateBuild`) | Validate / Validate |
| `Validation` | `ValidateBuild` phase (last started phase) | Compile / Validate build |
| `Parameterization` | `Parameterize` | Parameterize / Parameterize |
| `JobExpansion` | `ExpandJobs` | Expand / Expand |
| `Preview` | preview evaluation after `ExpandJobs` (preflight card, or six-stage if shown) | Expand / Preview |
| `LatticeGeneration` | `GenerateAndWriteJobs` | Write / Write |
| `PackageWrite` | writer/publish phase | Write / Write or Publish |
| `Internal` | any unexpected exception while a stage is Running (including between phases, where the previous UI stage remains Running until `BuildFinished`) | current Running UI stage / its phase detail; if no stage ever started → Validate / Pre-run |
| any other/unknown value | defensive fallback | current Running UI stage / its phase detail; if none → Validate / Pre-run |

- `Io` is therefore split by phase (Load/Select → Validate; writer/publish → Write), `Internal` maps to the
  actually Running stage (not a hard-coded Write), `Preview` maps to Expand, and `Load` is explicit even though the
  GUI in-memory entry never emits a Load phase (the file/fake cases remain exhaustive and tested).
- **F17 — resolved output path source:** `BuildSelection` carries only `OutputName`; neither
  `BuildResult.Selection` nor `BuildResult` preview carries a resolved target path. The Build panel computes the
  effective target path from `BuildPathResolver.TryResolve(session.Path, outputPathField, effectiveBuildTemplate,
  out path, out error)` (the same resolver the pipeline uses) and shows/validates that value with
  `BuildTargetValidator` (preflight card shows "Target for build" + panel path error; it does not read a path from
  `BuildResult.Selection`). A full-build request receives that resolved absolute path as `BuildRequest.TargetPath`
  (required for non-preview); after publication the result card displays `BuildResult.Package.Path` /
  `PackageWriteResult.Path`, which is authoritative. History stores the published `Package.Path` or, before
  publication, the panel-resolved target path when known.
- **Preflight request:** `BuildRequest.TargetPath = null` and `Preview = true`. `BuildPipeline.Select` still
  resolves the default output path through `BuildPathResolver` in preview mode (using `ProjectPath` and the
  selected build template's `OutputName`), so an invalid template output stem can fail selection/preview and is
  shown in the preflight error/selection message; the Build panel separately computes the target path for a full
  build (respecting an explicit output-path field) with `BuildPathResolver`/`BuildTargetValidator` and does not
  pass it to preview.
- Preflight is the same shared pipeline preview (`Select`..`Expand` + `BuildPreviewBuilder`), returning a
  `BuildResult` with `Preview`, `Selection`, `JobSelection`, `Identity`, `Diagnostics`, and `Timings`. There is no
  second preflight service or UI count formula. It displays only projections of that result: `Identity.
  ModelSignature`; `Selection` build/job/parameterization/implicit-default/output-name (never a path);
  `JobSelection` counts and canonical expression; `Preview.TotalJobs`/collection/config summary; diagnostics
  warnings/errors; and the estimate below. The effective target path is the panel-computed resolver value above.
  Selection failures with no library diagnostic (ambiguity/wrong kind) show a plain selection message (same
  categories as the CLI) and **no invented `Diagnostic` code**; library `PROJ010` diagnostics are shown verbatim. A
  failed preflight clears previous model signature/counts/estimate (no stale partial summary).
- Preflight runs off the UI thread with cancellation, a request version/snapshot guard, and a single in-flight
  request; a late/cancelled result is discarded. It auto-runs (debounced) when the workspace opens, when the
  effective build template selection changes, and when the job-range field changes to syntactically valid text;
  an explicit **Refresh preflight** always runs. Any project `Edited`/`Undo`/`Redo` marks the preflight stale
  ("The project changed — refresh preflight") and does not auto-recompile; `Saved` leaves it current; `Replaced`
  cancels and clears it. Starting a build cancels an in-flight preflight.
- **F3 — Owner decision recorded:** the owner approved GUI-advisory use of 26B's
  `JobTemplateWorkspaceService.EstimatePackageBytes(BuildPreview)` in the **26C Build preflight only**, clearly
  labelled advisory. Scope/constraints: it is not promoted to the CLI, `build-v1`, any report, the package, a
  package hash, persistence, or a `data-contracts.md` contract; it adds no report field and no new contract
  object; `data-contracts §5.7.3` remains size-neutral; it is not stored in history/settings; `BuildPreview`/
  `BuildResult` shapes are unchanged. The estimator formula and bounds are exactly 26B's documented saturating
  `long` formula (`64 + 512·collectionCount + 1024·configCount + Σ_configs(jobCount_c × (positionCount_c + 256))`,
  checked and saturated at `long.MaxValue`, uncompressed/upper-bound, excludes shared model payload). The preflight
  card and HelpText use the exact 26B label: "Advisory estimate of variable job/lattice package data (uncompressed,
  no lattice reuse; excludes shared model payload); measured exactly after a build." It is shown only when
  `Preview` is non-null; tests pin the label, `long` type, no persistence/hash/report, and no CLI `build-v1` field.

### Progress, ETA, logging, and cancellation

- Only one build per project coordinator runs at a time; Build/F5 are disabled/no-op while a build is active.
  Build start cancels preflight, captures the immutable project snapshot, resolved selection, panel-resolved
  effective target path (`BuildRequest.TargetPath`), model hash (`IProjectModelHasher.ComputeModel`), and options; it never mutates the project, saves it, moves the undo stack,
  or changes dirty/save-point state (GUI builds unsaved current edits; the package is built from that snapshot).
- `BuildEvent` stream is consumed on a background task with a `CancellationTokenSource`; UI mutations are
  marshalled through `IUiDispatcher` and guarded by a run version; a late event/result after cancellation or
  replacement is discarded. Progress shows `BuildProgress` (monotonic completed/total, current label, elapsed); the
  UI computes a display-only ETA from 8–64 samples (`BuildEtaEstimator`, same policy as the CLI, never affects the
  build); final progress is always shown for the last completed job. Progress bars/labels are text+value, never
  colour-only.
- Cancellation (`Cancel` button / `Shift+F5` / closing the Build document / reload replacement) cancels the
  coordinator token. Before publication the writer deletes the temp file and leaves any existing package intact;
  build status is `Cancelled`, shown as cancelled (not an error), no partial package. Cancellation after
  publication before verify leaves the published package with UI Write Completed, UI Verify **Skipped**, and
  history `verification = "skipped"`; cancellation during a started verify leaves the package with UI Verify
  **Cancelled** and history `verification = "skipped"` (no passed/failed verification result), mirroring the CLI's
  skipped post-publication verification.
- Log capture: the coordinator records timestamped `BuildLogEntry(TimestampUtc, Level, Text)` lines from an
  injected `TimeProvider`: workspace/build start (project, template/selection, output, options, captured model
  hash), each underlying stage start/end with elapsed (using the real pipeline phase label, without asserting
  phase success on `BuildStageCompleted`), counts, each diagnostic (level from severity, code/message/path), generation progress milestones at
  progress throttling boundaries (not every job; current job is in progress UI), verify start/result,
  cancellation/failure summary. The log pane is a read-only virtualized list bounded to the latest 5,000 entries
  (oldest trimmed; header/export notes trimming); **Export log…** writes a UTF-8 no-BOM timestamped text file
  through `IStorageService.PickSaveTextAsync`/`WriteTextAsync` (extension `log`) with build metadata and retained
  entries.
- Failure mapping uses the exhaustive table and deferred-completion state machine in §3: the UI stage is the
  currently Running stage at `BuildFinished` (Validate if no stage started), with `Io`/`Load`/`Validation` split by
  phase and `Internal`/`Preview` mapped to the actual running phase; failures never transition a stage from
  Completed. Each failure shows a plain message for empty-diagnostic failures, the authoritative
  `BuildResult.Diagnostics` list (code/severity/message/path/hint, navigable), and the log; the UI never invents
  CLI codes (`CLI001`–`CLI009`) or rewrites domain codes.
- Post-publication verify `IsValid == false` is a **verification-failed** result: build published, failed Verify
  stage, `PKG` diagnostics, package path/size/counts shown, package kept (matching CLI); cancellation/failure
  before publication always leaves no partial package and preserves any existing package.

### Success result, inspect/verify, job table, and summary parity

- On success the result card shows package path, byte size, job count, duration (`BuildResult.Elapsed`),
  verification state, selection summary (effective templates/implicit default/`Selection.OutputName`; the
  authoritative published path is `BuildResult.Package.Path`), and actions:
  **Open folder** (`IShellLauncher.OpenFolderAsync` on `IProjectFileProbe.GetDirectoryName`), **Inspect**,
  **Verify**, **Copy summary** (`IClipboardService`), and log **Export log…**. Success summary counts (job count,
  model/lattice counts, reuse factor, selection) come from `PackageWriteResult` + the `PackageInspection` returned
  by verification (the same projection `mocassin inspect` prints); the build summary therefore matches
  `mocassin inspect`, and Inspect calls `IMslPackageInspector.InspectAsync` on the same file. Verification's
  ordered checks (`PKG` codes/passed/message) and diagnostics are shown read-only; `PKG009` stays a warning.
- Inspect/Verify actions run off the UI thread with cancellation/busy state and report I/O/`InvalidDataException`
  errors as plain inline messages (never crashes); Inspect is tolerant of non-fatal package defects as the CLI is,
  Verify reports ordered checks. Results clear when the package path changes.
- **Job table:** for a published package (current build or selected history entry with existing file), rows load
  from the package through the paged read-only Results reader, not UI recomputation. Columns: Job ID, Collection,
  Configuration, Kind (`kmc`/`mmc`), Temperature (K), Lattice (`A×B×C`), Doping (`doping_info`, `—` when empty;
  explicit truncated/full-value tooltip allowed for long values). Rows are ordered by `job_id`; a partial build
  keeps gaps. The table is paged (page size 200, `Previous`/`Next`, page/total text) over the offset/limit reader,
  uses the shared table surface, one tab stop, and never materializes 99,999 rows; the result card states
  "Collected results live in the `.msr` store, not in this package." Page reads are cancellable and errors show
  inline.
- The 99,999-job cap stays enforced by validation/build (`JOB019`); the GUI adds no second job limit; a preview/
  build over the cap shows `JOB019` and no partial package. UI never creates per-job rows for preflight; preflight
  shows per-collection/per-config summaries only.

### Additive Results package job reader

`Mocassin.Results` gains a paged read-only job reader (separate from the full payload inspector/verifier so it
does not decode model/lattice/job payloads):

```csharp
public sealed record PackageJobInfo(
    int JobId, string Kind, string CollectionName, string ConfigName,
    double TemperatureK, int LatticeA, int LatticeB, int LatticeC, string DopingInfo);

public sealed record PackageJobPage(int Offset, int TotalCount, ImmutableArray<PackageJobInfo> Jobs);

public interface IMslPackageJobReader
{
    public Task<PackageJobPage> ReadJobsAsync(
        string path, int offset, int count, CancellationToken cancellationToken = default);
}
```

`MslPackageJobReader` opens SQLite read-only (`Mode=ReadOnly`, `Cache=Private`, `query_only=ON`), never creates
sidecars, validates path/offsets/counts (`count` bounded 1..1000; `offset >= 0`; empty page beyond the end),
returns rows ordered by `job_id` and `TotalCount` from the `jobs` table, and throws `InvalidDataException` for an
unreadable/unsupported package schema (aligned with `MslPackageInspector`). It never mutates the package and uses
bounded parameterized queries; hostile/corrupt files return errors rather than unbounded allocation. Public API
baseline updated; no change to `IMslPackageInspector`/`IPackageVerifier`.

### Deploy and HPC script services (Packages; F6/F8/F10)

A new `Mocassin.Packages.Build.Deploy` module owns all filesystem work for deploy/helpers so view models keep the
no-`System.IO` boundary and tests use real files. **Settled public names (F8):**

- `PackageDeploymentService`:
  - `Task<PackageDeployResult> DeployAsync(PackageDeployRequest request, CancellationToken cancellationToken)`;
  - `Task<HpcScriptResult> WriteHpcScriptsAsync(HpcScriptRequest request, CancellationToken cancellationToken)`;
  - `static PackageDeployValidationResult ValidateRequest(PackageDeployRequest request)` (pure path/filename
    validation shared by the UI form and `DeployAsync`).
- `PackageDeployRequest(string SourcePackagePath, string DestinationDirectory, string? FileName, bool Overwrite,
  bool WriteSlurmScript, bool WritePbsScript, bool PrepareJobsDirectory, ImmutableArray<int> JobIds)`.
- `PackageDeployResult(string PackagePath, string Sha256, long SizeBytes, string? SlurmScriptPath, string?
  PbsScriptPath, string? JobListPath, string? JobsDirectory)`.
- `HpcScriptKind` enum: `Slurm`, `Pbs`.
- `HpcScriptRequest(string PackagePath, ImmutableArray<int> JobIds, HpcScriptKind Kind, bool Overwrite,
  string? OutputDirectory = null, string? JobsDirectoryName = null)`.
- `HpcScriptResult(string ScriptPath, string JobListPath, string? JobsDirectory)`.
- `HpcScriptGenerator` (public pure generator): `string GenerateScript(HpcScriptKind kind, string packageFileName,
  string jobListFileName, string? jobsDirectoryName = null)` and `string GenerateJobList(IEnumerable<int> jobIds)`;
  all multi-type concept files are removed (`PackageDeployModels.cs`/`HpcScriptModels.cs` do not exist; one type
  per file listed in §1).

**Path confinement (F6).** `PackageDeployRequest.FileName` is a bare file name, never a path:

- null uses the source package's file name; a supplied value is validated server-side and in the UI form with the
  same `ValidateRequest`: non-empty; no `/` or `\`; not rooted (`Path.IsPathRooted` false); `Path.GetFileName(name)
  == name`; not `.` or `..`; contains no `..` sequence; contains no NUL or C0 control characters; a missing `.msl`
  suffix is appended (matching `BuildPathResolver`). Invalid input returns a message and writes nothing.
- The destination directory must exist and is canonicalized with `Path.GetFullPath`; the resolved package target
  `Path.GetFullPath(Path.Combine(destinationRoot, fileName))` must have parent exactly equal to `destinationRoot`
  under the platform path comparison (containment guard); any escaping result is rejected. Source and destination
  canonical paths are compared; same-path/inside-source collisions are rejected. Existing destination package or
  helper target that is a symbolic link/reparse point (`FileAttributes.ReparsePoint`/`LinkTarget` check) is
  rejected, never followed; the directory itself is the user-chosen root (if it is a symlink the resolved target is
  the chosen destination root, and only children directly inside it are written); a `jobs/` target that is a file
  or reparse point is rejected too. Helper file names are derived
  bare names (`<stem>-slurm.sbatch`, `<stem>-pbs.pbs`, `<stem>.jobs.txt`) with the same validation and containment
  guard; no path separator/`..`/root can enter through the stem because stems come from validated package file
  names.
- **Overwrite:** `Overwrite` governs the package **and** every helper file. Without it, any existing target
  (package, script, job list, or `jobs/` path that is a file) fails before creating temp files; with it, each
  target is atomically replaced after all outputs are staged. Package copy reads the source read-only, stages a
  temp file in the destination, verifies copied length/SHA-256 against the source, flushes, and atomically renames;
  helper content is precomputed and written by temp+rename; if any validation/staging/write fails before commit,
  temp files are removed and the source plus any existing destination targets are untouched. Request cancellation
  cleans temps. `PackageDeployResult` reports package path/SHA/size, optional script/job-list paths, and optional
  `JobsDirectory`.
- **ADR 0019 reconciliation:** there are no per-job `Job%05d` folders and no shard copying; `PrepareJobsDirectory`
  creates an empty `<destination>/jobs/` directory and connects it to helper scripts (F10 below). `jobs/` is
  created only when the checkbox is selected; if a file named `jobs` exists, fail. The user guide states the
  directory is the intended `--io-root` for the generated helpers.
- **Jobs directory and `--io-root` (F10):** `PrepareJobsDirectory = true` creates `<destination>/jobs` and passes
  `JobsDirectoryName = "jobs"` to the generated SLURM/PBS scripts; those scripts set
  `IO_ROOT="$SCRIPT_DIR/jobs"` and `--io-root "$IO_ROOT"`. When `PrepareJobsDirectory = false` (or the standalone
  HPC helper is used without a jobs directory name), `jobsDirectoryName` is null and the generated scripts use the
  scheduler defaults (`$SLURM_SUBMIT_DIR` for SLURM; `PBS_O_WORKDIR`/`PWD` for PBS), matching the spec-19 wrapper
  contract. There is no orphan `jobs/` folder: if the folder is created by deploy, deploy-generated scripts write
  shards there; tests assert both relationships (script line and actual fake-solver output path under
  `<destination>/jobs/<shard>`).
- **Shell-safe generated scripts (F6):** `HpcScriptGenerator` validates bare script/package/job-list/jobs-dir names
  (no separators/`..`/root/NUL or C0 control characters; `jobsDirectoryName` is a single bare relative directory
  name), and never interpolates a name into a double-quoted `"$(dirname "$0")/..."` expression. It emits POSIX
  single-quoted shell literals (single quote escaped as `'\''`) for literal names, e.g.
  `PACKAGE_NAME='<escaped>'`, `JOB_LIST_NAME='<escaped>'`, optional `JOBS_DIR_NAME='<escaped>'`, then computes
  `SCRIPT_DIR="$(cd -- "$(dirname -- "$0")" && pwd)"`, `DB="$SCRIPT_DIR/$PACKAGE_NAME"`,
  `JOB_LIST="$SCRIPT_DIR/$JOB_LIST_NAME"`, and optional `IO_ROOT="$SCRIPT_DIR/$JOBS_DIR_NAME"`; each uses
  double-quoted variable expansion at runtime, so `$`, backticks, `"`, `'`, spaces, `;`, `&`, `|`, parentheses,
  glob characters, etc. in a filename are literal and cannot execute or break quoting. The script has an SPDX MIT
  header; scheduler directives (`#SBATCH --job-name=mocassin`, output/error patterns; `#PBS -N mocassin`, `-j oe`);
  validates `SLURM_ARRAY_TASK_ID` or `PBS_ARRAY_INDEX`/`PBS_ARRAYID` (conflict/raw validation) against
  `^(0|[1-9][0-9]{0,4})$` before arithmetic/line lookup; maps 0-based list array index to line `index+1` of the
  sibling sorted job list (`<stem>.jobs.txt`, always written); re-validates the job id `^[1-9][0-9]{0,4}$`;
  requires `SLURM_SUBMIT_DIR` for SLURM; preserves the solver exit code via
  `exec "$SIM" --db "$DB" --job "$job_id" --io-root "$IO_ROOT"` with `SIM="${MOCASSIN_SIM:-mocassin-sim}"`; never
  invokes `module` or `eval` and never passes `--seed`. The script header documents the matching
  `sbatch --array=0-(N-1)` / `qsub -t 0-(N-1)` bounds and ADR 0019 sharded output. The job list contains the
  sorted selected job IDs (from `BuildResult.JobSelection.JobIds` or paged `IMslPackageJobReader` for a history
  package), one per line, UTF-8 no BOM. Adversarial tests use names with `$()`, backticks, quotes, spaces, `;`, `&`,
  `|`, and glob characters; control characters are rejected by validation rather than escaped.

## 4. Build workspace UX, layout, commands, and visuals

### Document, descriptor, explorer, icon, activation, commands

- `DocumentKinds.BuildWorkspace = "build.workspace"` (project-scoped key `(build.workspace, projectId)`),
  `ModelEditorDomains.BuildTemplate = "buildTemplate"`, descriptor `BuildWorkspaceEditor` (domain
  `buildTemplate`, document kind `build.workspace`, title **Build**, object noun `build template`, empty message
  "No build templates yet — add a recipe selecting a job template and parameterization, or build with project
  defaults.", icon key `build`, description "Create build recipes, preview and build immutable packages, inspect
  results, and deploy or generate HPC helpers."). `AllBuildTemplates` contains this descriptor; `All` concatenates
  it. The custom document factory special-cases `build.workspace` to `BuildWorkspaceDocumentViewModel`, rendered by
  `BuildWorkspaceDocumentView`.
- Explorer: one new root **Build** (key `build`, icon `build`, help "Create build recipes, build packages,
  deploy, and review build history.") with one child **Build** (key from the generic provider `model.buildTemplate`,
  icon `build`, activation path `buildTemplate/{projectId}`). The generic `ModelEditorCommandRegistrar` emits the
  fixed command id **`model.open.buildTemplate`** (title "Build", category "Model", menu `Model`, palette label
  `Edit: Build`, descriptor description). No separate/unresolved command name.
- **Activation contract (F2):** mirroring 26A's `ParameterizationWorkspaceEditorViewModel.TryNavigate`, `Activate`
  is special-cased before any ID validation:
  - `NavigationIntent.Activate` (used by the Explorer node and `model.open.buildTemplate`, which pass
    `buildTemplate/{projectId}`) opens/activates the Build workspace and returns `true` for any object ID,
    including the project ID, `Guid.Empty`, or a stale ID. It preserves the current valid selection/section on an
    existing document; a newly created workspace selects the effective default template when one resolves (or has
    no row selection) and opens its default section.
  - `SelectObject`/`FocusProperty` with a known template ID select that template (and for `FocusProperty` switch to
    the matching section and focus the field); unknown/stale template IDs return `false` so the shell reports the
    missing target; `buildTemplate/Guid.Empty` activates/opens with no template selected and focuses the template
    list/status, returning `true`; malformed properties never throw and fall back as below.
  - Navigation property grammar: `buildTemplate/{id}/name`, `/jobTemplateId`, `/parameterizationId`,
    `/outputName` select the template, switch to **Build template**, and focus the field (no focus request for
    disabled fields in read-only); `/build`, `/preflight`, `/outputPath`, `/tasks` switch to **Build**/focus;
    `/deploy`, `/history` switch to **Deploy and history**; unknown properties focus the Build template general
    section. `project/{projectId}/buildTemplates` routes through `BuildTemplateProjectRouteHandler` (composed into
    `ProjectNavigationTargetProvider`'s route list) to open/activate the Build workspace on the Build template
    section with the list/status focused, preserving or clearing selection appropriately.
- New icon key `build` mapping to Phosphor `hammer` (regular weight) with vendored geometry, provenance checksum,
  `NOTICE.md` entry, and updated `IconAssetTests` geometry/consumer counts on top of 26B's merged counts (26B adds
  `jobTemplates`/clipboard-text; 26C adds one glyph, one explorer root, one child). Tabs, explorer node, and command
  share the key; no icon-only meaning.
- Usage edges: `ModelUsageIndex` build-template entries become `IsNavigable = true` with
  `ModelObjectRef.BuildTemplate(id)` paths (property null) for both job-template and parameterization dependents;
  `OpenUsage` opens the Build workspace selecting that template. The owning editors keep delete blocking and point
  to the Build workspace; 26B/A "deferred to 26C" text is updated.
- Commands and shortcuts (`BuildCommandRegistrar`, registered explicitly by `AppHost` in addition to the existing
  `ModelEditorCommandRegistrar` resolution loop; safe with existing catalog):
  - **`build.run`** — title "Build Package", palette label "Build: Build Package", description "Build the active
    project's effective build recipe into an immutable .msl package.", **F5**; enabled when an active project
    exists and no build is running for that project. It opens/activates the Build workspace on the Build section
    and starts a build with current build options (defaults if the workspace was never opened: effective
    template/default selection, output default, overwrite false, compact false, jobs `all`, parallelism default).
    Unresolved selection reports the selection message in the Build panel; it never silently picks another
    template.
  - **`build.cancel`** — title "Cancel Build", palette label "Build: Cancel Build", **Shift+F5**; enabled while the
    active project has an active build; cancels it (no-op otherwise).
  - **`build.pickTemplate`** — title "Pick Build Template…", palette label "Build: Pick Build Template",
    **Ctrl+Shift+B**; opens a choice dialog (`IDialogService.ChooseAsync`) listing the project's build templates
    (name + job-template/parameterization names; choice IDs are template IDs) plus "Project defaults (no build
    template)" when resolver defaults resolve; on selection opens/activates the Build workspace selecting that
    template/defaults state and the Build section. With no templates, it opens the Build workspace on the template
    list with Add focused and an explanatory message (no empty dialog).
  - **Reload gesture:** `project.reload` keeps its command/menu and moves from **F5** to **Ctrl+R** (all
    `GestureModifier.Primary` platform convention). Docs/tests updated; catalog test asserts unique gestures.

### Workspace layout and interactions

- Shared model-editor card language: uniform 4 px outer inset, 4 px card gap, toolbar card (validation summary,
  **New template**/Add reachability, `Compile model`/`Cancel` + status, Open Problems; Show usages hidden/disabled
  because no object depends on a build template), conditional usage/read-only/pending-remove/recovery/id-error
  banners, then the body. The left card is the virtualized build-template list (`ModelTableSurface`, default 0.42
  share, 280 px minimum) with columns **Name**, **Default**, **Job template**, **Parameterization**, **Output
  name**, **Signature** (Current/Stale/Incompatible/Unknown; text/glyph + tone), and **Status** (row severity);
  missing references show `(missing)`/raw ID with error tone/word. Shared typed sorting/search/filter. Under the
  list, the shared single-select action row **Add, Remove, Duplicate** (no Move; Remove uses the shared pending-
  removal card; never usage-blocked); toolbar **New template** mirrors Add. Empty/no-selection/read-only states as
  in 26B/26A; read-only disables template edits/recovery commit but keeps selection/search/inspector/compile/
  preflight/build/deploy/default marker actions.
- Right card is one scrollable card (`scroll-gutter-right`) with a named horizontal-wrap section selector
  (`Build sections`, one tab stop, arrow/Enter selection) for **Build template**, **Build**, **Deploy and
  history**; the three section views are directly composed in `BuildWorkspaceDocumentView` with explicit
  DataContext/visibility bindings (F18 above), not looked up through `ViewLocator`/a DataTemplate, so no
  `BuildPanelViewModel`/`BuildDeployHistoryViewModel`/section-view `View not found` lookup exists. Focusable
  non-tab-stop section targets support navigation focus. Switching sections preserves staged form values,
  preflight, active build progress, result, selected history row, and options; only the selected section view is
  visible. Narrow widths wrap forms/actions and keep scroll gutters and the 4 px rhythm.
- **Build template section:** uncommitted new form (Name prefilled unique, Job template picker with collection
  summary, Parameterization picker with empty-state link to Parameterizations, Output name prefilled unique safe
  stem; Apply one `AddBuildTemplate`/one undo; Revert/Cancel discards; Apply disabled when no job template/
  parameterization, read-only, structural errors the candidate cannot clear, or recovery mode with explanations).
  Selected-template form: Name staged, ID read-only, Job template picker with raw missing ID + inline
  `PROJ010`/`PROJ011` + link to Job templates editor, Parameterization picker with raw missing ID + inline errors
  + link to Parameterizations workspace, Output name staged with Core-validated stem and resolved default path,
  **Default** status + **Set as default** (no undo; disabled when already default; allowed read-only), Signature
  card with status/stored signature/compiled signature/explanation + **Compile model**/**Cancel** (model-only via
  `JobTemplateWorkspaceService`), model-changed banner, compile diagnostics, links/usage summary. Apply/Revert are
  the only form commits (one `UpdateBuildTemplate`/one undo); no multiline fields in this form. Recovery banner
  and overlay per §2 (no Add/Duplicate; Apply recovery/Discard/Remove all invalid; identity blocker view-only).
- **Build section:** selection & preflight card (effective selection lines, model signature, job counts
  expanded/selected, advisory estimate exact label, warnings/diagnostics lists with path navigation, selection/
  failure message, stale banner + Refresh preflight, preflight progress/cancel); options form (output path +
  Browse…, Overwrite checkbox, Compact Zstd checkbox, Partial job range with HelpText grammar + inline syntax
  error, Parallelism with HelpText 1–256 + inline error, panel-computed effective target path (`BuildPathResolver`)
  hint, target-check inline message/block); Build/Cancel controls; six-stage list with text status/detail and elapsed (monotonic per §3),
  progress bar/`completed/total`/current job/ETA; log pane (bounded, gutter, read-only timestamp/level/text rows,
  Export log…); model-changed-during-build warning; result card (success/failure/verification-failed/cancelled;
  actions Open folder/Inspect/Verify/Copy summary; results-live-in-.msr note; inspect/verify sub-panels);
  paged job table. No generic tooltips; only explicit truncated/full-value path/doping/seed-like value tooltips
  where needed; `HelpText` is accessibility metadata only.
- **Deploy and history section** (a workspace section, not a modal dialog; overwrite and Clear-history
  confirmations use shared `ConfirmDialogRequest`):
  - Local deploy card: source package (current published result or selected history package, read-only path);
    destination folder (text + folder picker); deployed file name (default source file name; inline validation
    matches `PackageDeploymentService.ValidateRequest` — bare file name, no separators/`..`/root/control, `.msl`
    appended when missing); **Overwrite existing package** checkbox; **Write HPC helper scripts** with
    SLURM/PBS choice; **Create jobs output folder (`jobs/`)** checkbox (help states it is the generated scripts'
    `--io-root`); **Deploy**/Cancellation; busy/status; result paths, Open folder/Copy deploy summary; inline
    errors (same-source collision, missing destination folder, existing target without overwrite, symlink/reparse
    rejection, I/O/cancellation). Source package bytes/hash unchanged. Short note states ADR 0019 sharded output
    (no per-job folders, no shard copying), and that `jobs/` is the helper scripts' output root when created.
  - HPC helper card: **Generate helpers next to package** with scheduler choice (SLURM/PBS), **Overwrite existing
    helper files** checkbox/confirmation, **Generate**/Cancellation, busy/status, result paths (script, job list);
    job list always written next to package; source package never modified; works for current result or selected
    history package. When no `jobs/` folder is created, scripts default `--io-root` to scheduler submit/work
    directory as documented.
  - Build history list: newest-first virtualized table/list with columns Time (UTC), Outcome, Package path,
    Job count, Build template (display snapshot; ID in detail/inspector), Verification; selecting a row selects
    the inspect/verify/job-table package source; missing-file entries show "Missing package" (from
    `IProjectFileProbe.GetTargetState`) and disable Open/Inspect/Verify, not Copy; **Clear history** removes only
    this project's entries after confirmation (app-local; no project edit). History updates live on completion and
    loads on open.

### Notifications and cross-cutting behavior

- Completion notifications use the existing passive `INotificationService.Show(new NotificationRequest(message,
  severity))` (Information success, Warning cancelled, Error failure/verification failure), naming the project and
  package file name, marshalled to the UI thread; they never take focus and are disabled while a modal layer is
  open. No notification-center/action API is added; spec 28 owns richer notifications. Actions remain in the
  result card.
- Problems integration adds a `build` source (§5); the shell keeps its two console tabs (`Console`/`Validation`,
  internal `problems` id); no new channel/tab.
- Read-only project: template edits/recovery commit disabled; build/preflight/compile-model/deploy/HPC/inspect/
  verify/copy/history/default marker remain allowed. Closing the Build document cancels an active build (no
  partial package), disposes the coordinator, and clears its build-diagnostics contribution; reopening loads
  history and starts fresh. Reload/recovery `Replaced` cancels active build, clears preflight/compiled signature/
  log/result, clears build diagnostics, preserves history/default (app-local), and refreshes selection. A
  dirty/foreign edit while a build runs never cancels the build; the model-changed warning appears if the model
  hash changed. `Saved` never invalidates preflight or compiled signature.
- Accessibility/visual contract: template list one tab stop with row containers not tab stops, `Enter`/double-click
  selects/focuses the first template field, action row and section selector follow existing Tab/arrow/Enter paths,
  `Home`/`End` supported; every interactive control has a visible label or `AutomationProperties.Name`, HelpText
  metadata (never generic tooltips), state text/glyph alongside colour, stage/progress/log rows announce text;
  job table pager buttons named/help and disabled states; pickers/dialogs declare initial focus via
  `DialogFocus` (template picker uses choice-list focus; confirmation dialogs initial focus Cancel); log is
  read-only (no new multiline editor); no new splitter beyond the shared 4 px editor splitter; section list uses
  the existing wrap-list pattern; scroll surfaces use `scroll-gutter-right`/`scroll-gutter-both`; card/typography/
  tokens only (no literal colours/sizes); icons map through `build`. Screenshot baselines:
  `build-workspace-light`, `-dark`, `-highcontrast`, `-narrow-light`, `build-result-jobtable-light`,
  `build-recovery-light`.

## 5. Validation, diagnostics, Problems, and stale signatures

- **No new diagnostic code.** Build templates reuse `PROJ020`/`PROJ010`/`PROJ011`/`PROJ003`/`PROJ002`; build and
  preflight reuse existing `PRM*`, `JOB*`, `PKG*`, `SIM*`, `STR*`, `TRN*`, `ENM*`, `CMP*`, `LAT*`, `PAR*` codes
  from the shared validation/compiler/build stages. The UI never renumbers or rewrites a code; unknown codes render
  unlinked. A test asserts every diagnostic surfaced by the build workspace comes from the composed
  `DiagnosticCatalog` (no unregistered code).
- **Ownership/inline mapping:** build-template structural diagnostics (`PROJ010`/`PROJ011`/`PROJ020` under
  `buildTemplate`) come from the shared `ValidationCoordinator`; the workspace shows node/row severity, inline
  field messages, and they already appear in Problems' `validation` source. `PROJ003`/`PROJ002` identity blockers
  show the blocked/recovery banner and remain in Problems. Preflight/build diagnostics appear in the Build panel
  lists (code/severity/message/path/hint; activation navigates) and are published to the per-project
  `BuildDiagnosticsService` as the `build` Problems source. Problems adds `build` to `SourceOptions` and renders
  `SourceText = "Build"`; rows navigate through the same `ModelPath` providers (`buildTemplate` → Build workspace,
  `jobTemplate`/`jobCollection`/`jobConfig` → 26B job-template editor, `parameterization` → 26A workspace,
  `project/{id}/buildTemplates` → Build workspace list, existing model/project routes unchanged); diagnostics
  without a path are non-navigable.
- **Stale signatures:** template Signature status is derived per §2; a model edit invalidates the compiled
  signature and shows the model-changed banner; preflight becomes stale rather than silently reusing results. A
  build started with a stale signature fails in Parameterize with existing `PRM` diagnostics (`PRM001` etc.) and
  no package; Build panel and Problems (build source) show them.
- **Problems `build` source lifecycle (reviewer-confirmed, clarified):** the `BuildDiagnosticsService` stores one
  latest diagnostic set per project (the most recent completed preflight, or completed build + verification,
  whichever ran most recently). A later preflight after a completed build **replaces** that project's build-source
  set with the preflight diagnostics; a later build replaces it with build+verification diagnostics; while a
  preflight/build is running the previous set remains. The active project's stored set renders in the build
  source; switching the active project changes only displayed rows and **never wipes another open project's
  stored diagnostics**. Closing that project's Build workspace/replacing it clears only that project's stored set.
  Validation source remains model/template structural and domain diagnostics; Edit source remains transient
  rejected-edit diagnostics. No new channel/tab.
- **Verify/inspect failures:** Inspect read failure (`InvalidDataException`/I/O) shows an inline plain error and
  does not modify the package; Verify returns `IsValid=false` with ordered checks/`PKG` diagnostics, shown in the
  card, build outcome verification-failed, package kept; verification I/O/exception shows a plain verification
  error with the package path kept (published). No package is deleted after publication; no partial package exists
  before publication.

## 6. Tests, named files/classes, and focused commands

All new tests use real temporary projects/session/store/validation/compiler/parameterization/expander/generator/
writer/verifier and temp directories; doubles are limited to fixed clocks, UI/OS boundaries (dialog/storage/
clipboard/dispatcher/launcher), and a configurable `IBuildWorkspaceSource`/pipeline fake for controlled event,
progress, failure-kind, and cancellation discrimination. Tiers follow `[Trait("Tier", ...)]` (`PR-fast` headless/
unit, `PR-medium` visual baselines); no nightly/performance gate is added. Focused commands are used during
implementation; `./tools/verify.sh all --require` runs exactly once at the final implementation freeze (not this
design phase, which runs only `./tools/verify.sh docs --require`).

### Core (`src/dotnet/Mocassin.Core.Tests`)

- `Editing/ProjectEditorBuildTemplateTests.cs` (`ProjectEditorBuildTemplateTests`):
  - `AddBuildTemplateAddsUnderUniqueIdAndRejectsDuplicateId`
  - `UpdateBuildTemplateReplacesInPlaceRejectsUnknownAndSameValueIsNoOp`
  - `UpdateBuildTemplateInvalidOutputNameRejectsWithProj020AndLeavesUndoUntouched`
  - `RemoveBuildTemplateRemovesRecordAndRejectsUnknownId`
  - `RemoveBuildTemplatesBatchRemovesMultipleInOneUndoAndRejectsResidualError`
  - `RemoveBuildTemplatesValidatesArgumentsAndUnknownIdsWithoutMutation`
  - `RecoverBuildTemplatesAppliesUpdatesAndRemovalsAtomicallyInOneUndo`
  - `RecoverBuildTemplatesRejectsResidualErrorAndLeavesProjectUndoUntouched`
  - `RecoverBuildTemplatesValidatesDisjointDuplicateAndUnknownIds`
  - `RecoverBuildTemplatesPreservesNullElementAndRejectsProj002Residual` (F7)
  - `UpdateAndRemoveCannotSilentlyDropUnaddressedNullBuildTemplate` (F7)
- `Project/ProjectValidatorBuildTemplateTests.cs` (`ProjectValidatorBuildTemplateTests`):
  - `BuildTemplateNameAndOutputNameValidationUseProj020`
  - `BuildTemplateOutputNameRejectsSeparatorsAndParentTraversal`
  - `BuildTemplateMissingReferencesEmitProj010AndWrongDomainProj011`
  - `BuildTemplateDuplicateIdAndNullElementUseProj003AndProj002`
  - `ValidBuildTemplateWithStemOutputNameValidatesCleanly`

### Packages (`src/dotnet/Mocassin.Packages.Tests`)

- `Build/BuildProjectPipelineTests.cs` (`BuildProjectPipelineTests`):
  - `InMemoryBuildMatchesFileBuildIdentitySignaturesAndResult`
  - `InMemoryBuildSkipsLoadStageAndUsesProvidedProjectSnapshot`
  - `InMemoryPreviewReturnsTypedPreviewWithoutWritingAnyFile`
  - `InMemoryBuildHonoursPartialJobSelectionParallelismCompactAndOverwrite`
  - `InMemoryBuildTargetExistsWithoutOverwriteFailsAsIoAndPreservesExisting`
  - `InMemoryBuildFailureLeavesNoTempFileAndExistingPackageByteIdentical`
  - `InMemoryBuildCancellationLeavesNoTempFileAndNoPartialPackage`
  - `InMemoryPreviewAndBuildShareTheSamePreviewBuilderAndJobSelection`
  - `InMemoryBuildHonoursWarningsAsErrorsAndFailureKindsLikeFileBuild`
  - `InMemoryBuildOver99999JobsFailsValidationWithJob019AndNoPartial`
  - `PreviewRequestWithNullTargetStillUsesBuildPathResolverAndReportsInvalidStem`
- `Build/BuildTargetValidatorTests.cs` (`BuildTargetValidatorTests`):
  - `ResolvesDefaultTemplateAndProjectStemTargets`
  - `RejectsMissingParentDirectoryAndDirectoryTarget`
  - `ReportsExistingTargetWithoutOverwriteAndAllowsWithOverwrite`
  - `RejectsInvalidPathAndTemplateStemTraversal`
- `Build/Deploy/PackageDeploymentServiceTests.cs` (`PackageDeploymentServiceTests`):
  - `DeployLocalCopiesPackageAtomicallyAndPreservesSourceBytesAndHash`
  - `DeployLocalRejectsSourceDestinationCollisionWithoutMutation`
  - `DeployLocalRequiresOverwriteForExistingDestinationAndPreservesOnFailure`
  - `DeployLocalWritesSlurmAndPbsHelpersJobListAndJobsDirectoryWhenRequested`
  - `DeployLocalMissingDestinationOrCancellationLeavesNoPartialFiles`
  - `DeployLocalReportsSourceUnchangedAndDestinationFiles`
  - `DeployRejectsFileNameTraversalAbsoluteSeparatorsAndControlCharacters` (F6)
  - `DeployRejectsSymlinkOrEscapingResolvedDestinationTarget` (F6)
  - `DeployWritesOnlyInsideDestinationForAdversarialNames` (F6)
  - `DeployOverwriteAppliesToPackageAndHelperFiles` (F6)
  - `DeployStagesAndCleansTempFilesOnFailureWithoutTouchingExistingTargets` (F6)
  - `DeployWithPreparedJobsDirectoryUsesJobsAsScriptIoRootAndWithoutItUsesSchedulerDefault` (F10)
- `Build/Deploy/HpcScriptGeneratorTests.cs` (`HpcScriptGeneratorTests`):
  - `SlurmScriptAndJobListUseValidatedZeroBasedListMappingAndNoSeed`
  - `PbsScriptValidatesConflictingOrMalformedArrayIdsAndListMapping`
  - `GeneratedScriptsQuotePathsDefaultSiblingPackageAndUseIoRoot`
  - `GeneratedJobListIsSortedSelectedIdsAndPartialGapsPreserved`
  - `GeneratedScriptsHaveSpdxHeaderNoModuleEvalOrSeedAndPreserveExitCode`
  - `GeneratedScriptsSingleQuoteShellMetacharacterNamesAndNeverInterpolateInCommandSubstitution` (F6)
  - `GeneratedScriptsRejectControlCharactersInNames` (F6)
  - `GeneratedScriptsRunWithMetacharacterPackageNamesAndFakeSolver` (F6; executes Bash on Unix CI, skipped
    only where Bash is unavailable)
  - `GeneratedScriptsUseJobsDirectoryIoRootWhenProvidedAndSchedulerDefaultOtherwise` (F10)
  - `GeneratedScriptsRunAgainstFakeSolverForContiguousAndPartialSelections`
  - `WriteHpcScriptsRefusesExistingFilesWithoutOverwriteAndNeverMutatesPackage`
- `Jobs/Preview/JobTemplateWorkspaceServiceTests.cs` add:
  - `AdvisoryEstimateRemainsDeterministicLongAndOutsideBuildContract`
  - `AdvisoryEstimateMatchesDocumentedFormulaAndSaturatesAtLongMax`

### Results (`src/dotnet/Mocassin.Results.Tests`)

- `Packages/PackageJobReaderTests.cs` (`PackageJobReaderTests`):
  - `ReadJobsReturnsAscendingRowsMatchingInspectionCountsAndFields`
  - `ReadJobsPagesCoverAllRowsWithBoundedPageSize`
  - `ReadJobsOnPartialPackagePreservesFullExpansionGaps`
  - `ReadJobsBeyondEndReturnsEmptyPageWithTotal`
  - `ReadJobsOpensReadOnlyCreatesNoSidecarsAndDoesNotMutateFile`
  - `ReadJobsRejectsMissingInvalidOrUnsupportedPackageWithoutUnboundedAllocation`
- `Packages/BuildPayloadParityTests.cs` (`BuildPayloadParityTests`):
  - `FileAndInMemoryPipelinesProduceIdenticalModelLatticeAndJobPayloadHashes`
  - `CanonicalSummaryEqualsBetweenFileAndInMemoryPipelineIgnoringBuildMetadata`
  - `PartialSelectionAndParallelismProduceIdenticalPayloadHashesAndSummary`
  - `PreviewBuildAndFullBuildHaveCompatibleModelParameterizationAndJobDescriptors`

### CLI (`src/dotnet/Mocassin.Cli.Tests`)

- `Build/BuildTargetParityTests.cs` (`BuildTargetParityTests`; F12):
  - `InvalidPathMissingParentDirectoryTargetAndExistingTargetCasesMatchCliExitClassification`
  - `ExistingTargetWithoutOverwriteMatchesCli003AndWithOverwriteIsAccepted`
  - `MissingParentDirectoryMatchesCli002AndDoesNotCreateDirectory`
- `Build/BuildCommandParityTests.cs` (`BuildCommandParityTests`):
  - `CliBuildPackageMatchesInMemoryPipelinePayloadHashesAndSummaryForCeriaSample`
  - `CliBuildPartialSelectionMatchesInMemoryPipelinePackage`
  - `CliBuildPreviewMatchesInMemoryPipelinePreviewCountsAndDiagnostics`

### App (`src/dotnet/Mocassin.App.Tests/Editors/Build`)

- `BuildTestSupport.cs` — real session/project/source/host builders, sample loaders, fake
  `IBuildWorkspaceSource`/pipeline scripts, recording dialog/storage/launcher/clipboard helpers, temp settings
  helpers, blocking settings store helper.
- `BuildTemplateEditorTests.cs` (`BuildTemplateEditorTests`):
  - `ListShowsNameDefaultJobParameterizationOutputSignatureAndStatus`
  - `AddCreatesCompleteBuildTemplateWithUniqueNameOutputAndOneUndo`
  - `AddRequiresJobTemplateAndParameterizationAndDisablesApplyWithExplanations`
  - `UpdateEditsNameReferencesAndOutputNameWithOneUndoRevertAndSameValueNoOp`
  - `DuplicateCopiesReferencesWithUniqueNameAndSafeOutputStemInOneUndo`
  - `RemoveDeletesWithoutUsageBlockSelectsNextOrEmptyAndOneUndo`
  - `SetDefaultPersistsAppLocalMarkerWithoutProjectEditUndoOrDirty`
  - `DeletingDefaultTemplateClearsMarkerAndUndoDoesNotRestorePreference`
  - `OutputNameRejectsEmptySeparatorsAndParentTraversalAgreeingWithCore`
  - `MissingReferencesShowInlineAndProblemsDiagnosticsAndPickerRepair`
  - `SignatureStatusTracksCompileModelCompileAndModelChangeInvalidation`
  - `CompileModelRunsOffThreadCancelsAndReportsFailureWithoutMutation`
  - `ReadOnlyDisablesTemplateEditsButAllowsCompilePreflightBuildDeployAndSetDefault`
  - `SelectionAndScrollPreservedAcrossEditsUndoRedoAndForeignRefresh`
  - `ForeignEditReloadsUnmodifiedFormConflictsDirtyFormAndRemovedTemplateReleasesDetail`
  - `ReplacedProjectRebuildsListPreservingValidSelectionOnlyAndClearsStaleState`
  - `RecoveryMultiInvalidTemplatesRepairAndRemoveTogetherInOneUndo`
  - `RecoveryBatchRemoveAllInvalidBuildTemplatesInOneUndo`
  - `RecoveryModeDisablesAddDuplicateAndNewTemplate` (F7)
  - `RecoveryForeignEditOrUndoDiscardsOverlayAndRebuildsProject` (F7)
  - `UnrelatedStructuralErrorBlocksBuildTemplateRecoveryAndNamesOwningDomain`
  - `RecoveryRejectsResidualInvalidTemplateWithDiagnosticsAndNoChange`
  - `RecoveryUndoRestoresLoadedInvalidStateAndReentersRecovery`
  - `BuildTemplateIdentityDuplicateOrNullElementShowsBlockedBannerNotAutoRepair`
- `BuildTemplateUsageNavigationTests.cs` (`BuildTemplateUsageNavigationTests`):
  - `BuildTemplateUsageIsNavigableForJobTemplateAndParameterization`
  - `UsageGoOpensBuildWorkspaceSelectingTemplate`
  - `BuildTemplateDiagnosticPathsSelectTemplateSwitchSectionAndFocusField`
  - `BuildTemplateGuidEmptyPathActivatesDocumentWithoutSelection`
  - `ExplorerBuildNodeAndModelMenuCommandActivateWorkspaceWithProjectId` (F2)
  - `DirectUnknownSelectObjectAndFocusPropertyReturnFalseWhileStaleActivateSucceeds` (F2)
  - `ProjectBuildTemplatesRouteOpensBuildWorkspaceListWithNoDuplicateProjectProvider`
  - `JobTemplateBuildThisTemplateIsEnabledAndOpensBuildWorkspacePrefilledWithoutMutation`
- `BuildPreflightTests.cs` (`BuildPreflightTests`):
  - `PreflightShowsModelSignatureSelectionJobCountsEstimateAndWarnings`
  - `PreflightEstimateUsesOwnerApprovedGuiAdvisoryOnlyAndStaysOutOfCliAndReport` (F3)
  - `PreflightRequestUsesNullTargetPathAndPanelDisplaysComputedTargetPath` (F1/F17)
  - `PreflightTargetPathComesFromBuildPathResolverNotBuildResultSelection` (F17)
  - `PreflightUsesCurrentInMemorySnapshotIncludingUnsavedEdits`
  - `PreflightAmbiguousSelectionShowsMessageWithoutInventedDiagnostic`
  - `PreflightPartialRangeReportsExpandedAndSelectedCounts`
  - `PreflightInvalidTargetAndMissingReferencesShowInlineErrors`
  - `PreflightModelChangedMarksStaleWithoutAutoRecompileAndSavedKeepsCurrent`
  - `PreflightCancellationAndNewerRequestDiscardLateResult`
  - `PreflightReadOnlyProjectIsAllowedAndDoesNotMutateProject`
- `BuildRunTests.cs` (`BuildRunTests`):
  - `BuildRunsSixUiStagesMonotonicallyWithDeferredCompletionUntilNextStageOrBuildFinished` (F1/F13)
  - `FailedStageCompletedEventFollowedByFinishedFailureMarksValidateFailedWithoutCompletedTransition` (F13)
  - `ValidateBuildFailureSequenceLeavesCompileRunningUntilFinishedFailure` (F13)
  - `PreCompileValidateFailureLeavesCompileParameterizeExpandWritePending` (F13)
  - `SelectionAndParameterizationFailuresMapToActualRunningStage` (F13)
  - `JobSelectionFailureAfterExpandCompletedMapsExpandFailed` (F13)
  - `PreviewFailureAfterExpandCompletedMapsExpandFailed` (F13)
  - `InternalFailureMapsCurrentRunningStageAndPreRunInternalMapsValidate` (F13)
  - `RequestValidationExceptionWithoutBuildFinishedMapsToValidatePreRun` (F13)
  - `FileLoadFailureAndFileLoadIoMapValidateWithLoadDetail` (F13)
  - `SuccessCompletesUiStageOnNextDistinctStartAndVerifyAfterBuildFinished` (F13)
  - `CancelledAfterPublishLeavesWriteCompletedVerifySkippedAndPackageKept` (F13)
  - `CancelledDuringVerifyLeavesPackageShowsVerifyCancelledAndHistoryVerificationSkipped` (F13/F19)
  - `WritePublishAndLatticeFailuresMapToWriteStageWithDetail` (F13)
  - `VerificationFailureMapsToVerifyStageAndKeepsPublishedPackage` (F13)
  - `FullBuildResultUsesPackagePathAsResolvedOutputAndNotSelection` (F17)
  - `BuildProgressIsMonotonicAndLogEntriesHaveTimestampsPhaseLabelsAndDiagnostics`
  - `BuildUsesCurrentInMemoryProjectWithoutSavingOrChangingDirtyState`
  - `BuildCancelBeforePublishLeavesNoPartialPackageAndShowsCancelled`
  - `BuildFailureMapsEveryFailureKindToStageMessageDiagnosticsAndNoPartial`
  - `BuildFailurePreservesExistingPackageAndRecordsFailedHistory`
  - `BuildSuccessShowsPathSizeJobCountDurationSelectionAndInspectParity`
  - `BuildSuccessJobTablePagesFromPackageShowsGapsAndDopingAndReadsNoResults`
  - `BuildSuccessActionsOpenFolderInspectVerifyCopySummaryAndLogExport`
  - `BuildVerifyFailureKeepsPublishedPackageShowsVerificationFailedAndPkgDiagnostics`
  - `BuildInspectAndVerifyRunCancellablyAndReportErrorsWithoutMutation`
  - `BuildModelChangedDuringBuildWarnsAndResultReflectsCapturedSnapshot`
  - `BuildTargetExistsWithoutOverwriteIsBlockedInlineAndWithOverwriteReplaces`
  - `BuildCompactPartialRangeAndParallelismReachPipelineRequest`
  - `BuildConcurrentStartIsRejectedAndF5UsesCurrentOptions`
  - `BuildWorkspaceCloseCancelsActiveBuildAndClearsPartial`
  - `ReloadReplacedProjectCancelsActiveBuildAndClearsPreflightAndResult`
  - `BuildTemplateListOptionsAndInputsValidateWithoutInventingCodes`
  - `BuildDiagnosticCodesAreAllRegisteredInCatalog`
- `BuildHistoryTests.cs` (`BuildHistoryTests`):
  - `HistoryRecordsSuccessFailureCancellationAndVerificationFailureWithExactFields`
  - `HistoryIsNewestFirstCappedAtTwentyAndPrunesOldestWithCanonicalProjectOrder` (F4/F8)
  - `HistoryPersistsAndReloadsThroughRealAppSettingsStoreAcrossHostRestart`
  - `HistoryIsKeyedByProjectIdAndIgnoresMissingPackageForActions`
  - `ClearHistoryRemovesOnlyCurrentProjectEntriesAfterConfirmation`
  - `HistorySaveFailureDoesNotChangeBuildOutcomeAndReportsWarning`
  - `BuildSettingsSerializesExactFieldsCanonicalOrderNullsAndCaps` (F4)
  - `BuildSettingsReaderDropsMalformedEntriesAndCapsTolerantly` (F4)
  - `ConcurrentBuildHistoryOrDefaultUpdateAndSettingsDialogSavePreserveBothBlocks` (F11)
  - `DefaultUpdateAndSettingsSaveThroughSharedSettingsGateDoNotLoseUpdates` (F11)
- `BuildGuiParityTests.cs` (`BuildGuiParityTests`):
  - `GuiBuildPayloadHashesAndCanonicalSummaryMatchFilePipelineForCeriaSample`
  - `GuiBuildPartialRangeAndParallelismMatchFilePipeline`
  - `GuiBuildSummaryMatchesMocassinInspect`
  - `GuiBuildUsesInMemoryProjectPathAndNeverLoadsProjectFile`
- `BuildDeployTests.cs` (`BuildDeployTests`):
  - `LocalDeployCopiesToChosenDestinationAndLeavesSourceUnchanged`
  - `LocalDeployRejectsSameSourceDestinationAndExistingTargetWithoutOverwrite`
  - `LocalDeployWritesHelpersJobListAndJobsRootWhenSelected`
  - `LocalDeployPreparedJobsDirectoryIsGeneratedScriptIoRootAndUnselectedUsesSchedulerDefault` (F10)
  - `LocalDeployFileNameTraversalAndControlCharactersAreRejectedAgreeingWithService` (F6)
  - `LocalDeployFailureAndCancellationLeaveSourceAndDestinationUntouched`
  - `HpcScriptHelperWritesSlurmOrPbsScriptAndJobListNextToPackageWithoutMutation`
  - `HpcScriptHelperRefusesExistingFilesWithoutConfirmationAndReportsPaths`
  - `DeployAndHelperUseJobIdsFromBuildResultOrPagedPackageReader`
  - `DeployAndHelperBoundaryActionsRunOffUiThreadAndAreCancellable`
- `BuildProblemsNotificationShortcutTests.cs` (`BuildProblemsNotificationShortcutTests`):
  - `BuildDiagnosticsAppearInProblemsWithBuildSourceAndNavigateToOwningEditors`
  - `LaterPreflightAfterBuildReplacesProjectBuildSourceDiagnostics` (clarified lifecycle)
  - `ProjectSwitchChangesDisplayedRowsWithoutClearingOtherProjectStoredDiagnostics`
  - `ClosingBuildWorkspaceClearsOnlyItsProjectBuildDiagnostics`
  - `ProblemsBuildSourceFiltersAndNavigates`
  - `BuildCompletionShowsPassiveNotificationWithProjectAndPackageName`
  - `F5ShiftF5ControlShiftBRegisteredAndReloadUsesControlRWithUniqueGestures`
  - `F5BuildsActiveProjectOrOpensBuildWithSelectionMessage`
  - `ShiftF5CancelsActiveBuildAndIsNoOpOtherwise`
  - `ControlShiftBPickerListsTemplatesOrProjectDefaultsAndSelectsChoice`
  - `BuildTemplateShortcutSelectsExistingReferencingTemplateOrDefaultMatchingOrFirstInIdOrder`
  - `BuildTemplateShortcutOpensBuildWorkspacePrefillsNewTemplateForJobTemplateWithoutMutation`
  - `BuildTemplateShortcutNoOpWhenNoActiveProject`
- `BuildAccessibilityTests.cs` (`BuildAccessibilityTests`) and `BuildLayoutTests.cs` (`BuildLayoutTests`):
  - `TemplateTableIsOneTabStopWithAddRemoveDuplicateRowAndSectionSelectorPath`
  - `SectionSelectorNavigatesWithArrowsEnterAndAnnouncesSelectedSection`
  - `EveryInteractiveControlHasAccessibleNameStateTextAndNoGenericTooltips`
  - `ProgressStagesLogAndResultExposeTextNotColourOnly`
  - `JobTablePagerNamesBoundsAndDoesNotMaterializeAllRows`
  - `BuildPickersConfirmationsAndSectionFocusUseInitialFocusAndEscape`
  - `NarrowWidthsWrapFormsActionsAndKeepScrollGuttersAndFourPixelRhythm`
  - `BuildDocumentTabExplorerNodeAndIconMappingRealizeBuildGlyph`
  - `BuildWorkspaceViewModelResolvesThroughViewLocatorToBuildWorkspaceView` (F14)
  - `ShellRendersBuildWorkspaceDocumentTabThroughViewLocatorWithoutNotFoundPanel` (F14)
  - `SwitchingBuildSectionsRendersRealPanelAndDeployContentWithNoViewNotFound` (F18)
  - `BuildWorkspaceDocumentDirectlyComposesSectionViewsWithoutViewLocatorLookup` (F18)
  - `ReadOnlyRecoveryAndStaleBannersAnnounceTextWithoutColourOnly`
- `BuildAcceptanceTests.cs` (`BuildAcceptanceTests`):
  - `CeriaBuildTemplateCreateCompilePreflightBuildInspectVerifyDeployAndHistoryFlow`
  - `CreateJobTemplateFromSimulationBuildThisTemplateAndBuildFlow`
  - `ProjectDefaultsWithoutBuildTemplateBuildsCeriaJobSampleAndMatchesCli`
  - `ModelChangedStalePreflightBuildWarningAndRefreshFlow`
  - `LoadedInvalidBuildTemplatesRecoverInOneUndoAndBuild`
  - `CancelAndFailurePathsLeaveNoPartialPackage`
- Visual: `Visual/BuildScreenshotTests.cs` (`BuildScreenshotTests`) registering `build-workspace-light`, `-dark`,
  `-highcontrast`, `-narrow-light`, `build-result-jobtable-light`, `build-recovery-light`; update
  `Visual/IconAssetTests.cs` (new `build` geometry/checksum/consumer, explorer-node/geometry counts on top of
  26B), `Visual/EditorTypographyTests.cs`, `Views/ToolTipContractTests.cs` (new views),
  `Visual/ScrollGutterTests.cs` (new enumerated views), `Editors/ListActions/EditorListActionContractTests.cs`/
  `LayoutTests.cs` where lists are enumerated.

### Updated existing tests

- `Settings/BuildSettingsTests.cs` (new in `App.Tests/Settings`: `BuildSettingsReaderValidatorAndDefaultsTests`):
  - `MissingBuildBlockDefaultsEmptyAndRoundTrips`
  - `BuildBlockReaderValidatesTypesCapsDuplicateProjectsAndMalformedEntries`
  - `BuildBlockWriterEmitsCanonicalProjectHistoryOrderAndNumericFields`
  - `BuildBlockTimestampsUseExactUtcConverterFormatAndNormalizeOffsetInputs` (F15)
  - `SettingsSaveAndBuildMutateUseSharedGateWithoutLostUpdates` (F11)
- Existing `Editors/ModelUsageIndexTests.cs` (`BuildTemplateUsageBlocksTheParameterizationTemplateAndIsNotNavigable`
  -> navigable), `Editors/Parameterization/ParameterizationWorkspaceLifecycleTests.cs`/`RecoveryTests.cs`/
  `CompletenessPanelTests.cs` build-template boundary wording/assertions (referenced deletion blocked; explanation
  points to Build workspace, not "deferred to 26C"), `Editors/JobTemplates/JobTemplateUsageTests.cs` (navigable),
  `Editors/JobTemplates/JobTemplateExpansionPreviewTests.cs` (`BuildThisTemplate` enabled/shortcut behavior),
  `Diagnostics/Problems*`/`Views/Problems*` source options/rendering, `Views/ShellLifecycleTests.cs`/command gesture
  tests for reload Ctrl+R, `Commands/CommandCatalogTests` or the unique-gesture test, `Settings/
  AppSettingsReaderTests.cs`, `SettingsContractTests.cs`, `AppSettingsStoreTests.cs` for the additive `build` block,
  `Boundaries/PublicSurfaceTests.cs` unchanged (no new public App types; `AppBoundaryTests` hashing token green),
  `Editors/Transitions/TransitionEditorNavigationTests.cs` (F16: descriptor-set lengths, disjointness, and `All`
  concatenation updated for `AllBuildTemplates`, plus command `model.open.buildTemplate`) and any other
  descriptor-set/`All`-count assertion in `Editors/*NavigationTests.cs` affected by the new descriptor,
  `Views/ExplorerPresentationTests.cs`/`ViewLocatorTests.cs`/`Views/ShellRenderTests.cs` for the new node and the
  Build document ViewLocator resolution (`BuildWorkspaceViewModelResolves...`/`ShellRenders...`), classifier
  integration tests for 26A after extracting `ParameterizationSignatureStatusClassifier`, visual baselines/icons/
  tooltip/typography/scroll enumerations.

### Guard-removal evidence

Tests that fail if the named guard is removed: `UpdateBuildTemplateInvalidOutputName...` and
`BuildTemplateOutputNameRejects...` (Core output-name validation); `RecoverBuildTemplatesRejectsResidual...`,
`RecoverBuildTemplatesPreservesNullElement...`, and `UnrelatedStructuralErrorBlocks...` (final-candidate
validation/null preservation not bypassed); `InMemoryBuild...Cancellation...` and `...FailureLeavesNoTempFile...`
(writer cleanup/atomicity); `InMemoryBuild...` parity tests (one shared pipeline); `GuiBuildPayloadHashes...`/
`CliBuildPackageMatches...` (GUI/CLI drift); `BuildTargetValidator...` and `BuildTargetParity...`
(overwrite/path guard and CLI/GUI parity); `PackageDeploymentService...` source-immutability/collision/filename/
symlink/escaping/no-partial/nullable-overwrite tests (deploy boundary); `HpcScriptGenerator...`/
`GeneratedScripts...` (shell metacharacter quoting, control-character rejection, raw-id validation, list
ordering, jobs io-root, no seed/module/eval); `PackageJobReader...` bounds/read-only/ordering tests;
`PreflightModelChanged...`/`BuildModelChangedDuringBuild...` (staleness); `BuildTemplateEditor...ReadOnly...`/
`...Undo...` (commit gates); `SetDefaultPersists...`/`DeletingDefault...`/`ConcurrentBuildHistory...` (marker/
history/gate); `BuildProblems...`/`ProblemsBuildSource...`/`LaterPreflight...`/`ProjectSwitch...` (Problems
aggregation/clearing); `F5...`/`ShiftF5...`/`ControlShiftB...` (gesture wiring); `BuildTemplateShortcut...`/
`JobTemplateBuildThisTemplate...` (shortcut seam); `BuildRunsSixUiStagesMonotonically...`/`FailedStageCompletedEventFollowedByFinishedFailure...`/
`ValidateBuildFailureSequence...`/`InternalFailure...`/`FileLoadFailure...` (event-faithful deferred completion and
failure mapping, F13); `BuildWorkspaceViewModelResolvesThroughViewLocator...`/`ShellRendersBuildWorkspace...`/
`SwitchingBuildSectionsRendersRealPanelAndDeployContent...`/`BuildWorkspaceDocumentDirectlyComposes...`
(ViewLocator document and direct section composition, F14/F18); `ExplorerBuildNodeAndModelMenuCommand...`/`DirectUnknown...` (activation contract);
`PreflightEstimateUsesOwnerApprovedGuiAdvisoryOnly...` (estimate scope); `TemplateTableIsOneTabStop...`/
`EveryInteractiveControl...`/`NoGenericTooltips`/`JobTablePager...` (accessibility/interaction/virtualization).

### Focused commands (implementation loop; not run in this design phase)

```sh
dotnet test src/dotnet/Mocassin.Core.Tests/Mocassin.Core.Tests.csproj -c Release --filter "FullyQualifiedName~ProjectEditorBuildTemplateTests|FullyQualifiedName~ProjectValidatorBuildTemplateTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~BuildProjectPipelineTests|FullyQualifiedName~BuildTargetValidatorTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~PackageDeploymentServiceTests|FullyQualifiedName~HpcScriptGeneratorTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateWorkspaceServiceTests"
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter "FullyQualifiedName~PackageJobReaderTests|FullyQualifiedName~BuildPayloadParityTests"
dotnet test src/dotnet/Mocassin.Cli.Tests/Mocassin.Cli.Tests.csproj -c Release --filter "FullyQualifiedName~BuildTargetParityTests|FullyQualifiedName~BuildCommandParityTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildTemplateEditorTests|FullyQualifiedName~BuildTemplateUsageNavigationTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildPreflightTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildRunTests|FullyQualifiedName~BuildGuiParityTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildHistoryTests|FullyQualifiedName~BuildDeployTests|FullyQualifiedName~BuildSettingsTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildProblemsNotificationShortcutTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildAccessibilityTests|FullyQualifiedName~BuildLayoutTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildAcceptanceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildScreenshotTests|FullyQualifiedName~IconAssetTests|FullyQualifiedName~ToolTipContractTests|FullyQualifiedName~ScrollGutterTests|FullyQualifiedName~EditorTypographyTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ModelUsageIndexTests|FullyQualifiedName~JobTemplateUsageTests|FullyQualifiedName~JobTemplateExpansionPreviewTests|FullyQualifiedName~ParameterizationWorkspaceLifecycleTests|FullyQualifiedName~TransitionEditorNavigationTests|FullyQualifiedName~Problems"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~AppSettingsReaderTests|FullyQualifiedName~SettingsContractTests|FullyQualifiedName~AppSettingsStoreTests|FullyQualifiedName~ViewLocatorTests|FullyQualifiedName~ShellRenderTests"
./tools/verify.sh docs --require
```

### Public API baselines and documentation updates

- API baselines in the implementation change (settled names): `Mocassin.Core/PublicAPI.Unshipped.txt`
  (`ProjectEditor.AddBuildTemplate`/`UpdateBuildTemplate`/`RemoveBuildTemplate`/`RemoveBuildTemplates`/
  `RecoverBuildTemplates`); `Mocassin.Packages/PublicAPI.Unshipped.txt` (`IBuildPipeline.BuildProjectAsync`/
  `BuildProjectToCompletionAsync` and `BuildPipeline` overrides; `BuildTargetValidator`/`BuildTargetCheckResult`;
  `PackageDeploymentService`/`PackageDeployRequest`/`PackageDeployResult`/`PackageDeployValidationResult`;
  `HpcScriptGenerator`/`HpcScriptKind`/`HpcScriptRequest`/`HpcScriptResult`); `Mocassin.Results/PublicAPI.Unshipped.txt`
  (`IMslPackageJobReader`/`MslPackageJobReader`/`PackageJobInfo`/`PackageJobPage`). Update API baseline DLLs via
  the repository baseline tool and keep ApiCompat green. App.ViewModels/App.Views add only internal types
  (PublicSurfaceTests unchanged).
- Documentation updated in the implementation change: `AGENTS.md` (current state: 26C implemented, remote deploy/
  27/28/31 deferred); `README.md` (current-state prose and area table updated when 26B/26C land);
  `dev/docs/specifications/spec-26-...md` (26C implementation status, app-local default/history, owner-approved
  GUI-advisory estimate, deferred remote deploy); `dev/docs/specifications/spec-23a-workspace-and-project-lifecycle.md`
  §6.1 (normative `mocassin.settings` v1 JSON/table/rule with the additive `build` block; remove “no other keys”
  wording and state additive fields); `dev/docs/specifications/parity-matrix.md` (Build/deploy UI row/notes, Build
  template selection UI, Build history optional app-local note, Remote deploy deferred);
  `docs/reference/file-layout.md` (`mocassin.settings v1` JSON/table/additive-fields paragraph with `build` block,
  caps, tolerance, non-portability); `docs/user-guide/settings.md` (build block, default marker, history,
  non-portability, caps); `docs/user-guide/building.md` (GUI build flow, build templates/default, preflight/
  estimate label, stages/progress/cancel/log/result/inspect/verify/job table/history/deploy/HPC, ADR 0019
  reconciliation, jobs folder/io-root, no remote); `docs/user-guide/job-templates.md`,
  `docs/user-guide/parameterization.md`, `docs/user-guide/energy.md` (Build this template enabled, build-template
  usage navigable, unlinking in Build workspace, boundary text removed); `docs/getting-started/first-project.md`,
  `quickstart.md`, `dev/docs/development/platform-checklist.md` (F5 build, Ctrl+R reload);
  `docs/reference/project-format.md` (build-template output-name stem validation note; shape unchanged);
  `docs/reference/cli.md` unchanged (no CLI contract change); `NOTICE.md`/`IconsProvenance.md` for the glyph;
  `dev/docs/development/ui-architecture.md`, `ui-interaction-contract.md`, `ui-visual-contract.md` (Build
  workspace/stages/sections/commands/gestures/glyph/layout/baselines/icons counts). No change to
  `data-contracts.md` shape, `contracts/**`, `docs/reference/msl-format.md`, or any ADR. The design note is
  deleted before the merge.

## 7. Non-goals, risks, decisions, and open questions

### Explicit deferred list

- **Remote SSH/SFTP deploy** and **spec 19 remote deployment**/submit helpers: not implemented; `parity-matrix.md`
  keeps "Remote deploy" `N`/deferred; `open-decisions.md` remains post-1.0. Only local deploy and local generated
  SLURM/PBS helpers + job list are in 26C.
- **26B job-template editing scope**: only the shortcut integration seam (§1) and boundary-text/usage-navigation
  updates; no job-template model/editor redesign.
- **Spec 27 (3D viewer), spec 28 (run monitoring, notification center/actions, result collection/`.msr` UI,
  analysis dashboard, MMCFE UI, lattice recycle), spec 31 (packaging/release), spec 19 solver/HPC wrapper changes
  (`tools/hpc` scripts unchanged), spec 20/22**.
- No new solver/compiler/CLI production change; no CLI report/event/exit-code/contract change; no new diagnostic
  code; no project/package/state schema shape change; no package append/rebuild; no result collection; no new
  dependency; no remote credentials/secrets; no per-job `Job%05d` folder creation/copying (ADR 0019 sharded output);
  no automatic repair/auto-delete of duplicated/null build-template identities; no project undo for app-local
  default/history.

### Reviewer-confirmed decisions recorded

1. App-local default marker/history in `mocassin.settings` (additive `build` block) approved, with the normative
   docs in §7 and exact schema/caps/tolerance/ordering in §2; no project field/sidecar.
2. **F3 owner decision:** GUI-advisory use of 26B `EstimatePackageBytes(BuildPreview)` in 26C preflight only,
   clearly labelled, no CLI/report/package/hash/persistence/data-contracts promotion (§3).
3. Gestures F5 build, Shift+F5 cancel, Ctrl+Shift+B picker; `project.reload` moves to Ctrl+R
   (`GestureModifier.Primary`), docs and tests updated, unique-gesture catalog test.
4. ADR 0019 deploy interpretation confirmed: local deploy writes only the chosen package plus optional helper
   scripts/job list and optional empty `jobs/` root; no per-job folders or shard copying; `jobs/` is the generated
   scripts' `--io-root` when selected (F10).
5. Problems `build` source lifecycle clarified in §5 (latest preflight/build per project, later preflight replaces
   build source, project switch only changes displayed rows, workspace close clears only that project); no
   notification-center/action API in 26C.
6. Minimal 26B call-site wiring allowed only if merged 26B lacks the `RequestAsync` call; at `db61c2b` it already
   wires it, so 26C changes no 26B production file if the merged branch keeps that state. The shortcut uses the
   real `SelectNode`/`TryNavigate` seam and inherited `RequestSelection(Guid)`.
7. Post-publication verification failure keeps the published package and reports verification-failed; pre-publication
   failure/cancellation leaves no partial package and preserves any existing package.

### Risks and mitigations

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Long builds block UI or lose progress | Builder | Background pipeline with bounded event channel, UI dispatcher marshalling, throttled progress, display-only ETA, stage/job cancellation, coordinator independent of section; tests for progress/cancel/no-freeze |
| Cancellation/atomicity leaves partial packages or corrupts existing | Builder | Reuse writer temp/fsync/atomic-rename and overwrite guard; GUI never writes packages directly; pre-publication cancel/failure tests assert no temp/partial and byte-identical existing; verify failure keeps published package |
| GUI and CLI drift (selection/counts/writer/preview/summary/target precheck) | Builder | Same `IBuildPipeline` in-memory entry, resolver, path resolver, preview builder, `JobTemplateWorkspaceService`, verifier/inspector; parity tests for payload hashes/summary/preview/inspect and the named CLI/GUI target-check parity test; no UI count/hash formula |
| Stage order/failure mapping misreports the real pipeline | Builder | Monotonic six-stage projection table (§3) keyed to actual `Select`/`Validate`/`Compile`/`ValidateBuild`/... events; failure mapping disambiguated by phase; named order/failure tests |
| Activation path mismatch (Explorer/menu project ID vs template IDs) | Builder | `Activate` special-case before ID validation mirroring 26A; `SelectObject`/`FocusProperty` still enforce known IDs/`Guid.Empty`; named explorer/menu/stale tests |
| Build history/default schema, docs, or cross-machine behavior | Builder | App-local additive settings block, exact schema/ordering/caps/tolerance, shared settings write gate (`MutateAsync`), spec-23a/file-layout/README/user-guide updates, no project schema/ADR |
| Deploy path traversal/symlink escape or shell injection | Builder | Service-side bare-filename/root/containment/symlink guards, atomic staged copy/rename, `Overwrite` for package+helpers, single-quoted script literals with validation, adversarial traversal/metacharacter/control tests; UI pre-check uses service validation |
| HPC script drift/wrong shard/jobs folder relationship | Builder | Self-contained generator follows spec-19 wrapper validation/quoting/no `module`/`eval`/`--seed`; `jobs/` connected to `--io-root` when selected and scheduler default otherwise; fake-solver execution tests; tools/hpc unchanged |
| Estimate misused as contract | Builder | Owner-approved GUI-only advisory with formula/label/scope pinned; no `build-v1`/report/persistence/hash/data-contracts change; tests |
| Large project (99,999 jobs) or wide tables freeze UI | Builder | No per-job materialization in preflight; paged job reader (200/page) with bounds; virtualized template table/shared surface; bounded log; cancellation; cap tests |
| Problems/build diagnostics leak or stale across projects/reopen | Builder | Per-project `BuildDiagnosticsService`, latest preflight/build rule, clear only on workspace close/replace; active-project switching changes display only; tests |
| Stale model/package applied silently | Builder | Captured snapshot + model hash; preflight stale after edits; model-changed-during-build warning; reload/replace cancels; `Saved` no invalidation; tests |
| Loaded-invalid build templates dead-end or bypass validation/null loss | Builder | Explicit recovery overlay with atomic `RecoverBuildTemplates` final candidate, null-entry preservation, batch removal, one undo, residual/unrelated rejection; identity blockers view-only; tests mirror 26B |
| 26B not merged or its final seam differs | Lead/Builder | Implementation starts only after 26B lands on `main`; if the shortcut/navigation/preview API differs, re-freeze this design; no work on `change/26b-job-templates` |
| Settings lost-update race between build writes and settings dialog | Builder | Single settings write gate and `MutateAsync` used by build/default/history and all internal field-level writers; concurrency tests |
| Structure-policy violations in new App/Packages files | Builder | Planned folders split under 20 files, single-type files/namespaces, partials beside their type, verified with the structure test/architecture gate |
| Key-gesture conflict (F5 reload vs F5 build) | Builder | F5 = `build.run`, reload moved to Ctrl+R, docs/tests updated, unique-gesture test |
| New public API/App layering drift | Builder | Minimal additive Core/Packages/Results APIs with settled names and baselines/ApiCompat; App view models internal, no `System.IO`/hashing tokens; boundary tests; no new dependency/ADR |

### Dependencies and ADRs

- **No new dependency** (NuGet, npm, Python, Rust, or icon package). `Mocassin.Results` is already referenced by
  `Mocassin.App.ViewModels`; `Mocassin.Packages` stays free of a `Results` reference; `Mocassin.Cli` production code
  is unchanged; Icons remain vendored geometry with provenance.
- **No new ADR.** All decisions are additive APIs (ADR 0013), existing immutable package/atomic publication
  (ADR 0011), existing validation/DI/layout rules (ADR 0003/0009/0015/0019/0020), and the additive app-local
  settings block under ADR 0003's settings rule, now documented normatively in spec-23a §6.1 and
  `docs/reference/file-layout.md`. No project/package/state/contracts format change.

### Remaining open questions for the design reviewer

None blocking: all F1–F12 findings and owner/reviewer decisions are resolved in this revision. Conditional
sequencing note remains: if the final merged 26B public/app seam differs from `cef5b50`/`db61c2b` (shortcut
signature/wiring, `SelectNode`/`TryNavigate` navigation, or preview DTO shapes), 26C revises and re-freezes this
note before implementation. Any future CLI target-check deduplication or notification-center actions are outside
26C (spec 12/28), with the named parity test and deferred scope here.
