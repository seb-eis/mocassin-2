// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the 25A1 energy navigation domains, including the non-descriptor <c>interactionFilter</c> mapping.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyNavigationTests
{
    [Fact]
    public Task StableUnstableAndFilterDomainsOpenTheMappedDocuments() =>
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
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    var unstable = entry.Project.Structure.Sites.Single(
                        candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
                    var cluster = entry.Project.Model.Clusters.Single();

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.StableEnvironment, Guid.Empty, "cutoff"),
                        NavigationIntent.FocusProperty));
                    var stableDocument = Assert.IsType<EnergyStableEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    Assert.IsType<EnergyStableEditorViewModel>(stableDocument.Editor);
                    HeadlessSession.Pump(window);
                    var cutoffFocus = Assert.IsType<TextBox>(window.FocusManager?.GetFocusedElement());
                    Assert.Equal("cutoff", cutoffFocus.Name);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.UnstableEnvironment, unstable.Id.Value),
                        NavigationIntent.SelectObject));
                    var unstableDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    Assert.IsType<EnergyUnstableEditorViewModel>(unstableDocument.Editor);
                    Assert.Equal(unstable.Id.Value, unstableDocument.Editor.Table.SelectedRow?.ObjectId);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.InteractionFilter, unstable.Id.Value, "filters"),
                        NavigationIntent.FocusProperty));
                    unstableDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    Assert.IsType<EnergyUnstableEditorViewModel>(unstableDocument.Editor);
                    HeadlessSession.Pump(window);
                    var filterList = window.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetName(list) == "Interaction filters");
                    Assert.Equal("filters", filterList.Name);
                    Assert.True(filterList.Focusable);
                    var filterFocus = Assert.IsType<ListBox>(window.FocusManager?.GetFocusedElement());
                    Assert.Same(filterList, filterFocus);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Cluster, cluster.Id.Value),
                        NavigationIntent.SelectObject));
                    var clusterDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    Assert.IsType<EnergyClustersEditorViewModel>(clusterDocument.Editor);
                    Assert.Equal(cluster.Id.Value, clusterDocument.Editor.Table.SelectedRow?.ObjectId);

                    Assert.False(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.UnstableEnvironment, Guid.NewGuid()),
                        NavigationIntent.SelectObject));
                }
                finally
                {
                    window.Close();
                }
            });
}
