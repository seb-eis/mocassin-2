# mocassin-state

The neutral MessagePack `.mcs` state document for MOCASSIN.

This crate owns the version-1 wire schema (`McsState` and its nested types), the canonical `rmp-serde` reader and
writer, semantic validation, `McsBinding`, and the atomic file writer from spec 18A. It does not depend on the
solver or any engine; `mocassin-solver::state` maps live KMC/MMC snapshots into this document.

- Reader input cap: 4 GiB by default.
- Writer encoded-size cap: 3.5 GiB by default.
- The writer uses a target-directory temp file, flush/fsync, optional `.bak`, and an atomic rename; a failed
  write never leaves a partial target.
- Reader validation includes KMC `prerunGoal <= totalGoal`; `globalTrackerIndex` identifies a jump-statistics
  entry (array order is not significant), and an empty `jumpStatistics` array is valid for `noJumpLogging` or a
  model with zero global trackers.
- The summary fixture format in `tests/contracts/state-v1.json` is the safe metadata subset and never contains the
  seed-sensitive `rngState`.
