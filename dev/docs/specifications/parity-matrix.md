# Parity Matrix

`Req` = required for the first parity release. The notes describe the delivered mechanism and any deliberate
improvement or replacement; a feature marked `N` is optional or not required.

## 1. Project, files, and lifecycle

| Feature | Req | Notes |
| --- | :---: | --- |
| Create new project | Y | Blank, ceria, and barium-zirconate skeletons; headless `mocassin new` with `--template blank` or `--template ceria`, fresh identity, and embedded assets; creation UI using the same `ProjectTemplateFactory` and shared `ProjectPathRules` |
| Open/save/close project | Y | Atomic writes and lock store; lifecycle UI, read-only lock mode, save-as lock migration, reload, and external-change detection |
| Recent files | N | Settings-persisted list (max 10), open affordance, missing-file disabled state and removal, clear-all, Save As records the new path |
| Multiple projects per file | N | One project per file; workspace of open files with one tab strip and a project switcher |
| Duplicate/delete project in a library | N | File-level duplicate/delete; no DB library |
| Autosave/recovery | N | `.autosave` sidecar store; dirty-only scheduler, sidecar and `recovery/` crash/fallback snapshot, Recover/Discard/Decide later, seven-day retention, and clean-exit restore; sidecars are sweep-exempt, a pending `recovery/` candidate can expire (m-14) |
| Session restore after unclean exit | N | `session.openProjects`/`activeProject`/`cleanExit` in settings; startup restores existing paths, auto-applies recovery candidates, reports missing paths, and restores the active project |
| Dirty tracking/unsaved prompt | Y | Document hash and dirty state; content-based save point, window/tab/project-switcher/status markers, and per-project Save/Discard/Cancel close/reload/exit prompts; clean-exit session restore; no apply-to-all batch prompt |
| Undo/redo | N | Core stacks; shell commands, save-point handling, bounded depth, and per-project isolation |
| Project schema versioning/migration | Y | v1 pipeline; migration fixtures per version |
| Stable project hash | Y | Model/document SHA-256; structure hash; compiled and parameterization signatures |
| Legacy `.mocprj` read/write | N | ADR 0001 |
| Project data viewer (JSON/XML) | N | Read-only Project JSON document with copy; Save-a-copy export is not in v1 |
| Project metadata editing (name/description/author/notes) | Y | Project Overview form with name rules, one undo entry per committed field, read-only refusal, and save-point-correct dirty state |
| Cross-domain validation pipeline | Y | Load/model/cross-domain/feasibility; no post-validation mutation |
| Stable diagnostic catalog | Y | Codes, owners, severities, paths, hints; docs-drift checked |
| Model statistics and feasibility | Y | Counts, rule/memory estimates, buildability warnings |
| Headless `mocassin validate` | Y | `validation-v1`, diagnostics, statistics, and exit codes; the complete CLI command surface, shared report family, and parser conventions |
| `validation-v1` report | Y | Sorted diagnostics, summary, optional statistics; schema checked |
| GUI diagnostic navigation | Y | `ModelPath` navigation and the target registry; status indicator, Problems channel, and error banner; particle/set/structure/site/dummy and transition providers; energy/lattice/simulation panels |

## 2. Particles and structure

| Feature | Req | Notes |
| --- | :---: | --- |
| Particle name/symbol/charge/vacancy | Y | Typed IDs; model, JSON, validation, and editing API |
| Implicit void particle | Y | Reserved ID; the compiler assigns index 0 |
| 63 custom particle limit | Y | Enforced |
| Particle sets with first-as-default | Y | Ordered `particleIds`; composed validation |
| Drag-and-drop set membership | Y | Set detail's own project-particle drag source plus keyboard Add/Remove/Move; both paths share one insertion method |
| Space group selection (274 settings) | Y | Catalog, lookup, and validation; searchable picker, settings selector, operation details, and pre-apply orbit/overlap preview |
| Space-group operation display | Y | Operation count, general multiplicity, matrix/translation, and human-readable form from the catalog |
| Cell parameters + crystal-system locks | Y | Corrected transform, validation, and tolerances; expression fields, locks, live vectors/volume, geometry diagnostics, and undoable resets |
| Stable/unstable sites | Y | Unstable sites default to void |
| P1 expansion preview | Y | Encoder and P1 order; preview API/cache; orbit/whole-structure rows, canonical indices, and embedded reusable viewer preview with software fallback |
| Site overlap validation | Y | Exact grid; structured `CellSiteId` paths |
| Dummy position editor | Y | Model, JSON, and validation; distinct-glyph visual-only document with save/load round-trip |
| Correct triclinic/rhombohedral cell vectors | Y | Fixes the original triclinic/rhombohedral cell-vector bug. |
| Valid group 47 data | Y | Fixes corrupt space-group 47 data. |
| Multiple site definitions per orbit | Y | With overlap diagnostics |

## 3. Transitions

| Feature | Req | Notes |
| --- | :---: | --- |
| State changes [D,A] | Y | Model, validation, persistence, preview, and editor API; editor UI in the transition editors. |
| State-change groups | Y | Mixed physical/charge and stable/unstable roles rejected; editor UI in the transition editors. |
| Abstract chains with D/S linkers | Y | Six patterns + custom grammar; `D S D` rejected; editor UI in the transition editors. |
| 2-site MMC | Y | Model, validation, and preview; exchange rules in the compiler and MMC engine. |
| 3-site KMC migration | Y | Model, path validation, and preview; rules and KMC dual-DOF default in the compiler and KMC engine. |
| 5-site interstitialcy | Y | Model, path validation, preview, and sample; rules in the compiler. |
| 7-site interstitialcy | Y | Model, path validation, and preview; rules in the compiler |
| 5-site 2-species vehicle | Y | Model, path validation, preview, and sample; unidirectional rules in the compiler. |
| 6-site 2-species vehicle | Y | Model, path validation, and preview; unidirectional rules in the compiler |
| Charge transfer/polaron hop | Y | Homogeneous charge-state groups and sample; conservation and rules in the compiler. |
| Reverse rule generation (2/3-site) | Y | Auto-inverse for `Metropolis2`/`Migration3`; `CeriaKineticMigrationCompilesForwardAndInverseRules` and `MetropolisExchangeCompilesForwardAndInverseRulesWithoutState1`; explicit reverse stays separate |
| No reverse for complex mechanisms | Y | `CorrectedVehicleCompilesUnidirectionalRules`, `CorrectedInterstitialcyCompilesWithASpectatorCentre`, and `ExplicitReverseCompilationTests`; `GeneratesReverse` validated in the transition model. |
| Dependent/hidden rules | Y | Abstract rules are unique per `(collection, state0)` and shared by every compatible materialized direction; rotational/symmetry-expanded directions share the rule while retaining direction geometry, translation-equivalent starts merge into one direction with cross-bucket `jump_mapping`, and extra direction instances are counted in `DependentRules` without duplicate rules. Covered by the SG225 ceria, orthorhombic Pmmm, and centered-start regressions. |
| Reference path editing/preview | Y | Preview API; editor UI in the transition editors. |
| Ambiguity detection | Y | Compile-time `CMP004` only for genuinely differing abstract `(collection, state0)` outcomes, with both identities; rotational direction geometry never triggers ambiguity |
| Transition rule count preview | N | The validation statistics are advisory; the compiler is authoritative; the transition editor adds a rule-count preview. |

## 4. Energy and lattice

| Feature | Req | Notes |
| --- | :---: | --- |
| Stable environment cutoff | Y | Model, validation, preview, and samples; editor UI in the energy/lattice editors. |
| Hollow-sphere filters | Y | Model, validation, and samples; editor UI in the energy/lattice editors. |
| Per-unstable-site environments | Y | Model, validation, and samples; editor UI in the energy/lattice editors. |
| Auto-sampled pair interactions | Y | Shared sampling kernel and preview; reference-site-level symmetry reduction matches the original one-interaction-per-reference-site-shell model (ceria: one stable Ce–O interaction across 12 P1 directed shells and one unstable interaction across 24 P1 copies) while preserving P1 multiplicity/image metadata. |
| Stable particle-exchange symmetry | Y | Every stable pair table is symmetric under `(p,q)↔(q,p)` with one shared value; mirrored template entries fold/normalize and conflicting duplicates are `PRM014`; unstable–stable tables stay ordered. |
| Chiral pair linking | Y | Reference-site shell chiral linking; reciprocal chiral pairs share one `EnergyId` and value (P1/P4mm/Step 11 fixtures), self-inverse shells stay achiral; no direction-specific field in parameterization. |
| Group/cluster interactions (up to 9 positions) | Y | Model, geometry validation, cost preview, and samples; canonical tables in the compiler. |
| Site/defect energies | Y | Model, validation, editing, and samples; editor UI in the energy/lattice editors. |
| Cost/permutation limits | Y | Limits, diagnostics, preview, consolidated statistics, and docs |
| Cluster geometry editor/preview | Y | Preview API; editor UI in the energy/lattice editors. |
| Site energy matrix + bulk edit | Y | |
| Default building block viewer | Y | |
| Occupation exchanges | Y | Model, validation, persistence, query, and editor API; editor UI in the energy/lattice editors. |
| Ordered dopings/priorities | Y | Unique priorities, deterministic order, persistence, and editing; fraction application in the job layer; editor UI in the energy/lattice editors. |
| Counter-doping/charge compensation | Y | Shape/sign validation and persistence; integer ratios and applied counts in the job layer; editor UI in the energy/lattice editors. |
| Doping truncation semantics | Y | `floor(fraction × available)`, requested vs applied counts, and `JOB010`/`JOB011` |
| Deterministic lattice generation | Y | Fixes the shared crypto RNG; job/lattice seed and SHA-256 sampler vectors |
| Doping preview (requested vs applied) | Y | Shared preview service and `build --preview`; editor UI in the energy/lattice editors. |

## 5. Compilation pipeline

| Feature | Req | Notes |
| --- | :---: | --- |
| Pure compiled model API | Y | Synchronous `IModelCompiler` with diagnostics, counts, signatures, cancellation |
| P1-extended dense compiled model | Y | Canonical P indices, dense particle/site/table indices, stable IDs |
| Auto-sampled pair tables | Y | Shares the energy-model sampling/reduction kernel; one table per reference-site pair shell across P1 multiplicity/directions; canonical shell order; ceria/BZO parity counts pinned. |
| Chiral pair linking in compiled tables | Y | Shared `EnergyId`; one table/value per reciprocal chiral pair; self-inverse reference-site shells achiral |
| Cluster tables and occupation codes | Y | Point-group canonicalization; 6-bit codes; the `.msl` cluster table carries the optional `code_expansions` raw-tuple resolution map (the cluster-code expansion map), so the solver resolves a non-canonical tuple without a second symmetry pass; fail-closed absence for pre-map packages |
| Forward/inverse/dependent rules | Y | Forward and inverse abstract rules are covered by tests; symmetry-expanded directions (SG225 ceria, orthorhombic Pmmm, centered translation) share abstract `(collection, state0)` rules, keep direction-specific movement/field geometry, and report dependent direction counts. |
| Abstract rule / materialized direction split | Y | A rule owns the state triplet, frequency, and tracker identities; a direction owns path, movement, `node_displacements`, and field geometry. The package and Rust solver resolve a selected direction and `(collection, state0)` rule without first-rule guessing or a shared arbitrary field vector. |
| Mass/charge conservation filtering | Y | Rejected counts reported; charge-transfer symbols balanced |
| Rule ambiguity detection | Y | Compile-time `CMP004` for genuinely differing abstract outcomes; original failed at runtime |
| Unreferenced transition warning | N | `CMP009` |
| Simulation encoding / tracker definitions | Y | Collections, directions, mappings, and intent; the tracking layer owns state. |
| Compiled-model signature | Y | Geometry/rules signature distinct from parameterization signature |
| Compilation diagnostics/report | Y | `CMP` catalog, counts, timings, input hashes, cache statistics |
| Compilation stage cache | N | Content-hash keys; per-compilation default, optional caller cache |
| Compiled-model JSON inspection | N | `compiled-inspection-v1`; `mocassin compile` in the build CLI. |
| Headless `mocassin compile` | Y | `compiled-inspection-v1` output with `-o`, `compile-v1` summary with the ten compiler stages, cache statistics, and exit codes |

## 6. Simulations, templates, and builds

| Feature | Req | Notes |
| --- | :---: | --- |
| MMC simulation definition | Y | Model, defaults, limits, persistence, query, and editor API; solver in the MMC engine; editor UI in the energy/lattice editors. |
| KMC simulation definition | Y | Model, defaults, limits, persistence, query, and editor API; solver in the KMC engine; editor UI in the energy/lattice editors. |
| All original simulation settings | Y | Settings, defaults, hard limits, and recommended bands; editor UI in the energy/lattice editors. |
| Transition assignment | Y | Authored-order, kind-filtered assignment and duplicate rejection; multi-select UI in the energy/lattice editors. |
| Parameterization template persistence | Y | Project-resident `parameterizations`; UUIDv7 identity; canonical JSON/ordering/limits; project `schemaVersion`, no separate document |
| Parameterization template creation | Y | Sparse values, set headers, required-slot summary; library API and the 26A **Parameterization templates** workspace Add action |
| Pair/group energy editing | Y | Compiled-bound apply/validation and pure editor operations; the 26A workspace pair/group editors provide grouped catalog/filter, matrix/occupation editing, bulk, and explicit-column CSV. |
| Attempt frequency editing | Y | Absolute `frequency_hz` values and pure editor operation; the 26A workspace frequency editor provides transition/rule filtering, bulk fill/scale/copy, distribution/histogram, and CSV; the KMC engine derives the per-job factor. |
| Symmetric and chiral linked editing | Y | Shared `EnergyId`, one value per stable pair shell, independent mirrored values unrepresentable; the 26A workspace pair editors share one normalized entry and show the partner/symmetric descriptor; reciprocal chiral links remain explicit. |
| Stable model signature | Y | Compiled geometry/rules/encoding signature; values-only parameterization signature. |
| Parameterization signature | Y | Finalized `signatures.parameterization`; golden applied values and projection vectors |
| Template defaults/completeness | N | Sparse defaults, `PRM003`/`PRM006` completeness warnings; 26A adds the workspace completeness/quality panel, fill defaults, report export, and merged diagnostics |
| Template rebase/migration | Y | Diff + explicit report; no silent reuse; 26A adds the modal rebase dialog with keep-matching/nearest/reset strategies, tolerance, per-item nearest confirmation, snapshot guard, and retained `PRM009` |
| Site energies in template | N | Template-owned complete `siteEnergies` (ADR 0020); no model background/reset-to-model; the original could not edit site energies through a template; 26A hosts the explicit-marker matrix/CSV in the workspace |
| `PRM` diagnostics | N | Structural Core checks + compiled-bound Packages checks; docs-drift checked |
| Checked-in golden templates | N | Ceria (one stable + one unstable reference-site pair set) and barium-zirconate (four achiral reference-site pair sets) templates; applied values/signatures and the P1 chiral link-change fixture regenerate through the real compiler/apply path |
| `mocassin parameterize` CLI | N | `compile` and `build --parameterization` select, validate, apply, and rebase templates; no separate command |
| Job collections/configs | Y | Typed Core records, project JSON/manifest, authored-order expansion, and structural `JOB` validation |
| Base + config overrides | Y | Correct simulation → collection → config inheritance, kind checks, and extension replacement; editor UI in the build UI. |
| Job duplicates/multiplier | Y | `jobCountPerConfig`/simulation default, 1-based IDs, per-duplicate seeds |
| Selection optimizers | Y | P1 image expansion, dual-DOF rule, and `JOB009` reference check; `.msl` encoding; supercell pool removal in the simulation context (`SelectionPools`/`set_selectable`); editor UI in the build UI. |
| Lattice size + doping values | Y | Deterministic supercell, dopings, truncation, compensation, and preview; editor UI in the build UI. |
| Build template selection | Y | `--template` selects a build template; `--job-template` and `--parameterization` override it; ambiguity lists IDs and names; the implicit parameterization default is applied when none exists; 26C adds the Build workspace selector/default marker (app-local, does not change CLI auto-selection) and `Ctrl+Shift+B` picker |
| Build preview (no package write) | Y | Shared `ILatticePreviewService` and `BuildPreviewBuilder`; the CLI projects `BuildResult.Preview` into `build-v1` preview mode, never opens or writes `.msl`, and rejects `-o`/`--force`/`--compact`; 26C preflight renders the same preview and the owner-approved advisory estimate |
| Create/overwrite package | Y | Immutable `.msl` v1 writer, verifier, fixtures, and atomic publication; full `build`, `--force`, partial jobs with stable full-expansion IDs, and post-publication verification; 26C Build workspace executes the same in-memory pipeline |
| Append to existing package | N | Not required; rebuild is safer |
| 99,999-job cap | Y | Hard cap `JOB019`; warning `JOB013` above 10k |
| Build progress/cancel/log | Y | Typed stage/progress event stream, throttled JSON-Lines events, Ctrl+C/SIGTERM cancellation with temp cleanup and package preservation; 26C adds the six-stage Build panel, display ETA, bounded log/export, and post-publication verification composition |
| Package inspection/verification | Y | Read-only inspector/verifier, `PKG` diagnostics, `package-summary-v1`, and fixtures; CLI `inspect`/`verify` with `inspect-v1`/`verify-v1`, tolerant inspection, and exit/`CLI009` mapping. |
| CLI `doctor` | N | Seven ordered checks (runtime, SQLite, write permission, disk, symmetry catalog, project templates, optional solver), `doctor-v1`, warning/failure semantics, and a healthy CI run; the original had no environment diagnosis |
| Clean job folders (dry run) | Y | `clean --dry-run` lists legacy `Job%05d` folders with age filtering and sizes, reports `clean-v1`, and never deletes; a no-dry-run request is refused with `CLI008`; shard-aware listing and `.msr` cleanup remain follow-ups. |
| `.msl` v1 format and fixtures | Y | Schema, content-addressed payloads, canonical summary, verification, checked-in `msl-v1` fixture, and the pre-switch compatibility fixture. The Rust reader consumes the fixture. |
| Build history | N | Optional app-local `mocassin.settings` `build` block (26C); capped at 20 per project, not portable across machines/clones, never part of project/package/CLI contracts |

## 7. Solver

| Feature | Req | Notes |
| --- | :---: | --- |
| Package reader and solver foundation | Y | Read-only `.msl` reader, bounded decode, validated runtime model/job/lattice, canonical signature re-encode, `mocassin-sim --dry-run`; real `msl-v1`, `amend-1-net10`, populated/MMC, and C-centered packages. The populated fixture carries the per-node mask difference; the C-centered fixture carries the real cross-bucket equivalent-start mapping and a mask difference. No physics in the foundation. |
| Deterministic RNG and seed derivation | Y | ChaCha12, SHA-256 job/lattice derivation, Lemire bounded draws, 64-byte `RngStateV1`, cross-language golden vectors; replaces the PCG32 defects |
| Simulation context initialization | Y | Lattice/environment arenas, active-simulation mobility classification (`mobile_masks`: passive path species and every non-void particle at KMC stable-path nodes included, particles matched by no active branch excluded; optional `fractional` reconstructs translated equivalent path nodes), mobile-only tracker ids, owner-major per-P1 link CSR with inverse routing index, one cluster instance per slot-0 link with the expansion-map lookup, site+pair owner vectors, per-centre cluster energy, exact initial lattice energy, supercell selection pools, receiver-major per-`(P1,direction)` jump status, goals/normalization/`dt`, and a resume hook. Runtime is built from the validated `JobPackage`; energy deltas, KMC/MMC cycles, trackers, and `.mcs` output belong to the later solver layers. |
| MMC engine | Y | Two-site exchange with detailed-balance and energy-conservation evidence; target-derived goals use the fixed initial-lattice classified mobile count (`NumberOfMobiles`), not a resumed/swapped count. Recorded deviations: `Δ <= 0` accepts without a draw and identical/same-position candidates short-circuit before rule lookup; active break interval, sliding window, and zero-energy/zero-sum guards; `writeOutCount` target save cadence instead of original per-block saves (spec-17 §9). |
| KMC engine | Y | |
| Rejection KMC selection | Y | Uniform over directions |
| Pre-run/normalization | Y | Auto + fixed; original back-jump-safe `RawMax` rule. Recorded deviation: the frequency pre-check uses the same `nu_max` denominator as `dt` (job cap when set) rather than the original simulation-maximum pre-check fraction (spec-16 §12). |
| Time-step calculation | Y | |
| Electric field | Y | Signed field term and non-finite rejection; KMC acceptance and use in the KMC engine. |
| Pair/cluster/site energy | Y | Read-only S0/raw-S1/S2 evaluation, raw S1 including the current path-centre cluster term (matching the original environment energy), owner-major spectator/duplicate-image deltas, cluster expansion/void rules, fail-closed static correction, fixed-order state application, owner-major commit deltas, member-side and centre-only cluster rebuilds, flag/mobile-id/pool maintenance, exact incremental lattice energy with `σ_O`, MMC exchange energies, and a zero-allocation proof. |
| Fast exponential | Y | Opt-in range-reduced cubic-residual binary-exponent approximation with libm default; deliberately not the original `FastExp32RmsError` (recorded deviation, spec-15 §8); the engines own the acceptance comparison. |
| MMC equilibrium break | Y | |
| Abort conditions | Y | MCSP/time/rate/cancel |
| Global/mobile/static trackers | Y | Global and static accumulation (dense `P × (pc−1)` static layout, recorded deviation from the original sparse static mapping, spec-14 D-13), mobile tracking assigned from the initial-lattice classified mobile environment set, live mobile id mapping following particle identity through non-void path destinations including immobile ones (`.mcs mobileMapping`), and the compiled state-flow mobile identity permutation (`mobile_tracker_order`, including spectator mechanisms, charge-state exchanges, and explicit reverse rules); per-id displacements/positions |
| Jump histograms | Y | Attempt + accepted |
| Statistics/stdout | Y | Documented units |
| State save/resume | Y | MessagePack |
| `.mcs` compatibility (legacy) | N | ADR 0001 |
| PCG32 bit-exact trajectories | N | ADR 0005 |
| Statistical parity | Y | Reference systems under the recorded deviations and configurations of quality strategy §9.6; deviations are documented rather than claimed as original-identical |
| Extension ABI | Y | Versioned opt-in v1: canonical C header, six hooks, host callbacks/metadata/facts, explicit `--extension <path\|builtin:name>` selector and name-keyed `--extension-config` map, path/ABI/panic containment; KMC observe-only, MMC sanctioned acceptance-scale/completion controls (ADR 0014/0021) |
| MMCFE | Y | Built-in `builtin:mmcfe` behind the extension seam; new `<p>-mmcfe.db` format, not legacy `mmcfelog.db`. Deliberate original deviations (ADR 0022): exact relax mean vs original 100k ring average; no acceptance RNG draw for `Δ_eff <= 0` (original drew unconditionally); `[0,1]` alpha range, positive cycles, explicit caps and exact `alphaMax` endpoint; stored left-edge `log_dos` with `-inf` empty bins |
| HPC/SLURM/PBS | Y | |
| MPI inside solver | N | Job-level parallelism |
| GPU acceleration | N | Not in original |

Documented solver deviations from the original that affect parity comparisons beyond the historical energy/owner
corrections: the KMC frequency pre-check denominator uses `nu_max` including a job cap override (spec-16 §12); MMC
accepts `Δ <= 0` without a draw and short-circuits same-position/identical candidates before rule lookup, activates
`break_sample_interval_mcsp` with a sliding window and zero-energy/zero-sum guards, and writes state on
`writeOutCount` targets rather than every block (spec-17 §9); the `useFastExp` kernel is not the original
`FastExp32RmsError` (spec-15 §8); and the static tracker layout is dense `P × (pc−1)` rather than the original
sparse compiled mapping (spec-14 D-13/spec-18). Mobile-count classification and `RawS1` cluster contributions now
follow the original semantics (spec-14/spec-15).

## 8. Results and analysis

| Feature | Req | Notes |
| --- | :---: | --- |
| `.mcs` reader | Y | Safe bounded MessagePack reader mirroring Rust validation; typed `RES` errors |
| `.msr` results store | Y | Separate from immutable `.msl`; read-only binding/hash validation |
| Job query/metadata | Y | Metadata-first joined `.msl`/`.msr` queries; no state blob loads |
| Model context from package | Y | Cached validated `ParameterizedModel`/`SimulationModel`/`LatticeGeometry`; state may be absent |
| Particle counts/meta | Y | |
| Displacement/MSD/diffusion | Y | Origin-based MSD; tracked-ensemble normalization |
| Mobility/conductivity | Y | Per-species + total; corrected Nernst–Einstein; `σ_norm = σ_s/z_s` retains original signed parity (no scientific correction), all-or-nothing `σ_total` guard |
| Transition-resolved mobility | Y | |
| Correlation/Onsager | Y | Symmetric |
| Static tracking/flow | Y | |
| Coordination analysis | Y | Sorted; anchor-based shells; additive optional `.msl` `fractional` coordinates (old packages fail closed `RES012`) |
| Jump statistics | Y | |
| MMCFE evaluation | Y | State-less; deterministic per-cell (`A*B*C`) chain alignment, persisted-DB validation, SEM, per-variant ordering |
| Result collection | Y | Transactional `.msr` write; ADR 0019 sharded layout only; five exclusive outcomes; `.msl`/job folders untouched |
| CSV/JSON export | Y | Complete 34-column sparse wide rows, resolved parameters, quantity-keyed units; `evaluation-v1`/`collect-v1`; Parquet deferred |
| Parquet export | N | Optional |
| Plots/Arrhenius fits | N | |
| Reports | N | |
| Python `.mcs`/`.msr` reader | Y | Read-only MessagePack/SQLite readers |
| Python basic evaluations | Y | Counts, origin-based MSD, per-species mobility/conductivity, histograms |
| Python multi-file aggregation | Y | Filter/group/mean over `McsSet` |
| Python package (pytest) | Y | `mocassin-analysis`, Python 3.11–3.13 |
| Python API docs (mkdocstrings) | Y | `/api/python/` |
| Python package release | Y | Wheel/sdist or PyPI |
| Legacy `.mcs` read | N | ADR 0001 |

## 9. GUI

| Feature | Req | Notes |
| --- | :---: | --- |
| Cross-platform app | Y | Windows/Linux/macOS; Ubuntu automated; Windows/macOS platform gates green at `30dcf3e`; automated Xvfb real-window capture on Linux X11 |
| Shell/tree/tabs/console/status | Y | Regions, document tabs, project switcher/explorer, Application console, populated status bar; Problems channel |
| Project lifecycle | Y | New/open/save/save-as/close/reload, recents, locks, read-only, external-change detection |
| Undo/redo | N | Single per-project stack over `ProjectDocument`, bounded, save-point correct; Edit-menu Undo/Redo commands follow the active project |
| Model validator/problems | Y | Validity status item, Problems channel seeded from the retained load result (conditional `Load` stage), severity/code/text/source filters, sorting, help anchors, revalidate, edit diagnostics, and navigable `ModelPath` targets, particle/set/structure/site/dummy and transition providers, and full statistics panels |
| Command palette and shortcut cheat sheet | N | Searchable command catalog with platform gestures |
| Application settings and logging | N | Versioned `mocassin.settings` v1 with migration and retention; `autosave`/`session` additive fields; structured rolling logs replace the original XML settings file |
| Crash recovery dialog | N | Global exception boundary, log entry, and "open log folder"; captured dirty-session snapshots, the 2 s bounded async recovery writer, per-session status, and the recovery action; the dead-UI path writes no snapshots, and the autosave fallback is failure-injected in a PR-fast test |
| Application diagnostics | N | App-side environment report (distinct from CLI `doctor`) |
| Shared model-editor framework | Y | ADR 0003 table + detail surface, one column/header policy, one-tab-stop focus with `Home`/`End` + `Tab`, typed sort, multi-select, reusable reference picker, in-house numeric expression, lazy usage index with resolved KMC paths, and the additive typed `ProjectDocument.Apply` overload; shell-owned `layout.editorFraction`. The particle and structure UX is delivered in the same step's later features |
| Particle/set editor | Y | Pinned void, usage counts, blocked delete, shared Add/Remove/Duplicate list actions, drag/keyboard ordered membership, default badge, empty-set error, occupation chips |
| Structure editor | Y | Space-group picker and preview, cell parameters with locks/expressions, site table and P1 preview, dummy document, and the structure summary; transitions are a separate editor surface |
| Structure summary | Y | Reference sites, P1/stable/unstable position counts, volume, reference-site density, orbit table, and `STR009` from the structure value and preview; no `ModelStatistics` call |
| Transition editor | Y | State changes, groups, chains, reference paths, and the rule-count preview |
| Energy editor | Y | |
| Lattice/doping editor | Y | |
| Simulation editor | Y | |
| Parameterization editor | Y | 26A implements the template workspace, hosted energy editors, completeness/quality, rebase, and JSON fragment exchange; 26C makes build-template usage navigable and unlinking/editing available in the Build workspace while referenced-template deletion stays blocked |
| Job template editor | Y | 26B implements the `model.jobTemplates` tree/detail editor, settings inheritance/overrides, lattice/doping/optimizer/seed authoring, shared config and job-expansion previews, validation/Problems/usage/navigation, atomic recovery/batch removal, and create-from-simulation navigation; 26C enables the real Build this template shortcut |
| Build/deploy UI | Y | 26C implements the `build.workspace` document (build-template master-detail, shared preflight/options/six-stage build/result/job table/log, local deploy/HPC helpers, app-local history), Problems build source, F5/Shift+F5/Ctrl+Shift+B commands, and the `build` glyph; no remote deploy |
| 3D viewer | Y | Reusable full viewer + embedded previews; cell/atoms/transitions/pairs/clusters/overlays, orbit/pan/zoom/focus, CPU picking/selection sync, styles/settings, PNG/summary export, accessibility, software 2D fallback; Vulkan Windows/Linux, macOS software mode, Metal deferred; result-lattice loading and 3D editing deferred |
| 3D picking/selection | N | Original had none |
| 3D style persistence | Y | |
| 3D advanced effects (SSAO/shadows) | N | Quality subset first |
| Run monitoring | N | |
| Analysis dashboard/charts | N | |
| MMCFE UI | N | Deferred with [spec 28](spec-28-run-monitoring-and-mmcfe-ui.md); the built-in `builtin:mmcfe` solver extension, `mmcfe.db`, and CLI collection/evaluation (specs 19D/20) are implemented, but the GUI MMCFE configuration/import/plot workflow is not. |
| Lattice recycle tool | N | Deferred with [spec 28](spec-28-run-monitoring-and-mmcfe-ui.md); no GUI lattice-recycle tool is implemented. |
| Remote deploy | N | Local deploy and generated SLURM/PBS helpers are implemented (26C); remote SSH/SFTP upload/submit remains deferred |
| Accessibility/high contrast | N | Automation-name sweep, automation-role and deterministic Tab-order tests, light/dark/high-contrast baselines, and an automated Xvfb real-window capture; manual screen-reader checks remain release evidence |
| Numeric expression input | Y | Shared nested-only expression grammar for fractional and cell fields; trigonometric functions are not in v1 |
| Localization | N | Invariant first; resources ready |

## 10. Platform, packaging, and quality

| Feature | Req | Notes |
| --- | :---: | --- |
| .NET 11 | Y | Targets `net11.0`. |
| Avalonia cross-platform | Y | Ubuntu automated; Windows/macOS platform gates; automated Xvfb evidence on Linux X11. |
| Rust solver | Y | The solver foundation delivers the workspace, read-only package reader, validated runtime model/job, ChaCha12 RNG, signatures, the real populated/C-centered fixtures, and `mocassin-sim --dry-run`; engines, tracking, state, and the production CLI remain in the later solver layers. |
| Windows support | Y | |
| Linux support | Y | |
| macOS support | Y | |
| 64-bit x86_64 | Y | |
| arm64 | N | Target for Apple Silicon/Linux |
| Windows MSI installer | N | Archives/packages |
| NuGet evaluation package | Y | Public API |
| CI on three OSes | Y | Ubuntu automatic on `main`; Windows and macOS manual until platform-specific code appears |
| Unit/property/contract tests | Y | Suite green; the parity specification adds statistical parity and fuzzing. |
| Statistical parity suite | Y | |
| Performance benchmarks | Y | The solver foundation records the load and RNG medians plus same-runner-class baselines; the parity specification owns the automated regression job. |
| Fuzzing | Y | The solver foundation adds `mocassin-msl` scan/decode/package targets and a recorded 5 s-per-target run; the parity specification extends to `.mcs`/extension configs and the nightly job. |
| Docs skeleton + build/CI | Y | Zensical, navigation, and build scripts; the documentation specification completes content. |
| Standalone docs completion (Zensical) | Y | Site builds strictly; completion and publication in the documentation specification. |
| User guide + physics | Y | Model-definition pages exist; the documentation specification completes cross-cutting content. |
| Developer architecture guide | Y | Architecture, compilation pipeline, testing, and workflow pages exist; the documentation specification completes the set. |
| Tutorials | Y | Ceria, BaZrO3, vehicle, HPC, analysis |
| CLI + format reference | Y | `validate`, diagnostics, project format, the full CLI command/option/report/event/exit-code reference, troubleshooting entries, formats, and documentation completion. |
| Troubleshooting + FAQ | Y | |
| Performance + HPC guide | Y | |
| Contributing + dev workflow | Y | Branches, local gates, and review flow. |
| Migration + clean-break guide | Y | |
| Glossary, notation, units | Y | |
| Examples + publications | Y | |
| .NET API reference (DocFX) | Y | Generated `/api/dotnet/`; the documentation specification finalizes coverage and publication. |
| Rust API reference (rustdoc) | Y | The solver public API is documented and `cargo doc` is clean; the documentation specification finalizes coverage and publication. |
| Python API reference (mkdocstrings) | Y | `/api/python/` |
| MIT + original GPL attribution/notices | Y | `LICENSE`, `NOTICE.md`, and SPDX headers |
| Legacy file migration | N | Clean-break decision (ADR 0001). |

## 11. Known original defects fixed by the plan

| Defect | New handling |
| --- | --- |
| Corrupt space group 47 | Authoritative data + validation |
| Triclinic cell-vector formula missing `c` | Correct formula + regression test |
| Tolerance-based sorted sets/hash inconsistency | Exact rational geometry; no tolerant hashing |
| `Vector4I.P` order dependent on DB/tolerance | Canonical position order contract |
| `PcgRandom32` seed swap/NextBytes/NextDouble bugs | New ChaCha12 RNG + tests |
| Randomized `string.GetHashCode` model hash | SHA-256 canonical model hash |
| Whole-cache invalidation after one edit | Content-hash stage caches + invalidation tests |
| O(R²) inverse/dependent rule pairing | Hash-map `(collection, state0)` rule lookup + abstract deduplication |
| Per-direction geometry colliding or sharing a wrong field vector | Abstract rules contain no geometry; directions carry movement and `node_displacements`, and the solver projects charges per direction |
| Ambiguous end-state/rule selection at runtime | Compile-time `CMP004` ambiguity error |
| Uncounted hidden/dependent rules | Explicit abstract rule and dependent direction counts; rotational directions share one rule |
| Non-deterministic/shared lattice RNG | Per-job domain-separated seeds |
| Unstable lattice positions left uninitialized | Explicit void initialization |
| Optimizer mask inverted/double-applied | Correct single application + tests |
| Base lattice config discarded in configs | Explicit inheritance model |
| MMC frequency NaN | MMC rules carry no frequency; schema separates kinds |
| Raw `.mcs` with no header/checksum | MessagePack with `format`/`formatVersion`; SHA-256 in `.msr` |
| Unsafe unaligned/pinned `.mcs` reads | Managed MessagePack reader; no pinned buffers |
| Eager result blob loading | Metadata-first streaming queries |
| `A+B+C` unit-cell bug | `A*B*C` with tests |
| `D_eff` charge-factor ambiguity | Per-species and total Nernst–Einstein definitions |
| Asymmetric correlation matrix | Full symmetric matrix |
| MMC zero-energy break check aborts immediately | Guard below 1e-12 eV; normal behavior unchanged |
| Reflection/service-locator model layer | Immutable domain + explicit compiler |
| No undo/redo, no run monitor, no charts | Added in the editing and run-monitoring layers |
| Settings in `Documents/Mocassin` XML, hard-coded symmetry path | Versioned app-data settings, no hard-coded paths |
| `Console.WriteLine` logging, `MessageBox` dialogs | Structured rolling logs, in-shell dialogs, console channels |
| No dirty prompt, autosave, or crash recovery | Content-based dirty state, autosave, recovery flow |
| Detached library copy missed duplicates/deletes | One project per file; file-level duplicate/delete |
| Status bar present but empty | Populated status bar |
