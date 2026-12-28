// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Picking;

/// <summary>
/// One ray-pick hit against a scene primitive.
/// </summary>
/// <param name="Tag">The typed tag associated with the hit node or instance, if any.</param>
/// <param name="NodeId">The scene node identifier of the hit primitive.</param>
/// <param name="WorldPoint">The hit position on the ray in world Cartesian units.</param>
/// <param name="Distance">The ray parameter and world distance from the near-plane origin to the hit.</param>
/// <param name="InstanceIndex">The zero-based instance index for instanced nodes, or zero for single nodes.</param>
/// <param name="Kind">The scene node kind of the hit primitive.</param>
public sealed record PickResult(SceneTag? Tag, string NodeId, Vector3 WorldPoint, float Distance, int InstanceIndex, SceneNodeKind Kind);
