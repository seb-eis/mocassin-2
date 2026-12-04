# SPDX-License-Identifier: MIT
"""Tests for the .githooks guards and their installer."""

from __future__ import annotations

import os
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
HOOKS = REPO / ".githooks"


class HookTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.git("init", "-q", "-b", "main")
        self.git("config", "user.name", "Test")
        self.git("config", "user.email", "test@example.com")
        self.commit("base.txt", "base\n", "chore: base")
        self.git("config", "core.hooksPath", str(HOOKS))

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def git(self, *args: str, check: bool = True) -> subprocess.CompletedProcess[str]:
        env = os.environ.copy()
        env.pop("ALLOW_MAIN_COMMIT", None)
        result = subprocess.run(
            ["git", "-C", str(self.root), *args],
            capture_output=True,
            text=True,
            errors="replace",
            env=env,
        )
        if check and result.returncode != 0:
            raise AssertionError(f"git {' '.join(args)} failed: {result.stderr}")
        return result

    def write(self, rel: str, text: str) -> None:
        path = self.root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def stage(self) -> None:
        self.git("add", "-A")

    def run_hook(self, name: str, *args: str) -> subprocess.CompletedProcess[str]:
        return subprocess.run(
            [str(HOOKS / name), *args],
            cwd=self.root,
            capture_output=True,
            text=True,
            errors="replace",
        )

    def commit(self, rel: str, text: str, message: str) -> subprocess.CompletedProcess[str]:
        self.write(rel, text)
        self.stage()
        return self.git("commit", "-m", message, check=False)

    def fake_merge(self) -> None:
        (self.root / ".git" / "MERGE_HEAD").write_text(
            self.git("rev-parse", "HEAD").stdout.strip(), encoding="utf-8"
        )

    # Root and record rules ----------------------------------------------

    def test_direct_commit_on_main_is_blocked(self) -> None:
        result = self.commit("code.py", "x = 1\n", "feat: code")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("direct commits to main are not allowed", result.stderr)

    def test_branch_commit_is_allowed(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        result = self.commit("code.py", "x = 1\n", "feat: code")
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_record_commit_with_other_files_is_blocked(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        self.write("dev/docs/reviews/x.md", "# Review\n")
        self.write("code.py", "x = 1\n")
        self.stage()
        result = self.git("commit", "-m", "docs: persist the review [skip ci]", check=False)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("must touch exactly one file", result.stderr)

    def test_record_commit_without_skip_ci_is_blocked(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        result = self.commit("dev/docs/reviews/x.md", "# Review\n", "docs: persist the review")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("[skip ci]", result.stderr)

    def test_record_commit_alone_is_allowed(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        result = self.commit(
            "dev/docs/reviews/x.md", "# Review\n", "docs: persist the review [skip ci]"
        )
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_pre_commit_allows_a_merge_commit(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        self.write("dev/docs/reviews/x.md", "# Review\n")
        self.write("code.py", "x = 1\n")
        self.stage()
        self.fake_merge()
        result = self.run_hook("pre-commit")
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_pre_commit_allows_a_squash_commit(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        self.write("dev/docs/reviews/x.md", "# Review\n")
        self.write("code.py", "x = 1\n")
        self.stage()
        (self.root / ".git" / "SQUASH_MSG").write_text("squash\n", encoding="utf-8")
        result = self.run_hook("pre-commit")
        self.assertEqual(result.returncode, 0, result.stderr)

    # Merge [skip ci] classification -------------------------------------

    def test_commit_msg_allows_a_docs_only_merge_with_skip_ci(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        self.write("docs/note.md", "# Note\n")
        self.stage()
        self.git("switch", "-q", "main")
        self.fake_merge()
        message = self.root / "message.txt"
        message.write_text("Merge the docs [skip ci]\n", encoding="utf-8")
        result = self.run_hook("commit-msg", str(message))
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_commit_msg_rejects_a_reviewed_merge_with_skip_ci(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        self.write("dev/docs/reviews/x.md", "# Review\n")
        self.write("code.py", "x = 1\n")
        self.stage()
        self.git("switch", "-q", "main")
        self.fake_merge()
        message = self.root / "message.txt"
        message.write_text("Merge the change\n", encoding="utf-8")
        self.assertEqual(self.run_hook("commit-msg", str(message)).returncode, 0)
        message.write_text("Merge the change [skip ci]\n", encoding="utf-8")
        result = self.run_hook("commit-msg", str(message))
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("reviewed merge must not carry", result.stderr)

    def test_commit_msg_rejects_a_legacy_record_merge_with_skip_ci(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        self.write("docs/reviews/x.md", "# Review\n")
        self.stage()
        self.git("switch", "-q", "main")
        self.fake_merge()
        message = self.root / "message.txt"
        message.write_text("Merge the legacy record [skip ci]\n", encoding="utf-8")
        result = self.run_hook("commit-msg", str(message))
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("reviewed merge must not carry", result.stderr)

    def test_commit_msg_rejects_a_design_note_merge_with_skip_ci(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        self.write("dev/docs/design/x.md", "# Design\n")
        self.stage()
        self.git("switch", "-q", "main")
        self.fake_merge()
        message = self.root / "message.txt"
        message.write_text("Merge the design [skip ci]\n", encoding="utf-8")
        result = self.run_hook("commit-msg", str(message))
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("reviewed merge must not carry", result.stderr)

    def test_commit_msg_rejects_a_change_record_merge_with_skip_ci(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        self.write("dev/docs/changes/x.md", "# Change\n")
        self.stage()
        self.git("switch", "-q", "main")
        self.fake_merge()
        message = self.root / "message.txt"
        message.write_text("Merge the change record [skip ci]\n", encoding="utf-8")
        result = self.run_hook("commit-msg", str(message))
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("reviewed merge must not carry", result.stderr)

    def test_commit_msg_allows_an_internal_development_merge_with_skip_ci(self) -> None:
        self.git("switch", "-q", "-c", "change/x")
        self.write("dev/docs/development/index.md", "# Development\n")
        self.stage()
        self.git("switch", "-q", "main")
        self.fake_merge()
        message = self.root / "message.txt"
        message.write_text("Merge the internal docs [skip ci]\n", encoding="utf-8")
        result = self.run_hook("commit-msg", str(message))
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_commit_msg_treats_internal_always_code_as_always_code(self) -> None:
        paths = (
            "dev/docs/specifications/overview.md",
            "dev/docs/process/workflow.md",
            "dev/docs/adr/0001.md",
            "dev/docs/learnings.md",
        )
        for path in paths:
            with self.subTest(path=path):
                self.git("switch", "-q", "-c", "change/x")
                self.write(path, "# Internal\n")
                self.stage()
                self.git("switch", "-q", "main")
                self.fake_merge()
                message = self.root / "message.txt"
                message.write_text("Merge the internal docs [skip ci]\n", encoding="utf-8")
                result = self.run_hook("commit-msg", str(message))
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("reviewed merge must not carry", result.stderr)
                (self.root / ".git" / "MERGE_HEAD").unlink()
                self.git("reset", "-q", "--hard")
                self.git("branch", "-q", "-D", "change/x")


class SetupHooksTests(unittest.TestCase):
    def test_setup_hooks_installs_the_hooks_path(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            target = Path(tmp)
            subprocess.run(["git", "init", "-q", "-b", "main"], cwd=target, check=True)
            subprocess.run(["git", "config", "user.name", "Test"], cwd=target, check=True)
            subprocess.run(["git", "config", "user.email", "test@example.com"], cwd=target, check=True)
            (target / "base.txt").write_text("base\n", encoding="utf-8")
            subprocess.run(["git", "add", "-A"], cwd=target, check=True)
            subprocess.run(["git", "commit", "-qm", "chore: base"], cwd=target, check=True)

            tools = target / "tools"
            tools.mkdir()
            shutil.copy2(REPO / "tools" / "setup_hooks.sh", tools / "setup_hooks.sh")
            shutil.copytree(HOOKS, target / ".githooks")

            subprocess.run(["bash", str(tools / "setup_hooks.sh")], cwd=target, check=True)
            installed = subprocess.run(
                ["git", "-C", str(target), "config", "--get", "core.hooksPath"],
                capture_output=True,
                text=True,
                check=True,
            ).stdout.strip()
            self.assertEqual(installed, ".githooks")

            blocked = subprocess.run(
                ["git", "-C", str(target), "commit", "--allow-empty", "-m", "feat: direct"],
                capture_output=True,
                text=True,
            )
            self.assertNotEqual(blocked.returncode, 0)
            self.assertIn("direct commits to main", blocked.stderr)

    def test_setup_hooks_points_to_the_retained_review_page(self) -> None:
        text = (REPO / "tools" / "setup_hooks.sh").read_text(encoding="utf-8")
        self.assertIn("dev/docs/process/reviews.md", text)
        self.assertNotIn("reviews-and-audits", text)


if __name__ == "__main__":
    unittest.main()
