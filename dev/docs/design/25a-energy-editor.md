# Design 25A — Energy editor

Status: **design-review, frozen before implementation.** This is a design-only change for
`change/25a-energy-editor`. It adds no production code, no tests, and no project/format/package change. This change
declares `design-review` only; the working review is `.tmp/reviews/25a-energy-editor.md`; no committed review record
is created; the design note is deleted before the merge. The freeze is on top of `main` at `5e5a306`.

This note resolves the energy-editor decisions left open by spec 25: the document/view-model architecture, the
stable and unstable environment surfaces, the filter/enable semantics, the cluster geometry and mini-preview
choice, the site-energy matrix and CSV format, the cost/compile preview data sources and cache, diagnostics
navigation, the cross-editor invalidation, and the acceptance evidence. It is implementable against the existing
24A/24B-slice-1 framework and the existing spec-05/08 preview and compiler services; it adds only the small,
named library and app-boundary seams in §10.

Normative references: [spec 25](../specifications/spec-25-model-editors-energy-lattice-simulations.md),
[spec 05](../specifications/spec-05-energy-model.md), [spec 08](../specifications/spec-08-model-compilation-pipeline.md),
[UI architecture](../development/ui-architecture.md), [UI interaction contract](../development/ui-interaction-contract.md),
[UI visual contract](../development/ui-visual-contract.md), and [ADR 0003](../adr/0003-avalonia-mvvm-stack.md).

## 1. Scope, slice assessment, and non-goals

### 1.1 Spec-25 slice plan

Spec 25 covers three editors. They are separate reviewable areas because they have different models, preview
services, and acceptance criteria; 25A is the only implementation target on this branch.

| Slice | Scope | Hard dependencies | Acceptance mapping (spec 25) |
| --- | --- | --- | --- |
| **25A** | Energy editor: stable and unstable environments, filters, clusters, site energies, cost preview | 24A framework; specs 05/08 preview and compiler; the preview does not run the spec-12 build pipeline | Acceptance 1–6: ceria stable environment, migration-edge cluster, site energies; filters/radial diagram; cluster ring/duplicate rejection; site-energy bulk and CSV; cost preview equals compiler; undo/redo. Test rows: Environments, Filters, Clusters, Site energies, Cost preview, Undo/redo. |
| **25B** | Lattice editor: read-only default building block, occupation exchanges, dopings, doping preview, job-count summary | 24A framework; specs 06/10/11; `ILatticePreviewService`/`JobCountPreview`; shares 25A's preview/card/CSV patterns but not its document contracts | Acceptance 7–8: ceria reduction doping previewed for neutrality; exchanges validate source/target; doping priority/compensation; job count. Test rows: Exchanges, Dopings. |
| **25C** | Simulation editor: KMC/MMC list/detail, common/KMC/MMC settings, transition assignment, simulation preview | 24B slices 2–4 (chains, KMC/MMC transitions); specs 06/10; 25B for doping/job-count preview where needed | Acceptance 9–10: create KMC/MMC simulations with all settings and transitions; zero-field/modulus mismatch and missing transitions caught inline. Test rows: Simulations, Transitions. |

- 25A does not depend on 25B or 25C. Its compile preview compiles the whole project, but it reports only energy
  counts; a project with no simulations/dopings is valid for the energy preview.
- 25B's previews reuse the card/preview patterns established by 25A, not its code contracts. Its design note owns
  the `ILatticePreviewService` contract and the doping-neutrality evidence.
- 25C is blocked by 24B slices 2–4 for chains and the KMC/MMC transition editors. It is not in this branch.
- The `change/16-kmc-resume` work is independent: 25A touches the app view models and the Symmetry/Packages
  preview services only, not the solver, the resume payload, or the `.mcs` contract.

### 1.2 In scope for 25A

- Four energy documents over the shared editor framework:
  - stable environment form (cutoff, filter table, radial ring diagram, live totals, cutoff warning);
  - unstable-environments master-detail over all unstable reference sites (custom vs inherited, per-site
    cutoff/filters, copy-from-another-site, sampled-pair count);
  - clusters master-detail (name, centre, ordered offsets, resolved geometry, 2D mini preview, permutation
    preview, template usage);
  - site-energies form with the shared matrix control (rectangular edit, row/column zero, rectangular
    copy/paste, CSV import/export, non-zero/unstable highlighting, inline validation).
- A shared, editable matrix contract that is read-only for the 24B previews and editable for site energies.
- One shared energy cost/compile-preview panel with debounce, cancellation, document-hash cache, and a
  compile-preview summary.
- One additive Symmetry geometry-preview service for the ring diagram and cluster geometry (the app must not
  re-derive symmetry).
- One additive Packages compile-preview service returning a Packages-owned summary with no `Mocassin.Compilation`
  type in its public surface.
- App-local storage/clipboard boundary extensions for CSV and rectangular paste.
- Small internal framework extensions: a document-shape descriptor, an inspector-detail hook, a generic preview
  scheduler, and a `SiteProjection` extraction.
- Usage-index extensions for site-energy entries and parameterization-template usage.
- Tests, screenshots, and the documentation in §1.5.

### 1.3 Out of scope

- Lattice default building block, occupation exchanges, dopings, doping preview, and job-count summary (25B).
- Simulation list/detail, KMC/MMC settings, transition assignment, and simulation preview (25C).
- Parameterization-template editing, rebase, job templates, and build UI (spec 26). 25A shows template usage
  as information; it does not edit or rebase a template.
- 3D rendering and the 3D viewer (spec 27). The cluster preview is a deterministic 2D projection; "Show in 3D" is
  deferred (§6.7).
- Any solver, KMC-resume, `.mcs`, `.msl`, project-schema, diagnostic-code, manifest, or CLI change.
- Any new package, third-party grid, `Avalonia.Controls.DataGrid`, `TreeDataGrid` Pro, or control dependency.
- Any scientific correction. Preview counts come from the shared spec-05/08 kernels; the editor never re-derives
  them.

### 1.4 Slice assessment and proposed split

25A is larger than one reviewable change. It adds four document surfaces, two first-party controls (editable
matrix, ring diagram), a third-party-free CSV reader/writer, a new public Symmetry API, a new public Packages API,
storage/clipboard boundary methods, framework extensions, cross-editor invalidation, and a broad test matrix. The
24A change was five editors plus the framework; 25A is comparable or larger and carries two new public seams.
A single 50-file review would be weak on the matrix, CSV, and preview evidence.

Recommendation: deliver 25A as two reviewable changes on the same branch or as two branches:

| Sub-slice | Scope | Acceptance |
| --- | --- | --- |
| **25A1 — Environments and filters** | Stable form, filter table/detail, ring diagram, unstable-environments table/detail/copy, live summaries, cutoff warning, `IEnergyGeometryPreviewService.TryCreateShell`, advisory preview scheduler, cost panel foundation | Spec-25 Environments/Filters/Cost-preview (advisory) rows; preview counts; undo/redo; keyboard/accessibility |
| **25A2 — Clusters, site energies, and cost/compile preview** | Cluster table/detail/geometry/mini preview/permutation preview, site-energy matrix/bulk/CSV, full cost panel, `EnergyCompilePreviewService`/controller, usage/inspector integration | Spec-25 Clusters/Site-energies/Cost-preview rows; CSV; preview-vs-compiler; undo/redo; screenshots |

If 25A2 is still too large after 25A1 lands, split at the matrix control: 25A2 clusters and cost/compile preview,
25A3 site energies and matrix/CSV. The owner chooses between the two-change and three-change plan. This note
designs both sub-slices because they share the document architecture; it does not silently narrow the requested
25A scope.

### 1.5 Normative pages in the implementation change

The implementation commit updates:

- `dev/docs/development/ui-architecture.md`: add the four energy document kinds, the descriptor shape, the
  navigation/explorer/command sets, the matrix control, the energy preview controller, and the boundary
  additions.
- `dev/docs/development/ui-interaction-contract.md` §8: record the filter-table and matrix exceptions to the
  one-tab-stop rule, the matrix roving active cell, `Enter`/`Escape` cell editing, and the tab path from the
  selection surface to the detail.
- `docs/user-guide/energy.md`: author the stable/unstable environments, filters, clusters, site energies, and
  the cost/compile preview from the GUI; describe the matrix and CSV workflows.
- `docs/reference/energy.md`: add the matrix/CSV input shape and the preview/compile-preview outputs that are
  user-facing reference facts (not a new project format).
- `docs/tutorials/ceria-model.md`: add an energy section that authors the ceria `2.7 Å` stable environment, the
  `1.5 Å` unstable environment, the `Oxygen migration edge` cluster, and the sparse site energies in the GUI.
- `docs/reference/diagnostics.md` only if a navigation anchor is missing; no new code or anchor is expected.
- `AGENTS.md` §1 and `dev/docs/specifications/README.md` only at the completion of a spec-25 slice; do not claim
  the full spec.

No ADR is required: no irreversible scientific convention, format, or public-API shape is introduced. The
additive Symmetry/Packages services and the document-shape/matrix choices are reversible and recorded here and in
the development pages.

## 2. Settled decisions

These are fixed and are not reopened by this design.

| # | Decision |
| --- | --- |
| D-1 | **Four energy documents, one per model domain**: `stableEnvironment` (form), `unstableEnvironment` (master-detail over unstable sites), `cluster` (master-detail), `siteEnergySet` (form). The explorer gets an `Energy` root. This follows 24B's "each domain is its own tab" and avoids a nested tab/selector. |
| D-2 | **One document-shape seam.** `ModelEditorDescriptor` gains a `Shape` (`MasterDetail`/`Form`). The navigation provider creates the matching document class through `ModelEditorDocumentViewModelFactory`; the structure special-case becomes data, not a string check. |
| D-3 | **The stable environment and site energies are form documents**, like the structure form. Their sub-forms attach to the one `ProjectEditCoordinator` and reuse the `ModelDetailViewModel` error/warning/conflict/Apply surface. They have no table. |
| D-4 | **The unstable table is over all unstable reference sites**, not only authored environments. A row shows `Custom` or `Inherited`; `Customize`/`Inherit` create/remove the authored environment. This matches the spec's "list of unstable sites" and keeps inheritance visible. |
| D-5 | **Filters have no persisted enabled flag.** `InteractionFilter` has four fields. "Enabled" is a form-local staging flag: disabled rows remain in the form for previewing but are not in the committed filter array. Adding a model field would be a format change and is rejected. |
| D-6 | **Filter rows are a nested list plus detail form**, not inline cells. The shared document table framework is for top-level domains; the filter table is an editor-local child collection and follows the same one-tab-stop, `Enter`/double-click, and `Ctrl+N`/`Delete` rules with a dedicated `EnergyFilterTableViewModel`/surface. This is a documented exception, not a second `ModelEditorViewModel`. |
| D-7 | **The radial diagram is a first-party read-only control** fed by the new `IEnergyGeometryPreviewService`. It shows the selected centre's unfiltered shell, the cutoff ring, and the filter membership; the numeric filter table is authoritative and carries the accessibility text. It is not a chart dependency. |
| D-8 | **The cluster mini preview is 2D**, an orthographic projection on a selectable a–b/a–c/b–c plane, using the extracted `SiteProjection` helper. The numeric offset table is authoritative. "Show in 3D" is deferred to spec 27. |
| D-9 | **The site-energy matrix is the shared matrix control** with an optional edit handler. It is a paged matrix (50 sites per page) with a site-name filter, not a general data grid and not a virtualized 2D spreadsheet. The row set is all reference sites; the column set is the union of particles used by a site set or an existing entry, in canonical particle order. Invalid combinations are disabled cells. |
| D-10 | **Matrix copy/paste is TSV over `IClipboardService`; CSV is a rectangular matrix by display names** with the first row `Site,<particle names>` and the first column of site names. Import is replace-all, one undo entry, and rejects the whole file on any error. Names, not stable ids, are used because the matrix is name-labelled; the alternative id format is rejected for v1. |
| D-11 | **The matrix is paged, not virtualized.** The model caps reference sites at 1,000; 50 rows per page is 20 pages, bounded and testable. Columns are bounded by the authored particle count. This satisfies the spec's "virtualization, filters, and paging" risk mitigation without a new 2D control. |
| D-12 | **The energy cost panel has two honest sources.** The advisory panel uses `IEnergyPreviewService.TryCreatePreview` on `(1,1,1)`; the compiled panel uses the new Packages `EnergyCompilePreviewService`. The advisory panel never claims a compiled rule count; the compiled panel labels its counts as compiled. |
| D-13 | **The compile preview is one concrete public Packages service**, no public interface, returning a Packages-owned DTO with no Compilation type. The app's cache uses an internal `IEnergyCompilePreviewSource` seam for tests and an LRU keyed by `ProjectHasher.ComputeDocument`. |
| D-14 | **The advisory preview is debounced 250 ms, off the UI thread, cancellable by version token**; the compile preview is explicit, off the UI thread, cancellable, and shows no partial result. `Saved` never invalidates a preview; `Edited`/`Undo`/`Redo`/`Replaced` do. |
| D-15 | **The geometry preview is a new public Symmetry service**, not a re-derivation in the app. It reuses the existing `EnergyGeometryContext`/`EnergyGeometrySampler` and emits the unfiltered shell with filter membership and the resolved cluster points. The numeric/data table is authoritative. |
| D-16 | **Template usage is informational in 25A.** The usage index attributes group sets to clusters and site overrides to site energies/particles; pair sets are attributed to sites. The template editor/rebase is spec 26. Template usage does not block deletion; deleting energy geometry makes the template stale, and the detail says so. |
| D-17 | **Diagnostics keep their existing domains and codes.** The stable/unstable docs own `stableEnvironment`/`unstableEnvironment` plus `interactionFilter`; the cluster doc owns `cluster`; the site-energy doc owns `siteEnergySet`/`siteEnergyEntry`. No new code, no path-shape change. |
| D-18 | **The pre-apply gate is the shared `EnergyGeometryValidator`**, run synchronously on the candidate model before commit; the Core `ProjectEditor` continues to run `ProjectValidator`. This catches the Symmetry-owned `ENM002`/`ENM009`–`ENM013`/`ENM017`/`ENM019` before the coordinator accepts the edit. |
| D-19 | **No new App UI dependency.** The matrix, ring diagram, and 2D preview are first-party controls. CSV and paste use Avalonia's existing storage/clipboard through new app-local contract methods. |
| D-20 | **One new diagnostic navigation provider owns all six energy domains.** `interactionFilter` and `siteEnergyEntry` route to the owning environment/site best-effort because `ModelPath` carries no item index; the message names the item and the editor-owned check marks the exact row/cell. |

## 3. Architecture and document/view-model layout

### 3.1 Documents, domains, descriptors, and navigation

| Descriptor | Domain | Document kind | Shape | Title | Object noun |
| --- | --- | --- | --- | --- | --- |
| `EnergyStable` | `stableEnvironment` | `model.energyStable` | Form | Stable environment | stable environment |
| `EnergyUnstable` | `unstableEnvironment` | `model.energyUnstable` | MasterDetail | Unstable environments | custom environment |
| `EnergyClusters` | `cluster` | `model.energyClusters` | MasterDetail | Clusters | cluster |
| `EnergySiteEnergies` | `siteEnergySet` | `model.energySiteEnergies` | Form | Site energies | site-energy set |

- `ModelEditorDomains` gains the four descriptors and `AllEnergy`. `All` becomes `AllModel + AllTransitions +
  AllEnergy`; no provider claims `All`. The `Energy` explorer root and the energy command registrar claim
  `AllEnergy`.
- `DocumentKinds` gains the four stable strings. `ModelEditorDescriptor` gains `Shape` with a default of
  `MasterDetail`; the structure descriptor and the two energy form descriptors set `Form`. Existing descriptors
  need no change.
- `ModelEditorNavigationTargetProvider` uses `ModelEditorDocumentViewModelFactory.Create(descriptor, editor)`:
  - `Structure` → `StructureEditorDocumentViewModel` (existing);
  - `EnergyStable` → `EnergyStableEditorDocumentViewModel`;
  - `EnergySiteEnergies` → `EnergySiteEnergiesEditorDocumentViewModel`;
  - every other descriptor → `ModelEditorDocumentViewModel`.
- The energy navigation provider owns `stableEnvironment`, `unstableEnvironment`, `interactionFilter`,
  `cluster`, `siteEnergySet`, and `siteEnergyEntry`. It shares the session/workspace/document/factory/layout
  dependencies of the existing provider and applies `Activate`/`SelectObject`/`FocusProperty`.
- The form documents are still `ModelEditorDocumentViewModel` subclasses, so the document key, dirty marker,
  inspector, and close/dispose path are unchanged.

### 3.2 File and class map

View models (`src/dotnet/Mocassin.App.ViewModels/Editors/Energy/`):

```text
EnergyStableEditorViewModel.cs                 form editor; owns StableEnvironmentFormViewModel + preview
EnergyStableEditorViewModelFactory.cs
EnergyUnstableEditorViewModel.cs               master-detail over unstable CellSite rows
EnergyUnstableEditorViewModelFactory.cs
EnergyClustersEditorViewModel.cs               master-detail over Cluster rows
EnergyClustersEditorViewModelFactory.cs
EnergySiteEnergiesEditorViewModel.cs           form editor; owns SiteEnergyMatrixViewModel + preview
EnergySiteEnergiesEditorViewModelFactory.cs
EnergyStableEditorDocumentViewModel.cs         form document
EnergySiteEnergiesEditorDocumentViewModel.cs   form document

Editors/Navigation/ModelEditorDocumentViewModelFactory.cs   shared descriptor shape -> document class

StableEnvironmentFormViewModel.cs              cutoff, filter table, ring diagram data, summary
UnstableEnvironmentDetailViewModel.cs          custom/inherited, cutoff, filters, copy, sampled pairs
ClusterDetailViewModel.cs                      name, centre, offsets, geometry, mini preview, permutations
ClusterOffsetRowViewModel.cs
ClusterMiniPreviewViewModel.cs
EnergyFilterTableViewModel.cs                  nested filter list/selection/form glue
EnergyFilterRowViewModel.cs
SiteEnergyMatrixViewModel.cs                   matrix data, paging, edit/paste/CSV commands
SiteEnergyMatrixCsv.cs                         CSV parse/write (pure)
EnergyCostPreviewViewModel.cs                  shared cost/compile panel VM
EnergyPreviewController.cs                     advisory scheduler + compile cache/source seam
```

Symmetry (`src/dotnet/Mocassin.Symmetry/Energy/`):

```text
IEnergyGeometryPreviewService.cs
EnergyGeometryPreviewService.cs
EnergyNeighbourShell.cs
EnergyNeighbourPoint.cs
ClusterGeometryPreview.cs
ClusterGeometryPoint.cs
```

Packages (`src/dotnet/Mocassin.Packages/Energy/`):

```text
EnergyCompilePreviewService.cs
EnergyCompilePreview.cs
Internal/CompilePreviewRunner.cs               shared internal validate+compile runner
```

Views (`src/dotnet/Mocassin.App.Views/Editors/`):

```text
Energy/EnergyStableEditorDocumentView.axaml(.cs)
Energy/EnergySiteEnergiesEditorDocumentView.axaml(.cs)
Energy/StableEnvironmentFormView.axaml(.cs)
Energy/UnstableEnvironmentDetailView.axaml(.cs)
Energy/ClusterDetailView.axaml(.cs)
Energy/EnergyFilterTableView.axaml(.cs)
Energy/EnergyRingDiagramControl.axaml(.cs)
Energy/ClusterMiniPreviewControl.axaml(.cs)
Energy/EnergyCostPreviewView.axaml(.cs)
Matrix/MatrixControl.axaml(.cs)                shared read-only/editable matrix presentation
```

Shared view-model additions:

```text
Editors/Matrix/MatrixViewModel.cs
Editors/Matrix/MatrixRowViewModel.cs
Editors/Matrix/MatrixCellViewModel.cs
Editors/Matrix/MatrixCellState.cs
Editors/Matrix/MatrixSelection.cs
Editors/PreviewScheduler.cs                   extracted from StructurePreviewScheduler
Editors/Sites/SiteProjection.cs                extracted from CellSiteDetailViewModel.Preview
```

### 3.3 Shared framework extension points

- **Document shape (D-2).** `ModelEditorDocumentShape` is a new internal enum; `ModelEditorDescriptor.Shape` is an
  additive init/default property. The provider's structure string check is removed. A regression test opens the
  structure document as a form and a particle document as master-detail.
- **Inspector details (§9.3).** `ModelEditorViewModel` gains two protected overrides,
  `GetInspectorDetails(ModelTableRow row)` and `GetInspectorDetails()`, appended by `CreateInspector`. Existing
  editors keep the current output. Energy editors add cutoff/filter/pair/cluster/matrix facts.
- **Preview scheduler (D-14).** `StructurePreviewScheduler` moves to `Editors/PreviewScheduler.cs` with the same
  `TimeProvider`/`IUiDispatcher`/version-token behavior; the structure editor uses the new name. A structure
  preview test stays green. The energy advisory preview and the cluster permutation preview use one scheduler per
  form/detail.
- **Matrix control (D-9).** The 24B slice 2 matrix control was planned but is not implemented. 25A introduces the
  shared `MatrixViewModel`/`MatrixControl` with an optional `IMatrixEditHandler`; the 24B previews later pass
  `null` and render read-only. Spec-24B §4's "read-only" sentence is amended in the 24B slice 2 change (or in
  25A if that change lands first) to "read-only by default; an optional edit handler enables cell editing."
- **Storage and clipboard (D-10/D-19).** `IStorageService` gains `OpenTextAsync`/`SaveTextAsync` for a picked text
  file; `IClipboardService` gains `GetTextAsync`. Implementations live in `AvaloniaStorageService`/
  `AvaloniaClipboardService` and use Avalonia's storage/clipboard APIs. View models stay `System.IO`-free.
- **Usage index (D-16).** `ModelObjectRef` gains stable refs for cluster, site-energy set, stable environment,
  unstable environment, and parameterization template; `ModelUsageKind` gains `ParameterizationTemplate`. The
  index walks site-energy entries and parameterization template energy sets.
- **Site projection (D-8).** The private projection in `CellSiteDetailViewModel.Preview.cs` is extracted to
  `SiteProjection` with the same planes, canvas, margin, normalization, and deterministic order; the site-detail
  output is unchanged and the cluster preview uses the same helper.

### 3.4 Edit path, undo/redo, selection, and diagnostics

- The only write path is `ProjectEditCoordinator.Apply`. A master-detail detail assembles one typed
  `ProjectEditor` operation; a bulk operation (CSV import, rectangular paste, column zero, cluster duplicate) is
  one `BulkEditComposer` fold and one undo entry.
- A form detail derives from `ModelDetailViewModel`, is attached to the coordinator by its form editor, and
  commits through `CommitOperation`. It subscribes to `Coordinator.ProjectChanged` to refresh pickers and to set
  the inline conflict/removed state; it unsubscribes on dispose. The base editor's row reload is a no-op for the
  form's empty table.
- The pre-apply gate (D-18) runs `EnergyGeometryValidator.Validate(candidate.Model)` on the candidate; an error
  returns a `ProjectEditResult` with the original project and the diagnostics, so the coordinator records
  nothing. The form's own field checks keep Apply disabled before that.
- Diagnostics: the editor's `Domains` override includes its owned domains plus `interactionFilter` where
  relevant. The base `DiagnosticSummary` filters the session's validation state; the editor never runs the
  pipeline. Inline errors from `ProjectEditor` rejections and the form's own checks are routed through
  `ErrorMessage`; warnings stay `WarningMessage`.
- Selection: the master-detail documents use the shared `ModelTableViewModel`/`ModelTableSurface` (one tab
  stop, `Enter`/double-click, `Ctrl+N`/`Delete`/`Ctrl+D`). The form documents have no row selection; their
  first actionable field is the cutoff/matrix. The stable form's filter list is a nested selection surface with
  its own one-tab-stop rule.
- Read-only sessions: every Add/Remove/Duplicate/Apply/Import/Paste command is disabled; the form/detail shows the
  shared read-only banner. A forced coordinator call returns `ReadOnly` and changes nothing.

### 3.5 Why this shape

- **One document per model domain** keeps the existing `ModelEditorViewModel<TModel>`/`ModelDetailViewModel`
  selection, usage, diagnostics, and undo plumbing; there is no second selection framework and no nested tab
  level. The four tabs are opened from the `Energy` explorer root, matching the `Model`/`Transitions` roots.
- **Forms where the domain is singleton/matrix** match the delivered structure form and the matrix spec. A
  synthetic one-row table would waste the master pane and abuse Add/Remove; a nested section selector would
  repeat the rejected 24B shape.
- **The filter list is a child** of the stable/unstable environment, not a model domain; a full
  `ModelEditorViewModel` for it would be a shallow second editor. Its interaction rules are still shared and
  tested.

## 4. Stable environment

### 4.1 Form and filter table

`EnergyStableEditorViewModel` is a form with a `StableEnvironmentFormViewModel` (a `ModelDetailViewModel` with
`ObjectId = Guid.Empty`) attached to the coordinator. The form shows:

- cutoff field in Å (the shared `NumericExpression` grammar, invariant culture, positive finite); the candidate
  is the current project's stable environment with the edited cutoff;
- a live totals summary: stable P1 positions, pair images, unique pair tables, estimated memory (the stable-only
  subset of the shared pair preview, §4.3);
- the filter list and detail (§4.1.1);
- the radial diagram (§4.2);
- the cost/compile panel (§8).

Apply builds `new StableEnvironment(cutoff, enabledFilters)` and calls
`ProjectEditor.SetStableEnvironment`; Revert restores the committed cutoff/filters. One Apply is one undo entry.

#### 4.1.1 Filter table and detail

`EnergyFilterTableViewModel` owns the form-local rows and a `SelectedRow`:

| Column | Meaning |
| --- | --- |
| Start | inclusive lower distance in Å |
| End | inclusive upper distance in Å |
| Site A | centre site (stable) / fixed environment site (unstable) |
| Site B | partner site (stable only) |
| Enabled | form-local staging flag; disabled rows are not committed |
| Status | computed error/warning text |

- Add appends a row with `start=0`, `end=0`, the first two distinct stable sites, enabled. Remove removes the
  selected row. Duplicate copies the selected row (including the enabled flag) as a new row. `Ctrl+N`, `Delete`,
  and `Ctrl+D` are the keyboard equivalents; the list is one tab stop.
- Selecting a row shows the small `Start`, `End`, `Site A`, `Site B`, `Enabled` detail form and highlights the
  matching shell points in the radial diagram. `Enter`/double-click focuses the first field. The list is the
  only focus stop; `Tab` moves to the Add footer then the first filter field (the 24A interaction rule).
- Stable rows list stable sites on both sides. Unstable rows pin Site A to the environment site and list stable
  sites for Site B. This is an affordance; the validator still accepts the broader known-site rule.
- Enabled semantics (D-5): unchecked rows remain visible for comparison and preview but are excluded from the
  committed `Filters` array. After Apply, the committed model has only enabled rows, so a disabled row disappears
  on reload. Revert restores the authored rows (all enabled).
- Inline checks: `start >= 0`, `start <= end`, `end <= cutoff` (`ENM003`); distinct known sites (`ENM004`);
  duplicate/mirrored stable filter (`ENM005`, warning); unstable Site A equals the environment site (`ENM004`).
  The exact row/field is marked. Validator diagnostics that name a `start`/`siteAId`/`siteBId` property focus
  the filter section; the message names the row index.

### 4.2 Radial ring diagram

`EnergyRingDiagramControl` renders a read-only polar view for one centre site:

- concentric rings at the cutoff and at the distinct neighbour distances (bucketed to a small display set, with
  a text legend); the cutoff ring is labelled;
- points for every neighbour in the **unfiltered** shell, grouped by resolved site and distance, with a glyph and
  the site/distance in the tooltip and the accessible text table;
- the selected filter's annulus (from `start` to `end`) and the affected site pair highlighted; points whose
  `FilterIndices` contain the selected row are marked as removed by that filter;
- a text summary below the canvas ("Shell at 2.70 Å: 8 images, 4 sites; 2 removed by the selected filter") so
  the diagram is never the only carrier of meaning.

The stable form has a `Diagram centre` picker over stable sites above the control; selecting a filter sets it
to that filter's Site A. The unstable form fixes it to the environment site.

Data source: `IEnergyGeometryPreviewService.TryCreateShell(model, centerSiteId, 1, 1, 1, out diagnostics)` for
the selected centre. The service samples the shell
with the same kernel as compilation and marks filter membership; it does not compile or re-derive symmetry. The
totals summary uses `IEnergyPreviewService.TryCreatePairPreview(...,1,1,1)` filtered to stable–stable pairs, and
`TryCreatePreview` for the total memory; see §4.3.

The control is a first-party `UserControl` with a `Canvas`/drawing pass and a `Mocassin.*` token palette. It is
not a focus stop; the filter list drives the selection. High contrast and font scale use the token roles and the
text summary; no colour-only encoding.

### 4.3 Live neighbour-shell summary

The summary shows:

| Quantity | Source |
| --- | --- |
| Stable P1 positions | `EnergyCostPreview.StableP1PositionCount`, or the stable subset of the compiled positions after a compile |
| Pair images | `PairInteractionPreview` array filtered to stable–stable, `.Length`; the total `EnergyCostPreview.PairImageCount` is labelled "all environments" if shown |
| Unique pair tables | distinct `EnergyId` in the stable–stable filtered preview |
| Estimated table memory | unique stable tables × (authored particle count + 1)² × 8 bytes (the spec-05 formula; +1 is the implicit void), plus the cluster total from `EnergyCostPreview` in the full panel |
| Selected shell | the selected centre's shell point count and distinct sites |

The stable-only filter is a presentation filter over the shared preview; it does not re-sample. The total cost
panel uses `EnergyCostPreview` unchanged. The panel labels the supercell as `(1,1,1) per unit cell`; 25A has no
supercell input.

### 4.4 Cutoff warning

The `ENM002` warning ("cutoff exceeds half the smallest cell dimension") comes from the shared
`EnergyGeometryValidator` on the candidate model; the form shows it inline at the cutoff and in the summary. The
editor does not re-derive the cell dimensions. The warning is advisory; it does not disable Apply. The debounced
preview also reports it; the synchronous Apply gate re-checks it, so a stale display cannot hide it.

### 4.5 Apply gate

`ApplyCore` builds the candidate `ModelDefinition` with the edited environment, runs
`EnergyGeometryValidator.Validate(candidate.Model)`, and returns the original project with the diagnostics if any
is an error. Otherwise it calls `editor.SetStableEnvironment(project, candidate)`. The Core `ProjectEditor`
validator runs `EnergyModelValidator` (`ENM001`, `ENM003`–`ENM008`, ...). A rejection leaves the project, undo
stack, redo stack, save point, and dirty state unchanged; the inline error and Problems channel show the
diagnostics.

## 5. Unstable environments

### 5.1 Table rows, custom and inherited

`EnergyUnstableEditorViewModel : ModelEditorViewModel<CellSite>` projects **every unstable reference site**, not
only authored environments:

`GetModels(project) = project.Structure.Sites.Where(Stability == Unstable)`; `GetId(site) = site.Id.Value`.

| Column | Meaning |
| --- | --- |
| Site | reference-site name |
| Mode | `Custom` or `Inherited` |
| Cutoff | authored cutoff, or `stable (X Å)` when inherited |
| Filters | authored filter count, or `—` when inherited |
| Sampled pairs | unstable–stable images and unique tables for the effective environment |
| Status | row severity badge |

- `Add` creates an authored environment for the selected site with the stable cutoff and no filters (one undo
  entry), or for the first inherited site when no site is selected. If every site is custom, it reports that no
  inherited site remains.
- `Remove`/`Delete` removes the authored environment for a custom row and reverts the site to inherited; for an
  inherited row the row is read-only (`IsReadOnlyObject` returns true) so Remove/Duplicate are disabled and the
  detail offers `Customize`.
- `Duplicate` copies the selected custom environment to the next inherited site (if any) as one undo entry;
  otherwise it reports that no inherited site remains. The detail's copy action is the primary path.
- The table's severity comes from the `unstableEnvironment`/`interactionFilter` diagnostics for the site id.

### 5.2 Detail, inherit, copy, and sampled pairs

`UnstableEnvironmentDetailViewModel` is a `ModelDetailViewModel` keyed by the site id:

- **Inherited** (`project.FindEnvironment(siteId) is null`): read-only explanation "This site inherits the stable
  cutoff and samples unstable–stable pairs only; a cluster centred here needs a custom environment (`ENM007`)."
  `Customize` calls `AddUnstableEnvironment` with the stable cutoff and no filters.
- **Custom**: cutoff field, the same filter table/detail as §4.1.1, and `Inherit stable cutoff` which calls
  `RemoveUnstableEnvironment` (one undo entry) after confirmation. Apply updates the environment.
- **Copy from another unstable site**: a searchable reference picker over other custom environments; `Copy`
  replaces the form's cutoff/filter rows with the selected environment's values (form-local, one Apply). If the
  current site is inherited, the form becomes a candidate custom environment and Apply creates it.
- **Sampled pairs**: `IEnergyPreviewService.TryCreatePairPreview` filtered to `SiteAId == siteId` and a stable
  partner. Show image count, distinct `EnergyId` count, and the first few site/distance rows. For an inherited
  site the shared preview already includes the effective inherited pairs, so the count is the compiler's count.
- The detail's `CanApply` requires a valid cutoff and valid enabled filters; the geometry preview shows the
  `EnergyGeometryValidator` errors, and the synchronous pre-apply gate in §4.5 blocks Apply on any error.

### 5.3 Ring diagram

The unstable form reuses `EnergyRingDiagramControl` with the environment site as the fixed centre. The selected
filter's Site A is fixed; the diagram highlights the matching stable partners. The diagram uses the same
`TryCreateShell` call with the site id.

### 5.4 Validation

- `ENM001`/`ENM003`/`ENM004`/`ENM005` come from the Core validator/editor or the form checks.
- `ENM002`/`ENM006`/`ENM017`/`ENM019` come from `EnergyGeometryValidator` and the pre-apply gate.
- `ENM006` (environment on a stable site, duplicate environment) is shown on the row/detail; the editor does not
  silently delete it.
- `ENM007` (unstable cluster centre without an environment) appears on the cluster row; the unstable table is
  the place to fix it.

## 6. Clusters

### 6.1 Table and add form

`EnergyClustersEditorViewModel : ModelEditorViewModel<Cluster>`:

| Column | Meaning |
| --- | --- |
| Name | user-visible cluster name |
| Centre | centre reference-site name |
| Offsets | surrounding offset count |
| Raw permutations | `ClusterCostPreview.RawPermutationCount` |
| Unique permutations | `ClusterCostPreview.UniquePermutationCount` |
| Status | row severity badge |

- `Add` opens a new-cluster detail form (`IsNew`, a new `ClusterId`, a deterministic default name such as
  `Cluster 1`, no offsets) without committing. Apply is disabled until the centre resolves and 2–8 offsets resolve
  to distinct stable positions;
  `Apply` calls `ProjectEditor.AddCluster` and selects the new row. A half-valid cluster is never added.
- `Remove` deletes the cluster (one undo entry). A template-usage warning is shown; deletion is not blocked.
- `Duplicate` copies the cluster with a new id and unique name (one undo entry).
- The table's severity uses `cluster` diagnostics for the cluster id.

### 6.2 Detail and offsets

`ClusterDetailViewModel` is a `ModelDetailViewModel` keyed by the cluster id:

- **Name**: free text; no uniqueness rule (the id is the identity). The detail shows the stable cluster id in the
  summary for disambiguation.
- **Centre**: a searchable reference picker over all reference sites. If the centre is unstable and has no
  environment, the detail shows `ENM007` and disables Apply.
- **Offset list**: an ordered list of `ClusterOffsetRowViewModel` (Index, A/B/C, Resolved site, Distance, Status).
  Add appends a zero offset; Remove removes the selected; Move up/down reorders (the order is semantic).
- **Offset fields**: three expression-capable fractional fields (the shared `NumericExpression`), plus `Pick
  site`. Picking a site sets the offset to `target.Fractional - centre.Fractional` without trimming; the service
  resolves the nearest periodic image. The numeric row is authoritative.
- **Resolved geometry**: for the candidate centre/offsets, `IEnergyGeometryPreviewService.TryPreviewOffsets`
  returns the resolved P1/site/Cartesian/distance and duplicate/centre-equivalent/filter flags. Each row shows
  the resolved site and distance and the first error; duplicate and ring cases mark the exact rows.
- **Distance/range**: the row shows the distance and whether it is within the centre environment's cutoff; the
  mini preview shows the cutoff ring. `ENM010` remains the authoritative diagnostic.
- Apply updates the cluster (or adds it) through one typed operation; the pre-apply gate in §4.5 runs the shared
  geometry validator.

### 6.3 Geometry preview service (new public Symmetry API)

The app must not re-derive symmetry, and the existing `IEnergyPreviewService` exposes pair/cost data but not
cluster offset resolution or filter membership. Add:

```csharp
namespace Mocassin.Symmetry.Energy;

public sealed record EnergyNeighbourPoint(
    int CenterP,
    CellSiteId SiteId,
    int PartnerP,
    double DistanceAngstrom,
    ImmutableArray<int> FilterIndices);

public sealed record EnergyNeighbourShell(
    CellSiteId CenterSiteId,
    ImmutableArray<int> CenterPs,
    ImmutableArray<EnergyNeighbourPoint> Points);

public sealed record ClusterGeometryPoint(
    int OffsetIndex,
    Fractional3 Offset,
    int P,
    CellSiteId SiteId,
    Cartesian3 Cartesian,
    double DistanceAngstrom,
    bool IsFiltered,
    bool IsDuplicate,
    bool IsCentreEquivalent);

public sealed record ClusterGeometryPreview(
    CellSiteId CenterSiteId,
    int CenterP,
    Fractional3 CenterFractional,
    Cartesian3 CenterCartesian,
    ImmutableArray<ClusterGeometryPoint> Points,
    ImmutableArray<Diagnostic> Diagnostics);

public interface IEnergyGeometryPreviewService
{
    EnergyNeighbourShell? TryCreateShell(
        ModelDefinition model,
        CellSiteId centerSiteId,
        int cellCountA,
        int cellCountB,
        int cellCountC,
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

- `TryCreateShell` uses the effective environment of the centre site (stable for a stable site, authored or
  inherited for an unstable site), samples the unfiltered shell for **every P1 position of that reference site**
  (`CenterPs`; a stable site can expand to an orbit), tags each image with its `CenterP`, and marks the indices of
  the environment filters that would remove each point. The ring diagram aggregates the points by site/distance;
  the shell is not silently reduced to one representative P. It returns the diagnostic list; invalid
  structure/cell/catalog data returns `null` with diagnostics.
- `TryPreviewOffsets`/`TryPreviewCluster` resolve the centre and ordered offsets through the same
  `EnergyGeometryContext`, mark duplicate/centre-equivalent/filtered points, and return the diagnostics
  (`ENM007`, `ENM009`–`ENM011`). The duplicate/centre-equivalent classification is extracted from
  `EnergyGeometryValidator` into an internal `ClusterGeometryClassifier` used by both the validator and the preview
  service, so the editor and the validator cannot disagree; it is not a second rule. A geometry that cannot be
  drawn returns `null`; a drawable geometry with diagnostics returns the preview plus diagnostics so the editor can
  mark the row.
- The cluster preview uses the representative centre P1 position (the canonical first); the offsets are relative
  to the reference site and the compiler expands the symmetry, so the numeric offset table, not one P image, is
  authoritative.
- The service is stateless, deterministic, and pure; it never compiles, writes, or caches a compiled model. It is
  registered as a singleton with `IEnergyPreviewService`.
- `PublicAPI.Unshipped.txt` gains the types/members; XML docs are required; no `Mocassin.Compilation` type
  appears. Tests cover the ceria cluster, duplicate/ring cases, filter membership, and preview-vs-compiler
  agreement for the shell/offset positions.

### 6.4 Mini 2D preview

`ClusterMiniPreviewViewModel` projects the centre and resolved points with the extracted `SiteProjection` helper
on a–b/a–c/b–c. `ClusterMiniPreviewControl` draws:

- the centre and surrounding points, each with a glyph (stable/unstable) and a site label;
- the centre cutoff ring and the distance to each point;
- a highlight for the selected offset row and a warning glyph for duplicate/ring/filtered points;
- a text summary ("3 points, distances 2.10–2.70 Å; 1 duplicate") as the accessible equivalent.

The preview is read-only and not a focus stop; the offset list/detail drives selection. The numeric table is the
authoritative representation. The control uses the `Mocassin.*` tokens and the 4 px card rhythm.

### 6.5 Permutation preview

The cluster detail asks the shared `IEnergyPreviewService.TryCreatePreview(candidateModel, 1, 1, 1, ...)`
(debounced) and finds the `ClusterCostPreview` by `ClusterId`:

- raw permutations = centre particle count × product of the surrounding set sizes (spec-05 formula);
- unique permutations = Burnside count from the shared reduction; table size = unique × 8 bytes;
- `ENM012`/`ENM013`/`ENM020`/`ENM021` warnings/errors inline;
- suggestions: fewer offsets, smaller occupation sets, a shorter-range environment; the text is derived from
  the counts, not a new rule.

If the candidate model has an error, the preview returns null + diagnostics; the panel shows "Preview
unavailable" and the diagnostics, never a partial count.

### 6.6 Identity, name, and template usage

- The `ClusterId` is the stable identity; it is shown in the detail summary and used by the usage index.
  Names are user-facing and need not be unique; duplicate names are allowed and the id disambiguates.
- `GroupEnergySet.ClusterId` attributes a parameterization template to the cluster. The usage index adds a
  `ParameterizationTemplate` entry; the detail/inspector shows "Used by N parameterization templates". The
  template editor is spec 26; the entry is informational in 25A. Deleting the cluster is not blocked; the detail
  warns that existing templates become stale, and the undo entry restores the cluster.

### 6.7 "Show in 3D" deferral

25A adds no 3D action. The cluster detail's `ClusterId`/centre/offset model path is the stable handle spec 27
needs; spec 27 adds a `Show in 3D` command that navigates the viewer with the cluster highlighted. The design
note records the deferral; 25A's mini preview is 2D. If the owner wants a visible placeholder, a disabled
`Show in 3D` button with the explanation "3D viewer arrives in spec 27" is acceptable, but it is not required and
is not part of the acceptance.

## 7. Site energies

### 7.1 Matrix data shape

`SiteEnergyMatrixViewModel` builds the matrix from the current project:

- **Rows**: every reference site in canonical site order (the site table order).
- **Columns**: the union of particles referenced by any site's particle set or any existing site-energy entry, in
  canonical particle order, plus a `Void` column only when an existing entry references `ParticleId.Void` (so a
  loaded invalid entry can be cleared). The implicit void is otherwise not a column.
- **Cell**: the `SiteEnergySet` entry value for the site/particle; missing = 0 eV.
- **Valid combination**: the particle is in the site's particle set. A valid cell is editable; an invalid cell is
  disabled (`—`) and not editable. A loaded entry in an invalid cell is shown in the invalid-entries card (§7.6)
  and is not silently dropped.
- **Row heading**: site name plus a `stable`/`unstable` glyph and, for an unstable site, a `barrier` marker.
  Site energies on an unstable site are the fixed-migration-barrier mechanism; the marker is text + glyph, never
  colour-only.
- **Non-zero**: a non-zero cell shows its value in strong text and has the accessible name "non-zero"; zero cells
  show `0` muted. The visual contract's non-zero/unstable highlighting is thus text/glyph, not colour alone.

Paging: 50 rows per page, a site-name filter, `Page X of Y` and Prev/Next. Copy/paste is within the current page;
CSV covers the whole matrix. The row label column is pinned; the cell area scrolls horizontally with the
`scroll-gutter-both` class when many particles are present.

### 7.2 Matrix control contract and interaction

The shared contract (`Editors/Matrix`):

```csharp
internal enum MatrixCellState { Normal, Highlighted, UnstableBarrier, Invalid, Disabled, Selected }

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
    // title, accessible name, row/column labels, rows, notes, active cell, IsReadOnly (handler is null)
}
```

- The 24B read-only previews construct a `MatrixViewModel` with no handler; the control renders the labels and
  cells with a table role and no selection/editing.
- The site-energy matrix supplies a handler. The control keeps one tab stop: arrow keys move the active cell
  (including over disabled cells), `Home`/`End` move within the row, `Ctrl+Home`/`Ctrl+End` move to the matrix
  corners, `Shift+arrows` extend a rectangular selection, `Enter` opens the inline cell editor, `Escape` cancels,
  `Tab` leaves the matrix. `Ctrl+C`/`Ctrl+V` use the handler and clipboard. The inline editor is a single-line
  `TextBox` parsed by `NumericExpression`; it commits on `Enter`/focus loss and cancels on `Escape`.
- Accessibility: the matrix has a table role and a name; row/column counts and the active cell
  ("Site O, particle Vc, energy -0.5 eV") are announced; a disabled cell is announced as "not available"; an
  invalid cell carries its error. The control's focus ring uses `FocusBrush` with thickness; the active cell is
  not colour-only (ring + value). The 24B §4 constraint applies: if the pinned Avalonia version cannot expose the
  table role through a custom peer, implementation stops rather than shipping a different role.
- The control is a `UserControl` with a header `Grid` and a paged `ItemsControl`/`ListBox` of row view models
  (bounded, no 2D virtualization). It is not a `ModelTableSurface` (no sorting/column policy) and not a data grid.

### 7.3 Bulk actions

- **Zero row**: clears every entry for the active row's site (`SetSiteEnergies` with an empty/cleared set or
  `ClearSiteEnergies`), one undo entry. If already zero, the command is a no-op.
- **Zero column**: clears the active particle's entry across every site; one `BulkEditComposer` fold and one undo
  entry.
- **Copy**: the rectangular selection (default the active cell) is written to the clipboard as TSV, invariant
  round-trip values, row-major, no header. **Paste**: reads TSV at the active cell's top-left; each cell is
  parsed; a value outside `[-100, 100] eV`, a non-finite value, a disabled/invalid cell, or a rectangle that
  crosses the matrix/page boundary rejects the whole paste with a message naming the first offending cell; no
  partial apply. A successful paste is one `BulkEditComposer` fold over the affected sites and one undo entry.
- Empty/zero cells in the paste mean 0 (remove the entry). The copy of a zero cell writes `0`; the copy of a
  disabled cell writes an empty field. A paste that targets a disabled or invalid cell is rejected in full, so a
  rectangular paste cannot silently change geometry; the user pastes into a smaller valid rectangle.

### 7.4 CSV import and export

**Format (D-10).** Rectangular matrix, UTF-8 without BOM on export (BOM accepted on import), RFC 4180 quoting,
`\r\n` on export and `\n`/`\r\n`/`\r` accepted on import, invariant culture, energies in eV.

```text
Site,O2-,Vacancy
Ce,
O,-0.5,0
O transition,,1.25
```

- Header: literal `Site` then the current column particle names in matrix order. A name containing a comma,
  quote, or newline is quoted per RFC 4180.
- Rows: site name then one cell per column. A non-zero entry exports as an invariant round-trip value (`R`); a
  zero/missing entry exports as empty. A valid `0` is indistinguishable from missing (both are 0 eV). An invalid
  combination exports empty; loaded invalid entries are not exported and are listed in the invalid-entries card.
- Import: the header must match the current matrix columns and site names exactly; unknown/duplicate/missing
  names, a wrong cell count, a non-empty value for an invalid combination, a non-finite value, or a value outside
  `[-100, 100] eV` is an error with the line/row/column/name. Empty means 0.
- **Error handling**: parse the whole file and collect every error; if any error exists, change nothing, show the
  error list, and create no undo entry. On success, replace all authored site energies (clear sites with no
  entries, set the rest) as one `BulkEditComposer` fold and one undo entry. The button/label says
  "Import (replace all)" and the panel explains that the undo restores the previous matrix.
- Round-trip: export → import with no edits produces the same model values. A renamed site/particle makes the old
  header fail with a clear message; the user re-exports. Site and particle names are unique in a valid project
  (the Core validators reject duplicates), so the header is unambiguous; a loaded invalid project with a
  duplicate name is rejected with the validator's name error rather than guessed.
- Encoding/units are explicit in the user guide and the import error text. The CSV is user data, not a project
  format; it is not in `contracts/manifest.json`.

File access goes through the new `IStorageService.OpenTextAsync`/`SaveTextAsync`; the parse/write logic lives in
the pure `SiteEnergyMatrixCsv` class and is unit-tested without a UI. The file size is bounded (for example, a
32 MiB cap and a row/column cap matching the model limits) before parsing; an over-limit file is an error.

### 7.5 Inline validation and highlighting

- Cell parse errors, range errors (`ENM015`), and invalid-combination errors are shown on the cell (`Error`,
  accessible name) and in the form summary.
- `ENM016` (particle cannot occupy the site) from loaded data is a warning on the invalid-entries card; a
  newly authored invalid cell is prevented, not warned.
- Unstable-site rows carry the `barrier` marker; a non-zero barrier cell is highlighted with the marker and its
  value.
- Apply builds the sparse `SiteEnergySet` entries for every site with non-zero values, runs the Core editor
  `SetSiteEnergies` per affected site in one `BulkEditComposer` fold (or `ClearSiteEnergies` for cleared sets),
  and records one undo entry. `ENM014`/`ENM015` reject; `ENM016` is a warning and does not block.

### 7.6 Invalid entries

Loaded entries whose site/particle is unknown or not a valid combination are shown in an "Invalid entries" card
with the raw id/name, the diagnostic, and a `Clear` action. They are not part of the editable matrix and are not
silently dropped by Apply (the Apply preserves them unless the user clears them, or the Core editor rejects them
as errors). If the Core validator rejects an unknown particle (`ENM014`), the editor shows the diagnostic and the
clear action; the user must clear it before the matrix can commit. This keeps loaded invalid data visible and
undoable instead of hiding it.

## 8. Cost preview and compile preview

### 8.1 Advisory panel

`EnergyCostPreviewViewModel` wraps a shared `EnergyPreviewController` and renders:

| Row | Source |
| --- | --- |
| Stable P1 positions | `EnergyCostPreview.StableP1PositionCount` |
| Pair images | `EnergyCostPreview.PairImageCount` |
| Unique pair tables | `EnergyCostPreview.UniquePairInteractionCount` |
| Clusters | `EnergyCostPreview.ClusterCosts.Length` |
| Unique permutations | sum of `ClusterCosts[].UniquePermutationCount` (and per-cluster rows) |
| Estimated memory | `EnergyCostPreview.EstimatedMemoryBytes` (human-readable) |
| Estimated rules | `—` until a compile; then the compiled `RuleCount` (labelled compiled) |

The panel labels the advisory counts "advisory, per unit cell (1,1,1)"; it never claims a compiled count. The
cluster per-row raw/unique counts are shown in the cluster detail; the panel shows the totals and the largest
clusters. A null preview shows the diagnostics and "Preview unavailable", not zeros.

### 8.2 Debounce and cancellation

- Advisory: `PreviewScheduler` (the extracted structure scheduler) debounces 250 ms on `TimeProvider`, runs
  `IEnergyPreviewService.TryCreatePreview`/`TryCreatePairPreview` off the UI thread, and posts only the newest
  result through `IUiDispatcher`. A newer edit increments the version token and discards the older result. The
  preview service's own cache is keyed by the energy/structure/model hashes and cell counts, so repeated calls
  are cheap and deterministic.
- Compile: an explicit `Compile preview` command creates a `CancellationTokenSource`, runs the controller off the
  UI thread with an indeterminate progress/cancel state, and posts the result. Cancel throws
  `OperationCanceledException` through the source; the panel says "Cancelled" and clears the compiled summary
  (see §8.4). No partial result is shown.
- Both schedulers are disposed on document close; the compile CTS is cancelled on dispose. The harness's
  handler-count baseline catches leaks.

### 8.3 Compile preview service and DTO

New public Packages surface:

```csharp
namespace Mocassin.Packages.Energy;

public sealed record EnergyCompilePreview(
    string? ModelSignature,
    long StablePositionCount,
    long PairImageCount,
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

- `Create` runs the pure `ProjectValidationService.Validate(project)` first. On errors it returns
  `ModelSignature = null`, zero counts, and the diagnostics, and does not invoke the compiler.
- On success it compiles the whole project with a stateless `ModelCompiler` (through the internal
  `CompilePreviewRunner`) and maps the compiled model counts. It writes nothing, applies no parameterization,
  returns no `Compilation` type, and is deterministic for a snapshot.
- Cancellation passes to the compiler and throws `OperationCanceledException`; no partial DTO is returned. A
  compiler failure returns a null signature with the compiler diagnostics.
- The internal `CompilePreviewRunner` (validate + compile) is shared with 24B slice 5's transition preview later;
  it is internal and not a public interface. The app's `IEnergyCompilePreviewSource` production adapter calls the
  public service; the internal controller uses it for tests.
- `PublicAPI.Unshipped.txt` gains the record/members and XML docs; a boundary test reflects over the public
  `Mocassin.Packages.Energy` surface and fails if any signature mentions `Mocassin.Compilation`.
- Spec 25's "compiled model summary from spec-08" is this DTO plus the spec-08 count projection; the panel does
  not link to a raw JSON view (the app has no Compilation reference).

### 8.4 Cache and staleness

- One app-internal `EnergyPreviewController` (singleton) owns the compiled LRU and the compile
  `CancellationTokenSource`/in-flight task. It does not own the advisory scheduler: each
  `EnergyCostPreviewViewModel` owns one `PreviewScheduler` and calls the controller's advisory method, so the
  debounce is per visible panel.
  - The compiled LRU is bounded to four `EnergyCompilePreview` entries keyed by
    `ProjectHasher.ComputeDocument(project)` (the spec says "last compiled model keyed by document hash").
  - The compile CTS/task is shared by all panels; a new request joins the in-flight task or cancels it when the
    document hash changed.
- `EnergyCostPreviewViewModel.IsStale` compares the current document hash to the cached entry's hash. `Edited`,
  `Undo`, `Redo`, and `Replaced` refresh the hash; `Saved` does not. A stale panel **clears the compiled counts**
  and shows "Stale — compile again", so it never presents old counts as current. The advisory panel recomputes
  automatically.
- The cache is keyed by the document hash, not the `Project` reference, so a reload/recovery with the same content
  reuses the entry and a new content does not. A hash collision is cryptographically negligible; a cache hit also
  checks the signature/count fields for sanity.
- The controller serializes compiles: a second request while one is in flight awaits/returns the same task; a new
  document hash cancels the old compile and starts the new one. The production source is injectable for the
  counting test.

### 8.5 Diagnostics and no partial result

- Advisory: null preview + diagnostics on invalid data; the panel shows the diagnostics and no counts.
- Compiled: null signature + diagnostics on validation/compiler failure; the panel shows the diagnostics and no
  counts. Cancellation is a separate "Cancelled" state, not a failure.
- The diagnostics keep their `ENM`/`STR`/`TRN`/`CMP` codes and paths; the panel shows code/message/path and
  navigates through the existing Problems/navigation providers. The panel does not claim a compiler stage.
- The compile preview never changes the project, undo stack, save point, or dirty state.

### 8.6 Preview-vs-compiler mapping

The acceptance test (and the panel after a compile) uses the mapping:

| Advisory | Compiled |
| --- | --- |
| `StableP1PositionCount` | stable positions in `CompiledModel.Structure.Positions` |
| `PairImageCount` | `CompiledEnergyModel.PairGeometries.Length` (equal to `TryCreatePairPreview().Length`, the spec-08 cross-check) |
| `UniquePairInteractionCount` | `CompiledEnergyModel.PairTables.Length` (distinct `EnergyId`) |
| `ClusterCosts[i].UniquePermutationCount` | the matching `CompiledClusterTable.OccupationCount` |
| `EstimatedMemoryBytes` | advisory only; no compiled equivalent |
| `—` (advisory) | `CompiledEnergyModel.ClusterTables.Length`, `ClusterOccupationCount`, `RuleCount`, `CollectionCount`, `SimulationCount` |

The existing `PairPreviewCrossCheckTests`/`ClusterCompilationTests` pin the first four; 25A adds a GUI acceptance
test that runs the real compiler on `samples/ceria/ceria.mocprj` (and `barium-zirconate`) and compares the panel's
DTO values, not a hard-coded count. The panel shows both columns after a compile, so a reader can see the
agreement.

## 9. Cross-editor behavior

### 9.1 Invalidation and banners

- The base `ModelEditorViewModel` reloads rows on `ProjectChanged` and refreshes options. The energy editors
  override `RefreshOptions` to rebuild site/particle pickers, the filter site lists, the cluster centre picker,
  and the matrix columns. An open form/detail whose object changed shows the inline conflict; a removed
  dependency disables Apply and explains it.
- A structure/cell/space-group edit changes the geometry hashes; the geometry and cost previews recompute and
  the compile cache is stale. A particle/set edit changes the matrix columns and valid cells; site-energy
  entries for a removed particle are blocked by the usage index or shown as invalid. A site stability change can
  invalidate an unstable environment (`ENM006`) or a cluster centre (`ENM007`); the affected document shows the
  diagnostic and the row badge after the validation debounce.
- Energy edits update the other open energy documents because they share the session/coordinator; the shared
  controller's cache is invalidated by the document hash.
- The usage banner and "Show usages" are the shared base behavior; the energy editors add the usage-index
  entries in §9.4.

### 9.2 Problems integration and navigation

- The energy documents' `Domains`:
  - stable: `stableEnvironment`, `interactionFilter`;
  - unstable: `unstableEnvironment`, `interactionFilter`;
  - clusters: `cluster`;
  - site energies: `siteEnergySet`, `siteEnergyEntry`.
- The shared `DiagnosticSummary` filters the validation state to those domains; "Open Problems" is the existing
  channel. The editor does not run the pipeline or duplicate diagnostics.
- The energy navigation provider:
  - `stableEnvironment` → stable document, focus `cutoff`/the property;
  - `unstableEnvironment` → unstable document, select the site id, focus the property;
  - `interactionFilter` → open the unstable document and select the environment when the path's Site A is an
    unstable environment site; otherwise the stable document. Focus the filter table; select the first row
    matching the diagnostic's site/property. The message names the filter index (the path has no index).
  - `cluster` → cluster document, select the cluster id, focus the property;
  - `siteEnergySet` → site-energy document, focus the matrix row/columns for the site id;
  - `siteEnergyEntry` → site-energy document; select the first site with an entry for the path's particle id and
    focus the matching cell; if none, focus the matrix and show the diagnostic. The message names the site when
    the validator has it. This is the same path-granularity limitation 24B recorded; the editor-owned checks mark
    the exact cell.
- A stale path returns `null`; the shell reports it. An unknown domain still writes the existing information
  notice.

### 9.3 Inspector summary

The shared `CreateInspector` gains the detail hook (§3.3). The energy editors add:

- stable: cutoff, filter count, stable P1/pair/unique/memory totals, selected shell;
- unstable: custom/inherited count, selected site cutoff/filters/sampled pairs;
- clusters: selected centre, offset count, raw/unique permutations, template usage;
- site energies: site count, column count, non-zero entries, invalid entries, selected cell.

The no-row form documents use the no-argument hook; the master-detail documents use the row hook. The base name/
usage/severity summary is unchanged.

### 9.4 Usage-index extensions

`ModelUsageIndex` gains:

- The existing anonymous `ModelObjectRef.Energy()` entries for site-energy sets and unstable environments are
  replaced by the stable `SiteEnergySet(siteId)`/`UnstableEnvironment(siteId)` refs; a filter-only reference stays
  a pair of site refs and the filter row is focused by the diagnostic message. A stable environment reference is
  `StableEnvironment()`.
- `SiteEnergyEntry.ParticleId` → particle reference. A particle delete is blocked when a site energy uses it; the
  Core validator also rejects an unknown particle (`ENM014`).
- Parameterization-template usage:
  - `GroupEnergySet.ClusterId` → cluster reference (`ParameterizationTemplate` entry);
  - `SiteEnergyOverride.SiteId`/`ParticleId` → site-energy set and particle references;
  - `PairEnergySet.CenterSiteId`/`PartnerSiteId` → site references ("Parameterization pair energies").
- New `ModelUsageKind.ParameterizationTemplate`; the entry's `Reference` is the template
  (`ModelObjectRef.ParameterizationTemplate(id)`), `DisplayName` is the template name. The template editor/
  navigation is spec 26; the shell's unknown-domain notice is the documented result of "Go" until then. The
  cluster/site detail shows the usage as information, not a block.
- Cluster offsets are **not** attributed to sites. The offset is resolved geometry, not an authored site
  reference; the 24A usage-index contract deliberately counts only cluster centre sites. A site delete/stability
  change can invalidate an offset, which the cluster geometry preview shows as `ENM010`; the site-deletion
  energy cascade only removes clusters centred on the site, so it must not offer a cascade that would leave an
  offset invalid. This limitation is recorded and tested.

### 9.5 What is deferred

- 25B: default building block, exchanges, dopings, doping preview, job-count summary.
- 25C: simulation editor, KMC/MMC settings, transition assignment, simulation preview, zero-field/missing-
  transition checks.
- 26: parameterization-template editor/rebase, job templates, build UI; 25A's template usage is read-only.
- 27: 3D viewer and "Show in 3D"; 25A's mini preview is 2D.
- 24B slices 2–5: chain builder, KMC/MMC editors, their matrix previews, and the transition compile preview. 25A
  introduces the matrix control and `SiteProjection` helper they will reuse; it does not implement their editors.
- 24A follow-ups: row drop and initial-focus assertions stay with the framework follow-up/spec 25 per spec 24B
  §8; 25A adds the filter/matrix focus tests it needs.

## 10. Library and app-boundary changes

### 10.1 Symmetry

- Add `IEnergyGeometryPreviewService`, `EnergyGeometryPreviewService`, and the four DTOs in §6.3.
- Reuse `EnergyGeometryContext`, `EnergyGeometrySampler`, `PeriodicGeometry`, `UnitCellVectorEncoder`, and
  `IsFiltered`; extract the duplicate/centre-equivalent classification into the internal
  `ClusterGeometryClassifier` shared with `EnergyGeometryValidator`; do not add a second sampler or compiler.
- Register the service as a singleton in `AddMocassinModelEditors`.
- `PublicAPI.Unshipped.txt` and XML docs; `verify.sh code` builds it and the API analyzers enforce the list.

### 10.2 Packages

- Add `Mocassin.Packages.Energy.EnergyCompilePreviewService` and `EnergyCompilePreview` in §8.3.
- Add the internal `CompilePreviewRunner` (validate + `ModelCompiler` + map) for 24B slice 5 reuse.
- No `Mocassin.Compilation` type in the public surface; a reflection boundary test.
- `PublicAPI.Unshipped.txt` and XML docs.

### 10.3 App-local boundaries

- `IStorageService`: `OpenTextAsync(title, extension, cancellationToken)` and
  `SaveTextAsync(suggestedName, extension, text, cancellationToken)`, implemented by `AvaloniaStorageService`.
- `IClipboardService`: `GetTextAsync(cancellationToken)` for paste, implemented by
  `AvaloniaClipboardService`; `SetTextAsync` already exists.
- Tests use recording storage/clipboard fakes; the view models stay `System.IO`-free and the architecture token
  test stays green.

### 10.4 Framework extensions

- `ModelEditorDocumentShape` + `ModelEditorDescriptor.Shape` + `ModelEditorDocumentViewModelFactory`.
- `ModelEditorViewModel.GetInspectorDetails` hooks.
- `Editors/PreviewScheduler` extraction (same behavior/name update in the structure editor).
- `MatrixViewModel`/`MatrixControl` with the optional edit handler (the 24B read-only preview uses no handler).
- `ModelObjectRef`/`ModelUsageKind` additions and the usage-index walk.
- `SiteProjection` extraction from `CellSiteDetailViewModel.Preview.cs`.

Each extension has a regression test; existing 24A/24B tests stay green. No marker type or public app API changes;
`Mocassin.App.ViewModels`/`Mocassin.App.Views` stay internal-only.

### 10.5 No format, schema, CLI, or dependency change

- No `ModelDefinition`/JSON/schema/`schemaVersion` change; the filter enabled flag is form-local and the CSV is
  user data.
- No new or changed diagnostic code; no manifest change.
- No CLI or solver change; no new package or third-party control.
- The project remains pre-release; the additive public APIs follow the existing spec-05/08 contracts.

## 11. Tests and acceptance evidence

### 11.1 Named headless tests

New test files under `src/dotnet/Mocassin.App.Tests/Editors/Energy/` (or the matching folders) and the existing
suites:

| Test class | Assertions |
| --- | --- |
| `EnergyStableEditorTests` | Cutoff edits commit one undo entry; filter add/remove/duplicate/enable; `ENM001`/`ENM003`/`ENM004`/`ENM005`/`ENM002` inline; Revert restores; filter table one tab stop and `Home`/`End`+`Tab` reaches the filter detail; the radial data matches the shell service; the ring highlight follows the selected filter. |
| `EnergyUnstableEditorTests` | The table lists every unstable site with custom/inherited mode; Customize adds an environment with the stable cutoff; Inherit removes it; copy-from-site copies cutoff/filters; sampled-pair counts equal the filtered pair preview; Remove disabled for inherited; one undo entry per action. |
| `EnergyClusterEditorTests` | Add opens an uncommitted form and applies only a 2–8-offset valid cluster; offset add/remove/move; fractional and pick-site entry agree; duplicate/ring/filtered offsets show `ENM009`/`ENM010`/`ENM011` and block Apply; the centre picker rejects an unstable centre with no environment (`ENM007`); raw/unique permutation counts equal the preview; apply/undo one entry; duplicate copies. |
| `EnergySiteEnergyMatrixTests` | Matrix rows/columns/valid cells; non-zero and unstable-barrier highlighting; row/column zero; rectangular copy/paste; invalid/disabled-cell rejection; invalid entries card; one undo entry per bulk action; paging/filter; matrix table role/name/active-cell announcement. |
| `EnergySiteEnergyCsvTests` | Export/import round-trip equals the model; header/name/row/column/range/invalid-combination errors are all reported and change nothing; replace-all is one undo entry; UTF-8/BOM/CRLF; over-limit file rejected. |
| `EnergyPreviewTests` (or `EnergyCostPreviewTests`) | Advisory counts equal `IEnergyPreviewService`; compile DTO counts equal the real compiler on ceria/barium zirconate; one compile per document hash; stale after edit, `Saved` does not stale; cancellation leaves the project and panel unchanged; failure shows diagnostics and no counts. |
| `EnergyGeometryPreviewTests` (Symmetry) | Shell points match the pair preview/compiled pair geometries; filter membership matches `IsFiltered`; cluster preview resolves the ceria cluster; duplicate/ring/filtered points; invalid data returns diagnostics/null. |
| `EnergyCompilePreviewServiceTests` (Packages) | Real compiler counts; validation first; no Compilation type in the public surface; deterministic; writes nothing; pre-cancelled token throws; failure returns null signature + diagnostics. |
| `EnergyNavigationTests` | Each energy domain opens/selects/focuses; `interactionFilter` routes stable/unstable; `siteEnergyEntry` selects the first matching site/cell; stale id returns null; the energy documents are registered once. |
| `EnergyUndoTests` | Undo/redo across every environment/filter/cluster/site-energy/matrix/CSV edit; save point intact; bulk actions one entry; `Replaced` discards forms and rebuilds. |
| `EnergyReadOnlyTests` | Add/Remove/Duplicate/Apply/Import/Paste disabled; banner rendered; coordinator never called; forced Apply returns `ReadOnly`. |
| `EnergyRefreshTests` | Foreign structure/particle/site edits refresh pickers/matrix; the open object shows conflict/removed; `Saved` does not rebuild; `Replaced` rebuilds; a stale compile is cleared. |
| `EnergyAccessibilityTests` | Names on every control; matrix table role/active cell; filter table list role; ring/preview text alternative; stability/barrier glyph plus word; splitter named; 4 px card rhythm; one tab stop on each selection surface. |
| `EnergyScreenshotTests` | Light/dark/high-contrast captures of the stable form, filter/diagram, unstable detail, cluster detail/mini preview, site-energy matrix, cost/compile panel, narrow window. |
| `EnergyPerformanceTests` | 1,000-site matrix pages bounded; filter/cluster preview debounced and superseded; compile preview cancels; no absolute-duration assertion. |
| `EditorIntegrationTests` additions | The `Energy` explorer root opens all four documents; structure still opens as a form; the matrix read-only preview mode still used by a 24B fixture when present. |

### 11.2 Preview-vs-compiler acceptance

`EnergyPreviewAcceptanceTests` loads `samples/ceria/ceria.mocprj` and `samples/barium-zirconate/barium-zirconate.mocprj`,
opens the energy documents, and asserts the panel's advisory DTO equals the `IEnergyPreviewService` values and the
panel's compiled DTO equals the real compiler through `EnergyCompilePreviewService` (stable positions, pair
geometries/tables, cluster tables/occupations, rules/collections/simulations). It does not hard-code ceria counts;
it asserts equality and uses the existing `PairPreviewCrossCheckTests`/`ClusterCompilationTests` as the independent
oracle. A second case edits the ceria cutoff/filters and re-runs the compile; the counts change and the
advisory/compiled equality still holds.

### 11.3 Filters, clusters, and CSV

- Filters: add/remove/duplicate/enable; a disabled row is previewed but not committed; the radial shell marks the
  selected filter's points; a stable filter removes both directions; an unstable filter is one-directional;
  duplicate/mirror warning.
- Clusters: 2–8 offsets; duplicate offset (`ENM009`), centre-equivalent (`ENM011`), filtered/out-of-range
  (`ENM010`) block Apply; the mini preview and numeric table agree; permutation counts match the preview; the
  cluster add form never commits a half-valid cluster.
- CSV: matrix round-trip; every error class; no partial apply; one undo entry; the clipboard TSV rectangle
  matches the matrix values.

### 11.4 Undo/redo and save point

Every environment/filter/cluster/site-energy action is one `ProjectChange`; a bulk action is one entry; a
rejected pre-apply gate or CSV import creates no entry; undo/redo restores the exact authored values and the save
point remains correct. `Replaced` discards uncommitted forms and rebuilds from the new snapshot.

### 11.5 Keyboard and accessibility

- Each selection surface is exactly one tab stop; `Home`/`End`+`Tab` reaches the detail/first field; `Enter`/
  double-click activates; `Ctrl+N`/`Delete`/`Ctrl+D` are the document commands. The filter list follows the same
  rule with the Add footer; the matrix uses the roving active cell and leaves on `Tab`.
- Matrix: arrow/`Home`/`End`/`Ctrl+Home`/`Ctrl+End`/`Shift+arrows`/`Enter`/`Escape`/`Ctrl+C`/`Ctrl+V`; the active
  cell and errors are announced; the table role and row/column labels are present.
- The ring diagram and mini preview are read-only and have text equivalents; stability/barrier state is a glyph
  plus a word, never colour-only.
- The splitter is the 4 px editor splitter with the shared focus adorner and keyboard resizing.

### 11.6 Screenshot and visual coverage

`EnergyScreenshotTests` captures the four documents at light/dark/high contrast, 1280 and 720 px widths, and the
narrow-window stack. The visual contract's token roles, 4 px card rhythm, 20 px scroll gutters, focus rings, and
1.5× compact no-clipping rule apply. Screenshots are PR-medium, not a substitute for the headless interaction
tests.

### 11.7 Acceptance mapping

| Spec-25 acceptance | Evidence |
| --- | --- |
| Ceria stable environment, migration-edge cluster, site energies in the GUI | `EnergyStableEditorTests`, `EnergyClusterEditorTests`, `EnergySiteEnergyMatrixTests`, `EnergyPreviewAcceptanceTests` |
| Filters editable as a table and reflected in the radial diagram | `EnergyStableEditorTests`/`EnergyUnstableEditorTests` |
| Cluster geometry shows offsets and rejects rings/duplicates inline | `EnergyClusterEditorTests` |
| Site energies bulk and CSV | `EnergySiteEnergyMatrixTests`/`EnergySiteEnergyCsvTests` |
| Cost preview matches the compiler for ceria | `EnergyPreviewAcceptanceTests` |
| Undo/redo across all edits | `EnergyUndoTests` |
| (25B/25C) doping neutrality, simulations, zero-field/missing transitions | Not in this change; designed in 25B/25C |

### 11.8 Doubles and fixtures

- Real files: `samples/ceria/ceria.mocprj`, `samples/barium-zirconate/barium-zirconate.mocprj`, the ceria
  transition/lattice samples for usage and matrix-column breadth.
- Real services: `ProjectStore`, `ProjectValidationPipeline`, `EnergyPreviewService`,
  `EnergyGeometryPreviewService`, and `EnergyCompilePreviewService` (which runs the real `ModelCompiler`).
- Fakes limited to the UI/OS boundaries: `RecordingDialogService`, `RecordingStorageService` (new text methods),
  `RecordingClipboardService` (get/set), `RecordingUiDispatcher`, `ManualTimeProvider`, `InMemorySettingsStore`.
- The counting `IEnergyCompilePreviewSource` proves the one-compile-per-hash cache. The headless session pumps
  the real window; no mocking of the editor view models.

## 12. Risks and owners

| Risk | Mitigation | Owner |
| --- | --- | --- |
| 25A too large for one review | Two/three sub-slices in §1.4; 25A1 first; the design note is frozen before implementation | Owner/lead decides; builder implements |
| Matrix control diverges from the 24B preview contract | One `MatrixViewModel` with an optional edit handler; 24B previews pass null; spec-24B §4 wording amended in the 24B slice 2 change; a read-only matrix role test | Builder; 24B slice 2 owner |
| Symmetry re-derived in the app | The new `IEnergyGeometryPreviewService` owns shell/cluster resolution; the app never encodes symmetry; review checks no symmetry calls in `App.ViewModels` | Builder/reviewer |
| Cost preview disagrees with the compiler | Both use the spec-05/08 kernels; `EnergyPreviewAcceptanceTests` compares the panel DTO to the real compiler on ceria/BaZrO₃; the existing cross-check tests remain the oracle | Builder/reviewer |
| CSV loses or corrupts data | Whole-file validation, no partial apply, one undo entry, round-trip test, explicit encoding/units/error text, size/row caps | Builder |
| Large matrices block the UI | 50-row paging, site filter, bounded columns, matrix not virtualized; performance test bounded, no absolute duration | Builder |
| Invalid loaded data silently dropped | Invalid-entries card; `ENM014`/`ENM016` visible; clear action; no silent rewrite | Builder |
| Compile preview slow | Explicit button, off-thread, cancel, one compile per hash, stale clearing, compiler hard limits, no partial result | Builder |
| Template usage/delete confusion | Informational usage; template editor is spec 26; delete warns and is undoable; no invented blocking rule | Builder; 26 owner |
| Document-shape/framework regression | Descriptor default `MasterDetail`; structure form regression test; existing 24A/24B suites stay green | Builder |
| Cluster offsets are not usage-index dependents | Documented 24A limit; geometry preview shows `ENM010`; the site-delete cascade never claims an offset-only cluster | Builder/reviewer |

## 13. Open questions and owner decisions

These need the owner's confirmation before implementation; each has a recommended resolution.

1. **Slice split.** Accept 25A1/25A2 (recommended) or one 25A change; if 25A2 is still large, 25A3 at the matrix.
   The design note covers both; the branch implements 25A1 first.
2. **Matrix control delivery order.** 25A introduces the shared matrix control because 24B slice 2 is not
   implemented. Confirm the 24B §4 "read-only" wording is amended (read-only by default, optional edit handler)
   in the 24B slice 2 change or in 25A. Recommended: 25A introduces it and 24B slice 2 consumes it.
3. **Filter enabled semantics.** Confirm the form-local staging flag (disabled rows are not persisted) rather
   than a model/schema `enabled` field. Recommended: form-local; a model field is a format change and is rejected.
4. **CSV identity.** Confirm rectangular CSV by display names and replace-all import, rather than a long-form
   CSV by stable ids. Recommended: names, with a clear stale-header error; the alternative is a later id-based
   format.
5. **Public API names.** Confirm `IEnergyGeometryPreviewService` (Symmetry) and
   `Mocassin.Packages.Energy.EnergyCompilePreviewService`/`EnergyCompilePreview` (Packages), including the internal
   `CompilePreviewRunner` shared with 24B slice 5. Recommended: as stated.
6. **Parameterization usage.** Confirm template usage is informational/non-blocking and non-navigable in 25A
   (spec 26 adds the editor). Recommended: informational; the shell's unknown-domain notice is acceptable.
7. **3D deferral.** Confirm no `Show in 3D` action in 25A (spec 27 adds it), or a disabled placeholder.
   Recommended: no action; the 2D mini preview is the deliverable.
8. **Paging vs virtualization.** Confirm 50-row paging plus a site filter is acceptable for the 1,000-site
   maximum, rather than a virtualized 2D grid. Recommended: paging; it satisfies the spec's risk mitigation and
   is testable.
9. **Document shape seam.** Confirm the small `ModelEditorDescriptor.Shape`/factory extension is acceptable
   rather than keeping a structure string check and adding energy string checks. Recommended: the seam.

## 14. Implementation order and freeze checklist

1. Finish and freeze this design note (this commit).
2. Owner confirms the open questions; if the split is accepted, implement 25A1 first.
3. 25A1: Symmetry shell preview + geometry DTOs; preview scheduler extraction; descriptor/document factory;
   stable form/filter/diagram; unstable table/detail; cost advisory panel; tests/docs.
4. 25A2: cluster detail/geometry/mini preview; site-energy matrix/editor/CSV; Packages compile service/controller;
   full cost/compile panel; usage/inspector; tests/docs/screenshots.
5. Merge current `main` (including any landed KMC-resume change), run `./tools/verify.sh all --require`, freeze.
6. The lead spawns one fresh completion review at `.tmp/reviews/25a-energy-editor.md`; a Blocker/Major means a
   new freeze/review. No committed review record is created.
7. Delete this design note before the merge. No merge/tag/push is performed by the builder.

No production code or tests are part of this design commit; the note is the working design artifact. The
implementation starts only after the design review and the owner's decisions.
