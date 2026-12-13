# 25B2 — Lattice dopings and doping preview

**Slug:** `25b2-lattice-dopings`. **Base:** `main` `c346d86ae04b5fb4177eb4fd5e43500ce442415e`. **Extras:** `design-review`. This
note is frozen before implementation, reviewed working-only, and deleted before the merge. It is not a review record.

This design completes spec 25B: the **Dopings** master-detail editor and its **Doping preview**. It builds on the
merged 25B1 lattice slice (default building block and occupation exchanges) and the already-implemented Step 10
lattice generator and preview service. It does not introduce a second generator, a second compiler, a new package,
or a new dependency.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md), [`workflow.md`](../process/workflow.md),
[`reviews.md`](../process/reviews.md), [`gates.md`](../process/gates.md), [`tdd.md`](../process/tdd.md),
[`spec 25`](../specifications/spec-25-model-editors-energy-lattice-simulations.md),
[`spec 06`](../specifications/spec-06-lattice-and-simulation-models.md),
[`spec 10`](../specifications/spec-10-job-templates-and-supercells.md),
[`spec 07`](../specifications/spec-07-validation-and-diagnostics.md), and
[`ui-architecture.md`](../development/ui-architecture.md).

## 1. Change boundary

### In scope

- The `model.dopings` master-detail document: ordered list with explicit priority, up/down reorder, and the detail
  form for name, priority, primary exchange, dependent exchange, and the charge-compensation toggle.
- Charge-delta summary, required compensation ratio, usage in job templates, inspector summary, and the
  doping-sequence visual.
- Delete-with-dependents: a doping referenced by a job template is blocked before Core, and the dependents are shown.
- The doping preview: supercell A/B/C, per-doping fractions, requested/applied/dependent counts, remaining
  populations, total charge before/after, neutrality, unattainable-fraction warnings, failed-preview diagnostics
  with no partial result, debounce/cancellation, the compiled-model staleness state, and the "compile to preview"
  action.
- The simulation-scoped `JobCountPreview` summary, called through the shared service.
- The ceria-reduction doping acceptance: author, inspect, preview, and prove charge neutrality.
- The minimal additive Packages seam that lets the app compile a project and hold an opaque compiled-model handle
  without referencing `Mocassin.Compilation`.

### Out of scope / deferred

- Spec 25C (simulation editor and simulation preview), spec 26 (parameterization/job-template editors and build
  UI), spec 27 (3D viewer), and spec 19 (solver execution).
- Any new package, project, third-party grid/`DataGrid`, or `TreeDataGrid` Pro.
- Job-template editing, template navigation, a template-side doping repair, or a doping-delete cascade into job
  templates. The job-template usage entry is blocking and non-navigable until spec 26.
- Drag-and-drop reorder. Up/down buttons are the reorder surface; they are keyboard- and test-friendly and avoid a
  new drag framework.
- A per-step cumulative charge in the sequence. The report exposes total charge before/after and per-application
  applied counts only; computing intermediate charges would duplicate the applier.
- A shared/global compiled-model LRU. The document keeps one compiled model for the current model hash.
- Persisting previews, reports, or effective counts.

### Why one reviewable change

The Core model and `ProjectEditor` operations (`AddDoping`, `UpdateDoping`, `RemoveDoping`, `ReorderDopings`) already
exist and are tested; the Step 10 `ILatticePreviewService`, `SupercellGenerator`, `DopingReport`, and
`JobCountPreview` already exist and are tested. 25B2 is therefore one document plus the thin seam that feeds its
preview. Splitting the editor from the preview would ship a half-working document and force a second review; splitting
the Packages seam from its only caller would add an untested public surface. The change stays reviewable because every
new behaviour crosses one of three seams: the `Doping` editor view model, the preview panel view model, or the
Packages `LatticePreviewHost`. The existing generator/compiler remains the single scientific path.

### Planned paths

- Core: none. The `Doping` record, `LatticeModelValidator`, and `ProjectEditor.Lattice` operations are unchanged.
- `src/dotnet/Mocassin.Packages/Jobs/LatticePreviewHost.cs` (new), `PublicAPI.Unshipped.txt`; ApiCompat baseline.
- `src/dotnet/Mocassin.Packages.Tests/Jobs/LatticePreviewHostTests.cs` (new).
- `src/dotnet/Mocassin.App.ViewModels/Editors/Lattice/` — `DopingEditorViewModel`, `DopingDetailViewModel`,
  `DopingEditorViewModelFactory`, `DopingEditorAuxiliaryViewModel`, `DopingSequenceViewModel`,
  `DopingSequenceRowViewModel`, `DopingPreviewViewModel`, `DopingPreviewRows`, `ILatticePreviewSource`,
  `LatticePreviewSource`, and the new `IProjectModelHasher`.
- `src/dotnet/Mocassin.App/Composition/ProjectModelHasher.cs` (new App-side adapter over `ProjectHasher.Compute`).
- `src/dotnet/Mocassin.App.ViewModels/Editors/ModelEditorDomains.cs` (constant/descriptor/`AllLattice`),
  `ModelObjectRef.cs` (use the constant), `Editors/ModelUsageIndex.cs` (doping navigable, template blocking),
  `Documents/DocumentKinds.cs` (`model.dopings`).
- `src/dotnet/Mocassin.App.Views/Editors/Lattice/DopingDetailView.axaml(.cs)` and
  `DopingEditorAuxiliaryView.axaml(.cs)` (new).
- `src/dotnet/Mocassin.App/Composition/AppServiceRegistration.cs` (model hasher, preview service, source, factory).
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/Doping*.cs` (new) plus the two updated 25B1 usage/navigation tests.
- `dev/docs/development/ui-architecture.md` (25B2 section and the 25B1 usage paragraph),
  `dev/docs/specifications/spec-25-model-editors-energy-lattice-simulations.md` (status), and `AGENTS.md`
  (current-state paragraph).

### Acceptance to be delivered here

1. The ceria-reduction doping is authored/edited/reordered and previewed at 10×10×10 and 1 % Ce; the preview is charge
   neutral and its applied counts match the shared generator.
2. A duplicate priority, out-of-range priority, unknown exchange, compensation-shape mismatch, wrong-sign dependent,
   or duplicate name is shown inline, disables Apply, and navigates from Problems.
3. A doping referenced by a job template cannot be deleted; the template is named in the deletion banner and the
   Core `JOB006` check agrees.
4. A model edit clears the compiled preview and marks it stale; a metadata edit or save does not. The preview button
   is disabled until "Compile to preview" succeeds.
5. A failed compile or preview shows diagnostics and clears every partial result.
6. The job-count summary reports the service's default/effective/total counts and never recomputes them.
7. Undo/redo is one entry per add, duplicate, update, reorder, and delete; selection stays by object id.
8. Read-only disables every edit path but leaves the advisory preview available.

## 2. Surface shape

### Document and descriptor

- New document kind `model.dopings` in `DocumentKinds`.
- New domain constant `ModelEditorDomains.Doping = "doping"` (the same string already used by the Core diagnostic
  path and `ModelObjectRef.Doping`).
- New descriptor `ModelEditorDomains.DopingsEditor`:
  - domain `doping`, title `Dopings`, object noun `doping`;
  - empty message: "No dopings yet — add one after an occupation exchange exists.";
  - master-detail shape (the default; no form document).
- Add the descriptor to `ModelEditorDomains.AllLattice` after the occupation-exchange descriptor. The existing
  `AllLattice` navigation provider, explorer root, and command registrar claim it automatically, so no new provider
  or registrar is registered. The command is `model.open.doping`; the explorer child key is `model.doping`.
- `ModelObjectRef.Doping` uses `ModelEditorDomains.Doping` instead of the literal `"doping"`.
- New factory `DopingEditorViewModelFactory : IModelEditorFactory`; registered in `AddMocassinModelEditors`.
  `DopingEditorViewModel(ProjectSession, IEditorPaneLayout, ILatticePreviewSource, IProjectModelHasher, TimeProvider,
  IUiDispatcher)` receives the preview source, model hasher, clock, and dispatcher;
  `DopingPreviewViewModel(Project, ILatticePreviewSource, IProjectModelHasher, TimeProvider, IUiDispatcher)`
  constructs the panel and its `PreviewScheduler`.

### Layout

The document is the shared master-detail surface. The table is the ordered list on the left; the detail is on the
right. The **doping sequence** and **doping preview** are one full-width auxiliary card above the master-detail grid,
rendered through the existing `Editor.AuxiliaryPanel` card. The auxiliary card does not change the
`layout.editorFraction` split.

```text
┌ Doping sequence (read-only, priority order) ──────────────────────────────┐
│ 0  Reduce ceria    Ce4+→Ce3+ Δq −1 e   O2−→VO Δq +2 e   ratio 0.5        │
│                    applied 40 primary / 20 dependent (effective 1.00 %)  │
│ 1  ...                                                                    │
└───────────────────────────────────────────────────────────────────────────┘
┌ Doping preview ───────────────────────────────────────────────────────────┐
│ Source template [— ▾]   Supercell A [10] B [10] C [10]                    │
│ Fractions: Reduce ceria [0.01]                                            │
│ [Compile to preview] [Preview] [Cancel]   Status: Compiled.               │
│ Diagnostics / warnings: ...                                               │
│ Applications: Doping | Priority | Requested fraction | Available |       │
│   Requested count | Applied primary | Applied dependent | Effective       │
│ Remaining populations: Ce: Ce4+ 3960, Ce3+ 40; O: O2− 7980, VO 20         │
│ Charge: before 0 e, after 0 e, neutral: yes                               │
│ Job count: Template [...] Simulation [...] Default 12 | Effective 6 |     │
│   Total 6                                                                 │
└───────────────────────────────────────────────────────────────────────────┘
┌ table ───────────────┬ detail ─────────────────────────────────────────────┐
│ Priority Name ...    │ Name, Priority, Primary exchange, Compensation,      │
│                      │ Dependent exchange, charge deltas, ratio, usage      │
└──────────────────────┴──────────────────────────────────────────────────────┘
```

The auxiliary card is shown when the project has at least one doping. In the empty state it is hidden unless Add
or Duplicate reported an error, in which case the existing `AuxiliaryPanel` string path shows the error (the same
pattern as the 25B1 exchange editor). Once a doping exists, the composite auxiliary view model is shown and surfaces
`LastEditError` at its top.

### Table

`DopingEditorViewModel` columns, in this order:

| Column | Content | Sortable |
| --- | --- | --- |
| Priority | `model.Priority` | no |
| Name | `model.Name` | no |
| Primary exchange | resolved exchange name or `—` | no |
| Dependent exchange | resolved name or `—` | no |
| Compensation | `On` / `Off` | no |
| Usage | number of job templates referencing the doping | no |
| Status | derived error/warning badge | no |

All columns set `IsSortable: false`. The doping list is an ordered list; its order is priority order, not a view
sort. Search and the severity filter still run over the projection. This removes the only way a view sort could
disagree with the priority order and the reorder commands.

`GetModels` returns `project.Dopings.OrderBy(Priority).ThenBy(Id)`; the `ThenBy(Id)` is a deterministic tie-break for
a loaded duplicate-priority snapshot. Rows are rebuilt after every accepted edit; selection is preserved by object id.

### Detail

`DopingDetailViewModel` is a local, uncommitted form until Apply:

- **Name**: text; inline `LAT011` for empty/whitespace/duplicate (case-insensitive) names.
- **Priority**: text; invariant integer parse; inline `LAT010` for a parse failure or a value outside 0..9999;
  inline `LAT006` for a value used by another doping.
- **Primary exchange**: searchable picker over all project occupation exchanges, sorted by name, with the derived
  charge delta in the display. A loaded unknown id is preserved as a raw value, the picker selection is blank, and
  the field shows `LAT007`. The picker is required.
- **Charge compensation**: check box. Toggling it off is an explicit action that sets the local dependent to null;
  toggling it on requires a dependent. A loaded `compensation=false` + dependent is preserved and shows `LAT008`
  until the user checks the box or clicks **Clear dependent**.
- **Dependent exchange**: searchable picker over all exchanges, enabled only when compensation is on. Inline
  `LAT007` for an unknown id, `LAT008` for shape mismatch, and `LAT009` for a zero delta or same-sign deltas.
- **Derived texts**: primary delta, dependent delta, required ratio, and job-template usage. The ratio is
  `-Δq_primary / Δq_dependent` (dependent per primary), displayed as "Dependent per primary: 0.5 (2 primary : 1
  dependent)". When compensation is off it reads "Not compensated (primary Δq …)"; when the pair is invalid it
  reads `—`.
- Apply assembles one `UpdateDoping`; Revert restores the raw ids and derived texts.

The detail is disabled when `CanEditForm` is false (read-only or removed). The preview is **not** part of the edit
form and stays available in a read-only session.

### Sequence visual

`DopingSequenceViewModel` is a read-only projection of the model plus the current preview report:

- one row per doping in priority order;
- priority, name, primary exchange and Δq, dependent exchange and Δq (or "none"), compensation on/off, required ratio;
- when a preview exists, the matching `DopingApplication`'s applied primary, applied dependent, and effective
  fraction. When no preview exists it reads "not previewed".

The sequence never computes a count or a charge. It maps `DopingId` to the report. The cumulative effect is shown by
the per-application applied counts plus the preview's final remaining populations and total charge. A per-step charge
is deliberately not shown (see §8).

### Preview panel

`DopingPreviewViewModel` is the auxiliary card's second section.

**Inputs**

- `Source template` picker: every `JobTemplate` in the project. Selecting one prefills A/B/C and the fractions from
  its first collection's first config (when present); the job-count simulation defaults to that collection's
  simulation. With no template, defaults are A/B/C = 10 and every fraction = 0.
- Supercell A/B/C text fields, invariant integers 1..256. Invalid fields show an inline error and disable Preview;
  the service still owns the total-position limit and its diagnostics.
- One fraction row per project doping in priority order: doping name and a text field, invariant finite double in
  [0,1]. Invalid rows show an inline error and disable Preview. Rows are reconciled by `DopingId` across model
  edits, so an unrelated edit does not discard the user's fractions.

**Actions and state**

- `Compile to preview` (`CompileCommand`): enabled when not busy. It validates + compiles through the shared
  compiler, stores the compiled handle, and then runs the preview when the inputs are valid; with invalid inputs it
  stops at the compiled state and the inline input error keeps Preview disabled. The label is "Recompile" when a
  current compiled model exists.
- `Preview` (`PreviewCommand`): enabled only when a current compiled model exists, the inputs are valid, and no
  compile/preview is running. It reruns the preview without recompiling.
- `Cancel` (`CancelCommand`): enabled while a compile or preview is running.
- Status text: `Not compiled — compile to preview.`, `Compiling…`, `Compiled.`, `Previewing…`,
  `Model changed — compile to preview again.`, `Compile failed.`, `Preview failed.`, `Cancelled.`.
- While no compiled model exists, `PreviewCommand` is disabled and the status says so. This is the disabled
  "compile to preview" state.

**Outputs**

- `LatticePreview.Request` echo (A/B/C) and `Dopings` echo; the table shows the requested fraction from the echo.
- `DopingReport.Applications` table: doping, priority, available primary, requested primary, applied primary,
  applied dependent, effective fraction.
- `RemainingPopulations`: site name, particle name, remaining count; drawn from the service, including a targeted
  site with an empty population.
- `DopingReport.TotalPositions`, `TotalChargeBefore`, `TotalChargeAfter`, `IsChargeNeutral`.
- Diagnostics: errors and warnings shown with code and message. Warnings include `JOB010`/`JOB011` (unattainable
  fraction) and `JOB016` (non-neutral uncompensated). The panel shows the service's diagnostics; it does not
  derive per-row flags from the counts.
- Job-count subsection: template picker (shared with the source template), simulation picker over the template's
  distinct collection simulation ids, and `DefaultJobCount | EffectiveJobCount | TotalJobs`. Its diagnostics are
  shown in that subsection. It is available without a compiled model because it never generates a lattice.

The panel exposes `Report` (the last successful `DopingReport`, or `null`) for the inspector and tests. It never
recomputes a count, a charge, a ratio, or a warning.

### Empty, read-only, selection, inspector, usage

- **Empty**: the shared table empty message; Add is enabled when editable. Add without an occupation exchange shows
  `LastEditError` in the auxiliary string card and changes nothing.
- **Read-only**: `Add`, `Remove`, `Duplicate`, `Move up/down`, and the detail Apply are disabled (Revert stays a local
  reset only); the preview compile/preview/cancel and the job-count summary remain enabled because they never change
  the project.
- **Selection**: preserved by doping id across update, reorder, undo, redo, and detail refresh. The open detail is
  not recreated for a same-id update; it refreshes its options and derived texts.
- **Inspector**: priority, primary exchange and Δq, dependent exchange and Δq or none, compensation and required
  ratio, job-template count, validation state, and the base dependent list.
- **Accessibility**: every interactive control has an `AutomationProperties.Name`; the table remains the single tab
  stop; the sequence and preview outputs are read-only text/items (no extra tab stops, no colour-only state).

## 3. Model operations and undo

No new Core operation is required. The editor calls the existing typed operations through `ProjectEditCoordinator`,
which remains the only write path and records one undo entry per accepted operation.

- **Add** (`AddDoping`): refuse with `LastEditError` when the project has no occupation exchange. Otherwise create
  a doping with the first exchange in model order, the next unused priority, a unique `Doping {n}` name, no
  dependent, and compensation off. Select the new id. One undo entry.
- **Duplicate** (`AddDoping`): copy primary, dependent, and compensation; new `DopingId`, unique `"{name} copy"`
  name, next unused priority. Select the copy. One undo entry.
- **Update** (`UpdateDoping`): one call for name, priority, primary, dependent, and compensation. The table re-sorts
  by priority only after the accepted edit; the selected id is preserved. The sequence follows the new priority
  order. One undo entry.
- **Reorder** (`ReorderDopings`): `MoveUpCommand`/`MoveDownCommand` build the full id list in the desired priority
  order and call `ReorderDopings`, which renumbers deterministically from zero. The command is disabled on the first
  row for up and the last row for down. One undo entry. The operation already rejects an incomplete, duplicate, or
  unknown id list; the UI passes every id exactly once.
- **Delete** (`RemoveDoping`): one call when the usage index has no blocking dependent. A doping referenced by a job
  template is blocked before Core and the template is shown; Core also rejects the dangling reference with `JOB006`,
  so the pre-check agrees with the model. One undo entry when allowed.
- **Priority rules**: unique and in 0..9999. Add/Duplicate choose `max + 1` when possible, otherwise the smallest
  unused priority; if all 10,000 are used, the add is refused. The detail pre-checks duplicate and range, and
  disables Apply; Core remains authoritative.
- **No silent re-sort**: the table is unsortable; its order is priority order. A priority edit moves the row only
  after the explicit Apply. Reorder compacts priorities, and the detail/sequence show the new values.

No `Doping` record, `ProjectEditor` signature, or `LatticeModelValidator` code changes.

## 4. Preview contract

### Packages seam

The preview service takes a `CompiledModel` and never compiles. `Mocassin.App.ViewModels` must not reference
`Mocassin.Compilation`, so a small additive Packages seam compiles and hides the handle:

```csharp
namespace Mocassin.Packages.Jobs;

public sealed record LatticePreviewCompilation(
    string? ModelSignature,
    string? ProjectModelHash,
    ImmutableArray<Diagnostic> Diagnostics)
{
    internal CompiledModel? Model { get; init; }
    public bool IsSuccess => Model is not null && ModelSignature is not null;
    public static LatticePreviewCompilation Failed(ImmutableArray<Diagnostic> diagnostics);
}

public sealed class LatticePreviewHost
{
    public LatticePreviewHost(ILatticePreviewService previewService);
    public LatticePreviewCompilation Compile(Project project, CancellationToken cancellationToken = default);
    public LatticePreview? TryCreatePreview(
        Project project,
        LatticePreviewCompilation compilation,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings,
        out ImmutableArray<Diagnostic> diagnostics);
    public JobCountPreview? TryCreateJobCountPreview(
        Project project,
        JobTemplate jobTemplate,
        SimulationId simulationId,
        out ImmutableArray<Diagnostic> diagnostics);
}
```

`Compile` is the only method that validates/compiles: `ProjectValidationService.Validate(project)`; on errors return
`Failed`; otherwise `new ModelCompiler().Compile(project, cancellationToken: ct)`; on failure return `Failed`; on
success return a `LatticePreviewCompilation` with the internal model, `ProjectHasher.Compute(project)`,
`result.Report.ModelSignature`, and diagnostics. This is the same validation + compiler sequence as the energy
compile preview; it adds no scientific logic.

`TryCreatePreview` calls exactly:

```csharp
previewService.TryCreatePreview(
    project, compilation.Model, request, dopings, out diagnostics);
```

It never compiles. It returns `null` plus the compilation diagnostics when the compilation is not successful. It
does not cache a compiled model; the app owns the per-document handle and the service owns its preview LRU.

`TryCreateJobCountPreview` calls exactly:

```csharp
previewService.TryCreateJobCountPreview(
    project, jobTemplate, simulationId, out diagnostics);
```

The app-internal preview seam is `ILatticePreviewSource` with the same three methods, implemented by
`LatticePreviewSource` over `LatticePreviewHost` and registered in `Mocassin.App`. It exists so the panel can be
tested with a fake source; the production adapter is a pass-through. The model hash is a **separate** app-local seam
that mirrors the energy panel's `IProjectDocumentHasher`:

```csharp
namespace Mocassin.App.ViewModels.Editors.Lattice;

internal interface IProjectModelHasher
{
    string ComputeModel(Project project);
}
```

`ProjectModelHasher` in `Mocassin.App/Composition` implements it with `ProjectHasher.Compute` and is registered beside
`ProjectDocumentHasher`. This is required because `AppBoundaryTests.TheViewModelSourcesDoNotHashProjects` scans
`Mocassin.App.ViewModels` for the literal `ProjectHasher` token and `GATE_TEST` runs it; the design must not put that
token in the view-model project. `LatticePreviewSource` stays a preview pass-through and does not hash.
`AppServiceRegistration` adds:

```csharp
services.AddSingleton<IProjectModelHasher, ProjectModelHasher>();
services.AddSingleton<ILatticePreviewService, LatticePreviewService>();
services.AddSingleton<LatticePreviewHost>();
services.AddSingleton<ILatticePreviewSource, LatticePreviewSource>();
```

**Public API decision — no ADR.** `LatticePreviewHost` and `LatticePreviewCompilation` are additive public types in
the preview Packages surface, and they wrap existing public behavior (validation, `ModelCompiler`,
`ILatticePreviewService`) without adding a file format, schema, dependency, or platform contract. ADR 0013 permits a
preview package to break with documentation, so the pair is reversible before a released major; the
`PublicAPI.Unshipped.txt` entries and the ApiCompat baseline refresh are the mechanical record. If the host later
becomes a released compatibility surface, a future ADR can record its support policy. No ADR is required for this
additive preview seam.

### Compiled-model state and staleness

`DopingPreviewViewModel` keeps one compiled handle and receives `IProjectModelHasher`:

- `currentHash = modelHasher.ComputeModel(project)` (the **model** hash, not the document hash; the interface keeps
  `ProjectHasher` out of `Mocassin.App.ViewModels`);
- `compiled: LatticePreviewCompilation?` and `compiledHash: string?`;
- `preview: LatticePreview?`.

`RefreshProject(project)` recomputes the model hash once and:

- if the hash is unchanged, keeps the compiled handle and preview; a metadata-only edit or a save therefore does
  not invalidate them;
- if the hash changed and a compiled handle exists, cancels the compile/preview, clears `compiled`, `compiledHash`,
  `preview`, every output collection, and sets `IsStale = true` with "Model changed — compile to preview again.";
- reconciles fraction rows, templates, and the selected template/simulation by id.

The service's preview LRU keys on the same `ProjectHasher.Compute` model hash, so an old preview can never be served
for an edited model. The document does not clear or duplicate the service LRU.

### Preview calls, cancellation, and debounce

- Compile is explicit and asynchronous: `Task.Run(() => source.Compile(snapshot, token), token)` with a per-panel
  `CancellationTokenSource`; a newer compile, a model edit, close, or Cancel cancels the previous request and a late
  result is discarded by a monotonically increasing version. On success the panel stores the handle and starts the
  preview; on failure it stores no handle and shows the diagnostics.
- A preview is atomic because `ILatticePreviewService.TryCreatePreview` takes no token. The panel runs it off the UI
  thread, increments a preview version, and discards a superseded result; Cancel invalidates the version and leaves
  no partial result.
- Input changes after a successful compile are debounced by the shared `PreviewScheduler` (250 ms,
  `TimeProvider`/`IUiDispatcher`). The explicit Preview button runs immediately and cancels the pending scheduled
  run. A compile in progress cancels the pending scheduled preview.
- A failed preview clears every output and shows diagnostics; a failure never leaves a previous report visible.

### No calculation in the UI

The panel's application rows, remaining populations, charge values, neutrality, warnings, and job counts are direct
projections of `LatticePreview`/`DopingReport`/`JobCountPreview`. The sequence's applied counts are a lookup by
`DopingId` in `DopingReport.Applications`. The only derived text is the compensation ratio from the two authored
exchange deltas (the same deltas `LAT009` uses); it is a display, not a count. The UI never calls `SupercellGenerator`,
`DopingApplier`, or `JobTemplateExpander`, and never computes `floor(fraction × available)`.

## 5. Validation and diagnostics

No new diagnostic code and no new Core validation implementation. `LatticeModelValidator` already emits
`LAT006`–`LAT011` with the `doping` domain and properties `name`, `priority`, `primaryExchangeId`, and
`dependentExchangeId`; the Core tests already cover each code. `ProjectValidator`/`JobTemplateValidator` already
emits `JOB006` for a dangling doping reference. The UI pre-checks mirror Core so the form does not round-trip an
obviously invalid candidate; Core remains authoritative.

| Code | UI trigger | Inline location | Apply | Problems/navigation |
| --- | --- | --- | --- | --- |
| `LAT006` | priority equals another doping | priority | disabled | `doping`/`priority` → priority field |
| `LAT007` | primary or dependent id is not an exchange | the picker field | disabled | `primaryExchangeId`/`dependentExchangeId` |
| `LAT008` | compensation and dependent disagree | dependent/checkbox | disabled | `dependentExchangeId` |
| `LAT009` | compensation on with a zero or same-sign delta | dependent | disabled | `dependentExchangeId` |
| `LAT010` | priority is not an integer or outside 0..9999 | priority | disabled | `priority` |
| `LAT011` | empty/whitespace or duplicate name (case-insensitive) | name | disabled | `name` |

Preview diagnostics are panel-local and are not injected into the Problems channel; they are not project-validation
diagnostics. They are shown with their code, severity, and message. `JOB005`/`JOB006`/`JOB004`/`JOB012` are errors
with no report; `JOB010`/`JOB011`/`JOB016` are warnings on a successful report. The panel shows the exact service
diagnostics; it does not reconstruct a per-row warning from the counts. `JOB002`/`JOB008` from the job-count call
appear in the job-count subsection.

The compiled-model staleness banner is the panel status. A model edit clears the preview and shows "Model changed —
compile to preview again."; the Problems channel still shows any `LAT` errors. A compile with validation errors
shows those diagnostics and keeps Preview disabled; a preview failure shows its diagnostics and no report. The
stale banner never labels an old report as current.

## 6. Usage and inspector

`ModelUsageIndex` changes two existing flags:

- the occupation-exchange → doping entry becomes **navigable** (the doping editor now exists); it remains blocking,
  so an exchange referenced by a doping still cannot be deleted;
- the doping → job-template entry becomes **blocking** and stays **non-navigable**. Core already rejects the
  dangling reference with `JOB006`; the flipped flag makes the UI pre-check agree and names the template in the
  deletion banner. Spec 26 may add navigation and a cascade/repair when template editing exists.

**Temporary dead end (explicit).** A doping referenced by a job template is undeletable from the 25B2 GUI until
spec 26 adds template editing/repair. This is deliberate: the alternatives are a silent dangling reference or a 25B2
template cascade that would exceed this slice. The banner names the blocking template, so the user sees why; removing
the reference currently requires a future template editor (or a manual project edit outside this UI), not a 25B2
action. Spec 26 must add the repair/cascade.

The direct doping → exchange relationship is outbound, not a dependent; the detail shows it, and the exchange's
usage list already names the doping. The doping's usage column and detail count job templates. The inspector shows
the required ratio and the template names. "Show usages" on a doping lists the templates; the "Go" action is
disabled because the entry is non-navigable.

The 25B1 tests that pin the old flags change with this behaviour:
`LatticeUsageIndexTests.DopingUsageIsNonNavigableUntilTheDopingEditorExists` becomes a navigable assertion, and
`LatticeUsageIndexTests.JobTemplateUsageIsNonBlocking` becomes a blocking/non-navigable assertion. The 25B1
acceptance that a referenced exchange delete is blocked by a doping is unchanged.

## 7. Tests and acceptance

### Seams

- **Editor seam**: `DopingEditorViewModel` + `DopingDetailViewModel` through a `ProjectSession`; one `ProjectEditCoordinator`.
- **Preview seam**: `DopingPreviewViewModel` + `ILatticePreviewSource`; a fake source for failure/debounce/cache
  tests and the real `LatticePreviewHost` for acceptance.
- **Packages seam**: `LatticePreviewHost` over the real `LatticePreviewService`/`ModelCompiler`.
- **Shell seam**: `AppHost` for the descriptor, explorer root, command, and navigation tests.

### New and changed test files

- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingEditorTests.cs`
  - `AddCreatesADopingAtTheNextPriorityAndSelectsItAsOneUndoEntry`
  - `AddRefusesWithoutAnOccupationExchangeAndLeavesTheUndoStackUnchanged`
  - `DuplicateCopiesTheModelWithANewIdentityUniqueNameAndNextPriorityAsOneUndoEntry` (asserts the undo stack grows
    by one and undo removes exactly the copy)
  - `ApplyEditsNamePriorityPrimaryDependentAndCompensationAsOneUndoEntry`
  - `PriorityChangeReordersOnlyAfterApplyAndPreservesSelection`
  - `MoveUpAndMoveDownRenumberPrioritiesAsOneUndoEntryAndPreserveSelection`
  - `SequenceListsDopingsInPriorityOrderWithTheRequiredCompensationRatio`
  - `DeleteOfAnUnreferencedDopingIsOneUndoEntry`
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingEditorGuardTests.cs`
  - `DuplicatePriorityShowsLat006AndCannotReachTheCoordinator`
  - `PriorityOutsideZeroTo9999ShowsLat010AndDisablesApply`
  - `CompensationWithoutADependentShowsLat008AndDisablesApply`
  - `DependentWithCompensationOffIsClearedByTheToggleAndSavedAsNull`
  - `LoadedDependentWithCompensationOffShowsLat008UntilCleared`
  - `ZeroOrSameSignDependentDeltaShowsLat009AndDisablesApply`
  - `UnknownExchangeIdKeepsItsRawValueAndShowsLat007`
  - `AddAndDuplicateRefuseWhenAllTenThousandPrioritiesAreUsed` (a saturated snapshot built with `WithDopings`;
    asserts `LastEditError`, no new doping, and an unchanged undo stack)
  - `DopingDeleteIsBlockedByAJobTemplateAndNamesIt`
  - `DopingDeletePreCheckAgreesWithCoreJob006`
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingDiagnosticEvidenceTests.cs`
  - `Lat006DuplicatePriorityFocusesThePriorityField`
  - `Lat007UnknownPrimaryFocusesThePrimaryPicker`
  - `Lat007UnknownDependentFocusesTheDependentPicker`
  - `Lat008ShapeFocusesTheDependentPicker`
  - `Lat009ChargeFocusesTheDependentPicker`
  - `Lat010RangeFocusesThePriorityField`
  - `Lat011NameFocusesTheNameField`
  - `DopingDiagnosticSummaryCountsEveryLoadedLatDiagnostic`.
  Each focus case asserts the loaded inline field, the `DiagnosticSummary` `Path.Property`, and
  `TryNavigate(..., FocusProperty)` raising the named field, not only the class-level summary.
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingUndoTests.cs`
  - `AddEditReorderDuplicateRemoveUndoRedoKeepOneEntryEach`
  - `EditingPreservesSelectionAndOpenDetail`
  - `UndoRedoRestoresPriorityOrderAndSelection`
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingReadOnlyTests.cs`
  - `ReadOnlySessionDisablesEveryDopingEditPathButKeepsThePreviewAvailable`
  - `ForcedApplyReturnsReadOnlyAndLeavesUndoUntouched`
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingPreviewTests.cs`
  - `CompileToPreviewShowsRequestedAppliedDependentPopulationsAndCharge`
  - `CompileToPreviewShowsAnUnattainableFractionWarningFromTheService`
  - `PreviewFailureShowsDiagnosticsAndClearsEveryPartialResult`
  - `CompileFailureShowsDiagnosticsAndKeepsPreviewDisabled`
  - `ModelEditClearsAndMarksTheCompiledPreviewStale`
  - `MetadataEditAndSaveDoNotInvalidateTheCompiledModel`
  - `SameModelAndInputsReuseTheCompiledModelAndServicePreview`
  - `InputChangeIsDebouncedAndSupersedesTheEarlierPreview`
  - `PreviewNeverRunsWithoutACompiledModel`
  - `JobCountPreviewMatchesTheRealServiceForTheSampleTemplate`
  - `JobCountPreviewDisplaysTheFakeSourceCountsWithoutRecomputing`
  - `JobCountPreviewFailureShowsDiagnosticsAndNoCounts`
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingPreviewAcceptanceTests.cs`
  - `CeriaReductionDopingIsChargeNeutralAtOnePercentInTenCubed`
  - `ReducedAppliedCountMatchesTheSharedGeneratorNotFloor`
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingEditorRefreshTests.cs`
  - `ExchangeRenameRefreshesTheOpenDopingPickers`
  - `LoadedUnknownExchangeIdKeepsItsRawValueWhenThePickerRefreshes`
  - `SavedDoesNotRebuildAndKeepsTheCompiledPreview`
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingUsageIndexTests.cs`
  - `ExchangeDopingUsageIsNavigableToTheDopingEditor`
  - `JobTemplateUsageBlocksDopingDeleteAndRemainsNonNavigable`
  - `DopingInspectorShowsTheRequiredRatioAndJobTemplateCount`
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingNavigationTests.cs`
  - `LatticeDopingDomainOpensSelectsAndFocusesPriority`
  - `LatticeDopingDomainFocusesNamePriorityPrimaryAndDependent` (property theory over the four `ModelPath`
    properties)
  - `StaleDopingIdReturnsNull`
  - `ExchangeUsageNavigatesToTheDopingEditor`
- `src/dotnet/Mocassin.App.Tests/Editors/Lattice/DopingAccessibilityTests.cs`
  - `EveryInteractiveControlHasAnAutomationName`
  - `DopingTableIsASingleTabStop`
  - `SequenceAndPreviewHaveTextAlternatives`
- `src/dotnet/Mocassin.Packages.Tests/Jobs/LatticePreviewHostTests.cs`
  - `CompileReturnsTheSharedSignatureAndAnOpaqueModelForAValidProject`
  - `CompileReturnsValidationDiagnosticsAndNoModelForAnInvalidProject`
  - `FailedCompilationCannotCreateAPreview`
  - `TryCreatePreviewDelegatesToTheSharedServiceAndEchoesTheRequest`
  - `TryCreateJobCountPreviewDelegatesToTheSharedService`
- Existing `src/dotnet/Mocassin.Architecture.Tests/AppBoundaryChecks/AppBoundaryTests.cs`
  - `TheViewModelSourcesDoNotHashProjects` stays green: the new model-hash seam is an app-local interface, and the
    `ProjectHasher` token lives only in the `Mocassin.App` adapter.
- Update the existing `LatticeUsageIndexTests` and `LatticeNavigationTests` for the changed flags and the new domain.

### Focused commands

```sh
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~DopingEditorTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~DopingEditorGuardTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~DopingDiagnosticEvidenceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~DopingUndoTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~DopingReadOnlyTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~DopingPreviewTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~DopingPreviewAcceptanceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~DopingEditorRefreshTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~DopingUsageIndexTests|FullyQualifiedName~DopingNavigationTests|FullyQualifiedName~DopingAccessibilityTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~LatticeUsageIndexTests|FullyQualifiedName~LatticeNavigationTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~LatticePreviewHostTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~LatticePreviewServiceTests"
dotnet test src/dotnet/Mocassin.Architecture.Tests/Mocassin.Architecture.Tests.csproj -c Release --filter "FullyQualifiedName~TheViewModelSourcesDoNotHashProjects"
./tools/verify.sh docs --require
```

The final implementation freeze runs the focused files while iterating, then `./tools/verify.sh all --require`
exactly once at the freeze after merging current `main`.

### Acceptance literals

For `samples/lattice/ceria-reduction.mocprj` at 10×10×10 with the Reduce ceria fraction 0.01:

- `TotalPositions = 36000`;
- Ce primary available 4,000, requested 40, applied 40, effective 0.01;
- oxygen-vacancy dependent applied 20;
- `TotalChargeBefore = 0`, `TotalChargeAfter = 0`, `IsChargeNeutral = true`;
- remaining Ce: Ce4+ 3,960, Ce3+ 40; remaining O: O2− 7,980, VO 20;
- the report's `ToDopingInfo()` equals the direct `ILatticePreviewService`/`SupercellGenerator` report.

For the shared-service guard, use 10×10×10 and fraction 0.00075: `floor(0.00075 × 4000) = 3`, the compensation
search reduces to applied 2 primary / 1 dependent, effective 0.0005, and `JOB011` is emitted. The panel must show
requested 3 / applied 2; a UI that computed the floor would show applied 3 and fail the test.

For `samples/jobs/ceria-temperature-sweep.mocprj`, the template's collections are 2 configs × 2 jobs and 2 configs ×
1 job for the same simulation, so the job-count preview is `DefaultJobCount = 12`, `EffectiveJobCount = 6`,
`TotalJobs = 6`.

### Guard and shared-service evidence (must fail if removed)

- `DopingDeleteIsBlockedByAJobTemplateAndNamesIt` fails if the `ModelUsageIndex` job-template entry is changed back
  to non-blocking; the test asserts no `EditRejected`, the template name in the banner, and an unchanged undo stack.
- `DuplicatePriorityShowsLat006AndCannotReachTheCoordinator` fails if the inline duplicate-priority guard is removed;
  the test asserts Apply is disabled and the coordinator sees no rejection.
- `ReducedAppliedCountMatchesTheSharedGeneratorNotFloor` fails if the panel computes counts instead of projecting the
  shared report.
- `JobCountPreviewDisplaysTheFakeSourceCountsWithoutRecomputing` uses a fake source returning 7/3/9 while the selected
  sample template would yield 12/6/6; it fails if the panel recomputes instead of displaying the source's
  `JobCountPreview`.
- `TheViewModelSourcesDoNotHashProjects` fails if the model-hash seam is implemented in `Mocassin.App.ViewModels`
  instead of the `Mocassin.App` adapter; the staleness tests above then prove the injected hasher still works.

## 8. Non-goals and risks

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Preview diverges from build | Builder | One `ILatticePreviewService`/`SupercellGenerator`; the panel only projects the report; the reduced-applied acceptance compares the panel to the service; no UI count logic. |
| Preview/compile expensive | Builder | Explicit compile, 250 ms debounce, cooperative cancellation, one-entry compiled cache, service LRU; a compile is never automatic. |
| Priority reorder surprises | Builder | Unsortable priority-ordered table, up/down with deterministic renumber, one undo, selection by id, no silent re-sort. |
| Compiled cache stale | Builder | Model-hash key, clear on change, stale banner, service LRU keyed by the same model hash plus request/doping/provenance. |
| Compensation math duplicated | Builder | The detail only displays the ratio from authored deltas; integer realizability and applied counts come only from the service report; `LAT009` stays in Core. |
| Delete leaves dangling references | Builder | UI pre-check blocks on job templates and names them; Core `JOB006` independently rejects the dangling reference; no cascade until spec 26. Accepted temporary dead end: a referenced doping is undeletable from the 25B2 GUI until spec 26 adds template repair. |
| New public API grows the Packages surface | Builder / Reviewer | Only `LatticePreviewCompilation` and `LatticePreviewHost`; no Compilation or `ProjectHasher` token in ViewModels; PublicAPI and ApiCompat baseline updated; no ADR because the additive preview types are reversible under ADR 0013's preview-package rule, with the baseline refresh as the record. |
| Model hash computed in the view-model layer | Builder | `IProjectModelHasher` interface in ViewModels with the `ProjectHasher` call only in the `Mocassin.App` adapter; `AppBoundaryTests.TheViewModelSourcesDoNotHashProjects` runs in `GATE_TEST`. |
| Dense preview harms accessibility | Builder | Named controls, read-only text sequence/outputs, no colour-only status, single-tab-stop table. |
| Large remaining populations | Builder | Read-only scrollable text/items, not a grid; no virtualization requirement until the real model sizes are measured. |

**Deferred acceptance:** simulation creation/settings/transition assignment and the simulation preview (25C);
parameterization/job-template/build editors, template navigation, and a doping-delete template cascade/repair
(spec 26); 3D "show in 3D" (spec 27); solver execution and package writing (spec 19); drag-and-drop reorder; a
per-step cumulative charge; a global compiled-model LRU; persisted previews.

## 9. Settled decisions and review resolutions

1. **Packages seam.** `LatticePreviewHost` + `LatticePreviewCompilation` is the minimal way to keep `CompiledModel`
   out of `Mocassin.App.ViewModels`; the preview service keeps its "never compiles" contract.
2. **Model-hash seam (B-1).** The staleness key is the model hash, but it is computed only through the app-local
   `IProjectModelHasher` interface; `ProjectModelHasher` in `Mocassin.App` calls `ProjectHasher.Compute`.
   `TheViewModelSourcesDoNotHashProjects` proves no `ProjectHasher` token is in `Mocassin.App.ViewModels`, and the
   two staleness tests prove the injected hasher keeps metadata/save non-invalidating and model-edit clearing.
3. **Blocking job-template usage.** Blocking and non-navigable is correct because Core already rejects the dangling
   reference with `JOB006` and the 25B2 UI cannot repair a template. The temporary dead end (a referenced doping is
   undeletable until spec 26) is accepted and stated in §6 and §8.
4. **Job-count evidence (M-1).** The fake-source test with 7/3/9 is the no-recompute evidence; the real-service test
   with 12/6/6 proves integration and agrees with `LatticePreviewServiceTests`.
5. **Sequence charge.** The sequence shows applied counts and the final charge, not a per-step cumulative charge;
   `DopingReport` does not expose one and recomputing would duplicate the applier.
6. **Public API reversibility.** No ADR: the two additive preview types are reversible under ADR 0013's
   preview-package rule, and the `PublicAPI.Unshipped.txt` plus ApiCompat baseline refresh is the record. If the
   host becomes a released compatibility surface, a later ADR records its support policy.
