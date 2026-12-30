// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Commands;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Icons;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Document;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.Views.Viewer;
using Mocassin.App.Views.Viewer.Document;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.App.ViewModels.Viewer.Export;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Full viewer document identity, explorer/command registration, Show-in-3D selection, inspector, and accessibility.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerDocumentAndAccessibilityTests
{
    [Fact]
    public async Task ViewerDocumentTabReuseExplorerCommandAndInspectorWork()
    {
        using var host = new ShellTestHost(registerModelEditorCommands: true);
        var entry = await ProjectFixtures.LoadCeriaAsync();
        host.Workspace.Add(entry);
        host.Shell.Explorer.Refresh();

        Assert.Contains(host.Shell.Explorer.Nodes, node => node.Key == "project.viewer" && node.Label == "Viewer");
        var command = host.Shell.Commands.Find("model.open.viewer");
        Assert.NotNull(command);
        Assert.Equal(MenuKind.Model, command!.Menu);
        Assert.Equal("Show: 3D Viewer", command.PaletteLabel);
        Assert.Equal(IconKeys.Viewer, new AppIcon(IconKeys.Viewer).Key);
        Assert.True(IconKeys.IsKnown(IconKeys.Viewer));

        Assert.True(await host.Shell.Navigation.NavigateToAsync(
            new ModelPath("viewer", entry.Id),
            NavigationIntent.Activate));
        var document = Assert.IsType<ViewerDocumentViewModel>(host.Shell.Documents.ActiveDocument);
        Assert.Equal(new DocumentKey(DocumentKinds.ModelViewer, entry.Id), document.Key);
        Assert.Equal(DocumentKinds.ModelViewer, document.Key.Kind);
        await document.EnsureInitializedAsync();
        Assert.NotNull(document.Viewer.Result);
        Assert.True(document.Viewer.HasScene);
        Assert.Contains("atom(s)", document.SummaryText, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(document.HelpText));

        Assert.True(await host.Shell.Navigation.NavigateToAsync(
            new ModelPath("viewer", entry.Id),
            NavigationIntent.Activate));
        Assert.Single(host.Shell.Documents.Documents, candidate => candidate.Key.Kind == DocumentKinds.ModelViewer);
        var inspector = Assert.IsType<InspectorSummaryViewModel>(
            document.CreateInspector(new InspectorSelection(document.Key, entry.Id, [], null)));
        Assert.Equal("3D Viewer", inspector.Title);
        Assert.Contains(inspector.Details, detail => detail.Contains("Renderer", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(inspector.Details, detail => detail.Contains("default building block", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ShowIn3DSelectsObjectAndStaleObjectOpensWithoutSelection()
    {
        using var host = new ShellTestHost(registerModelEditorCommands: true);
        var entry = await ProjectFixtures.LoadCeriaAsync();
        host.Workspace.Add(entry);
        var site = entry.Project.Structure.Sites.First();

        Assert.True(await host.Shell.Navigation.NavigateToAsync(
            new ModelPath("viewer", site.Id.Value, ModelEditorDomains.CellSite),
            NavigationIntent.Activate));
        var document = Assert.IsType<ViewerDocumentViewModel>(host.Shell.Documents.ActiveDocument);
        await document.EnsureInitializedAsync();
        Assert.Equal("cellSite", document.SelectedTag?.Domain);
        Assert.Equal(site.Id.Value, document.SelectedTag?.ObjectId);

        var staleId = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5eff");
        Assert.True(await host.Shell.Navigation.NavigateToAsync(
            new ModelPath("viewer", staleId, ModelEditorDomains.CellSite),
            NavigationIntent.Activate));
        document = Assert.IsType<ViewerDocumentViewModel>(host.Shell.Documents.ActiveDocument);
        await document.EnsureInitializedAsync();
        Assert.NotEqual(staleId, document.SelectedTag?.ObjectId);
    }

    [Fact]
    public Task ViewerControlHasOneFocusStopNameHelpAndTextualSummary() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var document = ViewerTestSupport.CreateDocument(entry);
                await document.EnsureInitializedAsync();
                var view = new ViewerDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var control = Assert.Single(window.GetVisualDescendants().OfType<ViewerControl>());
                    Assert.True(control.Focusable);
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)));
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(control)));
                    Assert.Contains("atom(s)", document.SummaryText, StringComparison.Ordinal);
                    Assert.False(string.IsNullOrWhiteSpace(document.RendererMode));
                    Assert.NotNull(control.RenderHost);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task FullViewerPickSelectsObjectAndRequestsOwningEditorNavigation()
    {
        using var host = new ShellTestHost(registerModelEditorCommands: true);
        var entry = await ProjectFixtures.LoadCeriaAsync();
        host.Workspace.Add(entry);
        Assert.True(await host.Shell.Navigation.NavigateToAsync(
            new ModelPath("viewer", entry.Id),
            NavigationIntent.Activate));
        var document = Assert.IsType<ViewerDocumentViewModel>(host.Shell.Documents.ActiveDocument);
        await document.EnsureInitializedAsync();
        var navigation = new List<ModelPath>();
        var selectionUpdates = 0;
        document.NavigationRequested += (_, path) => navigation.Add(path);
        document.SelectionChanged += (_, _) => selectionUpdates++;
        var atomNode = document.Viewer.Scene!.Nodes.First(static node =>
            node.Category == "Atom" && node.Instances is { Instances.Length: > 0 });
        var world = atomNode.Instances!.Instances[0].Translation;
        var clip = System.Numerics.Vector4.Transform(
            new System.Numerics.Vector4(world, 1f),
            document.Viewer.Camera.GetMatrices(1f).ViewProjection);
        var ndc = new System.Numerics.Vector3(clip.X, clip.Y, clip.Z) / clip.W;
        var hit = document.Viewer.Pick(ndc.X, ndc.Y, 1f);
        Assert.NotNull(hit?.Tag);
        Assert.NotNull(document.SelectedTag);
        Assert.Single(navigation);
        Assert.Equal(ModelEditorDomains.CellSite, navigation[0].Domain);
        Assert.Equal(hit!.Tag!.ObjectId, navigation[0].ObjectId);
        Assert.True(selectionUpdates > 0);
        var inspector = Assert.IsType<InspectorSummaryViewModel>(document.CreateInspector(
            new InspectorSelection(document.Key, entry.Id, [], null)));
        Assert.Contains(inspector.Details, detail => detail.Contains("Selected:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FullViewerOccupancySelectorUsesJobLatticeAndReportsFallbackWarnings()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        using var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        Assert.Equal("Default building block", document.OccupancySummary);
        Assert.IsType<ViewerOccupancyRequest.Default>(((ProjectSceneSource)document.CreateRequest().Source).Occupancy);

        document.SelectedOccupancyMode = ViewerDocumentViewModel.JobLatticeOccupancyMode;
        document.SelectedOccupancyTemplate = document.OccupancyTemplates[0];
        document.OccupancyCollectionIndex = 0;
        document.OccupancyConfigIndex = 0;
        document.OccupancyJobIndex = 0;
        await document.ApplyOccupancyCommand.ExecuteAsync(null);
        Assert.Null(document.OccupancyError);
        Assert.IsType<ViewerOccupancyRequest.JobLattice>(((ProjectSceneSource)document.CreateRequest().Source).Occupancy);
        Assert.Equal(ViewerOccupancyKind.JobLattice, document.Viewer.Result!.Lattice?.Kind);
        Assert.Contains(document.Viewer.Result.Scene!.Nodes.SelectMany(static node => node.Instances?.Instances ?? []),
            static instance => instance.Tag?.Detail?.Contains("occupancy:JobLattice", StringComparison.Ordinal) == true);
        Assert.Contains("Job lattice", document.OccupancySummary, StringComparison.Ordinal);
        var inspector = Assert.IsType<InspectorSummaryViewModel>(
            document.CreateInspector(new InspectorSelection(document.Key, entry.Id, [], null)));
        Assert.Contains(inspector.Details, detail => detail.Contains("Occupancy: Job lattice", StringComparison.Ordinal));

        document.OccupancyJobIndex = 99;
        await document.ApplyOccupancyCommand.ExecuteAsync(null);
        Assert.True(document.Viewer.Result!.UsesDefaultOccupancy);
        Assert.NotNull(document.Viewer.Result.Lattice);
        Assert.Equal(ViewerOccupancyKind.Default, document.Viewer.Result.Lattice!.Kind);
        Assert.True(document.Viewer.Result.Lattice.PositionCount > 0);
        Assert.Equal(document.Viewer.Result.Lattice.PositionCount, document.Viewer.Result.Lattice.Particles.Length);
        Assert.NotEmpty(document.Viewer.Result.Warnings);
        Assert.Contains(document.Viewer.Result.Warnings, warning => warning.Contains("default occupancy", StringComparison.OrdinalIgnoreCase));
        document.Dispose();
    }

    [Fact]
    public async Task ExportSettingsControlResolutionTransparencyAndValidation()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var storage = new FakeStorageService { SaveImagePath = "/tmp/custom.png" };
        var capture = new RecordingCapture();
        using var document = ViewerTestSupport.CreateDocument(entry, storage, capture: capture);
        await document.EnsureInitializedAsync();
        document.ExportWidth = 320;
        document.ExportHeight = 240;
        document.ExportTransparentBackground = true;
        await document.ExportPngCommand.ExecuteAsync(null);
        Assert.Null(document.ExportError);
        Assert.NotNull(capture.LastRequest);
        Assert.Equal(320, capture.LastRequest!.PixelWidth);
        Assert.Equal(240, capture.LastRequest.PixelHeight);
        Assert.True(capture.LastRequest.TransparentBackground);
        Assert.Equal(1, capture.CallCount);

        document.ExportWidth = 5000;
        await document.ExportPngCommand.ExecuteAsync(null);
        Assert.True(document.HasExportError);
        Assert.Contains("3840", document.ExportError, StringComparison.Ordinal);
        Assert.Equal(1, capture.CallCount);
        document.Dispose();
    }

    [Fact]
    public Task FullViewerHasResizableFractionalSettingsLegendPanel() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var document = ViewerTestSupport.CreateDocument(entry);
                await document.EnsureInitializedAsync();
                var view = new ViewerDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 700, Content = view };
                window.Show();
                try
                {
                    HeadlessSession.Pump(window);
                    Assert.Equal(3, view.BodyGrid.ColumnDefinitions.Count);
                    Assert.True(view.BodyGrid.ColumnDefinitions[0].Width.IsStar);
                    Assert.True(view.BodyGrid.ColumnDefinitions[2].Width.IsStar);
                    Assert.True(double.IsNaN(view.SettingsPanel.Width));
                    Assert.Equal(220, view.SettingsPanel.MinWidth);
                    Assert.True(view.SettingsPanel.Bounds.Width > 0);
                    Assert.True(view.SettingsPanel.Bounds.Width < 500);
                    var legend = view.GetVisualDescendants().OfType<ItemsControl>()
                        .Single(control => AutomationProperties.GetName(control) == "Viewer legend");
                    Assert.True(((System.Collections.IEnumerable)legend.ItemsSource!).Cast<object>().Any());

                    view.ApplyPanelFraction(0.05);
                    Assert.Equal(0.20, view.PanelFraction, 3);
                    view.ApplyPanelFraction(0.45);
                    HeadlessSession.Pump(window);
                    Assert.Equal(0.45, view.PanelFraction, 3);
                    view.CommitSplitterFraction();
                    Assert.InRange(view.PanelFraction, 0.20, 0.60);

                    document.IsSettingsPanelVisible = false;
                    HeadlessSession.Pump(window);
                    Assert.False(view.SettingsPanel.IsVisible);
                    Assert.Equal(0, view.BodyGrid.ColumnDefinitions[1].Width.Value);
                    Assert.Equal(0, view.BodyGrid.ColumnDefinitions[2].Width.Value);
                    document.IsSettingsPanelVisible = true;
                    HeadlessSession.Pump(window);
                    Assert.True(view.SettingsPanel.IsVisible);
                    Assert.True(view.BodyGrid.ColumnDefinitions[2].Width.IsStar);
                }
                finally
                {
                    window.Close();
                    document.Dispose();
                }
            });

    private sealed class RecordingCapture : IViewerFrameCapture
    {
        public int CallCount { get; private set; }
        public RenderCaptureRequest? LastRequest { get; private set; }
        public Task<RenderFrameImage> CaptureAsync(
            Mocassin.App.ViewModels.Viewer.ViewerInstanceViewModel viewer,
            RenderCaptureRequest request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastRequest = request;
            return Task.FromResult(new RenderFrameImage(
                2,
                2,
                8,
                RenderPixelFormat.Bgra8888Premultiplied,
                [10, 20, 30, 255, 10, 20, 30, 255, 10, 20, 30, 255, 10, 20, 30, 255]));
        }
    }
}
