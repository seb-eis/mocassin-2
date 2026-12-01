# Spec 27 — 3D Viewer and Visualization

## Purpose

Make the model spatially understandable. The viewer renders the idealized crystal and its symmetry expansions,
shows migration paths and interactions, colors by parameterization values, and connects selection to the rest of
the GUI.

## Scope

In scope: a cross-platform 3D viewer for the cell, atoms, transitions, pairs, clusters, and parameterization
overlays, with camera controls, picking, selection sync, styles, performance controls, image export, accessibility,
and a 2D fallback. Out of scope: editing geometry in 3D, trajectory/video export, and model authoring (specs
24–25).

### Original reference

- Two viewers: a legacy WPF `Media3D`/HelixToolkit viewer and a current HelixToolkit.Wpf.SharpDX 2.15 + SharpDX D3D11
  viewer (Windows-only).
- Renders the cell frame; atoms as spheres with configurable mesh quality; pair interactions as two cylinders split
  at the midpoint; group interactions as triangle fans; transitions as two-headed arrows for dynamic linkers and
  thin cylinders for static linkers; P1/symmetry path extension modes (`None`, `Local`, `Full`, `FullWithClip`);
  and a render box/clipping.
- No GPU picking or object selection; hit testing uses a coordinate catalog against symmetry-expanded sites.
- Per-object style stored in project resources: color, material, mesh quality, scaling, wireframe, visibility,
  inactive flag, display name; render box also in project resources.
- Twenty-seven viewport settings: MSAA, FXAA, SSAO, camera modes, background/info colors, lights, coordinate system,
  view cube, render stats, infinite spin, FOV/near/far, export size, draw mode, manual camera.
- Parallel scene building, instancing/batching, MSAA downgrade during interaction, image export. No selection or
  editing in 3D.

## Design

### 1. Renderer abstraction

```csharp
public interface IRenderBackend : IDisposable
{
    void Initialize();
    void Resize(int width, int height);
    void Render(Scene scene, Camera camera);
    void Dispose();
}

public sealed class Scene
{
    public IReadOnlyList<SceneNode> Nodes { get; }
    public RenderBox Box { get; }
    public Lighting Lighting { get; }
}

public sealed class SceneNode
{
    public SceneNodeKind Kind { get; }       // Cell, Atom, Bond, Arrow, Polygon, Label
    public Transform Transform { get; }
    public Material Material { get; }
    public object? Tag { get; }              // model object id
    public bool IsVisible { get; }
}
```

- `Mocassin.Rendering` owns the scene graph and camera; backends are replaceable.
- `AvaloniaRenderHost` hosts an `OpenGlControlBase` or a native control for another backend.
- The first backend is Silk.NET.OpenGL; Veldrid/Metal is the fallback.
- Scene builders are pure: model plus settings → `Scene`; they run off the UI thread.

### 2. Scene content

**Cell and positions**

- Unit-cell edges and optional supercell replication.
- Stable sites as spheres; unstable sites as smaller/translucent spheres.
- Particles colored by species (stable deterministic palette) or by parameterization value.
- Occupancy from the default building block or a selected job lattice (future: load a result lattice).
- Render box defined in fractional coordinates; nodes outside are clipped.

**Transitions**

- KMC paths as arrows along symmetry-expanded reference paths.
- Dynamic and static linkers styled differently.
- Selecting a transition highlights all equivalent paths.
- Path extension modes:
  - `None` — reference path only;
  - `Local` — paths in the render box;
  - `Full` — all symmetry-equivalent paths;
  - `FullWithClip` — full paths clipped to the box.
- Arrow length is shortened to avoid intersecting atom spheres.

**Pairs and clusters**

- Stable/unstable pair interactions as cylinders between reference positions, split/colored by endpoint.
- Base geometry plus all symmetry-equivalent interactions (toggle).
- Clusters as polygons/fans from center to surrounding positions; selected cluster highlighted.
- Parameterization overlay colors pairs/clusters by energy (diverging palette, zero neutral) with legend and
  min/max labels.
- Chiral partner indication.

**Labels and guides**

- Optional site labels, indices, distances, axes triad, view cube.
- Scale bar in Å.
- Hover tooltip: object name, type, distance/energy.

### 3. Camera and interaction

- Orbit (turntable), pan, zoom, reset; optional trackball/walk modes if inexpensive.
- Perspective/orthographic toggle; FOV/near/far.
- Focus on selection, frame all, frame render box.
- Smooth animation for camera moves; no animation for large scenes if it hurts frame rate.
- Mouse/touch: left drag orbits; middle/right drag pans; wheel zooms; click picks; Ctrl+click multi-selects;
  double-click focuses.
- Keyboard: arrows rotate, +/- zoom, R resets, F focuses.
- Camera state persists per project.

### 4. Picking and selection

- CPU ray picking against spheres/cylinders/polygons, or an id-color framebuffer pass.
- Pick returns the topmost `SceneNode.Tag` (model object id) and hit point.
- Selection synchronizes with the project tree/inspector: selecting a site/transition/cluster highlights it and
  shows details; selecting in 3D opens or navigates to the editor.
- Hover highlight and tooltip.
- Multi-select with Ctrl; box select optional.
- Hidden/inactive nodes are not pickable.
- Target picking latency under 50 ms for $10^5$ nodes.

### 5. Styling and settings

- Per-object style: visible, color, material/roughness, mesh quality (sphere subdivisions), scale, wireframe,
  opacity.
- Global settings: background, lighting, MSAA/FXAA, SSAO (optional), render stats, axes/view cube, atom scale, bond
  radius, arrow thickness, label visibility, and quality preset (low/medium/high).
- Presets: "Structure", "Transitions", "Interactions", "Publication".
- Styles persist in project view settings by stable object id; unknown keys survive.
- Reset per object or all.

### 6. Performance

- Instanced rendering for spheres/cylinders/arrows.
- Static geometry cached per model hash; rebuild only changed categories.
- Level of detail: billboard/impostor spheres at low quality or large scenes; reduce subdivisions during camera
  movement.
- Frustum culling; occlusion is deferred.
- Target at least 30 FPS for $10^5$ atoms on integrated graphics; degrade quality gracefully.
- Scene build off the UI thread with progress for large models.
- Memory budget: under 500 MB GPU for a 20×20×20 cell at medium quality.

### 7. Export

- Screenshot the current viewport as PNG at configurable resolution (up to 4K).
- Transparent background option.
- Export scene summary (camera, visible categories, styles) as JSON for reproducibility.
- No trajectory or video export in v1.

### 8. Accessibility and fallbacks

- 2D projection fallback for machines without a usable GPU/OpenGL context.
- Keyboard-only camera controls and selection; names, roles, and focus order for scene controls.
- High-contrast colors and a colorblind-safe palette; never encode state by color alone.
- A textual scene summary (counts, selection, visible categories) for screen-reader users.
- A "renderer unavailable" banner with a link to diagnostics.

### 9. Prototype gate

Before full implementation, a two-week prototype must demonstrate on all three operating systems:

- Avalonia plus Silk.NET OpenGL context creation;
- $10^5$ instanced spheres at 30 FPS or better;
- picking under 50 ms;
- screenshot export;
- resize/DPI handling.

If macOS fails, switch to Veldrid/Metal; the scene layer stays unchanged.

## Interfaces and contracts

- `IRenderBackend`, `Scene`, `SceneNode`, `Camera`, `RenderBox`, and `Lighting` are the rendering contract; scene
  builders are pure and backend-independent.
- `SceneNode.Tag` carries a model object id understood by navigation and the inspector.
- Picking returns a model object id and hit point; selection is bidirectional with the tree/inspector.
- Object styles persist by stable id in project view settings; unknown keys survive.
- Screenshot and scene-summary exports are deterministic for a fixed camera/scene, except renderer-version
  differences.
- The viewer never edits the project; all changes go through the model editors.

## Acceptance criteria

- The ceria cell renders with correct atoms, cell frame, and site positions.
- Transitions show all symmetry-equivalent paths with dynamic/static styling.
- Pair/cluster overlays color by parameterization energy with a legend.
- Clicking an atom/path/cluster selects it and navigates to the editor.
- Camera orbit/pan/zoom/reset/focus work with mouse and keyboard.
- Styles persist across save and reopen.
- $10^5$ atoms render at 30 FPS or better on the reference integrated GPU.
- Screenshot export produces the expected image on all operating systems.
- Renderer failure falls back gracefully.

## Test strategy

| Test | Assertion |
| --- | --- |
| Scene builder | Node counts and positions for ceria |
| Symmetry paths | Expanded paths match the engine |
| Picking | Ray/id pick returns the correct object |
| Selection | 3D and tree/inspector stay synchronized |
| Styles | Persist, round-trip, and preserve unknown keys |
| Camera | Matrices, orthographic mode, focus |
| Performance | Instancing and frame-rate budget |
| Export | PNG dimensions and background |
| Fallback | Banner and 2D mode |
| Screenshots | Visual baselines per operating system |

## Dependencies

- Depends on spec-24 for document/navigation/inspector seams and specs 03–05 for the particle, structure,
  transition, and energy models.
- Uses [`../adr/0006-3d-rendering.md`](../adr/0006-3d-rendering.md) for the backend decision and
  [`../development/ui-architecture.md`](../development/ui-architecture.md) for host integration.
- Constrains spec-28 (selection links from run/analysis views) and spec-30 (viewer screenshots/tutorials).
- Open question: whether a Metal backend is required depends on the prototype's macOS result.

## Risks

| Risk | Mitigation |
| --- | --- |
| Renderer integration instability | Prototype gate and Veldrid/Metal fallback |
| Large-scene performance | Instancing, LOD, culling, quality presets |
| macOS OpenGL deprecation | Backend abstraction and Metal fallback |
| Picking complexity | CPU ray first; id buffer if needed |
| Visual regressions | Screenshot tests and style fixtures |
| Accessibility regression | Keyboard controls, textual summary, high-contrast palette |
