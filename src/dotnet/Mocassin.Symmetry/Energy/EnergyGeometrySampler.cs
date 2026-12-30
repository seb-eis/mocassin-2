// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Project;
using Mocassin.Symmetry.Reduction;
using Mocassin.Symmetry.SpaceGroups;

namespace Mocassin.Symmetry.Energy;

/// <summary>
/// Default energy-geometry sampler shared by preview and compilation.
/// </summary>
public sealed class EnergyGeometrySampler : IEnergyGeometrySampler
{
    private const string geometryDomain = "mocassin/energy-geometry/v1";
    private readonly SpaceGroupCatalog catalog;

    /// <summary>
    /// Initializes a sampler.
    /// </summary>
    /// <param name="catalog">The optional catalog override. The default is <see cref="SpaceGroupCatalog.Default"/>.</param>
    public EnergyGeometrySampler(SpaceGroupCatalog? catalog = null)
    {
        this.catalog = catalog ?? SpaceGroupCatalog.Default;
    }

    /// <inheritdoc />
    public bool TrySamplePairs(
        ModelDefinition model,
        int cellCountA,
        int cellCountB,
        int cellCountC,
        out ImmutableArray<PairInteractionPreview> pairs,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        pairs = [];
        if (model is null ||
            cellCountA <= 0 ||
            cellCountB <= 0 ||
            cellCountC <= 0)
        {
            diagnostics = [InputError("Pair sampling requires a model and positive cell counts.")];
            return false;
        }

        if (!EnergyGeometryContext.TryCreate(model, catalog, out var context, out diagnostics) ||
            context is null)
        {
            return false;
        }

        var bag = new DiagnosticBag();
        if (model.StableEnvironment is null)
        {
            bag.Add(EnvironmentError(
                EnergyDiagnosticCodes.InvalidCutoff,
                "A stable environment is required.",
                "stableEnvironment",
                Guid.Empty));
            diagnostics = bag.Sorted;
            return false;
        }

        var stableEnvironment = model.StableEnvironment;
        if (!IsUsableCutoff(stableEnvironment.Cutoff))
        {
            bag.Add(EnvironmentError(
                EnergyDiagnosticCodes.InvalidCutoff,
                "The stable environment cutoff must be positive and finite.",
                "stableEnvironment",
                Guid.Empty));
            diagnostics = bag.Sorted;
            return false;
        }

        var candidates = new List<PairCandidate>();
        AddStableCandidates(context, stableEnvironment, candidates);

        var unstableEnvironments = context.GetEffectiveUnstableEnvironments();
        foreach (var environment in unstableEnvironments)
        {
            if (!IsUsableCutoff(environment.Cutoff))
            {
                bag.Add(EnvironmentError(
                    EnergyDiagnosticCodes.InvalidCutoff,
                    "An unstable environment cutoff must be positive and finite.",
                    "unstableEnvironment",
                    environment.SiteId.Value));
                diagnostics = bag.Sorted;
                return false;
            }

            AddUnstableCandidates(context, environment, candidates);
        }

        var geometryIds = candidates.Select(ComputeGeometryId).ToArray();
        var grouping = ComputeEnergyGroups(context, candidates, geometryIds);
        var byDirectedImage = new Dictionary<DirectedKey, List<int>>();
        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            foreach (var image in candidate.Shell.EquivalentImages)
            {
                var key = new DirectedKey(
                    candidate.Center.Id,
                    candidate.CenterP,
                    candidate.Partner.Id,
                    image.P,
                    image.A,
                    image.B,
                    image.C,
                    candidate.Shell.DistanceBucketFm);
                if (!byDirectedImage.TryGetValue(key, out var list))
                {
                    list = [];
                    byDirectedImage.Add(key, list);
                }

                if (!list.Contains(index))
                {
                    list.Add(index);
                }
            }
        }

        var partnerIndices = new int?[candidates.Count];
        var matchSets = new HashSet<int>[candidates.Count];
        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            var representative = candidate.Shell.Representative;
            var inverse = new DirectedKey(
                candidate.Partner.Id,
                representative.P,
                candidate.Center.Id,
                candidate.CenterP,
                -representative.A,
                -representative.B,
                -representative.C,
                candidate.Shell.DistanceBucketFm);
            matchSets[index] = byDirectedImage.TryGetValue(inverse, out var matches)
                ? new HashSet<int>(matches.Where(match => match != index))
                : [];
        }

        for (var index = 0; index < candidates.Count; index++)
        {
            var reciprocal = matchSets[index]
                .Where(match => matchSets[match].Contains(index))
                .OrderBy(match => geometryIds[match], StringComparer.Ordinal)
                .FirstOrDefault(-1);
            if (reciprocal >= 0)
            {
                partnerIndices[index] = reciprocal;
            }
        }

        var previews = ImmutableArray.CreateBuilder<PairInteractionPreview>(candidates.Count);
        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            var geometryId = geometryIds[index];
            var energyId = grouping.EnergyIds[index];
            string? partnerId = null;
            var isChiral = grouping.GroupChiral[grouping.GroupKeys[index]];
            if (isChiral)
            {
                // Chirality is a property of the shared reference-site shell: every directed geometry in a
                // chiral table points at a reciprocal geometry in the same table.
                var partnerIndex = partnerIndices[index] is { } reciprocal &&
                    grouping.GroupKeys[reciprocal] == grouping.GroupKeys[index] &&
                    reciprocal != index
                    ? reciprocal
                    : Enumerable.Range(0, candidates.Count)
                        .Where(candidateIndex =>
                            candidateIndex != index &&
                            grouping.GroupKeys[candidateIndex] == grouping.GroupKeys[index])
                        .OrderBy(candidateIndex => geometryIds[candidateIndex], StringComparer.Ordinal)
                        .FirstOrDefault(-1);
                if (partnerIndex >= 0)
                {
                    partnerId = geometryIds[partnerIndex];
                }
            }

            previews.Add(new PairInteractionPreview(
                geometryId,
                energyId,
                candidate.Center.Id,
                candidate.CenterP,
                candidate.Partner.Id,
                candidate.Shell.Representative.P,
                candidate.Shell.DistanceAngstrom,
                isChiral,
                partnerId,
                candidate.Shell.EquivalentImages)
            {
                RepresentativeOffset = candidate.Shell.Representative,
            });
        }

        pairs =
        [
            .. previews
                .OrderBy(static pair => pair.SiteAId.Value)
                .ThenBy(static pair => pair.CenterP)
                .ThenBy(static pair => pair.SiteBId.Value)
                .ThenBy(static pair => pair.PartnerP)
                .ThenBy(static pair => pair.DistanceAngstrom)
                .ThenBy(static pair => pair.GeometryId, StringComparer.Ordinal),
        ];
        diagnostics = bag.Sorted;
        return true;
    }

    private static void AddStableCandidates(
        EnergyGeometryContext context,
        StableEnvironment environment,
        List<PairCandidate> candidates)
    {
        for (var referenceIndex = 0; referenceIndex < context.Sites.Length; referenceIndex++)
        {
            var center = context.Sites[referenceIndex];
            if (center.Stability != SiteStability.Stable)
            {
                continue;
            }

            foreach (var centerP in context.GetSitePIndices(center.Id))
            {
                var result = PairReduction.Reduce(context.Geometry, centerP, environment.Cutoff.Value);
                for (var shellIndex = 0; shellIndex < result.Shells.Length; shellIndex++)
                {
                    var shell = result.Shells[shellIndex];
                    var partner = context.GetSiteAt(shell.Representative.P);
                    if (partner.Stability != SiteStability.Stable ||
                        EnergyGeometryContext.IsFiltered(
                            environment.Filters,
                            center,
                            partner,
                            shell.DistanceAngstrom,
                            symmetric: true))
                    {
                        continue;
                    }

                    candidates.Add(new PairCandidate(
                        center,
                        partner,
                        centerP,
                        shellIndex,
                        shell,
                        AllowsChirality: true));
                }
            }
        }
    }

    private static void AddUnstableCandidates(
        EnergyGeometryContext context,
        UnstableEnvironment environment,
        List<PairCandidate> candidates)
    {
        if (!context.TryGetSite(environment.SiteId, out var center) ||
            center.Stability != SiteStability.Unstable)
        {
            return;
        }

        foreach (var centerP in context.GetSitePIndices(center.Id))
        {
            var result = PairReduction.Reduce(context.Geometry, centerP, environment.Cutoff.Value);
            for (var shellIndex = 0; shellIndex < result.Shells.Length; shellIndex++)
            {
                var shell = result.Shells[shellIndex];
                var partner = context.GetSiteAt(shell.Representative.P);
                if (partner.Stability != SiteStability.Stable ||
                    EnergyGeometryContext.IsFiltered(
                        environment.Filters,
                        center,
                        partner,
                        shell.DistanceAngstrom,
                        symmetric: false))
                {
                    continue;
                }

                candidates.Add(new PairCandidate(
                    center,
                    partner,
                    centerP,
                    shellIndex,
                    shell,
                    AllowsChirality: false));
            }
        }
    }

    private static string ComputeGeometryId(PairCandidate candidate)
    {
        var offset = candidate.Shell.Representative;
        var projection = string.Create(
            CultureInfo.InvariantCulture,
            $"{geometryDomain}|{candidate.Center.Id:D}|{candidate.CenterP}|" +
            $"{candidate.Partner.Id:D}|{offset.P}|{offset.A}|{offset.B}|{offset.C}|" +
            $"{candidate.Shell.DistanceBucketFm}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(projection)));
    }

    private static PairEnergyGrouping ComputeEnergyGroups(
        EnergyGeometryContext context,
        IReadOnlyList<PairCandidate> candidates,
        string[] geometryIds)
    {
        var grouper = new ReferenceSitePairGrouper(context);
        var keys = new string[candidates.Count];
        var localChiral = new bool[candidates.Count];
        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            if (grouper.TryComputeKey(
                    candidate.Center,
                    candidate.Partner,
                    candidate.CenterP,
                    candidate.Shell,
                    out var key,
                    out var isChiral))
            {
                keys[index] = key;
                localChiral[index] = candidate.AllowsChirality && isChiral;
            }
            else
            {
                keys[index] = $"unresolved|{geometryIds[index]}";
            }
        }

        var aggregates = new Dictionary<string, GroupAggregate>(StringComparer.Ordinal);
        for (var index = 0; index < candidates.Count; index++)
        {
            var key = keys[index];
            var candidate = candidates[index];
            var distinctSites = candidate.Center.Id != candidate.Partner.Id;
            var isForward = distinctSites &&
                            candidate.Center.Id.Value.CompareTo(candidate.Partner.Id.Value) < 0;
            var isReverse = distinctSites && !isForward;
            if (!aggregates.TryGetValue(key, out var aggregate))
            {
                aggregate = new GroupAggregate(
                    geometryIds[index],
                    localChiral[index],
                    0,
                    distinctSites,
                    false,
                    false);
            }
            else
            {
                aggregate = aggregate with
                {
                    MinimumGeometryId = string.CompareOrdinal(geometryIds[index], aggregate.MinimumGeometryId) < 0
                        ? geometryIds[index]
                        : aggregate.MinimumGeometryId,
                    AllLocalChiral = aggregate.AllLocalChiral && localChiral[index],
                    DistinctSites = aggregate.DistinctSites || distinctSites,
                };
            }

            aggregates[key] = aggregate with
            {
                CandidateCount = aggregate.CandidateCount + 1,
                HasForward = aggregate.HasForward || isForward,
                HasReverse = aggregate.HasReverse || isReverse,
            };
        }

        var groupChiral = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var (key, aggregate) in aggregates)
        {
            groupChiral[key] = aggregate.AllLocalChiral &&
                               aggregate.CandidateCount >= 2 &&
                               (!aggregate.DistinctSites ||
                                (aggregate.HasForward && aggregate.HasReverse));
        }

        var energyIds = new string[candidates.Count];
        for (var index = 0; index < candidates.Count; index++)
        {
            energyIds[index] = aggregates[keys[index]].MinimumGeometryId;
        }

        return new PairEnergyGrouping(energyIds, keys, groupChiral);
    }

    private static bool IsUsableCutoff(Core.Units.LengthAngstrom cutoff) =>
        double.IsFinite(cutoff.Value) && cutoff.Value > 0.0;

    private static Diagnostic InputError(string message) =>
        new(
            ProjectDiagnosticCodes.InvalidDocument,
            DiagnosticSeverity.Error,
            message,
            new ModelPath("model", Guid.Empty));

    private static Diagnostic EnvironmentError(string code, string message, string domain, Guid objectId) =>
        new(
            code,
            DiagnosticSeverity.Error,
            message,
            new ModelPath(domain, objectId, "cutoff"),
            EnergyDiagnosticCodes.HelpFor(code));

    private sealed record PairCandidate(
        CellSite Center,
        CellSite Partner,
        int CenterP,
        int ShellIndex,
        PairShell Shell,
        bool AllowsChirality);

    private sealed record PairEnergyGrouping(
        string[] EnergyIds,
        string[] GroupKeys,
        Dictionary<string, bool> GroupChiral);

    private sealed record GroupAggregate(
        string MinimumGeometryId,
        bool AllLocalChiral,
        int CandidateCount,
        bool DistinctSites,
        bool HasForward,
        bool HasReverse);

    private readonly record struct DirectedKey(
        CellSiteId CenterSiteId,
        int CenterP,
        CellSiteId PartnerSiteId,
        int PartnerP,
        int OffsetA,
        int OffsetB,
        int OffsetC,
        int DistanceBucketFm);
}
