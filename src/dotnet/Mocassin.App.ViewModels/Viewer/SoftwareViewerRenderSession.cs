// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.ViewModels.Viewer;

/// <summary>
/// Headless deterministic software render session used when no Avalonia host is attached.
/// </summary>
/// <remarks>
/// The session owns one initialized software backend, resizes it to a fixed 640×480 headless surface on each
/// submission, and reports an immutable software-mode status that never changes. Disposal releases the backend.
/// </remarks>
internal sealed class SoftwareViewerRenderSession : IViewerRenderSession
{
    private readonly Software2DRenderBackend backend = new();
    private bool disposed;

    /// <summary>
    /// Initializes the software session.
    /// </summary>
    public SoftwareViewerRenderSession()
    {
        backend.Initialize(new RenderSurface(1, 1, 1.0, RenderSurfacePlatform.Headless, true));
        var selection = new RenderBackendSelection(
            new Software2DRenderBackendFactory(),
            "software2d",
            RenderBackendKind.Software2D,
            "Software2D",
            "2D projection (software renderer)",
            "The deterministic software 2D projection renderer is active.",
            false,
            true);
        Status = ViewerRenderStatus.FromSelection(selection, RenderBackendStatus.Ready);
    }

    /// <inheritdoc />
    public ViewerRenderStatus Status { get; }

    /// <inheritdoc />
    public event EventHandler<ViewerRenderStatus>? StatusChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public void Submit(RenderScene scene, Camera camera, RenderColor? background = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        backend.Resize(new RenderSurface(640, 480, 1.0, RenderSurfacePlatform.Headless, true));
        backend.SubmitFrame(
            scene,
            camera,
            new RenderFrameOptions(false, true, background, 1));
    }

    /// <inheritdoc />
    public Task<RenderFrameImage> CaptureAsync(
        RenderCaptureRequest request,
        CancellationToken cancellationToken = default)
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
        backend.Dispose();
    }
}
