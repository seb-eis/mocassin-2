# Internal engineering documentation

This directory holds the repository's internal engineering and process documentation. It is not part of the
published Zensical site; `docs/` is the published, self-contained documentation site.

| Area | Start here |
| --- | --- |
| Specifications — the normative engineering plan and acceptance criteria | [`specifications/README.md`](specifications/README.md) |
| Process — roles, workflow, reviews, gates, security, and records | [`process/README.md`](process/README.md) |
| Architecture decision records | [`adr/README.md`](adr/README.md) |
| Development — architecture, code structure, and testing guides | [`development/index.md`](development/index.md) |
| Learnings — durable lessons and where each rule is enforced | [`learnings.md`](learnings.md) |

Design notes, research notes, and change records are created on demand under this directory (`design/`, `research/`,
and `changes/`); no placeholder files are tracked for them. Review records are retired: no `reviews/` file is
committed, and the working review stays at `.tmp/reviews/<slug>.md`.

Paths in these pages are relative to their own location. Links to the published site use `../../docs/<path>`,
and links to root files use `../../<file>`.
