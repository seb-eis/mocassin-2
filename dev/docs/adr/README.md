# Architecture Decision Records

This directory records decisions that are expensive to reverse: formats, public boundaries, scientific
conventions, dependencies, and platform choices. Each record states its context, the decision, the
consequences, and the alternatives considered.

| ADR | Decision |
| --- | --- |
| [0001](0001-clean-break-file-formats.md) | Clean-break, versioned file formats |
| [0002](0002-rust-solver-boundary.md) | Rust solver consumes only compiled packages |
| [0003](0003-avalonia-mvvm-stack.md) | Avalonia + CommunityToolkit.Mvvm + Microsoft.Extensions |
| [0004](0004-package-and-state-encoding.md) | MessagePack/Zstd package, MessagePack state |
| [0005](0005-statistical-parity-and-rng.md) | Statistical parity and deterministic RNG policy |
| [0006](0006-3d-rendering.md) | 3D renderer abstraction and backend choice |
| [0007](0007-mit-license.md) | MIT license for the reimplementation; original GPL attribution |
| [0008](0008-standalone-documentation-toolchain.md) | Zensical narrative docs; generated .NET, Rust, and Python API references |
| [0009](0009-contract-manifest-and-contracts-library.md) | Shared contract manifest and `Mocassin.Contracts` |
| [0010](0010-canonical-messagepack-signatures.md) | Canonical MessagePack projection for signatures |
| [0011](0011-immutable-package-and-results-store.md) | Immutable `.msl` package and separate `.msr` results store |
| [0012](0012-transport-and-msd-definitions.md) | Origin-based MSD and per-species transport definitions |
| [0013](0013-format-compatibility-and-api-versioning.md) | Format compatibility and public API versioning |
| [0014](0014-extension-abi-and-trust-boundary.md) | Extension ABI and in-process trust boundary |
| [0015](0015-cli-parser-system-commandline.md) | `System.CommandLine` for the .NET CLI |
| [0016](0016-adopt-streamlined-workflow.md) | Adopt the streamlined workflow |
| [0017](0017-retire-persisted-reviews.md) | Retire persisted reviews |
| [0018](0018-rawmax-backjump-and-mcs-rate.md) | Preserve the KMC `RawMax` back-jump rule and abort on MCS/s |
| [0019](0019-job-output-sharding.md) | 1000-job-id shards and job-prefixed output files |
| [0020](0020-site-energies-are-parameterization-values.md) | Site energies are parameterization values owned by templates |
| [0021](0021-engine-affecting-extension-hooks.md) | Engine-affecting extension hooks and completion ownership |
| [0022](0022-mmcfe-schedule-and-history-contract.md) | MMCFE schedule, acceptance, and history contract |
| [0023](0023-viewer-embedding-and-render-backend.md) | Reusable embedded viewer, Vulkan Windows/Linux + software 2D fallback, deferred Metal, deferred hardware validation |

## Writing a record

Use the next number and the same section shape: context, decision, consequences, alternatives. Record a decision
only when reversing it would be expensive; routine implementation choices belong in the code or a specification.
Do not edit an accepted record except to correct a broken link or to add the `Status` and `Superseded by` metadata
when a later record supersedes it. Supersede it with a new record instead.
