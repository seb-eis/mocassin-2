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
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Views;

/// <summary>
/// Verifies the document tab strip overflow: a single horizontal row, hidden horizontal scrolling, the
/// left/right arrow controls, selected-tab visibility, and the existing close/context/reorder interactions.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DocumentTabOverflowTests
{
    [Fact]
    public Task ManyDocumentsStayOnOneRowInAHiddenScrollableStrip() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await Fixture.CreateAsync(openManyDocuments: true);
                var scroll = fixture.TabScroll;
                var tabs = fixture.Tabs;
                Assert.True(tabs.Count >= 8, $"Expected many open documents, found {tabs.Count}.");
                Assert.Equal(ScrollBarVisibility.Hidden, scroll.HorizontalScrollBarVisibility);
                Assert.Equal(ScrollBarVisibility.Disabled, scroll.VerticalScrollBarVisibility);
                Assert.True(
                    scroll.Extent.Width > scroll.Viewport.Width + 1d,
                    $"The strip does not overflow: extent {scroll.Extent.Width:F1}, viewport {scroll.Viewport.Width:F1}.");

                var firstOrigin = Translate(tabs[0], new Point(0, 0), fixture.Window);
                foreach (var tab in tabs)
                {
                    var origin = Translate(tab, new Point(0, 0), fixture.Window);
                    Assert.Equal(firstOrigin.Y, origin.Y, 1);
                    Assert.Equal(tabs[0].Bounds.Height, tab.Bounds.Height, 1);
                    Assert.True(tab.Bounds.Width > 0d, "A tab item has no realized width.");
                }

                Assert.True(
                    scroll.Bounds.Height <= tabs[0].Bounds.Height + 0.5,
                    $"The header is {scroll.Bounds.Height:F1} px tall for a {tabs[0].Bounds.Height:F1} px tab row.");
                Assert.InRange(tabs[0].Bounds.Height, 20d, 60d);
                Assert.DoesNotContain(
                    scroll.GetVisualDescendants().OfType<ScrollBar>(),
                    bar => bar.IsVisible && bar.Bounds.Width > 0.5 && bar.Bounds.Height > 0.5);
            });

    [Fact]
    public Task ArrowButtonsHideWithoutOverflowAndExposeNamesAndHelpText() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await Fixture.CreateAsync(openManyDocuments: false);
                var scroll = fixture.TabScroll;
                Assert.True(
                    scroll.Extent.Width <= scroll.Viewport.Width + 1d,
                    $"The two-tab strip unexpectedly overflows: {scroll.Extent.Width:F1} > {scroll.Viewport.Width:F1}.");

                var left = fixture.LeftButton;
                var right = fixture.RightButton;
                Assert.False(fixture.ScrollButtons.IsVisible);
                Assert.False(left.IsEnabled);
                Assert.False(right.IsEnabled);
                Assert.Equal("Scroll document tabs left", AutomationProperties.GetName(left));
                Assert.Equal("Scroll document tabs right", AutomationProperties.GetName(right));
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(left)));
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(right)));
                Assert.Equal("←", left.Content?.ToString());
                Assert.Equal("→", right.Content?.ToString());
                Assert.Null(ToolTip.GetTip(left));
                Assert.Null(ToolTip.GetTip(right));
                Assert.Null(ToolTip.GetTip(fixture.ScrollButtons));
            });

    [Fact]
    public Task ArrowsScrollToBothEndsClampAndDisableAtTheLimits() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await Fixture.CreateAsync(openManyDocuments: true);
                var (window, shell) = (fixture.Window, fixture.Shell);
                shell.Documents.ActiveDocument = shell.Documents.Documents[0];
                HeadlessSession.Pump(window);

                var scroll = fixture.TabScroll;
                var maxOffset = Math.Max(0d, scroll.Extent.Width - scroll.Viewport.Width);
                Assert.True(maxOffset > 1d);
                Assert.Equal(0d, scroll.Offset.X, 1);

                var left = fixture.LeftButton;
                var right = fixture.RightButton;
                Assert.True(fixture.ScrollButtons.IsVisible);
                Assert.False(left.IsEnabled);
                Assert.True(right.IsEnabled);
                Assert.Null(ToolTip.GetTip(left));
                Assert.Null(ToolTip.GetTip(right));

                Click(window, right);
                Assert.True(scroll.Offset.X > 0d, "The right arrow did not scroll the strip.");
                var step = scroll.Offset.X;
                Assert.True(step < maxOffset, "The first click jumped past the remaining overflow.");

                for (var click = 0; click < 100 && right.IsEnabled; click++)
                {
                    Click(window, right);
                }

                Assert.Equal(maxOffset, scroll.Offset.X, 1);
                Assert.False(right.IsEnabled);
                Assert.True(left.IsEnabled);

                for (var click = 0; click < 100 && left.IsEnabled; click++)
                {
                    Click(window, left);
                }

                Assert.Equal(0d, scroll.Offset.X, 1);
                Assert.False(left.IsEnabled);
                Assert.True(right.IsEnabled);
            });

    [Fact]
    public Task ActiveAndNewlyOpenedTabsScrollIntoView() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await Fixture.CreateAsync(openManyDocuments: true);
                var (window, shell) = (fixture.Window, fixture.Shell);
                var documents = shell.Documents;
                documents.ActiveDocument = documents.Documents[0];
                HeadlessSession.Pump(window);

                var scroll = fixture.TabScroll;
                Assert.Equal(0d, scroll.Offset.X, 1);

                documents.ActiveDocument = documents.Documents[^1];
                HeadlessSession.Pump(window);
                Assert.True(scroll.Offset.X > 0d, "Selecting the last tab did not scroll it into view.");
                AssertTabInViewport(fixture, fixture.TabFor(documents.Documents[^1]));

                documents.ActiveDocument = documents.Documents[1];
                HeadlessSession.Pump(window);
                Assert.True(scroll.Offset.X < scroll.Extent.Width - scroll.Viewport.Width);
                AssertTabInViewport(fixture, fixture.TabFor(documents.Documents[1]));

                var session = fixture.Host.Services.GetRequiredService<IProjectSessionService>().ActiveSession!;
                Assert.True(await shell.Navigation.NavigateToAsync(
                    new ModelPath("project", session.Id, "json"),
                    NavigationIntent.Activate));
                HeadlessSession.Pump(window);
                var opened = documents.Documents[^1];
                Assert.Equal(DocumentKinds.ProjectJson, opened.Key.Kind);
                Assert.Same(opened, documents.ActiveDocument);
                Assert.True(scroll.Offset.X > 0d, "Opening a new tab at the end did not scroll it into view.");
                AssertTabInViewport(fixture, fixture.TabFor(opened));
            });

    [Fact]
    public Task CloseButtonMiddleClickAndContextMenuStillWorkWithOverflow() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await Fixture.CreateAsync(openManyDocuments: true);
                var (window, shell) = (fixture.Window, fixture.Shell);
                var documents = shell.Documents;

                var firstTab = fixture.Tabs.First(fixture.IsFullyInsideViewport);
                var firstDocument = Assert.IsAssignableFrom<DocumentViewModel>(firstTab.DataContext);
                var count = documents.Documents.Count;
                var closeButton = firstTab.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Close document");
                Click(window, closeButton);
                Assert.Equal(count - 1, documents.Documents.Count);
                Assert.DoesNotContain(firstDocument, documents.Documents);

                var secondTab = fixture.Tabs.First(fixture.IsFullyInsideViewport);
                var secondDocument = Assert.IsAssignableFrom<DocumentViewModel>(secondTab.DataContext);
                var centre = Centre(secondTab, window);
                window.MouseDown(centre, MouseButton.Middle, RawInputModifiers.MiddleMouseButton);
                window.MouseUp(centre, MouseButton.Middle, RawInputModifiers.MiddleMouseButton);
                HeadlessSession.Pump(window);
                Assert.Equal(count - 2, documents.Documents.Count);
                Assert.DoesNotContain(secondDocument, documents.Documents);

                var thirdTab = fixture.Tabs.First(fixture.IsFullyInsideViewport);
                var contextPanel = thirdTab.GetVisualDescendants().OfType<StackPanel>()
                    .First(panel => panel.ContextMenu is not null);
                contextPanel.ContextMenu!.Open(contextPanel);
                HeadlessSession.Pump(window);
                try
                {
                    var items = contextPanel.ContextMenu.Items.OfType<MenuItem>().ToList();
                    Assert.Equal(
                        ["Close", "Close Others", "Close All"],
                        items.Select(item => item.Header?.ToString()));
                }
                finally
                {
                    contextPanel.ContextMenu.Close();
                    HeadlessSession.Pump(window);
                }
            });

    [Fact]
    public Task DraggingReordersWithScrollOffsetAutoScrollsAndRejectsOutsideVisibleStrip() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await Fixture.CreateAsync(openManyDocuments: true);
                var (window, shell) = (fixture.Window, fixture.Shell);
                var documents = shell.Documents;
                documents.ActiveDocument = documents.Documents[0];
                HeadlessSession.Pump(window);

                var scroll = fixture.TabScroll;
                Click(window, fixture.RightButton);
                Assert.True(scroll.Offset.X > 0d);
                var firstMaxOffset = Math.Max(0d, scroll.Extent.Width - scroll.Viewport.Width);
                Assert.True(
                    scroll.Offset.X < firstMaxOffset - 24d,
                    $"The drag test needs remaining overflow after one step ({scroll.Offset.X:F1} of {firstMaxOffset:F1}).");

                var visible = fixture.Tabs.Where(fixture.IsFullyInsideViewport).ToList();
                Assert.True(visible.Count >= 2, $"Only {visible.Count} tabs are fully visible after scrolling.");
                var fromTab = visible[0];
                var toTab = visible[1];
                var fromDocument = Assert.IsAssignableFrom<DocumentViewModel>(fromTab.DataContext);
                var toDocument = Assert.IsAssignableFrom<DocumentViewModel>(toTab.DataContext);
                var fromIndex = documents.Documents.IndexOf(fromDocument);
                var toIndex = documents.Documents.IndexOf(toDocument);
                Assert.True(fromIndex >= 0 && toIndex > fromIndex);

                var expected = documents.Documents.Select(document => document.Key).ToList();
                var moved = expected[fromIndex];
                expected.RemoveAt(fromIndex);
                expected.Insert(toIndex, moved);

                var start = Centre(fromTab, window);
                var target = Translate(toTab, new Point(toTab.Bounds.Width - 2d, toTab.Bounds.Height / 2d), window);
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseMove(target, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseUp(target, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                Assert.Equal(expected, documents.Documents.Select(document => document.Key));

                // A drop over the left arrow area is outside the visible tab strip and must not reorder.
                var orderBeforeOutside = documents.Documents.Select(document => document.Key).ToArray();
                var outsideDragTab = fixture.Tabs.First(fixture.IsInsideViewport);
                var outsideStart = Centre(outsideDragTab, window);
                var arrowCentre = Centre(fixture.LeftButton, window);
                window.MouseDown(outsideStart, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseMove(new Point(arrowCentre.X, outsideStart.Y), RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseUp(new Point(arrowCentre.X, outsideStart.Y), MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                Assert.Equal(orderBeforeOutside, documents.Documents.Select(document => document.Key));

                // Dragging near the right edge of the visible strip auto-scrolls.
                var autoScrollStart = Centre(fixture.Tabs.First(fixture.IsInsideViewport), window);
                var viewport = fixture.ViewportRect;
                var offsetBefore = scroll.Offset.X;
                var edgePoint = new Point(viewport.Right - 2d, autoScrollStart.Y);
                window.MouseDown(autoScrollStart, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseMove(new Point(autoScrollStart.X + 8d, autoScrollStart.Y), RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseMove(edgePoint, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                Assert.True(
                    scroll.Offset.X > offsetBefore,
                    $"Dragging near the strip edge did not auto-scroll ({offsetBefore:F1} -> {scroll.Offset.X:F1}).");
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                HeadlessSession.Pump(window);
                window.MouseUp(edgePoint, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
            });

    private static void Click(ShellWindow window, Button button)
    {
        Assert.True(button.IsEnabled, $"Button '{button.Name}' is disabled.");
        var point = Centre(button, window);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        HeadlessSession.Pump(window);
    }

    private static void AssertTabInViewport(Fixture fixture, TabItem tab)
    {
        var viewport = fixture.ViewportRect;
        var origin = Translate(tab, new Point(0, 0), fixture.Window);
        var right = Translate(tab, new Point(tab.Bounds.Width, 0), fixture.Window).X;
        Assert.True(
            origin.X >= viewport.X - 1d && right <= viewport.Right + 1d,
            $"Tab '{AutomationProperties.GetName(tab)}' [{origin.X:F1}, {right:F1}] is outside the viewport "
            + $"[{viewport.X:F1}, {viewport.Right:F1}].");
    }

    private static Point Centre(Control control, Window window) =>
        Translate(control, new Point(control.Bounds.Width / 2d, control.Bounds.Height / 2d), window);

    private static Point Translate(Avalonia.Visual visual, Point point, Avalonia.Visual relativeTo) =>
        visual.TranslatePoint(point, relativeTo)
        ?? throw new InvalidOperationException("The control is not attached to the window.");

    private sealed class Fixture : IDisposable
    {
        private readonly TempWorkspace workspace;
        private readonly AppHost host;

        private Fixture(TempWorkspace workspace, AppHost host, ShellWindow window, ShellViewModel shell)
        {
            this.workspace = workspace;
            this.host = host;
            Window = window;
            Shell = shell;
        }

        public ShellWindow Window { get; }

        public ShellViewModel Shell { get; }

        public AppHost Host => host;

        public TabControl TabControl =>
            Window.GetVisualDescendants().OfType<TabControl>()
                .Single(control => AutomationProperties.GetName(control) == "Document tabs");

        public ScrollViewer TabScroll =>
            TabControl.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(scroll => scroll.Name == "TabStripScrollViewer");

        public Control ScrollButtons =>
            TabControl.GetVisualDescendants().OfType<Control>()
                .Single(control => control.Name == "TabScrollButtons");

        public Button LeftButton =>
            TabControl.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "TabScrollLeftButton");

        public Button RightButton =>
            TabControl.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "TabScrollRightButton");

        public List<TabItem> Tabs =>
            TabControl.GetVisualDescendants().OfType<TabItem>()
                .OrderBy(tab => Translate(tab, new Point(0, 0), Window).X)
                .ToList();

        public Rect ViewportRect
        {
            get
            {
                var scroll = TabScroll;
                var origin = Translate(scroll, new Point(0, 0), Window);
                return new Rect(origin, scroll.Bounds.Size);
            }
        }

        public TabItem TabFor(DocumentViewModel document) =>
            Tabs.Single(tab => ReferenceEquals(tab.DataContext, document));

        public bool IsInsideViewport(TabItem tab) =>
            Intersects(ViewportRect, tab);

        public bool IsFullyInsideViewport(TabItem tab)
        {
            var viewport = ViewportRect;
            var origin = Translate(tab, new Point(0, 0), Window);
            var right = Translate(tab, new Point(tab.Bounds.Width, 0), Window).X;
            return origin.X >= viewport.X - 0.5 && right <= viewport.Right + 0.5;
        }

        private bool Intersects(Rect viewport, TabItem tab)
        {
            var origin = Translate(tab, new Point(0, 0), Window);
            var right = Translate(tab, new Point(tab.Bounds.Width, 0), Window).X;
            return right > viewport.X + 0.5 && origin.X < viewport.Right - 0.5;
        }

        public static async Task<Fixture> CreateAsync(bool openManyDocuments)
        {
            var workspace = new TempWorkspace();
            var target = workspace.Combine("overflow.mocprj");
            File.Copy(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"), target);
            var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
            var window = host.Services.GetRequiredService<ShellWindow>();
            window.Width = 900;
            window.Height = 600;
            window.Show();
            HeadlessSession.Pump(window);
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            await shell.OpenProjectPathAsync(target);
            HeadlessSession.Pump(window);

            if (openManyDocuments)
            {
                var session = host.Services.GetRequiredService<IProjectSessionService>().ActiveSession!;
                foreach (var descriptor in ModelEditorDomains.AllModel.Concat(ModelEditorDomains.AllTransitions.Take(3)))
                {
                    Assert.True(
                        await shell.Navigation.NavigateToAsync(
                            descriptor.ActivationPath(session.Id),
                            NavigationIntent.Activate),
                        $"Could not open the {descriptor.Title} document.");
                }

                HeadlessSession.Pump(window);
            }

            return new Fixture(workspace, host, window, shell);
        }

        public void Dispose()
        {
            Window.Close();
            host.Dispose();
            workspace.Dispose();
        }
    }
}
