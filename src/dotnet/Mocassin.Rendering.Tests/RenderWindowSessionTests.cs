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
        var factory = new RecoverableBackendFactory();
        var statuses = new List<RenderBackendStatusChangedEventArgs>();
        session.StatusChanged += (_, args) => statuses.Add(args);
        var firstLease = session.AcquireLease(factory, surface, 1024).Lease!;
        var secondLease = session.AcquireLease(factory, surface, 1024).Lease!;
        var first = Assert.IsType<RecoverableBackend>(firstLease.Backend);
        var second = Assert.IsType<RecoverableBackend>(secondLease.Backend);
        Assert.Same(first.Pool, second.Pool);
        var firstPool = first.Pool;
        Assert.Equal(1, factory.PoolCreationCount);

        first.SimulateContextLost("Simulated device lost.");
        Assert.Equal(2, factory.PoolCreationCount);
        Assert.True(firstPool.IsDisposed);
        Assert.Same(first.Pool, second.Pool);
        Assert.NotSame(firstPool, first.Pool);
        Assert.Equal(1, first.PrepareCount);
        Assert.Equal(1, first.RecreateCount);
        Assert.Equal(1, second.PrepareCount);
        Assert.Equal(1, second.RecreateCount);
        Assert.Contains(statuses, static item => item.Status == RenderBackendStatus.Ready && item.ReasonCode == "DeviceRecreated");
        Assert.All([first, second], static backend => Assert.Equal(RenderBackendStatus.Ready, backend.Status));

        // The second failure in the same session is not recreated again; the lease reports unrecoverable loss
        // and the host can release it and acquire the software fallback lease.
        second.SimulateContextLost("Simulated second device loss.");
        Assert.Equal(2, factory.PoolCreationCount);
        Assert.Equal(0, first.MarkUnrecoverableCount);
        Assert.Equal(1, second.MarkUnrecoverableCount);
        Assert.Equal(RenderBackendStatus.Lost, second.Status);
        Assert.Contains(statuses, static item => item.Status == RenderBackendStatus.Lost && item.IsFallback);
        firstLease.Dispose();
        secondLease.Dispose();
        Assert.Equal(0, session.ActiveLeaseCount);

        var softwareFactory = new SoftwareFactory();
        var fallback = session.AcquireLease(softwareFactory, surface, 1024);
        Assert.True(fallback.IsSuccess);
        Assert.Equal("Software2D", fallback.Lease!.Backend.Capabilities.ApiName);
        fallback.Lease.Dispose();
    }

    [Fact]
    public void DeviceRecoveryFailureMarksAllLeasesUnrecoverableWithoutLooping()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var factory = new RecoverableBackendFactory { FailRecreate = true };
        var lease = session.AcquireLease(factory, surface, 1024).Lease!;
        var backend = Assert.IsType<RecoverableBackend>(lease.Backend);
        var pool = backend.Pool;
        backend.SimulateContextLost("Simulated device lost.");
        Assert.True(pool.IsDisposed);
        Assert.Equal(1, factory.PoolCreationCount);
        Assert.Equal(1, backend.MarkUnrecoverableCount);
        Assert.Equal(RenderBackendStatus.Lost, backend.Status);
        lease.Dispose();
        Assert.Equal(0, session.ActiveLeaseCount);
    }

    private sealed class TestBackendFactory : IRenderBackendFactory
    {
        public string BackendId { get; set; } = "test";
        public RenderBackendKind Kind { get; set; } = RenderBackendKind.Vulkan;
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
        private readonly Exception? disposeException;

        public TestBackend(PoolState pool, Exception? disposeException = null)
        {
            Pool = pool;
            this.disposeException = disposeException;
        }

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
        public void Dispose()
        {
            DisposedCount++;
            if (disposeException is not null)
            {
                throw disposeException;
            }
        }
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

    [Fact]
    public void SoftwareLeasesBypassGpuLeaseCapAndPoolBudgetWithoutGpuAccounting()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var gpuFactory = new TestBackendFactory();
        var softwareFactory = new SoftwareFactory();
        const int gpuBudget = 200 * 1024 * 1024;
        const int softwareBudget = 500 * 1024 * 1024;
        var gpuLeases = Enumerable.Range(0, 4)
            .Select(_ => session.AcquireLease(gpuFactory, surface, gpuBudget))
            .ToArray();
        Assert.All(gpuLeases, static lease => Assert.True(lease.IsSuccess));
        Assert.Equal(4 * (long)gpuBudget, session.EstimatedGpuBytes);
        var fifthGpu = session.AcquireLease(gpuFactory, surface, 1024);
        Assert.False(fifthGpu.IsSuccess);
        Assert.Equal("LeaseLimitExceeded", fifthGpu.ReasonCode);

        var software = session.AcquireLease(softwareFactory, surface, softwareBudget);
        Assert.True(software.IsSuccess);
        Assert.Equal(5, session.ActiveLeaseCount);
        Assert.Equal(4 * (long)gpuBudget, session.EstimatedGpuBytes);

        software.Lease!.Dispose();
        Assert.Equal(4, session.ActiveLeaseCount);
        Assert.Equal(4 * (long)gpuBudget, session.EstimatedGpuBytes);
        foreach (var lease in gpuLeases)
        {
            lease.Lease!.Dispose();
        }

        Assert.Equal(0, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);
    }

    [Fact]
    public void FiveOrMoreSoftwareOnlyLeasesAreAdmittedAndReleasedIndependently()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var softwareFactory = new SoftwareFactory();
        const int budget = 500 * 1024 * 1024;
        var leases = Enumerable.Range(0, 6)
            .Select(_ => session.AcquireLease(softwareFactory, surface, budget))
            .ToArray();
        Assert.All(leases, static lease => Assert.True(lease.IsSuccess));
        Assert.Equal(6, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);
        leases[0].Lease!.Dispose();
        Assert.Equal(5, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);
        foreach (var lease in leases.Skip(1))
        {
            lease.Lease!.Dispose();
        }

        Assert.Equal(0, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);
    }

    [Fact]
    public void ReleasingLastGpuLeaseDisposesSharedStateWhileSoftwareLeaseRemainsUsable()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var gpuFactory = new TestBackendFactory();
        var softwareFactory = new SoftwareFactory();
        var gpuLease = session.AcquireLease(gpuFactory, surface, 1024).Lease!;
        var softwareResult = session.AcquireLease(softwareFactory, surface, 500 * 1024 * 1024);
        Assert.True(softwareResult.IsSuccess);
        var softwareLease = softwareResult.Lease!;
        var softwareBackend = Assert.IsType<SoftwareBackend>(softwareLease.Backend);
        var pool = gpuFactory.Pool;
        Assert.NotNull(pool);
        Assert.False(pool!.IsDisposed);
        Assert.Equal(1024, session.EstimatedGpuBytes);

        gpuLease.Dispose();
        Assert.True(pool.IsDisposed);
        Assert.Equal(1, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);
        Assert.False(softwareLease.IsDisposed);
        Assert.False(softwareBackend.IsDisposed);
        Assert.Equal(RenderBackendStatus.Ready, softwareBackend.Status);
        var scene = new RenderScene
        {
            Nodes = [],
            Box = new Mocassin.Rendering.Scenes.RenderBox(
                System.Numerics.Vector3.Zero,
                System.Numerics.Vector3.One,
                false,
                System.Numerics.Matrix4x4.Identity),
            Lighting = Mocassin.Rendering.Scenes.Lighting.Default,
        };
        var submission = softwareBackend.SubmitFrame(
            scene,
            Camera.Default,
            new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.Accepted, submission.Disposition);

        var nextGpu = session.AcquireLease(gpuFactory, surface, 1024);
        Assert.True(nextGpu.IsSuccess);
        Assert.NotSame(pool, gpuFactory.Pool);
        Assert.False(gpuFactory.Pool!.IsDisposed);
        nextGpu.Lease!.Dispose();
        Assert.True(gpuFactory.Pool.IsDisposed);
        Assert.Equal(1, session.ActiveLeaseCount);
        Assert.False(softwareBackend.IsDisposed);

        softwareLease.Dispose();
        Assert.True(softwareBackend.IsDisposed);
        Assert.Equal(0, session.ActiveLeaseCount);
        session.Dispose();
        session.Dispose();
    }

    [Fact]
    public void DisposedBeforeAddBackendDisposeFailureStillReleasesSharedState()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        PoolState? pool = null;
        var factory = new DelegateGpuFactory(context =>
        {
            var host = Assert.IsAssignableFrom<IBackendStateHost>(context);
            session.Dispose();
            host.GetOrCreateState("disposed-add.pool", () => pool = new PoolState());
            return new TestBackend(pool!, new InvalidOperationException("Simulated dispose failure."));
        });

        var result = session.AcquireLease(factory, surface, 1024);

        Assert.False(result.IsSuccess);
        Assert.Equal("SessionDisposed", result.ReasonCode);
        Assert.NotNull(pool);
        Assert.True(pool!.IsDisposed);
        Assert.Equal(0, session.ActiveLeaseCount);
        session.Dispose();
    }

    [Fact]
    public void OutOfMemoryDuringGpuCreationReleasesPendingReservationAndSharedState()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        PoolState? pool = null;
        Exception excludedException = (Exception)Activator.CreateInstance(
            typeof(OutOfMemoryException),
            "Simulated out of memory.")!;
        var factory = new DelegateGpuFactory(context =>
        {
            var host = Assert.IsAssignableFrom<IBackendStateHost>(context);
            host.GetOrCreateState("oom-create.pool", () => pool = new PoolState());
            throw excludedException;
        });

        Assert.Throws<OutOfMemoryException>(() => session.AcquireLease(factory, surface, 1024));
        Assert.NotNull(pool);
        Assert.True(pool!.IsDisposed);
        Assert.Equal(0, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);

        var followUpFactory = new TestBackendFactory();
        var followUp = session.AcquireLease(followUpFactory, surface, 1024);
        Assert.True(followUp.IsSuccess);
        var followUpPool = followUpFactory.Pool;
        Assert.NotNull(followUpPool);
        Assert.False(followUpPool!.IsDisposed);
        followUp.Lease!.Dispose();
        Assert.True(followUpPool.IsDisposed);
    }

    [Fact]
    public void CreationFailureAfterSharedStateCreationReleasesPendingReservationAndSharedState()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        PoolState? pool = null;
        var factory = new DelegateGpuFactory(context =>
        {
            var host = Assert.IsAssignableFrom<IBackendStateHost>(context);
            host.GetOrCreateState("failed-create.pool", () => pool = new PoolState());
            throw new InvalidOperationException("Simulated create failure.");
        });

        var result = session.AcquireLease(factory, surface, 1024);

        Assert.False(result.IsSuccess);
        Assert.Equal("BackendCreateFailed", result.ReasonCode);
        Assert.NotNull(pool);
        Assert.True(pool!.IsDisposed);
        Assert.Equal(0, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);
    }

    [Fact]
    public async Task InFlightGpuAcquisitionKeepsSharedStateAliveUntilItRegisters()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var factory = new BlockingGpuFactory();
        var first = session.AcquireLease(factory, surface, 1024).Lease!;
        var pool = factory.Pool;
        Assert.NotNull(pool);
        Assert.False(pool!.IsDisposed);
        using var entered = new ManualResetEventSlim(false);
        using var proceed = new ManualResetEventSlim(false);
        factory.Entered = entered;
        factory.Proceed = proceed;
        var inFlight = Task.Run(() => session.AcquireLease(factory, surface, 1024));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)), "The in-flight GPU acquisition did not start.");
            first.Dispose();
            Assert.False(pool.IsDisposed);
            proceed.Set();
            var second = await inFlight;
            Assert.True(second.IsSuccess);
            Assert.False(pool.IsDisposed);
            second.Lease!.Dispose();
            Assert.True(pool.IsDisposed);
        }
        finally
        {
            proceed.Set();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            _ = await Task.WhenAny(inFlight, Task.Delay(Timeout.InfiniteTimeSpan, timeout.Token));
            _ = inFlight.Exception;
        }

        Assert.Equal(0, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);
    }

    private sealed class DelegateGpuFactory : IRenderBackendFactory
    {
        private readonly Func<IRenderBackendCreateContext, IRenderBackend> create;

        public DelegateGpuFactory(Func<IRenderBackendCreateContext, IRenderBackend> create) => this.create = create;
        public string BackendId => "delegate-gpu";
        public RenderBackendKind Kind => RenderBackendKind.Vulkan;
        public int Priority => 50;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "Ready", null);
        public IRenderBackend Create(IRenderBackendCreateContext context) => create(context);
    }

    private sealed class BlockingGpuFactory : IRenderBackendFactory
    {
        public ManualResetEventSlim? Entered { get; set; }
        public ManualResetEventSlim? Proceed { get; set; }
        public PoolState? Pool { get; private set; }
        public string BackendId => "blocking-gpu";
        public RenderBackendKind Kind => RenderBackendKind.Vulkan;
        public int Priority => 50;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "Ready", null);
        public IRenderBackend Create(IRenderBackendCreateContext context)
        {
            var host = (IBackendStateHost)context;
            var pool = host.GetOrCreateState("blocking.pool", () =>
            {
                Pool = new PoolState();
                return Pool;
            });
            Pool ??= pool;
            Entered?.Set();
            Proceed?.Wait(TimeSpan.FromSeconds(10));
            return new TestBackend(pool);
        }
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

    private sealed class PoolCounter
    {
        public int Count { get; private set; }
        public PoolState Create()
        {
            Count++;
            return new PoolState();
        }
    }

    private sealed class RecoverableBackendFactory : IRenderBackendFactory
    {
        public bool FailRecreate { get; init; }
        private readonly PoolCounter counter = new();
        public int PoolCreationCount => counter.Count;
        public string BackendId => "recoverable";
        public RenderBackendKind Kind => RenderBackendKind.Vulkan;
        public int Priority => 100;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "Ready", null);
        public IRenderBackend Create(IRenderBackendCreateContext context)
        {
            var host = Assert.IsAssignableFrom<IBackendStateHost>(context);
            var pool = host.GetOrCreateState("recoverable.pool", counter.Create);
            return new RecoverableBackend(host, counter, pool, FailRecreate);
        }
    }

    private sealed class RecoverableBackend : IRenderBackend, IRenderBackendRecovery
    {
        private readonly IBackendStateHost host;
        private readonly PoolCounter counter;
        public RecoverableBackend(IBackendStateHost host, PoolCounter counter, PoolState pool, bool failRecreate)
        {
            this.host = host;
            this.counter = counter;
            Pool = pool;
            FailRecreate = failRecreate;
        }

        public bool FailRecreate { get; }
        public PoolState Pool { get; private set; }
        public int PrepareCount { get; private set; }
        public int RecreateCount { get; private set; }
        public int MarkUnrecoverableCount { get; private set; }
        public string? LastUnrecoverableReason { get; private set; }
        public RenderBackendCapabilities Capabilities { get; } = new("Vulkan", "Test", "Test", "1", 4096, 100000, true, true);
        public RenderBackendStatus Status { get; private set; } = RenderBackendStatus.Uninitialized;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted { add { } remove { } }
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost;
        public void Initialize(RenderSurface surface) => Status = RenderBackendStatus.Ready;
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options) => new(1, RenderFrameDisposition.Accepted);
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() { }

        public void SimulateContextLost(string reason)
        {
            Status = RenderBackendStatus.Lost;
            ContextLost?.Invoke(this, new RenderBackendLostEventArgs(reason, null));
        }

        public void PrepareForDeviceRecreation()
        {
            PrepareCount++;
        }

        public void RecreateAfterDeviceLoss()
        {
            RecreateCount++;
            if (FailRecreate)
            {
                throw new InvalidOperationException("Simulated recreation failure.");
            }

            Pool = host.GetOrCreateState("recoverable.pool", counter.Create);
            Status = RenderBackendStatus.Ready;
            StatusChanged?.Invoke(this, new RenderBackendStatusChangedEventArgs(
                RenderBackendStatus.Ready,
                "DeviceRecreated",
                "Recreated",
                false));
        }

        public void MarkDeviceLossUnrecoverable(string reason)
        {
            MarkUnrecoverableCount++;
            LastUnrecoverableReason = reason;
            Status = RenderBackendStatus.Lost;
            StatusChanged?.Invoke(this, new RenderBackendStatusChangedEventArgs(
                RenderBackendStatus.Lost,
                "DeviceLossFallback",
                reason,
                true));
        }
    }

    private sealed class SoftwareFactory : IRenderBackendFactory
    {
        public string BackendId => "software2d";
        public RenderBackendKind Kind => RenderBackendKind.Software2D;
        public int Priority => -1000;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "Ready", null);
        public IRenderBackend Create(IRenderBackendCreateContext context) => new SoftwareBackend();
    }

    private sealed class SoftwareBackend : IRenderBackend
    {
        public bool IsDisposed { get; private set; }
        public RenderBackendCapabilities Capabilities { get; } = new("Software2D", "Test", "Test", "1", 4096, 1000, true, true);
        public RenderBackendStatus Status => IsDisposed ? RenderBackendStatus.Failed : RenderBackendStatus.Ready;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted { add { } remove { } }
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) { }
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options) => new(0, RenderFrameDisposition.Accepted);
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() => IsDisposed = true;
    }

    [Fact]
    public void ConcurrentLeaseAcquireReleaseKeepsAccountingConsistent()
    {
        using var service = new RenderWindowSessionService();
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, RenderSurfacePlatform.Headless));
        var factory = new TestBackendFactory();
        Parallel.For(0, 100, _ =>
        {
            var result = session.AcquireLease(factory, surface, 1024);
            if (result.IsSuccess)
            {
                result.Lease!.Dispose();
            }
        });
        Assert.Equal(0, session.ActiveLeaseCount);
        Assert.Equal(0, session.EstimatedGpuBytes);
        Assert.True(factory.Pool is null || factory.Pool.IsDisposed);
    }
}
