// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;

using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Backend;
/// <summary>IDisposable.</summary>
public interface IRenderBackend : IDisposable
{
    public RenderBackendCapabilities Capabilities { get; }
    public RenderBackendStatus Status { get; }
    public void Initialize(RenderSurface surface);
    public void Resize(RenderSurface surface);
    public RenderFrameSubmission SubmitFrame(Scene scene, Camera camera, RenderFrameOptions options);
    public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;
    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;
    public event EventHandler<RenderBackendLostEventArgs>? ContextLost;
    public RenderStatistics Statistics { get; }
    public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default);
}
