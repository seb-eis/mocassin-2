// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice.Preview;

/// <summary>
/// The production adapter over <see cref="LatticePreviewHost"/>.
/// </summary>
internal sealed class LatticePreviewSource : ILatticePreviewSource
{
    private readonly LatticePreviewHost host;

    /// <summary>
    /// Initializes the adapter.
    /// </summary>
    /// <param name="host">The Packages host.</param>
    public LatticePreviewSource(LatticePreviewHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <inheritdoc />
    public LatticePreviewCompilation Compile(Project project, CancellationToken cancellationToken) =>
        host.Compile(project, cancellationToken);

    /// <inheritdoc />
    public LatticePreview? TryCreatePreview(
        Project project,
        LatticePreviewCompilation compilation,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings,
        out ImmutableArray<Diagnostic> diagnostics) =>
        host.TryCreatePreview(project, compilation, request, dopings, out diagnostics);

    /// <inheritdoc />
    public JobCountPreview? TryCreateJobCountPreview(
        Project project,
        JobTemplate jobTemplate,
        SimulationId simulationId,
        out ImmutableArray<Diagnostic> diagnostics) =>
        host.TryCreateJobCountPreview(project, jobTemplate, simulationId, out diagnostics);
}
