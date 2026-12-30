# Author the ceria KMC migration in the GUI

This tutorial authors the oxygen KMC migration on top of the particle/structure half from
[Author the ceria model in the GUI](ceria-model.md). It starts from `samples/ceria/ceria.mocprj`, which has no
transitions, and produces the transition content of `samples/transitions/ceria-kmc.mocprj`. The final undo returns
the project to its starting state.

## 1. Open the transition-free project

Open `samples/ceria/ceria.mocprj` and expand **Transitions** in the explorer. Every transition document is empty.
The particles `Ce4+`, `O2-`, and `Vacancy` and the sites `Ce`, `O`, and `O transition` already exist.

## 2. State changes

Open **Transitions → State changes** and add:

| Name | Donor | Acceptor |
| --- | --- | --- |
| `O -> vacancy` | `O2-` | `Vacancy` |
| `O -> void` | `O2-` | the implicit void `∅` |

The first is the stable vacancy exchange; as an interchangeable pair it also supplies the reverse direction, so a
single member is enough. The second is the unstable `[donor, void]` pair used at the transition position.

## 3. Groups

Open **Transitions → State-change groups**:

1. Press **Add** and rename the new group to `O vacancy`; its default member is `O -> vacancy`.
2. Press **Add** again and rename the new group to `O unstable`; add `O -> void` and remove the default
   `O -> vacancy` member.

Keep the member order; groups are ordered role sets.

## 4. Chain

Open **Transitions → Transition chains** and press **Add**. Rename the chain to `3-site migration` and choose the
`Migration3` pattern.

1. The confirmation should say three positions, linkers `D, D`, and automatic inverse **yes**.
2. Set the three position cards to `O vacancy`, `O unstable`, `O vacancy`.
3. Keep both linkers `Dynamic`. Built-in order is fixed; only `Custom` allows reordering.
4. Apply. The automatic inverse is derived from `Migration3`, not a toggle.

The chain now has one derived automatic inverse and no matrix until a KMC transition is bound.

## 5. KMC transition and path

Open **Transitions → KMC transitions** and press **Add**. Rename it to `O migration`, keep `3-site migration` as the
chain, and leave the reverse link empty.

Add three path points with these fractional coordinates:

| Point | a | b | c |
| --- | ---: | ---: | ---: |
| 1 | `0.25` | `0.25` | `0.25` |
| 2 | `0` | `0.25` | `0.25` |
| 3 | `0.25` | `0.25` | `0.75` |

The fields accept expressions. Enter the three coordinates for each point directly in its `a`, `b`, and `c`
fields; there is no separate site picker or auto-fill step. The vector fields occupy most of each point row, with
the resolved stability glyph/word and owning site shown directly to their right. The sample stores neighbouring
periodic images, so point 2 uses `0` for `a` and point 3 uses `0.75` for `c`; point 3 must not stay identical to
point 1, which is `TRN014`.

The points must resolve to stable, unstable, stable; the stability column shows a glyph, the word, and the owning
site. A ring, a repeated encoding, consecutive unstable positions, an unstable endpoint, or a wrong length blocks
Apply with `TRN010`–`TRN014`, `TRN020`, or `TRN028`.

Check the summary: three positions, **96 expanded paths**, **384 expected rules before conservation filtering**,
and automatic inverse **yes**. The 96 is the sample's symmetry-expanded count, not one path; each path has two
interchangeable directions at each stable endpoint, giving four combinations per path before conservation
filtering. Apply.

## 6. Compare and undo

Save the project and compare it with `samples/transitions/ceria-kmc.mocprj` by name and value. The particle,
structure, and transition sections match; generated IDs may differ. Use **Undo** repeatedly (or `Ctrl+Z`) to remove
the KMC transition, chain, groups, and state changes. The project returns to the transition-free starting point.

## 7. Real compiler preview

The transitions-only sample has no simulations, so the compiler preview explains that no simulation references a
transition and produces no rules. To exercise the real compile, open or copy
`samples/simulations/ceria-kmc.mocprj`, select **KMC transitions → O migration**, and press **Run preview** in the
summary panel. That simulations sample uses a different reference path: its summary is one expanded path and four
expected rules before conservation filtering. The compiler returns one KMC collection with two abstract rules and
two materialized directions (one forward orientation and one automatic-inverse orientation); the interchangeable
stable pair does not duplicate rules into `CMP004`. The unreferenced Metropolis transition in that sample is
reported with `CMP009`; the project-wide mass, charge, and invalid-state counters are labelled as project-wide.

## 8. Optional MMC check

The same transition model can carry a Metropolis exchange. Open `samples/transitions/ceria-mmc.mocprj`, select
**MMC transitions → O/V exchange**, and confirm that site A and site B are the same `O` site. A same-site exchange
is accepted without a warning or notice; an incompatible chain or an unstable site is `TRN015`/`TRN016`. Run the
real compiler preview from `samples/simulations/ceria-mmc.mocprj` to see its collection and rules.
