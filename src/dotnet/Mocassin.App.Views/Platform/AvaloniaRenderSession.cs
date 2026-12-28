// SPDX-License-Identifier: MIT

using Avalonia.Threading;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.Views.Platform;

/// <summary>
/// Host-side render session over one acquired backend lease. It retains the latest submitted scene/camera so a
/// superseded, resized, or backpressured submission is coalesced and retried without leaving a stale viewport.
/// </summary>
/// <remarks>
/// Submission coalescing is guarded by an internal lock; backend events and captures are dispatched to the UI
/// thread when a dispatcher is available. Disposing detaches backend handlers and disposes the owned lease.
/// </remarks>
internal sealed class AvaloniaRenderSession : IViewerRenderSession
{
    private readonly IRenderBackendLease lease;
    private readonly IRenderBackend backend;
    private readonly object sync = new();
    private RenderScene? latestScene;
    private Camera? latestCamera;
    private RenderColor? latestBackground;
    private long latestVersion;
    private long submittedVersion;
    private long submittedSequence;
    private bool submitPending;
    private bool disposed;

    /// <summary>
    /// Initializes the session over one lease.
    /// </summary>
    public AvaloniaRenderSession(AcquiredRenderLease acquired)
    {
        ArgumentNullException.ThrowIfNull(acquired);
        lease = acquired.Lease;
        backend = acquired.Lease.Backend;
        Status = ViewerRenderStatus.FromSelection(acquired.Selection, backend.Status);
        backend.StatusChanged += OnBackendStatusChanged;
        backend.FrameCompleted += OnFrameCompleted;
    }

    /// <summary>
    /// Raised when a complete immutable frame is ready for presentation.
    /// </summary>
    public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;

    /// <inheritdoc />
    public ViewerRenderStatus Status { get; private set; }

    /// <inheritdoc />
    public event EventHandler<ViewerRenderStatus>? StatusChanged;

    /// <summary>Gets the latest sequence submitted to the backend, for diagnostics and tests.</summary>
    internal long LatestSubmittedSequence
    {
        get
        {
            lock (sync)
            {
                return submittedSequence;
            }
        }
    }

    /// <inheritdoc />
    public void Submit(RenderScene scene, Camera camera, RenderColor? background = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        bool ready;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            latestScene = scene;
            latestCamera = camera;
            latestBackground = background;
            latestVersion++;
            ready = backend.Status is RenderBackendStatus.Ready;
        }

        if (ready)
        {
            TrySubmitLatest();
        }
    }

    /// <summary>
    /// Resizes the active backend surface.
    /// </summary>
    /// <param name="surface">The new surface dimensions, DPI, and visibility.</param>
    public void Resize(RenderSurface surface)
    {
        ObjectDisposedException.ThrowIf(IsDisposed(), this);
        backend.Resize(surface);
    }

    /// <inheritdoc />
    public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed(), this);
        return backend.CaptureAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            latestScene = null;
            latestCamera = null;
        }

        backend.StatusChanged -= OnBackendStatusChanged;
        backend.FrameCompleted -= OnFrameCompleted;
        lease.Dispose();
    }

    private bool TrySubmitLatest()
    {
        RenderScene? scene;
        Camera? camera;
        RenderColor? background;
        long version;
        lock (sync)
        {
            if (disposed || backend.Status is not RenderBackendStatus.Ready)
            {
                return false;
            }

            scene = latestScene;
            camera = latestCamera;
            background = latestBackground;
            version = latestVersion;
            if (scene is null || camera is null)
            {
                return false;
            }

            if (version == submittedVersion && !submitPending)
            {
                return false;
            }
        }

        var submission = backend.SubmitFrame(
            scene,
            camera,
            new RenderFrameOptions(IsInteractive: false, ClearBackground: true, Background: background, MsaaSampleCount: 1));
        lock (sync)
        {
            if (disposed)
            {
                return false;
            }

            if (submission.Disposition == RenderFrameDisposition.Accepted)
            {
                submittedVersion = version;
                submittedSequence = submission.Sequence;
                submitPending = false;
            }
            else if (submission.Disposition is RenderFrameDisposition.DroppedBackpressure)
            {
                submitPending = true;
            }
        }

        return submission.Disposition == RenderFrameDisposition.Accepted;
    }

    private bool IsDisposed()
    {
        lock (sync)
        {
            return disposed;
        }
    }

    private void OnBackendStatusChanged(object? sender, RenderBackendStatusChangedEventArgs args)
    {
        bool resubmit;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            var current = Status;
            var isFallback = args.IsFallback || (current.Selection?.IsFallback ?? false);
            Status = current with
            {
                Status = args.Status,
                ReasonCode = args.ReasonCode,
                Message = args.Message,
                IsFallback = isFallback,
                StatusText = args.Status is RenderBackendStatus.Failed or RenderBackendStatus.Lost
                    ? args.IsFallback ? "2D projection (software fallback)" : "Renderer unavailable"
                    : current.StatusText,
            };
            if (args.Status is not RenderBackendStatus.Ready)
            {
                submitPending = true;
            }

            resubmit = args.Status is RenderBackendStatus.Ready &&
                (submitPending || submittedVersion < latestVersion);
        }

        StatusChanged?.Invoke(this, Status);
        if (resubmit)
        {
            TrySubmitLatest();
        }
    }

    private void OnFrameCompleted(object? sender, RenderFrameCompletedEventArgs args)
    {
        bool resubmit;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            resubmit = (submitPending || submittedVersion < latestVersion) &&
                args.Status is RenderFrameStatus.Presented
                    or RenderFrameStatus.Superseded
                    or RenderFrameStatus.DroppedResized
                    or RenderFrameStatus.DroppedBackpressure
                    or RenderFrameStatus.Failed;
        }

        Dispatch(() =>
        {
            if (!IsDisposed())
            {
                FrameCompleted?.Invoke(this, args);
            }
        });
        if (resubmit)
        {
            TrySubmitLatest();
        }
    }

    private static void Dispatch(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }
}
