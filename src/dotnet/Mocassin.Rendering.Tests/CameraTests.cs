// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Camera matrices, orbit/pan/zoom, framing, projection toggle, and rays.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CameraTests
{
    [Fact]
    public void ProjectionMatricesAreFiniteAndFiniteAspectIsClamped()
    {
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var perspective = camera.GetMatrices(16f / 9f);
        AssertFinite(perspective.View);
        AssertFinite(perspective.Projection);
        AssertFinite(perspective.ViewProjection);
        AssertFinite(perspective.InverseViewProjection);

        var orthographic = camera.WithProjection(ProjectionMode.Orthographic).GetMatrices(0f);
        AssertFinite(orthographic.Projection);
        Assert.NotEqual(perspective.Projection, orthographic.Projection);
    }

    [Fact]
    public void OrbitPanZoomAndFrameBoundsUpdateTheCameraAndPreserveTheTarget()
    {
        var camera = new Camera(new Vector3(5, 2, 5), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var orbited = camera.Orbit(20f, -10f);
        Assert.NotEqual(camera.Position, orbited.Position);
        Assert.Equal(camera.Target, orbited.Target);
        Assert.InRange(Vector3.Distance(camera.Position, camera.Target), Vector3.Distance(orbited.Position, orbited.Target) - 0.01f, Vector3.Distance(orbited.Position, orbited.Target) + 0.01f);

        var panned = camera.Pan(1f, 0.5f);
        Assert.NotEqual(camera.Target, panned.Target);
        Assert.Equal(Vector3.Distance(camera.Position, camera.Target), Vector3.Distance(panned.Position, panned.Target), 3);

        var zoomed = camera.Dolly(1f);
        Assert.True(Vector3.Distance(zoomed.Position, zoomed.Target) < Vector3.Distance(camera.Position, camera.Target));

        var bounds = new Bounds3(new Vector3(-2, -2, -2), new Vector3(2, 2, 2));
        var framed = camera.FrameBounds(bounds, 1.5f);
        Assert.Equal(bounds.Center, framed.Target);
        Assert.True(Vector3.Distance(framed.Position, framed.Target) > 5f);
    }

    [Fact]
    public void CenterRayPointsTowardTheTarget()
    {
        var camera = new Camera(new Vector3(0, 0, 8), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var ray = camera.GetRay(0f, 0f, 1f);
        Assert.True(ray.Direction.Z < -0.9f, $"ray direction was {ray.Direction}");
        var projected = camera.GetMatrices(1f);
        Assert.True(float.IsFinite(projected.ViewProjection.M11));
    }

    private static void AssertFinite(Matrix4x4 matrix)
    {
        Assert.True(float.IsFinite(matrix.M11) && float.IsFinite(matrix.M12) && float.IsFinite(matrix.M13) && float.IsFinite(matrix.M14));
        Assert.True(float.IsFinite(matrix.M21) && float.IsFinite(matrix.M22) && float.IsFinite(matrix.M23) && float.IsFinite(matrix.M24));
        Assert.True(float.IsFinite(matrix.M31) && float.IsFinite(matrix.M32) && float.IsFinite(matrix.M33) && float.IsFinite(matrix.M34));
        Assert.True(float.IsFinite(matrix.M41) && float.IsFinite(matrix.M42) && float.IsFinite(matrix.M43) && float.IsFinite(matrix.M44));
    }
}
