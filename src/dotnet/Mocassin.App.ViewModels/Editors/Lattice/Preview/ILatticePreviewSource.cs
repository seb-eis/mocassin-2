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
/// App-local seam over the Packages lattice-preview host. The panel depends on this interface so preview failure,
/// debounce, cache, and staleness behaviour can be tested without compiling the real model.
/// </summary>
/// <remarks>
/// The production adapter is a pass-through over <see cref="LatticePreviewHost"/>. The preview methods never
/// compile; only <see cref="Compile"/> does, through the shared validation + compiler path.
/// </remarks>
internal interface ILatticePreviewSource
{
    /// <summary>Validates and compiles one project snapshot for a preview.</summary>
    /// <param name="project">The immutable project snapshot.</param>
    /// <param name="cancellationToken">The caller-owned cancellation token.</param>
    /// <returns>The compilation handle and diagnostics.</returns>
    public LatticePreviewCompilation Compile(Project project, CancellationToken cancellationToken);

    /// <summary>Creates a lattice preview from a successful compilation.</summary>
    /// <param name="project">The current project.</param>
    /// <param name="compilation">The successful compilation handle.</param>
    /// <param name="request">The requested supercell.</param>
    /// <param name="dopings">The requested doping values.</param>
    /// <param name="diagnostics">The preview diagnostics.</param>
    /// <returns>The preview, or <see langword="null"/> on invalid user data.</returns>
    public LatticePreview? TryCreatePreview(
        Project project,
        LatticePreviewCompilation compilation,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings,
        out ImmutableArray<Diagnostic> diagnostics);

    /// <summary>Creates the simulation-scoped job-count preview.</summary>
    /// <param name="project">The current project.</param>
    /// <param name="jobTemplate">The template to inspect.</param>
    /// <param name="simulationId">The simulation that scopes the counts.</param>
    /// <param name="diagnostics">The job-count diagnostics.</param>
    /// <returns>The job-count preview, or <see langword="null"/> on invalid user data.</returns>
    public JobCountPreview? TryCreateJobCountPreview(
        Project project,
        JobTemplate jobTemplate,
        SimulationId simulationId,
        out ImmutableArray<Diagnostic> diagnostics);
}
