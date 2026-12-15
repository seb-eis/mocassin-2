// SPDX-License-Identifier: MIT
using System.Collections.Immutable;

using Mocassin.Core.Model.Structure;
using Mocassin.Symmetry.Structure;

namespace Mocassin.App.ViewModels.Editors.Sites;

/// <summary>
/// P1 preview construction for <see cref="CellSiteDetailViewModel"/>: orbit rows, whole-structure rows, and the
/// deterministic 2D projection. The rows carry positions and canonical indices only; no operation label (M-1).
/// </summary>
internal sealed partial class CellSiteDetailViewModel
{
    private StructurePreview? TryCreatePreview(StructureModel structure) =>
        previewService.TryCreatePreview(structure, 1, 1, 1, out _);

    private int SiteIndex()
    {
        var sites = project.Structure.Sites;
        if (IsNew)
        {
            return sites.IsDefault ? 0 : sites.Length;
        }

        for (var index = 0; index < sites.Length; index++)
        {
            if (sites[index].Id.Value == ObjectId)
            {
                return index;
            }
        }

        return -1;
    }

    private void RebuildOrbitRows()
    {
        OrbitRows.Clear();
        var preview = candidatePreview ?? (IsNew ? null : currentPreview);
        var index = SiteIndex();
        if (preview is null || index < 0 || index >= preview.Orbits.Length)
        {
            OrbitSize = 0;
            Multiplicity = 0;
            CartesianText = "—";
            return;
        }

        var orbit = preview.Orbits[index];
        OrbitSize = orbit.Positions.Length;
        Multiplicity = orbit.Multiplicity;
        for (var member = 0; member < orbit.Positions.Length; member++)
        {
            var p = orbit.PositionIndices[member];
            OrbitRows.Add(new SiteOrbitRowViewModel(
                p,
                preview.PositionList[p].OrbitMemberIndex,
                FormatFractional(orbit.Positions[member]),
                FormatCartesian(preview.CartesianPositions[p])));
        }

        var representative = orbit.PositionIndices.Length > 0 ? orbit.PositionIndices[0] : -1;
        CartesianText = representative >= 0
            ? FormatCartesian(preview.CartesianPositions[representative])
            : "—";
    }

    private void RebuildWholeStructureRows()
    {
        WholeStructureRows.Clear();
        var preview = candidatePreview ?? currentPreview;
        if (preview is null)
        {
            return;
        }

        var sites = previewSites.IsDefault ? ImmutableArray<CellSite>.Empty : previewSites;
        foreach (var position in preview.PositionList)
        {
            var siteName = position.ReferenceSiteIndex >= 0 && position.ReferenceSiteIndex < sites.Length
                ? sites[position.ReferenceSiteIndex].Name
                : string.Empty;
            var stability = position.ReferenceSiteIndex >= 0 && position.ReferenceSiteIndex < sites.Length
                ? sites[position.ReferenceSiteIndex].Stability
                : SiteStability.Stable;
            WholeStructureRows.Add(new SiteWholeStructureRowViewModel(
                position.P,
                FormatFractional(position.Fractional),
                FormatCartesian(preview.CartesianPositions[position.P]),
                siteName,
                stability));
        }
    }

    private void RebuildProjection()
    {
        ProjectionPoints.Clear();
        var preview = candidatePreview ?? currentPreview;
        if (preview is null)
        {
            OnPropertyChanged(nameof(ProjectionHelpText));
            return;
        }

        var points = preview.CartesianPositions
            .Select((position, index) =>
            {
                var (u, v) = SiteProjection.Project(position.X, position.Y, position.Z, SelectedPlane);
                return (P: index, U: u, V: v);
            })
            .ToArray();
        if (points.Length == 0)
        {
            OnPropertyChanged(nameof(ProjectionHelpText));
            return;
        }

        var orbitIndex = SiteIndex();
        var selectedOrbit = orbitIndex >= 0 && orbitIndex < preview.Orbits.Length
            ? preview.Orbits[orbitIndex].PositionIndices.ToHashSet()
            : [];
        var minU = points.Min(static point => point.U);
        var maxU = points.Max(static point => point.U);
        var minV = points.Min(static point => point.V);
        var maxV = points.Max(static point => point.V);
        var span = SiteProjection.Canvas - (2 * SiteProjection.Margin);
        foreach (var point in points)
        {
            var x = SiteProjection.Normalize(point.U, minU, maxU, span);
            var y = SiteProjection.Canvas - SiteProjection.Normalize(point.V, minV, maxV, span);
            ProjectionPoints.Add(new SiteProjectionPointViewModel(
                point.P,
                x,
                y,
                selectedOrbit.Contains(point.P)));
        }

        OnPropertyChanged(nameof(ProjectionHelpText));
    }

}
