// SPDX-License-Identifier: MIT

using System.Numerics;

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Render clipping box expressed in fractional cell coordinates.
/// </summary>
/// <param name="FractionalMin">The minimum fractional coordinate along the crystal axes.</param>
/// <param name="FractionalMax">The maximum fractional coordinate along the crystal axes.</param>
/// <param name="IsVisible">Whether the box frame and clipping are shown.</param>
/// <param name="CellBasis">The matrix whose columns map fractional coordinates to Cartesian positions.</param>
public sealed record RenderBox(Vector3 FractionalMin, Vector3 FractionalMax, bool IsVisible, Matrix4x4 CellBasis)
{
    /// <summary>
    /// Tests whether a fractional position lies inside the inclusive fractional box.
    /// </summary>
    /// <param name="fractional">The fractional position along the crystal axes.</param>
    /// <returns><see langword="true"/> when the position is within the min/max bounds on every axis.</returns>
    public bool ContainsFractional(Vector3 fractional) => fractional.X >= FractionalMin.X && fractional.X <= FractionalMax.X && fractional.Y >= FractionalMin.Y && fractional.Y <= FractionalMax.Y && fractional.Z >= FractionalMin.Z && fractional.Z <= FractionalMax.Z;

    /// <summary>
    /// Tests whether two fractional boxes overlap or touch.
    /// </summary>
    /// <param name="min">The minimum corner of the other box.</param>
    /// <param name="max">The maximum corner of the other box.</param>
    /// <returns><see langword="true"/> when the inclusive intervals overlap on all three axes.</returns>
    public bool IntersectsFractional(Vector3 min, Vector3 max) => min.X <= FractionalMax.X && max.X >= FractionalMin.X && min.Y <= FractionalMax.Y && max.Y >= FractionalMin.Y && min.Z <= FractionalMax.Z && max.Z >= FractionalMin.Z;

    /// <summary>
    /// Converts the fractional box corners into axis-aligned Cartesian world bounds.
    /// </summary>
    /// <returns>The Cartesian bounds enclosing all eight transformed corners.</returns>
    public Bounds3 ToCartesianBounds()
    {
        var bounds = Bounds3.Empty;
        for (var i = 0; i < 8; i++)
        {
            var f = new Vector3((i & 1) == 0 ? FractionalMin.X : FractionalMax.X, (i & 2) == 0 ? FractionalMin.Y : FractionalMax.Y, (i & 4) == 0 ? FractionalMin.Z : FractionalMax.Z);
            bounds = bounds.Include(Vector3.Transform(f, CellBasis));
        }

        return bounds;
    }
}
