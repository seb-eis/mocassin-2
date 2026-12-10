// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;

namespace Mocassin.Symmetry.Energy;

/// <summary>
/// The resolution status of one cluster offset.
/// </summary>
public enum ClusterGeometryPointStatus
{
    /// <summary>The offset resolves to a stable position inside the cutoff and outside every filter.</summary>
    Resolved,
    /// <summary>The offset does not resolve to exactly one periodic position.</summary>
    Unresolved,
    /// <summary>The offset resolves to an unstable site.</summary>
    Unstable,
    /// <summary>The offset is outside the centre environment cutoff.</summary>
    OutOfRange,
    /// <summary>The offset is removed by a centre-environment filter.</summary>
    Filtered,
    /// <summary>The offset duplicates an earlier surrounding position.</summary>
    Duplicate,
    /// <summary>The offset is equivalent to the centre position.</summary>
    CentreEquivalent,
}

/// <summary>
/// One resolved cluster offset for the mini preview and detail table.
/// </summary>
public sealed record ClusterGeometryPoint(
    int OffsetIndex,
    Fractional3 Offset,
    ClusterGeometryPointStatus Status,
    int P,
    CellSiteId? SiteId,
    Cartesian3? Cartesian,
    double? DistanceAngstrom,
    bool IsFiltered,
    bool IsDuplicate,
    bool IsCentreEquivalent);

/// <summary>
/// The drawable geometry of a cluster draft or authored cluster.
/// </summary>
public sealed record ClusterGeometryPreview(
    CellSiteId CenterSiteId,
    int CenterP,
    Fractional3 CenterFractional,
    Cartesian3 CenterCartesian,
    ImmutableArray<ClusterGeometryPoint> Points);
