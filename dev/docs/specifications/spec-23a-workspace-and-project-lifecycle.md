# Spec 23A — Workspace and Project Lifecycle

## Purpose

Build the Avalonia application frame that every later GUI specification plugs into, and make project persistence
trustworthy before any editor exists. A user must be able to create, open, inspect, save, save-as, close, and reload
projects, see whether the file changed underneath them, and reach every primary action from the keyboard. The shell
consumes the same public library APIs as the CLI and contains no scientific logic.

This specification ends before editing. There is no metadata editor, undo/redo, dirty marker or unsaved prompt,
validation panel, autosave, or recovery; those belong to spec-23B.

## Scope

In scope: the Avalonia application, composition root, startup options, logging, crash boundary, shell regions and
layout; the document/tab model, navigation and history, explorer, command catalog/palette, status items; the
project switcher and two read-only documents (Overview, JSON); project create/open/save/save-as/close/reload,
recent files, locks, read-only mode, external-change detection, multi-project workspace; versioned settings,
theming/density/accessibility, dialogs/pickers/console/notifications/progress; structured logging and crash
handling; the shared `ProjectPathRules` helper and its CLI refactor.

Out of scope: **no editing of any kind**, no dirty state/unsaved prompt/autosave/recovery, no validation surface
(the session performs one internal load-validation pass and retains the result for spec-23B, but shows no validation
UI), no model/parameterization/job/build/3D/run/results UI, no new public format or manifest change, no change to
`.mocprj`/`.msl`/`.msr`/`.mcs`, CLI reports, exit codes, or diagnostic codes, no new UI control package or data grid,
and no localization, telemetry, plugin loading, installer, or packaging.

### Original reference

The original main window was a fixed grid (menu, project browser, work tabs, console, splitters, status bar) driven
by a service locator, preceded by a splash. Projects lived in a SQLite library, settings in XML under
`Documents/Mocassin`, the symmetry path was hard-coded, logging was `Console.WriteLine`, dialogs were `MessageBox`,
and there was no autosave or recovery.

**Preserved:** one resizable region layout; project browser left; tabbed work area with console beneath; status bar;
clear empty state; menu-driven, keyboard-first commands. **Corrected:** immutable values and constructor injection;
one project per file; versioned platform settings; structured logging; dialog/picker interfaces; no `MessageBox` or
`System.Windows.*`; populated status bar; no splash.

## Design

### 1. Composition root and dependency direction

```csharp
public static class Program { public static int Main(string[] args); }
public sealed class App : Application
{
    public override void Initialize();
    public override void OnFrameworkInitializationCompleted();
}
```

- `AppStartupOptions` parses `--project <path>`, `--log-level <level>`, and `--data-dir <path>` (also
  `MOCASSIN_DATA_DIR`). Unknown arguments exit 2 with usage on stderr; failed startup exits 1; normal exit returns
  0. `AppHost` builds the host, registers services explicitly in `AppServiceRegistration` (`AddMocassinApp`,
  `AddMocassinShell`, `AddMocassinViewModels`, `AddMocassinViews`), and owns disposal. Only `Program`/`App` resolve
  the provider; view models take explicit constructor arguments; there is no scanning or service locator.
- Singletons: app paths, settings store/service, logger factory, `TimeProvider`, dispatcher, dialog/storage/console
  services, command catalog, project session service, navigation service, shell view model, shell window. One
  `ProjectStore` is constructed with `ProjectStoreOptions { ValidateOnLoad = false }`; per project, the session
  service creates the session, document, and project-scoped view models with explicit arguments.

```text
Mocassin.App        -> App.Views -> App.ViewModels -> Packages / Results / Contracts / Core
        \-> Avalonia, Microsoft.Extensions.*, Serilog, System.IO
Mocassin.App.ViewModels -> CommunityToolkit.Mvvm + public library APIs; no Avalonia, views, controls,
                           System.IO, Environment, Application, or resource dictionaries
Mocassin.App.Views      -> Avalonia controls/resources; no scientific logic, direct Packages calls, or
                           persistence decisions
```

- View models may call public library APIs that perform I/O (`ProjectStore`, `ProjectTemplateFactory`); they may
  not touch the file system, environment, theme, or dispatcher directly. App-local state splits into a ViewModels
  contract/state plus an implementation: settings model/validator/migration/store contract in ViewModels,
  `AppSettingsStore` in App; `IProjectFileProbe`/`FileStamp` in ViewModels, `ProjectFileProbe` in App; theme state
  and `IThemeApplier` in ViewModels, `AvaloniaThemeApplier` and dictionaries in Views; `IStorageService` and
  `IUiDispatcher` plus Avalonia implementations.
- A structure test scans `Mocassin.App.ViewModels/**/*.cs` after stripping comments/strings and fails on
  whole-identifier matches of `System.IO`, `File.`, `FileInfo`, `Directory.`, `DirectoryInfo`, `Path.Combine`,
  `Path.Get`, `FileStream`, `StreamReader`, `StreamWriter`, `Environment.`, `Avalonia`, `Dispatcher.UIThread`,
  `Application.Current`, or `ResourceDictionary`, and on `using static System.IO`/`System.Environment`. A positive
  control seeds a violation. The scan is a tripwire; the direct-reference test is primary.
- Pre-existing public types stay public: `AppViewModelsModule`, `AppViewsModule`, `Program`. Every new type other
  than `App` is `internal` with `InternalsVisibleTo` for tests and the composition root/views where required. `App`
  is the only new public App type; `Mocassin.App` is not ApiCompat-checked, and the checked App assemblies keep
  their public API files unchanged.

### 2. Shell layout

`ShellView` is a `Grid` with splitters: left `ProjectsRegion` (switcher above explorer), centre `DocumentsRegion`
above `ConsoleRegion`, right `InspectorRegion`, and fixed menu/status rows. No docking library or floating panes.
Regions collapse through View-menu commands and accelerators (`Alt+1/2/3` left/centre/right, `Alt+0` console);
sizes/visibility persist. Sizes are clamped (left 160–600 px, right 160–800, console 80–600); invalid values fall
back and repair on next save. Window title is `"<project name> — MOCASSIN"` or `"MOCASSIN"`; minimum 900×600;
platform default placement (no window-bounds block in v1). Status bar shows active document, path/lock,
theme/density, version, and reserves validity/progress/autosave slots without placeholder text. No splash window.

### 3. Documents, tabs, and shipped documents

```csharp
internal abstract partial class DocumentViewModel : ObservableObject
{
    public DocumentKey Key { get; }
    public abstract string Title { get; }
    public virtual string? ToolTip => null;
    public virtual Task OnClosingAsync(CancellationToken cancellationToken);
}
internal readonly record struct DocumentKey(string Kind, Guid? ScopeId = null);
```

- Stable kinds: `welcome`, `project.overview`, `project.json`; later specifications add `model.*`. `ScopeId` is the
  project id, so two open projects each have an Overview tab.
- `DocumentCollectionViewModel` owns the document collection, `ActiveDocument`, `OpenOrActivate` (reuse by key,
  otherwise append), close/close-others/close-all, and `ActiveDocumentChanged`.
- Tab strip: title, full-path tooltip, close button, middle-click close, `Ctrl+W`, `Ctrl+Tab`/`Ctrl+Shift+Tab`,
  `Ctrl+1..9`, drag reorder, and context menu (Close, Close Others, Close All, Copy path). Dragging out is deferred.
  No dirty marker here.
- Welcome document shows on fresh start, closes when the first real document opens, and offers New/Open/Recent and
  the shortcut cheat sheet.
- Project Overview is read-only: project id, name, description/author/notes, created and last-saved timestamps,
  master seed (copy), schema version, symmetry metadata, path, lock/read-only state. Project JSON is indented
  canonical JSON in a read-only searchable view with copy and save-a-copy; it is never parsed back.
- The inspector shows the active document summary or a neutral empty state via `ShellViewModel.InspectorContent`,
  set by the document's optional `IInspectorContributor`.

### 4. Navigation, explorer, commands, and seams

```csharp
internal enum NavigationIntent { Activate, SelectObject, FocusProperty }

internal interface INavigationService
{
    Task OpenDocumentAsync(DocumentViewModel document, CancellationToken ct = default);
    Task<bool> ActivateAsync(DocumentKey key, CancellationToken ct = default);
    Task<bool> NavigateToAsync(ModelPath path, NavigationIntent intent, CancellationToken ct = default);
    bool CanGoBack { get; }
    bool CanGoForward { get; }
    Task GoBackAsync(CancellationToken ct = default);
    Task GoForwardAsync(CancellationToken ct = default);
}

internal interface INavigationTargetProvider
{
    IReadOnlyCollection<string> Domains { get; }
    Task<DocumentViewModel?> CreateAsync(ModelPath path, NavigationIntent intent, CancellationToken ct);
}
```

`NavigateToAsync` resolves `ModelPath.Domain` against providers of the active project scope; exactly one provider per
domain, duplicate registration is a startup error. No provider appends "Editing `<domain>` is not available in this
version" to the Application console; never throw or open a placeholder. History is a bounded 100-entry stack of
`(ProjectId, DocumentKey, ModelPath?, intent)` with `Alt+Left/Right`; navigating to the active document is not
pushed. Explorer shows project-level nodes only; the switcher lists open projects with path/lock and activates the
last document. Seams are `IInspectorContributor`, `IExplorerNodeProvider`, `IMenuItemProvider`,
`IConsoleChannelProvider`, and `IStatusBarItemProvider`; `InspectorSelection` is typed, `ExplorerNode` is immutable,
and `StatusBarItemViewModel` is the base for later slots. Startup rejects duplicate claims/registrations.

### 5. Project lifecycle

```csharp
internal interface IProjectSessionService
{
    IReadOnlyList<ProjectSession> Sessions { get; }
    ProjectSession? ActiveSession { get; }
    Task<ProjectSessionResult> CreateAsync(ProjectTemplateKind kind, string name, string directory, CancellationToken ct = default);
    Task<ProjectSessionResult> OpenAsync(string path, CancellationToken ct = default);
    Task<ProjectSessionResult> ActivateAsync(string path, CancellationToken ct = default);
    Task<ProjectSessionResult> SaveAsync(ProjectSession session, CancellationToken ct = default);
    Task<ProjectSessionResult> SaveAsAsync(ProjectSession session, string path, CancellationToken ct = default);
    Task<ProjectSessionResult> ReloadAsync(ProjectSession session, CancellationToken ct = default);
    Task<CloseSessionResult> CloseAsync(ProjectSession session, CancellationToken ct = default);
}

internal enum ProjectSessionOutcome
{
    Created, Opened, Activated, OpenedReadOnly, Saved, Reloaded, Closed,
    NotFound, TooLarge, Io, InvalidContent, Locked, SaveFailed, Canceled,
    UnsavedChanges, // reserved; never produced here
}
```

Services never prompt; typed results cover success, load failures mapped from `ProjectLoadFailureKind` (`NotFound`,
`TooLarge` for 64 MiB, `Io`, `InvalidContent`), `Locked`, `SaveFailed`, `Canceled`, and diagnostics;
`UnsavedChanges` preserves the result shape for spec-23B.
- The store never validates on load. The session loads once, retains `ProjectLoadResult.Diagnostics` as
  `LoadDiagnostics`, and calls `ProjectValidationPipeline.Validate(project, loadDiagnostics)` exactly once on
  open/create/reload. A clean load has `Load` `Skipped`; diagnostics make it `Completed`/`Failed`. The result is
  retained as `ProjectSession.Validation`; no validation surface appears here.
- New uses `ProjectTemplateFactory` after validating name/target with `ProjectPathRules` (§10); kinds are `blank` and
  `ceria`; an existing target is refused with the CLI decision/message and never overwritten.
- Open/activate uses picker, recent list, or drag-and-drop; opening an already-open path activates it, never
  duplicates a session. Save calls `ProjectStore.SaveAsync`, then no-arg `MarkSaved()`, stores the returned value
  for the file stamp and displayed timestamp, and refreshes the stamp. Save As acquires the new lock before releasing
  the old; a target open in another session is refused, but an existing file may be replaced after picker
  confirmation. Saving As to the session's current path reuses its owned lock and behaves as a normal Save.
  Reload re-reads, replaces the document, refreshes stamp/diagnostics, and recomputes load validation.
  Close releases the lock and closes documents; read-only close never touches another session's files.
- Recent files: at most 10 `{path, lastOpenedUtc}`, de-duplicated by full path (case-insensitive on Windows/macOS,
  ordinal on Linux); missing entries are disabled with "Remove from list". Locks: on failure open read-only with
  banner, disable Save, allow Save As and Close; stale-lock reclaim uses the store default of 10 minutes; UI shows
  lock path and acquisition time.
- External change: `ProjectFileStamp` records `{length, lastWriteUtc, documentHash}` (SHA-256 of the file bytes);
  re-check on activation and before Save using length/time as a cheap filter, then compare the content hash.
  Modified → offer Reload or Keep (Reload re-reads the file and discards the in-memory view; Keep leaves the
  in-memory view untouched and Save never overwrites); deleted → Save As or Close. When
  `ui.confirmOnExternalChange` is false, a modified file reloads automatically without a prompt, while a deleted
  file still offers Save As or Close. Never overwrite silently; no file watcher. Window close releases locks;
  `--project` failures do not block startup and are reported in the console and a toast.

### 6. Settings, theming, density, and accessibility

Settings live in `<app-data>/Mocassin.Settings.json`, root `<LocalApplicationData>/Mocassin`, overridable by
`--data-dir`/`MOCASSIN_DATA_DIR`; subfolders `logs/`, `cache/` (reserved), `recovery/` (reserved for spec-23B).
Model, validator, migrations, JSON context, store interface, and settings service live in ViewModels; the file store
and theme applier/dictionaries live in App/Views.

Load policy: invalid enum/number/malformed entry falls back per field and logs one warning; wrong `format` or future
major is not loaded and not overwritten (defaults, banner, save-as-new). Unknown fields are tolerated and dropped on
rewrite; older documents migrate by pure functions. Writes serialize through `AppSettingsJsonContext` to UTF-8
without BOM (2-space indent, `\n`), write a sibling temp file, flush to disk, then replace. `MaxSettingsBytes` is
4 MiB and `recentFiles` is capped at 10; a failed/oversized write leaves the previous file intact.
`ISettingsService.Changed` is raised on the UI thread through `IUiDispatcher` after `Current` is updated and before
the save result returns and the shared write gate is released; the fatal-load path follows the same rule. Background
callers await the dispatch without blocking the UI thread.

Theme selection (`system`/`light`/`dark`) maps to the Avalonia theme variant; accent overrides Fluent accent
resources; density (`comfortable`/`compact`) swaps a dictionary; font scale 0.85–1.5 scales text; reduce motion
disables non-essential transitions; high contrast uses an app-owned `HighContrast.axaml` with WCAG-verified pairs and
follows the platform variant when available. Target **WCAG 2.2 AA**: names on every interactive control, names/help
on icon-only buttons, visual-order focus, focus never trapped, dialogs restore focus, keyboard-operable trees/lists,
status by name/role not colour alone, and text that scales.

The settings dialog offers theme, accent (small fixed palette), density, font scale, high contrast, reduce motion,
confirm-on-external-change, recent-file list/clear, Reset to defaults, Open config folder, Clear logs and cache, and
Close. Clearing logs/cache deletes only non-active `logs/`/`cache/` files and reports bytes freed.

#### 6.1 `mocassin.settings` v1 (normative)

Application-local, single-consumer, not in the contract manifest. Spec-23B adds `autosave`/`session` and Spec-26C
adds the `build` block additively with no schema bump.

```json
{
  "format": "mocassin.settings",
  "schemaVersion": 1,
  "theme": "system",
  "density": "comfortable",
  "fontScale": 1.0,
  "highContrast": false,
  "reduceMotion": false,
  "culture": "en",
  "logging": { "level": "information" },
  "ui": { "confirmOnExternalChange": true, "showWelcomeOnStart": true },
  "paths": {
    "lastOpenDirectory": null,
    "lastSaveDirectory": null,
    "lastFolderDirectory": null
  },
  "recentFiles": [],
  "layout": {
    "leftFraction": 0.20,
    "rightFraction": 0.22,
    "consoleFraction": 0.32,
    "editorFraction": 0.42,
    "leftVisible": true,
    "rightVisible": true,
    "consoleVisible": true,
    "activeConsoleChannel": "application",
    "defaultsRevision": 1
  },
  "autosave": { "enabled": true, "intervalMinutes": 5 },
  "session": {
    "openProjects": [],
    "activeProject": null,
    "cleanExit": true,
    "savedUtc": null
  },
  "build": {
    "projects": [
      {
        "projectId": "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f",
        "projectPath": "C:\\work\\ceria.mocprj",
        "lastUsedUtc": "2026-12-27T12:00:00.0000000Z",
        "defaultBuildTemplateId": "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d6b01",
        "history": [
          {
            "completedUtc": "2026-12-27T12:00:00.0000000Z",
            "outcome": "succeeded",
            "packagePath": "C:\\work\\ceria.msl",
            "buildTemplateId": "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d6b01",
            "buildTemplateName": "KMC build",
            "jobCount": 6,
            "sizeBytes": 12345,
            "durationMs": 842,
            "verification": "passed"
          }
        ]
      }
    ]
  }
}
```

| Key | Type | Default | Rule |
| --- | --- | --- | --- |
| `format` | string | required | Must equal `"mocassin.settings"`; otherwise invalid, not loaded or overwritten |
| `schemaVersion` | integer | 1 | Higher major rejected without overwrite; lower migrated |
| `theme`/`density` | enum | `system`/`comfortable` | `system`/`light`/`dark`; `comfortable`/`compact` |
| `fontScale` | number | 1.0 | 0.85–1.5; outside falls back with warning |
| `highContrast`, `reduceMotion` | boolean | false | App-owned contrast dictionary; disable non-essential motion |
| `culture` | string | `en` | BCP-47 number/date formatting; UI text stays invariant English |
| `logging.level` | enum | `information` | `trace`/`debug`/`information`/`warning`/`error`/`fatal` |
| `ui.confirmOnExternalChange`, `ui.showWelcomeOnStart` | boolean | true | Prompt before reloading an externally modified project (false reloads automatically); open welcome on fresh start |
| `paths.lastOpenDirectory`, `lastSaveDirectory`, `lastFolderDirectory` | string/null | null | Last accepted picker directories |
| `recentFiles` | array | [] | At most 10 `{path, lastOpenedUtc}`, de-duplicated, newest first |
| `layout.leftFraction`/`rightFraction`/`consoleFraction`/`editorFraction` | number | 0.20/0.22/0.32/0.42 | Side panels 0.08–0.45, console 0.08–0.60, editor 0.25–0.70; invalid falls back with warning |
| `layout.*Visible`, `layout.activeConsoleChannel` | boolean/string | true/`application` | Visibility; `application` or `problems`, unknown falls back to first |
| `layout.defaultsRevision` | integer | 1 | One-time never-dragged fraction migration; custom fractions are preserved |
| `autosave.enabled`/`autosave.intervalMinutes` | boolean/integer | true/5 | Interval 1–60; out of range falls back to 5 with warning |
| `session.openProjects`/`activeProject`/`cleanExit`/`savedUtc` | array/string/boolean/string-or-null | []/null/true/null | Open paths capped at 20 and de-duplicated; active is one of those; clean-exit marker and UTC write time |
| `build` | object | `{ "projects": [] }` | Additive app-local build preferences and history; absent/empty loads empty and is written on the next settings write; no schema bump |
| `viewer` | object | documented defaults | Additive app-local viewer preferences (quality/full and embedded preview, render stats, axes/view cube, atom/bond/arrow scale, labels, lighting, colorblind palette, default background, named presets; `msaa`/`fxaa`/`ssao` flags are parsed for compatibility but deferred/not applied). Tolerant reader with warnings/defaults; presets/reset update only app-local presentation fields and never mutate project `viewSettings` styles or camera; no schema bump. |
| `build.projects` | array | [] | Maximum 50 entries; canonical write order ascending lowercase `projectId`; when capped, entries with the smallest `lastUsedUtc` are pruned and a warning is recorded |
| `build.projects[].projectId` | UUID | required | Non-empty; duplicate project entries: later entry is dropped with a warning |
| `build.projects[].projectPath` | string/null | null | Last known display path, not identity; empty normalizes to null with a warning |
| `build.projects[].lastUsedUtc` | UTC timestamp | required/fallback | `UtcDateTimeOffsetJsonConverter` format `yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'`; missing/invalid falls back to newest history `completedUtc` or `DateTimeOffset.MinValue` with a warning |
| `build.projects[].defaultBuildTemplateId` | UUID string/null | null | App-local default marker; invalid Guid falls back to null with a warning; a marker whose template no longer exists is cleared/ignored |
| `build.projects[].history` | array | [] | Maximum 20 entries per project, canonical newest-first by `completedUtc` descending (stable tie by prior order); oldest pruned with a warning |
| `build.projects[].history[].completedUtc` | UTC timestamp | required | Same `UtcDateTimeOffsetJsonConverter` format; missing/invalid drops the entry with a warning |
| `build.projects[].history[].outcome` | enum | required | `succeeded`/`failed`/`cancelled`/`verificationFailed`; unknown drops the entry with a warning |
| `build.projects[].history[].packagePath` | string/null | null | Published path, resolved target path when known, or null; empty normalizes to null with a warning |
| `build.projects[].history[].buildTemplateId` | UUID string/null | null | Identity snapshot; invalid falls back to null with a warning |
| `build.projects[].history[].buildTemplateName` | string/null | null | Display snapshot retained after rename/deletion |
| `build.projects[].history[].jobCount`, `sizeBytes`, `durationMs` | integer/null | null | Non-negative; invalid/negative falls back to null with a warning |
| `build.projects[].history[].verification` | enum | `skipped` | `passed`/`failed`/`skipped`; writer always emits one of these; null/unknown is read as `skipped` with a warning (including cancellation before/during verification) |

There are no other keys or nesting levels in v1. `AppSettingsJsonReader` reads the document tolerantly: a missing
block/key takes its documented default; a wrong type, unknown enum, duplicate entry, or out-of-range value falls
back/drops the affected field or entry and records a warning; wrong `format` or a future major is rejected without
overwriting. Unknown keys are ignored and dropped on the next write. UUIDs are lowercase hyphenated; timestamps
normalize offset inputs to UTC and serialize as `yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'`. The existing atomic settings
write, 4 MiB cap, and failure behavior apply. `ISettingsService.MutateAsync` shares one write gate with
`UpdateAsync`/`AddRecentFileAsync` so build/default/history updates and settings-dialog saves cannot lose each
other's blocks. Build history is keyed by project identity and is not portable across machines or clones; a save
failure is a non-fatal inline/log warning. The `build` block is an additive application-local preference/history
block under ADR 0003's settings rule, not a project schema or contract-manifest change.

### 7. Dialogs, pickers, consoles, notifications, and logging

- `IDialogService` provides confirm/choose/prompt/error and progress; `IStorageService` provides open/save/folder
  pickers and updates last directories. Null means cancelled, never an error.
- Dialogs are an in-shell overlay with scrim, focus capture/restore, Esc cancel, Enter default, one modal at a time,
  and a plain view model so the real path is exercised headless. No `MessageBox`/`MsBox.Avalonia`.
- Progress has one dialog per long operation (determinate/indeterminate, status, cancel, details) mirrored in the
  status bar. Notifications are transient toasts; everything durable goes to the Application console.
- `ConsoleViewModel` ships the Application channel (`{severity, timestampUtc, source, message, optional action}`,
  2,000-entry ring buffer, filter, clear, copy). Problems/Build/Run channels are added later; no channel is a dead
  tab. Library failures show the first diagnostic plus a details expander; stack traces go to logs/crash dialog.
- Logging: `Microsoft.Extensions.Logging` + Serilog rolling file `<app-data>/logs/mocassin-<date>.log` (daily,
  level from settings, console only in Debug), with project/document/operation/duration properties. No credentials,
  remote sinks, or telemetry. Retention is 14 days or 100 MB, whichever first; the active file is never deleted.
- Global handlers (`AppDomain`, `TaskScheduler`, UI-thread) log stack trace, project path, and last command. The crash
  dialog offers Open log folder/Exit and exits 1; a dead UI thread writes a crash report and exits 1 with stderr. No
  recovery action here.
- `Help → Application diagnostics` shows a copyable report (versions, OS/RID, data-dir writability, settings parse and
  version, log state/size, theme resources, recent-file existence, lock states) and does not reference the CLI.

### 8. State and threading

| State | Held by | Persisted |
| --- | --- | --- |
| Project content | `Project` (immutable) in `ProjectDocument` | `.mocprj` |
| Save point/last-written value | `ProjectDocument`/`ProjectSession.LastWrittenUtc` | derived |
| Sessions, paths, locks, stamps, load diagnostics, validation | `ProjectSession` | lock file; paths in settings |
| Documents/tabs/active document | `DocumentCollectionViewModel`/`ShellViewModel` | open paths in settings |
| Panel/theme/recent/path state | shell/settings region view models | settings file |
| File bytes, app-data, theme resources, dispatcher | App/Views | file system/Avalonia |

- No scientific logic in view models: no energy/geometry arithmetic, unit conversion, validation rules, JSON parsing,
  or hashing. No direct I/O, `System.IO`, `Environment`, `Application`, or resource dictionaries in ViewModels.
- All `ProjectDocument` operations run on the UI thread; there is no background project work beyond store reads and
  writes. `IUiDispatcher` abstracts the dispatcher, `TimeProvider` is injected, and long operations take a
  cancellation token and report progress without blocking. One session owns each open project; one collection owns
  the tabs.

### 9. View-model and view contracts

- ViewModels is UI-framework-free (`ObservableObject`, `IAsyncRelayCommand`, `ObservableValidator`), references
  CommunityToolkit.Mvvm and public library APIs, and holds shell/doc/navigation/session/settings/command/dialog
  state.
- Views holds the window/views, region hosts, dialog host, console/problems, settings/palette, theme/density/
  contrast dictionaries, theme applier, storage/dispatcher, and key-binding binder. Views contain no scientific
  logic; code-behind is limited to focus, splitter keyboard handling, and drag-reorder plumbing.
- App holds `Program`, `App`, `ViewLocator`, the composition root, and app-local I/O (`AppSettingsStore`,
  `ProjectFileProbe`, `AppPaths`, log retention).
- `ViewLocator` maps a view-model type to the matching view by convention, requiring an App view-model assembly and
  a control type; a missing view logs an error and renders an explicit "view not found" panel in Release.
- Every view model takes explicit dependencies; no `Application.Current`, static service access, view references, or
  `System.Windows.*`. Observable properties and commands are source-generated.

### 10. Project layout and shared `ProjectPathRules`

Roots hold only entry points/metadata; folders are concept-named; no catch-all folders; at most 20 files/folder,
depth at most 4, at most 800 lines/file, namespace equals folder, single-type files. `Mocassin.App` holds
`Program`/`App`/`ViewLocator`, `Composition/`, `Settings/`, `Files/`, `Startup/`; ViewModels holds `Shell/`,
`Documents/`, `Projects/`, `Navigation/`, `Settings/`, `Commands/`, `Consoles/`, `Dialogs/`; Views holds the matching
views plus `Controls/`, `Theming/`, `Themes/`, `Platform/`; tests hold `TestSupport/`, `ViewModels/`, `Views/`,
`Visual/`. No root `Internal/` folder. Versions come from `Directory.Packages.props`; Avalonia stays pinned.

One additive, behaviour-preserving library change lets File → New enforce exactly the CLI's name/target rules:

```csharp
namespace Mocassin.Packages.Projects.Templates;

public enum ProjectPathFailure
{
    None, EmptyName, NameTooLong, PathSeparator, ParentDirectory, ControlCharacter,
    ReservedCharacter, InvalidTargetPath, ExistingTarget, IoFailure,
}
public readonly record struct ProjectNameResult(bool IsSuccess, string Name, ProjectPathFailure Failure, string? Message);
public readonly record struct ProjectTargetResult(bool IsSuccess, string FullPath, ProjectPathFailure Failure, string? Message);
public enum ProjectTargetState { Absent, File, Directory }

public static class ProjectPathRules
{
    // Trims, removes one ".mocprj" suffix, length <= 128, rejects separators, "..", control characters
    // and : * ? " < > |. No I/O.
    public static ProjectNameResult NormalizeName(string? rawName);

    // Combines directory and name; File -> ExistingTarget, Directory -> IoFailure.
    public static ProjectTargetResult ValidateTarget(string? directory, ProjectNameResult name, ProjectTargetState targetState);

    // One message per failure, used verbatim by CLI and GUI; optional detail appended.
    public static string GetMessage(ProjectPathFailure failure, string? detail = null);
}
```

| Helper result | CLI diagnostic / exit |
| --- | --- |
| `NormalizeName` failure | `CLI001` usage error, exit 2 |
| `ValidateTarget` `ExistingTarget` | `CLI003` output-exists, exit 3 |
| `ValidateTarget` `IoFailure` or directory creation failure | `CLI002` I/O, exit 3 |
| `ValidateTarget` `InvalidTargetPath` | GUI-only; the CLI never produces it |

The CLI does its own existence checks and passes only the resulting state into the pure helper; the GUI does the same
through its picker. `InvalidTargetPath` is reserved for an empty/invalid GUI directory and never changes a CLI code,
exit code, or message. CLI tests pin helper-produced messages; the helper is listed in
`Mocassin.Packages/PublicAPI.Unshipped.txt`. No other library change is allowed.

### 11. Seams consumed later

| Later spec | Adds | Seam used here |
| --- | --- | --- |
| 23B | edit pipeline, validation surface, dirty/autosave/recovery | `ProjectSession`/`LoadDiagnostics`/`Validation`, `DocumentViewModel`, navigation/explorer/console/status seams, settings, `ProjectDocument` |
| 24A/24B | particle/structure/transition editors | navigation/explorer/inspector, document model, session service |
| 25 | energy/lattice/simulation editors | same seams with new domains |
| 26 | parameterization/job/build UI | menu, console, status, session service |
| 27 | 3D viewer/picking | inspector, document host, session |
| 28 | run monitoring/charts/MMCFE | console, status, menu |

This specification references no compilation/results API and no CLI; no provider is registered for a domain it does
not implement; the shell is usable with zero editors. Later specifications add providers and registrations without
editing the shell.

## Interfaces and contracts

- `mocassin.settings` v1 is application-local, versioned, migratable, bounded at 4 MiB, and written atomically with
  additive `autosave`, `session`, `build`, and `viewer` blocks;
  fsync; it is not in the contract manifest.
- Project lifecycle outcomes are typed and services never prompt. The store never validates on load; exactly one load
  validation pass produces the retained result.
- Locks are per project file; a failed lock opens read-only without blocking Save As.
- External change is checked on activation and before Save using length/time then the content hash; no silent
  overwrite.
- Dialogs/pickers are interfaces; the in-shell overlay and Avalonia storage provider are the only production
  implementations.
- The I/O token test and direct-reference test enforce dependency boundaries as tripwires.
- `ProjectPathRules` is the single source of name/target-path rules for CLI and GUI.

## Acceptance criteria

- Projects build and the headless suite starts the shell on each supported platform.
- The app starts with a welcome document; regions, menu bar, and status bar render.
- A project can be created from both templates, opened, inspected, saved, closed, and reopened content-identically.
- Save-as migrates the lock; an already-open path activates; New refuses an existing target with the CLI message,
  while Save As follows picker confirmation.
- The store has `ValidateOnLoad = false`, retains load diagnostics, and the session runs exactly one internal load
  validation; no validation UI appears.
- Reload and external-change handling never overwrite silently; recent files, locks, read-only mode, and the project
  switcher behave as designed.
- Settings round-trip, validate, migrate, ignore unknown fields, reject a future major without overwriting, survive
  failed/oversized writes, and persist last directories.
- Every primary action is keyboard-reachable; the palette lists shell commands with platform gestures;
  the shell renders only File, Edit, View, and Help until later specifications contribute menu items
  (24A/26 add the Model and Build menus; Run appears only when spec 28 contributes items).
- Accessibility names/roles are present and the accessibility-tree assertions pass.
- No unhandled exception kills the process silently; crash dialog and log entry are verified.
- Documentation covers installation, quickstart, first project, lifecycle, UI architecture, file layout, and
  troubleshooting without claiming a later specification's capability.

## Test strategy

Avalonia headless for views, plain xUnit for view models. Real `ProjectStore`, temporary directories, real projects,
the real dialog overlay, and the real settings store/file probe. Permitted fakes are true boundaries:
`IDialogService` (view-model tests), `IStorageService`, `IUiDispatcher`, `TimeProvider`, and an in-memory settings
store for non-persistence tests. No fake project, JSON, or store.

| Area | Tier | Assertion |
| --- | --- | --- |
| Startup/architecture | fast | Services resolve; shell renders headless; duplicate domain registration fails; store has `ValidateOnLoad == false`; direct references and I/O tokens obey the rules with a positive control |
| Lifecycle | fast | New from both templates reopens; save/close/open is content-identical; save-as migrates lock; an open path activates; New refuses existing target |
| Reload/locks | fast | Changed file on activation or before Save prompts Reload/Keep (content-hash detection included); deleted file offers save-as/close; no silent overwrite; second session read-only with banner and disabled Save; stale lock reclaimed |
| Recent/settings | fast | Order/de-duplication/missing entries/persistence; every settings key round-trips and defaults; invalid values fall back; future major rejected; 4 MiB cap; failed write preserves file |
| Rules/navigation/palette | fast | GUI/CLI agree on name/path decisions; open/reuse/activate/close/back-forward; unknown-domain notice; every command has its gesture and `CanExecute` parity |
| Dialogs/accessibility | fast/medium | Overlay focus restore; names/roles on primary controls; no colour-only status; tab order matches visual order |
| Headless/screenshots | medium | Shell/tab/explorer/settings render and respond; Linux light/dark/high-contrast baselines with documented tolerance |
| Platform gate | manual | Windows/macOS start, lifecycle, theme switch, keyboard-only pass, crash dialog |

Screenshot baselines compare on Linux only at a fixed render scale; Windows/macOS are manual checks. Cold start under
2 s, open/save ceria under 500 ms, and shell render under 100 ms are non-gating targets; fast tests assert function,
ordering, and asynchrony, not wall-clock duration.

## Dependencies

- Depends on the domain kernel/project format, symmetry, model domains, validation/diagnostics, and the CLI/build
  pipeline.
- Consumes `ProjectStore`, `ProjectTemplateFactory`, `ProjectValidationPipeline`, and `ProjectPathRules`; the helper
  is the only additive library change.
- Uses [`../development/ui-architecture.md`](../development/ui-architecture.md),
  [`../development/ui-interaction-contract.md`](../development/ui-interaction-contract.md), and
  [`../development/ui-visual-contract.md`](../development/ui-visual-contract.md).
- Follows [`../adr/0003-avalonia-mvvm-stack.md`](../adr/0003-avalonia-mvvm-stack.md) and
  [`../adr/0006-3d-rendering.md`](../adr/0006-3d-rendering.md); no new UI control dependency.
- Constrains spec-23B and specs 24–28 through the seams above.

## Risks

| Risk | Mitigation |
| --- | --- |
| Avalonia API/behavior uncertainty (headless screenshots, high contrast, storage) | Verify during implementation with documented fallbacks |
| UI-thread violations | One dispatcher boundary, no blocking waits, architecture test |
| Settings corruption/future version | Never overwrite on read failure; banner/save-as-new; defaults with warnings |
| Platform differences (paths, case, modifier, fonts) | App-layer path APIs, explicit case rules, manual platform gate |
| External change missed | Check on activation and before Save; length/time filter plus document hash |
| Lock conflicts | Read-only fallback with banner; save-as acquires a new lock |
| Scope creep into editing/recovery | Explicit non-goals; no placeholder editors/panels |
| Dialog/picker coupling | Interfaces, real overlay/storage implementation, headless tests |
