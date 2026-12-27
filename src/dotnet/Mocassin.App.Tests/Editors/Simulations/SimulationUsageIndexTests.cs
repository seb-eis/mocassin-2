// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Usage;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the simulation-related usage edges and their navigation/blocking semantics.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationUsageIndexTests
{
    [Fact]
    public async Task TransitionUsageIsBlockingAndNavigatesToTheSimulationEditor()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var transition = entry.Project.KineticTransitions[0];
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Usage");
        var project = SimulationTestSupport.WithSimulation(entry.Project, simulation);
        var index = ModelUsageIndex.Create(project);

        var usage = Assert.Single(
            index.GetDependents(ModelObjectRef.KineticTransition(transition.Id)),
            candidate => candidate.Kind == ModelUsageKind.Simulation);
        Assert.True(usage.IsBlocking);
        Assert.True(usage.IsNavigable);
        Assert.Equal(simulation.Id, SimulationIdOf(usage));
        Assert.Equal(ModelEditorDomains.Simulation, usage.Reference.Domain);
    }

    [Fact]
    public async Task JobTemplateUsageBlocksSimulationDeleteAndRemainsNonNavigable()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var index = ModelUsageIndex.Create(entry.Project);

        var usages = index.GetDependents(ModelObjectRef.Simulation(simulation.Id))
            .Where(candidate => candidate.Kind == ModelUsageKind.JobTemplate)
            .ToArray();
        Assert.Equal(2, usages.Length);
        Assert.All(usages, usage =>
        {
            Assert.True(usage.IsBlocking);
            Assert.True(usage.IsNavigable);
            Assert.Equal("Ceria temperature and doping sweep", usage.DisplayName);
        });
    }

    [Fact]
    public async Task SimulationInspectorShowsTransitionAndJobTemplateCounts()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var inspector = Assert.IsType<Mocassin.App.ViewModels.Shell.InspectorSummaryViewModel>(
            editor.CreateInspector());
        Assert.Contains(inspector.Details, line => line.Contains("Assigned transitions: 1", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, line => line.Contains("Job templates: 1", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, line => line.Contains("2 usage(s)", StringComparison.Ordinal));
    }

    private static Mocassin.Core.Ids.SimulationId SimulationIdOf(ModelUsageEntry entry) =>
        Mocassin.Core.Ids.SimulationId.Create(entry.Reference.ObjectId);
}
