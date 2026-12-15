# Design 17C — MMC resume on the `.mcs` v1 document

Status: **design-review, revised and re-frozen before implementation.** This is a design-only change for
`change/17c-mmc-resume`, based on `main` at `4a63cbc72b3c5209ae983c3ae8c8882773be00a3`. The first freeze
`7481eef75e50ff69ceb4d53aca75bed67a347103` was reviewed `changes-required` for F1–F5; this revision resolves them
(§8 is the point-by-point map) and remains design-only: it adds no production code, test, fixture, or documentation
beyond this note. The change declares the `design-review` extra; the working design review is
`.tmp/reviews/17c-mmc-resume-design.md`; no committed review record is created; this note is deleted before the
merge.

Normative references: [AGENTS.md](../../../AGENTS.md); the process pages
[README](../process/README.md), [workflow](../process/workflow.md), [reviews](../process/reviews.md),
[discovery](../process/discovery.md), [codebase-design](../process/codebase-design.md),
[tdd](../process/tdd.md), and [gates](../process/gates.md);
[spec 17](../specifications/spec-17-mmc-engine.md) (17A/17B implemented, 17C boundary, resume/state acceptance,
interfaces, test strategy, dependencies); [spec 18](../specifications/spec-18-tracking-statistics-and-state-writer.md)
(18A/18B implemented, `.mcs` shape, reader/resume boundary);
[data-contracts §4](../specifications/data-contracts.md) (the `.mcs` schema and validation);
[ADR 0013](../adr/0013-format-compatibility-and-api-versioning.md) (current-major `.mcs`, additive members,
fail-closed absence); [spec 14](../specifications/spec-14-simulation-context-initialization.md) (`ResumeState`,
`ContextOptions::resume`, `ContextOrigin`); [spec 16](../specifications/spec-16-kmc-engine.md) (`KmcResumeState`,
resume validation/restore, completion, cumulative wall-clock pattern); and
[spec 19](../specifications/spec-19-solver-cli-hpc-and-extensions.md) (19A CLI boundary: MMC runs rejected,
MMC CLI wiring is 19D). The 18A and 18B design notes and the 19A design note are read from branch history; their
notes are deleted in the merged tree.

## 1. Change boundary

### 1.1 Current tree facts

- `mocassin-state` owns the neutral v1 `.mcs` document, `StateReader`, `StateWriter`, semantic validation,
  `McsBinding`, and the atomic writer. It never names the solver, `ResumeState`, `KmcResumeState`, or an engine.
  `McsState::validate_mmc` already enforces the MMC shape: `metadata.phase == "run"`, zero tracker counts, absent or
  empty KMC-only fields, zero `prerunGoal`/`totalGoal`/`simulatedTimeS`/`rawMaxJumpProbability`, unit
  normalization, and validated `energySamples`. It requires `wallTimeS` and validates the RNG algorithm/blob.
- `mocassin-solver::state::MmcFileStateSink` already writes every field MMC resume needs: the lattice, the
  per-particle counters, `cycleCount`, `mcsCount`, `targetMcsp`, `latticeEnergyEv`, `wallTimeS`, `rngState`,
  `abortReason`, `energySamples`, and the binding metadata. It writes no KMC-only field and cannot be changed by a
  resume.
- `mocassin-solver::context` already accepts a generic `ResumeState` for an MMC job: it validates the binding,
  restores the resumed particles/counters/cycles/MCS/RNG/flags, recomputes the energy runtime from the resumed
  lattice, sets `time_s = 0`, gives MMC unit normalization, and records `ContextOrigin::Resumed`.
  `ResumePhase::Completed` returns `InitOutcome::AlreadyCompleted` before building the runtime. `Goals::for_job`
  returns the zeroed goals for an MMC job, so the context's `AlreadyCompleted.total_goal` is `0` for MMC.
- `ResumeState.mobile_positions` is an optional **KMC** cross-check. When `Some`, `context/resume.rs` first
  compares it with the ascending non-void environment set derived from the resumed particles, and
  `context/build.rs` then compares it with `trackers.mobile_positions`. For MMC, `TrackerIndex::build` returns the
  default empty index and the invariant sweep enforces that emptiness, so a non-empty `Some` fails with
  `ResumeMismatch { what: "mobile mapping" }`. The existing MMC resume test therefore passes `None`
  (`tests/context_resume.rs`); MMC resume must do the same.
- `mocassin-solver::mmc` implements 17A/17B: `MmcEngine::new` currently rejects a resumed MMC context with
  `ContextError::InvalidInput { what: "MMC resume", ... }` (exit 12); `MmcOptions` is `Copy` and has only
  `max_energy_samples`, `max_break_window_mcs`, and `zero_energy_floor_ev`; `run` measures wall time from the
  invocation start with no cumulative base; `MmcStatistics::new` starts counters and samples at zero and plans
  one-shot capacity; `BreakCheck` is constructed fresh.
- `mocassin-solver::state::ResumeAdapter::adapt_kmc` rejects an MMC document with a metadata `kind` error naming
  17C. `FileStateSource` has only `load_kmc`; `select()` probes `run.mcs` then `prerun.mcs` for KMC.
- `mocassin-cli` (19A) rejects an MMC job with exit 10; `--dry-run` and `--validate-only` accept it without an
  MMC resume state. 19D owns the CLI MMC run/resume/MMCFE path.

### 1.2 In scope (17C)

- **MMC resume payload:** a solver-side `mmc::resume` module with `MmcResumeState`, `MmcResumePhase`, and the
  shared MMC goals/counter/lattice-count validation helpers. `MmcOptions` gains `resume: Option<MmcResumeState>` with the same
  origin/payload presence rule as `KmcOptions`; `MmcOptions` loses `Copy` (it remains `Clone, Debug, PartialEq`),
  and all in-tree callers are updated.
- **Reader/adapter:** `FileStateSource::load_mmc`, `LoadedMmcResume`, `ResumeAdapter::adapt_mmc`, and
  `MmcResumePayload`; `StateSourceError` gains the MMC-only missing-file outcome; `adapt_kmc`'s MMC rejection
  message is updated without changing its behavior. `mocassin-state` stays solver-free and gains only the
  energy-sample strictly-increasing validation tightening described in §1.3.
- **Context/engine restore:** `MmcEngine::new` accepts the resume payload exactly when the context origin is
  `Resumed`, validates the payload (including the resumed-lattice particle counts) before mutating state, restores
  the cumulative wall-time base and the statistics/sample state, rebuilds the MMC selection pool and rule index
  from the resumed lattice, and constructs a fresh empty break check. The MMC `ResumeState.mobile_positions` is
  `None`. `run` recognizes completed, equilibrium-terminal, and in-progress resumed states, continues with
  cumulative wall time and restored targets, and writes the same v1 state document.
- **Statistics/sample restore:** `MmcStatistics` restores aggregate attempt/acceptance counters from the
  per-particle counters, restores stored energy samples, replans a bounded capacity for future samples, derives
  the next periodic sample target as the next interval multiple strictly above the checkpoint MCS (accepting a
  valid 17B `error` checkpoint whose sample boundary was crossed without a sample), and seeds the accepted-delta
  accumulator from the checkpoint when a prior sample exists.
- **Tests and documentation:** the 17C acceptance evidence in §6 and the status/architecture documentation edits
  listed in §1.5.

### 1.3 No `.mcs` schema or wire change; one validation tightening

No `.mcs` field, type, order, required/optional status, format version, or canonical signature changes. Resume
consumes the existing v1 MMC document exactly as 18A writes it. `energySamples`, `wallTimeS`, `rngState`,
`cycleCount`, `mcsCount`, `targetMcsp`, `abortReason`, `lattice`, and `counters` already contain every persisted
resume input. Therefore:

- the data contract §4 schema and type table do not change;
- `mocassin-state` adds no field, no dependency, and no solver name. It gains exactly one semantic validation
  tightening in `validate_energy_samples`: consecutive `energySamples` entries must have **strictly increasing**
  `mcs` values (a first sample at `mcs = 0` is valid; `[0, 0]`, `[5, 5]`, and decreasing sequences are rejected
  with `Metadata { field: "energySamples" }`). The 17B writer already guarantees this (`maybe_sample` advances
  strictly and `finish_sample` suppresses a duplicate at the same MCS); the current neutral check only rejects
  decreasing values and accepts duplicates. Data contracts §4.5 gains the sentence, and
  `state_validation.rs` gains the matching test. KMC's 18A writer emits an empty array, so no KMC document is
  affected;
- `MmcFileStateSink` and `state::map::mmc_state` do not change their mapping or field order;
- the remaining data-contract edits are (a) the strict `energySamples` validation sentence and (b) an
  ownership/status clarification for the CLI sentence that currently says MMC validation is without an MMC resume
  state (17C/19D): the library resume exists after 17C, while the 19A CLI still does not adapt it until 19D.

### 1.4 Deferred, with the slices that own them

| Deferred slice | What it still owns |
| --- | --- |
| **18C derived transport statistics and output** | Single-particle MSD/diffusion, per-species/total conductivity, Nernst–Einstein/Haven, the full statistics dump extension, and the "no NaN/infinity" output acceptance. 17C restores the 17B statistics values only. |
| **19B batch/HPC** | `batch`, worker pools, `--parallel`, failure policy, SLURM/PBS/MPI wrappers. |
| **19C extensions and MMCFE** | Extension ABI/loading and MMCFE annealing/log/resume (`mmcfe.db`). |
| **19D CLI MMC run/resume** | Wiring `load_mmc`/`adapt_mmc`/`MmcFileStateSink` into `mocassin-sim`, prefixed MMC state writing, `--validate-only` with an MMC resume, MMC `solver.json`/exit mapping, and removing the 19A MMC run exit 10. 17C is library-only; the CLI behavior does not change. |
| **25C simulations editor** | Simulation editing and run UI. |
| **spec 20 / 22 readers and evaluation** | .NET `McsReader`, Python `read_mcs`, evaluation of MMC state files, and cross-language parsing of the existing MMC fixture. |
| **spec 29 fuzzing** | Adversarial decoder fuzz targets; 17C keeps targeted corruption/mismatch tests. |
| **Collector and `.msr`** | `run_state_sha256` and `.msr` integration. |
| **Break-check persistence** | Persisting the break-check ring/window/equilibrium/warning state in `.mcs`; 17C documents restart semantics and makes no schema change. |
| **Package/compiler/energy** | No `.msl`, model, energy, selection, or physics change. |

### 1.5 Planned implementation paths and documentation edits

- Solver source: new `src/rust/crates/mocassin-solver/src/mmc/resume.rs`; edits to
  `mmc/{engine,run,statistics,outcome,mod}.rs`; edits to `state/{resume,source,mod}.rs`. State source:
  one tightening in `src/rust/crates/mocassin-state/src/validate.rs` (`validate_energy_samples` requires
  strictly increasing consecutive sample MCS values, first sample 0 allowed).
- Tests: new `tests/mmc_resume_source.rs` and `tests/mmc_resume_continuation.rs`; edits to
  `tests/mmc_cycle.rs` (replace the old rejection assertion with the presence-pairing tests),
  `tests/mmc_allocation.rs`, `tests/resume_source.rs` (MMC rejection message/path),
  `mocassin-state/tests/state_validation.rs` (strict sample MCS validation), and any focused
  `mmc_statistics` unit tests.
- Documentation: update
  [spec 17](../specifications/spec-17-mmc-engine.md) status/interfaces/acceptance/test strategy/dependencies
  (including the exact MMC determinism guarantee: deterministic from the restored state, not
  uninterrupted-equivalent because pool member order is not persisted),
  [spec 18](../specifications/spec-18-tracking-statistics-and-state-writer.md) status and resume ownership,
  reconciling the "continues identically" resume acceptance sentence as the KMC contract while MMC uses the
  spec-17 guarantee,
  [spec 19](../specifications/spec-19-solver-cli-hpc-and-extensions.md) status (17C library resume implemented,
  19D CLI still deferred), [data-contracts](../specifications/data-contracts.md) strict `energySamples` validation
  sentence and CLI ownership clarification, [AGENTS.md](../../../AGENTS.md) current-state paragraph,
  [solver-architecture](../development/solver-architecture.md), and
  [code-structure](../development/code-structure.md). No published `docs/` page changes because the change is
  library-only.
- No dependency changes, no `Cargo.toml` changes, no context source or `context/pools.rs` change, no CLI source or
  CLI test change, no `.mcs` fixture or golden summary change, no `.NET` or Python change.

### 1.6 Why one reviewable change

The adapter has no useful evidence without the engine restore, and the engine restore has no useful evidence
without the real `MmcFileStateSink` -> `StateReader` -> `FileStateSource` path. The three pieces share one
`MmcResumeState` value and one classification table, and one continuation test exercises all of them. The
document, writer, CLI, context, shared selection pool, and KMC engine remain untouched except the one neutral
energy-sample validation tightening; the change is one vertical slice with one seam (`MmcOptions::resume`) and
one file reader (`load_mmc`).

## 2. Settled decisions

| # | Decision |
| --- | --- |
| D-1 | **No wire change; one validation tightening.** The existing v1 MMC document is the complete persistence contract; 17C adds no field, no version, and no schema/type/order change. The neutral `validate_energy_samples` check is tightened so consecutive sample `mcs` values are strictly increasing (first sample may be 0), matching the 17B writer; KMC documents are unaffected. |
| D-2 | **Separate resume payload; no MMC mobile mapping.** `mmc::MmcResumeState` carries what the generic context `ResumeState` does not: terminal/in-progress phase, derived `MmcGoals`, cumulative wall-time base, and restored energy samples. The context still receives the generic `ResumeState` (particles, counters, cycles/MCS, RNG, flags, binding), but MMC sets `ResumeState.mobile_positions = None`: MMC has no tracker index space, and a non-empty `Some` fails the context's compare with the empty MMC `TrackerIndex.mobile_positions`. |
| D-3 | **Three MMC phases, mapped onto the existing context phases.** `MmcResumePhase::{Run, Completed, Equilibrium}`. `Completed` maps to `context::ResumePhase::Completed` so the context returns `AlreadyCompleted`; `Run` and `Equilibrium` map to `ResumePhase::Run` because the context has no equilibrium phase and the engine owns the distinct exit-0 equilibrium outcome. |
| D-4 | **Phase classification is closed.** A run-phase MMC document with `abortReason` in `running`, `timeLimit`, `rateLimit`, `cancelled`, or `error` is `Run`; `completed` is `Completed`; `equilibrium` is `Equilibrium`; `prerun` and any other value are rejected (exit 12). `completed` requires `mcsCount >= target_mcs`; `equilibrium` requires `mcsCount < target_mcs` and an enabled job break check. |
| D-5 | **MMC goals are derived, not persisted.** `metadata.targetMcsp` must equal `job.settings.target_mcsp`; the shared pure `MmcGoals::for_mmc(target_mcsp, mobile_count)` computes `target_mcs`, `cycles_per_block`, and the payload's `MmcGoals`; the adapter validates completion against it and the engine validates the payload goals against its recomputation. |
| D-6 | **MMC counters are consistency-checked.** `skip`, `startUnstable`, and `endUnstable` must be zero; `sum(success) == mcsCount`; `sum(success + rejected + blocked) == cycleCount` with checked arithmetic. The adapter and engine share one validator; a violation is exit 12. |
| D-7 | **Presence pairing matches KMC.** `MmcEngine::new` requires `MmcOptions::resume` exactly when `ctx.origin == ContextOrigin::Resumed`; either mismatch is `ContextError::ResumeMismatch { what: "resume presence" }` (exit 12). The old unconditional `"MMC resume"` rejection is removed. |
| D-8 | **The complete payload is validated before mutation.** `MmcEngine::new` validates phase/goals/wall time/counters/samples/capacity before restoring statistics or installing the wall-time base. |
| D-9 | **Wall time is cumulative.** `metadata.wallTimeS` is the cumulative base in `MmcResumeState`; `run` uses `base + invocation_elapsed` for progress, ETA, cumulative MCS/cycle rates, time-limit/rate-limit checks, the summary, and every state write, matching spec 16's resume pattern. |
| D-10 | **Break check restarts empty.** The `.mcs` does not store the ring, fill/next indices, interval counter, equilibrium flag, or guard-warning state. On resume the engine builds a new empty `BreakCheck` from the job/options; only a stored `abortReason = equilibrium` is terminal. Guard warnings are per invocation. |
| D-11 | **Statistics aggregates are recomputed from stored counters.** Attempts/acceptance/rejection/blocking totals are restored from the context counters, not stored separately; `acceptance_rate` therefore covers the whole run. |
| D-12 | **Energy samples are restored verbatim and the schedule continues from the checkpoint MCS.** Stored `energySamples` become the prefix of `MmcStatistics`; consecutive sample `mcs` values must be strictly increasing (first sample may be 0), finite, and at most `mcsCount` (neutral validator, tightened in 17C). Capacity is replanned from the restored count and the remaining span through `target_mcs + cycles_per_block` plus one final sample, checked against `max_energy_samples` before allocation. `next_sample_mcs` is the smallest multiple of the sample interval strictly greater than `max(last_stored_sample_mcs, checkpoint_mcs)` (or the interval when there is no stored sample): this accepts a valid 17B `error` checkpoint whose MCS crossed a due boundary without sampling (the `cycle_error` path writes without `append_periodic_sample`/`append_final_sample`), skipping the missed boundary and scheduling the next one above the checkpoint. Equal or decreasing sample MCS values remain corrupt and are rejected. |
| D-13 | **The accepted-delta accumulator is reconstructed when possible.** With a stored sample, the accumulator is seeded from the recomputed context lattice energy minus the last sample's lattice energy and the accepted-swap difference, so the next sample's mean is finite and matches the energy difference up to floating-point rounding; without a stored sample it starts at zero and the first post-resume sample averages only post-resume accepted swaps. This limitation is documented, not hidden. |
| D-14 | **Completed is `AlreadyCompleted`; equilibrium is a distinct exit-0 terminal outcome.** A `Completed` resume returns `MmcAbort::AlreadyCompleted` (exit 18, no write) through the context's existing shortcut (or the engine's direct entry check). An `Equilibrium` resume builds the context, then `run` returns `MmcAbort::EquilibriumReached` (exit 0, reason `equilibrium`, no new state write, `final_state_written = false`, one `on_finish`), preserving spec 17's distinction. |
| D-15 | **In-progress continuation is deterministic from the restored state, not uninterrupted-equivalent.** A `Run` resume with `mcs >= target_mcs` returns `AlreadyCompleted` (exit 18, no write); otherwise it continues the 17B block loop, skips already-passed `writeOutCount` targets, appends to restored samples/counters, and writes the ordinary v1 MMC state. Given the same checkpoint, job, options, seed, and injected clock, repeated resumes are identical (lattice, counters, cycle outcomes, samples, RNG, state). Selection-pool member order is history-dependent (`swap_remove`/append) and is not persisted, so the ascending rebuild at resume can differ from the live order and select different exchanges than an uninterrupted run; no uninterrupted-equivalence claim is made (§3.6). |
| D-16 | **`run.mcs` only for MMC.** `load_mmc` probes only the run path (prefixed when constructed with a prefix) and never falls back to `prerun.mcs`; a missing run file is a new `StateSourceError::NoMmcStateFile` (exit 16). Existing `load_kmc` behavior, including `run.mcs`-over-`prerun.mcs`, is unchanged. |
| D-17 | **Error mapping is layered and actionable.** Probe/read I/O and missing files are 16; decode, format/version, schema, binding, target/counter/phase/completion/particle-count errors and duplicate sample MCS values are 12; a malformed RNG blob is 13. Path and field context are added by the source; the RNG blob and raw seed are never printed. |
| D-18 | **Library-only.** No CLI flag, `solver.json`, shard path, signal, `--validate-only`, `MmcFileStateSink` prefix constructor, or MMCFE wiring changes in 17C; 19D composes the exported library seam. |
| D-19 | **Resumed particle counts must match the job's initial lattice.** The decoded/resumed lattice's count of each particle id (including void) must equal the count in `job.lattice.particles`, which MMC swaps conserve. The adapter checks this against the decoded lattice (`Metadata { field: "lattice" }`, exit 12) and the engine checks `ctx.lattice.particles()` against `ctx.job.lattice.particles` (`ResumeMismatch { what: "particle counts" }`, exit 12) through the shared helper; neutral validation and context resume do not imply this check. |

## 3. Resume payload and semantics

### 3.1 The persisted MMC document

A valid v1 MMC `.mcs` is one `run.mcs` (phase `run`) with:

- `metadata`: binding identity (`modelSignature`, `seedHash`, `jobId`, `kind = "mmc"`, `latticeSize`,
  `positionCount`, `particleCount`), `cycleCount`, `mcsCount`, `targetMcsp`, `latticeEnergyEv`, `wallTimeS`,
  `rngAlgorithm = "chacha12-v1"`, `rngState` (64 bytes), `abortReason`, `flags`, `units`, and the unit/zero MMC
  normalization and goal fields;
- `lattice` (one particle id per environment) and `counters` (one entry per particle);
- `energySamples` (`mcs`, `latticeEnergyEv`, `acceptedDeltaEv` per sample);
- absent or empty `globalTrackers`, `mobileTrackers`, `staticTrackers`, `mobileMapping`, and `jumpStatistics`;
  zero `trackerCounts`; `simulatedTimeS = 0`; `prerunGoal = totalGoal = 0`; normalization factors `1`; raw max `0`.

No field is added. Values that are not scientifically meaningful for MMC (simulated time, normalization, goals,
trackers, histograms) remain the documented zero/one/absent values and are validated by the neutral reader.

### 3.2 Solver-side payload

```rust
pub enum MmcResumePhase {
    Run,
    Completed,
    Equilibrium,
}

#[derive(Clone, Debug, PartialEq)]
pub struct MmcResumeState {
    pub phase: MmcResumePhase,
    pub goals: MmcGoals,                 // derived from targetMcsp and the resumed lattice mobile count
    pub wall_time_s: f64,                // cumulative base from metadata.wallTimeS
    pub energy_samples: Vec<MmcEnergySample>,
}
```

`MmcResumeState` is exported from `mocassin_solver::mmc`. The generic `context::ResumeState` carries the lattice,
binding, per-particle counters, cumulative cycles/MCS, RNG state, opaque flags, and unit normalization fields; its
optional `mobile_positions` field is `None` for MMC (F1). The two values are built together by
`ResumeAdapter::adapt_mmc`.

### 3.3 Field decisions

| Persisted input | Decision | Where it goes |
| --- | --- | --- |
| `lattice` | **Restore, particle-count check, and recompute energy** | `ResumeState.particles`; context builds the runtime from it and recomputes the lattice energy; adapter and engine require per-particle-id counts equal to `job.lattice.particles` (D-19); engine rebuilds its selection pool and rule index in fresh ascending-environment order from the resumed lattice. |
| `counters` | **Restore and cross-check** | `ResumeState.counters` / context `Counters.per_particle`; aggregate statistics counters are derived from the sums. |
| `cycleCount`, `mcsCount` | **Restore** | `ResumeState.cycles`, `ResumeState.mcs`; cumulative across invocations. |
| `rngState` | **Restore exactly** | `ResumeState.rng_state`; context installs the ChaCha12 stream at the exact word. |
| binding fields, `flags` | **Restore** | `ResumeState` binding (validated again by context) and opaque `state_flags`. |
| MMC mobile identity | **Absent by construction (`None`)** | `ResumeState.mobile_positions = None`; MMC's `TrackerIndex` is empty and a non-empty `Some` fails the context's mapper compare (`ResumeMismatch { what: "mobile mapping" }`). |
| `metadata.targetMcsp` | **Cross-check and derive** | Must equal the job setting; `MmcGoals::for_mmc(target_mcsp, mobile_count)` produces the payload goals and engine goals. |
| `metadata.wallTimeS` | **Restore as cumulative base** | `MmcResumeState.wall_time_s`; engine adds invocation elapsed to every elapsed/rate/limit/write value. |
| `metadata.abortReason` | **Classify** | `MmcResumePhase` and `context::ResumePhase` per D-3/D-4. |
| `energySamples` | **Restore as prefix and continue** | `MmcResumeState.energy_samples` -> `MmcStatistics`; final state contains the restored prefix plus any new samples. |
| `metadata.latticeEnergyEv` | **Recompute, do not trust as state** | The context recomputes the current energy from the resumed lattice; the stored value is analysis metadata like KMC's. |
| `metadata.phase` | **Require `run`** | Neutral reader already enforces it; the adapter and source require `run.mcs`. |
| `metadata.simulatedTimeS`, normalization, goals, tracker counts, KMC-only fields | **Require the MMC zero/one/absent values** | Neutral reader enforces them; no MMC resume concept uses them. |
| `metadata.targetMcsp` sample setting? | **Job setting, not stored** | The sample interval is recomputed from `job.settings.result_sample_mcsp × mobile_count`; the `.mcs` does not store it. |

### 3.4 State that is not in the `.mcs`

The following 17B live state has no persisted representation. Each is resolved as follows.

| Live state | Not stored because | 17C decision |
| --- | --- | --- |
| Break-check ring buffer, `next`, `filled`, `since_check`, equilibrium flag | No schema field; the window is a run-local filter, not a lattice property | **Restart empty.** A resumed in-progress run starts a new empty window and interval counter. Only `abortReason = equilibrium` marks a terminal equilibrium state. |
| Break guard warning flags/count (`zero-energy`, `zero-sum`, `break_warnings`) | Per-invocation warning semantics; not scientific state | **Reset.** The resumed invocation may warn once again; `MmcSummary.break_warnings` is 0–2 for this invocation, not cumulative. |
| `MmcStatistics` aggregate attempts/accepted/rejected/blocked | Reconstructible from the per-particle counters | **Recompute** from the restored counters after consistency validation. |
| `delta_sum`, `delta_compensation`, `accepted_since_sample` | No schema field; only `energySamples` summaries are stored | **Reconstruct when a stored sample exists** from `ctx.lattice_energy_ev - last_sample.lattice_energy_ev` and `ctx.mcs - last_sample.mcs` with zero compensation; otherwise reset to zero. The bridging sample mean is finite and approximate (within floating-point rounding of the interrupted Kahan sum); later samples return to exact 17B accounting after the next reset. |
| `next_sample_mcs`, sample capacity | Derivable from the restored series, checkpoint MCS, and job/options | **Recompute** as the smallest interval multiple strictly above `max(last_stored_sample_mcs, checkpoint_mcs)` (or the interval when none), accepting a valid 17B `error` checkpoint with an overdue boundary; replan capacity for the remaining span plus one final sample and fail closed over `max_energy_samples`. |
| Current lattice energy | Recomputable from the resumed lattice | **Recompute** in context construction; the stored number is analysis metadata only. |
| Selection pool member order / rule index | Pool order is history-dependent (`swap_remove`/append) and not stored; rule index is derived from the model | **Rebuild** the rule index and pool at engine construction with `apply_optimizers = false` in the fresh ascending-environment build order. The rebuild is deterministic from the restored lattice but can differ from the live history order, so resumed selection can diverge from an uninterrupted trajectory (§3.6). |
| Wall-clock base | Stored as `wallTimeS` | **Restore** as the engine's cumulative base. |
| `MmcOptions` (sample cap, break-window cap, zero-energy floor) | Run configuration, not state; same as KMC engine options | **Caller supplies the original options.** The engine validates them and fails closed if restored samples cannot fit the configured cap. |
| MMC job settings (`breakTolerance`, break sample lengths/interval, `resultSampleMcsp`, `targetMcsp`, flags) | Job/package metadata | **From the job**, cross-checked with `metadata.targetMcsp`; the caller loads the same job. |

### 3.5 MMC-specific exclusions

MMC has no pre-run, no simulated time, no KMC trackers/histograms, no electric-field/normalization time step, and
no derived transport values. Resume therefore:

- never expects `prerun.mcs`;
- keeps `simulated_time_s = 0` and `dt = 0`;
- keeps tracker counts zero and never maps a live mobile identity or histogram;
- computes `MmcGoals` with the MMC-specific `target_mcsp × non_void_mobile_count` rounded up to 100 rule
  (identical to 17B `compute_goals`), not the KMC `Goals::for_job` (which is zeroed for MMC);
- uses the same selection/rule/energy code as 17A/17B with no new physics.

### 3.6 Exact determinism guarantee and limitations

Subject to the same checkpoint document, job, seed, engine options, and injected clock:

1. **Deterministic from the restored state.** A resume restores the exact lattice, per-particle counters,
   cumulative cycles/MCS, RNG word position, model, flags, wall-time base, restored sample prefix, and derived
   goals. The engine then rebuilds the rule index and selection pool deterministically (fresh ascending-environment
   build order) and follows the unchanged 17A draw order. Two resumes from the same checkpoint with the same
   job/options/clock therefore produce identical remaining cycle outcomes, final lattice, counters, samples, RNG
   state, and summary (excluding provenance timestamps).
2. **Not uninterrupted-equivalent because selection-pool member order is not persisted.** `SelectionPools::build`
   appends members in ascending environment order, while `remove_member` uses `swap_remove` and `set_selectable`
   appends, so the live member order after accepted swaps is history-dependent. The `.mcs` stores no pool order,
   17C makes no schema change, and 17C does not change shared `SelectionPools` ordering (that would alter KMC
   trajectories and needs its own change). Rebuilding in ascending order can map the same RNG draw to a different
   member than the uninterrupted pool, so the resumed exchange sequence, subsequent lattice, counters, and RNG
   consumption can diverge from an uninterrupted run. **No uninterrupted-equivalence claim is made.** The test
   evidence is repeated-resume determinism from one checkpoint, not comparison with a never-interrupted run.
3. **Break-check termination is not uninterrupted-equivalent.** The ring/window restarts empty, so with break
   checking enabled a resumed run may need a full new window before it can declare equilibrium; the stop MCS (or
   whether it stops before the target) can differ from an uninterrupted run. Combined with (2), the resumed
   trajectory is deterministic from the restored state, not from the original run history.
4. **Cumulative wall time and rates use the restored base.** With a `ManualClock` and a non-zero base, elapsed,
   MCS/s, cycle/s, ETA, time-limit, and rate-limit decisions are deterministic from the checkpoint and cumulative;
   a real clock is wall-time dependent by construction. A resumed run whose base already exceeds `time_limit_s`
   stops at the first boundary check as a `TimeLimit` abort, matching the existing post-block limit check.
5. **Statistics values are restored but sample means have the documented bridging limitation.** Historical
   samples and aggregate acceptance counters are restored exactly as stored. The first post-resume sample's
   `mean_accepted_delta_ev` is finite and reconstructed from the checkpoint energy difference when a prior sample
   exists (within floating-point rounding of the interrupted Kahan sum) and covers only post-resume accepted swaps
   when no prior sample exists. After that sample the accumulator resets and subsequent sample means follow 17B
   accounting. A valid `error` checkpoint whose sample boundary was crossed without a sample resumes with the
   missed boundary skipped and the next target strictly above the checkpoint MCS.
6. **Warnings are per invocation.** `break_warnings` is not persisted; an already-emitted guard warning may be
   emitted again after resume.
7. **Terminal states do no work and do no write.** A `Completed` state yields `AlreadyCompleted` (exit 18); an
   `Equilibrium` state yields `EquilibriumReached` (exit 0); neither appends a sample, drains a warning, or calls
   the state sink.

## 4. Reader, adapter, and source

### 4.1 Public seam

```rust
// mocassin_solver::mmc
pub enum MmcResumePhase { Run, Completed, Equilibrium }
pub struct MmcResumeState { pub phase: MmcResumePhase, pub goals: MmcGoals,
                            pub wall_time_s: f64, pub energy_samples: Vec<MmcEnergySample> }

// mocassin_solver::state
pub struct MmcResumePayload { pub resume: context::ResumeState, pub mmc: MmcResumeState }
pub struct LoadedMmcResume { pub path: PathBuf, pub resume: context::ResumeState, pub mmc: MmcResumeState }

impl ResumeAdapter<'_> {
    pub fn adapt_mmc(&self, state: &McsState) -> Result<MmcResumePayload, StateError>;
}

impl FileStateSource {
    pub fn load_mmc(&self, job: &JobPackage) -> Result<LoadedMmcResume, StateSourceError>;
}

pub enum StateSourceError {
    // existing variants unchanged, plus:
    NoMmcStateFile { directory: PathBuf, run: String },
}
```

`ResumeAdapter::adapt_kmc` keeps its behavior: a valid MMC document for a KMC job is still a `Binding { field:
"kind" }` error (via `validate_against`), and for an MMC job it remains `Metadata { field: "kind" }`, now with a
message pointing to `adapt_mmc` rather than saying 17C is unimplemented. `FileStateSource::load_kmc` is unchanged.

### 4.2 File selection and precedence

- `load_mmc` probes only `self.run_path()` (default `run.mcs` or `<prefix>-run.mcs`) with the existing
  `probe` helper, including the symlink refusal and the non-`NotFound` `Probe` error.
- If the run file is absent, `load_mmc` returns `NoMmcStateFile { directory, run }` (exit 16). It never considers
  `prerun.mcs`; a directory containing only `prerun.mcs` is "no MMC state", not a fallback.
- A present `run.mcs` is decoded with the neutral `StateReader::read_path`; any decode/schema/I/O/RNG error is
  wrapped with the path (`Read`) and mapped to 12/16/13 by `StateSourceError::exit_code`.
- Because `validate_mmc` already requires `metadata.phase == run`, the source checks the phase/file agreement again
  defensively (`PhaseFileMismatch`, exit 12 if ever reached). `adapt_mmc` runs `validate_against` even though the
  reader already decoded the document, so direct adapter callers are safe; errors are wrapped as `Rejected` with the
  path.
- `.bak` files and other prefixes are never candidates. `run.mcs` is read-only; no shard creation or cleanup occurs.

### 4.3 `adapt_mmc` validation order and classification

The first failure is stable for tests. All failures return `StateError` (exit 12 except `RngState` 13 and `Io` 16
only if called on a file-read failure, which `adapt_mmc` does not do).

1. **Neutral schema and binding.** `state.validate_against(&McsBinding { model_signature, seed_hash, job_id,
   kind, lattice_size, position_count, particle_count })` validates the v1 schema, the MMC shape and unit/zero
   fields, the required `wallTimeS`, the RNG algorithm/blob, `energySamples` (including strictly increasing
   consecutive MCS values), and the job binding (model signature, seed hash, job id, kind, dimensions, particle
   count). Removing this call must fail the signature/seed/job/kind/dimension mismatch tests.
2. **MMC-only document.** Require `metadata.kind == SimulationKind::Mmc` and `metadata.phase == McsPhase::Run`;
   otherwise `Metadata { field: "kind" | "phase" }`. (The binding step already rejects a job-kind mismatch when a
   KMC document is bound to an MMC job; the step-2 check catches a KMC job + KMC document, and this guards direct
   calls.)
3. **Lattice composition and goals.** Explicitly compare the per-particle-id counts of the decoded lattice with
   `job.lattice.particles` (each particle index including void, length `particleCount`); a mismatch is
   `Metadata { field: "lattice", detail: "particle counts must match the job's initial lattice" }` (exit 12).
   Neutral validation and context resume do not imply this check (F5). Then require
   `metadata.target_mcsp == job.settings.target_mcsp` (`Metadata { field: "targetMcsp" }`). Count non-void decoded
   lattice environments as `mobile_count`; require it is non-zero and compute
   `MmcGoals::for_mmc(target_mcsp, mobile_count)` (positive target, checked product, checked round-up to 100;
   failure is `Metadata { field: "goal" }`).
4. **Reason vocabulary and phase.** Reject `prerun` and any unknown reason (`Metadata { field: "abortReason" }`).
   Classify:
   - `completed` -> `ResumePhase::Completed`, `MmcResumePhase::Completed`; require
     `mcs_count >= goals.target_mcs`, else `Metadata { field: "mcsCount" }` (a false completed state cannot skip
     the run);
   - `equilibrium` -> `ResumePhase::Run`, `MmcResumePhase::Equilibrium`; require `mcs_count < goals.target_mcs`,
     and require the job's break check to be enabled (`break_tolerance` finite > 0 and
     `break_sample_length_mcsp` > 0), else `Metadata { field: "abortReason" }`/`"mcsCount"`;
   - `running`, `timeLimit`, `rateLimit`, `cancelled`, `error` -> `ResumePhase::Run`, `MmcResumePhase::Run`.
     No target inequality is required: a cancelled/intermediate state may reach or cross the target before its
     final write, and the engine's run-entry check turns that into `AlreadyCompleted`.
5. **Counter consistency.** Run the shared MMC counter validator on the decoded counters, `cycleCount`, and
   `mcsCount`: `skip == startUnstable == endUnstable == 0`, checked `sum(success) == mcsCount`, checked
   `sum(success + rejected + blocked) == cycleCount`; else `Metadata { field: "counters" }`. The neutral reader has
   already validated counter length/index and `mcsCount <= cycleCount`.
6. **Wall time and RNG.** Require `wall_time_s = Some(value)` with finite non-negative value
   (`MissingWallTime` / `Metadata` if defensively reached; the neutral reader guarantees it). Re-parse
   `RngStateV1::from_bytes` (defensive; a failure is `StateError::RngState`, exit 13).
7. **Build the two values.**
   - `ResumeState`: copy binding fields and `particles` (each lattice byte -> `ParticleId`), map counters to
     `ParticleCounters`, copy `cycles = cycleCount`, `mcs = mcsCount`, `simulated_time_s` (must be 0),
     `NormalizationState` from the stored unit factors (`K_fix = fixedNormalizationFactor = 1`,
     `K_auto = 1` since `rawMax = 0`, `RawMax = 0`, `K_norm = normalizationFactor = 1`), `rng_state`, `state_flags`,
     and **`mobile_positions = None`**. MMC has no tracker index space; setting `Some(ascending set)` makes
     `context/build.rs` compare it with the empty MMC `TrackerIndex.mobile_positions` and reject every
     `Run`/`Equilibrium` resume. `None` is the existing context contract (`context_resume.rs`).
   - `MmcResumeState`: `phase`, derived `goals`, `wall_time_s`, and `energy_samples` mapped from `energySamples`
     (`mcs`, `latticeEnergyEv`, `acceptedDeltaEv` -> `mean_accepted_delta_ev`).
8. **No derivation from file names or loose timestamps.** `createdUtc`, `solverVersion`, `runner`, `cellVectors`,
   particle metadata, temperature, field, `latticeEnergyEv`, and `targetMcsp` beyond the cross-check are not resume
   state. No silent default is applied to a missing field.

### 4.4 Error and outcome matrix

| Case | Outcome | Exit |
| --- | --- | --- |
| MMC run file absent (even if `prerun.mcs` exists) | `NoMmcStateFile` | 16 |
| metadata probe failure other than not-found | `Probe` | 16 |
| unreadable file / file-read `StateError::Io` | `Read { source: Io }` | 16 |
| malformed/truncated MessagePack, unknown format/version, size cap, schema/MMC-shape violation, missing `wallTimeS`, non-finite value, counter/index/mapping/energy-sample violation, duplicate/decreasing sample MCS, binding mismatch | `Read`/`Rejected` (non-Io, non-Rng) | 12 |
| malformed RNG algorithm/blob | `Read`/`Rejected { source: RngState }` | 13 |
| target mismatch, particle-count mismatch, counter inconsistency, false `completed`, contradictory `equilibrium`, unknown reason | `Rejected { source: Metadata }` | 12 |
| file name/phase mismatch (defensive) | `PhaseFileMismatch` | 12 |
| valid `completed` state | not an error; context `AlreadyCompleted`, no write | 18 at the caller |
| valid `equilibrium` state | not an error; engine `EquilibriumReached`, no write | 0 |
| valid `Run` state | context `Ready`, engine resume | 0/14/15 for the continued run |
| corrupt `run.mcs` when `prerun.mcs` exists | fails; no fallback | 12/16/13 |

Error messages name the path (source wrapper), the failing field, and the reason; they never include the 64-byte
RNG state or raw seed. The source drops the decoded `McsState` after building the payload, retaining only the
`RngStateV1` in `ResumeState`.

### 4.5 Dependency direction

`mocassin-state` remains solver-free: it gains no field, no `validate_mmc` shape change, no dependency, and no name
from `mocassin-solver`. Its only production edit is the solver-free strict-increasing `energySamples` check in
§1.3. `mocassin-solver` already depends on `mocassin-state`; 17C adds no crate edge and no external dependency. The
existing `mocassin-solver/tests/state_dependency_direction.rs` and `mocassin-state/tests/no_solver_dependency.rs`
guards remain valid and are run in the focused set.

## 5. Context and engine restore

### 5.1 Context behavior (no context source change)

`SimulationContext::initialize` already implements the generic resume path; 17C relies on it and changes no
context code:

- `ResumeState` validation repeats the binding, particle-array/index, simulated time, counter length, and
  normalization positivity checks; when `mobile_positions` is `Some`, it also compares it with the ascending
  non-void environment set. For MMC the adapter sets `mobile_positions = None`, so that optional cross-check is
  skipped and the later `context/build.rs` compare against `trackers.mobile_positions` (empty for MMC) is also
  skipped. `Some(...)` is not valid for MMC resume. Context resume does not check the resumed lattice's
  per-particle counts against `job.lattice.particles`; the adapter and engine perform that explicit check (D-19).
- For `ResumePhase::Completed`, the context returns `InitOutcome::AlreadyCompleted { mcs, total_goal }` before
  building the lattice. For MMC, `Goals::for_job` is zeroed, so `total_goal` is `0`; the MMC caller must use
  `MmcResumeState.goals.target_mcs` (or `MmcGoals::for_mmc`) for the completed target and never report the
  context's zeroed total. `SimulationContext::validate` has the same MMC `AlreadyCompleted` shape; 19D owns its
  CLI mapping.
- For `Run` (including `Equilibrium`), the context builds the lattice/links/clusters/energy/pools/jumps from the
  resumed particles, restores counters/cycles/MCS/RNG/state flags, sets `time_s = 0`, unit MMC normalization, and
  `origin = Resumed`; its KMC pools stay empty and its jump status stays empty. The invariant sweep enforces the
  empty MMC tracker mapping and runs before publishing the context. There is no pre-run phase and no live mobile
  identity for MMC.

### 5.2 Engine construction

`MmcEngine::new(ctx, options)` changes in this order:

1. Require `ctx.kind == SimulationKind::Mmc` (existing; exit 12).
2. Pair origin and payload: `(ctx.origin == ContextOrigin::Resumed) == options.resume.is_some()`, otherwise
   `ContextError::ResumeMismatch { what: "resume presence" }` (exit 12).
3. Validate `MmcOptions` caps/floor (existing), check the resumed lattice composition, and compute the job/model
   goals:
   - when `ctx.origin == Resumed`, compare the per-particle-id counts of `ctx.lattice.particles()` with
     `ctx.job.lattice.particles` using the shared helper; a mismatch is
     `ResumeMismatch { what: "particle counts" }` (exit 12, D-19). A fresh context is equal by construction;
   - `mobile_count = ctx.lattice.mobile_count()` (non-void environments of the resumed/initial lattice);
   - `goals = MmcGoals::for_mmc(job.settings.target_mcsp, mobile_count)` (same arithmetic as 17B's
     `compute_goals`); reject zero mobile/target/overflow with exit 12.
4. If a resume payload is present, validate it against the context and goals **before** mutating anything:
   - `resume.goals == goals`, else `ResumeMismatch { what: "goal" }`;
   - `MmcResumePhase::Completed` requires `ctx.counters.mcs >= goals.target_mcs`, else
     `ResumeMismatch { what: "phase" }`;
   - `MmcResumePhase::Equilibrium` requires `ctx.counters.mcs < goals.target_mcs`, else
     `ResumeMismatch { what: "phase" }`, and the job's break check must be enabled (the constructed
     `BreakCheck` is `Some`, otherwise `ResumeMismatch { what: "phase" }`);
   - `wall_time_s` finite and non-negative, else `ResumeMismatch { what: "wall time" }`;
   - the shared counter validator against `ctx.counters.per_particle`, `ctx.counters.cycles`,
     `ctx.counters.mcs`, else `ResumeMismatch { what: "counters" }`;
   - the energy-sample series is finite, strictly increasing in `mcs` (first sample may be 0), and every sample
     `mcs <= ctx.counters.mcs`; otherwise `ResumeMismatch { what: "energy samples" }`. A due boundary at or below
     `ctx.counters.mcs` is accepted (the 17B `error` path writes without sampling); the next sample target is
     recomputed per D-12 as the next interval multiple strictly above
     `max(last_stored_sample_mcs, ctx.counters.mcs)`. No past-due check rejects a valid `error` state.
5. Build the run settings, rule index, and selection pool from the context/lattice as in 17B (the engine-owned
   pool uses `apply_optimizers = false` and the existing byte plan; a zero selectable count is exit 12). The pool
   is rebuilt in `SelectionPools::build`'s ascending-environment order; no live pool order is restored and no
   shared pool ordering change is made (F2, §3.6).
6. Build the statistics:
   - Fresh: `MmcStatistics::new(target_mcs, cycles_per_block, mobile_count, result_sample_mcsp,
     max_energy_samples)` as before.
   - Resumed: `MmcStatistics::resumed(...)` fills aggregate attempts/accepted/rejected/blocked from the context
     counters, copies the stored samples, computes capacity from the restored count plus the bounded remaining
     schedule and one final sample (checked against `max_energy_samples` before allocation, exit 12 on overflow),
     sets `next_sample_mcs` per D-12 (strictly above `max(last_stored_sample_mcs, ctx.counters.mcs)`, or the
     interval when none), and seeds the delta accumulator per D-13 using `ctx.lattice_energy_ev` and
     `ctx.counters.mcs`. No allocation occurs during `run_cycle`; `run` with a no-op sink and resumed statistics
     also remains allocation-free after construction.
7. Build a new empty `BreakCheck` from the job settings and options for every engine, including a resumed
   in-progress engine. `terminal_equilibrium` is false for `Run`, true for `Equilibrium`, false for `Completed`;
   pending warnings are empty and `break_warnings` starts at 0.
8. Install `wall_time_base_s = resume.wall_time_s` for a resumed engine and `0.0` fresh. The rest of the engine
   (`use_fast_exp` from job flags, settings, model) is unchanged.

Validation is side-effect-free: a rejected payload never changes the context, statistics, or wall-time base. The
engine remains the authority for the payload-vs-context checks after the adapter's job/document checks.

### 5.3 `run` behavior from each state

| Entry state | Behavior |
| --- | --- |
| Fresh (`origin == Fresh`, no resume) | Existing 17B behavior. `mcs >= target_mcs` still returns `AlreadyCompleted` (exit 18, no write); direct-cycle `terminal_equilibrium` still writes one final `equilibrium` state as the 17B tests require. |
| Resumed `Completed` (engine constructed directly) | `entry_completed(MmcAbort::AlreadyCompleted)`: exit 18, no state write, no final sample append, one `on_finish`, `final_state_written = false`; summary counters/statistics/wall time come from the restored context/base. (The normal path is the context's `InitOutcome::AlreadyCompleted` before engine construction.) |
| Resumed `Equilibrium` | New terminal entry path: returns `MmcAbort::EquilibriumReached` (exit 0, reason `equilibrium`), no state write, no new sample, no warning drain, `final_state_written = false`, one `on_finish`, `equilibrium_reached() == true`; summary wall time is the restored base and samples/acceptance come from the restored state. The existing state file is left byte-identical. |
| Resumed `Run`, `mcs >= target_mcs` | `AlreadyCompleted` (exit 18, no write), same as the existing entry guard. |
| Resumed `Run`, `mcs < target_mcs` | Continue the 17B block loop from the restored state. |
| Fresh/resumed after direct `run_cycle` equilibrium | Fresh keeps the existing `finish(EquilibriumReached)` final write; a resumed `Run` starts with a fresh break check so it cannot be in that state. |

The in-progress loop changes only in what it reads:

- `Boundary::new` takes the cumulative base like KMC:
  `elapsed_s = wall_time_base_s + now.saturating_sub(wall_start)`, while `batch_s` remains the current block
  duration. MCS/cycle rates and ETA divide cumulative counters by cumulative elapsed; timeout and rate-limit checks
  use the cumulative values and the same post-block boundary ordering.
- `TargetCursor::new(0, target_mcs, write_out_count, mcs)` starts at the restored cumulative MCS, so
  already-passed intermediate targets are skipped and the next `writeOutCount` target is derived from the
  restored progress.
- Break check is the fresh engine instance; guard warnings drain at block boundaries and finish as in 17B.
- Periodic samples use the restored `next_sample_mcs` (the next interval multiple strictly above
  `max(last stored sample mcs, checkpoint mcs)`, per D-12) and accumulator; the final sample is appended unless
  one already exists at the final MCS (existing `finish_sample` rule). A valid `error` checkpoint whose boundary
  was crossed without a sample skips that boundary and schedules the next one above the checkpoint.
- State writes pass `wall_time_s = boundary.elapsed_s` (cumulative), the restored+new counters/samples, and the
  ordinary `MmcStateSnapshot`; `MmcFileStateSink` and `mmc_state` need no change. `NoSaving` still suppresses
  every sink call; a state-sink failure still exits 16; cycle/invariant errors still attempt one final `"error"`
  write with the cumulative wall time.
- Progress emits cumulative MCS/cycles/rates/ETA and restored+new acceptance/means.

### 5.4 Construction sequence for library callers (19D will compose it)

```rust
let source = FileStateSource::new(job_directory); // or with_prefix(...)
let loaded = source.load_mmc(&job)?;              // run.mcs only, validated/adapter payload

let options = ContextOptions {
    resume: Some(loaded.resume.clone()),
    ..ContextOptions::default()
};
match SimulationContext::initialize(job.clone(), &options, None)? {
    InitOutcome::AlreadyCompleted { mcs, .. } => {
        // exit 18; report `loaded.mmc.goals.target_mcs` and `mcs`, never the MMC context total_goal (0).
    }
    InitOutcome::Ready(mut context) => {
        let mut engine = MmcEngine::new(
            &mut context,
            MmcOptions {
                resume: Some(loaded.mmc.clone()),
                // same options as the original run: max_energy_samples, max_break_window_mcs,
                // zero_energy_floor_ev
                ..MmcOptions::default()
            },
        )?;
        engine.run(&cancel, &mut progress, &mut state_sink, &clock)?;
    }
}
```

For an `Equilibrium` payload the context builds `Ready` and `engine.run` returns `EquilibriumReached` with no
write. For an in-progress `Run` payload it continues deterministically from the restored state; it does not claim
the uninterrupted trajectory because pool member order is rebuilt fresh (§3.6). The caller supplies the original
`MmcOptions`; the `.mcs` does not persist them. `FileStateSource` is read-only and library-only; 17C does not
wire this into the 19A CLI.

## 6. Tests and focused commands

### 6.1 Named tests and evidence

**`src/rust/crates/mocassin-solver/tests/mmc_resume_source.rs`** (new binary; helpers from `support::mmc`,
`support::state`, `FileStateSource`, `MmcFileStateSink`, `ResumeAdapter`)

| Test | Evidence |
| --- | --- |
| `mmc_state_contains_lattice_counters_only_without_time_or_kmc_fields` | Real MMC run -> `run.mcs` -> neutral reader: lattice and counters present; `globalTrackers`/`mobileTrackers`/`staticTrackers`/`mobileMapping`/`jumpStatistics` absent; `trackerCounts` zero; `simulatedTimeS = 0`; normalization unit; goals zero; `phase = run`; `energySamples` match the live engine. Complements the existing neutral state-crate shape tests. |
| `load_mmc_reads_run_mcs_and_never_falls_back_to_prerun` | A directory with a valid `prerun.mcs` only -> `load_mmc` returns `NoMmcStateFile` (exit 16) and does not select it; a valid `run.mcs` loads its path. |
| `load_mmc_reads_a_prefixed_run_state` | A valid MMC document written as `<prefix>-run.mcs` loads through `FileStateSource::with_prefix`; unprefixed `run.mcs` is ignored. |
| `adapter_maps_every_mmc_resume_field` | Decode a real mid-run state; `adapt_mmc`; compare every field: particles, counters, cycles, MCS, RNG bytes, flags, unit normalization, `wall_time_s`, derived goals, energy samples, phase `Run`, and **`resume.mobile_positions == None`**; initializing the resumed context succeeds with an empty `trackers.mobile_positions`. |
| `adapter_classifies_every_mmc_reason_and_phase` | Real/synthetic states for `running`, `timeLimit`, `rateLimit`, `cancelled`, `error` -> `Run`; `completed` -> `Completed`; `equilibrium` -> `Equilibrium`; `prerun`/unknown -> `Metadata { field: "abortReason" }`. |
| `adapter_rejects_a_false_completed_state` | `completed` with `mcsCount < target_mcs` -> `Metadata { field: "mcsCount" }`, exit 12. **Guard-removal test:** deleting the completion inequality lets it return `Ok` and fails this test. |
| `adapter_rejects_contradictory_equilibrium_state` | `equilibrium` with `mcsCount >= target_mcs`, or with `breakTolerance` disabled/sample length missing, -> metadata error; exit 12. |
| `adapter_rejects_counter_inconsistency` | Nonzero `skip`/`startUnstable`/`endUnstable`, `sum(success) != mcsCount`, or `sum(success+rejected+blocked) != cycleCount` -> `Metadata { field: "counters" }`. |
| `adapter_rejects_lattice_particle_count_changes` | Decode a valid MMC state and alter its lattice so the length and indices remain valid but per-particle-id counts differ from `job.lattice.particles` (e.g. one species changed to another) -> `Metadata { field: "lattice" }`, exit 12. **Guard-removal test:** removing the D-19 count helper lets the adapter accept the altered lattice and fails this test. |
| `adapter_rejects_target_mcsp_mismatch` | `metadata.targetMcsp != job.settings.target_mcsp` -> `Metadata { field: "targetMcsp" }`; overflow/zero target -> `Metadata { field: "goal" }`. |
| `adapter_rejects_model_signature_mismatch` | Different 64-hex signature -> `Binding { field: "modelSignature" }`, exit 12. **Guard-removal test:** deleting `validate_against` makes the adapter return `Ok`/a later error and fails this test. |
| `adapter_rejects_seed_hash_job_id_kind_dimension_and_particle_mismatches` | Table (or individual tests) for seed hash, job id, KMC/MMC kind, lattice size, position count, particle count -> the matching `Binding`/`Metadata` error, exit 12. |
| `adapter_rejects_a_missing_wall_time_and_bad_rng_blob` | Missing `wallTimeS` -> `MissingWallTime`/exit 12; a bad RNG blob -> `RngState`/exit 13; a non-finite `wallTimeS` -> non-finite/metadata error. |
| `load_mmc_rejects_corrupt_run_mcs_without_fallback` | `run.mcs = b"\xc1"` plus a valid `prerun.mcs` or `.bak` -> `Read { path: run.mcs, source: Decode }`, exit 12; no fallback. |
| `load_mmc_rejects_a_mmc_document_that_carries_kmc_fields_or_time` | A file-level corrupted/legacy MMC document with non-empty `globalTrackers`/`mobileMapping`, nonzero `simulatedTimeS`, or nonzero tracker counts is rejected by the neutral reader (`TrackerCount`/`Metadata`) through `load_mmc` (corruption generated in the state crate tests or via mutated bytes; no silent acceptance). |
| `load_mmc_rejects_duplicate_energy_sample_mcs` | A document with consecutive samples at the same MCS (including `[0, 0]`) is rejected by the neutral reader as `Metadata { field: "energySamples" }` through `load_mmc`; a single first sample at `mcs = 0` remains valid. Complements the state-crate test. |
| `adapt_mmc_rejects_a_kmc_document` | A KMC job with a KMC document passes `validate_against` and fails step 2 as `Metadata { field: "kind" }`, exit 12. An MMC job with a KMC document fails the binding step as `Binding { field: "kind" }`, exit 12. |
| `source_and_adapter_mmc_errors_map_to_documented_exit_codes` | Table: `NoMmcStateFile` (16), `Probe` (16), `Read(Decode/Metadata/MissingWallTime)` (12), `Read(Io)` (16), `Rejected(Binding/Metadata)` (12), `Rejected(RngState)` (13), `PhaseFileMismatch` (12). |
| `mmc_errors_name_the_path_and_field_without_the_rng_blob` | Display of `Read`/`Rejected` includes the path and field; no 64-byte RNG blob or raw seed appears. |
| `mmc_resume_rejects_some_mobile_positions_and_wrong_mapping` | `mobile_positions = None` initializes an MMC context and leaves `trackers.mobile_positions` empty; a direct `ResumeState` with `Some(wrong)` fails `ResumeMismatch { what: "mobile mapping" }`, and a `Some(ascending set)` fails the `context/build.rs` compare against the empty MMC tracker index with the same error (F1). |

**`src/rust/crates/mocassin-solver/tests/mmc_resume_continuation.rs`** (new binary; real write -> read ->
context -> engine -> repeated resume from one checkpoint; `ManualClock`, `MmcFileStateSink`, `FileStateSource`)

| Test | Evidence |
| --- | --- |
| `a_real_interrupted_mmc_run_resumes_from_run_mcs_and_is_deterministic_from_the_checkpoint` | Turn off break checking; interrupt a real run after a block (copy the intermediate `running` state or let cancel write a mid-run state), read it with `load_mmc`, initialize the context, and construct `MmcEngine` with the payload. Assert the restored engine state matches the checkpoint (lattice, per-particle counters, cycles/MCS, RNG, wall base, samples, goals). Run **two independent resumed engines from that same checkpoint** with identical `ManualClock`/job/options to completion and assert identical every-cycle outcomes, final lattice, per-particle counters, cycles/MCS, RNG state, samples, summary, and final state counters/mcs/samples. Do not compare with an uninterrupted reference; document in the test that pool member order is rebuilt and not persisted (§3.6). This fails if restore or deterministic rebuild is wrong. |
| `a_resumed_mmc_run_preserves_the_running_checkpoint_and_uses_cumulative_wall_time` | A `running` checkpoint from `writeOutCount > 0`; resume with `ManualClock` and a non-zero base; assert summary/final-state `wallTimeS` equals base + invocation elapsed, rates use cumulative elapsed, and per-invocation progress uses cumulative counters. |
| `a_resumed_mmc_run_restores_samples_and_continues_the_sample_schedule` | With `resultSampleMcsp = Some(...)`, capture the stored sample prefix; resume and finish; assert the final state's samples begin with the exact restored prefix, all consecutive sample MCS values are strictly increasing (first may be 0), the bridging sample mean is finite and within floating-point tolerance of the energy difference/count, and later samples follow `mean = ΔE / accepted` as in `mmc_statistics.rs`. |
| `a_resumed_mmc_run_without_a_prior_sample_starts_the_sample_window_at_resume` | Interrupt before the first periodic sample; resume; assert the first post-resume sample is finite and its mean reflects the post-resume accepted window (documented restart semantics). |
| `a_resumed_mmc_run_restarts_the_break_check_window` | With an enabled break check, interrupt mid-window; resume and assert equilibrium is not declared until a full new window/interval has accumulated after resume (and the resumed stop MCS differs from an uninterrupted stop), proving the ring restart; warnings are per invocation. |
| `a_real_error_checkpoint_with_a_missed_sample_boundary_resumes` | Build a real `error` state through `MmcFileStateSink` with `resultSampleMcsp` enabled where the MCS has crossed a sample boundary without a sample (for example advance accepted swaps with direct `run_cycle` calls, then induce a cycle/numerical error so `run`'s `cycle_error` writes `"error"` without `append_periodic_sample`/`append_final_sample`). Assert `load_mmc` classifies `Run`, `adapt_mmc`/context/`MmcEngine::new` accept it, the restored next sample target is strictly greater than the checkpoint MCS (missed boundary skipped), and the resumed run continues deterministically. |
| `a_completed_mmc_state_is_already_completed` | Real completed `run.mcs`; `load_mmc` -> phase `Completed`; `SimulationContext::initialize` -> `AlreadyCompleted`; the file bytes are unchanged; no sink write on a fresh load; report uses the derived `target_mcs`. |
| `an_equilibrium_mmc_state_is_terminal_without_a_new_write` | Real equilibrium `run.mcs`; `load_mmc` -> phase `Equilibrium`; context is `Ready`; engine `run` returns `MmcAbort::EquilibriumReached` (exit 0), one `on_finish`, zero sink calls, `final_state_written == false`, bytes unchanged, `equilibrium_reached() == true`. |
| `an_aborted_mmc_state_continues` | Real `cancelled`/`timeLimit` states (and synthetic `rateLimit`/`error`) classify `Run` and continue to the target (with deterministic `ManualClock`); the real error checkpoint is covered separately above. |
| `a_resumed_mmc_run_uses_remaining_write_out_targets` | With `writeOutCount > 0`, interrupt after one target; resumed writes occur only at the remaining targets and the final state, never rewriting passed targets. |
| `a_resumed_mmc_run_no_saving_writes_nothing` | Resumed run with `NoSaving` still returns the correct summary and writes nothing. |
| `a_resumed_mmc_run_rejects_a_too_small_sample_cap` | Construct a resumed engine with `max_energy_samples` below the restored count + required future plan -> `LimitExceeded`/exit 12 before allocation/mutation. |
| `mmc_engine_presence_pairing_rejects_mismatches` | Fresh context with `Some(resume)` and resumed context with `None` -> `ResumeMismatch { what: "resume presence" }` (exit 12). |

**`src/rust/crates/mocassin-solver/tests/mmc_cycle.rs`** (update)

- Replace `mmc_resume_is_rejected` with `mmc_resumed_context_requires_a_resume_payload` (resumed context without a
  payload -> `ResumeMismatch { what: "resume presence" }`) and add `mmc_fresh_context_rejects_a_resume_payload`
  (fresh context with a payload -> the same error). The old expectation of an unconditional `InvalidInput
  "MMC resume"` is removed.

**`src/rust/crates/mocassin-solver/tests/mmc_allocation.rs`** (update)

- Keep both existing allocation proofs; add `a_resumed_mmc_run_with_noop_seams_allocates_nothing` (build the
  resumed context/engine outside the measured region, reset the counting allocator, then run with no-op sink/progress
  and assert zero allocations). `run_cycle` stays allocation-free; restore allocations happen only at
  construction.

**`src/rust/crates/mocassin-solver/src/mmc/statistics.rs` (unit tests)** and **`mmc/resume.rs` (unit tests)**

- `restoring_samples_replans_capacity_without_overflow_or_silent_growth` (restored prefix + remaining schedule fits
  the planned capacity; an over-cap restore returns `LimitExceeded` before allocation).
- `restoring_without_a_prior_sample_resets_the_delta_accumulator` and
  `restoring_with_a_prior_sample_seeds_delta_from_energy_and_mcs` (D-13).
- `next_sample_mcs_is_strictly_after_the_checkpoint_and_last_sample` (including an overdue boundary from an
  `error` checkpoint normalized to the next multiple above the checkpoint MCS; equal/duplicate series rejected).
- `mmc_counter_validation_rejects_each_inconsistency` and
  `mmc_lattice_count_validation_rejects_each_particle_count_mismatch` (shared helpers used by adapter and engine).

**`src/rust/crates/mocassin-state/tests/state_validation.rs`** (added test)

- `energy_samples_mcs_must_be_strictly_increasing`: a single first sample at `mcs = 0` validates; duplicate
  consecutive samples `[0, 0]` or `[5, 5]` and decreasing `[5, 4]` are rejected with
  `Metadata { field: "energySamples" }`. **Guard-removal test:** deleting the strict `sample.mcs <= previous`
  check lets the duplicate case validate and fails this test.

**Existing tests re-run unchanged or with the listed update**

- `mocassin-state/tests/state_validation.rs` (`mmc_rejects_non_empty_kmc_fields`,
  `mmc_rejects_nonzero_time_normalization_and_goals`, missing/invalid wall time, energy samples, RNG, plus the new
  strict-increasing test);
- `mocassin-state/tests/state_round_trip.rs` (`mmc_document_round_trips_without_kmc_fields`,
  `mmc_document_accepts_empty_kmc_fields`);
- `mocassin-solver/tests/state_write_mmc.rs` (real MMC writer shape including equilibrium reason and samples);
- `mocassin-solver/tests/mmc_run.rs`, `mmc_statistics.rs` (17B non-regression);
- `mocassin-solver/tests/state_dependency_direction.rs` and
  `mocassin-state/tests/no_solver_dependency.rs` (dependency direction);
- `mocassin-solver/tests/resume_source.rs` (KMC source/adapter non-regression; the MMC rejection test keeps its
  `Metadata { field: "kind" }` assertion with the updated message).

### 6.2 Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_resume_source
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_resume_continuation
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_cycle
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_allocation
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_run --test mmc_statistics
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_write_mmc
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test resume_source
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --lib mmc::
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-state --test state_validation --test state_round_trip
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_dependency_direction
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-state --test no_solver_dependency
./tools/verify.sh docs --require
```

The final freeze will merge current `main` and run `./tools/verify.sh all --require` once, as required by the
process; during implementation only the focused commands above are used.

## 7. Non-goals and risks

### 7.1 Non-goals

No 18C derived statistics/output; no 19B batch/HPC; no 19C extensions; no 19D/CLI MMC run, CLI resume, CLI
`--validate-only` MMC adaptation, `solver.json` MMC fields, or prefixed `MmcFileStateSink`; no 25C simulations
editor; no spec 20/22 evaluation or Python readers; no spec 29 fuzzing; no `.msr` collector/hash; no `.msl`,
compiler, energy, selection, or physics change; no `.mcs` schema/wire version/new field; no break-check
persistence; no KMC behavior change. 17C is library-only and leaves the 19A CLI's MMC run exit 10 unchanged.

### 7.2 Risks

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Loss of unpersisted break-check ring/equilibrium/warnings changes stop timing and may repeat a guard warning | Builder / reviewer | Explicit restart semantics (§3.4, §3.6) and `a_resumed_mmc_run_restarts_the_break_check_window`; a future persistent break-check state would require an ADR 0013 format decision, not a silent 17C field. |
| Unpersisted selection-pool member order means resumed selection can diverge from an uninterrupted trajectory | Builder / reviewer | Guarantee is explicitly **deterministic from the restored state**, not uninterrupted-equivalent (§3.6); no `.mcs` field or shared pool-ordering change; repeated-resume determinism test from one checkpoint; spec-17/spec-18 wording reconciled; the risk and its consequence are documented. |
| Valid 17B `error` checkpoint crosses a sample boundary without a sample, or duplicate sample MCS accepted | Builder / reviewer | Next sample target is the next interval multiple strictly above `max(last sample MCS, checkpoint MCS)`, accepting the real error path and skipping the overdue boundary; neutral validation requires strictly increasing consecutive sample MCS (first 0 allowed); real error-checkpoint and duplicate-sample tests; no silent accept of duplicates. |
| Unpersisted accepted-delta accumulator makes a bridging sample mean approximate or resets the first window | Builder / reviewer | Deterministic reconstruction when a sample exists (finite, within floating-point rounding), explicit no-sample reset, and `a_resumed_mmc_run_restores_samples_and_continues_the_sample_schedule` / no-sample test; later samples reset to exact 17B accounting; 18C/reporting must treat the documented bridging value. |
| MMC/KMC resume code divergence or a KMC regression | Builder / reviewer | Separate `MmcResumeState`/`MmcResumePhase`; shared context/state seams; shared MMC goal/counter/lattice-count helpers; no KMC source edit and no `SelectionPools` change; full KMC `resume_source`/`state_dependency_direction` regression commands in the focused set. |
| Validation gaps allow a corrupt state to skip work, claim completion, or alter composition | Builder / reviewer | Layered neutral/adapter/engine checks (strict sample MCS, target/particle-count/counters, phase/goal inequalities, wall time, RNG), fail-closed errors, and guard-removal tests for the signature binding, false completed check, particle-count check, and duplicate sample check. |
| Completed versus equilibrium semantics are conflated on resume | Builder / reviewer | D-3/D-4/D-14: `completed` -> `Completed`/exit 18/`AlreadyCompleted`; `equilibrium` -> `Run` context + `Equilibrium` payload/exit 0/`EquilibriumReached`; both terminal paths write nothing; tests for both. 19D must use the derived target, not the MMC context's zeroed total goal. |
| Resumed wall/rate/time behavior diverges from cumulative semantics | Builder / reviewer | Same cumulative base and `Boundary` formula as spec 16; `ManualClock` tests for cumulative state/progress/rates/limits; `Run` checkpoint test. |
| Restored sample options mismatch (caller passes smaller `max_energy_samples` or different break cap) | Builder / 19D | Options are not persisted; `MmcStatistics::resumed` replans and fails closed over the cap/limit (exit 12); caller contract in §5.4 requires the original options; tests for over-cap rejection. |
| MMC target derivation disagrees with 17B `compute_goals` | Builder / reviewer | One shared `MmcGoals::for_mmc(target_mcsp, mobile_count)` used by the adapter and engine; adapter/engine goal equality check; repeated-resume continuation test with restored goal arithmetic. |
| Seed-sensitive RNG blob leaks through errors/logs | Builder / reviewer | Source errors include path/field only; tests assert the 64-byte blob/raw seed is absent; state remains seed-sensitive; no logging added. |
| CLI expectations accidentally change while library gains MMC resume | Builder / 19D | No CLI source/test change; 19A MMC run exit 10 and `--validate-only` behavior remain; spec 19/data-contract status clarifies the library/CLI split. |
| MMC `ResumeState.mobile_positions` accidentally set to `Some(ascending set)` breaks every in-progress/equilibrium resume | Builder / reviewer | Adapter sets `None`; `adapter_maps_every_mmc_resume_field` and `mmc_resume_rejects_some_mobile_positions_and_wrong_mapping` pin the empty-tracker MMC context contract (D-2, §4.3, §5.1). |

### 7.3 Design-review focus points (settled, not deferred)

The design has no unresolved open question. The reviewer should particularly confirm:

1. Restart semantics for the break-check window and bridging sample mean are acceptable without a `.mcs` schema
   change, and the error-checkpoint due-sample handling/strict duplicate validation is correct (D-10, D-12, D-13,
   §1.3, §3.4, §3.6).
2. `equilibrium` is a distinct exit-0 terminal resume outcome with no new write, while `completed` is exit-18
   `AlreadyCompleted`, and the MMC context's zeroed `total_goal` caveat is handled by the payload goals / caller
   (D-3, D-4, D-14, §4.5).
3. Removing `Copy` from `MmcOptions` and adding `resume` is the right library seam versus a separate
   `new_resumed` constructor (D-2, D-7, §5.2), and MMC `ResumeState.mobile_positions = None` preserves the context
   contract without a context change (F1, §5.1).
4. The revised determinism guarantee (deterministic from the restored state, not uninterrupted-equivalent because
   selection-pool member order is not persisted) is honest and sufficient for 17C without a `.mcs` schema or
   shared pool change (D-15, §3.6, §6.1).
5. The adapter/engine validation split (including the explicit job-lattice particle-count check and the
   strict-increasing sample rule) is sufficient and does not over-reject valid 17B-written states (§4.3, §5.2,
   §6.1).

## 8. Resolution map (first design review -> this revision)

| Finding | Resolution in this note |
| --- | --- |
| **F1** MMC `ResumeState.mobile_positions` must be `None` | §1.1 records the context compare/empty MMC tracker facts; D-2, §3.2, §3.3, §4.3 step 7, §5.1 set `None`; `adapter_maps_every_mmc_resume_field` asserts `None` and empty restored trackers; `mmc_resume_rejects_some_mobile_positions_and_wrong_mapping` pins `Some` rejection and `None` acceptance. No context change. |
| **F2** pool member order breaks uninterrupted-equivalence | D-15 and §3.6 replace the claim with **deterministic from the restored state** and explicitly document the ascending rebuild vs history-dependent `swap_remove`/append order, no schema change, and no shared pool-order change; continuation test becomes repeated-resume determinism from one checkpoint; spec-17/spec-18 wording reconciliation and risk row added; §5.2/§5.3 and §3.4 record the rebuild behavior. |
| **F3** sample schedule rejects valid `error` checkpoints and accepts duplicates | D-12, §3.4, §5.2 accept an overdue boundary and recompute `next_sample_mcs` strictly above `max(last sample MCS, checkpoint MCS)`; §1.3/D-1 add strict-increasing consecutive sample MCS validation in the neutral reader with the state-crate test and guard-removal; new real error-checkpoint test and duplicate-sample tests added; §3.6 wording corrected to "finite". |
| **F4** reversed `adapt_mmc_rejects_a_kmc_document` expectation | §6.1 corrected: KMC job + KMC document -> `Metadata { field: "kind" }`; MMC job + KMC document -> `Binding { field: "kind" }`; both exit 12; §4.3 step 2 explanation aligned. |
| **F5** unsubstantiated job-lattice non-void-count claim | §4.3 step 3 replaces the "already implied" claim with the explicit per-particle-id count check against `job.lattice.particles` (D-19), adds the matching engine check (`ctx.job.lattice.particles` vs resumed `ctx.lattice.particles`, `ResumeMismatch { what: "particle counts" }`), and adds `adapter_rejects_lattice_particle_count_changes` (guard-removal). The derived goal still uses the resumed lattice's non-void count, now validated against the job composition. |
