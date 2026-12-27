// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

internal sealed partial class GroupEnergyEditorViewModel
{
    private ParameterizationTemplate BuildCandidateWithValues(
        ParameterizationTemplate template,
        IReadOnlyList<(ImmutableArray<ParticleId> Occupation, double? Value)> changes)
    {
        var clusterEnergyId = SelectedGroup!.Entry.ClusterEnergyId;
        var setIndex = -1;
        for (var index = 0; index < template.GroupSets.Length; index++)
        {
            if (template.GroupSets[index] is { } matchingSet &&
                string.Equals(matchingSet.ClusterEnergyId, clusterEnergyId, StringComparison.Ordinal))
            {
                setIndex = index;
                break;
            }
        }

        if (setIndex < 0)
        {
            StatusMessage = "The template has no group set for the selected cluster.";
            return template;
        }

        var set = template.GroupSets[setIndex];
        var entries = (set.Entries.IsDefault ? ImmutableArray<GroupEnergyEntry>.Empty : set.Entries).ToList();
        foreach (var (occupation, value) in changes)
        {
            entries.RemoveAll(entry => entry is not null && entry.OccupationParticleIds.SequenceEqual(occupation));
            if (value is { } energy)
            {
                entries.Add(new GroupEnergyEntry(occupation, new EnergyEv(energy)));
            }
        }

        var updatedSet = set with
        {
            Entries = [.. entries
                .Where(static entry => entry is not null)
                .OrderBy(static entry => entry.OccupationParticleIds, OccupationParticleComparer.Instance)],
        };
        var sets = template.GroupSets.ToBuilder();
        sets[setIndex] = updatedSet;
        return template with { GroupSets = sets.ToImmutable() };
    }

    private IEnumerable<GroupSlotRowViewModel> ReadAllSlots(
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        string clusterEnergyId)
    {
        var offset = 0;
        while (true)
        {
            var page = detail.Workspace.Source.GetGroupSetSlots(
                detail.Workspace.Session.Project,
                compilation,
                template,
                clusterEnergyId,
                offset,
                500);
            if (page.Slots.IsDefaultOrEmpty)
            {
                yield break;
            }

            foreach (var slot in page.Slots)
            {
                yield return MapRow(slot, offset);
                offset++;
            }

            if (offset >= page.TotalCount)
            {
                yield break;
            }
        }
    }

    private void ApplyFilters()
    {
        IEnumerable<GroupSetRowViewModel> query = allGroups;
        if (SelectedSiteFilter?.SiteId is { } siteId)
        {
            query = query.Where(row => row.Entry.CenterSiteId == siteId);
        }

        query = ValueFilter switch
        {
            ParameterizationValueFilter.Unset => query.Where(static row => row.Entry.HasUnsetSlots),
            ParameterizationValueFilter.NonZero => query.Where(static row => row.Entry.NonZeroCount > 0),
            _ => query,
        };
        Groups.Clear();
        foreach (var row in query)
        {
            Groups.Add(row);
        }

        if (Groups.Count > 0 && (SelectedGroup is null || !Groups.Contains(SelectedGroup)))
        {
            SelectedGroup = Groups.FirstOrDefault();
        }
        else if (Groups.Count == 0 && SelectedGroup is not null)
        {
            SelectedGroup = null;
        }
    }

    /// <summary>
    /// Finds and selects one canonical occupation row across the paged table.
    /// </summary>
    /// <param name="occupation">The occupation particle ids in site order.</param>
    /// <param name="focus">Whether the request is a focus request.</param>
    /// <returns><see langword="true"/> when the occupation row exists.</returns>
    public bool TrySelectOccupation(IReadOnlyList<ParticleId> occupation, bool focus)
    {
        _ = focus;
        if (SelectedGroup is null ||
            detail.Template is null ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            return false;
        }

        var offset = 0;
        while (true)
        {
            var page = detail.Workspace.Source.GetGroupSetSlots(
                detail.Workspace.Session.Project,
                compilation,
                detail.Template,
                SelectedGroup.Entry.ClusterEnergyId,
                offset,
                PageSize);
            if (page.Slots.IsDefaultOrEmpty)
            {
                return false;
            }

            for (var index = 0; index < page.Slots.Length; index++)
            {
                var slot = page.Slots[index];
                if (!slot.OccupationParticleIds.SequenceEqual(occupation))
                {
                    continue;
                }

                PageIndex = (offset + index) / PageSize;
                LoadPage();
                var wantedOffset = offset + index;
                SelectedRow = Rows.FirstOrDefault(row => row.Offset == wantedOffset)
                    ?? Rows.FirstOrDefault(row => row.OccupationParticleIds.SequenceEqual(occupation));
                return SelectedRow is not null;
            }

            offset += page.Slots.Length;
            if (offset >= page.TotalCount)
            {
                return false;
            }
        }
    }

    private void LoadPage()
    {
        var previousOccupation = SelectedRow?.OccupationParticleIds;
        Rows.Clear();
        SelectedRow = null;
        totalCount = 0;
        if (SelectedGroup is null ||
            detail.Template is null ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            OnPropertyChanged(nameof(PageText));
            OnPropertyChanged(nameof(PageCount));
            return;
        }

        var page = detail.Workspace.Source.GetGroupSetSlots(
            detail.Workspace.Session.Project,
            compilation,
            detail.Template,
            SelectedGroup.Entry.ClusterEnergyId,
            pageIndex * PageSize,
            PageSize);
        totalCount = page.TotalCount;
        foreach (var slot in page.Slots)
        {
            Rows.Add(MapRow(slot, page.Offset + Rows.Count));
        }

        if (previousOccupation is { IsDefaultOrEmpty: false } key)
        {
            SelectedRow = Rows.FirstOrDefault(row => row.OccupationParticleIds.SequenceEqual(key))
                ?? Rows.FirstOrDefault();
        }
        else
        {
            SelectedRow = Rows.FirstOrDefault();
        }

        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(PageCount));
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    private GroupSlotRowViewModel MapRow(ParameterizationGroupSlot slot, int offset)
    {
        var names = slot.OccupationParticleIds.Select(ParticleName).ToArray();
        return new GroupSlotRowViewModel(
            offset,
            slot.OccupationParticleIds,
            names.Length > 0 ? names[0] : string.Empty,
            names.Length > 1 ? [.. names.Skip(1)] : [],
            slot.EquivalentCount,
            slot.TemplateValue,
            slot.IsExplicit);
    }

    private void MovePage(int delta)
    {
        var next = Math.Clamp(pageIndex + delta, 0, Math.Max(0, PageCount - 1));
        if (next == pageIndex)
        {
            return;
        }

        PageIndex = next;
        LoadPage();
    }

    private static bool TryParseEnergy(string text, out double value, out string? error)
    {
        value = 0.0;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0.0;
            return true;
        }

        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            !double.IsFinite(value))
        {
            error = "Enter a finite invariant number or leave the field blank.";
            return false;
        }

        if (value < EnergyLimits.MinEnergy.Value || value > EnergyLimits.MaxEnergy.Value)
        {
            error = "Group energy must be within -100..100 eV.";
            return false;
        }

        return true;
    }

    private string SiteName(CellSiteId id) =>
        detail.Workspace.Session.Project.Structure.Sites.FirstOrDefault(site => site.Id == id)?.Name
        ?? id.Value.ToString("D", CultureInfo.InvariantCulture);

    private string ClusterName(ClusterId id) =>
        detail.Workspace.Session.Project.Clusters.FirstOrDefault(cluster => cluster.Id == id)?.Name
        ?? id.Value.ToString("D", CultureInfo.InvariantCulture);

    private string ParticleName(ParticleId id) =>
        id == ParticleId.Void
            ? "∅"
            : detail.Workspace.Session.Project.Particles.FirstOrDefault(particle => particle.Id == id)?.Name
                ?? id.Value.ToString("D", CultureInfo.InvariantCulture);

    private static string FileName(string path)
    {
        var normalized = path.Replace('\\', '/');
        var index = normalized.LastIndexOf('/');
        return index >= 0 ? normalized[(index + 1)..] : normalized;
    }

    private void NotifyCommands()
    {
        SetFilteredZeroCommand.NotifyCanExecuteChanged();
        ClearEntriesCommand.NotifyCanExecuteChanged();
        PasteValueCommand.NotifyCanExecuteChanged();
        ApplySelectedEnergyCommand.NotifyCanExecuteChanged();
        ClearSelectedEnergyCommand.NotifyCanExecuteChanged();
        ImportCsvCommand.NotifyCanExecuteChanged();
        ExportCsvCommand.NotifyCanExecuteChanged();
    }

    private sealed class OccupationParticleComparer : IComparer<ImmutableArray<ParticleId>>
    {
        public static OccupationParticleComparer Instance { get; } = new();

        public int Compare(ImmutableArray<ParticleId> x, ImmutableArray<ParticleId> y)
        {
            var common = Math.Min(x.IsDefault ? 0 : x.Length, y.IsDefault ? 0 : y.Length);
            for (var index = 0; index < common; index++)
            {
                var comparison = x[index].Value.CompareTo(y[index].Value);
                if (comparison != 0)
                {
                    return comparison;
                }
            }

            return (x.IsDefault ? 0 : x.Length).CompareTo(y.IsDefault ? 0 : y.Length);
        }
    }
}
