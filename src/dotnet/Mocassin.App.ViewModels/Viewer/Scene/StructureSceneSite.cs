// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Candidate or committed site metadata used by the Sites preview without re-reading committed indices.
/// </summary>
/// <param name="Id">The candidate site id.</param>
/// <param name="Name">The candidate name.</param>
/// <param name="ReferenceSiteIndex">The reference-site index used by the preview encoder.</param>
/// <param name="Fractional">The reference fractional position.</param>
/// <param name="Stability">The candidate stability.</param>
/// <param name="ParticleSetId">The allowed particle set.</param>
/// <param name="PositionPs">The owned canonical P1 positions.</param>
internal sealed record StructureSceneSite(
    CellSiteId Id,
    string Name,
    int ReferenceSiteIndex,
    Fractional3 Fractional,
    SiteStability Stability,
    ParticleSetId ParticleSetId,
    ImmutableArray<int> PositionPs);
