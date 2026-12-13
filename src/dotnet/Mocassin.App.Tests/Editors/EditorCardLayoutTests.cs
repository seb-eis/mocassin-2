// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Particles;
using Mocassin.App.ViewModels.Editors.Structure;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Particles;
using Mocassin.App.Views.Editors.Structure;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Symmetry.Structure;

namespace Mocassin.App.Tests.Editors;

/// <summary>
/// Pins the model-editor card layout: every content section is a card in one stack, the table and detail panes are
/// the nested cards, the Add action is the selection-card footer, and the editor splitter keeps its focus treatment.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EditorCardLayoutTests
{
    private static readonly string[] topCardNames =
    [
        "EditorToolbarCard",
        "UsageBannerCard",
        "ReadOnlyBannerCard",
        "PendingRemoveCard",
        "ActionBarCard",
        "AuxiliaryCard",
    ];

    [Fact]
    public async Task EveryEditorSectionUsesTheFourPixelCardRhythm()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new ParticlesEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.Particles, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = Show(view);
                try
                {
                    editor.RequestSelection(
                        entry.Project.Particles.First(particle => particle.Name == "O2-").Id.Value);
                    HeadlessSession.Pump(window);
                    HeadlessSession.Pump(window);

                    var root = Assert.IsType<Grid>(view.Content);
                    var gap = Resolve<double>("Mocassin.EditorCardGap");
                    var outerInset = Resolve<Thickness>("Mocassin.EditorVerticalInset");
                    var regionPadding = Resolve<Thickness>("Mocassin.RegionPadding");
                    var headerPadding = Resolve<Thickness>("Mocassin.RegionHeaderPadding");
                    var thickness = Resolve<Thickness>("Mocassin.BorderThickness");
                    var radius = Resolve<CornerRadius>("Mocassin.RadiusCard");

                    Assert.Equal(new Thickness(0, 4, 0, 4), outerInset);
                    Assert.Equal(outerInset, root.Margin);
                    Assert.Equal(4d, gap);
                    Assert.Equal(gap, root.RowSpacing);
                    Assert.Equal(gap, view.TopCards.Spacing);
                    Assert.Equal(0, Grid.GetRow(view.TopCards));
                    Assert.Equal(1, Grid.GetRow(view.MasterDetail));
                    Assert.Equal(default, view.MasterDetail.Margin);

                    var cards = view.TopCards.Children.OfType<Border>().ToArray();
                    Assert.Equal(topCardNames, cards.Select(card => card.Name));
                    foreach (var card in cards)
                    {
                        Assert.Equal(thickness, card.BorderThickness);
                        Assert.Equal(radius, card.CornerRadius);
                        Assert.Equal(headerPadding, card.Padding);
                        var warning = card.Name is "UsageBannerCard" or "ReadOnlyBannerCard" or "PendingRemoveCard";
                        AssertCardChrome(
                            card,
                            warning ? "Mocassin.WarningBackground" : "Mocassin.CardBackground",
                            warning ? "Mocassin.WarningBorderBrush" : "Mocassin.BorderBrush");
                    }

                    AssertCardChrome(view.TableCard, "Mocassin.CardBackground", "Mocassin.BorderBrush");
                    AssertCardChrome(view.DetailCard, "Mocassin.CardBackground", "Mocassin.BorderBrush");
                    Assert.Equal(regionPadding, view.TableCard.Padding);
                    Assert.Equal(regionPadding, view.DetailCard.Padding);
                    Assert.Equal(280d, view.MasterDetail.ColumnDefinitions[0].MinWidth);
                    Assert.Contains(view.Table, view.TableCard.GetVisualDescendants());
                    Assert.Contains(view.Detail, view.DetailCard.GetVisualDescendants());

                    Assert.Equal(new GridLength(4), view.MasterDetail.ColumnDefinitions[1].Width);
                    Assert.Equal(4d, view.Splitter.Bounds.Width, 1);
                    var tableRight = Translate(view.TableCard, new Point(view.TableCard.Bounds.Width, 0), view).X;
                    var detailLeft = Translate(view.DetailCard, new Point(0, 0), view).X;
                    Assert.Equal(4d, detailLeft - tableRight, 1);

                    // The tab content supplies the left/right inset; the editor adds the matching vertical inset.
                    Assert.Equal(outerInset.Top, Translate(view.ToolbarCard, new Point(0, 0), view).Y, 1);
                    Assert.Equal(
                        view.Bounds.Height - outerInset.Bottom,
                        Translate(view.DetailCard, new Point(0, view.DetailCard.Bounds.Height), view).Y,
                        1);
                    Assert.Equal(0d, Translate(view.ToolbarCard, new Point(0, 0), root).X, 1);
                    Assert.Equal(0d, Translate(view.TableCard, new Point(0, 0), root).X, 1);
                    Assert.Equal(
                        root.Bounds.Width,
                        Translate(view.DetailCard, new Point(view.DetailCard.Bounds.Width, 0), root).X,
                        1);
                    foreach (var card in cards.Where(card => card.IsVisible))
                    {
                        Assert.Equal(0d, Translate(card, new Point(0, 0), root).X, 1);
                        Assert.Equal(
                            root.Bounds.Width,
                            Translate(card, new Point(card.Bounds.Width, 0), root).X,
                            1);
                    }

                    // The cards own the single content inset; the hosted surfaces add no second margin.
                    Assert.Equal(default, view.Table.Margin);
                    var detailView = view.Detail.GetVisualDescendants().OfType<ParticleDetailView>().Single();
                    var detailScroll = detailView.GetVisualDescendants().OfType<ScrollViewer>().First();
                    Assert.Equal(default, detailScroll.Margin);
                    Assert.Equal(default, Assert.IsType<StackPanel>(detailScroll.Content).Margin);
                    Assert.Equal(Resolve<Thickness>("Mocassin.ScrollGutterRight"), view.Table.Header.Margin);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task TheAddButtonIsTheFixedFooterOfTheSelectionCard()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new ParticlesEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.Particles, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = Show(view);
                try
                {
                    Assert.True(view.Add.IsVisible);
                    Assert.Same(editor.AddCommand, view.Add.Command);
                    Assert.Equal("Add model object", AutomationProperties.GetName(view.Add));
                    Assert.Contains("Ctrl+N", ToolTip.GetTip(view.Add)?.ToString() ?? string.Empty, StringComparison.Ordinal);
                    Assert.Contains(view.Add, view.TableCard.GetVisualDescendants());
                    Assert.DoesNotContain(view.Add, view.ToolbarCard.GetVisualDescendants());

                    var cardContent = Assert.IsType<Grid>(view.TableCard.Child);
                    Assert.Equal(0, Grid.GetRow(view.Table));
                    Assert.Equal(1, Grid.GetRow(view.TableFooter));
                    Assert.Same(view.TableFooter, cardContent.Children.Single(child => Grid.GetRow(child) == 1));
                    var tableBottom = Translate(view.Table, new Point(0, view.Table.Bounds.Height), view).Y;
                    var footerTop = Translate(view.TableFooter, new Point(0, 0), view).Y;
                    Assert.True(
                        footerTop >= tableBottom - 1,
                        $"The Add footer top ({footerTop:F1}) is not below the table bottom ({tableBottom:F1}).");
                    Assert.Equal(default, view.TableFooter.Margin);
                    Assert.Equal(default, view.Add.Margin);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task TheFourPixelCardRhythmSurvivesTheShellWindowMinimum()
    {
        await HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Width = 900;
                window.Height = 600;
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Particle, Guid.Empty),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);

                    var view = window.GetVisualDescendants().OfType<ModelEditorDocumentView>().Single();
                    var editor = Assert.IsType<ParticlesEditorViewModel>(
                        Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument).Editor);
                    editor.RequestSelection(entry.Project.Particles.First(particle => particle.Name == "O2-").Id.Value);
                    HeadlessSession.Pump(window);
                    HeadlessSession.Pump(window);

                    Assert.Equal(280d, view.MasterDetail.ColumnDefinitions[0].MinWidth);
                    Assert.True(view.TableCard.Bounds.Width >= 280d);
                    Assert.Equal(
                        view.MasterDetail.ColumnDefinitions[0].ActualWidth,
                        view.TableCard.Bounds.Width,
                        1);
                    Assert.True(view.DetailCard.Bounds.Width > 0d);
                    Assert.Equal(4d, view.Splitter.Bounds.Width, 1);

                    var tableRight = Translate(view.TableCard, new Point(view.TableCard.Bounds.Width, 0), view).X;
                    var detailLeft = Translate(view.DetailCard, new Point(0, 0), view).X;
                    Assert.Equal(4d, detailLeft - tableRight, 1);

                    // The realized outer inset is uniform: the tab content supplies left/right, the editor adds
                    // top/bottom.
                    var tab = view.GetVisualAncestors().OfType<TabControl>().First();
                    Assert.Equal(
                        Resolve<Thickness>("Mocassin.DocumentTabContentInset"),
                        tab.Padding);
                    var tabOrigin = Translate(view, new Point(0, 0), tab);
                    var toolbarOrigin = Translate(view.ToolbarCard, new Point(0, 0), view);
                    var tableOrigin = Translate(view.TableCard, new Point(0, 0), view);
                    var detailCorner = Translate(view.DetailCard, new Point(view.DetailCard.Bounds.Width, 0), view);
                    var detailBottom = Translate(
                        view.DetailCard,
                        new Point(0, view.DetailCard.Bounds.Height),
                        view);
                    var leftInset = tabOrigin.X + tableOrigin.X;
                    var rightInset = tab.Bounds.Width - (tabOrigin.X + view.Bounds.Width)
                        + (view.Bounds.Width - detailCorner.X);
                    var topInset = toolbarOrigin.Y;
                    var bottomInset = view.Bounds.Height - detailBottom.Y;
                    Assert.Equal(4d, leftInset, 1);
                    Assert.Equal(leftInset, rightInset, 1);
                    Assert.Equal(leftInset, topInset, 1);
                    Assert.Equal(leftInset, bottomInset, 1);

                    // The small table minimum keeps the search field and the leading columns realized at 900 px.
                    var search = view.Table.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Model table search");
                    Assert.True(search.Bounds.Width > 0d);
                    Assert.True(search.IsEffectivelyVisible);
                    Assert.True(
                        search.TranslatePoint(new Point(0, 0), view)!.Value.X
                        >= view.TableCard.TranslatePoint(new Point(0, 0), view)!.Value.X);
                    var firstHeader = view.Table.GetVisualDescendants().OfType<Button>()
                        .First(button => AutomationProperties.GetName(button) == "Name column header");
                    Assert.True(firstHeader.Bounds.Width > 0d);
                    Assert.True(firstHeader.IsEffectivelyVisible);

                    var detailView = view.Detail.GetVisualDescendants().OfType<ParticleDetailView>().Single();
                    Assert.NotEmpty(detailView.GetVisualDescendants().OfType<ScrollViewer>());
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task TheStructureFormUsesTheSameCardStackAndUniformInset()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new StructureEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new StructurePreviewService(),
                    new StructureValidator());
                var document = new StructureEditorDocumentViewModel(
                    ModelEditorDomains.StructureEditor,
                    editor);
                var view = new StructureEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var root = Assert.IsType<Grid>(view.Content);
                    var gap = Resolve<double>("Mocassin.EditorCardGap");
                    var outerInset = Resolve<Thickness>("Mocassin.EditorVerticalInset");
                    var regionPadding = Resolve<Thickness>("Mocassin.RegionPadding");
                    var headerPadding = Resolve<Thickness>("Mocassin.RegionHeaderPadding");

                    Assert.Equal(outerInset, root.Margin);
                    Assert.Equal(gap, root.RowSpacing);
                    var topStack = Assert.IsType<StackPanel>(root.Children.Single(child => Grid.GetRow(child) == 0));
                    Assert.Equal(gap, topStack.Spacing);
                    var toolbar = Assert.IsType<Border>(topStack.Children[0]);
                    var banner = Assert.IsType<Border>(topStack.Children[1]);
                    Assert.Equal("StructureToolbarCard", toolbar.Name);
                    Assert.Equal("StructureReadOnlyBannerCard", banner.Name);
                    AssertCardChrome(toolbar, "Mocassin.CardBackground", "Mocassin.BorderBrush");
                    AssertCardChrome(banner, "Mocassin.WarningBackground", "Mocassin.WarningBorderBrush");
                    Assert.Equal(headerPadding, toolbar.Padding);
                    Assert.Equal(headerPadding, banner.Padding);
                    Assert.Equal(outerInset.Top, Translate(toolbar, new Point(0, 0), view).Y, 1);

                    var columns = Assert.IsType<Grid>(root.Children.Single(child => Grid.GetRow(child) == 1));
                    Assert.Equal("StructureColumns", columns.Name);
                    Assert.Equal(2, columns.ColumnDefinitions.Count);
                    Assert.Equal(gap, columns.ColumnSpacing);
                    Assert.Equal(
                        view.Bounds.Height - outerInset.Bottom,
                        Translate(columns, new Point(0, columns.Bounds.Height), view).Y,
                        1);

                    Assert.Same(view.EditableCard, columns.Children.Single(child => Grid.GetColumn(child) == 0));
                    Assert.Same(view.DerivedCard, columns.Children.Single(child => Grid.GetColumn(child) == 1));
                    AssertCardChrome(view.EditableCard, "Mocassin.CardBackground", "Mocassin.BorderBrush");
                    AssertCardChrome(view.DerivedCard, "Mocassin.CardBackground", "Mocassin.BorderBrush");
                    Assert.Equal(regionPadding, view.EditableCard.Padding);
                    Assert.Equal(regionPadding, view.DerivedCard.Padding);
                    Assert.IsType<ScrollViewer>(view.EditableCard.Child);
                    Assert.IsType<ScrollViewer>(view.DerivedCard.Child);

                    Assert.Contains(
                        view.GetVisualDescendants().OfType<SpaceGroupEditorView>().Single(),
                        view.EditableCard.GetVisualDescendants());
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<CellParametersView>().Single(),
                        view.EditableCard.GetVisualDescendants());
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<SpaceGroupInformationView>().Single(),
                        view.DerivedCard.GetVisualDescendants());
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<CellParametersInformationView>().Single(),
                        view.DerivedCard.GetVisualDescendants());
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<StructureSummaryView>().Single(),
                        view.DerivedCard.GetVisualDescendants());
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task TheEditorSplitterHasTheFocusAdornerWithoutAddingAFocusStop()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new ParticlesEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.Particles, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = Show(view);
                try
                {
                    Assert.True(view.Splitter.Focusable);
                    view.Splitter.Focus();
                    HeadlessSession.Pump(window);
                    Assert.True(view.Splitter.IsFocused);
                    Assert.NotNull(view.Splitter.FocusAdorner);

                    var adorner = Assert.IsType<Border>(view.Splitter.FocusAdorner!.Build());
                    var probe = new Window { Content = adorner, Width = 120, Height = 120 };
                    probe.Show();
                    HeadlessSession.Pump(probe);
                    try
                    {
                        Assert.Equal(
                            ResolveBrush("Mocassin.FocusBrush").Color,
                            Assert.IsAssignableFrom<ISolidColorBrush>(adorner.BorderBrush).Color);
                        Assert.Equal(Resolve<Thickness>("Mocassin.FocusThickness"), adorner.BorderThickness);
                        Assert.False(adorner.Focusable);
                        Assert.False(adorner.IsTabStop);
                    }
                    finally
                    {
                        probe.Close();
                    }
                }
                finally
                {
                    window.Close();
                }
            });
    }

    private static Window Show(ModelEditorDocumentView view)
    {
        var window = new Window { Width = 1000, Height = 700, Content = view };
        window.Show();
        HeadlessSession.Pump(window);
        return window;
    }

    private static void AssertCardChrome(Border card, string backgroundKey, string borderKey)
    {
        Assert.Equal(
            ResolveBrush(backgroundKey).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(card.Background).Color);
        Assert.Equal(
            ResolveBrush(borderKey).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(card.BorderBrush).Color);
        Assert.Equal(Resolve<Thickness>("Mocassin.BorderThickness"), card.BorderThickness);
        Assert.Equal(Resolve<CornerRadius>("Mocassin.RadiusCard"), card.CornerRadius);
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
