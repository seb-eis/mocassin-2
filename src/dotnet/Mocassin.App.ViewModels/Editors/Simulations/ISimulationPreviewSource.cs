// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects.Validation;
using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Simulations;

/// <summary>
/// App-local seam over the shared compile, job-count, and statistics services used by the simulation preview.
/// </summary>
internal interface ISimulationPreviewSource
{
    /// <summary>Validates and compiles one project snapshot for a preview.</summary>
    public LatticePreviewCompilation Compile(Project project, CancellationToken cancellationToken);

    /// <summary>Creates the simulation-scoped job-count preview of one template.</summary>
    public JobCountPreview? TryCreateJobCountPreview(
        Project project,
        JobTemplate template,
        SimulationId simulationId,
        out ImmutableArray<Diagnostic> diagnostics);

    /// <summary>Creates the advisory model statistics at the requested cell counts.</summary>
    public ModelStatistics? TryCreateStatistics(
        Project project,
        ValidationOptions options,
        out ImmutableArray<Diagnostic> diagnostics,
        CancellationToken cancellationToken = default);
}
