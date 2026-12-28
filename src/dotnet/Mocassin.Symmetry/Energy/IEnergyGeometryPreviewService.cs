// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;

namespace Mocassin.Symmetry.Energy;

/// <summary>
/// One periodic image in a centre site's unfiltered environment shell.
/// </summary>
/// <param name="CenterP">The centre canonical P1 position that generated the image.</param>
/// <param name="SiteId">The resolved partner reference site.</param>
/// <param name="PartnerP">The partner canonical P1 position.</param>
/// <param name="DistanceAngstrom">The minimum-image distance in ångström.</param>
/// <param name="FilterIndices">The environment filter indices that remove the image; empty when none match.</param>
public sealed record EnergyNeighbourPoint(
    int CenterP,
    CellSiteId SiteId,
    int PartnerP,
    double DistanceAngstrom,
    ImmutableArray<int> FilterIndices)
{
    /// <summary>
    /// Gets the periodic image encoding relative to the centre unit cell.
    /// </summary>
    public Vector4I Offset { get; init; }

    /// <summary>
    /// Gets the Cartesian position of the partner image in ångström.
    /// </summary>
    public Cartesian3 Cartesian { get; init; }
}

/// <summary>
/// The unfiltered environment shell of one reference site.
/// </summary>
/// <param name="CenterSiteId">The centre reference site.</param>
/// <param name="CenterPs">Every canonical P1 position owned by the centre site.</param>
/// <param name="Points">The images of all centre P1 positions within the environment cutoff.</param>
public sealed record EnergyNeighbourShell(
    CellSiteId CenterSiteId,
    ImmutableArray<int> CenterPs,
    ImmutableArray<EnergyNeighbourPoint> Points);

/// <summary>
/// Read-only energy geometry previews for the model editors. The service uses the same context and sampling
/// primitives as the compiler; it never compiles and never re-derives symmetry in a view model.
/// </summary>
public interface IEnergyGeometryPreviewService
{
    /// <summary>
    /// Creates the unfiltered neighbour shell of one reference site's effective environment.
    /// </summary>
    /// <param name="model">The model to preview.</param>
    /// <param name="centerSiteId">The centre reference site.</param>
    /// <param name="diagnostics">The structured diagnostics on failure.</param>
    /// <returns>The shell, or <see langword="null"/> when the structure, cell, or centre cannot be resolved.</returns>
    public EnergyNeighbourShell? TryCreateShell(
        ModelDefinition model,
        CellSiteId centerSiteId,
        out ImmutableArray<Diagnostic> diagnostics);

    /// <summary>
    /// Creates the drawable geometry of one authored cluster.
    /// </summary>
    /// <param name="model">The model to preview.</param>
    /// <param name="clusterId">The authored cluster id.</param>
    /// <param name="diagnostics">The structured diagnostics on failure or malformed geometry.</param>
    /// <returns>The preview, or <see langword="null"/> when the cluster or centre cannot be resolved.</returns>
    public ClusterGeometryPreview? TryPreviewCluster(
        ModelDefinition model,
        ClusterId clusterId,
        out ImmutableArray<Diagnostic> diagnostics);

    /// <summary>
    /// Creates the drawable geometry of a draft centre/offset list.
    /// </summary>
    /// <param name="model">The model to preview.</param>
    /// <param name="centerSiteId">The draft centre reference site.</param>
    /// <param name="offsets">The surrounding offsets in definition order.</param>
    /// <param name="diagnostics">The structured diagnostics on failure or malformed geometry.</param>
    /// <returns>The preview, or <see langword="null"/> when the centre cannot be resolved.</returns>
    public ClusterGeometryPreview? TryPreviewOffsets(
        ModelDefinition model,
        CellSiteId centerSiteId,
        ImmutableArray<Fractional3> offsets,
        out ImmutableArray<Diagnostic> diagnostics);
}
