// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using ProjectModel = Mocassin.Core.Project.Project;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Shared doping-editor fixtures: a real preview source over the shared Packages host and a configurable fake for
/// failure, cache, job-count, and debounce evidence.
/// </summary>
internal static class DopingTestSupport
{
    /// <summary>Creates the production preview source over the shared host.</summary>
    public static ILatticePreviewSource RealSource() =>
        new LatticePreviewSource(new LatticePreviewHost(new LatticePreviewService()));

    /// <summary>Creates a doping editor over one session.</summary>
    public static DopingEditorViewModel Editor(
        ProjectWorkspaceEntry entry,
        ILatticePreviewSource? source = null,
        ManualTimeProvider? clock = null,
        IUiDispatcher? dispatcher = null) =>
        Editor(entry.Session, source, clock, dispatcher);

    /// <summary>Creates a doping editor over one session.</summary>
    public static DopingEditorViewModel Editor(
        ProjectSession session,
        ILatticePreviewSource? source = null,
        ManualTimeProvider? clock = null,
        IUiDispatcher? dispatcher = null) =>
        new(
            session,
            new ShellRegionsViewModel(),
            source ?? RealSource(),
            new ProjectModelHasher(),
            clock ?? new ManualTimeProvider(),
            dispatcher ?? new InlineUiDispatcher());

    /// <summary>Creates a standalone doping preview panel over one project.</summary>
    public static DopingPreviewViewModel Preview(
        ProjectModel project,
        ILatticePreviewSource? source = null,
        ManualTimeProvider? clock = null,
        IUiDispatcher? dispatcher = null) =>
        new(
            project,
            source ?? RealSource(),
            new ProjectModelHasher(),
            clock ?? new ManualTimeProvider(),
            dispatcher ?? new InlineUiDispatcher());

    /// <summary>Creates a real compiled handle for a project.</summary>
    public static LatticePreviewCompilation Compile(ProjectModel project) =>
        RealSource().Compile(project, CancellationToken.None);
}

/// <summary>
/// A configurable preview source. Compilation defaults to a real shared-host compile when a project is supplied; the
/// preview and job-count factories let a test return discriminating values or failures.
/// </summary>
internal sealed class FakeLatticePreviewSource : ILatticePreviewSource
{
    private readonly ILatticePreviewSource? real;

    /// <summary>Initializes the fake, optionally with a real source for compilation.</summary>
    /// <param name="real">The real source used for compilation when no factory is set.</param>
    public FakeLatticePreviewSource(ILatticePreviewSource? real = null)
    {
        this.real = real;
    }

    /// <summary>Gets the number of compile calls.</summary>
    public int CompileCalls { get; private set; }

    /// <summary>Gets the number of preview calls.</summary>
    public int PreviewCalls { get; private set; }

    /// <summary>Gets the number of job-count calls.</summary>
    public int JobCountCalls { get; private set; }

    /// <summary>Gets or sets the optional compile factory.</summary>
    public Func<ProjectModel, CancellationToken, LatticePreviewCompilation>? CompileFactory { get; set; }

    /// <summary>Gets or sets the optional preview factory.</summary>
    public Func<ProjectModel, LatticePreviewCompilation, LatticeRequest, ImmutableArray<DopingValue>, (LatticePreview? Preview, ImmutableArray<Diagnostic> Diagnostics)>? PreviewFactory { get; set; }

    /// <summary>Gets or sets the optional job-count factory.</summary>
    public Func<ProjectModel, JobTemplate, SimulationId, (JobCountPreview? Preview, ImmutableArray<Diagnostic> Diagnostics)>? JobCountFactory { get; set; }

    /// <inheritdoc />
    public LatticePreviewCompilation Compile(ProjectModel project, CancellationToken cancellationToken)
    {
        CompileCalls++;
        return CompileFactory?.Invoke(project, cancellationToken)
            ?? real?.Compile(project, cancellationToken)
            ?? LatticePreviewCompilation.Failed(
                [new Diagnostic("TEST", DiagnosticSeverity.Error, "No compile factory was configured.")]);
    }

    /// <inheritdoc />
    public LatticePreview? TryCreatePreview(
        ProjectModel project,
        LatticePreviewCompilation compilation,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        PreviewCalls++;
        if (PreviewFactory is null)
        {
            if (real is null)
            {
                diagnostics = [];
                return null;
            }

            return real.TryCreatePreview(project, compilation, request, dopings, out diagnostics);
        }

        var result = PreviewFactory(project, compilation, request, dopings);
        diagnostics = result.Diagnostics;
        return result.Preview;
    }

    /// <inheritdoc />
    public JobCountPreview? TryCreateJobCountPreview(
        ProjectModel project,
        JobTemplate jobTemplate,
        SimulationId simulationId,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        JobCountCalls++;
        if (JobCountFactory is null)
        {
            if (real is null)
            {
                diagnostics = [];
                return null;
            }

            return real.TryCreateJobCountPreview(project, jobTemplate, simulationId, out diagnostics);
        }

        var result = JobCountFactory(project, jobTemplate, simulationId);
        diagnostics = result.Diagnostics;
        return result.Preview;
    }
}
