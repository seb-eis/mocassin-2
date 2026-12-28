// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Numerics;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Deterministic CPU software projection backend rendering and capture behavior.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class Software2DRenderBackendTests
{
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
}
