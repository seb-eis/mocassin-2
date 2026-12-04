# SPDX-License-Identifier: MIT
"""Check that source files carry the configured SPDX licence header."""

from __future__ import annotations

import argparse
import fnmatch
import json
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path

DEFAULT_EXCLUDES = {
    ".git",
    ".venv",
    "venv",
    "__pycache__",
    "node_modules",
    "target",
    "bin",
    "obj",
    "dist",
    "build",
    "site",
    "artifacts",
    ".tmp",
}


@dataclass(frozen=True)
class Config:
    license_id: str
    headers: dict[str, str]
    excludes: list[str]


def load_config(path: Path) -> Config:
    data = json.loads(path.read_text(encoding="utf-8"))
    return Config(
        license_id=data["license"],
        headers=data["headers"],
        excludes=data.get("exclude", []),
    )


def _iter_files(root: Path) -> list[Path]:
    try:
        result = subprocess.run(
            ["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
            cwd=root,
            check=True,
            capture_output=True,
        )
        names = [name for name in result.stdout.decode("utf-8", "replace").split("\0") if name]
        return [root / name for name in names if (root / name).is_file()]
    except (OSError, subprocess.CalledProcessError):
        files: list[Path] = []
        for path in root.rglob("*"):
            if not path.is_file():
                continue
            if any(part in DEFAULT_EXCLUDES for part in path.relative_to(root).parts):
                continue
            files.append(path)
        return files


def _is_excluded(rel: str, config: Config) -> bool:
    return any(fnmatch.fnmatch(rel, pattern) for pattern in config.excludes)


def _expected_header(rel: str, config: Config) -> str | None:
    for pattern, header in config.headers.items():
        if fnmatch.fnmatch(rel, pattern):
            return header
    return None


def check_repository(root: Path, config_path: Path) -> list[str]:
    root = root.resolve()
    config = load_config(config_path)
    missing: list[str] = []

    for path in _iter_files(root):
        try:
            rel = path.resolve().relative_to(root).as_posix()
        except (OSError, ValueError):
            continue
        if any(part in DEFAULT_EXCLUDES for part in Path(rel).parts):
            continue
        if _is_excluded(rel, config):
            continue

        header = _expected_header(rel, config)
        if header is None:
            continue

        try:
            head = "\n".join(path.read_text(encoding="utf-8", errors="replace").splitlines()[:20])
        except OSError:
            continue
        if header not in head:
            missing.append(rel)

    return sorted(missing)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", nargs="?", default=".", help="repository root")
    parser.add_argument(
        "--config",
        default="tools/license-headers.json",
        help="path to the header configuration",
    )
    args = parser.parse_args(argv)

    root = Path(args.root).resolve()
    config_path = (root / args.config) if not Path(args.config).is_absolute() else Path(args.config)
    missing = check_repository(root, config_path)

    if missing:
        print(f"Missing SPDX headers: {len(missing)}", file=sys.stderr)
        for path in missing:
            print(f"  {path}", file=sys.stderr)
        print("Add the configured SPDX header to each file, or add a scoped exclude.", file=sys.stderr)
        return 1

    print("Licence headers: OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
