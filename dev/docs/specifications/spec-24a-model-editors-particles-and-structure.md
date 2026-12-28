# Spec 24A — Shared Editor Framework, Particles, and Structure

## Purpose

Give users a productive, keyboard-complete way to author the first half of the model. Particles, particle sets, the
space group, the cell, the sites, and visual-only dummy positions must be editable without the CLI, with symmetry
consequences visible **before** a change is applied and with precise error navigation. The framework built here is
the editing surface every later model editor reuses; it must not teach a lesson spec-24B or spec-25 has to
unlearn.

## Scope

In scope: the shared virtualized table, column policy, selection/detail splitter, focus/keyboard behavior, and
reference picker; `ModelEditorDocumentViewModel`/`ModelEditorViewModel`/detail base, row projection, multi-select,
search/filter/sort, empty states, and local field state; the app-side `ModelUsageIndex`; particle/set editors with
drag-and-drop and keyboard equivalents; the space-group picker with operation details and pre-apply orbit preview;
the cell-parameter editor with expressions, crystal-system locks, live vectors/volume, and geometry diagnostics; the
site table with P1 preview, overlap warnings, and blocked-deletion dependents; dummy positions and the structure
summary; navigation/explorer/inspector/document registration; inline validation, domain summary, and undo/redo;
one additive Core API, one additive app-local setting, tests, and documentation.

Out of scope: **no transition editors** (spec-24B; transitions are read only to count references); **no energy,
lattice, simulation, parameterization, job-template, build, 3D, run-monitoring, results, or analysis UI**; **no broad
cascade deletion** (the only cascade is a site whose remaining blocking dependents are model energy references:
stable/unstable environment filters and cluster centre sites; template site-energy entries are advisory and are not
cascade-deleted, ADR 0020); **no new data-grid or third-party grid dependency**; **no shell/workspace/settings/theming/
lifecycle redesign**; **no format, schema, version, CLI-behavior, diagnostic-code, or manifest change**; and **no 3D**
(the P1 preview is an embedded viewer instance with the shared software 2D fallback).

### Original reference

- **Particles:** two WPF `DataGrid`s — particles (name, symbol, charge, vacancy) and sets (name plus drag-and-drop
  particles from a row header). Void is implicit at index 0.
- **Structure:** a space-group table with 274 entries and an operations list; a cell-parameter editor that locks
  dependent fields; a cell-site table (A, B, C, stability, particle set) with a live P1 expansion preview; dummy
  positions.
- Validation lived in a separate "Model Validator" console tab; editors showed inline errors inconsistently and had
  no undo/redo.

**Preserved intents:** implicit read-only void particle; sets as ordered occupation lists with a default
occupation; a searchable space-group chooser with visible operations; crystal-system field locking; the P1
expansion preview as the way a user understands symmetry; dummy positions as visual-only helpers; a structure
summary.

**Corrected:** immutable model values edited only through the edit coordinator; undo/redo for every edit; inline
validation with navigation instead of a separate validator tab; a pre-apply compatibility preview for space-group
changes; exact P1 canonical order from the symmetry services (never a re-derived order); no `DataGrid`; no
`System.Windows.*`.

## Design

### 1. Position in the shell

This specification adds one registration method and fills existing seams. It changes no region, command model,
document-key shape, lifecycle, or settings schema beyond the additive field in §8.

| Seam | Use here |
| --- | --- |
| `DocumentKinds`, `DocumentViewModel` | five document kinds and five editor documents (four master-detail, one form) |
| `INavigationTargetProvider` | `particle`, `particleSet`, `structure`, `cellSite`, `cellDummyPosition` domains |
| `IExplorerNodeProvider` | a `Model` node with Particles, Particle sets, Structure, Sites, Dummy positions |
| `IInspectorContributor` | usage counts, dependents, and key facts for the selected object |
| `ICommandCatalog`, `IMenuItemProvider` | Model-menu entries that open editors and navigation commands; gestures that act on a focused editor stay document-local |
| `ProjectEditCoordinator`, `ProjectSession` | only write path; `ProjectChanged`/`EditRejected` drive refresh and inline errors |
| `ValidationCoordinator` | domain diagnostics filtered from existing validation state; this specification never runs the pipeline |
| `LayoutSettings` | additive `editorFraction` (§8) |
| `AppServiceRegistration` | `AddMocassinModelEditors` after `AddMocassinViewModels`, registering preview/validator services |

Editor view models live in `Mocassin.App.ViewModels/Editors/**` and views in `Mocassin.App.Views/Editors/**`, so the
existing `ViewLocator` convention resolves detail templates without a registry.

`Mocassin.Symmetry` is currently reachable only transitively. This specification adds an explicit
`Mocassin.Symmetry` **project reference** to `Mocassin.App.ViewModels` — an in-repo reference to an existing library,
not a package or external dependency. `AddMocassinModelEditors` registers `IStructurePreviewService` and
`IStructureValidator` as singletons; their optional constructor parameters resolve to embedded-catalog defaults.
View models consume those services and `TransitionPathResolver`; they never re-derive symmetry or paths.

### 2. Editor framework

```csharp
internal abstract partial class ModelEditorViewModel : ObservableObject, IDisposable
{
    public ProjectSession Session { get; }
    public ProjectEditCoordinator Coordinator { get; }
    public ModelTableViewModel Table { get; }                  // rows, columns, search, filter, sort, multi-select
    public ModelUsageIndex Usages { get; }                     // rebuilt lazily per Project snapshot
    public IReadOnlyList<Diagnostic> Diagnostics { get; }      // this editor's domains only
    public ModelEditorState State { get; }                     // Empty, Ready, ReadOnly
    public IRelayCommand AddCommand { get; }
    public IRelayCommand RemoveCommand { get; }
    public IRelayCommand DuplicateCommand { get; }
    public IRelayCommand ShowUsagesCommand { get; }
    public void RequestSelection(Guid objectId);
    public void RequestFocus(string property);
}

internal abstract class ModelEditorViewModel<TModel> : ModelEditorViewModel
{
    protected abstract ModelTableRow ToRow(TModel model);
    protected abstract ModelDetailViewModel CreateDetail(TModel model);
}

internal abstract partial class ModelDetailViewModel : ObservableValidator
{
    public bool HasUncommittedChanges { get; }                  // multi-field forms only
    public IRelayCommand ApplyCommand { get; }
    public IRelayCommand RevertCommand { get; }
    public void FocusField(string property);
}

internal sealed class ModelEditorDocumentViewModel : DocumentViewModel
{
    // Key/Title/Icon/ToolTip from the domain descriptor; hosts a ModelEditorViewModel;
    // implements IInspectorContributor and handles NavigationIntent.
}

internal sealed class StructureEditorDocumentViewModel : DocumentViewModel
{
    // A form document: two detail forms (space group, cell parameters) plus the summary.
    // Shares detail/validation/coordinator plumbing but has no table or row selection.
}
```

- **Two document shapes.** Particles, sets, sites, and dummy positions are master-detail documents. Structure is a
  form document with two detail forms and a summary.
- **One tab per domain.** `DocumentKinds` gains `model.particles`, `model.particleSets`, `model.structure`,
  `model.sites`, and `model.dummyPositions`; the explorer `Model` node maps each to its `ModelPath` domain.
- **The table selects; the detail edits.** The document is `selection surface | splitter | ContentControl`; the
  detail data template is resolved by `ViewLocator` from the detail view-model type.
- **List framework is `ObservableObject`; detail is `ObservableValidator`.** Validation belongs to editable field
  values in the detail view model.
- **Immediate versus explicit apply.** A single-field edit commits on `Enter` or focus loss as one undo entry. A
  multi-field form (particle add, set add, site add, cell parameters) assembles all fields into one
  `ProjectEditResult` and one undo entry behind Apply; Revert restores the last committed values. Nothing is
  written before Apply.
- **Editing path.** The detail calls the same typed `ProjectEditor` operations as the CLI (`AddParticle`,
  `UpdateParticle`, `RemoveParticle`, `AddParticleSet`, `SetSpaceGroup`, `SetCellParameters`, `AddCellSite`,
  `AddDummyPosition`, …) and commits through the additive coordinator overload (§9), which records one undo entry
  and raises `EditRejected` with diagnostics on failure. View models never mutate a `Project` or domain object and
  never build a `ProjectChange`.
- **Local state refresh by `ProjectChanged` kind.**
  - `Saved` — update dirty/save-point state and title only; do not rebuild rows or invalidate an open form.
  - `Edited`, `Undo`, `Redo` — rebuild rows preserving selection by object id. An open form with uncommitted
    changes compares its object by id in `Previous` and `Current`:
    - value-equal → keep the form, refresh reference options only;
    - value-changed → keep fields, refresh options, show "The project changed elsewhere", keep Apply enabled
      (last writer wins), and let Revert restore the committed value;
    - removed → disable Apply and offer to close; never rebase silently.
  - `Replaced` (reload/recovery) — discard uncommitted forms, rebuild rows and options from the new snapshot.
  - A change in another domain only refreshes reference-picker options.
- **Read-only sessions** disable Add/Remove/Duplicate/Apply, show the read-only banner, and never call the
  coordinator (a reached Apply would return `ReadOnly`; the editor also guards locally).
- **Empty states** name the next action ("No particles yet — Add a particle or open a sample project") and keep Add
  reachable by keyboard.

**Usage index.** `ModelUsageIndex` is built lazily per immutable `Project` reference and answers "how many objects
reference this one" for the usage column and "which objects are these" for blocked delete and the inspector. It
walks the project value and attributes:

- particles → particle sets, state changes (donor/acceptor), transitions through chain → group → state change;
- particle sets → cell sites;
- cell sites → MMC transitions (`SiteAId`/`SiteBId`), KMC transitions through their resolved reference path (each
  point resolved by `TransitionPathResolver`, yielding the owning `CellSiteId`), occupation exchanges and their
  dopings, and model energy references (stable and unstable environment filters and cluster centre sites). A
  parameterization template `siteEnergies` entry that names the site is shown as an advisory, non-blocking
  `ParameterizationTemplate` usage entry; it is not a model energy reference and never blocks deletion (ADR 0020).

The index is an **affordance and pre-check**, not a validator: it uses the same symmetry/transition/energy/lattice
services the compiler uses and never re-implements their rules. KMC path resolution is required because the
structural validator deliberately does not check resolved paths; the index is the only pre-apply view of that
dependency.

### 3. Table surface, column policy, and focus

The production surface is one `UserControl` (`ModelTableSurface`) in `Mocassin.App.Views/Editors`, bound to a
`ModelTableViewModel`. It composes a header `Grid`, a virtualized `ListBox`, and the production
`scroll-gutter-right` class — not a `TemplatedControl`.

- **One column policy.** `ModelColumn` is a view-model value `{ Header, ModelColumnWidth Width, double Minimum,
  ModelSortKind SortKind, bool IsSortable }` with `ModelColumnWidth { Fixed(double Pixels), Star(double Weight) }`.
  The view maps it to `GridLength`; view models never reference `Avalonia.Controls`. Header and rows consume the
  same list, so columns cannot drift. The 20 px scroll gutter is reserved as in the shell baseline.
- **Typed sorting.** `ModelSortKind { Text, Number, Id }` gives name, charge, orbit size, and coordinate columns the
  right comparer; do not sort formatted text.
- **Search and filter** are app-side over the row projection (one search box, one severity filter), with the match
  count announced to assistive technology.
- **Content-height list and action row.** The selection card places one horizontal **Add / Remove / Duplicate**
  action row directly under the row list (4 px gap), rendered from the same ordered `ListActions` the context menu
  uses. The virtualized list takes its content height up to the available card height, so a short list keeps the
  action row immediately under the rows and a long list fills and scrolls. Command enablement stays authoritative:
  read-only sessions and the read-only default building block render the same row disabled. Filter lists put the
  horizontal action row above their header/list; nested cluster offset, chain position, and KMC reference-path
  rows sit directly under their lists with their domain action sets. `Show usages` stays a toolbar action.
- **Focus and tab order.** The selection surface is exactly one tab stop, whatever the selection state. Row
  containers are not tab stops (`ListBoxItem.IsTabStop="False"`), and the list uses one-shot tab navigation
  (`KeyboardNavigation.TabNavigation="Once"`), so forward `Tab` moves from the list to the first enabled action
  button (Add, then the other enabled actions in order), then to the detail pane's first editable field, including
  immediately after `Home` or `End`. When no action is enabled, focus falls through to the detail. If one-shot
  mode does not produce that behavior on the pinned Avalonia version, a deterministic `KeyDown` handler on the
  list moves focus on `Tab` and only then. A real-key headless test proves `Home → Tab` and `End → Tab` reach the
  action path and the detail pane.
- **Row activation.** `Enter` on a focused row opens/focuses the detail editor; double-click does the same. Arrow
  keys keep list selection; `Ctrl`/`Shift` extend it where multi-select is enabled.
- **Multi-select** is enabled for particles, sets, and sites where bulk deletion is safe under the same
  blocked-delete checks.
- **Bulk operations are one undo entry, all-or-nothing.** The framework composes a bulk action as one
  `Func<ProjectEditor, Project, ProjectEditResult>`: it folds typed single-object operations over a candidate,
  accumulates diagnostics, and returns one result spanning original and final value. A mid-batch rejection
  discards the candidate — project, undo, redo, save point, and dirty state are untouched — and the inline summary
  names the failing object and reason. Bulk delete of n objects is one entry; if any selected object is
  referenced, the whole batch is refused and every dependent is listed.
- **Accessibility.** Every control has an automation name and role; the table exposes a list role; row severity is
  text, not colour; the splitter is named and keyboard-resizable.

### 4. Reference pickers and numeric expressions

**Reference picker.** Avalonia has no searchable combo, so `ReferencePickerViewModel<TReference>` provides
`SearchText`, `Options` (display name plus disambiguating details), `Selected`, `Placeholder`, `IsEnabled`, and
`ValidationMessage`, and can compose a search box with a filtered combo. Views where the option set is small
(occupation-exchange site/source/target, doping primary/dependent, chain-position group, and KMC/MMC chain
pickers) render the drop-down directly without a search box; the cell-site particle-set and state-change
donor/acceptor pickers retain the search box, as do the space-group catalog and other explicitly searchable
fields. When shown, typing filters; `Down`/`Up` moves; `Enter` selects; `Escape` closes.

**Numeric expression.** Cell lengths, angles, and fractional coordinates accept `+ - * / ^`, parentheses, unary
minus, constants `pi` and `e`, and functions `sqrt`, `ln`, `exp`, `abs`. Parsing is culture-invariant
(`double.Parse` with `NumberStyles.Float` and `InvariantCulture`) and uses a hand-written recursive-descent parser
with no dependency, bounded input length (128), bounded depth (16), and rejection of non-finite results as inline
errors.

- **Lexing.** A token is a number, identifier, operator, or parenthesis. A number is
  `digits [ "." digits ] [ ("e"|"E") [ "+"|"-" ] digits ]`: exponent notation belongs to the number and requires at
  least one exponent digit, so `1e5` and `2e-3` are numbers while `1e` and `2e` are malformed numbers, not
  `1 * e` or `2 * e`. The identifier `e` is the constant only when not preceded by a digit sequence; there is no
  implicit multiplication (`2 pi` is an error), and no variable names exist.
- **No trigonometric functions in v1.** Angle fields are degrees while expressions are unitless, so `sin(30)` has
  two defensible meanings; trigonometric input waits for a unit-convention decision and the limitation is
  documented and tested.
- **Non-exact fractions are warned, not corrected.** `1/3` is a double; the P1 preview surfaces the symmetry
  exact-grid rounding diagnostic as a warning and never rewrites the value.

### 5. Particle and set editors

**Particles document** (`model.particles`)

- Columns: name, symbol, charge, vacancy, usage count (sets and transitions), and row severity badge.
- The implicit void particle is pinned first, read-only, with an explanation; it is never persisted and never
  counted as authored.
- Add creates a particle with a unique default name (`Particle 1`, `Particle 2`, … case-insensitive) and charge 0,
  as one undo entry.
- Charge and symbol edits commit as one undo entry per field and refresh dependents immediately.
- The vacancy toggle warns when the default occupation is charged.
- Duplicate copies fields with a new id and unique name and selects the copy as one undo entry. Multi-select and
  bulk delete remain one composed all-or-nothing operation; there is no bulk set-charge action.
- Delete is **blocked** when referenced: list dependents from the usage index and offer "Show usages" navigation.
  The structural validator also rejects a dangling particle reference; tests assert pre-check and rejection agree.

**Particle-sets document** (`model.particleSets`)

- Columns: name, member count, usage count.
- Detail: ordered member editor with a "Project particles" drag source, an ordered list, the first member badge
  "default occupation", and Add/Remove/Move-up/Move-down buttons for keyboard users.
- Drag-and-drop and keyboard are both first-class; every drag action has a button equivalent and a test.
- Void cannot be a member and an empty set is invalid; the error is inline and Apply is disabled.
- Occupation chips preview allowed occupations in member order with the default badge.
- Deleting a set used by a site is blocked with the dependent site list.

**Drag source reconciliation.** The set detail carries its own "Project particles" list as the drag source, so the
workflow works inside one document, keyboard included. Cross-document drag is fragile and is not used; the
particles document remains the place to edit particle fields.

### 6. Structure documents

**Structure document** (`model.structure`) is a form document, not master-detail. The form is presented as two
side-by-side cards at a **0.45/0.55 editable/derived split**, each with its own `ScrollViewer`: the left card holds
the settable space-group search/selection controls, the six cell-parameter fields, the apply/revert/reset actions,
and the inline lock and validation text next to those controls; the right card holds the derived space-group
operation/multiplicity/crystal-system/current-setting/compatibility/orbit/diagnostic blocks, the resolved cell
crystal system, the cell vectors/volume/geometry diagnostics, and the structure summary. The toolbar and read-only
banner stay above both cards. The operation, orbit, summary, search-result, and action rows wrap or compact and the
cell inputs use a star width, so the recorded 684 px and 510 px centre widths do not clip content while the
editable controls stay usable at the 900 × 600 minimum. Both cards bind the same form view models, so the split
duplicates no logic or binding and keeps the initial focus on the space-group search.

- **Space group.** A searchable picker over the 274 catalog settings by number, Hermann–Mauguin, Hall symbol, or
  crystal system; an axis/origin settings selector; a details panel with operation count, general multiplicity,
  crystal system, and the operation list in matrix/translation and human-readable form. Changing the setting never
  applies immediately: the editor builds the candidate `StructureModel`, runs `IStructurePreviewService.TryCreatePreview`
  and `IStructureValidator.Validate`, and shows new orbit sizes, overlapping sites, and cell-parameter violations
  before confirmation. Confirmation applies one undo entry.
- **Cell parameters.** Six fields with units (Å, degrees) and the expression grammar. Dependent fields are locked
  by the resolved crystal system with a tooltip explaining why. Live cell vectors and volume come from
  `CellGeometry.TryCreate` on candidate values. Invalid angle combinations show the geometry diagnostic, not a
  rewritten message. "Reset to cubic" and "Reset to defaults" are explicit commands with confirmation. Field locks
  are an affordance only; `CellGeometry` is the validity authority, and a test cross-checks the lock table against
  geometry diagnostics for every crystal system.
- **Structure summary (named sources only).** Every value comes from the preview the editor already builds or from
  the structure value; this specification does **not** call `ModelStatistics`:
  - reference-site count ← `StructureModel.Sites.Length` (equal to `StructurePreview.Orbits.Length`);
  - P1 position count ← `StructurePreview.PositionList.Length`;
  - stable/unstable **P1 position** counts ← counted from `StructurePreview.PositionList` by the owning reference
    site's stability (`ExpandedSite.ReferenceSiteIndex` indexes the input sites in `StructureModel.Sites` order),
    labelled "positions", never "sites";
  - cell volume ← `StructurePreview.CellVolumeAngstrom3`;
  - orbit table ← `StructurePreview.Orbits` (representative, multiplicity, position indices);
  - reference-site density `= ReferenceSiteCount / CellVolumeAngstrom3` in Å⁻³; particle-number density is a
    lattice/simulation quantity and is not shown here;
  - large-P1 performance warning from the structure validator.

**Sites document** (`model.sites`) — master-detail.

- Columns: name, A/B/C, stability, particle set, orbit size, multiplicity, Cartesian position.
- Detail: name, three fractional fields (expression-capable), stability, particle set (reference picker), orbit
  size and multiplicity (read-only from preview), Cartesian position (read-only).
- **P1 preview panel** below the fields, as a toggle, not a tab. "This site's orbit" rows show fractional position,
  Cartesian position, canonical `P` index, and orbit-member index. "Whole structure" lists every canonical P1
  position in `P` order plus an embedded reusable viewer preview with 3D and a–b/a–c/b–c orientation presets.
  Overlaps are marked with glyph and text.
- **No generating-operation label.** No symmetry preview API exposes the operation mapping a reference position to
  an orbit member. The editor shows positions and indices only and does not re-derive the operation in a view
  model. A labelled operation needs a later preview API and a design decision.
- Add requires stability, a particle set, and three coordinates; it is refused with an empty/duplicate-name or
  missing-set error and is never added half-valid. Duplicate copies the fields and ids through `AddCellSite` with a
  new id and unique name as one undo entry; the copy keeps the same coordinates, so `STR007` flags the overlap
  until its coordinates are edited.
- **Deletion.** Blocking dependents come from the usage index and are exactly: MMC transitions selecting the site
  (`SiteAId`/`SiteBId`); KMC transitions whose resolved reference path lands on it; occupation exchanges at the
  site and their dopings; and model energy references (stable/unstable environment filters and cluster centre
  sites). Parameterization-template site-energy entries are advisory, non-blocking usage entries: deleting a site
  leaves them stale (the model signature changes and `PRM001` flags the template; explicit template rebase drops
  removed `(siteId, particleId)` entries), and the site-deletion actions never cascade or mutate templates. Two
  actions:
  1. **Delete site** (default) — blocked when any blocking dependent exists, listing dependents with navigation.
  2. **Delete site and energy references** — enabled only when the only blocking dependents are model energy
     references (filters and cluster centres; advisory template site-energy usage does not affect eligibility); one
     undo entry through `ProjectEditor.RemoveCellSiteAndEnergyReferences`, with a confirmation listing removed
     model energy objects. Template site energies are not removed or rewritten. Never offered while an
     MMC/KMC/exchange/doping dependent exists.
  The index is the blocking authority because the structural validator does not check every case: it validates a
  dangling occupation exchange and Core-owned energy references, but MMC site ids and KMC resolved paths are
  symmetry rules that run only in the full pipeline. A test asserts the index and Core rejection agree wherever
  Core checks apply, and that the energy-reference action is refused when a non-energy dependent exists and leaves
  template site-energy entries untouched when it runs.
- **Stability changes** warn when an MMC transition selects the site or a resolved KMC path point lands on it,
  because the change can invalidate symmetry rules without the structural validator blocking the edit. The
  Problems channel reports resulting diagnostics after the edit; the editor warns but does not block.

**Dummy-positions document** (`model.dummyPositions`) — a small master-detail with name and three fractional
fields, a distinct marker glyph in every list and preview, and no physics. **Duplicate** copies the name (unique)
and fractional position through `AddDummyPosition` as one undo entry and selects the copy. It is its own document,
not a nested tab inside the structure editor.

### 7. Validation, navigation, and commands

- **Diagnostics.** Each editor filters current `ValidationCoordinator` state to its own domains by
  `ModelPath.Domain` and shows a summary bar with error/warning counts. It does not run validation, duplicate
  Problems, or claim an edit is "fully validated" because Apply succeeded. "Open Problems" activates the existing
  channel; inline entries navigate to the field.
- **Navigation.** Each provider handles `NavigationIntent`: `Activate` opens or activates the document;
  `SelectObject` selects the row by object id; `FocusProperty` selects and focuses the named field. The `structure`
  domain has no authored object id (diagnostics carry `Guid.Empty` plus a property such as `name`, `spaceGroup`,
  or `cell`), so the structure provider activates and focuses regardless of id. A stale path returns `null` and the
  shell reports it; nothing throws. An unregistered domain still produces the information notice.
- **Commands.** Document-scoped commands carry the editor gestures: `Enter` applies the focused field or form,
  `Escape` reverts it, `Ctrl+N` adds the editor's next object and is also the selection-card **Add** action,
  `Ctrl+D` duplicates the selected row, and `Delete` removes after confirmation. Global catalog entries are limited to
  opening editors from the Model menu and "Show usages"; gestures acting on a focused editor stay document-local
  so two editors cannot claim the same key. The shell's New Project gesture is `Ctrl+Shift+N`; a focused model
  editor keeps `Ctrl+N` for Add.
- **Dirty state** is owned by spec-23B; there is no second dirty tracker. A committed edit marks the document dirty
  through the coordinator; an uncommitted form does not.

### 8. State and threading, and the editor fraction

- The authoritative project value is the session's document; the editor holds no mutable model state.
- UI-facing work runs on the UI thread through `IUiDispatcher`. The P1/structure preview is a pure CPU computation
  over an immutable snapshot: debounced 250 ms, cancellable, off the UI thread, and discarded when a newer
  structure value supersedes it (monotonic token, no hashing). The debounce affects display only; Apply
  re-validates the candidate synchronously.
- The usage index is rebuilt lazily per `Project` reference; `Project` is immutable, so reference identity is a
  sound cache key.
- Subscriptions to `ProjectChanged`/`EditRejected` are removed on `OnClosingAsync`/`Dispose`; a leaked subscription
  is a test failure (the harness asserts handler count returns to baseline).
- `LayoutSettings.EditorFraction` is additive app-local state: the selection pane's share of editor width, default
  0.42, clamped 0.25–0.70, one value for every editor document. It is shell-owned layout state with one serialized
  writer; editors read it on open and write it back on splitter release, never calling `ISettingsService` directly.
  Reset Layout and Apply reach open editors through the shared state. No migration or defaults revision is needed.

### 9. Library change

One additive Core API, because the GUI must run the same typed `ProjectEditor` operations as the CLI inside the one
coordinator write path:

```csharp
// Mocassin.Core.Editing.ProjectDocument (additive overload)
public ProjectEditResult Apply(
    string description,
    Func<ProjectEditor, Project, ProjectEditResult> operation);
```

- The delegate receives the document's own `ProjectEditor`, making the precondition structural: the operation is a
  typed `ProjectEditor` operation over the current project, not a hand-built mutation.
- `ProjectDocument` bypasses its own validator for this overload, so the caller contract is "pass the provided
  editor's typed operation".
- Semantics: invoke `operation(editor, Project)`. If the result has an error diagnostic, return it and change
  nothing (undo, redo, save point, dirty state untouched). If it succeeded with `Change == null`, return it with no
  stack change. Otherwise verify `ReferenceEquals(result.Change.After, result.Project)` and
  `ReferenceEquals(result.Change.Before, Project)` (a malformed result is an `InvalidOperationException`, a
  programmer error), record one `ProjectChange(description, Project, result.Project)` with the caller's
  description, append it, trim to `MaxUndoDepth`, clear the redo stack, set `Project`, and return.
- `ProjectEditCoordinator` gains the matching internal overload; it performs the read-only check, raises
  `EditRejected` with the operation's diagnostics, and announces `ProjectChanged` on success. It remains the only
  write path. A bulk action composes several typed operations into one delegate.
- Rejected alternatives: running the typed operation and then the existing `Apply(_ => result.Project)` validates
  twice and loses precise rejection diagnostics; building mutations in view models duplicates Core operations;
  re-validating inside the overload adds the same double cost.
- `Mocassin.Core/PublicAPI.Unshipped.txt` gains the line and `verify.sh api` must pass. No new package, format,
  diagnostic code, or `Mocassin.Compilation` reference; `Mocassin.Symmetry` is a project reference, not a package.

### 10. Design decisions

| ID | Decision | Rationale |
| --- | --- | --- |
| D-1 | Layout is a table + detail composed with a splitter; matrix control inside detail | Chosen from the layout prototype evidence and recorded in the Avalonia ADR |
| D-2 | Site deletion is blocked by usage-index dependents; the only cascade is model-energy-reference-only (filters and cluster centres; template site energies are advisory and untouched) | No safe Core cascade exists for MMC ids, KMC paths, or exchanges; a full cascade would remove rules the user cannot see; templates are parameterization data that rebase handles explicitly |
| D-3 | The set detail carries its own particle drag source | Cross-document drag is fragile; keyboard equivalent stays in one document |
| D-4 | `ModelEditorViewModel` is `ObservableObject`; `ModelDetailViewModel` is `ObservableValidator` | Validation belongs to editable field values |
| D-5 | Dummy positions are their own document; P1 preview is a panel toggle, not a tab | Nested tabs were rejected; the shell already has document tabs |
| D-6 | No trigonometric functions in v1; exponent notation belongs to numbers; no implicit multiplication | The degree/radian convention would be a guess; lexing rules remove `e` ambiguity |
| D-7 | Editor gestures are document-local; the global catalog holds only open/navigation commands | Two editors must not claim the same global key |
| D-8 | One additive `ProjectDocument.Apply` overload receiving the document's editor; typed operations remain the edit API | Single validation, CLI-identical operations, one write path |
| D-9 | One global `editorFraction`, owned by shell layout state with one writer | Bounded settings surface; Reset Layout reaches open editors |
| D-10 | Site-table virtualization uses exactly 1,000 sites; the >1,000 case uses P1 positions | Reference sites are capped at 1,000; positions are not |
| D-11 | P1 preview shows positions and indices only, no generating-operation label | No API exposes the operation; re-deriving symmetry in a view model is forbidden |
| D-12 | The usage index resolves KMC paths through `TransitionPathResolver` and counts MMC ids, exchanges/dopings, and model energy references (filters/cluster centres); template site-energy entries are advisory | The structural validator leaves those rules to the symmetry validator; template entries are not model deletion dependents (ADR 0020) |
| D-13 | A bulk action is one composed delegate with all-or-nothing semantics and one undo entry | A partial batch would be a half-applied edit |
| D-14 | `ProjectChanged` is handled by kind: `Saved` never invalidates a form; other-domain edits refresh options only; the open object's edit shows a conflict; `Replaced` rebuilds | A save or foreign edit must not warn about an unchanged form |

Implementation-time resolutions folded into the design:

- Bulk composition constructs the one `ProjectChange` in the Core overload, not in a view model. App-side folds
  return the last successful typed result; a mid-batch rejection returns the document project with `Change == null`
  and accumulated diagnostics.
- `ModelUsageIndex` adds the `UnstableEnvironment` through its own `SiteId` before walking filters, so a filterless
  environment is still a dependent and the energy-reference-only action is offered.
- The site-overlap gate is synchronous: the detail validates the candidate `StructureModel` before Apply, while the
  debounced preview is display-only. An overlapping candidate has no preview, shows diagnostics inline, and keeps
  Apply disabled until the current candidate validates.

## Interfaces and contracts

- `ModelEditorViewModel`, `ModelDetailViewModel`, `ModelTableSurface`, `ReferencePickerViewModel<T>`, and
  `NumericExpression` are the reusable editing framework; later model editors build on them.
- `ModelColumn`, `ModelSortKind`, and the single tab-stop rule are the table contract; header and rows share one
  column list.
- `ModelUsageIndex` is a pre-check and affordance, not a validator; it resolves paths with the same symmetry service
  the compiler uses.
- All edits go through the coordinator and the typed `ProjectEditor` operations; one apply/undo/redo is one
  `Project` value.
- Diagnostics are filtered by `ModelPath.Domain`; editor-owned form checks mark exact controls, validator-owned
  diagnostics focus the owning section.
- `editorFraction` is app-local, additive, shell-owned, and clamped.
- `ProjectDocument.Apply(string, Func<ProjectEditor, Project, ProjectEditResult>)` is the only new public API and
  records exactly one change with the caller's description.

## Acceptance criteria

- The layout is used as recorded: the table selects, the splitter resizes the detail pane, and the detail pane
  edits. No new grid/control dependency is added. The structure form keeps its editable controls (with their inline
  lock/validation text) in the left card and all derived information and the summary in the right card at the
  documented 0.45/0.55 split; each column scrolls independently and neither clips at the 684 px and 510 px centre
  widths.
- A user can author the ceria particles, sets, structure, and sites from an empty project (`samples/blank`) without
  the CLI, and the authored values match the ceria sample; the oxygen migration is spec-24B's criterion.
- Drag-and-drop and keyboard-only flows both work for particle-set membership and produce the same order.
- Changing the space group previews new orbit sizes and overlaps before applying, and cancelling changes nothing.
- Overlapping sites are shown inline and cannot be applied; the rejection changes nothing.
- The P1 preview shows positions with canonical `P` index and orbit-member index, matches the engine's
  orbit/position data, and renders no generating-operation label.
- Every particle/structure diagnostic navigates to the offending field by keyboard and by click.
- Undo/redo works across every edit and the save point stays correct.
- `Tab` reaches the detail pane from the selection surface after `Home`/`End`; the surface is one tab stop.
- The site table stays aligned and virtualizes exactly 1,000 sites; a preview of more than 1,000 P1 positions is
  bounded and cancellable.
- Read-only sessions disable every edit path and show the banner.
- Documentation covers particles, structure, the editor framework, interaction/tab-order rules, inline errors
  versus diagnostic codes, and a ceria model tutorial.

## Test strategy

| Test | Assertion |
| --- | --- |
| `ModelEditorAcceptanceTests` | From `samples/blank`, author ceria particles, sets, structure, and sites through the real store, compare by name/value to ceria (ids may differ), and undo every edit back to blank; a second case edits one field on populated ceria |
| `ModelTableSurfaceTests` | Header/rows share columns; alignment at 1280 and 720 px with scroll gutter; 1,000 sites realize bounded containers and the last row is selectable |
| `ModelTableKeyboardTests` | Arrows/Home/End/Tab/Enter/Escape; `Home → Tab` and `End → Tab` focus the detail's first field; row containers are not tab stops |
| `ParticleEditorTests` | Add/rename/charge/symbol/duplicate/bulk delete; void pinned and read-only; `PAR001`, `PAR004`, `PAR008` inline; no bulk set-charge control; referenced delete refused and project unchanged |
| `ParticleSetEditorTests` | Ordered membership, default badge, void refused, empty set refused, duplicate gets a new id, drag and keyboard produce the same order, use by a site blocks deletion |
| `NumericExpressionTests` | Precedence, associativity, unary minus, constants, functions, `1/3`; lexing of `1e5`, `2e-3`, `1e`, `e`, `2e`, `2 pi`; malformed/over-long/deep input and `NaN`/`Inf` rejected; culture-invariant under `de-DE` and `en-US` |
| `SpaceGroupPreviewTests` | Candidate setting previews orbit sizes and overlap before apply; cancel changes nothing; apply is one undo entry; incompatible candidates show `STR003`/`STR007` |
| `CellParameterTests` | Locks match `CellGeometry` for every crystal system; invalid angles show the geometry diagnostic; reset commands are undoable; live vectors/volume match |
| `CellSiteEditorTests` | Expressions, stability/set rules, overlap inline, orbit size/multiplicity match preview, duplicate copies fields as one undo entry and flags overlap until moved; blocking deletion dependents include MMC transitions, KMC resolved paths, exchanges/dopings, and model energy references (filters/cluster centres); template site-energy entries are advisory/non-blocking and untouched by the cascade; default delete blocked; energy-reference action only when remaining blocking dependents are model energy references and is one undo entry; index agrees with Core where Core checks; stability change warns |
| `P1PreviewTests` | Whole-structure list equals `StructurePreview.PositionList` in canonical `P` order; per-orbit indices match the engine; no operation field or label is rendered; embedded viewer scene is deterministic and candidate site metadata drives styling/tags/hover; >1,000 positions virtualized and cancellable |
| `DummyPositionTests`, `StructureSummaryTests` | Dummies round-trip with the distinct glyph; summary counts, volume, orbit table, and reference-site density equal recomputed values; no `ModelStatistics` call |
| `EditorNavigationTests` | Five domains open/select/focus; stale id returns `null`; domain diagnostics navigate to their fields |
| `EditorUndoTests` | Undo/redo across every operation, save point intact, dirty marker follows coordinator; bulk delete is one entry; mid-batch failure changes nothing |
| `ProjectDocumentApplyOverloadTests` | One change with caller description, correct before/after, redo cleared; rejection and no-op leave state untouched; malformed result throws |
| `EditorReadOnlyTests`, `EditorListActionContractTests`, `EditorListActionLayoutTests` | Shared Add/Remove/Duplicate row under the list with disabled read-only/default-building-block actions, same ordered `ListActions` as the context menu, filter row above the list and nested rows under their lists; Add/Remove/Duplicate/Apply/Enter disabled, banner rendered, coordinator never called, no undo/dirty change, forced Apply returns `ReadOnly` |
| `EditorRefreshTests` | `Saved` does not rebuild; other-domain edits refresh options only; open-object edit shows conflict; removal disables Apply; `Replaced` rebuilds and discards forms |
| `EditorScreenshotTests` | Light/dark/high-contrast captures of particles, sets, structure, sites, embedded P1 viewer preview, and narrow window |
| `EditorAccessibilityTests` | Names on all interactive controls; table list role; severity text; splitter named, focusable, keyboard-resizable, and its ratio persisted |
| `EditorPerformanceTests` | Functional only: realized containers bounded (100 versus 1,000 sites); all 1,000 rows present; last row selectable; rapid edits coalesce into one preview and superseded results are discarded |

The 1,000-row limit is real: `MaxReferenceSites` is 1,000 and excess is rejected. Virtualization uses that legal
maximum; the >1,000 case uses P1 positions, and a test asserts 1,001 reference sites are rejected.

## Dependencies

- Depends on spec-23B for the shell, editing coordinator, validation surface, and test harness.
- Depends on the symmetry preview/validation services (spec-02) and the particle, structure, transition, energy,
  and lattice models (specs 03–06) read-only through the usage index.
- Adds an in-repo `Mocassin.Symmetry` project reference to `Mocassin.App.ViewModels`; no package.
- Uses [`../development/ui-interaction-contract.md`](../development/ui-interaction-contract.md),
  [`../development/ui-visual-contract.md`](../development/ui-visual-contract.md), and
  [`../adr/0003-avalonia-mvvm-stack.md`](../adr/0003-avalonia-mvvm-stack.md).
- Constrains spec-24B (transitions) and spec-25 (energy/lattice/simulation) through the framework, table, picker,
  expression, usage index, and navigation seams.
- Open question: a generating-operation label for P1 orbit members is deferred until a symmetry preview API exposes
  it.

## Risks

| Risk | Mitigation |
| --- | --- |
| Table/parser drift and locale bugs | One table/column policy with prototype assertions; fixed grammar, bounded input, no trig, property plus two-culture tests |
| Symmetry preview performance on large cells | Debounce, cancel, off-thread, cache by immutable structure, progress above 100 ms |
| Drag-and-drop or blocked deletes frustrate users | Every drag has a keyboard/button equivalent; dependents list, "Show usages", precise text, and the energy-reference-only action |
| Site edit silently invalidates a KMC path or MMC site reference | Usage index resolves paths and blocks; stability changes warn; the full pipeline reports residual diagnostics |
| Layout/CLI-edit divergence or lost editor fraction | The Avalonia ADR fixes the surface; editors call the same typed operations through the structural overload; one global fraction with one writer reaches open editors |
