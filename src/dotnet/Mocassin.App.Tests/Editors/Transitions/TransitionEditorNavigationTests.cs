// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Editors.Transitions.Mmc;
using Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;
using Mocassin.App.ViewModels.Editors.Transitions.StateChanges;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the descriptor split, the explorer/navigation/command registration of the transition domains, and the
/// fact that the 24A commands survive the second registrar.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class TransitionEditorNavigationTests
{
    [Fact]
    public void StaticDescriptorSetsAreDisjointAndAllIsTheirConcatenation()
    {
        var model = ModelEditorDomains.AllModel.Select(static descriptor => descriptor.Domain).ToArray();
        var transitions = ModelEditorDomains.AllTransitions.Select(static descriptor => descriptor.Domain).ToArray();
        var energy = ModelEditorDomains.AllEnergy.Select(static descriptor => descriptor.Domain).ToArray();
        var lattice = ModelEditorDomains.AllLattice.Select(static descriptor => descriptor.Domain).ToArray();
        var parameterizations = ModelEditorDomains.AllParameterizations
            .Select(static descriptor => descriptor.Domain)
            .ToArray();
        var simulations = ModelEditorDomains.AllSimulations
            .Select(static descriptor => descriptor.Domain)
            .ToArray();
        var jobTemplates = ModelEditorDomains.AllJobTemplates
            .Select(static descriptor => descriptor.Domain)
            .ToArray();
        var buildTemplates = ModelEditorDomains.AllBuildTemplates
            .Select(static descriptor => descriptor.Domain)
            .ToArray();

        Assert.Equal(5, model.Length);
        Assert.Equal(
            ["stateChange", "stateChangeGroup", "chain", "kineticTransition", "metropolisTransition"],
            transitions);
        Assert.Equal(["stableEnvironment", "unstableEnvironment", "cluster"], energy);
        Assert.Equal(["buildingBlock", "occupationExchange", "doping"], lattice);
        Assert.Equal(["parameterization"], parameterizations);
        Assert.Equal(["simulation"], simulations);
        Assert.Equal(["jobTemplate"], jobTemplates);
        Assert.Equal(["buildTemplate"], buildTemplates);
        Assert.Empty(model.Intersect(transitions, StringComparer.Ordinal));
        Assert.Empty(model.Intersect(energy, StringComparer.Ordinal));
        Assert.Empty(model.Intersect(lattice, StringComparer.Ordinal));
        Assert.Empty(transitions.Intersect(energy, StringComparer.Ordinal));
        Assert.Empty(transitions.Intersect(lattice, StringComparer.Ordinal));
        Assert.Empty(energy.Intersect(lattice, StringComparer.Ordinal));
        Assert.Empty(model.Intersect(parameterizations, StringComparer.Ordinal));
        Assert.Empty(transitions.Intersect(parameterizations, StringComparer.Ordinal));
        Assert.Empty(energy.Intersect(parameterizations, StringComparer.Ordinal));
        Assert.Empty(lattice.Intersect(parameterizations, StringComparer.Ordinal));
        Assert.Empty(model.Intersect(simulations, StringComparer.Ordinal));
        Assert.Empty(transitions.Intersect(simulations, StringComparer.Ordinal));
        Assert.Empty(energy.Intersect(simulations, StringComparer.Ordinal));
        Assert.Empty(lattice.Intersect(simulations, StringComparer.Ordinal));
        Assert.Empty(parameterizations.Intersect(simulations, StringComparer.Ordinal));
        Assert.Empty(jobTemplates.Intersect(model, StringComparer.Ordinal));
        Assert.Empty(jobTemplates.Intersect(transitions, StringComparer.Ordinal));
        Assert.Empty(jobTemplates.Intersect(energy, StringComparer.Ordinal));
        Assert.Empty(jobTemplates.Intersect(lattice, StringComparer.Ordinal));
        Assert.Empty(jobTemplates.Intersect(parameterizations, StringComparer.Ordinal));
        Assert.Empty(jobTemplates.Intersect(simulations, StringComparer.Ordinal));
        Assert.Empty(buildTemplates.Intersect(model, StringComparer.Ordinal));
        Assert.Empty(buildTemplates.Intersect(transitions, StringComparer.Ordinal));
        Assert.Empty(buildTemplates.Intersect(energy, StringComparer.Ordinal));
        Assert.Empty(buildTemplates.Intersect(lattice, StringComparer.Ordinal));
        Assert.Empty(buildTemplates.Intersect(parameterizations, StringComparer.Ordinal));
        Assert.Empty(buildTemplates.Intersect(simulations, StringComparer.Ordinal));
        Assert.Empty(buildTemplates.Intersect(jobTemplates, StringComparer.Ordinal));
        Assert.Equal(
            model.Length + transitions.Length + energy.Length + lattice.Length + parameterizations.Length
                + simulations.Length + jobTemplates.Length + buildTemplates.Length,
            ModelEditorDomains.All.Count);
        Assert.Equal(
            ModelEditorDomains.All.Count,
            ModelEditorDomains.All.Select(static descriptor => descriptor.Domain).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public Task TheShellOpensEveryTransitionDocumentAndKeepsThe24ACommands() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<Mocassin.App.Views.Shell.ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);

                    Assert.NotNull(shell.Commands.Find("model.open.particle"));
                    Assert.NotNull(shell.Commands.Find("model.open.stateChange"));
                    Assert.NotNull(shell.Commands.Find("model.open.stateChangeGroup"));
                    Assert.NotNull(shell.Commands.Find("model.open.chain"));
                    Assert.NotNull(shell.Commands.Find("model.open.kineticTransition"));
                    Assert.NotNull(shell.Commands.Find("model.open.metropolisTransition"));

                    var stateChange = entry.Project.StateChanges[0];
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.StateChange, stateChange.Id.Value),
                        NavigationIntent.Activate));
                    var stateChangeDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    Assert.IsType<StateChangeEditorViewModel>(stateChangeDocument.Editor);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.StateChange, stateChange.Id.Value),
                        NavigationIntent.SelectObject));
                    Assert.Equal(stateChange.Id.Value, stateChangeDocument.Editor.Table.SelectedRow?.ObjectId);

                    var group = entry.Project.StateChangeGroups[0];
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.StateChangeGroup, group.Id.Value),
                        NavigationIntent.Activate));
                    var groupDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    Assert.IsType<StateChangeGroupEditorViewModel>(groupDocument.Editor);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.StateChangeGroup, group.Id.Value),
                        NavigationIntent.SelectObject));
                    Assert.Equal(group.Id.Value, groupDocument.Editor.Table.SelectedRow?.ObjectId);

                    var chain = entry.Project.Chains.Single();
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Chain, chain.Id.Value),
                        NavigationIntent.Activate));
                    var chainDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    var chainEditor = Assert.IsType<TransitionChainEditorViewModel>(chainDocument.Editor);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Chain, chain.Id.Value, "name"),
                        NavigationIntent.FocusProperty));
                    Assert.Equal(chain.Id.Value, chainDocument.Editor.Table.SelectedRow?.ObjectId);
                    Assert.IsType<TransitionChainDetailViewModel>(chainEditor.Detail);

                    var kinetic = entry.Project.KineticTransitions.Single();
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.KineticTransition, kinetic.Id.Value),
                        NavigationIntent.Activate));
                    var kineticDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    var kineticEditor = Assert.IsType<KineticTransitionEditorViewModel>(kineticDocument.Editor);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.KineticTransition, kinetic.Id.Value, "referencePath"),
                        NavigationIntent.FocusProperty));
                    Assert.Equal(kinetic.Id.Value, kineticDocument.Editor.Table.SelectedRow?.ObjectId);
                    Assert.IsType<KineticTransitionDetailViewModel>(kineticEditor.Detail);

                    var mmcEntry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
                    shell.Workspace.Add(mmcEntry);
                    shell.Workspace.Activate(mmcEntry);
                    HeadlessSession.Pump(window);
                    var metropolis = mmcEntry.Project.MetropolisTransitions.Single();
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.MetropolisTransition, metropolis.Id.Value),
                        NavigationIntent.Activate));
                    var mmcDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    var mmcEditor = Assert.IsType<MetropolisTransitionEditorViewModel>(mmcDocument.Editor);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.MetropolisTransition, metropolis.Id.Value),
                        NavigationIntent.SelectObject));
                    Assert.True(mmcEditor.TryNavigate(
                        new ModelPath(ModelEditorDomains.MetropolisTransition, metropolis.Id.Value, "siteAId"),
                        NavigationIntent.FocusProperty));
                    Assert.Equal(metropolis.Id.Value, mmcDocument.Editor.Table.SelectedRow?.ObjectId);
                    Assert.IsType<MetropolisTransitionDetailViewModel>(mmcEditor.Detail);

                    Assert.False(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.StateChange, Guid.NewGuid()),
                        NavigationIntent.SelectObject));
                    Assert.False(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Chain, Guid.NewGuid()),
                        NavigationIntent.SelectObject));
                    Assert.False(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.KineticTransition, Guid.NewGuid()),
                        NavigationIntent.SelectObject));
                    Assert.False(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.MetropolisTransition, Guid.NewGuid()),
                        NavigationIntent.SelectObject));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task ExplorerBuildsTheModelAndTransitionsRoots()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var providers = new IExplorerNodeProvider[]
        {
            new ModelEditorExplorerNodeProvider(ModelEditorDomains.AllModel, "model", "Model", "model", "Model help"),
            new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllTransitions,
                "transitions",
                "Transitions",
                "transitions",
                "Transitions help"),
        };
        var nodes = providers.SelectMany(provider => provider.CreateNodes(entry)).ToArray();

        var model = Assert.Single(nodes, node => node.Key == "model");
        Assert.DoesNotContain(model.ChildNodes, node => node.Key.Contains("stateChange", StringComparison.Ordinal));
        var transitions = Assert.Single(nodes, node => node.Key == "transitions");
        Assert.Contains(
            transitions.ChildNodes,
            node => node.Key == "model.stateChange" && node.Path?.Domain == ModelEditorDomains.StateChange);
        Assert.Contains(
            transitions.ChildNodes,
            node => node.Key == "model.stateChangeGroup"
                && node.Path?.Domain == ModelEditorDomains.StateChangeGroup);
        Assert.Contains(
            transitions.ChildNodes,
            node => node.Key == "model.chain" && node.Path?.Domain == ModelEditorDomains.Chain);
        Assert.Contains(
            transitions.ChildNodes,
            node => node.Key == "model.kineticTransition"
                && node.Path?.Domain == ModelEditorDomains.KineticTransition);
        Assert.Contains(
            transitions.ChildNodes,
            node => node.Key == "model.metropolisTransition"
                && node.Path?.Domain == ModelEditorDomains.MetropolisTransition);
    }

    [Fact]
    public async Task ChainDiagnosticsAreOwnedByTheChainDocument()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = new TransitionChainEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new Mocassin.Symmetry.Transitions.TransitionPreviewService());
        var chain = entry.Project.Chains.Single();

        var path = new ModelPath(ModelEditorDomains.Chain, chain.Id.Value, "generatesReverse");

        Assert.True(editor.TryNavigate(path, NavigationIntent.FocusProperty));
        Assert.Equal("generatesReverse", editor.PendingFocus);
    }
}
