// SPDX-License-Identifier: MIT

using Avalonia;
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
/// Pins narrow-width wrapping/scrolling, the multiline Ctrl+Enter tunnel gesture, and control containment.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationLayoutTests
{
    [Theory]
    [InlineData(510)]
    [InlineData(684)]
    public Task NarrowEditorWidthsKeepSectionsWrappedAndScrollableWithoutClipping(double width) =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await SimulationTestSupport.LoadJobSampleAsync();
                var simulation = entry.Project.Model.Simulations.Single();
                using var editor = SimulationTestSupport.Editor(entry);
                SimulationTestSupport.SelectSimulation(editor, simulation.Id);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = width, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                HeadlessSession.Pump(window);
                try
                {
                    var detail = window.GetVisualDescendants().OfType<SimulationDetailView>().Single();
                    var scroll = detail.GetVisualDescendants().OfType<ScrollViewer>()
                        .First(scrollViewer => scrollViewer.Classes.Contains("scroll-gutter-right"));
                    Assert.True(scroll.Viewport.Width > 0d);
                    Assert.True(scroll.Viewport.Height > 0d);
                    Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1d);
                    Assert.True(scroll.Extent.Height > scroll.Viewport.Height);

                    var bounds = detail.Bounds;
                    foreach (var control in detail.GetVisualDescendants().OfType<Control>()
                                 .Where(static control => control.IsEffectivelyVisible
                                     && control is Button or TextBox or ComboBox or CheckBox))
                    {
                        Assert.True(control.Bounds.Width > 0d, $"{control.Name} has no width.");
                        var origin = control.TranslatePoint(new Point(0, 0), detail);
                        Assert.NotNull(origin);
                        Assert.True(origin!.Value.X >= -8d,
                            $"{control.GetType().Name} '{AutomationProperties.GetName(control)}' starts at {origin.Value.X:F1}.");
                        Assert.True(origin.Value.X + control.Bounds.Width <= bounds.Width + 2d,
                            $"{control.GetType().Name} '{AutomationProperties.GetName(control)}' clips at {width}px ({origin.Value.X + control.Bounds.Width:F1} > {bounds.Width:F1}).");
                    }
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task MultilineInstructionHandlesEnterAndCtrlEnterThroughTheTunnel() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await SimulationTestSupport.LoadKmcAsync();
                using var editor = SimulationTestSupport.Editor(entry);
                var detail = SimulationTestSupport.NewForm(editor);
                detail.Name = "Multiline view";
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var instruction = window.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Simulation instruction");
                    Assert.True(instruction.AcceptsReturn);
                    detail.Instruction = "line 1";
                    instruction.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.Empty(entry.Project.Model.Simulations);

                    window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    var simulation = Assert.Single(entry.Project.Model.Simulations);
                    Assert.Equal("Multiline view", simulation.Name);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task PreviewControlsAndTransitionActionRowWrapAtNarrowWidths() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await SimulationTestSupport.LoadJobSampleAsync();
                var simulation = entry.Project.Model.Simulations.Single();
                using var editor = SimulationTestSupport.Editor(entry);
                SimulationTestSupport.SelectSimulation(editor, simulation.Id);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 510, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                HeadlessSession.Pump(window);
                try
                {
                    var detail = window.GetVisualDescendants().OfType<SimulationDetailView>().Single();
                    var previewSection = detail.GetVisualDescendants().OfType<Control>()
                        .Single(control => control.Name == "previewSection");
                    var transitionSection = detail.GetVisualDescendants().OfType<Control>()
                        .Single(control => control.Name == "transitionSection");
                    foreach (var button in previewSection.GetVisualDescendants().OfType<Button>()
                                 .Concat(transitionSection.GetVisualDescendants().OfType<Button>())
                                 .Where(static button => button.IsEffectivelyVisible))
                    {
                        Assert.True(button.Bounds.Width > 0d,
                            $"Button '{AutomationProperties.GetName(button)}' has no width.");
                        var origin = button.TranslatePoint(new Point(0, 0), detail);
                        Assert.NotNull(origin);
                        Assert.True(origin!.Value.X >= -1d,
                            $"Button '{AutomationProperties.GetName(button)}' starts at {origin.Value.X:F1}.");
                        Assert.True(origin.Value.X + button.Bounds.Width <= detail.Bounds.Width + 2d,
                            $"Button '{AutomationProperties.GetName(button)}' clips at {origin.Value.X + button.Bounds.Width:F1} > {detail.Bounds.Width:F1}.");
                    }
                }
                finally
                {
                    window.Close();
                }
            });
}
