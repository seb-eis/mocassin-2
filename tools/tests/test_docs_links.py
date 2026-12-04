# SPDX-License-Identifier: MIT
"""Tests for tools.checks.docs_links."""

from __future__ import annotations

import tempfile
import unittest
from pathlib import Path

from tools.checks.docs_links import check_repository


class DocsLinksTests(unittest.TestCase):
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

    def test_valid_relative_link_and_anchor(self) -> None:
        self.write("docs/page.md", "# Page\n\n## A section\n")
        self.write("README.md", "[Page](docs/page.md)\n[Section](docs/page.md#a-section)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_missing_file_is_reported(self) -> None:
        self.write("README.md", "[Missing](docs/missing.md)\n")
        errors = check_repository(self.root)
        self.assertEqual(len(errors), 1)
        self.assertIn("missing link target", errors[0])

    def test_missing_anchor_is_reported(self) -> None:
        self.write("docs/page.md", "# Page\n")
        self.write("README.md", "[Bad](docs/page.md#nope)\n")
        errors = check_repository(self.root)
        self.assertEqual(len(errors), 1)
        self.assertIn("missing anchor", errors[0])

    def test_code_fence_is_ignored(self) -> None:
        self.write("README.md", "```\n[Bad](docs/missing.md)\n```\n")
        self.assertEqual(check_repository(self.root), [])

    def test_external_and_placeholder_links_are_ignored(self) -> None:
        self.write("README.md", "[Web](https://example.com)\n[Placeholder]({{LINK}})\n")
        self.assertEqual(check_repository(self.root), [])

    def test_directory_resolves_to_index_or_readme(self) -> None:
        self.write("docs/guide/README.md", "# Guide\n")
        self.write("README.md", "[Guide](docs/guide)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_anchor_check_can_be_disabled(self) -> None:
        self.write("docs/page.md", "# Page\n")
        self.write("README.md", "[Bad](docs/page.md#nope)\n")
        self.assertEqual(check_repository(self.root, check_anchors=False), [])

    def test_open_code_tree_is_scanned(self) -> None:
        self.write(".opencode/agents/example.md", "[Missing](../../docs/missing.md)\n")
        errors = check_repository(self.root)
        self.assertEqual(len(errors), 1)
        self.assertIn("missing link target", errors[0])

    def test_site_absolute_link_resolves_under_docs(self) -> None:
        self.write("docs/tools/verify.sh", "#!/usr/bin/env bash\n")
        self.write("README.md", "[Verify](/tools/verify.sh)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_site_absolute_link_does_not_resolve_at_repository_root(self) -> None:
        self.write("tools/verify.sh", "#!/usr/bin/env bash\n")
        self.write("README.md", "[Verify](/tools/verify.sh)\n")
        errors = check_repository(self.root)
        self.assertEqual(len(errors), 1)
        self.assertIn("missing link target", errors[0])

    def test_site_absolute_link_in_internal_docs_resolves_under_docs(self) -> None:
        self.write("docs/physics/transport/index.md", "# Transport\n")
        self.write("dev/docs/development/index.md", "[Transport](/physics/transport/)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_internal_docs_tree_is_scanned(self) -> None:
        self.write("dev/docs/development/page.md", "[Missing](../missing.md)\n")
        errors = check_repository(self.root)
        self.assertEqual(len(errors), 1)
        self.assertIn("missing link target", errors[0])

    def test_valid_internal_relative_link(self) -> None:
        self.write("dev/docs/process/page.md", "# Page\n")
        self.write("dev/docs/development/index.md", "[Page](../process/page.md)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_internal_relative_link_can_climb_to_published_docs(self) -> None:
        self.write("docs/page.md", "# Page\n")
        self.write("dev/docs/development/page.md", "[Page](../../../docs/page.md)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_missing_site_absolute_link_is_reported(self) -> None:
        self.write("README.md", "[Missing](/tools/missing.sh)\n")
        errors = check_repository(self.root)
        self.assertEqual(len(errors), 1)
        self.assertIn("missing link target", errors[0])
        self.assertIn("/tools/missing.sh", errors[0])

    def test_absolute_docs_site_link_resolves_under_docs(self) -> None:
        self.write("docs/physics/transport/index.md", "# Transport\n")
        self.write("README.md", "[Transport](/physics/transport/)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_generated_api_link_is_ignored(self) -> None:
        self.write("README.md", "[API](/api/dotnet/Mocassin.Core/)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_generated_api_relative_link_is_ignored(self) -> None:
        self.write("docs/api/index.md", "[Core](dotnet/api/Mocassin.Core.html)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_generated_prefix_outside_the_api_page_is_reported(self) -> None:
        self.write("docs/guide/page.md", "[Core](dotnet/missing.html)\n")
        errors = check_repository(self.root)
        self.assertEqual(len(errors), 1)
        self.assertIn("missing link target", errors[0])

    def test_heading_with_inline_code_keeps_its_anchor(self) -> None:
        self.write("docs/layout.md", "## `mocassin.settings` v1\n")
        self.write("README.md", "[Settings](docs/layout.md#mocassinsettings-v1)\n")
        self.assertEqual(check_repository(self.root), [])

    def test_root_under_skipped_directory_name_is_scanned(self) -> None:
        root = self.root / "build" / "project"
        root.mkdir(parents=True)
        (root / "README.md").write_text("[Missing](docs/missing.md)\n", encoding="utf-8")
        errors = check_repository(root)
        self.assertEqual(len(errors), 1)
        self.assertIn("missing link target", errors[0])


if __name__ == "__main__":
    unittest.main()
