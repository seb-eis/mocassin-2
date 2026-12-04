# Research notes

This page is the normative home for delegated reading and fact-finding. Research answers a question from
**primary sources** and leaves a cited note the next context can reuse.

Use it for external API behaviour, library facts, standards, protocol details, licence questions, and prior art.
Do not use it to restate the repository; read the repository directly.

## 1. Rules

- **Primary sources first.** Official documentation, specifications, source code, first-party APIs, release notes,
  and standards. A secondary blog post may point to the source, but it is not the source. In OpenCode, use the web
  search and fetch tools, then read the source's relevant section rather than a search snippet.
- **Cite every non-obvious claim** with a URL, document title, version, and the section or line that supports it.
- **Separate fact from interpretation.** State what the source says, then what you conclude.
- **Record uncertainty.** If sources disagree or the version is unclear, say so instead of choosing silently.
- **Protect secrets.** Redact credentials, tokens, private URLs, and personal data.
- **Keep it bounded.** Answer the question asked; do not turn research into a broad web crawl.
- **Use the repository's convention.** Save the note under `dev/docs/research/<slug>.md` and link it from the design
  note, ADR, or merge message that used it.

The lead or builder may request research. A fresh context is useful for a large reading task but is not required for
a small lookup. The result is durable evidence, not a chat summary. The note is written by the builder; the reviewer
cites sources in its assigned record and asks the lead for a research note rather than writing outside its record.

## 2. Output

Create `dev/docs/research/<slug>.md`. It must contain:

- the question;
- the answer, with confidence;
- the sources and what each supports;
- what was not checked;
- the effect on the change or decision.

Link the note from the design note, ADR, or merge message that used it.

## 3. Anti-patterns

- answering from memory without a source;
- treating a search-result summary as a primary source;
- copying long passages instead of extracting the claim and the citation;
- mixing opinion into the factual section;
- saving the note outside the repository so the next context cannot find it;
- researching a question that the repository already answers.
