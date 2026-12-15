// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Pins the Lattice descriptor set, explorer root, document navigation, stale ids, and diagnostic focus mapping.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class LatticeNavigationTests
{
    [Fact]
    public Task LatticeDomainsOpenSelectAndFocus() =>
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
                    var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);

                    Assert.NotNull(shell.Commands.Find("model.open.buildingBlock"));
                    Assert.NotNull(shell.Commands.Find("model.open.occupationExchange"));
                    Assert.NotNull(shell.Commands.Find("model.open.doping"));
                    var nodes = new ModelEditorExplorerNodeProvider(
                        ModelEditorDomains.AllLattice,
                        "lattice",
                        "Lattice",
                        "lattice",
                        "Lattice help").CreateNodes(entry).Single();
                    Assert.Contains(
                        nodes.ChildNodes,
                        node => node.Path?.Domain == ModelEditorDomains.BuildingBlock);
                    Assert.Contains(
                        nodes.ChildNodes,
                        node => node.Path?.Domain == ModelEditorDomains.OccupationExchange);
                    Assert.Contains(
                        nodes.ChildNodes,
                        node => node.Path?.Domain == ModelEditorDomains.Doping);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.BuildingBlock, Guid.Empty),
                        NavigationIntent.Activate));
                    var buildingDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    Assert.IsType<DefaultBuildingBlockEditorViewModel>(buildingDocument.Editor);

                    var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.OccupationExchange, exchange.Id.Value),
                        NavigationIntent.Activate));
                    var exchangeDocument = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    var exchangeEditor = Assert.IsType<OccupationExchangeEditorViewModel>(
                        exchangeDocument.Editor);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.OccupationExchange, exchange.Id.Value, "siteId"),
                        NavigationIntent.FocusProperty));
                    Assert.Equal(exchange.Id.Value, exchangeEditor.Table.SelectedRow?.ObjectId);
                    Assert.IsType<OccupationExchangeDetailViewModel>(exchangeEditor.Detail);

                    Assert.False(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.OccupationExchange, Guid.NewGuid()),
                        NavigationIntent.SelectObject));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task StaleExchangeAndSiteIdsReturnNull()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var building = new DefaultBuildingBlockEditorViewModel(entry.Session, new ShellRegionsViewModel());
        using var exchanges = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());

        Assert.False(building.TryNavigate(
            new ModelPath(ModelEditorDomains.BuildingBlock, Guid.NewGuid()),
            NavigationIntent.SelectObject));
        Assert.False(exchanges.TryNavigate(
            new ModelPath(ModelEditorDomains.OccupationExchange, Guid.NewGuid()),
            NavigationIntent.SelectObject));
    }

    [Fact]
    public async Task LatDiagnosticsFocusTheirFields()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        string? focused = null;
        editor.FocusRequested += (_, property) => focused = property;

        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.OccupationExchange, exchange.Id.Value, "name"),
            NavigationIntent.FocusProperty));
        Assert.Equal("name", focused);

        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.OccupationExchange, exchange.Id.Value, "sourceParticleId"),
            NavigationIntent.FocusProperty));
        Assert.Equal("sourceParticleId", focused);
    }
}
