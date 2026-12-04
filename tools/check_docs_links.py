# SPDX-License-Identifier: MIT
"""Entry point for the documentation link check."""

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

from tools.checks.docs_links import main  # noqa: E402

if __name__ == "__main__":
    raise SystemExit(main())
