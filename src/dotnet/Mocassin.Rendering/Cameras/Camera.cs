// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Cameras;

/// <summary>
/// Immutable right-handed turntable camera in world Cartesian coordinates.
/// </summary>
/// <param name="Position">The camera position in world units.</param>
/// <param name="Target">The world point the camera looks at.</param>
/// <param name="Up">The preferred up direction; a non-unit or near-zero vector falls back to <see cref="Vector3.UnitY"/>.</param>
/// <param name="Projection">The projection mode.</param>
/// <param name="FieldOfViewDegrees">The vertical field of view in degrees for perspective and the framing angle for orthographic.</param>
/// <param name="NearPlane">The near clipping distance in world units.</param>
/// <param name="FarPlane">The far clipping distance in world units.</param>
/// <remarks>
/// The camera record has no mutable state and is safe to share between frames. Operations return new cameras
/// derived from the current position, target, and projection.
/// </remarks>
public sealed record Camera(
    Vector3 Position, Vector3 Target, Vector3 Up, ProjectionMode Projection,
    double FieldOfViewDegrees = 45.0, double NearPlane = 0.1, double FarPlane = 1000.0)
{
    /// <summary>
    /// Gets the default perspective camera looking down the negative Z axis from the origin.
    /// </summary>
    public static Camera Default { get; } = new(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY, ProjectionMode.Perspective);

    /// <summary>
    /// Builds the view, projection, combined view-projection, and inverse view-projection matrices for an aspect ratio.
    /// </summary>
    /// <param name="aspect">The viewport width divided by height; non-finite or non-positive values are treated as 1.</param>
    /// <returns>The camera matrices for the current camera state.</returns>
    public CameraMatrices GetMatrices(float aspect)
    {
        if (!float.IsFinite(aspect) || aspect <= 0f)
        {
            aspect = 1f;
        }

        var view = Matrix4x4.CreateLookAt(Position, Target, Up.LengthSquared() < 1e-8f ? Vector3.UnitY : Vector3.Normalize(Up));
        var projection = Projection == ProjectionMode.Perspective
            ? Matrix4x4.CreatePerspectiveFieldOfView((float)(FieldOfViewDegrees * Math.PI / 180.0), aspect, (float)NearPlane, (float)FarPlane)
            : Matrix4x4.CreateOrthographic(Math.Max(0.1f, (float)((Target - Position).Length() * Math.Tan(FieldOfViewDegrees * Math.PI / 360.0) * 2.0)), Math.Max(0.1f, (float)((Target - Position).Length() * Math.Tan(FieldOfViewDegrees * Math.PI / 360.0) * 2.0 / aspect)), (float)NearPlane, (float)FarPlane);
        var viewProjection = view * projection;
        Matrix4x4.Invert(viewProjection, out var inverse);
        return new CameraMatrices(view, projection, viewProjection, inverse);
    }

    /// <summary>
    /// Orbits the camera around its target.
    /// </summary>
    /// <param name="deltaYawDegrees">The yaw change in degrees around the world Y axis.</param>
    /// <param name="deltaPitchDegrees">The pitch change in degrees, clamped to approximately plus or minus 86 degrees.</param>
    /// <returns>The orbited camera.</returns>
    public Camera Orbit(float deltaYawDegrees, float deltaPitchDegrees)
    {
        var offset = Position - Target;
        var distance = offset.Length();
        if (distance < 1e-5f)
        {
            distance = 1f;
        }

        var yaw = MathF.Atan2(offset.X, offset.Z) + deltaYawDegrees * MathF.PI / 180f;
        var pitch = Math.Clamp(MathF.Asin(Math.Clamp(offset.Y / distance, -1f, 1f)) + deltaPitchDegrees * MathF.PI / 180f, -1.5f, 1.5f);
        var direction = new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
        return this with { Position = Target + direction * distance };
    }

    /// <summary>
    /// Pans the camera and its target together in the camera's right/up plane.
    /// </summary>
    /// <param name="deltaRight">The translation along the camera right vector in world units.</param>
    /// <param name="deltaUp">The translation along the camera up vector in world units.</param>
    /// <returns>The panned camera.</returns>
    public Camera Pan(float deltaRight, float deltaUp)
    {
        var forward = Vector3.Normalize(Target - Position);
        var right = Vector3.Normalize(Vector3.Cross(forward, Up.LengthSquared() < 1e-8f ? Vector3.UnitY : Up));
        var up = Vector3.Cross(right, forward);
        var shift = (right * deltaRight) + (up * deltaUp);
        return this with { Position = Position + shift, Target = Target + shift };
    }

    /// <summary>
    /// Dollies the camera toward or away from its target by an exponential wheel increment.
    /// </summary>
    /// <param name="wheelDelta">The wheel delta; positive values move closer and negative values move farther.</param>
    /// <returns>The dollied camera with distance scaled by <c>1.1^-wheelDelta</c>, clamped to a 0.1..10 factor.</returns>
    public Camera Dolly(float wheelDelta)
    {
        var offset = Position - Target;
        var scale = MathF.Pow(1.1f, -wheelDelta);
        return this with { Position = Target + (offset * Math.Clamp(scale, 0.1f, 10f)) };
    }

    /// <summary>
    /// Returns a copy of the camera with the requested projection mode.
    /// </summary>
    /// <param name="projection">The projection mode to apply.</param>
    /// <returns>The updated camera.</returns>
    public Camera WithProjection(ProjectionMode projection) => this with { Projection = projection };

    /// <summary>
    /// Frames an axis-aligned world bounds volume from a fixed diagonal viewpoint with a configurable margin.
    /// </summary>
    /// <param name="bounds">The world bounds to frame; an empty bounds leaves the camera unchanged.</param>
    /// <param name="aspect">The viewport aspect ratio used by the caller.</param>
    /// <param name="margin">The relative radius margin applied before fitting the bounding sphere.</param>
    /// <returns>A camera centered on the bounds and positioned to keep the volume in view.</returns>
    public Camera FrameBounds(Bounds3 bounds, float aspect, float margin = 0.15f)
    {
        if (bounds.IsEmpty)
        {
            return this;
        }

        var center = bounds.Center;
        var radius = Math.Max(bounds.Radius * (1f + margin), 0.1f);
        var fov = Math.Clamp(FieldOfViewDegrees, 5.0, 120.0) * Math.PI / 180.0;
        var distance = Math.Max(radius / MathF.Sin((float)fov * 0.5f), radius * 2f);
        var forward = Vector3.Normalize(Target - Position);
        if (forward.LengthSquared() < 1e-8f)
        {
            forward = -Vector3.UnitZ;
        }

        var direction = Vector3.Normalize(new Vector3(1f, 0.6f, 1f));
        return this with { Target = center, Position = center + direction * distance };
    }

    /// <summary>
    /// Builds a world-space picking ray from normalized device coordinates.
    /// </summary>
    /// <param name="ndcX">The horizontal normalized device coordinate in the range -1..1.</param>
    /// <param name="ndcY">The vertical normalized device coordinate in the range -1..1, positive up.</param>
    /// <param name="aspect">The viewport width divided by height.</param>
    /// <returns>A ray whose origin is on the near plane and whose direction is normalized toward the far plane.</returns>
    public Ray3 GetRay(float ndcX, float ndcY, float aspect)
    {
        var matrices = GetMatrices(aspect);
        Matrix4x4.Invert(matrices.View, out var inverseView);
        Matrix4x4.Invert(matrices.Projection, out var inverseProjection);
        var near = Vector4.Transform(new Vector4(ndcX, ndcY, -1f, 1f), inverseProjection);
        near /= near.W;
        var far = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), inverseProjection);
        far /= far.W;
        var nearWorld = Vector4.Transform(near, inverseView);
        var farWorld = Vector4.Transform(far, inverseView);
        var origin = new Vector3(nearWorld.X, nearWorld.Y, nearWorld.Z);
        var target = new Vector3(farWorld.X, farWorld.Y, farWorld.Z);
        return new Ray3(origin, Vector3.Normalize(target - origin));
    }
}
