# 3D Viewer and Visualization

The **3D Viewer** document shows the crystal cell, atoms, symmetry-expanded transition paths, pair and cluster
interactions, and parameterization energy overlays. It is reusable: the same viewer surface is embedded in the
Sites, KMC transition, cluster, stable/unstable energy, and Doping editor previews.

## Opening the viewer

- In the explorer, select **Viewer**, or use **Model → 3D Viewer** (command **Show: 3D Viewer**).
- The viewer opens as a project-scoped tab; opening it again reuses the same tab.
- Editor cards with **Open in 3D viewer** open the full viewer with the corresponding object selected.
- Selecting an object in the viewer highlights it in the inspector and navigates to its model editor. Stale or
  deleted objects clear the selection and report a notice in the Application console.

## Renderer modes and fallback

| Platform | Normal mode | Fallback / notes |
| --- | --- | --- |
| Windows / Linux | Native Vulkan (`Silk.NET.Vulkan` offscreen targets, per-instance draw buffers and shaders) | If Vulkan is unavailable or fails, the viewer switches to **2D projection (software fallback)** and shows a diagnostic banner with **Open diagnostics**. A single Vulkan context-loss recreation is attempted per window session before fallback. **Open diagnostics** is also available in the viewer settings panel in every renderer mode. |
| macOS | **2D projection (software renderer)** | Shown as a normal mode with explanatory help text, not an error; a native Metal renderer is deferred |
| Headless / tests | Deterministic software 2D projection | Used for deterministic camera, picking, export, and embedded-preview tests |

Both renderers use the same scene, camera, CPU ray picking, geometry transforms, lighting/material inputs,
accessibility summaries, and export path. Vulkan uses real per-instance vertex buffers and instanced draws with a
cached static mesh library, merges adjacent compatible batches (for example the 12 cell-frame edges become one
instanced draw with 12 instances), reads back through a persistent host-visible staging mapping that prefers
host-cached memory when available, and copies each frame directly into the `WriteableBitmap`. The software renderer projects transformed meshes and primitives on the CPU. MSAA,
FXAA, and SSAO are **not implemented**; their settings-file flags are parsed for compatibility but are ignored and
the backends report those capabilities as unsupported. Hardware performance (for example 10⁵-atom FPS or 4K
readback timing) is not claimed from CI and is validated separately with a recorded platform run; see the
developer platform checklist.

### Render statistics and diagnostics

- **Settings → Viewer → Show render statistics** adds the draw/instance/cull/upload counts, the rendered pixel
  size, and the total frame time to the viewer footer. When the Vulkan backend is active it also shows the backend
  phase breakdown (`scene`, `record`, `wait`, `readback`), separating scene-cache preparation, command recording,
  GPU submit/fence wait, and staging readback/BGRA conversion/image materialization so a fixed per-frame cost can
  be distinguished from a pixel-size-dependent readback cost. The software fallback reports the counts, viewport,
  and total frame time only.
- **Open diagnostics** (viewer settings panel, and the fallback banner) writes a structured `Renderer report:` to
  the Application console with the active renderer mode/status/reason, selected adapter name, vendor, driver
  version, device type, device id, maximum texture size, rendered viewport, and statistics; the Vulkan backend also
  populates the `scene`/`record`/`submitWait`/`readback` phase timings (software reports zero phase values). This
  confirms whether a hardware Vulkan adapter (for example an integrated or discrete GPU) or a CPU/software adapter
  such as llvmpipe was selected.
- During camera drags, wheel zoom, and animations, the host paces live rendering to one in-flight frame: rapid
  camera changes coalesce in the session and the newest camera is submitted as soon as the current frame completes,
  so completed frames are presented continuously instead of being superseded by every input event.

## Camera and interaction

- **Left drag** (past 4 px) orbits; a click without drag picks. **Double-click** frames the hit/selected object
  (or frames the scene when nothing is selected).
- **Middle/right drag** pans; **mouse wheel** zooms only while over the viewport and marks the event handled. At
  a zoom limit the wheel falls through to a surrounding scroll viewer instead of being swallowed.
- **Ctrl+click** toggles multi-selection.
- **Arrows** rotate; **+ / -** zoom; **R** resets; **F** frames the selection (or all when nothing is selected);
  **Shift+F** frames all; **Escape** is left to the surrounding window.
- **Reset/frame/orientation** camera moves animate over about 150 ms; direct orbit/pan/zoom drags apply
  immediately, and reduce-motion (or very large scenes) disables the animation.
- Touch: one-finger drag orbits, two-finger drag pans, pinch zooms; a touch without 4 px movement picks.
- Shell shortcuts such as **Ctrl+R** (reload), **F5** (build), **F1**, **Alt+Left/Right**, **Ctrl+Tab**, and
  **Ctrl+W** remain owned by the shell while the viewer has focus.

## What the scene shows

- **Cell and sites**: canonical P1 positions are shown as instanced spheres; stable sites are normal spheres and
  unstable sites smaller translucent spheres. Colors follow a deterministic species palette (optionally
  colorblind-safe). Canonical `P` order, site names, positions, and occupancy are available in the inspector and
  accessible summary.
- **Occupancy**: the full-viewer **Occupancy** selector chooses either the derived **Default building block** or
  the **Selected job lattice** for a chosen job template, collection, configuration, and job index. A failed job
  lattice reverts to default occupancy with a visible warning. Result lattices from `.mcs`/`.msr`/`.msl` are not
  loaded in v1.
- **Transitions**: reference and symmetry-expanded paths (`None`, `Local`, `Full`, `FullWithClip`); dynamic
  linkers use arrowheads and static linkers use thin segments so colour is never the only cue. `Full` periodic
  placements are capped to the `[-2,2]` cell range with a visible warning when the render box exceeds the cap.
- **Pairs and clusters**: pair cylinders split at the midpoint by endpoint species or energy; chiral pairs show an
  explicit marker picked as its own typed tag; clusters show surrounding markers and centre fans/polygons using
  their periodic geometry encodings, with energy/status metadata in tags and warnings. Cluster previews preserve
  unresolved/filtered/out-of-range/duplicate/centre-equivalent status in tags, warnings, and the rendered scene.
- **Energy overlay**: apply a parameterization template to color sites/pairs/clusters with a diverging palette,
  zero neutral, and a legend with bounds/units/template or a clear stale/unavailable explanation. Geometry remains
  visible in species colors if overlay values are unavailable.
- **Radial shell previews**: draw a 3D cutoff shell (three great-circle rings and a cutoff box) around the centre
  positions, highlight the selected filter, and mark images removed by the effective filters with a warning and
  status metadata.
- **Guides/labels**: optional site labels, indices, axes triad, view cube, scale bar, and fractional render-box
  wireframe. The render box clips scene geometry in fractional unit-cell coordinates.
- **Bounding constraints**: the viewer never edits geometry or model data. Only project view settings (camera,
  render box, background, per-object styles) can be saved, and read-only projects keep view changes session-local.

## Selection, styles, and settings

- Click an atom, transition/path segment, pair, or cluster node to select its typed tag. Cell-frame guides and
  other unpickable guides are not selectable, and the scene has no separate doping-marker node (open a doping from
  the Doping editor or use its **Open in 3D viewer** action). Unknown tag domains are shown in the inspector
  without navigation. Embedded previews sync clicks to their local rows only and never switch editor tabs; the full
  viewer navigates to the owning editor.
- Project `viewSettings` records camera position/target/up/projection/FOV/clip planes, render box, background, and
  per-object styles (`visible`, `color`, `material`, `quality`, `scale`, `wireframe`, optional `opacity` and
  `roughness`). View-settings writes mark the project dirty but are not undo entries and are preserved across
  model undo/redo; read-only sessions refuse them. Unknown style keys survive round-trip, including non-numeric
  legacy values stored under otherwise known key names.
- The full viewer has a collapsible, resizable settings/legend panel (fractional width with a minimum width and
  pointer/keyboard/resizable splitter). It edits the selected object's visibility, wireframe, color, opacity, and
  roughness, clears all object styles, applies a project background key, selects occupancy and export options, and
  shows the live legend rows. Read-only projects disable view-settings writes.
- App-local **Settings → Viewer** preferences hold quality presets (`low`/`medium`/`high`), embedded-preview
  quality, render stats, axes/view cube, atom/bond/arrow scale, label visibility, lighting preset, colorblind-safe
  palette, default background, and named presets **Structure**, **Transitions**, **Interactions**, and
  **Publication**. These fields are wired into the full viewer, embedded scene quality, and overlay/renderer
  presentation. MSAA/FXAA/SSAO flags are accepted in `mocassin.settings` only for compatibility and are deferred
  (not shown as active controls or applied by either backend). Applying a preset or **Reset viewer defaults**
  changes only app-local presentation fields; project styles and camera are untouched.

## Export and accessibility

- **Export PNG…** uses the **PNG export** width/height controls (1–3840 px, up to 4K) and **Transparent
  background** checkbox, captures the active scene, composes the same rendered overlay path as the live viewport
  (labels, indices, guides, selection, legend), and excludes transient hover/status/focus/banner chrome. PNG
  encoding uses only built-in compression and is deterministic for a fixed software scene/camera.
- **Export summary…** writes deterministic `viewer-scene-summary/1` JSON (camera, render box, categories, counts,
  selection, styles, occupancy/overlay, renderer/fallback).
- Every viewer control is one focus stop with a name, help text, and textual scene summary. Stability, selection,
  filtered/warning state, and synthesis arrows use text/glyph/shape cues in addition to colour; high-contrast and
  colorblind-safe palettes are available. Numeric tables and summaries in embedded editors remain authoritative.

## Embedded previews

The Sites, KMC transition, cluster, stable/unstable energy, and Doping editor cards host compact viewer instances
with independent scene/camera/selection state and no persisted camera. Embedded previews use the app-local
embedded quality setting (changing it refreshes open embedded previews), apply effective project object
styles/background, default to no document chrome and reduced labels, and share the software fallback. Stable and unstable preview cards use a star-sized viewer row so
the viewport has nonzero height. Clicking a preview point/segment/candidate row syncs the corresponding local row;
use **Open in 3D viewer** to open the full viewer with the object selected. If the Doping preview lattice cannot be
built, the card shows default building-block occupancy with an explicit warning.
