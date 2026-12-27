# 19D — MMCFE and the CLI MMC Run/Resume Path

**Slug:** `19d-mmcfe`. **Base:** `main` `d26ff409d603046bda48ca72be6d07f5695cc3d9`. **Extras:** `design-review`.
This note is frozen before implementation, reviewed working-only, and deleted before the merge. It is not a review
record.

This design implements the fourth slice of spec 19: the single-job MMC run/resume path and the built-in MMCFE
extension, including its versioned `<p>-mmcfe.db` log database. It consumes the unified 19C/19D contract frozen in
`dev/docs/design/19c-extensions.md` at `change/19c-extensions` commit
`d056671758f2372cb26453f3921ec7cbb53c3d97`: 19C owns `mocassin-extension` v1, its canonical header and C ABI, the
Rust `Extension` trait/host/runner/session/loader, the unified CLI selector/config/registry, KMC hooks, and ADR
0021. 19D registers `builtin:mmcfe`, implements the MMC host/hooks and the built-in MMCFE, wires the CLI MMC
run/resume path, and persists `<p>-mmcfe.db`; 19D never modifies `mocassin-extension` ABI definitions. No `.mcs`
document schema, `solver.json` schema, event schema, package format, or shard formula changes; the only governed
data file is the existing data-contracts §5.4 `mmcfe.db` schema.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md), [`README.md`](../../../README.md),
[`process/README.md`](../process/README.md), [`workflow.md`](../process/workflow.md),
[`reviews.md`](../process/reviews.md) §§3–4, [`discovery.md`](../process/discovery.md),
[`codebase-design.md`](../process/codebase-design.md), [`tdd.md`](../process/tdd.md),
[`gates.md`](../process/gates.md), [`security.md`](../process/security.md),
[`spec-19`](../specifications/spec-19-solver-cli-hpc-and-extensions.md),
[`data-contracts.md`](../specifications/data-contracts.md) §§2.4, 3.2, 4, 5.2–5.5,
[`spec-06`](../specifications/spec-06-lattice-and-simulation-models.md) §3,
[`spec-10`](../specifications/spec-10-job-templates-and-supercells.md),
[`spec-17`](../specifications/spec-17-mmc-engine.md),
[`spec-18`](../specifications/spec-18-tracking-statistics-and-state-writer.md) §4–8,
[`spec-28`](../specifications/spec-28-run-monitoring-and-mmcfe-ui.md) §5,
[`spec-16`](../specifications/spec-16-kmc-engine.md) §7,
[`architecture.md`](../specifications/architecture.md) §§6, 7.5–7.6,
[`quality-strategy.md`](../specifications/quality-strategy.md),
[`parity-matrix.md`](../specifications/parity-matrix.md) §7, ADR
[0013](../adr/0013-format-compatibility-and-api-versioning.md),
[0014](../adr/0014-extension-abi-and-trust-boundary.md), [0019](../adr/0019-job-output-sharding.md), and the
frozen 19C design at `d056671` (including ADR 0021's engine-affecting v1 scope). Reference behavior was checked
against the archived original `src/McSolver/Extensions/MmcfeExtension.{c,h}`,
`MmcfeRoutineDataEntity.cs`/`CMmcfeParams.cs`, `MainRoutines.c`, and `MmcfeEnergyEvaluator.cs`; the new contract
below is authoritative where it deliberately differs, and the differences are recorded durably in spec-19,
`parity-matrix.md`, and ADR 0022 (this change).

## 1. Change boundary and dependency

### In scope

- **CLI single-job MMC run/resume**: remove the 19A rejection of `SimulationKind::Mmc` jobs; wire 17C
  `FileStateSource::with_prefix(...).load_mmc`/`MmcResumeState`/`MmcEngine`, a prefix-capable MMC state sink,
  18C MMC statistics/`n/a` dump and `sim.*` events, per-block ~1 % progress, sharded files, signals,
  `--no-state`, `--seed`, `--validate-only`, `--dry-run`, exit codes, `solver.json`, logging.Free-space warning,
  and MMCFE/plain-MMC behavior. MMC never runs a pre-run, never advances simulated time, and never emits KMC
  trackers/histograms.
- **Built-in MMCFE extension**: configuration parser/validator, alpha schedule, acceptance scaling, relax/log
  phases, dynamic energy histogram, `log_dos`, progress/ETA logging, resumable schedule state, failure/exit 17
  behavior, checkpoint coupling with `.mcs` writes, and the deliberate parity deviations recorded in ADR 0022.
  MMCFE is registered in the 19C CLI built-in registry as `mmcfe`, selected only by `--extension builtin:mmcfe`.
- **`<p>-mmcfe.db` persistence**: exact data-contracts §5.4 SQLite schema, atomic creation, schema/version/
  corruption validation, transactional updates, `mmcfe_runs`/`mmcfe_alpha`/`mmcfe_resume` rows, resume payload
  versioning/hash, and the exact lifecycle/error mapping in §3.2.
- **19C consumption**: use the 19C six hooks (`initialize`, `before_cycle`, `after_cycle(host, facts)`,
  `before_block`, `after_block`, `finalize`), host callbacks (`log`, `config`, `environment_count`,
  `particle_count`, `lattice_dimensions`, `particle_at`, `read_state`, `read_job`, `read_cycle_facts`,
  `request_state_save`, `set_acceptance_scale`, `owns_completion`, `request_completion`), `ExtensionSession`/
  `ExtensionRunner`/`ExtensionHostView`, engine hook order, and unified CLI selector/config rules. 19D implements
  the MMC host view and engine calls; it does not edit `mocassin-extension`.
- **Batch/HPC interaction**: `batch` and the HPC wrappers run plain MMC jobs through each child's single-job MMC
  path. Extension selection is rejected in `batch` and HPC pass-through with exit 10/2 as 19C defines;
  `--no-extensions` is accepted/forwarded. MMCFE runs are direct `mocassin-sim --job` invocations.
- **Narrow solver changes**: prefix-capable `MmcFileStateSink`; `MmcOptions` extension session plus the MMC
  host view accepting the frozen 19C `ExtensionHostView`; additive MMC progress statistics snapshot seam; an
  additive extension-completion MMC resume option for normal runs only; additive MMC progress/final-with-paths
  dump views. No `.mcs` schema or abort-reason change.
- **Normative records committed with this design**: `data-contracts.md` §5.2 and `spec-28` §5 updates;
  spec-19's MMCFE v1 contract and deviation record; spec-17/spec-18 clarifications for `NoSaving`, MMC progress
  dump seam, and final-dump state paths; `parity-matrix.md`; and ADR 0022. Implementation still updates the
  remaining status paragraphs and `docs/reference/cli.md` listed in §7.

### Out of scope / deferred

- **19C implementation**: `mocassin-extension` v1/header/ABI/trait/host/session/runner/loader, CLI selector/
  config/registry, KMC hooks, ADR 0021. 19D consumes them and never defines or edits ABI/callbacks.
- **Spec 28**: GUI run queue/monitoring, MMCFE configuration UI, import/analysis datasets, plots, lattice
  recycle, notifications, and `mmcfe.raw`/`mmcfe.eval` are deferred. 19D writes raw `mmcfe.db` only.
- **Spec 20/22**: MMCFE evaluation free-energy formulas, SEM, per-defect variants, and Python reader are
  deferred. 19D fixes stored raw quantities (`histogram`, `log_dos`, per-alpha rows) only.
- **Spec 25C, 26, 27, 31**: no editor, parameterization, 3D, packaging, or release work.
- **Remote deploy, subagent/subprocess extension host, GUI extension warning, and a shipped reference MMCFE
  cdylib**: production MMCFE is the built-in; 19C's sample cdylibs exercise the native ABI. No new package,
  report, event, or schema beyond the existing `mmcfe.db` contract.
- **Legacy formats and discovery**: no `mmcfelog.db`, `-extDir` scan, UUID matching, `Job%05d` folder, legacy
  instruction-string parsing for MMCFE, or `.msc` state change.
- **New external crate/version**: no new external crate/version enters `Cargo.lock`. 19D adds normal workspace
  edges to `mocassin-cli`: `rusqlite` (move from dev-dependency; already bundled/transitive via
  `mocassin-msl`), `rmp-serde` (move from dev-dependency), `sha2` (existing workspace pin; needed for
  `state_sha256` and arbitrary payload hashing), and consumes `mocassin-extension` (19C adds the path edge).
  The dependency-policy audit runs at the final freeze and must pass; the merge scope records the use.
- **Full `mmc_resume`/MMC state semantics redesign**: 17C validation, RNG, pool-order, sample, and goal rules
  remain; only the additive extension-owned-completion allowance (normal run only) and prefix sink are added.
- **Normative/schema changes beyond those listed**: no `contracts/manifest.json`/generated schema change; no
  `data-contracts.md` §5.4 DDL change; no `.mcs`/`solver.json`/events change.

### 19C dependency and land order

19D **depends on 19C landing first**. 19D implementation starts only after the 19C change is merged to `main`;
the 19D branch then merges current `main` (or is rebuilt from it) before any implementation commit. 19D must not
edit `src/rust/crates/mocassin-extension/` (ABI, header, hook/callback signatures, loader, runner, config
validation) or duplicate them. If a later gap is found, 19C's ABI + ADR 0021 are revised first.

Consumed 19C contract (frozen at `d056671`):

- **Hooks/six-hook descriptor**: `initialize` (required), `before_cycle`, `after_cycle(host, facts)`,
  `before_block`, `after_block`, `finalize` (optional/default no-op); C ABI v1 descriptor and Rust
  `Extension` trait share the same host view/runner. All hooks run on the solver thread; `finalize` runs in
  reverse order; extension errors/panics map to exit 17 with panic containment in the runner.
- **Host view**: `log`, `config`, `environment_count`, `particle_count`, `lattice_dimensions`, `particle_at`,
  `read_state` (`MocassinSimulationStateV1`: phase `0` pre-run, `1` main KMC, `2` MMC; cycles/mcs/goal/time/
  energy), `read_job` (`MocassinJobInfoV1`: kind, `job_id`, `target_mcsp`, `temperature_k`, `break_tolerance`,
  `model_signature`, `seed_hash`, `shard_dir`, `job_prefix`), `read_cycle_facts`/`after_cycle` facts
  (`MocassinCycleFactsV1`: kind, outcome, `has_delta_energy`, `delta_energy_ev`, cumulative cycles/mcs,
  `lattice_energy_ev`), `request_state_save`, `set_acceptance_scale` (MMC-only finite `>= 0`, default `1.0`,
  `Δ_eff = scale*(S2-S0)`, non-finite product exit 13; KMC returns `UNAVAILABLE`), `owns_completion(enabled)` and
  `request_completion()` (MMC-only; completion checked after each hook group; before_cycle completion skips the
  cycle, after_cycle includes the committed cycle, before_block skips boundary actions, after_block boundary is
  done; finalize returns `UNAVAILABLE`; terminal `Completed`/exit 0; KMC returns `UNAVAILABLE`). Host callbacks
  read snapshots only and never open files or write `.msl`/`.msr`; the built-in MMCFE opens its own DB directly
  using borrowed `shard_dir`/`job_prefix`.
- **Session/runner**: CLI constructs `ExtensionSession` with `ExtensionJobMetadata`; engine options take
  `Option<&mut ExtensionSession>`; `None` skips hooks and preserves zero-allocation/no-extension behavior. The
  runner owns config binding, hook dispatch/order, error/panic containment, finalize cleanup, duplicate name/path
  rejection, and deferred state-save requests.
- **Unified CLI selector/config**: `--extension <selector>` is repeatable, run-only, argv-ordered; a selector is
  a filesystem path or `builtin:<name>` (malformed or unregistered builtin exit 10 before package/shard; path
  policy/load/ABI/duplicate errors exit 17 after shard/logs with sanitized `solver.json.error` and full
  diagnostics in logs). `--extension-config <json>` is a single name-keyed JSON map of objects, total
  `2..=262,144` bytes, values objects, unknown key not matching a selected extension exit 10 before shard;
  per-name precedence is CLI map key > package `extensions[id == name].config_json` (exact bytes, ≤256 KiB) >
  `{}`; invalid/oversized matched package config exits 17. `--no-extensions` conflicts with extension/config
  selection and guarantees a pure run. `--dry-run`, `--validate-only`, and `batch` reject extension selection
  with exit 10; `batch` accepts/forwards `--no-extensions`; HPC allow-lists stay unchanged. 19C's registry is
  empty; 19D registers `mmcfe` so `builtin:mmcfe` becomes valid without an ABI change.
- **Hook/error ordering**: initialize after context/engine construction and before first cycle; errors in
  initialize/cycle/block/finalize exit 17 and attempt one final `"error"` state write when saving is possible;
  pre-engine load/ABI/path/config failures write no `.mcs`; `.mcs`/`solver.json` schemas unchanged.

## 2. MMCFE contract and algorithm

### 2.1 What MMCFE is

MMCFE is the original simulated-annealing/free-energy extension expressed as a built-in 19D extension. Its
Metropolis decision at schedule point `alpha` is, matching the frozen 19C §4.2 MMC rule,

$$
\Delta_{\mathrm{eff}} = \alpha\,(S_2-S_0), \qquad T_{\mathrm{eq}} = T_{\mathrm{job}} / \alpha
$$

where `S_2 - S_0` is the evaluated MMC exchange energy in `kT_job` units. The engine rejects non-finite
`S0`/`S2`/`Δ` and a non-finite product with exit 13. Accept when `Δ_eff <= 0` without an RNG draw; otherwise
accept when `acceptance_exponential(Δ_eff, use_fast_exp) >= U[0,1)`. `alpha = 0` accepts every non-blocked
exchange with no draw; `alpha = 1` is ordinary MMC at job temperature. There is no field, time, pre-run, or KMC
normalization in MMCFE or MMC. The extension consumes no RNG state. The job's resolved `temperature_k` is the
base temperature, and the resolved shard directory is the output folder; neither is an extension config field.

The original `OnEnergeticMmcJumpEvaluationWithAlpha` drew `next_f64` unconditionally for every rule-evaluated
cycle, including negative barriers; the new contract matches spec-17/19C: no draw when `Δ_eff <= 0`. This is a
deliberate recorded deviation (ADR 0022, spec-19 §6.1, parity matrix) affecting trajectories but not the
detailed-balance/Boltzmann target.

### 2.2 Configuration JSON

19C validates that the effective config bytes are a UTF-8 JSON object of ≤262,144 bytes and selects the source
(CLI map key > package entry > `{}`). MMCFE's preflight parses the effective object strictly (unknown fields,
wrong JSON types, non-finite values rejected). Integer fields require JSON integers; real fields require finite
numbers. Canonical package tokens are preserved; semantic comparison is numeric.

| Field | Type | Default | Bounds / rule |
| --- | --- | --- | --- |
| `histogramSize` | integer | `10000` | `1..=100000` |
| `histogramRange` | number (eV) | `100.0` | finite, `> 0`; half-width, bounds `[center - range, center + range]` |
| `alphaCount` | integer | `50` | `1..=1000`; number of alpha intervals |
| `alphaMin` | number | `0.0` | finite, `0.0 <= alphaMin < alphaMax <= 1.0` |
| `alphaMax` | number | `1.0` | finite, `alphaMin < alphaMax <= 1.0` |
| `relaxCycles` | integer | `20000000` | `1..=i64::MAX` |
| `logCycles` | integer | `100000000` | `1..=i64::MAX` |

- `alphaCurrent` is not an authored config field; it is derived live/checkpoint state stored in
  `mmcfe_alpha`/`mmcfe_resume`. Spec 28's "current alpha" is display/runtime state, not input.
- Total DB-size guard: `(alphaCount + 1) * histogramSize <= 10_000_000` bins (worst-case raw histogram plus
  log-DOS payload ~160 MiB before row overhead). Violations are extension/config errors (exit 17).
- The data-contracts example `{ "alphaCount": 50, "relaxCycles": 20000000 }` is valid and uses defaults for the
  rest. `histogramRange` is finite `> 0`; its derived arithmetic is guarded in §2.3.
- The original accepted negative `alphaMin` and zero relax/log cycle counts and had no caps; rejecting those
  and using explicit caps/range are deliberate safety/contract differences recorded in ADR 0022/spec-19.
- No fields are added for `variant`, defect/species, output path, temperature, or checkpoint index in 19D.

### 2.3 Alpha grid and schedule

`alphaCount` is the number of intervals (matching the original): the grid has `alphaCount + 1` values
`alpha_i = alphaMin + i * (alphaMax - alphaMin) / alphaCount` for `i = 0..=alphaCount`, with `i == alphaCount`
set exactly to `alphaMax` to eliminate endpoint drift (the original loop used `<= alphaMax + 1e-6`). Default 50
produces 51 points `0, 0.02, ..., 1.0`, stored with zero-based `alpha_index`.

For each alpha point, ascending:

1. **Relax phase**: run `relaxCycles` non-blocked cycles at acceptance scale `alpha_i`; after each such cycle
   read the post-cycle `lattice_energy_ev` from cycle facts/state and accumulate sum and count. The relax mean is
   the exact sum/count over all relax cycles (a deliberate deviation from the original
   `min(relaxCycles, 100000)` ring-buffer average; recorded in ADR 0022/spec-19/parity matrix).
2. **Derived guards and histogram preparation**: `sum` and every addition must remain finite; `count > 0`;
   `center = round(sum / count)` (Rust `f64::round`, half away from zero). Require finite `center`;
   `min = center - histogramRange`, `max = center + histogramRange`, `width = max - min`, `step = width /
   bin_count`, and `histogramBins` count finite must all be finite with `width > 0` and `step > 0`. Any failure
   (for example `histogramRange = 1e308` producing infinite width/step, or a huge finite center overflowing a
   bound, or non-finite relax sum) is an extension/schedule error exit 17; no DB row with non-finite values is
   written. The histogram starts empty (all bins 0, underflow/overflow 0).
3. **Log phase**: run `logCycles` non-blocked cycles at `alpha_i`. After each such cycle read post-cycle
   `lattice_energy_ev`: if `E < min`, increment `underflow`; else `b = floor((E - min) / step)`; if
   `b >= bin_count`, increment `overflow`; else increment bin `b` (the exact upper edge `max` overflows). Check
   `E` finite and the bin arithmetic finite before use (non-finite -> exit 17). Increment log `cycles`, and on
   `Accepted` increment `accepted`.
4. **Finalize alpha row**: write/update `mmcfe_alpha` for `(run_id, alpha_index)` with counts, bounds,
   `bin_count`, MessagePack `histogram` (`u64[]` length `bin_count`), MessagePack `log_dos` (`f64[]` length
   `bin_count`), underflow/overflow, `updated_utc`. Advance to the next alpha.

`log_dos` is the per-alpha deconvolved log density-of-states estimator:

$$
\mathrm{log\_dos}[b] =
\begin{cases}
\ln(\mathrm{histogram}[b]) + \alpha_i\,\dfrac{E_b}{k_B T_{\mathrm{job}}} & \mathrm{histogram}[b] > 0 \\
-\infty & \mathrm{histogram}[b] = 0
\end{cases}
\qquad E_b = \mathrm{min} + b\,\mathrm{step}
$$

using `K_B_EV = 8.617333262e-5` eV/K and the left bin edge (matching the original evaluator's energy
convention). `log_dos` computation for occupied bins must be finite (`ln > 0`, finite product) else exit 17;
consumers treat non-finite `log_dos` as empty and use raw histogram as authoritative. This is a new stored
quantity recorded in ADR 0022/spec-19. Invariants: `underflow + overflow + Σ histogram[b] == cycles`,
`accepted <= cycles`, `histogram.len() == log_dos.len() == bin_count`.

**Cycle accounting.** A cycle counted by an MMCFE phase is a completed non-blocked MMC attempt
(`Accepted`/`Rejected`, including same-position/identical-particle no-ops returned as `Rejected`).
`SiteBlocked` cycles are not counted in phase cycles and never enter the histogram; they still update MMC
engine counters and pass through `after_cycle` facts. `relaxCycles`/`logCycles` are phase cycle counts, not
MCS. No pre-run/time.

**Completion ownership.** 19D implements the frozen 19C MMC controls inside the MMC engine: `MmcOptions` takes
an optional `ExtensionSession`; a new `MmcExtensionHostView` (in `mocassin-solver`) implements
`ExtensionHostView` using the MMC context/phase (`2`)/goal/counters/time/energy and holds `acceptance_scale`,
`owns_completion`, `request_completion`, and `state_save_requested` pending values. In `initialize`, MMCFE calls
`owns_completion(true)` and `set_acceptance_scale(alpha_i)`. While ownership is enabled, the normal
`target_mcs` completion and equilibrium break checks are suppressed; cancellation, time/rate limits,
numerical/model errors, and extension errors still stop the run. Completion is checked after every hook group
per 19C §4.1/§4.2: after `before_cycle` the cycle is skipped; after `after_cycle` the committed cycle is
included; after `before_block` boundary actions are skipped; after `after_block` boundary actions are already
done; no further cycles run; finalize runs then the normal `Completed` path (`.mcs` abortReason `completed`,
`solver.json` exit 0). MMCFE requests completion when the final alpha's log phase finishes. MMCFE rejects a
nonzero job `break_tolerance` during preflight/initialize with exit 17 rather than ignoring it. The job's
`target_mcsp` is still validated/stored in `.mcs`/`solver.json`; it is not the MMCFE completion goal, so the
final dump may show `mcs / target_mcs` below 100 % with `Abort => Reason completed`; MMCFE logs carry schedule
progress/ETA.

**Resumed owned-completion entry rule.** 17C's `classify_mmc_phase`/`validate_resume` accept a `Run` resume
state (`running`/`timeLimit`/`rateLimit`/`cancelled`/`error`) with any `mcs` relative to `target_mcs`, and an
MMCFE schedule routinely exceeds the job's normal MMC target. Existing `MmcEngine::run` performs entry terminal
checks (`resume_phase == Completed`/`Equilibrium`, then `mcs >= target_mcs` → `AlreadyCompleted`) before the
block loop. For an MMC run with `extensions: Some(session)`, 19D calls `initialize` **before** the MMC entry
target/equilibrium terminal checks (the 19C "initialize before first cycle and before engine work that can
depend on extension controls" order; 19C KMC entry checks and the pre-engine/context `Completed` 18 shortcut are
unchanged). Ownership is re-declared during `initialize` on every invocation/resume:
- A plan-preflight `Completed` `.mcs` (or a direct library entry whose `resume_phase == Completed`) still exits
  18 before engine `initialize`/`finalize`, per 19C already-completed rules (CLI preflight validated the DB).
- With a session present, `initialize` runs before the `mcs >= target_mcs` and equilibrium entry checks. If the
  initialized extension declared `owns_completion(true)`, those entry checks are suppressed and the run
  proceeds into the schedule (first `before_cycle` etc.), regardless of restored `mcs >= target_mcs`; a
  resumed MMCFE run therefore continues rather than returning 18/EquilibriumReached. If no extension owns
  completion, the target/equilibrium entry checks apply after `initialize` (the initialized session is
  finalized, then the terminal `AlreadyCompleted`/`EquilibriumReached` result is returned with no state write).
  `initialize` failure is exit 17 (final error state when possible, §3.2). Acceptance scale is likewise
  re-applied by `initialize` before any cycle/entry work. No `.mcs`/ABI change is needed; this is the 19D MMC
  engine sequencing of the frozen 19C controls.

Because an extension-owned completion may stop below `target_mcsp*mobile_count`, the solver gains an additive
`MmcCompletionRule` on the MMC resume source/adapter (default `Normal`), enabled only on a **normal run** when
the active `mmcfe` extension has passed DB preflight with a matching completed `mmcfe.db`. With
`ExtensionOwned`, a `.mcs` `completed` state below the target classifies as `Completed`; all other 17C checks
are unchanged. `--validate-only` cannot select extensions (19C rejects the flags with 10), so it always uses
`Normal` and rejects a completed-below-target state with exit 12. Plain MMC runs also use `Normal`.

### 2.4 Determinism, hooks, and logging

- No extension RNG; engine acceptance draw rule as in §2.1. Same seed, config, and start state produce
  identical non-time `mmcfe_runs` fields, `mmcfe_alpha` histogram/log-DOS bytes, and counters. Timestamps differ.
- MMCFE hook use on the frozen 19C seam (all hooks run on the solver thread; no extension threads):
  - `initialize`: re-parse effective config; verify `read_job` kind `MMC` and `break_tolerance == 0`; attach
    preflight plan (fresh/resume); call `owns_completion(true)`; restore/prepare schedule and call
    `set_acceptance_scale(alpha_i)`; if a resume payload has boundary bookkeeping pending, normalize it
    deterministically (and reject a normalized-done non-completed state earlier per §3.2).
  - `before_cycle`: apply the current alpha via `set_acceptance_scale(alpha_i)` (value is read for the upcoming
    cycle; repeated same-value calls are harmless); if schedule is terminal, request completion defensively.
  - `after_cycle(host, facts)`: use `facts.outcome`, `facts.has_delta_energy`/`delta_energy_ev` (delta is not
    used by MMCFE scheduling), cumulative counters and `facts.lattice_energy_ev`/`host.state()`. Ignore
    `SITE_BLOCKED`; count relax/log cycles and energies; at phase/alpha completion update in-memory pending rows
    and call `request_state_save()` at each alpha completion; when the final alpha completes call
    `request_completion()` (runner checks completion after the hook group; no further cycles).
  - `before_block`: no schedule mutation (may log debug); `after_block`: log progress/ETA with alpha/phase/
    cycles and remaining schedule estimate. `request_state_save` is deferred by 19C to the next block boundary;
    if a block boundary is terminal, normal terminal state write satisfies it.
  - `finalize`: log completion/termination; it must not close or commit the DB before the terminal `.mcs` write
    because the CLI checkpoint wrapper commits DB status after that write. If finalize fails, 19C writes the
    final `"error"` state and exits 17.
- Logging uses `host.log`/structured tracing with `extension = "mmcfe"` plus job id/model signature/kind from
  metadata: `info` at open/fresh/resume, alpha start/end, histogram preparation (center/range), schedule
  completion, cancellation/limit, extension errors; `debug` at block checkpoints; fields include alpha index,
  alpha, phase, cycles, accepted, mean energy, bin count, ETA. No per-cycle tracing in the hot path. Human
  stdout remains the 18C dump; MMCFE progress lines are structured stderr/log output.
- No new event name/field; `sim.progress` uses MMC `mcs`/`target`/`rate`; `sim.finished` uses existing fields.

### 2.5 Loading, selection, and built-in versus cdylib

- **Built-in production path.** MMCFE is a Rust built-in implementing the 19C `Extension` trait in the CLI-side
  `mmcfe` module (which owns SQLite and the shard path), registered as name `mmcfe` in the 19C CLI built-in
  registry. `--extension builtin:mmcfe` selects it; no native download or reference `libmmcfe` library is
  shipped in 19D (19C sample cdylibs cover the native ABI). The archived `libmmcfe.mocext.so`/UUID path is only
  reference history.
- **Explicit selection/config.** Package `extensions[]` entries are configuration only and never load a
  built-in/native extension. Selection is only explicit `--extension`; `--no-extensions` conflicts with
  `--extension`/`--extension-config` and guarantees a pure run. For `mmcfe`, effective config follows 19C
  precedence: CLI `--extension-config` map entry `"mmcfe"` (compact reserialized object) > package entry
  `id == "mmcfe"` exact `config_json` bytes (validated object ≤256 KiB) > `{}`. Unknown config keys, malformed
  map/values, oversized map (>262,144 bytes), malformed/unknown `builtin:` selectors, and non-UTF-8 shard paths
  with extension selection exit 10 before shard (19C rules). Path/load/ABI/duplicate errors and invalid
  package config exit 17 after shard/log setup (19C rules). If `mmcfe` is not selected, package entries are
  inert; if selected without a package/config entry, defaults apply.
- **No original discovery.** No `-extDir` scan, no UUID/`RoutineData` parsing, no `mmcfelog.db`, no directory
  search, no free-text `instruction` parsing. `instruction` remains preserved legacy data and is ignored.

## 3. `mmcfe.db` schema and persistence

### 3.1 Contract and path

Path is exactly `<shard-dir>/<p>-mmcfe.db` (`<p>` from ADR 0019). It is always inside the shard; config cannot
redirect it. Legacy `mmcfelog.db` is never read/written. SQLite schema/PRAGMAs are exactly data-contracts §5.4:

```sql
PRAGMA journal_mode = DELETE;
PRAGMA foreign_keys = ON;

CREATE TABLE schema_info (key TEXT PRIMARY KEY, value TEXT NOT NULL);
-- rows: ('format_version','1'), ('app_version','x.y.z'), ('generator','mocassin-sim x.y.z')

CREATE TABLE mmcfe_runs (
    run_id INTEGER PRIMARY KEY, job_id INTEGER NOT NULL, variant TEXT NOT NULL DEFAULT 'total',
    alpha_count INTEGER NOT NULL, alpha_min REAL NOT NULL, alpha_max REAL NOT NULL,
    cycles_per_alpha INTEGER NOT NULL, relax_cycles INTEGER NOT NULL, seed_hash TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('running','completed','failed','cancelled')),
    started_utc TEXT NOT NULL, completed_utc TEXT, error_message TEXT,
    UNIQUE (job_id, variant)
);

CREATE TABLE mmcfe_alpha (
    run_id INTEGER NOT NULL REFERENCES mmcfe_runs(run_id), alpha_index INTEGER NOT NULL,
    alpha REAL NOT NULL, cycles INTEGER NOT NULL, accepted INTEGER NOT NULL,
    energy_min_ev REAL NOT NULL, energy_max_ev REAL NOT NULL, bin_count INTEGER NOT NULL,
    histogram BLOB NOT NULL, log_dos BLOB NOT NULL, underflow INTEGER NOT NULL, overflow INTEGER NOT NULL,
    updated_utc TEXT NOT NULL, PRIMARY KEY (run_id, alpha_index)
);

CREATE TABLE mmcfe_resume (
    run_id INTEGER PRIMARY KEY REFERENCES mmcfe_runs(run_id), state BLOB NOT NULL,
    state_sha256 TEXT NOT NULL, updated_utc TEXT NOT NULL
);
```

- `schema_info` has exactly the three contract keys; `format_version = "1"`; only major 1 accepted (no older
  major exists); future/unknown version, missing/extra schema_info keys, missing/mismatched tables/columns,
  unknown tables/columns -> exit 12. No schema/index/manifest add.
- `mmcfe_runs`: one row per `(job_id, variant)`; 19D writes variant `"total"`, `alpha_count=alphaCount`,
  `alpha_min=alphaMin`, `alpha_max=alphaMax`, `cycles_per_alpha=logCycles`, `relax_cycles=relaxCycles`,
  `seed_hash` lowercase SHA-256 of effective job seed (same as solver.json/.mcs), `status` from the state
  machine, timestamps ISO-8601 UTC, `error_message` only failed. `completed_utc` set on any terminal status.
- `mmcfe_alpha`: zero-based rows; completed and current partial log rows upserted. `cycles` = log-phase
  non-blocked count; `accepted` = log accepted; bounds as §2.3; `bin_count=histogramSize`; blobs are
  MessagePack arrays (`Vec<u64>`, `Vec<f64>`) encoded with `rmp_serde`; decoder checks lengths, counts/sum,
  finite bounds/steps, and row/config match.
- `mmcfe_resume`: at most one solver-owned payload per run, not `.mcs`; `state_sha256` lowercase SHA-256 of
  exact `state` bytes. It stores only schedule/histogram state; lattice/RNG/counters remain in `.mcs`.
- **`rusqlite` and hashing/messagepack edges**: `rusqlite 0.41.1 bundled` is already workspace-pinned and
  already compiled via `mocassin-msl`; `rmp-serde` and `sha2` are existing workspace pins. 19D moves/adds only
  normal dependency edges in `mocassin-cli` (`rusqlite`, `rmp-serde`, `sha2`) and consumes the 19C
  `mocassin-extension` path edge. No new external crate/version; `cargo deny`/dependency policy runs at final
  freeze.

### 3.2 Exact lifecycle, preflight, and failure mapping

**Order (single-job MMC run with or without `mmcfe`):**

1. **19C CLI structural/pre-shard**: parse args; selector syntax (`builtin:`/unknown builtin), config map
   parse/object/values/256 KiB cap, conflicts, write-free/batch rejection -> exit 10 before package/shard; open
   package/job; reject extension selection in dry-run/validate-only/batch; resolve shard/redirects; reject
   non-UTF-8 shard with extension selection (10); resolve builtins/registry and deferred native load/ABI
   (19C §3.2). Create shard/logs/logging/`sim.started`; deferred extension path/load/ABI errors exit 17 with
   sanitized `solver.json`, full logs, no `.mcs`.
2. **19C effective-config selection and `ExtensionSession` construction (all selected extensions; before
   state/resume/context/18)**: after the shard/log setup and any deferred 19C load error, validate/select the
   effective config for every selected extension (`--extension-config` map key > package exact `config_json`
   ≤256 KiB > `{}`; invalid/oversized matched package config -> exit 17 with logs/sanitized `solver.json`, no
   `.mcs`/DB; duplicate JSON keys follow the JSON parser's last-value rule, not an error). Construct the 19C
   `ExtensionRunner`/`ExtensionSession` with `ExtensionJobMetadata` (job id, kind, model signature, temperature,
   break tolerance, target MCSP, seed hash, shard dir, job prefix) and entries in argv order; register `mmcfe`
   as the built-in entry with its selected config bytes and a not-yet-started shared runtime handle. This step
   runs **before** state/resume/context and before any exit-18 shortcut, so with a mixed
   builtin/native selection an invalid native package config yields exit 17 even when `.mcs` would otherwise
   return 18 or context/state would yield 12/13/16. No extension hook (`initialize`/cycle/block/finalize) runs
   and no DB is opened in this step. 19C owns this validation/timing.
3. **MMCFE-specific read-only preflight (only when `mmcfe` is among selected extension names; before
   state/resume/context/18)**:
   a. If job kind is not MMC -> exit 17 (extension error; logs + sanitized `solver.json`, no DB/state).
   b. Parse the effective MMCFE config bytes selected in step 2 and validate fields/bounds/bin budget; failure
      -> exit 17, no DB creation/modification/state. Check `break_tolerance == 0` (job metadata/settings);
      nonzero -> exit 17, no DB/state.
   c. **Existing DB validation**: if `<p>-mmcfe.db` exists, reject a symlink (`symlink_metadata`; exit 16);
      open read-only (no writes) and validate schema/schema_info/tables/columns/version, row invariants,
      job_id/seed/config match, alpha row invariants, and resume payload format/lengths/hash. Error mapping:
      path/permission/open/lock SQLite I/O -> exit 16; corrupt SQLite/not-a-database, schema/version/
      schema_info mismatch, unknown table/column, invalid status/row, job/seed/config mismatch, bad blob
      lengths/hash -> exit 12. Record a closed classification `Absent`, `NoRun`, `Run(status,resume)`,
      `Completed`. No writes; no fresh file.
   d. Preflight writes nothing; any failure above writes logs and `solver.json` with the exit code/error (no
      `.mcs` write, no DB change).
4. **State/resume preflight (every MMC run; no writes; plain-MMC branches always run, active-MMCFE checks only
   when `mmcfe` is selected)**:
   - If `--no-state`: skip all `.mcs` reads (18A/19A semantics). With active `mmcfe`, the step-3 DB
     classification must be `Absent` or `NoRun`; any `mmcfe_runs` row for this job -> exit 12 before
     modification (do not truncate/delete); plan `FreshNoState`, no resume payload read. Plain MMC plans fresh.
   - Otherwise call `FileStateSource::with_prefix(...).load_mmc(&job)` with `MmcCompletionRule::Normal` for
     plain MMC and `ExtensionOwned` only for active MMCFE, so a completed-below-target state can be classified
     then checked. Load errors map I/O 16, decode/binding/phase/counter/sample/goal 12, RNG malformed 13.
   - `Ok(phase == Completed)`:
     * active MMCFE: require DB classification `Completed` matching job/seed/config, all `alphaCount+1` alpha
       rows complete (cycles==logCycles, invariants), and a valid resume record; else exit 12. Plan `Completed`
       (allowance matched). This applies whether `.mcs` `mcs` is below or at/above target.
     * plain MMC: default 17C behavior (completed at/above target accepted; below target rejected by `Normal`).
   - `Ok(phase == Run)`: active MMCFE requires DB classification `Run` with status `running`, `cancelled`, or
     `failed`, matching job/seed/config, a `mmcfe_resume` row whose hash/format/rows/config validate, and
     `checkpointCycles`/`checkpointMcs` equal to `.mcs` `cycle_count`/`mcs_count`; else exit 12. Plan
     `Resume(resume_payload)` (restored `mcs` may be any value, including `>= target_mcs`). Plain MMC ignores
     `mmcfe.db` (inert).
   - `Ok(phase == Equilibrium)`: plain MMC allowed; active MMCFE has zero break tolerance by step 3b, so such a
     state fails the 17C adapter (12) and is a mismatch -> exit 12.
   - `NoMmcStateFile` (stateful): active MMCFE requires no run row (`Absent`/`NoRun`) -> plan `Fresh`; any
     existing `mmcfe_runs` row without `.mcs` is a missing pair -> exit 12. Plain MMC -> fresh.
   - A `Completed` DB classification with `.mcs` not completed, or a `.mcs` with DB `NoRun` -> missing/mismatched
     pair -> exit 12.
   - `--validate-only` never runs steps 2–4's extension/config/preflight because 19C rejects extension
     selection with exit 10; it runs only the default 17C phase-0/1 resume binding.
5. **Context initialization**: `SimulationContext::initialize(job, ContextOptions { resume: loaded resume for
   Run/Completed else None }, cancel)`. On error use existing context codes/state behavior (no DB/state write;
   no fresh DB/row created). On `InitOutcome::AlreadyCompleted` (Completed plan): write `solver.json` exit 18
   with loaded counters/zero time; return without `MmcEngine` construction, extension initialize/finalize, or
   DB/state writes. Effective config validation and session construction (step 2) already ran before this
   18 return. Pure `--no-state` `Resume` is impossible (no state read).
6. **Engine construction**: construct `MmcEngine::new(&mut context, MmcOptions { resume, extensions:
   Some(&mut session), .. })` using the session already built in step 2 (nothing in the runner is initialized
   yet). On error, use engine-construction error mapping (no DB/state write; fresh DB/row not created); no hook
   ran; `--no-state`/`NoSaving` no state change. Plain MMC path uses `extensions: None`.
7. **DB open-for-run (only after context + engine construction succeed)**: for active MMCFE and plan
   `Fresh`/`FreshNoState`, create `<p>-mmcfe.db` atomically (temp in shard, schema+`schema_info`, commit, fsync,
   rename, fsync dir) and insert one `mmcfe_runs` row `running` in a transaction. For `Resume`, open existing
   DB RW and in one transaction update the row to `running` (clear `completed_utc`/`error_message`); keep
   validated resume/alpha rows. For `Completed`, step 5 already returned 18. Inject the open runtime into the
   `mmcfe` extension's shared handle. Errors: symlink/permission/open/transaction/temp fsync -> exit 16, leave
   no temp/partial final and no changed existing row (rollback); no engine hooks have run and no `.mcs` is
   written. If plan `NoSaving`/`FreshNoState`, no `mmcfe_resume` will be written (see §3.5).
8. **Engine run, entry order, and hook/DB commits**: `engine.run(cancel, progress, sink, clock)` invokes 19C
   hooks. **Entry order**: with a session present, `initialize` runs before the MMC entry target/equilibrium
   terminal checks (§2.3); an owned-completion declaration suppresses those entry checks, so a resumed run with
   restored `mcs >= target_mcs` proceeds into the schedule rather than returning 18; without ownership the
   checks apply after `initialize` (finalize then terminal). Pre-engine/context `Completed` 18 still skips
   initialize/finalize. `before_cycle`/`after_cycle` run around cycles with facts; block hooks bracket boundary
   actions; `finalize` reverse before terminal state write. `request_state_save` is deferred to the next block
   boundary (`NoSaving` returns `UNAVAILABLE`).
   - **Stateful path**: the CLI wraps `MmcFileStateSink::with_prefix`; after each successful `.mcs` write
     (intermediate/final/error/cancelled/completed), one SQLite transaction commits pending alpha upserts +
     `mmcfe_resume` + run status for that write point. If the DB transaction fails during a normal checkpoint,
     the sink returns an error -> MMC exit 16 (`.mcs` already written; no partial DB transaction); next resume
     sees mismatch -> 12. During extension-error termination the primary exit 17 is retained even if the DB
     error checkpoint fails (log secondary failure).
   - **No-`.mcs` commit path (`--no-state` and/or authored `NoSaving`)**: the engine never calls the state sink,
     so no `.mcs` checkpoint hook exists. The MMCFE runtime directly commits pending `mmcfe_alpha` upserts in a
     transaction at each alpha completion (`after_cycle`/runtime handle) and commits the terminal
     `mmcfe_runs.status` (`completed`/`cancelled`/`failed`, `completed_utc`, `error_message`) after engine
     termination/CLI return; it never reads or writes `mmcfe_resume`. A normal alpha/terminal commit failure is
     exit 16 (no partial transaction); on an extension error the primary exit 17 is retained and the failure is
     logged. This path applies to both `--no-state` and authored `NoSaving`, including resumed NoSaving runs
     (the new alpha/status rows are written while any existing `mmcfe_resume` row is left unchanged).
9. **Termination**:
   - **Pre-engine failures** (steps 1–4: 19C load/ABI/path/duplicate/config-map/invalid-package-config;
     MMCFE semantic config/kind/break; existing DB 16/12; state/resume preflight 16/12/13): return the mapping
     exit code with logs and `solver.json`; write **no `.mcs`**, create/modify **no DB**, no fresh DB row, and
     run no extension hooks. Existing DB bytes remain unchanged; 19C's deferred errors behave as 19C §3.2.
   - **Normal schedule completion** -> engine `Completed`/exit 0; final `.mcs` reason `completed` (stateful
     path) or no `.mcs` (no-state/NoSaving); stateful checkpoint sets DB `completed`/`completed_utc` and final
     alpha/resume, no-`.mcs` path commits final alpha rows + `completed` status; final dump (when a summary
     exists) and `solver.json` exit 0.
   - **Signal cancellation** -> `Cancelled`/exit 15; stateful final `.mcs` `cancelled` + DB `cancelled` +
     checkpoint resume; no-`.mcs` commits alpha/status `cancelled`; exit 15.
   - **Time/rate limit** -> `LimitAborted`/exit 14; stateful final `.mcs` `timeLimit`/`rateLimit` + DB `failed`
     with limit message + resume; no-`.mcs` commits alpha/status `failed`; exit 14.
   - **Runtime extension error** (initialize/cycle/block/finalize failure or panic after step 7 created/opened
     the row): exit 17; 19C writes one final `.mcs` `error` when saving is possible (skipped under
     NoSaving/`--no-state`); stateful sink checkpoint sets DB `failed` + sanitized `ExtensionError::summary` in
     `error_message` and commits available pending alpha/resume; no-`.mcs` path commits pending alpha + `failed`
     status directly; if finalize failed after normal completion/limit/cancel, the final state is `error` and
     exit 17 per 19C. A runtime hook error with no `.mcs` write still leaves the DB row (created in step 7)
     marked `failed`; a pre-engine failure never creates a row.
   - **Non-extension engine/context error (12/13) or state-sink error (16) after run started**: primary code
     preserved; finalize best-effort; final `.mcs` `error` when possible; DB `failed` with sanitized message
     (stateful checkpoint or no-`.mcs` direct commit); state-sink DB failure is exit 16; no state write on
     pre-engine context/engine-construction errors.
   - **Completed rerun exit 18**: no state write, no DB write, no extension initialize/finalize.

10. **Exit precedence summary**:
    - CLI/selector/config-map/unknown-builtin/write-free/batch rejection: 10 (before package/shard where
      applicable).
    - Package/shard setup: 11/12/16/10 as 19A/19C.
    - Pre-engine extension/config errors (19C deferred load/ABI/path/duplicate; effective-config selection;
      MMCFE semantic config/kind/break): 17 after shard with sanitized `solver.json.error`; no `.mcs` and no DB
      creation/modification; existing DB untouched.
    - Existing DB symlink/I/O/lock/transaction: 16; existing DB corrupt/schema/version/row/config/seed/hash
      mismatch: 12; existing DB paired-state mismatch: 12; `.mcs` load decode/binding: 12 (I/O 16, RNG 13).
    - Context/engine construction: existing 12/13/16 mappings; no fresh DB row/file.
    - Runtime extension load/initialize/hook/finalize/panic: 17; final error state when possible; DB failed if
      the row exists (created/opened in step 7); primary 17 retained over secondary DB/state error logs.
    - Normal: 0/14/15/18.

### 3.3 `mmcfe_resume` payload and resume boundary semantics

`mmcfe_resume.state` is one versioned MessagePack map (string keys, no compression):
`format="mocassin.mmcfe.resume"`, `formatVersion=1`, and fields:

```text
config:           seven validated MmcfeConfig values
alphaIndex:       u32 in 0..=alphaCount
phase:            "relax" | "log"
phaseCycles:      u64 in 0..=phase length (inclusive)
relaxEnergySumEv: f64 finite
relaxSampleCount: u64
histogramMinEv:   f64 finite
histogramMaxEv:   f64 finite (max > min)
histogramBins:    [u64] length histogramSize
underflow:        u64
overflow:         u64
logCycles:        u64
logAccepted:      u64
checkpointCycles: u64 (matching .mcs cycle_count)
checkpointMcs:    u64 (matching .mcs mcs_count)
```

- **Relax-phase encoding** (when `phase == "relax"`): the histogram for the current alpha is not yet prepared.
  The payload uses the fixed placeholder `histogramMinEv = 0.0`, `histogramMaxEv = 1.0`, all
  `histogramBins == 0`, `underflow = 0`, `overflow = 0`, `logCycles = 0`, `logAccepted = 0`, plus the finite
  relax sum/count. Every non-blocked relax cycle advances `phaseCycles` and appends exactly one energy sample,
  so **`relaxSampleCount == phaseCycles`** (not merely `<=`), with `phaseCycles <= relaxCycles`;
  `relaxEnergySumEv` is finite and is `0.0` iff count is 0 (`sum` finite after every addition). The decoder
  requires exactly this placeholder shape in relax, the equality `relaxSampleCount == phaseCycles`, and
  `phaseCycles <= relaxCycles`; a non-empty placeholder histogram or a count/playhead disagreement is a
  mismatch (exit 12). At the relax→log boundary the live schedule computes the real bounds/bins.
- **Log-phase encoding** (when `phase == "log"`): `histogramMinEv/maxEv` are the real finite bounds with
  `max > min`, `histogramBins` length `histogramSize`, `logCycles`/`logAccepted` equal the partial row values.
  Every non-blocked log cycle advances `phaseCycles` and records exactly one histogram count, so
  **`logCycles == phaseCycles`** (not merely `<=`), with `phaseCycles <= config.logCycles`; the histogram
  invariant `underflow+overflow+Σbin == logCycles`, `logAccepted <= logCycles`, and
  `logAccepted == accepted in phase` hold. Relax fields remain present but are not used (require finite
  sum/count from the completed relax phase; `relaxSampleCount == relaxCycles`). The row for `alphaIndex` may be
  absent only when `logCycles == 0` and `phaseCycles == 0`; otherwise a row must exist and match the payload's
  `cycles == logCycles`, `accepted == logAccepted`, histogram counts/under/overflow/bounds/bin_count. Rows for
  indices `< alphaIndex` must exist complete (`cycles == config.logCycles`, invariants); rows for indices `>
  alphaIndex` (and any row at `alphaIndex` during relax) are rejected as mismatch (exit 12).
- **Boundary representation**: `phaseCycles == phase length` is a valid checkpoint encoding meaning the phase's
  final cycle has been counted and phase bookkeeping is pending. On decode/resume, the extension deterministically
  performs the pending bookkeeping before the next cycle: relax boundary computes center/bounds and enters log
  with `phaseCycles=0`; log boundary finalizes that alpha (validate/complete its row), increments `alphaIndex`,
  and enters next relax with `phaseCycles=0`; if that finishes the last alpha (`alphaIndex > alphaCount`), the
  schedule is done and a non-completed `.mcs`/DB is a mismatch (exit 12) because a completed state should have
  been written. A checkpoint taken before any cycle uses `phaseCycles == 0`.
- Validation failures (format/version/lengths/bounds/unknown keys/state_sha256/config/checkpoint/row mismatch)
  are exit 12; no overwrite or reset. Valid resume continues with `checkpointCycles`/`checkpointMcs` equal to
  `.mcs`; `state_sha256` is recomputed over exact bytes.

### 3.4 Creation, atomicity, concurrency, and cleanup

- Fresh DB creation uses a hidden temp file in the shard, `journal_mode=DELETE`, `foreign_keys=ON`, schema +
  `schema_info` transaction, close, fsync, atomic rename, directory fsync; temp guard removes on failure.
  Existing DB is validated read-only in preflight (reject symlink ->16) and opened for updates only after
  context+engine construction. No `-wal`/`-shm` sidecars; no lock file; one process per job prefix
  (ADR 0019); bounded busy timeout; lock/I/O failure ->16. All updates are single SQLite transactions; failed
  transaction rolls back leaving prior DB state.
- Checkpoint ordering: `.mcs` atomic write first, then one SQLite transaction. Crash between can leave one
  checkpoint difference; resume fails closed on counters/config/hash mismatch with exit 12, never auto-merges
  or deletes. No filesystem writes outside shard; `<p>-mmcfe.db` remains a reserved redirect name; symlink
  target rejected; solver never deletes/truncates DB; cleanup is `mocassin clean` later.
- Size bounded by §2.2 bin budget; free-space warning remains; no automatic pruning.

### 3.5 `--no-state` versus authored `NoSaving`

These are distinct contracts (spec-06/17/18/19):

| Aspect | CLI `--no-state` | Authored job `NoSaving` flag |
| --- | --- | --- |
| `.mcs` reads | None; starts fresh; ignores existing state/completed/equilibrium | Normal resume read (`<p>-run.mcs`; completed 18/equilibrium as usual) |
| `.mcs` writes | None; forces in-memory `NO_SAVING` | None (engine never calls sink; `request_state_save` returns `UNAVAILABLE`) |
| Plain MMC | Fresh run; no state file read/write | May resume existing state; no new state write; fresh if none exists |
| MMCFE DB preflight | Validates existing DB schema/rows read-only; must have **no** `mmcfe_runs` row for this job else exit 12 before modify; never reads `mmcfe_resume`/resume state | Validates existing DB; may resume only when `.mcs` + matching resume/DB exist; missing `.mcs` with existing run row ->12; no `.mcs` + no run row -> fresh |
| MMCFE DB writes | Fresh DB created after engine construction; no `mmcfe_resume`; logs `mmcfe_runs`/`mmcfe_alpha` rows (alpha completion/terminal) and terminal status | New/fresh DB created after engine construction; existing resumed rows continue; no `mmcfe_resume` creation/update (no `.mcs` checkpoint); pending `mmcfe_alpha` rows/status committed at alpha completion/terminal; an existing valid `mmcfe_resume` from the resumed checkpoint is left unchanged (never matched to a new `.mcs` write) |
| Existing `.mcs` + `--no-state` | Ignored; not rewritten/deleted | Used for resume normally |
| Existing `mmcfe_runs` row with no `.mcs` (stateful) | Rejected 12 | Rejected 12 |
| Rerun after DB complete | `--no-state` rejects existing run row 12 (no truncation/deletion) | Stateful rerun sees completed `.mcs`+DB -> 18 (if `.mcs` written); a NoSaving run wrote no `.mcs`, so next stateful run sees DB run but no `.mcs` ->12 (documented fail-closed) |
| `--no-state` + NoSaving | `--no-state` dominates (no read) | N/A |

`--validate-only` never selects extensions (exit 10 for extension flags), never opens/validates `mmcfe.db`, and
uses 17C default resume rules (so a completed-below-target `.mcs` returns 12 there; a plain MMC completed state
at/above target returns `already-completed`).

## 4. CLI MMC run/resume path

### 4.1 Run path wiring

- Remove the 19A `job.kind == Mmc` rejection in `run::execute` and `run::validate_only`; keep 19C extension
  selection rules (19D registers `mmcfe` in the registry). `dry_run` stays write-free; `reject_unsupported`
  delegates extension selection to 19C.
- Shard, prefixed append logs, signals, free-space warning, logging/events match 19A. `job loaded` logs
  `kind="mmc"` and model signature; no KMC-only fields active. `--threads > 1` and `--jump-log-max-ev` are
  accepted and logged no-ops for MMC.
- State/resume path follows §3.2/§3.5:
  - `--no-state`: skip `.mcs` read, force `NO_SAVING`, fresh; no `<p>-run.mcs` write; solver.json state nulls.
  - Authored `NoSaving` without `--no-state`: still load `<p>-run.mcs` via `FileStateSource::with_prefix`.
  - `load_mmc` only `<p>-run.mcs` (never `<p>-prerun.mcs`/`.bak`); `NoMmcStateFile` handled per §3.2;
    probe/read/decode/binding/phase errors map 16/12/13; corrupt/mismatched run never falls back.
  - Record `state.run = "<p>-run.mcs"` when a resume file is selected or a write succeeds; `state.prerun`
    always null. `LoadedMmcResume` supplies `ContextOptions.resume` and `MmcOptions.resume`; completed returns
    18 with no state/DB/extension init/finalize; equilibrium (plain MMC) returns 0 reason `equilibrium` with no
    new write; run/aborted resumes continue with restored cumulative wall time/goals/counters/energy samples.
  - `--seed` replaces job seed via `load_job_with_seed`; effective seed hash in `.mcs`, `solver.json`,
    `mmcfe_runs.seed_hash`. `--no-state` and `--seed` can combine.
- Engine construction/run: `MmcEngine::new` with `MmcOptions` including resume and optional
  `ExtensionSession`; prefix-capable `MmcFileStateSink::with_prefix` wrapped by recording/checkpoint sink; pass
  signal cancel, progress sink, sink, `SystemClock`. `MmcEngine::run` drives cycle/block/hook order; final
  dump/solver.json on Ok; error dump/log/solver.json on Err.

### 4.2 Statistics, logs, events, and solver.json

- **MMC progress statistics seam (decided)**: `MmcProgressSink` in `mmc/progress.rs` gains an additive default
  no-op method `on_statistics(&mut self, snapshot: &MmcStatisticsSnapshot<'_>)` mirroring KMC
  `ProgressSink::on_statistics`. `MmcStatisticsSnapshot<'a>` is a public borrowed view
  `{ progress: MmcProgress, context: &'a SimulationContext, statistics: &'a MmcStatistics }`; the MMC engine
  calls it at each block boundary with current state/statistics before/alongside `on_progress`. The CLI
  implements it to apply the ~1 % `DumpCadence` (single MMC phase), write progress dumps via the shared
  formatter, emit `sim.progress` JSON events when `--log-format json` (mcs/target/rate), and handle SIGUSR1
  dump requests. Existing test progress sinks inherit the default no-op unchanged.
- **MMC dump views**: `StatisticsDump::from_mmc` keeps library compatibility; 19D adds
  `from_mmc_with_paths(summary, statistics, context, paths)` (used by the CLI) plus
  `from_mmc_progress(progress, statistics, context, paths)` for progress dumps and `from_mmc_error(error,
  context, statistics, wall_time_s, exit_code, paths)` for post-construction errors. `from_mmc_with_paths` and
  `from_mmc_progress` render the 18C `n/a` transport lines, numeric completion ETA where known, per-particle
  blocks, and `Final => Summary` with actual recorded `STATE_RUN=<p>-run.mcs` or `null` (and
  `STATE_PRERUN=null` for MMC); `from_mmc_error` renders the same per-particle/`n/a` fields but rates, ETA, and
  acceptance `n/a` with the error exit code and `ABORT_REASON=error` (matching `from_kmc_error`). `from_mmc`/
  17B `format_statistics_dump` retain null paths. `Status => Completion` uses job `target_mcs`; an MMCFE-owned
  below-target completion reports the actual `mcs / target_mcs` with `ABORT_REASON=completed`; MMCFE schedule
  progress/ETA is in MMCFE logs. `--no-state`/NoSaving null paths as recorded.
- Final dump emitted for Ok summaries (including engine-level `AlreadyCompleted`/`EquilibriumReached`) and
  post-construction errors; pre-engine `InitOutcome::AlreadyCompleted` shortcut emits no new dump (18C rule).
- Logs/events/solver.json unchanged: structured stderr/log with job/model/kind/stage fields; `sim.started`;
  `sim.progress` per cadence with `mcs`/`target`/`rate`; `sim.finished` existing fields/optional `state`
  (`completed`/`alreadyCompleted`/`cancelled`/`failed`); `solver.json` unchanged fields with
  `simulatedTimeS=0.0`, MMC abort vocabulary (`completed`/`equilibrium`/`timeLimit`/`rateLimit`/`cancelled`/
  `error`), prefixed run path/null prerun, counters sum of per-particle, optional error sanitized for extension
  failures. Atomic write after shard exists, including extension/load errors per 19C.
- Signals: unchanged 19A semantics; MMC block finish, `.mcs` save unless NoSaving/`--no-state`, flush logs,
  `solver.json` exit 15; second signal 15 immediate; SIGUSR1 dump. MMCFE checkpoint marks `cancelled`; next run
  resumes unless `--no-state`/existing-row restrictions.

### 4.3 Validation, dry run, and exit codes

- **`--validate-only`**: validates package/job and phase-0/phase-1 context/resume binding without creating
  shard/DB/state. 19C rejects `--extension`/`--extension-config` with exit 10 before package/shard (no
  extension-completion allowance, no MMCFE config/DB checks). With `!no_state` and `--io`/`--io-root` it
  loads `<p>-run.mcs` via `FileStateSource::load_mmc` with default `Normal` completion rule; completed
  at/above target -> `already-completed`; completed below target -> exit 12; corrupt/mismatch -> its exit code.
  Without an I/O location it validates fresh input. No full pre-flight; no mmcfe.db open.
- **`--dry-run`**: write-free; loads/validates MMC job, prints existing summary (`kind=mmc`), creates nothing,
  loads/initializes no extension; 19C rejects extension selection with exit 10.
- **Exit codes**: canonical table 0, 10, 11, 12, 13, 14, 15, 16, 17, 18 as mapped in §3.2:
  - 10 CLI parse/args/extension selector/config-map syntax/unknown-key/unknown-builtin/write-free/batch
    conflicts/redirect/traversal.
  - 11 package/schema.
  - 12 model/data: context/energy, `.mcs` binding/corruption/phase/goal, DB corruption/schema/version/rows/
    config/seed/hash/schedule, missing pair, completed-below-target without active MMCFE match.
  - 13 numerical/internal/solver panic/RNG state or non-finite acceptance product.
  - 14 time/rate limit (state resumable; DB failed message).
  - 15 cancellation.
  - 16 I/O: package/shard/log/state/DB path/symlink/open/lock/transaction/temp.
  - 17 extension error: load/ABI/path/duplicates, MMCFE semantic config/kind/break tolerance, initialize/hook/
    finalize failure/panic, state save attempt best effort.
  - 18 completed state already present (with matching completed DB when MMCFE active).
- No exit 5 in single-job; batch partial 5 unchanged.

## 5. Interaction with 19C, 19B, and HPC

- **19C (landed first)** owns the ABI, header, Rust trait/host/session/runner/loader/path policy, unified
  selector/config/registry, validation/error timing (`10` vs `17`), sanitized `solver.json.error`, KMC hooks,
  and ADR 0021. 19D consumes the exact frozen contract summarized in §1: six hooks, host callbacks/metadata/
  facts/scale/completion, `ExtensionSession`/`ExtensionHostView`, `builtin:mmcfe` registration in the CLI
  registry, name-keyed `--extension-config`. 19D does not edit `mocassin-extension` or define a parallel ABI.
  `MmcOptions` gains an optional session; the MMC host view is in `mocassin-solver` and implements the 19C
  `ExtensionHostView`; the MMC engine invokes hooks/groups/completion/finalization in the 19C order.
- **19B batch**: `batch` spawns `mocassin-sim --job` children with io-root/redirects/shared options; it now
  runs MMC jobs through the same child path and existing tally/exit normalization (0/18 success, 15 cancel,
  10-14/16/17 failure, first signal 15 precedence). `batch` rejects `--extension`/`--extension-config`
  (including `builtin:`) with exit 10 before creating shards and forwards `--no-extensions`; children load no
  extension, so package `mmcfe` config is inert and batch runs plain MMC only. No MMCFE orchestration in
  batch.
- **HPC**: `tools/hpc/` wrappers remain thin `mocassin-sim --job` invocations; no extension option is added.
  `mpi-run.py`'s allow-list remains the 19C/spec-19 list (`--no-extensions` allowed;
  `--extension`/`--extension-config` rejected exit 2); SLURM/PBS set no extension dir. Plain MMC runs work;
  MMCFE on a scheduler is a direct `mocassin-sim --job ... --extension builtin:mmcfe` site script call.

## 6. Tests

`#` marks a guard-removal/regression test that must fail if the new guard is removed. Every new guard has one.
All tests named here are scheduled for implementation; design freeze does not implement them.

### Solver crate

- `src/rust/crates/mocassin-solver/tests/state_prefixed_names.rs`:
  - `prefixed_mmc_sink_writes_prefixed_run_file` (`#`)
  - `prefixed_mmc_source_loads_prefixed_run_without_prerun_fallback` (`#`)
  - `prefixed_mmc_sink_rejects_a_symlinked_state_file` (`#`)
- New `tests/mmc_resume_extension.rs`:
  - `completed_mmc_state_below_target_is_rejected_without_the_extension_option` (`#`)
  - `completed_mmc_state_below_target_is_accepted_with_the_extension_option` (`#`)
  - `extension_completion_option_does_not_accept_bad_binding_or_non_completed_reason` (`#`)
  - `validate_only_default_rule_rejects_completed_below_target` (`#`)
- New `tests/mmc_extensions.rs` (MMC host/hooks using 19C test extension session/runner):
  - `mmc_hook_order_initialize_cycle_blocks_finalize_and_facts` (`#`)
  - `mmc_acceptance_scale_changes_acceptance_and_zero_scale_draws_no_rng` (`#`)
  - `mmc_owns_completion_suppresses_target_and_equilibrium_until_request` (`#`)
  - `resumed_owned_mmc_run_with_mcs_at_or_above_target_initializes_and_continues` (`#`)
  - `unowned_extension_session_at_or_above_target_initializes_finalizes_and_returns_already_completed` (`#`)
  - `mmc_completion_after_before_cycle_skips_cycle_and_after_cycle_includes_cycle` (`#`)
  - `mmc_extension_failure_exits_17_saves_error_state_and_finalizes_reverse` (`#`)
  - `mmc_request_state_save_coalesces_and_is_unavailable_under_no_saving` (`#`)
- `tests/statistics_dump.rs` additions:
  - `mmc_progress_and_error_dumps_use_na_transport_and_actual_state_paths` (`#`)
  - `mmc_final_dump_keeps_numeric_eta_and_final_summary` (`#`)
  - `mmc_progress_statistics_snapshot_matches_final_counters` (`#`)

### CLI unit tests (`--lib`, new `src/rust/crates/mocassin-cli/src/mmcfe/*` modules)

- `config.rs`:
  - `mmcfe_config_defaults_match_contract` (`#`)
  - `mmcfe_config_accepts_the_data_contract_example` (`#`)
  - `mmcfe_config_rejects_unknown_fields_wrong_types_nonfinite_and_out_of_range` (`#`)
  - `mmcfe_config_enforces_the_bin_budget_and_cycle_i64_limit` (`#`)
- `schedule.rs`:
  - `alpha_grid_has_alpha_count_plus_one_points_and_exact_max` (`#`)
  - `relax_mean_rounds_and_centers_the_histogram` (`#`)
  - `derived_finite_and_overflow_guards_reject_bad_range_mean_and_step` (`#`)
  - `log_phase_bins_underflow_overflow_and_computes_log_dos` (`#`)
  - `log_dos_nonfinite_for_occupied_bin_fails_17` (`#`)
  - `site_blocked_cycles_do_not_advance_mmcfe_phases` (`#`)
  - `schedule_completion_requests_engine_completion` (`#`)
- `resume.rs`:
  - `mmcfe_resume_payload_round_trips_and_hashes_exact_bytes` (`#`)
  - `mmcfe_resume_rejects_bad_format_version_unknown_keys_lengths_bounds_and_hash` (`#`)
  - `mmcfe_resume_rejects_config_and_checkpoint_mismatch` (`#`)
  - `mmcfe_resume_relax_phase_requires_documented_placeholder_histogram` (`#`)
  - `mmcfe_resume_accepts_phase_cycle_boundary_and_normalizes_pending_bookkeeping` (`#`)
  - `mmcfe_resume_relax_sample_count_equals_phase_cycles_and_log_cycles_equals_phase_cycles` (`#`)
  - `mmcfe_resume_rejects_phase_cycle_sample_and_row_count_disagreement` (`#`)
  - `mmcfe_resume_log_phase_boundary_requires_complete_matching_row` (`#`)
  - `mmcfe_resume_partial_alpha_row_rules_reject_missing_extra_or_mismatched_rows` (`#`)
- `db.rs` (temp-directory files + `rusqlite`):
  - `mmcfe_db_creation_matches_contract_schema_and_schema_info` (`#`)
  - `mmcfe_db_rejects_future_version_missing_tables_and_unknown_columns` (`#`)
  - `mmcfe_db_round_trips_run_alpha_rows_histogram_log_dos_and_resume` (`#`)
  - `mmcfe_db_transaction_rolls_back_alpha_and_resume_on_failure` (`#`)
  - `mmcfe_db_rejects_wrong_job_id_invalid_status_bad_blob_lengths_and_hash_mismatch` (`#`)
  - `mmcfe_db_rejects_a_symlinked_database_path` (`#`)
  - `mmcfe_db_creation_leaves_no_temp_or_partial_file_on_failure` (`#`)

### CLI integration tests

- `tests/run.rs` `[changed]`: replace `mmc_job_run_exits_10_but_dry_run_and_validate_only_are_allowed`
  with `mmc_job_dry_run_and_validate_only_are_write_free`; MMC run tests move to `mmc_run.rs`.
- New `tests/mmc_run.rs`:
  - `mmc_run_writes_prefixed_run_state_logs_and_solver_json_without_kmc_fields` (`#`)
  - `mmc_run_has_zero_simulated_time_and_no_prerun_state` (`#`)
  - `mmc_run_resumes_from_a_prefixed_run_state_and_continues` (`#`)
  - `mmc_completed_prefixed_rerun_exits_18_without_rewriting_state` (`#`)
  - `mmc_equilibrium_state_exits_0_with_equilibrium_reason` (`#`)
  - `mmc_no_state_starts_fresh_without_reading_or_writing_mcs` (`#`)
  - `mmc_authored_no_saving_resumes_existing_state_without_writing_mcs` (`#`)
  - `mmc_seed_override_is_recorded_in_solver_json_and_state` (`#`)
  - `mmc_validate_only_checks_prefixed_resume_and_writes_nothing` (`#`)
  - `mmc_validate_only_completed_below_target_rejected_without_extension_selection` (`#`)
  - `mmc_time_limit_exits_14_and_saves_resumable_state` (`#`)
  - `mmc_jump_log_and_threads_are_accepted_no_ops` (`#`)
  - `mmc_stdout_dump_has_na_transport_numeric_eta_actual_state_path_and_final_summary` (`#`)
  - `mmc_json_events_and_logs_carry_job_model_kind_and_mcs_fields` (`#`)
  - `mmc_shard_and_redirect_names_reject_traversal_and_reserved_mmcfe_db` (`#`)
- New `tests/mmcfe.rs` (uses `support::mmc_package` to tune job 2 target/settings/extensions in a temp copy):
  - `mmcfe_builtin_registered_in_19c_registry_and_runs_schedule` (`#`)
  - `mmcfe_database_matches_contract_shape_row_semantics_and_no_legacy_db` (`#`)
  - `mmcfe_package_config_is_inert_without_explicit_selection` (`#`)
  - `mmcfe_package_config_is_used_and_cli_name_map_overrides_it` (`#`)
  - `mmcfe_extension_config_map_shape_cap_unknown_key_and_missing_extension_exit_10` (`#`)
  - `mmcfe_unknown_builtin_and_extension_selection_in_write_free_or_batch_exit_10` (`#`)
  - `mmcfe_no_extensions_conflicts_and_runs_pure_mmc` (`#`)
  - `mmcfe_duplicate_name_or_path_and_invalid_package_config_exit_17_after_shard` (`#`)
  - `mmcfe_mixed_builtin_native_invalid_package_config_exits_17_before_resume_and_18` (`#`)
  - `mmcfe_semantic_config_kmc_job_and_break_tolerance_exit_17_without_db_or_state` (`#`)
  - `mmcfe_db_corrupt_schema_version_rows_or_hash_exit_12_without_side_effects` (`#`)
  - `mmcfe_db_symlink_or_io_lock_failure_exits_16_without_side_effects` (`#`)
  - `mmcfe_context_init_or_engine_construction_failure_creates_no_db_run_row` (`#`)
  - `mmcfe_fresh_row_inserted_after_engine_construction_and_resume_reopens_it` (`#`)
  - `mmcfe_runtime_failure_exits_17_saves_error_state_marks_db_failed_and_sanitizes_error` (`#`)
  - `mmcfe_resume_continues_mid_schedule_and_mid_alpha_without_duplicate_rows` (`#`)
  - `mmcfe_resumed_cancelled_run_with_mcs_at_or_above_target_completes_schedule_not_18` (`#`)
  - `mmcfe_completed_rerun_exits_18_and_requires_matching_completed_db_at_or_below_target` (`#`)
  - `mmcfe_missing_pair_or_schedule_mismatch_exits_12` (`#`)
  - `mmcfe_no_state_fresh_logs_without_resume_and_rejects_existing_db_run` (`#`)
  - `mmcfe_no_state_writes_alpha_rows_and_completed_status_without_resume` (`#`)
  - `mmcfe_no_state_ignores_existing_completed_mc_and_rejects_existing_db_run` (`#`)
  - `mmcfe_authored_no_saving_skips_mcs_write_and_resume_update_while_logging` (`#`)
  - `mmcfe_authored_no_saving_writes_alpha_rows_and_completed_status_without_resume_update` (`#`)
  - `mmcfe_authored_no_saving_existing_db_without_state_fails_12` (`#`)
  - `mmcfe_no_state_and_no_saving_failure_marks_failed_status` (`#`)
  - `mmcfe_same_seed_produces_identical_alpha_rows_and_log_dos` (`#`)
  - `mmcfe_logs_contain_alpha_phase_progress_and_eta` (`#`)
  - `mmcfe_writes_nothing_outside_shard_no_legacy_mmcfelog_and_leftover_temp_cleanup` (`#`)
- `tests/exit_codes.rs` `[changed]`:
  - remove MMC/extension from `exit_10_bad_arguments_unknown_job_mmc_extension_and_traversal`;
  - replace `exit_17_is_not_emitted_and_05_is_batch_partial_success` with
    `exit_17_extension_error_and_05_is_batch_partial_success` (`#`);
  - add `exit_10_mmcfe_selector_config_and_write_free_rules` (`#`) and
    `exit_12_mmcfe_state_and_db_mismatch` (`#`).
- `tests/signals.rs`:
  - `mmc_sigterm_finishes_block_writes_prefixed_state_and_exits_15` (`#`)
  - `mmc_sigusr1_dumps_mmc_statistics_without_stopping` (`#`)
  - `mmcfe_sigterm_marks_db_cancelled_and_resume_continues` (`#`)
- `tests/batch.rs`:
  - `batch_runs_an_mmc_job_without_extensions_and_preserves_exit_codes` (`#`)
  - `batch_still_rejects_extension_selection_before_creating_shards` (`#`)
- `tests/hpc_scripts.rs` / `tools/tests/test_hpc_scripts.py`:
  - `mpi_run_allow_list_keeps_extension_selection_rejected_and_no_extensions_allowed` (`#`)
- `tests/cli.rs` `[changed]`: extension expectations align to 19C unified contract (19C owns
  `tests/extensions.rs`); 19D adds `builtin:mmcfe` acceptance and keeps dry-run/validate-only extension
  rejection pinned by shared tests.
- `tests/extensions.rs` (19C file) adjustments: `builtin_selector` test now sees `mmcfe` registered in 19D
  (19D changes the fake/empty-registry expectation only as the two slices compose); no ABI test change.

### Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --lib
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test mmc_run
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test mmcfe
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test exit_codes
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test cli
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test extensions
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test signals
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test batch
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test hpc_scripts
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test state_prefixed_names
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_resume_extension
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test mmc_extensions
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test statistics_dump
python3 -m pytest tools/tests/test_hpc_scripts.py -k extension
./tools/verify.sh docs --require
```

Final freeze runs `./tools/verify.sh all --require` once after merging current `main`; `cargo deny` is part of
the policy gate and must pass for the new workspace dependency edges.

## 7. Non-goals, risks, and documentation update

### Non-goals

- No 19C ABI/loader/host/runner implementation or edit; no second C ABI; no subprocess host/remote deploy/GUI
  warning.
- No spec 28 UI/analysis/plots, `mmcfe.raw`/`mmcfe.eval`, spec 20/22 readers, 25C/26/27/31.
- No legacy formats/discovery (`mmcfelog.db`, `Job%05d`, `.mocprj`, `RoutineData`/UUID scan).
- No `.mcs` field/version/abort reason, `solver.json`, event, shard, package, manifest, or schema change beyond
  the existing data-contracts §5.4 `mmcfe.db`; no new external crate/version.
- No MMCFE orchestration in batch/HPC; no automatic cleanup/pruning/lock file; no reference MMCFE cdylib.

### Risks and mitigations

| Risk | Owner | Mitigation |
| --- | --- | --- |
| 19C/19D interface or CLI/config drift | Lead/builder (19C+19D) | Unified frozen contract at `d056671`; 19C lands first; 19D registers `builtin:mmcfe`, consumes exact hooks/callbacks/order and name-keyed config; never edits `mocassin-extension`; tests pin both error classes and order. |
| Resumed owned-completion hits MMC entry target check | 19D builder | With a session, MMC `initialize`/ownership declaration runs before entry target/equilibrium checks; owned run with restored `mcs >= target_mcs` continues to schedule completion; named hook + CLI guard tests. |
| Config/session validation order diverges from 19C for mixed selections | 19D builder | Effective-config selection and `ExtensionSession` construction run before state/resume/context/18; mixed builtin/native invalid package config test asserts 17 before 18 or state errors. |
| Stale original reference/discovery | 19D builder | Explicit-only selection; no scan/UUID/`mmcfelog.db`; tests prove package config inert and no legacy file; docs/ADR record retirement. |
| Schema drift from data-contracts | 19D builder | Exact §5.4 DDL generation/assertions; schema_info/version/column checks; no manifest/schema edit. |
| Cross-file `.mcs`/`mmcfe.db` crash state/resume mismatch | 19D builder | Single ordered checkpoint (`.mcs` then SQLite transaction), checkpoint counters/config/hash equality, fail-closed 12, no auto-merge/delete; explicit resume/boundary tests. |
| DB/config/hook error classification and partial side effects | 19D builder | Ordered preflight (§3.2): no writes in preflight; context/engine failure before DB row; specific 10/12/16/17 mappings; tests for corrupt/symlink/config/context/engine/init/hook. |
| `--no-state` vs authored `NoSaving` conflation | 19D builder | Separate table/semantics (§3.5); specific tests for each; specs updated. |
| Determinism/parity deviations unrecorded | 19D builder + owner | ADR 0022 + spec-19 §6.1 + parity matrix record relax mean, acceptance draw, caps/endpoint, `log_dos`; same-seed and no-draw tests. |
| Derived histogram arithmetic overflow/non-finite | 19D builder | Finite checks on relax sum/center/bounds/width/step and log_dos; exit 17; named guard tests. |
| Resume relax/partial row ambiguity | 19D builder | Fixed relax placeholder shape, inclusive phaseCycles boundary normalization, partial-row rules and tests. |
| Progress/stats seam/final dump paths | 19D builder | Concrete `MmcStatisticsSnapshot`/`on_statistics` seam; `from_mmc_with_paths`/progress/error views; tests for paths/below-target target display. |
| SQLite path/concurrency/cleanup | 19D builder | Single process/job; temp+rename/fsync; DELETE journal; busy timeout; symlink reject; shard-only; no delete; bin budget; free-space warning. |
| Dependency policy change | 19D builder | Existing workspace-only normal edges (`rusqlite`, `rmp-serde`, `sha2`, path `mocassin-extension`); no new external crate/version; cargo deny at freeze. |
| Batch/HPC expectation drift | 19D builder | Documented/locked: batch/HPC plain MMC, extension selection rejected, direct single-job MMCFE; tests pin allow-list/rejection. |

### Normative/documentation updates

Committed with this design freeze (review-required durable contract records; they state the target contract and
do not claim the slices are implemented until the code commits and current-state pages land):

- `dev/docs/specifications/data-contracts.md` §5.2: unified extension selector/config contract and exit 10/17
  split, `--no-state` vs `NoSaving`, MMC `--validate-only` resume, 19C/19D contract scope (no §5.4 schema
  change).
- `dev/docs/specifications/spec-28-run-monitoring-and-mmcfe-ui.md` §5: MMCFE parameter list reconciled
  (authored config fields; alpha current display/runtime; job temperature base; shard output folder).
- `dev/docs/specifications/spec-19-solver-cli-hpc-and-extensions.md`: §1 status/contract notes and the new
  §6.1 MMCFE v1 contract (config/defaults/bounds/alpha intervals/endpoint, derived guards, relax exact mean vs
  original ring, acceptance no-draw rule, `log_dos` left edge/`-inf`, completion ownership/break rejection, DB
  lifecycle/error mapping, `--no-state` vs `NoSaving`, completed-DB match at/below target, recorded parity
  deviations). §7 log/summary notes and acceptance/test-strategy/dependencies/risks prose remain for the
  implementation commits.
- `dev/docs/specifications/parity-matrix.md`: §7 `Extension ABI` and `MMCFE` rows record v1/builtin explicit
  selection, new `mmcfe.db`, and the deliberate deviations pointing to ADR 0022.
- New `dev/docs/adr/0022-mmcfe-schedule-and-history-contract.md` and `dev/docs/adr/README.md` row: records
  relax mean vs original ring, no acceptance draw for `Δ_eff <= 0` vs original unconditional draw, alpha
  range/caps/endpoint differences, and `log_dos`/empty-bin convention; alternative considered and consequences.
- `dev/docs/specifications/spec-17-mmc-engine.md`: clarify `NoSaving` write-only vs CLI `--no-state` and the
  19D CLI contract scope/status. The completion-hook body edits in spec-17 remain for the implementation
  commits.
- `dev/docs/specifications/spec-18-tracking-statistics-and-state-writer.md`: MMC progress statistics seam
  (`MmcProgressSink::on_statistics`/`MmcStatisticsSnapshot`), final-dump actual state paths vs library null,
  `NoSaving` write-only, 19D contract scope.

Implementation still updates (same change, after code): `spec-19` §7/acceptance/test-strategy/dependencies/
risks, `spec-17` completion-hook body/status as code lands, `quality-strategy.md` (tests/coverage),
`dev/docs/specifications/README.md`, `README.md`, `AGENTS.md` current-state status,
`docs/reference/cli.md` (unified extension options, MMC run/resume/MMCFE, no-state/NoSaving, validate-only,
batch/HPC), `dev/docs/development/solver-architecture.md` (CLI `mmcfe` module, SQLite ownership, MMC
host/extension seam, dependency edges), and Rust doc comments that currently say CLI MMC is 19D. No
ADR/manifest/generated-contract changes beyond ADR 0022 and the existing `mmcfe.db` contract.

### Expected implementation paths

- `src/rust/crates/mocassin-cli/Cargo.toml` (`rusqlite`/`rmp-serde` normal moves, `sha2` normal edge;
  `mocassin-extension` path edge from 19C).
- `src/rust/crates/mocassin-cli/src/{main,cli,run,statistics}.rs`; new `src/rust/crates/mocassin-cli/src/
  mmcfe/{mod,config,schedule,resume,db,extension}.rs`; small CLI hook into 19C built-in registry for `mmcfe`;
  `tests/support/mod.rs` helper for tuned MMC/MMCFE packages.
- `src/rust/crates/mocassin-solver/Cargo.toml` (already gains `mocassin-extension` from 19C),
  `src/rust/crates/mocassin-solver/src/mmc/{engine,run,options?,progress,error,sink,mod}.rs`, new MMC
  extension host module (e.g. `mmc/extension.rs`), `src/rust/crates/mocassin-solver/src/state/{file_sink,
  source,resume}.rs`, `src/rust/crates/mocassin-solver/src/statistics/format.rs`.
- New/changed tests in §6; normative docs above; `docs/reference/cli.md`; implementation doc comments.

## 8. Open questions for the design reviewer

1. Confirm ADR 0022's recorded parity deviations (exact relax mean vs original 100k ring, no acceptance draw
   for `Δ_eff <= 0`, `[0,1]`/caps/`>=1` cycles/exact endpoint, `log_dos` left edge with `-inf` empty bins) and
   their approval as deliberate clean-break behavior.
2. Confirm the MMC final/progress dump change from hardcoded null state paths to actual recorded
   `STATE_RUN=<p>-run.mcs` (library `from_mmc`/17B delegate keeps null), and the `MmcStatisticsSnapshot`/
   `on_statistics` additive seam in spec-18.
3. Confirm the `--no-state`/authored-`NoSaving` split in §3.5 (NoSaving still reads/resumes and writes DB
   log/status without `mmcfe_resume`; `--no-state` is no-read fresh and rejects an existing DB run with 12).
