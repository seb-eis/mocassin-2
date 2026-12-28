// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Numerics;
using Mocassin.Rendering.Scenes;
namespace Mocassin.Rendering.Picking;
/// <summary>PickResult.</summary>
public sealed record PickResult(SceneTag? Tag, string NodeId, Vector3 WorldPoint, float Distance, int InstanceIndex, SceneNodeKind Kind);
