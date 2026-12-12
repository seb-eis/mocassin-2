#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
#
# Local gate runner. Mirrors the affected CI jobs without spending CI minutes.
# Run the relevant mode on every change branch, and `all --require` before the
# freeze.

set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

# shellcheck disable=SC1091
source tools/gates.env
# shellcheck disable=SC1091
source tools/verify_lock.sh

usage() {
  cat <<'EOF'
Usage: tools/verify.sh [mode] [--require]

Modes:
  all        Code, docs, and policy gates (default; use before the freeze)
  fast       Quick code check (GATE_CODE, lint, and test)
  code       Build, lint, and test
  docs       Documentation build or link check
  policy     Secrets, licence headers, dependencies, and history

Options:
  --require  Fail if a gate listed in REQUIRED_GATES is empty for this mode

Configure gate commands in tools/gates.env. An empty gate is skipped and printed
as [skip]. A skipped gate is not a pass.
EOF
}

mode="all"
require=false

for arg in "$@"; do
  case "$arg" in
    all|fast|code|docs|policy)
      mode="$arg"
      ;;
    --require)
      require=true
      ;;
    *)
      echo "Unknown argument: $arg" >&2
      usage >&2
      exit 2
      ;;
  esac
done

mode_gates() {
  case "$1" in
    all)
      printf '%s\n' GATE_CODE GATE_LINT GATE_TEST GATE_DOCS GATE_SECURITY GATE_DEPENDENCIES GATE_HISTORY
      ;;
    fast|code)
      printf '%s\n' GATE_CODE GATE_LINT GATE_TEST
      ;;
    docs)
      printf '%s\n' GATE_DOCS
      ;;
    policy)
      printf '%s\n' GATE_SECURITY GATE_DEPENDENCIES GATE_HISTORY
      ;;
    *)
      echo "Unknown mode: $1" >&2
      exit 2
      ;;
  esac
}

gate_command() {
  local gate="$1"
  printf '%s' "${!gate:-}"
}

if [[ "$require" == "true" ]]; then
  read -r -a required <<< "${REQUIRED_GATES:-}"
  for gate in "${required[@]}"; do
    if mode_gates "$mode" | grep -qx "$gate"; then
      if [[ "$gate" == "GATE_LINT" || "$gate" == "GATE_TEST" ]] && [[ -n "$(gate_command GATE_CODE)" ]]; then
        continue
      fi
      if [[ -z "$(gate_command "$gate")" ]]; then
        echo "Required gate $gate is not configured in tools/gates.env (mode: $mode)" >&2
        exit 1
      fi
    fi
  done

  if [[ "$mode" == "code" && -z "$(gate_command GATE_CODE)$(gate_command GATE_LINT)$(gate_command GATE_TEST)" ]]; then
    echo "No code gate is configured. Set GATE_CODE, GATE_LINT, or GATE_TEST in tools/gates.env." >&2
    exit 1
  fi
fi

if git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
  echo "== git diff --check =="
  if ! git diff --check; then
    echo "Working tree has whitespace errors. Fix them before continuing." >&2
    exit 1
  fi
  if ! git diff --cached --check; then
    echo "Staged files have whitespace errors. Fix them before continuing." >&2
    exit 1
  fi
fi

# The modes that run the full test suite share one host-wide lock so two agents
# cannot run expensive gates concurrently. docs and policy stay unlocked.
case "$mode" in
  all|fast|code)
    verify_lock_acquire
    verify_lock_install_traps
    ;;
esac

echo "== Local gates: mode=$mode =="
while IFS= read -r gate; do
  command="$(gate_command "$gate")"
  if [[ -z "$command" ]]; then
    printf '[skip] %s (not configured)\n' "$gate"
    continue
  fi
  printf '\n[run] %s\n$ %s\n' "$gate" "$command"
  if ! bash -c "$command"; then
    printf '[fail] %s\n' "$gate" >&2
    exit 1
  fi
  printf '[ok] %s\n' "$gate"
done < <(mode_gates "$mode")

echo
echo "All configured gates in mode '$mode' passed."
