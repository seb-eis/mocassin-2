// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Numerics;
namespace Mocassin.Rendering.Scenes;
/// <summary>Transform.</summary>
public sealed record Transform(Matrix4x4 Matrix)
{
    /// <summary>Identity.</summary>
    public static Transform Identity { get; } = new(Matrix4x4.Identity);
    /// <summary>FromTranslationRotationScale.</summary>
    public static Transform FromTranslationRotationScale(Vector3 translation, Quaternion rotation, Vector3 scale) =>
        new(Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation));
    /// <summary>Inverse.</summary>
    public Transform Inverse() => new(Matrix4x4.Invert(Matrix, out var inverse) ? inverse : Matrix4x4.Identity);
}
