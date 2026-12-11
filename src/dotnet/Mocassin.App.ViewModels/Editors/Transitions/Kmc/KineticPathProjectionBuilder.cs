// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Geometry;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// Projects a resolved path onto the shared a–b/a–c/b–c plane using <see cref="SiteProjection"/>. It converts
/// the resolver's canonical fractional positions to Cartesian positions with the structure geometry and never
/// re-derives symmetry.
/// </summary>
internal static class KineticPathProjectionBuilder
{
    /// <summary>
    /// Builds the projected points, or an empty array when the geometry is unavailable.
    /// </summary>
    /// <param name="positions">The resolved path positions in order.</param>
    /// <param name="geometry">The structure cell geometry.</param>
    /// <param name="sites">The reference sites used for display names.</param>
    /// <param name="plane">The plane name.</param>
    /// <returns>The projected points.</returns>
    public static ImmutableArray<KineticPathProjectionPointViewModel> Build(
        ImmutableArray<ResolvedPathPosition> positions,
        CellGeometry? geometry,
        IReadOnlyList<CellSite> sites,
        string plane)
    {
        if (geometry is null || positions.IsDefaultOrEmpty)
        {
            return [];
        }

        var projected = positions
            .Select((position, index) =>
            {
                var cartesian = geometry.ToCartesian(position.CanonicalPosition);
                var (u, v) = SiteProjection.Project(cartesian.X, cartesian.Y, cartesian.Z, plane);
                return (Position: position, Index: index, U: u, V: v);
            })
            .ToArray();
        var minU = projected.Min(static item => item.U);
        var maxU = projected.Max(static item => item.U);
        var minV = projected.Min(static item => item.V);
        var maxV = projected.Max(static item => item.V);
        var span = SiteProjection.Canvas - (2 * SiteProjection.Margin);
        var points = ImmutableArray.CreateBuilder<KineticPathProjectionPointViewModel>(projected.Length);
        foreach (var item in projected)
        {
            var x = SiteProjection.Normalize(item.U, minU, maxU, span);
            var y = SiteProjection.Canvas - SiteProjection.Normalize(item.V, minV, maxV, span);
            var word = KineticTransitionRules.Word(item.Position.Stability);
            var siteName = sites.FirstOrDefault(site => site.Id == item.Position.SiteId)?.Name
                ?? item.Position.SiteId.Value.ToString("D");
            points.Add(new KineticPathProjectionPointViewModel(
                item.Index,
                item.Position.P,
                x,
                y,
                KineticTransitionRules.Glyph(item.Position.Stability),
                word,
                siteName,
                $"Point {item.Index + 1}: {word}, site {siteName}"));
        }

        return points.ToImmutable();
    }
}
