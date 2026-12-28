// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

using System.Numerics;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Native Vulkan render backend over the shared per-window device pool. Vulkan calls are serialized on the
/// pool render thread; live submissions are latest-wins through <see cref="LatestWinsFrameScheduler"/>.
/// </summary>
internal sealed class VulkanRenderBackend : IRenderBackend, IRenderBackendRecovery
{
    private readonly IBackendStateHost? stateHost;
    private readonly LatestWinsFrameScheduler scheduler;
    private readonly object sync = new();
    private VulkanDevicePool pool;
    private VulkanOffscreenRenderer? renderer;
    private RenderBackendStatus status = RenderBackendStatus.Uninitialized;
    private RenderStatistics statistics = new(0, 0, 0, 0, 0);
    private RenderScene latestScene = EmptyScene();
    private Camera latestCamera = Camera.Default;
    private RenderBackendCapabilities capabilities;
    private RenderSurface? currentSurface;
    private readonly long budgetBytes;
    private bool initialized;
    private bool disposed;
    private EventHandler<RenderFrameCompletedEventArgs>? frameCompleted;
    private EventHandler<RenderBackendStatusChangedEventArgs>? statusChanged;
    private EventHandler<RenderBackendLostEventArgs>? contextLost;

    public VulkanRenderBackend(IRenderBackendCreateContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        stateHost = context as IBackendStateHost;
        budgetBytes = context.BudgetBytes;
        pool = AcquirePool();
        capabilities = BuildCapabilities(pool);
        scheduler = new LatestWinsFrameScheduler(QueueRender, EmitCompletion);
    }

    public VulkanDeviceDescriptor DevicePoolDescriptor => CurrentPool.Describe();

    public RenderBackendCapabilities Capabilities
    {
        get
        {
            lock (sync)
            {
                return capabilities;
            }
        }
    }

    public RenderBackendStatus Status
    {
        get
        {
            lock (sync)
            {
                return status;
            }
        }
    }

    public RenderStatistics Statistics
    {
        get
        {
            lock (sync)
            {
                return statistics;
            }
        }
    }

    public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted
    {
        add { lock (sync) { frameCompleted += value; } }
        remove { lock (sync) { frameCompleted -= value; } }
    }

    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged
    {
        add { lock (sync) { statusChanged += value; } }
        remove { lock (sync) { statusChanged -= value; } }
    }

    public event EventHandler<RenderBackendLostEventArgs>? ContextLost
    {
        add { lock (sync) { contextLost += value; } }
        remove { lock (sync) { contextLost -= value; } }
    }

    internal VulkanDevicePool PoolForTests => CurrentPool;

    /// <summary>Gets or sets a test-only renderer factory used to exercise renderer-creation failures.</summary>
    internal Func<VulkanDevicePool, VulkanOffscreenRenderer>? RendererFactoryForTests { get; set; }

    internal void SimulateDeviceLossForTests(string reason = "Simulated Vulkan device loss.") =>
        HandleRenderFailure(new VulkanDeviceLostException(reason));

    internal bool HasRendererForTests
    {
        get
        {
            lock (sync)
            {
                return renderer is not null;
            }
        }
    }

    private VulkanDevicePool CurrentPool
    {
        get
        {
            lock (sync)
            {
                return pool;
            }
        }
    }

    public void Initialize(RenderSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ValidateSurface(surface);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            currentSurface = surface;
        }

        scheduler.Resize(surface);
        VulkanOffscreenRenderer? created = null;
        var activePool = CurrentPool;
        try
        {
            created = activePool.RunOnRenderThread(() => CreateRenderer(activePool));
            var disposeCreated = false;
            lock (sync)
            {
                if (disposed)
                {
                    disposeCreated = true;
                }
                else if (!ReferenceEquals(pool, activePool))
                {
                    disposeCreated = true;
                }
                else
                {
                    renderer = created;
                    initialized = true;
                    status = RenderBackendStatus.Ready;
                }
            }

            if (disposeCreated)
            {
                try
                {
                    activePool.RunOnRenderThread(created!.Dispose);
                }
                catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException)
                {
                    // The pool was disposed concurrently; native cleanup is handled by the pool teardown.
                }

                ObjectDisposedException.ThrowIf(IsDisposed(), this);
                throw new InvalidOperationException("The Vulkan device was replaced while initializing the renderer.");
            }

            RaiseStatus(new RenderBackendStatusChangedEventArgs(
                RenderBackendStatus.Ready,
                "Vulkan",
                $"Vulkan renderer ready on {activePool.DeviceName}.",
                false));
        }
        catch (ObjectDisposedException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            lock (sync)
            {
                if (!disposed)
                {
                    status = RenderBackendStatus.Failed;
                }
            }

            RaiseStatus(new RenderBackendStatusChangedEventArgs(
                RenderBackendStatus.Failed,
                "VulkanInitFailed",
                exception.Message,
                false));
            throw;
        }
    }

    public void Resize(RenderSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ValidateSurface(surface);
        if (IsDisposed())
        {
            return;
        }

        var releaseRenderer = false;
        lock (sync)
        {
            if (!disposed)
            {
                currentSurface = surface;
                releaseRenderer = !surface.IsVisible && renderer is not null;
            }
        }

        if (releaseRenderer)
        {
            var activePool = CurrentPool;
            activePool.Post(ReleaseRendererResources);
        }

        scheduler.Resize(surface);
    }

    public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(options);
        lock (sync)
        {
            latestScene = scene;
            latestCamera = camera;
        }

        return scheduler.Submit(scene, camera, options);
    }

    public Task<RenderFrameImage> CaptureAsync(
        RenderCaptureRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(IsDisposed(), this);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.PixelWidth <= 0 || request.PixelHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Capture dimensions must be positive.");
        }

        if (request.PixelWidth > 8192 || request.PixelHeight > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Capture dimensions exceed the 8192 pixel limit.");
        }

        RenderScene scene;
        Camera camera;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            scene = latestScene;
            camera = latestCamera;
        }

        var completion = new TaskCompletionSource<RenderFrameImage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(
            static state => ((TaskCompletionSource<RenderFrameImage>)state!).TrySetCanceled(),
            completion);
        PostOnCurrentPool(scheduledPool =>
        {
            if (completion.Task.IsCompleted)
            {
                return;
            }

            if (IsDisposed())
            {
                completion.TrySetException(new ObjectDisposedException(nameof(VulkanRenderBackend)));
                return;
            }

            if (!ReferenceEquals(scheduledPool, CurrentPool))
            {
                PostOnCurrentPool(Retry);
                return;
            }

            try
            {
                var currentRenderer = EnsureRenderer(scheduledPool);
                if (currentRenderer is null)
                {
                    completion.TrySetException(new InvalidOperationException("The Vulkan backend is not initialized."));
                    return;
                }

                completion.TrySetResult(currentRenderer.Capture(scene, camera, request));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                HandleRenderFailure(exception);
                completion.TrySetException(exception);
            }

            void Retry(VulkanDevicePool _) => PostOnCurrentPool(RetryAction);
            void RetryAction(VulkanDevicePool retryPool)
            {
                if (completion.Task.IsCompleted)
                {
                    return;
                }

                if (IsDisposed())
                {
                    completion.TrySetException(new ObjectDisposedException(nameof(VulkanRenderBackend)));
                    return;
                }

                if (!ReferenceEquals(retryPool, CurrentPool))
                {
                    PostOnCurrentPool(RetryAction);
                    return;
                }

                try
                {
                    var retryRenderer = EnsureRenderer(retryPool);
                    if (retryRenderer is null)
                    {
                        completion.TrySetException(new InvalidOperationException("The Vulkan backend is not initialized."));
                        return;
                    }

                    completion.TrySetResult(retryRenderer.Capture(scene, camera, request));
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    HandleRenderFailure(exception);
                    completion.TrySetException(exception);
                }
            }
        }, () => completion.TrySetException(new ObjectDisposedException(nameof(VulkanRenderBackend))));

        return completion.Task;
    }

    public void Dispose()
    {
        VulkanOffscreenRenderer? toDispose;
        VulkanDevicePool activePool;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            initialized = false;
            toDispose = renderer;
            renderer = null;
            activePool = pool;
        }

        try
        {
            scheduler.Dispose();
            if (toDispose is not null)
            {
                try
                {
                    activePool.RunOnRenderThread(toDispose.Dispose);
                }
                catch (ObjectDisposedException)
                {
                }
                catch (InvalidOperationException)
                {
                }
            }
        }
        finally
        {
            try
            {
                activePool.ReleaseLease();
            }
            finally
            {
                lock (sync)
                {
                    frameCompleted = null;
                    statusChanged = null;
                    contextLost = null;
                }
            }
        }
    }

    /// <inheritdoc />
    public void PrepareForDeviceRecreation()
    {
        VulkanOffscreenRenderer? toDispose;
        VulkanDevicePool activePool;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            toDispose = renderer;
            renderer = null;
            activePool = pool;
        }

        if (toDispose is not null)
        {
            activePool.RunOnRenderThread(toDispose.Dispose);
        }
    }

    /// <inheritdoc />
    public void RecreateAfterDeviceLoss()
    {
        VulkanDevicePool newPool;
        VulkanOffscreenRenderer created;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }
        }

        newPool = AcquirePool();
        try
        {
            created = newPool.RunOnRenderThread(() => CreateRenderer(newPool));
        }
        catch
        {
            newPool.ReleaseLease();
            throw;
        }

        var disposeCreated = false;
        lock (sync)
        {
            if (disposed)
            {
                disposeCreated = true;
            }
            else
            {
                pool = newPool;
                renderer = created;
                capabilities = BuildCapabilities(newPool);
                status = RenderBackendStatus.Ready;
            }
        }

        if (disposeCreated)
        {
            try
            {
                newPool.RunOnRenderThread(created.Dispose);
            }
            catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException)
            {
            }

            newPool.ReleaseLease();
            return;
        }

        RaiseStatus(new RenderBackendStatusChangedEventArgs(
            RenderBackendStatus.Ready,
            "DeviceRecreated",
            $"Vulkan renderer recreated on {newPool.DeviceName}.",
            false));
    }

    /// <inheritdoc />
    public void MarkDeviceLossUnrecoverable(string reason)
    {
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            status = RenderBackendStatus.Lost;
        }

        RaiseStatus(new RenderBackendStatusChangedEventArgs(
            RenderBackendStatus.Lost,
            "VulkanDeviceLossFallback",
            reason,
            true));
    }

    private VulkanDevicePool AcquirePool()
    {
        var created = stateHost is not null
            ? stateHost.GetOrCreateState("vulkan.device-pool", VulkanDevicePool.Create)
            : VulkanDevicePool.Create();
        created.AcquireLease();
        return created;
    }

    private static RenderBackendCapabilities BuildCapabilities(VulkanDevicePool activePool) =>
        new(
            "Vulkan",
            activePool.DeviceName,
            activePool.Vendor,
            activePool.Version,
            checked((int)Math.Min(int.MaxValue, activePool.MaxTextureSize)),
            100_000,
            true,
            true)
        {
            SupportsMsaa = false,
            SupportsFxaa = false,
            SupportsSsao = false,
        };

    private void PostOnCurrentPool(Action<VulkanDevicePool> action, Action? onDisposed = null)
    {
        var scheduledPool = CurrentPool;
        var wrapped = new Action(() =>
        {
            if (IsDisposed())
            {
                onDisposed?.Invoke();
                return;
            }

            action(scheduledPool);
        });
        if (!scheduledPool.Post(wrapped))
        {
            if (IsDisposed())
            {
                onDisposed?.Invoke();
            }
            else
            {
                onDisposed?.Invoke();
            }
        }
    }

    private void ReleaseRendererResources()
    {
        VulkanOffscreenRenderer? toDispose;
        lock (sync)
        {
            toDispose = renderer;
            renderer = null;
        }

        if (toDispose is not null)
        {
            try
            {
                toDispose.Dispose();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private VulkanOffscreenRenderer CreateRenderer(VulkanDevicePool activePool) =>
        RendererFactoryForTests is { } factory
            ? factory(activePool)
            : new VulkanOffscreenRenderer(activePool, budgetBytes);

    private VulkanOffscreenRenderer? EnsureRenderer(VulkanDevicePool activePool)
    {
        VulkanOffscreenRenderer? existing;
        lock (sync)
        {
            if (disposed)
            {
                return null;
            }

            existing = renderer;
            if (existing is not null)
            {
                return existing;
            }

            if (!initialized)
            {
                return null;
            }
        }

        var created = CreateRenderer(activePool);
        lock (sync)
        {
            if (disposed)
            {
                created.Dispose();
                return null;
            }

            if (renderer is not null)
            {
                created.Dispose();
                return renderer;
            }

            renderer = created;
            return created;
        }
    }

    private void QueueRender(FrameWorkItem work)
    {
        PostOnCurrentPool(
            scheduledPool =>
            {
                if (!ReferenceEquals(scheduledPool, CurrentPool))
                {
                    QueueRender(work);
                    return;
                }

                RenderFrame(work);
            },
            () => scheduler.CompleteRender(work, null, "The renderer is disposed.", cancelled: true));
    }

    private void RenderFrame(FrameWorkItem work)
    {
        VulkanOffscreenRenderer? currentRenderer;
        VulkanDevicePool activePool;
        lock (sync)
        {
            if (disposed)
            {
                scheduler.CompleteRender(work, null, "The renderer is disposed.", cancelled: true);
                return;
            }

            currentRenderer = renderer;
            activePool = pool;
        }

        try
        {
            if (currentRenderer is null)
            {
                currentRenderer = EnsureRenderer(activePool);
            }

            if (currentRenderer is null)
            {
                scheduler.CompleteRender(work, null, "The Vulkan backend is not initialized.");
                return;
            }

            if (!ReferenceEquals(Thread.CurrentThread, activePool.RenderThread))
            {
                QueueRender(work);
                return;
            }

            var result = currentRenderer.Render(work.Scene, work.Camera, work.Options, work.Surface);
            lock (sync)
            {
                if (!disposed)
                {
                    statistics = result.Statistics;
                }
            }

            scheduler.CompleteRender(work, result.Image, null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            HandleRenderFailure(exception);
            scheduler.CompleteRender(work, null, exception.Message);
        }
    }

    private void EmitCompletion(RenderFrameCompletedEventArgs args)
    {
        EventHandler<RenderFrameCompletedEventArgs>? handler;
        lock (sync)
        {
            if (disposed && args.Status != RenderFrameStatus.Cancelled)
            {
                return;
            }

            handler = frameCompleted;
        }

        handler?.Invoke(this, args);
    }

    private void HandleRenderFailure(Exception exception)
    {
        var lost = exception is VulkanDeviceLostException;
        EventHandler<RenderBackendLostEventArgs>? lostHandler;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            status = lost ? RenderBackendStatus.Lost : RenderBackendStatus.Failed;
            lostHandler = contextLost;
        }

        if (lost)
        {
            // The per-window session decides whether to recreate the shared device or signal fallback.
            lostHandler?.Invoke(this, new RenderBackendLostEventArgs("VulkanDeviceLost", exception));
            return;
        }

        var budgetFailure = exception is RenderBackendBudgetExceededException;
        RaiseStatus(new RenderBackendStatusChangedEventArgs(
            RenderBackendStatus.Failed,
            budgetFailure ? "VulkanBudgetExceeded" : "VulkanRenderFailed",
            exception.Message,
            false));
    }

    private void RaiseStatus(RenderBackendStatusChangedEventArgs args)
    {
        EventHandler<RenderBackendStatusChangedEventArgs>? handler;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            handler = statusChanged;
        }

        handler?.Invoke(this, args);
    }

    private bool IsDisposed()
    {
        lock (sync)
        {
            return disposed;
        }
    }

    private static RenderScene EmptyScene() => new()
    {
        Nodes = [],
        Box = new RenderBox(Vector3.Zero, Vector3.One, false, Matrix4x4.Identity),
        Lighting = Lighting.Default,
    };

    private static void ValidateSurface(RenderSurface surface)
    {
        if (surface.PixelWidth <= 0 || surface.PixelHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(surface), "Render surface dimensions must be positive.");
        }
    }
}
