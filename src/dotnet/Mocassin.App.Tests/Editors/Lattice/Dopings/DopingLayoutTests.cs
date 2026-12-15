// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Particles;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Lattice;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins the 25B2 doping layout: the master-detail editor is the upper star row, the sequence/preview auxiliary panel
/// is the lower star row, and a focusable horizontal splitter separates them at a 50/50 default with row minima.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingLayoutTests
{
    [Fact]
    public Task TheDopingAuxiliaryPanelIsBelowTheMasterDetailWithAGutterAndRowMinima() =>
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
                var window = new Window { Width = 1400, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Equal(ModelEditorAuxiliaryPlacement.Bottom, editor.AuxiliaryPlacement);

                    var root = view.EditorRootGrid;
                    Assert.Equal(4, root.RowDefinitions.Count);
                    Assert.Equal(GridUnitType.Auto, root.RowDefinitions[0].Height.GridUnitType);
                    Assert.Equal(GridUnitType.Star, root.RowDefinitions[1].Height.GridUnitType);
                    Assert.Equal(1d, root.RowDefinitions[1].Height.Value, 6);
                    Assert.Equal(GridUnitType.Auto, root.RowDefinitions[2].Height.GridUnitType);
                    Assert.Equal(GridUnitType.Star, root.RowDefinitions[3].Height.GridUnitType);
                    Assert.Equal(1d, root.RowDefinitions[3].Height.Value, 6);

                    Assert.Equal(180d, root.RowDefinitions[1].MinHeight);
                    Assert.Equal(140d, root.RowDefinitions[3].MinHeight);
                    Assert.Equal(0d, view.MasterDetail.MinHeight);
                    Assert.Equal(0d, view.AuxiliaryHost.MinHeight);

                    Assert.Equal(1, Grid.GetRow(view.MasterDetail));
                    Assert.Equal(2, Grid.GetRow(view.AuxiliarySplitterControl));
                    Assert.Equal(3, Grid.GetRow(view.AuxiliaryHost));
                    Assert.Same(view.AuxiliaryCardBorder, view.AuxiliaryHost.Children.Single());

                    var masterBottom = Translate(
                        view.MasterDetail,
                        new Point(0, view.MasterDetail.Bounds.Height),
                        view).Y;
                    var splitterTop = Translate(
                        view.AuxiliarySplitterControl,
                        new Point(0, 0),
                        view).Y;
                    var splitterBottom = Translate(
                        view.AuxiliarySplitterControl,
                        new Point(0, view.AuxiliarySplitterControl.Bounds.Height),
                        view).Y;
                    var auxiliaryTop = Translate(view.AuxiliaryHost, new Point(0, 0), view).Y;
                    Assert.True(
                        masterBottom <= splitterTop + 1d,
                        $"The master-detail bottom ({masterBottom:F1}) is not above the splitter top ({splitterTop:F1}).");
                    Assert.True(
                        splitterBottom <= auxiliaryTop + 1d,
                        $"The splitter bottom ({splitterBottom:F1}) is not above the auxiliary top ({auxiliaryTop:F1}).");
                    Assert.InRange(auxiliaryTop - masterBottom, 5d, 6d);

                    var topCardsBottom = Translate(
                        view.TopCards,
                        new Point(0, view.TopCards.Bounds.Height),
                        view).Y;
                    var masterTop = Translate(view.MasterDetail, new Point(0, 0), view).Y;
                    Assert.InRange(masterTop - topCardsBottom, 3.5d, 4.5d);

                    // The two star rows split the body 50/50 by default.
                    Assert.InRange(
                        view.AuxiliaryHost.Bounds.Height,
                        view.MasterDetail.Bounds.Height - 2d,
                        view.MasterDetail.Bounds.Height + 2d);

                    var splitter = view.AuxiliarySplitterControl;
                    Assert.Equal(GridResizeDirection.Rows, splitter.ResizeDirection);
                    Assert.Equal(GridResizeBehavior.PreviousAndNext, splitter.ResizeBehavior);
                    Assert.Equal(5d, splitter.Height);
                    Assert.True(splitter.Focusable);
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(splitter)));
                    Assert.Contains(
                        "arrow keys",
                        AutomationProperties.GetHelpText(splitter),
                        StringComparison.Ordinal);
                    Assert.NotNull(splitter.FocusAdorner);

                    Assert.True(view.TableCard.IsEffectivelyVisible);
                    Assert.True(view.DetailCard.IsEffectivelyVisible);
                    Assert.True(view.AuxiliaryHost.IsEffectivelyVisible);
                    Assert.True(view.AuxiliaryCardBorder.IsEffectivelyVisible);
                    Assert.True(view.Table.Bounds.Height > 0d);
                    Assert.True(view.Detail.Bounds.Height > 0d);
                    Assert.Contains(
                        view.AuxiliaryHost.GetVisualDescendants(),
                        visual => visual is DopingEditorAuxiliaryView);

                    var scroll = Assert.IsType<ScrollViewer>(view.AuxiliaryCardBorder.Child);
                    Assert.Contains("scroll-gutter-right", scroll.Classes);
                    Assert.Equal(Resolve<Thickness>("Mocassin.ScrollGutterRight"), scroll.Padding);
                    Assert.True(scroll.Viewport.Height > 0d);
                    Assert.True(
                        scroll.Extent.Height > scroll.Viewport.Height,
                        $"The auxiliary content does not scroll (extent {scroll.Extent.Height:F1}, viewport {scroll.Viewport.Height:F1}).");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task DraggingAndKeyboardResizingTheDopingSplitterResizesBothRegions() =>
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
                HeadlessSession.Pump(window);
                try
                {
                    var masterBefore = view.MasterDetail.Bounds.Height;
                    var auxiliaryBefore = view.AuxiliaryHost.Bounds.Height;

                    Drag(window, view.AuxiliarySplitterControl, new Vector(0, -80));
                    HeadlessSession.Pump(window);

                    Assert.True(
                        view.AuxiliaryHost.Bounds.Height > auxiliaryBefore + 1d,
                        $"The auxiliary panel did not grow ({auxiliaryBefore:F1} -> {view.AuxiliaryHost.Bounds.Height:F1}).");
                    Assert.True(
                        view.MasterDetail.Bounds.Height < masterBefore - 1d,
                        $"The master-detail surface did not shrink ({masterBefore:F1} -> {view.MasterDetail.Bounds.Height:F1}).");

                    view.AuxiliarySplitterControl.Focus();
                    HeadlessSession.Pump(window);
                    Assert.True(view.AuxiliarySplitterControl.IsFocused);
                    var masterAfterDrag = view.MasterDetail.Bounds.Height;
                    window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                    HeadlessSession.Pump(window);

                    Assert.True(
                        view.MasterDetail.Bounds.Height > masterAfterDrag + 1d,
                        $"The row splitter did not respond to the keyboard ({masterAfterDrag:F1} -> {view.MasterDetail.Bounds.Height:F1}).");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task TheDopingSplitterClampsAtTheRowMinima() =>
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
                var window = new Window { Width = 1400, Height = 1400, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                HeadlessSession.Pump(window);
                try
                {
                    var rows = view.EditorRootGrid.RowDefinitions;
                    Assert.Equal(180d, rows[1].MinHeight);
                    Assert.Equal(140d, rows[3].MinHeight);

                    Drag(window, view.AuxiliarySplitterControl, new Vector(0, -600));
                    HeadlessSession.Pump(window);
                    Assert.InRange(view.MasterDetail.Bounds.Height, 180d, 185d);
                    Assert.InRange(rows[1].ActualHeight, 180d, 185d);
                    Assert.True(view.AuxiliaryHost.Bounds.Height > 140d);

                    Drag(window, view.AuxiliarySplitterControl, new Vector(0, 2000));
                    HeadlessSession.Pump(window);
                    Assert.InRange(view.AuxiliaryHost.Bounds.Height, 140d, 145d);
                    Assert.InRange(rows[3].ActualHeight, 140d, 160d);
                    Assert.True(view.MasterDetail.Bounds.Height >= 180d);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task TopPlacementEditorsKeepTheTopAuxiliaryStackWithoutTheBottomScrollWrapper() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new ParticlesEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.Particles,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1400, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Equal(ModelEditorAuxiliaryPlacement.Top, editor.AuxiliaryPlacement);
                    Assert.Equal(2, view.EditorRootGrid.RowDefinitions.Count);
                    Assert.Equal(0d, view.MasterDetail.MinHeight);
                    Assert.Same(view.AuxiliaryCardBorder, view.TopCards.Children.Last());
                    Assert.IsType<ContentControl>(view.AuxiliaryCardBorder.Child);
                    Assert.DoesNotContain(
                        view.AuxiliaryCardBorder.GetVisualDescendants().OfType<ScrollViewer>(),
                        scroll => scroll.Classes.Contains("scroll-gutter-right"));
                    Assert.False(view.AuxiliarySplitterControl.IsVisible);
                    Assert.False(view.AuxiliaryHost.IsVisible);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task RemovingTheLastDopingCollapsesTheBottomAuxiliaryRows() =>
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
                var window = new Window { Width = 1400, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                HeadlessSession.Pump(window);
                try
                {
                    Assert.NotNull(editor.AuxiliaryPanel);
                    Assert.True(view.AuxiliarySplitterControl.IsVisible);
                    Assert.True(view.AuxiliaryHost.IsVisible);
                    Assert.True(editor.RemoveCommand.CanExecute(null));

                    editor.RemoveCommand.Execute(null);
                    HeadlessSession.Pump(window);
                    HeadlessSession.Pump(window);

                    Assert.Empty(entry.Project.Dopings);
                    Assert.Null(editor.AuxiliaryPanel);
                    Assert.False(view.AuxiliarySplitterControl.IsVisible);
                    Assert.False(view.AuxiliaryHost.IsVisible);
                    Assert.Equal(0d, view.EditorRootGrid.RowDefinitions[2].Height.Value);
                    Assert.Equal(0d, view.EditorRootGrid.RowDefinitions[3].Height.Value);
                    Assert.Equal(0d, view.EditorRootGrid.RowDefinitions[3].MinHeight);
                    Assert.True(view.MasterDetail.Bounds.Height >= 180d);
                }
                finally
                {
                    window.Close();
                }
            });

    [Theory]
    [InlineData(510)]
    [InlineData(684)]
    [InlineData(1400)]
    public Task TheDopingPreviewIsTwoContainedColumnsAtDirectWidths(double width) =>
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
                var window = new Window { Width = width, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                HeadlessSession.Pump(window);
                try
                {
                    AssertDopingPreviewLayout(view, editor);
                }
                finally
                {
                    window.Close();
                }
            });

    [Theory]
    [InlineData(1200, 800)]
    [InlineData(900, 600)]
    [InlineData(1400, 900)]
    public Task TheDopingPreviewIsTwoContainedColumnsInTheRealShell(double width, double height) =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Width = width;
                window.Height = height;
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Doping, Guid.Empty),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    var editor = Assert.IsType<DopingEditorViewModel>(document.Editor);
                    Assert.True(editor.RequestSelection(entry.Project.Dopings.Single().Id.Value));
                    HeadlessSession.Pump(window);
                    HeadlessSession.Pump(window);
                    var view = window.GetVisualDescendants().OfType<ModelEditorDocumentView>().Single();
                    AssertDopingPreviewLayout(view, editor);
                }
                finally
                {
                    window.Close();
                }
            });

    private static void AssertDopingPreviewLayout(ModelEditorDocumentView view, DopingEditorViewModel editor)
    {
        var controls = view.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetName(control) == "Doping preview controls column");
        var results = view.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetName(control) == "Doping preview results column");
        Assert.True(controls.Bounds.Width > 0d);
        Assert.True(results.Bounds.Width > 0d);
        var controlsLeft = controls.TranslatePoint(new Point(0, 0), view)!.Value.X;
        var resultsLeft = results.TranslatePoint(new Point(0, 0), view)!.Value.X;
        Assert.True(controlsLeft + controls.Bounds.Width <= resultsLeft + 1d);
        Assert.True(
            controls.TranslatePoint(new Point(0, 0), view)!.Value.Y
                < results.TranslatePoint(new Point(0, results.Bounds.Height), view)!.Value.Y
            && results.TranslatePoint(new Point(0, 0), view)!.Value.Y
                < controls.TranslatePoint(new Point(0, controls.Bounds.Height), view)!.Value.Y,
            "The controls and results columns must overlap vertically.");

        var controlsOrigin = controls.TranslatePoint(new Point(0, 0), view)!.Value;
        var controlsRight = controlsOrigin.X + controls.Bounds.Width;
        var interactive = controls.GetVisualDescendants().OfType<Control>()
            .Where(static control => control is Button or TextBox or ComboBox)
            .Where(static control => control.IsEffectivelyVisible)
            .ToArray();
        Assert.NotEmpty(interactive);
        foreach (var control in interactive)
        {
            var origin = control.TranslatePoint(new Point(0, 0), view)!.Value;
            Assert.True(origin.X >= controlsOrigin.X - 1d, $"{Describe(control)} starts left of the controls column.");
            Assert.True(
                origin.X + control.Bounds.Width <= controlsRight + 1d,
                $"{Describe(control)} overflows the controls column ({origin.X + control.Bounds.Width:F1} > {controlsRight:F1}).");
            Assert.True(origin.X + control.Bounds.Width <= resultsLeft + 1d, $"{Describe(control)} overlaps the results column.");
            Assert.True(control.Bounds.Width > 0d && control.Bounds.Height > 0d, $"{Describe(control)} has no size.");
            if (control is Button button)
            {
                Assert.Equal(button.Command?.CanExecute(null) ?? false, button.IsEffectivelyEnabled);
            }
            else
            {
                Assert.True(control.IsEffectivelyEnabled, $"{Describe(control)} is not editable.");
            }
        }

        var supercellA = interactive.OfType<TextBox>()
            .Single(box => AutomationProperties.GetName(box) == "Doping preview supercell A");
        Assert.True(supercellA.Bounds.Width > 20d, $"Supercell A is too narrow ({supercellA.Bounds.Width:F1}).");
        var template = interactive.OfType<ComboBox>()
            .Single(combo => AutomationProperties.GetName(combo) == "Doping preview source template");
        Assert.True(template.Bounds.Width > controls.Bounds.Width * 0.7d);
        var fraction = interactive.OfType<TextBox>()
            .First(box => AutomationProperties.GetName(box) == "Doping preview fraction");
        Assert.True(fraction.Bounds.Width > controls.Bounds.Width * 0.7d);
        var simulation = interactive.OfType<ComboBox>()
            .Single(combo => AutomationProperties.GetName(combo) == "Doping preview job-count simulation");
        Assert.True(simulation.Bounds.Width > controls.Bounds.Width * 0.7d);

        var sequence = results.GetVisualDescendants().OfType<ItemsControl>()
            .Single(items => AutomationProperties.GetName(items) == "Doping sequence rows");
        var resultsOrigin = results.TranslatePoint(new Point(0, 0), view)!.Value;
        var resultsRight = resultsOrigin.X + results.Bounds.Width;
        foreach (var text in sequence.GetVisualDescendants().OfType<TextBlock>()
                     .Where(static text => text.IsEffectivelyVisible && !string.IsNullOrEmpty(text.Text)))
        {
            var origin = text.TranslatePoint(new Point(0, 0), view)!.Value;
            Assert.InRange(origin.X, resultsOrigin.X - 1d, resultsRight + 1d);
            Assert.True(
                origin.X + text.Bounds.Width <= resultsRight + 1d,
                $"Sequence text '{text.Text}' clips at the right edge ({origin.X + text.Bounds.Width:F1} > {resultsRight:F1}).");
            Assert.True(text.Bounds.Width > 0d);
        }

        var jobCountResults = results.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetName(control) == "Doping job-count results");
        foreach (var text in jobCountResults.GetVisualDescendants().OfType<TextBlock>()
                     .Where(static text => text.IsEffectivelyVisible && !string.IsNullOrEmpty(text.Text)))
        {
            var origin = text.TranslatePoint(new Point(0, 0), view)!.Value;
            Assert.True(
                origin.X + text.Bounds.Width <= resultsRight + 1d,
                $"Job-count text '{text.Text}' clips at the right edge ({origin.X + text.Bounds.Width:F1} > {resultsRight:F1}).");
        }

        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
            .Single(scrollViewer => AutomationProperties.GetName(scrollViewer) == "Doping preview applications scroll");
        Assert.False(scroll.Focusable);
        Assert.Contains("scroll-gutter-bottom", scroll.Classes);
        Assert.Equal(ScrollBarVisibility.Auto, scroll.HorizontalScrollBarVisibility);
        Assert.True(scroll.Content is not null);

        if (controls.Bounds.Width < 260d)
        {
            Assert.True(scroll.Extent.Width > scroll.Viewport.Width + 1d);
            scroll.Offset = new Vector(scroll.Extent.Width - scroll.Viewport.Width, 0);
            HeadlessSession.Pump(TopLevel.GetTopLevel(view)!);
            Assert.True(scroll.Offset.X > 0d);
        }

        if (controls.Bounds.Width < 260d)
        {
            var preview = editor.Auxiliary!.Preview;
            supercellA.Text = "12";
            fraction.Text = "0.01";
            HeadlessSession.Pump(TopLevel.GetTopLevel(view)!);
            Assert.Equal("12", preview.SupercellA);
            Assert.Equal("0.01", preview.Fractions[0].FractionText);
        }
    }

    private static string Describe(Control control) =>
        $"{control.GetType().Name} '{AutomationProperties.GetName(control)}'";

    private static Point Translate(Avalonia.Visual visual, Point point, Avalonia.Visual relativeTo) =>
        visual.TranslatePoint(point, relativeTo)
        ?? throw new InvalidOperationException("The control is not attached to the window.");

    private static T Resolve<T>(string key) =>
        Assert.IsType<T>(ResolveResource(key));

    private static object ResolveResource(string key)
    {
        Assert.True(
            Application.Current!.Resources.TryGetResource(key, null, out var value),
            $"{key} did not resolve.");
        Assert.NotNull(value);
        return value;
    }

    private static void Drag(Window window, GridSplitter splitter, Vector delta)
    {
        var point = splitter.TranslatePoint(
            new Point(splitter.Bounds.Width / 2, splitter.Bounds.Height / 2),
            window) ?? throw new InvalidOperationException("The splitter is not attached to the window.");
        var target = new Point(point.X + delta.X, point.Y + delta.Y);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        HeadlessSession.Pump(window);
        window.MouseMove(target, RawInputModifiers.LeftMouseButton);
        HeadlessSession.Pump(window);
        window.MouseUp(target, MouseButton.Left, RawInputModifiers.LeftMouseButton);
    }
}
