// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using Mocassin.Cli.CommandLine;
using Mocassin.Cli.CommandLine.Reports;
using Mocassin.Cli.Diagnostics;
using Mocassin.Contracts;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Build;
using Mocassin.Results.Collection;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;

namespace Mocassin.Cli.Collect;

/// <summary>Implements <c>mocassin collect</c> over the results collector.</summary>
internal sealed class CollectCommand
{
    private readonly ResultCollector collector;

    public CollectCommand()
        : this(new ResultCollector())
    {
    }

    internal CollectCommand(ResultCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);
        this.collector = collector;
    }

    public async Task<int> RunAsync(
        CollectCommandRequest request,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        var jsonObserver = request.Json ? new JsonCollectEventObserver(stderr) : null;
        if (request.Jobs is not null && JobSelection.ValidateSyntax(request.Jobs) is { } syntaxError)
        {
            return Finish(
                request,
                stdout,
                stderr,
                CollectReportWriter.UsageError([CliDiagnosticFactory.JobSelection(syntaxError)]));
        }

        var input = PackageInput.CheckReadable(request.PackagePath);
        if (input is not null)
        {
            return Finish(
                request,
                stdout,
                stderr,
                CollectReportWriter.Failure(CliExitCode.Io, CliDiagnosticFactory.ToReportDiagnostics([input])));
        }

        var packagePath = Path.GetFullPath(request.PackagePath);
        var directory = request.Directory is null
            ? Path.GetDirectoryName(packagePath)!
            : Path.GetFullPath(request.Directory);
        if (!Directory.Exists(directory))
        {
            return Finish(
                request,
                stdout,
                stderr,
                CollectReportWriter.Failure(
                    CliExitCode.Io,
                    CliDiagnosticFactory.ToReportDiagnostics([
                        CliDiagnosticFactory.Io($"The job-folder directory '{directory}' does not exist."),
                    ])));
        }

        var resultsPath = Path.GetFullPath(
            request.ResultsPath ?? Path.ChangeExtension(packagePath, ".msr"));
        var resultsDirectory = Path.GetDirectoryName(resultsPath);
        if (string.IsNullOrEmpty(resultsDirectory) || !Directory.Exists(resultsDirectory))
        {
            return Finish(
                request,
                stdout,
                stderr,
                CollectReportWriter.Failure(
                    CliExitCode.Io,
                    CliDiagnosticFactory.ToReportDiagnostics([
                        CliDiagnosticFactory.Io($"The results directory '{resultsDirectory}' does not exist."),
                    ])));
        }

        IReadOnlyList<int>? selectedIds = null;
        if (request.Jobs is not null && !string.Equals(request.Jobs.Trim(), "all", StringComparison.Ordinal))
        {
            List<int> packageIds;
            try
            {
                packageIds = await ReadPackageJobIdsAsync(packagePath, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException exception)
            {
                return Finish(
                    request,
                    stdout,
                    stderr,
                    CollectReportWriter.Failure(
                        CliExitCode.Invalid,
                        CliDiagnosticFactory.ToReportDiagnostics([
                            CliDiagnosticFactory.NotAPackage(
                                $"The package '{packagePath}' cannot be read: {exception.Message}",
                                $"Run 'mocassin verify {packagePath}' for package detail."),
                        ])));
            }

            var resolution = ResolveJobSelection(request.Jobs, packageIds);
            if (resolution.Error is not null)
            {
                return Finish(
                    request,
                    stdout,
                    stderr,
                    CollectReportWriter.UsageError([CliDiagnosticFactory.JobSelection(resolution.Error)]));
            }

            selectedIds = resolution.Ids;
        }

        CollectSummary summary;
        try
        {
            summary = await collector.CollectAsync(
                new Mocassin.Results.Collection.CollectRequest
                {
                    PackagePath = packagePath,
                    Directory = directory,
                    ResultsPath = resultsPath,
                    JobIds = selectedIds,
                    Force = request.Force,
                    DryRun = request.DryRun,
                    ExternalStates = request.ExternalStates,
                },
                jsonObserver,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ResultsException exception)
        {
            var exitCode = exception.Code switch
            {
                "RES007" => CliExitCode.Io,
                "RES010" => CliExitCode.Usage,
                _ => CliExitCode.Invalid,
            };
            return Finish(
                request,
                stdout,
                stderr,
                CollectReportWriter.Failure(
                    exitCode,
                    CliDiagnosticFactory.ToReportDiagnostics([
                        new Diagnostic(exception.Code, DiagnosticSeverity.Error, FormatJobMessage(exception)),
                    ])),
                jsonObserver);
        }
        catch (OperationCanceledException)
        {
            return Finish(
                request,
                stdout,
                stderr,
                CollectReportWriter.Failure(
                    CliExitCode.Cancelled,
                    CliDiagnosticFactory.ToReportDiagnostics([
                        CliDiagnosticFactory.Cancelled("The command was cancelled."),
                    ])),
                jsonObserver);
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or NotSupportedException
                                              or System.Security.SecurityException)
        {
            return Finish(
                request,
                stdout,
                stderr,
                CollectReportWriter.Failure(
                    CliExitCode.Io,
                    CliDiagnosticFactory.ToReportDiagnostics([
                        CliDiagnosticFactory.Io(string.Create(
                            CultureInfo.InvariantCulture,
                            $"Collection I/O failed: {exception.Message}")),
                    ])),
                jsonObserver);
        }

        var reportDiagnostics = CliDiagnosticFactory.ToReportDiagnostics(summary.Diagnostics);
        var counts = new CollectReportCounts(
            summary.Collected,
            summary.Skipped,
            summary.Missing,
            summary.Invalid,
            summary.Failed);
        var report = new CollectReport(
            ContractVersions.CollectReportVersion,
            "collect",
            Ok: summary.ExitCode == 0,
            summary.ExitCode,
            ReportEnvelope.Count(reportDiagnostics),
            reportDiagnostics,
            summary.PackagePath,
            summary.PackageSignature,
            summary.PackageFormatVersion,
            summary.ResultsPath,
            summary.Directory,
            summary.DryRun,
            summary.ExternalStates,
            summary.JobSelection,
            counts,
            [.. summary.Jobs.Select(static job => new CollectJobReport(
                job.JobId,
                job.OutcomeName,
                job.Status is { } status ? Mocassin.Results.Store.ResultStatusValues.ToWire(status) : null,
                job.Message))]);
        return Finish(request, stdout, stderr, report, jsonObserver);
    }

    private static int Finish(
        CollectCommandRequest request,
        TextWriter stdout,
        TextWriter stderr,
        CollectReport report,
        JsonCollectEventObserver? observer = null)
    {
        if (request.Json)
        {
            if (observer is { Started: true })
            {
                observer.EmitRemainingDiagnostics(report.Diagnostics);
                WriteFinishedEvent(stderr, report.Counts);
            }
            else
            {
                WriteEvents(stderr, report);
            }

            CollectReportWriter.WriteJson(stdout, report);
        }
        else
        {
            foreach (var diagnostic in report.Diagnostics)
            {
                stderr.WriteLine($"{diagnostic.Code}: {diagnostic.Message}");
            }

            CollectReportWriter.WriteHuman(stdout, report);
        }

        return report.ExitCode;
    }

    private static void WriteEvents(TextWriter stderr, CollectReport report)
    {
        var total = report.Jobs.Count;
        WriteEvent(stderr, new Dictionary<string, object?>
        {
            ["schemaVersion"] = 1,
            ["event"] = "collect.started",
            ["total"] = total,
        });
        var completed = 0;
        foreach (var job in report.Jobs)
        {
            completed++;
            WriteEvent(stderr, new Dictionary<string, object?>
            {
                ["schemaVersion"] = 1,
                ["event"] = "collect.progress",
                ["completed"] = completed,
                ["total"] = total,
                ["jobId"] = job.JobId,
            });
        }

        foreach (var diagnostic in report.Diagnostics)
        {
            WriteDiagnosticEvent(stderr, diagnostic.Code, diagnostic.Severity, diagnostic.Message);
        }

        WriteFinishedEvent(stderr, report.Counts);
    }

    private static void WriteDiagnosticEvent(TextWriter stderr, string code, string severity, string message) =>
        WriteEvent(stderr, new Dictionary<string, object?>
        {
            ["schemaVersion"] = 1,
            ["event"] = "diagnostic",
            ["code"] = code,
            ["severity"] = severity,
            ["message"] = message,
        });

    private static void WriteFinishedEvent(TextWriter stderr, CollectReportCounts counts) =>
        WriteEvent(stderr, new Dictionary<string, object?>
        {
            ["schemaVersion"] = 1,
            ["event"] = "collect.finished",
            ["collected"] = counts.Collected,
            ["skipped"] = counts.Skipped,
            ["failed"] = counts.Failed,
            ["missing"] = counts.Missing,
            ["invalid"] = counts.Invalid,
        });

    private static void WriteEvent(TextWriter writer, Dictionary<string, object?> value) =>
        writer.WriteLine(JsonSerializer.Serialize(value));

    private static string FormatJobMessage(ResultsException exception) =>
        exception.JobId is { } jobId
            ? $"Job {jobId.ToString(CultureInfo.InvariantCulture)}: {exception.Message}"
            : exception.Message;

    private static async Task<List<int>> ReadPackageJobIdsAsync(
        string packagePath,
        CancellationToken cancellationToken)
    {
        var ids = new List<int>();
        var offset = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await new MslPackageJobReader()
                .ReadJobsAsync(packagePath, offset, 1000, cancellationToken).ConfigureAwait(false);
            ids.AddRange(page.Jobs.Select(static job => job.JobId));
            offset += page.Jobs.Length;
            if (page.Jobs.Length == 0 || offset >= page.TotalCount)
            {
                return ids;
            }
        }
    }

    private static (IReadOnlyList<int> Ids, string? Error) ResolveJobSelection(
        string expression,
        IReadOnlyList<int> packageIds)
    {
        var available = packageIds.ToHashSet();
        var selected = new SortedSet<int>();
        foreach (var raw in expression.Split(','))
        {
            var item = raw.Trim();
            var dash = item.IndexOf('-');
            if (dash < 0)
            {
                if (!int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                {
                    return ([], $"'{item}' is not a valid 1-based job id.");
                }

                if (!available.Contains(id))
                {
                    return ([], $"Job id {id.ToString(CultureInfo.InvariantCulture)} is not present in the package.");
                }

                selected.Add(id);
                continue;
            }

            if (!int.TryParse(item[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out var start) ||
                !int.TryParse(item[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var end) ||
                start <= 0 || end <= 0 || start > end)
            {
                return ([], $"'{item}' is not a valid 1-based job range.");
            }

            for (var id = start; id <= end; id++)
            {
                if (!available.Contains(id))
                {
                    return ([], $"Job id {id.ToString(CultureInfo.InvariantCulture)} is not present in the package.");
                }

                selected.Add(id);
            }
        }

        if (selected.Count == 0)
        {
            return ([], "The job selection selects no jobs.");
        }

        return ([.. selected], null);
    }

    private sealed class JsonCollectEventObserver(TextWriter stderr) : ICollectObserver
    {
        private readonly HashSet<(string Code, string Message)> emittedDiagnostics = [];

        public bool Started { get; private set; }

        public void StartedEvent(int total)
        {
            Started = true;
            WriteEvent(stderr, new Dictionary<string, object?>
            {
                ["schemaVersion"] = 1,
                ["event"] = "collect.started",
                ["total"] = total,
            });
        }

        void ICollectObserver.Started(int total) => StartedEvent(total);

        public void Progress(int completed, int total, int jobId) =>
            WriteEvent(stderr, new Dictionary<string, object?>
            {
                ["schemaVersion"] = 1,
                ["event"] = "collect.progress",
                ["completed"] = completed,
                ["total"] = total,
                ["jobId"] = jobId,
            });

        public void Diagnostic(Diagnostic diagnostic)
        {
            ArgumentNullException.ThrowIfNull(diagnostic);
            var report = CliDiagnosticFactory.ToReportDiagnostics([diagnostic])[0];
            EmitDiagnostic(report);
        }

        public void EmitRemainingDiagnostics(IEnumerable<ReportDiagnostic> diagnostics)
        {
            foreach (var diagnostic in diagnostics)
            {
                EmitDiagnostic(diagnostic);
            }
        }

        private void EmitDiagnostic(ReportDiagnostic diagnostic)
        {
            if (emittedDiagnostics.Add((diagnostic.Code, diagnostic.Message)))
            {
                WriteDiagnosticEvent(stderr, diagnostic.Code, diagnostic.Severity, diagnostic.Message);
            }
        }
    }
}
