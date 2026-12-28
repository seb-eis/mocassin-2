// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Numerics;

namespace Mocassin.Rendering.Cameras;
/// <summary>CameraMatrices.</summary>
public sealed record CameraMatrices(Matrix4x4 View, Matrix4x4 Projection, Matrix4x4 ViewProjection,
    Matrix4x4 InverseViewProjection);
