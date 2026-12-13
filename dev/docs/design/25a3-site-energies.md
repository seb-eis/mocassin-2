# 25A3 — Site energies and the shared editable matrix

- **Status:** design freeze, round 3 (revised after the round-1 and round-2 design reviews); working design
  artifact, deleted before the completion freeze and merge
- **Change:** `change/25a3-site-energies`
- **Base:** `ed053c9302347bda9b772116ce1699e02f921d55` (`main`, after 25A1/25A2 and 24B6)
- **Extras:** `design-review` only
- **Round-1 review:** `.tmp/reviews/25a3-site-energies-design.md` (round-1 record; F1–F4 resolved, F5–F9 carried)
- **Round-2 review:** `.tmp/reviews/25a3-site-energies-design.md` (updated round-2 record; F-1–F-3 resolved,
  F-4–F-8 and the `ENM016` note carried)
- **Working review:** `.tmp/reviews/25a3-site-energies.md`; no committed review record

This note is the design for 25A3 only. It adds no production code, tests, ADR, or review record. It resolves the
site-energy surface, the editable matrix, the bulk and CSV contracts, the highlight and diagnostic rules, the
navigation/usage/inspector integration, and the acceptance evidence. Normative references:
[spec 25](../specifications/spec-25-model-editors-energy-lattice-simulations.md),
[spec 05](../specifications/spec-05-energy-model.md),
[spec 24A](../specifications/spec-24a-model-editors-particles-and-structure.md),
[spec 07](../specifications/spec-07-validation-and-diagnostics.md),
[UI architecture](../development/ui-architecture.md),
[UI interaction contract](../development/ui-interaction-contract.md), and
[UI visual contract](../development/ui-visual-contract.md).

## 1. Scope

### 1.1 What 25A3 delivers

25A1 and 25A2 landed the stable/unstable environment editors, the cluster editor, the advisory/compiled cost
panel, and the read-only 24B matrix integration. The site-energy form was deliberately deferred. 25A3 completes:

- the **site-energy form document** over every reference site, with the shared matrix control in editable mode;
- **matrix editing**: one cell per valid site/particle combination, roving active cell, keyboard and pointer
  selection, inline range/combination validation, and one typed `ProjectEditor` operation per committed cell;
- **bulk operations**: set row/column to 0 eV, rectangular TSV copy/paste, and full-table CSV import/export, each
  as one undo entry;
- **highlight rules** for non-zero values and for non-zero site energies on unstable reference sites (the spec's
  "unstable-site barrier values");
- **navigation, usage, and inspector** integration: `siteEnergySet`/`siteEnergyEntry` Problems navigation
  (including the small property-aware Problems-navigation intent correction required to reach the cell), the
  explorer entry, parameterization-template usage through `ModelUsageIndex`, and selected-site/whole-table
  statistics;
- the additive Core operation needed for fast all-or-nothing bulk replacement and a corrected site-energy
  diagnostic path for exact cell navigation;
- app-local text-file and clipboard-read boundary methods so CSV and paste never put `System.IO` in a view model;
- tests, documentation, and the ceria acceptance listed in §9.

### 1.2 Non-goals

Explicitly out of scope:

- **25B** lattice default-building-block, occupation exchanges, dopings, doping preview, and job-count summary;
- **25C** simulations, KMC/MMC settings, transition assignment, and simulation preview;
- **26** parameterization-template editing/rebase, job templates, and build UI;
- **27** 3D viewer and `Show in 3D`;
- **28** run monitoring and MMC/FE UI;
- solver, `.msl`/`.mcs`, project-format/schema, CLI, package, diagnostic-code, manifest, or scientific changes;
- a general data grid or a virtualized 2D spreadsheet; no Avalonia `DataGrid`, `TreeDataGrid`, third-party grid,
  or new package;
- a new site-energy model field, a derived total-barrier calculation, or a site-energy change in the solver;
- a parameterization-template editor, template navigation, or template editing from the site-energy inspector.

### 1.3 Spec-25 test-strategy row and the stale cluster row

This slice satisfies the spec-25 row exactly as written:

| Test | Assertion |
| --- | --- |
| Site energies | Matrix edit, bulk fill, CSV |

The named evidence is `SiteEnergyEditorTests` (matrix edit), `SiteEnergyBulkTests` (bulk fill/paste/row/column),
`SiteEnergyCsvTests` (CSV), and `SiteEnergyEditorAcceptanceTests` (the ceria end-to-end path), with
`SiteEnergyMatrixControlTests`, `SiteEnergyNavigationTests`, `SiteEnergyUsageIndexTests`, and
`SiteEnergyUndoTests` covering the cross-cutting contracts.

This slice does **not** edit the spec-25 test-strategy table. The stale cluster row
`| Clusters | Offset add/remove/pick, ring/duplicate rejection |` is therefore left untouched. If a later change
edits that table, it must replace the row with raw-geometry duplicate/ring rejection, distinct periodic images,
and inferred resolved sites; that correction is not part of 25A3.

### 1.4 Normative pages updated by the implementation

- `dev/docs/development/ui-architecture.md`: the site-energy form document, the editable matrix mode, the
  navigation/provider domains, the property-aware Problems-navigation intent, the usage-index template
  attribution, and the text-file/clipboard boundaries.
- `dev/docs/development/ui-interaction-contract.md` §8 and its verification table: the matrix roving active cell,
  the one-tab-stop matrix, the cell editor's `Enter`/`Escape` scope, and the nested `Escape` case are already
  future-worded there; the implementation changes them to present tense and adds the matrix tests.
- `dev/docs/development/ui-visual-contract.md`: unchanged; the matrix card, focus ring, non-zero/barrier
  emphasis, and cell borders reuse the existing tokens. The barrier emphasis is an additional use of the
  existing emphasis role, not a new visual role.
- `docs/user-guide/energy.md`: replace the "site-energy form is a later GUI revision" paragraph with the 25A3
  matrix, bulk, CSV, highlight, and validation workflow.
- `docs/reference/energy.md`: the site-energy matrix/CSV input shape, limits, and round-trip rules.
- `docs/tutorials/ceria-model.md`: author the sparse ceria site energies in the GUI.
- `docs/reference/diagnostics.md` is unchanged: no new code, severity, or anchor is introduced; the
  `siteEnergyEntry` path is an in-memory navigation detail.
- `AGENTS.md` §1 and `dev/docs/specifications/README.md` at slice completion; do not claim the whole of spec 25.
- **No `dev/docs/specifications/spec-25-...` test-table edit**, per §1.3.

No ADR is required. The one additive public Core method and the diagnostic-path convention are reversible,
non-format, non-scientific decisions recorded here and in the development pages. There is no project-file,
package, or solver contract change.

## 2. Settled decisions

| # | Decision |
| --- | --- |
| D-1 | **One form document over all reference sites; no site master-detail.** The matrix rows are sites and the columns are particles. The visible surface is the matrix, with a page/search/stability filter. A master-detail over one selected site would make the rows particles and contradict spec 25; grouped per-site matrices would break rectangular paste and CSV. |
| D-2 | **Rows are all reference sites, paged 50 per page.** The page is computed from a case-insensitive site-name filter, a `Stable`/`Unstable`/`All` filter, and a "only sites with non-zero entries" toggle. Page controls report `start–end of total`. |
| D-3 | **Columns are the union of custom particles used by at least one reference site's occupation set**, in canonical order (authored `ParticleId` ascending). The implicit `ParticleId.Void` is **never** a column; a loaded set containing it is an invalid-set card entry (§6.4), and the void member is excluded from the used-particle union and CSV header. The site row remains with its valid custom cells. No unused custom particle is a column. Within a row, a cell is editable only when the particle belongs to that site's set; every other cell is disabled with a text reason. Stored entries for invalid/unknown combinations are not matrix cells; they are in the Invalid entries card. |
| D-4 | **The matrix is the shared `MatrixViewModel`/`MatrixControl` with an optional `IMatrixEditHandler`.** The 24B previews pass no handler and remain read-only, not focusable, with no selection/sorting/editing. `IsReadOnly` becomes `EditHandler is null`. |
| D-5 | **Cell edits commit immediately as one typed operation and one undo entry.** `Enter` or focus loss commits the active cell through `ProjectEditor.SetSiteEnergies`; `Escape` cancels. There is no staged Apply for the matrix. This follows 24A's single-field rule; a multi-cell form Apply would collapse unrelated user actions into one undo entry. |
| D-6 | **Bulk operations are one `ProjectEditor.ReplaceSiteEnergies` call and one undo entry.** Row/column zero, paste, and CSV import build the complete canonical site-energy array in `SiteEnergyTable` and replace it once. The operation validates once; all-or-nothing. **While the Invalid entries card is non-empty, the matrix is read-only for every edit path (cell, row/column, paste, import) and export is disabled**; the card's single explicit **Remove all invalid site-energy entries** action builds a valid canonical table, lists the entries it will remove, and replaces the table once (one undo entry). This is necessary because `SetSiteEnergies`/`ReplaceSiteEnergies` validate the whole project and would reject or drop invalid data. |
| D-7 | **CSV is a full-snapshot matrix with stable site ids**: header `siteId,siteName,<particle name>,...`; the first two columns are **positional metadata**, all later columns are particles by position; every current reference site exactly once; every used custom particle exactly once; values in eV. A legal particle named `siteId` or `siteName` is allowed as a later particle column because the first two fields are positional. Import replaces the whole site-energy table after a preview/confirmation; a malformed file changes nothing. There is no partial import. |
| D-8 | **Clipboard is a headerless rectangular TSV block** of the selected cells, row-major. Invariant culture, blank or `0` clears an entry, and the block must fit the visible page. All-or-nothing; one undo entry; disabled while the Invalid entries card is non-empty. |
| D-9 | **Highlight non-zero and unstable-site barrier values.** "Unstable-site barrier value" is a presentation term, not a second model field: it means a non-zero valid `SiteEnergyEntry` whose owning `CellSite.Stability` is `Unstable`. Site energies are local offsets and the model's documented mechanism for fixed migration barriers on unstable sites ([spec 05 §4](../specifications/spec-05-energy-model.md#4-site-energies), [physics: site energies](../../../docs/physics/energies.md#site-energies)). The editor never computes a total barrier. |
| D-10 | **Reuse `ENM014`/`ENM015`/`ENM016`; add no code.** `ENM014` covers unknown site/particle, duplicate set/entry; `ENM015` finite/range; `ENM016` a particle the site cannot occupy. CSV syntax and clipboard-shape errors are UI messages, not model diagnostics, because the project is unchanged. |
| D-11 | **Exact Problems navigation uses a site-keyed entry path and the property-aware intent.** `siteEnergySet` keeps `ObjectId = site id`; `siteEnergyEntry` changes to `ObjectId = site id` with `Property = "entry:<particleGuid>"`. `DiagnosticItemViewModel` (and the related-path item) uses `NavigationIntent.FocusProperty` when `ModelPath.Property` is non-null, otherwise `SelectObject`, matching spec-07 §8. This removes the current particle-only path and the `SelectObject`-only Problems action that cannot identify the cell. No existing code or test pins the old entry path; no compatibility shim is added. |
| D-12 | **`ModelUsageIndex` attributes parameterization-template `SiteEnergyOverride`s to `SiteEnergySet(siteId)`.** The entries are non-blocking and non-navigable, like the existing cluster/template usage. A template override is a dependency on a site-energy value even when no `SiteEnergySet` exists, because the authored value may be the default zero. |
| D-13 | **Add `ProjectEditor.ReplaceSiteEnergies(Project, ImmutableArray<SiteEnergySet>)`.** It is the one typed operation for bulk replacement; it stores the caller's canonical array and validates once through the existing editor validator. This is preferable to folding hundreds of `SetSiteEnergies` calls, each of which validates the whole project. |
| D-14 | **App-local boundary methods for CSV and clipboard.** `IStorageService` gains pick-open/pick-save/read/write text methods; `IClipboardService` gains `GetTextAsync`. View models stay `System.IO`-free; the implementations remain in `Mocassin.App.Views`. |
| D-15 | **The spec-25 test-strategy table is not edited.** The site-energy row is satisfied as written; the stale cluster row is left untouched (§1.3). |
| D-16 | **The editor owns both diagnostic domains.** `EnergySiteEnergiesEditorViewModel.Domains` is `[siteEnergySet, siteEnergyEntry]`; the base default would hide every `ENM014`/`ENM015`/`ENM016` entry diagnostic from the matrix, the invalid card, and the form summary. |
| D-17 | **Cell commits run in a local-commit scope that suppresses the structural refresh.** The matrix sets a `PendingLocalCellCommit` address before calling `Coordinator.Apply`; the coordinator still raises `ProjectChanged(Edited)`, but the site-energy editor overrides the new `ModelEditorViewModel.ShouldReload(ProjectChangedEventArgs)` hook to return false for that pending edit. The base handler then refreshes diagnostics/commands without rebuilding the `Table` rows, and `RefreshOptions` calls `MatrixViewModel.UpdateCell` (one `CellChanged`) instead of `Set` (zero `ContentChanged`). The scope is
single-threaded around the one synchronous `Apply` and is cleared in a `finally`; a rejected/no-op edit raises no
`ProjectChanged`. Undo/redo, foreign edits, page/filter changes, and bulk replacements do not have a pending cell and still reload/`Set` with one `ContentChanged`. `SiteEnergyPerformanceTests` asserts one `CellChanged`, zero `ContentChanged`, no page rebuild, and no base-table reload for a cell commit. |

## 3. Surface shape and document architecture

### 3.1 One matrix over all sites

`model.energySiteEnergies` is a **form document**. It has no visible master-detail table. The matrix is the
surface; selecting a row header selects a site, and the matrix's roving active cell selects a particle cell.

The editor view model still derives from `ModelEditorViewModel<CellSite>` and projects a small site row (name,
stability, non-zero count, status) into the base `Table`. That table is **not rendered**; it is the shared
selection/index model that gives the form the existing inspector, usage, state, navigation, and command plumbing.
The matrix row header calls `RequestSelection(siteId)`, so there is exactly one site selection. This is not a
second visible table surface; the interaction contract's form-document rule is preserved because no
`ModelTableSurface` is part of the view. The base table's search, severity filter, multi-select, row badges, and
column header are not rendered and are not exposed as form controls; only `SelectedRow` is read, and only for the
selected site's inspector/usage and command state.

Alternatives rejected:

- **Master-detail over a selected site** would make rows particles, not sites, and would not be the spec's
  single site-energy matrix.
- **A matrix per particle set** (rows are sites sharing a set, columns that set's particles) shows only valid
  combinations but breaks rectangular copy/paste, row/column zero, and a single CSV snapshot; it also produces
  many small matrices instead of one.
- **A virtualized 2D spreadsheet** would be a general grid and a new control; paging plus a bounded column set
  satisfies the large-table risk without it.

### 3.2 Paging, filtering, and column bounds

- **Page size:** 50 sites per page. The page is computed over the filtered site list; page controls expose
  Previous/Next and the text `1–50 of N`.
- **Site filters:** case-insensitive substring on site name; stability `All`/`Stable`/`Unstable`; "only sites
  with non-zero entries". The filters live in the matrix view model and apply to the site list, not to the model.
- **Columns:** the union of **custom** particles in all reference sites' occupation sets, ordered by `ParticleId`
  ascending. `ParticleId.Void` is never a matrix column, never part of the used-particle union, and never in the
  CSV header. A loaded invalid set or entry that mentions void is reported in the Invalid entries card (§6.4);
  the card's primary repair link is the **Particle sets** document (`model.particleSets`) for the set id, because
  only that editor changes the set's ordered membership; a secondary Sites link changes the site's
  `ParticleSetId` if desired. The site row still shows cells for its valid custom members. The maximum legal
  custom-particle count is 63, so a page is at most 50 × 63 cells. `SiteEnergyCsvTests.VoidSetIsNeverAColumn`
  exercises the pure formatter directly for the no-`∅` header (export is disabled while the card is non-empty)
  and separately asserts the export command is disabled. `SiteEnergyEditorTests` asserts the site row and its
  valid custom member remain in the matrix; only the void member is excluded from the union/CSV.
  `SiteEnergyNavigationTests.VoidSetCardLinksToParticleSets` asserts the repair document.
- **Selection and navigation:** the selected site is the base `Table.SelectedRow`; the matrix derives its row
  selection from it. The active particle is separate. A navigation request clears the name/stability/non-zero
  filters when they would hide the target site, pages to it, selects the site, chooses the requested particle if
  it is valid for that site (otherwise the first valid particle), and focuses the matrix. Changing a filter
  keeps the selected site only while it remains visible; otherwise the matrix selects the first visible site and
  updates the base selection, or clears the selection when the filter result is empty.
- **No 2D virtualization:** the page bounds the realized cells. The existing 24A table virtualization is not
  reused because the matrix is a different control. The spec's "virtualization, filters, and paging" risk is
  satisfied by paging, filters, and the bounded column union.

### 3.3 Descriptors, documents, and file map

`ModelEditorDomains` gains one descriptor (the domain/kind constants already exist):

```csharp
public static ModelEditorDescriptor SiteEnergiesEditor { get; } = new(
    SiteEnergySet,
    DocumentKinds.ModelEnergySiteEnergies,
    "Site energies",
    "No sites yet — add reference sites before assigning site energies.",
    "site-energy set")
{
    Shape = ModelEditorDocumentShape.Form,
};
```

`AllEnergy` becomes stable, unstable, clusters, site energies, in that explorer order. The Energy explorer root
and command registrar already consume `AllEnergy`; adding the descriptor is enough for runtime registration, but
the existing `TransitionEditorNavigationTests.StaticDescriptorSetsAreDisjointAndAllIsTheirConcatenation` exact
array assertion must be updated in the same change. The energy navigation provider additionally claims
`siteEnergySet` and `siteEnergyEntry` and resolves both to this descriptor.

Expected file additions/changes:

**View models (`Mocassin.App.ViewModels/Editors/Energy/`)**

- `EnergySiteEnergiesEditorViewModel.cs`: the form editor; derives from `ModelEditorViewModel<CellSite>`; builds
  the site rows, owns the matrix view model and invalid-entry list, handles domains, navigation, refresh, and
  inspector details.
- `EnergySiteEnergiesEditorViewModelFactory.cs`: the `IModelEditorFactory`.
- `EnergySiteEnergiesEditorDocumentViewModel.cs`: the form document subclass with a typed `SiteEnergies` property.
- `SiteEnergyMatrixViewModel.cs`: page/filter/column state, matrix `Set`, selection, cell commit, row/column
  zero, copy/paste, CSV commands, invalid-entry list, `StatusMessage` (read-only navigation and bulk-gate text),
  and the `IMatrixEditHandler` implementation.
- `SiteEnergyRowViewModel.cs`, `SiteEnergyColumnViewModel.cs`, `SiteEnergyInvalidEntryViewModel.cs`: row/column
  projections and the invalid-entry card.
- `SiteEnergyTable.cs`: the pure canonical-array builder (`SetCell`, `ClearRows`, `ClearColumns`, `ApplyBlock`,
  `ReplaceAll`, `BuildRepairedTable`, `UsedParticles`, `Value`, `IsValidCombination`). `BuildRepairedTable` is
  the remove-all repair builder: it keeps the first value per `(site, particle)`, omits invalid
  site/particle/range/forbidden rows, and returns the valid canonical table for `ReplaceSiteEnergies`.
- `SiteEnergyCsv.cs`: the pure full-snapshot CSV parser/formatter.
- `SiteEnergyCsvResult.cs` / `SiteEnergyImportPreviewViewModel.cs`: parse result, preview, and Apply/Cancel state.
- `MatrixClipboard.cs` (under `Editors/Matrix/`): the pure TSV formatter/parser.

**Matrix (`Mocassin.App.ViewModels/Editors/Matrix/`)**

- `MatrixViewModel.cs`: optional `IMatrixEditHandler`, `IsEditable`, selection/active cell, commit/cancel/copy/
  paste/clear methods, `UpdateCell(address, cell)` + `CellChanged`, `ColumnAccessibleNames`, and cell-state
  support. The existing `Set` signature stays source-compatible; an optional `columnAccessibleNames` parameter is
  appended.
- `MatrixCellViewModel.cs`: optional `IsEditable`, `IsUnstableBarrier`, and `ErrorCode` init properties;
  `MatrixCellState.Barrier`; `MatrixRowViewModel.AccessibleName`.
- `IMatrixEditHandler.cs`, `MatrixSelection.cs`, `MatrixCellAddress.cs`, `MatrixEditResult.cs`: the edit seam.

**Views (`Mocassin.App.Views/Editors/Energy/`)**

- `EnergySiteEnergiesEditorDocumentView.axaml(.cs)`: top cards (diagnostic summary, read-only banner, invalid
  entries), the form content host, and focus forwarding.
- `SiteEnergyFormView.axaml(.cs)`: toolbar (search, stability filter, non-zero toggle, previous/next, row/column
  zero, copy/paste, import/export), the `MatrixControl`, the page count, the import preview, and the invalid card.
- `../Matrix/MatrixControl.axaml.cs`: the editable branch, the roving active cell, the cell editor overlay,
  keyboard handling, focus, and accessible names. The read-only branch is unchanged.
- `../Matrix/MatrixAutomationPeer.cs`: remains the `Table` role; no new role.

**Composition and framework**

- `AppServiceRegistration.cs`: register `EnergySiteEnergiesEditorViewModelFactory`.
- `ModelEditorDocumentViewModelFactory.cs`: map `DocumentKinds.ModelEnergySiteEnergies` to
  `EnergySiteEnergiesEditorDocumentViewModel`.
- `EnergyModelEditorNavigationTargetProvider.cs`: add the two domains and the descriptor mapping.
- `ModelUsageIndex.cs`: add the template-override attribution.
- `ModelEditorDomains.cs`: the descriptor and `AllEnergy` order.
- `DocumentKinds.cs`: no change; `ModelEnergySiteEnergies` already exists.
- `Editors/ModelEditorViewModel.ProjectChanged.cs`: add the `protected virtual bool ShouldReload(
  ProjectChangedEventArgs args) => true` hook and use it in the `Edited`/`Undo`/`Redo` branch so the site-energy
  local cell commit can skip the structural reload. Existing editors keep the default and are unchanged.
- `Diagnostics/DiagnosticItemViewModel.cs` and `Diagnostics/DiagnosticRelatedItemViewModel.cs`: choose
  `NavigationIntent.FocusProperty` when `ModelPath.Property` is non-null, otherwise `SelectObject`. This is the
  Problems-channel change that makes the exact cell reachable; spec-07 §8 already requires navigation to the
  "owning editor and property".

### 3.4 Write path, undo, and refresh

- The editor's `Domains` override is `[ModelEditorDomains.SiteEnergySet, ModelEditorDomains.SiteEnergyEntry]`,
  so the base `DiagnosticSummary` (and therefore the matrix's observed diagnostics) includes `ENM014`/
  `ENM015`/`ENM016` entry errors. A test seeds an `ENM015` entry and asserts the summary and cell state see it.
- The matrix view model receives the editor's `ProjectEditCoordinator` (the single write path) and never mutates
  a `Project` or builds a `ProjectChange`.
- The site-energy editor overrides the new `ModelEditorViewModel.ShouldReload(ProjectChangedEventArgs)` hook.
  It returns false only for its own `PendingLocalCellCommit`; every other `Edited`/`Undo`/`Redo` returns true.
  This is the seam that lets a cell commit skip the structural matrix/table rebuild while the coordinator's
  single write path and `ProjectChanged(Edited)` notification stay unchanged. When the hook is false the base
  handler calls the private `RefreshDiagnostics`/`RefreshCommands` directly in the `ProjectChanged` partial
  (same class) and skips only `Reload`;
  `SiteEnergyRefreshTests.LocalCellCommitRefreshesDiagnosticsAndCommandsWithoutReload` pins that refresh so a
  removed call fails.
- A cell commit calls `Coordinator.Apply("Set site energy", (editor, project) =>
  editor.SetSiteEnergies(project, replacementSet))` inside that scope. The replacement is the site's current
  sparse set with the target particle replaced or removed, sorted by particle id. The scope is cleared in a
  `finally`. A cell edit is disabled while the Invalid entries card is non-empty. The reason differs by code:
  `ENM014`/`ENM015` entries are errors and would reject the coordinator candidate if left in place; an `ENM016`
  warning is not rejected, and `SetSiteEnergies` stores the site's replacement set unchanged, so an `ENM016`
  entry for another particle is preserved by a cell edit. The forbidden cell itself is disabled, so a cell edit
  cannot target it. `ENM016` is still in the card and the gate because the card is the single explicit repair
  surface and a full-array bulk/canonical replacement would omit the warning; the uniform matrix gate keeps that
  removal explicit. `IMatrixEditHandler.IsCellEditable` returns false for every cell in that state, and the
  card's remove-all is the only enabled edit. After the card is clear, the edit is available.
- A bulk action builds the complete canonical `ImmutableArray<SiteEnergySet>` in `SiteEnergyTable` and calls
  `Coordinator.Apply(description, (editor, project) => editor.ReplaceSiteEnergies(project, array))`. Every
  full-array bulk command (`ClearRow`, `ClearColumn`, paste, import) is disabled while the Invalid entries card is
  non-empty; this prevents a replacement from dropping unknown-site sets, unknown-particle entries, duplicates,
  out-of-range entries, or forbidden-occupancy entries. The card's single **Remove all invalid site-energy
  entries** action remains enabled: it builds the valid canonical table (dropping the listed invalid entries) and
  calls `ReplaceSiteEnergies` once, so the candidate has no site-energy errors. A void-containing occupation set
  is a `particleSet` error, not a site-energy entry; the card links to the Particle sets document
  (`model.particleSets`, set id) and the action does not pretend to repair it. A secondary Sites link changes the
  site's `ParticleSetId` if the user wants a different set.
- One committed cell, one row/column zero, one paste, and one import Apply are each exactly one undo entry.
- A committed cell updates only the affected `MatrixCellViewModel` through `MatrixViewModel.UpdateCell` and
  raises `CellChanged` for that address. The control updates that one cell (text, state, tooltip, accessible
  name); it does not rebuild the page. Page/filter changes, foreign/structural project changes, undo/redo, and
  bulk replacements call `Set` and rebuild once; only the pending local cell commit uses `UpdateCell`.
- `ProjectChanged` handling:
  - `Saved`: no matrix rebuild; diagnostics only.
  - `Edited`/`Undo`/`Redo`: rebuild the site rows and matrix values **except** when the event belongs to the
    pending local cell commit. In that case `ShouldReload` returns false, `RefreshOptions` calls
    `Matrix.UpdateCell` for the committed address, and the page, rows, and cell containers stay in place.
  - `Replaced`: rebuild and clear selection, active particle, filters, and any pending import.
  - A foreign site edit (name, stability, set membership) refreshes the rows, columns, and invalid card; an open
    cell edit is cancelled so it cannot commit stale ids.
- Read-only sessions: `CanEdit` is false; the matrix has no edit handler, so it uses the read-only branch (not a
  focus stop, no selection), and cell editing, paste, clear, row/column zero, import, and the invalid card's
  remove-all action are disabled. CSV export remains available as a form command only when the invalid card is
  empty (§5.3), because it does not change the project but must not present invalid data. The form view shows the
  shared read-only banner.
- Empty state: no reference sites; the form shows the descriptor's empty message and a link to the Sites
  document, and the matrix is not rendered.

## 4. The shared editable matrix control

### 4.1 Read-only compatibility

`MatrixViewModel.IsReadOnly` is currently a constant. It becomes `EditHandler is null`. The 24B previews call
`Set` and never install a handler, so:

- `IsReadOnly` stays true;
- the control keeps the existing Grid of header/cell `TextBlock`s, the `Table` automation peer, the
  "Acceptor column"/"Donor row" accessible names, the help text, and `Focusable = false`;
- there is still no `TextBox`, no `Button`, no selection, no sorting, and no editing.

The existing `ChainMatrixPreviewTests.MatrixControlExposesTableRoleNameAndReadOnlyCells` is the regression guard:
it must pass unchanged. A new `SiteEnergyMatrixControlTests` covers the editable branch. No 24B view/model
change is expected.

### 4.2 Edit seam and cell model

`MatrixViewModel` gains:

- `public IMatrixEditHandler? EditHandler { get; }` and `public void EnableEditing(IMatrixEditHandler handler)`;
- `public bool IsEditable => EditHandler is not null;`;
- `public MatrixSelection Selection { get; }`, `public MatrixCellAddress ActiveCell { get; }`, and
  `public void Select(MatrixCellAddress address, bool extend)`;
- `public MatrixEditResult CommitActiveCell(string text)`, `BeginEdit()`, `CancelEdit()`, `CopySelection()`,
  `PasteAtActiveCellAsync()`, and `ClearSelection()`, which delegate to the handler;
- `public void UpdateCell(MatrixCellAddress address, MatrixCellViewModel cell)` and
  `public event EventHandler<MatrixCellAddress>? CellChanged` for the incremental single-cell commit;
- `public ImmutableArray<string> ColumnAccessibleNames { get; }` (empty means the control falls back to the
  existing "Acceptor column X" preview name);
- the view exposes `MatrixControl.FocusActiveCell()`, which focuses the control, reveals the active cell, and
  lets the control's accessible name announce it.

`MatrixCellViewModel` keeps its positional record and gains defaulted init properties:

```csharp
internal sealed record MatrixCellViewModel(
    string Text,
    string? Tooltip,
    MatrixCellState State,
    string AccessibleName)
{
    public bool IsEditable { get; init; }
    public bool IsUnstableBarrier { get; init; }
    public string? ErrorCode { get; init; }
}

internal sealed record MatrixRowViewModel(string Label, ImmutableArray<MatrixCellViewModel> Cells)
{
    public string? AccessibleName { get; init; }
}
```

`MatrixCellState` gains `Barrier` (non-zero on an unstable site). The read-only control switch styles it
identically to `Highlighted`; the site-energy control adds the barrier focus/legend treatment. Existing preview
cells are constructed with the positional constructor and are unchanged.

`IMatrixEditHandler` is the seam between the generic control and the site-energy domain:

```csharp
internal interface IMatrixEditHandler
{
    bool IsCellEditable(MatrixCellAddress address);
    string? GetError(MatrixCellAddress address);
    MatrixEditResult Commit(MatrixCellAddress address, string text);
    Task CopyAsync(MatrixSelection selection);
    Task PasteAsync(MatrixCellAddress target);
    void Clear(MatrixSelection selection);
}
```

The control translates pointer/keyboard input into `MatrixViewModel.Select`/commit/copy/paste/clear calls and
renders the single cell-editor overlay. The matrix view model owns the selection rectangle, the active cell, the
page/column mapping, the pure table operations, and the coordinator write path. The site-energy handler uses
`IClipboardService` and `MatrixClipboard` for the async copy/paste.

### 4.3 Keyboard, focus, and selection semantics

- **One tab stop.** The matrix is a single tab stop in editable mode. `Tab`/`Shift+Tab` move focus into the
  matrix and then out to the toolbar; they do not walk thousands of cells. The read-only preview remains not a
  focus stop.
- **Roving active cell.** When the matrix has focus, arrow keys move the active cell; `Shift`+arrow extends the
  rectangular selection; `Home`/`End` go to the first/last column of the current row; `Ctrl+Home`/`Ctrl+End` go to
  the first/last cell; `PageUp`/`PageDown` move ten rows. `Ctrl+A` selects all visible cells.
- **Editing.** `Enter` or `F2` opens the cell editor (a single `TextBox` overlay over the active cell). While
  editing, `Enter` commits and moves down; `Shift+Enter` commits and moves up; `Escape` cancels; `Tab` commits and
  leaves the matrix. Clicking a cell selects it; double-click starts editing. The overlay's accessible name is
  the active cell's name.
- **Clearing and clipboard.** When not editing, `Delete`/`Backspace` clears the selected rectangle; `Ctrl+X`
  copies and clears; `Ctrl+C` copies the selected rectangle; `Ctrl+V` pastes at the active cell. The matrix marks
  its root with `NestedEditorScope.IsScope="True"`, so these keys and `Escape` do not reach a parent document
  gesture.
- **Pointer.** Click selects; drag selects a rectangle; `Shift`+click extends from the anchor. Selection is
  clamped when the page or filters change.
- **Focus return and incremental commit.** After a commit or cancel, focus returns to the matrix and the active
  cell stays visible. A commit raises `CellChanged` for that one address; the control updates that cell's text,
  state, tooltip, and accessible name in place and does not rebuild the page. The coordinator's `Edited` event is
  consumed by the editor's local-commit scope (`ShouldReload` false); `RefreshOptions` calls `UpdateCell` and not
  `Set`. After navigation, the document view focuses the matrix via `FocusRequested("matrix")` and the control
  reveals the active cell.
- **Read-only mode.** The matrix uses the read-only branch: not focusable, no selection, no cell editor, matching
  the 24B preview. A Problems navigation still opens the document, selects the site row in the base table/
  inspector, and selects the matching entry in the invalid card or shows a status naming the site/particle; it
  does not focus a matrix cell. The site-energy form's read-only banner explains why editing is off; CSV export
  remains a form-level command only when the invalid card is empty.

### 4.4 Accessible names

- Matrix root: `"Site-energy matrix, <N> sites, <P> particles"`; help text names arrows, `Enter`, `Escape`,
  `Ctrl+C`, and `Ctrl+V`.
- Row header: `"Site <name>, stable"` or `"Site <name>, unstable"`.
- Column header: `"Particle <name>"`.
- Cell: `"Site <name>, particle <name>, <value> eV, editable"`; disabled cells say `"not occupiable by this
  site"`; selected cells say `"selected"`; barrier cells say `"unstable-site barrier"`; invalid cells include the
  code (`ENM014`, `ENM015`, or `ENM016`).
- The active cell's name is also set on the focused matrix control so a screen reader announces it as the roving
  selection moves.
- Severity and emphasis are always text plus shape/colour; the legend says "Bold = non-zero; amber outline =
  unstable-site barrier" and is a visible text line, not colour alone.

The shared model carries the data path: `MatrixRowViewModel.AccessibleName` is set by the site-energy matrix to
the site name plus stability, and `MatrixViewModel.ColumnAccessibleNames` is set to the particle names. The
control uses those names when present and falls back to the existing "Donor row X"/"Acceptor column X" strings
for the 24B preview. `SiteEnergyAccessibilityTests` asserts the exact row/column/cell names, so the separate
`SiteEnergyRowViewModel`/`SiteEnergyColumnViewModel` projections cannot drop them.

### 4.5 Cell edit to typed operation

1. The user enters `-0.5` in the cell for site `O`, particle `O2-`.
2. The matrix view model checks the combination: `O2-` is in the `O` site's occupation set.
3. It parses the text with `NumberStyles.Float` and `CultureInfo.InvariantCulture`; it rejects non-finite values
   and values outside `EnergyLimits.MinEnergy`..`MaxEnergy` (`-100..100 eV`) with `ENM015`.
4. It builds the replacement `SiteEnergySet` for `O`: existing entries except the target particle, plus the new
   entry when the value is non-zero; entries sorted by particle id; an empty result removes the set.
5. It calls `Coordinator.Apply("Set site energy", (editor, project) =>
   editor.SetSiteEnergies(project, replacement))`.
6. On success, the matrix refreshes the cell text from the new project; on rejection, the cell stays in edit mode
   with the diagnostic text and no project/undo change. An unchanged value is a no-op: no undo entry, no event.
7. The base editor's `EditRejected`/validation refresh updates the diagnostic summary and the invalid card.

## 5. Bulk operations

### 5.1 Set row/column to 0 eV

- **Row:** acts on the selected site when the selection is a single cell, or on every selected row when a
  rectangle is selected. It removes the site's whole sparse set.
- **Column:** acts on the active particle's column when the selection is a single cell, or on every selected
  particle column in a rectangle. It removes that particle's entry from every site where it is valid.
- Both commands build the complete canonical array in `SiteEnergyTable` and call `ReplaceSiteEnergies` once. The
  confirmation text names the scope ("Set 3 site rows to 0 eV?", "Set 2 particle columns to 0 eV?"). One undo
  entry. A no-op (no entries in scope) is accepted with `No changes` and no undo entry.
- Both commands are disabled while the Invalid entries card is non-empty; the toolbar shows "Repair invalid
  site-energy entries before editing." This is the same gate as cell editing, paste, import, and export.
- "Set to 0" is the sparse-model clear: the value 0 eV is represented by the absence of an entry.

### 5.2 Rectangular copy/paste

- **Copy:** the selected rectangle is formatted as headerless TSV, row-major, `\n` row separators, invariant
  `G` values, `0` for a valid zero, and an empty field for a disabled/invalid cell. Fields containing a tab,
  newline, or quote are quoted with `"` and embedded quotes doubled. The text is placed on the clipboard through
  `IClipboardService.SetTextAsync`.
- **Paste:** `IClipboardService.GetTextAsync` supplies the text; `MatrixClipboard` parses it as a strict
  rectangular TSV block. The block's top-left is the active cell. It must fit within the visible matrix; a larger
  block is rejected with "The pasted block is larger than the visible matrix; page or filter to a smaller area."
  A non-rectangular block, a non-numeric field, a non-finite value, a value outside `-100..100 eV`, or a non-zero
  value on a disabled cell rejects the whole block with a cell-address message and changes nothing.
- A blank field or `0` clears the target entry. A valid non-zero value sets it.
- A successful paste is one `ReplaceSiteEnergies` call and one undo entry. Paste is disabled while the Invalid
  entries card is non-empty; the same gate applies to `Ctrl+V` and to the toolbar Paste action.
- `Ctrl+X` is copy + clear as one bulk operation (one undo entry); the clipboard write and the project edit are
  both attempted, and a clipboard failure leaves the project unchanged (the edit runs only after a successful
  clipboard write). Cut/clear is disabled by the invalid-card gate.

### 5.3 CSV: exact format

The CSV is a **full snapshot of the authored site-energy table**. It is a matrix with two metadata columns:

```text
siteId,siteName,<particle name 1>,<particle name 2>,...
<site GUID>,<site name>,<value or blank>,<value or blank>,...
```

Rules:

- **Encoding:** UTF-8 without a BOM on export; import accepts UTF-8 with or without a BOM and rejects invalid
  UTF-8. The file is written with `\n` line endings; import accepts `\n`, `\r\n`, and `\r`.
- **Delimiter/quoting:** comma-separated RFC 4180. A field containing a comma, quote, CR, or LF is quoted; an
  embedded quote is doubled. No backslash escapes.
- **Header:** the first two fields are **positional metadata** and must be exactly `siteId` and `siteName`; every
  later field is a **particle column by position**, one per used custom particle (§3.2), in canonical particle
  order, each header equal to the particle's exact authored `Name`. A legal particle named `siteId` or
  `siteName` is therefore a normal later particle column, not a second metadata column; the parser must not
  reject globally duplicated header text, only duplicate **particle** names after the first two fields. The
  implicit void is never a column. Particle names are matched case-sensitively and without trimming; the
  generated file is authoritative. A renamed particle requires a fresh export. `SiteEnergyCsvTests` round-trips
  a project with particles named `siteId` and `siteName` by position.
- **Rows:** every current reference site exactly once, in reference-site order. `siteId` is the lowercase
  `D`-format GUID and is the identity; `siteName` is informational and ignored on import. A missing, extra, or
  duplicate site row rejects the file.
- **Cells:** a value in eV, parsed and formatted with `CultureInfo.InvariantCulture` (`.` decimal, optional sign
  and exponent, no thousands separators). `0` or an empty field means no entry. A blank cell is used for a
  particle that is not in the site's occupation set; a non-zero value there is `ENM016` and rejects the file. A
  non-zero value outside `-100..100 eV` or non-finite is `ENM015` and rejects the file.
- **Units:** the file has no unit column. Every value is eV, the dialog says "Values are electronvolt (eV)", and
  the user guide repeats it.
- **Completeness:** every used particle must appear exactly once; every site must appear exactly once. This is
  the "full snapshot" rule and removes the partial-import ambiguity.
- **Clean source:** cell editing, export, row/column zero, paste, and import are disabled while the editor reports
  any `ENM014`/`ENM015`/`ENM016` diagnostic or an invalid card entry, because a full-array replacement cannot
  represent duplicates, unknown references, or forbidden combinations and must not drop them. The card's single
  **Remove all invalid site-energy entries** action is the only way to remove invalid stored data; after the card
  is clear, editing is enabled again.

Example for ceria (columns are the used particles `Ce4+`, `O2-`, `Vacancy`):

```text
siteId,siteName,Ce4+,O2-,Vacancy
018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f05,Ce,0,,
018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f06,O,,-0.5,0
018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f07,O transition,,0,0
```

### 5.4 CSV import semantics

- **All-or-nothing.** `SiteEnergyCsv.Parse` validates the whole file before any edit. A header, row-count,
  duplicate, unknown-id, quote, numeric, range, or combination error returns line/column and a message; the
  project, undo stack, redo stack, save point, and dirty state are untouched.
- **Invalid-card gate.** Import is disabled while the Invalid entries card is non-empty. A test loads an invalid
  site-energy entry, attempts import, and asserts the command is disabled and the entry remains; after the card's
  explicit remove-all action, import becomes available.
- **Preview and confirmation.** A successful parse produces an import preview (file name, site count, non-zero
  entry count) and a visible "Replace all site energies" action. The action commits one `ReplaceSiteEnergies` and
  one undo entry. Cancel/discard changes nothing. A project change after parsing discards the preview.
- **Replace-all.** The imported file replaces the complete authored table, including clearing entries that the
  file shows as `0`/blank and clearing sets for sites with no non-zero values. The preview says so.
- **Diagnostics.** Model problems in the file use the existing codes (`ENM014`/`ENM015`/`ENM016`); CSV syntax and
  shape problems are UI messages without a diagnostic code because no model error exists. The editor's Problems
  summary is not populated with parse errors; the import card carries them.
- **Export.** The export command builds the full text from the current project, asks for a save path through
  `IStorageService.PickSaveTextAsync`, and writes UTF-8 without a BOM. Cancel and write failure leave the project
  unchanged and show a status/error. Export is allowed in a read-only session only when the invalid card is empty;
  the same clean-source gate applies as in a writable session.

### 5.5 Culture

Parsing and formatting for cells, clipboard, and CSV are invariant. The user guide, the cell tooltip, and the
import/export dialog state that the decimal separator is `.` and the unit is eV. Tests run the parser under
`de-DE` and `en-US` with the same literal fixtures. Accepting the current culture's comma decimal separator was
rejected: it makes `1,5` ambiguous with a field/list separator and prevents reliable round-trips.

## 6. Highlight, validation, and navigation

### 6.1 What is highlighted

- **Non-zero:** a valid cell with an entry not equal to 0 eV (`MatrixCellState.Highlighted`, bold text and the
  existing selected/highlight token).
- **Unstable-site barrier:** a valid non-zero cell whose row site has `SiteStability.Unstable`
  (`MatrixCellState.Barrier`, amber outline/legend). This is the resolved reading of the spec's "unstable-site
  barrier values": the model stores one `EnergyEv` per site/particle; site energies are local offsets and the
  mechanism for fixed migration barriers on unstable sites. There is no second barrier field and the editor does
  not compute a total barrier.
- **Zero:** a valid cell with no entry shows `0` and the normal state.
- **Disabled:** a particle not in the site's set shows an em dash and the disabled state; a text reason is in the
  tooltip and accessible name.
- **Invalid:** `ENM015` values, `ENM014` duplicates/unknown references, and `ENM016` forbidden entries use the
  invalid state and the Invalid entries card.
- The legend is a visible text line; the emphasis is never colour-only.

### 6.2 Inline validation and codes

- **`ENM015`:** non-finite or outside `EnergyLimits.MinEnergy`..`MaxEnergy` (`-100..100 eV`). The cell keeps the
  entered text in the editor, shows the error, and does not commit. A loaded out-of-range entry is shown in the
  cell with the error state and in the invalid card.
- **`ENM016`:** a stored entry for a particle the site cannot occupy. The matrix cell for that combination is
  disabled; the entry is in the invalid card and the card's remove-all action removes it. New non-zero values on
  disabled cells are refused by the cell editor and by paste/import.
- **`ENM014`:** duplicate `(siteId, particleId)` entries, duplicate site sets, unknown sites, or unknown
  particles. Duplicate entries and unknown references are shown in the invalid card; the card's remove-all
  action removes them (keeping one valid value where the duplicate is on a valid cell).
- **Diagnostic domains:** the editor's `Domains` is `[siteEnergySet, siteEnergyEntry]` (D-16). Without the second
  domain the base `DiagnosticSummary` would hide every `ENM014`/`ENM015`/`ENM016` entry diagnostic; a test seeds
  an `ENM015` entry and asserts the summary, the cell state, and the invalid card see it.
- **No new code.** The codes, severities, and help text are the spec-05 contract. The editor does not add a
  diagnostic code for CSV/TSV syntax, range pre-checks, or disabled cells.
- **Void:** `ParticleId.Void` is never a matrix cell or column; a loaded set containing it is an invalid-set card
  entry and blocks bulk/export. The matrix row still shows the site's valid custom cells. A test loads a set
  containing void and asserts the card, no `∅` column/header, and the bulk gate.
- **Limits:** `EnergyLimits` in Core is the single source for the range; the editor does not hard-code `-100` or
  `100`.
- **Inline placement:** the cell border/text state and tooltip carry the cell error; the form's
  `DiagnosticSummary` bar shows the filtered error/warning counts and "Open Problems"; the invalid card lists the
  entries that have no matrix cell. The matrix view model observes `DiagnosticSummary.Diagnostics`; it never runs
  validation itself. The matrix page never silently drops invalid data: invalid data is carded, the whole matrix
  and export are read-only while the card is non-empty, and only the card's explicit remove-all action can remove
  the invalid data.

### 6.3 Exact Problems navigation

The current `EnergyModelValidator` addresses an entry by domain `siteEnergyEntry`, `ObjectId = ParticleId`, and a
property such as `particleId`/`energyEv`. A particle id alone cannot identify the owning site, and a particle can
have entries on several sites. 25A3 corrects the path:

- `siteEnergySet` diagnostics: `ObjectId = siteId`, property `siteId` (duplicate set/unknown site).
- `siteEnergyEntry` diagnostics: `ObjectId = siteId`, `Property = "entry:<particleGuid>"` for unknown particle,
  duplicate entry, range, and forbidden-occupancy cases. The message keeps the particle/site text.

The editor parses `entry:<guid>` to select the site row and particle column, pages the site into view, and focuses
the cell. A set-level path selects the site and focuses the matrix. A stale/unknown id returns `null` and the
shell's existing stale-target notice applies. No compatibility path for the old particle-keyed entry is kept;
the only producer is the Core validator changed in this slice, and no test or consumer pins the old path.

The path change is not sufficient on its own: the Problems row's `NavigateCommand` currently always calls
`INavigationService.NavigateToAsync(path, NavigationIntent.SelectObject)` (`DiagnosticItemViewModel.NavigateAsync`),
so an `entry:<guid>` property would be ignored. 25A3 therefore makes the small shared Problems-navigation
correction required by spec-07 §8: `DiagnosticItemViewModel` and `DiagnosticRelatedItemViewModel` choose
`NavigationIntent.FocusProperty` when `ModelPath.Property` is non-null, otherwise `SelectObject`. The existing
project-overview tests still pass because the project provider already focuses a known property; diagnostics
without a property keep the old select-only intent. The unit test
`ProblemsChannelViewModelTests.PropertyDiagnosticsUseFocusPropertyAndBareDiagnosticsUseSelectObject` records the
intent. The end-to-end test
`SiteEnergyNavigationTests.ProblemsEditDiagnosticFocusesTheSiteEnergyCell` uses a **real `EditRejected`**: it calls
the coordinator directly with `ProjectEditor.SetSiteEnergies` and an out-of-range entry (bypassing the matrix's
range pre-check, so the Problems channel receives source `"edit"`), then executes the Problems `NavigateCommand`.
It asserts the active document is `EnergySiteEnergiesEditorDocumentViewModel`, `Matrix.ActiveCell` maps to the
`O`/`O2-` cell, `Editor.FocusRequested("matrix")` fired, and the focused element is the `MatrixControl`—not merely
that the document or site row is selected. A seeded load diagnostic is not used for this test.

This is a diagnostic-path behavior change plus a small shared navigation-intent correction, not a
code/severity/format change. It gets a Core path test, the Problems-intent unit test, and the site-energy
end-to-end test.

### 6.4 Invalid entries card

The form hosts a read-only card above/below the matrix listing every stored entry that cannot be a matrix cell:

- unknown site set (site GUID, entry count);
- unknown particle entry (site, particle GUID, value);
- duplicate entries (site, particle, all values);
- duplicate site sets for one site (`ENM014`, site, both sets and all values);
- out-of-range entry (site, particle, value, `ENM015`);
- forbidden-occupancy entry (site, particle, value, `ENM016`);
- invalid occupation set containing the implicit void (site, set members; primary link to the Particle sets
  document `model.particleSets`, `ModelEditorDomains.ParticleSet` object id = the set id, secondary link to the
  Sites document for the site's set reference; only the void member is excluded from the used-particle union and
  CSV header, and its site row still shows its valid custom cells).

The card is informational except for one action, **Remove all invalid site-energy entries**. The action is
enabled only when `CanEdit` is true and at least one invalid site-energy entry exists (a void-set-only card
shows the Particle sets link and no site-energy removal; a read-only session disables the action and never calls
the coordinator). It shows the exact rows it will remove; for a duplicate entry or duplicate set it keeps
the first stored value per `(site, particle)` and lists every discarded value in the confirmation, then builds
the valid canonical table in `SiteEnergyTable` (existing sites, valid particles, one value per entry, no
out-of-range/forbidden values), and calls `ReplaceSiteEnergies` once: one undo entry. It is the only enabled edit while the card is non-empty; every
matrix edit (cell, row/column, paste, import) and export is disabled (§5), because the coordinator validates the
whole project and a replacement cannot represent the invalid data. The void-set row's primary link is the
**Particle sets** document (`model.particleSets`) for the set id, which is the only editor that changes the
set's ordered membership; a secondary Sites link changes the site's `ParticleSetId` only. The remove-all action
does not claim to fix the set, and the card remains non-empty until the Particle sets document is fixed. Because
the coordinator validates the whole project, the remove-all action can still be rejected while the `particleSet`
error remains; the rejection changes nothing and the Particle sets link is the required first repair. After the
card is clear, the matrix becomes editable again. `SiteEnergyEditorTests.RemoveAllInvalidEntriesIsOneUndoEntryAndEnablesEditing` loads a project with an
out-of-range site-energy entry (no other error), asserts every matrix edit and export command is disabled and the
entry remains, runs the remove-all action as one undo entry, and asserts the invalid entry is gone and the matrix
edit is enabled. `SiteEnergyNavigationTests.VoidSetCardLinksToParticleSets` asserts the correct repair link, and
`SiteEnergyEditorTests.RemoveAllDoesNotFixVoidSet` asserts the action cannot remove the structure error.

## 7. Navigation, usage, inspector, and refresh

### 7.1 Explorer, descriptor, and navigation

- The Energy explorer root gains a `Site energies` child from `AllEnergy`.
- `EnergyModelEditorNavigationTargetProvider.Domains` adds `siteEnergySet` and `siteEnergyEntry`.
  `ResolveDescriptor` maps both to `SiteEnergiesEditor`.
- `EnergySiteEnergiesEditorViewModel.TryNavigate`:
  - `Activate`: return true (open the document).
  - `SelectObject`: use `path.ObjectId` as the site id; `RequestSelection(siteId)` selects the base site row and
    the matrix row; a stale id returns false.
  - `FocusProperty`: for `siteEnergySet`, select the site and focus the matrix; for `siteEnergyEntry`, parse
    `entry:<particleGuid>`, select the site/particle, page it into view, focus the matrix cell. The named
    end-to-end test asserts `Matrix.ActiveCell` maps to the cell **and** the focused element is the
    `MatrixControl`, not merely that the document/site is selected. A malformed property selects the site and
    focuses the matrix, and the editor's status text names the unresolved cell. In a read-only session the matrix
    cannot focus a cell; the site row is still selected and the matching invalid-card entry is selected or a
    status names the site/particle, so the degradation is explicit.
- Problems uses the property-aware intent from §6.3: `DiagnosticItemViewModel`/`DiagnosticRelatedItemViewModel`
  send `FocusProperty` for a path with a property, so the `entry:<particleGuid>` branch is actually reached by the
  user's Go action. A path with no property still uses `SelectObject`.
- The form's document view listens to `Editor.FocusRequested`; `"matrix"` calls the matrix control's
  `FocusActiveCell()`; other names are resolved by control name/tag like the 25A1 form.
- The `ModelEditorDocumentViewModelFactory` creates `EnergySiteEnergiesEditorDocumentViewModel` for the form
  descriptor. The document key, dirty marker, inspector, and disposal path are unchanged.

### 7.2 Usage in parameterization templates

`ModelUsageIndex.AddEnergyUses` gains:

- for each `Project.Parameterizations` template and each `template.SiteEnergyOverrides` entry, add a
  `ModelUsageEntry` to `ModelObjectRef.SiteEnergySet(override.SiteId)` with the template name, description
  `"Parameterization template (site-energy override)"`, `IsBlocking: false`, and `IsNavigable: false`.

This uses the existing `ModelUsageKind.ParameterizationTemplate` and flags from 25A2. It attributes the template
to the site even when no `SiteEnergySet` exists, because the template overrides the default zero. The site-energy
editor's "Show usages" (the base command) resolves the selected site to `(siteEnergySet, siteId)` and lists the
templates; the command's "Go" is disabled with the existing "Template editor arrives in spec 26." explanation.
Template usage never blocks deletion or a site-energy edit.

The unused `ModelObjectRef.SiteEnergyEntry(siteId, particleId)` factory is removed in the same change; the
particle is carried by the diagnostic property, not by a usage key, and no current caller uses the factory.

### 7.3 Inspector

The base `CreateInspector()` continues to use the selected site row. The editor's `GetInspectorDetails(row)`
adds:

- site name, stability, and the site's particle-set name;
- non-zero valid entry count, total/min/max eV, and unstable-barrier entry count;
- template overrides at that site (template names and the overridden particle names);
- the site's filtered error/warning counts and invalid-card count.

The no-row `GetInspectorDetails()` shows whole-table statistics: reference sites, sites with entries, non-zero
entries, unstable-barrier entries, used particles, templates overriding site energies, and invalid entries. The
base inspector still appends the usage entries and diagnostic summary. No second statistics service is added;
counts come from the project snapshot and the already-filtered diagnostics.

### 7.4 Read-only, refresh, and empty state

- **Read-only:** the shared banner is shown; the matrix uses the read-only branch, and `CanEdit` disables cell
  editing, paste, clear, row/column zero, import, and the invalid card's remove-all action; CSV export is
  available only when the invalid card is empty (the §5.3 clean-source gate still applies); the coordinator is
  never called. A Problems navigation to a site-energy entry still opens the document and selects the site row; the
  exact cell cannot be focused, so the form selects the matching invalid-card entry (when present) or shows a
  status naming the site and particle. The test
  `SiteEnergyNavigationTests.ReadOnlyProblemsNavigationSelectsSiteAndReportsCellWithoutFocus` pins this
  degradation.
- **Refresh:** `Saved` does not rebuild; `Edited`/`Undo`/`Redo` rebuild values and preserve selection by site and
  particle id when possible, **except** the pending local cell commit, which updates one cell in place and skips
  the structural reload; `Replaced` clears selection, filters, and pending import. A pending import or an open
  cell editor is cancelled on any non-`Saved` change (the local cell commit is the one synchronous exception:
  its editor is already closed by the commit).
- **Foreign edits:** a site rename/stability/set change refreshes row labels, columns, and the invalid card; a
  removed selected site selects the first visible site or clears the matrix. The form has no staged multi-field
  values, so there is no conflict banner; every committed cell is already in the project.
- **Empty:** no reference sites shows the descriptor empty message and a Sites-document hint; no used particles
  but sites exist shows a "no occupation sets" explanation and a link to particle sets; both keep the form
  reachable by keyboard.

## 8. Library, diagnostic, and boundary changes

### 8.1 `ProjectEditor.ReplaceSiteEnergies`

Add to `Mocassin.Core/Editing/ProjectEditor.Energy.cs`:

```csharp
public ProjectEditResult ReplaceSiteEnergies(
    ProjectModel project,
    ImmutableArray<SiteEnergySet> siteEnergies)
```

- It replaces `project.Model.SiteEnergies` with the supplied canonical array (default/empty becomes `[]`).
- It uses the existing `Apply` validation, so a duplicate/unknown/out-of-range array returns the original project
  with diagnostics and does not change undo/redo/save/dirty state.
- An identical array is a no-op (`Change == null`).
- The app's normal canonical builder sorts sets by `SiteId` and entries by `ParticleId`, omits empty sets, and
  never produces a set for an unknown site. The editor calls it only when the Invalid entries card is empty, so a
  normal cell/bulk replacement cannot contain or silently omit a loaded invalid entry.
- The **remove-all repair builder** (`SiteEnergyTable.BuildRepairedTable`) is the one deliberate exception: it
  runs while the card is non-empty, lists the invalid entries it will omit, keeps the first stored value per
  `(site, particle)`, and produces a valid canonical table. `ReplaceSiteEnergies` accepts that table and validates
  once. The confirmation lists every discarded value. A void-containing set is a `particleSet` error and is not repaired by this builder; its card
  row links to the Particle sets document (F-3).
- Add the line to `Mocassin.Core/PublicAPI.Unshipped.txt`; the API gate and the new editing tests cover it.
- Rejected alternative: folding `SetSiteEnergies` per changed site through `BulkEditComposer` validates the whole
  project once per site, which is unacceptable for a 1,000-site CSV import. The single replacement validates
  once and is the honest typed operation for a full-table edit.

### 8.2 Diagnostic path change

Change `EnergyModelValidator.ValidateSiteEnergies` so every entry-level diagnostic uses
`siteEnergyEntry` + `ObjectId = siteId` + `Property = "entry:<particleGuid>"`, and set-level diagnostics use
`siteEnergySet` + `ObjectId = siteId`. Keep the codes, severities, messages, and help text. Add a Core test that
asserts the path for a duplicate entry and an out-of-range entry, and a navigation test that focuses the exact
site/particle cell. No new diagnostic code and no catalog change.

### 8.3 Text-file and clipboard boundaries

- `IStorageService` gains:
  - `Task<string?> PickOpenTextAsync(string title, string extension, CancellationToken)`;
  - `Task<string?> PickSaveTextAsync(string title, string suggestedName, string extension,
    CancellationToken)`;
  - `Task<string> ReadTextAsync(string path, CancellationToken)`;
  - `Task WriteTextAsync(string path, string text, CancellationToken)`.
- `IClipboardService` gains `Task<string?> GetTextAsync(CancellationToken)`.
- `AvaloniaStorageService` implements the pickers with the existing storage-provider pattern and reads/writes
  UTF-8 without a BOM; `AvaloniaClipboardService` implements `GetTextAsync`.
- `Mocassin.App.ViewModels` stays free of `System.IO`/Avalonia tokens; the source-token architecture test remains
  green. The CSV/TSV modules take and return `string` only.
- Tests use an extended `RecordingClipboardService` and a new `FakeStorageService` in `TestSupport`; no test
  depends on a real file dialog.

### 8.4 Problems-channel navigation intent

`DiagnosticItemViewModel.NavigateAsync` and `DiagnosticRelatedItemViewModel` choose
`NavigationIntent.FocusProperty` when `ModelPath.Property` is non-null, otherwise `SelectObject`. This is a
two-file shared Diagnostics change; spec-07 §8 already requires navigation to the owning editor and property,
and the current `SelectObject`-only call would make the site-energy `entry:<particleGuid>` branch unreachable
from the Problems Go action. The change is additive to the existing intent contract: diagnostics without a
property keep the old behavior, and the project provider already focuses known properties. Tests:
`ProblemsChannelViewModelTests.PropertyDiagnosticsUseFocusPropertyAndBareDiagnosticsUseSelectObject` (intent
recording) and `SiteEnergyNavigationTests.ProblemsEditDiagnosticFocusesTheSiteEnergyCell` (real Problems channel
-> site-energy document -> exact cell).

### 8.5 No dependency or format change

No new package, project reference, data-grid control, project-schema field, or `.msl`/`.mcs` change. The only
public library surface is `ReplaceSiteEnergies`; the diagnostic path change affects in-memory diagnostics only.

## 9. Acceptance and tests

### 9.1 Ceria acceptance

File: `src/dotnet/Mocassin.App.Tests/Editors/Energy/SiteEnergyEditorAcceptanceTests.cs`
Class: `SiteEnergyEditorAcceptanceTests`
Test: `CeriaSiteEnergiesCanBeAuthoredInTheMatrixAndUndone` (`[Trait("Tier", "PR-fast")]`)

The test uses the real `ProjectSession`, coordinator, `ProjectValidator`, and `EnergySiteEnergiesEditorViewModel`
with a fake clipboard/storage boundary. It:

1. loads `samples/ceria/ceria.mocprj` and verifies the initial matrix: `O`/`O2-` is `-0.5`, valid zero cells show
   `0`, `Ce`/`O2-` and similar are disabled, and the `O transition` row is present;
2. clears the `O` row through `ClearRowCommand`; asserts one undo entry and no `SiteEnergySet` for `O`;
3. sets `O`/`O2-` to `-0.5` through the cell commit; asserts one undo entry and the sparse set contains only
   `O2-`;
4. clears the `O2-` column through `ClearColumnCommand`, undoes it, and re-applies the cell value; asserts one
   entry per action;
5. pastes a 2 × 2 block over `O`/`O transition` × `O2-`/`Vacancy` with `-0.5`, `0`, `0`, `0`; asserts one undo
   entry and the expected values;
6. exports the CSV text, changes `O transition`/`O2-` to `0.25`, imports the text through the preview/Apply
   command; asserts one undo entry and the changed value;
7. undoes and redoes the paste and import, checking the visible cell text and the project values;
8. compares the resolved site energies to the sample semantically: every non-zero value and every missing value
   maps to the sample's values (the sample's stored `Vacancy = 0` entry is the same as a missing entry);
9. asserts no `ENM014`/`ENM015`/`ENM016` diagnostics and the save point/dirty state at each step;
10. undoes every edit back to the loaded ceria table and asserts the document is clean.

The test does not create a real Avalonia window; the matrix control's pointer/keyboard behavior is covered by
`SiteEnergyMatrixControlTests`. This matches the 25A1/25A2 acceptance pattern, which drives the real editors and
coordinator headlessly.

### 9.2 Test map

| File | Coverage |
| --- | --- |
| `App.Tests/Editors/Energy/SiteEnergyEditorTests.cs` | matrix projection, paging/filter, selection, cell commit, row/column zero, disabled combinations, invalid card, empty/read-only state; the `Domains` override makes an `ENM015` entry visible in the summary/cell/card; every matrix edit is disabled while the invalid card is non-empty; the remove-all action is one undo entry and re-enables editing; a duplicate site set is carded and the remove-all merges the first values |
| `App.Tests/Editors/Energy/SiteEnergyBulkTests.cs` | rectangular selection, copy/paste, `Ctrl+X`, row/column bulk, one undo entry, no-op, fit/reject, all-or-nothing; every bulk command is disabled while the invalid card is non-empty and the invalid entry survives |
| `App.Tests/Editors/Energy/SiteEnergyCsvTests.cs` | exact header, positional metadata, particle names `siteId`/`siteName` round-trip, quoting/escapes, CRLF/BOM, invariant under `de-DE`/`en-US`, missing/extra/duplicate rows/columns, unknown ids, range/combination errors, `VoidSetIsNeverAColumn` calls the pure formatter directly and separately asserts the export command is disabled, round-trip ceria, full replacement, preview cancellation, import refused while the invalid card is non-empty |
| `App.Tests/Editors/Energy/SiteEnergyMatrixControlTests.cs` | editable `Table` role/name, one tab stop, roving active cell, `Enter`/`Escape`, arrows/Home/End/Page, copy/paste keys, focus return, `CellChanged` updates one cell and reuses the cell container without a page rebuild, read-only preview leaves no `TextBox`/`Button` and no focus stop |
| `App.Tests/Editors/Energy/SiteEnergyNavigationTests.cs` | `siteEnergySet`/`siteEnergyEntry` open/select/focus, `entry:<guid>` cell focus, Problems `NavigateCommand` reaches the exact cell and focuses the matrix control, read-only degradation selects the site/card without matrix focus, void-set card links to the Particle sets document, stale id returns `null`, explorer child and `model.open.siteEnergySet` command |
| `App.Tests/Editors/Energy/SiteEnergyUsageIndexTests.cs` | template override attributed to `SiteEnergySet(siteId)`, non-blocking/non-navigable, site deletion still blocked, no-set default override visible |
| `App.Tests/Editors/Energy/SiteEnergyInspectorTests.cs` | selected-site and whole-table stats, barrier count, template names, invalid count |
| `App.Tests/Editors/Energy/SiteEnergyUndoTests.cs` | one entry per cell/row/column/paste/import, undo/redo values, save point, no-op |
| `App.Tests/Editors/Energy/SiteEnergyRefreshTests.cs` | `Saved` no rebuild; `Edited`/`Undo`/`Redo` selection preservation; local cell commit updates one cell and skips the structural reload; `LocalCellCommitRefreshesDiagnosticsAndCommandsWithoutReload` proves the skip branch still refreshes diagnostics/commands; `Replaced` clear; pending import/open editor discarded on foreign change |
| `App.Tests/Editors/Energy/SiteEnergyReadOnlyTests.cs` | edit/paste/clear/import and the invalid-card remove-all disabled, matrix read-only/not focusable, coordinator not called; export allowed only when the invalid card is empty and disabled with invalid data; banner |
| `App.Tests/Editors/Energy/SiteEnergyAccessibilityTests.cs` | names on matrix/rows/columns/cells, text legend, keyboard-only cell edit, no colour-only state |
| `App.Tests/Editors/Energy/SiteEnergyEditorAcceptanceTests.cs` | ceria end-to-end, undo/redo across cell, row/column, paste, import |
| `App.Tests/Editors/Energy/SiteEnergyPerformanceTests.cs` | 1,000-site/63-particle projection: page has exactly 50 rows and ≤63 used-particle columns; realized editable cell containers are bounded by 50 × used particles; a local cell commit raises one `CellChanged` and zero `ContentChanged`, leaves the base site-row and page/cell container instances unchanged (the `ShouldReload` effect), and reuses the cell container; a page/filter/bulk refresh raises one `ContentChanged`. No absolute duration (matches `EditorPerformanceTests`' functional policy). |
| `App.Tests/Editors/Transitions/ChainMatrixPreviewTests.cs` | unchanged 24B read-only matrix regression |
| `App.Tests/Editors/Transitions/TransitionEditorNavigationTests.cs` | update `StaticDescriptorSetsAreDisjointAndAllIsTheirConcatenation` to expect `["stableEnvironment", "unstableEnvironment", "cluster", "siteEnergySet"]`; the disjointness/`All` concatenation checks remain. This is the existing guard the new descriptor touches. |
| `App.Tests/Diagnostics/ProblemsChannelViewModelTests.cs` | property path uses `FocusProperty`, bare path uses `SelectObject`; existing project-overview focus navigation still passes |
| `Core.Tests/Energy/SiteEnergyTests.cs` | existing validation plus the new `siteEnergyEntry` path convention |
| `Core.Tests/Editing/SiteEnergyEditingTests.cs` | `ReplaceSiteEnergies` replacement, canonical values, one change, identical no-op, invalid rejection leaves state untouched |
| `App.Tests/Editors/Energy/EnergyNavigationTests.cs` (extend) | existing stable/unstable/filter/cluster cases stay; the new site-energy explorer/command assertion lives in `SiteEnergyNavigationTests` |
| `App.Tests/Editors/Energy/EnergyUndoTests.cs` | unchanged; the site-energy cases live in `SiteEnergyUndoTests.cs` |
| `App.Tests/Editors/EditorRefreshTests.cs` / `EditorReadOnlyTests.cs` | shared framework defaults unchanged |

### 9.3 Focused commands

During implementation, run the narrowest affected commands:

```sh
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release \
  --filter "FullyQualifiedName~SiteEnergy"

dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release \
  --filter "FullyQualifiedName~SiteEnergyEditorAcceptanceTests"

dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release \
  --filter "FullyQualifiedName~ChainMatrixPreviewTests"

dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release \
  --filter "FullyQualifiedName~TransitionEditorNavigationTests"

dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release \
  --filter "FullyQualifiedName~ProblemsChannelViewModelTests"

dotnet test src/dotnet/Mocassin.Core.Tests/Mocassin.Core.Tests.csproj -c Release \
  --filter "FullyQualifiedName~SiteEnergy"
```

At the final freeze, after merging current `main`, run `./tools/verify.sh all --require` exactly once. The design
freeze itself runs only `./tools/verify.sh docs --require`.

## 10. Risks and owners

| Risk | Owner | Mitigation |
| --- | --- | --- |
| 1,000 sites × up to 63 particles makes a huge realized control tree | Builder | 50-site page, global used custom-particle columns (≤63), site filters, no 2D virtualization; `SiteEnergyPerformanceTests` asserts exactly 50 page rows, ≤63 columns, bounded realized cell containers, and a one-cell `CellChanged` commit with no page rebuild. |
| CSV ambiguity after a particle/site rename or duplicate names | Builder | Site `siteId` is the row identity; the first two columns are positional metadata; a particle named `siteId`/`siteName` is a normal later column; a renamed/duplicate/unknown particle column rejects the whole file; the UI says re-export after a rename. Tests under two cultures. |
| Undo granularity surprises (per cell vs. grouped) | Builder | Immediate cell commit is one entry; every bulk action is one entry; the user guide states it; `SiteEnergyUndoTests` pins it. |
| Editable matrix drifts from the 24B preview | Builder | Optional `IMatrixEditHandler`; the read-only path is unchanged; the existing `ChainMatrixPreviewTests` regression plus new editable-control tests; `CellChanged` is the only new update path on the editable branch. |
| Local cell commit is immediately undone by the generic `Edited` reload | Builder | `ModelEditorViewModel.ShouldReload` returns false only for the pending `PendingLocalCellCommit`; `RefreshOptions` calls `UpdateCell`; every other edit/undo/redo/page change still reloads. `SiteEnergyPerformanceTests` asserts one `CellChanged`, zero `ContentChanged`, and no base-table reload. |
| Diagnostic path or Problems-intent change breaks a consumer | Builder | Only the Core validator emits the site-energy path; `DiagnosticItemViewModel`/`DiagnosticRelatedItemViewModel` keep `SelectObject` for property-less paths; Core path, Problems-intent, and end-to-end site-energy navigation tests; no persisted format. |
| `ReplaceSiteEnergies` becomes an unvalidated back door | Builder / Reviewer | It uses the shared `Apply` validator; identical no-op; public API gate and editing tests; no view-model-built `ProjectChange`; bulk is gated by the invalid card. |
| Full-snapshot CSV accidentally clears data | Builder | Import preview names the scope, requires the complete site/particle set, is one undo entry, and is disabled while the invalid card is non-empty; a project change discards the preview. |
| Pending import or cell editor races a foreign edit | Builder | Cancel the editor and discard the pending import on any non-`Saved` `ProjectChanged`; rebuild selection by id. |
| Loaded invalid data (duplicates/unknown/forbidden/void) is dropped by a bulk edit | Builder | Invalid entries card, row status badge, diagnostics summary; every matrix edit (cell, row/column, paste, import) and export are disabled while the card is non-empty; the card's single remove-all action lists the entries it removes and is one undo entry; editing resumes only when the card is clear. `SiteEnergyEditorTests`/`SiteEnergyBulkTests`/`SiteEnergyCsvTests` pin it. |
| Invariant-only decimals surprise a comma-locale user | Builder | Visible `.`/eV hint in the cell tooltip, import/export dialog, and user guide; two-culture tests. |
| Accessibility of a 2D matrix | Builder | One tab stop, roving active cell with a changing accessible name, text legend, named rows/columns/cells through `MatrixRowViewModel.AccessibleName`/`ColumnAccessibleNames`, keyboard-only tests, no colour-only state. |
| Scope creep into 25B/25C/26/27 or solver | Builder / Reviewer | §1.2 non-goals; no new package/format/solver path; review checks the diff. |

## 11. Round-1 resolution map

| Finding | Severity | Resolution in this note | Named evidence |
| --- | --- | --- | --- |
| F1 Problems navigation unreachable | Major | D-11/§6.3/§7.1/§8.4: `DiagnosticItemViewModel` and `DiagnosticRelatedItemViewModel` use `FocusProperty` when the path has a property; the site-energy editor parses `entry:<guid>` under `FocusProperty`; read-only degradation is explicit. | `ProblemsChannelViewModelTests.PropertyDiagnosticsUseFocusPropertyAndBareDiagnosticsUseSelectObject`; `SiteEnergyNavigationTests.ProblemsEditDiagnosticFocusesTheSiteEnergyCell` |
| F2 missing `AllEnergy` guard update | Major | §3.3 and §9.2: the existing four-descriptor test is updated; a new site-energy explorer/command assertion is added. The sweep found no other exact energy-array assertion: the existing explorer test builds only the Model/Transitions roots, and the `All.Count`/distinctness checks use computed lengths. | `TransitionEditorNavigationTests.StaticDescriptorSetsAreDisjointAndAllIsTheirConcatenation`; `SiteEnergyNavigationTests.EnergyRootAndCommandIncludeSiteEnergies` |
| F3 implicit-void contradiction | Major | D-3/§3.2/§3.4/§5.3/§6.2/§6.4: void is never a column or union member; a loaded set containing it is an invalid-card entry with the primary repair link to the Particle sets document (set id) and a secondary Sites link; its site row keeps valid custom cells; matrix edit/export gated and the remove-all cannot fix the `particleSet` error. | `SiteEnergyCsvTests.VoidSetIsNeverAColumn`; `SiteEnergyNavigationTests.VoidSetCardLinksToParticleSets`; `SiteEnergyEditorTests.RemoveAllDoesNotFixVoidSet` |
| F4 bulk drops invalid data | Major | D-6/§3.4/§5.1/§5.2/§5.4/§6.4: every matrix edit (cell, row/column, paste, import) and export is disabled while the invalid card is non-empty; the card's single remove-all action is explicit and one undo entry; editing resumes only when the card is clear; duplicate site sets are carded and merged by the first value. | `SiteEnergyEditorTests.RemoveAllInvalidEntriesIsOneUndoEntryAndEnablesEditing`; `SiteEnergyEditorTests.DuplicateSiteSetIsCardedAndRemoveAllMergesFirstValues`; `SiteEnergyBulkTests`/`SiteEnergyCsvTests` invalid-entry disable cases |
| F5 CSV metadata name collision | Minor | D-7/§5.3: first two columns are positional metadata; a particle named `siteId`/`siteName` is a later particle column; only duplicate particle columns reject. | `SiteEnergyCsvTests.ParticleNamedSiteIdOrSiteNameRoundTripsByPosition` |
| F6 entry diagnostic domains unstated | Minor | D-16/§3.4/§6.2: `Domains = [siteEnergySet, siteEnergyEntry]`; the summary/cell/card see `ENM015`/`ENM016`. | `SiteEnergyEditorTests` seeded-`ENM015` case |
| F7 unnamed performance evidence | Minor | D-17/§3.4/§4.3/§9.2: `CellChanged` incremental update; named performance test with bounded page/containers and no full rebuild; no absolute duration (repo policy). | `SiteEnergyPerformanceTests` |
| F8 read-only exact cell unspecified | Note | §4.3/§7.1/§7.4: read-only opens the document, selects the site row, selects the matching invalid-card entry or shows a status; no matrix focus. | `SiteEnergyNavigationTests.ReadOnlyProblemsNavigationSelectsSiteAndReportsCellWithoutFocus` |
| F9 row/column accessible-name data path | Note | §4.2/§4.4: `MatrixRowViewModel.AccessibleName` and `MatrixViewModel.ColumnAccessibleNames` carry the names; the control uses them with the preview fallback. | `SiteEnergyAccessibilityTests` |

### Round-2 findings

| Finding | Severity | Resolution in this note | Named evidence |
| --- | --- | --- | --- |
| F-1 cell commit vs `Edited` refresh | Major | D-17/§3.3/§3.4/§4.3: `PendingLocalCellCommit` + `ModelEditorViewModel.ShouldReload(ProjectChangedEventArgs)` skip the structural reload for the local commit; `RefreshOptions` calls `UpdateCell`, not `Set`; every other `Edited`/`Undo`/`Redo` still reloads. | `SiteEnergyPerformanceTests.LocalCellCommitRaisesOneCellChangedAndNoContentChanged`; `SiteEnergyMatrixControlTests` cell-container reuse |
| F-2 remove-all forbidden by §8.1 | Major | §6.4/§8.1: the normal builder is used only when the card is empty; the **remove-all repair builder** is the one permitted non-empty replacement; it lists the omitted entries, keeps the first per `(site,particle)`, and commits one `ReplaceSiteEnergies`. | `SiteEnergyEditorTests.RemoveAllInvalidEntriesIsOneUndoEntryAndEnablesEditing` |
| F-3 void repair links to Sites | Major | §3.2/§3.4/§6.4: the primary link is the **Particle sets** document (`model.particleSets`, set id); a secondary Sites link changes the site reference; the remove-all cannot fix the `particleSet` error. | `SiteEnergyNavigationTests.VoidSetCardLinksToParticleSets`; `SiteEnergyEditorTests.RemoveAllDoesNotFixVoidSet` |
| F-4 duplicate site sets omitted from card | Minor | §6.2/§6.4: the card lists duplicate site sets and the remove-all merges first values and lists discarded values. | `SiteEnergyEditorTests.DuplicateSiteSetIsCardedAndRemoveAllMergesFirstValues` |
| F-5 end-to-end test does not pin focus/source | Minor | §6.3/§7.1/§9.2: the test uses a real `EditRejected` (source `"edit"`) and asserts `Matrix.ActiveCell` plus the focused `MatrixControl`, not merely selection. | `SiteEnergyNavigationTests.ProblemsEditDiagnosticFocusesTheSiteEnergyCell`; `ProblemsChannelViewModelTests.PropertyDiagnosticsUseFocusPropertyAndBareDiagnosticsUseSelectObject` |
| F-6 remove-all not gated by `CanEdit` | Minor | §6.4/§7.4/§9.2: the action requires `CanEdit` and at least one invalid site-energy entry; read-only disables it and never calls the coordinator. | `SiteEnergyReadOnlyTests` |
| F-7 export availability conflict | Minor | §3.4/§4.3/§5.4/§7.4/§9.2: export is available in read-only only when the invalid card is empty; the clean-source gate applies in both modes. | `SiteEnergyReadOnlyTests` clean vs invalid export cases |
| F-8 void-header test unobservable through export | Note | §3.2/§9.2: `VoidSetIsNeverAColumn` calls the pure formatter directly for the header and separately asserts the export command is disabled. | `SiteEnergyCsvTests.VoidSetIsNeverAColumn` |
| Other: `ENM016` is a Warning | Note | §3.4: the cell-edit gate is a product rule; `ENM014`/`ENM015` would reject, while `ENM016` would be accepted and could be silently dropped, so it is gated too. | `SiteEnergyEditorTests` invalid-card gate case |

## 12. Reviewer checks (settled trade-offs)

These are decided, not deferred; the reviewer should check they are the right trade-offs:

1. **Full-snapshot CSV.** D-7 keeps the safety of a complete site/particle set and rejects partial import. This is
   deliberate: a partial matrix with "missing means unchanged" has no unambiguous blank/0/remove semantics in the
   same file.
2. **Problems-intent change.** D-11 changes two shared Diagnostics classes, not just the site-energy editor. This
   is the smallest change that makes the exact cell reachable and aligns the Problems Go action with spec-07 §8;
   the alternative was to make `SelectObject` secretly property-aware, which would break the intent contract.
3. **Hidden base table.** §3.1 uses the base `ModelEditorViewModel<CellSite>` table only as a non-rendered site
   index for the shared inspector/usage/state. No search/severity/multi-select/table surface is exposed.
4. **Paging, not 2D virtualization.** 50 rows × the used custom-particle union (≤63) plus filters is the
   no-general-grid answer; `SiteEnergyPerformanceTests` is the named functional budget, not a timing gate.
5. **Invalid-card gate.** Every matrix edit (cell, row/column, paste, import) and export is disabled while the card
   is non-empty; the card's single remove-all action is the explicit repair surface and lists what it removes. A
   per-entry clear cannot be allowed while another invalid entry exists because the coordinator validates the
   whole project. Editing resumes after the card is clear.

## 13. Implementation clarifications (round-3 review)

- **`ShouldReload` skip branch.** The private `RefreshDiagnostics`/`RefreshCommands` are called directly from the
  `ModelEditorViewModel.ProjectChanged` partial when `ShouldReload` is false; only `Reload` is skipped. The named
  `SiteEnergyRefreshTests.LocalCellCommitRefreshesDiagnosticsAndCommandsWithoutReload` fails if that refresh is
  removed.
- **`ENM016` rationale.** `ENM016` is a warning, not a rejection. `SetSiteEnergies` stores the replacement set
  unchanged, and `SiteEnergyTable.SetCell` copies the site's other entries, so a cell edit preserves an `ENM016`
  entry for another particle; the forbidden cell is disabled so a cell edit cannot target it. The card includes
  `ENM016` and the gate covers it because the card is the single explicit repair surface and a full-array
  bulk/canonical replacement would omit the warning. The uniform gate keeps that removal explicit rather than
  claiming a cell edit would drop it.
- **Void wording.** Only the void member is excluded from the used-particle union and CSV header; the site row
  and its valid custom members remain. The void test asserts the row/custom member, not just the missing `∅`
  column.
