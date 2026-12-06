# SPDX-License-Identifier: MIT
"""Check the workflow's merge grammar and history rules against git.

The normative rules live in ``dev/docs/process/workflow.md``,
``dev/docs/process/reviews.md`` and ``dev/docs/process/gates.md``.  This module makes
the machine-checkable part executable:

1. Every first-parent commit on ``main`` is a two-parent merge or a strict
   ``git revert -m 1`` of a merge.  A merge's first parent is the previous
   first-parent commit and its tree equals its second parent's tree.
2. Every merge message uses the grammar ``change(<slug>): <summary>`` with the
   ``Scope``, ``Verified``, optional ``Reviewed``, ``Approved-by`` and
   ``Extras`` trailers.  ``Reviewed`` is required for a non-docs-only merge and
   forbidden for a docs-only merge.
3. ``Extras`` names only the canonical values ``design-review`` and
   ``platform-ci``, in order, without duplicates.  The retired
   ``persisted-review`` and ``second-reviewer`` values fail every new message
   and branch.
4. A docs-only merge carries ``Extras: none``, no ``Reviewed`` and touches no
   ``dev/docs/reviews/``, ``dev/docs/design/`` or ``dev/docs/changes/`` path.
   The always-code set includes ``AGENTS.md``, ``GLOSSARY.md``, ``SECURITY.md``,
   ``dev/docs/specifications/``, ``dev/docs/process/``, ``dev/docs/adr/``,
   ``dev/docs/learnings.md``, ``contracts/`` and ``.opencode/``.
5. Persisted reviews are retired, so no new merge adds or edits a
   ``dev/docs/reviews/`` path and no non-legacy merged tree contains one.  The
   only deletion allowed is the one-time removal of
   ``dev/docs/reviews/16-kmc-engine.md`` by the retirement change that adds ADR
   0017.  A historical merge that does not contain the retirement commit keeps
   the legacy persisted-record grammar and may retain the inherited record, so
   old history keeps its original meaning in ``--range`` mode.
6. ``--branch [--message <file>]`` checks a change branch before merge against
   the exact current ``main`` tip.  The range mode is the after-the-fact
   backstop.

The checker reads git objects, paths and the merge message.  Reviewer freshness,
owner identity, gate execution, the scope sentence, platform CI and branch or
tag protection stay procedural.
"""

from __future__ import annotations

import argparse
import datetime
import re
import subprocess
import sys
from pathlib import Path

RECORD_PREFIX = "dev/docs/reviews/"
DESIGN_PREFIX = "dev/docs/design/"
CHANGE_PREFIX = "dev/docs/changes/"
LEGACY_RECORD_PREFIXES = (
    "docs/reviews/",
    "docs/design/",
    "docs/changes/",
    "docs/research/",
)
ALWAYS_CODE_EXACT = {
    "AGENTS.md",
    "GLOSSARY.md",
    "SECURITY.md",
    "dev/docs/learnings.md",
}
ALWAYS_CODE_PREFIXES = (
    "dev/docs/specifications/",
    "dev/docs/process/",
    "dev/docs/adr/",
    "contracts/",
    ".opencode/",
)
RETAINED_EXACT = {"GLOSSARY.md", "dev/docs/learnings.md"}
RETAINED_PREFIXES = ("dev/docs/research/", "docs/research/")

CURRENT_EXTRAS = ("design-review", "platform-ci")
LEGACY_EXTRAS = ("design-review", "persisted-review", "second-reviewer", "platform-ci")
RETIRED_EXTRAS = frozenset({"persisted-review", "second-reviewer"})
RETIREMENT_MARKER = "dev/docs/adr/0017-retire-persisted-reviews.md"
LEGACY_RECORD = "dev/docs/reviews/16-kmc-engine.md"
SKIP_CI = "[skip ci]"
SHA_RE = re.compile(r"^[0-9a-f]{40}$")
SLUG_RE = re.compile(r"^[a-z0-9]+(?:-[a-z0-9]+)*$")
SUBJECT_RE = re.compile(r"^change\(([^()]+)\): (.*)$")
APPROVED_BY_RE = re.compile(r"^Approved-by: ([A-Za-z0-9][A-Za-z0-9._-]*) (\d{4}-\d{2}-\d{2})$")
VERIFIED_ENTRY_RE = re.compile(r"^(.+?) -> (.+)$")
REVIEWED_RE = re.compile(r"^Reviewed: ([0-9a-f]{40})$")
PLATFORM_CI_RE = re.compile(
    r"^platform-ci:[A-Za-z0-9_.-]+(?:,[A-Za-z0-9_.-]+)* -> pass$"
)
REVERT_BODY_RE = re.compile(
    r"^This reverts commit ([0-9a-f]{40})(?:[,.;].*)?$", re.MULTILINE
)
BLOCK_RE = re.compile(r"^## (Design review|Completion review)\s*$", re.MULTILINE)
FINDINGS_RE = re.compile(r"^## Findings\s*$", re.MULTILINE)
EVIDENCE_RE = re.compile(r"^## Evidence\s*$", re.MULTILINE)

SEVERITIES = {"Blocker", "Major", "Minor", "Note"}
PASSING_VERDICTS = {"pass", "pass-with-notes"}
LEGAL_VERDICTS = PASSING_VERDICTS | {"changes-required"}
DESIGN_VERDICTS = {"pass", "changes-required"}
REQUIRED_NON_DOCS_VERIFIED = (
    "./tools/verify.sh all --require -> pass",
    "python3 tools/check_record_history.py --branch -> pass",
)
REQUIRED_DOCS_VERIFIED = (
    "./tools/verify.sh docs --require -> pass",
    "./tools/verify.sh policy --require -> pass",
    "python3 tools/check_record_history.py --branch -> pass",
)


class NotARepository(RuntimeError):
    """Raised when the given root is not inside a git work tree."""


def git(root: Path, *args: str) -> str:
    result = subprocess.run(
        ["git", "-C", str(root), *args],
        check=True,
        capture_output=True,
        text=True,
        errors="replace",
    )
    return result.stdout


def try_git(root: Path, *args: str) -> tuple[int, str]:
    result = subprocess.run(
        ["git", "-C", str(root), *args],
        capture_output=True,
        text=True,
        errors="replace",
    )
    return result.returncode, result.stdout


def is_review_path(path: str) -> bool:
    return path.startswith((RECORD_PREFIX, "docs/reviews/"))


def is_design(path: str) -> bool:
    return path.startswith(DESIGN_PREFIX) and path.endswith(".md")


def is_header(path: str) -> bool:
    return path.startswith(CHANGE_PREFIX) and path.endswith(".md")


def is_always_code(path: str) -> bool:
    return path in ALWAYS_CODE_EXACT or path.startswith(ALWAYS_CODE_PREFIXES)


def is_retained(path: str) -> bool:
    return path in RETAINED_EXACT or path.startswith(RETAINED_PREFIXES)


def _parse_changes(output: str) -> list[tuple[str, str]]:
    changes: list[tuple[str, str]] = []
    for line in output.splitlines():
        parts = line.split("\t")
        if len(parts) < 2:
            continue
        status = parts[0][:1]
        if status in ("R", "C") and len(parts) >= 3:
            changes.append(("D", parts[1]))
            changes.append(("A", parts[2]))
        else:
            changes.append((status, parts[-1]))
    return changes


def changes_between(root: Path, base: str, head: str) -> list[tuple[str, str]]:
    code, output = try_git(root, "diff", "--name-status", base, head)
    return _parse_changes(output) if code == 0 else []


def change_paths(changes: list[tuple[str, str]]) -> list[str]:
    return [path for _, path in changes]


def commit_parents(root: Path, sha: str) -> list[str]:
    line = git(root, "rev-list", "--parents", "-n", "1", sha).strip()
    return line.split()[1:]


def is_merge(root: Path, sha: str) -> bool:
    return len(commit_parents(root, sha)) > 1


def commit_message(root: Path, sha: str) -> str:
    return git(root, "log", "-1", "--format=%B", sha)


def file_at(root: Path, sha: str, path: str) -> str | None:
    code, output = try_git(root, "show", f"{sha}:{path}")
    return output if code == 0 else None


def path_exists_at(root: Path, sha: str, path: str) -> bool:
    code, _ = try_git(root, "cat-file", "-e", f"{sha}:{path}")
    return code == 0


def tree_has_prefix(root: Path, sha: str, prefix: str) -> bool:
    code, output = try_git(root, "ls-tree", "-r", "--name-only", sha, "--", prefix.rstrip("/"))
    return code == 0 and bool(output.strip())


def is_ancestor(root: Path, ancestor: str, descendant: str) -> bool:
    if not SHA_RE.match(ancestor or "") or not SHA_RE.match(descendant or ""):
        return False
    code, _ = try_git(root, "merge-base", "--is-ancestor", ancestor, descendant)
    return code == 0


def same_tree(root: Path, left: str, right: str) -> bool:
    code, _ = try_git(root, "diff", "--quiet", left, right)
    return code == 0


def rev(root: Path, name: str) -> str | None:
    code, value = try_git(root, "rev-parse", "-q", "--verify", name)
    return value.strip() if code == 0 and value.strip() else None


# --------------------------------------------------------------------------
# Path classification


def docs_only(changes: list[tuple[str, str]]) -> bool:
    """Classify by path only; the merge message never declares its own type."""
    for status, path in changes:
        if not path.endswith(".md"):
            return False
        if is_always_code(path):
            return False
        if path.startswith(
            (RECORD_PREFIX, DESIGN_PREFIX, CHANGE_PREFIX, *LEGACY_RECORD_PREFIXES)
        ):
            return False
        if status == "D" and is_retained(path):
            return False
    return True


# --------------------------------------------------------------------------
# Merge grammar


def _blank_fields() -> dict:
    return {
        "slug": "",
        "summary": "",
        "free_text": "",
        "scope": "",
        "verified": [],
        "reviewed": None,
        "approved_by": "",
        "approved_date": "",
        "extras": [],
    }


def parse_merge_message(
    text: str, *, allow_legacy_extras: bool = False
) -> tuple[dict, list[str]]:
    """Parse the merge grammar.  Context rules live in :func:`validate_message`.

    ``allow_legacy_extras`` is for a historical merge scanned in range mode; a
    new branch or message must reject the retired extras.
    """
    fields = _blank_fields()
    errors: list[str] = []
    normalized = text.replace("\r\n", "\n").replace("\r", "\n")
    lines = normalized.rstrip("\n").split("\n")
    if not lines or not lines[0].strip():
        return fields, ["merge message has no subject"]

    subject = lines[0]
    match = SUBJECT_RE.match(subject)
    if not match:
        errors.append("merge subject is not 'change(<slug>): <summary>'")
    else:
        slug, summary = match.group(1), match.group(2).strip()
        if not SLUG_RE.fullmatch(slug):
            errors.append(f"merge subject slug is not lowercase kebab-case: {slug!r}")
        if not summary:
            errors.append("merge subject summary is empty")
        fields["slug"] = slug
        fields["summary"] = summary

    if len(lines) < 5:
        errors.append("merge message has no trailer block")
        return fields, errors

    extras_line = lines[-1]
    approved_line = lines[-2]
    if not extras_line.startswith("Extras: "):
        errors.append("the last message line must be 'Extras: ...'")
        return fields, errors
    if not approved_line.startswith("Approved-by: "):
        errors.append("the line before Extras must be 'Approved-by: ...'")
        return fields, errors

    if lines[-3].startswith("Reviewed:"):
        reviewed_line: str | None = lines[-3]
        if len(lines) < 5:
            errors.append("merge message has no Scope/Verified lines")
            return fields, errors
        verified_line = lines[-4]
        scope_line = lines[-5]
        trailer_start = len(lines) - 5
    elif lines[-3].startswith("Verified:"):
        reviewed_line = None
        verified_line = lines[-3]
        scope_line = lines[-4]
        trailer_start = len(lines) - 4
    else:
        errors.append("the trailer block must be Scope, Verified, [Reviewed], Approved-by, Extras")
        return fields, errors

    if not scope_line.startswith("Scope: "):
        errors.append("the trailer block must start with 'Scope: ...'")
    else:
        scope = scope_line[len("Scope: ") :].strip()
        fields["scope"] = scope
        if not scope:
            errors.append("Scope must be one non-empty line")

    if not verified_line.startswith("Verified: "):
        errors.append("the trailer after Scope must be 'Verified: ...'")
    else:
        value = verified_line[len("Verified: ") :].strip()
        if not value:
            errors.append("Verified must contain at least one '<command> -> <result>' entry")
        else:
            entries = value.split("; ")
            for entry in entries:
                if not VERIFIED_ENTRY_RE.match(entry):
                    errors.append(f"Verified entry is not '<command> -> <result>': {entry!r}")
            fields["verified"] = entries

    if reviewed_line is not None:
        match = REVIEWED_RE.match(reviewed_line)
        if not match:
            errors.append("Reviewed must be a full 40-hex commit")
        else:
            fields["reviewed"] = match.group(1)

    match = APPROVED_BY_RE.match(approved_line)
    if not match:
        errors.append("Approved-by must be '<owner> <YYYY-MM-DD>'")
    else:
        fields["approved_by"] = match.group(1)
        fields["approved_date"] = match.group(2)
        try:
            datetime.date.fromisoformat(match.group(2))
        except ValueError:
            errors.append(f"Approved-by date is not a valid ISO date: {match.group(2)!r}")

    value = extras_line[len("Extras: ") :].strip()
    order = LEGACY_EXTRAS if allow_legacy_extras else CURRENT_EXTRAS
    if value == "none":
        fields["extras"] = []
    elif not value:
        errors.append("Extras is empty")
    else:
        parts = value.split(", ")
        seen: list[str] = []
        indexes: list[int] = []
        for part in parts:
            if not part:
                errors.append("Extras contains an empty value")
                continue
            if part in RETIRED_EXTRAS and not allow_legacy_extras:
                if part in seen:
                    errors.append(f"Extras repeats {part!r}")
                else:
                    seen.append(part)
                    errors.append(
                        f"Extras value {part!r} is retired; "
                        "no persisted review or second reviewer is allowed"
                    )
                continue
            if part not in order:
                errors.append(f"Extras has an unknown value: {part!r}")
                continue
            if part in seen:
                errors.append(f"Extras repeats {part!r}")
                continue
            seen.append(part)
            indexes.append(order.index(part))
        if indexes != sorted(indexes):
            errors.append(f"Extras are not in canonical order: {value!r}")
        fields["extras"] = seen
        if (
            allow_legacy_extras
            and "second-reviewer" in seen
            and "persisted-review" not in seen
        ):
            errors.append("second-reviewer requires persisted-review")

    for line in lines[1:trailer_start]:
        if re.match(r"^(Scope|Verified|Reviewed|Approved-by|Extras):", line):
            errors.append("a trailer line appears before the trailer block")

    fields["free_text"] = "\n".join(lines[1:trailer_start]).strip("\n")
    return fields, errors


def validate_message(fields: dict, is_docs_only: bool) -> list[str]:
    """Apply the docs-only/non-docs-only requirements to a parsed message."""
    errors: list[str] = []
    extras = fields.get("extras", [])
    reviewed = fields.get("reviewed")
    verified = fields.get("verified", [])

    if is_docs_only:
        if reviewed is not None:
            errors.append("a docs-only merge must not carry Reviewed")
        if extras:
            errors.append("a docs-only merge must have Extras: none")
        required = REQUIRED_DOCS_VERIFIED
    else:
        if reviewed is None:
            errors.append("a non-docs-only merge must carry Reviewed")
        required = REQUIRED_NON_DOCS_VERIFIED

    for entry in required:
        if entry not in verified:
            errors.append(f"Verified is missing {entry!r}")

    if "platform-ci" in extras and not any(PLATFORM_CI_RE.match(entry) for entry in verified):
        errors.append("platform-ci requires a 'platform-ci:<targets> -> pass' Verified entry")
    return errors


# --------------------------------------------------------------------------
# Legacy review record (retired; validated only for historical merges)


def _inline_fields(line: str) -> dict[str, str]:
    fields: dict[str, str] = {}
    for part in line.split(" | "):
        if ":" not in part:
            continue
        key, value = part.split(":", 1)
        fields[key.strip()] = value.strip()
    return fields


def _block_section(block: str, heading: str) -> str | None:
    match = re.search(rf"^{heading}\s*$", block, re.MULTILINE)
    if not match:
        return None
    rest = block[match.end() :]
    next_heading = re.search(r"^## ", rest, re.MULTILINE)
    return rest[: next_heading.start()] if next_heading else rest


def _parse_findings(block: str) -> tuple[list[dict], list[str]]:
    errors: list[str] = []
    section = _block_section(block, r"## Findings")
    if section is None or not section.strip():
        return [], ["review block is missing the Findings section"]
    findings: list[dict] = []
    rows = 0
    header_seen = False
    for line in section.splitlines():
        if not line.startswith("|"):
            continue
        cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
        if len(cells) != 5:
            continue
        rows += 1
        if cells[0] == "ID":
            header_seen = True
            if cells != ["ID", "Axis", "Severity", "Finding", "Evidence"]:
                errors.append(
                    "findings table header must be ID, Axis, Severity, Finding, Evidence"
                )
            continue
        if cells[0] == "" or set(cells[0]) <= {"-", ":"}:
            continue
        if cells[2] not in SEVERITIES:
            errors.append(f"finding {cells[0]!r} has an unknown severity: {cells[2]!r}")
            continue
        findings.append({"id": cells[0], "axis": cells[1], "severity": cells[2]})
    if rows == 0:
        errors.append("review block has no findings table")
    elif not header_seen:
        errors.append("review block has no findings header")
    return findings, errors


def _parse_review_block(kind: str, text: str, root: Path, slug: str) -> tuple[dict | None, list[str]]:
    errors: list[str] = []
    frozen_line = next(
        (line for line in text.splitlines() if line.startswith("Frozen commit:")), None
    )
    if frozen_line is None:
        return None, [f"{kind} review has no Frozen commit line"]
    fields = _inline_fields(frozen_line)
    frozen = fields.get("Frozen commit", "")
    reviewer = fields.get("Reviewer", "")
    verdict = fields.get("Verdict", "").strip().lower()
    if not SHA_RE.match(frozen):
        errors.append(f"{kind} review has no full 40-hex frozen commit")
    if not reviewer:
        errors.append(f"{kind} review has no Reviewer label")
    allowed = DESIGN_VERDICTS if kind == "design" else LEGAL_VERDICTS
    if verdict not in allowed:
        errors.append(f"{kind} review has an unknown verdict: {verdict!r}")
    if kind == "design":
        note = fields.get("Design note", "")
        if note != f"{DESIGN_PREFIX}{slug}.md":
            errors.append(
                f"design review must name Design note: {DESIGN_PREFIX}{slug}.md"
            )
        elif SHA_RE.match(frozen) and not path_exists_at(root, frozen, note):
            errors.append(f"design note {note} does not exist at {frozen[:7]}")
    findings, finding_errors = _parse_findings(text)
    errors.extend(finding_errors)
    if _block_section(text, r"## Evidence") is None:
        errors.append(f"{kind} review is missing the Evidence section")
    if verdict in PASSING_VERDICTS and any(
        item["severity"] in ("Blocker", "Major") for item in findings
    ):
        errors.append(f"{kind} review has a passing verdict with a Blocker or Major")
    return (
        {
            "kind": kind,
            "frozen": frozen,
            "reviewer": reviewer,
            "verdict": verdict,
            "findings": findings,
        },
        errors,
    )


def parse_legacy_record(
    text: str, slug: str, root: Path
) -> tuple[dict, list[str]]:
    """Parse the retired compact review record for ``slug``."""
    errors: list[str] = []
    normalized = text.replace("\r\n", "\n")
    lines = normalized.splitlines()
    if not lines or lines[0].strip() != f"# Review: {slug}":
        errors.append(f"legacy record first line must be '# Review: {slug}'")
    if not any(line.strip() == f"Change: change/{slug}" for line in lines):
        errors.append(f"legacy record must contain 'Change: change/{slug}'")

    matches = list(BLOCK_RE.finditer(normalized))
    design: dict | None = None
    completions: list[dict] = []
    for index, match in enumerate(matches):
        start = match.end()
        end = matches[index + 1].start() if index + 1 < len(matches) else len(normalized)
        block = normalized[start:end]
        kind = "design" if match.group(1) == "Design review" else "completion"
        parsed, block_errors = _parse_review_block(kind, block, root, slug)
        errors.extend(block_errors)
        if kind == "design":
            if design is not None:
                errors.append("legacy record has more than one design block")
            design = parsed
        elif parsed is not None:
            completions.append(parsed)

    return {"design": design, "completion": completions}, errors


def _post_frozen_errors(root: Path, frozen: str, tip: str, record_path: str) -> list[str]:
    """Require every commit after the frozen review to change only the record."""
    if not is_ancestor(root, frozen, tip):
        return []
    commits = [
        line
        for line in git(root, "rev-list", "--reverse", f"{frozen}..{tip}").splitlines()
        if line
    ]
    for sha in commits:
        parents = commit_parents(root, sha)
        if not parents:
            continue
        changed = change_paths(changes_between(root, parents[0], sha))
        for path in changed:
            if path != record_path:
                return [
                    f"a path other than {record_path} changed after the frozen review "
                    f"commit ({sha[:7]}: {path})"
                ]
    return []


def legacy_record_errors(
    root: Path, text: str, slug: str, fields: dict, tip: str
) -> list[str]:
    """Validate a historical record against its legacy merge and the tip."""
    errors: list[str] = []
    data, parse_errors = parse_legacy_record(text, slug, root)
    errors.extend(parse_errors)
    completions = data["completion"]
    extras = fields.get("extras", [])
    reviewed = fields.get("reviewed")
    design = data["design"]

    if not completions:
        errors.append("legacy record has no completion review")
    for block in completions:
        if not SHA_RE.match(block["frozen"]):
            continue
        if not is_ancestor(root, block["frozen"], tip):
            errors.append(
                f"completion frozen commit {block['frozen'][:7]} is not an ancestor of the tip"
            )
        else:
            errors.extend(
                _post_frozen_errors(
                    root, block["frozen"], tip, f"{RECORD_PREFIX}{slug}.md"
                )
            )
        if reviewed is not None and block["frozen"] != reviewed:
            errors.append("Reviewed does not match every completion block's frozen commit")
        if block["verdict"] == "changes-required":
            errors.append("a legacy changes-required completion review blocks the merge")

    if "design-review" in extras:
        if design is None:
            errors.append("design-review requires a design block in the legacy record")
        else:
            if design["verdict"] == "changes-required":
                errors.append("a legacy changes-required design review blocks the merge")
            if SHA_RE.match(design["frozen"]) and not is_ancestor(root, design["frozen"], tip):
                errors.append("design frozen commit is not an ancestor of the tip")
    elif design is not None:
        errors.append("legacy record has a design block without the design-review extra")

    reviewers = {block["reviewer"] for block in completions if block["reviewer"]}
    frozen = {block["frozen"] for block in completions if SHA_RE.match(block["frozen"])}
    if "second-reviewer" in extras:
        if len(reviewers) < 2:
            errors.append("second-reviewer requires two distinct completion reviewer labels")
        if len(frozen) > 1:
            errors.append("second-reviewer completion blocks must name the same frozen commit")
    elif len(reviewers) > 1:
        errors.append("multiple completion reviewers require the second-reviewer extra")
    return errors


# --------------------------------------------------------------------------
# Merge checks


def tree_policy_errors(root: Path, merge: str, *, legacy: bool = False) -> list[str]:
    errors: list[str] = []
    if tree_has_prefix(root, merge, CHANGE_PREFIX):
        errors.append("the merged tree must not contain dev/docs/changes/")
    for prefix in LEGACY_RECORD_PREFIXES:
        if tree_has_prefix(root, merge, prefix):
            errors.append(f"the merged tree must not contain {prefix}")
    if tree_has_prefix(root, merge, DESIGN_PREFIX):
        errors.append("the merged tree must not contain a design note; delete it before merge")
    if not legacy and tree_has_prefix(root, merge, RECORD_PREFIX):
        errors.append(
            "the merged tree must not contain dev/docs/reviews/; persisted reviews are retired"
        )
    return errors


def review_retirement_errors(changes: list[tuple[str, str]]) -> list[str]:
    """Reject review additions/edits and any deletion but the one-time legacy file."""
    reviews = [(status, path) for status, path in changes if is_review_path(path)]
    deletions = [(status, path) for status, path in reviews if status == "D"]
    adds_marker = any(
        status == "A" and path == RETIREMENT_MARKER for status, path in changes
    )
    errors: list[str] = []
    for status, path in reviews:
        if status != "D":
            errors.append(
                f"{path} may not be added or edited; persisted reviews are retired"
            )
    if len(deletions) > 1:
        errors.append(
            "the retirement change may delete at most one review path; "
            f"got {len(deletions)}"
        )
    for _, path in deletions:
        if path != LEGACY_RECORD:
            errors.append(
                f"{path} may not be deleted; only {LEGACY_RECORD} may be deleted once"
            )
        elif not adds_marker:
            errors.append(
                f"{LEGACY_RECORD} may be deleted only by the retirement change "
                f"that adds {RETIREMENT_MARKER}"
            )
    return errors


def retirement_boundary(root: Path, head: str) -> str | None:
    """Return the commit that added ADR 0017, the retirement boundary."""
    for refs in ((head,), ("--all",)):
        args = ["log", "--format=%H", "--diff-filter=A", *refs, "--", RETIREMENT_MARKER]
        code, output = try_git(root, *args)
        if code != 0:
            continue
        commits = [line for line in output.splitlines() if line.strip()]
        if commits:
            return commits[-1]
    return None


def is_legacy_merge(root: Path, sha: str, boundary: str | None) -> bool:
    """Historical merges predate the retirement; a merge that contains it does not."""
    return boundary is None or not is_ancestor(root, boundary, sha)


def _legacy_record_change_errors(
    root: Path,
    base: str,
    changes: list[tuple[str, str]],
    record_path: str,
    existing_location: str,
) -> list[str]:
    review_changes = [
        (status, path) for status, path in changes if is_review_path(path)
    ]
    if path_exists_at(root, base, record_path):
        return [
            f"{record_path} already exists at {existing_location}; "
            "legacy records are add-only"
        ]
    if review_changes == [("A", record_path)]:
        return []
    if not review_changes:
        return [f"a legacy persisted merge must add {record_path}"]
    if len(review_changes) > 1:
        return [f"a legacy persisted merge must change only {record_path}"]
    return [f"a legacy persisted merge must add exactly {record_path}"]


def merge_errors(
    root: Path,
    merge: str,
    expected_first_parent: str | None,
    parents: list[str],
    changes: list[tuple[str, str]],
    *,
    legacy: bool = False,
) -> list[str]:
    errors: list[str] = []
    label = f"{merge[:7]} ({commit_message(root, merge).splitlines()[0]})"
    if expected_first_parent is not None and parents[0] != expected_first_parent:
        errors.append(f"{label}: first parent is not the previous first-parent commit")
    if len(parents) != 2:
        errors.append(f"{label}: merge has {len(parents)} parents; two are required")
        return errors
    second = parents[1]
    if not same_tree(root, merge, second):
        errors.append(f"{label}: merge tree differs from its second parent")

    fields, message_errors = parse_merge_message(
        commit_message(root, merge), allow_legacy_extras=legacy
    )
    errors.extend(f"{label}: {problem}" for problem in message_errors)
    is_docs = docs_only(changes)
    errors.extend(f"{label}: {problem}" for problem in validate_message(fields, is_docs))
    errors.extend(
        f"{label}: {problem}"
        for problem in tree_policy_errors(root, merge, legacy=legacy)
    )

    slug = fields.get("slug", "")
    if not slug:
        return errors
    extras = fields.get("extras", [])
    record_path = f"{RECORD_PREFIX}{slug}.md"
    review_changes = [
        (status, path) for status, path in changes if is_review_path(path)
    ]

    if is_docs:
        if review_changes:
            errors.append(f"{label}: a docs-only merge must not change {RECORD_PREFIX}")
        return errors

    if legacy and "persisted-review" in extras:
        errors.extend(
            f"{label}: {problem}"
            for problem in _legacy_record_change_errors(
                root, parents[0], changes, record_path, "the first parent"
            )
        )
        record_text = file_at(root, merge, record_path)
        if record_text is None:
            errors.append(f"{label}: legacy record {record_path} is missing at the merge")
        else:
            errors.extend(
                f"{label}: {problem}"
                for problem in legacy_record_errors(
                    root, record_text, slug, fields, second
                )
            )
        return errors

    if fields.get("reviewed") is not None and fields["reviewed"] != second:
        errors.append(f"{label}: Reviewed must equal the second parent")

    if legacy:
        if review_changes:
            errors.append(
                f"{label}: a merge without the legacy persisted-review extra must not change {RECORD_PREFIX}"
            )
        if file_at(root, merge, record_path) is not None:
            errors.append(
                f"{label}: {record_path} exists without the legacy persisted-review extra"
            )
    else:
        errors.extend(
            f"{label}: {problem}" for problem in review_retirement_errors(changes)
        )
    return errors


def strict_revert(root: Path, sha: str) -> bool:
    if is_merge(root, sha):
        return False
    match = REVERT_BODY_RE.search(commit_message(root, sha))
    if not match:
        return False
    target = match.group(1)
    if not is_ancestor(root, target, sha) or not is_merge(root, target):
        return False
    target_parents = commit_parents(root, target)
    return bool(target_parents) and same_tree(root, sha, target_parents[0])


# --------------------------------------------------------------------------
# Range scan


def scan_range(root: Path, base: str, head: str) -> tuple[list[str], int, int]:
    errors: list[str] = []
    commits = [
        line
        for line in git(
            root, "rev-list", "--first-parent", "--reverse", f"{base}..{head}"
        ).splitlines()
        if line
    ]
    previous = base
    merges = 0
    boundary = retirement_boundary(root, head)
    for sha in commits:
        parents = commit_parents(root, sha)
        label = f"{sha[:7]} ({commit_message(root, sha).splitlines()[0]})"
        if not parents or parents[0] != previous:
            errors.append(f"{label}: first parent is not the previous first-parent commit")
        if len(parents) == 2:
            changes = changes_between(root, parents[0], sha)
            legacy = is_legacy_merge(root, sha, boundary)
            errors.extend(
                merge_errors(root, sha, previous, parents, changes, legacy=legacy)
            )
            if not docs_only(changes):
                merges += 1
        elif len(parents) == 1:
            if not strict_revert(root, sha):
                errors.append(
                    f"{label}: first-parent commit is not a two-parent merge or a strict revert"
                )
        else:
            errors.append(f"{label}: first-parent commit has {len(parents)} parents")
        previous = sha
    return errors, len(commits), merges


# --------------------------------------------------------------------------
# Branch readiness


def _branch_name(root: Path, branch: str) -> str:
    if branch == "HEAD":
        code, output = try_git(root, "symbolic-ref", "--short", "-q", "HEAD")
        return output.strip() if code == 0 else ""
    return branch


def check_branch(
    root: Path, branch: str = "HEAD", message_path: Path | None = None
) -> tuple[list[str], str]:
    tip = rev(root, f"{branch}^{{commit}}")
    if tip is None:
        raise ValueError(f"cannot resolve branch: {branch}")
    main = rev(root, "main")
    if main is None:
        raise ValueError("cannot resolve main")
    code, merge_base = try_git(root, "merge-base", "main", tip)
    if code != 0 or not merge_base.strip():
        return ["cannot compute the merge base with main"], tip
    merge_base = merge_base.strip()

    errors: list[str] = []
    if merge_base != main:
        errors.append("the exact current main tip is not in the branch; sync and re-freeze")

    name = _branch_name(root, branch)
    slug = name[len("change/") :] if name.startswith("change/") else ""
    if not slug or not SLUG_RE.fullmatch(slug):
        errors.append("the branch name must be change/<slug> with a lowercase kebab-case slug")

    changes = changes_between(root, merge_base, tip)
    is_docs = docs_only(changes)
    if tree_has_prefix(root, tip, CHANGE_PREFIX):
        errors.append("the branch tip must not contain dev/docs/changes/")
    for prefix in LEGACY_RECORD_PREFIXES:
        if tree_has_prefix(root, tip, prefix):
            errors.append(f"the branch tip must not contain {prefix}")
    if tree_has_prefix(root, tip, DESIGN_PREFIX):
        errors.append("the branch tip must not contain a design note; delete it before merge")
    if tree_has_prefix(root, tip, RECORD_PREFIX):
        errors.append(
            "the branch tip must not contain dev/docs/reviews/; persisted reviews are retired"
        )

    # The scoped retirement allowance applies whether or not a message is supplied.
    errors.extend(review_retirement_errors(changes))

    if message_path is None:
        return errors, tip

    message = message_path.read_text(encoding="utf-8")
    fields, message_errors = parse_merge_message(message)
    errors.extend(message_errors)
    errors.extend(validate_message(fields, is_docs))
    if fields.get("slug") and slug and fields["slug"] != slug:
        errors.append("the merge subject slug does not match the branch slug")

    if is_docs:
        if any(is_review_path(path) for _, path in changes):
            errors.append(f"a docs-only branch must not change {RECORD_PREFIX}")
        return errors, tip

    if not slug:
        return errors, tip

    if fields.get("reviewed") is not None and fields["reviewed"] != tip:
        errors.append("Reviewed must equal the branch tip")
    return errors, tip


# --------------------------------------------------------------------------
# Entry points


def check(
    root: Path, range_spec: str | None = None
) -> tuple[list[str], int, int, str | None]:
    code, _ = try_git(root, "rev-parse", "--is-inside-work-tree")
    if code != 0:
        raise NotARepository(f"not a git work tree: {root}")
    if rev(root, "HEAD") is None:
        return [], 0, 0, "no commits yet"
    if not range_spec:
        return ["pass --range <base>..<head>"], 0, 0, None
    base_ref, separator, head_ref = range_spec.partition("..")
    if not separator or not head_ref:
        return [f"not a revision range: {range_spec!r}"], 0, 0, None
    base = rev(root, f"{base_ref}^{{commit}}") or rev(root, base_ref) or base_ref
    head = rev(root, f"{head_ref}^{{commit}}") or rev(root, head_ref) or head_ref
    commits = [line for line in git(root, "rev-list", range_spec).splitlines() if line]
    if not commits:
        return ["the checked range contains no commits; nothing was verified"], 0, 0, None
    errors, scanned, merges = scan_range(root, base, head)
    return errors, scanned, merges, None


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--range", dest="range_spec", help="git revision range, for example abc..HEAD")
    parser.add_argument(
        "--branch",
        nargs="?",
        const="HEAD",
        help="check a change branch before merge (default: the current branch)",
    )
    parser.add_argument(
        "--message",
        type=Path,
        help="proposed merge message to grammar-check with --branch",
    )
    parser.add_argument("--root", type=Path, default=Path.cwd(), help="repository root")
    args = parser.parse_args(argv)

    root = args.root.resolve()
    try:
        if args.branch is not None:
            if args.range_spec:
                print("use --branch or --range, not both", file=sys.stderr)
                return 2
            if args.message is not None and not args.message.is_file():
                print(f"message file does not exist: {args.message}", file=sys.stderr)
                return 2
            errors, tip = check_branch(root, args.branch, args.message)
            if errors:
                print(f"Merge readiness problems for {args.branch} ({tip[:7]}):", file=sys.stderr)
                for error in errors:
                    print(f"  {error}", file=sys.stderr)
                return 1
            print(f"Merge readiness: OK ({args.branch} at {tip[:7]})")
            return 0
        if args.message is not None:
            print("--message requires --branch", file=sys.stderr)
            return 2
        if not args.range_spec:
            print("pass --range <base>..<head> or --branch [--message <file>]", file=sys.stderr)
            return 2
        errors, commits, merges, _ = check(root, args.range_spec)
    except (NotARepository, ValueError) as exc:
        print(exc, file=sys.stderr)
        return 2
    except subprocess.CalledProcessError as exc:
        print(f"git failed: {(exc.stderr or '').strip()}", file=sys.stderr)
        return 2

    if errors:
        print("Record history problems:", file=sys.stderr)
        for error in errors:
            print(f"  {error}", file=sys.stderr)
        return 1
    print(f"Record history: OK ({commits} commits, {merges} reviewed merges)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
