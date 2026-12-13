// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.Views.Editors;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins the doping editor and auxiliary card accessible names, the table's single tab stop, and the read-only text
/// alternatives for the sequence and preview outputs.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingAccessibilityTests
{
    [Fact]
    public Task EveryInteractiveControlHasAnAutomationName() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = DopingTestSupport.Editor(entry);
                var doping = entry.Project.Dopings.Single();
                Assert.True(editor.RequestSelection(doping.Id.Value));
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DopingsEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    AssertAllInteractiveControlsNamed(window);
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        text => AutomationProperties.GetName(text) == "Doping preview charge before");
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        text => AutomationProperties.GetName(text) == "Doping preview neutrality");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task DopingTableIsASingleTabStop() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = DopingTestSupport.Editor(entry);
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DopingsEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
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

    [Fact]
    public Task SequenceAndPreviewHaveTextAlternatives() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = DopingTestSupport.Editor(entry);
                var doping = entry.Project.Dopings.Single();
                editor.RequestSelection(doping.Id.Value);
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DopingsEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var sequence = window.GetVisualDescendants().OfType<ItemsControl>()
                        .Single(control => AutomationProperties.GetName(control) == "Doping sequence rows");
                    Assert.False(sequence.Focusable);
                    var charge = window.GetVisualDescendants().OfType<TextBlock>()
                        .Single(text => AutomationProperties.GetName(text) == "Doping preview charge before");
                    Assert.False(charge.Focusable);
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Text?.Contains("2 primary : 1 dependent", StringComparison.Ordinal) == true);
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
