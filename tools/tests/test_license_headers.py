# SPDX-License-Identifier: MIT
"""Tests for tools.checks.license_headers."""

from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

from tools.checks.license_headers import check_repository

REPO = Path(__file__).resolve().parents[2]


class LicenseHeaderTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.config = self.root / "tools" / "license-headers.json"
        self.config.parent.mkdir(parents=True, exist_ok=True)
        self.config.write_text(
            json.dumps(
                {
                    "license": "MIT",
                    "headers": {
                        "**/*.py": "# SPDX-License-Identifier: MIT",
                        "*.py": "# SPDX-License-Identifier: MIT",
                        "**/*.sh": "# SPDX-License-Identifier: MIT",
                        "*.sh": "# SPDX-License-Identifier: MIT",
                    },
                    "exclude": ["vendor/**"],
                }
            ),
            encoding="utf-8",
        )

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def write(self, rel: str, text: str) -> Path:
        path = self.root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")
        return path

    def test_good_header_passes(self) -> None:
        self.write("src/good.py", "# SPDX-License-Identifier: MIT\n")
        self.assertEqual(check_repository(self.root, self.config), [])

    def test_missing_header_is_reported(self) -> None:
        self.write("src/bad.py", "print('hello')\n")
        errors = check_repository(self.root, self.config)
        self.assertEqual(len(errors), 1)
        self.assertIn("src/bad.py", errors[0])

    def test_shebang_does_not_hide_header(self) -> None:
        self.write("script.sh", "#!/usr/bin/env bash\n# SPDX-License-Identifier: MIT\n")
        self.assertEqual(check_repository(self.root, self.config), [])

    def test_excluded_path_is_ignored(self) -> None:
        self.write("vendor/bad.py", "print('hello')\n")
        self.assertEqual(check_repository(self.root, self.config), [])

    def test_excluded_source_tree_is_ignored(self) -> None:
        config = self.root / "tools" / "license-headers.json"
        data = json.loads(config.read_text(encoding="utf-8"))
        data["exclude"] = ["tools/reference/**"]
        config.write_text(json.dumps(data), encoding="utf-8")
        self.write("tools/reference/Program.cs", "class Program {}\n")
        self.assertEqual(check_repository(self.root, config), [])

    def test_root_level_file_is_checked(self) -> None:
        self.write("root_bad.py", "print('hello')\n")
        errors = check_repository(self.root, self.config)
        self.assertEqual(len(errors), 1)
        self.assertIn("root_bad.py", errors[0])

    def test_root_under_skipped_directory_name_is_checked(self) -> None:
        root = self.root / "build" / "project"
        root.mkdir(parents=True)
        config = root / "tools" / "license-headers.json"
        config.parent.mkdir(parents=True)
        config.write_text(self.config.read_text(encoding="utf-8"), encoding="utf-8")
        (root / "bad.py").write_text("print('hello')\n", encoding="utf-8")
        errors = check_repository(root, config)
        self.assertEqual(len(errors), 1)
        self.assertIn("bad.py", errors[0])

    def test_repository_config_covers_top_level_files(self) -> None:
        config = self.root / "tools" / "license-headers.json"
        config.parent.mkdir(parents=True, exist_ok=True)
        config.write_text(
            (REPO / "tools" / "license-headers.json").read_text(encoding="utf-8"),
            encoding="utf-8",
        )
        self.write("tools/bad.py", "print('hello')\n")
        self.write("src/rust/bad.rs", "fn main() {}\n")
        errors = check_repository(self.root, config)
        self.assertIn("tools/bad.py", errors)
        self.assertIn("src/rust/bad.rs", errors)


if __name__ == "__main__":
    unittest.main()
