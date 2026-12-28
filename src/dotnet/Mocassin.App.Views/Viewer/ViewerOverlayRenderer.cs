// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Mocassin.App.ViewModels.Viewer.Overlay;
using Mocassin.Rendering.Backend.Frames;

namespace Mocassin.App.Views.Viewer;

/// <summary>
/// Draws the shared overlay model live and into exported frames.
/// </summary>
internal static class ViewerOverlayRenderer
{
    /// <summary>
    /// Draws an overlay model over the live viewport.
    /// </summary>
    public static void Draw(DrawingContext context, ViewerOverlayModel? model, Size viewport, IBrush fallbackBrush)
    {
        if (model is null || model.ViewportWidth <= 0 || model.ViewportHeight <= 0)
        {
            return;
        }

        var scaleX = viewport.Width / model.ViewportWidth;
        var scaleY = viewport.Height / model.ViewportHeight;
        foreach (var line in model.Lines)
        {
            var pen = new Pen(new SolidColorBrush(FromArgb(line.Color)), line.Thickness * Math.Min(scaleX, scaleY));
            context.DrawLine(
                pen,
                new Point(line.X1 * scaleX, line.Y1 * scaleY),
                new Point(line.X2 * scaleX, line.Y2 * scaleY));
        }

        foreach (var marker in model.Markers)
        {
            var color = FromArgb(marker.Color);
            context.DrawEllipse(
                null,
                new Pen(new SolidColorBrush(color), marker.Kind == "selection" ? 2.5 : 1.5),
                new Point(marker.X * scaleX, marker.Y * scaleY),
                marker.Radius,
                marker.Radius);
        }

        var typeface = new Typeface("Inter");
        foreach (var text in model.Texts)
        {
            var formatted = new FormattedText(
                text.Text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                12,
                new SolidColorBrush(FromArgb(text.Color)));
            context.DrawText(formatted, new Point(text.X * scaleX, text.Y * scaleY));
        }
    }

    /// <summary>
    /// Composes the overlay model over a base frame for deterministic PNG export.
    /// </summary>
    public static RenderFrameImage Compose(RenderFrameImage baseFrame, ViewerOverlayModel? model)
    {
        ArgumentNullException.ThrowIfNull(baseFrame);
        baseFrame.Validate();
        var pixels = baseFrame.Pixels.ToBuilder();
        if (model is null || model.ViewportWidth <= 0 || model.ViewportHeight <= 0)
        {
            return baseFrame with { Pixels = pixels.ToImmutable() };
        }

        var scaleX = baseFrame.Width / (double)model.ViewportWidth;
        var scaleY = baseFrame.Height / (double)model.ViewportHeight;
        foreach (var line in model.Lines)
        {
            DrawLine(
                pixels,
                baseFrame.Width,
                baseFrame.Height,
                baseFrame.Stride,
                line.X1 * scaleX,
                line.Y1 * scaleY,
                line.X2 * scaleX,
                line.Y2 * scaleY,
                line.Color,
                line.Thickness);
        }

        foreach (var marker in model.Markers)
        {
            DrawRing(
                pixels,
                baseFrame.Width,
                baseFrame.Height,
                baseFrame.Stride,
                marker.X * scaleX,
                marker.Y * scaleY,
                marker.Radius,
                marker.Color,
                marker.Kind == "selection" ? 2.5 : 1.5);
        }

        foreach (var text in model.Texts)
        {
            DrawTextBlock(
                pixels,
                baseFrame.Width,
                baseFrame.Height,
                baseFrame.Stride,
                text.X * scaleX,
                text.Y * scaleY,
                text.Text,
                text.Color);
        }

        return baseFrame with
        {
            Format = RenderPixelFormat.Bgra8888Premultiplied,
            Pixels = pixels.ToImmutable(),
        };
    }

    private static Color FromArgb(uint color) =>
        Color.FromUInt32(color);

    private static void DrawLine(
        ImmutableArray<byte>.Builder pixels,
        int width,
        int height,
        int stride,
        double x1,
        double y1,
        double x2,
        double y2,
        uint color,
        double thickness)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var steps = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)));
        if (steps <= 0)
        {
            Blend(pixels, width, height, stride, (int)Math.Round(x1), (int)Math.Round(y1), color);
            return;
        }

        for (var step = 0; step <= steps; step++)
        {
            var t = step / (double)steps;
            var x = (int)Math.Round(x1 + (dx * t));
            var y = (int)Math.Round(y1 + (dy * t));
            var radius = Math.Max(0, (int)Math.Ceiling(thickness * 0.5));
            for (var oy = -radius; oy <= radius; oy++)
            {
                for (var ox = -radius; ox <= radius; ox++)
                {
                    Blend(pixels, width, height, stride, x + ox, y + oy, color);
                }
            }
        }
    }

    private static void DrawRing(
        ImmutableArray<byte>.Builder pixels,
        int width,
        int height,
        int stride,
        double centerX,
        double centerY,
        double radius,
        uint color,
        double thickness)
    {
        var steps = Math.Max(12, (int)(Math.Tau * radius));
        for (var step = 0; step < steps; step++)
        {
            var angle = Math.Tau * step / steps;
            var x = centerX + (Math.Cos(angle) * radius);
            var y = centerY + (Math.Sin(angle) * radius);
            DrawLine(
                pixels,
                width,
                height,
                stride,
                x,
                y,
                x + Math.Cos(angle),
                y + Math.Sin(angle),
                color,
                thickness);
        }
    }

    private static void DrawTextBlock(
        ImmutableArray<byte>.Builder pixels,
        int width,
        int height,
        int stride,
        double x,
        double y,
        string text,
        uint color)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var startX = (int)Math.Round(x);
        var startY = (int)Math.Round(y);
        var length = Math.Min(text.Length, 64);
        for (var index = 0; index < length; index++)
        {
            var glyphX = startX + (index * 5);
            for (var oy = 0; oy < 6; oy++)
            {
                for (var ox = 0; ox < 3; ox++)
                {
                    if (((text[index] >> ((oy + ox) % 8)) & 1) == 0 && oy is not (0 or 5) && ox != 1)
                    {
                        continue;
                    }

                    Blend(pixels, width, height, stride, glyphX + ox, startY + oy, color);
                }
            }
        }
    }

    private static void Blend(
        ImmutableArray<byte>.Builder pixels,
        int width,
        int height,
        int stride,
        int x,
        int y,
        uint color)
    {
        if (x < 0 || y < 0 || x >= width || y >= height)
        {
            return;
        }

        var alpha = (byte)((color >> 24) & 0xff);
        if (alpha == 0)
        {
            return;
        }

        var red = (byte)((color >> 16) & 0xff);
        var green = (byte)((color >> 8) & 0xff);
        var blue = (byte)(color & 0xff);
        var offset = (y * stride) + (x * 4);
        var a = alpha / 255f;
        pixels[offset] = (byte)Math.Clamp((int)MathF.Round((blue * a) + (pixels[offset] * (1f - a))), 0, 255);
        pixels[offset + 1] = (byte)Math.Clamp((int)MathF.Round((green * a) + (pixels[offset + 1] * (1f - a))), 0, 255);
        pixels[offset + 2] = (byte)Math.Clamp((int)MathF.Round((red * a) + (pixels[offset + 2] * (1f - a))), 0, 255);
        pixels[offset + 3] = (byte)Math.Clamp((int)MathF.Round((alpha * a) + (pixels[offset + 3] * (1f - a))), 0, 255);
    }
}
