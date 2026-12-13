# Design 18A — The neutral `.mcs` state document, writer, reader, and file sinks

Status: **design-review, frozen before implementation.** This is a design-only change for
`change/18a-mcs-state`, based on `main` at `4bc43a11211a0b88db9b16f1bb8911960e558d87` (the 17B merge). It adds no
production code, tests, or documentation beyond this note. The change declares the `design-review` extra; the
working design review is `.tmp/reviews/18a-mcs-state.md`; no committed review record is created; this note is
deleted before the merge. This is the first design-review round; §11 records the points a reviewer should
confirm.

Normative references: [spec 18](../specifications/spec-18-tracking-statistics-and-state-writer.md) (all
sections), [data contracts §4](../specifications/data-contracts.md#4-result-state-file-mcs-messagepack-version-1)
(the complete `.mcs` schema), [ADR 0010](../adr/0010-canonical-messagepack-signatures.md) (canonical
MessagePack projections), [ADR 0013](../adr/0013-format-compatibility-and-api-versioning.md) (`.mcs`
current-major only, additive members, fail-closed absence), [spec 14](../specifications/spec-14-simulation-context-initialization.md)
(`SimulationContext`, `ResumeState`, mobile identity), [spec 16](../specifications/spec-16-kmc-engine.md)
(live trackers/histograms, write points, `StateSnapshot`, `KmcResumeState`), [spec 17](../specifications/spec-17-mmc-engine.md)
(`MmcStateSnapshot`, MMC shape), [spec 19](../specifications/spec-19-solver-cli-hpc-and-extensions.md),
[spec 20](../specifications/spec-20-state-reader-and-evaluation-api.md), [spec 22](../specifications/spec-22-python-analysis-api.md),
and [spec 29](../specifications/spec-29-validation-parity-and-performance.md) (boundaries only).

## 1. Change boundary

### 1.1 Current tree facts

- `src/rust/crates/mocassin-state/src/lib.rs` is a placeholder (`StateModule`); its `Cargo.toml` already lists
  `mocassin-types`, `serde`, `serde_bytes`, `rmp-serde`, and `thiserror`.
- `mocassin-solver` has no `mocassin-state` dependency and no state file I/O. It has two borrowed persistence
  seams:
  - `kmc::StateSink` / `kmc::StateSnapshot` (`kmc/sink.rs`), and
  - `mmc::MmcStateSink` / `mmc::MmcStateSnapshot` (`mmc/sink.rs`).
- The engines already call the sink at every spec-16/spec-17 write point:
  - **KMC pre-run**: once per attempt-based pre-run chunk, `StatePhase::Prerun`, reason `"prerun"`,
    `is_final = false` (`KmcEngine::run`, pre-run loop).
  - **KMC main intermediates**: at a block boundary when `TargetCursor` crosses a `writeOutCount` target,
    `StatePhase::Main`, reason `"running"`, `is_final = false`.
  - **KMC final**: completion (`"completed"`), timeout (`"timeLimit"`), rate abort (`"rateLimit"`),
    cancellation (`"cancelled"`), and a cycle error (`"error"`) each attempt one final write
    (`KmcEngine::finish` / `cycle_error` / `entry_completed`).
  - **MMC intermediates**: at a block boundary when the target cursor crosses a `writeOutCount` target, reason
    `"running"`, `is_final = false` (`MmcEngine::run`).
  - **MMC final**: completion, equilibrium, timeout, rate abort, cancellation, and error attempt one final write
    (`MmcEngine::finish` / `cycle_error`).
  - `NoSaving` suppresses every call (`if !self.settings.no_saving`); `AlreadyCompleted` writes nothing.
- The live values are already owned by the engines: `StatisticsCollector` exposes `global()`, `mobile()`,
  `static_()`, and `jump_statistics()`; `MmcStatistics` exposes `energy_samples()`. The context owns the lattice,
  counters, live `trackers.mobile_positions` (`id -> absolute environment`), normalization, RNG, time, state
  flags, and lattice energy. The snapshot owns the phase, abort reason, `is_final`, wall time, and goals.

### 1.2 In scope (18A)

- The `mocassin-state` neutral document types for KMC and MMC: `McsState`, metadata, counters, trackers,
  mapping, jump statistics, histograms, energy samples, units, and runner.
- Canonical MessagePack read/write using `rmp-serde`, with map-form structs, camelCase keys, and the contract's
  field order.
- Semantic validation of a decoded document and of a document about to be written.
- The atomic file writer: target-directory temp file, flush/fsync, fail-closed encoded-size cap (default 3.5 GiB),
  atomic rename, `.bak`, and actionable errors.
- The solver-side `FileStateSink` (KMC) and `MmcFileStateSink` (MMC) adapters that map the snapshots to
  `McsState`.
- Real KMC and MMC run → `.mcs` → Rust reader round-trip evidence, the write-point integration, and the
  dependency-direction guard.
- The committed golden `.mcs` fixtures and their canonical summaries.

### 1.3 Deferred, with the spec-18 acceptance criteria they own

| Deferred slice | Spec-18 acceptance criteria still owned |
| --- | --- |
| **18B** `FileStateSource` / `ResumeAdapter` and resume continuation | "Resume restores lattice, cumulative counters, live trackers, histograms, RNG state, `K_fix`/`K_norm`/`RawMax`, cumulative goals, and time, and continues identically; the live mobile mapping is not replaced by an ascending re-derivation."; "The reader (`mocassin-state`) and the solver-side `FileStateSource` hand spec-16 the live mapping/tracker/histogram payload and the spec-14 state separately."; the `Resume` and `Reader seam` rows of the test strategy. |
| **18C** derived transport statistics and the statistics-output extension | The single-particle random-walk MSD, per-species/total transport values, conductivity/Nernst–Einstein consistency, Haven ratio, and "Statistics output contains no NaN or infinity for zero-field MMC/KMC cases."; the MSD/D, Conductivity, Species transport, Origin MSD, and Output test rows. |
| **spec 19** CLI/HPC wiring | Job-folder paths, `run.mcs`/`prerun.mcs` selection, `--no-state`/`NoSaving`, `--jump-log-max-ev`, signals, logging, and `solver.json`. |
| **spec 20 / 22** .NET and Python readers | "Real KMC/MMC runs write `.mcs` files that .NET and Python readers parse identically"; the cross-language `tests/contracts/state-v1-*.mcs` contract test. 18A supplies the Rust-written fixtures and writer; it makes no cross-language parse claim. |
| **spec 29** fuzzing | Malformed MessagePack, wrong types, oversized arrays, invalid indices, and version mismatches under a fuzz target. 18A has targeted corruption tests only. |
| **17C** MMC resume | MMC resume payload, MMC continuation, and the MMC-specific reader adapter. Spec 17's "17C/Step 18 owns the MMC `.mcs` shape/writer/reader" is satisfied for the neutral document by 18A; 17C owns the solver-side MMC resume values and continuation. |
| **spec 20** collector state hash | The collector's SHA-256 in `.msr` `run_state_sha256`. The `.mcs` itself has no checksum (data contracts §4.1). |

The 18A slice therefore satisfies these spec-18 acceptance criteria only: "MessagePack state files round-trip
through the reader and pass semantic validation"; "`metadata.phase` maps `Prerun -> "prerun"` and
`Main -> "run"`"; "`JumpStatistics.accepted_count` round-trips"; "Corrupt or truncated state files are rejected
with actionable context"; the MMC document shape (lattice and counters, KMC-only fields absent, simulated time
zero, energy samples as spec 18 defines them); and the Rust half of "Real KMC/MMC runs write `.mcs` files."

### 1.4 Why this fits one reviewable change

The schema, the codec, the atomic writer, the neutral reader, and the two file sinks are one vertical slice:
the writer has no useful test without the reader, the reader has no evidence without a real writer, and the
document types are shared by KMC and MMC. Splitting them would either leave unused public types or duplicate the
schema in two changes. Everything deferred consumes the fixed document and does not change its bytes:
`FileStateSource`/resume maps the document to engine values; derived statistics consume decoder output; the CLI
supplies paths; the cross-language readers consume the same fixture. The change is expected to touch roughly
three source modules in `mocassin-state`, one new `mocassin-solver/src/state/` module, and the named tests; it
does not touch the engines, the context, the compiler, or any `.msl`/`.msr` format.

## 2. Settled decisions

| # | Decision |
| --- | --- |
| D-1 | **One neutral document.** `mocassin-state` owns `McsState` and every nested wire type, the `rmp-serde` codec, semantic validation, and atomic file I/O. It never names `mocassin-solver`, `ResumeState`, `KmcResumeState`, or any engine type. |
| D-2 | **The solver owns the adapters.** `FileStateSink` and `MmcFileStateSink` live in `mocassin-solver` and map the engine snapshots to `McsState`. `mocassin-solver` adds an in-tree dependency on `mocassin-state`; the state crate adds an in-tree dependency on `mocassin-rng` for the one authoritative `RngStateV1` layout. No new external crate is added; `rmp-serde` is already a workspace dependency. |
| D-3 | **Map-form, camelCase, fixed order.** Structs are encoded with `Serializer::new(...).with_struct_map()` and `#[serde(rename_all = "camelCase")]`. The Rust struct field order is the document order; arrays keep their contract order. Unknown fields are ignored; unknown `format`, unknown `formatVersion`, and duplicate struct fields are rejected. |
| D-4 | **`wallTimeS` is fail-closed.** Metadata models it as `Option<f64>` so a missing key decodes to `None` and validation returns a specific `MissingWallTime` error; the writer requires `Some`. It is never defaulted silently (ADR 0013). |
| D-5 | **KMC-only fields are optional on the wire.** `globalTrackers`, `mobileTrackers`, `staticTrackers`, `mobileMapping`, and `jumpStatistics` are `Option<...>` and `skip_serializing_if = "Option::is_none"`. KMC writes `Some`; MMC writes `None` (absent). The reader requires them for KMC and accepts absent or empty for MMC, rejecting any non-empty MMC value. |
| D-6 | **Other optional fields.** `energySamples` is always emitted (empty for KMC, populated for MMC) and defaults to empty on decode. `particlePositions` and `runner` are omitted in 18A; the reader accepts and validates them when present. |
| D-7 | **Goal semantics.** `metadata.prerunGoal = KmcGoals::pre_run`; `metadata.totalGoal = KmcGoals::total`. For a pre-run state `total` is `initial_total`; after the reset it is `initial_total + pre-run overshoot`. `metadata.mcsCount` and `cycleCount` are cumulative. MMC writes `prerunGoal = 0`, `totalGoal = 0`. |
| D-8 | **Phase mapping.** `StatePhase::Prerun -> "prerun"` and `StatePhase::Main -> "run"`. MMC has no pre-run and always writes `"run"`. |
| D-9 | **Jump-statistics identity is derived from the model mapping.** `globalTrackerIndex` is the dense index; `particleIndex` and `transitionIndex` come from the dense `[collection][particle] -> tracker index` mapping, where `transitionIndex` is the dense collection index (data contracts §3.3: a collection is identified by its dense index). When histograms are present, the adapter fails closed if the mapping does not cover every global tracker exactly once; under `NoJumpLogging` the array is empty. |
| D-10 | **Histograms have no `inverseStep` on the wire.** The four histograms serialize `minEv`, `maxEv`, `bins`, `underflow`, and `overflow`; `inverse_step` is recomputed as `bins.len() / (max_ev - min_ev)` by the consumer (the 18B adapter). Version 1 requires exactly 1000 bins per histogram. |
| D-11 | **Atomic writer.** Validate, write to a `create_new` temp file in the target directory, serialize through a capped writer, flush and `sync_all`, keep the previous target as `<name>.bak` when configured (default on), atomically rename the temp over the target, then fsync the directory on Unix. A failure never leaves a partial `.mcs`; a failure between the two renames restores the backup. |
| D-12 | **Size cap.** The encoded-size cap is configurable with a default of 3.5 GiB (`3_758_096_384` bytes) and fails closed while writing, before any byte over the cap reaches the temp file. The reader has a configurable input cap defaulting to 4 GiB and rejects a larger file before decoding. The documented workload is below 4 GiB and is decoded in memory. |
| D-13 | **Reader validation is semantic, not just structural.** `StateReader` validates `format`/version, metadata, lattice length, particle indices, cell vectors, vector lengths, tracker counts, the live mobile mapping, jump-statistics indices and histograms, finite values, energy samples, the RNG algorithm/blob, and the MMC zero/one rules. `McsState::validate_against(&McsBinding)` checks the job binding (model signature, seed hash, job id, kind, lattice size, position count, particle count) for 18B. |
| D-14 | **No checksum in `.mcs`.** Integrity is the `.msr` SHA-256 computed by the collector; 18A neither writes nor verifies a container checksum. |
| D-15 | **Library-only delivery.** Tests construct `FileStateSink::new(directory)` and pass it to `KmcEngine::run`; spec 19 later wires job-folder paths and flags. `NoSaving` remains an engine decision and never reaches the sink. |
| D-16 | **No engine change.** 18A consumes the existing `StateSnapshot`/`MmcStateSnapshot` shapes unchanged. Any missing value is derived from the context/snapshot, never added to the snapshot except through the existing public fields. |

## 3. Schema mapping

### 3.1 Wire layout and order

The top-level value is one MessagePack map. The canonical order is the `McsState` field order below; the
nested maps follow their struct field order. `lattice` and `rngState` are MessagePack `bin` values
(`serde_bytes::ByteBuf`); every other numeric payload is a native MessagePack array.

```text
format
formatVersion
metadata
lattice
counters
globalTrackers        (KMC only; absent for MMC)
mobileTrackers        (KMC only; absent for MMC)
staticTrackers        (KMC only; absent for MMC)
mobileMapping         (KMC only; absent for MMC)
jumpStatistics        (KMC only; absent for MMC)
energySamples         (always; may be empty)
particlePositions     (optional; omitted by 18A)
```

There is no header, section table, alignment, compression, or checksum.

### 3.2 `McsState`

| Wire key | Rust type | Writer source | Validation |
| --- | --- | --- | --- |
| `format` | `String` | constant `"mocassin.mcs"` | must equal the constant |
| `formatVersion` | `u32` | constant `1` | must equal 1; any other value is `UnsupportedVersion` |
| `metadata` | `McsMetadata` | §3.3 | §3.3 |
| `lattice` | `ByteBuf` | `ctx.lattice.particles()` mapped by `ParticleId::get()` | length and particle indices |
| `counters` | `Vec<McsCounter>` | `ctx.counters.per_particle` | one per particle, index equal to position |
| `globalTrackers` | `Option<Vec<[f64;3]>>` | `statistics.global()` | KMC required; length = `trackerCounts.global`; finite |
| `mobileTrackers` | `Option<Vec<[f64;3]>>` | `statistics.mobile()` | KMC required; length = `trackerCounts.mobile`; finite |
| `staticTrackers` | `Option<Vec<[f64;3]>>` | `statistics.static_()` | KMC required; length = `trackerCounts.static`; finite |
| `mobileMapping` | `Option<Vec<u32>>` | `ctx.trackers.mobile_positions` (live) | KMC required; length = `trackerCounts.mobile`; permutation of the current non-void environments |
| `jumpStatistics` | `Option<Vec<McsJumpStatistics>>` | derived from `global_tracker_mapping` and `statistics.jump_statistics()` | KMC required (possibly empty under `NoJumpLogging`); length 0 or `trackerCounts.global`; indices and histograms |
| `energySamples` | `Vec<McsEnergySample>` | empty for KMC; `MmcStatistics::energy_samples()` for MMC | finite; `mcs <= mcsCount`; non-decreasing |
| `particlePositions` | `Option<Vec<u32>>` | omitted | if present: length = `trackerCounts.mobile`; values in range |

`serde_bytes::ByteBuf` gives the `bin` encoding directly. The lattice contains one byte per linearized
environment in the context's row-major order; `ParticleId` is `u8`, so the conversion cannot truncate.

### 3.3 `metadata`

Field order and types exactly as the contract:

| Wire key | Rust type | Source |
| --- | --- | --- |
| `solverVersion` | `String` | `env!("CARGO_PKG_VERSION")` in the solver adapter (the shared workspace version; `mocassin-sim` has the same version) |
| `modelSignature` | `String` | `ctx.job.model.signature` (parameterized signature) |
| `jobId` | `u32` | `ctx.job.job_id` |
| `kind` | `SimulationKind` (`"kmc"`/`"mmc"`) | `ctx.job.kind` |
| `phase` | `McsPhase` (`"prerun"`/`"run"`) | KMC `snapshot.phase`; MMC `"run"` |
| `createdUtc` | `String` | `format_utc(SystemTime::now())` in the adapter; `YYYY-MM-DDTHH:MM:SSZ` |
| `latticeSize` | `[u32;3]` | `ctx.dimensions.lattice_size()` |
| `positionCount` | `u32` | `ctx.dimensions.p()` |
| `particleCount` | `u32` | `ctx.dimensions.pc()` |
| `cellVectorsAngstrom` | `[[f64;3];3]` | `ctx.job.model.structure.cell_vectors_ang` |
| `particleCharges` | `Vec<f64>` | `ctx.job.model.particle.charges` |
| `particleSymbols` | `Vec<String>` | `ctx.job.model.particle.symbols` |
| `particleVacancyFlags` | `Vec<bool>` | `ctx.job.model.particle.is_vacancy` |
| `temperatureK` | `f64` | `ctx.job.settings.temperature_k` |
| `electricFieldVm` | `f64` | `ctx.job.settings.electric_field_vm` |
| `electricFieldDirection` | `[f64;3]` | `[0,0,0]` when the modulus is zero, else `ctx.job.settings.electric_field_direction` |
| `trackerCounts` | `McsTrackerCounts` | `ctx.trackers.global_tracker_count`, `mobile_count()`, `static_tracker_count`; zeros for MMC |
| `cycleCount` | `u64` | `ctx.counters.cycles` |
| `mcsCount` | `u64` | `ctx.counters.mcs` |
| `targetMcsp` | `u64` | `ctx.job.settings.target_mcsp` |
| `simulatedTimeS` | `f64` | `ctx.time_s` (0 for MMC) |
| `wallTimeS` | `Option<f64>` | `snapshot.wall_time_s`; `Some` for every valid document |
| `normalizationFactor` | `f64` | `ctx.normalization.k_norm` (1 for MMC) |
| `fixedNormalizationFactor` | `f64` | `ctx.normalization.k_fix` (1 for MMC) |
| `rawMaxJumpProbability` | `f64` | `ctx.normalization.raw_max` (0 for MMC) |
| `prerunGoal` | `u64` | `KmcGoals::pre_run`; 0 for MMC |
| `totalGoal` | `u64` | `KmcGoals::total`; 0 for MMC |
| `latticeEnergyEv` | `f64` | `ctx.lattice_energy_ev` |
| `flags` | `u64` | `ctx.state_flags` (solver state flags, not the job flag word) |
| `rngAlgorithm` | `String` | `mocassin_rng::RNG_ALGORITHM` (`"chacha12-v1"`) |
| `rngState` | `ByteBuf` | `ctx.rng.export_state().to_bytes()` (64 bytes) |
| `abortReason` | `String` | `snapshot.abort_reason` |
| `seedHash` | `String` | `mocassin_rng::seed_hash(&ctx.job.seed)` |
| `units` | `McsUnits` | fixed: `energy = "eV"`, `time = "s"`, `length = "angstrom"`, `tracker = "fractional"` |
| `runner` | `Option<McsRunner>` | `None` in 18A |

`McsTrackerCounts` uses `#[serde(rename = "static")]` for the Rust keyword field and keeps the contract order
`global, mobile, static`. `McsUnits` keeps `energy, time, length, tracker`; `McsRunner`, when present, keeps
`os, arch, rustVersion`. `trackerCounts` is metadata and is always present; MMC writes
`{global: 0, mobile: 0, static: 0}`.

`createdUtc` is generated in the solver adapter, not in `mocassin-state`; the state crate has no clock and no
`SystemTime` dependency. `format_utc` is a small internal function with a fixed 20-character UTC format and a
unit test against known epochs.

### 3.4 `counters`

One entry per particle index, in particle order:

```text
particleIndex, skip, success, rejected, blocked, startUnstable, endUnstable
```

`particleIndex` is redundant but self-describing; validation requires it to equal the array position and the
array length to equal `metadata.particleCount`. The counters come from `ctx.counters.per_particle`; `cycleCount`
and `mcsCount` are separate metadata fields. MMC keeps the same six-field layout with `skip`, `startUnstable`,
and `endUnstable` zero, matching spec 17 §7.

### 3.5 Trackers and mobile identity

- `globalTrackers`, `mobileTrackers`, and `staticTrackers` are fractional `[x, y, z]` arrays from
  `StatisticsCollector`.
- `mobileMapping[id]` is `ctx.trackers.mobile_positions[id]`, the **live** id-to-absolute-environment mapping.
  It is not sorted and is not re-derived. The context maintains it on every committed state change
  (`rebuild_mobile_positions`); spec-16 restores the live identity from this field on resume.
- `trackerCounts` is the cross-check: lengths must match, and `mobileMapping` must be a permutation of the
  current non-void lattice environments. A particle is void when its lattice byte is 0. This is the same set
  spec-14 uses for its ascending cross-check; the state reader does not re-derive the identity order.

### 3.6 Jump statistics and histograms

`jumpStatistics` has one entry per global tracker, in ascending `globalTrackerIndex` order. The wire field order
is `globalTrackerIndex, particleIndex, transitionIndex, acceptedCount, edge, positiveConfiguration,
negativeConfiguration, total`. The adapter builds the identity fields from the model's dense
`global_tracker_mapping` (`[collection][particle] -> index`):

```text
for collection in 0..collection_count:
    for particle in 0..particle_count:
        index = global_tracker_mapping[collection * particle_count + particle]
        if index >= 0:
            entries[index] = (globalTrackerIndex = index,
                              particleIndex = particle,
                              transitionIndex = collection)
```

When `statistics.jump_statistics()` is `Some`, the mapping must cover every index in
`0..trackerCounts.global` exactly once; otherwise the adapter returns `StateError::TrackerMapping { detail }` and
the sink fails closed instead of writing a mislabelled document. Under `NoJumpLogging` the adapter writes an empty
array and does not consult the mapping. `transitionIndex` is the dense collection index, the compiled transition
identity in data contracts §3.3.

`acceptedCount` comes from `JumpStatistics::accepted_count`. The four histograms (`edge`,
`positiveConfiguration`, `negativeConfiguration`, `total`) serialize:

```text
minEv, maxEv, bins, underflow, overflow
```

`bins` is the `Vec<u64>`; `inverseStep` is not a wire field and is recomputed by the consumer. Version 1 requires
exactly 1000 bins, matching `JUMP_HISTOGRAM_BINS`. Under `NoJumpLogging`, `statistics.jump_statistics()` is
`None`; the adapter writes `jumpStatistics: []` (present, empty), not a missing key. The tracker arrays remain
present.

### 3.7 Energy samples and optional diagnostics

- **KMC**: `energySamples` is present and empty. Spec-16 has no live KMC energy-sample series; 18C owns any
  derived/sampled series.
- **MMC**: one entry per `MmcStatistics::energy_samples()`:
  `mcs`, `latticeEnergyEv`, `acceptedDeltaEv` (the mean accepted energy change in the window).
- **`particlePositions`** is omitted by 18A. `mobileMapping` already carries the live identity positions; a
  duplicate array would be a second source of truth. The reader accepts it for a future diagnostics writer and
  validates length and range.
- **`runner`** is omitted by 18A. The solver does not have a reliable compiled rustc version string, and the
  field is optional. Spec 19 may add it as an additive optional member under ADR 0013.

### 3.8 Kind, phase, and the MMC shape

- `kind` is the job kind (`"kmc"` or `"mmc"`) and must match the fields present.
- `phase` is the string form of `StatePhase`: `Prerun -> "prerun"`, `Main -> "run"`. MMC always writes
  `"run"`; a `"prerun"` MMC document is rejected.
- **MMC** writes `globalTrackers`, `mobileTrackers`, `staticTrackers`, `mobileMapping`, and `jumpStatistics`
  as absent. `trackerCounts` is all zero. `simulatedTimeS = 0`, `prerunGoal = 0`, `totalGoal = 0`,
  `normalizationFactor = 1`, `fixedNormalizationFactor = 1`, `rawMaxJumpProbability = 0`. `energySamples`
  carries the MMC samples. The reader also accepts the KMC-only fields as empty arrays for MMC compatibility but
  rejects any non-empty value; a consumer must treat absent and empty identically.
- **KMC** requires the five KMC-only fields to be present. The tracker arrays must match `trackerCounts`.
  `jumpStatistics` may be empty only when no jump logging was active; it may not be absent.

### 3.9 No checksum

The document has no CRC, digest, or trailer. The collector computes SHA-256 over the exact file bytes and stores
it in `.msr` `run_state_sha256`; the `.mcs` reader does not verify a checksum. A corrupted document is caught by
the MessagePack decoder or semantic validation.

## 4. Writer

### 4.1 Interface

```rust
pub struct StateWriter { /* limits, keep_backup */ }

impl StateWriter {
    pub fn new() -> Self;                         // 3.5 GiB, keep_backup = true
    pub fn with_limits(limits: StateLimits) -> Self;
    pub fn with_backup(self, keep_backup: bool) -> Self;
    pub fn write_path(&self, state: &McsState, path: &Path) -> Result<(), StateError>;
    pub fn write_bytes(&self, state: &McsState) -> Result<Vec<u8>, StateError>;
}

pub struct StateLimits { pub max_encoded_bytes: u64 }
```

`write_path` first calls `state.validate()` and refuses an inconsistent document. `write_bytes` does the same and
is the test/golden path; it does not touch the filesystem.

### 4.2 Atomic algorithm

1. Validate `McsState`.
2. Compute a temp path in the **target directory**: `.<file-name>.<pid>.<sequence>.tmp` (a static atomic
   sequence). Open with `create_new`; an existing temp name is an error, never an overwrite.
3. Wrap the file in `CappedWriter` and `BufWriter`, then
   `rmp_serde::Serializer::new(&mut writer).with_struct_map()` and `state.serialize`. `CappedWriter` counts
   every written byte and returns an I/O error before the byte that would exceed `max_encoded_bytes`; the
   writer records `overflowed` so the error is reported as `SizeCap`, not a generic encode error.
4. `flush`, then `File::sync_all`. Re-check the counted size.
5. If the target exists and `keep_backup`: replace `<target>.bak` with the target (remove the old backup first on
   Windows, rename over it on Unix), then rename the temp over the target.
6. On Unix, open the target directory and `sync_all`; on Windows, skip the directory sync.
7. A `Drop` guard removes the temp file on every error path. If the temp→target rename fails after the
   target→backup rename, attempt to rename the backup back to the target and return an actionable error.

The only unavoidable window is a crash between the two renames; at that point the complete previous state exists
as `<target>.bak` and the target is absent. The writer restores it on an ordinary error; an operator can restore
it after a crash. The target `.mcs` is never a partially written file.

### 4.3 Size cap and encoded size

- Default cap: `3_758_096_384` bytes (3.5 GiB).
- The cap is checked in `CappedWriter` while encoding, so an over-cap state never produces a complete temp file.
- `write_bytes` uses the same counting writer around a `Vec<u8>`.
- `StateError::SizeCap { limit, observed }` names the limit and the observed byte count.
- `McsState::validate` also checks the lattice length and bounds before the write, so a lattice larger than the
  contract's `A*B*C*P` is a semantic error, not a size surprise.

### 4.4 Metadata sourcing

The adapter (not the state crate) builds `McsMetadata` from the snapshot and context using §3.3. It reads only
public context/snapshot fields: `snapshot.context.job` (model, settings, seed), `snapshot.context.dimensions`,
`snapshot.context.counters`, `snapshot.context.trackers`, `snapshot.context.normalization`,
`snapshot.context.rng`, `snapshot.context.time_s`, `snapshot.context.state_flags`,
`snapshot.context.lattice_energy_ev`, `snapshot.goals`, `snapshot.phase`, `snapshot.abort_reason`, and
`snapshot.wall_time_s`. No engine field or private context field is read.

`createdUtc` is the only value not in the snapshot; the adapter formats `SystemTime::now()` as
`YYYY-MM-DDTHH:MM:SSZ` with a small internal converter. It is not part of the scientific state and is excluded
from the golden summary.

### 4.5 `NoSaving`

The engine decides. `KmcEngine::run` and `MmcEngine::run` check `self.settings.no_saving` before every
`write_state` call; the sink is never called. `FileStateSink` has no "no saving" mode and does not see the flag.
The 18A test uses a counting sink to prove zero calls under `NoSaving`.

### 4.6 Errors

`StateError` is one `thiserror` enum used by both reader and writer, with path/stage context added by the
caller:

- `Format { found }`, `UnsupportedVersion { found, supported }`
- `MissingWallTime`
- `Metadata { field, detail }`
- `LatticeLength { expected, found }`, `ParticleIndex { environment, value, particle_count }`
- `TrackerCount { field, expected, found }`
- `MobileMapping { detail }`
- `TrackerMapping { detail }`
- `Histogram { tracker, field, detail }`
- `NonFinite { field }`
- `Binding { field, expected, found }`
- `RngState { detail }`
- `Decode { message }`, `Encode { message }`, `TrailingBytes`
- `SizeCap { limit, observed }`
- `Io { path, stage, source }`

The file sink maps `StateError` to `StateSinkError::new(format!("write {path}: {error}"))`; the engine maps a sink
error to exit 16 and never retries.

## 5. Reader

### 5.1 Interface

```rust
pub struct StateReader { /* limits */ }

impl StateReader {
    pub fn new() -> Self;                         // 4 GiB cap
    pub fn with_limits(limits: StateLimits) -> Self;
    pub fn read_path(&self, path: &Path) -> Result<McsState, StateError>;
    pub fn read_bytes(&self, bytes: &[u8]) -> Result<McsState, StateError>;
}
```

`read_path` checks `fs::metadata(path).len()` against the cap before opening, then reads at most
`cap + 1` bytes; `read_bytes` checks `bytes.len()` first. Both decode in two passes: a small
`McsHeader { format, formatVersion }` preflight first (unknown fields are skipped), so an unknown `format` or
`formatVersion` is rejected with `Format`/`UnsupportedVersion` before the full document is decoded; then the full
`McsState` with `rmp_serde::Deserializer::new(&mut Cursor::new(bytes))`, requiring the cursor to consume the whole
input (no trailing bytes), then `McsState::validate()`. The reader is pure apart from `read_path`'s I/O and has no
solver dependency.

### 5.2 Decode behavior

- Struct maps decode by key. Unknown keys are ignored (serde default). Duplicate struct fields are rejected by
  the serde struct decoder where it exposes them.
- `format` and `formatVersion` are regular fields; missing required fields are decode errors.
- `wallTimeS` missing yields `None` because the field is `Option<f64>`, then `MissingWallTime`.
- `lattice` and `rngState` must be MessagePack `bin`; an array of integers is a decode error.
- A truncated or malformed document returns `Decode { message }` with the decoder's byte/field context.
- Trailing bytes after the document return `TrailingBytes`.
- An unknown `format` or `formatVersion != 1` returns `Format` / `UnsupportedVersion` before any field is used.

### 5.3 Validation rules

`McsState::validate` runs in a fixed order so a malformed document has one documented error:

1. `format == "mocassin.mcs"`; `formatVersion == 1`.
2. `metadata.createdUtc` is a 20-character `YYYY-MM-DDTHH:MM:SSZ` UTC string.
3. `metadata.solverVersion`, `modelSignature`, and `seedHash` are non-empty; `modelSignature` and
   `seedHash` are 64-character lowercase hex. Particle symbols may be any UTF-8 string; their vector length is
   checked in rule 6 but their content is not constrained here (the project symbol pattern is a warning, not a
   `.mcs` rule).
4. `temperatureK` finite and `> 0`; `electricFieldVm` finite and `>= 0`; when the modulus is non-zero,
   `electricFieldDirection` is finite and normalized (`|norm - 1| <= 1e-6`); when zero, the direction is finite.
5. `latticeSize` axes non-zero; `positionCount > 0`; `particleCount > 0`; `cellVectorsAngstrom` finite with a
   finite non-zero determinant.
6. `particleCharges`, `particleSymbols`, and `particleVacancyFlags` each have length `particleCount`.
7. `lattice.len() == latticeSize[0] * latticeSize[1] * latticeSize[2] * positionCount` in checked `u64`, and
   every lattice byte is `< particleCount`.
8. `counters.len() == particleCount`; every `counters[i].particleIndex == i`.
9. `mcsCount <= cycleCount`.
10. `simulatedTimeS` finite and `>= 0`; `wallTimeS` is `Some`, finite, and `>= 0`; `normalizationFactor` and
    `fixedNormalizationFactor` finite and `> 0`; `rawMaxJumpProbability` finite and `>= 0`;
    `latticeEnergyEv` finite.
11. Tracker counts and arrays:
    - KMC: all five KMC-only fields are `Some`; `globalTrackers.len() == trackerCounts.global`,
      `mobileTrackers.len() == trackerCounts.mobile`, `staticTrackers.len() == trackerCounts.static`,
      `mobileMapping.len() == trackerCounts.mobile`. All tracker components are finite.
    - `mobileMapping` values are `< environment_count`, unique, and exactly the set of non-void lattice
      environments. The order is the live identity order and is not sorted by the reader.
    - MMC: `trackerCounts` all zero; each KMC-only field is `None` or an empty vector.
12. `jumpStatistics`:
    - KMC: `Some`; length is `0` or `trackerCounts.global`; every `globalTrackerIndex` is unique and in range;
      every `particleIndex < particleCount`; `transitionIndex` is accepted as the dense collection index (its
      collection count is not in the document); `acceptedCount` is unconstrained.
    - MMC: `None` or empty.
    - Each of the four histograms has exactly 1000 bins, finite `minEv`/`maxEv`, `minEv < maxEv`, and
      `maxEv - minEv` finite.
13. `energySamples`: each `mcs <= mcsCount`, `mcs` non-decreasing, `latticeEnergyEv` and `acceptedDeltaEv`
    finite. KMC may carry an empty array; MMC carries its samples.
14. `particlePositions` when present: length `trackerCounts.mobile`, values `< environment_count`.
15. KMC goals: `prerunGoal <= totalGoal`. MMC: `phase == "run"`, `prerunGoal == 0`, `totalGoal == 0`,
    `simulatedTimeS == 0.0`, `normalizationFactor == 1.0`, `fixedNormalizationFactor == 1.0`,
    `rawMaxJumpProbability == 0.0`.
16. `rngAlgorithm == "chacha12-v1"`; `rngState.len() == 64`; the blob's magic, version, and word-position bound
    pass `RngStateV1::from_bytes` (the state crate depends on `mocassin-rng` for the one authoritative layout).
17. `abortReason` is one of `running`, `prerun`, `completed`, `equilibrium`, `timeLimit`, `rateLimit`,
    `cancelled`, `error`. MMC's `equilibrium` is included.
18. `units` is exactly `{energy: "eV", time: "s", length: "angstrom", tracker: "fractional"}`.
19. `trackerCounts` is consistent with the arrays as in rule 11; the global tracker count is not otherwise
    bounded by the document.
20. `runner`, when present, has non-empty `os` and `arch`; `rustVersion` may be empty because the solver does not
    yet record a reliable rustc version. 18A never writes `runner`.

The validation order is not a user-facing API, but the first failure is stable for tests.

### 5.4 Binding to the job

`McsState::validate_against(&McsBinding)` calls `validate()` and then checks:

```rust
pub struct McsBinding<'a> {
    pub model_signature: &'a str,
    pub seed_hash: &'a str,
    pub job_id: u32,
    pub kind: SimulationKind,
    pub lattice_size: [u32; 3],
    pub position_count: u32,
    pub particle_count: u32,
}
```

Every mismatch is `Binding { field, expected, found }`. This is the neutral half of the spec-14/spec-16 resume
binding; the 18B `FileStateSource` supplies the job values, re-derives the ascending mobile environment set for
the spec-14 cross-check, and passes the live `mobileMapping` to `KmcResumeState`. The `.mcs` has no lattice
signature field (spec-14 §12); the binding is model signature + seed hash + job id + dimensions.

### 5.5 Compatibility

- Unknown fields are ignored for forward compatibility.
- Unknown `format` and `formatVersion != 1` are rejected; `.mcs` is current-major only under ADR 0013.
- A missing optional member (for example `runner`, `particlePositions`, or `energySamples`) decodes to its
  documented absence meaning; a missing `wallTimeS` is the one absence that fails closed.
- Adding a field to a future writer requires the ADR 0013 addendum conditions and a format-version decision;
  18A does not add one.

### 5.6 Size and memory

The reader checks the encoded length against the input cap (default 4 GiB) before decoding and documents that
the whole document is loaded into memory. The writer's default 3.5 GiB cap means a normal writer output fits. The
decoder can still allocate according to declared container lengths before the semantic length checks; target
fuzzing and a streaming/non-allocating pre-scan are spec-29 work. The release contract is the file cap plus an
actionable error, not a guarantee against an adversarial MessagePack length prefix.

## 6. Adapter mapping

### 6.1 Module layout

```text
src/rust/crates/mocassin-state/src/
├── lib.rs          # crate docs, constants, re-exports
├── document.rs     # McsState and nested wire types
├── validate.rs     # McsState::validate, McsBinding, validation helpers
├── read.rs         # StateReader, StateLimits
└── write.rs        # StateWriter, capped writer, atomic file

src/rust/crates/mocassin-solver/src/state/
├── mod.rs          # pub use FileStateSink, MmcFileStateSink, options
├── map.rs          # snapshot -> McsState (KMC and MMC), jump-statistics mapping, format_utc
└── file_sink.rs    # FileStateSink, MmcFileStateSink, paths, error mapping
```

`mocassin-solver/src/lib.rs` gains `pub mod state;` and its crate docs lose the "persistent `.mcs` remains Step
18" sentence. `mocassin-solver/Cargo.toml` adds `mocassin-state.workspace = true`.
`mocassin-state/Cargo.toml` adds `mocassin-rng.workspace = true`.

### 6.2 `FileStateSink` (KMC)

```rust
pub struct FileStateSink { directory: PathBuf, writer: StateWriter }

impl FileStateSink {
    pub fn new(directory: impl Into<PathBuf>) -> Self;       // run.mcs / prerun.mcs
    pub fn with_writer(directory: impl Into<PathBuf>, writer: StateWriter) -> Self;
    pub fn run_path(&self) -> PathBuf;
    pub fn prerun_path(&self) -> PathBuf;
}

impl StateSink for FileStateSink {
    fn write(&mut self, snapshot: StateSnapshot<'_>) -> Result<(), StateSinkError>;
}
```

`write` chooses `prerun.mcs` for `StatePhase::Prerun` and `run.mcs` for `StatePhase::Main`, builds the document
using §3, and calls `writer.write_path`. `is_final` does not change the path; intermediate and final writes
overwrite the same phase file under the atomic algorithm, and the `.bak` holds the immediately previous write.
The adapter returns `StateSinkError` with the path and stage for any mapping or I/O failure; the engine maps it
to exit 16 and never retries.

The mapping is a pure function `kmc_state(snapshot, created_utc) -> Result<McsState, StateError>`. It reads only
§3.3/§3.4/§3.5/§3.6 public fields. A jump-statistics mapping failure is reported as a state-sink error; the
engine's exit-16 contract is unchanged. The context invariant sweep does not currently validate the global
mapping, so the adapter fails closed rather than writing a wrong identity.

### 6.3 `MmcFileStateSink` (MMC)

```rust
pub struct MmcFileStateSink { directory: PathBuf, writer: StateWriter }

impl MmcFileStateSink {
    pub fn new(directory: impl Into<PathBuf>) -> Self;       // run.mcs
    pub fn with_writer(directory: impl Into<PathBuf>, writer: StateWriter) -> Self;
    pub fn run_path(&self) -> PathBuf;
}

impl MmcStateSink for MmcFileStateSink {
    fn write(&mut self, snapshot: MmcStateSnapshot<'_>) -> Result<(), MmcStateSinkError>;
}
```

MMC always writes `run.mcs` with `phase = "run"` and §3.8's zero/one metadata. `energySamples` comes from
`snapshot.statistics.energy_samples()`. The five KMC-only fields are `None`. Counters come from the context;
`targetMcsp` comes from the job; `simulatedTimeS` is the context's zero.

### 6.4 Dependency direction

- `mocassin-state` depends on `mocassin-types` (existing) and `mocassin-rng` (new, in-tree), plus
  `serde`/`serde_bytes`/`rmp-serde`/`thiserror` already declared. It does not depend on `mocassin-solver`,
  `mocassin-msl`, SQLite, or the CLI.
- `mocassin-solver` adds `mocassin-state` and keeps its existing dependencies.
- The guard is two tests:
  - `mocassin-state/tests/no_solver_dependency.rs` reads `include_str!("../Cargo.toml")` and asserts it does not
    name `mocassin-solver`;
  - `mocassin-solver/tests/state_dependency_direction.rs` reads both manifests and asserts the solver names
    `mocassin-state` and the state manifest never names the solver.
  Cargo resolves the real graph; the textual test is the fast, reviewable guard against a reverse edge. The test
  is not a substitute for the compiler: a hidden transitive edge is caught by `cargo deny`/`cargo tree` in the
  policy gate.
- **Dependency gate.** The two new edges are in-tree path dependencies (`mocassin-solver -> mocassin-state` and
  `mocassin-state -> mocassin-rng`); no new external crate or registry source is added. The merge message's
  `Scope`/free text records the justification, and `./tools/verify.sh policy --require` (which runs the dependency
  policy/`cargo deny` check) must pass at the final freeze.

### 6.5 Supplying the sink without spec-19

The sink is a library type. A run harness constructs `FileStateSink::new(job_directory)`, passes
`&mut sink` to `KmcEngine::run`, and reads the file with `StateReader`. No CLI flag, job-folder layout, signal
handler, `solver.json`, or `--no-state` wiring is added. Spec 19 will construct the same type from the job
folder and map `--no-state` to the existing `NoSaving` flag; `--jump-log-max-ev` remains a `KmcOptions` input.

## 7. Tests and focused commands

### 7.1 Named tests and evidence

**`src/rust/crates/mocassin-state/tests/state_round_trip.rs`**

| Test | Evidence |
| --- | --- |
| `kmc_document_round_trips_through_a_file` | Build a full KMC document with distinct counters, tracker values, mobile mapping, four histograms, and `acceptedCount`; `StateWriter::write_path`; `StateReader::read_path`; `assert_eq!` on the whole document. |
| `mmc_document_round_trips_without_kmc_fields` | MMC document with energy samples; round-trip; `globalTrackers`…`jumpStatistics` are `None`; `trackerCounts` zero; `phase == "run"`. |
| `mmc_document_accepts_empty_kmc_fields` | Encode MMC with `Some(vec![])`; reader accepts and treats them as empty. |
| `encoded_document_is_deterministic` | Two `write_bytes` calls of the same document are byte-identical. |
| `previous_state_is_kept_as_run_mcs_bak` | Write A then B; target is B; `run.mcs.bak` is A; both decode. |
| `size_cap_failure_leaves_the_previous_state_untouched` | Write A; attempt B with a small cap; `SizeCap`; target still A; no temp file. |
| `write_validates_before_touching_the_target` | Invalid lattice length; `LatticeLength`; target absent. |

**`src/rust/crates/mocassin-state/tests/state_validation.rs`**

| Test | Evidence |
| --- | --- |
| `unknown_format_and_major_are_rejected` | `format = "other"` -> `Format`; `formatVersion = 2` -> `UnsupportedVersion`; `formatVersion = 0` -> `UnsupportedVersion`. |
| `missing_wall_time_is_rejected_fail_closed` | Serialize `McsState` with `wall_time_s = None` directly; reader -> `MissingWallTime`; no default. |
| `bad_wall_time_values_are_rejected` | `-1`, `NaN`, `Inf` -> `NonFinite`/`Metadata`. |
| `lattice_length_particle_index_and_cell_vectors_are_validated` | Short lattice, lattice byte `>= particleCount`, singular/NaN cell vectors. |
| `metadata_vector_lengths_and_tracker_counts_are_validated` | Wrong `particleCharges`/`particleSymbols`/`particleVacancyFlags` lengths; tracker arrays shorter/longer than counts. |
| `mobile_mapping_must_be_a_live_permutation_of_non_void_environments` | Duplicate, out-of-range, void target, and missing non-void environment. |
| `jump_statistics_indices_histograms_and_finite_values_are_validated` | Duplicate/out-of-range `globalTrackerIndex`, wrong bin count, `minEv >= maxEv`, NaN tracker value. |
| `energy_samples_are_finite_and_within_the_mcs_count` | `mcs > mcsCount`, decreasing `mcs`, NaN energy. |
| `rng_algorithm_and_state_blob_are_validated` | Wrong algorithm, 63/65-byte blob, bad magic, bad version. |
| `unknown_fields_are_ignored` | Serialize a mirror struct with an extra top-level key; reader succeeds and preserves the known fields. |
| `truncated_and_corrupt_messagepack_is_rejected_with_context` | `b"\xc1"`, a half-truncated valid document, and trailing bytes; error names MessagePack/trailing. |
| `binding_mismatch_is_rejected` | Each of model signature, seed hash, job id, kind, lattice size, position count, particle count -> `Binding`. |
| `validation_guard_rejects_an_inconsistent_document` | A document that is structurally decodable but semantically invalid (e.g. lattice length) is rejected. This test fails if `McsState::validate` is removed from `StateReader::read_bytes`; it is the explicit guard-removal test. |

**`src/rust/crates/mocassin-state/tests/state_golden.rs`**

| Test | Evidence |
| --- | --- |
| `state_v1_kmc_small_fixture_matches_its_canonical_summary` | Read `tests/contracts/state-v1-kmc-small.mcs`; assert metadata, counters, tracker counts, histogram totals, and `acceptedCount` against frozen Rust literals. The adjacent `.json` is the canonical cross-language summary for 20/22 and is not parsed in 18A. |
| `state_v1_mmc_small_fixture_matches_its_canonical_summary` | Read `tests/contracts/state-v1-mmc-small.mcs`; assert the MMC zero/one metadata, counters, energy samples, and absent KMC fields against frozen Rust literals. |

**`src/rust/crates/mocassin-state/tests/no_solver_dependency.rs`**

| Test | Evidence |
| --- | --- |
| `the_state_manifest_never_depends_on_the_solver` | `Cargo.toml` text guard. |

**`src/rust/crates/mocassin-solver/tests/state_write_kmc.rs`**

| Test | Evidence |
| --- | --- |
| `real_kmc_run_writes_a_readable_run_state` | Real fixture job, `FileStateSink`, completion; `run.mcs` exists; `StateReader` decodes; metadata matches job/context; `wallTimeS == summary.wall_time_s`. |
| `prerun_and_main_writes_use_their_phase_files` | Pre-run enabled; `prerun.mcs` and `run.mcs` exist; phases and reasons match. |
| `a_pre_run_goal_is_written_before_the_overshoot_is_added` | `prerun.mcs` has `phase == "prerun"`, `prerunGoal == summary.goals.pre_run`, `totalGoal == summary.goals.initial_total`. |
| `final_total_goal_is_the_cumulative_initial_total_plus_overshoot` | `run.mcs` has `totalGoal == summary.goals.total`, `mcsCount == summary.mcs`, cumulative across pre-run and main. |
| `mobile_mapping_is_the_live_context_mapping` | After a run with accepted migration, `mobileMapping == ctx.mobile_positions()`; a permutation of non-void environments. |
| `jump_statistics_match_the_live_collector` | Final `run.mcs` histogram bins/underflow/overflow and `acceptedCount` equal the engine's live `StatisticsCollector` at the final snapshot. |
| `write_out_count_and_final_guarantee_produce_the_expected_files` | `writeOutCount = 0` and `N`; the final file exists; a recording wrapper sees the expected intermediate/final calls; `NoSaving` sees zero. |
| `no_saving_never_calls_the_file_sink` | Counting wrapper; `NO_SAVING`; zero calls; no files. |
| `a_failed_file_sink_stops_the_run_with_exit_16` | Read-only directory or failing writer; sink error; exit 16; no retry. |
| `written_metadata_matches_the_job_and_context` | Every §3.3 field compared to its documented source, including `seedHash`, `rngState`, `flags`, `targetMcsp`, and field normalization. |

**`src/rust/crates/mocassin-solver/tests/state_write_mmc.rs`**

| Test | Evidence |
| --- | --- |
| `real_mmc_run_writes_a_readable_run_state` | Real MMC job; `MmcFileStateSink`; `run.mcs` decodes; `phase == "run"`. |
| `mmc_state_has_no_kmc_trackers_and_zero_time` | Five KMC fields absent; `trackerCounts` zero; `simulatedTimeS == 0`; normalization 1/1/0; goals 0. |
| `mmc_energy_samples_round_trip` | Final samples equal `MmcStatistics::energy_samples()`; `acceptedDeltaEv` preserved. |
| `mmc_equilibrium_abort_reason_is_written` | Equilibrium run writes reason `"equilibrium"`; final flag. |
| `mmc_no_saving_never_calls_the_file_sink` | Zero calls and no file under `NO_SAVING`. |

**`src/rust/crates/mocassin-solver/tests/state_dependency_direction.rs`**

| Test | Evidence |
| --- | --- |
| `mocassin_solver_depends_on_mocassin_state` | Solver manifest contains `mocassin-state.workspace = true`. |
| `mocassin_state_does_not_depend_on_mocassin_solver` | State manifest does not name the solver. |

**`src/rust/crates/mocassin-solver/tests/state_fixture.rs`** (ignored generator)

`generate_state_v1_fixtures` runs a deterministic small KMC and MMC job, writes
`tests/contracts/state-v1-kmc-small.mcs` and `state-v1-mmc-small.mcs`, and writes a canonical JSON summary for
each. The `.json` is a fixed-order text assembled by the test helper (no JSON parser or new dependency is needed
in 18A); spec 20/22 parse it as JSON later. The test is `#[ignore]` and is run explicitly; the committed fixtures
are regenerated only with the real writer, and the command and format version are recorded in
`tests/contracts/README.md`. The `.mcs` bytes are an observation, not a byte-for-byte regeneration contract
(`createdUtc` changes); the golden summary excludes `createdUtc` and other volatile release metadata.

**Existing suites**: `kmc_run_writes`, `kmc_run_real`, `kmc_resume`, `mmc_run`, `mmc_statistics`, `mmc_cycle`,
and `mmc_energy` remain regression suites and must not be weakened. The write-point counts are already covered by
the recording sinks there; 18A adds the real-file integration on top.

### 7.2 Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-state --lib
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-state --test state_round_trip
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-state --test state_validation
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-state --test state_golden
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-state --test no_solver_dependency
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_write_kmc
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_write_mmc
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_dependency_direction
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_run_writes
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_run
cargo fmt --manifest-path src/rust/Cargo.toml -p mocassin-state -- --check
cargo clippy --manifest-path src/rust/Cargo.toml -p mocassin-state --all-targets -- -D warnings
./tools/verify.sh docs --require
```

At the final implementation freeze: merge current `main`, run `./tools/verify.sh all --require` exactly once,
then freeze the completion commit. This design phase runs only `./tools/verify.sh docs --require`.

### 7.3 Guard-removal evidence

`state_validation.rs::validation_guard_rejects_an_inconsistent_document` is the named guard-removal test:
deleting the `state.validate()` call in `StateReader::read_bytes` makes the inconsistent document decode and the
test fail. The completion reviewer may also apply a patched copy that removes the call and run
`cargo test ... --test state_validation` to confirm. Validation is not only a test helper; it runs in the
production read and write paths.

### 7.4 Golden fixtures

The fixtures are `tests/contracts/state-v1-kmc-small.mcs`, `state-v1-kmc-small.json`,
`state-v1-mmc-small.mcs`, and `state-v1-mmc-small.json`. The `.json` is a fixed-order canonical summary of
metadata (excluding `createdUtc` and volatile release metadata), counters, tracker counts, histogram totals, and
energy samples. It is generated by the ignored test, not hand-authored. The `.mcs` files are read by the Rust
golden test in 18A and are the input for the spec-20/22 cross-language contract test later. `.gitignore` already
allows `tests/contracts/**/*.mcs`.

## 8. Non-goals

- No `FileStateSource`/`ResumeAdapter`, no `KmcResumeState` construction, no resume continuation, no 18B.
- No derived transport statistics, statistics dump, MSD/diffusion/conductivity/mobility/Haven evaluation, or
  `.msr` integration; 18C/spec-20 own those.
- No spec-19 CLI/HPC run path, job-folder layout, signals, `solver.json`, `--no-state`, or `--jump-log-max-ev`
  wiring.
- No .NET `McsReader`, Python `read_mcs`, or cross-language parse claim; spec-20/22 own those.
- No fuzzing target; spec-29 owns it.
- No 17C MMC resume.
- No `.mcs` checksum or `.msr` hash computation; the collector owns that later.
- No engine, context, compiler, `.msl`, `.msr`, or schema change.
- No new external crate: the only additions are the in-tree `mocassin-solver -> mocassin-state` and
  `mocassin-state -> mocassin-rng` edges; `rmp-serde` is already a workspace dependency used by `mocassin-msl`.
- No `.mcs` reader in `mocassin-msl`; the state crate stays independent of the package reader.

## 9. Risks and mitigations

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Schema drift between the Rust writer, data contracts, and the .NET/Python readers | 18A builder; 20/22 builders | One `McsState` source of field order/types; the §3 mapping table; the golden `.mcs`/`.json`; the cross-language contract test in 20/22; the design note and data contracts reviewed together. |
| Atomicity failure leaves a missing or corrupt target | 18A builder | temp file in the target directory, `create_new`, capped write, `sync_all`, backup, rename, directory fsync, restore on error, `Drop` cleanup, and tests for cap failure and backup. |
| `.bak` doubles disk use for large states | 18A builder | `StateWriter::with_backup(false)`; default on for safety; spec 19 can expose the choice. |
| Encoded size exceeds the cap or the reader's memory | 18A builder; spec-29 | 3.5 GiB fail-closed writer cap, 4 GiB reader input cap, checked lattice arithmetic, documented in-memory bound; fuzzing and a possible streaming path are spec-29. |
| MMC accidentally serializes KMC-only fields | 18A builder | `Option` + `skip_serializing_if`; MMC writer `None`; reader rejects non-empty MMC values; wire-level test. |
| Cross-language incompatibility (camelCase, `bin`, native arrays, field order) | 20/22 builders | The exact §3 layout; `with_struct_map`; `ByteBuf`; golden fixtures; the 20/22 parser test. 18A does not claim cross-language success. |
| Resume hand-off loses the live mobile identity or cumulative goals | 18B builder | `mobileMapping` is the live context vector; `totalGoal`/`prerunGoal` mapping in §3.3; `McsBinding` checks; the 18B tests; spec-16's resume validation remains the final authority. |
| Global tracker mapping is missing or duplicated | 18A builder | The adapter derives identities from `global_tracker_mapping`, requires exactly one cover, and fails closed as exit 16; a future context invariant can validate the mapping earlier. |
| `createdUtc` format or clock drift | 18A builder | One internal formatter with fixed-width UTC and a known-epoch unit test; the reader validates the shape; the golden summary excludes it. |
| Windows rename semantics differ | 18A builder | A platform helper removes an existing backup/target before rename on Windows; Unix rename-over; `platform-ci` is not requested in 18A, and the Linux gate plus the documented helper is the evidence. |
| Dependency creep (state -> rng) | 18A builder/reviewer | The rng crate is the single authority for the 64-byte blob; no external crate is added; the dependency-direction tests and `cargo deny` gate. If the reviewer rejects the edge, the fallback is a local length/magic/version check duplicated from ADR 0005. |

## 10. Normative pages and documentation

- **No normative specification change is required.** Data contracts §4 already defines the complete schema,
  field order, types, MMC omission, validation, and compatibility. Spec 18 already defines the writer, reader,
  atomicity, and acceptance. The implementation will not edit `dev/docs/specifications/**`.
- Crate-level docs in `mocassin-state/src/lib.rs` and the new `mocassin-solver/src/state/mod.rs` document the
  public surface and the writer/reader invariants.
- `tests/contracts/README.md` gains the `state-v1-*.mcs`/`.json` bullet with the generator command and the
  "bytes are an observation" note.
- If the implementation finds a genuine schema ambiguity (none is expected after this note), it stops and
  reports it rather than editing the normative page silently.

## 11. Open questions for the design reviewer

These are confirmations, not deferred contracts; the design has a chosen answer for each.

1. **`mocassin-state -> mocassin-rng`.** Confirm the in-tree edge is acceptable so the 64-byte blob has one
   authority. The alternative is a local 64-byte/magic/version check in `mocassin-state`, duplicating ADR 0005's
   layout. The recommendation is the edge.
2. **Fixed 1000 histogram bins.** Confirm v1 readers should require exactly 1000 bins (the spec's fixed layout)
   rather than accepting any positive bin count. The recommendation is fixed 1000; a future configurable-bin
   writer would be a format-version decision.
3. **`abortReason` vocabulary.** Confirm unknown reason strings are rejected. The recommendation is strict
   membership in the documented set; treating it as opaque would be more forward-compatible but weaker
   corruption detection.
4. **Golden binary fixtures before 20/22.** Confirm committing `state-v1-kmc-small.mcs` and
   `state-v1-mmc-small.mcs` now is acceptable, with the Rust golden test as the only reader in 18A. The
   recommendation is yes; the fixtures are the cross-language input the contract already anticipates.
5. **`energySamples` presence for KMC.** Confirm the writer always emits `energySamples` (empty for KMC) rather
   than omitting it when empty. The recommendation is always present, matching the fixed top-level shape and
   making the reader's default mainly a compatibility affordance.

## 12. Freeze checklist

- [x] Design note only; no production code, tests, or fixture.
- [x] Scope, deferred list, schema mapping, writer, reader, adapter, tests, non-goals, risks, and open questions
      are explicit.
- [x] `cargo` focused commands and the single final `all --require` freeze step are named.
- [x] `./tools/verify.sh docs --require` passes on this note.
- [ ] Commit the frozen design note at a new 40-hex commit; stop before implementation.
- [ ] Delete this note before the merge after implementation and completion review.
