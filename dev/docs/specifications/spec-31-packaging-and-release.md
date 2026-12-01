# Spec 31 — Packaging and Release

## Purpose

Ship a usable product, not just a passing build. A new user must be able to download, install, create the ceria
sample, build a package, run a job, and analyze results using only the documentation.

## Scope

In scope: versioning, reproducible cross-platform binaries, NuGet and Python packages, installable archives and
desktop packages, the combined documentation artifact, samples, checksums/SBOM/provenance, signing where
credentials exist, the release workflow, and post-release validation. Out of scope: feature implementation, docs
authoring (spec-30), and scientific parity (spec-29).

### Original reference

- Windows MSI installer (WiX) containing the WPF GUI and solver; file association for `.mocprj`.
- Linux solver binaries compiled per HPC host; manual `.so` deployment.
- NuGet packages for the evaluation API built by PowerShell scripts.
- Documentation generated with Pandoc/KaTeX; a build-VM setup guide.
- No macOS support, no portable archives, no SBOM or provenance.

## Design

### 1. Versioning

- SemVer `MAJOR.MINOR.PATCH` for the product; independent schema versions for project/package/state.
- Version sources:
  - `Directory.Build.props` (`VersionPrefix`) and `Cargo.toml` `workspace.package.version`;
  - CI injects `GIT_SHA`, build timestamp, and channel (`dev`, `rc`, `stable`).
- Every binary and package reports `--version` with product version, git SHA, build profile, .NET/Rust version, and
  supported package-format range.
- Compatibility:
  - project schema migrations within a major;
  - package format exact range;
  - state format current plus previous version;
  - CLI JSON additive within a major.

### 2. Build outputs

| Artifact | Contents |
| --- | --- |
| `mocassin-<ver>-win-x64.zip` | Avalonia app (self-contained), CLI, `mocassin-sim.exe`, samples, docs |
| `mocassin-<ver>-linux-x64.tar.gz` | App, CLI, solver, samples, docs |
| `mocassin-<ver>-linux-arm64.tar.gz` | Same |
| `mocassin-<ver>-osx-arm64.tar.gz` | App bundle, CLI, solver, samples, docs |
| `mocassin-<ver>-osx-x64.tar.gz` | Same |
| Optional `.deb`/`.rpm`/AppImage | Desktop integration for Linux |
| Optional `.dmg`/`.pkg` | macOS app distribution |
| NuGet packages | `Mocassin.Core`, `.Symmetry`, `.Compilation`, `.Contracts`, `.Packages`, `.Results`, `.Cli` |
| Python package | `mocassin-analysis` wheel and sdist (import package `mocassin`) |
| `mocassin-sim` standalone | Solver only, for HPC nodes |
| Docker image (optional) | CLI plus solver for CI/HPC containers |

- .NET publish: `-c Release -r <rid> --self-contained true -p:PublishSingleFile=true`, or framework-dependent for
  smaller packages with the trade-off documented.
- Rust: `cargo build --release --target <triple>`, strip symbols, record `--version`.
- Bundle the space-group catalog and default samples.
- No runtime dependency on system SQLite; `rusqlite` is bundled.
- Build scripts (`build.ps1`, `build.sh`) run dotnet build/test/publish, cargo build/test, packaging, and checksums.

### 3. Desktop packaging

**Windows**

- Zip archive with a `mocassin.exe` launcher; optional MSIX for Start-menu integration.
- Optional file association for `.mocprj` through the installer/MSIX manifest.
- Code signing if a certificate is available; otherwise publish checksums.

**Linux**

- Tar.gz with a `mocassin` launcher script and `.desktop` file.
- Optional `.deb`/`.rpm` with dependencies (libssl, fontconfig, etc.).
- Optional AppImage for distro-independent distribution.
- Test on Ubuntu LTS and Fedora.

**macOS**

- `.app` bundle inside a tar.gz or `.dmg`.
- Ad-hoc signing for local use; Developer ID signing and notarization for public releases.
- Universal binary or separate arm64/x64 builds.
- Document Gatekeeper steps if unsigned.

### 4. NuGet packages

- Public API packages with XML docs and SourceLink.
- `Mocassin.Results` for evaluation scripts; `Mocassin.Packages` for headless building.
- Package the symmetry catalog as a content file or embedded resource, never a path lookup.
- `dotnet add package Mocassin.Results` works without manual database paths.
- Symbols package (`.snupkg`) and deterministic builds.
- A scripting helper is optional; the CLI is preferred.

### 5. Documentation artifact

- The standalone site is produced by spec-30 (`zensical build --strict`, DocFX, rustdoc, mkdocstrings).
- The release build consumes that exact `site/` artifact, not ad-hoc Markdown.
- Package the site as `mocassin-docs-<version>.zip` and attach it to the release; optionally deploy it to GitHub
  Pages or another static host.
- Verify narrative pages at `/`, .NET API at `/api/dotnet/`, Rust API at `/api/rust/`, and Python API at
  `/api/python/`.
- Release notes link to the installed docs, migration guide, and citation block.
- **README** stays the short entry point: what it is, install, five-minute ceria tutorial, links to the site.
- **Citation/licence:** MIT, a NOTICE with the original GPL project attribution, and the original paper citation.

### 6. Release process

1. Freeze features; update versions and changelog.
2. Run the full release checklist (spec-29 and spec-30 gates).
3. Build artifacts on each OS in a clean environment.
4. Generate SHA-256 checksums, CycloneDX SBOM, and SLSA-style provenance.
5. Sign binaries/packages where possible.
6. Smoke test each artifact:
   - install or extract;
   - create/open ceria;
   - build a one-job package;
   - run KMC/MMC;
   - collect and evaluate;
   - open the 3D viewer.
7. Publish a GitHub release with notes, checksums, SBOM, and docs.
8. Publish NuGet packages.
9. Tag the repository and archive build logs.
10. Announce with a short "what's new / breaking changes" note.

### 7. Support and maintenance

- Supported platforms: Windows 10/11 x64, Ubuntu 22.04+/Fedora, macOS 13+ (arm64/x64).
- Supported formats: `.msl`/`.msr` current and previous major; `.mcs` current major.
- Security policy and issue templates.
- A `doctor` command and crash-log instructions.
- Deprecation policy: one minor release of warning before removal.
- Deferred items (remote deploy, Parquet, advanced 3D effects, localization, append builds) are tracked in the
  parity matrix.

### 8. Post-release validation

- Download each artifact and run the smoke test from the public URL.
- Verify NuGet install in a clean project.
- Check documentation links and sample projects.
- Confirm the parity report and checksums are attached.
- Monitor the issue tracker for installation problems.

## Interfaces and contracts

- Every artifact reports consistent product version, git SHA, build profile, runtime version, and format range.
- Compatibility follows the version policy: project migrations within a major, exact package range, state current
  plus previous, additive CLI JSON within a major.
- The release contains the exact spec-30 site artifact, checksums, SBOM, provenance, and sample projects.
- NuGet packages work in a clean project without manual path setup.
- The Python wheel/sdist install cleanly and can read a release fixture.
- `mocassin-sim` runs standalone on an HPC node.
- Signing is conditional on available credentials; checksums are always published.

## Acceptance criteria

- A clean machine can extract an archive and run the ceria tutorial.
- All artifacts report the correct version/SHA and pass the smoke test.
- `dotnet add package Mocassin.Results` works without manual path setup.
- `pip install mocassin-analysis` works and can read a release fixture `.mcs`.
- `mocassin-sim` runs standalone on an HPC node.
- Checksums, SBOM, and provenance are attached to the release.
- The combined documentation site artifact is attached and its links and API subpaths verify.
- The release links to the migration guide and citation block.
- Licence, attribution, and citation are present in the app and artifacts.

## Test strategy

| Test | Assertion |
| --- | --- |
| Version | `--version` fields correct for every binary/package |
| Archive | Extract and run on each OS |
| NuGet | Clean-project install and evaluation |
| Python package | Wheel/sdist build, clean install, `.mcs`/`.msr` fixture read |
| Smoke | Ceria tutorial end-to-end, including collection and evaluation |
| Checksums | Match published values |
| Docs | Combined site artifact, link check, API subpaths |
| Signing | Signature/notarization when enabled |
| SBOM | Valid CycloneDX |
| Standalone solver | `mocassin-sim` runs on a node without the app |

## Dependencies

- Depends on spec-29 for validated release candidates and spec-30 for the documentation artifact.
- Depends on spec-22 for the Python wheel/sdist and on the CLI/solver artifacts from earlier specs.
- Uses [`../adr/0013-format-compatibility-and-api-versioning.md`](../adr/0013-format-compatibility-and-api-versioning.md)
  and [`../adr/0007-mit-license.md`](../adr/0007-mit-license.md).
- Delivers the release consumed by users and by post-release validation.
- Open question: macOS notarization timing depends on available credentials; the unsigned fallback is documented.

## Risks

| Risk | Mitigation |
| --- | --- |
| Platform packaging quirks | Test artifacts on clean VMs; document prerequisites |
| macOS notarization delays | Start early; provide unsigned fallback instructions |
| NuGet path/resource issues | Embedded catalog; clean-project test |
| PyPI name/distribution issues | Use `mocassin-analysis`; attach wheel/sdist if unavailable |
| Documentation drift | Docs built and tested in spec-30 and consumed as an artifact |
| Supply-chain risk | Checksums, SBOM, pinned dependencies, signed tags |
| Smoke-test gaps | One scripted end-to-end path per artifact and platform |
