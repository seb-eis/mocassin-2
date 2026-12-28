// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts.Results;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;
using Mocassin.Results.State;

namespace Mocassin.Results.Store.Internal;

/// <summary>
/// Read-only metadata and state loading over a validated <c>.msr</c> store.
/// </summary>
internal static class ResultsStoreAccess
{
    public static async Task<ResultsStoreHeader> ValidateBindingAsync(
        string resultsPath,
        string packagePath,
        string packageSignature,
        int packageFormatVersion,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(resultsPath) || Directory.Exists(resultsPath))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ResultsStoreSchema,
                $"The results store '{resultsPath}' does not exist or is not a file.",
                path: resultsPath);
        }

        try
        {
            await using var connection = ResultsStoreSchema.OpenReadOnly(resultsPath);
            var header = await ResultsStoreSchema.ReadHeaderAsync(connection, resultsPath, cancellationToken)
                .ConfigureAwait(false);
            if (!string.Equals(header.PackageSignature, packageSignature, StringComparison.OrdinalIgnoreCase) ||
                header.PackageFormatVersion != packageFormatVersion)
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.ResultsPackageBinding,
                    $"The results store '{resultsPath}' is bound to package signature '{header.PackageSignature}' " +
                    $"(version {header.PackageFormatVersion}), not package '{packagePath}' (version {packageFormatVersion}).",
                    path: resultsPath);
            }

            return header;
        }
        catch (SqliteException exception)
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ResultsStoreSchema,
                $"The results store '{resultsPath}' is malformed or unreadable: {exception.Message}",
                path: resultsPath,
                innerException: exception);
        }
    }

    public static async Task<Dictionary<int, ResultMetadataRow>> ReadMetadataRowsAsync(
        string resultsPath,
        CancellationToken cancellationToken)
    {
        var rows = new Dictionary<int, ResultMetadataRow>();
        await using var connection = ResultsStoreSchema.OpenReadOnly(resultsPath);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT job_id, status, exit_code, started_utc, completed_utc, wall_time_s, error_message,
                   run_state_storage, run_state_path, run_state_sha256, length(run_state),
                   prerun_state_storage, prerun_state_path, prerun_state_sha256, length(prerun_state),
                   updated_utc
            FROM results ORDER BY job_id;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var jobId = reader.GetInt32(0);
            var statusText = reader.GetString(1);
            if (!ResultStatusValues.TryParse(statusText, out var status))
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.ResultsStoreSchema,
                    $"Result row {jobId} has unknown status '{statusText}'.",
                    jobId,
                    resultsPath);
            }

            DateTimeOffset? started = reader.IsDBNull(3) ? null : ParseTimestamp(reader.GetString(3), resultsPath, jobId);
            DateTimeOffset? completed = reader.IsDBNull(4) ? null : ParseTimestamp(reader.GetString(4), resultsPath, jobId);
            var updated = ParseTimestamp(reader.GetString(15), resultsPath, jobId);
            rows[jobId] = new ResultMetadataRow(
                jobId,
                status,
                reader.IsDBNull(2) ? null : reader.GetInt32(2),
                started,
                completed,
                reader.IsDBNull(5) ? null : reader.GetDouble(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetInt64(10),
                reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.IsDBNull(13) ? null : reader.GetString(13),
                reader.IsDBNull(14) ? null : reader.GetInt64(14),
                updated);
        }

        return rows;
    }

    public static async Task<ResultMetadataRow?> ReadMetadataRowAsync(
        string resultsPath,
        int jobId,
        CancellationToken cancellationToken)
    {
        await using var connection = ResultsStoreSchema.OpenReadOnly(resultsPath);
        return await ReadMetadataRowAsync(connection, resultsPath, jobId, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<ResultMetadataRow?> ReadMetadataRowAsync(
        SqliteConnection connection,
        string resultsPath,
        int jobId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT job_id, status, exit_code, started_utc, completed_utc, wall_time_s, error_message,
                   run_state_storage, run_state_path, run_state_sha256, length(run_state),
                   prerun_state_storage, prerun_state_path, prerun_state_sha256, length(prerun_state),
                   updated_utc
            FROM results WHERE job_id = $job;
            """;
        command.Parameters.AddWithValue("$job", jobId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        if (!ResultStatusValues.TryParse(reader.GetString(1), out var status))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ResultsStoreSchema,
                $"Result row {jobId} has an unknown status.",
                jobId,
                resultsPath);
        }

        DateTimeOffset? started = reader.IsDBNull(3) ? null : ParseTimestamp(reader.GetString(3), resultsPath, jobId);
        DateTimeOffset? completed = reader.IsDBNull(4) ? null : ParseTimestamp(reader.GetString(4), resultsPath, jobId);
        return new ResultMetadataRow(
            jobId,
            status,
            reader.IsDBNull(2) ? null : reader.GetInt32(2),
            started,
            completed,
            reader.IsDBNull(5) ? null : reader.GetDouble(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetInt64(10),
            reader.GetString(11),
            reader.IsDBNull(12) ? null : reader.GetString(12),
            reader.IsDBNull(13) ? null : reader.GetString(13),
            reader.IsDBNull(14) ? null : reader.GetInt64(14),
            ParseTimestamp(reader.GetString(15), resultsPath, jobId));
    }

    public static async Task<McsReader?> LoadStateAsync(
        string resultsPath,
        int jobId,
        bool preRun,
        McsReaderOptions options,
        CancellationToken cancellationToken)
    {
        await using var connection = ResultsStoreSchema.OpenReadOnly(resultsPath);
        return await LoadStateAsync(connection, resultsPath, jobId, preRun, options, cancellationToken)
            .ConfigureAwait(false);
    }

    public static async Task<McsReader?> LoadStateAsync(
        SqliteConnection connection,
        string resultsPath,
        int jobId,
        bool preRun,
        McsReaderOptions options,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = preRun
            ? "SELECT prerun_state_storage, prerun_state, prerun_state_path, prerun_state_sha256 FROM results WHERE job_id = $job;"
            : "SELECT run_state_storage, run_state, run_state_path, run_state_sha256 FROM results WHERE job_id = $job;";
        command.Parameters.AddWithValue("$job", jobId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var storage = reader.GetString(0);
        var blob = reader.IsDBNull(1) ? null : (byte[])reader[1];
        var path = reader.IsDBNull(2) ? null : reader.GetString(2);
        var expectedHash = reader.IsDBNull(3) ? null : reader.GetString(3);
        if (storage == "embedded")
        {
            if (blob is null && expectedHash is null)
            {
                return null;
            }

            if (blob is null || string.IsNullOrWhiteSpace(expectedHash))
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.StateHash,
                    $"Result row {jobId} has an embedded state with a missing blob or hash.",
                    jobId,
                    resultsPath);
            }

            var actual = Convert.ToHexStringLower(SHA256.HashData(blob));
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.StateHash,
                    $"Result row {jobId} embedded state SHA-256 does not match the stored hash.",
                    jobId,
                    resultsPath);
            }

            return DecodeWithJob(blob, options, jobId, resultsPath);
        }

        if (storage == "external")
        {
            if (path is null && expectedHash is null)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(expectedHash))
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.ExternalState,
                    $"Result row {jobId} has an external state with a missing path or hash.",
                    jobId,
                    resultsPath);
            }

            var fullPath = ResolveExternalPath(resultsPath, path, jobId);
            var bytes = ReadExternalBytes(fullPath, options, jobId, resultsPath);
            var actual = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.ExternalState,
                    $"Result row {jobId} external state SHA-256 does not match the stored hash.",
                    jobId,
                    resultsPath);
            }

            return DecodeWithJob(bytes, options, jobId, fullPath);
        }

        throw new ResultsException(
            ResultsDiagnosticCodes.ResultsStoreSchema,
            $"Result row {jobId} has unknown state storage '{storage}'.",
            jobId,
            resultsPath);
    }

    private static McsReader DecodeWithJob(byte[] bytes, McsReaderOptions options, int jobId, string path)
    {
        try
        {
            return McsReader.FromBytes(bytes, options);
        }
        catch (McsReaderException exception)
        {
            throw new ResultsException(
                exception.Code,
                exception.Message,
                jobId,
                path,
                exception);
        }
    }

    private static string ResolveExternalPath(string resultsPath, string relativePath, int jobId)
    {
        if (Path.IsPathRooted(relativePath) ||
            relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Any(static part => part == ".."))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ExternalState,
                $"Result row {jobId} has an invalid external state path '{relativePath}'.",
                jobId,
                resultsPath);
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(resultsPath)) ?? ".";
        var full = Path.GetFullPath(Path.Combine(directory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(prefix, comparison))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ExternalState,
                $"Result row {jobId} external state path '{relativePath}' escapes the results directory.",
                jobId,
                resultsPath);
        }

        return full;
    }

    private static byte[] ReadExternalBytes(string path, McsReaderOptions options, int jobId, string resultsPath)
    {
        var cap = Math.Min(options.MaxEncodedBytes, options.MaxSingleArrayBytes);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.ExternalState,
                    $"Result row {jobId} external state '{path}' does not exist.",
                    jobId,
                    resultsPath);
            }

            if (info.Length > cap)
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.ExternalState,
                    $"Result row {jobId} external state '{path}' exceeds the {cap}-byte effective cap.",
                    jobId,
                    resultsPath);
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytes = new byte[checked((int)info.Length)];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (ResultsException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ExternalState,
                $"Result row {jobId} external state '{path}' could not be read: {exception.Message}",
                jobId,
                resultsPath,
                exception);
        }
    }

    private static DateTimeOffset ParseTimestamp(string text, string path, int jobId) =>
        DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : throw new ResultsException(
                ResultsDiagnosticCodes.ResultsStoreSchema,
                $"Result row {jobId} contains invalid timestamp '{text}'.",
                jobId,
                path);
}

internal sealed record ResultMetadataRow(
    int JobId,
    ResultStatus Status,
    int? ExitCode,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? CompletedUtc,
    double? WallTimeS,
    string? ErrorMessage,
    string RunStateStorage,
    string? RunStatePath,
    string? RunStateSha256,
    long? RunStateLength,
    string PreRunStateStorage,
    string? PreRunStatePath,
    string? PreRunStateSha256,
    long? PreRunStateLength,
    DateTimeOffset UpdatedUtc)
{
    public JobResultInfo ToInfo() =>
        new(
            Status,
            ExitCode,
            StartedUtc,
            CompletedUtc,
            WallTimeS,
            ErrorMessage,
            RunStateStorage,
            RunStatePath,
            RunStateSha256,
            RunStateLength,
            PreRunStateStorage,
            PreRunStatePath,
            PreRunStateSha256,
            PreRunStateLength,
            UpdatedUtc);
}
