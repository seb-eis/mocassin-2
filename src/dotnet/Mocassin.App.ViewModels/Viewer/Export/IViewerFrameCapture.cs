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
    /// <param name="viewer">The viewer instance whose scene, camera, selection, and result are captured.</param>
    /// <param name="request">The capture dimensions, transparency, and background options.</param>
    /// <param name="cancellationToken">The cancellation token for the capture request.</param>
    /// <returns>The composed frame with the shared overlay layer drawn into it.</returns>
    public Task<RenderFrameImage> CaptureAsync(
        ViewerInstanceViewModel viewer,
        RenderCaptureRequest request,
        CancellationToken cancellationToken = default);
}
