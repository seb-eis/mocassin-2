# Spec 29 — Validation, Statistical Parity, Performance, and Hardening

## Purpose

Prove that the reimplementation is scientifically faithful and production-ready. This is not a final bug-fix pass;
it is the formal validation and hardening phase, run continuously from the first KMC/MMC implementation.

## Scope

In scope: reference systems, statistical parity against the original solver, the physics test suite, performance
benchmarks, robustness/fuzzing, cross-platform validation, security and data safety, scientific documentation, and
release gates. Out of scope: new feature implementation and packaging mechanics (spec-31).

### Original reference

- The original archive has no solver tests, symmetry tests, CI, or statistical validation suite.
- Published results and the user guide provide reference systems (ceria, barium zirconate) and formulas.
- The original C solver can be compiled separately as a reference oracle; it is not shipped.

## Design

### 1. Reference systems

Build reproducible fixtures in `tests/reference/`:

| System | Purpose | Key physics |
| --- | --- | --- |
| Reduced ceria | Baseline KMC/MMC | O-vacancy migration, polaron hopping, Ce/O dopings |
| Y-doped BaZrO₃ | Proton/vacancy transport | Hydration dopings, multiple mobile species |
| Vehicle demo | Complex mechanisms | 5-site vehicle, static linkers, unidirectional rules |
| Interstitialcy demo | Complex mechanisms | 5-/7-site push chains |
| Two-state lattice | Analytic | Detailed balance, residence time |
| 1D random walk | Analytic | MSD/diffusion |
| Single charge in field | Analytic | Mobility/conductivity sign |

Each fixture includes:

- project JSON in the new format;
- a parameterization with documented values;
- a package (or build recipe) and its `.msr` results;
- expected observables with sample size and uncertainty;
- the original solver version/commit/flags used for reference values where applicable.

### 2. Statistical parity protocol

For each reference system:

1. Build the same physical model and parameterization in the new format.
2. Run multiple independent seeds (for example 8–32) for both solvers.
3. Compare:
   - mean lattice energy (MMC), acceptance/rejection/skip/blocked fractions;
   - conductivity/mobility versus temperature (Arrhenius prefactor and activation energy);
   - diffusion coefficients and Haven ratio;
   - jump-barrier histograms;
   - particle densities and occupation statistics.
4. Acceptance:
   - intensive quantities within $\max(3\sigma, 2\%)$;
   - transport coefficients within $\max(3\sigma, 5\%)$;
   - distributions via a KS test with an effect-size threshold;
   - no systematic trend across temperatures or dopings.
5. Record raw results, analysis scripts, and a summary in `tests/reference/reports/`.

- The original C solver generates reference data only; it is not a runtime dependency.
- If a discrepancy is found, bisect with a per-cycle trace and a minimal system before changing physics.
- Document every intentional deviation (attempt histograms, per-species transport, origin-based MSD) and validate
  the new quantity independently.

### 3. Physics test suite

Expand the engine tests into a release suite:

- detailed balance for MMC;
- KMC residence time and time step;
- normalization invariance;
- field sign and magnitude;
- pair/cluster/site energy hand calculations;
- mass/charge conservation per accepted step;
- tracker/MSD/diffusion analytic cases;
- conductivity/Nernst–Einstein consistency, per species and total;
- origin-based MSD normalization uses the tracked ensemble count;
- restart/resume equivalence;
- determinism (same seed → same state) on each platform.

### 4. Performance benchmarks

| Scenario | Target |
| --- | --- |
| Ceria 10×10×10 KMC, $10^8$ cycles | At least 80 % of original C per core |
| Ceria 10×10×10 MMC, $10^8$ cycles | At least 80 % of original C per core |
| Context initialization | Under 100 ms |
| Job load/decode | Under 100 ms |
| State write | Under 50 ms for $10^6$ positions |
| 20×20×20 memory | Under 2 GB |
| Package build $10^4$ jobs | Under 10 min and 2 GB |
| CLI evaluate $10^3$ jobs | Under 1 min |

- Criterion benches in `src/rust/benches/`; BenchmarkDotNet for .NET compilation/serialization.
- Store baselines per runner class in `tests/reference/bench/baselines.json`; compare only within the same class
  (OS, CPU class, runtime version).
- When no baseline exists, use a same-machine A/B run and a noise floor before applying the 10 % gate. Never
  compare absolute timings across machines.
- Profile with `perf`, Instruments, or Windows Performance Analyzer; record flamegraphs.
- Optimize only after correctness; keep a performance log per release.
- Regressions above 10 % block release unless an ADR accepts the trade-off.

### 5. Robustness and fuzzing

Fuzz:

- project JSON parser (SharpFuzz);
- `.msl` reader (cargo-fuzz): truncated/oversized blobs, bad indices, bad Zstd, schema versions;
- `.mcs` reader (cargo-fuzz): malformed MessagePack, wrong types, oversized arrays, invalid indices, unsupported
  versions;
- extension config parser (cargo-fuzz);
- `.msr` reader (SharpFuzz/Hypothesis): package-binding mismatch, corrupt blobs, missing rows, wrong hashes;
- job-folder/`solver.json`, event stream, and MMCFE log parsers (SharpFuzz/Hypothesis).

Also:

- Canonical signature vectors pass for C# and Rust; previous-major `.msl`/`.msr` fixtures still read.
- Security cases: path traversal, symlinks, zip-slip, decompression bombs, malicious SQLite pages, and extension
  panic/exception containment.
- Allocation caps and timeouts for parsers.
- Property tests for geometry, supercells, rule generation, and state round-trip.
- Negative tests for every diagnostic/error code.
- No `unsafe` without a `// SAFETY:` comment and a test; run Miri on core crates where feasible.

### 6. Cross-platform validation

- CI matrix: Windows 11, Ubuntu 24.04, macOS 14/15 (arm64 and x64 where available).
- Same package and seed:
  - identical state content (excluding timestamp/runner metadata) on the same platform/build;
  - statistical equivalence across platforms.
- Floating-point checks: no fast-math or FMA contraction that changes results; document compiler flags.
- Path, encoding, and locale tests:
  - non-ASCII project names and paths;
  - invariant numeric parsing;
  - CRLF/LF handling;
  - read-only directories and long paths.
- 3D viewer smoke test on each operating system.

### 7. Security and data safety

- Treat project, package, results, state, job-folder, and event input as untrusted.
- Validate all counts before allocation; cap job/model sizes and Zstd decompression.
- Atomic writes everywhere; never overwrite a valid file on failure.
- Prevent path traversal, symlinks, and zip-slip in collect/deploy/import/extension paths.
- Extensions are opt-in; document the trust boundary, panic containment, and `--no-extensions`.
- `.msr` must match the package signature; mismatches are rejected.
- Dependency vulnerability scan (`cargo deny`, NuGet vulnerability scan) and licence check.
- No telemetry or network calls by default.

### 8. Documentation and scientific sign-off

- `docs/physics/` — formulas, units, conventions, deviations.
- `docs/reference/` — project/package/state schemas, CLI, diagnostics.
- `docs/user-guide/` and `docs/tutorials/` — chapters and worked examples matching the UI.
- `tests/reference/README.md` — how to reproduce parity runs.
- The scientific sign-off checks energy conventions, normalization/time step, tracker semantics, transport formulas, and
  doping/charge compensation.
- A code sign-off checks safety, error handling, and performance.

### 9. Release gates

- All reference systems pass statistical parity.
- All physics, contract, and UI tests pass on three operating systems.
- Fuzzing finds no crash, OOM, or timeout.
- Performance targets are met or deviations accepted.
- No critical or high dependency vulnerabilities.
- The parity matrix has no required item missing.
- Documentation and reference reports are complete.
- The packaging smoke test passes.

## Interfaces and contracts

- Reference fixtures are reproducible from checked-in projects and recorded build commands; reference values name
  the original version/commit/flags.
- Parity compares like with like: same physical model, parameterization, seeds, and analysis definitions.
- Tolerances are pre-registered in the parity protocol; changing a tolerance requires a documented rationale.
- Benchmarks are compared only within a runner class; cross-machine absolute timings are never a gate.
- Fuzz targets consume the same readers as production and enforce allocation/time caps.
- Contract fixtures cover current and previous major formats according to the compatibility policy.
- Security checks treat every external file as hostile input and fail closed.

## Acceptance criteria

- Ceria KMC/MMC pass parity at 773 K and 1073 K within tolerances.
- Barium zirconate hydration/transport passes parity.
- Vehicle and interstitialcy mechanisms produce the expected rule sets and statistics.
- The rule/direction split is verified against the parity matrix: SG225 ceria and orthorhombic rotational directions compile to abstract `(collection, state0)` rules with direction-specific movement/field behavior and no spurious `CMP004`.
- Analytic tests pass exactly or within tolerance.
- Performance is within 20 % of C per core on the reference hardware.
- $10^4$-job builds and $10^3$-job evaluations meet budgets.
- Manifest-generated contract checks are current and all three readers agree.
- Fuzzing and negative tests are clean.
- Three-OS CI is green; WCAG 2.2 AA and manual screen-reader checks pass.
- Current and previous major `.msl`/`.msr` fixtures read successfully; `.mcs` rejects old major versions.
- Scientific sign-off is recorded.

## Test strategy

| Test | Assertion |
| --- | --- |
| Acceptance coverage check | Every critical interface in the quality strategy has a real-object acceptance test |
| Test-double check | Remaining fakes are limited to process/UI/time/failure-injection boundaries |
| Parity | Mean, $\sigma$, $D$, and histograms within tolerance |
| Arrhenius | Prefactor and activation energy match reference |
| Determinism | Same seed → same state per platform |
| Cross-platform | Statistical equivalence |
| Python reader | pytest fixture parity with .NET and Rust |
| Contract manifest | Generated schemas/constants current; DTO drift check passes |
| Signature vectors | C# and Rust reproduce canonical projection digests |
| Results store | `.msr` package binding, hash verification, previous-major fixture |
| Job contracts | `solver.json`, events, and `mmcfe.db` fixtures parse in .NET and Python |
| Security | Path traversal, symlink, zip-slip, decompression, extension failure |
| Fuzz | No panic, OOM, or timeout |
| Performance | Benchmarks within targets |
| Locale/path | Non-ASCII, read-only, and long paths |

## Dependencies

- Depends on specs 16–22 for the solver, state, CLI, reader/evaluation, analysis, and Python API.
- Uses the quality strategy and parity matrix in [`quality-strategy.md`](quality-strategy.md) and
  [`parity-matrix.md`](parity-matrix.md).
- Uses the format compatibility policy in
  [`../adr/0013-format-compatibility-and-api-versioning.md`](../adr/0013-format-compatibility-and-api-versioning.md).
- Constrains spec-30 (published validation results) and spec-31 (release gates and smoke tests).
- Open question: acceptable tolerance changes require a documented rationale; they are not silently relaxed.

## Risks

| Risk | Mitigation |
| --- | --- |
| Late parity failures | Run parity continuously from the first engine |
| Statistical false positives | Multiple seeds, effect sizes, pre-registered tolerances |
| Performance regressions | Benchmarks per change/release and profiling |
| Fuzz findings late | Start fuzzing with the readers and run nightly |
| Scientific disagreement | Written conventions and independent review |
| Cross-machine benchmark noise | Runner-class baselines and same-machine A/B runs |
| Security regression | Fail-closed parsing, caps, dependency vulnerability scan, and adversarial fixtures |
