# Result State File (`.mcs`)

`.mcs` is the neutral, versioned MessagePack state document written by `mocassin-sim` (spec 18 v1). It carries
`format: "mocassin.mcs"`, `formatVersion: 1`, metadata, the lattice byte array, per-particle counters, and for KMC
the global/mobile/static trackers, live mobile mapping, and jump statistics. `energySamples` and optional
`particlePositions` are also supported. MMC documents omit or empty KMC fields and have zero simulated time and
unit normalization factors.

The `.NET` `Mocassin.Results.State.McsReader` opens a state read-only through a bounded MessagePack pre-scan
(default caps: 4 GiB total, CLR single-array limit for one array/bin, depth 8), rejects duplicate keys, trailing
bytes, oversized declared arrays, and malformed or non-finite values before allocation, and validates all v1
semantic rules from `data-contracts` §4.5. Failures are typed `McsReaderException`/`RES001` (format, version,
decode, size) or `RES002` (semantic validation). When a state comes from `.msr`, the recorded SHA-256 is checked
before decoding.

Canonical state fixtures are `tests/contracts/state-v1.mcs` and `state-v1-mmc.mcs` with their safe JSON
summaries; they are synthetic reader fixtures and are not paired with a package. Real solver states for Step 20
acceptance are in `tests/contracts/job-folder/` and `tests/contracts/package-v1.msr`.
