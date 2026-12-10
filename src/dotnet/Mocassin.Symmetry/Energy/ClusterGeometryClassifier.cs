// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Units;

namespace Mocassin.Symmetry.Energy;

/// <summary>
/// One classified cluster offset. The public preview maps the status/flags; the validator maps the diagnostics.
/// </summary>
internal sealed record ClusterOffsetEvaluation(
    int OffsetIndex,
    Fractional3 Offset,
    ClusterGeometryPointStatus Status,
    int P,
    CellSiteId? SiteId,
    Cartesian3? Cartesian,
    double? DistanceAngstrom,
    bool IsFiltered,
    bool IsDuplicate,
    bool IsCentreEquivalent,
    ImmutableArray<Diagnostic> Diagnostics)
{
    /// <summary>
    /// Gets a value indicating whether the offset can participate in the permutation check.
    /// </summary>
    public bool IsPermutationCandidate => Status is not (
        ClusterGeometryPointStatus.Unresolved or
        ClusterGeometryPointStatus.Unstable or
        ClusterGeometryPointStatus.OutOfRange or
        ClusterGeometryPointStatus.Filtered);
}

/// <summary>
/// The one cluster-offset resolution/classification rule shared by the validator and the preview service.
/// </summary>
internal static class ClusterGeometryClassifier
{
    /// <summary>
    /// Evaluates every offset in definition order.
    /// </summary>
    public static ImmutableArray<ClusterOffsetEvaluation> Evaluate(
        EnergyGeometryContext context,
        CellSite center,
        int centerP,
        ImmutableArray<Fractional3> offsets,
        LengthAngstrom cutoff,
        ImmutableArray<InteractionFilter> filters,
        bool symmetric,
        Guid objectId)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(center);

        var values = offsets.IsDefault ? [] : offsets;
        var centerEncoding = new Vector4I(0, 0, 0, centerP);
        var seenEncodings = new HashSet<Vector4I>();
        var centreEquivalentReported = false;
        var builder = ImmutableArray.CreateBuilder<ClusterOffsetEvaluation>(values.Length);
        for (var index = 0; index < values.Length; index++)
        {
            var offset = values[index];
            var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
            if (!context.TryResolveOffset(center, offset, out var encoding, out var targetP))
            {
                diagnostics.Add(Error(
                    EnergyDiagnosticCodes.InvalidClusterPosition,
                    "Cluster offset does not resolve to exactly one canonical P1 position.",
                    objectId));
                builder.Add(new ClusterOffsetEvaluation(
                    index,
                    offset,
                    ClusterGeometryPointStatus.Unresolved,
                    -1,
                    null,
                    null,
                    null,
                    false,
                    false,
                    false,
                    diagnostics.ToImmutable()));
                continue;
            }

            var target = context.GetSiteAt(targetP);
            var cartesian = context.Cell.ToCartesian(context.Encoder.Positions[targetP]);
            var image = context.GetMinimumImage(centerP, encoding);
            if (target.Stability != SiteStability.Stable)
            {
                diagnostics.Add(Error(
                    EnergyDiagnosticCodes.InvalidClusterPosition,
                    $"Cluster surrounding position resolves to unstable site '{target.Id:D}'.",
                    objectId));
                builder.Add(new ClusterOffsetEvaluation(
                    index,
                    offset,
                    ClusterGeometryPointStatus.Unstable,
                    targetP,
                    target.Id,
                    cartesian,
                    image.DistanceAngstrom,
                    false,
                    false,
                    false,
                    diagnostics.ToImmutable()));
                continue;
            }

            if (image.DistanceAngstrom > cutoff.Value + GeometryTolerances.DistanceEqualityTolerance)
            {
                diagnostics.Add(Error(
                    EnergyDiagnosticCodes.InvalidClusterPosition,
                    $"Cluster surrounding position is {image.DistanceAngstrom} Å from the centre; the cutoff is " +
                    $"{cutoff.Value} Å.",
                    objectId));
                builder.Add(new ClusterOffsetEvaluation(
                    index,
                    offset,
                    ClusterGeometryPointStatus.OutOfRange,
                    targetP,
                    target.Id,
                    cartesian,
                    image.DistanceAngstrom,
                    false,
                    false,
                    false,
                    diagnostics.ToImmutable()));
                continue;
            }

            if (EnergyGeometryContext.IsFiltered(
                    filters,
                    center,
                    target,
                    image.DistanceAngstrom,
                    symmetric))
            {
                diagnostics.Add(Error(
                    EnergyDiagnosticCodes.InvalidClusterPosition,
                    "Cluster surrounding position is removed by a filter of the centre environment.",
                    objectId));
                builder.Add(new ClusterOffsetEvaluation(
                    index,
                    offset,
                    ClusterGeometryPointStatus.Filtered,
                    targetP,
                    target.Id,
                    cartesian,
                    image.DistanceAngstrom,
                    true,
                    false,
                    false,
                    diagnostics.ToImmutable()));
                continue;
            }

            var duplicate = !seenEncodings.Add(encoding);
            if (duplicate)
            {
                diagnostics.Add(Error(
                    EnergyDiagnosticCodes.DuplicateClusterOffset,
                    "Cluster contains a duplicate surrounding position after periodic encoding.",
                    objectId));
            }

            var centreEquivalent = encoding == centerEncoding;
            if (centreEquivalent)
            {
                if (!centreEquivalentReported)
                {
                    centreEquivalentReported = true;
                    diagnostics.Add(Error(
                        EnergyDiagnosticCodes.DuplicateClusterGeometry,
                        "Cluster contains a position equivalent to its centre.",
                        objectId));
                }
            }

            builder.Add(new ClusterOffsetEvaluation(
                index,
                offset,
                duplicate
                    ? ClusterGeometryPointStatus.Duplicate
                    : centreEquivalent
                        ? ClusterGeometryPointStatus.CentreEquivalent
                        : ClusterGeometryPointStatus.Resolved,
                targetP,
                target.Id,
                cartesian,
                image.DistanceAngstrom,
                false,
                duplicate,
                centreEquivalent,
                diagnostics.ToImmutable()));
        }

        return builder.ToImmutable();
    }

    private static Diagnostic Error(string code, string message, Guid objectId) =>
        new(
            code,
            DiagnosticSeverity.Error,
            message,
            new ModelPath("cluster", objectId, "offsetVectors"),
            EnergyDiagnosticCodes.HelpFor(code));
}
