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
/// Host-side render session over one acquired backend lease. It bridges backend events to the view-model seam.
/// </summary>
internal sealed class AvaloniaRenderSession : IViewerRenderSession
{
    private readonly IRenderBackendLease lease;
    private readonly IRenderBackend backend;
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

    /// <inheritdoc />
    public void Submit(RenderScene scene, Camera camera, RenderColor? background = null)
    {
        if (disposed || backend.Status is not RenderBackendStatus.Ready)
        {
            return;
        }

        backend.SubmitFrame(
            scene,
            camera,
            new RenderFrameOptions(IsInteractive: false, ClearBackground: true, Background: background, MsaaSampleCount: 1));
    }

    /// <summary>
    /// Resizes the active backend surface.
    /// </summary>
    public void Resize(RenderSurface surface)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        backend.Resize(surface);
    }

    /// <inheritdoc />
    public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return backend.CaptureAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        backend.StatusChanged -= OnBackendStatusChanged;
        backend.FrameCompleted -= OnFrameCompleted;
        lease.Dispose();
    }

    private void OnBackendStatusChanged(object? sender, RenderBackendStatusChangedEventArgs args)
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
        StatusChanged?.Invoke(this, Status);
    }

    private void OnFrameCompleted(object? sender, RenderFrameCompletedEventArgs args)
    {
        if (disposed)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            FrameCompleted?.Invoke(this, args);
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!disposed)
                {
                    FrameCompleted?.Invoke(this, args);
                }
            });
        }
    }
}
