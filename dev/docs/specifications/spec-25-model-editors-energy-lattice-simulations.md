# Spec 25 — Energy, Lattice, and Simulation Editors

## Purpose

Complete the model-authoring GUI. These editors deal with the most expensive and least intuitive parts of the
model, so they must show costs, geometric relationships, and the effect of changes before the user commits.

## Scope

In scope: editors for stable and unstable interaction environments, clusters, site energies (template-owned values,
including the slice-1 minimal parameterization template picker and create-template host), the default building
block, occupation exchanges, dopings and their preview, and MMC/KMC simulations with cost previews and live
validation. Out of scope: the full parameterization workspace and template editors (pair/group/frequency editors,
template list/lifecycle/rebase/import, spec-26), job templates, and build UI (spec-26); 3D rendering (spec-27); and
solver execution (spec-19).

### Original reference

- **Energy:** stable environment cutoff plus hollow-sphere filters; per-unstable-site environment (cutoff plus
  filters); group interactions (center plus absolute geometry); site defect energies (particle × site × energy)
  with a force-refresh action.
- **Lattice:** read-only default building block; dopings (dopable/dopant/site); doping applications (primary and
  counter doping, building block, priority, `UseCounterDoping`); building-block viewer.
- **Simulations:** MMC/KMC WPF grids; transition assignment through selection dialogs; parameter editors for
  temperature, MCSP, block count, time limit, and job count. KMC adds pre-run, normalization, and field; MMC adds
  break tolerance, sample length, sample interval, and result sample.
- Validation was separate; there was no cost preview and no inline explanation.

## Design

All list/table surfaces use the master-detail framework of spec-24A; single-object editors (the stable
environment and the site-energy matrix) may use the form document shape. The site-energy matrix is the dedicated
matrix control, not a general table. No Avalonia `DataGrid`, `TreeDataGrid` Pro, or third-party grid is introduced.

### 1. Energy editor

**Stable environment**

- Cutoff field in Å with a live "neighbor shells" summary: image count, unique pairs, estimated table size.
- Filter table: start/end radius, site A/B, enabled flag, remove/duplicate. The horizontal Add/Remove/Duplicate
  action row sits directly above the column header and list. A same-site (A–A) filter is allowed.
- An embedded reusable viewer shows the cutoff shell and filter points; selecting a filter highlights the affected site pair.
- A large cutoff is not flagged merely for exceeding half the cell; the sampling-count guard reports the actual
  position count.

**Unstable environments**

- List of unstable sites; each expands to its own cutoff/filter editor.
- "Inherit stable cutoff" toggle and "copy from another unstable site" action.
- Show which unstable-stable pairs will be sampled and their count.

**Clusters**

- List of clusters with center site, offset count, and permutation estimate.
- Cluster geometry editor:
  - add/remove offsets;
  - enter raw fractional offsets directly; the resolved site is inferred and displayed (the model stores offsets
    only, and there is no per-offset site field);
  - show center and surrounding points in an embedded reusable viewer preview;
  - distance and range indicators;
  - raw duplicate and centre-equivalent warnings (periodic images are distinct raw positions);
- Permutation preview: raw count, unique count, table size, and "too large" warnings with suggestions (fewer
  offsets, smaller particle sets).
- Cluster identity/name and usage in parameterization templates.

**Site energies**

- Site energies are template-owned parameterization values (ADR 0020), not model data. The matrix editor
  operates on the selected parameterization template's `siteEnergies`; in spec-26 slice 26A it is hosted in the
  **Parameterization templates** workspace template detail, which provides the template list and Add/create host.
  The standalone site-energy form, picker, and create action are removed; a project with no template shows the
  workspace empty state.
- Matrix editor: rows are sites, columns are particles (only valid combinations), cells are eV. The matrix,
  CSV/TSV, and undo behavior are unchanged, but every commit updates the selected template in one undo entry;
  clearing an entry sets it to the sparse default `0 eV` (there is no "reset to model").
- Bulk actions: set row/column to 0, copy/paste a rectangular block, import/export a full-snapshot CSV of the
  selected template's site energies.
- Highlight non-zero values and unstable-site barrier values.
- Inline validation for range (`PRM004`), duplicate keys (`PRM014`), and unknown/forbidden targets (`PRM008`);
  a project with no template cannot edit model site energies because none exist. Read-only sessions allow export
  and disable template creation/editing.

**Cost preview**

- A panel summarizes P1 positions, pair images, unique pairs, clusters, unique permutations, estimated rule count,
  and memory.
- Updates are debounced and cancellable.
- A "compile preview" button opens the compiled model summary from spec-08.

### 2. Lattice editor

**Default building block**

- Read-only table of stable sites with the first particle of their set, and unstable sites with void.
- Explanation of the implicit default and how dopings modify it.
- Links to the particle-set editor.

**Occupation exchanges**

- Table: name, site, source particle, target particle, charge delta, usage.
- Add/edit/remove through the shared list action row; the site/source/target drop-downs are filtered to the
  site's set and shown directly without search boxes.
- Inline warnings for source == target, source not the default, or charged vacancy.

**Dopings**

- Ordered list with the shared Add/Remove/Duplicate action row plus visible Move up/Move down buttons under the
  table; priority is explicit and unique.
- A new doping defaults to charge compensation checked with the first compatible opposing dependent exchange when
  one exists; when no compatible pair exists it is created as a valid uncompensated doping. Duplicate copies the
  source doping's values.
- Detail form: name, priority; primary exchange; dependent exchange and charge-compensation toggle; charge-delta
  summary and required ratio; usage in job templates. The exchange drop-downs are shown directly without search
  boxes.
- A "doping sequence" visual in the lower auxiliary results column shows order and cumulative effect on
  occupations.
- Delete shows dependents.

**Doping preview**

- The lower auxiliary region is two equal columns: preview controls on the left (source template, supercell
  A/B/C, one fraction per doping, action buttons/status, and the job-count simulation selector) and preview output
  on the right (sequence, diagnostics, applications, remaining populations, charge/neutrality, job-count results
  and diagnostics). Left controls wrap and stay inside the column at narrow editor widths; the applications table
  scrolls horizontally inside the right column, and the sequence header and job-count groups wrap without clipping.
- Inputs: supercell A/B/C and doping fractions (defaults from the selected job template or 10×10×10).
- Outputs:
  - requested versus applied counts;
  - dependent counts;
  - remaining particles per site;
  - total charge before/after and neutrality;
  - warnings for unattainable fractions.
- The results column includes a compact embedded `ViewerControl` fed by `LatticePreviewSceneSource` over the
  shared deterministic preview-lattice occupancy; failure shows the default building-block occupancy warning and
  numeric counts/charge/populations remain authoritative. No result-lattice loading is in v1.
- The preview calls `ILatticePreviewService.TryCreatePreview` with the current project and compiled model; the same
  service and supercell generator produce the build's `DopingReport`, so the editor cannot diverge from the build.
  A failed preview shows diagnostics and no partial result.
- The editor caches the last compiled model keyed by project model/document hash. A model edit marks it stale and
  clears the preview; the preview button recompiles through the shared compiler with debounce/cancellation, or
  stays disabled with a "compile to preview" action. The preview service itself never compiles.
- The job-count summary uses `JobCountPreview`; it does not recompute effective counts or pass a separate override.

### 3. Simulation editor

**List and detail**

- Table: name, kind, temperature, MCSP, transitions, job count, status/usage.
- Add KMC/MMC, duplicate, delete with dependent job templates.
- Kind is immutable after creation (delete/recreate with a warning).

**Common settings**

- Temperature (K), target MCSP, write-out count, time limit, minimum success rate, job count, optional RNG seed,
  execution flags, and instruction (advanced/extension).
- Numeric expressions and unit labels.
- A defaults command restores documented defaults.

**KMC settings**

- Pre-run MCSP, normalization energy (auto/fixed), max attempt frequency, electric field modulus and direction
  (fractional vector or crystal-direction presets).
- Field preview: normalized Cartesian direction and magnitude.
- Warn when the field is zero but the modulus is non-zero.

**MMC settings**

- Break tolerance, sample length, sample interval, result sample MCSP.
- Explanation of equilibrium detection and how to disable it (tolerance 0).

**Transition assignment**

- Dual-list or checkbox table of available transitions of the matching kind.
- Shows mechanism, path length, expected rules, and usage.
- Select all/none and search.
- Validation: no transitions, mixed kind (not possible in a filtered list), missing mobile species.

**Simulation preview**

- Estimated total jobs (with template overrides), runtime hint, and memory estimate.
- "Create job template from this simulation" shortcut.

### 4. Cross-editor behavior

- All editors use the shared list/detail framework, undo/redo, and the single edit coordinator.
- Changing a site/particle transition invalidates dependent editors; show a banner and refresh.
- Cost previews are shared with the compiler and job builder.
- Validation errors are inline and in Problems.
- The inspector shows summary/statistics for the selected object.
- "Show in 3D" actions open the viewer with the object highlighted (spec-27).

## Interfaces and contracts

- Each editor is a master-detail **or form** document over the spec-24A framework and the spec-23B edit
  coordinator. List/table surfaces use master-detail; the stable environment remains a form document. In 26A the
  site-energy matrix is hosted inside the parameterization workspace template detail rather than a standalone form.
- Energy tables are matrices or virtualized tables; the site-energy matrix uses the shared matrix control and edits
  a selected parameterization template rather than the model.
- Site-energy diagnostics/navigation use the template path
  `parameterization/{templateId}/siteEnergies/{siteId}/{particleId}/energyEv`; Problems navigation opens the
  workspace template's Site energies section, selects the site/particle, and focuses the cell. The retired model
  `siteEnergySet`/`siteEnergyEntry` domains are no longer emitted.
- Doping preview uses the same lattice preview service and supercell generator as the build; the UI never
  recomputes counts.
- Simulation edits are typed model operations; kind is immutable after creation.
- Cost previews are advisory and cancellable; they never change the project.
- The Problems channel receives model diagnostics filtered by domain; inline entries navigate to the owning field.

## Acceptance criteria

- A user can define the ceria stable environment, migration-edge cluster, and template site energies in the GUI.
- Filters are editable as a table and reflected in the radial diagram.
- Cluster geometry shows offsets and rejects rings/duplicates inline.
- Site energies support bulk edit and CSV import/export against the selected parameterization template in the
  workspace; a project with no template shows the workspace empty state with Add available, and read-only/no-template
  editing is disabled.
- The cost preview matches the compiler counts for the ceria sample.
- A ceria reduction doping can be defined and previewed for charge neutrality.
- KMC/MMC simulations can be created with all settings and transitions.
- Zero-field/modulus mismatch and missing transitions are caught inline.
- Undo/redo works across all edits.

## Implementation status (25A3, 25B1, 25B2, and 25C)

25A1, 25A2, and 25A3 are implemented. 25A is complete: the stable/unstable environments, clusters, and the
site-energy form with the shared editable matrix control, 50-site paging/filters, row/column zero, TSV paste,
full-snapshot CSV import/export, non-zero/unstable-barrier highlighting, validation, the invalid-entries card,
the explicit remove-all repair, descriptor/navigation/Problems focus, `ModelUsageIndex` template usage, and
inspector statistics. The 25A3 acceptance is `SiteEnergyEditorAcceptanceTests` on the ceria sample. Under ADR 0020
(slice 1) the site-energy form targets the selected parameterization template's `siteEnergies` instead of the
model; it uses `PRM004`/`PRM014`/`PRM008` validation, drops the retired duplicate-set/void-set rows, and adds the
minimal template picker/create host. Spec-26 slice 26A subsequently hosts the site-energy section in the
**Parameterization templates** workspace and removes the standalone site-energy document and picker host.

25B1 is implemented: the read-only **Default building block** master-detail document (derived rows, read-only
detail, particle-set/site links, `AllLattice` root) and the editable **Occupation exchanges** master-detail
document (stable-site/source/target raw-id pickers filtered to the site's set, derived charge delta, usage,
inline `LAT001`–`LAT005`/`LAT011`, source-not-default and charged-vacancy advisories, duplicate/new identity,
blocked dependent delete, undo/redo, read-only). The exchange evidence is
`LatticeEditorAcceptanceTests.CeriaReductionExchangesCanBeAuthoredInspectedAndUndone`; the
`LatticeDiagnosticEvidenceTests` cover the loaded `LAT` evidence.

25B2 is implemented: the **Dopings** master-detail document with a priority-ordered unsortable list, shared
Add/Remove/Duplicate plus Move up/Move down reorder actions, name/priority/primary/dependent/compensation detail,
derived charge deltas and required ratio, the read-only sequence visual, job-template usage, and delete blocked
by a job template (named, with Core `JOB006` agreeing). A resizable auxiliary region below the master-detail
editor hosts the read-only sequence and the preview: the two star rows default to 50/50 behind a 5 px focusable
horizontal splitter whose realized master/auxiliary gap is the 5 px track, the row definitions carry 180 px
editor and 140 px auxiliary minima, and the auxiliary content scrolls with the standard right gutter. The
preview is two equal responsive columns (controls left, outputs right), covers supercell A/B/C and per-doping
fractions with template defaults, explicit **Compile to preview** over the shared validation/compiler,
debounced previews over the shared `ILatticePreviewService`, requested/applied/dependent counts, remaining
populations, charge before/after and neutrality, service warnings, failed-preview diagnostics with no partial
result, model-hash staleness, and the simulation-scoped `JobCountPreview`. New dopings default to compatible
compensation when an opposing exchange exists and fall back to a valid uncompensated doping otherwise. The
filter list action row sits above its header/list, the validation console shares the flexible Message/Path
column policy with aligned header/row insets, and the unstable radial-shell heading sits above its diagram. The app-local `IProjectModelHasher` keeps `ProjectHasher` out of
`Mocassin.App.ViewModels`. Evidence: `DopingPreviewAcceptanceTests` (ceria reduction at 10×10×10 and 1 % Ce, plus
the reduced-applied shared-generator case), `DopingEditorTests`, `DopingEditorGuardTests`,
`DopingDiagnosticEvidenceTests`, `DopingPreviewTests`, `DopingUndoTests`, `DopingReadOnlyTests`,
`DopingEditorRefreshTests`, `DopingUsageIndexTests`, `DopingNavigationTests`, `DopingAccessibilityTests`,
`DopingLayoutTests`, and `LatticePreviewHostTests`. 25B is complete.

25C is implemented as one change with two ordered slices. 25C1 adds the `model.simulations` master-detail document
(`AllSimulations` descriptor set, `Simulations` explorer root, `model.open.simulation` command), the uncommitted new
KMC/MMC form with immutable kind after creation, common/KMC/MMC settings with numeric expressions, units, defaults,
execution flags, instruction, canonicalization (`Fixed 0` normalization and empty optional fields canonicalize to
`null`), local validation with Core agreement, kind immutability, duplicate, blocked deletion by dependent job
templates, usage edges (transition ← simulation, simulation ← job template), inspector, read-only/undo/redo, and
`SIM039` project-level navigation from Problems through a dedicated `model`-domain provider. It also adds the
app-local `ISimulationDependencyHasher`/`SimulationDependencyHasher` seam (no Core hashing token in view models), the
additive `ProjectEditor.AddJobTemplate` operation with the refreshed ApiCompat baseline, and the `simulations` icon.
25C2 adds the kind-filtered transition checkbox assignment with mechanism/path length/expected rules/usage, search
above 10 matching transitions, explicit loaded-invalid repair and duplicate-toggle semantics, select all/none, and
the simulation preview over the shared compile/job-count/statistics services (`ISimulationPreviewSource`,
`LatticePreviewHost`, `ModelStatisticsService`), including staleness/cancellation, the advisory MCSP-load runtime
hint, the shared energy-table memory estimate, and the create-job-template shortcut. Spec-26 slice 26B now wires
the shortcut to request navigation to the new job-template document through the shared `RequestNavigation`/
`NavigationRequested` shell seam and removes the earlier post-save editing/removal limitation. The cross-editor dependency banner refreshes transition rows and marks the preview stale.
Evidence: `SimulationFormTests`, `SimulationEditorGuardTests`, `SimulationTransitionAssignmentTests`,
`SimulationPreviewTests`, `SimulationEditorTests`, `SimulationUndoTests`, `SimulationReadOnlyTests`,
`SimulationEditorRefreshTests`, `SimulationDependencyHasherTests`, `SimulationUsageIndexTests`,
`SimulationNavigationTests`, `SimulationAccessibilityTests`, `SimulationLayoutTests`,
`SimulationDiagnosticEvidenceTests`, `SimulationAcceptanceTests`, `ProjectEditorJobTemplateTests`, and
`AppBoundaryTests.TheViewModelSourcesDoNotHashProjects`. Spec 25 is complete; the 25A test-strategy table is
unchanged by this status note.

## Test strategy

| Test | Assertion |
| --- | --- |
| Preview acceptance | Preview counts match the real compiler on sample projects |
| Environments | Cutoff/filter edits, validation, preview counts |
| Filters | Add/remove/duplicate and radial-diagram data |
| Clusters | Offset add/remove/pick, ring/duplicate rejection |
| Site energies | Matrix edit, bulk fill, CSV against the selected template; no-template/create-template state; undo |
| Cost preview | Matches compiler for samples |
| Exchanges | Source/target constraints and usage |
| Dopings | Priority reorder, compensation ratio, preview |
| Simulations | Common/KMC/MMC forms, defaults, validation |
| Transitions | Assignment, kind filtering, empty error |
| Undo/redo | All operations |

## Dependencies

- Depends on spec-24A for the editor framework, specs 05–06 for the energy/lattice/simulation models, and spec-09
  (ADR 0020) for template-owned site energies.
- Uses the compiler, lattice preview service, and job-count preview from the build pipeline.
- Constrains spec-26 (parameterization/job templates/build), spec-27 (3D), and spec-28 (run monitoring).
- The embedded cluster/radial-shell viewers are read-only reusable instances; the numeric offset/filter tables
  remain authoritative.

## Risks

| Risk | Mitigation |
| --- | --- |
| Cost preview expensive | Debounce, cancel, reuse compiled caches |
| Cluster geometry hard to visualize | Embedded viewer preview plus numeric table; the table is authoritative |
| Doping preview diverges from build | Shared supercell generator and preview service |
| Simulation settings overwhelming | Grouped sections, defaults, explanations |
| Invalid states via cascades | Dependency checks and banners |
| Large energy tables | Virtualization, filters, and paging |
