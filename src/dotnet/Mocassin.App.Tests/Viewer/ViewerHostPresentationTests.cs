// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.Views.Platform;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;
using RenderScene = Mocassin.Rendering.Scenes.Scene;
using Mocassin.App.Views.Viewer;
using Mocassin.Rendering.Backend.Frames;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Headless host presentation: latest frame, stale drop, resize/hidden lease release, and disposed safety.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerHostPresentationTests
{
    [Fact]
    public Task HostPresentsLatestFrameThroughWriteableBitmapAndDropsStale() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var host = new AvaloniaRenderHost();
                var image = Frame(2, 2, 10);
                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(
                    2,
                    new Mocassin.Rendering.Backend.RenderSurface(2, 2, 1, Mocassin.Rendering.Backend.RenderSurfacePlatform.Headless, true),
                    RenderFrameStatus.Presented,
                    image));
                Assert.True(host.HasFrameBitmap);
                Assert.Equal(2, host.LatestPresentedSequence);
                Assert.Equal(1, host.PresentedFrameCount);

                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(
                    1,
                    new Mocassin.Rendering.Backend.RenderSurface(2, 2, 1, Mocassin.Rendering.Backend.RenderSurfacePlatform.Headless, true),
                    RenderFrameStatus.Presented,
                    Frame(2, 2, 50)));
                Assert.Equal(1, host.PresentedFrameCount);
                Assert.Equal(2, host.LatestPresentedSequence);

                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(
                    3,
                    new Mocassin.Rendering.Backend.RenderSurface(2, 2, 1, Mocassin.Rendering.Backend.RenderSurfacePlatform.Headless, true),
                    RenderFrameStatus.Presented,
                    Frame(2, 2, 90)));
                Assert.Equal(2, host.PresentedFrameCount);
                Assert.Equal(3, host.LatestPresentedSequence);
                host.Dispose();
            });

    [Fact]
    public Task ResizeAndHiddenStateDropPendingFramesAndReleaseLease() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                var control = new ViewerControl { Width = 320, Height = 240, DataContext = instance };
                var window = new Window { Width = 360, Height = 300, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.True(control.RenderHost.HasActiveLease);
                    WaitForBitmap(window, control);
                    Assert.True(control.RenderHost.HasFrameBitmap);
                    control.IsVisible = false;
                    HeadlessSession.Pump(window);
                    Assert.False(control.RenderHost.HasActiveLease);
                    control.IsVisible = true;
                    HeadlessSession.Pump(window);
                    Assert.True(control.RenderHost.HasActiveLease);
                    WaitForBitmap(window, control);
                }
                finally
                {
                    window.Close();
                    instance.Dispose();
                }
            });

    [Fact]
    public Task DisposedInstanceIgnoresLateFrameCallbacksAndDisposesLeaseSafely() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                var control = new ViewerControl { Width = 280, Height = 220, DataContext = instance };
                var window = new Window { Width = 300, Height = 240, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.True(control.RenderHost.HasActiveLease);
                    WaitForBitmap(window, control);
                    window.Content = null;
                    instance.Dispose();
                    HeadlessSession.Pump(window);
                    Assert.False(control.RenderHost.HasActiveLease);
                    window.Content = control;
                    HeadlessSession.Pump(window);
                    Assert.False(control.RenderHost.HasActiveLease);
                }
                finally
                {
                    window.Close();
                }
            });

    private static void WaitForBitmap(Window window, ViewerControl control)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (!control.RenderHost.HasFrameBitmap && Environment.TickCount64 < deadline)
        {
            HeadlessSession.Pump(window);
            Thread.Sleep(10);
        }
    }


    [Fact]
    public Task AvaloniaSessionRetainsLatestSubmissionAndRetriesAfterBackpressure() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var surface = new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true);
                var backend = new BackpressureBackend();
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
                using var session = new AvaloniaRenderSession(new AcquiredRenderLease(lease, selection));
                var scene = EmptyScene();
                var camera = Camera.Default;
                session.Submit(scene, camera);
                Assert.Single(backend.Submissions);
                Assert.Equal(RenderFrameDisposition.Accepted, backend.Submissions[0].Disposition);

                session.Submit(scene, camera);
                Assert.Equal(2, backend.Submissions.Count);
                Assert.Equal(RenderFrameDisposition.DroppedBackpressure, backend.Submissions[1].Disposition);

                backend.RaiseCompleted(new RenderFrameCompletedEventArgs(
                    1,
                    surface,
                    RenderFrameStatus.Presented,
                    Frame(2, 2, 30)));
                Assert.Equal(3, backend.Submissions.Count);
                Assert.Equal(RenderFrameStatus.Presented, backend.Completed[0].Status);
                Assert.Equal(3, session.LatestSubmittedSequence);
                Assert.Equal(RenderFrameDisposition.Accepted, backend.Submissions[^1].Disposition);
            });

    [Fact]
    public Task AvaloniaSessionResubmitsLatestFrameAfterRecoveryBecomesReady() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var backend = new RecoveryStatusBackend();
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
                using var session = new AvaloniaRenderSession(new AcquiredRenderLease(lease, selection));
                session.Submit(EmptyScene(), Camera.Default);
                Assert.Single(backend.Submissions);
                backend.RaiseStatus(RenderBackendStatus.Lost, "SimulatedDeviceLost", "Lost.", true);
                backend.RaiseStatus(RenderBackendStatus.Ready, "DeviceRecreated", "Recreated.", false);
                Assert.Equal(2, backend.Submissions.Count);
                Assert.Equal(RenderFrameDisposition.Accepted, backend.Submissions[^1].Disposition);
            });

    [Fact]
    public Task HostFallbackReleasesFailedLeaseAndAcquiresSoftware() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var fakeFactory = new LostOnSubmitFactory();
                var previous = AvaloniaRenderWindowRegistry.FactoriesOverrideForTests;
                AvaloniaRenderWindowRegistry.FactoriesOverrideForTests =
                [
                    fakeFactory,
                    new Software2DRenderBackendFactory(),
                ];
                AvaloniaRenderWindowRegistry.PlatformOverrideForTests = RenderSurfacePlatform.Windows;
                try
                {
                    var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                    var control = new ViewerControl { Width = 320, Height = 240, DataContext = instance };
                    var window = new Window { Width = 340, Height = 260, Content = control };
                    window.Show();
                    try
                    {
                        var deadline = Environment.TickCount64 + 5000;
                        while (fakeFactory.Backend is null && Environment.TickCount64 < deadline)
                        {
                            HeadlessSession.Pump(window);
                            Thread.Sleep(10);
                        }

                        HeadlessSession.Pump(window);
                        deadline = Environment.TickCount64 + 5000;
                        while ((fakeFactory.Backend?.DisposedCount ?? 0) == 0 && Environment.TickCount64 < deadline)
                        {
                            HeadlessSession.Pump(window);
                            Thread.Sleep(10);
                        }

                        Assert.NotNull(fakeFactory.Backend);
                        Assert.True(fakeFactory.Backend!.DisposedCount > 0, "The failed lease must be released.");
                        Assert.True(control.RenderHost.HasActiveLease);
                        Assert.Equal(RenderBackendKind.Software2D, instance.RenderStatus.Selection?.Kind);
                        Assert.Contains("2D projection", instance.RendererMode, StringComparison.OrdinalIgnoreCase);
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
    public Task NonPresentedOrSupersededCompletionsDoNotReplaceThePresentedFrame() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var host = new AvaloniaRenderHost();
                var surface = new RenderSurface(2, 2, 1, RenderSurfacePlatform.Headless, true);
                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(1, surface, RenderFrameStatus.Presented, Frame(2, 2, 10)));
                Assert.Equal(1, host.PresentedFrameCount);
                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(2, surface, RenderFrameStatus.Superseded, null));
                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(3, surface, RenderFrameStatus.DroppedResized, null));
                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(4, surface, RenderFrameStatus.Cancelled, null));
                Assert.Equal(1, host.PresentedFrameCount);
                Assert.Equal(1, host.LatestPresentedSequence);
                host.Dispose();
            });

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

    private sealed class RecoveryStatusBackend : IRenderBackend
    {
        private int sequence;
        public List<RenderFrameSubmission> Submissions { get; } = [];
        public RenderBackendCapabilities Capabilities { get; } = new("Test", "Test", "Test", "1", 1024, 128, true, true);
        public RenderBackendStatus Status { get; private set; } = RenderBackendStatus.Ready;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted { add { } remove { } }
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) => Status = RenderBackendStatus.Ready;
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options)
        {
            var submission = new RenderFrameSubmission(++sequence, RenderFrameDisposition.Accepted);
            Submissions.Add(submission);
            return submission;
        }
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() { }
        public void RaiseStatus(RenderBackendStatus status, string reason, string message, bool fallback)
        {
            Status = status;
            StatusChanged?.Invoke(this, new RenderBackendStatusChangedEventArgs(status, reason, message, fallback));
        }
    }

    private sealed class BackpressureBackend : IRenderBackend
    {
        private int sequence;
        public List<RenderFrameSubmission> Submissions { get; } = [];
        public List<RenderFrameCompletedEventArgs> Completed { get; } = [];
        public RenderBackendCapabilities Capabilities { get; } = new("Test", "Test", "Test", "1", 1024, 128, true, true);
        public RenderBackendStatus Status { get; private set; } = RenderBackendStatus.Ready;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) => Status = RenderBackendStatus.Ready;
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options)
        {
            var next = ++sequence;
            var disposition = next == 2 ? RenderFrameDisposition.DroppedBackpressure : RenderFrameDisposition.Accepted;
            var submission = new RenderFrameSubmission(next, disposition);
            Submissions.Add(submission);
            return submission;
        }
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() { }
        public void RaiseCompleted(RenderFrameCompletedEventArgs args)
        {
            Completed.Add(args);
            FrameCompleted?.Invoke(this, args);
        }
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

    private sealed class LostOnSubmitFactory : IRenderBackendFactory
    {
        public LostBackend? Backend { get; private set; }
        public string BackendId => "fake-vulkan";
        public RenderBackendKind Kind => RenderBackendKind.Vulkan;
        public int Priority => 100;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "FakeAvailable", "fake");
        public IRenderBackend Create(IRenderBackendCreateContext context)
        {
            Backend = new LostBackend();
            return Backend;
        }
    }

    private sealed class LostBackend : IRenderBackend
    {
        private bool lost;
        public int DisposedCount { get; private set; }
        public int SubmitCount { get; private set; }
        public RenderBackendCapabilities Capabilities { get; } = new("Vulkan", "Fake", "Fake", "1", 4096, 1000, true, true);
        public RenderBackendStatus Status { get; private set; } = RenderBackendStatus.Uninitialized;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted { add { } remove { } }
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) => Status = RenderBackendStatus.Ready;
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options)
        {
            SubmitCount++;
            if (!lost)
            {
                lost = true;
                Status = RenderBackendStatus.Lost;
                StatusChanged?.Invoke(this, new RenderBackendStatusChangedEventArgs(
                    RenderBackendStatus.Lost,
                    "SimulatedDeviceLost",
                    "Simulated loss.",
                    true));
            }

            return new RenderFrameSubmission(SubmitCount, RenderFrameDisposition.Accepted);
        }
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() => DisposedCount++;
    }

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
}
