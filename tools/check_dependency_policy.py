# SPDX-License-Identifier: MIT
"""Audit dependencies when a dependency manifest changes.

This is a guard with a real audit, not a blanket "manifests exist" failure. It
compares the working tree with a base revision, and only a changed manifest
triggers an audit. A change that only edits full-line comments or blank lines is
not a dependency change; lock files are compared exactly. When no audit is
available for a changed ecosystem, the check fails with an actionable message
instead of passing silently.

Built-in audits:

* .NET: ``dotnet list Mocassin.slnx package --vulnerable --include-transitive``
* Rust: ``cargo deny --manifest-path src/rust/Cargo.toml check``

Set ``DEPENDENCY_AUDIT_COMMAND`` (or pass ``--audit-command``) to supply your
own audit command for another ecosystem, for example ``pip-audit``.

The checker deliberately does not audit when the only changed manifests are
deletions: there is no dependency left to audit.
"""

from __future__ import annotations

import argparse
import fnmatch
import os
import re
import shutil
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
    "venv",
    "__pycache__",
}

# Ecosystem -> manifest name patterns. A path changed in the diff is attributed
# to the ecosystems whose patterns match its basename.
ECOSYSTEM_MANIFESTS: dict[str, tuple[str, ...]] = {
    "dotnet": (
        "*.csproj",
        "*.fsproj",
        "*.vbproj",
        "packages.lock.json",
        "packages.config",
        "Directory.Packages.props",
    ),
    "rust": ("Cargo.toml", "Cargo.lock"),
    "python": (
        "requirements*.txt",
        "pyproject.toml",
        "setup.py",
        "setup.cfg",
        "Pipfile",
        "Pipfile.lock",
        "poetry.lock",
        "uv.lock",
        "pdm.lock",
        "environment.yml",
        "environment.yaml",
    ),
    "node": (
        "package.json",
        "package-lock.json",
        "pnpm-lock.yaml",
        "yarn.lock",
        "deno.json",
        "deno.lock",
    ),
    "ruby": ("Gemfile", "Gemfile.lock", "*.gemspec"),
    "go": ("go.mod", "go.sum"),
    "java": ("pom.xml", "build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts", "gradle.lockfile"),
    "swift": ("Package.swift",),
    "other": (
        "pubspec.yaml",
        "mix.exs",
        "Project.toml",
        "*.cabal",
        "stack.yaml",
        "vcpkg.json",
        "conanfile.*",
        "Podfile",
        "Podfile.lock",
        "build.sbt",
        "rebar.config",
        "shard.yml",
        "composer.json",
        "composer.lock",
    ),
}

VULNERABLE_MARKER = "has the following vulnerable packages"

# Lock files are compared exactly: their content is generated, hashes and
# resolved URLs matter, and stripping comments is unsafe.
LOCKFILE_PATTERNS = (
    "*.lock",
    "*.lock.json",
    "*-lock.json",
    "pnpm-lock.yaml",
    "go.sum",
    "gradle.lockfile",
)

JSON_MANIFESTS = {
    "package.json",
    "package-lock.json",
    "deno.json",
    "deno.lock",
    "vcpkg.json",
    "composer.json",
    "composer.lock",
}

SLASH_COMMENT_MANIFESTS = {
    "go.mod",
    "Package.swift",
    "build.sbt",
    "build.gradle",
    "build.gradle.kts",
    "settings.gradle",
    "settings.gradle.kts",
}


@dataclass(frozen=True)
class Audit:
    """One command that audits an ecosystem."""

    ecosystem: str
    command: tuple[str, ...]
    inspect_output: bool = False


def iter_files(root: Path) -> list[Path]:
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
        return [path for path in root.rglob("*") if path.is_file()]


def _manifest_ecosystem(name: str) -> str | None:
    for ecosystem, patterns in ECOSYSTEM_MANIFESTS.items():
        if any(fnmatch.fnmatch(name, pattern) for pattern in patterns):
            return ecosystem
    return None


def find_manifests(root: Path) -> list[str]:
    found: list[str] = []
    for path in iter_files(root):
        try:
            relative = path.relative_to(root)
        except ValueError:
            continue
        if any(part in SKIP_DIRS for part in relative.parts):
            continue
        if _manifest_ecosystem(relative.name) is not None:
            found.append(relative.as_posix())
    return sorted(set(found))


def _is_lockfile(name: str) -> bool:
    return any(fnmatch.fnmatch(name, pattern) for pattern in LOCKFILE_PATTERNS)


def _is_xml_manifest(name: str) -> bool:
    return name in {"packages.config", "pom.xml"} or name.endswith(
        (".csproj", ".fsproj", ".vbproj", ".props", ".targets", ".xml")
    )


def _comment_markers(name: str) -> tuple[str, ...]:
    if _is_xml_manifest(name) or name in JSON_MANIFESTS:
        return ()
    if name in SLASH_COMMENT_MANIFESTS or name.endswith((".gradle", ".gradle.kts", ".kts")):
        return ("//",)
    if name == "setup.cfg":
        return ("#", ";")
    if name == "rebar.config":
        return ("%",)
    if name.endswith(".cabal"):
        return ("--",)
    return ("#",)


def normalize_manifest_text(text: str, name: str) -> str:
    """Return the dependency-relevant lines of a text manifest.

    Full-line comments and blank lines are removed; every remaining line is
    compared exactly so a version, URL, hash, or dependency change still shows
    up. Lock files are returned unchanged.
    """
    if _is_lockfile(name):
        return text
    if _is_xml_manifest(name):
        text = re.sub(r"<!--.*?-->", "", text, flags=re.DOTALL)
    elif name in SLASH_COMMENT_MANIFESTS or name.endswith((".gradle", ".gradle.kts", ".kts")):
        text = re.sub(r"/\*.*?\*/", "", text, flags=re.DOTALL)

    markers = _comment_markers(name)
    lines: list[str] = []
    for line in text.splitlines():
        stripped = line.strip()
        if not stripped:
            continue
        if any(stripped.startswith(marker) for marker in markers):
            continue
        lines.append(line)
    return "\n".join(lines)


def _manifest_dependency_changed(root: Path, base: str | None, path: str) -> bool:
    """Return True when a changed manifest has a real dependency change."""
    current_path = root / path
    try:
        current = current_path.read_text(encoding="utf-8", errors="replace")
    except OSError:
        return True

    previous = _git(root, "show", f"{base}:{path}") if base else None
    if previous is None:
        # A new manifest is a dependency change even if its body is empty.
        return True
    name = current_path.name
    if _is_lockfile(name):
        return previous != current
    return normalize_manifest_text(previous, name) != normalize_manifest_text(current, name)


def _git(root: Path, *args: str) -> str | None:
    try:
        result = subprocess.run(
            ["git", "-C", str(root), *args],
            check=True,
            capture_output=True,
            text=True,
            errors="replace",
        )
    except (OSError, subprocess.CalledProcessError):
        return None
    return result.stdout


def _rev(root: Path, name: str) -> str | None:
    output = _git(root, "rev-parse", "-q", "--verify", name)
    return output.strip() if output else None


def _default_base(root: Path) -> str | None:
    """Return the revision the change is compared against, if any."""
    configured = os.environ.get("DEPENDENCY_BASE")
    if configured:
        return configured
    if _rev(root, "HEAD") is None:
        return None
    branch = _git(root, "symbolic-ref", "--short", "-q", "HEAD")
    branch = (branch or "").strip()
    if branch and branch != "main" and _rev(root, "main") is not None:
        base = _git(root, "merge-base", "main", "HEAD")
        if base and base.strip():
            return base.strip()
    if _rev(root, "HEAD^") is not None:
        return "HEAD^"
    return None


def changed_paths(root: Path, base: str | None = None) -> set[str] | None:
    """Return paths changed since ``base`` plus the working tree, or ``None``."""
    if _git(root, "rev-parse", "--is-inside-work-tree") is None:
        return None
    base = base or _default_base(root)
    names: set[str] = set()
    if base:
        diff = _git(root, "diff", "--name-only", base, "--")
        if diff is None:
            return None
        names.update(line for line in diff.splitlines() if line)
    else:
        tracked = _git(root, "ls-files")
        if tracked is None:
            return None
        names.update(line for line in tracked.splitlines() if line)
    staged = _git(root, "diff", "--cached", "--name-only")
    if staged:
        names.update(line for line in staged.splitlines() if line)
    untracked = _git(root, "ls-files", "--others", "--exclude-standard")
    if untracked:
        names.update(line for line in untracked.splitlines() if line)
    return names


def changed_manifests(root: Path, base: str | None = None) -> list[str]:
    """Return existing dependency manifests with a real dependency change.

    A path that only gained or lost comments or blank lines is not a dependency
    change. Lock files keep the exact-content comparison.
    """
    current = set(find_manifests(root))
    resolved_base = base or _default_base(root)
    paths = changed_paths(root, resolved_base)
    if paths is None:
        # Not a git work tree: assume every current manifest may be new.
        return sorted(current)
    return sorted(
        path
        for path in current.intersection(paths)
        if _manifest_dependency_changed(root, resolved_base, path)
    )


def changed_ecosystems(manifests: list[str]) -> set[str]:
    ecosystems: set[str] = set()
    for path in manifests:
        ecosystem = _manifest_ecosystem(Path(path).name)
        if ecosystem is not None:
            ecosystems.add(ecosystem)
    return ecosystems


def built_in_audits(root: Path, ecosystems: set[str]) -> tuple[list[Audit], list[str]]:
    """Return available audits and the ecosystems without one."""
    audits: list[Audit] = []
    missing: list[str] = []
    if "dotnet" in ecosystems:
        if shutil.which("dotnet") and (root / "Mocassin.slnx").is_file():
            audits.append(
                Audit(
                    "dotnet",
                    (
                        "dotnet",
                        "list",
                        "Mocassin.slnx",
                        "package",
                        "--vulnerable",
                        "--include-transitive",
                    ),
                    inspect_output=True,
                )
            )
        else:
            missing.append("dotnet (install the .NET SDK and keep Mocassin.slnx)")
    if "rust" in ecosystems:
        if shutil.which("cargo-deny") and (root / "src" / "rust" / "Cargo.toml").is_file():
            audits.append(
                Audit(
                    "rust",
                    (
                        "cargo",
                        "deny",
                        "--manifest-path",
                        "src/rust/Cargo.toml",
                        "check",
                    ),
                )
            )
        else:
            missing.append("rust (install cargo-deny)")
    for ecosystem in sorted(ecosystems - {"dotnet", "rust"}):
        missing.append(f"{ecosystem} (no built-in audit)")
    return audits, missing


def _run_audit(root: Path, audit: Audit) -> int:
    print(f"Dependency audit [{audit.ecosystem}]: {' '.join(audit.command)}")
    try:
        result = subprocess.run(
            audit.command,
            cwd=root,
            capture_output=True,
            text=True,
            errors="replace",
        )
    except OSError as exc:
        print(f"could not run the {audit.ecosystem} audit: {exc}", file=sys.stderr)
        return 1
    if audit.inspect_output:
        print(result.stdout)
        if VULNERABLE_MARKER in result.stdout:
            print(f"vulnerable {audit.ecosystem} packages found", file=sys.stderr)
            return 1
    if result.returncode != 0:
        if result.stdout:
            print(result.stdout, file=sys.stderr)
        if result.stderr:
            print(result.stderr, file=sys.stderr)
        print(f"the {audit.ecosystem} dependency audit failed", file=sys.stderr)
        return 1
    return 0


def _configure_message(ecosystems: set[str], missing: list[str]) -> str:
    lines = [
        "A dependency manifest changed, but no audit is configured for: "
        + ", ".join(sorted(ecosystems)),
    ]
    for item in missing:
        lines.append(f"  missing: {item}")
    lines.append(
        "Configure DEPENDENCY_AUDIT_COMMAND (or the GATE_DEPENDENCIES gate) with a real audit, "
        "for example pip-audit for Python, cargo-deny for Rust, or "
        "dotnet list package --vulnerable."
    )
    return "\n".join(lines)


def main(
    root: Path | None = None,
    base: str | None = None,
    audit_command: str | None = None,
) -> int:
    root = (root or Path.cwd()).resolve()
    manifests = find_manifests(root)
    if not manifests:
        print("Dependency policy: no known dependency manifests found; audit not required.")
        return 0

    changed = changed_manifests(root, base)
    if not changed:
        print("Dependency policy: no dependency manifest changed; audit not required.")
        return 0

    ecosystems = changed_ecosystems(changed)
    print("Changed dependency manifests:", file=sys.stderr)
    for manifest in changed:
        print(f"  {manifest}", file=sys.stderr)

    configured = audit_command or os.environ.get("DEPENDENCY_AUDIT_COMMAND")
    if configured:
        return _run_shell_audit(root, configured)

    audits, missing = built_in_audits(root, ecosystems)
    if missing:
        print(_configure_message(ecosystems, missing), file=sys.stderr)
        return 1
    for audit in audits:
        status = _run_audit(root, audit)
        if status != 0:
            return status
    print(f"Dependency policy: {len(audits)} audit(s) passed.")
    return 0


def _run_shell_audit(root: Path, command: str) -> int:
    print(f"Dependency audit [configured]: {command}")
    result = subprocess.run(command, cwd=root, shell=True)
    if result.returncode != 0:
        print("the configured dependency audit failed", file=sys.stderr)
        return 1
    return 0


def cli(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", nargs="?", default=".", help="repository root")
    parser.add_argument("--base", help="revision to compare against (default: merge base with main, else HEAD^)")
    parser.add_argument("--audit-command", help="shell command to use as the dependency audit")
    args = parser.parse_args(argv)
    return main(Path(args.root), args.base, args.audit_command)


if __name__ == "__main__":
    raise SystemExit(cli())
