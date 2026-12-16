# 25C — Simulation editor

**Slug:** `25c-simulations`. **Base:** `main` `421d345064376735ed55cff2c3a0693f8ed4c15c`. **Extras:** `design-review`. This
note is frozen before implementation, reviewed working-only, and deleted before the merge. It is not a review record.

This design completes spec 25: the **Simulations** master-detail editor, transition assignment, and the simulation
preview with job-count/runtime/memory estimates and the create-job-template shortcut. It builds on the shared 24A
editor framework, the 24B transition model and preview services, the 25A energy previews, the 25B lattice preview
host and model-hash staleness pattern, and the existing Step 06/10 model, validation, and preview contracts. It does
not introduce a second compiler, a second lattice generator, a job-template editor, a new dependency, or a new grid.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md),
[`README.md`](../process/README.md), [`workflow.md`](../process/workflow.md),
[`reviews.md`](../process/reviews.md), [`gates.md`](../process/gates.md), [`tdd.md`](../process/tdd.md),
[`discovery.md`](../process/discovery.md), [`codebase-design.md`](../process/codebase-design.md),
[`spec 25`](../specifications/spec-25-model-editors-energy-lattice-simulations.md),
[`spec 06`](../specifications/spec-06-lattice-and-simulation-models.md),
[`spec 10`](../specifications/spec-10-job-templates-and-supercells.md),
[`spec 08`](../specifications/spec-08-model-compilation-pipeline.md),
[`spec 09`](../specifications/spec-09-parameterization-templates.md),
[`spec 07`](../specifications/spec-07-validation-and-diagnostics.md),
[`spec 24A`](../specifications/spec-24a-model-editors-particles-and-structure.md),
[`spec 24B`](../specifications/spec-24b-model-editors-transitions.md),
[`spec 26`](../specifications/spec-26-parameterization-job-templates-and-build-ui.md),
[`data-contracts.md`](../specifications/data-contracts.md),
[`ui-architecture.md`](../development/ui-architecture.md),
[`ui-interaction-contract.md`](../development/ui-interaction-contract.md), and
[`ui-visual-contract.md`](../development/ui-visual-contract.md).

## 1. Change boundary

### Decision: one reviewable change, two ordered implementation slices

25C is **one reviewable change** on `change/25c-simulations`, implemented as two ordered commits/slices that share
one completion review:

- **25C1 — simulation document and settings:** the `model.simulations` master-detail document, list/add-new
  form/duplicate/delete, common/KMC/MMC settings, expression/unit fields, defaults, execution flags, instruction,
  validation, kind immutability, usage/inspector/navigation/explorer/document registration, undo/redo, read-only.
- **25C2 — transition assignment and preview:** the kind-filtered transition assignment selector (including
  select-all/none, conditional search, usage, expected rules, loaded-invalid repair, and missing-mobile presentation),
  the simulation preview (shared compile, `JobCountPreview`, runtime hint, memory estimate, staleness/cancellation),
  the create-job-template shortcut, cross-editor invalidation/banner, and the ceria acceptance.

It is not split into two merged changes (`25c1`/`25c2`). Splitting would either merge a half-working document
whose transition assignment is missing, then touch the same view model/view files in a second review, or add a
document with no transitions that cannot meet the slice's own acceptance ("KMC/MMC simulations can be created with
all settings and transitions"). 25A and 25B split by distinct editor documents/surfaces; 25C is one document with
two internal implementation steps. The slice order keeps every intermediate commit buildable and lets the focused
test suites of 25C1 and 25C2 be run independently, while the final freeze is one commit and one review.

### In scope

- The `model.simulations` master-detail document: shared Add/Remove/Duplicate action row, a new-simulation form
  (KMC/MMC kind chosen before creation), duplicate, delete blocked by dependent job templates, immutable kind after
  creation with delete/recreate guidance, and the list columns name, kind, temperature, MCSP, transitions, job count,
  usage, and status.
- Common settings: temperature (K), target MCSP, write-out count, time limit, minimum success rate, job count,
  optional RNG seed, authored execution flags, and instruction (advanced/extension); numeric expressions and unit
  labels; a defaults command; validation and canonicalization.
- KMC settings: pre-run MCSP, normalization energy (automatic/fixed), maximum attempt frequency, electric-field
  modulus and fractional direction with crystal-direction presets, and the normalized Cartesian field preview with
  the zero-direction/non-zero-modulus warning.
- MMC settings: break tolerance, break sample length, break sample interval, result sample MCSP, and the
  equilibrium-detection/disable-with-zero explanation.
- Transition assignment: a kind-filtered checkbox list of available transitions with mechanism, path length,
  expected rules, and simulation usage; select all/none; search only when the available count exceeds 10; validation
  presentation for no transitions, loaded mixed-kind/unknown/duplicate references, and missing mobile species.
- Simulation preview: estimated total jobs through the shared `JobCountPreview` (with template overrides), a
  deterministic runtime hint, a shared memory/position estimate, compile/staleness/cancellation, and the
  "Create job template from this simulation" shortcut through one minimal additive Core operation.
- Usage-index edges transition ← simulation and simulation ← job template; cross-editor dependency refresh and
  banner; Problems navigation for `SIM` diagnostics; read-only and accessibility behaviour.
- Ceria KMC/MMC acceptance from the transition samples, all settings and transitions, undo/redo back.

### Out of scope / deferred

- Spec 26: the full parameterization workspace, job-template editor (collections/configs/overrides/optimizers,
  template lattice/doping configuration, template list/lifecycle/rebase/import), job-template removal/repair, build
  templates, build UI, package writing, and deploy helpers. 25C creates at most one minimal single-collection,
  single-config job template for the shortcut; editing/deleting it is spec 26.
- Spec 27: 3D viewer, 3D path rendering, and "Show in 3D" actions. 25C adds no 3D action; the existing scope keeps
  3D in spec 27.
- Spec 28: run monitoring, queues, charts, and MMCFE UI.
- Spec 18C/19/20/21/22 and the solver/CLI: no solver run, package build, result evaluation, CLI option, or MMFE
  execution. The UI never executes the solver or writes a package.
- Model/compiler changes beyond one additive Core editing operation (`AddJobTemplate`): no change to `Simulation`,
  `KineticSimulation`, `MetropolisSimulation`, `JobTemplate`, `SimulationModelValidator`, `JobTemplateValidator`,
  `ProjectHasher`, project JSON/schema, diagnostics codes, or `Mocassin.Compilation`. The existing
  `ProjectEditor.SwitchSimulationKind` remains for the library but is not called by this editor.
- No new package/project dependency, no Avalonia `DataGrid`/`TreeGrid` Pro/third-party grid, no persisted
  previews/estimates, and no job-template editing, optimizer editing, build, or run navigation.

### Why this is reviewable

Every new behaviour crosses one of four seams:

1. the simulation editor view model/detail through the existing `ProjectEditCoordinator` and typed `ProjectEditor`
   operations;
2. the app-local simulation preview source over the existing shared compiler/preview/statistics services;
3. `ModelUsageIndex` and the existing navigation/explorer/command registrars;
4. the one additive Core `AddJobTemplate` operation and a small optional validation-refresh hook.

The scientific, lattice, and job-expansion logic remains in the existing Core/Packages services; the UI projects
their results.

### Planned paths

- Core: `src/dotnet/Mocassin.Core/Editing/ProjectEditor.Jobs.cs` (new, `AddJobTemplate`),
  `PublicAPI.Unshipped.txt`; `ProjectEditor.Simulations.cs` unchanged.
- `src/dotnet/Mocassin.App.ViewModels/Editors/Simulations/`:
  `SimulationEditorViewModel.cs`, `SimulationDetailViewModel.cs` (and `.Validation.cs`/`.Transitions.cs`/`.Preview.cs`
  partials to stay under the line limit), `SimulationEditorViewModelFactory.cs`,
  `SimulationTransitionOptionViewModel.cs`, `SimulationPreviewViewModel.cs`, `SimulationPreviewSource.cs`,
  `ISimulationPreviewSource.cs`, row/format helpers.
- `src/dotnet/Mocassin.App.ViewModels/Editors/ModelEditorDomains.cs` (`Simulation` constant, descriptor,
  `AllSimulations`), `Documents/DocumentKinds.cs` (`ModelSimulations`), `ModelObjectRef.cs` (`Simulation` helper),
  `Editors/Usage/ModelUsageKind.cs` (`Simulation`), `Editors/ModelUsageIndex.cs` (simulation edges),
  `Editors/ModelEditorViewModel.cs` (small protected validation hook); `Editors/ModelEditorDomains` listing order.
- `src/dotnet/Mocassin.App.Views/Editors/Simulations/SimulationDetailView.axaml(.cs)` (new) and any small named
  control/view for the field preview; no new grid control.
- `src/dotnet/Mocassin.App/Composition/AppServiceRegistration.cs` (factory, `ModelStatisticsService`,
  `ISimulationPreviewSource`, navigation/explorer/command registrars).
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/*.cs` (new), plus the updated shared tests listed in §8.
- `src/dotnet/Mocassin.App.Tests/Editors/ListActions/EditorListActionContractTests.cs`,
  `EditorListActionLayoutTests`, `Views/ToolTipContractTests.cs`, `Visual/EditorTypographyTests.cs`,
  `Visual/IconAssetTests.cs`, `Editors/ModelUsageIndexTests.cs` / navigation tests, and the new icon resource/provenance.
- Docs updated in the implementation change: `dev/docs/development/ui-architecture.md`,
  `ui-interaction-contract.md`, `ui-visual-contract.md`, `dev/docs/specifications/spec-25-...md` (status),
  `dev/docs/specifications/README.md` (boundary), `AGENTS.md` (current state), and
  `docs/user-guide/simulations.md` (GUI workflow). The design note itself is deleted before merge; no format,
  data-contract, or diagnostics page changes are expected.

## 2. Surface shape

### Document, descriptor, and registration

- New document kind `model.simulations` in `DocumentKinds`.
- New domain constant `ModelEditorDomains.Simulation = "simulation"` — the exact domain already used by
  `SimulationModelValidator` (`new ModelPath("simulation", simulation.Id.Value, property)`); `ModelObjectRef.Simulation`
  uses it.
- New descriptor `ModelEditorDomains.SimulationsEditor`: domain `simulation`, document kind `model.simulations`,
  title `Simulations`, object noun `simulation`, empty message "No simulations yet — add a KMC or MMC simulation, or
  open a sample project.", icon key `simulations`, description "Define KMC/MMC simulations, transition assignments,
  and run settings." Shape is master-detail (the default). The descriptor is the sole member of a new
  `ModelEditorDomains.AllSimulations` set; `All` includes it for `Find(domain)` lookups. A new navigation target
  provider, explorer node provider, and command registrar claim `AllSimulations`; the explorer root is `Simulations`
  (key `simulations`) with the one child, and the command is `model.open.simulation` in the Model menu. The
  `ModelEditorCommandRegistrar`/`ModelEditorNavigationTargetProvider`/`ModelEditorExplorerNodeProvider` patterns are
  reused unchanged.
- New factory `SimulationEditorViewModelFactory : IModelEditorFactory`; registered in
  `AddMocassinModelEditors` alongside a new `ModelStatisticsService` registration and the app-internal preview source.
- New icon key `simulations` and a new vendored Phosphor regular glyph (documented source path and SHA-256 in
  `IconsProvenance.md`, licence/provenance table updated, `IconAssetTests.geometryNames` updated). No inline SVG or
  colour is added.
- New detail view `SimulationDetailView` is resolved by the existing `ViewLocator` convention from
  `SimulationDetailViewModel`; no registry is added. The shared document view's master-detail surface, top cards,
  read-only/usage/pending-remove banners, and `scroll-gutter-right` detail scrolling are reused.

### Layout

The document is the shared master-detail surface: selection card (table + shared action row) on the left at 0.42
star, 4 px focusable splitter, and the detail card on the right at 0.58 star. No new splitter or form shape is
introduced. The detail is one scrollable card with the following vertical sections, in order:

```text
┌ table (name | kind | T | MCSP | transitions | jobs | usage | status) ──┐  ┌ detail ─────────────────────────┐
│ O migration 773 K   KMC   773 K   200    1    12   0   OK              │  │ General (name, kind, usage)      │
│ ...                                                                    │  │ Common settings                  │
│ [Add] [Remove] [Duplicate]  (shared action row)                       │  │ KMC settings (KMC only)          │
└────────────────────────────────────────────────────────────────────────┘  │ MMC settings (MMC only)          │
                                                                          │ Transitions (checkbox list)      │
                                                                          │ Preview (compile/job count/...)  │
                                                                          │ [Restore defaults] [Apply] [Revert]
                                                                          └──────────────────────────────────┘
```

The detail uses the existing 4 px card rhythm, `RegionPadding`/`RegionHeaderPadding`, `scroll-gutter-right`, and
`TextWrapping`/wrapping action rows. The preview is a **section inside the detail**, not a new auxiliary bottom
splitter: it applies to the selected simulation, and embedding it avoids a second resizable region and keeps the
shared layout contract. The shared top `AuxiliaryPanel` is used only for the transient Add/Duplicate/Delete refusal
message (the same string-card pattern as 25B1/25B2), so an error is visible when no row is selected. The editor keeps
the default `AuxiliaryPlacement.Top`. The new `model.simulations` tab joins the existing single-row document tab
strip and therefore inherits its hidden-scrollbar overflow arrows, selected-tab scroll-into-view, and pointer drag
reordering; no new tab-overflow control or wrapping rule is added.

### Table and list action row

`SimulationEditorViewModel.Columns`, in order (header text shortened where noted; `AccessibleHeader` keeps the full
name):

| Column | Content | Sort |
| --- | --- | --- |
| Name | `simulation.Name` | typed Text |
| Kind | `KMC` / `MMC` | typed Text |
| T (K) | `TemperatureK` formatted invariantly; accessible `Temperature (K)` | typed Number |
| MCSP | `TargetMcsp`; accessible `Target MCSP` | typed Number |
| Transitions | `TransitionIds.Length` | typed Number |
| Jobs | `JobCount`; accessible `Job count` | typed Number |
| Usage | number of job templates whose collections reference the simulation (from `ModelUsageIndex`) | typed Number |
| Status | derived row severity text (`Error`/`Warning`/empty), never colour-only | typed Text (sortable or not; Text) |

All numeric columns use `ModelSortKind.Number` over the raw value (never formatted text). Search (one shared search
box) and the severity filter run over the row projection and announce the match count through the existing
`ModelTableViewModel` behaviour. The list uses the shared content-height virtualized `ModelTableSurface`; the
horizontal **Add / Remove / Duplicate** action row sits one 4 px gap directly under the rows, rendered from the
ordered `ListActions` with the same labels/help text as the context menu. `Show usages` remains a toolbar action and
is not in `ListActions`. In a read-only session or for a blocking removal the same row remains visible with the
disabled command states the framework already computes. The selection surface is one tab stop; row containers are
not tab stops; `Enter`/double-click focuses the detail; `Home`/`End` then `Tab` reaches the first enabled action
then the detail's first actionable field. No generic tooltips are attached to rows, buttons, headers, or splitters.

### New-simulation form and immutable kind

The **Add** action does not create a record immediately, because kind must be chosen at creation and is immutable
afterwards. `AddCore` shows an uncommitted new-simulation form in the detail pane (`ShowDetail`, `IsNewDetail=true`,
table selection cleared like the site/cluster add forms):

- **Kind** is a two-option selector (KMC / MMC) visible only on the new form; the default is KMC. Changing kind
  before Apply swaps the visible KMC/MMC section and clears any staged transition selection (the form states
  "Changing kind clears the staged transition selection."); nothing is committed.
- **Name** is prefilled with a unique `Simulation N` (case-insensitive); the user may edit it before Apply.
- All settings start at the documented defaults (§4–§6); transition assignment starts empty.
- **Apply** calls `AddSimulation` as one undo entry, selects the new row, and shows the normal persisted detail.
  **Revert**/close discards the form with no project or undo change. A validation error disables Apply and shows
  inline text; the add form is not in the table until committed.
- Existing simulations show **Kind** as a read-only label with the inline guidance: "Kind is fixed after creation.
  To change it, delete this simulation and create a new one." There is no switch-kind control or command; the
  existing library `SwitchSimulationKind` is not called. (A simulation referenced by a job template cannot be
  deleted until spec 26 adds template editing/removal; the usage banner names the template.)

### Detail form sections

1. **General:** editable Name; read-only Kind label; job-template usage count; validation/conflict inline messages
   and the dependency-changed banner (§3); no kind control for existing rows.
2. **Common settings:** Temperature (K), target MCSP (MCSP), write-out count, time limit (s; empty = no limit),
   minimum success rate (MCS/s; empty or 0 disables), job count, optional RNG seed (≤ 100 chars), execution flags
   (four authored checkboxes), and instruction (advanced/extension, multiline). Label/input/unit rows follow the
   `CellParametersView`/`DopingDetailView` grid pattern; numeric fields use the existing `NumericExpression` parser.
3. **KMC settings** (only when `Kind == Kmc`): pre-run MCSP, normalization energy mode (Automatic / Fixed eV),
   maximum attempt frequency (optional Hz; empty = use the transition rules), electric-field modulus (V/m),
   direction (fractional A/B/C expressions plus a crystal-direction preset picker), and the normalized Cartesian
   field preview.
4. **MMC settings** (only when `Kind == Mmc`): break tolerance (0–1, 0 disables), break sample length (MCSP),
   break sample interval (MCSP), result sample (MCSP), and the equilibrium-detection explanation.
5. **Transitions:** section status/errors; **Select all** / **Select none** action row; conditional search field;
   the kind-filtered checkbox list; invalid-assignment rows; and the missing-mobile/no-transition notes. Details in
   §7.
6. **Preview:** template selector for templates bound to this simulation, compile/status/action row, default /
   effective / total jobs, runtime hint, memory/position estimate, preview diagnostics, and the create-job-template
   shortcut. Details in §7.
7. **Actions:** **Restore defaults** (settings only, staged then Apply), **Apply**, **Revert**.

The form is multi-field and local until **Apply** (the 24A form rule), so one Apply commits one `UpdateSimulation`.
`Revert` restores committed values; `Restore defaults` replaces the local common + kind-specific settings with the
documented defaults, marks the form changed, and does not commit until Apply. The instruction field is multiline
with `AcceptsReturn=True`: plain `Enter` inserts a newline, and `Ctrl+Enter` is intercepted in the tunnel phase to
run the form's one Apply command (the interaction contract §5.3 test owner). Single-line fields keep the normal
`Enter` commit/form action and `Escape` local revert through the shared editor gestures. The transition checkbox
list is wrapped in `NestedEditorScope` so `Delete`/`Ctrl+N`/`Ctrl+D` inside the selector do not trigger the document
Remove/Add/Duplicate gestures.

### Empty, read-only, selection, inspector, usage, accessibility

- **Empty:** shared table empty message; Add enabled when editable and opens the new form; the create-template
  shortcut and preview require a persisted selected simulation.
- **Read-only:** shared read-only banner; Add/Remove/Duplicate, Apply/Revert, Restore defaults, transition checkbox
  edits, Select all/none, and Create job template are disabled; the coordinator is never called; forced Apply
  returns `ReadOnly`; the advisory preview compile/job-count/runtime/memory display remains available because it
  never changes the project.
- **Selection:** preserved by simulation id across edits, undo, redo, and detail refresh; the open detail for the
  same id is kept and refreshed rather than recreated; undo of Add removes the row and clears/moves selection
  deterministically; duplicate selects the copy; new form clears row selection until committed.
- **Usage:** the table Usage column and detail usage count show job-template dependents; `Show usages` lists them
  (blocking, non-navigable until spec 26). Transition usage (simulations referencing a transition) is shown in the
  assignment table and in the transition editor's usage list; simulation usage entries navigate to the simulation
  editor.
- **Inspector:** base usage list plus kind, temperature, target MCSP, job count, assigned transition count,
  job-template count, and validation summary. The inspector never shows a stale uncommitted form value.
- **Accessibility:** every interactive control has an `AutomationProperties.Name` (labels, checkboxes, preset
  picker, select-all/none, search, preview controls, create-template shortcut); tables remain one tab stop; the
  transition checkbox list is a named list with named checkboxes and text severity/status (never colour alone);
  field error text is readable and visible; read-only and empty states are named; preview outputs have text
  alternatives and no extra tab stops. No generic tooltips; `AutomationProperties.HelpText` is accessibility help
  only and is not turned into a tooltip. The new views are included in the shared tooltip/typography/list-action
  contract tests.
- **Navigation:** `simulation/<simulationId>` supports `Activate`, `SelectObject`, and `FocusProperty`; stale ids
  return `null` without throwing. Property names match the validator paths and the form fields:
  `name`, `kind`, `temperatureK`, `targetMcsp`, `writeOutCount`, `timeLimitSeconds`, `minSuccessRate`, `jobCount`,
  `rngSeed`, `executionFlags`, `instruction`, `preRunMcsp`, `electricFieldModulusVm`, `electricFieldDirection`,
  `normalizationEnergyEv`, `maxAttemptFrequencyHz`, `breakTolerance`, `breakSampleLengthMcsp`,
  `breakSampleIntervalMcsp`, `resultSampleMcsp`, and `transitionIds` (focuses the transition section). Problems
  double-click/Enter on a `SIM` diagnostic opens/selects the simulation and focuses the owning field/section.
  `SIM039` (domain `model`) is shown as the project-wide note in the transition section; it is not added to the
  simulation diagnostic summary.

## 3. Model operations, usage, undo, and invalidation

### Operations

No change is required to `AddSimulation`, `UpdateSimulation`, `RemoveSimulation`, or `DuplicateSimulation`; all are
already typed, validated `ProjectEditor` operations. `UpdateSimulation` already rejects a kind change with an
invalid-edit diagnostic on `kind`.

| UI action | Operation | Undo/behaviour |
| --- | --- | --- |
| New form Apply | `AddSimulation` | one undo entry; select new id; name/kind/settings/transitions committed together |
| Detail Apply | `UpdateSimulation` | one undo entry for all changed fields and transitions; preserves id and kind |
| Duplicate | `DuplicateSimulation` | one undo entry; new id, unique `"<name> copy"` name, same settings and authored transition list; selects copy |
| Remove / Delete | `RemoveSimulation` | blocked before Core when a job template references the simulation; one undo entry when unreferenced |
| Restore defaults | local staged values, then `UpdateSimulation` on Apply | one undo entry; restores settings only (not name/kind/transitions) |
| Create job template shortcut | new `AddJobTemplate` (below) | one undo entry; does not change the simulation |

- **Rename rules:** name is non-empty/whitespace-free and unique case-insensitively among simulations (`SIM009`);
  the detail pre-checks and Core remains authoritative.
- **Kind rules:** chosen in the new form and immutable afterwards; no `SwitchSimulationKind` call; delete/recreate is
  the documented route. `SIM023` loaded shape mismatches are displayed from validation; no editor path rewrites the
  record's kind.
- **Delete with dependents:** `ModelUsageIndex` gets a simulation ← job-template edge (blocking, non-navigable until
  spec 26) and a transition ← simulation edge (blocking, navigable). Simulation delete is blocked when any job
  template's collections reference the simulation, names the dependent template(s), and offers `Show usages`.
  `ProjectEditor.RemoveSimulation` independently rejects the dangling reference with Core `JOB002`; the pre-check
  and Core agree. There is no cascade into job templates or build templates in 25C. `DuplicateSimulation` remains
  allowed for a referenced simulation (it creates an unreferenced copy).
- **One undo entry per action:** add/duplicate/remove/defaults-apply/update each commit one `Project` change through
  `ProjectEditCoordinator`; nothing is written before Apply; a rejected edit leaves project, undo/redo, save point,
  and dirty state untouched. The editor calls typed operations only and never constructs a `ProjectChange`.
- **No-op Apply:** the UI canonicalizes equivalent values before building the candidate (empty RNG seed → null,
  min-success 0 → null, normalization 0/automatic → null), so applying only a canonical no-op produces no change
  and no undo entry, matching the Core `ProjectEditor.Apply` document-hash check.

### Additive Core operation for the shortcut

To keep the shortcut a typed model operation (not a view-model-built `Project` mutation), Core gains one operation
in a new partial file `ProjectEditor.Jobs.cs`:

```csharp
public ProjectEditResult AddJobTemplate(ProjectModel project, JobTemplate template);
```

It appends to `project.JobTemplates` and runs the normal `Apply`/`ProjectValidator` validation (including the
structural `JOB` checks and template-count cap). Duplicate/empty names and invalid job-template references are
rejected with the existing diagnostics unchanged. `Mocassin.Core/PublicAPI.Unshipped.txt` records the additive line;
no ApiCompat baseline change is expected. No other Core model/validator/persistence change is made.

### Usage index changes

`ModelUsageIndex` gains two edges and keeps all existing edges:

1. **Transition ← simulation:** for every simulation, every referenced transition adds a
   `ModelUsageEntry(ModelObjectRef.Simulation(simulation.Id), ModelUsageKind.Simulation, simulation.Name,
   "Simulation", IsBlocking: true, IsNavigable: true)` to the transition target (`kineticTransition` or
   `metropolisTransition`). This makes deleting a referenced transition block before Core and lets transition
   editors/usage lists navigate to the simulation.
2. **Simulation ← job template:** for every job template, every non-null collection bound to a simulation adds one
   entry per template (deduplicated by template/simulation) with reference
   `ModelObjectRef.JobTemplate(template.Id)`, kind `JobTemplate`, display name `template.Name`, description
   "Job template (via collection)", blocking true, non-navigable until spec 26. This matches the 25B2
   doping ← job-template precedent.

`ModelObjectRef.Simulation(SimulationId)` and `ModelUsageKind.Simulation` are added. `ModelUsageIndex` remains a
lazy per-snapshot affordance/pre-check, not a validator; Core `JOB002`/`SIM001` remain authoritative.

### Cross-editor invalidation and banner

`SimulationEditorViewModel` stores a dependency signature for the selected simulation computed with existing public
hashes: `ProjectHasher.ComputeStructure(project.Model.Structure)`, `ProjectHasher.ComputeParticles(project)`,
`ProjectHasher.ComputeEnergy(project.Model)`, and `ProjectHasher.ComputeTransition(project, ref)` for each currently
assigned transition (ordered by authored transition list). On `ProjectChanged`:

- `Saved` does not rebuild or clear the form or preview;
- `Edited`/`Undo`/`Redo` rebuild rows preserving selection; the open detail refreshes transition rows, usage,
  expected rules, and the direction preview; if the stored dependency signature differs from the new snapshot for
  an edit other than the selected simulation's own Apply, the detail shows the warning banner "A transition, site,
  or particle definition used by this simulation changed. Review the assignment and compile the preview again." and
  the preview clears/marks stale; own Apply updates the baseline before/with the refresh so it does not self-warn;
- `Replaced` rebuilds rows/options and discards uncommitted forms;
- a selected object changed elsewhere marks the conflict; a removed object disables Apply; a foreign edit changes
  reference options only otherwise.

The preview separately keyed by `ProjectHasher.Compute` marks its compiled/statistics results stale on any model
change (metadata/save excluded), matching 25B2. A small protected virtual `OnValidationStateChanged()` hook on
`ModelEditorViewModel` (called after its private diagnostics refresh) lets the open simulation detail refresh the
`SIM003`/`SIM038`/`SIM039` transition-section notes when the debounced validation result arrives, without
re-running validation or duplicating the feasibility rule. Existing editors are unaffected.

## 4. Common settings

### Fields, units, defaults, and ranges

All numeric fields accept the existing `NumericExpression` grammar (`+ - * / ^`, parentheses, unary minus, `pi`/`e`,
`sqrt`/`ln`/`exp`/`abs`; culture-invariant, length ≤ 128, depth ≤ 16, non-finite rejected). Unit labels are display
text for the entered unit; expressions evaluate in that unit with no implicit conversion. The existing
`CellParametersView` label/input/unit three-column pattern and `CellFieldViewModel` formatting/error pattern are the
presentation reference; `NumericExpression` is the only parser (no second parser/control). Integer model fields
require a finite integral expression within the target type range; a fractional expression shows an editor-owned
"What whole number" error and disables Apply instead of rounding. Doubles are formatted invariantly with a
round-trip representation (`"R"`), leaving null optional fields blank. Field errors are inline text next to the
field; validator diagnostics are also readable from the shared diagnostic summary and Problems. Local checks mirror
Core so obviously invalid input does not reach the coordinator; Core remains authoritative.

| Field | Model property | Default | Hard rule / code | Recommended warning |
| --- | --- | --- | --- | --- |
| Temperature | `TemperatureK` (double, K) | `1000` | finite, `0.1..10000`; `SIM004` | `100..5000`; `SIM024` |
| Target MCSP | `TargetMcsp` (long, MCSP) | `1000` | integral, `1..1,000,000`; `SIM005` | `> 1000`; `SIM025` |
| Write-out count | `WriteOutCount` (int) | `100` | integral, `0..1000`; `SIM010` | nonzero and `<5` or `>100`; `SIM028` |
| Time limit | `TimeLimitSeconds` (long?, s) | `31536000` | empty = null (no limit); positive integral; `SIM011` | — |
| Minimum success rate | `MinSuccessRate` (double?, MCS/s) | `null` | empty/0 = null (disabled); finite `0..int.MaxValue`; `SIM012` | `>0` and `<10`; `SIM037` |
| Job count | `JobCount` (int) | `12` | integral, `1..1000`; `SIM006` | `<5` or `>100`; `SIM026` |
| RNG seed | `RngSeed` (string?) | `null` | empty = null; length ≤ 100; `SIM020` | — |
| Execution flags | `Flags` (`ExecutionFlags`) | `None` | authored flags only (`NoSaving`, `NoJumpLogging`, `UseFastExp`, `Deterministic`); `SIM035` for loaded derived bits | — |
| Instruction | `Instruction` (string?) | `null` | empty = null; multiline allowed; no hard length beyond project validation | — |

- **Name** is in the General section: non-empty/whitespace-free, case-insensitively unique (`SIM009`), ≤ the model
  rules; local error disables Apply.
- **Time limit:** empty means no limit; a value must be a positive whole number of seconds; the field caption says
  "Leave empty for no wall-clock limit."
- **Minimum success rate:** caption "MCS/s; leave empty or enter 0 to disable." Entering `0` canonicalizes to null
  before comparison; a positive value below 10 shows the `SIM037` warning text but does not block Apply.
- **RNG seed:** empty means "derive from project/job seed"; a seed longer than 100 characters shows `SIM020` and
  disables Apply; the value is preserved verbatim otherwise.
- **Execution flags:** four checkboxes mapped to the authored bits; they are disabled in read-only and serialized in
  the model's canonical sorted order. A loaded invalid bit combination is shown in the diagnostic summary; the
  editor exposes a **Clear invalid flags** repair action (stages removing non-authored bits) and does not silently
  alter it on open.
- **Instruction:** multiline free text; empty canonicalizes to null; `Enter` inserts a newline, `Ctrl+Enter` commits
  the form; an `Escape` inside the editor follows the document-local revert rule without discarding an applied edit.
- **Restore defaults:** restores the documented defaults for the common settings and the selected kind's settings,
  leaves Name/Kind/Transitions untouched, stages the values, and requires Apply (one undo entry).
- **Canonicalization:** the detail builds the candidate with empty seed → null, min-success `0` → null, and
  automatic/zero normalization → null; this agrees with `SimulationCanonicalizer` and avoids no-op undo entries.
  No raw `0`/empty sentinel is persisted by the UI.

### Validation and diagnostics

The editor shows `SIM009` at Name; `SIM004`/`SIM024` at Temperature; `SIM005`/`SIM025` at Target MCSP;
`SIM010`/`SIM028` at Write-out count; `SIM011` at Time limit; `SIM012`/`SIM037` at Minimum success rate;
`SIM006`/`SIM026` at Job count; `SIM020` at RNG seed; `SIM035` at Execution flags; and the KMC/MMC codes in §5–§6.
Errors block Apply; recommended-band warnings are visible inline and in the diagnostic summary but allow Apply (the
persisted project remains valid). Loaded validation diagnostics remain visible after open and navigate from
Problems via the `simulation` domain and property names in §2.

## 5. KMC settings

Shown only for `KineticSimulation`. All numeric inputs use the expression/unit control and validation mapping in §4.

| Field | Model property | Default | Validation / behaviour |
| --- | --- | --- | --- |
| Pre-run MCSP | `PreRunMcsp` (long, MCSP) | `100` | integral `0..1,000,000`; `SIM008`; `>1000` warning `SIM027`; `0` disables the relaxation pre-run and the caption says so. |
| Normalization energy | `NormalizationEnergyEv` (double?, eV) | `null` | Mode **Automatic** (`null`, no fixed normalization energy) or **Fixed** (finite positive value). Fixed `0` or negative is an editor error; negative/non-finite is `SIM014`; `>10` warning `SIM034`. `0` canonicalizes to `null`. |
| Max attempt frequency | `MaxAttemptFrequencyHz` (double?, Hz) | `null` | Empty = use the maximum from the transition rules; a present value must be finite and positive (`SIM015`). |
| Electric-field modulus | `ElectricFieldModulusVm` (double, V/m) | `1.0e7` | finite non-negative; `SIM013`; outside `1e4..1e9` warning `SIM029`. |
| Field direction | `ElectricFieldDirection` (fractional vector A/B/C) | `(1, 0, 0)` | Three expression fields, each finite; `SIM007` for a non-finite component or `(0,0,0)` with non-zero modulus. |

**Direction presets.** A direct drop-down offers `Custom` and fractional crystal-direction presets `[100]` (1,0,0),
`[010]` (0,1,0), `[001]` (0,0,1), `[110]` (1,1,0), and `[111]` (1,1,1). Selecting a preset writes the three
fractional fields and marks the picker with that preset; manually editing any component switches the picker to
`Custom`. The model stores only the fractional vector; no crystal-space or Cartesian interpretation is persisted.

**Normalized Cartesian field preview.** The detail computes the preview from the project cell using the shared
`Mocassin.Symmetry.Geometry.CellGeometry` (`CellGeometry.TryCreate(project.Structure.Cell, ...)`, then
`ToCartesian(direction)`), normalizes the resulting vector to a unit vector, and shows:

- the normalized Cartesian direction `(ux, uy, uz)` and the input magnitude `|E|` in V/m;
- the field vector `E = |E| · (ux, uy, uz)` in V/m (zero when the modulus is zero);
- when the direction is zero and modulus is non-zero, the inline warning `SIM007` at the direction section and a
  preview text alternative "Direction is zero while the field modulus is non-zero; the field direction is
  undefined." with no numeric unit vector (no fictional fallback direction);
- when the modulus is zero, the preview shows the zero field `(0, 0, 0) V/m` and does not warn merely because the
  authored direction is zero. A non-zero direction with zero modulus is valid; the stored direction is retained.

The preview is a read-only text/geometry summary (no new 3D path rendering, no solver call). The test pins the unit
vector for ceria and an orthogonal/known-cell example and cross-checks that the normalized direction uses the same
cell geometry as the compiler/package conversion; it never derives a second cell-vector model.

## 6. MMC settings

Shown only for `MetropolisSimulation`.

| Field | Model property | Default | Validation / behaviour |
| --- | --- | --- | --- |
| Break tolerance | `BreakTolerance` (double) | `0` | finite, `0..1`; `SIM016`; `>0.1` warning `SIM030`; `0` disables equilibrium detection. |
| Break sample length | `BreakSampleLengthMcsp` (long, MCSP) | `1000` | integral `0..100,000`; `SIM017`; `>10,000` warning `SIM031`. |
| Break sample interval | `BreakSampleIntervalMcsp` (long, MCSP) | `100` | integral `1..1000`; `SIM018`; `>100` warning `SIM032`. |
| Result sample | `ResultSampleMcsp` (long, MCSP) | `200` | integral `0..1,000,000`; `SIM019`; `>10,000` warning `SIM033`. |

An explanatory block in the section states the documented semantics: the MMC break check compares the absolute sum
of accepted `ΔE` values in a sample window of `breakSampleLengthMcsp × mobileCount` accepted swaps against
`|lattice energy| × breakTolerance`; `breakSampleIntervalMcsp` sets the spacing between checks (in MCSP; minimum 1
in the model) and `resultSampleMcsp` is the energy-sample interval. A break tolerance of `0` disables equilibrium
detection for the simulation; the sample-length/interval fields remain editable and are ignored while disabled.
The explanation is text, not a new calculation; the solver and validation own the behaviour.

## 7. Transition assignment and simulation preview

### Transition availability, list, and ordering

The selector lists only transitions of the simulation's kind:

- KMC → `project.KineticTransitions` (`TransitionRef.From` with `TransitionKind.Kinetic`);
- MMC → `project.MetropolisTransitions` (`TransitionKind.Metropolis`).

The available list is a checkbox list in model-authored order (not a sorting table), with columns:

| Column | Content |
| --- | --- |
| Assigned | checkbox (the only editable control per row); accessible name includes the transition name |
| Name | transition `Name` (from the transition model) |
| Mechanism | the owning transition chain's name and pattern (e.g. `O migration (Migration3)`), resolved from `TransitionChain` |
| Path length | KMC: `ReferencePath.Length` (points); MMC: `2` (the two-site exchange); accessible header states the meaning |
| Expected rules | advisory `TransitionPreview.ExpectedRuleCount` from `ITransitionPreviewService.TryCreatePreview(transition, project, 1, 1, 1, ...)`, labelled "before conservation filtering"; `—` when preview fails |
| Usage | number of simulations referencing the transition, from `ModelUsageIndex` (`ModelUsageKind.Simulation`) |

Expected-rule previews use the shared `ITransitionPreviewService` at `(1,1,1)` and are cached by that service per
snapshot; the table has at most 100 available transitions (combined transition cap), and the editor refreshes the
rows when the project snapshot or validation changes. No rule/matrix calculation is done in the view model.

**Assignment semantics.** The staged selection starts from the simulation's existing `TransitionIds` in authored
order (including loaded invalid/duplicate references until explicitly repaired; see below). Checking a matching-kind
transition appends its `TransitionRef` to the staged order; unchecking removes it; existing relative order is never
sorted or changed. Selecting a preset/checkbox and Apply commits the staged list via `UpdateSimulation` in one undo
entry. `Select all` adds every currently visible matching-kind transition that is not selected (in visible model
order); `Select none` removes every currently visible matching-kind transition from the staged selection. With no
search filter, "visible" is the whole matching-kind list.

**Search threshold.** A single transition search field is shown only when the number of matching-kind transitions
is greater than `10` (the spec-06 recommended maximum per simulation). At 0–10 rows the compact checkbox list is
scannable and a search box would be redundant with the recent removal of small-list search boxes; above 10 rows the
single field matches transition name, chain name, and pattern case-insensitively, announces the match count, and
filters the rows. `Select all`/`Select none` apply to the filtered rows; clearing the search restores all rows
without altering selection. The transition selector is a named list, not the shared `ModelTableSurface` (it has no
sorting, column filtering, or row actions beyond the checkbox).

### Loaded invalid references and validation

- **No transitions (`SIM003`):** a new simulation or a simulation with an empty assignment shows the warning text at
  the transition section ("No transitions assigned — the simulation cannot be built until at least one transition is
  selected (SIM003)."); it is a warning, so Apply remains enabled for other edits. The Core `SIM003` diagnostic is
  also shown in the diagnostic summary and row status. `RequireBuildable`/feasibility/build remain authoritative.
- **Mixed kind (`SIM002`):** the available list is filtered, so the UI can never add an opposite-kind reference.
  A loaded wrong-kind reference remains visible in an "Invalid assigned references" sub-list with its label/id and
  the `SIM002` message; it has only a **Remove reference** action and is preserved (not silently dropped) until
  removed. Apply is disabled while an invalid reference remains.
- **Unknown reference (`SIM001`):** the same invalid sub-list shows the unresolved id and a Remove reference action.
- **Duplicate reference (`SIM022`):** loaded duplicates are displayed with the `SIM022` error; an explicit **Remove
  duplicates** repair action removes later duplicates while preserving the first authored occurrence and the
  remaining order. No silent deduplication occurs on open or on an unrelated Apply.
- **Over-limit/high count (`SIM021`/`SIM036`):** the local count and Core diagnostics show the error/warning;
  loaded >100 references are shown with the same sub-list/removal handling.
- **Missing mobile species (`SIM038`/`SIM039`):** these are feasibility diagnostics emitted by the shared validation
  pipeline, not a new local rule. The detail reads the current validation state: `SIM038` for this simulation
  (`simulation/<id>/transitionIds`) and the project-level `SIM039` (`model/Guid.Empty/simulations`, shown as the
  shared note for all KMC simulations) appear in the transition section with their message and a link/help text
  to the Problems channel. The editor never re-derives mobile starts or calls the solver/compiler to decide this.
  Because feasibility warnings arrive after the debounced validation, the small `OnValidationStateChanged` hook in
  §3 refreshes the detail's validation notes without duplicating validation.
- **Local vs Core separation:** editor-owned field parse/range checks disable Apply and focus the exact control;
  validator-owned diagnostics (including `SIM003`/`SIM038`/`SIM039` and transition rule diagnostics routed from
  the transition domain) remain section-level with the message naming the item; the editor does not parse
  messages.

### Simulation preview panel (inside detail)

`SimulationPreviewViewModel` is owned by the persisted detail (and disabled for a new unsaved form, with text
"Save the simulation to preview."). It uses the app-internal `ISimulationPreviewSource` seam whose production
adapter delegates to existing services:

```csharp
internal interface ISimulationPreviewSource
{
    LatticePreviewCompilation Compile(Project project, CancellationToken cancellationToken);
    JobCountPreview? TryCreateJobCountPreview(
        Project project, JobTemplate template, SimulationId simulationId,
        out ImmutableArray<Diagnostic> diagnostics);
    ModelStatistics? TryCreateStatistics(
        Project project, ValidationOptions options,
        out ImmutableArray<Diagnostic> diagnostics, CancellationToken cancellationToken = default);
}
```

`SimulationPreviewSource` in `Mocassin.App.ViewModels` composes the existing `ILatticePreviewSource`/`LatticePreviewHost`
for `Compile` and `TryCreateJobCountPreview` (the same validation + compiler + job-count service as 25B2) with a new
registered `ModelStatisticsService` for `TryCreateStatistics`; it never computes counts, rules, memory, or lattice
data itself and never references `Mocassin.Compilation` from view models. `AddMocassinModelEditors` registers
`ModelStatisticsService` (using the already-registered structure/energy/transition preview services) and the
production source. The shared services reused vs deferred are:

- **Reused:** `LatticePreviewHost`/`ModelCompiler` + `ProjectValidationService` for compile validation/status;
  `ILatticePreviewService.TryCreateJobCountPreview`/`JobCountPreview` for service-owned default/effective/total job
  counts and `JOB002`/`JOB008` diagnostics; `ModelStatisticsService`/`ModelStatistics` for the advisory
  energy-table memory/position/rule estimate; `ITransitionPreviewService` for transition expected rules;
  `ProjectHasher`/`IProjectModelHasher` for staleness; `JobTemplate`/`JobCollection`/`JobConfig` records for the
  template created by the shortcut.
- **Deferred to spec 26:** the job-template editor (creating arbitrary collections/configs/overrides/optimizers,
  doping fractions and template lattice configuration, template list/lifecycle/rebase/import/removal), build
  templates, build/package UI, and optimizer/template preview beyond the minimal single-collection shortcut.

**Controls and state:**

- **Template selector** lists job templates whose collections reference the selected simulation (bound templates
  only); with none bound it shows "No job template references this simulation." and displays the simulation's
  default job count as the estimate. Selecting a bound template refreshes the job-count and memory context
  immediately (job-count preview needs no compile). The selector is a direct drop-down (no search box; template
  count is small); the selected template id is preserved across project refreshes when still bound.
- **Compile / cancel / status:** **Compile to preview** (label becomes **Recompile** when a current compiled handle
  exists) runs `ISimulationPreviewSource.Compile` off the UI thread with a per-panel `CancellationTokenSource` and a
  version token; on success it runs `TryCreateStatistics` at the selected cell counts and refreshes the job-count
  section; **Cancel** cancels and discards the in-flight result. Status strings follow the 25B2 pattern: "Not
  compiled — compile to preview.", "Compiling…", "Compiled.", "Model changed — compile to preview again.",
  "Compile failed.", "Cancelled." A compile/statistics failure shows the diagnostics and clears every partial
  estimate; it does not show stale numbers. The job-count section is independent of compilation (it never
  generates lattices) and remains enabled in read-only sessions.
- **Estimated total jobs (with template overrides):** when a bound template is selected, show
  `JobCountPreview.DefaultJobCount`, `EffectiveJobCount`, and `TotalJobs` exactly as returned by the service, plus
  the service's job-count diagnostics; never recompute or pass a separate override. Without a bound template, show
  the simulation's `JobCount` as the default estimate and "no template overrides". This reuses the 25B2 job-count
  contract.
- **Runtime hint (advisory):** deterministic text from authored settings, never a wall-clock prediction:
  "Target {TargetMcsp} MCSP per mobile particle × {effective jobs} job(s) = {totalTargetMcsp} MCSP total"
  (saturating 64-bit product; KMC adds "with {PreRunMcsp} MCSP pre-run"; a time limit is shown as the authored
  wall-clock limit or "no limit"). The effective job count is the `JobCountPreview.EffectiveJobCount` when a
  template is bound, otherwise the simulation `JobCount`. The panel labels this "Advisory load hint; no wall-clock
  estimate."
- **Memory estimate:** from `ModelStatistics` at cell counts taken from the first configuration of the first
  collection bound to this simulation for the selected template (falling back to 10×10×10 when no template/config is
  bound). Show the shared `EstimatedMemoryBytes` labelled "Estimated energy-table memory (advisory)" and
  `EstimatedPositions` (P1 × A×B×C) with the cell counts; do not claim solver runtime memory. If the statistics
  preview fails or the compile fails, show diagnostics and no partial estimate. No UI-side memory formula is added.
- **Staleness/cancellation:** the panel keeps the model hash from `IProjectModelHasher.ComputeModel`; a model edit
  clears the compiled handle and statistics, cancels in-flight work, and shows "Model changed — compile to preview
  again."; a metadata edit or `Saved` leaves a current result intact; `Replaced` resets; `Dispose` cancels and
  unsubscribes. Job counts/template options refresh on project edits; the compile is explicit and never automatic.
- **Create job template from this simulation:** a button in the preview controls (disabled in read-only, for a new
  unsaved form, and when the session cannot edit) calls `ProjectEditor.AddJobTemplate` with a minimal valid
  template:

  ```text
  JobTemplate(
    Id = JobTemplateId.New(),
    Name = unique "<simulation name> jobs" (case-insensitive suffix 2, 3, ...),
    Collections = [
      JobCollection(
        Id = JobCollectionId.New(),
        Name = "Default",
        SimulationId = simulation.Id,
        BaseSettings = null,          // inherits the simulation settings
        JobCountPerConfig = null,     // inherits Simulation.JobCount
        RngSeed = null,               // derives from the project/job seed
        Optimizers = [],
        Configs = [
          JobConfig(
            Id = JobConfigId.New(),
            Name = "Default",
            Lattice = new LatticeRequest(10, 10, 10),
            Overrides = null,
            Dopings = [])])])
  ```

  One undo entry; the preview selects the new template and refreshes the service job count. The button's caption
  states: "Creates a job template with one collection and one 10×10×10 configuration that inherits this simulation;
  edit it in the job-template editor (spec 26)." A refusal (e.g. the 100-template project cap `JOB020` or any
  validation error) shows the diagnostics inline, leaves the project and undo stack unchanged, and selects nothing.
  Because the new template references the simulation, the simulation's dependent usage becomes visible and its
  delete is blocked (naming the template) until spec 26 adds template editing/removal; the user can still undo the
  creation immediately or edit the project JSON. This is the same dependency honesty as 25B2's blocked doping
  delete; no template editing/removal UI is added in 25C.

## 8. Tests and focused commands

### Seams

- **Editor seam:** `SimulationEditorViewModel`/`SimulationDetailViewModel` over a real `ProjectSession` and its one
  `ProjectEditCoordinator`; real projects loaded through `ProjectStore`; no mutable model bypass.
- **Transition seam:** the real `ITransitionPreviewService` and `ModelUsageIndex`; real transition samples.
- **Preview seam:** `SimulationPreviewViewModel` over the app-internal `ISimulationPreviewSource`; a configurable
  fake returns discriminating compile/job-count/statistics values and failures, while the production
  `SimulationPreviewSource` is used for the ceria/job sample acceptance.
- **Core seam:** `ProjectEditor.AddJobTemplate` through `ProjectEditor`/`ProjectValidator`, plus existing
  simulation operations and `JOB002` agreement.
- **Shell seam:** `AppHost` for document kind, explorer root, command `model.open.simulation`, navigation, and
  read-only/Problems paths.

### New and changed test files/classes

- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationTestSupport.cs`
  - shared real fixtures, session/editor builders, `FakeSimulationPreviewSource` (compile/job-count/statistics
    factories and call counters), and ceria/transition-sample loaders.
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationFormTests.cs` — `SimulationFormTests`
  - `AddFormChoosesKmcOrMmcKindAndAppliesDefaultsAsOneUndoEntry`
  - `CommonSettingsAcceptExpressionsAndUnitsAndFormatsRoundTrip`
  - `OptionalFieldsEmptyOrZeroCanonicalizeToNull`
  - `KmcSettingsDefaultsPresetsAndAutoOrFixedNormalization`
  - `KmcFieldPreviewShowsNormalizedCartesianDirectionAndFieldVector`
  - `ZeroDirectionWithNonZeroModulusShowsSim007AndClearsUnitVector`
  - `ZeroModulusWithZeroDirectionIsValidAndShowsZeroField`
  - `MmcSettingsDefaultsAndEquilibriumExplanationMentionsZeroDisables`
  - `RestoreDefaultsStagesSettingsOnlyAndAppliesAsOneUndoEntry`
  - `MultilineInstructionKeepsEnterForNewlineAndCommitsOnCtrlEnter`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationEditorGuardTests.cs` — `SimulationEditorGuardTests`
  - `DuplicateOrEmptyNameShowsSim009AndCannotReachTheCoordinator`
  - `OutOfRangeSettingsShowSimCodesAndDisableApply` (`SIM004`, `SIM005`, `SIM006`, `SIM008`, `SIM010`–`SIM020`,
    `SIM030`–`SIM037` representative boundary values; local error + Core `UpdateSimulation` rejection agreement)
  - `NonFiniteAndNonIntegralExpressionsShowInlineErrorsAndDoNotRound`
  - `ExecutionFlagsOnlyExposeAuthoredBitsAndLoadedInvalidBitsNeedExplicitRepair`
  - `SimulationKindIsReadOnlyOnExistingRowsAndUpdateSimulationRejectsAKindChange`
  - `SimulationDeleteIsBlockedByAJobTemplateAndNamesIt`
  - `SimulationDeletePreCheckAgreesWithCoreJob002`
  - `TransitionSelectorFiltersWrongKindAndCannotAuthorMixedKind`
  - `LoadedWrongKindUnknownAndDuplicateReferencesAreRepairedExplicitly`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationTransitionAssignmentTests.cs` —
  `SimulationTransitionAssignmentTests`
  - `AssignmentListsMatchingKindWithMechanismPathLengthExpectedRulesAndUsage`
  - `CheckingAndUncheckingTransitionsPreservesExistingAuthoredOrderAndAppendsNewOnes`
  - `SelectAllAndSelectNoneOperateOnVisibleRows`
  - `SearchAppearsOnlyAboveTenTransitionsAndFiltersByNameChainAndPattern`
  - `NoTransitionsShowsSim003WarningWithoutBlockingApply`
  - `ExpectedRulesComeFromSharedTransitionPreviewAtOneCell`
  - `MissingMobileSpeciesSim038AndSim039ComeFromValidationWithoutLocalRule`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationPreviewTests.cs` — `SimulationPreviewTests`
  - `CompileToPreviewUsesSharedCompilerAndShowsStatisticsForTheSelectedTemplateCells`
  - `JobCountPreviewProjectsTheServiceDefaultEffectiveAndTotalCounts` (`samples/jobs/ceria-temperature-sweep`
    expects 12/6/6)
  - `JobCountPreviewUsesDiscriminatingFakeValuesWithoutRecomputing` (fake returns 7/3/9 while the project says
    12; displayed values are 7/3/9)
  - `JobCountPreviewFailureShowsDiagnosticsAndNoCounts`
  - `CompileFailureShowsDiagnosticsAndClearsEveryPartialEstimate`
  - `RuntimeHintUsesEffectiveJobsAndTargetMcsp`
  - `MemoryEstimateMatchesTheSharedStatisticsServiceAtTemplateCells`
  - `ModelEditClearsCompiledPreviewAndMarksItStale`
  - `MetadataEditAndSaveDoNotInvalidateCompiledPreview`
  - `CompileCancellationDiscardsTheInFlightResultAndReenablesActions`
  - `CreateJobTemplateShortcutCreatesOneMinimalTemplateAndSelectsIt`
  - `CreateJobTemplateShortcutRefusalShowsDiagnosticsAndLeavesUndoStackUnchanged`
  - `CreateJobTemplateShortcutIsDisabledForANewFormAndInReadOnly`
  - `ProductionPreviewSourceDelegatesToLatticePreviewHostAndModelStatisticsService`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationEditorTests.cs` — `SimulationEditorTests`
  - `AddSelectsTheNewSimulationAndUndoRemovesIt`
  - `DuplicateCopiesSettingsAndTransitionOrderWithUniqueNameAndReverseOrderIsPreserved`
  - `ApplyEditsCommonKmcAndMmcSettingsAndTransitionsAsOneUndoEntry`
  - `RemoveOfUnreferencedSimulationIsOneUndoEntry`
  - `SelectionInspectorAndUsageSummariesShowKindSettingsAndDependents`
  - `NewFormRevertLeavesProjectUndoAndSelectionUnchanged`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationUndoTests.cs` — `SimulationUndoTests`
  - `AddUpdateDefaultsDuplicateRemoveUndoRedoKeepOneEntryEach`
  - `EditingPreservesSelectionAndOpenDetail`
  - `UndoRedoRestoresTransitionsOrderAndPreviewStaleness`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationReadOnlyTests.cs` — `SimulationReadOnlyTests`
  - `ReadOnlyDisablesEverySimulationEditPathButKeepsAdvisoryPreviewAvailable`
  - `ForcedApplyAndCreateTemplateReturnReadOnlyAndLeaveUndoUntouched`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationEditorRefreshTests.cs` —
  `SimulationEditorRefreshTests`
  - `TransitionSiteOrParticleChangeShowsDependencyBannerAndRefreshesTransitionRows`
  - `ForeignSimulationEditRefreshesOptionsAndMarksPreviewStale`
  - `SavedDoesNotRebuildOrInvalidateTheCompiledPreview`
  - `ValidationChangeRefreshesSim003Sim038AndSim039Notes` (pins the `OnValidationStateChanged` hook)
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationUsageIndexTests.cs` — `SimulationUsageIndexTests`
  - `TransitionUsageIsBlockingAndNavigatesToTheSimulationEditor`
  - `JobTemplateUsageBlocksSimulationDeleteAndRemainsNonNavigable`
  - `SimulationInspectorShowsTransitionAndJobTemplateCounts`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationNavigationTests.cs` — `SimulationNavigationTests`
  - `SimulationDomainOpensSelectsAndFocusesEveryDocumentedProperty`
  - `StaleSimulationIdReturnsNullAndUnknownBadPropertyFallsBackToSection`
  - `ShellCommandModelOpenSimulationAndSim039NavigationWork`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationAccessibilityTests.cs` —
  `SimulationAccessibilityTests`
  - `EveryInteractiveControlIncludingTransitionCheckboxesAndPreviewHasAnAutomationName`
  - `SimulationTableIsASingleTabStopAndRowsAreNotTabStops`
  - `TransitionListIsNamedAndSupportsKeyboardTogglingAndNestedScopeDeleteGuard`
  - `FieldPreviewAndDiagnosticsHaveTextAlternativesAndNoColourOnlyState`
  - `NoGenericTooltipsAreAttachedToSimulationControls`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationLayoutTests.cs` — `SimulationLayoutTests`
  - `NarrowEditorWidthsKeepSectionsWrappedAndScrollableWithoutClipping` (684/510 px centres)
  - `MultilineInstructionHandlesEnterAndCtrlEnterThroughTheTunnel` (headless key test; first multiline editor)
  - `PreviewControlsAndTransitionActionRowWrapAtNarrowWidths`
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationDiagnosticEvidenceTests.cs` —
  `SimulationDiagnosticEvidenceTests`
  - `LoadedSimulationDiagnosticsAppearInSummaryRowStatusAndProblemsNavigation` for `SIM001`–`SIM038`/`SIM039`
    representative paths, including zero-field `SIM007`, duplicate name `SIM009`, transition kind `SIM002`,
    missing transitions `SIM003`, and missing mobile `SIM038`/`SIM039`;
  - `DiagnosticSummaryCountsSimulationDomainOnly` (project-level `SIM039` is shown in the transition note, not
    counted as a simulation-domain diagnostic).
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationAcceptanceTests.cs` — `SimulationAcceptanceTests`
  - `CeriaKmcSimulationCanBeCreatedWithAllSettingsAndTransitionsAndUndone`
  - `CeriaMmcSimulationCanBeCreatedWithAllSettingsAndTransitionsAndUndone`
  - `CeriaZeroFieldMismatchAndMissingTransitionsAreCaughtInline`
  - `CeriaPreviewJobCountMatchesTheSharedServiceForTheJobSample` (uses
    `samples/jobs/ceria-temperature-sweep.mocprj` for the real 12/6/6 job count, with the ceria simulation)
- `src/dotnet/Mocassin.App.Tests/Editors/Simulations/SimulationEditorScreenshotTests.cs` (optional only if the
  baseline suite requires a new editor capture; otherwise the shared layout/accessibility tests are the evidence)
  — not required for the acceptance.
- `src/dotnet/Mocassin.Core.Tests/Editing/ProjectEditorJobTemplateTests.cs` — `ProjectEditorJobTemplateTests`
  - `AddJobTemplateAddsAValidTemplateAndRejectsInvalidTemplatesWithJobDiagnostics`
  - `AddJobTemplateRejectsTheTemplateCapAndDoesNotMutateOnFailure`
- Updated existing tests:
  - `src/dotnet/Mocassin.App.Tests/Editors/ListActions/EditorListActionContractTests.cs` (simulation
    Add/Remove/Duplicate order; same visible row; no `Show usages` row action) and
    `EditorListActionLayoutTests.cs` (action row one 4 px gap under the list).
  - `src/dotnet/Mocassin.App.Tests/Views/ToolTipContractTests.cs` (simulation detail/selector has no generic
    tooltips); `Visual/EditorTypographyTests.cs` (register `SimulationDetailView`); `Visual/IconAssetTests.cs`
    (new `simulations` geometry/provenance mapping); `Editors/ModelUsageIndexTests.cs` / navigation tests for the
    new usage kind and domain; `Editors/ModelEditorFrameworkTests.cs` only if the validation hook must be pinned.
  - `src/dotnet/Mocassin.Core/PublicAPI.Unshipped.txt` / API test for `AddJobTemplate`.

### Focused commands

```sh
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationFormTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationEditorGuardTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationTransitionAssignmentTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationPreviewTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationEditorTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationUndoTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationReadOnlyTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationEditorRefreshTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationUsageIndexTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationNavigationTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationAccessibilityTests|FullyQualifiedName~SimulationLayoutTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationDiagnosticEvidenceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~SimulationAcceptanceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~EditorListActionContractTests|FullyQualifiedName~EditorListActionLayoutTests|FullyQualifiedName~ToolTipContractTests|FullyQualifiedName~EditorTypographyTests|FullyQualifiedName~IconAssetTests"
dotnet test src/dotnet/Mocassin.Core.Tests/Mocassin.Core.Tests.csproj -c Release --filter "FullyQualifiedName~ProjectEditorJobTemplateTests"
./tools/verify.sh docs --require
```

The final implementation freeze runs the focused classes while iterating, merges current `main`, then runs
`./tools/verify.sh all --require` exactly once.

### Acceptance literals and discriminating evidence

- **Ceria KMC/MMC acceptance:** load `samples/transitions/ceria-kmc.mocprj` and
  `samples/transitions/ceria-mmc.mocprj` (no simulations). In the GUI editor create a KMC and an MMC simulation
  respectively with non-default values covering every common, KMC, or MMC setting (including a fixed normalization
  energy and a preset-derived custom direction, authored flags, instruction, and the matching-kind transition),
  Apply, compare by name/value and transition id to the entered values and the sample's transition collection,
  then undo every edit back to the loaded state. The zero-field/modulus mismatch and no-transition cases show inline
  `SIM007`/`SIM003` and remain unbuildable until fixed; no project mutation occurs while they are invalid.
- **Job-count discriminating test:** for `samples/jobs/ceria-temperature-sweep.mocprj`, the real service returns
  `DefaultJobCount = 12`, `EffectiveJobCount = 6`, `TotalJobs = 6` (collections 2 configs × 2 jobs and 2 configs ×
  1 job for the same simulation). The fake-source test returns `(7, 3, 9)` and the panel must display `7/3/9`;
  a UI that recomputes from `JobCount`/configs would display `12/6/6` and fail.
- **Preview failure:** a fake compile failure or statistics failure leaves no partial memory/position values and
  shows the diagnostics; a job-count failure shows its own diagnostics and no counts.
- **Shortcut:** the shortcut creates exactly one template with one collection bound to the simulation and one
  `10×10×10` config with no overrides/dopings/optimizers; the job count after creation is the simulation's
  `JobCount` (1 config × default count); undo removes it; a referenced simulation delete is blocked with the
  template named.
- **Guard-removal evidence (must fail if removed):**
  - `DuplicateOrEmptyNameShowsSim009AndCannotReachTheCoordinator` / `OutOfRangeSettingsShowSimCodesAndDisableApply`
    fail if local field guards are removed; assert Apply disabled, no `EditRejected`, unchanged undo stack, and
    Core `UpdateSimulation` rejection agreement for the same candidate.
  - `ZeroDirectionWithNonZeroModulusShowsSim007AndClearsUnitVector` fails if the field-direction guard/preview warning
    is removed; asserts inline `SIM007`, disabled Apply, and no `EditRejected`.
  - `SimulationDeleteIsBlockedByAJobTemplateAndNamesIt` fails if the simulation ← job-template usage edge is removed
    or unblocked; asserts no `EditRejected`, template name in the banner, and unchanged undo stack;
    `SimulationDeletePreCheckAgreesWithCoreJob002` proves Core agreement.
  - `TransitionUsageIsBlockingAndNavigatesToTheSimulationEditor` fails if the transition ← simulation edge is absent.
  - `TransitionSelectorFiltersWrongKindAndCannotAuthorMixedKind` fails if available transitions are not filtered;
    `LoadedWrongKindUnknownAndDuplicateReferencesAreRepairedExplicitly` fails if loaded references are silently
    dropped or fixable only by unrelated edits.
  - `SearchAppearsOnlyAboveTenTransitionsAndFiltersByNameChainAndPattern` fails if the search threshold/view is
    always shown or always hidden.
  - `JobCountPreviewUsesDiscriminatingFakeValuesWithoutRecomputing` fails if the panel computes counts itself.
  - `ModelEditClearsCompiledPreviewAndMarksItStale` fails if staleness is keyed to the document hash or not
    cleared; `MetadataEditAndSaveDoNotInvalidateCompiledPreview` fails if saves invalidate.
  - `SimulationKindIsReadOnlyOnExistingRowsAndUpdateSimulationRejectsAKindChange` fails if a kind switch is exposed
    or `UpdateSimulation` accepts a changed kind.

## 9. Non-goals, risks, and reviewer questions

### Risks

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Preview/job-count drift from the build | Builder | Reuse `LatticePreviewHost`/`ILatticePreviewService.TryCreateJobCountPreview`/`ModelStatisticsService`; the panel projects service DTOs only; discriminating fake + real 12/6/6 and ceria acceptance; no UI count formula. |
| Expression parsing / unit or integer mistakes | Builder | Only `NumericExpression`; invariant culture under `de-DE`/`en-US`; integer fields require finite integral results, no rounding; optional empty/0 canonicalization tested; unit labels explicit; Core/UI guard agreement. |
| Kind immutability surprises | Builder / Reviewer | Kind chosen on the new form; existing kind read-only with delete/recreate guidance; no UI call to `SwitchSimulationKind`; `UpdateSimulation` rejects kind changes; loaded `SIM023` displayed; tests pin all. |
| Delete cascades leave dangling references | Builder | UI blocks on job templates via `ModelUsageIndex` and names them; Core `JOB002` independently rejects; no cascade until spec 26; transition deletion blocked by simulation usage with Core `SIM001` agreement. |
| Shortcut-created template traps simulation deletion | Builder / Owner (spec 26) | The button states the consequence; one undo entry; deletion is blocked consistently with 25B2 and names the template; template editing/removal is explicitly deferred to spec 26 and recorded as a reviewer question. |
| Transition-search clutter or missing discovery | Builder / Reviewer | Search is conditional at >10 matching transitions (the recommended maximum); 0–10 uses the compact checkbox list; single search matches name/chain/pattern; select all/none act on visible rows; tests pin the threshold. |
| Invalid state via cross-editor changes | Builder | Dependency signature from `ProjectHasher` structure/particles/energy/transition closure; warning banner and refresh; preview model-hash staleness; `Saved` no invalidation; `SIM038`/`SIM039` from shared validation; tests. |
| Expected-rule preview cost | Builder | Reuse cached `ITransitionPreviewService` at `(1,1,1)`, capped by the 100-transition limit; row refresh accompanies detail/snapshot changes; no compile on row selection; tests with the real service. |
| Loaded invalid kind/shape or invalid references | Builder | Show `SIM001`/`SIM002`/`SIM021`/`SIM022`/`SIM023` diagnostics; explicit remove/repair actions; no silent rewrite on open; Core validation remains authoritative. |
| Layout crowding at narrow widths | Builder | One-column detail sections with wrapping labels/actions, star fields, detail scroll gutter; no new splitter; narrow-width layout test; no `DataGrid`. |
| New public API grows Core surface | Builder / Reviewer | Only `ProjectEditor.AddJobTemplate`; PublicAPI/ApiCompat/XML docs/tests; no Compilation/app public API; no new dependency. |

### Deferred list (explicit)

- Spec 26: parameterization workspace and template editors (pair/group/frequency/site-energy workspace, template
  list/lifecycle/rebase/import), full job-template editor (multi-collection/config/overrides/optimizers/template
  lattice/doping configuration, template removal/repair), build templates, build UI, package writing, deploy.
- Spec 27: 3D viewer, 3D path/field/crystal rendering, "Show in 3D" actions.
- Spec 28: run monitoring, MMFE UI, results dashboards.
- Solver/CLI/results: no solver execution, `mocassin-sim`, package build, result evaluation, analysis, or CLI option.
- Model/format: no change to `Simulation` records, simulation/job validators, diagnostics codes, project JSON/schema,
  data contracts, hashes, compiler, or package format. The only Core addition is `AddJobTemplate`.

### Open questions for the design reviewer

These are settled decisions for challenge, not deferred scope:

1. **One change with two ordered slices vs two merges:** the design chooses one `change/25c-simulations` with 25C1
   and 25C2 as ordered commits under one completion review, because the editor document is shared and the slice
   acceptance needs transitions/preview. Is that review size acceptable, or should the boundary become two merges
   with a second branch (the scope split above is already cut cleanly)?
2. **Shortcut-created template lifecycle:** 25C creates a minimal template through `AddJobTemplate` and blocks the
   referenced simulation's delete, with undo as the immediate reversal and template editing/removal deferred to
   spec 26 (matching 25B2's blocked doping delete). Is that acceptable, or should 25C include a minimal
   `RemoveJobTemplate` repair action so the shortcut is reversible after save?
3. **Search threshold:** 10 matching-kind transitions (the spec-06 recommended per-simulation maximum) is the
   boundary between no search and the single search field. Is a different threshold or no search at all preferred?
   The design chooses no search at ≤10 and one search at >10 to avoid redundant small-list search boxes.
4. **Runtime/memory hint semantics:** the runtime hint is an advisory MCSP-job load (`TargetMcsp × effective jobs`,
   plus pre-run/limit context), not a wall-clock estimate; the memory estimate is the shared
   `ModelStatistics.EstimatedMemoryBytes` at the selected template's first config cell counts, not solver runtime
   memory. Is this the intended "runtime hint" and "memory estimate"?
5. **Transition order:** existing authored order is preserved and new checked transitions append in visible model
   order; select-all/none operate on visible rows; no reorder UI is added (spec-06 preserves authored order; the
   checkbox table has no order field). Is no explicit transition reordering acceptable?
