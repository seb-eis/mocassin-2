# Spec 11 — Simulation Package and `.msl` Writer

## Purpose

Write the complete, reproducible input for the Rust solver: one immutable file containing the shared parameterized
model, per-job initial lattices, and settings. Results are written to a separate `.msr` store. The writer must be
streaming enough for thousands of jobs and safe against partial or corrupt output, and a read-only verifier must be
able to prove that a published package is internally consistent.

## Scope

In scope:

- the `.msl` v1 SQLite schema, pragmas, publication barrier, and `models`/`lattices`/`jobs` tables;
- the Contracts model, job, and lattice payload DTOs and their Zstd+MessagePack encoding;
- mapping from the real compiled/parameterized types (`CompiledModel`, `ParameterizedModel`,
  `ParameterizationValues`, `JobDescriptor`, `GeneratedLattice`, `DopingReport`, compiled optimizers, solver-job
  flags);
- the additive per-image pair-link field on the compiler preview and the regenerated signature fixtures;
- finalization of the lattice signature projection and the write-time parameterization re-encode;
- content addressing and deduplication of models and lattices, streaming job insertion, bounded memory;
- package contract manifest entries, generated schema, fixture descriptors, and checked-in `.msl` fixtures;
- a read-only inspection/verification library over a published package, including `PKG` diagnostics.

Out of scope:

- CLI commands (`build`, `inspect`, `verify`, `--jobs`, `--parallel`, `--force`, progress) — build orchestration owns
  them and consumes this writer and verifier;
- results storage, `.msr` schema, `.mcs` decoding, evaluation queries;
- the Rust reader (produces only the contract and the fixture it consumes);
- project JSON, parameterization-template, job-template, or supercell changes;
- a validation stage — build orchestration owns the Build-stage adapter; this layer returns a build report and
  warnings;
- append-to-existing-package, external-results mode, `.bak` backups;
- `.mcs` compression or any custom binary header. `.msl` payloads are standard MessagePack maps inside standard
  Zstd frames.

### Original reference

`.msl` was an EF Core SQLite database with separate tables for job packages, structure/energy/transition/lattice
models, environments, pair/cluster tables, jump collections/directions, job metadata, and results. Large arrays were
raw native structs (`Array_t`) in blobs; jobs referenced shared model rows by integer IDs. The builder created the DB,
added rows, saved changes, and embedded the project XML and build template XML. Hard limit: 99,999 jobs per package.
Results were MessagePack `.mcs` blobs in `JobResultData`. Journal mode was WAL during build, then switched to DELETE;
`vacuum` ran on save.

The new format keeps SQLite (a single-file, transactional artifact) but uses a small, explicit, versioned schema,
standard MessagePack payloads, and Zstd frames, with no native structs and no results table.

## Design

### 1. Schema, pragmas, and version metadata

- `application_id = 0x4D4F4353` (`"MOCS"`), `user_version = 1`, `schema_info.format_version = '1'`.
- `schema_info` rows: `format_version`, `app_version`, `created_utc`, `project_id`, `generator`, `job_selection`,
  `symmetry_contract_version`, `space_group_data_version`, `space_group_data_sha256`. `app_version` is the entry
  assembly's informational version; `generator` is `mocassin .NET <app_version>`; `created_utc` comes from
  `PackageBuildRequest.CreatedUtc`, never the clock.
- The `jobs` table keeps only build-time or payload-derived values. No `norm_factor`, no `base_frequency_hz` (no
  build-time value exists; the solver derives every factor). No `results` table, no `job_metadata` view, no legacy
  table.
- Build-time pragmas: `journal_mode=WAL`, `synchronous=NORMAL`, `foreign_keys=ON`, `page_size=8192` (before the first
  table), `temp_store=MEMORY`, `application_id`, `user_version`. One transaction per `BatchSize` jobs (default 500),
  not one per job. On completion: `PRAGMA wal_checkpoint(TRUNCATE)`, `PRAGMA journal_mode=DELETE`, `PRAGMA optimize`,
  close. No `VACUUM` by default; `PackageBuildOptions.Vacuum` (`--compact`) runs it before publication.
- One model row per package in v1. The schema keeps `jobs.model_id` as a foreign key so a later version can store
  several parameterizations of one compiled model, but `WriteModelAsync` is called exactly once; a second call with a
  different signature is a contract error. This matches one selected parameterization per package and removes the
  ambiguity of which model a job references. The read-only verifier rejects a package with more than one model row
  and the Rust reader rejects it on open, so v1 model linkage is unambiguous.

### 2. Writer API and publication pipeline

```csharp
public sealed record JobPackage(JobDescriptor Descriptor, GeneratedLattice Lattice);

public sealed record PackageBuildRequest(
    string TargetPath,            // final .msl path; temp file is written beside it
    Guid ProjectId,
    string JobSelection,          // "all" or "1-100,250"; validated non-empty
    DateTimeOffset CreatedUtc);   // supplied, never read from the clock

public sealed record PackageBuildOptions
{
    public bool Overwrite { get; init; }
    public int CompressionLevel { get; init; } = 3;   // Zstd quality, 1..19
    public bool Vacuum { get; init; }
    public int BatchSize { get; init; } = 500;
    public long AdvisorySizeBytes { get; init; } = 2L * 1024 * 1024 * 1024;
}

public sealed record PackageWriteResult(
    string Path,
    string Sha256,                // SHA-256 of the exact published bytes
    int JobCount, int ModelCount, int LatticeCount, long SizeBytes,
    ImmutableArray<Diagnostic> Warnings);   // PKG009 and future advisory build warnings

public interface ISimulationPackageWriter : IAsyncDisposable
{
    Task WriteModelAsync(ParameterizedModel model, CancellationToken cancellationToken = default);
    Task WriteJobAsync(JobPackage job, CancellationToken cancellationToken = default);
    Task<PackageWriteResult> CompleteAsync(CancellationToken cancellationToken = default);
}
```

`SimulationPackageWriter.Create(PackageBuildRequest request, PackageBuildOptions options)` is the factory. Every call
performs bounded synchronous SQLite/encode work on the caller's task; there is no fake `Task.Run`. The temporary
build file is `<target>.tmp-<pid>-<random>` (so `<name>.msl.tmp-*` for a `.msl` target, matching the ignore pattern).

Pipeline:

1. Validate the target path; if it exists and `Overwrite` is false, fail before creating anything.
2. Create the temp file in the target directory and open SQLite on it.
3. Set pragmas, create the schema, and write `schema_info` once the model is known (symmetry provenance comes from the
   compiled model).
4. The caller has compiled/parameterized once. `WriteModelAsync` maps the model, encodes the payload, re-encodes the
   parameterization projection from the payload it just built, compares it with `ParameterizedModel.Signature`, and
   inserts the row. A mismatch is a contract error, not a diagnostic.
5. Stream `JobPackage` items:
   - map the lattice, encode it, and insert/reuse the row by signature;
   - map the job, derive the solver-job flags word, encode it, and insert the row with the denormalized columns (all
     job rows carry the request's `created_utc`);
   - commit every `BatchSize` jobs and honour cancellation between batches.
6. `CompleteAsync`: checkpoint, switch to DELETE, optionally `VACUUM`, close, hash the temp file, `fsync` it and the
   containing directory, then atomically rename over the target.
7. `DisposeAsync` without `CompleteAsync` deletes the temp file. Any exception deletes the temp file and leaves an
   existing package untouched. Orphaned `.msl.tmp-*` files from a crashed process are inert and may be cleaned by a
   maintenance command.

The writer never holds all jobs or lattices in memory. `WriteJobAsync` requires a model first and `CompleteAsync`
requires exactly one model and at least one job; both are contract guards (`InvalidOperationException`), because build
orchestration has already reported user-data errors.

### 3. Payload encoding

All payloads are MessagePack maps with snake_case keys, encoded with explicit key names (no contractless resolver) and
untrusted-data security, then compressed with a standard Zstd frame (in-box `System.IO.Compression.ZstandardEncoder`/
`ZstandardDecoder`, one one-shot encoding path, quality = `PackageBuildOptions.CompressionLevel`; no dictionaries, no
custom framing). Readers ignore unknown keys within the current major and reject an unsupported `format_version`.

- **Model payload.** `format_version = 1` is the payload-encoding version, independent of the compiled-model format
  version. The mapping is mechanical and one-way:
  - `signature` = parameterization signature; `model_signature` = compiled-model signature; the three symmetry fields
    come from the compiled-model header.
  - `particle.charges/symbols/is_vacancy/count` come from the compiled particle table in dense index order, void at
    index 0.
  - `structure.cell_vectors_ang` is `[a, b, c]` in ångström, so fractional → Cartesian is $f_a a + f_b b + f_c c$.
    `positions` are ascending P with `vector4 = [cellA, cellB, cellC, P]`, `site_index`, `stable`, `particle_ids`
    = the ascending compiled indices set in the allowed-particle mask, and the additive optional `fractional`
    canonical P1 coordinates `[fa, fb, fc]` (the current writer always emits finite three-value arrays with each
    coordinate in `[0, 1)`; pre-change packages omit it and remain readable; explicit `nil` equals absence; no
    version/signature change). A package that maps a direction into translation-equivalent starts must carry
    consistent `fractional`/`node_displacements` geometry; otherwise initialization fails closed with a
    rebuild-required error, while legacy packages without cross-bucket mappings still load. `environments` carry
    `selection_particle_mask`, `pairs`, `clusters`, and `update_particle_ids`:
    - a pair entry is `{target_position, offset, energy_id}`, **one entry per periodic image**, mapped one-to-one from
      a compiled pair link: `target_position = TargetP`, `offset = [Offset.A, Offset.B, Offset.C]`,
      `energy_id = PairTableIndex`. The compiler emits one compiled link per equivalent image (representative
      included), so the existing four-field link projection signs every runtime image and the writer needs no extra
      expansion. Offsets are unique within an environment; `distance_bucket_fm` is not persisted.
    - a cluster entry is `{cluster_id, byte_position}` (`byte_position = SiteSlot`).
    - `static_trackers_per_cell = position_count × (particle_count − 1)` (dense per-cell v1 layout, a recorded
      deviation from the original sparse compiled static mapping); `global_tracker_count = global tracker array
      length`.
  - `energy.pair_tables[i].energies` = applied pair table $i$; one table exists per shared reference-site
    `EnergyId` (all P1 multiplicity copies and stable directions share it; stable tables are symmetric under particle
    exchange, reciprocal chiral partners share one table, unstable–stable tables are ordered);
    `energy.cluster_tables[i].energies` = applied group values in compiled occupation order;
    `energy.defect_background` = applied site energies (dense `[position][particle]`, void at column 0). Compiled
    defaults are never encoded.
  - `transitions.jump_collections` = `{kind, transition_id, mobile_particle_mask, rule_ids, direction_ids}`;
    `jump_directions` = `{object_id, position_id, collection_id, path, movement, path_vector, length, is_inverse,
    node_displacements?}`;
    `jump_rules` = `{rule_id, collection_id, state0, state1, state2, frequency_hz = applied absolute frequency,
    static_correction = nil, tracker_order, mobile_tracker_order}`. Directions own the materialized geometry:
    `node_displacements[i] = x_i - x_0` is the fractional P1 field geometry the solver combines with the rule's
    `q(S2_i) - q(S0_i)`; the writer always emits it with the path length, while older packages omit it and remain
    readable (nonzero-field evaluation fails closed until rebuilt). Rules own only the abstract chemistry: the
    three state codes, absolute frequency, null static correction, and tracker identities; they carry no
    movement, path vector, or Cartesian charge-transport vector. `tracker_order` is a variable-length `u8[]`
    copied from the compiled rule: one entry per path node, each a global tracker index or `0xFF`.
    `mobile_tracker_order` is the optional additive per-node mobile identity permutation derived from the rule's
    S0->S2 endpoint state flow; the current writer always emits it, while packages written before the member
    existed omit it and remain readable (KMC identity tracking fails closed on absence). The writer asserts both
    arrays have the collection path length (the state-code node count), every non-sentinel `tracker_order` value is
    below `global_tracker_count`, and `mobile_tracker_order` is a permutation of the path nodes.
  - `jump_count` is the compiled `[position][particle]` count table; `jump_mapping` is the flat concatenation of the
    mappings in `[position][particle][relative]` order, so the reader derives offsets from prefix sums of
    `jump_count`. A test pins the compiled offsets against those prefix sums.
  - `static_tracker_mapping` is a dense `[position][particle] → tracker offset` array with `-1` for "none";
    `global_tracker_mapping` is a dense `[collection][particle] → tracker index` array with `-1` for "none". The
    tracker models in `simulations` reference the same indices.
  - `simulations[].default_settings` carries the compiled runtime defaults; `flags` contains only the authored bits
    0–3 (derived intent is per job); `field_direction` is the normalized Cartesian vector so model and job payloads
    use one representation. `tracker_models` are definitions only.
  - Cluster tables carry the optional `code_expansions` member: a strictly ascending `expanded_codes:[u64]` array and
    a parallel `canonical_indices:[u32]` array mapping every raw slot tuple to `occupation_codes`/`energies`. It is
    produced from the compiler's already-computed expansion map, is not a signature input (the model signature
    already binds those codes), and is required for non-P1 multi-member clusters: the primary ceria two-member
    $\pm 0.25$ cluster reduces 8 raw tuples to 6 canonical codes, and without the map two of the eight assignments
    fail as a missing occupation code. No runtime symmetry is added to the solver.
- **Lattice payload.** `{format_version, lattice_size, position_count, lattice}`. `lattice` is the generated particle
  byte array in the row-major layout. No doping summary is stored in the lattice: the identical particle array must
  dedupe regardless of which job's doping request produced it, and the job payload already carries the summary.
- **Job payload.** `simulation_index`, `kind`, all resolved settings, `flags` from the solver-job-flags composition,
  `selection_optimizers` from the compiled optimizers, `doping_info` from the generated lattice, and `extensions` as
  `{id, config_json}`.
- `config_json` is the UTF-8 canonical JSON text of the extension config, produced by the same canonicalizer the
  project hash uses (exposed as a small public Core helper). It is stored as a MessagePack `str`, not a map: extension
  config numbers are opaque and must keep the authored token, which an `int64`/`float64` map cannot represent for
  integers above $2^{63}$. Extensions are sorted by `id`.
- The writer verifies round-trip decoding of every payload it encodes before insert; on mismatch it fails and deletes
  the temp file.

### 4. Content addressing, dedup, and determinism

- `models.signature` is the parameterization signature and the uniqueness key. Insert uses
  `INSERT … ON CONFLICT(signature) DO NOTHING` plus a lookup of the existing `model_id`.
- `lattices.signature` is `LatticeSignatureV1`, a domain-separated SHA-256 over the canonical MessagePack projection
  `[format_version(u64), model_signature(string), lattice_size(u64×3), position_count(u64), particles(bin)]`. It
  binds the compiled-model identity because lattice entries are compiled particle indices, and excludes build
  metadata and the doping summary.
- Dedup uses an in-memory `signature → id` map plus the unique index; exact matches insert once. Two jobs with the
  same particles share one row; a doping request that yields different particles produces a different row.
- Determinism: the same project, selected parameterization, and job set produce identical model and lattice signatures
  and an identical **canonical package summary** (`package-summary-v1`). Stored bytes may differ only in build
  metadata (`created_utc`, `app_version`, `generator`), file size, payload byte hashes, and SQLite/Zstd implementation
  details; no golden test compares raw file bytes.
- The canonical summary includes the normalized `schema` block, one entry per model (signatures, payload format
  version, table/rule counts), the distinct lattices sorted by signature, and one entry per job (IDs, names, indices,
  settings, lattice size, `doping_info`, `flags`, `seedHex`). It excludes `created_utc`, `app_version`, `generator`,
  size, and payload byte hashes. Checked-in fixtures store it beside the `.msl`.

### 5. Verification and inspection

`Mocassin.Results.Packages` owns the read-only `.msl` structural reader used by the `inspect`/`verify` commands and
later by evaluation. `Mocassin.Packages` must not own general `.msl` reading.

```csharp
public sealed record PackageModelInfo(
    string Signature, string ModelSignature, int PayloadFormatVersion, long PayloadBytes);

public sealed record PackageCollectionInfo(
    string Kind, string CollectionName, string ConfigName, int JobCount);

public sealed record PackageInspection(
    int FormatVersion, string AppVersion, DateTimeOffset CreatedUtc, Guid ProjectId,
    string Generator, string JobSelection,
    string SymmetryContractVersion, string SpaceGroupDataVersion, string SpaceGroupDataSha256,
    ImmutableArray<PackageModelInfo> Models, int LatticeCount, int JobCount,
    ImmutableArray<PackageCollectionInfo> Collections,
    double MinTemperatureK, double MaxTemperatureK,
    double MinElectricFieldVm, double MaxElectricFieldVm,
    long SizeBytes, double LatticeReuseFactor);   // jobCount / latticeCount

public sealed record PackageVerificationCheck(string Code, bool Passed, string Message);

public sealed record PackageVerificationReport(
    bool IsValid,
    ImmutableArray<PackageVerificationCheck> Checks,
    ImmutableArray<Diagnostic> Diagnostics,      // PKG codes
    PackageInspection Inspection);

public sealed record PackageVerificationOptions(
    long MaxModelPayloadBytes = 512L * 1024 * 1024,
    long MaxJobPayloadBytes = 8L * 1024 * 1024,
    long MaxLatticePayloadBytes = 512L * 1024 * 1024,
    long AdvisorySizeBytes = 2L * 1024 * 1024 * 1024);

public interface IMslPackageInspector
{
    Task<PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default);
    Task<JsonDocument> BuildCanonicalSummaryAsync(string path, CancellationToken cancellationToken = default);
}

public interface IPackageVerifier
{
    Task<PackageVerificationReport> VerifyAsync(
        string path, PackageVerificationOptions options, CancellationToken cancellationToken = default);
}
```

The inspector and verifier are separate because `inspect` must work on a package that fails some checks (it reports
what it can read and records errors), while `verify` runs the complete ordered check list.

Checks, in order (each produces one check and zero or more diagnostics):

1. SQLite opens read-only (`Mode=ReadOnly`, `Cache=Private`, `query_only=ON`) and `PRAGMA integrity_check` returns
   `ok`; required tables, indices, and columns exist; no `results` table and no `-wal`/`-shm` sidecar.
2. `application_id`, `user_version`, and `schema_info` agree with each other, with `format_version = 1`, and with the
   manifest constants; `project_id` is a GUID, `created_utc` parses, and the symmetry provenance rows are present.
3. The package has at most one model row (a v1 package with more than one model row is rejected); every job
   references an existing model and lattice; `job_id` is unique, positive, and ascending; the
   `(collection_index, config_index, job_index)` triple is unique; names are non-empty.
4. Every payload decodes within the explicit decompressed-size bound: model and job from options; a lattice is bounded
   by $4 \times a \times b \times c \times positionCount$ from its referencing job row and the referenced model
   payload's position count, always capped by `MaxLatticePayloadBytes`; an orphan lattice row (no referencing job), or
   one whose model payload did not decode, uses that cap as its fallback. Every payload's `format_version` matches the
   column.
5. Model and job payload invariants: the particle count is 1–64 with matching arrays, finite charges, zero void
   charge, non-vacancy void, and non-empty symbols; `position_count > 0`, the position/environment arrays match it,
   `site_count <= position_count`, `interaction_range` has four values with non-negative cell bounds, cell vectors
   are a finite 3×3 matrix, and `static_trackers_per_cell == positionCount × (particleCount − 1)`; every particle,
   position, site, environment, pair, cluster, collection, direction, rule, tracker, and mapping index is in range.
   `vector4` is `[0,0,0,P]` at index `P`; `selection_particle_mask` and collection masks set no bit above
   `particle_count`; pair offsets are within `interaction_range`, pair entries within one environment are unique by
   `(target_position, offset)`, and cluster `byte_position < 10` (the ten-slot six-bit occupation-code bound, not
   `site_count`). Rule `state0`/`state1`/`state2` values are
   below `particle_count` in every six-bit slot, use no bits above the collection path length, are admitted by the
   collection-union mask, preserve the non-void symbol multiset and charge within `1e-9`, and have `state1 == 0`
   for MMC. A direction has `position_id` and `collection_id` in range, a 2–10-node path with four-component nodes
   whose P index is below `position_count` and whose node zero is `[0,0,0,position_id]`, a matching-length movement
   list of finite three-vectors whose cell-vector sum equals finite `path_vector` and whose norm equals non-negative
   finite `length`, and a present `node_displacements` matching the path with finite three-vectors. Collections
   match their owned direction/rule lists and share one path length; `tracker_order` is non-empty, has one entry per
   collection path node, and every non-sentinel value is below `global_tracker_count`; `mobile_tracker_order`, when
   present, is a path-node permutation of the same length (absence is accepted for packages written before the
   additive member). Jump-count/mapping and tracker-mapping lengths match the declared dimensions, prefix sums fit
   32 bits, buckets contain no duplicate direction, and tracker mapping values are `-1` or in range. Pair-table
   lengths are $particleCount^2$; cluster occupation/energy/mapping lengths agree and mapping/occupation codes obey
   their ascending order, six-bit slot, and particle bounds; `defect_background.Length == positionCount ×
   particleCount`; no NaN/Inf appears in required numeric fields; cluster code expansions, when present, are
   strictly ascending, within the six-bit slot/particle bounds, and map valid canonical entries. Every simulation
   has a valid kind, unique in-range collection ids whose kinds match, ascending in-range tracker lists (empty for
   MMC), and validated default settings; every job has a valid kind, an in-range `simulation_index` whose
   simulation kind matches, validated settings (finite positive temperature/target, normalized unit field direction
   for a positive modulus, finite optional fields, MMC/KMC-only fields), sorted in-range selection optimizers, and
   extensions sorted strictly ascending by id.
6. The model's parameterization projection re-encodes to `models.signature` and the payload's `signature` from the
   stored absolute `frequency_hz` values — never from a factor × maximum. `model_signature` is a 64-hex identity
   string and is not re-encoded from the payload (the compiled projection signs inspection-only stable IDs).
7. The lattice projection re-encodes to `lattices.signature` using the `model_signature` of the model referenced by
   each referencing job's `model_id` (not a first model row); `lattice.position_count` equals that referenced
   model's `position_count`; `lattice_size` is positive with the product `a·b·c·position_count` computed in checked
   64-bit arithmetic and rejected on overflow or above `2,147,483,647`; `lattice.Length` equals that product; every
   particle index is below the referenced model's particle count. An orphan lattice (no referencing job) uses the
   sole decoded model in v1, or fails closed when no unique model exists.
8. Payload-derived `jobs` columns equal their payload values: model/lattice IDs by signature, kind, temperature,
   electric field, target MCSP, write-out count, pre-run MCSP, time limit, min success rate, lattice dimensions,
   `doping_info`, and `flags`; the referenced model and lattice rows are the job's actual linkage. Authored/build
   metadata (collection/config names, the three indices, seed, `created_utc`) has no payload counterpart and is
   checked for presence/format/uniqueness instead.
9. `flags` has no reserved bits (8–31), exactly one kind bit; `usePrerun` is set if and only if the job is KMC and
   `pre_run_mcsp > 0`; `useDualDofCorrection` is clear for MMC; an MMC job has `pre_run_mcsp = 0`.
10. Package size is compared with `AdvisorySizeBytes` (warning only).

`PKG` codes (Contracts-owned descriptors; anchors in `../../../docs/reference/diagnostics.md`):

| Code | Severity | Check |
| --- | --- | --- |
| `PKG001` | error | Not a readable SQLite database or `PRAGMA integrity_check` failed |
| `PKG002` | error | `application_id`, `user_version`, or `format_version` missing or unsupported |
| `PKG003` | error | Required table, index, column, or `schema_info` key missing or malformed |
| `PKG004` | error | Payload is not a valid Zstd frame/MessagePack map, or exceeds the decompressed-size bound |
| `PKG005` | error | Parameterization or lattice signature does not match its re-encoded projection |
| `PKG006` | error | Job/model/lattice reference, job ID, or unique triple is invalid |
| `PKG007` | error | A payload-derived job column disagrees with its payload value |
| `PKG008` | error | The package is not immutable: a `results` table or a `-wal`/`-shm` sidecar is present |
| `PKG009` | warning | Package size exceeds the advisory limit |
| `PKG010` | error | A payload value is out of bounds (table lengths, particle/position indices, tracker order, mappings) |

Bounds are enforced before allocation; a malformed or hostile package produces a report with `PKG` errors, never an
unhandled exception or an unbounded allocation. Verification never mutates the package. `IsValid` is false only when
an error-severity diagnostic is present; `PKG009` records its check without failing.

Diagnostic ownership: `PKG` descriptors live in `Mocassin.Contracts.Packages`; `Mocassin.Packages` concatenates them
into the composed catalogue so the docs-drift test and build-side lookup see them; `Mocassin.Results` builds its
diagnostics directly from the same descriptors and does not reference `Mocassin.Packages`.

### 6. Contract deltas and pre-release finalization

`.msl` has never been released, so these are pre-release finalizations, not migrations. The canonical-signature
pre-release exception covers the signature layout, and the manifest gains a matching "pre-release package-shape
finalization" rule: while no released `.msl` exists, the package table/payload shape may be finalized at
`formatVersion = 1`, with the version-bump rule resuming at the first released package. Each delta is applied in the
same change as the code that needs it, with regenerated artifacts and fixtures:

1. `signatures.lattice` is finalized to the five fields above: `dopingInfo` is removed (doping provenance lives on the
   job) and `modelSignature` is kept (particle indices are model-specific). `status` becomes `final`.
2. `formats.package.payloads` is added to the manifest with the **top-level** model, job, and lattice payload keys,
   types, required flags, and payload `formatVersion` values. Nested maps stay typed as `object`/`array`. The
   generator emits a **separate** `package-payloads-v1.schema.json`; the existing `package-v1.schema.json` stays the
   SQLite row schema. Payload schemas use `additionalProperties: true` (readers ignore unknown keys within a major),
   unlike the row schema.
3. The undefined `jobs.norm_factor` and `jobs.base_frequency_hz` columns are removed from the manifest and the SQL
   contract.
4. `jump_collections` has no `object_id` field: the dense index plus `transition_id` already identify a collection.
   `jump_directions.object_id` stays (its compiled source is the direction object ID).
5. The lattice payload drops `doping_info`; the job payload and `jobs.doping_info` keep the canonical summary.
6. `extensions` entries become `{id, config_json}` with canonical JSON text.
7. `electric_field_direction` is the normalized Cartesian unit vector derived from the authored fractional direction;
   a zero modulus stores the normalized authored direction when non-zero and `(1,0,0)` when the authored vector is also
   zero.
8. `schema_info` gains the three symmetry provenance rows; the writer requires every model it writes to share them.
9. The job payload's jump-mapping/tracker-mapping shapes and `particle_ids` ordering are stated explicitly.
10. Environment pair entries become one entry per periodic image `{target_position, offset:[i32;3], energy_id}`. The
    compiler adds the equivalent-image list to its preview and emits one compiled link per image. The existing
    four-field link projection in the model signature then signs every runtime image; its **values** change for
    multi-image shells, so the model projection vectors, parameterization vectors/`signature-vectors.json`, and
    checked-in sample `modelSignature` values are regenerated in the same change. The projection schema is unchanged,
    and `distance_bucket_fm` is not persisted (the table index is the energy identity).
11. `tracker_order` becomes a variable-length `u8[]` with one entry per path node (global tracker index or `0xFF`),
    matching the compiled rule and the model signature; the fixed-width shape and the "path node index" wording are
    corrected.
12. The `package-summary-v1` inspector projection is defined in the data contract and used for determinism, fixtures,
    and benchmark evidence.
13. `PKG001`–`PKG010` are defined with severities and check mappings, and the descriptors are Contracts-owned with the
    composed catalogue including them in `Mocassin.Packages`.
14. Package-reference edges record their licence results from the dependency check. Under the .NET 11 toolchain the
    payload codec is the in-box Zstandard API, so no third-party compression dependency remains; the
    `Microsoft.Data.Sqlite` edge remains (MIT), and its transitive `SQLitePCLRaw` packages are Apache-2.0.
15. `mobile_tracker_order` is an additive optional `u8[]` member on `jump_rules`, carrying the compiled mobile
    identity permutation separately from the global `tracker_order`. It is derived from the rule's actual S0->S2
    endpoint state flow in path order (including explicit reverse orientation and charge-state particle exchange),
    is not a new model-signature input, and leaves payload `format_version = 1`. Current packages always emit it;
    older packages omit it and remain readable, but KMC tracking fails closed with a rebuild error rather than
    guessing the identity transfer.
16. The transition rule/direction split removes `charge_transport_vector` from `jump_rules`, adds the optional
    direction member `node_displacements` (`[[f64;3]]`, fractional P1 `x_i - x_0`), and makes the compiled rule
    identity abstract (`rule-geometry-id/v2` over transition kind/id, pattern, and state triplet, with no direction
    geometry). Existing packages that still carry `charge_transport_vector` remain readable and ignore the removed
    key; packages that omit `node_displacements` remain readable, but nonzero-field evaluation fails closed with a
    rebuild diagnostic instead of consulting a stored vector. The model signature projection changes (direction
    geometry and abstract rule fields) and its fixtures/signature vectors are regenerated in the same change.

Fixture consequences: regenerate generated contract artifacts, add lattice projection `.bin` vectors and metadata,
extend the signature-vector list, and run the lattice projection checker in the contract gate. No previous-major
`.msl` fixture exists; the first released major starts the current+previous policy, and this shape records a
current-only fixture layout so the policy can start at v2.

### 7. Bounds, performance, and failure behaviour

Targets (benchmark laptop class, .NET 11 Release):

- 10,000 small jobs (10×10×10 ceria, ~1,000 positions) in under 10 minutes and under 2 GB peak RSS;
- model payload under 50 MB for a complex model;
- job insertion throughput at least 100 jobs/s after compilation and lattice generation.

The writer warns (through `PackageWriteResult.Warnings`, surfaced by build orchestration) when the package exceeds
`AdvisorySizeBytes`, and suggests fewer duplicate jobs, smaller supercells, external result storage later, or
`--compact` compression. There is no silent failure and no unbounded in-memory buffering: payloads are encoded per
model/job, lattices one at a time, and jump/tracker arrays are written as flat arrays.

Failure behaviour: a cancelled or failed build deletes the temp file and leaves an existing package intact; a
disk-full/IO error surfaces as `IOException` and deletes the temp file; the published file is only ever replaced by
the atomic rename after the file and directory are synced.

**Directory fsync and platform consequence.** The file is flushed with `FileStream.Flush(flushToDisk: true)`. There
is no managed directory-fsync API, so the containing-directory flush uses a minimal Unix libc
`open`/`fsync`/`close` interop. Windows has no equivalent directory-durability primitive in this path; the Windows
branch skips the directory call and relies on the file fsync plus the atomic replace, which is the documented Windows
guarantee. This is the solution's first platform-specific native code and requires a Windows platform gate at
the release gate; macOS uses the same Unix path exercised on Ubuntu, so a macOS run is optional.

### 8. Build integration and step boundaries

- Build orchestration owns `mocassin build`: load, validate, compile, parameterize, expand jobs, generate lattices,
  pair them into `JobPackage`, feed the writer, then call the verifier before reporting success.
- This layer adds no validation stage. Package-size advice is build output, not user-model validation.
- Build orchestration owns `inspect`/`verify` and maps `PKG` diagnostics to the CLI error model; evaluation reuses the
  reader.
- The checked-in `.msl` fixture and the payload contract are consumed by the Rust reader; the cross-language read is
  demonstrated there, not here. The link expansion and pair deltas are the acceptance test for the persisted pair
  `offset`; the mobile-tracker identity permutation is the acceptance test for the separate
  `mobile_tracker_order` field while the variable-length `tracker_order` remains the global tracker index.

### 9. Code layout and naming

| Project | Folder → namespace | Contents |
| --- | --- | --- |
| `Mocassin.Contracts` | `Packages/` → `Mocassin.Contracts.Packages` | format constants, model/structure/energy/transition/simulation/job/lattice payload DTOs, `LatticeSignatureV1`, `PKG` descriptors |
| `Mocassin.Packages` | `SimulationPackage/` | writer interface/implementation, schema, build request/options/result, `JobPackage` |
| `Mocassin.Packages` | `SimulationPackage/Payloads/` | payload encoder and the model/structure/energy/transition/simulation/job/lattice mappers, field-direction converter |
| `Mocassin.Core` | existing `Model/Jobs/JobExtension.cs` | `ToCanonicalJson()` using the existing canonicalizer (no new file) |
| `Mocassin.Results` | `Packages/` | inspector, verifier, inspection/report/check/options, canonical summary builder |
| `Mocassin.Packages.Tests` | `SimulationPackage/` | writer, mapper, signature, atomicity, fixture tests |
| `Mocassin.Results.Tests` | `Packages/` | inspector, verifier, `PKG` mapping, corruption/bound tests |
| `Mocassin.Benchmarks` | `SimulationPackage/` | model-payload and 10⁴-job write benchmark |

## Interfaces and contracts

- `.msl` is an immutable SQLite database: `application_id = 0x4D4F4353`, `user_version = 1`, `format_version = 1`, no
  results table, no `-wal`/`-shm` after publication.
- Model/lattice rows are content-addressed by signature; jobs reference them and carry payload-derived columns.
- Payloads are standard MessagePack maps with snake_case keys inside standard Zstd frames; unknown keys are ignored
  within a major; unsupported format versions are rejected.
- The parameterization signature is re-encoded from the stored absolute frequencies; the lattice signature is
  re-encoded from the particle array and model signature; the model signature is an identity string.
- `package-summary-v1` is the normalized determinism/fixture projection; raw file bytes are never compared.
- `PKG` codes are stable API and the inspector/verifier enforce bounds before allocation.
- The writer never generates lattices or interprets job templates; it encodes what build orchestration supplies.

## Acceptance criteria

- A package built from a six-job ceria temperature-sweep project with no parameterization template uses the implicit
  default, opens read-only, and contains one model row, the expected job rows, and the expected lattice rows.
- A package built with an explicit parameterization stores the applied pair/group/site/frequency values, not compiled
  defaults, and `models.signature` equals the parameterized model signature.
- The published package has no `results` table, needs no `-wal`/`-shm` files, and reports `application_id = 0x4D4F4353`
  and `user_version = 1`.
- Every job references a valid model and lattice; `job_id` is unique and ascending; a partial build leaves gaps exactly
  as recorded in `job_selection`.
- `verify` re-encodes the parameterization signature from the payload's absolute `frequency_hz` values and the lattice
  signature from the particle array and referenced `model_signature`.
- Every environment pair entry is one row per periodic image with its relative `offset`; a multi-image shell is fully
  present, and equivalent P1 shells/directions reference one shared pair table per reference-site `EnergyId`. The
  wrapped `cell + offset` target expansion is a reader-side acceptance test.
- The writer and verifier require `tracker_order.Length` and `mobile_tracker_order.Length` to equal the
  collection path-node count (the state-code node count); the verifier derives collection path lengths from the
  directions and checks the non-sentinel tracker indices below `global_tracker_count`, the optional
  `mobile_tracker_order` path-node permutation, and the state-code unused-bit and admission rules. The Rust reader
  loads `tracker_order` as a variable `u8[]` with `0xFF` for non-mobile nodes and `mobile_tracker_order` as an
  optional permutation. Identity transfer follows `mobile_tracker_order` (for example interstitialcy5 forward
  `[2,1,4,3,0]` and explicit reverse `[4,1,0,3,2]`), not `tracker_order` or solver-side particle-value guessing.
- `PKG001`–`PKG010` are documented with severities and anchors, composed into the catalogue, and the read-only reader
  references only Core and Contracts.
- The checked-in `.msl` fixture's `package-summary-v1` golden matches a rebuild after normalizing `created_utc`,
  `app_version`, `generator`, size, and payload byte hashes.
- Two jobs whose lattices are byte-identical share one `lattices` row; a different particle array does not.
- Rebuilding the same project produces identical model/lattice signatures and an identical canonical summary.
- The job `flags` word equals the solver-job-flags composition and contains exactly one kind bit.
- The job `electric_field_direction` is a unit vector equal to the compiled cell transform of the authored fractional
  direction (tested on a non-orthogonal cell).
- `extensions[].config_json` is byte-equal to the project canonical JSON for the same config, including a number token
  above $2^{53}$.
- A cancelled build leaves no temp file and does not modify an existing package; a simulated disk-full/write error
  leaves the previous package intact.
- `verify` detects a truncated payload, a corrupt Zstd frame, a wrong signature, a missing foreign key, a wrong
  payload-derived column, a stray `-wal`, and an injected `results` table, each with the expected `PKG` code.
- 10⁴ small jobs build within the time/size budget.
- No EF Core, no native structs, no custom binary header, and no results table.

## Test strategy

| Test | Tier | Assertion |
| --- | --- | --- |
| Schema | PR-fast | Tables, columns, indices, pragmas, version metadata, and `schema_info` rows match the contract |
| Model payload mapping | PR-fast | Every field maps from the documented compiled/parameterized source; values equal applied values exactly |
| Pair-image expansion | PR-fast | One payload entry per compiled per-image link; offsets unique; a multi-image shell expands to the same target set as pair reduction; the model signature covers every link; the reader's expansion reproduces the compiled minimum-image target |
| Tracker order | PR-fast | Variable length equals the node count; sentinel and tracker indices are correct for KMC; MMC rules are all `0xFF`; the reader and tracker consume it |
| Lattice payload and layout | PR-fast | `lattice.Length == a·b·c·position_count`; row-major index order; particle indices valid |
| Job payload mapping | PR-fast | Settings, optimizers, `doping_info`, extension JSON, and flags match the descriptor |
| Field direction | PR-fast | Unit vector; non-orthogonal cell; zero-modulus and zero-direction cases |
| Signatures | PR-fast | Parameterization and lattice projections re-encode exactly; golden `.bin` vectors match |
| Dedup | PR-fast | Identical model/lattice inserted once; different particles insert a second row |
| Determinism | PR-fast | Rebuild yields identical signatures and an identical summary golden after metadata normalization |
| Atomicity | PR-fast | Cancel and injected write failure delete the temp file and preserve an existing package |
| Immutability | PR-fast | No `results` table; no `-wal`/`-shm` after publication; read-only open succeeds |
| Job IDs | PR-fast | Unique, ascending, template-ordered; partial-build gaps preserved |
| Verification | PR-fast | Each `PKG001`–`PKG010` fires on its corrupt/truncated/inconsistent fixture with the documented severity |
| Diagnostic ownership | PR-fast | `PKG` descriptors appear in the composed catalogue and the docs page; the reader has no Packages reference |
| Decode bounds | PR-fast | A Zstd bomb or oversized count produces `PKG004`, not OOM |
| Property: payload round-trip | PR-fast | Arbitrary valid parameterized models encode and decode to the same logical values |
| Property: signature stability | PR-fast | Normalized `-0.0`, shuffled map order, and different compression levels do not change the signature |
| Cluster code expansions | PR-fast | Ascending expanded codes; canonical indices valid; a non-P1 multi-member cluster resolves every raw tuple |
| Cross-language fixture | PR-medium | The checked-in `.msl` and extracted model payload are accepted by the Rust reader and drive link expansion and pair deltas unchanged |
| Corruption/fuzz | Nightly | Mutated `.msl` files never crash or over-allocate the verifier (release-gate fuzz harness) |
| Performance | Nightly/release | 10⁴ jobs under 10 min / 2 GB; model payload under 50 MB; ≥ 100 jobs/s insertion |

Every test declares its tier. Tests use the real compiler, parameterizer, expander, generator, and writer; no domain
doubles. Temporary directories and injected I/O failures are the only boundary doubles.

## Dependencies

- Depends on spec-08 (compiled model), spec-09 (parameterization values and signature), and spec-10 (`JobDescriptor`,
  `GeneratedLattice`, flags composition).
- Constrains spec-12 (build orchestration consumes writer/verifier and owns CLI), spec-13 (Rust reader reads the
  payload contract and fixture), spec-14 (link expansion), spec-15 (pair deltas), and spec-18 (`tracker_order`
  consumption).
- Depends on [`../adr/0004-package-and-state-encoding.md`](../adr/0004-package-and-state-encoding.md),
  [`../adr/0010-canonical-messagepack-signatures.md`](../adr/0010-canonical-messagepack-signatures.md),
  [`../adr/0011-immutable-package-and-results-store.md`](../adr/0011-immutable-package-and-results-store.md), and
  [`../adr/0013-format-compatibility-and-api-versioning.md`](../adr/0013-format-compatibility-and-api-versioning.md).
- Open question: the nightly mutation-fuzz harness is a release-gate deliverable; this writer ships the fixed
  truncation/corrupt-frame/wrong-signature/foreign-key/decompression-bound cases only.

## Risks

| Risk | Mitigation |
| --- | --- |
| SQLite bloat for large campaigns | Content addressing, Zstd, `--compact`, advisory size report, external results later |
| MessagePack/Zstd drift between .NET and Rust | Standard frames and maps; manifest-backed payload descriptors; checked-in payload fixtures read by the Rust reader |
| Pre-release contract delta breaks a golden vector | Apply each delta with regenerated manifest/schema/vectors in the same change; the contract gate |
| Signature covers a value the payload cannot reproduce | Only parameterization and lattice projections are re-encoded; the model signature is cross-checked at write time and treated as an identity string |
| Long transactions lock the file | Batch commits; build only in a temp file |
| Cancellation or crash leaves partial data | Temp file, delete on failure, fsync + atomic rename; orphaned temp files are inert |
| Determinism across SQLite/Zstd versions | Hash logical projections, not pages or compressed bytes; golden tests compare canonical summaries |
| Extension config loses authored number tokens | Store canonical JSON text, not a numeric map |
| Pair image identity is lost | One compiled link per periodic image; the payload maps it one-to-one; the signature covers every image |
| Variable-length arrays drift across languages | `tracker_order` and `mobile_tracker_order` lengths are specified and validated as the node count; the golden payload fixture is read cross-language |
| Legacy package lacks `mobile_tracker_order` | The optional member is readable but KMC tracking fails closed with an actionable rebuild error; current-writer fixtures carry it |
| Cluster code map diverges | Optional `code_expansions` produced from the compiler's computed expansions, verified and covered by fixtures |
| Pre-release package-shape basis disputed | The manifest/ADR records the pre-release finalization; the first released `.msl` starts the version-bump discipline |
| Verifier becomes an unbounded parser | Explicit decompressed-size caps, untrusted-data handling, count/limit checks before allocation |
| `.msl` reading placed in the wrong project | Read-only inspection lives in Results; the writer only self-checks its own payloads |
