// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Lattice;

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

                    Drag(window, view.AuxiliarySplitterControl, new Vector(0, 1000));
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
                var entry = await ProjectFixtures.LoadAsync(
                    "samples",
                    "transitions",
                    "ceria-kmc.mocprj");
                using var editor = new StateChangeGroupEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel());
                Assert.IsType<MakeStateChangeGroupPanelViewModel>(editor.AuxiliaryPanel);
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.StateChangeGroups,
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
