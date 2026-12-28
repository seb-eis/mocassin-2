// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Export;
using Mocassin.App.ViewModels.Viewer.Overlay;
using Mocassin.Rendering.Backend.Frames;

namespace Mocassin.App.Views.Viewer;

/// <summary>
/// Captures a composed viewer frame using the same overlay builder and renderer as the live host.
/// </summary>
/// <remarks>
/// Export composes labels, indices, guides, selection markers, and legend into the rendered pixels, while
/// excluding live-only hover text and transient status chrome.
/// </remarks>
internal sealed class ViewerFrameCaptureService : IViewerFrameCapture
{
    /// <inheritdoc />
    public async Task<RenderFrameImage> CaptureAsync(
        ViewerInstanceViewModel viewer,
        RenderCaptureRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(request);
        var baseFrame = await viewer.CaptureAsync(request, cancellationToken).ConfigureAwait(true);
        var overlay = ViewerOverlayBuilder.Build(
            viewer.Scene,
            viewer.Camera,
            baseFrame.Width,
            baseFrame.Height,
            viewer.Selection with { Hovered = null },
            viewer.Request?.Presentation,
            viewer.Result?.Energy,
            viewer.RendererMode,
            viewer.Result);
        return ViewerOverlayRenderer.Compose(baseFrame, overlay);
    }
}
