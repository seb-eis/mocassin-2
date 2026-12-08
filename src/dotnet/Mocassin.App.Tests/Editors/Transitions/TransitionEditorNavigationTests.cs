// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;
using Mocassin.App.ViewModels.Editors.Transitions.StateChanges;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the descriptor split, the explorer/navigation/command registration of the two slice-1 transition domains,
/// and the fact that the 24A commands survive the second registrar.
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

        Assert.Equal(5, model.Length);
        Assert.Equal(
            ["stateChange", "stateChangeGroup"],
            transitions);
        Assert.Equal(["stableEnvironment", "unstableEnvironment", "cluster"], energy);
        Assert.Empty(model.Intersect(transitions, StringComparer.Ordinal));
        Assert.Empty(model.Intersect(energy, StringComparer.Ordinal));
        Assert.Empty(transitions.Intersect(energy, StringComparer.Ordinal));
        Assert.Equal(model.Length + transitions.Length + energy.Length, ModelEditorDomains.All.Count);
        Assert.Equal(
            ModelEditorDomains.All.Count,
            ModelEditorDomains.All.Select(static descriptor => descriptor.Domain).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public Task TheShellOpensBothTransitionDocumentsAndKeepsThe24ACommands() =>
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

                    Assert.False(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.StateChange, Guid.NewGuid()),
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
            new ModelEditorExplorerNodeProvider(ModelEditorDomains.AllModel, "model", "Model"),
            new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllTransitions,
                "transitions",
                "Transitions"),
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
    }
}
