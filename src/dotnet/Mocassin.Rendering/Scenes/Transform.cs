// SPDX-License-Identifier: MIT

using System.Numerics;

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Immutable affine transform wrapping a row-major <see cref="Matrix4x4"/>.
/// </summary>
/// <param name="Matrix">The transform matrix mapping local coordinates to parent/world coordinates.</param>
public sealed record Transform(Matrix4x4 Matrix)
{
    /// <summary>
    /// Gets the identity transform.
    /// </summary>
    public static Transform Identity { get; } = new(Matrix4x4.Identity);

    /// <summary>
    /// Creates a transform applying scale, then rotation, then translation.
    /// </summary>
    /// <param name="translation">The translation vector in world units.</param>
    /// <param name="rotation">The rotation quaternion.</param>
    /// <param name="scale">The non-uniform scale factors.</param>
    /// <returns>The combined transform.</returns>
    public static Transform FromTranslationRotationScale(Vector3 translation, Quaternion rotation, Vector3 scale) =>
        new(Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation));

    /// <summary>
    /// Returns the inverse transform, or the identity transform when the matrix is singular.
    /// </summary>
    /// <returns>The inverted or identity transform.</returns>
    public Transform Inverse() => new(Matrix4x4.Invert(Matrix, out var inverse) ? inverse : Matrix4x4.Identity);
}
