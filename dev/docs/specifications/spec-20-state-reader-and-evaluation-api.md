# Spec 20 — State Reader, Result Collection, and Evaluation API

## Purpose

Turn solver output into trustworthy scientific data. Users must be able to load a subset of jobs, evaluate
standard quantities with documented units and formulas, and export results without loading entire databases into
memory. The immutable `.msl` package and the mutable `.msr` results store are opened together.

## Scope

In scope: a safe `.mcs` reader, transactional collection into `.msr`, job querying, the public evaluation API for
transport, displacement, diffusion, correlation, coordination, jump statistics, and MMCFE free energy, and the
`collect`/`evaluate` CLI. Out of scope: plotting/report rendering (spec-21), the Python reader (spec-22), and
solver execution (spec-19).

### Original reference

- `MslEvaluationContext` opened `.msl` through EF Core, loaded jobs with result blobs, and restored the model from
  embedded project XML.
- `JobContext` wrapped an `McsContentReader` over a pinned `byte[]`; primary and secondary states were selected by
  offset.
- `JobEvaluation<T>` ran per-job evaluations sequentially or in parallel.
- Evaluations covered particle count, lattice/ensemble metadata, global/mobile/static tracking, displacement, MSD,
  diffusion, transition and ensemble mobility, correlation/Onsager, coordination, and jump statistics.
- `.mcs` was a raw buffer with no magic, version, or checksum; sections were unaligned, MMC was detected by a
  negative offset, and offsets were 32-bit.
- Known issues: eager blob loading, pinned whole-file buffers, no disposal guards, ambiguous `D_eff` charge factor,
  an `A+B+C` unit-cell bug, asymmetric correlation matrices, and no lattice-length validation.

## Design

### 1. Package access

```csharp
public sealed class ResultPackage : IAsyncDisposable
{
    public static Task<ResultPackage> OpenAsync(
        string packagePath, string? resultsPath = null, CancellationToken cancellationToken = default);
    public static Task<ResultPackage> OpenAsync(
        ResultPackageOptions options, CancellationToken cancellationToken);
    public string PackagePath { get; }
    public string ResultsPath { get; }
    public string JobsRoot { get; }
    public PackageInfo Package { get; }
    public ResultsInfo Results { get; }
    public IAsyncEnumerable<JobInfo> QueryJobsAsync(JobQuery query, CancellationToken cancellationToken = default);
    public Task<JobContext> LoadJobAsync(int jobId, CancellationToken cancellationToken = default);
    public Task<ParameterizedModel> LoadModelAsync(string signature, CancellationToken cancellationToken = default);
}
public sealed record ResultPackageOptions
{
    public string? PackagePath { get; init; }
    public string? ResultsPath { get; init; }
    public string? JobsRoot { get; init; }
    public McsReaderOptions StateReaderOptions { get; init; } = new();
}
```

- Use `Microsoft.Data.Sqlite` directly, not EF Core.
- Before opening `.msl` or `.msr`, reject `-wal`/`-shm` and persistent `-journal` sidecars and inspect the
  SQLite header bytes so a WAL-format database is rejected without creating sidecars; open read-only
  (`Mode=ReadOnly`, `Cache=Private`, `query_only=ON`, `foreign_keys=ON`) and explicitly require
  `journal_mode=DELETE` (no non-DELETE journal, including TRUNCATE/PERSIST).
- Open `.msr` read-only for evaluation; `resultsPath` defaults to `<package>.msr`.
- Validate `results.schema_info.package_signature` (SHA-256 of the exact `.msl` bytes) and
  `package_format_version` against the package.
- Query job metadata from `.msl` and result rows from `.msr`; join by `job_id` in memory or via `ATTACH`.
- Query metadata columns first and load blobs only for selected jobs.
- `JobQuery` filters on kind, collection/config, temperature range, field range, status, MCSP, and job id.
- Project only `length(run_state)` for list views; load the blob on demand.
- Load the compiled model once per signature and cache it.
- Dispose all statements and readers; no pinned `byte[]` for the context lifetime.

### 2. `.mcs` reader

```csharp
public sealed class McsReader : IDisposable
{
    public static McsReader Open(string path, McsReaderOptions? options = null);
    public static McsReader FromBytes(ReadOnlyMemory<byte> bytes, McsReaderOptions? options = null);
    public McsDocument State { get; }
    public McsMetadata Metadata => State.Metadata;
    public ReadOnlyMemory<byte> Lattice => State.Lattice;
    public IReadOnlyList<McsCycleCounter> Counters => State.Counters;
    public IReadOnlyList<McsVector3> GlobalTrackers => State.GlobalTrackers;
    public IReadOnlyList<McsVector3> MobileTrackers => State.MobileTrackers;
    public IReadOnlyList<McsVector3> StaticTrackers => State.StaticTrackers;
    public IReadOnlyList<uint> MobileMapping => State.MobileMapping;
    public IReadOnlyList<McsJumpStatistics> JumpStatistics => State.JumpStatistics;
    public IReadOnlyList<McsEnergySample> EnergySamples => State.EnergySamples;
}
```

- Run a bounded, non-allocating MessagePack pre-scan before typed decode: top-level map with string keys, duplicate
  key rejection, unknown-key skip, `MaxDepth` (default 8), trailing-byte rejection, and declared array/bin lengths
  bounded by both remaining bytes and `MaxSingleArrayBytes` (default `Array.MaxLength`, 2,147,483,591). Total
  encoded bytes are capped by `MaxEncodedBytes` (default 4 GiB); `FromBytes` applies the effective cap
  `min(MaxEncodedBytes, MaxSingleArrayBytes)` and fails closed with `RES001`/`SizeCap` before allocation.
- `Open` reads through a read-only stream with no mapping/pinning and returns an owned document after closing the
  file; `FromBytes` copies/decodes into owned managed arrays and does not retain the input buffer. The lattice is
  a MessagePack `bin`; trackers are arrays of `[f64;3]`; counters and histograms are arrays.
- Validate `format == "mocassin.mcs"`, `formatVersion == 1`, metadata (cell vectors, particle
  charges/symbols/vacancy flags, temperature, field, RNG, units, abort reason), lattice length and particle
  indices, counters, tracker counts, mobile mapping as a distinct non-void subset whose length equals
  `trackerCounts.mobile` (not necessarily every non-void position; the reader does not require equality with any
  lattice classification; the solver compares the separate initial-lattice cross-check), 1000-bin histograms,
  energy samples, particle positions, and all finite numeric rules in `data-contracts` §4.5. Compute the
  `A*B*C*positionCount` lattice bound with overflow-safe bounded arithmetic, and reject null (MessagePack nil)
  counter entries, tracker vectors, jump-statistics entries/histograms, energy samples, and particle symbols as
  validation errors. Missing optional fields, especially KMC fields in MMC states, normalize to empty read-only
  lists; malformed KMC fields in MMC states are rejected. Unknown fields are ignored; unsupported
  `format`/version is `RES001`.
- `McsErrorKind` distinguishes `Io`, `Format`, `Version`, `Decode`, `SizeCap`, and `Validation`; semantic
  validation failures are `RES002`. Pre-scan, decode, format, version, and size-cap failures fail closed as
  `McsReaderException` with their corresponding kind and `RES001`; semantic validation and optional-field
  normalization failures are contained as `Validation`/`RES002`. Every malformed or hostile document therefore
  fails closed as `McsReaderException` rather than escaping as an unhandled exception; collection marks only that
  job `invalid` and evaluation reports a per-job failure with the same diagnostic code. Verify `.msr`
  `run_state_sha256` before decoding when the state came from a collected result (`RES004` embedded / `RES009`
  external). No memory mapping, pinned arrays, native structs, or section table is used.

### 3. Job and model context

```csharp
public sealed class JobContext : IAsyncDisposable
{
    public JobInfo Info { get; }
    public ParameterizedModel Model { get; }
    public McsReader? PrimaryState { get; }   // null for a collected state-less result
    public McsReader? PreRunState { get; }
    public SimulationModel Simulation { get; }
    public LatticeGeometry Geometry { get; }
}
```

- `ParameterizedModel` is the contracts DTO decoded from the package's `models` payload, not project JSON.
  `Mocassin.Results` does not depend on `Mocassin.Packages`.
- `PrimaryState` and `PreRunState` come from `.msr`; a missing or mismatched results store is an error.
- `LatticeGeometry` wraps cell vectors, P1 positions, position count, and the linear index mapping.
- The evaluation layer shares the compiled model across jobs with the same signature.
- `JobContext` validates that the state's model signature and lattice size match the job and that `.msr` belongs to
  the package.

### 4. Evaluation API

```csharp
public abstract class JobEvaluation<TResult>
{
    public IReadOnlyList<TResult> Result { get; }
    public Task<IReadOnlyList<TResult>> RunAsync(CancellationToken ct = default);
    protected abstract TResult Evaluate(JobContext job);
    protected virtual void Prepare() { }
}
```

- Evaluations are pure functions of a `JobContext` and do not mutate it.
- `RunAsync` uses bounded parallelism and returns results indexed by job order.
- `RunWithOutcomesAsync`/`RunAsync` populate the legacy `Result` and `Failures` properties;
  `EvaluateJobsAsync` yields `EvaluationItem<TResult>` from the bounded order-preserving buffer without
  populating or clearing those properties.
- No sync-over-async and no `Task.Result` in UI paths; cancellation is checked per job.

**Particle count and metadata**

- `ParticleCountEvaluation` counts each particle index in the lattice, including void (index 0).
- `LatticeMetaEvaluation`: `A`, `B`, `C` from job metadata, `P` from the model, and volume
  $V = V_{cell} \cdot A \cdot B \cdot C$ in m$^3$. The original `A+B+C` bug is corrected to `A*B*C`.
- `EnsembleMetaEvaluation`: density $= count/volume$ in m$^{-3}$.

**Species and ensembles**

- A tracked ensemble $s$ is a mobile species, a global tracker, or a user-selected group.
- $N_s$ is the number of particles in that ensemble, not the total lattice count. Voids and immobile particles are
  excluded unless requested.
- Report per-species values and a total; never merge species silently (ADR 0012).

**Displacement and MSD**

- Global trackers are per `(transition, particle)`; sum over transitions for the particle total.
- Convert fractional to Cartesian in Å, then to metres.
- `EnsembleDisplacement`:
  - $R_s = \sum_i \mathbf{d}_i$ (sum of vectors);
  - $R_{radial,s} = \sum_i |\mathbf{d}_i|$ (sum of lengths, not length of sum);
  - means divide by $N_s$.
- `SquaredDisplacementEvaluation`:
  - $R^2_{s,x} = \sum_i d_{i,x}^2$, etc.;
  - $R^2_{radial,s} = \sum_i (d_{i,x}^2+d_{i,y}^2+d_{i,z}^2)$;
  - means divide by $N_s$.
- `DiffusionEvaluation` uses **origin-based cumulative MSD**:
  $$MSD_s(t) = \frac{1}{N_s}\sum_i |\mathbf{r}_i(t)-\mathbf{r}_i(0)|^2$$
  - $D_x = MSD_x/(2t)$, likewise $D_y$ and $D_z$;
  - $D_{total} = MSD_{total}/(6t)$.
- If $t=0$, the result is `n/a`. A time-lagged MSD is a separate future evaluation.
- Mobile trackers give per-particle displacement and current position for MSD and correlation.

**Mobility and conductivity**

- $\hat{e}$ is the normalized Cartesian field direction, $|\mathbf{E}|$ the field modulus in V/m, and $t$ the
  simulated time.
- For each charge-carrying species $s$:
  - $u_s = (\langle R \rangle_s \cdot \hat{e}) / (|\mathbf{E}| t)$ in m$^2$/(V·s);
  - $\sigma_s = u_s z_s n_s e$ in S/m;
  - $D_{\sigma,s} = \sigma_s k_B T / (n_s (z_s e)^2)$ in m$^2$/s;
  - $H_s = D_{tracer,s}/D_{\sigma,s}$.
- Total conductivity for independent migration is $\sigma_{total} = \sum_s \sigma_s$.
- $D_{\sigma,total} = \sigma_{total} k_B T / \sum_s(n_s (z_s e)^2)$.
- $\sigma_{norm}$ is reported per species and as a total normalized to $z=1$.
- $D_{tracer}$ comes from the same origin-based MSD.
- If $|\mathbf{E}|=0$, $t=0$, or $z_s=0$, the affected value is `null`/`n/a`, never infinity or NaN.
- Vacancies and neutral particles are excluded from charge transport but may be reported separately.
- Polarons and other charge-carrying defects are species with their own charge, density, and tracker ensemble.
- Transition mobility uses a single global tracker to isolate one transition's contribution.
- `σ_norm` parity decision (resolved): `σ_norm,s = MobilityToConductivity(u_s, 1, n_s) = u_s · 1 · n_s · e =
  σ_s / z_s` using the **signed** charge number `z_s`. It is not `σ_s/|z_s|` or `σ_s/z_s²`; negative carriers
  (`z=-1`, `z=-2`) produce negative `σ_norm,s`, mixed-sign totals are signed sums that can cancel, and no
  scientific correction to the original behavior is made. `σ_norm,total` is null when field/time is invalid or
  any tracked carrier has a null `σ_s`/`σ_norm,s`.
- `σ_total` is the all-or-nothing sum over tracked charge-carrying species: it is null when field/time is
  invalid, no carrier has a non-null `σ_s`, or any tracked carrier has a null `σ_s` (matching spec-18 §18C).
  `D_σ,total` requires non-null `σ_total`, `T>0`, and a positive finite denominator `Σ_carriers n_s (z_s e)²`.
  `MCS_s = counters.per_particle[s].success` (never global-tracker accepted counts); `MCS_total` sums carrier
  `MCS_s`; `MigrationRate_s = MCS_s/(t N_s)`.
- Mobility guards return `null` (never `NaN`/`Infinity`/negative zero) for `|E|<=0`, `t<=0`, `T<=0`, `N_s=0`,
  density `<=0`, zero/non-finite denominator, or non-finite results. `SkipVacancies` and `YieldImmobile` apply
  only to per-species rows; carriers in `Total` are non-void, non-vacancy species with finite non-zero charge,
  and cancelling ensembles are retained with zero/negative values.

**Correlation and Onsager**

- Mobile trackers give per-particle displacements $\mathbf{d}_i$.
- $R_iR_i = \sum_i |\mathbf{d}_i|^2$ per ensemble.
- $R_iR_j = \sum_{i \ne j} \mathbf{d}_i \cdot \mathbf{d}_j$ for pairs, including cross-ensembles.
- Means:
  - $\langle \mathbf{r}_i \cdot \mathbf{r}_i \rangle = R_iR_i/N_i$;
  - $\langle \mathbf{r}_i \cdot \mathbf{r}_j \rangle = R_iR_j/(N_i(N_i-1))$ for $i=j$;
  - $= R_iR_j/(N_iN_j)$ otherwise.
- Onsager (Kubo–Green, cubic assumption):
  - $L_{ij} = R_iR_j/(6tVk_BT)$ for $i \ne j$;
  - $L_{ii} = (R_iR_i + R_iR_{j,cross})/(6tVk_BT)$.
- Produce a full symmetric matrix; do not leave one triangle empty. Units are $1/(\mathrm{J \cdot m \cdot s})$.
- `SkipVacancies` and `YieldImmobile` are explicit options; do not silently drop cancelling ensembles.

**Static tracking**

- For each static tracker `(cell, position, particle)`, $\mathbf{v} = \mathrm{ToCartesian}(\mathbf{d})/t$ in m/s.
- Provide fractional/4D position, particle, velocity vector, and magnitude.
- This is a local velocity, not mobility; there is no field normalization.

**Jump statistics**

- Attempt histograms (all attempted transitions) and accepted counters are separate.
- Per global tracker (keyed by `globalTrackerIndex`, independent of wire array order):
  - `AttemptCount = Σ bins + underflow + overflow` of `TotalBarrier`;
  - `AcceptedCount` from the stored tracker accepted count;
  - with bin width `ΔE=(maxEv-minEv)/binCount`, left-edge `E_b=minEv+b·ΔE`, and
    `w(E)=min(1, K_norm·exp(-E/(k_B_eV·T)))`,
    `EstimatedJumpCount = Σ H_total[b]·w(E_b) + underflow·w(minEv) + overflow·w(maxEv)`;
  - `MigrationRateAcceptedHz = AcceptedCount/(t·N_s)` and
    `MigrationRateEstimatedHz = EstimatedJumpCount/(t·N_s)`; both null for invalid `t`/`N_s`, while
    `EstimatedJumpCount` is null only for invalid `K_norm`/`T`;
  - `N_s` is the tracked ensemble size of the histogram's `particleIndex` (same definition as §5.1).
- `GetEdgeEntries`, `GetPositiveConfigurationEntries`, `GetNegativeConfigurationEntries`, and
  `GetTotalBarrierEntries` return `(energy, count)` arrays; `HistogramEntry(EnergyEv, Count)` and
  `JumpBarrierHistogram(MinEv, MaxEv, BinWidthEv, Bins, Underflow, Overflow)` expose the bin model.
- This deliberately differs from the original's rejected-only logging; attempt and accepted data are both
  exposed. An empty `jumpStatistics` array yields no entries (`NoJumpLogging` or zero global trackers).

**Coordination**

- Requires the additive P1 optional `fractional` position member in the `.msl` model payload; absent geometry
  fails closed with `RES012` ("P1 fractional geometry is absent; rebuild the package"). The writer always emits
  finite `fractional` arrays of length 3 for every P1 position; old packages without it remain readable for all
  other evaluations.
- Let `M` be the 3×3 row-vector cell matrix (cell vectors as rows); fractional displacements satisfy
  `f = d M⁻¹`, so each fractional axis search bound is the exact column bound
  `bound_i = maxDistanceAngstrom · ||column_i(M⁻¹)||₂` (equivalently the row bound of the transposed cell
  matrix). Validate finite bounds; search integer offsets `n_i ∈ [floor(-bound_i)-1, ceil(bound_i)+1]`.
- For each center (cell, P1 position) with non-void center particle, target P1 position `P'`, and offset `n`,
  compute `frac(P') + n - frac(P)` in Å and accept `0 < distance <= MaxDistanceAngstrom`; wrap the target image
  cell into `[0,A)×[0,B)×[0,C)`, skip void targets, and key targets by compiled particle index.
- Group shells deterministically by **anchor-based consecutive grouping** on sorted neighbor distances: start a
  shell at an anchor and append following distances while `distance - anchor <= DistanceToleranceAngstrom`
  (default `1e-5`; library-only); no transitive chaining. `ShellDistanceAngstrom` is the shell arithmetic mean.
- `CellSiteCoordinationEvaluation` (mode `cell`) groups centers by `(site_index, center particle)` and averages
  per center; `LocalSiteCoordinationEvaluation` (mode `local`) emits one entry per supercell center
  `(cellA,cellB,cellC,P,centerParticle)`. `CN = total neighbor count / NumberOfCenters`.
- `SkipVacancies` is declarative: when true it excludes vacancy-flagged particles as centers and target species
  counts; when false it includes them. Void is always excluded. `MaxEntriesPerJob` (default 1,000,000) counts
  `CoordinationEntry` records and fails closed with `RES011`; shell/species rows are not separately truncated.
  Local coordination is large and is documented as streamable/limited through the CLI CSV writer.

**MMCFE free energy**

- State-free: uses `JobContext.Info`/`Model`/`Geometry` (`A*B*C`, temperature, particle/model signature) and the
  shard database resolved through `ResultPackage.JobsRoot` (`--dir` in the CLI; ADR 0019 sharded or explicit
  shard form); `PrimaryState` may be null. The `.msr` row must exist and have `status == completed` (missing row
  `RES010`; non-completed row `RES012`).
- Open `mmcfe.db` read-only (`Mode=ReadOnly`, `Cache=Private`, `query_only=ON`, `foreign_keys=ON`, no
  `-wal`/`-shm`), accepting schema/format version 1; never read legacy `mmcfelog.db`.
- Validate tables/columns (`schema_info`, `mmcfe_runs`, `mmcfe_alpha`, `mmcfe_resume`), every run row for the
  job is `completed`, variant unique per job, present lowercase 64-hex `seed_hash`, `alpha_count` 1..1000,
  `bin_count` 1..100000, `(alpha_count+1)*bin_count <= 10_000_000`, contiguous alpha rows matching the
  `(alpha_min,alpha_max,alpha_count)` schedule, bounded MessagePack histogram/log_dos blobs of expected types and
  declared lengths, `cycles == Σ histogram + underflow + overflow`, finite non-degenerate energy bounds, and
  stored `log_dos` matching `ln(count) + alpha·E_b/(k_B_eV·T_job)` within `1e-9·(1+|expected|)` (`-inf` exactly
  for empty bins). Any violation is `RES012`; a completed variant plus a non-completed variant fails the whole
  job closed.
- Wang–Landau/Valleau–Card chain (deterministic): reference row is the row with the most occupied bins (ties
  highest alpha), `c_ref=0`; adjacency connects rows whose occupied energy intervals overlap; BFS from the
  reference (neighbors in ascending row order) aligns each connected row using the `max(1, H_interp)`-weighted
  mean of `ln g_combined(E) - ln g_i(E)` over overlapping energies, where `ln g_combined(E)` is the weighted
  mean of each already-aligned row's `ln g_j(E) + c_j` (including its accumulated offset) with linear
  interpolation over occupied points and weight `max(1, H_j,interp)`. A
  disconnected support graph fails closed `RES012`. The combined DOS is evaluated on the sorted union of
  occupied left-edge energies (merge within `1e-9 eV`) using the same interpolation and weights; raw histogram is
  authoritative and stored/recomputed `log_dos` agrees within 1e-9. `ln g` is referenced by subtracting
  `max_k ln g_k` so the most probable sampled state has `ln g=0` (differences, `U`, and entropy differences are
  invariant).
- Per-cell normalization uses `N_cells = A*B*C` (never `A+B+C`); energy remains supercell-total for the
  Boltzmann exponent. With log-sum-exp at `T` (default job temperature; `MmcfeOptions.TemperatureK` override):
  `F = -k_B_eV·T·ln Z / N_cells` eV/cell, `U = Σ p_k E_k / N_cells` eV/cell,
  `S = (U_super - F_super)/(T·N_cells)` eV/K/cell, `EnergyCurve = (E_k/N_cells, ln g_k/N_cells)` sorted, and
  `ModelSignature` is the parameterized `models.signature` (so different parameterizations group separately),
  `TemperatureK` is the evaluation temperature, and `AlphaSamples = alpha_count+1`. One result per completed
  variant in ascending variant order; no non-finite outputs.
- `MmcfeEvaluation.SummarizeSamples(IEnumerable<MmcfeVariantResult>)` returns `ImmutableArray<MmcfeSampleSummary>`
  grouped by `(ModelSignature, Variant, TemperatureK, UnitCellCount)`, per-metric mean/SEM over non-null finite
  samples (`n-1` sample standard deviation, SEM null for `n<2`, mean single sample for `n==1`);
  non-finite input throws `ArgumentException`.
- Validate analytic two-state `F/U/S` differences, Boltzmann `U`, per-cell `A*B*C`, multi-alpha alignment,
  per-variant ordering, caps/corruption, and SEM in `MmcfeEvaluationTests`; real state-less fixtures are jobs 3
  (`--no-state`) and 4 (authored `noSaving`, both MMC + `mmcfe` config) in `package-v1`/`job-folder`/`.msr`.

### 5. Collection

`mocassin collect <package.msl> [--dir <dir>] [--results <file.msr>] [--jobs <range>] [--force] [--dry-run]
[--external-states] [--json]`:

1. Validate syntax/inputs, open `.msl` read-only, compute its exact SHA-256, and validate package
   schema/header. Collection uses the ADR 0019 sharded layout only: expected folder is
   `<dir>/<shard_name>/<prefix>-<file>` with `width=max(4,digits(package_max_job_id))`,
   `bucket=job_id/1000`, `start=bucket*1000`, `end=start+999`; explicit-shard form `<dir>/<prefix>-<file>` is
   also accepted when present, while both forms for one job is ambiguous `RES008`/invalid. Legacy
   `Job%05d` folders are never read; a job with no recognized files is `missing` with a hint when a legacy
   folder exists. `--dir` defaults to the package directory and must exist.
2. Per job read and validate `solver.json` (`mocassin.solver`, version 1, matching job id, exit code, v1 abort
   reason, finite non-negative wall/simulated time, expected bare state file names, 64-hex seed hash, UTC
   created timestamp, optional counters/error) or synthesize a `failed` row for a hard crash when recognized
   files exist without `solver.json` (using the last `Final => Summary : ERR_CODE=... ABORT_REASON=...` line and
   bounded stderr tail). Status mapping is ordered: `running|prerun` with exit 0 -> skipped (non-terminal, no
   row; nonzero exit -> invalid); exit 0/18 + `completed|equilibrium` -> completed; exit 15 + `cancelled` ->
   cancelled; exit 14 + `timeLimit|rateLimit` -> aborted; `error` with other non-zero exit -> failed; anything
   else -> invalid `RES008`. Store `started_utc=null`, `completed_utc=solver.json.createdUtc`, wall time,
   `error_message` only for failed (`solver.json.error`), and full bounded UTF-8 `stdout.log` with replacement
   decoding (`MaxLogBytes` default 64 MiB; larger -> invalid). `stderr.log` is only read bounded (default 64 KiB
   tail) for hard-crash context and never stored.
3. Missing-state rule: a completed/cancelled/aborted row may omit run state only when the package job `flags`
   has `NoSaving` bit 0 or `solver.json.state.run` declares null; a declared non-null state must exist and
   validate. Failed rows may omit state without the flag. A pre-run state declared non-null must exist/validate;
   MMC jobs cannot carry a pre-run state. State metadata must bind to the job/model (job id, kind,
   parameterized `modelSignature`, lattice size, P/particle counts, finite cell matrix, particle table, phase,
   and solver seed hash when declared) or the job is `invalid` (`RES003`/`RES008`); `.mcs` decode/validation is
   `RES001`/`RES002`; state hashes are lowercase SHA-256.
4. Five mutually exclusive outcomes: `collected` (valid completed/cancelled/aborted row written or would-be in
   dry-run), `failed` (valid failed row written/would-be), `skipped` (existing unchanged row or non-terminal
   summary), `missing` (no recognized files), `invalid` (present files fail validation/binding/schema). They sum
   to selected jobs; `failed` is not a subset of `collected`. Outcome enum
   `collected|skipped|missing|invalid|failed`, nullable status
   `pending|running|completed|failed|cancelled|aborted`.
5. Unchanged comparison uses the existing row's status, exit code, wall time, completed timestamp, error
   message, both state hashes/storage/path, and stdout; `--force` always upserts selected valid jobs;
   `--dry-run` never creates/modifies `.msr` or external files and never acquires the lock.
6. Exclusive lock `<resultsPath>.lock` (`OpenOrCreate`, `ReadWrite`, `FileShare.None`) is held for the entire
   non-dry-run collection and never deleted; contention is `RES007`/exit 3. New `.msr` stores are created with
   `journal_mode=DELETE`, `foreign_keys=ON` in `<results>.tmp-<pid>-<random>`, schema inserted and rows written
   in bounded batches of at most 100 inside one transaction, committed once, connection closed, temp fsynced,
   renamed over target, directory fsynced; a failure rolls back and leaves no target/temp. Existing stores are
   validated (schema/version/package binding), opened read-write with `journal_mode=DELETE`, `synchronous=FULL`,
   `foreign_keys=ON`, updated in one transaction with the same bounded batches, then closed and file+directory
   fsynced before lock release; a failed update rolls back and leaves the previous store intact.
   `last_collected_utc`/`updated_utc` use the collection clock.
7. External states: states larger than `CollectOptions.MaxEmbeddedStateBytes` (1 GiB) or with
   `--external-states` are validated/hashed and written atomically during the per-job pass before the `.msr`
   batch commits to `<msr-stem>.states/<jobId:D8>-<phase>-<hash>.mcs` (forward slashes, relative); only
   metadata/hash/path are retained for the store row and the state byte array is released immediately. Rows
   store `storage='external'`, relative path, hash, null blob. Existing content-addressed files are
   verified/reused; collision different bytes is `RES009`; orphan external files are left untouched. External
   paths must remain inside the `.msr` directory.
8. Per-job diagnostics include the job id; `problem = missing + invalid`, `processed = collected + failed +
   skipped`; exit 0 when `problem==0` (including all-failed), 5 when `problem>0 && processed>0`, 1 when
   `problem>0 && processed==0` or `.msl`/`.msr` binding fails before processing, 2 usage/`--jobs` (build grammar
   applied to package ids, unknown id `CLI005`), 3 missing input/lock, 6 cancelled, 10 internal.
9. `collect --json` prints one `collect-v1` report (`schemaVersion`, `kind:"collect"`, `ok`, `exitCode`,
   `summary`, `diagnostics`, `packagePath`, `packageSignature`, `packageFormatVersion`, `resultsPath`,
   `directory`, `dryRun`, `externalStates`, `jobSelection`, `counts{collected,skipped,missing,invalid,failed}`,
   `jobs[]{jobId,outcome,status,message}`) and stderr JSON Lines emits `collect.started` (`total`) before the
   job loop, `collect.progress` (`completed`,`total`,`jobId`) and `diagnostic` as each job completes, and
   `collect.finished` (all five outcome counts `collected,skipped,failed,missing,invalid`) after the summary.
   `collect.finished` is additively extended with `missing`/`invalid`. Human mode writes a summary to stdout
   and diagnostics to stderr. Collection never mutates `.msl` or job folders.

### 6. Evaluation CLI

```text
mocassin evaluate <package.msl> [--results <file.msr>] [--dir <dir>] --query <name>
                  [--where <expr>] [-o <file>] [--format csv|json]
                  [--jobs <range>] [--parallel <n>]
                  [--include-vacancies] [--yield-immobile]
                  [--coordination-mode cell|local] [--max-distance <angstrom>]
                  [--temperature <kelvin>]
```

Queries: `particle-count`, `lattice-meta`, `ensemble-meta`, `displacement`, `msd`, `diffusion`, `mobility`,
`transition-mobility`, `correlation`, `onsager`, `static-tracking`, `jump-statistics`, `coordination`, `mmcfe`.

- `--results` defaults to `<package-stem>.msr`; `--dir` defaults to the package directory for both commands and
  is used by `evaluate` for MMCFE shard lookup (recorded as resolved `parameters.dir` for all queries).
- `--format` defaults `csv`; `parquet` is rejected as `CLI001`/2 with the deferred hint; `evaluate` has no
  `--json` switch. `--where` is the safe conjunction grammar over `kind|collection|config|temperature|field|status`
  with `= != < <= > >=` (string fields only `=`/`!=`), finite invariant numeric literals, bare or quoted strings
  with `\"`/`\\` escapes, multiple clauses and `&&`/`and` conjunctions; invalid syntax is `CLI001`/2 before
  package open. `--jobs` shares the build range parser/validator applied to package ids (`CLI005`/2 for zero,
  descending, empty, unknown or out-of-package ids); syntax is checked before package open. `--parallel` accepts
  1..256 (explicit 0 is `CLI001`/2); resolved default is
  `min(processor count, selected jobs)` clamped 1..256. `--coordination-mode` (default `cell`, values
  `cell|local`), `--max-distance` (finite positive Å, default `4.0`) apply only to `coordination`;
  `--temperature` (finite positive K) applies only to `mmcfe` (default null = job temperature).
  `MaxEntriesPerJob` (default 1,000,000) and `DistanceToleranceAngstrom` (default `1e-5`) are library-only.
- All selected jobs are evaluated (unless cancelled). Per-job failures become `RES` diagnostics with the job id
  in the message and never stop later jobs; `-o` is written to a sibling temporary file, fsynced, and atomically
  renamed over the target iff at least one selected job succeeded (exit 0/5). On exit 1 (zero successes) or
  cancellation (exit 6), the temp is deleted and any existing target is left untouched; stdout is empty with
  `-o`. Without `-o`, stdout always receives one valid document on exit 0/5/1 (JSON rows empty / CSV no data
  rows on all-failed). Fatal setup errors (options, missing package/`.msr`/directory/output parent, package or
  binding validation failure) produce no data output and create/replace no `-o` file. Exit precedence:
  0 all succeeded; 5 at least one succeeded and one failed; 1 zero succeeded with failures or invalid
  binding; 2 usage/`--where`/`--query`/`--jobs`/option; 3 missing/unreadable input or output I/O; 6 cancelled;
  10 internal. Output write failures are `CLI002`/3. Diagnostics go only to stderr; human progress is suppressed
  for `--format json` or `-o`.
- **Wide sparse row contract (34 columns).** Every row object has every column; non-applicable values are JSON
  `null` and empty CSV fields. CSV header is snake_case and JSON keys are its camelCase equivalents in order:
  `job,collection,config,particle,direction,value,unit,kind,temperature_k,electric_field_vm,status,ensemble,
  particle_symbol,charge,vacancy,tracker,transition,site,position,cell_a,cell_b,cell_c,target_particle,
  target_symbol,pair_i,pair_j,histogram,bin,energy_ev,energy_ev_per_cell,shell,distance_angstrom,variant,quantity`.
  `value` is finite or null (never NaN/Inf/negative zero), `unit` is always populated and equals
  `units[quantity]`, job metadata fields (`job`, `collection`, `config`, `kind`, `temperature_k`,
  `electric_field_vm`, `status`) are populated on every row (MMCFE rows carry the variant evaluation
  temperature; other rows carry the job temperature), and `particle`/`particle_symbol`/`charge`/`vacancy`
  populate species rows (pair rows leave particle empty and populate pair indices). Per-query row granularity
  follows the design table in §8.4: particle-count (per particle + total), lattice-meta (scalars including
  `A*B*C` and nullable volumes/time), ensemble-meta (lattice/tracked counts and densities per species + total),
  displacement/MSD/diffusion/mobility (per ensemble quantity/direction rows including null-guard rows),
  transition-mobility (per global tracker), correlation (self rows + ordered pair rows with full symmetric
  matrices), onsager (ordered pair rows with full matrix), static-tracking (tracker/cell/position rows),
  jump-statistics (summary + four histograms with bounds/underflow/overflow/bin rows),
  coordination (center rows + shell/species rows), mmcfe (per variant summary + curve rows with
  `energy_ev_per_cell`). API-only fields intentionally not exported in the 34 columns are
  `MmcfeVariantResult.ModelSignature`, `LatticeMetaResult.UnitCellVolumeAngstrom3`, and correlation/Onsager
  `TrackedCount` (available through the public API/`model_signature` consumers); MMCFE variant temperature is
  exported in `temperature_k`.
- `evaluation-v1` JSON report: `schemaVersion=1`, `kind:"evaluation"`, `ok`, `exitCode`, `summary`,
  `diagnostics`, `query`, `parameters`, `units`, `columns` (exact ordered JSON key list), `rows`. `parameters`
  contains exactly `packagePath`, `resultsPath`, `dir`, `query`, `where`, `jobs` (canonical effective selection,
  `"all"` when all package jobs selected), `jobIds` (sorted effective ids), `parallel` (resolved non-zero),
  `skipVacancies` (`!includeVacancies`), `yieldImmobile`, `coordinationMode` (`"cell"|"local"|null`),
  `maxDistanceAngstrom` (number or null), `temperatureK` (number or null), `format` (`csv|json`), `outputPath`
  (absolute path or null). `units` maps each emitted `quantity` to its unit string. Quantity-to-unit groups:
  counts/ratios `1`; lengths `m`; squared lengths `m²`; coordinates/distances `Å`; velocities `m/s`; diffusion
  `m²/s`; mobility `m²/(V·s)`; conductivity/sigma_norm `S/m`; frequency/migration `Hz`; temperatures `K`;
  fields `V/m`; times `s`; volumes `m³`; densities `m^-3`; energies `eV`/`eV/cell`; entropy `eV/K/cell`;
  Onsager `1/(J·m·s)`; fractional displacement/log DOS `1`. CSV is UTF-8 `\n` with RFC 4180 quoting, the
  invariant metadata block (`# format=mocassin.evaluation.csv`, `# formatVersion=1`, `# query=...`,
  `# parameters=<compact JSON>`, `# units=<compact JSON>`), the wide header, and rows in the identical order
  and values; `parameters.format` is the actual output format, so cross-format comparisons normalize that one
  field while comparing all other parameters, units, headers and row values exactly.
- Reserved commands remain `simulate`, `export`, full `clean` deletion (`CLI008`/2). `collect`/`evaluate` are
  implemented; new diagnostics are `RES001`–`RES012` in `Mocassin.Contracts.Results` and composed into
  `DiagnosticCatalog.Default`.

### 7. Resolved clarifications (F1–F10)

- `MmcfeVariantResult.ModelSignature` is the parameterized `models.signature` (not the compiled identity), so
  parameterization variants group separately in `SummarizeSamples`; the grouped SEM key includes signature,
  variant, temperature, and unit-cell count. The row contract above states the API-only fields not exported and
  the MMCFE variant temperature rule.
- `σ_total` uses the single all-or-nothing rule (null if any tracked carrier's `σ_s` is null); signed
  `σ_norm = σ_s/z_s` is pinned by formula vectors and transport tests.
- Exact public names/signatures: `CollectRequest`, `CollectOptions`, `CollectSummary`, `CollectJobOutcome`,
  `ResultCollector.CollectAsync`, `CollectOutcome`; `JumpBarrierHistogram` is the public six-member record in
  §5.2 with `GetEntries()`; concrete evaluations expose public constructors matching the base query/options
  shape; `Mocassin.Contracts.State` DTOs are the exact wire records/classes in `Mocassin.Contracts.State`.
- `collect.finished` carries all five outcome counts (`collected`, `skipped`, `failed`, `missing`, `invalid`);
  manifest events/schema/tests are updated additively.
- Coordination uses the column bound of the inverse row-vector cell matrix as stated above; non-orthogonal
  cells are covered by finite box tests.
- MMCFE chain alignment uses the deterministic reference/anchor BFS/overlap accumulator defined above and
  validates stored/recomputed `log_dos` within `1e-9`; multi-alpha values are pinned by tests.
- The fixture source has two explicit MMCFE MMC jobs: job 3 (`mmcfe-nostate`, run with
  `--extension builtin:mmcfe --no-state`) and job 4 (`mmcfe-nosaving`, authored `noSaving`, both with the
  built-in `mmcfe` config); job 2 is the normal MMC job with real state and solver output, job 1 is short KMC.
  Exact ids/commands/hashes are recorded in `tests/contracts/package-v1/README.md`.
- `DistanceToleranceAngstrom` and `MaxEntriesPerJob` are library-only; `--coordination-mode`,
  `--max-distance`, and `--temperature` are the CLI options; `parameters` records resolved values.
- Additive `fractional`: each `structure.positions[]` entry may have an optional finite length-3 `[fa,fb,fc]`
  array; `positions.Length` must equal `position_count`; the writer emits it for every position; either every
  position carries it (current packages) or none do (pre-change packages); old readers ignore it, all
  evaluations except coordination work on old packages, and coordination fails closed `RES012`.
- `dev/docs/specifications/README.md` status and `tests/contracts/evaluation/formula-vectors-v1.json` schema
  (see `tests/contracts/evaluation/README.md`) are updated; spec 22 consumes the same fixture unchanged.

## Interfaces and contracts

- `.msl` is opened read-only and never modified by evaluation or collection.
- `.msr` is bound to the package by `package_signature` and `package_format_version`; a mismatch is rejected.
- `.mcs` is read through the versioned schema of spec-18; `run_state_sha256` is verified when available.
- Evaluation outputs carry SI units, except energies in eV and lattice coordinates in Å; zero-field and zero-time
  quantities are `null`/`n/a`.
- Per-species and total values are separate; `N_s` is always the tracked ensemble size.
- Collection is transactional, idempotent, and writes only `.msr` and optional external state files.
- The public evaluation classes are pure over `JobContext` and safe for bounded parallelism.

## Acceptance criteria

- A collected ceria job can be queried and evaluated by id and metadata.
- Particle counts, MSD, diffusion, mobility, conductivity, and correlation match analytic or hand calculations.
- $D_\sigma$ is dimensionally correct and consistent with $\sigma = n q^2 D/(k_B T)$.
- Per-species and total transport values are reported separately, using tracked ensemble sizes.
- MSD is origin-based and documented as cumulative displacement from the initial state.
- Zero-field jobs return `n/a` transport values, not NaN or infinity.
- Correlation and Onsager matrices are symmetric.
- `collect` is idempotent, validates states before writing, and writes `.msr` only.
- An `.msr` from a different package is rejected.
- Corrupt or truncated states are rejected with job context.
- Evaluation of 1,000 jobs streams without loading all blobs.
- CLI CSV and JSON output includes units and metadata.

## Test strategy

| Test | Assertion |
| --- | --- |
| Formula property | FsCheck identities/conservation for diffusion/transport and Onsager symmetry on random values |
| Shared vectors | .NET and Python evaluation agree on manifest formula vectors |
| Acceptance | Real solver `.mcs` files produce expected evaluation summaries |
| MCS reader | MessagePack schema/version/lengths; corrupt files rejected |
| Counts | Lattice counts per particle |
| MSD/D | Analytic random walk |
| Mobility/σ | Nernst–Einstein consistency |
| Correlation | Symmetry and a known two-particle case |
| Static tracking | Velocity for a known displacement |
| Jump stats | Bins, under/overflow, accepted versus attempts |
| Coordination | Known shells and distances |
| Collect | Idempotent, transactional, invalid states skipped; writes `.msr` only |
| Results binding | Wrong package signature/version rejected |
| Species transport | Per-species and total values match hand calculations |
| Origin MSD | Tracker displacement from the initial state matches the analytic walk |
| Streaming | 1,000-job metadata/evaluation streams in order with bounded buffers, lazy corrupt/oversize blobs, early stop and cancellation |
| Collection batching | Bounded 100-row batches, external-state byte release, transaction rollback on existing-store failure |

## Dependencies

- Depends on spec-18 for the `.mcs` schema and reader semantics.
- Depends on the immutable package/results contract in [`data-contracts.md`](data-contracts.md) and
  [`../adr/0011-immutable-package-and-results-store.md`](../adr/0011-immutable-package-and-results-store.md).
- Uses the transport and MSD definitions in
  [`../adr/0012-transport-and-msd-definitions.md`](../adr/0012-transport-and-msd-definitions.md).
- Constrains spec-21 (analysis), spec-22 (Python reader), spec-28 (GUI collection/dashboard), and spec-29 (parity
  and performance).
- Open question: Parquet export is optional and may be deferred without changing the evaluation contract.

## Risks

| Risk | Mitigation |
| --- | --- |
| Formula/unit errors | One physics module, dimensional tests, golden values |
| Large blobs | Metadata-first queries, on-demand loading, bounded in-memory state |
| Reader lifetime bugs | Owned arrays, no pinned buffers, deterministic disposal |
| Attempt versus accepted semantics | Expose both and document |
| Collection races | Transactions, hashes, idempotent updates, exclusive lock |
| Silent species merging | Explicit per-species and total outputs |
