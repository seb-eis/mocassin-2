# Toolchain

The development image provides the host and container tooling needed to build, test, document, and release
MOCASSIN. It is defined in [`dev/mocassin.containerfile`](../../../dev/mocassin.containerfile).

The image depends only on the `opencode:base` image from
[`seb-eis/opencode-container`](https://github.com/seb-eis/opencode-container), built from its
`variants/base.containerfile`. That repository is not modified.

The same tools can be installed on a normal workstation or container for direct development without opencode; the
image is one packaged way to provide them. Keep the image pins and the project tool manifests (`global.json`,
`Directory.Packages.props`, `Cargo.toml`, `tools/docs/requirements.txt`) aligned.

## Base image

| Tool | Use | Notes |
| --- | --- | --- |
| Node 26 / npm, OpenCode CLI | Tooling only | Version follows `opencode:base`; not a MOCASSIN runtime dependency. |
| git, git-lfs, curl, ca-certificates | Repository and downloads | — |
| sqlite3, zstd | Package/state inspection | — |
| jq, rg, fd, tree, file, unzip/zip, xxd | General inspection and scripts | — |
| shellcheck, shfmt | Shell script gates | — |
| openssl | Hashing and release tooling | — |

Everything else below is installed by `dev/mocassin.containerfile`, except project-local packages that
NuGet, Cargo, or pip restore.

## System and platform packages

### GUI, Skia, and headless graphics

| Package group | Use | Notes |
| --- | --- | --- |
| `fontconfig`, `fonts-dejavu-core`, `fonts-liberation` | Deterministic text and screenshots | Run `fc-cache -f`. |
| `libfontconfig1`, `libfreetype6`, `libharfbuzz0b`, `libpng16-16`, `libglib2.0-0` | SkiaSharp/Avalonia native text and image stack | — |
| `libx11-6`, `libx11-xcb1`, `libxcb1`, `libxext6`, `libxrender1`, `libxfixes3`, `libxrandr2`, `libxi6`, `libxcursor1`, `libxinerama1`, `libxcomposite1`, `libxdamage1`, `libxtst6`, `libxss1`, `libxkbcommon0`, `libxkbcommon-x11-0`, `libxxf86vm1`, `libxshmfence1`, `libice6`, `libsm6` | Avalonia X11 backend and input | — |
| `libgl1`, `libegl1`, `libgles2`, `libglx-mesa0`, `libegl-mesa0`, `libgl1-mesa-dri`, `libgbm1`, `libdrm2` | OpenGL/EGL; software rendering for CI | — |
| `mesa-utils` | `glxinfo` verification | — |
| `xvfb`, `xauth`, `x11-utils` | Headless GUI and screenshot runs | Use `LIBGL_ALWAYS_SOFTWARE=1`. |
| `libwayland-client0`, `libwayland-cursor0`, `libwayland-egl1` | Optional Wayland backend | Only if the backend is exercised. |
| `libvulkan1`, `vulkan-tools`, `mesa-vulkan-drivers` | Optional renderer-backend spike | — |
| `libdbus-1-3`, `libgtk-3-0`, `xdg-utils` | Native dialogs/portals | Tests use fake pickers. |

### Native diagnostics and compilation

| Tool | Use | Notes |
| --- | --- | --- |
| `linux-perf` | Solver/CPU profiling and flamegraphs | In the default opencode container `perf` is installed but blocked by `perf_event_paranoid=3` and `cap-drop=ALL`; use Valgrind/Callgrind or grant `PERFMON` explicitly. |
| `valgrind` | Native memory diagnostics | Miri is preferred for Rust. |
| `clang`, `lld`, `llvm` | NativeAOT and fuzzing | The image has 19.1.7 (observed apt resolution, not a containerfile pin); `Microsoft.DotNet.ILCompiler` 11.0.0 is restored per publish. The AOT gate fails on absence, not on a version mismatch. |
| `libssl-dev` | Cargo tool builds | — |
| `zlib1g-dev` | NativeAOT link prerequisite | The image installs it. |

## .NET / C#

| Tool | Use | Notes |
| --- | --- | --- |
| .NET SDK 11.0.x | All managed builds | Installed by the MOCASSIN image (`11.0.100` only); pin `11.0.100` in `global.json` with `rollForward: latestPatch`. |
| `dotnet format` | Formatting gate | Built into the installed SDK. |
| DocFX 2.81.0 | .NET API reference | About 300 MB installed. Install as a global tool; add `~/.dotnet/tools` to `PATH`. |
| `dotnet-reportgenerator-globaltool` 5.6.0 | Coverage report aggregation | 5.6.0 is the first release with a `tools/net11.0/any` asset. |
| `dotnet-counters`, `dotnet-trace`, `dotnet-dump` | .NET runtime diagnostics | `perf` remains the primary profiler. |
| `Microsoft.DotNet.ApiCompat.Tool` 11.0.100 | Public-API compatibility gate | Declare it in `.config/dotnet-tools.json`. The 11.0.100 package ships a `tools/net10.0/any` asset with `rollForward: Major`, so it runs on the .NET 11 runtime. |
| Avalonia, CommunityToolkit.Mvvm, LiveCharts2, Silk.NET | GUI and 3D | NuGet packages, restored per repo. |
| MessagePack, Microsoft.Data.Sqlite | Package/state and results | NuGet packages. |
| xUnit, FsCheck, FluentAssertions | Tests | Project-local. |
| `System.Numerics.Tensors` | Vectorized evaluations | Project-local. |
| `Microsoft.CodeAnalysis.PublicApiAnalyzers` | Public API analyzer | Project-local. |
| Serilog | Application logging | Project-local. |

**Native Zstandard licensing.** The in-box `System.IO.Compression.Zstandard*` API is part of the MIT-licensed
.NET runtime. The native zstd implementation that the runtime wraps is **BSD-3-Clause**, and the runtime's own
third-party notices carry it. The repository ships framework-dependent assemblies and does not redistribute the
runtime, so `NOTICE.md` is unchanged. A self-contained, single-file, or NativeAOT artifact must carry the
runtime's third-party notices, including the BSD-3-Clause zstd notice.

## Rust

| Tool / component | Use | Notes |
| --- | --- | --- |
| Rust stable 1.99.1, Cargo, rustfmt, clippy | All Rust builds | Keep warnings and formatting gates. |
| `cargo-binstall` 1.26.2 | Image build | Speeds up installing the other Cargo tools. |
| `cargo-deny` 0.20.2 | License/advisory/dependency policy | — |
| `cargo-llvm-cov` 0.9.1 | Rust coverage | Needs `llvm-tools-preview`. |
| `llvm-tools-preview` | Coverage | Install via `rustup component add`. |
| `cargo-fuzz` 0.13.2 | Fuzz `.msl`/`.mcs`/extension-config readers | On Linux use `--target x86_64-unknown-linux-gnu`; the default musl target is incompatible with ASAN. |
| Nightly Rust toolchain | `cargo-fuzz` | Use `--profile minimal`. |
| `miri`, `rust-src` | Unsafe-code validation | Nightly components. |
| `cargo-insta` 1.49.0 | Snapshot review | `insta` crate tests run without the CLI. |
| `cargo-nextest` 0.9.150 | Faster test execution | Optional for all tiers. |
| `cargo-flamegraph` | Flamegraphs | Uses `perf`. |
| `cargo-audit` 0.22.2 | Alternative advisory scan | Do not run both `cargo-audit` and `cargo-deny` as gates. |
| serde, rmp-serde, rusqlite, zstd, clap, thiserror, tracing, rand_chacha, proptest, criterion, insta | Solver libraries and tests | Cargo dependencies; no image install. |

## Python

Debian marks Python as externally managed. `pip install --user` fails; use a dedicated venv or `pipx`. Do not use
`--break-system-packages`. The image uses one venv at `/home/node/.venvs/mocassin` for docs, tests, and packaging.

| Tool / package | Use | Notes |
| --- | --- | --- |
| Python 3.11–3.13, pip, venv | Python builds and tests | The image installs 3.13; CI runs 3.13 automatically, 3.11/3.12 manual/nightly. |
| `pipx` | Alternative to the dedicated venv | The image uses the venv. |
| `zensical` 0.1.1 | Narrative docs build | 0.1.x beta; pin exactly. |
| `mkdocstrings[python]` 1.0.8 | Python API reference | Pulls `mkdocs`, `mkdocstrings-python` 2.0.10, `mkdocs-autorefs`, `griffe`. |
| `pytest` 9.2.0 | Python tests | — |
| `pytest-cov` 7.1.0 | Coverage | — |
| `hypothesis` 6.170.14 | Property-based reader/aggregation tests | — |
| `numpy` 2.5.4 | Array API | — |
| `msgpack` 1.2.4 | Projection fixture checker and `.mcs` reader | — |
| `build` 1.6.1 | Wheel/sdist build | — |
| `twine` 7.0.0 | PyPI upload/check | — |
| `mypy` 2.4.1 | Static type checking | `ruff` is already present. |
| `ruff` 0.17.3 | Python lint/format | Installed in the MOCASSIN Python venv. |

Project-local Python dependencies for `mocassin-analysis`: `msgpack`, `numpy`, `pytest`, `pytest-cov`,
`hypothesis`, `mkdocstrings[python]`, `build`. Keep the exact pins in `src/python/pyproject.toml` and
`tools/docs/requirements.txt`.

## Documentation, CI, and release

| Tool | Use | Notes |
| --- | --- | --- |
| Zensical + mkdocstrings | Narrative and Python API docs | Covered above. |
| DocFX | .NET API docs | Covered above. |
| rustdoc | Rust API docs | Ships with the Rust toolchain; `cargo doc`. |
| `actionlint` | Validate `.github/workflows/ci.yml` | Optional. |
| `tools/ci_status.py` | Read-only public GitHub CI status | Repository-local Python 3 standard-library helper. No package install, `gh`, or token is required; `GH_TOKEN` is optional per command. |
| `gh` | Release/PR automation | CI status uses `tools/ci_status.py`. Do not use `gh auth login`; derive `GH_TOKEN` per command. |
| `syft` | CycloneDX/SBOM generation | Optional release tool. |
| `grype` | Artifact vulnerability scanning | Optional release tool. |
| `cosign` | Signing/provenance | Optional release tool. |
| `pandoc` | PDF/offline docs | Deferred. |
| `mermaid-cli` | Static Mermaid rendering | Deferred; Zensical renders Mermaid client-side. |

## Image strategy

```text
dev/mocassin.containerfile
```

The image builds **only** from the `opencode:base` image:

```dockerfile
ARG BASE_IMAGE=opencode:base
FROM ${BASE_IMAGE}
```

The base image must be built separately before this image:

```sh
# In a checkout of https://github.com/seb-eis/opencode-container:
git clone https://github.com/seb-eis/opencode-container
cd opencode-container
make base

# In the MOCASSIN repository:
cd /path/to/mocassin
podman build -f dev/mocassin.containerfile -t opencode:mocassin .
```

The resulting `opencode:mocassin` image is the base for the MOCASSIN coding agent. The same requirements can be
installed directly on a workstation or another container if opencode is not used.

The containerfile has no `COPY`/`ADD` step, so it does not depend on the build context.

| Tier | Contents | Approx. addition over `opencode:base` |
| --- | --- | --- |
| Implementation | .NET SDK, stable Rust, Python/venv, GUI/headless libs, Zensical/mkdocstrings, DocFX, Python test tools, `cargo-deny`, `cargo-llvm-cov`, `linux-perf`, `clang`/`lld`/`llvm` 19.1.7, `Microsoft.DotNet.ILCompiler` 11.0.0 | ~3.7–4.2 GB installed |
| Fuzzing extras | Nightly + Miri, `cargo-fuzz`, `cargo-insta`/`nextest`/`flamegraph` | ~0.1–0.5 GB installed |
| Release-only | `syft`, `grype`, `cosign`, `gh`, `actionlint` | ~0.1–0.2 GB installed |

Approximate total for the full development image: **~4.0–4.7 GB installed**, **~1.5–2.0 GB compressed**. DocFX
alone is about 300 MB installed; the .NET and Rust toolchains are the largest contributors.

The image installs clang/lld/llvm 19.1.7 and restores ILCompiler 11.0.0. The versions are the observed
apt/NuGet resolution, not a containerfile pin. The AOT gate fails on absence, not on a version mismatch.

The committed `mocassin.containerfile` includes the implementation and fuzzing tools. Release-only tools stay
commented until packaging so the image does not carry unreviewed signing/SBOM dependencies during core
development.
