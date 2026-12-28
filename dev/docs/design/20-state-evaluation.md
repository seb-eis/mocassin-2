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
3. **MMCFE database location.** `.msr` has no column for `mmcfe.db`. `evaluate` gains `--dir <jobs-root>` (default:
   the package directory) and resolves `<p>-mmcfe.db` through the same ADR 0019 shard resolver as collection.
4. **Evaluation outputs.** CSV is long-format with a documented metadata header; JSON is a versioned
   `evaluation-v1` envelope whose `rows` are the same long-format row objects. `parquet` is deferred and rejected as
   a usage error. `MmcfeEvaluation` returns one `MmcfeResult` per job with per-variant entries; SEM across samples
   is exposed through `MmcfeEvaluation.SummarizeSamples`.
5. **Fixtures.** The manifest's planned `tests/contracts/package-v1.msl`/`.msr` names are materialized as a small
   real-writer/real-solver pair; the existing `tests/contracts/packages/msl-v1/` canonical package-summary fixture
   stays unchanged as the writer golden.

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
  consume; new real-writer/real-solver `tests/contracts/package-v1.msl`/`.msr` and job-folder fixture; contract,
  API-baseline, and docs updates.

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
3. **20B — package/results access and model context** — additive `fractional` writer/mapper + package contract and
   fixture updates; `.msr` schema reader and binding validation; `ResultPackage`, `PackageInfo`, `ResultsInfo`,
   `JobQuery`, `JobInfo`, `JobContext`, `ParameterizedModel`, `SimulationModel`, `LatticeGeometry`,
   external-state reader; read-only/binding/model-cache/disposal tests.
4. **20C — collection and `.msr` persistence** — shard layout resolver, `solver.json` reader/hard-crash synthesis,
   state/log collection, external state files, `.msr.lock`, atomic new-store create, transactional batched upserts,
   idempotency/force/jobs/dry-run, `collect-v1` library request/summary; collection/lock/transaction/layout tests.
5. **20D — evaluation API** — `JobEvaluation<TResult>` bounded ordered pipeline, all evaluation classes and result
   types, MMCFE reader/WHAM evaluator, coordination geometry/limits, shared formula-vector fixture and
   `.NET` formula/acceptance/property tests; PublicAPI refresh.
6. **20E — CLI, docs, and final fixtures** — `collect`/`evaluate` command graph/bindings, reports and manifest
   schemas (`collect-v1`, `evaluation-v1`), CSV/JSON writers, CLI tests, `package-v1.msl`/`.msr`/job-folder
   regeneration, normative/spec/CLI-reference/diagnostics docs, AGENTS/README/parity/API-baseline updates; merge
   current `main`, run `./tools/verify.sh all --require` once at the final freeze.

### 1.4 Dependencies and land order

- **Spec 18** owns the `.mcs` schema, Rust `mocassin-state` validation, state hashes, and write points; this change
  reads `tests/contracts/state-v1.mcs`/`state-v1-mmc.mcs` and mirrors the Rust validation rules in .NET. No Rust
  change is planned; adding `fractional` to the `.msl` model payload leaves `.mcs` and `mocassin-state` untouched.
- **Spec 19** owns the ADR 0019 shards, `solver.json`, logs, exit codes, and `<p>-mmcfe.db`; this change reads those
  formats and must not alter solver output. The 19A/19B/19D fixtures and shard names are the collection source of
  truth.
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
that absence. Existing package payload decoding (`PackagePayloadDecoder`, `PackageReader`,
`PackageVerificationEngine`, `PackageJobReader`) stays in `Mocassin.Results.Packages.Internal` and is reused rather
than duplicated. The build-time `Mocassin.Packages.Parameterization.ParameterizedModel` (CompiledModel + values +
signature) is **not** imported or mirrored. `Mocassin.Results.Context.ParameterizedModel` is a read-only evaluation
view over the decoded `Mocassin.Contracts.Packages.ModelPayload` DTO plus validated geometry/index projections; it is
distinct by namespace and by construction (no compiler/parameterization dependencies).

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
    public string PackagePath { get; }
    public string ResultsPath { get; }
    public PackageInfo Package { get; }
    public ResultsInfo Results { get; }
    public IAsyncEnumerable<JobInfo> QueryJobsAsync(
        JobQuery query, CancellationToken cancellationToken = default);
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

namespace Mocassin.Results.Context;

public sealed class JobContext : IAsyncDisposable, IDisposable
{
    public JobInfo Info { get; }
    public ParameterizedModel Model { get; }
    public SimulationModel Simulation { get; }
    public LatticeGeometry Geometry { get; }
    public McsReader PrimaryState { get; }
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

namespace Mocassin.Results.Evaluation;

public abstract class JobEvaluation<TResult>
{
    protected JobEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null);
    protected ResultPackage Package { get; }
    protected JobQuery Query { get; }
    protected EvaluationOptions Options { get; }
    public IReadOnlyList<TResult> Result { get; }
    public Task<IReadOnlyList<TResult>> RunAsync(CancellationToken cancellationToken = default);
    public IAsyncEnumerable<TResult> EvaluateJobsAsync(CancellationToken cancellationToken = default);
    protected abstract TResult Evaluate(JobContext job);
    protected virtual void Prepare() { }
}

public sealed record EvaluationOptions
{
    public int MaxDegreeOfParallelism { get; init; } = 0; // 0 => min(processor count, selected jobs)
    public bool SkipVacancies { get; init; } = true;
    public bool YieldImmobile { get; init; } = false;
    public long MaxEntriesPerJob { get; init; } = 1_000_000;
    public McsReaderOptions StateReaderOptions { get; init; } = new();
}
```

`ResultStatus` is a public enum `Pending, Running, Completed, Failed, Cancelled, Aborted` with exact `.msr` string
mapping (`pending`, `running`, `completed`, `failed`, `cancelled`, `aborted`). `McsReader` returns empty read-only
lists for absent optional/KMC-fields-in-MMC, never `null`; `State` exposes the validated document with those
optional members normalized to empty immutable arrays. `ResultPackage.JobsRoot` is used only by MMCFE database
lookup; all other evaluations read `.msl` and `.msr` only.

### 2.3 Opening, read-only, binding, and hashing

- **`.msl` open.** `ResultPackage` opens the package with `Mode=ReadOnly`, `Cache=Private`, `Pooling=false`,
  `PRAGMA query_only=ON`, `PRAGMA foreign_keys=ON`, bounded busy timeout (5 s). It rejects a missing/non-file path
  before SQLite, a non-SQLite file, an unsupported `application_id`/`user_version`/`format_version`, a missing
  required table/column/index/schema_info key, and any `-wal`/`-shm` sidecar (`PKG` codes). It does not run
  `integrity_check` or decode every payload at open; `mocassin verify` remains the full structural check. The
  package header read is lightweight (schema_info, model/lattice/job count and max job id, model/lattice
  signatures).
- **Package SHA-256.** On open, stream the exact `.msl` bytes through `IncrementalHash`/`SHA256.HashData` and store
  the lowercase hex digest in `PackageInfo.Sha256`. For a large package this is streaming and does not load the
  package into memory. `.msl` is never opened writable and is byte-identical after every operation (tested).
- **`.msr` open.** `resultsPath` defaults to `Path.ChangeExtension(packagePath, ".msr")` (the package stem with
  `.msr`). Evaluation opens an existing `.msr` read-only (`Mode=ReadOnly`, `Cache=Private`, `Pooling=false`,
  `query_only=ON`, `foreign_keys=ON`); a missing file is an I/O error (CLI `CLI002`/3; API `ResultsException` with
  `RES005` and path). Reject `.msr` with a `-wal`/`-shm` sidecar, non-DELETE journal mode, missing required tables/
  columns/index/check constraints, unsupported `format_version` (current major; previous major if later defined),
  or malformed `schema_info` (`RES005`). Validate `schema_info.package_signature` equals `PackageInfo.Sha256` and
  `package_format_version` equals the package format version; mismatch is `RES006`/1, never a warning.
- **Read-only guarantee.** Every read uses a fresh read-only SQLite connection/reader and disposes it with the
  operation; no connection is retained across `await`, and no pinned/native buffer is used. No `-wal`/`-shm` file is
  created. `ResultPackage.DisposeAsync` marks the package disposed, clears its model cache, and rejects later
  operations with `ObjectDisposedException`; in-flight operations should be cancelled/finished before disposal.
- **Concurrency.** `ResultPackage` is safe for concurrent `QueryJobsAsync`, `LoadJobAsync`/`LoadModelAsync` calls
  until disposal: each operation owns its connection; the decoded-model cache is a bounded immutable dictionary keyed
  by `models.signature`. `LoadModelAsync(signature)` decodes once per signature and shares the immutable
  `ParameterizedModel`; `JobContext` does not dispose the cached model.
- **Error model.** Public API failures throw `ResultsException` with a stable `Code` (`PKG` for package structure,
  `RES` for results/state/collection, `CLI` only in the CLI layer), `JobId?`, `Path?`, and inner exception.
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
the cached `ParameterizedModel`, and the `.msr` row; it requires a present result row with a completed/failed/
aborted/cancelled state as needed. It resolves and verifies the state bytes before constructing `McsReader`s:

- **Embedded** (`*_storage='embedded'`): read the blob, require `run_state_sha256`/`prerun_state_sha256` non-null,
  compute lowercase SHA-256 and compare before decoding (`RES004` on mismatch/missing hash); decode with `FromBytes`.
- **External** (`*_storage='external'`): require `*_path` relative to the `.msr` directory, reject rooted paths,
  `..`, separators that escape, or a canonical path outside the `.msr` directory (`RES009`); read the file
  read-only, hash and compare, then decode with `McsReader.Open` (hash computed over exact bytes). Existing external
  files are never modified/deleted.
- **Absent state:** a job with no run state (null blob/path and null hash) has no `PrimaryState`; `LoadJobAsync`
  throws `RES010` with the job id. A job with only a pre-run state has no primary run state and throws `RES010`;
  `PreRunState` is non-null only for a collected KMC pre-run state. MMC has no pre-run state.
- **Binding validation** before the context is returned (`RES003`): state `metadata.jobId` equals `jobId`; `kind`
  matches the job kind; `modelSignature` equals the job's `models.signature` (the parameterized model signature);
  `latticeSize` equals `(lattice_a,lattice_b,lattice_c)`; `positionCount`/`particleCount` equal the model's
  `PositionCount`/`ParticleCount`; state `cellVectorsAngstrom` and particle charges/symbols/vacancy flags match the
  model within exact equality/tolerance (`1e-12` relative for cell vectors); KMC primary phase is `"run"`, KMC
  pre-run phase is `"prerun"`, MMC phase is `"run"`; pre-run/run `seedHash` agree when both exist. `seedHash` is
  not required to equal the package job seed because `mocassin-sim --seed` is a documented debug override; when
  `solver.json` is available collection cross-checks its `seedHash` against the state. State model signature
  `modelSignature` is not recomputed (the package writer treats `model_signature` as identity; evaluation uses the
  stored parameterized signature).

`JobContext.Dispose`/`DisposeAsync` disposes its owned `PrimaryState` and `PreRunState` readers and marks the
context disposed; property access after disposal throws `ObjectDisposedException`. Evaluation workers dispose each
context before yielding/loading the next job, so memory is bounded by `MaxDegreeOfParallelism` states, not job count.

### 2.5 Model/geometry context and the additive P1 fractional coordinate

`ParameterizedModel` exposes read-only validated DTO projections: parameterized signature (`models.signature`),
compiled `ModelSignature` identity string, particle count/charges/symbols/vacancy flags, cell vectors, P1 position
count/site count/positions (including additive `fractional` if present), environments, transitions mappings, and
simulation definitions. Construction validates the invariants evaluation relies on: particle table lengths/finite
charges; 3×3 finite non-singular cell matrix; `positions.Length == position_count` and ascending `P`
(`vector4 = [0,0,0,P]` base); particle ids in range; environment pair/cluster targets in range; transition
mappings/simulation indices in range; finite cell and movement vectors. Invalid `.msl` payloads are `PKG004`/
`PKG010`.

`SimulationModel` wraps the job's compiled `SimulationPayload` (selected by `JobPayload.simulation_index`) and its
resolved `JobPayload`: `Id`, `Kind`, `SimulationIndex`, active collection indices, tracker index lists, default
settings, and job settings (`JobPayload`). `LatticeGeometry` wraps [A,B,C], P, cell vectors, P1 fractional positions
(when present), and the linear-index mapping:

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
(`solverVersion`, `modelSignature`, `jobId`, `kind`, `phase`, ...). Vector fields are `[f64;3]` arrays
(`McsVector3` with a `MessagePackFormatter` writing/reading a 3-element array); the lattice is encoded/decoded as
`bin` (`byte[]`), never an int array. `metadata.rngState` is a `bin` of 64 bytes and is never logged.

```csharp
namespace Mocassin.Results.State;

public sealed record McsReaderOptions
{
    public long MaxEncodedBytes { get; init; } = 4_294_967_296; // matches Rust ReaderLimits default
    public int MaxDepth { get; init; } = 8;
}
```

`McsReader` uses `MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData)` (or a
source-generated resolver with the same security and map form) and a **bounded, non-allocating pre-scan** over the
stream/bytes before typed decode:

- top-level value must be a map with string keys; well-known duplicate keys (and duplicate keys generally where the
  reader sees them) are rejected; unknown keys are skipped/ignored for forward compatibility;
- maximum nesting depth is 8 (the schema nests ≤5), declared array/bin lengths cannot exceed the remaining encoded
  bytes, and the total encoded bytes are capped by `McsReaderOptions.MaxEncodedBytes` (default `4_294_967_296`,
  matching Rust `DEFAULT_READ_BYTES`; configurable);
- trailing bytes after the single document are rejected;
- `Open(path, options)` streams from a read-only `FileStream` through a counting limiter (no whole-file `byte[]`
  copy and no mapping/pinning), deserializes, then closes the file before returning; `FromBytes` deserializes the
  caller-owned memory and does not retain the input buffer. Both produce a fully owned, immutable document (managed
  arrays), with no pinned/native memory and no open file handle. `MaxEncodedBytes` is enforced for both; an encoded
  document above the cap is `RES001`/`McsErrorKind.SizeCap`. The >4 GiB/CLR array limit is a documented fail-closed
  error; no partial decode is returned.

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
section table. The 4 GiB workload is handled in memory; streaming decode from the file avoids a second whole-file
copy.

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

Expected files per job: `<prefix>-solver.json` (required for a normal row), `<prefix>-run.mcs` (required on success
unless `NoSaving`), `<prefix>-prerun.mcs` (optional KMC), `<prefix>-stdout.log` (optional), `<prefix>-stderr.log`
(optional), `<prefix>-mmcfe.db` (optional, never read by `collect` for `.msr`). `.bak` sidecars and unknown files are
ignored. **Legacy `Job%05d` folders are never read or considered:** if no expected file exists and
`<dir>/Job{jobId:D5}` exists, the job is `missing` with a diagnostic hint that the package uses the sharded layout;
there is no fallback. Collection never enumerates or deletes unrelated directories and never writes outside `.msr` and
its external-state directory.

### 4.2 `solver.json`, hard-crash synthesis, and status mapping

`<prefix>-solver.json` is parsed as UTF-8 JSON with unknown fields ignored; `format == "mocassin.solver"`;
`formatVersion` must be the current major (1; a future major is rejected, previous-major readers would use version-
specific handling); `jobId == selected job`; `exitCode` integer; `abortReason` in the `.mcs` vocabulary;
`wallTimeS`/`simulatedTimeS` finite non-negative; `state` is a map with `run` and `prerun` string-or-null relative
paths; each non-null path must be a bare relative file name inside the shard, equal to the expected
`<prefix>-run.mcs`/`<prefix>-prerun.mcs` (no `..`, no absolute path, no escaping); `seedHash` is lowercase 64-hex;
`createdUtc` is valid ISO-8601 UTC; optional `counters` is ignored if unknown/invalid? No: if present its integer
fields must be non-negative; optional `error` is a string. Invalid/unsupported `solver.json` is `RES008` and the job
is `invalid` (no row written). State paths declared null mean the corresponding state is absent even if an extra file
exists; a declared non-null path missing on disk is `invalid` (`RES008`).

Status mapping from a valid `solver.json`:

| `exitCode` | `abortReason` | `.msr.status` |
| --- | --- | --- |
| 0 | `completed` or `equilibrium` | `completed` |
| 18 | any valid terminal reason (typically `completed`) | `completed` (already complete; stored exit code 18) |
| 15 | `cancelled` or any | `cancelled` |
| 14 | `timeLimit` or `rateLimit` | `aborted` |
| 0 | `running` or `prerun` | not a terminal result: `skipped` with an informational diagnostic; no row |
| 10, 11, 12, 13, 16, 17, other non-zero | `error` or any | `failed` |
| any | `error` (even with exit 0) | `failed` |

For a `completed`/`cancelled`/`aborted`/`failed` row, `started_utc` is `null` (solver output records no job start
time), `completed_utc` is `solver.json.createdUtc` (normalized UTC), `wall_time_s` is `solver.json.wallTimeS`,
`error_message` is `solver.json.error` when present (for `failed`, otherwise null), and `updated_utc` is the
collection timestamp. `stdout` is the UTF-8 text of `<prefix>-stdout.log` when present (invalid UTF-8 decoded with
replacement; absent -> null). `<prefix>-stderr.log` is not stored (there is no column); it is read only to synthesize
a bounded error context on a hard crash.

**Hard-crash synthesis.** If `<prefix>-solver.json` is absent but any of `<prefix>-run.mcs`, `<prefix>-prerun.mcs`,
`<prefix>-stdout.log`, `<prefix>-stderr.log`, or `<prefix>-mmcfe.db` exists, the collector synthesizes a `failed`
result with `exit_code` parsed from the `Final => Summary : ERR_CODE=<int>` line of `<prefix>-stdout.log` if present
(else null), `completed_utc = null`, `wall_time_s = null`, `error_message` naming the missing summary and the parsed
`ABORT_REASON` or a bounded tail of `<prefix>-stderr.log`. Present `.mcs` files are still validated/hashed and stored
with the `failed` row when valid; a present but corrupt state makes the folder `invalid`. If no recognized file
exists, the job is `missing`. Folders for running jobs may race with collection; the shard contract has no lock, so
collection of an actively running job is documented as unsupported (collect after completion; spec-28 GUI only
reads completed folders). A state whose metadata `jobId`, `kind`, `modelSignature`, lattice dimensions, position/
particle counts, cell vectors/particle table, or phase disagrees with the package job is `invalid` (`RES003`), and
`solver.json.seedHash` must equal the state `metadata.seedHash` when both exist (`RES003`).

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
opened read-write only after validation of schema/version/package signature; updates run in a single transaction
(prepared statement batches of ≈100 rows inside that transaction) so a failure/cancellation leaves the previous
store intact; `last_collected_utc` and `updated_utc` use the collection timestamp from `TimeProvider`.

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
`<package-stem>.msr`. Collection validates everything before writing rows:

- **skip** when an existing row is unchanged and `--force` is absent. Unchanged compares the existing row's
  `status`, `exit_code`, `wall_time_s`, `completed_utc`, `error_message`, both state hashes, storage mode and path, and
  the `stdout` text (read from the existing row only after the scalar checks match; state blobs are never loaded for
  comparison because hashes suffice); `--external-states` that changes storage mode makes the row changed. `--force`
  always upserts the selected jobs. The status `skipped` also includes a valid `solver.json` still marked
  `running`/`prerun`.
- **counts:** `collected` (rows inserted/updated, or would-be in dry-run), `skipped` (unchanged or non-terminal
  running/prerun), `missing` (no recognized files), `invalid` (present files fail validation/binding/hash/schema;
  no row written), `failed` (valid solver result recorded with status `failed`; row written). A job with a valid
  `failed` result is `failed`, not `invalid`, and does not make the command fail.
- **diagnostics:** per-job `RES` diagnostics with job id in the message (reports have no UUID path for a job id);
  fatal `PKG`/`RES`/`CLI` diagnostics for package/binding/lock/I/O.
- **exit codes:** `0` when no `missing`/`invalid`; `5` when at least one job is collected or skipped and at least one
  is missing/invalid; `1` when none is collected/skipped (all missing/invalid) or package/binding invalid; `2`
  usage/option/`--jobs`; `3` I/O/missing input directory/lock contention (`CLI002`/`RES007`); `6` cancelled; `10`
  internal. `collect --json` prints one `collect-v1` report (`schemaVersion`, `kind:"collect"`, `ok`, `exitCode`,
  `summary`, `diagnostics`, `packagePath`, `packageSignature`, `packageFormatVersion`, `resultsPath`, `directory`,
  `dryRun`, `externalStates`, `jobSelection`, `counts{collected,skipped,missing,invalid,failed}`, and `jobs[]` with
  `jobId`, `outcome`, `status`, `message`), and stderr JSON Lines emits the existing `collect.started`,
  `collect.progress`, `collect.finished`, and `diagnostic` events with `schemaVersion=1`. Human mode writes a summary
  to stdout and diagnostics to stderr.
- **never touch `.msl` or job folders:** no write/rename/delete under `.msl` or `<dir>`; tests compare `.msl` bytes and
  shard file lists before/after.

## 5. Evaluation API and formulas

### 5.1 Base pipeline, purity, ordering, and options

`JobEvaluation<TResult>` selects jobs with its `JobQuery`, prepares once (`Prepare()`), then streams job results with
bounded parallelism (`MaxDegreeOfParallelism`, default `min(processor count, selected jobs)`, hard-capped 256; CLI
`--parallel 1..256`, explicit 0 is usage error). `RunAsync` materializes the result list and sets `Result`;
`EvaluateJobsAsync` yields in ascending job order using an order-preserving bounded buffer of at most
`2 * MaxDegreeOfParallelism` completed results. Each worker loads one `JobContext`, checks cancellation before/after
loading and around `Evaluate`, calls the pure synchronous `Evaluate(JobContext)` (which must not mutate the context),
and disposes the context before moving on; memory is bounded by worker count × state size. A failure throws
`ResultsException` with the job id context; no sync-over-async and no `Task.Result`. `EvaluateJobsAsync` yields only
successful results and throws on a job failure (CLI catches and records a diagnostic; partial rows already written may
remain on stdout or a temp output is discarded).

`EvaluationOptions`: `MaxDegreeOfParallelism` (above), `SkipVacancies` default **true**, `YieldImmobile` default
**false**, `MaxEntriesPerJob` default 1,000,000 for coordination/static tracking (`RES011` when exceeded),
`StateReaderOptions`, and query-specific options (`CoordinationOptions`, `MmcfeOptions`). Semantics:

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
counts still work.

### 5.2 Evaluation classes, result types, formulas, units, and guards

All result records include `JobId`; query-specific records add the fields below. `Vector3D` is a public
`readonly record struct (double X, double Y, double Z)` with a magnitude helper; JSON/CSV serialize components as
plain numbers or named columns.

| CLI query | Evaluation class | Result and fields (units; guards) |
| --- | --- | --- |
| `particle-count` | `ParticleCountEvaluation` | `ParticleCountResult { JobId, ImmutableArray<ParticleCountEntry> Particles (ParticleIndex, Symbol, Charge, IsVacancy, Count), long Total }`. Counts every lattice particle index including void (0); `Total = A*B*C*P`; `Count`/`Total` counts (unitless/`1`). |
| `lattice-meta` | `LatticeMetaEvaluation` | `LatticeMetaResult { JobId, int A,B,C,P; int UnitCellCount // A*B*C; double? UnitCellVolumeM3, SupercellVolumeM3; double TemperatureK, ElectricFieldVm; Vector3D ElectricFieldDirection; double SimulatedTimeS; SimulationKind Kind }`. `V = |det(cell)|·A*B*C·1e-30`; null if geometry invalid. |
| `ensemble-meta` | `EnsembleMetaEvaluation` | `EnsembleMetaResult { JobId, double? VolumeM3, long TotalParticles, ImmutableArray<EnsembleMetaEntry> Species }`; entry has `ParticleIndex`, `Symbol`, `Charge`, `IsVacancy`, `long LatticeCount`, `double? LatticeDensityM3`, `long TrackedCount`, `double? TrackedDensityM3`; density = count/V (m^-3); void excluded from species rows; options apply. |
| `displacement` | `DisplacementEvaluation` | `DisplacementResult { JobId, ImmutableArray<EnsembleDisplacementEntry> Species, EnsembleDisplacementEntry Total }`; entry `{ string Ensemble, int? ParticleIndex, string? Symbol, double? Charge, bool? IsVacancy, long N_s, Vector3D? SumM, double? RadialSumM, Vector3D? MeanM, double? MeanRadialM }`. Per mobile-tracker per-particle `d_i` (metres): `R_s = Σ d_i`, `R_radial,s = Σ |d_i|` (sum of lengths), means divide by `N_s`; null when `N_s=0`/nonfinite. `Total` is carrier ensemble (or all selected species? carrier per §5.1). Units m. |
| `msd` | `SquaredDisplacementEvaluation` | `SquaredDisplacementResult { JobId, ImmutableArray<SquaredDisplacementEntry> Species, SquaredDisplacementEntry Total }`; entry `{ Ensemble, ParticleIndex?, ..., long N_s, Vector3D? SquaredSumM2 (R²_x,R²_y,R²_z), double? RadialSquaredSumM2, Vector3D? MeanSquaredM2, double? MeanRadialSquaredM2 }`. `R²_{s,x}=Σ d_{i,x}²`, etc.; `R²_radial=Σ(d_x²+d_y²+d_z²)`; means /N_s; origin-based cumulative MSD. Units m². |
| `diffusion` | `DiffusionEvaluation` | `DiffusionResult { JobId, ImmutableArray<DiffusionEntry> Species, DiffusionEntry Total }`; entry `{ Ensemble, ParticleIndex?, ..., long N_s, double? MsdX,Y,Z,MsdTotal (m²), double? Dx,Dy,Dz,DTracer,DM2PerS }`. `MSD_x=R²_x/N_s`, `MSD_total=R²_radial/N_s`, `D_x=MSD_x/(2t)`, `D_y`, `D_z`, `D_total=MSD_total/(6t)`; `t<=0`/nonfinite/N_s=0 -> null. Units m² and m²/s. |
| `mobility` | `MobilityEvaluation` | `MobilityResult { JobId, ImmutableArray<MobilityEntry> Species, MobilityEntry Total }`; entry `{ Ensemble, ParticleIndex?, Symbol?, Charge?, IsVacancy?, N_s, double? DensityM3, double? MobilityM2PerVs, double? ConductivitySPerM, double? DSigmaM2PerS, double? HavenRatio, double? SigmaNormSPerM, double? MigrationRateHz }`. Formulas below. |
| `transition-mobility` | `TransitionMobilityEvaluation` | `TransitionMobilityResult { JobId, ImmutableArray<TransitionMobilityEntry> Trackers }`; entry `{ GlobalTrackerIndex, TransitionIndex, ParticleIndex, Symbol?, Charge?, IsVacancy?, long N_s, Vector3D? DisplacementM, double? RadialDisplacementM, Vector3D? MeanDisplacementM, double? MobilityM2PerVs, double? ConductivityContributionSPerM }`. One global tracker isolates one transition contribution; `mean = d_g/N_s`; same field/time/charge/N guards; units as named. |
| `correlation` | `CorrelationEvaluation` | `CorrelationResult { JobId, ImmutableArray<CorrelationEnsemble> Ensembles, ImmutableArray<double?> SelfSquaredSumsM2, ImmutableArray<double?> SelfMeansM2, ImmutableArray<ImmutableArray<double?>> PairSumsM2, ImmutableArray<ImmutableArray<double?>> PairMeansM2 }`; `Ensembles` descriptors `{ParticleIndex, Symbol, Charge, IsVacancy, N_s}`; `SelfSquaredSumsM2[i] = R_iR_i = SelfSq_i`; `SelfMeansM2[i] = SelfSq_i/N_i`; `PairSumsM2[i][j]` is `Distinct_i` on the diagonal and `Cross_ij` off-diagonal; `PairMeansM2[i][i] = Distinct_i/(N_i(N_i-1))` (or `null`, `N_i<2`) and `PairMeansM2[i][j] = Cross_ij/(N_iN_j)` (or `null`, zero count); all matrices full symmetric `N×N`; units m². |
| `onsager` | `OnsagerEvaluation` | `OnsagerResult { JobId, ImmutableArray<CorrelationEnsemble> Ensembles, ImmutableArray<ImmutableArray<double?>> L }`; full symmetric `N×N` matrix, units `1/(J·m·s)`. |
| `static-tracking` | `StaticTrackingEvaluation` | `StaticTrackingResult { JobId, ImmutableArray<StaticTrackerEntry> Entries }`; entry `{ int TrackerIndex, int CellA,CellB,CellC,Position, int ParticleIndex, string Symbol, double Charge, bool IsVacancy, Vector3D FractionalDisplacement, Vector3D? VelocityMps, double? SpeedMps }`; `v = ToCartesian(d)/t`; t<=0 -> null; MMC/no trackers -> empty. |
| `jump-statistics` | `JumpStatisticsEvaluation` | `JumpStatisticsResult { JobId, ImmutableArray<JumpTrackerStatistics> Trackers }`; entry `{ GlobalTrackerIndex, ParticleIndex, TransitionIndex, ulong AcceptedCount, ulong AttemptCount, double? EstimatedJumpCount, double? MigrationRateAcceptedHz, double? MigrationRateEstimatedHz, JumpBarrierHistogram Edge, PositiveConfiguration, NegativeConfiguration, TotalBarrier }`; histogram `{ MinEv, MaxEv, BinWidthEv, ImmutableArray<ulong> Bins, Underflow, Overflow, GetEntries() }`; entries `(EnergyEv=left edge, Count)`. |
| `coordination` | `CellSiteCoordinationEvaluation` (mode `cell`, default) / `LocalSiteCoordinationEvaluation` (mode `local`) | `CoordinationResult { JobId, ImmutableArray<CoordinationEntry> Centers }`; entry `{ int? SiteIndex (cell mode), int? CellA,CellB,CellC,Position (local), int CenterParticleIndex, string Symbol, long NumberOfCenters, double CoordinationNumber, ImmutableArray<CoordinationShell> Shells, ImmutableArray<CoordinationSpeciesCount> SpeciesCounts }`; shell `{ int ShellIndex, double DistanceAngstrom, double CountPerCenter, ImmutableArray<CoordinationSpeciesCount> SpeciesCounts }`; sorted by distance. Units Å and dimensionless counts. |
| `mmcfe` | `MmcfeEvaluation` | `MmcfeResult { JobId, ImmutableArray<MmcfeVariantResult> Variants }`; `MmcfeVariantResult { Variant, TemperatureK, UnitCellCount, double? FreeEnergyEvPerCell, double? MeanEnergyEvPerCell, double? EntropyEvPerKPerCell, int AlphaSamples }`; exact MMCFE/SEM definitions in §5.3. |

**Mobility/conductivity per species and total (ADR 0012/18C):**

```text
u_s            = (<R>_s · ê) / (|E| · t)                          [m²/(V·s)]
σ_s            = u_s · z_s · n_s · e                               [S/m]
D_σ,s          = σ_s · k_B T / (n_s · (z_s e)²)                   [m²/s]
H_s            = D_tracer,s / D_σ,s                               [1]
σ_norm,s       = σ_s / |z_s|                                      [S/m, normalized to |z|=1]
D_σ,total      = σ_total · k_B T / Σ_carriers (n_s (z_s e)²)      [m²/s]
H_total        = D_tracer,total / D_σ,total                       [1]
σ_total        = Σ_carriers σ_s                                   [S/m]
σ_norm,total   = Σ_carriers σ_norm,s                              [S/m]
MigrationRate_s= MCS_s / (t · N_s)                                [s⁻¹]
```

`D_tracer,s = MSD_total,s/(6t)` from the same origin-based MSD; `Total` uses the carrier-only mobile-tracker
accumulator as in 18C (`D_tracer,total`, `<R>_total`, `MCS_total` over carrier species). `σ_norm,s` is the species
conductivity with charge magnitude normalized to 1 while preserving drift sign (`σ_s/|z_s|`); for `|z|=1` it equals
`σ_s`; `σ_norm,total` sums carriered normalized values. Guards return `null` (never `Infinity`/`NaN`): `|E| <= 0`
or non-finite, `t <= 0` or non-finite, `T <= 0`/non-finite, `N_s == 0`/density `<= 0`/non-finite, carrier is void/
vacancy/neutral (`z == 0`), `N_s == 0`, zero/non-finite denominator, or non-finite result. `σ_total` is `null` if
field/time invalid or no carrier has a non-null `σ_s`; it is the sum of valid tracked carrier `σ_s` (if any tracked
carrier has a null `σ_s`, total is `null`, matching 18C); `D_σ,total` requires a non-null `σ_total`, `T>0`, and a
positive finite denominator; `H_s`/`H_total` require both `D_tracer` and `D_σ` non-null/non-zero finite. Vacancies
and neutral species are reported per species with movement/diffusion and null charge transport (unless
`SkipVacancies` omits vacancies). Negative charges use the signed `z_s` in `σ_s` (drift and charge signs cancel to a
positive conductivity) and `|z_s|` in `σ_norm`.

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
histogram's `particleIndex` (KMC species; null rate for `t<=0`/`N_s=0`/non-finite; estimated count is null if
`K_norm`/`T` invalid, though reader validates positive). Underflow/overflow are evaluated at their boundary edge as
documented boundary approximations and are never silently dropped. `GetEdgeEntries`, `GetPositiveConfigurationEntries`,
`GetNegativeConfigurationEntries`, `GetTotalBarrierEntries` return `(EnergyEv, Count)` bin arrays (all 1000 bins);
underflow/overflow are separate properties. This deliberately differs from the original rejected-only logging;
both attempt and accepted data are exposed.

**Static tracking:** validate model `static_trackers_per_cell == P·(particle_count-1)` and
`static_tracker_mapping` dense `[position][particle]` (offset >=0 for non-void). Static tracker index is
`cell_index·static_trackers_per_cell + offset`, with cell decomposition in row-major `a,b,c` order. For each cell,
position, non-void particle with a tracker offset, build the entry with 4D supercell position `(cellA,cellB,cellC,P)`,
`FractionalDisplacement = staticTrackers[index]` (fractional) and `Velocity = ToCartesian(displacement)/t` (m/s) if
`t>0` and finite, else `null`. Entries are ordered by tracker index; there is no field normalization or mobility.
Large output is bounded by `MaxEntriesPerJob` (`RES011`).

**Coordination:** requires the additive P1 fractional positions (§2.5); absent geometry fails closed (`RES012`).
`CoordinationOptions { double MaxDistanceAngstrom = 4.0; CoordinationAggregation Mode = CellSite; double DistanceToleranceAngstrom = 1e-5 }`.
For a center at a supercell position `(cell, P)` with center particle `c != 0`: enumerate target P1 positions `P'`
and integer cell offsets whose periodic image distance from the center in Å is `>0` and `<= MaxDistanceAngstrom`
using the cell vectors and fractional positions; wrap each target image cell into `[0,A)×[0,B)×[0,C)` to read the
target particle from the lattice; skip void target particles; map target particles by compiled particle index.
Distances are computed in Å (`|ToCartesianAngstrom(frac(P')+offset-frac(P))|`). Sort by distance and group shells
whose distances are within `DistanceToleranceAngstrom`; shell distance is the mean distance of its members, shell
counts are total neighbor counts per target particle index and total; `CN = total neighbor count / NumberOfCenters`.
`CellSiteCoordinationResult`: group centers by `(site_index, center particle)`, skip void centers, `NumberOfCenters`
is the number of supercell centers in the group, shells are averaged per center (shell count = total count /
NumberOfCenters); output sorted by site index, center particle, shell distance. `LocalSiteCoordinationResult`: one
row per non-void supercell center `(cellA,cellB,cellC,P,centerParticle)` with `NumberOfCenters=1`; sorted by linear
position then center particle; bounded by `MaxEntriesPerJob`. Both output sorted shells with target species counts;
`SkipVacancies` applies to target/center vacancy species? Vacancy *flag* particles are skipped only if
`SkipVacancies=true` from species counts/center groups; void always skipped. Local coordination is large and documented
as limited/streamable through the CLI CSV writer.

### 5.3 MMCFE free energy (Wang–Landau / Valleau–Card normalization)

`MmcfeEvaluation` resolves `<prefix>-mmcfe.db` through `ResultPackage.JobsRoot` and the ADR 0019 shard layout (or
explicit shard form) and opens it read-only (`Mode=ReadOnly`, `Cache=Private`, `query_only=ON`, `foreign_keys=ON`,
no sidecars, DELETE journal), accepting schema `format_version` 1 (current; previous-major when defined). It never
reads legacy `mmcfelog.db`. It validates tables/columns/constraints and every row it consumes: `mmcfe_runs.job_id ==
jobId`, status must be `completed` (otherwise `RES012`; failed/cancelled/incomplete runs are not silently
evaluated), `variant` unique per job, `seed_hash` present, alpha rows contiguous `alpha_index 0..alpha_count`
(exactly `alpha_count+1` rows), row `alpha` matches the schedule grid from `(alpha_min,alpha_max,alpha_count)`,
`bin_count == histogram.Length == log_dos.Length`, `histogram`/`log_dos` are MessagePack arrays of the expected
types, `cycles` equals the sum of histogram bins + underflow + overflow, energies/alpha finite, `energy_min_ev <
energy_max_ev` finite, and `log_dos` matches the stored formula: for occupied bins `ln(count) +
alpha·E_b/(k_B_eV·T_job)` (where `E_b = energy_min_ev + b·(energy_max_ev-energy_min_ev)/bin_count`), finite and
within `1e-9·(1+|expected|)`; empty bins must be `-inf`; any mismatch is `RES012`. The raw histogram is authoritative;
stored `log_dos` is validated and used as the per-alpha log-DOS estimate (or recomputed identically). For a valid
job the result is one `MmcfeResult` with one `MmcfeVariantResult` per completed variant in ascending `variant` order,
with nullable `F/U/S` fields only if the variant cannot yield a finite value; a job with no completed variant is
`RES012`.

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
   `UnitCellCount = N_cells`, `TemperatureK = T`, `Variant`, `EnergyEvPerCell` curve (optional). Use compensated
   sums and `Math.Exp`/log-sum-exp; no non-finite outputs (`RES012` if no occupied bins or invalid temperature).
   Per-defect variants are independent `mmcfe_runs` rows; one result record is emitted per completed variant in
   ascending `variant` order.
5. **SEM over samples.** `MmcfeEvaluation.SummarizeSamples(IEnumerable<MmcfeVariantResult> results)` (public helper)
   groups completed variant results by `(Variant, TemperatureK, UnitCellCount)` (callers that aggregate across
   packages include the model signature in their grouping) and returns `ImmutableArray<MmcfeSampleSummary>` with
   `Variant`, `TemperatureK`, `UnitCellCount`, `SampleCount`, arithmetic `MeanFreeEnergyEvPerCell`/
   `MeanEnergyEvPerCell`/`MeanEntropyEvPerKPerCell`, and standard errors of the mean (`sampleStdDev / sqrt(n)` with
   `n-1` denominator; `null` for `n<2`) `Sem*`. This is the spec-20 “SEM over samples” surface; spec-21/28 may reuse
   it. The per-job evaluator itself returns per-variant `MmcfeVariantResult` records inside `MmcfeResult`.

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
  output units are declared per field/row.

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
  (`evaluate` uses `--dir` only for MMCFE shard lookup; it is accepted for all queries and recorded in parameters).
  `-o` in `evaluate` writes the output atomically (temp in the target directory, fsync, rename) and replaces an
  existing derived output; missing parent/directory target is `CLI002`/3; with `-o` success writes data to the file
  and nothing to stdout.
- `--format csv|json` defaults to `csv`; `parquet` is rejected as a usage error with a hint that it is deferred.
  `evaluate` has no `--json` alias; `--format json` selects the JSON document. `collect --json` is the existing
  report-family single JSON object; with `--json` stderr is JSON Lines only (`collect.*`/`diagnostic` events) and
  human progress is suppressed. `evaluate` writes diagnostics/progress to stderr, never mixing them into stdout
  data; a human progress line may be suppressed with `--format json` to keep stderr readable? Keep diagnostics on
  stderr always.
- `--where` uses a safe, non-evaluating conjunction grammar (no arbitrary code, no `eval`): whitespace-separated or
  `&&`/`and`-joined clauses; each clause is `field op value` where `field` ∈ `kind|collection|config|temperature|
  field|status`, `op` ∈ `=|!=|<|<=|>|>=` (`=`/`!=` for strings, all for numeric temperature/field), numeric values
  invariant-culture finite numbers, string values bare or double-quoted with `\"`/`\\` escapes, `kind` ∈ `kmc|mmc`,
  `status` ∈ result statuses. Multiple clauses on the same field form a conjunction (`temperature>=700 &&
  temperature<=1100`). Invalid field/operator/literal/quoting is `CLI001`/2 before opening the package.
- `--jobs` shares the build range parser/validator/normalizer (`all`, `N`, `A-B`, comma lists, mixed; zero,
  negative, descending, empty, out-of-range/unknown package id are `CLI005`/2); selection is resolved against
  package ids after opening/validating the package; syntax is validated before package open.
- `--parallel` accepts `1..256`; explicit `0` is `CLI001`/2; default is `min(processor count, selected jobs)`.
- `--include-vacancies` sets `SkipVacancies=false`; `--yield-immobile` sets `YieldImmobile=true`; default options
  match §5.1. `--coordination-mode` defaults `cell`; `--max-distance` is a finite positive Å value, default `4.0`,
  valid only with query `coordination` (usage error otherwise); `--temperature` is a finite positive K value valid
  only with `--query mmcfe` (default job temperature). `--query` must be one of the 14 names in §5.2; unknown is
  `CLI001`/2.

### 6.2 Output contracts (`evaluation-v1` and CSV)

Both formats encode the same long-format rows. A row has fields (JSON camelCase / CSV snake_case): `jobId`/`job`,
`collection`, `config`, `kind`, `temperatureK`/`temperature_k`, `electricFieldVm`/`electric_field_vm`, `particle`,
`direction`, `value`, `unit`, `ensemble`, `transition`, `site`, `position`, `cellA`/`cell_a`, `cellB`/`cell_b`,
`cellC`/`cell_c`, `variant`, `shell`, `distanceAngstrom`/`distance_angstrom`, `quantity`, `status`. Applicable fields
are populated; non-applicable fields are `null` (JSON) / empty (CSV); `value` is `null`/empty for `n/a` (never NaN/
Inf/negative zero). Every `value` has a unit string (`1` for counts/ratios, `m`, `m²`, `m/s`, `m²/s`, `m²/(V·s)`,
`S/m`, `Hz`, `Å`, `eV/cell`, `eV/K/cell`, `1/(J·m·s)`, `K`, `V/m`, `s`). `status` is the result status; diagnostics
carry job ids.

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
  "parameters": { "where": null, "jobs": "all", "parallel": 0, "includeVacancies": false, "yieldImmobile": false, "coordinationMode": null, "maxDistanceAngstrom": null, "temperatureK": null },
  "units": { "diffusion": "m²/s", "msd": "m²" },
  "columns": ["jobId", "collection", "config", "particle", "direction", "value", "unit", "quantity"],
  "rows": []
}
```

The shared envelope fields (`schemaVersion`, `kind`, `ok`, `exitCode`, `summary`, `diagnostics`) follow the report
family; `rows` is always present (possibly empty); `parameters` records the effective options (including the
resolved `where` text and fixed option values); `units` maps each query quantity to its unit. JSON is camelCase,
invariant shortest round-trip numbers, two-space indentation, `\n`; a `-o` file is written atomically and stdout is
streamed only when no `-o` is given. The writer streams rows in job order and closes the JSON object even on a
partial per-job failure so the document remains valid; if writing fails/cancels, stdout may contain a closed partial
document and exit is non-zero.

CSV is UTF-8 with `\n`, RFC 4180 quoting for comma/quote/newline, an invariant metadata header block, then one
long-format header row and rows:

```text
# format=mocassin.evaluation.csv
# formatVersion=1
# query=<name>
# parameters=<compact JSON of the parameters object>
# units=<compact JSON of the units object>
job,collection,config,particle,direction,value,unit,kind,temperature_k,electric_field_vm,ensemble,transition,site,position,cell_a,cell_b,cell_c,variant,shell,distance_angstrom,quantity,status
```

CSV rows preserve the same row order and values as JSON; `parameters`/`units` are in the `#` metadata header (readers
skip leading `#` lines), and job metadata/units are also columns. Tests assert CSV/JSON rows agree after parsing.

### 6.3 Exit codes, errors, and docs

- `collect`: 0/5/1/2/3/6/10 per §4.5; `RES` diagnostics for per-job/state/lock/binding issues, `PKG` for package
  issues, `CLI002`/`CLI005`/`CLI006`/`CLI007` for I/O, jobs, cancel, internal.
- `evaluate`: 0 all selected jobs evaluated; 5 partial (some rows and some per-job failures/missing results);
  1 no rows and per-job data failure or invalid package/results binding; 2 usage/`--where`/`--query`/`--jobs`/
  option range; 3 missing/unreadable package or `.msr` or output path; 6 cancelled; 10 internal. Per-job failures
  are `RES010` (no result/state), `RES003`/`RES004`/`RES012` (binding/hash/MMCFE/coordination geometry) with job id in
  the message; package issues `PKG`, result-store issues `RES005`/`RES006`.
- New diagnostics are registered in `Mocassin.Contracts.Results.ResultsDiagnosticCodes`/`Descriptors` with stable
  codes `RES001`–`RES012` (see §8.4/docs), sorted/unique and composed into the default `Mocassin.Packages`
  `DiagnosticCatalog`; `docs/reference/diagnostics.md` is updated in the same change. No existing `PKG`/`CLI` code is
  redefined; `CLI008` no longer applies to `collect`/`evaluate`.

## 7. Tests and focused verification

All tests use real writers/temporary files/real SQLite; no domain mocks. New/changed test files and classes:

| Area / test class (project/file) | Assertions |
| --- | --- |
| `Mocassin.Results.Tests/State/McsReaderTests.cs` (`McsReaderTests`) | Read `state-v1.mcs`/`state-v1-mmc.mcs`, canonical summary equals `state-v1*.json`; KMC/MMC optional-field rules; unknown fields ignored; format/version/trailing/truncated/corrupt MessagePack rejected; every validation rule (lattice length, particle index, tracker lengths, mobile permutation, 1000-bin histogram, non-finite, missing wallTime, units/RNG/abort) rejected with field context; `FromBytes`/`Open` equality, no retained file handle, `ObjectDisposedException`, `MaxEncodedBytes` cap, hash verification via `JobContext`. |
| `Mocassin.Results.Tests/Packages/ResultPackageTests.cs` (`ResultPackageTests`) | `.msl` and `.msr` read-only, no `-wal`/`-shm`, `.msl` bytes unchanged; default results path; package signature/format binding mismatch rejected (`RES006`); missing/corrupt `.msr`/schema/version; model cache by signature; disposal guards. |
| `Mocassin.Results.Tests/Packages/JobQueryTests.cs` (`JobQueryTests`) | Metadata-first filters on kind/collection/config/inclusive temperature/field/status/MCSP/job id; merge join by job id; null result for uncollected jobs; blob/projection laziness (query succeeds with corrupt/large state blobs never loaded); `length(run_state)` projection; 1,000-job streaming memory stays bounded; cancellation. |
| `Mocassin.Results.Tests/Packages/JobContextTests.cs` (`JobContextTests`) | Load real built package + collected `.msr`; binding checks for jobId/kind/modelSignature/lattice/position/particle/cell/phase/seed cross-check; embedded/external state hash mismatch/missing (`RES004`/`RES009`); external path escape; `PrimaryState`/`PreRunState` disposal and context guard; model shared across jobs. |
| `Mocassin.Results.Tests/Collection/CollectorLayoutTests.cs` (`CollectorLayoutTests`) | 999/1000/1001 bucket names, width 4→5, sparse 1500, explicit-shard form, ambiguous both-layout rejection, legacy `Job%05d` never read with hint; `solver.json` path validation; unknown fields ignore; future major reject. |
| `Mocassin.Results.Tests/Collection/CollectorTests.cs` (`CollectorTests`) | Normal/error/status mapping (0/18/14/15/10-17/error), hard-crash synthesis from logs/partial states, missing/invalid/failed/collected/skipped counts, never deletes folders or mutates `.msl`, writes only `.msr`/external files, `--jobs`/`--force`/`--dry-run`/`--external-states`, idempotent skip and changed re-collection, transaction rollback leaves old `.msr` intact, `.msr` schema_info/last_collected_utc, cancellation leaves no partial new store. |
| `Mocassin.Results.Tests/Collection/CollectorLockAndExternalStateTests.cs` (`CollectorLockAndExternalStateTests`) | Exclusive `.msr.lock` rejects a concurrent collector (`RES007`) and releases on success/failure/cancel; external files are relative/content-named/atomic/hash-verified, embedded 1 GiB cap configured smaller forces external, orphan files ignored, no writes to job folder. |
| `Mocassin.Results.Tests/Evaluation/EvaluationMetaTests.cs` (`EvaluationMetaTests`) | Particle counts include void; `lattice-meta` uses `A*B*C` on a non-cubic cell (2×3×4=24, not 9), volume/units; ensemble lattice vs tracked density; options. |
| `Mocassin.Results.Tests/Evaluation/DisplacementDiffusionTests.cs` (`DisplacementDiffusionTests`) | Analytic 1D/3D random walks; `R`, radial sum, R², MSD, diffusion identities and units; origin-based cumulative MSD; zero time/N_s/empty guards; property tests (FsCheck) for identities/non-negativity/order; negative-zero normalization. |
| `Mocassin.Results.Tests/Evaluation/TransportTests.cs` (`TransportTests`) | Hand calculations for per-species/total `u/σ/D_σ/H/σ_norm/migration`; Nernst–Einstein identity `σ = n q² D_σ/(k_B T)`; negative charges, polarons; neutral/vacancy excluded from carrier total; zero field/time/charge and invalid T/density nulls (no NaN/Inf); `SkipVacancies`/`YieldImmobile`; cancelling ensembles kept. |
| `Mocassin.Results.Tests/Evaluation/TransitionMobilityTests.cs` (`TransitionMobilityTests`) | Single global tracker isolates one transition contribution; per-transition mean/mobility/σ; zero-field/time/N_s/charge guards; globalTrackerIndex keying independent of array order. |
| `Mocassin.Results.Tests/Evaluation/CorrelationOnsagerTests.cs` (`CorrelationOnsagerTests`) | Known two-particle and three-species cases; full symmetric matrices both triangles; pair means with `N_i(N_i-1)`/`N_iN_j` denominators; diagonal Onsager `|Δ|²` and cross terms; units `1/(J·m·s)`; zero-time/volume/temperature guards; cancelling ensembles retained; property symmetry. |
| `Mocassin.Results.Tests/Evaluation/StaticTrackingTests.cs` (`StaticTrackingTests`) | Tracker index→(cell,position,particle) mapping, known displacement/t velocity/units, t=0 null, MMC empty, entry limit (`RES011`). |
| `Mocassin.Results.Tests/Evaluation/JumpStatisticsTests.cs` (`JumpStatisticsTests`) | Bin edges/underflow/overflow; four histogram entry arrays; attempt vs accepted; `EstimatedJumpCount` reweighting (including clamp/boundary) and both migration rates; shuffled `jumpStatistics` wire order keyed by `globalTrackerIndex`; empty noJumpLogging; zero-t hidden count handling. |
| `Mocassin.Results.Tests/Evaluation/CoordinationTests.cs` (`CoordinationTests`) | Known shells/distances on a real model with fractional positions; periodic images; void center/target skipped; cell-site average vs local per-cell/position rows; shell tolerance/order; `MaxEntriesPerJob`/`RES011`; old package without `fractional` fails closed `RES012`. |
| `Mocassin.Results.Tests/Evaluation/MmcfeEvaluationTests.cs` (`MmcfeEvaluationTests`) | Two-state analytic F/U/S differences, Boltzmann U, per-cell `A*B*C` normalization, WHAM/Valleau–Card alignment with multi-alpha rows, per-defect variants (`MmcfeResult.Variants`), `SummarizeSamples` SEM, schema/version/status/row/histogram/log_dos corruption rejection (`RES012`), missing DB, temperature guards, read-only no sidecars. |
| `Mocassin.Results.Tests/Evaluation/FormulaVectorTests.cs` (`FormulaVectorTests`) | Reads `tests/contracts/evaluation/formula-vectors-v1.json`; every shared case matches expected values/units/null within documented tolerance; fails if the fixture manifest/formula mapping drifts. |
| `Mocassin.Results.Tests/Evaluation/RealSolverStateAcceptanceTests.cs` (`RealSolverStateAcceptanceTests`) | Real checked-in state/shard fixtures (`state-v1.mcs`, `package-v1` job-folder) evaluate expected summaries; real package+`.msr` collected pair round-trips through `ResultPackage`/evaluation. |
| `Mocassin.Results.Tests/Evaluation/StreamingTests.cs` (`StreamingTests`) | 1,000-job package/result set: metadata queries and evaluation with bounded `MaxDegreeOfParallelism` do not load all state blobs; contexts are disposed; peak memory bound; cancellation. |
| `Mocassin.Cli.Tests/Collect/CollectCommandTests.cs` (`CollectCommandTests`) | Grammar/help/options; `--json` validates against generated `collect-v1` schema; human summary; missing/invalid/lock/force/dry-run/external/jobs exit codes and diagnostics; `collect.*` event sequence and JSONL stderr; `.msl` untouched. |
| `Mocassin.Cli.Tests/Evaluate/EvaluateCommandTests.cs` (`EvaluateCommandTests`) | All 14 query names; `--where` valid/invalid expressions; `--jobs`/`--parallel` ranges; `--format` csv/json, parquet usage error; `-o` atomic/replace/missing parent; CSV metadata header/long columns/quoting/units; JSON validates `evaluation-v1`; exit 0/5/1/2/3/6; `--include-vacancies`/`--yield-immobile`/coordination/mmcfe options; stdout/stderr separation. |
| `Mocassin.Contracts.Tests/Results/ResultsDiagnosticDescriptorsTests.cs` (`ResultsDiagnosticDescriptorsTests`) | `RES001`–`RES012` unique/sorted/help anchors, composed into default catalog; update `DiagnosticCatalogTests`/`PackageDiagnosticDescriptorsTests` count expectations and `DiagnosticDocumentationTests`/`docs/reference/diagnostics.md`. |
| `Mocassin.Packages.Tests/SimulationPackage/FractionalPositionPayloadTests.cs` (`FractionalPositionPayloadTests`) | Writer emits finite `fractional` per P1 position; old package without it still reads; model signature/package-summary unchanged; payload schema/goldens/fixtures updated; coordination fail-closed old-package test. |
| `Mocassin.Cli.Tests/CommandLine/*` updates (`ReservedCommandReportsCli008AndExitsTwo`, `ReportContractTests`, schema tests) | `simulate`/`export` still reserved; `collect`/`evaluate` implemented; manifest now has 10 report schemas (`collect-v1`, `evaluation-v1`); every real CLI output validates against its schema. |
| `Mocassin.Architecture.Tests` update | `Mocassin.Results` still has no `Packages`/`Compilation`/`Symmetry` reference; results folder structure policy passes. |

**Guard-removal evidence.** The named tests above must fail when their guard is removed: `A*B*C` non-cubic test
fails if the product is replaced by a sum; zero-field/time/charge tests fail if `min`/null guards are removed;
`Onsager` symmetry fails if one triangle is left empty; `.msr` binding tests fail if `package_signature` is not
checked; lock/concurrency tests fail if `.msr.lock` is not exclusive; collection transaction/atomic tests fail if a
failed collection can leave a partial new store or mutate the previous one; external-path tests fail if traversal/
hash checks are removed; `.mcs` validation/hash/disposal tests fail if any rule or ownership boundary is removed.
The completion review may patch a tested guard in a scratch copy to prove the corresponding test fails.

**Focused commands during implementation** (from the repository root; narrowest affected project/class):

```sh
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~McsReaderTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~ResultPackageTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~JobContextTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~Collector
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~Evaluation
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~MmcfeEvaluationTests
dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release --filter FullyQualifiedName~CoordinationTests
dotnet test src/dotnet/Mocassin.Cli.Tests/Mocassin.Cli.Tests.csproj -c Release --filter FullyQualifiedName~CollectCommandTests
dotnet test src/dotnet/Mocassin.Cli.Tests/Mocassin.Cli.Tests.csproj -c Release --filter FullyQualifiedName~EvaluateCommandTests
dotnet test src/dotnet/Mocassin.Contracts.Tests/Mocassin.Contracts.Tests.csproj -c Release --filter FullyQualifiedName~ResultsDiagnosticDescriptorsTests
dotnet test src/dotnet/Mocassin.Packages.Tests/Mocassin.Packages.Tests.csproj -c Release --filter FullyQualifiedName~FractionalPositionPayloadTests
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
| Formula/unit errors (`σ/D_σ/H`, Onsager, MSD, MMCFE normalization) | Results builder; reviewer verifies | One internal physics helper, constants and units tested dimensionally, shared formula vectors, analytic/property cases, explicit null guards; no duplicate formula in CLI. |
| Large `.mcs` blobs / memory | Results builder | Metadata-first SQL projections, lazy state loading per job, bounded `MaxDegreeOfParallelism`, context disposal before next job, 4 GiB/1 GiB caps, streaming file pump, `MaxEntriesPerJob` for coordination/static tracking. |
| Reader lifetime / pinned buffers / file handles | Results builder | Managed immutable arrays, no memory mapping/pinning, per-operation disposable connections/readers, `Dispose` tests, no retained file handle after `McsReader.Open`. |
| Collection races / partial writes / lock portability | Results builder; owner for platform-ci decision | Exclusive `.msr.lock` handle lock, single transaction, temp-file + fsync + atomic rename for new stores/external files, concurrent-collector test; document POSIX/local-strength locking; Windows locking compile/test assumptions recorded. |
| Sharded-layout mismatch / legacy folders | Results + CLI builders | One shared shard resolver implementing ADR 0019 width/bucket/prefixed names; tests 999/1000/1001, width 5, sparse 1500, explicit `--io`, legacy `Job%05d` rejection; no per-job directories in new code. |
| MMCFE alignment/normalization and missing coordinates | Results builder; reviewer verifies | Explicit overlap-graph alignment with fail-closed disconnected support, raw-histogram validation, `A*B*C` per-cell test, two-state analytic test; additive `fractional` field with fail-closed old-package diagnostic; design-review decision recorded. |
| Cross-language drift (.NET/Python/Rust formats) | Builder + reviewer | Shared `formula-vectors-v1.json` manifest/fixture, real-writer/real-solver fixtures, `.mcs` canonical summary equality tests, contract manifest/schema freshness gate, keep `amend-1`/`amend-2-pre-map` byte-fixed fixtures readable. |
| Contract change to `.msl` positions (additive) | Builder; owner approves | Only optional member under ADR 0013, no version/signature change, old readers ignore and old packages fail closed only for coordination; fixtures and docs updated; design reviewer asks whether to keep in this change or split. |
| CLI output/report drift | CLI builder | Register `collect-v1`/`evaluation-v1` in manifest with generated schemas, validate real output, test CSV/JSON row agreement and escaping/invariant formatting, keep stdout/stderr separation. |
| `.msr`/fixture byte reproducibility | Builder | `package-v1.msr` is a real-writer/real-solver observation with recorded provenance/SHA; canonical logical summaries/hashes are the comparison; never hand-edit binary fixtures. |

### 8.3 Dependencies and API baselines

- No new NuGet packages: `MessagePack` 3.1.12 and `Microsoft.Data.Sqlite` 10.0.14 are already referenced by
  `Mocassin.Results`; `System.Text.Json` and BCL crypto/streams are in-box; no EF Core, Parquet, or new Rust/Python
  dependency. The dependency gate runs because project/contract files change (no new package).
- Add new public API entries to `Mocassin.Results/PublicAPI.Unshipped.txt` and
  `Mocassin.Contracts/PublicAPI.Unshipped.txt`; no shipped API is removed or changed. Run
  `tools/update-api-baseline.sh`/`check-api-compat.sh` if the gate requires refreshing
  `tests/contracts/api-baseline/net11.0/Mocassin.Results.dll`/`Mocassin.Contracts.dll`; existing `PackageJobInfo`/
  inspector APIs remain unchanged for compatibility.
- Generated contracts: add `collect`/`evaluation` report descriptors and `ReportConstants` entries to
  `contracts/manifest.json`/`tools/contracts/generate.py`, update generated schemas/constants, and update fixture
  entries (`formula-vectors-v1`, `package-v1`, `results-v1`, `job-folder`) and `contracts/generated/fixtures/`.

### 8.4 Normative, specification, documentation, and reference updates

The implementation commit updates these affected pages (the design note itself is deleted before the merge):

- **Always-code specifications:** `dev/docs/specifications/spec-20-state-reader-and-evaluation-api.md` (resolved
  collection layout and `Job%05d` rejection, API names/signatures, options, additive `fractional`, coordination
  limits, MMCFE `--dir`/formula/SEM, CSV/JSON/exit/CLI grammar, Parquet deferral); `data-contracts.md` (§3.3
  `fractional` position member, §3.6 external-state path convention/notes, §5.1 `collect`/`evaluate` grammar and
  `--dir`/options, §5.7 `collect-v1`/`evaluation-v1` reports, §6 fixtures); `spec-22-python-analysis-api.md`
  (shared formula-vector manifest reference); `parity-matrix.md` and `architecture.md` result-layer status/details.
- **Published reference/user docs:** `docs/reference/cli.md` (implemented `collect`/`evaluate`, options, `--where`,
  CSV/JSON/units/exit codes, reserved-command list, `.msr`/shard layout); `docs/reference/diagnostics.md` (`RES`
  table/anchors); `docs/reference/msl-format.md` (`fractional`); new `docs/reference/mcs-format.md` and
  `docs/reference/msr-format.md`; `docs/reference/index.md`/`file-layout.md`; `docs/user-guide/results.md` (result
  collection/evaluation usage); `docs/glossary/index.md` only if a new scientific term is added (no new root
  `GLOSSARY.md` term is needed).
- **Status/process records:** `AGENTS.md` current-state paragraph/table and `README.md` status table mark Results API
  implemented (and keep spec 21/22/28 listed as not implemented); `dev/docs/development/code-structure.md` adds the
  Results and CLI folder plan; `tests/contracts/README.md` documents the new fixtures and regeneration commands.
  No design note, review record, or change record is committed at merge.

### 8.5 Open questions for the design reviewer

These are recorded decisions with a recommended confirmation; the design is complete without them unless the reviewer
chooses the alternative:

1. **Additive `fractional` position member.** Confirm the small additive `.msl` payload member is in scope for
   spec 20 (needed for coordination). Recommendation: keep it as the single additive optional field under ADR 0013;
   if rejected, coordination (and its CLI query/tests) must move to a follow-up and spec-20 acceptance/scope must be
   amended before implementation.
2. **`σ_norm` definition.** This design resolves `σ_norm,s = σ_s/|z_s|` (unit-charge magnitude, sign preserved) and
   `σ_norm,total = Σ_carriers σ_norm,s`; confirm that “normalized to `z=1`” means this rather than `σ_s/z_s²`.
3. **`evaluate` JSON and `--dir`.** Confirm `evaluation-v1` is an envelope with `rows[]` (rather than a bare JSON
   array) and that `evaluate` accepts `--dir` solely for MMCFE shard lookup; both update the published CLI grammar.
4. **Fixture/package naming.** Confirm creating the real-writer/real-solver `tests/contracts/package-v1.msl`/
   `package-v1.msr` pair (as data-contracts §6 names) while keeping `tests/contracts/packages/msl-v1/` as the
   canonical package-summary fixture; alternatively point the manifest at the existing package path.
5. **Evaluation row/CSV shape.** Confirm the long-format row schema (common columns plus query columns) and the
   `#` metadata header for CSV, with JSON rows matching CSV values; spec-22 will consume the shared formula-vector
   manifest, not this CLI row schema.
