# SPDX-License-Identifier: MIT
"""Tests for the OpenCode role binding in .opencode/ and opencode.json."""

from __future__ import annotations

import fnmatch
import json
import re
import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
AGENTS = REPO / ".opencode" / "agents"
COMMANDS = REPO / ".opencode" / "commands"
CONFIG = REPO / "opencode.json"

PERMISSION_RE = re.compile(
    r"\{\s*action:\s*\"?([^\",}]+)\"?,\s*resource:\s*\"([^\"]*)\",\s*effect:\s*(\w+)\s*\}"
)


def frontmatter(path: Path) -> str:
    text = path.read_text(encoding="utf-8")
    if not text.startswith("---\n"):
        raise AssertionError(f"{path.name} has no frontmatter")
    end = text.index("\n---", 4)
    return text[4:end]


def body(path: Path) -> str:
    text = path.read_text(encoding="utf-8")
    end = text.index("\n---", 4)
    return text[end + 4 :]


def permission_rules(path: Path) -> list[tuple[str, str, str]]:
    return PERMISSION_RE.findall(frontmatter(path))


def effective(rules: list[tuple[str, str, str]], action: str, resource: str) -> str:
    """OpenCode's base policy allows; the agent rules come after it, last match wins."""
    result = "allow"
    for rule_action, rule_resource, effect in rules:
        if fnmatch.fnmatch(action, rule_action) and fnmatch.fnmatch(resource, rule_resource):
            result = effect
    return result


class BindingTests(unittest.TestCase):
    def test_default_agent_is_the_copilot_and_the_lead_stays_primary(self) -> None:
        config = json.loads(CONFIG.read_text(encoding="utf-8"))
        self.assertEqual(config["default_agent"], "copilot")
        for name in ("copilot", "lead"):
            with self.subTest(agent=name):
                self.assertRegex(frontmatter(AGENTS / f"{name}.md"), r"(?m)^mode:\s*primary\s*$")

    def test_copilot_binds_the_model_and_step_budget(self) -> None:
        fm = frontmatter(AGENTS / "copilot.md")
        self.assertRegex(fm, r"(?m)^model:\s*opencode-go/deepseek-v4\.1-flash\s*$")
        self.assertRegex(fm, r"(?m)^steps:\s*40\b")

    def test_every_agent_has_a_description_mode_and_model(self) -> None:
        modes = {"copilot": "primary", "lead": "primary", "builder": "subagent", "review": "subagent"}
        for name, expected in modes.items():
            with self.subTest(agent=name):
                fm = frontmatter(AGENTS / f"{name}.md")
                self.assertRegex(fm, r"(?m)^description:\s*\S")
                mode = re.search(r"(?m)^mode:\s*(\S+)\s*$", fm)
                self.assertIsNotNone(mode)
                self.assertEqual(mode.group(1), expected)
                self.assertRegex(fm, r"(?m)^model:\s*\S")

    def test_copilot_has_full_edit_with_no_edit_deny(self) -> None:
        rules = permission_rules(AGENTS / "copilot.md")
        for path in (
            "src/App.cs",
            "tools/verify.sh",
            "opencode.json",
            "AGENTS.md",
            ".opencode/agents/copilot.md",
        ):
            with self.subTest(path=path):
                self.assertEqual(effective(rules, "edit", path), "allow")
        self.assertEqual([rule for rule in rules if rule[0] == "edit" and rule[2] == "deny"], [])

    def test_copilot_delegates_to_four_roles_and_denies_the_rest(self) -> None:
        rules = permission_rules(AGENTS / "copilot.md")
        for role in ("explore", "general", "builder", "review"):
            with self.subTest(role=role):
                self.assertEqual(effective(rules, "subagent", role), "allow")
        for role in ("design", "dev", "dev-free", "senior", "task"):
            with self.subTest(role=role):
                self.assertEqual(effective(rules, "subagent", role), "deny")
        self.assertEqual(effective(rules, "browser", "*"), "deny")
        self.assertEqual(effective(rules, "skill", "browser"), "deny")

    def test_copilot_asks_before_destructive_git_and_shell(self) -> None:
        rules = permission_rules(AGENTS / "copilot.md")
        for command in (
            "git push origin main",
            "git merge main",
            "git tag v1",
            "git branch -D old",
            "git tag -d v1",
            "git reset --hard HEAD~1",
            "git clean -fd",
            "rm -rf build",
            "sudo apt-get update",
        ):
            with self.subTest(command=command):
                self.assertEqual(effective(rules, "shell", command), "ask")
        self.assertEqual(effective(rules, "shell", "git status"), "allow")

    def test_builder_is_the_leads_builder_with_ask_guards(self) -> None:
        rules = permission_rules(AGENTS / "builder.md")
        self.assertEqual(effective(rules, "subagent", "*"), "deny")
        self.assertEqual(effective(rules, "subagent", "review"), "deny")
        for command in (
            "git push origin main",
            "git merge main",
            "git tag v1",
            "git branch -D old",
            "git tag -d v1",
        ):
            with self.subTest(command=command):
                self.assertEqual(effective(rules, "shell", command), "ask")

    def test_copilot_prompt_keeps_the_protocol_and_bypass_guards(self) -> None:
        text = body(AGENTS / "copilot.md")
        for expected in (
            "AGENTS.md",
            "protocol",
            "smallest correct diff",
            "state the bypass and the reason",
            "explicit user approval",
            "Never bypass silently",
            "record the bypass",
            "./tools/verify.sh all --require",
            "Never merge, tag, or push `main` without explicit user approval",
            "lead remains the coordinator",
            "explore",
            "general",
            "builder",
            "review",
        ):
            with self.subTest(expected=expected):
                self.assertIn(expected, text)

    def test_lead_spawns_only_the_builder_and_reviewer(self) -> None:
        rules = permission_rules(AGENTS / "lead.md")
        self.assertEqual(effective(rules, "subagent", "builder"), "allow")
        self.assertEqual(effective(rules, "subagent", "review"), "allow")
        for role in ("design", "dev", "dev-free", "senior", "general", "explore"):
            with self.subTest(role=role):
                self.assertEqual(effective(rules, "subagent", role), "deny")

    def test_lead_may_edit_the_non_always_code_documentation_set(self) -> None:
        rules = permission_rules(AGENTS / "lead.md")
        for path in (
            "README.md",
            "CONTRIBUTING.md",
            "docs/README.md",
            "docs/index.md",
            "docs/guide.md",
            "dev/docs/development/index.md",
            "dev/docs/development/code-structure.md",
            "dev/docs/research/note.md",
        ):
            with self.subTest(path=path):
                self.assertEqual(effective(rules, "edit", path), "allow")

    def test_lead_denies_always_code_records_and_code(self) -> None:
        rules = permission_rules(AGENTS / "lead.md")
        for path in (
            "AGENTS.md",
            "GLOSSARY.md",
            "SECURITY.md",
            "dev/docs/process/workflow.md",
            "dev/docs/specifications/spec-00-overview.md",
            "dev/docs/adr/0001.md",
            "dev/docs/learnings.md",
            "dev/docs/design/demo.md",
            "dev/docs/changes/demo.md",
            "dev/docs/reviews/demo.md",
            "docs/design/demo.md",
            "docs/changes/demo.md",
            "docs/reviews/demo.md",
            "docs/research/note.md",
            "contracts/api.md",
            ".opencode/agents/lead.md",
            "src/App.cs",
            "tools/verify.sh",
        ):
            with self.subTest(path=path):
                self.assertEqual(effective(rules, "edit", path), "deny")

    def test_review_agent_writes_only_reviews_and_cannot_spawn(self) -> None:
        rules = permission_rules(AGENTS / "review.md")
        self.assertEqual(effective(rules, "edit", "dev/docs/reviews/demo.md"), "deny")
        self.assertEqual(effective(rules, "edit", ".tmp/reviews/demo.md"), "allow")
        self.assertEqual(effective(rules, "edit", ".tmp/audits/demo.md"), "allow")
        for path in (
            ".tmp/audits/note.txt",
            "dev/docs/design/demo.md",
            "dev/docs/changes/demo.md",
            "docs/reviews/demo.md",
            "docs/design/demo.md",
            "docs/changes/demo.md",
            "docs/process/workflow.md",
            "dev/docs/process/workflow.md",
            "AGENTS.md",
            "src/App.cs",
        ):
            with self.subTest(path=path):
                self.assertEqual(effective(rules, "edit", path), "deny")
        self.assertEqual(effective(rules, "subagent", "builder"), "deny")

    def test_grill_command_uses_the_lead_and_discovery_page(self) -> None:
        fm = frontmatter(COMMANDS / "grill.md")
        self.assertRegex(fm, r"(?m)^agent:\s*lead\s*$")
        text = body(COMMANDS / "grill.md")
        self.assertIn("dev/docs/process/discovery.md", text)
        self.assertNotIn("docs/templates/grill.md", text)
        self.assertNotIn("work-package", text)
        self.assertFalse((COMMANDS / "handoff.md").exists())
        self.assertFalse((COMMANDS / "retro.md").exists())
        self.assertFalse((COMMANDS / "wp-start.md").exists())
        self.assertFalse((COMMANDS / "wp-closeout.md").exists())
        self.assertFalse((AGENTS / "design.md").exists())
        self.assertFalse((AGENTS / "dev.md").exists())
        self.assertFalse((AGENTS / "dev-free.md").exists())
        self.assertFalse((AGENTS / "senior.md").exists())

    def test_agents_have_no_stale_process_pointers(self) -> None:
        stale = (
            "reviews-and-audits",
            "model-economics",
            "design-proportionality",
            "adoption-profiles",
            "orchestration",
            "quality-strategy",
            "code-structure",
            "docs/planning",
            "cross-cutting",
            "incident-and-rollback",
            "persisted-review",
            "second-reviewer",
            "dev-free",
            "senior",
        )
        for path in sorted(AGENTS.glob("*.md")) + sorted(COMMANDS.glob("*.md")):
            text = path.read_text(encoding="utf-8")
            for token in stale:
                with self.subTest(path=path.name, token=token):
                    self.assertNotIn(token, text)


if __name__ == "__main__":
    unittest.main()
