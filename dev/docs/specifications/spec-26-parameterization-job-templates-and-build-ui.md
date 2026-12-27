# Spec 26 — Parameterization, Job Templates, and Build UI

## Purpose

Close the loop from model to simulation package in the GUI. Users must be able to quantify interactions and
frequencies, define parameter sweeps, preview job counts, build a package, and see exactly what was produced.

## Scope

In scope: the numerical parameterization workspace, job-template editor, build-template selection, package
build/deploy UI, progress and cancellation, result summary, and local/HPC deployment helpers. Out of scope: the
editors that author the underlying model (specs 24–25), solver execution (spec-19), and run monitoring (spec-28).

### Original reference

- **Parameterization templates:** create only when the model validates; duplicate/delete/migrate; editors for
  stable/unstable pair energies, group energies, kinetic rule frequencies, and shared chiral-set editing; a
  migration tool with a report.
- **Job templates:** KMC/MMC collections with name, RNG seed, job multiplier, simulation base, base config,
  per-config overrides, lattice size, doping values, selection optimizers, and instruction string.
- **Build/deploy:** local only; choose model/parameterization/job set build instruction; create or append `.msl`;
  progress bar/status text/per-job counter/error log; metadata table; 99,999-job guard; post-build optimizers; no
  remote deploy.
- `ModelHash` was unusable across runtimes and template compatibility was unreliable. There were no inline
  completeness or quality checks.

## Design

### 1. Parameterization workspace

**Template list**

- Columns: name, model-signature status (current/stale/unknown), created, last modified, completeness, usage.
- Actions: new from model, duplicate, rename, delete (with build usage), rebase, export/import JSON.
- Signature badge:
  - green — matches the current compiled model;
  - amber — stale; click for diff/rebase;
  - red — incompatible or newer format.
- "Compile model" action when the model is not yet compiled.

**Energy editors**

- **Stable/unstable pair energies:**
  - grouped by center/partner site and distance;
  - table of particle permutations with energy in eV;
  - chiral partner indicator and linked editing;
  - filters for unset, non-zero, site, and distance;
  - bulk fill (set all to 0, copy row/column, paste block).
- **Group energies:**
  - grouped by cluster/center;
  - table of occupation states (center plus surrounding particles) with energy;
  - symmetry-equivalent rows shown together;
  - filters and bulk fill.
- **Site energies:**
  - a matrix like spec-25 over the template's own `siteEnergies`, with template-edited/non-zero badges and
    "clear to zero" (no model background or reset-to-model); the editor shares the same template picker and
    create-template host introduced in the contract slice (ADR 0020).
- **Transition rule frequencies:**
  - grouped by transition;
  - columns: rule id, S0/S1/S2, direction, frequency in Hz, flags, dependent count;
  - filters for transition, unset, non-default;
  - bulk fill (all $10^{13}$, scale by factor, copy transition set);
  - distribution summary (min/median/max) and a histogram.

**Completeness/quality panel**

- Counts of sets/rules, unset values, zero energies, frequency range, chiral-linkage status, and signature status.
- Actions: fill unset with defaults, export report, show problems.

**Rebase dialog**

- Shows a diff: unchanged, added, removed, geometry-changed.
- Strategies: keep matching, nearest geometry (with tolerances and per-item confirmation), reset.
- Produces a migration report with every copied/dropped/changed value.
- Nothing is applied until the user confirms.

**Import/export**

- JSON template exchange writes a valid `.mocprj` **project fragment** containing only the selected
  `parameterizations` entries (same project `schemaVersion`, template shape, and model signature) and imports it
  through the normal project validator. It introduces no separate template envelope or version.
- CSV import/export for energies and frequencies uses explicit columns and validation.

### 2. Job template editor

**Collections/configurations tree**

- Left: template → collections → configs. Right: detail form for the selected node.
- Add/remove/duplicate/reorder collections and configs; name editing with uniqueness validation.

**Collection detail**

- Simulation picker (MMC/KMC only).
- Base settings: temperature, MCSP, pre-run (KMC), field, break settings (MMC), time limit, minimum rate, execution
  flags.
- Job count per config, optional RNG seed, duplicate-seed action.
- Selection optimizers: table of site/particle pairs with add/remove; shows removed start options.
- Summary: number of configs, jobs, estimated package size.

**Config detail**

- Override fields (blank inherits) with an "inherited value" hint.
- Lattice size A/B/C with total positions and memory estimate.
- Doping values: table of dopings with fraction in $[0,1]$, requested versus preview applied counts, charge
  balance.
- Doping preview uses the lattice preview service; warnings for unattainable fractions.
- Per-config name and duplicate.

**Job expansion preview**

- Total jobs, per collection/config counts, job-id range, seed fingerprint.
- Warnings for more than 10,000 jobs, large supercells, or impossible dopings.
- "Build this template" shortcut.

### 3. Build template and build UI

**Build template editor**

- Select parameterization and job template; name; default output name.
- Signature check and missing-reference diagnostics.
- Multiple templates per project; mark one as default.

**Build panel**

- Output path (file picker), overwrite/force, compact Zstd, partial job range, parallelism.
- Preflight summary: model signature, parameterization, job template, job count, package-size estimate, warnings.
- Build button with progress:
  - stage list (validate/compile/parameterize/expand/write/verify);
  - progress bar, current job, ETA;
  - cancel button;
  - log pane with timestamps and diagnostics.
- On success:
  - package path, size, job count, duration;
  - open folder, inspect, verify, copy summary;
  - job table (job id, collection/config, kind, temperature, lattice, doping); collected results live in `.msr`,
    not the package.
- On failure:
  - failed stage, diagnostic list, log export;
  - no partial package left.
- Build history per project (last N builds with path/status/time).

**Deploy**

- Local: write to a chosen path, optionally copy job folders/scripts.
- Remote (optional): SSH/SFTP upload and optional submit command; credentials via agent/key, never stored in the
  project. If not implemented in the first release, mark it deferred in the parity matrix.
- HPC helper: generate a SLURM/PBS script and job list next to the package.

### 4. Cross-cutting UX

- All long operations are cancellable and report progress.
- The build panel can stay open while editing; it warns if the model changed since the build started.
- A "model changed" banner marks stale parameterizations and build results.
- Keyboard: F5 build, Shift+F5 cancel, Ctrl+Shift+B build-template picker.
- Problems aggregates model, template, and build diagnostics.
- Notifications report background completion.

## Interfaces and contracts

- Parameterizations are project values with the project schema version and a model-signature binding; no separate
  template envelope exists. Site energies are template-owned values (ADR 0020), not model data.
- Rebase is explicit, diff-driven, and non-destructive until confirmed; it produces a migration report.
- Job templates own collections, configs, overrides, dopings, optimizers, and seeds; the preview reports requested
  and applied counts.
- The build UI calls the same build pipeline as the CLI; package payload hashes must agree for identical inputs even
  if SQLite page layout differs.
- Build output is atomic: failure leaves no partial package.
- Deploy writes only to the chosen destination and never mutates the source package.

## Acceptance criteria

- A parameterization can be created from the ceria model, edited (including template site energies), and applied.
- Stale signatures are visible and rebase produces a report.
- Chiral pair values are edited once through the shared `EnergyId`; independent-value conflicts cannot occur.
- Bulk fill/import/export work and validate.
- A KMC job template with a doping sweep previews correct job counts and charge balance.
- Building from the GUI produces the same model/lattice/job payload hashes as the CLI for the same inputs (SQLite
  page layout may differ).
- Progress, cancel, and error paths behave correctly.
- The build summary matches `mocassin inspect`.
- Undo/redo works across template edits.

## Test strategy

| Test | Assertion |
| --- | --- |
| Build acceptance | A real GUI build produces the same package content as the CLI for sample projects |
| Template create | Sets/rules match the compiled model |
| Signature | Current, stale, and incompatible states |
| Rebase | Diff/report and strategy application |
| Energy editors | Edit, filter, bulk, chiral linkage; site energies edit the template and clear to zero |
| Frequencies | Edit, scale, distribution |
| Job templates | Collections/configs/overrides/optimizers |
| Doping preview | Requested versus applied and charge balance |
| Build | GUI versus CLI model/lattice/job payload hash equality |
| Cancel/error | No partial package |
| Deploy | Local path/scripts; remote only if implemented |

## Dependencies

- Depends on spec-25 for the energy/lattice/simulation model values, spec-24 for the editor framework, and spec-09
  (ADR 0020) for template-owned site energies and the minimal template host.
- Depends on the parameterization, job-template, supercell, and build pipeline libraries.
- Constrains spec-28 (run monitoring consumes built packages/job folders) and spec-31 (release smoke tests build a
  package from the GUI or CLI).
- Uses [`data-contracts.md`](data-contracts.md) for package/job shapes and [`../../../docs/reference/cli.md`](../../../docs/reference/cli.md)
  for CLI parity.
- Open question: remote deploy is optional and may remain deferred; local build and deploy are required.

## Risks

| Risk | Mitigation |
| --- | --- |
| Huge energy tables in the UI | Virtualized grids, filters, paging |
| Rebase data loss | Explicit diff/report and confirmation |
| GUI/CLI drift | Both call the same build pipeline; payload-hash acceptance |
| Long builds blocking the UI | Async pipeline, progress, cancellation |
| Remote deploy security | Agent/key auth, no stored secrets, opt-in |
| Stale template applied silently | Signature badge, preflight, and model-changed banner |


## Implementation status (26A)

26A is implemented as the `parameterization.workspace` master-detail document. The template list has Name,
Signature, Created, Modified (session), Completeness, and Usage columns with absent-last sorting, hidden-id search,
tone badges, multi-select, and the shared Add/Remove/Duplicate action row. The detail provides the overview/name
form, explicit **Compile model**/Cancel with a model-only snapshot (parameterizations, job templates, and build
templates withheld), signature classification `Incompatible` → `Unknown` → `Stale`/`Current`, model-change
invalidation, stale diff banner, and lifecycle Add from model, Duplicate, Rename, and final-candidate batch Delete
through `ProjectEditor.RemoveParameterizationTemplates`. Structural project validation gates mutations while Delete
remains the recovery path; build-template-referenced templates name the blocker and explain the 26C boundary.

The workspace hosts the site-energy section (replacing the standalone `parameterization.siteEnergies` document,
descriptor, factory, picker, and create-template host), stable/unstable pair editors, group-energy editor, and
kinetic transition-rule frequency editor with filtering, bulk operations, chiral shared-`EnergyId` editing,
explicit-column CSV exchange, paging, and distribution/histogram. The completeness/quality panel, Markdown report
export, fill-unset-with-defaults, merged Problems/navigation, rebase dialog with keep-matching/nearest/reset
strategies and per-item nearest confirmation, JSON `.mocprj` fragment exchange, injected effective
`ProjectStoreOptions.MaxDocumentBytes` preflight/cache, and `ProjectStore` save/autosave cap enforcement are
implemented. Add's compile/create, Duplicate, Import JSON, Rebase confirm, bulk/paste/CSV applies, and Fill unset
defaults run off the UI thread with busy/cancel state (Fill unset defaults covers both token-aware materialization and exact preflight); the empty/no-selection workspace exposes a reachable
**Compile model** action, the quality panel renders code/severity/message/path, the report includes signature status,
compiled signature, kinetic histogram, and diff summary, and the production factory wires **Open Problems** to the
shared Problems channel. Job templates (26B), build/deploy UI (26C), and later slices remain unimplemented.
