// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Overlay;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.Views.Platform;
using Mocassin.App.Views.Viewer;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.Tests.Viewer;

[Trait("Tier", "Profile")]
public sealed class ViewerPipelineProfileTests
{
    private static RenderScene TinyScene()
    {
        var mesh = MeshFactory.Create(MeshKind.LineSegment);
        var material = new Material(new RenderColor(170, 180, 196), Opacity: 0.85f, Preset: MaterialPreset.Wireframe);
        var nodes = new List<SceneNode>();
        for (var index = 0; index < 12; index++)
        {
            var start = new Vector3(index % 3, (index / 3) % 2, index / 6) * 4f;
            var end = start + new Vector3(1, 1, 1);
            nodes.Add(new SceneNode
            {
                NodeId = $"cell:edge:{index}", Kind = SceneNodeKind.Cell,
                Transform = Mocassin.Rendering.Scenes.Transform.FromTranslationRotationScale((start + end) * 0.5f, Quaternion.Identity, new Vector3(0.025f, 1f, 0.025f)),
                Mesh = mesh, Material = material, Category = "Cell", IsPickable = false,
                Bounds = new Bounds3(Vector3.Min(start, end), Vector3.Max(start, end)),
            });
        }
        return new RenderScene
        {
            Nodes = [.. nodes], Box = new RenderBox(Vector3.Zero, Vector3.One, true, Matrix4x4.Identity),
            Lighting = Lighting.Default,
            Guides = new SceneGuides(Axes: true, ViewCube: true, ScaleBar: true, RenderBox: true),
        };
    }

    [Fact]
    public Task ProfilePresentationOverlayAndInteraction() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var output = new StringBuilder();
                var scene = TinyScene();
                var camera = new Camera(new Vector3(8, 6, 8), new Vector3(3, 2, 1), Vector3.UnitY, ProjectionMode.Perspective);
                var presentation = ViewerScenePresentation.Embedded with { Mode = ViewerSceneMode.Full, ShowViewCube = true, ShowScaleBar = true, ShowAxes = true };
                var selection = ViewerSelection.Empty;
                for (var i = 0; i < 5; i++) ViewerOverlayBuilder.Build(scene, camera, 1280, 800, selection, presentation);
                var buildTimes = new List<double>();
                for (var i = 0; i < 50; i++)
                {
                    var sw = Stopwatch.StartNew();
                    ViewerOverlayBuilder.Build(scene, camera, 1920, 1080, selection, presentation);
                    sw.Stop(); buildTimes.Add(sw.Elapsed.TotalMilliseconds);
                }
                output.AppendLine(CultureInfo.InvariantCulture, $"overlay build 1920x1080 avg={buildTimes.Average():0.###}ms median={Median(buildTimes):0.###}ms");
                var overlay = ViewerOverlayBuilder.Build(scene, camera, 1920, 1080, selection, presentation);
                var drawTimes = new List<double>();
                for (var i = 0; i < 10; i++)
                {
                    using var bitmap = new RenderTargetBitmap(new Avalonia.PixelSize(1920, 1080), new Avalonia.Vector(96, 96));
                    var sw = Stopwatch.StartNew();
                    using (var context = bitmap.CreateDrawingContext())
                    {
                        ViewerOverlayRenderer.Draw(context, overlay, new Avalonia.Size(1920, 1080), Brushes.LightGray);
                    }
                    sw.Stop(); drawTimes.Add(sw.Elapsed.TotalMilliseconds);
                }
                output.AppendLine(CultureInfo.InvariantCulture, $"overlay draw 1920x1080 avg={drawTimes.Average():0.###}ms median={Median(drawTimes):0.###}ms");
                foreach (var (w, h) in new[] { (640, 480), (1280, 800), (1920, 1080) })
                {
                    var pixels = new byte[w * h * 4];
                    Array.Fill(pixels, (byte)17);
                    for (var index = 3; index < pixels.Length; index += 4) pixels[index] = 255;
                    var image = new RenderFrameImage(w, h, w * 4, RenderPixelFormat.Bgra8888Premultiplied, [.. pixels]);
                    using var host = new AvaloniaRenderHost();
                    host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(1, new RenderSurface(w, h, 1.0, RenderSurfacePlatform.Headless, true), RenderFrameStatus.Presented, image));
                    var times = new List<double>(); long sequence = 1;
                    for (var i = 0; i < 20; i++)
                    {
                        var sw = Stopwatch.StartNew();
                        host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(++sequence, new RenderSurface(w, h, 1.0, RenderSurfacePlatform.Headless, true), RenderFrameStatus.Presented, image));
                        sw.Stop(); times.Add(sw.Elapsed.TotalMilliseconds);
                    }
                    output.AppendLine(CultureInfo.InvariantCulture, $"host present {w}x{h} avg={times.Average():0.###}ms median={Median(times):0.###}ms");
                }

                var factory = new CountingBackendFactory();
                var previousFactories = AvaloniaRenderWindowRegistry.FactoriesOverrideForTests;
                AvaloniaRenderWindowRegistry.FactoriesOverrideForTests = [factory, new Software2DRenderBackendFactory()];
                AvaloniaRenderWindowRegistry.PlatformOverrideForTests = RenderSurfacePlatform.Headless;
                try
                {
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                    var control = new ViewerControl { Width = 640, Height = 480, DataContext = instance };
                    var window = new Window { Width = 680, Height = 520, Content = control };
                    window.Show();
                    try
                    {
                        var deadline = Environment.TickCount64 + 5000;
                        while (factory.SubmitCount == 0 && Environment.TickCount64 < deadline) { HeadlessSession.Pump(window); Thread.Sleep(10); }
                        HeadlessSession.Pump(window);
                        output.AppendLine(CultureInfo.InvariantCulture, $"interaction: initial submissions={factory.SubmitCount}");
                        var before = factory.SubmitCount;
                        instance.Orbit(10f, 0f);
                        HeadlessSession.Pump(window);
                        output.AppendLine(CultureInfo.InvariantCulture, $"interaction: one Orbit submissions={factory.SubmitCount - before}");
                        before = factory.SubmitCount;
                        for (var i = 0; i < 10; i++) { instance.Orbit(1f, 0f); HeadlessSession.Pump(window); }
                        output.AppendLine(CultureInfo.InvariantCulture, $"interaction: 10 Orbits submissions={factory.SubmitCount - before}");
                        before = factory.SubmitCount;
                        instance.Pan(1f, 0f);
                        HeadlessSession.Pump(window);
                        output.AppendLine(CultureInfo.InvariantCulture, $"interaction: one Pan submissions={factory.SubmitCount - before}");
                    }
                    finally { window.Close(); instance.Dispose(); }
                }
                finally
                {
                    AvaloniaRenderWindowRegistry.FactoriesOverrideForTests = previousFactories;
                    AvaloniaRenderWindowRegistry.PlatformOverrideForTests = null;
                }
                File.WriteAllText(Environment.GetEnvironmentVariable("PROFILE_OUT_APP") ?? ".tmp/profile-app-after.txt", output.ToString());
            });

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(static v => v).ToList();
        return sorted.Count % 2 == 0 ? (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2 : sorted[sorted.Count / 2];
    }

    private sealed class CountingBackendFactory : IRenderBackendFactory
    {
        public int SubmitCount { get; set; }
        public string BackendId => "counting";
        public RenderBackendKind Kind => RenderBackendKind.Vulkan;
        public int Priority => 100;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "CountingAvailable", "counting");
        public IRenderBackend Create(IRenderBackendCreateContext context) => new CountingBackend(this);
    }

    private sealed class CountingBackend(CountingBackendFactory owner) : IRenderBackend
    {
        private long sequence;
        private static readonly RenderFrameImage Frame = new(4, 4, 16, RenderPixelFormat.Bgra8888Premultiplied,
            System.Collections.Immutable.ImmutableArray.Create<byte>(Enumerable.Repeat((byte)255, 64).ToArray()));
        public RenderBackendCapabilities Capabilities { get; } = new("Vulkan", "Fake GPU", "0x1002", "1.0", 4096, 100000, true, true) { DeviceType = "IntegratedGpu", DeviceId = 0x15bf };
        public RenderBackendStatus Status { get; private set; } = RenderBackendStatus.Uninitialized;
        public RenderStatistics Statistics { get; private set; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) => Status = RenderBackendStatus.Ready;
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options)
        {
            owner.SubmitCount++;
            var next = ++sequence;
            Statistics = new RenderStatistics(1, 12, 0, 192, 1.0) { FrameWidth = 640, FrameHeight = 480, SceneMilliseconds = 0.01, CommandRecordingMilliseconds = 0.05, SubmitWaitMilliseconds = 0.4, ReadbackMilliseconds = 0.5 };
            Dispatcher.UIThread.Post(() => FrameCompleted?.Invoke(this, new RenderFrameCompletedEventArgs(
                next, new RenderSurface(640, 480, 1.0, RenderSurfacePlatform.Headless, true), RenderFrameStatus.Presented, Frame)));
            return new RenderFrameSubmission(next, RenderFrameDisposition.Accepted);
        }
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) => Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() { }
    }
}
