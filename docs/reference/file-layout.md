# Repository and File Layout

```text
mocassin/
├── docs/                 Published Zensical site (user guide, reference, physics, API)
├── dev/                  Internal engineering docs and the development image
├── src/dotnet/           .NET solution and tests
├── src/rust/             Rust workspace and crates
├── src/python/           `mocassin-analysis` package and tests
├── contracts/            manifest.json + generated contract artifacts
├── samples/              Example projects
├── tests/contracts/      Cross-language format fixtures
├── tests/reference/      Statistical parity and benchmark assets
├── tools/contracts/      Manifest validator/generator
├── tools/docs/           Documentation build and serve scripts
├── tools/docfx/          DocFX configuration
└── tools/hpc/            SLURM/PBS helpers
```

## Generated artifacts

| Artifact | Produced by | Committed? |
| --- | --- | --- |
| `site/` | Zensical and combined docs build | No |
| `artifacts/docfx/` | DocFX | No |
| `target/doc/` | `cargo doc` | No |
| `contracts/generated/` | `tools/contracts/generate.py` | Yes; regenerate, never hand-edit |
| `tests/contracts/api-baseline/net11.0/` | `tools/update-api-baseline.sh` | Yes; refresh after an intentional public API change |
| `tests/contracts/packages/msl-v1/` | The amended `.NET 11` writer (feature-7 regeneration command) | Yes; `.msl` + `package-summary-v1` + extracted payloads |
| `tests/contracts/packages/amend-1-net10/` | Captured with the pre-switch `net10.0` writer | Yes; compatibility fixture, never regenerated |
| `tests/contracts/packages/amend-1/` | Captured with the pre-switch `ZstdSharp` codec | Yes; raw payloads and golden frames, bytes may be re-captured with a note |
| `tests/contracts/package-v1.msl`, `package-v1.msr`, `job-folder/`, `evaluation/formula-vectors-v1.json` | Real writer/solver/collector and formula vectors | Yes; provenance in `tests/contracts/package-v1/README.md` and `evaluation/README.md` |
| `tests/contracts/**/*.mcs`, `*.msl`, `*.msr`, `*.log`, `Job*/` | Real writers | Yes; explicit `.gitignore` exceptions |

`contracts/generated/schema/` holds one schema per format or report. `package-v1.schema.json` is the SQLite row
schema; `package-payloads-v1.schema.json` separately describes the top-level model, job, and lattice payloads and
uses the manifest's payload unknown-key policy.


## Application data layout

The desktop application owns an application-local data root; it is separate from project, package, results, and
job-folder paths.

| Platform | Default root |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Mocassin` |
| Linux | `~/.local/share/Mocassin` |
| macOS | `~/Library/Application Support/Mocassin` |

`--data-dir <path>` overrides the root for one run. `MOCASSIN_DATA_DIR` provides an environment override; the
command-line value wins. The directory contains:

```text
<app-data>/
├── Mocassin.Settings.json  # versioned application settings
├── logs/                   # rolling Serilog files
├── cache/                  # disposable application cache
└── recovery/               # crash/fallback snapshots and manifests
```

A saved project may also have an `<file>.autosave` sidecar next to it. The sidecar is written by autosave and
removed by a successful save, a return to the save point, a clean close, or an explicit discard; it is never
swept by the recovery retention policy. A `recovery/` entry is a `<projectId>.mocprj.autosave` snapshot plus a
`<projectId>.json` manifest (`format: "mocassin.recovery"`, `version: 1`, project id/path, `savedUtc`, source).
Recovery files older than seven days are swept at startup; sidecars are exempt. The accepted limitation is that a
deferred `recovery/` candidate can expire (m-14). When candidates have the same timestamp, the adjacent
`.autosave` sidecar is offered before a `recovery/` manifest, and the ordinal snapshot path breaks any remaining
tie.

The settings document is application-local. It is **not** part of `contracts/manifest.json`, has no
cross-language fixtures, and has no compatibility guarantee with any project/package/results format. Unknown
properties are ignored and dropped on the next write. A missing key takes its documented default. The former
`accent` property is a legacy accepted no-op: a string value is ignored silently and the next write omits it;
there is no schema bump.

## `mocassin.settings` v1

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
    "leftFraction": 0.2,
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
| `format` | string | — (required) | Must equal `"mocassin.settings"`; any other value makes the document invalid and it is not loaded or overwritten |
| `schemaVersion` | integer | `1` | Current major is `1`; a value above the current major is rejected without overwriting; a lower value is migrated |
| `theme` | string enum | `"system"` | `system` / `light` / `dark` |
| `density` | string enum | `"comfortable"` | `comfortable` / `compact` |
| `fontScale` | number | `1.0` | 0.85–1.5 inclusive; outside the range falls back to `1.0` with a warning |
| `highContrast` | boolean | `false` | High-contrast selection |
| `reduceMotion` | boolean | `false` | Disables non-essential transitions |
| `culture` | string | `"en"` | BCP-47 tag for number/date formatting; UI text remains invariant English |
| `logging.level` | string enum | `"information"` | `trace` / `debug` / `information` / `warning` / `error` / `fatal` |
| `ui.confirmOnExternalChange` | boolean | `true` | Confirm before reloading an externally modified project (false reloads automatically) |
| `ui.showWelcomeOnStart` | boolean | `true` | Open the welcome document on a fresh start |
| `paths.lastOpenDirectory` | string or null | `null` | Last accepted open-picker directory |
| `paths.lastSaveDirectory` | string or null | `null` | Last accepted save-picker directory |
| `paths.lastFolderDirectory` | string or null | `null` | Last accepted folder-picker directory |
| `recentFiles` | array | `[]` | At most 10 `{ "path", "lastOpenedUtc" }` entries, de-duplicated by path |
| `layout.leftFraction` / `rightFraction` / `consoleFraction` / `editorFraction` | number | `0.20` / `0.22` / `0.32` / `0.42` | Side panels 0.08–0.45, console 0.08–0.60, editor 0.25–0.70; missing, non-finite, or out-of-range values fall back to the default. A pre-fix document with `leftWidth`/`rightWidth`/`consoleHeight` is migrated once with the 1200 × 800 reference; the writer emits only fractions |
| `layout.defaultsRevision` | integer | `1` | Additive application-local marker. An absent value is read as `0`; when the revision is below `1` and all three post-read fractions still equal the old `260/1200`, `320/1200`, and `180/800` defaults within `1e-6`, they are replaced with `0.20`, `0.22`, and `0.32`. A custom fraction is preserved. A non-integer, negative, or otherwise invalid value records a warning and is read as `0`. The writer always emits the current revision `1`. This is not a schema bump and is not in `contracts/manifest.json`. |
| `layout.leftVisible` / `rightVisible` / `consoleVisible` | boolean | `true` | Panel visibility |
| `layout.activeConsoleChannel` | string | `"application"` | Tab id: `application` is **Console** and `problems` is **Validation**; an unknown id falls back to the first tab. Switching tabs schedules the normal debounced layout persist. |
| `autosave.enabled` | boolean | `true` | Periodic sidecar autosave on/off |
| `autosave.intervalMinutes` | integer | `5` | 1–60 inclusive; out of range falls back to `5` with a warning |
| `session.openProjects` | array of string | `[]` | Paths open at the last exit, capped at 20 and de-duplicated |
| `session.activeProject` | string or null | `null` | Must be one of `openProjects` after normalization |
| `session.cleanExit` | boolean | `true` | False while running; true after a clean window close |
| `session.savedUtc` | string or null | `null` | ISO-8601 UTC time the block was written |
| `viewer` | object | documented defaults | Additive app-local viewer preferences; tolerant reader with defaults/warnings; presets/reset never mutate project view settings; `msaa`/`fxaa`/`ssao` are parsed for compatibility but deferred and not applied; no schema bump |
| `build` | object | `{ "projects": [] }` | Additive app-local build block; absent/empty loads empty and is always written on the next settings write; no schema bump |
| `build.projects` | array | `[]` | At most 50 entries, canonical ascending lowercase `projectId`; older entries by smallest `lastUsedUtc` are pruned with a warning; duplicate project entries drop the later entry |
| `build.projects[].projectId` | UUID | required | Non-empty; identity key |
| `build.projects[].projectPath` | string or null | `null` | Last known display path only, not identity; empty normalizes to null |
| `build.projects[].lastUsedUtc` | timestamp | fallback | Canonical UTC `yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'`; invalid falls back to the newest history time or minimum with a warning |
| `build.projects[].defaultBuildTemplateId` | UUID or null | `null` | App-local default marker; invalid Guid falls back to null with a warning; ignored/cleared when the template no longer exists |
| `build.projects[].history` | array | `[]` | At most 20 entries per project, newest first by `completedUtc`; oldest pruned |
| `build.projects[].history[].completedUtc` | timestamp | required | Same exact UTC format; missing/invalid drops the entry |
| `build.projects[].history[].outcome` | enum | required | `succeeded`, `failed`, `cancelled`, `verificationFailed`; unknown drops the entry |
| `build.projects[].history[].packagePath` | string or null | `null` | Published path or known target path; empty normalizes to null |
| `build.projects[].history[].buildTemplateId` / `buildTemplateName` | UUID/string or null | `null` | Display/identity snapshot at build time; invalid ID is cleared |
| `build.projects[].history[].jobCount` / `sizeBytes` / `durationMs` | integer or null | `null` | Non-negative; invalid/negative clears the value with a warning |
| `build.projects[].history[].verification` | enum | `skipped` | `passed`, `failed`, `skipped`; writer always emits one of these; null/unknown reads as `skipped` with a warning (cancellation before or during verification stores `skipped`) |

A wrong type, unknown enum, or out-of-range value falls back to that field's default and records a warning. A
malformed or unreadable document loads all defaults, reports a banner/console warning, and is not overwritten.
Migrations are pure functions keyed by `schemaVersion`; version 1 is the first version, so its migration is the
identity. The added `autosave`, `session`, `layout.defaultsRevision`, `layout.editorFraction`, `viewer`, and `build` fields
are additive: no schema bump, and a document without them loads with the defaults above. They remain
application-local and are not contract-manifest or cross-language fixtures. Build history and the default marker
are keyed by project identity and are not portable across machines or clones; when a recorded package path is
missing, the history row shows that state and disables actions that need the file. A settings write failure during
a build is a non-fatal warning and never changes the build result.

The layout migration order is fixed: the legacy pixel conversion runs first, then the defaults-revision upgrade.
The upgrade never overrides a custom fraction; **View → Reset Layout** is the explicit way for a user to return
to the new defaults. A reset writes the current revision and the default fractions, makes all regions visible,
and persists through the same debounced layout path; it does not change the theme, density, recent files, or
active console tab.

Writes are serialized through the source-generated `AppSettingsJsonContext` to UTF-8 without a BOM (with nulls
emitted), written to a sibling temporary file, flushed with `Flush(flushToDisk: true)`, and atomically replaced.
The document is capped at 4 MiB; a failed or oversized write leaves the previous file intact. All field-level
updates (default marker, build history, layout/theme, recent files, session paths) go through the shared
`ISettingsService.MutateAsync` write gate so a build completion and a settings-dialog save cannot overwrite each
other's blocks.

## Simulation packages

A `.msl` package is a single immutable SQLite file, written wherever the user chooses (there is no reserved
directory). The format, schema, payloads, versioning, and verification checks are in
[Simulation package format](msl-format.md).

Immutable-package rules:

- Publication writes a new file and atomically replaces the target; it never appends to or updates a published
  package. Rebuild to change anything.
- A published package has no `results` table and no `-wal`/`-shm` sidecar. Results are written to a separate
  `.msr` store, bound to the package signature; it is not a sidecar and must not be placed inside the package.
- Readers open the package read-only (`Mode=ReadOnly`, `Cache=Private`, `query_only=ON`) and never mutate it.
- The package SHA-256 is recorded by the build; the writer's result also reports the job/lattice counts, the
  lattice reuse factor, and any advisory size warning.
- `tests/contracts/packages/msl-v1/` holds the checked-in fixture and its canonical summary; the compatibility
  fixture directories preserve the pre-switch evidence.

## Atomic package publication

`mocassin build` writes only the immutable `.msl`; it never appends to an existing package. The writer
builds in `<target>.tmp-<pid>-<random>` beside the target (ignored as `*.msl.tmp-*`), uses WAL and batch commits
during the build, checkpoints and switches to `journal_mode=DELETE`, then hashes, fsyncs the file, fsyncs the
containing directory on Unix, and atomically replaces the target. Windows has no equivalent directory fsync in
this path; the file fsync plus atomic replace is its guarantee. A cancelled or failed build deletes the temp file
and leaves an existing package untouched. There is no `.bak` file. Orphaned `*.msl.tmp-*` files are inert and may
be removed by `mocassin clean`.

## Documentation trees

`docs/` is the published Zensical site and must stay self-contained. Internal engineering documentation lives in
`dev/docs/`: the normative component and contract specifications in `dev/docs/specifications/`, the architecture
decision records in `dev/docs/adr/`, the workflow and craft rules in `dev/docs/process/`, and the developer
architecture and testing guides in `dev/docs/development/`. The development image is `dev/mocassin.containerfile`.
