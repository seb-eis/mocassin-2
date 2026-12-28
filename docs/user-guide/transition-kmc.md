# KMC transitions

KMC transitions bind a kinetic-compatible chain to an ordered reference path. Open **KMC transitions** from the
**Transitions** explorer root.

## Table

The table shows the transition name, chain, path length, advisory expanded-path count, stability summary, and
reverse-link count. The expanded count is advisory; the real compiler preview is authoritative.

## Chain and reverse

The chain picker offers kinetic-compatible chains: not `Metropolis2` and not a two-position `Custom`. An
incompatible stored value is marked and blocked with `TRN023`.

The reverse picker is optional and same-kind. A complex pattern without an explicit reverse warns `TRN018`; a
self, missing, or asymmetric link is `TRN027`. **Clear** removes the reverse. A loaded invalid or self value is
preserved as a marked option so the diagnostic is visible rather than silently cleared.

## Reference path

Each point row shows its index, three expression-capable fractional fields (`+ - * / ^`, parentheses, `pi`, `e`,
`sqrt`, `ln`, `exp`, `abs`), and the resolved stability/site information directly to the fields' right. The vector
fields use about 80 % of the row body; the stability glyph and word plus owning site share the same vertical band.
Enter coordinates directly in the fields; there is no site-picker or auto-fill action.

The path action row sits directly under the list: **Add**, **Insert**, **Remove**, **Derive**, and **Refresh**.

- **Add**, **Insert**, and **Remove** change the ordered list; **Insert** places a point before the selection.
- **Derive** changes the point count to the selected chain's position count. New points start at zero; use the
  expression fields to provide geometry.
- **Refresh** refreshes the path preview immediately.
- The path length must equal the chain position count (`TRN010`).

## Stability and embedded preview

Every point shows a stability glyph, the word `stable` or `unstable`, and its resolved owning reference site. The
glyph and word are both text; colour is never the only cue. The embedded viewer shows the resolved canonical path
with 3D orientation presets and falls back to the shared software 2D projection when needed. Clicking a path
segment selects the associated local path row; the path rows and summaries remain the text alternatives.

Stability and the expanded count come from the shared resolver and `TransitionPreviewService`; the editor does not
re-derive symmetry.

## Validation and gate

- `TRN010`–`TRN014`, `TRN020`, and `TRN028` are path-validator diagnostics shown in the path section.
- `TRN018` and `TRN027` own the reverse section.
- `TRN022` and `TRN026` concern the chain/custom unstable position and are shown with the path section.
- Editor-owned field checks mark the exact point field; validator messages name the point index.

Apply runs `TransitionPathValidator.Validate(candidate.Model)` synchronously before commit. A candidate with an
error changes nothing; Core validation still runs through `ProjectEditor`. Each Apply is one typed operation and one
undo entry.

## Summary and compiler preview

The detail hosts the shared transition summary and the real-compiler preview panel. See
[Summary and compiler preview](transition-preview.md) for the counts, stale/cache rules, `CMP009`, and the
no-simulation case.
