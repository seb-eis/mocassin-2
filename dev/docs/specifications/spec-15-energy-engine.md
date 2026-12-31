# Spec 15 — Energy Engine

## Purpose

Compute the energy change of a proposed transition exactly and efficiently, with a clear unit convention and tests
against hand calculations. This is the physics core shared by KMC and MMC: the engines draw, classify, and accept;
this layer tells them what the energies are and commits what they accept.

## Scope

In scope:

- the solver `energy/` concept module: `EnergyEngine`, `TransitionEnergies`, `ExchangeEnergies`, the read-only
  transition evaluation, the commit-side delta propagation, the MMC exchange entry points, the
  acceptance-exponential kernel, and the error mapping;
- `apply_state_change`/`apply_exchange`: the fixed-order state application (particles, flags, mobile tracker ids, pool
  membership, owner-vector updates, cluster rebuild) and the on-the-fly exact incremental lattice energy;
- the owner-major versus transposed/sender-major delta criterion (the deferred criterion from the context
  specification), owned and tested here;
- tests, benchmarks, documentation.

Out of scope:

- **no KMC or MMC loop**: no selection draw, acceptance decision, `exp` call site, time/MCS advance, or outcome
  classification. The engine never draws from the RNG;
- **no tracker values, histograms, counters, or `.mcs`**: `apply_state_change` maintains the context's
  per-environment index arrays only; the engines increment counters and the state layer owns tracker values and the
  state document;
- **no format, schema, version, manifest, or signature change**; no new committed fixture package — tests extend
  existing real packages and hand-build in-process rule/lattice variants;
- **no .NET change**: compiler-side static-S2 computation is deferred; the `static_correction` payload semantics stay
  as written;
- **no new external crate** and **no context memory-plan change**: the engine adds no context arrays, scratch
  buffers, or plan entries;
- **no public context API break**: the engine uses the context's public accessors/mutators plus crate-internal arena
  helpers added here (flag derivation, mobile-tracker permutation, cluster code/row rebuild);
- **no alpha-method S1** or other interpolation variants; the default midpoint rule only;
- **no mobile-only link optimisation, parallel evaluation, or fast-math/FMA changes**.

### Original reference

- All energies are kT internally; output converts to eV with `EnergyFactorKtToEv`.
- Initial environment energy: site/defect background; pair tables `[center_particle][partner_particle]`; cluster
  tables `[mapped_row][occupation_code]` with the cluster term folded into the centre environment's energy function.
- KMC transition (`SetKmcStartTransitionBaseAndFieldEnergyStatesOnContext`):
  - `S0 = Σ_i E_env[path_i][S0_i]`; `RawS1 = Σ_{i≥1} E_env[path_i][S1_i]` (node 0 contributes zero), where the
    original per-environment energy vector `E_env` already includes the cluster contribution centred on that path
    environment. The new solver therefore includes the current cluster term at each path-node centre with its S1
    particle in `raw_s1`, matching the original environment-energy read.
  - dynamic `S2` was computed by backing up touched energy entries, applying the state change and jump-link deltas,
    reading the final-state path energies, and restoring; a per-rule **scalar** static correction (`NaN` = dynamic)
    replaced the delta pass when every affected link carried no cluster and the delta was state-independent;
  - default `ΔE_conf = S2 − S0`, `S1 = S0 + RawS1 + 0.5·ΔE_conf`; an alpha-interpolation variant existed for plugins
    and is not the default.
- Field: `E_field = −(direction.ElectricFieldFactor·rule.ElectricFieldFactor)`; `b01 = (S1 − S0) + E_field`;
  `b10 = (S1 − S2) − E_field`; the no-field variants feed the unstable classification.
- Acceptance: `P_raw = exp(−b01)` (libm `exp`, or the bit-trick approximation behind the flag),
  `P_norm = P_raw·K_norm`, accept if `P_norm >= U[0,1)`.
- Outcomes: `b10_noField ≤ 0` → end-unstable; `b01_noField ≤ 0` → start-unstable; otherwise accept/reject on
  `P_norm`.
- Lattice energy was `0.5·Σ_stable E[current]` in eV (pair double-count correction misapplied to the site and cluster
  terms).
- Known quirks: the static correction is a scalar with a NaN sentinel; the jump-link buffer keeps only the first link
  between a path pair (duplicate periodic images with distinct pair tables are undercounted in the dynamic S2 delta
  while the energy vectors sum them); the 0.5 lattice correction is valid only for pair interactions; the field sign
  needs a physical test.

## Design

### 1. Energy engine API

```rust
/// The transition-energy view over one simulation context. Zero-sized; allocation-free.
pub struct EnergyEngine<'a> { ctx: &'a mut SimulationContext }

/// The KMC transition energies of one resolved rule application, in kT.
pub struct TransitionEnergies {
    pub s0: f64,
    pub s1: f64,                    // full S1 = s0 + raw_s1 + 0.5 * conf
    pub s2: f64,
    pub barrier_forward: f64,       // b01 = (s1 - s0) + field_term, with field
    pub barrier_backward: f64,      // b10 = (s1 - s2) - field_term, with field
    pub field_term: f64,            // -0.5 * field_scale * (direction_transport(rule, direction) · ê)
}

impl TransitionEnergies {
    /// The raw S1 contribution (site+pair plus path-centre cluster term, node 0 excluded) used by the edge histogram.
    pub fn raw_s1(&self) -> f64 {
        self.s1 - self.s0 - 0.5 * (self.s2 - self.s0)
    }
}

/// The MMC two-site exchange energies, in kT. `delta = s2 - s0`.
pub struct ExchangeEnergies { pub s0: f64, pub s2: f64 }

impl<'a> EnergyEngine<'a> {
    pub fn new(ctx: &'a mut SimulationContext) -> Self;

    pub fn transition_energies(
        &self, selected: EnvId, direction: JumpDirectionId, rule: &JumpRule,
    ) -> Result<TransitionEnergies, ContextError>;

    pub fn exchange_energies(
        &self, a: EnvId, b: EnvId, new_a: ParticleId, new_b: ParticleId,
    ) -> Result<ExchangeEnergies, ContextError>;

    pub fn apply_state_change(
        &mut self, selected: EnvId, direction: JumpDirectionId, rule: &JumpRule,
    ) -> Result<(), ContextError>;

    pub fn apply_exchange(
        &mut self, a: EnvId, b: EnvId, new_a: ParticleId, new_b: ParticleId,
    ) -> Result<(), ContextError>;
}
```

- **Evaluation is read-only; application commits.** `transition_energies`/`exchange_energies` take `&self` and mutate
  nothing. The engine holds `&'a mut SimulationContext` because the apply methods commit: particles, flags, mobile
  tracker ids, pool membership, owner energy vectors, cluster codes/rows, and `lattice_energy_ev`.
- **No `apply` flag on the evaluation.** The caller cannot know whether to commit before the energies exist; the
  contract is evaluate → decide → apply. A fused call would recompute the evaluation or fuse the acceptance decision
  into this layer, both wrong.
- **`Result`, not panic.** Run-time cluster-code resolution can fail (`MissingOccupationCode` for a tuple absent from a
  present map, `ExpansionMapAbsent` for a pre-map package whose reached tuple is non-canonical — a legal
  initialization can reach it during a run), and a non-finite field term is exit 13. Both propagate as
  `ContextError`. The commit methods re-resolve every affected code before the first mutation, so a failed apply
  never leaves a half-committed context.
- **Composition.** Exactly one mutable borrow of the context exists at any time. A loop context that owns the context
  constructs a short-lived `EnergyEngine::new(&mut *self.ctx)` per call; the reborrow is free. That per-call form is
  the **only** supported composition: the engine's `ctx` field is private and it exposes no context accessor, so a loop
  context cannot host the engine view and reach the context through it. No struct may hold both
  `ctx: &'a mut SimulationContext` and an `EnergyEngine<'a>` — two simultaneous mutable borrows, which the compiler
  rejects.
- **Allocation and memory.** The engine is zero-sized, adds no context arrays, no scratch buffers, and no memory-plan
  entries. All locals are fixed-size (path ≤ 10 nodes, cluster slots ≤ 9, override lists bounded by both). A counting
  allocator observes zero allocations in evaluation and commit.
- `env` arguments are `EnvId` (absolute supercell environments); `PositionId` remains the P1 index and is used only
  through the context's P1-keyed accessors.
- The acceptance-exponential kernel is a free function of the module; the engines call it with the job's
  `use_fast_exp` flag.

### 2. Transition energies

Given a direction with path positions $p_0 \ldots p_{L-1}$ (resolved at the selected environment) and a rule with state
codes `S0, S1, S2`:

$$\begin{aligned}
s_0 &= \sum_i E[p_i][S0_i] + \sum_c C[c][S0_c]\\
\mathrm{raw}\,s_1 &= \sum_{i=1}^{L-1}\Bigl(E[p_i][S1_i] + \sum_{c\text{ centred at }p_i} C_{S0}[c][S1_i]\Bigr)
  \qquad (p_0\text{ contributes zero})\\
s_2 &= \text{the S2-state energies, computed read-only}\\
\mathrm{conf} &= s_2 - s_0\\
s_1 &= s_0 + \mathrm{raw}\,s_1 + \tfrac{1}{2}\,\mathrm{conf}\\
\mathrm{transport}_{\text{dir},\text{rule}} &= \sum_i \bigl(q(S2_i)-q(S0_i)\bigr)\,\mathrm{ToCartesian}(\texttt{direction.node\_displacements}_i)\\
\mathrm{field} &= -\tfrac{1}{2}\,\texttt{field\_scale}\,(\mathrm{transport}_{\text{dir},\text{rule}}\cdot\hat{e})\\
b_{01} &= (s_1 - s_0) + \mathrm{field}\\
b_{10} &= (s_1 - s_2) - \mathrm{field}
\end{aligned}$$

- The S0/S2 sums, the 0.5 pair convention, and the cluster-at-centre rule are frozen plan content. The **S1 midpoint
  rule** has its first normative home here; it matches the original's default
  (`S1 = S0 + RawS1 + 0.5·conf`) with the original's cluster-inclusive environment energy. `s_1` is the full S1;
  `barrier_forward = b_01` and `barrier_backward = b_10` (with field). `raw_s1()` recovers the raw S1 contribution
  (site+pair plus each path-centre's current cluster term at the S1 particle) for the spec-16 edge histogram without
  re-deriving the formula in the engine. The **no-field classification variants** $b_{01}^{noField} = s_1 - s_0$ and
  $b_{10}^{noField} = s_1 - s_2$ are what the engines compare against zero for start/end-unstable; they are derivable
  from the exposed values and exposed as named accessors so the two layers cannot disagree.
- `E[env][p]` is the **site+pair** owner vector built by the context (in kT); `C[c][p]` is the separate per-centre
  cluster energy (in kT). The $\sum_c$ runs over **every instance centred at a path node**; an instance whose centre
  is not a path node is not read during evaluation but is updated when the state is committed. There is no double
  count: `E` does not contain the cluster term.
- **Why current-state reads are the S0-state reads:** the caller looked the rule up by the path's current particles
  (`StateCode0`), so the current occupation is `S0`. `raw s_1` reads the same current surroundings at the `S1_i`
  particles — the surroundings are unchanged in the hypothetical transition state — and adds each path-centre
  cluster term with the centre's S1 particle in slot 0. The cluster term is thus included in `raw_s1` at every path
  node `i ≥ 1` whose environment owns a cluster; node 0 still contributes zero. This matches the original
  environment vector `E_env` and changes the S1/barrier and edge histogram when a cluster centre sits on a path
  node with an S1 particle.
- **Units discipline.** Every internal sum is in kT. The context's vectors, cluster energy rows, `field_scale`, and
  initial total are already kT; the model's pair/cluster tables stay in eV, so every direct model-table read made by
  this layer — a pair delta or a raw-tuple cluster energy — is multiplied by `ev_to_kt()` exactly once, at the read.
  eV appears only at output boundaries (`lattice_energy_ev`).
- **State codes** are packed particle IDs in path order; decode with bounds checks (the reader already validated them
  against the particle count).
- **Cluster S2 terms.** For each instance centred at a path node, build the raw tuple from the final state with
  `occupation_code(instance, centre_cell, overrides)` (the overrides are the path nodes' `S2` particles at their slot
  in that instance) and resolve it once with `cluster_lookup`, which wraps the approved expansion-map lookup. Read the
  energy as `table.energies[canonical_index]·ev_to_kt`. Never sort/minimise slot particles or re-run symmetry; never
  mutate code bytes per jump link — an intermediate occupation tuple may not exist in the table.
- **Void-member rule.** A cluster cell whose centre or member slot is void has no canonical occupation row: the
  contribution is zero (the empty cluster). The engine must **not** call `cluster_lookup` for such a tuple; it uses the
  absent code/zero energy row for the current state and contributes zero for the S2 override tuple. Non-canonical
  **non-void** fail-closed behaviour is unchanged.
- **Field input** is derived per direction/rule pairing from spec-08's split representation:
  direction `node_displacements[i] = x_i − x_0` (fractional P1), rule states `S0`/`S2`, and particle charges:
  $\mathrm{transport} = \sum_i (q(S2_i)-q(S0_i))\,\mathrm{ToCartesian}(\texttt{node\_displacements}_i)$ in e·Å.
  Charge conservation makes this the node-wise endpoint-moment difference $\sum_i (q(S2_i)-q(S0_i))x_i$; it is not
  a particle-identity pairing. A node with unchanged charge contributes nothing and void carries no charge; a
  particle that changes charge at a fixed site contributes through the endpoint moments. The same abstract rule
  shared by several rotational/symmetry directions therefore gets the correct direction-specific vector.
  - $\hat{e}$ is the context's normalized field direction; `field_scale = |E|·1e-10/kT_eV` is precomputed by the
    context; use them rather than re-deriving the constant, so the unit chain lives in one place.
  - $\text{field} = -\tfrac{1}{2}\cdot\texttt{field\_scale}\cdot(\text{transport}\cdot\hat{e})$, a frozen convention.
    For a single charge $q$ moving by $\Delta x$ it reduces to $-\tfrac{1}{2}qE\cdot\Delta x/kT$; a vacancy hop carries
    the correct sign because the ion moves once and the void has no charge. An identical-ion exchange has zero net
    charge transport; a distinct-charge exchange does not. A positive charge moving along the field lowers $b_{01}$.
  - **Trust boundary.** The geometry and charges come from the untrusted package and are covered by the model
    signature, not the parameterization signature. A current package carries `node_displacements`; the reader
    validates its length/finiteness and particle-index bounds. A legacy package omitting `node_displacements` is
    readable, but nonzero field evaluation fails closed (exit 12 with a rebuild diagnostic) rather than guessing
    from movement or trusting a removed stored vector. A non-finite computed field term is `NonFiniteFactor`
    (exit 13).
  - `direction.movement` and `direction.path_vector` are tracking/display geometry only and are not used to derive
    the field. Zero field yields a zero field term.
- For MMC, S1 and the field are unused.

### 3. The S2 evaluation (read-only, dynamic)

The design replaces the original's backup/apply/restore with **direct sums over read-only data**. The numbers are
identical because the S2-state energy of a path node differs from the current vector entry only through the partners
that changed, and every one of those partners is a path node. **The receiver need not change:** an unchanged path node
still needs its own-row correction when a linked partner changes. The per-node correction is therefore accumulated for
**every** path node, not only the changed ones:

1. Resolve the path nodes $p_0 \ldots p_{L-1}$ from `(selected, direction)` with the context's
   `resolve_path`/`resolve_node` — the single implementation of the wrapping rule.
2. For **every** path node $i$ — changed ($S0_i \ne S2_i$) or spectator ($S0_i = S2_i$) — and for **every** link
   $\ell$ in the node's **own** forward link range whose resolved partner is a path node $j$ with $S0_j \ne S2_j$,
   accumulate the pair delta at the row of the state being evaluated:

$$\Delta_i = \sum_{\ell}\Bigl(
  \texttt{pair\_table}[\ell.\texttt{pair\_id}][X_i][S2_j]
  - \texttt{pair\_table}[\ell.\texttt{pair\_id}][X_i][S0_j]\Bigr)\cdot\texttt{ev\_to\_kt}$$

   where $X_i$ is the state's particle at the receiver ($S2_i$ for the S2 sum). The link belongs to the receiver, so
   the table is the owner's table and the row is the owner's row. The $S0_i \ne S2_i$ receiver filter is **not**
   applied; only the partner filter $S0_j \ne S2_j$ remains, as a zero-delta skip. The receiver walk is also **not
   filtered by structural stability**: the energy vectors sum every forward link of every environment, so the exact
   S2 sum must too. The jump-status link set is not the evaluation's source: it keeps one sorted receiver link per
   ordered path-node pair and filters receivers by structural stability, so it would drop duplicate periodic images
   and structurally unstable receivers. **All** links in the receiver's own range contribute, including several
   periodic images of the same partner with distinct pair tables.
3. $s_2 = \sum_i (E[p_i][S2_i] + \Delta_i) + \sum_c C_{S2}[c]$, where $C_{S2}[c]$ is the override-resolved cluster
   term of §2 and the sum over $i$ again runs over **every** path node. Cluster codes are built once per affected
   instance from the final state; no intermediate code exists, so the two-member-change case cannot hit a missing
   tuple.

- **No mutation, no restore, no scratch.** Nothing is backed up because nothing is written: the evaluation reads the
  vectors, the model tables, and the override builder. This removes the restore-exactness failure mode and makes the
  zero-allocation proof structural. It also avoids a context-resident scratch buffer for the affected-owner set,
  which would be a new memory-plan entry with caps and invariant checks.
- **Order independence.** The per-node delta sums are plain additions over independent links; cluster terms are
  functions of the final state alone. Floating-point summation uses the fixed link order, so results are reproducible
  on one platform/compiler.
- **Static correction (fail-closed v1 decision).** `rule.static_correction` is `Option<[f64;3]>`; the v1 writer emits
  `null` for **every** rule, and the reader rejects non-finite components when a value is present, so `None` is the
  only value a v1 package can carry and NaN is not a legal sentinel. The non-null energy semantics are **undefined in
  `.msl` v1** (the original's correction is a scalar; the payload field is a 3-vector whose projection is unwritten).
  The engine therefore:
  - `None` → the dynamic path above (the only mode reachable from a v1 package);
  - `Some(_)` → a documented fail-closed error (exit 12, "static S2 correction not defined for this package version;
    rebuild the package"), never a guess, never a silent fall-back to dynamic that would drop a physics term the
    author intended.
  The optimisation (compiler-computed corrections, a defined payload projection, dynamic-vs-static equivalence
  tests) is a named follow-up; landing it needs a new model projection version.

### 4. Environment deltas on commit

When a position `V` changes from particle `old` to `new` **and the change is committed**, the environments whose
vectors change are the **owners** of the links that point at `V`. Never iterate `links(V)` and apply those tables to
the other side — that transposes the pair table.

- For every `IncomingLink { owner_position, link_id }` in `incoming(V)`, let
  $L = \text{links(owner\_position)}[\text{link\_id}]$, $owner = wrap(cell(V) - L.offset)\cdot P + owner\_position$,
  and $p_{owner}$ be the owner's current particle. Apply

$$E(\text{owner}, p) \mathrel{+}=
  \texttt{pair\_table}[L.\texttt{pair\_id}][p][new]
  - \texttt{pair\_table}[L.\texttt{pair\_id}][p][old]
  \quad\text{for every } p \in [0, pc)$$

  The whole `pc` vector is materialised, so every row is updated, which is more complete than the original's
  `update_particle_ids` list (retained read-only for a later optimisation). The table and the row both belong to the
  owner; a reverse link is not required and must not be synthesised.
- For each `ClusterAssoc { instance, slot }` on `L` — the **member-side** route — the owner is the instance's centre:
  after all particle changes, rebuild the instance's raw tuple **once** from the committed state, resolve it with
  `cluster_lookup`, and update `cluster_energy[instance, cell(owner), p]` from the table (× `ev_to_kt`) for every
  allowed centre particle. A void centre or member contributes the zero row with no lookup.
- **Centre-side route.** A changed environment `V` can also be an instance's **centre** while none of that instance's
  members changes. Such an instance is in no changed member's `incoming` set, but its slot-0 code, energy rows, and
  `U` term change. For each instance in `centres(position(V))`, the affected entry is `(instance, cell(V))`. The
  **affected set** is the deduplicated union, over every changed `V`, of the member-side `(instance, cell(owner))`
  pairs and the centre-side `(instance, cell(V))` pairs. Rebuild and account once per affected `(instance, cell)`; an
  instance may be reached by both routes (deduplicate). The pre-commit row `C` for every affected `(instance, cell)`
  is captured before the rebuild overwrites it; the cluster difference is accumulated later from that captured value.
- Cluster code lookup is the context's `cluster_lookup`/expansion-map contract. This layer does not search
  `occupation_codes`, does not sort the slot tuple, and does not apply symmetry: `MissingFromMap`/`ExpansionMapAbsent`
  keep their exit meanings.
- Cluster table layout: one energy per occupation code, slot 0 = centre particle, no centre row;
  `particle_table_mapping` is the ascending allowed centre-particle list.
- Skip zero deltas early (`old == new` or a zero table difference). Multiple changed environments may share an owner;
  pair updates are per-link and order-independent, and the cluster rebuild is a function of the committed state. The
  affected-set deduplication is what makes the centre-only and shared-centre cases exact.

### 5. Lattice energy

- The initial total is the context's; the engine continues with the same exact decomposition:
  $U = \sum_{\text{stable}} \text{site}[P][p] + 0.5\sum_{\text{stable}} \text{pair}[env][current]
  + \sum_{\text{instances}}\sum_{\text{cells}} \text{cluster}[instance][cell][\text{centre particle}]$, stored as
  `lattice_energy_ev = U_kT·kt_ev`. The cluster term is instance × cell; do not drop the cell dimension.
- The 0.5 factor corrects pair double counting **only**; the site background is counted once and a cluster once at its
  centre.
- **Incremental update.** The apply methods accumulate the exact `ΔU` on the fly during the same commit pass — no
  second pass, no snapshot arrays. Write $\text{site}_V = \text{site}[P(V)][old_V]$,
  $p_V = \text{pairpart}(E(V, old_V))$ (the vector entry minus its site background), $\sigma_V$ for the old `STABLE`
  flag, and the primed forms for the committed state (after-values are read after the owner-delta pass, so they
  already contain every intra-path change):

$$\begin{aligned}
\Delta U =\;&
  \sum_{V \in \text{changed}}\bigl(\sigma'_V\,\text{site}'_V - \sigma_V\,\text{site}_V\bigr)\\
  &+ \tfrac{1}{2}\Bigl[\sum_{V \in \text{changed}}\bigl(\sigma'_V\,p'_V - \sigma_V\,p_V\bigr)
    + \sum_{V \in \text{changed}}\;\sum_{O \in \text{incoming}(V)\setminus\text{changed}}
      \sigma_O\,\delta_{(O,V)}\Bigr]\\
  &+ \sum_{\text{affected } (i,c)}\bigl(C'_{i,c} - C_{i,c}\bigr)
\end{aligned}$$

  $\delta_{(O,V)}$ is the **per-link** pair delta at an unchanged owner $O$'s **current** particle row for the incoming
  link to changed environment `V`: `pair_table[L.pair_id][p_O][new_V] − pair_table[L.pair_id][p_O][old_V]` (×
  `ev_to_kt`). $\sigma_O$ is the owner's `STABLE` flag, which cannot change because `O` is unchanged. **The stability
  weight is required:** `U` sums pair rows over **stable** environments only, so an unstable unchanged owner's delta
  must contribute zero, not `0.5·δ`. A changed environment's own row is counted in the first bracket (its after-value
  contains the deltas from the other changed environments, which is why the second bracket excludes changed
  environments — the 0.5 applies exactly once per pair row). `C`/`C'` are the affected `(instance, cell)` rows at the
  centre's current particle; a centre particle change moves the row, and the affected set is the deduplicated union
  of the member-side and centre-side routes. `C` is captured before the cluster rebuild overwrites the row, and the
  cluster term is `C' − C`. Then `lattice_energy_ev += ΔU·kt_ev`.
- The debug consistency assertion (`check_lattice_energy` against `recompute_lattice_energy_kt`) runs after every
  accepted step in debug builds and property tests; release runs recompute periodically (before save/abort decisions)
  as a defensive check.
- MMC abort logic uses the change in lattice energy and accepted `ΔE` samples; the values come from the same
  bookkeeping.

### 6. State application

`apply_state_change(selected, direction, rule)` commits the rule's `S2` occupation at the resolved path. The order is
fixed, documented, and never hash-iteration-dependent:

1. **Resolve before mutating.** Rebuild every affected instance's raw tuple from the final state (override builder +
   `S2` overrides) and resolve the codes, so a lookup failure returns before the first mutation. Capture each
   affected `(instance, cell)` row `C` in this pass, before any rebuild can overwrite it.
2. **Particles and flags.** Set the particle for each path node with $S0_i \ne S2_i$, then derive the node's flags
   entry once per change (crate-internal helper; `STABLE`/`MOBILE` per the context rules — never a full-array scan).
3. **Mobile tracker ids.** Permute the context's `mobile_tracker` entries through the rule's compiled
   `mobile_tracker_order`: entry `i` moves the pre-state identity of path node `i` to its destination node,
   including spectators whose particle value is unchanged. A non-void destination keeps the assigned identity even
   when its branch is classified immobile (original tracker-follows-particle behaviour, e.g. a stable void-donor
   reverse rule), with `HAS_MOBILE_TRACKER` following live ownership; a void destination holds no id, and
   `mobile_positions` is rebuilt for the path ids. The rule's
   `tracker_order` is the independent global-tracker order and is not used here. The context's mobile count and
   KMC goal multiplier remain the job's initial-lattice count (spec-14), so an identity may live at an immobile
   non-void destination. An absent legacy `mobile_tracker_order` fails closed with an actionable rebuild error
   before any mutation. The state layer owns tracker values and its live inverse mapping.
4. **Pool membership.** Remove the departed and add the arrived particle for each changed environment (the context
   reads the current particle; callers always set particles first).
5. **Owner deltas.** For each changed environment, distribute the §4 pair deltas to every owner in `incoming(V)` (all
   `pc` rows; the owner may or may not be a path node).
6. **Cluster rebuild.** Once per affected `(instance, cell)` — the deduplicated union of the member-side and
   centre-side routes — store the new code, `code_id`, and every allowed centre particle's energy row from the
   committed state.
7. **Lattice energy.** Accumulate the exact `ΔU` into `lattice_energy_ev`, over the same affected set, using the `C`
   values captured in step 1 rather than rereading the overwritten cluster rows.
8. Counters, histograms, tracker values, and time are **not** touched here: the engines increment, the state layer
   records.

`apply_exchange(a, b, new_a, new_b)` is the same sequence for the two changed environments with no path resolution.

### 7. MMC exchange

- `exchange_energies(a, b, new_a, new_b)` returns `{s0, s2}` with no S1 and no field:
  $s_0 = E[a][old_a] + E[b][old_b] + \sum_{\text{instances centred at } a \text{ or } b} C[\text{current}]$ and
  $s_2 = E[a][new_a] + \Delta_a + E[b][new_b] + \Delta_b
  + \sum C[\text{S2-override-resolved}]$, where $\Delta_a$ contains the pair deltas at `a`'s own links whose partner is
  `b` (row `new_a`, old/new `b`), and $\Delta_b$ symmetrically — the linked case. When `a` and `b` are not linked in a
  direction, that side's delta is zero (the independent case; the owner-major rule still applies per side and no
  reverse link is synthesised). This per-side rule is **deviation D-7**: the original applies both deltas only when
  links exist both ways and otherwise reads the entries uncorrected, so a one-directionally linked exchange differs
  between the two implementations. The independent per-side delta is exact for the payload as written. Cluster
  overrides are the two sites' new particles at their slots.
- `apply_exchange` commits through the same sequence. `a == b` is a no-op ($s_0 = s_2$); the MMC engine filters it as
  rejected before calling.
- The pair/cluster delta logic is shared with KMC (same kernel); only the entry points and the no-field/no-S1 policy
  differ.

### 8. Numerics

- `f64` everywhere; `f32` never appears in an energy computation.
- Table non-finiteness is rejected upstream (reader, context used-value checks). This layer rejects **computed**
  non-finite results: a non-finite field term is `NonFiniteFactor` (exit 13); a non-finite returned energy or `ΔU` is
  an `Invariant` error (exit 13), never silently propagated into the acceptance comparison or the lattice total.
- `static_correction` is `None` (dynamic) or a finite present value (reader-enforced); there is no NaN sentinel in
  this format, and a present value fails closed.
- No fast-math/FMA contraction that changes results across platforms. If the compiler emits FMA, use explicit
  operations or document the statistical equivalence.
- **Acceptance-exponential kernel.** One public free function computes the acceptance exponential: libm `exp` by
  default; when the job's `use_fast_exp` flag (bit 2 of the solver-job flags) is set, a range-reduced binary-exponent
  kernel with cubic residual `1 + x·(1 + x·(0.5 + x/6))` (libm fallback outside `[-700, 700]`), bounded to ≤ 3.5 %
  relative error. This is deliberately **not** the original's Schraudolph `FastExp32RmsError` linear-in-mantissa
  bit trick; recorded deviation from the original for `useFastExp` jobs (the default libm path is unchanged). Tests
  bound the approximation's relative error and verify it is off by default. The engines own the draw, the `K_norm`
  multiplication, and the `>= U[0,1)` comparison convention; this layer supplies only the kernel and its bound.

### 9. Energy validation

Small hand-computed systems:

- two particles with one pair interaction;
- an asymmetric pair table ($t[a][b] \ne t[b][a]$) with a one-directional link — prove the owner's table and row are
  used, because the sender-major answer differs;
- a **spectator receiver** ($S0_i = S2_i$) that owns a link to a changed node — its own-row delta is accumulated and
  `s2` equals the brute-force value;
- a receiver with two periodic-image links (distinct pair tables) to the same changed sender — both deltas accumulate;
- a three-body cluster; a transition that changes two members of one cluster in one step (the final-state code is
  built once; no intermediate code exists);
- a cluster whose **centre** changes while none of its members changes — the code, rows, and `ΔU` term are rebuilt
  through the centre-side route;
- a cluster centre or member that is void (the zero-row rule, no lookup);
- site-energy offsets shifting a barrier;
- a three-site migration with known S0/S1/S2, and its reversal (forward/backward barriers swap);
- a cluster-centred path node with $S1_i \ne S0_i$ (the raw-S1 cluster-inclusive rule);
- an **unstable unchanged owner** of a link to a changed environment — its `ΔU` pair delta is weighted by
  $\sigma_O = 0$ and the incremental total equals the full recomputation;
- field sign: a positive charge moving along the field lowers the forward barrier;
- the MMC exchange in the linked, unlinked, and **one-directionally linked** cases, plus the two-state
  detailed-balance ratio under a minimal in-test Metropolis driver (test code only; the MMC engine owns the production
  sampler).

## Interfaces and contracts

- `EnergyEngine` is a zero-sized view over one mutable context; evaluation is read-only, application commits.
- The only supported composition is a per-call `EnergyEngine::new(&mut *self.ctx)`; no struct holds both the context
  borrow and the engine.
- S0/S1/S2 formulas, the 0.5 midpoint rule, the field convention, and the cluster-at-centre rule are frozen scientific
  conventions.
- The transport vector is recomputed per direction/rule from `node_displacements` and endpoint charges; the engine
  rejects a missing legacy geometry on a nonzero field (exit 12) and a non-finite result (exit 13).
- The affected set on commit is the deduplicated union of the member-side and centre-side cluster routes.
- `ΔU` uses the 0.5 pair weight exactly once and the stability weight on every unchanged-owner delta.
- Cluster resolution uses only the context's expansion-map lookup; no solver-side symmetry.
- The engine adds no context arrays and no memory-plan entries; evaluation and commit allocate nothing.
- `Some` static correction fails closed; `None` is the only v1 value.

## Acceptance criteria

- Hand-computed pair, site, and cluster systems match exactly through `transition_energies` (two particles/one pair, a
  site offset, a three-body cluster).
- A three-site migration with known S0/S1/S2 produces the expected `TransitionEnergies`; reversing the migration swaps
  the forward/backward barriers.
- On a package with an asymmetric pair table and a one-directional link, the transition energies equal a brute-force
  recomputation that uses the owner's table and row, and differ from the transposed/sender-major value.
- Field terms have the correct sign and magnitude for a known charge displacement; two directions sharing one rule
  get their own field terms for arbitrary field axes; a legacy package without `node_displacements` fails closed on
  a nonzero field; a non-finite field term is rejected (exit 13).
- Cluster codes: the cluster-code-expansion fixture's eight raw assignments (including the two non-canonical tuples) evaluate
  through the context lookup with no solver-side symmetry; a void centre or member contributes the zero row with no
  lookup; a run-time non-canonical non-void tuple fails closed with the context error.
- A receiver with duplicate periodic-image links (distinct pair tables) to the same changed sender accumulates every
  link's delta.
- A **spectator receiver** ($S0_i = S2_i$) that owns a link to a changed node receives its own-row delta; `s2` equals a
  brute-force recomputation over every path node's links.
- The incremental `ΔU` weights an unchanged owner's per-link delta by $\sigma_O$; an unstable unchanged owner of a link
  to a changed environment contributes no pair row, and the incremental total equals the full recomputation.
- A cluster whose **centre** changes while no member changes is rebuilt (code, code id, rows) and its `C' − C` term
  enters `ΔU`; an instance reached by both routes is rebuilt once.
- A rule with `static_correction = Some(..)` (hand-mutated; the v1 writer emits `None` for every rule) is rejected
  fail-closed with the documented exit-12 error; every real sample rule is `None` and dynamic.
- `apply_state_change` updates every owner of a changed environment — including owners outside the path — plus
  particles, flags, mobile tracker ids, pool membership, and the affected instances' codes and rows (including a
  centre-only instance).
- The incremental lattice energy equals the full recomputation after every accepted step (debug assertion and property
  test) on a multi-cell lattice with pair and cluster terms and an unstable link owner.
- MMC exchange energies equal brute-force recomputations in the linked, unlinked, and one-directionally linked cases,
  and the two-state detailed-balance ratio holds under a minimal in-test Metropolis driver.
- Fast-exp is off by default and its relative error is bounded (≤ 3.5 %) when on.
- A counting allocator observes zero allocations in the evaluation and commit hot paths; the engine adds no context
  arrays and no memory-plan entries.
- The `energy` Criterion benchmark records same-runner-class medians with a baseline entry.

## Test strategy

Fixtures: the existing real-writer packages are consumed unchanged — `msl-v1` (site-only ceria; its rules have no
pair/cluster tables), the populated fixture (three P1 positions, four reference-site pair tables, one cluster table, KMC + MMC),
the centred fixture (cross-bucket directions), the cluster-code-expansion fixture (two-member cluster), and the
multi-centre fixture (four instances). No new committed package: hand-built rule/lattice variants are
constructed in-process exactly as the context tests do, and the three-site/hand-computed systems are toy contexts on
the real models.

| Test | Assertion |
| --- | --- |
| Energy property | The incremental lattice energy equals the full recomputation across random accepted/rejected transition sequences on a multi-cell lattice (debug assertion after every step), including an unstable link owner and a centre-only cluster change |
| Acceptance (real packages) | Real rules on `msl-v1` (site-only) and the populated/cluster-code-expansion fixtures (pair/cluster) reproduce hand-computed golden contributions |
| Pair delta | Two-particle swap energy |
| Pair orientation | Asymmetric table + one-directional link: owner-major result equals brute force and differs from the transposed/sender-major result |
| Spectator receiver | An unchanged path node linked to a changed node contributes its own-row delta; `s2` equals the brute-force value over every path node's links |
| Duplicate images | Two links (distinct pair tables) from one receiver to the same changed sender both contribute |
| Cluster delta | Three-body occupation change |
| Cluster rebuild | Two members of one cluster change in one transition; the S2 code is built once from the final state; no intermediate code is resolved |
| Centre-only change | A transition that changes only a cluster's centre rebuilds code, code id, and rows and contributes `C' − C`; an instance reached by both routes is rebuilt once |
| Canonical code path | The cluster-code-expansion fixture evaluates transitions through all eight raw assignments; the two non-canonical tuples contribute the canonical orbit's energy; no symmetry is re-derived |
| Void member | A void centre or member slot contributes the zero row with no lookup; a non-void non-canonical tuple still fails closed |
| Applied state | Every owner of a changed environment is updated, including owners outside the path; flags, tracker ids, and pool membership match the committed particles |
| Site energy | Barrier shift equals the configured site energy |
| S1 | Raw S1 (site+pair plus path-centre cluster term, node 0 zero) + 0.5 conformation; a cluster-at-unstable-centre hand test reproduces the original environment-energy `RawS1`/barriers and edge histogram |
| Field | Sign/magnitude for a known charge displacement; non-finite rejected (exit 13) |
| Static correction | `None` (every v1 rule) is dynamic; a hand-mutated `Some` rule fails closed (exit 12) |
| Lattice energy | Incremental versus full on a multi-cell lattice; an unstable unchanged owner's delta is weighted by `σ_O = 0` |
| MMC exchange | Linked, unlinked, and one-directionally linked two-site deltas equal brute force; the two-state detailed-balance ratio holds under a minimal in-test Metropolis driver |
| Fast exp | Error bound (≤ 3.5 %) and off-by-default; documented deviation from the original `FastExp32RmsError` |
| Non-finite | A computed non-finite energy/`ΔU` is an `Invariant` error; nothing propagates into comparisons |
| Allocation | Zero allocations in evaluation and commit after construction (own test binary) |
| Benchmark | Criterion `energy` medians on the populated fixtures; evidence and same-class baseline entry |

No mocks: real packages via the reader, real domain values, and the counting global allocator as the only test double
(a true process/allocator boundary). The in-test Metropolis driver is test code exercising the public engine, not a
production sampler.

### Performance and memory budgets

| Scenario | Budget |
| --- | ---: |
| Allocation in evaluation and commit (counting allocator) | 0 after construction |
| New context arrays / memory-plan entries | 0 (structural: read-only evaluation, scalar accumulators on commit) |
| `energy` Criterion benchmark (populated 2×2×2; populated-model 10×10×10 clone) | medians recorded with a same-runner-class baseline entry; > 10 % regression against the recorded class is a release failure |
| Per-cycle wall time | recorded here, not gated; the meaningful throughput gate is the KMC/MMC engine's per-core cycle measurement, which this benchmark feeds |

Absolute timings are compared only within the recorded runner class.

## Dependencies

- Depends on spec-14 (context arenas, owner-major links and inverse index, cluster runtime, energy runtime, pools,
  jump status, goals/normalization, resume) and spec-13 (runtime model, rules, expansion-map lookup).
- Constrains the KMC and MMC engines (transition/exchange energies, apply methods, acceptance kernel), the state layer
  (`lattice_energy_ev`, tracker state), and statistical parity.
- Depends on [`../adr/0005-statistical-parity-and-rng.md`](../adr/0005-statistical-parity-and-rng.md) and
  [`../adr/0012-transport-and-msd-definitions.md`](../adr/0012-transport-and-msd-definitions.md).
- Resolved by the rule/direction split: field geometry lives on the direction (`node_displacements`) and charges
  live on the rule's states, so the positional charge-transport formula is recomputed exactly. Legacy packages
  without the direction member fail closed only for nonzero fields.
- Open question: `Some` static S2 correction is undefined in v1 and fails closed. Implementing it needs a defined
  payload projection and a model-projection version.
- Open question: the one-directionally linked MMC exchange follows the exact per-side owner-major rule (deviation
  D-7), which differs from the original's both-or-nothing behaviour. Statistical parity covers the observable effect.

## Risks

| Risk | Mitigation |
| --- | --- |
| Energy convention bugs | Hand calculations, incremental-vs-full checks, golden real-package values |
| Delta applied with the wrong table row (sender-major/transposed) | The owner-major rule stated once and the asymmetric-table + one-directional-link acceptance criterion with a brute-force oracle |
| Spectator receiver undercounted | The S2 evaluation walks **every** path node's own links; the spectator-receiver test compares against brute force |
| Duplicate-image pairs undercounted | The evaluation walks every receiver's own links with a dedicated test; jump-status links are not the evaluation's source |
| Cluster double counting or a missing intermediate code | The per-centre convention and the once-from-final-state rebuild with two-member and centre-only tests |
| Centre-only cluster change left stale | The deduplicated member-side + centre-side affected set and the centre-only test |
| Void-member tuples misclassified as missing codes | The zero-row rule is explicit with its own test row |
| Field sign errors | The single-charge physical test; the frozen `-0.5·field_scale·(transport·ê)` formula and precomputed context factors |
| `Some` static corrections guessed instead of rejected | Fail-closed exit 12 with a hand-mutated rule test; the deferral and follow-up owner recorded |
| Partial state after a failed apply | Resolve-before-mutate; the apply methods return before the first mutation on a lookup failure |
| Incremental `ΔU` drift | The 0.5 exactly once, `σ_O` on every unchanged-owner delta, the deduplicated affected set, and the debug recomputation after every accepted step plus the property test |
| MMC one-directional exchange diverges from the original | Deviation D-7 with an asymmetric one-directional test; the exact per-side rule is documented rather than silently inherited |
| Floating-point drift | Fixed operation order over the deterministic link sort; no FMA/fast-math; cross-platform statistical tests are a release-gate concern |
| Read-only evaluation regresses into a mutating scheme | The allocation proof and the freeze; a context-resident scratch buffer would be a memory-plan change and a stop-and-report trigger |
