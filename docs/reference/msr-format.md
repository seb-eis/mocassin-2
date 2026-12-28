# Results Store (`.msr`)

`.msr` is a SQLite results store bound to one immutable `.msl` package by the lowercase SHA-256 of the exact
package bytes (`schema_info.package_signature`) and `package_format_version`. The default path is the package stem
with `.msr`; `--results` overrides it. The schema is defined in `data-contracts` §3.6:
`schema_info(key,value)` with `format_version=1`, `app_version`, `created_utc`, `last_collected_utc`,
`generator`, `package_signature`, `package_format_version`; `results` rows with job status
(`pending|running|completed|failed|cancelled|aborted`), exit code, timestamps, wall time, stdout, embedded or
external run/pre-run state references and SHA-256 hashes, error message, and update timestamp.

Readers open `.msr` read-only (`query_only=ON`, `foreign_keys=ON`, private cache, no pooling) and reject
`-wal`/`-shm` sidecars, non-DELETE journals, missing schema elements, unsupported versions (`RES005`), and
package/format binding mismatches (`RES006`). Collection uses the exclusive `<resultsPath>.lock` (contention
`RES007`), writes a new store to a sibling temp file with fsync and atomic rename, and updates an existing store
in one transaction with file/directory fsync before releasing the lock. External states live under
`<msr-stem>.states/<jobId:D8>-<phase>-<sha256>.mcs` and are content-addressed/hash-verified; orphan files are
never deleted by collection. Only v1 exists today; a previous-major reader/fixture is added when a v2 format is
defined.
