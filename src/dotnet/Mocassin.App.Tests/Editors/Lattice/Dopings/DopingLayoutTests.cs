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
using Mocassin.App.Views.Editors.Lattice;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins the 25B2 doping layout: the master-detail editor is the upper star row, the sequence/preview auxiliary panel
/// is the lower star row, and a focusable horizontal splitter separates them at a 50/50 default.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingLayoutTests
{
    [Fact]
    public Task TheDopingAuxiliaryPanelIsBelowTheMasterDetailAndTheRowsAreFiftyFifty() =>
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
                    Assert.Equal(ModelEditorAuxiliaryPlacement.Bottom, editor.AuxiliaryPlacement);

                    var root = view.EditorRootGrid;
                    Assert.Equal(4, root.RowDefinitions.Count);
                    Assert.Equal(GridUnitType.Auto, root.RowDefinitions[0].Height.GridUnitType);
                    Assert.Equal(GridUnitType.Star, root.RowDefinitions[1].Height.GridUnitType);
                    Assert.Equal(1d, root.RowDefinitions[1].Height.Value, 6);
                    Assert.Equal(GridUnitType.Auto, root.RowDefinitions[2].Height.GridUnitType);
                    Assert.Equal(GridUnitType.Star, root.RowDefinitions[3].Height.GridUnitType);
                    Assert.Equal(1d, root.RowDefinitions[3].Height.Value, 6);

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

                    Assert.Equal(180d, view.MasterDetail.MinHeight);
                    Assert.Equal(140d, view.AuxiliaryHost.MinHeight);

                    Assert.True(view.TableCard.IsEffectivelyVisible);
                    Assert.True(view.DetailCard.IsEffectivelyVisible);
                    Assert.True(view.AuxiliaryHost.IsEffectivelyVisible);
                    Assert.True(view.AuxiliaryCardBorder.IsEffectivelyVisible);
                    Assert.True(view.Table.Bounds.Height > 0d);
                    Assert.True(view.Detail.Bounds.Height > 0d);
                    Assert.Contains(
                        view.AuxiliaryHost.GetVisualDescendants(),
                        visual => visual is DopingEditorAuxiliaryView);
                    Assert.NotEmpty(
                        view.AuxiliaryCardBorder.GetVisualDescendants().OfType<ScrollViewer>());
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task DraggingTheDopingSplitterResizesTheEditorAndTheAuxiliaryPanel() =>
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
                }
                finally
                {
                    window.Close();
                }
            });

    private static Point Translate(Avalonia.Visual visual, Point point, Avalonia.Visual relativeTo) =>
        visual.TranslatePoint(point, relativeTo)
        ?? throw new InvalidOperationException("The control is not attached to the window.");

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
