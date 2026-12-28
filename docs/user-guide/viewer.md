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
| Windows / Linux | Native Vulkan (`Silk.NET.Vulkan` offscreen targets) | If Vulkan is unavailable or fails, the viewer switches to **2D projection (software fallback)** and shows a diagnostic banner with **Open diagnostics** |
| macOS | **2D projection (software renderer)** | Shown as a normal mode with explanatory help text, not an error; a native Metal renderer is deferred |
| Headless / tests | Deterministic software 2D projection | Used for deterministic camera, picking, export, and embedded-preview tests |

Both renderers use the same scene, camera, CPU ray picking, accessibility summaries, and export path. Hardware
performance (for example 10⁵-atom FPS or 4K readback timing) is not claimed from CI and is validated separately
with a recorded platform run; see the developer platform checklist.

## Camera and interaction

- **Left drag** (past 4 px) orbits; a click without drag picks.
- **Middle/right drag** pans; **mouse wheel** zooms only while over the viewport.
- **Ctrl+click** toggles multi-selection.
- **Arrows** rotate; **+ / -** zoom; **R** resets; **F** frames the selection (or all when nothing is selected);
  **Shift+F** frames all; **Escape** is left to the surrounding window.
- Touch: one-finger drag orbits, two-finger drag pans, pinch zooms. Reduce-motion disables camera animation.
- Shell shortcuts such as **Ctrl+R** (reload), **F5** (build), **F1**, **Alt+Left/Right**, **Ctrl+Tab**, and
  **Ctrl+W** remain owned by the shell while the viewer has focus.

## What the scene shows

- **Cell and sites**: canonical P1 positions are shown as instanced spheres; stable sites are normal spheres and
  unstable sites smaller translucent spheres. Colors follow a deterministic species palette (optionally
  colorblind-safe). Canonical `P` order, site names, positions, and occupancy are available in the inspector and
  accessible summary.
- **Occupancy**: full-viewer v1 uses the derived default building block or a selected job-template/config lattice.
  Result lattices from `.mcs`/`.msr`/`.msl` are not loaded in v1.
- **Transitions**: reference and symmetry-expanded paths (`None`, `Local`, `Full`, `FullWithClip`); dynamic
  linkers use arrowheads and static linkers use thin segments so colour is never the only cue.
- **Pairs and clusters**: pair cylinders split at the midpoint by endpoint species or energy; chiral pairs show an
  explicit marker; clusters show surrounding markers and centre fans/polygons with unresolved/filtered status text.
- **Energy overlay**: apply a parameterization template to color sites/pairs/clusters with a diverging palette,
  zero neutral, and a legend with bounds/units/template or a clear stale/unavailable explanation. Geometry remains
  visible in species colors if overlay values are unavailable.
- **Guides/labels**: optional site labels, indices, axes triad, view cube, scale bar, and fractional render-box
  wireframe. The render box clips scene geometry in fractional unit-cell coordinates.
- **Bounding constraints**: the viewer never edits geometry or model data. Only project view settings (camera,
  render box, background, per-object styles) can be saved, and read-only projects keep view changes session-local.

## Selection, styles, and settings

- Click an atom, path segment, pair, or cluster to select its typed tag. Unknown tag domains are shown in the
  inspector without navigation. Embedded previews sync clicks to their local rows only and never switch editor
  tabs; the full viewer navigates to the owning editor.
- Project `viewSettings` records camera position/target/up/projection/FOV/clip planes, render box, background, and
  per-object styles (`visible`, `color`, `material`, `quality`, `scale`, `wireframe`, optional `opacity` and
  `roughness`). View-settings writes mark the project dirty but are not undo entries and are preserved across
  model undo/redo; read-only sessions refuse them. Unknown style keys survive round-trip.
- The full viewer settings panel edits the selected object's visibility, wireframe, color, opacity, and roughness,
  clears all object styles, and applies a project background key; read-only projects disable these writes.
- App-local **Settings → Viewer** preferences hold quality presets (`low`/`medium`/`high`), embedded-preview
  quality, MSAA/FXAA/optional SSAO, render stats, axes/view cube, atom/bond/arrow scale, label visibility,
  lighting preset, colorblind-safe palette, default background, and named presets **Structure**, **Transitions**,
  **Interactions**, and **Publication**. Applying a preset or **Reset viewer defaults** changes only app-local
  presentation fields; project styles and camera are untouched.

## Export and accessibility

- **Export PNG…** captures the current scene up to 4K, opaque or transparent, using the same overlay path as the
  live viewport (labels, indices, guides, selection, legend); transient hover/status/focus/banner chrome is not
  included. PNG encoding uses only built-in compression and is deterministic for a fixed software scene/camera.
- **Export summary…** writes deterministic `viewer-scene-summary/1` JSON (camera, render box, categories, counts,
  selection, styles, occupancy/overlay, renderer/fallback).
- Every viewer control is one focus stop with a name, help text, and textual scene summary. Stability, selection,
  filtered/warning state, and synthesis arrows use text/glyph/shape cues in addition to colour; high-contrast and
  colorblind-safe palettes are available. Numeric tables and summaries in embedded editors remain authoritative.

## Embedded previews

The Sites, KMC transition, cluster, stable/unstable energy, and Doping editor cards host compact viewer instances
with independent scene/camera/selection state and no persisted camera. Embedded previews default to low quality,
no document chrome, reduced labels, and the shared software fallback. Clicking a preview point/segment/row syncs
the corresponding local row; use **Open in 3D viewer** to open the full viewer with the object selected.
