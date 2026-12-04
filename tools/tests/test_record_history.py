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
    parse_merge_message,
    parse_persisted_record,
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

    def build_non_docs(
        self,
        slug: str = SLUG,
        *,
        extras: tuple[str, ...] = (),
        persisted: bool = False,
        design: bool = False,
        delete_design: bool = True,
        completions: list[dict] | None = None,
        reviewed_override: str | None = None,
        message_text: str | None = None,
        merge: bool = True,
    ) -> dict[str, str]:
        branch = f"change/{slug}"
        self.git("switch", "-q", "-c", branch)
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

        blocks = completions
        if blocks is None:
            blocks = [{"frozen": freeze}]
        if persisted:
            design_block = (
                {"frozen": design_sha} if design else None
            )
            self.commit_file(
                f"dev/docs/reviews/{slug}.md",
                self.record_text(slug, completions=blocks, design=design_block),
                "docs: persist the review [skip ci]",
            )
            tip = self.head()
        else:
            tip = freeze

        reviewed = reviewed_override or (freeze if persisted else tip)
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
            "tip": tip,
            "design": design_sha,
            "message": text,
            "merge": merge_sha,
        }

    def build_docs(
        self,
        slug: str = SLUG,
        *,
        message_text: str | None = None,
        merge: bool = True,
        extra_paths: dict[str, str] | None = None,
    ) -> dict[str, str]:
        branch = f"change/{slug}"
        self.git("switch", "-q", "-c", branch)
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

    def test_parse_all_extras_in_canonical_order(self) -> None:
        fields, errors = parse_merge_message(
            self.message(
                reviewed="a" * 40,
                extras="design-review, persisted-review, second-reviewer, platform-ci",
                verified=list(NON_DOCS_VERIFIED) + ["platform-ci:ubuntu -> pass"],
            )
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

    def test_persisted_record_requires_a_findings_header(self) -> None:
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
        _, errors = parse_persisted_record(text, SLUG, self.root)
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
            "persisted-review, persisted-review",
            "other",
            "persisted-review, design-review",
            "none, persisted-review",
        )
        for extras in cases:
            with self.subTest(extras=extras):
                _, errors = parse_merge_message(
                    self.message(reviewed="a" * 40, extras=extras)
                )
                self.assertTrue(errors, extras)

    def test_second_reviewer_requires_persisted_review(self) -> None:
        _, errors = parse_merge_message(
            self.message(reviewed="a" * 40, extras="second-reviewer")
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
        branch = f"change/{SLUG}"
        self.git("switch", "-q", "-c", branch)
        tip = self.commit_file(
            "dev/docs/specifications/overview.md", "# Overview\n", "docs: update the spec"
        )
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", self.message(reviewed=None), branch)
        errors = self.errors()
        self.assertTrue(any("must carry Reviewed" in error for error in errors), errors)
        self.assertNotEqual(tip, "")

    def test_persisted_merge_passes(self) -> None:
        self.build_non_docs(extras=("persisted-review",), persisted=True)
        self.assertEqual(self.errors(), [])

    def test_design_persisted_merge_passes(self) -> None:
        self.build_non_docs(
            extras=("design-review", "persisted-review"), persisted=True, design=True
        )
        self.assertEqual(self.errors(), [])

    def test_second_reviewer_merge_passes(self) -> None:
        built = self.build_non_docs(
            extras=("persisted-review", "second-reviewer"), persisted=True, merge=False
        )
        completions = [
            {"frozen": built["freeze"], "reviewer": "R1"},
            {"frozen": built["freeze"], "reviewer": "R2"},
        ]
        self.git("switch", "-q", "main")
        self.git("switch", "-q", built["branch"])
        self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=completions),
            "docs: persist the review [skip ci]",
        )
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", built["message"], built["branch"])
        self.assertEqual(self.errors(), [])

    def test_frozen_parent_of_record_commit_passes(self) -> None:
        built = self.build_non_docs(extras=("persisted-review",), persisted=True)
        self.assertEqual(self.git("rev-parse", f"{built['tip']}^").strip(), built["freeze"])
        self.assertEqual(self.errors(), [])

    def test_persisted_review_frozen_before_later_code_fails(self) -> None:
        branch = f"change/{SLUG}"
        self.git("switch", "-q", "-c", branch)
        code_commit = self.commit_file("code.py", "value = 'demo'\n", "feat: implement")
        self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=[{"frozen": self.base}]),
            "docs: persist the review [skip ci]",
        )
        self.git("switch", "-q", "main")
        self.git(
            "merge",
            "--no-ff",
            "-m",
            self.message(extras="persisted-review", reviewed=self.base),
            branch,
        )
        errors = self.errors()
        self.assertTrue(
            any(
                "changed after the frozen review commit" in error
                and "code.py" in error
                and code_commit[:7] in error
                for error in errors
            ),
            errors,
        )

    def test_code_commit_after_frozen_review_fails(self) -> None:
        branch = f"change/{SLUG}"
        self.git("switch", "-q", "-c", branch)
        self.commit_file("code.py", "value = 1\n", "feat: implement")
        freeze = self.head()
        late = self.commit_file("code.py", "value = 2\n", "feat: change after the freeze")
        self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=[{"frozen": freeze}]),
            "docs: persist the review [skip ci]",
        )
        self.git("switch", "-q", "main")
        self.git(
            "merge",
            "--no-ff",
            "-m",
            self.message(extras="persisted-review", reviewed=freeze),
            branch,
        )
        errors = self.errors()
        self.assertTrue(
            any(
                "changed after the frozen review commit" in error
                and "code.py" in error
                and late[:7] in error
                for error in errors
            ),
            errors,
        )

    def test_post_frozen_merge_delta_fails(self) -> None:
        branch = f"change/{SLUG}"
        self.git("switch", "-q", "-c", branch)
        self.commit_file("code.py", "value = 1\n", "feat: implement")
        freeze = self.head()
        self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=[{"frozen": freeze}]),
            "docs: persist the review [skip ci]",
        )
        self.git("switch", "-q", "main")
        advanced = self.commit_file("main.txt", "main\n", "chore: advance main")
        self.git("switch", "-q", branch)
        self.git("merge", "--no-ff", "-m", "chore: sync main", "main")
        self.git("switch", "-q", "main")
        self.git(
            "merge",
            "--no-ff",
            "-m",
            self.message(extras="persisted-review", reviewed=freeze),
            branch,
        )
        errors, _, _, _ = check(self.root, f"{advanced}..HEAD")
        self.assertTrue(
            any(
                "changed after the frozen review commit" in error
                and "main.txt" in error
                for error in errors
            ),
            errors,
        )

    def test_second_merge_updating_an_existing_record_fails(self) -> None:
        first = self.build_non_docs(extras=("persisted-review",), persisted=True)
        self.assertEqual(self.errors(), [])
        main_tip = self.head()
        self.git("branch", "-D", first["branch"])
        self.git("switch", "-q", "-c", first["branch"])
        self.commit_file("second.py", "second = True\n", "feat: second change")
        freeze = self.head()
        self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=[{"frozen": freeze}]),
            "docs: rewrite the existing review [skip ci]",
        )
        self.git("switch", "-q", "main")
        self.git(
            "merge",
            "--no-ff",
            "-m",
            self.message(extras="persisted-review", reviewed=freeze),
            first["branch"],
        )
        errors, _, _, _ = check(self.root, f"{main_tip}..HEAD")
        self.assertTrue(
            any(
                "already exists" in error or "add-only" in error
                for error in errors
            ),
            errors,
        )

    def test_default_merge_adding_notes_txt_fails(self) -> None:
        built = self.build_non_docs(merge=False)
        self.git("switch", "-q", built["branch"])
        tip = self.commit_file(
            "dev/docs/reviews/notes.txt", "notes\n", "docs: add a stray review file"
        )
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", self.message(reviewed=tip), built["branch"])
        errors = self.errors()
        self.assertTrue(any("dev/docs/reviews" in error for error in errors), errors)

    def test_default_merge_adding_uppercase_md_fails(self) -> None:
        built = self.build_non_docs(merge=False)
        self.git("switch", "-q", built["branch"])
        tip = self.commit_file(
            "dev/docs/reviews/X.MD", "# Review\n", "docs: add a stray review file"
        )
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", self.message(reviewed=tip), built["branch"])
        errors = self.errors()
        self.assertTrue(any("dev/docs/reviews" in error for error in errors), errors)

    def test_persisted_changes_required_blocks(self) -> None:
        branch = f"change/{SLUG}"
        self.git("switch", "-q", "-c", branch)
        self.commit_file("code.py", "value = 'demo'\n", "feat: implement")
        freeze = self.head()
        self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(
                SLUG,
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
            self.message(extras="persisted-review", reviewed=freeze),
            branch,
        )
        errors = self.errors()
        self.assertTrue(any("changes-required" in error for error in errors), errors)

    def test_persisted_record_missing_fails(self) -> None:
        branch = f"change/{SLUG}"
        self.git("switch", "-q", "-c", branch)
        self.commit_file("code.py", "x = 1\n", "feat: code")
        freeze = self.head()
        self.git("switch", "-q", "main")
        self.git(
            "merge",
            "--no-ff",
            "-m",
            self.message(extras="persisted-review", reviewed=freeze),
            branch,
        )
        errors = self.errors()
        self.assertTrue(
            any(
                "persisted record" in error or "persisted-review must add" in error
                for error in errors
            ),
            errors,
        )

    def test_record_without_persisted_extra_fails(self) -> None:
        self.build_non_docs(extras=(), persisted=True)
        # The branch record is present but the merge message says Extras: none;
        # build_non_docs used persisted=True and extras=(), so Reviewed is the
        # freeze while the branch tip has the record.
        errors = self.errors()
        self.assertTrue(errors)

    def test_persisted_changing_another_record_fails(self) -> None:
        built = self.build_non_docs(
            extras=("persisted-review",), persisted=True, merge=False
        )
        self.git("switch", "-q", built["branch"])
        self.commit_file("dev/docs/reviews/other.md", "# Other\n", "docs: other record [skip ci]")
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", built["message"], built["branch"])
        errors = self.errors()
        self.assertTrue(any("must change only" in error for error in errors), errors)

    def test_design_review_without_design_block_fails(self) -> None:
        built = self.build_non_docs(
            extras=("design-review", "persisted-review"), persisted=True, design=False, merge=False
        )
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-m", built["message"], built["branch"])
        errors = self.errors()
        self.assertTrue(any("design-review requires a design block" in error for error in errors), errors)

    def test_design_block_without_extra_fails(self) -> None:
        self.build_non_docs(
            extras=("persisted-review",), persisted=True, design=True
        )
        errors = self.errors()
        self.assertTrue(any("design block without" in error for error in errors), errors)

    def test_second_reviewer_one_label_fails(self) -> None:
        self.build_non_docs(
            extras=("persisted-review", "second-reviewer"), persisted=True
        )
        errors = self.errors()
        self.assertTrue(any("two distinct completion reviewer" in error for error in errors), errors)

    def test_non_docs_merge_without_reviewed_fails(self) -> None:
        text = self.message(extras="none", reviewed=None)
        self.build_non_docs(message_text=text)
        errors = self.errors()
        self.assertTrue(any("must carry Reviewed" in error for error in errors), errors)

    def test_docs_merge_with_reviewed_fails(self) -> None:
        self.build_docs(message_text=self.message(docs=True, reviewed="a" * 40))
        errors = self.errors()
        self.assertTrue(any("must not carry Reviewed" in error for error in errors), errors)

    def test_docs_merge_with_extras_fails(self) -> None:
        self.build_docs(
            message_text=self.message(docs=True, extras="persisted-review")
        )
        errors = self.errors()
        self.assertTrue(any("Extras: none" in error for error in errors), errors)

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
        self.git("switch", "-q", "-c", f"change/{SLUG}")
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
        self.git("switch", "-q", "-c", f"change/{SLUG}")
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

    def test_branch_persisted_passes(self) -> None:
        built = self.build_non_docs(
            extras=("persisted-review",), persisted=True, merge=False
        )
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertEqual(errors, [])

    def test_branch_message_code_after_frozen_fails(self) -> None:
        branch = f"change/{SLUG}"
        self.git("switch", "-q", "-c", branch)
        self.commit_file("code.py", "value = 1\n", "feat: implement")
        freeze = self.head()
        late = self.commit_file("code.py", "value = 2\n", "feat: change after the freeze")
        self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=[{"frozen": freeze}]),
            "docs: persist the review [skip ci]",
        )
        text = self.message(extras="persisted-review", reviewed=freeze)
        errors, _ = check_branch(
            self.root, branch, self.message_file(text)
        )
        self.assertTrue(
            any(
                "changed after the frozen review commit" in error
                and "code.py" in error
                and late[:7] in error
                for error in errors
            ),
            errors,
        )

    def test_branch_message_reusing_an_existing_record_fails(self) -> None:
        first = self.build_non_docs(extras=("persisted-review",), persisted=True)
        self.git("branch", "-D", first["branch"])
        self.git("switch", "-q", "-c", first["branch"])
        self.commit_file("second.py", "second = True\n", "feat: second change")
        freeze = self.head()
        self.commit_file(
            f"dev/docs/reviews/{SLUG}.md",
            self.record_text(SLUG, completions=[{"frozen": freeze}]),
            "docs: rewrite the existing review [skip ci]",
        )
        text = self.message(extras="persisted-review", reviewed=freeze)
        errors, _ = check_branch(
            self.root, first["branch"], self.message_file(text)
        )
        self.assertTrue(
            any("already exists at main" in error or "add-only" in error for error in errors),
            errors,
        )

    def test_branch_design_persisted_passes(self) -> None:
        built = self.build_non_docs(
            extras=("design-review", "persisted-review"),
            persisted=True,
            design=True,
            merge=False,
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

    def test_branch_default_with_record_fails(self) -> None:
        built = self.build_non_docs(
            extras=("persisted-review",), persisted=True, merge=False
        )
        text = self.message(reviewed=built["tip"], extras="none")
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(text)
        )
        self.assertTrue(any("must not change dev/docs/reviews" in error for error in errors), errors)

    def test_branch_persisted_reviewed_mismatch_fails(self) -> None:
        built = self.build_non_docs(
            extras=("persisted-review",), persisted=True, merge=False
        )
        text = self.message(reviewed=self.base, extras="persisted-review")
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(text)
        )
        self.assertTrue(any("Reviewed does not match" in error for error in errors), errors)

    def test_branch_rejects_a_design_note_at_the_tip(self) -> None:
        built = self.build_non_docs(
            extras=("design-review",), design=True, delete_design=False, merge=False
        )
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertTrue(any("design note" in error for error in errors), errors)

    def test_branch_second_reviewer_one_label_fails(self) -> None:
        built = self.build_non_docs(
            extras=("persisted-review", "second-reviewer"),
            persisted=True,
            merge=False,
        )
        errors, _ = check_branch(
            self.root, built["branch"], self.message_file(built["message"])
        )
        self.assertTrue(any("two distinct completion reviewer" in error for error in errors), errors)


if __name__ == "__main__":
    unittest.main()
