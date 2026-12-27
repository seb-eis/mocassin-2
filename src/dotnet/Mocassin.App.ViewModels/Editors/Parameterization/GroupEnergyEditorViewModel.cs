// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// One group-energy cluster row.
/// </summary>
/// <param name="Entry">The catalog entry.</param>
/// <param name="ClusterName">The cluster display name.</param>
/// <param name="CenterSiteName">The centre site name.</param>
internal sealed record GroupSetRowViewModel(
    ParameterizationGroupSetCatalogEntry Entry,
    string ClusterName,
    string CenterSiteName)
{
    /// <summary>Gets the occupation count text.</summary>
    public string SlotText => string.Create(
        CultureInfo.InvariantCulture,
        $"{Entry.ExplicitCount}/{Entry.OccupationCount}");

    /// <summary>Gets the status text.</summary>
    public string StatusText => Entry.HasUnsetSlots
        ? "Unset"
        : Entry.NonZeroCount > 0 ? "Non-default" : "Explicit default";
}

/// <summary>
/// One canonical group occupation row.
/// </summary>
/// <param name="Offset">The absolute slot offset.</param>
/// <param name="OccupationParticleIds">The occupation particles in site order.</param>
/// <param name="CenterParticleName">The centre particle name.</param>
/// <param name="SurroundingNames">The surrounding particle names.</param>
/// <param name="EquivalentCount">The number of equivalent raw occupations.</param>
/// <param name="TemplateValue">The stored energy, or null when unset.</param>
/// <param name="IsExplicit">Whether an explicit entry exists.</param>
internal sealed record GroupSlotRowViewModel(
    int Offset,
    ImmutableArray<ParticleId> OccupationParticleIds,
    string CenterParticleName,
    ImmutableArray<string> SurroundingNames,
    int EquivalentCount,
    double? TemplateValue,
    bool IsExplicit)
{
    /// <summary>Gets the occupation text.</summary>
    public string OccupationText => string.Join(" / ", new[] { CenterParticleName }.Concat(SurroundingNames));

    /// <summary>Gets the energy text.</summary>
    public string EnergyText => (TemplateValue ?? 0.0).ToString("G", CultureInfo.InvariantCulture);

    /// <summary>Gets the status text.</summary>
    public string StatusText => IsExplicit ? (TemplateValue == 0.0 ? "Explicit default" : "Explicit") : "Unset";
}

/// <summary>
/// The group-energy editor section: cluster/center grouping, canonical occupation rows with equivalent counts,
/// filters, paging, bulk fill/clear, and CSV exchange.
/// </summary>
internal sealed partial class GroupEnergyEditorViewModel : ObservableObject
{
    /// <summary>The row page size.</summary>
    public const int PageSize = 50;

    private readonly ParameterizationTemplateDetailViewModel detail;
    private readonly List<GroupSetRowViewModel> allGroups = [];
    private GroupSetRowViewModel? selectedGroup;
    private SiteFilterOption? selectedSiteFilter;
    private ParameterizationValueFilter valueFilter;
    private int pageIndex;
    private int totalCount;
    private GroupSlotRowViewModel? selectedRow;
    private string? statusMessage;
    private bool isBusy;
    private string bulkValueText = "0";
    private string selectedEnergyText = string.Empty;

    /// <summary>
    /// Initializes the group editor.
    /// </summary>
    /// <param name="detail">The owning template detail.</param>
    public GroupEnergyEditorViewModel(ParameterizationTemplateDetailViewModel detail)
    {
        this.detail = detail ?? throw new ArgumentNullException(nameof(detail));
        selectedSiteFilter = new SiteFilterOption(null, "All sites");
        PreviousPageCommand = new RelayCommand(() => MovePage(-1), () => pageIndex > 0);
        NextPageCommand = new RelayCommand(() => MovePage(1), () => pageIndex + 1 < PageCount);
        SetFilteredZeroCommand = new AsyncRelayCommand(SetFilteredZeroAsync, () => CanEditCurrent && SelectedGroup is not null);
        ClearEntriesCommand = new AsyncRelayCommand(ClearEntriesAsync, () => CanEditCurrent && SelectedGroup is not null);
        PasteValueCommand = new AsyncRelayCommand(PasteValueAsync, () => CanEditCurrent && SelectedGroup is not null);
        ImportCsvCommand = new AsyncRelayCommand(ImportCsvAsync, () => CanEditCurrent && SelectedGroup is not null);
        ExportCsvCommand = new AsyncRelayCommand(ExportCsvAsync, () => SelectedGroup is not null);
        ApplySelectedEnergyCommand = new RelayCommand(ApplySelectedEnergy, () => CanEditCurrent && SelectedRow is not null);
        ClearSelectedEnergyCommand = new RelayCommand(ClearSelectedEnergy, () => CanEditCurrent && SelectedRow is not null);
    }

    /// <summary>Gets the filtered cluster rows.</summary>
    public ObservableCollection<GroupSetRowViewModel> Groups { get; } = [];

    /// <summary>Gets the visible occupation rows.</summary>
    public ObservableCollection<GroupSlotRowViewModel> Rows { get; } = [];

    /// <summary>Gets the selected rows for bulk actions.</summary>
    public ObservableCollection<GroupSlotRowViewModel> SelectedRows { get; } = [];

    /// <summary>Gets the site filter options.</summary>
    public ObservableCollection<SiteFilterOption> SiteFilters { get; } = [];

    /// <summary>Gets the value filter options.</summary>
    public IReadOnlyList<ParameterizationValueFilter> ValueFilters { get; } =
        [ParameterizationValueFilter.All, ParameterizationValueFilter.Unset, ParameterizationValueFilter.NonZero];

    /// <summary>Gets a value indicating whether a compiled current template is available.</summary>
    public bool IsAvailable => detail.IsCurrentTemplate;

    /// <summary>Gets a value indicating whether editing is allowed.</summary>
    public bool CanEditCurrent => detail.Workspace.CanEdit && !detail.Workspace.HasStructuralProjectErrors && detail.IsCurrentTemplate;

    /// <summary>Gets or sets the selected site filter.</summary>
    public SiteFilterOption? SelectedSiteFilter
    {
        get => selectedSiteFilter;
        set
        {
            if (SetProperty(ref selectedSiteFilter, value) && value is not null)
            {
                ApplyFilters();
            }
        }
    }

    /// <summary>Gets or sets the value filter.</summary>
    public ParameterizationValueFilter ValueFilter
    {
        get => valueFilter;
        set
        {
            if (SetProperty(ref valueFilter, value))
            {
                ApplyFilters();
            }
        }
    }

    /// <summary>Gets or sets the selected cluster row.</summary>
    public GroupSetRowViewModel? SelectedGroup
    {
        get => selectedGroup;
        set
        {
            if (SetProperty(ref selectedGroup, value))
            {
                pageIndex = 0;
                LoadPage();
                NotifyCommands();
            }
        }
    }

    /// <summary>Gets or sets the selected occupation row.</summary>
    public GroupSlotRowViewModel? SelectedRow
    {
        get => selectedRow;
        set
        {
            if (SetProperty(ref selectedRow, value))
            {
                SelectedEnergyText = value?.EnergyText ?? string.Empty;
                ApplySelectedEnergyCommand.NotifyCanExecuteChanged();
                ClearSelectedEnergyCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets the selected row's editable energy text.</summary>
    public string SelectedEnergyText
    {
        get => selectedEnergyText;
        set => SetProperty(ref selectedEnergyText, value ?? string.Empty);
    }

    /// <summary>Gets the command that commits the selected row's energy text.</summary>
    public IRelayCommand ApplySelectedEnergyCommand { get; }

    /// <summary>Gets the command that clears the selected row's explicit entry.</summary>
    public IRelayCommand ClearSelectedEnergyCommand { get; }

    /// <summary>Gets or sets the bulk value text.</summary>
    public string BulkValueText
    {
        get => bulkValueText;
        set => SetProperty(ref bulkValueText, value ?? string.Empty);
    }

    /// <summary>Gets the zero-based page index.</summary>
    public int PageIndex
    {
        get => pageIndex;
        private set => SetProperty(ref pageIndex, value);
    }

    /// <summary>Gets the page count.</summary>
    public int PageCount => totalCount == 0 ? 0 : (totalCount + PageSize - 1) / PageSize;

    /// <summary>Gets the page text.</summary>
    public string PageText => totalCount == 0
        ? "0 of 0"
        : string.Create(
            CultureInfo.InvariantCulture,
            $"{pageIndex * PageSize + 1}–{Math.Min((pageIndex + 1) * PageSize, totalCount)} of {totalCount}");

    /// <summary>Gets or sets a value indicating whether a bulk operation is running.</summary>
    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
            {
                NotifyCommands();
            }
        }
    }

    /// <summary>Gets the inline status message.</summary>
    public string? StatusMessage
    {
        get => statusMessage;
        private set
        {
            if (SetProperty(ref statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    /// <summary>Gets a value indicating whether a status message is present.</summary>
    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>Gets the previous-page command.</summary>
    public IRelayCommand PreviousPageCommand { get; }

    /// <summary>Gets the next-page command.</summary>
    public IRelayCommand NextPageCommand { get; }

    /// <summary>Gets the bulk zero command.</summary>
    public IAsyncRelayCommand SetFilteredZeroCommand { get; }

    /// <summary>Gets the clear-entries command.</summary>
    public IAsyncRelayCommand ClearEntriesCommand { get; }

    /// <summary>Gets the bulk paste-value command.</summary>
    public IAsyncRelayCommand PasteValueCommand { get; }

    /// <summary>Gets the CSV import command.</summary>
    public IAsyncRelayCommand ImportCsvCommand { get; }

    /// <summary>Gets the CSV export command.</summary>
    public IAsyncRelayCommand ExportCsvCommand { get; }

    /// <summary>
    /// Refreshes the group catalog and visible page.
    /// </summary>
    public void Refresh()
    {
        StatusMessage = null;
        allGroups.Clear();
        SiteFilters.Clear();
        SiteFilters.Add(new SiteFilterOption(null, "All sites"));
        var project = detail.Workspace.Session.Project;
        var compilation = detail.Workspace.Compilation;
        var template = detail.Template;
        if (!detail.IsCurrentTemplate || compilation is not { IsSuccess: true } || template is null)
        {
            SelectedGroup = null;
            Groups.Clear();
            Rows.Clear();
            return;
        }

        var entries = detail.Workspace.Source.DescribeGroupSets(project, compilation, template);
        var previousId = selectedGroup?.Entry.ClusterEnergyId;
        foreach (var siteId in entries.Select(static entry => entry.CenterSiteId)
                     .Distinct()
                     .OrderBy(SiteName, StringComparer.OrdinalIgnoreCase))
        {
            SiteFilters.Add(new SiteFilterOption(siteId, SiteName(siteId)));
        }

        foreach (var entry in entries
                     .OrderBy(entry => ClusterName(entry.ClusterId), StringComparer.OrdinalIgnoreCase)
                     .ThenBy(entry => SiteName(entry.CenterSiteId), StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static entry => entry.ClusterEnergyId, StringComparer.Ordinal))
        {
            allGroups.Add(new GroupSetRowViewModel(
                entry,
                ClusterName(entry.ClusterId),
                SiteName(entry.CenterSiteId)));
        }

        ApplyFilters();
        SelectedGroup = previousId is null
            ? Groups.FirstOrDefault()
            : Groups.FirstOrDefault(row => string.Equals(row.Entry.ClusterEnergyId, previousId, StringComparison.Ordinal))
                ?? Groups.FirstOrDefault();
    }

    /// <summary>
    /// Sets one row's energy from text.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="text">The invariant energy text; blank clears.</param>
    /// <returns><see langword="true"/> when applied.</returns>
    public bool SetRowValue(GroupSlotRowViewModel row, string text)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanEditCurrent || detail.Template is not { } template || SelectedGroup is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return false;
        }

        if (!TryParseEnergy(text, out var value, out var error))
        {
            StatusMessage = error;
            return false;
        }

        var candidate = BuildCandidateWithValues(template, [(row.OccupationParticleIds, string.IsNullOrWhiteSpace(text) ? (double?)null : value)]);
        var result = detail.Workspace.CommitTemplate(candidate, "Set group energy", 8192);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
        return result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied;
    }

    /// <summary>
    /// Clears one row's explicit entry.
    /// </summary>
    /// <param name="row">The row.</param>
    public void ClearRow(GroupSlotRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanEditCurrent || detail.Template is not { } template || SelectedGroup is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var candidate = BuildCandidateWithValues(template, [(row.OccupationParticleIds, null)]);
        var result = detail.Workspace.CommitTemplate(candidate, "Clear group energy", 8192);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
    }

    private void ApplySelectedEnergy()
    {
        if (SelectedRow is { } row)
        {
            _ = SetRowValue(row, SelectedEnergyText);
            BindSelectedRowAgain(row);
        }
    }

    private void ClearSelectedEnergy()
    {
        if (SelectedRow is { } row)
        {
            ClearRow(row);
            BindSelectedRowAgain(row);
        }
    }

    private void BindSelectedRowAgain(GroupSlotRowViewModel row)
    {
        var key = row.OccupationParticleIds;
        var replacement = Rows.FirstOrDefault(candidate => candidate.OccupationParticleIds.SequenceEqual(key));
        if (replacement is not null && !ReferenceEquals(replacement, SelectedRow))
        {
            SelectedRow = replacement;
        }
    }

    private async Task SetFilteredZeroAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template || SelectedGroup is null ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        IsBusy = true;
        try
        {
            var slots = ReadAllSlots(compilation, template, SelectedGroup.Entry.ClusterEnergyId)
                .Where(row => ValueFilter switch
                {
                    ParameterizationValueFilter.Unset => !row.IsExplicit,
                    ParameterizationValueFilter.NonZero => row.IsExplicit && row.TemplateValue != 0.0,
                    _ => true,
                })
                .Select(static row => (row.OccupationParticleIds, (double?)0.0))
                .ToArray();
            var candidate = BuildCandidateWithValues(template, slots);
            var result = await detail.Workspace.CommitTemplateAsync(candidate, "Set filtered group energies to 0 eV", exactPreflight: true);
            StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ClearEntriesAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template || SelectedGroup is null ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var slots = ReadAllSlots(compilation, template, SelectedGroup.Entry.ClusterEnergyId)
            .Where(static row => row.IsExplicit)
            .Select(static row => (row.OccupationParticleIds, (double?)null))
            .ToArray();
        var candidate = BuildCandidateWithValues(template, slots);
        var result = await detail.Workspace.CommitTemplateAsync(candidate, "Clear group entries", exactPreflight: true);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
    }

    private async Task PasteValueAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template || SelectedGroup is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        if (!TryParseEnergy(BulkValueText, out var value, out var error))
        {
            StatusMessage = error;
            return;
        }

        var rows = SelectedRows.Count > 0 ? SelectedRows.ToArray() : Rows.ToArray();
        var candidate = BuildCandidateWithValues(
            template,
            rows.Select(row => (row.OccupationParticleIds, (double?)value)).ToArray());
        var result = await detail.Workspace.CommitTemplateAsync(candidate, "Fill group energies", exactPreflight: true);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
    }

    private async Task ExportCsvAsync()
    {
        if (SelectedGroup is null || detail.Template is not { } template ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = "Compile the model to export group energies.";
            return;
        }

        try
        {
            var text = ParameterizationValueCsv.FormatGroups(
                detail.Workspace.Session.Project,
                compilation,
                template,
                detail.Workspace.Source);
            var path = await detail.Workspace.Storage.PickSaveTextAsync("Export group energies", "group-energies.csv", "csv");
            if (path is null)
            {
                return;
            }

            await detail.Workspace.Storage.WriteTextAsync(path, text);
            StatusMessage = $"Exported {FileName(path)}.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            StatusMessage = $"The CSV could not be written: {exception.Message}";
        }
    }

    private async Task ImportCsvAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template || SelectedGroup is null ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        try
        {
            var path = await detail.Workspace.Storage.PickOpenTextAsync("Import group energies", "csv");
            if (path is null)
            {
                return;
            }

            var text = await detail.Workspace.Storage.ReadTextAsync(path);
            var parsed = ParameterizationValueCsv.ParseGroups(
                text,
                detail.Workspace.Session.Project,
                compilation,
                template,
                detail.Workspace.Source);
            if (!parsed.IsSuccess)
            {
                StatusMessage = parsed.Error;
                return;
            }

            var candidate = parsed.Apply(template);
            var result = await detail.Workspace.CommitTemplateAsync(candidate, "Import group energies", exactPreflight: true);
            StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied
                ? result.HasChange ? $"Imported {parsed.RowCount} group entries." : "No changes."
                : result.Message;
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            StatusMessage = $"The CSV could not be read: {exception.Message}";
        }
    }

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

        if (SelectedGroup is not null && !Groups.Contains(SelectedGroup))
        {
            SelectedGroup = Groups.FirstOrDefault();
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
