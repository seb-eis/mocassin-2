# Design 25B1 — The default building block and occupation-exchange editors

Status: **design-review, frozen before implementation.** This is a design-only change for
`change/25b1-lattice-exchanges`, based on `main` at
`4398e140414745837ddb348e77e0fa7d84489f36` (the 25A3 merge). It adds no production code, tests, or
documentation beyond this note. The change declares the `design-review` extra; the working design review is
`.tmp/reviews/25b1-lattice-exchanges.md`; no committed review record is created; this note is deleted before the
merge. It is the first design-review round; §9 records the points the reviewer should confirm.

Normative references: [spec 25](../specifications/spec-25-model-editors-energy-lattice-simulations.md) §2
(Lattice editor), §4 (cross-editor behavior), interfaces, acceptance, test strategy, risks;
[spec 24A](../specifications/spec-24a-model-editors-particles-and-structure.md) (framework, master-detail,
table/column policy, reference pickers, usage/inspector, undo/redo, read-only, accessibility);
[spec 06](../specifications/spec-06-lattice-and-simulation-models.md) §2 (occupation exchanges, the derived
default building block, `LAT001`–`LAT011`); [spec 07](../specifications/spec-07-validation-and-diagnostics.md)
(`ModelPath`, Problems navigation); [spec 08](../specifications/spec-08-model-compilation-pipeline.md) and
[spec 10](../specifications/spec-10-job-templates-and-supercells.md) read-only for the later preview slice; and
[UI architecture](../development/ui-architecture.md) / [UI interaction contract](../development/ui-interaction-contract.md).

## 1. Change boundary

### 1.1 Current tree facts

- `Mocassin.Core.Model.Lattice` already owns the model this slice edits:
  `OccupationExchange`, `Doping`, `BuildingBlockEntry`, `ILatticeQuery.DefaultBuildingBlock`, and
  `LatticeModelValidator` with `LAT001`–`LAT011`.
- `Mocassin.Core.Editing.ProjectEditor.Lattice.cs` already owns
  `AddOccupationExchange`, `UpdateOccupationExchange`, and `RemoveOccupationExchange` (with an optional
  dependent cascade). Every operation goes through `ProjectEditor.Apply`, which validates the whole candidate
  project with `ProjectValidator` and returns `ProjectEditResult`; the GUI must not add a second write path.
- `Project.DefaultBuildingBlock` is derived on demand by `DefaultBuildingBlockBuilder`: a stable site uses the
  first particle of its ordered particle set; an unstable site uses `ParticleId.Void`; a stable site with a
  missing or empty set is skipped because the particle/structure validators already report it. It is never
  stored. `Project.DefaultBuildingBlock` is public and is the only authority the UI may read.
- The editor framework exists and is complete: `ModelEditorViewModel`/`ModelEditorViewModel<TModel>`,
  `ModelDetailViewModel`, `ModelTableSurface`, `ModelColumn`, `ReferencePickerViewModel<T>`,
  `ModelUsageIndex`, `ModelObjectRef`, `ModelEditorDomains`, `DocumentKinds`, the navigation/explorer/command
  providers, and the per-domain factories. 24A/24B/25A are implemented; 25A3 is the most recent pattern.
- `ModelUsageIndex` already attributes an occupation exchange to its site and both particles and attributes
  each doping to its primary/dependent exchange. It does **not** yet attribute job templates to dopings.
  `ModelObjectRef.OccupationExchange` and `Doping` already exist (the exchange factory uses the literal
  `"occupationExchange"` domain).
- `LatticeModelValidator` is the authority for exchange diagnostics:
  `LAT001` unknown site/particle, `LAT002` unstable site, `LAT003` source not in the site's set, `LAT004`
  target not in the set, `LAT005` source equals target, `LAT011` empty/duplicate name. `LAT006`–`LAT010` are
  doping-only. Each diagnostic carries `ModelPath("occupationExchange", exchangeId, property)` with
  `siteId`, `sourceParticleId`, `targetParticleId`, or `name`.
- `samples/ceria/ceria.mocprj` is not a usable exchange fixture for adding: its Ce set has one particle. The
  populated lattice fixtures are `samples/lattice/ceria-reduction.mocprj`,
  `ceria-hydration.mocprj`, and `bzo-doping.mocprj`; all three have two-particle sets and exchanges.
- `ILatticePreviewService`, `LatticePreview`, and `JobCountPreview` already exist in
  `Mocassin.Packages.Jobs` but are not reachable from the editor project today. They are **not touched** by
  25B1.

### 1.2 In scope (25B1)

- A read-only **Default building block** document: one row per reference site, the derived default occupation,
  the rule that produced it, an explanation of the implicit default and how dopings modify it, links to the
  owning particle set and site, and an inspector summary.
- An editable **Occupation exchanges** master-detail document: list with name, site, source, target, charge
  delta, usage, and status; a detail form with name, stable-site picker, source/target pickers filtered to the
  selected site's particle set, the derived default occupation, the derived charge delta, inline validation
  and advisories, usage, and Apply/Revert.
- Add, edit, duplicate, remove, undo/redo, selection preservation, read-only behavior, accessibility, and
  Problems navigation for the exchange domain.
- The job-template usage edge needed for the exchange inspector: a non-blocking, non-navigable job-template
  entry attached to the doping it references, so the exchange can report indirect usage without inventing a
  direct job-template → exchange reference.
- The descriptor/document/factory/explorer/command registration for a third `Lattice` descriptor set, plus the
  documentation and tests named in §6 and §7.

### 1.3 Deferred, with the spec-25 acceptance criteria they own

| Deferred slice | Spec-25 acceptance criteria still owned |
| --- | --- |
| **25B2** dopings | "A ceria reduction doping can be defined and previewed for charge neutrality."; the ordered doping list, priority uniqueness/reorder, priority range, dependent exchange and charge-compensation toggle, charge-delta/ratio summary, usage in job templates, the "doping sequence" visual, delete-with-dependents, and `LAT006`–`LAT010` editing/navigation. |
| **25B2** doping preview | Inputs (supercell A/B/C and doping fractions, defaults from the selected job template or 10×10×10); requested versus applied counts, dependent counts, remaining populations, total charge before/after and neutrality, unattainable-fraction warnings; `ILatticePreviewService.TryCreatePreview`; the shared supercell generator; no partial result; compiled-model caching keyed by model/document hash; stale-clearing; debounce/cancellation; and `JobCountPreview`. |
| **25C** simulations | The entire simulation editor, its KMC/MMC forms, transition assignment, simulation preview, and the acceptance bullets for creating simulations, zero-field/modulus mismatch, and missing transitions. |
| **spec 26** job-template UI | Editing, navigating to, and blocking deletion of job templates and their doping selections. 25B1 shows job-template usage only as an indirect, non-blocking, non-navigable count. |
| **spec 27** | "Show in 3D" and any 3D highlight of a building-block site or exchange. |
| **spec 08/10/12/19** | Compilation, package, CLI, build, solver, HPC, and any `.msl`/`.mcs` change. |

The spec-25 acceptance criteria 25B1 satisfies are the exchange half of §2 and the "Exchanges |
Source/target constraints and usage" test-strategy row, together with "Undo/redo works across all edits" for
exchange edits and "Validation errors are inline and in Problems" for `LAT001`–`LAT005`/`LAT011`. Spec 25
has no literal acceptance bullet for a standalone exchange editor or for the default building block; those
are required by §2 and the interfaces section and are covered by the named tests in §6. The cross-editor
refresh for a changed site/particle set is covered by the same §4 rule.

### 1.4 Why this fits one reviewable change

The slice is two documents over an existing model, one new detail form, one new read-only projection, one
additive usage edge, and the registration/tests/docs for them. It creates **no** Core public API, diagnostic
code, format, schema, compiler, preview, or dependency. The two documents share the same derived/default
semantics and are only meaningful together: the exchange detail needs the site's default to explain
source-not-default, and the building block is the read-only context for the exchange list. The deferred 25B2
work is materially different: it adds ordered doping objects, priority reordering, a sequence visual, and a
preview/caching path through `Mocassin.Packages` and the shared supercell generator. Splitting at the
exchange/doping boundary keeps each change reviewable and lets 25B2 depend on a frozen exchange identity and
default rule.

## 2. Settled decisions

| # | Decision |
| --- | --- |
| D-1 | **Two documents under one `Lattice` root.** The building block is a form-shaped, read-only document (`model.lattice`); exchanges are a master-detail document (`model.occupationExchanges`). They are two entries in a new `AllLattice` descriptor set, like the four energy documents. A single document was rejected: it would mix a read-only derived surface and an editable master-detail surface, and the framework has one shape per document. |
| D-2 | **The building block is projected, not re-derived.** Rows cover every `CellSite` in authored order; the default cell is looked up in `Project.DefaultBuildingBlock` by site id. The UI never recomputes "first particle" or the void rule. A stable site with no derived entry shows `—` and a "no usable particle set" explanation instead of being silently omitted. |
| D-3 | **Existing Core operations only.** Add/update/remove use `ProjectEditor.AddOccupationExchange`, `UpdateOccupationExchange`, and `RemoveOccupationExchange`. Duplicate is an app-side `AddOccupationExchange` with a new id, a unique name, and the same site/source/target. No Core production change is required. |
| D-4 | **Source == target is an error, not a warning.** `LAT005` is a Core `Error` (spec 06 is normative). The detail shows it inline and disables Apply. "Source not default" and "charged vacancy" are editor-owned advisories: neither has a diagnostic code and neither creates a Problems entry, because the model permits both. `PAR004` is the particle editor's related warning when a vacancy and its default occupation are both charged; it is not a substitute for the exchange advisory. No new diagnostic code is introduced. |
| D-5 | **Pickers are filtered to the selected site's ordered set.** The site picker lists stable sites only. The source and target pickers list exactly the selected site's particle-set members, in set order, with charge in the display. A loaded value outside the set is shown as a blank picker plus the Core `LAT003`/`LAT004` error, never silently replaced. |
| D-6 | **One undo entry per user operation.** Add/duplicate/Apply/Remove each call the coordinator once. The detail's name, site, source, and target are local field values until Apply; site changes reset source/target locally. No field commits on focus loss. |
| D-7 | **Charge delta is derived and display-only.** `Δq = target.charge − source.charge` in elementary charges (`e`), shown with an explicit sign; the table cell uses the numeric sort key. It is never stored, never editable, and unknown particles render `—`. |
| D-8 | **Usage is direct for blocking and indirect for information.** The exchange's direct dependents are dopings (blocking, because `RemoveOccupationExchange` refuses them). Job templates reference dopings, not exchanges, so `ModelUsageIndex` gains a job-template entry on the **doping** node; the exchange inspector reports the indirect count as non-blocking. Doping usage entries become non-navigable until the 25B2 doping editor exists. |
| D-9 | **No duplicate-command gap.** The shared framework exposes `Ctrl+D`; a no-op would be an editor defect. Duplicate is included with a new identity and the same name rules, one undo entry, and a test. It is a framework affordance, not a new spec-25 feature. |
| D-10 | **The building block follows the table contract as a form exception.** It uses the shared `ModelTableSurface` (one tab stop, row containers not tab stops, search/severity filter, typed columns) and a custom form view without Add/Remove/detail. `Enter`/double-click on a row opens the owning particle set (or the site when the set is missing). This exception is recorded in the interaction contract rather than inventing a second table. |
| D-11 | **No preview and no compiler dependency.** 25B1 does not reference `Mocassin.Packages`, `ILatticePreviewService`, `LatticePreview`, or `JobCountPreview`. No compiled model, cache, debounce, or cancellation exists in this slice. |
| D-12 | **No ADR.** Every decision is reversible UI/app-local; no format, schema, public API, dependency, or platform behavior changes. The only public API remains the existing `ProjectEditor` lattice operations. |

## 3. Surface shape

### 3.1 Registration and navigation

- `DocumentKinds` gains `ModelLattice = "model.lattice"` and
  `ModelOccupationExchanges = "model.occupationExchanges"`.
- `ModelEditorDomains` gains `BuildingBlock = "buildingBlock"` and
  `OccupationExchange = "occupationExchange"` (the literal in `ModelObjectRef.OccupationExchange` is replaced by
  the constant).
- `ModelEditorDomains` gains descriptors:
  - `DefaultBuildingBlockEditor`: domain `buildingBlock`, kind `model.lattice`, title **Default building
    block**, empty text "No sites yet — add a site and a particle set before the default building block can be
    shown.", noun "site", shape `Form`.
  - `OccupationExchangesEditor`: domain `occupationExchange`, kind `model.occupationExchanges`, title
    **Occupation exchanges**, empty text "No occupation exchanges yet — add one after a stable site has a
    two-particle set.", noun "occupation exchange", default master-detail shape.
- `AllLattice = [DefaultBuildingBlockEditor, OccupationExchangesEditor]`; `All` is extended by concatenation.
  `TransitionEditorNavigationTests.StaticDescriptorSetsAreDisjointAndAllIsTheirConcatenation` is updated to
  include the new set (it currently asserts `All = AllModel + AllTransitions + AllEnergy`).
- `AddMocassinModelEditors` registers two `IModelEditorFactory` implementations, one
  `ModelEditorNavigationTargetProvider(AllLattice)`, one `ModelEditorExplorerNodeProvider(AllLattice,
  "lattice", "Lattice")`, and one `ModelEditorCommandRegistrar(AllLattice)`. `AppHost` already resolves every
  registrar, so no shell change is needed. The `Lattice` explorer root contains **Default building block** and
  **Occupation exchanges**; the Model menu gains `model.open.buildingBlock` and
  `model.open.occupationExchange`.
- `ModelEditorDocumentViewModelFactory` maps `DocumentKinds.ModelLattice` to
  `DefaultBuildingBlockEditorDocumentViewModel` so the custom form view resolves; exchanges use the generic
  `ModelEditorDocumentViewModel`.
- `buildingBlock` has no diagnostics of its own. The exchange document owns the `occupationExchange` domain and
  filters `ValidationCoordinator.Diagnostics` to it. Doping diagnostics (`LAT006`–`LAT010`) remain in Problems
  but do not appear in either 25B1 editor; they navigate nowhere until 25B2, and the shell reports the stale
  path as it does for any unregistered domain.
- Expected production paths: `Editors/Lattice/DefaultBuildingBlockEditorViewModel.cs`,
  `DefaultBuildingBlockEditorViewModelFactory.cs`, `BuildingBlockRowModel.cs`,
  `DefaultBuildingBlockEditorDocumentViewModel.cs`, `OccupationExchangeEditorViewModel.cs`,
  `OccupationExchangeEditorViewModelFactory.cs`, and `OccupationExchangeDetailViewModel.cs` (plus an optional
  `.Validation.cs` partial); views `DefaultBuildingBlockEditorDocumentView.axaml(.cs)` and
  `OccupationExchangeDetailView.axaml(.cs)` under `Mocassin.App.Views/Editors/Lattice/`; additive edits to
  `DocumentKinds`, `ModelEditorDomains`, `ModelUsageIndex`, `ModelUsageKind`, `ModelObjectRef`, and
  `AppServiceRegistration`.

### 3.2 Default building block document

Form-shaped, custom view (`DefaultBuildingBlockEditorDocumentView`), no editable detail and no Add/Remove/
Duplicate. The surface is the shared table plus an explanation card and a link bar.

| Column | Width | Sort | Content |
| --- | --- | --- | --- |
| Site | Star 1.6 | Text | Reference-site name. |
| Stability | Fixed 90 | Text | `Stable` / `Unstable`. |
| Default | Star 1.6 | Text | Particle symbol, name, and charge (`Ce (Ce4+, +4 e)`); `∅ (Void)` for an unstable site; `—` when no derived default exists. |
| Source | Star 2.2 | Text | `first particle of {set name}`, `void (unstable site)`, or `no usable particle set`. |
| Set | Star 1.5 | Text | Owning particle-set name, or `—`. |

- The explanation card is always visible and states: the default building block is **derived, not authored**;
  a stable site starts with the first particle of its ordered set; an unstable site starts with void; a doping
  applies its exchange's replacement to the current lattice in ascending priority, so the default is the
  starting population before any doping; changing the first set member in the particle-set editor changes the
  default immediately; the value is never saved.
- If any site has no derived default, those rows carry the text status `Warning` / `No default`, and a warning
  banner says how many and links to the Sites document. This status is a projection of the rows, not a
  diagnostic; it makes the shared severity filter meaningful without adding a code or a Problems entry.
- Action bar: **Open particle set** (enabled when the selected site's set exists), **Open site** (enabled when
  a row is selected), and **Open particle sets** (always enabled when a project is open). `Enter`/double-click
  on a row performs **Open particle set**, or **Open site** when the set is missing. The selected row also
  drives the inspector.
- Empty state: no reference sites → the descriptor's empty message; sites exist but all defaults are missing →
  the rows are still present with `—` and the explanation is the next action.
- Read-only project: the standard read-only banner is shown; the document has no edits to disable. The
  document is always read-only by nature and says so in the explanation card. The editor overrides
  `IsReadOnlyObject` to true for every row so the framework's mutation commands are disabled even in an
  editable project; the custom view renders no Add/Remove/Duplicate footer.

### 3.3 Occupation-exchange document

Master-detail: the table selects, the detail edits. The generic `ModelEditorDocumentView` provides the
toolbar/summary, usage banner, read-only banner, pending-remove confirmation, splitter, and detail host.
The building-block document is a separate tab under the same `Lattice` explorer root; the exchange detail
repeats the selected site's default inline, so a user can judge source-not-default without switching tabs.

| Column | Width | Sort | Content |
| --- | --- | --- | --- |
| Name | Star 1.8 | Text | Exchange name. |
| Site | Star 1.1 | Text | Stable-site name, or `—`. |
| Source | Star 1.3 | Text | `Symbol (Name, charge)`; `—` when unknown. |
| Target | Star 1.3 | Text | Same format. |
| Δq (e) | Fixed 90 | Number | `target.charge − source.charge`, explicit sign; numeric sort key. |
| Usage | Fixed 70 | Number | Direct dependent count (dopings). |
| Status | Fixed 90 | None | `Error` / `Warning` / empty, with text; never colour only. |

Rows are projected in ascending case-insensitive name order so the display is stable across saves (persistence
order is by id and is not a user-visible order). The table is single-select; bulk exchange deletion is not
part of 25B1. Search and the severity filter are the shared table controls.

Row status is `Error` when any `LAT` error targets the exchange, `Warning` when either advisory
(source-not-default or charged-vacancy) applies, and empty otherwise. The status text is always present when
the row is not empty; the diagnostic summary counts only real `Diagnostic` records, so advisories do not
inflate it.

Detail fields:

- **Name** — single-line text; required; unique case-insensitively against every other exchange; raw value is
  preserved (no silent trim). Error `LAT011`.
- **Site** — reference picker over stable reference sites only; display includes the site name and its set
  name. Changing the site resets source and target locally to the new set's default/first different member; a
  set with fewer than two members leaves the target empty and shows the next-action message. A selected site
  whose set is missing or empty shows a blocking UI precondition ("this site has no usable particle set") and
  disables Apply. Core's exchange validator deliberately skips membership for such a site because the
  structure/particle validators own the missing set; this is a UI precondition, not a new diagnostic.
- **Source particle** — reference picker over exactly the selected site's set, in set order; display includes
  symbol, name, and charge. Error `LAT003` if the stored value is not a member; `LAT001` if the particle is
  unknown; `LAT002` applies to the site.
- **Target particle** — same picker and filtering; error `LAT004`; `LAT005` when source equals target.
- **Site default** — read-only: the `Project.DefaultBuildingBlock` particle for the site, or `—` when no
  usable set. Explains the source-not-default advisory.
- **Charge delta** — read-only: `Δq = q_target − q_source` in `e`, with the two contributing charges; `—` when
  a particle is unknown.
- **Usage** — read-only: direct doping count, with the dependent names; an **indirect job-template count** is
  shown when any dependent doping is referenced by a job template. The base **Show usages** command lists the
  direct dependents.
- **Advisories** — inline warning text, not errors: source is not the site default; source or target is a
  charged vacancy (the particle editor's `PAR004` is the related warning when it applies).
- **Apply / Revert** — one multi-field form; Apply commits one undo entry; Revert restores the last committed
  values. Apply is disabled while any blocking error is present or the session is read-only.

Empty state: the descriptor's empty message, Add reachable; Add reports an inline status when no stable site
has a two-particle set. Filtered-empty uses the shared "No rows match the filter."

### 3.4 Keyboard and accessibility

- The exchange document follows the 24A contract: the row-list selection surface is one tab stop;
  `Home`/`End` then `Tab` reaches the Add footer then the detail; `Enter` on a row opens/focuses the detail;
  `Ctrl+N` adds; `Delete` removes after confirmation; `Ctrl+D` duplicates; `Escape` reverts; the splitter is
  named and keyboard-resizable.
- The building-block row-list selection surface is one tab stop; row containers are not tab stops;
  `Enter`/double-click performs the row link. It has no document Add/Remove/Duplicate gesture.
- Every interactive control has an automation name: `Model table rows`, `Model table search`,
  `Default building block table`, `Open particle set`, `Open site`, `Open particle sets`,
  `Occupation-exchange name`, `Occupation-exchange site`, `Occupation-exchange source particle`,
  `Occupation-exchange target particle`, `Occupation-exchange charge delta`, `Occupation-exchange usage`,
  `Apply occupation-exchange changes`, `Revert occupation-exchange changes`, and the advisory/error names.
- Errors and advisories are text with the code where one exists; row status is text; no information is
  conveyed by colour alone.
- The building-block form view deliberately has no generic Add footer; the interaction contract §8 rule 11 is
  updated to name this read-only form-table surface and its `Enter` action.

## 4. Model operations, identity, and undo

| Action | Operation | Undo/selection |
| --- | --- | --- |
| Add | Pick the first stable site in authored order whose set has at least two distinct particles; source = set's first particle (the default), target = first different member. Name = unique `Occupation exchange N` (case-insensitive). `Coordinator.Apply("Add occupation exchange", editor.AddOccupationExchange(...))`. | One entry; select the new id; open its detail. If no candidate, set an inline status and change nothing. |
| Edit | `UpdateOccupationExchange` with the same `OccupationExchangeId`; name/site/source/target assembled as one `OccupationExchange` value. | One entry; the same id stays selected and the detail stays open; local `ConflictMessage` is cleared by the successful commit. |
| Duplicate | `AddOccupationExchange` with a new id, `"{source name} copy"` made unique, and the same site/source/target. | One entry; select the new id. |
| Remove | `RemoveOccupationExchange(project, id)` (no cascade). The framework's blocked-delete pre-check runs first. | One entry; selection clears (the row no longer exists); undo restores the object but does not auto-select it. |
| Site change in detail | Local only; resets source/target to the new set. No write until Apply. | No entry until Apply. |
| Revert | Reload the committed exchange and picker options. | No entry. |

- **Identity.** `OccupationExchangeId` is generated once and never changed by rename, edit, duplicate (new id),
  or undo/redo. Name is not an identifier; dopings reference the id, so rename never rewrites references.
- **Name rules.** Unique case-insensitively within `OccupationExchanges`, non-empty after the Core
  whitespace check. Add/duplicate generate a unique default name; edit validates against every other exchange.
- **Selection.** The framework reloads by object id on `Edited`, `Undo`, and `Redo`; the exchange editor relies
  on that and additionally `RequestSelection(newId)` after Add/Duplicate. An open detail whose object changed
  elsewhere gets the standard conflict banner; a removed object gets `IsRemoved` and a disabled Apply.
- **Granularity.** Name, pickers, and site all belong to one multi-field form. Field edits alone are not
  commits; the explicit Apply is one entry. The form follows the 24A multi-field rule: nothing is written
  before Apply, and no per-keystroke undo entry exists.
- **No cascade.** 25B1 does not expose `removeDependents: true`. Removing an exchange that a doping references
  is refused by the usage pre-check and by Core. The user must edit/remove the doping in 25B2 (or the legacy
  CLI/JSON path until then). This avoids silently deleting dopings and invalidating job-template doping
  selections.

## 5. Validation, diagnostics, and charge delta

### 5.1 Exact codes and severity

| Code | Severity | Field (`ModelPath` property) | Inline behavior | Problems |
| --- | --- | --- | --- | --- |
| `LAT001` unknown site or particle | Error | `siteId`, `sourceParticleId`, `targetParticleId` | Field error with the Core message; Apply disabled. The picker is blank because the value is not a valid option. | Yes; navigates to the exchange row and field. |
| `LAT002` unstable site | Error | `siteId` | Site field error; Apply disabled. The picker offers stable sites only. | Yes; navigates to the site field. |
| `LAT003` source not in the site's set | Error | `sourceParticleId` | Source field error; Apply disabled. | Yes; navigates to the source picker. |
| `LAT004` target not in the set | Error | `targetParticleId` | Target field error; Apply disabled. | Yes; navigates to the target picker. |
| `LAT005` source equals target | Error | `targetParticleId` | Target field error; Apply disabled. It is **not** a warning despite spec 25's "inline warnings" wording; spec 06 is normative. | Yes; navigates to the target picker. |
| `LAT011` name empty/duplicate | Error | `name` | Name field error; Apply disabled. | Yes; navigates to the name field. |
| `LAT006`–`LAT010` (doping) | Error | `doping` domain | Not shown in either 25B1 editor. | Yes; no navigation until 25B2. |
| Source not the site default | Advisory warning (no code) | Source field / detail | Inline warning only; Apply stays enabled. Legal because an exchange may replace a minority particle. | No; do not invent a code. |
| Charged vacancy (source or target) | Advisory warning (no code; `PAR004` is the related particle warning) | Source/target field / detail | Inline warning; Apply stays enabled. | No exchange entry. If the particle editor reports `PAR004`, it is already in Problems for the particle. |

- The detail pre-checks the exchange-owned rules for immediate feedback: name presence/uniqueness, site
  presence/stability, both particles present and in the selected set, and source != target. It shows the
  **Core diagnostic** for the path when `DiagnosticSummary.Diagnostics` already contains one, and falls back to
  the local message otherwise. This mirrors the 24B detail pattern (`FieldErrors(...) ?? Validate...`).
- The pre-check is an affordance, not a second validator. The authoritative commit still runs
  `ProjectEditor`/`ProjectValidator`; a pre-check that disagrees is a test failure. The usage pre-check and Core
  `RemoveOccupationExchange` dependents must also agree.
- **Charge delta.** Computed in the app from `Particle.Charge.Value` as `target − source`, unit `e` (elementary
  charge). Displayed with an explicit sign and invariant formatting (`+0.###;-0.###;0`), with at most three
  decimals. Table cells carry the `double` sort key. It is derived, never persisted, never editable, and never
  rounded into the model. Unknown particles render `—` and suppress the advisory.
- **Navigation.** The exchange provider handles `Activate`, `SelectObject`, and `FocusProperty` on
  `occupationExchange`; `FocusProperty` selects by id and maps `name`→name field, `siteId`→site picker,
  `sourceParticleId`→source picker, `targetParticleId`→target picker. A stale id returns `false`, and the shell
  reports it. `buildingBlock` handles `Activate`/`SelectObject` by site id; it has no diagnostic fields.

## 6. Usage, inspector, and cross-editor refresh

### 6.1 Usage index

- **Exchange → doping (direct, blocking).** Existing `ModelUsageIndex.AddOccupationExchangeUses` already adds
  a `ModelUsageKind.Doping` entry for each doping whose primary or dependent exchange is the target. The
  exchange table's Usage column counts these; the blocked-delete pre-check uses them; `Show usages` lists
  them. The entry becomes `IsNavigable: false` until the 25B2 doping editor exists (the `Go` command is
  disabled rather than dead-ending in the shell).
- **Doping → job template (indirect, non-blocking).** Add `ModelUsageKind.JobTemplate` and
  `ModelObjectRef.JobTemplate(JobTemplateId)` (domain `jobTemplate`, no editor). Walk
  `project.JobTemplates`, each `JobCollection.Configs`, and each `JobConfig.Dopings` (`DopingValue.DopingId`);
  add one entry to the **doping** node with `DisplayName = template.Name`, description "Job template (via
  doping)", `IsBlocking: false`, `IsNavigable: false`. A job template that references a missing doping is
  skipped; the job-template validator owns that error.
- **Exchange inspector.** The base `CreateInspector` appends the direct dependent entries. The exchange's
  `GetInspectorDetails` adds the site, source→target, Δq, site default, direct doping count, and the indirect
  job-template count computed with `Usages.GetTransitiveDependents(exchangeRef)` filtered to
  `ModelUsageKind.JobTemplate`. This is an informational count; deletion is blocked by the direct doping
  entry, not by the job template.
- **Non-blocking usage.** The job-template entries never block exchange removal. The doping entries block
  because the model cannot represent a doping with a dangling exchange and 25B1 deliberately offers no cascade.
  The job-template entry is non-blocking and non-navigable because job templates have no editor in 25B1 and an
  exchange deletion is already blocked by the direct doping; 25B2 revisits the doping-level blocking decision
  when it owns that editor.
- **No stale cache.** `ModelUsageIndex` is built lazily per immutable `Project` reference in the base editor;
  undo/redo/edit create a new snapshot, so the next usage query rebuilds.

### 6.2 Cross-editor refresh

- `Saved`: refresh dirty/commands only; do not rebuild rows or invalidate the form.
- `Edited`, `Undo`, `Redo`: both documents rebuild rows preserving selection by id. The exchange detail
  refreshes picker options; if the open exchange's value changed elsewhere it shows the standard conflict; if a
  site or set changed so the exchange is now invalid, the exchange value is unchanged, the options refresh,
  and the Core `LAT002`/`LAT003`/`LAT004` diagnostics appear inline and in Problems. No silent rewrite.
- `Replaced`: discard the form, rebuild rows/options from the new snapshot.
- A particle-set first-member change updates the building-block default and recomputes the exchange's
  source-not-default advisory; a particle/set/site name change updates table text and picker labels.
- Building-block links navigate to `particleSet`/`cellSite`; the shell's existing providers select the target.
- No preview, compiled model, or cache exists in either document, so no stale-preview rule is needed in 25B1.

## 7. Tests, documentation, and evidence

### 7.1 Seams

| Seam | What it proves | What it misses |
| --- | --- | --- |
| `Project.DefaultBuildingBlock` (Core, existing) | The derived rule itself is already tested; 25B1 consumes it. | UI projection/links. |
| Editor view model + `ProjectEditCoordinator` | Add/edit/duplicate/remove, one undo entry, selection, read-only refusal, usage blocking, picker filtering, advisories. | Pixel layout. |
| `ModelUsageIndex` | Direct doping and indirect job-template attribution, blocking flags, navigation flags. | Visual rendering. |
| Headless Avalonia views | Automation names, tab stop, `Enter` action, read-only banner, detail fields. | Screen-reader speech; recorded manually. |

### 7.2 New test files and named tests

All new app tests live under `src/dotnet/Mocassin.App.Tests/Editors/Lattice/` and carry
`[Trait("Tier", "PR-fast")]`.

- `DefaultBuildingBlockTests.cs`
  - `CeriaReductionBuildingBlockUsesFirstSetParticleAndVoidOnUnstableSites` — literals: Ce→Ce4+, O→O2-,
    O transition→Void.
  - `BuildingBlockRowsCoverEverySiteAndFlagNoUsableSet` — a fixture whose stable site has an empty set still
    has a row with `—` and the no-usable-set source text.
  - `FirstSetMemberChangeUpdatesTheDefault` — edit the Cerium set order through `ProjectEditor`, rebuild, and
    assert the default follows the new first member.
  - `BuildingBlockIsReadOnlyAndHasNoEditCommands` — no Add/Remove/Duplicate path, no undo/dirty change.
  - `OpenParticleSetNavigatesToTheOwningSet` — selects the Ce row, executes the link, and asserts a
    `particleSet` path with the Cerium set id.
  - `BuildingBlockInspectorShowsTheDerivedRule`.
- `OccupationExchangeEditorTests.cs`
  - `AddCreatesAValidDefaultExchangeAndSelectsItAsOneUndoEntry` — from `ceria-reduction`, Add yields
    Ce4+→Ce3+ at the Ce site, unique name, one undo entry, selected id.
  - `AddRefusesWhenNoStableSiteHasATwoParticleSet` — a fixture whose every stable set has one particle
    (for example ceria with its O set reduced to `O2-`), status message, no undo change.
  - `ApplyEditsNameSiteSourceAndTargetAsOneUndoEntry`.
  - `DuplicateCreatesANewIdentityAndUniqueNameAsOneUndoEntry`.
  - `RemoveUnusedExchangeIsOneUndoEntry`.
  - `RemoveBlockedByDopingListsTheDependentAndChangesNothing`.
  - `SourceAndTargetPickersShowOnlyTheSitesParticleSet` — Ce set shows Ce4+/Ce3+; O set shows
    O2-/Vacancy; no other particles.
  - `ChangingSiteResetsPickersToTheNewSet`.
  - `SourceEqualsTargetShowsLat005AndDisablesApply`.
  - `SourceNotDefaultShowsAnAdvisoryWarning` — source Ce3+, target Ce4+; warning present; Apply allowed.
  - `ChargedVacancyShowsAnAdvisory` — set the sample Vacancy charge non-zero, choose it as target, and assert
    the charged-vacancy advisory is shown and Apply stays enabled.
  - `ChargeDeltaIsTargetMinusSourceInElementaryCharges` — Ce4+→Ce3+ is `−1 e`; O2-→Vacancy is `+2 e`;
    numeric sort key is the double value.
  - `UsageColumnCountsDirectDopings`.
- `OccupationExchangeUndoTests.cs`
  - `AddEditRemoveUndoRedoKeepOneEntryEach`.
  - `EditingPreservesSelectionAndOpenDetail`.
  - `UndoRedoRestoresSelectionByObjectId`.
- `OccupationExchangeReadOnlyTests.cs`
  - `ReadOnlySessionDisablesEveryExchangeEditPath` — Add/Remove/Duplicate/Apply/pickers disabled, banner
    visible, no undo/dirty change.
  - `ForcedApplyReturnsReadOnlyAndLeavesUndoUntouched`.
- `LatticeAccessibilityTests.cs`
  - `EveryInteractiveControlHasAnAutomationName`.
  - `AdvisoriesAndErrorsAreTextNotColour`.
  - `BuildingBlockTableIsOneTabStopAndEnterOpensTheSet`.
- `LatticeNavigationTests.cs`
  - `LatticeDomainsOpenSelectAndFocus`.
  - `StaleExchangeAndSiteIdsReturnNull`.
  - `LatDiagnosticsFocusTheirFields` — `name`, `siteId`, `sourceParticleId`, `targetParticleId`.
- `LatticeUsageIndexTests.cs`
  - `ExchangeUsageListsDirectDopingsAndIndirectJobTemplates`.
  - `DopingUsageIsNonNavigableUntilTheDopingEditorExists`.
  - `JobTemplateUsageIsNonBlocking`.
- `LatticeEditorRefreshTests.cs`
  - `ParticleSetChangeRefreshesDefaultsAndInvalidatesTheOpenExchange`.
  - `SavedDoesNotRebuildAndOtherDomainEditsRefreshOptions`.
- `LatticeEditorGuardTests.cs`
  - `ReferencedExchangeDeleteIsBlockedBeforeCoreAndNamesTheDoping` — subscribes to `EditRejected`, asserts
    zero rejections, the blocked message names the doping, and undo is unchanged. Removing the usage
    pre-check makes Core reject the delete (one `EditRejected`) and clears the blocked message, so this test
    fails.
  - `SourceEqualsTargetCannotReachTheCoordinator` — asserts Apply is disabled, `Commit()` is a no-op, zero
    `EditRejected`, and no undo entry. Removing the local `CanApply` guard lets Core reject (one
    `EditRejected`), so this test fails.
  - `ReferencedExchangeDeletePreCheckAgreesWithCore` — the usage pre-check and
    `RemoveOccupationExchange` both refuse, with the doping named.
- `LatticeEditorAcceptanceTests.cs`
  - `CeriaReductionExchangesCanBeAuthoredInspectedAndUndone` — load
    `samples/lattice/ceria-reduction.mocprj`, verify the building block, edit an exchange, add a new exchange,
    remove it, inspect usage, and undo every edit back to the loaded state.

### 7.3 Existing tests changed

- `src/dotnet/Mocassin.App.Tests/Editors/Transitions/TransitionEditorNavigationTests.cs`
  `StaticDescriptorSetsAreDisjointAndAllIsTheirConcatenation` gains `AllLattice` (count and disjointness).
- The new `LatticeUsageIndexTests` owns the job-template/doping attribution assertions; no existing
  `ModelUsageIndexTests` assertion changes.
- No 24A/24B/25A test should change behavior; the new descriptor set is disjoint.

### 7.4 Focused commands

```text
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~DefaultBuildingBlockTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~OccupationExchangeEditorTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~OccupationExchangeUndoTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~OccupationExchangeReadOnlyTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~LatticeAccessibilityTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~LatticeNavigationTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~LatticeUsageIndexTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~LatticeEditorRefreshTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~LatticeEditorGuardTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~LatticeEditorAcceptanceTests
dotnet test src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release --filter FullyQualifiedName~TransitionEditorNavigationTests
dotnet test src/dotnet/Mocassin.Core.Tests/Mocassin.Core.Tests.csproj -c Release --filter FullyQualifiedName~Lattice
```

The final freeze runs `./tools/verify.sh all --require` once, after merging current `main`, not after each
fix. The design freeze runs only `./tools/verify.sh docs --require`.

### 7.5 Documentation updated in the implementation change

- `dev/docs/specifications/spec-25-model-editors-energy-lattice-simulations.md`: implementation-status note
  for 25B1; 25B2/25C remain specified. Always-code, builder-owned.
- `dev/docs/development/ui-architecture.md`: a "Lattice editors (25B1)" section describing the two documents,
  `AllLattice`, the form-surface exception, the usage edge, and the tests.
- `dev/docs/development/ui-interaction-contract.md`: §8 rule 11 names the read-only building-block table
  surface and its `Enter` action; §9 gains the corresponding verification row if needed.
- `AGENTS.md`: current-state line (25B1 implemented; 25B2/25C next).
- `docs/user-guide/lattice.md`: an "Authoring the lattice in the GUI" subsection covering the Lattice root,
  the read-only default building block and its links, the exchange form and pickers, the charge delta, the
  advisories, usage, and the explicit absence of a doping editor in 25B1.

No `GLOSSARY.md`, ADR, data-contract, schema, diagnostic-catalog, CLI, or published reference change: no new
term, code, format, or command is introduced. The published diagnostic catalog already lists `LAT001`–`LAT011`
and `PAR004`.

## 8. Non-goals and risks

### 8.1 Non-goals

- No dopings editor, priority/reorder, doping sequence visual, doping preview, supercell generation,
  `ILatticePreviewService`, `LatticePreview`, `JobCountPreview`, compiled-model cache, or ceria doping
  acceptance (all 25B2).
- No simulation editor or KMC/MMC settings (25C).
- No parameterization/job-template/build UI (spec 26), 3D viewer (spec 27), run monitoring (spec 28),
  results/analysis, solver, package, or `.msl`/`.mcs` work.
- No Core public API, model, format, schema, version, diagnostic code, manifest, CLI, or dependency change.
- No new grid/control dependency; no general-purpose spreadsheet; no second table implementation.
- No cascade exchange deletion, no inline doping creation, no `Show in 3D`.

### 8.2 Risks

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Large site lists (up to 1,000 reference sites) make the building-block table slow | Builder | The shared virtualized table is already pinned by `ModelTableSurfaceTests`; the new projection is one O(n) pass with one dictionary lookup per site and no preview or per-row service calls. |
| The derived building block drifts from the model rule | Builder | The UI reads `Project.DefaultBuildingBlock` only and never re-derives; a test flips the first set member and asserts the default follows; a no-usable-set test asserts the `—` projection. |
| A particle-set or site change silently invalidates an exchange | Builder | `RefreshOptions`/`ProjectChanged` rebuild pickers; invalid stored values show Core `LAT002`/`LAT003`/`LAT004` inline; Apply disables; no silent rewrite; a refresh test pins it. |
| Usage becomes stale after undo/redo or a foreign edit | Builder | The usage index is keyed by the immutable `Project` reference and rebuilt per snapshot; the guard test asserts the blocked-delete message and zero coordinator calls after edits. |
| Undo granularity regresses to per-field entries | Builder | Only the multi-field Apply calls the coordinator; tests count one entry per Add/Apply/Duplicate/Remove and undo/redo back to the exact prior project. |
| Job-template usage is non-navigable or surprises the user | Builder / lead | Entries are explicitly non-blocking and non-navigable until spec 26; the inspector says "indirect via doping"; 25B2 owns the doping-editor navigation and job-template dependents. |
| Doping usage points at a missing editor | Builder | 25B1 flips the existing doping usage entries to `IsNavigable: false` with the dependent name still shown; 25B2 flips them back when the doping document exists. |
| A third descriptor set breaks the disjointness or command registration | Builder | `AllLattice` is disjoint from `AllModel`/`AllTransitions`/`AllEnergy`; the existing disjointness test is extended; a headless test opens both documents and checks the Model menu. |
| A read-only session leaks an edit path | Builder | Local `CanEdit` guards plus the coordinator refusal; a read-only test asserts Add/Remove/Duplicate/Apply/pickers disabled, banner visible, and no undo/dirty change. |
| Duplicate or source-not-default is judged out of scope | Reviewer / owner | D-4/D-9 state the rationale; both are small, tested, and reversible; if the reviewer removes duplicate, only the app-side command and its test disappear. |
| The read-only building-block form surface violates the interaction contract | Builder / reviewer | D-10 records the exception and the contract is updated; the table keeps the shared one-tab-stop and `Enter` behavior. |

## 9. Open questions for the design reviewer

1. **Two documents or one.** D-1 splits the Lattice editor into a read-only form and an editable master-detail
   document. Confirm this is preferred over one document with the building block as a read-only panel; the
   split follows the 25A precedent and keeps one shape per document.
2. **Duplicate scope.** D-9 includes the framework's `Ctrl+D` as a tested exchange operation. Confirm this is
   in scope for 25B1 rather than leaving `Ctrl+D` a no-op or adding a framework disable hook.
3. **Advisory without a code.** D-4 shows source-not-default as an editor-only warning with no diagnostic code
   and no Problems entry. Confirm this is preferable to inventing a code (which spec 06 does not define).
4. **Indirect job-template usage.** D-8 adds a non-blocking job-template entry on the doping so the exchange
   inspector can count it. Confirm this is preferable to deferring all job-template usage to 25B2/spec 26.
5. **Building-block row set.** D-2 shows a row for every site, including a stable site with no usable set, so a
   missing default is visible rather than silently omitted. Confirm this is preferred over projecting only
   `Project.DefaultBuildingBlock` entries.
