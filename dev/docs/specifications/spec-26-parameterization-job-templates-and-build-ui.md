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
  - stable pair tables are symmetric under particle exchange and edited once through the shared `EnergyId`;
    reciprocal chiral partners keep their explicit indicator/link and shared value; unstable–stable tables are
    ordered;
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
  - columns: rule id, S0/S1/S2, representative direction (display only), frequency in Hz, flags (inverse/shared),
    dependent count (additional materialized directions sharing this abstract rule);
  - filters for transition, unset, non-default;
  - bulk fill (all $10^{13}$, scale by factor, copy transition set);
  - distribution summary (min/median/max) and a histogram.

**Completeness/quality panel**

- Counts of sets/rules, unset values, zero energies, frequency range, symmetric/chiral-linkage status and mirrored
  pair conflicts, and signature status.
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
- Stable pair values (chiral or achiral) are edited once through the shared `EnergyId`; mirrored values share one
  normalized entry, conflicting duplicates are reported, and reciprocal chiral links remain explicit.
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
| Energy editors | Edit, filter, bulk, stable symmetric/chiral linkage; site energies edit the template and clear to zero |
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
remains the recovery path; build-template-referenced templates name the blocker and point to editing or unlinking
the build template in the 26C Build workspace.

The workspace hosts the site-energy section (replacing the standalone `parameterization.siteEnergies` document,
descriptor, factory, picker, and create-template host), stable/unstable pair editors, group-energy editor, and
kinetic transition-rule frequency editor with filtering, bulk operations, stable symmetric/chiral shared-`EnergyId` editing,
explicit-column CSV exchange, paging, and distribution/histogram. The completeness/quality panel, Markdown report
export, fill-unset-with-defaults, merged Problems/navigation, rebase dialog with keep-matching/nearest/reset
strategies and per-item nearest confirmation, JSON `.mocprj` fragment exchange, injected effective
`ProjectStoreOptions.MaxDocumentBytes` preflight/cache, and `ProjectStore` save/autosave cap enforcement are
implemented. Add's compile/create, Duplicate, Import JSON, Rebase confirm, bulk/paste/CSV applies, and Fill unset
defaults run off the UI thread with busy/cancel state (Fill unset defaults covers both token-aware materialization and exact preflight); the empty/no-selection workspace exposes a reachable
**Compile model** action, the quality panel renders code/severity/message/path, the report includes signature status,
compiled signature, kinetic histogram, and diff summary, and the production factory wires **Open Problems** to the
shared Problems channel. Job templates and the build/deploy UI are implemented in 26B/26C; later slices remain
unimplemented.

## Implementation status (26B)

26B is implemented as the `model.jobTemplates` master-detail/tree document over the existing job-template model
and shared Packages expansion/preview services. The virtualized flat tree-list shows templates → collections →
configurations with depth/parent/expanded accessible state, the contextual Add/Remove/Duplicate/Move up/Move down
row plus New template, and the template/collection/configuration detail forms with staged Apply/Revert. Collection
and configuration forms cover simulation selection (KMC/MMC), base settings and overrides with inherited hints,
explicit-zero/`Flags.None` preservation, read-only extensions with clear repair, job count, optional seed with the
copy/pin Duplicate seed action, selection optimizers with removed-start effects, lattice A/B/C positions and
advisory energy-table memory, priority-ordered dopings with requested/applied/charge preview, and summary. An
explicit compile session provides the job-expansion preview (total/per-config counts, job-id range, seed
fingerprint, optimizer/dual-DOF effects, warnings, advisory package-size estimate) and the config lattice/doping
preview over the shared `JobTemplateWorkspaceService`, with owner-tagged per-config diagnostic remapping,
model-only compile snapshot isolation, debouncing/cancellation, and staleness. Loaded invalid job templates use an
explicit atomic recovery session (staged multi-node/multi-template repairs and batch removals committed through
`ProjectEditor.RecoverJobTemplates`/`RemoveJobTemplates` final-candidate validation); build-template-referenced
invalid templates are repairable but delete-blocked, and unrelated structural errors remain blocked and named.
The 25C create-job-template shortcut now navigates to the new template through the shared
`RequestNavigation`/`NavigationRequested` seam and removes the previous post-save limitation. 26B supplied the
visible-disabled **Build this template** seam behind `IBuildTemplateShortcut`; 26C registers the real shortcut so
the action is enabled after a successful preview and opens the Build workspace. No project schema, new diagnostic
code, CLI output contract, package, solver, or dependency change was introduced; the `BuildPreview` additive
`FirstJobId`/`LastJobId`/`SeedFingerprint` properties are not emitted by the CLI report.

The 26B contract fixes these implementation details:

- **Preview gate and diagnostic ownership:** the isolated structural preview gate filters by `jobTemplate`/
  `jobCollection`/`jobConfig` path domain and selected-template owner. It keeps `PROJ020` empty template name and
  owner-owned `JOB` diagnostics but excludes project-domain template-cap `JOB020` (`project/{id}/jobTemplates`) and
  `jobTemplate/Guid.Empty` null-element/duplicate project diagnostics; those remain in the shared Problems channel
  and do not pass the preview gate. Expansion diagnostics without a selected-template owner (`PROJ020` invalid
  master seed at `project/{id}/masterSeed` and any `JOB015` at `simulation/{id}/settings`) are retained with their
  original paths rather than dropped. Compiled diagnostics stay in the editor preview/inline; structural
  diagnostics stay in shared Problems.
- **Recovery argument contract:** `RemoveJobTemplates` throws `ArgumentException` for a default/empty or duplicate
  array and returns `Unknown`/`PROJ010` for any missing ID without mutation. `RecoverJobTemplates` treats
  default/empty updates and removals as empty, requires at least one update or removal (throwing `ArgumentException`
  when both are empty, or when updated templates contain null/duplicate IDs or removals contain duplicate IDs),
  rejects overlapping update/removal IDs without mutation, and applies only when the final candidate has no error
  diagnostics in one undo entry.
- **Recovery identity blockers:** duplicate job-template identifiers (`PROJ003`) and null job-template array
  elements are not job-template repair targets and no identifier is rewritten. The editor enters recovery mode
  view-only for these diagnostics (staging, Add/Remove/Duplicate/Move, form Apply, and Apply recovery are disabled
  with the blocker named), and repair happens in the project JSON.
- **Recovery overlay vs external change:** a foreign edit, undo/redo, document replacement/reload, or validation
  change while a recovery overlay is staged discards the overlay and shows a message; the editor rebuilds from the
  new project and re-enters recovery if structural job-template errors remain. In recovery mode compile/preview are
  disabled with "Apply recovery to preview."; adding a missing collection or configuration and collection/config
  duplicate/move are supported as staged repairs. New whole-template add/duplicate remains disabled.
- **Unrelated-error honesty:** Core validates the whole project, so while any structural error remains no edit
  commits in any editor (job-template or owning domain). The banner names the blocker domain/code and states this
  combined-state limitation; 26B adds no cross-domain recovery and does not imply the owning editor can commit a
  repair while job-template errors remain.
- **Config position/statistics seam:** `LatticePreviewCompilation.PositionCount` exposes the compiled P1 position
  count; `IJobTemplatePreviewSource.ResolvePositionCount` and `TryCreateStatistics` (`ModelStatisticsService`) feed
  the config form so the view model computes no energy-table memory formula. The label is **Estimated energy-table
  memory (advisory)**.
- **Seed fingerprint:** the fingerprint is SHA-256 over the count and the ordered derived 32-byte job seeds in
  ascending job-id order; it changes with seed text, collection order/index, duplicate/config index sequence, and
  count, while a configuration reorder that preserves the same derived seed sequence by job id leaves the
  fingerprint unchanged (counts/ranges still show the reorder).
- **MMC optimizers:** a collection bound to an MMC simulation shows "MMC ignores selection optimizers; loaded rows
  remain visible and removable." and disables optimizer Add; loaded rows remain removable. The editor uses
  `NestedEditorScope` around the optimizer and doping lists.
- **Extension repair:** both collection base settings and configuration overrides show a read-only extension
  summary (including explicit empty lists, null entries, and invalid entries) with inline `JOB018` diagnostics and
  a staged **Clear extensions** action that nulls that layer's extensions; invalid extension layers cannot be
  applied/committed and the repair commits with one undo when the final candidate validates.
- **26C shortcut seam:** `JobTemplateExpansionPreviewViewModel.BuildTemplateAsync` invokes
  `IBuildTemplateShortcut.RequestAsync(selectedTemplateId)` after a successful preview when the registered shortcut
  is available; the 26B `UnavailableBuildTemplateShortcut` remains visible-disabled with the 26C explanation and
  makes no mutation. A registered 26C implementation therefore receives the selected template id without editing
  the 26B editor.
- **Recovery null preservation:** `ProjectEditor.RecoverJobTemplates` preserves untouched null template elements
  and other untouched entries in order; a null-element `PROJ002` error is not silently removed and still rejects
  the recovery candidate unless an explicit supported operation addressed it.
- **Focus, keyboard, and debounce:** job-template document/detail views subscribe to `FocusRequested` and deliver
  focus to the mapped named/tagged control or first actionable detail field; tree/row Enter focuses the detail,
  plain Enter in the multiline Instruction inserts a newline without submitting, and `Ctrl+Enter` applies the
  active form. Committed-template previews are debounced through `PreviewScheduler` (~250 ms) with key/version and
  cancellation checks; explicit compile previews remain immediate. Recovery mode blocks config preview; `SetStale`
  clears preview values, diagnostics, and failure flags.
- **Completed UI details:** expansion preview rows show optimizer site/particle/target/removed-start/dual-DOF state
  and doping names/priorities, diagnostics navigate to their owning paths, template-root collection summary rows show name, simulation kind/name, config count, effective jobs, optimizer count, seed source, and status and select their collection, the toolbar shows total jobs/range/short fingerprint/pending-apply, empty/no-selection states are
  bound, incompatible-config rows show offending fields with an Open config action, config dopings show charge/
  neutrality contribution, config preview has Compile/Cancel, positions/memory come from the shared statistics
  result, template/collection/config forms place Apply/Revert top and bottom, config-settings mismatch blocks Apply until explicit clear, new
  forms close on Revert, recovery disables New template/Duplicate command states, and the tree is one tab stop with
  non-tab-stop toggle buttons and row-level accessible names/help.


## Implementation status (26C)

26C is implemented as the `build.workspace` master-detail document over the existing build-template record and
shared Steps 10–12 pipeline, compiler, parameterization, expansion, writer, inspector, verifier, and preview
services. The left table lists **Name**, **Default**, **Job template**, **Parameterization**, **Output name**,
**Signature**, and **Status** with Add/Remove/Duplicate (Remove uses the shared pending-removal card); the right
card has **Build template**, **Build**, and **Deploy and history** sections. Section views are directly composed
with explicit workspace-relative DataContext bindings, so only the document pair is resolved by `ViewLocator`.
Build-template Add/Duplicate/Update/Remove and final-candidate recovery use additive Core
`ProjectEditor.AddBuildTemplate`/`UpdateBuildTemplate`/`RemoveBuildTemplate`/`RemoveBuildTemplates`/
`RecoverBuildTemplates`, with existing `PROJ020`/`PROJ010`/`PROJ011`/`PROJ003`/`PROJ002` diagnostics, one undo per
commit, null-element preservation, whole-template Add/Duplicate disabled in recovery, and identity blockers
view-only. Output-name stems match `BuildPathResolver`; missing references link to the owning editors. **Compile
model**/`Cancel` runs the model-only 26B compile; the Signature column/card classifies Current/Stale/Incompatible/
Unknown and invalidates on model change; saves keep it.

The owner-approved GUI-only advisory package-size estimate uses 26B's `JobTemplateWorkspaceService.
EstimatePackageBytes(BuildPreview)` in the preflight card with the exact 26B label; it is a `long`, uncompressed
upper bound, not persisted, hashed, reported, or part of the CLI `build-v1` or `data-contracts.md`. Preflight uses
the shared preview pipeline (`TargetPath = null`, `Preview = true`), displays the resolver-computed effective target
path, and offers auto-refresh/debounce, explicit Refresh, cancellation/version guards, stale-on-edit, and saved-keeps-
current. Build options are output path + Browse, overwrite, compact Zstd, job range, and parallelism (1..256); the
shared `BuildTargetValidator` applies the CLI's four target rules and a named CLI/GUI parity test covers drift.

The Build panel runs the additive in-memory `IBuildPipeline.BuildProjectAsync`/`BuildProjectToCompletionAsync`
entry against the current project snapshot (no file load, save, undo/dirty change), maps events monotonically to the
six UI stages Validate/Compile/Parameterize/Expand/Write/Verify with deferred completion, and composes
post-publication verification as Verify. Verify remains Pending for failed/pre-publication-cancelled runs, Skipped
after publication when verification never starts, and Cancelled only when a started verification is interrupted;
history verification stays `skipped`. Progress/current job/display-only ETA, a bounded 5,000-entry timestamped log
with UTF-8 export, cancellation before/after publication, and the exhaustive failure map are implemented. The result
card shows package path/size/job counts/duration/selection/verification/checks/diagnostics, with Open folder,
Inspect, Verify, Copy summary, and Export log; the summary matches `mocassin inspect`. The paged job table reads via
the additive Results `IMslPackageJobReader`/`MslPackageJobReader` (200-row pages, ordered by job ID, partial gaps
kept, read-only) and states that collected results live in `.msr`, not the package. No per-job rows are created for
preflight; `JOB019` remains enforced by validation/build.

Additive Packages APIs: `IBuildPipeline` in-memory methods; `BuildTargetValidator`/`BuildTargetCheckResult`; and
`Mocassin.Packages.Build.Deploy` with `PackageDeploymentService`, request/result/validation records,
`HpcScriptGenerator`, `HpcScriptRequest`/`HpcScriptResult`/`HpcScriptKind`. Local deploy copies the package with
staged copy, source hash/size verification, atomic rename, overwrite applying to package and helpers, bare
file-name/containment/symlink rejection, canonical source/destination collision checks (including symlinked
directory aliases), and source preservation; it writes no per-job folders/shard copies per ADR 0019. Optional SLURM/PBS scripts and the sibling `<stem>.jobs.txt` are shell-safe single-quoted scripts with raw
array/id validation, no `module`/`eval`/`--seed`, solver exit-code preservation, and `jobs/` connected to
`--io-root` when created (scheduler defaults otherwise). Remote SSH/SFTP deploy and remote submission remain
deferred; `tools/hpc` is unchanged.

The additive app-local `mocassin.settings` `build` block stores up to 50 project entries (canonical ascending
`projectId`, oldest `lastUsedUtc` pruned) with at most 20 newest-first history entries per project, exact
`yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'` timestamps, `succeeded`/`failed`/`cancelled`/`verificationFailed` outcomes, and
`passed`/`failed`/`skipped` verification. `ISettingsService.MutateAsync` shares one write gate with the other
writers; `BuildSettingsService`/the history view model use it. Default-marker persistence is asynchronous through
an ordered background chain and never blocks the UI thread; errors are marshalled back to the UI dispatcher. The
default marker is set explicitly or when the first template is created, cleared/ignored when the template
disappears, and never restored by undo. History is keyed by project identity, not portable across machines/clones,
shows missing packages honestly, and a settings write failure is non-fatal; closing or replacing the workspace
while cancelling still records the cancelled terminal entry. The additive stable-settings rules are normative in `spec-23a` §6.1 and
`docs/reference/file-layout.md`.

Problems adds the `build` source with one latest diagnostic set per project (later preflight/build replaces that
project's set, switching projects changes display only, closing/replacing the workspace clears only that project);
`BuildDiagnosticsService` implements it. Diagnostics navigate through `buildTemplate` to the Build workspace and
existing providers for job-template/parameterization/model routes. Completion uses the existing passive
notification service naming project and package. Commands and gestures are `build.run`/`F5`, `build.cancel`/
`Shift+F5`, `build.pickTemplate`/`Ctrl+Shift+B`, and `project.reload` moved to `Ctrl+R`; the real
`BuildTemplateShortcut` selects a default/first canonical matching template or opens the prefilled new-template
form without mutation. Build-template usage edges from JobTemplate and ParameterizationTemplate are navigable and
still blocking; owning editors explain that unlinking/editing happens in the Build workspace. The **Build**
explorer root/child, `model.open.buildTemplate`, and the `build`/hammer glyph with provenance and existing icon
checks are implemented; Params/Problems/Status etc follow the shared card/list/table language, keyboard and
accessibility rules, narrow wrapping, and scroll gutters. Documentation, API baselines, tests, and visual baselines
are updated in the same change; no project/package/state/contracts schema, CLI contract, solver, compiler production
change, diagnostic code, dependency, or ADR was added. The design note was deleted before the merge.
