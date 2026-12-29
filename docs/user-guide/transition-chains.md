# Transition chains

A transition chain is the reusable ordered mechanism behind a KMC or MMC transition. Open it from the
**Transitions** explorer root as **Transition chains**.

## Table

The table shows the chain name, pattern, position count, linker sequence, stored automatic-inverse value, and
validation severity. Select a row to open the chain detail. **Add** creates a minimal `Metropolis2` chain when at
least two state-change groups exist; **Duplicate** copies the structure with a unique name and no dependents;
**Delete** is blocked while a KMC or MMC transition references the chain.

## Pattern and confirmation

Choose one of the patterns:

| Pattern | Positions | Linkers | Automatic inverse |
| --- | ---: | --- | --- |
| `Metropolis2` | 2 | `D` | Yes |
| `Migration3` | 3 | `D,D` | Yes |
| `Interstitialcy5` | 5 | `D,D,D,D` | No |
| `Interstitialcy7` | 7 | `D,D,D,D,D,D` | No |
| `Vehicle5` | 5 | `D,S,S,D` | No |
| `Vehicle6` | 6 | `D,D,S,D,D` | No |
| `Custom` | 2–8 | all-`D`, or `D+ S+ D+` | No |

The confirmation below the picker states the required position count, linker sequence, and derived
automatic-inverse value. Changing the pattern never pads or drops position cards. If the new pattern needs a
different count, Apply remains disabled until the cards match; add or remove cards explicitly.

## Position cards and linkers

Each position card has a group reference picker and a derived role: `start`, `end`, `spectator` (interior stable),
`unstable` (from the built-in stability sequence), or `custom position`. The role is not editable. Built-in
positions are fixed in order; only `Custom` cards can be reordered.

The linkers between cards are `Dynamic` (state exchange) or `Static` (geometric offset only). Built-in patterns
fix the sequence; `Custom` lets you edit it. The custom grammar accepts all-dynamic `D{2,7}` or a dynamic prefix,
a static run, and a dynamic suffix; the single `D S D` middle is rejected with `TRN009`.

## Automatic inverse

`GeneratesReverse` is derived, never a toggle. It is true exactly for `Metropolis2` and `Migration3` and false for
every other pattern. A loaded project whose stored value disagrees shows `TRN024` and offers **Set derived value**;
the repair is one update and one undo entry and is never applied silently on load.

## Validation

The editor checks the owning section for:

- `TRN017` — empty or duplicate chain name;
- `TRN007` — card/linker count mismatch;
- `TRN008` — wrong position count for the pattern;
- `TRN009` — invalid linker sequence;
- `TRN021` — unknown group reference;
- `TRN024` — stored automatic-inverse mismatch.

The Core validator still owns the final structural decision. Each Apply is one typed `ProjectEditor` operation and
one undo entry.

## Occupation-matrix preview

A chain bound to at least one KMC or MMC transition shows the shared read-only matrix panel. When several
transitions bind, a picker selects one. The panel calls the shared `TransitionPreviewService` and renders one dense
effective donor/acceptor matrix per chain position with `ParticleOrder` on both axes; void is last and stable
interchangeable pairs show both directions. The values are never recomputed or re-sorted by the editor. With no bound transition, the panel explains that a KMC or MMC transition is
needed and shows the group-role skeleton.

See [Transition chains in the model reference](../reference/transitions.md) for the JSON shape and canonical
ordering.
