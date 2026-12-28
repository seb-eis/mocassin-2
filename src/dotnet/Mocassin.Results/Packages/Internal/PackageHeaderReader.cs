// SPDX-License-Identifier: MIT

using System.Globalization;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts.Packages;
using Mocassin.Results.Diagnostics;

namespace Mocassin.Results.Packages.Internal;

/// <summary>
/// Lightweight, read-only package header reader used by <see cref="ResultPackage"/>.
/// </summary>
internal static class PackageHeaderReader
{
    public static async Task<PackageHeader> ReadAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path) || Directory.Exists(path))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.UnreadableDatabase,
                $"The package '{path}' does not exist or is not a file.",
                path: path);
        }

        if (File.Exists(path + "-wal") || File.Exists(path + "-shm"))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.NotImmutable,
                $"The package '{path}' has a -wal/-shm sidecar; published packages must be immutable.",
                path: path);
        }

        await using var connection = PackageSchemaReader.OpenReadOnly(path);
        try
        {
            await PackageSchemaReader.ValidateRequiredElementsAsync(connection, path, cancellationToken)
                .ConfigureAwait(false);
            var schema = await PackageSchemaReader.ReadSchemaInfoAsync(connection, path, cancellationToken)
                .ConfigureAwait(false);
            var models = await CountAsync(connection, "models", cancellationToken).ConfigureAwait(false);
            var lattices = await CountAsync(connection, "lattices", cancellationToken).ConfigureAwait(false);
            var jobs = await CountAsync(connection, "jobs", cancellationToken).ConfigureAwait(false);
            var maxJobId = Convert.ToInt32(
                await PackageSchemaReader.ScalarAsync(
                    connection,
                    "SELECT COALESCE(MAX(job_id), 0) FROM jobs;",
                    cancellationToken).ConfigureAwait(false),
                CultureInfo.InvariantCulture);
            var journalMode = Convert.ToString(
                await PackageSchemaReader.ScalarAsync(connection, "PRAGMA journal_mode;", cancellationToken)
                    .ConfigureAwait(false),
                CultureInfo.InvariantCulture) ?? string.Empty;
            if (!string.Equals(journalMode, "delete", StringComparison.OrdinalIgnoreCase))
            {
                throw new ResultsException(
                    PackageDiagnosticCodes.NotImmutable,
                    $"The package journal_mode is '{journalMode}'; published packages must use DELETE.",
                    path: path);
            }

            return new PackageHeader(schema, models, lattices, jobs, maxJobId);
        }
        catch (SqliteException exception)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.MissingSchemaElement,
                $"The package schema could not be read: {exception.Message}",
                path: path,
                innerException: exception);
        }
    }

    private static async Task<int> CountAsync(
        SqliteConnection connection,
        string table,
        CancellationToken cancellationToken) =>
        checked((int)Convert.ToInt64(
            await PackageSchemaReader.ScalarAsync(connection, $"SELECT COUNT(*) FROM {table};", cancellationToken)
                .ConfigureAwait(false),
            CultureInfo.InvariantCulture));
}
