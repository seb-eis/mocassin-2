// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Scenes;
/// <summary>SceneLocation.</summary>
public sealed record SceneLocation(int CellA, int CellB, int CellC, int PositionP, int LinearIndex, int InstanceIndex);
