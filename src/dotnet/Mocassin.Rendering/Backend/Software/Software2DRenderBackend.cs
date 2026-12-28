// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.

using System.Numerics;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;


namespace Mocassin.Rendering.Backend.Software;

/// <summary>
/// Deterministic CPU-only projected renderer used as the portable fallback and headless test backend.
/// </summary>
public sealed class Software2DRenderBackend : IRenderBackend
{
    private readonly object sync = new();
    private RenderSurface surface = new(1, 1, 1.0, RenderSurfacePlatform.Headless, true);
    private RenderBackendStatus status = RenderBackendStatus.Uninitialized;
    private RenderStatistics statistics = new(0, 0, 0, 0, 0);
    private long sequence;
    private bool rendering;
    private bool disposed;
    private Scene latestScene = EmptyScene();
    private Camera latestCamera = Camera.Default;

    /// <inheritdoc />
    public RenderBackendCapabilities Capabilities { get; } = new(
        "Software2D",
        "CPU 2D projection",
        "MOCASSIN",
        "1.0",
        4096,
        100_000,
        true,
        false);

    /// <inheritdoc />
    public RenderBackendStatus Status => status;

    /// <inheritdoc />
    public RenderStatistics Statistics => statistics;

    /// <inheritdoc />
    public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;

    /// <inheritdoc />
    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;

    /// <inheritdoc />
    public event EventHandler<RenderBackendLostEventArgs>? ContextLost
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public void Initialize(RenderSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ValidateSurface(surface);
            this.surface = surface;
            status = RenderBackendStatus.Ready;
        }

        StatusChanged?.Invoke(this, new RenderBackendStatusChangedEventArgs(
            RenderBackendStatus.Ready,
            "Software2D",
            "The deterministic CPU 2D projection renderer is ready.",
            false));
    }

    /// <inheritdoc />
    public void Resize(RenderSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            ValidateSurface(surface);
            this.surface = surface;
        }
    }

    /// <inheritdoc />
    public RenderFrameSubmission SubmitFrame(Scene scene, Camera camera, RenderFrameOptions options)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(options);

        RenderSurface frameSurface;
        bool dropHidden;
        bool dropBackpressure;
        bool dropDisposed;
        long frameSequence;
        lock (sync)
        {
            latestScene = scene;
            latestCamera = camera;
            frameSequence = ++sequence;
            dropDisposed = disposed;
            dropHidden = !disposed && !surface.IsVisible;
            dropBackpressure = !disposed && !dropHidden && rendering;
            if (disposed || dropHidden || dropBackpressure)
            {
                frameSurface = surface;
            }
            else
            {
                rendering = true;
                frameSurface = surface;
            }
        }

        if (dropDisposed)
        {
            return new RenderFrameSubmission(frameSequence, RenderFrameDisposition.DroppedDisposed, "The renderer is disposed.");
        }

        if (dropHidden)
        {
            Complete(frameSequence, frameSurface, RenderFrameStatus.DroppedHidden, null, "The render surface is hidden.");
            return new RenderFrameSubmission(frameSequence, RenderFrameDisposition.DroppedHidden, "The render surface is hidden.");
        }

        if (dropBackpressure)
        {
            Complete(frameSequence, frameSurface, RenderFrameStatus.DroppedBackpressure, null, "The renderer is busy.");
            return new RenderFrameSubmission(frameSequence, RenderFrameDisposition.DroppedBackpressure, "The renderer is busy.");
        }

        try
        {
            var image = Render(scene, camera, options, frameSurface.PixelWidth, frameSurface.PixelHeight);
            Complete(frameSequence, frameSurface, RenderFrameStatus.Presented, image, null);
            return new RenderFrameSubmission(frameSequence, RenderFrameDisposition.Accepted);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Complete(frameSequence, frameSurface, RenderFrameStatus.Failed, null, exception.Message);
            return new RenderFrameSubmission(frameSequence, RenderFrameDisposition.Accepted, exception.Message);
        }
        finally
        {
            lock (sync)
            {
                rendering = false;
            }
        }
    }

    /// <inheritdoc />
    public Task<RenderFrameImage> CaptureAsync(
        RenderCaptureRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.PixelWidth <= 0 || request.PixelHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Capture dimensions must be positive.");
        }

        if (request.PixelWidth > 8192 || request.PixelHeight > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Capture dimensions exceed the 8192 pixel limit.");
        }

        var options = new RenderFrameOptions(
            false,
            !request.TransparentBackground,
            request.Background,
            1);
        Scene scene;
        Camera camera;
        lock (sync)
        {
            scene = latestScene;
            camera = latestCamera;
        }

        return Task.FromResult(Render(scene, camera, options, request.PixelWidth, request.PixelHeight));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            rendering = false;
        }
    }

    private void Complete(
        long frameSequence,
        RenderSurface frameSurface,
        RenderFrameStatus frameStatus,
        RenderFrameImage? image,
        string? message)
    {
        if (disposed && frameStatus != RenderFrameStatus.Cancelled)
        {
            return;
        }

        if (status == RenderBackendStatus.Ready)
        {
            FrameCompleted?.Invoke(this, new RenderFrameCompletedEventArgs(
                frameSequence,
                frameSurface,
                frameStatus,
                image,
                message));
        }
    }

    private RenderFrameImage Render(Scene scene, Camera camera, RenderFrameOptions options, int width, int height)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        var clear = options.ClearBackground;
        if (clear)
        {
            var background = options.Background ?? new RenderColor(24, 27, 34);
            var b = ToByte(background.B, background.A);
            var g = ToByte(background.G, background.A);
            var r = ToByte(background.R, background.A);
            var a = background.A;
            for (var index = 0; index < pixels.Length; index += 4)
            {
                pixels[index] = b;
                pixels[index + 1] = g;
                pixels[index + 2] = r;
                pixels[index + 3] = a;
            }
        }

        var matrices = camera.GetMatrices(width / (float)height);
        var drawables = new List<Drawable>();
        var culled = 0;
        var instancesDrawn = 0;
        foreach (var node in scene.Nodes)
        {
            if (!node.IsVisible || node.Kind == SceneNodeKind.Label)
            {
                culled++;
                continue;
            }

            if (node.Instances is { } instances)
            {
                foreach (var item in instances.Instances)
                {
                    var world = Vector3.Transform(item.Translation, node.Transform.Matrix);
                    if (!TryProject(world, matrices, width, height, out var screen, out var depth))
                    {
                        culled++;
                        continue;
                    }

                    var scale = Math.Max(Math.Max(Math.Abs(item.Scale.X), Math.Abs(item.Scale.Y)), Math.Abs(item.Scale.Z));
                    var pixelRadius = Math.Max(1.5f, Math.Abs(depth) * 0f + scale * EstimateSphereRadius(height, camera, world, 1.0f));
                    drawables.Add(new Drawable(
                        depth,
                        DrawableKind.Disc,
                        screen,
                        Vector2.Zero,
                        pixelRadius,
                        item.Color ?? node.Material.Color,
                        node.Material.Opacity,
                        node.Kind));
                    instancesDrawn++;
                }
            }
            else
            {
                var center = node.Bounds.IsEmpty ? Vector3.Zero : node.Bounds.Center;
                var world = Vector3.Transform(center, node.Transform.Matrix);
                if (!TryProject(world, matrices, width, height, out var screen, out var depth))
                {
                    culled++;
                    continue;
                }

                var color = node.Material.Color;
                if (node.Kind is SceneNodeKind.Bond or SceneNodeKind.Arrow or SceneNodeKind.Cell or SceneNodeKind.Polygon)
                {
                    var half = node.Bounds.IsEmpty ? new Vector3(0.5f, 0f, 0f) : node.Bounds.Size * 0.5f;
                    var start = Vector3.Transform(center - (node.Bounds.IsEmpty ? Vector3.UnitX : Vector3.Normalize(half)), node.Transform.Matrix);
                    var end = Vector3.Transform(center + (node.Bounds.IsEmpty ? Vector3.UnitX : Vector3.Normalize(half)), node.Transform.Matrix);
                    if (TryProject(start, matrices, width, height, out var a, out var da) &&
                        TryProject(end, matrices, width, height, out var b, out var db))
                    {
                        drawables.Add(new Drawable(
                            (da + db) * 0.5f,
                            DrawableKind.Line,
                            a,
                            b,
                            Math.Max(1f, node.Material.Wireframe ? 1f : 2f),
                            color,
                            node.Material.Opacity,
                            node.Kind));
                        instancesDrawn++;
                    }
                    else
                    {
                        culled++;
                    }
                }
                else
                {
                    var pixelRadius = Math.Max(2f, EstimateSphereRadius(height, camera, world, Math.Max(1f, node.Bounds.Radius)));
                    drawables.Add(new Drawable(
                        depth,
                        DrawableKind.Disc,
                        screen,
                        Vector2.Zero,
                        pixelRadius,
                        color,
                        node.Material.Opacity,
                        node.Kind));
                    instancesDrawn++;
                }
            }
        }

        drawables.Sort(static (left, right) => right.Depth.CompareTo(left.Depth));
        foreach (var item in drawables)
        {
            if (item.Kind == DrawableKind.Disc)
            {
                DrawDisc(pixels, width, height, stride, item.Start, item.Radius, item.Color, item.Opacity);
            }
            else
            {
                DrawLine(pixels, width, height, stride, item.Start, item.End, item.Color, item.Opacity);
            }
        }

        var estimated = pixels.LongLength;
        statistics = new RenderStatistics(
            drawables.Count,
            instancesDrawn,
            culled,
            estimated,
            statistics.LastFrameMilliseconds);
        return new RenderFrameImage(width, height, stride, RenderPixelFormat.Bgra8888Premultiplied, [.. pixels]);
    }

    private static float EstimateSphereRadius(int height, Camera camera, Vector3 world, float radius)
    {
        var distance = Math.Max(Vector3.Distance(world, camera.Position), 0.1f);
        var fov = Math.Clamp(camera.FieldOfViewDegrees, 5.0, 120.0) * Math.PI / 180.0;
        var pixels = (float)(radius / distance * (height * 0.5) / Math.Tan(fov * 0.5));
        return Math.Clamp(pixels, 0.75f, height * 0.25f);
    }

    private static bool TryProject(
        Vector3 world,
        CameraMatrices matrices,
        int width,
        int height,
        out Vector2 screen,
        out float depth)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), matrices.ViewProjection);
        if (clip.W <= 1e-6f)
        {
            screen = default;
            depth = 0f;
            return false;
        }

        var ndc = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
        if (ndc.Z < -1.5f || ndc.Z > 1.5f || ndc.X < -2f || ndc.X > 2f || ndc.Y < -2f || ndc.Y > 2f)
        {
            screen = default;
            depth = 0f;
            return false;
        }

        screen = new Vector2((ndc.X * 0.5f + 0.5f) * width, (0.5f - ndc.Y * 0.5f) * height);
        depth = clip.W;
        return true;
    }

    private static void DrawDisc(
        byte[] pixels,
        int width,
        int height,
        int stride,
        Vector2 center,
        float radius,
        RenderColor color,
        float opacity)
    {
        var minX = Math.Max(0, (int)MathF.Floor(center.X - radius));
        var maxX = Math.Min(width - 1, (int)MathF.Ceiling(center.X + radius));
        var minY = Math.Max(0, (int)MathF.Floor(center.Y - radius));
        var maxY = Math.Min(height - 1, (int)MathF.Ceiling(center.Y + radius));
        var alpha = Math.Clamp(opacity, 0f, 1f) * (color.A / 255f);
        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                var dx = x + 0.5f - center.X;
                var dy = y + 0.5f - center.Y;
                var distance = MathF.Sqrt((dx * dx) + (dy * dy));
                if (distance > radius)
                {
                    continue;
                }

                var shade = 0.58f + (0.42f * (1f - Math.Clamp(distance / radius, 0f, 1f)));
                Blend(pixels, (y * stride) + (x * 4), color, alpha, shade);
            }
        }
    }

    private static void DrawLine(
        byte[] pixels,
        int width,
        int height,
        int stride,
        Vector2 start,
        Vector2 end,
        RenderColor color,
        float opacity)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var steps = (int)MathF.Ceiling(MathF.Max(MathF.Abs(dx), MathF.Abs(dy)));
        if (steps <= 0)
        {
            return;
        }

        var alpha = Math.Clamp(opacity, 0f, 1f) * (color.A / 255f);
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            var x = (int)MathF.Round(start.X + (dx * t));
            var y = (int)MathF.Round(start.Y + (dy * t));
            if (x < 0 || x >= width || y < 0 || y >= height)
            {
                continue;
            }

            Blend(pixels, (y * stride) + (x * 4), color, alpha, 1f);
        }
    }

    private static void Blend(byte[] pixels, int offset, RenderColor color, float alpha, float shade)
    {
        if (alpha <= 0f)
        {
            return;
        }

        var r = Math.Clamp((int)(color.R * shade), 0, 255) / 255f;
        var g = Math.Clamp((int)(color.G * shade), 0, 255) / 255f;
        var b = Math.Clamp((int)(color.B * shade), 0, 255) / 255f;
        var existingAlpha = pixels[offset + 3] / 255f;
        var outAlpha = alpha + (existingAlpha * (1f - alpha));
        if (outAlpha <= 0f)
        {
            return;
        }

        pixels[offset] = (byte)Math.Clamp((int)MathF.Round(((b * alpha) + ((pixels[offset] / 255f) * existingAlpha * (1f - alpha))) * 255f), 0, 255);
        pixels[offset + 1] = (byte)Math.Clamp((int)MathF.Round(((g * alpha) + ((pixels[offset + 1] / 255f) * existingAlpha * (1f - alpha))) * 255f), 0, 255);
        pixels[offset + 2] = (byte)Math.Clamp((int)MathF.Round(((r * alpha) + ((pixels[offset + 2] / 255f) * existingAlpha * (1f - alpha))) * 255f), 0, 255);
        pixels[offset + 3] = (byte)Math.Clamp((int)MathF.Round(outAlpha * 255f), 0, 255);
    }

    private static byte ToByte(byte component, byte alpha) =>
        (byte)Math.Clamp((component * alpha) / 255, 0, 255);

    private static Scene EmptyScene() => new()
    {
        Nodes = [],
        Box = new RenderBox(Vector3.Zero, Vector3.One, false, Matrix4x4.Identity),
        Lighting = Lighting.Default,
    };

    private static void ValidateSurface(RenderSurface surface)
    {
        if (surface.PixelWidth <= 0 || surface.PixelHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(surface), "Render surface dimensions must be positive.");
        }
    }

    private enum DrawableKind
    {
        Disc,
        Line,
    }

    private readonly record struct Drawable(
        float Depth,
        DrawableKind Kind,
        Vector2 Start,
        Vector2 End,
        float Radius,
        RenderColor Color,
        float Opacity,
        SceneNodeKind NodeKind);
}
