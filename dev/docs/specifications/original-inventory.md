# Original Solution Inventory and Mapping

This page records what exists in the archived `seb-eis/mocassin` repository and where each concern is addressed
in the new architecture. It is a navigation aid, not a line-by-line port list.

## Original repository at a glance

| Area | Original location | Size / notes |
| --- | --- | --- |
| Foundation libraries | `src/ModelBuilder/ICon.Framework.Shared`, `ICon.Framework.Mathematics` | ~11k LOC, netstandard2.0 |
| Symmetry | `src/ModelBuilder/ICon.Framework.Symmetry` | ~5.3k LOC + 274-setting SQLite DB |
| Model | `src/ModelBuilder/ICon.Model` | ~24k LOC, six domains + manager/cache framework |
| Translator | `src/ModelBuilder/ICon.Model.Translator` | ~12k LOC, EF Core `.msl`, native struct blobs |
| UI data | `src/ModelBuilder/Mocassin.UI.Xml` | ~8k LOC, SQLite + JSON project graph |
| Desktop GUI | `src/ModelBuilder/Mocassin.UI.GUI` | ~30k LOC, WPF/HelixToolkit/SharpDX |
| Evaluation | `src/ModelBuilder/Mocassin.Tools.Evaluation` | ~5.2k LOC, result API |
| UAccess | `src/ModelBuilder/Mocassin.Tools.UAccess` | ~0.8k LOC, unsafe `.mcs` reader |
| Installer | `src/ModelBuilder/Mocassin.UI.Installer` | WiX MSI, Windows-only |
| Solver | `src/McSolver` | C11, ~11k LOC excluding the SQLite amalgamation |
| HPC scripts | `src/McSolver/Scripts` | Python wrappers, SLURM/MPI, collector |
| Docs | `docs/` | User guide, API guide, build VM setup, example project |

## Project mapping

| Original | New | Notes |
| --- | --- | --- |
| `Mocassin.Framework` | `Mocassin.Core` (selected utilities) | Only what is needed; no reflection pipelines, Rx messaging, or EF/Core wrappers |
| `Mocassin.Mathematics` | `Mocassin.Symmetry` + `Mocassin.Core` | Exact geometry, units, no tolerance-based sorted sets |
| `Mocassin.Symmetry` | `Mocassin.Symmetry` | New embedded catalog, exact integer operations, fixed group 47 |
| `Mocassin.Model` | `Mocassin.Core` (immutable model) | Definition only; no mutable manager/cache/event graph |
| `Mocassin.Model.Translator` | `Mocassin.Compilation` + `Mocassin.Packages` | Pure compiler, new package format |
| `Mocassin.UI.Data` | `Mocassin.Core.Project` | New JSON project format; no SQLite/JSON.NET graph |
| `Mocassin.UI.GUI` | `Mocassin.App*` + `Mocassin.Rendering` | Avalonia, new MVVM stack and information architecture |
| `Mocassin.Tools.Evaluation` | `Mocassin.Results` | New streaming API and corrected formulas |
| `Mocassin.Tools.UAccess` | `Mocassin.Results` | Safe MessagePack reader; no pinned whole-file buffers |
| `Mocassin.UI.Installer` | Packaging/release | Cross-platform archives/packages instead of MSI |
| `docs/userguide-md`, `docs/old-guide` | `docs/` Zensical site | Rewritten user guide, physics, tutorials, developer guide, reference; legacy docs not copied |
| New Python analysis | `src/python/` (`mocassin-analysis`) | Read-only `.mcs` reader, multi-file helpers, pytest, mkdocstrings |
| `Mocassin.Simulator` (C) | `mocassin-sim` (Rust) | Process-per-job, new package reader, statistical parity |
| `Mocassin.Utility` (C) | `mocassin` CLI | Useful utilities folded into the new CLIs |
| Python HPC scripts | `tools/hpc` + `mocassin collect` | Thin SLURM/PBS wrappers; validated collection |
| MMCFE extension | Built-in extension / `mocassin-extension` | New ABI and log format; legacy `mmcfelog.db` not read |

## Model domain inventory

### Particles

| Original feature | New | Notes |
| --- | --- | --- |
| Particle (name, symbol, charge, vacancy) | `Mocassin.Core` | Immutable record, typed IDs |
| Implicit void particle at index 0 | `Mocassin.Core` / compiler | Reserved; not stored; the compiler assigns index 0 |
| Particle set (ordered, first = default) | `Mocassin.Core` | Immutable, bitmask in compiler |
| 63 custom particle limit | `Mocassin.Core` | Enforced |
| Drag-and-drop set editing | GUI model editors | Avalonia drag/drop + keyboard |
| Mass symbol semantics | Transition model / compiler | Used in rule conservation |

### Structure

| Original feature | New | Notes |
| --- | --- | --- |
| Space group selection (274 settings) | Symmetry / GUI | New catalog, exact operations, fixed group 47 |
| Space-group operation list | Symmetry / GUI | Read-only details panel |
| Cell parameters with crystal-system locks | Symmetry / GUI | Corrected cell transform |
| Stable/unstable cell sites | Model / GUI | Typed, validated |
| P1/Wyckoff expansion preview | Symmetry / GUI | Canonical order contract |
| Dummy positions | Model / GUI | Visual only |
| Site overlap validation | Model | Exact orbit comparison |
| Multi-project library | GUI workspace | Replaced by workspace + one project per file |

### Transitions

| Original feature | New | Notes |
| --- | --- | --- |
| State changes [D,A] | Transition model | Typed |
| State-change groups | Transition model | Mixed physical/charge rejected |
| Abstract chains with D/S connectors | Transition model | Six patterns + custom |
| 2-site MMC | Transition model / compiler / MMC engine | Forward + inverse rules |
| 3-site migration | Transition model / compiler / KMC engine | Forward + inverse incl. chiral |
| 5-/7-site interstitialcy | Transition model / compiler | Unidirectional |
| 5-/6-site vehicle | Transition model / compiler | Unidirectional, static linkers |
| Charge transfer/polaron hop | Transition model / compiler | Charge conservation |
| Reference path symmetry extension | Compiler | Canonical path expansion |
| Rule generation/dependent rules | Compiler | Hash-based, conservation-first |
| Transition preview | GUI transition editors | State matrices + rule count |

### Energy

| Original feature | New | Notes |
| --- | --- | --- |
| Stable environment cutoff | Energy model | — |
| Hollow-sphere filters | Energy model / GUI | Symmetric, validated |
| Unstable environments per site | Energy model / GUI | — |
| Auto-sampled pair interactions | Compiler | Reference-site shell reduction with shared `EnergyId` across P1 multiplicity, stable particle-exchange symmetry, chiral linking |
| Group interactions (up to 9 positions) | Energy model / compiler | Center + 8 offsets |
| Site/defect energies | Parameterization template / GUI | Moved out of the model by ADR 0020; original GUI edited model values |
| Pair/cluster energy tables | Compiler / package writer | Dense arrays in compiled package |
| Permutation/cost limits | Energy model / validation | Preview and warnings |
| Chiral pair linking | Energy / compiler / parameterization | Single shared energy table; reciprocal chiral links preserved, self-inverse shells achiral |

### Lattice and simulations

| Original feature | New | Notes |
| --- | --- | --- |
| Implicit default building block | Lattice model / jobs | Derived |
| Occupation exchanges | Lattice model | Reusable pool |
| Ordered dopings + priority | Lattice model / jobs | Unique priority |
| Dependent/counter doping | Lattice model / jobs | Exact charge ratio |
| Doping truncation/charge compensation | Jobs | Deterministic, reported |
| Uniform random dopant placement | Jobs | Deterministic per-job seed |
| MMC/KMC simulation definitions | Simulation model | All original settings |
| Transition assignment | Simulation model / GUI | Kind-filtered |
| Execution flags | Simulation / solver | NoSaving/NoJumpLogging/UseFastExp/Deterministic |
| RNG seed | Simulation / jobs | Optional; derived per job |

## Build and parameterization inventory

| Original feature | New | Notes |
| --- | --- | --- |
| Parameterization template creation | Parameterization | From compiled model, stable IDs |
| Pair/group energy editing | Parameterization / GUI | Virtualized grids, bulk edit |
| Attempt frequency editing | Parameterization / GUI | Default 1e13 Hz |
| Chiral mirroring | Parameterization / GUI | Single storage |
| Model hash compatibility | Parameterization | SHA-256, stable across processes |
| Template migration/rebase | Parameterization / GUI | Diff + report; no silent reuse |
| Site energies in template | Parameterization | Template-owned `siteEnergies` (ADR 0020); new capability replacing model placement |
| Job collections/configurations | Jobs | Inheritance, overrides |
| Job multiplier/duplicates | Jobs | Deterministic seeds |
| Selection optimizers | Jobs | Apply once, correctly |
| Lattice size/doping values | Jobs | Preview + charge report |
| Build template (model+param+job set) | Jobs / build CLI | Explicit IDs |
| Create/append package builds | Package writer | Create/overwrite; append is not a v1 feature |
| 99,999-job cap | Jobs | Removed; warning at 10k |
| Build progress/cancel/log | Build CLI / GUI | Shared event stream |
| Metadata table | Package / results | Job metadata query joined with `.msr` results |

## Solver inventory

| Original feature | New | Notes |
| --- | --- | --- |
| MMC/KMC unified context | Rust simulation context | Data-oriented context |
| Rejection KMC | KMC engine | Preserved selection/normalization semantics |
| KMC pre-run + auto/fixed normalization | KMC engine | `K_auto`, `K_fix` |
| Electric field | Energy/KMC engines | Field factors and tests |
| MMC equilibrium break | MMC engine | Configurable window/tolerance |
| Pair/cluster/site energies | Energy engine | Dynamic S2 first, static later |
| Fast exp | Energy engine | Optional, bounded error |
| Global/mobile/static trackers | Tracking | — |
| Jump histograms | Tracking | Attempt + accepted semantics |
| Statistics/stdout | Tracking | Compatible spirit, documented units |
| `.mcs` state | Tracking | New MessagePack format |
| Resume | KMC/tracking | Signature-checked |
| Extensions/MMCFE | Solver CLI / GUI | New ABI, opt-in |
| HPC scripts | Solver CLI | SLURM/PBS, batch runner |
| PCG32 bit-exact trajectories | — | Replaced by ChaCha12 statistical parity (ADR 0005) |

## Evaluation inventory

| Original feature | New | Notes |
| --- | --- | --- |
| `MslEvaluationContext` | Results | `ResultPackage`, read-only SQLite |
| `JobContext` + `McsReader` | Results | Safe MessagePack reader |
| Particle count/meta | Results | — |
| Global/mobile/static tracking | Results | — |
| Displacement/MSD/diffusion | Results | Correct units |
| Ensemble/transition mobility, conductivity | Results | Correct Nernst–Einstein |
| Correlation/Onsager | Results | Symmetric matrix |
| Coordination analysis | Results | Sorted shells |
| Jump statistics | Results | Attempt vs accepted |
| MMCFE evaluation | Results / GUI | New log format |
| `.dat` export | Analysis | CSV/JSON/plots/reports |
| Scripting API | Results / CLI | Public .NET API + CLI |

## GUI inventory

| Original screen/feature | New | Notes |
| --- | --- | --- |
| Main shell, tabs, consoles, status | GUI workspace | Avalonia, dockable later |
| Project new/open/save/close | GUI workspace | One project/file + workspace |
| Solution explorer | GUI workspace | Tree + document tabs |
| Particle/set editor | GUI model editors | Drag/drop + keyboard |
| Structure editor + P1 preview | GUI model editors | — |
| Transition editors | GUI model editors | Visual chain builder |
| Energy editor | GUI model editors | Radial filters, cluster preview |
| Lattice/doping editor | GUI model editors | Doping sequence + preview |
| Simulation editor | GUI model editors | KMC/MMC forms |
| Parameterization editor | GUI build UI | Signature/rebase/completeness |
| Job template editor | GUI build UI | Tree + preview |
| Build/deploy UI | GUI build UI | Progress/cancel/summary/verify |
| 3D viewer | GUI 3D viewer | New cross-platform renderer |
| Model validator | GUI validation / validation | Problems panel + navigation |
| MMCFE import tool | GUI MMCFE | New log format |
| Lattice recycle tool | GUI run monitoring | — |
| Charts/analysis | GUI run monitoring / analysis | New capability |
| Run monitoring | GUI run monitoring | New capability |
| Undo/redo | GUI editing | New capability |
| Accessibility | GUI workspace | New capability |

## Intentional replacements and non-goals

| Original | New approach | Reason |
| --- | --- | --- |
| `.mocprj` SQLite + JSON.NET graph | Versioned JSON project | Clean break, stable IDs, no CLR types |
| `.msl` EF Core + native blobs | SQLite + MessagePack/Zstd | Cross-language, versioned, safe |
| `.mcs` raw buffer | MessagePack state document | Safe, versioned, bounded, documented; SHA-256 in `.msr` |
| PCG32 exact trajectories | ChaCha12 statistical parity | Portable, maintainable, validated by observables |
| WPF/SharpDX/Win64 | Avalonia/Silk.NET cross-platform | Required portability |
| MSI installer | Archives/packages | Cross-platform release |
| Multiple projects per file | One project per file + workspace | Simpler, safer persistence |
| Local-only deploy | Local + optional remote | Usability improvement |
| No undo/redo, no charts, no run monitor | Added | Modern UX |
| Legacy file import | None | Owner decision (ADR 0001) |
