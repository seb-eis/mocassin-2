# Simulations

A simulation defines the temperature, run length, sampling, and transition set for one KMC or MMC run. Job
expansion, effective job counts, supercell generation, and package writing belong to the job and package layers.

## Kinds

Two concrete simulation records exist:

- **KMC** (`SimulationKind.Kmc`, persisted as `kmc`) references kinetic transitions.
- **MMC** (`SimulationKind.Mmc`, persisted as `mmc`) references Metropolis transitions.

The kind is derived from the concrete record and is not user-settable. The project JSON carries `kind` so the
reader can choose the record type; a kind that disagrees with the transition array or kind-specific settings is
`SIM023`. Switching kind is a delete-and-create editor operation that requires the transition references to be
removed first.

The persisted simulation is a flat object with the shared identifier and name, the matching transition array,
and a `settings` object:

```json
{
  "id": "…",
  "name": "O migration 773 K",
  "kind": "kmc",
  "kineticTransitionIds": ["…"],
  "settings": {
    "temperatureK": 773.0,
    "targetMcsp": 200,
    "writeOutCount": 100,
    "timeLimitSeconds": 31536000,
    "minSuccessRate": null,
    "jobCount": 12,
    "rngSeed": null,
    "executionFlags": [],
    "instruction": null,
    "preRunMcsp": 250,
    "electricFieldModulusVm": 1.0e7,
    "electricFieldDirection": [1.0, 0.0, 0.0],
    "normalizationEnergyEv": null,
    "maxAttemptFrequencyHz": null
  }
}
```

`kineticTransitionIds` and `metropolisTransitionIds` preserve authored order. Duplicates of the same
`(kind, id)` reference are rejected; a simulation may reference transitions that other simulations also use.

## Common settings

| Setting | Default | Hard range | Recommended |
| --- | --- | --- | --- |
| `temperatureK` | 1000 K | 0.1–10,000 K | 100–5000 K |
| `targetMcsp` | 1000 | 1–1,000,000 | up to 1000 |
| `writeOutCount` | 100 | 0–1000 | 0 or 5–100 |
| `timeLimitSeconds` | 31,536,000 s (P1Y) | positive or `null` | — |
| `minSuccessRate` | `null` (disabled) | `null`, 0, or 0–`int.MaxValue` MCS/s | at least 10 MCS/s |
| `jobCount` | 12 | 1–1000 | 5–100 |
| `rngSeed` | `null` | at most 100 characters | — |
| `executionFlags` | `[]` (`None`) | sorted authored flags | — |

`targetMcsp` is the number of successful steps per mobile particle; mobile particles are those classified mobile
by the active simulation's state-code transition branches (passive path species count, and a KMC stable-path
branch counts every non-void particle at that node; particles matched by no active branch do not).
`writeOutCount` is the number of intermediate data-out calls for KMC and MMC; `0` writes only the final state.
`timeLimitSeconds` is the wall-clock limit;
`null` means no limit. `minSuccessRate` is in MCS/s, not a fraction; `0` and `null` both disable the abort and
`0` canonicalizes to `null`. An empty `rngSeed` canonicalizes to `null` and derives the seed from the
project/job seed (ADR 0005).

## KMC settings

| Setting | Default | Hard range | Recommended |
| --- | --- | --- | --- |
| `preRunMcsp` | 100 | 0–1,000,000 | up to 1000 |
| `electricFieldModulusVm` | 1.0e7 V/m | non-negative, finite | 1e4–1e9 V/m |
| `electricFieldDirection` | `(1, 0, 0)` | three finite components; non-zero for a non-zero field | — |
| `normalizationEnergyEv` | `null` (none) | `null`, 0, or positive finite | up to 10 eV |
| `maxAttemptFrequencyHz` | `null` (from rules) | `null` or positive finite | — |

`preRunMcsp = 0` disables the relaxation pre-run. `normalizationEnergyEv` `0.0` is accepted and canonicalizes
to `null`. A positive `maxAttemptFrequencyHz` sets the job's attempt-frequency denominator used in the KMC time
step and frequency pre-check; it does not rewrite the model's rule frequencies. When `null`, the maximum
active-rule frequency is used. It is the simulation-level default for job templates.

## MMC settings

| Setting | Default | Hard range | Recommended |
| --- | --- | --- | --- |
| `breakTolerance` | 0 (disabled) | 0–1 | up to 0.1 |
| `breakSampleLengthMcsp` | 1000 | 0–100,000 | up to 10,000 |
| `breakSampleIntervalMcsp` | 100 | 1–1000 | up to 100 |
| `resultSampleMcsp` | 200 | 0–1,000,000 | up to 10,000 |

## Execution flags

`executionFlags` is a sorted array of camelCase names:

- `noSaving` skips state and checkpoint writes;
- `noJumpLogging` disables the KMC jump histogram;
- `useFastExp` selects the solver's faster exponential approximation; it is not the original solver's
  `FastExp32RmsError` kernel;
- `deterministic` selects the canonical RNG-consumption path by disabling the KMC engine frequency pre-check and
  optional shortcuts.

The `.msl` job payload uses the separate `SolverJobFlags` word. Kind, pre-run, and dual-DOF bits are derived by
the compiler/job builder and must not appear in the project array. `LAT`/`SIM` validation rejects duplicate,
derived, or unknown flags.

## Validation and ownership

The model owns `SIM001`–`SIM037`: references, kind compatibility, names, ranges, recommended-band warnings,
transition-count limits, duplicate references, seed length, flags, and canonical values. Validation and build remain responsible for build-time feasibility when a simulation has no transitions. The job
layer owns job expansion, effective job counts, and total-job limits; the package writer writes the package.

See the [simulation samples](https://github.com/seb-eis/mocassin-2/tree/main/samples/simulations) for a KMC
project with a non-default 773 K configuration and an MMC project with a non-default break tolerance.

## Simulation editor (GUI)

Open **Model → Simulations** in the desktop application to manage the project's `model.simulations` list. The
editor is a master-detail document: the table shows name, kind, temperature, target MCSP, transition count, job
count, usage, and status; the detail pane edits the selected simulation or an uncommitted new-simulation form.

- **Add:** choose KMC or MMC on the new form before Apply. Changing kind resets the kind-specific defaults and
  clears the staged transition selection. Apply adds the simulation as one undo entry; Revert discards the form.
- **Kind:** fixed after creation. To change kind, delete the simulation and create a new one; a simulation
  referenced by a job template cannot be deleted while referenced; the usage entry opens the job-template
  editor, where you can remove the template or change its collection simulation and then delete the simulation.
- **Settings:** numeric fields accept the shared expression grammar (`+ - * / ^`, parentheses, unary minus,
  `pi`/`e`, `sqrt`/`ln`/`exp`/`abs`) in the displayed unit. **Restore defaults** stages the documented common and
  kind-specific defaults without changing the name, kind, or transitions; **Apply** commits the whole form as one
  edit. Empty optional fields (`timeLimitSeconds`, `minSuccessRate`, `rngSeed`, `instruction`) and a zero
  `normalizationEnergyEv` canonicalize to `null`; a fixed normalization energy of `0` is accepted and reopens in
  Automatic mode. The execution flags expose only the authored bits; a loaded derived or unknown bit needs the
  explicit **Clear invalid flags** repair.
- **KMC settings:** pre-run MCSP, normalization mode, maximum attempt frequency, field modulus, fractional
  direction with crystal-direction presets, and the normalized Cartesian field preview. A zero direction with a
  non-zero modulus shows the `SIM007` error and disables Apply; a zero modulus produces the valid zero field.
- **MMC settings:** break tolerance (0 disables equilibrium detection), break sample length, break sample
  interval, and result sample MCSP, with the equilibrium-detection explanation.
- **Transitions:** assign only matching-kind transitions in a checkbox list showing the owning chain mechanism,
  path length, expected rule count, and simulation usage. Search appears only when more than 10 matching-kind
  transitions exist and matches transition name, chain name, or pattern; **Select all** / **Select none** act on
  the visible rows. Loaded mixed-kind or unknown references stay visible in the invalid sub-list with **Remove
  reference**; loaded duplicate references need the explicit **Remove duplicates** repair. Unchecking a duplicated
  transition removes all its occurrences. Empty assignments show the `SIM003` warning without blocking other
  edits.
- **Preview:** choose a job template bound to the simulation (or use the simulation default when none is bound),
  compile explicitly for the shared compiler/statistics preview, and read the service-owned default/effective/total
  job counts, the advisory MCSP-load runtime hint, and the shared estimated energy-table memory at the selected
  template's first configuration cell counts. A model edit clears the compiled result and shows that the model
  changed; saving does not. Compilation can be cancelled.
- **Create job template from this simulation:** creates one minimal collection/configuration template inheriting
  the simulation, adds it as one undo entry, and requests navigation to the **Job templates** editor with the new
  template selected. The template is editable and removable after saving and reopening; the simulation remains
  blocked from deletion while the template references it, and becomes deletable after the template is deleted or
  its collection is rebound.
- **Problems navigation:** double-click/Enter on a `SIM` diagnostic selects the simulation and focuses the owning
  field or section. `SIM038` targets the simulation's transition section; the model-wide `SIM039`
  (`model/Guid.Empty/simulations`) opens the Simulations document and focuses the project note.
