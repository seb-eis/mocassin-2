// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Documents.Project;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;

using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Views;

/// <summary>Verifies pointer-driven internal document tab reordering and cancellation.</summary>
[Trait("Tier", "PR-fast")]
public sealed class DocumentTabDragTests
{
    [Fact]
    public Task DraggingATabReordersItAndShowsTheInsertionMarker() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await TabFixture.CreateAsync();
                var (window, shell) = (fixture.Window, fixture.Shell);
                var first = shell.Documents.Documents[0];
                shell.Documents.ActiveDocument = first;
                HeadlessSession.Pump(window);

                var tabs = fixture.Tabs();
                var start = Centre(tabs[0], window);
                var target = new Point(Translate(tabs[^1], new Point(tabs[^1].Bounds.Width - 2, tabs[^1].Bounds.Height / 2), window).X, start.Y);
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseMove(target, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);

                var indicator = window.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Name == "TabDropIndicator");
                Assert.True(indicator.IsVisible);

                window.MouseUp(target, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);

                Assert.False(indicator.IsVisible);
                Assert.Equal(
                    [DocumentKinds.ProjectJson, DocumentKinds.ModelParticles, DocumentKinds.ProjectOverview],
                    shell.Documents.Documents.Select(document => document.Key.Kind));
                Assert.Same(first, shell.Documents.ActiveDocument);
            });

    [Fact]
    public Task ClickEscapeAndOutsideDropDoNotReorderTabs() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await TabFixture.CreateAsync();
                var (window, shell) = (fixture.Window, fixture.Shell);
                var original = shell.Documents.Documents.Select(document => document.Key.Kind).ToArray();
                var tabs = fixture.Tabs();
                var firstCentre = Centre(tabs[0], window);
                var secondCentre = Centre(tabs[1], window);

                window.MouseDown(secondCentre, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseUp(secondCentre, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                Assert.Equal(original, shell.Documents.Documents.Select(document => document.Key.Kind));

                var farRight = new Point(
                    Translate(tabs[^1], new Point(tabs[^1].Bounds.Width - 2, tabs[^1].Bounds.Height / 2), window).X,
                    firstCentre.Y);
                window.MouseDown(firstCentre, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(farRight, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                HeadlessSession.Pump(window);
                window.MouseUp(farRight, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                Assert.Equal(original, shell.Documents.Documents.Select(document => document.Key.Kind));

                window.MouseDown(firstCentre, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(new Point(4, 4), RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseUp(new Point(4, 4), MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                Assert.Equal(original, shell.Documents.Documents.Select(document => document.Key.Kind));
            });

    [Fact]
    public Task DroppingInsideTheDocumentsRegionButOutsideTheTabStripDoesNotReorderTabs() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await TabFixture.CreateAsync();
                var (window, shell) = (fixture.Window, fixture.Shell);
                var original = shell.Documents.Documents.Select(document => document.Key.Kind).ToArray();
                var tabs = fixture.Tabs();
                var start = Centre(tabs[0], window);
                var target = new Point(
                    Translate(tabs[^1], new Point(tabs[^1].Bounds.Width - 2, tabs[^1].Bounds.Height / 2), window).X,
                    start.Y);
                var region = window.GetVisualDescendants().OfType<DocumentsRegionView>().Single();
                var regionOrigin = Translate(region, new Point(0, 0), window);
                var stripBottom = tabs.Max(tab =>
                    Translate(tab, new Point(0, tab.Bounds.Height), window).Y);
                var outsideStrip = new Point(start.X, stripBottom + 20d);
                Assert.True(new Rect(regionOrigin, region.Bounds.Size).Contains(outsideStrip));

                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(target, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseUp(outsideStrip, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);

                Assert.Equal(original, shell.Documents.Documents.Select(document => document.Key.Kind));
            });

    [Fact]
    public Task PointerCaptureLossCancelsTheDrag() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var fixture = await TabFixture.CreateAsync();
                var (window, shell) = (fixture.Window, fixture.Shell);
                var original = shell.Documents.Documents.Select(document => document.Key.Kind).ToArray();
                var tabs = fixture.Tabs();
                var start = Centre(tabs[0], window);
                var target = new Point(
                    Translate(tabs[^1], new Point(tabs[^1].Bounds.Width - 2, tabs[^1].Bounds.Height / 2), window).X,
                    start.Y);
                IPointer? pointer = null;
                window.AddHandler(
                    InputElement.PointerMovedEvent,
                    (_, args) => pointer = args.Pointer,
                    RoutingStrategies.Tunnel,
                    handledEventsToo: true);
                var region = window.GetVisualDescendants().OfType<DocumentsRegionView>().Single();
                var indicator = window.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Name == "TabDropIndicator");

                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                window.MouseMove(target, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);
                Assert.True(region.IsDragging);
                Assert.True(indicator.IsVisible);
                Assert.NotNull(pointer);

                pointer!.Capture(null);
                HeadlessSession.Pump(window);
                Assert.False(region.IsDragging);
                Assert.False(indicator.IsVisible);
                window.MouseUp(target, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                HeadlessSession.Pump(window);

                Assert.Equal(original, shell.Documents.Documents.Select(document => document.Key.Kind));
            });

    [Fact]
    public async Task MoveToInsertionHandlesBoundariesAndNoOps()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var documents = new DocumentCollectionViewModel();
        var overview = new ProjectOverviewViewModel(entry, new RecordingClipboardService());
        var json = new ProjectJsonViewModel(entry, new RecordingClipboardService(), new FakeStorageService());
        var welcome = new WelcomeDocumentViewModel(new CommunityToolkit.Mvvm.Input.RelayCommand(() => { }));
        documents.OpenOrActivate(overview);
        documents.OpenOrActivate(json);
        documents.OpenOrActivate(welcome);

        documents.MoveToInsertion(0, 0);
        documents.MoveToInsertion(0, 1);
        Assert.Equal([overview, json, welcome], documents.Documents);

        documents.MoveToInsertion(0, 3);
        Assert.Equal([json, welcome, overview], documents.Documents);

        documents.MoveToInsertion(2, 0);
        Assert.Equal([overview, json, welcome], documents.Documents);

        documents.MoveToInsertion(1, 99);
        Assert.Equal([overview, welcome, json], documents.Documents);
    }

    private static Point Centre(TabItem tab, Window window) =>
        Translate(tab, new Point(tab.Bounds.Width / 2d, tab.Bounds.Height / 2d), window);

    private static Point Translate(Avalonia.Visual visual, Point point, Avalonia.Visual relativeTo) =>
        visual.TranslatePoint(point, relativeTo)
        ?? throw new InvalidOperationException("The control is not attached to the window.");

    private sealed class TabFixture : IDisposable
    {
        private readonly TempWorkspace workspace;
        private readonly AppHost host;

        private TabFixture(TempWorkspace workspace, AppHost host, ShellWindow window, ShellViewModel shell)
        {
            this.workspace = workspace;
            this.host = host;
            Window = window;
            Shell = shell;
        }

        public ShellWindow Window { get; }

        public ShellViewModel Shell { get; }

        public static async Task<TabFixture> CreateAsync()
        {
            var workspace = new TempWorkspace();
            var target = workspace.Combine("tabs.mocprj");
            File.Copy(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"), target);
            var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
            var window = host.Services.GetRequiredService<ShellWindow>();
            window.Show();
            HeadlessSession.Pump(window);
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            await shell.OpenProjectPathAsync(target);
            var session = host.Services.GetRequiredService<Mocassin.App.ViewModels.Projects.IProjectSessionService>()
                .ActiveSession!;
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath("project", session.Id, "json"),
                NavigationIntent.Activate));
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(ModelEditorDomains.Particle, session.Id),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);
            return new TabFixture(workspace, host, window, shell);
        }

        public List<TabItem> Tabs()
        {
            var control = Window.GetVisualDescendants().OfType<TabControl>()
                .Single(tab => AutomationProperties.GetName(tab) == "Document tabs");
            return control.GetVisualDescendants().OfType<TabItem>().OrderBy(TranslateX).ToList();
        }

        private double TranslateX(TabItem tab) =>
            tab.TranslatePoint(new Point(0, 0), Window)?.X ?? 0d;

        public void Dispose()
        {
            Window.Close();
            host.Dispose();
            workspace.Dispose();
        }
    }
}
