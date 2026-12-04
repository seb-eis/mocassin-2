# SPDX-License-Identifier: MIT
"""Tests for tools.check_dependency_policy."""

from __future__ import annotations

import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from tools.check_dependency_policy import (
    changed_ecosystems,
    changed_manifests,
    find_manifests,
    main,
)


class DependencyPolicyTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)

    def tearDown(self) -> None:
        os.environ.pop("DEPENDENCY_AUDIT_COMMAND", None)
        self._tmp.cleanup()

    def write(self, rel: str, text: str = "") -> None:
        path = self.root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def git(self, *args: str) -> None:
        subprocess.run(["git", "-C", str(self.root), *args], check=True, capture_output=True)

    def init_repo(self) -> None:
        self.git("init", "-q", "-b", "main")
        self.git("config", "user.name", "Test")
        self.git("config", "user.email", "test@example.com")

    def commit(self, rel: str, text: str = "", message: str = "chore: commit") -> None:
        self.write(rel, text)
        self.git("add", "-A")
        self.git("commit", "-qm", message)

    def test_empty_project_passes(self) -> None:
        self.assertEqual(find_manifests(self.root), [])
        self.assertEqual(main(self.root), 0)

    def test_python_manifest_in_a_non_git_tree_fails_without_an_audit(self) -> None:
        self.write("pyproject.toml", "[project]\nname = 'demo'\n")
        self.assertEqual(find_manifests(self.root), ["pyproject.toml"])
        self.assertEqual(main(self.root), 1)

    def test_nested_manifest_is_detected(self) -> None:
        self.write("packages/app/package.json", "{}\n")
        self.assertEqual(find_manifests(self.root), ["packages/app/package.json"])
        self.assertEqual(main(self.root), 1)

    def test_other_ecosystem_manifest_is_detected(self) -> None:
        self.write("Package.swift", "// swift package\n")
        self.assertEqual(find_manifests(self.root), ["Package.swift"])
        self.assertEqual(main(self.root), 1)

    def test_unchanged_manifest_does_not_require_an_audit(self) -> None:
        self.init_repo()
        self.commit("pyproject.toml", "[project]\nname = 'demo'\n")
        self.commit("README.md", "# Demo\n")
        self.assertEqual(changed_manifests(self.root), [])
        self.assertEqual(main(self.root), 0)

    def test_changed_manifest_requires_an_audit(self) -> None:
        self.init_repo()
        self.commit("pyproject.toml", "[project]\nname = 'demo'\n")
        self.commit("README.md", "# Demo\n")
        self.write("pyproject.toml", "[project]\nname = 'demo'\ndependencies = []\n")
        self.assertEqual(changed_manifests(self.root), ["pyproject.toml"])
        self.assertEqual(main(self.root), 1)

    def test_comment_only_requirements_change_does_not_trigger(self) -> None:
        self.init_repo()
        self.commit("tools/docs/requirements.txt", "# old comment\nsphinx==7.0\n")
        self.commit("README.md", "# Demo\n")
        self.write("tools/docs/requirements.txt", "# new comment\n\nsphinx==7.0\n")
        self.assertEqual(changed_manifests(self.root), [])
        self.assertEqual(main(self.root, audit_command="true"), 0)

    def test_comment_only_changes_across_text_manifests_do_not_trigger(self) -> None:
        self.init_repo()
        self.commit("requirements.txt", "# old\nrequests==2.0\n")
        self.commit("pyproject.toml", "# old\n[project]\nname = 'demo'\n")
        self.commit("Cargo.toml", "# old\n[package]\nname = 'demo'\n")
        self.commit("App.csproj", "<!-- old -->\n<Project></Project>\n")
        self.commit("package.json", '{\n  "name": "demo"\n}\n')
        self.commit("README.md", "# Demo\n")

        self.write("requirements.txt", "# new\n\nrequests==2.0\n")
        self.write("pyproject.toml", "# new\n[project]\nname = 'demo'\n")
        self.write("Cargo.toml", "# new\n[package]\nname = 'demo'\n")
        self.write("App.csproj", "<!-- new -->\n<Project></Project>\n")
        self.write("package.json", '{\n\n  "name": "demo"\n}\n')

        self.assertEqual(changed_manifests(self.root), [])
        self.assertEqual(main(self.root, audit_command="true"), 0)

    def test_version_change_triggers(self) -> None:
        self.init_repo()
        self.commit("requirements.txt", "sphinx==7.0\n")
        self.commit("README.md", "# Demo\n")
        self.write("requirements.txt", "sphinx==7.1\n")
        self.assertEqual(changed_manifests(self.root), ["requirements.txt"])
        self.assertEqual(main(self.root), 1)

    def test_added_dependency_triggers(self) -> None:
        self.init_repo()
        self.commit("requirements.txt", "sphinx==7.0\n")
        self.commit("README.md", "# Demo\n")
        self.write("requirements.txt", "sphinx==7.0\nrequests==2.31\n")
        self.assertEqual(changed_manifests(self.root), ["requirements.txt"])

    def test_removed_dependency_triggers(self) -> None:
        self.init_repo()
        self.commit("requirements.txt", "sphinx==7.0\nrequests==2.31\n")
        self.commit("README.md", "# Demo\n")
        self.write("requirements.txt", "sphinx==7.0\n")
        self.assertEqual(changed_manifests(self.root), ["requirements.txt"])

    def test_url_change_triggers(self) -> None:
        self.init_repo()
        self.commit("requirements.txt", "pkg @ https://example.com/pkg-1.0.whl\n")
        self.commit("README.md", "# Demo\n")
        self.write("requirements.txt", "pkg @ https://example.com/pkg-2.0.whl\n")
        self.assertEqual(changed_manifests(self.root), ["requirements.txt"])

    def test_lock_file_change_triggers_even_for_a_comment(self) -> None:
        self.init_repo()
        self.commit("src/rust/Cargo.lock", "# generated\nversion = 3\n")
        self.commit("README.md", "# Demo\n")
        self.write("src/rust/Cargo.lock", "# regenerated\nversion = 3\n")
        self.assertEqual(changed_manifests(self.root), ["src/rust/Cargo.lock"])

    def test_deleted_tracked_manifest_is_not_reported(self) -> None:
        self.init_repo()
        self.commit("package.json", "{}\n")
        (self.root / "package.json").unlink()
        self.assertEqual(find_manifests(self.root), [])
        self.assertEqual(main(self.root), 0)

    def test_configured_audit_command_passes_and_fails(self) -> None:
        self.init_repo()
        self.commit("pyproject.toml", "[project]\nname = 'demo'\n")
        self.commit("README.md", "# Demo\n")
        self.write("pyproject.toml", "[project]\nname = 'demo'\ndependencies = []\n")
        self.assertEqual(main(self.root, audit_command="true"), 0)
        self.assertEqual(main(self.root, audit_command="false"), 1)

    def test_environment_audit_command_is_used(self) -> None:
        self.init_repo()
        self.commit("pyproject.toml", "[project]\nname = 'demo'\n")
        self.commit("README.md", "# Demo\n")
        self.write("pyproject.toml", "[project]\nname = 'demo'\ndependencies = []\n")
        with mock.patch.dict(os.environ, {"DEPENDENCY_AUDIT_COMMAND": "true"}):
            self.assertEqual(main(self.root), 0)

    def test_changed_ecosystems(self) -> None:
        self.assertEqual(
            changed_ecosystems(["src/App/App.csproj", "src/rust/Cargo.lock"]),
            {"dotnet", "rust"},
        )
        self.assertEqual(changed_ecosystems(["requirements-dev.txt"]), {"python"})


if __name__ == "__main__":
    unittest.main()
