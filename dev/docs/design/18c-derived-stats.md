# Design 18C — Derived transport statistics and statistics output

Status: **design-review, frozen before implementation.** This is a design-only change for
`change/18c-derived-stats`, based on `main` at `421d345064376735ed55cff2c3a0693f8ed4c15c` (the 17C MMC resume
merge). It adds no production code, test, fixture, or documentation beyond this note. The change declares the
`design-review` extra; the working design review is `.tmp/reviews/18c-derived-stats.md`; no committed review
record is created; this note is deleted before the merge.

Normative references: [AGENTS.md](../../../AGENTS.md); the process pages
[README](../process/README.md), [workflow](../process/workflow.md), [reviews](../process/reviews.md),
[discovery](../process/discovery.md), [codebase-design](../process/codebase-design.md),
[tdd](../process/tdd.md), and [gates](../process/gates.md);
[spec 18](../specifications/spec-18-tracking-statistics-and-state-writer.md) (all sections, especially
§1–§4, acceptance, test strategy, dependencies, risks, and the 18A/18B/18C status);
[spec 16](../specifications/spec-16-kmc-engine.md) (§5 live statistics, trackers/outcomes, §9–§11 run,
resume, write points);
[spec 17](../specifications/spec-17-mmc-engine.md) (§7 statistics and the no-time/no-field boundary);
[spec 19](../specifications/spec-19-solver-cli-hpc-and-extensions.md) and
[data contracts §5](../specifications/data-contracts.md#5-cli-contracts) (`mocassin-sim`, sharded files,
`solver.json`, and `events-v1` machine-readable events);
[ADR 0012](../adr/0012-transport-and-msd-definitions.md) (origin-based MSD and per-species transport
definitions); [spec 20](../specifications/spec-20-state-reader-and-evaluation-api.md) §4 (the future
evaluation formulas and read-only boundary); and [spec 22](../specifications/spec-22-python-analysis-api.md)
(the read-only Python boundary). The 18A, 18B, 19A, and 17C design notes are read from branch history; they
are deleted in the merged tree. The existing `mocassin-solver` and `mocassin-cli` code at `421d345` is the
implementation baseline.

## 1. Change boundary

### 1.1 Current tree facts

- `mocassin-solver::kmc::StatisticsCollector` owns the live `global`, `mobile`, and `static_` fractional
  displacement arrays and (unless `NoJumpLogging`) one `JumpStatistics` per global tracker. It exposes only
  `global()`, `mobile()`, `static_()`, and `jump_statistics()`; it already updates every tracker at the frozen
  cycle update points. The context owns the live `lattice`, `trackers.mobile_positions` (mobile id ->
  absolute environment, maintained by `rebuild_mobile_positions` on every committed state change and restored
  from the `.mcs` live mapping), per-particle counters, normalization, `time_s`, `state_flags`,
  `lattice_energy_ev`, the model particle table, cell vectors, temperature, and field settings.
- The user-facing model/context data needed by derived statistics already exists without duplication:
  `ctx.job.model.particle.{charges,symbols,is_vacancy}`, `ctx.job.model.structure.cell_vectors_ang`,
  `ctx.dimensions.{cell_count,lattice_size,pc}`, `ctx.job.settings.{temperature_k,electric_field_vm}`,
  `ctx.field_direction()`, `ctx.counters.per_particle[i].success`, and `ctx.time_s`.
- `mocassin-solver::mmc::statistics::format_statistics_dump` renders the 17B MMC dump from an `MmcSummary`, an
  `MmcStatistics`, and the context. It prints the shared global block, `n/a` for KMC-only fields, and one
  `Particle =>` line per compiled particle (including void). MMC has no tracker/histogram state, no
  simulated time, no field term, and no CLI run path (19D).
- `mocassin-cli::statistics::StatisticsWriter` renders the 19A KMC dump from `KmcProgress`/`KmcSummary` and
  state paths. `CliProgress::on_progress` filters the dump to the current ~1 % cadence plus the `SIGUSR1`
  dump flag. The 19A `KmcProgress` is `Copy` and carries no context/collector borrow; the CLI still owns the
  live `KmcEngine` before and after `engine.run(...)`, so final views can borrow `engine.context()` and
  `engine.statistics()`.
- The 19A CLI writes `<STATISTICS_DUMP>` ... `<END_STATISTICS_DUMP>` to the stdout sinks
  (`<p>-stdout.log` and the process stdout/`--stdout` copy), structured logs to the stderr sinks
  (`<p>-stderr.log` and the process stderr/`--log-file` copy), and `solver.json` atomically. `--log-format
  json` currently emits tracing JSON records only; the `events-v1` `sim.started`/`sim.progress`/`sim.finished`
  events are defined in [data contracts §5.5](../specifications/data-contracts.md#55-machine-readable-events)
  but are not emitted yet. `tests/contracts/events-v1.jsonl` is currently the build-only sequence and its
  `contracts/manifest.json` fixture item is still `status: "planned"`; 18C updates that fixture evidence and
  fixture status while leaving the event schema/fields unchanged (§1.5, §5.6).
- The state contract's raw trackers, histograms, counters, metadata, and `solver.json` fields already contain
  every value needed for future evaluation. No derived value is currently computed or printed anywhere in
  the solver or CLI.
- 18C is the only remaining spec-18 slice. 19B batch/HPC, 19C extensions, 19D CLI MMC run/resume and MMCFE,
  spec 20/21/22 evaluation/readers/plots, spec 25C, and spec 29 fuzzing remain unimplemented.

### 1.2 In scope (18C)

- A new pure `mocassin-solver::statistics` module: derived-statistics types and calculation over the live
  KMC context and `StatisticsCollector`, SI constants, volume and fractional-to-Cartesian conversion, and a
  shared `<STATISTICS_DUMP>` formatter used by KMC and MMC.
- Per-species and total KMC values: tracked ensemble count, matching per-particle MCS count, ensemble
  first/second moments, per-axis and origin-based total diffusion, field mobility, conductivity,
  Nernst–Einstein coefficient, Haven ratio, and migration rate, with explicit `Option<f64>`/`n/a` guards for
  zero time/field/charge/neutral/vacancy/absent ensembles.
- The extended human statistics dump: existing 19A/17B lines retained, per-species and total derived lines
  with units, per-particle detail blocks, and a final `ERR_CODE`/state-flags/abort/wall/simulated/output-paths
  line. The MMC formatter delegates to the same shared display rules and renders KMC-only values as `n/a`.
- The live KMC statistics-output hook: an additive default method on `kmc::ProgressSink` that receives a
  borrowed snapshot of the progress value, context, and collector at the existing pre-run chunk and main
  block boundaries. The CLI's existing ~1 % cadence and `SIGUSR1` filter move from `on_progress` to that
  snapshot callback; the final dump is emitted after `run` returns (including a final error dump when a
  context exists).
- Structured `sim.started`/`sim.progress`/`sim.finished` JSON Lines events on the existing stderr/log sinks
  when `--log-format json` is active, using the existing `events-v1` fields. No new event name or field is
  introduced.
- Tests for every formula, guard, boundary, dump line, cadence hook, and event, plus the affected
  specification/architecture/reference documentation.

### 1.3 Deferred, with the slices that own them

| Deferred slice | What it still owns |
| --- | --- |
| **19B batch/HPC** | `batch`, worker pools, `--parallel`, `--fail-fast`, `--continue-on-error`, `--json`, exit 5, and SLURM/PBS/MPI wrappers. 18C emits the already-contracted events only under the existing `--log-format json`; it adds no `--json` flag and no batch path. |
| **19C extensions and MMCFE** | Extension ABI/loading/trust boundary, `--extension`, exit 17, MMCFE annealing/histograms/resume, and `mmcfe.db`. |
| **19D CLI MMC run/resume** | Wiring the MMC engine, `load_mmc`, `adapt_mmc`, `MmcFileStateSink`, prefixed MMC files, MMC `solver.json`, and MMC CLI run output. 18C only extends the shared MMC formatter used by 17B tests; the 19A CLI still rejects an MMC run with exit 10. |
| **25C simulations editor** | Simulation editing and the GUI run UI. |
| **spec 20/21/22 readers, evaluation, plots, Python** | .NET/Python `.mcs` readers, `mocassin collect`, `.msr`, evaluation APIs, shared formula test vectors, correlation/Onsager, static-tracking output, transition mobility, jump-histogram tables, and plotting. Those consumers recompute from the raw trackers using the same definitions; 18C writes no derived values into `.mcs`. |
| **spec 29 fuzzing** | Adversarial decoder fuzz targets and broader parity campaign. 18C keeps targeted formula/dump tests. |
| **`.mcs` / `.msr` / `.msl` / `solver.json` changes** | Any schema, wire, field, validation, canonical-signature, or summary-shape change. None is made here. |
| **Odd/broken-input policy beyond the context invariant** | Context/resume validation already guarantees finite tracker values and a permutation mobile mapping; 18C adds defensive non-finite/`Option` guards but does not add new state-validation rules. |

### 1.4 Why one reviewable change

The derived formulas have no usable evidence without the dump formatter and the live hook, and the formatter
cannot prove per-species/total values without the calculation and the CLI/MMC wiring. Splitting them would
either land dead public types/formatters or ship a dump whose numbers cannot be checked. The change is bounded
to one new solver statistics module (pure calculation plus shared formatter), one additive
`ProgressSink::on_statistics` hook, a thin delegation from the existing MMC formatter, and the CLI's
statistics/event writer. It touches no engine cycle physics, no tracker update rule, no state writer/reader,
no `.mcs` schema, no `solver.json` field, no package format, and no dependency. Every new behaviour crosses
one of three named seams: the pure `derive_statistics`/`StatisticsDump` API, the KMC `ProgressSink` snapshot
seam, or the CLI's stdout/stderr writer.

### 1.5 Planned implementation paths and documentation edits

- New solver module:
  `src/rust/crates/mocassin-solver/src/statistics/{mod.rs,derive.rs,format.rs}` and `pub mod statistics;` in
  `src/rust/crates/mocassin-solver/src/lib.rs`.
- Solver hooks/delegation: edit
  `src/rust/crates/mocassin-solver/src/kmc/{progress.rs,engine.rs}` (snapshot type/default method/call sites),
  `src/rust/crates/mocassin-solver/src/mmc/statistics.rs` (delegate the existing
  `format_statistics_dump` signature to the shared formatter), and re-export the minimal public types where
  the existing module layout expects them.
- CLI output: edit `src/rust/crates/mocassin-cli/src/statistics.rs` (use the solver formatter, build views,
  move cadence/SIGUSR1 filtering to the snapshot callback, final/error dumps), `src/rust/crates/mocassin-cli/src/run.rs`
  (wire the hook and final dump/events); add `src/rust/crates/mocassin-cli/src/events.rs` for the existing
  `sim.*` JSON Lines events and declare it in `main.rs`.
- Tests:
  new `tests/derived_statistics.rs`, `tests/statistics_dump.rs`, `tests/statistics_hook.rs` in
  `mocassin-solver`; extend `tests/mmc_statistics.rs`; new/extended `mocassin-cli` tests in `tests/run.rs`,
  `tests/signals.rs`, `tests/cli.rs`, and focused unit tests in `src/rust/crates/mocassin-cli/src/statistics.rs`
  and `src/rust/crates/mocassin-solver/src/statistics/{derive.rs,format.rs}`.
- Documentation at implementation:
  - Normative: [spec 18](../specifications/spec-18-tracking-statistics-and-state-writer.md) (status, §3
    exact formulas/sources/guards/carrier-total definition, §4 output grammar/cadence/final line/events,
    acceptance, test strategy, dependencies), [spec 17](../specifications/spec-17-mmc-engine.md) (status and
    §7 shared formatter/n-a extension), [spec 19](../specifications/spec-19-solver-cli-hpc-and-extensions.md)
    (status and logging/statistics output), [data contracts](../specifications/data-contracts.md) §5.2/§5.5
    (18C implemented in the 19A KMC path; consumer event-filter rule; no schema change),
    [specifications README](../specifications/README.md) implementation-boundary paragraph (18C becomes implemented),
    root [README.md](../../../README.md) status/current-state rows, and [AGENTS.md](../../../AGENTS.md)
    current state.
  - Development: [solver-architecture](../development/solver-architecture.md) and
    [code-structure](../development/code-structure.md) for the `statistics/` module and output flow.
  - Published: `docs/reference/cli.md` solver run/logging section for the extended dump, final line, and
    JSON Lines events.
- Contract fixture update at implementation: append a real `sim.started`/`sim.progress`/`sim.finished`
  sequence to `tests/contracts/events-v1.jsonl` (leaving the existing build sequence and the single
  `build.finished` intact), set the `events-v1` fixture entry in `contracts/manifest.json` to
  `status: "current"`, `step: "18"`, and regenerate `contracts/generated/fixtures/descriptors.json` with
  `python3 tools/contracts/generate.py`. The events schema/fields and manifest event descriptors do not
  change; existing .NET `EventsFixtureTests` remain green and validate the added `sim.*` lines.
- No new dependency is added. The solver statistics module uses only `core`/`std`; the CLI already depends
  on `serde_json` for `solver.json` and reuses it for the existing event objects. No ADR is needed: the
  scientific definitions are already settled in ADR 0012 and spec 18; the exact carrier-total policy and
  output grammar are written into spec 18 §3/§4 as the normative contract for spec-20/22 recomputation.

## 2. Settled decisions

| # | Decision |
| --- | --- |
| D-1 | **Species are compiled particle ids, never merged.** A per-species ensemble `s` is one non-void compiled particle index `1..pc-1`. Void (`0`), vacancies (`is_vacancy[s]`), and neutral particles (`z_s == 0`) keep their own output blocks; they are never summed into another species. |
| D-2 | **The tracked ensemble is the mobile identity set.** For species `s`, `N_s` is the number of mobile tracker ids whose live environment carries particle `s` (`ctx.trackers.mobile_positions[id]` -> `ctx.lattice.particle(env) == s`), never the total lattice environment count, never including void or other species, and never `ctx.counters.mcs`. |
| D-3 | **Per-particle displacements come from mobile trackers.** `StatisticsCollector::mobile()[id]` is the origin-based fractional displacement of that tracked identity; `global` trackers remain the per-(transition, particle) sum for spec-20, and `static_` remains per-site flow for spec-20. 18C does not duplicate or re-derive live tracking. |
| D-4 | **`MCS_s` is the matching per-particle success counter.** `MCS_s = ctx.counters.per_particle[s].success` (accepted state advances, matching the 16/17 counter and the original per-particle `McsCount`). `JumpStatistics::accepted_count` (per global tracker, includes accepted and start-unstable, and counts each path-node tracker) is a distinct jump-statistic field and is not substituted for `MCS_s`. |
| D-5 | **Total transport is the charge-carrier ensemble.** The total block sums only charge-carrying species `C = {s in 1..pc : !is_vacancy[s] && z_s != 0 && z_s finite}`. Per-species diffusion/movement/migration remain available for neutral and vacancy species when time and `N_s` are positive. This keeps `sigma_total`, `D_sigma,total`, and `H_total` mutually consistent as defined by ADR 0012 and keeps "total" from silently mixing non-carriers into conductivity. |
| D-6 | **SI units and exact constants at output.** Fractional vectors become Cartesian ångström through the row-vector cell matrix, then metres via `1e-10`; cell volume in m³ uses `|det(a,b,c)| * A*B*C * 1e-30`; `e = 1.602176634e-19 C`, `k_B = 1.380649e-23 J/K`, temperature is `job.settings.temperature_k`, and simulated time is `ctx.time_s`. No other unit conversion is hidden. |
| D-7 | **Every derived magnitude is `Option<f64>` with `n/a` rendering.** Each guard removes only the values that depend on it (the exact per-formula rows and guard matrix are normative): zero/negative/non-finite time, zero/non-finite field, zero charge, vacancy, zero ensemble count, zero denominators, invalid volume, non-positive temperature, and any non-finite intermediate produce `None` for their dependent values; the formatter emits `n/a`. No `NaN`, `inf`, `-inf`, or `-0` token is ever emitted. |
| D-8 | **`D_total,s` and `D_tracer,s` are one origin-based scalar.** `D_{x,y,z,s}` are axis values `MSD_axis/(2t)`; `D_total,s = D_tracer,s = (MSD_x+MSD_y+MSD_z)/(6t)` using the same origin-based mobile-tracker displacements. The spec-18 formula `D_total,s` and the bullet name `D_tracer,s` therefore name the same number. |
| D-9 | **One shared formatter owns the dump grammar.** `mocassin-solver::statistics` owns the label/value/unit/scientific formatting and both KMC and MMC views; `mmc::format_statistics_dump` keeps its signature and delegates. CLI `StatisticsWriter` owns only sink I/O and CLI-only state paths/final exit code; it does not duplicate label or number formatting. |
| D-10 | **Live statistics share moves through one additive hook.** `kmc::ProgressSink` gains a default `on_statistics(&mut self, KmcStatisticsSnapshot<'_>)`; the engine invokes it at the same pre-run chunk/main block boundaries as `on_progress`, with borrowed progress/context/collector. Existing progress sinks compile unchanged; `run_cycle` and the engine run loop stay allocation-free (the snapshot is a stack struct of references and the default method is a no-op). |
| D-11 | **Cadence is per phase and stays 19A-compatible within each phase.** The CLI keys cadence by `KmcPhase`, records the phase-start `mcs` and resets the percentage baseline on every Prerun↔Main transition, then emits when the phase-relative integer percent advances by at least 1 or the `SIGUSR1` flag is set; it always writes one final dump. Engine boundaries remain the existing ~1 % pre-run chunks and main blocks; no new timer, state-write point, or progress event is added. |
| D-12 | **The final line is one parseable key/value line on every constructed-engine terminal dump.** A `Final => Summary` line carries `ERR_CODE`, `STATE_FLAGS`, `ABORT_REASON`, `WALL_TIME_S`, `SIMULATED_TIME_S`, `STATE_RUN`, and `STATE_PRERUN`; the existing 19A `ERR_CODE =>`/`ABORT_REASON =>`/`STATE_* =>` lines remain for compatibility. It is emitted for `Ok` summaries (including engine-level `AlreadyCompleted`) and post-construction `Err` error dumps, and by `from_mmc` (`SIMULATED_TIME_S=n/a`, `STATE_RUN=null`, `STATE_PRERUN=null`). The pre-engine `InitOutcome::AlreadyCompleted` shortcut, package/context initialization failures, and `KmcEngine::new` failures have no context/statistics dump and emit only `solver.json`/logs. |
| D-13 | **Streams stay separated.** The human dump remains stdout/`<p>-stdout.log` (+ `--stdout` copy); tracing logs and the existing `sim.*` events remain stderr/`<p>-stderr.log` (+ `--log-file` copy); `solver.json` remains the machine-readable run summary. No stdout JSON event, no new flag, and no `solver.json` field. |
| D-14 | **Events use only the existing `events-v1` contract.** When `--log-format json` is active and the shard/log stream exists, the CLI writes `sim.started`, `sim.progress`, and `sim.finished` objects with only the already-documented required/optional fields (`jobId`, `mcs`, `target`, `rate`, `exitCode`, `abortReason`, `wallTimeS`) to the structured stderr sink. `--log-format human` emits no event objects; `--json` remains 19B. The event schema/descriptors and fixture JSONL lines are updated as evidence without adding a new event or field; events-v1 consumers filter lines by the presence of `schemaVersion`/`event` so tracing JSON lines in the same stream are ignored. |
| D-15 | **MMC never fabricates transport.** MMC passes `derived = None`; all per-species/total movement, diffusion, mobility, conductivity, D_sigma, Haven, migration, density, count, and KMC-only time/field lines are `n/a`; MMC lattice energy, mean energy, samples, acceptance rate, completion ETA, counters, abort reason/exit code, and break warnings stay numeric exactly as in 17B. `from_mmc` emits the shared end marker and `Final => Summary` with `SIMULATED_TIME_S=n/a` and null state paths. 17B run/sink semantics are unchanged. |
| D-16 | **No schema/wire/state-contract change.** `StatisticsCollector`, `SimulationContext`, `KmcProgress`, `KmcSummary`, `MmcProgress`, `MmcSummary`, `MmcStatistics`, `StateSnapshot`, `MmcStateSnapshot`, `solver.json`, `.mcs`, and `mocassin-state` keep their existing fields and bytes. The only public shape additions are the new statistics module and the default `ProgressSink::on_statistics` method/snapshot type. |

## 3. Derived-statistics contract

### 3.1 Inputs, constants, and coordinate conversion

The pure entry point is
`mocassin_solver::statistics::derive_statistics(context: &SimulationContext, statistics: &StatisticsCollector) -> DerivedStatistics`.
It reads only existing state; it allocates its result, never mutates the context/collector, and is not called
in the cycle loop. For KMC the input data are:

- `t = ctx.time_s` seconds; `T = ctx.job.settings.temperature_k` kelvin;
  `E = ctx.job.settings.electric_field_vm` V/m; `e_hat = ctx.field_direction()` (normalized Cartesian
  direction; validated by the package reader when `E > 0`).
- `cell = ctx.job.model.structure.cell_vectors_ang` rows `a`, `b`, `c` in ångström;
  `volume_m3 = |a · (b × c)| * cell_count * 1e-30`, where `cell_count = ctx.dimensions.cell_count() = A*B*C`.
- `mobile_positions = ctx.trackers.mobile_positions` (live id -> absolute environment);
  `mobile_values = statistics.mobile()` (fractional cumulative displacement per id).
- Per compiled particle `s in 0..pc`: `z_s = ctx.job.model.particle.charges[s]`, symbol
  `ctx.job.model.particle.symbols[s]`, `vacancy_s = ctx.job.model.particle.is_vacancy[s]`.
- Per-particle counters `ctx.counters.per_particle[s]`; `MCS_s = success`.

Constants in the statistics module:

```text
ELEMENTARY_CHARGE_C   = 1.602_176_634e-19       // C
BOLTZMANN_J_PER_K     = 1.380_649e-23           // J/K
ANGSTROM_TO_M         = 1.0e-10                 // m/Å
CUBIC_ANGSTROM_TO_M3  = 1.0e-30                 // m³/Å³
```

Fractional-to-Cartesian conversion uses the same row-vector convention as the package writer/validator and
the original solver:

```text
cartesian_m[axis] = (f[0]*cell[0][axis] + f[1]*cell[1][axis] + f[2]*cell[2][axis]) * ANGSTROM_TO_M
                     for axis in {x, y, z}
```

All per-ensemble sums iterate mobile ids in ascending id order for deterministic summation. If any input
component is non-finite, the affected magnitude is `None` (never propagated as `NaN`/`inf`).

### 3.2 Species and tracked ensembles

- Particle id `0` is void and is not a tracked species. Ids `1..pc-1` are separate species. There is no
  species merge and no implicit total over "all atoms".
- For each non-void species `s`, the tracked ensemble is the set
  `M_s = { id in 0..mobile_positions.len() : particle(mobile_positions[id]) == s }`.
  Because the mobile id follows the particle identity through `apply_state_change`/resume, the live particle
  at `mobile_positions[id]` identifies the owner of `mobile_values[id]`.
- `N_s = |M_s|` (u64). It is the tracked ensemble count, **not** `ctx.dimensions.environment_count()`, not
  the count of all lattice particles, and not the number of non-void sites of other species. Voids are
  excluded by construction; a non-void species with no present occurrence has `N_s = 0`.
- For each `id in M_s`, let `d_i = convert(mobile_values[id])` in metres (fractional tracker displacement,
  origin-based from the initial/reset state).
- Define the species aggregates:

```text
R_s        = Σ_{id in M_s} d_i                         // [m], vector
R2_s       = [ Σ d_i,x², Σ d_i,y², Σ d_i,z² ]          // [m²], component-wise sum of squares
<R>_s      = R_s / N_s                                 // [m], vector; n/a when N_s = 0
<R²>_s     = R2_s / N_s                                // [m²], per-axis means; n/a when N_s = 0
```

`R²_s` is not `|R_s|²` and not a time-lagged MSD; it is the sum of squared origin displacements of the
tracked identities, so `<R²>_s` is the origin-based mean squared displacement per axis. `MCS_s` is the
per-particle success counter (§2 D-4). The per-species density is `n_s = N_s / V` in m^-3, with
`V = volume_m3`; `n_s = 0` for `N_s = 0` when `V` is valid.

### 3.3 Per-species formulas, sources, and units

For a species `s`, `carrier(s)` means `!vacancy_s && z_s.is_finite() && z_s != 0.0`; `valid_time` means
`t.is_finite() && t > 0.0`; `valid_field` means `E.is_finite() && E > 0.0 && e_hat` is finite;
`valid_volume` means `volume_m3.is_finite() && volume_m3 > 0.0`.

| Output | Formula | Source(s) | Unit | `Some` requires |
| --- | --- | --- | --- | --- |
| `N_s` | `|M_s|` | live `mobile_positions` + `lattice.particle` | count (u64) | always (0 allowed) |
| `MCS_s` | `per_particle[s].success` | context counters | count (u64) | always (0 allowed) |
| `n_s` | `N_s / V` | count + cell volume | m^-3 | valid volume |
| `R_s` | `Σ d_i` | mobile trackers of `s`, converted | m (vector) | `N_s > 0` and finite conversion (void: `None`) |
| `R²_s` | `[Σ d_i,x², Σ d_i,y², Σ d_i,z²]` | same | m² (vector) | same |
| `<R>_s` | `R_s / N_s` | `R_s`, `N_s` | m (vector) | `N_s > 0`, `R_s` finite |
| `<R²>_s` | `R²_s / N_s` | `R²_s`, `N_s` | m² (vector) | `N_s > 0`, `R²_s` finite |
| `D_{x,s}` (and y, z) | `<R²>_{axis,s} / (2 t)` | `<R²>_s`, `t` | m²/s | `N_s > 0`, valid time, finite |
| `D_{total,s} = D_{tracer,s}` | `<R²>_{x,s}+<R²>_{y,s}+<R²>_{z,s}` over `(6 t)` | `<R²>_s`, `t` | m²/s | `N_s > 0`, valid time, finite |
| `u_field,s` | `(<R>_s · e_hat) / (E t)` | `<R>_s`, field, `t` | m²/(V·s) | `carrier(s)`, `N_s > 0`, valid field/time, finite |
| `sigma_s` | `u_field,s * z_s * n_s * e` | `u_field,s`, `z_s`, `n_s`, constants | S/m | `carrier(s)`, `u_field,s` Some, `n_s` finite, finite result |
| `D_sigma,s` | `sigma_s * k_B * T / (n_s * (z_s e)²)` | `sigma_s`, `T`, `n_s`, `z_s`, constants | m²/s | `carrier(s)`, `sigma_s` Some, `n_s > 0`, `T > 0` finite, denominator > 0 finite |
| `H_s` | `D_tracer,s / D_sigma,s` | `D_tracer,s`, `D_sigma,s` | dimensionless (`1`) | both Some, `D_sigma,s != 0.0`, finite result |
| `migration_rate_s` | `MCS_s / (t N_s)` | `MCS_s`, `t`, `N_s` | Hz (s^-1) | `N_s > 0`, valid time, finite |

The simulation time `t` and field `E` are reported/used as context; they are not part of the per-species
value type except through the guarded results. `D_{x,s}` etc. are output for every species whenever time and
`N_s` allow, including neutral and vacancy species. `u_field,s`, `sigma_s`, `D_sigma,s`, and `H_s` are
charge-transport values and are `None` (`n/a`) for neutral/vacancy species and for zero/absent field/time.

### 3.4 Total ensemble formulas

Define the charge-carrier total ensemble `C` as species `s in 1..pc` with `carrier(s)` (non-vacancy,
finite non-zero `z_s`). Aggregate only over `C`:

```text
N_total     = Σ_{s in C} N_s
MCS_total   = Σ_{s in C} MCS_s
R_total     = Σ_{s in C} R_s
R2_total    = Σ_{s in C} R2_s
<R>_total   = R_total / N_total
<R²>_total  = R2_total / N_total
D_x,total   = <R²>_{x,total} / (2 t), likewise y/z
D_tracer,total = D_total,total = (<R²>_x + <R²>_y + <R²>_z) / (6 t)
u_field,total  = (<R>_total · e_hat) / (E t)
sigma_total    = Σ_{s in C} sigma_s                     // over species present with a valid sigma
D_sigma,total  = sigma_total * k_B * T / Σ_{s in C} (n_s * (z_s e)²)
H_total        = D_tracer,total / D_sigma,total
migration_rate_total = MCS_total / (t N_total)
```

Total movement/moments/first-moment/field mobility use the same guards as the species values with `N_total`
replacing `N_s` and `carrier` already implicit. When `N_total == 0` (no carrier species present), the total
tracked count is the u64 `0` and is printed as `0`, while `R_total`, `R2_total`, means, diffusion, mobility,
conductivity, D_sigma, Haven, and migration are all `None` (`n/a`) because their denominators are zero.
`sigma_total` is `None` if field/time are invalid, if `N_total == 0`, or if any present carrier species has
`sigma_s = None` (defensive; ordinarily all present carriers have finite sigma for a valid field/time).
Absent carrier species (`N_s = 0`) contribute zero and do not force `n/a`. `D_sigma,total` additionally
requires a finite positive denominator `Σ n_s (z_s e)²`; `H_total` requires both terms and a non-zero
`D_sigma,total`; `migration_rate_total` requires valid time and `N_total > 0`. Neutral/vacancy species never
enter `C`, so the total conductivity and Haven denominator are not diluted by non-carriers; their
per-species blocks still report movement, diffusion, migration, and charge/counters. `u_field,total` depends
only on `<R>_total`, field, and time, not on volume or temperature.

### 3.5 `Option<f64>` / `n/a` rules (no NaN/inf)

Every derived per-species/total `f64` is `Option<f64>` and is `Some` only when its table row's condition
holds **and** the computed value is finite. `None` renders as `n/a`. The exact guard matrix:

| Condition | Affected values |
| --- | --- |
| `t <= 0` or non-finite (fresh KMC start, MMC, or invalid time) | `D_x/y/z`, `D_total/tracer`, `u_field`, `sigma`, `D_sigma`, `H`, `migration_rate` are `None`; `R/R²/means` may still be reported for KMC when `N_s > 0` and trackers are valid. |
| `E <= 0` or non-finite, or invalid direction (zero-field KMC, MMC) | `u_field`, `sigma`, `D_sigma`, `H` are `None`; diffusion and migration remain defined when time/`N_s` are positive. |
| `z_s == 0` or non-finite, or `is_vacancy[s]` | `u_field,s`, `sigma_s`, `D_sigma,s`, `H_s` are `None` for that species; the species does not enter `C` or total transport. Diffusion/movement/migration still report per species. |
| `N_s == 0` (absent non-void species), or `N_total == 0` | `R/R²/means/D/u/sigma/D_sigma/H/migration` are `None` for that ensemble (the formatter reports `n/a`), except `Movement => Total Tracked count` is `0` for KMC; density is `0` when volume is valid for a non-void absent species. |
| Void particle id `0` | Every derived detail is `None`/`n/a` (including `Tracked count`); only its header counters are printed. |
| `D_sigma == 0.0` or non-finite when computing `H` | `H = None` (`n/a`), never `inf`/`0÷0`; `D_sigma` itself may be `Some(0.0)`. |
| invalid cell volume (`|det|` zero/non-finite) | `n_s`/density is `None`; per-species `sigma_s`, `D_sigma,s`, `H_s` are `None`; total `sigma_total`, `D_sigma,total`, `H_total` are `None` when they require density. `u_field,s` and `u_field,total` remain `Some` when their own field/time/carrier guards hold (volume is not an input to field mobility); movement, diffusion, and migration remain defined. |
| non-positive or non-finite temperature | `D_sigma,s` and `D_sigma,total` (and `H_s`/`H_total` that depend on them) are `None`; `u_field,s`/`u_field,total`, `sigma_s`/`sigma_total`, movement, diffusion, and migration remain unaffected (temperature is not an input to field mobility or conductivity). Context validation already rejects valid packages with non-singular cells and positive temperature. |
| any intermediate non-finite (`R`, `R²`, `D`, dot product, denominator, division) | that value is `None`; nothing is formatted from a non-finite f64. |

`Some(0.0)` is valid and is rendered `+0.000000000000e+000` (negative zero normalized to positive zero).
The formatter adds a final defensive `is_finite()` check: a non-finite value is never printed, even if a
caller constructs a `StatisticsDump` with a bad field.

### 3.6 Worked hand-check example

For one carrier species `s` with `z_s = +2`, two tracked particles with Cartesian displacements
`d_1 = d_2 = (+a, 0, 0)` m at time `t > 0`, field `E` along `+x`, volume `V`, temperature `T`:

- `N_s = 2`, `R_s = (2a, 0, 0)`, `R²_s = (2a², 0, 0)`, `<R>_s = (a, 0, 0)`,
  `<R²>_s = (a², 0, 0)`;
- `D_{x,s} = a²/(2t)`, `D_{y,s}=D_{z,s}=0`, `D_total,s = D_tracer,s = a²/(6t)`;
- `u_field,s = a/(E t)`, `n_s = 2/V`, `sigma_s = (a/(E t)) * (2) * (2/V) * e = 4 a e/(E t V)`;
- `D_sigma,s = sigma_s * k_B T / ((2/V) * (2e)²) = a k_B T/(2 E t e)` when denominators are non-zero;
- `H_s = D_tracer,s / D_sigma,s`, and `migration_rate_s = MCS_s/(2t)`.

If `d_1 = (+a,0,0)` and `d_2 = (-a,0,0)`, `R_s = 0`, `R²_s = (2a²,0,0)`, `D_tracer,s = a²/(6t)`,
`u_field,s = 0`, `sigma_s = 0`, `D_sigma,s = 0`, and `H_s = n/a` (zero denominator). These vectors and
identities are the independent test oracles in §7.1.

## 4. KMC vs MMC boundary

- **KMC** owns the live `StatisticsCollector` (global/mobile/static trackers and optional histograms), live
  per-particle counters, simulated time, normalization, and field normalization. `derive_statistics` computes
  the per-species/total values in §3 from those live values at the dump/format boundary; it does not alter
  `StatisticsCollector` or add fields to `SimulationContext`.
- **MMC** has no simulated time, no field term, no trackers, and no histograms (`ctx.time_s = 0`, tracker
  index space empty, `MmcStatistics` has energy samples and aggregate counters only). The MMC formatter calls
  the shared formatter with `derived = None`; all KMC-derived lines and per-particle detail values render
  `n/a`. MMC still prints its existing lattice energy, mean lattice energy, energy sample count, acceptance
  rate, completion ETA (retained numeric 17B calculation, §5.2), per-particle counters, abort reason/exit
  code, break-guard warnings, the shared `<STATISTICS_DUMP>`/`<END_STATISTICS_DUMP>` framing, and the
  `Final => Summary` line (§5.4).
- **No divergence in formatting:** one formatter implementation owns labels, ordering, units, scientific
  formatting, and `n/a` rendering. `mmc::statistics::format_statistics_dump` keeps its public signature and
  delegates to `statistics::StatisticsDump::mmc(...)`; the 17B tests continue to exercise the same seam.
  No MMC engine/run/sink/progress semantics change, and the 19A CLI still rejects an MMC run with exit 10
  (19D wires its output through the same formatter).
- **No KMC-only values on MMC:** the shared formatter never reads `time_s` as a valid MMC time (MMC passes
  `simulated_time = None`), and `derived = None` prevents any tracker calculation on MMC. An MMC dump contains
  no `NaN`, `inf`, or numeric transport value; its final summary line uses `SIMULATED_TIME_S=n/a`,
  `STATE_RUN=null`, and `STATE_PRERUN=null`.

## 5. Output contract

### 5.1 Dump framing, line grammar, and scientific formatting

Every dump is a single block:

```text
<STATISTICS_DUMP>
<label padded to 35 columns>: <value>
...
<END_STATISTICS_DUMP>
```

- A line is `label` (exactly the existing labels for retained lines; new labels are stable and contain no
  colon), padded with spaces to 35 columns when shorter, then `: `, then the value. A parser can split the
  first `: ` after a label; existing scripts matching `label: value` keep working.
- Existing 17B/19A line labels, padding, and **retained numeric value tokens** are preserved byte-for-byte:
  retained lines do not gain a ` [unit]` suffix (units in the §5.2 table are documentation for those lines).
  New total-derived and per-particle-detail numeric lines append ` [unit]` after the value. `<END_STATISTICS_DUMP>`
  is emitted by both KMC and MMC (MMC previously ended after its last `Particle =>` line; the frame is
  additive and parseable).
- Numeric formatting is the 17B/19A convention: finite `f64` is `{value:+.12e}` with the exponent padded to
  at least three digits (`+5.000000000000e-001`, `+0.000000000000e+000`, `+1.234567890123e+004`); percentages
  are `{percent:+.3e}%` with the same padded exponent (`+5.000e+001%`); `-0.0` is normalized to `+0.0`.
  Integers are plain decimal without padding. Durations are `P{days:02}DT{hours:02}H{minutes:02}M{seconds:02}S`.
- An absent/undefined numeric value is the single token `n/a` (no unit suffix after `n/a`). On new derived
  lines a numeric value appends ` [unit]` after the number/vector. Vectors are three space-separated
  scientific numbers in `x y z` order before the unit (for example
  `+1.000000000000e+000 +0.000000000000e+000 +0.000000000000e+000 [m]`). Units use ASCII forms: `m`, `m^2`,
  `m^3`, `m^-3`, `s`, `Hz`, `eV`, `S m^-1`, `m^2 s^-1`, `m^2 V^-1 s^-1`, `1` (dimensionless ratio). The
  `Final => Summary` key/value tokens carry their units in the key names (`WALL_TIME_S`, `SIMULATED_TIME_S`)
  and no bracket suffix. No line contains `NaN`, `nan`, `inf`, or `Infinity`.
- Canonical global line order is the exact order of the §5.2 table: status, cycles, time, rate (Cycle then
  Mcs then Acceptance), energy, probability, abort, warnings, 19A final identifier lines, then total derived
  lines, per-particle blocks in ascending compiled particle id (including id `0` void), and the final summary
  line only on a final dump. Label-based parsers remain compatible; the 19A `Rate => Mcs` before
  `Rate => Cycle` ordering is replaced by the canonical `Rate => Cycle` before `Rate => Mcs` order (matching
  the spec-18 sample and 17B) and pinned by a formatter test. Progress dumps omit `Final => Summary`.

### 5.2 Global lines and labels

Retained lines (identical labels/padding and exact existing value tokens to 17B/19A; no `[unit]` suffix is
appended to these retained values; the unit column documents their fixed semantics and the canonical order is
this table's order):

| Label | Value / unit (documented, not suffixed) | KMC source | MMC source |
| --- | --- | --- | --- |
| `Status => Completion` | `mcs / goal (percent)` or `n/a` | progress/summary `mcs`, `goal` | `mcs / target_mcs` |
| `Status => Pre run completion` | `mcs / pre_run (percent)` or `n/a` | pre-run goal; `n/a` when no pre-run | `n/a` |
| `Cycles => Total` | integer | `cycles` | `cycles` |
| `Cycles => Success` | integer | `mcs` | `mcs` |
| `Time => Program running` | ISO duration | `wall_time_s` | `wall_time_s` |
| `Time => Completion ETA` | ISO duration or `n/a` | `eta_s` | `if mcs_rate > 0 { iso((target_mcs - mcs)/mcs_rate) } else { n/a }` (17B numeric ETA retained) |
| `Time => Simulated` | seconds or `n/a` | `simulated_time_s` when finite (including `0`) else `n/a` | `n/a` |
| `Time => Per cycle` | seconds or `n/a` | `1/cycle_rate` when finite positive | `n/a` |
| `Rate => Cycle` | Hz | `cycle_rate` | `cycle_rate` |
| `Rate => Mcs` | Hz | `mcs_rate` | `mcs_rate` |
| `Rate => Acceptance` | percent or `n/a` | `n/a` | `acceptance_rate` |
| `Energy => Lattice` | eV | `context.lattice_energy_ev` | `summary.lattice_energy_ev` |
| `Energy => Mean lattice` | eV or `n/a` | `n/a` (no KMC sample series in 18C) | `summary.mean_lattice_energy_ev` |
| `Energy => Samples` | integer or `n/a` | `n/a` | `summary.energy_sample_count` |
| `Probability => Norm. Factor` | dimensionless or `n/a` | `k_norm` | `n/a` |
| `Probability => Raw Max` | dimensionless or `n/a` | `raw_max` | `n/a` |
| `Abort => Reason` | abort/phase string | summary/progress reason | `summary.abort.reason()` |
| `Abort => Exit code` | integer or `n/a` | final exit code; `n/a` during progress | exit code |
| `Warnings => Break guards` | integer | `0`/`n/a` | `summary.break_warnings` |
| `ERR_CODE =>` | decimal code or `pending` | final exit code / `pending` during progress | `summary.exit_code().code()` |
| `ABORT_REASON =>` | abort reason string | reason / `running` or `prerun` during progress | `summary.abort.reason()` |
| `STATE_RUN =>` | relative path or `null` | CLI state paths | `null` |
| `STATE_PRERUN =>` | relative path or `null` | CLI state paths | `null` |

`Time => Simulated` and `Time => Per cycle` retain the existing 17B/19A labels; KMC prints the numeric
scientific seconds (existing 19A behavior) and MMC prints `n/a` (existing 17B behavior). `Rate => Cycle`
precedes `Rate => Mcs` in the shared canonical order (17B/spec-18 sample; the 19A inversion is replaced).
MMC keeps its existing numeric completion ETA from `summary.mcs_rate` and remaining `target_mcs - mcs`; 17B's
`P00DT00H00M37S` test value is pinned. `Energy => Mean lattice`/`Energy => Samples`/`Rate => Acceptance`/
`Probability => Raw Max` are emitted by the shared formatter for both modes with `n/a` where the mode has no
value, so the global block has one stable shape.

New total derived lines (all KMC values; all `n/a` for MMC), with exact labels and units:

| Label | Value / unit | Formula/source |
| --- | --- | --- |
| `Movement => Total Tracked count` | integer (KMC, `0` when `N_total == 0`) or `n/a` (MMC) | `N_total` (§3.4) |
| `Movement => Total Ensemble R` | vector `[m]` | `R_total` |
| `Movement => Total Ensemble R2` | vector `[m^2]` | `R2_total` |
| `Movement => Total Mean <R>` | vector `[m]` | `<R>_total` |
| `Movement => Total Mean <R2>` | vector `[m^2]` | `<R²>_total` |
| `Diffusion => Total D_Tracer (x,y,z)` | vector `[m^2 s^-1]` | `D_{x,y,z,total}` |
| `Diffusion => Total D_Tracer (R^3)` | scalar `[m^2 s^-1]` | `D_tracer,total` |
| `Mobility => Total Field direction` | scalar `[m^2 V^-1 s^-1]` | `u_field,total` |
| `Conductivity => Total Field direction` | scalar `[S m^-1]` | `sigma_total` |
| `Diffusion => Total D_Sigma (R^3)` | scalar `[m^2 s^-1]` | `D_sigma,total` |
| `Haven => Total Ratio` | scalar `[1]` | `H_total` |
| `Migration => Total Average rate` | scalar `[Hz]` | `migration_rate_total` |

### 5.3 Per-particle blocks

For every compiled particle id in ascending order (including id `0` void), the existing header line is kept
byte-for-byte from 17B (so existing scripts and tests keep matching):

```text
Particle => {id} {symbol} (charge {charge}) : skip {skip} success {success} rejected {rejected} blocked {blocked} startUnstable {start_unstable} endUnstable {end_unstable}
```

It carries the id, symbol, charge number, and all six cycle counters. Follow it with detail lines, all using
`Particle => {id} ` as the prefix:

| Label after `Particle => {id} ` | Value / unit | KMC source | MMC |
| --- | --- | --- | --- |
| `Tracked count` | integer (`0` for absent non-void species) or `n/a` (void) | `N_s` | `n/a` |
| `Particle density` | scalar `[m^-3]` or `n/a` | `N_s/V` (void `n/a`) | `n/a` |
| `Movement => Ensemble R` | vector `[m]` | `R_s` | `n/a` |
| `Movement => Ensemble R2` | vector `[m^2]` | `R²_s` | `n/a` |
| `Movement => Mean <R>` | vector `[m]` | `<R>_s` | `n/a` |
| `Movement => Mean <R2>` | vector `[m^2]` | `<R²>_s` | `n/a` |
| `Diffusion => D_Tracer (x,y,z)` | vector `[m^2 s^-1]` | `D_{x,y,z,s}` | `n/a` |
| `Diffusion => D_Tracer (R^3)` | scalar `[m^2 s^-1]` | `D_tracer,s` (equals `D_total,s`) | `n/a` |
| `Mobility => Field direction` | scalar `[m^2 V^-1 s^-1]` | `u_field,s` | `n/a` |
| `Conductivity => Field direction` | scalar `[S m^-1]` | `sigma_s` | `n/a` |
| `Diffusion => D_Sigma (R^3)` | scalar `[m^2 s^-1]` | `D_sigma,s` | `n/a` |
| `Haven => Ratio` | scalar `[1]` | `H_s` | `n/a` |
| `Migration => Average rate` | scalar `[Hz]` | `migration_rate_s` | `n/a` |

The scalar `D_Sigma` line is the spec-18 Nernst–Einstein coefficient; no per-axis `D_Sigma` is invented
because spec-18/ADR 0012 define the scalar relation. A neutral or vacancy species shows `n/a` on the five
charge-transport lines while still showing movement/diffusion/migration. Void has `Tracked count` and all
detail values `n/a`; its header counters are still printed.

### 5.4 Final line

Only on a final dump (not progress dumps), after the per-particle blocks and before
`<END_STATISTICS_DUMP>`, emit one key/value line:

```text
Final => Summary                   : ERR_CODE={exit_code} STATE_FLAGS={u64} ABORT_REASON={reason} WALL_TIME_S={scientific|n/a} SIMULATED_TIME_S={scientific|n/a} STATE_RUN={path|null} STATE_PRERUN={path|null}
```

- `ERR_CODE` is the decimal solver exit code; `STATE_FLAGS` is `context.state_flags` in decimal;
  `ABORT_REASON` is the same vocabulary as `.mcs`/`solver.json` (`completed`, `equilibrium`, `timeLimit`,
  `rateLimit`, `cancelled`, `error`, or `running`/`prerun` only if a non-final view is formatted); 
  `WALL_TIME_S` is cumulative wall time in seconds (scientific), `SIMULATED_TIME_S` is KMC `ctx.time_s`
  (scientific) or `n/a` for MMC/non-finite; `STATE_RUN`/`STATE_PRERUN` are the CLI's relative state names
  or `null`. Path tokens are bare file names with no whitespace; `ABORT_REASON`/`null` are bare tokens, so
  the line parses by splitting the value on single spaces and `=`.
- The existing `ERR_CODE =>`, `ABORT_REASON =>`, `STATE_RUN =>`, and `STATE_PRERUN =>` lines remain above it
  for 19A compatibility. The final line is emitted by `from_mmc` (with `SIMULATED_TIME_S=n/a`,
  `STATE_RUN=null`, `STATE_PRERUN=null`) and by any CLI final dump for an `Ok` summary (completion, limit
  abort, cancellation, or engine-level `AlreadyCompleted`) or a post-construction `Err` error.
- **Already-completed seam:** `InitOutcome::AlreadyCompleted` is returned by `SimulationContext::initialize`
  before a runtime context, `StatisticsCollector`, or engine exists; it writes only `solver.json`/logs (no
  `STATISTICS_DUMP`, matching 19A). `KmcEngine::run` can also return an `Ok` `KmcSummary` with
  `KmcAbort::AlreadyCompleted` when the context/engine exists; that path uses `from_kmc_final` and emits the
  final dump with `ERR_CODE=18` and `ABORT_REASON=completed`.
- **Error seam:** package/load/context-initialization failures and `KmcEngine::new` failures occur before
  both an engine and a statistics collector exist; they emit no statistics dump, only `solver.json`/stderr.
  A `KmcEngine::run` error after construction uses `StatisticsDump::from_kmc_error` (§6.1) with header sources:
  `exit_code = error.exit_code().code()`, `abort_reason = "error"`, `state_flags = context.state_flags`,
  `cycles = context.counters.cycles`, `mcs = context.counters.mcs`, `wall_time_s` from CLI invocation
  elapsed, `simulated_time_s = context.time_s`, `lattice_energy_ev = context.lattice_energy_ev`,
  `k_norm = context.normalization.k_norm`, `raw_max = context.normalization.raw_max`, derived values from
  `derive_statistics(context, statistics)`, and paths from the CLI's recorded state snapshot. Its phase is
  `Prerun` when `context.job.settings.flags.contains(SolverJobFlags::USE_PRERUN) && context.job.settings.pre_run_mcsp > 0 && context.counters.mcs < context.goals.prerun`, otherwise `Main` (matching the engine's
  pre-run condition so `pre_run_mcsp > 0` without `USE_PRERUN` is a main run); the status goal is
  `context.goals.prerun` in the pre-run phase and, in the main phase, `context.goals.total` when the pre-run
  flag is active or `round_up_100(context.goals.main)` otherwise (the same initial-total rule as the engine;
  the effective post-reset overshoot total is not available from `KmcError`).
  Rates, ETA, per-cycle time, acceptance, mean lattice energy, and sample count are `n/a` on an error dump.
  The final line reports `ERR_CODE`, `STATE_FLAGS`, `ABORT_REASON=error`, `WALL_TIME_S`,
  `SIMULATED_TIME_S=context.time_s` (scientific or `n/a` if non-finite), and the recorded state paths.

### 5.5 Cadence and live hook

- **Engine hook:** `mocassin-solver::kmc::ProgressSink` gains:

```rust
pub struct KmcStatisticsSnapshot<'a> {
    pub progress: &'a KmcProgress,
    pub context: &'a SimulationContext,
    pub statistics: &'a StatisticsCollector,
}

pub trait ProgressSink {
    fn on_progress(&mut self, progress: &KmcProgress);
    fn on_statistics(&mut self, _snapshot: KmcStatisticsSnapshot<'_>) {} // default no-op
    fn on_finish(&mut self, summary: &KmcSummary);
}
```

  `KmcEngine::run` calls `on_statistics` immediately after each existing `on_progress` call at the pre-run
  chunk boundary and the main block boundary (the same places that already produce ~1 % attempt blocks and
  drive 17B/19A progress). It constructs only the stack snapshot of borrowed references; no engine cycle code
  changes, no state-write call changes, and `NoopProgress`/legacy sinks stay allocation-free (the run-loop
  allocation test remains zero-allocation with the default no-op method). `on_finish` is unchanged.
- **CLI per-phase cadence:** `CliProgress` implements `on_statistics`, not `on_progress`, as the dump trigger.
  It owns a small cadence state keyed by `KmcPhase`:

  ```text
  phase: Option<KmcPhase>       // resets on every Prerun <-> Main transition
  phase_start_mcs: u64          // first snapshot mcs observed in that phase
  last_percent: Option<u64>     // phase-relative integer percent last emitted
  ```

  On a snapshot, if `phase != Some(progress.phase)`, set `phase`, set `phase_start_mcs = progress.mcs`, and
  set `last_percent = None`. Then let `span = progress.goal.saturating_sub(phase_start_mcs)`. The
  phase-relative percent is `100` when `span == 0`, else
  `min(100, (progress.mcs.saturating_sub(phase_start_mcs)).saturating_mul(100) / span)` using checked/saturating
  u64 arithmetic. Emit when `last_percent.is_none()`, `percent >= last_percent + 1`, or the `SIGUSR1` dump flag
  is set; on emit update `last_percent = Some(percent)` and write both the human dump and (when JSON logging is
  active) the `sim.progress` event. The first snapshot of each phase always emits. This resets the baseline at
  the pre-run reset so main-phase `mcs` (cumulative) is measured relative to the main-phase start and emits at
  ~1 % of the remaining main goal instead of being suppressed by the pre-run's 100 %. It emits ~1 % of each
  phase's MCSP span at the existing pre-run-chunk/main-block boundaries; no new timer, state-save point, or
  engine boundary exists. `NoSaving` still prints because the hook is independent of `StateSink`;
  `NoJumpLogging` still yields all derived values because tracker values still update.
- **Final dumps:** after `engine.run` returns, the CLI writes one final dump for `Ok(summary)` (including
  engine-level `AlreadyCompleted`) or for a post-construction `Err(error)` via `from_kmc_error`. The
  `InitOutcome::AlreadyCompleted` shortcut and pre-engine failures emit no statistics dump (§5.4).
- **MMC:** 17B keeps its own `MmcProgressSink`/`MmcStateSink` semantics; its shared formatter is called by
  `format_statistics_dump` (and will be wired to 19D's MMC progress sink later). No MMC hook is added now.

### 5.6 Stream and structured-event separation

- **stdout stream:** `<p>-stdout.log`, process stdout, and an optional `--stdout` copy receive only the human
  `<STATISTICS_DUMP>` blocks (progress, `SIGUSR1`, final). The human dump never goes to stderr or
  `<p>-stderr.log`.
- **stderr stream:** `<p>-stderr.log`, process stderr, and an optional `--log-file` copy receive the tracing
  human/JSON logs. When `--log-format json` is active, the CLI also writes existing `events-v1` JSON Lines
  objects to that same structured stream: `sim.started` (`schemaVersion=1,event,jobId`), `sim.progress`
  (`jobId,mcs,target,rate`) on the same per-phase ~1 %/dump cadence as the human dump (including both pre-run
  and main phases), and `sim.finished` (`jobId,exitCode,abortReason,wallTimeS`) once at the end for every
  outcome after the shard/log stream exists. Event lines are compact one-line JSON written through the
  existing `SharedWriter` sinks; tracing JSON records remain in the same stream, and both are valid JSON
  lines. Events-v1 consumers select lines carrying `schemaVersion` and `event` and ignore the other JSON log
  records; this filter rule is written into data-contracts §5.5 and asserted by the CLI test. No new event
  name or field is added; `events-v1` schema/event descriptors are unchanged. `--log-format human` emits no
  event JSON. The `events-v1` fixture gains a valid `sim.started`/`sim.progress`/`sim.finished` sequence and
  its manifest fixture entry becomes `status: "current"`, `step: "18"` (§1.5).
- **`solver.json`:** unchanged. It already carries `exitCode`, `abortReason`, `wallTimeS`,
  `simulatedTimeS`, `state.run`/`state.prerun`, `seedHash`, `counters`, `error`, and `createdUtc`; 18C adds
  no derived fields or schema version change. Event write failures are best-effort like the existing log
  writer and do not abort the physics; `solver.json` remains authoritative, matching 19A.
- **State files:** unchanged. `.mcs` keeps raw trackers/histograms and metadata; spec 20/22 recompute the
  same derived definitions from them. No `.mcs` field, validation rule, or byte layout changes.

## 6. Implementation seams and ownership

### 6.1 New `mocassin-solver::statistics` module

```rust
// src/rust/crates/mocassin-solver/src/statistics/mod.rs (re-exports and public contract)
pub mod derive;
pub mod format;

pub const ELEMENTARY_CHARGE_C: f64 = 1.602_176_634e-19;
pub const BOLTZMANN_J_PER_K: f64 = 1.380_649e-23;
pub const ANGSTROM_TO_M: f64 = 1.0e-10;
pub const CUBIC_ANGSTROM_TO_M3: f64 = 1.0e-30;

pub struct EnsembleStatistics { /* §3 fields, all derived f64 Option<f64>, counts u64 */ }
pub struct SpeciesStatistics {
    pub particle_id: u8,
    pub charge: f64,
    pub is_vacancy: bool,
    pub density_m3: Option<f64>,
    pub ensemble: EnsembleStatistics,
}
pub struct DerivedStatistics {
    pub time_s: f64,
    pub volume_m3: Option<f64>,
    pub species: Vec<SpeciesStatistics>, // index == compiled particle id, length pc; id 0 all None
    pub total: EnsembleStatistics,       // charge-carrier total (§3.4)
}
pub struct OutputPaths<'a> {
    pub run: Option<&'a str>,
    pub prerun: Option<&'a str>,
}
pub struct StatisticsDump<'a> { /* header fields + context + Option<&DerivedStatistics> + paths + final */ }

impl<'a> StatisticsDump<'a> {
    pub fn from_kmc_progress(progress: &KmcProgress, context: &SimulationContext,
                             statistics: &StatisticsCollector, derived: &DerivedStatistics,
                             paths: OutputPaths<'a>) -> Self;
    pub fn from_kmc_final(summary: &KmcSummary, context: &SimulationContext,
                          statistics: &StatisticsCollector, derived: &DerivedStatistics,
                          paths: OutputPaths<'a>, exit_code: i32) -> Self;
    pub fn from_kmc_error(error: &KmcError, context: &SimulationContext,
                          statistics: &StatisticsCollector, wall_time_s: f64,
                          paths: OutputPaths<'a>) -> Self;
    pub fn from_mmc(summary: &MmcSummary, statistics: &MmcStatistics,
                    context: &SimulationContext) -> Self;
    pub fn format(&self) -> String;
}

pub fn derive_statistics(context: &SimulationContext, statistics: &StatisticsCollector)
    -> DerivedStatistics;
```

- `derive.rs` owns constants, conversion, species partitioning in ascending mobile id order, volume, formulas,
  and every `Option`/finiteness guard. It is pure over `&SimulationContext` and `&StatisticsCollector` and
  returns `DerivedStatistics`; no global state or file I/O. Missing/out-of-range mobile tracking entries are
  defensively skipped rather than panicking (normal context/resume invariants guarantee a permutation).
- `format.rs` owns label/value formatting (35-column labels, `+%.12e` with three-digit exponent, `+%.3e%`,
  `n/a`, bare `[unit]` suffix on new derived lines only, vector formatting, ISO duration,
  `<STATISTICS_DUMP>`/`<END_STATISTICS_DUMP>`, per-particle blocks, and `Final => Summary`). It formats only
  from the `StatisticsDump` view; it does no I/O and does not read live state directly.
  `StatisticsDump::from_mmc` sets `derived=None`, `simulated_time=None`, `paths=None`, and MMC-available
  fields, and emits `Final => Summary` with `SIMULATED_TIME_S=n/a` and null state paths. `from_kmc_progress`
  / `from_kmc_final` / `from_kmc_error` set the KMC fields; `from_kmc_error` uses the header-source rules in
  §5.4 (`KmcError::exit_code`, `"error"` reason, context counts/time/energy/normalization/state flags, CLI
  wall time, derived statistics, and recorded paths; rates/ETA/acceptance/mean/samples `n/a`).
- **Ownership:** KMC owns live tracker/histogram/counter updates (16) and emits the borrowed snapshot at its
  boundaries; 18C's statistics module owns derived computation and display grammar; MMC owns its 17B summary/
  statistics and calls the shared formatter; the CLI owns process streams, cadence filtering, state-path
  strings, exit codes, and the event sink adapter. There is no second tracker store and no duplicated formula.

### 6.2 KMC hook and CLI adapter

- `kmc/progress.rs` adds `KmcStatisticsSnapshot` and the default `on_statistics` method. `kmc/engine.rs`
  constructs it at the two existing `progress.on_progress(...)` call sites (pre-run chunk and main block)
  immediately after the progress callback. `kmc/mod.rs` re-exports the snapshot type. Existing `ProgressSink`
  implementations (`RecordingProgress`, `NoopProgress`, `CancelAtPreRunGoal`, CLI) compile unchanged except
  for the CLI adding `on_statistics`.
- `CliProgress` receives the snapshot; the existing `StatisticsWriter::write_progress` signature changes to
  accept the snapshot (or a borrowed view) and state paths, derives over `snapshot.context`/
  `snapshot.statistics`, and formats with the solver formatter. `CliProgress::on_progress` keeps only the
  existing debug `tracing::debug!` progress record. The dump cadence flag/last-percent state moves unchanged
  into `on_statistics`.
- `run.rs` keeps a `SharedWriter` clone for the event sink before installing the tracing subscriber; it
  emits `sim.started` after the shard/log streams are ready, `sim.progress` from the accepted per-phase dump
  cadence, and `sim.finished` on every terminal path after streams exist. For `Ok(summary)` final dumps,
  `run.rs` has `summary`, `engine.context()`, and `engine.statistics()` and builds `from_kmc_final` with
  `state_snapshot(&state)`; for `Err(error)` from `engine.run`, it has `error`, `engine.context()`,
  `engine.statistics()`, `started.elapsed()`, and `state_snapshot(&state)` and builds `from_kmc_error`.
  `InitOutcome::AlreadyCompleted` (no context/collector), context-initialization failures, and
  `KmcEngine::new` failures write no statistics dump; `solver.json`/stderr and exit mapping are unchanged.
  The CLI's `--stdout`/`--log-file` tee behavior and path validation are unchanged.

### 6.3 What does not change

- `StatisticsCollector`: no new fields/methods needed beyond its existing accessors; derived calculations
  read `mobile()` and context counters/lattice/mapping. `global()`/`static_()` remain untouched for spec-20.
- `SimulationContext`: no new fields; all inputs are existing public fields/accessors. `time_s`,
  `state_flags`, `lattice_energy_ev`, `counters`, `trackers.mobile_positions`, model/settings/energy
  accessors are already sufficient.
- `KmcProgress`, `KmcSummary`, `KmcOptions`, `StateSnapshot`, `StateSink`, `MmcProgress`, `MmcSummary`,
  `MmcStatistics`, `MmcStateSnapshot`, `MmcStateSink`: no field or semantic changes. (The new default
  `ProgressSink` method is the only public trait addition; its snapshot is a borrowed stack view.)
- `solver.json`, `StatePaths`, `events-v1` schema/event fields (only the fixture sequence and manifest fixture
  status/step descriptor are updated), `.mcs` schema/reader/writer, `mocassin-state`, `.msl`, `mocassin-msl`,
  and package/compiler code: unchanged. No new dependency in any crate.

## 7. Tests, focused commands, and guard-removal evidence

### 7.1 Solver tests

New `src/rust/crates/mocassin-solver/tests/derived_statistics.rs` (public `derive_statistics` seam; tests
build real `SimulationContext`/`StatisticsCollector` values through the existing engine/resume helpers so the
test uses the same interface as production, not private fields):

- `analytic_1d_random_walk_msd_and_diffusion` — explicit origin displacements along `x` (known `N_s`, known
  `Σx`, `Σx²`) match `R`, `R²`, `<R²>`, `D_x = <R²>_x/(2t)`, `D_y = D_z = 0`,
  `D_total = D_tracer = <R²>_x/(6t)` and `migration_rate = MCS_s/(tN_s)` against literal hand numbers.
- `analytic_3d_random_walk_msd_and_diffusion` — asymmetric 3D displacements with known per-axis sums and
  radial sum; checks all three axis `D` values, the `/(6t)` total, and that `R²` is a sum of squared
  displacements (not `|R|²` and not a time-lagged value).
- `conductivity_matches_nernst_einstein_identity` — a charged species in a field matches hand-calculated
  `u = (<R>·ê)/(E t)`, `σ = u z n e`, `D_sigma = σ k_B T/(n (z e)²)`, and `H = D_tracer/D_sigma` within
  floating tolerance; asserts the identity `D_sigma = u k_B T/(z e)` for a non-zero denominator.
- `per_species_and_total_conductivity_and_haven_match_hand_calculation` — two charge species with distinct
  charges, counts, displacements and MCS; checks each species separately, `σ_total = Σσ_s`,
  `D_sigma,total = σ_total k_B T / Σ n_s(z_s e)²`, `H_total`, and total migration; proves species are not
  merged.
- `tracked_ensemble_count_is_not_total_particle_count` — lattice with void plus two species; `N_s` equals
  the mobile identities of each species, not `environment_count`, not total non-void, not the other species,
  and density uses `N_s/V`; an absent species has `N_s = 0` and `n/a` ratios.
- `origin_msd_uses_origin_cumulative_mobile_displacements` — a known multi-step/particle displacement set
  produced by the real KMC mobile trackers matches the hand origin-based MSD/diffusion, and changing only
  `global`/`static_` values does not change the per-species result (mobile trackers are the source).
- `neutral_and_vacancy_species_have_na_transport_but_tracer_values` — `z_s = 0` and `is_vacancy = true`
  species have `None` field mobility/conductivity/D_sigma/Haven but `Some` movement/diffusion/migration when
  `t > 0`; the carrier total excludes them; void id `0` is all `None`.
- `zero_time_and_zero_field_return_none_never_nan_or_inf` — fresh `t = 0` gives `None` for time-dependent
  values even with non-zero trackers; zero field with `t > 0` preserves diffusion/migration and gives `None`
  for field mobility/conductivity/D_sigma/Haven; scans every `Option<f64>` for finite values.
- `zero_tracked_count_and_zero_charge_denominator_are_na` — `N_s = 0`, zero `D_sigma` with non-zero
  `D_tracer` (Haven guard), and zero density never divide by zero; all results are `None` not `NaN`/`inf`.
- `zero_carrier_system_reports_total_count_zero_and_na_ratios` — a system whose only present species are
  neutral/vacancy has `N_total = 0`; `Movement => Total Tracked count` formats `0`, while total R/R²/means/
  diffusion/mobility/conductivity/D_sigma/Haven/migration are `None` (`n/a`).
- `invalid_volume_keeps_field_mobility_but_removes_density_and_conductivity` — a degenerate cell volume
  removes density/sigma/D_sigma/Haven while keeping field mobility, diffusion, and migration.
- `non_positive_temperature_removes_nernst_einstein_and_haven_only` — zero and negative temperature remove
  D_sigma/Haven while keeping field mobility, conductivity, diffusion, and migration.

New `src/rust/crates/mocassin-solver/tests/statistics_dump.rs` (shared formatter seam):

- `kmc_dump_contains_extended_lines_units_and_per_particle_blocks` — checks `<STATISTICS_DUMP>`/
  `<END_STATISTICS_DUMP>`, every total label/unit, per-particle header byte-for-byte, detail labels/units,
  `n/a` for absent/neutral/void cases, and stable ordering by particle id.
- `scientific_formatting_matches_17b_19a_conventions` — exact `+%.12e`/three-digit exponent/percent/ISO/
  `n/a` strings and `-0.0` normalization.
- `final_line_reports_exit_code_state_flags_abort_wall_simulated_and_paths` — parses the `Final => Summary`
  key/value tokens for completion and a limit view, including `STATE_RUN`/`STATE_PRERUN` `null`/path.
- `kmc_error_dump_reports_error_headers_and_state` — `from_kmc_error` with a public `KmcError` emits
  `ERR_CODE=error.exit_code`, `ABORT_REASON=error`, context cycles/MCS/time/energy/normalization/state
  flags, derived/per-particle blocks, rates/ETA/acceptance/mean/samples `n/a`, and the final summary line.
- `kmc_error_phase_ignores_prerun_goal_without_use_prerun_flag` — a main run with `pre_run_mcsp > 0` but no
  `USE_PRERUN` flag is labelled Main; with the flag and MCS below the pre-run goal it is labelled Prerun.
- `engine_already_completed_summary_emits_exit_18_final_dump` — `from_kmc_final` with
  `KmcAbort::AlreadyCompleted` emits `ERR_CODE=18` and `ABORT_REASON=completed` in the final summary line.
- `progress_dump_omits_final_line_and_reports_pending_exit_code` — progress view has `ERR_CODE => pending`,
  phase abort reason, and no `Final => Summary`.
- `mmc_statistics_dump_uses_na_for_kmc_derived_values` — 17B MMC view emits all derived/per-particle lines
  as `n/a`, retains lattice/mean/samples/acceptance/counters/abort/break-warning values, has the end marker,
  has the `Final => Summary` line with `SIMULATED_TIME_S=n/a` and null paths, and contains no `NaN`/`inf`/`nan`.
- `mmc_statistics_dump_preserves_numeric_completion_eta` — the 17B synthetic MMC summary still prints the
  numeric `Time => Completion ETA` (`P00DT00H00M37S` for `mcs=50`, `target=200`, `mcs_rate=4`), not `n/a`.
- `retained_lines_keep_value_tokens_and_canonical_order` — retained 17B/19A numeric lines have no `[unit]`
  suffix, `Rate => Cycle` precedes `Rate => Mcs` (the 19A inversion is replaced), and the canonical table
  order is asserted.
- `zero_field_kmc_dump_contains_no_nan_or_inf` — zero-field KMC view has numeric diffusion/migration,
  `n/a` for charge transport, and no non-finite token anywhere in the formatted string.

New `src/rust/crates/mocassin-solver/tests/statistics_hook.rs` (KMC engine seam):

- `progress_sink_receives_live_context_and_statistics_at_every_progress_boundary` — a recording sink
  implements `on_statistics` and asserts one snapshot per `on_progress` call in pre-run and main phases,
  with live context/collector matching `engine.context()`/`engine.statistics()` and derivable values; the
  default no-op sinks still compile and receive no observable side effect.
- `statistics_hook_does_not_change_state_writes_or_pre_run_reset` — state-write count/reasons and
  `NoSaving` behavior match the 16/18 baseline; `NoJumpLogging` still yields derived transport values; the
  engine run loop allocation test remains zero-allocation with the no-op sink.
- `derived_statistics_reflect_live_counters_and_mcs_not_global_tracker_counts` — `MCS_s` follows the
  per-particle success counter, distinct from `JumpStatistics.accepted_count` and global counters.

Update `src/rust/crates/mocassin-solver/tests/mmc_statistics.rs` (existing 17B tests retained; add checks
for the shared end marker/final line/new `n/a` lines without weakening the existing exact 17B strings).

### 7.2 CLI tests

Extend `src/rust/crates/mocassin-cli/tests/run.rs`:

- `kmc_stdout_log_contains_derived_transport_per_particle_blocks_and_final_line` — real tuned KMC run;
  `<p>-stdout.log` has the extended labels/units, per-particle blocks, `Final => Summary` with
  `ERR_CODE=0`, `STATE_FLAGS`, `ABORT_REASON=completed`, `STATE_RUN=0001-run.mcs`, `STATE_PRERUN=null`, no
  `NaN`/`inf`; `solver.json` still has the unchanged required fields and no extra derived fields.
- `zero_field_kmc_stdout_has_no_nan_or_inf_and_uses_na_for_transport` — mutated zero-field job; stdout log
  has `n/a` for mobility/conductivity/D_sigma/Haven and no non-finite token; solver.json exit 0.
- `stdout_dump_emits_progress_and_final_blocks_for_a_longer_run` — asserts at least one progress dump and a
  final dump with `<END_STATISTICS_DUMP>`; final line only in the final block.
- `pre_run_and_main_phases_each_emit_progress_dumps_and_sim_progress_events` — run a job with
  `pre_run_mcsp > 0` (a tuned 19A package or the default ceria fixture) to completion; read
  `0001-run.mcs` metadata for `prerun_goal`/`total_goal`; assert the stdout log contains both a pre-run
  progress block (`ERR_CODE => pending`, `Status => Completion : n/a`) and at least one main progress block
  (`ERR_CODE => pending`, numeric `Status => Completion`) before the final dump; with `--log-format json`
  assert `sim.progress` events include one with `target == prerun_goal` and at least one non-final event with
  `target == total_goal` before `sim.finished`. This is the F-1 regression test for the pre-run reset.
- `structured_json_lines_events_are_written_only_to_stderr_when_log_format_json` — solver with
  `--log-format json`; every stderr/`0001-stderr.log` line parses as JSON; event selection filters lines
  carrying `schemaVersion`/`event` and asserts `sim.started`, `sim.progress` (required `jobId,mcs,target`),
  and `sim.finished` (required `jobId,exitCode,abortReason,wallTimeS`) with `schemaVersion=1`; other tracing
  JSON lines without `event` are ignored; stdout log contains only human dump blocks; default human run
  emits no event lines; existing `"message":"job loaded"` tracing JSON still present; solver.json unchanged.
- `final_error_dump_reports_error_exit_and_state_flags` — induce an `engine.run` error after engine
  construction (e.g. a rejected/symlinked state target causing `KmcError::StateSink`, or another public
  post-construction run error) and assert `from_kmc_error` produced a final dump with
  `ERR_CODE`/`ABORT_REASON=error`, state flags, wall/simulated times, derived blocks, and the recorded state
  path tokens; no dump is expected for package/context/`KmcEngine::new` failures or the
  `InitOutcome::AlreadyCompleted` shortcut (existing package/init failure tests remain dump-free).
- `completed_prefixed_rerun_writes_no_new_statistics_dump` — after a completed run, rerun the same job
  (exit 18 via `InitOutcome::AlreadyCompleted`); assert the stdout log gains no new `<STATISTICS_DUMP>`/
  `Final => Summary` block while `solver.json` is refreshed as before.

Extend `src/rust/crates/mocassin-cli/tests/signals.rs` and `tests/cli.rs`:

- `sigusr1_dumps_extended_statistics_and_final_cancelled_dump` — existing SIGUSR1 test checks the dump has
  the extended labels/per-particle blocks and the cancelled final dump carries `ERR_CODE=15` and a final
  summary line.
- `sigint_and_sigterm_final_dump_reports_cancelled` — graceful signal path final line `ABORT_REASON=cancelled`
  and `ERR_CODE=15`.
- Existing `--log-format json` test remains green (`"message":"job loaded"` still present).

Unit tests in `src/rust/crates/mocassin-cli/src/statistics.rs`:

- `dump_cadence_emits_on_each_one_percent_step_and_on_dump_flag` — pure cadence decision over known
  phase `(mcs, goal)` sequences for one phase: first callback, each +1 % integer step, suppressed repeated
  callback, consumed `SIGUSR1` flag, zero-span guard, and forced final.
- `dump_cadence_resets_at_phase_transition_and_emits_main_progress` — pre-run snapshots reach ~100 %, then
  a Main snapshot with cumulative `mcs` emits immediately and on subsequent main-relative percent steps
  even though its absolute `mcs*100/total` is below the pre-run percentage; asserts baseline reset and main
  emission.
- `final_line_paths_and_exit_code_map_to_the_view` — CLI `StatePaths` -> `OutputPaths`/final token mapping,
  including `null` paths and `--no-state`.

### 7.3 Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test derived_statistics
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test statistics_dump
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test statistics_hook
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_statistics
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_run
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_allocation
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_run_writes
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_write_kmc
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test resume_continuation
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --lib statistics
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --bins
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test run
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test signals
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test cli
python3 tools/contracts/generate.py --check
dotnet test src/dotnet/Mocassin.Cli.Tests/Mocassin.Cli.Tests.csproj -c Release --filter FullyQualifiedName~EventsFixtureTests
cargo fmt --manifest-path src/rust/Cargo.toml -p mocassin-solver -- --check
cargo fmt --manifest-path src/rust/Cargo.toml -p mocassin-cli -- --check
cargo clippy --manifest-path src/rust/Cargo.toml -p mocassin-solver --all-targets -- -D warnings
cargo clippy --manifest-path src/rust/Cargo.toml -p mocassin-cli --all-targets -- -D warnings
./tools/verify.sh docs --require
```

`statistics_hook` is a functional seam test, not allocator evidence; `kmc_allocation` remains the
zero-allocation run-loop proof. The state-write/resume focused suites
(`kmc_run_writes`, `state_write_kmc`, `resume_continuation`) guard the unchanged 16/18 semantics.

The design freeze runs only `./tools/verify.sh docs --require`; the implementation freeze runs
`./tools/verify.sh all --require` once at the final freeze.

### 7.4 Guard-removal evidence

- Removing the mobile-id species partition or substituting `environment_count()`/total lattice particle
  count for `N_s` makes `tracked_ensemble_count_is_not_total_particle_count` and the per-species hand test
  fail.
- Removing the `t > 0`, `E > 0`, `carrier(s)`, zero-denominator, volume, temperature, or finiteness guards
  makes `zero_time_and_zero_field_return_none_never_nan_or_inf`,
  `zero_tracked_count_and_zero_charge_denominator_are_na`,
  `invalid_volume_keeps_field_mobility_but_removes_density_and_conductivity`,
  `non_positive_temperature_removes_nernst_einstein_and_haven_only`,
  `neutral_and_vacancy_species_have_na_transport_but_tracer_values`, or the no-NaN dump tests fail with a
  `Some(NaN/inf)` or a printed non-finite token.
- Removing the fractional→Cartesian row/column convention or Å→m/m³ conversion makes the analytic 1D/3D
  MSD/diffusion and Nernst–Einstein hand-value tests fail.
- Removing the total charge-carrier filter or the species separation makes the two-species
  conductivity/Haven hand calculation fail (merged denominator/numerator changes).
- Passing `derived=Some(...)` or using live `time_s` as valid for MMC makes the MMC `n/a` dump test fail.
- Removing the `ProgressSink::on_statistics` call makes `statistics_hook` and the CLI progress-dump cadence
  tests fail; removing the default no-op implementation breaks existing sinks/compilation and the
  zero-allocation run-loop test if it adds engine work.
- Removing the per-phase cadence baseline reset (returning to one `last_percent` across phases) suppresses
  the main-phase dump and `sim.progress` event after a pre-run; both
  `dump_cadence_resets_at_phase_transition_and_emits_main_progress` and
  `pre_run_and_main_phases_each_emit_progress_dumps_and_sim_progress_events` fail.
- Removing `from_kmc_error` or emitting a dump on the `InitOutcome::AlreadyCompleted` shortcut makes
  `final_error_dump_reports_error_exit_and_state_flags` or
  `completed_prefixed_rerun_writes_no_new_statistics_dump` fail.
- Changing MMC `Time => Completion ETA` to `n/a`, omitting MMC `Final => Summary`, appending ` [unit]` to a
  retained numeric line, or swapping `Rate => Cycle`/`Rate => Mcs` breaks the MMC/formatting tests.
- Removing the sim lines from `tests/contracts/events-v1.jsonl`, changing the manifest fixture status, or
  omitting the consumer event filter makes `EventsFixtureTests`, `generate.py --check`, or the JSON event
  test fail.
- Removing the final summary-line emission or its key/value fields makes the dump and CLI final-line tests
  fail; removing the JSON event sink makes the `--log-format json` event test fail; adding derived fields to
  `solver.json` or changing `.mcs` breaks the unchanged summary/state contract tests.

## 8. Non-goals and risks

### 8.1 Non-goals

No 19B batch/HPC/`--parallel`/`--json`/exit-5, no 19C extension/exit-17/MMCFE/`mmcfe.db`, no 19D CLI MMC
run/resume/MMC state writing/MMC `solver.json`, no 25C editor, no spec 20/21/22 `.msr`/readers/evaluation/
plots/Python, no spec 29 fuzzing, no `.mcs`/`.msr`/`.msl`/`solver.json`/manifest schema or wire change, no new
dependency, no correlation/Onsager/static-tracking/transition-mobility/histogram-table output (spec-20),
and no change to tracker recording, state-write points, pre-run reset, resume, or RNG order.

### 8.2 Risks and owners

| Risk | Owner | Mitigation |
| --- | --- | --- |
| Wrong denominator: `N_s` replaced by total lattice particles, void, passive/unrelated species, or global counters. | Builder / completion reviewer | Define `N_s` from live mobile identity ownership; hand tests with void + two species + absent species; guard-removal test; document that `MCS_s` is the per-particle success counter and not `accepted_count`. |
| Unit/coordinate error: fractional↔Cartesian matrix orientation, Å vs m, Å³ vs m³, k_B/e constants, or `d=3` total factor. | Builder / completion reviewer | One conversion helper using the existing cell-vector convention; SI constants in one module; analytic 1D/3D and worked hand calculations; formula identity test. |
| Zero/neutral/vacancy/zero-field/zero-time values produce `NaN`/`inf` or silently enter transport. | Builder / completion reviewer | `Option<f64>` guard matrix, zero-denominator Haven guard, non-finite defense in formatter; tests for every guard and a raw string scan for `NaN`/`inf`. |
| KMC/MMC divergence or stale 17B dump shape. | Builder / completion reviewer | One shared formatter; MMC delegates with `derived=None`; preserve existing 17B/19A labels and exact retained value tokens (including numeric MMC ETA), canonical Cycle-before-Mcs order, shared end marker/final line; MMC `n/a` and ETA/final-line tests. |
| Pre-run reset suppresses main-phase progress dumps/events because `mcs` stays cumulative. | Builder / completion reviewer | Per-phase cadence key/baseline reset on Prerun↔Main with phase-relative percentage; unit test for the transition; CLI pre-run+main test asserting main progress dump and `sim.progress` with `target == total_goal` before final. |
| Output compatibility with 19A tests/scripts: begin/end markers, labels, cadence, SIGINT/SIGUSR1, stdout/stderr tee, logs, `solver.json`. | Builder / completion reviewer | Retain existing labels/padding/value tokens; additive derived lines with `[unit]`; canonical Cycle-before-Mcs order documented/tested; keep 19A path validation and per-phase cadence; run existing CLI/signal/exit-code suites; new final-line/event tests. |
| Error/already-completed terminal paths invent or omit dump seams. | Builder / completion reviewer | Explicit `from_kmc_error` constructor with named header sources and `KmcError::exit_code`; `from_kmc_final` for `Ok` summaries including engine-level `AlreadyCompleted`; no dump for pre-engine `InitOutcome::AlreadyCompleted`/init/new failures; named tests for each. |
| Tracker semantics: per-particle origin displacement confused with global/static sums, endpoint displacement, or per-species partition stale after mobile identity transfer. | Builder / completion reviewer | Use `mobile()` plus live `mobile_positions`; document global/static remain spec-20 raw data; hand tests compare mobile vs global/static independence; existing 16/18 tracker/resume tests remain unchanged. |
| Hook/engine drift: new callback allocates in `run` or changes 17B/18B state-write/resume semantics. | Builder / completion reviewer | Default no-op method; stack borrowed snapshot; call only at existing progress boundaries; keep state sinks/writes untouched; existing allocation and state-write/resume suites stay green. |
| Structured events mixed into stderr break a consumer expecting only tracing JSON or `--log-format json` semantics. | Builder / completion reviewer | Use only existing `events-v1` names/required fields; emit only when `--log-format json`; document the `schemaVersion`/`event` consumer-filter rule in data-contracts §5.5; fixture/test filter only event lines; keep tracing records and existing test; no new flag/schema; stdout remains solely the human dump. |
| Retained value drift in the shared formatter (MMC ETA, line order, accidental `[unit]`, missing MMC final line). | Builder / completion reviewer | Pin exact retained tokens, canonical table order (Cycle before Mcs), MMC numeric ETA and `Final => Summary` in `mmc_statistics`/`statistics_dump` tests; keep 19A labels/padding and add only new-line units. |
| Dump volume from per-particle blocks at 1 % cadence. | Builder / completion reviewer | ~1 %/final/SIGUSR1 cadence only; per-particle list is bounded by compiled particle count (≤64) and deterministic order; output goes to the append log/stdout sink, not `.mcs`. |
| Accidental schema/wire change. | Builder / completion reviewer | No edits to `mocassin-state`, state map/sinks, `solver.json`, manifest or event schema; run existing golden/state/summary tests at completion freeze. |

## 9. Documentation pages the implementation updates

- Normative always-code:
  - `dev/docs/specifications/spec-18-tracking-statistics-and-state-writer.md` — implementation status 18C,
    §3 exact derived contract/units/guards/total definition, §4 dump grammar/cadence/final line/events,
    acceptance/test strategy/dependencies.
  - `dev/docs/specifications/spec-17-mmc-engine.md` — 17C/18C status and §7 shared formatter/n/a behavior.
  - `dev/docs/specifications/spec-19-solver-cli-hpc-and-extensions.md` — status and statistics/event output
    details; 19B/C/D still deferred.
  - `dev/docs/specifications/data-contracts.md` — §5.2/§5.5: 18C output/event behavior on the existing
    19A path, the events-v1 consumer filter rule (`schemaVersion`/`event` lines), no schema/wire change.
  - `dev/docs/specifications/README.md` — implementation-boundary paragraph: 18C implemented; 19B/C/D and
    later slices remain.
  - `AGENTS.md` — current-state paragraph includes 18C.
- Repository status: root `README.md` — Status paragraph and Current-state table row show 18C implemented
  and name 19B/C/D as next.
- Contract fixture evidence: `tests/contracts/events-v1.jsonl` appends a real
  `sim.started`/`sim.progress`/`sim.finished` sequence; `contracts/manifest.json` fixture item `events-v1`
  becomes `status: "current"`, `step: "18"`; `contracts/generated/fixtures/descriptors.json` is regenerated;
  the events schema/fields and manifest event descriptors do not change.
- Development: `dev/docs/development/solver-architecture.md` and
  `dev/docs/development/code-structure.md` — new `statistics/` module, `events.rs`, and data flow.
- Published: `docs/reference/cli.md` — solver run/logging section for the extended dump, final line, units,
  and JSON Lines events. No `GLOSSARY.md` term change is needed; the scientific definitions are already
  normative in ADR 0012/spec 18 and the published glossary.

## 10. Design review focus

The reviewer should confirm the following resolved points before implementation:

1. **Total ensemble semantics:** total transport/diffusion/Haven uses charge-carrying species `C` only;
   neutral/vacancy species remain per-species. This avoids diluting total conductivity/Haven while preserving
   "never merge species silently".
2. **`MCS_s` source:** migration rate uses per-particle `success` (`McsCount` parity), not the global
   tracker `accepted_count` (which includes start-unstable and path-node multiplicity).
3. **Derived output format:** additive global/per-particle lines with `Particle => {id} ...` prefixes,
   retained 17B/19A labels and exact value tokens (no `[unit]` on retained lines), canonical `Rate => Cycle`
   before `Rate => Mcs` order, numeric MMC completion ETA preserved, ` [unit]` only on new derived lines, and
   one `Final => Summary` key/value line (including `from_mmc` with `SIMULATED_TIME_S=n/a` and null paths);
   no new `.mcs`/`solver.json` field.
4. **Hook and cadence:** the additive default `ProgressSink::on_statistics` snapshot at existing block/chunk
   boundaries, per-phase cadence key/baseline reset on Prerun↔Main (with pre-run+main regression test),
   SIGUSR1, and explicit `from_kmc_final`/`from_kmc_error`/no-dump terminal seams.
5. **Events:** `sim.started`/`sim.progress`/`sim.finished` emitted as additional JSON Lines on the
   `--log-format json` stderr stream using only the existing `events-v1` fields; consumers filter by
   `schemaVersion`/`event`; fixture sequence + manifest fixture status current/step 18; no `--json` flag,
   schema, or event-field change.
