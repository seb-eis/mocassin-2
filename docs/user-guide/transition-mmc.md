# MMC transitions

MMC transitions exchange two stable reference sites through a Metropolis-compatible chain. Open **MMC transitions**
from the **Transitions** explorer root.

## Table

The table shows the transition name, chain, site A, site B, and reverse-link count.

## Chain and sites

The chain must be `Metropolis2` or a two-position `Custom`; any other chain is `TRN015`. Site A and site B must be
existing stable reference sites; an unknown or unstable site is `TRN016`.

A same-site exchange (`Site A == Site B`) is a legal intra-sublattice exchange. It is accepted without a notice, warning, or error.

## Reverse

The reverse picker is optional and same-kind. A complex two-position `Custom` chain without an explicit reverse
warns `TRN018`. A self, missing, or asymmetric link is `TRN027`; **Clear** removes the link. Loaded invalid values
remain visible as marked options.

## Exchange matrix

The exchange panel renders the shared `TransitionPreview` output with the read-only matrix control. Rows are
the effective directed pair starts, columns are the pair ends; both axes follow `ParticleOrder` with void last,
and every value and label comes from the preview. An unavailable preview shows the explanation, not zeros.

## Validation and gate

`TRN012` blocks a Metropolis chain position that uses an unstable-role group. Editor-owned chain/site/reverse checks
mark their own controls. Apply runs the synchronous `TransitionPathValidator` gate before commit; a candidate with
an error changes nothing. Each Apply is one typed operation and one undo entry.

## Summary and compiler preview

The detail hosts the shared transition summary and the real-compiler preview panel. See
[Summary and compiler preview](transition-preview.md).
