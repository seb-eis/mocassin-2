// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Numerics;
namespace Mocassin.Rendering.Scenes;
/// <summary>Bounds3.</summary>
public readonly record struct Bounds3(Vector3 Min, Vector3 Max)
{
    /// <summary>Empty.</summary>
    public static Bounds3 Empty { get; } = new(new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
    /// <summary>IsEmpty.</summary>
    public bool IsEmpty => Min.X > Max.X || Min.Y > Max.Y || Min.Z > Max.Z;
    /// <summary>Center.</summary>
    public Vector3 Center => IsEmpty ? Vector3.Zero : (Min + Max) * 0.5f;
    /// <summary>Size.</summary>
    public Vector3 Size => IsEmpty ? Vector3.Zero : Max - Min;
    /// <summary>Radius.</summary>
    public float Radius => IsEmpty ? 0f : Size.Length() * 0.5f;
    /// <summary>Include.</summary>
    public Bounds3 Include(Vector3 point) => new(Vector3.Min(Min, point), Vector3.Max(Max, point));
    /// <summary>Include.</summary>
    public Bounds3 Include(Bounds3 other) => IsEmpty ? other : other.IsEmpty ? this : new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));
    /// <summary>Intersects.</summary>
    public bool Intersects(Bounds3 other) => !IsEmpty && !other.IsEmpty && Min.X <= other.Max.X && Max.X >= other.Min.X && Min.Y <= other.Max.Y && Max.Y >= other.Min.Y && Min.Z <= other.Max.Z && Max.Z >= other.Min.Z;
}
