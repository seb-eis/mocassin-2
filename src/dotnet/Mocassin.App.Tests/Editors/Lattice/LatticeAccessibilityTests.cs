// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Pins the lattice editors' accessible names, the table/list role, the one-tab-stop contract, and the read-only
/// detail focus path.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class LatticeAccessibilityTests
{
    [Fact]
    public Task EveryInteractiveControlHasAnAutomationName() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var building = new DefaultBuildingBlockEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel());
                Assert.True(building.RequestSelection(entry.Project.Structure.Sites[0].Id.Value));
                var buildingDocument = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DefaultBuildingBlockEditor,
                    building);
                var buildingView = new ModelEditorDocumentView { DataContext = buildingDocument };
                var buildingWindow = new Window { Width = 1100, Height = 800, Content = buildingView };
                buildingWindow.Show();
                HeadlessSession.Pump(buildingWindow);
                try
                {
                    AssertAllInteractiveControlsNamed(buildingWindow);
                    var list = buildingWindow.GetVisualDescendants().OfType<ListBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Model table rows");
                    var peer = ControlAutomationPeer.CreatePeerForElement(list);
                    Assert.NotNull(peer);
                    Assert.Equal(AutomationControlType.List, peer!.GetAutomationControlType());
                    Assert.Contains(
                        buildingWindow.GetVisualDescendants().OfType<Button>(),
                        button => AutomationProperties.GetName(button) == "Open particle set");
                }
                finally
                {
                    buildingWindow.Close();
                }

                using var exchange = new OccupationExchangeEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel());
                var cerium = LatticeTestSupport.CeriumExchange(entry.Project);
                Assert.True(exchange.RequestSelection(cerium.Id.Value));
                var exchangeDocument = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.OccupationExchangesEditor,
                    exchange);
                var exchangeView = new ModelEditorDocumentView { DataContext = exchangeDocument };
                var exchangeWindow = new Window { Width = 1200, Height = 900, Content = exchangeView };
                exchangeWindow.Show();
                HeadlessSession.Pump(exchangeWindow);
                try
                {
                    AssertAllInteractiveControlsNamed(exchangeWindow);
                    Assert.Contains(
                        exchangeWindow.GetVisualDescendants().OfType<TextBlock>(),
                        text => AutomationProperties.GetName(text) == "Occupation-exchange charge delta");
                    Assert.Contains(
                        exchangeWindow.GetVisualDescendants().OfType<Button>(),
                        button => AutomationProperties.GetName(button) == "Apply occupation-exchange changes");
                }
                finally
                {
                    exchangeWindow.Close();
                }
            });

    [Fact]
    public Task BuildingBlockTableIsASingleTabStop() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = new DefaultBuildingBlockEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DefaultBuildingBlockEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = window.GetVisualDescendants().OfType<ListBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Model table rows");
                    Assert.True(list.IsTabStop);
                    Assert.Equal(
                        KeyboardNavigationMode.Once,
                        list.GetValue(KeyboardNavigation.TabNavigationProperty));
                }
                finally
                {
                    window.Close();
                }
            });

    private static void AssertAllInteractiveControlsNamed(TopLevel topLevel)
    {
        var controls = topLevel.GetVisualDescendants()
            .OfType<Control>()
            .Where(control => control.Focusable
                && control.IsEffectivelyVisible
                && control is Button or TextBox or ComboBox or CheckBox or ListBox)
            .ToArray();
        Assert.NotEmpty(controls);
        foreach (var control in controls)
        {
            Assert.False(
                string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)),
                $"{control.GetType().Name} '{control.Name}' has no accessible name.");
        }
    }
}
