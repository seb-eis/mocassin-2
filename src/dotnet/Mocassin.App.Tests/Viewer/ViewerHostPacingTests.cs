// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Threading;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.Views.Platform;
using Mocassin.App.Views.Viewer;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Paced live-session presentation, single-submission gestures, allocation-free present copy, and persistent-drop
/// safety.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerHostPacingTests
{
    [Fact]
    public Task InitialSessionStatusExposesCapabilitiesAndReadyAdapter() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var backend = new ManualCompletionBackend(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true));
                using var session = CreateSession(backend, paceInFlight: false);
                Assert.Same(backend.Capabilities, session.Status.Capabilities);
                Assert.Contains("Test GPU", session.Status.Message ?? string.Empty, StringComparison.Ordinal);
            });

    [Fact]
    public Task PacedSessionPresentsEveryInFlightFrameAndSubmitsLatestAfterCompletion() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var backend = new ManualCompletionBackend(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true));
                using var session = CreateSession(backend, paceInFlight: true);
                var completed = new List<RenderFrameCompletedEventArgs>();
                session.FrameCompleted += (_, args) => completed.Add(args);
                var scene = EmptyScene();
                var firstCamera = new Camera(
                    new System.Numerics.Vector3(1, 2, 3),
                    System.Numerics.Vector3.Zero,
                    System.Numerics.Vector3.UnitY,
                    ProjectionMode.Perspective);
                var cameras = new[]
                {
                    firstCamera,
                    firstCamera with { Position = new System.Numerics.Vector3(2, 2, 3) },
                    firstCamera with { Position = new System.Numerics.Vector3(3, 2, 3) },
                    firstCamera with { Position = new System.Numerics.Vector3(4, 2, 3) },
                    firstCamera with { Position = new System.Numerics.Vector3(5, 2, 3) },
                };

                session.Submit(scene, cameras[0]);
                Assert.Single(backend.SubmittedCameras);
                Assert.Equal(cameras[0], backend.SubmittedCameras[0]);

                // Rapid camera updates while one frame is in flight are coalesced in the session, latest wins.
                for (var index = 1; index < cameras.Length; index++)
                {
                    session.Submit(scene, cameras[index]);
                }

                Assert.Single(backend.SubmittedCameras);
                Assert.Empty(completed);

                backend.RaiseCompleted(1, RenderFrameStatus.Presented, Frame(4, 4, 10));
                var first = Assert.Single(completed);
                Assert.Equal(RenderFrameStatus.Presented, first.Status);
                Assert.Equal(2, backend.SubmittedCameras.Count);
                Assert.Equal(cameras[^1], backend.SubmittedCameras[^1]);

                backend.RaiseCompleted(2, RenderFrameStatus.Presented, Frame(4, 4, 20));
                Assert.Equal(2, completed.Count);
                Assert.All(completed, item => Assert.Equal(RenderFrameStatus.Presented, item.Status));
                Assert.Equal([1L, 2L], completed.Select(static item => item.Sequence).ToArray());
            });

    [Fact]
    public Task PacedCapturePublishesLatestCoalescedCameraBeforeReadingBack() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var backend = new ManualCompletionBackend(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true));
                using var session = CreateSession(backend, paceInFlight: true);
                var scene = EmptyScene();
                var firstCamera = new Camera(
                    new System.Numerics.Vector3(1, 2, 3),
                    System.Numerics.Vector3.Zero,
                    System.Numerics.Vector3.UnitY,
                    ProjectionMode.Perspective);
                var latestCamera = firstCamera with { Position = new System.Numerics.Vector3(9, 2, 3) };
                session.Submit(scene, firstCamera);
                session.Submit(scene, latestCamera);
                Assert.Single(backend.SubmittedCameras);

                var capture = session.CaptureAsync(new RenderCaptureRequest(32, 32, false, null));
                Assert.Equal(2, backend.SubmittedCameras.Count);
                Assert.Equal(latestCamera, backend.SubmittedCameras[^1]);
                Assert.Equal(latestCamera, backend.CapturedCamera);
                Assert.True(capture.IsCompleted);
            });

    [Fact]
    public Task PacedSessionDefersPersistentDropResponsesWithoutRecursionOrBusySpin() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                foreach (var disposition in new[]
                         {
                             RenderFrameDisposition.DroppedBackpressure,
                             RenderFrameDisposition.DroppedHidden,
                             RenderFrameDisposition.DroppedDisposed,
                         })
                {
                    var backend = new AlwaysDropBackend(disposition);
                    using var session = CreateSession(backend, paceInFlight: true);
                    session.Submit(EmptyScene(), Camera.Default);
                    Assert.Equal(1, backend.SubmitCount);

                    if (disposition is RenderFrameDisposition.DroppedBackpressure)
                    {
                        // A status event may retry once, but must not recurse or spin while the drop persists.
                        backend.RaiseReady();
                        Assert.Equal(2, backend.SubmitCount);
                        backend.RaiseReady();
                        Assert.Equal(3, backend.SubmitCount);
                    }
                    else
                    {
                        // Hidden/disposed drops are handled as the current version; a status event does not spin.
                        backend.RaiseReady();
                        Assert.Equal(1, backend.SubmitCount);
                        session.Submit(EmptyScene(), Camera.Default);
                        Assert.Equal(2, backend.SubmitCount);
                    }
                }
            });

    [Fact]
    public Task PacedSessionDisposalCancelsPendingAndIgnoresLateCompletions() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var backend = new ManualCompletionBackend(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true));
                var session = CreateSession(backend, paceInFlight: true);
                var completed = new List<RenderFrameCompletedEventArgs>();
                session.FrameCompleted += (_, args) => completed.Add(args);
                session.Submit(EmptyScene(), Camera.Default);
                session.Submit(EmptyScene(), Camera.Default with { Position = new System.Numerics.Vector3(0, 0, 8) });
                Assert.Single(backend.SubmittedCameras);
                session.Dispose();
                backend.RaiseCompleted(1, RenderFrameStatus.Cancelled, null);
                Assert.Empty(completed);
                Assert.Single(backend.SubmittedCameras);
            });

    [Fact]
    public Task HostCameraGesturesSubmitOncePerGesture() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var factory = new CountingFrameBackendFactory();
                var previous = AvaloniaRenderWindowRegistry.FactoriesOverrideForTests;
                AvaloniaRenderWindowRegistry.FactoriesOverrideForTests =
                [
                    factory,
                    new Software2DRenderBackendFactory(),
                ];
                AvaloniaRenderWindowRegistry.PlatformOverrideForTests = RenderSurfacePlatform.Headless;
                try
                {
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                    var control = new ViewerControl { Width = 320, Height = 240, DataContext = instance };
                    var window = new Window { Width = 340, Height = 260, Content = control };
                    window.Show();
                    try
                    {
                        var deadline = Environment.TickCount64 + 5000;
                        while (factory.SubmitCount == 0 && Environment.TickCount64 < deadline)
                        {
                            HeadlessSession.Pump(window);
                            Thread.Sleep(10);
                        }

                        // Let the initial layout/resize frame settle before counting gesture submissions.
                        for (var pass = 0; pass < 3; pass++)
                        {
                            HeadlessSession.Pump(window);
                        }

                        var before = factory.SubmitCount;
                        instance.Orbit(12f, 4f);
                        HeadlessSession.Pump(window);
                        Assert.Equal(1, factory.SubmitCount - before);

                        before = factory.SubmitCount;
                        instance.Pan(2f, 1f);
                        HeadlessSession.Pump(window);
                        Assert.Equal(1, factory.SubmitCount - before);

                        before = factory.SubmitCount;
                        instance.Zoom(1f);
                        HeadlessSession.Pump(window);
                        Assert.Equal(1, factory.SubmitCount - before);
                    }
                    finally
                    {
                        window.Close();
                        instance.Dispose();
                    }
                }
                finally
                {
                    AvaloniaRenderWindowRegistry.FactoriesOverrideForTests = previous;
                    AvaloniaRenderWindowRegistry.PlatformOverrideForTests = null;
                }
            });

    [Fact]
    public Task PresentFrameCopiesWithoutPerRowAllocations() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var host = new AvaloniaRenderHost();
                var surface = new RenderSurface(1280, 800, 1, RenderSurfacePlatform.Headless, true);
                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(1, surface, RenderFrameStatus.Presented, Frame(1280, 800, 10)));
                var image = Frame(1280, 800, 20);
                var args = new RenderFrameCompletedEventArgs(2, surface, RenderFrameStatus.Presented, image);
                var before = GC.GetAllocatedBytesForCurrentThread();
                host.ApplyCompletedFrame(args);
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.True(
                    allocated < 128 * 1024,
                    $"Presenting a 1280x800 frame allocated {allocated} bytes; expected a direct copy without per-row buffers.");
                Assert.Equal(2, host.PresentedFrameCount);
                host.Dispose();
            });

    private static AvaloniaRenderSession CreateSession(IRenderBackend backend, bool paceInFlight)
    {
        var lease = new FakeLease(backend);
        var selection = new RenderBackendSelection(
            new Software2DRenderBackendFactory(),
            "software2d",
            RenderBackendKind.Software2D,
            "Test",
            "Test",
            "Test",
            false,
            true);
        return new AvaloniaRenderSession(new AcquiredRenderLease(lease, selection), paceInFlight);
    }

    private static RenderScene EmptyScene() => new()
    {
        Nodes = [],
        Box = new Mocassin.Rendering.Scenes.RenderBox(
            System.Numerics.Vector3.Zero,
            System.Numerics.Vector3.One,
            false,
            System.Numerics.Matrix4x4.Identity),
        Lighting = Mocassin.Rendering.Scenes.Lighting.Default,
    };

    private static RenderFrameImage Frame(int width, int height, byte value)
    {
        var pixels = Enumerable.Repeat(value, width * height * 4).ToArray();
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index + 3] = 255;
        }

        return new RenderFrameImage(
            width,
            height,
            width * 4,
            RenderPixelFormat.Bgra8888Premultiplied,
            [.. pixels]);
    }

    private sealed class FakeLease(IRenderBackend backend) : IRenderBackendLease
    {
        public Guid LeaseId { get; } = Guid.NewGuid();
        public RenderWindowId WindowId { get; } = new(Guid.NewGuid());
        public IRenderBackend Backend { get; } = backend;
        public bool IsDisposed { get; private set; }
        public event EventHandler? Disposed;
        public void Dispose()
        {
            IsDisposed = true;
            Backend.Dispose();
            Disposed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class ManualCompletionBackend(RenderSurface surface) : IRenderBackend
    {
        private long sequence;
        public List<Camera> SubmittedCameras { get; } = [];
        public Camera? CapturedCamera { get; private set; }
        public RenderBackendCapabilities Capabilities { get; } = new("Test", "Test GPU", "0x1002", "1.0", 4096, 100000, true, true)
        {
            DeviceType = "IntegratedGpu",
            DeviceId = 0x15bf,
        };
        public RenderBackendStatus Status { get; } = RenderBackendStatus.Ready;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) { }
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options)
        {
            SubmittedCameras.Add(camera);
            return new RenderFrameSubmission(++sequence, RenderFrameDisposition.Accepted);
        }
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default)
        {
            CapturedCamera = SubmittedCameras.LastOrDefault();
            return Task.FromResult(Frame(request.PixelWidth, request.PixelHeight, 30));
        }
        public void Dispose() { }
        public void RaiseCompleted(long sequence, RenderFrameStatus status, RenderFrameImage? image) =>
            FrameCompleted?.Invoke(this, new RenderFrameCompletedEventArgs(sequence, surface, status, image));
    }

    private sealed class AlwaysDropBackend(RenderFrameDisposition disposition) : IRenderBackend
    {
        private long sequence;
        public int SubmitCount { get; private set; }
        public RenderBackendCapabilities Capabilities { get; } = new("Test", "Test GPU", "0x1002", "1.0", 4096, 100000, true, true);
        public RenderBackendStatus Status { get; private set; } = RenderBackendStatus.Ready;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted { add { } remove { } }
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) { }
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options)
        {
            SubmitCount++;
            return new RenderFrameSubmission(++sequence, disposition);
        }
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() { }
        public void RaiseReady() => StatusChanged?.Invoke(
            this,
            new RenderBackendStatusChangedEventArgs(RenderBackendStatus.Ready, "Ready", "Ready.", false));
    }

    private sealed class CountingFrameBackendFactory : IRenderBackendFactory
    {
        public CountingFrameBackend? Backend { get; private set; }
        public int SubmitCount => Backend?.SubmitCount ?? 0;
        public string BackendId => "counting";
        public RenderBackendKind Kind => RenderBackendKind.Vulkan;
        public int Priority => 100;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "CountingAvailable", "counting");
        public IRenderBackend Create(IRenderBackendCreateContext context) => Backend = new CountingFrameBackend();
    }

    private sealed class CountingFrameBackend : IRenderBackend
    {
        private long sequence;
        private RenderSurface surface = new(1, 1, 1, RenderSurfacePlatform.Headless, true);
        public int SubmitCount { get; private set; }
        public RenderBackendCapabilities Capabilities { get; } = new("Vulkan", "Fake GPU", "0x1002", "1.0", 4096, 100000, true, true)
        {
            DeviceType = "IntegratedGpu",
            DeviceId = 0x15bf,
        };
        public RenderBackendStatus Status { get; private set; } = RenderBackendStatus.Uninitialized;
        public RenderStatistics Statistics { get; private set; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface)
        {
            this.surface = surface;
            Status = RenderBackendStatus.Ready;
        }
        public void Resize(RenderSurface surface) => this.surface = surface;
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options)
        {
            SubmitCount++;
            var next = ++sequence;
            Statistics = new RenderStatistics(1, 12, 0, 192, 1.0)
            {
                FrameWidth = surface.PixelWidth,
                FrameHeight = surface.PixelHeight,
                SceneMilliseconds = 0.01,
                CommandRecordingMilliseconds = 0.05,
                SubmitWaitMilliseconds = 0.4,
                ReadbackMilliseconds = 0.5,
            };
            Dispatcher.UIThread.Post(() => FrameCompleted?.Invoke(
                this,
                new RenderFrameCompletedEventArgs(next, surface, RenderFrameStatus.Presented, Frame(4, 4, 10))));
            return new RenderFrameSubmission(next, RenderFrameDisposition.Accepted);
        }
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() { }
    }
}
