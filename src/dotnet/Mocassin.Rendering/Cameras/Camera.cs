// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Numerics;
using Mocassin.Rendering.Scenes;
namespace Mocassin.Rendering.Cameras;

/// <summary>Camera.</summary>
public sealed record Camera(
    Vector3 Position, Vector3 Target, Vector3 Up, ProjectionMode Projection,
    double FieldOfViewDegrees = 45.0, double NearPlane = 0.1, double FarPlane = 1000.0)
{
    /// <summary>Default.</summary>
    public static Camera Default { get; } = new(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY, ProjectionMode.Perspective);

    /// <summary>GetMatrices.</summary>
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

    /// <summary>Orbit.</summary>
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

    /// <summary>Pan.</summary>
    public Camera Pan(float deltaRight, float deltaUp)
    {
        var forward = Vector3.Normalize(Target - Position);
        var right = Vector3.Normalize(Vector3.Cross(forward, Up.LengthSquared() < 1e-8f ? Vector3.UnitY : Up));
        var up = Vector3.Cross(right, forward);
        var shift = (right * deltaRight) + (up * deltaUp);
        return this with { Position = Position + shift, Target = Target + shift };
    }

    /// <summary>Dolly.</summary>
    public Camera Dolly(float wheelDelta)
    {
        var offset = Position - Target;
        var scale = MathF.Pow(1.1f, -wheelDelta);
        return this with { Position = Target + (offset * Math.Clamp(scale, 0.1f, 10f)) };
    }

    /// <summary>WithProjection.</summary>
    public Camera WithProjection(ProjectionMode projection) => this with { Projection = projection };

    /// <summary>FrameBounds.</summary>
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

    /// <summary>GetRay.</summary>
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
