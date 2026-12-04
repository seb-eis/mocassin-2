# Discovery and grilling

This page is the normative home for turning an ambiguous request into decisions the owner can approve. It is a
lightweight adaptation of a structured interview, sized for a small project.

Discovery is not design and not implementation. Its output is a set of settled decisions, recorded in the design
note, an ADR, or the merge message, plus the questions that remain open.

## 1. When to run it

Run a discovery round before the design is frozen when any of these is true:

- the request has more than one reasonable interpretation;
- a public contract, format, dependency, or user-visible behaviour is affected;
- two or more plausible designs exist;
- the owner has not stated the non-goals or the acceptance evidence;
- the agent would need to guess at an unstated priority or constraint.

For a small, unambiguous change, skip the round and record why in the merge message or design note. Do not turn
discovery into a gate for typos or mechanical work.

The lead runs the round with the owner. The builder records the resolved decisions in the design note, an ADR, or the
merge message. A role agent that needs a fact from the repository finds it itself; it does not ask the owner for
something the repository or tools can answer.

## 2. Work the decision tree

Treat the request as a tree of decisions. A decision belongs to the **frontier** when every decision it depends on
is already settled.

For each round:

1. ask the whole current frontier together;
2. number each question and give your recommended answer;
3. word each question so a simple "yes" accepts the recommendation;
4. wait for the owner's answers before asking the next round;
5. recompute the frontier from those answers.

In OpenCode, prefer the `question`/ask tool for the round. Ask every current frontier question in one call, put the
recommended option first, mark it "(Recommended)", and let the owner type a different answer. Use numbered text
questions only when the tool is unavailable or the question needs a long free-form explanation.

Questions whose answers depend on another open question belong in a later round. Do not ask the owner to resolve a
fact the agent can look up.

## 3. Small-project budget

- One round of roughly five to eight questions is usually enough.
- Run a second round only when the first answers genuinely unblock new decisions.
- Stop when the frontier is empty, or when the remaining uncertainty is recorded as an open decision with an owner.
- Do not use a long interview to avoid making a design decision.

The goal is shared understanding, not an exhaustive questionnaire.

## 4. Output

Record durable results, not a transcript:

- settled scope, non-goals, and acceptance evidence in the design note or the merge message;
- resolved domain terms in [`GLOSSARY.md`](../../../GLOSSARY.md), following
  [`domain-language.md`](domain-language.md);
- irreversible or surprising decisions as an ADR;
- unresolved questions in the merge message's free text until they are settled or recorded as an ADR.

The builder owns the design records. The lead may conduct the interview but does not write the design or approve it.

## 5. Anti-patterns

- asking twenty questions in one round, including ones that depend on unanswered questions;
- asking the owner for facts the agent can find in the repository;
- asking a vague question with no recommended answer;
- treating "the owner said yes" as a substitute for a testable acceptance criterion;
- recording every answer in chat instead of the durable records;
- running discovery after the design is frozen to justify a decision already made.
