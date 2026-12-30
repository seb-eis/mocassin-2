# Open Decisions and Deferred Scope

This page records decisions that are not final and scope that is intentionally deferred. A settled decision
lives in an ADR or in [Data contracts](data-contracts.md); this page holds only what remains open.

## Open decisions

| Topic | What must be decided | Current default until decided |
| --- | --- | --- |
| 3D backend | Resolved by owner and ADR 0023: native Vulkan (Silk.NET.Vulkan 2.23.0) on Windows/Linux with offscreen compositing, shared software 2D projection fallback everywhere, no OpenGL, macOS software mode now, Metal deferred behind backend-neutral seams; hardware validation deferred/unverified with durable runbook. | Record hardware evidence before calling Vulkan verified and before starting Metal; keep deterministic CPU/lavapipe evidence for CI. |
| AOT / single-file CLI | Whether SQLite and MessagePack, plus the Windows and macOS RIDs, permit `PublishAot` or single-file publication for the CLI and tools. `System.CommandLine` is already verified AOT/trim-clean on `net11.0`/`linux-x64`; the `netstandard2.0` asset and Windows/macOS AOT are untested. | Normal self-contained publish; the GUI is not AOT. |
| Update mechanism | Whether to ship any updater at all. | Offline-first: no auto-update; users install new releases through the package/installer. |
| SDK feature band | Whether to stay on the `11.0.1xx` band with `latestPatch` or move to a later feature band (which can change analyzers and generated code). | Stay on `11.0.100`; any move is an explicit recorded change. |
| Remote deploy | Whether SSH/SFTP deploy ships in the first release. | Local build plus HPC scripts only. |
| `.msr` tuning | The journal mode, locking, and state spill are settled; the embedded-size cap and retention defaults may be tuned after benchmarks. | `journal_mode=DELETE`, one collector, embed up to 1 GiB then external state files, no auto-delete. |
| Payload-internal energy fields in the manifest | Whether `contracts/manifest.json` should enumerate the model payload's `energy` structure instead of keeping it as `additionalProperties: true`. Tightening it would change the generated package-payload schema and add checks for occupation codes, expansion maps, energies, and the particle-table mapping. | Keep the open-object granularity; the inner fields are normatively documented in [Data contracts §3.3](data-contracts.md#33-compiled-model-payload) and [`.msl` format](../../../docs/reference/msl-format.md). |
| Transition compile preview | Add the additive `Mocassin.Packages.TransitionRulePreviewService` (real compiler filtered by compiled jump collection) or defer the per-transition compile preview to the build UI. | Additive concrete service, no interface; the real compiler supplies the rule preview. |

## Deferred scope

These items are intentionally out of the first parity release and remain marked in [Parity matrix](parity-matrix.md).

| Item | Target | Rationale |
| --- | --- | --- |
| Append to an existing package | post-1.0 | Rebuild is safer; `.msl` is immutable. |
| GPU acceleration | post-1.0 | Not in the original; CPU baseline first. |
| Parquet export | post-1.0 | CSV/JSON first; optional dependency. |
| External result storage in `.msr` | post-1.0 | Keep v1 self-contained; add for very large HPC campaigns. |
| Advanced 3D effects (SSAO/shadows) | post-1.0 | Quality subset first. |
| Localization | post-1.0 | English first; resources structured for later. |
| Time-lagged MSD | post-1.0 | Origin-based MSD matches the original; a separate API can follow. |
| Static S2 corrections | post-v1 `.msl` revision | The v1 payload writes `static_correction = null` for every rule, so dynamic S2 is the only v1 mode; a present value fails closed. Landing the optimization needs a compiler-side computation, a defined payload projection version, and dynamic-vs-static equivalence tests. |
| Fractional P1 positions / signed transport vector | next `.msl` revision | The v1 payload carries no fractional P1 coordinates, so `rule.charge_transport_vector` cannot be recomputed from the structure; the solver validates it finite and zero when no node changes charge, then consumes it verbatim in the field term. |
| Remote deploy | post-1.0 | Local plus HPC scripts first. |
| MMCFE GUI workflow | spec 28 (post-1.0) | The solver built-in `builtin:mmcfe` and CLI evaluation exist (specs 19D/20), but the GUI configuration/import/plot workflow is deferred; [parity matrix](parity-matrix.md) marks it `N`. |
| Lattice recycle tool | spec 28 (post-1.0) | The GUI recycle workflow is deferred with spec 28; [parity matrix](parity-matrix.md) marks it `N`. |
| Unified docs search across narrative and APIs | post-1.0 | Each generated API keeps its own search. |
| PDF / offline documentation | post-1.0 | Current-version site first. |

When a decision is made, add an ADR if it is expensive to reverse and update this page; otherwise update the
affected specification or data contract.
