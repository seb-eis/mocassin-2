// SPDX-License-Identifier: MIT

using Mocassin.Cli.CommandLine.Reports;

namespace Mocassin.Cli.Evaluate;

/// <summary>The <c>evaluation-v1</c> JSON report.</summary>
internal sealed record EvaluationReport(
    int SchemaVersion,
    string Kind,
    bool Ok,
    int ExitCode,
    ReportSummary Summary,
    IReadOnlyList<ReportDiagnostic> Diagnostics,
    string Query,
    EvaluationParameters Parameters,
    IReadOnlyDictionary<string, string> Units,
    IReadOnlyList<string> Columns,
    IReadOnlyList<EvaluationRow> Rows);
