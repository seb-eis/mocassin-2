# 19A CLI run fixture

This directory holds the low-barrier `.msl` fixture used by the 19A `mocassin-sim` process tests. It is written
by the real .NET 11 package writer from `19a-cli-source.mocprj` and is never hand-edited.

## Files

| File | SHA-256 | Notes |
| --- | --- | --- |
| `19a-cli.msl` | `8cd6f9c9a26f38874679c1f1fe7c58086ba7df98986ada2285821d61619da44a` | immutable SQLite package, 98,304 bytes, format version 1 |
| `19a-cli.sha256` | — | `sha256sum` line for the package |
| `19a-cli-source.mocprj` | — | source project: `samples/jobs/ceria-temperature-sweep.mocprj` plus one sparse parameterization |

## Provenance

- **Source project:** `19a-cli-source.mocprj` is the ceria temperature-sweep sample with one explicit
  parameterization at compiled-model signature
  `c0e5538128ae85efca9851c7290002ddb887e8999352f1827817fd630598eff4`. The template has no pair/group/rule
  entries (defaults apply) and one site-energy override: site
  `018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d8f16` (`U1`), particle `018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d8f10` (`O2-`),
  `0.1 eV`. The small positive edge energy makes the KMC path accept/reject instead of classifying every attempt
  as end-unstable, so process tests can complete a short run without rewriting the model.
- **Package:** six KMC jobs (the sample's temperature/doping sweep), `application_id = MOCS`,
  `user_version = 1`, `format_version = 1`, no `results` table, no sidecars.
- **Test use:** `tests/support/mod.rs::tuned_package` copies the package and rewrites only job 1's runtime settings
  (target, pre-run, write-out, time limit, temperature, flags, optional rate) plus the matching SQLite columns; it
  never mutates the checked-in fixture.

## Regeneration

Do not edit the package by hand. Rebuild it with the real writer and refresh the checksum:

```sh
rm -f tests/contracts/packages/19a-cli/19a-cli.msl
dotnet run --project src/dotnet/Mocassin.Cli -c Release -- \
  build tests/contracts/packages/19a-cli/19a-cli-source.mocprj \
  -o tests/contracts/packages/19a-cli/19a-cli.msl
(cd tests/contracts/packages/19a-cli && sha256sum 19a-cli.msl > 19a-cli.sha256)
```

The package bytes are a writer/runtime artifact (`app_version`/`generator`/timestamps may change); record any new
SHA-256 in the commit message. The model signature, six jobs, and low-barrier parameterization must stay stable.
