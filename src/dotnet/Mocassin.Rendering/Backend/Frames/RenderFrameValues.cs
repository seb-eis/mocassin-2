// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Collections.Immutable;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Backend.Frames;
/// <summary>RenderPixelFormat.</summary>
public enum RenderPixelFormat { Bgra8888Premultiplied }
/// <summary>RenderFrameImage.</summary>
public sealed record RenderFrameImage(int Width, int Height, int Stride, RenderPixelFormat Format, ImmutableArray<byte> Pixels)
{
    /// <summary>Validate.</summary>
    public RenderFrameImage Validate()
    {
        if (Width <= 0 || Height <= 0 || Stride < Width * 4 || Pixels.IsDefaultOrEmpty || Pixels.Length < Stride * Height)
        {
            throw new ArgumentException("Render frame dimensions/stride do not match the pixel buffer.", nameof(Pixels));
        }

        return this;
    }
}
/// <summary>RenderCaptureRequest.</summary>
public sealed record RenderCaptureRequest(int PixelWidth, int PixelHeight, bool TransparentBackground, RenderColor? Background);
/// <summary>RenderFrameOptions.</summary>
public sealed record RenderFrameOptions(bool IsInteractive, bool ClearBackground, RenderColor? Background, int MsaaSampleCount);
/// <summary>RenderFrameDisposition.</summary>
public enum RenderFrameDisposition { Accepted, DroppedHidden, DroppedBackpressure, DroppedDisposed }
/// <summary>RenderFrameStatus.</summary>
public enum RenderFrameStatus { Presented, DroppedHidden, DroppedResized, DroppedBackpressure, Superseded, Cancelled, Failed }
/// <summary>RenderFrameSubmission.</summary>
public sealed record RenderFrameSubmission(long Sequence, RenderFrameDisposition Disposition, string? Message = null);
/// <summary>RenderFrameCompletedEventArgs.</summary>
public sealed record RenderFrameCompletedEventArgs(long Sequence, RenderSurface Surface, RenderFrameStatus Status, RenderFrameImage? Image, string? Message = null);
