#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
#
# Install the repository git hooks. Hooks run per clone, so every checkout runs
# this once. Idempotent.

set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

if ! git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
  echo "Not a git repository: $ROOT" >&2
  exit 2
fi

if [[ ! -d .githooks ]]; then
  echo "Missing .githooks directory: $ROOT" >&2
  exit 2
fi

chmod +x .githooks/pre-commit .githooks/commit-msg
git config core.hooksPath .githooks

echo "Installed git hooks from .githooks (core.hooksPath=.githooks)."
echo "See dev/docs/process/reviews.md for the rules they guard."
