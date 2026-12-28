// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Numerics;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Backend.Software;

/// <summary>
/// Deterministic CPU projection renderer for the software 2D fallback.
/// Renders transformed mesh geometry, lit materials, instancing, wireframe overlays, and line primitives.
/// </summary>
/// <remarks>
/// Rendering runs per call into a fresh output buffer with no shared mutable state, so independent calls are
/// thread-safe as long as the scene, camera, and options are not mutated concurrently. Spheres are rasterized
/// analytically as screen-space discs; other meshes are projected and triangle-filled or line-stroked with a
/// depth buffer and premultiplied BGRA blending.
/// </remarks>
internal sealed class SoftwareProjectionRenderer
{
    private readonly byte[] pixels;
    private readonly float[] depths;
    private readonly int width;
    private readonly int height;
    private readonly int stride;
    private readonly Camera camera;
    private readonly CameraMatrices matrices;
    private readonly Matrix4x4 inverseView;
    private readonly Lighting lighting;

    private SoftwareProjectionRenderer(int width, int height, Camera camera, Lighting lighting, RenderColor? background, bool clear)
    {
        this.width = width;
        this.height = height;
        this.camera = camera;
        this.lighting = lighting ?? Lighting.Default;
        stride = width * 4;
        pixels = new byte[stride * height];
        depths = new float[width * height];
        Array.Fill(depths, float.PositiveInfinity);
        matrices = camera.GetMatrices(width / (float)height);
        Matrix4x4.Invert(matrices.View, out inverseView);
        if (clear)
        {
            var color = background ?? new RenderColor(24, 27, 34);
            var a = color.A;
            var b = Premultiply(color.B, a);
            var g = Premultiply(color.G, a);
            var r = Premultiply(color.R, a);
            for (var index = 0; index < pixels.Length; index += 4)
            {
                pixels[index] = b;
                pixels[index + 1] = g;
                pixels[index + 2] = r;
                pixels[index + 3] = a;
            }
        }
    }

    /// <summary>
    /// Renders one scene into a new premultiplied BGRA frame and reports deterministic statistics.
    /// </summary>
    /// <param name="scene">The immutable scene to render.</param>
    /// <param name="camera">The camera defining the view and projection.</param>
    /// <param name="options">Clear, background, and interaction options.</param>
    /// <param name="width">The output width in pixels.</param>
    /// <param name="height">The output height in pixels.</param>
    /// <returns>The rendered frame and per-frame statistics.</returns>
    public static SoftwareRenderOutput Render(
        Scene scene,
        Camera camera,
        RenderFrameOptions options,
        int width,
        int height)
    {
        var started = Stopwatch.GetTimestamp();
        var renderer = new SoftwareProjectionRenderer(width, height, camera, scene.Lighting, options.Background, options.ClearBackground);
        var nodes = 0;
        var culled = 0;
        var instances = 0;
        var uploaded = 0L;
        foreach (var node in scene.Nodes)
        {
            if (!node.IsVisible || node.Kind == SceneNodeKind.Label)
            {
                culled++;
                continue;
            }

            nodes++;
            uploaded += node.Mesh.Vertices.Length * 24L + node.Mesh.Indices.Length * 4L;
            if (node.Instances is { } buffer)
            {
                foreach (var instance in buffer.Instances)
                {
                    var transform = Matrix4x4.CreateScale(instance.Scale) *
                        Matrix4x4.CreateFromQuaternion(instance.Rotation) *
                        Matrix4x4.CreateTranslation(instance.Translation) *
                        node.Transform.Matrix;
                    renderer.DrawNode(node, transform, instance.Color ?? node.Material.Color);
                    instances++;
                }
            }
            else
            {
                renderer.DrawNode(node, node.Transform.Matrix, node.Material.Color);
                instances++;
            }
        }

        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var image = new RenderFrameImage(
            width,
            height,
            renderer.stride,
            RenderPixelFormat.Bgra8888Premultiplied,
            [.. renderer.pixels]);
        var statistics = new RenderStatistics(nodes, instances, culled, uploaded, elapsed)
        {
            FrameWidth = width,
            FrameHeight = height,
        };
        return new SoftwareRenderOutput(image, statistics);
    }

    private void DrawNode(SceneNode node, Matrix4x4 transform, RenderColor color)
    {
        if (node.Mesh.Kind is MeshKind.UnitSphere or MeshKind.ImpostorSphere)
        {
            if (node.Instances is null)
            {
                // The mesh sphere centre is transformed; its radius follows the largest local scale.
                var center = Vector3.Transform(node.Mesh.Bounds.Center, transform);
                var radiusWorld = Math.Max(
                    0.001f,
                    Math.Max(
                        Vector3.TransformNormal(Vector3.UnitX, transform).Length(),
                        Math.Max(
                            Vector3.TransformNormal(Vector3.UnitY, transform).Length(),
                            Vector3.TransformNormal(Vector3.UnitZ, transform).Length())));
                DrawSphere(center, radiusWorld, node, transform, color);
                return;
            }
        }

        DrawMesh(node, transform, color);
    }

    private void DrawSphere(Vector3 center, float radiusWorld, SceneNode node, Matrix4x4 transform, RenderColor color)
    {
        if (!TryProject(center, out var screen, out var depth))
        {
            return;
        }

        var radiusPixels = Math.Max(1.0f, EstimatePixelRadius(height, camera, center, radiusWorld));
        var minX = Math.Max(0, (int)MathF.Floor(screen.X - radiusPixels));
        var maxX = Math.Min(width - 1, (int)MathF.Ceiling(screen.X + radiusPixels));
        var minY = Math.Max(0, (int)MathF.Floor(screen.Y - radiusPixels));
        var maxY = Math.Min(height - 1, (int)MathF.Ceiling(screen.Y + radiusPixels));
        var alpha = Math.Clamp(node.Material.Opacity, 0f, 1f) * (color.A / 255f);
        if (alpha <= 0f)
        {
            return;
        }

        var wireframe = node.Material.Wireframe;
        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                var dx = (x + 0.5f - screen.X) / radiusPixels;
                var dy = (y + 0.5f - screen.Y) / radiusPixels;
                var r2 = dx * dx + dy * dy;
                if (r2 > 1f)
                {
                    continue;
                }

                if (wireframe && MathF.Abs(r2 - 0.85f) > 0.12f)
                {
                    continue;
                }

                var viewNormal = new Vector3(dx, -dy, MathF.Sqrt(MathF.Max(0f, 1f - r2)));
                var worldNormal = Vector3.TransformNormal(viewNormal, inverseView);
                if (worldNormal.LengthSquared() > 1e-8f)
                {
                    worldNormal = Vector3.Normalize(worldNormal);
                }

                var lit = Shade(color, node.Material, worldNormal, center - (worldNormal * radiusWorld));
                var pixelDepth = depth - (MathF.Sqrt(MathF.Max(0f, 1f - r2)) * radiusWorld);
                BlendPixel(x, y, pixelDepth, lit, alpha);
            }
        }
    }

    private void DrawMesh(SceneNode node, Matrix4x4 transform, RenderColor color)
    {
        var mesh = node.Mesh;
        if (mesh.Vertices.IsDefaultOrEmpty || mesh.Indices.IsDefaultOrEmpty)
        {
            return;
        }

        var vertices = new ProjectedVertex[mesh.Vertices.Length];
        for (var index = 0; index < mesh.Vertices.Length; index++)
        {
            var source = mesh.Vertices[index];
            var position = Vector3.Transform(source.Position, transform);
            var normal = Vector3.TransformNormal(source.Normal, transform);
            if (normal.LengthSquared() > 1e-8f)
            {
                normal = Vector3.Normalize(normal);
            }
            else
            {
                normal = Vector3.UnitY;
            }

            if (!TryProject(position, out var screen, out var depth))
            {
                vertices[index] = new ProjectedVertex(position, normal, screen, depth, false);
                continue;
            }

            vertices[index] = new ProjectedVertex(position, normal, screen, depth, true);
        }

        if (mesh.Kind == MeshKind.LineSegment || mesh.Indices.Length == 2)
        {
            for (var index = 0; index + 1 < mesh.Indices.Length; index += 2)
            {
                var a = vertices[mesh.Indices[index]];
                var b = vertices[mesh.Indices[index + 1]];
                if (!a.Visible || !b.Visible)
                {
                    continue;
                }

                var normal = a.Normal + b.Normal;
                if (normal.LengthSquared() > 1e-8f)
                {
                    normal = Vector3.Normalize(normal);
                }

                var lit = Shade(color, node.Material, normal, (a.Position + b.Position) * 0.5f);
                DrawLine(a.Screen, a.Depth, b.Screen, b.Depth, lit, node.Material.Opacity * (color.A / 255f));
            }

            return;
        }

        for (var index = 0; index + 2 < mesh.Indices.Length; index += 3)
        {
            var a = vertices[mesh.Indices[index]];
            var b = vertices[mesh.Indices[index + 1]];
            var c = vertices[mesh.Indices[index + 2]];
            if (!a.Visible || !b.Visible || !c.Visible)
            {
                continue;
            }

            var edge1 = b.Position - a.Position;
            var edge2 = c.Position - a.Position;
            var normal = Vector3.Cross(edge1, edge2);
            if (normal.LengthSquared() > 1e-8f)
            {
                normal = Vector3.Normalize(normal);
            }
            else
            {
                normal = a.Normal;
            }

            var lit = Shade(color, node.Material, normal, (a.Position + b.Position + c.Position) / 3f);
            if (node.Material.Wireframe)
            {
                DrawLine(a.Screen, a.Depth, b.Screen, b.Depth, lit, node.Material.Opacity * (color.A / 255f));
                DrawLine(b.Screen, b.Depth, c.Screen, c.Depth, lit, node.Material.Opacity * (color.A / 255f));
                DrawLine(c.Screen, c.Depth, a.Screen, a.Depth, lit, node.Material.Opacity * (color.A / 255f));
            }
            else
            {
                FillTriangle(a, b, c, lit, node.Material.Opacity * (color.A / 255f));
            }
        }
    }

    private void FillTriangle(ProjectedVertex a, ProjectedVertex b, ProjectedVertex c, Color3 color, float alpha)
    {
        if (alpha <= 0f)
        {
            return;
        }

        var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Screen.X, MathF.Min(b.Screen.X, c.Screen.X))));
        var maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(a.Screen.X, MathF.Max(b.Screen.X, c.Screen.X))));
        var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Screen.Y, MathF.Min(b.Screen.Y, c.Screen.Y))));
        var maxY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(a.Screen.Y, MathF.Max(b.Screen.Y, c.Screen.Y))));
        var area = Edge(a.Screen, b.Screen, c.Screen);
        if (MathF.Abs(area) < 1e-5f)
        {
            return;
        }

        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                var point = new Vector2(x + 0.5f, y + 0.5f);
                var w0 = Edge(b.Screen, c.Screen, point) / area;
                var w1 = Edge(c.Screen, a.Screen, point) / area;
                var w2 = Edge(a.Screen, b.Screen, point) / area;
                if (w0 < 0f || w1 < 0f || w2 < 0f)
                {
                    continue;
                }

                var depth = (a.Depth * w0) + (b.Depth * w1) + (c.Depth * w2);
                BlendPixel(x, y, depth, color, alpha);
            }
        }
    }

    private void DrawLine(Vector2 start, float depthA, Vector2 end, float depthB, Color3 color, float alpha)
    {
        if (alpha <= 0f)
        {
            return;
        }

        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var steps = (int)MathF.Ceiling(MathF.Max(MathF.Abs(dx), MathF.Abs(dy)));
        if (steps <= 0)
        {
            BlendPixel((int)MathF.Round(start.X), (int)MathF.Round(start.Y), depthA, color, alpha);
            return;
        }

        for (var index = 0; index <= steps; index++)
        {
            var t = index / (float)steps;
            var x = (int)MathF.Round(start.X + (dx * t));
            var y = (int)MathF.Round(start.Y + (dy * t));
            BlendPixel(x, y, depthA + ((depthB - depthA) * t), color, alpha);
        }
    }

    private void BlendPixel(int x, int y, float depth, Color3 color, float alpha)
    {
        if (x < 0 || y < 0 || x >= width || y >= height || alpha <= 0f)
        {
            return;
        }

        var zIndex = (y * width) + x;
        if (depth > depths[zIndex] + 1e-4f)
        {
            return;
        }

        if (alpha >= 0.999f || depth < depths[zIndex] - 1e-4f)
        {
            depths[zIndex] = depth;
        }

        var offset = (y * stride) + (x * 4);
        var a = Math.Clamp(alpha, 0f, 1f);
        var outAlpha = a + ((pixels[offset + 3] / 255f) * (1f - a));
        if (outAlpha <= 0f)
        {
            return;
        }

        var r = Math.Clamp(color.R, 0f, 1f);
        var g = Math.Clamp(color.G, 0f, 1f);
        var b = Math.Clamp(color.B, 0f, 1f);
        pixels[offset] = (byte)Math.Clamp((int)MathF.Round(((b * a) + ((pixels[offset] / 255f) * (pixels[offset + 3] / 255f) * (1f - a))) * 255f), 0, 255);
        pixels[offset + 1] = (byte)Math.Clamp((int)MathF.Round(((g * a) + ((pixels[offset + 1] / 255f) * (pixels[offset + 3] / 255f) * (1f - a))) * 255f), 0, 255);
        pixels[offset + 2] = (byte)Math.Clamp((int)MathF.Round(((r * a) + ((pixels[offset + 2] / 255f) * (pixels[offset + 3] / 255f) * (1f - a))) * 255f), 0, 255);
        pixels[offset + 3] = (byte)Math.Clamp((int)MathF.Round(outAlpha * 255f), 0, 255);
    }

    private Color3 Shade(RenderColor material, Material surface, Vector3 normal, Vector3 worldPosition)
    {
        var baseColor = new Color3(material.R / 255f, material.G / 255f, material.B / 255f);
        if (surface.Unlit)
        {
            return baseColor;
        }

        var ambient = new Color3(lighting.Ambient.R / 255f, lighting.Ambient.G / 255f, lighting.Ambient.B / 255f);
        var diffuse = new Color3(ambient.R * baseColor.R, ambient.G * baseColor.G, ambient.B * baseColor.B);
        foreach (var light in lighting.Directional)
        {
            var direction = light.Direction.LengthSquared() > 1e-8f ? Vector3.Normalize(light.Direction) : -Vector3.UnitZ;
            var amount = MathF.Max(0f, Vector3.Dot(normal, -direction)) * light.Intensity;
            diffuse = new Color3(
                diffuse.R + (baseColor.R * (light.Color.R / 255f) * amount),
                diffuse.G + (baseColor.G * (light.Color.G / 255f) * amount),
                diffuse.B + (baseColor.B * (light.Color.B / 255f) * amount));
        }

        foreach (var light in lighting.Point)
        {
            var toLight = light.Position - worldPosition;
            var distance = toLight.Length();
            if (distance <= 1e-5f || distance > light.Range)
            {
                continue;
            }

            var direction = toLight / distance;
            var attenuation = MathF.Max(0f, 1f - (distance / light.Range));
            var amount = MathF.Max(0f, Vector3.Dot(normal, direction)) * light.Intensity * attenuation;
            diffuse = new Color3(
                diffuse.R + (baseColor.R * (light.Color.R / 255f) * amount),
                diffuse.G + (baseColor.G * (light.Color.G / 255f) * amount),
                diffuse.B + (baseColor.B * (light.Color.B / 255f) * amount));
        }

        var roughness = Math.Clamp(surface.Roughness, 0f, 1f);
        var metallic = Math.Clamp(surface.Metallic, 0f, 1f);
        var shininess = 4f + ((1f - roughness) * 60f);
        var specular = (1f - roughness) * 0.35f;
        var specularColor = new Color3(
            specular * ((baseColor.R * metallic) + (0.35f * (1f - metallic))),
            specular * ((baseColor.G * metallic) + (0.35f * (1f - metallic))),
            specular * ((baseColor.B * metallic) + (0.35f * (1f - metallic))));
        foreach (var light in lighting.Directional)
        {
            var direction = light.Direction.LengthSquared() > 1e-8f ? Vector3.Normalize(light.Direction) : -Vector3.UnitZ;
            var viewDirection = Vector3.Normalize(camera.Position - worldPosition);
            var halfVector = Vector3.Normalize(-direction + viewDirection);
            var highlight = MathF.Pow(MathF.Max(0f, Vector3.Dot(normal, halfVector)), shininess) * light.Intensity;
            diffuse = new Color3(
                diffuse.R + (specularColor.R * highlight * (light.Color.R / 255f)),
                diffuse.G + (specularColor.G * highlight * (light.Color.G / 255f)),
                diffuse.B + (specularColor.B * highlight * (light.Color.B / 255f)));
        }

        return new Color3(Math.Clamp(diffuse.R, 0f, 1f), Math.Clamp(diffuse.G, 0f, 1f), Math.Clamp(diffuse.B, 0f, 1f));
    }

    private bool TryProject(Vector3 world, out Vector2 screen, out float depth)
    {
        var viewPosition = Vector3.Transform(world, matrices.View);
        var viewDepth = -viewPosition.Z;
        if (viewDepth <= 0f || viewDepth > camera.FarPlane)
        {
            screen = default;
            depth = 0f;
            return false;
        }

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
        depth = viewDepth;
        return true;
    }

    private static float EstimatePixelRadius(int height, Camera camera, Vector3 world, float radius)
    {
        var distance = Math.Max(Vector3.Distance(world, camera.Position), 0.1f);
        var fov = Math.Clamp(camera.FieldOfViewDegrees, 5.0, 120.0) * Math.PI / 180.0;
        var pixels = (float)(radius / distance * (height * 0.5) / Math.Tan(fov * 0.5));
        return Math.Clamp(pixels, 0.75f, height * 0.25f);
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 c) =>
        ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));

    private static byte Premultiply(byte component, byte alpha) =>
        (byte)Math.Clamp((component * alpha) / 255, 0, 255);

    /// <summary>
    /// One transformed vertex after projection into screen coordinates and view depth.
    /// </summary>
    private readonly record struct ProjectedVertex(Vector3 Position, Vector3 Normal, Vector2 Screen, float Depth, bool Visible);

    /// <summary>
    /// Linear RGB color in the range 0..1 used during shading.
    /// </summary>
    private readonly record struct Color3(float R, float G, float B);
}

/// <summary>
/// Result of one deterministic software render.
/// </summary>
/// <param name="Image">The rendered premultiplied BGRA frame.</param>
/// <param name="Statistics">The deterministic draw, cull, upload, and timing statistics.</param>
internal sealed record SoftwareRenderOutput(RenderFrameImage Image, RenderStatistics Statistics);
