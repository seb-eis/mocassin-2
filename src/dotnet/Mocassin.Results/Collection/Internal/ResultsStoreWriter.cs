// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts.Results;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Store;
using Mocassin.Results.Store.Internal;

namespace Mocassin.Results.Collection.Internal;

internal static class ResultsStoreWriter
{
    public static async Task<Dictionary<int, ExistingRow>> ReadExistingRowsAsync(
        string resultsPath,
        string packageSignature,
        int packageFormatVersion,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(resultsPath))
        {
            return [];
        }

        await ResultsStoreAccess.ValidateBindingAsync(
            resultsPath,
            resultsPath,
            packageSignature,
            packageFormatVersion,
            cancellationToken).ConfigureAwait(false);
        var rows = new Dictionary<int, ExistingRow>();
        await using var connection = ResultsStoreSchema.OpenReadOnly(resultsPath);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT job_id, status, exit_code, started_utc, completed_utc, wall_time_s, stdout,
                   run_state_storage, run_state_path, run_state_sha256,
                   prerun_state_storage, prerun_state_path, prerun_state_sha256, error_message
            FROM results ORDER BY job_id;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var jobId = reader.GetInt32(0);
            DateTimeOffset? started = reader.IsDBNull(3) ? null : ParseTimestamp(reader.GetString(3), resultsPath, jobId);
            DateTimeOffset? completed = reader.IsDBNull(4) ? null : ParseTimestamp(reader.GetString(4), resultsPath, jobId);
            rows[jobId] = new ExistingRow(
                jobId,
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetInt32(2),
                started,
                completed,
                reader.IsDBNull(5) ? null : reader.GetDouble(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.GetString(10),
                reader.IsDBNull(11) ? null : reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.IsDBNull(13) ? null : reader.GetString(13));
        }

        return rows;
    }

    public static FileStream AcquireLock(string resultsPath)
    {
        var lockPath = resultsPath + ".lock";
        try
        {
            return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ResultsLock,
                $"Could not acquire the exclusive results lock '{lockPath}': {exception.Message}",
                path: lockPath,
                innerException: exception);
        }
    }

    public static async Task WriteAsync(
        string resultsPath,
        string packageSignature,
        int packageFormatVersion,
        ImmutableArray<PendingRow> pendingRows,
        DateTimeOffset now,
        IResultsFileSystem fileSystem,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(resultsPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ResultsStoreSchema,
                $"The results directory '{directory}' does not exist.",
                path: resultsPath);
        }

        foreach (var row in pendingRows)
        {
            await WriteExternalStatesAsync(resultsPath, directory, row, fileSystem, cancellationToken)
                .ConfigureAwait(false);
        }

        var exists = File.Exists(resultsPath);
        if (!exists)
        {
            if (pendingRows.Length == 0)
            {
                return;
            }

            await CreateNewStoreAsync(
                resultsPath,
                directory,
                packageSignature,
                packageFormatVersion,
                pendingRows,
                now,
                fileSystem,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await UpdateExistingStoreAsync(
            resultsPath,
            directory,
            packageSignature,
            packageFormatVersion,
            pendingRows,
            now,
            fileSystem,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteExternalStatesAsync(
        string resultsPath,
        string resultsDirectory,
        PendingRow row,
        IResultsFileSystem fileSystem,
        CancellationToken cancellationToken)
    {
        await WriteExternalAsync(row.RunState, row.RunStateStorage, row.RunStatePath, row.RunStateSha256, "run", row.JobId, resultsDirectory, fileSystem, cancellationToken)
            .ConfigureAwait(false);
        await WriteExternalAsync(row.PreRunState, row.PreRunStateStorage, row.PreRunStatePath, row.PreRunStateSha256, "prerun", row.JobId, resultsDirectory, fileSystem, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task WriteExternalAsync(
        byte[]? bytes,
        string storage,
        string? relativePath,
        string? hash,
        string phase,
        int jobId,
        string resultsDirectory,
        IResultsFileSystem fileSystem,
        CancellationToken cancellationToken)
    {
        if (storage != "external" || bytes is null || relativePath is null || hash is null)
        {
            return;
        }

        var full = Path.GetFullPath(Path.Combine(resultsDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var fileDir = Path.GetDirectoryName(full)!;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = Path.GetFullPath(resultsDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, comparison))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ExternalState,
                $"External state path '{relativePath}' escapes the results directory.",
                jobId,
                path: null);
        }

        fileSystem.EnsureDirectory(fileDir);
        if (fileSystem.FileExists(full))
        {
            var existingHash = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(full, cancellationToken).ConfigureAwait(false)));
            if (!string.Equals(existingHash, hash, StringComparison.OrdinalIgnoreCase))
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.ExternalState,
                    $"External state '{relativePath}' exists with different content.",
                    jobId,
                    full);
            }

            return;
        }

        var temp = full + ".tmp-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
        try
        {
            fileSystem.WriteAllBytes(temp, bytes);
            fileSystem.FlushFile(temp);
            fileSystem.Move(temp, full, overwrite: false);
            fileSystem.FlushDirectory(fileDir);
        }
        catch
        {
            try
            {
                fileSystem.Delete(temp);
            }
            catch (IOException)
            {
                // Preserve the original failure.
            }

            throw;
        }
    }

    private static async Task CreateNewStoreAsync(
        string resultsPath,
        string directory,
        string packageSignature,
        int packageFormatVersion,
        ImmutableArray<PendingRow> pendingRows,
        DateTimeOffset now,
        IResultsFileSystem fileSystem,
        CancellationToken cancellationToken)
    {
        var tempPath = Path.Combine(
            directory,
            Path.GetFileName(resultsPath) + ".tmp-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = tempPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
                DefaultTimeout = 5,
            };
            await using var connection = new SqliteConnection(builder.ToString());
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ConfigureWriteConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, ResultsStoreSchema.CreateSql, cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await InsertSchemaInfoAsync(connection, transaction, packageSignature, packageFormatVersion, now, cancellationToken)
                .ConfigureAwait(false);
            await UpsertRowsAsync(connection, transaction, pendingRows, now, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            await connection.CloseAsync().ConfigureAwait(false);
            fileSystem.FlushFile(tempPath);
            fileSystem.Move(tempPath, resultsPath, overwrite: false);
            fileSystem.FlushDirectory(directory);
        }
        catch
        {
            try
            {
                fileSystem.Delete(tempPath);
            }
            catch (IOException)
            {
                // Preserve the original failure.
            }

            throw;
        }
    }

    private static async Task UpdateExistingStoreAsync(
        string resultsPath,
        string directory,
        string packageSignature,
        int packageFormatVersion,
        ImmutableArray<PendingRow> pendingRows,
        DateTimeOffset now,
        IResultsFileSystem fileSystem,
        CancellationToken cancellationToken)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = resultsPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
            DefaultTimeout = 5,
        };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ConfigureWriteConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
        var header = await ResultsStoreSchema.ReadHeaderAsync(connection, resultsPath, cancellationToken)
            .ConfigureAwait(false);
        if (!string.Equals(header.PackageSignature, packageSignature, StringComparison.OrdinalIgnoreCase) ||
            header.PackageFormatVersion != packageFormatVersion)
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.ResultsPackageBinding,
                "The existing results store is bound to a different package.",
                path: resultsPath);
        }

        if (pendingRows.Length > 0)
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await UpsertRowsAsync(connection, transaction, pendingRows, now, cancellationToken).ConfigureAwait(false);
            await using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE schema_info SET value = $value WHERE key = 'last_collected_utc';";
            update.Parameters.AddWithValue("$value", FormatUtc(now));
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        await connection.CloseAsync().ConfigureAwait(false);
        fileSystem.FlushFile(resultsPath);
        fileSystem.FlushDirectory(directory);
    }

    private static async Task ConfigureWriteConnectionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await ExecuteAsync(
            connection,
            "PRAGMA journal_mode = DELETE; PRAGMA foreign_keys = ON; PRAGMA synchronous = FULL;",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task InsertSchemaInfoAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string packageSignature,
        int packageFormatVersion,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var version = typeof(ResultsStoreWriter).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        var entries = new (string Key, string Value)[]
        {
            ("format_version", ResultsStoreSchema.CurrentFormatVersion.ToString(CultureInfo.InvariantCulture)),
            ("app_version", version),
            ("created_utc", FormatUtc(now)),
            ("last_collected_utc", FormatUtc(now)),
            ("generator", $"mocassin .NET {version}"),
            ("package_signature", packageSignature),
            ("package_format_version", packageFormatVersion.ToString(CultureInfo.InvariantCulture)),
        };
        foreach (var entry in entries)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO schema_info (key, value) VALUES ($key, $value);";
            command.Parameters.AddWithValue("$key", entry.Key);
            command.Parameters.AddWithValue("$value", entry.Value);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task UpsertRowsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ImmutableArray<PendingRow> rows,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (rows.Length == 0)
        {
            return;
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO results (
                job_id, status, exit_code, started_utc, completed_utc, wall_time_s, stdout,
                run_state_storage, run_state, run_state_path,
                prerun_state_storage, prerun_state, prerun_state_path,
                run_state_sha256, prerun_state_sha256, error_message, updated_utc)
            VALUES (
                $job_id, $status, $exit_code, $started_utc, $completed_utc, $wall_time_s, $stdout,
                $run_state_storage, $run_state, $run_state_path,
                $prerun_state_storage, $prerun_state, $prerun_state_path,
                $run_state_sha256, $prerun_state_sha256, $error_message, $updated_utc)
            ON CONFLICT(job_id) DO UPDATE SET
                status = excluded.status,
                exit_code = excluded.exit_code,
                started_utc = excluded.started_utc,
                completed_utc = excluded.completed_utc,
                wall_time_s = excluded.wall_time_s,
                stdout = excluded.stdout,
                run_state_storage = excluded.run_state_storage,
                run_state = excluded.run_state,
                run_state_path = excluded.run_state_path,
                prerun_state_storage = excluded.prerun_state_storage,
                prerun_state = excluded.prerun_state,
                prerun_state_path = excluded.prerun_state_path,
                run_state_sha256 = excluded.run_state_sha256,
                prerun_state_sha256 = excluded.prerun_state_sha256,
                error_message = excluded.error_message,
                updated_utc = excluded.updated_utc;
            """;
        var pJob = command.Parameters.Add("$job_id", SqliteType.Integer);
        var pStatus = command.Parameters.Add("$status", SqliteType.Text);
        var pExit = command.Parameters.Add("$exit_code", SqliteType.Integer);
        var pStarted = command.Parameters.Add("$started_utc", SqliteType.Text);
        var pCompleted = command.Parameters.Add("$completed_utc", SqliteType.Text);
        var pWall = command.Parameters.Add("$wall_time_s", SqliteType.Real);
        var pStdout = command.Parameters.Add("$stdout", SqliteType.Text);
        var pRunStorage = command.Parameters.Add("$run_state_storage", SqliteType.Text);
        var pRun = command.Parameters.Add("$run_state", SqliteType.Blob);
        var pRunPath = command.Parameters.Add("$run_state_path", SqliteType.Text);
        var pPreStorage = command.Parameters.Add("$prerun_state_storage", SqliteType.Text);
        var pPre = command.Parameters.Add("$prerun_state", SqliteType.Blob);
        var pPrePath = command.Parameters.Add("$prerun_state_path", SqliteType.Text);
        var pRunHash = command.Parameters.Add("$run_state_sha256", SqliteType.Text);
        var pPreHash = command.Parameters.Add("$prerun_state_sha256", SqliteType.Text);
        var pError = command.Parameters.Add("$error_message", SqliteType.Text);
        var pUpdated = command.Parameters.Add("$updated_utc", SqliteType.Text);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            pJob.Value = row.JobId;
            pStatus.Value = ResultStatusValues.ToWire(row.Status);
            pExit.Value = row.ExitCode.HasValue ? row.ExitCode.Value : DBNull.Value;
            pStarted.Value = row.StartedUtc.HasValue ? FormatUtc(row.StartedUtc.Value) : DBNull.Value;
            pCompleted.Value = row.CompletedUtc.HasValue ? FormatUtc(row.CompletedUtc.Value) : DBNull.Value;
            pWall.Value = row.WallTimeS.HasValue ? row.WallTimeS.Value : DBNull.Value;
            pStdout.Value = row.Stdout ?? (object)DBNull.Value;
            pRunStorage.Value = row.RunStateStorage;
            pRun.Value = row.RunStateStorage == "embedded" && row.RunState is not null ? row.RunState : DBNull.Value;
            pRunPath.Value = row.RunStatePath ?? (object)DBNull.Value;
            pPreStorage.Value = row.PreRunStateStorage;
            pPre.Value = row.PreRunStateStorage == "embedded" && row.PreRunState is not null ? row.PreRunState : DBNull.Value;
            pPrePath.Value = row.PreRunStatePath ?? (object)DBNull.Value;
            pRunHash.Value = row.RunStateSha256 ?? (object)DBNull.Value;
            pPreHash.Value = row.PreRunStateSha256 ?? (object)DBNull.Value;
            pError.Value = row.ErrorMessage ?? (object)DBNull.Value;
            pUpdated.Value = FormatUtc(now);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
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

    private static string FormatUtc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
