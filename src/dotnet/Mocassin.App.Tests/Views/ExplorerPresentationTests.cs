// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Icons;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;

using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Views;

/// <summary>Verifies explorer default expansion, full icon/help metadata, and keyboard activation.</summary>
[Trait("Tier", "PR-fast")]
public sealed class ExplorerPresentationTests
{
    [Fact]
    public Task ExplorerNodesExpandByDefaultHaveIconsAndHelpAndKeyboardActivationStillWorks() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                var target = workspace.Combine("explorer.mocprj");
                File.Copy(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"), target);
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    await shell.OpenProjectPathAsync(target);
                    HeadlessSession.Pump(window);
                    var tree = window.GetVisualDescendants().OfType<TreeView>()
                        .Single(control => AutomationProperties.GetName(control) == "Project explorer");
                    var items = tree.GetVisualDescendants().OfType<TreeViewItem>().ToList();
                    Assert.Equal(23, items.Count);
                    Assert.All(items, item => Assert.True(item.IsExpanded, "Explorer item is collapsed by default."));
                    Assert.All(items, item =>
                    {
                        var node = Assert.IsType<ExplorerNode>(item.DataContext);
                        Assert.False(string.IsNullOrWhiteSpace(node.HelpText));
                        Assert.NotNull(node.IconKey);
                        Assert.True(IconKeys.IsKnown(node.IconKey));
                    });

                    var modelRoot = items.First(item =>
                        (item.DataContext as ExplorerNode)?.Key == "model");
                    modelRoot.IsExpanded = false;
                    HeadlessSession.Pump(window);
                    Assert.False(modelRoot.IsExpanded);

                    var overviewNode = shell.Explorer.Nodes.Single(node => node.Key == "project.overview");
                    shell.Explorer.SelectedNode = overviewNode;
                    HeadlessSession.Pump(window);
                    tree.Focus();
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(DocumentKinds.ProjectOverview, shell.Documents.ActiveDocument!.Key.Kind);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Particle, shell.Workspace.ActiveProject!.Id),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    var documentTabs = window.GetVisualDescendants().OfType<TabControl>()
                        .Single(control => AutomationProperties.GetName(control) == "Document tabs");
                    var particleTab = documentTabs.GetVisualDescendants().OfType<TabItem>()
                        .Single(tab => tab.DataContext is ModelEditorDocumentViewModel document
                            && document.Key.Kind == DocumentKinds.ModelParticles);
                    var icon = Assert.IsAssignableFrom<AppIcon>(
                        particleTab.GetVisualDescendants().OfType<ContentControl>()
                            .Single(control => control.Name == "TabIconSlot").Content);
                    Assert.Equal(IconKeys.Particles, icon.Key);
                }
                finally
                {
                    window.Close();
                }
            });
}
