# Spec 22 — Python Analysis API

## Purpose

Let scientists use Python for routine post-processing without the .NET API or GUI. The `mocassin-analysis`
package reads the MessagePack `.mcs` format and `.msr` results store, exposes raw arrays, and provides a small set
of well-tested helpers for common evaluations across one or many simulations.

The package is deliberately not a second full evaluation framework; it is a minimal, stable reader plus a handful
of high-value helpers.

## Scope

In scope: a read-only Python package, `.mcs`/`.msr` readers, schema validation and typed errors, single-file
helpers, multi-file grouping/aggregation, pytest coverage, and mkdocstrings API docs inside the Zensical site. Out
of scope: writing files, model loading, plotting, advanced statistics, and GUI integration.

### Original reference

- The original analysis workflow was .NET/F#-centric; Python was used mainly for HPC orchestration and collection,
  not for reading `.mcs`.
- The original `.mcs` was a raw native buffer with no magic, version, or checksum, making independent Python
  parsing impractical.
- The new MessagePack `.mcs` is self-describing and carries cell vectors, particle charges/symbols/vacancy flags,
  temperature, and field metadata needed for basic analysis.

## Design

### 1. Package and repository layout

```text
src/python/
├── pyproject.toml
├── README.md
├── mocassin/
│   ├── __init__.py
│   ├── mcs.py            # McsFile, McsMetadata, read_mcs, read_mcs_many
│   ├── msr.py            # MsrFile, result rows, read_msr, read_msr_many
│   ├── evaluate.py       # single-file helpers
│   ├── aggregate.py      # McsSet, grouping, multi-file summaries
│   └── py.typed
└── tests/
    ├── conftest.py
    ├── test_mcs_reader.py
    ├── test_evaluate.py
    └── test_multi_file.py
```

- Import package: `mocassin`. Distribution name: `mocassin-analysis` (confirm PyPI availability at release).
- Python 3.11+.
- Runtime dependencies: `msgpack` and `numpy`.
- Dev/test dependencies: `pytest`, `pytest-cov`, `hypothesis`, and `mkdocstrings[python]`.
- Type hints throughout; ship `py.typed`.
- No plotting dependency; return NumPy arrays so users can use matplotlib or plotly themselves.

### 2. Reader API

```python
from pathlib import Path
import numpy as np
from mocassin import read_mcs, read_mcs_many, read_msr, read_msr_many

mcs = read_mcs("Job00001/run.mcs")
mcs.metadata.model_signature
mcs.metadata.temperature_k
mcs.lattice           # np.ndarray, dtype=uint8, shape (A*B*C*P,)
mcs.counters          # structured/record array or dataclass array
mcs.global_trackers   # np.ndarray, float64, shape (N, 3), fractional
mcs.mobile_trackers
mcs.static_trackers
mcs.mobile_mapping
mcs.jump_statistics
mcs.energy_samples

files = read_mcs_many(sorted(Path("runs").glob("Job*/run.mcs")))

store = read_msr("ceria.msr")
store.results                 # status/exit code/timestamps per job
store.read_mcs(42)            # run.mcs bytes for job 42, parsed as McsFile
```

- `McsFile` is a frozen dataclass with:
  - `path: Path`;
  - `metadata: McsMetadata`;
  - `lattice: np.ndarray` (`uint8`);
  - `counters: tuple[McsCycleCounter, ...]` or a structured array;
  - `global_trackers`, `mobile_trackers`, `static_trackers`: `np.ndarray` shape `(N, 3)`, fractional;
  - `mobile_mapping: np.ndarray` (`uint32`);
  - `jump_statistics`: tuple of `McsJumpStatistics`;
  - `energy_samples`: tuple of `McsEnergySample`.
- `MsrFile` is a frozen dataclass with `path`, `schema_info`, `results` (job id, status, exit code, timestamps,
  blob sizes/hashes), and `read_mcs(job_id, phase="run")`.
- The package is read-only: no writer and no mutation helpers.
- Validate `format == "mocassin.mcs"`/`.msr`, version, metadata, lattice length, particle indices, tracker counts,
  histogram shapes, finite values, package binding, and the size cap.
- `.msr` support validates `package_signature` and `package_format_version` when a package path is supplied.
- Unknown fields are ignored; unsupported `format` or version raises a typed exception (`McsFormatError`,
  `McsVersionError`, `McsDataError`).
- Use `msgpack.unpackb(..., raw=False, strict_map_key=False)` and convert to NumPy arrays once; do not parse
  values lazily in hot loops.
- Field names, format versions, and required fields come from generated constants derived from
  `contracts/manifest.json`; do not hand-copy them.

### 3. Single-file helpers

```python
from mocassin import evaluate

counts = evaluate.particle_counts(mcs)                 # np.ndarray[int], indexed by particle id
occupation = evaluate.lattice_occupation(mcs)          # per-position particle ids
displacements = evaluate.cartesian_displacements(mcs)  # (N,3) float64, metres
msd = evaluate.mean_squared_displacement(mcs)          # per particle / radial
diffusion = evaluate.diffusion_coefficients(mcs)       # D_x, D_y, D_z, D_total
mobility = evaluate.mobility(mcs)                      # field direction, m²/(V s)
conductivity = evaluate.conductivity(mcs)              # S/m, per particle
hist = evaluate.jump_barrier_histogram(mcs, tracker=0)
```

Rules:

- Convert fractional tracker displacements to Cartesian using `metadata.cell_vectors_angstrom`, then to metres.
- Diffusion uses origin-based cumulative MSD: $D_x = MSD_x/(2t)$ and $D_{total} = MSD_{total}/(6t)$. $N_s$ is the
  tracked ensemble size, not the total particle count.
- Mobility and conductivity use `temperature_k`, `electric_field_vm`, `electric_field_direction`, particle charge,
  and species density. Return per-species and total values (ADR 0012). Return `None`/`nan` for zero field, zero
  time, or $z=0$; vacancies and neutral particles are excluded from charge transport.
- Particle counts include void (index 0); helpers that need charge carriers filter void and vacancies.
- Jump histograms return bin edges/centres and counts; underflow and overflow are separately exposed.
- Normalized conductivity uses the original-parity signed substitution `σ_norm,s = σ_s/z_s`: negative carriers
  (`z=-1`, `z=-2`) yield negative `σ_norm,s`, mixed-sign totals are signed sums that can cancel, and no
  scientific correction is made. `σ_total` is all-or-nothing over tracked charge carriers (null if any tracked
  carrier `σ_s` is null).
- No hidden unit conversions: outputs are SI except energies in eV and lattice coordinates in Å, matching the data
  contract.
- Shared cross-language formula vectors live in `tests/contracts/evaluation/formula-vectors-v1.json` (format
  `mocassin.formula-vectors`, formatVersion 1; schema documented in
  `tests/contracts/evaluation/README.md`). Spec 22 consumes the same file unchanged; each case has `name`,
  `formula`, `input`, `expected`, `units`, and the document has `tolerance {relative, absolute}` with comparison
  `abs(actual-expected) <= absolute + relative*max(abs(actual),abs(expected))`.

### 4. Multi-file helpers

```python
from mocassin import McsSet

runs = McsSet.from_paths(paths)
runs.filter(kind="kmc", temperature_k=(700, 1100))
runs.group_by("temperature_k")
runs.mean_particle_counts()
runs.mean_msd()
runs.mean_diffusion()
runs.mean_conductivity()
runs.jump_histogram_sum()
runs.to_records()  # list[dict] for pandas/CSV
```

- `McsSet` is a lightweight collection of `McsFile` objects.
- Filtering and grouping use metadata fields only; no model loading.
- Aggregations return NumPy arrays plus counts and standard errors where meaningful.
- No silent dropping: functions return included/excluded counts and reasons (zero field, missing trackers, wrong
  kind).
- A basic `arrhenius_fit` helper may be included if it stays small; otherwise users fit the returned arrays. The
  first release focuses on reading and aggregation, not a full statistics package.

### 5. Tests

- pytest is the test framework.
- Fixtures:
  - Rust-generated `.mcs` files for KMC and MMC, small and medium lattices;
  - the shared `tests/contracts/evaluation/formula-vectors-v1.json` vectors unchanged;
  - a malformed/truncated file;
  - a future `formatVersion` fixture;
  - a multi-file set with different temperatures and fields.
- Tests cover reader metadata/lattice/counters/tracker shapes and values against a canonical JSON summary;
  cross-language comparison with the .NET reader; single-file formulas against hand calculations; zero field and
  $z=0$; multi-file filtering/grouping/aggregation; malformed/version/size rejection; dtype/shape/units; and an
  optional coverage threshold of 85 %.
- Run on Python 3.11, 3.12, and 3.13 in CI.

### 6. Documentation

- Zensical uses native mkdocstrings for the Python API:
  - `docs/api/python/index.md` contains `::: mocassin` and selected submodules;
  - `docs/api/index.md` links to `/api/python/` alongside `/api/dotnet/` and `/api/rust/`.
- mkdocstrings is configured in `zensical.toml`; the docs build installs the package in editable mode so
  docstrings resolve.
- User-facing examples live in `docs/user-guide/results.md`, `docs/tutorials/result-analysis.md`, and
  `docs/reference/mcs-format.md`.
- Docstrings use one style consistently and include units and array shapes. API docs are generated, not
  hand-maintained.

### 7. Packaging and release

- Build wheel and sdist with `python -m build`.
- Publish `mocassin-analysis` to PyPI, or attach the wheel to the release if the name is unavailable.
- Version aligned with the package/state format; expose `__version__`.
- CI builds the wheel and runs `pip install` plus pytest in a clean environment.
- The release artifacts include the wheel and sdist.

## Interfaces and contracts

- The import package is `mocassin`; the distribution is `mocassin-analysis`; Python 3.11+.
- Readers are read-only and return NumPy arrays with documented dtype and shape.
- Typed exceptions carry path, field, and version context.
- Field/config constants derive from the contract manifest, not hand-copied names.
- Per-species and total transport values are separate; zero-field/zero-time results are `None`/`nan`.
- `.msr` package binding is validated against the supplied package; a mismatch is an error.
- The package never writes `.mcs`, `.msr`, packages, or job folders.

## Acceptance criteria

- `read_mcs` reads KMC and MMC fixtures and returns expected metadata, lattice, counters, trackers, and histograms.
- `read_msr` reads results/status metadata and extracts `.mcs` blobs with package-binding checks.
- The Python reader matches the .NET reader on the same fixture.
- Single-file helpers match hand calculations and .NET evaluation within tolerance, including per-species/total
  transport and origin-based MSD.
- Multi-file filtering/grouping/aggregation works and reports excluded files.
- Zero-field and $z=0$ cases return `None`/`nan`, never silent infinity or NaN.
- Malformed or unsupported files raise typed errors with path and field context.
- pytest passes on Python 3.11–3.13 with coverage of at least 85 %.
- mkdocstrings renders the API under `/api/python/`.
- The wheel and sdist build and install in a clean environment.

## Test strategy

| Test | Assertion |
| --- | --- |
| Reader | Metadata, lattice, counters, trackers, histograms |
| Cross-language | Python and .NET canonical summaries agree |
| Single-file | Counts, displacement, MSD, diffusion, per-species/total mobility |
| Results store | `.msr` metadata, blob extraction, package binding |
| Multi-file | Filter, group, aggregate; excluded counts |
| Edge cases | Zero field, $z=0$, empty set, MMC |
| Errors | Bad type, version, size, or index |
| Packaging | Wheel/sdist build and clean install |
| Docs | mkdocstrings build under `/api/python/` |

## Dependencies

- Depends on spec-18 for the `.mcs` schema and spec-20 for the `.msr` schema, evaluation formulas, and shared
  formula-vector manifest/fixture (`formula-vectors-v1.json`).
- Does not consume the CLI `evaluation-v1` row schema; spec 22 uses the shared formula vectors and reader
  contracts instead.
- Consumes generated constants from `contracts/manifest.json`; the manifest remains the single contract source.
- Feeds spec-30 (API documentation) and spec-31 (release artifacts).
- Open question: the PyPI distribution name is confirmed at release; if unavailable, the wheel is attached to the
  release under the same import name.

## Risks

| Risk | Mitigation |
| --- | --- |
| Schema drift between Rust, .NET, and Python | One fixture set, cross-language tests, manifest-derived constants |
| NumPy memory for many files | Read-only arrays, bounded multi-file APIs, documented memory use |
| Scope creep into a full statistics package | First release is read plus basic aggregation |
| PyPI name collision | Use `mocassin-analysis`; confirm at release |
| mkdocstrings parsing failures | One docstring style and a CI docs build |
