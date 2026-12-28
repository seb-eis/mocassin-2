# UI Interaction Contract

This page is the normative home for how the desktop shell lays out its panels and how focus, `Enter`, and
`Escape` behave in the shell, its overlays, and its dialogs. The project split and composition rules are in
[UI architecture](ui-architecture.md); this page covers behaviour at the keyboard and window edge.

It applies to `Mocassin.App.Views` and the view models those views bind to, and to every editor added in
the model-editor specifications. A view that cannot follow a rule must say why in its specification and add a
test for the exception.

## 1. Framework baseline

The shell targets Avalonia 12.1.6. The rules below rely on the behaviour of that version:

- `Button.IsDefault` and `Button.IsCancel` register a `KeyDown` handler on the button's **visual root**
  (`Button.RootDefaultKeyDown` / `RootCancelKeyDown`). They fire on `Enter`/`Escape` whenever the button is
  effectively visible and enabled, regardless of which control currently has focus. Default and cancel buttons
  are therefore scoped to the top-level window, not to a panel or dialog subtree.
- `TextBox` consumes `Enter` only when `AcceptsReturn` is `true`, and it consumes `Ctrl+Enter` the same way
  because its `Key.Enter` branch does not inspect modifiers. A single-line field lets `Enter` bubble to the
  default action; a multiline field must have `Ctrl+Enter` intercepted before the text box sees it.
- Popups and flyouts are separate top-levels. They receive `Escape` before the owner window and dismiss
  themselves, so the window must not pre-empt them with a tunnel handler.
- `GridSplitter` is focusable through the Fluent theme, supports arrow-key resizing, and converts every star
  track to a pixel-valued star while dragging. Proportions must therefore be re-normalised and persisted by
  the shell rather than read back from the grid.

Consequences:

- At most one overlay may expose default or cancel buttons at a time, because all overlays live in the same
  window.
- `Escape` routing must be decided after focused controls and open popups have had a chance to handle it.
- A proportional layout needs an explicit fractions model; the splitter's own pixel edits are not durable.

## 2. Layers and modality

The shell window is a stack of layers. Only the topmost open layer is interactive.

```mermaid
flowchart TB
  D["3 Dialog (DialogHost)"]
  S["2 Settings"]
  O["1 Command palette / shortcut cheat sheet"]
  H["0 Shell workspace"]
  N["Notifications (not a layer)"]
  D --> S --> O --> H
  N -. "passive, never focused" .-> D
```

| Layer | Open state | Initial focus | Participates in `Escape` | Default action |
| --- | --- | --- | --- | --- |
| 0 Shell workspace | always | application default | no | none |
| 1 Command palette | `ShellViewModel.IsPaletteOpen` | search box | yes | execute selection |
| 1 Shortcut cheat sheet | `ShellViewModel.IsCheatSheetOpen` | Close button | yes | Close |
| 2 Settings | `SettingsViewModel.IsOpen` | first editable field (Theme) | yes | Save |
| 3 Dialog | `DialogHost` has a current dialog | view-declared target | yes, if dismissible | the view's `IsDefault` button |
| — Notifications | any | never | no | explicit Close button only |

Rules:

1. **One interactive layer.** When a layer opens, the shell workspace, the notification host, and every other
   overlay are set `IsEnabled="false"`. Closing the layer re-enables them. Disabling is what keeps Tab inside
   the top layer and prevents a lower layer's default or cancel button from firing; no custom focus trap is
   needed. This is a modality state, not a theme change: no colour, font, density, or motion resource is
   modified.
2. **Command gestures are modal.** While any layer is open, the shell command catalog's key gestures are
   inert. Typing, Tab, arrow keys, `Enter`, and `Escape` keep working inside the layer. A command that needs
   to run from an overlay must be exposed as an overlay-local control, not as a shell gesture.
3. **Palette and cheat sheet are exclusive.** Opening one closes the other. Opening settings closes both.
   A dialog may open above any layer; it disables that layer and restores it on close.
4. **Notifications are passive.** They are not a layer, never take focus, never handle `Escape` or `Enter`,
   and are disabled while a layer is open. They close only through their own button.
5. **No overlapping default buttons.** Because a dialog can appear asynchronously over settings, the settings
   layer is disabled while the dialog is open; its `IsDefault`/`IsCancel` buttons are therefore inert until
   the dialog closes.

## 3. Focus lifecycle

### 3.1 Opening

Before a layer becomes visible, the shell captures `FocusManager.GetFocusedElement()`. After layout, it moves
focus to the layer's initial target:

| Surface | Initial focus |
| --- | --- |
| Command palette | `SearchBox`; existing query selected so the first keystroke replaces it |
| Shortcut cheat sheet | Close button |
| Settings | Theme combo box, the first editable control; never Save |
| Confirmation dialog | Cancel button, declared explicitly |
| Choice dialog | the choice list |
| Text prompt dialog | the text box |
| Error dialog | Close button |
| Progress dialog | the dialog container, so `Enter` cannot trigger Cancel |
| Crash dialog | the first recovery action, else the first focusable control |
| Notification host | none |

The focus move is posted to the UI thread and re-checks that the layer is still open. Removing every overlay's
own "focus when visible" side effect is part of the fix; a visibility binding on a child control does not change
when an ancestor becomes hidden, so such handlers cannot be the primary mechanism.

Dialogs declare their target with an attached `DialogFocus.InitialFocus` marker. `True` on a control selects
that control; `Container` on the dialog root selects the host container. `DialogHost` focuses the first marked
target, else the first focusable descendant, else the dialog container. The container is normally only a
fallback and must not be the initial focus while an actionable control exists; the progress dialog uses
`Container` deliberately because it has no dismiss action.

### 3.2 Closing

On close, focus returns to the captured element when it is still attached, visible, and enabled. The fallback
order is:

1. the element that was focused before the layer opened;
2. the active document tab strip (`Document tabs`);
3. the main menu.

Closing a layer must not leave focus on a hidden element, on the layer root, or on nothing. The captured
element is restored **after** the layer below is re-enabled, so a control inside the disabled subtree becomes
focusable again first.

### 3.3 Asynchronous dialogs

`DialogHost` raises an open notification after it has captured the previous focus and before it posts the
initial focus. It raises the close notification before restoring focus. The window uses those notifications to
disable and re-enable the layer underneath. A dialog that appears while settings is open must not steal or
lose the settings draft.

## 4. Escape

`Escape` is routed by one window-level handler in the **bubble** phase when the event is not already handled.
The bubble phase lets an open combo box, menu, or flyout close itself first. A layer may keep its own local
handler in front of the window router (the dialog host does), but a window-level tunnel handler must not
pre-empt popups.

Priority, highest first:

1. **Dialog.** If the dialog can cancel, cancel it. If it cannot (progress, crash), consume `Escape` and do not
   fall through. A progress operation is cancelled through its explicit Cancel button, not by dismissing the
   dialog; a crash dialog has no dismiss path.
2. **Settings.** Cancel the dialog. Unapplied edits are discarded exactly as if Cancel had been clicked; the
   dialog persists nothing until Save, and the visible Cancel button is the explicit equivalent.
3. **Command palette.** Close it. No command executes.
4. **Shortcut cheat sheet.** Close it.
5. **No layer.** Do nothing and leave the event unhandled.

`Escape` never clears a text field, never reverts an applied project edit, and never dismisses a notification.
`Escape` is consumed by the layer it closes, so one key press closes exactly one layer.

## 5. Enter

### 5.1 Principle

`Enter` activates the focused control's own action first. If the focused control does not consume it, the
topmost layer's default action runs. A layer may have at most one `IsDefault` button and at most one
`IsCancel` button. The safe action must be the initial focus, not necessarily the default button.

### 5.2 Mapping by control class

| Focused control | Plain `Enter` | `Ctrl+Enter` |
| --- | --- | --- |
| Button | click that button | same as `Enter` |
| Dialog with a default button, focus elsewhere | run the default action | same as `Enter` |
| Single-line `TextBox` | commit the field when it defines a commit action; otherwise run the layer's default action | same as `Enter` |
| Multiline `TextBox` (`AcceptsReturn="True"`) | insert a newline | commit the editor (see 5.3) |
| Read-only `TextBox` | no state change | no state change |
| Closed `ComboBox` | open the list | open the list |
| Open `ComboBox` | commit the highlighted item and close the list | commit the highlighted item |
| `ListBox`/`TreeView` with a selection | activate the selected item (open, navigate, or run its command) | same as `Enter` |
| `ListBox`/`TreeView` with no selection | no-op | no-op |
| Menu | activate the highlighted menu item | no-op |
| `TabControl` | no-op; selection is arrow/click driven | no-op |
| `CheckBox`/`RadioButton` | toggle the control (the `Button` base class handles `Enter`) | same as `Enter` |
| `Slider` | no value change; arrows adjust | no-op |
| `GridSplitter` | toggle focus engagement where XY navigation is enabled | no-op |
| Notification host | never focused | — |

Mapping rules:

- **Command palette.** `Enter` executes the selected command and closes the palette. With no results it is a
  no-op and the palette stays open. The handler is on the palette root, so `Enter` works with focus in the
  search box or in the results list; arrows keep their normal behaviour.
- **Cheat sheet.** `Enter` activates Close (the only button).
- **Settings.** `Enter` activates the focused control, otherwise Save. `Enter` in a combo box opens or commits
  the list rather than saving.
- **Confirmation dialogs.** The initial focus is Cancel, so plain `Enter` cancels. Confirming a destructive or
  discarding action requires tabbing to the confirm button and pressing `Enter`; it is never the default on
  open.
- **Errors.** `Enter` and `Escape` both close the dialog.
- **Progress.** `Enter` does nothing unless focus has deliberately moved to the Cancel button; the initial
  focus is the container. `Escape` does not close the dialog.
- **Crash.** `Enter` activates the focused recovery or exit action; there is no cancel route.
- **Lists and trees.** The palette, Validation list, and explorer implement activation explicitly. The internal
  channel id and type names remain `problems`; the visible label is Validation. A new list or tree that offers a
  double-click action must offer the same action on `Enter`.

### 5.3 Multiline opt-out

A multiline editor keeps `Enter` for a newline and confirms with `Ctrl+Enter`. Because `TextBox` consumes
`Ctrl+Enter` as a newline when `AcceptsReturn="True"`, the editor must handle it in the **tunnel** phase (on
the editor or an ancestor) and mark it handled before the text box's `OnKeyDown` runs. The editor must:

- expose one commit command and route both `Ctrl+Enter` and its Save button to it;
- keep plain `Enter` inserting a newline;
- never treat a modifier-only difference as two separate code paths;
- add a headless test that asserts the newline count changes on `Enter` and the value commits on `Ctrl+Enter`.

The model editors must follow this rule from their first implementation. The shell has no editable multiline
field today (the project JSON view is read-only), so the first such editor owns the first test.

### 5.4 Controls that must not confirm on plain `Enter`

- multiline editors, including any future notes, scripts, messages, or structured-text editors;
- an open `ComboBox`, where `Enter` commits the list item;
- menus, where `Enter` activates the highlighted item;
- non-dismissible progress and crash dialogs beyond their explicit buttons;
- a focused Cancel or destructive-confirm button, where that button's own action wins instead of the layer's
  default;
- splitter focus engagement and any other control whose `Enter` action is defined by the framework.

A focused check box or radio button toggles on `Enter`; `Space` remains the conventional alternative. A focused
slider does not confirm anything and leaves `Enter` to the layer default.

## 6. Shell layout

### 6.1 Proportional model

The workspace is a three-column grid and a two-row centre:

```text
┌──────────┬─┬──────────────────────────┬─┬──────────┐
│ projects │ │ documents                │ │ inspector│
│          │ ├──────────────────────────┤ │          │
│          │ │ console                  │ │          │
└──────────┴─┴──────────────────────────┴─┴──────────┘
```

The left, centre, and right columns are star tracks. The centre column is split into star rows for documents
and console. The shell stores **fractions**, never pixels:

| Value | Meaning | Default | Minimum |
| --- | --- | --- | --- |
| `LeftFraction` | projects panel share of the workspace width | 0.20 (240 px nominal at 1200) | 160 px |
| `RightFraction` | inspector share of the workspace width | 0.22 (264 px nominal at 1200) | 160 px |
| centre share | `1 - LeftFraction - RightFraction` | remainder (696 px nominal; 684 px after two 6 px splitters) | 360 px |
| `ConsoleFraction` | console share of the documents + console height | 0.32 (256 px nominal at 800) | 80 px |
| documents share | `1 - ConsoleFraction` | remainder (544 px nominal at 800) | 200 px |

At the 900 × 600 window minimum the nominal extents are 180 px left, 198 px right, and 192 px console; the
minima above and the window minimum keep every visible region reachable.

Shell splitters are 6 logical pixels wide, matching the Fluent `GridSplitter` minimum, and live in `Auto` tracks
so they collapse when their region is hidden. The model-editor table/detail splitter is the documented 4 px
exception and matches the editor's 4 px card rhythm; it remains focusable and keyboard-resizable. A splitter
rebalances only its two adjacent star tracks; the third track keeps its fraction. Dragging left or right
therefore changes the centre share, not the opposite side panel.

The 25B2 doping document adds one horizontal splitter: a 5 px row splitter between the master-detail editor (the
upper star row) and the sequence/preview auxiliary panel (the lower star row). The two star rows default to 1:1,
and `ResizeDirection="Rows"` with `ResizeBehavior="PreviousAndNext"` rebalances only those two rows. The row
definitions carry 180 px editor and 140 px auxiliary minima, so the splitter clamps at those bounds instead of
overflowing a row. The realized gap between the master-detail bottom and auxiliary top is the 5 px splitter track
itself (root row spacing is zero so no extra spacing is added around the splitter; the 4 px top-stack gap is kept
separately). It is focusable, keyboard-resizable, and uses the same focus adorner as the column splitter.
Every other editor keeps its auxiliary panel in the top auto-sized card stack with no horizontal splitter.

### 6.2 Invariants

- The three column tracks and the two row tracks always fill the available extent. There is no unused gap; a
  fixed pixel width next to a star track is forbidden.
- Visible regions never render below their minimum. The window minimum (`900 × 600`) is at least the sum of the
  panel minima plus splitter thickness, so the minimums are reachable.
- If a window minimum is ever lowered below that sum, the side panels yield first and the centre keeps its
  minimum; no region may become negative or zero while visible.
- A hidden region has a zero-width track, a hidden splitter, and `MinWidth`/`MinHeight` zero. Its fraction is
  retained, so showing it again restores the previous share, clamped to the current window.
- Window resize needs no handler: star weights keep the ratio. The splitter's temporary pixel-valued stars are
  re-normalised at `DragCompleted`.

### 6.3 Dragging and persistence

- Fractions are recomputed once per completed drag, after the final layout pass (post the recompute to the
  dispatcher from `DragCompleted`), from the actual track sizes, and assigned to the view model. Intermediate
  drag deltas do not write settings.
- The view model clamps the value to the persisted range and raises a property change; the view then reapplies
  the star weights. This also removes the splitter's pixel-valued stars, so the next window resize scales the
  new ratio.
- Visibility toggles and drag completion share the existing debounced persistence path. The persisted layout
  is the most recent completed gesture.
- **View → Reset layout** restores the three defaults, shows all regions, writes the current defaults revision,
  and persists through the same path. It does not change the theme, density, recent files, or active console
  tab.
- The layout is application-local settings, not a `contracts/manifest.json` format and not a cross-language
  fixture.

### 6.4 Persisted fields and migration

`LayoutSettings` stores `leftFraction`, `rightFraction`, and `consoleFraction` as doubles, plus the additive
integer `defaultsRevision`. The existing `leftVisible`, `rightVisible`, `consoleVisible`, and
`activeConsoleChannel` fields are unchanged.

- **Pixel migration first.** A document without fraction fields but with the pre-fix
  `leftWidth`/`rightWidth`/`consoleHeight` values is migrated once by dividing by the 1200 × 800 design size and
  clamping to the persisted range. The console height uses the same 800 px reference; the small difference from
  the inner content height is accepted. The writer never emits the pixel fields again.
- **Then the defaults-revision migration.** `defaultsRevision` is absent as `0`; a non-integer or negative value
  is a settings warning and falls back to `0`. When the revision is below `1` and all three post-read fractions
  equal the old defaults within `1e-6` (`260/1200`, `320/1200`, `180/800`), all three are replaced with `0.20`,
  `0.22`, and `0.32`. Any fraction that differs from the old defaults is a custom layout and is preserved. The
  write stores revision `1`; a second load is idempotent. This is an additive application-local field with no
  schema bump.
- Missing, non-finite, or out-of-range values fall back to the new defaults with a settings warning. The
  defaults are the visual-refresh values (`0.20` / `0.22` / `0.32`), not the pre-fix 260 / 320 / 180 look.
- The persisted range is 0.08–0.45 for the side panels and 0.08–0.60 for the console. The runtime minima are
  enforced by the grid, not by the settings validator, because they depend on the window size.

`activeConsoleChannel` stores the tab id, `application` or `problems`. An unknown id falls back to the first
tab, and switching tabs schedules the existing debounced persist. The visible labels and tab behaviour are in
[UI visual contract §8](ui-visual-contract.md#8-console-tab-model).

### 6.5 Keyboard and accessibility

- Every splitter is focusable, has an automation name ("Resize projects panel", "Resize inspector panel",
  "Resize console"), and carries help text that names the arrow keys.
- Arrow keys resize the adjacent pair by 16 logical pixels; the framework's `KeyboardIncrement` provides the
  step. On platforms that enable XY focus for the keyboard, `Enter` first engages the splitter.
- A focused splitter shows a visible focus indicator. This is an accessibility requirement, not a restyle.
- Hiding a region from the menu keeps its splitter out of the tab order.

### 6.6 Document tab strip overflow and drag reordering

- The document tab strip is one horizontal row; tab headers never wrap. Horizontal overflow lives in a
  `ScrollViewer` with a hidden horizontal scrollbar and disabled vertical scrolling, clipped to the strip height.
- A compact left/right arrow pair on the left of the strip scrolls by one tab width and clamps at the ends. The
  pair is hidden when there is no overflow; with overflow, each button is enabled only when scrolling in that
  direction is possible and disabled at its end. The enabled state follows offset, extent, viewport, collection,
  and size changes. Changing the active tab or opening a new tab scrolls the selected tab into view.
- A left-button press on a document tab (not on its close button) records the source document and pointer origin;
  after a 4 px movement threshold the view captures the pointer and shows a 2 px insertion marker in the tab strip.
- Pointer movement computes the insertion slot from realized tab bounds adjusted by the horizontal scroll offset.
  Dragging near the left or right visible edge auto-scrolls the strip. Release inside the visible tab strip calls
  `DocumentCollectionViewModel.MoveToInsertion` and keeps the dragged document active; release outside the
  visible strip (including over the arrow buttons or below the header), `Escape`, or pointer capture loss cancels
  the drag with no ordering change. Short clicks select normally; middle-click close, `Ctrl+W`, the tab context
  menu, the close button, and the tab's `Enter` no-op rule are unchanged.
- Only internal reordering is supported. Drag-out/cross-window and keyboard tab reordering are deferred follow-ups
  recorded here; a later per-tab Move Left/Right action can reuse `MoveToInsertion`.

### 6.7 Explorer expansion and list context menus

- All collapsible explorer nodes start expanded. A user collapse writes the container's local expanded state and
  remains collapsed until the tree is rebuilt for a project switch.
- Right-clicking an editable list row selects it before the menu opens. In a multi-select table, clicking an
  already-selected row preserves the multi-selection; clicking an unselected row replaces it with that row. In a
  single-select list the clicked row becomes the selection.
- Right-clicking empty list space leaves the existing selection untouched and opens the menu with every
  `RequiresSelection` action disabled, even when a row remains selected; list-level actions such as Add remain
  available when their command allows it. Generated menu items expose their action accessible help text only; no
  tooltip is generated.

## 7. Accessibility expectations

- Every overlay root has an accessible name: "Command palette", "Keyboard shortcuts", "Settings".
- `DialogHost` exposes the active dialog's title as its accessible name, so a screen reader announces the
  dialog rather than an unnamed container.
- Every actionable control in a layer has an accessible name; icon-only buttons use
  `AutomationProperties.Name`. The document tab overflow arrows have accessible names and help text and are
  skipped by `Tab` while disabled or hidden; the `Document tabs` and `Console tabs` names and each tab's visible
  header remain unchanged.
- The initial focus target is always an actionable control (or, for progress, the named container).
- Focus is visible for every actionable keyboard-reachable control, including splitters. A non-actionable
  dialog container used as the progress fallback is exempt: it exists to keep `Enter` inert and is announced
  through the dialog title.
- Tab order is deterministic and stays inside the top layer while it is open.
- Notifications are never announced as dialogs and never take focus. A live-region announcement is a future
  accessibility enhancement, not part of this contract.
- `AutomationProperties.HelpText` is accessibility metadata only and never creates a tooltip. Tooltips are
  explicit opt-in local `ToolTip.Tip` values for special cases only: truncated or full values, or useful
  domain-specific hints not visible elsewhere. Menus, command-palette items, list boxes, large containers,
  labelled action buttons, status-bar items, explorer rows, and splitters never get generic tooltips. An absent
  or blank tip must not create a blank tooltip, and tooltips add no focus stop or `Enter`/`Escape` behaviour.
- The selected explorer node's help is non-interactive inspector content and adds no focus stop; selecting a node
  does not open or activate its document.

## 8. Rules for the model editors

An editor added later must satisfy all of the following before it is done:

1. Declare its initial focus. Use `DialogFocus.InitialFocus` for dialogs; document the target in the view.
2. Provide at most one `IsDefault` and one `IsCancel` button, and put the safe action on initial focus.
3. Choose single-line `TextBox` for one value and multiline plus `Ctrl+Enter` for text with newlines. Never
   make plain `Enter` commit a multiline field.
4. Give every list and tree with a double-click action the same action on `Enter`.
5. Register a new overlay in this layer model: capture and restore focus, route `Escape`, give it an accessible
   name, and disable the layers below it.
6. Use fractions and minima for a new resizable region; do not put a resizable panel at a fixed `Width` or
   `Height` next to a star track.
7. Add headless tests for initial focus, `Escape`, the `Enter` mapping, and focus restoration. Screenshot
   baselines are not a substitute.
8. **The selection surface is exactly one tab stop**, whatever the selection state. Row containers are not tab
   stops (`ListBoxItem.IsTabStop="False"`) and the list uses one-shot tab navigation; `Tab` from the list moves
   to the first enabled action in the shared **Add / Remove / Duplicate** action row directly under the list, then
   through the remaining enabled action buttons in order (Dopings append **Move up** / **Move down**), then to the
   detail pane's first actionable field, including immediately after `Home` or `End`. Disabled buttons are
   skipped; when no action is enabled, focus falls through to the detail. A deterministic `KeyDown` handler on
   the list/action row is the fallback when one-shot navigation does not produce that. `Enter` on a focused row
   opens or focuses the detail, double-click is the same action, `Escape` reverts an uncommitted form, `Ctrl+N`
   adds through the action row's **Add** command, `Delete` removes after confirmation (the visible **Remove**
   button uses the direct command), and `Ctrl+D` duplicates (24A framework). A read-only-by-nature master-detail
   document disables those paths through `CanAdd`/`IsReadOnlyObject`; the 25B1 default building block renders the
   same Add/Remove/Duplicate row with all three buttons disabled and `Enter` opens/focuses its read-only detail's
   first enabled link.
9. The model-editor card rhythm is 4 px: the shared document tab content host and editor vertical inset give a
   uniform 4 px outer inset, stacked cards are 4 px apart, the selection-card action row is one 4 px gap below
   the row list, and the table/detail splitter track is 4 px. The table keeps its 280 px column minimum, and the
   splitter keeps its focus and keyboard behaviour.
10. **Nested editor scopes.** A child list or matrix that owns `Escape`, `Delete`, `Ctrl+N`, or `Ctrl+D` marks
    its root with `NestedEditorScope`. The shared document view checks `args.Handled` and the event source/focus
    scope before running a document gesture, so the nested control receives the key first. Form document views
    that install no document key handler already satisfy the rule; a form that adds one must use the same guard.
    Headless tests pin `Delete`/`Ctrl+N`/`Ctrl+D` in the 25A1 filter list, the 25A2 cluster offset list, and the 25C
    transition checkbox list; the
    25A3 matrix cell editor's `Escape` case is owned inside the matrix scope. The read-only 24B matrix preview is a table
    automation object, not a tab stop; it exposes no selection, sorting, or editing. The KMC path list is a named
    surface with named Add/Insert/Remove/Derive/Refresh actions in one row directly under the list; each point
    exposes three named expression fields in a ~80 % field column and an adjacent stability/site text block (glyph
    and word, never colour alone). There is no Use-site or auto-fill control. The chain-position, KMC-chain, and
    MMC-chain pickers are direct drop-downs without search boxes. The MMC detail names the chain, both
    stable-site pickers, the reverse picker, and the read-only exchange matrices; a same-site exchange is legal
    with no notice, warning, or error. The summary and compiler-preview panel exposes named Run/Cancel actions, a
    progress indicator, status/stale text, and read-only collection/rule/diagnostic lists; project-wide counters
    are labelled as project-wide.
11. **Simulation detail (25C).** The simulation detail is one scrollable card with focusable section targets
    (`generalSection`, `commonSection`, `kmcSection`, `mmcSection`, `transitionSection`, `previewSection`, all
    `IsTabStop=False`); unknown diagnostic properties map to `generalSection`, and `transitionIds` maps to
    `transitionSection`. The instruction field is multiline: plain `Enter` inserts a newline, `Ctrl+Enter` runs
    the form Apply command through the tunnel handler, and the shared `EditorKeyGestures.ApplyOnEnter` ignores
    multiline text boxes. The transition checkbox list is a named list inside `NestedEditorScope`, so
    `Delete`/`Ctrl+N`/`Ctrl+D` stay in the list rather than removing/adding simulations; Space toggles the focused
    checkbox. Loaded duplicate references are repaired explicitly (**Remove duplicates** preserves the first
    authored order; unchecking removes all occurrences). Search appears only above 10 matching-kind transitions.
    The transition rows carry visible and accessible labels for path length, expected rules ("before conservation
    filtering"), and simulation usage. The missing-mobile notes include Problems help text and an Open Problems
    action (SIM038 and SIM039 are shown only on KMC details). Transition search remains enabled in read-only
    sessions. The preview controls are explicit Compile/Cancel/Create-job-template buttons; job counts update
    without compiling, and a model edit clears/marks the compiled result stale while metadata/save leaves it
    intact. Deleting the open simulation releases its detail and preview.
12. **Form document shape.** The stable-environment surface remains a form document: no table selection, a named
    first field, and the same `Enter`/`Escape`/focus rules at the form level. Site energies are hosted as a section
    in the 26A parameterization workspace detail (no standalone site-energy document/picker); the site-energy
    matrix's roving active cell is one tab stop and its cell editor owns `Enter`/`Escape` inside the matrix scope.
    The cluster detail's offset list is the same nested scope; its Add/Remove/Duplicate keys do not reach the parent
    cluster document. The workspace template detail's section selector is one tab stop with arrow/Enter navigation;
    the rebase dialog has initial focus Cancel, Escape cancel, Enter on the focused control, and focus restoration
    through `DialogHost`.

13. **Job-template editor (26B).** The left tree is a virtualized flat `ListBox` selection surface and the
    literal single tab stop (`IsTabStop=True`); row containers, expansion toggle buttons, and row controls are not
    tab stops/focusable. Row accessible names/help (kind, parent path, depth, expanded/collapsed state) are set on
    the `ListBoxItem` row. Tree-scoped keys apply only when focus is within the tree (or a nested list owns its own
    keys through `NestedEditorScope`): `Left`/`Right` collapse/expand, `Up`/`Down`/`Home`/`End` move, tree/row
    `Enter` focuses the detail's first field, `Ctrl+N` runs the contextual Add, `Delete` requests removal, and
    `Ctrl+D` duplicates. Outside the tree, focused controls retain native behavior: `TextBox` caret movement/
    `Left`/`Right`/`Home`/`End`/`Delete` editing and `Ctrl+N`/`Ctrl+D` do not trigger tree actions; buttons, check
    boxes, combo boxes, lists, and preview diagnostics receive their own activation; multiline plain `Enter`
    inserts a newline and does not submit; `Ctrl+Enter` applies the active form; `Escape` cancels a pending removal
    or reverts a staged detail.
    The contextual action row order is Add/Remove/Duplicate/Move up/Move down; the tree and row buttons use the
    same `EditableListAction` descriptors. Collection/configuration details are staged forms with Apply/Revert at
    top and bottom; `Instruction` is multiline and plain Enter inserts a newline without submitting while
    `Ctrl+Enter` applies the active form; `NestedEditorScope` guards the nested doping and optimizer lists
    (`Delete`/`Ctrl+N`/`Ctrl+D`/`Ctrl+Enter`/`Escape` stay in the nested scope and do not reach the document
    handler, and the MMC optimizer note disables Add). Navigation and
    Problems activation deliver real focus to the mapped named/tagged control or first actionable detail field.
    Recovery mode stages into an overlay and one Apply recovery commits; compile/preview are disabled in recovery;
    New template/Duplicate commands are disabled in recovery; duplicate IDs/null job-template entries make
    recovery view-only with the blocker named; a foreign edit/undo/redo/`Replaced` document discards a staged
    overlay with a message; new forms close and reset on Revert. `Home`/`End` move tree selection, and `Escape`
    cancels a pending removal or reverts a staged detail. Dirty open forms mark a conflict on a foreign change to
    the open node; clean forms reload. `jobTemplate/Guid.Empty` opens the document without a node selection. The
    **Build this template** button invokes the registered `IBuildTemplateShortcut.RequestAsync(selectedTemplateId)`
    (26C `BuildTemplateShortcut`); it is enabled after a successful preview and opens the Build workspace. The
    real shortcut selects a referencing default/first canonical template or opens the prefilled new-template form
    without mutation.
    `project/{projectId}/jobTemplates` (`JOB020`) routes to this editor without a duplicate `project` provider.
    No generic tooltips are attached; full seed-fingerprint/path values may use the explicit value tooltip.

14. **Build workspace (26C).** The build-template table is one tab stop (`Package jobs` is also one tab stop for
    keyboard scrolling), with row containers non-tab-stops, row Enter focusing the first visible template field,
    and `Ctrl+N`/`Ctrl+D`/`Delete` scoped to the table; Remove opens the shared pending-removal card and `Escape`
    cancels it. The section selector `Build sections` is one tab stop; `Left`/`Up`, `Right`/`Down`, `Home`/`End`
    change the selected section, `Enter` focuses the first actionable control in the visible section, and the
    three section hosts switch by `IsVisible`. The toolbar New template/Compile model, form Apply/Revert and
    recovery Apply/Discard/Remove actions use their accessible names and HelpText; every visible control in all
    three sections has a non-blank accessible name and help text, with no generic tooltip (only explicit
    full-value tooltips on long job cells/paths). `Ctrl+Enter` applies a focused detail form and `Escape` reverts a
    clean staged form or cancels pending removal. Build/preflight progress, stage status/detail/elapsed, log rows
    (read-only, bounded, one tab stop), result outcome/verification, and the job-table pager (Previous/Next named
    and enabled only within page bounds) are text-bearing, not colour-only. Deploy overwrite and clear-history use
    the shared confirmation dialog with initial focus Cancel and Escape cancel; deploy/helper outputs and the
    target/package source are announced with text. Navigation delivers focus to the mapped fields/sections;
    `buildTemplate/Guid.Empty` opens the document without a selection and focuses the list/status. Narrow widths
    wrap the form/action rows and preserve the 4 px card/splitter rhythm and scroll gutters. Read-only, recovery,
    model-changed, and model-changed-during-build banners announce text. The six screenshot baselines are
    `build-workspace-light/dark/highcontrast/narrow-light`, `build-result-jobtable-light`, and
    `build-recovery-light`.

## 9. Verification

| Behaviour | Test tier |
| --- | --- |
| Splitter fractions, minima, hidden restore, resize ratio | PR-fast headless |
| Legacy settings migration and validator clamps | PR-fast unit |
| Palette/cheat sheet/settings initial focus, `Escape`, restore | PR-fast headless |
| Dialog initial focus, `Escape`, `Enter`, progress opt-out | PR-fast headless |
| List/tree `Enter` activation, single-line commit, multiline opt-out when the first multiline editor lands | PR-fast headless |
| Editor selection surface is one tab stop; `Home`/`End` + `Tab` reaches each enabled action in the Add/Remove/Duplicate row then the detail; row activation | PR-fast headless |
| Site-energy matrix is one tab stop; `Enter`/`F2`/`Escape`, arrows, copy/paste, and cell focus | PR-fast headless |
| Lattice tables are one tab stop; the read-only building-block `Enter` focuses its first enabled link; exchange raw-id pickers focus by diagnostic property | PR-fast headless |
| Doping editor is above a 1:1 auxiliary row with a named, focusable row splitter; realized master/auxiliary gap is the 5 px track, both regions drag- and keyboard-resize, clamp at the row minima, collapse when absent, and scroll with a gutter; two-column preview controls/results stay contained at narrow widths | PR-fast headless |
| Splitter names, roles, focus indicator, and the 4 px model-editor splitter | PR-fast headless |
| Shell appearance after the layout change | PR-medium screenshot baselines |

Manual checks that remain: a screen reader pass on the overlays, 125 % and 150 % display scaling, and one
Windows and one macOS keyboard pass. They are recorded as platform evidence when run, not as a PR gate.


## Viewer interactions (spec 27)

- The viewer control is one focus stop. Left drag past 4 px orbits; a click without drag picks; middle/right drag
  pans; the wheel zooms only while over the viewport and marks the pointer-wheel event handled — at a zoom limit
  it leaves the event unhandled so a surrounding scroll viewer can scroll. `Ctrl+click` toggles multi-selection;
  double-click frames the selection/hit object (or frames the scene when nothing is selected). Wheel,
  double-click, and touch paths are exercised through real headless routed events in
  `ViewerInteractionContractTests`.
- Reset/frame/orientation camera changes interpolate over roughly 150 ms when motion is allowed; direct
  orbit/pan/zoom gestures apply immediately. Reduce-motion (and very large scenes) disables camera animation.
- Keyboard when the viewer (not a text field) has focus: unmodified arrows orbit, `+`/`-` zoom, `R` resets to the
  framed camera, `F` frames the selection or all, `Shift+F` frames all; `Escape` is not consumed. Shell/editor
  gestures with modifiers (`Ctrl+R`, `F5`, `F1`, `Alt+Left/Right`, `Ctrl+Tab`, `Ctrl+W`, `Ctrl+1..9`, palette and
  dialog gestures) retain their owners.
- Touch: one-finger drag orbits, two-finger drag pans, pinch zooms; touch picks only when movement remains below the
  4 px threshold. Embedded previews use the same controller with compact framing and orientation presets.
- Full-viewer selection navigates to the owning editor and publishes to the inspector; embedded preview clicks
  sync local rows only and do not navigate tabs (including Sites candidate orbit/whole-structure rows, KMC path
  rows, cluster offset rows, and shell filter rows). "Open in 3D viewer" opens the full viewer with the object
  selected; stale/deleted tags drop selection with an Application-console notice. Unknown tag domains are
  inspector-only and never throw.
- On macOS the status/help text identifies normal "2D projection (software renderer)" mode. On Windows/Linux an
  unexpected fallback shows the diagnostic banner with an **Open diagnostics** action; embedded previews show a
  compact inline status/help text. First Vulkan context loss follows the session's single device-pool recreation
  path, and a second failure releases the failed lease and acquires the software fallback.
