// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Units;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>One cell change for a block or CSV import.</summary>
internal readonly record struct SiteEnergyCellValue(CellSiteId SiteId, ParticleId ParticleId, double Value);

/// <summary>
/// The result of a site-energy table operation. <see cref="Code"/> is the PRM code when the failure is a
/// template problem; a null code means a UI/format problem only.
/// </summary>
internal sealed record SiteEnergyTableResult(
    bool IsSuccess,
    ImmutableArray<SiteEnergyValue> Entries,
    string? Code = null,
    string? Error = null)
{
    public static SiteEnergyTableResult Ok(ImmutableArray<SiteEnergyValue> entries) => new(true, entries);
    public static SiteEnergyTableResult Fail(string error, string? code = null) => new(false, [], code, error);
}

internal static class SiteEnergyTable
{
    public static ImmutableArray<ParticleId> UsedParticles(ProjectModel project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var known = KnownParticles(project);
        var ids = new HashSet<ParticleId>();
        foreach (var site in Sites(project))
        {
            if (FindSet(project, site.ParticleSetId) is not { } set || set.ParticleIds.IsDefault)
            {
                continue;
            }

            foreach (var particleId in set.ParticleIds)
            {
                if (particleId != ParticleId.Void && known.Contains(particleId))
                {
                    ids.Add(particleId);
                }
            }
        }

        return [.. ids.OrderBy(static id => id.Value)];
    }

    public static double Value(ParameterizationTemplate? template, CellSiteId siteId, ParticleId particleId)
    {
        if (template is null || template.SiteEnergies.IsDefaultOrEmpty)
        {
            return 0d;
        }

        return template.SiteEnergies.FirstOrDefault(
            entry => entry is not null
                && entry.SiteId == siteId
                && entry.ParticleId == particleId)?.Energy.Value ?? 0d;
    }

    public static bool IsValidCombination(ProjectModel project, CellSiteId siteId, ParticleId particleId)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (particleId == ParticleId.Void || !KnownParticles(project).Contains(particleId))
        {
            return false;
        }

        var site = Sites(project).FirstOrDefault(candidate => candidate.Id == siteId);
        if (site is null || FindSet(project, site.ParticleSetId) is not { } set || set.ParticleIds.IsDefault)
        {
            return false;
        }

        return set.ParticleIds.Contains(particleId);
    }

    public static SiteEnergyTableResult SetCell(
        ProjectModel project,
        ParameterizationTemplate template,
        CellSiteId siteId,
        ParticleId particleId,
        double value)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        if (!IsValidCombination(project, siteId, particleId))
        {
            return SiteEnergyTableResult.Fail(
                "The particle cannot occupy this site.",
                ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget);
        }

        if (!double.IsFinite(value)
            || value < EnergyLimits.MinEnergy.Value
            || value > EnergyLimits.MaxEnergy.Value)
        {
            return SiteEnergyTableResult.Fail(
                "Site energy must be finite and within -100..100 eV.",
                ParameterizationDiagnosticCodes.InvalidEnergy);
        }

        return SiteEnergyTableResult.Ok(ApplyValues(
            template,
            [new SiteEnergyCellValue(siteId, particleId, value)],
            replaceAll: false));
    }

    public static SiteEnergyTableResult ClearRows(ParameterizationTemplate template, IEnumerable<CellSiteId> siteIds)
    {
        ArgumentNullException.ThrowIfNull(template);
        var ids = siteIds.ToHashSet();
        return SiteEnergyTableResult.Ok(Canonicalize(
            Entries(template).Where(entry => !ids.Contains(entry.SiteId))));
    }

    public static SiteEnergyTableResult ClearColumns(ParameterizationTemplate template, IEnumerable<ParticleId> particleIds)
    {
        ArgumentNullException.ThrowIfNull(template);
        var ids = particleIds.ToHashSet();
        return SiteEnergyTableResult.Ok(Canonicalize(
            Entries(template).Where(entry => !ids.Contains(entry.ParticleId))));
    }

    public static SiteEnergyTableResult ApplyBlock(
        ProjectModel project,
        ParameterizationTemplate template,
        IReadOnlyList<SiteEnergyCellValue> values)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        var duplicate = values.GroupBy(static value => (value.SiteId, value.ParticleId))
            .FirstOrDefault(static group => group.Count() > 1);
        if (duplicate is not null)
        {
            return SiteEnergyTableResult.Fail(
                "The block repeats a site/particle cell.",
                ParameterizationDiagnosticCodes.InvalidKey);
        }

        foreach (var value in values)
        {
            var validation = ValidateCell(project, value);
            if (validation is not null)
            {
                return validation;
            }
        }

        return SiteEnergyTableResult.Ok(ApplyValues(template, values, replaceAll: false));
    }

    public static SiteEnergyTableResult ReplaceAll(
        ProjectModel project,
        ParameterizationTemplate template,
        IReadOnlyList<SiteEnergyCellValue> values)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        var duplicate = values.GroupBy(static value => (value.SiteId, value.ParticleId))
            .FirstOrDefault(static group => group.Count() > 1);
        if (duplicate is not null)
        {
            return SiteEnergyTableResult.Fail(
                "The import repeats a site/particle cell.",
                ParameterizationDiagnosticCodes.InvalidKey);
        }

        foreach (var value in values)
        {
            var validation = ValidateCell(project, value);
            if (validation is not null)
            {
                return validation;
            }
        }

        return SiteEnergyTableResult.Ok(ApplyValues(template, values, replaceAll: true));
    }

    public static ImmutableArray<SiteEnergyValue> BuildRepairedEntries(
        ProjectModel project,
        ParameterizationTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        var knownParticles = KnownParticles(project);
        var sites = Sites(project).ToDictionary(static site => site.Id);
        var kept = new HashSet<(CellSiteId SiteId, ParticleId ParticleId)>();
        var repaired = ImmutableArray.CreateBuilder<SiteEnergyValue>();
        foreach (var entry in Entries(template))
        {
            if (!sites.ContainsKey(entry.SiteId)
                || entry.ParticleId == ParticleId.Void
                || !knownParticles.Contains(entry.ParticleId)
                || !IsValidCombination(project, entry.SiteId, entry.ParticleId)
                || !double.IsFinite(entry.Energy.Value)
                || entry.Energy.Value < EnergyLimits.MinEnergy.Value
                || entry.Energy.Value > EnergyLimits.MaxEnergy.Value
                || !kept.Add((entry.SiteId, entry.ParticleId)))
            {
                continue;
            }

            repaired.Add(entry);
        }

        return Canonicalize(repaired);
    }

    public static ImmutableArray<SiteEnergyInvalidEntry> InvalidEntries(
        ProjectModel project,
        ParameterizationTemplate? template)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (template is null || template.SiteEnergies.IsDefaultOrEmpty)
        {
            return [];
        }

        var result = ImmutableArray.CreateBuilder<SiteEnergyInvalidEntry>();
        var sites = Sites(project).ToDictionary(static site => site.Id);
        var particles = KnownParticles(project);
        var counts = new Dictionary<(CellSiteId SiteId, ParticleId ParticleId), int>();
        foreach (var entry in template.SiteEnergies)
        {
            if (entry is null)
            {
                continue;
            }

            var pair = (entry.SiteId, entry.ParticleId);
            counts[pair] = counts.GetValueOrDefault(pair) + 1;
            if (!sites.TryGetValue(entry.SiteId, out var site))
            {
                result.Add(new SiteEnergyInvalidEntry(
                    SiteEnergyInvalidKind.UnknownSite,
                    ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget,
                    $"Site-energy entry references unknown site '{entry.SiteId:D}'.",
                    SiteId: entry.SiteId,
                    ParticleId: entry.ParticleId,
                    Values: [entry.Energy.Value]));
                continue;
            }

            if (entry.ParticleId == ParticleId.Void || !particles.Contains(entry.ParticleId))
            {
                result.Add(new SiteEnergyInvalidEntry(
                    SiteEnergyInvalidKind.UnknownParticle,
                    ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget,
                    $"Site-energy entry references unknown particle '{entry.ParticleId:D}'.",
                    SiteId: entry.SiteId,
                    ParticleId: entry.ParticleId,
                    Values: [entry.Energy.Value]));
                continue;
            }

            if (!double.IsFinite(entry.Energy.Value)
                || entry.Energy.Value < EnergyLimits.MinEnergy.Value
                || entry.Energy.Value > EnergyLimits.MaxEnergy.Value)
            {
                result.Add(new SiteEnergyInvalidEntry(
                    SiteEnergyInvalidKind.OutOfRange,
                    ParameterizationDiagnosticCodes.InvalidEnergy,
                    "Site energy must be finite and within -100..100 eV.",
                    SiteId: entry.SiteId,
                    ParticleId: entry.ParticleId,
                    Values: [entry.Energy.Value]));
            }

            if (!IsValidCombination(project, entry.SiteId, entry.ParticleId))
            {
                result.Add(new SiteEnergyInvalidEntry(
                    SiteEnergyInvalidKind.Forbidden,
                    ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget,
                    $"Particle '{entry.ParticleId:D}' cannot occupy site '{entry.SiteId:D}' (site '{site.Name}').",
                    SiteId: entry.SiteId,
                    ParticleId: entry.ParticleId,
                    Values: [entry.Energy.Value]));
            }
        }

        foreach (var (pair, count) in counts.Where(static pair => pair.Value > 1))
        {
            result.Add(new SiteEnergyInvalidEntry(
                SiteEnergyInvalidKind.DuplicateEntry,
                ParameterizationDiagnosticCodes.InvalidKey,
                $"Site '{pair.SiteId:D}' repeats the site energy for particle '{pair.ParticleId:D}'.",
                SiteId: pair.SiteId,
                ParticleId: pair.ParticleId,
                Values: [.. template.SiteEnergies
                    .Where(entry => entry is not null
                        && entry.SiteId == pair.SiteId
                        && entry.ParticleId == pair.ParticleId)
                    .Select(static entry => entry.Energy.Value)]));
        }

        return [.. result];
    }

    public static bool HasInvalidEntries(ProjectModel project, ParameterizationTemplate? template) =>
        InvalidEntries(project, template).Length > 0;

    private static SiteEnergyTableResult? ValidateCell(ProjectModel project, SiteEnergyCellValue value)
    {
        if (!IsValidCombination(project, value.SiteId, value.ParticleId))
        {
            return SiteEnergyTableResult.Fail(
                "The particle cannot occupy this site.",
                ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget);
        }

        if (!double.IsFinite(value.Value)
            || value.Value < EnergyLimits.MinEnergy.Value
            || value.Value > EnergyLimits.MaxEnergy.Value)
        {
            return SiteEnergyTableResult.Fail(
                "Site energy must be finite and within -100..100 eV.",
                ParameterizationDiagnosticCodes.InvalidEnergy);
        }

        return null;
    }

    private static ImmutableArray<SiteEnergyValue> ApplyValues(
        ParameterizationTemplate template,
        IReadOnlyList<SiteEnergyCellValue> values,
        bool replaceAll)
    {
        var entries = replaceAll
            ? new List<SiteEnergyValue>()
            : [.. Entries(template)];
        foreach (var value in values)
        {
            entries.RemoveAll(entry =>
                entry.SiteId == value.SiteId && entry.ParticleId == value.ParticleId);
            if (value.Value != 0d)
            {
                entries.Add(new SiteEnergyValue(
                    value.SiteId,
                    value.ParticleId,
                    new EnergyEv(value.Value)));
            }
        }

        return Canonicalize(entries);
    }

    private static ImmutableArray<SiteEnergyValue> Canonicalize(IEnumerable<SiteEnergyValue> entries)
    {
        var seen = new HashSet<(CellSiteId SiteId, ParticleId ParticleId)>();
        return
        [
            .. entries
                .Where(static entry => entry is not null)
                .OrderBy(static entry => entry.SiteId.Value)
                .ThenBy(static entry => entry.ParticleId.Value)
                .Where(entry => seen.Add((entry.SiteId, entry.ParticleId))),
        ];
    }

    private static ImmutableArray<SiteEnergyValue> Entries(ParameterizationTemplate template) =>
        template.SiteEnergies.IsDefaultOrEmpty
            ? []
            : [.. template.SiteEnergies.Where(static entry => entry is not null)];

    private static ImmutableArray<CellSite> Sites(ProjectModel project) =>
        project.Model.Structure.Sites.IsDefault
            ? []
            : project.Model.Structure.Sites;

    private static HashSet<ParticleId> KnownParticles(ProjectModel project)
    {
        var particles = project.Model.Particles.IsDefault ? [] : project.Model.Particles;
        return [.. particles.Select(static particle => particle.Id)];
    }

    private static ParticleSet? FindSet(ProjectModel project, ParticleSetId id)
    {
        var sets = project.Model.ParticleSets.IsDefault ? [] : project.Model.ParticleSets;
        return sets.FirstOrDefault(candidate => candidate.Id == id);
    }
}
