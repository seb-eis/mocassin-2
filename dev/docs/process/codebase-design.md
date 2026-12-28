# Codebase design

This page is the normative vocabulary for designing modules. It is paired with
[`tdd.md`](tdd.md), which decides how behaviour is tested.

The goal is **deep modules**: a lot of behaviour behind a small interface at a clean seam, testable through that
interface.

## 1. Vocabulary

Use these terms consistently. Do not substitute "component", "service", "API", or "boundary" for them.

| Term | Meaning |
| --- | --- |
| **Module** | Anything with an interface and an implementation: a function, class, package, or slice. |
| **Interface** | Everything a caller must know to use the module correctly: signature, invariants, ordering, error modes, configuration, and performance characteristics. |
| **Implementation** | The code inside the module. |
| **Depth** | Leverage at the interface: how much behaviour a caller or test can exercise per unit of interface learned. |
| **Seam** | The location where behaviour can be changed without editing in place; where the interface lives. |
| **Adapter** | A concrete implementation that satisfies an interface at a seam. |
| **Leverage** | What callers gain from depth: more capability per unit of interface. |
| **Locality** | What maintainers gain: change, bugs, and verification concentrate in one place. |

A module is **deep** when a small interface hides substantial behaviour. It is **shallow** when the interface is
nearly as complex as the implementation.

## 2. Principles

1. **Depth is a property of the interface, not the implementation.** A deep module may use small internal pieces;
   they are not part of its interface.
2. **Apply the deletion test.** If deleting the module makes complexity vanish, it was a pass-through. If complexity
   reappears at many callers, it was earning its place.
3. **The interface is the test surface.** Callers and tests cross the same seam. Tests that reach past it usually
   mean the module is the wrong shape.
4. **One adapter is a hypothetical seam; two adapters make it real.** Do not add a port unless production and test
   (or two real implementations) actually need it.
5. **Accept dependencies, do not create them.** Inject a boundary dependency instead of constructing it inside.
6. **Return results, do not mutate hidden state.** Prefer a result the caller can observe and test.
7. **Keep the surface small.** Fewer methods and simpler parameters mean less to learn and fewer tests.

## 3. Design questions

Before freezing a design or a structural refactor, answer:

- What is the module, and what sits behind its interface?
- Which behaviour should callers not need to know?
- Where is the seam, and is it at the highest useful point?
- Which dependency category is this: in-process, locally substitutable, remote but owned, or true external?
- What test crosses the interface and proves the behaviour?
- Would deleting the module concentrate complexity or merely move it?
- Is this a real seam, or a speculative abstraction?

For a smaller change, use the first four questions only.

When a design spans multiple independently testable layers, draw the shard boundaries at seams first: each shard
should leave a usable interface on `main` for the next one. The required triggers and process are in
[`workflow.md`](workflow.md) §3.

## 4. Interface alternatives

When the interface shape matters, sketch **two or three radically different interfaces** before choosing:

- one minimising the interface;
- one maximising flexibility;
- one optimising for the most common caller.

Compare them by depth, locality, and seam placement. A small project can do this on paper; parallel sub-agents are
not required. In OpenCode, present the alternatives with the `question`/ask tool when the owner should choose.

## 5. Relationship to tests

Test at the seam, not against internal helpers. If a test needs to know implementation details, either the test is
too deep or the module is too shallow. See [`tdd.md`](tdd.md) for the loop and test-quality rules.

## 6. Anti-patterns

- a large interface over a thin pass-through;
- extracting a seam with only one possible adapter;
- exposing internal seams through the public interface so tests can reach them;
- a "utility" module that hides several unrelated concepts;
- testing private helpers instead of the module's public behaviour;
- deepening a module that the project is about to delete.
