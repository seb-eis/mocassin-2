// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Energy;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the energy editor's accessible names, list role, filter table, and ring summary.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyAccessibilityTests
{
    [Fact]
    public async Task StableAndUnstableEnergySurfacesHaveNamesAndRoles()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var stable = new EnergyStableEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new EnergyPreviewService(),
                    new EnergyGeometryPreviewService(),
                    new EnergyGeometryValidator());
                stable.Stable.Filters.AddCommand.Execute(null);
                var stableDocument = new EnergyStableEditorDocumentViewModel(
                    ModelEditorDomains.StableEnvironmentEditor,
                    stable);
                var stableView = new EnergyStableEditorDocumentView { DataContext = stableDocument };
                var stableWindow = new Window { Width = 1100, Height = 900, Content = stableView };
                stableWindow.Show();
                HeadlessSession.Pump(stableWindow);
                try
                {
                    AssertAllInteractiveControlsNamed(stableWindow);
                    var list = stableWindow.GetVisualDescendants().OfType<ListBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Interaction filters");
                    var peer = ControlAutomationPeer.CreatePeerForElement(list);
                    Assert.NotNull(peer);
                    Assert.Equal(AutomationControlType.List, peer!.GetAutomationControlType());
                    Assert.Contains(
                        stableWindow.GetVisualDescendants().OfType<TextBlock>(),
                        text => AutomationProperties.GetName(text) == "Radial shell summary");
                }
                finally
                {
                    stableWindow.Close();
                }

                using var unstable = new EnergyUnstableEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new EnergyPreviewService(),
                    new EnergyGeometryPreviewService(),
                    new EnergyGeometryValidator());
                var site = entry.Project.Structure.Sites.Single(
                    candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
                Assert.True(unstable.RequestSelection(site.Id.Value));
                var unstableDocument = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.UnstableEnvironmentsEditor,
                    unstable);
                var unstableView = new ModelEditorDocumentView { DataContext = unstableDocument };
                var unstableWindow = new Window { Width = 1100, Height = 900, Content = unstableView };
                unstableWindow.Show();
                HeadlessSession.Pump(unstableWindow);
                try
                {
                    AssertAllInteractiveControlsNamed(unstableWindow);
                }
                finally
                {
                    unstableWindow.Close();
                }
            });
    }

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
