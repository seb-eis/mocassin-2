// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts.Results;
using Mocassin.Results.Diagnostics;

namespace Mocassin.Results.Store.Internal;

/// <summary>
/// The exact <c>.msr</c> v1 schema, validation, and schema_info helpers.
/// </summary>
internal static class ResultsStoreSchema
{
    public const int CurrentFormatVersion = 1;

    public static readonly string[] SchemaInfoKeys =
    [
        "format_version", "app_version", "created_utc", "last_collected_utc", "generator",
        "package_signature", "package_format_version",
    ];

    public const string CreateSql = """
        PRAGMA journal_mode = DELETE;
        PRAGMA foreign_keys = ON;
        CREATE TABLE schema_info (
            key   TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        CREATE TABLE results (
            job_id              INTEGER PRIMARY KEY,
            status              TEXT NOT NULL CHECK (status IN
                                  ('pending','running','completed','failed','cancelled','aborted')),
            exit_code           INTEGER,
            started_utc         TEXT,
            completed_utc       TEXT,
            wall_time_s         REAL,
            stdout              TEXT,
            run_state_storage   TEXT NOT NULL DEFAULT 'embedded'
                                  CHECK (run_state_storage IN ('embedded','external')),
            run_state           BLOB,
            run_state_path      TEXT,
            prerun_state_storage TEXT NOT NULL DEFAULT 'embedded'
                                  CHECK (prerun_state_storage IN ('embedded','external')),
            prerun_state        BLOB,
            prerun_state_path   TEXT,
            run_state_sha256    TEXT,
            prerun_state_sha256 TEXT,
            error_message       TEXT,
            updated_utc         TEXT NOT NULL
        );
        CREATE INDEX ix_results_status ON results(status);
        """;

    public static SqliteConnection OpenReadOnly(string path)
    {
        if (File.Exists(path + "-wal") || File.Exists(path + "-shm"))
        {
            throw StoreError($"The results store '{path}' has a -wal/-shm sidecar; published stores use DELETE mode.", path);
        }

        if (File.Exists(path + "-journal"))
        {
            throw StoreError(
                $"The results store '{path}' has a -journal sidecar (non-DELETE journal mode); published stores use DELETE mode.",
                path);
        }

        if (SqliteFileProbe.HasWalHeader(path))
        {
            throw StoreError(
                $"The results store '{path}' journal_mode is WAL; published stores must use DELETE mode.", path);
        }

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString());
        connection.Open();
        using var queryOnly = connection.CreateCommand();
        queryOnly.CommandText = "PRAGMA query_only = ON; PRAGMA foreign_keys = ON;";
        queryOnly.ExecuteNonQuery();
        using var journal = connection.CreateCommand();
        journal.CommandText = "PRAGMA journal_mode;";
        var journalMode = Convert.ToString(journal.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
        if (!string.Equals(journalMode, "delete", StringComparison.OrdinalIgnoreCase))
        {
            connection.Dispose();
            throw StoreError(
                $"The results store '{path}' journal_mode is '{journalMode}'; published stores must use DELETE mode.",
                path);
        }

        return connection;
    }

    public static async Task<ResultsStoreHeader> ReadHeaderAsync(
        SqliteConnection connection,
        string path,
        CancellationToken cancellationToken)
    {
        if (File.Exists(path + "-wal") || File.Exists(path + "-shm"))
        {
            throw StoreError($"The results store '{path}' has a -wal/-shm sidecar; published stores use DELETE mode.", path);
        }

        if (File.Exists(path + "-journal"))
        {
            throw StoreError(
                $"The results store '{path}' has a -journal sidecar (non-DELETE journal mode); published stores use DELETE mode.",
                path);
        }

        if (SqliteFileProbe.HasWalHeader(path))
        {
            throw StoreError(
                $"The results store '{path}' journal_mode is WAL; published stores must use DELETE mode.", path);
        }

        var journalMode = Convert.ToString(
            await ScalarAsync(connection, "PRAGMA journal_mode;", cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture) ?? string.Empty;
        if (!string.Equals(journalMode, "delete", StringComparison.OrdinalIgnoreCase))
        {
            throw StoreError(
                $"The results store '{path}' journal_mode is '{journalMode}'; published stores must use DELETE mode.",
                path);
        }

        await CheckRequiredSchemaAsync(connection, path, cancellationToken).ConfigureAwait(false);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT key, value FROM schema_info;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                values[reader.GetString(0)] = reader.GetString(1);
            }
        }

        foreach (var key in SchemaInfoKeys)
        {
            if (!values.ContainsKey(key))
            {
                throw StoreError($"The results store is missing schema_info key '{key}'.", path);
            }
        }

        if (!int.TryParse(values["format_version"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var version) ||
            version != CurrentFormatVersion)
        {
            throw StoreError(
                $"The results store format_version '{values["format_version"]}' is missing or unsupported.", path);
        }

        if (!DateTimeOffset.TryParse(
                values["created_utc"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var createdUtc))
        {
            throw StoreError("The results store created_utc is not a timestamp.", path);
        }

        if (!DateTimeOffset.TryParse(
                values["last_collected_utc"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var lastCollectedUtc))
        {
            throw StoreError("The results store last_collected_utc is not a timestamp.", path);
        }

        if (!int.TryParse(
                values["package_format_version"],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var packageFormatVersion))
        {
            throw StoreError("The results store package_format_version is not an integer.", path);
        }

        if (string.IsNullOrWhiteSpace(values["package_signature"]) ||
            string.IsNullOrWhiteSpace(values["app_version"]) ||
            string.IsNullOrWhiteSpace(values["generator"]))
        {
            throw StoreError("The results store contains an empty required schema_info value.", path);
        }

        var count = checked((int)Convert.ToInt64(
            await ScalarAsync(connection, "SELECT COUNT(*) FROM results;", cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture));
        return new ResultsStoreHeader(
            version,
            values["app_version"],
            createdUtc,
            lastCollectedUtc,
            values["generator"],
            values["package_signature"],
            packageFormatVersion,
            count);
    }

    public static async Task CheckRequiredSchemaAsync(
        SqliteConnection connection,
        string path,
        CancellationToken cancellationToken)
    {
        var tables = await QueryStringsAsync(
            connection,
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;",
            cancellationToken).ConfigureAwait(false);
        if (!tables.Contains("schema_info", StringComparer.Ordinal) ||
            !tables.Contains("results", StringComparer.Ordinal))
        {
            throw StoreError("The results store is missing the schema_info or results table.", path);
        }

        var jobColumns = await ColumnsAsync(connection, "results", cancellationToken).ConfigureAwait(false);
        string[] required =
        [
            "job_id", "status", "exit_code", "started_utc", "completed_utc", "wall_time_s", "stdout",
            "run_state_storage", "run_state", "run_state_path", "prerun_state_storage", "prerun_state",
            "prerun_state_path", "run_state_sha256", "prerun_state_sha256", "error_message", "updated_utc",
        ];
        var missing = required.Where(column => !jobColumns.Contains(column, StringComparer.Ordinal)).ToArray();
        if (missing.Length > 0)
        {
            throw StoreError($"The results table is missing columns: {string.Join(", ", missing)}.", path);
        }

        var indexes = await QueryStringsAsync(
            connection,
            "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'results';",
            cancellationToken).ConfigureAwait(false);
        if (!indexes.Contains("ix_results_status", StringComparer.Ordinal))
        {
            throw StoreError("The results store is missing index ix_results_status.", path);
        }

        var infoColumns = await ColumnsAsync(connection, "schema_info", cancellationToken).ConfigureAwait(false);
        if (!infoColumns.Contains("key", StringComparer.Ordinal) || !infoColumns.Contains("value", StringComparer.Ordinal))
        {
            throw StoreError("The schema_info table is missing key/value columns.", path);
        }
    }

    public static ResultsException StoreError(string message, string path, string code = ResultsDiagnosticCodes.ResultsStoreSchema) =>
        new(code, message, path: path);

    private static async Task<ImmutableArray<string>> ColumnsAsync(
        SqliteConnection connection,
        string table,
        CancellationToken cancellationToken)
    {
        var builder = System.Collections.Immutable.ImmutableArray.CreateBuilder<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            builder.Add(reader.GetString(1));
        }

        return builder.ToImmutable();
    }

    public static async Task<object?> ScalarAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<List<string>> QueryStringsAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        var values = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}

internal sealed record ResultsStoreHeader(
    int FormatVersion,
    string AppVersion,
    DateTimeOffset CreatedUtc,
    DateTimeOffset LastCollectedUtc,
    string Generator,
    string PackageSignature,
    int PackageFormatVersion,
    int ResultCount);
