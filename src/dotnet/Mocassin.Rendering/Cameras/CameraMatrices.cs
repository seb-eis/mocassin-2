// SPDX-License-Identifier: MIT

using System.Numerics;

namespace Mocassin.Rendering.Cameras;

/// <summary>
/// Camera transformation matrices for one aspect ratio.
/// </summary>
/// <param name="View">The world-to-view matrix.</param>
/// <param name="Projection">The view-to-clip projection matrix.</param>
/// <param name="ViewProjection">The combined world-to-clip matrix.</param>
/// <param name="InverseViewProjection">The inverse of <paramref name="ViewProjection"/> for picking and unprojection.</param>
public sealed record CameraMatrices(Matrix4x4 View, Matrix4x4 Projection, Matrix4x4 ViewProjection,
    Matrix4x4 InverseViewProjection);
