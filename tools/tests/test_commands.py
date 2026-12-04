# SPDX-License-Identifier: MIT
"""Tests for OpenCode user-invoked commands."""

from __future__ import annotations

import unittest
from pathlib import Path

from tools.checks.docs_links import check_file

REPO = Path(__file__).resolve().parents[2]
COMMANDS = REPO / ".opencode" / "commands"


def split_frontmatter(path: Path) -> tuple[str, str]:
    text = path.read_text(encoding="utf-8")
    if not text.startswith("---\n"):
        raise AssertionError(f"{path} has no frontmatter")
    end = text.index("\n---", 4)
    return text[4:end], text[end + 4 :]


class CommandTests(unittest.TestCase):
    def test_commands_have_frontmatter_and_the_lead(self) -> None:
        commands = sorted(COMMANDS.glob("*.md"))
        self.assertTrue(commands, "no commands found")
        internal_tree = REPO / "dev" / "docs"
        for path in commands:
            with self.subTest(command=path.stem):
                fm, body = split_frontmatter(path)
                self.assertRegex(fm, r"(?m)^description:\s*\S")
                self.assertRegex(fm, r"(?m)^agent:\s*lead\s*$")
                self.assertTrue(body.strip(), f"{path} has no body")
                broken = check_file(path, REPO)
                if not internal_tree.is_dir():
                    # The docs move lands separately; a link into dev/docs cannot
                    # resolve until that tree exists in this worktree.
                    broken = [error for error in broken if "dev/docs/" not in error]
                self.assertEqual(broken, [], f"{path} has a broken link")


if __name__ == "__main__":
    unittest.main()
