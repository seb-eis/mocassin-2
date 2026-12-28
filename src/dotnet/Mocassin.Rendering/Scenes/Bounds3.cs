// SPDX-License-Identifier: MIT

using System.Numerics;

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Axis-aligned three-dimensional bounds in scene Cartesian units.
/// </summary>
/// <param name="Min">The minimum corner; an empty bounds has positive-infinity coordinates.</param>
/// <param name="Max">The maximum corner; an empty bounds has negative-infinity coordinates.</param>
public readonly record struct Bounds3(Vector3 Min, Vector3 Max)
{
    /// <summary>
    /// Gets the canonical empty bounds that includes any point or bounds.
    /// </summary>
    public static Bounds3 Empty { get; } = new(new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));

    /// <summary>
    /// Gets a value indicating whether the bounds contain no points.
    /// </summary>
    public bool IsEmpty => Min.X > Max.X || Min.Y > Max.Y || Min.Z > Max.Z;

    /// <summary>
    /// Gets the center of the bounds, or zero when empty.
    /// </summary>
    public Vector3 Center => IsEmpty ? Vector3.Zero : (Min + Max) * 0.5f;

    /// <summary>
    /// Gets the full extent along each axis, or zero when empty.
    /// </summary>
    public Vector3 Size => IsEmpty ? Vector3.Zero : Max - Min;

    /// <summary>
    /// Gets the bounding-sphere radius, equal to half the diagonal length, or zero when empty.
    /// </summary>
    public float Radius => IsEmpty ? 0f : Size.Length() * 0.5f;

    /// <summary>
    /// Returns new bounds that include one point.
    /// </summary>
    /// <param name="point">The world point to include.</param>
    /// <returns>The expanded bounds.</returns>
    public Bounds3 Include(Vector3 point) => new(Vector3.Min(Min, point), Vector3.Max(Max, point));

    /// <summary>
    /// Returns new bounds that include another bounds volume.
    /// </summary>
    /// <param name="other">The bounds to merge.</param>
    /// <returns>The union of both bounds, handling empty inputs.</returns>
    public Bounds3 Include(Bounds3 other) => IsEmpty ? other : other.IsEmpty ? this : new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));

    /// <summary>
    /// Tests whether two bounds volumes overlap or touch on every axis.
    /// </summary>
    /// <param name="other">The bounds to test.</param>
    /// <returns><see langword="true"/> when both bounds are non-empty and inclusive intervals intersect on all axes.</returns>
    public bool Intersects(Bounds3 other) => !IsEmpty && !other.IsEmpty && Min.X <= other.Max.X && Max.X >= other.Min.X && Min.Y <= other.Max.Y && Max.Y >= other.Min.Y && Min.Z <= other.Max.Z && Max.Z >= other.Min.Z;
}
