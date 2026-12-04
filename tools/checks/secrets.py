# SPDX-License-Identifier: MIT
"""Scan tracked text files for common secret patterns.

This is a safety net, not a substitute for secret management. It intentionally
keeps the pattern set small and explainable, and it supports a path/text/regex
allowlist for legitimate exceptions.
"""

from __future__ import annotations

import argparse
import fnmatch
import re
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path

SKIP_DIRS = {
    ".git",
    ".tmp",
    "node_modules",
    "site",
    "dist",
    "build",
    "target",
    "bin",
    "obj",
    ".venv",
    "__pycache__",
}
DEFAULT_EXCLUDED_PATHS = {
    "tools/checks/secrets.py",
    "tools/tests/test_secrets.py",
    "tools/secret-allowlist.txt",
}
MAX_BYTES = 2 * 1024 * 1024

PATTERNS = [
    ("private-key", re.compile(r"-----BEGIN (?:RSA |EC |OPENSSH |DSA )?PRIVATE KEY-----")),
    ("aws-access-key", re.compile(r"\bAKIA[0-9A-Z]{16}\b")),
    ("github-token", re.compile(r"\bgh[pousr]_[A-Za-z0-9]{36,}\b")),
    ("github-fine-grained", re.compile(r"\bgithub_pat_[A-Za-z0-9_]{60,}\b")),
    ("slack-token", re.compile(r"\bxox[baprs]-[A-Za-z0-9-]{10,}\b")),
    ("stripe-live-key", re.compile(r"\bsk_live_[A-Za-z0-9]{20,}\b")),
    ("google-api-key", re.compile(r"\bAIza[0-9A-Za-z\-_]{35}\b")),
    (
        "generic-credential-assignment",
        re.compile(
            r"(?i)\b(?:api[_-]?key|secret|token|password|passwd|pwd)\b"
            r"\s*[:=]\s*['\"]([A-Za-z0-9_\-./+=]{16,})['\"]"
        ),
    ),
]


@dataclass(frozen=True)
class Finding:
    path: str
    line: int
    pattern: str
    preview: str


def redact(value: str) -> str:
    if len(value) <= 8:
        return "***"
    return f"{value[:4]}...{value[-2:]}"


def iter_files(root: Path) -> list[Path]:
    git_dir = root / ".git"
    if git_dir.exists():
        try:
            output = subprocess.check_output(
                ["git", "-C", str(root), "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
                stderr=subprocess.DEVNULL,
            )
        except (OSError, subprocess.CalledProcessError):
            output = None
        if output is not None:
            files = []
            for rel in output.decode("utf-8", "ignore").split("\0"):
                if not rel:
                    continue
                path = root / rel
                if path.is_file():
                    files.append(path)
            return sorted(files)

    files = []
    for path in root.rglob("*"):
        if not path.is_file():
            continue
        relative = path.relative_to(root)
        if any(part in SKIP_DIRS for part in relative.parts):
            continue
        files.append(path)
    return sorted(files)


def load_allowlist(root: Path) -> list[tuple[str, str]]:
    path = root / "tools" / "secret-allowlist.txt"
    if not path.is_file():
        return []

    entries: list[tuple[str, str]] = []
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        if line.startswith("path:"):
            entries.append(("path", line[len("path:") :].strip()))
        elif line.startswith("text:"):
            entries.append(("text", line[len("text:") :].strip()))
        elif line.startswith("regex:"):
            entries.append(("regex", line[len("regex:") :].strip()))
        else:
            entries.append(("path", line))
    return entries


def is_allowed(rel_path: str, line: str, allowlist: list[tuple[str, str]]) -> bool:
    for kind, value in allowlist:
        if kind == "path" and fnmatch.fnmatch(rel_path, value):
            return True
        if kind == "text" and re.search(value, line):
            return True
        if kind == "regex" and re.search(value, f"{rel_path}:{line}"):
            return True
    return False


def scan_file(path: Path, root: Path, allowlist: list[tuple[str, str]]) -> list[Finding]:
    rel = path.relative_to(root).as_posix()
    if rel in DEFAULT_EXCLUDED_PATHS:
        return []
    try:
        if path.stat().st_size > MAX_BYTES:
            return []
        data = path.read_bytes()
    except OSError:
        return []
    if b"\x00" in data:
        return []

    text = data.decode("utf-8", "ignore")
    findings: list[Finding] = []
    for line_number, line in enumerate(text.splitlines(), start=1):
        for name, pattern in PATTERNS:
            match = pattern.search(line)
            if match is None:
                continue
            if is_allowed(rel, line, allowlist):
                continue
            value = match.group(1) if match.lastindex else match.group(0)
            findings.append(Finding(rel, line_number, name, redact(value)))
    return findings


def scan_repository(root: Path) -> list[Finding]:
    allowlist = load_allowlist(root)
    findings: list[Finding] = []
    for path in iter_files(root):
        findings.extend(scan_file(path, root, allowlist))
    return findings


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path.cwd(), help="Repository root (default: current directory)")
    args = parser.parse_args(argv)

    root = args.root.resolve()
    findings = scan_repository(root)
    if findings:
        print("Potential secrets found:", file=sys.stderr)
        for finding in findings:
            print(f"  {finding.path}:{finding.line}: {finding.pattern} ({finding.preview})", file=sys.stderr)
        print("If this is a false positive, add a narrow entry to tools/secret-allowlist.txt.", file=sys.stderr)
        return 1

    print(f"Secret scan OK ({len(iter_files(root))} files scanned).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
