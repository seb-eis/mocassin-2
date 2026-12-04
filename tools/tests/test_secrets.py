# SPDX-License-Identifier: MIT
"""Tests for tools.checks.secrets."""

from __future__ import annotations

import tempfile
import unittest
from pathlib import Path

from tools.checks.secrets import scan_repository


class SecretsTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def write(self, rel: str, text: str) -> Path:
        path = self.root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")
        return path

    def test_detects_aws_access_key(self) -> None:
        fake = "AKIA" + "A" * 16
        self.write("settings.py", f'aws_key = "{fake}"\n')
        findings = scan_repository(self.root)
        self.assertTrue(any(f.pattern == "aws-access-key" for f in findings))

    def test_placeholder_is_not_detected(self) -> None:
        self.write("settings.py", 'token = "{{TOKEN}}"\n')
        self.assertEqual(scan_repository(self.root), [])

    def test_allowlist_path_suppresses_file(self) -> None:
        fake = "AKIA" + "B" * 16
        self.write("fixtures/example.py", f'aws_key = "{fake}"\n')
        self.write("tools/secret-allowlist.txt", "path:fixtures/example.py\n")
        self.assertEqual(scan_repository(self.root), [])

    def test_private_key_is_detected(self) -> None:
        self.write("id.txt", "-----BEGIN OPENSSH PRIVATE KEY-----\n")
        findings = scan_repository(self.root)
        self.assertTrue(any(f.pattern == "private-key" for f in findings))

    def test_redaction_does_not_echo_the_secret(self) -> None:
        fake = "AKIA" + "C" * 16
        self.write("settings.py", f'aws_key = "{fake}"\n')
        findings = scan_repository(self.root)
        self.assertTrue(findings)
        self.assertNotIn(fake, findings[0].preview)

    def test_root_under_skipped_directory_name_is_scanned(self) -> None:
        root = self.root / "build" / "project"
        root.mkdir(parents=True)
        (root / "settings.py").write_text('aws_key = "AKIA' + "D" * 16 + '"\n', encoding="utf-8")
        self.assertTrue(scan_repository(root))


if __name__ == "__main__":
    unittest.main()
