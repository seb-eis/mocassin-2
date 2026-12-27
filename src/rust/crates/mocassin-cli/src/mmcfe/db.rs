// SPDX-License-Identifier: MIT

//! The `<p>-mmcfe.db` SQLite schema, read-only preflight validation, atomic creation, and transactional
//! checkpoint/status updates.

use std::collections::BTreeMap;
use std::fs::{self, OpenOptions};
use std::io;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::SystemTime;

use rusqlite::{Connection, OpenFlags, OptionalExtension, params};

use super::resume::validate_alpha_row;
use super::{MmcfeAlphaRow, MmcfeConfig, MmcfeFailure, MmcfeResult, MmcfeResume};

static TEMP_SEQUENCE: AtomicU64 = AtomicU64::new(0);

const FORMAT_VERSION: &str = "1";

#[derive(Clone, Copy)]
struct ExpectedColumn {
    name: &'static str,
    column_type: &'static str,
    not_null: bool,
    default: Option<&'static str>,
    pk: u32,
}

const INFO_COLUMNS: &[ExpectedColumn] = &[
    ExpectedColumn {
        name: "key",
        column_type: "TEXT",
        not_null: false,
        default: None,
        pk: 1,
    },
    ExpectedColumn {
        name: "value",
        column_type: "TEXT",
        not_null: true,
        default: None,
        pk: 0,
    },
];

const RUN_COLUMNS: &[ExpectedColumn] = &[
    ExpectedColumn {
        name: "run_id",
        column_type: "INTEGER",
        not_null: false,
        default: None,
        pk: 1,
    },
    ExpectedColumn {
        name: "job_id",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "variant",
        column_type: "TEXT",
        not_null: true,
        default: Some("'total'"),
        pk: 0,
    },
    ExpectedColumn {
        name: "alpha_count",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "alpha_min",
        column_type: "REAL",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "alpha_max",
        column_type: "REAL",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "cycles_per_alpha",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "relax_cycles",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "seed_hash",
        column_type: "TEXT",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "status",
        column_type: "TEXT",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "started_utc",
        column_type: "TEXT",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "completed_utc",
        column_type: "TEXT",
        not_null: false,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "error_message",
        column_type: "TEXT",
        not_null: false,
        default: None,
        pk: 0,
    },
];

const ALPHA_COLUMNS: &[ExpectedColumn] = &[
    ExpectedColumn {
        name: "run_id",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 1,
    },
    ExpectedColumn {
        name: "alpha_index",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 2,
    },
    ExpectedColumn {
        name: "alpha",
        column_type: "REAL",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "cycles",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "accepted",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "energy_min_ev",
        column_type: "REAL",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "energy_max_ev",
        column_type: "REAL",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "bin_count",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "histogram",
        column_type: "BLOB",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "log_dos",
        column_type: "BLOB",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "underflow",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "overflow",
        column_type: "INTEGER",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "updated_utc",
        column_type: "TEXT",
        not_null: true,
        default: None,
        pk: 0,
    },
];

const RESUME_COLUMNS: &[ExpectedColumn] = &[
    ExpectedColumn {
        name: "run_id",
        column_type: "INTEGER",
        not_null: false,
        default: None,
        pk: 1,
    },
    ExpectedColumn {
        name: "state",
        column_type: "BLOB",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "state_sha256",
        column_type: "TEXT",
        not_null: true,
        default: None,
        pk: 0,
    },
    ExpectedColumn {
        name: "updated_utc",
        column_type: "TEXT",
        not_null: true,
        default: None,
        pk: 0,
    },
];

const RUN_FOREIGN_KEYS: &[(&str, &str, &str)] = &[];
const ALPHA_FOREIGN_KEYS: &[(&str, &str, &str)] = &[("mmcfe_runs", "run_id", "run_id")];
const RESUME_FOREIGN_KEYS: &[(&str, &str, &str)] = &[("mmcfe_runs", "run_id", "run_id")];

const INFO_INDEXES: &[(bool, &str, &[&str])] = &[(true, "pk", &["key"])];
const RUN_INDEXES: &[(bool, &str, &[&str])] = &[(true, "u", &["job_id", "variant"])];
const ALPHA_INDEXES: &[(bool, &str, &[&str])] = &[(true, "pk", &["run_id", "alpha_index"])];
const RESUME_INDEXES: &[(bool, &str, &[&str])] = &[];

const DDL: &str = r#"
CREATE TABLE schema_info (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL
);
CREATE TABLE mmcfe_runs (
    run_id          INTEGER PRIMARY KEY,
    job_id          INTEGER NOT NULL,
    variant         TEXT NOT NULL DEFAULT 'total',
    alpha_count     INTEGER NOT NULL,
    alpha_min       REAL NOT NULL,
    alpha_max       REAL NOT NULL,
    cycles_per_alpha INTEGER NOT NULL,
    relax_cycles    INTEGER NOT NULL,
    seed_hash       TEXT NOT NULL,
    status          TEXT NOT NULL CHECK (status IN ('running','completed','failed','cancelled')),
    started_utc     TEXT NOT NULL,
    completed_utc   TEXT,
    error_message   TEXT,
    UNIQUE (job_id, variant)
);
CREATE TABLE mmcfe_alpha (
    run_id          INTEGER NOT NULL REFERENCES mmcfe_runs(run_id),
    alpha_index     INTEGER NOT NULL,
    alpha           REAL NOT NULL,
    cycles          INTEGER NOT NULL,
    accepted        INTEGER NOT NULL,
    energy_min_ev   REAL NOT NULL,
    energy_max_ev   REAL NOT NULL,
    bin_count       INTEGER NOT NULL,
    histogram       BLOB NOT NULL,
    log_dos         BLOB NOT NULL,
    underflow       INTEGER NOT NULL,
    overflow        INTEGER NOT NULL,
    updated_utc     TEXT NOT NULL,
    PRIMARY KEY (run_id, alpha_index)
);
CREATE TABLE mmcfe_resume (
    run_id          INTEGER PRIMARY KEY REFERENCES mmcfe_runs(run_id),
    state           BLOB NOT NULL,
    state_sha256    TEXT NOT NULL,
    updated_utc     TEXT NOT NULL
);
"#;

/// Preflight classification of an existing database.
#[derive(Clone, Debug)]
pub(crate) enum MmcfeDbClassification {
    /// The database file does not exist.
    Absent,
    /// The database is valid and has no run row for this job.
    NoRun,
    /// A non-completed run row exists (with optional validated resume payload).
    Run {
        run_id: i64,
        resume: Option<Box<MmcfeResume>>,
    },
    /// A completed run row exists with all alpha rows and a valid final resume payload.
    Completed,
}

/// An open database for one run, owning its connection.
pub(crate) struct MmcfeDb {
    connection: Connection,
    run_id: i64,
}

impl MmcfeDb {
    /// Opens an existing run row for update and marks it running in one transaction.
    pub(crate) fn open_existing_running(path: &Path, run_id: i64) -> MmcfeResult<Self> {
        let connection = open_read_write(path)?;
        let mut db = Self { connection, run_id };
        db.set_status("running", None, None)?;
        Ok(db)
    }

    /// Creates a fresh database atomically (or inserts a fresh row into an existing `NoRun` DB).
    #[allow(clippy::too_many_arguments)]
    pub(crate) fn create_fresh(
        shard_dir: &Path,
        prefix: &str,
        existing_no_run: bool,
        job_id: u32,
        config: &MmcfeConfig,
        seed_hash: &str,
        started_utc: &str,
    ) -> MmcfeResult<Self> {
        let file_name = format!("{prefix}-mmcfe.db");
        let final_path = shard_dir.join(&file_name);
        if existing_no_run {
            let mut connection = open_read_write(&final_path)?;
            let transaction = connection
                .transaction()
                .map_err(|error| sqlite_failure(&error, "begin fresh run transaction"))?;
            insert_run_row(&transaction, job_id, config, seed_hash, started_utc)?;
            let run_id = transaction.last_insert_rowid();
            transaction
                .commit()
                .map_err(|error| sqlite_failure(&error, "commit fresh run row"))?;
            return Ok(Self { connection, run_id });
        }
        let failed_before = final_path.exists();
        if failed_before {
            return Err(MmcfeFailure::data(format!(
                "{} already exists without a validated run state",
                final_path.display()
            )));
        }
        let sequence = TEMP_SEQUENCE.fetch_add(1, Ordering::Relaxed);
        let temp_path = shard_dir.join(format!(
            ".{file_name}.{}.{}.tmp",
            std::process::id(),
            sequence
        ));
        let mut guard = TempGuard::new(temp_path.clone());
        let result = (|| -> MmcfeResult<i64> {
            let mut connection = Connection::open(&temp_path)
                .map_err(|error| sqlite_failure(&error, "create MMCFE database"))?;
            configure_new_database(&connection)?;
            let transaction = connection
                .transaction()
                .map_err(|error| sqlite_failure(&error, "begin schema transaction"))?;
            transaction
                .execute_batch(DDL)
                .map_err(|error| sqlite_failure(&error, "create MMCFE schema"))?;
            transaction
                .execute(
                    "INSERT INTO schema_info (key, value) VALUES ('format_version', ?1)",
                    [FORMAT_VERSION],
                )
                .map_err(|error| sqlite_failure(&error, "insert schema_info format_version"))?;
            transaction
                .execute(
                    "INSERT INTO schema_info (key, value) VALUES ('app_version', ?1)",
                    [env!("CARGO_PKG_VERSION")],
                )
                .map_err(|error| sqlite_failure(&error, "insert schema_info app_version"))?;
            transaction
                .execute(
                    "INSERT INTO schema_info (key, value) VALUES ('generator', ?1)",
                    [format!("mocassin-sim {}", env!("CARGO_PKG_VERSION"))],
                )
                .map_err(|error| sqlite_failure(&error, "insert schema_info generator"))?;
            insert_run_row(&transaction, job_id, config, seed_hash, started_utc)?;
            let run_id = transaction.last_insert_rowid();
            transaction
                .commit()
                .map_err(|error| sqlite_failure(&error, "commit new MMCFE database"))?;
            connection
                .close()
                .map_err(|(_, error)| sqlite_failure(&error, "close new MMCFE database"))?;
            let file = OpenOptions::new()
                .read(true)
                .open(&temp_path)
                .map_err(|error| {
                    MmcfeFailure::io(format!("could not open temporary MMCFE database: {error}"))
                })?;
            file.sync_all().map_err(|error| {
                MmcfeFailure::io(format!("could not fsync temporary MMCFE database: {error}"))
            })?;
            fs::rename(&temp_path, &final_path).map_err(|error| {
                MmcfeFailure::io(format!("could not publish MMCFE database: {error}"))
            })?;
            guard.commit();
            sync_dir(shard_dir)?;
            Ok(run_id)
        })();
        let run_id = result?;
        let connection = open_read_write(&final_path)?;
        Ok(Self { connection, run_id })
    }

    /// Updates the run status and terminal fields in one transaction.
    pub(crate) fn set_status(
        &mut self,
        status: &str,
        completed_utc: Option<&str>,
        error_message: Option<&str>,
    ) -> MmcfeResult<()> {
        let transaction = self
            .connection
            .transaction()
            .map_err(|error| sqlite_failure(&error, "begin status transaction"))?;
        let error_value = if status == "failed" {
            error_message
        } else {
            None
        };
        transaction
            .execute(
                "UPDATE mmcfe_runs SET status = ?1, completed_utc = ?2, error_message = ?3 WHERE run_id = ?4",
                params![status, completed_utc, error_value, self.run_id],
            )
            .map_err(|error| sqlite_failure(&error, "update run status"))?;
        transaction
            .commit()
            .map_err(|error| sqlite_failure(&error, "commit run status"))?;
        Ok(())
    }

    /// Inserts/updates one alpha row in a transaction (used by the no-`.mcs` commit path).
    pub(crate) fn commit_alpha_row(&mut self, row: &MmcfeAlphaRow) -> MmcfeResult<()> {
        let transaction = self
            .connection
            .transaction()
            .map_err(|error| sqlite_failure(&error, "begin alpha transaction"))?;
        upsert_alpha_row(&transaction, self.run_id, row)?;
        transaction
            .commit()
            .map_err(|error| sqlite_failure(&error, "commit alpha row"))?;
        Ok(())
    }

    /// Commits pending alpha rows, optional resume payload, and status in one transaction.
    #[allow(clippy::too_many_arguments)]
    pub(crate) fn commit_checkpoint(
        &mut self,
        rows: &[MmcfeAlphaRow],
        resume: Option<&MmcfeResume>,
        status: &str,
        completed_utc: Option<&str>,
        error_message: Option<&str>,
    ) -> MmcfeResult<()> {
        let transaction = self
            .connection
            .transaction()
            .map_err(|error| sqlite_failure(&error, "begin checkpoint transaction"))?;
        for row in rows {
            upsert_alpha_row(&transaction, self.run_id, row)?;
        }
        if let Some(resume) = resume {
            let bytes = resume
                .encode()
                .map_err(|failure| MmcfeFailure::data(failure.message))?;
            let hash = MmcfeResume::state_hash(&bytes);
            transaction
                .execute(
                    "INSERT INTO mmcfe_resume (run_id, state, state_sha256, updated_utc)
                     VALUES (?1, ?2, ?3, ?4)
                     ON CONFLICT(run_id) DO UPDATE SET state = excluded.state,
                        state_sha256 = excluded.state_sha256, updated_utc = excluded.updated_utc",
                    params![self.run_id, bytes, hash, now_utc()],
                )
                .map_err(|error| sqlite_failure(&error, "upsert MMCFE resume payload"))?;
        }
        let error_value = if status == "failed" {
            error_message
        } else {
            None
        };
        transaction
            .execute(
                "UPDATE mmcfe_runs SET status = ?1, completed_utc = ?2, error_message = ?3 WHERE run_id = ?4",
                params![status, completed_utc, error_value, self.run_id],
            )
            .map_err(|error| sqlite_failure(&error, "update run status at checkpoint"))?;
        transaction
            .commit()
            .map_err(|error| sqlite_failure(&error, "commit MMCFE checkpoint"))?;
        Ok(())
    }

    /// Updates the error message for a failed run without overwriting the completion time.
    pub(crate) fn update_failed_message(&mut self, message: &str) -> MmcfeResult<()> {
        let transaction = self
            .connection
            .transaction()
            .map_err(|error| sqlite_failure(&error, "begin failed-message transaction"))?;
        transaction
            .execute(
                "UPDATE mmcfe_runs SET status = 'failed', error_message = ?1, completed_utc = COALESCE(completed_utc, ?2) WHERE run_id = ?3",
                params![message, now_utc(), self.run_id],
            )
            .map_err(|error| sqlite_failure(&error, "update failed message"))?;
        transaction
            .commit()
            .map_err(|error| sqlite_failure(&error, "commit failed message"))?;
        Ok(())
    }

    /// Current UTC timestamp helper for callers.
    pub(crate) fn timestamp() -> String {
        now_utc()
    }
}

/// Validates an existing database file read-only and classifies its run state.
pub(crate) fn inspect_existing(
    path: &Path,
    config: &MmcfeConfig,
    job_id: u32,
    seed_hash: &str,
    temperature_k: f64,
) -> MmcfeResult<MmcfeDbClassification> {
    match fs::symlink_metadata(path) {
        Ok(metadata) => {
            if metadata.file_type().is_symlink() {
                return Err(MmcfeFailure::io(format!(
                    "refusing to read symlinked MMCFE database {}",
                    path.display()
                )));
            }
            if !metadata.is_file() {
                return Err(MmcfeFailure::io(format!(
                    "{} is not a regular MMCFE database file",
                    path.display()
                )));
            }
        }
        Err(error) if error.kind() == io::ErrorKind::NotFound => {
            return Ok(MmcfeDbClassification::Absent);
        }
        Err(error) => {
            return Err(MmcfeFailure::io(format!(
                "could not inspect MMCFE database {}: {error}",
                path.display()
            )));
        }
    }
    let connection = Connection::open_with_flags(
        path,
        OpenFlags::SQLITE_OPEN_READ_ONLY | OpenFlags::SQLITE_OPEN_NO_MUTEX,
    )
    .map_err(|error| sqlite_failure(&error, "open MMCFE database"))?;
    let _ = connection.busy_timeout(std::time::Duration::from_secs(5));
    let _ = connection.execute_batch("PRAGMA foreign_keys = ON;");
    validate_schema(&connection)?;

    let mut statement = connection
        .prepare(
            "SELECT run_id, job_id, variant, alpha_count, alpha_min, alpha_max, cycles_per_alpha, relax_cycles, seed_hash, status, started_utc, completed_utc, error_message FROM mmcfe_runs ORDER BY run_id",
        )
        .map_err(|error| sqlite_failure(&error, "read mmcfe_runs"))?;
    let mut runs = statement
        .query_map([], |row| {
            Ok((
                row.get::<_, i64>(0)?,
                row.get::<_, i64>(1)?,
                row.get::<_, String>(2)?,
                row.get::<_, i64>(3)?,
                row.get::<_, f64>(4)?,
                row.get::<_, f64>(5)?,
                row.get::<_, i64>(6)?,
                row.get::<_, i64>(7)?,
                row.get::<_, String>(8)?,
                row.get::<_, String>(9)?,
                row.get::<_, String>(10)?,
                row.get::<_, Option<String>>(11)?,
                row.get::<_, Option<String>>(12)?,
            ))
        })
        .map_err(|error| sqlite_failure(&error, "query mmcfe_runs"))?;
    let Some(run) = runs
        .next()
        .transpose()
        .map_err(|error| sqlite_failure(&error, "read mmcfe_runs row"))?
    else {
        return Ok(MmcfeDbClassification::NoRun);
    };
    if runs.next().is_some() {
        return Err(MmcfeFailure::data(
            "MMCFE database contains more than one run row".to_owned(),
        ));
    }
    let (
        run_id,
        stored_job_id,
        variant,
        alpha_count,
        alpha_min,
        alpha_max,
        cycles_per_alpha,
        relax_cycles,
        stored_seed,
        status,
        started_utc,
        completed_utc,
        error_message,
    ) = run;
    if stored_job_id != i64::from(job_id) {
        return Err(MmcfeFailure::data(format!(
            "MMCFE run job_id {stored_job_id} does not match job {job_id}"
        )));
    }
    if variant != "total" {
        return Err(MmcfeFailure::data(format!(
            "unsupported MMCFE run variant {variant:?}"
        )));
    }
    if alpha_count != config.alpha_count as i64
        || alpha_min != config.alpha_min
        || alpha_max != config.alpha_max
        || cycles_per_alpha != config.log_cycles as i64
        || relax_cycles != config.relax_cycles as i64
    {
        return Err(MmcfeFailure::data(
            "MMCFE run schedule does not match the active config".to_owned(),
        ));
    }
    if stored_seed != seed_hash {
        return Err(MmcfeFailure::data(
            "MMCFE run seed hash does not match the job seed".to_owned(),
        ));
    }
    if started_utc.is_empty() {
        return Err(MmcfeFailure::data(
            "MMCFE run has an empty started_utc".to_owned(),
        ));
    }
    if !matches!(
        status.as_str(),
        "running" | "completed" | "failed" | "cancelled"
    ) {
        return Err(MmcfeFailure::data(format!(
            "invalid MMCFE run status {status:?}"
        )));
    }
    if status == "running" {
        if completed_utc.is_some() || error_message.is_some() {
            return Err(MmcfeFailure::data(
                "running MMCFE run must not have completed_utc or error_message".to_owned(),
            ));
        }
    } else if completed_utc.as_deref().is_none_or(str::is_empty) {
        return Err(MmcfeFailure::data(format!(
            "terminal MMCFE run status {status:?} requires completed_utc"
        )));
    }
    if status != "failed" && error_message.is_some() {
        return Err(MmcfeFailure::data(format!(
            "MMCFE run status {status:?} must not have an error_message"
        )));
    }

    let rows = read_alpha_rows(&connection, run_id)?;
    for row in &rows {
        validate_alpha_row(config, row, temperature_k)?;
    }
    let resume = read_resume(&connection, run_id, config)?;

    if status == "completed" {
        let Some(resume) = resume else {
            return Err(MmcfeFailure::data(
                "completed MMCFE run has no resume payload".to_owned(),
            ));
        };
        if !resume.is_boundary_done(config) {
            return Err(MmcfeFailure::data(
                "completed MMCFE run resume payload is not at the final alpha boundary".to_owned(),
            ));
        }
        resume.validate_alpha_rows(config, &rows, temperature_k)?;
        if rows.len() as u64 != config.alpha_points() {
            return Err(MmcfeFailure::data(format!(
                "completed MMCFE run has {} alpha rows; expected {}",
                rows.len(),
                config.alpha_points()
            )));
        }
        return Ok(MmcfeDbClassification::Completed);
    }
    if let Some(resume) = &resume {
        resume.validate_alpha_rows(config, &rows, temperature_k)?;
    }
    Ok(MmcfeDbClassification::Run {
        run_id,
        resume: resume.map(Box::new),
    })
}

fn open_read_write(path: &Path) -> MmcfeResult<Connection> {
    match fs::symlink_metadata(path) {
        Ok(metadata) if metadata.file_type().is_symlink() => {
            return Err(MmcfeFailure::io(format!(
                "refusing to write symlinked MMCFE database {}",
                path.display()
            )));
        }
        Ok(metadata) if !metadata.is_file() => {
            return Err(MmcfeFailure::io(format!(
                "{} is not a regular MMCFE database file",
                path.display()
            )));
        }
        Ok(_) => {}
        Err(error) => {
            return Err(MmcfeFailure::io(format!(
                "could not inspect MMCFE database {}: {error}",
                path.display()
            )));
        }
    }
    let connection = Connection::open_with_flags(
        path,
        OpenFlags::SQLITE_OPEN_READ_WRITE | OpenFlags::SQLITE_OPEN_NO_MUTEX,
    )
    .map_err(|error| sqlite_failure(&error, "open MMCFE database for update"))?;
    let _ = connection.busy_timeout(std::time::Duration::from_secs(5));
    let _ = connection.execute_batch("PRAGMA foreign_keys = ON; PRAGMA journal_mode = DELETE;");
    Ok(connection)
}

fn configure_new_database(connection: &Connection) -> MmcfeResult<()> {
    connection
        .execute_batch("PRAGMA journal_mode = DELETE; PRAGMA foreign_keys = ON;")
        .map_err(|error| sqlite_failure(&error, "configure new MMCFE database"))?;
    let _ = connection.busy_timeout(std::time::Duration::from_secs(5));
    Ok(())
}

fn insert_run_row(
    transaction: &rusqlite::Transaction<'_>,
    job_id: u32,
    config: &MmcfeConfig,
    seed_hash: &str,
    started_utc: &str,
) -> MmcfeResult<()> {
    transaction
        .execute(
            "INSERT INTO mmcfe_runs (job_id, variant, alpha_count, alpha_min, alpha_max, cycles_per_alpha, relax_cycles, seed_hash, status, started_utc, completed_utc, error_message)
             VALUES (?1, 'total', ?2, ?3, ?4, ?5, ?6, ?7, 'running', ?8, NULL, NULL)",
            params![
                i64::from(job_id),
                config.alpha_count as i64,
                config.alpha_min,
                config.alpha_max,
                config.log_cycles as i64,
                config.relax_cycles as i64,
                seed_hash,
                started_utc,
            ],
        )
        .map_err(|error| sqlite_failure(&error, "insert MMCFE run row"))?;
    Ok(())
}

fn upsert_alpha_row(
    transaction: &rusqlite::Transaction<'_>,
    run_id: i64,
    row: &MmcfeAlphaRow,
) -> MmcfeResult<()> {
    let histogram = rmp_serde::to_vec(&row.histogram)
        .map_err(|error| MmcfeFailure::data(format!("could not encode histogram: {error}")))?;
    let log_dos = rmp_serde::to_vec(&row.log_dos)
        .map_err(|error| MmcfeFailure::data(format!("could not encode log_dos: {error}")))?;
    transaction
        .execute(
            "INSERT INTO mmcfe_alpha (run_id, alpha_index, alpha, cycles, accepted, energy_min_ev, energy_max_ev, bin_count, histogram, log_dos, underflow, overflow, updated_utc)
             VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13)
             ON CONFLICT(run_id, alpha_index) DO UPDATE SET
               alpha = excluded.alpha, cycles = excluded.cycles, accepted = excluded.accepted,
               energy_min_ev = excluded.energy_min_ev, energy_max_ev = excluded.energy_max_ev,
               bin_count = excluded.bin_count, histogram = excluded.histogram,
               log_dos = excluded.log_dos, underflow = excluded.underflow,
               overflow = excluded.overflow, updated_utc = excluded.updated_utc",
            params![
                run_id,
                i64::from(row.alpha_index),
                row.alpha,
                row.cycles as i64,
                row.accepted as i64,
                row.energy_min_ev,
                row.energy_max_ev,
                row.bin_count as i64,
                histogram,
                log_dos,
                row.underflow as i64,
                row.overflow as i64,
                now_utc(),
            ],
        )
        .map_err(|error| sqlite_failure(&error, "upsert MMCFE alpha row"))?;
    Ok(())
}

fn read_alpha_rows(connection: &Connection, run_id: i64) -> MmcfeResult<Vec<MmcfeAlphaRow>> {
    let mut statement = connection
        .prepare(
            "SELECT alpha_index, alpha, cycles, accepted, energy_min_ev, energy_max_ev, bin_count, histogram, log_dos, underflow, overflow
             FROM mmcfe_alpha WHERE run_id = ?1 ORDER BY alpha_index",
        )
        .map_err(|error| sqlite_failure(&error, "prepare alpha query"))?;
    let rows = statement
        .query_map([run_id], |row| {
            Ok((
                row.get::<_, i64>(0)?,
                row.get::<_, f64>(1)?,
                row.get::<_, i64>(2)?,
                row.get::<_, i64>(3)?,
                row.get::<_, f64>(4)?,
                row.get::<_, f64>(5)?,
                row.get::<_, i64>(6)?,
                row.get::<_, Vec<u8>>(7)?,
                row.get::<_, Vec<u8>>(8)?,
                row.get::<_, i64>(9)?,
                row.get::<_, i64>(10)?,
            ))
        })
        .map_err(|error| sqlite_failure(&error, "query alpha rows"))?;
    let mut result = Vec::new();
    for row in rows {
        let (
            alpha_index,
            alpha,
            cycles,
            accepted,
            min_ev,
            max_ev,
            bin_count,
            histogram_bytes,
            log_dos_bytes,
            underflow,
            overflow,
        ) = row.map_err(|error| sqlite_failure(&error, "read alpha row"))?;
        let convert = |value: i64, what: &str| -> MmcfeResult<u64> {
            u64::try_from(value)
                .map_err(|_| MmcfeFailure::data(format!("negative or invalid MMCFE {what}")))
        };
        let histogram: Vec<u64> = rmp_serde::from_slice(&histogram_bytes).map_err(|error| {
            MmcfeFailure::data(format!("could not decode MMCFE histogram: {error}"))
        })?;
        let log_dos: Vec<f64> = rmp_serde::from_slice(&log_dos_bytes).map_err(|error| {
            MmcfeFailure::data(format!("could not decode MMCFE log_dos: {error}"))
        })?;
        let alpha_index = u32::try_from(alpha_index)
            .map_err(|_| MmcfeFailure::data("invalid MMCFE alpha_index".to_owned()))?;
        result.push(MmcfeAlphaRow {
            alpha_index,
            alpha,
            cycles: convert(cycles, "cycles")?,
            accepted: convert(accepted, "accepted")?,
            energy_min_ev: min_ev,
            energy_max_ev: max_ev,
            bin_count: convert(bin_count, "bin_count")?,
            histogram,
            log_dos,
            underflow: convert(underflow, "underflow")?,
            overflow: convert(overflow, "overflow")?,
        });
    }
    Ok(result)
}

fn read_resume(
    connection: &Connection,
    run_id: i64,
    config: &MmcfeConfig,
) -> MmcfeResult<Option<MmcfeResume>> {
    let row: Option<(Vec<u8>, String)> = connection
        .query_row(
            "SELECT state, state_sha256 FROM mmcfe_resume WHERE run_id = ?1",
            [run_id],
            |row| Ok((row.get(0)?, row.get(1)?)),
        )
        .optional()
        .map_err(|error| sqlite_failure(&error, "query MMCFE resume"))?;
    let Some((bytes, stored_hash)) = row else {
        return Ok(None);
    };
    let hash = MmcfeResume::state_hash(&bytes);
    if hash != stored_hash {
        return Err(MmcfeFailure::data(
            "MMCFE resume state_sha256 does not match the payload".to_owned(),
        ));
    }
    let resume = MmcfeResume::decode(&bytes, config)?;
    Ok(Some(resume))
}

fn validate_schema(connection: &Connection) -> MmcfeResult<()> {
    let mut statement = connection
        .prepare("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name")
        .map_err(|error| sqlite_failure(&error, "read sqlite_master"))?;
    let tables: Vec<String> = statement
        .query_map([], |row| row.get::<_, String>(0))
        .map_err(|error| sqlite_failure(&error, "query sqlite_master"))?
        .collect::<Result<Vec<_>, _>>()
        .map_err(|error| sqlite_failure(&error, "read table list"))?;
    for table in &tables {
        if !matches!(
            table.as_str(),
            "schema_info" | "mmcfe_runs" | "mmcfe_alpha" | "mmcfe_resume"
        ) {
            return Err(MmcfeFailure::data(format!(
                "unexpected table {table:?} in MMCFE database"
            )));
        }
    }
    for table in ["schema_info", "mmcfe_runs", "mmcfe_alpha", "mmcfe_resume"] {
        if !tables.iter().any(|name| name == table) {
            return Err(MmcfeFailure::data(format!(
                "MMCFE database is missing table {table}"
            )));
        }
    }
    check_columns(connection, "schema_info", INFO_COLUMNS)?;
    check_columns(connection, "mmcfe_runs", RUN_COLUMNS)?;
    check_columns(connection, "mmcfe_alpha", ALPHA_COLUMNS)?;
    check_columns(connection, "mmcfe_resume", RESUME_COLUMNS)?;
    check_foreign_keys(connection, "schema_info", &[])?;
    check_foreign_keys(connection, "mmcfe_runs", RUN_FOREIGN_KEYS)?;
    check_foreign_keys(connection, "mmcfe_alpha", ALPHA_FOREIGN_KEYS)?;
    check_foreign_keys(connection, "mmcfe_resume", RESUME_FOREIGN_KEYS)?;
    check_indexes(connection, "schema_info", INFO_INDEXES)?;
    check_indexes(connection, "mmcfe_runs", RUN_INDEXES)?;
    check_indexes(connection, "mmcfe_alpha", ALPHA_INDEXES)?;
    check_indexes(connection, "mmcfe_resume", RESUME_INDEXES)?;
    check_status_check(connection)?;
    check_journal_mode(connection)?;

    let mut statement = connection
        .prepare("SELECT key, value FROM schema_info ORDER BY key")
        .map_err(|error| sqlite_failure(&error, "prepare schema_info query"))?;
    let rows: Vec<(String, String)> = statement
        .query_map([], |row| Ok((row.get(0)?, row.get(1)?)))
        .map_err(|error| sqlite_failure(&error, "query schema_info"))?
        .collect::<Result<Vec<_>, _>>()
        .map_err(|error| sqlite_failure(&error, "read schema_info rows"))?;
    let mut info: BTreeMap<String, String> = BTreeMap::new();
    for (key, value) in rows {
        if info.insert(key.clone(), value).is_some() {
            return Err(MmcfeFailure::data(format!(
                "duplicate schema_info key {key:?}"
            )));
        }
    }
    if info.len() != 3
        || !info.contains_key("format_version")
        || !info.contains_key("app_version")
        || !info.contains_key("generator")
    {
        return Err(MmcfeFailure::data(
            "MMCFE schema_info must contain exactly format_version, app_version, and generator"
                .to_owned(),
        ));
    }
    let version = info.get("format_version").expect("checked");
    if version != FORMAT_VERSION {
        return Err(MmcfeFailure::data(format!(
            "unsupported MMCFE database format_version {version:?}; expected {FORMAT_VERSION}"
        )));
    }
    let mut foreign_keys = connection
        .prepare("PRAGMA foreign_key_check")
        .map_err(|error| sqlite_failure(&error, "prepare foreign_key_check"))?;
    let mut violations = foreign_keys
        .query([])
        .map_err(|error| sqlite_failure(&error, "run foreign_key_check"))?;
    if violations
        .next()
        .map_err(|error| sqlite_failure(&error, "read foreign_key_check"))?
        .is_some()
    {
        return Err(MmcfeFailure::data(
            "MMCFE database has a foreign-key violation".to_owned(),
        ));
    }
    Ok(())
}

fn check_columns(
    connection: &Connection,
    table: &str,
    expected: &[ExpectedColumn],
) -> MmcfeResult<()> {
    let mut statement = connection
        .prepare(&format!("PRAGMA table_info({table})"))
        .map_err(|error| sqlite_failure(&error, "prepare table_info"))?;
    let columns: Vec<(String, String, bool, Option<String>, u32)> = statement
        .query_map([], |row| {
            Ok((
                row.get::<_, String>(1)?,
                row.get::<_, String>(2)?,
                row.get::<_, i64>(3)? != 0,
                row.get::<_, Option<String>>(4)?,
                row.get::<_, i64>(5)? as u32,
            ))
        })
        .map_err(|error| sqlite_failure(&error, "query table_info"))?
        .collect::<Result<Vec<_>, _>>()
        .map_err(|error| sqlite_failure(&error, "read table columns"))?;
    if columns.len() != expected.len() {
        return Err(MmcfeFailure::data(format!(
            "MMCFE table {table} columns do not match the v1 contract"
        )));
    }
    for (actual, expected) in columns.iter().zip(expected) {
        if actual.0 != expected.name
            || !actual.1.eq_ignore_ascii_case(expected.column_type)
            || actual.2 != expected.not_null
            || actual.3.as_deref() != expected.default
            || actual.4 != expected.pk
        {
            return Err(MmcfeFailure::data(format!(
                "MMCFE table {table} column {} does not match the v1 contract",
                expected.name
            )));
        }
    }
    Ok(())
}

fn check_foreign_keys(
    connection: &Connection,
    table: &str,
    expected: &[(&str, &str, &str)],
) -> MmcfeResult<()> {
    let mut statement = connection
        .prepare(&format!("PRAGMA foreign_key_list({table})"))
        .map_err(|error| sqlite_failure(&error, "prepare foreign_key_list"))?;
    let actual: Vec<(String, String, String, String, String, String)> = statement
        .query_map([], |row| {
            Ok((
                row.get::<_, String>(2)?,
                row.get::<_, String>(3)?,
                row.get::<_, String>(4)?,
                row.get::<_, String>(5)?,
                row.get::<_, String>(6)?,
                row.get::<_, String>(7)?,
            ))
        })
        .map_err(|error| sqlite_failure(&error, "query foreign_key_list"))?
        .collect::<Result<Vec<_>, _>>()
        .map_err(|error| sqlite_failure(&error, "read foreign keys"))?;
    if actual.len() != expected.len() {
        return Err(MmcfeFailure::data(format!(
            "MMCFE table {table} foreign keys do not match the v1 contract"
        )));
    }
    for (
        (table_ref, from, to, on_update, on_delete, match_type),
        (want_table, want_from, want_to),
    ) in actual.iter().zip(expected)
    {
        if table_ref != want_table
            || from != want_from
            || to != want_to
            || on_update != "NO ACTION"
            || on_delete != "NO ACTION"
            || match_type != "NONE"
        {
            return Err(MmcfeFailure::data(format!(
                "MMCFE table {table} foreign keys do not match the v1 contract"
            )));
        }
    }
    Ok(())
}

fn check_indexes(
    connection: &Connection,
    table: &str,
    expected: &[(bool, &str, &[&str])],
) -> MmcfeResult<()> {
    let mut statement = connection
        .prepare(&format!("PRAGMA index_list({table})"))
        .map_err(|error| sqlite_failure(&error, "prepare index_list"))?;
    let indexes: Vec<(String, bool, String, bool)> = statement
        .query_map([], |row| {
            Ok((
                row.get::<_, String>(1)?,
                row.get::<_, i64>(2)? != 0,
                row.get::<_, String>(3)?,
                row.get::<_, i64>(4)? != 0,
            ))
        })
        .map_err(|error| sqlite_failure(&error, "query index_list"))?
        .collect::<Result<Vec<_>, _>>()
        .map_err(|error| sqlite_failure(&error, "read indexes"))?;
    if indexes.len() != expected.len() {
        return Err(MmcfeFailure::data(format!(
            "MMCFE table {table} indexes do not match the v1 contract"
        )));
    }
    for ((name, unique, origin, partial), (want_unique, want_origin, want_columns)) in
        indexes.iter().zip(expected)
    {
        if unique != want_unique || origin != want_origin || *partial {
            return Err(MmcfeFailure::data(format!(
                "MMCFE table {table} indexes do not match the v1 contract"
            )));
        }
        let escaped = name.replace('\'', "''");
        let mut info = connection
            .prepare(&format!("PRAGMA index_info('{escaped}')"))
            .map_err(|error| sqlite_failure(&error, "prepare index_info"))?;
        let columns: Vec<String> = info
            .query_map([], |row| row.get::<_, String>(2))
            .map_err(|error| sqlite_failure(&error, "query index_info"))?
            .collect::<Result<Vec<_>, _>>()
            .map_err(|error| sqlite_failure(&error, "read index columns"))?;
        if columns.len() != want_columns.len()
            || columns
                .iter()
                .zip(*want_columns)
                .any(|(actual, expected)| actual != expected)
        {
            return Err(MmcfeFailure::data(format!(
                "MMCFE table {table} indexes do not match the v1 contract"
            )));
        }
    }
    Ok(())
}

fn check_status_check(connection: &Connection) -> MmcfeResult<()> {
    let sql: String = connection
        .query_row(
            "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'mmcfe_runs'",
            [],
            |row| row.get(0),
        )
        .map_err(|error| sqlite_failure(&error, "read mmcfe_runs table SQL"))?;
    let normalized: String = sql
        .chars()
        .filter(|character| !character.is_whitespace())
        .collect::<String>()
        .to_ascii_lowercase();
    if !normalized.contains("check(statusin('running','completed','failed','cancelled'))") {
        return Err(MmcfeFailure::data(
            "MMCFE table mmcfe_runs status CHECK constraint does not match the v1 contract"
                .to_owned(),
        ));
    }
    Ok(())
}

fn check_journal_mode(connection: &Connection) -> MmcfeResult<()> {
    let journal_mode: String = connection
        .query_row("PRAGMA journal_mode", [], |row| row.get(0))
        .map_err(|error| sqlite_failure(&error, "read journal_mode"))?;
    if !journal_mode.eq_ignore_ascii_case("delete") {
        return Err(MmcfeFailure::data(format!(
            "MMCFE database journal_mode {journal_mode:?} is not DELETE"
        )));
    }
    Ok(())
}

fn sqlite_failure(error: &rusqlite::Error, context: &str) -> MmcfeFailure {
    let exit = match error {
        rusqlite::Error::SqliteFailure(code, _) => match code.code {
            rusqlite::ErrorCode::DatabaseBusy
            | rusqlite::ErrorCode::DatabaseLocked
            | rusqlite::ErrorCode::CannotOpen
            | rusqlite::ErrorCode::ReadOnly
            | rusqlite::ErrorCode::PermissionDenied
            | rusqlite::ErrorCode::DiskFull
            | rusqlite::ErrorCode::SystemIoFailure => mocassin_types::ExitCode::IoError,
            rusqlite::ErrorCode::NotADatabase | rusqlite::ErrorCode::DatabaseCorrupt => {
                mocassin_types::ExitCode::ModelError
            }
            _ => mocassin_types::ExitCode::ModelError,
        },
        rusqlite::Error::SqliteSingleThreadedMode | rusqlite::Error::InvalidPath(_) => {
            mocassin_types::ExitCode::IoError
        }
        _ => mocassin_types::ExitCode::ModelError,
    };
    MmcfeFailure {
        exit,
        message: format!("{context}: {error}"),
    }
}

fn now_utc() -> String {
    mocassin_solver::state::format_utc(SystemTime::now())
}

fn sync_dir(path: &Path) -> MmcfeResult<()> {
    #[cfg(unix)]
    {
        let dir = fs::File::open(path).map_err(|error| {
            MmcfeFailure::io(format!("could not open shard directory for fsync: {error}"))
        })?;
        dir.sync_all().map_err(|error| {
            MmcfeFailure::io(format!("could not fsync shard directory: {error}"))
        })?;
    }
    #[cfg(not(unix))]
    let _ = path;
    Ok(())
}

struct TempGuard {
    path: Option<PathBuf>,
}

impl TempGuard {
    fn new(path: PathBuf) -> Self {
        Self { path: Some(path) }
    }
    fn commit(&mut self) {
        self.path = None;
    }
}

impl Drop for TempGuard {
    fn drop(&mut self) {
        if let Some(path) = self.path.take() {
            let _ = fs::remove_file(path);
        }
    }
}

#[cfg(test)]
mod tests {
    use std::path::{Path, PathBuf};
    use std::sync::atomic::{AtomicU64, Ordering};

    use super::{FORMAT_VERSION, MmcfeDb, MmcfeDbClassification, inspect_existing};
    use crate::mmcfe::resume::{MmcfeResume, expected_log_dos};
    use crate::mmcfe::{MmcfeAlphaRow, MmcfeConfig};

    static SEQ: AtomicU64 = AtomicU64::new(0);

    struct TempDir(PathBuf);
    impl TempDir {
        fn new(name: &str) -> Self {
            let path = std::env::temp_dir().join(format!(
                "mocassin-mmcfe-db-{}-{name}-{}",
                std::process::id(),
                SEQ.fetch_add(1, Ordering::Relaxed)
            ));
            std::fs::create_dir_all(&path).expect("temp dir");
            Self(path)
        }
        fn path(&self) -> &Path {
            &self.0
        }
        fn join(&self, name: &str) -> PathBuf {
            self.0.join(name)
        }
    }
    impl Drop for TempDir {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.0);
        }
    }

    fn config() -> MmcfeConfig {
        MmcfeConfig::parse(
            br#"{"histogramSize":4,"histogramRange":2.0,"alphaCount":1,"relaxCycles":1,"logCycles":1}"#,
        )
        .expect("config")
    }

    fn row(config: &MmcfeConfig, alpha_index: u32, cycles: u64) -> MmcfeAlphaRow {
        let alpha = config.alpha_at(u64::from(alpha_index));
        let histogram = vec![cycles, 0, 0, 0];
        let log_dos = expected_log_dos(-1.0, 1.0, alpha, &histogram, 300.0);
        MmcfeAlphaRow {
            alpha_index,
            alpha,
            cycles,
            accepted: 0,
            energy_min_ev: -1.0,
            energy_max_ev: 1.0,
            bin_count: config.histogram_size,
            histogram,
            log_dos,
            underflow: 0,
            overflow: 0,
        }
    }

    fn relax_resume(config: &MmcfeConfig) -> MmcfeResume {
        MmcfeResume {
            format: crate::mmcfe::resume::RESUME_FORMAT.to_owned(),
            format_version: crate::mmcfe::resume::RESUME_FORMAT_VERSION,
            config: config.clone(),
            alpha_index: 0,
            phase: "relax".to_owned(),
            phase_cycles: 0,
            relax_energy_sum_ev: 0.0,
            relax_sample_count: 0,
            histogram_min_ev: 0.0,
            histogram_max_ev: 1.0,
            histogram_bins: vec![0; config.histogram_size as usize],
            underflow: 0,
            overflow: 0,
            log_cycles: 0,
            log_accepted: 0,
            checkpoint_cycles: 0,
            checkpoint_mcs: 0,
        }
    }

    fn completed_resume(config: &MmcfeConfig, row: &MmcfeAlphaRow) -> MmcfeResume {
        MmcfeResume {
            format: crate::mmcfe::resume::RESUME_FORMAT.to_owned(),
            format_version: crate::mmcfe::resume::RESUME_FORMAT_VERSION,
            config: config.clone(),
            alpha_index: 1,
            phase: "log".to_owned(),
            phase_cycles: 1,
            relax_energy_sum_ev: 0.0,
            relax_sample_count: 1,
            histogram_min_ev: -1.0,
            histogram_max_ev: 1.0,
            histogram_bins: row.histogram.clone(),
            underflow: 0,
            overflow: 0,
            log_cycles: 1,
            log_accepted: 0,
            checkpoint_cycles: 2,
            checkpoint_mcs: 0,
        }
    }

    fn create(temp: &TempDir) -> (PathBuf, MmcfeDb) {
        let db = MmcfeDb::create_fresh(
            temp.path(),
            "0002",
            false,
            2,
            &config(),
            &"a".repeat(64),
            "2026-01-01T00:00:00Z",
        )
        .expect("create");
        (temp.join("0002-mmcfe.db"), db)
    }

    #[test]
    fn mmcfe_db_creation_matches_contract_schema_and_schema_info() {
        let temp = TempDir::new("schema");
        let (path, db) = create(&temp);
        drop(db);
        let classification =
            inspect_existing(&path, &config(), 2, &"a".repeat(64), 300.0).expect("inspect");
        assert!(matches!(
            classification,
            MmcfeDbClassification::Run {
                run_id: 1,
                resume: None
            }
        ));
        let connection = rusqlite::Connection::open(&path).expect("open");
        let tables: Vec<String> = {
            let mut statement = connection
                .prepare("SELECT name FROM sqlite_master WHERE type='table' ORDER BY name")
                .expect("prepare");
            statement
                .query_map([], |row| row.get(0))
                .expect("query")
                .collect::<Result<_, _>>()
                .expect("collect")
        };
        assert_eq!(
            tables,
            vec!["mmcfe_alpha", "mmcfe_resume", "mmcfe_runs", "schema_info"]
        );
        let info: Vec<(String, String)> = {
            let mut statement = connection
                .prepare("SELECT key, value FROM schema_info ORDER BY key")
                .expect("prepare");
            statement
                .query_map([], |row| Ok((row.get(0)?, row.get(1)?)))
                .expect("query")
                .collect::<Result<_, _>>()
                .expect("collect")
        };
        assert_eq!(
            info,
            vec![
                (
                    "app_version".to_owned(),
                    env!("CARGO_PKG_VERSION").to_owned()
                ),
                ("format_version".to_owned(), FORMAT_VERSION.to_owned()),
                (
                    "generator".to_owned(),
                    format!("mocassin-sim {}", env!("CARGO_PKG_VERSION"))
                ),
            ]
        );
        let journal: String = connection
            .query_row("PRAGMA journal_mode", [], |row| row.get(0))
            .expect("journal mode");
        assert_eq!(journal.to_ascii_lowercase(), "delete");
        let status: String = connection
            .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
            .expect("run");
        assert_eq!(status, "running");
        assert!(!temp.join("0002-mmcfe.db-wal").exists());
        assert!(!temp.join("0002-mmcfe.db-shm").exists());
    }

    #[test]
    fn mmcfe_db_rejects_future_version_missing_tables_and_unknown_columns() {
        let config = config();
        let seed = "a".repeat(64);
        let temp = TempDir::new("version");
        let (path, db) = create(&temp);
        drop(db);
        rusqlite::Connection::open(&path)
            .expect("open")
            .execute(
                "UPDATE schema_info SET value = '2' WHERE key = 'format_version'",
                [],
            )
            .expect("version");
        let error = inspect_existing(&path, &config, 2, &seed, 300.0).expect_err("future");
        assert_eq!(error.exit, mocassin_types::ExitCode::ModelError);

        let temp = TempDir::new("missing");
        let (path, db) = create(&temp);
        drop(db);
        rusqlite::Connection::open(&path)
            .expect("open")
            .execute_batch("DROP TABLE mmcfe_resume")
            .expect("drop");
        assert_eq!(
            inspect_existing(&path, &config, 2, &seed, 300.0)
                .expect_err("missing table")
                .exit,
            mocassin_types::ExitCode::ModelError
        );

        let temp = TempDir::new("column");
        let (path, db) = create(&temp);
        drop(db);
        rusqlite::Connection::open(&path)
            .expect("open")
            .execute_batch("ALTER TABLE mmcfe_runs ADD COLUMN extra TEXT")
            .expect("alter");
        assert_eq!(
            inspect_existing(&path, &config, 2, &seed, 300.0)
                .expect_err("extra column")
                .exit,
            mocassin_types::ExitCode::ModelError
        );

        let temp = TempDir::new("table");
        let (path, db) = create(&temp);
        drop(db);
        rusqlite::Connection::open(&path)
            .expect("open")
            .execute_batch("CREATE TABLE extra (x TEXT)")
            .expect("extra table");
        assert_eq!(
            inspect_existing(&path, &config, 2, &seed, 300.0)
                .expect_err("unknown table")
                .exit,
            mocassin_types::ExitCode::ModelError
        );
    }

    #[test]
    fn mmcfe_db_round_trips_run_alpha_rows_histogram_log_dos_and_resume() {
        let config = config();
        let seed = "a".repeat(64);
        let temp = TempDir::new("round-trip");
        let (path, mut db) = create(&temp);
        let alpha0 = row(&config, 0, 1);
        let alpha1 = row(&config, 1, 1);
        let resume = completed_resume(&config, &alpha1);
        db.commit_checkpoint(
            &[alpha0.clone(), alpha1.clone()],
            Some(&resume),
            "completed",
            Some("2026-01-01T00:00:01Z"),
            None,
        )
        .expect("commit");
        drop(db);
        let connection = rusqlite::Connection::open(&path).expect("open");
        let (histogram_bytes, log_dos_bytes): (Vec<u8>, Vec<u8>) = connection
            .query_row(
                "SELECT histogram, log_dos FROM mmcfe_alpha WHERE alpha_index = 1",
                [],
                |row| Ok((row.get(0)?, row.get(1)?)),
            )
            .expect("row");
        let histogram: Vec<u64> = rmp_serde::from_slice(&histogram_bytes).expect("histogram");
        let log_dos: Vec<f64> = rmp_serde::from_slice(&log_dos_bytes).expect("log_dos");
        assert_eq!(histogram, alpha1.histogram);
        assert_eq!(log_dos, alpha1.log_dos);
        let classification = inspect_existing(&path, &config, 2, &seed, 300.0).expect("inspect");
        assert!(matches!(classification, MmcfeDbClassification::Completed));
        let status: String = connection
            .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
            .expect("status");
        assert_eq!(status, "completed");
    }

    #[test]
    fn mmcfe_db_transaction_rolls_back_alpha_and_resume_on_failure() {
        let config = config();
        let temp = TempDir::new("rollback");
        let (path, mut db) = create(&temp);
        let raw = rusqlite::Connection::open(&path).expect("raw");
        raw.execute_batch(
            "CREATE TRIGGER fail_alpha BEFORE INSERT ON mmcfe_alpha BEGIN SELECT RAISE(ABORT, 'boom'); END;",
        )
        .expect("trigger");
        let alpha = row(&config, 0, 1);
        let resume = relax_resume(&config);
        let error = db
            .commit_checkpoint(
                &[alpha],
                Some(&resume),
                "completed",
                Some("2026-01-01T00:00:01Z"),
                None,
            )
            .expect_err("trigger failure");
        assert_eq!(error.exit, mocassin_types::ExitCode::ModelError);
        drop(raw);
        let connection = rusqlite::Connection::open(&path).expect("open");
        let alphas: i64 = connection
            .query_row("SELECT COUNT(*) FROM mmcfe_alpha", [], |row| row.get(0))
            .expect("alpha count");
        let resumes: i64 = connection
            .query_row("SELECT COUNT(*) FROM mmcfe_resume", [], |row| row.get(0))
            .expect("resume count");
        let status: String = connection
            .query_row("SELECT status FROM mmcfe_runs", [], |row| row.get(0))
            .expect("status");
        assert_eq!(alphas, 0);
        assert_eq!(resumes, 0);
        assert_eq!(status, "running");
    }

    #[test]
    fn mmcfe_db_rejects_wrong_job_id_invalid_status_bad_blob_lengths_and_hash_mismatch() {
        let config = config();
        let seed = "a".repeat(64);
        let make = |name: &str| {
            let temp = TempDir::new(name);
            let (path, mut db) = create(&temp);
            let alpha = row(&config, 0, 1);
            let resume = relax_resume(&config);
            db.commit_checkpoint(&[alpha], Some(&resume), "running", None, None)
                .expect("commit");
            drop(db);
            (temp, path)
        };
        let (_temp, path) = make("wrong-job");
        rusqlite::Connection::open(&path)
            .expect("open")
            .execute("UPDATE mmcfe_runs SET job_id = 99", [])
            .expect("job");
        assert_eq!(
            inspect_existing(&path, &config, 2, &seed, 300.0)
                .expect_err("job")
                .exit,
            mocassin_types::ExitCode::ModelError
        );

        let (_temp, path) = make("bad-status");
        let connection = rusqlite::Connection::open(&path).expect("open");
        connection
            .execute_batch(
                "PRAGMA ignore_check_constraints = ON; UPDATE mmcfe_runs SET status = 'bogus';",
            )
            .expect("status");
        drop(connection);
        assert_eq!(
            inspect_existing(&path, &config, 2, &seed, 300.0)
                .expect_err("status")
                .exit,
            mocassin_types::ExitCode::ModelError
        );

        let (_temp, path) = make("bad-blob");
        rusqlite::Connection::open(&path)
            .expect("open")
            .execute("UPDATE mmcfe_alpha SET histogram = X'9101'", [])
            .expect("blob");
        assert_eq!(
            inspect_existing(&path, &config, 2, &seed, 300.0)
                .expect_err("blob length")
                .exit,
            mocassin_types::ExitCode::ModelError
        );

        let (_temp, path) = make("bad-hash");
        rusqlite::Connection::open(&path)
            .expect("open")
            .execute(
                "UPDATE mmcfe_resume SET state_sha256 = ?1",
                [&"0".repeat(64)],
            )
            .expect("hash");
        assert_eq!(
            inspect_existing(&path, &config, 2, &seed, 300.0)
                .expect_err("hash")
                .exit,
            mocassin_types::ExitCode::ModelError
        );
    }

    #[cfg(unix)]
    #[test]
    fn mmcfe_db_rejects_a_symlinked_database_path() {
        use std::os::unix::fs::symlink;
        let temp = TempDir::new("symlink");
        let target = temp.join("target.db");
        std::fs::write(&target, b"not a db").expect("target");
        let link = temp.join("0002-mmcfe.db");
        symlink(&target, &link).expect("symlink");
        let error = inspect_existing(&link, &config(), 2, &"a".repeat(64), 300.0)
            .expect_err("symlink rejected");
        assert_eq!(error.exit, mocassin_types::ExitCode::IoError);
        assert_eq!(std::fs::read(&target).expect("target bytes"), b"not a db");
    }

    #[test]
    fn mmcfe_db_creation_leaves_no_temp_or_partial_file_on_failure() {
        let temp = TempDir::new("cleanup");
        let blocking = temp.join("0002-mmcfe.db");
        std::fs::create_dir(&blocking).expect("blocking directory");
        let error = match MmcfeDb::create_fresh(
            temp.path(),
            "0002",
            false,
            2,
            &config(),
            &"a".repeat(64),
            "2026-01-01T00:00:00Z",
        ) {
            Ok(_) => panic!("existing path must fail"),
            Err(error) => error,
        };
        assert!(matches!(
            error.exit,
            mocassin_types::ExitCode::ModelError | mocassin_types::ExitCode::IoError
        ));
        let entries: Vec<String> = std::fs::read_dir(temp.path())
            .expect("read dir")
            .filter_map(|entry| entry.ok())
            .map(|entry| entry.file_name().to_string_lossy().into_owned())
            .collect();
        assert_eq!(entries, vec!["0002-mmcfe.db"]);

        #[cfg(unix)]
        {
            use std::os::unix::fs::PermissionsExt;
            let read_only = TempDir::new("cleanup-ro");
            let mut permissions = std::fs::metadata(read_only.path())
                .expect("metadata")
                .permissions();
            permissions.set_mode(0o500);
            std::fs::set_permissions(read_only.path(), permissions).expect("chmod");
            let result = MmcfeDb::create_fresh(
                read_only.path(),
                "0002",
                false,
                2,
                &config(),
                &"a".repeat(64),
                "2026-01-01T00:00:00Z",
            );
            let mut permissions = std::fs::metadata(read_only.path())
                .expect("metadata")
                .permissions();
            permissions.set_mode(0o700);
            std::fs::set_permissions(read_only.path(), permissions).expect("chmod");
            assert!(result.is_err());
            let entries: Vec<String> = std::fs::read_dir(read_only.path())
                .expect("read dir")
                .filter_map(|entry| entry.ok())
                .map(|entry| entry.file_name().to_string_lossy().into_owned())
                .collect();
            assert!(entries.is_empty(), "{entries:?}");
        }
    }

    #[test]
    fn mmcfe_db_rejects_mismatched_schema_with_matching_column_names() {
        fn tampered_db(temp: &TempDir, name: &str, ddl: &str, wal: bool) -> PathBuf {
            let path = temp.join(name);
            let connection = rusqlite::Connection::open(&path).expect("open tampered db");
            connection
                .execute_batch("PRAGMA journal_mode = DELETE; PRAGMA foreign_keys = ON;")
                .expect("pragmas");
            connection.execute_batch(ddl).expect("tampered schema");
            connection
                .execute(
                    "INSERT INTO schema_info (key, value) VALUES ('format_version', '1')",
                    [],
                )
                .expect("version");
            connection
                .execute(
                    "INSERT INTO schema_info (key, value) VALUES ('app_version', '0.1.0')",
                    [],
                )
                .expect("app");
            connection
                .execute(
                    "INSERT INTO schema_info (key, value) VALUES ('generator', 'mocassin-sim 0.1.0')",
                    [],
                )
                .expect("generator");
            if wal {
                let _: String = connection
                    .query_row("PRAGMA journal_mode = WAL", [], |row| row.get(0))
                    .expect("wal");
            }
            drop(connection);
            path
        }

        let base = super::DDL;
        let mut variants: Vec<(&str, String, bool)> = vec![
            (
                "wrong_type",
                base.replace(
                    "alpha_min       REAL NOT NULL,",
                    "alpha_min       TEXT NOT NULL,",
                ),
                false,
            ),
            (
                "wrong_default",
                base.replace("DEFAULT 'total'", "DEFAULT 'other'"),
                false,
            ),
            (
                "missing_unique",
                base.replace(",\n    UNIQUE (job_id, variant)", ""),
                false,
            ),
            (
                "missing_check",
                base.replace(
                    " CHECK (status IN ('running','completed','failed','cancelled'))",
                    "",
                ),
                false,
            ),
            (
                "missing_fk",
                base.replace(
                    "    run_id          INTEGER PRIMARY KEY REFERENCES mmcfe_runs(run_id),",
                    "    run_id          INTEGER PRIMARY KEY,",
                ),
                false,
            ),
            (
                "missing_pk",
                base.replace(
                    "    updated_utc     TEXT NOT NULL,\n    PRIMARY KEY (run_id, alpha_index)",
                    "    updated_utc     TEXT NOT NULL",
                ),
                false,
            ),
            (
                "wrong_nullability",
                base.replace("completed_utc   TEXT,", "completed_utc   TEXT NOT NULL,"),
                false,
            ),
            ("journal_wal", base.to_owned(), true),
        ];
        for (name, ddl, wal) in variants.drain(..) {
            if !wal {
                assert_ne!(ddl, base, "{name}");
            }
            let temp = TempDir::new(name);
            let path = tampered_db(&temp, "0002-mmcfe.db", &ddl, wal);
            let error =
                inspect_existing(&path, &config(), 2, &"a".repeat(64), 300.0).expect_err(name);
            assert_eq!(
                error.exit,
                mocassin_types::ExitCode::ModelError,
                "{name}: {error:?}"
            );
        }
    }
}
