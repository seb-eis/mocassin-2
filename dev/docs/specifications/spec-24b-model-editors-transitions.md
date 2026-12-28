# Spec 24B — Transition Editors

## Purpose

Make the transition model authorable from the GUI with the compiler's own semantics visible. A user must be able to
build state changes, groups, chains, KMC reference paths, and MMC exchanges, see why a mechanism is invalid at the
owning card/linker/path section, and see what the real compiler generates — without reading source code or running
the CLI.

## Scope

In scope: state-change and group editors with group creation through Add / `ProjectEditor.MakeStateChangeGroup`;
the visual chain builder (pattern picker, position cards, dynamic/static linkers, derived automatic inverse,
per-position donor/acceptor matrix preview); the KMC path editor (add/insert/remove/derive/refresh, expression
fields with a ~80 % vector-field column and adjacent stability/site information, non-colour stability coding, embedded
viewer preview, expanded count, ring/consecutive-unstable/endpoint warnings); the MMC editor (two-site chain, site A/B,
legal same-site exchange without a notice, exchange matrix); the summary and real-compiler rule preview; the
shared list action rows, redundant search removal, derived-facts `none` empty state, shared matrix control,
navigation domains, explorer subtree, and inspector use; usage-index
edges/domain correction, the embedded reusable viewer path preview, the usage-banner and open-combo corrections,
one additive Packages API, tests, and documentation.

Out of scope: **no new spec-24A feature or acceptance** (the 24A edits are framework seams; a missing feature stops
this specification); **no energy, lattice, simulation, parameterization, job-template, build, 3D, run-monitoring,
results, or analysis UI** (the compile preview is an authoring aid, not the build); **no simulation editor or
navigation link**; **no new format, schema, version, CLI behavior, diagnostic code, manifest, or dependency**; **no
`Mocassin.Compilation` reference on the app or type in the new public signature**; **no new 3D path rendering**; and
**no cascade deletion beyond `ProjectEditor`** (site deletion stays blocked-with-dependents).

### Original reference

- State changes (donor/acceptor), groups ("make group"), chains (a connector string parsed into dynamic/static),
  MMC transitions (chain plus two sites), and KMC transitions (chain plus reference path vectors).
- Validation is a separate "Model Validator" console tab; transition editors do not show inline errors and have no
  undo/redo.
- The transition summary in the original shows counts from a separate compile/preview tool.

**Preserved intents:** donor/acceptor pairs with void as a valid acceptor; groups as ordered role sets with group
creation through Add / `ProjectEditor.MakeStateChangeGroup` (and the method-level `MakeGroupFromSelection`); the
chain as an ordered card sequence with visible linkers; the reference path as an ordered point list with stability
coding; a per-transition compile/preview view.

**Corrected:** inline validation at the owning card/linker/path section; occupation matrices and expanded path
counts from the same preview service the CLI uses; the rule preview runs the real compiler; every edit is undoable
through one coordinator.

## Design

### 1. Position in the shell

This specification registers five document kinds and their navigation domains and fills framework seams without
changing the editor surface.

| Seam | Use here |
| --- | --- |
| `DocumentKinds` | add `model.stateChanges`, `model.stateChangeGroups`, `model.chains`, `model.kmcTransitions`, `model.mmcTransitions` |
| `ModelEditorDescriptor` / `ModelEditorDomains` | add five transition descriptors; split the static list (§1.1) |
| `INavigationTargetProvider` / `ModelEditorNavigationTargetProvider` | `stateChange`, `stateChangeGroup`, `chain`, `kineticTransition`, `metropolisTransition` domains; the 24A provider keeps only `AllModel` |
| `IExplorerNodeProvider` / `ModelEditorExplorerNodeProvider` | a `Transitions` root with five domains; the `Model` node keeps only its five children |
| `IInspectorContributor` / `ModelEditorDocumentViewModel.CreateInspector` | reuse the shared usage/severity summary; no custom transition inspector. Key facts live in the detail-pane summary (§7) |
| `ModelEditorViewModel` / `ModelTableSurface` / `ReferencePickerViewModel<T>` / `NumericExpression` / `ModelUsageIndex` | reused; the usage index gains transition-graph edges |
| `ProjectEditCoordinator.Apply` | only write path; every transition edit is one typed `ProjectEditor` operation and one undo entry |
| `ValidationCoordinator` | domain diagnostics filtered by `ModelPath.Domain`; no second pipeline |
| `AddMocassinModelEditors` | extended with five factories, transition providers/registrar, `ITransitionPreviewService`, `TransitionPathValidator`, and the `TransitionRulePreviewService` singleton |

**Domain navigation is the explorer, not a tree or nested tabs.** Each transition domain is its own document tab,
opened on demand from the explorer or navigation; there is no "Transitions" document with an inner domain selector.
All five use the master-detail `ModelEditorDocumentViewModel`; the delivered structure form is not reused.

#### 1.1 Static descriptor split

The 24A providers and command registrar consume the static `ModelEditorDomains.All`, not the injected factory list.
`NavigationService.ValidateProviders` throws when two providers claim the same project scope and domain. This
specification therefore splits the static list rather than appending to `All`:

- `ModelEditorDomains.AllModel` — the five 24A descriptors (`Particles`, `ParticleSets`, `StructureEditor`, `Sites`,
  `DummyPositions`).
- `ModelEditorDomains.AllTransitions` — the five 24B descriptors.
- `ModelEditorDomains.All` — the concatenation, used only by `Find(domain)` lookups, never by a provider that claims
  domains.

`ModelEditorNavigationTargetProvider.Domains`, `ModelEditorExplorerNodeProvider.CreateNodes`, and
`ModelEditorCommandRegistrar.Register` each receive the set they own. Registration creates two navigation providers,
two explorer providers, and **two command registrars** (one per set); `AppHost` iterates
`GetServices<ModelEditorCommandRegistrar>()` instead of resolving one, so 24A commands are not dropped. The
navigation provider still receives the full factory list and resolves by its own domain set.

The usage-index/domain correction is the same class of framework edit: existing 24A cases stay green, and new cases
cover group→state-change, chain→group, transition→chain, reverse-link, and the real
`kineticTransition`/`metropolisTransition` domains.

### 2. State changes and groups

**State-changes document** (`model.stateChanges`)

- Columns: name, donor, acceptor, direct group count, severity badge. The count is the number of
  `StateChangeGroup` objects containing the state change; chains and transitions are reached through groups and
  appear in the cascade confirmation, not the column.
- Donor and acceptor are particle reference pickers showing symbol and charge. The implicit void particle is
  selectable in both; void is the normal acceptor, and a void donor is allowed only as an explicit reverse vacancy
  pair and warns with `TRN004` when the acceptor is charged.
- Derived badges, not new fields: "void acceptor", "void donor (explicit reverse pair)", and "charged vacancy" (the
  selected particle is a vacancy with non-zero charge). The transition model has only `DonorParticleId` and
  `AcceptorParticleId`; "vacancy pair"/"unstable pair" columns do not exist and must not be added. The raw badge
  list stays empty when nothing is derived; the detail's derived-facts display list renders a single `none` entry
  in that case.
- Inline validation:
  - both donor and acceptor void — **error** `TRN003` at the donor/acceptor fields;
  - void donor with charged acceptor — **warning** `TRN004` at the acceptor;
  - duplicate or empty name — **error** `TRN017` at the name;
  - donor equals acceptor is **not** a state-change-row diagnostic. `TRN002` is emitted by
    `TransitionModelValidator.ValidateSpectatorPositions` at the owning `chain`/`groupIds` only when the position
    is not an interior stable spectator with unstable neighbours. The row shows an informational "self change"
    badge and explains that it is valid only at such a position; it does not claim `TRN002`.
- Delete is blocked with the direct group dependents and a "Show usages" action. The Core
  `RemoveStateChange(..., removeDependents: true)` cascade is offered only as an explicit, confirmed action that
  lists the would-be groups, chains, transitions, and reverse-link dependents first. The cascade is one
  `ProjectEditor` operation and one undo entry.

**Groups document** (`model.stateChangeGroups`)

- Columns: name, member count, direct chain count.
- Detail: ordered members (order is semantic and never re-sorted), add/remove/move up/down. The shared
  selection-card action row **Add** creates a group through one
  `ProjectEditor.MakeStateChangeGroup(..., name, stateChangeIds)` call and one undo entry; no modal dialog is
  required.
- Mixed physical and charge-exchange members → error `TRN006`; mixed stable-role and unstable-role members → error
  `TRN025`; empty group → error `TRN005`; duplicate name → error `TRN017`.
- Delete is blocked with direct chain dependents; the `removeDependents` cascade is offered only with a confirmation
  listing would-be chains, transitions, and reverse links, as one undo entry.

### 3. Chain builder

**Chains document** (`model.chains`)

- Pattern picker: `Metropolis2`, `Migration3`, `Interstitialcy5`, `Interstitialcy7`, `Vehicle5`, `Vehicle6`,
  `Custom`. The pattern enum and validator fix position and linker counts:

| Pattern | Positions | Linkers |
| --- | --- | --- |
| `Metropolis2` | 2 | `D` |
| `Migration3` | 3 | `D, D` |
| `Interstitialcy5` | 5 | `D, D, D, D` |
| `Interstitialcy7` | 7 | `D, D, D, D, D, D` |
| `Vehicle5` | 5 | `D, S, S, D` |
| `Vehicle6` | 6 | `D, D, S, D, D` |
| `Custom` | 2–8 | all-`D`, or `D+ S+ D+` with `D S D` middle rejected |

- Choosing a pattern shows an inline confirmation of position count, linker sequence, and derived automatic-inverse
  value. If the new pattern needs a different count, Apply stays disabled until cards match; the editor never pads
  with empty groups or silently drops cards. The rewrite is one `UpdateTransitionChain` and one undo entry.
- **Position cards** in order, one per chain position, each with a group reference picker and a derived role label:
  `start`, `end`, `spectator` (interior stable), `unstable` (from the built-in stability sequence), or `custom
  position` for `Custom`. Role is derived from pattern/index, not a user field. Cards are reorderable only for
  `Custom`; built-in positions are fixed.
- **Linkers** between cards: dynamic/static, read-only for built-in patterns, editable for `Custom`. The custom
  grammar is validated by `TRN009`; the error is shown on the linkers section because the diagnostic names
  `linkers` without an item index. The form check marks the count field when card/linker count is wrong. `TRN007`
  (count mismatch), `TRN008` (pattern position count), `TRN021` (unknown group), and `TRN017` (duplicate name) are
  shown on the owning section the same way.
- **Automatic inverse is derived, not a toggle.** `TransitionChain.GeneratesReverse` is true exactly for
  `Metropolis2` and `Migration3` and false for every other pattern; the validator emits `TRN024` otherwise. The
  editor shows a read-only "Automatic inverse: yes/no (derived from pattern)" with an explanation. A loaded
  project whose stored value disagrees offers an explicit "Set derived value" repair (one update, one undo entry);
  it never rewrites on load.
- **Occupation-matrix preview.** For a chain bound to at least one KMC or MMC transition, the editor calls
  `TransitionPreviewService.TryCreatePreview` for one bound transition (a picker if several) and renders
  `TransitionPreview.StateChangeMatrices`. The delivered value is **one dense donor/acceptor matrix per chain
  position**, built as `matrix[donorIndex * ParticleOrder.Length + acceptorIndex]`; it is not an S0/S1/S2 matrix
  triple. The matrix control labels **both axes** by `TransitionPreview.ParticleOrder` and each matrix by position.
  `ParticleOrder` is authored particles in ascending id order with implicit void **last**; the editor never
  re-sorts or relabels it and does not confuse it with the compiled particle table (void first). With no bound
  transition the panel explains that matrices need a KMC or MMC transition and shows the group-role skeleton; the
  editor never computes matrices itself. The chain preview requests `(1,1,1)` counts; displayed one-cell matrices,
  `ExpandedPaths`, and `ExpectedRuleCount` do not depend on them.

### 4. Matrix data-shape control

One small presentation control:

- `MatrixViewModel` (`Mocassin.App.ViewModels/Editors/Matrix`) carries a title, row labels, column labels, and a
  grid of `MatrixCellViewModel` values with optional highlight and tooltip.
- `MatrixControl` (`Mocassin.App.Views/Editors/Matrix`) renders read-only by default with bordered cells, an
  automation name, and a **table** role through a custom automation peer. The MMC exchange preview and the 24B
  read-only matrix previews use that mode. Spec-25's site-energy matrix supplies an optional edit handler; it
  reuses the same control and adds a roving active cell and rectangular selection for cell editing.
- It is not a general table surface: the read-only previews have no selection, sorting, or editing; the editable
  site-energy mode has cell selection/editing but still no sorting or column policy and does not use
  `ModelTableSurface`. No package or control dependency is added.
- A headless test asserts the table role, name, row/column labels, and read-only cells; the editable mode adds
  active-cell, edit, and selection tests. If the pinned Avalonia version cannot expose the table role through a
  custom peer, implementation stops rather than shipping a different role.

### 5. KMC reference-path editor

**KMC transitions document** (`model.kmcTransitions`)

- Columns: name, chain, path length, expanded path count (advisory), stability-sequence summary, reverse-link count.
  Simulation references are not counted here; the compile preview reports `CMP009`.
- Detail: chain reference picker (kinetic-compatible chains only: not `Metropolis2` and not a two-position
  `Custom`, else `TRN023`), reverse-transition picker (same kind only; optional, `TRN018` warning when a complex
  transition has no explicit reverse and `TRN027` for an invalid/asymmetric link), and the path editor.
- **Path editor:** an ordered point list; each point row is `index | 4* vector fields | * stability/site info`
  with 6 px column spacing. The left cell holds the three expression-capable fractional fields and takes ~80 % of
  the body width; the right cell sits directly beside them on the same row and shows the stability glyph and word
  plus the resolved owning site (with a text alternative). The path action row (**Add, Insert, Remove, Derive,
  Refresh**) sits directly under the list. There is no site picker or automatic site entry and no auto-fill
  section; points are entered through the expression fields and resolved by the shared path resolver. The chain
  picker is a direct drop-down with no search box.
- **Stability coding is never colour-only.** Each point shows a glyph, the word (`stable`/`unstable`), and the
  resolved owning reference site; the embedded viewer marks the same stability via size/translucency/tag metadata.
  Data comes from
  `TransitionPreview.ResolvedPath`/`TransitionPathResolver`, not a re-derived symmetry calculation.
- Validate with shared services: `TransitionPreviewService` for expanded paths, advisory `ExpectedRuleCount` (before
  conservation filtering), and resolved path; `TransitionPathValidator` for `TRN010`–`TRN014`, `TRN020`, and
  `TRN028`; the Core `TransitionModelValidator` for `TRN018`, `TRN022`, `TRN023`, `TRN026`, `TRN027`, and chain
  rules. The editor shows validator diagnostics; it does not re-implement them. The preview requests `(1,1,1)`;
  displayed resolved path, expanded count, and matrices are one-cell data and do not depend on the counts.
- **Diagnostic navigation granularity.** Editor-owned form checks (unparseable expression, empty field, missing
  point, out-of-range value, reason Apply is disabled) mark the exact control. Validator-owned path diagnostics
  (length `TRN010`, endpoint `TRN011`, group stability `TRN012`, consecutive unstable `TRN013`, repeated point
  `TRN014`, unmatched `TRN020`, stability sequence `TRN028`) and chain diagnostics (`TRN002`, `TRN026`) arrive
  through `ModelPath` with `property = referencePath` or `groupIds` and **no item index**; they focus the owning
  path/position section and the message names the index. The editor does not parse messages, re-derive rules, or
  change the diagnostic contract.
- **Embedded path preview** uses an embedded `ViewerControl` fed by `TransitionSceneSource` with the editor's
  already-computed `TransitionPreview`, structure preview, transition reference, `Local` compact mode, and selected
  path indices; 3D orientation presets replace the old a–b/a–c/b–c 2D projection. `KineticPathProjectionControl`,
  `KineticPathProjectionBuilder`, and `KineticPathProjectionPointViewModel` are deleted; clicking a path point syncs
  the local path row and numeric/text alternatives remain authoritative. The viewer provides the same scene/camera
  fallback as 24A; a scene test covers the fixed
  structure/plane. Ring, consecutive-unstable, and endpoint problems list a navigation link to the path section.
- **Pre-apply gate.** `ProjectEditor` runs the Core structural validator, including `TransitionModelValidator`, but
  deliberately not the symmetry `TransitionPathValidator`. KMC and MMC details therefore run
  `TransitionPathValidator.Validate(candidate.Model)` synchronously on the candidate before committing; a candidate
  with an error is rejected and nothing commits. The 250 ms preview is display-only.

### 6. MMC editor

**MMC transitions document** (`model.mmcTransitions`)

- Columns: name, chain, site A, site B, reverse-link count.
- Detail: a `Metropolis2`-compatible chain picker (`Metropolis2` or a two-position `Custom`, else `TRN015`), site
  A/B reference pickers (stable sites only, else `TRN016`), the optional reverse-transition picker
  (`TRN018`/`TRN027`), and the exchange-matrix preview from `TransitionPreview` rendered by the shared matrix
  control. The chain picker is a direct drop-down with no search box.
- A same-site exchange (`Site A == Site B`) is legal by design: the editor shows no notice, warning, or error for
  it and still commits through the existing typed update.
- `TRN012` (a Metropolis chain position uses an unstable-role group) and the synchronous path-validation gate also
  apply.

### 7. Transition summary and compile preview

**Summary panel** (on KMC and MMC documents; the chain document has the matrix panel): chain pattern and position
count, `TransitionPreview.ExpandedPaths.Length`, `TransitionPreview.ExpectedRuleCount` labelled **before
conservation filtering**, derived automatic-inverse value, reverse-link state, validation state filtered by the
transition's domain/id, and — after a preview run — the compiler's actual collection/rule counts and its
**project-wide** `ProjectRejectedByMass`/`ProjectRejectedByCharge`/`ProjectRejectedByInvalidState` counters. The
counters cover every compiled collection, not the selected transition, and are labelled that way. Requested
`CellCountA/B/C` are `(1,1,1)` and are not shown as a supercell claim. The summary does not claim charge/mass
conservation from matrices alone; the compiler's project-wide counters are authoritative.

**Compile preview — "Run compiler preview":**

- Runs the **real** compiler over the current project snapshot through the additive `Mocassin.Packages` service
  (§9), then filters returned collections/rules by the selected transition's `TransitionRef`. It shows collection
  kind, direction and rule counts, per-rule state triplets as decoded particle ids (S0/S1/S2 per node, void shown
  as ∅), movement, charge-transport vector, rule id, and whether the rule is an automatic inverse.
- **The service compiles the whole project once.** The KMC/MMC editor owns a
  `TransitionCompilePreviewController`; it depends on an app-internal `ITransitionRulePreviewSource` whose
  production adapter calls the concrete Packages service. The source seam exists so the cache test can count calls;
  it is not a public library interface. The controller caches one `TransitionRulePreview` per immutable `Project`
  reference, so repeated previews of different transitions on the same snapshot do not recompile. A
  `ProjectChanged` edit/undo/redo/replace marks the cache stale and the panel says so; `Saved` does not invalidate
  it.
- **Unused transitions are reported honestly.**
  - If the compiler emitted `CMP009` for the selected transition, show that warning and explain that no simulation
    references it.
  - If the project has **no simulations at all**, the delivered compiler short-circuits the rule stage before
    `AddUnusedTransitionWarnings` and emits no `CMP009`. The panel says "No simulation references any transition;
    the compiler produced no rules" and does not claim a `CMP009`.
  - Otherwise, if the selected transition has no collection, say so and show compiler diagnostics.
  - There is no simulation link here; spec-25 adds the simulation editor and may add one.
- The run is explicit, cancellable, shows progress, and runs off the UI thread. A compile failure shows the
  compiler's diagnostics (code, message, path) without changing the project; the DTO has no compiler-stage field,
  so the panel does not claim a stage. The preview is advisory; the build in spec-26 remains authoritative.
- Before compiling, the service runs the pure `ProjectValidationService.Validate(project)` composition. If it
  reports errors, the service returns those diagnostics and does not invoke the compiler, avoiding an invalid
  snapshot. The composition is the same one the CLI uses, not a new validator.

### 8. Validation, navigation, commands, and framework corrections

- Diagnostics are filtered from the spec-23B validation state by `ModelPath.Domain`; the summary bar opens Problems
  and lists the domain's entries inline. `TRN019` is a `model` diagnostic and is not owned by a transition
  document; the Add command pre-checks the total instead.
- Navigation: `stateChange/<id>`, `stateChangeGroup/<id>`, `chain/<id>`, `kineticTransition/<id>`, and
  `metropolisTransition/<id>` support `Activate`, `SelectObject`, and `FocusProperty`; a stale id returns `null`
  and the shell reports it. The unknown-domain notice disappears for these domains once registered.
- Transition usage entries use the real domains `kineticTransition`/`metropolisTransition`, not the placeholder
  `transition`; a "Show usages" action from a particle or site to a transition resolves.
- Commands and gestures follow spec-24A: document-local gestures, global catalog only for opening editors and "Show
  usages". No new setting; `editorFraction` covers these documents and preview state is per-document, not
  persisted.
- **Framework corrections owned here:**
  - `ModelEditorViewModel.ShowUsages()` sets `SelectedUsages` but the banner is visible only for
    `HasBlockedDelete`. Add a selected-usages visibility state and bind the banner for either case, with a
    regression test clicking "Show usages" without first attempting a delete.
  - `EditorKeyGestures.ApplyOnEnter` intercepts an open `ComboBox` even though the interaction contract says an
    open combo commits the list item. Add the `IsDropDownOpen` guard and a headless test.
  - Row-drop and initial-focus assertions test 24A-only surfaces and are not required by a 24B acceptance criterion;
    they remain with the framework follow-up/spec-25.

### 9. Library change

One additive public API, because the GUI must show what the **real** compiler generates without referencing
`Mocassin.Compilation` from the app. The API lives in `Mocassin.Packages.Transitions` and its public signature uses
only Core/Contracts types; Compilation types are mapped internally.

```csharp
// Mocassin.Packages.Transitions (concrete service, no new interface)
public sealed class TransitionRulePreviewService
{
    public TransitionRulePreview Create(
        Project project,
        CancellationToken cancellationToken = default);
}

public sealed record TransitionRulePreview(
    string? ModelSignature,
    ImmutableArray<TransitionRulePreviewCollection> Collections,
    ImmutableArray<TransitionRulePreviewRule> Rules,
    ImmutableArray<Diagnostic> Diagnostics,
    int ProjectRejectedByMass,
    int ProjectRejectedByCharge,
    int ProjectRejectedByInvalidState);

public sealed record TransitionRulePreviewCollection(
    int Index,
    TransitionRef Transition,
    SimulationKind Kind,
    int DirectionCount,
    int RuleCount);

public sealed record TransitionRulePreviewRule(
    int Index,
    string RuleGeometryId,
    int CollectionIndex,
    int DirectionIndex,
    ImmutableArray<int> DirectionIndices,
    ImmutableArray<TransitionRulePreviewNode> Nodes,
    ImmutableArray<Fractional3> Movement,
    Cartesian3 ChargeTransportVector,
    bool IsInverse);

public sealed record TransitionRulePreviewNode(
    ParticleId State0Particle,
    ParticleId State1Particle,
    ParticleId State2Particle);
```

- **Mapping.** The service creates a stateless `ModelCompiler`, runs the pure `ProjectValidationService.Validate`
  first, and on success compiles the whole project with default options. It maps every
  `CompiledModel.Transitions.Collections` and `Rules` entry once; the app selects collections by `Transition` and
  joins rules by `CollectionIndex`, which lets one compile serve every transition on the snapshot. Each rule's
  `Nodes` decodes the published six-bit-per-node `CompiledJumpRule.State0/State1/State2` through
  `CompiledModel.Particles` into `ParticleId`; an out-of-range code is a contract violation and throws
  `InvalidOperationException`. Raw codes stay in `CompiledJumpRule` and are not exposed.
- **Failure shape.** `ModelSignature` is `null` when no compiled model exists (validation or compiler failure) and
  `Diagnostics` carry code, message, and `ModelPath`. There is no compiler-stage field; the panel does not claim a
  stage.
- **Project-wide counters.** The three rejection counters cover every compiled collection, not the selected
  transition; the panel labels them project-wide.
- **No I/O, deterministic.** The service writes nothing, applies no parameterization, and is deterministic for a
  given snapshot. Cancellation is passed to the compiler and throws `OperationCanceledException`; no partial result
  is returned. The app wraps the concrete service in the internal `ITransitionRulePreviewSource` for its cache/test
  seam; that interface is not part of the public API.
- **No interface.** One concrete consumer; a second consumer must justify an interface then.
- **API gate.** `Mocassin.Packages/PublicAPI.Unshipped.txt` gains the types and members; `verify.sh api` must pass
  (ApiCompat is additive-only, so the baseline is unchanged). The new surface needs XML docs.
- **Boundary guard.** A Packages test reflects over the public `Mocassin.Packages.Transitions` surface and fails if
  any signature mentions `Mocassin.Compilation`. The app's existing no-CLI/no-Compilation reference test and the
  ViewModels project references stay unchanged.
- **Rejected alternatives:** deferring the preview to spec-26 (drops the promised real-compiler outcome); exposing
  `CompiledJumpCollection`/`CompiledJumpRule` (leaks Compilation types); putting the service in
  `Mocassin.Compilation` and referencing it from the app (violates dependency direction); adding a
  `CompilationOptions` parameter (leaks a Compilation type and is unnecessary).

### 10. Design decisions

| ID | Decision | Rationale |
| --- | --- | --- |
| D-1 | Domain navigation is the explorer; each transition domain is its own tab (no tree, no inner selector, no nested tabs) | Flat domains have different columns/editors; the layout prototype rejected a tree and a second tab level |
| D-2 | State-change tables show derived badges, never new model fields for vacancy/unstable pairs | The model has only donor/acceptor; new fields would be a format change and a silent physics decision |
| D-3 | The matrix preview shows one donor/acceptor matrix per chain position with `ParticleOrder` on both axes; void is last and never re-sorted or confused with the compiled particle table | The compiler builds `matrix[donorIndex * N + acceptorIndex]` |
| D-4 | The compile preview is one concrete Packages service, no public interface; the app's cache uses an internal source seam only for tests | One GUI consumer; no speculative library interface |
| D-5 | Keep the real-compiler preview. An additive Packages service compiles the whole project once and returns Packages-owned DTOs with no Compilation type | Keeps the promised preview without widening the app dependency |
| D-6 | Split static descriptors into `AllModel`/`AllTransitions`/`All` and parameterize providers with the set they own | Built providers consume `All`; duplicate domain claims throw |
| D-7 | `GeneratesReverse` is derived from the pattern, not a toggle; display read-only and offer repair only for a loaded mismatch | The validator requires true exactly for `Metropolis2`/`Migration3` |
| D-8 | The usage index gains group→state-change, chain→group, transition→chain, and reverse-link edges; transition entries use real domains; simulation references stay with `CMP009` | The built index lacks these edges and uses the placeholder domain; cascade and blocked-delete lists need the graph |
| D-9 | Compile preview is a whole-project compile returning every collection/rule once; the panel filters; cache is per `Project` reference; `ExpectedRuleCount` remains before-conservation; conservation comes from project-wide compiler counters; `CMP009` only when emitted; no-simulation projects are explained without inventing a warning | The compiler short-circuits with no referenced transition; one compile must serve all transitions; counters are project-wide |
| D-10 | DTOs expose `ParticleId` state nodes, not raw six-bit codes; the service maps through the compiled particle table | Keeps the Compilation layout out of the app while showing compiler semantics |
| D-11 | The chain matrix preview needs a bound KMC/MMC transition; a picker appears when several bind; no bound transition shows the role skeleton; the app never computes matrices | `TransitionPreviewService` needs a transition to resolve the path |
| D-12 | Replace the old 2D projection helpers with embedded shared viewer instances (`ViewerControl` + typed `TransitionSceneSource`); no duplicated 2D geometry path | Spec 27 supplies the reusable viewer and software fallback; old controls and helpers are deleted |
| D-13 | The usage-banner and open-combo corrections are owned here; row-drop/initial-focus assertions remain with the framework follow-up/spec-25 | The usage/delete and picker surfaces hit those defects directly |
| D-14 | `TRN002` is a chain/position diagnostic, not a state-change-row warning; `TRN003`/`TRN006`/`TRN025` are errors; `TRN004` is a warning; the row shows a self-change badge only | The validator emits `TRN002` at `chain`/`groupIds` |
| D-15 | Editor-owned form checks mark the exact control; validator diagnostics focus the owning section and the message names the index | `ModelPath` carries no item index; changing that would be a diagnostic-contract change |
| D-16 | KMC/MMC details run `TransitionPathValidator.Validate(candidate.Model)` synchronously before committing; the debounced preview is display-only | `ProjectEditor` runs the Core validator but not the symmetry path validator |

### 11. Delivery order

| Slice | Scope |
| --- | --- |
| 1 | State-change and group editors, usage-index graph edges, usage-banner and open-combo corrections |
| 2 | Chain builder, pattern cards/linkers, derived inverse, matrix control, projection helper |
| 3 | KMC transition editor, path editing/preview, stability coding, path-validation gate |
| 4 | MMC transition editor, chain/site restrictions, legal same-site exchange without a notice, exchange matrix |
| 5 | Summary and compile preview, additive Packages service, cache, `CMP009`/no-simulation handling |
| 6 | Tests, documentation, ceria KMC tutorial, and release checks |

## Interfaces and contracts

- Transitions are edited through the 24A master-detail framework and the one `ProjectEditCoordinator` write path;
  each mutation is one typed `ProjectEditor` operation and one undo entry.
- The five document kinds and navigation domains are stable strings; the explorer is the primary navigation
  surface.
- `ModelEditorDomains` exposes `AllModel`, `AllTransitions`, and `All`; providers claim exactly one set.
- Matrix previews are one donor/acceptor matrix per position, labelled by `ParticleOrder` on both axes.
- Compile preview returns Packages-owned DTOs; no `Mocassin.Compilation` type appears in the public surface.
- The compile-preview panel reports project-wide rejection counters and distinguishes `CMP009` from the
  no-simulation short-circuit.
- Validator diagnostics remain section-level with the index in the message; editor-owned form checks mark exact
  controls.

## Acceptance criteria

- A user can author the ceria oxygen KMC migration from `samples/ceria/ceria.mocprj` (no transitions) through the
  GUI, compare it by name/value to `samples/transitions/ceria-kmc.mocprj`, and undo back to the loaded value.
- The chain builder supports all six built-in patterns and the custom linker grammar, and shows the derived
  automatic-inverse value with a `TRN024` repair path rather than a toggle.
- The occupation-matrix preview renders one donor/acceptor matrix per position with `ParticleOrder` on both axes,
  and its values/labels equal the compiler preview's `StateChangeMatrices`/`ParticleOrder`.
- KMC path editing shows stability by glyph and word (never colour alone) and the symmetry-expanded path count.
- Ring, consecutive-unstable, endpoint, length, resolution, and stability problems block Apply and are shown on the
  owning path/position section with the index in the message; editor-owned form checks mark the exact control.
- The MMC editor accepts a same-site exchange and rejects an invalid chain/site with `TRN015`/`TRN016`.
- The compile preview shows the real compiler's collections, rules, and decoded S0/S1/S2 particle triplets for the
  selected transition; it explains an unreferenced transition (`CMP009`) and a project with no simulations, and
  changes nothing on cancellation.
- Every editor-owned form diagnostic navigates to the offending field/card/point; a validator diagnostic arriving
  through `ModelPath` focuses the owning section and the message names the index.
- The usage index resolves group/chain/transition/reverse edges and the real transition domains; blocked deletes
  list dependents and the cascade confirmation lists transitive removals.
- The usage banner is visible for standalone "Show usages", and `Enter` on an open `ComboBox` does not run the form
  apply; both have regression tests.
- The new Packages public surface exposes no `Mocassin.Compilation` type and `verify.sh api` passes.
- Undo/redo works across every 24B edit and the save point stays correct.
- Documentation covers transitions, the tutorial, UI architecture, troubleshooting, and reference wording,
  including the new ceria KMC tutorial and its navigation entry.

## Test strategy

| Test | Assertion |
| --- | --- |
| `TransitionEditorAcceptanceTests` | Open ceria (particles, sets, structure, sites; no transitions), author the oxygen KMC migration from the GUI, compare by name/value to the transitions sample (ids may differ), then undo every edit |
| `StateChangeEditorTests` | Donor/acceptor rules, void acceptor, both-void error `TRN003`, void-donor warning `TRN004`, self-change badge (not `TRN002`), derived-facts `none` display when no badge is derived, duplicate `TRN017`, direct group count, blocked delete, cascade confirmation and one undo entry |
| `StateChangeGroupEditorTests` | Ordered membership, empty `TRN005`, mixed physical/charge `TRN006`, mixed stability `TRN025`, duplicate name, chain count, group creation through Add and method-level `MakeGroupFromSelection` one undo entry, cascade only with confirmation |
| `ChainBuilderTests` | All six patterns produce documented position/linker sequences; `Custom` 2–8, all-`D` or `D+ S+ D+` with `D S D` rejected (`TRN009`); `TRN007`/`TRN008`/`TRN021`; derived `GeneratesReverse` and `TRN024` repair; pattern confirmation; reorder only for `Custom`; one undo entry per edit |
| `ChainMatrixPreviewTests` | One matrix per position; rows/columns equal `ParticleOrder` (void last); values equal `StateChangeMatrices`; multi-bound chain offers a picker; no bound transition shows the explanatory state; matrix control has table role and name |
| `KmcPathEditorTests` | Add/insert/remove/derive/refresh; expression entry after periodic-image edits; point layout fields ~80 % with stability/site directly right; no Use-site/auto-fill/search controls; stability glyphs and words; expanded count equals `ExpandedPaths.Length`; `TRN010`–`TRN014`, `TRN020`, `TRN022`, `TRN026`, `TRN028` appear; form checks mark exact controls; validator diagnostic focuses `referencePath` and names the index; synchronous gate refuses a path only the symmetry validator rejects |
| `MmcEditorTests` | Two-site chain restriction (`TRN015`), site validation (`TRN016`), legal same-site exchange with no notice, warning, or error and still applied, exchange matrix matches preview, `TRN012`/`TRN027`, synchronous gate |
| `CompilePreviewTests` | On a ceria KMC sample (one referenced kinetic transition, one unreferenced Metropolis transition) shows 1 collection, 4 rules, 2 inverse rules, decoded triplets, movement/charge vector, and `CMP009` explanation; on a transitions-only sample reports "no rules, no simulation references" without claiming `CMP009`; a counting source proves one compile per snapshot, stale after change, then one more; project-wide counters labelled; cancellation leaves the document unchanged; invalid snapshot returns validation diagnostics with null signature |
| `TransitionRulePreviewServiceTests` | Real compiler counts/inverse flags; rejection counters equal compiled-model counters; deterministic; writes nothing; pre-cancelled token throws; public surface mentions no Compilation type |
| `TransitionLimitTests` | The 101st kinetic-or-Metropolis transition is refused with the `TRN019` message, no project change, no undo entry |
| `TransitionTableSurfaceTests` | A generated display-only state-change/group list realizes bounded containers, all rows present, last row selectable; 1,000-reference-site breadth remains a 24A case |
| `TransitionNavigationTests` | All five domains open/select/focus; a representative form diagnostic per editor marks the owning field; `referencePath`/`groupIds` diagnostics focus the section; stale id returns `null`; usage entries use real domains |
| `TransitionUndoTests` | Undo/redo across every operation, save point intact |
| `TransitionAccessibilityTests` | Cards/linkers keyboard-reachable and named; stability glyph plus word; matrix table role; compile progress/cancel named |
| `TransitionScreenshotTests` | Light/dark/high-contrast chain builder, matrix, embedded KMC path viewer, compile preview |
| `TransitionPerformanceTests` | Seven-position chain with many groups previews without blocking; path preview debounced and superseded results discarded; compile preview reports progress and is cancellable; no absolute-duration assertion |
| `EditorIntegrationTests` additions | Standalone "Show usages" makes the list visible and navigable; `Enter` on an open combo does not apply; descriptor split registers each domain exactly once |

The 1,000-reference-site limit does not apply to transition tables: they hold state changes, groups, chains, and
transitions, and kinetic plus Metropolis transitions are capped at 100. The tables still virtualize and scroll, and
a generated display-only state-change/group list provides breadth coverage.

## Dependencies

- Depends on spec-24A for the editor framework, table surface, reference picker, expression grammar, usage index,
  navigation/inspector seams, and the layout.
- Depends on the symmetry transition preview/path services and the transition model; reads the whole project
  snapshot through energy, lattice, and simulation models only for the real-compiler preview.
- Adds one additive `Mocassin.Packages.Transitions` service; the app already references Packages and Symmetry.
- Uses [`../../../docs/reference/transitions.md`](../../../docs/reference/transitions.md),
  [`../development/ui-architecture.md`](../development/ui-architecture.md), and
  [`../development/ui-interaction-contract.md`](../development/ui-interaction-contract.md).
- Constrains spec-26 (authoritative build) and spec-27 (3D path rendering); the preview is not a build.
- Open question: simulation navigation from an unused transition waits for spec-25's simulation editor.

## Risks

| Risk | Mitigation |
| --- | --- |
| Matrix indices drift from the compiler's interpretation | Read `ParticleOrder`/`StateChangeMatrices` from `TransitionPreview`; label both axes; never re-sort; acceptance compares preview values; compiled triplets use particle ids |
| Chain builder becomes a form with hidden state | Cards are the source of truth; every mutation is one edit result and one undo entry; pattern rewrite only after confirmation and matching card count |
| `GeneratesReverse` treated as a user toggle | Derived from pattern; displayed read-only; explicit repair only for loaded mismatch |
| Compile preview slow or blocking | Explicit button, cancellation, progress, off-thread, one compile per snapshot, compiler hard limits, clear no-rule explanation |
| Unused transitions confuse the preview | `CMP009` explanation when emitted; no-simulation case explained without inventing a warning; spec-25 adds the simulation link |
| Path editor excludes keyboard users | Every drag/pick has a field and button equivalent |
| Additive API grows | One concrete method, no interface, DTOs expose no Compilation type |
| Framework assumed one static descriptor list | Explicit split, tested; duplicate domain claims throw |
| Framework corrections regress | Regression tests for the usage banner and open-combo guard |
| Diagnostic paths carry no item index | Editor-owned checks mark exact controls; validator diagnostics focus sections and name the index |
