// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Particles;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Particles;

namespace Mocassin.App.Tests.Editors;

/// <summary>
/// Pins the model-editor card layout: the table and detail panes are nested card surfaces separated by the
/// region gap, and their content carries one card inset instead of a second outer margin.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EditorCardLayoutTests
{
    [Fact]
    public async Task TheMasterAndDetailPanesAreNestedCardsSeparatedByTheRegionGap()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new ParticlesEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.Particles, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var tableCard = Assert.IsType<Border>(
                        view.MasterDetail.Children.Single(child => Grid.GetColumn(child) == 0));
                    var detailCard = Assert.IsType<Border>(
                        view.MasterDetail.Children.Single(child => Grid.GetColumn(child) == 2));

                    AssertCardChrome(tableCard);
                    AssertCardChrome(detailCard);
                    Assert.Same(view.Table, tableCard.Child);
                    Assert.Contains(view.Detail, detailCard.GetVisualDescendants());

                    Assert.Equal(new GridLength(6), view.MasterDetail.ColumnDefinitions[1].Width);
                    Assert.Equal(6d, view.Splitter.Bounds.Width, 1);

                    var tableRight = Translate(tableCard, new Point(tableCard.Bounds.Width, 0), view).X;
                    var detailLeft = Translate(detailCard, new Point(0, 0), view).X;
                    Assert.Equal(6d, detailLeft - tableRight, 1);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task TheEditorPanesUseOneCardInsetWithoutASecondOuterMargin()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new ParticlesEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.Particles, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    editor.RequestSelection(
                        entry.Project.Particles.First(particle => particle.Name == "O2-").Id.Value);
                    HeadlessSession.Pump(window);
                    HeadlessSession.Pump(window);

                    var regionPadding = Resolve<Thickness>("Mocassin.RegionPadding");
                    var headerPadding = Resolve<Thickness>("Mocassin.RegionHeaderPadding");
                    var scrollGutter = Resolve<Thickness>("Mocassin.ScrollGutterRight");

                    var tableCard = Assert.IsType<Border>(
                        view.MasterDetail.Children.Single(child => Grid.GetColumn(child) == 0));
                    var detailCard = Assert.IsType<Border>(
                        view.MasterDetail.Children.Single(child => Grid.GetColumn(child) == 2));
                    Assert.Equal(regionPadding, tableCard.Padding);
                    Assert.Equal(regionPadding, detailCard.Padding);
                    Assert.Equal(default, Assert.IsType<Grid>(view.Content).Margin);

                    // The card owns the inset; the hosted surface and detail form must not add a second one.
                    Assert.Equal(default, view.Table.Margin);
                    var detailView = view.Detail.GetVisualDescendants().OfType<ParticleDetailView>().Single();
                    var detailScroll = detailView.GetVisualDescendants().OfType<ScrollViewer>().First();
                    Assert.Equal(default, detailScroll.Margin);
                    Assert.Equal(default, Assert.IsType<StackPanel>(detailScroll.Content).Margin);

                    // The table header and search keep aligning to the scrollbar gutter, not to a second inset.
                    Assert.Equal(scrollGutter, view.Table.Header.Margin);
                    var searchGrid = Assert.IsType<Grid>(
                        view.Table.GetVisualDescendants()
                            .OfType<TextBox>()
                            .Single(box => AutomationProperties.GetName(box) == "Model table search")
                            .Parent);
                    Assert.Equal(scrollGutter, searchGrid.Margin);

                    // The Add control stays in the toolbar, whose inset is the region header inset.
                    editor.Table.SearchText = string.Empty;
                    var add = window.GetVisualDescendants()
                        .OfType<Button>()
                        .Single(button => AutomationProperties.GetName(button) == "Add model object");
                    Assert.True(add.IsVisible);
                    Assert.Same(editor.AddCommand, add.Command);
                    var toolbar = add.GetVisualAncestors()
                        .OfType<Border>()
                        .First(border => Grid.GetRow(border) == 0);
                    Assert.Equal(headerPadding, toolbar.Padding);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    private static void AssertCardChrome(Border card)
    {
        var background = ResolveBrush("Mocassin.CardBackground");
        var border = ResolveBrush("Mocassin.BorderBrush");
        var thickness = Resolve<Thickness>("Mocassin.BorderThickness");
        var radius = Resolve<CornerRadius>("Mocassin.RadiusCard");

        Assert.Equal(background.Color, Assert.IsAssignableFrom<ISolidColorBrush>(card.Background).Color);
        Assert.Equal(border.Color, Assert.IsAssignableFrom<ISolidColorBrush>(card.BorderBrush).Color);
        Assert.Equal(thickness, card.BorderThickness);
        Assert.Equal(radius, card.CornerRadius);
    }

    private static ISolidColorBrush ResolveBrush(string key) =>
        Assert.IsAssignableFrom<ISolidColorBrush>(ResolveResource(key));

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

    private static Point Translate(Avalonia.Visual visual, Point point, Avalonia.Visual relativeTo) =>
        visual.TranslatePoint(point, relativeTo)
        ?? throw new InvalidOperationException("The control is not attached to the window.");
}
