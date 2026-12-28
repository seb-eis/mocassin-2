// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Periodic cell and position location attached to a scene tag.
/// </summary>
/// <param name="CellA">The integer cell translation along the a axis.</param>
/// <param name="CellB">The integer cell translation along the b axis.</param>
/// <param name="CellC">The integer cell translation along the c axis.</param>
/// <param name="PositionP">The canonical P1 position index within the cell.</param>
/// <param name="LinearIndex">The flattened position index in the occupancy lattice or the P index for single-cell sources.</param>
/// <param name="InstanceIndex">The zero-based instance index within the owning node's instance buffer, or zero for single nodes.</param>
public sealed record SceneLocation(int CellA, int CellB, int CellC, int PositionP, int LinearIndex, int InstanceIndex);
