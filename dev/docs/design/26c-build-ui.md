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
solver/CLI production change, no new diagnostic code, no new dependency, and no remote deploy.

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
and the frozen 26B design note at `cef5b50ae4caa02a54b069ea86d79d7b1597b22b`
(`dev/docs/design/26b-job-templates.md`).

## 1. Change boundary, sequencing, and 26B/25C integration

### Spec-26 slices and this change's boundary

Spec 26 remains three merged slices:

- **26A — parameterization workspace (implemented, `29c49df`):** template list/lifecycle, signature compatibility,
  site energies, pair/group/frequency editors, completeness/quality, rebase, JSON/CSV exchange. It still blocks
  deleting or repairing a build-template-referenced parameterization and names the 26C boundary.
- **26B — job-template editor (in progress on `change/26b-job-templates`; frozen design `cef5b50`):** the
  `model.jobTemplates` document/tree/detail editor, preview, recovery, navigation, usage, and 25C create-template
  navigation. It exposes the inert `IBuildTemplateShortcut` seam and the non-navigable build-template usage edges.
- **26C — build template, build/deploy UI, history (this change):**
  - the Core build-template CRUD/recovery operations and output-name stem validation;
  - the `build.workspace` document: build-template master-detail, signature/reference diagnostics, default
    marker, Build panel (preflight, options, stages/progress/ETA/cancel/log, success/failure/result, job table,
    inspect/verify/copy/open/log export), Deploy & history sections;
  - the shared GUI library path: additive in-memory `IBuildPipeline` entry points, `BuildTargetValidator`, a
    paged read-only package job reader in `Mocassin.Results`, and local deploy/HPC helper generators in
    `Mocassin.Packages.Build.Deploy`;
  - app-local build history and default build template in the versioned `mocassin.settings` document;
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
  the public `long` advisory `EstimatePackageBytes(BuildPreview)`; `BuildPreview` including
  `FirstJobId`/`LastJobId`/`SeedFingerprint`; the shared `ILatticePreviewService`/`BuildPreviewBuilder`.
- **`IBuildTemplateShortcut`** (`App.ViewModels`, `bool IsAvailable`, `Task<bool> RequestAsync(JobTemplateId)`)
  and **`UnavailableBuildTemplateShortcut`**. 26C replaces only the DI registration with
  `BuildTemplateShortcut : IBuildTemplateShortcut` (`IsAvailable => true`), backed by the build workspace opener.
  Semantics of `RequestAsync(jobTemplateId)`: with no active project it returns `false` without opening anything.
  If one or more build templates reference that job template, it opens/activates the project's Build workspace,
  selects the default-marked matching template when present else the first matching template in the project's
  canonical template order, switches to the **Build** section, and returns `true`; it does not mutate the project.
  If no build template references it, it opens/activates the Build workspace, switches to **Build template**, opens
  the uncommitted new-template form prefilled with that `JobTemplateId` and the sole project parameterization
  template when exactly one exists (otherwise blank with the picker/explanations), and returns `true`; nothing is
  committed or undone until the user applies the form.
  The frozen 26B contract already requires `JobTemplateExpansionPreviewViewModel.BuildTemplateAsync` to invoke
  `buildShortcut.RequestAsync(templateId)`; 26C verifies this call site in the merged 26B. If the merged 26B still
  leaves the call as a no-op stub, 26C includes the minimal call-site wiring (and updates the explanation/help
  text from the 26C-placeholder wording) as part of integration; this is the only permitted 26B-file edit.
- **`JobTemplateEditorViewModel` selection/navigation** (`RequestSelection`, `jobTemplate/{templateId}`) and the
  project `project/{id}/jobTemplates` route handler (`IProjectNavigationRouteHandler`) are reused unchanged.
- **Usage edges:** 26B's `ModelUsageIndex` entries for `BuildTemplate → JobTemplate` and 26A's
  `BuildTemplate → ParameterizationTemplate` become `IsNavigable = true` with `ModelObjectRef.BuildTemplate(id)`
  paths; 26C does not change their blocking nature. 26B/A explanations that still say build-template editing is
  "deferred to 26C" are updated to point at the Build workspace; the owning job/parameterization editors still
  block deleting a referenced template (the user unlinks or edits it in Build first).
- **25C integration:** the created-from-simulation job template is editable in 26B and, after 26C, immediately
  buildable via the enabled **Build this template** button; the 25C usage edge (`simulation → job template`) and
  deletion block stay owned by 25C/26B. No 25C production code change is needed.
- **Sequencing:** 26B is not on `main` at this design freeze. Implementation begins only after `change/26b-job-templates`
  is merged to `main` and synced into `change/26c-build-ui`; if the merged 26B public/app seam differs materially
  (for example the shortcut signature, navigation path, or preview DTO shapes), revise and re-freeze this design
  note before implementing. The implementation freeze merges `main` again and runs `./tools/verify.sh all --require`
  once. This design phase runs only `./tools/verify.sh docs --require`.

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

### Planned paths

- **Core:** `src/dotnet/Mocassin.Core/Editing/ProjectEditor.BuildTemplates.cs` (new partial:
  `AddBuildTemplate`, `UpdateBuildTemplate`, `RemoveBuildTemplate`, `RemoveBuildTemplates`, `RecoverBuildTemplates`);
  `src/dotnet/Mocassin.Core/Project/ProjectValidator.cs` (output-name stem validation with existing `PROJ020`);
  `PublicAPI.Unshipped.txt`. No change to `BuildTemplate`, `ProjectJson`, `buildTemplate` JSON shape, project
  schema, or `PROJ` code set.
- **Packages:**
  - `Build/IBuildPipeline.cs`, `Build/BuildPipeline.cs`: additive in-memory `BuildProjectAsync` and
    `BuildProjectToCompletionAsync` sharing every stage with the file entry; no change to `BuildRequest`,
    `BuildResult`, `BuildEvent`, `BuildSelection`, `BuildPreview`, `BuildSelectionResolver`, `BuildPathResolver`,
    or `BuildScheduler` shape.
  - `Build/BuildTargetValidator.cs` (`BuildTargetValidator`, `BuildTargetCheckResult`): shared target-path
    pre-check for the GUI, matching `BuildPathResolver` and the CLI target rules without modifying the CLI.
  - `Build/Deploy/PackageDeploymentService.cs`, `Build/Deploy/PackageDeployModels.cs` (request/result),
    `Build/Deploy/HpcScriptGenerator.cs`, `Build/Deploy/HpcScriptModels.cs` (`HpcScheduler`, request/result),
    and `Build/Deploy/Internal/` if a helper file is needed. Files stay under the 20-file/800-line structure rules.
  - `PublicAPI.Unshipped.txt`.
- **Results:** `Packages/IMslPackageJobReader.cs`, `Packages/MslPackageJobReader.cs`,
  `Packages/PackageJobInfo.cs` (or concept file with `PackageJobPage`);
  `Packages/Internal/PackageJobReader.cs`; `PublicAPI.Unshipped.txt`. No change to
  `IMslPackageInspector`, `IPackageVerifier`, `PackageInspection`, `PKG` codes, or the package reader's
  verification behavior.
- **App view models (`Mocassin.App.ViewModels/Editors/Build/`):**
  - `BuildWorkspaceEditorViewModel.cs` (+ `Templates`, `Compile`, `Preflight`, `Run`, `Refresh`, `Navigation`,
    `Recovery` partials), `BuildWorkspaceEditorViewModelFactory.cs`, `BuildEditBuilder.cs` (pure candidate/name
    helpers), `BuildTemplateDetailViewModel.cs`, `BuildTemplateOptionViewModel.cs`,
    `BuildPreflightViewModel.cs`, `BuildRunViewModel.cs`, `BuildStageViewModel.cs`, `BuildLogEntryViewModel.cs`,
    `BuildResultViewModel.cs`, `BuildJobTableViewModel.cs`, `BuildDeployViewModel.cs`,
    `BuildHistoryViewModel.cs`, `BuildRecoverySession.cs`;
  - `IBuildWorkspaceSource.cs`, `BuildWorkspaceSource.cs`, `IBuildDiagnosticsService.cs`,
    `BuildDiagnosticsService.cs`, `ProjectBuildCoordinator.cs`, `IBuildWorkspaceOpener.cs`,
    `BuildWorkspaceOpener.cs`, `BuildTemplateShortcut.cs`, `BuildSummaryFormatter.cs`,
    `BuildLogFormatter.cs`, `BuildEtaEstimator.cs`;
  - `Documents/BuildWorkspaceDocumentViewModel.cs`, `Documents/DocumentKinds.cs` (`BuildWorkspace`),
    `Editors/ModelEditorDomains.cs` (`BuildTemplate`, `BuildWorkspaceEditor`, `AllBuildTemplates`, `All`),
    `Editors/Navigation/BuildTemplateNavigationTargetProvider.cs`,
    `Editors/Navigation/BuildTemplateProjectRouteHandler.cs`,
    `Editors/Navigation/BuildCommandRegistrar.cs`;
  - `Editors/Parameterization/ParameterizationSignatureStatusClassifier.cs` (internal shared classification
    extracted so 26A and 26C use one rule), `Editors/ModelUsageIndex.cs`/`ModelObjectRef.cs` navigability updates,
    `Icons/IconKeys.cs`; `Settings/Blocks/BuildSettings.cs`, `Settings/BuildSettingsService.cs`,
    `Settings/AppSettings.cs`, `Settings/SettingsDefaults.cs`, `Settings/AppSettingsValidator.cs`,
    `Settings/Json/AppSettingsJsonReader.cs`;
  - `Diagnostics/ProblemsChannelViewModel.cs` (add `build` source), `Diagnostics/DiagnosticItemViewModel.cs`
    (source label), `Dialogs/IStorageService.cs` (package-save picker).
  - Updates to `Editors/JobTemplates/JobTemplateExpansionPreviewViewModel.cs` only if required by the merged 26B
    call-site check above; `Editors/JobTemplates/JobTemplateUsageTests` navigability tests updated;
    `Editors/Parameterization` boundary text/tests updated; `Shell/ShellViewModel.Presentation.cs` (`project.reload`
    gesture and build commands registration).
- **App views (`Mocassin.App.Views/Editors/Build/`):** `BuildWorkspaceDocumentView.axaml(.cs)`,
  `BuildTemplateDetailView.axaml(.cs)`, `BuildPanelView.axaml(.cs)`, `BuildDeployHistoryView.axaml(.cs)`,
  `BuildJobTableView.axaml(.cs)`, `BuildRecoveryBannerView.axaml(.cs)`; `Icons/Icons.axaml`,
  `Icons/IconsProvenance.md`, `NOTICE.md` for the new `build` glyph (`hammer`); updated visual baselines.
- **App composition:** `Composition/AppServiceRegistration.cs` (register `IBuildWorkspaceSource`/
  `BuildWorkspaceSource`, `BuildDiagnosticsService`, `ProjectBuildCoordinator`/service, `BuildWorkspaceOpener`,
  `ProjectBuildCoordinator` lifetime, `PackageDeploymentService`, `HpcScriptGenerator`, `IMslPackageJobReader`/
  `MslPackageJobReader` (Results), `BuildTemplateShortcut` replacing `UnavailableBuildTemplateShortcut`, build
  editor factory, navigation provider, project route handler, explorer root, command registrar, `BuildSettingsService`);
  `Composition/AppHost.cs` only if the enumerable registration needs it.
- **Tests:** named in §6.
- **Docs:** named in §7. No edit to `contracts/**`, `data-contracts.md` (shape), `docs/reference/cli.md`,
  `.msl`/`.msr`/`.mcs` docs, or any ADR.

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
same rule as 26A (`Incompatible` if the template is structurally invalid/incompatible; `Unknown` when no compiled
session exists; `Current` on match; `Stale` on mismatch). The Build workspace has an explicit model-only
**Compile model**/**Cancel** action backed by the merged 26B `JobTemplateWorkspaceService.Compile` (model-only
snapshot with parameterizations/job templates/build templates withheld), keyed by `IProjectModelHasher.ComputeModel`;
a model change invalidates the compiled signature and shows "The model changed — compile to check signatures."
The signature status is not a diagnostic code; a stale template's build failure is reported by the existing
`PRM` diagnostics from the build pipeline's parameterization stage. Missing referenced templates show the
`PROJ010`/`PROJ011` diagnostics inline and in Problems.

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
  26B's `RecoverJobTemplates` (at least one update/removal; duplicate/null update IDs, duplicate removal IDs, or
  an ID in both arrays are programmer/validation errors; unknown update/removal IDs return `PROJ010`; replaces
  updates in place and removes the listed IDs, then one `Apply(..., "Recover build templates", ...)`; it does not
  bypass validation; one undo; residual diagnostics reject with no change).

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
  silently removes duplicates, matching 26A/26B.
- **Overlay:** for repairable build-template errors, a `BuildRecoverySession` overlays the committed project;
  template form edits, Add (to existing invalid set only when it clears/adds a valid record?), duplicate, and
  removals stage in the overlay without coordinator writes, undo, or dirty state. Build/preflight is disabled with
  "Apply recovery to build." **Apply recovery** computes `updates` and `removed` and calls
  `Coordinator.Apply("Recover build templates", (editor, project) => editor.RecoverBuildTemplates(project,
  updates, removed))`; acceptance commits all staged updates/removals in one undo and exits recovery; rejection
  (residual error, unrelated model/parameterization/job-template error, invalid identity) leaves project/undo
  untouched, keeps the overlay/selection, and shows the Core diagnostics inline/by row. **Discard recovery** drops
  the overlay. **Remove all invalid unreferenced build templates** stages removal of every invalid non-identity
  build template as one batch. Undo after recovery restores the loaded invalid state and re-enters recovery.
- **Unrelated errors:** because Core validates the whole project, a model/parameterization/job-template error
  rejects every build-template normal edit and recovery commit; the banner names the owning domain/codes and
  points to Problems/that editor. The build-template editor never bypasses Core and does not repair other domains.
  This mirrors 26B honestly.

### Default build template marker and build history storage (decision)

**Decision: app-local, in the versioned `mocassin.settings` document; no project/schema/ADR change.** The project
file stays byte-shape identical, `viewSettings` is not misused (it is camera/3D view state), and the CLI selection
token space is unchanged. Add one additive settings block:

```json
"build": {
  "projects": [
    {
      "projectId": "…",
      "projectPath": "…",
      "defaultBuildTemplateId": "…",
      "history": [
        {
          "completedUtc": "2026-12-27T12:00:00.0000000Z",
          "outcome": "succeeded",
          "packagePath": "…\\.msl",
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

- `BuildSettings`/`BuildProjectSettings`/`BuildHistoryEntry` live in `Settings/Blocks/`;
  `SettingsDefaults` caps history at **20 entries per project** and **50 projects** (oldest entries/projects pruned),
  well inside the existing 4 MiB settings cap; the existing atomic settings write and failure behavior apply.
  `AppSettingsJsonReader` reads the block tolerantly (missing block is empty; bad entries drop with warnings;
  caps enforced; malformed status/timestamp dropped); `AppSettingsValidator` normalizes and `BuildSettingsService`
  serializes read-modify-write updates through one `SemaphoreSlim` so concurrent project completions cannot lose
  each other's updates.
- **Default marker semantics:** at most one default build-template ID per project. It is set only by the explicit
  **Set as default** action (or automatically when the first template of a project is created), is ignored/cleared
  when the referenced template no longer exists, and clearing/deleting it does not auto-promote another template
  (with exactly one remaining template that template is the effective fallback anyway). Project undo/redo does not
  restore or revert the marker; it is a UI preference, not an undoable project edit. In a read-only project,
  template edits are disabled but **Set as default** (local preference) and build/deploy remain allowed.
- **History semantics:** every terminal build attempt (succeeded, failed, cancelled, or verification-failed) appends
  one entry with the injected clock time, outcome, output path when published (or the resolved target path when a
  build failed at write), job count/size/duration when available, template name/ID, and verification result.
  Preflight/inspect/verify do not append history. History is loaded on workspace open, newest first, bounded to 20,
  and **not** portable across machines or clones; it is keyed by `projectId` (so Save As/reopen on the same machine
  finds it, and a missing package path is shown honestly with its actions disabled). A settings save failure is
  reported as a non-fatal inline/log warning and never changes the build outcome. This is documented in
  `docs/user-guide/settings.md` and `docs/user-guide/building.md`; `parity-matrix.md` keeps Build history marked
  optional (`N`) with the app-local note. No project schema extension, no new file store, no ADR is required
  (this is an additive application-local preference/history block under ADR 0003's settings rule, like `session` and
  `autosave`; a project-resident marker/schema field was rejected as cross-machine-contract churn and an
  unrequested format change).

### Selection resolution parity and GUI defaults

The GUI uses the same `BuildSelectionResolver`/`BuildPathResolver` as the CLI and never invents a second
selection rule. The Build workspace's effective selection is:

1. The explicitly selected build template row, if any and still present;
2. Else the valid app-local default marker for the project;
3. Else the single project build template (the CLI auto-select rule);
4. Else `null` — the resolver's own project-defaults path: explicit job template? none in GUI build panel; the
   resolver chooses the single project job template and the single project parameterization, or the implicit
   default parameterization when the project has none, and reports ambiguity.

The GUI passes the selected effective `BuildTemplateId` explicitly to `BuildRequest` when steps 1–3 yield a
template; otherwise it leaves `BuildTemplateId = null` so the resolver applies CLI project-default selection. GUI
has no per-run `--job-template`/`--parameterization` override pickers in 26C: the build template is the recipe,
and project defaults cover the no-build-template case (for example `samples/jobs/ceria-temperature-sweep.mocprj`,
one job template and zero parameterizations -> implicit default). `--template`/`--job-template`/
`--parameterization` CLI semantics and `data-contracts §5.7.1` are unchanged; in particular the app-local default
marker does **not** change CLI auto-selection (several build templates without `--template` remain `CLI004`).
When several templates exist and no marker/selection exists, GUI shows a selection message and disables Build
until the user selects or marks one; `Ctrl+Shift+B` opens the picker. The Build panel always reports the
**effective** selection from the pipeline result (`BuildResult.Selection`), including implicit-default
parameterization and resolved output path, matching `build-v1`.

### Build request options and output

The Build panel exposes exactly:

- **Output path:** text field + **Browse…** (`IStorageService.PickSavePackageAsync`, `.msl`); default is
  `BuildPathResolver`'s result (build template `OutputName` stem + `.msl` in the project directory, else
  `<project-stem>.msl`). Blank means the computed default; an explicit path is passed as `TargetPath` verbatim
  after full-path resolution (same as CLI `-o`); the effective path is shown in preflight.
- **Overwrite (force):** unchecked by default; maps to `BuildRequest.Overwrite`; the CLI `--force` behavior.
- **Compact Zstd:** unchecked by default; maps to `BuildRequest.Compact` (quality 9 + vacuum).
- **Partial job range:** text field default `all`; uses `JobSelection.ValidateSyntax` for immediate inline syntax
  feedback and the pipeline's full `JobSelection.Parse` after expansion; the effective canonical expression and
  expanded/selected counts come from `BuildResult` (never recomputed in the UI).
- **Parallelism:** integer expression field defaulting to `Environment.ProcessorCount` (via an injected/platform
  default supplied by the app, not `Environment` in ViewModels), `1..256`; maps to
  `BuildRequest.MaxDegreeOfParallelism` (applies to compile and lattice-generation concurrency; output order and
  hashes stay identical for any value).

No `WarningsAsErrors` control is added in 26C (CLI-only flag; UI shows warnings rather than promoting them).
Preview/Preflight ignores output path/overwrite/compact/parallelism; changing those does not re-run preflight.
The target pre-check (`BuildTargetValidator.Inspect(projectPath, targetPath, buildTemplate, overwrite)`) reports:
invalid path / missing parent directory / directory target / existing target without overwrite; GUI shows the
message and blocks Build until corrected (no new diagnostic code; no temp file created). CLI keeps its own
existing pre-check and is not modified in this change; the shared `BuildPathResolver` is used by both.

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
- The app seam `IBuildWorkspaceSource` (`BuildWorkspaceSource`) wraps this pipeline plus the other shared
  services; view models never implement compile/expand/write/preview logic:
  - `IAsyncEnumerable<BuildEvent> BuildAsync(Project, BuildRequest, CancellationToken)` →
    `IBuildPipeline.BuildProjectAsync`;
  - `LatticePreviewCompilation CompileModel(Project, CancellationToken)` →
    `JobTemplateWorkspaceService.Compile` (model-only signature check);
  - `long EstimatePackageBytes(BuildPreview)` →
    `JobTemplateWorkspaceService.EstimatePackageBytes` (see estimate decision below);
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

### Preflight = pipeline preview, one shared source

Preflight is the same shared pipeline with `BuildRequest.Preview = true` on the current in-memory project:
`BuildProjectAsync` runs `Select`, `Validate`, `Compile`, `ValidateBuild`, `Parameterize`, `ExpandJobs`, and the
shared `BuildPreviewBuilder` (lattice/doping preview for selected configs), returning a `BuildResult` with
`Preview`, `Selection`, `JobSelection`, `Identity`, `Diagnostics`, and `Timings`. There is no second preflight
service or UI count formula. The preflight view model displays only projections of that result:

- `BuildResult.Identity.ModelSignature` (model signature); `Selection.BuildTemplate`, `Selection.JobTemplate`,
  `Selection.Parameterization`/`ImplicitDefaultParameterization`; `Selection.OutputName`; `JobSelection` counts and
  canonical expression (`ExpandedCount`/`SelectedCount`); `Preview.TotalJobs`; `Preview` collections/configs summary
  (reused from the typed payload, not recomputed);
- warnings/errors from `BuildResult.Diagnostics` (deduplicated/sorted by the pipeline);
- the advisory package-size estimate via `JobTemplateWorkspaceService.EstimatePackageBytes(Preview)` **only when
  `Preview` is non-null**, labelled with the 26B wording:
  "Advisory estimate of variable job/lattice package data (uncompressed, no lattice reuse; excludes shared model
  payload); measured exactly after a build." It is UI-only, not persisted, not hashed, not a preflight/report
  contract, and not added to `build-v1` or any CLI output. (Decision: 26C consumes the existing advisory estimator
  as a clearly labelled GUI advisory only; `data-contracts.md §5.7.3` stays size-neutral and no contract decision
  changes. If the owner later wants a formal preflight estimate contract, that is a separate data-contracts
  decision.)
- If selection fails with no library diagnostic (ambiguity/wrong kind), the UI shows a plain selection message
  (same text categories as the CLI's `SelectionMessage`: select a build template / no job template / ambiguous
  job or parameterization templates) and **no invented `Diagnostic` code**. Library `PROJ010` diagnostics are
  shown verbatim. If preflight fails, the UI clears the previous model signature/counts/estimate (no stale partial
  summary) and shows diagnostics.
- Preflight runs off the UI thread with cancellation, a request version/snapshot guard, and a single in-flight
  request; a late/cancelled result is discarded. It auto-runs (debounced) when the workspace opens, when the
  effective build template selection changes, and when the job-range field changes to syntactically valid text;
  an explicit **Refresh preflight** always runs. Any project `Edited`/`Undo`/`Redo` marks the preflight stale
  ("The project changed — refresh preflight") and does not auto-recompile; `Saved` leaves it current; `Replaced`
  cancels and clears it. Starting a build cancels an in-flight preflight.

### Stages mapping, progress, ETA, logging, cancellation

The pipeline's ordered stages map onto the six required UI stages (the pipeline itself is unchanged):

| UI stage | Pipeline events covered | Progress / failure |
| --- | --- | --- |
| **Validate** | `Select` (selection errors), `Validate`, `ValidateBuild` | indeterminate; selection/validation diagnostics; failed stage = Validate |
| **Compile** | `Compile` | indeterminate; compiler diagnostics |
| **Parameterize** | `Parameterize` | indeterminate; parameterization diagnostics |
| **Expand** | `ExpandJobs` (+ `BuildStarted` counts) | indeterminate until selected count known |
| **Write** | `GenerateAndWriteJobs` + `Publish` | determinate fraction = completed/selected, current job label, elapsed/ETA; writer/lattice diagnostics |
| **Verify** | caller-composed `IPackageVerifier.VerifyAsync` | indeterminate; `PKG` diagnostics |

- Only one build per project coordinator runs at a time; Build/F5 are disabled/no-op while a build is active.
  Build start cancels preflight, captures the immutable project snapshot, resolved selection/output, model hash
  (`IProjectModelHasher.ComputeModel`), and options; it never mutates the project, saves it, moves the undo stack,
  or changes dirty/save-point state (GUI builds unsaved current edits; the package is built from that snapshot).
- `BuildEvent` stream is consumed on a background task with `CancellationTokenSource`; UI mutations are marshalled
  through `IUiDispatcher` and guarded by a run version; a late event/result after cancellation or replacement is
  discarded. Progress is shown from `BuildProgress` (monotonic completed/total, current label, elapsed); the UI
  computes a display-only ETA from 8–64 samples (`BuildEtaEstimator`, same policy as the CLI, never affects the
  build); final progress is always shown for the last completed job. Progress bars/labels are text+value, never
  colour-only.
- Cancellation (`Cancel` button / `Shift+F5` / closing the Build document / reload replacement) cancels the
  coordinator token. Before publication the writer deletes the temp file and leaves any existing package intact;
  build status is `Cancelled`, shown as cancelled (not an error), no partial package. Cancellation after publication
  (during verify) leaves the published package, reports cancelled with verification skipped, mirroring the CLI.
- Log capture: the coordinator records timestamped `BuildLogEntry(TimestampUtc, Level, Text)` lines from an
  injected `TimeProvider`: workspace/build start (project, template/selection, output, options, captured model
  hash), stage start/completion with elapsed, counts, each diagnostic (level from severity, code/message/path),
  generation milestones at progress throttling boundaries (not every job; current job is in progress UI), verify
  start/result, cancellation/failure summary. The log pane is a read-only virtualized list bounded to the latest
  5,000 entries (oldest trimmed; header/export notes trimming); **Export log…** writes a UTF-8 no-BOM timestamped
  text file through `IStorageService.PickSaveTextAsync`/`WriteTextAsync` (extension `log`) with build metadata and
  retained entries. Log text never contains remote-deploy secrets (there are none in 26C).
- Failure mapping: `BuildResult.Status/Failure` is mapped to a failed UI stage (from the last started stage/event
  and failure kind), a plain message for empty-diagnostic failures, the authoritative `BuildResult.Diagnostics`
  list (code/severity/message/path/hint, navigable), and the log. The UI never invents CLI codes (`CLI001`–`CLI009`)
  or rewrites domain codes. Exact mapping:

| Failure | UI result |
| --- | --- |
| `TemplateSelection` / `JobSelection` | failed Validate stage; library diagnostics if any, else the selection/job-range message; no package |
| `Load`/`Validation` / `JobExpansion` / `Preview` | failed stage (Validate/Expand/Write as reached); diagnostics; no package |
| `Compilation` | failed Compile; compiler diagnostics; no package |
| `Parameterization` | failed Parameterize; `PRM` diagnostics; no package |
| `LatticeGeneration` | failed Write; lattice/doping diagnostics; writer temp deleted, no partial/existing preserved |
| `Io` / `PackageWrite` | failed Write (or Verify if after publish); writer's `PKG` diagnostics or plain I/O message; existing package preserved unless already published |
| `Internal` | failed stage/Write with plain internal-error message; temp cleaned |
| Post-publication verify `IsValid == false` | build published; result state **Verification failed**, failed Verify stage, `PKG` diagnostics, package path/size/counts shown, package kept |
| Cancelled | cancelled state; stage marked Cancelled; no partial (or published package kept if cancelled during verify) |

### Success result, inspect/verify, job table, and summary parity

- On success the result card shows the package path, byte size, job count, duration (`BuildResult.Elapsed`),
  verification state, selection summary (effective template/job template/parameterization/implicit default/
  effective output), and actions: **Open folder** (`IShellLauncher.OpenFolderAsync` on the directory from
  `IProjectFileProbe.GetDirectoryName`), **Inspect**, **Verify**, **Copy summary** (`IClipboardService`), and the
  log **Export log…**. Success summary counts (job count, model/lattice counts, reuse factor, selection) come from
  `PackageWriteResult` + the `PackageInspection` returned by verification (the same projection `mocassin inspect`
  prints); the build summary therefore matches `mocassin inspect`, and the Inspect action calls
  `IMslPackageInspector.InspectAsync` on the same file to prove it. The verification result's ordered checks
  (`PKG` codes/passed/message) and diagnostics are shown in a read-only list; `PKG009` stays a warning.
- Inspect/Verify actions run off the UI thread with cancellation/busy state and report I/O/`InvalidDataException`
  errors as plain inline messages (never crashes); Inspect is tolerant of non-fatal package defects as the CLI is,
  Verify reports the ordered checks. Their results are cleared when the package path changes.
- **Job table:** after a successful/published package exists (current build or a selected history entry with an
  existing file), the table is loaded from the package through the new paged read-only Results reader, not from
  UI recomputation. Columns: Job ID, Collection, Configuration, Kind (`kmc`/`mmc`), Temperature (K), Lattice
  (`A×B×C`), Doping (`doping_info`, `—` when empty; explicit truncated/full-value tooltip allowed for long
  values). Rows are ordered by `job_id`; a partial build keeps its gaps. The table is paged (page size 200,
  `Previous`/`Next`, page/total text) over the offset/limit reader, uses the shared table surface, one tab stop,
  and never materializes 99,999 rows; the result card states "Collected results live in the `.msr` store, not in
  this package." Reading a page is cancellable and errors show inline.
- The 99,999-job cap stays enforced by validation/build (`JOB019`); the GUI adds no second job limit; a preview/
  build over the cap shows the `JOB019` error and no partial package. UI never creates per-job rows for preflight;
  preflight shows per-collection/per-config summaries only.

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
sidecars, validates path/offsets/counts (`count` bounded, e.g. 1..1000; `offset >= 0`; empty page beyond the end),
returns rows ordered by `job_id` and `TotalCount` from the `jobs` table, and throws `InvalidDataException` for an
unreadable/unsupported package schema (aligned with `MslPackageInspector` behavior). It never mutates the package
and uses bounded parameterized queries; hostile/corrupt files return diagnostics/errors rather than unbounded
allocation. Public API baseline updated; no change to `IMslPackageInspector`/`IPackageVerifier`.

### Deploy and HPC helper services (Packages)

A new `Mocassin.Packages.Build.Deploy` module owns all filesystem work for deploy/helpers so view models keep the
no-`System.IO` boundary and tests use real files. Public API baseline updated:

- `PackageDeploymentService`:
  - `Task<PackageDeployResult> DeployAsync(PackageDeployRequest request, CancellationToken)` where
    `PackageDeployRequest(SourcePackagePath, DestinationDirectory, FileName?, Overwrite,
    WriteSlurmScript?, WritePbsScript?, PrepareJobsDirectory, JobIds)`; copies the immutable `.msl` from a
    read-only source stream to a temp file in the destination directory, flushes, and atomically renames to
    `<destination>/<FileName or source file name>`. It rejects a destination that resolves to the source path,
    requires `Overwrite` for an existing destination package (else fails with a message/node and leaves it
    byte-identical), never writes to the source directory/file, and verifies the copied byte length/hash matches
    the source (`PackageDeployResult` reports `PackagePath`, `Sha256`, `SizeBytes`, script/job-list paths,
    `JobsDirectory?`). Helper files are generated/precomputed before writing, written via temp+rename; `jobs/` is
    created only when requested (see ADR 0019 decision below). Cancellation/failure cleans up temp files and leaves
    the source and existing destination untouched.
  - `Task<HpcHelperResult> WriteHpcHelpersAsync(HpcHelperRequest request, CancellationToken)` writes a SLURM or
    PBS script plus a job list **next to the package** by default (`OutputDirectory` defaults to the package's
    directory): `<package-stem>-slurm.sbatch`, `<package-stem>-pbs.pbs`, and `<package-stem>.jobs.txt` (sorted
    selected job IDs, one per line, UTF-8 no BOM). Existing files require `Overwrite`; the package itself is never
    modified. `PackageDeployRequest`'s helper options use the same generator, writing the scripts/list next to the
    deployed package.
- `HpcScriptGenerator` (called by the service) generates self-contained Bash scripts following the spec-19
  `tools/hpc` wrapper contract, with no new dependency:
  - SPDX MIT header; scheduler directives (`#SBATCH --job-name=mocassin`, output/error patterns for SLURM;
    `#PBS -N mocassin`, `-j oe` for PBS);
  - default package path resolved relative to the script directory (`"$(dirname "$0")/<package-file>"`), job list
    path relative to the script directory (`<stem>.jobs.txt`), `MOCASSIN_SIM` override default `mocassin-sim`; no
    `module` invocation, no `eval`, no `--seed`;
  - SLURM: validates `SLURM_ARRAY_TASK_ID` against `^(0|[1-9][0-9]{0,4})$` before any arithmetic/line lookup, maps
    the 0-based array index to sorted job-list line `index+1`, validates the selected job id `^[1-9][0-9]{0,4}$`,
    requires `SLURM_SUBMIT_DIR`, and execs `"$MOCASSIN_SIM" --db "$DB" --job "$job_id" --io-root "$SLURM_SUBMIT_DIR"`
    preserving the solver exit code;
  - PBS: validates `PBS_ARRAY_INDEX`/`PBS_ARRAYID` conflict and raw id with the same pre-arithmetic rule, maps
    index to job-list line, defaults `MOCASSIN_IO_ROOT` to `PBS_O_WORKDIR`/`PWD`, changes into `PBS_O_WORKDIR`
    when set, and execs the same solver command;
  - the script header documents the matching submit array bounds (`sbatch --array=0-(N-1) …` / `qsub -t 0-(N-1)`)
    and that output uses the ADR 0019 1000-job shard layout under `--io-root`; values are quoted for Bash;
  - the generated job list is the **sorted selected job IDs** for the package (for a partial package, only the
    IDs present in `jobs`); the UI obtains those IDs from `BuildResult.JobSelection.JobIds` or by paging
    `IMslPackageJobReader` for a history/package path. Both direct contiguous and list modes remain supported by
    the script grammar, while the generated script defaults to the list file so a partial/gapped selection works
    unchanged; the job list file is always written for generated helpers, satisfying the spec's "script and job
    list next to the package".
- **ADR 0019 reconciliation:** there are no per-job `Job%05d` folders in the current contract; a solver creates
  1000-job shard directories under `--io-root`. Local deploy therefore interprets the spec's "copy job
  folders/scripts" as optional **Write HPC helper scripts and job list** and optional **Create jobs output folder
  (`jobs/`)**; it does not create 99,999 per-job folders and does not copy existing solver shards (shards are
  output, not package content; copying/moving outputs is outside 26C). This is recorded in `docs/user-guide/building.md`
  and the parity-matrix note; tests pin it.

## 4. Build workspace UX, layout, commands, and visuals

### Document, descriptor, explorer, icon, commands

- `DocumentKinds.BuildWorkspace = "build.workspace"` (project-scoped key `(build.workspace, projectId)`),
  `ModelEditorDomains.BuildTemplate = "buildTemplate"`,
  descriptor `BuildWorkspaceEditor` (domain `buildTemplate`, document kind `build.workspace`, title **Build**,
  object noun `build template`, empty message "No build templates yet — add a recipe selecting a job template and
  parameterization, or build with project defaults.", icon key `build`, description "Create build recipes, preview
  and build immutable packages, inspect results, and deploy or generate HPC helpers."). `AllBuildTemplates`
  contains this descriptor; `All` concatenates it. The descriptor is `Shape = MasterDetail` but the document
  factory special-cases `build.workspace` to `BuildWorkspaceDocumentViewModel` (like 26B's job-template document)
  rendered by the custom `BuildWorkspaceDocumentView`.
- Explorer: one new root **Build** (key `build`, icon `build`, help "Create build recipes, build packages,
  deploy, and review build history.") with one child **Build** (key from the generic provider `model.buildTemplate`,
  icon `build`, activation path `buildTemplate/{projectId}`). New command `model.open.buildTemplate`? The generic
  `ModelEditorCommandRegistrar` emits `model.open.{descriptor.Domain}` = `model.open.buildTemplate`, title "Build",
  category "Model", palette label `Edit: Build`, description from the descriptor; menu `Model`. No command id or
  menu collision with existing descriptors.
- New icon key `build` mapping to Phosphor `hammer` (regular weight) with vendored geometry, provenance checksum,
  `NOTICE.md` entry, and updated `IconAssetTests` geometry/consumer counts (26B adds `jobTemplates`/clipboard-text;
  26C adds one glyph and one explorer root + one child, so counts update on top of 26B's merged counts). Tabs,
  explorer node, and command use the same key; no icon-only meaning.
- Navigation: `BuildTemplateNavigationTargetProvider` claims exactly `buildTemplate` and resolves the Build
  workspace factory. `BuildTemplateProjectRouteHandler` (new `IProjectNavigationRouteHandler`) handles
  `project/{projectId}/buildTemplates` (`BuildSelectionResolver` unknown-reference/preflight diagnostics) and is
  composed into 26B's `ProjectNavigationTargetProvider` route list, so the `project` domain still has one provider.
  Navigation grammar:
  - `buildTemplate/{id}` (`Activate`/`SelectObject`): open/activate Build workspace; select the template row
    (unknown id returns `false`; no navigation focus in read-only, selection happens); `buildTemplate/Guid.Empty`
    (null-element/project-level diagnostic) activates the document with no template selected and focuses the
    template list/status, returning `true` for activation.
  - `buildTemplate/{id}/name`, `/jobTemplateId`, `/parameterizationId`, `/outputName`: select template, switch to
    the **Build template** section, focus the matching field (no focus request for disabled fields in read-only).
  - `buildTemplate/{id}/build`, `/preflight`, `/outputPath`, `/tasks`: select template and switch to the **Build**
    section/focus target; `buildTemplate/{id}/deploy` or `/history`: **Deploy and history** section.
  - unknown properties focus the Build template general section; malformed properties never throw; stale IDs
    return `false` so the shell reports the missing target.
  - `project/{projectId}/buildTemplates`: open/activate Build workspace, select the **Build template** section,
    focus the template list/status; preserve a valid existing selection or none.
- Usage edges become navigable: `ModelUsageIndex` build-template entries set `IsNavigable = true` and
  `Property = null` (path `buildTemplate/{id}`), for both job-template and parameterization dependents. `OpenUsage`
  in the job-template/parameterization detail opens the Build workspace selecting that template. The 26B/A
  "deferred to 26C" explanations change to point at the Build workspace; delete blocking remains in the owning
  editors until the user edits/unlinks or removes the build template.
- Commands and shortcuts (`BuildCommandRegistrar`, registered by AppHost like other registrars; safe with existing
  catalog):
  - **`build.run`** — title "Build Package", palette label "Build: Build Package", description "Build the active
    project's effective build recipe into an immutable .msl package.", **F5**; enabled when an active project
    exists and no build is running for that project. It opens/activates the Build workspace on the Build section
    and starts a build with the current build options (defaults if the workspace was never opened: effective
    template/default selection, output default, overwrite false, compact false, jobs `all`, parallelism default).
    If selection is unresolved the build reports the selection message in the Build panel; it does not silently
    pick another template.
  - **`build.cancel`** — title "Cancel Build", palette label "Build: Cancel Build", **Shift+F5**; enabled while the
    active project has an active build; cancels it (no-op otherwise).
  - **`build.pickTemplate`** — title "Pick Build Template…", palette label "Build: Pick Build Template",
    **Ctrl+Shift+B**; opens a choice dialog (`IDialogService.ChooseAsync`) listing the project's build templates
    (displaying name + job template/parameterization names; choice IDs are template IDs) plus a "Project defaults
    (no build template)" choice when no build templates exist or the resolver resolves defaults; on selection it
    opens/activates the Build workspace selecting that template (or the project-defaults state) and the Build
    section. With no templates, it opens the Build workspace on the template list with the Add action focused and
    an explanatory message (no dialog with zero options).
  - **Reload gesture:** the existing `project.reload` command keeps its command/menu but moves from **F5** to
    **Ctrl+R** so F5 belongs to Build per spec 26. All gesture documentation (`docs/getting-started/first-project.md`,
    `quickstart.md`, `dev/docs/development/platform-checklist.md`) and tests update; a catalog test asserts unique
    gestures across commands.
  - `build.run`/`build.cancel`/`build.pickTemplate` refresh `CanExecute` from workspace active project and the
    per-project coordinator state (new/open/closed documents, build start/completion, active project switch).

### Workspace layout and interactions

- The document uses the shared model-editor card language: uniform 4 px outer inset, 4 px card gap, toolbar card
  (validation summary, Show usages? disabled/hidden for build templates since no object depends on a build template
  — instead show `Compile model`/`Cancel` status and `Open Problems`), conditional usage/read-only/pending-remove/
  recovery/id-error banners, then the body:
  - **left card:** virtualized build-template list using `ModelTableSurface` (default 0.42 share, 280 px
    minimum) with columns **Name**, **Default**, **Job template**, **Parameterization**, **Output name**,
    **Signature** (Current/Stale/Incompatible/Unknown; text/glyph + tone, never colour-only), and **Status**
    (row severity). Missing references show `(missing)`/raw ID with an error tone/word. Rows sort by Name/Default
    using the shared typed sorting; search/filter reuse the shared table policy. Under the list, the shared action
    row **Add, Remove, Duplicate** (single-select; no Move; Remove uses the shared pending-removal card and is
    never usage-blocked). A toolbar **New template** action mirrors Add for reachability when no row is selected.
    Empty project shows the descriptor empty message and Add/New template; no selection shows totals and diagnostic
    summary in the detail. Read-only shows the banner and disables Add/Remove/Duplicate/Apply/Revert/recovery commit
    while keeping selection, search, inspector, signature compile, preflight, build, deploy, and **Set as default**.
  - **right card:** a single scrollable card hosting the section selector at the top:
    a named horizontal-wrap `ListBox` (`Build sections`, one tab stop, arrow/Enter selection) with sections
    **Build template**, **Build**, **Deploy and history**. The selected section view model resolves through
    `ViewLocator` to `BuildTemplateDetailView`/`BuildPanelView`/`BuildDeployHistoryView`; section targets are
    focusable non-tab-stop containers for navigation focus. The section selector stays in the right card; switching
    sections preserves staged template form values, preflight, active build progress, result, selected history
    row, and options. The geometry stays within the 4 px rhythm and 280 px table minimum; at narrow widths the
    right card scrolls with `scroll-gutter-right`, forms wrap, tables keep their gutter, and actions wrap.
- **Build template section:**
  - New-template form (uncommitted like 25C/26B): Name (prefilled unique), Job template picker (existing job
    templates, direct drop-down when small/searchable when many, each with collection/config summary), Parameterization
    picker (existing parameterization templates; empty state "No parameterization templates — create one in
    Parameterizations" with link), Output name (prefilled unique safe project-stem-based stem); Apply creates one
    complete `BuildTemplate` via `AddBuildTemplate`/one undo and selects it; Revert/Cancel discards. Apply is disabled
    when the project lacks a job template or parameterization, is read-only, has structural errors that the
    candidate cannot clear, or is in recovery mode; explanations are inline.
  - Selected-template form: Name (single-line staged), ID read-only, Job template picker (raw missing ID shown with
    inline `PROJ010`/`PROJ011` and an explicit link to the Job templates editor selecting that template),
    Parameterization picker (raw missing ID shown with inline `PROJ010`/`PROJ011` and a link to the
    Parameterizations workspace), Output name (single-line staged; validation matches Core; shows resolved default
    output path), **Default** status ("Default for this project on this computer" or "Not default") + **Set as
    default** action (no undo; disabled when already default; allowed read-only), **Signature** card with status,
    template stored signature, compiled current signature, explanation, **Compile model**/**Cancel** (model-only
    via `JobTemplateWorkspaceService`), model-changed banner, compile diagnostics; links/usage summary naming the
    referenced job/parameterization objects. Apply/Revert are the only form commit controls (one `UpdateBuildTemplate`/
    one undo, Revert restores; plain Enter in single-line field follows the existing editor mapping, no multiline
    field exists here). If no template selected and none exists, the empty-state card names Add; if templates exist
    but none selected, the card explains selecting one or using project defaults in Build.
  - Recovery banner/overlay per §2 (Apply recovery, Discard recovery, Stage removal of all invalid unreferenced
    build templates); no Add/Duplicate in recovery (cannot clear existing errors); identity blockers show a blocked
    banner naming Problems.
- **Build section:**
  - **Selection & preflight card:** effective selection lines (build template or "Project defaults (no build
    template)", job template, parameterization or "Implicit default", resolved output path); signature/model
    signature; job count (expanded/selected; partial range text); advisory package-size estimate labelled exactly
    as in §3; warnings list (text with codes/paths; clicking a path navigates); selection/error message; stale
    banner and **Refresh preflight**; preflight progress/cancel; preflight diagnostics list (code/severity/message/
    path, navigable). If a build is active, preflight actions are disabled and the current build progress is shown.
  - **Options form:** output path text + **Browse…** (picker `.msl`), **Overwrite existing package** checkbox,
    **Compact Zstd** checkbox, **Partial job range** text (HelpText documents `all` or `1,3-5`; invalid syntax inline),
    **Parallelism** field (HelpText `1–256`; invalid inline), effective default output path hint. Target-check
    warning/error is shown inline (e.g. existing file without Overwrite / missing parent / directory target) and
    blocks Build with the plain message (no diagnostic invented).
  - **Build controls:** **Build** (primary; F5), **Cancel** (visible/enabled only while building; Shift+F5);
    status text; stage list of the six stages with text status and elapsed; progress bar (determinate when selected
    job count known, indeterminate otherwise), `completed/total`, current job label, ETA text; log pane (bounded,
    scroll-gutter-right, read-only rows with timestamp/level/text; **Export log…**). Model-changed-during-build
    warning banner when `IProjectModelHasher.ComputeModel(session.Project)` differs from the captured build model
    hash; the result remains the captured snapshot.
  - **Result card:** success summary/actions, failure stage/message/diagnostics/no-partial note, verification-failed
    state, or cancelled state as in §3; Inspect/Verify result sub-panels; **Copy summary** and **Open folder**.
    The card includes "Results live in the .msr store, not this package." The summary path uses the explicit
    truncated/full-value tooltip only; no generic tooltips anywhere.
  - **Job table:** paged shared table surface (Job ID, Collection, Configuration, Kind, Temperature, Lattice,
    Doping), `Previous`/`Next` named buttons, page/total text, loading/error text; only shown for a published
    package; rescoped when the result/history package changes.
- **Deploy and history section** (a workspace section, not a modal dialog, so the source package, options, result,
  history, and open/inspect/verify controls stay visible together; overwrite confirmations and Clear history use
  the shared in-shell `ConfirmDialogRequest`):
  - **Local deploy card:** source package (current published result or selected history package; read-only path);
    destination folder (text + **Browse…** folder picker); deployed file name (default source file name; validated
    non-empty stem); **Overwrite existing package** checkbox; **Write HPC helper scripts** (with scheduler choice
    SLURM/PBS); **Create jobs output folder (`jobs/`)** checkbox; **Deploy** / **Cancel**; busy/status; result
    (deployed path, scripts/job-list paths, jobs dir; Open folder / Copy deploy summary); inline errors for
    same-source collision, missing destination, existing file without overwrite, I/O/cancellation. Source package
    is never written or renamed; after deploy the source bytes/hash are unchanged. A short note states ADR 0019's
    sharded output (no per-job folders).
  - **HPC helper card:** **Generate helpers next to package** with scheduler choice (SLURM/PBS), **Overwrite
    existing helper files** checkbox (or confirmation when files exist), **Generate** / **Cancel**, busy/status,
    result paths; job list always written next to the package; source package never modified; the helper card
    works for the current build result or the selected history package.
  - **Build history list:** newest-first virtualized list/table (Time UTC, Outcome, Package path, Job count,
    Build template, Verification) for the project (max 20); selecting a row populates the inspect/verify/job-table
    source and enables its actions when the path exists; entries with missing files show a "Missing package"
    status (from `IProjectFileProbe.GetTargetState`) and disable Open/Inspect/Verify, not Copy; **Clear history**
    removes this project's entries after confirmation (app-local; no project edit). History updates live when a
    build completes and is loaded on document open.

### Notifications, lint-free cross-cutting behavior

- Completion notifications use the existing transient `INotificationService.Show(new NotificationRequest(message,
  severity))` (Information on success, Warning on cancelled, Error on failure/verification failure), identifying
  the project and package file name, marshalled to the UI thread; they are passive, never take focus, and are
  disabled while a modal layer is open as the shell already enforces. No notification-center/action API is added
  (spec 28 owns the notification center and per-notification actions); actions remain in the Build result card.
- Problems integration adds a `build` source (§5); the Problems channel keeps its existing two-tab shell
  (Validation label, internal `problems` id); no shell tab change.
- Read-only project: build-template edits/recovery commit disabled; build/preflight/compile-model/deploy/HPC/
  inspect/verify/copy/history/default-marker remain allowed (they do not edit the project). Closing the Build
  document cancels an active build (no partial package) and clears its build-diagnostics contribution; reopening
  loads history and starts fresh. Reload/recovery `Replaced` cancels active build, clears preflight/compiled
  signature/log/result, clears build diagnostics, preserves history/default (app-local), and refreshes selection.
  A dirty/foreign edit while a build runs never cancels the build; model-change warning appears if the model hash
  changed. `Saved` never invalidates preflight or compiled signature.
- Accessibility/visual contract: the build template list is one tab stop with row containers not tab stops,
  `Enter`/double-click selects and focuses the first template field, action row and section selector follow the
  existing Tab/arrow/Enter paths, `Home`/`End` supported; every interactive control has a visible label or
  `AutomationProperties.Name`, `AutomationProperties.HelpText` metadata (never generic tooltips), state text/glyph
  alongside colour, stage/progress/log rows announce text; job table pager buttons have names/help and disabled
  states; pickers/dialogs declare initial focus via `DialogFocus` (the template picker uses the choice dialog's
  choice-list focus; confirmation dialogs initial focus Cancel); no multiline editor is added in 26C (log is
  read-only); no new splitter beyond the shared 4 px editor splitter; section list uses the existing wrap-list
  pattern; scroll surfaces use `scroll-gutter-right`/`scroll-gutter-both`; card/typography/tokens only (no literal
  colours/sizes); icons map through the `build` key. Screenshot baselines: `build-workspace-light`,
  `build-workspace-dark`, `build-workspace-highcontrast`, `build-workspace-narrow-light`, plus build result/job
  table and recovery captures.

## 5. Validation, diagnostics, Problems, and stale signatures

- **No new diagnostic code.** Build templates reuse `PROJ020`/`PROJ010`/`PROJ011`/`PROJ003`/`PROJ002`; build and
  preflight reuse existing `PRM*`, `JOB*`, `PKG*`, `SIM*`, `STR*`, `TRN*`, `ENM*`, `CMP*`, `LAT*`, `PAR*` codes
  from the shared validation/compiler/build stages. The UI never renumbers or rewrites a code; unknown codes render
  unlinked (existing Problems behavior). A test asserts every diagnostic surfaced by the build workspace comes from
  the composed `DiagnosticCatalog` (no unregistered code).
- **Ownership/inline mapping:**
  - Build-template structural diagnostics (`PROJ010`/`PROJ011`/`PROJ020` under `buildTemplate`) come from the
    shared `ValidationCoordinator`; the workspace shows node/row severity, inline field messages on the matching
    field, and they already appear in Problems' `validation` source. `PROJ003`/`PROJ002` identity blockers show
    the blocked/recovery banner and remain in Problems.
  - Preflight/build diagnostics are shown in the Build panel lists (code/severity/message/path/hint; activation
    navigates via the path) and are published to the per-project `BuildDiagnosticsService` as the `build` Problems
    source (latest preflight until a build finishes, then latest build + verification diagnostics; cleared on
    workspace close/replacement). Problems adds `build` to `SourceOptions` and renders `SourceText = "Build"`;
    rows navigate through the same `ModelPath` providers (`buildTemplate` → Build workspace, `jobTemplate`/
    `jobCollection`/`jobConfig` → 26B job-template editor, `parameterization` → 26A workspace,
    `project/{id}/buildTemplates` → Build workspace list, existing model/project routes unchanged). Build
    diagnostics without a path are non-navigable.
  - Stale signatures: the template Signature status is derived as in §2; a model edit invalidates the compiled
    signature and shows the model-changed banner; preflight becomes stale rather than silently reusing results.
    A build started with a stale signature fails in the Parameterize stage with the existing `PRM` diagnostics
    (`PRM001` etc.) and no package; the Build panel shows them and Problems (build source) can show them.
- **Problems aggregation contract:** Validation source = model/template structural and domain diagnostics;
  Build source = latest preflight/build/verify diagnostics; Edit source = transient rejected-edit diagnostics
  (unchanged). Switching projects replaces the active rows; closing the Build document/build lifecycle clears its
  build rows; no rows leak across projects. No new Problems channel/tab is created.
- **Verify/inspect failures:** Inspect read failure (`InvalidDataException`/I/O) shows an inline plain error in the
  result card and does not modify the package; Verify returns `IsValid=false` with ordered checks/`PKG`
  diagnostics, shown in the card, build outcome verification-failed, package kept; verification I/O/exception is
  shown as a plain verification error with the package path kept (published). No package is deleted after
  publication; no partial package exists before publication.

## 6. Tests, named files/classes, and focused commands

All new tests use real temporary projects/session/store/validation/compiler/parameterization/expander/generator/
writer/verifier and temp directories; doubles are limited to fixed clocks, UI/OS boundaries (dialog/storage/
clipboard/dispatcher/launcher), and a configurable `IBuildWorkspaceSource`/pipeline fake for controlled event,
progress, failure-kind, and cancellation discrimination. Tiers follow `[Trait("Tier", ...)]` (`PR-fast` headless/
unit, `PR-medium` visual baselines); no nightly/performance gate is added except existing regression tests.
Focused commands are used during implementation; `./tools/verify.sh all --require` runs exactly once at the final
implementation freeze (not in this design phase, which runs only `./tools/verify.sh docs --require`).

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
  - update existing `BuildPipelineFailureTests`/`BuildSelectionResolverTests` only if needed (no CLI change).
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
- `Build/Deploy/HpcScriptGeneratorTests.cs` (`HpcScriptGeneratorTests`):
  - `SlurmScriptAndJobListUseValidatedZeroBasedListMappingAndNoSeed`
  - `PbsScriptValidatesConflictingOrMalformedArrayIdsAndListMapping`
  - `GeneratedScriptsQuotePathsDefaultSiblingPackageAndUseIoRoot`
  - `GeneratedJobListIsSortedSelectedIdsAndPartialGapsPreserved`
  - `GeneratedScriptsHaveSpdxHeaderNoModuleEvalOrSeedAndPreserveExitCode`
  - `GeneratedScriptsRunAgainstFakeSolverForContiguousAndPartialSelections` (runs Bash with a fake `mocassin-sim`
    on Unix CI; skipped only where Bash is unavailable, never silently passes on Linux)
  - `WriteHpcHelpersRefusesExistingFilesWithoutOverwriteAndNeverMutatesPackage`
- `Jobs/Preview/JobTemplateWorkspaceServiceTests.cs` add:
  - `AdvisoryEstimateRemainsDeterministicLongAndOutsideBuildContract` (no estimate in `BuildPreview`/`BuildResult`).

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

- `Build/BuildCommandParityTests.cs` (`BuildCommandParityTests`):
  - `CliBuildPackageMatchesInMemoryPipelinePayloadHashesAndSummaryForCeriaSample`
  - `CliBuildPartialSelectionMatchesInMemoryPipelinePackage`
  - `CliBuildPreviewMatchesInMemoryPipelinePreviewCountsAndDiagnostics` (no CLI output contract change; proves the
    same pipeline preview the GUI projects).

### App (`src/dotnet/Mocassin.App.Tests/Editors/Build`)

- `BuildTestSupport.cs` — real session/project/source/host builders, sample loaders, fake `IBuildWorkspaceSource`/
  pipeline scripts, recording dialog/storage/launcher/clipboard helpers, temp settings helpers.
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
  - `UnrelatedStructuralErrorBlocksBuildTemplateRecoveryAndNamesOwningDomain`
  - `RecoveryRejectsResidualInvalidTemplateWithDiagnosticsAndNoChange`
  - `RecoveryUndoRestoresLoadedInvalidStateAndReentersRecovery`
  - `BuildTemplateIdentityDuplicateOrNullElementShowsBlockedBannerNotAutoRepair`
- `BuildTemplateUsageNavigationTests.cs` (`BuildTemplateUsageNavigationTests`):
  - `BuildTemplateUsageIsNavigableForJobTemplateAndParameterization`
  - `UsageGoOpensBuildWorkspaceSelectingTemplate`
  - `BuildTemplateDiagnosticPathsSelectTemplateSwitchSectionAndFocusField`
  - `BuildTemplateGuidEmptyPathActivatesDocumentWithoutSelection`
  - `ProjectBuildTemplatesRouteOpensBuildWorkspaceListWithNoDuplicateProjectProvider`
  - `StaleIdsReturnFalseAndMalformedPropertyIsHarmless`
  - `JobTemplateBuildThisTemplateIsEnabledAndOpensBuildWorkspacePrefilledWithoutMutation`
- `BuildPreflightTests.cs` (`BuildPreflightTests`):
  - `PreflightShowsModelSignatureSelectionJobCountsEstimateAndWarnings`
  - `PreflightEstimateIsLabelledAdvisoryLongAndAbsentFromBuildReportContract`
  - `PreflightUsesCurrentInMemorySnapshotIncludingUnsavedEdits`
  - `PreflightAmbiguousSelectionShowsMessageWithoutInventedDiagnostic`
  - `PreflightPartialRangeReportsExpandedAndSelectedCounts`
  - `PreflightInvalidTargetAndMissingReferencesShowInlineErrors`
  - `PreflightModelChangedMarksStaleWithoutAutoRecompileAndSavedKeepsCurrent`
  - `PreflightCancellationAndNewerRequestDiscardLateResult`
  - `PreflightReadOnlyProjectIsAllowedAndDoesNotMutateProject`
- `BuildRunTests.cs` (`BuildRunTests`):
  - `BuildRunsSixUiStagesInOrderWithProgressCurrentJobAndEta`
  - `BuildProgressIsMonotonicAndLogEntriesHaveTimestampsLevelsAndDiagnostics`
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
  - `HistoryRecordsSuccessFailureCancellationAndVerificationFailureWithTimePathStatus`
  - `HistoryIsNewestFirstCappedAtTwentyAndPrunesOldest`
  - `HistoryPersistsAndReloadsThroughRealAppSettingsStoreAcrossHostRestart`
  - `HistoryIsKeyedByProjectIdAndIgnoresMissingPackageForActions`
  - `ClearHistoryRemovesOnlyCurrentProjectEntriesAfterConfirmation`
  - `HistorySaveFailureDoesNotChangeBuildOutcomeAndReportsWarning`
  - `BuildSettingsReaderValidatorAndDefaultsHandleMissingMalformedAndCaps`
- `BuildGuiParityTests.cs` (`BuildGuiParityTests`):
  - `GuiBuildPayloadHashesAndCanonicalSummaryMatchFilePipelineForCeriaSample`
  - `GuiBuildPartialRangeAndParallelismMatchFilePipeline`
  - `GuiBuildSummaryMatchesMocassinInspect`
  - `GuiBuildUsesInMemoryProjectPathAndNeverLoadsProjectFile`
- `BuildDeployTests.cs` (`BuildDeployTests`):
  - `LocalDeployCopiesToChosenDestinationAndLeavesSourceUnchanged`
  - `LocalDeployRejectsSameSourceDestinationAndExistingTargetWithoutOverwrite`
  - `LocalDeployWritesHelpersJobListAndJobsRootWhenSelected`
  - `LocalDeployFailureAndCancellationLeaveSourceAndDestinationUntouched`
  - `HpcHelperWritesSlurmOrPbsScriptAndJobListNextToPackageWithoutMutation`
  - `HpcHelperRefusesExistingFilesWithoutConfirmationAndReportsPaths`
  - `DeployAndHelperUseJobIdsFromBuildResultOrPagedPackageReader`
- `BuildProblemsNotificationShortcutTests.cs` (`BuildProblemsNotificationShortcutTests`):
  - `BuildDiagnosticsAppearInProblemsWithBuildSourceAndNavigateToOwningEditors`
  - `ProblemsBuildSourceFiltersAndReplacesOnProjectSwitchAndWorkspaceClose`
  - `BuildCompletionShowsPassiveNotificationWithProjectAndPackageName`
  - `F5ShiftF5ControlShiftBRegisteredAndReloadUsesControlRWithUniqueGestures`
  - `F5BuildsActiveProjectOrOpensBuildWithSelectionMessage`
  - `ShiftF5CancelsActiveBuildAndIsNoOpOtherwise`
  - `ControlShiftBPickerListsTemplatesOrProjectDefaultsAndSelectsChoice`
  - `BuildTemplateShortcutSelectsExistingReferencingTemplateOrDefaultMatchingOrFirst`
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
  `Visual/IconAssetTests.cs` (new `build` geometry/checksum/consumer, explorer-node count and geometry count on top
  of 26B), `Visual/EditorTypographyTests.cs`, `Views/ToolTipContractTests.cs` (new views), `Visual/ScrollGutterTests.cs`
  (new enumerated views), `Editors/ListActions/EditorListActionContractTests.cs`/`LayoutTests.cs` if the list view
  is enumerated.

### Updated existing tests

- `Editors/ModelUsageIndexTests.cs` (`BuildTemplateUsageBlocksTheParameterizationTemplateAndIsNotNavigable` ->
  navigable), `Editors/Parameterization/ParameterizationWorkspaceLifecycleTests.cs` / `RecoveryTests.cs` /
  `CompletenessPanelTests.cs` build-template boundary wording/assertions (referenced deletion blocked; explanation
  points to Build workspace, not "deferred to 26C"), `Editors/JobTemplates/JobTemplateUsageTests.cs`
  (BuildTemplate usage navigable), `Editors/JobTemplates/JobTemplateExpansionPreviewTests.cs`
  (`BuildThisTemplate` now enabled with shortcut/disabled while unavailable as designed), `Editors/JobTemplates`
  parse/navigation tests if the shortcut call-site changes, `Diagnostics/Problems*`/`Views/Problems*` source options
  and rendering, `Views/ShellLifecycleTests.cs`/command gesture tests for reload Ctrl+R, `Commands/CommandCatalogTests`
  or new gesture uniqueness test, `Settings/AppSettingsReaderTests.cs`, `SettingsContractTests.cs`,
  `AppSettingsStoreTests.cs` for the additive `build` block, `Boundaries/PublicSurfaceTests.cs` unchanged (no new
  public App types; `AppBoundaryTests` hashing token remains green), `Views/ExplorerPresentationTests.cs`/
  `ViewLocatorTests.cs` for the new node/views, visual baselines/icons/tooltip/typography/scroll enumerations.

### Guard-removal evidence

Tests that fail if the named guard is removed: `UpdateBuildTemplateInvalidOutputName...` and
`BuildTemplateOutputNameRejects...` (Core output-name validation); `RecoverBuildTemplatesRejectsResidual...` and
`UnrelatedStructuralErrorBlocks...` (final-candidate validation not bypassed); `InMemoryBuild...Cancellation...` and
`...FailureLeavesNoTempFile...` (writer cleanup/atomicity); `InMemoryBuild...` parity tests (one shared pipeline);
`GuiBuildPayloadHashesAndCanonicalSummaryMatchFilePipeline...`/`CliBuildPackageMatches...` (GUI/CLI drift);
`BuildTargetValidator...` and `BuildTargetExistsWithoutOverwrite...` (overwrite guard); `PackageDeploymentService...`
source-immutability/collision/no-partial tests (deploy boundary); `HpcScriptGenerator...`/`GeneratedScriptsRun...`
(raw-id validation, list ordering, no seed/module/eval); `PackageJobReader...` bounds/read-only/ordering tests;
`PreflightModelChanged...`/`BuildModelChangedDuringBuild...` (staleness); `BuildTemplateEditor...ReadOnly...`/
`...Undo...` (commit gates); `SetDefaultPersists...`/`DeletingDefault...` (default marker ownership);
`HistoryIsNewestFirstCapped...`/`HistoryPersists...` (history cap/persistence); `BuildProblems...`/
`ProblemsBuildSource...` (Problems aggregation/clearing); `F5...`/`ShiftF5...`/`ControlShiftB...` (gesture wiring);
`BuildTemplateShortcut...`/`JobTemplateBuildThisTemplate...` (shortcut seam); `TemplateTableIsOneTabStop...`/
`EveryInteractiveControl...`/`NoGenericTooltips`/`JobTablePager...` (accessibility/interaction/virtualization).

### Focused commands (implementation loop; not run in this design phase)

```sh
dotnet test src/dotnet/Mocassin.Core.Tests/Mocassin.Core.Tests.csproj -c Release --filter "FullyQualifiedName~ProjectEditorBuildTemplateTests|FullyQualifiedName~ProjectValidatorBuildTemplateTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~BuildProjectPipelineTests|FullyQualifiedName~BuildTargetValidatorTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~PackageDeploymentServiceTests|FullyQualifiedName~HpcScriptGeneratorTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~JobTemplateWorkspaceServiceTests"
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter "FullyQualifiedName~PackageJobReaderTests|FullyQualifiedName~BuildPayloadParityTests"
dotnet test src/dotnet/Mocassin.Cli.Tests/Mocassin.Cli.Tests.csproj -c Release --filter "FullyQualifiedName~BuildCommandParityTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildTemplateEditorTests|FullyQualifiedName~BuildTemplateUsageNavigationTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildPreflightTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildRunTests|FullyQualifiedName~BuildGuiParityTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildHistoryTests|FullyQualifiedName~BuildDeployTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildProblemsNotificationShortcutTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildAccessibilityTests|FullyQualifiedName~BuildLayoutTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildAcceptanceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~BuildScreenshotTests|FullyQualifiedName~IconAssetTests|FullyQualifiedName~ToolTipContractTests|FullyQualifiedName~ScrollGutterTests|FullyQualifiedName~EditorTypographyTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ModelUsageIndexTests|FullyQualifiedName~JobTemplateUsageTests|FullyQualifiedName~JobTemplateExpansionPreviewTests|FullyQualifiedName~ParameterizationWorkspaceLifecycleTests|FullyQualifiedName~Problems"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~AppSettingsReaderTests|FullyQualifiedName~SettingsContractTests|FullyQualifiedName~AppSettingsStoreTests"
./tools/verify.sh docs --require
```

### Public API baselines and documentation updates

- API baselines in the implementation change: `Mocassin.Core/PublicAPI.Unshipped.txt` (`ProjectEditor.
  AddBuildTemplate`/`UpdateBuildTemplate`/`RemoveBuildTemplate`/`RemoveBuildTemplates`/`RecoverBuildTemplates`);
  `Mocassin.Packages/PublicAPI.Unshipped.txt` (`IBuildPipeline.BuildProjectAsync`/`BuildProjectToCompletionAsync` and
  `BuildPipeline` overrides; `BuildTargetValidator`/`BuildTargetCheckResult`; `PackageDeploymentService`/
  `PackageDeployRequest`/`PackageDeployResult`; `HpcScriptGenerator`/`HpcScriptKind`/`HpcScriptRequest`/
  `HpcScriptResult`); `Mocassin.Results/PublicAPI.Unshipped.txt` (`IMslPackageJobReader`/`MslPackageJobReader`/
  `PackageJobInfo`/`PackageJobPage`). Update the API baseline DLLs with the repository's baseline update tool and
  keep ApiCompat green. App.ViewModels/App.Views add only internal types (PublicSurfaceTests unchanged).
- Documentation updated in the implementation change: `AGENTS.md` (current state: 26C implemented, remote deploy/
  27/28/31 deferred); `dev/docs/specifications/spec-26-...md` (26C implementation status, app-local
  default/history, deferred remote deploy, estimate/CLI boundary); `dev/docs/specifications/parity-matrix.md`
  (Build/deploy UI row and notes, Build template selection UI, Build history optional app-local note, Remote
  deploy deferred); `dev/docs/development/ui-architecture.md` (Build workspace document/sections, services,
  coordinator, deploy/HPC, Problems source, commands/shortcuts, 26C completion); `ui-interaction-contract.md`
  (Build workspace section selector/table/pager/focus/keys, F5/Shift+F5/Ctrl+Shift+B, reload Ctrl+R, picker dialog
  initial focus, recovery/read-only); `ui-visual-contract.md` (`build` glyph row, resource/consumer counts, Build
  workspace layout/baselines); `docs/user-guide/building.md` (GUI build flow, build templates/default, preflight/
  estimate label, stages/progress/cancel/log/result/inspect/verify/job table/history/deploy/HPC, ADR 0019
  reconciliation, no remote); `docs/user-guide/settings.md` (build settings block, non-portable history/default);
  `docs/user-guide/job-templates.md` and `docs/user-guide/parameterization.md` and `docs/user-guide/energy.md`
  (Build this template enabled, build-template usage navigable, unlinking in Build workspace, boundary text
  removed); `docs/getting-started/first-project.md`, `quickstart.md`, `dev/docs/development/platform-checklist.md`
  (F5 build, Ctrl+R reload); `docs/reference/project-format.md` (build-template output-name stem validation note;
  shape unchanged); `docs/reference/diagnostics.md` (no new code; note existing `PROJ020` behavior if needed);
  `docs/reference/cli.md` unchanged (no CLI contract change); `NOTICE.md`/`IconsProvenance.md` for the vendored
  glyph. No change to `data-contracts.md` shape, `contracts/**`, `docs/reference/msl-format.md`, or any ADR. The
  design note is deleted before the merge.

## 7. Non-goals, risks, decisions, and open questions

### Explicit deferred list

- **Remote SSH/SFTP deploy** and **spec 19 remote deployment**/submit helpers: not implemented; `parity-matrix.md`
  keeps "Remote deploy" `N`/deferred; `open-decisions.md` remains post-1.0. Only local deploy and local generated
  SLURM/PBS helpers + job list are in 26C.
- **26B job-template editing scope**: only the shortcut integration seam (§1) and boundary-text/usage-navigation
  updates; no job-template model/editor redesign.
- **Spec 27 (3D viewer), spec 28 (run monitoring, notification center/actions, result collection/`.msr` UI,
  analysis dashboard, MMCFE UI, lattice recycle), spec 31 (packaging/release), spec 19 solver/HPC wrapper changes
  (tools/hpc scripts unchanged), spec 20/22**.
- No new solver/compiler/CLI production change; no CLI report/event/exit-code/contract change; no new diagnostic
  code; no project/package/state schema shape change; no package append/rebuild; no result collection; no new
  dependency; no remote credentials/secrets; no per-job `Job%05d` folder creation/copying (ADR 0019 sharded output);
  no automatic repair/auto-delete of duplicated/null build-template identities; no project undo for app-local
  default/history.

### Risks and mitigations

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Long builds block the UI or lose progress | Builder | Pipeline on background task with bounded event channel, UI dispatcher marshalling, throttled progress, ETA display-only, cancellation at stages/jobs, background coordinator independent of section; tests for progress/cancel/no-freeze |
| Cancellation/atomicity leaves partial packages or corrupts existing | Builder | Reuse writer temp/fsync/atomic-rename and no-overwrite guard; GUI never writes package directly; pre-publication cancel/failure tests assert no temp/partial and byte-identical existing; verify-failure keeps published package explicitly |
| GUI and CLI drift (selection/counts/writer/preview/summary) | Builder | GUI calls the same `IBuildPipeline` in-memory entry, `BuildSelectionResolver`, `BuildPathResolver`, `BuildPreviewBuilder`, `JobTemplateWorkspaceService`, `IPackageVerifier`/`IMslPackageInspector`; parity tests compare payload hashes, canonical summary, preview, and inspect fields; no UI count/hash formula; `IBuildWorkspaceSource` only projects DTOs |
| Build history/default marker in project schema would change format/cross-machine contract | Builder | Store app-locally in additive `mocassin.settings` block (bounded, serialized writes, tolerant reader); document non-portability and parity-matrix note; no project/schema/ADR change; tests for caps/reload/malformed/flat failure |
| Deploy overwrites/mutates source or leaves partial destination | Builder | `PackageDeploymentService` reads source only, rejects same source/destination, stages temp+atomic rename, explicit overwrite flag, precomputes helpers, cleans temp on failure/cancel; tests hash source before/after and failure injection |
| HPC helper scripts drift/injection/seed or wrong shard contract | Builder | Self-contained generator follows spec-19 wrapper validation/quoting/`--io-root`/no `module`/`eval`/`--seed`; content + fake-solver execution tests; job list sorted from package jobs; tools/hpc unchanged; documented |
| Estimate misused as a contract or misleading | Builder | GUI-only 26B advisory `long`, exact label, no CLI/`build-v1`/preflight contract change/persistence/hash; measured size after build; tests pin label and absence from report contract |
| Large project (99,999 jobs) or wide tables freeze UI | Builder | No per-job materialization in preflight; paged job reader (200/page) with bounds; virtualized template table and shared table surface; bounded log; cancellation; tests at the cap boundary and pager |
| Problems/build diagnostics leak or stale across projects/reopen | Builder | Per-project `BuildDiagnosticsService`, cleared on workspace close/replace/project switch and cleared result on model change; Problems active-project subscription tests; no new channel/tab |
| Stale model/package applied silently | Builder | Captured snapshot + model hash; preflight stale banner after edits; model-changed-during-build warning; reload/replace cancels; `Saved` no invalidation; stale/forbidden errors from pipeline; tests pin |
| Loaded-invalid build templates dead-end or bypass validation | Builder | Explicit recovery overlay with atomic `RecoverBuildTemplates` final candidate and batch removal, one undo, residual/unrelated rejection; identity blockers not auto-repaired; read-only refusal; tests mirror 26B |
| 26B not merged or its actual seam differs | Lead/Builder | Implementation starts only after 26B lands on `main`; if the shortcut/navigation/preview API differs, re-freeze this design; no work on `change/26b-job-templates`; sequencing documented in §1 |
| Key-gesture conflict (F5 reload vs F5 build) | Builder | F5 assigned to `build.run`, `project.reload` moved to `Ctrl+R`, all docs/tests updated, unique-gesture catalog test; reviewer/owner confirms in design review |
| Deploy "job folders" semantics under ADR 0019 | Builder | Reinterpreted as helper scripts/job list + optional empty `jobs/` root; no per-job folders; documented in design/user guide/parity notes; tests pin |
| New public API/App layering drift | Builder | Minimal additive Core/Packages/Results APIs with baselines/ApiCompat; App view models internal, no `System.IO`/hashing tokens; source-token/boundary tests; no new dependency/ADR |

### Decisions and dependencies

- **No new dependency** (NuGet, npm, Python, Rust, or icon package). `Mocassin.Results` is already referenced by
  `Mocassin.App.ViewModels`; `Mocassin.Packages` remains free of a `Results` reference; `Mocassin.Cli` unchanged.
- **No new ADR.** Decisions are additive APIs (ADR 0013), existing immutable package/atomic publication (ADR 0011),
  existing validation/DI/layout rules (ADR 0003/0009/0015/0019/0020), and an app-local settings block under ADR 0003's
  rule; no format/schema/contract change. Build history/default storage and the deploy/ADR-0019 reconciliation are
  recorded in the design note, docs, and parity matrix; if the reviewer/owner wants them as durable architecture
  decisions, a future ADR can supersede without changing this change's code shape.
- **Flags/fields:** default template ID and history are app-local; CLI `--template` behavior remains unchanged;
  `BuildResult`/`BuildPreview` shapes remain unchanged except 26B's already-frozen `FirstJobId`/`LastJobId`/
  `SeedFingerprint`; the estimate is UI-advisory only; no new diagnostic codes.

### Open questions for the design reviewer

1. Confirm app-local storage of the build-template default marker and build history in the additive
   `mocassin.settings` `build` block (not project/schema; not portable across machines) instead of adding a
   project/schema field or a new sidecar store.
2. Confirm using the 26B advisory `EstimatePackageBytes` value in the GUI preflight as a clearly-labelled,
   UI-only advisory (no `build-v1`/CLI/contract change, not persisted/hashed) under 26B's "no promotion without a
   contract decision" ruling.
3. Confirm F5 = build, Shift+F5 = cancel, Ctrl+Shift+B = build-template picker, and moving `project.reload` from
   F5 to Ctrl+R (resolving the spec-26 vs existing F5 reload conflict).
4. Confirm the ADR 0019 reconciliation of "copy job folders/scripts" as optional helper scripts/job list and an
   optional empty `jobs/` output root (no per-job `Job%05d` folders, no shard copying).
5. Confirm the Problems `build` source lifecycle (latest preflight until a build finishes, then latest build +
   verification diagnostics; cleared on Build workspace close/reload/project switch) and that no notification-center
   action API is added in 26C.
6. Confirm the sequencing/integration allowance in §1 if the merged 26B still leaves `BuildTemplateAsync` as a
   no-op stub (the minimal call-site wiring and placeholder-text update would be touched in 26C; otherwise 26C
   changes no 26B production code).
7. Confirm post-publication verification failure is presented as "verification failed" with the published package
   kept (matching CLI) while pre-publication failures/cancellations guarantee no partial package.
