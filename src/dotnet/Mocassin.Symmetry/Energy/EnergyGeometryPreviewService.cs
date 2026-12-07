// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Symmetry.SpaceGroups;

namespace Mocassin.Symmetry.Energy;

/// <summary>
/// Unfiltered environment-shell preview over the shared energy geometry context.
/// </summary>
/// <remarks>
/// The service marks the environment filters that remove each image but does not apply them. The same
/// <see cref="EnergyGeometryContext"/> and periodic radial search feed the compiler's pair sampling.
/// </remarks>
public sealed class EnergyGeometryPreviewService : IEnergyGeometryPreviewService
{
    private readonly SpaceGroupCatalog catalog;

    /// <summary>
    /// Initializes the geometry preview service.
    /// </summary>
    /// <param name="catalog">The optional catalog override.</param>
    public EnergyGeometryPreviewService(SpaceGroupCatalog? catalog = null)
    {
        this.catalog = catalog ?? SpaceGroupCatalog.Default;
    }

    /// <inheritdoc />
    public EnergyNeighbourShell? TryCreateShell(
        ModelDefinition model,
        CellSiteId centerSiteId,
        int cellCountA,
        int cellCountB,
        int cellCountC,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (cellCountA <= 0 || cellCountB <= 0 || cellCountC <= 0)
        {
            diagnostics =
            [
                new Diagnostic(
                    ProjectDiagnosticCodes.InvalidDocument,
                    DiagnosticSeverity.Error,
                    "Energy geometry preview requires positive cell counts.",
                    new ModelPath("model", Guid.Empty, "cellCounts")),
            ];
            return null;
        }

        if (!EnergyGeometryContext.TryCreate(model, catalog, out var context, out diagnostics) ||
            context is null)
        {
            return null;
        }

        if (!context.TryGetSite(centerSiteId, out var center))
        {
            diagnostics =
            [
                new Diagnostic(
                    ProjectDiagnosticCodes.UnknownReference,
                    DiagnosticSeverity.Error,
                    $"Reference site '{centerSiteId:D}' does not exist.",
                    new ModelPath("cellSite", centerSiteId.Value, "id")),
            ];
            return null;
        }

        var stable = model.StableEnvironment ?? StableEnvironment.Default;
        LengthAngstrom cutoff;
        ImmutableArray<InteractionFilter> filters;
        var symmetric = center.Stability == SiteStability.Stable;
        if (symmetric)
        {
            cutoff = stable.Cutoff;
            filters = stable.Filters.IsDefault ? [] : stable.Filters;
        }
        else
        {
            var environment = FindEnvironment(model, centerSiteId);
            cutoff = environment?.Cutoff ?? stable.Cutoff;
            filters = environment?.Filters.IsDefault != false ? [] : environment.Filters;
        }

        if (!double.IsFinite(cutoff.Value) || cutoff.Value <= 0d)
        {
            diagnostics =
            [
                new Diagnostic(
                    EnergyDiagnosticCodes.InvalidCutoff,
                    DiagnosticSeverity.Error,
                    "The environment cutoff must be positive and finite.",
                    new ModelPath(
                        symmetric ? "stableEnvironment" : "unstableEnvironment",
                        symmetric ? Guid.Empty : centerSiteId.Value,
                        "cutoff"),
                    EnergyDiagnosticCodes.HelpFor(EnergyDiagnosticCodes.InvalidCutoff)),
            ];
            return null;
        }

        var centerPs = context.GetSitePIndices(centerSiteId);
        if (centerPs.IsDefaultOrEmpty)
        {
            diagnostics = [];
            return new EnergyNeighbourShell(centerSiteId, [], []);
        }

        var points = ImmutableArray.CreateBuilder<EnergyNeighbourPoint>();
        foreach (var centerP in centerPs)
        {
            foreach (var image in context.Geometry.RadialSearch(new Vector4I(0, 0, 0, centerP), cutoff.Value))
            {
                var target = context.GetSiteAt(image.Offset.P);
                if (target.Stability != SiteStability.Stable)
                {
                    continue;
                }

                var filterIndices = MatchingFilterIndices(
                    filters,
                    center,
                    target,
                    image.DistanceAngstrom,
                    symmetric);
                points.Add(
                    new EnergyNeighbourPoint(
                        centerP,
                        target.Id,
                        image.Offset.P,
                        image.DistanceAngstrom,
                        filterIndices));
            }
        }

        diagnostics = [];
        return new EnergyNeighbourShell(
            centerSiteId,
            centerPs,
            [.. points.OrderBy(static point => point.CenterP)
                .ThenBy(static point => point.DistanceAngstrom)
                .ThenBy(static point => point.SiteId.Value)
                .ThenBy(static point => point.PartnerP)]);
    }

    private static UnstableEnvironment? FindEnvironment(ModelDefinition model, CellSiteId siteId)
    {
        if (model.UnstableEnvironments.IsDefault)
        {
            return null;
        }

        foreach (var environment in model.UnstableEnvironments)
        {
            if (environment.SiteId == siteId)
            {
                return environment;
            }
        }

        return null;
    }

    private static ImmutableArray<int> MatchingFilterIndices(
        ImmutableArray<InteractionFilter> filters,
        CellSite center,
        CellSite target,
        double distance,
        bool symmetric)
    {
        if (filters.IsDefaultOrEmpty)
        {
            return [];
        }

        var builder = ImmutableArray.CreateBuilder<int>();
        for (var index = 0; index < filters.Length; index++)
        {
            var filter = filters[index];
            if (distance < filter.Start.Value - GeometryTolerances.DistanceEqualityTolerance ||
                distance > filter.End.Value + GeometryTolerances.DistanceEqualityTolerance)
            {
                continue;
            }

            var forward = filter.SiteAId == center.Id && filter.SiteBId == target.Id;
            var reverse = symmetric && filter.SiteAId == target.Id && filter.SiteBId == center.Id;
            if (forward || reverse)
            {
                builder.Add(index);
            }
        }

        return builder.ToImmutable();
    }
}
