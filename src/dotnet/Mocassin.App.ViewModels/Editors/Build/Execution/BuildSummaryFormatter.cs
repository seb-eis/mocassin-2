// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Packages.Build;
using Mocassin.Packages.SimulationPackage;
using Mocassin.Results.Packages;

namespace Mocassin.App.ViewModels.Editors.Build.Execution;

/// <summary>
/// Formats deterministic build result summaries matching the package inspection projection.
/// </summary>
internal static class BuildSummaryFormatter
{
    /// <summary>
    /// Formats the selected effective recipe.
    /// </summary>
    /// <param name="selection">The effective selection.</param>
    /// <returns>The summary text.</returns>
    public static string FormatSelection(BuildSelection? selection)
    {
        if (selection is null)
        {
            return "No selection resolved.";
        }

        var build = selection.BuildTemplate is null
            ? "project defaults"
            : $"{selection.BuildTemplate.Name} ({selection.BuildTemplate.Id.Value:D})";
        var parameterization = selection.Parameterization is null
            ? "implicit default parameterization"
            : $"{selection.Parameterization.Name} ({selection.Parameterization.Id.Value:D})";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Build template: {build}; Job template: {selection.JobTemplate.Name} ({selection.JobTemplate.Id.Value:D}); Parameterization: {parameterization}; Output name: {selection.OutputName ?? "(project default)"}");
    }

    /// <summary>
    /// Formats the package counts and path.
    /// </summary>
    /// <param name="result">The build result.</param>
    /// <param name="inspection">The optional verification/inspection projection.</param>
    /// <param name="verificationStatus">The verification state text.</param>
    /// <returns>The summary text.</returns>
    public static string FormatSummary(
        BuildResult result,
        PackageInspection? inspection = null,
        string? verificationStatus = null)
    {
        var lines = new List<string>
        {
            FormatSelection(result.Selection),
        };
        if (result.Package is { } package)
        {
            lines.Add($"Package: {package.Path}");
            lines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Size: {package.SizeBytes} bytes; jobs: {package.JobCount}; models: {package.ModelCount}; lattices: {package.LatticeCount}; reuse: {package.LatticeReuseFactor.ToString("0.###", CultureInfo.InvariantCulture)}"));
        }
        else if (result.Preview is { } preview)
        {
            lines.Add($"Preview jobs: {preview.TotalJobs}");
        }

        if (result.JobSelection is { } jobs)
        {
            lines.Add($"Job selection: {jobs.Expression}; expanded: {jobs.ExpandedCount}; selected: {jobs.SelectedCount}");
        }

        if (result.Identity.ModelSignature is { Length: > 0 } modelSignature)
        {
            lines.Add($"Model signature: {modelSignature}");
        }

        if (result.Identity.ParameterizationSignature is { Length: > 0 } parameterizationSignature)
        {
            lines.Add($"Parameterization signature: {parameterizationSignature}");
        }

        lines.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"Status: {result.Status}; failure: {result.Failure}; elapsed: {result.Elapsed.TotalSeconds:0.###} s"));
        if (inspection is not null)
        {
            lines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Inspection: format {inspection.FormatVersion}; lattices {inspection.LatticeCount}; jobs {inspection.JobCount}; temperature {inspection.MinTemperatureK.ToString("R", CultureInfo.InvariantCulture)}-{inspection.MaxTemperatureK.ToString("R", CultureInfo.InvariantCulture)} K; field {inspection.MinElectricFieldVm.ToString("R", CultureInfo.InvariantCulture)}-{inspection.MaxElectricFieldVm.ToString("R", CultureInfo.InvariantCulture)} V/m"));
        }

        if (!string.IsNullOrWhiteSpace(verificationStatus))
        {
            lines.Add($"Verification: {verificationStatus}");
        }

        if (!result.Diagnostics.IsDefaultOrEmpty)
        {
            lines.AddRange(result.Diagnostics.Select(diagnostic =>
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{diagnostic.Code} {diagnostic.Severity}: {diagnostic.Message}")));
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// Builds the combined diagnostics of a build result and verification report.
    /// </summary>
    /// <param name="result">The build result.</param>
    /// <param name="verification">The optional verification report.</param>
    /// <returns>The diagnostics.</returns>
    public static ImmutableArray<Mocassin.Core.Diagnostics.Diagnostic> CombinedDiagnostics(
        BuildResult result,
        PackageVerificationReport? verification)
    {
        var builder = ImmutableArray.CreateBuilder<Mocassin.Core.Diagnostics.Diagnostic>();
        if (!result.Diagnostics.IsDefault)
        {
            builder.AddRange(result.Diagnostics);
        }

        if (verification is not null && !verification.Diagnostics.IsDefault)
        {
            builder.AddRange(verification.Diagnostics);
        }

        return builder.ToImmutable();
    }
}
