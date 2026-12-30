# Workspace, Tabs, and Commands

The shell is a fixed, resizable workspace rather than a docking system.

## Regions

| Region | Contents |
| --- | --- |
| Projects | Project switcher and project-level explorer. |
| Documents | Tab strip and the active document. |
| Inspector | Help for the selected explorer item, the active document summary, or a neutral empty state. |
| Console | Fixed **Console** and **Validation** tabs; the Console tab has severity/text filtering and clear, and Validation shows the active project diagnostics. |
| Status bar | Active document, project/path/lock and dirty state, validation status, autosave status, appearance, version, and progress. |

`Alt+1`, `Alt+2`, and `Alt+0` toggle Projects, Inspector, and Console. The workspace stores panel **fractions**
rather than pixels, so a splitter drag rebalances only its two adjacent regions, a window resize keeps the ratio,
and a restart restores the most recent completed gesture. The default shares are 20 % projects, 22 % inspector,
and 32 % console. The console and inspector regions are collapsible; a hidden region keeps its fraction.
Splitters are keyboard reachable and resize by 16 logical pixels with the arrow keys. **View → Reset Layout**
restores the default shares and shows all regions without changing the theme, density, recent files, or active
console tab. The full layout and focus rules are in the
[UI interaction contract](https://github.com/seb-eis/mocassin-2/blob/main/dev/docs/development/ui-interaction-contract.md).

## Documents and tabs

A document has a stable key `(Kind, ProjectScopeId)`. The scope is the project id, so two open projects can each
have an Overview or Project JSON tab.

- Opening an existing key activates its tab instead of creating a duplicate.
- The welcome tab closes when the first real document opens.
- A tab has a title, a path tooltip, a dirty `*` marker, a close button, a context menu, and keyboard access.
- Tabs stay on one horizontal row. When open tabs exceed the strip width, compact left/right arrow buttons appear
  at the left of the strip; they scroll by a tab width and disable at the ends. With no overflow the arrows are
  hidden. Opening or activating a tab scrolls it into view.
- The window title and the project switcher also mark the active project with `*` while it has unsaved changes.
- `Ctrl+W` closes the active document; `Ctrl+Tab`/`Ctrl+Shift+Tab` move to the next/previous tab.
- `Ctrl+1`–`Ctrl+9` activate a tab by position.
- Middle-click closes a tab.

- Drag a tab horizontally to reorder it inside the strip; dragging near an edge scrolls the strip, a short click
  still selects, and Escape or releasing outside the visible strip cancels the reorder. Keyboard tab reordering
  and dragging a tab out of the strip are deferred.

## Project explorer and switcher

The switcher lists open projects with their path, lock state, dirty marker, and last active document. Activating
a project restores its last active document. A read-only project also shows a banner above the workspace. All
collapsible explorer nodes start expanded, and every node carries its mapped icon and inspector help text. Selecting
a node updates the inspector without opening its document; Enter or double-click opens it. The explorer exposes
these roots:

- **Overview** — editable project name, description, author, and notes through the shared edit pipeline, plus
  project identity, seed, schema/symmetry information, file path, lock state, validation banner, and the explicit
  statistics panel.
- **Data (JSON)** — the canonical indented project JSON, read-only, with syntax highlighting, search
  (next/previous/clear), copy, and save-a-copy; it refreshes after a content change and does not reload on a
  save-only event.
- **Model** — particles, particle sets, structure, sites, and dummy positions.
- **Transitions** — state changes, state-change groups, transition chains, KMC transitions, MMC transitions, and
  the transition summary/compiler preview.

**Parameterizations** contains **Parameterization templates**, the workspace for templates, signature
compatibility, hosted site-energy/pair/group/frequency editors, completeness/quality, rebase, and JSON project-fragment
exchange (spec 26A). **Job templates** contains the job-template editor (spec 26B). **Build** contains the Build
workspace with build templates, preflight, package build/result, deploy/helpers, and build history (spec 26C).
Later steps add results nodes (run monitoring 28) through the same provider seam.

## Commands and palette

The command catalog is explicit and duplicate ids are rejected. The palette shows category-prefixed labels and a
short description for every command (`Show: Settings`, `Edit: Particles`, `New: Project`, and so on), searches
label, title, description, id, category, or gesture, and includes palette-only commands for toggling light/dark and
high contrast. The shortcut cheat sheet groups commands with gestures. Accessible help text is screen-reader
metadata, not a mouse-over tooltip; tooltips appear only as explicit special cases such as full values for
truncated fields.

Framework-neutral gestures use a `Primary` modifier that maps to `Ctrl` on Windows/Linux and `Cmd` on macOS. The
view layer translates the same descriptor into Avalonia key bindings, so menus, the palette, and the cheat sheet
show the same gesture.

The menu bar renders File, Edit, View, Model, Build, and Help in that order, with Exit last in the File menu and
Run reserved until spec 28 contributes items; a menu is omitted while it has no contributed commands. File holds
project actions, Edit contains Undo (`Ctrl+Z`) and Redo (`Ctrl+Y`) following the active project (disabled for a
read-only project or an empty stack), View holds panels/settings/palette, Model opens every model editor and the
3D viewer, Build holds Build Package (`F5`), Cancel Build (`Shift+F5`), and Pick Build Template (`Ctrl+Shift+B`),
and Help holds the keyboard shortcuts. Saving keeps the active document and focus and clears the dirty `*` marker
from every open project tab; failures are written to the Console and shown as a transient notification alongside
any dialog.

## Console tabs

The console has two fixed tabs in this order:

| Tab | Internal id | Content |
| --- | --- | --- |
| **Console** | `application` | The application log with severity/text filtering and clear. |
| **Validation** | `problems` | The active project's validation and transient edit diagnostics. |

The tab strip is the console card header; there is no separate selector or title row. The active tab is persisted
in `layout.activeConsoleChannel` and an unknown stored id falls back to Console. Arrow keys select a tab, a click
selects it, and plain `Enter` on the strip is a no-op. There is no close or reorder control. Validation shows
severity, code, message, path, and source, and supports severity/code/text/source filters, sorting, revalidate,
help links, and navigation. Opening a project with a retained load/migration result shows it immediately; opening
a clean project leaves the `Load` stage skipped. See [Projects and lifecycle](projects.md#validation) for details.
