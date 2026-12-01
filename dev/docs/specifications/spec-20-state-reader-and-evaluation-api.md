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
        string packagePath, string resultsPath, CancellationToken ct);
    public PackageInfo Package { get; }
    public ResultsInfo Results { get; }
    public IAsyncEnumerable<JobInfo> QueryJobsAsync(JobQuery query, CancellationToken ct);
    public Task<JobContext> LoadJobAsync(int jobId, CancellationToken ct);
    public Task<ParameterizedModel> LoadModelAsync(string signature, CancellationToken ct);
}
```

- Use `Microsoft.Data.Sqlite` directly, not EF Core.
- Open `.msl` read-only (`Mode=ReadOnly`, `Cache=Private`) and require no `-wal`/`-shm` files.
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
    public static McsReader Open(string path);
    public static McsReader FromBytes(ReadOnlyMemory<byte> bytes);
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

- Deserialize the whole document with `MessagePackSerializer.Deserialize<McsDocument>(stream, options)`.
- Validate `format == "mocassin.mcs"`, `formatVersion`, metadata (cell vectors, particle charges/symbols/vacancy
  flags, temperature, field), lattice length, particle indices, tracker counts, mobile mapping, histogram bins,
  and finite numeric values.
- The `lattice` field is a MessagePack `bin`; trackers are arrays of `[f64;3]`; counters and histograms are arrays.
- Missing optional fields, especially KMC fields in MMC states, are treated as empty.
- Unknown fields are ignored; unknown `format` or version is rejected.
- Verify `.msr` `run_state_sha256` before deserializing when the state came from a collected result.
- No memory mapping, pinned arrays, native structs, or section table. The documented workload is below 4 GiB, so
  in-memory deserialization is acceptable; stream if profiling shows a need.

### 3. Job and model context

```csharp
public sealed class JobContext : IAsyncDisposable
{
    public JobInfo Info { get; }
    public ParameterizedModel Model { get; }
    public McsReader PrimaryState { get; }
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
- Per global tracker:
  - `AttemptCount = Σ bins + underflow + overflow`;
  - `AcceptedCount` from counters;
  - `EstimatedJumpCount` from the attempt histogram reweighted by $K_{norm}\exp(-E/kT)$ if needed;
  - `MigrationRate = EstimatedJumpCount/(tN)` or `AcceptedCount/(tN)`; expose both.
- `GetEdgeEntries`, `GetPositiveConfigurationEntries`, `GetNegativeConfigurationEntries`, and
  `GetTotalBarrierEntries` return `(energy, count)` arrays.
- Document the difference from the original's rejected-only logging.

**Coordination**

- For each center site/position and center particle, sample neighbors within `maxDistance` in Å.
- Group shells by distance, output sorted by distance.
- $CN = count / number\_of\_centers$.
- Average per symmetry-equivalent site (`CellSiteCoordination`) or per lattice position
  (`LocalSiteCoordination`).
- Skip void occupations; map target particles by index.
- Local coordination is large; document and stream or limit it.

**MMCFE free energy**

- Parse `mmcfe.db` (spec-19), never legacy `mmcfelog.db`.
- Implement the Wang–Landau/Valleau–Card chain with explicit per-cell normalization.
- The unit-cell count is `A*B*C`, not `A+B+C`.
- Expose $F(T)$, $U(T)$, $S(T)$, per-defect variants, and SEM over samples.
- Document normalization and validate against a two-state analytic model.

### 5. Collection

`mocassin collect <package.msl> [--results <file.msr>] [--external-states] --dir <root>`:

1. Open `.msl` read-only and validate schema/version; query job ids and expected `Job%05d` folders.
2. For each folder: read `solver.json` (exit code, abort reason, state paths); read `run.mcs`/`prerun.mcs` if
   present; read logs; validate MessagePack schema, signature, and lattice size; compute SHA-256.
3. Open or create `.msr` (default `<package>.msr`) under an exclusive `.msr.lock`; verify `package_signature`.
4. Upsert `results` in a transaction in batches of about 100 rows, idempotently: status, exit code, timestamps,
   wall time, stdout, blobs, hashes, error message.
5. Skip unchanged results unless `--force`.
6. Report collected, skipped, missing, invalid, and failed counts.
7. Commit, fsync, release the lock, and leave `.msl` untouched.
8. Never delete job folders; `mocassin clean` is the explicit removal path.

- `--jobs` limits collection; `--dry-run` validates without writing.
- `--external-states` stores large `.mcs` files next to `.msr` and records relative paths and hashes; the default
  embeds states up to 1 GiB. External files are written atomically before the `.msr` transaction commits.
- `--json` emits a summary.
- The collector is implemented in .NET, not Python, so it shares the MCS reader and validation.

### 6. Evaluation CLI

```text
mocassin evaluate <project.msl> [--results <file.msr>] --query <name> [--where <expr>]
                  [-o <file>] [--format csv|json|parquet] [--jobs <range>] [--parallel <n>]
```

Queries: `particle-count`, `ensemble-meta`, `lattice-meta`; `displacement`, `msd`, `diffusion`; `mobility`,
`transition-mobility`; `correlation`, `onsager`; `static-tracking`, `jump-statistics`, `coordination`; `mmcfe`.

- `--where` supports a safe expression subset (kind, collection, config, temperature, field, status) or a small
  filter DSL; no arbitrary code.
- Output includes units, job metadata, and query parameters in a header or manifest.
- CSV is long-format (`job,collection,config,particle,direction,value,unit`); JSON is an array of result objects.
- Parquet is optional (spec-21) for large datasets.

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
| Formula property | MSD/diffusion/mobility/conductivity identities hold on random walks and arrays |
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
| Streaming | Memory stays bounded for many jobs |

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
