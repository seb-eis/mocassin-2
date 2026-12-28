// SPDX-License-Identifier: MIT

using Microsoft.Data.Sqlite;
using Mocassin.Contracts.Results;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Store.Internal;

namespace Mocassin.Results.Collection.Internal;

/// <summary>
/// One atomic results-store write session that flushes bounded batches of at most 100 prepared rows.
/// </summary>
internal sealed class ResultsStoreWriterSession : IAsyncDisposable
{
    public const int BatchSize = 100;

    private readonly string resultsPath;
    private readonly string directory;
    private readonly DateTimeOffset now;
    private readonly IResultsFileSystem fileSystem;
    private readonly string? tempPath;
    private readonly bool creatingNew;
    private readonly List<PendingRow> batch = new(BatchSize);
    private SqliteConnection? connection;
    private SqliteTransaction? transaction;
    private long currentStateBytes;
    private long currentLogChars;
    private bool hasRows;
    private bool completed;

    private ResultsStoreWriterSession(
        string resultsPath,
        string directory,
        DateTimeOffset now,
        IResultsFileSystem fileSystem,
        string? tempPath,
        bool creatingNew,
        SqliteConnection connection,
        SqliteTransaction transaction)
    {
        this.resultsPath = resultsPath;
        this.directory = directory;
        this.now = now;
        this.fileSystem = fileSystem;
        this.tempPath = tempPath;
        this.creatingNew = creatingNew;
        this.connection = connection;
        this.transaction = transaction;
    }

    public int PeakBufferedRows { get; private set; }

    public long PeakBufferedStateBytes { get; private set; }

    public long PeakBufferedLogChars { get; private set; }

    public static async Task<ResultsStoreWriterSession> OpenAsync(
        string resultsPath,
        string packageSignature,
        int packageFormatVersion,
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

        if (!File.Exists(resultsPath))
        {
            var tempPath = Path.Combine(
                directory,
                Path.GetFileName(resultsPath) + ".tmp-" + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "-" + Guid.NewGuid().ToString("N"));
            SqliteConnection? connection = null;
            SqliteTransaction? transaction = null;
            try
            {
                connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = tempPath,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Pooling = false,
                    DefaultTimeout = 5,
                }.ToString());
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                await ResultsStoreWriter.ConfigureWriteConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
                await using (var create = connection.CreateCommand())
                {
                    create.CommandText = ResultsStoreSchema.CreateSql;
                    await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await ResultsStoreWriter.InsertSchemaInfoAsync(
                    connection,
                    transaction,
                    packageSignature,
                    packageFormatVersion,
                    now,
                    cancellationToken).ConfigureAwait(false);
                return new ResultsStoreWriterSession(
                    resultsPath,
                    directory,
                    now,
                    fileSystem,
                    tempPath,
                    creatingNew: true,
                    connection,
                    transaction);
            }
            catch
            {
                if (transaction is not null)
                {
                    await transaction.DisposeAsync().ConfigureAwait(false);
                }

                if (connection is not null)
                {
                    await connection.DisposeAsync().ConfigureAwait(false);
                }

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

        var existingConnection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = resultsPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString());
        SqliteTransaction? existingTransaction = null;
        try
        {
            await existingConnection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ResultsStoreWriter.ConfigureWriteConnectionAsync(existingConnection, cancellationToken).ConfigureAwait(false);
            var header = await ResultsStoreSchema.ReadHeaderAsync(existingConnection, resultsPath, cancellationToken)
                .ConfigureAwait(false);
            if (!string.Equals(header.PackageSignature, packageSignature, StringComparison.OrdinalIgnoreCase) ||
                header.PackageFormatVersion != packageFormatVersion)
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.ResultsPackageBinding,
                    "The existing results store is bound to a different package.",
                    path: resultsPath);
            }

            existingTransaction = (SqliteTransaction)await existingConnection.BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);
            return new ResultsStoreWriterSession(
                resultsPath,
                directory,
                now,
                fileSystem,
                tempPath: null,
                creatingNew: false,
                existingConnection,
                existingTransaction);
        }
        catch
        {
            if (existingTransaction is not null)
            {
                await existingTransaction.DisposeAsync().ConfigureAwait(false);
            }

            await existingConnection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task AddAsync(PendingRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (completed || connection is null || transaction is null)
        {
            throw new InvalidOperationException("The results-store writer session is already completed.");
        }

        row = await ResultsStoreWriter.WriteExternalStatesAsync(
            resultsPath,
            directory,
            row,
            fileSystem,
            cancellationToken).ConfigureAwait(false);
        var stateBytes = (row.RunState?.LongLength ?? 0) + (row.PreRunState?.LongLength ?? 0);
        var logChars = (long)(row.Stdout?.Length ?? 0);
        batch.Add(row);
        currentStateBytes += stateBytes;
        currentLogChars += logChars;
        PeakBufferedRows = Math.Max(PeakBufferedRows, batch.Count);
        PeakBufferedStateBytes = Math.Max(PeakBufferedStateBytes, currentStateBytes);
        PeakBufferedLogChars = Math.Max(PeakBufferedLogChars, currentLogChars);
        if (batch.Count >= BatchSize)
        {
            await FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task CompleteAsync(CancellationToken cancellationToken)
    {
        if (completed)
        {
            return;
        }

        if (connection is null || transaction is null)
        {
            throw new InvalidOperationException("The results-store writer session is not open.");
        }

        await FlushAsync(cancellationToken).ConfigureAwait(false);
        if (!creatingNew && hasRows)
        {
            await using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE schema_info SET value = $value WHERE key = 'last_collected_utc';";
            update.Parameters.AddWithValue("$value", ResultsStoreWriter.FormatUtc(now));
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        await transaction.DisposeAsync().ConfigureAwait(false);
        transaction = null;
        await connection.CloseAsync().ConfigureAwait(false);
        await connection.DisposeAsync().ConfigureAwait(false);
        connection = null;
        if (tempPath is not null)
        {
            fileSystem.FlushFile(tempPath);
            fileSystem.Move(tempPath, resultsPath, overwrite: false);
            fileSystem.FlushDirectory(directory);
        }
        else
        {
            fileSystem.FlushFile(resultsPath);
            fileSystem.FlushDirectory(directory);
        }

        completed = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (completed)
        {
            return;
        }

        if (transaction is not null)
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
            {
                // Dispose still closes the connection and removes a new-store temp file.
            }

            await transaction.DisposeAsync().ConfigureAwait(false);
            transaction = null;
        }

        if (connection is not null)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            connection = null;
        }

        if (tempPath is not null)
        {
            try
            {
                fileSystem.Delete(tempPath);
            }
            catch (IOException)
            {
                // Preserve the original failure.
            }
        }

        completed = true;
    }

    private async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return;
        }

        var connection = this.connection ?? throw new InvalidOperationException("The results-store writer session is closed.");
        var transaction = this.transaction ?? throw new InvalidOperationException("The results-store writer session is closed.");
        await ResultsStoreWriter.UpsertRowsAsync(connection, transaction, batch, now, cancellationToken)
            .ConfigureAwait(false);
        hasRows = true;
        batch.Clear();
        currentStateBytes = 0;
        currentLogChars = 0;
    }
}
