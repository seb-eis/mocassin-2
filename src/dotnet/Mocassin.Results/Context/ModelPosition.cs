// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Evaluation;

namespace Mocassin.Results.Context;

/// <summary>
/// One validated canonical P1 position of a package model.
/// </summary>
public sealed record ModelPosition(
    ImmutableArray<int> Vector4,
    int SiteIndex,
    bool Stable,
    ImmutableArray<byte> ParticleIds,
    Vector3D? Fractional);
