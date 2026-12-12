#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
#
# Host-wide lock for the expensive gate modes in tools/verify.sh.
#
# Source this file to use verify_lock_acquire and verify_lock_release. Run it
# directly to exercise the lock from tools/tests/test_verify_lock.py:
#
#   tools/verify_lock.sh run <command> [args...]
#   tools/verify_lock.sh hold-until <marker-file>
#
# The lock path is global across worktrees. Override it with
# MOCASSIN_VERIFY_LOCK and force the portable fallback with
# MOCASSIN_VERIFY_LOCK_FORCE_FALLBACK=1.

VERIFY_LOCK_PATH="${MOCASSIN_VERIFY_LOCK:-${TMPDIR:-/tmp}/mocassin-verify.lock}"
VERIFY_LOCK_HELD=false
VERIFY_LOCK_KIND=""
VERIFY_LOCK_TOKEN=""
VERIFY_LOCK_STALE_SECONDS="${MOCASSIN_VERIFY_LOCK_STALE_SECONDS:-3600}"

# flock is preferred: the kernel releases it when the process dies, so a
# killed gate cannot leave the host locked. Without flock (macOS, Git Bash),
# use an atomic directory with an owner file and stale-owner recovery.
_verify_lock_use_flock() {
  [[ "${MOCASSIN_VERIFY_LOCK_FORCE_FALLBACK:-0}" != "1" ]] && command -v flock >/dev/null 2>&1
}

_verify_lock_hostname() {
  hostname 2>/dev/null || echo unknown
}

_verify_lock_owner_is_stale() {
  local dir="$1"
  local owner="$dir/owner"
  local token="" pid="" host="" started=""
  local now="" modified="" age=""

  if [[ -r "$owner" ]]; then
    # A partially written owner file is retried on the next poll.
    if read -r token pid host started <"$owner" && [[ -n "$token" && -n "$pid" && -n "$host" ]]; then
      if [[ "$host" == "$(_verify_lock_hostname)" ]]; then
        if kill -0 "$pid" 2>/dev/null; then
          return 1
        fi
        return 0
      fi
      # An owner on another host cannot be checked; treat it as live.
      return 1
    fi
  fi

  # No usable owner: only reclaim after a generous age.
  now="$(date +%s 2>/dev/null || true)"
  modified="$(stat -c %Y "$dir" 2>/dev/null || stat -f %m "$dir" 2>/dev/null || true)"
  if [[ -n "$now" && -n "$modified" ]]; then
    age=$((now - modified))
    if ((age >= VERIFY_LOCK_STALE_SECONDS)); then
      return 0
    fi
  fi
  return 1
}

_verify_lock_owner_token() {
  local owner="$1/owner"
  local token=""
  [[ -r "$owner" ]] || return 1
  read -r token _ <"$owner" || true
  [[ -n "$token" ]] || return 1
  printf '%s\n' "$token"
}

_verify_lock_write_owner() {
  local dir="$1"
  printf '%s %s %s %s\n' "$VERIFY_LOCK_TOKEN" "$$" "$(_verify_lock_hostname)" \
    "$(date +%s 2>/dev/null || echo 0)" >"$dir/owner" 2>/dev/null || true
}

verify_lock_acquire() {
  if [[ "$VERIFY_LOCK_HELD" == "true" ]]; then
    return 0
  fi

  if _verify_lock_use_flock; then
    if ! exec 9>"$VERIFY_LOCK_PATH"; then
      echo "Cannot open the full-gate lock file at $VERIFY_LOCK_PATH." >&2
      return 1
    fi
    if ! flock -n 9; then
      echo "Waiting for another full gate (lock: $VERIFY_LOCK_PATH)..." >&2
      flock 9
    fi
    VERIFY_LOCK_HELD=true
    VERIFY_LOCK_KIND=flock
    return 0
  fi

  local dir="${VERIFY_LOCK_PATH}.d"
  local parent
  parent="$(dirname "$dir")"
  if [[ ! -d "$parent" || ! -w "$parent" ]]; then
    echo "Cannot create the full-gate lock directory in $parent." >&2
    return 1
  fi

  if ! mkdir "$dir" 2>/dev/null; then
    echo "Waiting for another full gate (lock: $dir)..." >&2
    while ! mkdir "$dir" 2>/dev/null; do
      if _verify_lock_owner_is_stale "$dir"; then
        local stale_token
        stale_token="$(_verify_lock_owner_token "$dir" || true)"
        echo "Removing stale full-gate lock at $dir." >&2
        # Re-check and move atomically; only reclaim the owner observed stale.
        if [[ -n "$stale_token" ]]; then
          if _verify_lock_owner_is_stale "$dir" && mv "$dir" "$dir.stale.$$" 2>/dev/null; then
            if [[ "$(_verify_lock_owner_token "$dir.stale.$$" || true)" == "$stale_token" ]]; then
              rm -rf "$dir.stale.$$"
            else
              # A new holder took the directory between the check and the move.
              mv "$dir.stale.$$" "$dir" 2>/dev/null || rm -rf "$dir.stale.$$"
            fi
          fi
        elif mv "$dir" "$dir.stale.$$" 2>/dev/null; then
          rm -rf "$dir.stale.$$"
        fi
        continue
      fi
      sleep 1
    done
  fi

  # Record the owner immediately: an interrupt after this point is released by
  # the trap, and a hard kill is recovered by the stale-owner check.
  VERIFY_LOCK_HELD=true
  VERIFY_LOCK_KIND=mkdir
  VERIFY_LOCK_TOKEN="$$-$(date +%s 2>/dev/null || echo 0)-$RANDOM"
  _verify_lock_write_owner "$dir"
}

verify_lock_release() {
  if [[ "$VERIFY_LOCK_HELD" != "true" ]]; then
    return 0
  fi
  case "$VERIFY_LOCK_KIND" in
    flock)
      flock -u 9 2>/dev/null || true
      exec 9>&- 2>/dev/null || true
      ;;
    mkdir)
      local dir="${VERIFY_LOCK_PATH}.d"
      # Do not delete a directory a later holder created after a false stale
      # verdict; only remove the one carrying this process's token.
      if [[ "$(_verify_lock_owner_token "$dir" || true)" == "$VERIFY_LOCK_TOKEN" ]]; then
        rm -rf "$dir" 2>/dev/null || true
      fi
      ;;
  esac
  VERIFY_LOCK_HELD=false
  VERIFY_LOCK_KIND=""
  VERIFY_LOCK_TOKEN=""
}

verify_lock_install_traps() {
  trap 'verify_lock_release' EXIT
  trap 'exit 130' INT
  trap 'exit 143' TERM
  trap 'exit 129' HUP
}

_verify_lock_main() {
  set -euo pipefail
  case "${1:-}" in
    run)
      shift
      if [[ "$#" -eq 0 ]]; then
        echo "usage: tools/verify_lock.sh run <command> [args...]" >&2
        exit 2
      fi
      verify_lock_acquire
      verify_lock_install_traps
      local status=0
      "$@" || status=$?
      verify_lock_release
      trap - EXIT INT TERM HUP
      exit "$status"
      ;;
    hold-until)
      shift
      if [[ "$#" -ne 1 ]]; then
        echo "usage: tools/verify_lock.sh hold-until <marker-file>" >&2
        exit 2
      fi
      verify_lock_acquire
      verify_lock_install_traps
      printf 'acquired\n'
      while [[ ! -e "$1" ]]; do
        sleep 0.05
      done
      ;;
    *)
      echo "usage: tools/verify_lock.sh run <command> [args...] | hold-until <marker-file>" >&2
      exit 2
      ;;
  esac
}

if [[ "${BASH_SOURCE[0]}" == "$0" ]]; then
  _verify_lock_main "$@"
fi
