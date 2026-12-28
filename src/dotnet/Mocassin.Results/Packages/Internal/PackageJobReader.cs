// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts;
using Mocassin.Contracts.Packages;

namespace Mocassin.Results.Packages.Internal;

/// <summary>
/// Reads the denormalized <c>jobs</c> columns read-only with bounded paging.
/// </summary>
internal static class PackageJobReader
{
    private static readonly string[] requiredJobColumns =
    [
        "job_id",
        "kind",
        "collection_name",
        "config_name",
        "temperature_k",
        "lattice_a",
        "lattice_b",
        "lattice_c",
        "doping_info",
    ];

    /// <summary>
    /// Reads one bounded page of job rows.
    /// </summary>
    public static async Task<PackageJobPage> ReadAsync(
        string path,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new InvalidDataException($"The package '{path}' does not exist.");
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();

        await using var connection = new SqliteConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, "PRAGMA query_only = ON;", cancellationToken).ConfigureAwait(false);
            var applicationId = Convert.ToInt64(
                await ExecuteScalarAsync(connection, "PRAGMA application_id;", cancellationToken).ConfigureAwait(false),
                CultureInfo.InvariantCulture);
            var userVersion = Convert.ToInt64(
                await ExecuteScalarAsync(connection, "PRAGMA user_version;", cancellationToken).ConfigureAwait(false),
                CultureInfo.InvariantCulture);
            if (applicationId != PackageFormatConstants.ApplicationId
                || userVersion != ContractVersions.PackageFormatVersion)
            {
                throw new InvalidDataException(
                    "The package application_id or user_version is missing or unsupported.");
            }

            var columns = await ReadColumnsAsync(connection, cancellationToken).ConfigureAwait(false);
            if (requiredJobColumns.Any(column => !columns.Contains(column, StringComparer.Ordinal)))
            {
                throw new InvalidDataException("The package jobs table is missing required columns.");
            }

            var total = checked((int)Convert.ToInt64(
                await ExecuteScalarAsync(connection, "SELECT COUNT(*) FROM jobs;", cancellationToken)
                    .ConfigureAwait(false),
                CultureInfo.InvariantCulture));

            var rows = ImmutableArray.CreateBuilder<PackageJobInfo>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    """
                    SELECT job_id, kind, collection_name, config_name, temperature_k,
                           lattice_a, lattice_b, lattice_c, doping_info
                    FROM jobs
                    ORDER BY job_id ASC
                    LIMIT $limit OFFSET $offset;
                    """;
                command.Parameters.AddWithValue("$limit", count);
                command.Parameters.AddWithValue("$offset", offset);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    rows.Add(new PackageJobInfo(
                        reader.GetInt32(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.GetDouble(4),
                        reader.GetInt32(5),
                        reader.GetInt32(6),
                        reader.GetInt32(7),
                        reader.GetString(8)));
                }
            }

            return new PackageJobPage(offset, total, rows.ToImmutable());
        }
        catch (SqliteException exception)
        {
            throw new InvalidDataException($"The package jobs cannot be read: {exception.Message}", exception);
        }
    }

    private static async Task<ImmutableArray<string>> ReadColumnsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var columns = ImmutableArray.CreateBuilder<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(jobs);";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            columns.Add(reader.GetString(1));
        }

        return columns.ToImmutable();
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<object?> ExecuteScalarAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }
}
