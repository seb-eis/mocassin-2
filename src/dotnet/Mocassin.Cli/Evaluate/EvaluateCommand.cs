// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Cli.CommandLine;
using Mocassin.Cli.CommandLine.Reports;
using Mocassin.Cli.Diagnostics;
using Mocassin.Contracts;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Build;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;

namespace Mocassin.Cli.Evaluate;

/// <summary>Implements <c>mocassin evaluate</c> for all 14 evaluation queries.</summary>
internal sealed class EvaluateCommand
{
    public static readonly string[] Queries =
    [
        "particle-count", "lattice-meta", "ensemble-meta", "displacement", "msd", "diffusion",
        "mobility", "transition-mobility", "correlation", "onsager", "static-tracking",
        "jump-statistics", "coordination", "mmcfe",
    ];

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Command seam is instance-owned for parity with other CLI commands.")]
    public async Task<int> RunAsync(
        EvaluateCommandRequest request,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (!Queries.Contains(request.Query, StringComparer.Ordinal))
        {
            return Fatal(stderr, CliExitCode.Usage, "CLI001", $"Unknown evaluation query '{request.Query}'.");
        }

        if (!WhereExpression.TryParse(request.Where, out var where, out var whereError))
        {
            return Fatal(stderr, CliExitCode.Usage, "CLI001", whereError!);
        }

        if (request.Jobs is not null && JobSelection.ValidateSyntax(request.Jobs) is { } jobsError)
        {
            return Fatal(stderr, CliExitCode.Usage, "CLI005", jobsError);
        }

        var format = request.Format;
        if (string.Equals(format, "parquet", StringComparison.Ordinal))
        {
            return Fatal(
                stderr,
                CliExitCode.Usage,
                "CLI001",
                "Parquet output is deferred; use --format csv or --format json.",
                "Parquet export is not available in this release.");
        }

        if (format is not ("csv" or "json"))
        {
            return Fatal(stderr, CliExitCode.Usage, "CLI001", $"Unknown output format '{format}'. Use csv or json.");
        }

        if (request.Parallel is { } requestedParallel && requestedParallel is < 1 or > 256)
        {
            return Fatal(stderr, CliExitCode.Usage, "CLI001", "--parallel must be between 1 and 256.");
        }

        if (request.CoordinationMode is not null && request.CoordinationMode is not ("cell" or "local"))
        {
            return Fatal(stderr, CliExitCode.Usage, "CLI001", "--coordination-mode must be cell or local.");
        }

        if (request.MaxDistanceAngstrom is { } distance &&
            (!double.IsFinite(distance) || distance <= 0))
        {
            return Fatal(stderr, CliExitCode.Usage, "CLI001", "--max-distance must be a finite positive value.");
        }

        if (request.TemperatureK is { } temperature && (!double.IsFinite(temperature) || temperature <= 0))
        {
            return Fatal(stderr, CliExitCode.Usage, "CLI001", "--temperature must be a finite positive value.");
        }

        if (request.Query != "coordination" &&
            (request.CoordinationMode is not null || request.MaxDistanceAngstrom is not null))
        {
            return Fatal(
                stderr,
                CliExitCode.Usage,
                "CLI001",
                "--coordination-mode and --max-distance are valid only with --query coordination.");
        }

        if (request.Query != "mmcfe" && request.TemperatureK is not null)
        {
            return Fatal(stderr, CliExitCode.Usage, "CLI001", "--temperature is valid only with --query mmcfe.");
        }

        var input = PackageInput.CheckReadable(request.PackagePath);
        if (input is not null)
        {
            return Fatal(stderr, CliExitCode.Io, input.Code, input.Message, input.Hint);
        }

        var packagePath = Path.GetFullPath(request.PackagePath);
        var resultsPath = Path.GetFullPath(
            request.ResultsPath ?? Path.ChangeExtension(packagePath, ".msr"));
        if (!File.Exists(resultsPath) || Directory.Exists(resultsPath))
        {
            return Fatal(
                stderr,
                CliExitCode.Io,
                "CLI002",
                $"The results store '{resultsPath}' does not exist or is not a file.");
        }

        var directory = request.Directory is null
            ? Path.GetDirectoryName(packagePath)!
            : Path.GetFullPath(request.Directory);
        if (!Directory.Exists(directory))
        {
            return Fatal(
                stderr,
                CliExitCode.Io,
                "CLI002",
                $"The job-folder directory '{directory}' does not exist.");
        }

        string? outputPath = null;
        if (request.OutputPath is not null)
        {
            outputPath = Path.GetFullPath(request.OutputPath);
            var outputDirectory = Path.GetDirectoryName(outputPath);
            if (string.IsNullOrEmpty(outputDirectory) || !Directory.Exists(outputDirectory) ||
                Directory.Exists(outputPath))
            {
                return Fatal(
                    stderr,
                    CliExitCode.Io,
                    "CLI002",
                    $"The output path '{outputPath}' cannot be written.");
            }
        }

        ResultPackage package;
        try
        {
            package = await ResultPackage.OpenAsync(
                new ResultPackageOptions
                {
                    PackagePath = packagePath,
                    ResultsPath = resultsPath,
                    JobsRoot = directory,
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ResultsException exception)
        {
            return Fatal(stderr, CliExitCode.Invalid, exception.Code, exception.Message);
        }
        catch (OperationCanceledException)
        {
            return Fatal(stderr, CliExitCode.Cancelled, "CLI006", "The command was cancelled.");
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or NotSupportedException
                                              or System.Security.SecurityException)
        {
            return Fatal(stderr, CliExitCode.Io, "CLI002", $"Could not read the evaluation inputs: {exception.Message}");
        }

        await using (package)
        {
            try
            {
                return await RunWithPackageAsync(
                    request,
                    package,
                    packagePath,
                    resultsPath,
                    directory,
                    format,
                    outputPath,
                    where!,
                    stdout,
                    stderr,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return Fatal(stderr, CliExitCode.Cancelled, "CLI006", "The command was cancelled.");
            }
            catch (ResultsException exception)
            {
                return Fatal(stderr, CliExitCode.Invalid, exception.Code, exception.Message);
            }
            catch (Exception exception) when (exception is IOException
                                                  or UnauthorizedAccessException
                                                  or NotSupportedException
                                                  or System.Security.SecurityException)
            {
                return Fatal(stderr, CliExitCode.Io, "CLI002", $"Evaluation I/O failed: {exception.Message}");
            }
        }
    }

    private static async Task<int> RunWithPackageAsync(
        EvaluateCommandRequest request,
        ResultPackage package,
        string packagePath,
        string resultsPath,
        string directory,
        string format,
        string? outputPath,
        WhereExpression where,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        var allJobs = new List<JobInfo>();
        await foreach (var job in package.QueryJobsAsync(JobQuery.All, cancellationToken).ConfigureAwait(false))
        {
            allJobs.Add(job);
        }

        var packageIds = new SortedSet<int>(allJobs.Select(static job => job.JobId));
        IReadOnlyList<int> requestedIds;
        if (request.Jobs is null || string.Equals(request.Jobs.Trim(), "all", StringComparison.Ordinal))
        {
            requestedIds = [.. packageIds];
        }
        else
        {
            var resolution = ResolveJobSelection(request.Jobs, packageIds);
            if (resolution.Error is not null)
            {
                return Fatal(stderr, CliExitCode.Usage, "CLI005", resolution.Error);
            }

            requestedIds = resolution.Ids;
        }

        var selectedJobs = allJobs
            .Where(job => requestedIds.Contains(job.JobId))
            .Where(where.Matches)
            .OrderBy(static job => job.JobId)
            .ToArray();
        var selectedIds = selectedJobs.Select(static job => job.JobId).ToArray();
        var jobsExpression = selectedIds.Length == packageIds.Count && selectedIds.Length > 0
            ? "all"
            : JobSelection.Normalize(selectedIds);
        var parallel = request.Parallel ?? Math.Clamp(Math.Min(Environment.ProcessorCount, Math.Max(1, selectedIds.Length)), 1, 256);
        var options = new EvaluationOptions
        {
            MaxDegreeOfParallelism = parallel,
            SkipVacancies = !request.IncludeVacancies,
            YieldImmobile = request.YieldImmobile,
            Coordination = new CoordinationOptions
            {
                Mode = request.CoordinationMode == "local"
                    ? CoordinationAggregation.Local
                    : CoordinationAggregation.CellSite,
                MaxDistanceAngstrom = request.Query == "coordination"
                    ? request.MaxDistanceAngstrom ?? 4.0
                    : 4.0,
            },
            Mmcfe = new MmcfeOptions { TemperatureK = request.TemperatureK },
        };
        var query = new JobQuery { JobIds = selectedIds };
        var (results, failures) = await RunEvaluationAsync(
            request.Query,
            package,
            query,
            options,
            cancellationToken).ConfigureAwait(false);

        var diagnostics = new List<ReportDiagnostic>();
        foreach (var failure in failures)
        {
            diagnostics.Add(new ReportDiagnostic(
                failure.Error.Code,
                "error",
                MessageWithJobId(failure),
                null,
                failure.Error.JobId is { } id ? $"Inspect job {id} and its collected state." : null,
                []));
        }

        var rows = new List<EvaluationRow>();
        var units = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var jobById = selectedJobs.ToDictionary(static job => job.JobId);
        var resultByJob = results.OfType<object>().ToArray();
        var resultJobIds = resultByJob
            .Select(result => (int)result.GetType().GetProperty("JobId")!.GetValue(result)!)
            .ToArray();
        for (var index = 0; index < resultByJob.Length; index++)
        {
            var job = jobById[resultJobIds[index]];
            var model = await package.LoadModelAsync(job.ModelSignature, cancellationToken).ConfigureAwait(false);
            var (mappedRows, mappedUnits) = EvaluationRowMapper.Map(request.Query, job, model, resultByJob[index]);
            rows.AddRange(mappedRows);
            foreach (var pair in mappedUnits)
            {
                units[pair.Key] = pair.Value;
            }
        }

        var exitCode = failures.Length == 0 ? CliExitCode.Success : results.Count > 0 ? CliExitCode.Partial : CliExitCode.Invalid;
        var parameters = new EvaluationParameters(
            packagePath,
            resultsPath,
            directory,
            request.Query,
            request.Where,
            jobsExpression,
            selectedIds,
            parallel,
            !request.IncludeVacancies,
            request.YieldImmobile,
            request.Query == "coordination" ? request.CoordinationMode ?? "cell" : null,
            request.Query == "coordination" ? request.MaxDistanceAngstrom ?? 4.0 : null,
            request.TemperatureK,
            format,
            outputPath);
        var report = new EvaluationReport(
            ContractVersions.EvaluationReportVersion,
            "evaluation",
            Ok: exitCode == 0,
            exitCode,
            ReportEnvelope.Count(diagnostics),
            diagnostics,
            request.Query,
            parameters,
            units,
            EvaluationRowSchema.JsonColumns.ToArray(),
            rows);

        foreach (var diagnostic in report.Diagnostics)
        {
            stderr.WriteLine($"{diagnostic.Code}: {diagnostic.Message}");
        }

        if (outputPath is not null)
        {
            if ((exitCode == CliExitCode.Success || exitCode == CliExitCode.Partial) && results.Count > 0)
            {
                var content = format == "json"
                    ? EvaluationOutputWriter.SerializeJson(report)
                    : EvaluationOutputWriter.SerializeCsv(report);
                try
                {
                    WriteAtomic(outputPath, content);
                }
                catch (Exception exception) when (exception is IOException
                                                      or UnauthorizedAccessException
                                                      or NotSupportedException
                                                      or System.Security.SecurityException)
                {
                    return Fatal(
                        stderr,
                        CliExitCode.Io,
                        "CLI002",
                        $"Could not write evaluation output '{outputPath}': {exception.Message}");
                }
            }

            return exitCode;
        }

        if (format == "json")
        {
            EvaluationOutputWriter.WriteJson(stdout, report);
        }
        else
        {
            EvaluationOutputWriter.WriteCsv(stdout, report);
        }

        return exitCode;
    }

    private static async Task<(List<object> Results, ImmutableArray<EvaluationFailure> Failures)> RunEvaluationAsync(
        string query,
        ResultPackage package,
        JobQuery jobQuery,
        EvaluationOptions options,
        CancellationToken cancellationToken)
    {
        return query switch
        {
            "particle-count" => await RunTypedAsync(new ParticleCountEvaluation(package, jobQuery, options), cancellationToken),
            "lattice-meta" => await RunTypedAsync(new LatticeMetaEvaluation(package, jobQuery, options), cancellationToken),
            "ensemble-meta" => await RunTypedAsync(new EnsembleMetaEvaluation(package, jobQuery, options), cancellationToken),
            "displacement" => await RunTypedAsync(new DisplacementEvaluation(package, jobQuery, options), cancellationToken),
            "msd" => await RunTypedAsync(new SquaredDisplacementEvaluation(package, jobQuery, options), cancellationToken),
            "diffusion" => await RunTypedAsync(new DiffusionEvaluation(package, jobQuery, options), cancellationToken),
            "mobility" => await RunTypedAsync(new MobilityEvaluation(package, jobQuery, options), cancellationToken),
            "transition-mobility" => await RunTypedAsync(new TransitionMobilityEvaluation(package, jobQuery, options), cancellationToken),
            "correlation" => await RunTypedAsync(new CorrelationEvaluation(package, jobQuery, options), cancellationToken),
            "onsager" => await RunTypedAsync(new OnsagerEvaluation(package, jobQuery, options), cancellationToken),
            "static-tracking" => await RunTypedAsync(new StaticTrackingEvaluation(package, jobQuery, options), cancellationToken),
            "jump-statistics" => await RunTypedAsync(new JumpStatisticsEvaluation(package, jobQuery, options), cancellationToken),
            "coordination" => options.Coordination.Mode == CoordinationAggregation.Local
                ? await RunTypedAsync(new LocalSiteCoordinationEvaluation(package, jobQuery, options), cancellationToken)
                : await RunTypedAsync(new CellSiteCoordinationEvaluation(package, jobQuery, options), cancellationToken),
            "mmcfe" => await RunTypedAsync(new MmcfeEvaluation(package, jobQuery, options), cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(query)),
        };
    }

    private static async Task<(List<object> Results, ImmutableArray<EvaluationFailure> Failures)> RunTypedAsync<TResult>(
        JobEvaluation<TResult> evaluation,
        CancellationToken cancellationToken)
        where TResult : class
    {
        var run = await evaluation.RunWithOutcomesAsync(cancellationToken).ConfigureAwait(false);
        return (run.Results.Cast<object>().ToList(), run.Failures);
    }

    private static void WriteAtomic(string path, string content)
    {
        var full = Path.GetFullPath(path);
        var temporary = full + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(content);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, full, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
            catch (IOException)
            {
                // Preserve the original write failure.
            }

            throw;
        }
    }

    private static string MessageWithJobId(EvaluationFailure failure)
    {
        var prefix = $"Job {failure.JobId.ToString(CultureInfo.InvariantCulture)}";
        return failure.Error.Message.StartsWith(prefix, StringComparison.Ordinal)
            ? failure.Error.Message
            : $"{prefix}: {failure.Error.Message}";
    }

    private static int Fatal(
        TextWriter stderr,
        int exitCode,
        string code,
        string message,
        string? hint = null)
    {
        stderr.WriteLine($"{code}: {message}" + (hint is null ? string.Empty : $" Hint: {hint}"));
        return exitCode;
    }

    private static (IReadOnlyList<int> Ids, string? Error) ResolveJobSelection(
        string expression,
        SortedSet<int> packageIds)
    {
        var selected = new SortedSet<int>();
        foreach (var raw in expression.Split(','))
        {
            var item = raw.Trim();
            var dash = item.IndexOf('-');
            if (dash < 0)
            {
                if (!int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                    id <= 0 || !packageIds.Contains(id))
                {
                    return ([], $"Job id '{item}' is not present in the package.");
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
                if (!packageIds.Contains(id))
                {
                    return ([], $"Job id {id.ToString(CultureInfo.InvariantCulture)} is not present in the package.");
                }

                selected.Add(id);
            }
        }

        return selected.Count == 0
            ? ([], "The job selection selects no jobs.")
            : ([.. selected], null);
    }
}
