// SPDX-License-Identifier: MIT

using System.Numerics;

namespace Mocassin.Rendering.Cameras;

/// <summary>
/// World-space picking ray with a normalized direction.
/// </summary>
/// <param name="Origin">The ray origin on the near plane in world units.</param>
/// <param name="Direction">The normalized direction vector in world space.</param>
public readonly record struct Ray3(Vector3 Origin, Vector3 Direction);
