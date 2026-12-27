// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Mocassin.Compilation.Compiler;
using Mocassin.Compilation.Energy;
using Mocassin.Compilation.Structure;
using Mocassin.Compilation.Transitions;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Core.Units;

namespace Mocassin.Packages.Parameterization;

public sealed partial class ParameterizationWorkspaceService
{
    /// <summary>
    /// Fills every unset required pair/group/rule slot with its explicit default value.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The current template.</param>
    /// <param name="cancellationToken">Cancels the fill.</param>
    /// <returns>The candidate template and diagnostics.</returns>
    public ParameterizationTemplateEditResult FillUnsetDefaults(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(template);
        if (!compilation.IsSuccess || compilation.Model is null)
        {
            return Failure(template, ProjectDiagnosticCodes.InvalidDocument, "The model is not compiled.");
        }

        var model = compilation.Model;
        if (!string.Equals(template.ModelSignature, model.ModelSignature, StringComparison.Ordinal))
        {
            return Failure(
                template,
                ParameterizationDiagnosticCodes.ModelSignatureMismatch,
                "The template model signature does not match the compiled model.");
        }

        var diagnostics = parameterization.Validate(project, model, template, null, cancellationToken);
        var blocking = diagnostics.Where(static diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error ||
            diagnostic.Code is ParameterizationDiagnosticCodes.UnknownReference
                or ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget
                or ParameterizationDiagnosticCodes.MetropolisRuleSetIgnored
                or ParameterizationDiagnosticCodes.ForbiddenParticle).ToImmutableArray();
        if (!blocking.IsEmpty)
        {
            return new ParameterizationTemplateEditResult(template, blocking);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var descriptors = CompiledModelContract.DescribePairTables(model);
        var pairSlots = descriptors.Sum(static descriptor => descriptor.RequiredSlotCount);
        var groupSlots = model.Energy.ClusterTables.Sum(static table => table.OccupationCount);
        var kineticRuleSlots = model.Transitions.Collections
            .Where(static collection => collection.Transition.Kind == TransitionKind.Kinetic)
            .Sum(static collection => collection.RuleIndices.IsDefault ? 0 : collection.RuleIndices.Length);
        var existingSiteEntries = template.SiteEnergies.IsDefault
            ? 0
            : template.SiteEnergies.Count(static entry => entry is not null);
        long explicitTotal = (long)pairSlots + groupSlots + kineticRuleSlots + existingSiteEntries;
        if (explicitTotal > ParameterizationLimits.TotalExplicitValueEntriesPerTemplate ||
            PermanentSetLimitExceeded(descriptors, model))
        {
            return Failure(
                template,
                ParameterizationDiagnosticCodes.LimitExceeded,
                "Filling unset defaults would exceed the parameterization template limits.");
        }

        var headers = ParameterizationFactory.CreateHeaders(
            model,
            descriptors,
            template.Id,
            template.Name,
            template.CreatedUtc);
        var candidate = headers with
        {
            StablePairSets = FillPairSets(headers.StablePairSets, template.StablePairSets, model, descriptors, ParameterizationValueKind.StablePair),
            UnstablePairSets = FillPairSets(headers.UnstablePairSets, template.UnstablePairSets, model, descriptors, ParameterizationValueKind.UnstablePair),
            GroupSets = FillGroupSets(headers.GroupSets, template.GroupSets, model),
            TransitionRuleSets = FillRuleSets(headers.TransitionRuleSets, template.TransitionRuleSets, model),
            SiteEnergies = template.SiteEnergies.Where(static entry => entry is not null).ToImmutableArray(),
        };
        var validation = ProjectValidator.ValidateTemplate(candidate);
        if (validation.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ParameterizationTemplateEditResult(template, validation);
        }

        return new ParameterizationTemplateEditResult(candidate, validation);
    }

    private static bool PermanentSetLimitExceeded(
        ImmutableArray<PairTableDescriptor> descriptors,
        CompiledModel model) =>
        descriptors.Length > ParameterizationLimits.PairSetsPerTemplate ||
        model.Energy.ClusterTables.Length > ParameterizationLimits.GroupSetsPerTemplate ||
        model.Transitions.Collections.Count(static collection =>
            collection.Transition.Kind == TransitionKind.Kinetic) > ParameterizationLimits.TransitionRuleSetsPerTemplate;

    private static ImmutableArray<PairEnergySet> FillPairSets(
        ImmutableArray<PairEnergySet> headers,
        ImmutableArray<PairEnergySet> existingSets,
        CompiledModel model,
        ImmutableArray<PairTableDescriptor> descriptors,
        ParameterizationValueKind kind)
    {
        var result = ImmutableArray.CreateBuilder<PairEnergySet>(headers.Length);
        foreach (var header in headers)
        {
            var descriptor = descriptors.First(candidate =>
                string.Equals(candidate.EnergyId, header.EnergyId, StringComparison.Ordinal) &&
                (candidate.Stability == SiteStability.Stable) == (kind == ParameterizationValueKind.StablePair));
            var existing = existingSets.FirstOrDefault(set =>
                set is not null && string.Equals(set.EnergyId, header.EnergyId, StringComparison.Ordinal));
            var entries = ImmutableArray.CreateBuilder<PairEnergyEntry>();
            var particles = model.Particles.Particles;
            foreach (var (centerIndex, partnerIndex) in EnumeratePairSlots(descriptor, model.Particles.Count))
            {
                var centerId = particles[centerIndex].Id;
                var partnerId = particles[partnerIndex].Id;
                if (descriptor.IsChiral && partnerId.Value.CompareTo(centerId.Value) < 0)
                {
                    (centerId, partnerId) = (partnerId, centerId);
                }

                var entry = FindPairEntry(existing, centerId, partnerId, descriptor.IsChiral);
                entries.Add(new PairEnergyEntry(centerId, partnerId, new EnergyEv(entry?.Energy.Value ?? 0.0)));
            }

            result.Add(header with { Entries = entries.ToImmutable() });
        }

        return result.ToImmutable();
    }

    private static ImmutableArray<GroupEnergySet> FillGroupSets(
        ImmutableArray<GroupEnergySet> headers,
        ImmutableArray<GroupEnergySet> existingSets,
        CompiledModel model)
    {
        var tablesByEnergy = model.Energy.ClusterTables.ToDictionary(
            static table => table.ClusterEnergyId,
            StringComparer.Ordinal);
        var particles = model.Particles.Particles;
        var result = ImmutableArray.CreateBuilder<GroupEnergySet>(headers.Length);
        foreach (var header in headers)
        {
            if (!tablesByEnergy.TryGetValue(header.ClusterEnergyId, out var table))
            {
                result.Add(header);
                continue;
            }

            var existing = existingSets.FirstOrDefault(set =>
                set is not null && string.Equals(set.ClusterEnergyId, header.ClusterEnergyId, StringComparison.Ordinal));
            var entries = ImmutableArray.CreateBuilder<GroupEnergyEntry>(table.OccupationCount);
            foreach (var occupation in table.Occupations)
            {
                var ids = occupation.CanonicalTuple.Select(index => particles[index].Id).ToImmutableArray();
                var entry = FindGroupEntry(existing, ids);
                entries.Add(new GroupEnergyEntry(ids, new EnergyEv(entry?.Energy.Value ?? 0.0)));
            }

            result.Add(header with { Entries = entries.ToImmutable() });
        }

        return result.ToImmutable();
    }

    private static ImmutableArray<TransitionRuleSet> FillRuleSets(
        ImmutableArray<TransitionRuleSet> headers,
        ImmutableArray<TransitionRuleSet> existingSets,
        CompiledModel model)
    {
        var collections = model.Transitions.Collections
            .Where(static collection => collection.Transition.Kind == TransitionKind.Kinetic)
            .ToDictionary(static collection => (collection.Transition.Kind, collection.Transition.Id));
        var result = ImmutableArray.CreateBuilder<TransitionRuleSet>(headers.Length);
        foreach (var header in headers)
        {
            if (!collections.TryGetValue((header.TransitionKind, header.TransitionId), out var collection))
            {
                result.Add(header);
                continue;
            }

            var existing = existingSets.FirstOrDefault(set =>
                set is not null &&
                set.TransitionKind == header.TransitionKind &&
                set.TransitionId == header.TransitionId);
            var existingByRule = new Dictionary<string, RuleFrequencyEntry>(StringComparer.Ordinal);
            if (existing?.Rules is { IsDefaultOrEmpty: false } rules)
            {
                foreach (var rule in rules)
                {
                    if (rule is not null && rule.RuleGeometryId is not null && !existingByRule.ContainsKey(rule.RuleGeometryId))
                    {
                        existingByRule[rule.RuleGeometryId] = rule;
                    }
                }
            }

            var entries = ImmutableArray.CreateBuilder<RuleFrequencyEntry>();
            foreach (var ruleIndex in collection.RuleIndices)
            {
                var rule = model.Transitions.Rules[ruleIndex];
                var existingRule = existingByRule.GetValueOrDefault(rule.RuleGeometryId);
                entries.Add(new RuleFrequencyEntry(
                    rule.RuleGeometryId,
                    new FrequencyHz(existingRule?.Frequency.Value ?? rule.FrequencyHz)));
            }

            result.Add(header with
            {
                Rules = [.. entries.OrderBy(static entry => entry.RuleGeometryId, StringComparer.Ordinal)],
            });
        }

        return result.ToImmutable();
    }

    private static Diagnostic Error(string code, string message, Guid templateId) =>
        new(
            code,
            DiagnosticSeverity.Error,
            message,
            new ModelPath("parameterization", templateId),
            ParameterizationDiagnosticCodes.HelpFor(code));

    private static ParameterizationTemplateEditResult Failure(
        ParameterizationTemplate template,
        string code,
        string message) =>
        new(template, [Error(code, message, template.Id.Value)]);

    private static ImmutableArray<Diagnostic> ProjectLevelTemplateDiagnostics(
        Project project,
        ParameterizationTemplate template) =>
        [
            .. ProjectValidator.Validate(project)
                .Where(diagnostic => diagnostic.Path is { } path &&
                    string.Equals(path.Domain, "parameterization", StringComparison.Ordinal)),
        ];

    private static ImmutableArray<Diagnostic> MergeDiagnostics(params ImmutableArray<Diagnostic>[] groups)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var bag = new DiagnosticBag();
        foreach (var diagnostic in groups.SelectMany(static group => group.IsDefault ? [] : group))
        {
            if (diagnostic is null)
            {
                continue;
            }

            var key = string.Create(
                CultureInfo.InvariantCulture,
                $"{diagnostic.Code}\u001f{(int)diagnostic.Severity}\u001f{diagnostic.Message}\u001f{diagnostic.Path?.Domain}\u001f{diagnostic.Path?.ObjectId}\u001f{diagnostic.Path?.Property}");
            if (seen.Add(key))
            {
                bag.Add(diagnostic);
            }
        }

        return bag.Sorted;
    }

    private static CompiledModel RequireModel(ParameterizationWorkspaceCompilation compilation)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        return compilation.Model
            ?? throw new InvalidOperationException("The workspace compilation did not produce a compiled model.");
    }

    private static PairEnergySet? FindPairSet(
        ParameterizationTemplate template,
        ParameterizationValueKind kind,
        string energyId)
    {
        var sets = kind == ParameterizationValueKind.StablePair
            ? template.StablePairSets
            : template.UnstablePairSets;
        return sets.IsDefault
            ? null
            : sets.FirstOrDefault(set =>
                set is not null && string.Equals(set.EnergyId, energyId, StringComparison.Ordinal));
    }

    private static PairEnergyEntry? FindPairEntry(
        PairEnergySet? set,
        ParticleId center,
        ParticleId partner,
        bool isChiral)
    {
        if (set?.Entries is not { IsDefaultOrEmpty: false } entries)
        {
            return null;
        }

        foreach (var entry in entries)
        {
            if (entry is null)
            {
                continue;
            }

            if (entry.CenterParticleId == center && entry.PartnerParticleId == partner)
            {
                return entry;
            }

            if (isChiral && entry.CenterParticleId == partner && entry.PartnerParticleId == center)
            {
                return entry;
            }
        }

        return null;
    }

    private static GroupEnergyEntry? FindGroupEntry(GroupEnergySet? set, ImmutableArray<ParticleId> occupation)
    {
        if (set?.Entries is not { IsDefaultOrEmpty: false } entries)
        {
            return null;
        }

        foreach (var entry in entries)
        {
            if (entry is null)
            {
                continue;
            }

            var candidate = entry.OccupationParticleIds.IsDefault
                ? ImmutableArray<ParticleId>.Empty
                : entry.OccupationParticleIds;
            if (candidate.SequenceEqual(occupation))
            {
                return entry;
            }
        }

        return null;
    }

    private static bool IsAllowedPairEntry(CompiledModel model, PairTableDescriptor descriptor, PairEnergyEntry entry)
    {
        if (!model.Particles.TryGetIndex(entry.CenterParticleId, out var center) ||
            !model.Particles.TryGetIndex(entry.PartnerParticleId, out var partner))
        {
            return false;
        }

        var ordered = Contains(descriptor.CenterMask, center) && Contains(descriptor.PartnerMask, partner);
        var mirrored = descriptor.IsChiral &&
                       Contains(descriptor.CenterMask, partner) && Contains(descriptor.PartnerMask, center);
        return ordered || mirrored;
    }

    private static ImmutableArray<ParticleId> EnumerateMaskParticles(
        ulong mask,
        ImmutableArray<CompiledParticle> particles)
    {
        var result = ImmutableArray.CreateBuilder<ParticleId>();
        for (var index = 1; index < particles.Length; index++)
        {
            if (Contains(mask, index))
            {
                result.Add(particles[index].Id);
            }
        }

        return result.ToImmutable();
    }

    private static IEnumerable<(int Center, int Partner)> EnumeratePairSlots(
        PairTableDescriptor descriptor,
        int particleCount)
    {
        if (!descriptor.IsChiral)
        {
            for (var center = 1; center < particleCount; center++)
            {
                if (!Contains(descriptor.CenterMask, center))
                {
                    continue;
                }

                for (var partner = 1; partner < particleCount; partner++)
                {
                    if (Contains(descriptor.PartnerMask, partner))
                    {
                        yield return (center, partner);
                    }
                }
            }

            yield break;
        }

        var seen = new HashSet<(int Center, int Partner)>();
        for (var center = 1; center < particleCount; center++)
        {
            if (!Contains(descriptor.CenterMask, center))
            {
                continue;
            }

            for (var partner = 1; partner < particleCount; partner++)
            {
                if (!Contains(descriptor.PartnerMask, partner))
                {
                    continue;
                }

                var pair = center <= partner ? (center, partner) : (partner, center);
                if (seen.Add(pair))
                {
                    yield return pair;
                }
            }
        }
    }

    private static HashSet<string> BuildOccupationKeys(CompiledModel model, CompiledClusterTable table)
    {
        var particles = model.Particles.Particles;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var occupation in table.Occupations)
        {
            keys.Add(OccupationKey(occupation.CanonicalTuple.Select(index => particles[index].Id)));
        }

        return keys;
    }

    private static string OccupationKey(IEnumerable<ParticleId> occupation) =>
        string.Join('/', occupation.Select(static id => id.Value.ToString("D", CultureInfo.InvariantCulture)));

    private static int CountChiralConflicts(ParameterizationTemplate template)
    {
        var conflicts = 0;
        foreach (var set in template.StablePairSets.Concat(template.UnstablePairSets))
        {
            if (set is null || !set.IsChiral || set.Entries is not { IsDefaultOrEmpty: false } entries)
            {
                continue;
            }

            var byPair = new Dictionary<(Guid Low, Guid High), HashSet<double>>();
            foreach (var entry in entries)
            {
                if (entry is null)
                {
                    continue;
                }

                var low = entry.CenterParticleId.Value.CompareTo(entry.PartnerParticleId.Value) <= 0
                    ? entry.CenterParticleId.Value
                    : entry.PartnerParticleId.Value;
                var high = low == entry.CenterParticleId.Value
                    ? entry.PartnerParticleId.Value
                    : entry.CenterParticleId.Value;
                if (!byPair.TryGetValue((low, high), out var values))
                {
                    values = [];
                    byPair[(low, high)] = values;
                }

                values.Add(entry.Energy.Value);
            }

            conflicts += byPair.Values.Count(static values => values.Count > 1);
        }

        return conflicts;
    }

    private static int CountChiralTables(ParameterizationTemplate template) =>
        template.StablePairSets.Concat(template.UnstablePairSets)
            .Count(static set => set is not null && set.IsChiral);

    private static ParameterizationFrequencyDistribution EmptyFrequencyDistribution() =>
        new(null, null, null, []);

    private static ParameterizationFrequencyDistribution BuildFrequencyDistribution(
        CompiledModel model,
        ParameterizationTemplate template)
    {
        var templateRules = new Dictionary<(TransitionKind Kind, Guid TransitionId), Dictionary<string, double>>();
        if (!template.TransitionRuleSets.IsDefault)
        {
            foreach (var set in template.TransitionRuleSets)
            {
                if (set is null || set.TransitionKind != TransitionKind.Kinetic || set.Rules.IsDefaultOrEmpty)
                {
                    continue;
                }

                var map = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var rule in set.Rules)
                {
                    if (rule is not null && rule.RuleGeometryId is not null)
                    {
                        map[rule.RuleGeometryId] = rule.Frequency.Value;
                    }
                }

                templateRules[(set.TransitionKind, set.TransitionId)] = map;
            }
        }

        var frequencies = new List<double>();
        foreach (var collection in model.Transitions.Collections)
        {
            if (collection.Transition.Kind != TransitionKind.Kinetic || collection.RuleIndices.IsDefault)
            {
                continue;
            }

            templateRules.TryGetValue((collection.Transition.Kind, collection.Transition.Id), out var overrides);
            foreach (var ruleIndex in collection.RuleIndices)
            {
                var rule = model.Transitions.Rules[ruleIndex];
                var effective = overrides is not null && overrides.TryGetValue(rule.RuleGeometryId, out var value)
                    ? value
                    : rule.FrequencyHz;
                frequencies.Add(effective);
            }
        }

        var buckets = BuildHistogramBuckets(frequencies);
        if (frequencies.Count == 0)
        {
            return new ParameterizationFrequencyDistribution(null, null, null, buckets);
        }

        frequencies.Sort();
        var middle = frequencies.Count / 2;
        var median = frequencies.Count % 2 == 1
            ? frequencies[middle]
            : 0.5 * (frequencies[middle - 1] + frequencies[middle]);
        return new ParameterizationFrequencyDistribution(
            frequencies[0],
            median,
            frequencies[^1],
            buckets);
    }

    private static ImmutableArray<ParameterizationFrequencyBucket> BuildHistogramBuckets(IReadOnlyList<double> values)
    {
        var definitions = new List<(string Label, double? Low, double? High)>
        {
            ("< 1e-3", null, 1e-3),
        };
        for (var exponent = -3; exponent <= 17; exponent++)
        {
            var low = Math.Pow(10, exponent);
            var high = Math.Pow(10, exponent + 1);
            definitions.Add((
                string.Create(CultureInfo.InvariantCulture, $"1e{exponent}–1e{exponent + 1}"),
                low,
                high));
        }

        definitions.Add((">= 1e18", 1e18, null));
        var counts = new int[definitions.Count];
        foreach (var value in values)
        {
            for (var index = 0; index < definitions.Count; index++)
            {
                var (_, low, high) = definitions[index];
                if ((low is null || value >= low) && (high is null || value < high))
                {
                    counts[index]++;
                    break;
                }
            }
        }

        return
        [
            .. definitions.Select((definition, index) =>
                new ParameterizationFrequencyBucket(definition.Label, definition.Low, definition.High, counts[index])),
        ];
    }

    private static string ComputeRuleCopyKey(CompiledTransitionModel transitions, CompiledJumpRule rule)
    {
        var direction = transitions.Directions[rule.DirectionIndex];
        var builder = new StringBuilder();
        builder.Append("mocassin/rule-copy-key/v1\u001f");
        builder.Append(rule.IsInverse ? "1" : "0");
        builder.Append('\u001f');
        foreach (var movement in rule.Movement.IsDefault ? [] : rule.Movement)
        {
            AppendPoint(builder, movement);
            builder.Append(';');
        }

        builder.Append('\u001f');
        foreach (var movement in direction.Movement.IsDefault ? [] : direction.Movement)
        {
            AppendPoint(builder, movement);
            builder.Append(';');
        }

        builder.Append('\u001f');
        foreach (var point in direction.Path.IsDefault ? [] : direction.Path)
        {
            builder.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"{point.A},{point.B},{point.C},{point.P};"));
        }

        builder.Append('\u001f');
        builder.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"{(long)rule.State0:x16},{(long)rule.State1:x16},{(long)rule.State2:x16}"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void AppendPoint(StringBuilder builder, Fractional3 point) =>
        builder.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"{point.A:R},{point.B:R},{point.C:R};"));

    private static bool Contains(ulong mask, int particleIndex) =>
        particleIndex > 0 && (mask & (1UL << particleIndex)) != 0;
}
