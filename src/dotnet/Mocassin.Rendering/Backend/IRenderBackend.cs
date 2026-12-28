// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Backend;

/// <summary>
/// Backend-neutral render contract implemented by the software 2D projection fallback and the native Vulkan
/// renderer.
/// </summary>
/// <remarks>
/// A backend owns its device and worker resources for the lifetime of the instance. Initialize it once with a
/// surface, submit live frames through <see cref="SubmitFrame"/> (latest-wins with ordered
/// <see cref="FrameCompleted"/> notifications), and use <see cref="CaptureAsync"/> for serialized one-shot export.
/// Dispose releases all native resources and completes or cancels pending work. Implementations may raise events on
/// a worker thread; callers must marshal to their UI thread as needed.
/// </remarks>
public interface IRenderBackend : IDisposable
{
    /// <summary>
    /// Gets the capabilities of the initialized backend, including API, adapter, limits, and deferred-effect flags.
    /// </summary>
    public RenderBackendCapabilities Capabilities { get; }

    /// <summary>
    /// Gets the current lifecycle status of the backend.
    /// </summary>
    public RenderBackendStatus Status { get; }

    /// <summary>
    /// Initializes the backend for a render surface.
    /// </summary>
    /// <param name="surface">The initial output surface in physical pixels.</param>
    public void Initialize(RenderSurface surface);

    /// <summary>
    /// Updates the output surface dimensions, DPI, visibility, or platform after initialization.
    /// </summary>
    /// <param name="surface">The new output surface describing the host viewport.</param>
    public void Resize(RenderSurface surface);

    /// <summary>
    /// Submits the latest scene and camera for live presentation.
    /// </summary>
    /// <param name="scene">The immutable scene to render.</param>
    /// <param name="camera">The active camera in world coordinates.</param>
    /// <param name="options">Frame clear, background, and sample options.</param>
    /// <returns>The submission sequence and immediate disposition.</returns>
    public RenderFrameSubmission SubmitFrame(Scene scene, Camera camera, RenderFrameOptions options);

    /// <summary>
    /// Raised in ascending sequence order as accepted, superseded, dropped, failed, or presented frames complete.
    /// </summary>
    public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;

    /// <summary>
    /// Raised when backend status changes, including initialization, failure, and device recovery.
    /// </summary>
    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;

    /// <summary>
    /// Raised when a render or submission reports loss of the native graphics context.
    /// </summary>
    public event EventHandler<RenderBackendLostEventArgs>? ContextLost;

    /// <summary>
    /// Gets the statistics snapshot from the most recently completed frame.
    /// </summary>
    public RenderStatistics Statistics { get; }

    /// <summary>
    /// Captures one immutable frame through the backend's serialized export path.
    /// </summary>
    /// <param name="request">The capture dimensions, transparency, and background options.</param>
    /// <param name="cancellationToken">The cancellation token for the capture request.</param>
    /// <returns>The immutable BGRA premultiplied frame image.</returns>
    public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default);
}
