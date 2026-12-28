# Design 27 — 3D Viewer and Visualization

- **Change:** `change/27-3d-viewer`
- **Base:** `main` at `daae21ca8c458d3183adb3f0b927b57274d6af1f`
- **Specification:** [spec 27](../specifications/spec-27-3d-viewer-and-visualization.md)
- **Extras:** `design-review` (owner's standing choice)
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
- The OpenGL host (`AvaloniaRenderHost`/`OpenGlControlBase` + `Silk.NET.OpenGL`) in `Mocassin.App.Views` behind
  the `Mocassin.Rendering` contract.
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
- A Metal/Veldrid backend is not pre-approved or added now. If later macOS hardware evidence fails or remains
  unverifiable, the builder stops and returns to the owner, who decides whether to approve a Metal/Veldrid
  dependency/ADR or accept a recorded limitation (see §1.4 and §9.3).
- Adding 3D previews to job-template expansion or simulation detail/config cards; those previews remain
  table/text-only in this change. The selected job lattice is viewable in the full viewer occupancy selector and
  in the Doping preview. Re-evaluate after embedded previews ship.

### 1.3 Ordered commits/slices

The branch keeps the design note as the first commit, then implements in vertically testable commits:

1. **Design freeze** — `dev/docs/design/27-3d-viewer.md` only (this commit).
2. **Measurement harness/runbook and Linux/headless deterministic evidence** — keep the throwaway prototype/
   measurement harness under `.tmp/prototypes/viewer-spike/` or a parked throwaway branch with its one-command
   runbook, and record deterministic Linux/headless software evidence and proxy/benchmark results in ADR 0023/
   merge evidence. This is a measurement deliverable, not a blocking gate: GPU host/viewer and preview-replacement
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
7. **Views host and full viewer** — `AvaloniaRenderHost`, OpenGL surface with Silk.NET adapter, software fallback
   surface, input controller, overlays/legend/fallback banner/diagnostics report, `ViewerControl` and
   `ViewerDocumentView`, export commands, accessibility; headless software baselines. Not gated on manual
   Windows/macOS hardware evidence.
8. **Embedded preview replacement** — reuse `ViewerControl`/`ViewerInstanceViewModel` in Sites, KMC transition,
   cluster, stable/unstable energy, and Doping preview; delete the four old 2D controls and update their tests,
   baselines, and editor specs; add multi-instance lifetime/independence/isolation/performance tests. Not gated on
   manual Windows/macOS hardware evidence.
9. **Documentation and final sync** — update the normative pages, published docs, ADR 0023/0006 metadata, deferred
   hardware-validation record; merge current `main`, run `./tools/verify.sh all --require` once, freeze.

### 1.4 Prototype/measurement strategy and platform validation (owner decision on spec §9 / ADR 0006)

**Owner decision (recorded).** Linux/headless deterministic evidence is sufficient for now. The GPU host/viewer
and preview-replacement commits are **not blocked** on Windows/macOS real-hardware prototype evidence. Implement
the full viewer and preview replacements under deterministic headless/software tests and benchmarks. Record
Windows/macOS/hardware performance validation (30 FPS, < 50 ms picking, < 500 MB GPU, real GPU/context/resize/DPI
behavior, and multi-instance GPU behavior) as **deferred/unverified for release/prototype**; no docs or tests may
claim verified hardware FPS or platform behavior on CI. Keep the measurement harness/runbook and the shared
software 2D fallback. `platform-ci` remains headless-only and is not a hardware validation substitute.

**Measurement harness/runbook (non-blocking deliverable).** A throwaway harness under
`.tmp/prototypes/viewer-spike/` (or a parked throwaway branch, not merged) exposes one command and writes an
evidence JSON plus PNGs for later hardware runs. It is retained as the runbook for the deferred validation and is
not a gate on implementation commits. The runbook defines what a later hardware run must record:

- **OS/driver matrix:** Windows 10/11, Ubuntu Linux (X11; Wayland if available), and macOS (Apple Silicon
  preferred; Intel if available). Record OS/build, CPU, GPU/adapter/renderer string, driver/OpenGL version,
  Avalonia/Silk versions, and pass/fail. Ubuntu/headless CI runs deterministic CPU/software tests only; a Mesa
  llvmpipe smoke, when available, validates plumbing/lifecycle (context creation, resize, FBO readback) with no
  FPS claim.
- **Single full viewer:** 10⁵ instanced spheres at 1280 × 800, 120 measured frames after warm-up; average FPS and
  p95 frame time; target ≥ 30 FPS on the reference integrated GPU; adaptive quality degradation keeps the UI
  responsive when the target is missed.
- **Picking:** CPU ray pick against the 10⁵-node scene; p95 < 50 ms over repeated picks.
- **Export/resize/DPI:** FBO screenshot readback at viewport and 4K, opaque and transparent; PNG write; resize and
  DPI changes at 100 %, 150 %, 200 % without stale projection or clipped input; context hide/show and disposal.
- **Multiple embedded instances:** one full viewer plus two embedded preview hosts (300 × 300, ≤ 2,000 atoms each)
  visible simultaneously at ≥ 30 FPS full-viewer target; a synthetic 4-embedded-host window (300 × 300 each)
  recording context creation/disposal, frame times, and memory; repeated hide/show and 20 open/close cycles with
  no unbounded GPU object/context growth; total preview GPU memory within the preview budget (§6.1); context
  loss/fallback transition.
- **Deferred validation record:** hardware results are later recorded as platform evidence (OS, GPU, driver,
  measurements, PNG SHA-256) in the platform checklist/ADR 0023 and merge/evidence notes. Until such a run is
  recorded, those hardware results stay explicitly unverified; CI passes only prove deterministic software/
  headless behavior and proxy budgets.

**macOS decision rule (not pre-approved).** If a later prototype/macOS hardware run fails or remains unverifiable,
the builder stops and returns to the owner with the evidence. The owner then decides whether to approve a
Metal/Veldrid backend behind the unchanged `IRenderBackend` scene contract (new dependency review and ADR) or
accept a recorded limitation. Metal/Veldrid and fallback-only macOS are **not** pre-approved; no macOS GPU support
is claimed without evidence. The same stop-and-ask rule applies to a Windows/Linux hardware failure.

**Implementation progression.** After design review, all slices (commits 3–9, including the OpenGL host/backend,
full viewer, and embedded preview replacement) proceed under deterministic headless/software tests and
benchmarks; no manual hardware gate is required now. The scene/camera/picking/UI layers remain independent of the
backend adapter so a later macOS decision changes only the adapter if needed.

**`platform-ci`.** The existing `platform-ci` manual dispatch runs the headless Windows/macOS test suites; it
cannot create an interactive GPU context or measure hardware FPS. It remains headless-only, is not required by
this design, and may be declared only if the owner separately requests that headless platform suite; it is never
a substitute for hardware validation.

## 2. Renderer contract and layering

### 2.1 Project/assembly placement

`Mocassin.Rendering` has **no dependency on `Core`, `Symmetry`, `Compilation`, `Packages`, `Avalonia`, or any
UI type**. It consumes render primitives only. It references only the BCL plus the already pinned
`Silk.NET.OpenGL` 2.23.0 package (the pinned license is MIT; no new version is introduced). The Avalonia host
lives in `Mocassin.App.Views` and adapts `Avalonia.OpenGL.GlInterface.GetProcAddress` to the Rendering GL proc
seam; it does not put Avalonia into the renderer contract library.

Two direct project edges are added and documented in `architecture.md`:

- `Mocassin.App.ViewModels -> Mocassin.Rendering` (scene builders and viewer state use Rendering types; Rendering
  remains model-free and Avalonia-free).
- `Mocassin.App.Views -> Mocassin.Rendering` (the render host, views, and software bitmap display). `Mocassin.App`
  continues to reference `Mocassin.Rendering` as the composition root; `Mocassin.App.ViewModels -> Packages`
  already exists and remains the only route to scientific APIs.

An architecture test enforces that `Mocassin.Rendering` references no project except itself, no Avalonia package,
and no Core/Packages/Symmetry token; a positive-control test seeds a violation.

### 2.2 Exact public contracts (`Mocassin.Rendering`)

All public types are XML-documented and listed in `PublicAPI.Unshipped.txt`; the ApiCompat baseline is refreshed
once in commit 4. Coordinates are right-handed; `System.Numerics` `float` vectors/matrices are the render math
(conversion from Core `double` geometry happens in the scene builder; tests use tolerances).

```csharp
namespace Mocassin.Rendering;

public interface IRenderBackend : IDisposable
{
    RenderBackendCapabilities Capabilities { get; }
    RenderBackendStatus Status { get; }
    void Initialize(RenderSurface surface);
    void Resize(RenderSurface surface);
    void Render(Scene scene, Camera camera, RenderFrameOptions options);
    RenderStatistics Statistics { get; }
    Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default);
    event EventHandler<RenderBackendLostEventArgs>? ContextLost;
}

public interface IRenderBackendFactory
{
    string Name { get; }
    bool IsAvailable { get; }                 // probe only; no window/GL context creation requirement for IsAvailable
    IRenderBackend Create();                  // Initialize is still explicit; failures surface as status/exception
}

public interface IGlProcAddressSource
{
    nint GetProcAddress(string name);
}

public sealed record RenderSurface(int PixelWidth, int PixelHeight, double DpiScale);
public sealed record RenderFrameOptions(bool IsInteractive, bool ClearBackground, RenderColor? Background, int MsaaSampleCount);
public sealed record RenderBackendCapabilities(
    string ApiName, string Renderer, string Vendor, string Version, int MaxTextureSize,
    int MaxInstancesPerBatch, bool SupportsFramebufferReadback, bool SupportsInstancing);
public enum RenderBackendStatus { Uninitialized, Ready, Lost, Failed }
public sealed record RenderBackendLostEventArgs(string Reason, Exception? Exception);
public sealed record RenderStatistics(int DrawCalls, int InstancesDrawn, int NodesCulled, long UploadedBytes, double LastFrameMilliseconds);
public sealed record RenderCaptureRequest(int PixelWidth, int PixelHeight, bool TransparentBackground, RenderColor? Background);
public sealed record RenderFrameImage(int Width, int Height, int Stride, RenderPixelFormat Format,
    ImmutableArray<byte> Pixels);             // BGRA, top-left origin, premultiplied alpha; validates dimensions/stride
public enum RenderPixelFormat { Bgra8888Premultiplied }
public sealed record RenderColor(byte R, byte G, byte B, byte A = 255);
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

public sealed record InstanceTransform(
    Vector3 Translation, Quaternion Rotation, Vector3 Scale, RenderColor? Color = null, SceneTag? Tag = null);
public sealed record InstanceBuffer(MeshKey MeshKey, ImmutableArray<InstanceTransform> Instances, bool IsStatic = true);
public sealed record SceneTag(string Domain, Guid ObjectId, string? Detail = null);

public sealed class SceneNode
{
    public required string NodeId { get; init; }
    public SceneNodeKind Kind { get; init; }
    public Transform Transform { get; init; } = Transform.Identity;
    public required Material Material { get; init; }
    public required Mesh Mesh { get; init; }
    public object? Tag { get; init; }                       // a SceneTag for model objects; null only for guides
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
public sealed record PickResult(object? Tag, string NodeId, Vector3 WorldPoint, float Distance, int InstanceIndex, SceneNodeKind Kind);
```

`ViewerStyleOverrides` maps category/object tags to per-instance style (visible, color, material, quality, scale,
wireframe, opacity, roughness) without mutating the base scene; unknown/unmatched ids are ignored. The software
2D backend (`Software2DRenderBackend`) implements `IRenderBackend` with no GPU and no Avalonia dependency:
orthographic projection (perspective optionally projected for previews), depth-sorted flat primitives, labels
rendered as simple blocks/glyphs by the Views overlay, CPU picking still uses `Picker`, and `CaptureAsync`
produces deterministic BGRA frames for export and headless baselines. `PngFrameWriter` encodes `RenderFrameImage`
using BCL `ZLibStream` and a minimal PNG chunk/CRC writer (no `System.Drawing`/SkiaSharp package dependency).

### 2.3 Host integration, lifecycle, context, threading, disposal

- `AvaloniaRenderHost` (`Mocassin.App.Views/Viewer`) is a `UserControl`/`Decorator` that switches between an
  `AvaloniaOpenGlSurface : OpenGlControlBase` and a software surface displaying a `WriteableBitmap` rendered by
  `Software2DRenderBackend`. It owns the chosen `IRenderBackend` for exactly one viewer instance.
- `AvaloniaRenderHost` creates the GL surface lazily only when the host is attached to a visual tree, effectively
  visible, and has nonzero pixel bounds; it observes bounds/`RenderScaling` changes and calls
  `IRenderBackend.Resize` once with the new pixel size/DPI. Hidden/offscreen instances retain their lightweight
  CPU state (scene/camera/selection) and show no GL surface; showing them creates/recreates the backend and
  uploads resources. Disposing the view model/document detaches the surface and disposes the backend on the
  render context thread during `OnOpenGlDeinit`/detach.
- `OpenGlRenderBackend` uses `IGlProcAddressSource` from `Avalonia.OpenGL.GlInterface.GetProcAddress` via
  `GlInterface` and Silk.NET.OpenGL bindings; it renders inside `OnOpenGlRender(gl, framebuffer)` only. No GL call
  occurs outside init/deinit/render callbacks. All backend entry points are UI/render-thread confined; scene
  building happens off-thread and is handed over as immutable `Scene`/`BuildResult`. `OnOpenGlInit` wraps failures
  into `RenderBackendStatus.Failed` + `ContextLost`; `OnOpenGlLost` raises `ContextLost`. The host retries once on
  context loss; on a second failure or initialization failure it selects `Software2DRenderBackend` and reports
  `RenderMode=Software2D` + fallback reason to the view model. Render callbacks never throw outward; errors log to
  the Application console and trigger fallback.
- Native/resource safety: GL objects are owned per backend/context and released in reverse creation order on
  deinit/context loss/dispose; no sharing of GL contexts across instances; no static/global mutable render state;
  Silk.NET calls are managed wrappers (no custom `unsafe` blocks; any required pointer call is isolated in one
  reviewed adapter with a test). Disposal is idempotent and safe after a failed init.
- **Multiple instances:** every full viewer or embedded preview owns its own `ViewerInstanceViewModel`,
  `AvaloniaRenderHost`, and backend. There is no process-global viewer singleton and no shared mutable GL
  context. Immutable CPU mesh geometry may be shared by a bounded immutable `MeshLibrary`/scene cache. Per-window
  visible-host admission is enforced by a `ViewerWindowScheduler` owned by the `TopLevel`/host visual root (not a
  process-global singleton): at most four visible GPU hosts per window (one full + up to three previews, or four
  previews), with the least-recently-active hidden/background host suspended to software 2D or released first.
  Each embedded host has a 48 MB GPU budget and the full viewer has the 500 MB budget (§6.4); exceeding a budget
  degrades LOD/quality then falls back. Hidden tabs/details release GPU resources immediately; their CPU state
  survives only while the view model lives. This is validated now by headless host-lifetime/multi-instance tests;
  hardware multi-instance context/memory measurements are part of the deferred measurement runbook (§1.4).

## 3. Scene content and symmetry/parameterization integration

### 3.1 Snapshot service and pure builders

`Mocassin.Packages/Visualization/ViewerModelService` (public, read-only, no file I/O, no format change) compiles
the model-only project snapshot with the same `ModelCompiler`/`ProjectValidation`/`ParameterizationService.Apply`
path used by previews, and returns a public `ViewerModelSnapshot`:

- `ModelHash` (`ProjectHasher.Compute` inside Packages so ViewModels never hash), `ModelSignature`, model
  diagnostics/warnings; optional selected parameterization template id/applied signature.
- compiled particle table projection (`ViewerParticle`: index, particle id, name, symbol, charge, vacancy),
  compiled position/site projection needed for energy and occupancy lookups (P index, site id, site index,
  Cartesian/fractional position, stability, allowed particles).
- applied energy snapshot: dense pair values keyed by `EnergyId`, group values keyed by `ClusterEnergyId`, site
  energy values keyed by position+compiled particle, decoded group occupations/canonical energy slots, pair
  geometry descriptors (`GeometryId`, `EnergyId`, site ids/P indices/distance/chirality), and cluster descriptors
  (`ClusterEnergyId`, cluster id, center site/P, site P indices, geometry encodings). Template mismatch/stale
  signature returns no energy values plus diagnostics and marks the overlay unavailable (never silently uses stale
  values).
- optional `ViewerLatticeSnapshot`: `SizeA/B/C`, `PositionCount`, row-major particle indices, `Default` for the
  default building block or `JobLattice(jobTemplateId, collectionIndex, configIndex, jobIndex)` generated by
  `JobTemplateExpander.Expand` + `SupercellGenerator.Generate` (the real first job seed for the selected config);
  failure returns diagnostics and falls back to the default occupancy with a visible warning.
- result-lattice loading is deliberately absent; see §1.2.

`Mocassin.App.ViewModels/Viewer/ViewerSceneService`/`ViewerSceneBuilder` are pure (no Avalonia/Views/I/O):
`ViewerSceneRequest` (immutable `Project` snapshot or candidate project, `ViewerSceneMode`
`Full/EmbeddedPreview`, category flags, selected object ref, overlay/template selection, occupancy selection,
transition path mode, render box, style overrides, compact-specific focus) plus the snapshot/preview services
produce a `SceneBuildResult` (`Scene`, `ViewerSceneSummaryData`, `EnergyLegend?`, warnings/diagnostics). All
builders are deterministic (canonical order by id/P/shell index) and thread-safe. They call Symmetry preview
services (`IStructurePreviewService`, `ITransitionPreviewService`, `IEnergyPreviewService`,
`IEnergyGeometryPreviewService`) rather than re-deriving symmetry. Builds run off the UI thread with cancellation
and stage progress; small embedded previews use the same path. A bounded immutable geometry cache is keyed by
model hash + categories + occupancy + preview kind; style changes are applied by `Scene.WithStyleOverrides`
without rebuilding geometry, and category edits rebuild only that category. The cache is a DI service with no
per-instance mutable state; every viewer instance owns its own scene reference/selection/camera/settings.

### 3.2 Cell, positions, occupancy

- Unit-cell edges from the resolved cell basis and the requested supercell replication (from occupancy/job
  config or 1×1×1 default); cell frame is a `Cell` node/edge set with deterministic node ids. Supercell
  replication is non-negative cell offsets `0..N-1`; the render box is fractional unit-cell coordinates, and
  nodes outside are clipped/omitted. The shipped `RenderBoxSettings` default `[-1,-1,-1]..[1,1,1]` is preserved:
  it contains canonical `[0,1)` positions and clips cells beyond `1`, and a custom box can expand to a
  supercell or clip a sub-volume. Lines/polygons/paths are clipped at the box boundary or omitted by mode.
- Stable sites/atoms as spheres using the selected occupancy particle per P1 position (default building block
  from `ILatticeQuery.DefaultBuildingBlock` or job-lattice snapshot); unstable sites are smaller translucent
  spheres keyed to the site. Site colors follow a deterministic species palette (stable per particle id order,
  colorblind-safe option, high-contrast variants), or site-energy overlay values when parameterization coloring
  is active. Atom labels/indices are optional overlay labels with screen-space collision suppression; hover
  shows name/type/site/particle/P/position.
- `SceneNode.Tag` for atoms/sites is `SceneTag("cellSite", siteId, detail: $"P:{P}")` (and particle/site detail in
  `ViewerSelection`), so picking maps back to the owning `CellSite`; cluster/pair/transition tags use their domain
  and id.

### 3.3 Transitions

- KMC transitions use the reference path from `KineticTransition.ReferencePath` resolved by
  `ITransitionPreviewService` (`TransitionPreview.ResolvedPath`/`ResolvedReferencePath` positions); MMC
  transitions use the two site positions (`TransitionPreview` Metropolis output).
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
  (never color only). Tag is `SceneTag("pair", geometryIdDetail...)`/the owning sites; energy lookup uses the
  snapshot `EnergyId` and occupied endpoint particle ids (unknown/void -> neutral/0 eV with tooltip).
- Clusters use `Cluster`/`ClusterGeometryPreview` (center + ordered offsets) plus symmetry-equivalent centers from
  the resolved space group; base geometry plus equivalents toggle; cluster rendered as surrounding markers and a
  polygon/fan of edges/triangles from the center (`Polygon`/`Bond` nodes), with status warnings (unresolved,
  out-of-range, filtered, duplicate, center-equivalent) preserved in labels/tooltip/summary, selected cluster
  highlighted, and energy lookup by `ClusterEnergyId` plus the occupied `(center, surrounding...)` tuple (canonical
  group values; missing -> 0 eV). Tag maps to `cluster` id and offset index detail.
- Parameterization overlay: selected template (or implicit all-zero default) is compiled/applied through the
  snapshot; a diverging palette maps zero to a neutral color with symmetric/defined min/max bounds, and a legend
  shows min/max, zero, units (eV), template name/signature, and unavailable/stale status. Chiral pairs share the
  legend/chiral marker; site-energy coloring uses the same diverging palette/zero-neutral rule. No energy overlay
  when the compiled model/template is invalid: geometry still renders in species colors with a warning.

### 3.5 Guides, labels, hover, and scene tags

- Optional axes triad, view cube, scale bar in Å, render-box wireframe, site labels/indices/distances are viewport
  guides (not pickable); labels are screen-space text with depth/visibility rules; the scale bar derives from
  camera zoom and cell Å units. Hover returns `PickResult.Tag`/node/hit point and builds tooltip data (name, type,
  site, P, distance, energy, chiral partner, filtered status). `SceneTag` domain strings are the diagnostic/model
  domains (`cellSite`, `cluster`, `kineticTransition`, `metropolisTransition`, `pair`, `doping`/occupancy) so
  navigation and the inspector can map back to editors and project tree.
- Scene summary data includes counts by category, visible categories, camera, render box, styles, overlay/template,
  occupancy, and selection, for both accessibility text and deterministic JSON export (§6/§5).

### 3.6 Resolving actual API/spec inconsistencies

- `EnergyNeighbourShell`/`EnergyNeighbourPoint` currently lack 3D positions/offsets. Add additive init properties
  `Cartesian`/`Offset` to `EnergyNeighbourPoint` (or a new projected type in Symmetry) populated by
  `EnergyGeometryPreviewService` from the shared radial search; existing constructors remain source-compatible.
  This lets the radial-shell preview render real geometry instead of a fabricated 2D angle.
- `Cluster` lacks per-instance chiral metadata; spec-27's "chiral partner indication" is resolved as a directed
  **pair** property (existing `IsChiral`/`ChiralPartnerGeometryId`); clusters show symmetry-equivalent fans and
  energy identity grouping. The design does not invent a cluster chirality property.
- `LatticePreview` returns counts/populations, not lattice particles; the viewer's job-lattice occupancy uses the
  additive `ViewerModelService` path over the same shared `SupercellGenerator`/`JobTemplateExpander` rather than
  changing `LatticePreview`'s payload.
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
- Pointer: left drag past 4 px orbits; click without drag picks; middle/right drag pans; wheel zooms; Ctrl+click
  toggles multi-selection; double-click focuses selection (or hit point). Touch maps drag orbit/pinch zoom/pan
  where Avalonia supplies gestures. Keyboard (when a viewer control has focus, not in a text field/overlay):
  arrows rotate, `+`/`-` zoom, `R` reset to framed camera, `F` frame selection else frame all; `Shift+F` frame
  all; `Escape` is not consumed by the viewer. Gallery/menu global gestures (`Ctrl+R`, `Alt+Left/Right`, `F5`,
  `F1`, `Ctrl+Tab`, `Ctrl+W`, `Ctrl+1..9`, palette, dialogs) remain unchanged and take precedence with their
  modifiers; viewer plain-key handling marks only its unmodified keys handled. The interaction contract records
  this scoping.
- Picking uses `Picker` CPU rays against analytic primitives with a per-scene bounding hierarchy; hidden/inactive
  nodes and unpickable guides are skipped; topmost hit by distance returns `SceneTag`/hit point/instance. Split
  pair cylinders/arrow/polygon ray tests follow their geometry. A 10⁵-node pick target is < 50 ms; a per-scene
  `Picker` is rebuilt only with scene geometry (cached with the scene) and picking is independent of render
  backend (works identically in OpenGL and software 2D mode).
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
  "Interactions", and "Publication" are deterministic combinations of category visibility, label/overlay, lighting,
  and quality settings; applying a preset is reversible and recorded in view settings/current renderer options.
  The full viewer exposes style/settings editing; embedded previews only read effective project/app settings and
  never edit them. The owner accepted the view-settings write semantics described in this section.
- Controls: full-viewer guide overlays use all four scene categories; embedded previews default to Structure-like
  visibility plus their own focal content, quality `low`, no chrome, reduced label density, and no persisted camera.
  Both modes share fallback, keyboard, accessible names/help, and textual summaries.

### 5.2 Accessibility and fallback contract

- Every viewer control is one focus stop with a role/name ("3D viewer", "Site preview", "Path preview", "Cluster
  preview", "Radial shell preview", "Lattice preview"), HelpText describing camera keys/picking, and a textual
  scene summary ("12 atoms, 3 sites, 2 transitions; selected O at …; renderer unavailable — 2D projection").
  Numeric tables, summaries, tooltips/accessible descriptions, and the textual summary carry all state; color is
  never the only carrier (stability uses size/translucency/glyph/word; filtered/warning points use shape/border
  and text; dynamic/static linkers use arrowhead vs segment; selection uses outline/width plus inspector text).
  High-contrast theme overrides viewer background/axes/selection/legend roles; a colorblind-safe species palette
  is selectable; hover/tooltip is supplementary to focusable/selectable rows and summaries. Renderer-unavailable
  banner in the full viewer has a named "Open diagnostics" action that activates the Application console with a
  structured renderer report (adapter/version/reason/fallback mode/log path) and a copy action; embedded previews
  show a compact inline "2D projection" banner/help text and stay usable. The software 2D backend is always
  available, including headless; it renders the same scene/camera/picking with the same accessible summaries.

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
  background, via backend `CaptureAsync`/`Software2DRenderBackend` + `PngFrameWriter` and additive binary save
  methods on `IStorageService`/`AvaloniaStorageService`. Camera/scene/styles/overlay are captured deterministically;
  PNG dimensions/background/determinism are tested on the software backend, while OpenGL renderer-version
  differences are explicitly accepted per the spec contract.
- Scene summary JSON (`viewer-scene-summary/1`, deterministic key order, no timestamps): project id, model hash,
  model signature, camera, render box, visible categories, effective styles (including unknown keys), overlay
  template id/signature, occupancy mode/job selection, preset/quality, counts, selection, renderer mode, and
  fallback reason. Export through text storage; no trajectory/video commands exist.
- Benchmark/proxy evidence: `Mocassin.Benchmarks/Viewer/ViewerSceneBenchmarks.cs` measures scene build/pick/update
  on CPU off-GPU; PR-fast tests use deterministic proxies (instance counts/draw-call bounds/cache hits/bounds
  checks/byte estimates) rather than wall-clock asserted durations. Real GPU FPS and multi-instance measurements
  are supplied only by a later hardware run per the deferred measurement runbook (§1.4), not by CI.

## 7. UI integration and 2D preview replacement

### 7.1 Reusable component and full viewer

- `ViewerInstanceViewModel` (reusable, one per host) owns scene request/result, camera, selection/hover, effective
  styles, render settings/mode/fallback status, legend/summary, lifecycle/cancellation/disposal; it has no
  document or shell dependency. `ViewerSceneRequest` carries immutable model/preview inputs and selection target;
  `ViewerSelectionAdapter` callbacks connect optional host row selection without coupling to a document. A
  `ViewerControl` (`Mocassin.App.Views/Viewer`) binds to `ViewerInstanceViewModel` in both modes:
  `EmbeddedPreview` shows only the viewport + compact status/fallback and focus/accessibility behavior;
  `Full` adds toolbar/settings panel/legend/export/diagnostics. `ViewerDocumentViewModel` (`model.viewer`,
  project-scoped `DocumentKey("model.viewer", projectId)`) hosts the full `ViewerInstanceViewModel`,
  implements `IInspectorContributor`, exposes commands and settings, and is resolved by `ViewLocator` to
  `ViewerDocumentView` (consistent with document conventions; embedded `ViewerControl` is used directly, not
  through `ViewLocator`).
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
| Sites detail P1 orbit preview (`CellSiteDetailView`) | `CellSiteProjectionControl` (Canvas points) | Embedded `ViewerInstanceViewModel` + `ViewerControl` in the same bordered preview card | Candidate or committed structure snapshot (`StructurePreview`), selected site id, selected orientation (`3D`/`a–b`/`a–c`/`b–c`), default occupancy; highlights selected site orbit/reference; hover P/site/stability; click selects local P1 point/orbit (no project edit); orbit/whole-structure tables remain authoritative and accessible text alternative; compact Low quality, no persisted camera. |
| KMC transition detail path preview (`KineticTransitionDetailView`) | `KineticPathProjectionControl` (Canvas points/labels) | Embedded `ViewerInstanceViewModel` + `ViewerControl` replacing the 2D card; keep path text/row list | Candidate transition snapshot + `ITransitionPreviewService` resolved/expanded paths + structure preview; shows reference path points/markers, dynamic/static styling, selected path/hover; click path point selects the host path row; row selection highlights point; 3D orientation presets replace plane wording; text alternative/summary/diagnostics stay; read-only. |
| Cluster detail mini preview (`ClusterDetailView`) | `ClusterMiniPreviewControl` (DrawingContext dots) | Embedded `ViewerInstanceViewModel` + `ViewerControl` in the existing preview card | Candidate cluster `ClusterGeometryPreview` (center + offsets/status) + structure preview; shows markers, fan/polygon, status glyphs/text; click surrounding point selects offset row; selected row highlights; summary/permutation table stay authoritative; read-only compact. |
| Stable/unstable environment radial shell (`StableEnvironmentFormView`, `UnstableEnvironmentDetailView`) | `EnergyRingDiagramControl` (DrawingContext rings/dots) | Embedded `ViewerInstanceViewModel` + `ViewerControl` in the same card, using real 3D shell geometry | Centre site(s), `EnergyNeighbourShell` (now with additive Cartesian/offset), cutoff/filter selection, candidate model; shows centre atoms/shell points, cutoff sphere/render box, selected filter highlight, filtered points with text/glyph; hover site/distance/filter; click matching shell point selects matching filter row when present; numeric filter table/summary stay authoritative; read-only compact. |
| Doping preview auxiliary panel (`DopingEditorAuxiliaryView`) | No geometric control; sequence/tables only | **Add** a compact embedded viewer card in the results column above/beside the sequence | Current preview request (`LatticePreview.Request` + `Dopings`) or default building block; compact lattice occupancy from `ViewerModelService` representative preview lattice; read-only; hover cell/site/particle; no row selection; numeric counts/charge/populations remain authoritative; only shown when a preview exists (with fallback/empty text otherwise). |
| Job-template expansion/config preview (`JobTemplateExpansionPreviewView`) and simulation preview (`SimulationDetailView`) | Text/table previews only, no geometric view | **Deferred** in this change; keep existing tables/status | Decision: these previews show counts/diagnostics/overrides, not a geometric model; the selected job lattice is available in the full viewer occupancy selector and Doping preview. Revisit after embedded previews ship; do not add a new 3D surface here without a follow-up. |
| Other 2D geometric helpers | `SiteProjection` helper / `KineticPathProjectionBuilder` projection math | Remove from production UI; scene builders produce true 3D positions; keep only any pure text/list formatting still used | Tests that only exercised 2D pixel positions are replaced by scene/camera/fallback and row/selection tests; accessible numeric text alternatives remain. |

The four old 2D controls and their code-behind/theme tests are deleted; the shared software 2D projection backend
serves both the spec-27 fallback and headless deterministic rendering. No duplicate 2D rendering path remains.
`CellSiteProjectionTests` is replaced by `EmbeddedPreviewTests`/`SitePreviewTests` plus scene/camera/fallback
coverage; `CustomControlThemeTests` drops deleted control cases and gains embedded viewer theme/high-contrast
fallback cases. Affected screenshots (`sites-*`, `energy-stable-*`, `energy-unstable-*`, `energy-cluster-*`,
`kinetic-path-*`, `kinetic-transition-*` and any other containing the old controls) are regenerated via the
documented baseline command and reviewed; existing numeric/accessibility assertions stay.

### 7.3 Multi-instance API and capability summary

- Reusable types: `ViewerInstanceViewModel` (state/lifecycle; one per instance), `ViewerControl` (view), 
  `ViewerSceneService`/`ViewerSceneBuilder` (pure scene producers), `ViewerModelService` (read-only compiled/
  parameterized snapshot), `ViewerRenderHost`/`AvaloniaRenderHost` (one backend/context per instance), and
  `ViewerWindowScheduler` (per-top-level visible-host admission/budget; not a process-global singleton).
  `IViewerRenderSession` is the view-model-to-host capture/status seam; tests supply a software/fake session.
- Independent state includes scene, camera, selection, hover, styles/overrides, render settings, loading and
  fallback status, cancellation, and disposal. Multiple instances can be attached in the same editor/document,
  in different documents/tabs, and while hidden; each instance's events/commands operate only on itself.
- Existing editor tests and docs updated: `spec-24a` (Sites preview), `spec-24b` (KMC path preview),
  `spec-25` (energy/Doping previews and "Show in 3D"), `ui-architecture` (Viewer document/control/host and
  embedded previews), `ui-interaction-contract` (viewer document layout/focus/key scoping, embedded preview tab
  stop), `ui-visual-contract` (viewer surfaces/high-contrast/fallback banner), `platform-checklist` (prototype/
  hardware validation), `docs/user-guide/viewer.md` + `docs/user-guide/structure.md`/`energy.md`/`lattice.md`/
  `transition-kmc.md`, and `docs/getting-started/installation.md` (remove "viewer arrives later").

## 8. Tests, evidence, and documentation updates

### 8.1 Named tests and focused commands

New test project `Mocassin.Rendering.Tests` (xunit 2, xunit runner, test SDK; no new package versions) in
`Mocassin.slnx`:

- `SceneGraphTests`, `CameraTests`, `CpuRayPickerTests`, `Software2DRenderBackendTests`,
  `PngFrameWriterTests`, `SceneSummaryExportTests`, `RenderBackendLifecycleTests`, `ViewerProjectionTests`.

`Mocassin.Packages.Tests/Visualization`:

- `ViewerModelServiceTests` (ceria snapshot/apply/default values; job lattice matches `SupercellGenerator`;
  stale template diagnostics; deterministic cache key; no format/scientific mutation).

`Mocassin.App.Tests/Viewer` and affected editor tests:

- `ViewerSceneBuilderTests` (ceria 4/8/24 site orbit expansion = 36 P1 positions, cell frame, atom counts/
  positions, stable/unstable styling, occupancy modes, render-box clipping, labels/guides, deterministic order).
- `ViewerSymmetrySceneTests` (None/Local/Full/FullWithClip expansion matches engine `TransitionPreview`/resolver;
  dynamic/static arrow styling/shortening; pair equivalents/chiral markers; cluster equivalents/fans/status).
- `ViewerEnergyOverlayTests` (template/apply values, zero-neutral diverging palette, legend min/max, stale/
  unavailable overlay, site-energy coloring, unknown/no template behavior).
- `ViewerPickingSelectionTests` (topmost tag/hit under 10^5 nodes; hidden/inactive not pickable; picking in 2D
  fallback; selection sync both ways tree/editor/inspector/navigation; stale/deleted tags; no project mutation).
- `ViewerCameraTests` (perspective/orthographic matrices, orbit/pan/zoom/frame/reset, placeholder default camera
  auto-frame, persistence per project, read-only no write, undo/redo preserves view settings).
- `ViewerStyleSettingsTests` (opacity/roughness round-trip, unknown keys preserved, reset per object/all,
  validation `PROJ021`, app-local `viewer` settings reader/writer/presets/quality).
- `ViewerDocumentAndAccessibilityTests` (`model.viewer` document/tab reuse, explorer node, `model.open.viewer`,
  "Show in 3D" navigation, inspector content, accessible names/roles/focus order, keyboard camera/selection,
  textual summary/high-contrast/no-color-only, embedded one-tab-stop).
- `ViewerFallbackExportTests` (unavailable renderer banner + diagnostics action, software 2D mode, context loss
  -> fallback, PNG viewport/up-to-4K/transparent/determinism, scene-summary JSON determinism, no trajectory/video
  commands).
- `ViewerPerformanceTests` (instanced node/draw-call counts, geometry cache reuse/category invalidation, LOD
  selection, deterministic GPU-memory estimator under 500 MB full/48 MB preview, BVH candidate bound, headless
  multi-instance batches; no wall-clock assertion in PR-fast).
- `ViewerMultiInstanceTests` (independent instance camera/scene/selection/style; two+ concurrent hosts in one
  window and across tabs; hidden/lazy host no GL surface until visible; dispose one leaves others alive; per-
  window host cap/scheduler suspends/release; shared immutable scene cache cannot leak mutable state).
- `EmbeddedPreviewReplacementTests` (Sites/KMC/Cluster/Stable/Unstable/Doping each render one embedded `ViewerControl`
  and no old control type; supplied inputs/selection/row sync/hover/read-only; renderer-unavailable fallback keeps
  numeric/tabular/help text; old controls and `ProjectionPoints` pixel tests removed).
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
dotnet test src/dotnet/Mocassin.Rendering.Tests/Mocassin.Rendering.Tests.csproj -c Release --filter "FullyQualifiedName~CpuRayPickerTests"
dotnet test src/dotnet/Mocassin.Core.Tests/Mocassin.Core.Tests.csproj -c Release --filter "FullyQualifiedName~ProjectFormatTests"
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerModelServiceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~Viewer"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~EmbeddedPreview"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerMultiInstanceTests"
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter "FullyQualifiedName~ViewerScreenshotTests"
./tools/verify.sh docs --require
```

`./tools/verify.sh all --require` runs once only at the final freeze after merging current `main`, not during
design or red/green iteration. Linux/headless deterministic software evidence and proxy benchmarks run in the
normal suites; Windows/macOS/hardware performance and real GPU/context validation are deferred/unverified per the
measurement runbook (§1.4). `platform-ci` remains headless-only and is not declared by default.

### 8.2 API baselines and dependency evidence

`Mocassin.Rendering` is in `tools/api-projects.txt`; adding public types updates
`PublicAPI.Unshipped.txt` and `tests/contracts/api-baseline/net11.0/Mocassin.Rendering.dll` using
`./tools/update-api-baseline.sh` once after commit 4. `Mocassin.App.ViewModels`/`Views`/`Core`/`Symmetry`/
`Packages` public additions (`ObjectStyle` optional init properties, `ProjectEditor` methods,
`ProjectDocument`/`ProjectEditCoordinator` app-side changes, `IStorageService` binary methods, additive
`EnergyNeighbourPoint` properties, `ViewerModelService`) are additive; existing shipped APIs remain compatible.
The only package manifest change is adding the already pinned `Silk.NET.OpenGL` 2.23.0 `PackageReference` to
`Mocassin.Rendering` (MIT; no version bump/new package); the dependency audit runs at the final gate. No
Veldrid/Metal/System.Drawing/SkiaSharp production package is added.

### 8.3 Measurement harness/runbook and deferred hardware validation

The retained measurement harness/runbook (§1.4) defines `evidence.json` and PNG fields for a later hardware run:
OS/GPU/driver, single full-viewer FPS/p95, multi-instance FPS/context/memory/hide-show/dispose cycle results, pick
p95, 4K/transparent PNG readback, resize/DPI snapshots, and context-loss/fallback transitions. Now the change
records deterministic Linux/headless software evidence and proxy benchmarks plus the runbook; Windows/macOS and
real GPU/context/performance validation are recorded as **deferred/unverified** until such a hardware run exists.
No change doc or test may claim verified hardware FPS or platform behavior from CI; a future hardware run is
recorded as platform evidence when it happens.

### 8.4 Normative and published documentation updates

Always-code/normative pages updated during implementation (with the code/tests in the same commits):

- `dev/docs/specifications/spec-27-3d-viewer-and-visualization.md`: resolve the prototype/measurement policy
  (Linux/headless deterministic evidence now; Windows/macOS/hardware validation deferred/unverified; macOS
  stop-and-ask; `platform-ci` headless-only), reusable/multi-instance embedding, preview replacement, explicit
  deferred result-lattice/3D-effect scope, and acceptance/test evidence.
- `dev/docs/specifications/data-contracts.md`: `viewSettings` style `opacity`/`roughness` optional fields, background
  forms/render-box fractional semantics, camera placeholder auto-frame note; no schemaVersion bump.
- `dev/docs/specifications/spec-23a-workspace-and-project-lifecycle.md`: `mocassin.settings` additive `viewer`
  block (if placed there; §6.1) and document/viewer node conventions where referenced.
- `dev/docs/specifications/spec-24a-...`, `spec-24b-...`, `spec-25-...`: replace 2D preview descriptions with
  embedded viewer references and "Show in 3D" links; keep authoritative tables/help text.
- `dev/docs/specifications/architecture.md`, `dev/docs/specifications/quality-strategy.md`,
  `dev/docs/specifications/parity-matrix.md`, `dev/docs/specifications/open-decisions.md`,
  `dev/docs/development/{ui-architecture,ui-interaction-contract,ui-visual-contract,platform-checklist,design-decisions,code-structure}.md`
  as applicable (layering, viewer document/embedding/layout/accessibility, deferred measurement/platform
  checklist, view settings, viewer tests).
- `dev/docs/adr/0023-viewer-embedding-and-render-backend.md` (new) records reusable embedded viewer, multi-instance
  context/budget policy, software 2D fallback, pinned dependency, the owner's non-blocking measurement decision,
  deferred hardware validation record, and the macOS stop-and-ask rule; ADR 0006 metadata/decision updated only
  through supersession/status fields per record rules.
- Published docs: new `docs/user-guide/viewer.md` and links from `docs/user-guide/index.md`; updates to
  `docs/user-guide/settings.md`, `structure.md`, `energy.md`, `lattice.md`, `transition-kmc.md`,
  `docs/reference/project-format.md`, `docs/reference/file-layout.md`, `docs/getting-started/installation.md`,
  and `docs/troubleshooting/errors.md` if fallback diagnostics/help text are documented. Docs links are checked by
  `./tools/verify.sh docs --require`.

## 9. Non-goals, risks, decisions, and resolved questions (no open questions)

### 9.1 Key decisions

1. One `Mocassin.Rendering` core contract library (model- and Avalonia-free) with a Views-hosted OpenGL adapter and
   a first-class software 2D fallback; no GL context sharing across instances.
2. Reusable `ViewerInstanceViewModel`/`ViewerControl` with independent state and lifecycle; full viewer is a
   project-scoped document (`model.viewer`), embedded previews are direct controls in existing editor detail
   cards/panels; no process-global viewer singleton.
3. Replacing all four current 2D controls outright, adding a Doping preview embed, and deferring job-template/
   simulation 3D previews; shared software 2D backend, not old controls, is the fallback. The owner confirmed this
   scope.
4. Scene builders are pure, off-thread, deterministic, and use Symmetry previews plus an additive Packages
   read-only snapshot; result-lattice loading is the explicit spec-20/28 boundary.
5. **Owner decision:** Linux/headless deterministic evidence is sufficient now; GPU host/viewer and
   preview-replacement commits are not blocked on Windows/macOS real-hardware evidence. Implement under
   deterministic headless/software tests and benchmarks; record Windows/macOS/hardware performance validation
   (30 FPS, < 50 ms, < 500 MB, real GPU/context behavior, multi-instance hardware) as deferred/unverified; retain
   the measurement runbook and software fallback; `platform-ci` remains headless-only. If later macOS evidence
   fails or remains unverifiable, stop and return to the owner; Metal/Veldrid and fallback-only macOS are not
   pre-approved.
6. View settings persist camera/styles in project `viewSettings` through a dedicated non-undo coordinator path
   that preserves view state across model undo/redo, marks dirty, never changes the model hash, and is disabled
   read-only. App-local global viewer preferences live in `mocassin.settings`'s additive `viewer` block. The owner
   accepted these semantics.
7. The owner approved proceeding with the additive already-pinned `Silk.NET.OpenGL` reference in
   `Mocassin.Rendering`, the public `ViewerModelService` surface, and the additive `EnergyNeighbourPoint`
   properties, subject to design review; no new external package version; PNG encoding uses BCL.

### 9.2 Risks and owners

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Renderer/platform integration or GL context instability | Builder / owner | Measurement harness/runbook, isolated `IRenderBackend`, one retry then software fallback, lifecycle tests; hardware behavior deferred/unverified |
| macOS OpenGL deprecation / unverified hardware | Owner / builder | Deferred hardware evidence; stop-and-ask owner decision on failure/unverifiability (no pre-approved Metal/fallback-only macOS); no unverified claims |
| CI has no GPU; performance claims untested | Builder / reviewer | Deterministic proxy tests + benchmarks and Linux/headless evidence now; hardware validation deferred/unverified, never claimed verified on CI |
| Multiple embedded contexts/memory pressure | Builder | Per-instance backend/budget, per-window scheduler cap, lazy context/release, shared immutable CPU cache, headless multi-instance tests; hardware measurements deferred |
| Shortcut/focus conflicts with shell/editors | Builder | Document-scoped plain-key handling, shell gestures preserved, headless focus/key tests; interaction contract updated |
| Picking/performance on 10⁵ nodes | Builder | Instanced batches, BVH pick index, LOD/culling/cache, proxy tests; hardware p95 measurement deferred |
| View-settings schema/undo/read-only regressions | Builder | Additive optional fields + manifest/schema/docs; unknown-key tests; undo-preservation/read-only/coordinator tests |
| Accessibility regressions from replacing non-focusable previews | Builder | One focus stop per preview with names/help/text summaries; numeric tables retained; high-contrast/no-color-only/theme tests |
| Visual baseline churn | Builder | Regenerate affected baselines with software backend; review each; hardware GPU PNGs are deferred evidence only |
| Scope creep into more embedded surfaces | Lead / owner | Explicit owner-confirmed replacement list in §7.2; defer job-template/simulation 3D previews |

### 9.3 Open questions (none; owner decisions recorded)

All design questions raised for this change are resolved by the owner's decisions recorded in §1.4, §7.2, §8.3,
and §9.1:

1. **Prototype/platform gate:** Linux/headless deterministic evidence is sufficient for now; do not block GPU
   host/viewer or preview-replacement commits on Windows/macOS hardware. Record Windows/macOS/hardware performance
   validation (30 FPS, < 50 ms, < 500 MB, real GPU/context behavior) as deferred/unverified; keep the measurement
   harness/runbook and 2D/software fallback; `platform-ci` remains headless-only; no docs/tests claim verified
   hardware performance on CI.
2. **macOS fallback:** decide only if later macOS evidence fails or remains unverifiable — stop and return to the
   owner; Metal/Veldrid and fallback-only macOS are not pre-approved.
3. **Preview replacement scope:** confirmed — delete all four old 2D controls outright, replace with embedded
   reusable viewer instances, add the Doping preview embed, defer job-template/simulation geometric previews,
   embedded clicks sync local rows only while full-viewer clicks navigate to the editor, and keep numeric/tabular/
   help-text authoritative with software 2D fallback.
4. **Dependency/API sign-off:** approved to proceed, subject to design review, with the additive already-pinned
   `Silk.NET.OpenGL` reference, public `ViewerModelService`, and additive `EnergyNeighbourPoint` properties.
5. **View-settings write semantics:** confirmed and owner-accepted — sole viewer project write, non-undo, marks
   dirty, preserved across model undo/redo, session-local in read-only sessions.
