// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.ViewModels.Viewer;

/// <summary>
/// View-model-to-host render session and capture seam. Tests supply a software or fake implementation.
/// </summary>
/// <remarks>
/// The host owns the session lifetime and disposes it with the rendering lease; the view model only submits
/// immutable scenes/cameras and requests captures. Implementations marshal completion callbacks to the host's UI
/// thread as required and must make disposal idempotent.
/// </remarks>
internal interface IViewerRenderSession : IDisposable
{
    /// <summary>
    /// Gets the current renderer status.
    /// </summary>
    public ViewerRenderStatus Status { get; }

    /// <summary>
    /// Raised when renderer status or fallback mode changes.
    /// </summary>
    public event EventHandler<ViewerRenderStatus>? StatusChanged;

    /// <summary>
    /// Submits the latest scene and camera to the live render path.
    /// </summary>
    /// <param name="scene">The immutable scene to display.</param>
    /// <param name="camera">The active camera in world coordinates.</param>
    /// <param name="background">The optional resolved background color.</param>
    public void Submit(RenderScene scene, Camera camera, RenderColor? background = null);

    /// <summary>
    /// Captures one offscreen frame through the active backend.
    /// </summary>
    /// <param name="request">The capture dimensions, transparency, and background options.</param>
    /// <param name="cancellationToken">The cancellation token for the capture request.</param>
    /// <returns>The immutable BGRA premultiplied frame image.</returns>
    public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default);
}
