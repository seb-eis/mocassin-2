# Solver Architecture

The Monte Carlo solver is a separate Rust process, `mocassin-sim`. It consumes only the immutable simulation
package (`.msl`) and command-line arguments. It never reads project JSON and never writes `.msl` or `.msr`.
Results are written as per-job state files, which a separate `mocassin collect` command stores in the `.msr`
sidecar.

This page describes the spec-13 foundation and the spec-14 simulation context: the crate graph, the
package-reader pipeline, the runtime data model, the context build, the RNG streams, and the CLI skeleton.
specs 15–19 add the energy engine, KMC/MMC loops, tracking, state writing, and the production CLI.

## Crate graph

```text
mocassin-cli
   ├──► mocassin-msl ──► mocassin-types
   ├──► mocassin-rng
   ├──► mocassin-types
   ├──► mocassin-solver
   ├──► mocassin-extension
   ├──► rusqlite (workspace-pinned; <p>-mmcfe.db only)
   ├──► rmp-serde (workspace-pinned; MMCFE blobs)
   └──► sha2 (workspace-pinned; MMCFE hashes)
mocassin-solver (spec-14+)
   ├──► mocassin-types
   ├──► mocassin-rng
   ├──► mocassin-msl (dev-dependency: fixtures only)
   ├──► mocassin-state (18A)
   └──► mocassin-extension (spec-19C)

mocassin-state
   ├──► mocassin-types
   ├──► mocassin-rng
   ├──► serde / serde_bytes / rmp-serde / thiserror
```

The spec-14 manifest removed the then-unused `mocassin-state`, `mocassin-extension`, and `rayon` edges (review
F-15). Spec 18A restores `mocassin-state` for the real `.mcs` implementation; 19C implements
`mocassin-extension` (ABI/header/trait/host/session/runner/loader) consumed by both the solver and the CLI;
`rayon` returns only for a measured parallel initialization in spec-29. The state crate never depends on the
solver or extension crate.

| Crate | Responsibility |
| --- | --- |
| `mocassin-types` | Payload DTOs, typed dense IDs, validated runtime model/job/lattice types, read limits; no I/O |
| `mocassin-msl` | Read-only SQLite reader, schema/version/provenance checks, bounded Zstd+MessagePack decode, validation, canonical projection/signature re-encoding |
| `mocassin-rng` | SHA-256 seed derivation, ChaCha12 streams, bounded draws, 64-byte resume state |
| `mocassin-solver` | Simulation context, energy engine, KMC, MMC, trackers, statistics, `.mcs` file-sink adapters |
| `mocassin-state` | Neutral MessagePack `.mcs` schema, semantic validation, reader, atomic writer |
| `mocassin-extension` | Versioned extension trait and C ABI |
| `mocassin-cli` | `mocassin-sim` parsing, single-job KMC/MMC and batch execution, built-in `mmcfe` and `<p>-mmcfe.db`, logging, dry-run inspection, exit codes |

Rules:

- `mocassin-types` has no SQLite, Zstd, tracing, or CLI dependency.
- `mocassin-msl` is the only crate that opens the `.msl` package database, decodes package payloads, and
  re-encodes canonical projections; it never writes a database. The CLI `mmcfe` module owns the shard-local
  `<p>-mmcfe.db` SQLite database with workspace-pinned `rusqlite`, `rmp-serde`, and `sha2` (19D).
- `mocassin-rng` is the only crate that names `rand_chacha` state APIs. The `RngStateV1` bytes are a
  first-party contract.
- The CLI uses the reader and RNG directly for inspection and its `mocassin-solver` edge for the single-job
  KMC/MMC run paths; the solver core is a library and does not own a second reader.
- `Package` holds a SQLite connection and is not `Sync`. Parallel jobs open separate packages in separate
  processes; `batch` opens one package in the supervisor for job-id validation and one per child `mocassin-sim
  --job` process for execution.

The module layout is defined in [Code structure](code-structure.md) §2.2.

## Package read pipeline

```text
jobs row
  → models row (Zstd frame)
  → declared-size check → bounded decompress
  → non-allocating MessagePack scan (budgets, depth, lengths, duplicate keys)
  → typed decode
  → runtime mapping
  → index/length/finite/kind/tracker validation
  → parameterization signature re-encode
  → lattice signature re-encode
  → column/payload cross-check
  → JobPackage
```

1. **Open.** The reader rejects a missing or unreadable path before SQLite opens it, then opens with
   `SQLITE_OPEN_READONLY`, `query_only=ON`, `foreign_keys=ON`, and a bounded busy timeout. A `0444` package on
   read-only media opens normally and needs no `-wal`/`-shm` sidecar.
2. **Identity.** `application_id` (`0x4D4F4353`), `user_version` (1), and `schema_info.format_version` (1) must
   match. The reader requires the tables and columns it uses and the nine `schema_info` keys. The model
   provenance strings must be **non-empty** and then equal the `schema_info` rows; an empty payload and empty
   schema values are rejected rather than accepted as a matching pair.
3. **Decode.** Each payload is one standard Zstd frame. The reader checks the declared decompressed size (or
   streams with a hard limit when none is declared) against a byte guard before allocating. The MessagePack
   scan walks the document without allocating per element and rejects an element budget, depth, declared length,
   duplicate known key, or per-field count violation. Only then is the typed document decoded.
4. **Validate.** Every index and length in the particle, structure, environment, energy, transition, simulation,
   job, and lattice sections is checked; NaN/Inf is rejected where the schema requires a finite value; state
   codes and tracker entries are checked against the particle count and path length; jump-count prefix sums,
   kind bits, and normalized field directions are checked. The particle table requires index 0 to be void with
   zero charge and `is_vacancy == false` (the spec-08 writer marks the synthetic void particle as not an
   authored vacancy); a `true` flag at index 0 is rejected. Each rule must preserve the non-void particle-symbol
   multiset and charge within `1e-9`; `path_vector`/`length` must match the per-node movements and the cell
   vectors; optional direction `node_displacements` must match the path length and be finite. Abstract rules
   carry no movement or Cartesian field vector. Spec-15 derives each direction/rule charge transport from
   `node_displacements` and the rule's `q(S2) - q(S0)` charges, and rejects a non-finite computed field term;
   legacy packages without `node_displacements` remain readable but fail closed on a nonzero field. See
   [the simulation package format](../../../docs/reference/msl-format.md) and the spec-13 design.
5. **Signatures.** The six-field parameterization projection and the five-field lattice projection are
   re-encoded with the fixed-width canonical writer and compared with the stored signatures. The compiled-model
   signature is an identity string and is not re-encoded.
6. **Job.** The job row's payload-derived columns must equal the payload values; the seed must be 32 bytes. A
   job row whose `model_id` or `lattice_id` row is absent is a package-class error (exit 11), not
   `JobNotFound` (exit 10). The result is a validated `JobPackage`.
7. **Effective seed.** The package seed is written into `JobPackage.seed`; an optional `--seed` override is
   passed through `Package::load_job_with_seed`, which replaces that field after validation. A spec-14 consumer
   always reads the effective seed from `JobPackage.seed`, matching design §2.3.

The reader does **not** run `PRAGMA integrity_check` and does **not** mirror the `PKG` diagnostics. Those belong
to `mocassin verify`; the solver checks only the data it consumes. The package format and its fields are in the
[simulation package format](../../../docs/reference/msl-format.md).

## Read limits

| Limit | Default |
| --- | ---: |
| Model / job / lattice payload | 512 MiB / 8 MiB / 512 MiB |
| Model / job MessagePack elements | 512,000,000 / 1,000,000 |
| MessagePack depth | 8 (the model nests five container levels) |
| Total positions (`A*B*C*P`) | 500,000 (matches `SupercellGenerator.MaximumPositions`; also ≤ signed 32-bit linear index) |
| P1 positions per cell | 10,000 (matches `UnitCellVectorEncoder.MaxP1Positions`) |
| Particles | 64 |
| Rules / directions / collections | 1M / 1M / 4,096 (`max_rules` matches the default `CompilationOptions.MaxRuleCount`, an `init` option; raise `ReaderLimits` if raised) |
| Pair / cluster tables | 1,000,000 each |
| Pair links | 16M total, 65,536 per position |
| Path nodes / tracker entries | 10 |
| Extensions / simulations | 256 / 4,096 |

The lattice guard is `4 × a × b × c × position_count` in checked 64-bit arithmetic, capped by the lattice byte
limit. The expected particle array is exactly `a*b*c*position_count` bytes. A limit violation is a structured
error, never a panic or an unbounded allocation.

## Runtime model

The reader produces the types spec-14 consumes:

- `ParameterizedModel`: particle table, structure (positions and per-position environments), energy tables,
  transitions, simulations, and derived counts.
- Positions are in canonical P1 order with `vector4 = [0, 0, 0, P]`, a site index, a stable flag, and a `u64`
  allowed-particle mask reconstructed from the payload's particle list.
- Environment pairs are one entry per periodic image: `target_position`, relative integer `offset`, and the
  shared pair-table index (payload `energy_id`). Spec-14 expands `cell + offset` into the supercell target;
  spec-13 does not.
- Energy tables keep payload order and strides; the pair table is `particle_count²` per table. Spec-14
  converts the site table, environment vectors, and cluster rows to kT once and exposes `ev_to_kt`; spec-15
  scales each remaining model-table read (a pair delta or a raw-tuple cluster energy) exactly once per read.
- Transitions keep collections, directions, rules, `jump_count`, the derived prefix-sum `jump_offsets`,
  `jump_mapping`, and the tracker mappings. `tracker_order` is variable-length with a `0xFF` sentinel;
  `mobile_tracker_order` is the optional path-node identity permutation (absent legacy packages fail closed at
  KMC use).
- `DirectionPool` was the spec-13 placeholder (`direction_count`, P1 `(PositionId, ParticleId)` members, and a
  `slot_of` map). Its `PositionId` is contractually the P1 index, so it could not represent the supercell pool
  member; spec-14 feature 4 retired it and replaced it with `context::pools::SelectionPools` (`PoolMember { env:
  EnvId, particle }`, a global `slot` map, a per-P1 `pool_of`, reserved per-pool capacity). `JumpStatus` remains
  the CSR container (`offsets: Vec<u32>`, `links: Vec<JumpLink>`); `JumpLink` is now
  `{ sender_path_id: u8, receiver_path_id: u8, link_id: u32 }`, with `link_id` indexing the receiver's owner-major
  forward list (review F-2). The context builds the jump status only for the job simulation's active collections;
  the payload direction tables are a union across collections. `DirectionPool`'s removal and the `JumpLink` field
  change are the spec-14 public Rust API break (no format change).
- `JobPackage`: job id, kind, shared model, initial lattice, settings, effective seed, optimizers, extensions,
  instruction, and doping summary.

Hot data uses flat arrays, `u32`/`u8` indices, and `u64` masks. `HashMap` is not used in a per-cycle structure.
The model cache may use a hash map; it is not a hot path. All hot arrays are allocated at load/initialization;
spec-14 owns the no-allocation-in-cycle proof.

## Simulation context (spec-14)

`mocassin_solver::context::SimulationContext::initialize(job, options, cancel)` builds the runtime state once per
job from the validated `JobPackage`. It performs no I/O, never re-reads the package, and allocates every hot
array once. Later steps consume it read-only or through the documented update helpers; they do not add fields.

```text
SimulationContext
├── job: JobPackage                 shared Arc<ParameterizedModel> + lattice + settings + seed
├── dimensions [A,B,C,P], pc        checked index/wrap helpers, EnvId vs PositionId
├── lattice                         particles, flags (stable/mobile/tracker), mobile masks, mobile tracker ids
├── links                           owner-major per-P1 pair-link CSR + inverse routing index + cluster assoc
├── clusters                        instances, centre index, occupation codes/ids, per-centre energies
├── energy                          site table, site+pair owner vectors (kT), field scale
├── pools                           KMC supercell direction-count pools, selectable count, slot maps
├── jumps                           KMC per-(P1,direction) receiver-major links
├── trackers                        mobile/static index space and the mobile-position mapping
├── counters, goals, normalization  zeroed counters, MCSP goals/block size, K_fix/K_auto/K_norm/dof/dt
├── rng, time_s, lattice_energy_ev  effective stream, simulated time, exact initial total energy
└── origin, limits, _not_sync       fresh/resumed, ContextLimits, explicit PhantomData<Cell<()>>
```

**Links and orientation.** A payload pair link on P1 position `O` is stored at its **owner** (the interaction
centre) and points at its partner; the table is row-major `[owner particle][partner particle]`. The runtime keeps
an owner-major CSR over P1 positions (`{partner_position, offset:[i32;3], pair_id, cluster assoc}`) plus a
compact **inverse** CSR over partner P1 positions (`{owner_position, link_id}`). The owner's site+pair vector is
`site + Σ table[pair_id][p_owner][particle at partner]`. A change at `V` updates the vectors of every owner in
`inverse(position(V))`, with the owner's table and the owner's row; the sender's table is never applied. This is
the original's receiver-owned link list, expressed as a compact index instead of one copy per supercell cell, so
500k positions stay bounded. The image arithmetic (`owner_cell ± offset`) is evaluated in `i64` with
`rem_euclid`, so an `i32::MAX` offset cannot overflow; the reader's offset bound is the only input check needed.
Links are sorted by `pair_id`, then partner, then offset, which fixes the f64
summation order. A missing reverse link means the payload has no interaction in that direction and is not an
error.

`linked(a, b)` (spec-17's local-update test) is true iff the payload has an interaction in either direction: owner
`a` with partner `b`, or owner `b` with partner `a`. It is evaluated over `link_range(position(a))` and
`incoming(a)`; it never synthesises a reverse link and is not an energy shortcut (the energy is the owner's row).

**Energy engine (spec-15).** Feature 1 exposes `EnergyEngine::new(&mut context)`,
`EnergyEngine::transition_energies`, `TransitionEnergies` (including the no-field barrier accessors), and
`acceptance_exponential(barrier, use_fast_exp)`. The `useFastExp` kernel is the range-reduced cubic-residual
approximation with libm fallback outside `[-700, 700]`, deliberately not the original `FastExp32RmsError`
(spec-15 §8); libm is the default. Feature 2 adds `EnergyEngine::apply_state_change`. Feature 3
adds `EnergyEngine::exchange_energies` (returning `ExchangeEnergies { s0, s2 }`) and
`EnergyEngine::apply_exchange`, both sharing the same fixed sequence. The supported composition is a short-lived
engine per call; no struct may hold both the context and a second mutable engine borrow. Evaluation allocates
nothing and mutates nothing. MMC exchange applies each side's cross-term independently (deviation D-7).

S0 and raw S1 read the context vectors; raw S1 also adds the current cluster term at each path-node centre
(nodes `1..L-1`, node 0 excluded) with the S1 particle in the centre slot, matching the original environment energy
(spec-15). The S2 correction walks **every** path node's own forward links —
changed and spectator receivers alike — because the vectors sum every link. The partner-change test is only a
zero-delta skip; there is no receiver-change or structural-stability filter. The jump-status table is not the
source: it keeps one sorted receiver link per ordered path pair and filters receivers by structural stability.
The original additionally excluded initially-void receivers, which spec-14 fixed. Duplicate periodic images and
structurally unstable receivers still require the exact owner-link walk (spec-15 §3; round-1 F-1, round-2 F-10).
Cluster S2 tuples are built once from the final state and resolved through `cluster_lookup`; void centre/member
tuples use the zero row without a lookup. A present v1 `static_correction` fails closed with exit 12, a
non-finite field term is exit 13, and other computed non-finite energies are invariant failures.

`apply_state_change` commits in the frozen order: resolve the affected final tuples before the first mutation;
write particles and refresh each changed environment's flags; permute the mobile tracker ids through the rule's
compiled `mobile_tracker_order` state-flow identity permutation; update pool
membership; distribute the owner-major pair deltas to every `incoming` owner (owners outside the path included);
rebuild each affected cluster; and add the exact `ΔU`. The affected set is the union of the member-side
`ClusterAssoc` route from `incoming(V)` and `centres(position(V)) × cell(V)` for every changed environment
(spec-15 §4/§6; F-3). The engine enumerates that union without a fixed scratch array and deduplicates by the
stored final code: an instance whose stored raw code already equals the freshly built final tuple is a
zero-delta skip, so a shared or centre-only instance is rebuilt and accounted exactly once. The pre-commit row
`C` is read immediately before the overwrite that replaces it, and the cluster difference uses that captured
value (round-2 F-11). The incremental total applies the 0.5 pair factor once and weights every unchanged
owner's pair delta by that owner's `STABLE` flag, because the total sums pair rows over stable environments only
(spec-15 §5; F-2). A changed row's after-value is read after the owner pass, so it already contains the
intra-path pair changes. Flags follow the spec-14 rules (`STABLE`/`MOBILE`/`HAS_MOBILE_TRACKER`, never a
full-array scan). Tracker ids follow the rule's compiled `mobile_tracker_order` state-flow identity permutation:
entry `i` moves path node `i`'s pre-state identity to its destination node, so a spectator whose particle value
is unchanged still transfers identity when its state-flow pairing maps it elsewhere; a non-void destination keeps
the assigned id even when its branch is classified immobile (original tracker-follows-particle behaviour, reachable
with a stable void-donor reverse rule), and `HAS_MOBILE_TRACKER` follows live id ownership; only a void destination
holds no id.
The rule's `tracker_order` is the independent global-tracker index and is not the permutation source; an absent
legacy `mobile_tracker_order` fails closed before mutation with an actionable rebuild error. Counters,
histograms, tracker values, and time are never touched. The MMC exchange shares the kernel and applies each
direction's own cross-term, recorded as deviation D-7; MMC has no tracker identity contract.

**Implementation evidence (feature 4).** `tests/allocation.rs` now also proves zero allocations after
construction for `transition_energies`, `exchange_energies`, `apply_state_change`, and `apply_exchange` on
the populated fixtures, with an unchanged memory plan. `benches/energy.rs` is the `energy` Criterion bench
(medians 0.813 µs on the 2×2×2 fixture and 1.320 µs on the 10×10×10 clone); the medians and runner class are
recorded in `tests/reference/bench/step-15-energy.json` and the `rustEnergy` entry of `baselines.json`.

**Clusters.** A cluster link's `byte_position` is the environment's own slot (slot `0` = a centre). A cluster
table can have **more than one centre**: the writer adds slot `0` to every P1 position of the centre site, so the
runtime keeps **one instance per slot-0 link** (not one per table). Each instance has its own slot geometry, raw
occupation code, canonical code index, and centre energy vector; a `centres` CSR over P1 positions lists the
instances centred there (one per table centred on that position). A slot's cluster association (`ClusterAssoc
{ instance, slot }`) is attached to the instance centre's **forward link** whose partner is that member, so a
change at the member updates the instance's code and centre energy through the same inverse index. Cluster
interactions are counted once per instance **and per cell** (the same instance geometry exists in every cell), so
they are kept out of the site+pair vector and the total uses
`Σ site + 0.5 × Σ pair + Σ_instances Σ_cells cluster`. The v1 payload does not persist the per-centre member
offset; the context derives each instance's slot from the candidate position or, failing that, the unique image of
the slot's **member site** (slot 0 is `[0,0,0]` by definition) and fails closed when the image is absent or
ambiguous (OD-1). The multi-centre member-site image is the accepted space-group transport, not a cross-image.

**Cluster codes (spec-11 amendment 2).** The writer emits one canonical code per symmetry-reduced orbit and, where
needed, an optional per-table `code_expansions` map (`expanded_codes`, `canonical_indices`). The context builds the
raw slot tuple and resolves it with `ClusterTable::lookup`: `Canonical(index)` stores the canonical code id;
`MissingFromMap` is a corrupt-package data error; `ExpansionMapAbsent` is the distinct recompile-required error for
a pre-map package. The solver never re-derives symmetry, sorts the tuple, or falls back to a neighbouring code.
The contract is implemented by the package writer and reader; the simulation-context specification consumes it.

**Jump status.** One status per `(P1 position, direction)` (`status = direction * P + position`). At the
representative start, or when the direction is not mapped into the selected bucket, the path is resolved from the
direction's relative node encodings with node `0` replaced by the selected position. A direction mapped into a
translation-equivalent cross-bucket start reconstructs each path node from the selected position's `fractional`
coordinate plus `node_displacements` (position and relative cell offset), and inconsistent/absent geometry fails
closed at initialization. For every ordered
sender/receiver path-node pair, the **receiver's** forward link that targets the sender is stored as
`JumpLink { sender_path_id, receiver_path_id, link_id }` (`link_id` relative to the receiver's P1 list); the
receiver's cluster associations travel with that link. The receiver filter is the compiled structural stability,
not the initial particle, and the bound is `L*(L-1) ≤ 90` with an invariant error instead of the original's
unchecked 56-entry buffer. The link count is determined by a counting pass and checked against the jump-status
caps before allocation.

**Goals, normalization, resume.** `mobile_count` is the active-simulation mobility classification from
`context/mobility.rs`: the original `GetMobilityType` branches are derived from active collections, directions,
rule state codes, and path positions, independent of `position.stable` (KMC unstable-node S1 particle and all
non-void particles at path nodes whose state codes select the stable-path branch; MMC changed node-0 particle at
starts and unchanged node-1 particle at ends), with optional `fractional` P1 coordinates reconstructing translated
equivalent path nodes; a cross-bucket package whose translation geometry is absent, ambiguous, or inconsistent with
the direction path fails closed with exit 12 and a rebuild message, while legacy packages without cross-bucket
mappings still initialize. Passive path species are mobile, and every non-void particle at a KMC stable-path node is
mobile by the state-code branch; particles matched by no active branch are immobile and excluded from
`mobile_masks`, `mobile_count`, tracker ids, goals, and statistics. KMC goals and tracker index space, and the
MMC target, sample interval, and break window, are fixed from the job's initial-lattice `mobile_count`
(`NumberOfMobiles`) rather than a resumed or swapped lattice; a KMC tracker identity can still follow its particle
into an immobile non-void destination.
`lattice.mobile_masks` is part of the memory plan. `prerun = pre_run_mcsp × mobile_count`,
`main = target_mcsp × mobile_count`, `total` rounded up to a multiple of 100, block = `total/100`; a zero total is
a data error. `K_fix = exp(E_norm/kT)`, `K_auto = 1/RawMax`, `K_norm = K_fix × K_auto`,
`dt = dof × K_norm/(nu_max × selectable)`, where `nu_max` is the job cap or the maximum active rule frequency (the
payload persists only the optional job cap, not the original's derived build-time modulus; a zero/NaN `nu_max` is
exit 13 with the other non-finite factors). The same `nu_max` is the KMC frequency-pre-check denominator, unlike
the original simulation-maximum pre-check fraction (recorded deviation, spec-16 §12). Resume takes a plain
`ResumeState` carrying the `.mcs` parameterized `modelSignature`, the `seedHash`, and the counters/time/state,
validates it against the package/job, compares the optional KMC `mobile_positions` cross-check with the
initial-lattice classified mobile environment set (while KMC restores the live mobile identity mapping from its
payload and keeps initial-lattice goals/tracker space), preserves `RawMax`, and returns a distinct outcome for a
completed state. The `.mcs` has no lattice signature field, so none is required. The `.mcs` decode is spec-18's.

**Memory.** Before the first allocation, `MemoryPlan` computes every array's bytes with checked `u64` arithmetic
(lattice, site+pair vectors, site table, link CSR headers + forward/inverse entries, cluster assoc, cluster
instances (16 B each) + slot CSR + codes/code ids + `energy_start` prefix + per-instance energy + centre index,
pool headers + members + slot map, jump offsets/links, counters, mobile positions) and rejects against per-array
caps and a 1 GiB `max_context_bytes` total; `LimitExceeded` is exit 12, not the run-time limit exit 14. `MemoryReport`
reports each array's planned length (not allocator capacity) and equals the plan; summed capacity bytes are a
separate diagnostic, and the benchmark records peak RSS. The 10×10×10 real-writer fixture (table-free ceria) and
the populated-model 10×10×10 clone are both budgeted at `< 100 ms` and `≤ 64 MiB`; the clone is the pair/cluster
measurement because the ceria model has no pair or cluster tables.

**Implementation evidence (feature 6).** The real-writer 10×10×10 ceria fixture initializes in 75.6 µs and the
populated-model clone in 315.3 µs (Criterion, release, same-runner class), with memory plans of 308,632 B and
234,832 B and a counting-allocator proof of zero allocations in the hot accessors and the pool `set_selectable`
helpers after construction. The fixtures, snapshots, allocation proof, and baseline are recorded in
`tests/contracts/packages/step-14-*`, `tests/reference/bench/step-14-context.json`, and the `rustContext` entry in
`baselines.json`.

**Active directions and void members.** The `.msl` `jump_count`/`jump_mapping` are a union over all compiled
collections; the context filters the selection pools, `direction_for`, and the jump-status build to the job
simulation's active collections, so a KMC job never offers an MMC direction. A cluster cell whose centre (or a
member) is void has no canonical occupation row: the link/code is absent and the contribution is zero (the empty
cluster). The energy engine must not call `cluster_lookup` for a void-member tuple; it uses the zero row. The
amendment-2 `code_expansions` fail-closed behavior is unchanged for non-canonical non-void tuples.

**MMC engine (spec 17, 17A/17B/17C/19D).** `mocassin-solver::mmc` implements the 17A cycle, the 17B
run/instrumentation, and the 17C resume. `MmcEngine::new` builds an engine-owned `SelectionPools`
(`apply_optimizers = false`, planned against `max_pool_bytes`), an active-MMC `(collection, StateCode0)` rule
index, `MmcGoals`, the preallocated/replanned `MmcStatistics`, and the optional (fresh empty) `BreakCheck`;
`run_cycle` draws a selectable member/direction and a uniform offset cell, uses `direction.path[1].P` for `p1`,
evaluates the shared `EnergyEngine::exchange_energies`, applies Metropolis acceptance with the shared
`acceptance_exponential`, commits through `EnergyEngine::apply_exchange`, updates the engine pool with the
two-call `set_selectable` form, increments the context counters, and records the accepted delta/break window.
`run` owns the block loop, `writeOutCount` targets, time/rate/cancel/equilibrium aborts, progress/ETA,
preallocated energy samples, the statistics dump formatter, and the in-memory `MmcStateSnapshot`/`MmcStateSink`
seam. `SelectionPools::draw_slot`, `Clock`, and `TargetCursor` are shared with KMC; the MMC state/progress seams
are separate because MMC has no time, field, normalization, trackers, or histograms. 17C adds
`MmcResumeState`/`MmcResumePhase`, `MmcOptions::resume`, the origin/payload pairing, derived-goal/counter/lattice
validation, cumulative wall time, restored samples/schedule, completed/equilibrium terminal entries, and the
deterministic-from-restored-state guarantee (pool member order is rebuilt ascending, not persisted). Spec 18A
writes the neutral MMC document; `FileStateSource::load_mmc`/`ResumeAdapter::adapt_mmc` provide the read half.
19D adds prefix constructors and `MmcCompletionRule` (`Normal`/`ExtensionOwned`) on the MMC source/adapter/engine;
the CLI uses it only on a normal run with active `mmcfe` and a matching completed database. MMC shares the
spec-15 fast-exp kernel; recorded deviations are the no-draw `Δ <= 0` acceptance, the same-position/identical
pre-rule `Rejected` shortcut, the active sliding break-check interval with guards, the `writeOutCount` target save
cadence instead of per-block saves, and the per-side one-directional exchange rule (spec-17 §9, spec-15 D-7).

**State document (spec 18A/18B).** `mocassin-state` owns `McsState`, the camelCase map-form MessagePack schema,
`rmp-serde` reader/writer, semantic validation, `McsBinding`, and the atomic writer (`StateWriter`: target-dir
temp file, capped encode, flush/fsync, `.bak`, rename, no partial target). It never names the solver, an engine,
or a resume payload. `mocassin-solver::state` owns the adapters: `FileStateSink` writes `prerun.mcs`/`run.mcs`
and maps the live KMC snapshot; `MmcFileStateSink` writes `run.mcs` and maps the live MMC snapshot. KMC reads the
lattice/counters from the context, the three tracker arrays and histograms from `StatisticsCollector`, and
derives `jumpStatistics` identity from `global_tracker_mapping`; `mobileMapping` is the live context vector, not a
sorted re-derivation. MMC writes no KMC-only fields, zero simulated time/goals, and unit normalization. The
sinks are library-only; spec 19 supplies job-folder paths and `NoSaving` wiring.
`FileStateSource` is the read half: `load_kmc` selects `run.mcs` over `prerun.mcs`, decodes through the neutral
`StateReader`, checks the file-name/phase agreement, and lets `ResumeAdapter` bind the document to the job and
build the spec-14 `ResumeState` and spec-16 `KmcResumeState`. The adapter keys `jumpStatistics` by
`globalTrackerIndex`, maps an empty array to `Some(Vec::new())`, sends the live `mobileMapping` only to the engine
payload and the ascending initial-lattice classified mobile environment set only to the context cross-check, and
rejects a contradictory phase/goal/completion/RNG state. KMC goals and context tracker space are derived from the
initial lattice; `mobileMapping` validation accepts a distinct non-void subset of length `trackerCounts.mobile`,
and the engine restores that live mapping without requiring its sorted set to match the resumed-lattice
classification (tracker-follows-particle can place an identity on a non-void immobile destination).
`load_mmc`/`adapt_mmc` read `run.mcs` only (prefixed when requested) into the spec-14
`ResumeState` (`mobile_positions = None`) and the spec-17 `MmcResumeState`, validating target/goal, phase/reason,
counters, lattice particle counts, samples (strictly increasing `mcs`), wall time, and RNG. The neutral
`mocassin-state` validator also requires strictly increasing consecutive `energySamples` MCS values.

**Derived statistics and shared dump (spec 18C).** `mocassin-solver::statistics` owns the pure KMC derivation and
the shared human dump. Static tracker indices use the dense v1 `P × (pc−1)` layout, deliberately different from the
original sparse compiled static mapping (spec-14 D-13); mobile statistics count only classified mobile tracker
identities. `statistics::derive` partitions live mobile tracker identities by compiled particle id,
computes origin-based `R/R²/D_Tracer`, field mobility, conductivity, Nernst–Einstein, Haven, migration, and the
carrier-only total from `SimulationContext`/`StatisticsCollector` using SI constants and guarded `Option<f64>`
values (`None` renders `n/a`). `statistics::format` renders both KMC (`from_kmc_progress`, `from_kmc_final`,
`from_kmc_error`) and MMC (`from_mmc`) views with retained 17B/19A lines, per-particle blocks, units on new derived
lines, and the final summary line; 17B's `mmc::format_statistics_dump` keeps its signature as a delegate. The KMC
engine calls the additive default-no-op `ProgressSink::on_statistics(KmcStatisticsSnapshot<'_>)` at the existing
pre-run chunk/main block boundaries (borrowed progress/context/collector; no engine allocation or state-write
change). The 19A CLI owns the phase-keyed ~1 % cadence (baseline reset on Prerun↔Main), SIGUSR1/final dump output,
state-path/exit-code injection, and the existing `sim.*` JSON Lines event adapter (`events.rs`) for
`--log-format json`. `solver.json`, `.mcs`, and `StatisticsCollector` remain unchanged; 19D adds the analogous
`MmcProgressSink::on_statistics` seam, `from_mmc_with_paths`/`from_mmc_progress`/`from_mmc_error` views, and the
CLI MMC run/resume wiring.

## RNG

The algorithm is ChaCha12 with SHA-256-derived seeds (ADR 0005). Job-level parallelism only; a trajectory is
single-threaded.

- Job seed: `SHA-256(master[32] || u32_le(collection) || u32_le(config) || u32_le(job) ||
  UTF8("mocassin/job/v1"))`.
- Lattice seed (build-side): `SHA-256(UTF8("mocassin/lattice/v1") || job_seed[32] || request_hash[32])`.
- Draws: `next_u32` (one word), `next_u64` (two words), `next_f64` (53 bits from two words, `[0,1)`),
  `next_bounded` (Lemire multiply-and-reject, never modulo), and `fork(domain)` (a SHA-256-derived,
  domain-separated stream that does not advance the parent).
- Streams: one continuous simulation stream across a KMC pre-run and its main run; a per-extension fork; the
  lattice stream is .NET build-side only.
- Resume: `RngStateV1` is a 64-byte blob with magic `MCR1`, version 1, a 64-bit stream, a 128-bit word
  position, and the 32-byte key. `rngAlgorithm = "chacha12-v1"` is bound to it. Export/import resumes at the
  exact 32-bit word, including mid-block.
- Changing the draw semantics (word consumption, `next_f64` construction, or `next_bounded`), the 64-byte
  state layout, or the algorithm id is format-breaking: it needs a new ADR and a new algorithm id
  (`chacha12-v2`). Changing the seed or fork derivation changes reproducibility for new runs but not the state
  layout; it still needs an ADR or version note.

The RNG benchmark measures draws per second, 64-word refill cost, state round-trip, and fork cost. The spec-13
medians (AMD Ryzen 7 7840U, release) are `next_u32` 733 M/s, `next_u64` 437 M/s, `next_f64` 393 M/s,
`next_bounded` 569-572 M/s, 64-word refill 75.4 ns, state round-trip 123.4 ns, and 32-byte fork 113.1 ns;
every §4.5 budget is met. The structured evidence is `tests/reference/bench/step-13-rng.json`, the raw log is
`step-13-rng-2026-11-19.txt`, and the `rustRng` entry in `baselines.json` is the same-runner-class baseline. A
regression above 10 % on that class fails the release gate.

## CLI foundation

Spec-13 implements the inspection path:

```text
mocassin-sim --db <project.msl> --job <id> --dry-run [--io <dir>] [--seed <hex32>] [--threads <n>]
             [--extension <path>] [--no-extensions] [--jump-log-max-ev <f64>]
             [--log-level ...] [--log-format ...]
```

- `--dry-run` loads, validates, and prints a stable summary (schema, model/lattice/job counts and signatures,
  settings, transition/tracker counts, RNG algorithm and seed hash). It writes nothing: it does not create the
  I/O directory, does not write a log file, and rejects extension options/`--stdout` as invalid arguments.
- Spec 19A enabled the single-job KMC run and option surface (`--validate-only`, `--no-state`, `--log-file`,
  sharded output, signals, `solver.json`); 19B added `mocassin-sim batch` (bounded per-job child pool, selector
  validation/normalization, failure/exit aggregation, signals, progress, `--json`); 19C implements the v1
  extension seam and CLI handling: repeatable `--extension <path|builtin:name>`, name-keyed
  `--extension-config` (256 KiB), `--no-extensions` pure run, native path/ABI security, combination with
  `--dry-run`/`--validate-only`/batch (10), KMC hooks, exit 17 and state saving. The CLI's built-in registry is
  introduced empty in 19C; 19D registers `mmcfe`. The 19C ABI crate owns the six-hook v1 descriptor and host
  callback table; 19D consumes it without changing ABI definitions. The solver-side `mmc/extension.rs` host view
  and `mmc/run.rs` hook order implement MMC controls; `mocassin-cli/src/mmcfe/{config,schedule,resume,db,
  extension}.rs` own the built-in config/schedule, MessagePack resume payload, and SQLite lifecycle. `mmcfe.db`
  is validated read-only before context/state work, created atomically after context/engine construction, and
  checkpointed after each `.mcs` write (or committed directly for no-`.mcs` runs), with no schema change to `.mcs`
  or `solver.json`.
- Logs go to stderr (`tracing`, human or JSON; `--log-level` is the only filter and `RUST_LOG` is not
  consulted). stdout is reserved for the human report. A panic in the inspection path is caught and exits 13,
  never 10.
- Exit codes (canonical definition: internal target architecture §7.3): 0 success, 5 partial success for
  batch (`--continue-on-error` with any failure), 10 invalid arguments, 11 package error, 12 model/data error,
  13 numerical failure or internal invariant violation (including a caught panic), 14 aborted by a configured limit, 15 cancelled,
  16 I/O, 17 extension error (19C), 18 already completed (the target was already reached).
  Parse errors are remapped to 10; help and `--version` exit 0.

The full command reference is in the [CLI reference](../../../docs/reference/cli.md).

## Component ownership

| Area | Specification |
| --- | --- |
| Workspace, payload/runtime types, reader, RNG, dry-run CLI | [spec-13](../specifications/spec-13-rust-solver-foundation-and-package-reader.md) |
| Simulation context, lattice/environment arenas, links, pools, jump status, goals, normalization | [spec-14](../specifications/spec-14-simulation-context-initialization.md) |
| Energy engine, field terms, site/pair/cluster evaluation | [spec-15](../specifications/spec-15-energy-engine.md) |
| KMC engine, pre-run, normalization, time step | [spec-16](../specifications/spec-16-kmc-engine.md) |
| MMC engine, equilibrium breaking | [spec-17](../specifications/spec-17-mmc-engine.md) |
| Trackers, histograms, statistics, `.mcs` writer | [spec-18](../specifications/spec-18-tracking-statistics-and-state-writer.md) |
| Production CLI, HPC helpers, extension ABI | [spec-19](../specifications/spec-19-solver-cli-hpc-and-extensions.md) |
| Statistical parity, performance hardening, extended fuzzing | [spec-29](../specifications/spec-29-validation-parity-and-performance.md) |

Testing tiers, fixtures, and the mock policy are in [Testing and parity](testing-and-parity.md).
