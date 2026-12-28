// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.ViewModels.Viewer;

/// <summary>
/// View-model-to-host render session and capture seam. Tests supply a software or fake implementation.
/// </summary>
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
    public void Submit(RenderScene scene, Camera camera, RenderColor? background = null);

    /// <summary>
    /// Captures one offscreen frame through the active backend.
    /// </summary>
    public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default);
}
