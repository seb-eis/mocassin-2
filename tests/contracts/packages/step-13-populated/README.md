# Step 13 populated `.msl` fixture

This directory holds a real-writer `.msl` v1 package with populated pair and cluster tables and both simulation
kinds. It is the populated/MMC acceptance fixture for the Rust reader and mapping code.

## Files

| File | Size | Notes |
| --- | ---: | --- |
| `step-13-populated.msl` | 98,304 bytes | immutable SQLite package; SHA-256 `1c5080bafa8326d8c21c8c43b772bbd58421a727d9abe28f6f25d71efef77e61` |
| `step-13-populated.sha256` | — | `sha256sum` line for the package |
| `package-summary-v1.json` | 2,710 bytes | canonical inspector projection (data contracts §3.5) |
| `payloads/model-1.bin` | 6,269 bytes | raw model MessagePack with direction `node_displacements`; the singleton cluster table carries `code_expansions: nil` |
| `payloads/lattice-1.bin` | 85 bytes | raw lattice MessagePack (both jobs share it) |
| `payloads/job-1.bin` | 446 bytes | raw KMC job MessagePack |
| `payloads/job-2.bin` | 447 bytes | raw MMC job MessagePack |
| `payloads/index.json` | 1,530 bytes | kind, id, compressed/raw size and SHA-256 for every payload |

The package has one model, one lattice, and two jobs (`1` KMC, `2` MMC), `format_version = 1`,
`application_id = MOCS`, `user_version = 1`, no `results` table, and no `-wal`/`-shm` sidecar. The model has
4 particles (`∅`, `O`, `Vc`, `H`), 3 P1 positions, 4 pair tables, 1 cluster table, 2 collections, and 4 abstract rules;
the lattice is 2×2×2 with 24 particles. The extended O2 particle set `{O, Vc, H}` gives the package a
**non-trivial per-node mask difference**: at node 0 of the KMC collection the forward direction (O1,
`{O, Vc}`) does not admit `H`, while the reverse direction (O2, `{O, Vc, H}`) does; the MMC collection has
the same difference at nodes 0 and 1.

- **Model signature:** `ace7af294fc7606d911a3667d7d3f309080d339cd56e56b21de2cad6480d4c0f`
- **Model identity:** `9c163bea0157f14fba32fdf97fe7aa8d5d875f8b84e2584a3e4e1aad48e53c84`
- **Lattice signature:** `7cf2b1a1fb122d6f733d5c75e995c067c1a196afa8d017755c7369568e127f5e`

The cluster table has twelve singleton orbits, so the amendment-2 writer emits `code_expansions: nil`. The
fixture was regenerated for the transition rule/direction split, the pair-geometry representative-offset
correction, and reference-site pair reduction: the model has 4 abstract rules, directions carry
`node_displacements`, multi-image pair shells record their sampled shell representative offset, symmetry-equivalent
P1 pair shells share one reference-site table (4 pair tables instead of 6), and the canonical summary/model/lattice
signatures differ from the pre-correction fixture.

## Provenance

- **Source project:** `samples/step-13-populated/step-13-populated.mocprj` (a small P1 ceria-derived mechanism
  with stable/unstable oxygen environments, a three-site migration-edge cluster, one KMC migration simulation,
  one MMC O/V exchange simulation, an extended O2 particle set that creates the per-node mask difference, and a
  two-collection job template at 2×2×2).
- **Build path:** `ProjectJson` → `ModelCompiler` → `ParameterizationService` → `JobTemplateExpander` →
  `SupercellGenerator` → `SimulationPackageWriter`, with `PackageBuildOptions` defaults and
  `created_utc = 2026-11-20T00:00:00Z`.
- **Request:** `PackageBuildRequest(<path>, 018f4c9a-7f6b-7c3a-9d2e-0000000020a0, "all", 2026-11-20T00:00:00Z)`.
- **Toolchain:** .NET SDK 11.0.100 / runtime 11.0.0, in-box Zstandard, default compression level 3.

## Regeneration

Do not hand-edit the package or the payloads. Regenerate with the real writer:

```sh
MOCASSIN_REGENERATE_POPULATED_FIXTURE=1 \
  dotnet test src/dotnet/Mocassin.Results.Tests/Mocassin.Results.Tests.csproj -c Release \
  --filter "FullyQualifiedName~RegeneratePopulatedPackageFixture"
```

The command rebuilds the package, the `package-summary-v1` golden, the SHA-256 line, and the extracted payloads.
`PopulatedPackageFixtureTests` then verifies the package, compares the summary, checks the payload index, and
rebuilds once more to prove the logical content is reproducible. Package bytes are a writer+runtime artifact;
signatures and the canonical summary are the logical contract.

## Fixture properties

The fixture carries the **non-trivial per-node mask difference** the Step 13 design requires (see the shape
above). The **translation-equivalent start mapping** is carried by the separate real-writer
[`step-13-centered`](../step-13-centered/README.md) fixture, derived from the Step 08 C-centered sample after
the compiler fix `1f5b473`; that package has cross-bucket `jump_mapping` entries and also carries a per-node mask
difference. Keeping this populated fixture separate preserves its KMC/MMC and populated pair/cluster coverage
without weakening either property.

The reader acceptance for an equivalent-start bucket is also covered by the synthetic
`a_direction_may_be_mapped_into_another_start_bucket` test and the collection-union tests in
`src/rust/crates/mocassin-msl/src/map/tests/`. Step 16 consumes the `step-13-centered` package for its exact
per-direction check.

The fixture covers the populated pair/cluster tables, both simulation kinds, the real-writer payload and
signature paths, and the MMC validation rules.
