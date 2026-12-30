# Transition summary and compiler preview

The KMC and MMC documents share a summary card and an explicit real-compiler preview. The chain document keeps its
matrix panel instead of the compiler panel.

## Summary

The summary shows:

- the chain name and pattern, and its position count;
- `TransitionPreview.ExpandedPaths.Length` (advisory);
- `ExpectedRuleCount`, labelled **before conservation filtering**;
- the automatic inverse derived from the pattern;
- the explicit reverse-link state;
- the transition-filtered validation state.

The requested preview counts are `(1,1,1)`. The panel never presents them as a supercell claim. It also does not
claim mass or charge conservation from matrices; the compiler's project-wide counters are authoritative.

## Running the preview

**Run preview** validates the whole project with `ProjectValidationService.Validate` first. If validation reports
an error, it returns those diagnostics without invoking the compiler. Otherwise it compiles the whole project once
with the real compiler and filters the returned collections and rules by the selected transition reference.

The run is off the UI thread, shows progress, and has a named **Cancel** action. A failure shows compiler
diagnostics with code, message, and model path and does not change the project. The preview is advisory; the
build remains authoritative.

The panel shows collection kind, direction and rule counts, decoded abstract S0/S1/S2 rule triplets (void as `∅`),
rule id, and inverse provenance. Movement and charge-transport geometry are direction-owned; the preview notes
that field evaluation combines a direction's node displacements with the rule's endpoint charges rather than
storing a field vector on the rule.

## Cache and stale state

One preview is cached per immutable project snapshot, so changing the selected transition on the same snapshot does
not recompile. An edit, undo, redo, or document replacement marks the cache stale and the panel says so. Saving the
same snapshot does not invalidate it.

## Unused transitions and no simulations

- When the compiler emits `CMP009` for the selected transition, the panel explains that no simulation references
  it.
- When the project has no simulations at all, the compiler short-circuits before the unused-transition warnings and
  emits no `CMP009`. The panel says: “No simulation references any transition; the compiler produced no rules.” It
  does not claim a `CMP009`.
- If the project has simulations but the selected transition produced no collection, the panel says so and shows
  the available compiler diagnostics.

The panel labels the mass, charge, and invalid-state rejection counters **project-wide**; they cover every compiled
collection, not only the selected transition.

## Relationship to the matrix preview

The matrix preview is a per-position effective donor/acceptor view from `TransitionPreviewService`; stable
interchangeable pairs show both directions, while unstable `[donor, void]` positions show only their single
entry. The compiler preview is the compiled collection/rule view. They use the same transition model but answer
different questions. Neither display is a substitute for the final build.
