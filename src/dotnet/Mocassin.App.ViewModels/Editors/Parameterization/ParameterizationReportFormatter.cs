// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Mocassin.Core.Model;
using Mocassin.Packages.Parameterization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// Formats the deterministic completeness/quality report text.
/// </summary>
internal static class ParameterizationReportFormatter
{
    /// <summary>
    /// Formats the quality report as Markdown.
    /// </summary>
    public static string Format(
        ProjectModel project,
        ParameterizationTemplate template,
        ParameterizationWorkspaceReport report,
        ImmutableArray<string> buildTemplates,
        string signatureStatus,
        string compiledModelSignature,
        string diffSummary)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"# Parameterization report — {template.Name}"));
        builder.AppendLine();
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Template ID: `{template.Id.Value:D}`"));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Signature status: {signatureStatus}"));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Model signature: `{template.ModelSignature}`"));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Compiled model signature: `{compiledModelSignature}`"));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Created (UTC): {template.CreatedUtc:yyyy-MM-dd HH:mm:ss}"));
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"- Build-template usage: {(buildTemplates.IsDefaultOrEmpty ? "none" : string.Join(", ", buildTemplates))}"));
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"- Diff summary: {(string.IsNullOrWhiteSpace(diffSummary) ? "none" : diffSummary)}"));
        builder.AppendLine();
        builder.AppendLine("## Completeness");
        builder.AppendLine();
        if (report.Summary is { } summary)
        {
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Stable pair tables: {summary.StablePairTableCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Unstable pair tables: {summary.UnstablePairTableCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Chiral pair tables: {summary.ChiralPairTableCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Group tables: {summary.GroupTableCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Kinetic rule sets: {summary.KineticTransitionRuleSetCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Non-parameterizable Metropolis rule sets: {summary.NonParameterizableRuleSetCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Required slots: {summary.RequiredSlotCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Set values: {summary.SetValueCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Unset values: {summary.UnsetValueCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Non-default values: {summary.NonDefaultValueCount}"));
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Chiral-linkage conflicts: {report.ChiralLinkageConflictCount}"));
            builder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"- Frequency range (all compiled rules): {FormatFrequency(summary.EffectiveFrequencyMinimumHz)} / "
                + $"{FormatFrequency(summary.EffectiveFrequencyMedianHz)} / {FormatFrequency(summary.EffectiveFrequencyMaximumHz)}"));
        }
        else
        {
            builder.AppendLine("- Summary unavailable (the model is not compiled).");
        }

        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Explicit zero pair entries: {report.ExplicitZeroPairCount}"));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Explicit zero group entries: {report.ExplicitZeroGroupCount}"));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Explicit zero site entries: {report.ExplicitZeroSiteCount}"));
        builder.AppendLine();
        builder.AppendLine("## Kinetic frequency distribution");
        builder.AppendLine();
        var distribution = report.FrequencyDistribution;
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"- Minimum / median / maximum: {FormatFrequency(distribution.MinimumHz)} / "
            + $"{FormatFrequency(distribution.MedianHz)} / {FormatFrequency(distribution.MaximumHz)}"));
        if (distribution.Histogram.IsDefaultOrEmpty)
        {
            builder.AppendLine("- Histogram: none.");
        }
        else
        {
            foreach (var bucket in distribution.Histogram)
            {
                builder.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"- Histogram {bucket.Label}: {bucket.Count}"));
            }
        }

        builder.AppendLine();
        builder.AppendLine("## Diagnostics");
        builder.AppendLine();
        if (report.Diagnostics.IsDefaultOrEmpty)
        {
            builder.AppendLine("None.");
        }
        else
        {
            foreach (var diagnostic in report.Diagnostics)
            {
                builder.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"- `{diagnostic.Code}` ({diagnostic.Severity}): {diagnostic.Message} — {diagnostic.Path}"));
            }
        }

        return builder.ToString();
    }

    private static string FormatFrequency(double? value) =>
        value is null ? "—" : string.Create(CultureInfo.InvariantCulture, $"{value.Value:G} Hz");
}
