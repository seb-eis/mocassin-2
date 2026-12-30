# Simulation Package Format (`.msl`)

A simulation package is one immutable SQLite database, `*.msl`, that contains the shared compiled model, the
initial lattice of every job, and each job's resolved settings. It is the complete, reproducible input for the
Rust solver; the solver never reads project JSON. Results live in a separate `.msr` store, never in the package.

The machine-readable source is [`contracts/manifest.json`](https://github.com/seb-eis/mocassin-2/blob/main/contracts/manifest.json)
and the generated schemas under `contracts/generated/schema/`; this page explains the v1 contract and its rules.

## Package identity

| Property | Value |
| --- | --- |
| SQLite `application_id` | `0x4D4F4353` (`MOCS`) |
| SQLite `user_version` | `1` |
| `schema_info.format_version` | `1` |
| Page size | 8192 bytes |
| Published journal mode | `DELETE` (no `-wal`/`-shm`/`-journal` files; readers reject a WAL header before opening) |
| Results table | None; a package with a `results` table fails verification (`PKG008`) |

`schema_info` carries `format_version`, `app_version`, `created_utc`, `project_id`, `generator`, `job_selection`,
`symmetry_contract_version`, `space_group_data_version`, and `space_group_data_sha256`. `app_version`,
`created_utc`, and `generator` are build metadata: they are excluded from the canonical summary and may differ
between two logically identical builds.

## Schema

```sql
CREATE TABLE schema_info (key TEXT PRIMARY KEY, value TEXT NOT NULL);

CREATE TABLE models (
    model_id       INTEGER PRIMARY KEY,
    signature      TEXT    NOT NULL UNIQUE,
    format_version INTEGER NOT NULL,
    payload        BLOB    NOT NULL
);

CREATE TABLE lattices (
    lattice_id     INTEGER PRIMARY KEY,
    signature      TEXT    NOT NULL UNIQUE,
    format_version INTEGER NOT NULL,
    payload        BLOB    NOT NULL
);

CREATE TABLE jobs (
    job_id            INTEGER PRIMARY KEY,
    model_id          INTEGER NOT NULL REFERENCES models(model_id),
    lattice_id        INTEGER NOT NULL REFERENCES lattices(lattice_id),
    kind              TEXT    NOT NULL CHECK (kind IN ('kmc','mmc')),
    collection_name   TEXT    NOT NULL,
    config_name       TEXT    NOT NULL,
    collection_index  INTEGER NOT NULL,
    config_index      INTEGER NOT NULL,
    job_index         INTEGER NOT NULL,
    temperature_k     REAL    NOT NULL,
    electric_field_vm REAL    NOT NULL DEFAULT 0.0,
    target_mcsp       INTEGER NOT NULL,
    write_out_count   INTEGER NOT NULL DEFAULT 100,
    pre_run_mcsp      INTEGER NOT NULL DEFAULT 0,
    time_limit_s      INTEGER,
    min_success_rate  REAL,
    lattice_a         INTEGER NOT NULL,
    lattice_b         INTEGER NOT NULL,
    lattice_c         INTEGER NOT NULL,
    doping_info       TEXT    NOT NULL DEFAULT '',
    flags             INTEGER NOT NULL DEFAULT 0,
    seed              BLOB    NOT NULL,
    payload           BLOB    NOT NULL,
    created_utc       TEXT    NOT NULL,
    UNIQUE (collection_index, config_index, job_index)
);

CREATE INDEX ix_jobs_temperature ON jobs(temperature_k);
CREATE INDEX ix_jobs_collection  ON jobs(collection_name, config_name);
```

The job table has two kinds of columns: **payload-derived** columns (`model_id`, `lattice_id`, `kind`,
`temperature_k`, `electric_field_vm`, `target_mcsp`, `write_out_count`, `pre_run_mcsp`, `time_limit_s`,
`min_success_rate`, `lattice_a/b/c`, `doping_info`, `flags`) and **authored/build metadata** (`collection_name`,
`config_name`, the three indices, `seed`, `created_utc`). Verification re-reads the payload and proves that every
payload-derived column equals its payload value; the metadata columns are checked for presence, format, and
uniqueness instead, because the payload has no independent copy.

## Payload encoding

Every `payload` blob is a standard Zstandard frame around one MessagePack map:

1. The contract DTO is serialized with `MessagePackSerializer` and `MessagePackSecurity.UntrustedData`.
2. The bytes are encoded by the in-box `ZstandardEncoder` in exactly one path: `ZstandardCompressionOptions {
   Quality = level }`, `SetSourceLength(messagePack.Length)`, `GetMaxCompressedLength` destination, and
   `Compress(..., isFinalBlock: true)`. The frame declares its exact decompressed size.
3. No dictionary, checksum, long-distance matching, custom framing, or streaming encoder is used. A `.msl`
   payload is one frame per blob.

`PackageBuildOptions.CompressionLevel` is the Zstd quality and maps **by identity** to the native quality in the
supported range `1..19`; the default is `3`. The level is an authoring choice, not part of the format.

Decoding is frame-driven, so a reader accepts any valid standard frame, including one written by a different
codec implementation or a future runtime patch. It reads the declared size (or the frame's upper bound when no
content size is declared), rejects an empty blob, a non-positive guard, and a bound above the guard **before
allocating**, and then deserializes MessagePack with untrusted-data security. Model and job guards are 512 MiB and
8 MiB. A lattice payload is bounded by `4 × a × b × c × position_count` from its referencing job and the model's
`position_count`, always capped by `PackageVerificationOptions.MaxLatticePayloadBytes` (default 512 MiB); an
orphan lattice row uses that cap. Compressed bytes are an implementation detail: ADR 0010 and the data contracts
exclude them from signatures and from the canonical summary.

## Content addressing

- `models.signature` is the parameterization signature of the exact applied parameterization. It is the
  content address of the model payload and is re-derived at write time.
- The payload's `model_signature` is the compiled-model signature. It is carried inside the model
  payload and is an identity string for readers.
- `lattices.signature` is `LatticeSignatureV1`: a MessagePack projection of `model_signature`, `lattice_size`,
  `position_count`, and the particle array. Byte-identical lattices insert one row and are shared by every job;
  a different particle array inserts a second row.
- Jobs reference `model_id` and `lattice_id`. A package has exactly one model row in v1; the schema does not
  forbid more, but the writer inserts one per build and both the .NET verifier and Rust reader reject more than one
  model row. Lattice signatures are re-encoded against the model referenced by their referencing job's `model_id`,
  and the lattice `position_count` must equal that model's `position_count`.

The lattice index order is a contract: `index = ((a·B + b)·C + c)·P + p`, where `B`, `C` are the requested
supercell sizes and `P` the canonical position count per unit cell. Particle indices are compiled particle
indices, not IDs.

## Payload contents

The compiled structure positions carry an additive optional `fractional: [fa, fb, fc]` member under ADR 0013:
the current writer emits canonical finite three-value arrays with each coordinate in `[0, 1)` for every P1
position; the Rust reader accepts explicit `nil` like absence, rejects a present array with length other than
three at scan time, and rejects non-finite or non-canonical values at mapping; it does not change payload/package
version, tables, or signatures, and old readers ignore it. Pre-change packages without it remain readable;
coordination evaluation fails closed with `RES012` until the package is rebuilt. The solver also uses the
coordinates to reconstruct translated equivalent path-node positions for mobile classification, jump-status path
resolution, and MMC target selection; an active cross-bucket mapping whose translation geometry is absent,
ambiguous, or inconsistent with the direction path fails closed at solver initialization with a rebuild-required
error, while legacy packages without cross-bucket mappings remain loadable.

The full field list is in `contracts/generated/schema/package-payloads-v1.schema.json`; the groups are:

| Payload | Contents |
| --- | --- |
| Model | `format_version`, `signature` (parameterization), `model_signature` (compiled identity), particles, structure (positions, sites, cell vectors, environments with **one pair entry per periodic image** and its relative integer `offset`), energy (pair/cluster tables with the optional cluster `code_expansions` map, site energies, defect background), transitions (jump collections; directions with path, movement, path vector/length, and optional `node_displacements` field geometry; abstract rules with state triplet, variable-length `tracker_order`/`0xFF` sentinels, and optional `mobile_tracker_order` state-flow identity permutation), simulations |
| Lattice | `format_version`, `lattice_size` (`[a,b,c]`), `position_count`, and the particle array (`a·b·c·position_count` bytes, row-major per the index rule; a MessagePack array of `u8` in v1, not `bin`) |
| Job | `format_version`, simulation index, kind, resolved settings (temperature, field modulus and Cartesian unit direction, MCSP targets, sampling, attempt frequency, normalization energy, tolerances, time limits), the composed `flags` word, compiled selection optimizers, canonical extension JSON, and `doping_info` |

`flags` has exactly one kind bit (KMC or MMC); the remaining bits encode `usePrerun` and
`useDualDofCorrection` as composed by `SolverJobFlagsMapper`. The bit assignments are in the manifest; do not
hand-write the word.

### Cluster occupation code expansion map

A cluster table stores one canonical 6-bit occupation code per symmetry-reduced orbit, and the applied energy
per canonical code. The solver, however, builds the **raw** slot tuple of the current lattice (slot 0 = the
centre particle, slots `1..n` = the resolved members) and must find that tuple's orbit energy. Each
`cluster_tables[i]` therefore carries an optional `code_expansions` member:

```text
code_expansions = null
                | { "expanded_codes": [u64, ...], "canonical_indices": [u32, ...] }
```

- `expanded_codes` is strictly ascending and covers every raw slot-tuple code the writer enumerated for the
  table. It is a **superset**: it may also contain orbit codes whose particles are not allowed at a member slot;
  those are never produced by a valid lattice and are harmless. `canonical_indices[j]` is the index into
  `occupation_codes`/`energies`; the raw tuple's energy is `energies[canonical_indices[j]]`.
- `null` (or an absent key in a package written before this member existed) means every orbit is a singleton,
  so `occupation_codes` is already complete. A package with a non-singleton orbit and no map fails closed if a
  raw tuple is not canonical; rebuild the package.
- The canonical code is the lexicographically smallest tuple in **site order starting at the centre**, not the
  numerically smallest code. Never derive it by sorting the slot particles or taking the minimum code.
- The map is validated before use: equal array lengths, strict ascending, indices in range, zero bits above
  slot 9, 6-bit fields below `particle_count`, and a canonical self-entry for every `occupation_codes[i]`.
- It is not a signature input. `signatures.model` already projects every canonical code and expansion;
  `signatures.parameterization` contains only applied values. `package-summary-v1` has no code-level fields, so
  it is unchanged.
- **Read budget.** Smallest-width MessagePack lets a 512 MiB payload declare tens of millions of entries while
  the typed arrays cost `8E + 4I` (`E = len(expanded_codes)`, `I = len(canonical_indices)`), so the payload
  guard alone does not bound the typed map. Readers reject `E != I` and duplicate keys at scan time, then apply
  an explicit cumulative `Σ(8E + 4I)` budget **before** allocating: Rust
  `ReaderLimits.max_cluster_expansion_bytes` and .NET
  `PackageVerificationOptions.MaxClusterExpansionBytes`, both defaulting to 128 MiB (≈11.18M entries for a valid
  `E == I` map). Over budget or malformed is a fail-closed error (`PayloadTooLarge`/exit 11, or `PKG004` on the
  .NET decode path); the limit is raisable for a writer-valid package that needs it.

The exact contract and the writer coverage argument are in
[Data contracts §3.3](https://github.com/seb-eis/mocassin-2/blob/main/dev/docs/specifications/data-contracts.md#33-compiled-model-payload).

### Solver cluster geometry and the void-member rule

A cluster link is `{cluster_id, byte_position}` and does **not** persist the member's relative cell offset. The
simulation context derives each instance's member image from the centre's own pair links (the candidate position
first, then the unique member-site image for a multi-centre table) and fails closed when the image is absent or
ambiguous (OD-1). A cluster table can have one slot-0 link per P1 position of its centre site, so the context
builds **one instance per slot-0 link**; the committed
`tests/contracts/packages/step-14-multi-centre-cluster/` package
exercises four instances for the four-position A site.

The occupation table enumerates only the site's allowed **non-void** particles. A slot whose current particle is
void therefore has no canonical occupation row; its cluster contribution is **zero** (the empty cluster), not a
missing-code error. The solver must not call the cluster lookup for a void-member tuple; `cluster_code_id` is
absent and the per-cell energy row is zero. A non-canonical **non-void** tuple remains the fail-closed
`code_expansions` case above.

## Canonical summary (`package-summary-v1`)

`MslPackageInspector.BuildCanonicalSummaryAsync` projects a package to `package-summary-v1`, a normalized JSON
document used for determinism checks, fixtures, and the benchmark evidence. It contains:

- `format`/`formatVersion` and the `schema_info` logical fields (`formatVersion`, `projectId`, `jobSelection`, and
  the symmetry/space-group provenance);
- the model projection (signature, `modelSignature`, payload format, particle/position/site/environment/pair/
  cluster/collection/rule counts);
- the lattice projection (signature, `latticeSize`, `positionCount`, `latticeLength`);
- the job projection (id, model/lattice signatures, kind, names and indices, temperature, field, MCSP and sampling
  settings, lattice size, `dopingInfo`, `flags`, and the seed in hex);
- `counts` (models, lattices, jobs, lattice reuse factor).

Build metadata (`app_version`, `created_utc`, `generator`), file size, and payload byte hashes are deliberately
excluded, so the summary is stable across hosts, runtime patches, and rebuilds. It is the golden for fixtures and
must never be generated from a hand-edited package.

## Versioning and compatibility

- `.msl` v1 has never been released. Pre-release shape changes are finalized at `format_version = 1` with the
  contract artifacts regenerated in the same change (ADR 0009's pre-release exception).
- Optional payload members may be added within a major version when every existing field keeps its meaning,
  absence has a defined safe behaviour, readers ignore unknown fields, and no canonical signature projection
  changes (ADR 0013 addendum). A new required field or a changed meaning is a major change with a
  previous-major reader. The optional cluster `code_expansions` member is additive under this rule. The
  direction `node_displacements` member was added with the transition rule/direction split during pre-release
  v1 finalization: it changed the model signature projection by adding direction geometry and removing
  rule-owned geometry/field fields (`charge_transport_vector` and rule movement/direction indices), so it is
  covered by the pre-release exception above, not by this additive-member rule. Abstract rules carry no movement
  or Cartesian field vector; a direction's `node_displacements[i] = x_i - x_0` is combined with the selected
  rule's endpoint charge changes at evaluation. A package written before `node_displacements` existed remains
  readable, but nonzero-field evaluation fails closed with a rebuild error rather than consulting a stored
  vector.
- The first released major starts ADR 0013's current + previous-major read policy. `.mcs` is current-major only;
  `.msl` readers accept the current and the immediately previous major once a release exists.
- A codec or runtime change does not bump the format: frames are standard Zstd and the logical payloads,
  signatures, and canonical summary are codec-independent.
- Old packages remain readable: a package written before the .NET 11/native-Zstandard switch verifies and
  produces the same canonical summary as an equivalent new build. The checked-in
  [`amend-1-net10`](https://github.com/seb-eis/mocassin-2/tree/main/tests/contracts/packages/amend-1-net10)
  fixture proves it on every test run.

## Solver read path

The Rust solver opens the package read-only and validates only what it consumes. It does not run the ten-check
verifier; `mocassin verify` remains the full structural check.

1. **Open.** `SQLITE_OPEN_READONLY` with no URI handling, `query_only=ON`, `foreign_keys=ON`, and a bounded
   `busy_timeout`. A missing/unreadable path is an I/O error; a corrupt database is a package error.
2. **Identity.** Require `application_id = 0x4D4F4353`, `user_version = 1`, and
   `schema_info.format_version = 1`. Require the `schema_info`, `models`, `lattices`, and `jobs` tables and the
   columns the reader uses. Read the provenance rows and require them to equal the model payload's
   `symmetry_contract_version`, `space_group_data_version`, and `space_group_data_sha256`.
3. **Decode.** Every payload is one standard Zstd frame. The reader checks the declared decompressed size (or
   streams with a hard limit when no size is declared) against a byte guard before allocating. It then scans
   the MessagePack document without allocating per element, enforcing the element budget, nesting depth,
   declared-length-vs-remaining-bytes, duplicate known keys, and per-field count caps. Only then does it decode
   into typed structures.
4. **Validate.** Every particle/position/site/environment/pair/cluster/collection/direction/rule/tracker index
   and length; position base `vector4` encodings; `selection_particle_mask` and collection mask bits; direction
   `position_id`/`collection_id`; path 2–10 four-component nodes with in-range P and matching node zero; movement
   finite three-vectors, `path_vector`/`length` consistency, and optional `node_displacements` length/finiteness;
   rule dense `rule_id`, six-bit state-code node values and unused bits, `state1 == 0` for MMC, and symbol/charge
   conservation/admission; collection direction/rule ownership and shared path length; jump-count prefix sums and
   per-bucket uniqueness; `tracker_order` length equal to the collection path; optional `mobile_tracker_order`
   path-node permutation; tracker mapping bounds; cluster occupation-code slot/particle/order bounds and
   `particle_table_mapping` order; pair offsets within `interaction_range`; simulation/job settings bounds,
   `simulation_index`, kind/simulation compatibility, selection-optimizer bounds/order, extension order, and
   flags; lattice size/length/particle and `position_count` against the referenced model; the cluster
   `code_expansions` structure and coverage when present. The v1 reader also rejects a package with more than one
   model row on open.
5. **Signatures.** The reader re-encodes the six-field parameterization projection and the five-field lattice
   projection with the ADR 0010 fixed-width writer, the C# 12-decimal quantization expression, and the domain
   prefix. It compares both to the stored signatures. `model_signature` is an identity string and is not
   re-encoded.
6. **Job.** The job row's payload-derived columns are compared with the payload; `seed` must be 32 bytes. A job
   row whose model or lattice row is absent is a package-class error (exit 11). An optional `--seed` override
   replaces `JobPackage.seed` after validation. The
   result is a validated `JobPackage` for context initialization.

Stored payload integers use MessagePack's smallest-width encoding; the fixed-width `uint64`/`int64`/`float64`
rule applies only to the canonical projection. The lattice member is a MessagePack array of `u8` in v1; the
canonical lattice projection uses `bin`. Readers accept both forms.

Default solver limits are 512 MiB per model/lattice payload, 8 MiB per job payload, 512M model elements / 1M job
MessagePack elements, depth 8, 500,000 total positions, 10,000 P1 positions per cell, 64 particles, 1M
rules/directions, 4,096 collections/simulations, 1M pair/cluster tables, 16M pair links, 10 path nodes, and
256 extensions. The position/P1 limits match the .NET build constants; the 1M rule limit matches the default
`CompilationOptions.MaxRuleCount` (`init`, so a caller can raise it). A package built with a raised limit, or a
future writer that raises a position/P1 limit, must raise `ReaderLimits` in the same release. A future package
major version, a payload above a guard, or a document that exceeds a budget is
rejected with an actionable message before unbounded allocation. See
[Solver architecture](https://github.com/seb-eis/mocassin-2/blob/main/dev/docs/development/solver-architecture.md) for the crate view and the full limit table.

## Verification and immutability

`PackageVerifier.VerifyAsync` runs ten ordered checks and reports `PKG001`–`PKG010` with the documented
severities; see [Diagnostics](diagnostics.md). In summary: readable SQLite and `integrity_check`; identity and
`schema_info`; one-model-row v1 policy, references, and job IDs; payload decode inside the bounds; model and job
payload bounds/semantic invariants aligned with the solver reader; parameterization and lattice signature
re-encoding against the model referenced by each job, with `position_count` matching that model; payload-derived
column equality; kind/flag consistency; and the advisory size warning. A package is immutable after publication:
verification never mutates it, and any later derived data belongs in `.msr`.

Publication is atomic (temp file beside the target, WAL during the build, checkpoint to `DELETE`, fsync file and
Unix directory, then rename); see [Repository and file layout](file-layout.md).

## Fixtures

| Directory | Purpose |
| --- | --- |
| `tests/contracts/packages/msl-v1/` | Checked-in `.msl` v1 written by the amended .NET 11 writer, with its `package-summary-v1` golden, extracted payloads, and the regeneration command |
| `tests/contracts/packages/amend-1-net10/` | Pre-.NET 11 compatibility package, byte-fixed and never regenerated |
| `tests/contracts/packages/amend-1/` | Pre-switch codec goldens (raw payloads and ZstdSharp frames at levels 3 and 9) |

The `.msl` bytes are a writer+runtime artifact. The comparable artifacts are the canonical summary, the payload
signatures, and the recorded SHA-256; see
[Testing and parity](https://github.com/seb-eis/mocassin-2/blob/main/dev/docs/development/testing-and-parity.md) for the regeneration rule.
