// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts;
using Mocassin.Contracts.Packages;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Store.Internal;

namespace Mocassin.Results.Packages.Internal;

/// <summary>
/// Shared lightweight required-schema checks for read-only package access.
/// </summary>
internal static class PackageSchemaReader
{
    private static readonly string[] requiredTables = ["jobs", "lattices", "models", "schema_info"];
    private static readonly string[] requiredIndices = ["ix_jobs_collection", "ix_jobs_temperature"];
    private static readonly string[] schemaInfoKeys =
    [
        "format_version", "app_version", "created_utc", "project_id", "generator", "job_selection",
        "symmetry_contract_version", "space_group_data_version", "space_group_data_sha256",
    ];

    private static readonly string[] nonEmptySchemaInfoKeys =
    [
        "app_version", "generator", "job_selection", "symmetry_contract_version",
        "space_group_data_version", "space_group_data_sha256",
    ];

    private static readonly string[] jobColumns =
    [
        "job_id", "model_id", "lattice_id", "kind", "collection_name", "config_name",
        "collection_index", "config_index", "job_index", "temperature_k", "electric_field_vm",
        "target_mcsp", "write_out_count", "pre_run_mcsp", "time_limit_s", "min_success_rate",
        "lattice_a", "lattice_b", "lattice_c", "doping_info", "flags", "seed", "payload", "created_utc",
    ];

    public static void EnsureImmutableOpenPreflight(string path)
    {
        if (File.Exists(path + "-wal") || File.Exists(path + "-shm"))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.NotImmutable,
                $"The package '{path}' has a -wal/-shm sidecar; published packages must be immutable.",
                path: path);
        }

        if (File.Exists(path + "-journal"))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.NotImmutable,
                $"The package '{path}' has a -journal sidecar (non-DELETE journal mode); published packages must use DELETE.",
                path: path);
        }

        if (SqliteFileProbe.HasWalHeader(path))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.NotImmutable,
                $"The package journal_mode is WAL; published packages must use DELETE.",
                path: path);
        }
    }

    public static SqliteConnection OpenReadOnly(string path)
    {
        EnsureImmutableOpenPreflight(path);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString());
        try
        {
            connection.Open();
        }
        catch (SqliteException exception)
        {
            connection.Dispose();
            throw new ResultsException(
                PackageDiagnosticCodes.UnreadableDatabase,
                $"The package is not a readable SQLite database: {exception.Message}",
                path: path,
                innerException: exception);
        }

        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA query_only = ON; PRAGMA foreign_keys = ON;";
        command.ExecuteNonQuery();
        return connection;
    }

    public static async Task ValidateRequiredElementsAsync(
        SqliteConnection connection,
        string path,
        CancellationToken cancellationToken)
    {
        var applicationId = Convert.ToInt64(
            await ScalarAsync(connection, "PRAGMA application_id;", cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture);
        var userVersion = Convert.ToInt64(
            await ScalarAsync(connection, "PRAGMA user_version;", cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture);
        if (applicationId != PackageFormatConstants.ApplicationId ||
            userVersion != ContractVersions.PackageFormatVersion)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.UnsupportedSchema,
                "The package application_id or user_version is missing or unsupported.",
                path: path);
        }

        var tables = await QueryStringsAsync(
            connection,
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;",
            cancellationToken).ConfigureAwait(false);
        var missingTables = requiredTables.Where(table => !tables.Contains(table, StringComparer.Ordinal)).ToArray();
        if (missingTables.Length > 0)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.MissingSchemaElement,
                $"The package is missing required table(s): {string.Join(", ", missingTables)}.",
                path: path);
        }

        var indices = await QueryStringsAsync(
            connection,
            "SELECT name FROM sqlite_master WHERE type = 'index' AND name NOT LIKE 'sqlite_autoindex%' ORDER BY name;",
            cancellationToken).ConfigureAwait(false);
        var missingIndices = requiredIndices.Where(index => !indices.Contains(index, StringComparer.Ordinal)).ToArray();
        if (missingIndices.Length > 0)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.MissingSchemaElement,
                $"The package is missing required index(es): {string.Join(", ", missingIndices)}.",
                path: path);
        }

        var missingColumns = new List<string>();
        await CheckColumnsAsync(connection, "schema_info", ["key", "value"], missingColumns, cancellationToken).ConfigureAwait(false);
        await CheckColumnsAsync(connection, "models", ["model_id", "signature", "format_version", "payload"], missingColumns, cancellationToken).ConfigureAwait(false);
        await CheckColumnsAsync(connection, "lattices", ["lattice_id", "signature", "format_version", "payload"], missingColumns, cancellationToken).ConfigureAwait(false);
        await CheckColumnsAsync(connection, "jobs", jobColumns, missingColumns, cancellationToken).ConfigureAwait(false);
        if (missingColumns.Count > 0)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.MissingSchemaElement,
                $"The package is missing required column(s): {string.Join(", ", missingColumns)}.",
                path: path);
        }
    }

    public static async Task<PackageSchemaInfo> ReadSchemaInfoAsync(
        SqliteConnection connection,
        string path,
        CancellationToken cancellationToken)
    {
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

        var missing = schemaInfoKeys.Where(key => !values.ContainsKey(key)).ToArray();
        if (missing.Length > 0)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.MissingSchemaElement,
                $"The package is missing schema_info key(s): {string.Join(", ", missing)}.",
                path: path);
        }

        if (!int.TryParse(values["format_version"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var formatVersion) ||
            formatVersion != ContractVersions.PackageFormatVersion)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.UnsupportedSchema,
                "schema_info.format_version is missing or unsupported.",
                path: path);
        }

        if (!Guid.TryParse(values["project_id"], out var projectId))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.MissingSchemaElement,
                "schema_info.project_id is not a GUID.",
                path: path);
        }

        if (!DateTimeOffset.TryParse(
                values["created_utc"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var createdUtc))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.MissingSchemaElement,
                "schema_info.created_utc is not a timestamp.",
                path: path);
        }

        if (nonEmptySchemaInfoKeys.Any(key => string.IsNullOrWhiteSpace(values[key])))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.MissingSchemaElement,
                "schema_info contains an empty required value.",
                path: path);
        }

        return new PackageSchemaInfo(
            formatVersion,
            values["app_version"],
            createdUtc,
            projectId,
            values["generator"],
            values["job_selection"],
            values["symmetry_contract_version"],
            values["space_group_data_version"],
            values["space_group_data_sha256"]);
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

    private static async Task CheckColumnsAsync(
        SqliteConnection connection,
        string table,
        IReadOnlyList<string> required,
        List<string> missing,
        CancellationToken cancellationToken)
    {
        var columns = await QueryStringsAsync(
            connection,
            $"SELECT name FROM pragma_table_info('{table}');",
            cancellationToken).ConfigureAwait(false);
        foreach (var column in required)
        {
            if (!columns.Contains(column, StringComparer.Ordinal))
            {
                missing.Add($"{table}.{column}");
            }
        }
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

/// <summary>
/// The lightweight header data read without decoding any package payload.
/// </summary>
internal sealed record PackageHeader(
    PackageSchemaInfo Schema,
    int ModelCount,
    int LatticeCount,
    int JobCount,
    int MaxJobId);
