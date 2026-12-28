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
        out ImmutableArray<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(model);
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

                var filterIndices = EnergyGeometryContext.MatchingFilterIndices(
                    filters,
                    center,
                    target,
                    image.DistanceAngstrom,
                    symmetric);
                var basePosition = context.Encoder.Positions[image.Offset.P];
                var imageFractional = new Fractional3(
                    basePosition.A + image.Offset.A,
                    basePosition.B + image.Offset.B,
                    basePosition.C + image.Offset.C);
                points.Add(
                    new EnergyNeighbourPoint(
                        centerP,
                        target.Id,
                        image.Offset.P,
                        image.DistanceAngstrom,
                        filterIndices)
                    {
                        Offset = image.Offset,
                        Cartesian = context.Cell.ToCartesian(imageFractional),
                    });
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
        out ImmutableArray<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(model);
        var clusters = model.Clusters.IsDefault ? [] : model.Clusters;
        var cluster = clusters.FirstOrDefault(candidate => candidate.Id == clusterId);
        if (cluster is null)
        {
            diagnostics =
            [
                new Diagnostic(
                    EnergyDiagnosticCodes.InvalidClusterCenter,
                    DiagnosticSeverity.Error,
                    $"Cluster '{clusterId:D}' does not exist.",
                    new ModelPath("cluster", clusterId.Value, "id"),
                    EnergyDiagnosticCodes.HelpFor(EnergyDiagnosticCodes.InvalidClusterCenter)),
            ];
            return null;
        }

        return TryPreviewOffsetsCore(
            model,
            cluster.CenterSiteId,
            cluster.OffsetVectors,
            cluster.Id.Value,
            out diagnostics);
    }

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
        out ImmutableArray<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(model);
        return TryPreviewOffsetsCore(model, centerSiteId, offsets, Guid.Empty, out diagnostics);
    }

    private ClusterGeometryPreview? TryPreviewOffsetsCore(
        ModelDefinition model,
        CellSiteId centerSiteId,
        ImmutableArray<Fractional3> offsets,
        Guid objectId,
        out ImmutableArray<Diagnostic> diagnostics)
    {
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
                    EnergyDiagnosticCodes.InvalidClusterCenter,
                    DiagnosticSeverity.Error,
                    $"Reference site '{centerSiteId:D}' does not exist.",
                    new ModelPath("cluster", objectId, "centerSiteId"),
                    EnergyDiagnosticCodes.HelpFor(EnergyDiagnosticCodes.InvalidClusterCenter)),
            ];
            return null;
        }

        if (!context.TryGetCenterP(center, out var centerP))
        {
            diagnostics =
            [
                new Diagnostic(
                    EnergyDiagnosticCodes.InvalidClusterPosition,
                    DiagnosticSeverity.Error,
                    "Cluster centre cannot be resolved to a canonical P1 position.",
                    new ModelPath("cluster", objectId, "centerSiteId"),
                    EnergyDiagnosticCodes.HelpFor(EnergyDiagnosticCodes.InvalidClusterPosition)),
            ];
            return null;
        }

        LengthAngstrom cutoff;
        ImmutableArray<InteractionFilter> filters;
        bool symmetric;
        if (center.Stability == SiteStability.Stable)
        {
            var stable = model.StableEnvironment ?? StableEnvironment.Default;
            cutoff = stable.Cutoff;
            filters = stable.Filters.IsDefault ? [] : stable.Filters;
            symmetric = true;
        }
        else
        {
            var environment = FindEnvironment(model, centerSiteId);
            if (environment is null)
            {
                diagnostics =
                [
                    new Diagnostic(
                        EnergyDiagnosticCodes.InvalidClusterCenter,
                        DiagnosticSeverity.Error,
                        $"Unstable cluster centre '{centerSiteId:D}' has no unstable environment.",
                        new ModelPath("cluster", objectId, "centerSiteId"),
                        EnergyDiagnosticCodes.HelpFor(EnergyDiagnosticCodes.InvalidClusterCenter)),
                ];
                return null;
            }

            cutoff = environment.Cutoff;
            filters = environment.Filters.IsDefault ? [] : environment.Filters;
            symmetric = false;
        }

        if (!double.IsFinite(cutoff.Value) || cutoff.Value <= 0d)
        {
            diagnostics =
            [
                new Diagnostic(
                    EnergyDiagnosticCodes.InvalidCutoff,
                    DiagnosticSeverity.Error,
                    "The environment cutoff must be positive and finite.",
                    new ModelPath("cluster", objectId, "centerSiteId"),
                    EnergyDiagnosticCodes.HelpFor(EnergyDiagnosticCodes.InvalidCutoff)),
            ];
            return null;
        }

        var evaluations = ClusterGeometryClassifier.Evaluate(
            context,
            center,
            centerP,
            offsets,
            cutoff,
            filters,
            symmetric,
            objectId);
        var bag = new DiagnosticBag();
        foreach (var evaluation in evaluations)
        {
            bag.AddRange(evaluation.Diagnostics);
        }

        diagnostics = bag.Sorted;
        return new ClusterGeometryPreview(
            centerSiteId,
            centerP,
            center.Fractional,
            context.Cell.ToCartesian(context.Encoder.Positions[centerP]),
            [.. evaluations.Select(static evaluation => new ClusterGeometryPoint(
                evaluation.OffsetIndex,
                evaluation.Offset,
                evaluation.Status,
                evaluation.P,
                evaluation.SiteId,
                evaluation.Cartesian,
                evaluation.DistanceAngstrom,
                evaluation.IsFiltered,
                evaluation.IsDuplicate,
                evaluation.IsCentreEquivalent))]);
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

}
