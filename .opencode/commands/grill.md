---
description: Grill an ambiguous request with the owner before design
agent: lead
---

Read `dev/docs/process/discovery.md`.

Run one discovery round for `$1`. If the argument is empty, use the request in the current conversation. Ask only
the current frontier, number the questions, give a recommended answer for each, and wait for my answers before the
next round.

In OpenCode, use the `question`/ask tool for the round. Put the recommended option first and mark it
"(Recommended)"; allow me to type a different answer. Use numbered text only if the tool is unavailable or the
question needs a long free-form explanation.

Find facts yourself; ask me only for decisions or facts I uniquely hold. Do not design, implement, or write the
design records yourself.

After the round, hand the settled decisions to the builder to record in the merge message, `GLOSSARY.md`, or an ADR.
