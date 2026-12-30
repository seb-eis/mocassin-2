// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Symmetry.Geometry;
using Mocassin.Symmetry.Reduction;
using Mocassin.Symmetry.SpaceGroups;

namespace Mocassin.Symmetry.Energy;

/// <summary>
/// Builds the reference-site pair-shell key shared by symmetry-equivalent directed pair geometries.
/// </summary>
/// <remarks>
/// The key canonicalizes a shell to one canonical P1 centre per reference site and reduces the target images
/// with the space-group operations. Stable pair shells are unordered under particle exchange, so the forward
/// and inverse directions (and the two directions of a reciprocal chiral pair) share one key. Unstable-stable
/// shells stay directed around the unstable centre.
/// </remarks>
internal sealed class ReferenceSitePairGrouper
{
    private readonly SpaceGroupSetting setting;
    private readonly UnitCellVectorEncoder encoder;
    private readonly GridFractional3[] baseGrids;
    private readonly int[] referencePBySiteIndex;
    private readonly Dictionary<int, SymmetryOperation> operationToReferenceByP = [];
    private readonly Dictionary<int, ImmutableArray<SymmetryOperation>> stabilizerByReferenceP = [];

    /// <summary>
    /// Initializes a grouper for one resolved energy geometry context.
    /// </summary>
    /// <param name="context">The resolved energy geometry context.</param>
    public ReferenceSitePairGrouper(EnergyGeometryContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        setting = context.Setting;
        encoder = context.Encoder;
        baseGrids = new GridFractional3[encoder.PositionCount];
        for (var p = 0; p < baseGrids.Length; p++)
        {
            baseGrids[p] = SpaceGroupOperations.ToGrid(encoder.Positions[p], nameof(p));
        }

        referencePBySiteIndex = new int[context.Sites.Length];
        for (var siteIndex = 0; siteIndex < context.Sites.Length; siteIndex++)
        {
            var site = context.Sites[siteIndex];
            if (!context.TryGetCenterP(site, out var referenceP))
            {
                var indices = context.GetSitePIndices(site.Id);
                referenceP = indices.IsDefaultOrEmpty ? -1 : indices[0];
            }

            referencePBySiteIndex[siteIndex] = referenceP;
        }
    }

    /// <summary>
    /// Computes the reference-site pair-shell key for one directed candidate.
    /// </summary>
    /// <param name="center">The centre reference site.</param>
    /// <param name="partner">The partner reference site.</param>
    /// <param name="centerP">The centre canonical P1 position.</param>
    /// <param name="shell">The reduced shell around <paramref name="centerP"/>.</param>
    /// <param name="key">The shared pair-shell key when successful.</param>
    /// <param name="isChiralCandidate">Whether this candidate's reference-site shell is locally chiral.</param>
    /// <returns><see langword="true"/> when the shell could be canonicalized.</returns>
    public bool TryComputeKey(
        CellSite center,
        CellSite partner,
        int centerP,
        PairShell shell,
        out string key,
        out bool isChiralCandidate)
    {
        ArgumentNullException.ThrowIfNull(center);
        ArgumentNullException.ThrowIfNull(partner);
        ArgumentNullException.ThrowIfNull(shell);
        key = string.Empty;
        isChiralCandidate = false;
        var representative = shell.Representative;
        var stable = center.Stability == SiteStability.Stable;
        if (!stable)
        {
            if (!TryOrbitEncoding(centerP, representative, reverse: false, out var unstableEncoding))
            {
                return false;
            }

            key = CreateKey("unstable", center.Id, partner.Id, shell.DistanceBucketFm, unstableEncoding);
            return true;
        }

        var comparison = center.Id.Value.CompareTo(partner.Id.Value);
        if (comparison < 0)
        {
            if (!TryOrbitEncoding(centerP, representative, reverse: false, out var forwardEncoding))
            {
                return false;
            }

            key = CreateKey("stable", center.Id, partner.Id, shell.DistanceBucketFm, forwardEncoding);
            isChiralCandidate = shell.IsChiral;
            return true;
        }

        if (comparison > 0)
        {
            if (!TryOrbitEncoding(centerP, representative, reverse: true, out var reverseEncoding))
            {
                return false;
            }

            key = CreateKey("stable", partner.Id, center.Id, shell.DistanceBucketFm, reverseEncoding);
            isChiralCandidate = shell.IsChiral;
            return true;
        }

        // A same-site stable shell merges its forward orbit with its inverse orbit so reciprocal chiral
        // partners share one table while remaining distinct directed geometries. A self-inverse orbit has
        // identical forward and inverse orbit keys and is achiral.
        if (!TryOrbitEncoding(centerP, representative, reverse: false, out var forward) ||
            !TryOrbitEncoding(centerP, representative, reverse: true, out var inverse))
        {
            return false;
        }

        var canonical = CompareEncoding(forward, inverse) <= 0 ? forward : inverse;
        key = CreateKey("stable", center.Id, partner.Id, shell.DistanceBucketFm, canonical);
        isChiralCandidate = CompareEncoding(forward, inverse) != 0;
        return true;
    }

    private bool TryOrbitEncoding(
        int centerP,
        Vector4I image,
        bool reverse,
        out Vector4I encoding)
    {
        encoding = default;
        int centerBaseP;
        GridFractional3 centerAbsolute;
        GridFractional3 targetAbsolute;
        int referenceP;
        if (reverse)
        {
            centerBaseP = image.P;
            centerAbsolute = baseGrids[image.P] + CellOffset(image);
            targetAbsolute = baseGrids[centerP];
            referenceP = ReferencePForP(image.P);
        }
        else
        {
            centerBaseP = centerP;
            centerAbsolute = baseGrids[centerP];
            targetAbsolute = baseGrids[image.P] + CellOffset(image);
            referenceP = ReferencePForP(centerP);
        }

        if (!TryCanonicalizeAbsolute(
                centerBaseP,
                centerAbsolute,
                targetAbsolute,
                referenceP,
                out var canonical))
        {
            return false;
        }

        return TryReduceOrbit(referenceP, canonical, out encoding);
    }

    private bool TryReduceOrbit(int referenceP, Vector4I target, out Vector4I minimum)
    {
        minimum = default;
        if (!stabilizerByReferenceP.TryGetValue(referenceP, out var stabilizer))
        {
            stabilizer = SpaceGroupOperations.GetStabilizer(setting, encoder.Positions[referenceP]);
            stabilizerByReferenceP[referenceP] = stabilizer;
        }

        var targetAbsolute = baseGrids[target.P] + CellOffset(target);
        var hasMinimum = false;
        foreach (var operation in stabilizer)
        {
            var transformedCenter = operation.Transform(baseGrids[referenceP]);
            var transformedTarget = operation.Transform(targetAbsolute);
            var correction = baseGrids[referenceP] - transformedCenter;
            if (!TryEncodeRelative(transformedTarget + correction, out var candidate))
            {
                continue;
            }

            if (!hasMinimum || CompareEncoding(candidate, minimum) < 0)
            {
                minimum = candidate;
                hasMinimum = true;
            }
        }

        return hasMinimum;
    }

    private bool TryCanonicalizeAbsolute(
        int centerBaseP,
        GridFractional3 centerAbsolute,
        GridFractional3 targetAbsolute,
        int referenceP,
        out Vector4I encoding)
    {
        encoding = default;
        if (referenceP < 0 || !TryGetOperationToReference(centerBaseP, referenceP, out var operation))
        {
            return false;
        }

        var transformedCenter = operation.Transform(centerAbsolute);
        var transformedTarget = operation.Transform(targetAbsolute);
        var correction = baseGrids[referenceP] - transformedCenter;
        return TryEncodeRelative(transformedTarget + correction, out encoding);
    }

    private bool TryEncodeRelative(GridFractional3 absoluteTarget, out Vector4I encoding)
    {
        encoding = default;
        var cellA = FloorDiv(absoluteTarget.A);
        var cellB = FloorDiv(absoluteTarget.B);
        var cellC = FloorDiv(absoluteTarget.C);
        var remainder = new GridFractional3(
            absoluteTarget.A - (cellA * GridFractional3.Denominator),
            absoluteTarget.B - (cellB * GridFractional3.Denominator),
            absoluteTarget.C - (cellC * GridFractional3.Denominator));
        if (!encoder.TryGetPositionIndex(remainder, out var p))
        {
            return false;
        }

        if (cellA is < int.MinValue or > int.MaxValue ||
            cellB is < int.MinValue or > int.MaxValue ||
            cellC is < int.MinValue or > int.MaxValue)
        {
            return false;
        }

        encoding = new Vector4I((int)cellA, (int)cellB, (int)cellC, p);
        return true;
    }

    private bool TryGetOperationToReference(int p, int referenceP, out SymmetryOperation operation)
    {
        if (operationToReferenceByP.TryGetValue(p, out operation))
        {
            return true;
        }

        var source = baseGrids[p];
        var target = baseGrids[referenceP];
        foreach (var candidate in setting.Operations)
        {
            if (candidate.Transform(source).TrimToUnitCell() == target)
            {
                operation = candidate;
                operationToReferenceByP[p] = candidate;
                return true;
            }
        }

        operation = default;
        return false;
    }

    private int ReferencePForP(int p)
    {
        var siteIndex = encoder.ExpandedSites[p].ReferenceSiteIndex;
        return siteIndex >= 0 && siteIndex < referencePBySiteIndex.Length
            ? referencePBySiteIndex[siteIndex]
            : -1;
    }

    private static GridFractional3 CellOffset(Vector4I image) =>
        new(
            checked(image.A * GridFractional3.Denominator),
            checked(image.B * GridFractional3.Denominator),
            checked(image.C * GridFractional3.Denominator));

    private static long FloorDiv(long value)
    {
        var quotient = value / GridFractional3.Denominator;
        if (value < 0 && value % GridFractional3.Denominator != 0)
        {
            quotient--;
        }

        return quotient;
    }

    private static int CompareEncoding(Vector4I left, Vector4I right)
    {
        var comparison = left.P.CompareTo(right.P);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = left.A.CompareTo(right.A);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = left.B.CompareTo(right.B);
        return comparison != 0 ? comparison : left.C.CompareTo(right.C);
    }

    private static string CreateKey(
        string kind,
        CellSiteId siteA,
        CellSiteId siteB,
        int distanceBucketFm,
        Vector4I encoding) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{kind}|{siteA:D}|{siteB:D}|{distanceBucketFm}|{encoding.P}|{encoding.A}|{encoding.B}|{encoding.C}");
}
