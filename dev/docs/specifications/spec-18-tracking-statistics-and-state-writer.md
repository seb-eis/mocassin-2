# Spec 18 — Tracking, Statistics, and State Writer

## Purpose

Record enough information to evaluate conductivity, mobility, diffusion, correlations, local flow, and jump
barriers without storing full trajectories. Write a safe, self-describing state document that .NET and Python can
read and that Rust can resume from.

## Scope

In scope: the global, mobile, and static tracker **data contract**; the jump-histogram contract; derived transport
statistics; the statistics dump; the versioned MessagePack `.mcs` writer and reader; energy samples; save policy;
and the reader-side completion of KMC resume. Out of scope: the KMC/MMC engines (spec-16/17), collecting into
`.msr` (spec-20), and plotting (spec-21).

**Boundary with spec-16 and spec-17.** Spec-16 owns the **live** tracker values, jump-histogram recording,
accepted counts, and the KMC engine's write decision points; spec-17 owns the MMC engine's write decision points.
Spec-16 implements the data contract in this page through its `StatisticsCollector` and emits borrowed
`StateSnapshot` values. Spec-18 owns the `.mcs` schema, MessagePack writer/reader, atomic I/O, state hash, derived
statistics, and the full resume validation. The state crate does not depend on `mocassin-solver`; the
`FileStateSink` adapter that converts the snapshot lives in `mocassin-solver`.

**Implementation status.** 18A (the neutral document, codec, validation, atomic writer, and file sinks), 18B
(the solver-side `FileStateSource`/`ResumeAdapter`, `run.mcs` precedence, KMC resume continuation, and the
`prerunGoal <= totalGoal` reader check), spec 17C (the solver-side MMC resume payload, `load_mmc`/`adapt_mmc`,
continuation, and the strict increasing `energySamples` validation), and 18C (the solver-side derived transport
statistics and shared KMC/MMC statistics dump) are implemented. The Step 19A single-job KMC CLI and the Step 19B
batch supervisor consume the 18C output; spec 19B adds the additive `batch.*` events and optional `state` on
`sim.finished` without changing the 18C dump/`solver.json`/`.mcs` schemas. 19C implements the extension ABI/KMC
hooks; 19D implements the CLI MMC run/resume path, MMC extension host/hooks, and the built-in `mmcfe` extension
with `<p>-mmcfe.db`, including the additive MMC progress statistics snapshot, actual-path dump views, and
`NoSaving`/`--no-state` state-write semantics.

### Original reference

- Trackers are fractional vector accumulators:
  - **global** per `(jump collection, particle)`; every mobile path node adds its movement;
  - **mobile** one per mobile environment (all non-void particles at KMC stable-path nodes and passive path species
    included; particles matched by no active branch excluded); the original transferred identity through
    `JumpRule.TrackerOrderCode`, a per-node
    permutation derived from the chain's dynamic connector movement pairs (not by matching particle values at
    changed nodes); the clean-break compiler derives the equivalent `mobile_tracker_order` from the rule's actual
    S0->S2 endpoint flow so explicit reverse transitions get their inverse orientation;
  - **static** per `(cell, position, particle)`; every path node adds movement for its current particle.
- Jump statistics use four histograms per global tracker: raw $\sum E_i(S1)$ (including the original
  environment cluster term at each path-node centre), positive conformation $\Delta E_{conf}$, negative
  conformation $|\Delta E_{conf}|$, and total barrier including field.
- Histograms have 1000 bins, default $[0,5)$ eV, under/overflow counters, and
  `stepping_inverse = 1000/(max-min)`.
- The original logs rejected and end-unstable cycles; accepted and start-unstable data is added through the
  tracking advance.
- The original `.mcs` was a raw native buffer: a 56-byte header, 80-byte metadata block, lattice, counters,
  trackers, mapping, and 32,160-byte histograms, with no magic, version, checksum, or alignment.
- Known quirks: unaligned sections, MMC detected by `-1` offsets, 32-bit offsets capping at 2 GiB, `RawMax` not
  reset, and mobile trackers including passive species.

## Design

### 1. Tracker state

```rust
pub struct TrackerState {
    pub global: Vec<[f64; 3]>,        // fractional displacement
    pub mobile: Vec<[f64; 3]>,        // fractional displacement
    pub static_: Vec<[f64; 3]>,       // fractional displacement
    pub mobile_position: Vec<u32>,    // linear position index per mobile tracker
    pub global_models: Vec<GlobalTrackerModel>,
    pub static_models: Vec<StaticTrackerModel>,
}
```

- All displacements are fractional vectors; conversion to Cartesian happens at output.
- Global tracker index is the compiled `(collection, particle)` mapping.
- Static tracker index is `cell_index * static_per_cell + static_mapping[position][particle]`. The v1 index space is
  dense `P × (pc − 1)` per cell (`static_mapping` is the dense compiled table); this deliberately differs from the
  original sparse compiled static-tracker mapping with a `StaticTrackerMappingTable` (recorded deviation, spec-14
  D-13). The dense layout is larger in `.mcs` but does not change per-species mobile transport.
- Mobile tracker index is assigned from the job's initial-lattice classified mobile environments (spec-14 active-
  simulation mobility classification, fixed `NumberOfMobiles`); the live id-to-environment mapping updates when a
  tracked particle moves, including into a non-void immobile destination. Spec-16 owns the live values; spec-18
  owns their serialization and the resume hand-off.
- Trackers accumulate on accepted and start-unstable transitions (state advances), never on rejected, blocked, or
  skipped cycles.
- For each accepted/start-unstable path node `i`, use the **pre-state** particle and the direction's movement:
  - when the pre-state particle is mobile and `movement[i]` is non-zero, add it to the static tracker for
    `(cell, position, particle)` and to the mobile tracker id of the pre-state environment;
  - add it to the global tracker named by `tracker_order[i]` when that value is not `0xFF`;
  - the committed state change applies the rule's `mobile_tracker_order[i]` permutation afterwards, so movement
    is accumulated at the departure point and the identity's accumulator follows it.
- A rule carries two independent per-node arrays, both length `path_length`:
  - `mobile_tracker_order[i]` is the compiled **mobile identity permutation**: entry `i` is the destination path
    node that receives the pre-state identity of node `i`. The compiler derives it from the rule's actual S0->S2
    endpoint state flow in path order: occurrences of each particle symbol are paired in ascending path-node
    order, and when the endpoint multisets of individual particle ids match, occurrences of the same particle id
    are paired first so distinct charge states exchanging sites keep their identities; structural-void nodes pair
    in path order. For example, interstitialcy5 forward yields `[2,1,4,3,0]` (old node 0 -> 2, node 2 spectator
    -> 4, node 4 -> 0), its explicit reverse yields `[4,1,0,3,2]`, vehicle5 yields `[1,0,2,4,3]`, and a polaron
    charge-state exchange yields `[1,0]`. A node whose particle is unchanged is not kept in place artificially;
    its identity transfers when the state-flow permutation maps it elsewhere. Explicit reverse transitions derive
    their reversed orientation directly from their S0/S2 endpoints, and auto-generated inverse rules are derived
    from swapped endpoints. The compiled source is `CompiledJumpRule.MobileTrackerOrder` and the payload member
    is `mobile_tracker_order` (optional for legacy packages: absent state is readable but KMC state application
    fails closed with an actionable rebuild error rather than guessing from particle values).
  - `tracker_order[i]` is the compiled **global** tracker index for the pre-state particle at path node `i`,
    or `0xFF` for a node without a global tracker. It is not a mobile-id permutation index.
- Validate order codes at load: `tracker_order` length equals path length and every value is below
  `tracker_transition_count`/`global_tracker_count` or is the `0xFF` sentinel; when `mobile_tracker_order` is
  present its length equals path length, every value is below path length, and the array is a permutation of
  `0..path_length-1`. The Step 16 engine validates the same `tracker_order` and requires a valid
  `mobile_tracker_order` for KMC rules at construction (exit 12).

### 2. Jump histograms

```rust
pub struct JumpHistogram {
    pub min_ev: f64,
    pub max_ev: f64,
    pub inverse_step: f64,
    pub overflow: u64,
    pub underflow: u64,
    pub bins: Vec<u64>, // 1000 by default
}

pub struct JumpStatistics {
    pub edge: JumpHistogram,        // raw S1 contribution
    pub positive_conf: JumpHistogram,
    pub negative_conf: JumpHistogram,
    pub total: JumpHistogram,       // total barrier incl. field
    pub accepted_count: u64,        // accepted/start-unstable transitions for this global tracker
}
```

- The default range is $[0,5)$ eV, matching the original code rather than the user guide's 10 eV. It is
  configurable with `--jump-log-max-ev`; Step 19 passes the value to the Step 16 engine's
  `KmcOptions::jump_log_max_ev`, which validates it and sets every live histogram's maximum. The serialized
  `maxEv` is the effective value.
- Spec-16 owns the live recording: the attempt histograms and accepted counts are updated in the cycle. Spec-18
  serializes the values and defines the resume payload.
- Bin index is `(value - min) * inverse_step`; `< 0` increments underflow; `>= bins` increments overflow.
- Record **every energy-evaluated transition** (accepted, rejected, start/end unstable) in the attempt
  histograms, plus outcome counters. This is a deliberate improvement over rejected-only logging; the evaluation
  API exposes both attempt and accepted-jump statistics. A blocked/no-rule cycle has no energies and records no
  histogram, only the blocked counter.
- Accepted and start-unstable cycles record the barrier and increment the per-tracker accepted count.
- `NoJumpLogging` disables allocation and recording. A KMC state then carries an empty `jumpStatistics`
  array, not a missing key; the tracker arrays are still present.
- Histograms are per global tracker; blocked/no-rule cycles are counted per particle only.

### 3. Derived statistics

At each dump and at the end:

$$
\begin{aligned}
t &= \text{simulated time (s)} \\
N_s &= \text{tracked ensemble size for species/tracker } s \\
R_s &= \sum_i \mathbf{d}_i, \qquad R^2_{s,x} = \sum_i d_{i,x}^2 \\
\langle R \rangle_s &= R_s / N_s, \qquad \langle R^2 \rangle_s = R^2_s / N_s \\
D_{x,s} &= \langle R^2 \rangle_{x,s} / (2t), \quad
D_{total,s} = \frac{\langle R^2 \rangle_{x,s}+\langle R^2 \rangle_{y,s}+\langle R^2 \rangle_{z,s}}{6t} \\
u_{field,s} &= \frac{\langle R \rangle_s \cdot \hat{e}}{|\mathbf{E}|\,t} \\
\sigma_s &= u_{field,s}\, z_s\, n_s\, e \\
D_{\sigma,s} &= \frac{\sigma_s\, k_B\, T}{n_s (z_s e)^2} \\
\dot{N}_{mig,s} &= \frac{MCS_s}{t\,N_s}
\end{aligned}
$$

- $N_s$ is the tracked ensemble count, not the total lattice particle count; $MCS_s$ is the matching step count.
- $\hat{e}$ is the normalized Cartesian field direction. If $|\mathbf{E}|=0$, $t=0$, or $z_s=0$, transport
  quantities are `n/a`, not NaN. Vacancies and neutral particles are not charge carriers.
- $z_s$ is the species charge number, $e$ the elementary charge, and $n_s = N_s/V$ the species number density in
  m$^{-3}$.
- $D_{\sigma,s}$ is the per-species Nernst–Einstein coefficient; $D_{tracer,s}$ is the origin-based MSD value.
  The Haven ratio is $H_s = D_{tracer,s}/D_{\sigma,s}$.
- Report per-species and total values; never merge species silently (see
  [`../adr/0012-transport-and-msd-definitions.md`](../adr/0012-transport-and-msd-definitions.md)).
- Correlation/Onsager coefficients are evaluated by spec-20 from mobile trackers; the solver writes raw trackers.
- Do not emit `inf` or `NaN` for zero field or zero time; use `Option<f64>` / `n/a`.
- **18C implementation contract.** Species are compiled non-void particle ids `1..pc-1`, never merged. For species
  `s`, `N_s` is the number of live mobile tracker identities whose `mobile_positions[id]` environment carries
  particle `s` (never the total lattice particle count or void); `MCS_s` is `counters.per_particle[s].success`
  (not the global-tracker `accepted_count`). Mobile-tracker displacements `d_i` are converted from fractional to
  Cartesian via the row-vector cell matrix and `1e-10 m/Å`; `R_s`, `R²_s`, `<R>_s`, `<R²>_s`, `D_{x,y,z,s}` and
  `D_tracer,s = D_total,s = (MSD_x+MSD_y+MSD_z)/(6t)` use the origin-based mobile trackers. The total block sums
  only charge-carrying species (`!is_vacancy && finite z_s != 0`); neutral and vacancy species remain per-species
  with movement/diffusion/migration when `t > 0` and `n/a` charge transport. `u_field`, `sigma`, `D_sigma`, and
  `H` also require a valid positive field/time and carrier; `H` is `n/a` for a zero `D_sigma`. Constants are
  `e = 1.602176634e-19 C`, `k_B = 1.380649e-23 J/K`, `V = |det(a,b,c)|·A·B·C·1e-30 m³`; `n_s = N_s/V`.
  Every derived magnitude is guarded `Option<f64>` (`None`/`n/a` for zero/negative/non-finite time or field,
  zero/absent ensemble, zero charge, vacancy, zero denominator, or invalid volume/temperature dependency);
  `u_field` does not depend on volume or temperature, and `D_sigma` does not depend on field-time beyond its
  conductivity input. No `NaN`, `inf`, or negative zero is emitted.

### 4. Statistics output

Human-readable stdout with stable, parseable lines:

```text
<STATISTICS_DUMP>
Status => Completion               : 1000000 / 2000000 (+5.000e+001%)
Status => Pre run completion       : 100000 / 100000 (+1.000e+002%)
Cycles => Total                    : 2500000
Cycles => Success                  : 1000000
Time => Program running            : P00DT00H00M12S
Time => Completion ETA             : P00DT00H00M12S
Time => Simulated                  : +7.366583808425e+009
Time => Per cycle                  : +1.347572815534e-007
Rate => Cycle                      : +7.420749279539e+006
Rate => Mcs                        : +7.274904178674e+006
Energy => Lattice                  : +0.000000000000e+000
Probability => Norm. Factor        : +2.888856395003e+018
```

- The shared formatter lives in `mocassin-solver::statistics`; 17B's MMC `format_statistics_dump` delegates to
  it. Existing 17B/19A labels and retained numeric value tokens are preserved (retained lines add no `[unit]`
  suffix); new total/per-particle derived numeric lines append ` [unit]` after the value and use `n/a` without a
  unit. The canonical global order places `Rate => Cycle` before `Rate => Mcs` (matching the sample and 17B;
  the earlier 19A inversion is replaced). Scientific formatting is `+%.12e` with a three-digit exponent,
  percentages `+%.3e%`, ISO durations, `n/a` for unknown values, and no `NaN`/`inf`/negative zero.
- Total derived lines are `Movement => Total Tracked count`, `Movement => Total Ensemble R/R2`, `Movement =>
  Total Mean <R>/<R2>`, `Diffusion => Total D_Tracer (x,y,z)/(R^3)`, `Mobility => Total Field direction`,
  `Conductivity => Total Field direction`, `Diffusion => Total D_Sigma (R^3)`, `Haven => Total Ratio`, and
  `Migration => Total Average rate`.
- Per-particle blocks keep the 17B header `Particle => {id} {symbol} (charge {charge}) : skip ... endUnstable
  ...` and add `Particle => {id}` detail lines for `Tracked count`, `Particle density`, movement, diffusion
  `D_Tracer`, mobility, conductivity, `D_Sigma`, `Haven`, and `Migration`, with the same units. Void and MMC
  values are `n/a`; neutral/vacancy species show `n/a` only for charge transport. MMC retains its numeric
  completion ETA, has no transport values, and emits `Final => Summary` with `SIMULATED_TIME_S=n/a`; the CLI
  formatter (`from_mmc_with_paths`) reports the recorded `STATE_RUN=<p>-run.mcs` (or `null` under
  `NoSaving`/`--no-state`) and `STATE_PRERUN=null`. The library `from_mmc`/17B delegate keeps null paths for
  compatibility.
- Emit progress every ~1 % of each phase's MCSP span and at the end. The KMC engine exposes live context and
  statistics through the additive default-no-op `ProgressSink::on_statistics(KmcStatisticsSnapshot<'_>)` at the
  existing pre-run chunk and main block boundaries. The MMC engine exposes the analogous additive default-no-op
  `MmcProgressSink::on_statistics(MmcStatisticsSnapshot<'_>)` (progress + borrowed context/statistics) at block
  boundaries; the CLI tracks cadence (single MMC phase), emits the first snapshot and every +1 % relative step
  (or `SIGUSR1`), and writes one final dump. MMC `Final => Summary` uses the job `target_mcs` even when an
  extension-owned completion stops below it; MMCFE schedule progress/ETA is in MMCFE structured logs.
- A final dump includes one `Final => Summary : ERR_CODE=... STATE_FLAGS=... ABORT_REASON=... WALL_TIME_S=...
  SIMULATED_TIME_S=... STATE_RUN=... STATE_PRERUN=...` line after the existing identifier lines. It is emitted
  for `Ok` summaries (including engine-level `AlreadyCompleted`, exit 18), post-construction `engine.run` errors
  (`from_kmc_error`/`from_mmc_error`, with rates/ETA/acceptance `n/a` and the error exit code), `from_mmc`/
  `from_mmc_with_paths`, and MMC progress via `from_mmc_progress`. The pre-engine
  `InitOutcome::AlreadyCompleted` shortcut and package/context/`KmcEngine::new` failures emit no statistics dump.
- Machine-readable structured `sim.started`, `sim.progress`, and `sim.finished` events (`events-v1` fields only)
  go to stderr as JSON Lines when `--log-format json` is active; stdout remains the human statistics dump.
  Consumers select event objects by `schemaVersion`/`event` and ignore other tracing JSON lines. 18C adds no new
  event name, field, or `--json` flag; `solver.json` and `.mcs` remain unchanged. Step 19B later adds the
  additive `batch.*` events and the optional documented `state` field on `sim.finished` in the same
  `events-v1` schemaVersion 1.

### 5. MessagePack state schema

The complete schema is defined in [`data-contracts.md`](data-contracts.md). The writer serializes one `McsState`
value with `rmp-serde` in Rust and `MessagePack-CSharp` in .NET.

Top-level map:

```text
format: "mocassin.mcs"
formatVersion: 1
metadata: { ... }
lattice: bin                      // u8 per linearized position
counters: [ { particleIndex, skip, success, rejected, blocked, startUnstable, endUnstable } ]
globalTrackers: [ [f64;3] ]       // KMC only
mobileTrackers: [ [f64;3] ]       // KMC only
staticTrackers: [ [f64;3] ]       // KMC only
mobileMapping: [ u32 ]            // KMC only
jumpStatistics: [ { ... } ]       // KMC only
energySamples: [ { mcs, latticeEnergyEv, acceptedDeltaEv } ]
particlePositions: [ u32 ]        // optional diagnostics
```

- `metadata` contains solver version, model signature, job id, kind/phase, lattice size, P1 position count,
  particle count, tracker counts, cell vectors, particle charges/symbols/vacancy flags, temperature, electric
  field, cycle/MCS counts, simulated time, cumulative wall time (`wallTimeS`), normalization, lattice energy,
  flags, abort reason, seed hash, units, and optional runner information. This makes the state self-contained for
  Python analysis. `metadata.wallTimeS` is written from `StateSnapshot.wall_time_s` and restored into
  `KmcResumeState.wall_time_s`; an old state that omits the field is rejected fail-closed under ADR 0013 unless
  the owner separately approves a documented compatibility default. `metadata.prerunGoal`
  is the pre-run target and `metadata.totalGoal` is the effective **cumulative** completion target (initial rounded
  total plus pre-run overshoot); `mcsCount` is cumulative. For a pre-run state `totalGoal` is the initial rounded
  total, and the engine adds the overshoot at the reset. It is not the pre-run-plus-main sum.
- `mobileMapping[id]` is the **live** mobile id-to-environment mapping, not a sorted environment list. Its values
  are a distinct non-void subset with length `trackerCounts.mobile`, not necessarily every non-void position; it
  restores tracker identity on resume. Tracker identities follow their particles through non-void path destinations
  (including a destination whose branch is immobile, as in a stable void-donor reverse rule); only a void destination
  drops the id, and `HAS_MOBILE_TRACKER` follows live id ownership. The neutral reader and the KMC engine validate
  the distinct non-void subset/length contract; the KMC resume check does not require the live sorted set to equal
  the resumed-lattice classification, while the context cross-check compares the ascending initial-lattice
  classified environment set (`trackerCounts.mobile` is the fixed original `NumberOfMobiles`).
- `metadata.phase` is the string form of the spec-16 `StatePhase`: `Prerun -> "prerun"`, `Main -> "run"`.
- The lattice is a MessagePack `bin`; numeric arrays use native MessagePack types.
- MMC omits all KMC-only fields. `prerun.mcs` uses the same schema with `metadata.phase = "prerun"`.
- Write points are decided by spec-16 (KMC) and spec-17 (MMC): KMC `prerun.mcs` checkpoints at pre-run
  normalisation chunks; `run.mcs` intermediate writes for both KMC and MMC governed by `writeOutCount`; and one final
  main write unless `NoSaving`. The shared `writeOutCount` semantics are the number of main-run intermediate states
  (up to `N`; exactly `N` when the run has `N` distinct targets); `0` means only the final main state. A `prerun.mcs`
  checkpoint
  is a phase file, not a main-run intermediate, and is not controlled by that count. The original MMC saved at each
  block boundary independently of `WriteOutCount`; the target-based cadence is a recorded deviation (spec-17 §9).
- There is no custom header, section table, alignment, or CRC. `format` and `formatVersion` are ordinary map
  fields.
- The document is expected below 4 GiB. The writer checks encoded size against a configurable cap (default
  3.5 GiB) and fails with an actionable error instead of truncating.

### 6. Writer

1. Build `McsState` from the `StateSnapshot` (context, counters, live trackers, histograms, goals, and phase).
2. Serialize directly to a temp file in the target directory.
3. Flush and fsync, verify the size cap, then atomically rename to `run.mcs` or `prerun.mcs`.
4. Keep the previous file as `.bak` if configured; never leave a partial `.mcs`.
5. `NoSaving` skips the write but still prints statistics; the engine does not call the sink in that mode. It
   does not disable resume reads; only the CLI `--no-state` forces a fresh no-read run.
6. The collector computes SHA-256 and stores it in `results.run_state_sha256` in `.msr`; the state itself has no
   checksum.

### 7. Reader for resume

- The `mocassin-state` crate exposes the neutral `McsState` reader only. It does not depend on
  `mocassin-solver` and never names `ResumeState`/`KmcResumeState`. Step 18B implements the solver-side
  `FileStateSource`/`ResumeAdapter` in `mocassin-solver`; it consumes the decoded neutral document and builds the
  two resume values. A workspace dependency test asserts `mocassin-state` has no `mocassin-solver` dependency and
  `mocassin-solver` depends on `mocassin-state`. Step 19 wires the source into the CLI/HPC run path; 18C owns the
  derived statistics and output.
- Deserialize with `rmp_serde::from_read` or `MessagePackSerializer.Deserialize<McsState>`.
- Validate `format`, `formatVersion`, metadata, lattice length, particle indices, tracker counts, mobile mapping
  (distinct non-void subset whose length matches `trackerCounts.mobile`), histogram bin counts, finite numeric
  values, strictly increasing consecutive `energySamples` MCS values (a
  first sample at 0 is allowed; duplicates and decreasing values are rejected), and the presence of
  `metadata.wallTimeS`. An old state that omits `wallTimeS` is rejected fail-closed under ADR 0013 unless the
  owner separately approves a documented compatibility default; it is never defaulted silently.
- Verify the model signature and lattice size against the job.
- Ignore unknown fields for forward compatibility; reject unknown `format` or an unsupported `formatVersion`.
- Load the full document into memory for resume; the documented workload is bounded below 4 GiB.
- The `FileStateSource` builds the spec-14 `ResumeState` (lattice, counters, cumulative cycles/MCS, time,
  normalization, RNG, flags) and the spec-16 `KmcResumeState` (phase, cumulative pre-run/total goals, live mobile
  mapping, tracker values, histograms). Set the context `mobile_positions` cross-check to the **ascending
  initial-lattice classified mobile environment set**; pass the live `mobileMapping` to
  `KmcResumeState.mobile_positions`. The KMC engine restores identity without requiring the live set to equal the
  resumed-lattice classification; the context does not re-derive it. The stored `mcsCount` and `totalGoal` are
  cumulative.
- Prefer `run.mcs` over `prerun.mcs` when both exist; a complete `run.mcs` is `AlreadyCompleted`.
- Expose the neutral `StateReader` reusable by .NET reader tests.

### 8. Determinism and integrity

- Trackers and histograms update in fixed order in spec-16; counters use `u64`.
- The writer uses fixed field and array order. MessagePack is deterministic for the same writer, version, and
  platform; byte-identical output across C# and Rust is not required.
- Integrity comes from the `.msr` SHA-256, not a state-file container checksum.
- A malformed or truncated MessagePack document is rejected by the decoder; a semantically invalid document is
  rejected by schema validation.
- Golden fixtures freeze the canonical JSON summary and counters for a small run.
- The size cap and lattice bounds are checked before writing.

## Interfaces and contracts

- `TrackerState` and its index formulas are the contract between the engines and evaluation. Spec-16 implements the
  live updates; this page defines the values and the wire form.
- `JumpStatistics` holds four histograms per global tracker plus `accepted_count`; attempts and accepted counts are
  separate. Spec-16 records them; this page serializes them.
- `.mcs` is `format: "mocassin.mcs"`, `formatVersion: 1`, with the fields listed above and the validation rules in
  [`data-contracts.md`](data-contracts.md).
- KMC-only fields are absent in MMC states and read as empty; consumers must not infer them.
- The writer is atomic and fails closed on size-cap or I/O errors. The reader rejects unknown major versions and
  ignores unknown fields.
- `mobileMapping` is the live id-to-environment mapping over live non-void tracked environments (normally the
  classified mobile subset, but tracker-follows-particle can place an identity on a non-void immobile destination);
  the solver-side `FileStateSource` passes it to the spec-16 resume payload and uses the ascending initial-lattice
  classified mobile environment set only for the spec-14 cross-check.
- The neutral reader is `mocassin-state`; the resume adapters are `mocassin-solver`. The dependency direction is
  tested and never reversed.
- The collector, not the solver, computes and stores the state hash.
- KMC write points are spec-16's and MMC write points are spec-17's; the `writeOutCount` semantics are shared and
  this page never invents a save cadence.

## Acceptance criteria

- A single-particle random walk produces the expected origin-based MSD, diffusion, and tracker displacements.
- Per-species and total transport values use the tracked ensemble count, not total particles.
- Global trackers separate transition contributions correctly.
- Static trackers reproduce per-position flow for a simple lattice.
- Mobile trackers follow particle identity across a 3-site migration and the compiled state-flow permutations
  for spectator and explicit-reverse mechanisms (interstitialcy5 forward/reverse and vehicle5), covering `.mcs
  mobileMapping` and per-identity displacements/positions. An inert non-void species matched by no active branch is
  immobile, has no mobile tracker, and is absent from `mobileMapping`; the KMC stable-path branch instead marks
  every non-void particle at that path node mobile, and a passive species on an active path is mobile and tracked.
- Histograms bin values correctly, including underflow and overflow.
- MessagePack state files round-trip through the reader and pass semantic validation.
- KMC resume restores lattice, cumulative counters, live trackers, histograms, RNG state,
  `K_fix`/`K_norm`/`RawMax`, cumulative goals, and time, and continues identically; the live mobile mapping is not
  replaced by an ascending re-derivation, and initial-lattice goals/tracker space stay fixed even when a tracker
  identity followed a particle into an immobile non-void destination. The main `mcsCount`/`totalGoal` are
  cumulative, so a pre-run plus main run counts the overshoot once. MMC resume restores lattice, counters,
  cycles/MCS, RNG state, flags, cumulative wall time, initial-lattice goals, and energy samples and is
  deterministic from the restored state, not uninterrupted-equivalent (selection-pool member order is rebuilt;
  spec 17 17C).
- The reader (`mocassin-state`) and the solver-side `FileStateSource` hand spec-16 the live
  mapping/tracker/histogram payload and the spec-14 state separately; the state crate has no solver dependency.
- `metadata.phase` maps `Prerun -> "prerun"` and `Main -> "run"`.
- `JumpStatistics.accepted_count` round-trips.
- Corrupt or truncated state files are rejected with actionable context.
- Statistics output contains no NaN or infinity for zero-field MMC/KMC cases.
- Derived 1D/3D random walks, Nernst–Einstein/conductivity identities, per-species and carrier-total
  conductivity/Haven/migration hand calculations, and zero/neutral/vacancy/zero-field/zero-time/zero-carrier
  guards pass; pre-run↔main cadence emits progress in both phases; MMC retains numeric ETA and `n/a` transport;
  error and engine-level `AlreadyCompleted` final dumps carry the documented fields; events-v1 fixture/consumer
  filter tests pass.

## Test strategy

| Test | Assertion |
| --- | --- |
| Tracker property | Random accepted transitions preserve displacement/MSD and particle identities |
| State acceptance | Real KMC/MMC runs write `.mcs` files that .NET and Python readers parse identically |
| Trackers | Known displacement sums for global, mobile, and static trackers |
| Order code | Global indices match the compiled per-node `tracker_order`; mobile identity follows the compiled state-flow `mobile_tracker_order` permutation, including spectators, charge-state exchanges, and explicit reverse rules |
| MSD/D | Analytic 1D/3D random walk |
| Conductivity | Nernst–Einstein consistency |
| Histograms | Bin edges, underflow, overflow, attempts versus accepted |
| State round-trip | Writer → reader → identical fields |
| Species transport | Per-species and total conductivity/Haven values match hand calculations |
| Origin MSD | Tracker displacement from the initial state matches the analytic walk |
| Resume | Mid-run continuation with the live mapping; complete state is already completed |
| Reader seam | `mocassin-state` decodes only the neutral document; `FileStateSource` builds the resume values; a dependency-direction test rejects a solver dependency in the state crate |
| Write points | `prerun.mcs` chunks; `writeOutCount` main targets; final guarantee; `NoSaving` |
| Corruption | Bad MessagePack, version, array length, or size cap rejected |
| Compatibility | Unknown fields ignored; unknown format major rejected |
| MMC state | KMC-only fields absent or empty |
| Output | Statistics lines remain parseable; retained 17B/19A tokens/order, new units/per-particle blocks, final line, MMC `n/a`/numeric ETA, and pre-run+main per-phase cadence are covered |
| Derived statistics | Analytic 1D/3D origin MSD/diffusion, conductivity/Nernst–Einstein, per-species/carrier-total hand calculations, tracked ensemble counts, and every `Option`/`n/a` guard (zero time/field/charge/volume/temperature/denominator) |
| Events | Existing `sim.*` JSON Lines on `--log-format json` with consumer event filter; `events-v1` fixture/manifest current |

## Dependencies

- Depends on spec-16 for the live tracker/histogram updates, KMC write points, outcomes, and counters (spec-16
  consumes the data contract and resume payload defined here) and on spec-17 for MMC outcomes/counters and MMC write
  points; `writeOutCount` semantics are shared.
- Defines the state contract consumed by spec-19 (solver CLI), spec-20 (reader/evaluation), spec-22 (Python
  reader), and spec-29 (fuzzing).
- Uses [`data-contracts.md`](data-contracts.md) for the MessagePack schema and
  [`../adr/0010-canonical-messagepack-signatures.md`](../adr/0010-canonical-messagepack-signatures.md) for
  canonical signatures.
- Open question: whether extremely large campaigns need streamed serialization rather than the documented
  in-memory bound; the release contract is the 3.5 GiB fail-closed cap and an actionable error.

## Risks

| Risk | Mitigation |
| --- | --- |
| Tracking semantics ambiguity | Document per-tracker updates; spec-16 cycle tests; analytic tests |
| Histogram semantics differ from the original | Expose attempt and accepted data; document |
| State format bugs | Golden fixtures, `.msr` SHA-256, fuzz reader |
| Large state files | Fail-closed size cap and external compression path |
| Resume mismatch | Signature, seed hash, dimension, and live-mapping checks |
| Mobile-tracker drift | Departure-point accumulation, compiled state-flow identity permutation, live id mapping in the resume payload, spectator/explicit-reverse/identity tests |
| Mobile classification drift | Active-simulation mobility masks derived from transition branches, inert and passive-path classification tests, subset `mobileMapping` validation in both readers |
| Dense static tracker layout | Recorded v1 deviation from the original sparse mapping; dense mapping and `.mcs` round-trip tests |
| 16/18 duplication | One live owner (16) and one wire owner (18); the sink trait is the seam |
