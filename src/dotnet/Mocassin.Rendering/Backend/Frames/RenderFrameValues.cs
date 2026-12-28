// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Backend.Frames;

/// <summary>
/// Pixel layout of an immutable render frame image.
/// </summary>
public enum RenderPixelFormat
{
    /// <summary>
    /// 32-bit BGRA with premultiplied alpha, stored row-major from top-left with four bytes per pixel.
    /// </summary>
    Bgra8888Premultiplied,
}

/// <summary>
/// Immutable CPU-side rendered frame in premultiplied BGRA order with top-left row origin.
/// </summary>
/// <param name="Width">The frame width in pixels; must be positive.</param>
/// <param name="Height">The frame height in pixels; must be positive.</param>
/// <param name="Stride">The row pitch in bytes; must be at least <c>Width * 4</c>.</param>
/// <param name="Format">The pixel format; currently always <see cref="RenderPixelFormat.Bgra8888Premultiplied"/>.</param>
/// <param name="Pixels">The pixel buffer at least <c>Stride * Height</c> bytes long.</param>
public sealed record RenderFrameImage(int Width, int Height, int Stride, RenderPixelFormat Format, ImmutableArray<byte> Pixels)
{
    /// <summary>
    /// Validates that the dimensions, stride, and pixel buffer are consistent.
    /// </summary>
    /// <returns>The validated frame instance.</returns>
    /// <exception cref="ArgumentException">
    /// Dimensions are non-positive, the stride is shorter than a row, or the pixel buffer is default, empty, or
    /// too small.
    /// </exception>
    public RenderFrameImage Validate()
    {
        if (Width <= 0 || Height <= 0 || Stride < Width * 4 || Pixels.IsDefaultOrEmpty || Pixels.Length < Stride * Height)
        {
            throw new ArgumentException("Render frame dimensions/stride do not match the pixel buffer.", nameof(Pixels));
        }

        return this;
    }
}

/// <summary>
/// Request for one serialized offscreen frame capture.
/// </summary>
/// <param name="PixelWidth">The capture width in pixels; must be positive and at most 8192.</param>
/// <param name="PixelHeight">The capture height in pixels; must be positive and at most 8192.</param>
/// <param name="TransparentBackground">Whether to leave the background transparent instead of clearing with <paramref name="Background"/>.</param>
/// <param name="Background">The optional background color used when <paramref name="TransparentBackground"/> is false.</param>
public sealed record RenderCaptureRequest(int PixelWidth, int PixelHeight, bool TransparentBackground, RenderColor? Background);

/// <summary>
/// Per-submission render options for one live or captured frame.
/// </summary>
/// <param name="IsInteractive">Whether the frame is on the interactive live path rather than a one-shot capture.</param>
/// <param name="ClearBackground">Whether the color target is cleared before drawing.</param>
/// <param name="Background">The optional background color used when clearing.</param>
/// <param name="MsaaSampleCount">The requested MSAA sample count; backends without MSAA support render single-sample.</param>
public sealed record RenderFrameOptions(bool IsInteractive, bool ClearBackground, RenderColor? Background, int MsaaSampleCount);

/// <summary>
/// Immediate disposition of one live-frame submission.
/// </summary>
public enum RenderFrameDisposition
{
    /// <summary>The frame was accepted for latest-wins processing.</summary>
    Accepted,

    /// <summary>The frame was dropped because the output surface is hidden.</summary>
    DroppedHidden,

    /// <summary>The frame was dropped because the backend could not accept another queued frame.</summary>
    DroppedBackpressure,

    /// <summary>The frame was dropped because the backend or renderer has been disposed.</summary>
    DroppedDisposed,
}

/// <summary>
/// Terminal outcome of one submitted or scheduled frame, including superseded and dropped frames.
/// </summary>
public enum RenderFrameStatus
{
    /// <summary>The frame was rendered and its image is available.</summary>
    Presented,

    /// <summary>The frame was dropped because the surface is hidden.</summary>
    DroppedHidden,

    /// <summary>The frame was dropped because the surface geometry or DPI changed.</summary>
    DroppedResized,

    /// <summary>The frame was dropped because of backend backpressure.</summary>
    DroppedBackpressure,

    /// <summary>The frame was superseded by a newer accepted submission.</summary>
    Superseded,

    /// <summary>The frame was cancelled by disposal or shutdown.</summary>
    Cancelled,

    /// <summary>The frame failed to render; <see cref="RenderFrameCompletedEventArgs.Message"/> carries the reason.</summary>
    Failed,
}

/// <summary>
/// Receipt returned by a live-frame submission.
/// </summary>
/// <param name="Sequence">The monotonically increasing submission sequence.</param>
/// <param name="Disposition">Whether the frame was accepted or dropped immediately.</param>
/// <param name="Message">An optional explanation for a dropped submission.</param>
public sealed record RenderFrameSubmission(long Sequence, RenderFrameDisposition Disposition, string? Message = null);

/// <summary>
/// Terminal completion notification for one frame sequence.
/// </summary>
/// <param name="Sequence">The submission sequence being completed.</param>
/// <param name="Surface">The surface snapshot captured for the frame.</param>
/// <param name="Status">The terminal outcome.</param>
/// <param name="Image">The presented image, or <see langword="null"/> for dropped, cancelled, or failed frames.</param>
/// <param name="Message">An optional human-readable explanation for a non-presented outcome.</param>
public sealed record RenderFrameCompletedEventArgs(long Sequence, RenderSurface Surface, RenderFrameStatus Status, RenderFrameImage? Image, string? Message = null);
