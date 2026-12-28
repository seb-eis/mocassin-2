# ADR 0023 — Reusable Viewer Embedding and Render Backend

- **Status:** Accepted
- **Date:** 2026-12-28
- **Supersedes:** ADR 0006 for the renderer backend, spike-gate, and Metal/Veldrid fallback decisions
- **Deciders:** Project owner

## Context

Spec 27 requires a cross-platform 3D viewer for the cell, atoms, transitions, pairs, clusters, and
parameterization overlays, plus editable selection synchronization and deterministic export. The original
HelixToolkit/SharpDX viewer was Windows-only. ADR 0006 proposed an OpenGL-first backend with a two-week
cross-platform spike and a Veldrid/Metal fallback; the owner subsequently replaced that backend direction and
required the viewer to be reusable and embedded in existing editor preview surfaces.

## Decision

### Renderer and platform policy

- `Mocassin.Rendering` stays model-free and Avalonia-free and owns the scene graph, camera, CPU picking,
  software 2D projection backend, PNG encoder, scene-summary export, and backend-neutral contracts.
- The native backend for Windows and Linux is **Vulkan** (Silk.NET.Vulkan 2.23.0) using offscreen color/depth
  targets and readback into immutable BGRA `RenderFrameImage` frames. V1 does not create a swapchain or load
  native window-surface extensions.
- The shared CPU **software 2D projection** backend is a first-class fallback on every platform and the normal
  renderer on macOS. On macOS it is shown as "2D projection (software renderer)" with explanatory help text, not
  an error banner. On Windows/Linux an unavailable or lost Vulkan device falls back to the software backend with
  a diagnostic banner/action.
- **No OpenGL backend** is implemented and the unused `Silk.NET.OpenGL` central package pin is removed.
- No Vulkan SDK or Vulkan runtime is redistributed; Windows uses the installed `vulkan-1.dll` and Linux uses
  `libvulkan.so.1`/Mesa lavapipe. Shaders are GLSL 4.50 sources with checked-in precompiled SPIR-V resources and a
  documented offline regeneration command; normal builds and runtime need no shader compiler.
- **Metal is deferred.** No Metal package, interop, host code, or macOS GPU claim is added now. The public
  `IRenderBackend`, `IRenderBackendFactory`, render-window session/lease, capability, and frame contracts are
  backend-neutral. A future Metal slice adds a backend module/factory behind the existing seams without changing
  scene/camera/picking, view-model, embedded-preview, or host signatures.

### Reusable viewer and per-window ownership

- `ViewerInstanceViewModel` and `ViewerControl` are reusable per-instance components with independent scene,
  camera, selection, hover, style, loading, fallback, cancellation, and disposal state. The full viewer is the
  project-scoped `model.viewer` document; embedded previews are direct controls in editor cards/panels.
- App composition registers one `IRenderWindowSessionService` (`RenderWindowSessionService` in Rendering) keyed
  by a stable per-TopLevel `RenderWindowId` from `AvaloniaRenderWindowRegistry`. Each host acquires an
  `IRenderBackendLease` after a per-window `ViewerWindowScheduler` admission decision. Leases in one window share
  an internal Vulkan device pool/queue; each lease owns per-instance images, buffers, command lists, and
  resources. Hidden/disposed hosts release their lease immediately; disabling the last lease destroys the pool
  device and a later show acquires a fresh lease.
- Budgets and concurrency are bounded: full viewer ≤ 500 MB, embedded preview ≤ 48 MB, per-window pool ≤ 800 MB,
  at most four visible GPU leases per window, with degradation to software fallback. No static/global mutable
  render state exists.

### Preview replacement and v1 scope

- The four old 2D preview controls (`CellSiteProjectionControl`, `KineticPathProjectionControl`,
  `ClusterMiniPreviewControl`, `EnergyRingDiagramControl`) and their 2D geometry view models/helpers are deleted.
  Embedded `ViewerControl` instances replace them in Sites, KMC transition, cluster, stable/unstable energy, and a
  new Doping preview card. Numeric tables/summaries/help text remain authoritative; embedded clicks sync local
  rows only, while full-viewer selection navigates to editors.
- Editing geometry in 3D, trajectory/video/volume export, shadows, SSAO, GPU/id picking, box-select, trackball,
  job-template/simulation geometric previews, and loading result lattices from `.mcs`/`.msr`/`.msl` are out of
  scope for v1.
- Project `viewSettings` remains the sole viewer project write (camera, render box, background, per-object
  styles), through a non-undo `ProjectEditor`/`ProjectDocument`/coordinator path that marks dirty, never changes
  the model hash, survives model undo/redo, and is refused in read-only sessions. App-local viewer preferences
  live in the additive `mocassin.settings` `viewer` block.

### Verification and deferred hardware validation

- Linux/headless deterministic evidence is sufficient for implementation: CPU/software scene/camera/picking/
  export tests, live-frame/session/lease tests, SPIR-V structural validation, and lavapipe-conditional offscreen
  Vulkan tests. Existing Ubuntu CI runs the complete suite; Windows/macOS platform steps add
  `Mocassin.Rendering.Tests` (macOS software-fallback only). An Ubuntu-only conditional `mesa-vulkan-drivers`
  setup exists in the manual `platform-ci` dispatch; `platform-ci:ubuntu -> pass` is recorded only if that actual
  branch dispatch is run. It is **not declared** for this implementation freeze because no branch dispatch was
  run; the local environment run is deterministic/software + lavapipe verification only.
- Real Windows/Linux integrated-GPU validation (10⁵ spheres ≥ 30 FPS, picking p95 < 50 ms, 4K/transparent
  readback, DPI/resize, multi-instance memory/FPS, device-loss) is **deferred/unverified** until recorded as
  platform evidence using the durable runbook/evidence schema in `platform-checklist.md`. No docs or tests claim
  verified hardware FPS or platform behavior from CI.
- MSAA, FXAA, and SSAO are explicitly deferred/unsupported in this implementation: their app-local settings flags
  are parsed for compatibility but not applied; backend capabilities report them unsupported and live/capture
  frames use single-sample targets. Numeric simulation budgets/preview quality still degrade/fallback through the
  per-lease scene budget check and Software2D fallback path.
- Vulkan instancing, static mesh caching, per-scene instance buffers, and associated shaders are implemented with
  checked-in SPIR-V; device loss triggers at most one shared pool recreation per window session before the host
  falls back to Software2D. Individual Vulkan tests skip explicitly with a `Vulkan unavailable` reason when the
  loader/ICD is absent rather than passing silently.
- The deferred Metal slice starts only after the owner accepts recorded Windows/Linux Vulkan verification or
  explicitly waives the real hardware run after build/SPIR-V/lavapipe evidence. A future macOS GPU failure or
  unverifiability stops and returns to the owner.
- The throwaway measurement/spike harness, if used, lives only under `.tmp/prototypes/viewer-spike/` (or a parked
  throwaway branch linked from evidence), follows `prototypes.md`, is never merged to `main`, and is deleted or
  parked with its disposition recorded. The durable runbook and evidence schema live in the repository docs, not
  in `.tmp`.

## Consequences

**Positive**

- One backend-neutral scene/picking/host contract supports Vulkan, software fallback, and a later Metal backend.
- The viewer is reusable across full-document and embedded editor surfaces with isolated per-instance state.
- Deterministic CPU/software tests and SPIR-V validation keep CI independent of GPU hardware.
- No OpenGL or Metal dependency is required now.

**Negative / deferred**

- Real Windows/Linux hardware GPU performance and device-loss behavior remain unverified until a manual platform
  run is recorded.
- macOS GPU rendering is not available until a future Metal slice after the Vulkan verification trigger.
- Offscreen Vulkan compositing copies readback frames through Avalonia bitmaps rather than a native swapchain;
  this is acceptable for v1 and can be optimized later behind the same interface.

## Alternatives considered

- **OpenGL-first (ADR 0006):** rejected because OpenGL is deprecated on macOS and the owner chose native Vulkan
  on Windows/Linux plus software fallback.
- **Native swapchain presentation in v1:** rejected for initial scope because of windowing/DPI/surface-extension
  complexity; offscreen compositing works identically in headless/lavapipe and multi-instance hosts.
- **Implement Metal now:** rejected because Vulkan verification is incomplete and no macOS GPU validation is
  available; backend-neutral seams prepare it without shipping unverified code.
- **Keep old 2D preview controls as fallback:** rejected; the shared software 2D backend is the only fallback and
  duplicate preview geometry paths are removed.
