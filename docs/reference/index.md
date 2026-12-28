# Reference

Reference material for the CLI, file formats, diagnostics, and repository tooling.

## Sections

- [Repository and file layout](file-layout.md) — source trees, generated artifacts, package immutability, the
  application-data layout, and the normative `mocassin.settings` v1 document.
- [Simulation package format](msl-format.md) — `.msl` v1 schema, content addressing, payloads, `package-summary-v1`, versioning, verification, and fixtures.
- [Project format](project-format.md) — `.mocprj` envelope, IDs, units, canonicalization, migrations, atomic save,
  including the lattice/doping and simulation sections.
- [Transitions](transitions.md) — transition fields, semantic ordering, path matching, preview, and the `TRN` diagnostics.
- [Energy](energy.md) — environments, filters, clusters, site energies, ordering, limits, `GeometryId`/`EnergyId`.
- [CLI](cli.md) — the full `mocassin` command surface (`new`, `validate`, `compile`, `build`, `inspect`,
  `verify`, `doctor`, `clean --dry-run`, `collect`, `evaluate`), the `mocassin-sim` single-job KMC/MMC run path,
  sharded job output, options, exit codes, JSON/CSV reports, and JSON-Lines events.
- **Formats** — the [immutable `.msl` package](msl-format.md), [`.mcs` state](mcs-format.md),
  [`.msr` results store](msr-format.md), and [CLI](cli.md)/data-contract references for sharded job folders and
  `solver.json`.
- [Diagnostics](diagnostics.md) — every stable diagnostic code with its severity, owner, and help.
- [Troubleshooting validation errors](../troubleshooting/errors.md) — triage and common fixes.
- [Extension ABI](extension-abi.md) — the opt-in v1 extension boundary, six hooks, versioned host table, unified CLI/config contract, and trust warning.

The machine-readable schema source is `contracts/manifest.json` in the repository. Generated API reference
pages are under [API](../api/index.md).
