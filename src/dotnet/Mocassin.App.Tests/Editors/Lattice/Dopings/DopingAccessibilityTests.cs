// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Diagnostics;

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

    [Fact]
    public Task PreviewTableShowsRequestedAndAppliedCounts() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = DopingTestSupport.Editor(entry);
                var doping = entry.Project.Dopings.Single();
                Assert.True(editor.RequestSelection(doping.Id.Value));
                var preview = editor.Auxiliary!.Preview;
                preview.SupercellA = "10";
                preview.SupercellB = "10";
                preview.SupercellC = "10";
                Assert.Single(preview.Fractions).FractionText = "0.00075";
                await preview.CompileCommand.ExecuteAsync(null);
                Assert.True(preview.HasPreview, preview.StatusText);

                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DopingsEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var requested = window.GetVisualDescendants().OfType<TextBlock>()
                        .Single(text => AutomationProperties.GetName(text) == "Doping preview requested primary");
                    var applied = window.GetVisualDescendants().OfType<TextBlock>()
                        .Single(text => AutomationProperties.GetName(text) == "Doping preview applied primary");
                    var echo = window.GetVisualDescendants().OfType<TextBlock>()
                        .Single(text => AutomationProperties.GetName(text) == "Doping preview request echo");
                    Assert.Equal("3", requested.Text);
                    Assert.Equal("2", applied.Text);
                    Assert.Contains("10 × 10 × 10", echo.Text, StringComparison.Ordinal);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task RedundantDopingSearchBoxesAreRemovedAndTheDropDownsStillSelect() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = DopingTestSupport.Editor(entry);
                var doping = entry.Project.Dopings.Single();
                Assert.True(editor.RequestSelection(doping.Id.Value));
                var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DopingsEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.DoesNotContain(
                        window.GetVisualDescendants().OfType<TextBox>(),
                        box => AutomationProperties.GetName(box) is
                            "Doping primary exchange search" or "Doping dependent exchange search");
                    var primary = window.GetVisualDescendants().OfType<ComboBox>()
                        .Single(combo => AutomationProperties.GetName(combo) == "Doping primary exchange");
                    var dependent = window.GetVisualDescendants().OfType<ComboBox>()
                        .Single(combo => AutomationProperties.GetName(combo) == "Doping dependent exchange");
                    Assert.True(primary.IsEffectivelyEnabled);
                    Assert.True(dependent.IsEffectivelyEnabled);
                    var oxygen = LatticeTestSupport.OxygenExchange(entry.Project);
                    primary.SelectedItem = primary.Items.Cast<object>()
                        .Single(option => ((Mocassin.App.ViewModels.Editors.ReferencePicker.ReferenceOption<
                            Mocassin.Core.Ids.OccupationExchangeId>)option).Value == oxygen.Id);
                    HeadlessSession.Pump(window);
                    Assert.Equal(oxygen.Id, detail.RawPrimaryExchangeId);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task PreviewDiagnosticRendersCodeSeverityAndMessage() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = DopingTestSupport.Editor(entry);
                var doping = entry.Project.Dopings.Single();
                Assert.True(editor.RequestSelection(doping.Id.Value));
                var preview = editor.Auxiliary!.Preview;
                preview.SupercellA = "10";
                preview.SupercellB = "10";
                preview.SupercellC = "10";
                Assert.Single(preview.Fractions).FractionText = "0.00075";
                await preview.CompileCommand.ExecuteAsync(null);

                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DopingsEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var diagnostic = window.GetVisualDescendants().OfType<TextBlock>()
                        .Single(text => AutomationProperties.GetName(text) == "Doping preview diagnostic");
                    Assert.Contains("JOB011", diagnostic.Text, StringComparison.Ordinal);
                    Assert.Contains("Warning", diagnostic.Text, StringComparison.Ordinal);
                    Assert.Contains("applied the effective fraction", diagnostic.Text, StringComparison.Ordinal);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task JobCountDiagnosticRendersCodeSeverityAndMessage() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
                var fake = new FakeLatticePreviewSource
                {
                    JobCountFactory = static (_, _, _) => (
                        null,
                        [new Diagnostic("JOB008", DiagnosticSeverity.Error, "Invalid count.")]),
                };
                using var editor = DopingTestSupport.Editor(entry, fake);
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DopingsEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 1000, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var diagnostic = window.GetVisualDescendants().OfType<TextBlock>()
                        .Single(text => AutomationProperties.GetName(text) == "Doping job-count diagnostic");
                    Assert.Contains("JOB008", diagnostic.Text, StringComparison.Ordinal);
                    Assert.Contains("Error", diagnostic.Text, StringComparison.Ordinal);
                    Assert.Contains("Invalid count.", diagnostic.Text, StringComparison.Ordinal);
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
