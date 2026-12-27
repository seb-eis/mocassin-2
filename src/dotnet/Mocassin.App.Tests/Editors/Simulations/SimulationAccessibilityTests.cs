// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Simulations;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins accessible names, the single-tab-stop table, transition list keyboard/scope behavior, text alternatives,
/// and the no-generic-tooltip contract.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationAccessibilityTests
{
    private static readonly string[] fieldPreviewNames =
    [
        "Simulation field preview",
        "Simulation normalized Cartesian direction",
        "Simulation field vector",
        "Simulation runtime hint",
        "Simulation runtime hint label",
        "Simulation memory estimate",
        "Simulation position estimate",
        "Simulation memory cell counts",
    ];

    [Fact]
    public Task EveryInteractiveControlIncludingTransitionCheckboxesAndPreviewHasAnAutomationName() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await SimulationTestSupport.LoadJobSampleAsync();
                var simulation = entry.Project.Model.Simulations.Single();
                using var editor = SimulationTestSupport.Editor(entry);
                SimulationTestSupport.SelectSimulation(editor, simulation.Id);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    AssertAllInteractiveNamed(window);
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<CheckBox>(),
                        box => (AutomationProperties.GetName(box) ?? string.Empty).Contains("O migration", StringComparison.Ordinal));
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<Button>(),
                        button => AutomationProperties.GetName(button) == "Create job template from this simulation");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task SimulationTableIsASingleTabStopAndRowsAreNotTabStops() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await SimulationTestSupport.LoadJobSampleAsync();
                using var editor = SimulationTestSupport.Editor(entry);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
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
                    Assert.All(
                        list.GetVisualDescendants().OfType<ListBoxItem>(),
                        item => Assert.False(item.IsTabStop));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task TransitionListIsNamedAndSupportsKeyboardTogglingAndNestedScopeDeleteGuard() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await SimulationTestSupport.LoadJobSampleAsync();
                var simulation = entry.Project.Model.Simulations.Single();
                using var editor = SimulationTestSupport.Editor(entry);
                var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = window.GetVisualDescendants().OfType<ListBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Transition assignment");
                    Assert.Contains(
                        list.GetVisualAncestors().OfType<Control>(),
                        control => NestedEditorScope.GetIsScope(control));
                    var checkbox = list.GetVisualDescendants().OfType<CheckBox>().First();
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(checkbox)));
                    Assert.True(checkbox.IsChecked, $"Initial checkbox state was {checkbox.IsChecked?.ToString() ?? "null"}.");
                    Assert.True(checkbox.Focus());
                    HeadlessSession.Pump(window);
                    Assert.True(checkbox.IsFocused, $"Focused element: {window.FocusManager?.GetFocusedElement()?.GetType().Name}");
                    Assert.True(checkbox.IsEffectivelyEnabled, "Transition checkbox is disabled.");
                    var before = detail.StagedTransitions.Count;
                    window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                    window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                    HeadlessSession.Pump(window);
                    Assert.False(checkbox.IsChecked ?? true, "Checkbox did not toggle on Space.");
                    Assert.NotEqual(before, detail.StagedTransitions.Count);

                    window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                    HeadlessSession.Pump(window);
                    Assert.False(editor.HasPendingRemove);
                    Assert.Single(entry.Project.Model.Simulations);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task FieldPreviewAndDiagnosticsHaveTextAlternativesAndNoColourOnlyState() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await SimulationTestSupport.LoadJobSampleAsync();
                var simulation = entry.Project.Model.Simulations.Single();
                using var editor = SimulationTestSupport.Editor(entry);
                var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
                detail.DirectionAText = "0";
                detail.DirectionBText = "0";
                detail.DirectionCText = "0";
                detail.ElectricFieldModulusText = "1e7";
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    foreach (var name in fieldPreviewNames)
                    {
                        Assert.Contains(
                            window.GetVisualDescendants().OfType<TextBlock>(),
                            text => AutomationProperties.GetName(text) == name && text.IsEffectivelyVisible);
                    }

                    Assert.Contains(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Text?.Contains("SIM007", StringComparison.Ordinal) == true);
                    Assert.True(detail.HasDirectionError);
                    Assert.Equal(
                        "Direction is zero while the field modulus is non-zero; the field direction is undefined.",
                        detail.FieldPreviewText);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task NoGenericTooltipsAreAttachedToSimulationControls() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await SimulationTestSupport.LoadJobSampleAsync();
                var simulation = entry.Project.Model.Simulations.Single();
                using var editor = SimulationTestSupport.Editor(entry);
                SimulationTestSupport.SelectSimulation(editor, simulation.Id);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var detailView = window.GetVisualDescendants().OfType<SimulationDetailView>().Single();
                    foreach (var control in detailView.GetVisualDescendants().OfType<Control>())
                    {
                        Assert.Null(ToolTip.GetTip(control));
                    }
                }
                finally
                {
                    window.Close();
                }
            });

    private static void AssertAllInteractiveNamed(Avalonia.Visual root)
    {
        var controls = root.GetVisualDescendants()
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
