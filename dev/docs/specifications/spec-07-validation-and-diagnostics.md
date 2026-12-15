# Spec 07 — Validation and Diagnostics

## Purpose

Give users a single, trustworthy answer to "is this model valid, and if not, what exactly is wrong?" before
compilation or package building. Validation must be fast, deterministic, navigable, and testable. This specification
defines the staged validation pipeline, the cross-domain and feasibility rules, the diagnostic catalogue, model
statistics, and the headless `validate` command.

## Scope

In scope: the load/model/cross-domain/feasibility/build stage contract, cross-domain and feasibility diagnostics,
the diagnostic catalogue, model statistics, the CLI `validate` contract, determinism, and cancellation.

Out of scope: the domain validators themselves (specs 01–06), build-stage checks owned by later specifications,
compiled rule generation, GUI panels, and localisation.

### Original reference

Validation was a reflection-discovered pipeline of `DataValidator` operations per domain, with `ValueSetting<T>`
bounds (warning/hard limits) and `WarningMessage.IsCritical`. Conflict handling was a second post-validation
pipeline that mutated dependent data; critical conflicts could leave the model mutated without rollback. The GUI
validator re-pushed the entire project into the model, inspected `IOperationReport.IsGood`, and ran a
customisation-template feasibility test. There was no single diagnostic catalogue; messages came from
`ModelMessageSource` and string formatting. Known defects included post-mutation conflicts, off-by-one particle-set
count, empty-list indexing, a disabled self-exchange check, and ambiguous end-state selection.

## Design

### 1. Existing foundation and ownership

The domain specifications already provide the validators and the first composition point:

- `Mocassin.Core.Diagnostics` owns `Diagnostic`, `DiagnosticSeverity`, `ModelPath`, and the stable-sorting
  `DiagnosticBag`.
- `Mocassin.Core` and `Mocassin.Symmetry` own the per-domain validators and their stable code constants.
- `Mocassin.Packages.Projects.ProjectValidationService` composes Core, Symmetry, `PROJ034`, and `PAR004`
  diagnostics. `ProjectStore` uses it by default; `ProjectEditor` keeps a Core-only default.

This specification does **not** replace that composition. It adds a higher-level pipeline in
`Mocassin.Packages.Projects.Validation`:

- `ProjectValidationService.Validate` remains the public stage-2 composition for existing callers.
- `ProjectValidationPipeline` runs the load/structural stage, calls `ProjectValidationService.Validate` for the
  model/domain stage, then adds cross-domain and feasibility stages.
- `Mocassin.Cli` and `Mocassin.App.ViewModels` consume `ValidationResult`; they do not reimplement any rule.
- `Mocassin.Packages` remains the owner. No new .NET project and no new dependency are introduced.

The pipeline is stateless and thread-safe. Preview services are injected with bounded caches; the pipeline keeps no
diagnostic cache.

### 2. Pipeline API

```csharp
namespace Mocassin.Packages.Projects.Validation;

public enum ValidationStage { Load, Model, CrossDomain, Feasibility, Build }
public enum ValidationStageStatus { Completed, Skipped, Failed }

public sealed record ValidationOptions
{
    public bool IncludeStatistics { get; init; }
    public bool RequireBuildable { get; init; }
    public bool WarningsAsErrors { get; init; }
    public bool RunBuildStage { get; init; }
    public int CellCountA { get; init; } = 1;
    public int CellCountB { get; init; } = 1;
    public int CellCountC { get; init; } = 1;
    public long MaxEstimatedRuleCount { get; init; } = 1_000_000;
    public long MaxEstimatedMemoryBytes { get; init; } = 2L * 1024 * 1024 * 1024;
    public static ValidationOptions Default { get; } = new();
}

public sealed record DiagnosticSummary(int Errors, int Warnings, int Infos);

public sealed record ValidationStageResult(
    ValidationStage Stage, ValidationStageStatus Status, int DiagnosticCount, TimeSpan Elapsed);

public sealed record ValidationContext(
    Project Project,
    ValidationOptions Options,
    DiagnosticCatalog Catalog,
    ImmutableArray<ValidationStageResult> PreviousStages,
    CompiledModel? CompiledModel = null);

public sealed record ValidationResult(
    Guid? ProjectId,
    string? ModelHash,
    string? DocumentHash,
    ProjectLoadFailureKind? LoadFailure,
    bool IsValid,
    DiagnosticSummary Summary,
    ImmutableArray<Diagnostic> Diagnostics,
    ModelStatistics? Statistics,
    ImmutableArray<ValidationStageResult> Stages);

public sealed class ProjectValidationPipeline
{
    public ProjectValidationPipeline(
        IStructurePreviewService? structurePreview = null,
        IEnergyPreviewService? energyPreview = null,
        ITransitionPreviewService? transitionPreview = null,
        IEnumerable<IValidationStage>? additionalStages = null);

    public ValidationResult Validate(
        Project project, ImmutableArray<Diagnostic> loadDiagnostics = default,
        ValidationOptions? options = null, CancellationToken cancellationToken = default);

    public Task<ValidationResult> ValidateFileAsync(
        string projectPath, ProjectStore? store = null,
        ValidationOptions? options = null, CancellationToken cancellationToken = default);
}

public interface IValidationStage
{
    ValidationStage Stage { get; }   // only Build is accepted; any other value is a constructor error
    ImmutableArray<Diagnostic> Validate(ValidationContext context, CancellationToken cancellationToken);
}
```

- `ProjectId`, `ModelHash`, and `DocumentHash` are non-null for any successfully loaded document and null in a
  pre-load failure, matching the `validation-v1` report. `LoadFailure` is null when the document loaded and carries
  the `ProjectLoadFailureKind` from `ProjectStore` otherwise, so `ValidateFileAsync` propagates the parse-vs-I/O
  distinction without re-reading `PROJ002`.
- `IsValid` is true only when no `Error` remains after applying `WarningsAsErrors` and `RequireBuildable` severity
  promotion.
- `Summary` always reports raw Error/Warning/Info counts. A separate policy flag decides the exit code; the JSON
  report carries both `valid` and `exitCode`.
- `Statistics` is independent of policy promotion and of feasibility/budget errors: it is non-null exactly when
  `IncludeStatistics` is set, the document loaded, the `Model` stage produced no error, and every required preview
  succeeded. It is null otherwise. A report may therefore have `valid: false` and a non-null `statistics` object (for
  example budget errors or a promoted warning). `--stats` never changes diagnostics or `valid`.
- `Stages` records skipped stages and per-stage elapsed time. `Completed` means the stage ran (even with warnings);
  `Failed` means it ran and produced at least one raw error; `Skipped` means it did not run. `DiagnosticCount` is the
  number of that stage's diagnostics surviving global sorting and deduplication, so counts sum to the final
  `Diagnostics.Length`. `Elapsed` is measured for every stage the pipeline runs. In the in-memory entry, `Load` is
  `Skipped` with count 0 and `TimeSpan.Zero` when the caller supplies no load diagnostics; with caller diagnostics it
  is `Failed` (if any is an error) or `Completed`, with the surviving count and `TimeSpan.Zero`. Statistics-preview
  diagnostics are attributed to `Feasibility`, which is never skipped while statistics are computed.
- `additionalStages` is the extension point for build checks (parameterization, job templates, package limits, build
  orchestration). Every supplied stage must declare `ValidationStage.Build`; the constructor throws
  `ArgumentException` otherwise.
- `CompiledModel` is optional and populated only by build-time callers after compilation. `validate` leaves it null
  and does not register compiled-bound stages; `build`/`build --preview` construct the context with the compiled
  model and register the job-template stage. This keeps the pipeline usable before compilation without making every
  stage tolerate a missing model.
- `ValidateFileAsync` is the only entry that performs I/O. It uses a `ProjectStore` configured with
  `ValidateOnLoad = false`; if an injected store has `ValidateOnLoad = true`, the pipeline throws
  `ArgumentException` rather than validate twice. CLI and GUI consumers use this entry so load diagnostics are
  produced exactly once.
- Cell counts and budgets are validated when the pipeline runs. `CellCountA/B/C < 1` is a programmer error and throws
  `ArgumentOutOfRangeException`; project content problems remain diagnostics, not exceptions.

### 3. Stage order and ownership

| Stage | Responsibility | Owner | Runs in `validate` |
| --- | --- | --- | --- |
| `Load` | File bounds, UTF-8, JSON/schema, version/migration, I/O diagnostics (OS sharing failures only; the read-only path never checks the editing lock) | `ProjectStore` via `ValidateFileAsync`; caller-owned in the in-memory entry | `ValidateFileAsync` only |
| `Model` | Core graph rules, domain invariants, catalogue/cell/geometry, `PROJ034`, `PAR004` | `ProjectValidationService` | If load succeeded |
| `CrossDomain` | Transition paths versus energy cutoffs, simulation/transition/doping relationships not expressible in one domain | `CrossDomainValidator` | If `Model` has no errors |
| `Feasibility` | Mobile starts, unstable sites, buildability warnings, estimated rule/memory hard limits | `FeasibilityValidator` | If `Model` has no errors |
| `Build` | Parameterization signatures, job-template compatibility, supercell/package limits | Later specifications via `IValidationStage` | Only when `RunBuildStage` is true |

- Load errors stop the pipeline and the result has no `Model`/`CrossDomain`/`Feasibility` diagnostics; `CrossDomain`
  and `Feasibility` are skipped when `Model` has errors; `Statistics` is omitted when it cannot be computed, not
  merely because a feasibility warning exists.
- Cross-domain and feasibility diagnostics are sorted with the model diagnostics into one stable list.
- `validate` sets `RunBuildStage = false` and reports stages 1–4. `build` sets `RunBuildStage = true`; additional
  `Build` stages run after `Feasibility`, in constructor registration order, and only when no earlier stage produced
  an error. A skipped build stage still appears with `Skipped`.
- Consumers that already hold a `Project` call the in-memory entry; GUI and CLI file paths use
  `ValidateFileAsync`, so both report the same stage list.

### 4. Cross-domain and feasibility rules

Only rules that cannot live in one domain are added. Existing domain diagnostics are aggregated, never re-emitted.

| Code | Severity | Rule | Notes |
| --- | --- | --- | --- |
| `ENM018` | Warning | A KMC transition path leaves the relevant stable or unstable environment cutoff | Precise boundary below; spec-05 defines the constant/help, this stage emits it |
| `SIM038` | Warning | A KMC simulation that has at least one transition has no mobile start particle | One per affected KMC simulation; suppressed by `SIM003`/`SIM039`; promoted by `RequireBuildable` |
| `SIM039` | Warning | The model authors at least one KMC simulation with transitions but has no particle mobile in any of them | One model-level diagnostic; suppresses all per-simulation `SIM038`; promoted by `RequireBuildable` |
| `SIM040` | Error | Estimated compiled rule count exceeds `MaxEstimatedRuleCount` | Advisory `TransitionPreview` sum (`long`); the compiler remains authoritative |
| `SIM041` | Error | Estimated energy-table memory exceeds `MaxEstimatedMemoryBytes` | Uses `EnergyCostPreview.EstimatedMemoryBytes`; both budgets live in `ValidationOptions` |

- `SIM003` (no transitions) remains a model warning. `RequireBuildable` promotes `SIM003`, `SIM038`, `SIM039`, and
  `ENM018`; `WarningsAsErrors` promotes every warning.
- `SIM038` and `SIM039` are deliberately non-overlapping and KMC-only: MMC transitions have no start pool. Evaluation
  order:
  1. skip any simulation with zero transitions because `SIM003` already reports it;
  2. skip any simulation whose transitions are rule-invalid (`SIM001`/`TRN` errors) because those already explain why
     no usable transition exists;
  3. among the remaining KMC simulations, if none has a mobile start particle emit `SIM039` once and suppress all
     `SIM038`; otherwise emit `SIM038` only for the simulations that lack a mobile start particle.
  In a mixed model with one empty-transition simulation and one transition-bearing simulation without a mobile start,
  `SIM003` covers only the first and `SIM039` still fires for the second; `SIM003` never suppresses the model-wide
  diagnostic.
- Do **not** duplicate `PAR004`, `PROJ034`, `LAT`, `TRN`, the active `ENM` codes (`ENM001`–`ENM013`,
  `ENM017`–`ENM021`; `ENM002` and `ENM014`–`ENM016` are retired and never emitted), or `SIM001`–`SIM037`; they come
  from the `Model` stage. Site energies are template values validated under `PRM004`/`PRM008`/`PRM014` (spec-09).
- Parameterization signature checks, job-template references, supercell feasibility, and package limits are not rules
  here; they plug into the `Build` stage.
- `ENM018` boundary: for each kinetic transition whose resolved path exists, walk consecutive reference-path positions
  $(p_i, p_{i+1})$. The applicable cutoff is the stable environment cutoff (`Model.StableEnvironment ??
  StableEnvironment.Default`) when $p_i$ is stable, and the cutoff of the `UnstableEnvironment` for $p_i$'s owning
  reference site when $p_i$ is unstable (falling back to the stable cutoff when that environment is absent). The rule
  fires when the minimum-image distance is strictly greater than that cutoff; equality is allowed. Emit at most one
  `ENM018` per transition, at the first offending hop, with `Path.Domain = "kineticTransition"`,
  `Path.ObjectId =` the transition's ID, and `Path.Property = "referencePath[i]"` naming the position left. If the
  usable cutoff is non-positive or non-finite, skip the check because `ENM` validation already reports the invalid
  cutoff. If path resolution produced `TRN020`, `TRN028`, or another path error for that transition, skip `ENM018` to
  avoid a cascade.

### 5. Diagnostic catalogue

The catalogue is the stable, documented surface of all diagnostics. It is a registry over the code constants, not a
replacement for them.

```csharp
namespace Mocassin.Packages.Projects.Validation;

public sealed record DiagnosticDescriptor(
    string Code,
    DiagnosticSeverity DefaultSeverity,
    string Owner,
    string Title,
    string Help,
    string DocumentationAnchor);

public sealed class DiagnosticCatalog
{
    public static DiagnosticCatalog Default { get; }
    public ImmutableArray<DiagnosticDescriptor> All { get; }
    public bool TryGet(string code, out DiagnosticDescriptor descriptor);
}
```

- Composition:
  - `Mocassin.Core.Diagnostics.CoreDiagnosticCatalog` registers the Core code classes, including
    `ProjectDiagnosticCodes`.
  - `Mocassin.Symmetry.Diagnostics.SymmetryDiagnosticCatalog` is a new public type in `Mocassin.Symmetry` that
    registers `STR`/`SYM` codes by reading the existing internal `StructureDiagnosticCodes` and
    `SymmetryDiagnosticCodes` constants inside their own assembly. The constants stay internal; no reflection.
  - `DiagnosticCatalog` composes Core + Symmetry + package codes and the cross-domain codes.
  - `JOB` codes are added when job expansion defines them; they are not stubbed here.
- `DiagnosticCatalog.All` is sorted by ordinal code. Duplicate codes are a test failure.
- Completeness is proved by assembly-local tests: Core asserts every `public const` code in the Core code classes is
  registered; Symmetry does the same for its internal constants via `InternalsVisibleTo`; the package test asserts the
  composed catalogue is exactly the union of the domain catalogues plus the package/cross-domain codes, and that every
  public package code is registered. A docs-drift test proves every catalogue code appears in
  `../../../docs/reference/diagnostics.md` and that the page has no extra code.
- Descriptors are split by domain into files under `Mocassin.Packages/Projects/Validation/Diagnostics/`
  (`CoreDescriptors.cs`, `SymmetryDescriptors.cs`, `PackageDescriptors.cs`, `Step07Descriptors.cs`) to stay inside
  the file/folder limits.
- `Diagnostic.Hint` remains the actionable per-instance hint; the catalogue `Help` is the general help text used by the
  GUI and documentation and must not contradict the hint.
- `DiagnosticBag` provides the stable severity/code/domain/object/property/message ordering. The pipeline deduplicates
  exact `(Code, Path, Message)` triples after sorting and records duplicate suppression in tests.

### 6. Model statistics

`ModelStatistics` is advisory but accurate enough to warn before an expensive build. The preview-based rule/memory
estimates always run in the feasibility stage so `SIM040`/`SIM041` do not depend on `--stats`; the full statistics
record is materialised and returned only when `--stats` is requested.

```csharp
public sealed record ModelStatistics(
    int ParticleCount, int ParticleSetCount, int ReferenceSiteCount,
    long P1PositionCount, long StablePositionCount, long UnstablePositionCount,
    int KineticTransitionCount, int MetropolisTransitionCount, int ClusterCount,
    long EstimatedPairInteractionCount, long EstimatedUniqueClusterPermutations,
    long EstimatedRuleCount, long EstimatedMemoryBytes,
    int CellCountA, int CellCountB, int CellCountC, long EstimatedPositions);
```

- Counts that can exceed `int` — P1/stable/unstable positions, pair interactions, cluster permutations, memory,
  estimated positions, and the rule total — are `long`. The $63^9$ cluster case would overflow `int`. The
  per-transition preview exposes `int ExpectedRuleCount`, but the statistics service accumulates the sum in `long`,
  and `MaxEstimatedRuleCount` is `long` so the budget check cannot overflow.
- `P1PositionCount` is the total unit-cell P1 position count. `StablePositionCount` and `UnstablePositionCount`
  partition it by the owning reference site's stability.
- $EstimatedPositions = P1PositionCount \times A \times B \times C$. The pipeline defaults the cell counts to 1×1×1;
  job expansion passes the authored default-supercell counts.
- Sources:
  - particle, particle-set, reference-site, transition, and cluster counts come from the immutable model;
  - `P1PositionCount` is `StructurePreview.PositionList.Length`; stable/unstable counts partition the same preview's
    orbits by stability;
  - `EstimatedPairInteractionCount` is `EnergyCostPreview.UniquePairInteractionCount` (distinct `EnergyId` pair
    tables), not the sampled `PairImageCount`; `EstimatedUniqueClusterPermutations` and `EstimatedMemoryBytes` come
    from the cluster cost entries and the energy cost preview;
  - `EstimatedRuleCount` is the `long` sum of `TransitionPreview.ExpectedRuleCount` over the authored kinetic and
    Metropolis transitions, **before** conservation filtering and deduplication; the compiler remains authoritative.
- The 1,000,000-rule and 2 GiB-memory defaults are initial guardrails, not physical constants, chosen to fail fast
  before the package writer's practical limits. They are documented as advisory thresholds and may be tuned when rule
  generation and package/supercell limits are fixed.
- If a required preview fails, `Statistics` is null and its diagnostics are appended under the `Feasibility` stage.
  The pipeline does not throw for project or preview failures.
- Statistics are not persisted in the project and are not part of the model hash.

### 7. CLI contract

```text
mocassin validate <project.mocprj> [--json] [--warnings-as-errors] [--stats]
```

- Loads the project read-only through `ProjectStore`; it never writes, locks for edit, migrates in place, or mutates
  the model. It calls `ProjectValidationPipeline.ValidateFileAsync`, which uses `ProjectStoreOptions.ValidateOnLoad =
  false` so the model/domain stage runs exactly once. Existing store callers keep the default `true`.
- `ProjectLoadResult` gains a structured `ProjectLoadFailureKind` (`None`, `NotFound`, `TooLarge`, `Io`,
  `InvalidContent`) set at the existing failure points. `ValidateFileAsync` copies it to `ValidationResult.LoadFailure`;
  the CLI maps `NotFound`/`TooLarge`/`Io` to exit 3 and `InvalidContent` (BOM, UTF-8, malformed JSON, schema,
  migration) to exit 1. The read-only path never acquires the editing lock; an OS sharing/I/O denial surfaces as
  `Io`/exit 3.
- Exit codes:
  - `0` — valid under the selected policy (warnings allowed unless `--warnings-as-errors`);
  - `1` — validation/model errors, promoted warnings, or project content that cannot be parsed or migrated;
  - `2` — usage/argument error;
  - `3` — file not found, unreadable, or other I/O failure.
- `--json` prints exactly one JSON report to stdout for every invocation, including usage errors and load failures;
  human progress and errors go to stderr. For a pre-load failure the report carries `projectId`, `modelHash`, and
  `documentHash` as null, an empty `diagnostics` array when the failure occurred before a store diagnostic existed,
  and the matching `exitCode`/`valid: false`. The report is the `validation-v1` contract in [`data-contracts.md`](data-contracts.md) §5.6.
- Human output is a stable table: severity, code, message, object/property, hint. The summary follows the table.
- `--stats` computes and prints/emits statistics. Without it, the JSON report has `"statistics": null` and human
  output omits the table.
- The command uses the same `ValidationResult` as the GUI. `valid` is the policy-adjusted result; `summary` keeps raw
  counts.
- A minimal hand-written parser may be used for `validate`; the CLI specification extends the same command surface and
  may replace the parser behind it without changing `validate` semantics.

### 8. GUI contract

- The GUI calls `ProjectValidationPipeline.ValidateFileAsync` (or passes its parsed project plus load diagnostics to
  the in-memory entry) with a cancellation token and a debounce policy; it does not call domain validators directly and
  does not let `ProjectStore` validate on load as well.
- With no errors, the status bar shows raw warning/info counts and a "model valid" indicator.
- With errors, the validator panel lists `Diagnostic.Code`, `Severity`, `Message`, `Path.Domain`, `Path.ObjectId`, and
  `Path.Property`.
- Double-click navigates via `ModelPath` to the owning editor and property. `Related` paths are secondary navigation
  targets.
- "Revalidate" runs the pipeline with cancellation and a timestamp; it never mutates the project.
- Statistics are shown in the model-overview panel only when the overview option enables `IncludeStatistics`; clicking
  a count navigates to the relevant editor.
- This specification defines only the `ValidationResult`/`ModelStatistics` contract; the panels and commands are GUI
  work.

### 9. Performance, caching, cancellation, determinism

- Reuse the existing structure, energy, and transition preview caches. The pipeline adds no second diagnostic cache.
- Target on a laptop for the ceria sample: `validate` without statistics < 200 ms; `validate --stats` < 2 s; a model
  with 10k P1 positions validates without pathological memory growth, with full statistics materialisation opt-in.
- Cancellation is checked between stages, per transition in the cross-domain stage, per simulation in the feasibility
  stage, and before and after each statistics preview call. The preview-service methods take no `CancellationToken`, so
  one preview call is atomic; adding tokens to those interfaces is a later change. A cancelled run returns no partial
  result and exits non-zero without writing.
- No allocation-heavy reflection over diagnostics in the hot path; the catalogue is static.
- `DiagnosticBag` ordering is the contract: severity (Error, Warning, Info), code, domain, object ID, property,
  message. This specification reuses it and adds deterministic deduplication.
- Validation never mutates the project. A test compares model and document hashes before and after validation.
- Same project, options, catalogue, and contract versions produce the same diagnostics and statistics (timings
  excepted).

### 10. Deferred scope

- Build-stage checks (parameterization, job templates, supercells, package limits) belong to later specifications.
- GUI panels, navigation, and editor integration are GUI work.
- Compiled rule generation and rule ambiguity belong to spec-08.
- Localisation is post-1.0; messages are English and keyed by code.
- No persistent diagnostic-result cache is introduced; preview caches are enough.

## Interfaces and contracts

- `ValidationResult` is the single result contract for CLI and GUI; `valid` and `exitCode` reflect policy, `summary`
  reflects raw counts.
- Stage statuses and per-stage diagnostic counts are part of the report and sum to the final diagnostic count.
- `validation-v1` is the JSON schema; pre-load failures carry null identity fields and the matching exit code.
- `DiagnosticDescriptor` lives in `Mocassin.Core.Diagnostics` so Core and Symmetry can return descriptors without
  referencing `Mocassin.Packages`; `DiagnosticCatalog` composes the descriptor sets in `Mocassin.Packages`.
- `IValidationStage` accepts only `ValidationStage.Build` and runs only when `RunBuildStage` is true.
- Diagnostic ordering and deduplication are stable and part of the contract.

## Acceptance criteria

- The ceria sample validates with zero errors and the warning set recorded in its fixture.
- Every code emitted by the pipeline and the stage-2 validators has a catalogue entry with expected severity, path,
  and hint.
- The catalogue has no duplicate or undocumented codes.
- Validation never mutates the project; model and document hashes are unchanged.
- Diagnostics are deterministically sorted and deduplicated.
- `mocassin validate --json` validates against the `validation-v1` schema, including load-failure reports.
- Exit codes match the contract, including warnings-as-errors, parse failures, and I/O versus validation errors.
- `--stats` is opt-in and deterministic; statistics are null only when not requested, the document did not load, the
  model stage failed, or a preview failed; `--stats` never changes diagnostics or `valid`.
- Ceria validation completes in < 200 ms; ceria `--stats` completes in < 2 s.
- The GUI can navigate from every diagnostic `ModelPath` to an object/property (contract-level path coverage here;
  interactive navigation is GUI work).

## Test strategy

| Test | Assertion |
| --- | --- |
| Pipeline order | Load → Model → CrossDomain → Feasibility; later stages skip on earlier errors; in-memory Load is `Skipped` without caller diagnostics and `Failed`/`Completed` with them |
| No mutation | Model and document hashes unchanged after validation |
| Catalogue completeness | Every code constant appears once; no duplicate or undocumented code |
| Catalogue docs drift | `../../../docs/reference/diagnostics.md` matches the catalogue exactly |
| Per-code emission | Every emitted code has a real fixture/test with severity, path, and hint |
| Cross-domain | `ENM018` fires at the documented hop/cutoff boundary; no cascade after `TRN020`/`TRN028` |
| Feasibility | `SIM038`–`SIM041` trigger at the documented boundaries; `SIM039` suppresses `SIM038`; mixed `SIM003`/`SIM039` models behave as specified; MMC excluded; `RequireBuildable` promotes the buildability set |
| Determinism | Same project/options yields identical ordered diagnostics and statistics |
| Deduplication | Exact duplicate `(code, path, message)` is emitted once |
| Statistics | Counts and estimates match hand-computed small models; null only per §2; non-null with `SIM040`/`SIM041` |
| Statistics sources | P1/stability counts match `StructurePreview`; pair interactions/permutations/memory match `EnergyCostPreview`; rule total is a `long` sum |
| CLI human output | Stable columns and summary for good/bad projects |
| CLI JSON | `validation-v1` schema, exit code, `valid`, `summary`, `--stats` nullability, load-failure nulls |
| CLI errors | Missing file, malformed JSON, unreadable file, and usage errors map to 3/1/3/2 with one report; `LoadFailure` carries the parse/I/O distinction |
| Build extension | A `Build` stage runs only with `RunBuildStage`; non-`Build` stages are rejected; skipped reasons are recorded |
| Performance | Ceria < 200 ms without stats and < 2 s with stats |
| Cancellation | Cancelled validation returns no partial success and writes nothing |

## Dependencies

- Depends on specs 01–06 for the diagnostics, domain validators, previews, and model hashes.
- Constrains spec-08 through spec-12: build-stage checks plug into `IValidationStage`, and the CLI extends the command
  surface.
- The [`data-contracts.md`](data-contracts.md) §5.6 `validation-v1` report is the cross-cutting contract.
- Open question: the exact buildability-promotion set (`SIM003`, `SIM038`, `SIM039`, `ENM018`) is fixed here; a later
  buildability rule must be added to the same set deliberately.
- Open question: the performance targets are laptop-class and may be re-baselined when the sample models grow, but the
  `--stats` opt-in and `valid`-independence guarantees are stable.

## Risks

| Risk | Mitigation |
| --- | --- |
| Diagnostic codes become unstable | Treat them as API; catalogue completeness and docs-drift tests |
| Duplicate/conflicting messages | Deduplicate by code + path + message; aggregate, never re-emit stage-2 codes |
| Expensive feasibility/statistics | `--stats` opt-in; reuse preview caches; cancellation; hard budgets |
| Validation diverges from compilation | Share sampling/rule/preview code; compiler parity tests; mark estimates advisory |
| A build stage is invented too early | `IValidationStage` is the only extension point, restricted to `Build` and gated on `RunBuildStage` |
| `ENM018` cascades after path errors | Emit only for resolved paths; skip on existing path errors |
| CLI parser rework | Isolate parsing behind the command surface; a later CLI can replace the parser without changing `validate` semantics |
