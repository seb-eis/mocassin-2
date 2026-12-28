// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer.Overlay;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.Views.Viewer;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Software fallback status, deterministic PNG/summary export, overlay composition, and no trajectory/video commands.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerFallbackExportTests
{
    [Fact]
    public async Task SoftwareViewerExportsPngAndDeterministicSceneSummary()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var storage = new FakeStorageService
        {
            SaveImagePath = "/tmp/viewer.png",
            SavePath = "/tmp/viewer-summary.json",
        };
        var document = ViewerTestSupport.CreateDocument(entry, storage);
        await document.EnsureInitializedAsync();
        Assert.Contains("2D projection", document.RendererMode, StringComparison.OrdinalIgnoreCase);

        await document.ExportPngCommand.ExecuteAsync(null);
        Assert.NotNull(storage.LastWrittenBytes);
        Assert.Equal([137, 80, 78, 71, 13, 10, 26, 10], storage.LastWrittenBytes!.Take(8).ToArray());
        Assert.Equal(1280, BinaryPrimitives.ReadInt32BigEndian(storage.LastWrittenBytes.AsSpan(16, 4)));
        Assert.Equal(800, BinaryPrimitives.ReadInt32BigEndian(storage.LastWrittenBytes.AsSpan(20, 4)));

        await document.ExportSceneSummaryCommand.ExecuteAsync(null);
        Assert.True(storage.Files.TryGetValue("/tmp/viewer-summary.json", out var summary));
        Assert.Contains("\"format\": \"viewer-scene-summary/1\"", summary);
        Assert.Contains("\"rendererMode\"", summary);
        Assert.DoesNotContain("trajectory", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("video", summary, StringComparison.OrdinalIgnoreCase);

        var first = summary!;
        await document.ExportSceneSummaryCommand.ExecuteAsync(null);
        Assert.Equal(first, storage.Files["/tmp/viewer-summary.json"]);
    }

    [Fact]
    public void OverlayCompositionContainsLabelsGuidesSelectionAndLegend()
    {
        var basePixels = Enumerable.Repeat((byte)20, 160 * 120 * 4).ToArray();
        for (var index = 3; index < basePixels.Length; index += 4)
        {
            basePixels[index] = 255;
        }

        var baseFrame = new RenderFrameImage(160, 120, 160 * 4, RenderPixelFormat.Bgra8888Premultiplied, [.. basePixels]);
        var overlay = new ViewerOverlayModel(
            160,
            120,
            [new ViewerOverlayText(10, 10, "Site A", 0xFFFFFFFF, 1)],
            [new ViewerOverlayLine(4, 100, 80, 100, 0xFFFF0000, 2)],
            [new ViewerOverlayMarker(80, 60, 8, 0xFFFFFF00, "selection")],
            [new ViewerLegendRow("Renderer", "2D projection (software renderer)")]);
        var composed = ViewerOverlayRenderer.Compose(baseFrame, overlay);
        Assert.Equal(baseFrame.Width, composed.Width);
        Assert.Equal(baseFrame.Height, composed.Height);
        Assert.NotEqual(baseFrame.Pixels.ToArray(), composed.Pixels.ToArray());
        var again = ViewerOverlayRenderer.Compose(baseFrame, overlay);
        Assert.Equal(composed.Pixels.ToArray(), again.Pixels.ToArray());

        var legendOnly = new ViewerOverlayModel(
            160,
            120,
            [],
            [],
            [],
            [new ViewerLegendRow("Renderer", "2D projection (software renderer)", 0xFFFFBE46)]);
        var legendComposed = ViewerOverlayRenderer.Compose(baseFrame, legendOnly);
        Assert.NotEqual(baseFrame.Pixels.ToArray(), legendComposed.Pixels.ToArray());
    }

    [Fact]
    public Task LiveOverlayLegendDrawsIntoTheRenderTarget() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var legend = new ViewerOverlayModel(
                    160,
                    120,
                    [],
                    [],
                    [],
                    [new ViewerLegendRow("Renderer", "2D projection (software renderer)", 0xFFFFBE46)]);
                static byte[] Render(Avalonia.Media.Imaging.RenderTargetBitmap bitmap)
                {
                    using var stream = new MemoryStream();
                    bitmap.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                    return stream.ToArray();
                }

                using var without = new Avalonia.Media.Imaging.RenderTargetBitmap(
                    new Avalonia.PixelSize(160, 120), new Avalonia.Vector(96, 96));
                using (var context = without.CreateDrawingContext())
                {
                    context.FillRectangle(Avalonia.Media.Brushes.Black, new Avalonia.Rect(0, 0, 160, 120));
                }

                using var withLegend = new Avalonia.Media.Imaging.RenderTargetBitmap(
                    new Avalonia.PixelSize(160, 120), new Avalonia.Vector(96, 96));
                using (var context = withLegend.CreateDrawingContext())
                {
                    context.FillRectangle(Avalonia.Media.Brushes.Black, new Avalonia.Rect(0, 0, 160, 120));
                    ViewerOverlayRenderer.Draw(context, legend, new Avalonia.Size(160, 120), Avalonia.Media.Brushes.Gray);
                }

                Assert.NotEqual(Render(without), Render(withLegend));
            });

    [Fact]
    public async Task CaptureUsesLiveSubmittedSceneAndTransparentBackground()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true));
        var scene = new Mocassin.Rendering.Scenes.Scene
        {
            Nodes =
            [
                new Mocassin.Rendering.Scenes.SceneNode
                {
                    NodeId = "atom",
                    Kind = Mocassin.Rendering.Scenes.SceneNodeKind.Atom,
                    Mesh = Mocassin.Rendering.Scenes.MeshFactory.Create(Mocassin.Rendering.Scenes.MeshKind.UnitSphere),
                    Material = new Mocassin.Rendering.Scenes.Material(new Mocassin.Rendering.Scenes.RenderColor(200, 100, 50)),
                    Bounds = new Mocassin.Rendering.Scenes.Bounds3(new System.Numerics.Vector3(-1), new System.Numerics.Vector3(1)),
                },
            ],
            Box = new Mocassin.Rendering.Scenes.RenderBox(
                new System.Numerics.Vector3(-1),
                new System.Numerics.Vector3(1),
                true,
                System.Numerics.Matrix4x4.Identity),
            Lighting = Mocassin.Rendering.Scenes.Lighting.Default,
        };
        backend.SubmitFrame(
            scene,
            new Camera(new System.Numerics.Vector3(0, 0, 6), System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitY, ProjectionMode.Perspective),
            new RenderFrameOptions(false, true, null, 1));
        var capture = await backend.CaptureAsync(new RenderCaptureRequest(64, 48, true, null));
        Assert.Equal(64, capture.Width);
        Assert.Equal(48, capture.Height);
        Assert.Contains(capture.Pixels.ToArray(), static value => value != 0);
    }

    [Fact]
    public async Task ExportOverlayExcludesLiveHoverState()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
        };
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, ViewerTestSupport.ProjectRequest(entry, presentation));
        var selectedTag = instance.Scene!.Nodes.First(static node => node.Tag is not null).Tag!;
        instance.SetSelectedTag(selectedTag);
        instance.SetHoveredTag(new SceneTag("cellSite", Guid.NewGuid(), Detail: "live hover only"));
        var capture = new ViewerFrameCaptureService();
        var request = new RenderCaptureRequest(160, 120, false, new Mocassin.Rendering.Scenes.RenderColor(20, 20, 20));
        var hovered = await capture.CaptureAsync(instance, request);
        instance.SetHoveredTag(null);
        var plain = await capture.CaptureAsync(instance, request);
        Assert.Equal(plain.Pixels.ToArray(), hovered.Pixels.ToArray());
    }

    [Fact]
    public async Task ExportWithLabelsGuidesSelectionContainsDeterministicOverlayAndSceneSummaryState()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowLabels = true,
            ShowIndices = true,
            ShowAxes = true,
            ShowScaleBar = true,
            ShowCell = true,
            ShowAtoms = true,
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
        };
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, ViewerTestSupport.ProjectRequest(entry, presentation));
        var tag = instance.Scene!.Nodes.First(static node => node.Category == "Atom").Instances!.Instances[0].Tag!;
        instance.SetSelectedTag(tag);
        var capture = new ViewerFrameCaptureService();
        var request = new RenderCaptureRequest(160, 120, false, new Mocassin.Rendering.Scenes.RenderColor(20, 20, 20));
        var baseImage = await instance.CaptureAsync(request);
        var composed = await capture.CaptureAsync(instance, request);
        Assert.NotEqual(baseImage.Pixels.ToArray(), composed.Pixels.ToArray());
        var again = await capture.CaptureAsync(instance, request);
        Assert.Equal(composed.Pixels.ToArray(), again.Pixels.ToArray());

        var summary = Mocassin.App.ViewModels.Viewer.Export.ViewerSceneSummaryExporter.ToJson(
            entry.Project,
            instance.Result,
            instance.Camera,
            instance.Selection,
            instance.RendererMode,
            null,
            Mocassin.App.ViewModels.Viewer.Settings.ViewerSettings.Default with { ShowLabels = true, ShowAxes = true });
        Assert.Contains("\"labels\": true", summary, StringComparison.Ordinal);
        Assert.Contains("\"axes\": true", summary, StringComparison.Ordinal);
        Assert.Contains("\"selection\"", summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnavailableRendererStatusShowsFallbackAndDiagnosticsActionWritesConsoleReport()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var console = new ConsoleService(new InlineUiDispatcher(), TimeProvider.System);
        var document = ViewerTestSupport.CreateDocument(entry, console: console);
        await document.EnsureInitializedAsync();
        var selection = new RenderBackendSelection(
            new Mocassin.Rendering.Backend.Software.Software2DRenderBackendFactory(),
            "software2d",
            RenderBackendKind.Software2D,
            "VulkanLoaderMissing",
            "2D projection (software fallback)",
            "The Vulkan loader is missing; using the software fallback.",
            true,
            false);
        document.Viewer.UpdateRenderStatus(new ViewerRenderStatus(
            selection,
            RenderBackendStatus.Failed,
            "VulkanLoaderMissing",
            "Loader missing",
            true,
            false,
            selection.StatusText,
            selection.HelpText));
        Assert.True(document.IsFallback);
        Assert.Contains("2D projection (software fallback)", document.RendererMode, StringComparison.Ordinal);
        document.OpenDiagnosticsCommand.Execute(null);
        Assert.Contains(
            console.ApplicationChannel.VisibleEntries,
            entry => entry.Message.Contains("Renderer report:", StringComparison.Ordinal) &&
                entry.Message.Contains("VulkanLoaderMissing", StringComparison.Ordinal));
    }
}
