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
/// <remarks>
/// Live drawing uses Avalonia primitives in viewport pixel coordinates; exported composition rasterizes the same
/// model into premultiplied BGRA pixels so live and exported overlays remain deterministic and consistent.
/// </remarks>
internal static class ViewerOverlayRenderer
{
    /// <summary>
    /// Draws an overlay model over the live viewport.
    /// </summary>
    /// <param name="context">The Avalonia drawing context.</param>
    /// <param name="model">The overlay model, or null for no drawing.</param>
    /// <param name="viewport">The target live viewport size in device-independent pixels.</param>
    /// <param name="fallbackBrush">The fallback brush reserved for empty or unstyled overlays.</param>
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

        if (!model.Legend.IsDefaultOrEmpty)
        {
            DrawLegend(context, model, viewport, typeface);
        }
    }

    private static void DrawLegend(DrawingContext context, ViewerOverlayModel model, Size viewport, Typeface typeface)
    {
        const double rowHeight = 16.0;
        var rows = model.Legend;
        var width = Math.Min(
            viewport.Width - 16,
            Math.Max(
                120,
                rows.Max(static row => ((row.Label?.Length ?? 0) + (row.Detail?.Length ?? 0) + 2) * 7.0) + 20));
        var height = (rows.Length * rowHeight) + 10;
        var left = 8.0;
        var top = Math.Max(8.0, viewport.Height - height - 8.0);
        context.FillRectangle(
            new SolidColorBrush(Color.FromArgb(190, 18, 22, 28)),
            new Rect(left, top, width, height));
        context.DrawRectangle(
            new Pen(new SolidColorBrush(Color.FromArgb(180, 160, 170, 184)), 1),
            new Rect(left, top, width, height));
        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            var y = top + 5 + (index * rowHeight);
            var x = left + 8;
            if (row.Color is { } swatch)
            {
                context.FillRectangle(
                    new SolidColorBrush(FromArgb(swatch)),
                    new Rect(x, y + 2, 8, 8));
                x += 12;
            }

            var label = string.IsNullOrWhiteSpace(row.Detail) ? row.Label : row.Label + ": " + row.Detail;
            var formatted = new FormattedText(
                label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                11,
                new SolidColorBrush(Color.FromArgb(255, 230, 234, 240)));
            context.DrawText(formatted, new Point(x, y));
        }
    }

    /// <summary>
    /// Composes the overlay model over a base frame for deterministic PNG export.
    /// </summary>
    /// <param name="baseFrame">The validated base render frame.</param>
    /// <param name="model">The overlay model to rasterize, or null to return an unchanged copy.</param>
    /// <returns>The composed premultiplied BGRA frame image.</returns>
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

        if (!model.Legend.IsDefaultOrEmpty)
        {
            DrawLegendPixels(pixels, baseFrame.Width, baseFrame.Height, baseFrame.Stride, model, scaleX, scaleY);
        }

        return baseFrame with
        {
            Format = RenderPixelFormat.Bgra8888Premultiplied,
            Pixels = pixels.ToImmutable(),
        };
    }

    private static void DrawLegendPixels(
        ImmutableArray<byte>.Builder pixels,
        int width,
        int height,
        int stride,
        ViewerOverlayModel model,
        double scaleX,
        double scaleY)
    {
        const int rowHeight = 14;
        var rows = model.Legend;
        var maxChars = rows.Max(static row => (row.Label?.Length ?? 0) + (row.Detail?.Length ?? 0) + 2);
        var boxWidth = Math.Min(width - 8, Math.Max(80, (maxChars * 5) + 20));
        var boxHeight = (rows.Length * rowHeight) + 8;
        var left = 4;
        var top = Math.Max(4, height - boxHeight - 4);
        var background = 0xD012161C;
        for (var y = top; y < Math.Min(height, top + boxHeight); y++)
        {
            for (var x = left; x < Math.Min(width, left + boxWidth); x++)
            {
                Blend(pixels, width, height, stride, x, y, background);
            }
        }

        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            var y = top + 4 + (index * rowHeight);
            var x = left + 4;
            if (row.Color is { } swatch)
            {
                for (var oy = 0; oy < 6; oy++)
                {
                    for (var ox = 0; ox < 6; ox++)
                    {
                        Blend(pixels, width, height, stride, x + ox, y + oy + 1, swatch);
                    }
                }

                x += 8;
            }

            var text = string.IsNullOrWhiteSpace(row.Detail) ? row.Label : row.Label + ": " + row.Detail;
            DrawTextBlock(pixels, width, height, stride, x, y, text, 0xFFE6EAF0);
        }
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
