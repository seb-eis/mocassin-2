// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Frames;

namespace Mocassin.App.ViewModels.Viewer.Export;

/// <summary>
/// Composes the rendered base frame with the shared overlay layer for PNG export.
/// </summary>
internal interface IViewerFrameCapture
{
    /// <summary>
    /// Captures one composed frame at the requested resolution.
    /// </summary>
    public Task<RenderFrameImage> CaptureAsync(
        ViewerInstanceViewModel viewer,
        RenderCaptureRequest request,
        CancellationToken cancellationToken = default);
}
