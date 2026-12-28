// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Numerics;
namespace Mocassin.Rendering.Scenes;
/// <summary>RenderBox.</summary>
public sealed record RenderBox(Vector3 FractionalMin, Vector3 FractionalMax, bool IsVisible, Matrix4x4 CellBasis)
{
    /// <summary>ContainsFractional.</summary>
    public bool ContainsFractional(Vector3 fractional) => fractional.X >= FractionalMin.X && fractional.X <= FractionalMax.X && fractional.Y >= FractionalMin.Y && fractional.Y <= FractionalMax.Y && fractional.Z >= FractionalMin.Z && fractional.Z <= FractionalMax.Z;
    /// <summary>IntersectsFractional.</summary>
    public bool IntersectsFractional(Vector3 min, Vector3 max) => min.X <= FractionalMax.X && max.X >= FractionalMin.X && min.Y <= FractionalMax.Y && max.Y >= FractionalMin.Y && min.Z <= FractionalMax.Z && max.Z >= FractionalMin.Z;
    /// <summary>ToCartesianBounds.</summary>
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
