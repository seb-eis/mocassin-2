# Design note — UI improvement Package A (shell/workspace polish)

Status: frozen design note for `change/ui-a-shell` (`design-review`). Working-only; delete before merge.

## 1. Settled request and scope

This change resolves the Package A items in the UI audit for the Avalonia shell/workspace. It is a shell and shared
framework change: the shell chrome, Welcome/Overview/JSON documents, project lifecycle results, explorer, document
tabs, command catalog/palette, settings-backed theme commands, notifications, inspector, shared tooltip mechanism,
shared editable-list context-menu mechanism, and the project JSON view.

Non-goals and boundaries:

- **No new dependency.** No package, icon font, grid, editor control, or network asset is introduced. Icons remain
  the vendored Phosphor subset; JSON highlighting is first-party.
- **No format, settings-schema, diagnostic-code, or scientific change.** `mocassin.settings` v1, `.mocprj`, and
  all domain APIs stay unchanged. `settings` still writes through `ISettingsService.UpdateAsync`; no new key is
  added.
- **Package B owns editor action buttons and editor cleanup/layout.** This change does not move, add, remove, or
  rename the visible editor action-button set or button placement, and does not implement the Package B cleanups
  (bulk charge removal, search-box removals, KMC auto-fill/use-site removal, MMC same-site notice, reference-path
  layout, two-column doping preview, splitter gap, validation-console column balance, Derived-facts `none`,
  charge-compensation default).
- **Package C owns theme/contrast tokens and typography.** This change adds no `Mocassin.*` token, no palette or
  high-contrast value, no typography size/line-height, and no heading-clipping/contrast/rounded-box/site-preview
  fixes. It consumes existing tokens only.
- **Separate track D** (site energies in the parameterization/customization template) is out of scope.
- **Explicitly deferred or excluded:** tab dragging out of the strip (spec 23A defers it); notification auto-dismiss
  and severity icons (visual contract defers them, and the interaction contract says notifications close only by
  their own button); keyboard tab reordering (pointer-only drag is accepted for this change and the follow-up is
  recorded in the interaction contract); context menus for read-only/navigation lists (project switcher, explorer,
  validation console, console log, settings recent files, usage/preview lists, site-energy invalid-entry list);
  tooltips on static labels/captions except truncated values whose full text is the tooltip; Package B's removed
  controls; and **domain editor detail-field help text**, which uses this change's shared tooltip bridge but is
  deferred until after Packages B and C so this change stays one reviewable scope. The first tooltip slice covers
  the shell, overlays/dialogs, Welcome/Overview/JSON, settings, notifications, console/validation, explorer, document
  tabs, and the shared editor framework/chrome only (`ModelEditorDocumentView`, `ModelTableSurface`, `MatrixControl`,
  `ReferencePicker`, `EnergyFilterTableView`, shared splitters, and generated list-action menus).

The audit's "Welcome: master seed wraps" is a location correction: the Welcome document has no master seed; the
master seed is rendered by `ProjectOverviewView` (`ProjectOverviewViewModel.MasterSeed`). The fix is applied to the
Overview document, and the Welcome document is not given a new field.

## 2. Shared mechanisms and contracts

### 2.1 Command presentation metadata

`ShellCommand` becomes the single presentation record for a command. `ICommandCatalog.Add` requires two additional
non-blank values, enforced by `ArgumentException.ThrowIfNullOrWhiteSpace` in `CommandCatalog`:

- `PaletteLabel` — the category-style palette label, e.g. `Show: Settings`, `Show: Keyboard Shortcuts`,
  `Edit: Particles`, `New: Project`, `Theme: Toggle Light/Dark`.
- `Description` — a short one-sentence explanation of the command's effect, used by the palette, menu tooltip, and
  any shared action description.

`Title` remains the menu/cheat-sheet title; `Category` remains the cheat-sheet grouping category. The palette displays
`PaletteLabel` and `Description`; it searches `PaletteLabel`, `Title`, `Description`, `Category`, `Id`, and
`GestureText`, and orders results by `PaletteLabel` (ordinal ignore-case) then `Title`. Existing gestures and menu
ordinal behavior are unchanged.

Canonical prefixes are `New:`, `Open:`, `Save:`, `Close:`, `Reload:`, `Edit:`, `Show:`, `Toggle:`, `Reset:`,
`Navigate:`, `Theme:`, and `Exit:`. Current commands use:

| Command id | Palette label |
| --- | --- |
| `shell.exit` | `Exit: Application` |
| `project.new` | `New: Project` |
| `project.open` | `Open: Project` |
| `project.save` | `Save: Project` |
| `project.saveAs` | `Save: Project As` |
| `project.close` | `Close: Project` |
| `project.reload` | `Reload: Project` |
| `edit.undo` | `Edit: Undo` |
| `edit.redo` | `Edit: Redo` |
| `view.settings` | `Show: Settings` |
| `view.palette` | `Show: Command Palette` |
| `help.shortcuts` | `Show: Keyboard Shortcuts` |
| `view.projects` | `Toggle: Projects Panel` |
| `view.inspector` | `Toggle: Inspector Panel` |
| `view.console` | `Toggle: Console Panel` |
| `view.resetLayout` | `Reset: Layout` |
| `view.toggleTheme` | `Theme: Toggle Light/Dark` |
| `view.toggleHighContrast` | `Theme: Toggle High Contrast` |
| `navigation.back` | `Navigate: Back` |
| `navigation.forward` | `Navigate: Forward` |
| `document.close` | `Close: Document` |
| `document.closeAll` | `Close: All Documents` |
| `document.next` | `Show: Next Document` |
| `document.previous` | `Show: Previous Document` |
| `model.open.<domain>` | `Edit: <Descriptor.Title>` |

The model-editor registrar uses `Edit: {descriptor.Title}` and `descriptor.Description`; the descriptor's
`Description` is also the explorer/inspector help text, so the string has one home. Every shell command and every
descriptor gets a non-empty one-sentence description. `ShellMenuFactory`/`MenuItemViewModel` carries the command
description, and `MenuBuilder` sets `ToolTip.Tip` on the menu item from it.

### 2.2 Theme toggle commands

Two explicit catalog commands are added, palette-only (`MenuKind = null`, no gesture), category `View`:

- `view.toggleTheme` — `Toggle Light/Dark Theme`, label `Theme: Toggle Light/Dark`, description “Switch between the
  light and dark themes.”
- `view.toggleHighContrast` — `Toggle High Contrast`, label `Theme: Toggle High Contrast`, description “Turn
  high-contrast colours and borders on or off.”

Two commands are chosen instead of one cycle because high contrast is an orthogonal override that keeps the
underlying light/dark selection (visual contract §3.5); a single cycle would lose that independent state.

The toggle logic is a pure view-model policy in `ThemeToggle`:

- Light/Dark: `Light -> Dark`, `Dark -> Light`, `System ->` the opposite of the effective OS variant.
- High contrast: `HighContrast = !HighContrast`, leaving `Theme` unchanged.

`IThemeApplier` gains a read-only `ResolveEffectiveTheme(ThemeSelection)` method; `AvaloniaThemeApplier` returns
explicit Light/Dark as-is and resolves `System` from `Application.Current.ActualThemeVariant` (unknown/null host
falls back to Light). `ShellViewModel` receives `IThemeApplier` and `ISettingsService` (already present), computes
the next `AppSettings`, and calls `settings.UpdateAsync`; success flows through the existing `settings.Changed ->
IThemeApplier.Apply` subscription in `StartupCoordinator` and the shell status-bar appearance text. A failed save
writes the existing settings warning to the Application console and does not claim success. No settings dialog state
is changed while the settings layer is open because catalog gestures are modal.

### 2.3 Explorer metadata, default expansion, icons

`ExplorerNode` keeps its immutable record shape and gains two init properties with `null` defaults for test/dummy
nodes: `HelpText` (a concise explanation of the node's purpose) and its existing `IconKey` becomes populated for
every shipped node. `ModelEditorDescriptor` gains `Description` and `IconKey` (both required for every descriptor,
enforced by a test over `ModelEditorDomains.All`). `ModelEditorExplorerNodeProvider` receives a root description and
icon key in addition to its current arguments; `ProjectExplorerNodeProvider` supplies them for Overview and Data.

- **Icons.** Every shipped explorer root and child and every model-editor document tab maps through one new
  `IconKeys` entry and one vendored Phosphor `StreamGeometry` in `Icons.axaml`. Candidate semantic keys (to be
  verified against the pinned `@phosphor-icons/core` 2.1.1 commit during implementation; a checksum mismatch or
  missing upstream name is a stop-and-report condition, never a drawn replacement): `model` (`atom`), `particles`
  (`circles-three`), `particleSets` (`stack`), `structure` (`diamond`), `sites` (`map-pin`), `dummyPositions`
  (`push-pin`), `transitions` (`arrows-left-right`), `stateChanges` (`swap`), `stateChangeGroups` (`list-checks`),
  `chains` (`link`), `kmcTransitions` (`lightning`), `mmcTransitions` (`shuffle`), `energy` (`thermometer`),
  `stableEnvironment` (`shield-check`), `unstableEnvironments` (`warning`), `clusters` (`dots-three`),
  `siteEnergies` (`grid-four`), `lattice` (`cubes`), `buildingBlock` (`cube`), `occupationExchanges`
  (`arrows-down-up`), `dopings` (`flask`). Existing `welcome`, `overview`, `json`, and `project` keys stay; the
  `Mocassin.Icon.Missing` resource is a fallback marker, not an `IconKeys` key, and stays as-is.
  `IconsProvenance.md` and `IconAssetTests` gain the exact pins, paths, SHA-256 checksums, and new expected resource
  set; `NOTICE.md` keeps the existing Phosphor attribution (the subset is widened under the same pin/licence).
  `ModelEditorDocumentViewModel.Icon` returns the descriptor's icon so node and tab share the same glyph.
- **Default expansion.** All explorer `TreeViewItem` containers start expanded via an explorer-scoped
  `TreeViewItem` style/container theme setter in `ProjectsRegionView.axaml` (`IsExpanded = True`). A user toggle
  writes the container's local value and remains collapsed until the tree is rebuilt for a project switch; the
  headless test pins both initial expansion and collapse persistence.
- **Help text.** Each node's `HelpText` is also shown in the inspector (2.6) and bound as the node label tooltip.
  Roots describe their group; children reuse descriptor `Description`.

### 2.4 Shared tooltip/help-text bridge (shell/shared-framework first slice)

**One explanation source:** `AutomationProperties.HelpText` (accessible help text) is the source of truth for a
control's mouse-over explanation. The shared mechanism mirrors a **non-empty** `HelpText` to `ToolTip.Tip` for every
`Control` through a single style-setter in the application style sheet (`ShellStyles.axaml` or a small style include
that `App.axaml` merges), using a first-party `NonEmptyHelpTextConverter`: null, empty, or whitespace input yields
`null` (no tooltip is created), and non-whitespace text is trimmed and returned. The explicit null guard is required
because existing controls set empty help text (`MatrixControl` clears its cell help text to `""`).

A local `ToolTip.Tip` value (tab full path, status-bar full text, master seed full value) has higher precedence and
stays valid. Dynamic `HelpText` changes update both the accessible help and the tooltip. Menu items get their
tooltip from the command `Description` in `MenuBuilder`; palette rows show the description inline rather than a
redundant tooltip. Generated list-action menus set each item's accessible help text and tooltip from the
`EditableListAction.HelpText` field (2.5). No per-view tooltip strings are duplicated in `ToolTip.Tip` attributes
unless the tooltip is a deliberate full-value override.

**Pattern and first-slice scope.** The source and bridge are application-wide, but this change populates and
enforces help text only for the **shell/shared-framework first slice**:

- shell chrome, menu bar/command menu items, status bar, splitters, document tabs, explorer, inspector, and
  project switcher;
- Welcome, Project Overview, Project JSON, and every overlay/utility: command palette, shortcut cheat sheet,
  settings dialog, notifications, all dialogs (confirm/choice/prompt/progress/error/crash), console, and validation;
- shared editor framework/chrome only: `ModelEditorDocumentView` (toolbar, banners, action bar, fixed Add footer,
  editor/auxiliary splitters), `ModelTableSurface` (search, severity filter, column sort headers, row list, empty
  states), `MatrixControl` (focusable cells/editor), `ReferencePicker`, `EnergyFilterTableView` (shared nested filter
  list), and all context-menu actions generated by `EditableListContextMenu`.

Domain editor detail fields/views (the 24A/24B/25A/25B detail XAML beyond those shared controls) are **deferred to
a follow-up after Packages B and C**; they will use the same bridge without changing its contract. No help text is
added to controls Package B removes or renames.

Where a concept repeats, the help text comes from the descriptor/command/action/view-model contract (command
`Description`, `EditableListAction.HelpText`, reference-picker/table/matrix hints, dialog button roles) rather than a
new one-off string. Controls whose action is fully explained by their label still get a brief effect/scope
explanation; icon-only, compact, destructive, disabled-by-rule, and format-constrained controls are mandatory. Help
text never replaces an accessible name or visible label and never carries the only copy of critical information.
Static headings, captions, banners, and paragraphs are not given tooltips; truncated data values use an explicit
full-value `ToolTip.Tip`.

The first slice is enforced in two tiers: a headless test opens the shell and representative overlay/shared-editor
surfaces and asserts a non-empty `HelpText` and matching realized `ToolTip.Tip` on visible interactive controls in
that scope, plus an empty/whitespace `HelpText` produces no tooltip (`ToolTip.GetTip` is null) including the
`MatrixControl` cleared-cell case; a static markup test scans only the named first-slice shell/shared views against a
short documented exemption table for controls generated in code or owned by a custom template. Code-owned controls
(matrix cells, generated menu items, generated list-action menus) are covered by realized tests. Tooltip content is
not a new token; Fluent's tooltip template and existing palette roles remain.

### 2.5 Editable-list context menus and the Package B boundary

A shared first-party mechanism owns the right-click menu for editable lists:

- **Action record.** `EditableListAction` is a record with stable `Id`, visible `Label`, `ICommand Command`,
  `bool RequiresSelection`, and non-empty `string HelpText`:

  ```csharp
  internal sealed record EditableListAction(
      string Id,
      string Label,
      ICommand Command,
      bool RequiresSelection,
      string HelpText);
  ```

  `RequiresSelection` is true when the action targets the clicked/selected row (Remove, Duplicate, Move up/down,
  Show usages, source-list Add to set/group, KMC Insert/Remove) and false for list-level actions that work with no
  target row (main-table Add, filter Add, cluster offset Add, chain Add, KMC Add/Derive/Refresh). `HelpText` is the
  accessible help/tooltip text for the generated menu item and cannot be blank.
- **Per-list action source (multi-list capable).** A view model never has one ambiguous `ListActions` property.
  Each `ListBox` is bound to its own named list-action property:
  - `ModelEditorViewModel.TableActions` (main table); `DopingEditorViewModel` overrides it to include Move up/down.
  - `EnergyFilterTableViewModel.ListActions`.
  - `ClusterDetailViewModel.OffsetListActions`.
  - `ParticleSetDetailViewModel.SourceListActions` and `.MemberListActions`.
  - `StateChangeGroupDetailViewModel.SourceListActions` and `.MemberListActions`.
  - `TransitionChainDetailViewModel.PositionListActions`.
  - `KineticTransitionDetailViewModel.PointListActions`.

  Both lists in the particle-set and state-change-group detail views therefore bind distinct action properties and
  distinct commands: the source list binds `SourceListActions` (`Add to set` / `Add to group`, both
  `RequiresSelection = true`), and the ordered-members list binds `MemberListActions` (`Remove`, `Move up`,
  `Move down`, all `RequiresSelection = true`). `KineticTransitionDetailViewModel` binds `PointListActions` to the
  reference-path list only; the KMC auto-fill source-site list is not wired because Package B removes it.
- **Canonical order and Package B ownership.** Package B owns the visible editor action-button set and placement and
  must update the same per-list action properties when it changes what a list can do or the button set/order, so the
  context menu never advertises a removed action. Shared canonical order is: creation (`Add`), `Duplicate`, reorder
  (`Move up`, `Move down`), removal (`Remove`), then navigation (`Show usages`), with source-list-specific
  `Add to set`/`Add to group` replacing `Add` and KMC path actions ordered `Add`, `Insert`, `Remove`, `Derive`,
  `Refresh`. Package B may add/remove actions but uses the same records/labels/help text and id vocabulary; this
  change does not move or replace visible buttons.
- **View mechanism.** `EditableListContextMenu` (attached property/behavior in `Mocassin.App.Views/Editors`) is set
  on each editable `ListBox` with its own `Actions` binding (e.g. `SourceListActions` on the source list,
  `MemberListActions` on the member list). On `ContextRequested` it locates the row container under the pointer:
  - With a row target, a right-click on an already-selected multi-select row preserves the multi-selection; a
    right-click on an unselected row replaces the selection with that row; single-select lists always select the
    clicked row.
  - With no row target (empty list space), the existing selection is left untouched and the menu opens in an
    **empty-target** state.
  - On opening, each action becomes a menu item with `Header = Label` and
    `AutomationProperties.HelpText = HelpText` (plus the tooltip bridge); the item's command is a per-open adapter
    whose `CanExecute` is `(hasRowTarget || !action.RequiresSelection) && action.Command.CanExecute(null)` and whose
    `Execute` delegates to `action.Command.Execute(null)`. Thus on empty space every `RequiresSelection` item is
    disabled even when a row happens to remain selected, while Add-type actions stay available if their own
    `CanExecute` allows it. On a row target, normal command `CanExecute` gates each item. Read-only editors disable
    mutating items through the same path; no special menu branch.
  - Menu items display the action label; no new visual template or colour role is introduced. Generated items set
    their help text/tooltip from `EditableListAction.HelpText`.
- **Surfaces and actions.** The action set is the existing commands, not new commands:
  - Main model table (`ModelTableSurface`; all master-detail editors): `Add` (not selection-required), `Duplicate`,
    `Remove`, `Show usages` (selection-required); `DopingEditorViewModel` adds `Move up`, `Move down` for its
    priority-ordered table. Read-only/default-building-block rows disable mutating actions through `CanExecute`.
  - `EnergyFilterTableView` filters list: `Add` (not selection-required), `Remove`, `Duplicate`.
  - `ClusterDetailView` offsets list: `Add` (not selection-required), `Duplicate`, `Remove`, `Move up`, `Move down`.
  - `ParticleSetDetailView`: project-particles source list `Add to set`; ordered-members list `Remove`, `Move up`,
    `Move down`.
  - `StateChangeGroupDetailView`: project-state-changes source list `Add to group`; ordered-members list `Remove`,
    `Move up`, `Move down`.
  - `TransitionChainDetailView` positions list: `Add` (not selection-required), `Remove`, `Move up`, `Move down`.
  - `KineticTransitionDetailView` reference-path points list: `Add`, `Derive`, `Refresh` (not selection-required),
    `Insert`, `Remove` (selection-required). The KMC auto-fill source-site list is **not** wired because Package B
    removes that feature.
- **Excluded lists.** Read-only preview/usage/orbit/structure-summary/space-group-operation lists, validation
  console and application console, project switcher/explorer, settings recent files, and the site-energy
  invalid-entry repair list (per-row inline `Repair` plus `Remove invalid entries`) are not editable model lists;
  the shell owns their existing navigation/actions. Package B's `Clean` changes to buttons/search boxes do not
  change this mechanism's boundary.

### 2.6 Inspector help for the selected explorer item

`ProjectExplorerViewModel` continues to expose `SelectedNode`; `ShellViewModel` subscribes to its property changes
and composes an `InspectorPanelViewModel` for the inspector region instead of only an active-document summary:

- `ExplorerHelp`: selected node label, `HelpText`, and, when the node has a navigation path, the hint “Double-click
  or press Enter to open.”
- `DocumentInspector`: the existing `IInspectorContributor.CreateInspector(...)` result for the active document.

The inspector view shows the explorer-help section and the document-inspector section independently (the document
section keeps `InspectorSummaryView`); `HasContent` is true when either exists. With neither, the existing “Nothing
is selected.” state remains. Selecting an explorer item updates the inspector without opening or changing the
active document; activating a document still updates its document section. Explorer help is non-interactive body
and caption text using existing roles; it adds no focus stop. The single `InspectorSelection` passed to document
contributors is unchanged.

### 2.7 Canonical project JSON: syntax highlighting, search, copy, and save-a-copy

Spec 23A requires the Project JSON document to be “indented canonical JSON in a read-only searchable view with copy
and save-a-copy; it is never parsed back.” This change restores that full contract while adding syntax
highlighting; no spec change or deferral is needed.

`ProjectJsonView` replaces its read-only `TextBox` with a first-party `JsonCodeView` control composed from a header
with **Copy JSON** and **Save a copy…** actions, a search row (`Search` text box, **Previous**, **Next**, match
summary/caption, **Clear**), and a `ScrollViewer Classes="scroll-gutter-both"` with
`HorizontalScrollBarVisibility="Auto"` and `VerticalScrollBarVisibility="Auto"` containing a focusable
`SelectableTextBlock` (`FontFamily="monospace"`, `TextWrapping="NoWrap"`, full `JsonText` value). The explicit
scrollbar visibility preserves horizontal scrolling for no-wrap lines and vertical scrolling for long documents and
keeps the scroll-gutter contract (the existing `ScrollGutterTests` checks horizontal and vertical extent/clearance).

- **Tokenizer and rendering.** A pure view-layer `JsonSyntaxTokenizer` scans the canonical string into whitespace,
  punctuation, property name (a string token followed by `:`), string, number, and `true`/`false`/`null` literal
  tokens; it never parses, validates, reserializes, or changes the text, never throws on unexpected/malformed input,
  and coalesces adjacent same-kind tokens. String scanning handles escapes (`\"`, `\\`, `\/`, `\b`, `\f`, `\n`, `\r`,
  `\t`, `\uXXXX`) and treats an unterminated string or trailing garbage as ordinary/fallback text while preserving
  every character. The control builds `Run`s in `SelectableTextBlock.Inlines` and binds each run's foreground to an
  existing `Mocassin.*` dynamic role, so theme and high-contrast switches update live without new palette keys:

| Token | Existing role |
| --- | --- |
| property name | `Mocassin.ForegroundStrongBrush` |
| string value | `Mocassin.SuccessForeground` |
| number | `Mocassin.InfoForeground` |
| literal (`true`/`false`/`null`) | `Mocassin.WarningForeground` |
| punctuation | `Mocassin.ForegroundMutedBrush` |
| whitespace/fallback | `Mocassin.ForegroundBrush` |

- **Search.** `ProjectJsonViewModel` owns `SearchText`, `Matches` (plain ordinal-ignore-case non-overlapping ranges
  computed by a pure view-model `JsonTextSearch` helper; not JSON parsing), `CurrentMatchIndex`, `MatchCount`,
  `MatchSummaryText` (`"3 of 12"`, `"No matches"`), and `FindNextCommand`, `FindPreviousCommand`, `ClearSearchCommand`;
  Enter in the search box advances to the next match. On `JsonText` change, matches recompute and the current index
  is retained when possible. `JsonCodeView` receives the search state and highlights all matches using existing
  roles (`Mocassin.HoverBackground` with `Mocassin.ForegroundBrush` for other matches, `Mocassin.SelectedBackground`
  with `Mocassin.SelectedForeground` for the current match), scrolls the current match into view, and updates runs
  when text or search state changes. The search field has no new focus stop beyond the existing view; its commands
  are buttons/Enter actions.
- **Copy and save-a-copy.** `Copy JSON` continues to call `IClipboardService.SetTextAsync(JsonText)`. `Save a
  copy…` uses the existing `IStorageService` text-file boundary (already used by site-energy CSV export):
  `PickSaveTextAsync("Save JSON copy", $"{entry.Name}.json", "json")`, then `WriteTextAsync(path, JsonText)`;
  cancel is a no-op, success/failure updates an inline `StatusMessage` (caught picker/write failures become an
  inline message, not a crash), and the project file is never written or parsed back. `ProjectJsonViewModel` gains an
  `IStorageService` constructor dependency; `ProjectNavigationTargetProvider` and DI pass it through.
- **Contract preservation.** The control keeps one focus stop for the selectable text (`Copy JSON`, search controls,
  and `Save a copy…` are separate actionable controls), exposes accessible names/help text, and updates runs when
  `JsonText` changes (including edit/refresh while open; `Saved` still skips JSON regeneration). Selection/copy
  behavior and the scroll gutter are preserved. The view model's `JsonText` and `ProjectJson` round-trip remain the
  data contract.

### 2.8 Notifications/toasts: finding and fix

**Finding.** The notification service, `NotificationHostView`, passive-layer rules, and visual styling all exist
and are registered in `AppHost`, but no production code calls `INotificationService.Show`. Every project failure is
written only to the Application console or shown as a modal dialog, so a toast could never appear and the audit
could not observe one. The host is otherwise discoverable (bottom-right, close button, no focus steal) once shown.

**Fix.** Introduce one small `ShellFailureReporter` in the shell view-model layer, constructed from
`IConsoleService` and `INotificationService`, so every shell failure path shares the same durable console entry and
transient toast. `Report(message, outcome)` writes the Application console entry (source `project`) and calls
`notifications.Show(new NotificationRequest(message, severity))`, mapping Error for
`SaveFailed`/`InvalidContent`/`TooLarge`/`Io` and Warning for the other recoverable failures. `ShellViewModel`
receives `INotificationService` through DI and passes the shared reporter to `ShellProjectOperations` and
`ShellLifecycleCoordinator`; all existing `ReportFailure` paths use it. This explicitly covers:

- `--project` startup open failures and user open/save/save-as/reload/recovery failures through
  `ShellProjectOperations.ApplyResultAsync`/`ReportFailure`;
- **create failures**: `ShellViewModel.NewProjectAsync`, when `sessions.CreateAsync` fails, calls the same reporter
  before (and while retaining) its existing `ShowErrorAsync` dialog, so a failed create gets a console entry and
  toast as well as the modal error;
- **restore failures**: `ShellLifecycleCoordinator.RestoreSessionAsync` reports every missing project path (the
  pre-check path that never calls `OpenAsync`), every failed `OpenAsync`/`RecoverAsync`, and any failed
  `ActivateAsync` through the same reporter (warning + console entry) while retaining the existing error dialog
  listing missing paths; each failed/missing restore path produces one console entry and one toast;
- save/close failures during exit through `ShellLifecycleCoordinator.ReportFailure`.

Successful operations do not toast; durable diagnostics and settings warnings stay in the console or inline UI. No
auto-dismiss or severity icon is added (visual/interaction contracts own those deferrals); the existing close button
gets help text under 2.4, and the passive-layer behavior is unchanged.

### 2.9 Tab drag-and-drop reordering

`DocumentCollectionViewModel.Move` already exists; this change adds the missing internal visibility drag interaction
and moves insertion-index math into the view model as `MoveToInsertion(int fromIndex, int insertionIndex)` (clamp
`0..Count`, convert insertion to final index, no-op on the same slot). It is pointer-driven inside the document tab
strip, which is testable headless and deliberately supports only internal reordering (dragging out/cross-window is
deferred by spec 23A):

- A left-button press on a tab (not on its close button) records the source document and pointer origin; after a
  small movement threshold the view captures the pointer, enters drag mode, and shows a 2 px insertion marker at
  the tab-strip position using the existing `Mocassin.FocusBrush` (local to `DocumentsRegionView`, no new token).
  Short clicks and close-button clicks keep normal tab selection/close behavior; middle-click close is unchanged.
- Pointer movement computes the insertion slot from the realized tab bounds and moves the marker; release inside
  the strip calls `Documents.MoveToInsertion`; release outside the strip or `Escape` cancels and restores no
  ordering change. Pointer capture loss cancels. The dragged document stays the active document after reorder
  (normal tab-press selection applies); keyboard selection, `Ctrl+W`, the per-tab context menu, and the splitter
  contracts are unchanged.
- No `DragDrop` operating-system data format is introduced; this avoids drag-out behavior and works with the same
  headless pointer test infrastructure as the splitters. Tab overflow scrolling remains the known gap in the
  interaction/visual contract. Keyboard tab reordering is explicitly deferred for this change (pointer-only is
  accepted; a later per-tab Move Left/Right action can reuse `MoveToInsertion`); the deferral is recorded in the
  interaction contract.

### 2.10 Save/navigation and dirty-marker contracts

Two shell bugs are fixed at their root:

- **Save navigation.** `ShellProjectOperations.ApplyResultAsync` currently navigates to the project Overview path for
  every successful result, and `SaveProjectAsync`/`SaveAsProjectAsync` call it on `Saved`. The result is an
  unexpected activation/focus change on Ctrl+S. `ApplyResultAsync` will navigate only for outcomes that create,
  open, reload, or recover a project (`Created`, `Opened`, `OpenedReadOnly`, `Reloaded`, `Recovered`); it will not
  navigate for `Saved`, `Activated`, `Discarded`, or `Closed`. The existing failure reporting and recovery prompt
  behavior remain. Save/Save As thus keep the active document and retained focus; status/title/dirty state still
  update through the existing coordinator notifications.
- **Dirty markers on every open project tab.** `DocumentViewModel.IsDirty` is currently a computed virtual property.
  `ProjectOverviewViewModel` raises it manually; `ProjectJsonViewModel` explicitly returns on `Saved` without
  raising it; `ModelEditorDocumentViewModel` overrides it from the coordinator but never subscribes to any change
  notification, so tab stars can remain stale/absent. Introduce an internal `ProjectDocumentViewModel` base for
  project-scoped documents (Overview, JSON, and model-editor documents, including the derived form documents) that
  owns the coordinator subscription, exposes `IsDirty => Coordinator.IsDirty`, raises `IsDirty` for every
  `ProjectChanged` kind (including `Saved` and `Replaced`) and on redundant coordinator state changes, and unsubscribes
  on close/dispose. The derived documents keep their content refresh behavior (`ProjectJsonViewModel` still skips
  JSON regeneration on `Saved`, but the base still notifies `IsDirty`). The tab strip binds the same `IsDirty`
  property; every open project document therefore clears its marker on save and follows undo/redo/reload/recovery
  consistently. The project switcher's existing dirty subscription is unchanged.

### 2.11 Shell/workspace polish fixes

- **File menu Exit last.** `shell.exit` is registered last in `ShellViewModel.RegisterCommands` so the catalog's
  registration order (shared by menus, cheat sheet, and palette) places Exit at the end of File; no special-case
  menu sorting is added. Existing menu order for project commands is preserved.
- **Remove “Open selected”.** Delete the pinned button and its Auto row from `ProjectsRegionView.axaml`; the tree
  remains the star row. `ProjectExplorerViewModel.OpenSelectedCommand` stays because double-click and keyboard
  `Enter`/`Space` in the explorer use it; only the redundant button and its automation name disappear.
- **Master seed one line.** Restructure the master-seed row in `ProjectOverviewView` so the seed value has the full
  card width on its own line below the label (with the Copy button beside the header or value without constraining
  the value to a 460 px column), remove `TextWrapping="Wrap"`, use non-wrapping/ellipsis at narrow widths with the
  full seed as an explicit tooltip, and keep the Copy action. At normal window widths (1200 px default) the
  64-character hex seed renders on one line without clipping; at minimum/narrow widths it ellipsizes rather than
  wrapping. The value and `CopyMasterSeed` contract are unchanged.

## 3. Item-by-item audit resolution

| Audit item | Resolution | Primary files / tests |
| --- | --- | --- |
| File menu starts with Exit | Resolved by moving Exit registration to the end of the shell command catalog; menu preserves catalog order. | `ShellViewModel.cs`; menu/palette tests. |
| Ctrl+S focuses Overview | Resolved by outcome-aware overview navigation; save results do not navigate. | `ShellProjectOperations.cs`; saving/focus headless test. |
| Save leaves modified tab markers | Resolved at root with a shared project-document base that notifies `IsDirty` for every editor/document kind, including `Saved`; JSON no longer drops dirty notification on save. | `ProjectDocumentViewModel`, doc subclasses, tab view; multi-tab save test. |
| Remove “Open selected” button | Resolved: remove button/row; keep command for double-click/Enter/Space. | `ProjectsRegionView.axaml`; shell layout/explorer tests. |
| Welcome master seed wraps | Resolved on the actual owner, `ProjectOverviewView`; full-width non-wrapping value with ellipsis fallback and tooltip; no new Welcome field. | `ProjectOverviewView.axaml`; layout test at 1200/900. |
| Explorer all entries open by default | Resolved with explorer-scoped expanded container default; user collapse remains local. | `ProjectsRegionView.axaml`; headless expansion test. |
| Explorer icons only Overview/Data | Resolved with descriptor/root icon keys, vendored Phosphor glyphs/provenance, shared node/tab icon mapping; every shipped node/tab has a resolved glyph. | `IconKeys`, `Icons.axaml`, `IconsProvenance.md`, providers/descriptor/docs; `IconAssetTests`. |
| Tab drag reorder | Resolved with pointer-driven internal reorder, insertion marker, `MoveToInsertion`, cancel rules; drag-out and keyboard reordering explicitly deferred and recorded in the interaction contract. | `DocumentCollectionViewModel`, `DocumentsRegionView`; drag tests. |
| Palette category prefixes + descriptions | Resolved with required `PaletteLabel`/`Description` on every command, explicit canonical prefix set including `Exit:`, allowed-prefix validation, descriptor descriptions; palette search/order updated. | `ShellCommand`, `CommandCatalog`, registrars, palette VM/view; command tests. |
| Theme toggle command | Resolved with two palette commands (light/dark toggle respecting System via `IThemeApplier.ResolveEffectiveTheme`, high-contrast toggle preserving theme), persisted via settings; palette-only, no gesture. | `IThemeApplier`, `AvaloniaThemeApplier`, `ThemeToggle`, `ShellViewModel`; theme toggle tests. |
| Missing tooltips across UI | **First slice resolved; domain detail text deferred:** shared empty-guarded `HelpText -> ToolTip.Tip` bridge and mandated help text on shell/overlays/documents/settings/explorer/tabs/console/validation/shared editor framework chrome; domain editor detail fields follow after Packages B and C using the same bridge. | `NonEmptyHelpTextConverter`, `ShellStyles`/style include, menus, first-slice views, metadata; tooltip coverage tests. |
| Inspector lacks value/help | Resolved by composing selected explorer-node help (label, description, open hint) with the existing document inspector. | `InspectorPanelViewModel`, `InspectorPanelView`, shell/explorer providers; inspector tests. |
| List context menus | Resolved with shared `EditableListContextMenu` + `EditableListAction { Id, Label, Command, RequiresSelection, HelpText }`, per-list action properties (including two-list detail VMs), empty-space selection-dependent disabling, canonical order coordinated with Package B; removed KMC auto-fill list excluded. | `EditableListContextMenu`, list action properties on list VMs/views; context-menu tests. |
| JSON syntax highlighting | Resolved with first-party tokenizer + `SelectableTextBlock` inline runs using existing theme roles, plus spec-23A search (next/previous/highlight) and save-a-copy via `IStorageService`; explicit Auto scrollbars, copy/selection/scroll gutter preserved; no spec change/deferral. | `JsonCodeView`/`JsonSyntaxTokenizer`/`JsonTextSearch`, `ProjectJsonViewModel`, `ProjectJsonView`; tokenizer/search/save/render tests, updated scroll-gutter test. |
| Toast notifications not noticed | Finding: service/host exist but no production producer, so no toast ever displays. Fixed with shared `ShellFailureReporter` emitting console + notification on startup/open/save/reload/recovery, **new-project create**, **session restore missing/open/recover/activate**, and exit save/close failures; no visual/auto-dismiss redesign. | `ShellFailureReporter`, `ShellViewModel`, `ShellProjectOperations`, `ShellLifecycleCoordinator`, DI; notification tests. |

## 4. Files and documentation expected in implementation

Key implementation paths (new files noted as new):

- **Shell/lifecycle:** `Shell/ShellViewModel.cs`, `Shell/ShellViewModel.Layout.cs` (only if command wiring needs),
  `Shell/ShellProjectOperations.cs`, `Shell/ShellLifecycleCoordinator.cs`; new `Shell/InspectorPanelViewModel.cs`,
  `Shell/InspectorHelpViewModel.cs` (or equivalent records), `Shell/ShellFailureReporter.cs`;
  `Composition/AppServiceRegistration.cs` (DI passes `IThemeApplier`, `INotificationService`, and the JSON
  `IStorageService` seam).
- **Documents/commands:** `Documents/DocumentViewModel.cs`; new `Documents/Project/ProjectDocumentViewModel.cs`;
  `Documents/Project/ProjectOverviewViewModel.cs`, `ProjectJsonViewModel.cs`, new `JsonTextSearch.cs`;
  `Navigation/ProjectNavigationTargetProvider.cs` (storage seam for JSON save-a-copy);
  `Editors/ModelEditorDocumentViewModel.cs` and derived document types; `Commands/ShellCommand.cs`,
  `ICommandCatalog.cs`, `CommandCatalog.cs`, `CommandPaletteViewModel.cs`, `ShellMenuFactory.cs`,
  `MenuItemViewModel.cs`; `Shell/ShellEditCommands.cs`, `Editors/Navigation/ModelEditorCommandRegistrar.cs`;
  `Views/Shell/MenuBuilder.cs`; `Views/Commands/CommandPaletteView.axaml`.
- **Explorer/inspector icons/help:** `Navigation/ExplorerNode.cs`, `Navigation/ProjectExplorerNodeProvider.cs`,
  `Editors/Navigation/ModelEditorExplorerNodeProvider.cs`, `Navigation/ProjectExplorerViewModel.cs`,
  `Icons/IconKeys.cs`, `Views/Icons/Icons.axaml`, `Views/Icons/IconsProvenance.md`;
  `Views/Documents/Project/ProjectOverviewView.axaml`; `Views/Shell/ProjectsRegionView.axaml`,
  `Views/Shell/InspectorRegionView.axaml`; new `Views/Shell/InspectorPanelView.axaml(.cs)`.
- **Tabs/theme/notifications:** `Documents/DocumentCollectionViewModel.cs`, `Views/Shell/DocumentsRegionView.axaml`
  and `.axaml.cs`; `Settings/IThemeApplier.cs`, new `Settings/ThemeToggle.cs`,
  `Views/Theming/AvaloniaThemeApplier.cs`; `Views/Notifications/NotificationHostView.axaml` only for help text if
  needed.
- **Tooltips/context menus/JSON:** `Views/Styles/ShellStyles.axaml` (or a new help-tooltip style include merged by
  `App.axaml`), new `Views/Styles/NonEmptyHelpTextConverter.cs` (or converter under `Platform/`/shared style),
  first-slice shell/shared view XAML help-text attributes; new
  `Editors/EditableListContextMenu.cs`, `ViewModels/Editors/EditableListAction.cs`, and per-list action properties
  on the list view models; list views attach the context menu to each list with its own `Actions` binding; new
  `Views/Documents/Project/JsonCodeView.cs`, `JsonSyntaxTokenizer.cs`, and `ProjectJsonView.axaml(.cs)`.

Documentation updates in the same change:

- [`ui-architecture.md`](../development/ui-architecture.md): command presentation metadata and tooltip source,
  `ProjectDocumentViewModel` dirty-tracking base and outcome-aware save navigation (only create/open/reload/recover
  activate Overview), JSON code view/tokenizer/search/save-a-copy and `IStorageService` seam, shared
  `ShellFailureReporter` notification producers (including create/restore/startup), inspector panel composition,
  empty-guarded tooltip bridge, editable-list action contract (per-list action properties, metadata, canonical
  order, Package B boundary), theme toggle seam, and the deferred domain-detail tooltip follow-up.
- [`ui-interaction-contract.md`](../development/ui-interaction-contract.md): pointer-driven tab reorder start/
  threshold/cancel rules, no tab drag-out, pointer-only reorder deferral of keyboard parity, explorer
  expansion/local state, right-click list selection semantics (preserve/replace/empty-space disabling of
  selection-dependent actions), and that tooltips add no focus/Enter/Escape changes.
- [`ui-visual-contract.md`](../development/ui-visual-contract.md): new icon mapping table rows and provenance
  expectations, JSON token/search-highlight role mapping and Auto-scrollbar no-wrap presentation, tab insertion
  marker using `FocusBrush`, inspector help section using existing roles, tooltip bridge with empty/null guard,
  and the **master-seed trimming exception**: §4's “trimming behaviour is unchanged” wording is updated to record
  the master seed's single-line ellipsis at narrow widths with full-value tooltip; no token/typography changes.
- No ADR and no specification change are required: the design implements spec 23A's JSON search/copy/save-a-copy
  contract rather than deferring it, and the decisions are internal, reversible UI/contract choices rather than a
  hard-to-reverse data, storage, workflow, or dependency decision.

## 5. Acceptance evidence and tests

Named tests (new or changed; each new guard must fail before its implementation):

| Behaviour | Test / seam |
| --- | --- |
| File menu ends with Exit; every catalog command has non-blank `PaletteLabel` with a prefix from the canonical set (including `Exit:`) and non-blank `Description`; palette searches descriptions and displays prefixed labels; model-editor commands use `Edit: <Title>` | `CommandCatalogTests` (updated/new cases; allowed-prefix set asserted, not only `": "`) |
| Ctrl+S/Save As keep the active document and focused control; no Overview document is opened/activated | new `ShellSavingTests` (headless, real shell/session, catalog command and key gesture) |
| Editing marks Overview, JSON, and multiple model-editor tabs dirty; save clears every tab's `IsDirty` and realized `*` marker; undo/redo follow | `ShellLifecycleTests` extended and/or new multi-tab test in `ShellSavingTests` (real headless tab strip) |
| Theme toggle Light/Dark including System resolution, high-contrast toggle preserving theme, settings persistence, and catalog labels/descriptions | new `ThemeToggleTests` plus `CommandCatalogTests` |
| No “Open selected” button; explorer tree fills star row; command still works by double-click/Enter/Space | `ShellLayoutTests` updated, `ProjectExplorerTests` updated |
| Master seed renders on one line at 1200 px default width, ellipsizes (not wraps) at narrow width, Copy still works, tooltip carries full value | new `ProjectOverviewLayoutTests` (headless realized measure) |
| Every explorer node has a known icon key and non-empty help text; all nodes are expanded by default and user collapse persists; every node/tab realizes its mapped glyph (including new provenance checksums) | `ProjectExplorerTests` updated/expanded, `IconAssetTests` updated, `AccessibilityTests` updated |
| Pointer drag reorders tabs, click does not reorder, drop outside/Escape/capture loss cancels, active document stays the dragged document; insertion math clamps edges | new `DocumentTabDragTests` (headless pointer events) + `DocumentCollectionTests` `MoveToInsertion` cases |
| Selecting an explorer node updates inspector help without opening a document; document contributor and explorer help coexist; empty state remains; all shipped nodes have descriptions | new `InspectorHelpTests` (view-model and headless) + `ProjectExplorerTests` |
| Shared tooltip bridge maps non-empty `AutomationProperties.HelpText` to `ToolTip.Tip` (trimmed), explicit full-value overrides win, dynamic updates follow; null/empty/whitespace HelpText produces no tooltip including the `MatrixControl` cleared-cell case; first-slice shell/overlay/document/settings/explorer/tabs/console/validation/shared-editor-chrome controls have non-empty help text; domain detail views are outside this slice | new `ToolTipContractTests` (headless realized + static markup coverage limited to first-slice views) |
| Editable list action metadata (`Id`, `Label`, `Command`, `RequiresSelection`, non-empty `HelpText`) is complete; per-list action properties give distinct source/member lists for `ParticleSetDetailViewModel` and `StateChangeGroupDetailViewModel`; right-click selects the clicked row (preserving selected multi-row target, replacing unselected) and empty-space right-click leaves selection untouched while disabling every `RequiresSelection` action even when a row remains selected and keeping Add-type actions available per `CanExecute`; menus open on their own `Actions` binding, show accessible help text, disable in read-only state, and are attached to every scoped list surface | new `EditableListContextMenuTests` (VM contract for every list including both two-list details + headless menu/right-click/empty-space tests) |
| JSON view tokenizes property names/strings/numbers/literals/punctuation including escapes and malformed/unterminated/trailing input without throwing and preserves text exactly; renders token roles in light/dark/high contrast; updates on text change; search yields ordinal-ignore-case matches, next/previous/clear updates match summary and highlights/scrolls current match; Copy JSON writes clipboard; Save a copy writes the exact canonical text through `IStorageService`, cancel is a no-op, and write errors surface inline; explicit Auto scrollbars expose both horizontal/vertical extent and keep the scroll gutter | new `JsonSyntaxHighlightTests`, new `JsonSearchAndSaveCopyTests`; `ScrollGutterTests` updated for the new view |
| Project failure (including missing `--project` startup), **new-project create failure**, and **session-restore missing/failed-open/failed-recover/failed-activate paths** each write a console entry and one notification (restore still shows its error dialog and reports each failed/missing path once); host renders notifications with close button and stays passive; severity mapping; successful operations do not toast | new `ShellNotificationTests` (startup, create, restore, save/close cases) and `WorkspaceRenderTests` updated |
| Screenshots affected by expanded explorer/icons/inspector/JSON are regenerated and compared on Linux (light/dark/high contrast, project/palette/cheat sheet/settings as affected) | `ScreenshotTests`, `ModelEditorScreenshotTests`, `EnergyEditorScreenshotTests`, `TransitionScreenshotTests`, `IconAssetTests` |
| Manual platform checks: Windows/macOS pointer tab drag, tooltip hover and dismissal, notification placement/focus | recorded platform evidence; not a PR gate |

## 6. Coordination, conflicts, and risks

### 6.1 Package B and C coordination

- **Shared contract with Package B:** `EditableListAction { Id, Label, Command, RequiresSelection, HelpText }` and
  the per-list action properties (`TableActions`, `ListActions`, `OffsetListActions`, `SourceListActions`,
  `MemberListActions`, `PositionListActions`, `PointListActions`) are the list-surface contract; Package B owns the
  visible editor action-button set/placement and must publish its changes through the same per-list action
  properties, canonical order, labels, ids, and help text. Package A does not change button placement or cleanup
  layout. The likely shared files are `Editors/ModelEditorDocumentView.axaml`, `Editors/ModelEditorViewModel.cs`,
  the nested editable-list detail view models/views (`ParticleSet`, `StateChangeGroup`, `TransitionChain`,
  `KineticTransition`, `EnergyFilterTable`, `ClusterDetail`), `Editors/Lattice/Doping*`,
  `Editors/Transitions/Kmc/*`, and shared tests `EditorCardLayoutTests`, `EditorAccessibilityTests`,
  `EditorKeyboardTests`, `DopingLayoutTests`, `KineticTransitionEditorTests`, and `LatticeAccessibilityTests`.
  Package A's tooltip first slice touches only `ModelEditorDocumentView`, `ModelTableSurface`, `MatrixControl`,
  `ReferencePicker`, and `EnergyFilterTableView` shared chrome; it does not add help text to controls B removes
  (bulk charge bar, search boxes, KMC auto-fill/use-site, MMC notice), and B retains/updates A's `HelpText`/action
  lists when it edits those surfaces. Recommend landing A's shared mechanism first (or rebasing A over B) and
  resolving conflicts by keeping both the per-list action contract and B's button layout.
- **Shared contract with Package C:** A adds no `Mocassin.*` token values, typography values, contrast pairs, or
  heading/clipping fixes. A uses existing roles in the JSON view, search-match highlight, tooltip bridge, tab
  insertion marker, inspector help, and icons. Shared files likely to conflict: `Views/Styles/ShellStyles.axaml`
  (empty-guarded tooltip bridge vs C typography/style adjustments), `App.axaml` (only if the tooltip style is
  merged there), `Views/Themes/*` (A must not touch), `Views/Icons/Icons.axaml`/`IconsProvenance.md` (A owns new
  icon rows, C should not edit icon geometry), and visual baselines (`ScreenshotTests`, editor screenshot tests)
  where both change rendered pixels. Regenerate baselines only after both packages' visual changes are present, or
  accept a coordinated baseline pass. `IconAssetTests` expected-count assertions change with expanded explorer
  nodes/tabs; coordinate with C's tests that assume explorer collapse or icon counts.
- **Tooltip first-slice scope and deferred detail sweep:** the tooltip first slice is the shell, overlays/dialogs,
  Welcome/Overview/JSON, settings, notifications, console/validation, explorer, document tabs, and shared editor
  framework/chrome (`ModelEditorDocumentView`, `ModelTableSurface`, `MatrixControl`, `ReferencePicker`,
  `EnergyFilterTableView`, shared splitters, generated list-action menus). Domain editor detail views are left
  untouched so B/C can land their cleanup, contrast, and typography changes without a three-way XAML collision; a
  follow-up after B/C adds help text to those detail views through the same style bridge with no contract change.
  The first-slice static and headless guards enforce only the named first-slice surfaces.

### 6.2 Risks and owners

| Risk | Mitigation | Owner |
| --- | --- | --- |
| Vendored Phosphor glyphs need exact upstream fetch/checksums; missing icon or checksum mismatch | Fetch only from pinned commit, verify SHA-256 and provenance table, stop and report if unavailable; no drawn substitutes | Builder |
| Tooltip bridge does not realize, overrides local `ToolTip.Tip`, or shows blank tips for empty/null/whitespace `HelpText` | Non-empty converter/guard tested headless across light/dark/HC including `MatrixControl` cleared help and local override; if style binding is unsupported, replace it with one small attached helper in `Platform/` keeping the same contract/tests | Builder |
| Pointer tab drag conflicts with tab selection/close/context/middle-click or pointer capture across platforms | Tunnel handling excludes close button, movement threshold, explicit cancel paths, headless pointer tests, manual Windows/macOS check | Builder |
| Tooltip/action-list edits collide with B/C; domain detail help sweep deferred | First-slice tooltip scope only touches shared shell/editor chrome; per-list action contract published for B; land/rebase coordination and regenerate baselines after visual changes; detail-field help follows B/C | Lead/Builder/B/C |
| Dirty-marker base refactor changes document lifecycle/subscription cleanup | Base owns one subscription per document, unsubscribes on close/dispose, leak/close tests and existing editor refresh tests | Builder |
| Notification producer adds noise, blocks UI, or misses create/restore paths | Shared `ShellFailureReporter` used by all failure paths including create and restore; only failures produce notifications, console stays durable, passive host never takes focus; notification tests | Builder |
| JSON search/export adds IO/state risk or inlines performance on large projects | Uses existing `IStorageService` picker/text boundary with cancel/error handling; pure text search (not JSON parsing); coalesce tokens, rebuild once per text change, keep `SelectableTextBlock` simple; ceria fixture test and no project write/parse-back | Builder |
| Expanded explorer + icons changes existing visual/icon/count assertions | Update named tests and regenerate affected baselines; assert collapse persistence and Missing-marker absence | Builder |

## 7. Review answers incorporated; no open questions

The design-review answers are incorporated as settled decisions:

- Tooltip scope is the shell/shared-framework first slice above; domain editor detail-field help text is explicitly
  deferred until after Packages B and C and uses the same bridge. **Resolved.**
- Theme commands are palette-only (`MenuKind = null`, no gesture), matching the audit wording. **Resolved.**
- `System` theme toggling resolves the effective variant through `IThemeApplier.ResolveEffectiveTheme` in Views.
  **Resolved.**
- Right-click multi-selection preserves an already-selected row's multi-selection and replaces the selection when
  clicking an unselected row; empty-space right-click leaves selection untouched and disables
  `RequiresSelection` actions using the action metadata. **Resolved.**
- Tab reorder is pointer-only; keyboard reorder and drag-out are recorded deferrals in the interaction contract.
  **Resolved.**
- The Project JSON view implements spec 23A's search, copy, and save-a-copy contract with syntax highlighting;
  no spec change or deferral is needed. **Resolved.**
- Create and restore failure paths use the shared console+toast reporter as well as their existing dialogs.
  **Resolved.**

No open questions remain for the design reviewer. Deferred follow-ups recorded for later changes are: domain
editor detail-field help text after Packages B/C; keyboard tab reorder; tab drag-out; tab overflow scrolling;
notification auto-dismiss/severity icons.
