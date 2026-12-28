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
/// Native Vulkan render backend over the shared per-window device pool. All Vulkan calls are serialized on the
/// pool render thread; live submissions return immediately and report completion through <see cref="FrameCompleted"/>.
/// </summary>
internal sealed class VulkanRenderBackend : IRenderBackend
{
    private readonly VulkanDevicePool pool;
    private readonly object sync = new();
    private VulkanOffscreenRenderer? renderer;
    private RenderSurface surface = new(1, 1, 1, RenderSurfacePlatform.Headless, false);
    private RenderBackendStatus status = RenderBackendStatus.Uninitialized;
    private RenderStatistics statistics = new(0, 0, 0, 0, 0);
    private RenderScene latestScene = EmptyScene();
    private Camera latestCamera = Camera.Default;
    private long sequence;
    private long surfaceGeneration;
    private bool initialized;
    private bool rendering;
    private bool disposed;
    private EventHandler<RenderFrameCompletedEventArgs>? frameCompleted;
    private EventHandler<RenderBackendStatusChangedEventArgs>? statusChanged;
    private EventHandler<RenderBackendLostEventArgs>? contextLost;

    public VulkanRenderBackend(IRenderBackendCreateContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context is IBackendStateHost host)
        {
            pool = host.GetOrCreateState("vulkan.device-pool", VulkanDevicePool.Create);
        }
        else
        {
            pool = VulkanDevicePool.Create();
        }

        pool.AcquireLease();
        Capabilities = new RenderBackendCapabilities(
            "Vulkan",
            pool.DeviceName,
            pool.Vendor,
            pool.Version,
            checked((int)Math.Min(int.MaxValue, pool.MaxTextureSize)),
            100_000,
            true,
            true);
    }

    public VulkanDeviceDescriptor DevicePoolDescriptor => pool.Describe();

    public RenderBackendCapabilities Capabilities { get; }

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
        add
        {
            lock (sync)
            {
                frameCompleted += value;
            }
        }
        remove
        {
            lock (sync)
            {
                frameCompleted -= value;
            }
        }
    }

    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged
    {
        add
        {
            lock (sync)
            {
                statusChanged += value;
            }
        }
        remove
        {
            lock (sync)
            {
                statusChanged -= value;
            }
        }
    }

    public event EventHandler<RenderBackendLostEventArgs>? ContextLost
    {
        add
        {
            lock (sync)
            {
                contextLost += value;
            }
        }
        remove
        {
            lock (sync)
            {
                contextLost -= value;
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
            this.surface = surface;
            surfaceGeneration++;
        }

        try
        {
            var created = pool.RunOnRenderThread(() => new VulkanOffscreenRenderer(pool));
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                renderer = created;
                initialized = true;
                status = RenderBackendStatus.Ready;
            }

            RaiseStatus(new RenderBackendStatusChangedEventArgs(
                RenderBackendStatus.Ready,
                "Vulkan",
                $"Vulkan renderer ready on {pool.DeviceName}.",
                false));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            lock (sync)
            {
                status = RenderBackendStatus.Failed;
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
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            this.surface = surface;
            surfaceGeneration++;
        }
    }

    public RenderFrameSubmission SubmitFrame(RenderScene scene, Camera camera, RenderFrameOptions options)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(options);

        RenderSurface frameSurface;
        long frameGeneration;
        long frameSequence;
        bool dropDisposed;
        bool dropHidden;
        bool dropBackpressure;
        lock (sync)
        {
            latestScene = scene;
            latestCamera = camera;
            frameSequence = ++sequence;
            dropDisposed = disposed;
            dropHidden = !disposed && !surface.IsVisible;
            dropBackpressure = !disposed && !dropHidden && (rendering || !initialized || renderer is null);
            frameSurface = surface;
            frameGeneration = surfaceGeneration;
            if (!dropDisposed && !dropHidden && !dropBackpressure)
            {
                rendering = true;
            }
        }

        if (dropDisposed)
        {
            return new RenderFrameSubmission(frameSequence, RenderFrameDisposition.DroppedDisposed, "The renderer is disposed.");
        }

        if (dropHidden)
        {
            pool.Post(() => Complete(frameSequence, frameSurface, RenderFrameStatus.DroppedHidden, null, "The render surface is hidden."));
            return new RenderFrameSubmission(frameSequence, RenderFrameDisposition.DroppedHidden, "The render surface is hidden.");
        }

        if (dropBackpressure)
        {
            pool.Post(() => Complete(frameSequence, frameSurface, RenderFrameStatus.DroppedBackpressure, null, "The Vulkan renderer is busy."));
            return new RenderFrameSubmission(frameSequence, RenderFrameDisposition.DroppedBackpressure, "The Vulkan renderer is busy.");
        }

        pool.Post(() => RenderFrame(frameSequence, scene, camera, options, frameSurface, frameGeneration));
        return new RenderFrameSubmission(frameSequence, RenderFrameDisposition.Accepted);
    }

    public Task<RenderFrameImage> CaptureAsync(
        RenderCaptureRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(disposed, this);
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
        VulkanOffscreenRenderer? currentRenderer;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            scene = latestScene;
            camera = latestCamera;
            currentRenderer = renderer;
        }

        if (currentRenderer is null)
        {
            throw new InvalidOperationException("The Vulkan backend is not initialized.");
        }

        var completion = new TaskCompletionSource<RenderFrameImage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(
            static state => ((TaskCompletionSource<RenderFrameImage>)state!).TrySetCanceled(),
            completion);
        pool.Post(() =>
        {
            if (completion.Task.IsCompleted)
            {
                return;
            }

            if (disposed)
            {
                completion.TrySetException(new ObjectDisposedException(nameof(VulkanRenderBackend)));
                return;
            }

            try
            {
                var image = currentRenderer.Capture(scene, camera, request);
                completion.TrySetResult(image);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                HandleRenderFailure(exception);
                completion.TrySetException(exception);
            }
        });
        return completion.Task;
    }

    public void Dispose()
    {
        VulkanOffscreenRenderer? toDispose;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            toDispose = renderer;
            renderer = null;
            initialized = false;
        }

        try
        {
            if (toDispose is not null)
            {
                pool.RunOnRenderThread(toDispose.Dispose);
            }
        }
        finally
        {
            try
            {
                pool.ReleaseLease();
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

    private void RenderFrame(
        long frameSequence,
        RenderScene scene,
        Camera camera,
        RenderFrameOptions options,
        RenderSurface frameSurface,
        long frameGeneration)
    {
        VulkanRenderResult result;
        try
        {
            VulkanOffscreenRenderer? currentRenderer;
            lock (sync)
            {
                if (disposed)
                {
                    currentRenderer = null;
                }
                else
                {
                    currentRenderer = renderer;
                }
            }

            if (currentRenderer is null)
            {
                Complete(frameSequence, frameSurface, RenderFrameStatus.Cancelled, null, "The renderer was disposed.");
                lock (sync)
                {
                    rendering = false;
                }

                return;
            }

            result = currentRenderer.Render(scene, camera, options, frameSurface);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            HandleRenderFailure(exception);
            Complete(frameSequence, frameSurface, RenderFrameStatus.Failed, null, exception.Message);
            lock (sync)
            {
                rendering = false;
            }

            return;
        }

        bool disposedNow;
        bool resized;
        bool hidden;
        lock (sync)
        {
            disposedNow = disposed;
            resized = frameGeneration != surfaceGeneration;
            hidden = !surface.IsVisible;
            if (!disposedNow)
            {
                statistics = result.Statistics;
            }

            rendering = false;
        }

        if (disposedNow)
        {
            Complete(frameSequence, frameSurface, RenderFrameStatus.Cancelled, null, "The renderer was disposed.");
        }
        else if (resized)
        {
            Complete(
                frameSequence,
                frameSurface,
                hidden ? RenderFrameStatus.DroppedHidden : RenderFrameStatus.DroppedResized,
                null,
                hidden ? "The render surface is hidden." : "The render surface was resized.");
        }
        else
        {
            Complete(frameSequence, frameSurface, RenderFrameStatus.Presented, result.Image, null);
        }
    }

    private void HandleRenderFailure(Exception exception)
    {
        var lost = exception is VulkanDeviceLostException;
        lock (sync)
        {
            status = lost ? RenderBackendStatus.Lost : RenderBackendStatus.Failed;
        }

        RaiseStatus(new RenderBackendStatusChangedEventArgs(
            lost ? RenderBackendStatus.Lost : RenderBackendStatus.Failed,
            lost ? "VulkanDeviceLost" : "VulkanRenderFailed",
            exception.Message,
            false));
        EventHandler<RenderBackendLostEventArgs>? lostHandler;
        lock (sync)
        {
            lostHandler = contextLost;
        }

        lostHandler?.Invoke(this, new RenderBackendLostEventArgs(lost ? "VulkanDeviceLost" : "VulkanRenderFailed", exception));
    }

    private void Complete(
        long frameSequence,
        RenderSurface frameSurface,
        RenderFrameStatus frameStatus,
        RenderFrameImage? image,
        string? message)
    {
        EventHandler<RenderFrameCompletedEventArgs>? handler;
        lock (sync)
        {
            if (disposed && frameStatus != RenderFrameStatus.Cancelled)
            {
                return;
            }

            handler = frameCompleted;
        }

        handler?.Invoke(this, new RenderFrameCompletedEventArgs(
            frameSequence,
            frameSurface,
            frameStatus,
            image,
            message));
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
