# Design — `change/ui-b-editor` (UI Package B: editor usability and cleanup)

- **Static slug:** `ui-b-editor`
- **Branch:** `change/ui-b-editor`, based on `main` `a7d7be3664668a46d3a757ad04a2f2ff4dba3794`
- **Extras:** `design-review`
- **Scope:** one reviewable change covering the Package B editor-usability items from the UI audit. No model,
  compiler, diagnostic, contract, or dependency change.
- **Working inputs:** the shared UI audit (`/workspace/.tmp/ui-audit.md`, not committed), the three UI development
  contracts, specifications 24A/24B/25, and the current editor views, view models, and tests.

## 1. Outcome

Package B resolves these audit items in the editor layer:

1. one **Add / Remove / Duplicate** action row on every editable list surface, placed directly under the list
   (filter lists: above the list, horizontal), with Sites and Dummies gaining the missing duplicate operation;
2. remove the Particles **bulk charge** action bar and its view-model plumbing;
3. remove redundant **search boxes** where a drop-down suffices (occupation-exchange site/source/target, doping
   primary/dependent exchange, chain-position group, KMC/MMC chain picker);
4. KMC transitions: remove **Auto-fill from sites** and reference-path **Use site**; lay out each path point as
   ~80 % vector fields with stability/resolved-site information directly to the right;
5. MMC transitions: remove the **"Legal same site exchange"** notice while keeping a same-site exchange legal;
6. State changes: the **Derived facts** area shows a single `none` entry when no fact is derived;
7. Dopings: new dopings start with **charge compensation checked** when a compatible pair exists; the preview is
   a **two-column** controls/results layout; the oversized horizontal splitter gap is fixed to the splitter track;
8. Validation console: the **message/path column balance** gives the model-path column an equal flexible share
   and keeps the header and rows aligned from one column policy.

The Package C design explicitly routes one audit finding that is neither contrast/typography nor its site-preview
bug to Package B/lead: the **unstable-environment radial-shell heading** is beside its diagram instead of above it
as in the stable environment. Package B includes this small layout-consistency fix (§4.9) so the finding is not
dropped between packages.

Validation, read-only, undo/redo, and accessibility behaviour is preserved; every edit continues through the one
`ProjectEditCoordinator` write path and the existing typed `ProjectEditor` operations.

## 2. Non-goals and package boundaries

- **No model, compiler, Core, Contracts, CLI, or Rust change.** No `ProjectEditor`/validator/format/diagnostic
  change and no new public API. Sites/Dummies duplicate and the doping default use existing typed operations; the
  overlap and compensation rules remain exactly as the Core validator states them.
- **Package A owns shell/global interactions and the shared context-menu mechanism.** Package B adds no context
  menu, menu item, gesture, palette entry, tooltip system, or shell navigation change. The visible list action
  rows bind the existing shared commands; Package A can bind those same commands in its context menus.
- **Package C owns theme/contrast/typography and the site 2D preview.** Package B does not touch
  `Palette.axaml`, `HighContrast.axaml`, `Density.axaml`, `ShellStyles.axaml` tokens, matrix/surface contrast,
  heading line height/descender clipping, the structure-summary box, the void-particle information placement, or
  the `SiteProjection`/site 2D preview behaviour.
- **Out of scope:** parameterization/job-template/build/results/3D/25C UI, the site-energies model move (track
  D), KMC/MMC reorder UI not named by the audit, and the kept searchable pickers listed in §4.3.

## 3. Audit-item resolution

| Audit item | Decision | Where |
| --- | --- | --- |
| List action placement/set, all surfaces | Shared selection-card action row **Add / Remove / Duplicate** directly under the row list, content-height list, 4 px gap; filter lists use a horizontal **Add / Remove / Duplicate** row above the header/list; nested editable lists move their action row directly under their list; dual-list membership transfer stays unchanged; read-only lists keep disabled buttons. | §4.1 |
| Particles bulk charge | Delete the action bar card/view-model and the bulk-charge commands/state/parsing; keep multi-select and bulk delete. | §4.2 |
| Redundant searches | Remove the search text boxes from occupation exchanges (site/source/target), dopings (primary/dependent), chain positions (group), KMC chain picker, and MMC chain picker; keep the site particle-set and state-change donor/acceptor searches (not in the audit list). | §4.3 |
| KMC Auto-fill and Use site | Remove both features from view and view model; keep Add/Insert/Remove/Derive/Refresh and expression entry; move the path action row directly under the path list. | §4.4 |
| KMC reference-path layout | Each point row is `index | 4* vector fields | * stability/site info` with the info column directly to the right of the fields; fields use ~80 % of the row width after the index. | §4.4 |
| MMC "Legal same site exchange" notice | Remove the success notice and its explanation properties; same-site remains accepted with no warning/error. | §4.5 |
| State changes "Derived facts" empty state | Show a `none` badge entry when no derived fact exists, through a display list that keeps the raw derived-fact list intact. | §4.6 |
| Dopings charge-compensation default | A new doping selects a compatible opposing dependent exchange when one exists and sets `ChargeCompensation = true`; when none exists it creates an uncompensated doping so the Core-valid add still works. | §4.7 |
| Doping preview layout | Two columns: preview controls (and the job-count simulation selector) on the left, actual preview output (sequence, applications, remaining populations, charges/neutrality, job-count results) on the right; the wide applications table gets a horizontal-scroll gutter when its columns exceed the right column. | §4.7 |
| Doping horizontal splitter gap | Remove the extra grid row spacing around the horizontal splitter row so the realized master/auxiliary gap is the 5 px splitter track (comparable to the 4 px vertical card/splitter gap), not 13 px; the top-stack gap stays 4 px. | §4.7 |
| Validation console path/message balance | Header and rows share a column policy with `Message = *` and `Path = *` (equal share of the flexible width; source/severity/code stay fixed); path is no longer a 150 px fixed column. | §4.8 |
| Unstable radial-shell heading (routed from Package C) | Move the `Radial shell` heading above the diagram in the unstable detail, matching the stable environment; package C keeps only the contrast restyle and does not own the layout move. | §4.9 |

## 4. Detailed design

### 4.1 List action pattern

**Shared master-detail selection card** (`ModelEditorDocumentView.axaml`/`.cs`, `ModelTableViewModel` and the
domain editors built on `ModelEditorViewModel`):

- The selection card keeps the table surface (header, search/filter row, virtualized row list) and replaces the
  lone `AddButton` footer with one horizontal action row containing, in order, **Add**, **Remove**, **Duplicate**.
  It is inside the selection card, one `EditorCardGap` (4 px) below the list, and left-aligned.
- The list is **content-height up to the available card height**: with a short list the row viewport takes the
  rows' height and the action row sits immediately under the rows instead of at the bottom of a tall card; with
  more rows than fit, the row viewport fills the remaining card height and scrolls (virtualization and the
  1,000-row bound are unchanged). Implementation may clamp the virtualized list's max height in the document
  view on layout; the observable result is the contract.
- The row uses the existing commands: Add = `AddCommand`, Remove = `RemoveCommand`, Duplicate =
  `DuplicateCommand`. Command enablement remains authoritative, so read-only sessions, the read-only-by-nature
  Default building block, the pinned void particle, and inherited unstable rows keep their existing disabled
  semantics unchanged. The keyboard `Delete` path remains `RequestRemove()` with its confirmation card; the
  visible Remove button uses the existing direct `RemoveCommand` (blocked deletes still show dependents and
  change nothing), matching the existing command/test surface.
- Automation names: `Add model object` (retained), `Remove selected model object`, `Duplicate selected model
  object`. Tooltips name `Ctrl+N`, `Delete`, and `Ctrl+D`.
- **Tab order:** forward `Tab` from the row list moves to Add when enabled, then through the other enabled action
  buttons in order, then to the detail pane's first actionable field. Disabled buttons are skipped; when no
  action is enabled (for example the Default building block), focus falls through to the detail as today.
- **Duplicate operations:** `SitesEditorViewModel` gains a `DuplicateCore` that adds one `CellSite` with a new
  id and unique name, copying coordinates, stability, and particle set through `AddCellSite`. The copy is
  flagged by the existing overlap validation until its coordinates are edited; no coordinate is silently
  changed. `DummiesEditorViewModel` gains a `DuplicateCore` that copies name (unique), fractional position, and
  marker through `AddDummyPosition`. Both are one undo entry and select the new row. All other master editors
  already implement add/remove/duplicate; `DefaultBuildingBlockEditorViewModel` stays read-only with disabled
  buttons.
- Keep one button set and one placement helper in the shared document view; the editor action-bar card
  (`ActionBarCard`) is removed with bulk charge.

**Nested and special list surfaces:**

- **Stable and unstable interaction filters** (`EnergyFilterTableView.axaml`, shared by both forms): the existing
  Add/Remove/Duplicate vertical stack beside the list is replaced by a horizontal Add/Remove/Duplicate row
  directly above the filter list (above the column-header row, left-aligned). Existing commands, names
  (`Add interaction filter`, etc.), keyboard scope, and validity rules are unchanged.
- **Cluster offsets** (`ClusterDetailView.axaml`): keep the "Offsets" heading; move the action row from above the
  list to directly under the list, horizontal, ordered Add, Remove, Duplicate, Up, Down (commands unchanged).
- **Chain positions** (`TransitionChainDetailView.axaml`): keep the heading; move Add, Remove, Up, Down from
  above the list to directly under the list. No Duplicate is added because a chain position is a pattern/index
  slot with a derived role, and duplicating a group slot is not a supported operation.
- **KMC reference path** (`KineticTransitionDetailView.axaml`): move the path action row (Add, Insert, Remove,
  Derive, Refresh) from above the list to directly under the list. No Duplicate because a duplicate point is a
  repeated-point validation error (`TRN014`).
- **Particle-set and state-change-group membership** (`ParticleSetDetailView.axaml`,
  `StateChangeGroupDetailView.axaml`): these are two-list membership transfer editors, not selection lists. The
  directional `Add →` / `← Remove` / move buttons stay between the source and ordered-member lists; no per-list
  Add/Remove/Duplicate footer and no member duplicate (duplicate member ids are invalid) is introduced.
- **Read-only/non-editable lists** (Default building block, P1 orbit/whole-structure rows, site-energy invalid
  entries, matrices) keep their current controls; they are not converted to an editable action row.
- **Sites and dopings tables** use the shared selection-card action row like every master-detail document.
- **Package A coordination:** Package A's design owns the shared `EditableListAction`/`ListActions` descriptor and
  the `EditableListContextMenu` mechanism; each owning editor/list view model exposes the same action descriptors
  the visible row renders from. Package B does not add a second action list or any context-menu XAML. Package B
  updates the affected `ListActions`/descriptors it owns (Sites/Dummies duplicate, filter/cluster/chain/KMC lists,
  and the removed bulk-charge/KMC features) and presents the visible buttons in the canonical order **Add, Remove,
  Duplicate** followed by any domain-specific commands (Up/Down, Insert/Derive/Refresh) so the visible set and
  context menu cannot drift. `Show usages` remains a toolbar/navigation action, not part of the three-button list
  row. Package A's main-table/context-menu action order should be reconciled to this same set during integration.

**Behaviour preservation tests** cover read-only buttons, blocked deletes, one-entry undo/redo, keyboard
gestures, named controls, and the one-tab-stop list. The selection-card footer naming in the interaction/visual
contracts is updated to the action row and the extended Tab order.

### 4.2 Particles — remove bulk charge

- Delete `ModelEditorActionBarViewModel.cs`; remove `ActionBar`, the `ActionBarCard` XAML, and the action-bar
  property/events from `ModelEditorViewModel` and `ModelEditorDocumentView`.
- Remove from `ParticlesEditorViewModel`: `ActionBar` construction, `BulkChargeError`, `HasBulkChargeError`,
  `SetChargeForSelection`, `ApplyBulkChargeText`, `SetBulkChargeError`, and the bulk-charge parsing/validation
  text. No model behaviour changes; `BulkEditComposer`, multi-select, and bulk delete remain.
- Update the 24A spec's bulk set-charge sentence and test-strategy wording, the particles user guide, and tests
  that referenced the bar (`ParticleEditorTests`, `EditorIntegrationTests`, `EditorCardLayoutTests`). A view
  assertion pins that no "Bulk set charge" control/action-bar card is rendered.

### 4.3 Redundant search controls

Remove the visible search text box and leave the drop-down directly in place (same `ComboBox`, same
`ReferencePickerViewModel` selection/validation/raw-id handling; the picker's options remain the drop-down
items because no search text is set). Automation names of the drop-downs and surrounding fields are unchanged.

| Surface / file | Removed control | Kept drop-down |
| --- | --- | --- |
| `OccupationExchangeDetailView.axaml` | `SitePicker.SearchText`, `SourcePicker.SearchText`, `TargetPicker.SearchText` boxes | Occupation-exchange site / source particle / target particle combos |
| `DopingDetailView.axaml` | `PrimaryPicker.SearchText`, `DependentPicker.SearchText` boxes | Doping primary exchange / dependent exchange combos (and Clear dependent) |
| `TransitionChainDetailView.axaml` | per-position `GroupPicker.SearchText` box | Chain position group combo |
| `KineticTransitionDetailView.axaml` | `ChainPicker.SearchText` box | Kinetic transition chain combo |
| `MetropolisTransitionDetailView.axaml` | `ChainPicker.SearchText` box | Metropolis transition chain combo |

The KMC/MMC site/reverse pickers have no search boxes today and stay drop-downs; the KMC path site picker and
auto-fill picker disappear with their features (§4.4).

**Kept deliberately:** the cell-site particle-set picker search (`CellSiteDetailView.axaml`) and the state-change
donor/acceptor picker searches (`StateChangeDetailView.axaml`) are not in the audit list; their option counts
can be larger (site/set changes, particles), and the shared `ReferencePickerViewModel` remains searchable for
them, the space-group catalog search, the model-table search, the site-energy filter, and the Validation
filters. Removing those is a separate follow-up if requested.

Tests add a headless assertion per changed view that the removed automation names/placeholders are absent, the
combo remains present and enabled, and selecting an option still reaches the same view-model property.

### 4.4 KMC transitions

- **Remove Auto-fill from sites:** delete the auto-fill card in `KineticTransitionDetailView.axaml` and from
  `KineticTransitionDetailViewModel` the source-site picker, source-site list/selection, add/remove/clear
  commands, `AutoFillFromSites` method, command notifications, and their tests. Delete the now-unused
  `KineticSiteChoiceViewModel.cs`. Keep Add/Insert/Remove/Derive/Refresh and the preview/validation gate.
- **Remove Use site:** remove the path-point site picker and Use site button from the point template and from
  `KineticPathPointViewModel` the `SitePicker`, `UseSiteCommand`, and `UseSite` method. Points are entered as
  the three expression-capable fractional fields; resolution, stability glyph/word, and site name still come
  from the shared preview/path resolver. `SetSites`/the site list stay so `SiteName` can resolve owning sites.
- **Reference-path point layout:** each point row is an index column plus a two-column body:
  `32,4*,1*` with 6 px column spacing. The left body cell holds the three `a/b/c` vector fields (`*,*,*`) and
  occupies ~80 % of the body width; the right body cell is the stability/actual-site block directly to the
  fields' right on the same row: stability glyph + word and resolved site name (with a text alternative; never
  colour alone). The per-point field error sits below the fields. At narrow detail widths the stability/site
  text wraps/trims with the full information preserved in the accessible text; fields keep usable widths.
- **Layout tests:** a headless test asserts the vector-field container is ~80 % of the body width (ratio 0.8
  ±0.05), its right edge precedes the info block's left edge, and the info block shares the fields' vertical
  band (not below them); a view test finds no Auto-fill section and no Use-site/site-picker controls; the path
  mechanics tests cover expression entry after periodic-image edits without Use site/Auto-fill.

### 4.5 MMC transitions

- Remove the success-styled same-site notice `Border` from `MetropolisTransitionDetailView.axaml` and remove
  `SameSiteExplanation`, `HasSameSiteExplanation`, and `IsSameSite` from
  `MetropolisTransitionDetailViewModel` together with their change notifications.
- A same-site exchange remains legal by design: it produces no warning/error, keeps `CanApply` true when the
  form is otherwise valid, and commits through the existing typed update. Update the MMC tests to assert that a
  same-site selection has no notice in the rendered view, no error/warning, and still applies; update the 24B
  spec, UI architecture/interaction/visual contracts, and the MMC user guide/tutorial wording.
- Remove the chain search box per §4.3.

### 4.6 State changes — Derived facts `none`

- Keep `StateChangeDetailViewModel.Badges` as the raw derived facts (existing badge tests and semantics stay).
  Add a display list (`DerivedFacts`) that returns the derived badges when non-empty and a single `none` entry
  when empty; notify both when recomputed. `StateChangeDetailView.axaml` binds the derived-facts `ItemsControl`
  to `DerivedFacts`, so the existing badge chip template renders `none` when nothing is derived.
- Tests: a unit test creates a state change whose donor/acceptor pair derives no badge (for example two
  ordinary authored particles) and asserts `Badges` is empty while `DerivedFacts` is `["none"]`; a headless
  view test selects that change and asserts the named `State-change derived badges` list shows the `none`
  entry. Existing void-acceptor/void-donor/charged-vacancy/self-change badge tests stay green.

### 4.7 Dopings

**Charge-compensation default (`DopingEditorViewModel.AddCore`):**

- Keep the existing refusal when there is no occupation exchange. Select the first occupation exchange as the
  primary exchange (existing behavior). Search the remaining exchanges for the first one whose derived charge
  delta (`target - source`) is non-zero and has the opposite sign to the primary delta (the same relation the
  Core `LAT009` check states).
- When found, create the new doping at the next priority with `DependentExchangeId = dependent.Id` and
  `ChargeCompensation = true`; the detail's checkbox is checked and the derived ratio is populated. When no
  compatible opposing exchange exists, create the doping with `DependentExchangeId = null` and
  `ChargeCompensation = false`: the Core validator requires that shape (`LAT008`), and a model/validator change
  is out of scope. Add still succeeds with one undo entry and selects the new row.
- Duplicate continues to copy the source doping's values (including compensation); only Add gets the default.
  Tests cover both the normal compatible-pair case (ceria samples: new doping is compensated with the compatible
  dependent and checked in the detail) and the one-exchange fallback (unchecked, Add succeeds). Existing
  add/duplicate/undo/read-only tests are updated for the default.

**Two-column preview (`DopingEditorAuxiliaryView.axaml`):**

- The edit-error banner stays full width at the top. Below it, a two-column `Grid` with
  `ColumnDefinitions="2*,3*"` and a 16 px gap:
  - **Left — preview controls:** source template selector and its no-template caption; supercell A/B/C; the
    per-doping fraction inputs; the job-count simulation selector (a selectable control, labelled as the
    job-count scope); input error; Compile to preview / Preview / Cancel and preview status.
  - **Right — actual preview:** the doping sequence (read-only), preview diagnostics, Applications table,
    remaining populations, positions/charges/neutrality, and the job-count results plus job-count diagnostics.
- The read-only application table keeps its columns and automation names; because its fixed columns can exceed
  the right column at the recorded centre width, it is wrapped in a non-focusable horizontal `ScrollViewer`
  with the standard `scroll-gutter-bottom` so no value is clipped at 900×600 or 1200×800. The auxiliary card's
  vertical `scroll-gutter-right` wrapper, row minima, splitter, and all existing automation names/read-only
  behaviours stay.
- Tests: a headless layout test at 1400×1000 (and a 1200×800 check) asserts the named controls column is left of
  the named results column, controls and results overlap in the vertical band (not stacked), all existing
  control/output automation names remain, and the application table's horizontal scroll surface/ gutter keeps
  its content reachable. `DopingAccessibilityTests` continues to name-check every interactive control and text
  alternative.

**Horizontal splitter gap (`ModelEditorDocumentView.axaml`/`.cs`):**

- The editor root currently uses `RowSpacing = EditorCardGap` (4 px) around every row, including both sides of
  the 5 px horizontal splitter row, so the realized gap between master detail and auxiliary card is
  4 + 5 + 4 = 13 px versus the 4 px vertical card/splitter gap. Set root `RowSpacing = 0`; preserve the 4 px
  gap between the top card stack and the master-detail row with a 4 px bottom margin on `TopCardStack` (for both
  placements). The bottom-placement rows have no extra spacing, so the master/auxiliary gap is exactly the 5 px
  focusable row splitter (comparable to the 4 px vertical splitter/card gap).
- `DopingLayoutTests` keeps the 1:1 stars, 5 px splitter, row minima, drag/keyboard resize, clamp, collapse, and
  scroll assertions, and adds a realized-gap assertion (`auxiliaryTop - masterBottom` is 5 px, ≤ 6 px) plus the
  preserved 4 px top-stack gap; `EditorCardLayoutTests` updates its root-spacing assertion and keeps the 4 px
  card rhythm checks.

### 4.8 Validation console column balance

- `ProblemsView.axaml`: define one shared column policy for the header row and the item row; replace the
  header's fixed `Path Width="150"` and row's `150` with a flexible `Path` column equal to `Message`:
  `Severity 60 | Code 70 | Message * | Path * | Source 80` (same definitions in header and row). At the default
  console width both flexible columns receive equal width (the path column is no longer fixed at 150 px, about
  225 px each at 1200); at the 900×600 minimum both remain positive and aligned. The header and row columns are
  test-pinned equal, with path width > 150 px at 1280 and header/row alignment at both widths.
- No shell region, layout fraction, console tab, filter, sorting, navigation, help, or context-menu behaviour
  changes. `ProblemsView.axaml` is also flagged in the conflict map because Package C may touch console
  typography/contrast.

### 4.9 Unstable radial-shell heading placement

- `UnstableEnvironmentDetailView.axaml` currently places the `Radial shell` heading in the summary column beside
  the diagram, while `StableEnvironmentFormView.axaml` places the heading above its diagram. Move the unstable
  heading to the same position above the diagram (keeping the existing summary text and caption beside/below the
  diagram as appropriate) so the two energy surfaces match. Only the unstable detail view's heading placement
  changes; Package C's ring-line/contrast work is untouched.
- Tests: extend the existing unstable energy layout/render tests with a bounds assertion that the `Radial shell`
  heading top precedes the ring-diagram control top and its left aligns with the diagram card; this fails before
  the move and protects the consistency fix.

## 5. Interfaces and contracts

- No new public API; all edited types are internal to `Mocassin.App.ViewModels`/`Mocassin.App.Views`.
- No new dependency, package, format, schema, diagnostic code, or settings field.
- All edits continue through `ProjectEditCoordinator` and typed `ProjectEditor` operations:
  `AddCellSite`/`AddDummyPosition` for duplicates, `AddDoping`/`UpdateDoping` for dopings, existing operations
  for all unchanged edits.
- One change is one undo entry; rejected edits change nothing; read-only sessions disable every new visible
  button and keep the banner.
- The UI interaction contract's model-editor rules are updated for the list action row, Tab order, and the
  removed Use-site/same-site/search controls; the visual contract's model-editor card rules are updated for the
  action row, two-column doping preview, and splitter gap.

## 6. Test plan and evidence

The following named tests are the acceptance evidence. Each new layout/absence guard is checked red against the
pre-change tree (the new test fails before the implementation), then green; focused `dotnet test --filter`
commands are used during iteration and `./tools/verify.sh all --require` runs once at the final freeze.

| Area | Test file / test (new or changed) | Assertion / red evidence |
| --- | --- | --- |
| Shared list action row | `EditorCardLayoutTests` updated/new tests | Add/Remove/Duplicate present in order directly under the row list within one card gap; short list keeps action row near rows, not card bottom; long list fills/scrolls; new actions named and command-bound; no ActionBarCard; red before: only Add at bottom. |
| Shared tab/keyboard/read-only | `EditorKeyboardTests`, `EditorReadOnlyTests` updated | Tab from list visits enabled Add → Remove → Duplicate then detail; disabled read-only/building-block/void paths skip/disable; Ctrl+N/D/Delete unchanged; red before: only Add footer. |
| Sites/Dummies duplicate | `CellSiteEditorTests`, `DummyPositionTests` new tests | Duplicate creates a new id/unique name/copied fields as one undo entry and selects it; site overlap is flagged until coordinates change; red before: DuplicateCommand is a no-op. |
| Particles bulk charge removal | `ParticleEditorTests` updated; view assertion in `EditorIntegrationTests`/`EditorCardLayoutTests` | No action bar/bulk-charge property/control; multi-select bulk delete still one undo entry; red before: ActionBar and "Bulk set charge" present. |
| Filter/cluster/chain/KMC list placement | `EnergyStableEditorTests`/`EnergyClusterEditorTests` and `EditorListActionLayoutTests` (new) | Filter action row horizontal above the list; cluster/chain/KMC action rows directly under their lists; names/commands preserved; red before: beside/above lists. |
| Redundant search removal | View tests in occupation-exchange, doping, chain, KMC, MMC suites (new assertions) | Removed search boxes absent by automation name/placeholder; drop-down remains and selection works; red before: boxes present. |
| KMC removal and layout | `KineticTransitionEditorTests` updated | No Auto-fill/Use-site controls or commands; expression path route matches the sample after periodic edits; point fields ~80 % with stability/site info directly right and same vertical band; red before: controls present/full-width fields. |
| MMC notice removal | `MetropolisTransitionEditorTests` updated | Rendered view has no legal-same-site notice; same-site selection has no error/warning and applies; red before: notice present/properties exist. |
| State-change Derived facts | `StateChangeEditorTests` + view test updated | Empty derived facts display `none`; non-empty facts unchanged; raw `Badges` semantics preserved; red before: blank list. |
| Doping compensation default | `DopingEditorTests` updated + fallback case in `DopingEditorGuardTests` | Compatible-pair Add sets compensation true and compatible dependent, one undo, detail checked; one-exchange project falls back to valid uncompensated Add; red before: unchecked/always false. |
| Doping preview layout | `DopingLayoutTests`, `DopingAccessibilityTests` updated/new layout test | Controls column left of results column and vertically overlapping; sequence/results right; job-count selector left; applications table horizontally scrollable with gutter; names/text alternatives preserved; red before: single stacked column. |
| Doping splitter gap | `DopingLayoutTests` updated | Master/aux auxiliary realized gap is 5 px (≤6), top-stack gap remains 4 px; existing rows/minima/drag/keyboard/scroll assertions pass; red before: 13 px gap. |
| Validation console balance | `ValidationSurfaceRenderTests` or new `ProblemsLayoutTests` | Header/row column definitions and realized widths equal; Message and Path share flexible width; path > 150 at 1280; aligned at 900×600; red before: fixed 150 path. |
| Unstable radial-shell heading | Existing unstable energy layout/render test (updated/new bounds assertion) | Heading bounds top precede ring diagram top and align with the diagram card; red before: heading sits beside the diagram. |
| Preservation sweeps | Existing `EditorAccessibilityTests`, `LatticeAccessibilityTests`, `EnergyAccessibilityTests`, `*UndoTests`, `*ReadOnlyTests`, `TransitionEditorAcceptanceTests`, `LatticeEditorAcceptanceTests`, `DopingPreviewAcceptanceTests`, `ModelTable*` | All existing names, focus, undo/redo, read-only, blocked-delete, virtualized-table, and acceptance tests remain green; affected assertions are updated only for intentionally changed wording/controls. |

The PR-medium screenshot tests currently assert capture dimensions rather than pixel similarity; layout changes
are pinned by the headless geometry tests above. If the baseline workflow is run, only the affected captures
(model editors, KMC path, energy filters, Validation console) need regeneration; no new screenshot test is
required.

## 7. Documentation to update in the implementation change

Normative pages (always-code; builder path, completion review):

- `dev/docs/specifications/spec-24a-model-editors-particles-and-structure.md` — remove bulk set-charge from the
  particle editor/test strategy; state the shared list action row (Add/Remove/Duplicate) and the kept
  multi-select/bulk delete.
- `dev/docs/specifications/spec-24b-model-editors-transitions.md` — remove Use site, Auto-fill from sites, and
  the same-site explanation from scope/design/test strategy; record the reference-path layout, derived-facts
  `none`, redundant-search removal, and list action row.
- `dev/docs/specifications/spec-25-model-editors-energy-lattice-simulations.md` — record filter action row
  placement, doping compensation default, two-column preview, and the splitter gap in the implementation-status
  and design/test sections as applicable.
- `dev/docs/specifications/README.md` (only if the status summary repeats a changed sentence; avoid unnecessary
  churn).
- `dev/docs/development/ui-architecture.md` — update the particles/editor-framework, KMC, MMC, doping, search
  picker, and action-row descriptions; remove the same-system claims for Use site/Auto-fill/notice/bulk charge.
- `dev/docs/development/ui-interaction-contract.md` — replace the selection-card footer Add rule with the
  Add/Remove/Duplicate action row and extended Tab order; remove Use-site/same-site-explanation wording; keep
  splitter minima/keyboard rules and add the horizontal gap rule.
- `dev/docs/development/ui-visual-contract.md` — update §7.9 from the fixed Add footer to the action row under
  the list; remove the MMC same-site success card claim; describe the two-column preview and the splitter gap;
  leave Package C's colour/typography rules untouched.

User-facing docs:

- `docs/user-guide/particles.md` — remove bulk charge from editor and read-only lists; mention the list actions.
- `docs/tutorials/ceria-kmc.md` and `docs/user-guide/transition-kmc.md` — replace Use site/Auto-fill instructions
  with expression entry; keep Derive/preview guidance.
- `docs/user-guide/transition-mmc.md`, `docs/user-guide/transitions.md` — remove "explains the same-site
  explanation" wording while keeping same-site legality.
- `docs/user-guide/lattice.md` — note new dopings default to compensation when a compatible pair exists and the
  two-column preview if described.

## 8. Shared-file coordination risk map

| Path / test | Package B use | Coordination note |
| --- | --- | --- |
| `Editors/ModelEditorDocumentView.axaml(.cs)` | Action row, content-height list, splitter gap, remove ActionBarCard | Highest conflict risk: Package A may add list context menus/shared interactions here; Package C may touch card/typography styles. Package B makes only the layout/command changes above. |
| `Editors/ModelTableSurface.axaml(.cs)` | If the list-height clamp lives here; list/drop-down behavior unchanged | Package A/context menus may touch `ModelTableSurface`; coordinate property names/tests. |
| `Editors/Energy/EnergyFilterTableView.axaml` | Filter action row above list | Package A context menu may target filter list; Package C contrast/typography may touch `EnergyFilterTableView` surfaces. |
| `Editors/Energy/Clusters/ClusterDetailView.axaml` | Offset action row below list | Package C contrast/typography; Package A context menu. |
| `Editors/Transitions/Kmc/KineticTransitionDetailView.axaml` | Remove Auto-fill/Use site/search; point layout; action row | Package C contrast/typography in kinetic path; coordinate. |
| `Editors/Transitions/Mmc/MetropolisTransitionDetailView.axaml` | Remove notice/search | Package C matrix contrast (not touched by B). |
| `Editors/Transitions/Chains/TransitionChainDetailView.axaml` | Remove position search; move action row | Package C matrix contrast; no B matrix changes. |
| `Editors/Lattice/DopingEditorAuxiliaryView.axaml` | Two-column preview | Package C contrast/typography; coordinate. |
| `Editors/Lattice/DopingDetailView.axaml`, `OccupationExchangeDetailView.axaml` | Remove search boxes; action row shared | Package C contrast; no theme/token edits by B. |
| `Consoles/ProblemsView.axaml` | Shared flexible Message/Path columns | Package C typography/contrast may touch this view; no shell/token edits by B. |
| Shared tests (`EditorCardLayoutTests`, `EditorKeyboardTests`, `EditorReadOnlyTests`, `EditorIntegrationTests`, `EditorAccessibilityTests`, `DopingLayoutTests`, `KineticTransitionEditorTests`, `MetropolisTransitionEditorTests`, `StateChangeEditorTests`, `Energy*Tests`, `ValidationSurfaceRenderTests`) | Updated assertions | Package A/C may also update visual/accessibility/layout expectations; rebase/merge and keep the shared command/name contracts. |

Package C's frozen design touches several of the same views for headings/tokens/labels while keeping layout
structure out of scope: `ModelEditorDocumentView.axaml` (void `DetailMessage` top placement and heading styles),
`ModelTableSurface.axaml`/`.cs` (sort-indicator header content), `DopingDetailView.axaml` and
`OccupationExchangeDetailView.axaml` (shortened labels `Primary`/`Dependent`, `Source`/`Target`),
`DopingEditorAuxiliaryView.axaml` (heading classes), `KineticTransitionDetailView.axaml` and
`ClusterDetailView.axaml` (heading classes), and `StateChangeDetailView.axaml` (heading class). Package B must
preserve those edits when merging: B's button rows, removed search boxes, two-column preview, and splitter gap
must coexist with C's heading/label/token changes; B does not revert or duplicate C's contrast/typography work.
Package A also touches the editor framework for tooltips/context menus (`ModelTableSurface`,
`ModelEditorDocumentView`, `EnergyFilterTableView`, `ClusterDetailView`, `TransitionChainDetailView`,
`KineticTransitionDetailView`, `ParticleSetDetailView`, `StateChangeGroupDetailView`) and descriptor metadata, so
the implementation merge should rebase B after A/C or merge `main` once their changes land and re-run the shared
editor suites.

## 9. Risks

| Risk | Mitigation |
| --- | --- |
| List-height/action-row layout breaks virtualization or the 1,000-row test | Clamp the existing virtualized list's available height rather than replacing it; keep the header/search/list/actions structure and run `ModelTableSurfaceTests`, `EditorPerformanceTests`, and the long-list geometry guard. |
| New shared action buttons regress read-only/blocked-delete/undo | Bind the existing commands only; extend read-only, blocked-delete, undo, and keyboard tests; no new parallel remove/duplicate semantics. |
| Sites duplicate creates an overlapping site | Copy fields only through `AddCellSite`; existing overlap validation flags the copy until moved; test the inline overlap and one undo entry; never auto-shift coordinates. |
| Doping compensation default cannot form a valid pair | Choose a compatible opposing dependent exchange when one exists and fall back to the Core-valid uncompensated shape otherwise; tests cover both paths; no validator change. |
| Two-column preview clips at recorded widths | Equal/fixed-fitting column split with horizontal scroll gutter on the wide Applications table; geometry test at 1400 and 1200; preserve all automation names and text alternatives. |
| Removed search boxes reduce focus stops/accessibility | Kept pickers remain keyboard-usable; tests check remaining controls are named and selection works; the picker framework stays intact for retained searches. |
| Shared-file conflicts with Packages A/C | Table in §8; keep B edits limited to the listed layout/command surfaces and avoid theme/token/site-preview changes. |

## 10. Assumptions and open questions for the design reviewer

Settled assumptions (please flag if any contradicts the audit intent):

1. "Directly under the list (not at the card bottom)" means the selection card does not stretch a short row list
   to the card bottom: the row viewport takes its content height up to the available card height, and the action
   row follows it; overflowing lists fill and scroll as before.
2. "Charge compensation checked by default" is implemented with a valid compatible dependent exchange when one
   exists; a project with no opposing exchange falls back to the valid uncompensated shape because Core
   `LAT008`/`LAT009` reject the alternative and no model/validator change is in scope.
3. The site particle-set search and state-change donor/acceptor searches are intentionally kept (not in the
   audit list; option sets can be larger), while the named occupation/doping/position/chain searches are
   removed.
4. Chain-position and KMC-path nested lists keep their domain command sets (no Duplicate) and move their action
   row under the list; dual-list membership transfer remains as-is.

Open coordination question: Package A's design defines shared `EditableListAction`/`ListActions` descriptors and
the context-menu mechanism. Package B will render the visible row from the same descriptors/commands and keep the
canonical visible order Add, Remove, Duplicate; Package A should confirm the context-menu action order/set is
reconciled to match (including the main-table `Add/Remove/Duplicate` order and the removed KMC auto-fill list)
and that `ListActions` ownership stays in the list-owning view models. Package B provides no context-menu code.
