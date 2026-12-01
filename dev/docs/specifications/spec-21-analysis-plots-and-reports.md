# Spec 21 — Analysis, Plots, and Reports

## Purpose

Move from raw per-job evaluations to scientific insight: compare temperatures and dopings, fit activation energies,
inspect barrier distributions, and produce reproducible tables and figures without a GUI. A headless analysis
layer is an intentional improvement over the original script-only workflow.

## Scope

In scope: aggregation across job sets, Arrhenius and transport fits, plot-ready series, headless PNG/SVG/CSV/JSON
export, optional Parquet, and reproducible analysis reports. Out of scope: the evaluation formulas themselves
(spec-20) and the interactive GUI dashboard (spec-28).

### Original reference

- The evaluation API produced per-job lists; users wrote F#/C# scripts and `.dat` files through `PlotData` helpers.
- There was no built-in fitting, aggregation, or report generation in the core application.
- The GUI had no general charting beyond the 3D viewer and the MMCFE import tool.
- The user guide treated conductivity and diffusion analysis as external scripting.

## Design

### 1. Analysis model

```csharp
public sealed record AnalysisSeries(
    string Name,
    string XLabel,
    string YLabel,
    string XUnit,
    string YUnit,
    IReadOnlyList<AnalysisPoint> Points);

public sealed record AnalysisPoint(
    double X,
    double Y,
    double? YError,
    JobInfo Job,
    IReadOnlyDictionary<string, string> Tags);
```

- Series come from queries over a filtered job set.
- Points retain the source job for traceability.
- Errors are standard errors over duplicates/configurations; `null` when not estimable.
- Tags include collection, config, particle, transition, and direction.

### 2. Built-in analyses

| Analysis | X | Y | Notes |
| --- | --- | --- | --- |
| Arrhenius conductivity | $1000/T$ (1/K) | $\log_{10}(\sigma T)$ (S/m·K) | Linear fit; $E_a = -slope \cdot k_B \ln(10) \cdot 1000$ for the $1000/T$ axis |
| Arrhenius diffusion | $1000/T$ | $\log_{10}(D)$ | Tracer or $\sigma$; activation energy |
| Conductivity versus doping | doping fraction | $\sigma$ | At fixed $T$ |
| Mobility versus T | $T$ | $u_s$, $u_{total}$ | Per species/transition and total |
| MSD summary | particle | MSD | Origin-based cumulative; no time series |
| Jump barrier histogram | $E$ (eV) | count/rate | Per particle/transition |
| Correlation/Haven | $T$ | $H_s$, $H_{total}$ | $D_{tracer,s}/D_{\sigma,s}$ per species and total |
| Transition contributions | transition | $\sigma$ contribution | Stacked or grouped |
| MMC energy | $T$ | mean energy | Equilibrium |

- Each analysis defines filters, grouping, aggregation, and fit model.
- Log-scale fits exclude non-positive conductivity or diffusion values and report how many were excluded and why.
- Grouping keys are explicit and stable (collection, config, particle, transition).
- Duplicate jobs are averaged; standard error is $std/\sqrt{n}$.
- Missing or zero-field data is excluded with a reason, never silently dropped.

### 3. Fitting

```csharp
public sealed record LinearFit(
    double Slope,
    double Intercept,
    double SlopeStandardError,
    double InterceptStandardError,
    double RSquared,
    int PointCount);

public sealed record ArrheniusFit(
    LinearFit Fit,
    double ActivationEnergyEv,
    double Prefactor,
    double TemperatureRangeK);
```

- Ordinary least squares with standard errors and $R^2$.
- Weighted fit when point errors exist ($1/\sigma^2$), with an explicit flag.
- Report the temperature range and warn on extrapolation.
- Document the activation-energy formula for the chosen x-axis ($1000/T$ versus $1/T$).
- No hidden unit conversions: inputs are SI and labels state units.

### 4. Plot rendering

- Use LiveCharts2 (`LiveChartsCore.SkiaSharpView.Avalonia`) for interactive charts and its SkiaSharp rendering for
  headless PNG/SVG export, falling back to PNG plus CSV when a vector backend is unavailable.
- `IPlotRenderer` abstracts rendering so tests can assert on data without pixels.
- Default style: white background, black axes, colorblind-friendly palette, axis labels with units, legend, grid,
  fit line with equation and $R^2$, deterministic size and DPI.
- Supported exports: PNG, SVG, PDF (optional), and CSV of the underlying series.
- Plot definitions are data-driven (`PlotSpec`) so the GUI can edit them and the CLI can render the same spec.

### 5. Reports

```text
mocassin report <project.msl> [--results <file.msr>] --template <name> -o report/
```

A report is a directory containing:

- `report.md` or HTML with metadata, method, tables, and figures;
- `figures/*.png|svg`;
- `data/*.csv`;
- `manifest.json` with versions, filters, package/results hashes, solver version, and seeds.

Built-in templates:

- `conductivity` — Arrhenius, doping series, transition contributions;
- `diffusion` — diffusion versus temperature, Haven ratio, MSD summary;
- `mmc` — energy convergence and equilibrium;
- `jump-statistics` — barrier histograms.

The report includes a reproducibility section with package signature, job selection, solver version, and analysis
version. Running the same command on the same package produces byte-identical CSV/JSON; figures may differ by
renderer version, which is recorded.

### 6. CLI

```text
mocassin analyze <project.msl> [--results <file.msr>] --analysis arrhenius-conductivity
                  [--where ...] [--group-by ...] [-o series.csv] [--json]
mocassin plot <project.msl> [--results <file.msr>] --analysis ... --spec plot.json -o figure.png|svg
mocassin report <project.msl> [--results <file.msr>] --template conductivity -o report/
mocassin export <project.msl> [--results <file.msr>] --query ... --format csv|json|parquet -o file
```

- `--where` supports a safe filter expression (kind, collection, config, temperature range, field range, status,
  particle, transition).
- `--group-by` accepts a comma-separated list of stable keys.
- `--json` emits series and fit objects.
- All analysis commands require a matching `.msr`; the default is `<package>.msr`.
- `--format parquet` is optional; if the dependency is too heavy, ship CSV/JSON only and add Parquet later.
- All commands support `--jobs`, `--parallel`, and cancellation.

### 7. Performance and streaming

- Analyses stream job results and do not materialize all `.mcs` blobs at once.
- Aggregations use bounded memory: per-group accumulators (count, sum, sum of squares).
- Fits operate on aggregated points, not raw cycles.
- Plot rendering happens after aggregation.
- A 10,000-job, 10-series analysis should complete in under a minute on a laptop, excluding blob I/O.

### 8. Validation

- Analytic two-state/two-temperature datasets produce known Arrhenius slopes.
- Weighted and unweighted fits agree when errors are equal.
- Missing-data handling is explicit.
- Report manifests validate against a schema.
- Plot data equals CSV data exactly (no rounding before export).
- Reproducibility: same input and versions produce identical CSV/JSON bytes.

## Interfaces and contracts

- `AnalysisSeries`, `AnalysisPoint`, and fit records are the machine-readable analysis contract; `--json` emits
  them.
- Every point names its source job and tags; aggregation keys are stable and documented.
- Excluded data is reported with a reason and count.
- `PlotSpec` is the single plot definition used by CLI and GUI; data is rendered without lossy pre-rounding.
- A report directory always contains `report.md`/HTML, figures, data, and `manifest.json`; the manifest records
  hashes and versions.
- All analysis commands read `.msl`/`.msr` read-only and never mutate packages, results, or job folders.

## Acceptance criteria

- Arrhenius analysis of a synthetic dataset recovers the input activation energy within $10^{-6}$ eV.
- Grouping by collection, config, and temperature is deterministic.
- Plots render headlessly on all three operating systems with labels and units.
- A report contains a manifest, tables, figures, and data with matching values.
- The same package and command produce identical CSV/JSON.
- Large job sets stream within the memory budget.
- Zero-field or empty groups are excluded with a reported reason.
- Weighted and unweighted fits agree when errors are equal.

## Test strategy

| Test | Assertion |
| --- | --- |
| Aggregation | Mean and SEM for known samples |
| Arrhenius | Slope and activation energy |
| Weighted fit | Matches analytic weighted least squares |
| Filters | Inclusive and exclusive ranges |
| Plot spec | Data renders to SVG/PNG without exceptions |
| Report | Manifest schema and file set |
| Reproducibility | Byte-identical CSV/JSON |
| Streaming | Memory bound for many jobs |
| Exclusions | Non-positive and zero-field points excluded with a reason |

## Dependencies

- Depends on spec-20 for evaluations, `.msr` queries, and units.
- Consumes [`data-contracts.md`](data-contracts.md) for package/results binding and report provenance.
- Constrains spec-28 (GUI dashboard) and spec-30 (published examples and tutorials).
- Uses the transport definitions in
  [`../adr/0012-transport-and-msd-definitions.md`](../adr/0012-transport-and-msd-definitions.md).
- Open question: Parquet support depends on dependency weight; CSV and JSON remain the required formats.

## Risks

| Risk | Mitigation |
| --- | --- |
| Unit/formula mistakes | One physics module and dimensional tests |
| Fit misuse or extrapolation | Report range, warnings, $R^2$, and errors |
| Plot dependency churn | Renderer abstraction plus golden SVG/data tests |
| Large exports | Streaming writers and optional Parquet |
| Report drift | Manifest with versions, filters, and hashes |
