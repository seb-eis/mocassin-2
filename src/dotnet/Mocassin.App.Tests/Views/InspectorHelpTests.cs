// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;

using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Views;

/// <summary>Verifies selected explorer help and document inspector composition.</summary>
[Trait("Tier", "PR-fast")]
public sealed class InspectorHelpTests
{
    [Fact]
    public async Task SelectingAnExplorerNodeShowsHelpWithoutOpeningADocument()
    {
        using var host = new ShellTestHost();
        await host.Shell.Documents.CloseAllAsync();
        var entry = await ProjectFixtures.LoadCeriaAsync();
        host.Workspace.Add(entry);
        Assert.NotEmpty(host.Shell.Explorer.Nodes);
        var node = host.Shell.Explorer.Nodes.Single(candidate => candidate.Key == "project.overview");
        host.Shell.Explorer.SelectedNode = node;

        var panel = host.Shell.InspectorPanel;
        Assert.NotNull(panel);
        Assert.True(panel!.HasExplorerHelp);
        Assert.Equal("Overview", panel.ExplorerHelp!.Title);
        Assert.False(string.IsNullOrWhiteSpace(panel.ExplorerHelp.HelpText));
        Assert.Contains("Enter", panel.ExplorerHelp.OpenHint, StringComparison.Ordinal);
        Assert.Null(panel.DocumentContent);
        Assert.Empty(host.Shell.Documents.Documents);

        await host.Shell.Navigation.NavigateToAsync(
            new ModelPath("project", entry.Id, "overview"),
            NavigationIntent.Activate);
        panel = host.Shell.InspectorPanel;
        Assert.NotNull(panel);
        Assert.True(panel!.HasExplorerHelp);
        Assert.True(panel.HasDocumentContent);
        Assert.IsType<InspectorSummaryViewModel>(panel.DocumentContent);
    }

    [Fact]
    public void NoSelectionAndNoDocumentShowsTheEmptyInspector() 
    {
        using var host = new ShellTestHost();
        host.Shell.Explorer.SelectedNode = null;
        Assert.Null(host.Shell.InspectorPanel);
        Assert.False(host.Shell.HasInspectorContent);
    }

    [Fact]
    public Task InspectorRegionRendersSelectedExplorerHelpAndDocumentSection() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                var target = workspace.Combine("inspector.mocprj");
                File.Copy(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"), target);
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    await shell.OpenProjectPathAsync(target);
                    var node = shell.Explorer.Nodes
                        .Single(candidate => candidate.Key == "model")
                        .ChildNodes
                        .Single(candidate => candidate.Key == "model.particle");
                    shell.Explorer.SelectedNode = node;
                    HeadlessSession.Pump(window);

                    var view = window.GetVisualDescendants().OfType<InspectorPanelView>().Single();
                    var panel = Assert.IsType<InspectorPanelViewModel>(view.DataContext);
                    Assert.Equal("Particles", panel.ExplorerHelp!.Title);
                    Assert.True(panel.HasDocumentContent);
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<TextBlock>(),
                        block => block.Text == panel.ExplorerHelp.HelpText);
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<TextBlock>(),
                        block => AutomationProperties.GetName(block) == "Selected explorer item help");
                }
                finally
                {
                    window.Close();
                }
            });
}
