# Spec 13 — Rust Solver Foundation and Package Reader

## Purpose

Establish the solver foundation without Monte Carlo physics. `mocassin-sim` must open an immutable `.msl` read-only,
reject schema and payload corruption before allocating memory, validate every index and length, derive and report the
effective job seed, reproduce both stored signatures from the payload, and expose a safe, data-oriented `JobPackage`
to the engines. The RNG must be reproducible, exactly resumable, and fast enough not to dominate KMC.

This specification ends before any physics: no lattice initialization, energy evaluation, KMC/MMC loop, tracker value,
state writer, or job-folder output.

## Scope

In scope: the Rust workspace crate boundaries, dependency direction, module layout, and public API documentation;
`mocassin-types` (payload DTOs, typed IDs, validated runtime model/job/lattice/settings, reader limits, solver error
model); `mocassin-msl` (read-only SQLite, schema/version/provenance checks, bounded Zstd+MessagePack decoding,
non-allocating scan, index/length/finite validation, canonical projection re-encoding, signature checks);
`mocassin-rng` (SHA-256 derivation, ChaCha12 streams, bounded draws, `[0,1)` doubles, domain-separated forks, the
64-byte state blob, golden vectors, benchmark); `mocassin-cli` (parser, logging, exit mapping, `--version`, write-free
`--dry-run`); the data-oriented base containers later engines fill; cross-language fixtures and documentation.

Out of scope: no KMC/MMC engine, attempt/acceptance logic, time step, normalization, pre-run, or aborts; no context
initialization, neighbour links, pools, jump status, energy evaluation, field terms, trackers, histograms, statistics,
or `.mcs`; no job-folder files (`--io` accepted but not created; a non-dry-run invocation is a stable usage error); no
extension ABI, batch/HPC, validate-only, no-state, log-file, or results-store interaction; no `.msl` writing or
verifier; no change to the manifest, package schema, payload fields, versions, or projection layouts; no new external
crate (the fuzz crate is outside the workspace); no RNG-algorithm change; no platform-specific code; no `--json`.

### Original reference

The original C loader read EF Core blobs into raw native structs, trusted `Array_t` sizes, used a wrong move-sequence
element size (`bytes/16` rather than 24), and shifted 32-bit `1 << id` masks (undefined at ids ≥ 32). `JobDbModel.h`
held the lattice, job header, structure metadata, environments, pair/cluster tables, jump collections/directions/
rules, and tracker mappings. The CLI took `-dbPath`, `-jobId`, `-ioPath`, `-stdout`, `-extDir`, `-jumpLogMaxEv`, and
plugin paths. `PcgRandom.h` seeded from the wall clock, had seed/`NextBytes`/`NextDouble` defects, and used modulo
rejection.

Preserved intents: a separate solver process, one job per invocation, a read-only package, a job-id selector, a human
summary, and stable exit codes. Corrected here: typed MessagePack instead of native structs; bounded decoding before
allocation; 64-bit masks; SHA-256-derived seeds and ChaCha12; no time seeds; an explicit versioned RNG state; a reader
that never mutates the package.

## Design

### 1. Workspace and crate boundaries

| Crate | Content | Depends on |
| --- | --- | --- |
| `mocassin-types` | Payload DTOs, typed IDs, runtime model, `JobPackage`, `InitialLattice`, settings, flags, limits; no I/O | `serde`, `serde_bytes` |
| `mocassin-msl` | Read-only SQLite, schema checks, bounded Zstd/MessagePack decode, scan, validation, projections | types, `rusqlite`, `rmp-serde`, `zstd`, `sha2`, `thiserror`, `tracing` |
| `mocassin-rng` | Derivation, ChaCha12 wrapper, draws, state, goldens, bench | `rand`, `rand_chacha`, `sha2`, `thiserror` |
| `mocassin-solver` | Placeholder; re-exports foundation types | types, msl, rng, state, extension |
| `mocassin-state` | Placeholder; no state schema here | types, serde, rmp-serde |
| `mocassin-extension` | Placeholder; no ABI here | `thiserror` |
| `mocassin-cli` | Parser, logging, version, dry-run, exit mapping | msl, rng, types, solver (placeholder), `clap`, `thiserror`, `tracing`, `tracing-subscriber` |

- `mocassin-types` does no I/O and has no SQLite/Zstd/tracing/CLI dependency; it is the shared vocabulary.
- `mocassin-msl` is the only crate opening SQLite, decoding payloads, and re-encoding projections; it never writes.
- `mocassin-rng` is the only crate naming `rand_chacha` state methods; the state bytes are a first-party contract.
- The CLI keeps its solver edge for the future run path; the inspection path calls msl and rng directly. One reader
  implementation only.
- `Package` holds a rusqlite connection and is not `Sync`; one package per thread/process. This layer is
  single-process/single-job.
- Crate roots contain only `lib.rs`/`main.rs`, `Cargo.toml`, and README; modules are snake_case; no generic helper
  modules; files below 800 lines.

### 2. Typed contract

#### 2.1 Payload DTOs

Field names and types are owned by Contracts and the generated payload schema; Rust must not invent a second field set.

| Payload | Keys |
| --- | --- |
| Model | `format_version`, `signature`, `model_signature`, `symmetry_contract_version`, `space_group_data_version`, `space_group_data_sha256`, `particle`, `structure`, `energy`, `transitions`, `simulations` |
| Particle | `charges`, `symbols`, `is_vacancy`, `count` |
| Structure | `cell_vectors_ang`, `positions`, `position_count`, `site_count`, `environments`, `interaction_range`, `static_trackers_per_cell`, `global_tracker_count` |
| Position | `vector4`, `site_index`, `stable`, `particle_ids`, optional `fractional` |
| Environment | `selection_particle_mask`, `pairs`, `clusters`, `update_particle_ids` |
| Pair link / cluster link | `target_position`, `offset`, `energy_id` / `cluster_id`, `byte_position` |
| Energy | `pair_tables`, `cluster_tables`, `defect_background` |
| Pair / cluster table | `object_id`, `energies` / `object_id`, `occupation_codes`, `energies`, `particle_table_mapping` |
| Transitions | `jump_collections`, `jump_directions`, `jump_rules`, `jump_count`, `jump_mapping`, `static_tracker_mapping`, `global_tracker_mapping` |
| Collection | `kind`, `transition_id`, `mobile_particle_mask`, `rule_ids`, `direction_ids` |
| Direction | `object_id`, `position_id`, `collection_id`, `path`, `movement`, `path_vector`, `length`, `is_inverse`, optional `node_displacements` |
| Rule | `rule_id`, `collection_id`, `state0`, `state1`, `state2`, `frequency_hz`, `static_correction`, `tracker_order`, optional `mobile_tracker_order` |
| Simulation | `id`, `kind`, `jump_collection_ids`, `default_settings`, `tracker_models` |
| Settings | `temperature_k`, `target_mcsp`, `write_out_count`, `pre_run_mcsp`, `time_limit_s`, `min_success_rate`, `electric_field_vm`, `electric_field_direction`, `normalization_energy_ev`, `max_attempt_frequency_hz`, `break_tolerance`, `break_sample_length_mcsp`, `break_sample_interval_mcsp`, `result_sample_mcsp`, `flags` |
| Tracker models | `global_tracker_indices`, `static_tracker_indices` |
| Job | `format_version`, `simulation_index`, `kind`, the settings keys, `flags`, `selection_optimizers`, `extensions`, `instruction`, `doping_info` |
| Optimizer / extension | `position_id`, `particle_id` / `id`, `config_json` |
| Lattice | `format_version`, `lattice_size`, `position_count`, `lattice` |

Serde rules: `rename_all = "snake_case"`; no `deny_unknown_fields` (readers ignore unknown keys); missing required
fields error; nullable fields are `Option<T>`. Fixed-length vectors are arrays (`vector4`/`interaction_range` `[i32;4]`,
`cell_vectors_ang` `[[f64;3];3]`, `offset` `[i32;3]`, `movement` `[f64;3]`, `path` `[i32;4]`, vectors `[f64;3]`).
States and particle masks are `u64`. `lattice` is accepted as a MessagePack array of `u8` or a `bin` (the writer emits
an array; projections use `bin`); the reader normalizes both. Stored integers use smallest-width encoding; the decoder
accepts every integer width and never re-encodes stored payloads. The DTO test decodes every checked-in raw payload and
every fixture payload so drift fails in CI.

#### 2.2 Runtime model

```rust
pub struct ParameterizedModel {
    pub format_version: u32, pub signature: String, pub model_signature: String,
    pub symmetry_contract_version: String, pub space_group_data_version: String,
    pub space_group_data_sha256: String,
    pub particle: ParticleTable, pub structure: StructureModel, pub energy: EnergyModel,
    pub transitions: TransitionModel, pub simulations: Vec<SimulationModel>, pub counts: ModelCounts,
}
pub struct ParticleTable { pub charges: Vec<f64>, pub symbols: Vec<String>, pub is_vacancy: Vec<bool> }
pub struct StructureModel {
    pub cell_vectors_ang: [[f64;3];3], pub positions: Vec<Position>, pub site_count: u32,
    pub environments: Vec<EnvironmentModel>, pub interaction_range: [i32;4],
    pub static_trackers_per_cell: u32, pub global_tracker_count: u32,
}
pub struct Position {
    pub vector4: [i32;4], pub site_index: u32, pub stable: bool, pub allowed_mask: u64,
    pub fractional: Option<[f64;3]>, // additive canonical P1 coordinates; absent in legacy packages
}
```
`Position` derives `Debug`, `Clone`, and `PartialEq` (not `Eq`, because `fractional` holds `f64` values); the
additive optional member therefore drops the earlier `Eq` impl on the public Rust type.
```rust
pub struct EnvironmentModel {
    pub selection_particle_mask: u64, pub pairs: Vec<PairLink>,
    pub clusters: Vec<ClusterLink>, pub update_particle_ids: Vec<u8>,
}
pub struct PairLink { pub target_position: PositionId, pub offset: [i32;3], pub pair_id: u32 }
pub struct ClusterLink { pub cluster_id: u32, pub byte_position: u8 }
pub struct EnergyModel {
    pub pair_tables: Vec<PairTable>, pub cluster_tables: Vec<ClusterTable>,
    pub defect_background: Vec<f64>, // [position][particle], row-major
}
pub struct TransitionModel {
    pub collections: Vec<JumpCollection>, pub directions: Vec<JumpDirection>, pub rules: Vec<JumpRule>,
    pub jump_count: Vec<u32>, pub jump_offsets: Vec<u32>, pub jump_mapping: Vec<u32>,
    pub static_tracker_mapping: Vec<i32>, pub global_tracker_mapping: Vec<i32>,
}
pub struct JumpDirection {
    pub object_id: String, pub position_id: PositionId, pub collection_id: JumpCollectionId,
    pub path: Vec<[i32;4]>, pub movement: Vec<[f64;3]>, pub path_vector: [f64;3],
    pub length: f64, pub is_inverse: bool,
    pub node_displacements: Vec<[f64;3]>, // x_i - x_0, fractional P1; empty for legacy packages
}
pub struct JumpRule {
    pub rule_id: RuleId, pub collection_id: JumpCollectionId,
    pub state0: StateCode, pub state1: StateCode, pub state2: StateCode,
    pub frequency_hz: f64, pub static_correction: Option<[f64;3]>,
    pub tracker_order: Vec<u8>, pub mobile_tracker_order: Option<Vec<u8>>,
}
pub struct SimulationModel {
    pub id: String, pub kind: SimulationKind, pub jump_collection_ids: Vec<u32>,
    pub default_settings: SimulationSettings, pub tracker_models: TrackerModels,
}
pub struct SolverJobFlags(u32);
```

- `StateCode` is `u64` with a six-bit node accessor for `index < 10`; never signed.
- `PairLink.pair_id` is the runtime name for the payload's `energy_id`; the writer/contract keep `energy_id`.
- Environments remain one entry per position; supercell expansion is the context's job. Tables keep payload order;
  the energy engine converts eV to kT. `jump_offsets` is derived from `jump_count` during mapping. `ModelCounts` is
  the dry-run summary source.
- `SimulationSettings.flags` keeps only authored bits; `JobSettings.flags` is the composed word.

#### 2.3 Job package

```rust
pub struct JobPackage {
    pub job_id: u32, pub kind: SimulationKind, pub model: Arc<ParameterizedModel>,
    pub lattice: InitialLattice, pub settings: JobSettings, pub seed: [u8;32],
    pub optimizers: Vec<SelectionOptimizer>, pub extensions: Vec<ExtensionConfig>,
    pub instruction: Option<String>, pub doping_info: String,
}
pub struct InitialLattice {
    pub signature: String, pub lattice_size: [u32;3], pub position_count: u32,
    pub particles: Vec<ParticleId>, // len = a*b*c*position_count
}
```

`SolverJobFlags`: bit 0 `noSaving`, 1 `noJumpLogging`, 2 `useFastExp`, 3 `deterministic`, 4
`useDualDofCorrection`, 5 `usePrerun`, 6 `kmcSimulation`, 7 `mmcSimulation`; reserved bits zero, exactly one kind bit
matching `kind`, KMC-only bits clear for MMC. `jobs.seed` is the effective seed unless `--seed` overrides it for
debugging (process-local; the package is never modified); `seed_hash = SHA-256(seed)` is reported instead of the seed.
The lattice index is `((a·B+b)·C+c)·position_count+P`, checked in `u64` and bounded by the signed 32-bit limit. The
context consumes `JobPackage` unchanged.

### 3. `.msl` reader

#### 3.1 Open and schema checks

1. Reject a missing path, directory, or unreadable file as `Io` (exit 16) before SQLite opens it.
2. Open with `SQLITE_OPEN_READ_ONLY | SQLITE_OPEN_NO_MUTEX`, no URI, private cache, pooling off.
3. `query_only = ON`, `foreign_keys = ON`, bounded busy timeout (2 s).
4. `application_id` must be `0x4D4F4353`, `user_version` must be 1, `schema_info.format_version` in `1..=1`.
5. Require `schema_info`, `models`, `lattices`, `jobs`, and the columns the reader uses.
6. Require the nine `schema_info` keys (`format_version`, `app_version`, `created_utc`, `project_id`, `generator`,
   `job_selection`, `symmetry_contract_version`, `space_group_data_version`, `space_group_data_sha256`).
7. Treat `app_version`, `created_utc`, and `generator` as build metadata: read, never include in a deterministic
   summary or golden.
8. Do **not** run `integrity_check` or mirror the .NET verifier's checks; the solver verifies only what it reads:
   identity, schema, references, decode, invariants, signatures, and column/payload consistency.
9. Never expose a writable connection or write a database; a `0444` package opens normally with no `-wal`/`-shm`.
10. Reject more than one `models` row on open under the v1 single-model policy (`InvalidSchemaInfo`, package error);
    the .NET verifier reports `PKG006`. Absent model/lattice rows remain the job-load dangling-reference error.

v1 is the first format; current+previous-major support starts at the first release. A future major is rejected with an
actionable `SchemaVersion { found, supported }`.

#### 3.2 Read pipeline

`jobs row → models row (signature, format, Zstd blob) → frame size → bounded decompress → MessagePack scan → typed
decode → runtime mapping → validation → signature re-encode → column/payload cross-check → JobPackage`.

- `load_job(job_id)` reads one joined row, loads/caches the model by `(model_id, signature)`, loads the lattice, and
  builds the package. `load_model` is public for inspection; the `Arc` cache uses interior mutability because
  `load_job` takes `&self`, and `Package` is single-threaded. `job_ids()` returns ascending ids.
- A missing job id is `JobNotFound` (exit 10, invalid arguments), not a package error.
- Column/payload cross-check: kind, temperature, target MCSP, write-out, pre-run, time limit, min success rate, field
  modulus, flags, and `doping_info` equal the **job payload**; `lattice_a/b/c` equal the **lattice payload's size**;
  model/lattice format-version columns equal their payloads; stored signatures equal the recomputed projections;
  authored metadata (names, indices, seed, `created_utc`) is checked for presence/format only.
- A job's resolved settings are **not** required to equal the simulation's defaults; the job payload is authoritative
  (a fixture job may target 150 while the simulation default is 200). `jobs.seed` must be exactly 32 bytes.

#### 3.3 Limits

`ReaderLimits` is public and overridable.

| Limit | Default | Reason |
| --- | ---: | --- |
| `max_model_payload_bytes` | 512 MiB | matches the .NET model guard |
| `max_job_payload_bytes` | 8 MiB | matches the .NET job guard |
| `max_lattice_payload_bytes` | 512 MiB | matches the .NET lattice cap |
| `max_model_elements` | 512,000,000 | scan budget with headroom |
| `max_job_elements` | 1,000,000 | small fixed schema |
| `max_messagepack_depth` | 8 | five container levels plus headroom |
| `max_positions` | 500,000 | supercell cap; linear index ≤ `i32::MAX` |
| `max_position_count` (P) | 10,000 | encoder P1 cap |
| `max_particles` | 64 | 6-bit state code |
| `max_rules` / `max_directions` | 1,000,000 | default compiler rule cap |
| `max_collections` | 4,096 | solver allocation cap |
| `max_pair_tables` / `max_cluster_tables` | 1,000,000 | solver allocation caps |
| `max_pair_links` | 16,000,000 | total environment links |
| `max_pair_links_per_position` | 65,536 | one position's links |
| `max_cluster_links_per_position` | 4,096 | one position's cluster links |
| `max_path_nodes` | 10 | six bits per node |
| `max_extensions` / `max_simulations` | 256 / 4,096 | job/model payloads |

- The position and P1 defaults are hard build limits; the rule cap matches the compiler default (raise it if the
  compiler limit is raised). A package built with a raised limit needs a raised `ReaderLimits` in the same release.
- **This is an envelope, not a universal guarantee.** Within the documented envelope and the 512 MiB guard, every
  payload is readable. Solver-only caps (directions/collections/tables/links/extensions/simulations) can reject a
  writer-valid package with a clear error; it then needs raised limits. Do not claim every writer-valid package is
  readable.
- The lattice guard is `4·a·b·c·position_count` in checked `u64`, capped by `max_lattice_payload_bytes`; the factor 4
  covers the array-of-`u8` encoding. The expected particle array is exactly `a·b·c·position_count` bytes.
  `a·b·c·position_count` must be ≤ `max_positions` and ≤ `i32::MAX`; reject before allocating. Overflow is
  `InvalidValue`, not a panic. The model payload is dropped after mapping; peak memory is bounded by the guard plus
  the runtime model.

#### 3.4 Bounded MessagePack scan

The scan walks the document once without per-element allocation: enforce depth, element budget, and that every declared
array/map/string/bin length fits the remaining input; read known keys into a small stack buffer and reject duplicate
known keys; skip unknown keys with the same rules; record `ScanFacts` (format version, particle/position/site/table/
collection/direction/rule/simulation counts, path lengths, tracker counts, top-level array lengths); cross-check facts
that must agree (particle arrays vs count; positions/environments vs position count; pair energies vs particle count
squared; background vs position×particle; jump count and static mapping vs position×particle; global mapping vs
collection×particle; direction path vs movement; optional direction node displacements vs path length when present;
rule tracker order vs collection path length; optional rule mobile tracker order vs collection path length when
present; simulation kind vs collections); reject trailing bytes and a non-map top level or missing required key.

Only after the scan passes does `rmp_serde::from_slice` decode into DTOs. Serde's cautious growth plus the scan budget
bound the decode; a second typed pass validates indices and semantics. The scan is the primary fuzz target and must
never panic, allocate unboundedly, or accept declared lengths beyond the input.

#### 3.5 Model validation

**Particle/structure.** `format_version == 1`; signatures are 64 lowercase hex; provenance strings are non-empty and
match `schema_info`. `1 ≤ particle_count ≤ 64`; index 0 is void; `charges/symbols/is_vacancy` lengths equal the count;
charges finite; symbols non-empty UTF-8; for void `charges[0] == 0` and `is_vacancy[0] == false` (the compiler marks the
void particle non-vacant; `true` at index 0 is rejected). `position_count == positions.len() == environments.len()`;
Position `i` has `vector4 == [0,0,0,i]`, `site_index < site_count`, and strictly ascending `particle_ids` below the
count (reconstruct `allowed_mask`, reject duplicates and bits above 63). Optional `fractional` is absent (or an
explicit `nil`, matching the nullable .NET DTO) or a finite three-value array with every coordinate canonical in
`[0, 1)`; the scan rejects an explicit array whose length is not three before decode, and an explicit length
mismatch, non-finite value, or out-of-range coordinate is rejected at mapping. `site_count ≤ position_count`;
`interaction_range[0..3] ≥ 0`; `static_trackers_per_cell == position_count·(particle_count−1)`; `global_tracker_count ≤
max_positions`; `selection_particle_mask` has no bits at or above the count. Each pair link has
`target_position < position_count`, `|offset[i]| ≤ interaction_range[i]+1`, and `pair_id < pair_table_count`; each
cluster link has `cluster_id < cluster_table_count` and `byte_position < 10`; `update_particle_ids` is strictly
ascending and below the count. Total and per-position links respect their caps.

**Energy.** Table counts respect caps. Pair `energies.len() == particle_count²`, values finite, `object_id` 64-hex.
`occupation_codes` strictly ascending; energies aligned; each 6-bit slot below the particle count; unused high bits
zero; `particle_table_mapping` ascending, in range, length equal to the table's row count; `object_id` 64-hex.
`defect_background.len() == position_count·particle_count`, values finite.

**Transitions.** Collection/direction/rule counts respect caps. Collection id lists are unique and in range; each
direction's collection is in range, its `position_id` below the position count, `object_id` 64-hex. Each direction has
`path.len() == movement.len()`, `2 ≤ len ≤ max_path_nodes`, node 0 at its representative position, every node P in
range, finite movement/path vector, `length ≥ 0` and equal to `|path_vector|` within
`1e-9·max(1,|path_vector|)`. The optional `node_displacements` is accepted absent (or explicit `nil`, matching the .NET
nullable DTO; legacy packages) and, when present, must have the path length and three finite values per node; an
explicitly present empty or wrong-length array is rejected. Directions in one collection share path length. Rule
`rule_id == index`, collection in range, state node slots below the count with bits above `6·path_len` zero (MMC
`state1 == 0`, ignored), `frequency_hz` finite and ≥ 0 (zero = disabled), static correction none or finite,
`tracker_order.len()` equal to the collection path length with non-sentinel values below `global_tracker_count` and
sentinel `0xFF`. The
optional `mobile_tracker_order`, when present, has length equal to the collection path length, values below that
length, and is a permutation of `0..path_length-1`; an absent member is a legacy package that remains readable and
inspectable but is rejected with an actionable rebuild error when KMC tracking needs the permutation.

`jump_count.len() == position_count·particle_count`; `sum(jump_count) == jump_mapping.len()`; each mapped direction
exists and its collection is in range; duplicates/out-of-range values rejected. Do **not** require a mapped direction's
`position_id` to equal the bucket position: the writer maps a direction into every symmetry-equivalent start bucket,
and equivalent-start identities are not persisted; exact equivalence is a writer invariant and a context residual
risk. `static_tracker_mapping.len() == position_count·particle_count`, values `-1` or below the per-cell count;
`global_tracker_mapping.len() == collection_count·particle_count`, values `-1` or below the global count.

**Scientific invariants.** The package is untrusted and the signature covers only values, so check rule-level
invariants that need no project geometry:

- **Allowed occupations.** Decode states into `path_len` six-bit nodes. Exempt void from the mask check (the writer
  never includes void, and void is the empty occupation). For every non-void node particle, require membership in the
  **union of the allowed masks of the rule's collection at that node index**; a rule has no stored representative
  direction, so the union is the only payload-supported source. A collection with no directions is invalid. The exact
  per-direction check belongs to the engine, which knows the resolved direction.
- **Mass conservation.** The non-void particle-symbol multiset of `state0` equals that of `state2`.
- **Charge conservation.** `|Σq(state0) − Σq(state2)| ≤ 1e-9`, omitting void.
- **Movement/path vector.** `path_vector` equals `Σ_i(movement_i.a·a + movement_i.b·b + movement_i.c·c)` using the
  cell vectors, and `length` equals its norm, both within `1e-9·max(1,|path_vector|)`.
- **Field geometry.** Optional direction `node_displacements` has one three-value entry per path node with finite
  values; the energy engine derives the direction/rule transport from it and the rule's endpoint charges. A legacy
  package omitting the member is readable but fails closed on nonzero-field evaluation.
- **Ordering.** A direction's `path[0]` is `[0,0,0,position_id]`; a rule's collection owns a direction with the same
  path length; `tracker_order` length matches it; a present `mobile_tracker_order` has that length and is a
  path-node permutation.

**Simulations/job.** `simulation_index < simulations.len()`; job kind, row kind, and simulation kind agree; kind strings
are exactly `"kmc"`/`"mmc"`. Job settings are validated in their own right and need not equal simulation defaults.
`jump_collection_ids` are unique, in range, and of the simulation's kind. Tracker model indices are sorted, unique, in
range, and empty for MMC; `default_settings.flags` has only authored bits 0–3. Required settings are finite:
temperature > 0, target MCSP > 0, time limit > 0 when present, min success rate ≥ 0 when present, max attempt
frequency > 0 when present, field modulus ≥ 0, and the field direction normalized when the modulus is non-zero
(`1e-9`). `pre_run_mcsp == 0` for MMC; break fields are MMC-only. `flags` has no reserved bits, exactly one kind bit
matching `kind`, and KMC-only bits clear for MMC. Optimizers are sorted by `(position, particle)` and in range;
extensions are sorted by `id`, unique, and UTF-8 (the config is not parsed); instruction and `doping_info` are UTF-8.

**Lattice.** `format_version == 1`; size equals the row columns; `position_count == model.position_count`;
`particles.len() == a·b·c·position_count`; every index below the particle count; the recomputed five-field lattice
projection equals the stored signature.

Any failure is a structured error naming the job/model and section, never a panic.

#### 3.6 Signature re-encoding

The canonical projection uses forced headers:

| Value | Bytes |
| --- | --- |
| array header | `0xdd` + `u32` big-endian length (always array32, even empty) |
| string | `0xdb` + `u32` big-endian UTF-8 length + bytes |
| binary | `0xc6` + `u32` big-endian length + bytes |
| uint64 / int64 | `0xcf` + 8 bytes / `0xd3` + 8 bytes |
| float64 | `0xcb` + 8 IEEE-754 bytes big-endian |
| nil / bool | `0xc0` / `0xc3` or `0xc2` |

Quantization: scale by $10^{12}$; for $x\ge 0$ use $\lfloor scaled+0.5\rfloor$, otherwise $\lceil scaled-0.5\rceil$;
divide by $10^{12}$; normalize `-0.0` to `+0.0`; reject NaN/Inf and scaled overflow. Use the same expression as C#, not
`f64::round()`, so ties and large values agree.

**Parameterization signature** (`mocassin/parameterization-signature/v1`, `0x00`, then the projection):
`array32(6)[ uint64(1), str32(model_signature), pairTables, groupSets, siteEnergies, transitionRules ]`, where pair
tables are in ascending index as `array32(particle_count²)` float64, group sets in ascending table index, site energies
dense `[position][particle]`, and rule frequencies in ascending rule index. Values are the payload's applied tables in
payload order; the signature must equal both the stored signature and the payload's. No factor-×-maximum
reconstruction. `model_signature` is an identity string and is not re-encoded.

**Lattice signature** (`mocassin/lattice-signature/v1`, `0x00`, then
`array32(5)[ uint64(1), str32(model_signature), array32(3)[a,b,c], uint64(position_count), bin32(particles) ]`). It
must equal the stored signature; the projection uses `bin` even though the stored payload uses an array.

`ComputeProjection` materializes bytes for goldens; `ComputeSignature` streams into SHA-256. The Rust test decodes each
checked-in `.bin` with a strict fixed-width reader, re-encodes, and compares bytes and digest, proving the encoder
against .NET vectors without a .NET dependency.

#### 3.7 Errors and exits

`PackageError` variants: `Io`, `Sqlite`, `SchemaVersion { found, supported }`, `MissingSchemaElement`,
`InvalidSchemaInfo`, `InvalidFrame`, `PayloadTooLarge`, `ElementBudgetExceeded`, `Scan`, `Decode`, `SignatureMismatch`,
`InvalidIndex`, `LengthMismatch`, `InvalidValue`, `ColumnMismatch`, `JobNotFound`, `Unsupported`. It is wrapped in a
context naming job/model and section; `kind()` unwraps for exit mapping.

| Class | Exit |
| --- | ---: |
| Success (dry run) | 0 |
| Batch partial success (reserved) | 5 |
| Invalid arguments, unknown job, unsupported option/extensions | 10 |
| Package/schema/frame/decode/scan/size error | 11 |
| Signature/index/length/value/column mismatch | 12 |
| RNG state/internal invariant failure, caught panic | 13 |
| Run aborted by a configured limit (reserved) | 14 |
| Cancelled (reserved) | 15 |
| I/O error | 16 |
| Extension error (reserved for spec-19) | 17 |
| Already completed (target already reached) | 18 |

This table is the `mocassin-sim` process contract, not the .NET CLI table. A docs-drift check keeps the solver rows in
the CLI reference, solver-architecture page, and this specification equal to it code-for-code.

### 4. RNG

```text
derive_job_seed(master[32], c, k, j) = SHA-256(master[32] || u32_le(c) || u32_le(k) || u32_le(j)
                                           || UTF8("mocassin/job/v1"))
derive_lattice_seed(job_seed[32], request_hash[32])
  = SHA-256(UTF8("mocassin/lattice/v1") || job_seed[32] || request_hash[32])
```

The purpose text is fixed, not a parameter. `derive_job_seed` is exposed for verification; a normal run uses the
package seed and never re-derives silently. `seed_hash = SHA-256(seed)` is the only seed value in summaries/logs.
`--seed <hex32>` replaces the effective seed for this process for debugging and is reported by hash.

**Stream.**

```rust
pub struct Rng { inner: rand_chacha::ChaCha12Rng }
impl Rng {
    pub fn from_seed(seed: [u8;32]) -> Self;
    pub fn from_state(state: &RngStateV1) -> Result<Self, RngStateError>;
    pub fn export_state(&self) -> RngStateV1;
    pub fn next_u32(&mut self) -> u32;
    pub fn next_u64(&mut self) -> u64;
    pub fn next_f64(&mut self) -> f64;
    pub fn next_bounded(&mut self, upper: u32) -> u32;
    pub fn fork(&mut self, domain: &[u8]) -> Self;
}
```

Only the crate's public seed/stream/word-position APIs are used; the internal memory layout is never serialized. The
stream is the documented 64-bit block counter plus 64-bit stream id; `word_pos` is the 32-bit-word offset (68 bits).

| Method | Words | Result |
| --- | ---: | --- |
| `next_u32` | 1 | uniform `u32` |
| `next_u64` | 2 | low then high |
| `next_f64` | 2 | `(next_u64() >> 11) as f64 * 2^-53`, `[0,1)` |
| `next_bounded(u)` | 1/attempt | Lemire multiply-and-reject, `[0,u)`; `u == 0` returns 0 and consumes nothing |
| `fork(domain)` | 0 | new stream from SHA-256 derivation |

`next_bounded` is unbiased: reject while the low word is below `((−upper) mod upper)`; never use modulo. `fork`
hashes `"mocassin/rng-fork/v1" || 0x00 || key[32] || stream_le64 || word_pos_le128 || domain` and returns a fresh
stream; the parent is not advanced; `domain` is non-empty and ≤ 255 bytes, widths 8/16 bytes little-endian. The solver
never uses `thread_rng`, a time seed, or the OS source.

**State (64 bytes).** magic `"MCR1"` (offset 0, 4), `format_version` = 1 (4, u32 LE), `stream` (8, u64 LE),
`word_pos` (16, u128 LE), key (32, 32 bytes). The state carries the raw key by design, so a `.mcs` is as sensitive as
the seed: never log the state or key, expose only `seed_hash`. `from_state` validates magic/version and a word position
whose block counter fits the 64-bit counter (`word_pos < 2^68`), reconstructs the cipher, and resumes at the exact
32-bit word; mid-block resume repopulates the buffer so the next draw is identical. Round-trips resume at 0, 15, 16,
17, 1000, and after a fork. A change to draw semantics, the 64-byte layout, or the algorithm id is a state-format break
(new id and ADR); a change to seed/fork derivation is a reproducibility-contract change needing an ADR/version note.

**Streams.** One continuous simulation stream for the whole trajectory; a KMC pre-run and its main run share it because
the state is continuous (do not fork between them). Each extension gets
`rng.fork(b"extension:" || id_bytes || 0x00 || config_hash[32])`, where `config_hash` is SHA-256 of the UTF-8 config
JSON. The lattice stream is build-side only in .NET; Rust exposes `derive_lattice_seed` for vectors only. Same package +
binary + platform + seed ⇒ identical draws and state; cross-platform results are statistically equivalent, and bit-exact
floating point is not a gate. Golden vectors freeze derivation, draws, bounded draws, forks, and state export; a change
is a format break.

**Performance budgets** (Criterion, single-threaded, release, benchmark laptop class): `next_u32` ≥ 250 M draws/s;
`next_u64` ≥ 150 M/s; `next_f64` ≥ 120 M/s; `next_bounded` ≥ 200 M calls/s with ≤ 1.01 draws/call; 64-word refill
≤ 250 ns; state round-trip ≤ 500 ns; fork ≤ 1 µs. Record the method and raw numbers in the same-runner-class baseline;
a 10 % regression is measured only within that class. If a budget is missed, profile first; do not change draw
semantics (that needs an ADR and version).

### 5. `mocassin-sim` CLI

```text
mocassin-sim --db <project.msl> --job <id> [--io <dir>] [--stdout <file>] [--seed <hex32>]
             [--threads <n>] [--extension <path>] [--no-extensions] [--jump-log-max-ev <f64>]
             [--log-level <error|warn|info|debug|trace>] [--log-format human|json] [--dry-run] [--version]
```

- `--db` required, read-only. `--job` required 1-based `u32`; unknown id is exit 10 with available ids. `--io`
  accepted but not created. `--dry-run` loads, validates, prints the summary, writes nothing, exits 0; without it the
  CLI loads and validates then exits 10 with "engines are not implemented" and creates no `--io`. `--stdout` is
  rejected with `--dry-run` (10). `--seed` is exactly 64 hex chars, process-local, reported by hash. `--threads` is
  validated 1..=256 but unused. `--extension` returns `Unsupported` (10); `--no-extensions` is a no-op and conflicts
  with `--extension`. `--jump-log-max-ev` is validated finite > 0 but unused. `--log-level` defaults `info`;
  `--log-format` defaults `human`; logs go to stderr. `--version` prints `mocassin-sim <version>` and exits 0.
- Parse errors remap `clap`'s exit 2 to 10 with a CLI-owned message; help/version exit 0. `RUST_LOG` is not consulted.
  A panic in the inspection path is caught at `main`, logged, and exits 13; the dry-run path writes nothing.

Dry-run output is one line per group, stable order, invariant formatting: banner, package path, schema (format,
project id, job selection), model (signatures, counts), lattice (signature, size, length), job (id, kind, simulation
index), settings (the **resolved job settings** and composed flags), transitions (collections/directions/rules),
trackers (global, per cell), rng (`chacha12-v1`, seed hash), and validation `ok`. Model/lattice/job counts and
signatures must equal the package inspection/canonical summary for the same job. Build metadata is not printed. No
`--json`; the human format is frozen in the CLI reference.

### 6. Data-oriented base structures

- `InitialLattice`: flat `Vec<ParticleId>` row-major, `[u32;3]` dimensions and explicit strides, `A·B·C·P` checked.
- `Position`: `[i32;4]`, site index, stable flag, `u64` allowed mask from `particle_ids`; no 32-bit shifts.
- `EnvironmentModel`: per-position pair/cluster link vectors; the context builds the supercell CSR and sorting.
- Energy tables: flat `Vec<f64>` with explicit strides; cluster tables keep sorted `u64` codes and aligned energies.
- `DirectionPool`/`JumpStatus` are type-only containers with invariant tests. The context later replaces the
  placeholder pool with a supercell selection pool and makes `JumpLink` explicitly receiver-major
  (`{sender_path_id, receiver_path_id, link_id}`, 8 bytes); that is a public Rust API change with no format change,
  because the reader constructs neither.
- No `HashMap` in a per-cycle structure (the model cache may use one). Hot arrays are allocated at load; later
  specifications prove no allocation in the cycle.

### 7. Cross-language artifacts

| Artifact | Producer | Consumer |
| --- | --- | --- |
| `.msl` v1 package + summary | .NET writer | Rust reader, dry-run |
| Earlier-toolchain compatibility package | .NET writer (earlier toolchain) | Rust reader |
| Populated pair/cluster + MMC package | .NET real writer from a sample | reader, signatures/MMC |
| C-centred equivalent-start + MMC package | .NET real writer | reader/iteration, engine exact check |
| Raw payloads | .NET writer | scan/decode |
| Parameterization/lattice projection `.bin` vectors | .NET | projection reader/writer |
| Signature metadata | .NET | Rust test |
| RNG vectors | Rust (frozen) | RNG tests |
| Dry-run golden | Rust CLI | CLI test |
| Load/RNG bench evidence and baseline | Criterion | regression gate |
| Fuzz corpus | Rust + fixture seeds | fuzz targets |

Rust never writes `.msl`. The contract is .NET writes, Rust reads and validates, and the Rust logical summary (counts,
signatures, seed hash) equals the .NET canonical summary subset. The canonical projection has a true round-trip
(byte-identical re-encoding and digest). The RNG vectors document is a test-vector document (`format
"mocassin.rng-vectors"`, version 1, algorithm `chacha12-v1`), not a runtime format, and is not in the contract manifest.

The populated fixture is built by the real writer from a committed sample with non-empty pair/cluster tables, an MMC
job, a non-trivial per-node mask difference, and at least one direction mapped into another symmetry-equivalent start
bucket. The centred fixture carries four translation-equivalent starts per site, real cross-bucket mapping, and the
mask difference. Fixtures are never hand-edited; a failed comparison is a contract failure. No manifest, schema, or
payload version changes here.

## Interfaces and contracts

- The payload field set is owned by Contracts; Rust mirrors it.
- Stored payloads use smallest-width integers; projections use fixed width. The reader accepts every width and never
  re-encodes stored payloads.
- The lattice payload is an array of `u8`; the projection uses `bin`.
- The reader is read-only, runs no `integrity_check`, and verifies identity, schema, references, decode, invariants,
  signatures, and column/payload consistency.
- `ReaderLimits` is an envelope; a writer-valid package above a solver cap needs raised limits and is rejected clearly.
- `RngStateV1`, `chacha12-v1`, draw semantics, and seed/fork derivations are reproducibility contracts.
- Solver exits 0, 5, 10–18; 17/18 are reserved for spec-19's extension error and spec-16's already-completed
  outcome, parse errors remap to 10, and the dry run is write-free.

## Acceptance criteria

The dry run exits 0 with counts/signatures equal to the canonical summary; the earlier-toolchain compatibility package also opens; the
populated package validates and re-encodes both signatures. Each rule preserves the non-void symbol multiset and charge
within `1e-9`; path vector and length match movement; direction `node_displacements` when present has path length and finite values, and the solver validates its translation geometry against cross-bucket path nodes;
void is exempt from occupation and every non-void particle is in the collection-union mask. A direction mapped into another
start bucket is accepted (no `position_id == position` requirement). A 512 MiB writer-valid payload fits the element
budget; per-field caps are enforced and a raised compiler rule cap needs raised limits. Format-version columns match
payloads; job settings are not compared with simulation defaults. The solver exit-code rows match the canonical table.
Future versions and corrupt/truncated/oversized/bomb payloads are rejected before unbounded allocation. A changed
frequency, energy, background, or lattice particle is detected by signature re-encoding. Every index/length/finite/
kind/tracker invariant is validated and malformed input never panics. Seed derivation and RNG goldens, bounded draws,
`[0,1)` doubles, forks, and state round-trip pass. RNG budgets are met and recorded; the ceria load is under 100 ms.
The reader opens `0444` packages read-only with no sidecars. The time-boxed fuzz run finds no panic/OOM.
`cargo fmt`, clippy with `-D warnings`, and tests pass; `missing_docs` is clean.

## Test strategy

No mocks: real SQLite files, checked-in packages, raw payloads, and a real temporary directory; the only process
boundary is the CLI exit-code test running the built binary.

| Test | Assertion |
| --- | --- |
| Reader acceptance/compatibility | `msl-v1` opens read-only and the dry-run summary equals the canonical summary; the earlier-toolchain compatibility package maps and verifies with its original legacy summary |
| Populated/MMC | Non-empty tables, an MMC job, per-node mask difference, both signatures re-encode; the centred package has cross-bucket starts and masks |
| Schema/decode | Wrong ids/versions, missing table/column, malformed schema info; every raw payload decodes; unknown keys ignored; minimum-width ints, array lattice, null optionals |
| Bounds/validation | Truncation, oversized declared size, decompression bomb, depth/element violations fail without OOM; every invalid index/length/NaN/kind/flag/tracker returns the documented error |
| Occupation/equivalence | Void exempt; collection-union mask; mapped direction accepted without position equality |
| Conservation/movement | Symbol multiset and charge within `1e-9`; path vector/length vs movement; optional direction `node_displacements` length and finiteness validated (absent/nil legacy accepted, present empty/wrong length rejected); mutations rejected |
| Signatures | Both projections re-encode; `.bin` vectors round-trip byte-identically; mutated values rejected |
| RNG | Seed vectors match job expansion; draw/state goldens; bounded uniformity; fork separation; 64-byte round-trip at 0/15/16/17/1000 |
| CLI | Dry-run golden; exits 0/10/11/12/13/14/15/16 with 5 reserved; parse-error remap; help/version; `--stdout` conflict; no files written |
| Exit-code drift | Solver rows match the canonical table |
| Property/mutation | Random truncations/mutations never panic or exceed limits |
| Read-only | `0444` opens; no sidecars; no write API |
| Fuzz | Scan/decode/open targets run time-boxed with no crash/OOM |
| Performance | Ceria job load under 100 ms; RNG budgets; baseline recorded |

### Performance budgets

Load+validate one ceria job < 100 ms (release, warm); dry run end-to-end < 250 ms; peak RSS < 64 MiB; RNG per §4.
The load budget covers schema checks, one model/lattice/job decode, validation, and two signature re-encodes, and is a
fixture budget, not a promise for a 512 MiB package.

## Dependencies

Depends on spec-11 (schema, payload set, versions, fixtures), spec-10 (seed tuple, endianness, domain strings), spec-09
(six-field parameterization projection), spec-08 (five-field lattice projection and canonical encoding), and spec-12
(solver exit table and the `simulate` reservation). Constrains the context (consumes `JobPackage` and the runtime
model), the energy engine (field term and transport trust boundary), and the state layer (RNG state, seed hash).
Depends on `../adr/0005-statistical-parity-and-rng.md` and `../adr/0010-canonical-messagepack-signatures.md`.

Resolved by the rule/direction split: direction `node_displacements` supplies the positional field geometry and
the rule supplies endpoint charges, so the energy engine recomputes the per-direction transport formula exactly; a
legacy package omitting the direction member fails closed for nonzero fields. Open question: a writer-valid package
above a solver-only allocation cap needs raised limits; the caps are an envelope.

## Risks

| Risk | Mitigation |
| --- | --- |
| Schema drift with .NET | DTO tests decode every real payload; fixture and projection vectors; no second schema |
| Malicious/corrupt package | Non-allocating scan, element/depth/byte budgets, checked arithmetic, fuzzing, no `unwrap` on input |
| RNG change breaks reproducibility | `chacha12-v1` id, 64-byte layout, golden vectors, ADR; changes need a new ADR/version |
| RNG misses the KMC budget | Early Criterion budget; profile before changing; draw semantics fixed |
| `rand_chacha` API change | Pin the workspace version; only the RNG crate touches state APIs; byte layout is first-party |
| SQLite/Zstd build issues | Bundled rusqlite; workspace cache; Zstd already a dependency |
| Reader too strict/permissive | Explicit supported range and clear future-major error; semantic pass plus signature re-encode; the .NET verifier remains the full check |
| Per-direction occupation not reader-verifiable | Void-exempt collection-union mask here; the engine validates the resolved node mask; residual recorded |
| Transport formula not reader-verifiable | Finite/zero-consistency checks here; the energy engine bounds the field term; residual recorded |
| CLI contract drift | Frozen dry-run format and exit codes; golden and doc-drift tests |
| `--seed` misuse | Debugging only; hash reported; production uses the package seed |
| Fuzz toolchain unavailable | Nightly tier; time-boxed targets; fall back to the PR-fast mutation suite |
