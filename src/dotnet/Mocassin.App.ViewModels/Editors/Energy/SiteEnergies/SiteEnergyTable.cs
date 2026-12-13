// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Units;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>One cell change for a block or CSV import.</summary>
internal readonly record struct SiteEnergyCellValue(CellSiteId SiteId, ParticleId ParticleId, double Value);

/// <summary>
/// The result of a site-energy table operation. <see cref="Code"/> is the reused ENM code when the failure is a
/// model problem; a null code means a UI/format problem only.
/// </summary>
internal sealed record SiteEnergyTableResult(
    bool IsSuccess,
    ImmutableArray<SiteEnergySet> Sets,
    string? Code = null,
    string? Error = null)
{
    /// <summary>Creates a successful result.</summary>
    public static SiteEnergyTableResult Ok(ImmutableArray<SiteEnergySet> sets) => new(true, sets);

    /// <summary>Creates a failed result.</summary>
    public static SiteEnergyTableResult Fail(string error, string? code = null) =>
        new(false, [], code, error);
}

/// <summary>
/// The pure site-energy table operations and the invalid-entry projection. The matrix, clipboard, and CSV paths
/// share this module; it never mutates the project and never builds a <c>ProjectChange</c>.
/// </summary>
internal static class SiteEnergyTable
{
    /// <summary>
    /// Gets the used custom particles in canonical order, excluding the implicit void and unknown particles.
    /// </summary>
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

    /// <summary>
    /// Gets one authored value, or zero when the entry is missing.
    /// </summary>
    public static double Value(ProjectModel project, CellSiteId siteId, ParticleId particleId)
    {
        ArgumentNullException.ThrowIfNull(project);
        var set = FindSiteSet(project, siteId);
        if (set is null || set.Entries.IsDefault)
        {
            return 0d;
        }

        return set.Entries.FirstOrDefault(entry => entry.ParticleId == particleId)?.Energy.Value ?? 0d;
    }

    /// <summary>
    /// Determines whether a particle can occupy a site.
    /// </summary>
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

    /// <summary>
    /// Sets one cell in the current table. The value zero removes the sparse entry.
    /// </summary>
    public static SiteEnergyTableResult SetCell(
        ProjectModel project,
        CellSiteId siteId,
        ParticleId particleId,
        double value)
    {
        if (!IsValidCombination(project, siteId, particleId))
        {
            return SiteEnergyTableResult.Fail(
                "The particle cannot occupy this site.",
                EnergyDiagnosticCodes.ForbiddenSiteEnergy);
        }

        if (!double.IsFinite(value)
            || value < EnergyLimits.MinEnergy.Value
            || value > EnergyLimits.MaxEnergy.Value)
        {
            return SiteEnergyTableResult.Fail(
                "Site energy must be finite and within -100..100 eV.",
                EnergyDiagnosticCodes.SiteEnergyOutOfRange);
        }

        return SiteEnergyTableResult.Ok(ApplyValues(
            project,
            [new SiteEnergyCellValue(siteId, particleId, value)],
            replaceAll: false));
    }

    /// <summary>Removes every site-energy set for the selected sites.</summary>
    public static SiteEnergyTableResult ClearRows(ProjectModel project, IEnumerable<CellSiteId> siteIds)
    {
        ArgumentNullException.ThrowIfNull(project);
        var ids = siteIds.ToHashSet();
        return SiteEnergyTableResult.Ok(Canonicalize(
            Sets(project).Where(set => !ids.Contains(set.SiteId))));
    }

    /// <summary>Removes a particle entry from every site where it is valid.</summary>
    public static SiteEnergyTableResult ClearColumns(ProjectModel project, IEnumerable<ParticleId> particleIds)
    {
        ArgumentNullException.ThrowIfNull(project);
        var ids = particleIds.ToHashSet();
        var sets = Sets(project).Select(set => set with
        {
            Entries = set.Entries.IsDefault
                ? []
                : [.. set.Entries.Where(entry => !ids.Contains(entry.ParticleId))],
        });
        return SiteEnergyTableResult.Ok(Canonicalize(sets));
    }

    /// <summary>
    /// Applies a rectangular block. Every value is validated before any change; a failure returns no sets.
    /// </summary>
    public static SiteEnergyTableResult ApplyBlock(
        ProjectModel project,
        IReadOnlyList<SiteEnergyCellValue> values)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(values);
        var duplicate = values
            .GroupBy(static value => (value.SiteId, value.ParticleId))
            .FirstOrDefault(static group => group.Count() > 1);
        if (duplicate is not null)
        {
            return SiteEnergyTableResult.Fail(
                "The block repeats a site/particle cell.",
                EnergyDiagnosticCodes.InvalidSiteEnergy);
        }

        foreach (var value in values)
        {
            var validation = ValidateCell(project, value);
            if (validation is not null)
            {
                return validation;
            }
        }

        return SiteEnergyTableResult.Ok(ApplyValues(project, values, replaceAll: false));
    }

    /// <summary>
    /// Builds a complete table from the listed non-zero values. Used by the CSV replace-all import.
    /// </summary>
    public static SiteEnergyTableResult ReplaceAll(
        ProjectModel project,
        IReadOnlyList<SiteEnergyCellValue> values)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(values);
        var duplicate = values
            .GroupBy(static value => (value.SiteId, value.ParticleId))
            .FirstOrDefault(static group => group.Count() > 1);
        if (duplicate is not null)
        {
            return SiteEnergyTableResult.Fail(
                "The import repeats a site/particle cell.",
                EnergyDiagnosticCodes.InvalidSiteEnergy);
        }

        foreach (var value in values)
        {
            var validation = ValidateCell(project, value);
            if (validation is not null)
            {
                return validation;
            }
        }

        return SiteEnergyTableResult.Ok(ApplyValues(project, values, replaceAll: true));
    }

    /// <summary>
    /// Builds the valid canonical table by keeping the first valid value per site/particle and omitting every
    /// invalid item. The remove-all card action uses this.
    /// </summary>
    public static ImmutableArray<SiteEnergySet> BuildRepairedTable(ProjectModel project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var knownParticles = KnownParticles(project);
        var sites = Sites(project).ToDictionary(static site => site.Id);
        var kept = new Dictionary<(CellSiteId SiteId, ParticleId ParticleId), double>();
        foreach (var set in Sets(project))
        {
            if (!sites.TryGetValue(set.SiteId, out var site) || set.Entries.IsDefault)
            {
                continue;
            }

            foreach (var entry in set.Entries)
            {
                if (entry.ParticleId == ParticleId.Void
                    || !knownParticles.Contains(entry.ParticleId)
                    || !IsValidCombination(project, set.SiteId, entry.ParticleId)
                    || !double.IsFinite(entry.Energy.Value)
                    || entry.Energy.Value < EnergyLimits.MinEnergy.Value
                    || entry.Energy.Value > EnergyLimits.MaxEnergy.Value)
                {
                    continue;
                }

                kept.TryAdd((set.SiteId, entry.ParticleId), entry.Energy.Value);
            }
        }

        var sets = kept
            .GroupBy(static pair => pair.Key.SiteId)
            .Select(group => new SiteEnergySet(
                group.Key,
                [.. group
                    .OrderBy(static pair => pair.Key.ParticleId.Value)
                    .Select(pair => new SiteEnergyEntry(
                        pair.Key.ParticleId,
                        new EnergyEv(pair.Value)))]));
        return Canonicalize(sets);
    }

    /// <summary>Lists every invalid stored item for the card and the edit/export gate.</summary>
    public static ImmutableArray<SiteEnergyInvalidEntry> InvalidEntries(ProjectModel project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var result = ImmutableArray.CreateBuilder<SiteEnergyInvalidEntry>();
        var sites = Sites(project).ToDictionary(static site => site.Id);
        var particles = KnownParticles(project);
        var grouped = Sets(project).GroupBy(static set => set.SiteId).ToDictionary(
            static group => group.Key,
            static group => group.ToArray());
        var pairs = new Dictionary<(CellSiteId SiteId, ParticleId ParticleId), List<double>>();

        foreach (var (siteId, sets) in grouped)
        {
            if (!sites.TryGetValue(siteId, out var site))
            {
                result.Add(new SiteEnergyInvalidEntry(
                    SiteEnergyInvalidKind.UnknownSite,
                    EnergyDiagnosticCodes.InvalidSiteEnergy,
                    $"Site-energy set references unknown site '{siteId:D}'.",
                    SiteId: siteId,
                    Values: [.. sets.SelectMany(static set => EntriesOrEmpty(set)
                        .Select(static entry => entry.Energy.Value))]));
                continue;
            }

            if (sets.Length > 1)
            {
                result.Add(new SiteEnergyInvalidEntry(
                    SiteEnergyInvalidKind.DuplicateSet,
                    EnergyDiagnosticCodes.InvalidSiteEnergy,
                    $"Site '{site.Name}' has more than one site-energy set.",
                    SiteId: siteId,
                    Values: [.. sets.SelectMany(static set => EntriesOrEmpty(set)
                        .Select(static entry => entry.Energy.Value))]));
            }

            foreach (var set in sets)
            {
                foreach (var entry in EntriesOrEmpty(set))
                {
                    var pair = (siteId, entry.ParticleId);
                    if (!pairs.TryGetValue(pair, out var values))
                    {
                        values = [];
                        pairs[pair] = values;
                    }

                    values.Add(entry.Energy.Value);
                    if (entry.ParticleId == ParticleId.Void || !particles.Contains(entry.ParticleId))
                    {
                        result.Add(new SiteEnergyInvalidEntry(
                            SiteEnergyInvalidKind.UnknownParticle,
                            EnergyDiagnosticCodes.InvalidSiteEnergy,
                            $"Site-energy entry references unknown particle '{entry.ParticleId:D}'.",
                            SiteId: siteId,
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
                            EnergyDiagnosticCodes.SiteEnergyOutOfRange,
                            "Site energy must be finite and within -100..100 eV.",
                            SiteId: siteId,
                            ParticleId: entry.ParticleId,
                            Values: [entry.Energy.Value]));
                    }

                    if (!IsValidCombination(project, siteId, entry.ParticleId))
                    {
                        result.Add(new SiteEnergyInvalidEntry(
                            SiteEnergyInvalidKind.Forbidden,
                            EnergyDiagnosticCodes.ForbiddenSiteEnergy,
                            $"Particle '{entry.ParticleId:D}' cannot occupy site '{siteId:D}'.",
                            SiteId: siteId,
                            ParticleId: entry.ParticleId,
                            Values: [entry.Energy.Value]));
                    }
                }
            }
        }

        foreach (var (pair, values) in pairs.Where(static pair => pair.Value.Count > 1))
        {
            result.Add(new SiteEnergyInvalidEntry(
                SiteEnergyInvalidKind.DuplicateEntry,
                EnergyDiagnosticCodes.InvalidSiteEnergy,
                $"Site '{pair.SiteId:D}' repeats the site energy for particle '{pair.ParticleId:D}'.",
                SiteId: pair.SiteId,
                ParticleId: pair.ParticleId,
                Values: [.. values]));
        }

        var particleSets = project.Model.ParticleSets.IsDefault
            ? []
            : project.Model.ParticleSets;
        foreach (var site in Sites(project))
        {
            var set = particleSets.FirstOrDefault(candidate => candidate.Id == site.ParticleSetId);
            if (set is not null && !set.ParticleIds.IsDefault && set.ParticleIds.Contains(ParticleId.Void))
            {
                result.Add(new SiteEnergyInvalidEntry(
                    SiteEnergyInvalidKind.VoidSet,
                    ParticleDiagnosticCodes.InvalidSetMembers,
                    $"Particle set '{set.Name}' contains the implicit void particle.",
                    SiteId: site.Id,
                    ParticleSetId: set.Id));
            }
        }

        return [.. result];
    }

    /// <summary>Determines whether the table has invalid data that gates editing and export.</summary>
    public static bool HasInvalidEntries(ProjectModel project) => InvalidEntries(project).Length > 0;

    private static SiteEnergyTableResult? ValidateCell(ProjectModel project, SiteEnergyCellValue value)
    {
        if (!IsValidCombination(project, value.SiteId, value.ParticleId))
        {
            return SiteEnergyTableResult.Fail(
                "The particle cannot occupy this site.",
                EnergyDiagnosticCodes.ForbiddenSiteEnergy);
        }

        if (!double.IsFinite(value.Value)
            || value.Value < EnergyLimits.MinEnergy.Value
            || value.Value > EnergyLimits.MaxEnergy.Value)
        {
            return SiteEnergyTableResult.Fail(
                "Site energy must be finite and within -100..100 eV.",
                EnergyDiagnosticCodes.SiteEnergyOutOfRange);
        }

        return null;
    }

    private static ImmutableArray<SiteEnergySet> ApplyValues(
        ProjectModel project,
        IReadOnlyList<SiteEnergyCellValue> values,
        bool replaceAll)
    {
        var sets = replaceAll
            ? []
            : Sets(project).Select(static set => set with
            {
                Entries = set.Entries.IsDefault ? [] : [.. set.Entries],
            }).ToList();
        foreach (var value in values)
        {
            var existing = sets.FirstOrDefault(set => set.SiteId == value.SiteId);
            var entries = existing?.Entries.IsDefault == false
                ? existing.Entries.Where(entry => entry.ParticleId != value.ParticleId).ToList()
                : [];
            if (value.Value != 0d)
            {
                entries.Add(new SiteEnergyEntry(value.ParticleId, new EnergyEv(value.Value)));
            }

            var replacement = new SiteEnergySet(
                value.SiteId,
                [.. entries.OrderBy(static entry => entry.ParticleId.Value)]);
            if (existing is null)
            {
                if (replacement.Entries.Length > 0)
                {
                    sets.Add(replacement);
                }
            }
            else
            {
                var index = sets.IndexOf(existing);
                if (replacement.Entries.Length == 0)
                {
                    sets.RemoveAt(index);
                }
                else
                {
                    sets[index] = replacement;
                }
            }
        }

        return Canonicalize(sets);
    }

    private static ImmutableArray<SiteEnergySet> Canonicalize(IEnumerable<SiteEnergySet> sets)
    {
        var canonical = sets
            .Select(set => set with
            {
                Entries = set.Entries.IsDefault
                    ? []
                    : [.. set.Entries
                        .OrderBy(static entry => entry.ParticleId.Value)
                        .GroupBy(static entry => entry.ParticleId)
                        .Select(static group => group.First())],
            })
            .Where(static set => set.Entries.Length > 0)
            .OrderBy(static set => set.SiteId.Value)
            .ToImmutableArray();
        return canonical;
    }

    private static ImmutableArray<SiteEnergyEntry> EntriesOrEmpty(SiteEnergySet set) =>
        set.Entries.IsDefault ? [] : set.Entries;

    private static ImmutableArray<CellSite> Sites(ProjectModel project) =>
        project.Model.Structure.Sites.IsDefault
            ? []
            : project.Model.Structure.Sites;

    private static ImmutableArray<SiteEnergySet> Sets(ProjectModel project) =>
        project.Model.SiteEnergies.IsDefault
            ? []
            : project.Model.SiteEnergies;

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

    private static SiteEnergySet? FindSiteSet(ProjectModel project, CellSiteId siteId) =>
        Sets(project).FirstOrDefault(set => set.SiteId == siteId);
}
