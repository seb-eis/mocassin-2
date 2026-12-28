# Design 27 — 3D Viewer and Visualization

- **Change:** `change/27-3d-viewer`
- **Base:** `main` at `daae21ca8c458d3183adb3f0b927b57274d6af1f`
- **Specification:** [spec 27](../specifications/spec-27-3d-viewer-and-visualization.md)
- **Extras:** `design-review` (owner's standing choice); `platform-ci` is declared only if the manual Linux lavapipe/Vulkan branch dispatch is run (§1.4/§8.1)
- **Status:** frozen design for review; no implementation yet. This note is working-only and is deleted before the merge.
  The owner's decisions on the design questions are recorded in §1.4 and §9.3.

This design resolves the spec-27 contract, layering, scene content, camera/picking, styles/settings, performance,
export, UI integration, tests, and deferred scope. It also incorporates the owner requirement that the viewer be a
reusable, independently stateful component that can be embedded at multiple places in the UI, replacing the
existing editor 2D geometric previews. Where the specification and current APIs disagree, the resolution is stated
in §3.6 and the affected normative pages listed in §8.4.

## 1. Change boundary, ordered commits, and measurement/prototype strategy

### 1.1 Scope

In scope for this change:

- `Mocassin.Rendering`: backend-independent scene graph, camera, render-box clipping, lighting, material/mesh/
  instance contracts, CPU ray picking, a software 2D projection backend, PNG encoding, scene-summary export, and
  the replaceable backend seam.
- A new additive read-only `Mocassin.Packages` `Visualization` service that returns compiled/parameterized
  scene-model data (applied pair/group/site energies, default/job-lattice occupancy) without changing `.msl`
  or any scientific algorithm.
- Pure model-to-scene builders in `Mocassin.App.ViewModels/Viewer/Scene/**` using `Core`, `Symmetry`, and the new
  Packages read-only snapshot.
- A reusable `ViewerInstanceViewModel` and `ViewerControl` with independent per-instance state, embedded compact
  mode and full-document mode, plus a full `model.viewer` project document, explorer node, `model.open.viewer`
  command, inspector contribution, "Show in 3D" navigation, per-object/global styles, camera persistence,
  software 2D fallback, and renderer-unavailable diagnostics.
- The native Vulkan backend (Windows/Linux) inside `Mocassin.Rendering` with the model-free/Avalonia-free
  `IRenderBackend`/surface contract, and the Avalonia host (`AvaloniaRenderHost`) in `Mocassin.App.Views`
  presenting both Vulkan and software frames. No OpenGL backend is implemented. On macOS the viewer/previews use
  the software 2D projection fallback with a clean status/help text and no Metal dependency/interop now.
- Replacing the current 2D preview controls with embedded compact viewer instances:
  `CellSiteProjectionControl`, `KineticPathProjectionControl`, `ClusterMiniPreviewControl`, and
  `EnergyRingDiagramControl`; plus an embedded preview in the Doping auxiliary preview panel. The old controls are
  removed outright, not retained as the fallback; the shared software 2D projection backend is the fallback for
  every viewer instance.
- Additive project view-settings schema/editing/validation for style keys (`opacity`, `roughness`, background,
  render box), app-local global viewer preferences, and the related documentation/specification updates.

### 1.2 Deferred / non-goals

- Editing geometry or any model/parameterization/building-block data in 3D. The viewer never invokes a model
  editor or model mutation. Only `viewSettings` (camera, render box, background, per-object styles) may be
  persisted by the viewer through the dedicated view-settings path in §5.1; that path cannot change the model
  hash and is disabled in read-only sessions.
- Trajectory playback/animation, video/frame-sequence export, and volume rendering.
- Shadows, SSAO (optional per spec), transparency sorting beyond simple alpha, and advanced materials.
- Spec-28 run monitoring/analysis selection links and live result overlays.
- Loading a result lattice from `.mcs`, `.msr`, or a compiled `.msl` lattice payload. Spec 20/22 readers are not
  implemented; no 3D code parses those formats. Occupancy modes in v1 are **Default building block** and
  **Selected job-template/config lattice** (generated through the shared `JobTemplateExpander` +
  `SupercellGenerator` path). Result-lattice loading is the explicit hand-off boundary to spec 20/28.
- GPU/id-color picking pass, box-select, trackball/walk modes; CPU ray picking and Ctrl multi-select are required,
  id pass is deferred until picking measurements justify it.
- No OpenGL backend at all. Metal is a later slice after Vulkan on Windows/Linux is verified: no Metal packages,
  interop, host code, or macOS GPU claim is added now; the backend/host seam is kept Metal-ready and the deferred
  Metal plan/criteria are recorded in ADR 0023/roadmap/risks (see §1.4 and §2.3).
- Adding 3D previews to job-template expansion or simulation detail/config cards; those previews remain
  table/text-only in this change. The selected job lattice is viewable in the full viewer occupancy selector;
  the Doping preview shows its own requested preview lattice (§3.1), not the selected job-template lattice.
  Re-evaluate after embedded previews ship.

### 1.3 Ordered commits/slices

The branch keeps the design note as the first commit, then implements in vertically testable commits:

1. **Design freeze** — `dev/docs/design/27-3d-viewer.md` only (this commit).
2. **Deferred measurement runbook and Linux/headless deterministic evidence** — record the durable hardware
   measurement runbook/evidence schema in `dev/docs/development/platform-checklist.md` and ADR 0023, and record
   deterministic Linux/headless software evidence and proxy/benchmark results in ADR 0023/merge evidence. If a
   throwaway `.tmp/prototypes/viewer-spike/` harness is used for that evidence, it is explicitly throwaway and
   never merged; its location/disposition (deleted or parked on a clearly named throwaway branch linked from the
   record) is stated per `prototypes.md`. This is not a blocking gate: GPU host/viewer and preview-replacement
   commits proceed under deterministic headless/software tests and benchmarks (see §1.4).
3. **Core view settings and edit semantics** — additive `ObjectStyle` optional `opacity`/`roughness`, converter/
   manifest/schema/docs/fixtures, `ProjectEditor` view-settings operations, non-undo
   `ProjectDocument.ApplyViewSettings`/coordinator path, preservation across model undo/redo, and `PROJ021`
   validation. Tests and docs in the same commit.
4. **`Mocassin.Rendering` core** — contracts, math, camera, scene graph, CPU picker, software 2D backend, PNG
   writer, scene summary, backend selection seam; new `Mocassin.Rendering.Tests` project; PublicAPI and ApiCompat
   baseline update.
5. **Packages visualization snapshot** — additive `Mocassin.Packages/Visualization` read-only model/job-lattice
   service with tests. No renderer or Avalonia dependency.
6. **Viewer view-model, scene builders, settings, selection** — scene builders for ceria/cell/sites/transitions/
   pairs/clusters/overlays/guides, `ViewerInstanceViewModel` lifecycle/state, app-local `viewer` settings block,
   project-object selection bus, view-settings writer, `ViewerDocumentViewModel`/navigation/commands/explorer/
   inspector seams, and unit/headless VM tests.
7. **Vulkan backend, Views host and full viewer** — native Vulkan backend/offscreen composition in
   `Mocassin.Rendering` (Silk.NET.Vulkan pinned; shader/SPIR-V resources; device/queue/offscreen targets/
   synchronization/capture), `AvaloniaRenderHost` presenting Vulkan and software frames, software fallback
   surface, input controller, overlays/legend/fallback status/diagnostics report, `ViewerControl` and
   `ViewerDocumentView`, export commands, accessibility; headless software baselines plus lavapipe-conditional
   Vulkan offscreen tests. Not gated on manual Windows/macOS hardware evidence.
8. **Embedded preview replacement** — reuse `ViewerControl`/`ViewerInstanceViewModel` in Sites, KMC transition,
   cluster, stable/unstable energy, and Doping preview; delete the four old 2D controls and update their tests,
   baselines, and editor specs; add multi-instance lifetime/independence/isolation/performance tests. Not gated on
   manual Windows/macOS hardware evidence.
9. **Documentation and final sync** — each prior slice commits its directly changed normative/spec/ADR/API docs
   with its code/tests (§8.4); this slice updates cross-cutting status/user-guide pages (`AGENTS.md`, `README.md`,
   `dev/docs/specifications/README.md`, ADR 0023/0006 metadata, deferred hardware-validation record), merges
   current `main`, runs `./tools/check-api-compat.sh` and `./tools/verify.sh all --require` once, freezes.

### 1.4 Prototype/measurement strategy and platform validation (owner decision on spec §9 / ADR 0006)

**Owner decision (recorded).** Implement a native **Vulkan** renderer for Windows and Linux, with the shared
software 2D projection backend as fallback everywhere; **no OpenGL backend** in this change. On **macOS** use the
software fallback now and prepare cleanly for a deferred native Metal backend (no Metal package/interop/host code
or macOS GPU claim). Linux/headless deterministic evidence is sufficient for now; Vulkan host/backend and
preview-replacement commits are **not blocked** on Windows/macOS real-hardware prototype evidence. Implement the
full viewer and preview replacements under deterministic headless/software tests, SPIR-V validation, and
lavapipe-conditional Vulkan offscreen tests. Record Windows/Linux hardware performance/behavior validation
(30 FPS, < 50 ms picking, < 500 MB GPU, real Vulkan device/loader/device-loss/resize/DPI behavior, and
multi-instance GPU behavior) as **deferred/unverified for release/prototype**; no docs or tests may claim verified
hardware FPS or platform behavior on CI. Keep the durable measurement runbook and the shared software 2D
fallback. `platform-ci` remains headless-only and is not a hardware validation substitute.

**Durable measurement runbook (not a `.tmp` artifact).** The durable hardware measurement runbook and evidence
schema live in `dev/docs/development/platform-checklist.md` and ADR 0023; they are not claimed to live in `.tmp`
or on an unmerged branch. Any one-command throwaway harness used to gather local Linux/headless evidence lives
under `.tmp/prototypes/viewer-spike/` (or a clearly named throwaway branch) and follows `prototypes.md`: it is
marked throwaway, never merged to `main`, and at the end of the prototype its answer/evidence is recorded in ADR
0023/merge evidence and the harness is deleted or parked with its branch/location linked from the record. The
durable runbook defines what a later hardware run must record:

- **OS/driver matrix:** Windows 10/11, Ubuntu Linux (X11; Wayland if available), and macOS (Apple Silicon
  preferred; Intel if available). Record OS/build, CPU, Vulkan loader/driver/device/adapter string and API version
  on Windows/Linux, Avalonia/Silk versions, and pass/fail; macOS records software-fallback status only. Ubuntu
  headless CI runs deterministic CPU/software tests always; Mesa lavapipe/software-Vulkan offscreen tests run when
  the loader/ICD is available (manual `platform-ci` dispatch or existing conditional step) with no hardware-FPS
  claim. macOS runs headless software-fallback tests.
- **Single full viewer:** 10⁵ instanced spheres at 1280 × 800, 120 measured frames after warm-up; average FPS and
  p95 frame time; target ≥ 30 FPS on the reference integrated GPU; adaptive quality degradation keeps the UI
  responsive when the target is missed.
- **Picking:** CPU ray pick against the 10⁵-node scene; p95 < 50 ms over repeated picks.
- **Export/resize/DPI:** offscreen Vulkan image/staging-buffer readback at viewport and 4K, opaque and transparent;
  PNG write; resize and DPI changes at 100 %, 150 %, 200 % without stale projection or clipped input; hidden/show
  and disposal of device resources.
- **Multiple embedded instances:** one full viewer plus two embedded preview hosts (300 × 300, ≤ 2,000 atoms each)
  visible simultaneously at ≥ 30 FPS full-viewer target; a synthetic 4-embedded-host window (300 × 300 each)
  recording device/queue/resource creation/disposal, frame times, and memory; repeated hide/show and 20
  open/close cycles with no unbounded GPU object/device growth; total preview GPU memory within the preview budget
  (§6.1); Vulkan device-loss/fallback transition.
- **Deferred validation record:** hardware results are later recorded as platform evidence (OS, GPU/driver,
  Vulkan loader/device/API, measurements, PNG SHA-256) in the platform checklist/ADR 0023 and merge/evidence
  notes. Until such a run is recorded, those hardware results stay explicitly unverified; CI passes only prove
  deterministic software/headless behavior, SPIR-V/CPU logic, and lavapipe-conditional offscreen behavior.

**macOS direction (owner decision).** macOS uses the shared software 2D projection backend for now, shown as a
normal "2D projection (software renderer)" mode/status with explanatory help text, not a failure/error banner.
No Metal packages, Metal host/interop code, or macOS GPU support are added or claimed. Metal is prepared for via
the backend-neutral contracts (§2.3) and deferred until Vulkan on Windows/Linux is verified; the trigger criteria
and deferred Metal plan are recorded in ADR 0023/roadmap/risks. The owner has no Mac for manual validation and
GitHub arm64 macOS runners expose only a paravirtual Metal device, so macOS GPU validation is explicitly not
claimed. A later macOS GPU failure/unverifiability stops and returns to the owner; no hardware result is assumed.

**Implementation progression.** After design review, all slices (commits 3–9, including the Vulkan backend/host,
full viewer, and embedded preview replacement) proceed under deterministic headless/software tests,
SPIR-V/validation checks, and lavapipe-conditional Vulkan offscreen tests; no manual hardware gate is required
now. The scene/camera/picking/UI layers and host presentation seam are backend-neutral so a later Metal backend
changes only a backend adapter and capabilities, not viewers/previews/scene builders.

**Vulkan verification and Metal trigger (resolved).** Vulkan is verified in stages: (1) deterministic CPU/software
tests always run; (2) shader/SPIR-V structural validation and CPU backend logic run in the normal suite; (3) Linux
Mesa lavapipe/software-Vulkan offscreen Vulkan tests run when the loader/ICD is available via the existing
`platform-ci` manual dispatch (or existing Ubuntu runner step; no new gate/job), exercising instance/device
creation, pipeline/shader modules, instanced offscreen render, synchronization, readback, resize, and fallback;
(4) Windows runner checks compile, loader probe, and conditional software/offscreen Vulkan tests where a driver
exists, but GitHub Windows runners likely lack hardware Vulkan; (5) real Windows/Linux integrated-GPU hardware
validation remains an explicit owner/platform manual step recorded as platform evidence (not claimed by CI). The
later Metal slice is triggered only after Vulkan on Windows/Linux is verified: owner acceptance of recorded
Windows/Linux hardware evidence (or an explicit owner waiver of a hardware run after build/compile, SPIR-V
validation, and Linux lavapipe offscreen tests pass). Until that trigger, Metal remains deferred; no macOS GPU
support is claimed. The durable runbook above records how Windows/Linux hardware evidence is captured; if a
Windows/Linux hardware run is needed to call Vulkan "verified", it is recorded as an owner/platform step, not a CI
claim.

**CI/platform step notes and `platform-ci` declaration (no new gate/job).** Existing automatic CI stays Ubuntu
headless and runs `Mocassin.Rendering.Tests` through the solution test step. The existing `.github/workflows/ci.yml`
`dotnet` job's non-Ubuntu platform steps currently run only Packages/Results/CLI/App tests; this change adds a
`Platform tests - rendering` step after the App platform tests for `matrix.os != 'ubuntu-latest'` running
`dotnet test src/dotnet/Mocassin.Rendering.Tests/Mocassin.Rendering.Tests.csproj -c Release --no-build`, and an
Ubuntu-only conditional setup step in the existing Ubuntu job (guarded by `github.event_name == 'workflow_dispatch'`
or an explicit lavapipe probe) that enables/installs `mesa-vulkan-drivers` when available before running
`Mocassin.Rendering.Tests` Vulkan offscreen tests. No new job or gate is added and `tools/gates.env` is unchanged.
`platform-ci` is the existing single manual branch dispatch: **this change declares `Extras: design-review,
platform-ci` and records `platform-ci:ubuntu -> pass` only if the owner runs that Linux lavapipe dispatch** (add
`windows`/`macos` targets to the entry only if those headless dispatches are also run; macOS dispatch runs
headless software-fallback tests, Windows compiles/tests/probes Vulkan without requiring hardware). If no manual
dispatch is run, `platform-ci` is not declared and the evidence records lavapipe/Vulkan tests as skipped/unavailable;
tests must skip/record "Vulkan unavailable" honestly when the loader/device is absent (no fake pass and no
hardware-FPS claim). Any workflow/test-runner step adjustments are made in the change branch and recorded, not as
a new gate.

## 2. Renderer contract and layering

### 2.1 Project/assembly placement

`Mocassin.Rendering` has **no dependency on `Core`, `Symmetry`, `Compilation`, `Packages`, `Avalonia`, or any
UI type**. It consumes render primitives only. It holds the backend-independent scene/camera/picking/overlay
contracts, the `Software2DRenderBackend`, the native `VulkanRenderBackend` (Windows/Linux) with its shaders and
device/resource management, and the backend selection/capability seam. It references only the BCL plus the new
owner-directed `Silk.NET.Vulkan` 2.23.0 package (MIT). **No OpenGL backend or `Silk.NET.OpenGL` reference exists.
No Metal package/interop exists.** The Avalonia host lives in `Mocassin.App.Views`: `AvaloniaRenderHost` presents
`RenderFrameImage` frames from the selected backend (Vulkan offscreen composition or software 2D) through a
`WriteableBitmap` and draws the shared overlay; it contains no Vulkan calls or Vulkan types and makes no
OpenGL/native-window assumptions.

**Dependency/package plan (resolved).** `Directory.Packages.props` adds
`<PackageVersion Include="Silk.NET.Vulkan" Version="2.23.0" />` matching the existing Silk.NET family pin, and
removes the now-unused `<PackageVersion Include="Silk.NET.OpenGL" Version="2.23.0" />` entry in the same
implementation commit (the existing `Silk.NET` 2.23.0 family pin may stay as pre-existing central metadata; no
OpenGL package is referenced by any project). `Mocassin.Rendering.csproj` references `Silk.NET.Vulkan` only; no
KHR extension package is needed for the offscreen strategy below (no `VK_KHR_win32_surface`/xlib/xcb/Wayland
swapchain extensions are loaded in v1; if native swapchain presentation is later added, the matching
`Silk.NET.Vulkan.Extensions.KHR` package/version is a separate owner-reviewed dependency change). The Vulkan
loader/runtime is supplied by the OS/driver (`vulkan-1.dll` on Windows, `libvulkan.so.1` on Linux), never
redistributed; Linux tests may use OS Mesa lavapipe (`mesa-vulkan-drivers`). Changing `Directory.Packages.props`
and the csproj triggers the dependency gate's .NET audit and licence check (`Silk.NET.Vulkan` is MIT; no new
version outside the already pinned 2.23.0 family); the merge body records the Why/Scope justification and the
dependency audit result. No Vulkan SDK is needed at runtime or normal build; shader compilation is a documented
offline generation step (below), not a build/runtime tool dependency.

Exact project-graph changes (all documented in `architecture.md` and enforced by an architecture test):

- `Mocassin.Rendering.csproj`: package reference `Silk.NET.Vulkan` (new central version 2.23.0); no project
  references.
- `Mocassin.App.ViewModels.csproj`: add `ProjectReference` to `Mocassin.Rendering` (viewer state/scene builders use
  Rendering types; Rendering remains model-free and Avalonia-free).
- `Mocassin.App.Views.csproj`: add `ProjectReference` to `Mocassin.Rendering` (host, controls, Views capture
  composition/overlay renderer use Rendering contracts/types; no Vulkan package/reference in Views).
- `Mocassin.App.csproj`: add the currently absent explicit `ProjectReference` to `Mocassin.Rendering` so the
  composition root registers the backend factory/selector/viewer services that reference Rendering types; App
  keeps its existing references to Views/ViewModels/Contracts/Packages and its existing prohibition on Cli/
  Compilation references.
- `Mocassin.slnx`: add `Mocassin.Rendering.Tests`; `tools/api-projects.txt` is unchanged (Rendering is already
  listed).

The architecture test checks `Mocassin.Rendering` has no project references, only the allowed `Silk.NET.Vulkan`
package reference, and no Core/Symmetry/Packages/Avalonia/Views token; it also checks the four project edges above,
that `Mocassin.App.Views` has no `Silk.NET.Vulkan`/`Mocassin.Rendering`-internal Vulkan type token, and keeps the
existing `Mocassin.App.ViewModels` no-Avalonia/no-views reference test. A positive-control test seeds a violation.

### 2.2 Exact public contracts (`Mocassin.Rendering`)

All public types are XML-documented and listed in `PublicAPI.Unshipped.txt`; the ApiCompat baseline is refreshed
once in commit 4. Coordinates are right-handed; `System.Numerics` `float` vectors/matrices are the render math
(conversion from Core `double` geometry happens in the scene builder; tests use tolerances).

```csharp
namespace Mocassin.Rendering;

public enum RenderSurfacePlatform { Windows, Linux, MacOS, Headless }
public sealed record RenderSurface(int PixelWidth, int PixelHeight, double DpiScale,
    RenderSurfacePlatform Platform, bool IsVisible);
public enum RenderBackendKind { Software2D, Vulkan }            // future Metal is an additive kind
public enum RenderBackendStatus { Uninitialized, Ready, Lost, Failed }
public sealed record RenderBackendCapabilities(
    string ApiName, string Renderer, string Vendor, string Version, int MaxTextureSize,
    int MaxInstancesPerBatch, bool SupportsFramebufferReadback, bool SupportsInstancing);
public sealed record RenderBackendLostEventArgs(string Reason, Exception? Exception);
public sealed record RenderStatistics(int DrawCalls, int InstancesDrawn, int NodesCulled, long UploadedBytes, double LastFrameMilliseconds);
public sealed record RenderCaptureRequest(int PixelWidth, int PixelHeight, bool TransparentBackground, RenderColor? Background);
public sealed record RenderFrameImage(int Width, int Height, int Stride, RenderPixelFormat Format,
    ImmutableArray<byte> Pixels);             // BGRA, top-left origin, premultiplied alpha; validates dimensions/stride
public enum RenderPixelFormat { Bgra8888Premultiplied }
public sealed record RenderColor(byte R, byte G, byte B, byte A = 255);
public sealed record RenderFrameOptions(bool IsInteractive, bool ClearBackground, RenderColor? Background, int MsaaSampleCount);

// Live-frame delivery (F11), export capture, and backend/device lifecycle.
public enum RenderFrameDisposition { Accepted, DroppedHidden, DroppedBackpressure, DroppedDisposed }
public enum RenderFrameStatus { Presented, DroppedHidden, DroppedResized, Superseded, Cancelled, Failed }
public sealed record RenderFrameSubmission(long Sequence, RenderFrameDisposition Disposition, string? Message = null);
public sealed record RenderFrameCompletedEventArgs(long Sequence, RenderSurface Surface, RenderFrameStatus Status,
    RenderFrameImage? Image, string? Message = null);
public sealed record RenderBackendStatusChangedEventArgs(RenderBackendStatus Status, string? ReasonCode,
    string? Message, bool IsFallback);

public interface IRenderBackend : IDisposable
{
    RenderBackendCapabilities Capabilities { get; }
    RenderBackendStatus Status { get; }
    void Initialize(RenderSurface surface);
    void Resize(RenderSurface surface);       // size, DPI, and IsVisible changes; hidden drops pending live frames
    RenderFrameSubmission SubmitFrame(Scene scene, Camera camera, RenderFrameOptions options);
    event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;
    event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;
    event EventHandler<RenderBackendLostEventArgs>? ContextLost;
    RenderStatistics Statistics { get; }
    Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default);
}

// Backend-neutral per-window session/lease seam (F12) and factory/capability selection (F17).
public readonly record struct RenderWindowId(Guid Value);
public sealed record RenderWindowDescriptor(RenderWindowId WindowId, RenderSurfacePlatform Platform);
public sealed record RenderEnvironment(RenderSurfacePlatform Platform, IReadOnlyDictionary<string, string>? Metadata = null);
public sealed record RenderBackendProbe(bool IsAvailable, string ReasonCode, string? Detail);
public sealed record RenderBackendSelectionRequest(RenderSurfacePlatform Platform,
    IReadOnlyList<IRenderBackendFactory> Factories, RenderEnvironment Environment);
public sealed record RenderBackendCandidate(string BackendId, RenderBackendKind Kind, int Priority, RenderBackendProbe Probe);
public sealed record RenderBackendSelection(IRenderBackendFactory Factory, string BackendId, RenderBackendKind Kind,
    string ReasonCode, string StatusText, string HelpText, bool IsFallback, bool IsPlatformDefault);

public interface IRenderBackendFactory
{
    string BackendId { get; }                 // "vulkan", "software2d", future "metal"
    RenderBackendKind Kind { get; }
    int Priority { get; }                     // higher priority tried first; software2d is the final fallback
    RenderBackendProbe Probe(RenderEnvironment environment);
    IRenderBackend Create(IRenderBackendCreateContext context);
}
public interface IRenderBackendCreateContext
{
    RenderWindowId WindowId { get; }
    RenderSurfacePlatform Platform { get; }
    int BudgetBytes { get; }
}
public interface IRenderWindowSession : IDisposable
{
    RenderWindowId WindowId { get; }
    RenderSurfacePlatform Platform { get; }
    int ActiveLeaseCount { get; }
    long EstimatedGpuBytes { get; }
    RenderLeaseResult AcquireLease(IRenderBackendFactory factory, RenderSurface surface, int budgetBytes);
    void Dispose();
    event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;
}
public sealed record RenderLeaseResult(bool IsSuccess, IRenderBackendLease? Lease, string? ReasonCode, string? Message);
public interface IRenderBackendLease : IDisposable
{
    Guid LeaseId { get; }
    RenderWindowId WindowId { get; }
    IRenderBackend Backend { get; }
    bool IsDisposed { get; }
    event EventHandler? Disposed;
}
public interface IRenderWindowSessionService : IDisposable
{
    IRenderWindowSession GetOrCreate(RenderWindowDescriptor window);
    void Destroy(RenderWindowId windowId);
    int SessionCount { get; }
}
public static class RenderBackendPolicy
{
    public static IReadOnlyList<RenderBackendCandidate> Probe(RenderBackendSelectionRequest request);
    public static RenderBackendSelection Select(RenderBackendSelectionRequest request,
        IReadOnlyList<RenderBackendCandidate>? candidates = null);
}
```

Scene graph:

```csharp
public enum SceneNodeKind { Cell, Atom, Bond, Arrow, Polygon, Label }
public enum MeshKind { UnitSphere, UnitCylinder, UnitArrow, Polygon, LineSegment, ImpostorSphere }
public enum MaterialPreset { Standard, Matte, Glossy, Metallic, Unstable, Highlight, Wireframe }
public enum ProjectionMode { Perspective, Orthographic }

public sealed record Transform(Matrix4x4 Matrix)
{
    public static Transform Identity { get; }
    public static Transform FromTranslationRotationScale(Vector3 translation, Quaternion rotation, Vector3 scale);
    public Transform Inverse();
}

public sealed record RenderBox(Vector3 FractionalMin, Vector3 FractionalMax, bool IsVisible, Matrix4x4 CellBasis)
{
    public bool ContainsFractional(Vector3 fractional);
    public bool IntersectsFractional(Vector3 min, Vector3 max);
    public Bounds3 ToCartesianBounds();
}

public sealed record Material(
    RenderColor Color, float Roughness = 0.6f, float Metallic = 0f, float Opacity = 1f,
    bool Wireframe = false, MaterialPreset Preset = MaterialPreset.Standard,
    bool Unlit = false, float Emissive = 0f);

public sealed record MeshVertex(Vector3 Position, Vector3 Normal, Vector2 Uv);
public sealed record MeshKey(MeshKind Kind, int SubdivisionLevel);
public sealed record Mesh(MeshKey Key, MeshKind Kind, int SubdivisionLevel,
    ImmutableArray<MeshVertex> Vertices, ImmutableArray<int> Indices, Bounds3 Bounds);

public sealed record SceneLocation(
    int CellA, int CellB, int CellC, int PositionP, int LinearIndex, int InstanceIndex);
public sealed record SceneTag(
    string Domain,
    Guid? ObjectId = null,
    string? StableId = null,
    string? Detail = null,
    SceneLocation? Location = null);
public sealed record InstanceTransform(
    Vector3 Translation, Quaternion Rotation, Vector3 Scale, RenderColor? Color = null, SceneTag? Tag = null);
public sealed record InstanceBuffer(MeshKey MeshKey, ImmutableArray<InstanceTransform> Instances, bool IsStatic = true);

public sealed record SceneLabel(string Text, Transform Anchor, SceneTag? Tag = null, int Priority = 0);
public sealed record ViewerObjectStyle(bool? Visible = null, RenderColor? Color = null, float? Roughness = null,
    float? Metallic = null, float? Opacity = null, bool? Wireframe = null, float? Scale = null, int? Quality = null);
public sealed record ViewerStyleOverrides(
    IReadOnlyDictionary<string, ViewerObjectStyle> ByCategory,
    IReadOnlyDictionary<Guid, ViewerObjectStyle> ByObjectId);

public sealed class SceneNode
{
    public required string NodeId { get; init; }
    public SceneNodeKind Kind { get; init; }
    public Transform Transform { get; init; } = Transform.Identity;
    public required Material Material { get; init; }
    public required Mesh Mesh { get; init; }
    public SceneTag? Tag { get; init; }                     // scene geometry tag; null only for guides
    public bool IsVisible { get; init; } = true;
    public bool IsPickable { get; init; } = true;
    public InstanceBuffer? Instances { get; init; }         // null = one node; non-null = instanced batch
    public string Category { get; init; } = "General";      // Cell, Atom, Transition, Pair, Cluster, Overlay, Label
    public Bounds3 Bounds { get; init; }
}

public sealed class Scene
{
    public required ImmutableArray<SceneNode> Nodes { get; init; }
    public required RenderBox Box { get; init; }
    public required Lighting Lighting { get; init; }
    public SceneGuides Guides { get; init; } = SceneGuides.None;
    public ImmutableArray<SceneLabel> Labels { get; init; } = [];
    public ImmutableArray<string> VisibleCategories { get; init; } = [];
    public long EstimatedGpuBytes { get; init; }
    public Scene WithStyleOverrides(ViewerStyleOverrides styles);   // pure; rebuilds only materials/visibility
}

public sealed record DirectionalLight(Vector3 Direction, RenderColor Color, float Intensity);
public sealed record PointLight(Vector3 Position, RenderColor Color, float Intensity, float Range);
public sealed record Lighting(ImmutableArray<DirectionalLight> Directional, ImmutableArray<PointLight> Point,
    RenderColor Ambient, LightingPreset Preset = LightingPreset.Standard);
public enum LightingPreset { Standard, HighContrast, Studio }
public sealed record SceneGuides(bool Axes, bool ViewCube, bool ScaleBar, bool RenderBox, bool SiteLabels, bool Indices);
```

Camera and picking:

```csharp
public sealed record Camera(
    Vector3 Position, Vector3 Target, Vector3 Up, ProjectionMode Projection,
    double FieldOfViewDegrees = 45.0, double NearPlane = 0.1, double FarPlane = 1000.0)
{
    public static Camera Default { get; }
    public CameraMatrices GetMatrices(float aspect);
    public Camera Orbit(float deltaYawDegrees, float deltaPitchDegrees);
    public Camera Pan(float deltaRight, float deltaUp);          // world units scaled by view distance
    public Camera Dolly(float wheelDelta);                       // exponential zoom
    public Camera WithProjection(ProjectionMode projection);
    public Camera FrameBounds(Bounds3 bounds, float aspect, float margin = 0.15f);
    public Ray3 GetRay(float ndcX, float ndcY, float aspect);   // NDC [-1,1], right-handed
}

public readonly record struct Ray3(Vector3 Origin, Vector3 Direction);
public readonly record struct Bounds3(Vector3 Min, Vector3 Max) { public static Bounds3 Empty { get; } ... }
public sealed record CameraMatrices(Matrix4x4 View, Matrix4x4 Projection, Matrix4x4 ViewProjection, Matrix4x4 InverseViewProjection);

public sealed class Picker
{
    public Picker(Scene scene);
    public PickResult? Pick(Camera camera, float ndcX, float ndcY, float aspect, PickOptions options = default);
    public IReadOnlyList<PickResult> PickAll(Camera camera, float ndcX, float ndcY, float aspect, PickOptions options = default);
}
public readonly record struct PickOptions(bool VisibleOnly = true, bool PickableOnly = true, float NormalizedRadius = 0f);
public sealed record PickResult(SceneTag? Tag, string NodeId, Vector3 WorldPoint, float Distance, int InstanceIndex, SceneNodeKind Kind);
```

`ViewerStyleOverrides` maps category/object tags to per-instance `ViewerObjectStyle` values (visible, color,
roughness, metallic, opacity, wireframe, scale, quality) without mutating the base scene; unknown/unmatched ids
are ignored. `SceneNode.Tag`, `InstanceTransform.Tag`, `SceneLabel.Tag`, `PickResult.Tag`, and `ViewerSelection`
all use typed `SceneTag?`; no untyped object tags. Unknown `SceneTag.Domain` values are accepted by the picker/host
as inspector-only generic items (domain/id/detail shown, no navigation, never throw); stale/deleted ids for known
domains drop selection with the Application-console notice. `SceneNodeKind.Label`
nodes are **label anchors** (`SceneLabel`): they are intentionally not rendered as 3D geometry by any
`IRenderBackend`; the overlay builder projects them to screen-space placements. The software 2D backend
(`Software2DRenderBackend` in `Mocassin.Rendering`) implements `IRenderBackend` with no GPU and no Avalonia
dependency: orthographic/perspective projection, depth-sorted flat primitives, CPU picking still via `Picker`,
and `CaptureAsync` produces deterministic base 3D BGRA frames (no text/labels/guides) for composition and headless
tests. `PngFrameWriter` encodes `RenderFrameImage` using BCL `ZLibStream` and a minimal PNG chunk/CRC writer (no
`System.Drawing`/SkiaSharp package dependency).

**Overlay and export ownership (resolved).** All screen-space labels/indices/distances, axes triad, view cube,
scale bar, selection outlines/markers, hover annotation, and the energy/renderer legend are produced by a pure
`ViewerOverlayBuilder` in `App.ViewModels` from the `Scene`/`Camera`/viewport/selection/style state into a
`ViewerOverlayModel` (typed drawable primitives: projected points/lines/boxes, glyph text runs, colours, legend
rows). `Mocassin.App.Views` owns one `ViewerOverlayRenderer` that draws `ViewerOverlayModel` both as the live
overlay layer over the Vulkan/software frame surface and into a headless/offscreen `RenderTargetBitmap`. The Views
`ViewerFrameCaptureService` implements `IViewerFrameCapture` (App.ViewModels/Rendering contract): it asks the
active backend for `RenderFrameImage` (3D scene/background/transparency at requested size, up to 4K), then
composes the same `ViewerOverlayModel` with the same `ViewerOverlayRenderer` over that frame and returns the final
BGRA image for `PngFrameWriter`. Thus both live display modes and PNG export use one overlay path and include
labels/indices/guides/selection/legend exactly as shown. Intentionally excluded from export: live-only transient
hover tooltips/status toasts, focus rings, mouse cursor, fallback banner/diagnostics UI, and all document chrome
(toolbar/settings panels/document tabs). `ViewerOverlayBuilder` and the composed capture are deterministic for a
fixed camera/scene/overlay model/viewport (headless software backend test); Vulkan driver/device-version
differences remain accepted per the spec contract.

### 2.3 Vulkan backend, host integration, lifecycle, threading, disposal

**Host and surface presentation (backend-neutral).** `AvaloniaRenderHost` (`Mocassin.App.Views/Viewer`) is a
`UserControl`/`Decorator` that owns exactly one viewer instance's lease/session and presents live frames through a
`WriteableBitmap` plus the shared `ViewerOverlayRenderer` layer. It passes only a neutral
`RenderSurface(PixelWidth, PixelHeight, DpiScale, RenderSurfacePlatform, IsVisible)` (platform enum for
policy/probe context, no Vulkan types or native window handles) and receives immutable `RenderFrameImage` frames
via the live-frame contract; both Vulkan and Software2D use the same path. The host creates/activates the lease
lazily only when attached, effectively visible, and nonzero pixel bounds; bounds/`RenderScaling` changes call
`Resize` with the new pixel size/DPI. Hidden/offscreen/tab-inactive instances keep lightweight CPU state
(scene/camera/selection) but release their lease/GPU resources and show no render surface; showing them acquires a
new lease and uploads from the cached scene. Disposing the view model/document detaches the host and disposes the
backend/lease idempotently.

**Live-frame delivery contract (F11; `Mocassin.Rendering`).** `SubmitFrame` is the live path and never blocks the
UI thread; `CaptureAsync` remains the independent one-shot export/capture path (up to 4K/transparent, cancellable,
serialized with live work on the pool render thread). The backend owns internal staging/render targets; when a
live frame completes `Presented`, it copies the result into a newly allocated immutable `RenderFrameImage`
(`ImmutableArray<byte>` BGRA); the image is owned by the event consumer and remains valid after the backend/lease
is disposed. `SubmitFrame` assigns a monotonically increasing `Sequence` and returns one of `Accepted`,
`DroppedHidden`, `DroppedBackpressure`, or `DroppedDisposed` without throwing; after `Dispose` it returns
`DroppedDisposed` and no further events fire. `FrameCompleted` is the single completion channel: every accepted
sequence completes exactly once (unless disposed cancels pending; pending then completes `Cancelled` before
disposal returns) with `Presented` + Image, or `Superseded`/`DroppedHidden`/`DroppedResized`/`Cancelled`/`Failed`
(no Image). Delivery is latest-wins with a single pending slot and bounded in-flight ring: a newer `SubmitFrame`
replaces any not-started pending frame (old completes `Superseded`), an in-flight older result that finishes after
a newer submission completes `Superseded` rather than overwriting the newer frame, and completion events are
raised in ascending sequence order; the host additionally ignores any sequence below its latest presented one.
Backpressure is thus bounded (no unbounded queue): bursts coalesce to the latest frame, and if a submission cannot
be admitted it returns `DroppedBackpressure`/completes `DroppedBackpressure` with message. `Resize` with
`IsVisible=false` releases per-instance targets/leases per host policy and completes pending live frames
`DroppedHidden`; a size/DPI change completes any in-flight frame for the old surface as `DroppedResized` and
subsequent frames use the new size. `CaptureAsync` uses its own `CancellationToken` (cancels only that capture; does
not cancel live frames), throws `ObjectDisposedException` after disposal, and never mutates live sequences.
`FrameCompleted`, `StatusChanged`, and `ContextLost` may be raised on the pool render thread; the host marshals to
the UI thread via `IUiDispatcher`/Avalonia dispatcher and must return quickly (no blocking or UI work in the
handler). Failed frames carry a message and also surface via status/diagnostics; backend `StatusChanged` reports
`Lost/Failed` plus fallback reason. `Software2DRenderBackend` implements the same contract (render worker may
complete synchronously inside `SubmitFrame` when called on its single worker; handlers must therefore be
reentrancy-safe and may receive a completion before `SubmitFrame` returns), preserving ordering/hidden/resize/
dispose rules.

**Backend-neutral per-window session/lease seam (F12).** App composition registers one
`IRenderWindowSessionService` (`RenderWindowSessionService` in `Mocassin.Rendering`, internal implementation)
backed by a dictionary keyed by `RenderWindowId`; it owns per-window `IRenderWindowSession` instances and destroys
them on `Destroy(windowId)`/dispose. Each `AvaloniaRenderHost` obtains a stable `RenderWindowId` for its `TopLevel`
from an app/Views-owned per-window registry (`AvaloniaRenderWindowRegistry`, attached to the shell window lifetime;
not viewer/scene state) and requests `GetOrCreate(new RenderWindowDescriptor(windowId, platform))` through the
injected session service available to viewer/preview view models; Views/ViewModels see only
`IRenderWindowSession`/`IRenderBackendLease`/`IRenderBackend` and never Vulkan types. The per-window
`ViewerWindowScheduler` asks the session to `AcquireLease(factory, surface, budgetBytes)` after the scheduler's
visible-host admission decision; the session enforces the per-window pool budget/concurrency accounting and returns
`RenderLeaseResult` (`IsSuccess`, neutral `ReasonCode`/`Message` on denial). A lease owns one per-instance backend
(`IRenderBackend` from the session's internal backend pool; Vulkan's internal `VulkanDevicePool`/`VkDevice` is
shared across leases in that session, while per-instance images/buffers/commands are owned by each lease's
backend). Two hosts in one window/top-level therefore share one window session/device and one render-thread queue;
each has independent scene/camera/selection/frames. Hiding/tab-inactive/disposing a host disposes its lease
(idempotent, raises `Disposed`, cancels/drops pending live frames, releases its GPU objects); other leases remain
alive. The session destroys its shared device/pool when `ActiveLeaseCount` reaches zero (or on `Destroy`/dispose),
and the host's next show acquires a fresh lease. Scheduler budgets: full viewer ≤ 500 MB, preview ≤ 48 MB,
pool-level ≤ 800 MB, max four visible GPU leases per window; denial/suspension degrades LOD/quality or falls back
to the software factory. On `VK_ERROR_DEVICE_LOST`/backend loss the session recreates its shared device/pool once
and notifies leases via `StatusChanged`/`ContextLost`; if recreation fails or a lease fails again the host releases
the failed lease and acquires a Software2D lease (Windows/Linux diagnostic fallback; macOS platform-default software
mode). Future Metal adds an internal pool behind the same `IRenderWindowSession`/`IRenderBackendFactory` seam; no
public session/lease/host signature changes. `RenderWindowSessionService` is session infrastructure, not viewer
instance state; no static/global mutable render state exists.

**Vulkan implementation and ownership.** `VulkanRenderBackend` and its device/pipeline/shader/resource helpers
live in `Mocassin.Rendering/Backend/Vulkan` using the new `Silk.NET.Vulkan` 2.23.0 package; `Mocassin.App.Views`
contains only the host/frame presentation and overlay composition, never Vulkan APIs. `IRenderBackendFactory`/
`RenderBackendSelector` are in Rendering; App composition registers the Vulkan and software factories and the
OS-aware selection policy. Public `Mocassin.Rendering` surface stays small (`IRenderBackend`, factories, capability
/selection records, scene/camera/picker/software backend; Vulkan device/pool/resource classes internal with
`InternalsVisibleTo("Mocassin.Rendering.Tests")`), with PublicAPI/ApiCompat updated for every public addition.

**Loader/device/queue selection.** `VulkanEnvironment.Probe()` (`VulkanBackendFactory`) attempts the native
Vulkan loader via Silk.NET (`Vk.GetApi()`), catches missing loader/ICD/permission failures, checks API ≥ 1.1 and
enumerates physical devices/queue families. Device scoring prefers discrete > integrated > virtual > CPU/lavapipe;
required: graphics-capable queue, transfer capability (same family preferred, otherwise a separate transfer queue
with synchronization), color attachment format (`B8G8R8A8_UNORM`/`R8G8B8A8_UNORM` + transfer support; shader
conversion/blit if needed), depth format (`D32_SFLOAT` preferred, `D24_UNORM_S8_UINT` fallback), and memory types
for device-local + host-visible staging. Optional features (MSAA sample counts, `samplerAnisotropy`,
`fillModeNonSolid` for native wireframe, timestamp queries for stats) are enabled only when advertised; wireframe
uses line-list geometry when non-solid fill is unavailable. **Offscreen-target compositing is the chosen surface
strategy:** v1 does not create a swapchain or load `VK_KHR_win32_surface`/`VK_KHR_xlib_surface`/
`VK_KHR_xcb_surface`/`VK_KHR_wayland_surface`; it renders to per-viewport offscreen color/depth images and reads
the color image back to a BGRA `RenderFrameImage` presented through Avalonia's bitmap/overlay path. This avoids
child-window/DPI/surface-extension complexity and works identically for headless lavapipe and multi-instance
hosts; native swapchain presentation remains a future optimization behind the backend seam. On macOS the selector
does not probe Vulkan/MoltenVK and chooses Software2D with a normal platform-mode reason; on Windows/Linux
unavailable/failed Vulkan falls back to Software2D with an actionable fallback reason/diagnostic banner.

**Offscreen targets, sync, capture, resize, loss, resources.** Each `VulkanRenderBackend` owns a
`VulkanDeviceLease` plus per-instance command pools/buffers, descriptor sets/uniform buffers, vertex/index/
instance buffers, color/depth/MSAA images, framebuffers/render passes, and a two-slot frames-in-flight ring
(2D/2D-plus-depth targets, host-visible coherent staging buffers, fences). Rendering records instanced draws into
an offscreen target; MSAA uses supported 2/4 sample targets and resolve to single-sample color, otherwise 1×;
a transfer copy writes BGRA bytes to a staging buffer; after fence completion the mapped bytes become the
`RenderFrameImage`. Instancing/batching, depth test, Blinn-Phong lighting, simple alpha, and transparent/resizable
4K capture use the same offscreen path (capture temporarily allocates requested-size target up to 4K, then
restores viewport target). Resize recreates only targets/framebuffers/staging at the new size/DPI after fences;
hidden release destroys per-instance GPU objects while the shared device lease may remain. Device loss/out-of-date
(`VK_ERROR_DEVICE_LOST`, surface swapchain loss if ever added) returns `RenderBackendStatus.Lost`/raises
`ContextLost`; the pool recreates the device once for remaining leases, and a second failure/initialization failure
selects Software2D and reports `RenderMode=Software2D` + fallback reason. All Vulkan API calls for a device pool
are serialized on its dedicated render thread (one thread per `VulkanDevicePool`, never static/process-global);
scene building stays off-thread; UI thread only enqueues frame/scene updates and receives frame-ready/status events
on the dispatcher, so fence waits/readbacks never block the UI or editors. Resource destruction is explicit and
reverse-order on the render thread; disposal is idempotent and safe after failed init/device loss.

**Multi-instance sharing and budgets.** A `VulkanDevicePool` is created per top-level window/host visual root
(owned by the per-window `ViewerWindowScheduler`, not a process-global singleton) and shares one `VkInstance`,
physical device, logical device, graphics/transfer queues, shader modules/pipeline cache/samplers across leases in
that window; each viewer instance owns its own lease-independent `ViewerInstanceViewModel`, render target/images/
buffers/command buffers/descriptors and CPU scene/camera/selection, so hiding/disposing one cannot affect another.
The per-window scheduler caps visible GPU hosts (at most four visible hosts: one full + three previews or four
previews), suspends least-recently-active hidden/background hosts to software 2D/release, and enforces budgets:
one full viewer ≤ 500 MB estimated GPU bytes, each embedded preview ≤ 48 MB, pool-level cap 800 MB; exceeding a
budget degrades LOD/quality then falls back to Software2D. Hidden instances release their GPU objects
immediately; the shared device is destroyed when the last lease in the window ends. No static/global mutable
render state; tests create a fresh pool per window/test. Hardware multi-instance measurements remain deferred/
unverified per §1.4; headless/lavapipe tests cover lease lifetimes, isolation, budget selection, and fallback.

**Shaders/SPIR-V.** Vulkan shaders are GLSL 4.50 source files committed under
`Mocassin.Rendering/Backend/Vulkan/Shaders/` with checked-in precompiled SPIR-V `.spv` embedded resources built by
a documented offline command (`tools/viewer/compile_shaders.sh`, using a local `glslangValidator`; not a build or
runtime dependency and not required in CI). `ShaderResourceTests` validates each `.spv` magic/version/word
alignment/entry-point names/descriptor bindings and source-hash metadata, and verifies shader
pipeline-creation/reflection inputs without a GPU; no runtime shader compilation or runtime Vulkan SDK is needed.

**Backend-neutral Metal preparation.** `IRenderBackend`/`IRenderBackendFactory`/`RenderBackendSelector` and the
neutral `RenderSurface`/`RenderFrameImage` host seam intentionally expose no Vulkan-specific types to ViewModels or
Views. A future Metal backend implements the same interfaces/factory in a new backend module and registers in the
selector order for macOS without touching scene/camera/picking/model builders or embedded previews. No Metal
package, header, host code, or test is included in this change; the deferred Metal plan/criteria live in ADR 0023/
risks (§1.4).

## 3. Scene content and symmetry/parameterization integration

### 3.1 Snapshot service, exact request/result, and pure builders

`Mocassin.Packages/Visualization/ViewerModelService` (public, read-only, no file I/O, no format change) returns
compiled/parameterized scene data and occupancy for the viewer. Its contract is:

```csharp
public sealed record ViewerModelRequest(
    Project Project,
    Guid? ParameterizationTemplateId,
    ViewerOccupancyRequest Occupancy);

public abstract record ViewerOccupancyRequest
{
    public sealed record Default : ViewerOccupancyRequest;
    public sealed record JobLattice(JobTemplateId JobTemplateId, int CollectionIndex, int ConfigIndex, int JobIndex)
        : ViewerOccupancyRequest;
    public sealed record PreviewLattice(LatticeRequest Request, ImmutableArray<DopingValue> Dopings)
        : ViewerOccupancyRequest;
}

public sealed record ViewerModelResult(
    ViewerModelSnapshot? Snapshot,                 // non-null when model validation/compile succeeds
    ViewerEnergySnapshot? Energy,                  // null when no template or selected template fails/stale
    ViewerLatticeSnapshot? Lattice,                // null when requested occupancy generation fails
    ImmutableArray<Diagnostic> Diagnostics,        // all model/template/lattice diagnostics, stable order
    ImmutableArray<string> Warnings,               // non-gating warnings and fallback explanations
    bool IsModelCompiled,
    bool IsEnergyOverlayAvailable,
    bool UsesDefaultOccupancy);                    // true when selected occupancy failed and default was substituted
```

**Snapshot transformation and validation (resolved).** The service never whole-project-validates the user project.
It builds:

1. `modelSnapshot = project with { Parameterizations = [], JobTemplates = [], BuildTemplates = [],
   ViewSettings = ViewSettings.Default }` and runs `ProjectValidationService.Validate(modelSnapshot)` to obtain
   Core + Symmetry model diagnostics without unrelated template/build/template-reference or view-setting errors.
   Gating errors are `Severity == Error` diagnostics whose `Diagnostic.Path?.Domain != "project"` **or whose
   `Diagnostic.Path` is null (fail closed as a model error)**; diagnostics with `Path.Domain == "project"`
   (metadata/view-settings/symmetry advisory) are retained in `Diagnostics`/`Warnings` as non-gating so a loaded
   invalid envelope still shows geometry. If gating errors exist or `new ModelCompiler().Compile(originalProject,
   ...)` fails, the service returns `ViewerModelResult(Snapshot: null, ... , IsModelCompiled: false)` with all
   diagnostics; scene rendering still proceeds from Symmetry (`IStructurePreviewService`) cell/sites and default
   occupancy, attempts transitions/energy preview categories through existing Symmetry services, and omits only
   categories whose preview rejects, with visible warnings/diagnostics (§3.4/§3.6).
2. **Selected parameterization template:** looked up directly from the original `project.Parameterizations` by
   `ParameterizationTemplateId` and passed explicitly to `ParameterizationService.Apply(originalProject,
   compiledModel, selectedTemplate, ...)`; unrelated invalid templates are never validated or applied. No template
   id means the implicit all-zero default: `Energy` is a snapshot with zero values/available overlay (or an
   explicit `OverlayAvailable` with zero range) and no apply call needed. Missing selected id, structurally invalid
   selected template, or a stale incompatible signature (`PRM001` etc.) makes `Energy = null` and
   `IsEnergyOverlayAvailable = false` with the apply diagnostics in `Diagnostics`/`Warnings`; geometry, default/job
   occupancy, and non-energy content still render in species colors with the overlay-unavailable warning. (A
   template apply with warnings only still succeeds and carries warnings.)
3. **Selected job template:** looked up directly from original `project.JobTemplates` by template id and passed to
   `JobTemplateExpander.Expand(originalProject, compiledModel, jobTemplate)`; only that template is validated. Its
   selected `(CollectionIndex, ConfigIndex, JobIndex)` job descriptor feeds `SupercellGenerator.Generate` for the
   real job seed. Unrelated invalid job/build templates never block it. Failure returns `Lattice = null` with
   diagnostics and `UsesDefaultOccupancy = true`; the scene builder then renders the default building block with a
   warning.
4. **Preview lattice:** `PreviewLattice(LatticeRequest Request, ImmutableArray<DopingValue> Dopings)` calls the
   shared internal `SupercellGenerator.Generate(originalProject, compiledModel, request, dopings,
   LatticePreviewService.PreviewSeed, ...)` with the named deterministic 32-zero-byte preview seed extracted into
   one shared `internal static readonly` seed used by both `LatticePreviewService` and `ViewerModelService` (no
   duplicate seed/path). Failure returns `Lattice = null` with diagnostics and `UsesDefaultOccupancy = true`;
   geometry falls back to default occupancy with a warning. This is the Doping preview's occupancy variant; it is
   asserted against the shared preview service in `ViewerModelServiceTests`.
5. **Snapshot contents:** `ViewerModelSnapshot` carries `ModelHash` (`ProjectHasher.Compute` inside Packages so
   ViewModels never hash), `ModelSignature`, compiled particle/position/site projection, pair geometry
   descriptors (`GeometryId`, `EnergyId`, site ids/P/distance/chirality), cluster descriptors
   (`ClusterEnergyId`, cluster id, center/P, site P indices, geometry encodings), and `ViewerLatticeSnapshot`
   (`SizeA/B/C`, `PositionCount`, row-major compiled particle indices, occupancy source echo). The Lattice snapshot
   is `Default` (derived from `ILatticeQuery.DefaultBuildingBlock` + compiled particle mapping), `JobLattice`, or
   `PreviewLattice`. Result-lattice loading is deliberately absent (§1.2).

**Typed scene requests and adapters (no editor re-derivation).** `Mocassin.App.ViewModels/Viewer/ViewerSceneService`
and `ViewerSceneBuilder` are pure (no Avalonia/Views/I/O). A `ViewerSceneRequest` pairs a typed `ViewerSceneSource`
with `ViewerScenePresentation` (Full/EmbeddedPreview mode, category flags, overlay options/template id, transition
path mode, render box, style overrides, compact focus, selection). `ViewerSceneSource` is a closed union/adapters:

```csharp
public abstract record ViewerSceneSource;
public sealed record StructureSceneSite(CellSiteId Id, string Name, int ReferenceSiteIndex,
    Fractional3 Fractional, SiteStability Stability, ParticleSetId ParticleSetId, ImmutableArray<int> PositionPs);
public sealed record StructureSceneSource(Project PreviewProject, StructureModel Structure,
    StructurePreview Preview, ImmutableArray<StructureSceneSite> Sites, Guid? SelectedSiteId,
    IReadOnlySet<int> HighlightedPositionPs) : ViewerSceneSource;                 // Sites detail
public sealed record ProjectSceneSource(Project Project, ViewerOccupancyRequest Occupancy,
    Guid? ParameterizationTemplateId, ViewerEnergyOverlayOptions Overlay) : ViewerSceneSource;
public sealed record TransitionSceneSource(Project Project, StructurePreview Structure, TransitionPreview Preview,
    TransitionRef Transition, TransitionPathMode Mode, IReadOnlyList<int>? SelectedPathIndices) : ViewerSceneSource;
public sealed record ClusterSceneSource(Project Project, StructurePreview Structure, ClusterGeometryPreview Preview,
    Guid? ClusterId, int? SelectedOffsetIndex) : ViewerSceneSource;
public sealed record EnergyShellSceneSource(Project Project, StructurePreview Structure,
    EnergyNeighbourShell Shell, double CutoffAngstrom, IReadOnlyList<InteractionFilter> EffectiveFilters,
    int? SelectedFilterIndex) : ViewerSceneSource;
public sealed record LatticePreviewSceneSource(Project Project, ViewerModelSnapshot? Snapshot,
    ViewerLatticeSnapshot? Lattice, ImmutableArray<Diagnostic> Diagnostics) : ViewerSceneSource; // Doping preview
```

**Candidate source semantics (F13 resolved).** `StructureSceneSource` carries the exact `PreviewProject` snapshot
used to compute `Preview` (the Sites editor builds a candidate `Project` by replacing `Model.Structure` with its
candidate structure), the matching candidate `Structure` (site additions, edits, stability changes included), the
precomputed `StructurePreview`, and `Sites` descriptors in `ReferenceSiteIndex` order with candidate `CellSiteId`,
name, fractional, stability, particle-set and owned P positions. Scene styling, tags, hover and selection use
`Sites[ExpandedSite.ReferenceSiteIndex]` — never committed `Project.Structure.Sites` by index — so a newly added
candidate site and an edited candidate stability style/tag/label/hover correctly; candidate tags carry the
candidate site id and are embedded-only (`Detail` marked `candidate`), with local row selection only and no
committed full-viewer navigation until Apply (full-viewer navigation ignores candidate tags with no error).
Other preview sources' `Project` means the exact immutable snapshot used to compute the supplied preview (the
committed project, or the editor's candidate snapshot when that preview was computed from candidate state); their
`Structure` is that snapshot's structure preview. Editors pass the `StructurePreview`, `TransitionPreview`,
`ClusterGeometryPreview`, or `EnergyNeighbourShell` they already computed (preview adapters in `ViewerSceneSources`
convert detail VM state to the typed record); scene builders do not call those preview services again for preview
sources. `ProjectSceneSource` (full viewer) builds via `ViewerModelService` + Symmetry preview services. If
`ViewerModelService` reports model-compile failure (`Snapshot == null`), `ProjectSceneSource`/
`LatticePreviewSceneSource` still render cell/sites/default occupancy from `IStructurePreviewService`/
`ILatticeQuery`, attempt model-dependent preview categories through existing Symmetry services, omit failed
categories with visible warnings, and never show a blank viewer. `ProjectSceneSource`/`LatticePreviewSceneSource`
cache geometry by model hash + categories + occupancy/preview kind; preview sources are small and rebuilt per
request. All builders are deterministic (canonical order by id/P/shell index) and thread-safe. Builds run off the
UI thread with cancellation and stage progress; a bounded immutable cache is a DI service with no per-instance
mutable state; every viewer instance owns its own scene reference/selection/camera/settings.

### 3.2 Cell, positions, occupancy

- Unit-cell edges from the resolved cell basis and the requested supercell replication (from occupancy/job
  config or 1×1×1 default); cell frame is a `Cell` node/edge set with deterministic node ids. Supercell
  replication is non-negative cell offsets `0..N-1`; the render box is fractional unit-cell coordinates, and
  nodes outside are clipped/omitted. The shipped `RenderBoxSettings` default `[-1,-1,-1]..[1,1,1]` is preserved:
  it contains canonical `[0,1)` positions and clips cells beyond `1`, and a custom box can expand to a
  supercell or clip a sub-volume. Lines/polygons/paths are clipped at the box boundary or omitted by mode.
- Stable sites/atoms as spheres using the selected occupancy particle per P1 position (default building block
  from `ILatticeQuery.DefaultBuildingBlock`, job-lattice snapshot, or preview-lattice snapshot); unstable sites
  are smaller translucent spheres keyed to the site. Site colors follow a deterministic species palette (stable
  per particle id order, colorblind-safe option, high-contrast variants), or site-energy overlay values when
  parameterization coloring is active. Atom labels/indices are optional overlay labels with screen-space collision
  suppression; hover shows name/type/site/particle/P/cell/linear position/instance.
- **Tag identity (resolved):** every cell atom copy is tagged
  `SceneTag("cellSite", ObjectId: siteId, StableId: particleId.ToString("D"), Detail: $"P:{P}", Location:
  new SceneLocation(cellA, cellB, cellC, P, linearIndex, instanceIndex))`, where `linearIndex = ((cellA * B +
  cellB) * C + cellC) * PositionCount + P` matches the generated-lattice order; default-unit-cell copies use
  `cellA=cellB=cellC=0` and `linearIndex=P`. The `Location` plus `InstanceIndex` distinguishes multiple cells of
  the same site/P, so hover/selection/picking identifies the exact hit copy. For job/preview lattice occupancy the
  same `cellSite` domain is retained with `StableId` set to the occupying particle and `Detail` carrying
  `occupancy:{Default|JobLattice|PreviewLattice}` (plus the site/source identity); hover/inspector show cell, P,
  linear index, site, particle, and source. Occupancy/doping choices are **inspector-only plus owning-site
  navigation** (`ModelPath("cellSite", siteId)`); a doping preview is not a separate editable object; a tag for an
  explicit doping marker uses `SceneTag("doping", dopingId, ...)`, is inspector-visible, and navigates to
  `ModelPath("doping", dopingId)` if that doping exists (otherwise stale-tag handling). Hidden/inactive copies are
  omitted from the picker; selecting a site in an editor highlights all copies with that site id while the exact
  picked copy stays outlined via `Location`.

### 3.3 Transitions

- KMC transitions use the reference path from `KineticTransition.ReferencePath` resolved by
  `ITransitionPreviewService` (`TransitionPreview.ResolvedPath` positions; MMC transitions use the two site
  positions from `TransitionPreview` Metropolis output). `TransitionSceneSource` passes that already-computed
  `TransitionPreview` so the preview scene builder does not call the service again.
- Path modes: `None` = reference path only; `Local` = symmetry-equivalent paths in the unit cell/render box
  (using `TransitionPreview.ExpandedPaths`/space-group operations, canonical positions/P1 matching the engine);
  `Full` = all symmetry-equivalent periodic paths translated over the supercell cells; `FullWithClip` = `Full`
  clipped to the render box. Full modes are capped/degraded with a visible warning (never silently drop without
  reporting); instancing keeps repeated geometry cheap.
- Dynamic linkers render as two-headed arrows; static linkers as thin cylinders/segments without arrowheads, so
  the distinction is shape/arrowhead, not color alone. Arrow endpoints are shortened along the segment by the
  atom/site sphere radius plus margin to avoid intersecting spheres. Selecting a transition highlights all
  equivalent paths and links to its `SceneTag("kineticTransition"|"metropolisTransition", id, "path:index")`;
  path point detail maps to the path row.

### 3.4 Pairs, clusters, and energy overlays

- Stable/unstable pair interactions come from `IEnergyPreviewService.TryCreatePairPreview` (and the snapshot
  energy tables) as directed geometries with `EquivalentImages`/offsets; base geometry is the reference pair and
  the "symmetry equivalents" toggle adds every symmetry-equivalent image/replication in the box. Each pair is a
  cylinder split at the midpoint colored by endpoint species (or energy overlay colors), with `IsChiral`/
  `ChiralPartnerGeometryId` producing an explicit chiral-partner marker/legend item and paired outline pattern
  (never color only). **Pair tag:** `SceneTag("pair", ObjectId: centerSiteId, StableId: geometryId, Detail:
  $"energy:{energyId};centerSite:{centerSiteId:D};partnerSite:{partnerSiteId:D};centerP:{centerP};partnerP:{partnerP};offset:{a},{b},{c};chiral:{isChiral};partnerGeometry:{chiralPartnerGeometryId ?? ""}",
  Location: <representative cell/P/instance>)`; the chiral-partner marker is its own tag with `StableId =
  chiralPartnerGeometryId` and `Detail` linking `partnerOf:<geometryId>;energy:<energyId>`. Because `GeometryId` and
  `EnergyId` are strings (not GUIDs), they live in `StableId`/`Detail`, never in `ObjectId`. Pair picking is
  inspector-visible (sites, geometry/energy ids, distance, chiral status/partner, occupancy particles); full-viewer
  navigation resolves the active selected parameterization template's pair set
  `ModelPath("parameterization", templateId, "stablePairSets/{energyId}"|"unstablePairSets/{energyId}")` when
  that template/row exists, otherwise falls back to the owning centre site `ModelPath("cellSite", centerSiteId)`.
  Stale pair/energy/site targets drop the selection with a notice. Energy lookup uses `EnergyId` and occupied
  endpoint particle ids (unknown/void -> neutral/0 eV with tooltip).
- Clusters use `Cluster`/`ClusterGeometryPreview` (center + ordered offsets) plus symmetry-equivalent centres from
  the resolved space group; base geometry plus equivalents toggle; cluster rendered as surrounding markers and a
  polygon/fan of edges/triangles from the centre (`Polygon`/`Bond` nodes), with status warnings (unresolved,
  out-of-range, filtered, duplicate, centre-equivalent) preserved in labels/tooltip/summary, selected cluster
  highlighted, and energy lookup by `ClusterEnergyId` plus the occupied `(center, surrounding...)` tuple (canonical
  group values; missing -> 0 eV). **Cluster tag:** `SceneTag("cluster", clusterId, StableId: clusterEnergyId,
  Detail: $"offset:{index}"|"centre", Location: <cell/P/instance>)`; it navigates to `ModelPath("cluster",
  clusterId)` and offset detail selects that row; `ClusterEnergyId` is string `StableId`.
- Parameterization overlay: selected template (or implicit all-zero default) is compiled/applied through the
  snapshot; a diverging palette maps zero to a neutral color with symmetric/defined min/max bounds, and a legend
  shows min/max, zero, units (eV), template name/signature, and unavailable/stale status. Chiral pairs share the
  legend/chiral marker; site-energy coloring uses the same diverging palette/zero-neutral rule. No energy overlay
  when the compiled model/template is invalid: geometry still renders in species colors with a warning.

### 3.5 Guides, labels, hover, and scene tags

- Optional axes triad, view cube, scale bar in Å, render-box wireframe, site labels/indices/distances are viewport
  overlay/guide items (§2.2 host-side overlay model, not pickable backend geometry), with depth/visibility and
  collision suppression rules; the scale bar derives from camera zoom and cell Å units. Hover returns
  `PickResult.Tag`/node/hit point and builds tooltip data (name, type, site, cell/P/linear index, distance, energy,
  chiral partner, filtered status). `SceneTag` domains are `cellSite` (including occupancy/doping-sourced lattice
  positions, identified by `Location`/occupancy detail), `cluster`, `kineticTransition`, `metropolisTransition`,
  `pair`, and `doping` (explicit doping marker); there is no separate `latticePosition` domain. Navigation maps:
  `cellSite`/occupancy -> owning site editor `ModelPath("cellSite", siteId)`; `cluster` -> `cluster` editor;
  transitions -> their editor; `pair` -> parameterization pair row if available else owning centre site; `doping`
  (if a doping marker/tag is emitted) -> `ModelPath("doping", dopingId)` when that doping exists. All full-viewer
  navigation goes through `ViewerNavigationTargetProvider`/the shell `INavigationService`; stale/deleted object ids
  drop selection/target with an Application-console notice and no exception; unknown tag domains are inspector-only
  (never throw).
- Scene summary data includes counts by category, visible categories, camera, render box, labels/guides state,
  styles, overlay/template, occupancy, selection, and renderer mode for both accessibility text and deterministic
  JSON export (§6/§5).

### 3.6 Resolving actual API/spec inconsistencies

- `EnergyNeighbourShell`/`EnergyNeighbourPoint` currently lack 3D positions/offsets. **Chosen (owner-approved):**
  add two additive init properties to the existing `EnergyNeighbourPoint` record while keeping the positional
  constructor source-compatible:
  `public Vector4I Offset { get; init; }` and `public Cartesian3 Cartesian { get; init; }` (types from
  `Mocassin.Core.Geometry`). `EnergyGeometryPreviewService` sets `Offset` to the radial image offset
  `(a,b,c,PartnerP)` relative to the centre cell and `Cartesian` to the cell-transformed partner image position
  (`ToCartesian(encoder.Positions[PartnerP] + (a,b,c))`). No new Symmetry type is added. Update Symmetry
  `PublicAPI.Unshipped.txt`/baseline and add a Symmetry test asserting the offset/Cartesian values match the mesh
  positions/distance. This lets the radial-shell preview render real geometry instead of a fabricated 2D angle.
- `Cluster` lacks per-instance chiral metadata; spec-27's "chiral partner indication" is resolved as a directed
  **pair** property (existing `IsChiral`/`ChiralPartnerGeometryId`); clusters show symmetry-equivalent fans and
  energy identity grouping. The design does not invent a cluster chirality property.
- `LatticePreview` returns counts/populations, not lattice particles; the viewer adds the `PreviewLattice` variant
  over the same shared `SupercellGenerator`/preview seed rather than changing `LatticePreview`'s payload.
- `TransitionPreview.ExpandedPaths` covers symmetry-equivalent unit-cell paths, not all periodic translations;
  scene path builders derive `Full`/`FullWithClip` translations from the same resolved/symmetry data and test
  `None`/`Local` against `TransitionPreview.ExpandedPaths` and `ResolvedPath`, and `Full` against periodic
  translation rules.
- `ViewSettings` default camera `[0,0,0]`/target `[0,0,-1]` is a shipped placeholder used by existing fixtures.
  The viewer treats an unchanged default `CameraSettings` as "not yet framed": it displays a computed
  `FrameBounds` camera without rewriting the project; a user camera gesture/reset commits the framed camera.
  Existing fixture canonical bytes/hashes stay valid until the user edits view state.
- `ObjectStyle` currently has open additional keys; §5 promotes `opacity`/`roughness` to optional known keys and
  validates them without changing existing JSON/fixture hashes when absent.

## 4. Camera, interaction, picking, selection

- Full camera controls: turntable orbit, pan, exponential dolly zoom, reset, frame all, frame selection, frame
  render box; perspective/orthographic toggle; configurable FOV/near/far from project view settings; smooth
  camera animation over ~150 ms (disabled/skipped for large scenes or reduce-motion settings; reduce-motion always
  disables animation). Embedded previews share the same controller but default to a compact deterministic framing
  and have no persisted camera; their orientation selector (`3D`/`a–b`/`a–c`/`b–c`) maps to canonical camera
  presets.
- Pointer: left drag past 4 px orbits; click without drag picks; middle/right drag pans; wheel zooms over the
  viewer viewport (the viewer handles wheel in the pointer-wheel routed event only while the pointer is over the
  viewport and marks it handled, so a scrollable editor card does not scroll; wheel outside the viewport or at an
  edge while the viewer is at zoom limits falls through to the surrounding `ScrollViewer`). Ctrl+click toggles
  multi-selection; double-click focuses selection (or hit point). Touch maps one-finger drag to orbit, two-finger
  pinch to zoom, and two-finger drag to pan via Avalonia gesture recognizers/view contract events; touch does not
  dispatch a click unless movement stays below the 4 px threshold. Keyboard (when a viewer control has focus, not in
  a text field/overlay): arrows rotate, `+`/`-` zoom, `R` reset to framed camera, `F` frame selection else frame
  all; `Shift+F` frame all; `Escape` is not consumed by the viewer. Gallery/menu global gestures (`Ctrl+R`,
  `Alt+Left/Right`, `F5`, `F1`, `Ctrl+Tab`, `Ctrl+W`, `Ctrl+1..9`, palette, dialogs) remain unchanged and take
  precedence with their modifiers; viewer plain-key handling marks only its unmodified keys handled. Reduce-motion
  disables camera animation (all camera moves apply immediately, including focus/frame transitions); the
  interaction contract records this scoping.
- Picking uses `Picker` CPU rays against analytic primitives with a per-scene bounding hierarchy; hidden/inactive
  nodes and unpickable guides are skipped; topmost hit by distance returns `SceneTag`/hit point/instance. Split
  pair cylinders/arrow/polygon ray tests follow their geometry. A 10⁵-node pick target is < 50 ms; a per-scene
  `Picker` is rebuilt only with scene geometry (cached with the scene) and picking is independent of render
  backend (works identically in Vulkan and software 2D mode).
- Selection: `ViewerInstanceViewModel` owns a typed `ViewerSelection` (ordered `SceneTag`s + hover); full viewer
  selection publishes through `IProjectObjectSelection` and the inspector; single click selects and opens/focuses
  the owning model editor through `INavigationService`/`ModelPath(domain,id)` (viewer tab remains open), while
  double-click/Enter focuses the same target; selecting in an editor publishes its selected object ref so the
  open viewer highlights it; stale/deleted tags are dropped with an Application-console notice and never throw.
  Embedded preview selection is host-local via the detail VM's selection adapter (path point row, cluster offset
  row, filter row, or local highlight/summary), never edits or navigates tabs; each editor card offers an explicit
  "Open in 3D viewer" action to navigate the full viewer with the object selected. Hidden/inactive nodes are not
  pickable. Multi-select is supported in the full viewer with Ctrl-click and inspector listing; box-select is
  deferred.

## 5. Styles, settings, accessibility, and persistence

### 5.1 Project view settings and app-local preferences

- Project `viewSettings` remains the document-scoped storage: `camera`, `renderBox`, `background`, `objectStyles`.
  Camera is per project; per-object styles are keyed by stable `objectId` (site/transition/cluster/particle/
  category pseudo-ids use the owning model object id; category defaults live in app preferences). `ObjectStyle`
  gains optional known `opacity` (0–1) and `roughness` (0–1) fields (additive optional fields in
  `contracts/manifest.json`, converter, validator `PROJ021`, docs/schema regeneration; absent fields preserve old
  canonical bytes/hashes). Unknown additional primitive keys remain round-tripped untouched. `background` accepts
  `theme`, `dark`, `light`, `transparent`, or `#RRGGBB`/`#RRGGBBAA`; unknown values are preserved and fall back to
  the theme background. Reset-per-object removes that style entry; reset-all clears `objectStyles` (one mutation).
- **Write path:** add typed `ProjectEditor` view-settings operations (`SetViewCamera`, `SetRenderBox`,
  `SetViewBackground`, `SetObjectStyle`, `RemoveObjectStyle`, `ResetObjectStyles`) and
  `ProjectDocument.ApplyViewSettings`/`ProjectEditCoordinator.ApplyViewSettings` with
  `ProjectChangeKind.ViewSettings`. View-settings edits are validated, mark the document dirty through the normal
  document hash, but are **not** undo entries and do not clear redo; model undo/redo preserves the current
  `ViewSettings` when restoring model state. `ValidationCoordinator` ignores `ViewSettings` changes (no
  revalidation), and the model hash/compiler cache is unchanged. A per-session `ViewSettingsWriter` coalesces
  camera gestures (~250 ms after gesture end) and flushes pending state before save/close/autosave; style/reset
  edits commit immediately. Read-only sessions never persist view state (session-local viewing only, existing
  read-only banner); the viewer never calls any scientific edit operation.
- **App-local settings** `mocassin.settings` gains an additive `viewer` block (no schema bump; `spec-23a` §6.1 and
  `docs/reference/file-layout.md` updated): quality preset (`low`/`medium`/`high`), embedded preview quality
  (default `low`), MSAA/FXAA flags (SSAO default off/optional), render stats, axes/view cube, atom scale, bond
  radius, arrow thickness, label visibility, lighting preset, color-blind-safe palette, and default background
  mode. Reader is tolerant with warnings/defaults like other blocks. Presets "Structure", "Transitions",
  "Interactions", and "Publication" are deterministic combinations of **app-local presentation defaults**
  (category visibility/label/overlay/lighting/quality fields); applying a preset updates the app-local
  `viewer.preset` and those presentation fields in memory and persists through the settings service (one settings
  write), never mutating project `viewSettings` (camera, render box, background, per-object styles remain intact).
  "Reversible" concretely means choosing another preset or "Reset viewer defaults" overwrites the preset
  presentation fields with the defaults/another preset in one settings mutation; it does not undo project style
  edits or model edits and does not delete per-object styles; an immediate previous preset can be reselected.
  The full viewer exposes style/settings editing; embedded previews only read effective project/app settings and
  never edit them. The owner accepted the view-settings write semantics described in this section.
- Controls: full-viewer guide overlays use all four scene categories; embedded previews default to Structure-like
  visibility plus their own focal content, quality `low`, no chrome, reduced label density, and no persisted camera.
  Both modes share fallback, keyboard, accessible names/help, and textual summaries.

### 5.2 Accessibility and fallback contract

- Every viewer control is one focus stop with a role/name ("3D viewer", "Site preview", "Path preview", "Cluster
  preview", "Radial shell preview", "Lattice preview"), HelpText describing camera keys/picking, and a textual
  scene summary ("12 atoms, 3 sites, 2 transitions; selected O at …; 2D projection (software renderer)").
  Numeric tables, summaries, tooltips/accessible descriptions, and the textual summary carry all state; color is
  never the only carrier (stability uses size/translucency/glyph/word; filtered/warning points use shape/border
  and text; dynamic/static linkers use arrowhead vs segment; selection uses outline/width plus inspector text).
  High-contrast theme overrides viewer background/axes/selection/legend roles; a colorblind-safe species palette
  is selectable; hover/tooltip is supplementary to focusable/selectable rows and summaries. On **macOS** (and any
  platform where the selector chooses the platform-default software mode) the full viewer and previews show the
  normal "2D projection (software renderer)" status/HelpText, not a failure/error banner. On **Windows/Linux**, an
  unexpected unavailable/failed Vulkan fallback shows the diagnostic banner with a named "Open diagnostics" action
  that activates the Application console with a structured renderer report (loader/device/version/reason/fallback
  mode/log path) and a copy action; embedded previews show a compact inline status/help text and stay usable. The
  software 2D backend is always available, including headless; it renders the same scene/camera/picking with the
  same accessible summaries.

## 6. Performance, export, and embedded instances

### 6.1 Instancing, cache, LOD, culling

- Spheres/cylinders/arrows are instanced: one `SceneNode`/`InstanceBuffer` per mesh key/material category (atoms
  grouped by species/site/LOD; pair/transition batches where possible), not one node per atom. Static geometry is
  cached per model hash + category/occupancy/preview kind; style changes reuse cached geometry; model edits
  invalidate only affected categories (structure hash/model hash key in `ViewerSceneService`). Frustum culling uses
  node/instance bounds; LOD selects subdivision/impostor spheres at low quality/large scenes and reduces
  subdivisions during interactive camera motion with a quality restore on idle. CPU picking uses a rebuilt-on-
  scene BVH; GPU picking/id pass is deferred. Scene building is off-thread/cancellable with progress for large
  models.
- Quality presets: Low = impostor/billboard spheres or lowest subdivisions, no MSAA, simplified labels, embedded
  preview default; Medium = moderate sphere subdivisions, FXAA/light MSAA, 20×20×20 medium target ≤ 500 MB GPU;
  High = higher subdivisions/MSAA, full labels/overlays. Backend reports draw calls/instances/culled nodes/upload
  bytes/frame ms; renderer attempts no more than 30 FPS minimum on the reference integrated GPU and degrades
  quality/LOD, reports stats, and suppresses nonessential labels when budgets are exceeded.
- **Embedded multi-instance budgets/lifecycle (additional to single-scene budgets):** each preview instance uses
  `Mode=EmbeddedPreview`, quality `low`, preview scene cap (e.g. ≤ 10k atoms shown with decimation/warning beyond
  the cap), 48 MB GPU budget and a small static mesh library; per-window scheduler caps visible GPU preview hosts
  and suspends hidden/background ones; full viewer remains ≤ 500 MB. Deterministic byte-budget/LOD tests validate
  these budgets now; hardware multi-instance hide/show/disposal/memory measurements are deferred to the
  measurement runbook (§1.4) and are not claimed verified on CI.

### 6.2 Export

- Full viewer exports current viewport PNG at configurable resolution (viewport up to 4K), opaque or transparent
  background, via `IViewerFrameCapture`/Views `ViewerFrameCaptureService`: it obtains the base 3D frame from
  `IRenderBackend.CaptureAsync` (or `Software2DRenderBackend`), composes the same `ViewerOverlayModel` through the
  same `ViewerOverlayRenderer` used live (labels/indices/guides/selection/legend included), then encodes with
  `PngFrameWriter` and writes through additive binary save methods on `IStorageService`/`AvaloniaStorageService`.
  Live-only transient tooltips/toasts/focus rings/cursor/banner/diagnostics/document chrome are intentionally
  excluded (§2.2). With labels/guides/selection enabled, the capture deterministically contains those overlays and
  the scene summary records their enabled state; PNG dimensions/background/determinism are tested on the software
  backend in headless mode while Vulkan/driver-version differences remain accepted per the spec contract.
- Scene summary JSON (`viewer-scene-summary/1`, deterministic key order, no timestamps): project id, model hash,
  model signature, camera, render box, visible categories, effective styles (including unknown keys), overlay
  template id/signature, occupancy mode/job selection, preset/quality, counts, selection, renderer mode, and
  fallback reason. Export through text storage; no trajectory/video commands exist.
- Benchmark/proxy evidence: `Mocassin.Benchmarks/Viewer/ViewerSceneBenchmarks.cs` measures scene build/pick/update
  on CPU off-GPU; PR-fast tests use deterministic proxies (instance counts/draw-call bounds/cache hits/bounds
  checks/byte estimates) rather than wall-clock asserted durations. Real GPU FPS and multi-instance measurements
  are supplied only by a later hardware run per the durable deferred measurement runbook in
  `platform-checklist.md`/ADR 0023 (§1.4), not by CI.

## 7. UI integration and 2D preview replacement

### 7.1 Reusable component and full viewer

- `ViewerInstanceViewModel` (reusable, one per host) owns scene request/result, camera, selection/hover, effective
  styles, render settings/mode/fallback status, legend/summary, lifecycle/cancellation/disposal; it has no
  document or shell dependency. `ViewerSceneRequest` pairs a typed `ViewerSceneSource` (§3.1) with presentation
  options and a selection target; `ViewerSelectionAdapter` callbacks connect optional host row selection without
  coupling to a document. A `ViewerControl` (`Mocassin.App.Views/Viewer`) binds to `ViewerInstanceViewModel` in
  both modes: `EmbeddedPreview` shows only the viewport + compact status/fallback and focus/accessibility behavior;
  `Full` adds toolbar/settings panel/legend/export/diagnostics. `ViewerControl` hosts the Vulkan/software frame
  surface plus the shared `ViewerOverlayRenderer`; full-viewer export calls `IViewerFrameCapture` which composes
  that same overlay (§2.2/§6.2). `ViewerDocumentViewModel` (`model.viewer`, project-scoped `DocumentKey("model.viewer",
  projectId)`) hosts the full `ViewerInstanceViewModel`, implements `IInspectorContributor`, exposes commands and
  settings, and is resolved by `ViewLocator` to `ViewerDocumentView` (consistent with document conventions;
  embedded `ViewerControl` is used directly, not through `ViewLocator`). On macOS the full viewer and embedded
  previews show a normal "2D projection (software renderer)" status/help text, not an error banner; Windows/Linux
  fallback shows the diagnostics banner.
- Explorer: a separate `ViewerExplorerNodeProvider` contributes a top-level `Viewer` node (`project.viewer`,
  path `ModelPath("viewer", project.Id)`, icon `viewer`). Command `model.open.viewer` (Model menu, palette label
  "Show: 3D Viewer") opens/activates the document. A `ViewerNavigationTargetProvider` claims domain `viewer`
  (unique) and maps `ModelPath("viewer", objectId, sourceDomain)` from "Show in 3D" actions to the full viewer
  with the object selected; stale/unknown ids open the viewer without selection and report a notice. No new
  global state; active project resolves the document.
- Full viewer layout follows the shell fraction/splitter rules: toolbar, viewport (star), optional resizable
  settings/legend panel (fraction/minimum, collapsible), focus order/accessible names, no fixed width next to a
  star. It updates on project `ProjectChanged`/validation without losing camera/selection when compatible; model
  changes rebuild/caches scenes and mark scene stale while building; read-only sessions show the shared banner and
  disable style/camera persistence edits while allowing local camera/view use. Spec-28 future selection links can
  publish the same `IProjectObjectSelection`/viewer selection seam.

### 7.2 Replacing the current 2D previews (owner requirement, confirmed)

The design inspects all current local geometric previews and replaces them explicitly. The owner confirmed the
scope below: delete all four old 2D controls outright, replace them with embedded reusable viewer instances, add
the Doping preview embed, defer job-template/simulation geometric previews, let embedded clicks sync local rows
only while full-viewer clicks navigate to the editor, and keep numeric/tabular/help-text equivalents authoritative
with the software 2D fallback.

| Current surface | Current control/view | Replacement | Inputs / selection / read-only behavior |
| --- | --- | --- | --- |
| Sites detail P1 orbit preview (`CellSiteDetailView`) | `CellSiteProjectionControl` (Canvas points) | Embedded `ViewerInstanceViewModel` + `ViewerControl` in the same bordered preview card, fed by `StructureSceneSource` | Editor supplies the candidate/committed `PreviewProject` snapshot + matching `StructureModel`, its already-computed `StructurePreview`, candidate `StructureSceneSite` descriptors (new site ids/names/stability), selected site id, highlighted orbit `P` set, and orientation (`3D`/`a–b`/`a–c`/`b–c`); scene builder does not re-query the structure preview or committed site indices. Highlights selected candidate orbit/reference; hover P/candidate site/stability; click selects local candidate point/row (no project edit/navigation); orbit/whole-structure tables remain authoritative text alternative; compact Low quality, no persisted camera. |
| KMC transition detail path preview (`KineticTransitionDetailView`) | `KineticPathProjectionControl` (Canvas points/labels) | Embedded `ViewerInstanceViewModel` + `ViewerControl` replacing the 2D card; keep path text/row list; fed by `TransitionSceneSource` | Editor supplies its already-computed `TransitionPreview` (`ResolvedPath`/`ExpandedPaths`), `TransitionRef`, path mode (`Local` compact) and selected path indices; scene builder does not call `ITransitionPreviewService` again. Shows reference path points/markers, dynamic/static styling, selected path/hover; click path point selects the host path row; row selection highlights point; 3D orientation presets replace plane wording; text alternative/summary/diagnostics stay; read-only. |
| Cluster detail mini preview (`ClusterDetailView`) | `ClusterMiniPreviewControl` (DrawingContext dots) | Embedded `ViewerInstanceViewModel` + `ViewerControl` in the existing preview card; fed by `ClusterSceneSource` | Editor supplies its already-computed `ClusterGeometryPreview` (center + offsets/status), cluster id and selected offset index; scene builder does not re-query `IEnergyGeometryPreviewService`. Shows markers, fan/polygon, status glyphs/text; click surrounding point selects offset row; selected row highlights; summary/permutation table stay authoritative; read-only compact. |
| Stable/unstable environment radial shell (`StableEnvironmentFormView`, `UnstableEnvironmentDetailView`) | `EnergyRingDiagramControl` (DrawingContext rings/dots) | Embedded `ViewerInstanceViewModel` + `ViewerControl` in the same card, using real 3D shell geometry; fed by `EnergyShellSceneSource` | Editor supplies its already-computed `EnergyNeighbourShell` (with additive Cartesian/Offset), cutoff, effective filters and selected filter index; scene builder does not re-query the preview service. Centre site(s)/shell points, cutoff sphere/render box, selected filter highlight, filtered points with text/glyph; hover site/distance/filter; click matching shell point selects matching filter row when present; numeric filter table/summary stay authoritative; read-only compact. |
| Doping preview auxiliary panel (`DopingEditorAuxiliaryView`) | No geometric control; sequence/tables only | **Add** a compact embedded viewer card in the results column above/beside the sequence | Current preview request (`LatticePreview.Request` + `Dopings`) rendered via the `PreviewLattice` occupancy variant of `ViewerModelService`/`LatticePreviewSceneSource` using the shared deterministic preview seed (not the selected job lattice); failure/fallback shows default building-block occupancy with an explicit warning; read-only; hover cell/site/particle; no row selection; numeric counts/charge/populations remain authoritative; only shown when a preview exists (with fallback/empty text otherwise). |
| Job-template expansion/config preview (`JobTemplateExpansionPreviewView`) and simulation preview (`SimulationDetailView`) | Text/table previews only, no geometric view | **Deferred** in this change; keep existing tables/status | Decision: these previews show counts/diagnostics/overrides, not a geometric model; the selected job lattice is available in the full viewer occupancy selector and Doping preview shows its own requested preview lattice. Revisit after embedded previews ship; do not add a new 3D surface here without a follow-up. |
| Other 2D geometric helpers/state | `SiteProjection`, `KineticPathProjectionBuilder`, `SiteProjectionPointViewModel`, `KineticPathProjectionPointViewModel` coordinate fields; `CellSiteDetailViewModel.ProjectionPoints`/`RebuildProjection` (2D coordinates), `KineticTransitionDetailViewModel.ProjectionPoints` 2D coordinates; `EnergyRingDiagramViewModel`/`EnergyRingPointViewModel`/`EnergyRingDistanceViewModel` (incl. display angles); `ClusterMiniPreviewViewModel`/`ClusterMiniPreviewPointViewModel` | Remove outright from production UI and view-model graph; replace with typed `ViewerSceneSource` adapters + lightweight row/selection/summary adapters (`EnergyShellSummaryViewModel`, `ClusterPreviewSummary`, path-row/site-row models without X/Y angles) | No duplicate 2D geometry path remains. Tests that only exercised 2D pixel positions/angles are replaced by scene/camera/fallback and row/selection tests; accessible numeric text alternatives remain; `EmbeddedPreviewReplacementTests` asserts no old control/view-model type remains. |

The four old 2D controls (`CellSiteProjectionControl`, `KineticPathProjectionControl`,
`ClusterMiniPreviewControl`, `EnergyRingDiagramControl`) and their old 2D state/view-model geometry
(`SiteProjection`, `KineticPathProjectionBuilder`, `SiteProjectionPointViewModel`,
`KineticPathProjectionPointViewModel` X/Y fields, `CellSiteDetailViewModel.ProjectionPoints`/`RebuildProjection`
and its 2D coordinates, `KineticTransitionDetailViewModel.ProjectionPoints` 2D coordinates,
`EnergyRingDiagramViewModel`, `EnergyRingPointViewModel`, `EnergyRingDistanceViewModel`, `ClusterMiniPreviewViewModel`,
`ClusterMiniPreviewPointViewModel`) are deleted outright; code-behind/theme tests for them are deleted.
`EnergyShellSummaryViewModel` keeps only summary text and selected-filter state, and cluster/path/site/ring
adapters keep only row/selection/text state; no duplicate 2D rendering path remains. The shared software 2D
projection backend is the only fallback/headless render path.
`CellSiteProjectionTests` is replaced by `EmbeddedPreviewReplacementTests` and `ViewerSceneBuilderTests` plus
scene/camera/fallback coverage; `CustomControlThemeTests` drops deleted control cases and gains embedded viewer
theme/high-contrast fallback cases. Affected screenshots (`sites-*`, `energy-stable-*`, `energy-unstable-*`,
`energy-cluster-*`, `kinetic-path-*`, `kinetic-transition-*` and any other containing the old controls) are
regenerated via the documented baseline command and reviewed; existing numeric/accessibility assertions stay.

### 7.3 Multi-instance API and capability summary

- Reusable types: `ViewerInstanceViewModel` (state/lifecycle; one per instance), `ViewerControl` (view),
  `ViewerSceneService`/`ViewerSceneBuilder` (pure scene producers), `ViewerModelService` (read-only compiled/
  parameterized snapshot), `AvaloniaRenderHost` (one backend lease/backend session per instance presenting
  Vulkan offscreen frames or software frames), `IRenderWindowSessionService`/`IRenderWindowSession`/lease (backend-
  neutral per-window sharing seam; internal Vulkan `VulkanDevicePool` shares one device/queue across leases), and
  `ViewerWindowScheduler` (per-top-level visible-host admission/budget; not a process-global singleton).
  `IViewerRenderSession` is the view-model-to-host capture/status seam; tests supply a software/fake session.
- Independent state includes scene, camera, selection, hover, styles/overrides, render settings, loading and
  fallback status, cancellation, and disposal. Multiple instances can be attached in the same editor/document,
  in different documents/tabs, and while hidden; each instance's events/commands operate only on itself.
- Existing editor tests and docs updated: `spec-24a` (Sites preview), `spec-24b` (KMC path preview),
  `spec-25` (energy/Doping previews and "Show in 3D"), `ui-architecture` (Viewer document/control/host and
  embedded previews), `ui-interaction-contract` (viewer document layout/focus/key scoping, embedded preview tab
  stop), `ui-visual-contract` (viewer surfaces/high-contrast/fallback banner), `platform-checklist` (durable
  deferred hardware measurement runbook/evidence schema), `docs/user-guide/viewer.md` +
  `docs/user-guide/structure.md`/`energy.md`/`lattice.md`/`transition-kmc.md`, and
  `docs/getting-started/installation.md` (remove "viewer arrives later"). Also updates `AGENTS.md`,
  `dev/docs/specifications/README.md`, and `README.md` status text.

## 8. Tests, evidence, and documentation updates

### 8.1 Named tests and focused commands

New test project `Mocassin.Rendering.Tests` (xunit 2, xunit runner, test SDK; no new package versions) in
`Mocassin.slnx`:

- `SceneGraphTests`, `CameraTests`, `CpuRayPickerTests`, `Software2DRenderBackendTests`,
  `PngFrameWriterTests`, `SceneSummaryExportTests`, `RenderBackendLifecycleTests`, `ViewerProjectionTests`,
  `ViewerOverlayModelTests` (projected labels/guides/selection/legend deterministic primitives, typed tags).
- `RenderBackendFrameContractTests` (live-frame delivery, fake/software backends):
  `LiveFrameCompletionCopiesImmutableImageAndOrdersSequences`,
  `LatestWinsBackpressureSupersedesPendingAndDropsInFlightStale`, `HiddenAndResizedFramesCompleteDropped`,
  `DisposedBackendReturnsDroppedDisposedStopsEventsAndCaptureThrows`, `Software2DCompletesThroughSameContract`.
- `RenderWindowSessionTests` (`IRenderWindowSessionService`/lease, internal pool instrumentation):
  `TwoHostsInOneWindowShareOneSessionLeasePoolAndDevice`,
  `DisposingOneLeaseKeepsOtherHostAndPoolAlive`, `HiddenReleaseReleasesGpuResourcesAndLease`,
  `LastLeaseDisposalDestroysPoolDeviceAndReshowAcquiresFreshLease`,
  `SessionDestroyDisposesAllLeasesAndDisposedSafety`, and
  `DeviceLossRecreatesOncePerSessionAndFallsBackToSoftware` (plus fake/pool factory tests for two leases sharing
  one internal Vulkan pool/device).
- `RenderBackendPolicyTests` (neutral factory/probe selection):
  `WindowsLinuxSelectHighestPriorityAvailableFactoryAndSoftwareOnProbeFailure`,
  `MacOSSelectsSoftwareWhenNoMacOSGpuFactoryIsAvailableWithNormalPlatformMode`,
  `VulkanProbeUnavailableDeviceFeatureFallsBackWithReason`, `DeviceLossRetriesOnceThenFallsBackToSoftware`,
  `FutureMetalFactoryCanRegisterWithoutChangingSelectionSignature` (fake factory only; no Metal package/code), and
  `NoOpenGLOrMetalBackendFactoryIsRegistered`.
- `ShaderResourceTests`: `EveryVulkanShaderSpirvIsWellFormedAndEntryPointsBind` (SPIR-V magic/version/word
  alignment/entry points/descriptor binding metadata/source hash; no GPU/SDK).
- `VulkanBackendTests` (lavapipe/conditional; skip with recorded "Vulkan unavailable" when loader/ICD absent):
  `ProbeReportsCapabilitiesWithoutCreatingWindow`, `OffscreenInstancedSceneRendersAndReadsBackBgra`,
  `ResizeDpiAnd4KTransparentCaptureRecreateTargets`, `DevicePoolSharesDeviceAcrossLeasesAndReleasesOnLastLease`,
  `PerInstanceBudgetsDegradeOrFallbackAndHiddenReleaseFreesResources`, and `DeviceLossFallsBackOrRecreatesOnce`.
  No OpenGL tests and no Metal tests exist in this change; macOS software-fallback cases live in
  `RenderBackendPolicyTests`/`ViewerFallbackExportTests`.

`Mocassin.Packages.Tests/Visualization`:

- `ViewerModelServiceTests`:
  - `CeriaSnapshotApplyAndDefaultValues` (ceria snapshot/apply/default values; deterministic cache key; no
    format/scientific mutation);
  - `InvalidUnrelatedTemplateDoesNotBlockGeometryOrSelectedTemplate` (project with an invalid unrelated
    parameterization/job/build template still compiles the model and applies the selected valid template; no
    project-wide template error gates geometry);
  - `StaleSelectedTemplateDisablesOverlayButKeepsGeometryAndOccupancy` (selected template signature mismatch
    returns `Energy = null`, `IsEnergyOverlayAvailable = false`, diagnostics, while `Snapshot`/default/job lattice
    still render);
  - `InvalidModelReturnsFailureResultAndDefaultFallback` (model compile failure returns `IsModelCompiled = false`
    with diagnostics; scene service still renders Symmetry geometry/default occupancy with warnings);
  - `JobLatticeGenerationWorksAlongsideParameterizationSelection` (selected job template/config + selected
    parameterization template both succeed independently; job failure falls back default with warning);
  - `DopingPreviewOccupancyMatchesSharedPreviewGenerator` (PreviewLattice request+dopings with shared deterministic
    preview seed produces the same per-site populations/occupancy as the shared preview generator for that
    supercell/doping list).
- `EnergyPreviewTests` Symmetry addition: `EnergyNeighbourPointOffsetAndCartesianMatchShell` (asserts `Offset` and
  `Cartesian` match the radial shell image/distance; plus Symmetry `PublicAPI.Unshipped.txt` update).

`Mocassin.Core.Tests`/`Mocassin.Symmetry.Tests` additions: `ViewSettings` `opacity`/`roughness` round-trip/validation
and `EnergyNeighbourPoint` additive properties tests (existing `ProjectFormatTests` extended; Symmetry
`PublicAPI.Unshipped.txt`/baseline updated).

`Mocassin.App.Tests/Viewer` and affected editor tests:

- `ViewerSceneBuilderTests` (ceria 4/8/24 site orbit expansion = 36 P1 positions, cell frame, atom counts/
  positions, stable/unstable styling, occupancy modes, render-box clipping, labels/guides, deterministic order),
  including `NewlyAddedCandidateSiteAndStabilityEditUseCandidateSiteMetadata` (candidate site id/name/stability
  drives styling/tag/hover; no stale committed index).
- `ViewerSymmetrySceneTests` (None/Local/Full/FullWithClip expansion matches engine `TransitionPreview`/resolver;
  dynamic/static arrow styling/shortening; pair equivalents/chiral markers; cluster equivalents/fans/status).
- `ViewerEnergyOverlayTests` (template/apply values, zero-neutral diverging palette, legend min/max, stale/
  unavailable overlay, site-energy coloring, unknown/no template behavior).
- `ViewerPickingSelectionTests`: topmost tag/hit under 10^5 nodes; hidden/inactive not pickable; picking in 2D
  fallback; selection sync both ways tree/editor/inspector/navigation; no project mutation; plus named cases
  `PicksPairTagShowsInspectorAndNavigatesToParameterizationRowOrCentreSite`,
  `PicksChiralPartnerMarkerResolvesPartnerGeometryAndSharedEnergyRow`,
  `PicksOccupancyTagShowsCellLinearPositionAndNavigatesToSiteEditor`,
  `PicksDopingMarkerTagShowsDopingIdentityAndNavigatesToDopingEditorOrStaleNotice`, and
  `PicksSpecificSupercellAtomCopyIncludesCellLinearIndexAndSelectionStaleness` (each asserts inspector content,
  exact `SceneLocation`/tag identity, stale/deleted-tag drop with notice, and full-viewer navigation target).
- `ViewerHostPresentationTests` (headless host + fake backend): `HostPresentsLatestFrameThroughWriteableBitmapAndDropsStale`,
  `ResizeAndHiddenStateDropPendingFramesAndReleaseLease`, and
  `DisposedInstanceIgnoresLateFrameCallbacksAndDisposesLeaseSafely`.
- `ViewerCameraTests` (perspective/orthographic matrices, orbit/pan/zoom/frame/reset, placeholder default camera
  auto-frame, persistence per project, read-only no write, undo/redo preserves view settings).
- `ViewerInteractionContractTests`: `ReduceMotionDisablesCameraAnimation`,
  `TouchGestureMappingOrbitsPansZoomsWithoutSelection`, `WheelOverViewportZoomDoesNotScrollEditorCard`, and
  `PresetApplyAndResetDoNotMutateProjectStyles`.
- `ViewerStyleSettingsTests` (opacity/roughness round-trip, unknown keys preserved, reset per object/all,
  validation `PROJ021`, app-local `viewer` settings reader/writer/presets/quality).
- `ViewerDocumentAndAccessibilityTests` (`model.viewer` document/tab reuse, explorer node, `model.open.viewer`,
  "Show in 3D" navigation, inspector content, accessible names/roles/focus order, keyboard camera/selection,
  textual summary/high-contrast/no-color-only, embedded one-tab-stop).
- `ViewerShortcutConflictTests`: `ViewerFocusKeepsShellCtrlRReloadF5BuildF1ShortcutsAltLeftRightNavigateCtrlTabSwitchAndCtrlWClose`
  (headless shell window + focused viewer: shell/menu gestures keep their behavior; viewer plain keys only work
  when viewer focused).
- `ViewerFallbackExportTests` (unavailable renderer banner + diagnostics action, software 2D mode, context loss
  -> fallback, PNG viewport/up-to-4K/transparent/determinism, scene-summary JSON determinism, no trajectory/video
  commands, plus `ExportWithLabelsGuidesSelectionContainsDeterministicOverlayAndSceneSummaryState` enabling
  labels/indices/axes/view-cube/scale-bar/selection/legend and asserting the composed capture changes at expected
  overlay content and the summary records the enabled states).
- `ViewerPerformanceTests` (instanced node/draw-call counts, geometry cache reuse/category invalidation, LOD
  selection, deterministic GPU-memory estimator under 500 MB full/48 MB preview, BVH candidate bound, headless
  multi-instance batches; no wall-clock assertion in PR-fast).
- `ViewerMultiInstanceTests` (independent instance camera/scene/selection/style; two+ concurrent hosts in one
  window and across tabs; hidden/lazy host no GPU render surface until visible; dispose one leaves others alive;
  per-window Vulkan device-pool lease/cap/scheduler suspends/releases; shared immutable scene cache/device cannot
  leak mutable state).
- `ViewerSceneConcurrencyTests`: `NewerSceneRequestWinsRaceAndStaleResultDiscarded`,
  `DisposedInstanceDropsInFlightSceneBuild`, `CancelledBuildReturnsNoSceneAndDoesNotThrow`, and
  `SimultaneousBuildsShareImmutableCacheWithoutCrossTalk` (deterministic gates/TaskCompletionSource, no sleeps;
  covers race/newer request/disposal/cancellation/shared caches).
- `EmbeddedPreviewReplacementTests` (Sites/KMC/Cluster/Stable/Unstable/Doping each render one embedded `ViewerControl`
  fed by its typed `ViewerSceneSource` and no old control/view-model type; supplied inputs/selection/row sync/hover/
  read-only; Doping preview occupancy matches shared preview generator; renderer-unavailable fallback keeps
  numeric/tabular/help text; old controls and `ProjectionPoints`/2D geometry tests removed). Named Sites case
  `NewlyAddedCandidateSiteAndCandidateStabilityEditStyleTagHoverAndLocalSelection` uses candidate
  `StructureSceneSource`/`StructureSceneSite`: a newly added candidate site renders with candidate id/name/stable
  style, and a candidate stability edit changes sphere styling/translucency/tag/hover immediately; local click
  selects the candidate row and candidate-only tags do not navigate to a committed editor before Apply.
- `ViewerScreenshotTests` (headless software baselines for full viewer light/dark/high-contrast/narrow and embedded
  previews; regenerate affected editor baselines; hardware GPU PNGs are deferred platform evidence, not checked-in
  CI baselines and not claimed verified on CI).
- Guard-removal evidence: each new guard test is paired with a planted failure where practical: unavailable
  backend must select fallback (fails if selector ignores status); unknown style key must survive (fails if
  converter drops additional properties); undo must preserve view settings (fails if undo restores old
  `ViewSettings`); multi-instance isolation fails if state is static/shared; read-only view-settings test fails if
  the writer ignores coordinator; selection sync fails if adapter is not wired; preview replacement fails if old
  control remains. These are recorded as test names/assertions in the implementation evidence, not separate code.

Focused commands during iteration:

```sh
dotnet test src/dotnet/Mocassin.Rendering.Tests/Mocassin.Rendering.Tests.csproj -c Release --filter "FullyQualifiedName~CameraTests"
dotnet test src/dotnet/Mocassin.Rendering.Tests/Mocassin.Rendering.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerOverlayModelTests"
dotnet test src/dotnet/Mocassin.Rendering.Tests/Mocassin.Rendering.Tests.csproj -c Release --filter "FullyQualifiedName~RenderBackendFrameContractTests"
dotnet test src/dotnet/Mocassin.Rendering.Tests/Mocassin.Rendering.Tests.csproj -c Release --filter "FullyQualifiedName~RenderWindowSessionTests"
dotnet test src/dotnet/Mocassin.Rendering.Tests/Mocassin.Rendering.Tests.csproj -c Release --filter "FullyQualifiedName~RenderBackendPolicyTests"
dotnet test src/dotnet/Mocassin.Rendering.Tests/Mocassin.Rendering.Tests.csproj -c Release --filter "FullyQualifiedName~ShaderResourceTests"
dotnet test src/dotnet/Mocassin.Rendering.Tests/Mocassin.Rendering.Tests.csproj -c Release --filter "FullyQualifiedName~VulkanBackendTests"
dotnet test src/dotnet/Mocassin.Core.Tests/Mocassin.Core.Tests.csproj -c Release --filter "FullyQualifiedName~ProjectFormatTests"
dotnet test src/dotnet/Mocassin.Symmetry.Tests/Mocassin.Symmetry.Tests.csproj -c Release --filter "FullyQualifiedName~EnergyPreviewTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerModelServiceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~Viewer"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~EmbeddedPreviewReplacementTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerSceneConcurrencyTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerShortcutConflictTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerPickingSelectionTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerHostPresentationTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerScreenshotTests"
./tools/check-api-compat.sh
./tools/verify.sh docs --require
```

`./tools/verify.sh all --require` runs once only at the final freeze after merging current `main`, not during
design or red/green iteration. Linux/headless deterministic software evidence and proxy benchmarks run in the
normal suites; Windows/macOS/hardware performance and real GPU/context validation are deferred/unverified per the
durable runbook in `platform-checklist.md`/ADR 0023 (§1.4). `platform-ci` remains the existing headless manual
dispatch: this change declares `platform-ci` and records `platform-ci:ubuntu -> pass` only if the Linux
lavapipe/Vulkan manual dispatch is run (§1.4); otherwise it is not declared and lavapipe is recorded unavailable.
`./tools/check-api-compat.sh` is run after the baseline refresh and before the final freeze (it is a separate CI
job, not part of `verify.sh all`).

### 8.2 API baselines and dependency evidence

`Mocassin.Rendering` is in `tools/api-projects.txt`; adding public types updates
`PublicAPI.Unshipped.txt` and `tests/contracts/api-baseline/net11.0/Mocassin.Rendering.dll`. The other
ApiCompat-checked projects receiving additive public surface each update their own `PublicAPI.Unshipped.txt`:
`Mocassin.Core` (`ObjectStyle` optional `Opacity`/`Roughness` init properties, `ProjectEditor` view-settings
methods, `ProjectDocument.ApplyViewSettings`/undo-preservation behavior and coordinator app-side additions),
`Mocassin.Symmetry` (`EnergyNeighbourPoint.Cartesian`/`Offset` init properties), and `Mocassin.Packages`
(`ViewerModelService`, request/result/snapshot DTOs and occupancy request variants). `Mocassin.App.ViewModels`
and `Mocassin.App.Views` keep their shipped public API surface unchanged (new types remain internal with the
existing `InternalsVisibleTo` pattern; `IStorageService`/`IViewerFrameCapture` are internal), so their baselines
remain compatible; any unexpected public addition must be added to their `PublicAPI.Unshipped.txt` and reviewed.
After all public additions settle, run `./tools/update-api-baseline.sh` once, review the generated diff, run
`./tools/check-api-compat.sh`, and include it in focused/final verification. Existing shipped APIs remain
compatible; no breaking public change is made. The only package manifest change is adding the already pinned
`Silk.NET.Vulkan` 2.23.0 `PackageReference`/`PackageVersion` to `Mocassin.Rendering` (MIT; removing the unused
`Silk.NET.OpenGL` central pin; no Vulkan SDK/runtime redistribution); the dependency audit and licence checker run
at the final gate. No OpenGL, Veldrid, Metal, System.Drawing, or SkiaSharp production package is added.

### 8.3 Deferred hardware validation and durable runbook

The durable hardware measurement runbook/evidence schema (§1.4) lives in
`dev/docs/development/platform-checklist.md` and ADR 0023; it defines `evidence.json` and PNG fields for a later
hardware run: OS/GPU/driver/Vulkan loader-device, single full-viewer FPS/p95, multi-instance
FPS/device/memory/hide-show/dispose cycle results, pick p95, 4K/transparent PNG readback, resize/DPI snapshots,
and device-loss/fallback transitions. The
change records deterministic Linux/headless software evidence and proxy benchmarks against that schema; any
throwaway harness under `.tmp/prototypes/viewer-spike/` is deleted or parked on a throwaway branch with its
disposition recorded per `prototypes.md` and never merged. Windows/macOS and real GPU/context/performance
validation are recorded as **deferred/unverified** until such a hardware run exists. No change doc or test may
claim verified hardware FPS or platform behavior from CI; a future hardware run is recorded as platform evidence
when it happens.

### 8.4 Normative and published documentation updates

**Documentation/commit rule (resolved).** Each implementation slice commits the normative/specification/ADR/API
documentation it directly changes together with that slice's code and tests (for example: view-settings schema
docs with slice 3, `Mocassin.Rendering` API/architecture docs with slice 4/7, `Packages`/Symmetry API docs with
their slices, editor-spec preview replacements with slice 8). The final slice 9 then updates only cross-cutting
status and user-facing pages that depend on the completed feature set (`AGENTS.md`, `README.md`,
`dev/docs/specifications/README.md`, the new user guide, ADR index/status) and runs the final docs/API checks.
All of this remains inside the same non-docs-only change and completion review; it is not split into a docs-only
change, so the always-code rule and review scope are satisfied.

Always-code/normative pages updated in the change:

- `dev/docs/specifications/spec-27-3d-viewer-and-visualization.md`: resolve the native Vulkan Windows/Linux +
  software 2D fallback + deferred Metal/OpenGL-removed backend policy, Linux/headless and lavapipe-conditional
  verification, deferred/unverified hardware validation, reusable/multi-instance embedding, preview replacement,
  explicit deferred result-lattice/3D-effect scope, and acceptance/test evidence.
- `dev/docs/specifications/data-contracts.md`: `viewSettings` style `opacity`/`roughness` optional fields,
  background forms/render-box fractional semantics, camera placeholder auto-frame note; no schemaVersion bump.
- `dev/docs/specifications/spec-23a-workspace-and-project-lifecycle.md`: `mocassin.settings` additive `viewer`
  block (if placed there; §6.1) and document/viewer node conventions where referenced.
- `dev/docs/specifications/spec-24a-...`, `spec-24b-...`, `spec-25-...`: replace 2D preview descriptions with
  embedded viewer references and "Show in 3D" links; keep authoritative tables/help text.
- `dev/docs/specifications/architecture.md`, `dev/docs/specifications/quality-strategy.md`,
  `dev/docs/specifications/parity-matrix.md`, `dev/docs/specifications/open-decisions.md`,
  `dev/docs/development/{ui-architecture,ui-interaction-contract,ui-visual-contract,platform-checklist,design-decisions,code-structure}.md`
  as applicable (layering/backends, viewer document/embedding/layout/accessibility, durable deferred hardware
  measurement runbook in platform-checklist, view settings, viewer tests).
- `dev/docs/adr/0023-viewer-embedding-and-render-backend.md` (new) records the reusable embedded viewer,
  multi-instance/device-pool/budget policy, native Vulkan Windows/Linux backend and software 2D fallback, the
  OpenGL-free decision, owner's non-blocking measurement decision, deferred hardware validation, and the deferred
  Metal plan/trigger criteria. ADR 0023 explicitly **supersedes** ADR 0006's OpenGL-first backend/prototype-gate/
  Metal-fallback decision (only the superseded parts), and only ADR 0006's `Status`/`Superseded by` metadata is
  updated to `Superseded by 0023`; the decision text of ADR 0006 is never edited in place. Add ADR 0023 to
  `dev/docs/adr/README.md`.
- Cross-cutting status pages updated in slice 9: `AGENTS.md` (current-state paragraph removes “3D viewer not
  implemented”), `README.md` (status/roadmap reflects the implemented Vulkan/software-fallback viewer and deferred
  Metal/hardware validation), and `dev/docs/specifications/README.md` (implementation boundary and status).
- Published docs: new `docs/user-guide/viewer.md` and links from `docs/user-guide/index.md`; updates to
  `docs/user-guide/settings.md`, `structure.md`, `energy.md`, `lattice.md`, `transition-kmc.md`,
  `docs/reference/project-format.md`, `docs/reference/file-layout.md`, `docs/getting-started/installation.md`,
  and `docs/troubleshooting/errors.md` if fallback diagnostics/help text are documented; state the macOS
  software-mode status and deferred hardware validation truthfully. Docs links are checked by
  `./tools/verify.sh docs --require`.

## 9. Non-goals, risks, decisions, and resolved questions (no open questions)

### 9.1 Key decisions

1. One `Mocassin.Rendering` core contract library (model- and Avalonia-free) with a native Vulkan backend for
   Windows/Linux, a first-class software 2D projection backend as fallback everywhere, and a backend-neutral host
   in Views; **no OpenGL backend**. A future Metal backend is prepared for behind the same seams but deferred.
2. Reusable `ViewerInstanceViewModel`/`ViewerControl` with independent state and lifecycle; full viewer is a
   project-scoped document (`model.viewer`), embedded previews are direct controls in existing editor detail
   cards/panels; no process-global viewer singleton; Vulkan device sharing is per-window via a leased
   `VulkanDevicePool` with per-instance resources.
3. Replacing all four current 2D controls outright, adding a Doping preview embed, and deferring job-template/
   simulation 3D previews; shared software 2D backend, not old controls, is the fallback. The owner confirmed this
   scope.
4. Scene builders are pure, off-thread, deterministic, and use Symmetry previews plus an additive Packages
   read-only snapshot; result-lattice loading is the explicit spec-20/28 boundary.
5. **Owner decision (backend/verification):** implement native Vulkan for Windows/Linux and software 2D fallback
   everywhere; macOS uses software fallback now with a normal status/help text; no OpenGL; no Metal package/host/
   interop now. Linux/headless deterministic evidence is sufficient now and Vulkan/viewer/preview commits are not
   blocked on manual hardware; keep the durable runbook in `platform-checklist.md`/ADR 0023; hardware validation
   (30 FPS, < 50 ms, < 500 MB, real Vulkan device/loader/device-loss/resize/DPI behavior, multi-instance) is
   deferred/unverified and never claimed from CI. `platform-ci` remains headless-only; Linux lavapipe/software-
   Vulkan offscreen tests run conditionally via the existing manual dispatch, and `platform-ci:ubuntu -> pass` is
   declared/recorded only if that dispatch is run (otherwise `platform-ci` is not declared and lavapipe is recorded
   unavailable); Windows/macOS platform test steps add `Mocassin.Rendering.Tests` (macOS software-fallback only),
   with Windows/macOS real hardware verification an owner/platform step if needed to call Vulkan "verified". The
   later Metal slice starts only after owner accepts Vulkan Windows/Linux verification (or explicitly waives a
   hardware run after build/SPIR-V/lavapipe evidence).
6. View settings persist camera/styles in project `viewSettings` through a dedicated non-undo coordinator path
   that preserves view state across model undo/redo, marks dirty, never changes the model hash, and is disabled
   read-only. App-local global viewer preferences live in `mocassin.settings`'s additive `viewer` block. The owner
   accepted these semantics.
7. **Owner-approved dependency/API decision:** proceed with the new `Silk.NET.Vulkan` 2.23.0 package
   (`PackageVersion` + `Mocassin.Rendering` reference; MIT; dependency/licence audit required; remove unused
   `Silk.NET.OpenGL` central pin; no Vulkan SDK/runtime redistribution), the public `ViewerModelService` surface,
   and the additive `EnergyNeighbourPoint.Cartesian`/`Offset` properties, subject to design review; PNG encoding
   uses BCL; no other new external package.

### 9.2 Risks and owners

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Vulkan loader/device/feature/offscreen integration instability | Builder | Isolated `IRenderBackend`/factory/probe, documented fallback to software 2D with reason, one device-loss retry, lifecycle/policy tests; hardware behavior deferred/unverified |
| No hardware GPU in CI; Vulkan/Windows/Linux performance unverified | Builder / owner | Deterministic software/CPU tests always; SPIR-V structural validation; conditional Linux lavapipe offscreen tests via existing dispatch; durable runbook in platform-checklist/ADR 0023; owner/platform hardware run recorded before calling Vulkan verified; no CI hardware claims |
| Metal/macOS support deferred; macOS GPU unverified | Owner / builder | macOS uses documented software 2D fallback with normal status/help text, no error banner; backend-neutral seams prepare future Metal; Metal slice only after Vulkan verification trigger and any future failure stops/returns to owner; no macOS GPU claim |
| Multiple embedded Vulkan instances/device memory pressure | Builder | Per-window leased `VulkanDevicePool` sharing one device/queue, per-instance resources/budgets, per-window scheduler cap, lazy lease/hidden release, headless/lavapipe tests; hardware memory measurements deferred |
| Shortcut/focus conflicts with shell/editors | Builder | Document-scoped plain-key handling, shell gestures preserved, `ViewerShortcutConflictTests` headless focus/key tests; interaction contract updated |
| Picking/performance on 10⁵ nodes | Builder | Instanced batches, BVH pick index, LOD/culling/cache, deterministic proxy tests; hardware p95 measurement deferred |
| View-settings schema/undo/read-only regressions | Builder | Additive optional fields + manifest/schema/docs; unknown-key tests; undo-preservation/read-only/coordinator tests |
| Accessibility regressions from replacing non-focusable previews | Builder | One focus stop per preview with names/help/text summaries; numeric tables retained; high-contrast/no-color-only/theme tests |
| Visual baseline churn | Builder | Regenerate affected baselines with software backend; review each; hardware GPU PNGs are deferred evidence only |
| Scope creep into more embedded surfaces or early Metal/swapchain work | Lead / owner | Explicit owner-confirmed replacement list in §7.2; defer job-template/simulation 3D previews, native swapchain, and Metal slice per ADR 0023 |

### 9.3 Resolved owner decisions (no open questions)

All design questions raised for this change are resolved by the owner decisions recorded in §1.4, §7.2, §8.3,
§8.4, and §9.1; no open questions remain:

1. **Backend/platform decision:** native Vulkan for Windows/Linux; software 2D projection fallback everywhere;
   no OpenGL backend; macOS software fallback with normal mode/help text now; no Metal package/interop/host code
   now; Metal deferred behind backend-neutral seams.
2. **Prototype/verification:** Linux/headless deterministic tests/SPIR-V/conditional lavapipe offscreen tests are
   sufficient now; Vulkan host/viewer and preview commits are not blocked on Windows/macOS hardware. Hardware
   validation is deferred/unverified; `platform-ci` remains headless-only, declared with
   `platform-ci:ubuntu -> pass` only if the manual Linux lavapipe/Vulkan dispatch is run (with `Mocassin.Rendering.Tests`
   added to the existing Windows/macOS platform test steps); the Vulkan-verified trigger for the later Metal slice
   requires owner acceptance of recorded Windows/Linux evidence (or explicit waiver of a hardware run after
   build/SPIR-V/lavapipe evidence), with a clear owner/platform hardware step if needed.
3. **Preview replacement scope:** confirmed — delete all four old 2D controls outright, replace with embedded
   reusable viewer instances, add the Doping preview embed, defer job-template/simulation geometric previews,
   embedded clicks sync local rows only while full-viewer clicks navigate to the editor, and keep numeric/tabular/
   help-text authoritative with software 2D fallback.
4. **Dependency/API sign-off:** approved to proceed, subject to design review, with `Silk.NET.Vulkan` 2.23.0
   (and removal of the unused `Silk.NET.OpenGL` central pin), public `ViewerModelService`, and additive
   `EnergyNeighbourPoint.Cartesian`/`Offset` properties; no other new package.
5. **View-settings write semantics:** confirmed and owner-accepted — sole viewer project write, non-undo, marks
   dirty, preserved across model undo/redo, session-local in read-only sessions.
