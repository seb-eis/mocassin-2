// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Simulations;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the simulation domain navigation, focus mapping/fallback, shell command, and the project-level SIM039
/// provider.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationNavigationTests
{
    private static readonly string[] documentedProperties =
    [
        "name",
        "kind",
        "temperatureK",
        "targetMcsp",
        "writeOutCount",
        "timeLimitSeconds",
        "minSuccessRate",
        "jobCount",
        "rngSeed",
        "executionFlags",
        "instruction",
        "preRunMcsp",
        "electricFieldModulusVm",
        "electricFieldDirection",
        "normalizationEnergyEv",
        "maxAttemptFrequencyHz",
        "breakTolerance",
        "breakSampleLengthMcsp",
        "breakSampleIntervalMcsp",
        "resultSampleMcsp",
    ];

    [Fact]
    public async Task SimulationDomainOpensSelectsAndFocusesEveryDocumentedProperty()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Navigation");
        var project = SimulationTestSupport.WithSimulation(entry.Project, simulation);
        using var editor = SimulationTestSupport.Editor(
            SimulationTestSupport.CreateStandalone(project, entry.Path));

        foreach (var property in documentedProperties)
        {
            Assert.True(editor.TryNavigate(
                new ModelPath(ModelEditorDomains.Simulation, simulation.Id.Value, property),
                NavigationIntent.FocusProperty));
            Assert.Equal(simulation.Id.Value, editor.Table.SelectedRow?.ObjectId);
            Assert.Equal(property, editor.PendingFocus);
            editor.ConsumePendingFocus();
        }

        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.Simulation, simulation.Id.Value, "transitionIds"),
            NavigationIntent.FocusProperty));
        Assert.Equal("transitionSection", editor.PendingFocus);
        editor.ConsumePendingFocus();

        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.Simulation, simulation.Id.Value),
            NavigationIntent.SelectObject));
        Assert.Equal(simulation.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }

    [Fact]
    public async Task StaleSimulationIdReturnsNullAndUnknownBadPropertyFallsBackToSection()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Fallback");
        var project = SimulationTestSupport.WithSimulation(entry.Project, simulation);
        using var editor = SimulationTestSupport.Editor(
            SimulationTestSupport.CreateStandalone(project, entry.Path));

        Assert.False(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.Simulation, Guid.NewGuid()),
            NavigationIntent.SelectObject));
        Assert.False(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.Simulation, Guid.NewGuid(), "name"),
            NavigationIntent.FocusProperty));

        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.Simulation, simulation.Id.Value, "unknownBadProperty"),
            NavigationIntent.FocusProperty));
        Assert.Equal(simulation.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Equal("generalSection", editor.PendingFocus);
        editor.ConsumePendingFocus();
    }

    [Fact]
    public async Task Sim039NavigationWithoutQualifyingSimulationDoesNotRequestFocus()
    {
        var entry = await SimulationTestSupport.LoadMmcAsync();
        var simulation = SimulationTestSupport.Metropolis(entry.Project, "MMC only");
        var project = SimulationTestSupport.WithSimulation(entry.Project, simulation);
        using var editor = SimulationTestSupport.Editor(
            SimulationTestSupport.CreateStandalone(project, entry.Path));
        var focusRequested = false;
        editor.FocusRequested += (_, _) => focusRequested = true;

        Assert.True(editor.NavigateToProjectSimulationsNote());
        Assert.Null(editor.PendingFocus);
        Assert.False(focusRequested);
        Assert.Null(editor.Table.SelectedRow);
    }

    [Fact]
    public Task ShellCommandModelOpenSimulationAndSim039NavigationWork() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var sample = await SimulationTestSupport.LoadKmcAsync();
                    var simulation = SimulationTestSupport.Kinetic(sample.Project, "Shell navigation");
                    var entry = new ProjectWorkspaceEntry(
                        SimulationTestSupport.WithSimulation(sample.Project, simulation),
                        sample.Path);
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);

                    Assert.NotNull(shell.Commands.Find("model.open.simulation"));
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Simulation, simulation.Id.Value),
                        NavigationIntent.Activate));
                    var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.IsType<SimulationEditorViewModel>(document.Editor);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Simulation, simulation.Id.Value, "transitionIds"),
                        NavigationIntent.FocusProperty));
                    Assert.Equal(simulation.Id.Value, document.Editor.Table.SelectedRow?.ObjectId);
                    Assert.Equal("transitionSection", document.Editor.PendingFocus);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath("model", Guid.Empty, "simulations"),
                        NavigationIntent.FocusProperty));
                    Assert.Equal(simulation.Id.Value, document.Editor.Table.SelectedRow?.ObjectId);
                    Assert.Equal("transitionSection", document.Editor.PendingFocus);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ModelDomainProviderOnlyHandlesSim039Path() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var sample = await SimulationTestSupport.LoadKmcAsync();
                    var simulation = SimulationTestSupport.Kinetic(sample.Project, "Model provider");
                    var entry = new ProjectWorkspaceEntry(
                        SimulationTestSupport.WithSimulation(sample.Project, simulation),
                        sample.Path);
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);

                    var provider = host.Services.GetServices<INavigationTargetProvider>()
                        .Single(candidate => candidate.Domains.Contains(ModelEditorDomains.Model));
                    Assert.IsType<SimulationProjectNavigationTargetProvider>(provider);
                    Assert.NotNull(await provider.CreateAsync(
                        new ModelPath("model", Guid.Empty, "simulations"),
                        NavigationIntent.FocusProperty,
                        CancellationToken.None));
                    Assert.Null(await provider.CreateAsync(
                        new ModelPath("model", Guid.Empty, "cellCounts"),
                        NavigationIntent.FocusProperty,
                        CancellationToken.None));
                    Assert.Null(await provider.CreateAsync(
                        new ModelPath("model", Guid.NewGuid(), "simulations"),
                        NavigationIntent.FocusProperty,
                        CancellationToken.None));
                }
                finally
                {
                    window.Close();
                }
            });
}
