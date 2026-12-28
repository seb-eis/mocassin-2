// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Cameras;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Per-window session/lease sharing, pool disposal, re-show, and disposed-safety.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class RenderWindowSessionTests
{
    private static readonly RenderWindowId windowId = new(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f"));
    private static readonly RenderSurface surface = new(64, 48, 1, RenderSurfacePlatform.Headless, true);

    [Fact]
    public void TwoHostsInOneWindowShareOneSessionLeasePoolAndDevice()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        Assert.Same(session, service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless)));
        var factory = new TestBackendFactory();
        var first = session.AcquireLease(factory, surface, 1024);
        var second = session.AcquireLease(factory, surface, 2048);
        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        var firstBackend = Assert.IsType<TestBackend>(first.Lease!.Backend);
        var secondBackend = Assert.IsType<TestBackend>(second.Lease!.Backend);
        Assert.Same(firstBackend.Pool, secondBackend.Pool);
        Assert.Equal(2, session.ActiveLeaseCount);
        Assert.Equal(3072, session.EstimatedGpuBytes);
        Assert.Equal(1, service.SessionCount);
        first.Lease.Dispose();
        second.Lease.Dispose();
        Assert.Equal(0, session.ActiveLeaseCount);
    }

    [Fact]
    public void DisposingOneLeaseKeepsOtherHostAndPoolAlive()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var factory = new TestBackendFactory();
        var first = session.AcquireLease(factory, surface, 1024).Lease!;
        var second = session.AcquireLease(factory, surface, 1024).Lease!;
        var pool = factory.Pool!;
        first.Dispose();
        Assert.True(first.IsDisposed);
        Assert.False(second.IsDisposed);
        Assert.False(pool.IsDisposed);
        Assert.Equal(1, session.ActiveLeaseCount);
        Assert.Equal(1, ((TestBackend)first.Backend).DisposedCount);
        second.Dispose();
        Assert.True(pool.IsDisposed);
    }

    [Fact]
    public void HiddenReleaseReleasesGpuResourcesAndLease()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var factory = new TestBackendFactory();
        var lease = session.AcquireLease(factory, surface, 1024).Lease!;
        var pool = factory.Pool!;
        lease.Dispose();
        Assert.Equal(0, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);
        Assert.True(pool.IsDisposed);
    }

    [Fact]
    public void LastLeaseDisposalDestroysPoolDeviceAndReshowAcquiresFreshLease()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var factory = new TestBackendFactory();
        var first = session.AcquireLease(factory, surface, 1024);
        var firstPool = factory.Pool!;
        first.Lease!.Dispose();
        Assert.True(firstPool.IsDisposed);
        var reshow = session.AcquireLease(factory, surface, 1024);
        Assert.True(reshow.IsSuccess);
        Assert.NotSame(firstPool, factory.Pool);
        Assert.False(factory.Pool!.IsDisposed);
        Assert.NotEqual(first.Lease.LeaseId, reshow.Lease!.LeaseId);
        reshow.Lease.Dispose();
    }

    [Fact]
    public void SessionDestroyDisposesAllLeasesAndDisposedSafety()
    {
        var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var factory = new TestBackendFactory();
        var lease = session.AcquireLease(factory, surface, 1024).Lease!;
        service.Destroy(windowId);
        Assert.True(lease.IsDisposed);
        Assert.False(session.AcquireLease(factory, surface, 1024).IsSuccess);
        service.Dispose();
        service.Dispose();
        Assert.Throws<ObjectDisposedException>(() => service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless)));
        var disposedResult = session.AcquireLease(factory, surface, 1024);
        Assert.False(disposedResult.IsSuccess);
        Assert.Equal("SessionDisposed", disposedResult.ReasonCode);
        Assert.Equal(0, service.SessionCount);
    }

    [Fact]
    public void DeviceLossRecreatesOncePerSessionAndFallsBackToSoftware()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var factory = new TestBackendFactory();
        var lease = session.AcquireLease(factory, surface, 1024).Lease!;
        var firstPool = factory.Pool!;
        lease.Dispose();
        Assert.True(firstPool.IsDisposed);
        var recreated = session.AcquireLease(factory, surface, 1024).Lease!;
        Assert.NotSame(firstPool, factory.Pool);
        recreated.Dispose();
        var policy = RenderBackendPolicy.Select(new RenderBackendSelectionRequest(
            RenderSurfacePlatform.Linux,
            [
                new UnavailableFactory("vulkan", RenderBackendKind.Vulkan, 100, "DeviceLost"),
                new TestBackendFactory { BackendId = "software2d", Kind = RenderBackendKind.Software2D, Priority = -1000 },
            ],
            new RenderEnvironment(RenderSurfacePlatform.Linux)));
        Assert.Equal(RenderBackendKind.Software2D, policy.Kind);
        Assert.True(policy.IsFallback);
    }

    private sealed class TestBackendFactory : IRenderBackendFactory
    {
        public string BackendId { get; set; } = "test";
        public RenderBackendKind Kind { get; set; } = RenderBackendKind.Software2D;
        public int Priority { get; set; } = 10;
        public PoolState? Pool { get; private set; }

        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "TestAvailable", "test");

        public IRenderBackend Create(IRenderBackendCreateContext context)
        {
            var pool = context is IBackendStateHost host
                ? host.GetOrCreateState("test.pool", () =>
                {
                    Pool = new PoolState();
                    return Pool;
                })
                : new PoolState();
            Pool ??= pool;
            return new TestBackend(pool);
        }
    }

    private sealed class UnavailableFactory : IRenderBackendFactory
    {
        public UnavailableFactory(string id, RenderBackendKind kind, int priority, string reason)
        {
            BackendId = id;
            Kind = kind;
            Priority = priority;
            Reason = reason;
        }

        public string BackendId { get; }
        public RenderBackendKind Kind { get; }
        public int Priority { get; }
        private string Reason { get; }

        public RenderBackendProbe Probe(RenderEnvironment environment) => new(false, Reason, "unavailable");
        public IRenderBackend Create(IRenderBackendCreateContext context) => throw new InvalidOperationException();
    }

    private sealed class PoolState : IDisposable
    {
        public bool IsDisposed { get; private set; }
        public void Dispose() => IsDisposed = true;
    }

    private sealed class TestBackend : IRenderBackend
    {
        public TestBackend(PoolState pool) => Pool = pool;
        public PoolState Pool { get; }
        public int DisposedCount { get; private set; }
        public RenderBackendCapabilities Capabilities { get; } = new("Test", "Test", "Test", "1", 4096, 1000, true, true);
        public RenderBackendStatus Status { get; private set; } = RenderBackendStatus.Uninitialized;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted { add { } remove { } }
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) => Status = RenderBackendStatus.Ready;
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options) =>
            new(1, RenderFrameDisposition.Accepted);
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() => DisposedCount++;
    }

    [Fact]
    public void FifthLeaseInOneWindowIsRefusedAndInitializationFailureDisposesBackend()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var factory = new TestBackendFactory();
        var leases = Enumerable.Range(0, 4)
            .Select(_ => session.AcquireLease(factory, surface, 1024))
            .ToArray();
        Assert.All(leases, static lease => Assert.True(lease.IsSuccess));
        var refused = session.AcquireLease(factory, surface, 1024);
        Assert.False(refused.IsSuccess);
        Assert.Equal("LeaseLimitExceeded", refused.ReasonCode);
        foreach (var lease in leases)
        {
            lease.Lease!.Dispose();
        }

        var throwing = new ThrowingFactory();
        var failed = session.AcquireLease(throwing, surface, 1024);
        Assert.False(failed.IsSuccess);
        Assert.Equal("BackendCreateFailed", failed.ReasonCode);
        Assert.True(throwing.Backend?.IsDisposed);
    }

    private sealed class ThrowingFactory : IRenderBackendFactory
    {
        public ThrowingBackend? Backend { get; private set; }
        public string BackendId => "throwing";
        public RenderBackendKind Kind => RenderBackendKind.Software2D;
        public int Priority => 0;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "Ready", null);
        public IRenderBackend Create(IRenderBackendCreateContext context)
        {
            Backend = new ThrowingBackend();
            return Backend;
        }
    }

    private sealed class ThrowingBackend : IRenderBackend
    {
        public bool IsDisposed { get; private set; }
        public RenderBackendCapabilities Capabilities { get; } = new("Test", "Test", "Test", "1", 1024, 10, true, false);
        public RenderBackendStatus Status => RenderBackendStatus.Uninitialized;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted { add { } remove { } }
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) => throw new InvalidOperationException("init failed");
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options) =>
            new(0, RenderFrameDisposition.DroppedDisposed);
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() => IsDisposed = true;
    }
}
