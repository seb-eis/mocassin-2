// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;
using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// Explicit-column CSV formatter/parser for pair, group, and kinetic-frequency snapshots.
/// </summary>
internal static class ParameterizationValueCsv
{
    private const int PageSize = 500;

    /// <summary>Formats pair entries (both kinds) as an explicit-column CSV.</summary>
    public static string FormatPairs(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        IParameterizationWorkspaceSource source)
    {
        var builder = new StringBuilder();
        builder.Append("kind,energyId,centerSiteId,partnerSiteId,distanceBucketFm,isChiral,centerParticleId,partnerParticleId,energyEv\n");
        var rows = new List<string>();
        foreach (var entry in source.DescribePairSets(project, compilation, template)
                     .OrderBy(static item => item.Kind)
                     .ThenBy(static item => item.EnergyId, StringComparer.Ordinal))
        {
            var slots = source.GetPairSetSlots(project, compilation, template, entry.Kind, entry.EnergyId);
            foreach (var slot in slots.RequiredSlots.Where(static slot => slot.IsExplicit)
                         .OrderBy(static slot => slot.CenterParticleId.Value)
                         .ThenBy(static slot => slot.PartnerParticleId.Value))
            {
                rows.Add(string.Join(
                    ',',
                    new[]
                    {
                        entry.Kind == ParameterizationValueKind.StablePair ? "stable" : "unstable",
                        entry.EnergyId,
                        entry.CenterSiteId.Value.ToString("D", CultureInfo.InvariantCulture),
                        entry.PartnerSiteId.Value.ToString("D", CultureInfo.InvariantCulture),
                        entry.DistanceBucketFm.ToString(CultureInfo.InvariantCulture),
                        entry.IsChiral ? "true" : "false",
                        slot.CenterParticleId.Value.ToString("D", CultureInfo.InvariantCulture),
                        slot.PartnerParticleId.Value.ToString("D", CultureInfo.InvariantCulture),
                        (slot.TemplateValue ?? 0.0).ToString("G", CultureInfo.InvariantCulture),
                    }));
            }
        }

        foreach (var row in rows)
        {
            builder.Append(row).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>Parses a pair-energy CSV and validates it against the compiled catalog.</summary>
    public static CsvImportResult ParsePairs(
        string text,
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        IParameterizationWorkspaceSource source)
    {
        const string header = "kind,energyId,centerSiteId,partnerSiteId,distanceBucketFm,isChiral,centerParticleId,partnerParticleId,energyEv";
        var parsed = ParseRows(text, header, 9);
        if (parsed.Error is not null)
        {
            return CsvImportResult.Fail(parsed.Error);
        }

        var catalog = source.DescribePairSets(project, compilation, template)
            .ToDictionary(static item => (item.Kind, item.EnergyId));
        var slotCache = new Dictionary<(ParameterizationValueKind, string), HashSet<(Guid, Guid)>>();
        var seen = new HashSet<(ParameterizationValueKind Kind, string SetId, Guid Center, Guid Partner)>();
        var rows = new List<(ParameterizationValueKind Kind, string EnergyId, Guid Center, Guid Partner, double Value)>();
        for (var index = 0; index < parsed.Rows.Count; index++)
        {
            var fields = parsed.Rows[index];
            var line = index + 2;
            var kind = fields[0] switch
            {
                "stable" => ParameterizationValueKind.StablePair,
                "unstable" => ParameterizationValueKind.UnstablePair,
                _ => (ParameterizationValueKind?)null,
            };
            if (kind is null)
            {
                return CsvImportResult.Fail($"Line {line}: kind must be 'stable' or 'unstable'.");
            }

            if (!IsStableId(fields[1]) ||
                !TryGuid(fields[2], out var centerSite) ||
                !TryGuid(fields[3], out var partnerSite) ||
                !int.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bucket) ||
                !bool.TryParse(fields[5], out var chiral) ||
                !TryGuid(fields[6], out var centerParticle) ||
                !TryGuid(fields[7], out var partnerParticle) ||
                !double.TryParse(fields[8], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                !double.IsFinite(value) ||
                value < EnergyLimits.MinEnergy.Value ||
                value > EnergyLimits.MaxEnergy.Value)
            {
                return CsvImportResult.Fail($"Line {line}: invalid pair CSV field, stable id, GUID, orbit flag, or energy.");
            }

            if (!catalog.TryGetValue((kind.Value, fields[1]), out var entry) ||
                entry.CenterSiteId.Value != centerSite ||
                entry.PartnerSiteId.Value != partnerSite ||
                entry.DistanceBucketFm != bucket ||
                entry.IsChiral != chiral)
            {
                return CsvImportResult.Fail($"Line {line}: pair set descriptor does not match the compiled catalog.");
            }

            var cacheKey = (kind.Value, fields[1]);
            if (!slotCache.TryGetValue(cacheKey, out var allowed))
            {
                var slots = source.GetPairSetSlots(project, compilation, template, kind.Value, fields[1]);
                allowed = [];
                foreach (var slot in slots.RequiredSlots)
                {
                    allowed.Add((slot.CenterParticleId.Value, slot.PartnerParticleId.Value));
                    allowed.Add((slot.PartnerParticleId.Value, slot.CenterParticleId.Value));
                }

                slotCache[cacheKey] = allowed;
            }

            if (!allowed.Contains((centerParticle, partnerParticle)))
            {
                return CsvImportResult.Fail($"Line {line}: particles are not a required slot of the pair set.");
            }

            var canonical = chiral && partnerParticle < centerParticle
                ? (partnerParticle, centerParticle)
                : (centerParticle, partnerParticle);
            if (!seen.Add((kind.Value, fields[1], canonical.Item1, canonical.Item2)))
            {
                return CsvImportResult.Fail($"Line {line}: duplicate pair value key (PRM014).");
            }

            if (!TemplateHasPairSet(template, kind.Value, fields[1]))
            {
                return CsvImportResult.Fail($"Line {line}: the template has no pair set for this identity.");
            }

            rows.Add((kind.Value, fields[1], centerParticle, partnerParticle, value));
        }

        return CsvImportResult.Ok(
            rows.Count,
            templateValue => ApplyPairs(template, rows));
    }

    /// <summary>Formats group entries as an explicit-column CSV.</summary>
    public static string FormatGroups(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        IParameterizationWorkspaceSource source)
    {
        var builder = new StringBuilder();
        builder.Append("clusterEnergyId,clusterId,centerSiteId,occupationParticleIds,energyEv\n");
        var rows = new List<string>();
        foreach (var entry in source.DescribeGroupSets(project, compilation, template)
                     .OrderBy(static item => item.ClusterEnergyId, StringComparer.Ordinal))
        {
            var slots = ReadAllGroupSlots(project, compilation, template, source, entry.ClusterEnergyId);
            foreach (var slot in slots.Where(static slot => slot.IsExplicit)
                         .OrderBy(static slot => string.Join(';', slot.OccupationParticleIds.Select(static id => id.Value.ToString("D", CultureInfo.InvariantCulture))), StringComparer.Ordinal))
            {
                var occupation = string.Join(
                    ';',
                    slot.OccupationParticleIds.Select(static id => id.Value.ToString("D", CultureInfo.InvariantCulture)));
                rows.Add(string.Join(
                    ',',
                    entry.ClusterEnergyId,
                    entry.ClusterId.Value.ToString("D", CultureInfo.InvariantCulture),
                    entry.CenterSiteId.Value.ToString("D", CultureInfo.InvariantCulture),
                    occupation,
                    (slot.TemplateValue ?? 0.0).ToString("G", CultureInfo.InvariantCulture)));
            }
        }

        foreach (var row in rows)
        {
            builder.Append(row).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>Parses a group-energy CSV and validates it against the compiled catalog.</summary>
    public static CsvImportResult ParseGroups(
        string text,
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        IParameterizationWorkspaceSource source)
    {
        const string header = "clusterEnergyId,clusterId,centerSiteId,occupationParticleIds,energyEv";
        var parsed = ParseRows(text, header, 5);
        if (parsed.Error is not null)
        {
            return CsvImportResult.Fail(parsed.Error);
        }

        var catalog = source.DescribeGroupSets(project, compilation, template)
            .ToDictionary(static item => item.ClusterEnergyId, StringComparer.Ordinal);
        var slotsCache = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var seen = new HashSet<(string ClusterEnergyId, string Occupation)>();
        var rows = new List<(string ClusterEnergyId, ImmutableArray<ParticleId> Occupation, double Value)>();
        for (var index = 0; index < parsed.Rows.Count; index++)
        {
            var fields = parsed.Rows[index];
            var line = index + 2;
            if (!IsStableId(fields[0]) ||
                !TryGuid(fields[1], out var clusterId) ||
                !TryGuid(fields[2], out var centerSite) ||
                string.IsNullOrWhiteSpace(fields[3]) ||
                !double.TryParse(fields[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                !double.IsFinite(value) ||
                value < EnergyLimits.MinEnergy.Value ||
                value > EnergyLimits.MaxEnergy.Value)
            {
                return CsvImportResult.Fail($"Line {line}: invalid group CSV field, stable id, GUID, occupation, or energy.");
            }

            if (!catalog.TryGetValue(fields[0], out var entry) ||
                entry.ClusterId.Value != clusterId ||
                entry.CenterSiteId.Value != centerSite)
            {
                return CsvImportResult.Fail($"Line {line}: group set descriptor does not match the compiled catalog.");
            }

            var occupationIds = new List<ParticleId>();
            foreach (var part in fields[3].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!TryGuid(part, out var particle))
                {
                    return CsvImportResult.Fail($"Line {line}: invalid occupation particle GUID '{part}'.");
                }

                occupationIds.Add(ParticleId.Create(particle));
            }

            var key = string.Join('/', occupationIds.Select(static id => id.Value.ToString("D", CultureInfo.InvariantCulture)));
            if (!slotsCache.TryGetValue(fields[0], out var allowed))
            {
                allowed = ReadAllGroupSlots(project, compilation, template, source, fields[0])
                    .Select(slot => string.Join('/', slot.OccupationParticleIds.Select(static id => id.Value.ToString("D", CultureInfo.InvariantCulture))))
                    .ToHashSet(StringComparer.Ordinal);
                slotsCache[fields[0]] = allowed;
            }

            if (!allowed.Contains(key))
            {
                return CsvImportResult.Fail($"Line {line}: the occupation tuple is not a canonical occupation of the cluster table.");
            }

            if (!seen.Add((fields[0], key)))
            {
                return CsvImportResult.Fail($"Line {line}: duplicate group value key (PRM014).");
            }

            if (!TemplateHasGroupSet(template, fields[0], clusterId, centerSite))
            {
                return CsvImportResult.Fail($"Line {line}: the template has no group set for this identity.");
            }

            rows.Add((fields[0], [.. occupationIds], value));
        }

        return CsvImportResult.Ok(rows.Count, templateValue => ApplyGroups(template, rows));
    }

    /// <summary>Formats kinetic rule frequencies as an explicit-column CSV.</summary>
    public static string FormatFrequencies(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        IParameterizationWorkspaceSource source)
    {
        var builder = new StringBuilder();
        builder.Append("transitionKind,transitionId,ruleGeometryId,frequencyHz\n");
        var rows = new List<string>();
        foreach (var entry in source.DescribeRuleSets(project, compilation, template)
                     .OrderBy(static item => item.TransitionId))
        {
            foreach (var slot in ReadAllRuleSlots(project, compilation, template, source, entry.TransitionId)
                         .Where(static slot => slot.IsExplicit)
                         .OrderBy(static slot => slot.RuleGeometryId, StringComparer.Ordinal))
            {
                rows.Add(string.Join(
                    ',',
                    "kinetic",
                    entry.TransitionId.ToString("D", CultureInfo.InvariantCulture),
                    slot.RuleGeometryId,
                    (slot.TemplateFrequencyHz ?? slot.EffectiveFrequencyHz).ToString("G", CultureInfo.InvariantCulture)));
            }
        }

        foreach (var row in rows)
        {
            builder.Append(row).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>Parses a rule-frequency CSV and validates it against the compiled catalog.</summary>
    public static CsvImportResult ParseFrequencies(
        string text,
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        IParameterizationWorkspaceSource source)
    {
        const string header = "transitionKind,transitionId,ruleGeometryId,frequencyHz";
        var parsed = ParseRows(text, header, 4);
        if (parsed.Error is not null)
        {
            return CsvImportResult.Fail(parsed.Error);
        }

        var catalog = source.DescribeRuleSets(project, compilation, template)
            .ToDictionary(static item => item.TransitionId);
        var ruleCache = new Dictionary<Guid, HashSet<string>>();
        var seen = new HashSet<(Guid TransitionId, string RuleId)>();
        var rows = new List<(Guid TransitionId, string RuleGeometryId, double Frequency)>();
        for (var index = 0; index < parsed.Rows.Count; index++)
        {
            var fields = parsed.Rows[index];
            var line = index + 2;
            if (!string.Equals(fields[0], "kinetic", StringComparison.Ordinal))
            {
                return CsvImportResult.Fail($"Line {line}: only kinetic rule frequencies are parameterizable (PRM011).");
            }

            if (!TryGuid(fields[1], out var transitionId) ||
                !IsStableId(fields[2]) ||
                !double.TryParse(fields[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var frequency) ||
                !double.IsFinite(frequency) ||
                frequency <= 0.0 ||
                !double.IsFinite(frequency * 1e12))
            {
                return CsvImportResult.Fail($"Line {line}: invalid transition id, rule id, or frequency (PRM005).");
            }

            if (!catalog.ContainsKey(transitionId))
            {
                return CsvImportResult.Fail($"Line {line}: transition is not a compiled kinetic collection.");
            }

            if (!ruleCache.TryGetValue(transitionId, out var allowed))
            {
                allowed = ReadAllRuleSlots(project, compilation, template, source, transitionId)
                    .Select(static slot => slot.RuleGeometryId)
                    .ToHashSet(StringComparer.Ordinal);
                ruleCache[transitionId] = allowed;
            }

            if (!allowed.Contains(fields[2]))
            {
                return CsvImportResult.Fail($"Line {line}: rule does not belong to the transition collection.");
            }

            if (!seen.Add((transitionId, fields[2])))
            {
                return CsvImportResult.Fail($"Line {line}: duplicate rule-frequency key (PRM014).");
            }

            if (!TemplateHasRuleSet(template, transitionId))
            {
                return CsvImportResult.Fail($"Line {line}: the template has no rule set for this transition.");
            }

            rows.Add((transitionId, fields[2], frequency));
        }

        return CsvImportResult.Ok(rows.Count, templateValue => ApplyFrequencies(template, rows));
    }

    private static ParameterizationTemplate ApplyPairs(
        ParameterizationTemplate template,
        IReadOnlyList<(ParameterizationValueKind Kind, string EnergyId, Guid Center, Guid Partner, double Value)> rows)
    {
        var stable = template.StablePairSets.IsDefault ? ImmutableArray<PairEnergySet>.Empty : template.StablePairSets;
        var unstable = template.UnstablePairSets.IsDefault ? ImmutableArray<PairEnergySet>.Empty : template.UnstablePairSets;
        return template with
        {
            StablePairSets = BuildPairSets(stable, ParameterizationValueKind.StablePair, rows),
            UnstablePairSets = BuildPairSets(unstable, ParameterizationValueKind.UnstablePair, rows),
        };
    }

    private static ImmutableArray<PairEnergySet> BuildPairSets(
        ImmutableArray<PairEnergySet> sets,
        ParameterizationValueKind kind,
        IReadOnlyList<(ParameterizationValueKind Kind, string EnergyId, Guid Center, Guid Partner, double Value)> rows) =>
        [
            .. sets.Select(set =>
            {
                if (set is null || !string.Equals(rows.FirstOrDefault(row => row.Kind == kind && row.EnergyId == set.EnergyId).EnergyId, set.EnergyId, StringComparison.Ordinal))
                {
                    return set is null ? null! : set with { Entries = [] };
                }

                var entries = rows.Where(row => row.Kind == kind && string.Equals(row.EnergyId, set.EnergyId, StringComparison.Ordinal))
                    .Select(row => new PairEnergyEntry(
                        ParticleId.Create(row.Center),
                        ParticleId.Create(row.Partner),
                        new EnergyEv(row.Value)))
                    .OrderBy(static entry => entry.CenterParticleId.Value)
                    .ThenBy(static entry => entry.PartnerParticleId.Value)
                    .ToImmutableArray();
                return set with { Entries = entries };
            }),
        ];

    private static ParameterizationTemplate ApplyGroups(
        ParameterizationTemplate template,
        IReadOnlyList<(string ClusterEnergyId, ImmutableArray<ParticleId> Occupation, double Value)> rows) =>
        template with
        {
            GroupSets =
            [
                .. (template.GroupSets.IsDefault ? ImmutableArray<GroupEnergySet>.Empty : template.GroupSets)
                    .Select(set =>
                    {
                        if (set is null)
                        {
                            return null!;
                        }

                        var entries = rows
                            .Where(row => string.Equals(row.ClusterEnergyId, set.ClusterEnergyId, StringComparison.Ordinal))
                            .Select(row => new GroupEnergyEntry(row.Occupation, new EnergyEv(row.Value)))
                            .ToImmutableArray();
                        return set with { Entries = entries };
                    }),
            ],
        };

    private static ParameterizationTemplate ApplyFrequencies(
        ParameterizationTemplate template,
        IReadOnlyList<(Guid TransitionId, string RuleGeometryId, double Frequency)> rows) =>
        template with
        {
            TransitionRuleSets =
            [
                .. (template.TransitionRuleSets.IsDefault ? ImmutableArray<TransitionRuleSet>.Empty : template.TransitionRuleSets)
                    .Select(set =>
                    {
                        if (set is null)
                        {
                            return null!;
                        }

                        var rules = set.TransitionKind == TransitionKind.Kinetic
                            ? rows.Where(row => row.TransitionId == set.TransitionId)
                                .Select(row => new RuleFrequencyEntry(row.RuleGeometryId, new FrequencyHz(row.Frequency)))
                                .OrderBy(static rule => rule.RuleGeometryId, StringComparer.Ordinal)
                                .ToImmutableArray()
                            : [];
                        return set with { Rules = rules };
                    }),
            ],
        };

    private static IEnumerable<ParameterizationGroupSlot> ReadAllGroupSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        IParameterizationWorkspaceSource source,
        string clusterEnergyId)
    {
        var offset = 0;
        while (true)
        {
            var page = source.GetGroupSetSlots(project, compilation, template, clusterEnergyId, offset, PageSize);
            if (page.Slots.IsDefaultOrEmpty)
            {
                yield break;
            }

            foreach (var slot in page.Slots)
            {
                yield return slot;
            }

            offset += page.Slots.Length;
            if (offset >= page.TotalCount)
            {
                yield break;
            }
        }
    }

    private static IEnumerable<ParameterizationRuleSlot> ReadAllRuleSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        IParameterizationWorkspaceSource source,
        Guid transitionId)
    {
        var offset = 0;
        while (true)
        {
            var page = source.GetRuleSetSlots(
                project,
                compilation,
                template,
                TransitionKind.Kinetic,
                transitionId,
                offset,
                PageSize);
            if (page.Slots.IsDefaultOrEmpty)
            {
                yield break;
            }

            foreach (var slot in page.Slots)
            {
                yield return slot;
            }

            offset += page.Slots.Length;
            if (offset >= page.TotalCount)
            {
                yield break;
            }
        }
    }

    private static bool TemplateHasPairSet(ParameterizationTemplate template, ParameterizationValueKind kind, string energyId)
    {
        var sets = kind == ParameterizationValueKind.StablePair ? template.StablePairSets : template.UnstablePairSets;
        return !sets.IsDefault && sets.Any(set => set is not null && string.Equals(set.EnergyId, energyId, StringComparison.Ordinal));
    }

    private static bool TemplateHasGroupSet(ParameterizationTemplate template, string id, Guid clusterId, Guid centerSiteId) =>
        !template.GroupSets.IsDefault &&
        template.GroupSets.Any(set =>
            set is not null &&
            string.Equals(set.ClusterEnergyId, id, StringComparison.Ordinal) &&
            set.ClusterId.Value == clusterId &&
            set.CenterSiteId.Value == centerSiteId);

    private static bool TemplateHasRuleSet(ParameterizationTemplate template, Guid transitionId) =>
        !template.TransitionRuleSets.IsDefault &&
        template.TransitionRuleSets.Any(set =>
            set is not null && set.TransitionKind == TransitionKind.Kinetic && set.TransitionId == transitionId);

    private static bool IsStableId(string value) =>
        value is { Length: 64 } && value.All(static character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool TryGuid(string text, out Guid value) =>
        Guid.TryParse(text, out value) && value != Guid.Empty;

    private static ParsedCsv ParseRows(string text, string expectedHeader, int columnCount)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new ParsedCsv([], "The CSV is empty.");
        }

        if (text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        if (lines.Length == 0 || !string.Equals(lines[0], expectedHeader, StringComparison.Ordinal))
        {
            return new ParsedCsv([], $"The header must be exactly '{expectedHeader}'.");
        }

        var rows = new List<string[]>();
        for (var index = 1; index < lines.Length; index++)
        {
            if (lines[index].Length == 0)
            {
                continue;
            }

            var fields = SplitLine(lines[index]);
            if (fields.Count != columnCount)
            {
                return new ParsedCsv([], $"Line {index + 1}: expected {columnCount} columns.");
            }

            rows.Add([.. fields]);
        }

        return new ParsedCsv(rows, null);
    }

    private static List<string> SplitLine(string line)
    {
        var fields = new List<string>();
        var builder = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < line.Length && line[index + 1] == '"')
                {
                    builder.Append('"');
                    index++;
                }
                else if (character == '"')
                {
                    quoted = false;
                }
                else
                {
                    builder.Append(character);
                }
            }
            else if (character == '"' && builder.Length == 0)
            {
                quoted = true;
            }
            else if (character == ',')
            {
                fields.Add(builder.ToString());
                builder.Clear();
            }
            else
            {
                builder.Append(character);
            }
        }

        fields.Add(builder.ToString());
        return fields;
    }

    private sealed record ParsedCsv(IReadOnlyList<string[]> Rows, string? Error);

    internal sealed class CsvImportResult
    {
        private readonly Func<ParameterizationTemplate, ParameterizationTemplate>? apply;

        private CsvImportResult(bool isSuccess, int rowCount, string? error, Func<ParameterizationTemplate, ParameterizationTemplate>? apply)
        {
            IsSuccess = isSuccess;
            RowCount = rowCount;
            Error = error;
            this.apply = apply;
        }

        public bool IsSuccess { get; }

        public int RowCount { get; }

        public string? Error { get; }

        public static CsvImportResult Fail(string error) => new(false, 0, error, null);

        public static CsvImportResult Ok(int rowCount, Func<ParameterizationTemplate, ParameterizationTemplate> apply) =>
            new(true, rowCount, null, apply);

        public ParameterizationTemplate Apply(ParameterizationTemplate template) =>
            apply is null ? template : apply(template);
    }
}
