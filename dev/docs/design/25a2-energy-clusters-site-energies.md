# 25A2 — Energy clusters, site energies, and the full cost/compile preview

- **Status:** design freeze; working design artifact, deleted before merge
- **Change:** `change/25a2-energy-clusters-site-energies`
- **Base:** `c436dc9` (main, including 25A1)
- **Parent design:** `f752e23` (`dev/docs/design/25a-energy-editor.md`, 25A2 section, deleted at the 25A1 tip)
- **Prior slice:** 25A1 completion freeze `093420e`; its completion review is the 25A1 working review
- **Extras:** `design-review` only; no completion review exists for this design-only commit
- **Working review:** `.tmp/reviews/25a2-energy-clusters-site-energies.md`; no committed review record

This note is the design for 25A2 only. It adds no production code, tests, ADR, or review record. It records the
contracts, the evidence, and the small number of questions the owner still has to settle before implementation.

## 1. Scope and slice plan

### 1.1 What 25A2 delivers

25A2 completes the energy editor with:

- the **clusters** master-detail document: table, add form, ordered 2–8 offsets, fractional/site picker entry,
  resolved geometry, duplicate/centre-equivalent/filtered status, 2D mini preview, permutation preview,
  identity/name, and informational parameterization-template usage;
- the **site-energy** form document: the shared matrix control with an optional edit handler, all reference-site
  rows, union-of-used-particle columns, valid/invalid cells, 50-row paging and site filter, row/column zero,
  rectangular TSV copy/paste, rectangular display-name CSV replace-all, invalid-entry card, and
  non-zero/unstable-barrier highlighting;
- the **shared matrix control** (`MatrixViewModel`/`MatrixControl`) with an optional edit handler; the 24B
  read-only previews use the same control with no handler;
- the **full cost panel**: the existing advisory counts plus an explicit compiled panel over the new Packages
  service, with a completed-result cache, per-document CTS, stale clearing, and cancellation;
- the new **Symmetry cluster geometry preview** and the new **Packages compile preview**;
- navigation, Problems, inspector, and usage-index integration for clusters and site energies;
- the app-local text-file and clipboard-read boundary methods used by CSV and paste;
- tests, screenshots, and the documentation listed in §1.4.

### 1.2 Out of scope

- 25B lattice default building block, exchanges, dopings, doping preview, and job-count summary.
- 25C simulations, KMC/MMC settings, transition assignment, and simulation preview.
- Parameterization-template editing, rebase, job templates, and build UI (spec 26). 25A2 shows template usage as
  information; it does not edit or navigate a template.
- 3D rendering and `Show in 3D` (spec 27). The cluster preview is 2D.
- Step 18 `.mcs` writer/reader, Step 19 CLI/HPC, solver, package, project-schema, diagnostic-code, manifest, or
  CLI changes.
- Any new package, third-party grid, `Avalonia.Controls.DataGrid`, `TreeDataGrid` Pro, or control dependency.
- Any scientific correction. Counts come from the shared spec-05/08 kernels; the editors do not re-derive them.

### 1.3 Slice plan and 25A3 fallback

The owner-approved plan keeps 25A2 as the rest of the energy editor. The implementation order in §12 is deliberate:
the two library seams and their acceptance tests land first, then the cluster editor, then the matrix/CSV, then
the compile panel, then the cross-editor integration. This gives the reviewer a narrow first diff if the change
must be split.

The owner-accepted 25A3 fallback is at the matrix control:

| Sub-slice | Scope | Acceptance |
| --- | --- | --- |
| **25A2** (full) | clusters, site energies, cost/compile preview, matrix/CSV, usage/navigation/inspector | spec-25 Clusters/Site-energies/Cost-preview rows; preview-vs-compiler; undo/read-only/refresh; screenshots |
| **25A3** (split fallback per §1.3) | site energies, matrix/CSV, site-energy usage/navigation | site-energy matrix/CSV acceptance; 24B read-only matrix integration |

The first row is the default; the second row is the fallback. When the split is taken, the first row is read as the
reduced 25A2 described below: 25A2 keeps clusters, the cluster geometry preview, the full cost/compile preview,
cluster usage/navigation/inspector, and the `SiteProjection` extraction. 25A3 takes the shared matrix control, the
matrix tests, TSV/CSV, site-energy navigation/usage/inspector, and the 24B read-only matrix fixture. The library
seams and the cost panel do not change between the two plans. No contract depends on which plan is taken.

The design note covers the full 25A2. The split is a delivery decision, not a scope reduction.

**Delivery trigger.** After the first implementation diff (the two library seams plus the framework/boundary
changes), the lead and the design reviewer decide from measured size. If the remaining work would exceed 50 changed
non-baseline paths or 3,000 added non-baseline lines, or if the matrix/CSV evidence cannot be reviewed together with
the cluster/compile evidence, take the 25A3 split. Either role may invoke the fallback; no contract changes.
Screenshot binaries and generated files are excluded from the count.

### 1.4 Normative pages updated by the implementation

- `dev/docs/development/ui-architecture.md`: the cluster and site-energy documents, the matrix control, the
  preview panel/controller, the usage/navigation additions, and the cluster geometry service.
- `dev/docs/development/ui-interaction-contract.md` §8: the editable matrix exception, the roving active cell,
  `Enter`/`Escape` cell editing, the matrix nested-editor scope, and the 24B read-only mode.
- `dev/docs/development/ui-visual-contract.md`: record the matrix cell states (normal, non-zero, unstable
  barrier, invalid, disabled, selected), the active-cell ring, and the read-only mini-preview/ring role; reuse the
  existing tokens, 4 px card rhythm, and focus-ring rules.
- `dev/docs/development/compilation-pipeline.md`: add one sentence that the energy compile preview runs the same
  validation and `ModelCompiler` and adds no compilation stage.
- `dev/docs/specifications/spec-25-model-editors-energy-lattice-simulations.md`: no further amendment is expected.
  25A1 already landed the owner-approved form/matrix wording. The estimated-rule-count deferral is a display
  decision recorded here and in the user guide, not a new spec contract.
- `dev/docs/specifications/spec-24b-model-editors-transitions.md` §4: no further amendment is expected; 25A1 landed
  the owner-approved read-only/optional-edit-handler wording.
- `docs/user-guide/energy.md`: author the cluster editor, site-energy matrix, TSV/CSV, and the advisory/compiled
  panel from the GUI.
- `docs/reference/energy.md`: the matrix/CSV input shape and the preview/compile-preview outputs.
- `docs/tutorials/ceria-model.md`: the ceria stable/unstable environments, `Oxygen migration edge` cluster, and
  sparse site energies.
- `docs/reference/diagnostics.md` only if a navigation anchor is missing; no new code is expected.
- `AGENTS.md` §1 and `dev/docs/specifications/README.md` at the completion of the 25A2 slice; do not claim the full
  spec 25.

No ADR is required. The two additive public library surfaces and the matrix/control shape are reversible and are
recorded here and in the development pages; no scientific convention, file format, or irreversible public contract
changes.

## 2. Settled decisions

The 25A umbrella decisions D-1–D-26 remain in force. This section records the 25A2-specific decisions and the
places where the merged 25A1 code differs from the umbrella text.

| # | Decision |
| --- | --- |
| D-27 | **The 25A1 shell signature is authoritative.** `IEnergyGeometryPreviewService.TryCreateShell(ModelDefinition, CellSiteId, out diagnostics)` has no cell counts; 25A1 removed them because they were unused. The 25A2 cluster methods also take no cell counts. The shell and cluster previews are the canonical P1 unit-cell data. Do not reintroduce an unused public parameter. |
| D-28 | **The cluster preview returns a status for every offset.** `ClusterGeometryPointStatus` plus independent `IsFiltered`/`IsDuplicate`/`IsCentreEquivalent` flags let the detail mark the exact row. The preview service and `EnergyGeometryValidator` share one internal `ClusterGeometryClassifier`; the status order and diagnostic codes are the spec-05 order. |
| D-29 | **The site-energy matrix is a staged form.** Every cell edit, zero-row/zero-column action, paste, and CSV import changes form state only. One Apply commits all changed sites as one `BulkEditComposer` fold and one undo entry. An empty change set is an accepted no-change with no event, no undo entry, and a "No changes." status. |
| D-30 | **Matrix columns are the union of used particles.** Columns are the distinct particles referenced by any site's particle set or any existing site-energy entry, in canonical particle order: authored particles ascending by `ParticleId`, implicit void last. A void column appears when a set contains the implicit void or an entry references it; the implicit void is normally not in an authored set, so it is absent unless a loaded entry uses it. |
| D-31 | **CSV uses display names; duplicate display names are rejected.** Site and particle names are unique in a valid project (the Core validators reject duplicates); a loaded invalid project with duplicate names is rejected with the validator's name error rather than guessed. Cluster names are non-unique: two clusters may share a display name and the `ClusterId` is the identity. The owner confirmed this reading on 2026-12-08; no Core cluster-name rule or diagnostic is added. |
| D-32 | **Parameterization-template usage is non-blocking and non-navigable.** `ModelUsageEntry` gains `IsBlocking` and `IsNavigable`; the new `ModelUsageKind.ParameterizationTemplate` entries set both false. The usage list still shows them; the "Go" command is disabled with "Template editor arrives in spec 26." Deleting a cluster/site energy is not blocked by template usage. |
| D-33 | **All energy Apply paths use the shared geometry validator; site-energy warnings are not errors.** The candidate model is checked with `EnergyGeometryValidator` synchronously in addition to the coordinator's Core validator. A site-energy Apply blocks only on `ENM014`/`ENM015` and other Core errors; loaded `ENM016` warnings do not block and are preserved unless the user clears them. An unrelated geometry error blocks Apply and is shown in the summary. This is the 25A1-consistent reading of D-18 and the parent 25A design §7.5/§7.6. |
| D-34 | **The compile preview is per-panel CTS plus a completed-result LRU.** Each energy document owns its request CTS/task. The singleton `EnergyPreviewController` stores up to four completed `EnergyCompilePreview` values keyed by `ProjectHasher.ComputeDocument` and owns no CTS or in-flight task. A same-panel new request cancels the previous request; a late cancellation cannot clear the new result. |
| D-35 | **Advisory is automatic; compiled is explicit.** The advisory panel remains debounced at 250 ms and recomputes automatically. The compiled panel runs only on "Compile preview". `Edited`, `Undo`, `Redo`, and `Replaced` refresh the document hash and clear a stale compiled result; `Saved` does not. |
| D-36 | **No new dependency.** The matrix and mini preview are first-party Avalonia compositions; CSV/TSV use the existing app-local text boundaries; no data grid, third-party control, or new package is introduced. |

## 3. Architecture and file layout

### 3.1 Documents, descriptors, and navigation

| Descriptor | Domain | Document kind | Shape | Title | Object noun |
| --- | --- | --- | --- | --- | --- |
| `EnergyStableEditor` | `stableEnvironment` | `model.energyStable` | Form | Stable environment | stable environment |
| `EnergyUnstableEditor` | `unstableEnvironment` | `model.energyUnstable` | Master-detail | Unstable environments | custom environment |
| `EnergyClustersEditor` | `cluster` | `model.energyClusters` | Master-detail | Clusters | cluster |
| `EnergySiteEnergiesEditor` | `siteEnergySet` | `model.energySiteEnergies` | Form | Site energies | site-energy set |

- `ModelEditorDomains.AllEnergy` is ordered stable, unstable, clusters, site energies, matching spec 25 and the
  explorer. `All` remains the lookup concatenation.
- `ModelEditorDomains` gains `Cluster`, `SiteEnergySet`, and `SiteEnergyEntry` constants. `Cluster` and
  `SiteEnergySet` are descriptor domains; `SiteEnergyEntry` is a diagnostic/usage path domain that resolves to the
  site-energy descriptor.
- `DocumentKinds` gains `ModelEnergyClusters` and `ModelEnergySiteEnergies`.
- `ModelEditorDocumentViewModelFactory` creates the cluster document with the shared master-detail document and
  the site-energy document with `EnergySiteEnergiesEditorDocumentViewModel`.
- `EnergyModelEditorNavigationTargetProvider` claims the six domains:
  - `stableEnvironment` → stable document;
  - `unstableEnvironment` → unstable document;
  - `interactionFilter` → stable or unstable document by the environment site, as in 25A1;
  - `cluster` → cluster document, select the cluster id, focus the property;
  - `siteEnergySet` → site-energy document, select the site row/page/filter, focus the matrix;
  - `siteEnergyEntry` → site-energy document, set the particle column, select the first matching row, focus the
    matrix cell.
- Stale ids return `null`; the shell reports the existing stale-target notice. `ProjectScopeId` stays `null` for
  this provider, like 25A1.
- The site-energy form's `TryNavigate` is virtual/base-compatible: `siteEnergySet` uses the path object id as the
  site id; `siteEnergyEntry` uses the path object id as the particle id. The path has no site index for an entry;
  the message names the site when the validator carries it, and the editor marks the exact cell. This is the same
  path-granularity limitation 24B recorded.

### 3.2 File and class map

**Symmetry**

- `Mocassin.Symmetry/Energy/ClusterGeometryPreview.cs`: `ClusterGeometryPointStatus`,
  `ClusterGeometryPoint`, `ClusterGeometryPreview`.
- `Mocassin.Symmetry/Energy/ClusterGeometryClassifier.cs` (internal): the one offset-resolution, cutoff,
  filter, duplicate, and centre-equivalent rule; used by both the validator and the preview service.
- `Mocassin.Symmetry/Energy/IEnergyGeometryPreviewService.cs`: add `TryPreviewCluster` and `TryPreviewOffsets`.
- `Mocassin.Symmetry/Energy/EnergyGeometryPreviewService.cs`: implement the cluster methods and delegate the
  classification.
- `Mocassin.Symmetry/Energy/EnergyGeometryValidator.cs`: replace the inline cluster classification with the shared
  classifier; diagnostics remain identical.
- `Mocassin.Symmetry/PublicAPI.Unshipped.txt`: the new public types/members.

**Packages**

- `Mocassin.Packages/Energy/EnergyCompilePreview.cs`: the public DTO.
- `Mocassin.Packages/Energy/EnergyCompilePreviewService.cs`: the public concrete service.
- `Mocassin.Packages/Energy/Internal/CompilePreviewRunner.cs`: internal validate + compile + map.
- `Mocassin.Packages/PublicAPI.Unshipped.txt`: the new public types/members.

**App view models**

- `Editors/Energy/EnergyClustersEditorViewModel.cs`, `EnergyClustersEditorViewModelFactory.cs`.
- `Editors/Energy/ClusterDetailViewModel.cs`, `ClusterOffsetRowViewModel.cs`.
- `Editors/Energy/ClusterMiniPreviewViewModel.cs`, `ClusterMiniPreviewPointViewModel.cs`.
- `Editors/Energy/EnergySiteEnergiesEditorViewModel.cs`, `EnergySiteEnergiesEditorViewModelFactory.cs`.
- `Editors/Energy/SiteEnergyFormViewModel.cs`, `SiteEnergyMatrixViewModel.cs`, `SiteEnergyMatrixCsv.cs`,
  `SiteEnergyMatrixCsvResult.cs`, `SiteEnergyInvalidEntryViewModel.cs`.
- `Editors/Energy/EnergyPreviewPanelViewModel.cs`, `EnergyCompilePreviewViewModel.cs`,
  `EnergyPreviewController.cs`, `IEnergyCompilePreviewSource.cs`, `EnergyCompilePreviewSource.cs`.
- `Editors/Matrix/MatrixCellState.cs`, `MatrixCellViewModel.cs`, `MatrixRowViewModel.cs`,
  `MatrixViewModel.cs`, `IMatrixEditHandler.cs`.
- `Editors/Sites/SiteProjection.cs` (extracted from `CellSiteDetailViewModel.Preview.cs`).
- `Editors/Usage/ModelUsageKind.cs` gains `ParameterizationTemplate`; `ModelUsageEntry` gains
  `IsBlocking`/`IsNavigable`; `ModelObjectRef` gains the stable energy/template refs.
- `Editors/Energy/EnergyModelEditorNavigationTargetProvider.cs` gains the cluster/site-energy mapping;
  `ModelEditorDomains`/`DocumentKinds`/`ModelEditorDocumentViewModelFactory` gain the descriptors/kinds.
- `Editors/Energy/EnergyStableEditorViewModel.cs`, `EnergyUnstableEditorViewModel.cs`,
  `StableEnvironmentFormViewModel.cs`, and `UnstableEnvironmentDetailViewModel.cs` use the shared
  `EnergyPreviewPanelViewModel` (advisory + compiled); their existing behavior is unchanged.

**App views**

- `Editors/Energy/ClusterDetailView.axaml(.cs)`: name/centre/offset table/mini preview/permutation summary/
  template usage/Apply-Revert.
- `Editors/Energy/ClusterMiniPreviewControl.cs`: the 2D drawing, read-only.
- `Editors/Energy/EnergySiteEnergiesEditorDocumentView.axaml(.cs)`: the form document top cards/read-only banner.
- `Editors/Energy/SiteEnergyFormView.axaml(.cs)`: matrix/toolbar/invalid entries/preview panel.
- `Editors/Matrix/MatrixControl.axaml(.cs)` and the automation peer.
- `Editors/Energy/EnergyPreviewPanelView.axaml(.cs)`: the advisory/compiled card shared by the four documents.
- `Editors/Energy/EnergyClustersEditorDocumentView` is not needed; the shared master-detail document view hosts the
  cluster table and resolves `ClusterDetailView`. The site-energy document uses the custom form document view.

**Tests and baselines**

- `Mocassin.App.Tests/Editors/Energy/EnergyClusterEditorTests.cs`, `EnergySiteEnergyMatrixTests.cs`,
  `EnergySiteEnergyCsvTests.cs`, `EnergyPreviewAcceptanceTests.cs`, `EnergyCompileCancellationTests.cs`,
  `EnergyPerformanceTests.cs`; extend the existing `EnergyNavigationTests`, `EnergyKeyboardRoutingTests`,
  `EnergyUndoTests`, `EnergyReadOnlyTests`, `EnergyRefreshTests`, `EnergyAccessibilityTests`,
  `EnergyCostPreviewTests`, and `EnergyEditorScreenshotTests`.
- `Mocassin.Symmetry.Tests/Energy/EnergyGeometryPreviewTests.cs` for the pure cluster geometry/status/diagnostic
  assertions.
- `Mocassin.Compilation.Tests/Compiler/StructureAndPairCompilationTests.cs` (extend `ClusterCompilationTests`) for
  the compiler-oracle cluster-position check against `CompiledClusterTable`.
- `Mocassin.Packages.Tests/Energy/EnergyCompilePreviewServiceTests.cs`.
- New screenshot baselines for the cluster table/detail/mini preview, site-energy matrix, cost/compile panel,
  read-only matrix fixture, and the narrow variants.

### 3.3 Shared framework and boundary changes

- **`SiteProjection`.** Extract the private `Project`/`Normalize` logic from
  `CellSiteDetailViewModel.Preview.cs` into `Editors/Sites/SiteProjection.cs`; `CellSiteDetailViewModel` and
  `ClusterMiniPreviewViewModel` call it. The 24A projection output is unchanged; an equivalence test compares the
  helper and the 24A view model for a fixed structure/plane.
- **`MatrixViewModel`/`MatrixControl`.** One presentation control with `Rows`, `ColumnLabels`, `Cells`,
  `ActiveCell`, `Selection`, `IsReadOnly`, and optional `IMatrixEditHandler`. The 24B read-only previews pass no
  handler; the site-energy matrix passes the site-energy handler. The control is not `ModelTableSurface`.
- **`IStorageService`/`IClipboardService`.** Add the exact text methods in §8.3; implementations in
  `AvaloniaStorageService`/`AvaloniaClipboardService`; view models stay `System.IO`-free.
- **Usage entries.** `ModelUsageEntry.IsBlocking` and `IsNavigable` are the only framework changes in the usage
  path. `BlockOnDependents` blocks only blocking entries; `OpenUsageCommand` navigates only navigable entries.
- **Preview panel.** `EnergyPreviewPanelViewModel` composes the existing `EnergyCostPreviewViewModel` with the new
  `EnergyCompilePreviewViewModel`. The four energy documents share the panel view; the 25A1 stable/unstable
  surfaces stop binding directly to `CostPreview`.
- **Form document factory.** The site-energy descriptor declares `Form`; the factory returns the custom form
  document. The cluster descriptor keeps the default master-detail shape.
- **No marker/public app API change.** `Mocassin.App.ViewModels` and `Mocassin.App.Views` stay internal-only; the
  new public API is Symmetry/Packages only.

### 3.4 Write path, undo, refresh, and read-only

- The cluster add form is a `ModelDetailViewModel` with `IsNew=true` and the new `ClusterId`. Nothing is written
  before Apply. The detail's `CanApply` is false until the centre resolves, 2–8 offsets resolve, and the candidate
  passes the Core cluster rules (`ENM007`/`ENM008`/`ENM020`/`ENM021`) and the geometry validator. On Apply,
  `ClusterDetailViewModel` calls `ProjectEditor.AddCluster` and the editor selects the new id through a commit
  callback. Revert resets the draft; a half-valid cluster never commits.
- The cluster update path calls `ProjectEditor.UpdateCluster`; duplicate calls `AddCluster` with a new id and a
  generated display name; remove calls `RemoveCluster`. Each is one undo entry.
- The site-energy form stages matrix state and calls one `BulkEditComposer` fold on Apply. Steps are
  `SetSiteEnergies`/`ClearSiteEnergies`; the fold is one undo entry. The empty step list uses the accepted no-change
  path described in §5.3.
- `Saved` never rebuilds a form or invalidates the advisory/compiled preview. `Edited`/`Undo`/`Redo` rebuild rows,
  refresh options, mark an open cluster detail conflicted when its `Cluster` record changed, refresh matrix
  columns, and refresh the preview hash. `Replaced` discards uncommitted forms and rebuilds.
- Read-only sessions disable Add/Remove/Duplicate/Apply/Import/Paste/Zero; CSV export and copy remain available.
  The read-only banner is the shared banner. A forced Apply reaches the coordinator and returns `ReadOnly`.

## 4. Cluster editor

### 4.1 Table and add form

`EnergyClustersEditorViewModel : ModelEditorViewModel<Cluster>`:

| Column | Meaning |
| --- | --- |
| Name | user-visible cluster name |
| Centre | centre reference-site name |
| Offsets | surrounding offset count |
| Raw permutations | `ClusterCostPreview.RawPermutationCount` |
| Unique permutations | `ClusterCostPreview.UniquePermutationCount` |
| Status | row severity badge |

- `GetModels` returns `project.Model.Clusters` in authored order. The editor builds a per-snapshot
  `Dictionary<ClusterId, ClusterCostPreview>` once from `IEnergyPreviewService.TryCreatePreview(...,1,1,1,...)` and
  uses it in `ToRow`; a failed preview shows `—` and leaves the detail to report diagnostics.
- Row severity uses `cluster` diagnostics for the cluster id, matching the unstable editor's `SeverityFor` pattern.
- `AddCommand` clears the table selection and shows a new `ClusterDetailViewModel` with `IsNew=true`, a new
  `ClusterId`, a deterministic default name (`Cluster 1`, `Cluster 2`, …, first unused suffix for readability),
  the selected/current centre if one is sensible, and no offsets. The table selection is restored only after a
  successful Apply.
- `DuplicateCommand` copies the selected cluster with a new id and a generated name (`<name> copy`, then a numeric
  suffix if that display name already exists); cluster names are not validation-unique. One undo entry.
- `RemoveCommand` deletes the cluster. Template usage is shown in the inspector/detail and does not block. One undo
  entry.

### 4.2 Detail and offsets

`ClusterDetailViewModel : ModelDetailViewModel` is keyed by the cluster id:

- **Name**: free text; no uniqueness rule; the stable `ClusterId` is shown in the detail summary.
- **Centre**: `ReferencePickerViewModel<CellSiteId>` over every reference site, showing the site name, stability,
  and particle-set summary. An unstable centre without an unstable environment shows `ENM007` and blocks Apply.
- **Offset list**: ordered `ClusterOffsetRowViewModel` (Index, A, B, C, resolved site, distance, status/error).
  Add appends a zero offset; remove removes the selected row; move up/down reorders. The order is semantic and is
  never re-sorted. The list allows 0–8 rows while editing; Apply requires 2–8. Add is disabled at 8.
- **Offset fields**: three expression-capable fractional fields via the shared `NumericExpression`, plus
  `Pick site`. Picking a site sets the offset to `target.Fractional - centre.Fractional` without trimming; the
  preview service resolves the nearest periodic image. The numeric offset table is authoritative.
- **Resolved geometry**: the draft candidate calls
  `IEnergyGeometryPreviewService.TryPreviewOffsets(project.Model, centreId, offsets, out diagnostics)`. Each row
  shows the resolved site, distance, cutoff membership, and the first status/error. Duplicate `ENM009`,
  centre-equivalent `ENM011`, and filtered/unstable/unresolved/out-of-range `ENM010` mark the exact rows.
- **Permutation preview**: the candidate model includes the draft cluster; `TryCreatePreview(candidate,1,1,1,...)`
  finds the matching `ClusterCostPreview`. The detail shows raw count, unique count, table size
  (`unique × 8` bytes), `ENM012` warning, `ENM013` error, and `ENM020`/`ENM021` warnings/errors. Suggestions are
  derived from the counts: fewer offsets, smaller occupation sets, a shorter-range environment. A null preview shows
  "Preview unavailable" plus diagnostics, never zero counts.
- **Template usage**: `project.Parameterizations` entries with `GroupEnergySet.ClusterId == cluster.Id` are shown
  as "Used by N parameterization templates" with the names; the "Go" action is disabled until spec 26.

### 4.3 Cluster geometry preview service (new public Symmetry API)

```csharp
namespace Mocassin.Symmetry.Energy;

public enum ClusterGeometryPointStatus
{
    Resolved,
    Unresolved,
    Unstable,
    OutOfRange,
    Filtered,
    Duplicate,
    CentreEquivalent,
}

public sealed record ClusterGeometryPoint(
    int OffsetIndex,
    Fractional3 Offset,
    ClusterGeometryPointStatus Status,
    int P,
    CellSiteId? SiteId,
    Cartesian3? Cartesian,
    double? DistanceAngstrom,
    bool IsFiltered,
    bool IsDuplicate,
    bool IsCentreEquivalent);

public sealed record ClusterGeometryPreview(
    CellSiteId CenterSiteId,
    int CenterP,
    Fractional3 CenterFractional,
    Cartesian3 CenterCartesian,
    ImmutableArray<ClusterGeometryPoint> Points);

public interface IEnergyGeometryPreviewService
{
    EnergyNeighbourShell? TryCreateShell(
        ModelDefinition model,
        CellSiteId centerSiteId,
        out ImmutableArray<Diagnostic> diagnostics);

    ClusterGeometryPreview? TryPreviewCluster(
        ModelDefinition model,
        ClusterId clusterId,
        out ImmutableArray<Diagnostic> diagnostics);

    ClusterGeometryPreview? TryPreviewOffsets(
        ModelDefinition model,
        CellSiteId centerSiteId,
        ImmutableArray<Fractional3> offsets,
        out ImmutableArray<Diagnostic> diagnostics);
}
```

- The methods create the shared `EnergyGeometryContext`; an invalid structure/cell/catalog, unknown centre, or
  unknown cluster returns `null` with diagnostics. A drawable geometry returns a preview with one point per input
  offset, including unresolved/stale rows, so the detail can mark the exact row. An unresolved point has `P = -1`,
  null site/Cartesian/distance, and `Status = Unresolved`; the diagnostics name the geometry error. Diagnostics are
  the out parameter, matching `TryCreateShell`; the DTO carries geometry/status only.
- `TryPreviewCluster` resolves the authored cluster by id and calls the same classifier as `TryPreviewOffsets`.
- The internal `ClusterGeometryClassifier` owns the offset resolution, cutoff/filter check, duplicate encoding, and
  centre-equivalent check. Its status/diagnostic order is the spec-05 order: unresolved, unstable, out-of-range,
  filtered, duplicate, centre-equivalent. `EnergyGeometryValidator` calls it and emits `ENM009`/`ENM010`/`ENM011`
  exactly as before; the preview service maps the same result to the point status/flags. There is no second rule.
- The preview uses the representative centre P1 position (the canonical first) for the drawing, as the umbrella
  design specifies. The compiler expands the symmetry; the numeric offset table is authoritative.
- The service is stateless, deterministic, pure, and a singleton in `AddMocassinModelEditors`. It does not compile,
  write, or cache a compiled model.

### 4.4 Mini 2D preview

`ClusterMiniPreviewViewModel` projects the centre and resolved points with the extracted `SiteProjection` on
a–b/a–c/b–c. The control draws:

- the centre and surrounding points with stable/unstable glyphs and site labels;
- the centre cutoff ring and the selected point's distance;
- a highlight for the selected offset row;
- a warning glyph for duplicate/centre-equivalent/filtered/unresolved points;
- the accessible summary "3 points, distances 2.10–2.70 Å; 1 duplicate".

The preview is read-only, not a focus stop, and the numeric offset table is authoritative. The control uses the
existing `Mocassin.*` tokens, the 4 px card rhythm, and the `FocusBrush` only for the selected row in the detail
list, never for the preview.

### 4.5 Validation, gate, and refresh

- The detail's `CanApply` requires `CanEditForm`, a resolved centre, 2–8 offsets, no parse errors, no
  `ENM007`/`ENM008`/`ENM009`/`ENM010`/`ENM011`/`ENM013`/`ENM021` error, and a candidate model with no
  `EnergyGeometryValidator` error. `ENM012`/`ENM020` warnings do not block.
- The pre-apply gate runs `geometryValidator.Validate(candidate.Model)` synchronously; the coordinator's
  `ProjectEditor` runs the Core validator and records one change. The Core validator is authoritative for the
  cluster rules `ENM007` (centre), `ENM008` (2–8 offsets), and `ENM020`/`ENM021` (clusters per centre); the
  detail mirrors those rules for inline feedback. A rejected gate creates no undo entry.
- A foreign cluster edit changes the `Cluster` record; the base generic comparison marks the open detail
  conflicted. A removed cluster marks the detail removed. `Saved` does not rebuild. `Replaced` discards the draft.
- Read-only disables Add/Remove/Duplicate/Apply and the offset edit controls; the draft form never opens.

### 4.6 No 3D

25A2 adds no `Show in 3D` action and no 3D control. The cluster id/centre/offset path is the stable handle spec 27
needs. The mini preview is 2D. A disabled placeholder is not required and is not part of acceptance.

## 5. Site-energy matrix and CSV

### 5.1 Data shape

`SiteEnergyFormViewModel : ModelDetailViewModel` owns `SiteEnergyMatrixViewModel`. It is keyed by
`Guid.Empty` and attached to the coordinator like the stable form.

- **Rows**: every reference site in authored site-table order. Each row carries the site id, name, stability,
  particle set, and staged/committed cells.
- **Columns**: the distinct particles referenced by any site's particle set or any existing site-energy entry, in
  canonical order: authored particles ascending by `ParticleId`, implicit void last. A void column appears only
  when a set or an entry uses it.
- **Cell**: the staged `SiteEnergyEntry` value, or zero. Missing means zero.
- **Valid combination**: the particle is in the site's particle set (the implicit void is valid only if the set
  contains it). A valid cell is editable. An invalid cell is disabled (`—`) and is not editable.
- **Loaded invalid entry**: a known site/particle that is not a valid combination, a duplicate entry, or an unknown
  site/particle. Known invalid cells are shown disabled; the invalid-entries card lists the raw value and
  diagnostic. The entry is never silently dropped.
- **Row heading**: site name plus stable/unstable glyph and, for an unstable site, a `barrier` marker. The marker is
  glyph plus word, never colour-only.
- **Non-zero**: the value is strong text and its accessible name says "non-zero"; zero is muted `0`.
- **Paging**: 50 rows per page, site-name filter, `Page X of Y`, Prev/Next. The row-label column is pinned; the cell
  area scrolls horizontally with `scroll-gutter-both`. Copy/paste is within the current page; CSV covers the whole
  matrix.

### 5.2 Shared matrix control contract

```csharp
internal enum MatrixCellState
{
    Normal,
    Highlighted,
    UnstableBarrier,
    Invalid,
    Disabled,
    Selected,
}

internal sealed record MatrixCellViewModel(
    string Text,
    string? Tooltip,
    MatrixCellState State,
    string AccessibleName,
    string? Error);

internal sealed record MatrixRowViewModel(string RowLabel, ImmutableArray<MatrixCellViewModel> Cells);

internal interface IMatrixEditHandler
{
    bool CanEdit { get; }
    bool TrySetCell(int row, int column, string text, out string? error);
    bool TryPaste(int row, int column, string text, out string? error);
    string Copy(int row, int column, int rowCount, int columnCount);
}

internal sealed class MatrixViewModel
{
    // Title, accessible name, row/column labels, rows, notes, active cell, selection, IsReadOnly.
}
```

- The 24B read-only previews construct a `MatrixViewModel` with no handler. The control renders labels/cells with a
  table role and no selection/editing.
- The site-energy matrix supplies the handler. The control keeps one tab stop: arrows move the active cell (over
  disabled cells), `Home`/`End` move within the row, `Ctrl+Home`/`Ctrl+End` move to corners, `Shift+arrows` extend a
  rectangle, `Enter` opens the inline editor, `Escape` cancels, `Tab` leaves. `Ctrl+C`/`Ctrl+V` use the handler and
  clipboard. The inline editor is a single-line `TextBox` parsed by `NumericExpression`; it stages on `Enter`/focus
  loss and cancels on `Escape`.
- `Delete` stages clearing the active cell to zero (it does not remove a document object); `Ctrl+N`/`Ctrl+D` are
  no-ops in the matrix; `Escape` cancels an open cell editor and otherwise leaves the matrix. The matrix root is a
  `NestedEditorScope`. The site-energy form view installs no document key handler; the matrix owns these keys. If a
  form view ever adds a document handler, it must use the same `args.Handled`/scope guard.
- Accessibility: table role and name; row/column counts and active cell ("Site O, particle Vc, energy -0.5 eV");
  disabled cell "not available"; invalid cell error; focus ring plus value, never colour-only. If the pinned
  Avalonia cannot expose the table role through a custom peer, implementation stops rather than shipping a
  different role.
- The control is a `UserControl` with a header `Grid` and a paged `ItemsControl`/`ListBox` of row view models. It is
  not `ModelTableSurface`, not a data grid, and not a 2D virtualized spreadsheet.

### 5.3 Staged form, Apply, and the no-op rule

- Every cell edit, zero action, paste, and CSV import updates the form's staged matrix. `HasUncommittedChanges` is
  true while staged values differ from `loadedProject`.
- Apply builds a step list:
  - for each site, the final set is the staged valid entries plus the loaded `ENM016` warning entries that are not
    staged for clear; a site whose final set differs from the committed `SiteEnergySet` contributes one
    `SetSiteEnergies` with the non-zero final entries, or one `ClearSiteEnergies` when the final set is empty;
  - a loaded `ENM014`/`ENM015` error entry cannot be part of a final set; it must be cleared or Apply is disabled;
  - a loaded `ENM016` warning remains in the final set unless the user clears it.
- If the list is empty, `ApplyCore` returns `new ProjectEditResult(project, null, [])` directly and does not call
  `BulkEditComposer.Compose`; the coordinator records no event/undo, and the form shows "No changes." If one step,
  call it directly; two or more use `BulkEditComposer.Compose`. The result is one undo entry.
- `CanApply` requires `CanEditForm`, no cell parse/range errors, no staged invalid cell, and no remaining loaded
  `ENM014`/`ENM015` error entry. A loaded `ENM016` warning does not block. The invalid-entries card explains what to
  clear. The shared `EnergyGeometryValidator` gate runs on the candidate before commit; any geometry error blocks
  and is shown.
- Revert restores the committed matrix and clears staged edits. `Replaced` reloads. A foreign edit while staged
  keeps the staged values, refreshes columns/rows, and shows the conflict; Revert loads the committed values.
  `Saved` does not rebuild or clear staged edits.

### 5.4 Zero row and zero column

- **Zero row** clears every entry for the active row's site, including loaded invalid entries for that site, and
  stages zero cells. One step/one undo entry on Apply. If the site already has no entries, the action is a staged
  no-change and shows "No changes." on Apply.
- **Zero column** clears the active particle's entry at every site, including invalid entries for that particle.
  One `BulkEditComposer` fold/one undo entry on Apply. If no site has an entry, the action is a staged no-change.
- The row/column commands are disabled for read-only sessions.

### 5.5 Rectangular TSV copy/paste

- **Copy** writes the rectangular selection (default the active cell) as TSV, row-major, no header, invariant
  round-trip values. A zero cell writes `0`; a disabled cell writes an empty field.
- **Paste** reads TSV at the active cell's top-left. Each cell is parsed; a non-finite value, a value outside
  `[-100, 100] eV`, a disabled/invalid cell, or a rectangle that crosses the page or matrix boundary rejects the
  whole paste with a message naming the first offending cell. No partial change. A successful paste stages the
  rectangle; Apply makes one undo entry.
- Empty/zero cells mean 0 (clear the entry). The clipboard read uses the new `IClipboardService.GetTextAsync`; a
  null/empty clipboard reports "Clipboard is empty." The copy path uses `SetTextAsync`.
- The paste rectangle is limited to the current page; CSV covers the whole matrix.

### 5.6 CSV import and export

**Format.** Rectangular matrix, UTF-8 without BOM on export (BOM accepted on import), RFC 4180 quoting, `\r\n` on
export and `\n`/`\r\n`/`\r` accepted on import, invariant culture, energies in eV.

```text
Site,O2-,Vacancy
Ce,,
O,-0.5,0
O transition,,1.25
```

- Header: literal `Site` then the current column particle names in matrix order. A name containing a comma, quote,
  or newline is quoted per RFC 4180.
- Rows: the site name then one cell per column. A non-zero entry exports as an invariant round-trip value (`R`); a
  zero/missing entry exports empty. A valid `0` is indistinguishable from missing (both are 0 eV). An invalid
  combination exports empty; loaded `ENM014`/`ENM015`/`ENM016` entries are not exported and are listed in the
  invalid-entries card. A normal Apply preserves loaded `ENM016` warnings; the CSV import is a replace-all user
  action that clears entries the file does not carry. The user guide and the card state this.
- Import: the header must match the current matrix columns and site names exactly; unknown/duplicate/missing
  names, a wrong cell count, a non-empty value for an invalid combination, a non-finite value, or a value outside
  `[-100, 100] eV` is an error with the line/row/column/name. Empty means 0. The parser collects every error; if
  any error exists, the staged matrix, project, undo stack, and save point are unchanged. On success, the import
  stages the replace-all matrix; Apply is one undo entry.
- The all-zero file with no existing entries is the accepted no-change/no-undo case.
- Round-trip: export then import with no edits produces the same model values. A renamed site/particle makes the
  old header fail with a clear message; the user re-exports. Site and particle names are unique in a valid project
  (D-31); a loaded invalid project with duplicate names is rejected with the validator's name error rather than
  guessed.
- The parse/write logic is the pure `SiteEnergyMatrixCsv` class; it is unit-tested without a UI. File access uses
  `IStorageService.OpenTextAsync`/`SaveTextAsync` with a 32 MiB cap, and the parser checks the text length and the
  model row/column caps. An over-limit file is an inline error and changes nothing.
- The button/label says "Import (replace all)" and the panel explains that the undo restores the previous matrix.

### 5.7 Invalid entries

`SiteEnergyInvalidEntryViewModel` lists loaded entries whose site/particle is unknown, whose `ENM014`/`ENM015`
value is an error, or whose `ENM016` combination is a warning. It shows the raw id/name, the diagnostic, the
severity, and a `Clear` action. A `Clear all invalid entries` action stages removal of every listed entry in one
change. Apply is disabled while an `ENM014`/`ENM015` error remains; a loaded `ENM016` warning does not block and is
preserved in the candidate unless the user clears it. The Core validator rejects unknown/duplicate/out-of-range
errors; the warning is accepted. This keeps loaded invalid data visible and undoable instead of hiding it.

### 5.8 Inline validation and highlighting

- Cell parse errors, range errors (`ENM015`), and invalid-combination errors are shown on the cell (`Error`,
  accessible name) and in the form summary.
- `ENM016` from loaded data is a warning on the invalid-entries card; a newly authored invalid cell is prevented,
  not warned. Apply preserves the warning unless the user clears it.
- Unstable-site rows carry the `barrier` marker; a non-zero barrier cell is highlighted with the marker and its
  value.
- Apply builds the sparse entries for every site with non-zero values, runs the Core editor per affected site with
  the no-op rule, and records one undo entry when at least one step changes.

### 5.9 Read-only and refresh

- Read-only disables cell editing, zero, paste, import, and Apply; copy and export remain available. The form shows
  the shared read-only banner and a forced Apply returns `ReadOnly`.
- A particle/site edit refreshes the matrix columns/rows and valid cells. A removed particle/site turns affected
  staged cells into invalid entries or clears them with a conflict banner; it never silently rewrites the project.
- A foreign site-energy edit while the form is clean reloads the matrix; while staged it keeps the staged values
  and shows the conflict. `Saved` does not rebuild. `Replaced` rebuilds.

## 6. Cost and compile preview

### 6.1 Advisory panel

`EnergyPreviewPanelViewModel.Advisory` is the existing `EnergyCostPreviewViewModel`, extended only as needed for
the shared panel. It renders:

| Row | Source |
| --- | --- |
| Stable P1 positions | `EnergyCostPreview.StableP1PositionCount` |
| Pair images (all environments) | `EnergyCostPreview.PairImageCount`; sampled radial images; advisory only |
| Pair geometries | `TryCreatePairPreview(...).Length`; reduced directed shells |
| Unique pair tables | `EnergyCostPreview.UniquePairInteractionCount` |
| Clusters | `EnergyCostPreview.ClusterCosts.Length` |
| Unique permutations | sum of `ClusterCosts[].UniquePermutationCount`; largest clusters listed separately |
| Estimated memory | `EnergyCostPreview.EstimatedMemoryBytes` |
| Estimated rules | `—`: no energy-only rule estimate; the compiled panel shows the actual `RuleCount` |

The panel labels the advisory counts "Advisory, per unit cell (1,1,1)" and never claims a compiled pair-image count
or a compiled rule estimate. A null preview shows the diagnostics and "Preview unavailable", not zeros. The cluster
detail also shows the per-cluster raw/unique counts; the panel shows the totals and the largest clusters.

### 6.2 Compile service and DTO

```csharp
namespace Mocassin.Packages.Energy;

public sealed record EnergyCompilePreview(
    string? ModelSignature,
    long StablePositionCount,
    int PairGeometryCount,
    int PairTableCount,
    int ClusterTableCount,
    int ClusterOccupationCount,
    int RuleCount,
    int CollectionCount,
    int SimulationCount,
    ImmutableArray<Diagnostic> Diagnostics);

public sealed class EnergyCompilePreviewService
{
    public EnergyCompilePreview Create(
        Project project,
        CancellationToken cancellationToken = default);
}
```

- `Create` runs `ProjectValidationService.Validate(project)` first. On errors it returns
  `ModelSignature = null`, zero counts, and the diagnostics, and does not invoke the compiler.
- On success it compiles the whole project with the stateless `ModelCompiler` through the internal
  `CompilePreviewRunner` and maps the compiled counts. `ModelSignature` is the successful
  `CompilationResult.Report.ModelSignature`; it is null on validation failure and on compiler failure. It writes
  nothing, applies no parameterization, returns no `Compilation` type, and is deterministic for a snapshot. The DTO
  deliberately has no pair-image count.
- Cancellation passes to the compiler and throws `OperationCanceledException`; no partial DTO is returned. A
  compiler failure returns a null signature with the compiler diagnostics. The runner accepts the caller's token;
  it owns no token source.
- The internal `CompilePreviewRunner` (validate + compile + map) is shared with 24B slice 5's transition preview
  later. It is internal and not a public interface. The app's `IEnergyCompilePreviewSource` production adapter
  calls the public service; the internal controller uses it for tests.
- `PublicAPI.Unshipped.txt` gains the record/members and XML docs. A boundary test reflects over the public
  `Mocassin.Packages.Energy` surface and fails if any signature mentions `Mocassin.Compilation`.

### 6.3 Controller, cache, ownership, and staleness

- **Ownership.** Each `EnergyCompilePreviewViewModel` owns its per-request `CancellationTokenSource` and task. It is
  the only owner and subscriber of that request. The singleton `EnergyPreviewController` is a completed-result LRU
  only: up to four `EnergyCompilePreview` entries keyed by `ProjectHasher.ComputeDocument(project)`. It never owns
  a CTS or a shared in-flight task. The singleton `EnergyCompilePreviewService`/`IEnergyCompilePreviewSource`
  runner accepts the panel token and compiles with it.
- **Request flow.** The panel checks the LRU for the current document hash first. On a hit it shows the cached DTO
  without a compile. On a miss it creates a CTS, calls the source with `(project, token)`, and on success stores the
  DTO. A cancelled or failed request is not cached.
- **Cancellation.** Closing the document cancels only that panel's CTS. A `Replaced`/project-scope switch cancels
  that panel's CTS and clears its compiled result; a new request from the same panel cancels its previous CTS.
  Another panel's request is never cancelled. A late cancellation of request A cannot clear request B's new result.
  Two panels may compile the same hash concurrently; each owns its token, and the completed LRU is last-writer-wins
  by hash (the DTOs are deterministic for that hash).
- `EnergyCompilePreviewViewModel.IsStale` compares the current document hash to the displayed entry's hash.
  `Edited`, `Undo`, `Redo`, and `Replaced` refresh the hash; `Saved` does not. A stale panel clears the compiled
  counts and shows "Stale — compile again", so it never presents old counts as current. The advisory panel
  recomputes automatically.
- The cache is keyed by the document hash, not the `Project` reference, so a reload/recovery with the same content
  reuses the entry and new content does not. A cache hit requires a non-null `ModelSignature` and non-negative
  count fields on a successful entry; a malformed/mismatched entry is ignored.
- The panel's CTS is cancelled on dispose; the advisory scheduler is disposed. The harness's handler-count
  baseline catches leaks.

### 6.4 Diagnostics and no partial result

- Advisory: null preview + diagnostics on invalid data; the panel shows the diagnostics and no counts.
- Compiled: null signature + diagnostics on validation/compiler failure; the panel shows the diagnostics and no
  counts. Cancellation is a separate "Cancelled" state, not a failure.
- The diagnostics keep their `ENM`/`STR`/`TRN`/`CMP` codes and paths; the panel shows code/message/path and
  navigates through the existing Problems/navigation providers. The panel does not claim a compiler stage.
- The compile preview never changes the project, undo stack, save point, or dirty state.

### 6.5 Preview-vs-compiler mapping

| Advisory quantity | Compiled counterpart | Assertion |
| --- | --- | --- |
| `StableP1PositionCount` | stable positions in `CompiledModel.Structure.Positions` | equal |
| `PairImageCount` | none; the compiler stores reduced geometries, not images | advisory-only; do not compare |
| `PairGeometryCount` = `TryCreatePairPreview().Length` | `CompiledEnergyModel.PairGeometries.Length` | equal |
| `UniquePairInteractionCount` = distinct preview `EnergyId` | `CompiledEnergyModel.PairTables.Length` | equal |
| `ClusterCosts[i].UniquePermutationCount` | the matching `CompiledClusterTable.OccupationCount` | equal |
| `EstimatedMemoryBytes` | advisory only | no compiled equivalent |
| `—` | `ClusterTables.Length`, `ClusterOccupationCount`, `RuleCount`, `CollectionCount`, `SimulationCount` | compiled-only; actual rule count, not an estimate |

The existing `PairPreviewCrossCheckTests`/`ClusterCompilationTests` pin the geometry/table/cluster equalities;
`EnergyPreviewAcceptanceTests` adds the GUI acceptance on `samples/ceria/ceria.mocprj` and
`samples/barium-zirconate/barium-zirconate.mocprj`. It asserts the exact rows above and never asserts that an image
count equals a geometry count. A second case edits the ceria cutoff/filters and re-runs the compile.

## 7. Cross-editor behavior

### 7.1 Navigation and Problems

- `EnergyClustersEditorViewModel.Domains` = [`cluster`]; `EnergySiteEnergiesEditorViewModel.Domains` =
  [`siteEnergySet`, `siteEnergyEntry`]. The shared `DiagnosticSummary` filters validation state to these domains;
  "Open Problems" is the existing channel. The editor does not run the pipeline or duplicate diagnostics.
- `cluster` navigation selects the cluster id and focuses the property (`name`, `center`, `offsets`, …). A stale id
  returns `null`.
- `siteEnergySet` navigation uses the path object id as the site id: it resets the site filter/page when the row is
  off-page, selects the row, and focuses the matrix. `siteEnergyEntry` uses the path object id as the particle id:
  it selects the active column, selects the first row with an entry for that particle (or the first row), and
  focuses the cell. The message names the site when the validator has it; the editor-owned check marks the exact
  cell. This is the same path-granularity limitation 24B recorded.
- The usage-index `SiteEnergySet(siteId)` "Go" path uses the same seam. A stale path returns `null`; the shell
  reports it. An unknown domain writes the existing information notice.

### 7.2 Inspector

The shared `CreateInspector` hooks add:

- clusters: selected centre, offset count, raw/unique permutations, and template usage;
- site energies: site count, column count, non-zero entries, invalid entries, and selected cell.

The form document uses the no-row hook; the cluster master-detail uses the row hook. The base name/usage/severity
summary is unchanged.

### 7.3 Usage index and parameterization templates

`ModelUsageIndex` gains:

- stable `ModelObjectRef` values replacing the anonymous energy marker:
  `StableEnvironment()`, `UnstableEnvironment(siteId)`, `Cluster(clusterId)`, `SiteEnergySet(siteId)`;
- `SiteEnergyEntry(siteId, particleId)` for the dependent entry; the site id is in the display name because the
  path has no site index;
- `ParameterizationTemplate(id)` and `ModelUsageKind.ParameterizationTemplate`.

The walk attributes:

- `GroupEnergySet.ClusterId` → cluster reference (template entry);
- `SiteEnergyOverride.SiteId`/`ParticleId` → site-energy set and particle references;
- `PairEnergySet.CenterSiteId`/`PartnerSiteId` → site references ("Parameterization pair energies");
- `SiteEnergyEntry.ParticleId` → particle reference; a particle delete is blocked by a site-energy use, and the Core
  validator rejects an unknown particle (`ENM014`).

Template entries are non-blocking and non-navigable (D-32): `BlockOnDependents` ignores them, the usage list shows
them, and the "Go" command is disabled with "Template editor arrives in spec 26." Deleting a cluster or site energy
is not blocked by template usage; the detail warns that the template becomes stale and undo restores the object.
Cluster offsets are **not** attributed to sites; the offset is resolved geometry, not an authored site reference.
A site delete/stability change can invalidate an offset, which the cluster geometry preview shows as `ENM010`; the
site-deletion energy cascade only removes clusters centred on the site.

### 7.4 Refresh, conflict, and stale preview

- A foreign cluster edit changes the `Cluster` record; the open detail marks conflict and keeps its staged values.
  A removed cluster marks the detail removed. `Saved` does not rebuild. `Replaced` discards the draft.
- A foreign particle/site edit refreshes matrix columns/rows and valid cells; a removed site/particle turns
  affected staged cells into invalid entries or clears them with a conflict banner. A foreign site-energy edit
  while the form is clean reloads the matrix; while staged it keeps the staged values and shows the conflict.
- A content change (`Edited`/`Undo`/`Redo`/`Replaced`) refreshes the preview document hash and clears a stale
  compiled result; `Saved` does not. The advisory panel recomputes automatically.

### 7.5 24B read-only matrix integration

The shared `MatrixViewModel`/`MatrixControl` is delivered in 25A2. The 24B read-only previews use it with no
handler: no selection, no editing, no sorting, table role/name, row/column labels. The 25A2 tests include a
synthetic read-only matrix fixture; the 24B editors themselves remain later slices. This is the owner-approved
"read-only by default; optional edit handler" contract already amended in `spec-24b` §4.

### 7.6 Deferred

- 25B lattice, 25C simulations, 26 template editor/rebase, 27 3D, 24B slices 2–5.
- Estimated rule count: the advisory panel shows `—` with the reason; the compiled panel shows the actual
  `RuleCount` after an explicit compile. The transition preview/25C is the eventual source.
- 24A follow-ups (row drop/initial-focus assertions) stay with the framework follow-up; 25A2 adds the matrix and
  cluster focus/keyboard tests it needs.

## 8. Library and app-boundary changes

### 8.1 Symmetry

- Add the public `ClusterGeometryPointStatus`/`ClusterGeometryPoint`/`ClusterGeometryPreview` types and the two
  methods in §4.3; no `Mocassin.Compilation` type.
- Extract the internal `ClusterGeometryClassifier`; `EnergyGeometryValidator` and the preview service both call it.
  Do not add a second sampler or compiler.
- Register the service as a singleton in `AddMocassinModelEditors` (it already is).
- `PublicAPI.Unshipped.txt` and XML docs; the API analyzers enforce the list. No cell-count parameters are added
  (D-27).

### 8.2 Packages

- Add `Mocassin.Packages.Energy.EnergyCompilePreviewService` and `EnergyCompilePreview` in §6.2.
- Add the internal `CompilePreviewRunner` (validate + `ModelCompiler` + map) for 24B slice 5 reuse.
- No `Mocassin.Compilation` type in the public surface; a reflection boundary test.
- `PublicAPI.Unshipped.txt` and XML docs.

### 8.3 App-local boundaries

```csharp
internal sealed record TextFileOpenResult(string? Path, string? Text, string? Error);
internal sealed record TextFileSaveResult(string? Path, string? Error);

internal interface IStorageService
{
    Task<TextFileOpenResult> OpenTextAsync(
        string title,
        string extension,
        long maxBytes,
        CancellationToken cancellationToken = default);

    Task<TextFileSaveResult> SaveTextAsync(
        string suggestedName,
        string extension,
        string text,
        CancellationToken cancellationToken = default);
}

internal interface IClipboardService
{
    Task SetTextAsync(string text, CancellationToken cancellationToken = default);
    Task<string?> GetTextAsync(CancellationToken cancellationToken = default);
}
```

- `OpenTextAsync`: user cancel → `(null, null, null)`; success → `(path, text, null)`; I/O error or text longer
  than `maxBytes` → `(null, null, message)`. The CSV panel passes 32 MiB.
- `SaveTextAsync`: user cancel → `(null, null)`; success → `(path, null)`; I/O error → `(null, message)`.
- `GetTextAsync`: `null` when the clipboard has no text; paste then reports "Clipboard is empty."
- Implementations live in `AvaloniaStorageService`/`AvaloniaClipboardService`; tests use recording fakes. The view
  models stay `System.IO`-free and the architecture token test stays green.

### 8.4 Framework extensions

- `SiteProjection` extraction (the 24A projection output is unchanged; an equivalence test pins it).
- `MatrixViewModel`/`MatrixControl` with the optional edit handler.
- `EnergyPreviewPanelViewModel`/`EnergyCompilePreviewViewModel`/`EnergyPreviewController`/`IEnergyCompilePreviewSource`.
- `ModelObjectRef`/`ModelUsageKind`/`ModelUsageEntry.IsBlocking`/`IsNavigable`.
- Form-navigation resolution for `siteEnergySet`/`siteEnergyEntry` (the virtual `TryNavigate` seam already exists).
- The energy navigation provider mapping for `cluster`/`siteEnergySet`/`siteEnergyEntry`.
- `EnergySiteEnergiesEditorDocumentViewModel` in the form-document factory.
- Each extension has a regression test; existing 24A/24B tests stay green. No marker/public app API changes.

### 8.5 No format, schema, CLI, or dependency change

- No `ModelDefinition`/JSON/schema/`schemaVersion` change; CSV is user data; the matrix/CSV do not persist new
  project fields.
- No new or changed diagnostic code; no manifest change.
- No CLI, solver, package, or Step 18/19 change; no new package or third-party control.
- The project remains pre-release; the additive public APIs follow the existing spec-05/08 contracts.
- The implementation updates only the development/user/reference/tutorial pages in §1.4.

## 9. Tests and acceptance evidence

### 9.1 Named headless tests

| Test class | Assertions |
| --- | --- |
| `EnergyClusterEditorTests` | Add opens an uncommitted form; a half-valid cluster never commits; 2–8 offsets; offset add/remove/move; fractional and pick-site entry agree; duplicate/centre-equivalent/filtered offsets show `ENM009`/`ENM010`/`ENM011` and block Apply; unstable centre without environment shows `ENM007`; raw/unique permutations equal the preview; apply/undo one entry; duplicate copies with a new id; two clusters may share a display name, both remain listed/applied, and `ClusterId` is the identity; template usage is informational and non-blocking; read-only and conflict/removed cases. |
| `EnergySiteEnergyMatrixTests` | Rows all sites/columns union of used particles; valid cells editable, invalid cells disabled; non-zero and unstable-barrier highlighting; paging 50 rows and site filter; row/column zero (including the empty-step no-op); rectangular TSV copy/paste; disabled/invalid/cross-page rejection; invalid-entries card and clear-all; `LoadedWarningEntryDoesNotBlockApplyAndIsPreserved` pins a loaded `ENM016` warning as non-blocking, preserved by Apply, one undo entry, and separately clearable; one undo entry per changing Apply; table role/name/active-cell announcement; navigation to `siteEnergySet`/`siteEnergyEntry`. |
| `EnergySiteEnergyCsvTests` | Export/import round-trip equals the model; header/name/row/column/range/invalid-combination/duplicate-name errors are all reported and change nothing; replace-all is one undo entry on Apply; the all-zero/no-existing-entry case is an accepted no-change/no-undo case; UTF-8/BOM/CRLF; over-limit file rejected; loaded `ENM014`/`ENM015`/`ENM016` entries are not exported and the card states that import (replace all) is an explicit clear. |
| `EnergyPreviewAcceptanceTests` | Ceria/BaZrO₃ advisory counts equal `IEnergyPreviewService`; advisory pair geometries equal compiled `PairGeometries.Length`; unique pair interactions equal `PairTables.Length`; each cluster unique permutation equals `CompiledClusterTable.OccupationCount`; stable P1 positions equal compiled stable positions; pair images are advisory-only and are not compared to a compiled count; a second case edits ceria cutoff/filters and recompiles. |
| `EnergyCompilePreviewServiceTests` (Packages) | Real compiler counts on ceria/BaZrO₃; validation first; no `Compilation` type in the public surface; deterministic; writes nothing; pre-cancelled token throws; the runner accepts the caller token; `ModelSignature` equals the successful `CompilationReport.ModelSignature`; validation/compiler failure returns null signature + diagnostics. |
| `EnergyCompileCancellationTests` (App) | Per-request document-owned CTS: two panels compile independently and one cancel does not cancel the other; closing one panel while compiling leaves the other running; `Replaced`/project-scope switch cancels the old request and starts the new hash; a same-panel new request cancels the previous request and a late result cannot clear the new result; a cancelled/failed request is not cached; a completed hash is served from the LRU without a second source call; the source receives the panel token. |
| `EnergyGeometryPreviewTests` (Symmetry) | Shell points match the pair preview's `EquivalentImages`/shell data; filter membership matches `IsFiltered`; cluster preview resolves the ceria cluster; duplicate/centre-equivalent/filtered/unresolved statuses and diagnostics are exact; invalid data returns null + diagnostics. Pure geometry/status/diagnostic assertions only. |
| `ClusterCompilationTests` (Compilation) | The ceria authored-cluster preview positions (`CenterP`, `SitePIndices`, geometry encodings) match `CompiledClusterTable`; the advisory cluster unique permutation already equals `OccupationCount`. This is the compiler-oracle check that cannot live in Symmetry.Tests. |
| `EnergyNavigationTests` | Every energy domain opens/selects/focuses; `interactionFilter` routes stable/unstable; `cluster` selects the cluster; `siteEnergySet/<siteId>` selects the matrix row/page and focuses; `siteEnergyEntry/<particleId>` selects the active column/first matching row; stale ids return false/null; the energy documents are registered once. |
| `EnergyKeyboardRoutingTests` | Filter list (25A1) still yields; offset list `Ctrl+N`/`Delete`/`Ctrl+D` act on the offset, not the cluster; matrix `Escape` cancels the cell editor, `Delete` clears the active cell, `Ctrl+N`/`Ctrl+D` are no-ops; the form/matrix guard honors `args.Handled` and yields inside the `NestedEditorScope`. |
| `EnergyUndoTests` | Clusters add/update/remove/duplicate and offset reorder are one entry; site-energy cell/bulk/CSV Apply is one entry; a rejected gate or invalid import creates no entry; the empty-step no-op creates no entry; save point intact; `Replaced` discards forms and rebuilds. |
| `EnergyReadOnlyTests` | Cluster add/remove/duplicate/apply disabled; site-energy cell/zero/paste/import/apply disabled; copy/export allowed; banner rendered; coordinator never called; forced Apply returns `ReadOnly`. |
| `EnergyRefreshTests` | Foreign cluster/site-energy edits refresh rows/matrix; an open cluster detail shows conflict/removed; matrix columns/valid cells refresh on particle/site edits; `Saved` does not rebuild; `Replaced` rebuilds; a stale compiled preview is cleared. |
| `EnergyAccessibilityTests` | Names on every control; matrix table role/row/column counts/active cell/disabled cell/error; cluster offset list name; mini preview and ring text alternatives; stability/barrier glyph plus word; 4 px card rhythm; one tab stop on each selection surface. |
| `EnergyEditorScreenshotTests` | Light/dark/high-contrast and narrow captures of the stable form, filter/diagram, unstable detail, cluster table/detail/mini preview, site-energy matrix, cost/compile panel, and a read-only matrix fixture; content assertions (counts/points/cells) and pixel comparison, not only `PixelSize`. |
| `EnergyPerformanceTests` | 1,000-site matrix pages are bounded; filter/cluster preview is debounced and superseded; compile preview cancels; no absolute-duration assertion. |
| `EditorIntegrationTests` additions | The `Energy` explorer root opens all four documents; structure still opens as a form; the matrix read-only mode is used by a 24B fixture. |

### 9.2 Preview-vs-compiler acceptance

`EnergyPreviewAcceptanceTests` loads `samples/ceria/ceria.mocprj` and
`samples/barium-zirconate/barium-zirconate.mocprj`, opens the energy documents, and asserts:

- advisory `EnergyCostPreview.StableP1PositionCount`, `PairImageCount` (sampled radial images),
  `UniquePairInteractionCount` (distinct `EnergyId`), and cluster costs equal `IEnergyPreviewService`;
- advisory `PairGeometryCount` (`TryCreatePairPreview().Length`) equals compiled
  `CompiledEnergyModel.PairGeometries.Length`;
- advisory `UniquePairInteractionCount` equals compiled `PairTables.Length`;
- each advisory `ClusterCostPreview.UniquePermutationCount` equals the matching
  `CompiledClusterTable.OccupationCount`;
- the advisory `PairImageCount` is **not** compared to a compiled count; the stable summary's stable images equal
  the `EquivalentImages` sum.

It does not hard-code ceria counts; it asserts equality and uses the existing
`PairPreviewCrossCheckTests`/`ClusterCompilationTests` as the independent oracle. A second case edits the ceria
cutoff/filters and re-runs the compile; the geometry/table/cluster equalities still hold and the image count
updates as an advisory-only value.

### 9.3 Clusters, matrix, and CSV

- Clusters: 2–8 offsets; duplicate offset (`ENM009`), centre-equivalent (`ENM011`), filtered/unstable/unresolved/
  out-of-range (`ENM010`) block Apply; the mini preview and numeric table agree; permutation counts match the
  preview; the add form never commits a half-valid cluster.
- Matrix: rows/columns/cells; paging/filter; zero row/column; rectangular copy/paste; invalid/disabled rejection;
  invalid-entries card; a loaded `ENM016` warning does not block and is preserved by Apply; one undo entry per
  changing Apply; no-op no entry.
- CSV: matrix round-trip; every error class; no partial apply; one undo entry when the import changes something;
  the all-zero/no-existing-entry case is an accepted no-change; the clipboard TSV rectangle matches the matrix
  values.

### 9.4 Undo/redo and save point

Every cluster/site-energy action is one `ProjectChange` on Apply; the cluster add form and each site-energy Apply
are one entry; a rejected pre-apply gate or CSV import creates no entry; undo/redo restores the exact authored
values and the save point remains correct. `Replaced` discards uncommitted forms and rebuilds from the new snapshot.
The compile preview never touches the undo stack, save point, or dirty state.

### 9.5 Keyboard and accessibility

- Each selection surface is exactly one tab stop; the cluster table follows the shared table rules; the offset list
  is a nested scope with `Ctrl+N`/`Delete`/`Ctrl+D`; the matrix uses the roving active cell and leaves on `Tab`.
- Matrix: arrow/`Home`/`End`/`Ctrl+Home`/`Ctrl+End`/`Shift+arrows`/`Enter`/`Escape`/`Ctrl+C`/`Ctrl+V`; the active
  cell and errors are announced; the table role and row/column labels are present.
- **Nested gesture routing (D-23).** The filter list, offset list, and matrix are `NestedEditorScope`s. The shared
  master-detail document view checks `args.Handled` and the focus scope; the site-energy form view installs no
  document key handler, so the matrix owns its keys. `EnergyKeyboardRoutingTests` pins all four keys in the filter
  list, offset list, and matrix.
- The ring diagram and mini preview are read-only and have text equivalents; stability/barrier state is a glyph
  plus a word, never colour-only.
- The splitter is the 4 px editor splitter with the shared focus adorner and keyboard resizing.
- If the pinned Avalonia cannot expose a table role through the matrix's custom peer, implementation stops and
  reports the platform blocker; it does not ship a different role.

### 9.6 Screenshot and visual coverage

`EnergyEditorScreenshotTests` captures the four documents at light/dark/high contrast, 1280 and 760 px widths, and
the narrow-window stack. The new captures are cluster table, cluster detail/mini preview, site-energy matrix,
advisory/compiled panel, and a read-only matrix fixture. The visual contract's token roles, 4 px card rhythm, 20 px
scroll gutters, focus rings, and 1.5× compact no-clipping rule apply. Screenshots are PR-medium, not a substitute
for the headless interaction tests. The test asserts content (cells/points/counts) before capture and compares
pixels with the existing 5% tolerance, not only `PixelSize`. The shared-panel rebind changes the 25A1
`energy-stable-*`/`energy-unstable-*` screenshots; regenerate and inspect those baselines in the same change, and
regenerate the project/editor baselines only if the shared panel actually changes their pixels.

### 9.7 Acceptance mapping

| Spec-25 acceptance | Evidence |
| --- | --- |
| Ceria stable environment, migration-edge cluster, site energies in the GUI | `EnergyClusterEditorTests`, `EnergySiteEnergyMatrixTests`, `EnergyPreviewAcceptanceTests` |
| Filters editable as a table and reflected in the radial diagram | 25A1 `EnergyStableEditorTests`/`EnergyUnstableEditorTests` remain green |
| Cluster geometry shows offsets and rejects rings/duplicates inline | `EnergyClusterEditorTests`, `EnergyGeometryPreviewTests`, `ClusterCompilationTests` |
| Site energies bulk and CSV | `EnergySiteEnergyMatrixTests`, `EnergySiteEnergyCsvTests` |
| Cost preview matches the compiler for ceria/BaZrO₃ | `EnergyPreviewAcceptanceTests`, `EnergyCompilePreviewServiceTests` |
| Cost preview's "estimated rule count" | Advisory shows `—` with the reason; compiled shows the actual `RuleCount` |
| Undo/redo across all edits | `EnergyUndoTests` |
| 25B/25C doping neutrality/simulations | Not in this change; designed in 25B/25C |

### 9.8 Doubles and fixtures

- Real files: `samples/ceria/ceria.mocprj`, `samples/barium-zirconate/barium-zirconate.mocprj`, and the
  transition/lattice samples for usage and matrix-column breadth.
- Real services: `ProjectStore`, `ProjectValidationPipeline`, `EnergyPreviewService`,
  `EnergyGeometryPreviewService`, `EnergyCompilePreviewService` (which runs the real `ModelCompiler`).
- Fakes limited to the UI/OS boundaries: `RecordingDialogService`, `RecordingStorageService` (text methods),
  `RecordingClipboardService` (get/set), `RecordingUiDispatcher`, `ManualTimeProvider`, `InMemorySettingsStore`.
- The counting `IEnergyCompilePreviewSource` and the `EnergyPreviewController` cache prove the completed-hash hit
  and the per-request token; the cancellation tests use two panels and a controllable source. The headless session
  pumps the real window; no mocking of the editor view models.
- The `EnergyGeometryPreviewTests` use real geometry; `ClusterCompilationTests` and
  `EnergyPreviewAcceptanceTests` use the real compiler/service as the oracle. The tests do not reimplement geometry
  or counts.

## 10. Risks and owners

| Risk | Mitigation | Owner |
| --- | --- | --- |
| 25A2 is too large for one review | Design freezes the full slice with the 25A3 split at the matrix control; the first-diff trigger in §1.3 is concrete; library seams and tests land first | Builder; reviewer |
| Cluster preview disagrees with the validator | One internal `ClusterGeometryClassifier`; both call it; status/row tests | Builder/reviewer |
| Matrix control drifts from 24B's read-only contract | One control/handler; 24B passes no handler; read-only role test; spec-24B §4 already amended | Builder; 24B slice owner |
| Pinned Avalonia cannot expose a matrix table role through the custom peer | Stop and report; do not ship a different role; owner decides whether to wait for the platform fix or drop the editable matrix from the slice | Owner/lead; builder |
| CSV loses or corrupts data | Whole-file validation, no partial apply, one Apply entry, round-trip, caps, explicit encoding/units | Builder |
| Large matrices block the UI | 50-row paging, site filter, bounded columns, no 2D virtualization; bounded performance test | Builder |
| Invalid loaded data is silently dropped or a warning blocks Apply | Invalid-entries card; `ENM014`/`ENM015` block, `ENM016` warnings are preserved unless cleared; no silent rewrite | Builder |
| Compile preview is slow or leaks | Explicit command, off-thread, per-panel CTS, completed-hash LRU, stale clearing, cancel/no partial | Builder |
| Compile cancellation crosses panels/projects | Per-request document-owned CTS; controller owns no CTS; two-panel/close/Replaced/same-panel tests | Builder/reviewer |
| Stale compiled counts shown as current | `IsStale` by document hash; clear on Edited/Undo/Redo/Replaced; `Saved` does not stale | Builder/reviewer |
| Template usage blocks delete or navigates nowhere | `IsBlocking`/`IsNavigable` false; "Go" disabled with the spec-26 note; delete warns/undoable | Builder; 26 owner |
| Site-energy Apply is blocked by an unrelated geometry error | Shared whole-model geometry gate; diagnostics shown; user fixes geometry first; test records the behavior | Builder/reviewer |
| Form navigation cannot reach the matrix | Virtual `TryNavigate`; `siteEnergySet`/`siteEnergyEntry` resolve row/page/column; real-provider tests | Builder/reviewer |
| Nested offset/matrix keys collide with document gestures | `NestedEditorScope` + `args.Handled`; keyboard tests target the cluster detail and site-energy form | Builder/reviewer |
| Pair image count and pair geometry count are conflated | D-26 and §6.5 keep images advisory-only; equalities use geometries/tables/clusters | Builder/reviewer |
| Screenshot evidence is size-only or blank | Content assertions plus pixel comparison; select the cluster/site surfaces before capture | Builder/reviewer |
| Spec/docs drift | Implementation updates the pages in §1.4; no new spec amendment unless a contract gap is found | Builder/reviewer |

## 11. Owner decisions

### 11.1 Recorded owner decisions

| Date | Decision | Record |
| --- | --- | --- |
| 2026-12-08 | 25A2 is the second 25A slice; 25A3 only if the matrix/compile work is still too large. | §1.3 |
| 2026-12-08 | Approved public seams: Symmetry cluster preview methods, Packages `EnergyCompilePreviewService`/`EnergyCompilePreview` with an internal `CompilePreviewRunner`, and the shared matrix control with an optional edit handler. | §4.3, §5.2, §6.2 |
| 2026-12-08 | Per-request, document-owned compile CTS; the singleton runner/cache owns no CTS. | D-34, §6.3 |
| 2026-12-08 | CSV by display names with replace-all; 50-row paging + site filter; template usage informational/non-blocking/non-navigable; no `Show in 3D` until spec 27; duplicate names rejected; 24B §4 wording already amended in 25A1. | D-30–D-32, §5.1, §5.6, §7.3 |
| 2026-12-08 | Advisory and compiled quantities stay distinct: sampled radial images, reduced directed pair geometries, unique pair tables, cluster perturbations. | D-26, §6.1, §6.5 |
| 2026-12-08 | Cluster names are non-unique; two clusters may share a display name and `ClusterId` is the identity. CSV duplicate site/particle display names are rejected. No Core cluster-name rule or diagnostic is added. | D-31, §5.6, `EnergyClusterEditorTests` |

No open owner questions remain. The `TryCreateShell` no-cell-count signature, the staged site-energy form, the
`ENM014`/`ENM015` error versus `ENM016` warning gate, the preserved-warning clear action, the shareable classifier,
and the 25A3 split are resolved in this note.

## 12. Implementation order and freeze checklist

1. Freeze this design note as a new commit; do not amend `f752e23` or any 25A1 commit.
2. Symmetry: add the cluster DTOs/status/classifier and the two preview methods; update the validator to the shared
   classifier; add `PublicAPI.Unshipped.txt`, `EnergyGeometryPreviewTests`, and the `ClusterCompilationTests`
   compiler-oracle check.
3. Packages: add `EnergyCompilePreview`/`EnergyCompilePreviewService` and the internal `CompilePreviewRunner`; add
   `PublicAPI.Unshipped.txt` and `EnergyCompilePreviewServiceTests`.
4. App boundaries/framework: add the text storage/clipboard methods, `SiteProjection`, `MatrixViewModel`/
   `MatrixControl`, the usage refs/kinds/flags, and the shared preview panel.
5. Cluster editor: table/detail/offset list/mini preview/permutation preview/template usage; add
   `EnergyClusterEditorTests` and the Symmetry/compiler cross-checks.
6. Site energies: staged form, matrix projection/edit handler, zero rows/columns, TSV copy/paste, CSV, invalid
   entries; add `EnergySiteEnergyMatrixTests`/`EnergySiteEnergyCsvTests`.
7. Cost/compile panel: advisory panel composition, compile controller/source/cache/CTS/staleness, the compiled
   panel; add `EnergyCompileCancellationTests` and `EnergyPreviewAcceptanceTests`.
8. Cross-editor: descriptors/factories/explorer/commands/navigation/inspector/usage; extend the navigation,
   keyboard, undo, read-only, refresh, accessibility, performance, screenshot, and integration tests; update the
   docs in §1.4.
9. Merge current `main` into the change branch, run `./tools/verify.sh all --require`, and freeze the completion
   commit.
10. The lead spawns one fresh design reviewer with this note and the prior 25A1 working review; a Blocker/Major
    means a new design freeze/review. After implementation, the lead spawns the completion reviewer with the
    frozen commit, the diff, and this design note. The design note is deleted before the merge. No completion
    review record is committed.

This design commit contains only this note. No production code, tests, spec, ADR, review record, merge, tag, or
push is part of it.
