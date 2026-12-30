# Spec 23B — Editing, Diagnostics, and Recovery

## Purpose

Make editing safe and diagnosable. A user must be able to change project metadata with undo/redo, see whether the
model is valid, navigate from a diagnostic to its source, and rely on autosave and crash recovery. This
specification adds no new shell surface; it fills the seams delivered by spec-23A.

## Scope

In scope: `ProjectEditCoordinator`, `ProjectChanged`, bounded undo/redo, rejected-edit diagnostics, and read-only
refusal; the Overview metadata editor; `ValidationCoordinator`, the validity item, Problems (filters/sort/help
anchors/related navigation/revalidate), edit diagnostics, and on-demand statistics; dirty tracking, markers,
unsaved-changes prompt, and save-point correctness; autosave (sidecar plus `recovery/` fallback/crash snapshot), the
recovery prompt, Reload/Recover/Discard/Keep, unclean-exit restore, retention, and the bounded asynchronous crash
writer; three additive APIs and additive settings fields.

Out of scope: **no new shell/workspace/settings/theming/lifecycle capability** beyond documented seam fills (the only
view additions are the console channel selector, Problems view, metadata form, recovery prompt, crash action, and
autosave control); **no untitled-project model** (`recovery/` is not an untitled store); **no model editors, build
UI, 3D, or run monitoring**; and no change to `.mocprj`/`.msl`/`.msr`/`.mcs`, CLI behavior, or diagnostic codes
(settings additions are additive with no schema bump).

## Design

### 1. Position in the shell

`AddMocassinEditing` is registered in `App` and fills existing seams:

| Spec-23A seam | Use here |
| --- | --- |
| `ProjectSession`, `ProjectDocument`, `LoadDiagnostics`, `Validation` | coordinator wraps the document; validation starts from the retained result |
| `DocumentViewModel` | gains `IsDirty`; Overview gains the metadata form; JSON view refreshes but stays read-only |
| `IExplorerNodeProvider` | Diagnostics node |
| `IConsoleChannelProvider` | Problems channel |
| `IStatusBarItemProvider` | validity and autosave items |
| `IProjectSessionService` | gains `RecoverAsync`/`DiscardRecoveryAsync`, `Recovered`/`Discarded` outcomes, and a `discardChanges` guard on close |
| `AppSettings`/`ISettingsService` | gains `autosave` and `session` blocks additively |
| `settings`/`IAppSettingsStore`, `IProjectFileProbe` | unchanged; `IRecoveryStore` follows the same split pattern |
| `ProjectNavigationTargetProvider` | maps project metadata properties to Overview and focuses the field |
| `ConsoleViewModel`/`ConsoleView` | gains the channel selector; Problems uses the existing console region |
| `CrashHandler`/`CrashDialogViewModel` | gains "Write recovery files" and the bounded writer |

A **seam fill** adds state, a view, or an implementation behind an interface spec-23A already declared, or an
additive optional member/parameter listed in §9. It does not remove or rename a 23A member, change a region,
change the command model, change the settings shape beyond §8, or change the project lifecycle beyond the
save/close/reload hooks. Any other change is a redesign and stops implementation.

### 2. Edit pipeline and undo/redo

```csharp
internal enum EditApplyOutcome { Applied, Rejected, ReadOnly }

internal sealed record EditApplyResult(
    EditApplyOutcome Outcome,
    ProjectEditResult? Edit,
    string? Message);

internal enum ProjectChangeKind { Edited, Undo, Redo, Saved, Replaced }

internal sealed record ProjectChangedEventArgs(
    ProjectChangeKind Kind,
    Project Previous,
    Project Current,
    string Description);

internal sealed partial class ProjectEditCoordinator : ObservableObject
{
    public ProjectDocument Document { get; private set; }
    public bool CanEdit { get; private set; }
    public bool IsDirty { get; }
    public bool CanUndo { get; }
    public bool CanRedo { get; }
    public event EventHandler<ProjectChangedEventArgs>? ProjectChanged;
    public event EventHandler<EditRejectedEventArgs>? EditRejected;

    public EditApplyResult Apply(string description, Func<Project, Project> mutation);
    public bool Undo();
    public bool Redo();
    public void NotifySaved();
    public void ReplaceDocument(ProjectDocument document, bool canEdit);
}
```

- One coordinator per project, created by `ProjectSessionService` and owned by `ProjectSession`. The GUI constructs
  documents with `MaxUndoDepth = 200`; the standalone test factory keeps the library default. It is the **only**
  write path: view models never mutate a `Project` or domain object, never call `ProjectHasher`, and never build a
  `ProjectChange`.
- **Read-only refusal is an app-level outcome, not a diagnostic.** A read-only session has `CanEdit == false` and
  edit commands are disabled. If `Apply` is reached anyway, it returns `EditApplyOutcome.ReadOnly` with an
  app-owned message ("This project is open read-only; changes cannot be saved.") and changes nothing. It emits no
  `Diagnostic`, does not reuse `PROJ031` (which describes a lock held by another process), and adds no Core code.
  Problems therefore never shows a read-only edit as a project-data diagnostic.
- `Apply` delegates to `ProjectDocument.Apply` → `ProjectEditor.Apply`, whose validator is the structural
  `ProjectValidator`: identity, seed, metadata, required fields, references, and the six per-domain model
  validators. It is **not** the full `ProjectValidationPipeline`: a structurally valid but cross-domain or
  feasibility-invalid edit is accepted and then reported by the validation surface. The UI must not claim an edit
  is "fully validated" because `Apply` succeeded.
- On structural failure, `Apply` returns `Rejected` with the unchanged project and diagnostics, raises
  `EditRejected`, and leaves project, undo/redo stacks, save point, and dirty state unchanged. The initiating
  document shows the inline error; the active Problems channel appends the same diagnostics with source `edit`.
  The coordinator does not reach into the Problems view model.
- `Undo`/`Redo` delegate to `ProjectDocument`; the stack is bounded by `MaxUndoDepth` (0 means unbounded by
  default; the GUI uses 200, oldest dropped first). The stack survives saves; the save point is content-based.
- Every successful apply/undo/redo raises `ProjectChanged` with the previous and current project and description.
  `NotifySaved()` updates cached dirty state and raises `ProjectChanged(Kind = Saved)` with equal values, so the
  shell clears the marker and Overview refreshes "last saved" without a content change. `ReplaceDocument` raises
  `Kind = Replaced`.
- `ReplaceDocument(document, canEdit)` is the only setter: it replaces the document, refreshes `CanEdit`, clears
  undo/redo, recomputes dirty state, raises property changes, and raises `ProjectChanged(Replaced)`.
- Bulk operations are one `Apply` and one undo entry. Metadata editing is one `Apply` per committed field (focus
  loss or Enter), not per keystroke. An empty project name is refused by `ProjectValidator` and surfaces inline;
  rejected text stays in the field and the model is unchanged.
- Dirty state is computed on change and cached in the coordinator, never on every binding read.

#### 2.1 `ProjectChanged` consumers and lifetime

| Consumer | What it does | Lifetime |
| --- | --- | --- |
| `ShellViewModel` | title/dirty markers/status/`CanExecute`; clears on `Saved`, rebinds on `Replaced` | active session |
| `ProjectOverviewViewModel` | refreshes metadata/validation/statistics; shows inline `EditRejected` and banner | document |
| `ProjectJsonViewModel` | regenerates canonical JSON on content changes; skips `Saved` | document |
| `ValidationCoordinator` | debounces validation on content changes; seeds from retained result on `Replaced`; caches statistics by hash | session |
| `ProjectSessionService` cleanup | clears `PendingRecovery` on accepted content change and queues sidecar/recovery cleanup when clean; ignores `Saved`/`Replaced` under the gate | session |
| `ProblemsChannelViewModel` | appends edit diagnostics; clears source `edit` on next successful change | channel |
| `AutosaveScheduler` | polls dirty/due state | app |
| 3D viewport (later) | refreshes the scene | later spec |

`EditRejected` carries diagnostics, not a project value. `NotifySaved()` and `ReplaceDocument` are the two
non-content `ProjectChanged` kinds. The session gate is not re-entrant: `NotifySaved()` and `ReplaceDocument` are
raised while `SaveAsync`, `ReloadAsync`, or `RecoverAsync` holds it, so cleanup ignores those kinds. For
`Edited`/`Undo`/`Redo`, the event is raised on the UI thread outside the gate and cleanup is queued through it.

#### 2.2 Save point

- A save calls `ProjectDocument.MarkSaved()` (no-arg), so the clean point is the exact in-memory value. The store
  returns a project with an updated `modifiedUtc`; this specification does **not** install that value into the
  document. The file stamp and `ProjectSession.LastWrittenUtc` record the persisted time for display.
- Consequences, all tested: save → undo → redo is clean; save → edit → undo is clean; save → edit → save is clean;
  undo below the save point is dirty.
- The in-memory `Metadata.ModifiedUtc` remains the loaded value until the next reload. The Overview labels the
  file-stamp value "last saved" and does not claim the in-memory timestamp was rewritten. Installing the store
  value would make a redo replay an older `modifiedUtc` and dirty the document immediately. Excluding
  `modifiedUtc` from the dirty hash was rejected because it would change the kernel's dirty semantics.
- Save/Save As call `MarkSaved()` and keep the returned value only for the stamp.
- `ProjectDocument.CreateRecovered(current, lastSaved, maxUndoDepth: 200)` is the recovery entry point: the current
  snapshot is the document value and the saved file is the clean point; both stacks are cleared. A recovery
  candidate is offered only when `RecoveryComparison.HasContentDifference(snapshot, savedFile)` is true. That
  helper normalizes `Metadata.ModifiedUtc` to a sentinel and reads
  `ProjectDocument.CreateRecovered(normalizedSnapshot, normalizedSaved).IsDirty`; it does not call
  `ProjectHasher` in the ViewModels layer.

### 3. Validation surface

- **Initial result.** Spec-23A runs the pipeline exactly once at load/create/reload and stores
  `ProjectSession.Validation` with `ProjectLoadResult.Diagnostics`. `ValidationCoordinator` starts from that result
  and **never runs the pipeline on open**. A null result shows `Not validated`.
- **Subsequent runs.** `ProjectChanged` schedules a run after a 300 ms debounce on an immutable snapshot with
  `ValidationOptions.Default` (no statistics, no build stage, `compiledModel: null`). A newer edit cancels the
  previous run. A result is applied only if its document version and snapshot identity match the current document;
  otherwise it is discarded as stale. The pipeline is the singleton registered by 23A; there is no second pipeline,
  no domain-validator call, no `ValidateFileAsync`, and no store validation on load.
- **`Load` stage semantics.** `Completed`/`Failed` only when load or migration diagnostics exist; a clean
  current-version load correctly yields `Skipped` with count 0. The surface displays both without adding stage
  logic.
- **Surfaces.** The status-bar validity item (`Not validated` → `Validating…` → `Valid` or
  `n errors, m warnings, k infos`, colour plus text glyph and text); the Problems channel (severity glyph, code,
  message, path fields, hint, source); sortable columns; severity/code/text/source filters; help anchors where a
  code has one; double-click/Enter navigates via `NavigateToAsync(path, SelectObject)`; related paths in the
  context menu; "Revalidate" with a timestamp; an error banner in Overview; and edit diagnostics from §2.
- **Problems scope.** The channel shows the **active project's** diagnostics with the project name in the header;
  switching projects replaces the list. It is not an aggregate and not a log. No project open → empty state.
- **Help anchors.** A pure `DiagnosticHelpLinks` map resolves a known code to the published diagnostics anchor
  (`https://seb-eis.github.io/mocassin-2/reference/diagnostics/#<lowercase-code>`). `IShellLauncher` gains an
  internal `OpenUriAsync` implementation in `Mocassin.App.Views`; a code without a documented anchor renders
  unlinked. No code, message, or anchor is invented in the UI. A pure map test checks every catalog code against
  the anchors in `../../../docs/reference/diagnostics.md` (or an explicit unlinked set), and a launcher test asserts the URI.
- **Navigation.** `ProjectNavigationTargetProvider` maps `project/<id>/name`, `description`, `author`, and `notes`
  to Overview and focuses the field. A domain with no provider produces the 23A information notice, not an
  exception or placeholder editor.
- **Statistics.** Statistics are an explicit user action (a toggle/button/command), never automatic on open. The
  first activation runs the pipeline with `IncludeStatistics = true`, cached per immutable snapshot; it reruns only
  while the panel is active and the snapshot changes. Statistics are display-only; clicking a count to an editor is
  later work.
- Diagnostics are never invented: no new codes, no reworded messages; read-only refusal is the app-level
  `ReadOnly` outcome.

### 4. Dirty state, markers, and the unsaved-changes prompt

- Dirty is content identity: `ProjectDocument.IsDirty` compares the canonical hash of the current and last-saved
  values. The coordinator caches it; shell and documents read the cache.
- **Markers.** Window title gains `*` for the active dirty project; the tab title gains a `*` glyph and an
  accessible "unsaved changes" state; the project switcher marks dirty entries; the status bar shows "Unsaved
  changes" or "Saved". The marker never relies on colour alone. `DocumentViewModel` gains a virtual `IsDirty`
  (default false); project documents override it from coordinator state.
- **Return to clean.** When a content change leaves `Document.IsDirty` false (undo/redo to the save point, or a
  save), `ProjectSessionService` deletes the sidecar and any recovery snapshot for that project through the
  session gate. The exception is a deferred `PendingRecovery` candidate: while non-null, cleanup is skipped and the
  candidate survives a clean close. A sidecar candidate is never swept; a `recovery/` candidate remains subject to
  the 7-day retention sweep and can expire at the next startup. The first accepted content edit clears
  `PendingRecovery`; a no-op same-hash edit does not. A save → edit → autosave → undo-to-clean trace therefore
  leaves no sidecar once the edit has cleared the candidate.
- **Unsaved changes.** `IProjectSessionService.CloseAsync` gains `bool discardChanges = false`. With a dirty
  document and `discardChanges == false`, it returns `UnsavedChanges` and closes nothing, leaving `IsClosing`
  false. The shell prompts Save/Discard/Cancel; with several dirty projects it prompts per project with "apply to
  all"; Cancel aborts the close and closes nothing. Discard calls `CloseAsync(session, discardChanges: true)`,
  which sets `IsClosing`, deletes the sidecar/recovery snapshot, and removes the session. Closing updates
  `session.openProjects`; `cleanExit` stays false while running and is written true only by a clean shutdown. A
  cancelled or failed window close leaves it false. The shell window's closing path is intercepted so the same
  prompt runs before shutdown.
- Save, Save As, Reload, and recovery update cached dirty state through `NotifySaved`/`ReplaceDocument`; a read-only
  session is never dirty and never prompts.
- Reload while dirty prompts "Reload and discard changes?"; confirming calls `ReloadAsync(session,
  discardChanges: true)` so the sidecar/recovery snapshot is deleted before reload, then replaces the document and
  clears stacks. "Keep" leaves the in-memory document; saving then prompts Reload/Keep again or refuses to
  overwrite because the file changed externally, and Save As is the recovery path.

### 5. Autosave

- `AutosaveScheduler` is tick-driven: `Task RunOnceAsync(DateTimeOffset now, CancellationToken)` uses
  `ProjectDocument.IsAutosaveDue(now, interval)` / `MarkAutosaved(now)`. A thin `AutosaveTimer` in `Mocassin.App`
  creates the `TimeProvider` timer and calls `RunOnceAsync` on the UI dispatcher; it owns no policy. Tests call
  `RunOnceAsync` after advancing `ManualTimeProvider`.
- The interval comes from `autosave.intervalMinutes` (default 5, range 1–60). `ProjectStoreOptions.AutosaveInterval`
  remains the library suggestion and is not a second UI source of truth.
- Each tick, for every writable session with a dirty document:
  - saved project → `ProjectStore.WriteAutosaveAsync(current, session.Path)` writes `<file>.autosave`;
  - if that write fails (I/O) → `IRecoveryStore.WriteAsync(current, path, source: autosave-fallback)` writes
    `<app-data>/recovery/<projectId>.mocprj` plus the manifest and reports the fallback.
- The immutable snapshot is written asynchronously; the status bar shows "Auto-saving…" then "Auto-saved HH:mm". A
  per-session `SemaphoreSlim(1,1)` serializes save, autosave, close, reload, and recovery. The autosave tick uses
  non-blocking `Wait(0)` and skips a busy session; save/close/reload/recovery await the gate. `CloseAsync` sets
  `IsClosing` before waiting so a queued autosave does not start; the tick skips `IsClosing` sessions. `CloseAsync`
  sets `IsClosing` only after the `discardChanges` guard passes and clears it on every non-closing return, so a
  Cancel cannot leave autosave permanently skipped. Autosave never clears dirty state or updates the save point.
- On a successful save, the sidecar and any recovery file are deleted when no `PendingRecovery` candidate is
  pending. A deferred sidecar candidate is preserved until Recover/Discard or the first edit clears it; a
  `recovery/` candidate remains subject to the 7-day sweep. On explicit discard (close prompt or discard-reload)
  the same files are deleted before the operation completes. The cleanup takes the session gate so it cannot race
  an autosave write.
- Read-only sessions never autosave or write recovery files. A failed autosave logs a warning, updates the status
  item, and leaves dirty state/save point untouched. The scheduler is a singleton and enumerates sessions through
  `IProjectSessionService`.

### 6. Recovery and crash handling

```csharp
internal interface IRecoveryStore
{
    Task<IReadOnlyList<RecoveryCandidate>> ListAsync(CancellationToken cancellationToken = default);
    Task<RecoveryWriteResult> WriteAsync(Project project, string projectPath, RecoverySource source, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(RecoveryCandidate candidate, CancellationToken cancellationToken = default);
    Task<int> SweepAsync(DateTimeOffset now, TimeSpan retention, CancellationToken cancellationToken = default);
}

internal enum RecoverySource { Sidecar, AutosaveFallback, Crash }

internal sealed record RecoveryCandidate(
    Guid ProjectId,
    string ProjectPath,
    string SnapshotPath,
    DateTimeOffset SavedUtc,
    RecoverySource Source);

internal sealed record RecoveryWriteResult(
    bool IsSuccess,
    string? SnapshotPath,
    ImmutableArray<Diagnostic> Diagnostics);
```

`IProjectSessionService` gains:

```csharp
Task<ProjectSessionResult> RecoverAsync(
    ProjectSession session, RecoveryCandidate candidate, CancellationToken cancellationToken = default);
Task<ProjectSessionResult> DiscardRecoveryAsync(
    ProjectSession session, RecoveryCandidate candidate, CancellationToken cancellationToken = default);
```

`Recovered` and `Discarded` are success outcomes in `ProjectSessionResult.IsSuccess`. The shell owns prompts; the
service never prompts.

- `IRecoveryStore` is the ViewModels contract; `RecoveryStore` in App uses `ProjectStore.WriteAutosaveAsync` with
  base `<app-data>/recovery/<projectId>.mocprj`, so no new store overload is needed. `RecoveryCandidate`,
  `RecoverySource`, and `RecoveryRetentionPolicy` stay in ViewModels; the crash writer is `CrashRecoveryWriter`.
- **Sources.** (1) `<projectPath>.autosave` is the primary periodic snapshot. (2) A `recovery/` snapshot plus
  `<projectId>.json` manifest is the fallback for a failed sidecar write and the guaranteed crash snapshot. The
  manifest is app-local (`format: "mocassin.recovery"`, `version: 1`, project id, path, `savedUtc`, source) and not
  in the contract manifest. A manifest without its snapshot is ignored; a snapshot without a manifest is not
  offered.
- **Recovery on open.** After a successful load, a `Sidecar` candidate is built when the sidecar exists and
  `RecoveryComparison.HasContentDifference(sidecar, savedFile)` is true. The shell offers Recover / Discard / Decide
  later. At startup it scans `recovery/` and, for an opened or restored project with a manifest candidate, composes
  the offer from sidecar and `Crash`/`AutosaveFallback` candidates (newest valid `SavedUtc` wins).
- Recovering loads the snapshot through `ProjectStore.LoadAsync` (64 MiB cap), assigns the snapshot's
  `LoadDiagnostics`, recomputes `Validation`, and only then calls `ReplaceDocument` so `Replaced` and validation see
  the recovered result. It builds with `CreateRecovered(snapshot, savedFile, maxUndoDepth: 200)`, replaces, and
  leaves dirty. This is not an open-time second validation. `RecoverAsync` clears `PendingRecovery`, so the next
  save writes the main file and deletes the snapshot; "Decide later" keeps it and shows "Recovery available";
  `DiscardRecoveryAsync` clears it. A different project id is rejected.
- **Recovery comparison.** `HasContentDifference(a, b)` normalizes both `Metadata.ModifiedUtc` values to a sentinel
  and reads `ProjectDocument.CreateRecovered(normalizedA, normalizedB).IsDirty`. It never calls `ProjectHasher`;
  the hash stays in Core through `IsDirty`, which still includes `modifiedUtc` for the save point. This prevents a
  timestamp-only recovery offer after save → edit → autosave → undo-to-clean → reopen.
- **Unclean exit.** The settings `session` block records open paths, active project, and `cleanExit`; it is written
  on open/close/activate and at shutdown. A stale false produces "Restore session and recover changes" after the
  recovery scan; restoring opens existing paths, reports missing ones, and applies candidates automatically (no
  prompt storm). A clean exit writes true. A failed settings write never blocks startup; the previous document is
  preserved and the failure logged.
- **Missing project file.** Recovery is offered only when the main file exists and opens. If missing, the dialog
  reports the snapshot path and offers Discard/Open folder; there is no untitled session or save-as-from-snapshot.
- **Crash.** The crash dialog gains "Write recovery files". `CrashHandler` captures dirty projects on the UI thread;
  `CrashRecoveryWriter` awaits `Task.WhenAny(allWrites, Task.Delay(2s))`, cancels writes on timeout, records
  unfinished sessions as timed out, and reports success/timeout/failure. Exit is disabled while writing and the
  handler awaits the result before shutdown. No `.Result`/`GetAwaiter().GetResult()`; no automatic restart. If the
  UI thread is dead, no dialog or recovery write occurs: a crash report is written and the process exits.
- **Retention and untrusted input.** Startup sweeps `recovery/` then scans it; files older than 7 days are deleted,
  while logs keep 14 days/100 MB. A `.autosave` sidecar is never swept — only a save, return to save point, clean
  close, or explicit discard removes it. A `recovery/` candidate is not sweep-exempt and can expire at startup.
  Projects/packages/results/job folders are never auto-deleted; the sweep touches only known patterns and logs
  failures. The manifest is capped at 64 KiB/100 entries; snapshots use the normal load path and 64 MiB cap;
  manifest paths are validated before opening and never written to.

### 7. State and threading additions

| State | Held by | Persisted |
| --- | --- | --- |
| Undo/redo stacks, save point | `ProjectDocument` | memory |
| Dirty state | `ProjectDocument` hash, cached by the coordinator | derived |
| Validation result, statistics cache | per-session `ValidationCoordinator` | memory |
| Autosave timestamps | `ProjectDocument` (`LastAutosaveUtc`/`MarkAutosaved`) | memory |
| Save/autosave/close/reload gate; closing flag | `ProjectSession` (`SemaphoreSlim`, `IsClosing`) | memory |
| Edit coordinator | `ProjectSession` | memory |
| Autosave scheduling | `AutosaveScheduler`/`AutosaveTimer` | memory |
| Recovery snapshots and manifest | `IRecoveryStore` | `recovery/` |
| Pending recovery candidate | `ProjectSession` | memory plus sidecar/`recovery/` |

All `ProjectDocument` mutations happen on the UI thread; validation runs off-thread over immutable snapshots and is
applied only when not stale; `IUiDispatcher`/`TimeProvider` are used as in 23A; long operations take a
`CancellationToken`; the crash path is asynchronous and bounded; save, autosave, close, reload, and recovery are
serialized by the session gate, and autosave skips busy or closing sessions.

### 8. Settings additions (no schema bump)

The base document is spec-23A §6.1. This specification adds exactly two top-level objects and changes no existing
key:

```json
{
  "autosave": { "enabled": true, "intervalMinutes": 5 },
  "session": { "openProjects": ["/work/ceria.mocprj"], "activeProject": "/work/ceria.mocprj",
               "cleanExit": true, "savedUtc": "<ISO-8601 UTC timestamp>" }
}
```

| Key | Type | Default | Rule |
| --- | --- | --- | --- |
| `autosave.enabled` | boolean | `true` | Autosave on/off |
| `autosave.intervalMinutes` | integer | `5` | 1–60 inclusive; out of range falls back to 5 with a warning |
| `session.openProjects` | array of string | `[]` | Paths open at shutdown; missing paths are reported and skipped on restore |
| `session.activeProject` | string or null | `null` | Path of the active project; must be one of `openProjects` after normalization |
| `session.cleanExit` | boolean | `true` | Written false while running, true on clean shutdown; stale false triggers restore offer |
| `session.savedUtc` | string or null | `null` | ISO-8601 UTC time the session block was written |

- No `schemaVersion` bump. Missing keys take these defaults; unknown keys stay ignored; the writer still emits
  `format`/`schemaVersion`. A 23A document without these objects loads unchanged.
- `session.openProjects` is capped at 20 entries, de-duplicated with platform path comparison, and drops
  empty/invalid entries with a warning. `session.activeProject` normalizes to an entry or null.
- `layout.activeConsoleChannel` may persist `"problems"`; the unknown-channel fallback still applies.
- `recovery/` becomes active. The 4 MiB cap and atomic write/fsync discipline are inherited unchanged. The
  document remains application-local and is not in the contract manifest.

### 9. Library changes

Three additive public APIs: two Core, one Packages. No App public surface change.

| Change | Where | Why the shell cannot own it | Contract effect |
| --- | --- | --- | --- |
| `ProjectDocument.MaxUndoDepth` (init-only, default 0 = unbounded) | `Mocassin.Core.Editing` | The stack lives in the document; a UI bound would shadow it | Additive property; default preserves unbounded behavior. GUI uses 200. Negative values throw `ArgumentOutOfRangeException`; 0 is unbounded |
| `ProjectDocument.CreateRecovered(Project current, Project lastSaved, ProjectEditor? editor = null, int maxUndoDepth = 0)` | `Mocassin.Core.Editing` | Recovery needs a clean point different from the current value; `MarkSaved(value)` overwrites both | Additive static factory; constructors unchanged; GUI passes 200 |
| `ProjectStore.DeleteAutosaveFile(string autosavePath)` | `Mocassin.Packages.Projects` | A deferred-sidecar discard after Save As must delete the candidate's old snapshot path, not one derived from the new session path | Additive static helper; `DeleteAutosave(projectPath)` unchanged |

- **No new diagnostic code.** Read-only refusal is the app-level `ReadOnly` outcome; `ProjectDiagnosticCodes`,
  `DiagnosticCatalog`, and every message remain unchanged. `PROJ031` is not reused.
- No `ProjectStore.WriteAutosaveToPathAsync`: `WriteAutosaveAsync(project, projectPath)` derives
  `<projectPath>.autosave`, so passing the recovery base path writes the snapshot without a new API.
  `IRecoveryStore` wraps that call and owns the manifest.
- The two Core additions are listed in `Mocassin.Core/PublicAPI.Unshipped.txt`, the Packages addition in
  `Mocassin.Packages/PublicAPI.Unshipped.txt`; ApiCompat remains additive-only.
- The save-point change and close guard are internal ViewModels edits, not library API changes.

### 10. Seam edits owned here

| Seam | Edit |
| --- | --- |
| `ProjectSessionService` save/save-as | no-arg `MarkSaved()`, delete sidecar/recovery only when no deferred candidate is pending, take the gate, keep the stamp |
| `ProjectSessionService` change/close/reload/open handlers | clear `PendingRecovery` on first accepted content change; clean deletions via the gate; add `discardChanges`, set/clear `IsClosing`; write the `session` block and detect the sidecar candidate |
| Recovery operations | add `RecoverAsync`/`DiscardRecoveryAsync`; clear `PendingRecovery`; recompute `Validation` for the snapshot; accept `IRecoveryStore` in the constructor |
| `ProjectSession` and factories | own coordinator/gate/`IsClosing`/`PendingRecovery`; depth 200; replace on reload/recovery |
| Documents/status/navigation/console | `IsDirty` and tab marker; validity/autosave glyphs; Overview/JSON subscriptions and metadata form; project-path focus; help launcher; Problems selector |
| Shell/workspace/window | active-session subscription, dirty markers, unsaved prompts, restore, `CanExecute`, window-close interception, switcher dirty state |
| Settings/registration/crash | `autosave`/`session` model, validator, JSON context, dialog control, `AddMocassinEditing`, recovery action/writer injection |

Later specifications consume the edit coordinator and `ProjectChanged` (24–27), validation navigation (24, 25), and
console/status seams (26, 28). Solver/results APIs are not consumed.

## Interfaces and contracts

- The edit coordinator is the only write path; `ProjectChanged` carries kind, previous, current, and description;
  `EditRejected` carries diagnostics and no project value.
- `Apply` uses the structural validator; the full pipeline is the advisory validation surface.
- Read-only refusal is `EditApplyOutcome.ReadOnly`, never a diagnostic code.
- The save point is content-based and set by no-arg `MarkSaved()`; the store's returned `modifiedUtc` is not
  installed in the document.
- Validation starts from the retained `ProjectSession.Validation`; no second validation on open. The `Load` stage
  is conditional on load diagnostics.
- Problems shows the active project only; statistics run only on explicit user action and are display-only here.
- Save, autosave, close, reload, and recovery share the per-session gate; autosave skips busy or closing sessions.
- Recovery candidates include the sidecar source; the newest valid candidate wins. Snapshot and manifest caps are
  enforced as untrusted-input limits.
- `autosave` and `session` are additive settings fields with no schema bump.
- Three additive APIs: Core `MaxUndoDepth` and `CreateRecovered`, Packages `DeleteAutosaveFile`.

## Acceptance criteria

- Metadata editing works with undo/redo across the save point in both directions; a rejected structural edit
  changes nothing; a read-only session returns the app-level `ReadOnly` outcome with no diagnostic code.
- The validity indicator and Problems channel show code, severity, path, source, and help; double-click navigates
  through a registered provider and produces a notice otherwise; the retained load/migration result reaches
  Problems and a clean load leaves `Load` `Skipped`; opening runs neither a second validation nor statistics; the
  help map matches documented anchors.
- Dirty state is correct across save, undo, and redo; closing with unsaved changes prompts; Cancel closes nothing
  and leaves autosave running; Discard and discard-reload delete the sidecar/recovery file; return to the save
  point or a clean close deletes the sidecar except while a deferred sidecar candidate survives until
  Recover/Discard; a deferred `recovery/` candidate remains subject to the 7-day sweep.
- Autosave writes only dirty documents and deletes its file on save; save/autosave/close/reload/recovery do not
  interleave; a simulated crash leaves a `recovery/` snapshot; recovery restores a dirty document equal to the
  snapshot, updates `LoadDiagnostics`, and recomputes validation before `Replaced`; a timestamp-only snapshot is
  not offered; the crash path completes within budget or reports timeout.
- Recovery candidates include the sidecar source; the newest valid candidate wins; recovery files are swept after
  7 days; sidecars are never swept; unclean-exit restore works; missing project files are reported without an
  untitled session. `autosave`/`session` round-trip without a schema bump and older documents load; no unhandled
  exception kills the process silently and the crash dialog reports recovery results (dead-UI path documented).
- Documentation covers validation/Problems, metadata editing, undo/redo, dirty/save point, autosave, recovery, and
  retention without claiming a later specification's capability.

## Test strategy

The harness is the spec-23A `Mocassin.App.Tests` harness: Avalonia headless with `HeadlessSession`, plain xUnit for
view-model tests, real `ProjectStore`/`ProjectValidationPipeline`/temporary directories, and `ManualTimeProvider`.
Fakes are limited to true boundaries: dialogs in view-model tests, pickers, clipboard, dispatcher, time, and an
in-memory `IRecoveryStore`/`IAppSettingsStore` for non-persistence tests. No fake `Project`, validation result, or
store.
| Area | Tier | Assertion |
| --- | --- | --- |
| Validation initial/contract | fast | Opening uses retained `Validation`; no pipeline or statistics on open; null shows `Not validated`; load/migration fixture reaches Problems with `Completed`/`Failed`; clean fixture yields `Skipped` count 0; no duplicates; `ValidateFileAsync` unused; store has `ValidateOnLoad == false` |
| Undo/redo/rejected edit | fast | Multi-step apply/undo/redo; save-point matrix; depth 200 drops oldest; new edit clears redo; negative depth throws and 0 is unbounded; structural failure leaves project/stacks/dirty/save point unchanged and raises `EditRejected`; cross-domain-invalid edit is accepted and reported |
| Read-only | fast | Every `Apply` returns `ReadOnly`, changes nothing, adds no diagnostic or `PROJ031`, and commands are disabled |
| Validation surface | fast | Debounce coalesces edits; stale result discarded by version/snapshot identity; counts/codes match; navigation requests the registered target; unknown domain produces a notice; metadata path focuses Overview; unknown code unlinked; help map covers every catalog code or explicit unlinked set |
| Statistics trigger | fast | No request on open; explicit toggle runs one `IncludeStatistics` pipeline and caches by hash; content change while active reruns |
| Dirty/autosave | fast | Only dirty writable documents are written; interval comes from settings; save/autosave/close/reload never interleave; clean save or explicit discard deletes sidecar/recovery except a deferred candidate on save; return to save point and clean close delete the sidecar except a pending candidate; `UnsavedChanges`/Cancel leaves `IsClosing` false; read-only never writes; sidecar failure falls back to `recovery/` |
| Pending recovery/cleanup | fast | Deferred sidecar candidate survives a clean close and is re-offered; a deferred `recovery/` candidate older than 7 days is swept; first accepted edit clears it; later return-to-clean deletes the sidecar; cleanup ignores `Saved`/`Replaced` and does not re-enter the gate; autosave resumes after a cancelled close |
| Recovery | fast | Simulated crash leaves snapshot and manifest; startup offers recovery; sidecar candidate has `RecoverySource.Sidecar`; newest valid wins; Recover yields a dirty document equal to the snapshot, updates diagnostics, recomputes validation before `Replaced`; both operations clear `PendingRecovery`; next save deletes snapshot; timestamp-only snapshot not offered; save→edit→autosave→undo-clean→reopen leaves no sidecar; Discard deletes; Reload replaces; retention removes only old recovery files; sidecars never swept; missing file reported without untitled session; manifest 64 KiB/100 entry and snapshot 64 MiB caps enforced |
| Recovery comparison | fast | Normalizes `ModifiedUtc` and reads `CreateRecovered(...).IsDirty`; no `ProjectHasher` in ViewModels; timestamp-only pair is not different |
| Unclean exit | fast | `cleanExit=false` offers restore; true does not; missing paths reported; active project restored; clean shutdown writes true |
| Crash path | fast | Writes complete within budget or report timeout; timeout cancels writes; no blocking call; dialog reports per-session results; dead UI thread writes no recovery files |
| Settings additions | fast | `autosave`/`session` round-trip without schema bump; a 23A document loads with defaults; interval and open-project cap normalize with warnings |
| Screenshots/a11y | medium | Problems, recovery prompt, metadata form render; new status items and dirty marker have names/roles; Linux baselines use the 23A tolerance |
| Platform gate | manual | Recovery prompt, crash dialog, and autosave on Windows and macOS |

Live validation (ceria, no statistics) under 200 ms and statistics under 2 s are non-gating design budgets; autosave
and a small recovery scan have non-gating targets. Fast tests assert function and ordering, not duration.

## Dependencies

- Depends on spec-23A for the shell, workspace, settings, session, document model, console, crash boundary, and test
  harness, and on the kernel editing model (spec-01), validation pipeline/diagnostic catalog (spec-07), and project
  templates.
- Uses [`../development/ui-architecture.md`](../development/ui-architecture.md),
  [`../development/ui-interaction-contract.md`](../development/ui-interaction-contract.md), and
  [`../../../docs/reference/file-layout.md`](../../../docs/reference/file-layout.md) for UI/file-layout contracts; follows
  [`../adr/0011-immutable-package-and-results-store.md`](../adr/0011-immutable-package-and-results-store.md) for the
  immutable-package boundary and save-point semantics, and constrains specs 24–28 through the edit coordinator and
  validation surface.
- Open question: no untitled-project lifecycle is introduced; a missing main file is reported, not opened.

## Risks

| Risk | Mitigation |
| --- | --- |
| Undo/redo and `MaxUndoDepth` | Reuse the kernel `ProjectDocument`; default 0 unbounded, GUI 200, negative rejected; save-point matrix |
| Edit validation and cost | `Apply` uses `ProjectValidator`; full pipeline is advisory; retained initial result, 300 ms debounce, stale guard, off-thread, one pipeline |
| Autosave/save/close races | Per-session gate and `IsClosing`; autosave skips busy/closing; save/close/reload/recovery await the gate |
| Crash-path hang | `Task.WhenAny` with a 2 s budget and per-session reporting; timeout cancels writes; no sync-over-async |
| Recovery file corruption/path abuse | Manifest 64 KiB/100 entries and snapshot 64 MiB caps; real store load path; path validation; sweep only known patterns |
| Spurious timestamp-only recovery | Normalize only `ModifiedUtc` and read `IsDirty`; return to save point deletes sidecar |
| Deferred candidate/cleanup | Cleanup skipped while `PendingRecovery` exists; first accepted change clears it; handler ignores `Saved`/`Replaced` and queues edits outside the gate |
| ViewModels hash boundary | Recovery comparison uses `CreateRecovered(...).IsDirty`; no `ProjectHasher`; architecture test guards it |
| Missing project/settings failure | Missing main file is reported without an untitled session; a settings write failure never blocks startup and leaves the previous document intact |
| Help-anchor drift | `DiagnosticHelpLinks` checked against the published diagnostics page; unknown codes unlinked; launcher test |
