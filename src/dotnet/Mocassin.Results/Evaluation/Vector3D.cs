// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Evaluation;

/// <summary>
/// A three-component double-precision vector used by evaluation results.
/// </summary>
/// <param name="X">The x component.</param>
/// <param name="Y">The y component.</param>
/// <param name="Z">The z component.</param>
public readonly record struct Vector3D(double X, double Y, double Z)
{
    /// <summary>Gets the Euclidean magnitude.</summary>
    public double Magnitude => Math.Sqrt(X * X + Y * Y + Z * Z);

    /// <summary>Gets whether every component is finite.</summary>
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);

    /// <summary>Returns a normalized vector or the zero vector when the magnitude is not positive/finite.</summary>
    public Vector3D Normalized()
    {
        var magnitude = Magnitude;
        return magnitude > 0 && double.IsFinite(magnitude)
            ? new Vector3D(X / magnitude, Y / magnitude, Z / magnitude)
            : default;
    }

    /// <summary>Adds two vectors.</summary>
    public static Vector3D operator +(Vector3D left, Vector3D right) =>
        new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);

    /// <summary>Subtracts two vectors.</summary>
    public static Vector3D operator -(Vector3D left, Vector3D right) =>
        new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);

    /// <summary>Scales a vector.</summary>
    public static Vector3D operator *(Vector3D value, double factor) =>
        new(value.X * factor, value.Y * factor, value.Z * factor);

    /// <summary>Computes a dot product.</summary>
    public static double Dot(Vector3D left, Vector3D right) =>
        left.X * right.X + left.Y * right.Y + left.Z * right.Z;
}
