# 19C — Extension ABI, loader, host hooks, and CLI extension flags

**Slug:** `19c-extensions`. **Base:** `main` `d26ff409d603046bda48ca72be6d07f5695cc3d9`. **Extras:** `design-review`.
This note is frozen before implementation, reviewed working-only, and deleted before the merge. It is not a review
record.

This design implements spec 19 slice 19C: the in-process C extension ABI v1, the Rust `Extension` trait for
built-in extensions, path-policy and ABI-validating native loading, the host callback table, KMC hook integration,
panic containment, exit 17, final-state saving on extension error, and the real CLI semantics for `--extension`,
`--extension-config`, and `--no-extensions`. It adds a sample/reference Rust cdylib fixture and its tests. It does
not implement MMCFE, the CLI MMC run/resume path, GUI warning/monitoring, schema changes, or a sandbox.

Normative pages read for this design: [`AGENTS.md`](../../../AGENTS.md),
[`process/README.md`](../process/README.md), [`workflow.md`](../process/workflow.md),
[`reviews.md`](../process/reviews.md) §§3–4, [`discovery.md`](../process/discovery.md),
[`codebase-design.md`](../process/codebase-design.md), [`tdd.md`](../process/tdd.md),
[`gates.md`](../process/gates.md), [`security.md`](../process/security.md),
[`spec-19`](../specifications/spec-19-solver-cli-hpc-and-extensions.md),
[`data-contracts.md`](../specifications/data-contracts.md) §§2.4, 3.4–3.5, 5.2–5.5,
[`spec-16`](../specifications/spec-16-kmc-engine.md), [`spec-17`](../specifications/spec-17-mmc-engine.md),
[`spec-18`](../specifications/spec-18-tracking-statistics-and-state-writer.md),
[`spec-28`](../specifications/spec-28-run-monitoring-and-mmcfe-ui.md),
[`spec-31`](../specifications/spec-31-packaging-and-release.md),
[`architecture.md`](../specifications/architecture.md) §§4, 5.2, 7.3–7.6,
[`quality-strategy.md`](../specifications/quality-strategy.md),
[`solver-architecture.md`](../development/solver-architecture.md), ADR
[0013](../adr/0013-format-compatibility-and-api-versioning.md),
[0014](../adr/0014-extension-abi-and-trust-boundary.md), and
[0019](../adr/0019-job-output-sharding.md), plus the 19A/19B code and branch-history designs
(`19a-solver-cli` at `24331fe`, `19b-batch-hpc` at `79a6776`).

## 1. Change boundary

### In scope

- `mocassin-extension` replaces its Step 00 placeholder with the real v1 contract:
  - `#[repr(C)]` `MocassinExtensionV1`, `MocassinExtensionHostV1`, `MocassinSimulationStateV1`, the v1 constants,
    and the canonical C header `src/rust/crates/mocassin-extension/include/mocassin_extension.h`;
  - the Rust `Extension` trait, `ExtensionError`, `ExtensionHost<'_>`, `ExtensionHostView`, `LogLevel`,
    `ExtensionState`, and `ExtensionRunner` (built-in and native entries, lifecycle, ordering, panic containment);
  - config validation (bounded UTF-8 JSON object), extension-name/version validation, and config-source selection;
  - path-policy validation, native `dlopen`/`LoadLibraryExW` loading, symbol resolution, ABI/descriptor validation,
    clean library unload, and error reporting;
  - the sample/reference extension fixture source and its build/test helper.
- `mocassin-solver` consumes `mocassin-extension`:
  - `KmcOptions` gains an optional extension runner; `KmcEngine::run` brackets the pre-run and main KMC cycles with
    `initialize`/`before_cycle`/`after_cycle`/`finalize`, implements the solver-side `ExtensionHostView` over the
    live `SimulationContext`, and maps extension failure/panic/non-zero return to `KmcError::Extension` (exit 17);
  - extension error attempts one final `"error"` state write when saving is possible; `request_state_save` is
    honoured at the next block/chunk boundary; no RNG is consumed and no simulation state is mutated by callbacks;
  - the no-extension path is unchanged and stays allocation-free on the existing `run_cycle`/`run` proofs.
- `mocassin-cli` consumes `mocassin-extension`:
  - single-job run handling for repeatable `--extension <path>` in argv order, the single bounded
    `--extension-config <json>` document, and `--no-extensions`; config-source selection and CLI validation;
  - loading/ABI validation after the shard/log setup and before resume/context initialization; exit 17
    diagnostics, `solver.json`, human/log output, and final human error dump;
  - `--dry-run`, `--validate-only`, and `batch` keep rejecting extension requests with exit 10; `batch` keeps
    accepting/forwarding `--no-extensions` and never loads a library; `/tools/hpc/` allow-lists stay unchanged.
- Contract and documentation updates: `spec-19` §1/§6/§7/acceptance/test strategy/dependencies/risks,
  `data-contracts.md` §5.2/§5.3/§5.5 (no schema change), `architecture.md` §§4, 5.2, 7.3, 7.5,
  `quality-strategy.md` CLI coverage, `solver-architecture.md`, `docs/reference/cli.md`, a new published
  `docs/reference/extension-abi.md` with its index link, and the current-state updates in `README.md`,
  `AGENTS.md`, and `specifications/README.md`. `tools/license-headers.json` gains the `.h` rule for the header.
  No ADR is added or rewritten.

### Out of scope / deferred

- **19D: MMCFE and CLI MMC run/resume.** The MMCFE built-in/reference extension, its alpha schedule, energy
  histograms, resumable `mmcfe.db`, MMC engine hook calls, and the CLI MMC run/resume wiring are 19D. 19C owns the
  ABI, the trait/runner, and the KMC hooks; 19D consumes them without changing the v1 prefix.
- **Spec 28 / spec 31:** GUI persistent warning, run queue/extension configuration UI, monitoring, packaging,
  release artifacts, and a documented extension-install location. GUI integration is not in 19C.
- **Sandboxing:** subprocess host, WASM, OS sandboxing, capability tokens, and remote deploy are not part of v1.
  Extensions are full-trust in-process code (ADR 0014).
- **Automatic discovery:** no extension-directory scan (`-extDir` from the original reference is not
  reintroduced), no package/project/registry auto-matching, no environment-variable extension path, and no
  extension path stored in a project file or `.msl`.
- **Schema changes:** no `.mocprj`, `.msl`, `.msr`, `.mcs`, `solver.json`, `events-v1`, `contracts/manifest.json`,
  or `mmcfe.db` schema/version change. Extension errors use the existing `.mcs` abort reason `"error"` and
  `solver.json` `exitCode = 17`; no new event name or report is added.
- **New CLI surface:** no `--extension-dir`, no per-extension config flag, no extension requests in batch/HPC, and
  no extension-defined new engine or mutation API. MMC jobs still exit 10 in the 19C run path before any library
  is loaded.
- **New external dependency version:** no new crate in `Cargo.lock`. `mocassin-extension` gains existing
  workspace edges (`libc` on Unix, `serde_json`), and `mocassin-solver`/`mocassin-cli` gain the workspace path edge
  to `mocassin-extension`. `cargo deny` runs through the dependency gate because the manifests/lock change.

### 19C/19D interface and merge sequencing

- 19C freezes: the C ABI v1 header/types (`abi_version = 1`), the host callback table v1 prefix and its `size`
  append rule, the `Extension` trait, `ExtensionRunner` lifecycle/order/error contract, the solver
  `ExtensionHostView` state model, KMC hook timing, and exit 17/state-save semantics.
- 19C does **not** add MMC hooks. 19D calls the same `ExtensionRunner` from `MmcEngine::run` around MMC cycles and
  termination; it may add solver-side MMC host state or append new host callbacks **after** the v1 prefix. An
  append grows `MocassinExtensionHostV1.size` (and documents the new field + macro guard); the first fields and
  `abi_version = 1` never change. An incompatible callback/struct change requires a new major ABI and ADR, not a
  19D edit. MMCFE may be a built-in `Extension` (preferred for 19D) or a reference cdylib using exactly this v1.
- 19D lands after 19C is merged (or stamped on top of the frozen 19C commit); neither change touches the other's
  branch. `change/19d-mmcfe` and `change/26a-parameterization` are untouched by 19C.

### Why one reviewable change

The ABI data types, loader/runner, solver hook seam, CLI enforcement, and sample fixture share one security
boundary and one error contract. Splitting the loader from the hooks would leave the panic/ABI/exit-17 contract
untestable end to end; splitting the sample from the loader would leave no runnable proof of the header, symbol,
config, and hook order. The change is reviewable through four seams: the pure ABI/validation/runner module, the
native loader/path policy, the solver hook integration, and the process CLI behavior.

### Planned paths

- `src/rust/crates/mocassin-extension/src/lib.rs` and new submodules (`abi.rs`, `config.rs`, `loader.rs`,
  `path_policy.rs`, `runner.rs`, `host.rs`, `platform.rs`), `include/mocassin_extension.h`,
  `tests/fixtures/{sample_extension,incompatible_abi,missing_entry,null_entry}.rs`,
  `tests/native_extension.rs`, and `Cargo.toml` (workspace `libc` Unix + `serde_json` edges).
- `src/rust/crates/mocassin-solver/src/kmc/{engine.rs,error.rs,mod.rs}` plus a new solver-side extension host
  module; `src/rust/crates/mocassin-solver/Cargo.toml` adds the `mocassin-extension` edge;
  `tests/kmc_extensions.rs`.
- `src/rust/crates/mocassin-cli/src/{main.rs,cli.rs,run.rs,dry_run.rs,batch.rs}` and a new `extensions.rs` for
  option/config resolution and load orchestration; `src/rust/crates/mocassin-cli/Cargo.toml` adds the
  `mocassin-extension` edge; new `tests/extensions.rs` and updates to `tests/{cli.rs,exit_codes.rs,batch.rs}`
  and `tests/support/mod.rs`.
- Documentation and header list named in §8.

## 2. Extension ABI v1 — exact contract

### 2.1 Canonical C header and Rust layout

The canonical header is `src/rust/crates/mocassin-extension/include/mocassin_extension.h` (including
`<stddef.h>` and `<stdint.h>`); the Rust types are
`#[repr(C)]` and are the exact mirror. `unsigned` types are fixed-width (`uint32_t`, `uint64_t`, `size_t`,
`int32_t`, `double`, raw pointers); no Rust `bool`, `usize`-in-struct, enum, or `String` crosses the ABI. All
function pointers are `extern "C"`.

```c
#define MOCASSIN_EXTENSION_ABI_VERSION 1u

#define MOCASSIN_EXTENSION_OK 0
#define MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT 1
#define MOCASSIN_EXTENSION_ERR_UNAVAILABLE 2

#define MOCASSIN_LOG_ERROR 0
#define MOCASSIN_LOG_WARN  1
#define MOCASSIN_LOG_INFO  2
#define MOCASSIN_LOG_DEBUG 3
#define MOCASSIN_LOG_TRACE 4

typedef struct MocassinExtensionHostV1 MocassinExtensionHostV1;

typedef struct MocassinSimulationStateV1 {
    uint32_t size;                 /* set by caller; must be >= the v1 minimum */
    uint32_t phase;                /* 0 = pre-run, 1 = main run */
    uint64_t cycles;
    uint64_t mcs;
    uint64_t goal;
    double simulated_time_s;
    double lattice_energy_ev;
} MocassinSimulationStateV1;

#define MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE \
    (offsetof(MocassinSimulationStateV1, lattice_energy_ev) + sizeof(double))

typedef struct MocassinExtensionV1 {
    uint32_t abi_version;          /* must be 1; first member in every major */
    const char* name;              /* non-null, UTF-8, NUL-terminated, 1..=64 bytes */
    const char* version;           /* non-null, UTF-8, NUL-terminated, 1..=64 bytes */
    int32_t (*initialize)(MocassinExtensionHostV1* host,
                          const uint8_t* config, size_t config_len); /* required */
    int32_t (*before_cycle)(MocassinExtensionHostV1* host);          /* optional, may be NULL */
    int32_t (*after_cycle)(MocassinExtensionHostV1* host);           /* optional, may be NULL */
    int32_t (*finalize)(MocassinExtensionHostV1* host);              /* optional, may be NULL */
} MocassinExtensionV1;

#if defined(_WIN32)
#define MOCASSIN_EXPORT __declspec(dllexport)
#else
#define MOCASSIN_EXPORT __attribute__((visibility("default")))
#endif

MOCASSIN_EXPORT const MocassinExtensionV1* mocassin_extension_entry(void);
```

- **Single symbol.** `mocassin_extension_entry` is the only symbol the host resolves. It returns a pointer to a
  library-owned `MocassinExtensionV1` valid for the lifetime of the loaded library; the host copies the fields
  immediately and never dereferences the pointer after load. A null return or a missing symbol is exit 17.
- **Field order is the ABI.** `abi_version` is first in `MocassinExtensionV1` so a future host can read the
  version without reading fields whose layout might differ. The remaining v1 layout never changes within major 1.
  The header and Rust type are guarded by a layout unit test (offsets/order/size on the pointer width).
- **Error codes.** Extension hooks return `0` for success. Any non-zero `int32_t` return (the host does not
  reinterpret extension-specific values) aborts the job with exit 17 and a diagnostic naming the extension and
  hook; negative and positive values both fail. Host callbacks return `MOCASSIN_EXTENSION_OK` on success,
  `MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT` for a null/out-of-range/insufficient-size argument, and
  `MOCASSIN_EXTENSION_ERR_UNAVAILABLE` when the operation is not available (notably `request_state_save` under
  `NoSaving`/`--no-state`). The extension decides how to react to a callback error; if it returns non-zero from
  the hook, the job aborts with 17.
- **Hooks run on the solver thread.** `initialize`, `before_cycle`, `after_cycle`, and `finalize`, and every host
  callback, run synchronously on the single solver/engine thread. An extension that spawns threads must join them
  before returning from a hook. Host callbacks are not reentrant, are not to be called from another thread, and
  must not be called after the hook returns.
- **No unwinding across the ABI.** The contract forbids Rust panics and C++ exceptions crossing the boundary.
  Rust extensions catch panics inside every exported function and convert them to a non-zero return; C++
  extensions catch exceptions. The host additionally wraps every call into an extension (`entry`, `initialize`,
  `before_cycle`, `after_cycle`, `finalize`) in `catch_unwind(AssertUnwindSafe(...))` and wraps every host
  callback trampoline in `catch_unwind`, so the host itself never unwinds into C and a host callback panic cannot
  cross into the extension. A violation that aborts or corrupts memory before returning is outside containment
  (trust boundary, risk in §7).
- **Strings and ownership.** All strings crossing the ABI are NUL-terminated UTF-8 valid only for the call.
  `name` and `version` are copied by the host during validation into owned `String`s. Host log messages are
  copied by the host immediately (bounded to 4096 bytes, invalid UTF-8 replaced/rejected with a host warning).
  The host never retains extension-owned pointers; the extension must not retain host/config/log pointers.
- **Config ownership and bounds.** `config` is a non-null pointer to `config_len` bytes of valid UTF-8 JSON
  **object** text, 2..=65,536 bytes (`{}` is the minimum empty object), owned by the host and valid only during
  the `initialize` call. The host owns the buffer; the extension must not retain the pointer. The bytes are
  passed verbatim (no canonicalization). `config_len` is the exact byte length; no NUL terminator is required or
  assumed. The host validates UTF-8, JSON syntax, object top level, and the 65,536-byte per-buffer cap before
  calling `initialize`; exceeding the cap or malformed/non-object JSON is rejected before any hook. `config_len`
  is never 0.

### 2.2 Host callback table v1

```c
typedef struct MocassinExtensionHostV1 {
    uint32_t size;                 /* sizeof(MocassinExtensionHostV1) for the host's build */
    uint32_t abi_version;          /* 1 */
    void* user_data;               /* opaque host call context; must be passed back unchanged */

    void (*log)(void* user_data, int32_t level, const char* message);
    int32_t (*config)(void* user_data, const uint8_t** out_data, size_t* out_len);
    uint32_t (*environment_count)(void* user_data);
    uint32_t (*particle_count)(void* user_data);
    int32_t (*lattice_dimensions)(void* user_data, uint32_t* out_dimensions);
    int32_t (*particle_at)(void* user_data, uint32_t environment, uint8_t* out_particle);
    int32_t (*read_state)(void* user_data, MocassinSimulationStateV1* out_state);
    int32_t (*request_state_save)(void* user_data);
} MocassinExtensionHostV1;
```

The host table is passed to each hook as `MocassinExtensionHostV1* host`; it may be a fresh stack table per hook
call. The extension must treat the table, `user_data`, and every callback pointer as valid only for that hook
call, must not retain or mutate them, and must not call a callback outside the hook/on another thread. `size` is
the append-only compatibility mechanism:

- The host sets `size = sizeof(MocassinExtensionHostV1)` and `abi_version = 1`, `user_data` non-null, and every
  callback pointer above non-null (these are the **required** v1 host callbacks).
- Future hosts append fields at the end and increase `size`; `abi_version` stays 1 for compatible additions.
  An extension must check `host->size >= offsetof(MocassinExtensionHostV1, field) + sizeof(host->field)` (the
  header provides `MOCASSIN_HOST_V1_HAS_FIELD(host, field)`) before reading any field; the host never shrinks or
  moves the v1 prefix. Every field within the reported `size` is non-null in v1; an appended field is null only
  if its own documentation marks it optional. An extension that requires a missing callback fails `initialize`
  with non-zero (exit 17).
- A host must not read/write beyond `size`; an extension must not read beyond `size`. The `user_data` pointer is
  valid only for that hook call and only on the solver thread.
- `read_state`'s `out_state->size` is an input/output handshake: the caller sets it to its
  `sizeof(MocassinSimulationStateV1)`; the host requires at least `MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE`, fills
  all v1 fields up to `min(size, sizeof(host state struct))`, sets `out_state->size` to the number of bytes filled
  (`sizeof(MocassinSimulationStateV1)` in v1), and returns `OK`. A smaller input or null pointer returns
  `INVALID_ARGUMENT` without partial writes. Future appended fields follow the same rule.

Callback semantics:

| Callback | Input | Output | Rules/lifetime |
| --- | --- | --- | --- |
| `log` | `user_data`, `level` (0–4), NUL-terminated UTF-8 `message` | none | Host copies at most 4096 bytes immediately and logs through `tracing` with the extension name and job fields. Unknown levels map to `info`; invalid UTF-8 is logged as a host warning without echoing the bad bytes. Never unwinds. |
| `config` | `user_data`, non-null `out_data`/`out_len` | borrowed effective config bytes | Host writes the extension's effective config pointer/length; same bytes as `initialize` received (the `{}` default when none). Valid until the next host callback in the same hook or the hook returns, whichever is first; copy any bytes retained. Null out pointers or unavailable buffer return `INVALID_ARGUMENT`. |
| `environment_count` | `user_data` | count of absolute environments `A·B·C·P` | Never fails; read-only snapshot of the live context dimensions. |
| `particle_count` | `user_data` | compiled particle count including void index 0 | Never fails; read-only. |
| `lattice_dimensions` | `user_data`, non-null `out_dimensions[4]` | `[a, b, c, positions_per_cell]` | Writes 4 `uint32_t`; null returns `INVALID_ARGUMENT`. |
| `particle_at` | `user_data`, linear environment index `0..environment_count`, non-null `out_particle` | current compiled particle id (`u8`, 0 = void) | Environment order is the data-contract row-major `((a*B+b)*C+c)*positions_per_cell + position` (same as `EnvId`). Out-of-range env or null returns `INVALID_ARGUMENT`; read-only and allocation-free. |
| `read_state` | `user_data`, initialized `MocassinSimulationStateV1*` | filled state | Fields: `phase` (0 pre-run, 1 main), cumulative `cycles`, `mcs`, phase `goal` (`pre_run` in pre-run, effective `total` in main), `simulated_time_s`, `lattice_energy_ev` (current exact total). Read-only snapshot at that hook; during `initialize` it reflects the starting/resumed state. Valid in `initialize`, both cycle hooks, and `finalize`. |
| `request_state_save` | `user_data` | `OK` accepted / `UNAVAILABLE` saving disabled | Does not write synchronously; sets a pending request inside the host context. The engine consumes it at the next block/chunk boundary (§4.3). Returns `UNAVAILABLE` when `NoSaving`/`--no-state` or outside an active run; coalesces repeated calls in one hook/boundary. |

Safety/aliasing rules for host callbacks: the host provides read-only context snapshots; a callback never
mutates lattice/counters/RNG/time, never touches `.msl`/`.msr`, never opens a file, and never writes except the
deferred state-save request. The extension must not cast away const or mutate the host table; that is UB under
the trust boundary. All callback work is bounded and allocation-free except `log` (which may allocate in the
logging subscriber); `particle_at`/`read_state`/`lattice_dimensions` are simple in-memory reads.

### 2.3 Required vs optional checks

- Extension descriptor (nullability): `mocassin_extension_entry` symbol required; returned pointer non-null;
  `abi_version == 1`; `name` and `version` non-null valid UTF-8 length 1..=64 bytes; `initialize` non-null;
  `before_cycle`, `after_cycle`, `finalize` may be null (null = no-op). A null required callback/name/version or
  an out-of-range/invalid string is exit 17 before any hook runs.
- `abi_version` major handling: the host reads `abi_version` first and accepts only exact `1`; any other value
  (0, 2, future majors, garbage) is rejected with exit 17 naming expected 1 and found value, before reading the
  remaining struct fields. There is no minor number in v1: additive host capabilities use the host-table `size`
  append rule; an extension struct layout change (including new hooks) is a future major ABI.
- Host table: every field within `size` for v1 is required non-null; `abi_version` on the host table must be 1;
  an extension must check `size` before touching appended fields. The host supplies full v1 tables in 19C.

### 2.4 Rust `Extension` trait and built-in mapping

`mocassin-extension` exports the trait used by built-ins, tests, and (optionally) MMCFE:

```rust
pub trait Extension {
    fn name(&self) -> &str;
    fn version(&self) -> &str;
    fn initialize(&mut self, host: &mut ExtensionHost<'_>, config: &[u8]) -> Result<(), ExtensionError>;
    fn before_cycle(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> { Ok(()) }
    fn after_cycle(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> { Ok(()) }
    fn finalize(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> { Ok(()) }
}
```

- `ExtensionHost<'_>` is the safe host access wrapper with `log(LogLevel, &str)`, `config() -> &[u8]`,
  `environment_count()`, `particle_count()`, `lattice_dimensions()`, `particle_at(u32) -> Option<u8>`,
  `state() -> ExtensionState`, and `request_state_save() -> Result<(), StateSaveUnavailable>`. It is backed by
  the `ExtensionHostView` trait implemented by the solver (over `SimulationContext` + hook phase/goal/saving flag)
  and by test fakes. It exposes exactly the C callback set and no more.
- `ExtensionError` is a `thiserror` error carrying the extension name, hook/stage, and message; constructors for
  load/validation, hook failure, caught panic, and config errors. Panics from built-in trait methods are caught by
  `ExtensionRunner` with `catch_unwind` and become `ExtensionError::Panic` (exit 17).
- `ExtensionRunner` holds ordered entries (`Builtin(Box<dyn Extension>)` or `Native(NativeExtension)`) plus each
  entry's validated effective config bytes. Both entry kinds go through the same config validation, name/version
  uniqueness/length checks, lifecycle, ordering, and error mapping; only the call transport differs (direct trait
  call vs C ABI trampoline). The native adapter builds the v1 host table/`user_data` stack context around
  `ExtensionHostView` for each call, maps nullable hooks to no-op, catches panics, and maps non-zero returns to
  `ExtensionError`. A Rust cdylib exports `mocassin_extension_entry` and its functions implement the same rules;
  its own `catch_unwind` is required by the ABI, while the host's catch is defense in depth.
- Lifecycle API: `initialize(host)` runs entries in insertion order and stops at the first error (the failing
  entry is not marked active; earlier active entries remain); `before_cycle(host)`/`after_cycle(host)` run active
  entries in insertion order and stop at the first error; `finalize(host)` runs all initialized, not-yet-finalized
  entries in reverse insertion order, continues after an error/panic, records the first failure, and is
  idempotent. A runner is single-run (not reused after `finalize`); dropping it closes native handles. Loaded
  extension names must be unique within one invocation (exit 17 on duplicate), and canonical native paths must
  be unique (exit 17).

## 3. Loading, CLI surface, and security

### 3.1 CLI option semantics

| Option | Rule |
| --- | --- |
| `--extension <path>` | Run-only, repeatable (`clap` append), order = command-line order. Each path is validated/loaded independently; all loaded extensions initialize/hook in that order (finalize reverse). Conflicting raw/canonical path or duplicate extension `name` is exit 17. Rejected with exit 10 in `--dry-run`, `--validate-only`, and `batch`. Conflicts with `--no-extensions` in the parser (exit 10). |
| `--extension-config <json>` | Single occurrence; requires `--extension` (clap; exit 10 if absent); run-only and rejected in `--dry-run`, `--validate-only`, `batch` (10). Must be valid UTF-8 JSON **object** text (leading/trailing whitespace allowed, top-level `{...}`, no NaN/Infinity) and 2..=65,536 bytes; malformed, non-object, or oversized is exit 10 before opening the package/creating a shard. One document is shared read-only by every loaded extension; extensions must namespace/parse their own fields. |
| `--no-extensions` | Pure-run guarantee. Conflicts with `--extension` (and therefore `--extension-config`) in the parser (exit 10: explicit conflict, never a silent override). With no extension request it is accepted in run, dry-run, validate-only, and batch; no library is loaded, no package `.msl` extension entry is acted on, and no extension hook runs. In batch it is forwarded to every child. |

- **Explicit opt-in only.** Only paths listed by `--extension` are ever loaded. The loader never scans a
  directory, package, project, cwd, or environment variable, and never resolves a `.msl` extension `id` to a
  library. Package extension entries are configuration only and are read only when a library with the same
  `name` was already explicitly loaded. With no `--extension`, a package that declares extensions runs purely.
- **No extension path in a project/package/state/summary.** `--extension` is command-line state only; `.msl` is
  opened read-only; `.msr` is never opened; `solver.json`, `.mcs`, and the CLI reports/events have no extension
  path fields. Extension identity/version/path and config source may appear in the structured log only.
- **Error classification.** CLI syntax/config failures are exit 10: parser errors, conflicts, config
  malformed/non-object/oversized, extension flags in write-free/batch/HPC. Extension runtime failures are exit
  17: path-policy rejection, missing/unreadable/regular/suffix/symlink/world-writable rejection, duplicate
  path/name, load/symbol failure, invalid descriptor/ABI/name/version, invalid job-provided config, initialize/
  hook/finalize non-zero or panic, and caught host-extension boundary panic. The existing 19A tests that expected
  `--extension x.so` to be exit 10 on a run are updated; dry-run/batch keep 10.
- **`--dry-run`/`--validate-only`** remain write-free and extension-free: extension requests are rejected with
  exit 10, no library is loaded/initialized, and `--no-extensions` is accepted. `--validate-only` does not
  validate extension binaries or configs.
- **Batch/HPC.** `batch` keeps rejecting `--extension`/`--extension-config` with exit 10 at preflight before any
  root/shard; `--no-extensions` is accepted and forwarded (existing behavior). The supervisor never loads an
  extension; each child has no extension request. `mpi-run.py` keeps its allow-list (`--no-extensions` allowed;
  `--extension`/`--extension-config` rejected with exit 2 before launch); `slurm-array.sbatch`/`pbs-array.pbs`
  take no solver extension options and set no extension environment/directory. A child exit 17 remains a batch
  failure (continue -> 5, fail-fast -> 17).
- **MMC jobs.** The 19A check that rejects an MMC single-job run with exit 10 happens before any extension path
  validation/loading; 19D removes that restriction and wires MMC hooks.

### 3.2 Config source precedence and limits

For each loaded extension with validated `name`:

1. If `--extension-config <json>` was supplied, its exact bytes (validated JSON object, <= 65,536 bytes) are the
   effective config for **every** loaded extension (one shared read-only buffer; log source `cli`). Package
   extension entries are ignored for configuration.
2. Otherwise, if the job's `.msl` `extensions[]` (sorted by `id`) contains an entry with `id == name`, its
   `config_json` bytes are the effective config after host validation: valid UTF-8 JSON object, 2..=65,536 bytes;
   an invalid/oversized matched job entry is exit 17 before `initialize` (log source `job`).
3. Otherwise the effective config is `{}` (two bytes; log source `default`).

Total effective config buffers across the loaded set are bounded to 256 KiB (the shared CLI buffer counts once)
and each to 65,536 bytes, matching the project/job `JOB018` bounds; exceeding either is exit 17 (CLI config is
already exit 10 for its own cap). `.msl` extension entries with no loaded extension are ignored (no auto-load, no
error). Config bytes are passed to `initialize` verbatim and are not persisted in `.mcs`/`solver.json`.
A pure helper in `mocassin-extension` validates config bytes and implements this source selection over
`Option<&[u8]>` and `&[(id, config_json)]`; the CLI maps the loaded job entries onto it so the rule is unit-
testable without a solver dependency.

### 3.3 Path validation policy

Every `--extension` path is UTF-8 text and is validated before loading; failures are exit 17 with an actionable
message naming the path and the failed rule:

1. **Non-empty, no traversal.** Reject an empty path, a path with no file name, and any `ParentDir` (`..`)
   component anywhere in the supplied path (before resolving). Absolute paths and relative paths without `..` are
   allowed; `./` and ordinary ancestor names are allowed. The current working directory resolves relative paths.
2. **Regular file, not final symlink.** `symlink_metadata(&raw)` must exist and report a regular file, not a
   directory/socket/fifo/device and not a final symlink; on Windows also reject a reparse-point file. Ancestor
   directory symlinks are allowed (they are resolved) so standard `/tmp`/macOS layouts and symlinked install roots
   keep working; the final path itself may not be a symlink. Canonicalize to an absolute path and re-check it is
   a regular file with the same suffix (a broken/relative canonicalization is exit 17).
3. **Platform suffix.** The final canonical file name must end with the platform shared-library suffix:
   `.so` on Linux/BSD/other Unix, `.dylib` on macOS, `.dll` on Windows (case-insensitive on Windows, exact
   lowercase on Unix). Versioned names such as `libfoo.so.1` or `.txt` are rejected.
4. **Not in a world-writable location.** On Unix, both the canonical extension file and its immediate parent
   directory must not have the world-write mode bit (`0o002`) set; a world-writable file (`0666`/`0777`) or
   parent directory (`0777`, including a sticky `/tmp` when it is the immediate parent) is rejected. The check is
   on the file and its immediate parent; ancestor directories above the parent are not checked (so a safe
   subdirectory under `/tmp` is usable). On Windows the equivalent rule rejects a file or immediate parent whose
   DACL grants write data/append/delete/write-DAC/write-owner access to `Everyone` or `Users`, implemented via
   direct Win32 security API calls (`GetNamedSecurityInfoW`/`AccessCheck`, no new crate); this path is
   compile-checked and assumed on Linux gates (same treatment as Windows signals in 19A/19B), to be exercised if
   `platform-ci` is added.
5. **No TOCTOU elimination.** The file is metadata-validated, canonicalized, then loaded by path; a local
   attacker able to replace the file between validation and load remains a residual risk of the full-trust,
   in-process v1 model (recorded in §7). No world-writable file/dir check, symlink resolution, or `openat` is
   claimed beyond this policy.

### 3.4 Dynamic loading and unload

- **Unix (Linux/macOS/BSD):** `mocassin-extension` uses `libc::{dlopen, dlsym, dlclose, dlerror}` with
  `RTLD_NOW | RTLD_LOCAL` on the canonical UTF-8 path (CString; embedded NUL impossible/rejected). Resolve the
  single symbol `mocassin_extension_entry`; call it inside `catch_unwind`, validate the returned descriptor
  (§2.3), and copy it while the handle is held. A failed dlopen/dlsym/validation closes the handle immediately.
- **Windows:** direct `extern "system"` declarations to `kernel32` (`LoadLibraryExW`, `GetProcAddress`,
  `FreeLibrary`, `GetLastError`) using the wide canonical path; `LoadLibraryExW` uses
  `LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32`. Resolve `mocassin_extension_entry` with a
  narrow CString; the same validation/copy/cleanup rules apply.
- **No `libloading` dependency.** The loader lives in a small `unsafe` platform module isolated from the safe
  runner/validation code. `mocassin-extension` gains only `[target.'cfg(unix)'.dependencies] libc.workspace =
  true` (already pinned and in `Cargo.lock`; it provides `dlopen`/`dlsym`/`dlclose`/`dlerror` and `chmod`-style
  mode bits are read via std) and `serde_json.workspace = true` (already pinned) for config validation. The CLI
  and solver add the workspace path edge to `mocassin-extension`. No new external crate/version enters the lock;
  the dependency-policy audit still runs because manifests/lock edges change and must pass.
- **Unload/leak rules.** A `NativeExtension` owns its handle; `Drop` calls `dlclose`/`FreeLibrary` exactly once,
  after all hooks are done, and logs a failed close as a warning without changing the run exit code. Never unload
  between hooks; never call extension code after `finalize` (except library destructors during unload, which are
  the extension's trust-boundary responsibility). Host copies all retained data; no extension pointer is stored
  past its call. A panic payload is caught and dropped; the host retains no extension allocation. The process
  exits after one job, so extension-internal leaks are bounded to the job process.
- **Diagnostics and logging.** Load success logs at `info` with `extension`, `version`, `path`, and `configSource`
  (not config contents); `--log-level` controls filtering. Failures log at `error` with stage (`path`, `load`,
  `symbol`, `abi`, `config`, `initialize`, `before_cycle`, `after_cycle`, `finalize`), extension name/path when
  known, and a stable human message; process diagnostics use `error: extension error: ...` early (no log sinks
  yet) or the structured log after setup. No new `events-v1` event is emitted; tracing JSON lines are not events.

## 4. Hook points, engine integration, and failure semantics

### 4.1 Where hooks run

The KMC integration lives in `KmcEngine::run`; `run_cycle` itself is not modified for hooks, so its
allocation-free/deterministic/RNG contract is untouched.

1. **Entry checks first.** Existing `already_completed`/resumed-completed checks return exit 18 without calling
   `initialize` or `finalize` and without a state write. If extensions were loaded/validated by the CLI, their
   libraries simply drop/unload. (A bad extension path/ABI therefore still fails 17 before the 18 path.)
2. **Initialize once.** After entry checks and after any immediate pre-run reset (`start_phase == Prerun` with
   `mcs >= pre_run`), and before the first cycle of whichever phase runs, `ExtensionRunner::initialize` is called
   once with a host view whose `phase`/`goal` are the phase/goal of that first cycle (`Prerun` + `pre_run`, or
   `Main` + effective `total`), counters/time/energy from the current context, and saving-enabled flag =
   `!NoSaving`. If `initialize` fails, no cycle runs.
3. **Cycles.** In both the pre-run cycle loop and the main block cycle loop:
   - call `before_cycle` immediately before `run_cycle()`; if it fails, do **not** call `run_cycle` for that
     cycle (no RNG draw, no state/counter/time change);
   - call `run_cycle()`; if it returns `Err`, do not call `after_cycle` and take the existing engine error path;
   - after an `Ok` cycle and its pre-run `RawMax` bookkeeping (if pre-run), call `after_cycle`; the host view
     exposes the committed cycle (updated counters/MCS/time/lattice energy). If it fails, the cycle stays
     committed; abort immediately before the next cycle.
   With `N` successful cycles and no failure, `before_cycle` and `after_cycle` are each called exactly `N` times
   (both phases), in extension insertion order; a failure stops the remaining extensions for that hook.
4. **Terminal finalization.** For a normal terminal summary (Completed, TimeLimit, RateLimit, Cancelled) after
   the final block/chunk and before the terminal state write, `finalize` runs on all initialized extensions in
   reverse insertion order. Null `finalize` is a no-op. All remaining active extensions are finalized even if
   one fails/panics; the first finalize failure is reported. If finalize succeeds, the existing final state
   (`completed`/`timeLimit`/`rateLimit`/`cancelled`) and exit code are written. If finalize fails, the job becomes
   an extension error: final state reason `"error"`, exit 17, and the original limit/cancel reason is not
   preserved. The final state write is therefore **after** finalize so the saved state and exit code agree.
5. **Errors.** On an extension error in `initialize`/`before_cycle`/`after_cycle`/`finalize`, finalize all
   previously initialized entries in reverse order (including the entry whose cycle hook failed, if its
   `initialize` succeeded; not an entry whose `initialize` failed), log any secondary finalize failures, and
   return `KmcError::Extension`. On a non-extension engine/context error (12/13) or state-sink error (16), call
   finalize best-effort over active entries **before** the existing final error state write, log secondary
   finalize failures, and preserve the primary non-17 error code. A runner error never calls `after_cycle` for a
   failed cycle.
6. **Signals.** A first `SIGINT`/`SIGTERM` sets cancellation; the current block finishes (its cycle hooks run),
   the boundary clause takes the Cancelled summary path through finalize and final state, and exits 15 unless
   finalize fails (then 17 with an `"error"` state). A second signal uses the existing immediate force-exit 15
   path from the signal handler, so it does not run finalize or guarantee a final state write (as in 19A).

`initialize`/`before_cycle`/`after_cycle`/`finalize` are called on the solver thread. `run_cycle()` errors and
a state-sink failure during a normal write do not invoke extension hooks beyond best-effort finalize.

### 4.2 Exit 17 and state saving

- `KmcError` gains `Extension(ExtensionError)` mapping to `ExitCode::ExtensionError` (17). `abort_reason` in
  `.mcs`/`solver.json` remains the existing `"error"` (the documented `.mcs` reason vocabulary has no new value;
  no schema change). `solver.json` keeps `formatVersion = 1`, `exitCode = 17`, `abortReason = "error"`, existing
  `state` paths, and the extension diagnostic in `error`. The existing `sim.finished` event gets `exitCode: 17`
  and `state: "failed"` under `--log-format json`; no new event/field.
- On an extension error, the engine attempts one final state write when possible: `StateSnapshot` with
  `is_final = true`, `abort_reason = "error"`, the current phase (pre-run/main), current wall time, current
  counters/time/energy/trackers, via the existing `StateSink` (`<p>-prerun.mcs` or `<p>-run.mcs`). The
  `RecordingSink` records the path for `solver.json`.
- "When possible" means: skipped when `NoSaving` (`--no-state` or job flag); if the state sink itself fails on
  this error save, the failure is logged and the process still exits 17 (the extension diagnostic stays primary;
  the normal non-extension sink-failure path remains 16). If the error occurs in `initialize` before any cycle,
  the starting phase's state file is written with zero/restored counters as the error snapshot.
- If `finalize` fails after a completed/limit/cancel run, the engine writes the final `"error"` state instead of
  the original terminal reason and returns exit 17; it does not write both.
- The human statistics writer emits the existing `write_final_error` dump with `ERR_CODE=17` and the live
  counters/statistics; stdout remains the human dump. `write_final_error`/`from_kmc_error` need no schema change;
  the error text carries extension/hook context. If the error is pre-engine (`load`/ABI/path/config), no
  statistics dump is produced (as with other pre-engine failures), only `solver.json`/logs.
- `--no-state` (`NoSaving`) still returns 17 and writes `solver.json` with null/absent state paths, no `.mcs`.
- Already-completed (18) performs no state write and no extension init/finalize.

### 4.3 State-save requests

`request_state_save` sets a pending flag in the current host call context; the engine consumes the flag at the
next existing pre-run chunk/main block boundary. In the main loop, after normal `writeOutCount` target writes, if
the flag is set and saving is enabled, one additional intermediate state write is performed with reason
`"running"`, `is_final = false` (even when `writeOutCount == 0`), then the flag clears. In the pre-run loop the
existing per-chunk `"prerun"` checkpoint satisfies the request and clears it without a duplicate write. Multiple
requests coalesce to one boundary write. If `NoSaving`, `request_state_save` returns `UNAVAILABLE` and nothing is
written. During `finalize`, `request_state_save` returns `OK` when saving is enabled (the terminal write satisfies
it) and `UNAVAILABLE` under `NoSaving`. Requests during `initialize` are consumed at the first boundary; an
extension error before that boundary is covered by the final `"error"` write. The state sink remains the only
file writer; extensions cannot name a path or write a file through the host.

### 4.4 Determinism, allocation, and stream compatibility

- **No RNG exposure in v1.** Host callbacks do not advance or return the solver RNG; the core trajectory has the
  exact same RNG draws with or without an observer extension. An extension needing randomness owns its own RNG
  and config seed; MMCFE/19D, if it needs a solver-derived fork, appends a host callback backed by
  `Rng::fork` (never advancing the core stream) under the append-only rule. `architecture.md` §5.2's fork sentence
  is updated during implementation to distinguish this observe-only v1 from that future per-extension fork.
- **No state mutation.** Host callbacks are read-only snapshots plus the deferred save flag. No callback changes
  lattice, counters, energy, RNG, goals, normalization, or time; extension order therefore cannot perturb the
  scientific trajectory. An observer/no-op extension produces identical counters, trackers, histograms, RNG
  state, and summary as no extension (only logs and any requested intermediate state files differ).
- **Allocation.** With `extensions: None` (no `--extension`), the hook code is a single branch skipped; the
  existing `run_cycle`, pre-run, and main-loop allocation proofs (`kmc_allocation.rs`) remain zero-allocation and
  are kept as regression guards. Host callback tables/context are stack values; read callbacks allocate nothing;
  `log` may allocate in `tracing`; extension code may allocate and is excluded from the engine's guarantee.
- **Compatibility with 18C/19A/19B streams.** Extension logs go through `tracing` to the existing structured
  stderr/process log sinks and obey `--log-level`/`--log-format`; human stdout remains only the `<STATISTICS_DUMP>`
  (progress/final/error). No extension log lines are written to `<p>-stdout.log` except the normal dump. Existing
  `sim.*`/`batch.*` events, `solver.json` schema, `.mcs` schema, and 18C derived statistics are unchanged. Batch
  child diagnostics/exit 17 use the existing failure path. Extension errors never write to `.msl` or `.msr`, and
  the package bytes are unchanged by runs with or without extensions.

## 5. Sample/reference extension and fixture build strategy

- **Reference fixture source.** `src/rust/crates/mocassin-extension/tests/fixtures/` holds small self-contained
  Rust sources compiled as cdylibs by tests:
  - `sample_extension.rs`: defines the v1 structs locally (an independent copy checking the header layout),
    exports `mocassin_extension_entry`, validates host `abi_version == 1` and required host-table size in
    `initialize`, logs lifecycle and observations through `host->log`, calls `config`, `lattice_dimensions`,
    `environment_count`, `particle_at(0, ...)`, `read_state`, and optionally `request_state_save`/writes a marker
    file when a simple config substring asks (config-driven modes: normal observe, `fail_initialize`,
    `fail_before_cycle`, `fail_after_cycle`, `fail_finalize`, `panic_*` caught inside the wrapper returning
    non-zero, `request_save`, marker path). It wraps every exported hook in `catch_unwind(AssertUnwindSafe(...))`
    and returns non-zero on a caught panic, demonstrating the ABI rule. Returns 0 on success.
  - `incompatible_abi.rs`: same struct with `abi_version = 2` (rejection before field reads).
  - `missing_entry.rs`: exports an unrelated symbol only (symbol resolution failure).
  - `null_entry.rs`: exports `mocassin_extension_entry` returning `NULL` (descriptor rejection).
- **Build strategy.** No `cc` build dependency and no committed binary. Integration-test helper `fixture.rs`
  compiles the selected source once per test binary with `rustc` (`--edition=2024 --crate-type=cdylib -O`), using
  `std::env::var_os("RUSTC")` or `rustc` on `PATH`, into `CARGO_TARGET_TMPDIR` (fallback
  `std::env::temp_dir()/mocassin-extension-fixtures-<pid>`), with output name `<prefix>sample<DLL_SUFFIX>` from
  `std::env::consts::{DLL_PREFIX,DLL_SUFFIX}`. On Unix it creates the directory `0700` and output file `0755` so
  the world-writable policy accepts it; it never uses `/tmp` directly as the file's parent. Compilation is cached
  with `OnceLock`; a compiler failure fails the test clearly. This works on Linux, macOS, and Windows without a
  new crate. Manual fixture build command (platform suffix shown for Linux):
  `rustc --edition=2024 --crate-type=cdylib -O src/rust/crates/mocassin-extension/tests/fixtures/sample_extension.rs -o /tmp/libsample_extension.so`
  (macOS uses `-o /tmp/libsample_extension.dylib`, Windows `-o sample_extension.dll`). Manual CLI example after
  building: `target/release/mocassin-sim --db <job.msl> --job 1 --io <shard> --extension /tmp/libsample_extension.so --extension-config '{"observe":true}'`.
- **C header.** The canonical `include/mocassin_extension.h` is the documentation/compile artifact for C and
  C++ extension authors; it carries `SPDX-License-Identifier: MIT` and is checked for layout parity by the Rust
  layout test plus the sample fixture's independent definitions. No C compiler is required by the test gates.
- The published ABI reference `docs/reference/extension-abi.md` will reproduce the header, lifecycle, host table,
  trust warning, and a minimal C/Rust extension walkthrough; the test fixture is the compiled reference example.

## 6. Tests and focused verification

Every new guard has a test that fails if the guard is removed. Named tests below are the acceptance surface; file
paths are the planned test locations.

### 6.1 `mocassin-extension` unit tests (`--lib`)

`src/rust/crates/mocassin-extension/src/{abi,config,path_policy,runner,host,platform}.rs`:

- `abi_layout_matches_the_v1_offsets_and_pointer_width`: offset/order/size checks and `abi_version` at offset 0;
  `MocassinSimulationStateV1` size/min macro and padding; `Option<unsafe extern "C" fn>` has pointer layout.
- `abi_version_major_is_checked_before_other_fields`: synthetic descriptors with `abi_version` 0, 2, `u32::MAX`
  reject; valid 1 accepted; null descriptor rejects; required `initialize`/`name`/`version` null rejects; null
  optional hooks accepted; empty/oversized/non-UTF-8 name/version rejects.
- `host_table_size_and_required_callbacks_are_guarded`: full v1 table builds with all non-null; truncated size
  fails `host_has_field` for later fields; a v1 table with a null callback is detected by validation/trampoline
  tests (guards required non-null).
- `config_validation_enforces_object_json_and_bounds`: `{}`, whitespace-wrapped object, nested object accepted;
  malformed JSON, array, scalar, `null`, empty bytes, >65,536 bytes rejected; config-source precedence helper:
  CLI overrides job entry, matching `id == name` selects job config, missing name yields `{}`, unmatched entries
  ignored; total 256 KiB guard.
- `path_policy_rejects_each_guard` (Unix mode/symlink cfg + cross-platform suffix/traversal):
  safe `libx.so` in a `0755` dir accepted; `../x.so`, empty/no filename, missing, directory, fifo/device reject;
  `.txt`/`.so.1` suffix reject; final symlink reject (Unix); mode `0666` file reject; mode `0777` immediate parent
  reject; ancestor world-writable parent under `/tmp` with safe immediate subdir allowed; non-UTF-8 path reject;
  Windows suffix `.dll` case-insensitive unit check and ACL path compile-checked.
- `duplicate_paths_and_names_are_rejected`.
- `built_in_runner_lifecycle_order_and_error_stop`: recording fake extension(s): initialize order; `before`/
  `after` order and counts; finalize reverse order; optional default hooks; failure stops remaining and finalize
  still cleans all; finalize failure first error preserved and remaining finalized; panic in built-in hook
  caught and mapped; config passed to initialize; duplicate name rejected.
- `host_trampoline_panics_never_unwind_and_map_to_codes`: fake `ExtensionHostView` panicking in `log`, `state`,
  and `request_state_save`; direct callback calls return `INVALID_ARGUMENT`/no unwind for non-void callbacks and
  log panic is swallowed; `config` pointer/len and lifetime guard; `particle_at` out-of-range returns
  `INVALID_ARGUMENT`; `request_state_save` returns `UNAVAILABLE` when saving disabled.

### 6.2 Native loader integration (`tests/native_extension.rs`)

Fixture helper builds the cdylibs per §5. Tests:

- `sample_extension_loads_logs_observes_and_lifecycles`: `load_native` on the sample returns name/version/ABI;
  fake host view records config, log messages, observed dims/particle/state; initialize/before/after/finalize
  return success and logs contain the observed particle.
- `incompatible_abi_is_rejected_before_hooks`: `incompatible_abi` fails load with exit-17-class error naming
  expected/found; no host callback/hook runs; handle closes.
- `missing_entry_and_null_entry_are_rejected`: `missing_entry` (missing symbol), `null_entry` (null pointer).
- `native_hook_failures_and_caught_panics_map_to_extension_error`: sample config modes fail initialize/before/
  after/finalize and panic-before-hook (caught in fixture wrapper -> non-zero) all produce `ExtensionError` with
  hook/ext context; no process panic; finalize cleanup rules via runner. Rust panic containment is exercised in
  the fixture and built-in tests; C++ exception containment is the documented extension-side catch obligation (no
  C++ compiler/build dependency is added to the gate).
- `native_extension_requests_state_save_and_config`: callback observed; `request_state_save` flag visible to fake
  host view only at the boundary.

### 6.3 Solver KMC integration (`tests/kmc_extensions.rs`)

Uses built-in test extensions and the existing fast minimal/reversible fixtures and recording `StateSink`:

- `hook_order_counts_and_host_observation_across_prerun_and_main`: pre-run + main run; initialize once;
  before/after once per cycle in both phases; finalize once; two extensions ordering (init/before/after A,B;
  finalize B,A); host state phases/goals/counters/time/energy and lattice dimensions/particle match the context;
  config bytes match; out-of-range `particle_at` is None.
- `observer_extension_leaves_trajectory_identical`: same seed with `extensions: None` vs observe-only built-in;
  identical counters/trackers/histograms/RNG/summary; no extra state writes; proves read-only/determinism.
- `before_cycle_error_aborts_before_the_cycle_and_saves_error_state`: error in before hook on first cycle; zero
  cycles/RNG consumed; recorder sink's last snapshot is final `"error"` at initial phase; finalize ran before the
  write; `KmcError::Extension.exit_code() == 17`.
- `after_cycle_error_aborts_after_commit_and_saves_error_state`: a recorded failing cycle; committed counters/time
  present in the final error snapshot; no further hook; finalize ordering; exit 17.
- `initialize_failure_finalizes_previous_extensions_and_skips_hooks`: two built-ins, second initialize fails;
  first finalized reverse; no cycle hooks; final error state saved; exit 17.
- `panic_in_builtin_initialize_or_hook_is_contained_as_exit_17`: panicking built-in at each hook; `catch_unwind`
  path; error state saved; finalize active; no test process panic.
- `finalize_failure_overrides_success_limit_and_cancel_to_exit_17`: completed run with failing finalize; a
  cancelled/time-limit run with failing finalize; final error state written instead of terminal state; exit 17.
- `non_extension_error_finalizes_best_effort_and_preserves_primary_code`: a forced engine/data error after
  initialize still calls finalize before the error state write, logs a finalize failure, and keeps the original
  12/13/16 code.
- `finalize_runs_on_completion_cancel_and_limit_before_final_state`: success exits original code with finalize
  before terminal sink write; extension sets cancel/limit trigger and finalize still runs before state; second
  signal is out of library scope (existing CLI signal tests cover force exit).
- `extension_error_with_no_saving_skips_state_but_returns_17`: job `NO_SAVING`/engine no-saving path; no sink
  calls; `request_state_save` returns unavailable; exit 17.
- `state_save_request_is_deferred_coalesced_and_ignored_when_no_saving`: recording sink; extension requests save
  in first cycle of a multi-cycle block with `writeOutCount = 0`; exactly one extra intermediate `"running"`
  write at the block boundary plus the final write; repeated requests coalesce; pre-run request satisfied by the
  chunk checkpoint without duplicate; NoSaving no write.
- `error_state_write_failure_keeps_exit_17`: failing `StateSink` on the error snapshot; extension error remains
  17 and the failure is logged; normal non-extension sink failure remains 16.
- `resumed_kmc_run_initializes_and_finalizes_once`: a resumed context/engine still runs extension lifecycle once
  around continuation (no re-initialization per block).
- Existing `kmc_allocation.rs` (`a_run_loop_to_completion_allocates_nothing`) stays unchanged and must remain
  zero-allocation; no-extension path adds no allocation/hooks.
- `kmc/error.rs` unit test: `KmcError::Extension` maps to 17 and displays context.

### 6.4 CLI process tests (`tests/extensions.rs`) and updates

Fixture helper as §5, `support` tuned packages, state reader dev-dependency:

- `sample_extension_loads_logs_and_observes_a_position`: run tuned package with sample + valid config; exit 0;
  stderr log has extension load/lifecycle/observation lines; stdout has normal statistics dump; `0001-run.mcs`
  and `0001-solver.json` exist; counters/state/RNG identical to a no-extension run in another shard; `.msl` bytes
  unchanged; no `.msr`; solver.json/state contain no extension path.
- `incompatible_abi_missing_symbol_and_null_entry_exit_17`: each fixture on a run exits 17; solver.json
  `exitCode = 17`, `abortReason = "error"`, error message names extension/stage; stderr log error; no `.mcs` state
  for pre-initialize failures; exit 17 is reachable by a fixture (replaces the "17 not emitted" expectation).
- `malformed_oversized_and_non_object_cli_config_exit_10_before_shard`: invalid JSON, `[]`, `"x"`, empty, >64
  KiB, config without `--extension`, config + `--no-extensions`; exit 10; no shard created; `--extension` +
  `--no-extensions` conflict exit 10. `--extension-config` in dry-run/validate-only/batch exit 10.
- `job_config_is_used_for_a_matching_explicit_extension_and_cli_config_overrides`: mutate `.msl` extension entry
  `sample` with a marker config; run with `--extension sample` -> marker/config observed (source job); run with
  `--extension sample --extension-config '{"marker":...}'` -> CLI value wins (source cli); malformed matched job
  config -> exit 17; unmatched entry -> config `{}`; invalid/oversized matched config -> exit 17.
- `no_extension_and_no_extensions_never_auto_load_or_scan`: package copy declares the sample entry with marker
  config, a fixture library is copied next to the package/cwd; run without `--extension` and run with
  `--no-extensions` both exit 0 with no marker/log/hooks (pure run); only the explicit `--extension` run creates
  the marker.
- `extension_error_saves_state_when_possible_and_writes_exit_17`: sample `fail_before_cycle` on tuned no-prerun
  package -> exit 17; `0001-run.mcs` exists, `metadata.abortReason == "error"`, counters reflect committed
  cycles; solver.json exit 17 abortReason error with diagnostic; stderr log error; stdout final error dump has
  `ERR_CODE=17`/state paths; `sim.finished` JSON (with `--log-format json`) has exitCode 17/state failed and no
  new event. With `--no-state` the same failure exits 17 with no `.mcs` and null state paths. `fail_finalize`
  after a completed run writes the error state and exits 17.
- `extension_path_policy_guards_exit_17`: each guard on a run with the sample fixture: `../` traversal path
  (even when the target exists), missing file, directory named `libx.so`, wrong suffix `.txt`/`.so.1`, final
  symlink (Unix), world-writable file `0666` (Unix), world-writable immediate parent `0777` (Unix; safe child),
  duplicate path; each exits 17 with diagnostic and no state file; safe fixture in a `0755` dir succeeds
  (guard-removal would flip these).
- `dry_run_validate_only_dry_and_batch_extension_guards`: `--dry-run`/`--validate-only` with `--extension` exit
  10; `batch --extension`/`--extension-config` exit 10 before creating root (existing test kept); `batch
  --no-extensions` accepted/forwarded (existing unit test kept); `mpi-run.py` extension flags exit 2 and
  `--no-extensions` allowed (existing Python test kept); `slurm`/`pbs` do not gain extension options.
- Existing `tests/cli.rs`, `tests/exit_codes.rs`, `tests/run.rs`, `tests/batch.rs` are updated where 19A expected
  `--extension x.so` on a run to be 10 (now path/load rejection is 17); dry-run/batch 10 expectations stay.
  `tests/support/mod.rs` adds fixture/permutation helpers if needed (`extensions` mutation stays in the CLI test
  helper using existing package mutation facilities).

### 6.5 Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-extension --lib
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-extension --test native_extension
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_extensions
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-solver --test kmc_allocation
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test extensions
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-cli --test cli --test run --test exit_codes --test batch
python3 -m pytest tools/tests/test_hpc_scripts.py -k extension
cargo fmt --manifest-path src/rust/Cargo.toml -p mocassin-extension -p mocassin-solver -p mocassin-cli -- --check
cargo clippy --manifest-path src/rust/Cargo.toml -p mocassin-extension -p mocassin-solver -p mocassin-cli --all-targets -- -D warnings
./tools/verify.sh docs --require   # design/docs edits; final freeze runs all once
```

`cargo deny check --manifest-path src/rust/Cargo.toml` (through the dependency gate at the final freeze) must pass
because `Cargo.toml`/`Cargo.lock` edges change; no new external crate version is introduced.

## 7. Non-goals, risks, and owners

| Risk / non-goal | Mitigation / owner |
| --- | --- |
| **Full-trust in-process code** can crash, corrupt memory, read/write arbitrary files, or exfiltrate despite the contract | Accepted v1 trust boundary (ADR 0014); explicit `--extension` opt-in, path policy, no auto-load, `--no-extensions` pure run, persistent warning in spec 28, and a future subprocess ADR; host docs warn. Owner: human owner / extension owner. Residual risk accepted. |
| **FFI UB / ABI drift** (wrong struct layout, null/bad pointer, unwinding, C++ exception) | `#[repr(C)]` + canonical header + layout tests; `abi_version` read first and exact 1; required/nullable checks; host-table `size` append-only with macros; no unwinding wrappers on both sides; C++ catch rule; documented trust boundary. Owner: extension ABI owner. |
| **Panics and leaks** | Host catches extension calls and host callback panics; built-in trait calls caught; fixture demonstrates caught wrapper; `NativeExtension` RAII closes handle once; finalize best effort continues after failures; extension internal allocations are the extension's responsibility and bounded to the job process. Owner: extension/solver owner. |
| **Platform loading differences** (Unix `dlopen` vs Windows `LoadLibraryExW`, suffixes, ACLs) | Isolated `platform`/`path_policy` modules; tests cover Unix filesystem/mode/symlink and suffix; Windows ACL/permission and loader behavior compile-checked and assumed on Linux gates; run `platform-ci` if the owner requires runtime proof. Owner: builder/extension owner. |
| **Path validation TOCTOU / world-writable limitations** | Canonicalize, reject `..`/final symlink/world-writable file+parent, no `/tmp` direct parent; metadata-then-load race remains under the local-attacker trust boundary; documented in `extension-abi.md`/risk table. Owner: extension owner; residual accepted. |
| **Config ambiguity/limits** | Single 64 KiB JSON-object CLI config shared by extensions; per-extension matched job config; 256 KiB total; exact bytes verbatim and not persisted; CLI syntax 10 vs runtime 17; duplicate keys follow `serde_json` behavior; owner: CLI/extension owner. |
| **Determinism / scientific drift** | No RNG/mutation callbacks; observer test proves identical trajectory; state-save requests add only files; extension-internal nondeterminism is extension-owned; `--no-extensions` pure run tested. Owner: solver owner. |
| **State save on extension error** | One final `"error"` snapshot when possible; no `.mcs` schema change; sink failure preserves 17 and logs; `NoSaving` skips; finalize failure writes error state not both. Owner: solver owner. |
| **Hook performance per cycle** | Hooks live around `run_cycle` only when `extensions` is `Some`; no-extension allocation/run proofs stay zero; extension FFI cost is opt-in and tested for hook counts. Owner: solver owner. |
| **Exit classification drift (10/16/17)** | Table in §3.1 and tests for each class; update `ExitCode` doc comment, CLI tests, spec/architecture mirrors; existing dry-run/batch 10 tests stay. Owner: CLI owner. |
| **Windows ACL complexity / no platform gate** | Direct Win32 API policy specified; Linux gates cover Unix policy; Windows behavior assumed until platform-ci; no new crate. Owner: extension owner / owner decides `platform-ci`. |
| **Dependency-policy change** | Only existing workspace edges (`libc` Unix, `serde_json`, path `mocassin-extension`) added; no new external crate/version; `cargo deny` audit expected in freeze gate; owner: builder. |
| **Scope creep into 19D/28/31** | Explicit deferred list; 19C leaves `MmcEngine` untouched and no `mmcfe.db`/GUI/package changes; 19D consumes the frozen ABI. Owner: lead/builder. |

## 8. Normative and published pages this change updates

- `dev/docs/specifications/spec-19-solver-cli-hpc-and-extensions.md`: §1 implementation status/option rows
  (extension execution now 19C; dry-run/validate-only/batch rejection; config source; `--no-extensions` pure run),
  §3 exit 17 active, §5 HPC allow-list unchanged, §6 exact ABI v1 header/host table/version/config/loading/path
  policy/hook lifecycle/panic/exit 17/state save/sample, §7 extension log behavior, acceptance/test strategy
  (extension/security rows), dependencies (`mocassin-extension` edges; no new external crate), risks.
- `dev/docs/specifications/data-contracts.md`: §5.2 options/status paragraph (extension config bounds, exit 17,
  no schema change), §5.3 `solver.json` unchanged/no path, §5.5 no new events/fields. No format version bump and
  no manifest/schema regeneration.
- `dev/docs/specifications/architecture.md`: §4 crate graph/dependency rules (`mocassin-solver` and
  `mocassin-cli` consume `mocassin-extension`; extension edges), §5.2 RNG sentence (observe-only v1, future fork
  callback), §7.3 exit 17 active, §7.5 security/threat model details.
- `dev/docs/specifications/quality-strategy.md`: CLI/security coverage lists extension ABI/config/path/panic/exit
  17 guards; fuzzing extension configs remains a spec-29 follow-up note if needed.
- `dev/docs/specifications/README.md`, `README.md`, and `AGENTS.md`: current-state paragraphs mark 19C
  implemented; 19D remains next.
- `dev/docs/development/solver-architecture.md`: crate graph/dependency rules, extension trait/host/hooks, CLI
  foundation option behavior, determinism/RNG sentence, exit 17 not reserved.
- `docs/reference/cli.md`: `mocassin-sim` option table (`--extension` repeatable run-only, `--extension-config`
  single bounded JSON object and requires extension, `--no-extensions` pure run/conflict), error/exit 17 row,
  config precedence/limits, batch/HPC rejection/forwarding, links to the ABI reference.
- New `docs/reference/extension-abi.md` plus `docs/reference/index.md` link: header, v1 structs/constants, host
  callback table/`size` append rule, required/optional, lifetimes/thread/unwind/config rules, hook timing/order/
  exit 17/state save, loading/path/security policy, CLI flags/config precedence, sample fixture, trust warning,
  and platform loading notes.
- `tools/license-headers.json` (add `src/rust/**/*.h` SPDX rule) and `tools/hpc/README.md` wording if needed for
  pure-run/extension rejection (the allow-list behavior is unchanged).
- Implementation also updates the affected Rust doc comments (`ExitCode` docs, tests) in the same change. No ADR
  update: ADR 0014 already records the ABI/trust decision and the exact v1 table is normative in spec-19 §6 and
  the published ABI reference.
