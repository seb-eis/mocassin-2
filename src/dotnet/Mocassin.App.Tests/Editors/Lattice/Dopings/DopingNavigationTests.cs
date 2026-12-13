// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins the doping document navigation, the per-property focus path, stale ids, and the exchange-usage navigation.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingNavigationTests
{
    [Fact]
    public Task LatticeDopingDomainOpensSelectsAndFocusesPriority() =>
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
                    var doping = entry.Project.Dopings.Single();

                    Assert.NotNull(shell.Commands.Find("model.open.doping"));
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Doping, doping.Id.Value),
                        NavigationIntent.SelectObject));
                    var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    var editor = Assert.IsType<DopingEditorViewModel>(document.Editor);
                    Assert.Equal(doping.Id.Value, editor.Table.SelectedRow?.ObjectId);
                    Assert.IsType<DopingDetailViewModel>(editor.Detail);

                    string? focused = null;
                    editor.FocusRequested += (_, property) => focused = property;
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Doping, doping.Id.Value, "priority"),
                        NavigationIntent.FocusProperty));
                    Assert.Equal("priority", focused);

                    Assert.False(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Doping, Guid.NewGuid()),
                        NavigationIntent.SelectObject));
                }
                finally
                {
                    window.Close();
                }
            });

    [Theory]
    [InlineData("name")]
    [InlineData("priority")]
    [InlineData("primaryExchangeId")]
    [InlineData("dependentExchangeId")]
    public async Task LatticeDopingDomainFocusesNamePriorityPrimaryAndDependent(string property)
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        string? focused = null;
        editor.FocusRequested += (_, name) => focused = name;

        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.Doping, doping.Id.Value, property),
            NavigationIntent.FocusProperty));
        Assert.Equal(property, focused);
    }

    [Fact]
    public async Task StaleDopingIdReturnsNull()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);

        Assert.False(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.Doping, Guid.NewGuid()),
            NavigationIntent.SelectObject));
    }

    [Fact]
    public async Task ExchangeUsageNavigatesToTheDopingEditor()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var usage = Assert.Single(
            editor.Usages.GetDependents(ModelObjectRef.OccupationExchange(exchange.Id)),
            entry => entry.Kind == ModelUsageKind.Doping);
        ModelPath? navigated = null;
        editor.NavigationRequested += (_, path) => navigated = path;

        editor.OpenUsageCommand.Execute(usage);

        Assert.NotNull(navigated);
        Assert.Equal(ModelEditorDomains.Doping, navigated!.Domain);
        Assert.Equal(usage.Reference.ObjectId, navigated.ObjectId);
    }
}
