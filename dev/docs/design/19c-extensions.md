# 19C — Extension ABI v1, loader, host hooks, and unified 19C/19D CLI surface

**Slug:** `19c-extensions`. **Base:** `main` `d26ff409d603046bda48ca72be6d07f5695cc3d9`. **Extras:** `design-review`.
This note is frozen before implementation, reviewed working-only, and deleted before the merge. It is not a review
record.

This design implements spec 19 slice 19C: the in-process C extension ABI v1 (including the hooks/host capabilities
MMCFE needs so 19D consumes one frozen contract), the Rust `Extension` trait, `ExtensionRunner`/`ExtensionSession`
for built-in and native entries, path-policy and ABI-validating native loading, the KMC hook integration, panic
containment, exit 17 and state saving on extension error, the unified `--extension`/`--extension-config`/
`--no-extensions` CLI surface (including `builtin:<name>` selection and the name-keyed config map), and the
sample/reference Rust cdylib fixtures and tests. It does not implement MMCFE, MMC engine hooks, the CLI MMC
run/resume path, GUI, or schema changes.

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
(`19a-solver-cli` at `24331fe`, `19b-batch-hpc` at `79a6776`), the frozen 19D design note at
`change/19d-mmcfe` commit `9acb6c3`, and the round-1 19C design review. This revision freezes the **one unified
19C/19D interface**; 19D consumes it without modifying `mocassin-extension` ABI definitions.

## 1. Change boundary

### In scope (19C)

- `mocassin-extension` replaces its Step 00 placeholder with the real v1 contract:
  - `#[repr(C)]` `MocassinExtensionV1`, `MocassinExtensionHostV1`, `MocassinSimulationStateV1`,
    `MocassinCycleFactsV1`, `MocassinJobInfoV1`, the v1 constants, and the canonical C header
    `src/rust/crates/mocassin-extension/include/mocassin_extension.h`;
  - the object-safe Rust `Extension` trait with the six hooks (`initialize`, `before_cycle`, `after_cycle`
    with cycle facts, `before_block`, `after_block`, `finalize`), `ExtensionError`, `ExtensionHost<'_>`,
    `ExtensionHostView`, `ExtensionJobMetadata`, `ExtensionSession`, `ExtensionRunner`, `LogLevel`,
    `ExtensionState`, `ExtensionCycleFacts`, and the built-in/native adapters;
  - all v1 host callbacks, including job metadata, cycle facts, logging/config/lattice/state reads, state-save
    request, the MMC acceptance-scale setter, and completion ownership/request (KMC host returns `UNAVAILABLE`
    for the MMC-only operations, so 19C KMC extensions remain observe-only);
  - config validation and per-extension config-source selection for the unified name-keyed map, selector
    parsing helpers, path-policy validation, native `dlopen`/`LoadLibraryExW` loading, symbol/ABI validation,
    clean unload, and sanitized-summary vs full-log diagnostics;
  - the sample/reference fixture sources (`sample`, `second`, `incompatible_abi`, `missing_entry`, `null_entry`)
    and their test build helper; the canonical header parity test.
- `mocassin-solver` consumes `mocassin-extension` for KMC:
  - `KmcOptions` gains an optional `ExtensionSession`; `KmcEngine::run` invokes all six hooks in the unified
    order, constructs the KMC host view from `SimulationContext`, engine phase, and CLI-supplied job metadata,
    and maps extension failure/panic/non-zero return to `KmcError::Extension` (exit 17);
  - extension error attempts one final `"error"` state write when saving is possible; `request_state_save` is
    honoured at the next block/chunk boundary; no RNG is consumed and KMC host mutating callbacks return
    `UNAVAILABLE`; the no-extension path stays allocation-free and unchanged.
- `mocassin-cli` consumes `mocassin-extension`:
  - unified `--extension <selector>` (repeatable; filesystem path or `builtin:<name>`; argv order), single
    `--extension-config <json>` (name-keyed map, 256 KiB cap), and `--no-extensions` pure-run conflict;
  - a built-in registry whose 19C production set is empty and where 19D registers `mmcfe`; selector parsing and
    registry resolution are owned here so 19D adds a registration, not an ABI change;
  - config selection per extension name (CLI map key > package `extensions[id == name].config_json` > `{}`) and
    the unified validation/error classification/timing in §3;
  - extension session construction with job metadata (including `shard_dir`/`job_prefix`), load/ABI validation,
    exit 17 diagnostics, sanitized `solver.json.error`, and error-path state handling;
  - `--dry-run`, `--validate-only`, and `batch` reject extension requests with exit 10; `batch` keeps accepting
    and forwarding `--no-extensions` and never loads an extension; `tools/hpc/` allow-lists stay unchanged.
- **ADR 0021 — Engine-affecting extension hooks and completion ownership** is added in this change to extend
  ADR 0014's trust-boundary record for the v1 six-hook descriptor, the MMC-only acceptance-scale/completion
  callbacks, the built-in selector/config surface, and the KMC observe-only vs 19D sanctioned-perturbation
  distinction. ADR 0014 remains the base trust/ABI record; ADR 0021 is not deferred to 19D.
- Contract/documentation updates named in §8.

### Out of scope / deferred

- **19D implementation:** MMCFE config/schedule/histogram/`log_dos`/`mmcfe.db`, the built-in `mmcfe`
  implementation and its registration in the CLI registry, MMC engine hook invocation/host view, additive
  extension-completion MMC resume option, and the CLI MMC run/resume path. 19D consumes the exact contract in
  §1.1 and does not implement or edit the ABI crate.
- **Spec 28 / spec 31:** GUI persistent warning, run queue/extension configuration UI, monitoring, packaging,
  release artifacts, and a documented extension-install location.
- **Sandboxing:** subprocess host, WASM, OS sandboxing, capability tokens, and remote deploy are not v1.
  Extensions are full-trust in-process code (ADR 0014/ADR 0021).
- **Automatic discovery:** no extension-directory scan (`-extDir` is not reintroduced), no package/project
  auto-matching, no environment-variable extension path, and no extension path stored in a project or `.msl`.
  Package `extensions[]` entries are configuration only and are inert unless a matching extension is explicitly
  selected.
- **Schema changes:** no `.mocprj`, `.msl`, `.msr`, `.mcs`, `solver.json`, `events-v1`, `contracts/manifest.json`,
  or `mmcfe.db` schema/version change. Extension errors use the existing `.mcs` abort reason `"error"` and
  `solver.json` `exitCode = 17`; no new event name or report is added. Package/schema changes for MMCFE remain
  the existing data-contracts §5.4 contract owned by 19D.
- **New CLI surface:** no `--extension-dir`, no per-extension config flag, no extension requests in batch/HPC, and
  no extension-defined new engine. MMC jobs still exit 10 in 19C before any extension is loaded; 19D removes that
  restriction and wires the MMC engine hooks.
- **New external dependency version:** no new crate/version in `Cargo.lock`. `mocassin-extension` gains existing
  workspace edges (`libc` on Unix, `serde_json`, `tracing`); `mocassin-solver`/`mocassin-cli` gain the workspace
  path edge to `mocassin-extension`. The dependency-policy audit runs and must pass.

### 1.1 Unified 19C/19D interface contract and land order

**Land order.** 19C lands first (merged to `main`). 19D branches/rebases on the merged 19C commit and starts
implementation only after 19C lands. 19D **must not modify** `src/rust/crates/mocassin-extension/` ABI
definitions, headers, or hook/callback signatures. 19D implements the built-in `mmcfe` in the CLI (`mmcfe`
module), registers it in the CLI built-in registry as name `mmcfe`, adds the MMC engine hook calls/host view in
`mocassin-solver`, and adds the MMC CLI run/resume/DB path. Everything MMCFE requires from 19C is frozen below;
if a later gap is found, the 19C ABI + ADR 0021 are revised first, never bypassed with a parallel ABI.

**Extension ABI v1 (frozen by 19C; 19D consumes):**

- Hooks in `MocassinExtensionV1`/Rust `Extension`: `initialize`, `before_cycle`, `after_cycle(host, facts)`,
  `before_block`, `after_block`, `finalize`. `initialize` required; the other five optional in C (null = no-op)
  and default no-op in Rust. All run on the solver thread; unjoined spawned threads are forbidden.
- C ABI adapter and Rust built-ins share the same hooks and host view. `ExtensionRunner` owns hook dispatch,
  order, error/panic containment, config binding, and finalize cleanup for both.
- Host callbacks in v1: `log`, `config`, `environment_count`, `particle_count`, `lattice_dimensions`,
  `particle_at`, `read_state`, `read_job`, `read_cycle_facts`, `request_state_save`, `set_acceptance_scale`,
  `owns_completion`, `request_completion`. `read_job` exposes `job_id`, `kind`, `model_signature`,
  `temperature_k`, `break_tolerance` (0.0 when unset/zero), `target_mcsp`, `seed_hash`, `shard_dir`,
  `job_prefix`; `read_cycle_facts`/`after_cycle` expose `kind`, `outcome`, `has_delta_energy`,
  `delta_energy_ev`, cumulative `cycles`/`mcs`, and `lattice_energy_ev`; `set_acceptance_scale` accepts a finite
  non-negative scale (default 1.0; 0.0 accepts every non-blocked exchange without an RNG draw);
  `owns_completion(enabled)` and `request_completion()` implement extension-owned completion.
- KMC host (19C): `set_acceptance_scale`, `owns_completion`, and `request_completion` return `UNAVAILABLE`; KMC
  extensions are observe-only plus state-save requests. MMC host (19D): supports them per §2.2/§4; engine
  semantics are fixed in §4.4 so 19D only implements them against the frozen types.
- `ExtensionSession` (runner + `ExtensionJobMetadata`) is constructed by the CLI for both engines; engine options
  take `Option<&mut ExtensionSession>`. Solver host view implementation differs only in engine-specific state
  (KMC phase/goal/facts vs MMC phase/facts/scale/ownership); no extension-crate edit is needed.
- `--extension <selector>` accepts a filesystem path or `builtin:<name>`; 19C registers **no production
  built-ins** (test unit registries only), so unknown built-ins exit 10; 19D registers `mmcfe` (name/version from
  its `Extension` impl) without changing selector syntax. `mmcfe` is selected only by `builtin:mmcfe`.
- `--extension-config <json>` is a name-keyed JSON map (`{"<name>": {...}, ...}`), total ≤262,144 bytes,
  unknown keys exit 10 before shard; per-extension precedence is CLI map key > package
  `extensions[id == name].config_json` > `{}`. This is the only config contract; 19C and 19D use it unchanged.
- Engine hook order is the unified order in §4.1: initialize once; before/after cycle with facts; before/after
  block around boundary write-target/progress/abort checks; finalize reverse before terminal state; errors exit
  17 with one final `"error"` state write when possible; completion request stops before the next cycle/boundary
  and finishes with `Completed`/exit 0 after finalize. MMC engine (19D) and KMC engine (19C) both use it.

**What 19D still owns:** `mmcfe` implementation/registration; MMC engine hook calls/host view; acceptance
scaling/ownership enforcement inside MMC cycle/run; additive MMC resume option; MMC CLI run/resume;
`mmcfe.db`; MMCFE config parser and schedule; 19D tests/docs. 19C does not implement any of those.

### Why one reviewable change

The ABI types, six hooks, host callbacks, loader/runner/session, KMC hook seam, CLI selector/config contract,
and sample fixture share one security and compatibility boundary. Splitting the loader from the hooks or
freezing a KMC-only ABI would leave 19D unable to use the same crate. The change is reviewable through four
seams: pure ABI/header/validation/runner, native loader/path policy, solver KMC hook integration, and the
process CLI selector/config behavior.

### Planned paths

- `src/rust/crates/mocassin-extension/src/{lib,abi,config,loader,path_policy,runner,host,platform}.rs`,
  `include/mocassin_extension.h`, `tests/fixtures/{sample_extension,incompatible_abi,missing_entry,null_entry}.rs`,
  new `tests/{native_extension,header_parity}.rs`, and `Cargo.toml` (workspace `libc` Unix, `serde_json`,
  `tracing` edges).
- `src/rust/crates/mocassin-solver/src/kmc/{engine,error,mod}.rs` plus a new solver-side extension host module;
  `src/rust/crates/mocassin-solver/Cargo.toml` adds the `mocassin-extension` edge;
  `tests/kmc_extensions.rs`.
- `src/rust/crates/mocassin-cli/src/{main,cli,run,dry_run,batch}.rs`, new `src/rust/crates/mocassin-cli/src/
  extensions.rs` (selector/registry/config/session/load orchestration); `src/rust/crates/mocassin-cli/Cargo.toml`
  adds the `mocassin-extension` edge; new `tests/extensions.rs`, updates to
  `tests/{cli,exit_codes,batch,run}.rs` and `tests/support/mod.rs`.
- New `dev/docs/adr/0021-engine-affecting-extension-hooks.md` and `dev/docs/adr/README.md` row; ADR 0014 stays
  unchanged as the base trust record.
- Documentation pages and header config listed in §8.

## 2. Extension ABI v1 — exact unified contract

### 2.1 Canonical C header and Rust layout

The canonical header is `src/rust/crates/mocassin-extension/include/mocassin_extension.h` (including
`<stddef.h>`, `<stdint.h>`); Rust types are `#[repr(C)]` and are the exact mirror. Fixed-width C types only; no
Rust `bool`, `usize`-in-struct, enum, or `String` crosses the ABI. All function pointers are `extern "C"`.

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

#define MOCASSIN_PHASE_PRERUN 0u
#define MOCASSIN_PHASE_MAIN   1u
#define MOCASSIN_PHASE_MMC    2u

#define MOCASSIN_KIND_KMC 0u
#define MOCASSIN_KIND_MMC 1u

#define MOCASSIN_CYCLE_OUTCOME_UNKNOWN        0u
#define MOCASSIN_CYCLE_OUTCOME_ACCEPTED       1u
#define MOCASSIN_CYCLE_OUTCOME_REJECTED       2u
#define MOCASSIN_CYCLE_OUTCOME_SKIPPED        3u
#define MOCASSIN_CYCLE_OUTCOME_SITE_BLOCKED   4u
#define MOCASSIN_CYCLE_OUTCOME_START_UNSTABLE 5u
#define MOCASSIN_CYCLE_OUTCOME_END_UNSTABLE   6u

typedef struct MocassinExtensionHostV1 MocassinExtensionHostV1;

typedef struct MocassinSimulationStateV1 {
    uint32_t size;
    uint32_t phase;                /* 0 pre-run, 1 main (KMC), 2 MMC */
    uint64_t cycles;
    uint64_t mcs;
    uint64_t goal;
    double simulated_time_s;
    double lattice_energy_ev;
} MocassinSimulationStateV1;

#define MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE \
    (offsetof(MocassinSimulationStateV1, lattice_energy_ev) + sizeof(double))

typedef struct MocassinCycleFactsV1 {
    uint32_t size;
    uint32_t kind;                 /* 0 KMC, 1 MMC */
    uint32_t outcome;              /* MOCASSIN_CYCLE_OUTCOME_* */
    uint32_t has_delta_energy;     /* 0/1; 1 => delta_energy_ev is evaluated */
    uint64_t cycles;
    uint64_t mcs;
    double delta_energy_ev;        /* MMC ΔE in eV when has_delta_energy; else 0.0 */
    double lattice_energy_ev;
} MocassinCycleFactsV1;

#define MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE \
    (offsetof(MocassinCycleFactsV1, lattice_energy_ev) + sizeof(double))

typedef struct MocassinJobInfoV1 {
    uint32_t size;
    uint32_t kind;                 /* 0 KMC, 1 MMC */
    uint32_t job_id;
    uint32_t reserved;             /* must be 0 */
    uint64_t target_mcsp;
    double temperature_k;
    double break_tolerance;        /* 0.0 when unset/zero (MMC) */
    const char* model_signature;   /* borrowed UTF-8 NUL-terminated */
    const char* seed_hash;         /* borrowed 64 lowercase hex, NUL-terminated */
    const char* shard_dir;         /* borrowed UTF-8 shard directory path */
    const char* job_prefix;        /* borrowed zero-padded job prefix */
} MocassinJobInfoV1;

#define MOCASSIN_JOB_INFO_V1_MIN_SIZE \
    (offsetof(MocassinJobInfoV1, job_prefix) + sizeof(const char*))

typedef struct MocassinExtensionV1 {
    uint32_t abi_version;          /* must be 1; first member in every major */
    const char* name;              /* non-null UTF-8 NUL-terminated, 1..=64 bytes */
    const char* version;           /* non-null UTF-8 NUL-terminated, 1..=64 bytes */
    int32_t (*initialize)(MocassinExtensionHostV1* host,
                          const uint8_t* config, size_t config_len);   /* required */
    int32_t (*before_cycle)(MocassinExtensionHostV1* host);            /* optional */
    int32_t (*after_cycle)(MocassinExtensionHostV1* host,
                           const MocassinCycleFactsV1* facts);         /* optional */
    int32_t (*before_block)(MocassinExtensionHostV1* host);            /* optional */
    int32_t (*after_block)(MocassinExtensionHostV1* host);             /* optional */
    int32_t (*finalize)(MocassinExtensionHostV1* host);                /* optional */
} MocassinExtensionV1;

typedef struct MocassinExtensionHostV1 {
    uint32_t size;
    uint32_t abi_version;          /* 1 */
    void* user_data;               /* opaque host context; pass back unchanged */
    void (*log)(void* user_data, int32_t level, const char* message);
    int32_t (*config)(void* user_data, const uint8_t** out_data, size_t* out_len);
    uint32_t (*environment_count)(void* user_data);
    uint32_t (*particle_count)(void* user_data);
    int32_t (*lattice_dimensions)(void* user_data, uint32_t* out_dimensions);
    int32_t (*particle_at)(void* user_data, uint32_t environment, uint8_t* out_particle);
    int32_t (*read_state)(void* user_data, MocassinSimulationStateV1* out_state);
    int32_t (*read_job)(void* user_data, MocassinJobInfoV1* out_job);
    int32_t (*read_cycle_facts)(void* user_data, MocassinCycleFactsV1* out_facts);
    int32_t (*request_state_save)(void* user_data);
    int32_t (*set_acceptance_scale)(void* user_data, double scale);
    int32_t (*owns_completion)(void* user_data, uint8_t enabled);
    int32_t (*request_completion)(void* user_data);
} MocassinExtensionHostV1;

#define MOCASSIN_HOST_V1_HAS_FIELD(host, field) \
    ((host) != NULL && (host)->size >= offsetof(MocassinExtensionHostV1, field) + sizeof((host)->field))

#if defined(_WIN32)
#define MOCASSIN_EXPORT __declspec(dllexport)
#else
#define MOCASSIN_EXPORT __attribute__((visibility("default")))
#endif

MOCASSIN_EXPORT const MocassinExtensionV1* mocassin_extension_entry(void);
```

- **Single symbol and layout.** `mocassin_extension_entry` is the only symbol the host resolves; it returns a
  library-owned descriptor valid for the library lifetime; the host copies all fields during load. `abi_version`
  is first in every major descriptor so future hosts read only it before rejecting unknown majors. The v1 field
  orders and types above are fixed; the header and Rust types are guarded by the header-parity test (§5).
- **Error/return codes.** Hooks return `0` success; any non-zero return (positive or negative) aborts with exit
  17 and a diagnostic naming extension/hook. Host callbacks return `OK` (0), `INVALID_ARGUMENT` (1) for bad/null/
  out-of-range/insufficient-size arguments, or `UNAVAILABLE` (2) when an operation does not apply (e.g. MMC-only
  callbacks in KMC, `request_state_save` under `NoSaving`). The extension decides how to react; a hook returning
  non-zero aborts the job.
- **Threads/unwinding.** All hooks and callbacks run synchronously on the solver thread; extension-spawned
  threads must be joined before returning; callbacks are non-reentrant and must not be called from other threads
  or after the hook returns. The contract forbids Rust panic/C++ exception across the ABI (Rust extensions catch
  panics inside every exported function; C++ extensions catch exceptions). The host also wraps every call into
  an extension in `catch_unwind(AssertUnwindSafe(...))` and every host-callback trampoline in `catch_unwind`
  (log swallows/marks; others return an error status). A process abort/memory corruption is outside containment
  (ADR 0014/ADR 0021 trust boundary).
- **Strings/lifetimes.** All strings across the ABI are UTF-8, NUL-terminated, valid only for the call/callback
  or hook in which they are supplied (job-info strings are valid until the next host callback in that hook or the
  hook returns, whichever is first; the extension copies any it retains). `name`/`version` are copied during
  load; log messages are copied immediately (bounded to 4096 bytes, invalid UTF-8 logged as a host warning).
  `read_job`/`read_state`/`read_cycle_facts` write borrowed fields only during the callback/hook; `user_data` and
  the host table are host-owned, immutable, and valid only for that hook call.
- **Config ownership/bounds.** `config` is a non-null pointer to `config_len` bytes of valid UTF-8 JSON **object**
  text, `2..=262,144` bytes (`{}` is the minimum/default; 256 KiB maximum matching the CLI map cap), host-owned
  and valid only for `initialize`; the extension must not retain it. `config_len` is exact bytes (no NUL
  terminator required). Config is passed verbatim; validation of UTF-8/JSON/object/cap occurs before `initialize`.
  A package `extensions` entry from a normal `.msl` is tighter in practice (data-contract `JOB018` one object
  ≤64 KiB, ≤16 entries, ≤256 KiB total), but the host consumer bound is the one 256 KiB buffer cap; an
  oversized/invalid effective config is exit 17.
- **Host table version/size.** `size` is `sizeof(MocassinExtensionHostV1)` for the host build; `abi_version` is
  `1`; `user_data` and every callback in the v1 prefix are non-null. Future hosts append fields and increase
  `size` without changing `abi_version` or moving the v1 prefix; extensions check
  `MOCASSIN_HOST_V1_HAS_FIELD(host, field)` (`size >= offsetof + sizeof`) before reading appended fields and
  fail `initialize` (exit 17) if a required callback is absent. Hosts must not read/write past `size`.
  Extensions must not mutate the table or retain it.
- **Size-handshake structs.** `read_state`, `read_job`, and `read_cycle_facts` take caller-initialized structs
  with `size` first: the caller sets `size` to its struct size; the host requires at least the corresponding
  `*_MIN_SIZE`, fills fields up to `min(input size, host struct size)`, sets `out->size` to the bytes filled
  (`sizeof` of the v1 struct), and returns `OK`; smaller/null returns `INVALID_ARGUMENT` without partial writes.
  `after_cycle` receives a host-owned `const MocassinCycleFactsV1*` with `size = sizeof(MocassinCycleFactsV1)`
  and `has_delta_energy`/`delta_energy_ev` set from the completed cycle; it is valid only for that call.
  `read_cycle_facts` returns the most recent completed cycle facts (`outcome = UNKNOWN`, `has_delta_energy = 0`,
  zeroed counters before the first cycle) valid in all hooks; `read_job` returns the same immutable metadata for
  the run; `read_state` gives current phase/goal/cycles/mcs/time/energy (`phase = 0/1/2`).

### 2.2 Host callback semantics (v1)

| Callback | Signature/inputs | Output/rules/lifetime |
| --- | --- | --- |
| `log` | `user_data`, level 0–4, NUL UTF-8 message | Copies ≤4096 bytes immediately; logs via `tracing` with extension name and job fields. Unknown level -> `info`; invalid UTF-8 -> host warning. Never unwinds. |
| `config` | `user_data`, non-null `out_data`/`out_len` | Borrowed effective config bytes of this extension for the current hook (same bytes as `initialize`); valid until next callback in that hook or hook return. Caller copies retained bytes. Null returns `INVALID_ARGUMENT`. |
| `environment_count` | `user_data` | `A·B·C·P` count; never fails. |
| `particle_count` | `user_data` | compiled particle count including void index 0; never fails. |
| `lattice_dimensions` | `user_data`, non-null `out[4]` | `[a,b,c,positions_per_cell]`; null -> `INVALID_ARGUMENT`. |
| `particle_at` | `user_data`, env index `0..environment_count`, non-null `out` | Current compiled particle id (`u8`, 0=void) in row-major `((a*B+b)*C+c)*positions_per_cell + position`; out-of-range/null -> `INVALID_ARGUMENT`; allocation-free read-only. |
| `read_state` | `user_data`, initialized `MocassinSimulationStateV1*` | Filled as in §2.1: phase (`0` pre-run, `1` main KMC, `2` MMC), cumulative `cycles`/`mcs`, phase `goal` (pre-run/main target or MMC target), `simulated_time_s`, `lattice_energy_ev`. Valid in all hooks; read-only. |
| `read_job` | `user_data`, initialized `MocassinJobInfoV1*` | Immutable run metadata: `kind` 0 KMC/1 MMC, `job_id`, `target_mcsp`, `temperature_k`, `break_tolerance` (0.0 when unset/zero), borrowed `model_signature`, `seed_hash` (64 lowercase hex), `shard_dir` (UTF-8 path), `job_prefix` (zero-padded). Caller copies strings; borrowed valid until next callback/hook return. If the shard path is not valid UTF-8 the callback returns `UNAVAILABLE` (the CLI also requires a UTF-8 shard path when any extension is selected; exit 10 before shard). |
| `read_cycle_facts` | `user_data`, initialized `MocassinCycleFactsV1*` | Last completed cycle facts for this engine: `kind`, `outcome` codes, `has_delta_energy`/`delta_energy_ev` (MMC: evaluated `S2-S0` in eV when energy was evaluated, including accepted/rejected; 0/0.0 for `SiteBlocked`/no-op; KMC: `has_delta_energy = 0`), cumulative `cycles`/`mcs`, `lattice_energy_ev`. Before first cycle: `outcome = UNKNOWN`, `has_delta_energy = 0`, current counters/energy. Read-only. |
| `request_state_save` | `user_data` | Sets deferred save request; no synchronous write. `OK` if accepted (or saving enabled during `finalize` where terminal write satisfies), `UNAVAILABLE` under `NoSaving`/`--no-state` or outside an active run. Coalesces to next block/chunk boundary (§4.3). |
| `set_acceptance_scale` | `user_data`, `double scale` | **MMC only** (19D host): requires finite `scale >= 0.0`; sets the engine acceptance multiplier for subsequent MMC cycles (default `1.0`; `scale = 0.0` accepts every non-blocked exchange without an RNG draw; negative/NaN/Inf or bad state -> `INVALID_ARGUMENT`, value unchanged). KMC host returns `UNAVAILABLE`. Not persisted in `.mcs`; an extension on resume sets it again from its own state. |
| `owns_completion` | `user_data`, `uint8_t enabled` (0/1) | **MMC only** (19D host): declares/clears extension-owned completion (default off). While enabled, the MMC engine suppresses normal `target_mcsp` completion and equilibrium break checks; cancellation/time/rate/numerical/extension errors still stop the run. KMC host returns `UNAVAILABLE`. Not persisted in `.mcs`; extension re-declares on each invocation. Non-0/1 value -> `INVALID_ARGUMENT`. |
| `request_completion` | `user_data` | **MMC only** (19D host): requires completion ownership enabled (`INVALID_ARGUMENT` otherwise); sets a pending completion request and returns `OK`. The engine checks it after each hook group (`initialize`, `before_cycle` before running that cycle, `after_cycle` after that committed cycle, `before_block` before boundary actions, `after_block` after boundary actions), stops remaining cycle/boundary work, runs finalize, then the normal `Completed` terminal path (`.mcs` reason `completed`, `solver.json` exit 0). In `finalize` it returns `UNAVAILABLE` (the run is already terminal); coalesces; KMC host returns `UNAVAILABLE`. |

Safety/aliasing: all callbacks are read-only snapshots except the sanctioned MMC scale/ownership/completion
requests and the deferred save request. No callback directly mutates lattice, counters, RNG, time, energy, goals,
or normalization; no callback writes `.msl`/`.msr` or opens a file. The extension cannot request arbitrary
state mutation or RNG draws; the only allowed trajectory influence is the explicit MMC acceptance scale and
completion ownership, so an observer-only extension cannot perturb the trajectory and a sanctioned MMCFE-style
extension changes it only through those documented controls.

### 2.3 Required/optional checks and versioning

- Descriptor: symbol `mocassin_extension_entry` required; returned pointer non-null; `abi_version == 1`;
  `name`/`version` non-null valid UTF-8 1..=64 bytes; `initialize` non-null; `before_cycle`, `after_cycle`,
  `before_block`, `after_block`, `finalize` may be null (no-op). Null required fields or invalid strings -> exit
  17 before any hook.
- `abi_version` major handling: host reads the first `uint32_t` only, accepts exact `1`; any other value (0, 2,
  unknown) is exit 17 naming expected/found before reading any other field. There is no v1 minor field:
  compatible host capabilities append via `MocassinExtensionHostV1.size`; a descriptor layout/hook-set change
  (or new extension-side callback) is a future major ABI and new ADR. ADR 0021 records that the v1 hook set is
  fixed with all six hooks now, so 19D needs no descriptor change.
- Host table: every field in the v1 prefix is required non-null; `abi_version == 1`; size checks guard appended
  fields. `read_job`/`read_state`/`read_cycle_facts` size minimums are checked; `read_job` returns `UNAVAILABLE`
  only for a non-UTF-8 shard path; `set_acceptance_scale`/`owns_completion`/`request_completion` availability
  depends on engine kind as in §2.2.

### 2.4 Rust trait, host view, runner/session, and built-in mapping

`mocassin-extension` defines:

```rust
pub trait Extension {
    fn name(&self) -> &str;
    fn version(&self) -> &str;
    fn initialize(&mut self, host: &mut ExtensionHost<'_>, config: &[u8]) -> Result<(), ExtensionError>;
    fn before_cycle(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> { Ok(()) }
    fn after_cycle(&mut self, host: &mut ExtensionHost<'_>, facts: &ExtensionCycleFacts)
        -> Result<(), ExtensionError> { Ok(()) }
    fn before_block(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> { Ok(()) }
    fn after_block(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> { Ok(()) }
    fn finalize(&mut self, host: &mut ExtensionHost<'_>) -> Result<(), ExtensionError> { Ok(()) }
}
```

- `ExtensionHost<'_>` is the safe wrapper over `ExtensionHostView` with: `log(LogLevel, &str)`, `config() ->
  &[u8]`, `environment_count()`, `particle_count()`, `lattice_dimensions()`, `particle_at(u32) -> Option<u8>`,
  `state() -> ExtensionState`, `job_metadata() -> &ExtensionJobMetadata`, `cycle_facts() ->
  ExtensionCycleFacts`, `request_state_save() -> Result<(), HostOperationError>`, `set_acceptance_scale(f64)
  -> Result<(), HostOperationError>`, `owns_completion(bool) -> Result<(), HostOperationError>`,
  `request_completion() -> Result<(), HostOperationError>`. `HostOperationError` distinguishes
  `InvalidArgument` and `Unavailable` (matching host callback codes 1/2). `ExtensionHostView` is the trait
  implemented by the solver host state (KMC in 19C, MMC in 19D) and test fakes:

```rust
pub trait ExtensionHostView {
    fn log(&mut self, extension: &str, level: LogLevel, message: &str);
    fn environment_count(&self) -> u32;
    fn particle_count(&self) -> u32;
    fn lattice_dimensions(&self) -> [u32; 4];
    fn particle_at(&self, environment: u32) -> Option<u8>;
    fn state(&self) -> ExtensionState;
    fn job_metadata(&self) -> &ExtensionJobMetadata;
    fn cycle_facts(&self) -> ExtensionCycleFacts;
    fn request_state_save(&mut self) -> Result<(), HostOperationError>;
    fn set_acceptance_scale(&mut self, scale: f64) -> Result<(), HostOperationError>;
    fn owns_completion(&mut self, enabled: bool) -> Result<(), HostOperationError>;
    fn request_completion(&mut self) -> Result<(), HostOperationError>;
}
```

  KMC implementations return `Unavailable` for the three MMC-only operations; MMC implementations enforce
  finite/non-negative scale, boolean ownership, and ownership-before-request, storing the pending values in the
  host state for the engine to read after hooks. The host wrapper supplies per-entry `config` from the runner
  (not on the shared view), matching the C `config` callback.
- `ExtensionJobMetadata` fields: `job_id: u32`, `kind: ExtensionSimulationKind` (`Kmc`/`Mmc`),
  `model_signature: String`, `temperature_k: f64`, `break_tolerance: f64`, `target_mcsp: u64`, `seed_hash:
  String`, `shard_dir: PathBuf`, `job_prefix: String`. It is constructed once by the CLI after job/shard
  resolution and shared by reference in the session; the C `read_job` callback projects it to
  `MocassinJobInfoV1` (requiring a UTF-8 `shard_dir`; otherwise `UNAVAILABLE`).
- `ExtensionError` (`thiserror`) carries extension name, hook/stage, message, and optionally the full
  filesystem path for diagnostics; it exposes `diagnostic()` (full, for logs/stderr) and `summary()` (path
  omitted/redacted, for `solver.json.error`). Built-in trait panics are caught by the runner and become
  `ExtensionError::Panic` (exit 17), never attach to 13.
- `ExtensionRunner` holds ordered entries (`Builtin(Box<dyn Extension>)` or `Native(NativeExtension)`) with each
  entry's validated effective config and name/version. Construction API: `ExtensionRunner::new()`,
  `push_builtin(Box<dyn Extension>, Vec<u8>)` and `push_native(NativeExtension, Vec<u8>)` (or
  `load_native(&Path) -> Result<NativeExtension, ExtensionError>` first), each validating the entry's
  name/version/config and rejecting duplicate names/paths; `is_empty()`. Lifecycle methods:
  `initialize(host)`, `before_cycle(host)`, `after_cycle(host, facts)`, `before_block(host)`,
  `after_block(host)`, `finalize(host)`, all returning `Result<(), ExtensionError>` and taking
  `&mut dyn ExtensionHostView`. Cycle/block hooks invoke active entries
  in insertion order and stop at the first error; `finalize` invokes all initialized, not-yet-finalized entries
  in reverse order, continues after failures/panics, records the first failure, and is idempotent. `initialize`
  stops at first failure (failing entry not active; earlier active entries remain). Duplicate extension names
  and duplicate canonical native paths are rejected (exit 17). A runner is single-run; dropping closes native
  handles. The CLI built-in registry maps `name -> fn() -> Box<dyn Extension>` (empty in 19C; 19D registers
  `mmcfe` and constructs it from host `job_metadata()`), and the CLI resolves each selected built-in into a
  `push_builtin` entry.
- `ExtensionSession` owns `ExtensionRunner` + `ExtensionJobMetadata`; it exposes `new(runner, metadata)`,
  `metadata() -> &ExtensionJobMetadata`, and mutable access to the runner for the engine lifecycle calls. The
  solver engine options take `Option<&mut ExtensionSession>` (`KmcOptions::extensions`; 19D adds the analogous
  MMC option). `None` skips all extension hook work. Both built-ins and native adapters use the same
  runner/config/session path;
  built-ins call trait methods directly (no FFI), native entries build the v1 host table/per-hook context
  around the same `ExtensionHostView`/host wrapper, map nullable hooks to no-op, catch panics, and map non-zero
  returns to `ExtensionError`. A Rust cdylib implements the same contract with its own C ABI wrapper
  (`catch_unwind` inside exported functions).
- **Observation vs sanctioned influence (explicit).** An extension that only calls read-only callbacks, logs,
  and `request_state_save` cannot change counts, RNG draws, energy, or time; KMC extensions are in this class and
  the KMC observer baseline is identical to no extension. `set_acceptance_scale`, `owns_completion`, and
  `request_completion` are sanctioned MMC-only controls that intentionally change acceptance/completion; they
  return `UNAVAILABLE` in KMC. No extension gets raw RNG or direct state mutation. For a fixed seed, package,
  extension binary/config, and schedule, the core trajectory and results are deterministic; the host adds no
  RNG draws beyond the MMC acceptance draw rule in §4.4.

## 3. Loading, unified CLI surface, config, and security

### 3.1 CLI option semantics (unified for 19C and 19D)

| Option | Rule |
| --- | --- |
| `--extension <selector>` | Run-only, repeatable (`clap` append); order is argv order. A selector is either `builtin:<name>` or a filesystem path. `builtin:` requires a non-empty name (`<name>` follows extension-name rules: 1..=64 UTF-8 bytes); malformed `builtin:` or an unregistered name is exit 10 before package/shard. 19C's production built-in registry is empty; 19D registers `mmcfe`, so `--extension builtin:mmcfe` becomes valid in 19D without a 19C ABI edit. Any selector not starting with `builtin:` is a path (a literal path beginning `builtin:` must be written `./builtin:...` or absolute). Multiple built-in/native selectors may be mixed; initialize/cycle/block order is argv order, finalize reverse. Duplicate canonical native path or duplicate extension name is exit 17 (deferred to the extension-validation error path after shard setup). Conflicts with `--no-extensions` (clap exit 10). Rejected in `--dry-run`, `--validate-only`, `batch` (10). |
| `--extension-config <json>` | Single occurrence; requires `--extension` (clap; exit 10 if absent); run-only (`--dry-run`/`--validate-only`/`batch` reject with 10). Must be UTF-8 JSON **object** mapping extension names to JSON **objects**: top-level `{...}`; every value an object; total byte length 2..=262,144 (256 KiB). Malformed JSON, non-object top-level/value, or oversize is exit 10 before package/shard. Any key that does not equal the `name` of an explicitly selected extension is exit 10 before shard (validated once selected names are known; see sequencing). Missing key for an extension is not an error: per-name precedence falls through. Duplicate JSON keys follow the JSON parser's last-value behavior. |
| `--no-extensions` | Pure-run guarantee. Conflicts with `--extension` (and therefore `--extension-config`) in the parser (exit 10: explicit conflict, never a silent override). With no extension request, accepted in run, dry-run, validate-only, and batch; no library/built-in loaded, no package extension entry acted on, no hook runs. In batch it is forwarded to children. |

- **Explicit opt-in only.** Only selectors listed by `--extension` are instantiated/loaded. No directory/package/
  project/cwd/environment scan; package `.msl` `extensions[]` entries are configuration only and are inert
  unless a selected extension's name matches. With no `--extension`, a package declaring extensions runs purely.
- **No extension path in a project/package/state/summary.** `.msl` is read-only; `.msr` is never opened;
  `solver.json`, `.mcs`, and reports/events have no extension path fields. Structured logs/stderr diagnostics
  may include the full path for troubleshooting. `solver.json.error` uses the sanitized `ExtensionError::summary`
  and omits/redacts filesystem paths; tests pin this (§6.4).
- **Unified error classification (10 vs 17):**
  - **Exit 10 (CLI/selection/config, before package/shard unless parser):** clap errors; conflicts; extension
    flags in write-free/batch/HPC; malformed/unknown `builtin:<name>` selector; malformed/non-object/oversized
    `--extension-config` document or value; unknown `--extension-config` key not matching a selected extension;
    non-UTF-8 shard path with an extension selection; `batch --extension...`.
  - **Exit 17 (extension validation/runtime, reported after shard/log setup):** path-policy rejection (missing,
    non-regular, directory, traversal, final symlink, suffix, world-writable file/parent, non-UTF-8 path), duplicate
    canonical path/name, load/symbol failure, invalid descriptor/ABI/name/version/length/UTF-8, invalid or
    oversized effective package config, initialize/hook/finalize non-zero or panic, caught boundary panic,
    MMC-only callback rejected/unavailable at hook level if the extension propagates it. Path/load/ABI/path
    failures after shard setup log the full diagnostic and write `solver.json` exit 17 with sanitized error and
    no `.mcs`; engine-level failures take the final error-state path (§4).
- **Batch/HPC.** `batch` rejects `--extension`/`--extension-config` (including `builtin:...`) with exit 10 before
  root/shard; `--no-extensions` accepted/forwarded; supervisor never loads extensions; children have no
  extension selection. `mpi-run.py` allow-list unchanged (`--no-extensions` allowed; `--extension`,
  `--extension-config` rejected exit 2 before launch); `slurm`/`pbs` take no extension options and set no
  extension directory. Child exit 17 remains a batch failure (continue -> 5, fail-fast -> 17). 19D's MMC jobs
  run plain MMC through batch/HPC unless explicitly selected in a direct single-job invocation.
- **Write-free modes.** `--dry-run` and `--validate-only` reject any `--extension`/`--extension-config` with exit
  10, load/initialize nothing, and create no shard/DB; `--no-extensions` accepted. 19D retains this behavior for
  MMC/MMCFE (validate-only does not open `mmcfe.db`/validate extension config).
- **MMC jobs in 19C.** The 19A MMC run rejection (exit 10) happens before extension loading; 19D removes it and
  implements MMC host/engine hooks using §4's contract.

### 3.2 Config shape, precedence, and sequencing

Effective config for a selected extension named `N`:

1. If `--extension-config` contains key `N`, use that value object (CLI precedence), serialized as compact
   JSON object bytes as the host-owned buffer for `initialize`/`config` (numeric value semantics preserved;
   token spelling is not promised for CLI config).
2. Otherwise, if the job's `.msl` `extensions[]` contains `id == N`, use its exact `config_json` UTF-8 bytes
   (package precedence) after validating it is a JSON object and ≤262,144 bytes; invalid/oversized matched
   package config is exit 17 before `initialize`.
3. Otherwise `{}` (two bytes).

Effective config is not persisted in `.mcs`/`solver.json`; config source (`cli`/`job`/`default`) is logged at
info. Package entries whose id matches no selected extension are ignored (no auto-load/error). `--no-extensions`
ignores all package entries. The ABI buffer limit is 262,144 bytes; CLI document total is 262,144 bytes; the
normal project/job writer's `JOB018` bounds (≤64 KiB per object, ≤16 entries, ≤256 KiB total) remain the build-side
contract for authored `.msl` entries.

**Ordering (single-job run):**

1. Parse CLI; structural validation: selector syntax (`builtin:` malformed), config JSON parse/object/values/
   256 KiB cap, flags/conflicts (10). These happen before opening the package.
2. Open package/load job/kind check; resolve shard/redirects (existing exit 11/12/16/10 rules); reject extension
   selection if the resolved shard directory is not UTF-8 (10) before creating anything.
3. Resolve selected extensions without writing shard/logs: resolve `builtin:` names against the CLI registry
   (unknown -> 10 before shard). If `--extension-config` is present, native descriptor load (no hooks) is
   needed to learn selected native names for unknown-key validation; path policy/load/ABI/descriptor validation
   and duplicate path/name detection run and any exit-17 error is held deferred. If all selected names resolve,
   validate `--extension-config` keys are a subset of selected names (unknown -> 10 before shard; no shard
   created). If a deferred 17 error exists, skip unknown-key validation and report the extension error (17)
   after shard/log setup (it takes precedence over config-key validation). With no `--extension-config`, native
   path/load/ABI validation is deferred entirely to step 4. No extension hook or initialize runs before the
   shard.
4. Create shard/open logs/init logging+tracing/`sim.started`. If a deferred 17 error exists (or, without a
   config map, native path/load/ABI validation performed now fails), log its full diagnostic, emit
   `sim.finished` (exit 17/failed), write `solver.json` with sanitized `error`/`abortReason = "error"` and null
   state paths, return 17 (no `.mcs`). Thus load/ABI/path failures are always reported after shard/log setup
   with `solver.json`, while the pre-shard descriptor load exists only to satisfy unknown-key exit 10 before
   the shard.
5. Validate/select effective configs for selected extensions (package config errors -> exit 17 with the same
   post-shard no-state/`solver.json`/log path). Build `ExtensionSession` with runner entries + ordered configs +
   `ExtensionJobMetadata` (shard dir/prefix/job id/kind/model_signature/temperature_k/break_tolerance/
   target_mcsp/seed_hash). Log load summaries (name/version/path/configSource; not config contents) at info.
6. Existing state resume/context/engine construction; engine `initialize`/hooks/finalize; extension errors from
   engine take the §4 final-error-state path. Already-completed (18) does not initialize/finalize; loaded
   libraries drop; config validation already ran.

### 3.3 Path policy

Every native selector path is UTF-8 text and is validated before loading; failures are exit 17 (full diagnostic
logged; sanitized summary in `solver.json`):

1. **Non-empty, no traversal.** Reject empty/no file name and any `ParentDir` (`..`) component anywhere in the
   supplied path (before resolving). Absolute paths and relative paths without `..` allowed; `.`/ancestor names
   allowed; relative resolves against cwd.
2. **Regular file, not final symlink.** `symlink_metadata(&raw)` must exist and be a regular file (not
   directory/fifo/socket/device/final symlink; Windows also rejects reparse-point files). Ancestor directory
   symlinks are allowed/resolved (so safe subdirectories under `/tmp`/macOS symlinked roots work); final path
   may not be a symlink. Canonicalize to absolute and re-check regular file + suffix.
3. **Platform suffix.** Final canonical file name ends with `.so` (Linux/BSD/other Unix), `.dylib` (macOS), or
   `.dll` (Windows; case-insensitive on Windows, exact lowercase on Unix). `libfoo.so.1`/`.txt` rejected.
4. **Not in a world-writable location.**
   - **Unix:** canonical extension file and its immediate parent directory must not have world-write (`0o002`)
     set; a world-writable file (`0666`/`0777`) or immediate parent (`0777`, including sticky `/tmp` as the
     immediate parent) is rejected. Ancestors above the immediate parent are not checked.
   - **Windows:** inspect the file and its immediate parent's DACL ACEs, **not** `AccessCheck` on the caller token.
     Use `GetNamedSecurityInfoW(..., DACL_SECURITY_INFORMATION, ...)`, enumerate ACEs with
     `GetAclInformation`/`GetAce`, resolve the `Everyone` (`S-1-1-0`) and `Builtin Users` (`S-1-5-32-545`)
     trustee SIDs (`ConvertStringSidToSidW`/`EqualSid`), and reject when the DACL is null (null DACL grants
     everyone full access) or an access-allowed ACE for either trustee has any write right
     (`FILE_WRITE_DATA`, `FILE_APPEND_DATA`, `FILE_WRITE_EA`, `FILE_WRITE_ATTRIBUTES`, `DELETE`, `WRITE_DAC`,
     `WRITE_OWNER`, or `GENERIC_WRITE`/`GENERIC_ALL` bits). API/security-descriptor failure fails closed
     (reject). This path is compile-checked and assumed on Linux gates, consistent with 19A/19B Windows signal
     precedent; runtime proof remains an owner `platform-ci` choice.
5. **Residual TOCTOU.** Metadata validation/canonicalization then load by path; a local attacker replacing the
   file between validation and load is residual under the full-trust v1 model (§7).

### 3.4 Dynamic loading, unload, dependencies, and diagnostics

- **Unix (Linux/macOS/BSD):** `libc::{dlopen, dlsym, dlclose, dlerror}` with `RTLD_NOW | RTLD_LOCAL` on the
  canonical UTF-8 path; resolve only `mocassin_extension_entry`; call inside `catch_unwind`, validate/copy
  descriptor, hold handle. Failure closes immediately.
- **Windows:** direct `extern "system"` declarations to `kernel32` (`LoadLibraryExW`, `GetProcAddress`,
  `FreeLibrary`, `GetLastError`) using the wide canonical path with
  `LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32`; narrow symbol lookup; same
  validation/cleanup; `advapi32` raw declarations for the DACL rule above.
- **Dependencies:** `mocassin-extension` gains only existing workspace edges:
  `[target.'cfg(unix)'.dependencies] libc.workspace = true` and
  `[dependencies] serde_json.workspace = true`, `tracing.workspace = true` (tracing is needed by the runner/
  loader/drop warning path; no separate warning channel). `mocassin-solver` and `mocassin-cli` gain the
  workspace path edge `mocassin-extension.workspace = true`. No new external crate/version enters
  `Cargo.lock`; `Cargo.lock` dependency edges and manifests change, so the dependency-policy audit
  (`cargo deny`) runs at the freeze gate and must pass. `libloading` is not used.
- **Unload/leaks:** `NativeExtension` owns its handle; `Drop` calls `dlclose`/`FreeLibrary` once, after hooks,
  and logs a failed close at `warn` through `tracing` without changing the exit code. Never unload between
  hooks/after `finalize` (except library destructors during unload, extension's trust-boundary
  responsibility). Host copies all retained data; no extension pointer past its call; panic payloads dropped;
  extension-internal leaks are bounded to the job process.
- **Diagnostics and sanitized summaries:** load success logs at info with extension/version/path/configSource
  (not contents); failures log at error with stage (`path`, `load`, `symbol`, `abi`, `config`, `initialize`,
  `before_cycle`, `after_cycle`, `before_block`, `after_block`, `finalize`), full path when known, and message.
  CLI stderr may name paths for early/CLI errors. `ExtensionError::diagnostic()` (full path) is used for logs
  and process diagnostics; `ExtensionError::summary()` (path omitted/redacted) is stored in `solver.json.error`
  so `solver.json` never contains an extension filesystem path. No new `events-v1` event; tracing JSON lines are
  not events.

## 4. Hook points, engine integration, and failure semantics

### 4.1 Unified hook order (19C KMC implements all six; 19D MMC implements the same)

`KmcOptions::extensions: Option<&'a mut ExtensionSession>` (and 19D's analogous MMC option) selects the
session; `None` skips all hook work. `ExtensionRunner` invokes only active entries, in insertion order for
lifecycle/cycle/block hooks and reverse for finalize; null optional hooks are no-ops.

1. **Entry checks first (KMC).** Existing `already_completed`/resumed-completed checks return exit 18 without
   initialize/finalize and without state writes; loaded libraries drop. Context/engine construction errors
   occur before initialize and take their existing codes/state behavior.
2. **Initialize once.** After context/engine construction, after any immediate KMC pre-run reset
   (`start_phase == Prerun` with `mcs >= pre_run`), and before the first cycle, `initialize` runs once with a
   session host view whose phase is the phase of the first cycle (`Prerun` 0, `Main` 1, or `Mmc` 2), goal is
   that phase's goal, counters/time/energy are current (`fresh`/resumed), and saving enabled = `!NoSaving`.
   Failure finalizes previously initialized entries and aborts (no cycle).
3. **Cycle loop.** For each cycle:
   - `before_cycle(host)` immediately before selection/cycle work; failure aborts before any cycle state/RNG/
     counter change.
   - run the KMC/MMC cycle; on cycle error do not call `after_cycle`; take the engine's existing error path
     (finalize best effort before error state write).
   - after a successful cycle and its post-cycle bookkeeping (KMC pre-run `RawMax`; MMC counters/statistics/
     energy commit), `after_cycle(host, facts)` with `facts` describing that outcome/delta/cumulative
     counters/energy. Failure after commit aborts immediately; the committed cycle remains in the error state.
   - KMC facts map `CycleOutcome` to `ACCEPTED`/`REJECTED`/`SKIPPED`/`SITE_BLOCKED`/`START_UNSTABLE`/
     `END_UNSTABLE`, `has_delta_energy = 0`, `delta_energy_ev = 0.0`; KMC extension order cannot alter cycle
     outcomes/RNG. MMC facts use `ACCEPTED`/`REJECTED`/`SITE_BLOCKED` and carry `delta_energy_ev =
     MmcOutcome.delta_energy_ev` with `has_delta_energy = 1` when energy was evaluated (including rejected
     with an evaluated delta; 0/0.0 for blocked/unevaluated no-op).
   - A pending MMC completion request is checked after each hook group: after `before_cycle` the current cycle is
     not run; after `after_cycle` that committed cycle is included; in either case no further cycle runs and the
     engine proceeds directly to finalize then the `Completed` terminal path (no block boundary hooks).
4. **Block boundary.** A block is one KMC pre-run chunk, one KMC main block, or one MMC block. After its cycles
   (unless completion/error already stopped the run):
   - `before_block(host)` runs immediately before the engine's boundary work (write-target/checkpoint writes,
     normalization/recompute, progress/statistics, cancellation/completion/time/rate checks, KMC pre-run reset).
     Failure aborts before those boundary actions.
   - the engine performs its existing boundary actions, including any state writes/progress/aborts; KMC
     pre-run computes normalization/checkpoint/progress/checks and resets on reaching the pre-run goal; KMC
     main and MMC check write targets/progress/aborts.
   - if a terminal abort/cancellation/completion is chosen at the boundary, `after_block` is **not** called;
     proceed to finalize/terminal path. If the engine continues (including a KMC pre-run→main transition after
     reset), `after_block(host)` runs after those checks; failure aborts with an error after any already-performed
     boundary actions.
   - A completion request from `before_block` skips the boundary actions and goes directly to finalize/Completed
     (no `after_block`); from `after_block` the boundary actions are already done and the run finishes
     `Completed` before the next block. `after_block` is not called for any terminal abort/cancellation/completion
     chosen in the boundary checks.
5. **Finalize/termination.** Normal terminal summaries (Completed, EquilibriumReached, TimeLimit, RateLimit,
   Cancelled) finalize all initialized extensions in reverse order before the terminal state write. On
   extension error in initialize/cycle/block/finalize, finalize all initialized entries reverse (including one
   whose cycle/block hook failed; not one whose initialize failed), log secondary failures, and abort exit 17.
   On non-extension engine/context error (12/13) or state-sink error (16), finalize best-effort before the final
   error state write, log secondary failures, and preserve the primary code. `after_cycle` is never called for
   a failed cycle; no hooks run after a terminal summary except finalize. First signal: finish current block,
   finalize before terminal state, preserve 15 unless finalize fails (17/error state); second signal force-exits
   15 immediately without finalize/state guarantee.

### 4.2 MMC-specific controls (contract frozen by 19C; engine side implemented by 19D)

- `set_acceptance_scale(s)` (MMC only): default `1.0` at invocation/server state; value is read for each
  acceptance decision. For an evaluated MMC exchange `Δ = S2 - S0` (in `kT_job`), define `Δ_eff = scale * Δ`;
  reject non-finite `S0`/`S2`/`Δ` with the existing exit 13, and a non-finite product (overflow) is exit 13.
  Accept when `Δ_eff <= 0.0` without an RNG draw; otherwise accept when
  `acceptance_exponential(Δ_eff, use_fast_exp) >= next_f64()`. `scale = 0.0` yields `Δ_eff = 0.0` and accepts
  every non-blocked exchange with no draw; `scale = 1.0` is the ordinary MMC rule. The extension consumes no
  RNG; the engine's existing draw order is preserved (one `next_f64` only when `Δ_eff > 0`). Scale changes take
  effect for cycles after the hook call; it is not persisted in `.mcs` and is re-established by the extension
  after resume. KMC host returns `UNAVAILABLE`.
- `owns_completion(enabled)` (MMC only): while enabled, MMC suppresses normal `target_mcsp` completion and
  equilibrium break checks; cancellation, time/rate limits, numerical/model/extension errors still abort; the
  engine still computes/validates goals for context/state metadata. Not persisted in `.mcs`; extension re-declares
  on each invocation/resume. Calls in KMC return `UNAVAILABLE`; non-0/1 value returns `INVALID_ARGUMENT`.
- `request_completion()` (MMC only): requires ownership enabled; sets pending completion. The engine checks
  after each hook group and stops immediately (no additional cycles/boundary actions), finalizes, then writes
  the normal `Completed` terminal state/summary (`.mcs` `completed`, `solver.json` exit 0). If ownership is not
  enabled it returns `INVALID_ARGUMENT`; KMC returns `UNAVAILABLE`. 19D's MMCFE uses this instead of matching
  the job target and passes the additive extension-completion resume allowance described in the 19D design.
- `read_job`/`read_cycle_facts` supply the metadata/facts MMCFE needs (including `break_tolerance` = 0.0 when
  unset; MMCFE rejects nonzero with exit 17 during initialize; `shard_dir`/`job_prefix` for
  `<p>-mmcfe.db`; `temperature_k`; `seed_hash`; `model_signature`; `target_mcsp`). 19C only provides the
  contract and KMC host; 19D implements MMC host/engine callbacks and the MMCFE logic.

### 4.3 Exit 17, state saving, and `request_state_save`

- `KmcError` gains `Extension(ExtensionError)` mapping to exit 17. `.mcs` abort reason remains `"error"` (no new
  reason/schema); `solver.json` `formatVersion = 1`, `exitCode = 17`, `abortReason = "error"`, `error` from
  `ExtensionError::summary()` (no extension filesystem path; logs/stderr carry the full diagnostic), `state`
  from the recording sink. `sim.finished` under `--log-format json` uses existing fields (`exitCode: 17`,
  `state: "failed"`); no new event/field.
- On extension error, attempt one final state write when possible: `StateSnapshot` with `is_final = true`,
  `abort_reason = "error"`, current phase, current wall time/counters/time/energy/trackers, via existing
  `StateSink` (`<p>-prerun.mcs` or `<p>-run.mcs`). "When possible": skipped under `NoSaving`/`--no-state`; if
  the sink fails on this error save, log the failure and still exit 17 (extension error stays primary; normal
  non-extension sink failure remains 16). Initialize failure writes the starting phase's error snapshot with
  zero/restored counters.
- If finalize fails after a completed/limit/cancel/equilibrium run, the engine writes the final `"error"` state
  instead of the original terminal state and exits 17 (not both states). If finalize fails after a non-extension
  engine error, the primary error code/state remains and the finalize failure is logged.
- Human statistics: use existing `write_final_error`/`from_kmc_error` (the existing MMc/19D formatter builds on
  it) with `ERR_CODE=17` and live counters; stdout remains the human dump. Pre-engine load/ABI/path/config
  failures emit no statistics dump (as existing pre-engine failures), only logs/`solver.json`.
- `request_state_save` sets a host flag consumed at the next existing pre-run chunk/main block boundary. KMC
  main: after normal `writeOutCount` target writes, if set and saving enabled, perform one extra intermediate
  state write (`phase Main`, reason `"running"`, `is_final = false`) even when `writeOutCount == 0`, then clear.
  Pre-run: the existing per-chunk `"prerun"` checkpoint satisfies it (no duplicate) and clears. Multiple requests
  coalesce; `NoSaving` returns `UNAVAILABLE`/no write; during `finalize` saving enabled returns `OK` (terminal
  write satisfies). Requests during `initialize` are consumed at the first boundary; an extension error before
  that is covered by the final error write. The state sink is the only writer; extensions cannot name paths or
  write files through the host.

### 4.4 Determinism, allocation, and stream compatibility

- **No RNG exposure:** host callbacks never advance or return the solver RNG. KMC observer/state-save extensions
  have identical RNG trajectories to no extension. MMC acceptance scaling uses the engine's existing draw
  rule (§4.2): same seed/package/extension/config/schedule yields identical counters/energy/deltas/acceptance;
  `scale = 0` uses zero draws; no extension RNG.
- **No arbitrary mutation:** only sanctioned MMC scale/completion controls affect the trajectory; no direct
  lattice/counter/energy/time mutation and no `.msl`/`.msr` write. An observer-only KMC extension produces
  identical counters/trackers/histograms/RNG/summary as no extension (only logs and requested intermediate state
  files differ).
- **Allocation:** `extensions: None` skips all hook work; existing `run_cycle`/pre-run/main allocation proofs
  (`kmc_allocation.rs`) remain zero-allocation. Host tables/contexts are stack values; read callbacks allocate
  nothing; `log` may allocate in tracing; extension code may allocate externally; MMC scaling/completion flags
  are value fields (no allocation).
- **18C/19A/19B compatibility:** extension logs go through `tracing` to stderr/structured log streams, obey
  `--log-level`/`--log-format`, and never enter `<p>-stdout.log` except the normal dump; no new events/fields;
  `solver.json`/`.mcs` schemas unchanged; batch child exit 17 uses existing failure handling; runs never write
  `.msl`/`.msr`; package bytes unchanged.

## 5. Sample/reference extensions, header parity, and fixture build strategy

- **Fixtures** under `src/rust/crates/mocassin-extension/tests/fixtures/` (self-contained Rust cdylibs compiled
  by tests):
  - `sample_extension.rs`: independent local definitions of the v1 header structs; exports
    `mocassin_extension_entry`; supports `--cfg second_extension` to report name `"second"` (otherwise
    `"sample"`) so multi-extension order/config tests use two distinct names. Validates host ABI/size in
    initialize; logs lifecycle (initialize/cycle/block/finalize) and observations via `host->log`; calls
    `config`, `lattice_dimensions`, `environment_count`, `particle_at(0)`, `read_state`, `read_job`,
    `read_cycle_facts`; config-substring modes: normal observe, `fail_initialize`, `fail_before_cycle`,
    `fail_after_cycle`, `fail_before_block`, `fail_after_block`, `fail_finalize`, `panic_*` caught inside the
    wrapper returning non-zero, `request_save`, optional marker file for no-auto-load tests, and
    `mmc_callbacks` mode calling `set_acceptance_scale`/`owns_completion`/`request_completion` and logging
    their return codes (KMC expects `UNAVAILABLE`). Every exported hook wraps with
    `catch_unwind(AssertUnwindSafe(...))` and returns non-zero on caught panic.
  - `second_extension` is the same source compiled with `--cfg second_extension` (name `"second"`).
  - `incompatible_abi.rs`: same struct with `abi_version = 2`.
  - `missing_entry.rs`: exports only an unrelated symbol (symbol resolution failure).
  - `null_entry.rs`: exports `mocassin_extension_entry` returning `NULL`.
- **Build strategy:** no `cc` build dependency and no committed binary. Integration-test helper compiles the
  selected source once per test binary with `rustc` (`--edition=2024 --crate-type=cdylib -O`, optional
  `--cfg second_extension`), using `std::env::var_os("RUSTC")` or `rustc` on `PATH`, into
  `CARGO_TARGET_TMPDIR` (fallback `temp_dir()/mocassin-extension-fixtures-<pid>`), output name
  `<DLL_PREFIX><stem><DLL_SUFFIX>` from `std::env::consts`. On Unix the directory is `0700` and output file
  `0755` so the path policy accepts it; `/tmp` is never the immediate parent. Cached with `OnceLock`;
  compiler failure fails the test clearly. Works on Linux/macOS/Windows without a new crate. Manual sample build
  command (Linux; use `-o /tmp/libsample_extension.dylib` on macOS, `-o sample_extension.dll` on Windows):
  `rustc --edition=2024 --crate-type=cdylib -O src/rust/crates/mocassin-extension/tests/fixtures/sample_extension.rs -o /tmp/libsample_extension.so`;
  manual CLI example uses `--extension /tmp/libsample_extension.so --extension-config '{"sample":{"observe":true}}'`.
- **C header parity:** `tests/header_parity.rs` reads `include/mocassin_extension.h` via `include_str!` and
  mechanically verifies against Rust definitions/constants and layout: `#define` constant values, every
  struct's field order/names/types, `abi_version`/`size` first fields, the six hook fields/order and callback
  signatures, the host table field order and `MOCASSIN_HOST_V1_HAS_FIELD` macro presence, all `*_MIN_SIZE`
  expressions, and the `MOCASSIN_EXPORT`/entry declaration. It always runs without a C compiler. An optional
  check, run only when a C compiler (`CC`/`cc`/`clang`/`cl`) is found, compiles a generated
  `sizeof`/`offsetof` probe against the header and compares it with Rust `size_of`/`offset_of!`; absence of a
  compiler skips only that probe (never fails the gate). The sample fixture's independent structs exercise
  compatibility dynamically. The header carries `// SPDX-License-Identifier: MIT` and
  `tools/license-headers.json` adds `src/rust/**/*.h`.
- The published ABI reference `docs/reference/extension-abi.md` will reproduce the header, six-hook lifecycle,
  host callbacks, KMC observe-only vs MMC sanctioned controls, unified CLI/config contract, trust warning, and
  minimal C/Rust walkthrough.

## 6. Tests and focused verification

Every new guard has a test that fails if the guard is removed. Named tests are the acceptance surface; planned
paths are named.

### 6.1 `mocassin-extension` unit and header tests

- `tests/header_parity.rs`:
  - `header_parity_matches_v1_structs_constants_hooks_and_macros` (always reads/parses header vs Rust;
    catches header-only typos);
  - `header_parity_compiled_layout_matches_rust_when_a_c_compiler_is_available` (optional probe; explicit skip).
- `src/.../{abi,config,path_policy,runner,host}.rs` unit tests (`--lib`):
  - `abi_layout_matches_v1_offsets_and_pointer_width`: offsets/order/size for all five ABI structs; `abi_version`
    first in descriptor; `size` first in sized structs; `Option<fn>` pointer layout; outcome/phase/kind
    constants.
  - `abi_version_major_is_checked_before_other_fields`: `abi_version` 0/2/`u32::MAX` reject before field reads;
    valid 1 accepts; null descriptor; required `initialize`/name/version null reject; optional `before_cycle`/
    `after_cycle`/`before_block`/`after_block`/`finalize` null accepted; invalid/oversized/non-UTF-8 name/
    version reject.
  - `host_table_size_and_required_callbacks_are_guarded`: full v1 table non-null, truncated size fails
    `host_has_field` for appended fields, null callback detected.
  - `config_validation_enforces_name_map_bounds_and_precedence`: map top-level object, values objects, 256 KiB
    cap, malformed/non-object/oversized reject, unknown key reject, per-name CLI > package exact bytes >
    `{}` default, no-key fallthrough, package exact bytes/number-token preservation, package invalid/oversized
    reject, duplicate-key parser behavior; config-source selection helper over selected names + map + package
    entries.
  - `path_policy_rejects_each_guard` (Unix cfg for mode/symlink + cross-platform traversal/suffix/regular):
    safe accepted; `..`/empty/missing/directory/fifo reject; `.txt`/`.so.1` reject; final symlink reject;
    `0666` file reject; `0777` immediate parent reject; safe subdir under world-writable ancestor allowed;
    non-UTF-8 path reject; Windows suffix case-insensitive unit check and DACL rule compile-checked.
  - `builtin_selector_parsing_rules`: `builtin:<name>` parsing, malformed/empty, path not starting builtin,
    registry lookup with a fake registry, duplicate selection/names/paths rejection.
  - `duplicate_paths_and_names_are_rejected`.
  - `built_in_runner_lifecycle_order_and_hooks`: all six hooks order (initialize; before/after cycle with facts;
    before/after block; finalize reverse); optional defaults; error stops remaining; finalize cleanup; panic
    caught; config binding; duplicate name reject; `after_cycle` facts identity; block hook ordering.
  - `host_trampoline_panics_never_unwind_and_callback_codes`: fake `ExtensionHostView` panics in log/state/read
    job/read facts/save/scale/own/request; callbacks return statuses without unwinding (log swallowed);
    null/out-of-range/size errors; `set_acceptance_scale` rejects negative/NaN/Inf/keeps previous; KMC fake
    returns `UNAVAILABLE` for scale/owns/request; MMC fake `owns_completion` bool/`request_completion` requires
    ownership; `read_job` non-UTF-8 shard -> `UNAVAILABLE`; `request_state_save` unavailable under NoSaving.
  - `errors_separate_full_diagnostic_from_sanitized_summary`: `diagnostic()` contains path; `summary()` omits/
    redacts path for solver.json.

### 6.2 Native loader integration (`tests/native_extension.rs`)

Fixture helper builds sample/second/incompatible/missing/null. Tests:
- `sample_and_second_versions_load_log_observe_and_lifecycle`: `load_native` returns name/version/ABI; fake MMC
  host records config, logs, metadata (`read_job`), facts, particles, state; six hooks called; sample MMC
  callbacks see fake scale/ownership accepted (host fake), KMC-like fake returns unavailable.
- `incompatible_abi_rejected_before_hooks` (`incompatible_abi`).
- `missing_entry_and_null_entry_rejected` (`missing_entry`, `null_entry`).
- `native_hook_failures_and_caught_panics_map_to_extension_error`: config modes for initialize/before_cycle/
  after_cycle/before_block/after_block/finalize failure and caught panic -> error with hook/extension context;
  no process panic; finalize cleanup rules. Rust panic containment exercised; C++ exception containment is the
  documented extension-side catch obligation (no C++ compiler/build dependency added).
- `native_state_save_and_config_callback_contract`: config/state-save flag visible to host view.

### 6.3 Solver KMC integration (`tests/kmc_extensions.rs`)

Built-in test extensions + existing fast fixtures + recording `StateSink`/`ProgressSink`:
- `hook_order_counts_and_host_observation_across_prerun_and_main`: initialize once; before/after cycle count =
  cycles in both phases; `after_cycle` facts outcome codes and `has_delta_energy = 0` for KMC, cumulative
  cycles/mcs/energy; `read_job` metadata (job id/kind KMC/model_signature/temperature/break_tolerance/
  target_mcsp/seed_hash/shard_dir/job_prefix) matches CLI/solver inputs; `read_cycle_facts` matches facts;
  `read_state` phase/goal/cycles/mcs/time/energy; lattice dims/particle; config bytes; out-of-range particle
  returns None; two-extension order (init/before/after/before_block/after_block A,B; finalize B,A).
- `block_hooks_bracket_boundary_actions_without_terminal_after_block`: recording sink/progress sequence shows
  `before_block` before checkpoint/target writes and progress/abort checks, `after_block` after continuing
  checks, absent for the terminal boundary; counts across pre-run/main blocks; `before_block` failure aborts
  before boundary actions; `after_block` failure after boundary actions.
- `observer_extension_leaves_trajectory_identical`: same seed with `extensions: None` vs observe-only built-in;
  identical counters/trackers/histograms/RNG/summary; no extra state writes.
- `before_cycle_error_aborts_before_the_cycle_and_saves_error_state`: zero-cycle/no-RNG; final error snapshot;
  finalize before write; exit 17.
- `after_cycle_error_aborts_after_commit_and_saves_error_state`: committed cycle in final error snapshot; no
  further hooks; finalize ordering; exit 17.
- `initialize_failure_finalizes_previous_extensions_and_skips_hooks`.
- `panic_in_builtin_initialize_or_any_hook_is_contained_as_exit_17`: initialize/cycle/block/finalize panics;
  caught; error state; active finalize; not 13.
- `finalize_failure_overrides_success_limit_and_cancel_to_exit_17`: final error state instead of terminal; exit
  17.
- `finalize_runs_on_completion_cancel_and_limit_before_final_state`.
- `non_extension_error_finalizes_best_effort_and_preserves_primary_code`: data/sink error after init finalizes
  before error state, logs finalize failure, keeps 12/13/16.
- `extension_error_with_no_saving_skips_state_but_returns_17`.
- `state_save_request_is_deferred_coalesced_and_ignored_when_no_saving`: extra `"running"` write at block
  boundary, pre-run checkpoint satisfies, coalesces, NoSaving unavailable/no write.
- `error_state_write_failure_keeps_exit_17`.
- `resumed_kmc_run_initializes_and_finalizes_once`.
- `kmc_mmc_only_callbacks_return_unavailable`: built-in calls set_acceptance_scale/owns_completion/
  request_completion in KMC hooks and records `UNAVAILABLE`; trajectory unchanged.
- Existing `kmc_allocation.rs` unchanged and must remain zero-allocation; `kmc/error.rs` unit test maps
  `KmcError::Extension` to 17.

### 6.4 CLI process tests (`tests/extensions.rs`) and updates

Fixture helper builds fixtures; `support` tuned packages; `mocassin-state` dev-dependency.
- `sample_extension_loads_logs_observes_with_name_keyed_config`: tuned run with sample + `--extension-config
  '{"sample":{"observe":true}}'`; exit 0; stderr log has load/lifecycle/observation/metadata; stdout normal
  dump; state/solver.json exist; counters/RNG/state identical to no-extension baseline; `.msl` unchanged; no
  `.msr`; solver.json/state contain no extension path or config.
- `second_extension_selects_distinct_name_and_order`: two native selectors `sample`/`second` in argv order,
  config map with both keys; load/lifecycle logs order; finalize reverse.
- `builtin_selector_syntax_and_unknown_builtin_exit_10_before_shard`: `builtin:`/`builtin:missing` exit 10 and no
  shard; path literal `builtin:` not treated as path; unit test with fake registry accepts a registered name;
  19C does not pin `mmcfe` rejection (19D registers it).
- `incompatible_abi_missing_symbol_and_null_entry_exit_17`: each fixture run exits 17; solver.json exit 17/
  abortReason error with **sanitized error (no temp/extension path)**; logs contain full path; no `.mcs`; `17`
  reachable.
- `config_map_shape_bounds_unknown_keys_and_non_object_values_exit_10_before_shard`: malformed JSON, `[]`,
  `"x"`, `{"sample":[]}`, empty/invalid, >256 KiB, config without `--extension`, config + `--no-extensions`,
  unknown key `{"other":{}}`, map key valid but extension not selected; exit 10; shard absent. Empty `{}` with
  selected extension allowed and falls back to package/default.
- `config_per_name_precedence_cli_then_package_then_defaults`: package entry for `sample` marker config; (a)
  CLI map key `sample` overrides (source cli); (b) CLI map present without `sample` key falls back to package
  (source job); (c) no package entry/CLI -> `{}` default; (d) package matched invalid/oversized config exits 17
  after shard/no state; (e) unmatched package entry inert.
- `extension_path_policy_guards_exit_17`: traversal (even existing target), missing, directory named `.so`,
  wrong suffix `.txt`/`.so.1`, final symlink (Unix), `0666` file (Unix), `0777` immediate parent (Unix), duplicate
  path, wrong non-UTF-8 path (Unix) -> exit 17; diagnostic log names path; solver.json error is sanitized
  (marker path absent); no state; safe `0755` file/dir succeeds. Duplicate name (sample/second same name or
  builtin+native collision) exit 17.
- `no_extension_and_no_extensions_never_auto_load_or_scan`: package with selected-extension config marker plus
  fixture library next to package/cwd; run without `--extension` and with `--no-extensions` exit 0, no marker/
  logs/hooks; explicit `--extension` creates marker; proves pure run/never auto-load.
- `extension_error_saves_state_when_possible_and_writes_exit_17`: sample `fail_before_cycle` on no-prerun
  package -> exit 17; `0001-run.mcs` exists abort reason `"error"` with committed counters; solver.json exit 17/
  abortReason error/**sanitized error**; logs full; stdout final error dump `ERR_CODE=17`; `--log-format json`
  `sim.finished` exit 17/state failed. With `--no-state` exit 17 with no `.mcs`/null state. `fail_finalize` after
  completed run writes error state/exit 17. Also block-hook failure modes.
- `host_metadata_and_mmc_callbacks_in_kmc`: sample fixture logs job metadata (job id, kind kmc, model signature,
  seed hash, shard dir/prefix, temperature, target, break tolerance) matching run; `mmc_callbacks` mode logs
  `UNAVAILABLE`; KMC run unchanged.
- `extension_error_summary_redacts_paths_while_logs_name_them`: explicit test across path/load/ABI/config errors:
  solver.json text does not contain temp/extension path marker; stderr log does; successful run solver.json/
  state contain no path/config.
- `extension_flags_rejected_in_write_free_modes_batch_hpc`: `--dry-run`/`--validate-only` with path or
  `builtin:` extension/config exit 10; `batch --extension`/`builtin:`/`--extension-config` exit 10 before root;
  `batch --no-extensions` accepted/forwarded (existing unit test); `mpi-run.py` extension flags exit 2 and
  `--no-extensions` allowed (existing Python test kept); `slurm`/`pbs` no extension options.
- Existing `tests/cli.rs`, `tests/exit_codes.rs`, `tests/run.rs`, `tests/batch.rs` updated: 19A run
  `--extension x.so` expectation moves to 17 with shard/solver.json/sanitized error; dry-run/batch stay 10;
  `exit_codes.rs` exit-17 reachable; MMC run remains 10 in 19C (19D changes).
- `tests/support/mod.rs` adds fixture/permutation helper if needed (package extensions/CLI config remain test
  setup).

### 6.5 Focused commands

```sh
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-extension --lib
cargo test --manifest-path src/rust/Cargo.toml -p mocassin-extension --test header_parity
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

Fixture build commands (Linux shown; platform suffixes as in §5):
`rustc --edition=2024 --crate-type=cdylib -O src/rust/crates/mocassin-extension/tests/fixtures/sample_extension.rs -o /tmp/libsample_extension.so`;
`rustc --edition=2024 --crate-type=cdylib -O --cfg second_extension src/rust/crates/mocassin-extension/tests/fixtures/sample_extension.rs -o /tmp/libsecond_extension.so`;
`incompatible_abi.rs` similarly. `cargo deny check --manifest-path src/rust/Cargo.toml` must pass at the final
freeze because manifests/lock edges change; no new external crate/version is introduced.

## 7. Non-goals, risks, and owners

| Risk / non-goal | Mitigation / owner |
| --- | --- |
| **19C/19D interface mismatch** (hooks, metadata, MMC facts, scale, completion, CLI/config) | Unified v1 frozen here (six hooks, all host callbacks/metadata/facts/scale/completion, builtin selector + name-keyed map); 19C lands first; 19D does not edit `mocassin-extension`; ADR 0021 records engine-affecting v1; owner: lead/builder (19C+19D). |
| **Engine-affecting extensions / trajectory perturbation / trust** | Explicit split: KMC observe-only, MMC sanctioned acceptance scale/completion only; no RNG/direct mutation; deterministic for fixed seed/config/schedule; full-trust in-process boundary in ADR 0014/0021; explicit opt-in, path policy, `--no-extensions`, future sandbox; owner: human owner / extension owner. |
| **FFI UB / ABI drift** (layout, null/bad pointer, unwinding, C++ exception) | `#[repr(C)]` + canonical header + always-on header-parity parser test + optional compiler probe + fixture; `abi_version` checked first; required/nullable checks; host-table `size` append + macros; no-unwind wrappers both sides; C++ catch rule; owner: extension ABI owner. |
| **Header parity claim unverified** | Named `header_parity` tests read/parse the actual C header against Rust constants/fields/hooks/macros and optionally compile a `sizeof`/`offsetof` probe when a compiler exists; sample fixture independent structs; owner: extension owner. |
| **Windows ACL rule** (caller-token `AccessCheck` wrong) | Rule specifies DACL/ACE trustee inspection for Everyone/Users write rights (no `AccessCheck` on caller), null-DACL/fail-closed, compile-only Linux-gate assumption consistent with 19A/19B; runtime proof via optional owner `platform-ci`; owner: extension owner. |
| **Unload warning dependency** | `tracing.workspace = true` added to `mocassin-extension` (existing workspace edge, no new external crate); Drop warnings use tracing; no separate warning channel; owner: extension owner. |
| **Summary path leak** | `ExtensionError` separates full `diagnostic()` (logs/stderr) from `summary()` (solver.json.error path omitted/redacted); tests pin absence in solver.json/presence in logs; owner: CLI/extension owner. |
| **Panics/leaks** | Host catches extension calls/host callback panics; built-ins caught; RAII close once; finalize best effort; extension internal leaks bounded to process; owner: solver/extension owner. |
| **Platform loading differences** | Isolated platform/path-policy modules; Unix/dlopen tested; Windows LoadLibraryExW/ACL compile-checked assumed; `platform-ci` owner choice; owner: extension owner. |
| **TOCTOU/path policy limits** | No `..`, final symlink, regular file, suffix, world-writable file/immediate parent; canonicalize then load; local-attacker swap residual documented; owner: extension owner. |
| **Config ambiguity/bounds** | One name-keyed map, 256 KiB doc cap, per-name CLI > package > `{}`, unknown-key 10, object values, parse-before-shard; package exact bytes, CLI compact reserialization; config not persisted; owner: CLI/extension owner. |
| **Error sequencing/classification 10 vs 17** | §3.1/§3.2 table; structural CLI/config/unknown-key/unknown-builtin 10 before shard; path/load/ABI/duplicates/package-config/engine errors 17 after shard with solver.json/logs/no state or final error state; tests pin both; owner: CLI owner. |
| **Determinism/scientific drift** | No RNG callbacks; KMC observer identical test; MMC scaled-delta formula/no-draw rule; fixed seed/config/schedule deterministic; 19D owns MMCFE correctness; owner: solver/19D owner. |
| **State save on extension error** | One final `"error"` snapshot when possible; sink failure preserves 17; NoSaving skips; finalize failure writes error state; owner: solver owner. |
| **Hook performance per cycle/block** | Hooks only when session present; no-extension allocation proofs unchanged; extension/FFI cost opt-in; owner: solver owner. |
| **Dependency-policy change** | Only existing workspace edges (`libc` Unix, `serde_json`, `tracing`, path `mocassin-extension`); no new external crate/version; cargo deny at freeze; owner: builder. |
| **Scope creep into 19D/28/31** | Deferred list explicit; 19C implements ABI/loader/KMC/CLI selector/config/registry only; no MMCFE/MMC/DB/MMC CLI/GUI/package/schema; owner: lead/builder. |

## 8. Normative and published pages this change updates

- `dev/docs/specifications/spec-19-solver-cli-hpc-and-extensions.md`: §1 status/option rows (extension
  execution 19C; unified selectors/config; dry-run/validate-only/batch rejection; batch/HPC interaction), §3
  exit 17 active, §5 HPC allow-list unchanged, §6 exact ABI v1 header/six hooks/host table/descriptor/version/
  config/loading/path policy/hook lifecycle/block hooks/MMC controls/panic/exit 17/state save/sample,
  §7 extension logs/sanitized summary, acceptance/test strategy, dependencies (existing workspace edges; no new
  external crate), risks.
- `dev/docs/specifications/data-contracts.md`: §5.2 options/status (name-keyed `--extension-config` map, 256 KiB
  cap, selector syntax, exit 10/17 split, no schema change), §5.3 `solver.json` unchanged/no path/sanitized
  error, §5.5 no new events/fields; §2.4 `JOB018` bounds remain the authored project bound. No format bump or
  manifest/schema regeneration.
- `dev/docs/specifications/architecture.md`: §4 crate graph/rules (solver+CLI consume `mocassin-extension`;
  extension edges), §5.2 RNG sentence (no host RNG; future per-extension fork only by append/ADR), §7.3 exit 17
  active, §7.5 security/threat model (path policy, panic, `--no-extensions`, engine-affecting v1 trust).
- `dev/docs/specifications/quality-strategy.md`: CLI/security coverage lists extension ABI/config/header/path/
  panic/exit 17 guards; fuzzing extension configs remains a spec-29 note if needed.
- `dev/docs/specifications/README.md`, `README.md`, `AGENTS.md`: current-state paragraphs mark 19C implemented;
  19D remains next.
- New `dev/docs/adr/0021-engine-affecting-extension-hooks.md` and `dev/docs/adr/README.md` row: records v1
  six-hook descriptor, engine-affecting MMC callbacks (scale/completion), KMC observe-only vs MMC sanctioned
  controls, builtin selector/name-keyed config, and land-order/ownership; ADR 0014 remains the base record.
- `dev/docs/development/solver-architecture.md`: crate graph/dependency rules, extension trait/host/session/
  hooks, CLI selector/config/registry, determinism/RNG/MMC-control contract, exit 17 not reserved.
- `docs/reference/cli.md`: unified `mocassin-sim` extension options (selector path/`builtin:`, repeatable/order,
  name-keyed json map/cap/unknown key, precedence, conflict/pure run, batch/HPC/dry-run/validate-only), exit 17
  row, sanitized `solver.json.error` note, links to ABI reference.
- New `docs/reference/extension-abi.md` plus `docs/reference/index.md` link: header, six hooks, host callbacks/
  metadata/facts/state/scale/completion, required/optional/version/size rules, lifetimes/thread/unwind/config,
  KMC observe-only vs MMC controls, loader/path/security policy, unified CLI/config, sample fixtures, trust
  warning, platform notes.
- `tools/license-headers.json` (`src/rust/**/*.h` rule), `tools/hpc/README.md` wording if needed (behavior
  unchanged); implementation updates affected Rust doc comments/tests in the same change. Design note remains
  deleted before merge; no committed review record.
