// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.Cli.CommandLine;
using Mocassin.Cli.CommandLine.Reports;
using Mocassin.Cli.Diagnostics;
using Mocassin.Contracts;
using Mocassin.Core.Diagnostics;

namespace Mocassin.Cli.Collect;

/// <summary>The <c>collect-v1</c> JSON report emitted by <c>mocassin collect</c>.</summary>
internal sealed record CollectReport(
    int SchemaVersion,
    string Kind,
    bool Ok,
    int ExitCode,
    ReportSummary Summary,
    IReadOnlyList<ReportDiagnostic> Diagnostics,
    string? PackagePath,
    string? PackageSignature,
    int PackageFormatVersion,
    string? ResultsPath,
    string? Directory,
    bool DryRun,
    bool ExternalStates,
    string? JobSelection,
    CollectReportCounts Counts,
    IReadOnlyList<CollectJobReport> Jobs);

/// <summary>The mutually exclusive collection outcome counts.</summary>
internal sealed record CollectReportCounts(int Collected, int Skipped, int Missing, int Invalid, int Failed);

/// <summary>One selected job outcome in the collect report.</summary>
internal sealed record CollectJobReport(int JobId, string Outcome, string? Status, string? Message);

/// <summary>Writes the <c>collect-v1</c> report in JSON and human forms.</summary>
internal static class CollectReportWriter
{
    public static void WriteJson(TextWriter writer, CollectReport report)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(report);
        JsonReportWriter.Write(writer, report);
    }

    public static void WriteHuman(TextWriter writer, CollectReport report)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(report);
        writer.WriteLine($"Package: {report.PackagePath ?? "-"}");
        writer.WriteLine($"Results: {report.ResultsPath ?? "-"}");
        writer.WriteLine($"Directory: {report.Directory ?? "-"}");
        writer.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Outcome: collected={report.Counts.Collected}, failed={report.Counts.Failed}, " +
            $"skipped={report.Counts.Skipped}, missing={report.Counts.Missing}, invalid={report.Counts.Invalid}"));
        foreach (var job in report.Jobs)
        {
            writer.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  job {job.JobId}: {job.Outcome}{(job.Status is null ? string.Empty : $" ({job.Status})")}{(string.IsNullOrEmpty(job.Message) ? string.Empty : $" - {job.Message}")}"));
        }

        writer.WriteLine(
            $"Summary: {report.Summary.Errors} error(s), {report.Summary.Warnings} warning(s), " +
            $"{report.Summary.Infos} info(s)");
        writer.WriteLine($"Result: {(report.Ok ? "ok" : "failed")} (exit {report.ExitCode})");
    }

    public static CollectReport UsageError(IReadOnlyList<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        var reportDiagnostics = CliDiagnosticFactory.ToReportDiagnostics(diagnostics);
        return Empty(CliExitCode.Usage, reportDiagnostics);
    }

    public static CollectReport Failure(int exitCode, IReadOnlyList<ReportDiagnostic> diagnostics) =>
        Empty(exitCode, diagnostics);

    private static CollectReport Empty(int exitCode, IReadOnlyList<ReportDiagnostic> diagnostics) =>
        new(
            ContractVersions.CollectReportVersion,
            "collect",
            Ok: false,
            exitCode,
            ReportEnvelope.Count(diagnostics),
            diagnostics,
            null,
            null,
            1,
            null,
            null,
            false,
            false,
            null,
            new CollectReportCounts(0, 0, 0, 0, 0),
            []);
}
