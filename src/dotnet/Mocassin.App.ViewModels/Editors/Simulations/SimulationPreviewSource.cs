// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects.Validation;
using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Simulations;

/// <summary>
/// Production adapter composing the existing shared compile/job-count host and the statistics service.
/// </summary>
internal sealed class SimulationPreviewSource : ISimulationPreviewSource
{
    private readonly ILatticePreviewSource latticePreviewSource;
    private readonly ModelStatisticsService statisticsService;

    /// <summary>
    /// Initializes the preview source.
    /// </summary>
    public SimulationPreviewSource(
        ILatticePreviewSource latticePreviewSource,
        ModelStatisticsService statisticsService)
    {
        this.latticePreviewSource = latticePreviewSource
            ?? throw new ArgumentNullException(nameof(latticePreviewSource));
        this.statisticsService = statisticsService ?? throw new ArgumentNullException(nameof(statisticsService));
    }

    /// <inheritdoc />
    public LatticePreviewCompilation Compile(Project project, CancellationToken cancellationToken) =>
        latticePreviewSource.Compile(project, cancellationToken);

    /// <inheritdoc />
    public JobCountPreview? TryCreateJobCountPreview(
        Project project,
        JobTemplate template,
        SimulationId simulationId,
        out ImmutableArray<Diagnostic> diagnostics) =>
        latticePreviewSource.TryCreateJobCountPreview(project, template, simulationId, out diagnostics);

    /// <inheritdoc />
    public ModelStatistics? TryCreateStatistics(
        Project project,
        ValidationOptions options,
        out ImmutableArray<Diagnostic> diagnostics,
        CancellationToken cancellationToken = default) =>
        statisticsService.TryCreate(project, options, out diagnostics, cancellationToken);
}
