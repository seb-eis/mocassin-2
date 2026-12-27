# Extension ABI v1

`mocassin-sim` supports optional native shared-library extensions and built-in extensions through one versioned
C/Rust seam. Extensions run **in-process** and are full-trust native code: loading an extension gives it the same
operating-system access as the solver process. Only load extensions you trust, and use `--no-extensions` for a
guaranteed pure run. The canonical C header is the `include/mocassin_extension.h` file in the
`mocassin-extension` Rust crate; the Rust `#[repr(C)]` definitions mirror it exactly.

## Loading and selection

```text
mocassin-sim --db <package.msl> --job <id> (--io <shard-dir> | --io-root <jobs-root>)
             [--extension <path|builtin:name>]...
             [--extension-config <json>]
             [--no-extensions]
```

- `--extension` is repeatable and processed in command-line order. A selector is either a filesystem path
  (native library) or `builtin:<name>` (a solver built-in). The production registry contains `mmcfe` (the 19D
  built-in MMCFE extension). `builtin:` names are 1..=64 UTF-8 bytes; malformed or unknown built-ins are exit 10
  before the shard is created. Native path-policy/load/ABI failures are exit 17 after shard/log setup (with
  `solver.json` and logs, no `.mcs`).
- `--no-extensions` conflicts with `--extension`/`--extension-config` (exit 10) and guarantees a pure run: no
  library or built-in is loaded, no hook runs, and package `extensions[]` entries are ignored. Package entries
  never auto-load anything.
- `--dry-run`, `--validate-only`, and `batch` reject extension selection/config with exit 10. `batch` accepts and
  forwards `--no-extensions` to each child. HPC `mpi-run.py` preserves its allow-list (`--no-extensions` accepted;
  `--extension`/`--extension-config` rejected with exit 2).
- `--extension-config <json>` is one JSON object mapping extension names to JSON objects, total 2..=262,144 bytes
  (256 KiB). Malformed/non-object/oversized input, non-object values, and keys not matching an explicitly selected
  extension are exit 10 before the shard. Per-name precedence is: CLI map key > package job
  `extensions[id == name].config_json` > `{}` defaults. Package config must be a JSON object of at most 262,144
  bytes (the normal build-side `JOB018` bound is tighter); an invalid/oversized matched entry is exit 17 before
  `initialize`.
- **Native path policy:** UTF-8 path, no `..`, regular file, final component not a symlink (Windows reparse-point
  files rejected; ancestor symlinks resolved), platform suffix (`.so`, `.dylib`, `.dll`), and neither the file nor
  its immediate parent world-writable on Unix (`0o002`; `/tmp` directly is rejected). On Windows the DACL ACEs are
  inspected for `Everyone`/`Builtin Users` write rights; that path is compile-only/assumed on Linux gates unless a
  platform CI run is provided. Canonicalize then load with `dlopen` (`RTLD_NOW | RTLD_LOCAL`) or
  `LoadLibraryExW`; the handle is unloaded once after finalize.

## C ABI v1

```c
#define MOCASSIN_EXTENSION_ABI_VERSION 1u

typedef struct MocassinSimulationStateV1 {
    uint32_t size;
    uint32_t phase;              /* 0 pre-run, 1 main KMC, 2 MMC */
    uint64_t cycles;
    uint64_t mcs;
    uint64_t goal;
    double simulated_time_s;
    double lattice_energy_ev;
} MocassinSimulationStateV1;

typedef struct MocassinCycleFactsV1 {
    uint32_t size;
    uint32_t kind;               /* 0 KMC, 1 MMC */
    uint32_t outcome;            /* UNKNOWN=0, ACCEPTED=1, REJECTED=2, SKIPPED=3,
                                    SITE_BLOCKED=4, START_UNSTABLE=5, END_UNSTABLE=6 */
    uint32_t has_delta_energy;   /* 1 => delta_energy_ev is evaluated */
    uint64_t cycles;
    uint64_t mcs;
    double delta_energy_ev;      /* MMC exchange energy S2-S0 converted to eV */
    double lattice_energy_ev;
} MocassinCycleFactsV1;

typedef struct MocassinJobInfoV1 {
    uint32_t size;
    uint32_t kind;               /* 0 KMC, 1 MMC */
    uint32_t job_id;
    uint32_t reserved;           /* 0 */
    uint64_t target_mcsp;
    double temperature_k;
    double break_tolerance;      /* 0.0 when unset/zero */
    const char* model_signature;
    const char* seed_hash;
    const char* shard_dir;
    const char* job_prefix;
} MocassinJobInfoV1;

typedef struct MocassinExtensionV1 {
    uint32_t abi_version;        /* must be 1; first member */
    const char* name;            /* 1..=64 UTF-8 bytes */
    const char* version;         /* 1..=64 UTF-8 bytes */
    int32_t (*initialize)(MocassinExtensionHostV1* host, const uint8_t* config, size_t config_len);
    int32_t (*before_cycle)(MocassinExtensionHostV1* host);
    int32_t (*after_cycle)(MocassinExtensionHostV1* host, const MocassinCycleFactsV1* facts);
    int32_t (*before_block)(MocassinExtensionHostV1* host);
    int32_t (*after_block)(MocassinExtensionHostV1* host);
    int32_t (*finalize)(MocassinExtensionHostV1* host);
} MocassinExtensionV1;

#if defined(_WIN32)
#define MOCASSIN_EXPORT __declspec(dllexport)
#else
#define MOCASSIN_EXPORT __attribute__((visibility("default")))
#endif

MOCASSIN_EXPORT const MocassinExtensionV1* mocassin_extension_entry(void);
```

`mocassin_extension_entry` is the only symbol resolved. `abi_version` is read first and must equal 1; unknown
majors are rejected with exit 17 before any other descriptor field is used. `name`, `version`, and `initialize`
are required non-null; the other hooks may be null (no-op). Hooks run synchronously on the solver thread; an
extension that spawns threads must join them before returning. All strings are UTF-8, NUL-terminated, and valid
only for the call. The `initialize` parameter buffer (`config`, `config_len`) is host-owned and valid only for
that call; later hooks read their rule's effective config through the host `config` callback, whose returned
bytes are borrowed for the current hook/call only. No Rust panic or C++ exception may cross the ABI: Rust
extensions catch panics inside every exported function and return non-zero;
C++ extensions catch exceptions. The host also catches panics at every call boundary and callback trampoline.
Any non-zero hook return aborts the job with exit 17.

### Host callback table

```c
typedef struct MocassinExtensionHostV1 {
    uint32_t size;               /* sizeof(MocassinExtensionHostV1) */
    uint32_t abi_version;        /* 1 */
    void* user_data;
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
```

All v1 fields within `size` are required non-null. Future hosts append fields and increase `size` while keeping
`abi_version = 1`; extensions check `MOCASSIN_HOST_V1_HAS_FIELD(host, field)` before reading appended fields.
`read_state`, `read_job`, and `read_cycle_facts` take an output struct with `size` initialized to the caller's
struct size (at least the v1 minimum); host writes the v1 fields and sets `out->size = min(input size, host struct
size)`. Strings from `read_job` and `log` messages are borrowed for the call/hook and must be copied to retain.

Callbacks return `0` success, `1` invalid argument, `2` unavailable. `log` accepts levels 0–4 (error, warn, info,
debug, trace), copies at most 4096 bytes, and logs through `tracing` with `extension`, `job_id`, `kind`, and
`model_signature` fields plus the message; additional structured fields are encoded in the message. `config`
returns the extension's effective config bytes borrowed for the current hook/call only. `environment_count`,
`particle_count`, `lattice_dimensions`
(`[a,b,c,positions_per_cell]`, row-major environment index), and `particle_at` read the live lattice/context.
`read_state` returns phase, cumulative cycles/MCS, phase goal, simulated time, and lattice energy in eV.
`read_job` returns the metadata above (the CLI requires a UTF-8 shard directory when extensions are selected).
`read_cycle_facts` and `after_cycle` return the current/latest cycle outcome and, for MMC, `delta_energy_ev` in eV
(`Δ_kt * k_B T_job`); KMC reports `has_delta_energy = 0`. Before the first cycle, outcome is `UNKNOWN` and the
counters/energy are the current (fresh or restored) values.

`request_state_save` sets a deferred save request (returning `2` under `--no-state`/`NoSaving`); the engine writes
an intermediate state at the next block/chunk boundary, coalescing requests (the pre-run checkpoint already covers
a pre-run boundary). `set_acceptance_scale`, `owns_completion`, and `request_completion` are MMC-only and return
`UNAVAILABLE` in KMC. In MMC the acceptance scale is finite and non-negative (default 1.0); the acceptance test
uses `Δ_eff = scale * Δ_kt` in `kT_job`, accepting `Δ_eff <= 0` without a draw and otherwise
`exp(-Δ_eff) >= U`; `scale = 0` accepts every non-blocked exchange with no RNG draw. `owns_completion(1)` suppresses
the normal MMC target/equilibrium completion checks; `request_completion()` requires ownership and stops the run
after the current hook group, finalizes, and completes normally (exit 0). Neither value is persisted in `.mcs`; an
extension re-establishes them on resume.

### Hook and failure order

1. Entry/already-completed checks (exit 18: no initialize/finalize/state write).
2. `initialize` once after context/engine construction (and immediate KMC pre-run reset) before the first cycle.
   For MMC with an active extension session, `initialize`/ownership runs before the entry target/equilibrium
   checks; an extension that declares `owns_completion(true)` suppresses those checks and continues with the
   schedule (including on a resumed `Run` state with `mcs >= target_mcs`).
3. Each cycle: `before_cycle` -> cycle -> `after_cycle(host, facts)`. A `before_cycle` failure skips the cycle; an
   `after_cycle` failure keeps the committed cycle and aborts immediately.
4. Block boundary after cycles: `before_block` before checkpoint/target writes, progress/statistics, and
   abort/cancellation checks; `after_block` after non-terminal checks when the run continues. Terminal boundaries
   skip `after_block`.
5. Normal terminal summaries (completed, equilibrium, limit, cancelled) finalize all initialized extensions in
   reverse order before the terminal state write. On an extension error, finalize active entries best-effort, then
   write one final `.mcs` with abort reason `"error"` when saving is possible (sink failure preserves exit 17).
   `finalize` failure upgrades a normal run to exit 17 with an `"error"` state. An extension failure during
   `initialize` (including invalid config/break tolerance) writes the starting-phase error `.mcs` with
   zero/restored counters when saving is possible. The built-in `mmcfe` (19D) performs its semantic
   config/job-kind/break-tolerance preflight before context/engine construction and before any database or state
   write, so those failures create neither database nor `.mcs`; after context/engine construction the run
   database is created/opened, and initialize/hook/finalize failures mark it failed and write one `"error"`
   `.mcs` when saving is possible (or commit failed status directly for `--no-state`/`NoSaving`). A second signal
   exits 15 immediately without finalize/state guarantee.

`solver.json` keeps its schema (`exitCode = 17`, `abortReason = "error"`); its `error` field is path-redacted,
while structured logs and stderr diagnostics include the full path. Extension logs are `tracing` records (not
`events-v1` events), honor `--log-level`/`--log-format`, and never mix into the human `<STATISTICS_DUMP>` on
stdout/`<stdout>.log`.

## Rust `Extension` trait and session

Built-ins and tests implement the object-safe Rust trait (`mocassin_extension::Extension`):
`name`, `version`, `initialize(&mut self, host, config)`, `before_cycle`, `after_cycle(&mut self, host, facts)`,
`before_block`, `after_block`, and `finalize` (default no-ops except required `initialize`). The CLI builds an
ordered `ExtensionRunner` (built-in or native entries with validated config), wraps it with
`ExtensionJobMetadata` in an `ExtensionSession`, and passes `Option<&mut ExtensionSession>` to the solver engine.
The CLI built-in registry (`BuiltinProvider`, CLI-internal) has `resolve(name)`, `create(name, metadata)`, and an
optional `wrap_state_sink(inner)` hook so it can capture and share CLI runtime state between a built-in and the
state-sink wrapper; 19D registers `mmcfe` (and its MMC checkpoint wrapper uses the shared MMCFE runtime) without
changing the ABI crate. The trait/runner/host mirror the C ABI and share config, ordering,
panic-contained error mapping, and lifecycle rules.

## Reference example

The reference fixture is `src/rust/crates/mocassin-extension/tests/fixtures/sample_extension.rs` (compiled by
tests with `rustc` as a cdylib; `--cfg second_extension` compiles a second, distinctly named fixture
`second_extension`). To try it manually, build into a local non-world-writable directory such as a private
subdirectory of `target/` (not `/tmp` directly):

```sh
mkdir -p target/extension-fixtures && chmod 700 target/extension-fixtures
rustc --edition=2024 --crate-type=cdylib -O \
  src/rust/crates/mocassin-extension/tests/fixtures/sample_extension.rs \
  -o target/extension-fixtures/libsample_extension.so
mocassin-sim --db ceria.msl --job 1 --io run1 \
  --extension target/extension-fixtures/libsample_extension.so \
  --extension-config '{"sample":{"verbose":true}}'
```

(Use `libsample_extension.dylib` on macOS and `sample_extension.dll` on Windows.) The sample logs host metadata,
observations, cycle/block hooks, and finalize; config modes select failure/panic/save/marker behavior for tests.
