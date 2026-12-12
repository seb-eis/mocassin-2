# Test-driven development

This page is the normative home for the red-green loop and the test-quality rules. Test layers, doubles policy,
fixtures, and the definition of done are part of this page.

TDD is a default for feature work and bug fixes, not a ritual for generated files, documentation, or mechanical
renames.

## 1. Agree the seams first

A **seam** is the public boundary where you observe behaviour without reaching inside. Tests live at seams.

Before writing tests, write down:

- the public interface under test;
- which seams will be tested;
- what each seam catches and what it misses.

Confirm the seams with the owner or the design record. In OpenCode, use the `question`/ask tool when the owner is
available and the seams are not already settled. Do not write a test at an unconfirmed seam. Prefer an existing high
seam over a new one; one good seam is usually better than five shallow ones.

When the interface shape is unclear, use [`codebase-design.md`](codebase-design.md) before choosing a seam.

## 2. The loop

1. **Red.** Write one failing test for one behaviour. Run it and see it fail for the expected reason.
2. **Green.** Write only enough code to pass that test.
3. **Repeat.** Take the next vertical slice: one test, one implementation.
4. **Refactor after the loop.** Improve names and structure once the behaviour is covered. Refactoring is not a
   reason to skip the failing test.

Do not write all the tests first and then all the implementation. That is horizontal slicing: it tests imagined
behaviour, locks in a structure before you understand it, and produces tests that are insensitive to real change.

Run only the focused test for the slice ([`gates.md`](gates.md#focused-verification)); the full `all` gate is a
freeze step, not the red/green loop.

## 3. What makes a good test

- It describes behaviour a caller or user cares about.
- It uses the public interface, not private methods or internal collaborators.
- It survives a refactor that does not change behaviour.
- Its expected value comes from an independent source: a known-good literal, a worked example, or the spec.
- It is deterministic, fast, and readable.

## 4. Anti-patterns

- **Implementation-coupled:** mocks internal collaborators, asserts private calls, or verifies through a side
  channel instead of the interface. The test breaks on a refactor that preserves behaviour.
- **Tautological:** the expected value is recomputed the same way as the implementation, so the test passes by
  construction. Use an independent literal or oracle.
- **Horizontal slicing:** all tests first, then all code.
- **Coverage theatre:** adding call-count or trivial tests to raise a percentage.
- **Unconfirmed seams:** testing a boundary nobody agreed on.
- **No regression test:** fixing a bug without a test that fails before the fix, unless the absence of a correct
  seam is recorded as a finding.

## 5. Bug fixes

For a bug, first build a red-capable reproduction using
[`diagnosing-bugs.md`](diagnosing-bugs.md). If a correct seam exists, turn the minimised reproduction into a
failing regression test before the fix. If no correct seam exists, record that as a finding and explain what was
tested instead.

## 6. Small-project budget

- Test the critical paths and the complex logic, not every getter.
- One strong acceptance test is worth more than many private-helper tests.
- If the loop feels heavy for a one-line mechanical change, record why the change is exempt; do not silently skip
  the regression test for a real bug.
