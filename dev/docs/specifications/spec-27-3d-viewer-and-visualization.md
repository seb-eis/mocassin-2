# Spec 27 — 3D Viewer and Visualization

## Purpose

Make the model spatially understandable. The viewer renders the idealized crystal and its symmetry expansions,
shows migration paths and interactions, colors by parameterization values, connects selection to the rest of
the GUI, and embeds the same reusable viewer in editor preview surfaces.

## Scope

In scope: a cross-platform viewer for the cell, atoms, transitions, pairs, clusters, and parameterization
overlays; orbit/pan/zoom/focus camera controls; CPU ray picking and synchronized selection; styles and settings;
performance controls; PNG and scene-summary export; accessibility; a deterministic software 2D projection
fallback; and embedded preview replacement in the Sites, KMC transition, cluster, stable/unstable energy, and
Doping editors. Out of scope: editing geometry in 3D, trajectory/video/volume export, editing model/parameterization
data from the viewer, job-template/simulation geometric previews, loading result lattices from result/package
files, and model authoring (specs 24–25).

### Resolved backend and platform policy

- Native **Vulkan** renderer for Windows and Linux inside `Mocassin.Rendering` (Silk.NET.Vulkan 2.23.0), with
  offscreen color/depth targets and readback into immutable `RenderFrameImage` frames presented by the Avalonia
  host through a `WriteableBitmap` plus the shared overlay layer. V1 does not create a swapchain or load native
  window-surface extensions. Readback uses persistent host-visible mappings that prefer host-cached memory for
  staging, allocates one ownership-transferred pixel buffer per frame without a second immutable copy, and copies
  into the locked `WriteableBitmap` directly (contiguous when row pitches match, row spans otherwise). Adjacent
  compatible scene batches merge into one instanced draw while preserving draw order.
- The deterministic CPU **software 2D projection** backend is a first-class fallback on every platform and the
  normal mode on macOS. It uses the same scene, camera, picking, frame, and accessible summary contract.
- **No OpenGL backend** is implemented. The unused `Silk.NET.OpenGL` central pin is removed.
- **Metal is deferred.** No Metal package, interop, host code, or macOS GPU claim is included. Backend-neutral
  factory/session/frame contracts keep a future Metal backend additive. The Metal slice begins only after owner
  acceptance of recorded Windows/Linux Vulkan verification or an explicit waiver after build/SPIR-V/lavapipe
  evidence.
- Linux/headless deterministic tests, SPIR-V structural validation, and lavapipe-conditional offscreen Vulkan
  tests are sufficient for implementation. Real Windows/Linux hardware performance and device-loss/DPI/
  multi-instance behavior are deferred/unverified until recorded through the durable runbook in
  `platform-checklist.md` and ADR 0023; no CI check claims verified hardware FPS.

## Design

### 1. Layering and backend contracts

- `Mocassin.Rendering` has no dependency on `Core`, `Symmetry`, `Compilation`, `Packages`, Avalonia, or UI types.
  It owns the scene graph, camera, render-box clipping, mesh/material/instance contracts, CPU picker, software 2D
  backend, PNG writer, scene-summary export, and the replaceable backend/factory/session/frame contracts.
- `Mocassin.App.ViewModels` references `Mocassin.Rendering` for pure scene builders and viewer state;
  `Mocassin.App.Views` references Rendering only for the backend-neutral host and public factory registrations;
  the `AvaloniaRenderWindowRegistry` in `Mocassin.App.Views/Platform/` composes the public backend factories and
  per-window session services through Rendering's contracts. `Mocassin.App` composes the application services and
  editor/viewer view models. Views never reference `Silk.NET.Vulkan` or internal Vulkan device/pool/resource
  types.
- `ViewerModelService` is an additive read-only `Mocassin.Packages.Visualization` service. It validates/compiles a
  model snapshot with unrelated template/build failures excluded from gating, applies the selected
  parameterization template independently, projects geometry/energy/lattice occupancy, and generates default,
  selected job-lattice, or deterministic preview-lattice occupancy through the shared generator/preview seed.
- Scene builders are pure, deterministic, cancellable, and off-thread. All scene tags use typed
  `SceneTag?` values; unknown domains are inspector-only and never throw. `RenderFrameImage` is immutable BGRA
  premultiplied top-left data. The live path is `SubmitFrame` plus ordered `FrameCompleted` statuses with
  latest-wins/backpressure/hidden/resize/disposed rules; `CaptureAsync` is the serialized one-shot export path.

### 2. Scene content

- Cell edges and canonical P1 positions come from the structure/compiled snapshot. Stable sites are spheres;
  unstable sites are smaller translucent spheres. Colors use a deterministic species palette (colorblind-safe
  option) or site/parameterization energy values with a zero-neutral diverging palette and legend.
- Occupancy is the derived default building block or a selected job-template/config lattice (generated through
  the shared expander/supercell path); the Doping preview uses the deterministic preview-lattice variant. Result
  lattice loading is deliberately absent.
- KMC paths use the resolved reference path and symmetry-expanded paths with `None`, `Local`, `Full`, and
  `FullWithClip` modes. Dynamic linkers are arrowheads; static linkers are thin cylinders; `Full` periodic
  placements beyond the supported `[-2,2]` cell range are capped with a visible warning. Pair geometries are split
  cylinders colored by endpoint species or energy, with explicit chiral-partner markers/legend. Clusters use their
  geometry encodings for periodic offsets and surrounding markers/centre fans/polygons, with energy/status metadata
  and resolved/filtered/unresolved status preserved in tags, warnings, and summaries. The radial-shell preview uses
  additive `Offset`/`Cartesian` metadata on `EnergyNeighbourPoint`, a 3D cutoff shell/box, and effective-filter
  marking with warning text.
- Render box clipping is expressed in fractional coordinates. Guides/labels/indices/axes/view cube/scale bar are
  overlay primitives produced from the scene/camera/selection/viewport, not pickable backend geometry.

### 3. Camera, picking, and selection

- Right-handed `System.Numerics` camera with turntable orbit, pan, exponential dolly zoom, reset, frame all,
  frame selection, frame render box, and perspective/orthographic toggle. Persisted project camera settings apply
  when not the shipped placeholder; the unchanged default auto-frames without rewriting the project.
- CPU ray picking uses the scene primitives and returns the topmost typed `SceneTag`/hit point/instance. Hidden,
  inactive, and unpickable nodes are skipped; picking works identically in Vulkan and software 2D modes.
- Selection is per-viewer typed state with optional host-local adapters. Full-viewer selection publishes through
  the project selection bus/inspector and navigates to the owning editor; embedded preview selection syncs local
  rows only. Stale/deleted ids drop selection with an application-console notice; unknown tag domains remain
  inspector-only.
- Pointer/touch/keyboard mapping: left drag past 4 px orbits; click picks; middle/right drag pans; wheel zooms
  while over the viewport and marks the event handled; arrows orbit; `+`/`-` zoom; `R` resets; `F` frames
  selection/all; `Shift+F` frames all; `Escape` is not consumed. Cloud/shell modifier gestures (`Ctrl+R`,
  `F5`, `F1`, `Alt+Left/Right`, `Ctrl+Tab`, `Ctrl+W`, palette/dialog gestures) remain owned by the shell.
  Reduce-motion skips camera animation.

### 4. Styles and settings

- Project `viewSettings` stores camera, render box, background, and per-object styles keyed by stable object id.
  `ObjectStyle` gains optional additive `opacity` and `roughness` in `0..1`, validated with `PROJ021`;
  unspecified values preserve existing canonical bytes and unknown additional keys round-trip untouched.
- View-settings writes use the dedicated non-undo `ProjectEditor`/`ProjectDocument`/coordinator path
  (`ProjectChangeKind.ViewSettings`), mark dirty, preserve current view settings across model undo/redo, do not
  change the model hash/cache, and are refused in read-only sessions. Camera gestures coalesce (~250 ms) and
  flush before save/close/autosave; style/reset edits commit immediately.
- App-local `mocassin.settings` gains an additive `viewer` block: quality/full and embedded preview presets,
  render stats, axes/view cube, atom/bond/arrow scales, labels, lighting preset, colorblind palette, default
  background, and named presets (`Structure`, `Transitions`, `Interactions`, `Publication`). The reader also
  accepts `msaa`/`fxaa`/`ssao` flags for compatibility, but those effects are **deferred/not applied** and the
  backends report them unsupported. Presets/reset update only app-local presentation fields and never project
  styles/camera. The full viewer exposes applied controls in **Settings → Viewer** and a resizable settings/legend
  panel; the shared settings-aware scene service is threaded through the production embedded editor factories, so
  embedded previews consume the embedded quality setting and refresh open previews when it changes.

### 5. Performance and embedded instances

- Atoms/cylinders/arrows are instanced; static geometry is cached by model snapshot/category/occupancy; quality
  levels select mesh subdivision/LOD/impostor spheres. Embedded previews default to low quality and reduced
  labels. Deterministic proxy tests cover instance/node counts, cache reuse, LOD, and byte estimates.
- Each window shares one `IRenderWindowSession`/device pool via leases; each viewer instance owns independent
  scene/camera/selection/style/loading/fallback state and per-instance resources. Budgets: full viewer ≤ 500 MB,
  preview ≤ 48 MB, pool ≤ 800 MB, at most four visible GPU leases per window; hidden/disposed hosts release
  leases/resources immediately, last-lease disposal destroys the shared device, and show acquires a fresh lease.
- Camera interaction, wheel zoom, and animation use a paced single-flight host session: at most one live frame is
  in flight, rapid camera changes coalesce, and the newest camera is submitted after each completion so completed
  frames are presented continuously instead of superseded by input cadence. The host submits once per gesture and
  does not duplicate view-model pushes.
- Live render statistics expose the frame viewport and draw/instance/cull/upload counts; the Vulkan backend also
  reports scene, command-recording, submit/fence-wait, and readback phase timings (the software backend leaves
  these phases zero). Backend capabilities expose the selected adapter name, vendor, driver version, device type,
  and device id; **Open diagnostics** (available in all renderer modes) writes the adapter identity (when known),
  viewport, statistics, and phase values to the Application console so hardware adapters can be distinguished from
  CPU/software adapters such as llvmpipe.
- Hardware 10⁵-atom FPS, picking p95, 4K readback/DPI, multi-instance memory/FPS, and device-loss measurements
  are deferred/unverified platform evidence; deterministic proxies and lavapipe-conditional Vulkan tests prove
  logic/lifecycle only.

### 6. Export and accessibility

- PNG export captures the active scene at configurable resolution up to 4K, opaque or transparent (width/height
  and transparent-background controls in the full viewer), composes the same overlay model/renderer used live
  (labels/indices/guides/selection/legend, drawn into both live and exported frames), and writes through the
  storage seam. Live-only hover/status/focus/banner/chrome is excluded.
- Deterministic `viewer-scene-summary/1` JSON exports project/model/overlay/occupancy/camera/render-box/categories/
  counts/selection/styles/renderer/fallback information with stable ordering and no timestamps.
- Every viewer control is one focus stop with a role/name, HelpText, and textual summary. State never depends on
  color alone. macOS software mode is a normal mode; Windows/Linux fallback shows a diagnostic banner with an
  "Open diagnostics" action that writes a structured renderer report to the Application console.

### 7. Embedded preview replacement

The four old 2D preview controls (`CellSiteProjectionControl`, `KineticPathProjectionControl`,
`ClusterMiniPreviewControl`, `EnergyRingDiagramControl`) and old 2D geometry state/helpers are deleted outright.
Embedded `ViewerControl` instances replace them in the Sites detail (candidate `StructureSceneSource` with
candidate site metadata/tags/highlighting), KMC transition detail (`TransitionSceneSource` from the supplied
preview), cluster detail (`ClusterSceneSource`), stable/unstable energy radial shell
(`EnergyShellSceneSource` with additive Cartesian/Offset), and a new Doping auxiliary preview card
(`LatticePreviewSceneSource` over the deterministic preview-lattice occupancy). Numeric tables/summaries/help
text remain authoritative; embedded clicks sync local rows only, and editors expose an explicit "Open in 3D
viewer" path. Job-template/simulation geometric previews remain deferred.

## Interfaces and contracts

- `IRenderBackend`, `IRenderBackendFactory`, `IRenderBackendLease`, `IRenderWindowSession`,
  `IRenderWindowSessionService`, `RenderBackendPolicy`, `RenderWindowSessionService`, `VulkanBackendFactory`, and
  `Software2DRenderBackendFactory` are the backend-neutral lifecycle/selection surface.
- `Scene`, `SceneNode`, `SceneTag`, `Camera`, `RenderBox`, `Lighting`, `Mesh`, `InstanceBuffer`,
  `Picker`, `RenderFrameImage`, `PngFrameWriter`, and `SceneSummary` are the rendering contract.
  `RenderStatistics` carries the additive frame viewport and scene/command-recording/submit-wait/readback phase
  timings; `RenderBackendCapabilities` carries the additive selected adapter `DeviceType` and `DeviceId`.
- `ViewerModelService`/`ViewerModelRequest`/`ViewerModelResult`/snapshot records are the read-only Packages
  visualization contract.
- Full viewer: project-scoped `model.viewer` document (`ViewerDocumentViewModel`/`ViewerDocumentView`), explorer
  node `project.viewer`, command `model.open.viewer` ("Show: 3D Viewer"), `ViewerNavigationTargetProvider` for
  "Show in 3D", inspector contributor, and readable state/legend/fallback controls.
- Embedded previews: `ViewerInstanceViewModel` + `ViewerControl` in compact mode with no persisted camera/chrome.

## Acceptance criteria

- Ceria renders with canonical atoms, cell frame, site styling, selection tags, and occupancy.
- Transitions show reference/symmetry-expanded paths with dynamic/static styling; pairs/clusters show energy
  metadata/chiral markers; overlays have legend and deterministic layout.
- Picking returns the correct typed tag; selection syncs with tree/editor/inspector/navigation and stale ids drop
  with a console notice.
- Styles/settings persist across save/reopen; unknown keys survive; view settings are non-undo, survive model
  undo/redo, and are refused read-only.
- PNG/export and scene-summary output are deterministic for a fixed software scene/camera; software fallback
  remains usable when a GPU backend is unavailable; macOS normal software mode has no error banner.
- All four old 2D controls and their old state types are absent; Sites, KMC, cluster, stable/unstable, and Doping
  previews use embedded `ViewerControl`/typed sources with authoritative text/tables retained.
- Multiple instances in one window/tab remain state-isolated, share the per-window session/device pool, respect
  budgets, release leases when hidden/disposed, and reacquire safely; live frames are latest-wins, and one
  Vulkan context loss recreates the shared device pool before fallback on a second failure. During continuous
  interaction the paced host presents completed frames continuously while coalescing the latest camera, and one
  gesture submits one live frame. Render statistics and diagnostics expose the selected adapter identity,
  viewport, and frame phase timings.
- MSAA/FXAA/SSAO are explicitly deferred/unsupported in this scope; settings flags are compatibility-only and do
  not change rendered output.
- Platform CI: existing Ubuntu headless runs all tests; Windows/macOS platform steps run Rendering tests; Ubuntu
  manual dispatch conditionally enables lavapipe. Hardware FPS/picking/memory/device-loss claims remain explicitly
  verified only by a later recorded platform run.

## Test strategy

| Test | Assertion |
| --- | --- |
| `ViewerSceneBuilderTests` | Ceria atom/cell counts, clipping, candidate site metadata, labels/guides |
| `ViewerSymmetrySceneTests` | Transition/pair/cluster builders and typed tags from supplied previews |
| `ViewerEnergyOverlayTests` | Template bounds/legend and stale/unavailable overlay fallback |
| `ViewerPickingSelectionTests` | CPU pick, typed tag selection, inspector/stale handling |
| `ViewerCameraTests` | Matrices, framing, placeholder auto-frame, non-undo persistence/read-only |
| `ViewerStyleSettingsTests` | App-local viewer settings/presets, opacity/roughness round-trip, `PROJ021` |
| `ViewerDocumentAndAccessibilityTests` | Document/tab/explorer/command/Show-in-3D/inspector/accessibility |
| `ViewerHostPresentationTests`, `ViewerHostPacingTests` | Latest frame, stale sequence drop, hidden/resize lease release, disposed safety; paced single-flight presentation, persistent-drop retry safety, one submission per gesture, allocation-free present copy, adapter-ready status |
| `ViewerRenderDiagnosticsTests` | Render stats viewport/phase text and diagnostics adapter/vendor/driver/device type/device id/viewport/phase report |
| `ViewerFallbackExportTests` | Software fallback, PNG/summary determinism, overlay/legend composition, live hover exclusion |
| `ViewerMultiInstanceTests`, `ViewerSceneConcurrencyTests`, `ViewerPerformanceTests` | Isolation, races/cache, instancing/budgets |
| `EmbeddedPreviewReplacementTests`, `EmbeddedViewerLifecycleTests` | Old types/controls absent; production-factory embedded viewers receive app-local embedded quality; row switches/close dispose viewers and unsubscribe quality events |
| `RenderBackendFrameContractTests`, `RenderWindowSessionTests`, `RenderBackendPolicyTests` | Live-frame/lease/pool/fallback semantics |
| `ShaderResourceTests`, `VulkanBackendTests` | SPIR-V structure/hashes; lavapipe-conditional probe/offscreen/resize/capture, renderer-creation failure completion; adapter identity exposure, adjacent-batch merging, one-frame-buffer live allocation, hardware-over-CPU device scoring |
| `EnergyStableFilterTests`, `ViewerSymmetrySceneTests` | Staged/effective radial-shell filter mapping across disabled rows, 3D cutoff shell |
| `ViewerModelServiceTests`, `EnergyNeighbourPointTests` | Snapshot/occupancy/overlay and additive point metadata |
| `RenderingBoundaryTests` | Rendering has no project references/Avalonia/model tokens and only the allowed Vulkan package; Views has no Vulkan package/native types; required project edges; seeded positive control |

## Dependencies

- Specs 03–05 model/energy contracts, spec 09 parameterization apply, spec 10 supercell/preview, spec 23A settings,
  specs 24A/24B/25 editor surfaces and navigation/inspector seams.
- ADR 0023 supersedes ADR 0006's backend/spike/Metal-fallback parts; ADR 0006 decision text remains unchanged.
- `Silk.NET.Vulkan` 2.23.0 (MIT) is referenced only by `Mocassin.Rendering`; no Vulkan SDK/runtime is
  redistributed. The Vulkan loader is supplied by the OS/driver; Linux tests may use Mesa lavapipe.

## Deferred/open questions

No open design questions remain. Deferred owner/platform work: record real Windows/Linux Vulkan hardware
verification (or explicit waiver) before the Metal slice; decide and run the manual `platform-ci` Ubuntu lavapipe
branch dispatch if a `platform-ci` declaration is required. Until then `platform-ci` is not declared.
