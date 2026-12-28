// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Numerics;
using Mocassin.Core.Model;
using Mocassin.Rendering.Cameras;

namespace Mocassin.App.ViewModels.Viewer.Settings;

/// <summary>
/// Converts persisted Core camera settings to and from the rendering camera contract.
/// </summary>
internal static class ViewerCameraMapper
{
    /// <summary>
    /// Creates the render camera, or null when the persisted placeholder is unchanged or invalid.
    /// </summary>
    public static Camera? TryCreate(CameraSettings? settings)
    {
        if (settings is null)
        {
            return null;
        }

        if (IsPlaceholderDefault(settings))
        {
            return null;
        }

        if (!TryVector(settings.Position, out var position) ||
            !TryVector(settings.Target, out var target) ||
            !TryVector(settings.Up, out var up) ||
            Vector3.DistanceSquared(position, target) < 1e-10f ||
            up.LengthSquared() < 1e-10f)
        {
            return null;
        }

        var fov = double.IsFinite(settings.FieldOfViewDegrees) ? Math.Clamp(settings.FieldOfViewDegrees, 5.0, 120.0) : 45.0;
        var near = double.IsFinite(settings.NearPlane) && settings.NearPlane > 0 ? settings.NearPlane : 0.1;
        var far = double.IsFinite(settings.FarPlane) && settings.FarPlane > near ? settings.FarPlane : 1000.0;
        return new Camera(
            position,
            target,
            up,
            settings.Projection == CameraProjection.Orthographic
                ? ProjectionMode.Orthographic
                : ProjectionMode.Perspective,
            fov,
            near,
            far);
    }

    /// <summary>
    /// Converts a render camera to persisted project settings.
    /// </summary>
    public static CameraSettings ToSettings(Camera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        return new CameraSettings(
            [camera.Position.X, camera.Position.Y, camera.Position.Z],
            [camera.Target.X, camera.Target.Y, camera.Target.Z],
            [camera.Up.X, camera.Up.Y, camera.Up.Z],
            camera.Projection == ProjectionMode.Orthographic
                ? CameraProjection.Orthographic
                : CameraProjection.Perspective,
            camera.FieldOfViewDegrees,
            camera.NearPlane,
            camera.FarPlane);
    }

    /// <summary>
    /// Determines whether persisted settings are the shipped placeholder.
    /// </summary>
    public static bool IsPlaceholderDefault(CameraSettings settings) =>
        settings.Position.Length == 3 &&
        settings.Target.Length == 3 &&
        settings.Position[0] == 0 && settings.Position[1] == 0 && settings.Position[2] == 0 &&
        settings.Target[0] == 0 && settings.Target[1] == 0 && settings.Target[2] == -1 &&
        settings.Up.Length == 3 &&
        settings.Up[0] == 0 && settings.Up[1] == 1 && settings.Up[2] == 0;

    private static bool TryVector(ImmutableArray<double> values, out Vector3 vector)
    {
        if (values.Length == 3 &&
            double.IsFinite(values[0]) &&
            double.IsFinite(values[1]) &&
            double.IsFinite(values[2]))
        {
            vector = new Vector3((float)values[0], (float)values[1], (float)values[2]);
            return true;
        }

        vector = default;
        return false;
    }
}
