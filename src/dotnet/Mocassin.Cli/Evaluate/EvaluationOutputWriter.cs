// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using Mocassin.Cli.CommandLine.Reports;

namespace Mocassin.Cli.Evaluate;

/// <summary>Writes JSON and sparse wide CSV evaluation output.</summary>
internal static class EvaluationOutputWriter
{
    private static readonly JsonSerializerOptions CompactOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    public static void WriteJson(TextWriter writer, EvaluationReport report)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(report);
        JsonReportWriter.Write(writer, report);
    }

    public static void WriteCsv(TextWriter writer, EvaluationReport report)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(report);
        writer.Write("# format=mocassin.evaluation.csv\n");
        writer.Write("# formatVersion=1\n");
        writer.Write("# query=" + report.Query + "\n");
        writer.Write("# parameters=" + JsonSerializer.Serialize(report.Parameters, CompactOptions) + "\n");
        writer.Write("# units=" + JsonSerializer.Serialize(report.Units, CompactOptions) + "\n");
        writer.Write(string.Join(",", EvaluationRowSchema.CsvColumns) + "\n");
        foreach (var row in report.Rows)
        {
            var cells = new[]
            {
                FormatInt(row.JobId),
                Csv(row.Collection),
                Csv(row.Config),
                FormatInt(row.Particle),
                Csv(row.Direction),
                FormatDouble(row.Value),
                Csv(row.Unit),
                Csv(row.Kind),
                FormatDouble(row.TemperatureK),
                FormatDouble(row.ElectricFieldVm),
                Csv(row.Status),
                Csv(row.Ensemble),
                Csv(row.ParticleSymbol),
                FormatDouble(row.Charge),
                row.Vacancy is null ? string.Empty : row.Vacancy.Value ? "true" : "false",
                FormatInt(row.Tracker),
                FormatInt(row.Transition),
                FormatInt(row.Site),
                FormatInt(row.Position),
                FormatInt(row.CellA),
                FormatInt(row.CellB),
                FormatInt(row.CellC),
                FormatInt(row.TargetParticle),
                Csv(row.TargetSymbol),
                FormatInt(row.PairI),
                FormatInt(row.PairJ),
                Csv(row.Histogram),
                FormatInt(row.Bin),
                FormatDouble(row.EnergyEv),
                FormatDouble(row.EnergyEvPerCell),
                FormatInt(row.Shell),
                FormatDouble(row.DistanceAngstrom),
                Csv(row.Variant),
                Csv(row.Quantity),
            };
            writer.Write(string.Join(",", cells) + "\n");
        }
    }

    public static string SerializeJson(EvaluationReport report)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteJson(writer, report);
        return writer.ToString();
    }

    public static string SerializeCsv(EvaluationReport report)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteCsv(writer, report);
        return writer.ToString();
    }

    private static string Csv(string? value)
    {
        if (value is null)
        {
            return string.Empty;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
    }

    private static string FormatInt(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string FormatDouble(double? value) =>
        value is { } number ? number.ToString("R", CultureInfo.InvariantCulture) : string.Empty;
}
