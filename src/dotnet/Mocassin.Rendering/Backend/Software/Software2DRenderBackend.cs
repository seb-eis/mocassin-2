// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Numerics;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Backend.Software;

/// <summary>
/// Deterministic CPU-only projected renderer used as the portable fallback and headless test backend.
/// </summary>
/// <remarks>
/// A dedicated background worker owns all rendering work. Live submissions use the latest-wins frame scheduler,
/// capture requests are serialized through the same queue, and completed frames are emitted in ascending
/// sequence order. The backend never loses a graphics context, so <see cref="ContextLost"/> is a no-op event.
/// Disposal completes pending work as cancelled, drains the queue, and joins the worker unless called from that
/// worker thread.
/// </remarks>
public sealed class Software2DRenderBackend : IRenderBackend
{
    private readonly object sync = new();
    private readonly LatestWinsFrameScheduler scheduler;
    private readonly BlockingCollection<Action> work = new();
    private readonly Thread worker;
    private RenderSurface surface = new(1, 1, 1.0, RenderSurfacePlatform.Headless, true);
    private RenderBackendStatus status = RenderBackendStatus.Uninitialized;
    private RenderStatistics statistics = new(0, 0, 0, 0, 0);
    private Scene latestScene = EmptyScene();
    private Camera latestCamera = Camera.Default;
    private bool disposed;

    /// <summary>Initializes the software backend and its render worker.</summary>
    public Software2DRenderBackend()
    {
        scheduler = new LatestWinsFrameScheduler(
            QueueRender,
            args =>
            {
                if (disposed && args.Status != RenderFrameStatus.Cancelled)
                {
                    return;
                }

                FrameCompleted?.Invoke(this, args);
            });
        worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "Mocassin.Software2D",
        };
        worker.Start();
    }

    /// <inheritdoc />
    public RenderBackendCapabilities Capabilities { get; } = new(
        "Software2D",
        "CPU 2D projection",
        "MOCASSIN",
        "1.0",
        4096,
        100_000,
        true,
        true)
    {
        SupportsMsaa = false,
        SupportsFxaa = false,
        SupportsSsao = false,
        DeviceType = "Software2D",
    };

    /// <inheritdoc />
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

    /// <inheritdoc />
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

    /// <inheritdoc />
    public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;

    /// <inheritdoc />
    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;

    /// <inheritdoc />
    public event EventHandler<RenderBackendLostEventArgs>? ContextLost
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public void Initialize(RenderSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ValidateSurface(surface);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            this.surface = surface;
            status = RenderBackendStatus.Ready;
            scheduler.Resize(surface);
        }

        StatusChanged?.Invoke(this, new RenderBackendStatusChangedEventArgs(
            RenderBackendStatus.Ready,
            "Software2D",
            "The deterministic CPU 2D projection renderer is ready.",
            false));
    }

    /// <inheritdoc />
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
        }

        scheduler.Resize(surface);
    }

    /// <inheritdoc />
    public RenderFrameSubmission SubmitFrame(Scene scene, Camera camera, RenderFrameOptions options)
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

    /// <inheritdoc />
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

        Scene scene;
        Camera camera;
        lock (sync)
        {
            scene = latestScene;
            camera = latestCamera;
        }

        var options = new RenderFrameOptions(false, !request.TransparentBackground, request.Background, 1);
        var completion = new TaskCompletionSource<RenderFrameImage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(
            static state => ((TaskCompletionSource<RenderFrameImage>)state!).TrySetCanceled(),
            completion);
        if (!TryPost(() =>
            {
                if (completion.Task.IsCompleted)
                {
                    return;
                }

                if (IsDisposed())
                {
                    completion.TrySetException(new ObjectDisposedException(nameof(Software2DRenderBackend)));
                    return;
                }

                try
                {
                    var result = SoftwareProjectionRenderer.Render(scene, camera, options, request.PixelWidth, request.PixelHeight);
                    completion.TrySetResult(result.Image);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    completion.TrySetException(exception);
                }
            }))
        {
            completion.TrySetException(new ObjectDisposedException(nameof(Software2DRenderBackend)));
        }

        return completion.Task;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        bool shouldDispose;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            shouldDispose = true;
        }

        if (shouldDispose)
        {
            scheduler.Dispose();
            work.CompleteAdding();
            if (!ReferenceEquals(Thread.CurrentThread, worker))
            {
                worker.Join();
            }

            work.Dispose();
        }
    }

    private bool IsDisposed()
    {
        lock (sync)
        {
            return disposed;
        }
    }

    private void QueueRender(FrameWorkItem frame)
    {
        if (!TryPost(() => RenderFrame(frame)))
        {
            scheduler.CompleteRender(frame, null, "The renderer is disposed.");
        }
    }

    private void RenderFrame(FrameWorkItem frame)
    {
        if (IsDisposed())
        {
            scheduler.CompleteRender(frame, null, "The renderer is disposed.");
            return;
        }

        try
        {
            var result = SoftwareProjectionRenderer.Render(
                frame.Scene,
                frame.Camera,
                frame.Options,
                frame.Surface.PixelWidth,
                frame.Surface.PixelHeight);
            lock (sync)
            {
                if (!disposed)
                {
                    statistics = result.Statistics;
                }
            }

            scheduler.CompleteRender(frame, result.Image, null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            scheduler.CompleteRender(frame, null, exception.Message);
        }
    }

    private bool TryPost(Action action)
    {
        lock (sync)
        {
            if (disposed)
            {
                return false;
            }
        }

        try
        {
            work.Add(action);
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Worker tasks convert their own failures into completions.")]
    private void WorkerLoop()
    {
        foreach (var action in work.GetConsumingEnumerable())
        {
            action();
        }
    }

    private static Scene EmptyScene() => new()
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
