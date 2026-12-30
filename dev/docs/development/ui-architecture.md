# UI Architecture

The Avalonia workspace is split into three projects so that view models remain framework-free and the
composition root is the only place that resolves services.

## Project split

```text
Mocassin.App  ──►  Mocassin.App.Views  ──►  Mocassin.App.ViewModels  ──►  Packages / Results / Contracts / Core
      │
      ├──► Avalonia, Microsoft.Extensions.*, Serilog
      └──► Mocassin.Rendering (not used by the spec-23A shell)
```

| Project | Owns | Must not own |
| --- | --- | --- |
| `Mocassin.App` | `Program`, `App`, `ViewLocator`, host composition, startup options, app paths, logging, crash boundary, settings store, recovery store, crash-recovery writer, autosave timer, and project file probe | View models, views, scientific logic |
| `Mocassin.App.ViewModels` | Shell/region/document view models, navigation, project sessions, edit/validation/recovery coordination, autosave scheduler, settings model and pure logic, dialogs/consoles/commands, theme contracts | Avalonia types, views, `System.IO`, `Environment`, `Application`, resource dictionaries |
| `Mocassin.App.Views` | Shell and region views, Problems/recovery views, dialog overlay, settings view, console/palette/cheat-sheet views, theme applier, pickers, dispatcher, key-binding translation | Library calls, scientific logic, persistence decisions |

## Composition root

`AppHost` builds a `HostApplicationBuilder`, registers services explicitly, builds the provider, and owns
disposal. Registration is enumerable in `AppServiceRegistration`:

- `AddMocassinApp` — lifetime, crash boundary, settings environment, project file probe, project store,
  validation pipeline, project session service, recovery store, autosave scheduler/timer, crash-recovery writer,
  appearance platform.
- `AddMocassinViewModels` — console + Problems channel, validation/autosave status items, notifications,
  progress, command catalog, workspace, document collection, navigation, explorer, settings dialog.
- `AddMocassinViews` — picker, clipboard, dialog service, Problems/recovery/crash views, theme applier.
- `AddMocassinShell` — shell view model and main window.

There is no assembly scanning, no service locator, and no reflection-based discovery. Only `Program`/`App`
resolve the provider; every view model receives explicit constructor arguments.

## The I/O boundary

View models may call public library APIs that perform I/O — `ProjectStore`, `ProjectTemplateFactory`,
`ProjectValidationPipeline` — because those are the contracts the CLI also uses. App-local state goes through
ViewModels contracts implemented in `Mocassin.App`:

| Concern | Contract | Implementation |
| --- | --- | --- |
| Settings file | `IAppSettingsStore`, `ISettingsService` | `AppSettingsStore` |
| Recovery files | `IRecoveryStore`, `ICrashRecoveryWriter` | `RecoveryStore`, `CrashRecoveryWriter` |
| Project file facts | `IProjectFileProbe` | `ProjectFileProbe` |
| App-data paths | `AppPaths` value | `AppPaths.Resolve` in `Mocassin.App` |
| Theme | `IThemeApplier` | `AvaloniaThemeApplier` |
| Picker, clipboard, dispatcher | `IStorageService`, `IClipboardService`, `IUiDispatcher` | Avalonia view-layer implementations |

A source-token architecture test scans `Mocassin.App.ViewModels/**/*.cs` and fails on file-system, environment,
Avalonia, or resource-dictionary tokens. The scan strips comments and literals, uses whole-identifier matching,
checks `using static`, and has a positive control. It is a tripwire, not a compiler guarantee; the direct
`.csproj` reference check and review remain the primary enforcement.

## Shell and documents

`ShellViewModel` owns the document collection, workspace, navigation, explorer, console, command catalog,
command palette, shortcut cheat sheet, status bar, progress state, and settings dialog state. The welcome document lists recent projects, including missing entries, and the shell records Save As paths.
The document key is `(Kind, ProjectScopeId)`:

- `welcome`
- `project.overview`
- `project.json`
- `model.particles`, `model.particleSets`, `model.structure`, `model.sites`, `model.dummyPositions` (24A)
- `model.stateChanges`, `model.stateChangeGroups`, `model.chains`, `model.kmcTransitions`,
  `model.mmcTransitions` (24B slices 1–6)

Later steps add further `model.*` and other document kinds without changing the key shape. The tab strip is one global
collection; the project switcher activates a project's last document. The welcome document closes when the first
real document opens. The application `ViewLocator` claims only classes named `*ViewModel` in the App view-model
assembly and maps them to the matching view; enums, settings records, and other model objects keep their ordinary
content rendering.

Project-scoped documents derive from `ProjectDocumentViewModel`. The base owns one subscription to the project
edit coordinator and raises `IsDirty` for every `ProjectChanged` kind, including `Saved` and `Replaced`, so every
open project tab clears or shows its `*` marker together. `ProjectJsonViewModel` still skips canonical JSON
regeneration on `Saved`, but the base still notifies the dirty marker. `ShellProjectOperations.ApplyResultAsync`
navigates to the Overview only for create/open/reload/recover outcomes; `Saved` and `Activated` leave the active
document and focus unchanged, so `Ctrl+S` has no navigation side effect.

The document tab strip is a single horizontal row in a hidden-scrollbar scroll viewer, with a compact left/right
arrow pair on the left that scrolls through overflow, updates its enabled state from offset/extent/viewport/
collection/size changes, and hides when there is no overflow. Active-tab changes and newly opened tabs bring the
selected tab into view. The strip also supports pointer-driven internal reordering. A left-button drag past a 4 px
threshold captures the pointer, shows a 2 px `Mocassin.FocusBrush` insertion marker, and drops through
`DocumentCollectionViewModel.MoveToInsertion`; insertion math includes the horizontal scroll offset, dragging near
an edge auto-scrolls, and release outside the visible strip (including over the arrow buttons), `Escape`, or
capture loss cancels. The dragged document remains active. No OS drag-out format is introduced, and keyboard tab
reordering is a recorded follow-up.

Explorer nodes expose a required icon key, a help text, and their children. All collapsible nodes start expanded
through an explorer-scoped style; a user collapse writes the container's local expanded value. `ModelEditorDescriptor`
supplies the shared description and icon key for each editor node and document tab, so the mapping stays one
source. Document and project icons use the vendored Phosphor subset and provenance table; the `Missing` resource is
an unresolved-key marker, not an icon key.

The inspector composes two independent sections: help for the selected explorer node (label, `HelpText`, and an
open hint when it has a navigation path) and the active document's `IInspectorContributor` summary. Selecting an
explorer node updates the inspector without opening a document; the existing neutral empty state remains when
both sections are absent.

`ProjectJsonView` uses the first-party `JsonCodeView` (`ScrollViewer` with both-axis `Auto` scrollbars and a
focusable no-wrap `SelectableTextBlock`) plus `JsonSyntaxTokenizer` for lexical presentation and `JsonTextSearch`
for ordinal-ignore-case matches. Search, next/previous/clear, match highlighting, `Copy JSON`, and `Save a copy…`
implement spec 23A; save-a-copy writes through the `IStorageService` text-file boundary and never writes or parses
the project file. Syntax and match colours use existing `Mocassin.*` roles with dynamic resources, so theme and
high-contrast switches update live.

## Interaction contract

Panel proportions, overlay focus, and the `Enter`/`Escape` mapping are normative in
[UI interaction contract](ui-interaction-contract.md). The shell stores panel fractions rather than pixels,
only one overlay layer is interactive at a time, and every overlay captures and restores focus. Editors added
in specs 24–28 must follow that page.

## Visual contract

The colour roles, typography, spacing, shape, state treatment, surface chrome, and accessibility floor are
normative in [UI visual contract](ui-visual-contract.md). Views consume the `Mocassin.*` tokens rather than
literal colours. `Themes/Palette.axaml` owns the light, dark, and default role dictionaries and the curated Fluent
12.1.6 keys; `Themes/HighContrast.axaml` and `Themes/Density.axaml` remain merged dictionaries added by
`AvaloniaThemeApplier`, so they override the palette. `App.axaml` keeps only theme-independent typography,
spacing, shape, and transition fallbacks. The contract also owns the two fixed console tabs and the welcome-page
button alignment rule. The interaction contract remains the home for layout behaviour, focus, and keys, including
the new default fractions, the `layout.defaultsRevision` migration, and **View → Reset Layout**.

## Model editors (24A)

The shared model-editor framework lives in `Mocassin.App.ViewModels/Editors/**` and `Mocassin.App.Views/Editors/**`.
It is one surface that every later model editor reuses; a domain supplies only its immutable models, its row
projection, and its detail editors.

- **Documents.** Particles, sets, sites, and dummy positions are master-detail documents
  (`ModelEditorDocumentViewModel`): the table selects and the detail pane edits. The structure document is a form
  (`StructureEditorDocumentViewModel`) with no table. The five document kinds are `model.particles`,
  `model.particleSets`, `model.structure`, `model.sites`, and `model.dummyPositions`. The structure form is split
  into a left card with the settable space-group and cell-parameter controls plus their inline lock/validation text
  and a right card with the derived space-group details, resolved cell crystal system, cell geometry, and summary at
  a 0.45/0.55 ratio; both cards have their own `ScrollViewer`, and the toolbar and read-only banner span both. The
  two halves bind the same form view models, so no logic or binding is duplicated.
- **Table and column policy.** `ModelTableSurface` is a composition of a header `Grid`, a virtualized `ListBox`,
  and the `scroll-gutter-right` class — not a `TemplatedControl`. One `ModelColumn` list feeds both the header and
  every row, so columns cannot drift; `ModelColumnWidth` maps to a grid length in the view. `ModelColumn` also
  carries an optional `AccessibleHeader` (defaulting to `Header`) so a shortened visible header keeps its full
  accessible name. Header text ellipsises in a star column while the sort indicator stays in an always-visible
  Auto column. Sorting is typed (`ModelSortKind.Text`/`Number`/`Id`) over `ModelTableCell.SortKey`, never over
  formatted text. Search and the severity filter run app-side over the projection and announce the match count.
- **Site P1 preview.** `CellSiteDetailViewModel` exposes a reusable `ViewerInstanceViewModel` and the view hosts
  `ViewerControl` in compact mode. The embedded scene is built from candidate `StructureSceneSource`
  (candidate project/structure/preview, candidate site descriptors, selected candidate site, highlighted orbit
  positions) and supports 3D/plane orientation presets. `StructureSceneSite` metadata drives styling/tags/hover
  without re-reading committed indices; embedded clicks select local candidate rows only. The old
  `CellSiteProjectionControl`, `SiteProjection`, and `SiteProjectionPointViewModel` are deleted; orbit and
  whole-structure rows remain the authoritative text equivalent.
- **List action row and list height.** The selection card renders one horizontal **Add / Remove / Duplicate** row
  directly under the virtualized row list from the ordered `ListActions` (Dopings append **Move up** / **Move
  down**; the Default building block renders the three shared buttons disabled; filters put the row above their
  header/list; cluster offsets, chain positions, and the KMC path put their rows directly under their lists).
  The list is content-height up to the available card height, so the action row follows short lists and long lists
  fill and scroll. `Show usages` remains toolbar-only.
- **Focus and keyboard.** The selection surface is exactly one tab stop: row containers are not tab stops and the
  list uses one-shot tab navigation, with deterministic `Tab` handling that moves focus from the list to the
  first enabled action button, through the remaining enabled actions in order, and then to the detail pane's
  first actionable field after `Home`/`End`; when no action is enabled focus falls through to the detail. `Enter`
  and double-click activate the detail; arrows keep the selection; `Ctrl+N` (Add), `Delete`, `Ctrl+D`,
  `Enter`, and `Escape` are document-scoped commands.
- **Detail and write path.** `ModelDetailViewModel` owns the editable fields (`ObservableValidator`) and assembles
  one typed `ProjectEditor` operation. It commits through `ProjectEditCoordinator.Apply(description,
  Func<ProjectEditor, Project, ProjectEditResult>)`; the coordinator remains the only write path and the Core
  `ProjectDocument` overload is the only place that records the canonical `ProjectChange`. A bulk action is one
  `BulkEditComposer` delegate over the same signature: all-or-nothing, one undo entry, and a mid-batch rejection
  returns the document value with the accumulated diagnostics. View models never construct a `ProjectChange`.
- **Usage index.** `ModelUsageIndex` is built lazily per immutable `Project` reference. It attributes particle
  sets and state changes to particles, sites to sets, MMC site ids, occupation exchanges/dopings, and energy
  references to sites, and resolves KMC reference paths through
  `Mocassin.Symmetry.Transitions.TransitionPathResolver` so a site dependency is visible before an edit. It is an
  affordance and a pre-check, not a validator. An unstable environment is a dependent through its own `SiteId`
  even when its filter list is empty (m-15). 24B adds the transition graph edges group→state change, chain→group,
  transition→chain, and transition→reverse transition, gives transition entries the real
  `kineticTransition`/`metropolisTransition` domains, and exposes `GetTransitiveDependents` for cascade
  confirmations.
- **Reference picker and expressions.** `ReferencePickerViewModel<T>` is the one reusable picker: the search box
  is retained where its option set warrants it (cell-site particle set, state-change donor/acceptor, space-group
  catalog), while small option sets (occupation-exchange site/source/target, doping primary/dependent,
  chain-position group, KMC/MMC chain) render the drop-down directly with no search box.
  `NumericExpression` is an in-house, bounded, culture-invariant recursive-descent parser: `+ - * / ^`,
  parentheses, unary minus, `pi`/`e`, and `sqrt`/`ln`/`exp`/`abs`; exponent notation is part of a number, the bare
  `e` is the constant, there is no implicit multiplication, and trigonometric functions are deliberately absent
  until a unit convention is decided.
- **Editor fraction.** `layout.editorFraction` is shell-owned layout state (`IEditorPaneLayout`, implemented by
  `ShellRegionsViewModel`). One serialized writer persists it; open editors observe it and write a splitter drag
  back through the shared state, so Reset Layout and Apply reach every open editor.
- **Services.** `AddMocassinModelEditors` registers `IStructurePreviewService`, `IStructureValidator`,
  `ITransitionPreviewService`, `TransitionPathValidator`, `TransitionRulePreviewService`, the app-internal
  `ITransitionRulePreviewSource`, `ISimulationPreviewSource`/`SimulationPreviewSource`,
  `ISimulationDependencyHasher`/`SimulationDependencyHasher`, and `ModelStatisticsService` as singletons, the
  editor factories, the descriptor-set navigation target providers plus the `model` `SIM039` provider, the
  explorer node providers, and the Model-menu command registrars. `AppHost` registers every
  `ModelEditorCommandRegistrar` it resolves, so the 24A, 24B, 25A, 25B, and 25C command sets do not replace each
  other. `SimulationEditorViewModelFactory` receives the `ProblemsChannelOpener` bridge and passes its open action
  to the simulation editor/detail, so the simulation detail and toolbar Open Problems actions activate and reveal
  the Problems console channel. Wiring the pre-existing optional `openProblems` callback into the other editor
  factories remains a follow-up; it does not affect their current behaviour.
  `Mocassin.App.ViewModels` gains a direct `Mocassin.Symmetry` project reference; the editor consumes spec-02
  services and never re-derives exact symmetry or a resolved path.

## Transition editors (24B slices 1–6)

24B keeps the same master-detail framework and adds the state-change, state-change-group, transition-chain,
KMC-transition, and MMC-transition documents. The descriptor lists are disjoint:

- `ModelEditorDomains.AllModel`: the five 24A descriptors, claimed by the `Model` explorer root and its navigation
  provider/registrar.
- `ModelEditorDomains.AllTransitions`: the implemented 24B descriptors (`stateChange`, `stateChangeGroup`,
  `chain`, `kineticTransition`, `metropolisTransition`), claimed by the `Transitions` explorer root and its own
  navigation provider/registrar.
- `ModelEditorDomains.AllEnergy`: the 25A environment descriptors, claimed by the `Energy` explorer root and the
  energy navigation provider/registrar.
- `ModelEditorDomains.AllParameterizations`: the 26A `parameterization` workspace descriptor
  (`parameterization.workspace`, **Parameterization templates**), claimed by the `Parameterizations` explorer root
  and its own navigation provider/registrar.
- `ModelEditorDomains.AllSimulations`: the 25C `simulation` descriptor, claimed by the `Simulations` explorer root
  and its own navigation provider/registrar. A separate `SimulationProjectNavigationTargetProvider` claims the
  project-level `model` domain only for `model/Guid.Empty/simulations` (`SIM039`).
- `ModelEditorDomains.All`: the concatenation, used only by `Find(domain)` lookups; no provider claims it, so
  `NavigationService.ValidateProviders` never sees a duplicate domain.

- **State changes.** The table shows name, donor, acceptor, the direct group count, and a severity badge. Donor and
  acceptor are particle reference pickers that include the implicit void; the detail shows derived badges ("void
  acceptor", "void donor (explicit reverse pair)", "charged vacancy"; the derived-facts display shows a single
  `none` entry when nothing derives while the raw badge list stays empty), the informational self-change notice,
  and inline `TRN003`/`TRN004`/`TRN017`. The self-change row never claims `TRN002`; that code belongs to the
  chain/position validator. Delete is blocked by direct group dependents; the explicit cascade lists the group,
  chain, transition, and reverse-link removals and is one typed `ProjectEditor` operation and one undo entry.
- **State-change groups.** The table shows name, member count, and direct chain count. The detail keeps the ordered
  membership semantic (add/remove/move), pre-checks `TRN005`/`TRN006`/`TRN017`/`TRN025`, and blocks deletion by
  direct chain dependents. The shared action row **Add** creates a group through one
  `ProjectEditor.MakeStateChangeGroup` operation and one undo entry; the group cascade is likewise one operation.
- **Transition chains.** The table shows the pattern, position and linker shape, the derived automatic-inverse
  value, and the domain severity. The detail is the visual builder: a pattern picker with an inline confirmation,
  ordered position cards with a group reference picker and a derived `start`/`end`/`spectator`/`unstable`/
  `custom position` role, and dynamic/static linkers that are read-only for built-ins and editable for `Custom`.
  The automatic inverse is derived, never a toggle; a loaded mismatch offers the explicit "Set derived value"
  repair. The read-only matrix panel calls `ITransitionPreviewService` for one bound KMC/MMC transition (a picker
  when several bind), labels both axes by `TransitionPreview.ParticleOrder` with void last, and shows the
  group-role skeleton and an explanation when no transition is bound. Changing a pattern never pads or drops cards;
  Apply stays disabled until the card and linker counts match. Each mutation is one typed `ProjectEditor`
  operation and one undo entry.
- **Shared matrix control.** `MatrixViewModel`/`MatrixControl` live in `Editors/Matrix` and render a title,
  both axis labels, highlighted cells, tooltips, and an explanatory note. The read-only preview exposes the
  `Table` automation role through a custom peer and is not a focus stop. The 25A3 site-energy editor installs an
  `IMatrixEditHandler`; its editable branch adds the roving active cell, one tab stop, the single cell editor,
  keyboard/clipboard, and accessible cell names. The preview branch adds no selection, sorting, or editing.
  `MatrixControl` and the remaining code-behind controls resolve palette roles through `ThemeResource` with the
  control's `ActualThemeVariant` and refresh on both `ActualThemeVariantChanged` and `ResourcesChanged`.
  Viewer controls present backend-neutral frames through `AvaloniaRenderHost` and draw the shared overlay model;
  they resolve their status/fallback colors through the same theme roles.
- **KMC transitions.** The table shows name, chain, path length, advisory expanded count, stability summary,
  and reverse-link count. The detail restricts the chain to kinetic-compatible patterns (a direct drop-down with
  no search box), offers an optional same-kind reverse link (`TRN018`/`TRN027`), and edits the ordered reference
  path: each point row is `index | 4* expression fields | * stability/site info` so the three expression fields
  take ~80 % of the row body and the stability glyph/word and resolved site sit directly to their right on the
  same row. The action row (**Add, Insert, Remove, Derive, Refresh**) sits directly under the path list; there
  is no Use-site, auto-fill, or source-site list. The path preview uses an embedded `ViewerControl` fed by
  `TransitionSceneSource` with the editor's already-computed preview and local row selection sync; 3D orientation
  presets replace the old 2D projection and the path rows/summary remain the text alternative. Expanded count and
  expected rules come from `ITransitionPreviewService` at
  `(1,1,1)`; resolved positions come from `TransitionPathResolver`/the shared preview, never a re-derived
  symmetry calculation. `TransitionPathValidator.Validate(candidate.Model)` runs synchronously before commit, so
  an invalid candidate changes nothing; Core validation still runs through `ProjectEditor`.
- **Shared corrections.** `ModelEditorViewModel` exposes `IsUsageBannerVisible`, so a standalone "Show usages"
  request shows the dependents banner without a prior blocked delete. `EditorKeyGestures.ApplyOnEnter` ignores an
  open `ComboBox` (`IsDropDownOpen`) so `Enter` commits the highlighted item instead of the form.
- **MMC transitions.** The table shows name, chain, site A, site B, and reverse-link count. The detail restricts
  the chain to `Metropolis2` or a two-position `Custom` (`TRN015`) via a direct drop-down with no search box and
  the sites to existing stable reference sites (`TRN016`). A same-site exchange is legal by design and is accepted
  with no notice, warning, or error. The optional same-kind reverse picker mirrors the KMC `TRN018`/`TRN027`
  handling and preserves loaded invalid/self values. The exchange matrix is the shared `TransitionPreview` output
  rendered by `MatrixControl`, with `ParticleOrder` on both axes; an unavailable preview shows the explanation
  rather than zeros. The synchronous path gate and the Core `TRN012` group-stability rule block a candidate with
  an error.
- **Summary and compiler preview.** KMC and MMC details host the shared transition summary: chain and position
  count, `TransitionPreview.ExpandedPaths.Length`, `ExpectedRuleCount` labelled before conservation filtering, the
  derived automatic inverse, the reverse-link state, and the transition-filtered validation state. The real
  compiler preview is an explicit, cancellable run through the additive `Mocassin.Packages.Transitions`
  `TransitionRulePreviewService`; the app's per-document `TransitionCompilePreviewController` caches one preview per
  immutable `Project` reference, filters collections/rules by the selected `TransitionRef`, and marks the cache
  stale on edit/undo/redo/replace but not on save. The panel shows decoded S0/S1/S2 abstract rule nodes (void as
  ∅), notes that movement and charge-transport geometry are direction-owned (processed with the rule's endpoint
  charges), inverse provenance, project-wide rejection counters, `CMP009` only when emitted, and the
  no-simulation/no-collection explanations. The run is off the UI thread and a failure leaves the project unchanged.
- **Complete.** 24B's transition editors, summary, compiler preview, acceptance tutorial, and release checks are
  implemented. Later model-editor work belongs to spec 25.

## Energy editors (25A1/25A2)

The energy editor is a descriptor set over the same document/factory seam. `ModelEditorDescriptor` now carries a
`Shape`; `ModelEditorDocumentViewModelFactory` creates a form document for `Form` descriptors and the shared
master-detail document otherwise. The structure document and the stable-environment document are forms.

- **Stable environment** (`model.energyStable`) is a form: cutoff, staged filter list/detail, radial shell,
  live stable totals, and the advisory cost-panel foundation. The filter list is a nested editor surface, not a
  second document table; `NestedEditorScope` makes the shared document gesture handler yield `Escape`/`Delete`/
  `Ctrl+N`/`Ctrl+D` to it. A same-site (A–A) filter is valid; a large cutoff is not flagged merely for exceeding
  half the cell because `ENM002` is retired and the sampling-count guard reports the actual position count.
- **Unstable environments** (`model.energyUnstable`) is a master-detail over `UnstableSiteRowModel` (site +
  effective authored environment), so a foreign environment edit changes the row value and marks the open detail
  conflicted. The detail stages cutoff/filters, customizes/inherits (with confirmation), copies from another site
  as a staged form, shows the fixed-centre radial shell, and reports the sampled pair count for the effective
  custom or inherited environment.
- **Clusters** (`model.energyClusters`) is a master-detail over `Cluster`: name, centre, ordered 2–8 offsets,
  direct fractional entry with an inferred resolved site, resolved geometry, raw duplicate/centre-equivalent/
  filtered status, an embedded viewer preview (`ClusterSceneSource`) with local offset-row selection sync,
  raw/unique permutation counts, and informational
  parameterization-template usage. The add form is uncommitted until Apply; the Core cluster rules and the
  Symmetry geometry validator gate the commit.
- **Site energies** are hosted in the 26A **Parameterization templates** workspace detail as the
  `SiteEnergiesSectionViewModel` over the workspace-selected template; there is no standalone
  `parameterization.siteEnergies` document, descriptor, form wrapper, view, or factory. The former form's matrix,
  paging, filters, invalid card, TSV/CSV exchange, and read-only behavior stay in `SiteEnergyMatrixViewModel`,
  `SiteEnergyTable`, and `SiteEnergyCsv`; the site table adds an **Explicit** count column and the matrix cell
  explicit marker/accessibility suffix. The workspace template list and Add action are the only template
  picker/create host. `MatrixCellViewModel.IsExplicit` carries the explicit fact; `MatrixControl` renders the `•`
  marker and appends `, template-edited` to the accessible name (including selected-state suffixes). A cell commit
  calls the workspace cached-bound/exact size preflight and updates one `UpdateParameterizationTemplate`; row/column
  zero and CSV replace only the selected template's `SiteEnergies` in one undo entry. While the invalid card is
  non-empty every matrix edit and export is gated and the single remove-all action rewrites the valid subset when
  Core permits (build-referenced templates are blocked and name their build templates, which can be edited or
  unlinked in the 26C Build workspace). CSV is the positional
  `siteId,siteName,<particle names>` full snapshot; invalid entries map to `PRM004`/`PRM008`/`PRM014` and retired
  duplicate-set/void-set rows are omitted. Navigation handles
  `parameterization/{templateId}/siteEnergies/{siteId}/{particleId}/energyEv`; Problems uses the property-aware
  `FocusProperty` intent, selects the template/site/particle, and focuses the matrix cell in the workspace.
  Template site-energy usage is attributed to the referenced `CellSite` as advisory/non-blocking
  `ParameterizationTemplate` usage with the optional `siteEnergies` section property; group usage carries
  `groupSets`. Both usage call sites use the centralized `ModelUsageEntry.ToPath()`.
- **Parameterization workspace (26A).** The single `parameterization` document is a master-detail workspace over
  templates with explicit **Compile model**, signature classification, lifecycle, hosted sections, completeness/
  quality, rebase dialog, and JSON `.mocprj` fragment exchange. The workspace service compiles a model-only snapshot,
  projects catalog/slot read models and quality reports, and keeps the compiled handle opaque to view models. A
  detail is `ParameterizationTemplateDetailViewModel`; section view models resolve through `ViewLocator` to
  `ParameterizationTemplateDetailView` plus pair/group/frequency/completeness/site-energy section views. The rebase
  dialog uses `DialogHost` focus capture/restore, initial Cancel focus, Escape cancel, and the snapshot guard before
  one undo commit. Document-size preflight shares one configured `ProjectStoreOptions` cap with `ProjectStore` and
  the fragment exchange; save/autosave enforce the same cap. `ModelEditorViewModel` gained additive virtualization
  hooks (`CanDuplicateSelection`, `BeforeProjectChanged`, blocked-delete formatter hook, multi-select duplicate
  hook) used by the workspace without a second editor framework.
- **Form navigation.** `ModelEditorViewModel.TryNavigate` is virtual; the document delegates to it. The form
  resolves `stableEnvironment` properties, `interactionFilter` rows, and site-energy row/cell paths without a table
  row. The energy navigation provider maps `interactionFilter` to the stable or unstable document by the filter's
  centre site and maps `cluster` to the cluster document; the parameterization provider owns the workspace
  navigation (`parameterization/{templateId}/...` sections, pair/group/rule cells, and usage section properties).
- **Geometry preview.** `IEnergyGeometryPreviewService`/`EnergyGeometryPreviewService` returns the unfiltered
  shell and cluster geometry from the shared `EnergyGeometryContext`, marks filter membership, and classifies
  duplicate/centre-equivalent/filtered/unresolved offsets through one shared classifier. The embedded radial-shell
  and cluster viewer previews use `EnergyShellSceneSource`/`ClusterSceneSource`; they are read-only, sync local
  filter/offset rows on click, and the numeric tables remain authoritative. The old ring/mini-preview controls and
  their 2D state types are deleted.
- **Cost preview.** `EnergyCompilePreviewService` in Packages validates and compiles the whole project, returning a
  Packages-owned DTO with no Compilation type. The app's per-document panel owns its request CTS; the singleton
  `EnergyPreviewController` is a four-entry completed-hash LRU only. `ModelSignature` is the successful
  `CompilationReport.ModelSignature`; a validation/compiler failure returns no signature and diagnostics. The
  cluster document hosts the shared advisory/compiled panel; the 25A1 stable/unstable forms keep the advisory
  foundation.
- **Complete.** 25A1, 25A2, and 25A3 are implemented. Spec-26 slice 26A now adds the parameterization workspace;
  25C is implemented. 26B adds job templates and 26C adds the Build workspace. Spec 27 is implemented as a
  reusable full viewer (`model.viewer`) plus embedded previews in Sites, KMC, cluster, stable/unstable energy, and
  Doping; later specifications remain separate.

## Lattice editors (25B1/25B2)

25B1 adds a third disjoint descriptor set, `ModelEditorDomains.AllLattice`, and the `Lattice` explorer root. 25B2
adds the doping descriptor to the same set, so the existing provider/registrar/explorer claim it without a new
registration. The documents are master-detail; no `Form` shape or spec-24A/25 exception is used.

- **Default building block** (`model.lattice`) is a read-only master-detail over every reference site. The
  table uses the shared `ModelTableSurface`; the read-only `BuildingBlockDetailViewModel` shows the derived
  default, the source rule, the owning set/charge, the explanation, and `Open particle set`/`Open site` links.
  Rows are projected from one hoisted `Project.DefaultBuildingBlock` call; a missing entry is a `Warning` /
  `No default` row, not a re-derived rule. `CanAdd` is overridden false (the small internal
  `ModelEditorViewModel` seam), `IsReadOnlyObject` is true, the shared Add/Remove/Duplicate action row renders
  visible with all three buttons disabled, and the detail's `CanApply` is false.
  `IsValueChanged` returns false and `RefreshOptionsCore` reloads the derived facts, so a set/site edit updates
  the open detail without a conflict banner.
- **Occupation exchanges** (`model.occupationExchanges`) is an editable master-detail with the shared
  Add/Remove/Duplicate action row. Columns are name, site,
  source, target, `Δq (e)`, usage, and status. The detail keeps raw `siteId`/`sourceParticleId`/
  `targetParticleId` values separately from the filtered direct drop-downs (no search boxes); `SetOptions` may blank a loaded invalid
  value's display but never the raw id, and a loading guard suppresses the refresh notification. Site changes
  reset source/target locally; Apply is one update; duplicate is one app-side add with a new id and unique name.
  Inline `LAT001`–`LAT005`/`LAT011`, source-not-default and charged-vacancy advisories, and the direct/in-direct
  usage summary are implemented. A referenced delete is blocked before Core and names the doping; 25B1 exposes
  no dependent cascade.
- **Dopings (25B2)** (`model.dopings`) is an editable master-detail. The table is an unsortable priority-ordered
  list (priority, name, primary/dependent exchange, compensation, job-template usage, status) with the shared
  Add/Remove/Duplicate action row plus visible Move up/Move down reorder buttons; the detail edits name, priority,
  primary/dependent exchange through direct drop-downs without search boxes, and the compensation toggle with
  inline `LAT006`–`LAT011`; the derived primary/dependent deltas and required ratio are display only. Add selects
  the next unused priority and defaults compensation on with the first compatible opposing exchange when one
  exists (falling back to a valid uncompensated doping), duplicate picks a new id/name/priority, up/down calls
  `ReorderDopings` (renumber `0..n-1`), and delete is blocked by a job template and names it. A resizable
  auxiliary region below the master-detail editor hosts the read-only sequence and the preview panel: the two
  star rows default to 50/50, a 5 px horizontal splitter with `ResizeDirection=Rows` and
  `ResizeBehavior=PreviousAndNext` separates them with a realized 5 px track gap (root row spacing zero and a 4 px
  top-stack margin), the row definitions enforce 180 px editor and 140 px auxiliary minima, and the auxiliary content
  scrolls behind the standard `scroll-gutter-right` gutter. This below-editor placement is selected by the
  doping editor's `ModelEditorAuxiliaryPlacement.Bottom`; every other editor keeps its auxiliary card in the top
  auto-sized stack. The preview is two equal responsive columns (controls left, outputs right): template-driven
  A/B/C and fraction defaults, explicit **Compile to preview** over the shared validation/compiler, debounced
  previews over `ILatticePreviewService`, requested/applied/dependent counts, remaining populations,
  charge/neutrality, service warnings, failed-preview diagnostics with no partial result, model-hash staleness,
  and the simulation-scoped `JobCountPreview`. The panel never computes a count or charge.
- **Preview seam.** `IProjectModelHasher` in `App.ViewModels` is implemented in `Mocassin.App` by
  `ProjectModelHasher` (`ProjectHasher.Compute`); `TheViewModelSourcesDoNotHashProjects` keeps the hashing token
  out of the view-model assembly. `LatticePreviewHost` in Packages composes the existing validation service and
  compiler and delegates both preview calls to `ILatticePreviewService`; the service still never compiles.
- **Usage.** `ModelUsageIndex` makes the direct exchange → doping edge navigable (still blocking) and keeps the
  indirect job-template entry blocking and non-navigable, walking
  `JobTemplates → Collections → Configs → Dopings → DopingId`. The exchange inspector counts the indirect
  templates without making them a blocking exchange dependency; the doping inspector shows the ratio and template
  count. A doping referenced by a job template is undeletable from the GUI until spec 26 adds template repair.
- **Navigation and tests.** The `AllLattice` navigation provider/registrar, explorer root, and document kinds are
  registered beside the 24A/24B/25A sets. The evidence is in `DefaultBuildingBlockTests`,
  `OccupationExchange*Tests`, `Doping*Tests`, `DopingLayoutTests`, `LatticePreviewHostTests`,
  `LatticeDiagnosticEvidenceTests`, `LatticeEditorRefreshTests`, `LatticeEditorGuardTests`,
  `LatticeUsageIndexTests`, `LatticeNavigationTests`, `LatticeAccessibilityTests`, and
  `LatticeEditorAcceptanceTests`.
- **Status.** 25B1 and 25B2 are implemented; 25B is complete.

## Simulation editor (25C)

25C adds the last disjoint descriptor set, `ModelEditorDomains.AllSimulations`, the `Simulations` explorer root,
`model.open.simulation`, and the `model.simulations` master-detail document. The table shows name, kind,
temperature, target MCSP, transitions, jobs, usage, and status. Add opens an uncommitted KMC/MMC form; kind is
chosen before Apply and is read-only afterwards. The detail is one scrollable card with common, KMC/MMC, transition
assignment, and preview sections, each exposing a named focusable section target (`generalSection`,
`commonSection`, `kmcSection`, `mmcSection`, `transitionSection`, `previewSection`, not tab stops). The simulation
`TryNavigate` override maps `transitionIds` to `transitionSection` and unknown properties to `generalSection`,
keeping the selection intact. `SIM039` is routed by `SimulationProjectNavigationTargetProvider` (domain `model`) to
the Simulations document, the first KMC simulation with transitions, and `transitionSection`.

- **Settings and writes.** The form is local until Apply and commits one `AddSimulation` or `UpdateSimulation`
  through the coordinator. Numeric fields use `NumericExpression` with unit labels; defaults restore only common
  and kind-specific settings; canonicalization maps empty optional fields, min-success 0, Automatic or Fixed 0
  normalization to `null`. Kind changes after creation are blocked locally and by Core; delete is blocked by the
  simulation ← job-template usage edge and names the template.
- **Dependencies and preview.** `ISimulationDependencyHasher` in `App.ViewModels` is implemented by
  `SimulationDependencyHasher` in `Mocassin.App`; it composes structure, particles, energy, and ordered transition
  closure hashes, and the view-model assembly still never names the Core hashing token. A foreign dependency edit
  shows the detail banner and marks the preview stale. `ISimulationPreviewSource` composes `ILatticePreviewSource`/
  `LatticePreviewHost` for compile and job counts and `ModelStatisticsService` for statistics; the preview panel
  projects service DTOs only (no UI count formula), keeps `IProjectModelHasher` staleness, cancellation, the
  advisory MCSP-load runtime hint, and the shared energy-table memory estimate. The editor keeps the open detail and
  preview by simulation id across filtered Apply/undo/redo changes and releases them when the open simulation is
  deleted or the editor closes. The create-job-template shortcut calls the additive `ProjectEditor.AddJobTemplate`
  with a minimal single-collection/config template and requests navigation to the job-template editor through the
  detail/document `NavigationRequested` seam; the earlier post-save limitation is removed by 26B.
- **Usage and tests.** `ModelUsageIndex` adds transition ← simulation (blocking, navigable) and simulation ← job
  template (blocking, non-navigable). Evidence is in `Simulation*Tests`, `ProjectEditorJobTemplateTests`, and
  `AppBoundaryTests.TheViewModelSourcesDoNotHashProjects`. The `simulations` icon is a vendored Phosphor
  `play-circle` glyph. 25C is complete; spec 25 is complete.

## Job-template editor (26B)

26B adds the last disjoint descriptor set, `ModelEditorDomains.AllJobTemplates`, the `Job templates` explorer root,
`model.open.jobTemplate`, and the `model.jobTemplates` document (`JobTemplateEditorDocumentViewModel` /
`JobTemplateEditorDocumentView`). The left card is a virtualized flat tree-list (`ListBox` with indentation and
expand/collapse) over templates → collections → configurations; rows carry kind, parent path, depth, and
expanded/collapsed text in their accessible names, and the shared contextual action row is
Add/Remove/Duplicate/Move up/Move down with a toolbar New template. `JobTemplateEditBuilder` builds pure
structural candidates; `JobTemplateRecoverySession` stages atomic repairs/removals (including new collections and
collection/config duplicate/move) when structural job-template errors exist, committing through
`ProjectEditor.RecoverJobTemplates`/`RemoveJobTemplates`. Recovery mode disables compile/preview; a staged overlay
is discarded with a message when a foreign edit, undo/redo, or `Replaced` document arrives. Duplicate template IDs
or null template array entries make recovery view-only (`HasRecoveryIdentityBlocker`) with the blocker named and
no staging/Apply, because identifiers are never rewritten. Node details
(`JobTemplateTemplateDetailViewModel`, `JobTemplateCollectionDetailViewModel`, `JobTemplateConfigDetailViewModel`,
`JobTemplateNewTemplateViewModel`, `JobTemplateNewCollectionViewModel`) are staged forms with Apply/Revert;
`JobTemplateSettingsFormViewModel` handles base/override fields, inherited hints, explicit-zero/`Flags.None`
canonicalization, read-only extensions with clear repair, and kind-mismatch repair. The helper service
`JobTemplateWorkspaceService` compiles a model-only snapshot (templates/parameterizations/build templates
withheld), describes counts, resolves settings hints, creates the owner-attributed expansion preview, the staged
config preview, and the advisory `long` package-size estimate; its structural gate excludes project-domain
template-cap `JOB020` and `jobTemplate/Guid.Empty` entries (shared Problems keep them) and retains foreign-path
expansion diagnostics (`PROJ020` master seed, simulation `JOB015`) unchanged. `JobTemplateCompiledChecks` is the
internal shared owner-tagged helper used by the stage (flat CLI paths) and workspace (remapped
`jobConfig/{id}/...` paths). `LatticePreviewCompilation.PositionCount` and the source
`ResolvePositionCount`/`TryCreateStatistics` calls feed the config form's total positions and shared
energy-table memory estimate without UI formulas.
`IJobTemplatePreviewSource`/`JobTemplatePreviewSource` is the app seam (including compiled position count and
shared `ModelStatisticsService` energy-table memory). `JobTemplateExpansionPreviewViewModel` projects the shared
`BuildPreview` (`FirstJobId`/`LastJobId`/`SeedFingerprint` init properties), diagnostics, model-only snapshot note,
and the **Build this template** button behind `IBuildTemplateShortcut` (26B shipped the visible-disabled default;
26C registers the real `BuildTemplateShortcut`). `JobTemplateNavigationTargetProvider` owns `jobTemplate`,
`jobCollection`, `jobConfig`; `JobTemplateProjectRouteHandler` (composed into `ProjectNavigationTargetProvider`
through `IProjectNavigationRouteHandler`) routes `project/{projectId}/jobTemplates` (`JOB020`) to the editor.
`jobTemplate/Guid.Empty` activates the document with no selection; dotted `baseSettings.<field>` /
`overrides.<field>` properties focus the field name, and the document view subscribes to the editor/detail
`FocusRequested` events to deliver real focus to mapped named/tagged controls or the first actionable detail field.
MMC collections show the optimizer explanation and disable optimizer Add; optimizer/doping lists are
`NestedEditorScope` roots. The document tunnel handler scopes all tree key gestures (`Enter` detail
focus, `Left`/`Right`, `Home`/`End`, `Delete`, `Ctrl+N`, and `Ctrl+D`) to the tree/row context only; focused
TextBoxes retain native caret editing (`Left`/`Right`/`Home`/`End`/`Delete`) and multiline plain Enter inserts a
newline, focused buttons/check boxes/combo boxes/lists/preview diagnostics retain their own activation, nested
doping/optimizer lists are guarded by `NestedEditorScope`, and `Ctrl+Enter`/`Escape` remain the form apply/cancel
gestures. `JobTemplateExpansionPreviewViewModel` uses
`PreviewScheduler` for ~250 ms debounced committed-template previews with key/version/cancellation safety and
immediate explicit compile previews; `SetStale` clears diagnostics/failure flags; `RecoverJobTemplates` preserves
untouched null entries; the available `IBuildTemplateShortcut` receives the selected template id; config preview
is blocked in recovery mode; and settings/extensions clear repairs plus the remaining summary/toolbar/diagnostic/
collection-row UI bindings are covered by the job-template tests and visual baselines.
`ModelUsageIndex` makes simulation/doping/optimizer job-template usage navigable with plural
`collections/.../configs/...` properties and adds the blocking non-navigable `BuildTemplate → JobTemplate` edge.
The 25C create-job-template shortcut raises the shared `RequestNavigation`/`NavigationRequested` event to open
`jobTemplate/{templateId}`; no navigation service is injected into editor factories. Evidence lives in
`ProjectEditorJobTemplateTests`, `JobTemplateWorkspaceServiceTests`, `JobTemplateWorkspaceAcceptanceTests`,
`JobTemplatePreviewParityTests`, `JobTemplate*Tests`, and `SimulationCreateJobTemplateTests`; visual baselines
cover light/dark/high-contrast/narrow.

## Build workspace (26C)

26C adds the last disjoint descriptor set, `ModelEditorDomains.AllBuildTemplates`, the `Build` explorer root/child,
`model.open.buildTemplate`, and one project-scoped `build.workspace` document
(`BuildWorkspaceDocumentViewModel` / `BuildWorkspaceDocumentView`). The document view directly composes
`BuildTemplateDetailView`, `BuildPanelView`, `BuildDeployHistoryView`, `BuildJobTableView`, and
`BuildRecoveryBannerView` with explicit workspace-relative DataContext bindings; only the document pair is resolved
by `ViewLocator`. The left card is a virtualized model table with Name, Default, Job template, Parameterization,
Output name, Signature, and Status columns and the shared Add/Remove/Duplicate action row (Remove uses the pending-
removal card). The right card is one scrollable card with a named wrap `ListBox` section selector
(`Build sections`: Build template, Build, Deploy and history) supporting arrow/Home/End/Enter selection and focus.
The Build-template section is a staged form with reference pickers, raw missing references and inline
`PROJ010`/`PROJ011`/`PROJ020` diagnostics, resolved output path, Default status/Set as default, and signature card
with Compile model/Cancel; recovery mode stages edits/removals in `BuildRecoverySession` through
`RecoverBuildTemplates` final-candidate validation (identity blockers view-only; Add/Duplicate disabled).

The Build section hosts `BuildPreflightViewModel`, build options, `BuildRunViewModel`, `BuildLogEntryViewModel`
rows, `BuildResultViewModel`, and `BuildJobTableViewModel`. The preflight uses the shared preview pipeline and 26B
`JobTemplateWorkspaceService.EstimatePackageBytes` with the exact advisory label; debounce/cancel/version guard
and stale-on-edit are owned by the preflight card. The build coordinator owns one active in-memory run per
document, consumes the ordered `BuildEvent` stream, maps it to the monotonic six-stage deferred-completion display,
composes post-publication verification, captures the project snapshot and model hash, and handles cancel,
bounded 5,000-entry timestamped logs, and completion notifications. Verify stays Pending on failed/pre-publication-
cancelled builds, Skipped after publication when verification never starts, and Cancelled only when a started
verification is interrupted; history verification stays `skipped`. Result actions (Open folder, Inspect, Verify,
Copy summary, Export log) and the read-only paged job table (200-row pages via `IMslPackageJobReader`) run
off-thread and cancellable; the table never materializes all jobs and points results to `.msr`.

The Deploy/history section hosts `BuildDeployViewModel` and `BuildHistoryViewModel` over
`Mocassin.Packages.Build.Deploy` (`PackageDeploymentService`, `HpcScriptGenerator`, request/result records).
Local deploy enforces bare destination file names, containment, source collision, symlink/reparse rejection,
staged copy with SHA-256/size verification, atomic rename, and overwrite over package plus helpers; optional
SLURM/PBS scripts and sorted job lists quote shell literals and connect `jobs/` to `--io-root` when prepared.
ADR 0019 applies: no per-job folders or shard copying; remote SSH/SFTP deploy remains deferred. History is the
app-local `mocassin.settings` `build` block (`BuildSettingsService` over `ISettingsService.MutateAsync`); default
marker/history changes never edit the project or enter undo, and history is project-keyed, newest-first, capped at
20 per project, non-portable, and honest about missing package paths. `DocumentKinds.BuildWorkspace` joins the
descriptor set; `BuildTemplateShortcut` replaces the 26B disabled default, and
`BuildCommandRegistrar` registers `build.run`/`F5`, `build.cancel`/`Shift+F5`, and `build.pickTemplate`/
`Ctrl+Shift+B` while `project.reload` moves to `Ctrl+R`. Problems adds the `build` source backed by
`BuildDiagnosticsService` (one latest set per project, later preflight/build replaces it, project switch changes
display only, closing/replacing clears only that project). Build-template usage from job templates and
parameterization templates is navigable and still blocking; owning editors point to the Build workspace for
unlinking. `ModelEditorDocumentViewModel` model-path navigation follows the activation contract: project-id and
`Guid.Empty` activation opens/selects appropriately, unknown template IDs return false for select/focus, and
`buildTemplate/{id}/name|jobTemplateId|parameterizationId|outputName|build|preflight|outputPath|tasks|deploy|history`
focuses the mapped field/section. Evidence lives in `Build*Tests` (template, preflight, run, parity, history,
deploy, problems/notification/shortcut, accessibility/layout, acceptance, screenshot) and the Core/Packages/Results/
CLI build tests; visual baselines cover workspace light/dark/high-contrast/narrow, result/job table, and recovery.

## Navigation and commands

`INavigationService` opens documents and navigates `ModelPath` targets through registered
`INavigationTargetProvider` instances. History is a bounded 100-entry back/forward stack. An unknown domain
writes an Application-console notice and never throws; this is what lets a spec-07 diagnostic with a model path
remain harmless until the corresponding provider is registered. The two model-editor providers resolve their own
descriptor sets to the registered `IModelEditorFactory` and apply `Activate`/`SelectObject`/`FocusProperty`; a stale
object id returns `null` and the shell reports it. Transition usage entries use the real
`kineticTransition`/`metropolisTransition` domains, so a "Show usages" action from a particle or site resolves.

Commands are explicit `ShellCommand` entries with a stable id, category, optional menu, framework-neutral
gesture, `PaletteLabel`, `Description`, and `ICommand`. `CommandCatalog.Add` rejects blank palette labels or
descriptions. `PaletteLabel` is category-prefixed from the canonical `New`, `Open`, `Save`, `Close`, `Reload`,
`Edit`, `Show`, `Toggle`, `Reset`, `Navigate`, `Theme`, and `Exit` set; the palette displays that label, searches
label/title/description/id/category/gesture, and orders by label then title. Model-editor command descriptions and
palette labels come from the descriptor (`Edit: <Title>`); `ShellMenuFactory` carries the top-level menu and
command descriptions, and `MenuBuilder` sets them as `AutomationProperties.HelpText`, never as a separate local
tooltip. The palette and cheat sheet read the same catalog. `Primary` maps to Control on Windows/Linux and Command
on macOS.

`view.toggleTheme` and `view.toggleHighContrast` are palette-only commands (no menu, no gesture). `ThemeToggle`
is a pure policy; `System` resolves through `IThemeApplier.ResolveEffectiveTheme` (the Views implementation reads
the live Avalonia theme variant). High contrast toggles the override without changing the light/dark selection;
both commands persist through `ISettingsService.UpdateAsync`.

`AutomationProperties.HelpText` is accessibility metadata for screen-reader help only; it is never mirrored to a
tooltip automatically. Tooltips are explicit opt-in local `ToolTip.Tip` values for special, high-value cases only:
truncated or full values (the Project Overview master seed and the full project path on Overview, JSON, and
model-editor document tabs), and useful domain-specific hints that are not visible elsewhere (matrix cell
diagnostics and Validation diagnostic hints). Menus, command-palette items, explorer rows, list boxes, large containers, action
buttons with visible labels, status-bar items, and splitters carry no generic tooltip; blank or absent tips are
never attached.

`ShellFailureReporter` owns the shell failure path: every failure writes the durable Application-console entry
and a transient `NotificationRequest` with Error for `SaveFailed`/`InvalidContent`/`TooLarge`/`Io` and Warning
otherwise. It covers `--project` startup failures, open/create/save/reload/recovery failures, session-restore
missing/failed-open/recover/activate paths, and exit save/close failures; successful operations do not toast.

Editable lists use `EditableListAction { Id, Label, Command, RequiresSelection, HelpText }` and ordered
`ListActions` properties (with `SourceListActions` alongside `ListActions` for the two membership editors).
The visible action row renders the same ordered lists as the context menu; `Show usages` remains toolbar-only
and is not in `ListActions`. The canonical order is Add/Remove/Duplicate for main tables, `Add, Remove, Duplicate,
Move up, Move down` for Dopings and cluster offsets, `Add, Remove, Move up, Move down` for chain positions,
`Add, Insert, Remove, Derive, Refresh` for the KMC path, `Add to set` / `Add to group` for membership source lists
with `Remove, Move up, Move down` for ordered members, and disabled Add/Remove/Duplicate for the Default building
block. `EditableListContextMenu` renders those same actions on right-click: a clicked row is selected (preserving
an existing multi-selection when that row is already selected, otherwise replacing it); empty-space right-click
leaves the selection untouched and disables every `RequiresSelection` action; each generated item carries its
`HelpText`. Read-only editors disable actions through `Command.CanExecute`. Cluster offset commands and handlers
also guard `CanEditForm`.

## Project sessions

`ProjectSessionService` is the lifecycle state machine. `ProjectStore` is registered with
`ValidateOnLoad = false`; a session loads once, retains the store diagnostics, and calls the shared validation
pipeline once with those diagnostics. The session owns the `ProjectDocument`, lock, last-written value, file
stamp, load diagnostics, and validation result. Services never prompt; the shell owns dialogs and pickers.

## Edit pipeline and undo/redo

`ProjectEditCoordinator` is the single write path for a project. It wraps the session-owned
`ProjectDocument`, delegates every mutation to `ProjectEditor`/`ProjectValidator`, records one bounded undo
entry per committed field, and raises `ProjectChanged` (`Edited`, `Undo`, `Redo`, `Saved`, `Replaced`) and
`EditRejected`. `ProjectDocument.MaxUndoDepth` defaults to unbounded (`0`) for the library; the GUI constructs
its documents with 200. Metadata editing is one `Apply` per committed field, not per keystroke.

Project-document dirty markers are owned by `ProjectDocumentViewModel`, which subscribes to the coordinator and
raises `IsDirty` for every change kind including `Saved` and `Replaced`. `ProjectWorkspaceEntry` keeps the
switcher dirty state, while tabs use the shared base.

The Overview metadata form uses `ProjectPathRules` for the project name before applying the edit. A structural
validation failure leaves the project, stacks, save point, and dirty state unchanged and shows the inline error;
the Validation tab (internally the Problems channel) receives the same diagnostics with source `edit`. A read-only session returns the app-level
`EditApplyOutcome.ReadOnly` message and never emits a diagnostic code.

Undo/redo are exposed in the Edit menu (`Ctrl+Z`/`Ctrl+Y`), follow the active project, and are disabled for a
read-only session or an empty stack. The save point is content-based: save calls the no-arg
`ProjectDocument.MarkSaved()` so save → undo → redo remains clean.

## Validation coordinator

`ProjectSession` owns one `ValidationCoordinator`. It is seeded from the single `ProjectSession.Validation`
result that 23A produced at load/create/reload, so opening never runs a second validation. After a content
change it debounces 300 ms on a `TimeProvider`, runs the shared `ProjectValidationPipeline` off the UI thread on
an immutable snapshot, and applies the result only when the captured document version and snapshot still match.
A newer edit cancels the previous run; a late result is discarded. Statistics are an explicit Overview action,
cached per immutable snapshot, and are never requested on open.

The status bar shows a text glyph and severity plus the validation text. The Validation console tab follows
the active project, shows severity/code/message/path/source through one shared column policy (`60 | 70 | * | * | 80`
so Message and Path share the flexible width and header/row cells align through matching insets/gutter), supports
severity/code/text/source filters and sorting, navigates via `INavigationService` on double-click/Enter, opens
catalog help anchors, and offers the `Related` paths. Diagnostics are never invented in the UI; an unknown code is rendered unlinked.

## Recovery, autosave, and the session gate

`ProjectSession` owns a `SemaphoreSlim` gate and an `IsClosing` flag. Save, autosave, close, reload, and recovery
await the gate; an autosave tick uses a non-blocking wait and skips busy or closing sessions. `CloseAsync` and
`ReloadAsync` take a `discardChanges` guard and return `UnsavedChanges` without closing when a dirty session has
not been confirmed; `IsClosing` is cleared on cancel, `UnsavedChanges`, and failure.

`AutosaveScheduler` is tick-driven through `TimeProvider`; `AutosaveTimer` in `Mocassin.App` owns the timer and
the UI dispatch. A due writable dirty session writes the `<file>.autosave` sidecar; a failed sidecar write falls
back to `IRecoveryStore` in `recovery/`, and both the failure and the fallback are logged. The scheduler returns
to the UI context after each asynchronous write and marshals the status item and `MarkAutosaved` through
`IUiDispatcher`, so no view-bound state or document mutation runs on a thread-pool continuation. Autosave never
clears dirty state or moves the save point. A
content change that returns to the save point, a clean close, and an explicit discard remove the sidecar and
recovery snapshot; a deferred `PendingRecovery` candidate is preserved across a clean close until Recover or
Discard. A successful save removes the snapshots only when no candidate is pending. The first accepted content
edit clears a deferred candidate; a no-op same-hash edit does not. Snapshot cleanup is triggered on the UI
thread and keeps its state checks on that thread; the file deletion itself stays asynchronous.

`IRecoveryStore`/`RecoveryStore` own the `recovery/` snapshots and `mocassin.recovery` manifests. Recovery
candidates are compared with the saved file using `ProjectDocument.IsDirty` after normalizing `modifiedUtc`
(no ViewModels hashing), so a timestamp-only snapshot is not offered. The newest content-different sidecar or
manifest candidate wins. A timestamp tie is deterministic: the adjacent `.autosave` sidecar is preferred over a
`recovery/` manifest, then the ordinal snapshot path breaks any remaining tie. The seven-day retention sweep
applies only to `recovery/`; a `.autosave` sidecar next to a user project is never swept (m-14 accepts that a
deferred `recovery/` candidate can expire).

`ShellLifecycleCoordinator` owns the Save/Discard/Cancel decisions, clean-exit session state, and the unclean-exit
restore offer. A window close is two-phase: it first collects a decision for every dirty project and aborts
before saving or closing anything if any prompt returns Cancel; only then does it apply saves and close the
sessions. Cancel therefore closes no project and deletes no sidecar. `ShellProjectOperations` owns
open/close/reload result handling, recovery prompts, external-change decisions, and navigation; it re-checks the
length/time/content-hash stamp on activation and before Save, offering Reload/Keep or Save As/Close and honoring
`ui.confirmOnExternalChange`. A clean window close closes sessions,
writes the `session` settings block, and sets `cleanExit = true`; a cancel leaves it false. The restore offer
reads the session block captured before a `--project` startup open, so that open cannot manufacture an
"unexpected exit" prompt or replace the list being offered. The crash path captures dirty sessions on the UI
thread and `CrashRecoveryWriter` writes them asynchronously with a 2 s budget; the dead-UI path writes no
recovery files.

## Settings and logging

Settings are read before logging is configured so the persisted log level selects the minimum level, with
`--log-level` as a run override. The settings file is application-local and not part of
`contracts/manifest.json`. Theme, density, font-scale, contrast, and motion are applied through
`IThemeApplier` when settings load or change. `SettingsService` receives the shared `IUiDispatcher` and raises
`Changed` on the UI thread after updating `Current`, before returning the save result and releasing the write gate;
background callers, including the fatal-load path, await that dispatch without blocking the UI thread.

The additive `autosave`, `session`, and `build` blocks stay in the same v1 document with no schema bump.
`autosave` controls the periodic sidecar; `session` records open projects, the active project, `cleanExit`, and the
write time; `build` stores per-project default build template and bounded history. Older 23A documents load with
defaults. All field-level writers use the shared `SettingsService.MutateAsync` write gate. The blocks are not in
the contract manifest and have no cross-language fixtures; the exact `build` schema/rules are in `spec-23a` §6.1
and `docs/reference/file-layout.md`.

## Testing

`Mocassin.App.Tests` uses Avalonia headless rendering, real temporary files, the real project store, the real
validation pipeline, and the real dialog overlay. Fakes are limited to the UI/OS boundaries: dialogs, pickers,
clipboard, dispatcher, time, and in-memory settings stores. The solution uses xunit 2; the Avalonia 12
`Avalonia.Headless.XUnit` package targets xunit v3 and is therefore not used. The suite drives the first-party
`HeadlessUnitTestSession` directly instead. The session uses `AvaloniaTestIsolationLevel.PerAssembly` so one
application and dispatcher are shared for the assembly; the default `PerTest` mode resets the application per
dispatch and can let a plain test thread claim the UI dispatcher before the session initializes. Tests that change
the shared headless application's theme, density, contrast, or resource dictionaries restore the default
appearance through the shared test scope so state does not leak between tests. `AvaloniaUiDispatcher` takes the
dispatcher from `Application.Current` instead of the static `Dispatcher.UIThread` getter and runs inline when no
application exists, so plain host, console, and settings calls do not create or claim the dispatcher.
`TempWorkspace` guards its headless drain with `HeadlessSession.IsOnUiThread`, real-host tests run under the
shared session, and a startup regression test ordered first proves the plain path cannot claim the dispatcher
before session initialization.


## Viewer document and embedded instances (spec 27)

- `ViewerDocumentViewModel` (`model.viewer`, project-scoped) hosts the full `ViewerControl`; `ViewerControl` and
  `AvaloniaRenderHost` present immutable `RenderFrameImage` frames and the shared `ViewerOverlayModel` overlay.
  The document exposes the full-viewer occupancy selector (default building block or selected job-template,
  collection, configuration, and job lattice), the fractional resizable settings/legend panel with live legend
  rows, PNG export resolution/transparency controls, and the inspector occupancy summary.
  `ViewerExplorerNodeProvider` contributes the top-level **Viewer** node, `ViewerCommandRegistrar` registers
  `model.open.viewer` ("Show: 3D Viewer"), and `ViewerNavigationTargetProvider` maps `viewer` paths and
  "Show in 3D" selections.
- `ViewerInstanceViewModel` owns independent scene/camera/selection/hover/style/lifecycle state; embedded
  `ViewerControl` instances in editor cards use compact mode without persisted camera/chrome. All scene builders
  consume typed `ViewerSceneSource` values and the read-only `Mocassin.Packages.Visualization` snapshot service.
  `ViewerSceneService` keys its bounded cache by deterministic source/presentation/style/occupancy/overlay/render-box
  content (no runtime object hashes), honors caller cancellation, and normalizes embedded preview quality from the
  app-local viewer settings. Composition injects the shared settings-aware `ViewerSceneService` into the Sites,
  KMC transition, cluster, stable/unstable, and Doping editor factories, and open embedded previews refresh when
  the embedded quality setting changes. Replaced or closed embedded detail views dispose their viewer instances
  and unsubscribe from the shared service so stale previews are released. All embedded sources apply effective
  project styles/background.
- `AvaloniaRenderWindowRegistry` maps each `TopLevel` to a window session/scheduler; hosts acquire backend-neutral
  leases from `IRenderWindowSessionService` after scheduler admission. `AvaloniaRenderHost` uses only the neutral
  backend/lease/session contracts and presents frames through a `WriteableBitmap`; `Mocassin.Rendering` owns the
  native Vulkan and software 2D backends. `AvaloniaRenderSession` retains the latest scene/camera and retries the
  latest frame after backpressure, while the shared latest-wins scheduler coalesces pending/in-flight work and
  reports `Superseded`/`DroppedResized`/`Cancelled` completions. Hiding/detaching a host releases its
  lease/resources; the per-window pool device is destroyed when the last lease ends. One `ContextLost` triggers a
  single shared device-pool recreation per session; a second failure marks leases unrecoverable so the host
  releases the failed lease and acquires Software2D.
- The full viewer exposes toolbar/settings/legend, occupancy, export, diagnostics, accessible summary/help, and
  fallback banner. `Settings → Viewer` edits applied app-local preferences (quality, embedded quality, render
  stats, view cube/axes/labels, atom/bond/arrow scale, lighting, colorblind palette, background, presets); MSAA,
  FXAA, and SSAO remain compatibility-parsed settings only and are deferred/unsupported. The fallback banner
  appears only for Windows/Linux unexpected fallback; macOS software renderer is a normal status with explanatory
  help text.
- Embedded preview surfaces: Sites (candidate structure scene with local orbit/whole-structure row selection),
  KMC path (supplied transition preview with local path-row selection), cluster (supplied geometry preview with
  encoded periodic offsets, energy/status metadata, and local offset-row selection), stable/unstable radial shell
  (supplied shell + additive `Cartesian`/`Offset`, 3D cutoff shell/box, effective filter marking, and local
  filter-row selection), and the Doping auxiliary results column (preview-lattice occupancy with failure warning
  retaining default-occupancy feedback). Numeric tables/summaries remain authoritative; clicks sync local rows
  only and "Open in 3D viewer" navigates to the full viewer.
- The `Mocassin.Rendering` project remains model-free/Avalonia-free and has an architecture guard test for its
  package/project/token boundary, Views' native-Vulkan isolation, and required project edges. Views' platform
  registry references only the public backend factory registrations and no `Silk.NET.Vulkan` package or internal
  Vulkan device/pool/resource types.
