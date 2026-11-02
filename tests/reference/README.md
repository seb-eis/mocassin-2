# Reference and parity assets

This directory holds reference data for statistical parity with the original solver:

- the original commit, compiler, flags, package pins, seeds, and hashes used to produce reference data;
- reference observables for ceria, barium zirconate, and a vehicle/interstitialcy model;
- reduced nightly datasets and checksums;
- benchmark baselines keyed by OS/CPU class/toolchain.

Follow [`dev/docs/specifications/reference-build.md`](../../dev/docs/specifications/reference-build.md) and keep
the gitignored `/workspace/mocassin-original` clone read-only. The original is an oracle, not source to copy.
