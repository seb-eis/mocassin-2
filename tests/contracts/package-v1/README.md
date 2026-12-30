# Step 20 results fixture (`package-v1`)

This directory documents the current real-writer/real-solver results fixture:

| Path | SHA-256 | Notes |
| --- | --- | --- |
| `tests/contracts/package-v1.msl` | `3d2571313ae769e6dc27d9c585be55a867255686c7579e9c81cddba3fc4e33d7` | `.msl` v1 built by the real .NET writer from `package-v1-source.mocprj` (4 jobs) |
| `tests/contracts/package-v1.msr` | `269f3f335a1e571979ce55f31f13f17f6334ac657e83d41126d0c13210d66b4a` | `.msr` written by the real collector with `--dir tests/contracts/job-folder` |
| `tests/contracts/package-v1.sha256` | — | `sha256sum` line for `package-v1.msl` |
| `tests/contracts/job-folder/0000-0999/` | see solver output hashes in the provenance below | ADR 0019 sharded solver output for jobs 1–4 |

## Source project and jobs

`package-v1-source.mocprj` is derived from the ceria sample with the low-barrier parameterization template
(site `U1`, particle `O2-`, `0.1 eV`, rebased to the source project's compiled model signature) and four
short jobs in one job template:

| Job id | Collection | Kind | State | Purpose |
| ---: | --- | --- | --- | --- |
| 1 | `kmc-short` | KMC | `0001-run.mcs` | Real KMC state/result acceptance, transport, correlation, static/jump/coordination evaluation |
| 2 | `mmc-normal` | MMC | `0002-run.mcs` | Real normal MMC state acceptance (zero simulated time, no trackers) |
| 3 | `mmcfe-nostate` | MMC + `mmcfe` extension | none (`--no-state`) | State-less MMCFE acceptance (`PrimaryState == null`) |
| 4 | `mmcfe-nosaving` | MMC + `mmcfe` extension + `noSaving` | none | Authored-`NoSaving` state-less MMCFE acceptance |

The `mmcfe` extension config is the small positive schedule
`{"alphaCount":1,"alphaMin":0.0,"alphaMax":1.0,"relaxCycles":1,"logCycles":2,"histogramSize":4,"histogramRange":10.0}`.
Jobs 1–2 use `writeOutCount=0`, `timeLimitSeconds=8`, and short `targetMcsp` values so the fixture generation is
fast. Job 1 stdout is the full solver log (about 753 KB); job 2 stdout is about 509 KB; job 3/4 stdout is small.

## Generation commands

```sh
dotnet run --project src/dotnet/Mocassin.Cli -c Release -- \
  build tests/contracts/package-v1-source.mocprj -o tests/contracts/package-v1.msl

src/rust/target/release/mocassin-sim --db tests/contracts/package-v1.msl --job 1 --io-root tests/contracts/job-folder
src/rust/target/release/mocassin-sim --db tests/contracts/package-v1.msl --job 2 --io-root tests/contracts/job-folder
src/rust/target/release/mocassin-sim --db tests/contracts/package-v1.msl --job 3 --io-root tests/contracts/job-folder --extension builtin:mmcfe --no-state
src/rust/target/release/mocassin-sim --db tests/contracts/package-v1.msl --job 4 --io-root tests/contracts/job-folder --extension builtin:mmcfe
dotnet run --project src/dotnet/Mocassin.Cli -c Release -- \
  collect tests/contracts/package-v1.msl --dir tests/contracts/job-folder
sha256sum tests/contracts/package-v1.msl > tests/contracts/package-v1.sha256
```

The solver writes ADR 0019 shard `0000-0999/` files for prefix width 4. Jobs 3 and 4 intentionally have no
`.mcs` file (job 3 uses `--no-state`; job 4 carries the authored `noSaving` flag). `state-v1.mcs` and
`state-v1-mmc.mcs` remain synthetic reader fixtures and are not paired with this package.

## Observed state hashes

- `0001-run.mcs`: `78b1e5286db4b1ecfe3e50f6cf8cd3635792f4b9b3a32e3fe956c7a540723955`
- `0002-run.mcs`: `87510e97491fa893135f8f5b267791c2c29fe1496e4677c9cd716dc626fb56c2`
- `0003-mmcfe.db`: `620189ad0b806e1e7c161d4fe3cf487969b063efb1e31657f550a45257d23996`
- `0004-mmcfe.db`: `fb9b373f40b1afe26503d11fe0588435e036b80195fe362a6b03c544e16a67c6`

Package bytes, solver logs, timestamps, and `.msr` bytes are observations of the real toolchain; regenerate with
the commands above and record any changed hashes in the commit message.
