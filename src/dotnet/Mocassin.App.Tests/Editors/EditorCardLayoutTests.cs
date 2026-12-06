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
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Particles;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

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
    public async Task EveryEditorSectionIsACardInOneStackWithTheRegionGap()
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
                    var gap = Resolve<double>("Mocassin.RegionGapSize");
                    var regionPadding = Resolve<Thickness>("Mocassin.RegionPadding");
                    var headerPadding = Resolve<Thickness>("Mocassin.RegionHeaderPadding");
                    var thickness = Resolve<Thickness>("Mocassin.BorderThickness");
                    var radius = Resolve<CornerRadius>("Mocassin.RadiusCard");

                    Assert.Equal(default, root.Margin);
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
                    Assert.Contains(view.Table, view.TableCard.GetVisualDescendants());
                    Assert.Contains(view.Detail, view.DetailCard.GetVisualDescendants());

                    Assert.Equal(new GridLength(6), view.MasterDetail.ColumnDefinitions[1].Width);
                    Assert.Equal(6d, view.Splitter.Bounds.Width, 1);
                    var tableRight = Translate(view.TableCard, new Point(view.TableCard.Bounds.Width, 0), view).X;
                    var detailLeft = Translate(view.DetailCard, new Point(0, 0), view).X;
                    Assert.Equal(6d, detailLeft - tableRight, 1);

                    // The cards are flush to the control edges; only the inter-card gap separates them.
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
    public async Task TheSixPixelCardGapSurvivesTheShellWindowMinimum()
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

                    Assert.Equal(0d, view.TableCard.MinWidth);
                    Assert.Equal(0d, view.DetailCard.MinWidth);
                    Assert.True(view.TableCard.Bounds.Width > 0d);
                    Assert.True(view.DetailCard.Bounds.Width > 0d);
                    Assert.Equal(6d, view.Splitter.Bounds.Width, 1);

                    var tableRight = Translate(view.TableCard, new Point(view.TableCard.Bounds.Width, 0), view).X;
                    var detailLeft = Translate(view.DetailCard, new Point(0, 0), view).X;
                    Assert.Equal(6d, detailLeft - tableRight, 1);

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
