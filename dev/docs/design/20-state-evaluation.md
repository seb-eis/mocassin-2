# Design 20 — State Reader, Result Collection, and Evaluation API

- **Change:** `change/20-state-evaluation`
- **Base:** `main` at `daae21ca8c458d3183adb3f0b927b57274d6af1f`
- **Specification:** [spec 20](../specifications/spec-20-state-reader-and-evaluation-api.md)
- **Extras:** `design-review` (owner's standing choice)
- **Status:** frozen design for review; no implementation yet. This note is working-only and is deleted before the merge.

This design resolves the spec-20 formats, APIs, collection layout, formulas, CLI, tests, and deferred scope against the
implemented 18A/18B/18C, 19A/19B/19D, 26A–26C, and ADR 0011/0012/0013/0019/0022 contracts. Where the specification
and the repository disagree, the resolution is stated in the numbered sections below and the affected normative
pages are listed in §8.4. The most important resolved gaps are:

1. **Collection layout.** The solver already writes the ADR 0019 1000-job shards (`<jobs-root>/<shard>/<p>-...`).
   `collect` uses that layout only (plus the explicit-shard `--io` form); legacy `Job%05d` is rejected with a hint.
   Spec-20 §5 and the CLI reference are corrected in the same implementation change.
2. **P1 coordinates for coordination.** The v1 `.msl` `structure.positions` payload has no fractional coordinates,
   while spec-20's coordination evaluation needs absolute P1 geometry. This change adds an **additive optional**
   `fractional` member to each position under the ADR 0013 addendum (no major bump, no signature change), writes it
   from the real writer, and fails closed for coordination on an old package without it. Other evaluations never
   require the member.
3. **MMCFE database location and state-less evaluation.** `.msr` has no column for `mmcfe.db`. `evaluate` gains
   `--dir <jobs-root>` (default: the package directory) and resolves `<p>-mmcfe.db` through the same ADR 0019 shard
   resolver as collection. `JobContext.PrimaryState` is nullable so a valid 19D completed `NoSaving`/`--no-state`
   MMCFE database without `.mcs` evaluates; state-requiring queries return `RES010`.
4. **Evaluation outputs and failure semantics.** CSV is long-format with a documented metadata header; JSON is a
   versioned `evaluation-v1` envelope whose `rows` are the same long-format row objects. Every query has a complete
   row/column, `parameters`, and per-quantity `units` contract. Evaluation continues after a per-job failure and
   returns explicit per-job outcomes; `MmcfeEvaluation` returns one `MmcfeResult` per job with per-variant entries and
   `MmcfeEvaluation.SummarizeSamples` for SEM.
5. **Fixtures.** The manifest's planned `tests/contracts/package-v1.msl`/`.msr` names are materialized as the
   current real-writer/real-solver pair. `tests/contracts/packages/msl-v1/` is regenerated as the current-major
   writer fixture (with the additive `fractional` member); `tests/contracts/packages/amend-1-net10/` remains the
   named byte-fixed pre-change package used to prove the coordination `RES012` absence rule.
6. **`σ_norm`.** The parity convention is the original `σ_norm,s = MobilityToConductivity(mobility_s, 1, n_s) =
   u_s · 1 · n_s · e = σ_s / z_s` with the signed charge number `z_s`; no scientific correction is made. Negative
   charges therefore give a negative `σ_norm`, and `σ_norm,total` is the signed sum over charge-carrying species.

## 1. Change boundary, ordered commits, and dependencies

### 1.1 Scope

In scope for this change:

- `Mocassin.Contracts`: `.mcs` wire DTOs (`Mocassin.Contracts.State`) and the new `RES` diagnostic descriptors
  (`Mocassin.Contracts.Results`), plus the additive optional `fractional` member on the package position DTO.
- `Mocassin.Results.State`: the safe MessagePack `.mcs` reader, options, validation, and typed errors.
- `Mocassin.Results.Packages` / `.Store` / `.Context`: read-only `ResultPackage` over `.msl`+`.msr`, `PackageInfo`,
  `ResultsInfo`, `JobInfo`, `JobQuery`, `JobContext`, `ParameterizedModel`, `SimulationModel`, `LatticeGeometry`,
  the `.msr` schema reader/writer, external-state store, and exclusive collector lock.
- `Mocassin.Results.Collection`: transactional, idempotent, sharded-layout collector using the real `.mcs` reader
  and `.msl`/`.msr` binding.
- `Mocassin.Results.Evaluation`: `JobEvaluation<TResult>` plus every evaluation class and result type for particle
  counts, lattice/ensemble metadata, displacement, squared displacement/MSD, diffusion, mobility/conductivity/
  Nernst–Einstein/Haven, transition mobility, correlation/Onsager, static tracking, jump statistics, coordination,
  and MMCFE free energy.
- `Mocassin.Packages`: writer emits `fractional` on each `structure.positions` entry; no other package-format change
  (no version bump, no signature change, no new table).
- `Mocassin.Cli`: implemented `collect` and `evaluate` commands, `collect-v1`/`evaluation-v1` contracts and generated
  schemas, CSV/JSON outputs, CLI help/docs/diagnostics, and removal of `collect`/`evaluate` from the reserved set.
- Shared formula fixture `tests/contracts/evaluation/formula-vectors-v1.json` and its manifest entry, for spec-22 to
  consume; current `tests/contracts/packages/msl-v1/` regeneration; current real-writer/real-solver
  `tests/contracts/package-v1.msl`/`.msr` and `tests/contracts/job-folder/` fixtures; contract, API-baseline, and
  docs updates.

### 1.2 Deferred / non-goals

- Spec 21 analysis/aggregation/fits/plots/reports and Parquet export (CSV/JSON only; `--format parquet` is usage
  `CLI001`/2).
- Spec 22 Python `mocassin-analysis` implementation; this change only defines the shared formula-vector fixture and
  manifest that spec 22 will read.
- Spec 28 GUI run monitoring, dashboard, collection action, and MMCFE UI; no GUI edits.
- Solver behaviour, `.mcs` schema, MMCFE database schema, `.msl` table schema, and format-version changes. The only
  format-adjacent change is the additive optional `fractional` position member required for coordination (see §2.5).
- `mocassin simulate`, `mocassin export`, full `mocassin clean` deletion, and shard-aware clean listing; they remain
  reserved/unchanged.
- Streaming serialization formats larger than the documented `.mcs` workload; no memory mapping or native structs.
- Remote/shared-filesystem locking beyond POSIX/Linux/macOS/Windows local file locking; no network lock service.

### 1.3 Ordered implementation commits

The branch keeps the design note as its first commit and has **one completion review** over the whole change. Each
implementation commit builds and passes its own focused tests; docs/fixtures/baselines land in the same commit as the
code they describe.

1. **Design freeze** — `dev/docs/design/20-state-evaluation.md` only (this commit; `docs` gate only).
2. **20A — state document and reader** — Contracts `.mcs` DTOs/vector formatter, `Mocassin.Results.State.McsReader`
   and validation/options/errors, `McsReaderTests`/cross-language summary tests, and the `RES` descriptor family with
   catalog test updates. No CLI or evaluation.
3. **20B — package/results access and model context** — additive `fractional` writer/mapper; regenerate current
   `packages/msl-v1/` and update `package-v1` fixture plan; `.msr` schema reader and binding validation;
   `PackageHeaderReader` lightweight open refactor; `ResultPackage`, `PackageInfo`, `ResultsInfo`, `JobQuery`,
   `JobInfo`, `JobContext` (nullable `PrimaryState`), `ParameterizedModel`, `SimulationModel`, `LatticeGeometry`,
   external-state reader; read-only/binding/model-cache/disposal/absent-state tests.
4. **20C — collection and `.msr` persistence** — shard layout resolver, `solver.json` reader/hard-crash synthesis,
   state/log collection, external state files, `.msr.lock`, atomic new-store create and fsynced existing-store
   update, transactional batched upserts, idempotency/force/jobs/dry-run, mutually exclusive outcome taxonomy,
   `collect-v1` library request/summary; collection/lock/transaction/layout/taxonomy tests.
5. **20D — evaluation API** — `JobEvaluation<TResult>` bounded ordered pipeline with per-job outcome/error surface,
   all evaluation classes and result types, MMCFE reader/WHAM evaluator (including state-less NoSaving path),
   coordination geometry/limits, shared formula-vector fixture and `.NET` formula/acceptance/property tests;
   PublicAPI refresh.
6. **20E — CLI, docs, and final fixtures** — `collect`/`evaluate` command graph/bindings, reports and manifest
   schemas (`collect-v1`, `evaluation-v1`), complete per-query CSV/JSON writers, CLI tests, `package-v1.msl`/`.msr`
   and `job-folder` real-solver fixtures, `msl-v1` regeneration, normative/spec/CLI-reference/diagnostics docs,
   AGENTS/README/parity/API-baseline updates; merge current `main`, run `./tools/verify.sh all --require` once at
   the final freeze.

### 1.4 Dependencies and land order

- **Spec 18** owns the `.mcs` schema, Rust `mocassin-state` validation, state hashes, and write points; this change
  reads `tests/contracts/state-v1.mcs`/`state-v1-mmc.mcs` for reader summary/validation tests and mirrors the Rust
  validation rules in .NET. `state-v1.mcs` is a synthetic Rust test model and is not paired with a package; real
  evaluation acceptance uses the solver-produced `package-v1` fixtures (§1.1). No Rust change is planned; adding
  `fractional` to the `.msl` model payload leaves `.mcs` and `mocassin-state` untouched.
- **Spec 19** owns the ADR 0019 shards, `solver.json`, logs, exit codes, and `<p>-mmcfe.db`; this change reads those
  formats and must not alter solver output. The 19A/19B/19D fixtures and shard names are the collection source of
  truth; the `package-v1` fixture includes a real 19D MMCFE run with `--no-state`/`NoSaving` provenance for state-less
  evaluation.
- **Spec 22** depends on this change's formula vectors, `.mcs`/`.msr` readers, and units. This change lands first and
  adds `tests/contracts/evaluation/formula-vectors-v1.json` (format `mocassin.formula-vectors`, formatVersion 1)
  and its manifest entry; spec 22 consumes the same file without changing it.
- **Spec 21** consumes the evaluation API, units, CSV/JSON row contract, and `.msr` queries; this change lands
  first. **Spec 28** consumes `ResultPackage`/collector/evaluation and the shard resolver; it lands later.
- **Contract/data-contract amendments** in this change: `.msl` position `fractional` (additive optional, ADR 0013),
  `collect`/`evaluate` CLI grammar and reports, `.msr` external-path convention, fixture names, and the resolved
  evaluation output contracts. All are listed in §8.4.

## 2. Package and results access contracts

### 2.1 Project graph and ownership

`Mocassin.Results` keeps its existing references to `Mocassin.Core` and `Mocassin.Contracts` only. It **does not**
reference `Mocassin.Packages`, `Mocassin.Compilation`, or `Mocassin.Symmetry`; a structure/architecture test asserts
that absence. Existing `PackagePayloadDecoder`, `PackageReader`, `PackageVerifierEngine` (the `PKG` verifier
engine), and `PackageJobReader` stay in `Mocassin.Results.Packages.Internal`. The lightweight access path is a new
internal `PackageHeaderReader` (plus shared `PackageSchemaReader` helpers extracted from `PackageReader` for the
required table/column/index/schema_info checks): it validates `application_id`/`user_version`/schema_info and reads
only scalar metadata/counts/max-job-id/signatures, without `PRAGMA integrity_check` and without decoding payloads.
`PackageReader` remains the full inspector/verifier path; `ResultPackage` uses `PackageHeaderReader`,
`PackageJobReader`/`PackageSchemaReader`, and `PackagePayloadDecoder.TryDecodeModel`/`TryDecode<JobPayload>` lazily.
The build-time `Mocassin.Packages.Parameterization.ParameterizedModel` (CompiledModel + values + signature) is
**not** imported or mirrored. `Mocassin.Results.Context.ParameterizedModel` is a read-only evaluation view over the
decoded `Mocassin.Contracts.Packages.ModelPayload` DTO plus validated geometry/index projections; it is distinct by
namespace and construction (no compiler/parameterization dependencies).

Ownership:

| Concept | Owner/namespace | Notes |
| --- | --- | --- |
| `.mcs` wire DTOs | `Mocassin.Contracts.State` | `McsDocument`, `McsMetadata`, `McsCycleCounter`, `McsVector3`, `McsHistogram`, `McsJumpStatistics`, `McsEnergySample`, `McsTrackerCounts`, `McsUnits`, `McsRunner`; MessagePack attributes only, no I/O or validation. |
| `.mcs` reader/validation | `Mocassin.Results.State` | `McsReader`, `McsReaderOptions`, `McsReaderException`; semantic validation and safe decode. |
| Package/results pair | `Mocassin.Results.Packages` | `ResultPackage`, `ResultPackageOptions`, `PackageInfo`, `JobInfo`, `JobResultInfo`, `JobQuery`; combines read-only `.msl` metadata with `.msr` state. |
| Results store | `Mocassin.Results.Store` | `ResultsInfo`, `ResultStatus`, `.msr` schema reader/writer, external-state files, lock, row upsert. |
| Model/geometry context | `Mocassin.Results.Context` | `JobContext`, `ParameterizedModel`, `SimulationModel`, `LatticeGeometry`. |
| Collection | `Mocassin.Results.Collection` | `ResultCollector`, `CollectRequest`, `CollectSummary`, `CollectJobOutcome`, `JobFolderLayout`, `SolverSummary`. |
| Evaluation | `Mocassin.Results.Evaluation` (+ subfolders `Metadata`, `Transport`, `Correlation`, `JumpStatistics`, `Coordination`, `Mmcfe`) | `JobEvaluation<TResult>`, `EvaluationOptions`, `Vector3D`, every evaluation and result record. |
| Diagnostics/exceptions | `Mocassin.Contracts.Results` and `Mocassin.Results.Diagnostics` | Stable `RES` codes/descriptors in Contracts; `ResultsException` in Results. |
| CLI presentation | `Mocassin.Cli/Collect` and `Mocassin.Cli/Evaluate` | Command, bindings, reports, CSV/JSON writers, exit mapping; no scientific formulas. |

Planned folder layout stays within the structure policy (PascalCase concept folders, ≤20 files per folder, depth ≤4):
`Mocassin.Contracts/State/` and `Mocassin.Contracts/Results/`; `Mocassin.Results/{State,Store,Packages,Context,Collection,Evaluation,Diagnostics}/`; `Mocassin.Cli/{Collect,Evaluate}/`.

### 2.2 Exact public API

```csharp
namespace Mocassin.Results.Packages;

public sealed class ResultPackage : IAsyncDisposable
{
    public static Task<ResultPackage> OpenAsync(
        string packagePath, string? resultsPath = null, CancellationToken cancellationToken = default);
    public static Task<ResultPackage> OpenAsync(
        ResultPackageOptions options, CancellationToken cancellationToken = default);
    public string PackagePath { get; }       // resolved full path
    public string ResultsPath { get; }       // resolved full path
    public string JobsRoot { get; }          // resolved full path from ResultPackageOptions.JobsRoot
    public PackageInfo Package { get; }
    public ResultsInfo Results { get; }
    public IAsyncEnumerable<JobInfo> QueryJobsAsync(
        JobQuery query, CancellationToken cancellationToken = default);
    public Task<JobContext> LoadJobAsync(int jobId, CancellationToken cancellationToken = default);
    public Task<ParameterizedModel> LoadModelAsync(
        string signature, CancellationToken cancellationToken = default);
    public ValueTask DisposeAsync();
}

public sealed record ResultPackageOptions
{
    public string? ResultsPath { get; init; }          // null => <package-stem>.msr
    public string? JobsRoot { get; init; }             // null => package directory; MMCFE/shard lookup
    public McsReaderOptions StateReaderOptions { get; init; } = new();
}

public sealed record PackageInfo(
    string Path, string Sha256, int FormatVersion, string AppVersion, DateTimeOffset CreatedUtc,
    Guid ProjectId, string Generator, string JobSelection, string SymmetryContractVersion,
    string SpaceGroupDataVersion, string SpaceGroupDataSha256,
    int ModelCount, int LatticeCount, int JobCount, int MaxJobId);

public sealed record ResultsInfo(
    string Path, int FormatVersion, string AppVersion, DateTimeOffset CreatedUtc,
    DateTimeOffset? LastCollectedUtc, string Generator, string PackageSignature,
    int PackageFormatVersion, int ResultCount);

public sealed record JobInfo(
    int JobId, SimulationKind Kind, string CollectionName, string ConfigName,
    int CollectionIndex, int ConfigIndex, int JobIndex, double TemperatureK, double ElectricFieldVm,
    ulong TargetMcsp, int WriteOutCount, ulong PreRunMcsp, ulong? TimeLimitS, double? MinSuccessRate,
    int LatticeA, int LatticeB, int LatticeC, string DopingInfo, uint Flags,
    string ModelSignature, string LatticeSignature, JobResultInfo? Result);

public sealed record JobResultInfo(
    ResultStatus Status, int? ExitCode, DateTimeOffset? StartedUtc, DateTimeOffset? CompletedUtc,
    double? WallTimeS, string? ErrorMessage,
    string RunStateStorage, string? RunStatePath, string? RunStateSha256, long? RunStateLength,
    string PreRunStateStorage, string? PreRunStatePath, string? PreRunStateSha256, long? PreRunStateLength,
    DateTimeOffset UpdatedUtc);

public sealed record JobQuery
{
    public static JobQuery All { get; } = new();
    public IReadOnlyList<int>? JobIds { get; init; }   // null = all; treated as a set
    public SimulationKind? Kind { get; init; }
    public string? CollectionName { get; init; }
    public string? ConfigName { get; init; }
    public double? MinTemperatureK { get; init; }
    public double? MaxTemperatureK { get; init; }
    public double? MinElectricFieldVm { get; init; }
    public double? MaxElectricFieldVm { get; init; }
    public ResultStatus? Status { get; init; }
    public ulong? MinTargetMcsp { get; init; }
    public ulong? MaxTargetMcsp { get; init; }
}

namespace Mocassin.Results.Store;

public enum ResultStatus { Pending, Running, Completed, Failed, Cancelled, Aborted }

namespace Mocassin.Results.Context;

public sealed class JobContext : IAsyncDisposable, IDisposable
{
    public JobInfo Info { get; }
    public ParameterizedModel Model { get; }
    public SimulationModel Simulation { get; }
    public LatticeGeometry Geometry { get; }
    public McsReader? PrimaryState { get; }   // null for a collected state-less result
    public McsReader? PreRunState { get; }
    public ValueTask DisposeAsync();
    public void Dispose();
}

namespace Mocassin.Results.State;

public sealed class McsReader : IDisposable
{
    public static McsReader Open(string path, McsReaderOptions? options = null);
    public static McsReader FromBytes(ReadOnlyMemory<byte> bytes, McsReaderOptions? options = null);
    public McsDocument State { get; }
    public McsMetadata Metadata => State.Metadata;
    public ReadOnlyMemory<byte> Lattice => State.Lattice;
    public IReadOnlyList<McsCycleCounter> Counters => State.Counters;
    public IReadOnlyList<McsVector3> GlobalTrackers { get; }
    public IReadOnlyList<McsVector3> MobileTrackers { get; }
    public IReadOnlyList<McsVector3> StaticTrackers { get; }
    public IReadOnlyList<uint> MobileMapping { get; }
    public IReadOnlyList<McsJumpStatistics> JumpStatistics { get; }
    public IReadOnlyList<McsEnergySample> EnergySamples { get; }
    public void Dispose();
}

public sealed record McsReaderOptions
{
    public long MaxEncodedBytes { get; init; } = 4_294_967_296; // matches Rust ReaderLimits default
    public int MaxSingleArrayBytes { get; init; } = 2_147_483_591; // Array.MaxLength on net11.0
    public int MaxDepth { get; init; } = 8;
}

namespace Mocassin.Results.Evaluation;

public enum CoordinationAggregation { CellSite, Local }

public sealed record CoordinationOptions
{
    public CoordinationAggregation Mode { get; init; } = CoordinationAggregation.CellSite;
    public double MaxDistanceAngstrom { get; init; } = 4.0;
    public double DistanceToleranceAngstrom { get; init; } = 1e-5;
}

public sealed record MmcfeOptions
{
    public double? TemperatureK { get; init; } // null => job temperature
}

public sealed record EvaluationOptions
{
    public int MaxDegreeOfParallelism { get; init; } = 0; // 0 => min(processor count, selected jobs)
    public bool SkipVacancies { get; init; } = true;
    public bool YieldImmobile { get; init; } = false;
    public long MaxEntriesPerJob { get; init; } = 1_000_000;
    public McsReaderOptions StateReaderOptions { get; init; } = new();
    public CoordinationOptions Coordination { get; init; } = new();
    public MmcfeOptions Mmcfe { get; init; } = new();
}

public sealed record EvaluationFailure(int JobId, ResultsException Error);

public sealed record EvaluationItem<TResult>(int JobId, TResult? Result, EvaluationFailure? Failure)
    where TResult : class
{
    public bool IsSuccess => Failure is null;
}

public sealed record EvaluationRun<TResult>(
    int SelectedCount, ImmutableArray<TResult> Results, ImmutableArray<EvaluationFailure> Failures)
    where TResult : class;

public abstract class JobEvaluation<TResult> where TResult : class
{
    protected JobEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null);
    protected ResultPackage Package { get; }
    protected JobQuery Query { get; }
    protected EvaluationOptions Options { get; }
    public IReadOnlyList<TResult> Result { get; }
    public IReadOnlyList<EvaluationFailure> Failures { get; }
    public Task<EvaluationRun<TResult>> RunWithOutcomesAsync(CancellationToken cancellationToken = default);
    public Task<IReadOnlyList<TResult>> RunAsync(CancellationToken cancellationToken = default);
    public IAsyncEnumerable<EvaluationItem<TResult>> EvaluateJobsAsync(CancellationToken cancellationToken = default);
    protected abstract TResult Evaluate(JobContext job);
    protected virtual void Prepare() { }
}

public readonly record struct Vector3D(double X, double Y, double Z)
{
    public double Magnitude { get; } // sqrt(X²+Y²+Z²), finite-checked by callers
}

namespace Mocassin.Results.Diagnostics;

public class ResultsException : Exception
{
    public string Code { get; }
    public int? JobId { get; }
    public string? Path { get; }
    public ResultsException(
        string code, string message, int? jobId = null, string? path = null, Exception? innerException = null);
}

namespace Mocassin.Results.State;

public enum McsErrorKind { Io, Format, Version, Decode, SizeCap, Validation }

public sealed class McsReaderException : Mocassin.Results.Diagnostics.ResultsException
{
    public McsErrorKind Kind { get; }
    public McsReaderException(
        McsErrorKind kind, string code, string message, string? path = null, Exception? innerException = null);
}
```

`ResultStatus` maps to exact `.msr` strings (`pending`, `running`, `completed`, `failed`, `cancelled`, `aborted`).
`SimulationKind` is the existing `Mocassin.Core.Model.Simulations.SimulationKind` (`Kmc`/`Mmc`). `McsReader` returns
empty read-only lists for absent optional/KMC-fields-in-MMC, never `null`; `State` exposes the validated document
with those optional members normalized to empty immutable arrays. `ResultPackage.JobsRoot` is the resolved full
path from `ResultPackageOptions.JobsRoot` (default: package directory) and is used only by MMCFE database lookup; all
other evaluations read `.msl` and `.msr` only. `EvaluationOptions.Coordination` and `.Mmcfe` are always
non-null; CLI mapping is `--coordination-mode cell|local` → `Coordination.Mode =
CoordinationAggregation.CellSite|Local`, `--max-distance <Å>` → `Coordination.MaxDistanceAngstrom`,
`--temperature <K>` → `Mmcfe.TemperatureK` (default `null` = job temperature), `--include-vacancies` →
`SkipVacancies = false`, `--yield-immobile` → `YieldImmobile = true`. `Coordination`/`Mmcfe` options are validated
only by their queries; passing `--coordination-mode`/`--max-distance` with a non-coordination query or
`--temperature` with a non-MMCFE query is `CLI001`/2. `RunWithOutcomesAsync` evaluates every selected job (unless
cancelled), returns successful `Results` and ordered `Failures`, and never throws for a per-job data error;
`RunAsync` is the convenience form that calls it, stores `Result`/`Failures`, and throws the first `ResultsException`
only after all jobs have been evaluated and the outcome record is retained; `EvaluateJobsAsync` yields
`EvaluationItem<TResult>` in job order (success or failure) and continues after per-job failures. Cancellation is the
only condition that stops scheduling and terminates enumeration with `OperationCanceledException`.

### 2.3 Opening, read-only, binding, and hashing

- **`.msl` open.** `ResultPackage` opens the package with `Mode=ReadOnly`, `Cache=Private`, `Pooling=false`,
  `PRAGMA query_only=ON`, `PRAGMA foreign_keys=ON`, bounded busy timeout (5 s), using the lightweight internal
  `PackageHeaderReader` (shared `PackageSchemaReader` checks, no `PRAGMA integrity_check`, no payload decode). It
  rejects a missing/non-file path before SQLite, a non-SQLite file, an unsupported `application_id`/`user_version`/
  `format_version`, a missing required table/column/index/schema_info key, and any `-wal`/`-shm` sidecar (`PKG`
  codes). It does not decode every payload at open; `mocassin verify` remains the full structural check. The
  package header read reads schema_info, model/lattice/job counts, max job id, and model/lattice signatures.
- **Package SHA-256.** On open, stream the exact `.msl` bytes through `IncrementalHash`/`SHA256.HashData` and store
  the lowercase hex digest in `PackageInfo.Sha256`. For a large package this is streaming and does not load the
  package into memory. `.msl` is never opened writable and is byte-identical after every operation (tested).
- **`.msr` open.** `resultsPath` defaults to `Path.ChangeExtension(packagePath, ".msr")` (the package stem with
  `.msr`). Evaluation opens an existing `.msr` read-only (`Mode=ReadOnly`, `Cache=Private`, `Pooling=false`,
  `query_only=ON`, `foreign_keys=ON`); a missing file is an I/O error (CLI `CLI002`/3; API `ResultsException` with
  `RES005` and path). Reject `.msr` with a `-wal`/`-shm` sidecar, non-DELETE journal mode, missing required tables/
  columns/index/check constraints, unsupported `format_version` (current and previous major per ADR 0013; only v1
  exists today, so a previous-major reader/fixture is added when a v2 is defined), or malformed `schema_info`
  (`RES005`). Validate `schema_info.package_signature` equals `PackageInfo.Sha256` and `package_format_version`
  equals the package format version; mismatch is `RES006`/1, never a warning.
- **Read-only guarantee.** Every read uses a fresh read-only SQLite connection/reader and disposes it with the
  operation; no connection is retained across `await`, and no pinned/native buffer is used. No `-wal`/`-shm` file is
  created. `ResultPackage.DisposeAsync` marks the package disposed, clears its model cache, and rejects later
  operations with `ObjectDisposedException`; in-flight operations should be cancelled/finished before disposal.
- **Concurrency.** `ResultPackage` is safe for concurrent `QueryJobsAsync`, `LoadJobAsync`/`LoadModelAsync` calls
  until disposal: each operation owns its connection; the decoded-model cache is a bounded immutable dictionary keyed
  by `models.signature`. `LoadModelAsync(signature)` decodes once per signature and shares the immutable
  `ParameterizedModel`; `JobContext` does not dispose the cached model.
- **Error model.** Public API failures throw `ResultsException` with a stable `Code` (`PKG` for package structure,
  `RES` for results/state/collection, `CLI` only in the CLI layer), nullable job id, path, and inner exception.
  `McsReader` throws `McsReaderException : ResultsException` with an `McsErrorKind` (`Io`, `Format`, `Version`,
  `Decode`, `SizeCap`, `Validation`). Bad caller arguments throw `ArgumentException`/
  `ArgumentOutOfRangeException`; cancellation throws `OperationCanceledException`.

### 2.4 Queries, joins, lazy blobs, and disposal

`QueryJobsAsync` is metadata-first and streaming. It selects only scalar columns from `jobs` joined to
`models.signature` and `lattices.signature` (no job/model/lattice payload blobs), applies `JobQuery` filters in SQL
where possible (kind, collection, config, inclusive temperature/field ranges, target MCSP, job ids), opens the
read-only `.msr` metadata query (`job_id,status,exit_code,started_utc,completed_utc,wall_time_s,error_message,
run_state_storage,run_state_path,run_state_sha256,prerun_state_storage,prerun_state_path,prerun_state_sha256,
updated_utc,length(run_state),length(prerun_state)` — never selecting `run_state`, `prerun_state`, or `stdout`), and
merge-joins by ascending `job_id`. `JobInfo.Result` is `null` for a package job with no `.msr` row; rows with an
unknown package `job_id` are ignored by package-driven queries. `Status` filtering excludes resultless rows. No
model/lattice/job payload is decoded, and no state blob is read, during listing/evaluation metadata queries.

`LoadJobAsync(jobId)` opens fresh read-only package/result connections, loads the job row and decoded `JobPayload`,
the cached `ParameterizedModel`, and the `.msr` row. A missing `.msr` row for the job is `RES010` (no collected
result). A present row with no run state returns a metadata-only `JobContext` with `PrimaryState == null`; no
`RES010` is thrown at load time. When state bytes are present, `LoadJobAsync` resolves, verifies, and decodes them
from the **same read** (no reopen between hash and decode):

- **Embedded** (`*_storage='embedded'`): read the blob once into managed bytes, require
  `run_state_sha256`/`prerun_state_sha256` non-null, compute lowercase SHA-256, compare (`RES004` on mismatch/missing
  hash), then decode from those bytes with `McsReader.FromBytes`. The blob bytes are never re-read or kept pinned.
- **External** (`*_storage='external'`): require `*_path` relative to the `.msr` directory, reject rooted paths,
  `..`, separators that escape, or a canonical path outside the `.msr` directory (`RES009`); open the file once
  read-only, enforce the effective encoded cap (`min(McsReaderOptions.MaxEncodedBytes,
  McsReaderOptions.MaxSingleArrayBytes)`), read it once into managed bytes, hash those exact bytes, compare, and
  decode the same bytes with `McsReader.FromBytes` (no `McsReader.Open` second pass; no TOCTOU). Existing external
  files are never modified/deleted.
- **Absent state:** a job with no run state (null blob/path and null hash) has `PrimaryState == null`; a job with
  only a pre-run state has `PreRunState` non-null and `PrimaryState == null`. `PreRunState` is non-null only for a
  collected KMC pre-run state; MMC has no pre-run state. Which queries require a state is specified in §5.1.
- **Binding validation** before the context is returned (`RES003`, only when state exists): state `metadata.jobId`
  equals `jobId`; `kind` matches the job kind; `modelSignature` equals the job's `models.signature` (the parameterized
  model signature); `latticeSize` equals `(lattice_a,lattice_b,lattice_c)`; `positionCount`/`particleCount` equal
  the model's `PositionCount`/`ParticleCount`; state `cellVectorsAngstrom` and particle charges/symbols/vacancy
  flags match the model within exact equality/tolerance (`1e-12` relative for cell vectors); KMC primary phase is
  `"run"`, KMC pre-run phase is `"prerun"`, MMC phase is `"run"`; pre-run/run `seedHash` agree when both exist.
  `seedHash` is not required to equal the package job seed because `mocassin-sim --seed` is a documented debug
  override; when `solver.json` is available collection cross-checks its `seedHash` against the state. State model
  signature `modelSignature` is not recomputed (the package writer treats `model_signature` as identity; evaluation
  uses the stored parameterized signature).

`JobContext.Dispose`/`DisposeAsync` disposes its owned `PrimaryState` and `PreRunState` readers (when non-null) and
marks the context disposed; property access after disposal throws `ObjectDisposedException`. Evaluation workers
dispose each context before yielding/loading the next job, so memory is bounded by `MaxDegreeOfParallelism` states,
not job count.

### 2.5 Model/geometry context and the additive P1 fractional coordinate

`ParameterizedModel` exposes read-only validated DTO projections: parameterized signature (`models.signature`),
compiled `ModelSignature` identity string, particle count/charges/symbols/vacancy flags, cell vectors, P1 position
count/site count/positions (including additive `fractional` if present), environments, transitions mappings, and
simulation definitions. Construction validates the invariants evaluation relies on: particle table lengths/finite
charges; 3×3 finite non-singular cell matrix; `positions.Length == position_count` and ascending `P`
(`vector4 = [0,0,0,P]` base); particle ids in range; environment pair/cluster targets in range; transition
mappings/simulation indices in range; finite cell and movement vectors. Invalid `.msl` payloads are `PKG004`/
`PKG010`.

```csharp
namespace Mocassin.Results.Context;

public sealed class ParameterizedModel
{
    public string Signature { get; }              // models.signature; parameterization signature
    public string ModelSignature { get; }         // compiled-model identity string
    public int ParticleCount { get; }
    public ImmutableArray<double> ParticleCharges { get; }
    public ImmutableArray<string> ParticleSymbols { get; }
    public ImmutableArray<bool> ParticleVacancyFlags { get; }
    public ImmutableArray<Vector3D> CellVectorsAngstrom { get; }
    public int PositionCount { get; }
    public int SiteCount { get; }
    public ImmutableArray<ModelPosition> Positions { get; }   // Fractional, SiteIndex, Stable, ParticleIds
    public ImmutableArray<ModelEnvironment> Environments { get; }
    public TransitionPayload Transitions { get; }
    public ImmutableArray<SimulationModel> Simulations { get; }
}

public sealed class SimulationModel
{
    public string Id { get; }
    public SimulationKind Kind { get; }
    public int SimulationIndex { get; }
    public ImmutableArray<uint> JumpCollectionIds { get; }
    public ImmutableArray<uint> GlobalTrackerIndices { get; }
    public ImmutableArray<uint> StaticTrackerIndices { get; }
    public SimulationSettingsPayload DefaultSettings { get; }
    public JobPayload JobSettings { get; }
}
```

```csharp
public sealed record ModelPosition(
    ImmutableArray<int> Vector4, int SiteIndex, bool Stable,
    ImmutableArray<byte> ParticleIds, Vector3D? Fractional);

public sealed class ModelEnvironment
{
    public ulong SelectionParticleMask { get; }
    public ImmutableArray<PairLinkPayload> Pairs { get; }
    public ImmutableArray<ClusterLinkPayload> Clusters { get; }
    public ImmutableArray<byte> UpdateParticleIds { get; }
}
```

`ModelPosition` exposes `Vector4`, `SiteIndex`, `Stable`, `ParticleIds`, and `Fractional` (`Vector3D?` when the
additive member is present); `ModelEnvironment` exposes the validated pair links, cluster links, allowed mask, and
update particle ids. `SimulationModel` wraps the job's compiled `SimulationPayload` (selected by
`JobPayload.simulation_index`) and its resolved `JobPayload`: `Id`, `Kind`, `SimulationIndex`, active collection
indices, tracker index lists, default settings, and job settings (`JobPayload`). `LatticeGeometry` wraps [A,B,C], P,
cell vectors, P1 fractional positions (when present), and the linear-index mapping:

```csharp
public sealed class LatticeGeometry
{
    public ImmutableArray<int> LatticeSize { get; }       // [A,B,C]
    public int PositionCount { get; }                     // P
    public ImmutableArray<Vector3D> CellVectorsAngstrom { get; }
    public double? UnitCellVolumeAngstrom3 { get; }       // |det(cell)|
    public double? UnitCellVolumeM3 { get; }              // |det| * 1e-30
    public double? SupercellVolumeM3 { get; }             // |det| * A*B*C * 1e-30
    public Fractional3 PositionFractional(int position);  // throws RES012 if absent (old package)
    public Vector3D ToCartesianAngstrom(Fractional3 fractional);
    public Vector3D ToCartesianMeters(Fractional3 fractional);
    public int LinearIndex(int cellA, int cellB, int cellC, int position);
    public (int CellA, int CellB, int CellC, int Position) DecomposeLinearIndex(int index);
}
```

`LinearIndex = ((a * B + b) * C + c) * P + position`, matching `data-contracts` §3.4 and `_mocassin-types`; all
index arithmetic is checked in 64-bit and bounded by the signed 32-bit linear-index limit. `ToCartesian` uses
`f_a·a + f_b·b + f_c·c` (row-vector convention) with Å→m `1e-10` for metres. Geometry/cell values are validated equal
between the model and the state metadata during `JobContext` construction.

**Additive `fractional` member.** `structure.positions[]` gains an optional `fractional: [f64; f64; f64]` member
holding the exact canonical P1 fractional coordinates (the same `CompiledPosition.Fractional` already bound by the
model signature). In `PositionPayload` this is an additive optional init-only property `[Key("fractional")]
ImmutableArray<double>? Fractional` (absent/null in old packages), leaving the existing constructor/deconstructor
source-compatible. Under ADR 0013 this is additive within payload version 1: the writer always emits it, old readers
ignore unknown keys, no signature/summary/version changes, and an old package without it has defined absence
semantics: every non-coordination evaluation works, while `coordination` fails closed with `RES012` (“P1 fractional
geometry is absent; rebuild the package”). The writer cross-checks finite values; the Results decoder validates
`fractional` length 3/finite and (when present) matches `position_count`. This is the only package-DTO addition; it
requires updating the real-writer fixtures and the generated payload goldens, not the Rust solver (serde ignores
unknown payload keys; the model scan counts generic elements).

## 3. The `.mcs` reader

### 3.1 Wire mapping and options

`McsDocument` DTOs in `Mocassin.Contracts.State` mirror `data-contracts` §4 and the Rust `mocassin-state` v1 types
exactly: top-level map with camelCase string keys `format`, `formatVersion` (uint32), `metadata`, `lattice` (a
MessagePack `bin`), `counters`, KMC fields `globalTrackers`, `mobileTrackers`, `staticTrackers`, `mobileMapping`,
`jumpStatistics`, and optional `energySamples`, `particlePositions`; nested maps use the same camelCase keys
(`solverVersion`, `modelSignature`, `jobId`, `kind`, `phase`, ...). `metadata.kind`, `metadata.phase`, and
`metadata.abortReason` are declared as **wire `string` members** in the DTOs (never `SimulationKind` or another
integer enum, whose default MessagePack encoding would be an integer and fail to decode `state-v1.mcs`); validation
maps the strings to the documented v1 vocabularies (`kind`: `kmc|mmc`; `phase`: `run|prerun`; `abortReason`: the
eight-value vocabulary). Other string maps (`units`, `runner`) are wire strings too. Vector fields are `[f64;3]`
arrays (`McsVector3` with a `MessagePackFormatter` writing/reading a 3-element array); the lattice is
encoded/decoded as `bin` (`byte[]`), never an int array. `metadata.rngState` is a `bin` of 64 bytes and is never
logged. `MessagePackSerializer` round-trip tests encode/decode `state-v1.mcs` and the DTOs with string
`kind`/`phase`/`abortReason` and array vectors.

`McsReader` uses `MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData)` (or a
source-generated resolver with the same security and map form) and a **bounded, non-allocating pre-scan** over the
stream/bytes before typed decode:

- top-level value must be a map with string keys; well-known duplicate keys (and duplicate keys generally where the
  reader sees them) are rejected; unknown keys are skipped/ignored for forward compatibility;
- maximum nesting depth is `McsReaderOptions.MaxDepth` (default 8; the schema nests ≤5), declared array/bin lengths
  cannot exceed the remaining encoded bytes, each single declared array/bin length must be `<=
  McsReaderOptions.MaxSingleArrayBytes` (default 2,147,483,591 = `Array.MaxLength` on `net11.0`), and total encoded
  bytes are capped by `McsReaderOptions.MaxEncodedBytes` (default `4_294_967_296`, matching Rust
  `DEFAULT_READ_BYTES`; configurable);
- trailing bytes after the single document are rejected;
- `Open(path, options)` streams from a read-only `FileStream` through a counting limiter (no whole-file `byte[]`
  copy and no mapping/pinning), deserializes, then closes the file before returning; `FromBytes` deserializes the
  caller-owned memory and does not retain the input buffer. Both produce a fully owned, immutable document (managed
  arrays), with no pinned/native memory and no open file handle.
- **Effective size cap:** the pre-scan rejects the total encoded length above `MaxEncodedBytes` and any declared
  single array/bin length above `MaxSingleArrayBytes` (or above remaining bytes) with `RES001`/`McsErrorKind.SizeCap`
  **before** typed allocation, so no `OutOfMemoryException`/`ArgumentException` escapes for 2–4 GiB documents. For
  `FromBytes` (embedded/external verification paths) the effective in-memory cap is
  `min(MaxEncodedBytes, MaxSingleArrayBytes)`; a state between that effective cap and the 4 GiB Rust reader default is
  rejected fail-closed with `RES001` rather than risking a CLR allocation error. `Open` can stream documents whose
  total exceeds `Array.MaxLength` only while every individual decoded array stays below `MaxSingleArrayBytes`;
  tests cover both declared-over-cap pre-scan rejection (no large allocation) and a `FromBytes` cap failure.

### 3.2 Semantic validation (mirrors `mocassin-state`)

`McsReader` validates every rule in `data-contracts` §4.5 and `spec-18` §7, matching Rust outcomes:

1. `format == "mocassin.mcs"`; `formatVersion == 1` (unsupported values rejected with found/supported context).
2. `metadata`: non-empty `solverVersion`; lowercase 64-hex `modelSignature` and `seedHash`; valid ISO-8601 UTC
   `createdUtc` (same structural/date rules as Rust); finite `temperatureK > 0`; finite
   `electricFieldVm >= 0`; finite `electricFieldDirection`, normalized within `1e-6` when modulus > 0; nonzero
   `[A,B,C]`; nonzero `positionCount`/`particleCount`; 3×3 finite non-singular `cellVectorsAngstrom`; particle
   charges/symbols/vacancy arrays each length `particleCount` with finite charges.
3. `lattice.Length == A*B*C*positionCount` (checked in 64-bit, then `int`/length), every byte `< particleCount`.
4. `counters.Length == particleCount`; each `particleIndex` equals its array index; `mcsCount <= cycleCount`;
   `simulatedTimeS`/`wallTimeS` finite non-negative; `normalizationFactor`/`fixedNormalizationFactor` finite
   positive; `rawMaxJumpProbability` finite non-negative; `latticeEnergyEv` finite.
5. **KMC:** `prerunGoal <= totalGoal`; `globalTrackers`, `mobileTrackers`, `staticTrackers`, `mobileMapping`,
   `jumpStatistics` present (or normalized from absent as empty only where the schema permits; KMC tracker arrays
   are required by Rust) and lengths equal `metadata.trackerCounts.global/mobile/static/mobile`; all tracker
   components finite; `mobileMapping` is a permutation of the non-void environments (each entry in range, unique,
   non-void, and covers every non-void environment; length = `trackerCounts.mobile`); `jumpStatistics` may be empty
   (noJumpLogging or zero global trackers), otherwise its length is `global`, `globalTrackerIndex` is unique and
   in range, `particleIndex < particleCount`, and each of the four histograms has exactly 1000 bins, finite
   `minEv < maxEv`, finite `maxEv-minEv`; every global tracker is covered exactly once. Consumers key
   `jumpStatistics` by `globalTrackerIndex`, not array position.
6. **MMC:** `phase == "run"`; `trackerCounts` all zero; KMC fields absent or empty; `prerunGoal == totalGoal == 0`;
   `simulatedTimeS == 0`; `normalizationFactor == fixedNormalizationFactor == 1`; `rawMaxJumpProbability == 0`;
   energy samples validated.
7. `energySamples`: `mcs <= metadata.mcsCount`, strictly increasing consecutive `mcs` (first may be 0),
   finite `latticeEnergyEv`/`acceptedDeltaEv`.
8. `particlePositions`, if present, length = `trackerCounts.mobile` and every entry `< A*B*C*P`.
9. `units` equals the v1 map (`energy=eV`, `time=s`, `length=angstrom`, `tracker=fractional`); `rngAlgorithm ==
   "chacha12-v1"`; `rngState` exactly 64 bytes with `MCR1` magic and version 1; `abortReason` in the v1 vocabulary
   (`running`, `prerun`, `completed`, `equilibrium`, `timeLimit`, `rateLimit`, `cancelled`, `error`); optional
   `runner` has non-empty `os`/`arch` when present.
10. Any non-finite value where the schema requires a finite number is rejected; `-0.0` is accepted as a finite value
    and normalized to `+0.0` only in derived outputs.

Validation failures are `RES002`; format/version/decode/size/trailing/IO errors are `RES001` with
`McsReaderException.McsErrorKind` and the field/section/index in the message. When a state came from `.msr`,
`run_state_sha256`/`prerun_state_sha256` is verified **before** it is decoded (§2.4); standalone `McsReader.Open`
does not have a hash column. Disposal marks the reader disposed; every property access throws
`ObjectDisposedException`; `Dispose` is idempotent. `.mcs` has no memory mapping, pinned array, native struct, or
section table. Decoded state arrays are managed; the effective cap and `MaxSingleArrayBytes` pre-scan reject
oversized declarations cleanly with `RES001` instead of letting a CLR allocation exception escape.

## 4. Collection and `.msr` persistence

### 4.1 Accepted layout and reconciliation with ADR 0019

The solver writes sharded output (spec 19 §2, data-contracts §5.3, ADR 0019); there is no per-job directory.
Collection uses the exact same `package_max_job_id` width and bucket formula:

```text
bucket     = job_id / 1000                 # integer division, job ids 1-based
start      = bucket * 1000
end        = start + 999
width      = max(4, decimal_digits(package_max_job_id))
shard_name = format(start:0width)-(end:0width)
prefix     = format(job_id:0width)
```

`package_max_job_id` is the largest `job_id` present in the package (not the selected subset). For each selected
package job the collector computes the expected name and resolves exactly two accepted forms:

- **Jobs-root form (primary):** `<dir>/<shard_name>/<prefix>-<file>`.
- **Explicit-shard form (for `mocassin-sim --io <shard-dir>`):** `<dir>/<prefix>-<file>` directly. It is selected
  for a job when that direct path exists; if both the direct file and the shard-path file exist for the same job,
  the folder is ambiguous (`RES008`, invalid) and neither is read. `--dir` defaults to the package directory and
  must be an existing directory (missing/non-directory is `CLI002`/3).

Expected files per job: `<prefix>-solver.json` (required for a normal row), `<prefix>-run.mcs` (required for a
completed/cancelled/aborted result unless `NoSaving`/declared no-state; see §4.2), `<prefix>-prerun.mcs` (optional
KMC), `<prefix>-stdout.log` (optional), `<prefix>-stderr.log` (optional), `<prefix>-mmcfe.db` (optional, never read
by `collect` for `.msr`). `.bak` sidecars and unknown files are ignored. **Legacy `Job%05d` folders are never read or
considered:** if no expected file exists and `<dir>/Job{jobId:D5}` exists, the job is `missing` with a diagnostic
hint that the package uses the sharded layout; there is no fallback. Collection never enumerates or deletes unrelated
directories and never writes outside `.msr` and its external-state directory.

### 4.2 `solver.json`, hard-crash synthesis, and status mapping

`<prefix>-solver.json` is parsed as UTF-8 JSON with unknown fields ignored; `format == "mocassin.solver"`;
`formatVersion` follows ADR 0013: the reader accepts the current major and the previous major when one is defined
(only major 1 exists today; a future major `>1` is rejected with `RES008`, and a version-specific reader/fixture
will be added when v2 exists); `jobId == selected job`; `exitCode` integer; `abortReason` one of the `.mcs`
vocabulary strings; `wallTimeS`/`simulatedTimeS` finite non-negative; `state` is a map with `run` and `prerun`
string-or-null relative paths; each non-null path must be a bare relative file name inside the shard, equal to the
expected `<prefix>-run.mcs`/`<prefix>-prerun.mcs` (no `..`, no absolute path, no escaping); `seedHash` is lowercase
64-hex; `createdUtc` is valid ISO-8601 UTC; if optional `counters` is present, its integer fields `cycles`, `mcs`,
`success`, `rejected`, and `blocked` are non-negative; optional `error` is a string. Invalid/unsupported
`solver.json` is `RES008` and the job is `invalid` (no row written). State paths declared null mean the
corresponding state is absent even if an extra file exists; a declared non-null path missing on disk is `invalid`
(`RES008`) unless the missing-state rule below accepts an explicitly absent state.

**Status mapping** is the ordered decision below; any combination not listed is inconsistent (`RES008`, job
`invalid`, no row):

| Order | `exitCode` | `abortReason` | Outcome / `.msr.status` |
| ---: | --- | --- | --- |
| 1 | any | `running` or `prerun` | `exitCode == 0` → `skipped` (non-terminal; no row, informational diagnostic); any other `exitCode` → `invalid` (`RES008`) |
| 2 | 0 or 18 | `completed` or `equilibrium` | `completed` (store the actual exit code; 18 is already completed) |
| 3 | 15 | `cancelled` | `cancelled` |
| 4 | 14 | `timeLimit` or `rateLimit` | `aborted` |
| 5 | 10, 11, 12, 13, 16, 17, or any other non-zero except 14/15/18 | `error` | `failed` |
| 6 | anything else (e.g. 0 with `error`, 18 with `cancelled`, 14 with `completed`) | any | `invalid` (`RES008`) |

For a `completed`/`cancelled`/`aborted`/`failed` row, `started_utc` is `null` (solver output records no job start
time), `completed_utc` is `solver.json.createdUtc` (normalized UTC), `wall_time_s` is `solver.json.wallTimeS`,
`error_message` is `solver.json.error` when present (for `failed`, otherwise null), and `updated_utc` is the
collection timestamp. `<prefix>-stdout.log` is read as a full UTF-8 log (invalid UTF-8 decoded with replacement;
absent -> null) and stored verbatim in `stdout`; its size is bounded by `CollectOptions.MaxLogBytes` (default
64 MiB), and a larger log makes the job `invalid` (`RES008`) rather than allocating unbounded memory. The log is
append-only across resumes; any `Final => Summary : ERR_CODE=... ABORT_REASON=...` parsing uses the **last**
matching line in the file (and the full log is stored). `<prefix>-stderr.log` is not stored (there is no column); on
hard-crash/error synthesis the collector reads at most the last `CollectOptions.MaxErrorTailBytes` (default 64 KiB)
bytes of it for a bounded error context.

**Missing-state rule.** A completed/cancelled/aborted result may have no run state (`run_state`/`run_state_path`/
`run_state_sha256` all null) only when the package job `flags` has bit 0 `NoSaving` (`SolverJobFlags.NoSaving`) or
`solver.json.state.run` declares `null` (covering `mocassin-sim --no-state`). If the job is a run-phase result,
`flags` lacks `NoSaving`, and `solver.json.state.run` is non-null, the declared file must exist and validate; a
missing declared state is `invalid` (`RES008`/`RES009`). A job with `NoSaving` or a null declared state is recorded
as `completed`/`cancelled`/`aborted` with `run_state_storage='embedded'` and a null blob/path/hash. A failed result
may omit state without the flag; an extra unreferenced `.mcs` file is ignored. A pre-run state declared non-null must
exist/validate; a missing optional pre-run file is invalid only when declared non-null. Folders for running jobs may
race with collection; the shard contract has no lock, so collection of an actively running job is documented as
unsupported (collect after completion; spec-28 GUI only reads completed folders). A state whose metadata `jobId`,
`kind`, `modelSignature`, lattice dimensions, position/particle counts, cell vectors/particle table, or phase
disagrees with the package job is `invalid` (`RES003`), and `solver.json.seedHash` must equal the state
`metadata.seedHash` when both exist (`RES003`).

**Hard-crash synthesis.** If `<prefix>-solver.json` is absent but any of `<prefix>-run.mcs`, `<prefix>-prerun.mcs`,
`<prefix>-stdout.log`, `<prefix>-stderr.log`, or `<prefix>-mmcfe.db` exists, the collector synthesizes a `failed`
result with `exit_code` parsed from the **last** `Final => Summary : ERR_CODE=<int>` line of `<prefix>-stdout.log`
if present (else null), `completed_utc = null`, `wall_time_s = null`, `error_message` naming the missing summary and
the parsed `ABORT_REASON` or the bounded `<prefix>-stderr.log` tail. Present `.mcs` files are still validated/hashed
and stored with the `failed` row when valid; a present but corrupt state makes the folder `invalid`. If no recognized
file exists, the job is `missing`.

### 4.3 `.msr` schema, lock, atomicity, and transactions

The `.msr` schema, table/column names, checks, and `schema_info` keys are exactly `data-contracts` §3.6:
`schema_info(key TEXT PRIMARY KEY, value TEXT NOT NULL)` with rows `format_version=1`, `app_version`,
`created_utc`, `last_collected_utc`, `generator`, `package_signature` (lowercase SHA-256 of exact `.msl` bytes),
`package_format_version=1`; `results` columns `job_id INTEGER PRIMARY KEY`, `status TEXT NOT NULL` with CHECK
`pending|running|completed|failed|cancelled|aborted`, `exit_code INTEGER`, `started_utc TEXT`,
`completed_utc TEXT`, `wall_time_s REAL`, `stdout TEXT`, `run_state_storage TEXT NOT NULL DEFAULT 'embedded'`
CHECK `embedded|external`, `run_state BLOB`, `run_state_path TEXT`, `prerun_state_storage TEXT NOT NULL DEFAULT
'embedded'` CHECK `embedded|external`, `prerun_state BLOB`, `prerun_state_path TEXT`, `run_state_sha256 TEXT`,
`prerun_state_sha256 TEXT`, `error_message TEXT`, `updated_utc TEXT NOT NULL`; index `ix_results_status(status)`.
The new store is created with
`PRAGMA journal_mode=DELETE` and `PRAGMA foreign_keys=ON`, in a temporary file beside the target named
`<results-file-name>.tmp-<pid>-<random>` in the results directory (for `ceria.msr`, `ceria.msr.tmp-...`); schema and
the first rows are written, the connection is checkpointed/closed, the file is fsynced, renamed over the target, and
the directory is fsynced. A failed new-store write leaves no target and removes the temp file. Existing stores are
opened read-write only after validation of schema/version/package signature, with `PRAGMA journal_mode=DELETE`,
`PRAGMA synchronous=FULL`, and `PRAGMA foreign_keys=ON`; updates run in a single transaction (prepared statement
batches of ≈100 rows inside that transaction) so a failure/cancellation leaves the previous store intact. After a
successful commit the connection is closed, the `.msr` file is fsynced, and the containing directory is fsynced
before the lock is released (tested through an internal `IResultsFileSystem` failure-injection seam and file-handle
checks); `last_collected_utc` and `updated_utc` use the collection timestamp from `TimeProvider`.

The exclusive lock is **`<resultsPath>.lock`** (for `ceria.msr`, `ceria.msr.lock`), opened with
`FileMode.OpenOrCreate`, `FileAccess.ReadWrite`, `FileShare.None` (plus a non-blocking byte-range lock where the
platform supports it), and held for the whole non-dry-run collection. Open failure/sharing violation maps to
`RES007`/exit 3 with a clear “another collector holds the lock” message. The lock file is never deleted; the OS lock
is released by disposing the handle on success, failure, or cancellation (a stale empty file is harmless). `--dry-run`
does not take the lock and never creates/modifies `.msr` or external files; if `.msr` exists it is opened read-only to
compare existing rows. SQLite connections use a 5 s busy timeout; readers use read-only snapshots.

### 4.4 External states and the embedded cap

`CollectRequest.MaxEmbeddedStateBytes` defaults to 1 GiB (`1_073_741_824`; SQLite's practical blob cap); a state
larger than the cap or any state when `ExternalStates=true` is external. External state files live inside a
directory named after the `.msr` file stem: relative paths are
`<msr-stem>.states/<jobId:D8>-<phase>-<sha256>.mcs` (phase `run`/`prerun`, forward-slash separators). The path is
stored in `run_state_path`/`prerun_state_path`, with the same lowercase SHA-256 in `*_state_sha256`; the blob is null
and `*_storage='external'`. Each file is written atomically (temp file in the states directory, fsync, rename) before
the `.msr` transaction commits; if a file with that content-addressed name already exists, its bytes are verified and
reused; a name collision with different bytes is `RES009`. Embedded rows use `*_storage='embedded'`, exact bytes in
the blob, null path, and the same hash. Older external files orphaned by a later state update are left untouched
(ignored; `mocassin clean` is the only removal path). The `.msr` and its `.states/` directory travel together.

### 4.5 Collection options, idempotency, counts, and exits

`collect` request/CLI options: `--dir`, `--results`, `--jobs`, `--force`, `--dry-run`, `--external-states`, `--json`.
`--jobs` uses the existing build grammar/validator (`all`, 1-based ids/ranges, normalized, descending/zero/unknown =
`CLI005`/2), applied to package job ids; `all`/omitted selects every package job. `--results` defaults to
`<package-stem>.msr`. `CollectOptions` also exposes `MaxEmbeddedStateBytes` (1 GiB), `MaxLogBytes` (64 MiB), and
`MaxErrorTailBytes` (64 KiB). Collection validates everything before writing rows.

**Mutually exclusive job outcomes/counts.** Every selected job has exactly one `outcome` and contributes to exactly
one count; the five counts `collected`, `skipped`, `missing`, `invalid`, `failed` sum to the selected job count.
`failed` is **not** a subset of `collected`: both are row-producing outcomes distinguished by result status.

| `outcome` | Definition | Row written | `status` in `jobs[]` |
| --- | --- | --- | --- |
| `collected` | Valid row inserted/updated (or would-be in dry-run) with result status `completed`, `cancelled`, or `aborted`. | Yes (no in dry-run) | `completed`/`cancelled`/`aborted` |
| `failed` | Valid solver result with result status `failed`; row written (or would-be in dry-run) with `exit_code`/`error_message`. | Yes (no in dry-run) | `failed` |
| `skipped` | Existing row is unchanged and `--force` absent, or valid `solver.json` is non-terminal (`running`/`prerun`, no row). | No (existing row kept) | existing status or null |
| `missing` | No recognized job files (and no legacy folder fallback; hint may be emitted). | No | `null` |
| `invalid` | Present files fail validation/binding/hash/schema/`solver.json`/missing-state rule. | No | `null` |

`skipped` unchanged compares the existing row's `status`, `exit_code`, `wall_time_s`, `completed_utc`,
`error_message`, both state hashes, storage mode and path, and the `stdout` text (read from the existing row only
after the scalar checks match; state blobs are never loaded for comparison because hashes suffice);
`--external-states` that changes storage mode makes the row changed. `--force` always upserts the selected jobs and
suppresses unchanged skips (non-terminal/`missing`/`invalid` still follow their categories). Per-job outcomes are
reported in `jobs[]` using the exact `outcome` enum `collected|skipped|missing|invalid|failed` and nullable `status`
in `pending|running|completed|failed|cancelled|aborted`.

**Diagnostics and exit precedence.** Per-job `RES` diagnostics include the job id in the message (reports have no
UUID path for a job id); fatal `PKG`/`RES`/`CLI` diagnostics cover package/binding/lock/I/O. Let
`problem = missing + invalid` and `processed = collected + failed + skipped`:

- `0` when `problem == 0` (including all-failed selections: `failed == selected` and no `missing`/`invalid`);
- `5` when `problem > 0` and `processed > 0` (e.g. collected + failed + missing);
- `1` when `problem > 0` and `processed == 0` (all selected jobs missing/invalid), or package `.msl`/results binding
  validation fails before processing;
- `2` usage/option/`--jobs`; `3` missing input package/directory or lock contention (`CLI002`/`RES007`); `6`
  cancelled; `10` internal.

`collect --json` prints one `collect-v1` report (`schemaVersion`, `kind:"collect"`, `ok`, `exitCode`, `summary`,
`diagnostics`, `packagePath`, `packageSignature`, `packageFormatVersion`, `resultsPath`, `directory`, `dryRun`,
`externalStates`, `jobSelection`, `counts{collected,skipped,missing,invalid,failed}`, and `jobs[]` with `jobId`,
`outcome`, `status`, `message`), and stderr JSON Lines emits the existing `collect.started`, `collect.progress`,
`collect.finished`, and `diagnostic` events with `schemaVersion=1`. Human mode writes a summary to stdout and
diagnostics to stderr. **Never touch `.msl` or job folders:** no write/rename/delete under `.msl` or `<dir>`; tests
compare `.msl` bytes and shard file lists before/after.

## 5. Evaluation API and formulas

### 5.1 Base pipeline, purity, ordering, and options

`JobEvaluation<TResult>` selects jobs with its `JobQuery`, prepares once (`Prepare()`), then runs every selected job
with bounded parallelism (`MaxDegreeOfParallelism`, default `min(processor count, selected jobs)`, hard-capped 256;
CLI `--parallel 1..256`, explicit 0 is usage error). Each worker loads one `JobContext`, checks cancellation
before/after loading and around `Evaluate`, calls the pure synchronous `Evaluate(JobContext)` (which must not mutate
the context), disposes the context before moving on, and records either a successful `TResult` or an
`EvaluationFailure(JobId, ResultsException)`; a per-job data/state/MMCFE failure never stops other jobs. Memory is
bounded by worker count × state size. `RunWithOutcomesAsync` returns `EvaluationRun<TResult>` with `SelectedCount`,
ordered successful `Results`, and ordered `Failures`. `RunAsync` calls `RunWithOutcomesAsync`, sets `Result` and
`Failures`, and, only after all jobs have been evaluated, throws the first `ResultsException` when `Failures` is
non-empty (the outcome record remains observable). `EvaluateJobsAsync` yields `EvaluationItem<TResult>` in ascending
job order using an order-preserving bounded buffer of at most `2 * MaxDegreeOfParallelism` items, with either
`Result` or `Failure`; it continues after per-job failures. Cancellation is the only condition that stops scheduling
and terminates enumeration with `OperationCanceledException`; it is not a job failure. There is no sync-over-async
or `Task.Result` in API/UI paths.

**State-free vs state-required queries.** `LoadJobAsync` requires a `.msr` row for the job (missing row -> `RES010`)
and returns `JobContext` with `PrimaryState == null` when the collected result has no state (valid `NoSaving`/
`--no-state`). `lattice-meta` runs without `PrimaryState` using package job/model metadata and `Geometry` (its
`SimulatedTimeS` is `null` when no state exists; when state exists it is the validated state time). `mmcfe` runs
without `PrimaryState` using package job metadata (`A*B*C`, temperature), the cached model, and the shard
`mmcfe.db`; it requires the `.msr` row to exist and have `status == completed` (otherwise `RES010`/`RES012`). The
remaining twelve queries (`particle-count`, `ensemble-meta`, `displacement`, `msd`, `diffusion`, `mobility`,
`transition-mobility`, `correlation`, `onsager`, `static-tracking`, `jump-statistics`, `coordination`) require
`PrimaryState` and the evaluation calls `RequirePrimaryState()` at the start of `Evaluate`, returning `RES010` for
that job when it is null. `PreRunState` is never required by a query.

`EvaluationOptions` has `MaxDegreeOfParallelism` (above), `SkipVacancies` default **true**, `YieldImmobile` default
**false**, `MaxEntriesPerJob` default 1,000,000 for coordination/static tracking (`RES011` when exceeded),
`StateReaderOptions`, `Coordination` (`CoordinationOptions`), and `Mmcfe` (`MmcfeOptions`). Semantics:

- **Void (particle index 0)** is never a species row in displacement/diffusion/transport/correlation/Onsager/
  coordination; particle counts always include void. **`SkipVacancies=true`** omits vacancy-flagged particles from
  per-species rows; `false` includes them with charge-transport quantities `null` and their displacement/diffusion
  values reported. They never enter the carrier `Total`.
- **`YieldImmobile=false`** omits a species/ensemble with tracked count `N_s = 0` from per-species rows;
  `YieldImmobile=true` yields those species/ensembles with `N_s=0`, zero sums and `null` means/densities where a
  denominator is zero. Immobile particles never contribute to `Total`. `SkipVacancies`/`YieldImmobile` never remove a
  selected ensemble whose sums cancel to zero: cancelling ensembles are reported with their zero/negative values,
  never silently dropped.
- **`Total`** is the charge-carrying species ensemble (`particle != 0`, `!is_vacancy`, finite `z != 0`) matching
  spec-18 §3/18C; neutral and vacancy species are per-species only.
- All outputs are pure functions of `JobContext`; `double?`/`Vector3D?`/`long?` represent `n/a`; no `NaN`, `Infinity`,
  or negative zero is emitted (non-finite computed values become `null`; `-0.0` normalized to `0.0`).

Common constants: `e = 1.602176634e-19 C`, `k_B = 1.380649e-23 J/K`, `k_B_eV = 8.617333262e-5 eV/K`, Å→m `1e-10`,
Å³→m³ `1e-30`. Fractional→Cartesian is `x = f_a·a_x + f_b·b_x + f_c·c_x` (row-vector convention, metres after
`1e-10`). Sums use compensated/Neumaier accumulation in deterministic ascending particle/tracker/position order;
parallelism is across jobs only. `t = metadata.simulatedTimeS`; `|E| = metadata.electricFieldVm`; `ê` is the
metadata field direction. Volume `V = |det(a,b,c)|·A·B·C·1e-30 m³` (unit-cell count `A*B*C`, never `A+B+C`).

Tracked ensemble count `N_s`: partition the live mobile tracker identities by current particle index, exactly as
18C: for each mobile id `i`, environment = `metadata.mobileMapping[i]`, particle = `lattice[environment]`, species =
particle; skip void; count per species. Species density for transport is `n_s = N_s / V` (tracked density, matching
18C); `EnsembleMetaEvaluation` reports both lattice density (lattice counts/V) and tracked density. For an
MMC/no-tracker state, all tracked ensembles are empty (`N_s=0`) and time/transport values are `null`; lattice-based
counts still work. `MCS_s` is `counters.per_particle[s].success` for the compiled particle index `s` (the same
per-particle accepted-step count used by 18C, never the global-tracker `acceptedCount`); `MCS_total` is the sum of
`counters.per_particle[s].success` over the charge-carrying species in `Total` (zero when no carriers).

### 5.2 Evaluation classes, result types, formulas, units, and guards

All result records include `JobId`; query-specific records add the fields below. `Vector3D` is a public
`readonly record struct (double X, double Y, double Z)` with a magnitude helper; JSON/CSV serialize components as
plain numbers or named columns.

The query names and evaluation classes are fixed: `particle-count`→`ParticleCountEvaluation`,
`lattice-meta`→`LatticeMetaEvaluation`, `ensemble-meta`→`EnsembleMetaEvaluation`,
`displacement`→`DisplacementEvaluation`, `msd`→`SquaredDisplacementEvaluation`, `diffusion`→`DiffusionEvaluation`,
`mobility`→`MobilityEvaluation`, `transition-mobility`→`TransitionMobilityEvaluation`,
`correlation`→`CorrelationEvaluation`, `onsager`→`OnsagerEvaluation`, `static-tracking`→`StaticTrackingEvaluation`,
`jump-statistics`→`JumpStatisticsEvaluation`, `coordination`→`CellSiteCoordinationEvaluation` (mode `cell`) or
`LocalSiteCoordinationEvaluation` (mode `local`), `mmcfe`→`MmcfeEvaluation`.

| CLI query | Result and fields (units; guards) |
| --- | --- |
| `particle-count` | `ParticleCountResult { int JobId, ImmutableArray<ParticleCountEntry> Particles, long Total }`; `ParticleCountEntry(int ParticleIndex, string Symbol, double Charge, bool IsVacancy, long Count)`. Counts every lattice particle index including void (0); `Total = A*B*C*P`; `Count`/`Total` counts (`1`). |
| `lattice-meta` | `LatticeMetaResult { int JobId, int A, int B, int C, int P, int UnitCellCount, double? UnitCellVolumeM3, double? SupercellVolumeM3, double? UnitCellVolumeAngstrom3, double TemperatureK, double ElectricFieldVm, Vector3D ElectricFieldDirection, double? SimulatedTimeS, SimulationKind Kind }`. `UnitCellCount = A*B*C`; volume = `|det(cell)|·A*B*C·1e-30`; `SimulatedTimeS` is null without state (state-free). |
| `ensemble-meta` | `EnsembleMetaResult { int JobId, double? VolumeM3, long TotalParticles, ImmutableArray<EnsembleMetaEntry> Species }`; `EnsembleMetaEntry(int ParticleIndex, string Symbol, double Charge, bool IsVacancy, long LatticeCount, double? LatticeDensityM3, long TrackedCount, double? TrackedDensityM3)`. Density = count/V (m^-3); void excluded from species; options apply. |
| `displacement` | `DisplacementResult { int JobId, ImmutableArray<EnsembleDisplacementEntry> Species, EnsembleDisplacementEntry Total }`; `EnsembleDisplacementEntry(string Ensemble, int? ParticleIndex, string? Symbol, double? Charge, bool? IsVacancy, long N_s, Vector3D? SumM, double? RadialSumM, Vector3D? MeanM, double? MeanRadialM)`. Per-particle `d_i` (m): `R_s = Σ d_i`, `R_radial,s = Σ |d_i|`, means divide by `N_s`; null when `N_s=0`/non-finite. `Total` is the carrier ensemble (§5.1). Units m. |
| `msd` | `SquaredDisplacementResult { int JobId, ImmutableArray<SquaredDisplacementEntry> Species, SquaredDisplacementEntry Total }`; `SquaredDisplacementEntry(string Ensemble, int? ParticleIndex, string? Symbol, double? Charge, bool? IsVacancy, long N_s, Vector3D? SquaredSumM2, double? RadialSquaredSumM2, Vector3D? MeanSquaredM2, double? MeanRadialSquaredM2)`. `R²_{s,x}=Σ d_{i,x}²`, `R²_radial=Σ(d_x²+d_y²+d_z²)`; means /N_s; origin-based cumulative MSD. Units m². |
| `diffusion` | `DiffusionResult { int JobId, ImmutableArray<DiffusionEntry> Species, DiffusionEntry Total }`; `DiffusionEntry(string Ensemble, int? ParticleIndex, string? Symbol, double? Charge, bool? IsVacancy, long N_s, double? MsdX, double? MsdY, double? MsdZ, double? MsdTotal, double? Dx, double? Dy, double? Dz, double? DTracer)`. `MSD_x=R²_x/N_s`, `MSD_total=R²_radial/N_s`, `D_x=MSD_x/(2t)`, `D_total=MSD_total/(6t)`; `t<=0`/non-finite/`N_s=0` → null. Units m² and m²/s. |
| `mobility` | `MobilityResult { int JobId, ImmutableArray<MobilityEntry> Species, MobilityEntry Total }`; `MobilityEntry(string Ensemble, int? ParticleIndex, string? Symbol, double? Charge, bool? IsVacancy, long N_s, double? DensityM3, double? MobilityM2PerVs, double? ConductivitySPerM, double? DSigmaM2PerS, double? HavenRatio, double? SigmaNormSPerM, double? MigrationRateHz)`. Formulas below. |
| `transition-mobility` | `TransitionMobilityResult { int JobId, ImmutableArray<TransitionMobilityEntry> Trackers }`; `TransitionMobilityEntry(int GlobalTrackerIndex, int TransitionIndex, int ParticleIndex, string Symbol, double Charge, bool IsVacancy, long N_s, Vector3D? DisplacementM, double? RadialDisplacementM, Vector3D? MeanDisplacementM, double? MobilityM2PerVs, double? ConductivityContributionSPerM)`. One global tracker isolates one transition contribution; `mean = d_g/N_s`; same guards. |
| `correlation` | `CorrelationResult { int JobId, ImmutableArray<CorrelationEnsemble> Ensembles, ImmutableArray<double?> SelfSquaredSumsM2, ImmutableArray<double?> SelfMeansM2, ImmutableArray<ImmutableArray<double?>> PairSumsM2, ImmutableArray<ImmutableArray<double?>> PairMeansM2 }`; `CorrelationEnsemble(int ParticleIndex, string Symbol, double Charge, bool IsVacancy, long TrackedCount)`. `SelfSquaredSumsM2[i] = SelfSq_i`; `SelfMeansM2[i] = SelfSq_i/N_i`; `PairSumsM2[i][j]` is `Distinct_i` on the diagonal and `Cross_ij` off-diagonal; `PairMeansM2[i][i] = Distinct_i/(N_i(N_i-1))` (`null` when `N_i<2`), off-diagonal `Cross_ij/(N_iN_j)` (`null` when either count is 0); full symmetric `N×N`; units m². |
| `onsager` | `OnsagerResult { int JobId, ImmutableArray<CorrelationEnsemble> Ensembles, ImmutableArray<ImmutableArray<double?>> L }`; full symmetric `N×N` matrix; units `1/(J·m·s)`. |
| `static-tracking` | `StaticTrackingResult { int JobId, ImmutableArray<StaticTrackerEntry> Entries }`; `StaticTrackerEntry(int TrackerIndex, int CellA, int CellB, int CellC, int Position, int ParticleIndex, string Symbol, double Charge, bool IsVacancy, Vector3D FractionalDisplacement, Vector3D? VelocityMps, double? SpeedMps)`. `v = ToCartesian(d)/t`; `t<=0` → null velocity/speed; MMC/no trackers → empty. |
| `jump-statistics` | `JumpStatisticsResult { int JobId, ImmutableArray<JumpTrackerStatistics> Trackers }`; `JumpTrackerStatistics(int GlobalTrackerIndex, int ParticleIndex, int TransitionIndex, ulong AcceptedCount, ulong AttemptCount, double? EstimatedJumpCount, double? MigrationRateAcceptedHz, double? MigrationRateEstimatedHz, JumpBarrierHistogram Edge, JumpBarrierHistogram PositiveConfiguration, JumpBarrierHistogram NegativeConfiguration, JumpBarrierHistogram TotalBarrier)`; `JumpBarrierHistogram(double MinEv, double MaxEv, double BinWidthEv, ImmutableArray<ulong> Bins, ulong Underflow, ulong Overflow)` with `GetEntries()` returning `ImmutableArray<HistogramEntry>` of `(double EnergyEv /*left edge*/, ulong Count)` for all bins (`BinWidthEv == (MaxEv-MinEv)/Bins.Length`). |
| `coordination` | `CoordinationResult { int JobId, ImmutableArray<CoordinationEntry> Centers }`; `CoordinationEntry(int? SiteIndex, int? CellA, int? CellB, int? CellC, int? Position, int CenterParticleIndex, string Symbol, long NumberOfCenters, double CoordinationNumber, ImmutableArray<CoordinationShell> Shells, ImmutableArray<CoordinationSpeciesCount> SpeciesCounts)`; `CoordinationShell(int ShellIndex, double DistanceAngstrom, double CountPerCenter, ImmutableArray<CoordinationSpeciesCount> SpeciesCounts)`; `CoordinationSpeciesCount(int ParticleIndex, string Symbol, double Count)`. Site fields populated in cell mode; cell/position fields populated in local mode; sorted by distance and index; units Å and `1`. |
| `mmcfe` | `MmcfeResult { int JobId, ImmutableArray<MmcfeVariantResult> Variants }`; `MmcfeVariantResult(string ModelSignature, string Variant, double TemperatureK, int UnitCellCount, int AlphaSamples, double? FreeEnergyEvPerCell, double? MeanEnergyEvPerCell, double? EntropyEvPerKPerCell, ImmutableArray<MmcfeEnergyPoint> EnergyCurve)`; `MmcfeEnergyPoint(double EnergyEvPerCell, double LogDensityOfStatesPerCell)`. Exact MMCFE/SEM definitions in §5.3. |

**Mobility/conductivity per species and total (ADR 0012/18C):**

```text
u_s            = (<R>_s · ê) / (|E| · t)                          [m²/(V·s)]
σ_s            = u_s · z_s · n_s · e                               [S/m]
D_σ,s          = σ_s · k_B T / (n_s · (z_s e)²)                   [m²/s]
H_s            = D_tracer,s / D_σ,s                               [1]
σ_norm,s       = MobilityToConductivity(u_s, 1, n_s)
               = u_s · 1 · n_s · e = σ_s / z_s                    [S/m, original signed z=1 substitution]
D_σ,total      = σ_total · k_B T / Σ_carriers (n_s (z_s e)²)      [m²/s]
H_total        = D_tracer,total / D_σ,total                       [1]
σ_total        = Σ_carriers σ_s                                   [S/m]
σ_norm,total   = Σ_carriers σ_norm,s                              [S/m]
MigrationRate_s= MCS_s / (t · N_s)                                [s⁻¹]
```

`σ_norm` **parity decision (resolved):** spec-20's "normalized to `z=1`" is implemented with the original
evaluation's `MobilityToConductivity(mobility, 1, density) = mobility · 1 · density · e = σ_s / z_s` using the
**signed** charge number `z_s`. This is not `σ_s/|z_s|` and not `σ_s/z_s²`. For a positively charged species
(`z_s > 0`, drift along the field) `σ_norm,s = σ_s/z_s > 0`; for a negatively charged species (`z_s < 0`, drift
opposite the field, `u_s < 0`, `σ_s > 0`) `σ_norm,s = σ_s/z_s < 0`; for a multi-charge anion (`z_s = -2`) it is
`-σ_s/2`; for a polaron/species with its own charge the same signed formula applies. `σ_norm,total` is the signed
sum over the charge-carrying species (`Total` ensemble): it is null when field/time is invalid or when any tracked
carrier has a null `σ_s`/`σ_norm,s` (matching the `σ_total` guard rule); immobile carriers (`N_s=0`) and
void/vacancy/neutral species are excluded; mixed-sign totals can cancel. No scientific correction to the original is
made; spec-20 and `parity-matrix.md` are updated to state this signed formula explicitly (no new ADR is required
because the original behaviour is preserved, not corrected). Negative-charge formula vectors and tests pin `z=-1`,
`z=-2`, and mixed-sign total behaviour.

`D_tracer,s = MSD_total,s/(6t)` from the same origin-based MSD; `Total` uses the carrier-only mobile-tracker
accumulator as in 18C (`D_tracer,total`, `<R>_total`, `MCS_total` over carrier species). Guards return `null`
(never `Infinity`/`NaN`): `|E| <= 0` or non-finite, `t <= 0` or non-finite, `T <= 0`/non-finite, `N_s == 0`/density
`<= 0`/non-finite, carrier is void/vacancy/neutral (`z == 0`), zero/non-finite denominator, or non-finite result.
`σ_total` is `null` if field/time invalid or no carrier has a non-null `σ_s`; it is the sum of valid tracked carrier
`σ_s` (if any tracked carrier has a null `σ_s`, total is `null`, matching 18C); `D_σ,total` requires a non-null
`σ_total`, `T>0`, and a positive finite denominator; `H_s`/`H_total` require both `D_tracer` and `D_σ` non-null/
non-zero finite. Vacancies and neutral species are reported per species with movement/diffusion and null charge
transport (unless `SkipVacancies` omits vacancies). `MCS_s = counters.per_particle[s].success` (per compiled
particle index) and `MCS_total = Σ_carriers counters.per_particle[s].success` are explicit inputs to the migration
and `Total` formulas and appear in the named transport tests; they are never the global-tracker accepted counter.

**Correlation and Onsager:** use per-particle mobile displacements `d_i` (metres) partitioned by species ensemble
(the same selected ensembles as correlation; options filter rows/cols consistently so the matrix stays square and
fully symmetric). Define per ensemble i: `Δ_i = Σ_{p∈i} d_p`, `SelfSq_i = Σ_{p∈i}|d_p|²`;
`Distinct_i = Σ_{p≠q∈i} d_p·d_q`; cross `Cross_ij = Δ_i·Δ_j` for i≠j. Then:

- `SelfSquaredSumsM2[i] = SelfSq_i`; `SelfMeansM2[i] = SelfSq_i/N_i`; `PairSums[i][i] = Distinct_i`,
  `PairSums[i][j] = Cross_ij` (both triangles equal).
- `PairMeans[i][i] = Distinct_i/(N_i (N_i-1))` when `N_i >= 2`, else `null` (the spec's `i=j` distinct-pair
  mean); `PairMeans[i][j] = Cross_ij/(N_i N_j)` for `i != j`, `null` when either `N` is 0. The diagonal of
  `PairSumsM2` is `Distinct_i`; `SelfSquaredSumsM2`/`SelfMeansM2` carry the self terms separately. All matrices
  are full symmetric (`[i][j] == [j][i]`).
- Onsager: `L_ij = Cross_ij/(6 t V k_B T)` for `i != j`; `L_ii = (SelfSq_i + Distinct_i)/(6 t V k_B T) =
  |Δ_i|²/(6 t V k_B T)`. `V` in m³, `t` in s, `T` in K, energies J (use `k_B`); units `1/(J·m·s)`. Rows/columns
  are mirrored so both triangles are populated identically. `L` entries are `null` when `t<=0`, `V<=0`/non-finite,
  `T<=0`/non-finite, or a sum is non-finite; otherwise empty ensembles yield finite `0` entries (not dropped).
- Numeric stability: accumulate `Δ_i` and `SelfSq_i` with compensated sums; `L_ii` uses `|Δ_i|²` directly to avoid
  the cancellation `|Δ|² - SelfSq`; `Distinct_i` is computed as `|Δ_i|² - SelfSq_i` only for reporting and bounded
  to tolerate rounding (for small `N_i <= 1024`, accumulate ordered pairs directly in a double loop as the oracle
  path); `-0.0` normalizes to `0.0`.

**Jump statistics:** `AttemptCount` is the sum of bins + underflow + overflow of `TotalBarrier` (all four attempt
histograms record the same number of energy-evaluated transitions, except an empty `jumpStatistics` means
`NoJumpLogging`/no trackers and yields no entries). `AcceptedCount` is the stored `acceptedCount`. For a histogram
with bin width `ΔE = (maxEv-minEv)/binCount`, left-edge energy `E_b = minEv + b·ΔE`:

```text
w(E) = min(1, K_norm · exp(-E / (k_B_eV · T)))        // KMC acceptance probability for barrier E
EstimatedJumpCount = Σ_bins H_total[b]·w(E_b)
                   + H_total.underflow·w(minEv) + H_total.overflow·w(maxEv)
MigrationRateAcceptedHz = AcceptedCount / (t · N_s)
MigrationRateEstimatedHz = EstimatedJumpCount / (t · N_s)
```

`K_norm = metadata.normalizationFactor`, `T = metadata.temperatureK`, `N_s` is the tracked ensemble size of the
histogram's `particleIndex` (KMC species, the same `N_s` as §5.1), and `MCS_s = counters.per_particle[particleIndex].
success` (see §5.1). `MigrationRateAcceptedHz` uses `AcceptedCount/(t N_s)` and `MigrationRateEstimatedHz` uses
`EstimatedJumpCount/(t N_s)`; both are null for `t<=0`/`N_s=0`/non-finite. Estimated count is null only if
`K_norm`/`T` is invalid (the reader validates positive finite values, so valid states yield a finite or null count).
Underflow/overflow are evaluated at their boundary edge as documented boundary approximations and are never silently
dropped. `JumpBarrierHistogram.GetEntries()` returns `(EnergyEv = minEv + b·binWidth, Count)` for all 1000 bins;
`Underflow`/`Overflow`/`MinEv`/`MaxEv`/`BinWidthEv` are properties. The four public methods
`GetEdgeEntries`, `GetPositiveConfigurationEntries`, `GetNegativeConfigurationEntries`, and
`GetTotalBarrierEntries` return the respective bin `(EnergyEv, Count)` arrays. This deliberately differs from the
original rejected-only logging; both attempt and accepted data are exposed.

**Static tracking:** validate model `static_trackers_per_cell == P·(particle_count-1)` and
`static_tracker_mapping` dense `[position][particle]` (offset >=0 for non-void). Static tracker index is
`cell_index·static_trackers_per_cell + offset`, with cell decomposition in row-major `a,b,c` order. For each cell,
position, non-void particle with a tracker offset, build the entry with 4D supercell position `(cellA,cellB,cellC,P)`,
`FractionalDisplacement = staticTrackers[index]` (fractional) and `Velocity = ToCartesian(displacement)/t` (m/s) if
`t>0` and finite, else `null`. Entries are ordered by tracker index; there is no field normalization or mobility.
`MaxEntriesPerJob` counts `StaticTrackerEntry` records (not the per-quantity long-format rows); exceeding it fails
closed with `RES011`.

**Coordination:** requires the additive P1 fractional positions (§2.5); absent geometry fails closed (`RES012`).
For a center at supercell position `(cell, P)` with center particle `c != 0`, target P1 positions `P'` and integer
cell offsets `n = (n_a,n_b,n_c)` are enumerated with an explicit finite bound derived from the cell geometry.
Let `M` be the 3×3 cell matrix (columns/row-vector convention as in `LatticeGeometry`) and `M⁻¹` its inverse; a
displacement vector within `MaxDistanceAngstrom` has fractional components `f = d M⁻¹` with
`|f_i| <= MaxDistanceAngstrom · ||row_i(M⁻¹)||₂` (the exact inverse-row bound; `d_i = V/|b×c|` gives the same
interplanar bound for orthorhombic cells). For each fractional axis `i`, search integer offsets
`n_i ∈ [floor(-bound_i) - 1, ceil(bound_i) + 1]` where `bound_i = MaxDistanceAngstrom · ||row_i(M⁻¹)||₂`; this is a
finite box for every non-singular cell (validated finite; a non-finite/invalid bound is `RES012`). For each target
`P'` and offset `n`, compute the fractional difference `frac(P') + n - frac(P)`, convert to Å and accept images
with `0 < distance <= MaxDistanceAngstrom`; wrap the target image cell into `[0,A)×[0,B)×[0,C)` to read the target
particle from the lattice. Void targets are always skipped; target particles are keyed by compiled particle index.
Distances are computed in Å (`|ToCartesianAngstrom(frac(P')+n-frac(P))|`).

Shell grouping is deterministic **anchor-based consecutive grouping**: sort all neighbor distances ascending; start
a shell at the first unassigned distance `anchor`; append following distances while `distance - anchor <=
DistanceToleranceAngstrom`; a larger gap starts a new shell. This avoids transitive chaining (e.g., distances
`0`, `0.9t`, `1.8t` split into `{0,0.9t}` and `{1.8t}`). `ShellDistanceAngstrom` is the arithmetic mean of the
members; shell counts are the total neighbor count and per-target-particle counts; `CN = total neighbor count /
NumberOfCenters`. `CellSiteCoordinationResult`: group centers by `(site_index, center particle)`, skip centers whose
particle is void or (`SkipVacancies=true` and the center particle is vacancy-flagged); `NumberOfCenters` is the
number of supercell centers in the group; shells are averaged per center (`CountPerCenter = total count /
NumberOfCenters`), ordered by site index, center particle, shell distance. `LocalSiteCoordinationResult`: one
entry per non-void, non-skipped supercell center `(cellA,cellB,cellC,P,centerParticle)` with `NumberOfCenters=1`,
ordered by linear position then center particle. `SkipVacancies` is declarative: when true it excludes
vacancy-flagged particles both as centers and as target species counts (void is always excluded); when false it
includes vacancy-flagged centers/targets (void still excluded). `MaxEntriesPerJob` counts `CoordinationEntry`
records (cell-mode `(site, center particle)` groups or local-mode center entries), not shells or species-count
records; exceeding it fails closed with `RES011`. Shell/species rows are not separately truncated; local coordination
is documented as large and limited/streamable through the CLI CSV writer.

### 5.3 MMCFE free energy (Wang–Landau / Valleau–Card normalization)

`MmcfeEvaluation` is **state-free**: it uses `JobContext.Info`/`Model`/`Geometry` (lattice `A*B*C`, temperature,
particle/model signature) and resolves `<prefix>-mmcfe.db` through `ResultPackage.JobsRoot` and the ADR 0019 shard
layout (or explicit shard form); `PrimaryState` may be null. It requires the `.msr` result row to exist with status
`completed` (missing row -> `RES010`; non-completed row -> `RES012`). It opens the database read-only
(`Mode=ReadOnly`, `Cache=Private`, `query_only=ON`, `foreign_keys=ON`, no sidecars, DELETE journal), accepting schema
`format_version` 1 (current and previous major per ADR 0013; only v1 exists today). It never reads legacy
`mmcfelog.db`. It validates tables/columns/constraints and every row it consumes: `mmcfe_runs.job_id == jobId`,
**every** `mmcfe_runs` row for the job must have status `completed` (a completed variant alongside a
failed/cancelled/incomplete variant makes the whole job `RES012`; no partial/silent variant selection), `variant`
unique per job, `seed_hash` present; `alpha_count` must be in `1..=1000`, `bin_count` in `1..=100000`, and
`(alpha_count + 1) * bin_count <= 10_000_000` (ADR 0022) checked before typed array allocation; alpha rows contiguous
`alpha_index 0..alpha_count` (exactly `alpha_count+1` rows), row `alpha` matches the schedule grid from
`(alpha_min,alpha_max,alpha_count)` with `0 <= alpha_min < alpha_max <= 1`, `bin_count == histogram.Length ==
log_dos.Length`, `histogram`/`log_dos` are bounded MessagePack arrays of the expected types (u64/f64; pre-scan checks
the declared array length equals `bin_count` and the encoded blob is bounded by `bin_count*8 + overhead` before
allocation, rejecting oversize/corrupt blobs with `RES012`), `cycles` equals the sum of histogram bins + underflow +
overflow, energies/alpha finite, `energy_min_ev < energy_max_ev` finite, and `log_dos` matches the stored formula:
for occupied bins `ln(count) + alpha·E_b/(k_B_eV·T_job)` (where `E_b = energy_min_ev +
b·(energy_max_ev-energy_min_ev)/bin_count`), finite and within `1e-9·(1+|expected|)`; empty bins must be `-inf`
(NaN/+inf or any mismatch is `RES012`). The raw histogram is authoritative; stored `log_dos` is validated and used
as the per-alpha log-DOS estimate (or recomputed identically). For a valid job the result is one `MmcfeResult` with
one `MmcfeVariantResult` per completed variant in ascending `variant` order; all `F/U/S` values are finite on a
valid completed variant (the fields are nullable only in the public contract for API consumers that construct a
record; the evaluator returns non-null finite values or fails `RES012`). `MmcfeVariantResult.EnergyCurve` contains
the combined DOS points (`EnergyEvPerCell = E_k/N_cells`, `LogDensityOfStatesPerCell = ln g_k/N_cells`) with
finite values and sorted `EnergyEvPerCell`; the curve is empty only when `RES012` fails (no valid completed variant).

```csharp
namespace Mocassin.Results.Evaluation;

public sealed record MmcfeEnergyPoint(double EnergyEvPerCell, double LogDensityOfStatesPerCell);

public sealed record MmcfeVariantResult(
    string ModelSignature, string Variant, double TemperatureK, int UnitCellCount, int AlphaSamples,
    double? FreeEnergyEvPerCell, double? MeanEnergyEvPerCell, double? EntropyEvPerKPerCell,
    ImmutableArray<MmcfeEnergyPoint> EnergyCurve);

public sealed record MmcfeResult(int JobId, ImmutableArray<MmcfeVariantResult> Variants);

public sealed record MmcfeSampleSummary(
    string ModelSignature, string Variant, double TemperatureK, int UnitCellCount,
    int SampleCount, int FreeEnergySampleCount, int MeanEnergySampleCount, int EntropySampleCount,
    double? MeanFreeEnergyEvPerCell, double? SemFreeEnergyEvPerCell,
    double? MeanEnergyEvPerCell, double? SemMeanEnergyEvPerCell,
    double? MeanEntropyEvPerKPerCell, double? SemEntropyEvPerKPerCell);
```

For each completed variant, combine its alpha rows with an explicit, deterministic Valleau–Card/multiple-histogram
chain:

1. For row i, `β_i = alpha_i/(k_B T_job)`, occupied points `(E_{i,b}, ln g_i[b], H_i[b])` with `E` total supercell
   energy in eV and `ln g_i = stored/recomputed log_dos`.
2. Align additive constants `c_i` by connecting rows with overlapping occupied energy supports. Build a graph where
   rows i,j are adjacent when their occupied energy intervals overlap; compute offsets from the reference row (the
   row with the most occupied bins, ties highest alpha) by BFS: `c_ref = 0`; for a connected row, the offset is the
   weighted mean of `ln g_combined(E) - ln g_i(E)` over overlapping grid points, with weights from the interpolated
   histogram counts (linear interpolation in E over each row's occupied points; weight `max(1, H_interp)`). If the
   overlap graph is disconnected, fail closed with `RES012` (no silent extrapolation). This is the chain
   normalization that places every alpha histogram on one DOS curve.
3. Build the combined DOS on the sorted union of all occupied bin left-edge energies (merge energies within
   `1e-9 eV`): for each row whose occupied support covers `E`, linearly interpolate `ln g_i(E) + c_i` and H; the
   combined value is the weighted mean over covering rows (weights `max(1, H_interp)`). Normalize explicitly per
   unit cell: `N_cells = A*B*C` from the job lattice size (never `A+B+C`); energy remains supercell-total for the
   Boltzmann exponent and `F/U/S` are divided by `N_cells` **after** summation. Reference entropy: subtract
   `max_k ln g_k` so the most probable sampled state has `ln g=0` (the additive DOS constant is fixed and
   documented; energy differences, `U`, and entropy differences are invariant; the absolute `S` is relative to that
   reference).
4. At temperature `T` (default job `temperatureK`; `MmcfeOptions.TemperatureK` optional finite `>0`), compute
   with log-sum-exp: `ln Z = logsumexp_k(ln g_k - E_k/(k_B_eV·T))`; `F_super = -k_B_eV·T·ln Z`;
   `U_super = Σ_k p_k E_k` where `p_k = exp(ln g_k - E_k/(k_B_eV T) - ln Z)`; `S_super = (U_super - F_super)/T`
   (eV/K). Report `F = F_super/N_cells` eV/cell, `U = U_super/N_cells` eV/cell, `S = S_super/N_cells` eV/K/cell,
   `UnitCellCount = N_cells`, `TemperatureK = T`, `Variant`, `ModelSignature`, `AlphaSamples = alpha_count+1`, and
   `EnergyCurve = [ (EnergyEvPerCell = E_k/N_cells, LogDensityOfStatesPerCell = ln g_k/N_cells) ]`. Use compensated
   sums and `Math.Exp`/log-sum-exp; no non-finite outputs (`RES012` if no occupied bins or invalid temperature/curve).
   Per-defect variants are independent `mmcfe_runs` rows; one entry is emitted per completed variant in ascending
   `variant` order.
5. **SEM over samples.** `MmcfeEvaluation.SummarizeSamples(IEnumerable<MmcfeVariantResult> results)` is a public
   static helper returning `ImmutableArray<MmcfeSampleSummary>`. Because `MmcfeVariantResult` now carries
   `ModelSignature`, grouping is exact: `(ModelSignature, Variant, TemperatureK, UnitCellCount)`. All inputs must
   carry finite or null `F/U/S` (the evaluator produces finite values; non-finite input throws `ArgumentException`, and
   there is no pre-filter requirement because the key includes the model signature). For each group,
   `MmcfeSampleSummary(int SampleCount, int FreeEnergySampleCount, int MeanEnergySampleCount, int
   EntropySampleCount, double? MeanFreeEnergyEvPerCell, double? SemFreeEnergyEvPerCell, double?
   MeanEnergyEvPerCell, double? SemMeanEnergyEvPerCell, double? MeanEntropyEvPerKPerCell, double?
   SemEntropyEvPerKPerCell)` with the same `ModelSignature`/`Variant`/`TemperatureK`/`UnitCellCount` key fields;
   each metric's mean/SEM uses only its non-null finite samples (`sampleStdDev / sqrt(n)` with `n-1` denominator;
   mean and SEM are null when `n==0`/`n<2`, mean is the single sample for `n==1`, SEM null for `n<2`). This is the
   spec-20 “SEM over samples” surface; spec-21/28 may reuse it.

Two-state analytic validation uses a synthetic `mmcfe.db` built by the real SQLite schema helper (no mocked
physics): two energy states with known degeneracies and energies, alpha rows with histograms proportional to
`g_i exp(-β_i E_i)`, exact `log_dos`, and checks: `F1-F0 = (E1-E0) - T k_B ln(g1/g0)` (reference-shift invariant),
`U` equals the Boltzmann-weighted energy, `S1-S0 = k_B ln(g1/g0)`, and a supercell factor (e.g. `A=2,B=3,C=4`
yields `24`, not `9`) checks per-cell normalization. A degenerate/reversed-variant case checks the full `N×N`
Onsager symmetry and a zero-field/zero-time case checks `null` transport and no NaN/Inf.

### 5.4 Formula/unit edge summary

- Time-dependent quantities are `null` for `t <= 0` (MMC always `t=0` -> transport/null); field-dependent transport
  is `null` for `|E| <= 0`; charge transport is `null` for void/vacancy/neutral/zero-charge species.
- Motion quantities (particle counts, lattice meta volume, lattice/ensemble densities, displacement/MSD sums, static
  tracker fractional displacement, coordination, jump statistic histograms/counts) still report for KMC/MMC as
  applicable; `Total` never silently merges neutral/vacancy species.
- Energies are eV, lattice coordinates/coordination distances Å, transport SI (m, m², m²/s, m²/(V·s), S/m, Hz);
  output units are declared per field/row. `σ_norm` uses the signed unit-charge substitution `σ_s/z_s` and can be
  negative for negative carriers or cancel in a mixed-sign `σ_norm,total`; `σ_s`, `D_σ`, and `D_tracer` remain
  non-negative/positive physical quantities subject to the null guards above.

## 6. Evaluation and collection CLI

### 6.1 Command grammar

```text
mocassin collect <project.msl> [--dir <dir>] [--results <file.msr>] [--jobs <range>]
                 [--force] [--dry-run] [--external-states] [--json]
mocassin evaluate <project.msl> [--results <file.msr>] [--dir <dir>] --query <name>
                  [--where <expr>] [-o <file>] [--format csv|json]
                  [--jobs <range>] [--parallel <n>]
                  [--include-vacancies] [--yield-immobile]
                  [--coordination-mode cell|local] [--max-distance <angstrom>]
                  [--temperature <kelvin>]
```

- `collect`/`evaluate` are implemented commands; `simulate`, `export`, and full `clean` remain reserved
  (`CLI008`/2). `--help` lists the new commands/options and exits 0; root `--version` remains root-only.
- `--results` defaults to `<package-stem>.msr`; `--dir` defaults to the package directory for both commands
  (`evaluate` uses `--dir` only for MMCFE shard lookup; it is accepted for all queries and recorded as its resolved
  path in `parameters.dir`). `-o` in `evaluate` writes the output atomically (temp in the target directory, fsync,
  rename) and replaces an existing derived output; missing parent/directory target is `CLI002`/3. With `-o`,
  success writes data to the file and nothing to stdout; partial-failure behavior is specified in §6.3.
- `--format csv|json` defaults to `csv`; `parquet` is rejected as a usage error with a hint that it is deferred.
  `evaluate` has no `--json` alias; `--format json` selects the JSON document. `collect --json` is the existing
  report-family single JSON object; with `--json` stderr is JSON Lines only (`collect.*`/`diagnostic` events) and
  human progress is suppressed. `evaluate` writes diagnostics to stderr and never mixes stderr into stdout data;
  human progress lines are suppressed when `--format json` or `-o` is used, and stderr always carries diagnostics
  only (no progress) in those modes.
- `--where` uses a safe, non-evaluating conjunction grammar (no arbitrary code, no `eval`): whitespace-separated or
  `&&`/`and`-joined clauses; each clause is `field op value` where `field` ∈ `kind|collection|config|temperature|
  field|status`, `op` ∈ `=|!=|<|<=|>|>=` (`=`/`!=` for strings, all for numeric temperature/field), numeric values
  invariant-culture finite numbers, string values bare or double-quoted with `\"`/`\\` escapes, `kind` ∈ `kmc|mmc`,
  `status` ∈ result statuses. Multiple clauses on the same field form a conjunction (`temperature>=700 &&
  temperature<=1100`). Invalid field/operator/literal/quoting is `CLI001`/2 before opening the package.
- `--jobs` shares the build range parser/validator/normalizer (`all`, `N`, `A-B`, comma lists, mixed; zero,
  negative, descending, empty, out-of-range/unknown package id are `CLI005`/2); selection is resolved against
  package ids after opening/validating the package; syntax is validated before package open.
- `--parallel` accepts `1..256`; explicit `0` is `CLI001`/2; default is `min(processor count, selected jobs)`. The
  resolved effective value (never 0) is what `parameters.parallel` records.
- `--include-vacancies` sets `SkipVacancies=false`; `--yield-immobile` sets `YieldImmobile=true`; default options
  match §5.1. `--coordination-mode` defaults `cell` (`CoordinationAggregation.CellSite`), accepts `cell|local`
  (`CellSite|Local`); `--max-distance` is a finite positive Å value, default `4.0`; both are valid only with
  `--query coordination` (usage error otherwise) and map to `EvaluationOptions.Coordination.Mode` and
  `.MaxDistanceAngstrom`. `--temperature` is a finite positive K value valid only with `--query mmcfe` and maps to
  `EvaluationOptions.Mmcfe.TemperatureK` (default `null` = job temperature). `--query` must be one of the 14 names in
  §5.2; unknown is `CLI001`/2. `EvaluationOptions.MaxEntriesPerJob` is library-only (no CLI flag in v1; default
  1,000,000); `--where`/`--jobs`/`--parallel`/options are all recorded in `parameters`.

### 6.2 Output contracts (`evaluation-v1` and CSV)

Both formats encode the same **wide, sparse long-format rows**: every row object has every column below; fields not
applicable to a query/row are `null` in JSON and empty in CSV. CSV headers are snake_case and JSON keys are their
camelCase equivalents in the same order:

```text
job,collection,config,particle,direction,value,unit,kind,temperature_k,electric_field_vm,status,
ensemble,particle_symbol,charge,vacancy,tracker,transition,site,position,cell_a,cell_b,cell_c,
target_particle,target_symbol,pair_i,pair_j,histogram,bin,energy_ev,energy_ev_per_cell,shell,
distance_angstrom,variant,quantity
```

JSON keys: `jobId`, `collection`, `config`, `particle`, `direction`, `value`, `unit`, `kind`, `temperatureK`,
`electricFieldVm`, `status`, `ensemble`, `particleSymbol`, `charge`, `vacancy`, `tracker`, `transition`, `site`,
`position`, `cellA`, `cellB`, `cellC`, `targetParticle`, `targetSymbol`, `pairI`, `pairJ`, `histogram`, `bin`,
`energyEv`, `energyEvPerCell`, `shell`, `distanceAngstrom`, `variant`, `quantity`. `value` is a finite number or
`null`/empty for `n/a` (never NaN/Inf/negative zero); `unit` is always populated and equals `units[quantity]`.
Job metadata fields (`job`, `collection`, `config`, `kind`, `temperature_k`, `electric_field_vm`, `status`) are
populated on every row. `direction` is one of `x`, `y`, `z`, `total`, `radial`, `field`, or `self`; it is empty for
scalars without a direction axis (the per-query table below is authoritative). `status` is the result status of the
job; per-job failures produce diagnostics, not fake rows.

**Per-query row contract (all 14 queries).** Rows are emitted in ascending job id, then the order listed below.
`species:<p>` is the ensemble string for compiled particle index `p`; `particle`, `particle_symbol`, `charge`, and
`vacancy` are populated for species rows (except pair rows, which populate `pair_i`/`pair_j` and leave `particle`
empty). Every row still emits all 34 columns with null/empty non-applicable fields.

| Query | Row granularity and populated fields | `quantity` values and `direction`/units |
| --- | --- | --- |
| `particle-count` | One row per lattice particle index `p` (including void 0): `particle=p`, symbol/charge/vacancy; one total row with `ensemble=total`, `particle` empty. | `count` (`direction=total` for total row, empty for per-particle rows), unit `1`. |
| `lattice-meta` | One row per scalar. `particle` empty; `temperature_k`, `electric_field_vm`, `kind` populated. | `cell_count_a`/`cell_count_b`/`cell_count_c` (`direction=a|b|c`, unit `1`), `unit_cell_count` (`total`, `1`), `position_count` (`total`, `1`), `unit_cell_volume`/`supercell_volume` (`total`, `m³`), `temperature` (`total`, `K`), `electric_field` (`total`, `V/m`), `electric_field_direction` (`x|y|z`, `1`), `simulated_time` (`total`, `s`); nullable volume/simulated_time rows keep their unit. |
| `ensemble-meta` | One row per species entry (`ensemble=species:<p>`, particle metadata) plus total particle count and volume rows (`ensemble=total`). | Species: `lattice_count` (`1`), `lattice_density` (`m^-3`), `tracked_count` (`1`), `tracked_density` (`m^-3`); total: `total_particles` (`1`), `volume` (`m³`). All `direction=total`. |
| `displacement` | One set of rows per ensemble (`species:<p>` and `ensemble=total`; total fields particle empty). | `tracked_count` (`total`, `1`); `sum` (`x|y|z`, `m`); `radial_sum` (`radial`, `m`); `mean` (`x|y|z`, `m`); `mean_radial` (`radial`, `m`). |
| `msd` | One set of rows per ensemble (`species:<p>` and `total`). | `tracked_count` (`total`, `1`); `squared_sum` (`x|y|z`, `m²`); `radial_squared_sum` (`radial`, `m²`); `mean_squared` (`x|y|z`, `m²`); `mean_radial_squared` (`radial`, `m²`). |
| `diffusion` | One set of rows per ensemble (`species:<p>` and `total`). | `tracked_count` (`total`, `1`); `msd` (`x|y|z|total`, `m²`); `diffusion` (`x|y|z|total`, `m²/s`). |
| `mobility` | One set of rows per ensemble (`species:<p>` and `total`). | `tracked_count` (`total`, `1`); `density` (`total`, `m^-3`); `mobility` (`field`, `m²/(V·s)`); `conductivity` (`field`, `S/m`); `d_sigma` (`total`, `m²/s`); `haven_ratio` (`total`, `1`); `sigma_norm` (`field`, `S/m`); `migration_rate` (`total`, `Hz`). |
| `transition-mobility` | One set of rows per global tracker (`tracker=GlobalTrackerIndex`, `transition=TransitionIndex`, `particle=ParticleIndex`, `ensemble=species:<p>`). | `tracked_count` (`total`, `1`); `displacement` (`x|y|z`, `m`); `radial_displacement` (`radial`, `m`); `mean_displacement` (`x|y|z`, `m`); `mobility` (`field`, `m²/(V·s)`); `conductivity_contribution` (`field`, `S/m`). |
| `correlation` | Per ensemble `i`: self rows (`pair_i=particle_i`, `pair_j` empty, `direction=self`, particle metadata populated); per ordered pair `(i,j)` in `Ensembles × Ensembles` row-major: pair rows (`pair_i=particle_i`, `pair_j=particle_j`, `direction=total`, `particle` empty; `ensemble=species:<particle_i>`). | `self_squared_sum` and `self_mean` (both `m²`, self rows); `pair_sum` and `pair_mean` (both `m²`, all ordered pairs; symmetric values, diagonal is the distinct-pair sum/mean). Null values keep their unit. |
| `onsager` | Per ordered pair `(i,j)` in `Ensembles × Ensembles` row-major: `pair_i=particle_i`, `pair_j=particle_j`, `direction=total`, `particle` empty, `ensemble=species:<particle_i>`. | `onsager_L` (`total`, `1/(J·m·s)`); full symmetric `N×N` rows (both triangles), null guards. |
| `static-tracking` | One set of rows per static tracker entry: `tracker`, `cell_a/b/c`, `position` (P1), `particle`, symbol/charge/vacancy populated; `ensemble` empty. | `fractional_displacement` (`x|y|z`, `1`); `velocity` (`x|y|z`, `m/s`, nullable); `speed` (`radial`, `m/s`, nullable). |
| `jump-statistics` | Per global tracker (`tracker`, `particle`, `transition`, `ensemble=species:<particle>`): summary rows; then per histogram `edge|positive_configuration|negative_configuration|total`: bound/underflow/overflow rows and one row per bin (`bin`, `energy_ev`). | Summary: `accepted_count`, `attempt_count`, `estimated_jump_count` (`total`, `1`), `migration_rate_accepted`, `migration_rate_estimated` (`total`, `Hz`). Per histogram (`histogram` populated): `histogram_min_ev`/`histogram_max_ev`/`histogram_bin_width_ev` (`total`, `eV`), `histogram_length`/`histogram_underflow`/`histogram_overflow` (`total`, `1`), and per-bin `histogram_bin_count` rows with `bin=b`, `energy_ev=E_b`, value=`count` (`total`, `1`). |
| `coordination` | Per `CoordinationEntry`: center rows (`site` populated in cell mode; `cell_a/b/c`+`position` in local mode; `particle` center; `target_*` empty; `ensemble` empty) for `center_count`/`coordination_number`/`coordination_species_count`; per shell (in distance order) `shell`, `distance_angstrom`, shell rows and `shell_species_count` rows with `target_particle`/`target_symbol`. | `center_count` (`total`, `1`); `coordination_number` (`total`, `1`); `coordination_species_count` (`total`, `1`); `shell_distance` (`total`, `Å`); `shell_count` (`total`, `1`); `shell_species_count` (`total`, `1`). |
| `mmcfe` | Per completed variant (`variant` populated, `temperature_k` populated): summary rows (`particle` empty) and, when present, one curve row per `EnergyCurve` point with `energy_ev_per_cell` populated. | Summary: `unit_cell_count` (`1`), `alpha_samples` (`1`), `free_energy` (`eV/cell`), `mean_energy` (`eV/cell`), `entropy` (`eV/K/cell`); curve: `log_dos_per_cell` (`total`, `1`) with `energy_ev_per_cell` column. All `direction=total`. |

**`parameters` (complete effective options).** The `parameters` object is the same in JSON and CSV header and
contains exactly these keys, with resolved values: `packagePath` (absolute), `resultsPath` (absolute), `dir`
(absolute job root; default package directory), `query` (one of 14), `where` (raw expression or null), `jobs`
(canonical effective selection expression, `"all"` when all selected), `jobIds` (sorted array of effective selected
job ids), `parallel` (resolved effective integer `min(processor count, selected jobs)` or explicit value),
`skipVacancies` (`!includeVacancies`, default true), `yieldImmobile` (default false), `coordinationMode`
(`"cell"|"local"|null`), `maxDistanceAngstrom` (number or null), `temperatureK` (number or null), `format`
(`"csv"|"json"`), `outputPath` (absolute `-o` path or null). No default marker such as `parallel: 0` is emitted.

**`units` (by quantity).** `units` is an object keyed by the exact `quantity` strings emitted for that query, each
value the unit string; every row's `unit` equals `units[row.quantity]`. Quantity-to-unit groups are: counts/ratios
(`1`); lengths (`m`), squared lengths (`m²`), coordinates/distances (`Å`), velocities (`m/s`), diffusion
(`m²/s`), mobility (`m²/(V·s)`), conductivity/sigma_norm (`S/m`), frequency/migration (`Hz`), temperatures (`K`),
fields (`V/m`), times (`s`), volumes (`m³`), densities (`m^-3`), energies (`eV`, `eV/cell`), entropy
(`eV/K/cell`), Onsager (`1/(J·m·s)`); `fractional_displacement` uses `1`; MMCFE `log_dos_per_cell` uses `1`. For
example a
`diffusion` `units` object contains `{"tracked_count":"1","msd":"m²","diffusion":"m²/s"}`, not query-name keys.

JSON is a versioned `evaluation-v1` report (registered in `contracts/manifest.json` `reports`, generated schema
`contracts/generated/schema/evaluation-v1.schema.json`, constant `EvaluationReportVersion=1`):

```json
{
  "schemaVersion": 1,
  "kind": "evaluation",
  "ok": true,
  "exitCode": 0,
  "summary": { "errors": 0, "warnings": 0, "infos": 0 },
  "diagnostics": [],
  "query": "diffusion",
  "parameters": {
    "packagePath": "/abs/ceria.msl", "resultsPath": "/abs/ceria.msr", "dir": "/abs",
    "query": "diffusion", "where": null, "jobs": "all", "jobIds": [1, 2],
    "parallel": 2, "skipVacancies": true, "yieldImmobile": false,
    "coordinationMode": null, "maxDistanceAngstrom": null, "temperatureK": null,
    "format": "json", "outputPath": null
  },
  "units": { "tracked_count": "1", "msd": "m²", "diffusion": "m²/s" },
  "columns": ["jobId", "collection", "config", "particle", "direction", "value", "unit", "kind",
    "temperatureK", "electricFieldVm", "status", "ensemble", "particleSymbol", "charge", "vacancy",
    "tracker", "transition", "site", "position", "cellA", "cellB", "cellC", "targetParticle",
    "targetSymbol", "pairI", "pairJ", "histogram", "bin", "energyEv", "energyEvPerCell", "shell",
    "distanceAngstrom", "variant", "quantity"],
  "rows": []
}
```

The shared envelope fields follow the report family; `rows` is always present (possibly empty); `columns` is the
exact ordered JSON key list. JSON is camelCase, invariant shortest round-trip numbers, two-space indentation, `\n`;
CSV is UTF-8 with `\n`, RFC 4180 quoting for comma/quote/newline, an invariant metadata header block, then the wide
header row and rows:

```text
# format=mocassin.evaluation.csv
# formatVersion=1
# query=<name>
# parameters=<compact JSON of the parameters object>
# units=<compact JSON of the units object>
job,collection,config,particle,direction,value,unit,kind,temperature_k,electric_field_vm,status,ensemble,particle_symbol,charge,vacancy,tracker,transition,site,position,cell_a,cell_b,cell_c,target_particle,target_symbol,pair_i,pair_j,histogram,bin,energy_ev,energy_ev_per_cell,shell,distance_angstrom,variant,quantity
```

CSV rows preserve the exact row order, values, null/empty representation, and `parameters`/`units` as JSON (JSON
`null` maps to an empty CSV field; numbers are invariant shortest round-trip; booleans, if any, are lowercase
`true`/`false`). Tests parse every query's CSV and compare its metadata header, header row, row objects, and
`units` map to the JSON document.

### 6.3 Failure semantics, exit codes, and docs

**All selected jobs are evaluated** (unless cancelled): `EvaluateJobsAsync`/`RunWithOutcomesAsync` yields/records
every successful result and every `EvaluationFailure` in job order; a failure at the first, middle, or last job
never prevents later jobs from being evaluated. CLI per-job failures become `RES` diagnostics with the job id in the
message and do not abort the command. Output behavior is deterministic:

- **Without `-o`:** stdout always receives one valid output document — JSON `evaluation-v1` (including all
  successful `rows` and all per-job diagnostics in `diagnostics`) or CSV (metadata header + header row + successful
  rows; diagnostics only on stderr). This holds for exit 0, partial exit 5, and per-job-all-failed exit 1 (JSON has
  `rows: []`; CSV has no data rows).
- **With `-o`:** the writer streams to a temporary file in the target directory. It is fsynced and atomically renamed
  over the target **iff at least one selected job succeeded** (exit 0 or 5); on partial exit 5 the `.json` file
  contains the successful rows and diagnostics, and the `.csv` file contains the successful rows with the metadata
  header (diagnostics stay on stderr). If zero jobs succeeded (exit 1) or the run is cancelled (exit 6), the temp
  file is deleted and any existing target is left untouched; stdout is empty whenever `-o` is used.
- **Fatal setup errors** (usage/query/where/jobs/options, missing/unreadable package or `.msr`, unreadable/missing
  output parent, package/results binding invalid) exit before any data output and create/replace no `-o` file;
  diagnostics go to stderr. Output write failures are `CLI002`/3; cancellation discards `-o` temp and returns 6.
- **Exit precedence:** `0` all selected jobs succeeded; `5` at least one succeeded and at least one failed (any
  order: failure-first, failure-middle, or failure-last); `1` zero jobs succeeded and at least one per-job failure
  (including state-required queries on state-less jobs) or invalid package/results binding; `2` usage/`--where`/
  `--query`/`--jobs`/option range; `3` missing/unreadable package, `.msr`, or output path I/O; `6` cancelled; `10`
  internal. Per-job failures are `RES010` (no result row, or state-required query with no `PrimaryState`),
  `RES003`/`RES004`/`RES012` (binding/hash/MMCFE/coordination geometry) with job id in the message; package issues
  `PKG`, result-store issues `RES005`/`RES006`.
- **`collect`:** 0/5/1/2/3/6/10 per §4.5; `RES` diagnostics for per-job/state/lock/binding issues, `PKG` for
  package issues, `CLI002`/`CLI005`/`CLI006`/`CLI007` for I/O, jobs, cancel, internal.
- New diagnostics are registered in `Mocassin.Contracts.Results.ResultsDiagnosticCodes`/`Descriptors` with stable
  codes `RES001`–`RES012` (see §8.4/docs), sorted/unique and composed into the default `Mocassin.Packages`
  `DiagnosticCatalog`; `docs/reference/diagnostics.md` is updated in the same change. No existing `PKG`/`CLI` code is
  redefined; `CLI008` no longer applies to `collect`/`evaluate`.

## 7. Tests and focused verification

All tests use real writers/temporary files/real SQLite; no domain mocks. New/changed test files and classes:

| Area / test class (project/file) | Assertions |
| --- | --- |
| `Mocassin.Results.Tests/State/McsReaderTests.cs` (`McsReaderTests`) | Read `state-v1.mcs`/`state-v1-mmc.mcs`, canonical summary equals `state-v1*.json`; explicit string `kind`/`phase`/`abortReason` DTO decode and MessagePack round-trip against the fixture; KMC/MMC optional-field rules; unknown fields ignored; format/version/trailing/truncated/corrupt MessagePack rejected; every validation rule (lattice length, particle index, tracker lengths, mobile permutation, 1000-bin histogram, non-finite, missing wallTime, units/RNG/abort) rejected with field context; `FromBytes`/`Open` equality, no retained file handle, `ObjectDisposedException`, `MaxEncodedBytes`/`MaxSingleArrayBytes` pre-scan rejection (declared oversized array and `FromBytes` effective cap produce clean `RES001`/SizeCap without a huge allocation). |
| `Mocassin.Results.Tests/Packages/ResultPackageTests.cs` (`ResultPackageTests`) | `.msl` and `.msr` read-only, no `-wal`/`-shm`, `.msl` bytes unchanged; `PackageHeaderReader` lightweight open (no payload decode/integrity_check); default results path; `ResultPackage.JobsRoot`/`LoadJobAsync`/`LoadModelAsync` public signatures and model cache by signature; package signature/format binding mismatch rejected (`RES006`); missing/corrupt `.msr`/schema/version; disposal guards. |
| `Mocassin.Results.Tests/Packages/JobQueryTests.cs` (`JobQueryTests`) | Metadata-first filters on kind/collection/config/inclusive temperature/field/status/MCSP/job id; merge join by job id; null result for uncollected jobs; blob/projection laziness (query succeeds with corrupt/large state blobs never loaded); `length(run_state)` projection; 1,000-job streaming memory stays bounded; cancellation. |
| `Mocassin.Results.Tests/Packages/JobContextTests.cs` (`JobContextTests`) | Load real built package + collected `.msr`; binding checks for jobId/kind/modelSignature/lattice/position/particle/cell/phase/seed cross-check; embedded/external state hash mismatch/missing (`RES004`/`RES009`); external path escape; external hash/decode use one read (file replacement between passes cannot decode different bytes); absent state returns `PrimaryState=null` without `RES010`; missing result row `RES010`; `PrimaryState`/`PreRunState` disposal and context guard; model shared across jobs. |
| `Mocassin.Results.Tests/Collection/CollectorLayoutTests.cs` (`CollectorLayoutTests`) | 999/1000/1001 bucket names, width 4→5, sparse 1500, explicit-shard form, ambiguous both-layout rejection, legacy `Job%05d` never read with hint; `solver.json` path validation; unknown fields ignore; current/previous-major acceptance policy and future major reject; complete status-combination table including `running`/`prerun` with zero/nonzero exit and inconsistent pairs; append-only stdout uses last `Final => Summary` line; log-size cap diagnostic. |
| `Mocassin.Results.Tests/Collection/CollectorTests.cs` (`CollectorTests`) | Mutually exclusive outcome/count taxonomy (`collected`/`failed`/`skipped`/`missing`/`invalid` sum to selection), all-failed (exit 0, `failed=N`), mixed failed+missing+collected (exit 5), all-missing/invalid (exit 1), missing `run.mcs` with `NoSaving` flag, with `solver.json.state.run=null` (`--no-state`), and without either (invalid); normal/status mapping, hard-crash synthesis, never deletes folders or mutates `.msl`, writes only `.msr`/external files, `--jobs`/`--force`/`--dry-run`/`--external-states`, idempotent skip/changed re-collection, transaction rollback leaves old `.msr` intact, existing-store update closes/fsyncs file+directory before lock release (I/O seam), `.msr` schema_info/last_collected_utc, cancellation leaves no partial new store. |
| `Mocassin.Results.Tests/Collection/CollectorLockAndExternalStateTests.cs` (`CollectorLockAndExternalStateTests`) | Exclusive `.msr.lock` rejects a concurrent collector (`RES007`) and releases on success/failure/cancel; external files are relative/content-named/atomic/hash-verified, embedded 1 GiB cap configured smaller forces external, orphan files ignored, no writes to job folder; external state hash/decode same-read check and fsync failure injection via `IResultsFileSystem`. |
| `Mocassin.Results.Tests/Evaluation/EvaluationMetaTests.cs` (`EvaluationMetaTests`) | Particle counts include void; `lattice-meta` uses `A*B*C` on a non-cubic cell (2×3×4=24, not 9), volume/units, state-free `SimulatedTimeS=null`; ensemble lattice vs tracked density; options. |
| `Mocassin.Results.Tests/Evaluation/DisplacementDiffusionTests.cs` (`DisplacementDiffusionTests`) | Analytic 1D/3D random walks; `R`, radial sum, R², MSD, diffusion identities and units; origin-based cumulative MSD; zero time/N_s/empty guards; `MCS_s`/`MCS_total` from `counters.per_particle[s].success` (not global accepted count); property tests (FsCheck.Xunit) for identities/non-negativity/order; negative-zero normalization. |
| `Mocassin.Results.Tests/Evaluation/TransportTests.cs` (`TransportTests`) | Hand calculations for per-species/total `u/σ/D_σ/H/σ_norm/migration`; Nernst–Einstein identity `σ = n q² D_σ/(k_B T)`; negative charges (`z=-1`, `z=-2`) pin `σ_norm,s = σ_s/z_s` negative and mixed-sign `σ_norm,total` signed sum, polarons; neutral/vacancy excluded from carrier total; zero field/time/charge and invalid T/density nulls (no NaN/Inf); `SkipVacancies`/`YieldImmobile`; cancelling ensembles kept; `MCS_s`/`MCS_total` in migration/Total. |
| `Mocassin.Results.Tests/Evaluation/TransitionMobilityTests.cs` (`TransitionMobilityTests`) | Single global tracker isolates one transition contribution; per-transition mean/mobility/σ; zero-field/time/N_s/charge guards; globalTrackerIndex keying independent of array order. |
| `Mocassin.Results.Tests/Evaluation/CorrelationOnsagerTests.cs` (`CorrelationOnsagerTests`) | Known two-particle and three-species cases; full symmetric matrices both triangles; self vs distinct-pair means with `N_i(N_i-1)`/`N_iN_j` denominators; diagonal Onsager `|Δ|²` and cross terms; units `1/(J·m·s)`; zero-time/volume/temperature guards; cancelling ensembles retained; property symmetry. |
| `Mocassin.Results.Tests/Evaluation/StaticTrackingTests.cs` (`StaticTrackingTests`) | Tracker index→(cell,position,particle) mapping, known displacement/t velocity/units, t=0 null, MMC empty, `MaxEntriesPerJob` counts `StaticTrackerEntry` records (`RES011`). |
| `Mocassin.Results.Tests/Evaluation/JumpStatisticsTests.cs` (`JumpStatisticsTests`) | Bin edges/underflow/overflow; four histogram entry arrays; attempt vs accepted; `EstimatedJumpCount` reweighting (including clamp/boundary) and both migration rates; `MCS_s` particle-index mapping; shuffled `jumpStatistics` wire order keyed by `globalTrackerIndex`; empty noJumpLogging; zero-t hidden count handling. |
| `Mocassin.Results.Tests/Evaluation/CoordinationTests.cs` (`CoordinationTests`) | Known shells/distances on a real model with fractional positions; non-orthogonal cell finite search bound; periodic images; anchor-based shell tolerance split; void always skipped; declarative `SkipVacancies` center/target rule; cell-site average vs local per-cell/position rows; `MaxEntriesPerJob` counts `CoordinationEntry` records (`RES011`); old package `tests/contracts/packages/amend-1-net10/` without `fractional` fails closed `RES012` via `ResultPackage.LoadModelAsync`/`LatticeGeometry` and the coordination path. |
| `Mocassin.Results.Tests/Evaluation/MmcfeEvaluationTests.cs` (`MmcfeEvaluationTests`) | Two-state analytic F/U/S differences, Boltzmann U, per-cell `A*B*C` normalization, WHAM/Valleau–Card alignment with multi-alpha rows, per-defect variants (`MmcfeResult.Variants`), `EnergyCurve` points/units, completed+failed variant status fails closed (`RES012`), alpha/bin/10M caps and bounded MessagePack blob pre-scan, `SummarizeSamples` with `ModelSignature` key/nulls/non-finite input, schema/version/row/histogram/log_dos corruption rejection, missing DB, temperature guards, read-only no sidecars. |
| `Mocassin.Results.Tests/Evaluation/NoStateMmcfeEvaluationTests.cs` (`NoStateMmcfeEvaluationTests`) | Real fixture job produced by Rust 19D with `--no-state` and an authored-`NoSaving` job (no `.mcs`, completed `mmcfe.db`, `.msr` row); `JobContext.PrimaryState` is null; `mmcfe` evaluates completed variants; `lattice-meta` returns null `SimulatedTimeS`; the other twelve queries fail per-job with `RES010`. |
| `Mocassin.Results.Tests/Evaluation/EvaluationFailureOrderTests.cs` (`EvaluationFailureOrderTests`) | Three-job sets failing first/middle/last evaluate all jobs; `RunWithOutcomesAsync` retains ordered successes/failures; `EvaluateJobsAsync` yields both items and continues; `RunAsync` records outcomes; cancellation stops; state-free/state-required matrix. |
| `Mocassin.Results.Tests/Evaluation/FormulaVectorTests.cs` (`FormulaVectorTests`) | Reads `tests/contracts/evaluation/formula-vectors-v1.json`; every shared case (including negative-charge `σ_norm`) matches expected values/units/null within documented tolerance; fails if the fixture manifest/formula mapping drifts. |
| `Mocassin.Results.Tests/Evaluation/RealSolverStateAcceptanceTests.cs` (`RealSolverStateAcceptanceTests`) | Real solver-produced `.mcs`/`.msr` pair from `tests/contracts/package-v1.msl`/`package-v1.msr` and `tests/contracts/job-folder/` evaluates expected summaries through `ResultPackage`/`JobContext`; `state-v1.mcs` is used only by `McsReaderTests`. |
| `Mocassin.Results.Tests/Evaluation/StreamingTests.cs` (`StreamingTests`) | 1,000-job package/result set: metadata queries and evaluation with bounded `MaxDegreeOfParallelism` do not load all state blobs; contexts are disposed; peak memory bound; cancellation. |
| `Mocassin.Cli.Tests/Collect/CollectCommandTests.cs` (`CollectCommandTests`) | Grammar/help/options; `--json` validates against generated `collect-v1` schema; human summary; mutually exclusive outcomes/counts, all-failed/mixed/all-invalid exit codes, missing-state with/without `NoSaving`, lock/force/dry-run/external/jobs diagnostics; `collect.*` event sequence and JSONL stderr; `.msl` untouched. |
| `Mocassin.Cli.Tests/Evaluate/EvaluateCommandTests.cs` (`EvaluateCommandTests`) | All 14 query names; `--where` valid/invalid expressions; `--jobs`/`--parallel` ranges; `--format` csv/json, parquet usage error; `-o` atomic/replace/missing parent; CSV metadata header/wide header/quoting/units; JSON validates `evaluation-v1` via existing `JsonSchemaAssert`; failure-first/middle/last with and without `-o` (partial file committed vs all-fail temp discarded), exit 0/5/1/2/3/6; `--include-vacancies`/`--yield-immobile`/coordination/mmcfe options; stdout/stderr separation. |
| `Mocassin.Cli.Tests/Evaluate/EvaluationOutputContractTests.cs` (`EvaluationOutputContractTests`) | For every one of the 14 queries, parses CSV and JSON output, validates JSON against `evaluation-v1.schema.json` with existing `JsonSchemaAssert`, checks CSV/JSON row identity, wide header order, `parameters` complete keys (including resolved `dir`/`resultsPath`/`parallel`/`outputPath`), per-quantity `units`, null/empty representation, and escaping/round-trip. |
| `Mocassin.Contracts.Tests/Results/ResultsDiagnosticDescriptorsTests.cs` (`ResultsDiagnosticDescriptorsTests`) | `RES001`–`RES012` unique/sorted/help anchors, composed into default catalog; update `DiagnosticCatalogTests`/`PackageDiagnosticDescriptorsTests` count expectations and `DiagnosticDocumentationTests`/`docs/reference/diagnostics.md`. |
| `Mocassin.Packages.Tests/SimulationPackage/FractionalPositionPayloadTests.cs` (`FractionalPositionPayloadTests`) | Writer emits finite `fractional` per P1 position; old package without it still reads; model signature/package-summary unchanged; payload schema/goldens/fixtures updated; `msl-v1` regenerated current and `amend-1-net10` byte-fixed old package preserved; coordination fail-closed old-package test. |
| `Mocassin.Cli.Tests/CommandLine/*` updates (`ReservedCommandReportsCli008AndExitsTwo`, `ReportContractTests`, schema tests) | `simulate`/`export` still reserved; `collect`/`evaluate` implemented; manifest now has 10 report schemas (`collect-v1`, `evaluation-v1`); every real CLI output validates against its schema using existing `JsonSchemaAssert`. |
| `Mocassin.Architecture.Tests` update | `Mocassin.Results` still has no `Packages`/`Compilation`/`Symmetry` reference; results folder structure policy passes. |

**Guard-removal evidence.** The named tests above must fail when their guard is removed: `A*B*C` non-cubic test
fails if the product is replaced by a sum; zero-field/time/charge tests fail if `min`/null guards are removed;
`Onsager` symmetry fails if one triangle is left empty; `.msr` binding tests fail if `package_signature` is not
checked; lock/concurrency tests fail if `.msr.lock` is not exclusive; collection transaction/atomic tests fail if a
failed collection can leave a partial new store or mutate the previous one; external-path/hash tests fail if
traversal/hash checks or same-read decoding are removed; `.mcs` validation/hash/disposal/cap tests fail if any rule
or ownership boundary is removed; negative-charge `σ_norm` vectors fail if the signed `z_s` substitution is
replaced; per-job failure-order and `-o` tests fail if a failure stops later jobs or commits/discards the wrong file.
The completion review may patch a tested guard in a scratch copy to prove the corresponding test fails.

**Focused commands during implementation** (from the repository root; narrowest affected project/class):

```sh
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~McsReaderTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~ResultPackageTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~JobContextTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~Collector
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~Evaluation
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~MmcfeEvaluationTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~NoStateMmcfeEvaluationTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~EvaluationFailureOrderTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~CoordinationTests
dotnet test src/dotnet/Mocassin.Cli.Tests/Mocassin.Cli.Tests.csproj -c Release --filter FullyQualifiedName~CollectCommandTests
dotnet test src/dotnet/Mocassin.Cli.Tests/Mocassin.Cli.Tests.csproj -c Release --filter FullyQualifiedName~EvaluateCommandTests
dotnet test src/dotnet/Mocassin.Cli.Tests/Mocassin.Cli.Tests.csproj -c Release --filter FullyQualifiedName~EvaluationOutputContractTests
dotnet test src/dotnet/Mocassin.Contracts.Tests/Mocassin.Contracts.Tests.csproj -c Release --filter FullyQualifiedName~ResultsDiagnosticDescriptorsTests
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter FullyQualifiedName~FractionalPositionPayloadTests
dotnet test src/dotnet/Mocassin.Architecture.Tests/Mocassin.Architecture.Tests.csproj -c Release
dotnet format Mocassin.slnx --verify-no-changes --include src/dotnet/Mocassin.Results
./tools/verify.sh docs --require
```

`./tools/verify.sh all --require` is run **once** at the final freeze after merging current `main`, not during
red/green iteration and not for this design freeze (this freeze runs `./tools/verify.sh docs --require` only).

## 8. Non-goals, risks, docs, dependencies, and open questions

### 8.1 Non-goals

See §1.2. This change adds no plots/reports/Parquet, no Python package, no GUI/dashboard, no solver or `.mcs`/
`mmcfe.db` schema change, no `.msl` schema-version bump or new table, and no `.msl`/job-folder mutation by collection or
evaluation.

### 8.2 Risks and mitigations

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Formula/unit errors (`σ/σ_norm/D_σ/H`, Onsager, MSD, MMCFE normalization) | Results builder; reviewer verifies | One internal physics helper, constants/units tested dimensionally, shared formula vectors including negative-charge `σ_norm`, analytic/property cases, explicit null guards; no duplicate formula in CLI; parity-matrix records the signed `σ_norm = σ_s/z_s` parity choice. |
| Large `.mcs` blobs / effective CLR cap | Results builder | Metadata-first SQL projections, lazy one-state-per-worker loading, bounded parallelism/disposal, `MaxEncodedBytes`/`MaxSingleArrayBytes` pre-scan clean `RES001`, 1 GiB embedded cap, `MaxEntriesPerJob` and `MaxLogBytes` bounds. |
| Reader lifetime / pinned buffers / file handles / TOCTOU | Results builder | Managed immutable arrays, no memory mapping/pinning, per-operation disposable connections/readers/handles; external state read once, hash and decode same bytes; disposal and same-read tests. |
| Collection races / partial writes / lock portability | Results builder; owner for platform-ci decision | Exclusive `.msr.lock` handle lock, single transaction, temp+fsync+atomic rename for new stores/external files, existing-store close+fsync(file+dir), concurrent-collector/fsync-failure tests; document local/POSIX locking; Windows behavior recorded. |
| Sharded-layout mismatch / legacy folders | Results + CLI builders | One shared shard resolver implementing ADR 0019; tests 999/1000/1001, width 5, sparse 1500, explicit `--io`, legacy `Job%05d` rejection; no per-job directories in new code. |
| Collection classification/exit ambiguity | Results builder; reviewer verifies | Mutually exclusive outcome table, exact `jobs[]` enums, exit precedence, `NoSaving`/declared-null rule, all-failed/mixed/missing-state tests. |
| MMCFE alignment/normalization, state-less runs, missing coordinates | Results builder; reviewer verifies | Overlap-graph fail-closed alignment, raw-histogram validation, `A*B*C` per-cell and two-state analytic tests; state-less path using package metadata + shard DB with real 19D `--no-state`/`NoSaving` fixture; additive `fractional` field with `amend-1-net10` fail-closed `RES012` test. |
| Cross-language drift (.NET/Python/Rust formats) | Builder + reviewer | Shared `formula-vectors-v1.json` manifest/fixture, real-writer/real-solver fixtures with recorded regeneration commands, `.mcs` canonical summary equality tests, contract manifest/schema freshness gate, keep `amend-1-net10`/`amend-2-pre-map` byte-fixed fixtures readable. |
| Contract change to `.msl` positions (additive) | Builder; owner | Optional member under ADR 0013, no version/signature change, old readers ignore, old packages fail closed only for coordination; `msl-v1` regenerated current, `amend-1-net10` retained and named; docs/README/SHA/payload index updated. |
| CLI output/report drift and partial-failure ambiguity | CLI builder | Complete per-query wide schema/`parameters`/`units`, registered `collect-v1`/`evaluation-v1` schemas, `JsonSchemaAssert` validation, per-query CSV/JSON round-trip tests, explicit per-job outcome/all-jobs/-o commit-discard rules and failure-order tests. |
| Test dependency scope / fixture reproducibility | Builder | `Mocassin.Results.Tests.csproj` adds existing centrally pinned `FsCheck.Xunit` (no new package version; dependency audit scope explicit); CLI uses existing `JsonSchemaAssert`; `package-v1` fixtures are real-writer/real-solver observations with recorded provenance/SHA and never hand-edited. |

### 8.3 Dependencies and API baselines

- No new NuGet package or version: `MessagePack` 3.1.12 and `Microsoft.Data.Sqlite` 10.0.14 are already referenced by
  `Mocassin.Results`; `System.Text.Json` and BCL crypto/streams are in-box; no EF Core, Parquet, or Rust/Python
  dependency. `Mocassin.Results.Tests.csproj` gains the already centrally pinned `FsCheck.Xunit` reference for the
  property tests (already used by `Core.Tests`/`Packages.Tests`/`Symmetry.Tests`); `Mocassin.Cli.Tests` uses its
  existing `JsonSchemaAssert` (no new schema test package). The dependency-manifest change triggers
  `GATE_DEPENDENCIES`/`tools/check_dependency_policy.py` over the changed test `.csproj` (and any contract manifest
  change); no package audit gap is introduced.
- Add new public API entries to `Mocassin.Results/PublicAPI.Unshipped.txt` and
  `Mocassin.Contracts/PublicAPI.Unshipped.txt` for every exact member/type in §2.2/§5.2/§5.3 (all concrete; no
  omitted signatures); no shipped API is removed or changed. Run `tools/update-api-baseline.sh` and
  `tools/check-api-compat.sh` for
  `tests/contracts/api-baseline/net11.0/Mocassin.Results.dll`/`Mocassin.Contracts.dll`; existing `PackageJobInfo`,
  inspector, and verifier APIs remain unchanged for compatibility.
- Generated contracts: add `collect`/`evaluation` report descriptors and `ReportConstants` entries to
  `contracts/manifest.json`/`tools/contracts/generate.py`; update `contracts/generated/schema/*.json`,
  `contracts/generated/constants/csharp/ContractVersions.g.cs`, and `contracts/generated/fixtures/descriptors.json`.
  Update manifest fixture entries: `state-v1` current (reader summary fixture only), `package-v1` current path
  `tests/contracts/package-v1.msl`, `results-v1` current path `tests/contracts/package-v1.msr`, `job-folder` current
  path `tests/contracts/job-folder`, and add `formula-vectors-v1` at
  `tests/contracts/evaluation/formula-vectors-v1.json`; all new/current entries include notes/provenance.

### 8.4 Normative, specification, documentation, and reference updates

The implementation commit updates these affected pages (the design note itself is deleted before the merge):

- **Always-code specifications:** `dev/docs/specifications/spec-20-state-reader-and-evaluation-api.md` (resolved
  collection layout and `Job%05d` rejection, exact API including state-free `PrimaryState`, options, additive
  `fractional`, `σ_norm = σ_s/z_s`, coordination bounds/options, MMCFE `--dir`/formula/SEM/caps, complete
  CSV/JSON/`parameters`/`units` contract, failure/exit/`-o` rules, Parquet deferral); `data-contracts.md` (§3.3
  additive `fractional` position member, §3.6 external path convention/previous-major note, §5.1
  `collect`/`evaluate` grammar/options/`--dir`, §5.7 `collect-v1`/`evaluation-v1` and complete row/parameters/units
  contract, §6 fixtures/provenance); `spec-22-python-analysis-api.md` (shared formula-vector manifest reference,
  not CLI row schema); `parity-matrix.md` (Results API and signed `σ_norm` parity note, no scientific correction),
  `architecture.md` result-layer details; `spec-19`/`spec-18` references updated only where fixture/provenance
  wording is affected (no format change).
- **Published reference/user docs:** `docs/reference/cli.md` (implemented `collect`/`evaluate`, full options,
  `--where`, complete per-query CSV/JSON row/units/parameters contract, failure/`-o` behavior, exit codes,
  reserved-command list, `.msr`/shard layout); `docs/reference/diagnostics.md` (`RES` table/anchors);
  `docs/reference/msl-format.md` (`fractional`); new `docs/reference/mcs-format.md` and
  `docs/reference/msr-format.md` (with previous-major fixture note: only v1 exists today, add fixture when v2
  exists); `docs/reference/index.md`/`file-layout.md`; `docs/user-guide/results.md`; `docs/glossary/index.md` only
  if a new scientific term is added (no new root `GLOSSARY.md` term is needed).
- **Status/process records:** `AGENTS.md` current-state paragraph/table and `README.md` status table mark Results API
  implemented (keep spec 21/22/28 listed as not implemented); `dev/docs/development/code-structure.md` adds the
  Results and CLI folder plan; `tests/contracts/README.md` and fixture-local READMEs document provenance and
  regeneration commands. No design note, review record, or change record is committed at merge.
- **Fixture roles and provenance (M-7/M-8 resolution):** `tests/contracts/packages/msl-v1/` is **regenerated as the
  current-major writer fixture** with the additive `fractional` member: update its `.msl`, `ceria-temperature-sweep.sha256`,
  `payloads/index.json` + extracted model payload, `package-summary-v1.json` (logical summary unchanged; regenerate),
  `README.md` (current amended writer; regenerate command
  `MOCASSIN_REGENERATE_PACKAGE_FIXTURES=1 dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter "FullyQualifiedName~RegeneratePackageFixture"`),
  and any hard-coded SHA tests. `tests/contracts/packages/amend-1-net10/` stays the named **byte-fixed pre-change
  package without `fractional`** and is used by `CoordinationTests.OldPackageWithoutFractionalFailsClosed` (`RES012`);
  `amend-2-pre-map/` also stays byte-fixed and pre-change.
  - `tests/contracts/package-v1.msl` is built by the real `.NET` writer from a small checked-in source project
    `tests/contracts/package-v1-source.mocprj` (derived from the ceria sample: at least one short KMC job, one short
    normal MMC job, and one MMC job with the built-in MMCFE extension config using small positive schedule values;
    exact authored settings recorded in `tests/contracts/package-v1/README.md`), with the documented regeneration
    command:
    `dotnet run --project src/dotnet/Mocassin.Cli -c Release -- build tests/contracts/package-v1-source.mocprj -o tests/contracts/package-v1.msl`.
    Its SHA-256 is recorded in `tests/contracts/package-v1.sha256`.
  - `tests/contracts/job-folder/` holds the real `mocassin-sim` shard directories for that package:
    `mocassin-sim --db tests/contracts/package-v1.msl --job <kmc-job> --io-root tests/contracts/job-folder` for the
    normal KMC job, and a real 19D `--extension builtin:mmcfe` run with `--no-state` (and, to cover authored
    `NoSaving`, a second job built with the `NoSaving` flag) writing only `<prefix>-mmcfe.db` plus logs/`solver.json`
    with no `.mcs`; exact job ids/commands are recorded in `tests/contracts/package-v1/README.md`.
  - `tests/contracts/package-v1.msr` is produced by the real collector from that shard directory:
    `dotnet run --project src/dotnet/Mocassin.Cli -c Release -- collect tests/contracts/package-v1.msl --dir tests/contracts/job-folder`
    (default results path `package-v1.msr`). Its bytes and the shard bytes are observations; the README records
    provenance, package signature, SHA, and the regeneration commands. `RealSolverStateAcceptanceTests` and
    `NoStateMmcfeEvaluationTests` pair `package-v1.msl`/`package-v1.msr`/`job-folder` (real solver-produced
    `.mcs`/`.msr`); `state-v1.mcs`/`state-v1-mmc.mcs` remain synthetic reader-summary fixtures used only by
    `McsReaderTests` and are never claimed to pair with a package.

### 8.5 Resolved open questions (reviewer answers incorporated)

All five design-review open questions are resolved; no open question remains for implementation:

1. **Additive `fractional` position member — keep.** Kept as the single additive optional `.msl` payload field under
   ADR 0013 with no version/signature change; `msl-v1` is regenerated as the current fixture and `amend-1-net10` is the
   named byte-fixed no-`fractional` fixture proving coordination `RES012`.
2. **`σ_norm` — resolved to original parity.** `σ_norm,s = MobilityToConductivity(u_s, 1, n_s) = u_s·1·n_s·e =
   σ_s/z_s` with signed `z_s`; negative charges yield negative `σ_norm`; `σ_norm,total` is the signed carrier sum;
   no scientific correction, recorded in spec-20/`parity-matrix.md`.
3. **`evaluation-v1`/`--dir` — accepted with fixes.** Envelope with complete rows/columns, full `parameters`
   (including resolved `dir`/`resultsPath`/`parallel`/`outputPath`), per-quantity `units`, and `--dir` for MMCFE shard
   lookup; all selected jobs are evaluated with explicit per-job outcomes and deterministic `-o` partial behavior.
4. **Fixture naming — resolved.** `tests/contracts/package-v1.msl`/`.msr` and `job-folder` are materialized as the
   current real-writer/real-solver fixtures; `packages/msl-v1/` is regenerated current-major and `amend-1-net10` is the
   byte-fixed pre-change fixture; README/SHA/payload-index/manifest statuses updated.
5. **Row/CSV contract — accepted with complete contract.** The `#` metadata header is used only with the complete
   34-column wide row schema, per-query row table, exact `parameters`, and quantity-keyed `units`; CSV/JSON rows are
   identical and round-trip tested for all 14 queries. Spec-22 continues to consume the shared formula-vector
   manifest, not this CLI row schema.
