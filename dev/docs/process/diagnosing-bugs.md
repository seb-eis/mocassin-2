# Diagnosing bugs

This page is the normative discipline for hard bugs and performance regressions. The goal is a tight feedback loop
before a theory, then a minimal fix with a regression test.

Read [`GLOSSARY.md`](../../../GLOSSARY.md) and the relevant ADRs before exploring so names and constraints are clear.
Redact secrets from every command, log, trace, and artifact before showing it.

## 1. Build a red-capable loop

The first job is a signal that goes **red on this bug** and green when it is fixed. Without it, reading code and
guessing is the failure mode this page prevents.

Ways to build one, in rough order:

1. a failing test at a seam that reaches the bug;
2. a curl or HTTP script against a running dev server;
3. a CLI invocation with a fixture input;
4. a headless browser script for a UI bug;
5. replaying a captured request, payload, trace, or event log;
6. a throwaway harness that exercises only the bug path;
7. a property or fuzz loop for intermittent wrong output;
8. a bisection harness over commits or data versions;
9. a differential loop comparing old and new versions.

A human-in-the-loop script is the last resort; keep it structured and feed the captured output back to the agent.

### Tighten the loop

- Make it faster: cache setup, narrow the scope.
- Make the signal sharper: assert the user's exact symptom, not "did not crash".
- Make it deterministic: pin time, seed randomness, isolate the filesystem and network.

For an intermittent bug, raise the reproduction rate until it is debuggable rather than demanding a perfect repro.

### If no loop can be built

Stop and say so. List what you tried and ask for access to the reproducing environment, a redacted artifact, or
permission for temporary instrumentation. Do not proceed to hypotheses without a loop.

## 2. Reproduce and minimise

Run the loop and confirm it produces the symptom the user described, not a nearby failure. Capture the exact error,
wrong output, or timing.

Then shrink the scenario one element at a time, re-running the loop after every cut. Keep only what is load-bearing
for the failure. The minimal repro narrows the hypothesis space and becomes the regression test.

## 3. Rank hypotheses

Write **three to five falsifiable hypotheses** before testing any of them. For each, state:

> If <cause> is true, then <change> will make the bug disappear or get worse.

A hypothesis without a prediction is a vibe; discard or sharpen it. Show the ranked list to the owner when they are
available. In OpenCode, the `question`/ask tool is a good way to present the ranking and ask for domain knowledge;
do not block if the owner is away. Their domain knowledge can re-rank it quickly.

## 4. Instrument one variable at a time

Each probe must map to a prediction. Prefer a debugger or REPL over logs. Use targeted logs at the boundaries that
distinguish hypotheses, not "log everything and grep".

Tag temporary debug output with a unique prefix such as `[DEBUG-a4f2]` so cleanup is one search. For a performance
regression, establish a baseline measurement first, then bisect or profile; do not start with logs.

## 5. Fix and lock it down

- If a correct seam exists, turn the minimal repro into a failing regression test before the fix.
- Watch it fail, apply the fix, and watch it pass.
- Re-run the original, unminimised loop.
- If no correct seam exists, record that as a finding: the architecture is preventing the bug from being locked
  down.

## 6. Clean up

Before declaring done:

- [ ] The original reproduction no longer fails.
- [ ] The regression test passes, or the missing seam is recorded.
- [ ] All temporary instrumentation is removed.
- [ ] Throwaway probes are deleted or clearly marked outside `main`.
- [ ] The correct hypothesis is stated in the commit message.

## 7. Anti-patterns

- reading code to form a theory before a red-capable loop exists;
- "I think I know" without a prediction or a probe;
- changing several variables at once;
- leaving tagged debug logs in the code;
- fixing the nearby failure instead of the user's symptom;
- closing a bug without a regression test or a recorded reason it cannot have one.
