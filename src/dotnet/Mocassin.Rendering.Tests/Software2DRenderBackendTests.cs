// SPDX-License-Identifier: MIT

using System.Numerics;
using System.Security.Cryptography;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Deterministic CPU software projection backend rendering, geometry/transforms, materials, and capture behavior.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class Software2DRenderBackendTests
{
    private static readonly Camera defaultCamera = new(
        new Vector3(0, 0, 8),
        Vector3.Zero,
        Vector3.UnitY,
        ProjectionMode.Perspective);

    [Fact]
    public void CapabilitiesReportDeferredEffectsUnsupportedAndInstancingSupported()
    {
        using var backend = new Software2DRenderBackend();
        Assert.Equal("Software2D", backend.Capabilities.ApiName);
        Assert.True(backend.Capabilities.SupportsInstancing);
        Assert.False(backend.Capabilities.SupportsMsaa);
        Assert.False(backend.Capabilities.SupportsFxaa);
        Assert.False(backend.Capabilities.SupportsSsao);
    }

    [Fact]
    public async Task CapturesDeterministicOpaqueAndTransparentFrames()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(96, 64, 1.0, RenderSurfacePlatform.Headless, true));
        var scene = CreateScene();
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var first = await backend.CaptureAsync(new RenderCaptureRequest(96, 64, false, null));
        var second = await backend.CaptureAsync(new RenderCaptureRequest(96, 64, false, null));
        Assert.Equal(first.Pixels.ToArray(), second.Pixels.ToArray());
        Assert.Equal(96, first.Width);
        Assert.Equal(64, first.Height);
        Assert.Equal(96 * 4, first.Stride);
        Assert.NotEmpty(first.Pixels);
        var opaque = await backend.CaptureAsync(new RenderCaptureRequest(32, 24, false, null));
        Assert.Contains(opaque.Pixels.ToArray(), static value => value != 0);
        var transparent = await backend.CaptureAsync(new RenderCaptureRequest(32, 24, true, null));
        Assert.Equal(0, transparent.Pixels[3]);
        var hash = Convert.ToHexString(SHA256.HashData(first.Pixels.AsSpan()));
        Assert.False(string.IsNullOrWhiteSpace(hash));

        backend.Resize(new RenderSurface(48, 32, 1.5, RenderSurfacePlatform.Headless, true));
        var submission = backend.SubmitFrame(
            scene,
            camera,
            new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.Accepted, submission.Disposition);
    }

    [Fact]
    public async Task InvalidSurfaceAndCaptureDimensionsAreRejected()
    {
        using var backend = new Software2DRenderBackend();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            backend.Initialize(new RenderSurface(0, 10, 1, RenderSurfacePlatform.Headless, true)));
        backend.Initialize(new RenderSurface(10, 10, 1, RenderSurfacePlatform.Headless, true));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.CaptureAsync(new RenderCaptureRequest(0, 10, false, null)));
    }

    [Fact]
    public async Task NonInstancedPrimitivesHonorSceneTransformAndProjectedEndpoints()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(160, 120, 1, RenderSurfacePlatform.Headless, true));
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4f);
        var transform = Transform.FromTranslationRotationScale(
            new Vector3(0.5f, 0, 0),
            rotation,
            new Vector3(3f, 0.35f, 0.35f));
        var scene = SceneWith(new SceneNode
        {
            NodeId = "bond",
            Kind = SceneNodeKind.Bond,
            Transform = transform,
            Mesh = MeshFactory.Create(MeshKind.UnitCylinder, 1),
            Material = new Material(new RenderColor(240, 80, 60)),
            Bounds = new Bounds3(new Vector3(-3, -1, -1), new Vector3(3, 1, 1)),
            Tag = new SceneTag("pair", Guid.NewGuid()),
        });
        var image = await RenderAsync(backend, scene, 160, 120);
        var start = Vector3.Transform(new Vector3(-0.5f, 0, 0), transform.Matrix);
        var end = Vector3.Transform(new Vector3(0.5f, 0, 0), transform.Matrix);
        var startPixel = Project(defaultCamera, start, 160, 120);
        var endPixel = Project(defaultCamera, end, 160, 120);
        Assert.True(HasColoredNear(image, startPixel, 3), "The transformed segment start endpoint was not rendered.");
        Assert.True(HasColoredNear(image, endPixel, 3), "The transformed segment end endpoint was not rendered.");
        var unrelated = Project(defaultCamera, new Vector3(-1f, 1f, 0), 160, 120);
        Assert.False(HasColoredNear(image, unrelated, 2), "The old bounds-normalized line geometry was drawn.");
    }

    [Fact]
    public async Task InstancedMeshesHonorPerInstanceRotationScaleAndColor()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(160, 120, 1, RenderSurfacePlatform.Headless, true));
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 3f);
        var mesh = MeshFactory.Create(MeshKind.UnitCylinder, 1);
        var instances = new InstanceBuffer(
            mesh.Key,
            [
                new InstanceTransform(
                    new Vector3(-1.6f, 0, 0),
                    rotation,
                    new Vector3(1.4f, 0.28f, 0.28f),
                    new RenderColor(240, 70, 60)),
                new InstanceTransform(
                    new Vector3(1.6f, 0, 0),
                    Quaternion.Identity,
                    new Vector3(1.4f, 0.28f, 0.28f),
                    new RenderColor(60, 190, 90)),
            ]);
        var scene = SceneWith(new SceneNode
        {
            NodeId = "instanced",
            Kind = SceneNodeKind.Bond,
            Mesh = mesh,
            Instances = instances,
            Material = new Material(new RenderColor(255, 255, 255)),
            Bounds = new Bounds3(-Vector3.One, Vector3.One),
            Tag = new SceneTag("pair", Guid.NewGuid()),
        });
        var image = await RenderAsync(backend, scene, 160, 120);
        var firstStart = Vector3.Transform(new Vector3(-0.7f, 0, 0), Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(-1.6f, 0, 0));
        var firstEnd = Vector3.Transform(new Vector3(0.7f, 0, 0), Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(-1.6f, 0, 0));
        Assert.True(HasColorNear(image, Project(defaultCamera, firstStart, 160, 120), 4, static (b, g, r) => r > g + 40));
        Assert.True(HasColorNear(image, Project(defaultCamera, firstEnd, 160, 120), 4, static (b, g, r) => r > g + 40));
        Assert.True(HasColorNear(image, Project(defaultCamera, new Vector3(1.6f, 0, 0), 160, 120), 4, static (b, g, r) => g > r + 40));
    }

    [Fact]
    public async Task EveryMeshKindRasterizesGeometry()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(80, 60, 1, RenderSurfacePlatform.Headless, true));
        foreach (var kind in Enum.GetValues<MeshKind>())
        {
            var mesh = MeshFactory.Create(kind, 1);
            var scene = SceneWith(new SceneNode
            {
                NodeId = kind.ToString(),
                Kind = kind == MeshKind.LineSegment ? SceneNodeKind.Cell : SceneNodeKind.Polygon,
                Mesh = mesh,
                Transform = Transform.FromTranslationRotationScale(Vector3.Zero, Quaternion.Identity, new Vector3(3f)),
                Material = new Material(new RenderColor(120, 200, 160)),
                Bounds = new Bounds3(-Vector3.One, Vector3.One),
            });
            var image = await RenderAsync(backend, scene, 80, 60);
            Assert.True(CountNonBackground(image) > 0, $"{kind} produced no rasterized pixels.");
        }
    }

    [Fact]
    public async Task LightingMaterialRoughnessMetallicWireframeOpacityAndUnlitChangePixels()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(96, 80, 1, RenderSurfacePlatform.Headless, true));
        var node = new SceneNode
        {
            NodeId = "atom",
            Kind = SceneNodeKind.Atom,
            Mesh = MeshFactory.Create(MeshKind.UnitSphere, 2),
            Transform = Transform.FromTranslationRotationScale(Vector3.Zero, Quaternion.Identity, new Vector3(1.8f)),
            Material = new Material(new RenderColor(190, 120, 70), Roughness: 0.2f, Metallic: 0f, Opacity: 1f),
            Bounds = new Bounds3(-Vector3.One, Vector3.One),
        };
        var baseScene = SceneWith(node);
        var baseImage = await RenderAsync(backend, baseScene, 96, 80);

        var differentLighting = WithLighting(baseScene, new Lighting(
            [new DirectionalLight(Vector3.Normalize(new Vector3(1, 1, 1)), new RenderColor(255, 240, 220), 1.7f)],
            [],
            new RenderColor(80, 60, 40)));
        AssertPixelsDiffer(baseImage, await RenderAsync(backend, differentLighting, 96, 80), "lighting");

        var glossy = SceneWith(WithMaterial(node, node.Material with { Roughness = 0.02f }));
        var matte = SceneWith(WithMaterial(node, node.Material with { Roughness = 0.98f }));
        AssertPixelsDiffer(
            await RenderAsync(backend, glossy, 96, 80),
            await RenderAsync(backend, matte, 96, 80),
            "roughness");

        var dielectric = SceneWith(WithMaterial(node, node.Material with { Metallic = 0f }));
        var metal = SceneWith(WithMaterial(node, node.Material with { Metallic = 1f }));
        AssertPixelsDiffer(
            await RenderAsync(backend, dielectric, 96, 80),
            await RenderAsync(backend, metal, 96, 80),
            "metallic");

        var solid = SceneWith(WithMaterial(node, node.Material with { Wireframe = false }));
        var wire = SceneWith(WithMaterial(node, node.Material with { Wireframe = true }));
        AssertPixelsDiffer(
            await RenderAsync(backend, solid, 96, 80),
            await RenderAsync(backend, wire, 96, 80),
            "wireframe");

        var opaque = SceneWith(WithMaterial(node, node.Material with { Opacity = 1f }));
        var translucent = SceneWith(WithMaterial(node, node.Material with { Opacity = 0.25f }));
        AssertPixelsDiffer(
            await RenderAsync(backend, opaque, 96, 80),
            await RenderAsync(backend, translucent, 96, 80),
            "opacity");

        var lit = SceneWith(WithMaterial(node, node.Material with { Unlit = false }));
        var unlit = SceneWith(WithMaterial(node, node.Material with { Unlit = true }));
        AssertPixelsDiffer(
            await RenderAsync(backend, lit, 96, 80),
            await RenderAsync(backend, unlit, 96, 80),
            "unlit");
    }

    internal static RenderScene CreateScene()
    {
        var node = new SceneNode
        {
            NodeId = "atom:0",
            Kind = SceneNodeKind.Atom,
            Transform = new Transform(Matrix4x4.Identity),
            Mesh = MeshFactory.Create(MeshKind.UnitSphere),
            Material = new Material(new RenderColor(180, 120, 80)),
            Tag = new SceneTag("cellSite", Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f")),
            Category = "Atom",
            Bounds = new Bounds3(-Vector3.One, Vector3.One),
        };
        return new RenderScene
        {
            Nodes = [node],
            Box = new RenderBox(new Vector3(-1), new Vector3(1), true, Matrix4x4.Identity),
            Lighting = Lighting.Default,
        };
    }

    private static RenderScene SceneWith(SceneNode node) => new()
    {
        Nodes = [node],
        Box = new RenderBox(new Vector3(-3), new Vector3(3), true, Matrix4x4.Identity),
        Lighting = Lighting.Default,
    };

    private static async Task<RenderFrameImage> RenderAsync(
        Software2DRenderBackend backend,
        RenderScene scene,
        int width,
        int height)
    {
        backend.SubmitFrame(scene, defaultCamera, new RenderFrameOptions(false, true, new RenderColor(24, 27, 34), 1));
        return await backend.CaptureAsync(new RenderCaptureRequest(width, height, false, new RenderColor(24, 27, 34)));
    }

    private static Vector2 Project(Camera camera, Vector3 world, int width, int height)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), camera.GetMatrices(width / (float)height).ViewProjection);
        var ndc = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
        return new Vector2((ndc.X * 0.5f + 0.5f) * width, (0.5f - ndc.Y * 0.5f) * height);
    }

    private static bool HasColoredNear(RenderFrameImage image, Vector2 point, int radius) =>
        HasColorNear(image, point, radius, static (b, g, r) => Math.Abs(b - 34) > 8 || Math.Abs(g - 27) > 8 || Math.Abs(r - 24) > 8);

    private static bool HasColorNear(
        RenderFrameImage image,
        Vector2 point,
        int radius,
        Func<byte, byte, byte, bool> predicate)
    {
        for (var y = Math.Max(0, (int)point.Y - radius); y <= Math.Min(image.Height - 1, (int)point.Y + radius); y++)
        {
            for (var x = Math.Max(0, (int)point.X - radius); x <= Math.Min(image.Width - 1, (int)point.X + radius); x++)
            {
                var offset = (y * image.Stride) + (x * 4);
                if (predicate(image.Pixels[offset], image.Pixels[offset + 1], image.Pixels[offset + 2]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static int CountNonBackground(RenderFrameImage image)
    {
        var count = 0;
        for (var index = 0; index + 3 < image.Pixels.Length; index += 4)
        {
            if (image.Pixels[index] != 24 || image.Pixels[index + 1] != 27 || image.Pixels[index + 2] != 34)
            {
                count++;
            }
        }

        return count;
    }

    private static void AssertPixelsDiffer(RenderFrameImage left, RenderFrameImage right, string label) =>
        Assert.False(left.Pixels.SequenceEqual(right.Pixels), $"Changing {label} did not change rendered pixels.");

    private static SceneNode WithMaterial(SceneNode node, Material material) => new()
    {
        NodeId = node.NodeId,
        Kind = node.Kind,
        Transform = node.Transform,
        Mesh = node.Mesh,
        Material = material,
        Tag = node.Tag,
        IsVisible = node.IsVisible,
        IsPickable = node.IsPickable,
        Instances = node.Instances,
        Category = node.Category,
        Bounds = node.Bounds,
    };

    private static RenderScene WithLighting(RenderScene scene, Lighting lighting) => new()
    {
        Nodes = scene.Nodes,
        Box = scene.Box,
        Lighting = lighting,
        Guides = scene.Guides,
        Labels = scene.Labels,
        VisibleCategories = scene.VisibleCategories,
    };
}
