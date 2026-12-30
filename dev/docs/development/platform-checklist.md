# Platform Checklist

This page records cross-platform verification for the Avalonia workspace. It covers the automated headless
gates, the automated Xvfb real-window capture, and the optional manual spot-check.

## Automated platform gate

`CI` → `Run workflow` → `platforms=windows` or `platforms=macos` runs the focused platform job:

- restore and Release build of `Mocassin.slnx`;
- `Mocassin.App.Tests` (Avalonia headless shell, settings, lifecycle, accessibility, screenshots where the
  platform supports pixel comparison);
- `Mocassin.Packages.Tests`, `Mocassin.Results.Tests`, and `Mocassin.Cli.Tests` for file, path, lock, and CLI
  signal paths.

Ubuntu runs the complete suite, including the screenshot comparison. Windows and macOS do not pixel-compare
screenshots because text rendering differs.

Dispatch the Ubuntu, Windows, and macOS runs one at a time. `ci.yml` uses the concurrency group
`ci-${{ github.ref }}` with `cancel-in-progress: true`, so a second dispatch for the same ref cancels the run
already in progress.

| Runner | Automated headless suite | Screenshot comparison |
| --- | --- | --- |
| Ubuntu | Yes — full suite | Yes — checked-in light/dark/high-contrast baselines with a 5 % pixel tolerance |
| Windows | Yes — focused platform job | No — rendering-dependent |
| macOS | Yes — focused platform job | No — rendering-dependent |

## Automated Xvfb real-window evidence (automated, not manual)

The real desktop shell is started on the Avalonia X11 platform under Xvfb. The harness drives appearance,
workspace, dialog, and lifecycle steps and fails if any assertion or screenshot is missing. **This is automated
Xvfb evidence, not a manual human checklist.** The human owner accepted it in place of the manual real-window
checklist for spec-23A on 2026-11-21.

Command (from the repository root, .NET 11 SDK, Debian 13):

```sh
rm -rf artifacts/xvfb && mkdir -p artifacts/xvfb
xvfb-run -a -s "-screen 0 1280x800x24" \
  env MOCASSIN_XVFB_CAPTURE="$PWD/artifacts/xvfb" \
  dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Debug \
  --filter "FullyQualifiedName~XvfbUiSmokeTests"
```

The test is inert unless `MOCASSIN_XVFB_CAPTURE` is set, so normal `dotnet test` runs skip it.

Recorded run:

| Field | Value |
| --- | --- |
| Date (UTC) | 2026-11-21T09:15:51Z |
| OS | Debian GNU/Linux 13 (trixie), kernel 6.12.116.13 |
| Runtime | .NET 11.0.0 |
| Display | Xvfb, 1280×800×24 |
| Window | 1280×800 |
| Result | Passed — 1 test, 0 failed |

Steps exercised and asserted:

1. The shell starts on X11 with the welcome document.
2. Light, dark, and high-contrast appearances render; the three images differ by SHA-256.
3. The ceria template is created, the project is opened in the explorer, and the Overview document is shown.
4. The project saves through the real store (`Saved`).
5. The real in-shell confirmation dialog opens, is captured, and confirms.
6. The project closes and reopens from the same path (`Opened`).
7. Every captured image is non-trivial and larger than 4 KiB.

Screenshots are written to `artifacts/xvfb/` (not committed). The run report records these SHA-256 values:

| Image | Bytes | SHA-256 |
| --- | --- | --- |
| `01-light-welcome.png` | 61832 | `a55dac4cdeea04344e884782a9d7d2ae50c2eec0ffeea57687c69c41521ddd55` |
| `02-dark-welcome.png` | 65939 | `86460d0ea7df8e7581a5b191d2a8e7538d9996e3facb57f7e038edeafc8252f2` |
| `03-high-contrast-welcome.png` | 52981 | `590d58f773c86e22aba65e042bf0fb2b9a7eea81d506ec1adab6efb005343f4b` |
| `04-workspace-ceria.png` | 121530 | `20bf0f734b356fa22751e04b575d0db9d0e76ba84c49a99ce6dd38098e82db91` |
| `05-lifecycle-saved.png` | 121530 | `20bf0f734b356fa22751e04b575d0db9d0e76ba84c49a99ce6dd38098e82db91` |
| `06-dialog-confirm.png` | 120868 | `58e21aca37185e17f0d71e5d00dcee016be2d009db2b3d9b507009cf57843561` |
| `07-lifecycle-reopened.png` | 121530 | `20bf0f734b356fa22751e04b575d0db9d0e76ba84c49a99ce6dd38098e82db91` |

The saved, reopened, and workspace images are byte-identical because the same Overview content is shown; that
is expected. The theme images differ, which shows the appearance switch changes rendering.

## Optional manual spot-check

Not required for spec-23A, and not recorded as executed. It remains the suggested check for later GUI steps on
a real desktop:

1. Start the app; confirm the welcome tab, menu, four regions, and status bar.
2. `Ctrl+Shift+N`: create a blank project; confirm the Overview and JSON tabs.
3. Open the Particles editor; confirm the toolbar Add and `Ctrl+N` both add a particle, and that `Ctrl+Shift+N`
   still opens New Project.
4. Create a ceria project; switch projects and confirm the last document is restored.
5. `Ctrl+S`, `Ctrl+Shift+S`, `Ctrl+R`, and Close; confirm the lock and last-saved values.
6. Open a second instance of the same project; confirm the read-only banner and disabled Save.
7. Change the file externally; confirm activating or saving offers Reload/Keep and never overwrites; Reload
   recovers.
8. Open Settings; change theme, density, font scale, high contrast, and reduce motion; confirm the
   change is visible and survives a restart.
9. Confirm a rejected future-major settings file is preserved and reported in the settings banner.
10. Use the command palette (`Ctrl+Shift+P`) and shortcut sheet (`F1`); reach every primary action by keyboard.
11. Open a recent project; confirm missing entries are disabled and removable.
12. Open **Build** on a sample project: create a build template, **Compile model**, preflight, build with `F5`,
    cancel a running build with `Shift+F5`, pick a template with `Ctrl+Shift+B`, deploy locally with helper
    scripts, and confirm build history/default marker survive restart without changing the project file.
13. Trigger a controlled test exception in a debug build; confirm the crash dialog, log entry, and exit code.

## Recording

A platform run is evidence only when its run ID, `head_sha`, platform, and conclusion are recorded with the
change. The Xvfb run is recorded here with its command, environment, date, steps, and image hashes; the
automated headless gates are recorded by CI run ID.

## Viewer hardware validation runbook (deferred/unverified)

The viewer implementation ships with deterministic CPU/software tests, SPIR-V structural validation, and
conditional Linux Mesa lavapipe Vulkan offscreen tests. Real Windows/Linux integrated-GPU behavior and macOS
GPU behavior are **not verified by CI** and remain deferred until a later owner/platform run records the evidence
below. macOS runs the normal **2D projection (software renderer)** mode; Metal is deferred behind the
backend-neutral seams and starts only after owner acceptance of recorded Vulkan verification or an explicit
waiver after build/SPIR-V/lavapipe evidence.

### Acceptance rounds

| Surface | Rows to run manually |
| --- | --- |
| OS/driver matrix | Windows 10/11, Ubuntu Linux (X11; Wayland if available), macOS (Apple Silicon preferred, Intel if available). Record OS/build, CPU, Vulkan loader/driver/device/adapter/API version on Windows/Linux, Avalonia/Silk versions, pass/fail, and macOS software-fallback status only. |
| Single full viewer | 10⁵ instanced spheres at 1280×800; 120 frames after warm-up; average FPS and p95 frame time; target ≥ 30 FPS on the reference integrated GPU; verify adaptive quality degradation and UI responsiveness. |
| Picking | 10⁵-node CPU ray picking; p95 < 50 ms across repeated picks. |
| Export/resize/DPI | Offscreen Vulkan image/staging readback at viewport and 4K, opaque and transparent PNG; resize and 100/150/200 % DPI without stale projection or clipped input; hidden/show and disposal. |
| Diagnostics and phase breakdown | Confirm the selected adapter is the expected hardware device (not llvmpipe) from **Settings → Viewer → Open diagnostics** (`Renderer report:`), which records adapter, vendor, driver, device type, device id, viewport, statistics, and the `scene`/`record`/`submitWait`/`readback` phase timings. **Show render statistics** shows counts, viewport, total time, and (Vulkan-only) phase timings, but not adapter identity. Record these at small, default, and large viewports, and capture a cell-only scene (12 edges, merged by the Vulkan renderer into 1 draw / 12 instances) as well as the 10⁵-atom scene to separate fixed queue/fence cost from pixel-scale readback/present cost. |
| Multiple instances | One full viewer plus two embedded previews (300×300, ≤ 2,000 atoms each) at ≥ 30 FPS full-viewer target; synthetic four-embedded-host window (300×300 each) recording device/queue/resource creation/disposal, frame times, GPU memory, repeated hide/show and 20 open/close cycles with no unbounded growth; per-preview ≤ 48 MB, full ≤ 500 MB, pool ≤ 800 MB; device-loss/fallback transition. |
| Deferred record | Record platform evidence below; until then no doc/test may claim verified hardware FPS or platform behavior. |

### Evidence record schema

Write one machine-readable `evidence.json` beside the PNG captures for each platform run. Required fields:

```json
{
  "schema": "viewer-platform-evidence/1",
  "dateUtc": "2026-12-28T00:00:00Z",
  "os": { "name": "Ubuntu Linux", "version": "24.04", "kernel": "...", "display": "X11" },
  "hardware": { "cpu": "...", "gpu": "...", "driver": "..." },
  "vulkan": {
    "loader": "libvulkan.so.1",
    "apiVersion": "1.3.x",
    "deviceName": "...",
    "adapterType": "integrated",
    "driverVersion": "..."
  },
  "software": { "avalonia": "12.1.6", "silkNet": "2.23.0", "dotSupport": "11.0.x" },
  "result": "pass",
  "singleFullViewer": {
    "atoms": 100000,
    "viewport": [1280, 800],
    "framesMeasured": 120,
    "averageFps": 0.0,
    "p95FrameMs": 0.0,
    "adaptiveQualityTriggered": false
  },
  "picking": { "nodes": 100000, "samples": 100, "p95Ms": 0.0 },
  "export": {
    "viewportPngSha256": "...",
    "transparentPngSha256": "...",
    "dpiScales": [1.0, 1.5, 2.0],
    "resizePassed": true
  },
  "multiInstance": {
    "fullPlusTwoPreviewsFps": 0.0,
    "fourPreviewWindowFrameMs": 0.0,
    "previewPeakGpuBytes": 0,
    "fullPeakGpuBytes": 0,
    "hideShowCycles": 20,
    "openCloseCycles": 20,
    "deviceLossTransition": "recovered-or-fell-back",
    "deviceCountAfterCycles": 0
  },
  "rendererReport": "Renderer report: mode=...; api=Vulkan; adapter=...; vendor=...; driver=...; deviceType=...; deviceId=...; viewport=...; stats=...; phases(ms) scene=... record=... submitWait=... readback=...",
  "images": [],
  "notes": "",
  "claimStatus": "deferred-unverified|verified-by-owner"
}
```

On macOS record the same OS/hardware/software fields with `"renderer": "software2d"` and mark GPU fields as
not applicable; do not include a Metal claim until a separately approved Metal slice-and-evidence run exists.

### Current recorded evidence in this change

Local Linux headless software/Vulkan tests pass; the manual `platform-ci` Ubuntu branch dispatch was not run, so
`platform-ci` is not declared for this change and `platform-ci:ubuntu` is not recorded. The local environment
provided the Vulkan loader and Mesa lavapipe, so `Mocassin.Rendering.Tests` exercised deterministic
software/CPU contracts and lavapipe-conditional offscreen Vulkan tests; these are not hardware-FPS evidence.
When the loader/ICD is absent, the Vulkan facts attach a static skip with the explicit `Vulkan unavailable` probe
reason instead of passing silently. MSAA/FXAA/SSAO and real hardware performance remain deferred/unsupported.
Windows/Linux real-GPU and macOS results remain **deferred/unverified**.
