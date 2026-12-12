# SPDX-License-Identifier: MIT
"""Tests for the host-wide full-gate lock used by tools/verify.sh."""

from __future__ import annotations

import os
import signal
import subprocess
import tempfile
import time
import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
HELPER = REPO / "tools" / "verify_lock.sh"
WAITING = "Waiting for another full gate"


class VerifyLockTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.lock_path = Path(self._tmp.name) / "mocassin-verify.lock"
        self.base_env = os.environ.copy()
        self.base_env["MOCASSIN_VERIFY_LOCK"] = str(self.lock_path)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def env(self, fallback: bool) -> dict[str, str]:
        env = self.base_env.copy()
        if fallback:
            env["MOCASSIN_VERIFY_LOCK_FORCE_FALLBACK"] = "1"
        else:
            env.pop("MOCASSIN_VERIFY_LOCK_FORCE_FALLBACK", None)
        return env

    def helper(
        self, fallback: bool, *args: str, timeout: float = 10
    ) -> subprocess.CompletedProcess[str]:
        return subprocess.run(
            ["bash", str(HELPER), *args],
            env=self.env(fallback),
            text=True,
            capture_output=True,
            timeout=timeout,
        )

    def test_mutual_exclusion_and_release(self) -> None:
        for fallback in (False, True):
            with self.subTest(fallback=fallback):
                marker = Path(self._tmp.name) / f"release-{fallback}"
                marker.unlink(missing_ok=True)
                holder = subprocess.Popen(
                    ["bash", str(HELPER), "hold-until", str(marker)],
                    env=self.env(fallback),
                    text=True,
                    stdout=subprocess.PIPE,
                    stderr=subprocess.PIPE,
                )
                waiter = None
                try:
                    self.assertIsNotNone(holder.stdout)
                    self.assertEqual(holder.stdout.readline().strip(), "acquired")
                    waiter = subprocess.Popen(
                        ["bash", str(HELPER), "run", "sh", "-c", "echo waiter-acquired"],
                        env=self.env(fallback),
                        text=True,
                        stdout=subprocess.PIPE,
                        stderr=subprocess.PIPE,
                    )
                    self.assertIsNotNone(waiter.stderr)
                    # The line is printed only after a failed non-blocking attempt,
                    # so reading it proves the second gate observed the lock.
                    self.assertIn(WAITING, waiter.stderr.readline())
                    self.assertIsNone(waiter.poll(), "the second gate ran while the first held the lock")
                    marker.touch()
                    holder.wait(timeout=10)
                    out, _ = waiter.communicate(timeout=10)
                    self.assertEqual(waiter.returncode, 0)
                    self.assertIn("waiter-acquired", out)
                    self.assertEqual(holder.returncode, 0)
                finally:
                    if waiter is not None and waiter.poll() is None:
                        waiter.terminate()
                        waiter.communicate(timeout=10)
                    if holder.poll() is None:
                        holder.terminate()
                    holder.communicate(timeout=10)
                # The helper released the lock on exit.
                again = self.helper(fallback, "run", "sh", "-c", "echo again")
                self.assertEqual(again.returncode, 0)
                self.assertIn("again", again.stdout)

    def test_release_after_failure(self) -> None:
        for fallback in (False, True):
            with self.subTest(fallback=fallback):
                failed = self.helper(fallback, "run", "sh", "-c", "exit 7")
                self.assertEqual(failed.returncode, 7)
                free = self.helper(fallback, "run", "sh", "-c", "exit 0")
                self.assertEqual(free.returncode, 0)

    @unittest.skipUnless(os.name == "posix", "interrupt delivery uses POSIX process groups")
    def test_release_after_interrupt(self) -> None:
        for fallback in (False, True):
            with self.subTest(fallback=fallback):
                ready = Path(self._tmp.name) / f"ready-{fallback}"
                ready.unlink(missing_ok=True)
                holder = subprocess.Popen(
                    ["bash", str(HELPER), "run", "sh", "-c", f"touch {ready}; sleep 30"],
                    env=self.env(fallback),
                    text=True,
                    stdout=subprocess.PIPE,
                    stderr=subprocess.PIPE,
                    start_new_session=True,
                )
                try:
                    deadline = time.monotonic() + 10
                    while not ready.exists() and holder.poll() is None:
                        self.assertLess(time.monotonic(), deadline, "the holder did not acquire the lock")
                        time.sleep(0.05)
                    self.assertTrue(ready.exists(), "the holder did not acquire the lock")
                    # A terminal interrupt reaches the whole foreground group, so
                    # the gate child and the wrapper both receive the signal.
                    os.killpg(os.getpgid(holder.pid), signal.SIGTERM)
                    holder.communicate(timeout=10)
                    self.assertNotEqual(holder.returncode, 0)
                finally:
                    if holder.poll() is None:
                        os.killpg(os.getpgid(holder.pid), signal.SIGTERM)
                        holder.communicate(timeout=10)
                free = self.helper(fallback, "run", "sh", "-c", "exit 0")
                self.assertEqual(free.returncode, 0)

    def test_fallback_reclaims_a_stale_owner(self) -> None:
        lock_dir = Path(f"{self.lock_path}.d")
        lock_dir.mkdir()
        host = subprocess.run(
            ["hostname"], text=True, capture_output=True, check=True
        ).stdout.strip()
        (lock_dir / "owner").write_text(
            f"stale-token 2147483647 {host} {int(time.time())}\n", encoding="utf-8"
        )

        result = self.helper(True, "run", "sh", "-c", "echo reclaimed", timeout=5)

        self.assertEqual(result.returncode, 0)
        self.assertIn("reclaimed", result.stdout)
        self.assertIn("Removing stale full-gate lock", result.stderr)
        self.assertFalse(lock_dir.exists())


if __name__ == "__main__":
    unittest.main()
