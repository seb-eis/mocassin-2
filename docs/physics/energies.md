# Energy Contributions

The energy model separates three contributions:

- **pair interactions** sampled from stable–stable and unstable–stable environments;
- **cluster interactions** defined by a centre site and 2–8 surrounding positions;
- **site energies** attached to a reference site and particle.

## Environments and cutoffs

A stable environment defines the sampling radius for all stable sites. Each unstable site may define its own
radius and filters. A pair is included when its minimum-image distance is inside the environment cutoff and
outside every matching filter.

For a pair image at distance \(d\), a filter with range \([s, e]\) removes the interaction when

$$
s - \tau \le d \le e + \tau,
$$

where \(\tau = 10^{-5}\,\text{Å}\). Stable filters apply to both directions; unstable filters apply only from
the environment site to its partner.

## Pair contributions

Pair sampling reduces target images at the reference-site level: space-group-equivalent P1 centre shells and both
stable directions share one reference-site interaction set, while each directed P1 shell keeps its geometry and
`EquivalentImages` multiplicity metadata. Each directed geometry has a stable `GeometryId`; the shared energy-table
identity is the `EnergyId` (the smallest `GeometryId` in the reference-site shell). Stable pair tables are symmetric
under particle exchange `(p,q) ↔ (q,p)`; unstable–stable tables are ordered.

The pair contribution for a sampled pair is the table value for its particle pair. The 0.5 factor and the
total-lattice-energy convention are defined in [Total lattice energy](#total-lattice-energy-solver-runtime)
and implemented by context initialization and the energy engine; the project model
defines the interaction geometry, not the summation convention.

## Cluster contributions

A cluster is an ordered surrounding geometry around one centre. Its raw state count is

$$
N_\text{raw} = N_\text{centre} \prod_{i=1}^{n} N_i,
$$

where \(N_\text{centre}\) is the centre occupation-set size and \(N_i\) are the surrounding set sizes. The
induced permutation group \(P\) reduces equivalent occupation tuples to one energy per orbit. The unique
count is computed with Burnside's lemma rather than by enumerating the full product.

A cluster contributes only at its centre. The same physical geometry viewed from another position is a
different cluster definition.

## Site energies

Site energies are local offsets and the mechanism for fixed migration barriers on unstable sites. Their
values live in the selected parameterization template as sparse `(siteId, particleId)` entries; a missing entry is
zero, an explicit zero is a real entry, and the implicit default build uses all-zero site energies. Each entry
applies to every compiled P1 position owned by its reference site, while the void particle and forbidden
combinations stay zero. There is no model site-energy background or override layer.

## Chirality and shared energy tables

Two directed pair geometries can be chiral partners when the inverse direction remains a distinct orbit from
both directed centres and the relation is reciprocal. If either centre's stabilizer maps the inverse onto the
forward direction, or two forward directions share one inverse orbit, the pair is symmetric and has no chiral
partner. Chirality is decided for the shared reference-site shell: a self-inverse same-site shell is achiral, while
genuine reciprocal chiral partners (for example P1/P4mm distinct-site pairs) keep their `ChiralPartnerGeometryId`
links and share one `EnergyId` and one energy table. Independent `A → B` and `B → A` parameter values are therefore
not representable.

All stable pair tables are symmetric under particle exchange `(p,q) ↔ (q,p)`; the template stores one normalized
value. In a P1 model every directed pair is its own orbit; the shared identity still applies where an inverse
geometry exists. Unstable–stable pairs are asymmetric and ordered, and do not have a chiral partner.

## Total lattice energy (solver runtime)

The solver counts each contribution exactly once:

$$
U = \sum_{\text{stable } e} E_\text{site}(P(e), p(e))
  + \tfrac{1}{2} \sum_{\text{stable } e} E_\text{pair}(e, p(e))
  + \sum_{\text{instances } i} \sum_{\text{cells } c}
      E_\text{cluster}\bigl(i, c, p(c, P(\text{centre}_i))\bigr).
$$

The site background is counted once per environment; a pair is counted from both ends, hence the \(1/2\); a
cluster instance is counted once per supercell cell, at its centre, because the cluster energy is a function of
the full occupation tuple whose slot 0 is the centre particle and the same instance geometry exists in every
cell. The environment energy vector a transition path sums over therefore holds
the site and pair parts only; the cluster part is a separate per-centre term and must be added for every centre
whose code changes.

The pair vector is **owner-major**: a payload pair link is stored on the interaction's centre, the table row is
the centre's particle and the column its partner's particle, so the centre's vector is the sum over the centre's
own links. When a partner changes, the centre's vector is updated with the centre's table and row; a solver must
not apply the changing environment's table to the other side, and must not assume that a reverse link exists.
Context initialization supplies the inverse index that finds the affected centres; the energy engine applies the deltas.

**Cluster images and canonical codes.** The v1 cluster link does not persist a member's cell offset. A
multi-centre cluster table may centre on several P1 positions of its site; context initialization resolves each instance's member
image from the centre's own pair links (the rotated multi-centre image). The soundness argument is the full space
group plus the complete tuple product, not the centre-site stabilizer alone: the cluster reduction enumerates
every allowed occupation tuple and canonicalises it, the applied energy is invariant under the full space group,
so a transported centre's tuple belongs to the same energy orbit; the approved `code_expansions` map resolves the
raw tuple to that orbit's canonical code. The solver never re-derives symmetry. A cross-image member or an
ambiguous image remains a v1 limitation (context OD-1).

The original solver used `0.5 * Σ_stable E[environment]`, where the environment energy already contained the
site background and a cluster term replicated at every member. That halved the site and cluster contributions.
The new solver keeps the documented per-centre convention instead; the deviation is recorded in the context
design (D-3) and covered by a hand-computed test and the parity work. Energies are in kT inside the
solver and converted to eV only at output boundaries; the initial total is computed once at context
initialization and maintained incrementally by the energy engine.

A cluster cell whose centre or member slot is **void** has no canonical occupation row: the `.msl` table
enumerates only the site's allowed non-void particles. Its cluster contribution is zero (the empty cluster), not a
missing-code error. The energy engine must not call the cluster lookup for such a tuple; the context exposes an
absent `cluster_code_id` and a zero energy row for that cell. The multi-centre instance fixture and the
resumed-lattice test cover the rule.

## Transition energies

For a resolved path \(p_0,\ldots,p_{L-1}\) and rule states \(S0,S1,S2\), the solver evaluates

$$
\begin{aligned}
s_0 &= \sum_i E[p_i][S0_i] + \sum_c C[c][S0_c], \\
\mathrm{raw}\,s_1 &= \sum_{i=1}^{L-1} \Bigl( E[p_i][S1_i]
  + \sum_{c\,\text{centred at}\,p_i} C_{S0}[c][S1_i] \Bigr), \\
\mathrm{conf} &= s_2 - s_0, \\
s_1 &= s_0 + \mathrm{raw}\,s_1 + \tfrac12\mathrm{conf}, \\
\mathrm{transport} &= \sum_i \bigl(q(S2_i)-q(S0_i)\bigr)\,
  \mathrm{ToCartesian}(\texttt{node\_displacements}_i), \\
\mathrm{field} &= -\tfrac12\,\texttt{field\_scale}\,
  (\mathrm{transport}\cdot\hat e), \\
b_{01} &= (s_1-s_0)+\mathrm{field}, \qquad
b_{10} &= (s_1-s_2)-\mathrm{field}.
\end{aligned}
$$

`node_displacements` is the selected direction's fractional P1 geometry \(x_i - x_0\), and the rule supplies
the endpoint charge changes \(\Delta q_i\); charge conservation makes the relative-origin sum equal to
\(\sum_i \Delta q_i x_i\). One abstract rule shared by different rotational directions therefore gets a
direction-specific field term for any field axis, and legacy packages without `node_displacements` fail closed
only for nonzero fields. \(E\) is the site+pair owner vector and \(C\) is the separate cluster term at each
path centre. Raw S1 reads \(E\) at the `S1` particle and, at each path node \(i \ge 1\) whose environment
owns a cluster, adds the current cluster term with the `S1` particle in the centre slot; node 0 contributes zero.
This matches the original environment energy vector, where the cluster term was folded in. All internal values
are in \(kT\); a direct model-table read is multiplied by `ev_to_kt` exactly once.

S2 is a read-only direct sum, not a backup/apply/restore. For **every** path node, including an unchanged
spectator receiver, the evaluator walks that node's own forward links. A link whose partner is another path
node contributes the owner's table and owner's row at the final receiver particle. The partner-change test is
only a zero-delta skip; there is no receiver-change filter and no structural-stability filter. Duplicate
periodic images with distinct pair tables all contribute. The jump-status table is not the source for this
sum: it keeps one sorted receiver link per ordered path pair and filters receivers by structural stability.
The original additionally excluded initially-void receivers; context initialization corrected that filter.

Each affected cluster code is built once from the final occupation tuple, with path-node S2 values as slot
overrides, and resolved through the package's `code_expansions` map. A void centre or member contributes the
zero row without a lookup. A non-void tuple absent from a present map, or a non-canonical tuple in a pre-map
package, fails closed. A present v1 `static_correction` also fails closed because its non-null semantics are
undefined; every v1 rule uses the dynamic path.

The acceptance kernel returns \(\exp(-b_{01})\). Libm is the default; the job's `useFastExp` flag opts into
the solver's range-reduced cubic-residual binary-exponent approximation (libm fallback outside `[-700, 700]`).
That kernel is deliberately not the original `FastExp32RmsError`, so `useFastExp` jobs are not numerically
identical to the original approximation.

## State application and the incremental lattice energy

When a caller accepts a transition, `apply_state_change` commits the rule's final (\(S2\)) occupation at the
resolved path. The write order is fixed: affected cluster tuples are resolved before the first mutation;
particles and derived flags follow; the mobile tracker ids follow the rule's compiled
`mobile_tracker_order` state-flow identity permutation (a spectator whose particle value is unchanged still
transfers identity when the state-flow pairing maps it onward; a non-void destination keeps the assigned identity
even when its branch is classified immobile, as in a stable void-donor reverse rule, while a void destination has
none); each changed environment leaves its old
selection pool and joins its new one; every owner in the inverse link index receives the owner-major pair delta
for all particles; and each affected cluster is rebuilt once from the final state. The affected cluster set is
the union of the member-side `ClusterAssoc` route and the centre-side
`centres(position(V)) × cell(V)` route, so a centre-only change cannot leave a stale row. Counters, tracker
values, and time are not touched.

The lattice energy is updated on the fly from the exact decomposition:

$$
\Delta U = \sum_V (\sigma'_V s'_V - \sigma_V s_V)
 + \tfrac12\Bigl[\sum_V (\sigma'_V p'_V - \sigma_V p_V)
 + \sum_{V}\ \sum_{\substack{O \in \mathrm{incoming}(V)\\ O\ \text{unchanged}}}
   \sigma_O\,\delta_{(O,V)}\Bigr]
 + \sum_{(i,c)} (C'_{i,c} - C_{i,c}),
$$

where \(s\) is the site background, \(p\) the pair part of the environment vector, \(C\) the per-centre
cluster row, and \(\sigma\) the `STABLE` flag. The 0.5 pair factor appears exactly once; an unchanged unstable
owner contributes no pair row even though its vector entry is updated. A changed environment's after-value is
read after the owner pass, so the intra-path deltas are already included. The cluster rows \(C\) are read
immediately before they are overwritten. In debug builds the stored total is checked against the independent
full recomputation after every accepted step.

## MMC exchange

For two environments \(a,b\) with particles \(p_a,p_b\) proposed to become \(p'_a,p'_b\), the exchange energies
are

$$
s_0 = E[a][p_a] + E[b][p_b] + \sum_{\text{instances centred at }a\text{ or }b} C[\text{current}],
$$

$$
s_2 = E[a][p'_a] + \Delta_a + E[b][p'_b] + \Delta_b
     + \sum_{\text{instances centred at }a\text{ or }b} C[\text{S2-override-resolved}],
$$

with \(\Delta_a\) the sum of pair deltas at \(a\)'s own links whose resolved partner is \(b\) (row \(p'_a\),
columns \(p_b,p'_b\)), and \(\Delta_b\) symmetrically. A side with no link in that direction contributes zero;
no reverse link is synthesised (deviation D-7). Cluster overrides are the two new particles at their slots in
each affected instance. \(a = b\) is a no-op with \(s_0 = s_2\). `apply_exchange` commits through the same
fixed sequence as `apply_state_change` for the two changed environments; MMC has no selection pools or
mobile-position inverse mapping, so those steps are skipped.

## Units

Model and parameter tables use electronvolts (eV). The solver computes \(kT_eV = k_B T\) once per job and
stores vectors, cluster rows, field scale, and lattice totals in \(kT\). Direct pair/cluster table reads are
scaled by `ev_to_kt` at the read; eV appears only at output boundaries. Transport output uses SI units.

## Performance and allocation

The engine is zero-sized and adds no context arrays or `MemoryPlan` entries. Evaluation and commit allocate
nothing after construction: `tests/allocation.rs` proves this on the populated fixtures for
`transition_energies`, `exchange_energies`, `apply_state_change`, and `apply_exchange`, and confirms the memory
plan is unchanged by a commit. The `energy` Criterion bench records medians of 0.813 µs on the 2×2×2 populated
fixture and 1.320 µs on the 10×10×10 clone; the 10 % regression rule applies within the recorded runner class
only. See `tests/reference/bench/step-15-energy.json` and the `rustEnergy` entry of `baselines.json`.
