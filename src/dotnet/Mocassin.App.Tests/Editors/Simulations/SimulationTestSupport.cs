// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.Simulations;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects.Validation;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Shared simulation-editor fixtures: the production preview source over the shared host/statistics services, a
/// configurable fake, sample loaders, and snapshot/session helpers.
/// </summary>
internal static class SimulationTestSupport
{
    public static ISimulationPreviewSource RealSource() =>
        new SimulationPreviewSource(
            new LatticePreviewSource(new LatticePreviewHost(new LatticePreviewService())),
            new ModelStatisticsService(
                new StructurePreviewService(),
                new EnergyPreviewService(),
                new TransitionPreviewService()));

    public static SimulationEditorViewModel Editor(
        ProjectWorkspaceEntry entry,
        ISimulationPreviewSource? source = null,
        ITransitionPreviewService? transitionPreview = null,
        ISimulationDependencyHasher? dependencyHasher = null,
        Action? openProblems = null) =>
        Editor(entry.Session, source, transitionPreview, dependencyHasher, openProblems);

    public static SimulationEditorViewModel Editor(
        ProjectSession session,
        ISimulationPreviewSource? source = null,
        ITransitionPreviewService? transitionPreview = null,
        ISimulationDependencyHasher? dependencyHasher = null,
        Action? openProblems = null) =>
        new(
            session,
            new ShellRegionsViewModel(),
            transitionPreview ?? new TransitionPreviewService(),
            source ?? RealSource(),
            new ProjectModelHasher(),
            dependencyHasher ?? new SimulationDependencyHasher(),
            new InlineUiDispatcher(),
            openProblems);

    public static Task<ProjectWorkspaceEntry> LoadKmcAsync() =>
        ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");

    public static Task<ProjectWorkspaceEntry> LoadMmcAsync() =>
        ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");

    public static Task<ProjectWorkspaceEntry> LoadJobSampleAsync() =>
        ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");

    public static async Task<FakeSimulationPreviewSource> SuccessfulFakeSourceAsync()
    {
        var job = await LoadJobSampleAsync();
        var real = RealSource();
        var compilation = real.Compile(job.Project, CancellationToken.None);
        Assert.True(compilation.IsSuccess);
        var statistics = real.TryCreateStatistics(
            job.Project,
            new ValidationOptions { IncludeStatistics = true },
            out var statisticsDiagnostics);
        Assert.NotNull(statistics);
        return new FakeSimulationPreviewSource(real)
        {
            CompileFactory = (_, _) => compilation,
            StatisticsFactory = (_, _) => (statistics, statisticsDiagnostics),
        };
    }

    public static ProjectSession CreateStandalone(ProjectModel project, string path) =>
        ProjectSession.CreateStandalone(project, path);

    public static async Task<ProjectSession> RevalidatedSessionAsync(ProjectModel project, string path)
    {
        var session = ProjectSession.CreateStandalone(project, path);
        await session.ValidationCoordinator.RevalidateAsync();
        return session;
    }

    public static ProjectModel WithSimulations(ProjectModel project, IEnumerable<Simulation> simulations) =>
        project with
        {
            Model = project.Model with { Simulations = [.. simulations] },
        };

    public static ProjectModel WithSimulation(ProjectModel project, Simulation simulation) =>
        WithSimulations(
            project,
            (project.Model.Simulations.IsDefault ? [] : project.Model.Simulations)
                .Where(candidate => candidate.Id != simulation.Id)
                .Append(simulation));

    public static ProjectModel WithKineticTransitions(ProjectModel project, int count)
    {
        var first = project.KineticTransitions.IsDefault ? [] : project.KineticTransitions;
        if (first.Length == 0)
        {
            throw new InvalidOperationException("The fixture has no kinetic transition chain.");
        }

        var builder = ImmutableArray.CreateBuilder<KineticTransition>();
        for (var index = 0; index < count; index++)
        {
            var source = first[index % first.Length];
            builder.Add(source with
            {
                Id = KineticTransitionId.Create(Guid.Parse($"00000000-0000-0000-0000-{index + 1:D12}")),
                Name = $"Transition {index + 1}",
            });
        }

        return project with
        {
            Model = project.Model with { KineticTransitions = builder.ToImmutable() },
        };
    }

    public static SimulationDetailViewModel NewForm(SimulationEditorViewModel editor)
    {
        editor.AddCommand.Execute(null);
        return Assert.IsType<SimulationDetailViewModel>(editor.Detail);
    }

    public static SimulationDetailViewModel SelectSimulation(SimulationEditorViewModel editor, SimulationId id)
    {
        Assert.True(editor.RequestSelection(id.Value));
        return Assert.IsType<SimulationDetailViewModel>(editor.Detail);
    }

    public static KineticSimulation Kinetic(ProjectModel project, string name = "KMC simulation")
    {
        var transition = project.KineticTransitions.IsDefault ? [] : project.KineticTransitions;
        return new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = name,
            TransitionIds = transition.Length == 0 ? [] : [TransitionRef.From(transition[0].Id)],
        };
    }

    public static MetropolisSimulation Metropolis(ProjectModel project, string name = "MMC simulation")
    {
        var transition = project.MetropolisTransitions.IsDefault ? [] : project.MetropolisTransitions;
        return new MetropolisSimulation
        {
            Id = SimulationId.New(),
            Name = name,
            TransitionIds = transition.Length == 0 ? [] : [TransitionRef.From(transition[0].Id)],
        };
    }

    public static JobTemplate MinimalTemplate(Simulation simulation, string name = "Template") =>
        new(JobTemplateId.New(), name)
        {
            Collections =
            [
                new JobCollection(
                    JobCollectionId.New(),
                    "Default",
                    simulation.Id,
                    Configs:
                    [
                        new JobConfig(
                            JobConfigId.New(),
                            "Default",
                            new LatticeRequest(10, 10, 10),
                            Dopings: []),
                    ]),
            ],
        };
}

/// <summary>
/// Configurable simulation preview source with call counters and optional real delegation.
/// </summary>
internal sealed class FakeSimulationPreviewSource : ISimulationPreviewSource
{
    private readonly ISimulationPreviewSource? real;

    public FakeSimulationPreviewSource(ISimulationPreviewSource? real = null)
    {
        this.real = real;
    }

    public int CompileCalls { get; private set; }

    public int StatisticsCalls { get; private set; }

    public int JobCountCalls { get; private set; }

    public Func<ProjectModel, CancellationToken, LatticePreviewCompilation>? CompileFactory { get; set; }

    public Func<ProjectModel, ValidationOptions, (ModelStatistics? Statistics, ImmutableArray<Diagnostic> Diagnostics)>?
        StatisticsFactory
    { get; set; }

    public Func<ProjectModel, JobTemplate, SimulationId, (JobCountPreview? Preview, ImmutableArray<Diagnostic> Diagnostics)>?
        JobCountFactory
    { get; set; }

    public LatticePreviewCompilation Compile(ProjectModel project, CancellationToken cancellationToken)
    {
        CompileCalls++;
        return CompileFactory?.Invoke(project, cancellationToken)
            ?? real?.Compile(project, cancellationToken)
            ?? LatticePreviewCompilation.Failed(
                [new Diagnostic("TEST", DiagnosticSeverity.Error, "No compile factory was configured.")]);
    }

    public JobCountPreview? TryCreateJobCountPreview(
        ProjectModel project,
        JobTemplate template,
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

            return real.TryCreateJobCountPreview(project, template, simulationId, out diagnostics);
        }

        var result = JobCountFactory(project, template, simulationId);
        diagnostics = result.Diagnostics;
        return result.Preview;
    }

    public ModelStatistics? TryCreateStatistics(
        ProjectModel project,
        ValidationOptions options,
        out ImmutableArray<Diagnostic> diagnostics,
        CancellationToken cancellationToken = default)
    {
        StatisticsCalls++;
        if (StatisticsFactory is null)
        {
            if (real is null)
            {
                diagnostics = [];
                return null;
            }

            return real.TryCreateStatistics(project, options, out diagnostics, cancellationToken);
        }

        var result = StatisticsFactory(project, options);
        diagnostics = result.Diagnostics;
        return result.Statistics;
    }
}
