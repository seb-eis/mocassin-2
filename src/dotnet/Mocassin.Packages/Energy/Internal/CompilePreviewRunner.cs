// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Project;
using Mocassin.Packages.Projects;

namespace Mocassin.Packages.Energy.Internal;

/// <summary>
/// The shared validate + compile + map implementation of the explicit energy compile preview.
/// </summary>
internal static class CompilePreviewRunner
{
    /// <summary>
    /// Creates the compiled summary for one project snapshot.
    /// </summary>
    public static EnergyCompilePreview Create(Project project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();

        var validation = ProjectValidationService.Validate(project);
        if (validation.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return Failure(validation);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = new ModelCompiler().Compile(project, cancellationToken: cancellationToken);
        if (!result.IsSuccess || result.Model is null)
        {
            return Failure(result.Diagnostics);
        }

        var counts = CompilationCounts.FromModel(result.Model);
        return new EnergyCompilePreview(
            result.Report.ModelSignature,
            counts.StablePositions,
            counts.PairGeometries,
            counts.PairTables,
            counts.ClusterTables,
            counts.ClusterOccupations,
            counts.Rules,
            counts.Collections,
            counts.Simulations,
            result.Diagnostics);
    }

    private static EnergyCompilePreview Failure(ImmutableArray<Diagnostic> diagnostics) =>
        new(null, 0, 0, 0, 0, 0, 0, 0, 0, diagnostics);
}
