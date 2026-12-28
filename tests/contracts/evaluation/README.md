# Shared formula vectors

`formula-vectors-v1.json` is the shared `.NET`/Python formula and unit fixture (format
`mocassin.formula-vectors`, formatVersion 1). It is consumed unchanged by the spec-22 Python analysis package.

Schema:

- `format`: `"mocassin.formula-vectors"`; `formatVersion`: `1`.
- `tolerance`: `{ "relative": float, "absolute": float }`; compare numeric values with
  `abs(actual - expected) <= absolute + relative * max(abs(actual), abs(expected))`.
- `cases[]`: each case has `name` (unique), `formula` (`mobility_transport`, `mobility_transport_total`,
  `mobility_from_mean`, or `guards`), `input` (formula-specific scalar/vector inputs), `expected` (keys may be
  `null` for documented n/a guards), and `units` (unit string per expected key).

Units are keyed by the quantity/expected field and use the same unit spellings as `evaluation-v1`:
`S/m`, `m²/s`, `m²/(V·s)`, and `1`. Negative-charge vectors pin the original-parity signed
`sigma_norm = conductivity / signed charge` behavior.
