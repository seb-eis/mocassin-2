# SPDX-License-Identifier: MIT
"""Tests for tools.check_record_history."""

from __future__ import annotations

import subprocess
import tempfile
import unittest
from pathlib import Path

from tools.check_record_history import (
    check,
    check_branch,
    docs_only,
    parse_legacy_record,
    parse_merge_message,
    strict_revert,
    validate_message,
)

SLUG = "demo"
BASE_DATE = "2026-12-03"
NON_DOCS_VERIFIED = (
    "./tools/verify.sh all --require -> pass",
    "python3 tools/check_record_history.py --branch -> pass",
)
DOCS_VERIFIED = (
    "./tools/verify.sh docs --require -> pass",
    "./tools/verify.sh policy --require -> pass",
    "python3 tools/check_record_history.py --branch -> pass",
)
RETIREMENT_MARKER = "dev/docs/adr/0017-retire-persisted-reviews.md"
LEGACY_SLUG = "16-kmc-engine"
LEGACY_RECORD = f"dev/docs/reviews/{LEGACY_SLUG}.md"


class RecordHistoryTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.git("init", "-q", "-b", "main")
        self.git("config", "user.name", "Test")
        self.git("config", "user.email", "test@example.com")
        self.base = self.commit_file("base.txt", "base\n", "chore: base")

    def tearDown(self) -> None:
        self._tmp.cleanup()

    # Fixtures ------------------------------------------------------------

    def git(self, *args: str) -> str:
        return subprocess.run(
            ["git", "-C", str(self.root), *args],
            check=True,
            capture_output=True,
            text=True,
            errors="replace",
        ).stdout

    def head(self) -> str:
        return self.git("rev-parse", "HEAD").strip()

    def write(self, rel: str, text: str) -> Path:
        path = self.root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")
        return path

    def commit_file(self, rel: str, text: str, message: str) -> str:
        self.write(rel, text)
        self.git("add", "-A")
        self.git("commit", "-qm", message)
        return self.head()

    def errors(self, base: str | None = None) -> list[str]:
        found, _, _, _ = check(self.root, f"{base or self.base}..HEAD")
        return found

    def message(
        self,
        slug: str = SLUG,
        *,
        docs: bool = False,
        extras: str = "none",
        reviewed: str | None = None,
        verified: list[str] | tuple[str, ...] | None = None,
        approved: str = f"Owner {BASE_DATE}",
        scope: str = "Add the demo feature.",
        subject: str | None = None,
        free_text: str = "",
    ) -> str:
        entries = list(verified) if verified is not None else list(
            DOCS_VERIFIED if docs else NON_DOCS_VERIFIED
        )
        lines = [subject or f"change({slug}): Add {slug}"]
        if free_text:
            lines += ["", free_text]
        lines += ["", f"Scope: {scope}", f"Verified: {'; '.join(entries)}"]
        if reviewed is not None:
            lines.append(f"Reviewed: {reviewed}")
        lines += [f"Approved-by: {approved}", f"Extras: {extras}"]
        return "\n".join(lines) + "\n"

    def message_file(self, text: str) -> Path:
        path = self.root / ".git" / "merge-message.txt"
        path.write_text(text, encoding="utf-8")
        return path

    def record_text(
        self,
        slug: str = SLUG,
        *,
        completions: list[dict] | None = None,
        design: dict | None = None,
    ) -> str:
        """The retired record shape, used only to build historical fixtures."""
        lines = [f"# Review: {slug}", f"Change: change/{slug}"]
        if design is not None:
            lines += [
                "## Design review",
                (
                    f"Frozen commit: {design['frozen']} | "
                    f"Design note: dev/docs/design/{slug}.md | "
                    f"Reviewer: {design.get('reviewer', 'D1')} | "
                    f"Verdict: {design.get('verdict', 'pass')}"
                ),
                "## Findings",
                "| ID | Axis | Severity | Finding | Evidence |",
                "| --- | --- | --- | --- | --- |",
            ]
            for fid, axis, severity in design.get("findings", []):
                lines.append(f"| {fid} | {axis} | {severity} | finding | evidence |")
            lines += ["## Evidence", "design evidence"]
        for completion in completions or []:
            lines += [
                "## Completion review",
                (
                    f"Frozen commit: {completion['frozen']} | "
                    f"Reviewer: {completion.get('reviewer', 'R1')} | "
                    f"Verdict: {completion.get('verdict', 'pass')}"
                ),
                "## Findings",
                "| ID | Axis | Severity | Finding | Evidence |",
                "| --- | --- | --- | --- | --- |",
            ]
            for fid, axis, severity in completion.get("findings", []):
                lines.append(f"| {fid} | {axis} | {severity} | finding | evidence |")
            lines += ["## Evidence", "completion evidence"]
        return "\n".join(lines) + "\n"

    def start_change(self, slug: str = SLUG) -> str:
        branch = f"change/{slug}"
        code, _ = self._try_git("rev-parse", "--verify", f"refs/heads/{branch}")
        if code == 0:
            self.git("branch", "-D", branch)
        self.git("switch", "-q", "-c", branch)
        return branch

    def _try_git(self, *args: str) -> tuple[int, str]:
        result = subprocess.run(
            ["git", "-C", str(self.root), *args],
            capture_output=True,
            text=True,
            errors="replace",
        )
        return result.returncode, result.stdout

    def build_non_docs(
        self,
        slug: str = SLUG,
        *,
        extras: tuple[str, ...] = (),
        design: bool = False,
        delete_design: bool = True,
        reviewed_override: str | None = None,
        message_text: str | None = None,
        merge: bool = True,
    ) -> dict[str, str]:
        branch = self.start_change(slug)
        design_sha = ""
        if design:
            design_sha = self.commit_file(
                f"dev/docs/design/{slug}.md", "# Design\n", "docs: freeze the design note"
            )
        self.commit_file("code.py", f"value = {slug!r}\n", "feat: implement")
        if design and delete_design:
            self.git("rm", "-q", f"dev/docs/design/{slug}.md")
            self.git("commit", "-qm", "docs: remove the design note before merge")
        freeze = self.head()

        reviewed = reviewed_override or freeze
        text = message_text or self.message(
            slug, extras=", ".join(extras) if extras else "none", reviewed=reviewed
        )
        if merge:
            self.git("switch", "-q", "main")
            self.git("merge", "--no-ff", "-m", text, branch)
            merge_sha = self.head()
        else:
            merge_sha = ""
        return {
            "branch": branch,
            "freeze": freeze,
            "tip": freeze,
            "design": design_sha,
            "message": text,
            "merge": merge_sha,
        }

    def build_legacy_persisted(
        self, slug: str = LEGACY_SLUG, *, design: bool = False
    ) -> dict[str, str]:
        """Build a historical merge that still carries a persisted record."""
        branch = self.start_change(slug)
        design_sha = ""
        if design:
            design_sha = self.commit_file(
                f"dev/docs/design/{slug}.md", "# Design\n", "docs: freeze the design note"
            )
        self.commit_file("code.py", f"value = {slug!r}\n", "feat: implement")
        if design:
            self.git("rm", "-q", f"dev/docs/design/{slug}.md")
            self.git("commit", "-qm", "docs: remove the design note before merge")
        freeze = self.head()
        design_block = {"frozen": design_sha} if design else None
        self.commit_file(
            f"dev/docs/reviews/{slug}.md",
            self.record_text(slug, completions=[{"frozen": freeze}], design=design_block),
            "docs: persist the review [skip ci]",
        )
        tip = self.head()
        extras = "design-review, persisted-review" if design else "persisted-review"
        text = self.message(slug, extras=extras, reviewed=freeze)
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", text, branch)
        return {
            "branch": branch,
            "freeze": freeze,
            "tip": tip,
            "design": design_sha,
            "message": text,
            "merge": self.head(),
        }

    def mark_retirement(self) -> str:
        """Add ADR 0017 and delete the one legacy record, then merge."""
        branch = self.start_change("retire-persisted-reviews")
        self.commit_file(RETIREMENT_MARKER, "# 0017\n", "docs: record the retirement")
        if (self.root / LEGACY_RECORD).exists():
            self.git("rm", "-q", LEGACY_RECORD)
            self.git("commit", "-qm", "docs: delete the legacy review record")
        tip = self.head()
        text = self.message(
            "retire-persisted-reviews", extras="none", reviewed=tip
        )
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", text, branch)
        return self.head()

    def build_docs(
        self,
        slug: str = SLUG,
        *,
        message_text: str | None = None,
        merge: bool = True,
        extra_paths: dict[str, str] | None = None,
    ) -> dict[str, str]:
        branch = self.start_change(slug)
        self.commit_file("docs/note.md", "# Note\n", "docs: add a page")
        for path, text in (extra_paths or {}).items():
            self.commit_file(path, text, "docs: add a page")
        tip = self.head()
        text = message_text or self.message(slug, docs=True)
        if merge:
            self.git("switch", "-q", "main")
            self.git("merge", "--no-ff", "-m", text, branch)
            merge_sha = self.head()
        else:
            merge_sha = ""
        return {"branch": branch, "tip": tip, "message": text, "merge": merge_sha}

    # Parser --------------------------------------------------------------

    def test_parse_non_docs_message(self) -> None:
        reviewed = "a" * 40
        fields, errors = parse_merge_message(self.message(reviewed=reviewed))
        self.assertEqual(errors, [])
        self.assertEqual(fields["slug"], SLUG)
        self.assertEqual(fields["reviewed"], reviewed)
        self.assertEqual(fields["extras"], [])
        self.assertEqual(fields["approved_by"], "Owner")

    def test_parse_docs_message_without_reviewed(self) -> None:
        fields, errors = parse_merge_message(self.message(docs=True))
        self.assertEqual(errors, [])
        self.assertIsNone(fields["reviewed"])
        self.assertEqual(fields["extras"], [])

    def test_parse_current_extras_in_canonical_order(self) -> None:
        fields, errors = parse_merge_message(
            self.message(
                reviewed="a" * 40,
                extras="design-review, platform-ci",
                verified=list(NON_DOCS_VERIFIED) + ["platform-ci:ubuntu -> pass"],
            )
        )
        self.assertEqual(errors, [])
        self.assertEqual(fields["extras"], ["design-review", "platform-ci"])

    def test_parse_legacy_extras_are_accepted_only_for_historical_merges(self) -> None:
        fields, errors = parse_merge_message(
            self.message(
                reviewed="a" * 40,
                extras="design-review, persisted-review, second-reviewer, platform-ci",
                verified=list(NON_DOCS_VERIFIED) + ["platform-ci:ubuntu -> pass"],
            ),
            allow_legacy_extras=True,
        )
        self.assertEqual(errors, [])
        self.assertEqual(
            fields["extras"],
            ["design-review", "persisted-review", "second-reviewer", "platform-ci"],
        )

    def test_parse_free_text_is_allowed_before_trailers(self) -> None:
        fields, errors = parse_merge_message(
            self.message(reviewed="a" * 40, free_text="A short explanation.")
        )
        self.assertEqual(errors, [])
        self.assertEqual(fields["free_text"], "A short explanation.")

    def test_bad_subject_fails(self) -> None:
        _, errors = parse_merge_message(
            self.message(subject="Merge the change", reviewed="a" * 40)
        )
        self.assertTrue(any("merge subject" in error for error in errors), errors)

    def test_bad_slug_fails(self) -> None:
        _, errors = parse_merge_message(
            self.message(subject="change(Demo): Add demo", reviewed="a" * 40)
        )
        self.assertTrue(any("lowercase kebab-case" in error for error in errors), errors)

    def test_legacy_record_requires_a_findings_header(self) -> None:
        text = (
            "# Review: demo\n"
            "Change: change/demo\n"
            "## Completion review\n"
            f"Frozen commit: {'a' * 40} | Reviewer: R1 | Verdict: pass\n"
            "## Findings\n"
            "| ID | Axis | Severity | Note | Evidence |\n"
            "| --- | --- | --- | --- | --- |\n"
            "## Evidence\n"
            "ok\n"
        )
        _, errors = parse_legacy_record(text, SLUG, self.root)
        self.assertTrue(any("findings table header" in error for error in errors), errors)

    def test_empty_summary_fails(self) -> None:
        _, errors = parse_merge_message(self.message(subject="change(demo): ", reviewed="a" * 40))
        self.assertTrue(any("summary is empty" in error for error in errors), errors)

    def test_empty_scope_fails(self) -> None:
        _, errors = parse_merge_message(self.message(reviewed="a" * 40, scope=""))
        self.assertTrue(any("Scope" in error for error in errors), errors)

    def test_verified_entry_shape_fails(self) -> None:
        _, errors = parse_merge_message(
            self.message(reviewed="a" * 40, verified=["not an entry"])
        )
        self.assertTrue(any("Verified entry" in error for error in errors), errors)

    def test_reviewed_must_be_full_hex(self) -> None:
        _, errors = parse_merge_message(self.message(reviewed="abc"))
        self.assertTrue(any("Reviewed must be a full 40-hex" in error for error in errors), errors)

    def test_approved_by_format_and_date_fail(self) -> None:
        _, errors = parse_merge_message(
            self.message(reviewed="a" * 40, approved="Owner 2026-13-01")
        )
        self.assertTrue(any("valid ISO date" in error for error in errors), errors)
        _, errors = parse_merge_message(
            self.message(reviewed="a" * 40, approved="just-owner")
        )
        self.assertTrue(any("Approved-by" in error for error in errors), errors)

    def test_extras_duplicate_unknown_and_order_fail(self) -> None:
        cases = (
            "design-review, design-review",
            "other",
            "platform-ci, design-review",
            "none, design-review",
        )
        for extras in cases:
            with self.subTest(extras=extras):
                _, errors = parse_merge_message(
                    self.message(reviewed="a" * 40, extras=extras)
                )
                self.assertTrue(errors, extras)

    def test_retired_extras_fail_a_new_message(self) -> None:
        for extras in ("persisted-review", "second-reviewer", "design-review, persisted-review"):
            with self.subTest(extras=extras):
                _, errors = parse_merge_message(
                    self.message(reviewed="a" * 40, extras=extras)
                )
                self.assertTrue(any("retired" in error for error in errors), errors)

    def test_second_reviewer_still_requires_persisted_review_in_legacy(self) -> None:
        _, errors = parse_merge_message(
            self.message(reviewed="a" * 40, extras="second-reviewer"),
            allow_legacy_extras=True,
        )
        self.assertTrue(any("requires persisted-review" in error for error in errors), errors)

    def test_line_after_extras_fails(self) -> None:
        text = self.message(reviewed="a" * 40) + "trailing\n"
        _, errors = parse_merge_message(text)
        self.assertTrue(any("last message line" in error for error in errors), errors)

    def test_trailer_like_line_in_free_text_fails(self) -> None:
        _, errors = parse_merge_message(
            self.message(reviewed="a" * 40, free_text="Scope: an earlier fake")
        )
        self.assertTrue(any("before the trailer block" in error for error in errors), errors)

    def test_message_requirements_depend_on_docs_only(self) -> None:
        fields, _ = parse_merge_message(self.message(reviewed="a" * 40))
        self.assertTrue(validate_message(fields, True))
        fields, _ = parse_merge_message(self.message(docs=True))
        self.assertTrue(validate_message(fields, False))

    def test_required_verified_entries_and_platform_ci(self) -> None:
        fields, _ = parse_merge_message(
            self.message(reviewed="a" * 40, verified=["./tools/verify.sh all --require -> pass"])
        )
        self.assertTrue(
            any("check_record_history.py --branch" in error for error in validate_message(fields, False)),
            validate_message(fields, False),
        )
        fields, _ = parse_merge_message(
            self.message(
                reviewed="a" * 40,
                extras="platform-ci",
                verified=list(NON_DOCS_VERIFIED),
            )
        )
        self.assertTrue(
            any("platform-ci:" in error for error in validate_message(fields, False)),
            validate_message(fields, False),
        )

    def test_docs_only_classifier(self) -> None:
        self.assertTrue(docs_only([("M", "docs/note.md")]))
        self.assertTrue(docs_only([("D", "docs/note.md")]))
        self.assertTrue(docs_only([("M", "dev/docs/development/index.md")]))
        self.assertFalse(docs_only([("A", "code.py")]))
        self.assertFalse(docs_only([("M", "AGENTS.md")]))
        self.assertFalse(docs_only([("M", "dev/docs/specifications/overview.md")]))
        self.assertFalse(docs_only([("M", "dev/docs/process/workflow.md")]))
        self.assertFalse(docs_only([("M", "dev/docs/adr/0001.md")]))
        self.assertFalse(docs_only([("M", "dev/docs/learnings.md")]))
        self.assertFalse(docs_only([("A", "dev/docs/reviews/demo.md")]))
        self.assertFalse(docs_only([("D", "dev/docs/reviews/demo.md")]))
        self.assertFalse(docs_only([("A", "dev/docs/design/demo.md")]))
        self.assertFalse(docs_only([("A", "dev/docs/changes/demo.md")]))
        self.assertFalse(docs_only([("D", "dev/docs/research/note.md")]))
        self.assertFalse(docs_only([("A", "docs/reviews/demo.md")]))
        self.assertFalse(docs_only([("A", "docs/design/demo.md")]))
        self.assertFalse(docs_only([("A", "docs/changes/demo.md")]))
        self.assertFalse(docs_only([("D", "docs/research/note.md")]))
        self.assertFalse(docs_only([("D", "dev/docs/learnings.md")]))

    def test_development_change_is_a_docs_only_merge(self) -> None:
        self.build_docs(
            extra_paths={"dev/docs/development/index.md": "# Development\n"}
        )
        self.assertEqual(self.errors(), [])

    # Range ---------------------------------------------------------------

    def test_non_docs_default_merge_passes(self) -> None:
        self.build_non_docs()
        self.assertEqual(self.errors(), [])

    def test_docs_only_merge_passes(self) -> None:
        self.build_docs()
        self.assertEqual(self.errors(), [])

    def test_specification_change_is_not_a_docs_only_merge(self) -> None:
        branch = self.start_change()
        tip = self.commit_file(
            "dev/docs/specifications/overview.md", "# Overview\n", "docs: update the spec"
        )
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", self.message(reviewed=None), branch)
        errors = self.errors()
        self.assertTrue(any("must carry Reviewed" in error for error in errors), errors)
        self.assertNotEqual(tip, "")

    def test_design_merge_passes(self) -> None:
        self.build_non_docs(extras=("design-review",), design=True)
        self.assertEqual(self.errors(), [])

    def test_historical_persisted_merge_still_validates_in_range_mode(self) -> None:
        self.build_legacy_persisted()
        self.mark_retirement()
        self.assertEqual(self.errors(), [])

    def test_historical_persisted_changes_required_still_blocks(self) -> None:
        branch = self.start_change(LEGACY_SLUG)
        self.commit_file("code.py", "value = '16-kmc-engine'\n", "feat: implement")
        freeze = self.head()
        self.commit_file(
            LEGACY_RECORD,
            self.record_text(
                LEGACY_SLUG,
                completions=[
                    {
                        "frozen": freeze,
                        "verdict": "changes-required",
                        "findings": [("S-1", "Spec", "Major")],
                    }
                ],
            ),
            "docs: persist the review [skip ci]",
        )
        self.git("switch", "-q", "main")
        self.git(
            "merge",
            "--no-ff",
            "-m",
            self.message(LEGACY_SLUG, extras="persisted-review", reviewed=freeze),
            branch,
        )
        self.mark_retirement()
        errors = self.errors()
        self.assertTrue(any("changes-required" in error for error in errors), errors)

    def test_new_persisted_merge_after_retirement_fails(self) -> None:
        marker = self.mark_retirement()
        built = self.build_non_docs(merge=False)
        tip = self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=[{"frozen": built["freeze"]}]),
            "docs: persist the review [skip ci]",
        )
        self.git("switch", "-q", "main")
        self.git(
            "merge",
            "--no-ff",
            "-m",
            self.message(extras="persisted-review", reviewed=tip),
            built["branch"],
        )
        errors, _, _, _ = check(self.root, f"{marker}..HEAD")
        self.assertTrue(any("retired" in error for error in errors), errors)

    def test_review_record_addition_in_range_fails(self) -> None:
        marker = self.mark_retirement()
        built = self.build_non_docs(merge=False)
        tip = self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=[{"frozen": built["freeze"]}]),
            "docs: add a record",
        )
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", self.message(reviewed=tip), built["branch"])
        errors, _, _, _ = check(self.root, f"{marker}..HEAD")
        self.assertTrue(
            any(
                "may not be added" in error or "must not contain dev/docs/reviews" in error
                for error in errors
            ),
            errors,
        )

    def test_review_record_deletion_in_range_is_accepted_once(self) -> None:
        self.build_legacy_persisted()
        self.mark_retirement()
        self.assertFalse((self.root / LEGACY_RECORD).exists())
        self.assertEqual(self.errors(), [])

    def test_transition_merge_retaining_the_legacy_record_fails(self) -> None:
        self.build_legacy_persisted()
        branch = self.start_change("retire-marker")
        self.commit_file(RETIREMENT_MARKER, "# 0017\n", "docs: record the retirement")
        tip = self.head()
        self.git("switch", "-q", "main")
        self.git(
            "merge",
            "--no-ff",
            "-m",
            self.message("retire-marker", reviewed=tip),
            branch,
        )
        errors = self.errors()
        self.assertTrue(
            any("must not contain dev/docs/reviews" in error for error in errors),
            errors,
        )

    def test_non_docs_merge_without_reviewed_fails(self) -> None:
        text = self.message(extras="none", reviewed=None)
        self.build_non_docs(message_text=text)
        errors = self.errors()
        self.assertTrue(any("must carry Reviewed" in error for error in errors), errors)

    def test_range_reviewed_must_equal_second_parent(self) -> None:
        built = self.build_non_docs(merge=False)
        self.git("switch", "-q", "main")
        self.git(
            "merge",
            "--no-ff",
            "-m",
            self.message(reviewed=self.base),
            built["branch"],
        )
        errors = self.errors()
        self.assertTrue(
            any("Reviewed must equal the second parent" in error for error in errors),
            errors,
        )

    def test_docs_merge_with_reviewed_fails(self) -> None:
        self.build_docs(message_text=self.message(docs=True, reviewed="a" * 40))
        errors = self.errors()
        self.assertTrue(any("must not carry Reviewed" in error for error in errors), errors)

    def test_docs_merge_with_retired_extras_fails(self) -> None:
        self.mark_retirement()
        self.build_docs(
            message_text=self.message(docs=True, extras="persisted-review")
        )
        errors = self.errors()
        self.assertTrue(any("Extras: none" in error for error in errors), errors)
        self.assertTrue(any("retired" in error for error in errors), errors)

    def test_merge_without_grammar_fails(self) -> None:
        self.build_non_docs(message_text="Merge the change\n")
        errors = self.errors()
        self.assertTrue(errors)

    def test_merge_tree_differs_fails(self) -> None:
        built = self.build_non_docs(merge=False)
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "--no-commit", built["branch"])
        self.write("extra.py", "extra = 1\n")
        self.git("add", "-A")
        self.git("commit", "-qm", built["message"])
        errors = self.errors()
        self.assertTrue(any("merge tree differs" in error for error in errors), errors)

    def test_first_parent_chain_fails(self) -> None:
        built = self.build_non_docs(merge=False)
        self.git("switch", "-q", "main")
        advanced = self.commit_file("main.txt", "main\n", "chore: advance main")
        self.git("switch", "-q", "--detach", self.base)
        self.git("merge", "--no-ff", "-m", built["message"], built["branch"])
        merge = self.head()
        self.git("switch", "-q", "main")
        errors, _, _, _ = check(self.root, f"{advanced}..{merge}")
        self.assertTrue(any("first parent is not the previous" in error for error in errors), errors)

    def test_direct_main_commit_fails(self) -> None:
        self.commit_file("code.py", "x = 1\n", "feat: direct")
        errors = self.errors()
        self.assertTrue(any("not a two-parent merge" in error for error in errors), errors)

    def test_squash_fails(self) -> None:
        self.start_change()
        self.commit_file("code.py", "x = 1\n", "feat: code")
        self.git("switch", "-q", "main")
        self.git("merge", "--squash", f"change/{SLUG}")
        self.git("commit", "-qm", "feat: squash")
        errors = self.errors()
        self.assertTrue(any("not a two-parent merge" in error for error in errors), errors)

    def test_design_note_left_in_tree_fails(self) -> None:
        self.build_non_docs(
            extras=("design-review",), design=True, delete_design=False
        )
        errors = self.errors()
        self.assertTrue(any("design note" in error for error in errors), errors)

    def test_design_note_is_deleted_before_merge(self) -> None:
        self.build_non_docs(extras=("design-review",), design=True)
        self.assertEqual(self.errors(), [])

    def test_range_outside_base_passes(self) -> None:
        first = self.commit_file("docs/note.md", "# Note\n", "docs: direct docs commit")
        self.start_change()
        self.commit_file("docs/other.md", "# Other\n", "docs: add")
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", self.message(docs=True), f"change/{SLUG}")
        head = self.head()
        outside, _, _, _ = check(self.root, f"{first}..{head}")
        self.assertEqual(outside, [])
        inside, _, _, _ = check(self.root, f"{self.base}..{head}")
        self.assertTrue(inside)

    # Strict revert -------------------------------------------------------

    def test_strict_revert_passes(self) -> None:
        self.build_non_docs()
        merge = self.head()
        self.git("revert", "-m", "1", "--no-edit", merge)
        self.assertEqual(self.errors(), [])
        self.assertTrue(strict_revert(self.root, self.head()))

    def test_later_revert_fails(self) -> None:
        self.build_non_docs()
        merge = self.head()
        self.commit_file("later.txt", "later\n", "chore: later commit")
        self.git("revert", "-m", "1", "--no-edit", merge)
        errors = self.errors()
        self.assertTrue(errors)

    def test_forged_revert_fails(self) -> None:
        self.write("code.py", "x = 1\n")
        self.git("add", "-A")
        self.git(
            "commit",
            "-qm",
            'Revert "something"\n\nThis reverts commit 0123456789012345678901234567890123456789.',
        )
        errors = self.errors()
        self.assertTrue(any("not a two-parent merge" in error for error in errors), errors)

    # Branch readiness ----------------------------------------------------

    def test_branch_docs_only_passes(self) -> None:
        built = self.build_docs(merge=False)
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertEqual(errors, [])

    def test_branch_default_non_docs_passes(self) -> None:
        built = self.build_non_docs(merge=False)
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertEqual(errors, [])

    def test_branch_no_message_passes(self) -> None:
        built = self.build_non_docs(merge=False)
        errors, _ = check_branch(self.root, built["branch"])
        self.assertEqual(errors, [])

    def test_branch_design_passes(self) -> None:
        built = self.build_non_docs(
            extras=("design-review",), design=True, merge=False
        )
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertEqual(errors, [])

    def test_branch_message_slug_mismatch_fails(self) -> None:
        built = self.build_non_docs(merge=False)
        text = self.message(slug="other", reviewed=built["tip"])
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(text)
        )
        self.assertTrue(any("does not match the branch slug" in error for error in errors), errors)

    def test_branch_requires_the_exact_main_tip(self) -> None:
        built = self.build_non_docs(merge=False)
        self.git("switch", "-q", "main")
        self.commit_file("main.txt", "main\n", "chore: advance main")
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertTrue(any("exact current main tip" in error for error in errors), errors)

    def test_branch_docs_adding_record_fails(self) -> None:
        built = self.build_docs(
            merge=False, extra_paths={"dev/docs/reviews/other.md": "# Review\n"}
        )
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertTrue(errors)

    def test_branch_docs_adding_a_legacy_record_fails(self) -> None:
        built = self.build_docs(
            merge=False, extra_paths={"docs/reviews/other.md": "# Review\n"}
        )
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertTrue(any("docs/reviews" in error for error in errors), errors)

    def test_branch_persisted_review_message_fails(self) -> None:
        built = self.build_non_docs(merge=False)
        text = self.message(reviewed=built["tip"], extras="persisted-review")
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(text)
        )
        self.assertTrue(any("retired" in error for error in errors), errors)

    def test_branch_second_reviewer_message_fails(self) -> None:
        built = self.build_non_docs(merge=False)
        text = self.message(reviewed=built["tip"], extras="second-reviewer")
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(text)
        )
        self.assertTrue(any("retired" in error for error in errors), errors)

    def test_branch_adding_review_record_fails(self) -> None:
        built = self.build_non_docs(merge=False)
        tip = self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=[{"frozen": built["freeze"]}]),
            "docs: add a record",
        )
        text = self.message(reviewed=tip)
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(text)
        )
        self.assertTrue(
            any(
                "may not be added" in error or "must not contain dev/docs/reviews" in error
                for error in errors
            ),
            errors,
        )

    def test_branch_editing_review_record_fails(self) -> None:
        self.build_legacy_persisted()
        branch = self.start_change("edit-record")
        self.commit_file(
            LEGACY_RECORD,
            self.record_text(LEGACY_SLUG, completions=[{"frozen": self.head()}]),
            "docs: edit the record",
        )
        text = self.message("edit-record", reviewed=self.head())
        errors, _ = check_branch(
            self.root, branch, self.message_file(text)
        )
        self.assertTrue(
            any(
                "may not be added or edited" in error
                or "must not contain dev/docs/reviews" in error
                for error in errors
            ),
            errors,
        )

    def test_branch_deleting_a_legacy_record_passes(self) -> None:
        self.build_legacy_persisted()
        branch = self.start_change("retire-record")
        self.commit_file(RETIREMENT_MARKER, "# 0017\n", "docs: record the retirement")
        self.git("rm", "-q", LEGACY_RECORD)
        self.git("commit", "-qm", "docs: delete the legacy record")
        tip = self.head()
        text = self.message("retire-record", reviewed=tip)
        errors, _ = check_branch(
            self.root, branch, self.message_file(text)
        )
        self.assertEqual(errors, [])

    def test_branch_message_retirement_fixture_passes(self) -> None:
        """The --branch --message path applies the scoped retirement allowance."""
        self.build_legacy_persisted()
        branch = self.start_change("retire-readable")
        self.commit_file(RETIREMENT_MARKER, "# 0017\n", "docs: record the retirement")
        self.git("rm", "-q", LEGACY_RECORD)
        self.git("commit", "-qm", "docs: delete the legacy record")
        tip = self.head()
        text = self.message("retire-readable", reviewed=tip)
        errors, _ = check_branch(
            self.root, branch, self.message_file(text)
        )
        self.assertEqual(errors, [])

    def test_branch_no_message_retirement_fixture_passes(self) -> None:
        """The scoped retirement allowance also applies without a message."""
        self.build_legacy_persisted()
        branch = self.start_change("retire-no-message")
        self.commit_file(RETIREMENT_MARKER, "# 0017\n", "docs: record the retirement")
        self.git("rm", "-q", LEGACY_RECORD)
        self.git("commit", "-qm", "docs: delete the legacy record")
        errors, _ = check_branch(self.root, branch)
        self.assertEqual(errors, [])

    def test_branch_no_message_deleting_another_review_path_fails(self) -> None:
        """The deletion scope is enforced without a message too."""
        self.build_legacy_persisted()
        self.commit_file("dev/docs/reviews/other.md", "# Other\n", "docs: add another record")
        branch = self.start_change("retire-other-no-message")
        self.commit_file(RETIREMENT_MARKER, "# 0017\n", "docs: record the retirement")
        self.git("rm", "-q", "dev/docs/reviews/other.md")
        self.git("commit", "-qm", "docs: delete the other record")
        errors, _ = check_branch(self.root, branch)
        self.assertTrue(any("may not be deleted" in error for error in errors), errors)

    def test_branch_deleting_another_review_path_fails(self) -> None:
        self.build_legacy_persisted()
        self.commit_file("dev/docs/reviews/other.md", "# Other\n", "docs: add another record")
        branch = self.start_change("retire-other")
        self.commit_file(RETIREMENT_MARKER, "# 0017\n", "docs: record the retirement")
        self.git("rm", "-q", "dev/docs/reviews/other.md")
        self.git("commit", "-qm", "docs: delete the other record")
        tip = self.head()
        text = self.message("retire-other", reviewed=tip)
        errors, _ = check_branch(
            self.root, branch, self.message_file(text)
        )
        self.assertTrue(any("may not be deleted" in error for error in errors), errors)

    def test_branch_deleting_two_review_paths_fails(self) -> None:
        self.build_legacy_persisted()
        self.commit_file("dev/docs/reviews/other.md", "# Other\n", "docs: add another record")
        branch = self.start_change("retire-two")
        self.commit_file(RETIREMENT_MARKER, "# 0017\n", "docs: record the retirement")
        self.git("rm", "-q", LEGACY_RECORD, "dev/docs/reviews/other.md")
        self.git("commit", "-qm", "docs: delete both records")
        tip = self.head()
        text = self.message("retire-two", reviewed=tip)
        errors, _ = check_branch(
            self.root, branch, self.message_file(text)
        )
        self.assertTrue(
            any("at most one review path" in error for error in errors), errors
        )

    def test_branch_deleting_the_legacy_record_without_the_marker_fails(self) -> None:
        self.build_legacy_persisted()
        branch = self.start_change("retire-no-marker")
        self.git("rm", "-q", LEGACY_RECORD)
        self.git("commit", "-qm", "docs: delete the legacy record")
        tip = self.head()
        text = self.message("retire-no-marker", reviewed=tip)
        errors, _ = check_branch(
            self.root, branch, self.message_file(text)
        )
        self.assertTrue(
            any("only by the retirement change" in error for error in errors), errors
        )

    def test_second_deletion_after_retirement_fails(self) -> None:
        self.build_legacy_persisted()
        self.mark_retirement()
        self.commit_file(
            LEGACY_RECORD, self.record_text(LEGACY_SLUG), "docs: reintroduce the record"
        )
        branch = self.start_change("delete-again")
        self.git("rm", "-q", LEGACY_RECORD)
        self.git("commit", "-qm", "docs: delete the record again")
        tip = self.head()
        text = self.message("delete-again", reviewed=tip)
        errors, _ = check_branch(
            self.root, branch, self.message_file(text)
        )
        self.assertTrue(
            any("only by the retirement change" in error for error in errors), errors
        )

    def test_branch_reviewed_mismatch_fails(self) -> None:
        built = self.build_non_docs(merge=False)
        text = self.message(reviewed=self.base)
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(text)
        )
        self.assertTrue(any("Reviewed must equal the branch tip" in error for error in errors), errors)

    def test_branch_rejects_a_design_note_at_the_tip(self) -> None:
        built = self.build_non_docs(
            extras=("design-review",), design=True, delete_design=False, merge=False
        )
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertTrue(any("design note" in error for error in errors), errors)


if __name__ == "__main__":
    unittest.main()
