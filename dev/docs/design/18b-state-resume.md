# Design 18B — `FileStateSource`, `ResumeAdapter`, and KMC resume continuation

Status: **design-review, revised and re-frozen before implementation.** This is a design-only change for
`change/18b-state-resume`, based on `main` at `c346d86ae04b5fb4177eb4fd5e43500ce442415e` (the 25B1 merge). The first
freeze `23cf985` was reviewed `changes-required`; the revised freeze `19c7969` passed round 2. This revision
resolves the round-1 Majors/Minor 1–2/Notes N-1–N-4 and records the implementation notes N-5–N-9 (§12 is the
point-by-point map). It adds no production code, test, fixture, or documentation beyond this note. The
change declares the `design-review` extra; the working design review is `.tmp/reviews/18b-state-resume.md`; no
committed review record is created; this note is deleted before the merge.

Normative references: [spec 18](../specifications/spec-18-tracking-statistics-and-state-writer.md) (§1, §5, §7, §8,
acceptance, test strategy, dependencies, risks), [data contracts §4](../specifications/data-contracts.md#4-result-state-file-mcs-messagepack-version-1)
(the `.mcs` schema and validation), [ADR 0013](../adr/0013-format-compatibility-and-api-versioning.md) (current-major
`.mcs`, additive members, fail-closed absence), [spec 14](../specifications/spec-14-simulation-context-initialization.md)
(`ResumeState`, `ContextOptions::resume`, mobile identity), [spec 16](../specifications/spec-16-kmc-engine.md)
(`KmcResumeState`, resume validation/restore, completion), [spec 17](../specifications/spec-17-mmc-engine.md)
(the 17C MMC boundary), and 18A's merged code and design note (branch history; the note is deleted in the merged
tree). The 18A completion review's S-1 (the missing KMC goal-ordering check) is the one 18A defect 18B corrects.

## 1. Change boundary

### 1.1 Current tree facts

- `mocassin-state` owns the neutral v1 document, `StateReader`, `StateWriter`, semantic validation, `McsBinding`,
  and the atomic file writer. It never names the solver, `ResumeState`, or `KmcResumeState`.
- `mocassin-solver::state` already owns the write adapters: `FileStateSink` (KMC `prerun.mcs`/`run.mcs`) and
  `MmcFileStateSink` (MMC `run.mcs`). `mocassin-solver` already depends on `mocassin-state`; the reverse edge does
  not exist.
- `mocassin-solver::context::ResumeState` (spec 14) and `context::ResumePhase` exist. `ContextOptions::resume`
  accepts the plain state; `SimulationContext::initialize` validates it against the job/dimensions/lattice and
  returns `InitOutcome::AlreadyCompleted` for `ResumePhase::Completed` before building the runtime.
- `mocassin-solver::kmc::KmcResumeState`, `LiveTrackerValues`, `resume::{validate, restore}`, and the engine's
  `KmcOptions::resume` exist. `KmcEngine::new` requires `resume` exactly when `ctx.origin == Resumed`, validates the
  whole payload against the context/goals/options, restores the live mobile identity, tracker values, and
  histograms, and returns `AlreadyCompleted` for a completed or run-phase-at-goal state.
- The engine already writes every `.mcs` field the resume needs; the writer's `prerun.mcs`/`run.mcs` naming and
  phase/reason mapping are fixed by 18A/spec 16.
- The neutral reader checks `jumpStatistics.globalTrackerIndex` uniqueness/range and one-cover, but **not** that
  entry `i` carries index `i`; the 18A writer emits ascending order, but a reader-valid document may permute the
  entries. The adapter must key by `globalTrackerIndex`, not by array position.
- The 18A writer emits `jumpStatistics: []` both for `NoJumpLogging` and for jump logging with zero global
  trackers; the wire form is empty in both cases, and an empty array is not a `NoJumpLogging` sentinel.
- No `FileStateSource`, `ResumeAdapter`, or `.mcs`-to-resume mapping exists. The 18A design deferred exactly this
  slice.
- The 18A completion review recorded S-1: the 18A design's reader rule "KMC `prerunGoal <= totalGoal`" is not
  implemented in `McsState::validate_kmc`. A corrupt state can carry nonsensical goals into 18B.

### 1.2 In scope (18B)

- `mocassin-solver::state::FileStateSource`: select `run.mcs` over `prerun.mcs`, decode through the neutral
  `StateReader`, enforce the file-name/phase agreement, and wrap the neutral and adapter errors with path context.
- `mocassin-solver::state::ResumeAdapter`: a pure, job-bound mapping from a decoded `McsState` to spec-14
  `ResumeState` and spec-16 `KmcResumeState`, with full validation of the job binding and the resume-specific
  consistency rules.
- The resume-continuation evidence through the real file path: write with `FileStateSink`, read with
  `FileStateSource`, initialize the context, construct the engine, and continue to completion.
- The 18A S-1 correction: the neutral KMC goal-ordering check (`prerunGoal <= totalGoal`) and its test, plus the
  one-sentence data-contract clarification that the neutral readers enforce it.
- The data-contract clarification that `jumpStatistics.globalTrackerIndex` identifies the entry and readers key by
  it, with the 20/22 consequence (§9); the wire schema does not change.
- Status and architecture documentation updates.

### 1.3 Deferred, with the spec-18 acceptance criteria they own

| Deferred slice | Spec-18/spec-17 acceptance criteria still owned |
| --- | --- |
| **17C MMC resume** | The solver-side `ResumeState`/MMC payload for MMC, MMC continuation, the MMC source method, and the "MMC resume is rejected/implemented" tests. 18B's source is KMC-only and rejects MMC with an actionable error. |
| **18C derived transport statistics and output** | The single-particle MSD/diffusion, per-species/total transport values, conductivity/Nernst–Einstein/Haven evaluation, statistics dump, and "no NaN/infinity for zero-field MMC/KMC". 18B only hands tracker/histogram values to the engine; it computes no derived quantity. |
| **spec 19 CLI/HPC run path** | Job-folder wiring, a resume/no-resume flag, `--no-state`/`NoSaving`, signal handling, logging, `solver.json`, the exit-18 message, and the process-level mapping of the source's error codes. 18B is library-only. |
| **spec 20 / 22 readers** | The .NET `McsReader`, the Python `read_mcs`, the cross-language parse of `tests/contracts/state-v1.mcs`, and their canonical summaries. 18B adds no reader outside Rust and makes no cross-language claim. |
| **spec 29 fuzzing** | Adversarial MessagePack lengths, wrong types, oversized arrays, and a fuzz target for the neutral decoder. 18B inherits the 4 GiB reader cap and has targeted corruption tests only. |
| **`.mcs` checksum and `.msr` integration** | The collector's SHA-256 in `results.run_state_sha256`. 18B reads the `.mcs` only; it does not verify a container checksum (there is none) and does not touch `.msr`. |
| **Writer/engine changes** | No new write point, no new `.mcs` field, no change to the engine's validation authority, and no change to the KMC/MMC cycle. The only state-crate change is the S-1 goal-ordering check. |

The 18B slice therefore satisfies these spec-18 criteria: "Resume restores lattice, cumulative counters, live
trackers, histograms, RNG state, `K_fix`/`K_norm`/`RawMax`, cumulative goals, and time, and continues identically;
the live mobile mapping is not replaced by an ascending re-derivation"; "the main `mcsCount`/`totalGoal` are
cumulative, so a pre-run plus main run counts the overshoot once"; "the reader (`mocassin-state`) and the solver-side
`FileStateSource` hand spec-16 the live mapping/tracker/histogram payload and the spec-14 state separately; the
state crate has no solver dependency"; the `Resume` and `Reader seam` test-strategy rows; and "Corrupt or truncated
state files are rejected with actionable context" through the resume seam.

### 1.4 Why this fits one reviewable change

The source has no useful evidence without the adapter, and the adapter has no useful evidence without the real
writer/reader file path: a mid-run continuation test needs all three. The neutral document is fixed by 18A; this
change consumes it without changing its bytes. The adapter is one pure mapping plus one file-selection module; the
only extra state-crate touch is a one-line check that 18A's own design and completion review already require. The
deferred slices consume the produced resume values and do not change the document. The change touches
`mocassin-solver/src/state/` (two new modules), the state-crate KMC validator, two new solver test binaries, one
state test, and status/architecture docs; it does not touch the engines, the context logic, the compiler, the
writer, or any package/results format.

## 2. Settled decisions

| # | Decision |
| --- | --- |
| D-1 | **KMC-only source.** `FileStateSource::load_kmc` and `ResumeAdapter::adapt_kmc` build the KMC pair. A valid MMC document is rejected with `StateError::Metadata { field: "kind", ... }` naming 17C; 17C adds the MMC source method rather than changing this one. |
| D-2 | **The neutral reader is reused, not reimplemented.** The source calls `StateReader::read_path`; the adapter calls `McsState::validate_against(&McsBinding)`. The solver never parses MessagePack and never re-defines the schema. |
| D-3 | **The adapter re-validates.** `adapt_kmc` runs `validate_against` even when the caller already decoded through `StateReader`, so the pure adapter is safe standalone. The engine remains the authority for the payload-vs-context checks (tracker lengths, live-mapping permutation, histogram range/step, phase/goal consistency). |
| D-4 | **Two resume values, one payload.** `ResumePayload { resume: ResumeState, kmc: KmcResumeState }` is the pure adapter result; `LoadedResume { path, resume, kmc }` adds the selected path for the source. |
| D-5 | **`run.mcs` precedence, no fallback.** `select` probes `run.mcs` first, then `prerun.mcs`. A corrupt, unreadable, mislabelled, or mismatched `run.mcs` fails; it is never silently replaced by `prerun.mcs`. `.bak` is not a resume source. |
| D-6 | **File name and phase agree.** `run.mcs` must carry `metadata.phase == "run"`; `prerun.mcs` must carry `"prerun"`. A mismatch is rejected instead of misinterpreting the file. |
| D-7 | **Phase and completion are classified once.** `Prerun` maps to `ResumePhase::Prerun`; a run-phase document with `abortReason == "completed"` maps to `Completed`; every other run-phase reason maps to `Run`. The per-phase reason vocabulary is closed; `equilibrium` is rejected for KMC. |
| D-8 | **Completion is fail-closed.** A `Completed` classification requires `mcsCount >= totalGoal` and job-derived goal identity; otherwise the adapter returns a metadata error instead of skipping the run. |
| D-9 | **Goals are cumulative and are passed verbatim.** `KmcResumeState.prerun_goal = metadata.prerunGoal` and `total_goal = metadata.totalGoal`; the adapter pre-checks them against the job-derived pre-run/initial total (with the `USE_PRERUN` gate) and the one-chunk pre-run overshoot bound because the context's `Completed` path never reaches the engine. |
| D-10 | **Normalization is reconstructed exactly.** `K_fix = fixedNormalizationFactor`, `K_norm = normalizationFactor`, `RawMax = rawMaxJumpProbability`; `K_auto = 1/RawMax` when `RawMax` is finite and positive, else `1.0` (spec 14 §11). `K_norm` is never recomputed; the stored value is authoritative. |
| D-11 | **The live mapping and the cross-check are separate.** `KmcResumeState.mobile_positions` is the live id-to-environment vector from `metadata.mobileMapping`; `ResumeState.mobile_positions` is the ascending set of non-void environments from the document lattice. The adapter never derives the live identity from the set. |
| D-12 | **Histograms are keyed by `globalTrackerIndex`, not array position.** The adapter fills one slot per declared global tracker and returns the values in ascending tracker-index order. `inverse_step` is recomputed as `bins.len() / (maxEv - minEv)` (18A D-10). An empty `jumpStatistics` array maps to `Some(Vec::new())` unconditionally: it is the wire form for `NoJumpLogging` **and** for jump logging with zero global trackers, not a `NoJumpLogging` sentinel. The engine validates presence/length/range/step against its options. |
| D-13 | **No silent defaults.** Missing `wallTimeS`, a missing KMC field, a malformed histogram set under jump logging, an unknown format/version, or a contradictory phase/goal/reason is an error. The only derivations are the documented `K_auto` rule and the ascending cross-check. |
| D-14 | **Exit codes are actionable and layered.** Missing/probe/read I/O is 16; decode, format/version, binding, schema, phase, goal, and completion errors are 12; a malformed RNG blob is 13. `AlreadyCompleted` is an outcome (exit 18 via the caller), not an error. |
| D-15 | **The 18A S-1 check is corrected in the neutral reader.** `McsState::validate_kmc` rejects `prerunGoal > totalGoal`; data contracts §4.5 names the rule. This is the only state-crate behaviour change and it is a tightening every writer already satisfies. |
| D-16 | **Library-only.** No CLI flag, job-folder layout, signal handler, `solver.json`, logging, or `--no-state` wiring. The integration is the documented construction sequence in §5.2. |

## 3. Document-to-resume mapping

### 3.1 Reading path and file selection

```rust
pub struct FileStateSource {
    directory: PathBuf,
    reader: StateReader,
}

impl FileStateSource {
    pub fn new(directory: impl Into<PathBuf>) -> Self;                  // StateReader::new()
    pub fn with_reader(directory: impl Into<PathBuf>, reader: StateReader) -> Self;
    pub fn directory(&self) -> &Path;
    pub fn run_path(&self) -> PathBuf;                                  // <dir>/run.mcs
    pub fn prerun_path(&self) -> PathBuf;                               // <dir>/prerun.mcs
    pub fn select(&self) -> Result<Option<PathBuf>, StateSourceError>;
    pub fn load_kmc(&self, job: &JobPackage) -> Result<LoadedResume, StateSourceError>;
}
```

`select` probes with `fs::metadata`:

1. `run.mcs` exists (any file type) -> `Some(run_path)`;
2. else `prerun.mcs` exists -> `Some(prerun_path)`;
3. else `None`.

A metadata error other than `NotFound` is `StateSourceError::Probe` (exit 16), never a fallback. `load_kmc` returns
`NoStateFile` when `select` is `None`. `read_path` then decodes and validates the neutral document. The selected
file's expected phase is checked against `metadata.phase` (D-6). `run.mcs` is preferred when both exist; a completed
`run.mcs` therefore shadows the older `prerun.mcs`.

The design accepts the 18A completion review's T-1 (a bare relative target's directory fsync) as a write-side issue
outside 18B: the source only reads, and the sink always writes through `directory.join(...)`.

### 3.2 `ResumeState` mapping

Every field of spec-14 `ResumeState` has one documented source. `state.validate_against` has already checked the
identity fields; the adapter copies them unchanged.

| `ResumeState` field | `.mcs` source | Rule |
| --- | --- | --- |
| `phase` | `metadata.phase` + `metadata.abortReason` | §3.4 |
| `model_signature` | `metadata.modelSignature` | copied; bound to `job.model.signature` |
| `seed_hash` | `metadata.seedHash` | copied; bound to `mocassin_rng::seed_hash(&job.seed)` |
| `job_id` | `metadata.jobId` | copied; bound |
| `kind` | `metadata.kind` | copied; bound; the adapter additionally requires KMC |
| `lattice_size` | `metadata.latticeSize` | copied; bound |
| `position_count` | `metadata.positionCount` | copied; bound |
| `particle_count` | `metadata.particleCount` | copied; bound to the compiled particle count |
| `particles` | `lattice` | each byte -> `ParticleId::new(byte)`; length/index validated by the reader |
| `counters` | `counters[i]` | six fields -> `ParticleCounters`; `particleIndex == i` validated by the reader |
| `cycles` | `metadata.cycleCount` | copied verbatim (cumulative) |
| `mcs` | `metadata.mcsCount` | copied verbatim (cumulative) |
| `simulated_time_s` | `metadata.simulatedTimeS` | copied; finite, non-negative |
| `normalization.k_fix` | `metadata.fixedNormalizationFactor` | finite, positive |
| `normalization.k_auto` | `metadata.rawMaxJumpProbability` | `1/RawMax` when finite and positive, else `1.0` (D-10) |
| `normalization.raw_max` | `metadata.rawMaxJumpProbability` | copied; finite, non-negative |
| `normalization.k_norm` | `metadata.normalizationFactor` | copied; finite, positive; never recomputed |
| `rng_state` | `metadata.rngState` | `RngStateV1::from_bytes`; the reader already validated magic/version/length |
| `state_flags` | `metadata.flags` | copied opaquely |
| `mobile_positions` | `lattice` | `Some(ascending non-void environments)`; this is the spec-14 cross-check, **not** `metadata.mobileMapping` |

The context still validates the whole `ResumeState` before its `Completed` shortcut; the outcome itself uses the
binding fields, `phase`, `mcs`, and `particles` (for the mobile count). `counters`, `cycles`, `time`,
`normalization`, `rng_state`, and `state_flags` are still built so the payload is complete and testable.

### 3.3 `KmcResumeState` mapping

| `KmcResumeState` field | `.mcs` source | Rule |
| --- | --- | --- |
| `phase` | `metadata.phase` + `metadata.abortReason` | same classification as `ResumeState.phase` (one function) |
| `prerun_goal` | `metadata.prerunGoal` | copied; must equal the job-derived effective pre-run target (§3.5) |
| `total_goal` | `metadata.totalGoal` | copied; bounded by the job-derived initial total and one-chunk overshoot (§3.5) |
| `wall_time_s` | `metadata.wallTimeS` | required `Some`, finite, non-negative; copied as the cumulative base |
| `mobile_positions` | `metadata.mobileMapping` | the live id-to-environment vector, not sorted |
| `trackers.global` | `globalTrackers` | copied; length/finite validated by the reader |
| `trackers.mobile` | `mobileTrackers` | copied |
| `trackers.static_` | `staticTrackers` | copied |
| `jump_statistics` | `jumpStatistics` | keyed into ascending `globalTrackerIndex` slots; `Some(Vec::new())` when the array is empty |

`metadata.trackerCounts` is not copied: it sizes the histogram slot table and is the reader's cross-check. The
engine derives the expected tracker counts from the context index space and validates the payload against it. The
`jumpStatistics` identity fields (`particleIndex`, `transitionIndex`) are not used by `KmcResumeState`; they label
the wire document for readers. `acceptedCount` and all four histograms are mapped.

### 3.4 Phase, completion, and abort-reason classification

The writer fixes the vocabulary. The adapter classifies the document once and uses the same value for both resume
structs:

| `metadata.phase` | `metadata.abortReason` | `ResumePhase` | Why |
| --- | --- | --- | --- |
| `prerun` | `prerun` | `Prerun` | normal pre-run checkpoint |
| `prerun` | `timeLimit`, `rateLimit`, `cancelled`, `error` | `Prerun` | an aborted pre-run continues; it resets if `mcs >= prerunGoal` |
| `run` | `running` | `Run` | intermediate main checkpoint |
| `run` | `timeLimit`, `rateLimit`, `cancelled`, `error` | `Run` | an aborted main run continues from the checkpoint |
| `run` | `completed` | `Completed` | the run finished; the context returns `AlreadyCompleted` |
| `prerun` | `running`, `completed` | error | contradictory: the writer never emits these |
| `run` | `prerun` | error | contradictory |
| any | `equilibrium` | error | MMC-only reason; a KMC state cannot carry it |

`Completed` additionally requires:

- `metadata.mcsCount >= metadata.totalGoal` (a "completed" document below its own total is inconsistent);
- `metadata.prerunGoal == job_pre_run` and `metadata.totalGoal` within the §3.5 bound, so a hand-edited or corrupt
  state cannot claim completion against a bogus goal and skip the run.

A run-phase document with `abortReason == "running"` and `mcs >= totalGoal` is classified `Run`, not `Completed`;
the engine's existing run-entry check returns `AlreadyCompleted`, and it validates the payload against the job
first. This keeps the context shortcut for the writer's real completed state while leaving the engine as the
authority for a "running" checkpoint.

`metadata.phase` is not derived from the file name; the file name is a cross-check (D-6). `metadata.phase` is not
rewritten to match the requested mode.

### 3.5 Goals, completion, and cumulative counters

Spec 14 §10 and spec 16 §8 define the arithmetic. The adapter computes the job-derived values with the same
effective-pre-run gate the engine uses:

```text
raw = Goals::for_job(&job, mobile_count)            // public context helper
use_prerun = job.settings.flags.contains(USE_PRERUN) && job.settings.pre_run_mcsp > 0
job_pre_run     = if use_prerun { raw.prerun } else { 0 }
job_initial_total = if job_pre_run > 0 { raw.total } else { round_up_100(raw.main) }
```

`mobile_count` is the count of non-void bytes in the decoded lattice (`!= 0`), which is the spec-14 mobile count the
context will derive from `ResumeState.particles`. The gate matters: with `pre_run_mcsp > 0` but `USE_PRERUN` off,
the engine has no pre-run and its initial total is `round_up_100(main)`, not `round_up_100(pre_run + main)`.

The pre-run overshoot is bounded by one pre-run chunk. The engine writes a pre-run checkpoint after each
`max(1, pre_run / 100)`-attempt chunk; at most one accepted step per attempt advances MCS, so a state that has just
crossed the goal carries `overshoot <= max(1, pre_run / 100)`. A resumed pre-run at/above the goal resets with that
stored overshoot; it does not run another chunk first. Therefore:

```text
max_overshoot = if job_pre_run > 0 { (job_pre_run / 100).max(1) } else { 0 }
```

Checks:

| Phase | `prerunGoal` | `totalGoal` | `mcsCount` |
| --- | --- | --- | --- |
| `Prerun` | `== job_pre_run` | `== job_initial_total` (the pre-reset total; no overshoot yet) | `<= job_pre_run + max_overshoot` |
| `Run` | `== job_pre_run` | `job_initial_total <= totalGoal <= job_initial_total + max_overshoot` | no extra check |
| `Completed` | `== job_pre_run` | `job_initial_total <= totalGoal <= job_initial_total + max_overshoot` | `>= totalGoal` |

The lower bound rejects the dangerous direction (a target below the job's initial total). The upper bound rejects a
corrupt `totalGoal` (for example `u64::MAX`) that would otherwise become an absurd run target, and it is the
maximum real pre-run overshoot implied by the engine's chunk rule; a legitimate effective total always satisfies
it. The `Prerun` equality matches 18A's writer, which stores the initial total before the reset. The `Prerun`
`mcsCount` bound is the N-6 fail-closed guard: the reset uses `mcs - prerunGoal`, so a corrupt pre-run `mcs` above
the one-chunk crossing bound would become an unbounded overshoot; the adapter rejects it before the context. (For
`Run`/`Completed`, the `.mcs` `mcsCount` is trusted as document progress; the `.msr` SHA-256 and the consumer own
whole-file integrity, and the engine returns `AlreadyCompleted` from the restored counter. This is the recorded
residual.)

`Goals::for_job` failing (zero mobile, zero total, overflow) is a metadata error (`field: "goal"`) with the context
error text; the job cannot have produced a valid state. `round_up_100` and the overshoot addition are checked and
return a metadata error on overflow. The real-run tests compare the adapter's acceptance with the engine's written
goals, and the disabled-pre-run test asserts the written `totalGoal` equals `round_up_100(target_mcsp * mobile_count)`
and the adapter accepts, so a too-small or too-large rounding drift fails. The engine remains the authority for the
non-completed payload; the adapter's pre-check exists because the context's `Completed` path never reaches the
engine.

The cumulative mapping is verbatim: `ResumeState.cycles = cycleCount`, `ResumeState.mcs = mcsCount`,
`KmcResumeState.total_goal = totalGoal`. A pre-run plus main run therefore counts the pre-run overshoot once: the
pre-run document carries the initial total, the reset adds the overshoot to `goals.total`, and the main run's
`run.mcs` carries the effective cumulative total and the cumulative `mcsCount`.

### 3.6 Live mobile identity versus the ascending cross-check

- `metadata.mobileMapping[id]` is the **live** id-to-environment mapping at the write. It is not sorted, and the
  writer writes `ctx.trackers.mobile_positions` after every committed state change.
- `KmcResumeState.mobile_positions` is that vector. The engine restores `lattice.mobile_tracker` and
  `trackers.mobile_positions` from it (spec 16 §9), so mobile tracker values stay attached to the particle identity.
- `ResumeState.mobile_positions` is `Some(ascending environment set)` derived from the decoded lattice. The context
  compares that set with its own derivation from `ResumeState.particles` — the resumed particle array, not the job's
  initial lattice (spec 14 §12). The adapter never puts the live permutation into this field: doing so would make
  every mid-run resume fail the context cross-check, and a re-derivation of the live order would silently reassign
  tracker ids.
- The neutral reader has already proved that `mobileMapping` is a permutation of the document's non-void
  environments. The context proves the same environment set against the resumed particle array; the engine proves
  the live vector is a permutation of the context's non-void set.

### 3.7 Trackers, histograms, and accepted counts

`jumpStatistics` entries are **keyed by `globalTrackerIndex`**, not by array position. The neutral reader has
checked that the indices are unique, in range, and a one-cover of `0..trackerCounts.global`, but not that entry `i`
carries index `i`; a reader-valid document may permute the entries. The adapter allocates one slot per declared
global tracker, fills `slots[entry.globalTrackerIndex]`, and returns the slots in ascending tracker-index order.
A duplicate or out-of-range slot is a `Histogram` error even if the reader's one-cover check is removed (defense in
depth). The identity fields are not part of the resume payload; they only label the wire document. Each histogram
maps:

```text
min_ev, max_ev, bins, underflow, overflow -> JumpHistogram {
    min_ev, max_ev,
    inverse_step: bins.len() as f64 / (max_ev - min_ev),
    underflow, overflow, bins,
}
```

The reader guarantees 1000 bins and `minEv < maxEv`; the engine then checks `min_ev == 0`,
`max_ev == jump_log_max_ev`, and the recomputed step within `1e-12` relative tolerance (spec 16 §9). The adapter
does not duplicate those option-dependent checks. `acceptedCount` is copied with its entry.

An empty `jumpStatistics` array maps to `Some(Vec::new())` **unconditionally**. It is the wire form both for
`NoJumpLogging` and for jump logging with zero global trackers; it is not a `NoJumpLogging` sentinel. The engine
ignores the histograms under `NoJumpLogging` and accepts an empty set when `global_tracker_count == 0`; under jump
logging with a non-zero tracker count, an empty set is the engine's `ResumeMismatch` (wrong length). Tracker arrays
are always present for KMC and are always mapped.

### 3.8 Fields deliberately not mapped

| `.mcs` field | Why it is not resume state |
| --- | --- |
| `metadata.solverVersion`, `createdUtc`, `runner` | provenance only; not scientific state |
| `metadata.cellVectorsAngstrom`, `particleCharges`, `particleSymbols`, `particleVacancyFlags`, `temperatureK`, `electricFieldVm`, `electricFieldDirection`, `targetMcsp` | job/model properties; the model signature and job binding are the authority, and the context rebuilds the energy/field runtime from the job |
| `metadata.trackerCounts` | sizes the histogram slot table and is the reader's array/one-cover cross-check; the engine derives the runtime counts from the context |
| `metadata.latticeEnergyEv` | the context recomputes the lattice energy from `ResumeState.particles`; the stored value is analysis data |
| `metadata.rngAlgorithm` | validated as `"chacha12-v1"`; the algorithm is implied by `mocassin-rng` |
| `metadata.units` | validated as the fixed v1 units |
| `energySamples` | analysis output; KMC writes an empty array, and 18C owns KMC series |
| `particlePositions` | optional diagnostics; `mobileMapping` is the authoritative live identity |

This table is part of the design: "not mapped" is a deliberate decision, not an omission.

### 3.9 Errors, context, and exit codes

```rust
pub enum StateSourceError {
    NoStateFile { directory: PathBuf },
    Probe { path: PathBuf, source: std::io::Error },
    Read { path: PathBuf, source: StateError },
    Rejected { path: PathBuf, source: StateError },
    PhaseFileMismatch { path: PathBuf, expected: McsPhase, found: McsPhase },
}

impl StateSourceError {
    pub fn exit_code(&self) -> ExitCode;
}
```

| Failure | Variant | Exit |
| --- | --- | --- |
| neither file exists | `NoStateFile` | 16 |
| metadata probe error other than `NotFound` | `Probe` | 16 |
| missing/unreadable file, read error | `Read { StateError::Io }` | 16 |
| malformed/truncated MessagePack, unknown format/version, size cap, schema, `MissingWallTime`, non-finite, lengths, particle index, mobile mapping, histogram, binding | `Read { source }` | 12 |
| malformed RNG blob | `Read { StateError::RngState }` | 13 |
| adapter binding/schema/goal/phase/completion failure | `Rejected { source }` | 12 |
| adapter RNG parse failure | `Rejected { StateError::RngState }` | 13 |
| file name and phase disagree | `PhaseFileMismatch` | 12 |
| a completed state | not an error; `ResumePhase::Completed` -> `InitOutcome::AlreadyCompleted` | 18 at the caller |

The mapping is total: any `StateError` other than `Io`/`RngState` maps to 12; `Io` maps to 16; `RngState` maps to
13. Error messages name the path and the failing field; they never include the RNG blob or the raw seed. The
adapter returns `StateError` because it has no path; the source adds the path in `Read`/`Rejected`.

## 4. Validation and failure

### 4.1 Layered authority

| Layer | Checks | Does not check |
| --- | --- | --- |
| `StateReader` / `McsState::validate` | format/version, metadata schema, lattice length/indices, counter length/index, finite values, `wallTimeS` presence, tracker lengths/finiteness, `mobileMapping` permutation, jump-statistics one-cover (order not significant; the adapter keys by index) and 1000-bin histograms, energy samples, RNG algorithm/blob, MMC zero/one rules, KMC goal ordering (D-15) | the job binding, the phase/reason pairing, the job-derived goals, the context index space |
| `ResumeAdapter` / `validate_against` | model signature, seed hash, job id, kind, lattice size, position/particle counts; then KMC-only, job-derived goals, phase/reason/completion, `wallTimeS` presence defensively, RNG reparse | tracker lengths against the context, live-mapping permutation against the context, histogram range/step against the options |
| `SimulationContext::initialize` | `ResumeState` binding (again), particle array/index, simulated time, counter length, `K_fix`/`K_auto`/`K_norm`/`RawMax`, ascending mobile-set cross-check | goals, flags, abort reason |
| `KmcEngine::new` | resume presence/origin pairing, tracker lengths, live-mapping permutation, phase/goal consistency, wall time, histogram presence/length/range/step | document schema |

The overlap is intentional: the neutral reader is the schema authority, the adapter is the job/completion gate, and
the engine is the payload-vs-context authority. No layer invents a value.

### 4.2 Adapter validation order

The first failure is stable for tests:

1. `state.validate_against(&McsBinding { ... })` (format/version, schema, RNG, `wallTimeS`, binding).
2. `metadata.kind == SimulationKind::Kmc`; otherwise `Metadata { field: "kind" }`.
3. `Goals::for_job(job, mobile_count)` and the §3.5 goal checks.
4. The §3.4 phase/reason classification and the `Completed` consistency check.
5. `metadata.wallTimeS.ok_or(MissingWallTime)` (defensive; step 1 guarantees it).
6. Build `ResumeState` and `KmcResumeState`; `RngStateV1::from_bytes` is re-run and its failure is
   `StateError::RngState` (defensive; step 1 guarantees it).

### 4.3 Fail-closed cases

| Case | Rejection |
| --- | --- |
| unknown `format` or `formatVersion != 1` | `StateError::Format` / `UnsupportedVersion` (12) |
| unknown fields | ignored by the neutral reader; not a failure |
| metadata/lattice/particle/counter/tracker/histogram lengths | neutral reader (12) |
| non-finite energy/time/factor/charge/tracker value | neutral reader (12) |
| `wallTimeS` absent | `MissingWallTime` (12); never defaulted |
| `mobileMapping` duplicate/void/out-of-range/missing non-void | neutral reader `MobileMapping` (12) |
| histogram not exactly 1000 bins, `minEv >= maxEv` | neutral reader `Histogram` (12) |
| model signature / seed hash / job id / kind / lattice size / position count / particle count | adapter `Binding` (12) |
| MMC document for a KMC job | `Binding { field: "kind" }` (12) |
| MMC document for an MMC job | `Metadata { field: "kind" }` naming 17C (12) |
| `prerunGoal > totalGoal` | neutral reader `Metadata { field: "prerunGoal" }` (12) |
| `prerunGoal != job_pre_run` | adapter `Metadata { field: "prerunGoal" }` (12) |
| `Prerun` with `totalGoal != job_initial_total` | adapter `Metadata { field: "totalGoal" }` (12) |
| `Prerun` with `mcsCount > job_pre_run + max_overshoot` | adapter `Metadata { field: "mcsCount" }` (12) |
| `Run`/`Completed` with `totalGoal < job_initial_total` or `> job_initial_total + max_overshoot` | adapter `Metadata { field: "totalGoal" }` (12) |
| `abortReason` not in the phase vocabulary | adapter `Metadata { field: "abortReason" }` (12) |
| `Completed` with `mcsCount < totalGoal` | adapter `Metadata { field: "mcsCount" }` (12) |
| `jumpStatistics` duplicate/out-of-range slot if the reader one-cover is bypassed | adapter `Histogram` (12) |
| empty `jumpStatistics` | valid for `NoJumpLogging` and for zero global trackers; the adapter maps it to `Some(Vec::new())` and never rejects it; the engine rejects it as a length mismatch if jump logging is on and the context has global trackers |
| file name/phase mismatch | `PhaseFileMismatch` (12) |
| missing both files | `NoStateFile` (16) |
| corrupt/truncated MessagePack | `Decode` with path (12) |
| RNG magic/version/blob length | neutral `RngState` (13) before the adapter |

A permuted `jumpStatistics` array is **not** a failure: the adapter keys by `globalTrackerIndex`, so a
reader-valid `[1, 0]` document resumes with the correct per-tracker values. The 20/22 consequence is in §9.

### 4.4 Unknown fields and versions

- Unknown map keys are ignored by the neutral reader (forward compatibility).
- Unknown `format` and any `formatVersion != 1` are rejected before the full decode. `.mcs` is current-major only
  under ADR 0013; 18B adds no version.
- A missing optional member (`runner`, `particlePositions`, `energySamples`, a KMC-only field on MMC) keeps its
  documented absence meaning. `wallTimeS` is the one absence that fails closed.
- No new field is added to the document. If a future writer needs one, ADR 0013's addendum and a format decision
  apply; 18B does not pre-empt it.

### 4.5 The 18A S-1 correction

The 18A completion review records S-1: the 18A design requires KMC `prerunGoal <= totalGoal`, but
`McsState::validate_kmc` does not compare them. 18B adds:

```rust
if self.metadata.prerun_goal > self.metadata.total_goal {
    return Err(metadata_error("prerunGoal", "must not exceed totalGoal"));
}
```

at the start of `validate_kmc`, plus `kmc_prerun_goal_must_not_exceed_total_goal` in
`mocassin-state/tests/state_validation.rs`. Data contracts §4.5 gains one sentence naming the rule so the .NET and
Python readers can enforce the same tightening. Every writer already writes a valid ordering (the pre-run target is
included in the initial total), so no valid document is rejected.

### 4.6 No silent defaults

- `wallTimeS` is required; `None` is `MissingWallTime`, never zero.
- `K_auto` is derived by the spec-14 rule, not defaulted to `1` when `RawMax` is positive.
- A missing `jumpStatistics` key is rejected for KMC; an empty array is valid (both `NoJumpLogging` and zero global
  trackers) and maps to `Some(Vec::new())`, never to `None` or a default histogram.
- A missing `mobileMapping` is rejected; the live identity is never re-derived.
- A missing `prerunGoal`/`totalGoal` is a decode error; neither is inferred from the lattice.
- A histogram is never placed by wire position; it is keyed by `globalTrackerIndex`.
- `run.mcs` errors never fall back to `prerun.mcs`.
- A file-name/phase disagreement is an error, not a reinterpretation.
- A completed document is never accepted on its `abortReason` alone; the goal/count checks must pass.

## 5. Integration seam

### 5.1 Module layout and public interface

```text
src/rust/crates/mocassin-solver/src/state/
├── mod.rs          # exports the sinks and the source/adapter
├── map.rs          # existing snapshot -> McsState
├── file_sink.rs    # existing FileStateSink / MmcFileStateSink
├── source.rs       # FileStateSource, selection, LoadedResume, StateSourceError
└── resume.rs       # ResumeAdapter, ResumePayload, phase/goal/normalization/histogram mapping
```

`state/mod.rs` re-exports `FileStateSource`, `LoadedResume`, `ResumeAdapter`, `ResumePayload`, and
`StateSourceError`. `ResumeAdapter<'a>` borrows the `JobPackage`; `adapt_kmc(&self, state: &McsState)` is pure.
`FileStateSource` contains a `StateReader` and a directory; `load_kmc` is the only file-reading method.

### 5.2 Construction path without spec 19

```rust
let source = FileStateSource::new(job_directory);
let LoadedResume { path, resume, kmc } = source.load_kmc(&job)?;

let context_options = ContextOptions {
    resume: Some(resume),
    ..ContextOptions::default()
};
match SimulationContext::initialize(job, &context_options, None)? {
    InitOutcome::AlreadyCompleted { mcs, .. } => {
        // exit 18; the message must report `kmc.total_goal`, not the context's job-derived total
    }
    InitOutcome::Ready(mut context) => {
        let mut engine = KmcEngine::new(
            &mut context,
            KmcOptions {
                resume: Some(kmc),
                // the original run's trajectory-affecting options; see below
                frequency_precheck,
                jump_logging,
                jump_log_max_ev,
                ..KmcOptions::default()
            },
        )?;
        engine.run(&cancel, &mut progress, &mut state_sink, &clock)?;
    }
}
```

`path` is available for logging. The caller supplies its own `StateSink` for the resumed run (typically
`FileStateSink::new(job_directory)`); 18B does not construct it. `NoSaving`, `writeOutCount`, the clock, progress,
and cancellation stay with the caller/engine. If the caller only wants the decoded document, `StateReader` remains
public; the source adds no parallel decoder.

**Option reuse.** The `.mcs` does not store the run's engine options. The resumed engine must use the original
run's options: `frequency_precheck` (it changes the draw order), `jump_logging` (statistics and the engine's
histogram-presence check; the job's `NO_JUMP_LOGGING` flag forces it off), and `jump_log_max_ev` (the histogram
upper edge; a different value fails the engine's `histogram_step_matches` range check). Spec 19 derives them from
the same job/settings it used for the original run. The source cannot recover them from the document; the engine's
range check is the fail-closed authority for `jump_log_max_ev`. `a_resumed_run_rejects_a_different_jump_log_max_ev`
pins the mismatch.

**Exit-18 message.** The context's `InitOutcome::AlreadyCompleted.total_goal` is `Goals::for_job(...).total`, which
always includes `pre_run_mcsp × mobile_count`; with `USE_PRERUN` off but `pre_run_mcsp > 0`, the file's effective
total is `round_up_100(main)` and the two differ. The skip decision is `resume.phase == Completed`, not the number.
Spec 19 must report `LoadedResume.kmc.total_goal` in the exit-18 message and leave the context value unused; the
spec-14 alignment is a future context change, not 18B.

**Default versus explicit resume.** Spec 19 uses `select()` for the default "resume if present" path (a fresh run
when it returns `None`) and `load_kmc` for an explicit resume request, where `NoStateFile` is the fail-closed exit-16
answer. The two variants deliberately avoid a silent fallback.

### 5.3 Dependency direction and neutral reader reuse

- `mocassin-state` keeps no dependency on `mocassin-solver`; `mocassin-solver` already depends on
  `mocassin-state`. 18B adds no crate edge and no new external crate.
- The existing `mocassin-solver/tests/state_dependency_direction.rs` and
  `mocassin-state/tests/no_solver_dependency.rs` are the fast textual guards; a reverse edge would also be a Cargo
  cycle. 18B leaves both unchanged and runs them in the focused set.
- The neutral `McsState`, `StateReader`, and `McsBinding` are the reuse point for the future .NET/Python readers.
  Resume classification stays in the solver so `mocassin-state` never names an engine value. The .NET/Python
  readers can decode and validate the same document; they do not need the adapter to read it.

### 5.4 Security and the seed-sensitive blob

The `.mcs` contains the 64-byte `RngStateV1` blob, which carries the raw key by design. The source and adapter:

- never print, log, or include the blob in an error;
- drop the decoded `McsState` after building the resume values, retaining only the `RngStateV1` in `ResumeState`;
- report only the path, field, and a decoder/validator message;
- treat the state as seed-sensitive in tests and fixtures.

No shell, network, or package access is added. The source reads one path under the caller's directory.

## 6. Tests and focused commands

### 6.1 Named tests and evidence

**`src/rust/crates/mocassin-state/tests/state_validation.rs`** (one added test)

| Test | Evidence |
| --- | --- |
| `kmc_prerun_goal_must_not_exceed_total_goal` | A valid KMC document with `prerunGoal = 11`, `totalGoal = 10` -> `Metadata { field: "prerunGoal" }`; `prerunGoal <= totalGoal` validates. This closes the 18A S-1 gap and fails if the new check is removed. |

**`src/rust/crates/mocassin-solver/tests/resume_source.rs`**

Helpers: `TestDir`, `job()`, `run_to_completion` with `FileStateSink`, `interrupted_main(cancel_on)`,
`interrupted_prerun`, `interrupted_prerun_at_goal` (a `ProgressSink` that cancels when
`phase == Prerun && mcs >= goal`), and the existing `support` fixtures. The zero-tracker helper
`zero_global_tracker_job()` lives in `resume_continuation.rs`, which is its only user (N-7).

| Test | Evidence |
| --- | --- |
| `run_state_is_preferred_over_a_pre_run_state` | A completed pre-run+main run leaves both files; `select` -> `run.mcs`; `load_kmc` reports the run path and `Completed`; the pre-run file itself is `Prerun`. |
| `a_pre_run_only_directory_loads_the_pre_run_state` | Remove `run.mcs`; `select` -> `prerun.mcs`; `load_kmc` yields `Prerun` and the file's goals. |
| `a_missing_state_directory_reports_no_state` | Empty directory -> `select() == None`, `load_kmc` -> `NoStateFile`, exit 16. |
| `a_corrupt_run_state_is_rejected_without_falling_back_to_prerun` | Valid `prerun.mcs` plus `run.mcs = b"\xc1"`; `load_kmc` -> `Read { path: run.mcs, source: Decode }`, exit 12; no fallback. |
| `a_run_file_with_a_pre_run_phase_is_rejected` | A valid pre-run document copied to `run.mcs` -> `PhaseFileMismatch { expected: Run, found: Prerun }`; the reverse (a run document in `prerun.mcs`) is rejected too. |
| `adapter_maps_every_resume_state_field` | Decode a real completed state; `adapt_kmc`; compare every §3.2 field, including particles/counters/cycles/mcs/time, `K_fix`/`K_auto`/`RawMax`/`K_norm`, the RNG bytes, flags, and the ascending cross-check. |
| `adapter_maps_the_live_mobile_mapping_and_the_ascending_context_cross_check` | A real interrupted main state has a non-ascending live mapping; `payload.kmc.mobile_positions` equals the live vector, `payload.resume.mobile_positions` equals the ascending set, and constructing a context with the live vector as the cross-check returns `ResumeMismatch { what: "mobile mapping" }`. This fails if the two fields are swapped or the live order is re-derived. |
| `adapter_maps_cumulative_goals_wall_time_and_histograms` | A real interrupted main state: `prerun_goal`/`total_goal` equal the file/engine values, `wall_time_s` equals the write's cumulative value, and every histogram/accepted count equals the live collector, including the recomputed `inverse_step`; the returned vector is in ascending tracker-index order. |
| `histogram_entries_are_keyed_by_global_tracker_index` | **Major 1.** A real `populated_kmc` two-tracker state with distinct sentinel `acceptedCount`/bin values per tracker; swap the wire entries to `[1, 0]`, write the still-reader-valid document with `StateWriter`, `load_kmc`, and assert slot 0 carries the original index-0 sentinels and slot 1 the index-1 sentinels. A wire-order mapping returns `[222, 111]` and fails. |
| `adapter_keeps_empty_jump_statistics_as_an_empty_set` | **Major 2.** A `NO_JUMP_LOGGING` run writes `jumpStatistics: []`; the payload's `jump_statistics` is `Some(Vec::new())`, not `None`; the tracker arrays are present. A zero-global-tracker/jump-logging run is covered in `resume_continuation.rs`. |
| `adapter_classifies_every_writer_abort_reason` | **N-1.** Table over a real pre-run state with `prerun`/`timeLimit`/`rateLimit`/`cancelled`/`error` -> `Prerun`; a real run state with `running`/`timeLimit`/`rateLimit`/`cancelled`/`error` -> `Run`; a real completed state with `completed` -> `Completed`. Pins the positive §3.4 matrix. |
| `adapter_rejects_a_model_signature_mismatch` | A different 64-hex signature -> `Binding { field: "modelSignature" }`, exit 12. **Guard-removal test:** deleting `validate_against` makes the adapter return `Ok` and this test fail. |
| `adapter_rejects_a_seed_hash_mismatch` | `Binding { field: "seedHash" }`. |
| `adapter_rejects_a_job_id_mismatch` | `Binding { field: "jobId" }`. |
| `adapter_rejects_a_kind_mismatch` | A KMC job with an MMC document -> `Binding { field: "kind" }`. |
| `adapter_rejects_a_lattice_size_mismatch` | `Binding { field: "latticeSize" }`. |
| `adapter_rejects_a_position_count_mismatch` | `Binding { field: "positionCount" }`. |
| `adapter_rejects_a_particle_count_mismatch` | `Binding { field: "particleCount" }`. |
| `adapter_rejects_an_mmc_document_for_an_mmc_job` | A real MMC run's `run.mcs` and its MMC job -> `Metadata { field: "kind" }` naming 17C; exit 12. |
| `adapter_rejects_a_missing_wall_time` | A decoded document with `wall_time_s = None` -> `MissingWallTime`, exit 12. (The file-level reader guard is 18A's `missing_wall_time_is_rejected_fail_closed`.) |
| `adapter_rejects_a_false_completed_state` | A completed document with `mcsCount < totalGoal` -> `Metadata { field: "mcsCount" }`, exit 12. **Guard-removal test:** deleting the completion check makes this fail. |
| `adapter_rejects_a_job_goal_mismatch` | Wrong `prerunGoal`, a `totalGoal` below the job's initial total, or a `Prerun` `totalGoal` above the initial total -> `Metadata { field: "prerunGoal"/"totalGoal" }`, exit 12; a corrupt completed state cannot spoof `AlreadyCompleted`. |
| `adapter_rejects_a_total_goal_above_the_pre_run_overshoot_bound` | A run state with `totalGoal = job_initial_total + max_overshoot + 1` (or `u64::MAX`) -> `Metadata { field: "totalGoal" }`, exit 12; the upper bound prevents an absurd resumed target. |
| `adapter_accepts_a_disabled_pre_run_with_a_zero_goal` | `pre_run_mcsp > 0` with `USE_PRERUN` off: the engine writes `prerunGoal = 0` and `totalGoal = round_up_100(target_mcsp * mobile_count)`; the test asserts both written values and that the adapter accepts. A check using the ungated pre-run total or a wrong rounding rejects a valid state and fails. |
| `adapter_rejects_a_phase_reason_mismatch` | `run` + `prerun`, `prerun` + `completed`, and KMC + `equilibrium` -> `Metadata { field: "abortReason" }`. |
| `adapter_rejects_a_mobile_mapping_that_is_not_a_permutation` | Duplicate, void, out-of-range, or missing non-void -> `MobileMapping`. |
| `adapter_rejects_a_histogram_with_the_wrong_bin_count` | 999 and 1001 bins -> `Histogram`. |
| `adapter_rejects_a_bad_rng_blob_with_exit_13` | A wrong magic/version/length -> `RngState`, exit 13 through `Read`/`Rejected`. |
| `source_and_adapter_errors_map_to_the_documented_exit_codes` | A table over `NoStateFile` (16), `Probe` (16, N-9), `Read(Decode)` (12), `Read(Io)` (16), `Rejected(Binding)` (12), `Rejected(RngState)` (13), `PhaseFileMismatch` (12). |
| `errors_name_the_path_and_field_without_the_rng_blob` | `Read`/`Rejected`/`PhaseFileMismatch` display contains the path and the failing field; no 64-byte blob or raw seed appears. |

**`src/rust/crates/mocassin-solver/src/state/resume.rs` (unit tests, N-5)**

| Test | Evidence |
| --- | --- |
| `duplicate_and_out_of_range_histogram_slots_are_rejected` | Calls the production `map_jump_statistics` helper directly with two entries at index 0, then one entry at index 2 of a two-tracker document; both return `Histogram`. This exercises the adapter's own slot check, not only the reader one-cover. |
| `a_missing_histogram_slot_is_rejected` | A two-tracker document with only index 0 returns `Histogram`; the adapter's slot table is one-cover by construction. |
| `permuted_histogram_entries_are_keyed_by_index` | `[index 1, index 0]` maps to `[index 0, index 1]` with the right accepted counts. |
| `an_empty_histogram_array_maps_to_an_empty_vector` | Empty entries map to an empty vector, never `None`. |

**`src/rust/crates/mocassin-solver/tests/resume_continuation.rs`**

| Test | Evidence |
| --- | --- |
| `a_real_interrupted_run_resumes_from_run_mcs_and_continues_identically` | Interrupt a main run with `FileStateSink` and cancellation; load, initialize, construct the engine, and compare the restored counters/RNG/normalization/mobile identity/trackers/histograms to the interrupted engine (simulated time is restored exactly); run to completion and compare the final counters/RNG/time/trackers/histograms to an uninterrupted reference with the same seed. The final simulated time uses the existing `1e-12` absolute tolerance because `time_compensation` restarts at zero on resume (N-3). |
| `a_zero_global_tracker_job_resumes_with_empty_histograms` | **Major 2.** A real KMC run with `global_tracker_count = 0`, all `tracker_order` entries `0xFF`, all `global_tracker_mapping` entries `-1`, and default jump logging; cancel mid-main so `run.mcs` is a `Run` state with `jumpStatistics: []`. `load_kmc` -> `Some(Vec::new())`; `KmcEngine::new` accepts it and the run completes. An empty-to-`None` mapping fails the engine's `jump statistics length` check. |
| `a_resumed_run_restores_the_live_mobile_identity_and_trackers` | The interrupted live mapping is a non-ascending permutation; the file-derived `KmcResumeState` carries it, the engine's `ctx.mobile_positions()` equals it, the mobile tracker values remain attached to the live ids, and the `ResumeState` cross-check is the ascending set. |
| `a_real_pre_run_checkpoint_continues_through_the_reset_to_completion` | Interrupt during the pre-run; load; finish the pre-run, reset, and complete; compare the final counters/RNG/time/trackers/histograms to an uninterrupted reference (time with the same `1e-12` tolerance). |
| `a_real_pre_run_overshoot_is_added_once` | Cancel at the pre-run chunk where `mcs` first reaches/exceeds `prerunGoal`; the file has `mcs >= prerunGoal` and `totalGoal == initial_total`; resume; assert `summary.goals.total == initial_total + overshoot`, completion above it by at most one block, per-particle counters reset, and the final `run.mcs` carries the cumulative `mcsCount` and `totalGoal`. |
| `a_completed_run_state_is_already_completed` | A real completed `run.mcs`; `load_kmc` reports `Completed`; `SimulationContext::initialize` returns `InitOutcome::AlreadyCompleted` with the file's `mcs`; the `run.mcs` bytes are unchanged and no new state is written. |
| `a_resumed_run_uses_the_cumulative_wall_clock_base` | Advance the clock during the interrupted run; the file's `wallTimeS` is the cumulative base; the resumed run's final `summary.wall_time_s` and final write use that base. This is the 18B file-level counterpart of spec 16's direct-resume clock test. |
| `a_resumed_run_rejects_a_different_jump_log_max_ev` | **N-2.** Resume a state whose histograms have `maxEv = 5.0` while passing `KmcOptions { jump_log_max_ev: 10.0 }` -> `KmcError::Context(ResumeMismatch { what: "jump statistics range" })`; the engine's range check is the fail-closed authority for the option the `.mcs` does not store. |

The source/adapter tests are synthetic only where a document mutation is the subject (binding, phase, histogram,
RNG); every acceptance path (completion, pre-run, overshoot, mid-run continuation) uses a real engine write and the
real neutral reader.

### 6.2 Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-state --test state_validation
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test resume_source
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test resume_continuation
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_dependency_direction
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_resume
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_write_kmc
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-state --lib
cargo fmt --manifest-path src/rust/Cargo.toml -p mocassin-state -- --check
cargo fmt --manifest-path src/rust/Cargo.toml -p mocassin-solver -- --check
cargo clippy --manifest-path src/rust/Cargo.toml -p mocassin-state --all-targets -- -D warnings
cargo clippy --manifest-path src/rust/Cargo.toml -p mocassin-solver --all-targets -- -D warnings
./tools/verify.sh docs --require
```

At the final implementation freeze: merge current `main`, run `./tools/verify.sh all --require` exactly once, then
freeze the completion commit. This design phase runs only `./tools/verify.sh docs --require`.

### 6.3 Guard-removal evidence

The completion reviewer can patch a copy and observe:

- delete `state.validate_against(...)` from `adapt_kmc` -> `adapter_rejects_a_model_signature_mismatch` returns
  `Ok` and fails;
- delete the `Completed` -> `mcsCount >= totalGoal` check -> `adapter_rejects_a_false_completed_state` returns
  `Ok` and fails;
- delete the file-name/phase comparison -> `a_run_file_with_a_pre_run_phase_is_rejected` returns a payload and
  fails;
- delete the neutral `prerunGoal > totalGoal` check -> `kmc_prerun_goal_must_not_exceed_total_goal` validates and
  fails;
- map `jumpStatistics` by wire position instead of by `globalTrackerIndex` -> `histogram_entries_are_keyed_by_global_tracker_index`
  returns `[222, 111]` and fails;
- map an empty `jumpStatistics` array to `None` -> `adapter_keeps_empty_jump_statistics_as_an_empty_set` and
  `a_zero_global_tracker_job_resumes_with_empty_histograms` fail (the latter at the engine's length check);
- remove the `totalGoal` upper bound -> `adapter_rejects_a_total_goal_above_the_pre_run_overshoot_bound` accepts
  and fails;
- swap the two mobile mappings -> `adapter_maps_the_live_mobile_mapping_and_the_ascending_context_cross_check`
  fails (the context rejects the live vector as the cross-check) and the real continuation fails.

These are production paths, not test helpers: the reader/writer validation and the adapter are the only paths a
caller crosses.

### 6.4 Existing suites and regressions

`kmc_resume`, `kmc_run`, `kmc_run_writes`, `state_write_kmc`, `state_write_mmc`, `context_resume`,
`state_dependency_direction`, and the existing `mocassin-state` suites must pass; the existing tests are not
weakened, and 18B adds one `state_validation` test. The direct Step 16 resume tests are not weakened; 18B adds the
file-level round-trip on top. The `kmc_allocation` known flake is not part of the focused set.

### 6.5 What remains unproven

- No fuzz target (spec 29); the targeted corrupt/truncated/version tests are the 18B evidence.
- No cross-language parse (spec 20/22); the neutral fixture remains the future input.
- No process exit code, signal, or CLI wiring (spec 19); the library's `exit_code()` values are tested, not a
  process.
- No derived statistics or statistics output (18C).
- No MMC resume (17C).

## 7. Non-goals

- No 17C MMC resume, `MmcResumeState`, or MMC source method.
- No 18C derived transport statistics, statistics dump, MSD/diffusion/conductivity/mobility/Haven evaluation, or
  `.msr` integration.
- No spec 19 CLI/HPC run path, job-folder layout, `--resume`/`--no-state`, signals, logging, `solver.json`, or
  process-level exit mapping.
- No .NET `McsReader`, Python `read_mcs`, cross-language parse claim, or fixture/manifest change.
- No fuzz target.
- No `.mcs` checksum or `.msr` hash computation.
- No `.mcs` schema, field, version, writer, or wire change.
- No engine, cycle, context, compiler, `.msl`, or `.msr` change beyond the state-crate S-1 check.
- No new external crate or dependency edge; no parallel decoder; no speculative source trait.

## 8. Risks and mitigations

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Field mapping drifts between `McsState`, `ResumeState`, and `KmcResumeState` | 18B builder | §3.2/§3.3 tables, the "not mapped" table, a compile-time field-by-field builder, `adapter_maps_every_resume_state_field`, and the real continuation test. |
| Per-tracker histograms/accepted counts are mislabelled by wire order | 18B builder | Key by `globalTrackerIndex`, never by array position; `histogram_entries_are_keyed_by_global_tracker_index` writes a swapped `[1,0]` file and asserts the index-keyed result; the 20/22 consequence is documented in §9. |
| A valid zero-global-tracker or `NoJumpLogging` state cannot resume | 18B builder | Empty `jumpStatistics` maps to `Some(Vec::new())`; the `NO_JUMP_LOGGING` test and the real zero-tracker resume test; the engine's length check stays the authority for wrong lengths. |
| Live mobile identity is replaced by an ascending re-derivation | 18B builder | Live mapping only in `KmcResumeState`; ascending set only in `ResumeState`; the split test and the real continuation; the engine's permutation check remains. |
| Cumulative goals or the pre-run overshoot are double-counted | 18B builder; 16 owner | Goals passed verbatim, the gate-aware job pre-check and one-chunk upper bound, the real overshoot test, and the final `run.mcs` cumulative assertions; the engine remains authoritative. |
| A corrupt "completed" state yields a false `AlreadyCompleted` | 18B builder | `mcsCount >= totalGoal`, `Completed` job-goal identity, the false-completed guard-removal test, and the real completed test. |
| Job-goal duplication drifts from `KmcGoals` | 18B builder | The gate-aware `Goals::for_job` + `round_up_100(main)` rule, the disabled-pre-run test asserting the written total, and real-run acceptance of the engine's written goals; a drift fails a test, not a run. |
| A corrupt `totalGoal` becomes an absurd run target | 18B builder | The one-chunk `max_overshoot` upper bound and `adapter_rejects_a_total_goal_above_the_pre_run_overshoot_bound`; every real writer output satisfies it. |
| The resumed engine uses different options than the original run | 18B builder; spec 19 | §5.2 names `frequency_precheck`, `jump_logging`, and `jump_log_max_ev`; `a_resumed_run_rejects_a_different_jump_log_max_ev` pins the engine's range check; spec 19 derives them from the same job/settings. |
| Version or compatibility drift (v1 only) | 18B builder; 20/22 | The neutral reader rejects unknown format/version, the adapter adds no field, unknown fields stay ignored, and the change stays inside v1. |
| Corrupt/truncated/oversized state | 18B builder; 29 | Reader decode/validation, the 4 GiB input cap, path context, the corruption test, and the documented fuzzing residual. |
| The S-1 tightening rejects an old valid state | 18B builder | Every writer writes `prerunGoal <= totalGoal`; the 18A design already required it; the new test covers both orderings. |
| Seed-sensitive RNG blob leaks through an error or log | 18B builder | The adapter never formats the blob; errors carry path/field only; the document is dropped after adaptation; the error test asserts absence. |
| `InitOutcome::AlreadyCompleted.total_goal` differs from the file's effective total for a disabled pre-run | pre-existing context; spec 19 | The adapter classifies with the engine-derived initial total; §5.2 makes `LoadedResume.kmc.total_goal` the hard exit-18 message source. The context value is job-derived and is not used for the skip decision. |
| No process wiring means the source is unused until spec 19 | 18B builder; spec 19 | The library-only construction path in §5.2 is the contract; 19 constructs the same types, uses `select`/`load_kmc` for the two resume modes, and maps the `exit_code()` values; the real tests exercise the exact path. |
| MMC documents are silently treated as KMC | 18B builder | Binding + kind checks; the MMC-job test asserts the 17C error; the source is `load_kmc` only. |

## 9. Normative pages and documentation

- `dev/docs/specifications/README.md`: 18B implemented; 18C, 17C, spec 19, 20/22, and 29 remain.
- `AGENTS.md` and `README.md`: the current-state paragraph and status table move 18B from "next" to "implemented"
  and leave 18C/17C/19/20/22/29 pending.
- `dev/docs/specifications/data-contracts.md` §4.5: one added bullet, "for KMC, `prerunGoal <= totalGoal`", for the
  S-1 tightening (D-15), and rule 8 now names the zero-global-tracker empty `jumpStatistics` case (N-8). No schema
  or wire change.
- `dev/docs/specifications/data-contracts.md` §4.4/§4.5: one clarification that `jumpStatistics.globalTrackerIndex`
  identifies the entry, the writer emits ascending order, and readers must key by the field rather than array
  position. The 20/22 consequence: the .NET/Python readers and their canonical summaries must key by
  `globalTrackerIndex`; a summary that labels histograms by wire position would reproduce Major 1 in the other
  languages. The wire schema does not change.
- `dev/docs/development/code-structure.md`: `state/source.rs`, `state/resume.rs`, and the two new test binaries.
- `dev/docs/development/solver-architecture.md`: the read path and the source/adapter responsibility.
- `src/rust/crates/mocassin-solver/src/lib.rs`, `state/mod.rs`, `kmc/mod.rs`, `kmc/resume.rs`, and
  `context/resume.rs`: status docs change from "resume readers remain 18B" to the implemented source/adapter.
- `src/rust/crates/mocassin-state/README.md` and `src/lib.rs`: note the KMC goal-ordering check if the current
  text enumerates reader validation rules.
- No `tests/contracts/**` change: 18B adds no fixture and no manifest/descriptor entry. The neutral
  `state-v1.mcs` remains the 20/22 input.
- If the implementation finds a genuine schema ambiguity, it stops and reports it rather than editing a normative
  page silently.

## 10. Verification questions answered

1. **Does the adapter map every field, and is the live identity preserved?** §3.2/§3.3 map every
   `ResumeState`/`KmcResumeState` field; §3.6 and the split test keep the live mapping out of the context
   cross-check and the ascending set out of the engine payload. Histograms are keyed by `globalTrackerIndex`, not
   array position, and an empty set stays `Some([])`. The "not mapped" table makes the exclusions deliberate.
2. **Is the completion decision sound?** `Completed` requires the writer's reason, `mcsCount >= totalGoal`, and the
   job-derived goal identity within the one-chunk overshoot bound; a `Run` checkpoint at the total still goes through
   the engine's validated path (§3.4/§3.5, §4.3).
3. **Are failures fail-closed with the right exit codes?** The layered table and §3.9 cover missing files,
   decode/version/schema/binding, goals/phase/completion, RNG, and path/phase mismatch. No mismatch falls back to
   another file or a default.
4. **Is this one reviewable change?** It is the read half of the 18A write half: the source, the pure adapter, the
   real write→read→resume continuation, the S-1 tightening, and the status docs. 17C/18C/19/20/22/29 do not change
   these bytes.
5. **Is the evidence real-run and guard-removal sensitive?** Completion, pre-run, overshoot, the zero-tracker
   resume, and mid-run continuation use real `FileStateSink` files and the neutral reader; the named guard-removal
   tests fail if `validate_against`, the completion check, the name/phase check, the goal-ordering check, the
   histogram keying, the empty-`Some` rule, the `totalGoal` bound, or the mapping split is removed.

## 11. Freeze checklist

- [x] Design note only; no production code, test, fixture, or status-page edit.
- [x] Scope, deferred list, mapping, validation, exit codes, integration, tests, non-goals, and risks are explicit.
- [x] Every `ResumeState`/`KmcResumeState` field and every deliberately unmapped field is named.
- [x] The 18A S-1 correction is bounded and tested.
- [x] The round-1 Majors (histogram order, empty `jumpStatistics`) and Minor 1–2/Notes N-1–N-4 are resolved (§12).
- [x] Focused commands and the single final `all --require` step are named.
- [x] `./tools/verify.sh docs --require` passes on this note.
- [ ] Commit the design note at a new 40-hex commit; stop before implementation.
- [ ] Delete this note before the merge after implementation and completion review.

## 12. Round-1 design-review resolution map

The round-1 review at `23cf985` returned `changes-required` for Major 1–2. This revision resolves them and the
non-blocking findings; no finding is deferred.

| Finding | Resolution |
| --- | --- |
| **Major 1** — `jumpStatistics` mapped in wire order; a reader-valid `[1,0]` document silently mislabels histograms and `acceptedCount` | D-12, §3.3, §3.7: the adapter keys by `globalTrackerIndex`, fills one slot per declared global tracker, returns ascending order, and fails closed on a duplicate/out-of-range slot even if the reader's one-cover is bypassed. `histogram_entries_are_keyed_by_global_tracker_index` writes a real two-tracker state with per-tracker sentinels, swaps the wire entries to `[1,0]`, and asserts the index-keyed values; a wire-order mapping returns `[222,111]` and fails. `data-contracts.md` §4.4/§4.5 gains the identity/order clarification and §9 records the 20/22 keying consequence. |
| **Major 2** — empty `jumpStatistics` mapped to `None`; a jump-logging KMC job with zero global trackers writes a valid state that cannot resume, and "empty means `NoJumpLogging`" is false | D-12, §3.7, §4.6: empty maps to `Some(Vec::new())` unconditionally; the engine ignores it under `NoJumpLogging` and accepts it at zero global trackers, while a wrong-length non-empty set still fails. `adapter_keeps_empty_jump_statistics_as_an_empty_set` covers `NoJumpLogging`; `a_zero_global_tracker_job_resumes_with_empty_histograms` covers the writer's zero-tracker class through a real interrupted run and `KmcEngine::new`. |
| **Minor 1** — §4.3 promised rejection of a `totalGoal` "above the job value" but §3.5 only checked `>=` | D-9, §3.5, §4.3: the rule is now exact: `Prerun` equals `job_initial_total`; `Run`/`Completed` lie in `[job_initial_total, job_initial_total + max_overshoot]`, where `max_overshoot` is the one-chunk pre-run bound. `adapter_rejects_a_total_goal_above_the_pre_run_overshoot_bound` pins the upper bound; §4.3 no longer says "below/above the job value". |
| **Minor 2** — §3.6 said the context proves the set "against the job" | §3.6 now says the context compares against its derivation from `ResumeState.particles` (the resumed particle array), not the job's initial lattice. |
| **N-1** — no positive abort-reason matrix test | `adapter_classifies_every_writer_abort_reason` exercises the full §3.4 positive matrix from real pre-run, run, and completed states. |
| **N-2** — §5.2 did not state the `KmcOptions` reuse and `jump_log_max_ev` contract | §5.2 adds the option-reuse paragraph (`frequency_precheck`, `jump_logging`, `jump_log_max_ev`) and `a_resumed_run_rejects_a_different_jump_log_max_ev` pins the engine's fail-closed range check. |
| **N-3** — simulated-time comparison should use `1e-12` | The core continuation test row now uses the existing `1e-12` absolute tolerance for the final simulated time and states that the restored `ctx.time_s` is exact while `time_compensation` restarts at zero. |
| **N-4** — §6.4 said the `mocassin-state` suites are "unchanged" while 18B adds a test | §6.4 now says the existing suites are not weakened and 18B adds one `state_validation` test. |
| **Review §4.2** — a too-small rounding drift would pass the `Run` `>=` check | `adapter_accepts_a_disabled_pre_run_with_a_zero_goal` asserts the written `totalGoal == round_up_100(target_mcsp * mobile_count)` and that the adapter accepts; the engine's written goal is the oracle. |
| **Review §4.4** — disabled-pre-run `AlreadyCompleted.total_goal` residual | §5.2 makes `LoadedResume.kmc.total_goal` the hard exit-18 message source and leaves the context value unused; §8 records it as pre-existing and not worsened. |
| **Review §4.5** — `select` versus `load_kmc` split | §5.2 states spec 19 uses `select()` for "resume if present" and `load_kmc`/`NoStateFile` for an explicit resume request; no silent fallback. |
| **N-5** — no named duplicate/out-of-range slot test | `state/resume.rs` unit tests call the production `map_jump_statistics` directly for duplicate, out-of-range, and gap slots, so the adapter's own check is exercised without relying on the reader one-cover. |
| **N-6** — unbounded pre-run `mcsCount` | The adapter bounds a `Prerun` `mcsCount` by `prerunGoal + max_overshoot`; `adapter_rejects_a_prerun_mcs_above_the_chunk_bound` covers it. The `Run`/`Completed` `mcsCount` trust is recorded as the `.msr`/consumer integrity residual in §3.5. |
| **N-7** — helper location wording | `zero_global_tracker_job()` is placed in `resume_continuation.rs`, its only user; the §6.1 helper list is corrected. |
| **N-8** — zero-global-tracker empty case in data contracts | `data-contracts.md` §4.5 rule 8 now names both `noJumpLogging` and zero global trackers; an empty array is not a sentinel. |
| **N-9** — `Probe` missing from the error-mapping test | The exit-code table includes `Probe` (16). |
