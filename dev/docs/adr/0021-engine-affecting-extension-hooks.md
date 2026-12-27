# ADR 0021 — Engine-Affecting Extension Hooks and Completion Ownership

- **Status:** Accepted
- **Date:** 2026-12-27
- **Deciders:** Project owner

## Context

ADR 0014 records the extension ABI, the in-process trust boundary, and the rule that extensions are loaded only
when explicitly requested. It does not enumerate the v1 hooks or host callbacks. Spec 19 slice 19D requires
built-in MMCFE to control an MMC acceptance scale and to finish a run when its annealing schedule completes,
and it performs both through the same extension seam as native extensions. Extensions therefore cannot all be
observe-only: v1 must distinguish read-only observation from sanctioned engine-affecting controls, and 19C
must freeze the complete hook/callback set before 19D implements MMCFE.

## Decision

- **ABI v1 is fixed now with six hooks:** `initialize`, `before_cycle`, `after_cycle(host, facts)`,
  `before_block`, `after_block`, and `finalize`. `initialize` is required; the others may be null/no-op.
  Descriptor layout changes or new hooks are a future major ABI. The host callback table remains append-only via
  its leading `size` field and `abi_version = 1`.
- **Host callbacks in v1:** `log`, `config`, `environment_count`, `particle_count`, `lattice_dimensions`,
  `particle_at`, `read_state`, `read_job`, `read_cycle_facts`, `request_state_save`, `set_acceptance_scale`,
  `owns_completion`, and `request_completion`. `read_job` supplies immutable job metadata (job id, kind, model
  signature, temperature, break tolerance, target MCSP, seed hash, shard directory, job prefix); cycle facts
  carry outcome, evaluated delta in eV, cumulative cycles/MCS, and lattice energy. The `initialize` config
  parameter is borrowed only for that call; the `config` callback returns effective config bytes borrowed for
  the current hook/call only.
- **Two classes of extension behavior.**
  - **Observation:** read-only snapshots, logging, and deferred state-save requests. A KMC extension is
    observation-only (the KMC host returns `UNAVAILABLE` for all three MMC controls), so an observer/state-save
    extension leaves the trajectory identical to no extension.
  - **Sanctioned engine-affecting MMC controls:** `set_acceptance_scale` (finite non-negative; default 1.0;
    `0.0` accepts every non-blocked exchange without an RNG draw), `owns_completion` (suppresses normal
    target/equilibrium completion while enabled), and `request_completion` (requires ownership; stops at the
    next hook check and finishes `Completed`). These are trusted extension requests, not host-initiated
    perturbations, and are unavailable in KMC. No extension receives solver RNG access or direct state
    mutation.
- **Host-owned writes are a contract, not a sandbox:** the host exposes no write API for package/state/summary
  files, and extensions are full-trust in-process code that must not write `.msl`/`.msr`, other jobs, or
  arbitrary simulation fields; state is written only through the host's deferred request and engine error path
  (ADR 0014). An extension may call a finite non-negative MMC scale setter and completion controls through the
  host view.
- **Failure semantics:** any extension non-zero return, panic caught at the host boundary, or invalid host
  operation propagated as a hook failure aborts the job with exit 17 and attempts one final `"error"` state
  write when saving is possible. Extension panics never settle as exit 13.
- **Unified CLI/config:** `--extension <path|builtin:<name>>` is repeatable and argv-ordered; 19C registers no
  production built-ins and 19D registers `mmcfe`; `--extension-config` is a name-keyed map of JSON objects with
  a 256 KiB cap, unknown-key/malformed/non-object/oversize exit 10, and per-name precedence
  CLI > package `extensions[id]` > defaults; `--no-extensions` conflicts and guarantees a pure run.
- **Land order/ownership:** 19C lands first and owns the complete `mocassin-extension` ABI/header/types, Rust
  trait/host/session/runner, loader, CLI selector/config/registry, KMC hooks, and this record. 19D consumes that
  crate without modifying its ABI definitions, implements the built-in `mmcfe` in the CLI, and implements the MMC
  host view/engine hook calls in the solver. A gap discovered by 19D revises 19C and this record; no parallel
  ABI.
- **`ExtensionError`** has a full path-bearing diagnostic for logs/stderr and a path-free summary used for
  `solver.json.error`, so extension filesystem paths never appear in summaries.

## Consequences

**Positive**

- One versioned seam serves native cdylibs, built-in test/reference extensions, and MMCFE.
- Observation-only KMC behavior remains deterministic and auditable; MMC trajectory influence is explicit,
  limited to documented controls, and recorded in the trust model.
- 19D can add MMCFE and MMC run/resume without redefining the ABI crate or maintaining a parallel loader.

**Negative**

- v1 extensions are full-trust in-process code; the acceptance-scale and completion callbacks can change
  scientific results when used, so path policy, explicit opt-in, review, and documentation are required.
- The six-hook descriptor is fixed for major 1; adding a hook requires a future major ABI.

## Alternatives considered

- **Observe-only v1, MMCFE on a separate MMC-only ABI:** rejected because it creates a parallel ABI and loader
  and contradicts the single seam required by spec 19.
- **Appendable hook table in the descriptor:** rejected because the descriptor has no `size` field and old hosts
  could misread an appended hook; a fixed v1 hook set is safer.
- **Subprocess/WASM sandbox now:** deferred; ADR 0014 already records the in-process trust boundary.

## References

- [ADR 0014](0014-extension-abi-and-trust-boundary.md), [ADR 0013](0013-format-compatibility-and-api-versioning.md),
  [ADR 0019](0019-job-output-sharding.md).
- [Spec 19](../specifications/spec-19-solver-cli-hpc-and-extensions.md) §6.
- Design notes: `dev/docs/design/19c-extensions.md`, `dev/docs/design/19d-mmcfe.md` (deleted before merge).
