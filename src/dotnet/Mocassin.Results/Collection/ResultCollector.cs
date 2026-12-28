// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Contracts.Results;
using Mocassin.Core.Diagnostics;
using Mocassin.Results.Collection.Internal;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Store;
using Mocassin.Results.Store.Internal;

namespace Mocassin.Results.Collection;

/// <summary>
/// Collects solver shard output into a transactional, idempotent <c>.msr</c> results store.
/// </summary>
public sealed class ResultCollector
{
    private readonly IResultsFileSystem fileSystem;
    private readonly TimeProvider timeProvider;

    /// <summary>Initializes the production collector.</summary>
    public ResultCollector()
        : this(ResultsFileSystem.Default, TimeProvider.System)
    {
    }

    internal ResultCollector(IResultsFileSystem fileSystem, TimeProvider timeProvider)
    {
        this.fileSystem = fileSystem;
        this.timeProvider = timeProvider;
    }

    /// <summary>Collects the selected jobs into the results store.</summary>
    public async Task<CollectSummary> CollectAsync(
        CollectRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PackagePath);
        ValidateOptions(request.Options);
        var packagePath = Path.GetFullPath(request.PackagePath);
        if (!File.Exists(packagePath))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.JobFolder,
                $"The package '{packagePath}' does not exist.",
                path: packagePath);
        }

        var directory = Path.GetFullPath(
            request.Directory ?? Path.GetDirectoryName(packagePath) ?? ".");
        if (!Directory.Exists(directory))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.JobFolder,
                $"The jobs directory '{directory}' does not exist.",
                path: directory);
        }

        var resultsPath = Path.GetFullPath(
            request.ResultsPath ?? Path.ChangeExtension(packagePath, ".msr"));
        var snapshot = await PackageSnapshotReader.ReadAsync(packagePath, cancellationToken).ConfigureAwait(false);
        var selectedJobs = SelectJobs(snapshot, request.JobIds);
        FileStream? lockStream = null;
        try
        {
            if (!request.DryRun)
            {
                lockStream = ResultsStoreWriter.AcquireLock(resultsPath);
            }

            var existingRows = await ResultsStoreWriter.ReadExistingRowsAsync(
                resultsPath,
                snapshot.Sha256,
                snapshot.FormatVersion,
                cancellationToken).ConfigureAwait(false);
            var now = timeProvider.GetUtcNow();
            var outcomes = new List<CollectJobOutcome>(selectedJobs.Count);
            var pending = ImmutableArray.CreateBuilder<PendingRow>();
            var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();

            foreach (var job in selectedJobs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                existingRows.TryGetValue(job.JobId, out var existing);
                var inspected = JobFolderInspector.Inspect(
                    job,
                    directory,
                    snapshot.MaxJobId,
                    resultsPath,
                    request,
                    now);
                var outcome = inspected.Outcome;
                var status = inspected.Status;
                var message = inspected.Message;
                if (outcome is CollectOutcome.Collected or CollectOutcome.Failed &&
                    inspected.Row is not null && existing is not null && !request.Force &&
                    CollectionRowComparer.Same(inspected.Row, existing))
                {
                    _ = ResultStatusValues.TryParse(existing.Status, out var existingStatus);
                    outcomes.Add(new CollectJobOutcome(job.JobId, CollectOutcome.Skipped, existingStatus, "unchanged"));
                    continue;
                }

                if (inspected.DiagnosticCode is not null)
                {
                    var severity = outcome switch
                    {
                        CollectOutcome.Invalid => DiagnosticSeverity.Error,
                        CollectOutcome.Missing => DiagnosticSeverity.Warning,
                        CollectOutcome.Skipped => DiagnosticSeverity.Info,
                        _ => DiagnosticSeverity.Error,
                    };
                    diagnostics.Add(new Diagnostic(
                        inspected.DiagnosticCode,
                        severity,
                        message ?? $"Job {job.JobId} was not collected."));
                }

                if (inspected.Row is not null)
                {
                    pending.Add(inspected.Row);
                }

                outcomes.Add(new CollectJobOutcome(job.JobId, outcome, status, message));
            }

            if (!request.DryRun)
            {
                try
                {
                    await ResultsStoreWriter.WriteAsync(
                        resultsPath,
                        snapshot.Sha256,
                        snapshot.FormatVersion,
                        pending.ToImmutable(),
                        now,
                        fileSystem,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    throw new ResultsException(
                        ResultsDiagnosticCodes.ResultsStoreSchema,
                        $"The results store '{resultsPath}' could not be written: {exception.Message}",
                        path: resultsPath,
                        innerException: exception);
                }
            }

            return new CollectSummary(
                packagePath,
                snapshot.Sha256,
                snapshot.FormatVersion,
                resultsPath,
                directory,
                request.DryRun,
                request.ExternalStates,
                CanonicalSelection([.. selectedJobs.Select(static job => job.JobId)], [.. snapshot.Jobs.Select(static job => job.JobId)]),
                [.. outcomes],
                [.. diagnostics]);
        }
        finally
        {
            lockStream?.Dispose();
        }
    }

    private static List<PackageJobDescriptor> SelectJobs(
        PackageSnapshot snapshot,
        IReadOnlyList<int>? requested)
    {
        var byId = snapshot.Jobs.ToDictionary(static job => job.JobId);
        if (requested is null)
        {
            return [.. snapshot.Jobs.OrderBy(static job => job.JobId)];
        }

        var selected = new SortedSet<int>();
        foreach (var jobId in requested)
        {
            if (!byId.ContainsKey(jobId))
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.MissingResult,
                    $"Selected job {jobId} is not present in the package.",
                    jobId,
                    snapshot.PackagePath);
            }

            selected.Add(jobId);
        }

        return selected.Select(jobId => byId[jobId]).ToList();
    }

    private static void ValidateOptions(CollectOptions options)
    {
        if (options.MaxEmbeddedStateBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxEmbeddedStateBytes must be positive.");
        }

        if (options.MaxLogBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxLogBytes must be positive.");
        }

        if (options.MaxErrorTailBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxErrorTailBytes must be non-negative.");
        }
    }

    private static string CanonicalSelection(int[] selected, int[] all)
    {
        if (selected.Length == all.Length && selected.Order().SequenceEqual(all.Order()))
        {
            return "all";
        }

        var sorted = selected.Distinct().Order().ToArray();
        var parts = new List<string>();
        var index = 0;
        while (index < sorted.Length)
        {
            var start = sorted[index];
            var end = start;
            while (index + 1 < sorted.Length && sorted[index + 1] == end + 1)
            {
                index++;
                end = sorted[index];
            }

            parts.Add(start == end
                ? start.ToString(CultureInfo.InvariantCulture)
                : $"{start.ToString(CultureInfo.InvariantCulture)}-{end.ToString(CultureInfo.InvariantCulture)}");
            index++;
        }

        return string.Join(",", parts);
    }
}
