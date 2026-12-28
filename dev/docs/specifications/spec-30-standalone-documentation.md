# Spec 30 — Standalone Documentation Completion and Publishing

## Purpose

Give users, scientists, and developers one coherent documentation site that explains how to install and use
MOCASSIN, the physics, the architecture, and how to extend and contribute. The site must build locally and in CI,
with no hand-maintained duplication of API reference pages.

The site is **not written at the end**. The repository toolchain specification creates the skeleton, every feature
specification writes its pages, and this specification completes cross-cutting content, checks coverage, integrates
the final APIs, polishes, validates tutorials, and publishes.

## Scope

In scope: completion and quality of the Zensical narrative site, generated .NET (DocFX), Rust (rustdoc), and
Python (mkdocstrings) API references under one site, content checks, screenshots, tutorial validation, and release
publication of the site artifact. Out of scope: first authoring of feature pages (owned by their specifications)
and installer packaging (spec-31).

### Original reference

- Original docs were `docs/userguide-md/` (user guide/API prose), `docs/old-guide/` (PDF/DOCX), build scripts using
  Pandoc/KaTeX, and a release-time HTML bundle.
- User guide, API examples, and build instructions were mixed; there was no separate developer architecture guide,
  tutorial track, CLI/format reference, or unified API reference.
- The API guide was prose with C#/F# snippets, not generated from source.
- The documentation build was part of a Windows PowerShell release pipeline.

## Design

### 1. Documentation is written incrementally

| Stage | Responsibility |
| --- | --- |
| Repository toolchain (spec-00) | Create the Zensical skeleton, navigation, placeholder pages, build scripts, docs CI job, and API stubs |
| Feature specifications 01–28 | Write/update the user-guide, physics, developer, reference, or tutorial pages for that feature; keep the strict docs build green |
| This specification | Check coverage, write cross-cutting pages, integrate final DocFX/rustdoc/mkdocstrings, polish, screenshot, validate tutorials, publish |
| Packaging (spec-31) | Package the completed `site/` artifact with the release |

This specification owns completion and quality, not first authoring. If a feature page is missing, fix it here and
record the correction in the originating specification.

### 2. Toolchain

| Content | Tool | Reason |
| --- | --- | --- |
| Narrative docs (home, user guide, physics, tutorials, reference) | Zensical | Modern MkDocs-compatible static site generator with good authoring, navigation, and search |
| .NET API reference | DocFX | Native XML-doc/assembly metadata, .NET navigation, cross-references |
| Rust API reference | rustdoc (`cargo doc`) | Canonical Rust documentation, doc tests, intra-doc links |
| Python API reference | mkdocstrings | Native Zensical integration, docstring/type-hint rendering |
| Search/navigation | Zensical for narrative; DocFX/rustdoc retain API navigation | Avoids reimplementing language-specific API navigation |
| Diagrams | Mermaid via Zensical SuperFences | Versionable text, theme-aware |
| Math | Zensical/KaTeX-compatible math | Physics equations |

- **One published site, separate build outputs.** Zensical owns the root. DocFX is copied to `/api/dotnet/`, rustdoc
  to `/api/rust/`, and Python is rendered by mkdocstrings at `/api/python/`. `docs/api/index.md` is the API landing
  page.
- Versioning, PDF, and offline bundles are deferred; the first release publishes the current version only. The layout
  leaves room for versioned subpaths later.
- Docs-as-code: every feature specification writes or updates its documentation; this specification assembles,
  edits, and validates rather than inventing feature docs at the end.

### 3. Repository layout

```text
zensical.toml                  # project config: docs_dir = "docs", site_dir = "site"
docs/
├── index.md                   # landing page
├── getting-started/           # installation, quickstart, first-project
├── user-guide/                # projects, particles, structure, transitions, energy, lattice,
│                              # simulations, parameterization, job-templates, building,
│                              # running, results, visualization, mmcfe
├── physics/                   # overview, monte-carlo, kmc, mmc, energies, symmetry,
│                              # transport, tracking, units-constants
├── tutorials/                 # ceria-kmc, ceria-mmc, barium-zirconate, vehicle-mechanism,
│                              # parameter-sweep, hpc-campaign, result-analysis
├── reference/                 # cli, project-format, msl-format, msr-format, mcs-format,
│                              # job-folder, diagnostics, file-layout, extension-abi
├── performance/               # benchmarks, hpc, profiling, large-campaigns
├── troubleshooting/           # faq, errors, installation, performance
├── migration/                 # clean-break, recreating-projects, result-differences
├── examples/                  # index, ceria, barium-zirconate, vehicle, publications
├── glossary/                  # index, notation, units
└── api/                       # index; dotnet/rust/python landing pages
dev/docs/                      # internal engineering docs, never published
├── development/               # architecture, code-structure, design-decisions,
│                              # compilation-pipeline, solver-architecture, ui-architecture,
│                              # testing-and-parity, contributing, release
├── specifications/            # normative engineering specifications
├── process/                   # workflow and craft guidance
└── adr/                       # architecture decision records
tools/docfx/docfx.json         # DocFX configuration for the .NET API
```

### 4. Required content

These sections are mandatory for the first release:

1. **Getting started** — installation for Windows/Linux/macOS; prerequisites (.NET, solver, GPU); a quickstart with
   the ceria sample; first project, first package, first run, first result.
2. **User guide** — project lifecycle; particles/sets, structure/sites, transitions, energy, lattice/doping,
   simulations; parameterization and job templates; building, running, collecting, visualizing, MMCFE. Every screen
   has a task-oriented page and a screenshot.
3. **Physics** — fixed-lattice Monte Carlo and the MMC/KMC distinction; transition-state theory, detailed balance,
   acceptance; KMC normalization, time step, selection; pair/cluster/site energy and transition-state energy;
   space-group symmetry, P1 expansion, and fixed positions; transport (mobility, conductivity, Nernst–Einstein,
   Haven ratio); tracking (global/mobile/static, MSD, diffusion, correlations); units, constants, sign conventions,
   and known approximations.
4. **Tutorials** — ceria KMC; ceria MMC; Y-doped BaZrO₃ hydration/transport; vehicle/interstitialcy mechanism;
   temperature/doping parameter sweep; HPC campaign; result analysis and plots.
5. **CLI and formats reference** — `mocassin` and `mocassin-sim` commands, options, exit codes, JSON events; project
   JSON, `.msl`, `.mcs` MessagePack schema, extension ABI; diagnostics catalog and file-layout contract.
6. **Developer architecture guide (internal)** — maintained under `dev/docs/development/`, outside the published
   site: repository/module structure; dependency rules and data flow; design decisions linking ADRs; compiler
   pipeline, solver architecture, Avalonia MVVM/rendering, result evaluation; testing, parity, fuzzing, and release
   process; how to add a model domain, transition mechanism, evaluation, or UI editor.
7. **Performance and HPC guide** — benchmark methodology; memory/parallelism model; SLURM/PBS workflows;
   large-campaign layout and collection; profiling and troubleshooting slow jobs.
8. **Troubleshooting and FAQ** — installation, GPU/Vulkan fallback, solver aborts, validation errors, package corruption,
   broken links.
9. **Migration and clean-break guide** — no legacy import; how to recreate a legacy `.mocprj`; expected result
   differences (MessagePack state, attempt histograms, corrected formulas); citation and attribution.
10. **Glossary, notation, units** — symbols, indices, unit conventions, Kröger–Vink notation, acronyms.
11. **Examples and publications** — downloadable sample projects, command transcripts, reference publications, and
    citation guidance.
12. **API reference** — .NET via DocFX, Rust via rustdoc, a landing page, cross-links to guides, and a "how to read
    the API docs" note.

### 5. API reference build

**.NET**

- `tools/docfx/docfx.json` configures metadata from `src/dotnet/`.
- Build with the pinned `docfx` .NET tool (`dotnet tool restore` plus `dotnet docfx`).
- Enable XML documentation generation for all public libraries.
- Treat missing XML docs on public APIs as warnings or errors in CI.
- Copy DocFX output to `site/api/dotnet/`.

**Rust**

- `cargo doc --manifest-path src/rust/Cargo.toml --workspace --no-deps`.
- Enable `#![deny(missing_docs)]` on public crates.
- Copy `target/doc/` to `site/api/rust/`.
- Keep crate-level docs linking to narrative architecture and physics pages.

**Python**

- `docs/api/python/index.md` uses mkdocstrings directives (`::: mocassin`, `::: mocassin.evaluate`, etc.).
- The docs build installs the package in editable mode so docstrings and type hints resolve.
- Zensical renders `/api/python/` natively; no copied HTML.
- Missing docstrings or import failures fail the docs build.

**Cross-links**

- `docs/api/index.md` links to the API trees.
- Narrative pages link to stable API paths (`/api/dotnet/...`, `/api/rust/...`).
- API landing pages include a "back to guide" link.
- The site link checker checks narrative links; DocFX/rustdoc check API-internal links.
- Unified search across narrative and API is deferred; each generated API keeps its own search.

### 6. Build and publication

```bash
# narrative + combined site
zensical build --strict

# .NET API
dotnet tool restore
dotnet docfx tools/docfx/docfx.json -o artifacts/docfx

# Rust API
cargo doc --manifest-path src/rust/Cargo.toml --workspace --no-deps

# Python docs are rendered by Zensical/mkdocstrings during the narrative build.

# combine (placeholders live at site/api/dotnet/index.html and site/api/rust/index.html)
mkdir -p site/api/dotnet site/api/rust
cp -r artifacts/docfx/. site/api/dotnet/
cp -r target/doc/. site/api/rust/
```

- The documentation build scripts are extended here to build and copy DocFX/rustdoc.
- `tools/docs/serve.sh` runs `zensical serve` for authoring.
- The Python package is installed in the docs environment before `zensical build`.
- The docs CI already builds Zensical strictly; this specification adds DocFX/rustdoc jobs and combined-artifact
  checks.
- Publish the `site/` artifact on release tags. If GitHub Pages is available, deploy there; otherwise attach the
  site archive to the release.
- Do not commit generated API HTML or `site/`. API placeholders keep the narrative build strict-clean; run the
  final link check again after copying generated API output over them.
- A requirements file pins Zensical and Markdown extensions.

### 7. Content responsibility

| Content | First written by | Finalized here |
| --- | --- | --- |
| Installation/quickstart/first project | 23, 26 | yes |
| User guide (model domains) | 03–06, 24–25 | yes |
| User guide (build/run/results/MMCFE) | 12, 26, 28 | yes |
| CLI reference | 12, 19 | yes |
| Project/.msl/.mcs/extension formats | 01, 11, 18, 19 | yes |
| Diagnostics | 07 | yes |
| Physics/units/formulas | 15–18, 20 | yes |
| Developer architecture | 00–02, 08, 13–21, 29 | yes |
| Tutorials | 26, 28, 29 | yes |
| Performance/HPC | 19, 29 | yes |
| Migration/clean-break | 00, this specification | yes |
| Examples/publications | 29, this specification | yes |
| Python API | 22 | yes |
| API landing/links | 22, this specification | yes |

Every feature's definition of done includes updating its docs page. This specification verifies completeness,
consistency, and buildability.

### 8. Documentation quality rules

- Every page starts with a one-sentence purpose and intended audience.
- Every command is copy-pasteable and uses placeholders consistently.
- Every tutorial has prerequisites, steps, expected output, and troubleshooting.
- Physics pages state assumptions, units, and sign conventions; equations are testable against the code.
- Architecture pages link ADRs rather than duplicating decisions.
- Screenshots use the current UI and include alt text.
- No dead links, orphan pages, or placeholder "TODO" in a release build.
- API docs are generated from source; no hand-maintained duplicate API pages.
- English first; localization is deferred.

## Interfaces and contracts

- One published site: narrative at `/`, .NET API at `/api/dotnet/`, Rust API at `/api/rust/`, Python API at
  `/api/python/`.
- `zensical.toml` defines `docs_dir = "docs"` and `site_dir = "site"`; API output is copied into `site/api/**`.
- The release consumes the exact `site/` artifact produced here; it does not rebuild docs ad hoc.
- Generated API output and site build output are never committed.
- Documentation content derives from the implementation and the contract manifest; no duplicate API prose.
- The site is buildable locally and in CI with pinned tool versions.

## Acceptance criteria

- `zensical build --strict` succeeds with no broken links or anchors.
- DocFX builds the .NET API with no missing-doc errors for public APIs.
- `cargo doc --workspace --no-deps` builds the Rust API with no warnings.
- mkdocstrings renders the Python API at `/api/python/` with no import or docstring failures.
- The combined site serves narrative pages at `/` and API docs at `/api/dotnet/`, `/api/rust/`, and `/api/python/`.
- All required sections exist and are reachable from navigation.
- No placeholder or TODO pages remain except API landing placeholders replaced by generated output; every narrative
  navigation entry has real content.
- The ceria tutorial can be completed using only the docs and samples.
- Every public GUI screen has a user-guide page and screenshot.
- Physics pages match implemented formulas and units tests.
- Migration/clean-break and glossary pages are present.
- The released artifact contains the complete combined site.
- The published site contains only user, physics, reference, tutorial, performance, troubleshooting, migration,
  example, glossary, and API pages.

## Test strategy

| Test | Assertion |
| --- | --- |
| Zensical build | Strict mode, no broken links or anchors |
| DocFX | API metadata/build; public docs coverage |
| rustdoc | `cargo doc`; missing-docs deny |
| mkdocstrings | Python import and docstring rendering under `/api/python/` |
| Navigation | Every required page reachable |
| Tutorials | Commands run against samples |
| Cross-links | Narrative and API links resolve |
| Screenshots | Present and current |
| Search | Narrative search returns key pages |
| Exclusions | The site contains only publishable content |
| Artifact | Release contains the combined site |

## Dependencies

- Depends on specs 19, 21, 22, and 28 for CLI, analysis, Python, and run/monitoring content.
- Uses [`../adr/0008-standalone-documentation-toolchain.md`](../adr/0008-standalone-documentation-toolchain.md) for
  the Zensical/DocFX/rustdoc/mkdocstrings decision.
- Consumes the contract manifest and generated API metadata from specs 00–22.
- Constrains spec-31, which packages the completed `site/` artifact.
- Open question: GitHub Pages availability determines whether the site is deployed or attached to the release;
  either satisfies publication.

## Risks

| Risk | Mitigation |
| --- | --- |
| Docs drift from code | Docs-as-code per feature, CI build/link checks, tutorial smoke tests |
| Zensical is 0.x | Pin the version; keep content standard Markdown/MkDocs-compatible |
| DocFX/rustdoc navigation mismatch | Narrative navigation stays authoritative; API landing and cross-links |
| API docs missing comments | Treat missing XML docs, rustdoc, and Python docstrings as errors in CI |
| Large site/build time | Cache dependencies; build API docs only when source changes |
| Screenshot churn | Automate screenshots where possible and inspect per release |
