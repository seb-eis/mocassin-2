# Spec 00 — Repository, Toolchain, and CI

## Purpose

Establish a reproducible monorepo skeleton so that a new contributor can clone, build, test, and serve the
documentation on Windows, Linux, and macOS with one documented command per stack. This specification fixes the
repository layout, the .NET/Rust/Python toolchains, the contract-manifest and documentation machinery, and the
local-gate and CI policy that every later specification assumes. It contains no scientific code.

## Scope

In scope:

- repository directory layout, ignore/attribute rules, licence and attribution files;
- the .NET solution, projects, build properties, central package versions, and formatting policy;
- the Rust workspace, crates, workspace dependencies, lint configuration, and dependency/licence checking;
- the Python package skeleton that later becomes the read-only analysis reader;
- `contracts/manifest.json` as the machine-readable format source, its generator/validator, and the drift check;
- the documentation toolchain (Zensical narrative site, DocFX, rustdoc, mkdocstrings, one published site);
- the local gate modes and the CI policy that confirms them.

Out of scope: domain models, symmetry, compilation, solver, GUI, and any behaviour specified by spec-01 onward.

### Original reference

The original repository is `seb-eis/mocassin`, archived 2022-12-13. Its build was a Visual Studio solution for the
WPF GUI, `dotnet` for netstandard2.0 libraries, CMake/GCC for the C solver, and PowerShell scripts for release
packaging. It had no solver tests, no symmetry tests, and no CI configuration in the archive. The new repository
is a fresh history; the original is a read-only GPL-3.0 reference that is never copied into MIT-licensed files.

## Design

### Target layout

```text
mocassin/
├── .github/workflows/ci.yml
├── .editorconfig
├── .gitattributes
├── .gitignore
├── Directory.Build.props
├── Directory.Packages.props
├── global.json
├── Mocassin.slnx                 # or Mocassin.sln
├── README.md
├── LICENSE                       # MIT
├── NOTICE.md                     # original GPL attribution, MIT boundary, citation guidance
├── zensical.toml                 # docs_dir = "docs", site_dir = "site"
├── docs/                         # published site; user-facing documentation only
│   ├── index.md
│   ├── getting-started/ user-guide/ physics/ tutorials/ reference/
│   ├── performance/ troubleshooting/ migration/ examples/ glossary/
│   ├── javascripts/              # KaTeX configuration
│   └── api/                      # landing + generated .NET/Rust/Python API
├── dev/
│   ├── mocassin.containerfile    # development image on opencode:base
│   └── docs/                     # internal engineering documentation; never published
│       ├── specifications/       # normative engineering specifications (this tree)
│       ├── process/ adr/ development/
│       └── learnings.md
├── contracts/
│   ├── manifest.json
│   └── generated/
├── src/dotnet/ src/rust/ src/python/
├── samples/
├── tests/contracts/ tests/reference/
└── tools/
```

The local development image is `dev/mocassin.containerfile`. It depends only on the `opencode:base`
image from `seb-eis/opencode-container` and does not modify that repository. The same toolchain can be installed
directly without opencode.

### .NET

- Pin the SDK in `global.json` with `rollForward: latestFeature`. The foundation pinned the `10.0.x` line; the
  repository's current target framework is the one recorded in `Directory.Build.props` and the architecture
  specification, currently `net11.0` with `LangVersion=latest`.
- `Directory.Build.props`:
  - `Nullable=enable`, `ImplicitUsings=enable`;
  - `TreatWarningsAsErrors=true`, `EnableNETAnalyzers=true`, `AnalysisLevel=latest-recommended`;
  - `Deterministic=true`, `ContinuousIntegrationBuild` when `CI=true`;
  - `GenerateDocumentationFile=true` for libraries.
- `Directory.Packages.props` holds central versions for Avalonia, CommunityToolkit.Mvvm, Microsoft.Extensions.*,
  Microsoft.Data.Sqlite, MessagePack, ZstdSharp, xUnit, FsCheck, FluentAssertions, System.Numerics.Tensors,
  Microsoft.CodeAnalysis.PublicApiAnalyzers, LiveCharts2, Silk.NET, and Serilog.
- Solution projects: `Mocassin.Core`, `Mocassin.Symmetry`, `Mocassin.Compilation`, `Mocassin.Contracts`,
  `Mocassin.Packages`, `Mocassin.Results`, `Mocassin.Cli`, `Mocassin.App`, `Mocassin.App.ViewModels`,
  `Mocassin.App.Views`, `Mocassin.Rendering`.
- Test projects: `Mocassin.Core.Tests`, `Mocassin.Symmetry.Tests`, `Mocassin.Compilation.Tests`,
  `Mocassin.Contracts.Tests`, `Mocassin.Packages.Tests`, `Mocassin.Results.Tests`, `Mocassin.App.Tests`, plus
  `Mocassin.Architecture.Tests` for the structure policy.
- Every test project starts with a smoke test so `dotnet test` is meaningful from day one.
- `.editorconfig` and `dotnet format` define C# style, naming, and analyzer severities.
- The dependency direction is fixed by [`architecture.md`](architecture.md): `Core <- Symmetry <- Compilation <- Contracts <-
  Packages <- Cli`, with `App` on top; `Mocassin.Core` has no I/O, SQLite, Avalonia, EF Core, or UI dependency.

### Rust

- Workspace `src/rust/Cargo.toml`, resolver 2, shared `[workspace.package]` metadata.
- Crates: `mocassin-types`, `mocassin-msl`, `mocassin-rng`, `mocassin-solver`, `mocassin-state`,
  `mocassin-extension`, `mocassin-cli`.
- Workspace dependencies: `serde`, `serde_bytes`, `rmp-serde`, `zstd`, `rusqlite` (bundled), `clap`, `thiserror`,
  `tracing`, `tracing-subscriber`, `rand`, `rand_chacha`, `sha2`, `crc32fast`, `bytemuck`, `memmap2`, `rayon`
  (only where justified), `proptest`, `criterion`, `insta`.
- `rustfmt.toml` and `clippy.toml`; clippy runs with `-D warnings` locally and in CI.
- A smoke test and a `--version` CLI stub.
- `cargo deny` configuration for licence and vulnerability checks.
- Edition 2024 unless the workspace pins otherwise; `#![forbid(unsafe_op_in_unsafe_fn)]`.

### Python

- `src/python` starts as a small installable package (`pyproject.toml`, import package, smoke test) so the Python
  job is meaningful from day one.
- The real package is the read-only `mocassin-analysis` reader for `.mcs` files and basic multi-file helpers; it
  never writes simulations and does not duplicate the .NET evaluation framework.
- Supported Python: 3.11–3.13.

### Contracts and documentation skeleton

- `contracts/manifest.json` is the single machine-readable source for project/package/results/state/job-folder/
  event/MMCFE field names, types, versions, canonical signature-projection layouts, JSON Schema fragments, and
  fixture descriptors. `tools/contracts/` generates and validates artifacts. Generated artifacts are never
  hand-edited; a regeneration that differs from the committed output fails.
- `tests/contracts/` and `tests/reference/` hold cross-language fixtures and parity reports. Contract fixtures
  for `.mcs`/`.msl`/`.msr`, logs, and `Job*/` are exempted from the simulation-artifact ignore rules.
- `samples/blank/` and `samples/ceria/` exist from the start; other samples arrive with their specifications.
- Public .NET libraries carry `PublicAPI.*.txt` baselines and an `ApiCompat` check.
- Documentation: `zensical.toml` with `docs_dir = "docs"`, `site_dir = "site"`, site metadata, repository
  link, and nav. Mermaid is enabled through Zensical SuperFences custom fences.
- Required published top-level sections: getting-started, user-guide, physics, tutorials, reference,
  performance, troubleshooting, migration, examples, glossary, and api.
- `docs/api/index.md` links to `/api/dotnet/`, `/api/rust/`, and `/api/python/`; placeholder pages exist so strict
  link validation passes before generated API output exists. DocFX and rustdoc output are copied over
  `site/api/dotnet` and `site/api/rust`; Python API is rendered natively with mkdocstrings.
- `tools/docs/requirements.txt` pins Zensical, the Markdown extensions, and `mkdocstrings[python]`.
  `.config/dotnet-tools.json` pins DocFX and `Microsoft.DotNet.ApiCompat.Tool`; Rust API docs use `cargo doc`.
- `tools/docs/build-docs.sh` and `build-docs.ps1` build Zensical strictly, build DocFX/rustdoc when the
  corresponding projects/crates exist, and copy API output into `site/api/...`. `serve.sh`/`serve.ps1` provide a
  local preview.
- `site/`, `artifacts/docfx/`, and `target/doc/` are ignored; the placeholder `docs/api/*/index.md` pages stay
  tracked.
- Licence and attribution: `LICENSE` is MIT; `NOTICE.md` records the original authorship, the GPL/MIT boundary,
  and citation guidance. New source files carry `SPDX-License-Identifier: MIT`. GPL-derived files, if any, are
  isolated, marked `GPL-3.0-or-later`, and documented in `NOTICE.md`.
- The space-group catalogue is generated from a pinned spglib release, not from the original SQLite database; the
  source, version, checksum, and BSD-3-Clause attribution are recorded in `NOTICE.md` and the catalogue
  provenance. Generated catalogue data is committed and embedded, so normal builds need no spglib, Python, or
  network access.

### Gates and CI

The local gates are the development loop; CI confirms the same result. The normative description is
[`../process/gates.md`](../process/gates.md) and the branch/merge protocol is
[`../process/workflow.md`](../process/workflow.md). In summary:

- A change runs on a `change/<slug>` branch from `main`; there is no automatic branch CI. The builder validates
  locally with `./tools/verify.sh` in the applicable modes (`all`, `fast`, `code`, `docs`, `policy`).
- `all` runs code, docs, and policy gates and is required before the completion review.
- Automatic CI runs only on a push to `main`, on Ubuntu, with path filters so only affected jobs run.
- A docs-only change is merged with `[skip ci]` and creates no workflow run; a reviewed change must not carry
  `[skip ci]` and its `main` run is not skippable.
- Windows and macOS runs are manual platform gates, dispatched for a change that declares `platform-ci` or when
  platform-specific code first appears. Linux is the automatic platform.
- Nightly or long-running suites stay manual until real suites exist; do not add a schedule speculatively.
- Cost discipline: target a small fraction of the monthly allowance, prefer path filters, and never trigger CI to
  replace a local gate.

Platform-specific triggers that require a platform gate: P/Invoke, `LibraryImport`,
`System.Runtime.InteropServices`, native libraries or RID-specific packages, path/case/locking logic,
line-ending- or encoding-sensitive handling, GUI projects, Rust `cfg(windows)`/`cfg(target_os = ...)`, and
installers or packaging.

## Interfaces and contracts

- Build commands (one documented command per stack, mirrored in `README.md`):

```bash
dotnet restore Mocassin.slnx && dotnet build Mocassin.slnx -c Release && dotnet test Mocassin.slnx -c Release
dotnet format Mocassin.slnx --verify-no-changes
cargo fmt --manifest-path src/rust/Cargo.toml --all --check
cargo clippy --manifest-path src/rust/Cargo.toml --workspace --all-targets -- -D warnings
cargo test --manifest-path src/rust/Cargo.toml --workspace
cargo build --manifest-path src/rust/Cargo.toml --workspace --release
python -m pytest src/python/tests && python -m build src/python
zensical build --strict
```

- Gate modes are the contract between `tools/verify.sh`, the local workflow, and CI: `code` = build, lint, test;
  `docs` = link check and strict docs build; `policy` = secrets, licence headers, dependency policy, structure,
  and history.
- `contracts/manifest.json` is the only source of generated contract artifacts; regeneration must be current.
- Documentation publication boundary: only `docs/` is published; internal engineering documentation, including
  `dev/docs/specifications/`, is excluded from the site.
- Repository invariants: no copied original source; no secrets in commits; generated site output is never
  committed; scratch files live under `.tmp/` and are never committed.

## Acceptance criteria

- `dotnet build -c Release` succeeds from a clean clone on Windows, Linux, and macOS.
- `dotnet test` runs and passes the smoke tests.
- `cargo build --workspace` and `cargo test --workspace` succeed on Windows, Linux, and macOS.
- `dotnet format --verify-no-changes`, `cargo fmt --check`, and `cargo clippy -- -D warnings` pass.
- The automatic Ubuntu `main` CI run is green, and the platform gates pass when dispatched.
- `README.md` describes prerequisites and the exact build/test/docs commands.
- `zensical build --strict` succeeds and the skeleton contains every required top-level section.
- The docs job is green and internal engineering documentation under `dev/docs/` is absent from the built site.
- `contracts/manifest.json` exists, generated checks are current, and the drift check passes.
- The manifest defines the canonical signature-projection layouts, and the generator emits the initial fixture
  and vector scaffolding.
- Public-API baseline files and the `ApiCompat` check are in place.
- The repository contains no copied original source files.

## Test strategy

| Test | Assertion |
| --- | --- |
| .NET smoke | A trivial library test passes in each test project |
| Rust smoke | A workspace test and the CLI `--version` pass |
| Platform matrix | All required operating-system jobs complete |
| Licence check | `LICENSE` is MIT and `NOTICE.md` records the original GPL project and attribution |
| Format check | Both formatters report no changes |
| Docs skeleton | Strict Zensical build; required published nav sections present; `dev/docs/` excluded |
| Docs job | Installs pinned requirements and builds strictly |
| Contracts | Manifest generates current schemas/checks; drift check passes |
| Python | 3.11–3.13 install, pytest, wheel build |
| Structure policy | Architecture tests enforce folder/file/namespace rules |
| Secrets/licence policy | No secrets; dependency licences are MIT-compatible |

## Dependencies

- None. This is the root specification.
- It is constrained by the ADRs in [`../adr/`](../adr/), notably the clean-break file formats
  (`../adr/0001-clean-break-file-formats.md`), the MIT licence (`../adr/0007-mit-license.md`), the documentation
  toolchain (`../adr/0008-standalone-documentation-toolchain.md`), the contract manifest
  (`../adr/0009-contract-manifest-and-contracts-library.md`), and the canonical signature
  (`../adr/0010-canonical-messagepack-signatures.md`).
- Every later specification depends on the toolchain, gates, and contracts established here.
- Open question: the exact SDK line is whatever `global.json` pins; the foundation text names `10.0.x` while the
  current repository target is .NET 11. The pin is authoritative, and a later SDK move requires the matching
  `Directory.Build.props` change.

## Risks

| Risk | Mitigation |
| --- | --- |
| SDK availability on CI images | `actions/setup-dotnet` with an explicit version; pin in `global.json` |
| Rust SQLite build time | Cargo cache; use `rusqlite` bundled only where needed |
| macOS OpenGL deprecation | Resolved by the Vulkan + software-fallback policy in ADR 0023 (no OpenGL backend; Metal deferred) |
| Over-configuring before code exists | Keep CI minimal but enforcing; expand with later specifications |
| Contract artifacts drift from the manifest | Generated artifacts only; regeneration drift check |
| Documentation and code diverge | Docs-as-code: every change updates its pages and keeps the strict build green |
| Toolchain cost and CI minutes | Local gates first; Ubuntu-only automatic CI; manual platform gates |
| Space-group provenance/licence | Pinned spglib, committed checksum, provenance recorded in `NOTICE.md` |
