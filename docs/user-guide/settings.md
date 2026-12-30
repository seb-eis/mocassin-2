# Settings and Appearance

The desktop application stores one versioned settings document at
`<app-data>/Mocassin.Settings.json`. It is application-local: it is not part of the project format, the contract
manifest, or the package/results formats.

## Where the settings live

The application-data root is the platform local-application-data directory plus `Mocassin`:

| Platform | Default root |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Mocassin` |
| Linux | `~/.local/share/Mocassin` |
| macOS | `~/Library/Application Support/Mocassin` |

`--data-dir` overrides the root for one run; `MOCASSIN_DATA_DIR` provides an environment override, and the
command-line value wins. Subdirectories are `logs/`, `cache/`, and `recovery/`. The application writes logs,
settings, and the `recovery/` crash/fallback snapshots; logs and cache are disposable, while a `.autosave`
sidecar next to a user project and the settings document are user state.

## The settings dialog

**View → Settings…** (`Ctrl+,`) edits:

- theme (`system`, `light`, `dark`); the command palette also offers `Theme: Toggle Light/Dark` and
  `Theme: Toggle High Contrast`;
- density (`comfortable`, `compact`);
- font scale `0.85`–`1.5`;
- high contrast and reduce motion;
- the minimum log level;
- external-change confirmation (when on, a modified file prompts Reload/Keep; when off it reloads automatically)
  and welcome-on-start;
- **Enable autosave** and the interval in minutes (1–60);
- the recent-file list (clear all);
- **Open config folder** and **Clear logs and cache**.

**Reset to defaults** changes the dialog state; **Save** validates, writes atomically, and applies the theme,
density, font scale, contrast, and motion resources without restarting. A failed write leaves the previous
file intact, keeps the dialog open, and shows an error banner; a successful save shows a short status banner.

## Autosave and session blocks

The settings document gains two additive top-level objects, with **no schema bump**:

```json
{
  "autosave": { "enabled": true, "intervalMinutes": 5 },
  "session": {
    "openProjects": ["/work/ceria.mocprj"],
    "activeProject": "/work/ceria.mocprj",
    "cleanExit": true,
    "savedUtc": "2026-11-21T10:00:00Z"
  }
}
```

`autosave.enabled` toggles periodic sidecar writes; `autosave.intervalMinutes` is 1–60 (out of range falls back
to 5 with a warning). `session.openProjects` is capped at 20, de-duplicated with the platform path comparison, and
`session.activeProject` is normalized to one of those entries or null. `cleanExit` is written false while the
application is running and true by a clean window close; a stale false produces the restore offer at the next
startup. `savedUtc` records the write time. These fields are application-local, are not in
`contracts/manifest.json`, and have no cross-language fixtures.

## Build preferences and history block

The settings document also gains an additive `build` top-level object, with **no schema bump**:

```json
{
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

- `projects` holds at most 50 entries in canonical ascending `projectId` order; when capped, entries with the
  oldest `lastUsedUtc` are pruned. `history` holds at most 20 entries per project, newest first by `completedUtc`.
- `defaultBuildTemplateId` is the app-local **Set as default** marker for the project. It is not a project edit,
  undo entry, or dirty-state change; deleting the referenced build template clears it, and undo does not restore
  it. Default-marker writes run asynchronously through the settings write gate (no UI-thread blocking) and a write
  failure is a non-fatal inline warning. The CLI does not read this marker; its `--template`/auto-selection rules
  are unchanged.
- Every terminal build attempt appends one history entry with the exact outcome (`succeeded`, `failed`,
  `cancelled`, or `verificationFailed`), package or target path when known, build-template ID/name snapshot, job
  count, package size, duration, and verification (`passed`, `failed`, or `skipped`; cancellation before or during
  verification stores `skipped`). Closing or replacing the Build workspace while cancelling still records the
  cancelled entry. Preflight, inspect, and verify do not append history.
- History and the default marker are keyed by project identity and are **not portable across machines or clones**.
  A missing package path is shown as **Missing package** with package actions disabled; **Clear history** removes
  only the current project's entries after confirmation. A settings write failure is reported as a non-fatal inline
  and log warning and never changes the build outcome.
- Timestamps use the canonical UTC format `yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'`; the reader normalizes offset inputs to
  UTC. Duplicate/invalid entries are dropped or cleared with warnings per the field table in
  [Repository and file layout](../reference/file-layout.md#mocassinsettings-v1).

## Viewer preferences block

The settings document also gains an additive `viewer` top-level object, with **no schema bump**:

```json
{
  "viewer": {
    "quality": "medium",
    "embeddedPreviewQuality": "low",
    "msaa": false,
    "fxaa": true,
    "ssao": false,
    "renderStats": false,
    "axes": true,
    "viewCube": true,
    "labels": false,
    "atomScale": 1.0,
    "bondRadius": 1.0,
    "arrowThickness": 1.0,
    "lighting": "standard",
    "colorBlindSafePalette": false,
    "background": "theme",
    "preset": "Structure",
    "transitions": true,
    "pairs": true,
    "clusters": true
  }
}
```

Quality values are `low`, `medium`, and `high`; lighting is `standard`, `highContrast`, or `studio`. Out-of-range
scales fall back to `1.0`; unknown enums/values use defaults and record a warning. Named presets (`Structure`,
`Transitions`, `Interactions`, `Publication`) and reset update only these app-local presentation fields. They never
modify project camera, render box, background, or per-object styles. The quality, embedded quality, render stats,
axes/view cube, labels, atom/bond/arrow scales, lighting, colorblind-safe palette, background, and preset fields are
applied by the viewer. The `msaa`, `fxaa`, and `ssao` flags are retained in the file for compatibility but are
deferred and not applied; both render backends report MSAA/FXAA/SSAO as unsupported, and the Settings dialog does
not present them as active options. See [3D viewer](viewer.md).

## Read and write policy

- Unknown properties are ignored and dropped on the next write.
- A missing key takes its documented default.
- A wrong type, unknown enum, or out-of-range value falls back to that field's default and records a warning.
- A wrong `format` or a future major is rejected without overwriting the file; the shell uses defaults, reports
  the rejection in the Application console, and shows the preserved-file status in the settings dialog.
- Migrations are pure functions keyed by `schemaVersion`; version 1 is the current identity migration.
- The document is capped at 4 MiB and the recent list at ten entries.
- Writes use a sibling temporary file, flush to disk, and replace the target. A failed or oversized write leaves
  the previous file intact.

The complete field table and example are in
[Repository and file layout](../reference/file-layout.md#mocassinsettings-v1).

## Appearance

The theme variant follows the selection; `system` follows the platform. Both themes use the shared `Mocassin.*`
role palette from [UI visual contract](https://github.com/seb-eis/mocassin-2/blob/main/dev/docs/development/ui-visual-contract.md):
light is the Light+ equivalent, dark uses the `#1e1e1e`/`#252526`/`#2d2d30` surfaces, and high contrast overrides
every role and
control resource with black, yellow, and white plus 2 px borders. The accent is a fixed `#007ACC` family; there
is no accent choice. The palette defines the accent text, focus, status bar, and selected colours, and the
shipped Fluent controls use the same fixed family. Font scale changes every text token. Density changes spacing and control heights only.
`AvaloniaThemeApplier` publishes the runtime values; the palette, density, and high-contrast dictionaries remain
the declarative source. The appearance is applied by the shell, not by scientific code.

## Layout defaults and reset

The shell starts at 20 % projects, 22 % inspector, and 32 % console. These values are stored as fractions in the
`layout` block and are also written with `layout.defaultsRevision`. A saved document from before the refresh is
upgraded once when the document has no revision marker **and** all three fractions still equal the old 260/320/180
look; a custom layout is preserved. **View → Reset Layout** restores the new default shares, shows every region,
and persists them. It does not change the theme, density, recent files, or active console tab. See
[Repository and file layout](../reference/file-layout.md#mocassinsettings-v1) for the exact fields.

## Logs

Log files roll daily under `<app-data>/logs/mocassin-YYYYMMDD.log` with a 14-file/100 MB retention policy. The
active file is never deleted by **Clear logs and cache**. The Application console shows the same structured
messages at the configured minimum level.
