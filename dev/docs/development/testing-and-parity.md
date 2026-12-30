# Testing and Parity

This page summarizes the implemented testing approach. The full strategy is in
[Quality strategy](../specifications/quality-strategy.md); the release checklist is in
[Parity matrix](../specifications/parity-matrix.md).

## Testing trophy

| Layer | Relative effort | Typical tools |
| --- | --- | --- |
| Contract / acceptance | Highest | xUnit, Rust integration tests, pytest, manifest fixtures |
| Property / invariant | High | FsCheck, `proptest`, Hypothesis |
| Golden / toy integration | High | xUnit + CLI + Rust + SQLite |
| Unit | Selective | xUnit, Rust `#[test]`, pytest |
| UI (headless) | Moderate | Avalonia headless tests |
| Statistical / performance | Nightly / release | Custom harness, Criterion, BenchmarkDotNet |

A test that only proves a private helper was called is replaced by a test of the observable result. Every bug fix
adds a regression test; every scientific change adds a physics or parity test.

## Mocks and fakes

Mocks and fakes are allowed at true process, OS, UI, network, or time boundaries, and for failure injection. They
are not allowed for domain objects, compilers, symmetry, energy/evaluation code, package writers/readers, or
SQLite. Prefer real temporary directories and real files produced by the real writers.

## Fixtures

- Real models first: ceria, yttrium-doped barium zirconate, and vehicle/interstitialcy systems.
- Generated toy data for breadth, with the seed in failure output.
- `.msl` and `.mcs` fixtures are produced by the real writers, never hand-authored binary.
- Fixtures are versioned, small, deterministic, and regenerable with a recorded command.
- `tests/contracts/` holds cross-language fixtures; `tests/reference/` holds parity and benchmark assets.

### Contract fixtures

The checked-in `.msl` packages and their extracted payloads are the cross-language contract artifacts. `msl-v1`
is the canonical v1 package; `amend-1-net10` is the byte-fixed pre-.NET 11 compatibility package that the current
reader must keep reading; the populated, C-centered, multi-centre, and pre-expansion-map packages exercise
parameterization, MMC, cross-bucket jump mapping, and fail-closed cluster-code paths. Each fixture carries its
canonical `package-summary-v1` projection and a regeneration command, except the explicitly byte-fixed
compatibility package. The canonical summary is the golden; compressed bytes are recorded by SHA-256 and compared
only as an observation, because a runtime patch may change them without changing logical content.

Projection vectors under `tests/contracts/projections/` and `tests/contracts/signature-vectors.json` freeze the
canonical MessagePack layouts and digests. Rust decodes each vector with a strict fixed-width reader and
re-encodes with the production projection functions. RNG vectors freeze seed derivation, draws, bounded draws,
forks, and the `RngStateV1` round-trip.

## Test tiers

| Tier | Contents | Target |
| --- | --- | --- |
| PR-fast | Unit, property, contract checks, one tiny end-to-end run | 5–10 minutes |
| PR-medium | More model variants, cross-language fixtures, manifest drift | 20 minutes |
| Nightly | Reduced-sample parity, long runs, fuzzing, benchmarks | No wall-clock gate |
| Release | Full parity, stress, packaging, upgrade tests, manual GUI checklist | Release gate |

PR-fast tests must not depend on nightly-only assets.

## Validation and diagnostics

- The `ProjectValidationPipeline` runs load → model → cross-domain → feasibility and never runs build-stage checks
  in `validate`; build stages are gated by `RunBuildStage`.
- Validation never mutates the project; model and document hashes are unchanged after success, failure, or
  cancellation.
- `DiagnosticCatalog` is the stable code registry. Assembly-local tests prove every public Core constant and
  every internal Symmetry constant is registered exactly once, the composed catalog is the union plus package
  codes, every catalog code is documented, and no duplicate or undocumented code exists.
- Every emitted diagnostic has a real invalid fixture or focused test with severity, `ModelPath`, and hint.
- Diagnostics are sorted by severity, code, domain, object ID, property, and message. Exact duplicate
  `(code, path, message)` triples are removed.
- `ENM018` does not cascade after a path-resolution error. `SIM038`–`SIM041` cover buildability and hard
  feasibility limits.
- `validation-v1` JSON is schema-checked, including load-failure reports with `null` identity fields; exit codes
  distinguish valid, warning-as-error, parse failure, usage, and I/O failure.
- Statistics are `null` only when not requested, after a load failure, after a model-stage error, or after a
  failed preview; feasibility/budget errors can coexist with non-null statistics.
- Ceria validation targets `< 200 ms` without statistics and `< 2 s` with statistics.

## Compilation

- The compiler is tested against real projects and the real symmetry, transition, energy, and simulation
  services: no mocks for symmetry, energy sampling, transition paths, or compiled tables.
- Golden compiled models for ceria, barium zirconate, and vehicle/interstitialcy record P1 counts, reference-site
  pair tables (ceria: one stable Ce–O table across 12 directed P1 shells and one unstable table across 24 P1
  copies; barium zirconate: four achiral tables), cluster tables, rule state triplets, tracker mappings, intent,
  and signatures.
- Brute-force oracles cover P1 expansion, pair shells/multiplicities, reference-site shell grouping, chiral
  linking/self-inverse achiral shells, cluster canonicalization, and rule conservation. Compiled pair/cluster
  counts are cross-checked against the energy preview service, and stable tables are asserted symmetric under
  particle exchange.
- Property tests assert dense indices, unique `state0` per collection, reachable directions/rules, tracker
  mapping consistency, and mass/charge conservation.
- Determinism tests compile twice and compare canonical JSON and signatures; Ubuntu is automatic, Windows and
  macOS are manual golden gates.
- Cache tests use a recording cache and edit one domain at a time to prove the invalidation graph without
  asserting private call counts, including active-transition-set changes versus runtime-settings-only edits.
- Cancellation and performance tests cover the ceria sample (`< 1 s`) and a 10k-position model (`< 30 s`,
  `< 2 GiB`).
- Every `CMP` code has an emission test, catalog completeness check, and documentation-drift check.

## Statistical parity

Reference observables are compared with the original solver using confidence intervals or Welch's t-test and
distribution tests. Bit-exact trajectories are not required. Reference builds record the original commit,
compiler, flags, package pins, seeds, and hashes; the original checkout is treated as a read-only oracle. The
reference systems and tolerances are in [Quality strategy §9.6](../specifications/quality-strategy.md#96-statistical-parity-with-the-original).

Parity comparisons must account for the documented solver deviations (quality strategy §9.6 and the owning
specifications): the KMC `nu_max` frequency pre-check denominator differs from the original when the job cap
overrides the simulation maximum (spec-16 §12); MMC's no-draw `Δ <= 0` acceptance, pre-rule identical/same-position
shortcut, active sliding break interval/guards, and `writeOutCount` save cadence differ from the original (spec-17
§9); the `useFastExp` kernel is not the original `FastExp32RmsError` (spec-15 §8); and the static tracker layout is
dense rather than sparse (spec-18). Each parity run records these settings; parity tests do not compare draw-by-draw
RNG streams or checkpoints that a recorded deviation intentionally changes, and a statistical difference outside the
recorded deviations is a release blocker rather than a waiver.
