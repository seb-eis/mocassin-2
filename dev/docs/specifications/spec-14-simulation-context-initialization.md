# Spec 14 — Simulation Context Initialization

## Purpose

Turn one validated `JobPackage` into the exact data structures the Monte Carlo loops need, once, before the first
cycle. The context must be **deterministic** (same package + binary + platform yields identical structured state),
**allocation-bounded** (every hot array sized once), **fast** (short jobs are not dominated by setup: under 100 ms for
the acceptance fixture), and **fail-closed** (a package the context cannot represent exactly produces a structured
error, never a silently wrong neighbour map, cluster code, or energy vector).

This specification ends before any physics. It builds inputs; later specifications consume them.

## Scope

In scope: the solver context module (`SimulationContext`, `ContextOptions`, `ContextLimits`, `MemoryPlan`,
`ContextError`, `InitOutcome`, `EnvId`, accessors); lattice/environment arenas and index/wrap helpers; the owner-major
per-P1 link CSR plus inverse routing index; the cluster runtime (one instance per slot-0 link, member-site validation,
centre index, codes, per-instance energies); the energy runtime (eV→kT factor, site table, site+pair vectors, cluster
vectors, exact initial total); selection pools, mask filtering, optimizer application, add/remove helpers; KMC jump
status (receiver-major links, derived bound, path resolution); tracker index space and mobile mapping; counters, goals,
block size, `K_fix`/`K_auto`/`K_norm`, `dof`, `nu_max`, `dt`, the effective RNG; the resume hook; bounds, cancellation,
checked arithmetic, invariants, the memory report; fixtures, benchmarks, documentation.

Out of scope: **no energy engine** (no S0/S1/S2, pair/cluster deltas, state application, field term, incremental
lattice energy, fast-exp, static S2); **no KMC/MMC loop**; **no tracker values, histograms, counters, or state files**
(this layer allocates the index space and mobile mapping only); **no `.mcs` reader/writer** (the state crate stays a
placeholder; this layer defines the plain resume input); **no CLI surface change** (a non-dry-run invocation is still
rejected; initialization is single-threaded); **no package/payload/format/schema/manifest/signature change**; **no new
external crate**; **no `.msl` writing and no project JSON**; **no RNG or scientific-constant change**. The
site/pair/cluster accounting is a documented interpretation of the original's ambiguous 0.5 factor, tested.

### Original reference

`InitializeContextForSimulation` allocated the environment lattice `[A][B][C][D]`, energy/cluster/abort/state buffers,
and selection pools; loaded `run.mcs`/`prerun.mcs` or copied the DB lattice and RNG state; set each environment's
particle, mobility, stability, vector, definition, and tracker id; computed
`PrerunGoalMcs = PreRunMcsp·mobileCount`, `TotalGoal = PrerunGoalMcs + TargetMcsp·mobileCount`, rounded up to a
multiple of 100, and set `McsCountPerExecutionPhase = TotalGoal/100` (returning `ERR_NOMOBILES` for zero mobile);
converted eV to kT and computed `K_auto = 1/RawMax`, `K_norm = K_fix·K_auto` (or `K_fix` when not finite), and
`dt = dof·K_norm/(nu_max·selectableCount)` with `dof = 2` under the dual-DOF flag.

Environment linking gave each environment one link per pair image with target environment, target pair index, and the
cluster links referencing that pair, sorted by target pair id and `(cluster_id, code_byte)`. Jump status rebuilt each
`(cell, direction)` path, stored a `JumpLink{sender_path_id, link_id}` for each ordered stable path-node pair with a
link, and used a fixed 56-entry buffer with no bounds check (a real overflow for a ninth node). A static S2 correction
was derived only when no affected link carried a cluster. Initial lattice energy was `0.5·Σ_stable E[current]`, with
`E` already containing site, pair, and (for a member environment) cluster terms. Pool registration treated `jumpCount`
−1 as static/non-selectable, 0 as mobile passive, and >0 as selectable when the mask includes the particle; pools were
walked in ascending direction-count order.

Known quirks: 32-bit `1 << id` shifts; mobile trackers include passive species; `RawMax` is not reset on resume;
`IsStable` ignores the compiled site stability; the 0.5 factor is applied to site and cluster terms too.

Preserved intents: build once, sort deterministically, cache KMC jump links, derive goals/normalization from the mobile
count, resume exactly. Corrected here: translation-compact owner-major links with an inverse index; cluster energy once
at the centre; site background once; multi-member cluster changes rebuild the code from the final state; the
jump-status receiver filter is structural; the jump-status bound is derived.

## Design

### 1. Construction and ownership

```rust
pub struct SimulationContext {
    pub job: JobPackage, pub kind: SimulationKind, pub dimensions: Dimensions,
    pub lattice: LatticeState, pub links: LinkArena, pub clusters: ClusterArena,
    pub energy: EnergyRuntime, pub pools: SelectionPools, pub jumps: JumpRuntime,
    pub trackers: TrackerIndex, pub counters: Counters, pub goals: Goals,
    pub normalization: Normalization, pub rng: Rng, pub time_s: f64,
    pub lattice_energy_ev: f64, pub origin: ContextOrigin, pub limits: ContextLimits,
    _not_sync: PhantomData<Cell<()>>,
}

impl SimulationContext {
    pub fn initialize(
        job: JobPackage, options: &ContextOptions, cancel: Option<&AtomicBool>,
    ) -> Result<InitOutcome, ContextError>;
    pub fn memory_report(&self) -> MemoryReport;
}

pub enum InitOutcome {
    Ready(Box<SimulationContext>),
    AlreadyCompleted {
        mcs: u64,
        /// The initial rounded cumulative goal (`goals.total`) before pre-run overshoot. The effective `.mcs`
        /// `totalGoal` is this plus the pre-run overshoot (spec-16 §4.1/§9).
        total_goal: u64,
    },
}

pub struct ContextOptions {
    pub limits: ContextLimits,
    pub build_jump_status: bool,   // defaults to job.kind == Kmc
    pub apply_optimizers: bool,    // defaults to true
    pub resume: Option<ResumeState>,
}
```

- One context per job; no interior mutability, no `HashMap` in a hot structure, no `Arc` in the arenas. `initialize` is
  pure over package + options + resume (plus cancellation): no I/O, no package open, no writes.
- Construction is phased and each phase is validated before the next: memory plan → input validation → lattice →
  links → clusters → energy vectors → initial energy → pools → jump status → tracker index → goals/counters/
  normalization → RNG/time → invariant sweep. A failed phase names the phase and offending index; no partial context
  escapes.
- `Box<SimulationContext>` keeps the large struct off the stack. It is `Send` and explicitly **not `Sync`**: every
  field is `Send + Sync`, so the `PhantomData<Cell<()>>` marker enforces the single-trajectory rule. A `compile_fail`
  doctest asserts a `Sync` bound cannot compile; a positive assertion requires `Send`.
- `EnvId` is a dense `u32` absolute supercell environment (`0..A·B·C·P`); `PositionId` is the canonical P1 index. They
  are never interchanged: pools, jump links, energy-vector accessors, and link/partner resolution use `EnvId`;
  P1-keyed tables (site table, owner CSR, jump count, masks) use `PositionId`.

### 2. Layout, dimensions, bounds

- `Dimensions { a, b, c, p, pc }` with `idx(a,b,c,q) = q + c·P + b·P·C + a·P·C·B`, identical to the lattice layout;
  `A·B·C·P ≤ i32::MAX`, checked in `u64`.
- `cell(env) = env/P`, `position(env) = env%P`, `index(cell,pos) = cell·P+pos`; `wrap(cell+offset)` uses `rem_euclid`
  per component.
- Environment state is struct-of-arrays over absolute environments: `particles: Vec<ParticleId>` (equals the lattice
  after init), `flags: Vec<u8>` (`STABLE=1`, `MOBILE=2`, `HAS_MOBILE_TRACKER=4`, derived once per change), and
  `mobile_tracker: Vec<u32>` (`u32::MAX` = none).
- Energy is `Vec<f64>` in kT with stride `pc`: `energy[env·pc + particle]`; no nested vectors or per-environment heap
  allocation. `u32` offsets, `u8` ids, `u64` masks, `f64` energies; no `f32`; masks are never shifted on a 32-bit
  integer.

**Phase 0 memory plan.** Before the first `Vec`, `MemoryPlan::plan(&job, &limits)` computes every array's element
count and byte size with checked `u64`, compares each against its cap and the sum against `max_context_bytes`, and
returns `LimitExceeded { what, value, limit }` on the first violation. Only a passing plan is materialised.
`MemoryReport` reports each array's **planned length** times `size_of` (not `Vec::capacity`), so `plan == report` is an
exact equality on lengths, checked by a debug assertion and a PR-fast test. Capacity bytes are a separate diagnostic
(`capacity_bytes ≥ plan_bytes`); `max_context_bytes` bounds planned derived arrays, not RSS.

Array plan (products checked; `E = A·B·C·P`, `C = A·B·C`, `K` = slot-0 link count, `N` = payload pair links,
`S = P·D`, `J` = jump links, `M` = selectable members):

| Array | Bytes |
| --- | ---: |
| particles, flags | `E`, `E` |
| mobile_tracker | `E·4` |
| mobile_masks | `P·8` |
| energy (site+pair), site | `E·pc·8`, `P·pc·8` |
| owner/inverse offsets | `2·(P+1)·4` |
| links | `N·28` |
| inverse | `N·8` |
| cluster_assoc | `Σ(slots−1)·8` |
| cluster instances | `K·16` |
| slot_start/positions/cells | `(K+1)·4 + Σslots·16` |
| energy_start | `(K+1)·4` |
| codes / code_ids | `K·C·8`, `K·C·4` |
| cluster energy | `C·Σmapping_len·8` (index `cell·Σmapping + energy_start[i] + row`) |
| centre_offsets / centres | `(P+1)·4 + K·4` |
| pool headers / members / slot / pool_of | `pool_count·32`, `M·8`, `E·pc·4`, `P·pc·4` |
| jump offsets / links | `(S+1)·4`, `J·8` |
| counters | `(pc·6+2)·8` |
| mobile_positions | `mobile_count·4` |

Element limits: `max_positions` 500,000; `max_particles` 64; `max_pair_links` 16,000,000;
`max_links_per_position` 65,536; `max_cluster_tables` 1,000,000; `max_cluster_instances` 100,000; `max_pools` 65,536;
`max_selectable_jump_count` `u32::MAX`; `max_path_nodes` 10.

Byte caps: `max_energy_vector_bytes` 512 MiB (`energy + site`); `max_link_bytes` 768 MiB (forward + inverse +
assoc); `max_cluster_state_bytes` 256 MiB (all cluster arrays except energy); `max_cluster_energy_bytes` 256 MiB;
`max_pool_bytes` 256 MiB; `max_status_count` 4,000,000 (`P·D`); `max_jump_links` 8,000,000;
`max_jump_status_bytes` 256 MiB; `max_context_bytes` 1 GiB (the sum of every planned array, the binding cap).

- All size arithmetic is checked; overflow is `LimitExceeded`, never a panic or wrapped allocation. A limit violation
  is a **model/data error** (exit 12): the package is structurally valid but the job cannot be represented within
  configured limits.
- `max_context_bytes` is distinct from exit 14 ("aborted by a configured limit"), which is a **run-time** abort. A
  context that cannot be represented is detected before the run starts and is a data error.
- Memory is reported, not guessed: the report returns per-array bytes and a total; the acceptance test asserts the
  total against the budget, and the benchmark records measured process peak RSS.

### 3. Lattice and environment state

- The particle array is `InitialLattice.particles` copied verbatim (already validated by the reader); this layer does
  not re-verify the lattice signature.
- `STABLE = position.stable && particle != void`. The original used only `particle != void`; the new rule also requires
  the compiled site stability. Recorded deviation, tested with a synthetic unstable position.
- `MOBILE = particle != void && (position, particle)` is classified mobile by the active simulation's transitions.
  The classification is derived from the active collections, their directions/rules, path positions, and state codes,
  reproducing the original `KineticLocalJumpModel.GetMobilityType` and `MetropolisLocalJumpModel.GetMobilityType`
  branches: KMC marks a path node whose S0/S2 are void and S1 is a particle for that S1 particle, and for a path
  node whose S0 is non-void and S1 is void marks every non-void particle at that node (`Selectable` at node 0,
  `Mobile` later), matching the state-code conditions independently of `position.stable`; MMC marks the node-0
  particle that changes in S2 at active start positions and an unchanged node-1 particle at active end positions.
  The branch conditions are position/particle state-code based, not species based: passive species on an active
  path are mobile but not selectable, and an inert non-void particle matched by no active branch (for example an
  unreferenced or transition-only site) is immobile and excluded from `mobile_count`, mobile trackers, goals, and
  statistics. The KMC stable-path branch marks every non-void particle at such a path node mobile, so an otherwise
  inert species occupying that node is mobile. `lattice.mobile_masks` stores one `u64` particle mask per P1
  position. When the additive optional `.msl` `structure.positions[].fractional` coordinates are present, they
  reconstruct translated equivalent path-node positions for equivalent-start mappings. If an active cross-bucket
  mapping lacks `fractional` or `node_displacements`, or its finite `node_displacements` is inconsistent with the
  direction's representative path geometry, initialization fails closed with exit-12 `InvalidInput` naming
  `mobility classification` and the rebuild action; legacy packages without cross-bucket mappings keep loading
  from representative starts. Later state changes keep live mobile-id ownership (`mobile_positions` and
  `HAS_MOBILE_TRACKER`) consistent when an identity follows its particle into a non-void destination whose
  branch is classified immobile (for example a stable void-donor reverse rule); only a void destination holds no
  id.
- The environment `selection_particle_mask` and the position `allowed_mask` are distinct: the former governs pool
  membership, the latter the engine's occupation check. A package where they disagree is accepted as authored; the
  reader bounded both.
- `update_particle_ids` is stored per position (CSR) read-only; it is **not** used for delta routing (the context
  computes every `pc` entry of each owner's vector and finds owners through the inverse index). Retained for a later
  optimisation only.
- Site stability, `interaction_range [maxCellA, maxCellB, maxCellC, 0]`, cell vectors, particle
  charges/symbols/vacancy flags, and tracker counts are read-only from the model.

### 4. Phases and determinism

```text
0 plan arrays; 1 validate inputs; 2 lattice/environment + tracker index; 3 owner-major link CSR + inverse;
4 cluster geometry/instances/associations/codes; 5 site table + site+pair vectors; 6 cluster codes/energy vectors;
7 exact initial lattice energy; 8 pools + optimizers (KMC); 9 jump status (KMC);
10 counters/goals/normalization/nu_max/dt; 11 RNG/time; 12 invariant sweep; publish
```

Every loop iterates ascending dense indices; no hash iteration, no `rayon`, no time or OS entropy. Floating-point sums
use a fixed order (sorted link order, ascending particle index), so vectors are reproducible on one platform/compiler;
cross-platform bit equality is not a gate. Cancellation is checked at each phase boundary and every 4096
positions/statuses; a cancelled initialization returns `Cancelled` and drops the partial context.

### 5. Neighbour links

A payload pair link on P1 position `O` is `{target_position, offset, pair_id}`. `O` is the **owner** (interaction
centre) and the target is its **partner**; the pair table is row-major `[owner particle][partner particle]`:

$$E_\text{pair}(\text{owner},p) = \sum_{l\in\mathrm{links}(\text{owner})}
  \texttt{pair\_table}[l.\texttt{pair\_id}][p][\text{particle at }\mathrm{partner}(l)]$$

A change at partner `V` updates the vectors of the **owners** whose link points at `V`, never the reverse. The forward
CSR is therefore owner-major, and a compact inverse structure answers "who owns a link to `V`". Both are per P1
position, so neither grows with the supercell.

```rust
pub struct LinkArena {
    pub owner_offsets: Vec<u32>, pub links: Vec<Link>,
    pub cluster_assoc: Vec<ClusterAssoc>,
    pub inverse_offsets: Vec<u32>, pub inverse: Vec<IncomingLink>,
}
pub struct Link {
    pub partner_position: u32, pub offset: [i32;3], pub pair_id: u32,
    pub cluster_start: u32, pub cluster_len: u16,
}
pub struct IncomingLink { pub owner_position: u32, pub link_id: u32 }
pub struct ClusterAssoc { pub instance: u32, pub slot: u8 }
```

- **Owner→partner:** `partner = wrap(owner_cell + offset)·P + partner_position`. Addition and `rem_euclid` are done in
  `i64` (widen the `u32` cell and `i32` offset), and the wrapped component casts back only after the range check, so an
  `i32` addition can never overflow even at `i32::MAX`. The reader's `|offset[i]| ≤ |interaction_range[i]|+1` is the
  only offset bound needed. Hostile-offset tests feed `i32::MIN`/`i32::MAX` and assert no panic and the correct
  wrapped target. This is the only place the image is resolved; the energy engine never reconstructs it.
- **Partner→owners:** `inverse(position(V))` lists `{owner_position, link_id}`. The owner environment and forward link
  are `wrap(cell(V) − offset)·P + owner_position` and `links(owner_position)[link_id]`; the pair id and owner row come
  from that forward link. A missing inverse entry means no interaction in that direction — not an error, never
  synthesised.
- Sort is deterministic and part of the reproducibility contract (it fixes the `f64` summation order): `pair_id`, then
  `partner_position`, then `offset` lexicographically. The inverse index follows forward order within each partner.
- `cluster_assoc` on a link means "the owner is the centre of instance `instance`, and this partner occupies `slot`".
  The cluster term belongs to the owner; a partner change updates the owner's code and centre energy through the
  inverse index.
- Both CSRs build in one pass: `N` forward (28 B) and `N` inverse (8 B), bounded by `max_pair_links`/`max_link_bytes`.
  The original allocated a per-cell list, multiplying link memory by `A·B·C`; the compact form bounds a 500k-position
  context.
- Validation: partner in range, pair id in range, offset bound (reader-checked), wrapped index `< A·B·C·P`,
  per-owner count ≤ `max_links_per_position`, and inverse entries exactly the forward entries.
- No mobile-only link optimisation in v1.

### 6. Cluster runtime

- A cluster table's slot 0 is a centre slot; the per-environment link is `{cluster_id, byte_position}` where
  `byte_position` is **this environment's own slot**.
- A centre site with several P1 positions produces one slot-0 link per position. The runtime therefore has **one
  `ClusterInstance` per slot-0 link** (`K` = slot-0 links, not tables); codes, code ids, and energies are per instance,
  so each centre has its own code and centre energy.
- Per-table validation: referenced by at least one environment with at least one slot-0 link; a `(table, position)`
  pair carries at most one slot-0 link and all slot-0 positions share one site; every slot `1..=n` is present and all
  positions carrying slot `j` belong to one member site; the slot set is contiguous with at most 9 slots; candidate
  positions per slot are exactly the payload positions carrying it (one or several, duplicates rejected). Violations
  are `ClusterGeometry { cluster_table, instance, slot, detail }` (exit 12).
- Slot 0 is the centre by definition: `slot_positions[slot_start] = centre_position`,
  `slot_cells[slot_start] = [0,0,0]`; image derivation applies only to `1..=n`.
- The centre's energy vector holds the cluster term; member links carry `cluster_assoc`, and non-centre members hold no
  cluster energy. The centre index (`centres`) is used only to read a path node's cluster terms.

```rust
pub struct ClusterArena {
    pub instances: Vec<ClusterInstance>, pub centre_offsets: Vec<u32>, pub centres: Vec<u32>,
    pub slot_start: Vec<u32>, pub slot_positions: Vec<u32>, pub slot_cells: Vec<[i32;3]>,
    pub codes: Vec<u64>, pub code_ids: Vec<u32>, pub energy_start: Vec<u32>, pub energy: Vec<f64>,
}
pub struct ClusterInstance { pub table: u32, pub centre_position: u32, pub slot_start: u32, pub slot_count: u8 }
```

- `codes[instance, cell]` is the full occupation code: slot 0 = centre particle, other slots read from the member
  environment at `wrap(cell + slot_cells[...])·P + slot_positions[...]`. Built once; the energy engine rebuilds on
  change.
- Flat CSR arrays, not per-instance vectors: one allocation per array, the plan accounts for `Σ slots`, and no
  instance heap-allocates.
- **Code resolution is the expansion-map contract.** Build the raw tuple (6 bits per slot), then
  `ClusterTable::lookup(raw)`:
  - `Canonical(index)` → `code_ids = index`, energy `table.energies[index]`;
  - `MissingFromMap(raw)` → `MissingOccupationCode` (exit 12): the map is present and authoritative, so the package is
    internally inconsistent;
  - `ExpansionMapAbsent(raw)` → a distinct exit-12 error ("this package predates the cluster-code expansion map;
    rebuild it"), deliberately separate from the corrupt-package case.
  **No solver-side symmetry:** never sort/minimise slot particles, never re-run a reduction, never map to a neighbouring
  code, never fall back to a direct `occupation_codes` index. The context stores only canonical code ids; the map stays
  in the shared model.
- The initial check resolves the initial tuple for every instance and cell (and every allowed centre particle for the
  energy rows) and propagates errors, so an old or inconsistent package fails at initialization.
- `energy[cell·Σmapping_len + energy_start[i] + row(p)]` for `p` in the table's `particle_table_mapping`; zero for other
  particles. The row count is `mapping_len(instance)`, not `pc`. There is no centre row; the centre particle is slot 0.
  `particle_table_mapping` is the ascending list of allowed centre particles, not a particle→row map.
- `occupation_code(instance, centre_cell, overrides)` builds a code from current particles with a small override list
  and no allocation; the energy engine uses it to evaluate S2 without mutating the stored code.

#### Cluster geometry: the v1 limitation

The v1 cluster link persists only `{cluster_id, byte_position}`; it does **not** persist the member's relative cell
offset, and positions carry only `vector4 = [0,0,0,P]` (no fractional coordinates). The solver cannot reconstruct a
member image in general, so it derives geometry from the payload and fails closed:

- Slot 0 is `[0,0,0]` by definition.
- Let `C_j` be the payload positions carrying slot `j` (all on `member_site[j]`). For each instance `i` (centre `c_i`)
  and slot `j = 1..=n`, resolve in order:
  1. the links from `c_i` whose resolved partner is in `C_j`; if exactly one, use it (the original single-centre rule,
     covering the current writer where `C_j` has one position);
  2. if none and the table has more than one slot-0 link (multi-centre), take the links whose partner belongs to
     `member_site[j]`; if exactly one, use it. This is the rotated multi-centre image: the compiler writes the member
     slot on the representative placement only, and another centre of the same site reaches the member site through
     its own pair image. It is a space-group transport of the representative cluster, not a cross-image acceptance. A
     single-centre table does not use this fallback.
  3. otherwise (zero or several) the geometry is ambiguous/absent: `ClusterGeometry` naming table, instance, slot, and
     member site. Zero links also means no delta could ever reach the centre's code, so accepting it would silently
     freeze the cluster.
  The resolved link's offset becomes `slot_cells` and its partner `slot_positions`; the link receives
  `cluster_assoc { instance, slot }`.
- The code lookup cross-checks the geometry: a wrong offset yields a tuple absent from a present map or in a different
  canonical orbit; the check runs for every instance and allowed centre particle. It cannot detect a *valid but
  differently imaged* tuple, which is the inherent v1 risk.
- **Accepted:** for a multi-centre table, each instance resolves its own unique member-site image; the energy table
  enumerates every allowed tuple and the applied energy is invariant under the full space group.
- **Accepted residual risk:** a single-centre table with exactly one candidate-position link is the only exact
  reconstruction the payload allows; if the compiler used a different periodic image, the solver cannot know.
- **Rejected (fail closed):** a cross-image member; a member site with several images from one centre; two slots that
  resolve to the same link or whose fallback site is the same (for example a dumbbell of two images of one P1 position,
  or two slots on one member site at a non-representative centre); an unresolved multi-centre placement. All are
  writer-valid and rejected with the per-instance `ClusterGeometry` error.
- **Writer follow-up:** a build-time diagnostic in the compiler would surface these earlier; it is a package-writer
  maintenance item. The permanent fix is a future `.msl` revision persisting the per-centre member offset or
  fractional P1 coordinates (a format change with its own decision).

### 7. Energy runtime and initial lattice energy

- `ev_to_kt = 1/(k_B_eV·T)` with `k_B_eV = 8.617333262e-5` eV/K; tables and background are multiplied once. The context
  stores kT; eV appears only at output boundaries. `T > 0` and factors finite, else `NonFiniteFactor` (exit 13).
- `field_scale = |E|·1e-10/kT_eV` in `1/(e·Å)` and the normalized direction from the job settings. The chain is
  `|E| [V/m]·1e-10 [m/Å] = |E|·1e-10 [eV/(e·Å)]`; multiplying by the per-direction transport vector `[e·Å]` derived
  from the selected direction's `node_displacements` and the selected rule's endpoint charges and dividing by
  `kT [eV]` gives the dimensionless field term. The engine uses `field_scale` and does not re-derive it.
- `site: Vec<f64>` length `P·pc`, from `defect_background` in kT (a unit-cell table, no per-cell copy). The owner's
  vector is built from its own forward links with the owner's particle as the row:

$$E(\text{owner},p) = \text{site}[P(\text{owner})][p]
  + \sum_{l\in\mathrm{links}(P(\text{owner}))}
    \texttt{pair\_table}[l.\texttt{pair\_id}][p][\text{particle at }\mathrm{partner}(\text{owner},l)]$$

  with the sorted link order. Entries outside the selection mask are still computed (cheap; the engine reads arbitrary
  rule particles) but not selectable.
- A particle change at `V` updates `E(owner,p)` for every `owner` in `incoming(V)`, with
  `pair[l.pair_id][p_owner][new] − pair[l.pair_id][p_owner][old]`. The sender's table is never applied and the table is
  never transposed; the energy engine owns the delta, this layer owns the orientation and exposes `incoming`. Pair
  tables convert to kT once; payload order is preserved; consumers must not assume a reverse link exists.
- Cluster vectors: per instance and cell, `cluster_energy[instance, cell, p]`. The cluster term is **not** folded into
  `energy`; it is separate and counted once at the centre. A path node's cluster terms are every instance in
  `centres(position)`; a changed environment's affected instances are the owners from `incoming` whose link carries
  `cluster_assoc`. Both indexes are precomputed, so transition-energy sums never scan the supercell.
- **Initial total:**

$$U = \sum_{\text{stable}} E_\text{site}(P,p)
  + \tfrac{1}{2}\sum_{\text{stable}}\bigl(E_\text{env}(e,p) - E_\text{site}(P,p)\bigr)
  + \sum_{\text{instances}}\sum_{\text{cells}} E_\text{cluster}(i,c,p)$$

  i.e. each site background once, each pair once (0.5 corrects the both-ends sum), and each cluster instance once per
  supercell cell at its centre. This deviates from the original's `0.5·Σ_stable E[current]`, which also halved site
  and cluster terms and replicated clusters at every member; the deviation is deliberate and covered by a multi-cell
  hand-computed test (at least two cells, a site offset, one pair interaction, a three-site cluster). The energy engine
  owns the incremental update with the same decomposition; a debug full-recompute helper exists.
  The formula is evaluated in kT; `lattice_energy_ev = U·kT_eV`.

### 8. Selection pools and optimizers

The KMC loop selects a **supercell environment**, so a member is an absolute environment plus a particle. The direction
count and mask are P1-level, so the pool id is a P1 table while the slot is supercell-addressed.

```rust
pub struct SelectionPools {
    pub pools: Vec<SelectionPool>, pub slot: Vec<u32>, pub pool_of: Vec<u32>,
    pub selectable_jump_count: u64,
}
pub struct SelectionPool { pub direction_count: u32, pub members: Vec<PoolMember> }
pub struct PoolMember { pub env: EnvId, pub particle: ParticleId }
```

- `PoolMember` is 8 bytes. The foundation's type-only `DirectionPool` is not used (its members are P1 and its per-pool
  slot map cannot hold the supercell key space); it is retired with no reader constructing it (a public Rust API
  change, no format change).
- Direction count per `(P, particle)` is `jump_count[...]`: 0 = no selectable directions (static or passive; the
  original's −1/0 split is not representable); >0 is selectable **iff** the selection mask has the bit set.
- One pool per distinct selectable count, ordered ascending by count. Members are inserted in ascending
  `(env, particle)` order over the whole supercell, so ordering is deterministic.
- `slot[env·pc+particle]` is the member slot (`u32::MAX` absent); swap-remove updates the moved member.
  `pool_of[P1·pc+particle]` is the pool id (`u32::MAX` not selectable) and suffices for O(1) add/remove because count
  and mask depend only on the P1 position. `pools.len() ≤ max_pools`; the id is `u32` with a checked bound.
- `selectable_jump_count = Σ members·direction_count` (`u64`), ≤ `max_selectable_jump_count`, and > 0 for KMC
  (`NoSelectableJumps`, exit 12). The engine draws `r`, walks pools subtracting `members·count`, then takes member
  `r/count` and direction `r%count`.
- Optimizers remove every supercell member with the `(P1, particle)` after construction. A non-matching optimizer is a
  debug no-op, not an error. Removing the last member leaves an empty pool and reduces the count.
- `set_selectable(env, particle)` recomputes count and mask from the P1 tables, then swap-removes or inserts the member
  and updates the count/slot. A combination can re-enter the pool after a particle change (the optimizer is a
  start-condition hint, matching the original). Callers remove the departed and add the arrived particle for each
  changed environment; a debug invariant asserts every member's particle equals `particles[env]`.
- Memory is bounded and planned. **Capacity is reserved per pool:** the counting pass computes, per distinct count, the
  selectable combinations with that count; each pool's members are created with exactly that capacity, and slot/pool_of
  are allocated once. `set_selectable` can therefore never reallocate; the report compares planned count, not capacity.

### 9. KMC jump status

**Identity/path.** A status is `(P1 position, direction)` indexed `direction·P + position` (one entry per `P·D`), the
translation-compact equivalent of the original's `[cell][direction]` array. `resolve_node(selected, direction, node)`:
node 0 = selected; at the representative start (`selected.P == path[0].P`), and at a status whose direction is not
mapped into the selected bucket, for `i ≥ 1`, `trim(cell(selected) + path[i].cell)·P + path[i].P`, where `trim` wraps
into `[0,A)×[0,B)×[0,C)`. For a cross-bucket start mapped into a translation-equivalent start bucket, node `i` is
reconstructed from `fractional(selected.P) + node_displacements[i]`, splitting the result into the integer cell offset
and the matched canonical P1 position (using the same geometry as the mobility classification). The helper is
bounds-checked and allocation-free; a cross-bucket mapping with absent, ambiguous, or path-inconsistent geometry
fails closed at initialization.

**Receiver owns the link and table.** A jump link exists because a receiver path node owns a pair link whose partner is
the sender path node that changes particle; the receiver's vector changes and the table row is the receiver's particle.
The original stores the dual (a link on the changed environment with a target) and switches when applying; the
`{sender_path_id, receiver_path_id, link_id}` form names the receiver and indexes its forward list, the same relation
read from the other side.

- For each status, resolve nodes. For every ordered pair `(sender, receiver)`, `sender != receiver`, both structurally
  stable: walk the **receiver's** forward links for the link whose partner is the sender; take the first in sorted order
  (if several, the first wins, documented). If none, no delta is needed and no entry is emitted. Otherwise append
  `{sender_path_id, receiver_path_id, link_id}` with `link_id` indexing the receiver's forward list.
- **Receiver filter is structural, not initial-occupation-based.** The original skipped nodes whose initial particle is
  void; this layer includes every structurally stable node, so a receiver void at initialization but occupied later
  still receives its delta. A correctness fix, tested by the engine.
- Bound: at most `L·(L−1) ≤ 90` links per status. The builder uses a fixed 90-entry scratch array; exceeding it is an
  internal invariant error (exit 13), never truncation or the original's unchecked overflow. Zero links is valid.
- CSR: `offsets` length `P·D+1` (bounded by `max_status_count`), `links` grouped by ascending status. The count is
  determined by a counting pass checked against `max_jump_links` before allocation.

**Cluster associations.** There is no separate cluster-touch table: the receiver's forward link carries
`cluster_assoc`, so the receiver is the cluster centre and the touched slot is the sender's. The engine updates the
centre's code and reads its new term. A cluster with a member outside the path is updated on commit through
`incoming`. A cluster whose slot link is missing or ambiguous is rejected at initialization, so a jump link can never
point at a cluster the solver cannot update. Associations are bounded by `9·K` and part of `max_link_bytes`.

**Exact-occupation interface.** This layer does not resolve a rule to a direction or check every `(rule, direction)`
pair. It exposes `allowed_mask_of(env)`, `path_len(direction)`, `resolve_node`, `rule(rule_id)`,
`collection_rules(collection_id)`, and `direction_for(position, particle, relative)` (via `jump_mapping`). The engine
validates each non-void state node against the resolved node's mask (exit 12 on mismatch). Jump status uses the same
resolution, so the two cannot disagree.

**Static S2.** Not computed in v1. The rule's `static_correction` (none in v1) and the link/cluster data are stored for
a future correction; dynamic S2 is the engine default. The container carries only links; no per-rule static flag.

### 10. Goals, counters, tracker index, mobile mapping

- `mobile_count = # MOBILE environments` in the **job's initial lattice** under the active-simulation
  classification above (all non-void particles at KMC stable-path nodes and passive path species included;
  particles matched by no active branch excluded). This is the fixed original `NumberOfMobiles`; it is not
  recomputed from a swapped or resumed lattice. For KMC this is the goal multiplier:
  `prerun = pre_run_mcsp·mobile_count`, `main = target_mcsp·mobile_count`, `total = prerun + main` rounded up to a
  multiple of 100, `cycles_per_block = total/100`.
- `mobile_count == 0` for KMC is `NoMobileParticles` (exit 12): every abort condition would be degenerate.
- `total == 0` (both MCSP zero) for KMC is `InvalidInput { what: "total goal" }` (exit 12). The round-up guarantees
  `total ≥ 100`, so no `max(1, …)` clamp is used.
- **Checked goal arithmetic.** `target_mcsp`/`pre_run_mcsp` are untrusted `u64` not range-bounded by the reader; the
  products, sum, and round-up use checked arithmetic. Overflow is `InvalidInput { what: "goal overflow" }` (exit 12),
  with no wrapping or saturating clamp.
- MMC has no pre-run/total goal, block size, or time; goals are zeroed. The MMC engine derives its target, sample
  interval, and break-check window from the same initial-lattice `mobile_count` (the fixed original
  `NumberOfMobiles`), not from a swapped or resumed lattice classification; KMC goals and tracker space likewise
  stay on the initial-lattice count across resume.
- Counters: per particle `{skip, success, rejected, blocked, start_unstable, end_unstable}` (`u64`) plus `cycles` and
  `mcs`; all zeroed. Later engines increment; the state layer persists. No per-tracker counters here.
- Tracker index (KMC only): `mobile_tracker[env]` = sequential id in ascending absolute-environment order for every
  classified mobile environment of the **job's initial lattice**; `mobile_positions[id]` = the environment (all
  non-void particles at KMC stable-path nodes and passive path species included; particles matched by no branch
  excluded). On a resumed context this deterministic initial tracker space is the placeholder until the KMC engine
  restores the live `mobileMapping` from its resume payload; live identities can follow particles to non-void
  destinations whose current branch is immobile. Static tracker id =
  `cell·static_trackers_per_cell + position·(pc−1) + (particle−1)` for
  non-void; no array for values. The dense static layout is a v1 contract and a deliberate change from the original
  sparse compiled static-tracker mapping (deviation D-13).
  Global count and the global/static mappings are read-only; the state layer owns values and identity following via
  each rule's compiled `mobile_tracker_order` permutation (absent legacy member fails closed at KMC use).
- `--threads`/`rayon` are unused: single-threaded initialization keeps the determinism proof trivial.

### 11. Normalization, time step, transport input

- `kT_eV = k_B_eV·T`. `K_fix = 1` when normalization is none, else `exp(normalization_energy_ev/kT_eV)`; a non-finite
  `K_fix` is exit 13. `RawMax = 0` fresh, restored on resume; `K_auto = 1/RawMax` while positive and finite, else 1.
  `K_norm = K_fix·K_auto`; if not finite or ≤ 0, `K_norm = K_fix` (the original fallback), and a still-invalid `K_fix`
  is exit 13.
- `nu_max = max_attempt_frequency_hz.unwrap_or(max frequency over the active collections' rules)`. The payload persists
  only the optional job cap, not the original's derived build-time modulus; the fallback is the maximum active-rule
  frequency. Both `dt` and the KMC frequency-precheck denominator use this `nu_max`, unlike the original, which
  derived the pre-check fraction from the simulation-maximum frequency and used the job base frequency only in `dt`
  (deviation D-12). `nu_max > 0` and finite, else exit 13 (`NonFiniteFactor`): it feeds `dt`, so a zero/NaN maximum
  makes the step non-finite. Classified with the other numerical factors, not as data.
- `dof = 2` when the job's dual-DOF flag is set, else 1. `dt = dof·K_norm/(nu_max·selectable_jump_count)`; recomputed
  by the engine when `K_norm` or the selectable count changes; finite and > 0 (exit 13). MMC: unit factors, no time
  step, `time_s = 0`.
- **Transport input.** The reader validated any present direction `node_displacements` finite; older packages omit
  the member. This layer supplies `field_scale`, the normalized direction, cell vectors, movements, path
  vector/length, relative encodings, direction `node_displacements`, and per-node charges/states. The energy engine
  computes `transport = Σ_i (q(S2_i) − q(S0_i))·ToCartesian(node_displacements_i)` and
  `field = −0.5·field_scale·(transport·ê)` from the selected direction and rule, rejects a non-finite result, and
  never uses `movement` or `path_vector` for the field. A legacy package with absent `node_displacements` fails
  closed with a rebuild error only when the field is nonzero; zero field yields a zero term.

### 12. Resume

```rust
pub enum ResumePhase { Prerun, Run, Completed }
pub struct ResumeState {
    pub phase: ResumePhase,
    pub model_signature: String,    // .mcs metadata.modelSignature = parameterized signature
    pub seed_hash: String,          // SHA-256 of job.seed
    pub job_id: u32, pub kind: SimulationKind, pub lattice_size: [u32;3],
    pub position_count: u32, pub particle_count: u32, pub particles: Vec<ParticleId>,
    pub counters: ParticleCounters, pub cycles: u64, pub mcs: u64,
    pub simulated_time_s: f64, pub normalization: NormalizationState,
    pub rng_state: RngStateV1, pub state_flags: u64,
    pub mobile_positions: Option<Vec<u32>>, // ascending initial-lattice mobile environment set cross-check
}
```

- The `.mcs` decode belongs to the state layer; the run path builds `ResumeState` and passes it in options. This layer
  performs no file I/O and does not depend on the state crate.
- **Field sources are fixed.** `model_signature` is the parameterized signature (geometry + applied values), not the
  compiled identity string. The state has **no** lattice signature field, so binding is
  `model_signature + seed_hash + job_id` plus dimension/count checks; `seed_hash` distinguishes jobs sharing a model.
  The state layer must not invent a lattice signature; a future field is a state-format decision.
- Validation (exit 12 unless noted): signature, seed hash, job id, kind, lattice size, position/particle counts,
  particle array length/index, finite non-negative simulated time, finite positive `K_fix`/`K_auto`/`K_norm`,
  non-negative finite `RawMax`, per-particle counter length, and the KMC initial-lattice classified mobile
  environment set when a `mobile_positions` cross-check is present. A bad RNG blob is `RngState` (exit 13).
- The optional `mobile_positions` cross-check is the **ascending initial-lattice classified mobile environment
  set**, derived deterministically from `job.lattice.particles` and the job transitions and compared when present.
  It is deliberately not the live id-to-environment identity mapping: tracker identities follow their particles
  through the compiled permutation and can occupy a non-void destination whose branch is immobile, so the live
  mapping may differ from the initial classified set. Spec-16 restores the live mapping and tracker values from
  its own resume payload while the fixed initial count/space supplies KMC goals and the tracker index space; the
  context cross-check proves the fixed initial classification set is unchanged.
- Not validated here: state goals, flags, and abort reason. A pre-run finish legitimately adds its overshoot to
  the cumulative total goal, so goal equality would reject a valid pre-run state; `state_flags` is stored
  opaquely; abort reason belongs to the run orchestration. `mcs`/`cycles`/counters/time are restored verbatim;
  `mcs`/`cycles` are cumulative across the pre-run and main run, while `simulated_time_s` is the post-reset
  simulated time. The KMC engine's resume payload carries the effective cumulative total goal
  (`InitOutcome.total_goal` plus pre-run overshoot), the cumulative pre-run target, and the phase (spec-16 §9).
  `InitOutcome.total_goal` itself is the initial rounded cumulative goal before the pre-run overshoot.
- `Completed` returns `AlreadyCompleted`; the CLI maps it to "already completed"/exit 18, never a silent success.
  Resume preserves `RawMax`; a fresh context starts at zero time and zeroed counters.

### 13. Errors

| Variant | Exit | Meaning |
| --- | ---: | --- |
| `InvalidInput { what, detail }` | 12 | A validated field is not usable (index, length, mask, settings) |
| `ClusterGeometry { cluster_table, detail }` | 12 | Slot set, centre, or member image cannot be determined exactly |
| `MissingOccupationCode { cluster_table, code }` | 12 | A raw tuple is absent from a **present** map: internally inconsistent package |
| `ExpansionMapAbsent { cluster_table, code }` | 12 | No map and the raw tuple is not canonical: rebuild with the current writer (distinct from corrupt) |
| `NoSelectableJumps` / `NoMobileParticles` | 12 | KMC with zero selectable / zero mobile |
| `ResumeMismatch { what }` | 12 | Resume state does not match the package/job |
| `LimitExceeded { what, value, limit }` | 12 | A context limit or memory plan rejects before allocation |
| `NonFiniteFactor { what }` | 13 | `kT`, `K_fix`, `K_norm`, `nu_max`, or `dt` not finite/positive |
| `RngState(..)` | 13 | RNG magic/version/position/stream invalid |
| `Invariant { what }` | 13 | CSR, inverse/forward equality, pool total, code id, jump-status bound |
| `Cancelled` | 15 | The caller's cancellation flag was set |

`LimitExceeded` is 12, not 14: exit 14 is a **run-time** abort (cycle target, wall clock, rate), produced by the
engines. A context that cannot be represented is a model/data error detected before the first cycle. Cluster lookup
outcomes: `Canonical` succeeds; `MissingFromMap` is a corrupt-package exit 12; `ExpansionMapAbsent` is the distinct
recompile-required exit 12. A map exceeding the reader's expansion budget is rejected earlier as a package error
(exit 11). Every diagnostic names the phase and dense index; no `unwrap` on package data. `tracing` emits one info line
per completed phase; no file output.

### 14. Deviations from the original

| # | Deviation | Rationale |
| --- | --- | --- |
| D-1 | Compact per-P1 owner-major CSR + inverse index instead of per-supercell-cell links | Memory, translation invariance, same physics; the inverse reproduces the receiver-owned list without `A·B·C` copies |
| D-2 | Link sort adds partner/offset tie-breakers | Deterministic `f64` summation order |
| D-3 | Cluster once at centre, site once, pair ×0.5 | Exact total; the original's uniform 0.5 misapplies to site/cluster |
| D-4 | Cluster row layout 1-D per code (slot 0 = centre particle) | The payload encodes the centre in slot 0; no centre row |
| D-5 | Jump-status receiver filter is structural stability, not initial particle | A receiver void at init but occupied later must still receive deltas |
| D-6 | Jump-status bound `L·(L−1)` with an invariant error | No silent overflow; `max_path_nodes = 10` |
| D-7 | `IsStable` requires the compiled stability flag | Honours the compiled model; the original ignored it |
| D-8 | KMC `mobile_positions` cross-check compared against the job's initial-lattice classified environment set (fixed `NumberOfMobiles`); live identity mapping restored by KMC | Keeps goals/tracker space fixed across one-way moves into immobile non-void destinations while preserving live identity |
| D-9 | No mobile-only link optimisation, static S2, fast-exp, or parallel init | Deferred behind measurements |
| D-10 | Rebuild each affected cluster code **once from its slots** on change | The original can hit an intermediate code absent from the table when several members change; rebuild-from-final is order-independent |
| D-11 | Member slot resolved from the member site and the instance's unique pair image (fallback only for multi-centre); one instance per slot-0 link | The v1 payload drops the per-environment slot→pair map and stores the member link only for the representative placement; the complete tuple product, full-space-group invariance, and the expansion map make the transported instance exact |
| D-12 | KMC frequency pre-check denominator uses `nu_max` (job cap when present) instead of the original simulation-maximum frequency | Keeps one job-wide attempt-frequency denominator for `dt` and pre-check; recorded deliberate deviation from the original `AttemptFrequencyFraction` split (spec-16 §4/§12) |
| D-13 | Dense static tracker index space `P·(pc−1)` per cell instead of the original sparse compiled static mapping | v1 `.msl`/`.mcs` contract; same trackable positions, larger state (spec-18) |

## Interfaces and contracts

- `SimulationContext` is `Send`, not `Sync`; one per job; `initialize` is pure and I/O-free.
- `EnvId` = absolute supercell environment; `PositionId` = P1 index; never interchanged.
- The memory plan is validated before the first allocation; `plan == report` on planned lengths.
- Owner-major forward CSR + inverse routing index; the periodic image is resolved once, in `i64` `rem_euclid`.
- Cluster resolution is expansion-map only: `Canonical`, `MissingFromMap`, `ExpansionMapAbsent`; no solver symmetry.
- Energy is stored in kT; the total is site once, pair 0.5, cluster at centre per cell.
- Pools are supercell-addressed and capacity-reserved; jump status is receiver-major and translation-compact.
- Resume binds on parameterized signature, seed hash, job id, dimensions; `RawMax` is preserved.
- The transport input contract supplies `field_scale`, vectors, movements, and direction `node_displacements`; the
  per-direction charge-transport recomputation belongs to the energy engine using the selected rule's endpoint
  charges.

## Acceptance criteria

The KMC fixtures initialize a context with asserted mobile count, selectable count, pre-run/main/total goals, block
size, `dt`, and tracker counts, and the compatibility fixture is logically equal. The populated fixture's KMC and MMC
jobs initialize; link and inverse sets equal brute force for every cell; cluster vectors equal direct lookups; MMC has
no pools/jump status/time. The centred fixture resolves cross-bucket paths at the selected bucket with translated
path-node positions (P2 resolves its P3 partner, not the representative P7) and unchanged masks.
The multi-centre fixture yields **one instance per slot-0 link** (four for the centred model), each with its own
slots/code/centre energy matching a brute-force rebuild. The two-member fixture resolves all eight raw assignments; the
pre-map fixture returns `ExpansionMapAbsent` for non-canonical tuples; a present map missing a tuple returns
`MissingOccupationCode`; no symmetry is re-derived. An absent/ambiguous member image returns `ClusterGeometry` naming
instance/slot/site; a unique rotated image is accepted. A transition on an asymmetric table without a reverse link
produces the owner-major delta. Pools span cells; select/remove/re-add addresses the right environment with no
collision and no reallocation. Hostile offsets never panic and wrap correctly. The 10×10×10 fixture initializes under
100 ms within budget, and the populated clone is measured. The initial energy matches a multi-cell hand computation so
the instance × cell sum is exercised. Overflowing goals return exit-12 `InvalidInput`. The summary is byte-identical
across initializations. The plan rejects over-cap packages before allocation and `plan == report`. The context is
`Send` and not `Sync`. Zero selectable/mobile/total, bad geometry, missing codes, limit overflow, cancellation, and
resume mismatch return documented errors. Resume restores lattice, counters, RNG, time, and normalization exactly and
preserves `RawMax`; completed states return `AlreadyCompleted`. A counting allocator observes zero allocations in hot
accessors and pool helpers after construction.

## Test strategy

No mocks: real packages via the reader, real temporary directories, real domain values. The only double is the counting
global allocator in its own test binary.

| Test | Assertion |
| --- | --- |
| Index/wrap | Linear-index round-trip; wrap for negative/oversized offsets; checked total; `i32::MIN`/`MAX` offsets wrap correctly |
| Links | Owner-major/inverse sets and sort equal brute force; partner resolves per cell; duplicate images kept; one inverse per forward |
| Cluster geometry | Slot/centre/contiguity validation; slot 0 `[0,0,0]`; one instance per slot-0 link; candidate and member-site fallback; absent/ambiguous images fail |
| Cluster cardinality/energy | Multi-centre fixture yields per-centre instances with own slots/codes; `cluster_energy` equals direct lookup for every allowed particle; rebuild equals stored code |
| Code lookup | All eight raw assignments resolve; pre-map returns the recompile-required error; removed tuple returns `MissingOccupationCode`; no sorting/reduction path |
| Code→energy | Distinct synthetic energies per code give expected non-zero values (samples are zero) |
| Energy vectors/delta | `node_energy` equals a brute-force site+pair sum; asymmetric table with one-directional link yields the owner-major delta and differs from sender-major |
| Initial energy | Multi-cell hand-computed site+pair+cluster total matches exactly; debug recomputation agrees |
| Pools | Buckets, mask filtering, optimizer removal, two-cell members, swap-remove slot update, selectable count, re-add, `max_pools`, reserved capacity |
| Jump status | Link set equals naive receiver-major recomputation per cell; structural filter; `L·(L−1)` bound; cross-bucket `resolve_node` |
| Goals/normalization | Pre-run/main/total/block, factors, `dof`, `nu_max` exit 13 on zero/NaN, `dt`; zero total and `u64` overflow rejected |
| Bounds/cancel | Each limit and the plan reject before allocation; `plan == report`; cancellation returns `Cancelled` |
| Resume | Exact restore; signature/seed/size/mapping mismatches rejected; `RawMax` preserved; `AlreadyCompleted` |
| `Send`/`!Sync` | `compile_fail` doctest cannot assert `Sync`; positive `Send` assertion |
| Mobile classification | A particle matched by no active transition branch is immobile, untracked, and excluded from goals/statistics; a passive species on an active path is mobile; a non-void species at a KMC stable-path node is mobile by the state-code branch |
| Allocation | Zero allocations in hot accessors and pool helpers |
| Real packages | All fixtures initialize (or return the documented pre-map error) and satisfy the acceptance list |
| 10×10×10 | Real fixture under 100 ms; populated clone measured for time/memory |
| Determinism | Context summary identical across two initializations |
| Benchmark/stress | Criterion medians with a same-class baseline; a 500,000-position synthetic model stays within limits |

### Performance and memory budgets

10×10×10 real-writer fixture and populated clone: < 100 ms and ≤ 64 MiB each; 6×6×6 and 2×2×2 fixtures < 20 ms each;
500,000 environments × 64 particles (limit case) ≤ `max_context_bytes` = 1 GiB; zero allocations after construction;
a same-class Criterion baseline where > 10 % regression is a release failure. The table-free ceria fixture is not a
pair/cluster-scale measurement; the populated clone is, and both are recorded. Absolute timings compare only within
the recorded runner class.

## Dependencies

Depends on spec-13 (`JobPackage`, runtime model, lattice, environment/pair/cluster tables, RNG, fixtures, exit codes)
and the cluster-code expansion contract (`ClusterTable::lookup`, `code_expansions`, populated/pre-map fixtures).
Constrains the energy engine (owner-major delta, codes, vectors, field scale), the KMC/MMC engines (pools, jump status,
goals, normalization, `dt`, node resolution), the state layer (tracker index, signature/seed binding), and the CLI run
path. Depends on `../adr/0005-statistical-parity-and-rng.md` and
`../adr/0012-transport-and-msd-definitions.md`.

Open question: the v1 payload drops the cluster member's relative offset, so a cross-image or multi-centre ambiguous
cluster is rejected at initialization; the permanent fix is a future `.msl` revision persisting the offset or
fractional P1 coordinates, and a build-time diagnostic in the compiler would surface the case earlier. Open question:
the positional transport formula cannot be recomputed from v1; the engine owns the field term and must bound the stored
vector's use.

Legacy packages without `fractional` P1 coordinates or cross-bucket classification dependencies keep loading; a
legacy cross-bucket package that needs translated positions fails closed with a rebuild error until recompiled with
the current writer.

## Risks

| Risk | Mitigation |
| --- | --- |
| Cluster member offsets absent from v1 | Fail closed on zero/multiple images; lookup cross-check; recorded limitation and future format decision; accepted rotated image distinguished from rejected cross-image |
| Energy convention differs from the original | Documented deviation, multi-cell hand computation, same decomposition in the engine, parity coverage |
| Link-graph memory at 500k positions | Owner-major CSR + inverse, plan before allocation, total cap, report, nightly stress |
| Wrong table/row in a delta | Owner/receiver-major rule stated once and tested with an asymmetric table and a one-directional link |
| Derived-array blowup (`K·C`, `P·D`) | Every array planned and capped; the counting pass rejects before the `Vec` exists |
| Jump-status staleness/overflow | Structural filter, derived bound with an invariant error, status/link caps, engine test |
| Pool update bugs/collisions | Supercell members, one global slot map, per-P1 `pool_of`, two-cell test, invariants |
| Resume drift or silent reset | Signature/seed/size/mapping checks, `RawMax` preservation, `AlreadyCompleted`, state fixtures |
| `f64` non-determinism | Fixed summation order, tie-broken sort, no parallel init |
| API change after the energy engine starts | API frozen at the third construction phase; a rework triggers a stop-and-report |
| Zero-selectable/mobile/total packages | Explicit exit-12 errors with actionable messages and a troubleshooting section |
| Fixture absence for pair/cluster scale | Table-free real fixture plus a measured populated clone, limitation recorded |
| Multi-centre instance drift | One instance per slot-0 link, per-instance slots/codes; centred and ambiguity fixtures |
| Symmetry-reduced cluster codes | Expansion-map lookup only, no solver symmetry or direct-index fallback; two fixtures |
