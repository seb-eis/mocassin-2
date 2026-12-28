// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The editable interaction-filter list and selected-row detail state used by the stable and unstable
/// environment forms. It is a nested editor surface, not a second document-level model table.
/// </summary>
internal sealed partial class EnergyFilterTableViewModel : ObservableObject
{
    private readonly bool stableEnvironment;
    private readonly CellSiteId? fixedSiteA;
    private ImmutableArray<CellSite> stableSites = [];
    private ImmutableArray<CellSite> siteAOptions = [];
    private EnergyFilterRowViewModel? selectedRow;
    private bool isFormValid = true;
    private string? statusMessage;
    private bool isRefreshing;
    private double lastCutoff;

    /// <summary>
    /// Initializes a filter table.
    /// </summary>
    /// <param name="stableEnvironment">Whether the table belongs to the symmetric stable environment.</param>
    /// <param name="fixedSiteA">The fixed centre site for an unstable environment, or null.</param>
    public EnergyFilterTableViewModel(bool stableEnvironment, CellSiteId? fixedSiteA = null)
    {
        this.stableEnvironment = stableEnvironment;
        this.fixedSiteA = fixedSiteA;
        AddCommand = new RelayCommand(Add, () => CanMutate);
        RemoveCommand = new RelayCommand(RemoveSelected, () => CanMutate && SelectedRow is not null);
        DuplicateCommand = new RelayCommand(DuplicateSelected, () => CanMutate && SelectedRow is not null);
    }

    /// <summary>
    /// Raised after a row value changes, so the owner can refresh the shell/preview.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the rows in authored order.
    /// </summary>
    public ObservableCollection<EnergyFilterRowViewModel> Rows { get; } = [];

    /// <summary>
    /// Gets or sets the selected row.
    /// </summary>
    public EnergyFilterRowViewModel? SelectedRow
    {
        get => selectedRow;
        set
        {
            if (SetProperty(ref selectedRow, value))
            {
                RemoveCommand.NotifyCanExecuteChanged();
                DuplicateCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the form can mutate the list.
    /// </summary>
    public bool CanMutate { get; set; } = true;

    /// <summary>
    /// Gets the table-level validity.
    /// </summary>
    public bool IsFormValid
    {
        get => isFormValid;
        private set => SetProperty(ref isFormValid, value);
    }

    /// <summary>
    /// Gets a status/empty message for a refused add.
    /// </summary>
    public string? StatusMessage
    {
        get => statusMessage;
        private set
        {
            if (SetProperty(ref statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    /// <summary>Gets a value indicating whether a status message is present.</summary>
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>Gets the add command.</summary>
    public IRelayCommand AddCommand { get; }

    /// <summary>Gets the remove command.</summary>
    public IRelayCommand RemoveCommand { get; }

    /// <summary>Gets the duplicate command.</summary>
    public IRelayCommand DuplicateCommand { get; }

    /// <summary>Gets the ordered shared list actions for the filter list.</summary>
    public IReadOnlyList<EditableListAction> ListActions =>
    [
        new("add", "Add", AddCommand, false, "Add an interaction filter."),
        new("remove", "Remove", RemoveCommand, true, "Remove the selected interaction filter."),
        new("duplicate", "Duplicate", DuplicateCommand, true, "Duplicate the selected interaction filter."),
    ];

    /// <summary>
    /// Replaces the stable-site options after a project change.
    /// </summary>
    /// <param name="project">The current project.</param>
    public void SetProject(Mocassin.Core.Project.Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        isRefreshing = true;
        try
        {
            stableSites = project.Structure.Sites.IsDefault
                ? []
                : [.. project.Structure.Sites.Where(static site => site.Stability == SiteStability.Stable)];
            var fixedSite = fixedSiteA is { } fixedId && !project.Structure.Sites.IsDefault
                ? project.Structure.Sites.FirstOrDefault(site => site.Id == fixedId)
                : null;
            siteAOptions = fixedSite is null
                ? stableSites
                : [.. stableSites.Where(site => site.Id != fixedSite.Id), fixedSite];
            foreach (var row in Rows)
            {
                row.SetOptions(siteAOptions, stableSites);
            }
        }
        finally
        {
            isRefreshing = false;
        }
    }

    /// <summary>
    /// Replaces the rows from an authored environment.
    /// </summary>
    /// <param name="filters">The authored filters.</param>
    public void Load(ImmutableArray<InteractionFilter> filters)
    {
        ClearRows();
        if (!filters.IsDefault)
        {
            foreach (var filter in filters)
            {
                AddLoaded(filter);
            }
        }

        SelectedRow = Rows.FirstOrDefault();
        Validate();
    }

    /// <summary>
    /// Selects the first row whose centre site matches.
    /// </summary>
    /// <param name="siteAId">The centre-site id.</param>
    /// <returns><see langword="true"/> when a row was selected.</returns>
    public bool SelectBySiteA(Guid siteAId)
    {
        var row = Rows.FirstOrDefault(candidate => candidate.SiteAPicker.Selected?.Value.Value == siteAId);
        if (row is null)
        {
            return false;
        }

        SelectedRow = row;
        return true;
    }

    /// <summary>
    /// Validates every row against the last cutoff used.
    /// </summary>
    public void Validate() => Validate(lastCutoff);

    /// <summary>
    /// Validates every row against the cutoff and marks duplicate/mirror warnings.
    /// </summary>
    /// <param name="cutoff">The environment cutoff in ångström.</param>
    public void Validate(double cutoff)
    {
        lastCutoff = cutoff;
        foreach (var row in Rows)
        {
            row.Validate(cutoff);
            row.SetDuplicateWarning(null);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Rows)
        {
            var key = row.DuplicateKey(cutoff);
            if (key is not null && !seen.Add(key))
            {
                row.SetDuplicateWarning(
                    stableEnvironment
                        ? "ENM005: duplicate or mirrored filter; stable filters already apply in both directions."
                        : "ENM005: duplicate filter.");
            }
        }

        IsFormValid = Rows.All(static row => row.IsValid);
        OnPropertyChanged(nameof(CanMutate));
    }

    /// <summary>
    /// Builds the staged and effective filters together, preserving the staged indices of effective filters.
    /// </summary>
    /// <param name="cutoff">The environment cutoff.</param>
    /// <returns>The staged filters, effective filters, and effective filter staged indices.</returns>
    public EnergyFilterBuildResult BuildPreviewFilters(double cutoff)
    {
        foreach (var row in Rows)
        {
            row.StagedIndex = null;
        }

        var staged = ImmutableArray.CreateBuilder<InteractionFilter>();
        var effective = ImmutableArray.CreateBuilder<InteractionFilter>();
        var effectiveIndices = ImmutableArray.CreateBuilder<int>();
        foreach (var row in Rows)
        {
            if (!row.TryBuild(cutoff, out var filter, out _))
            {
                continue;
            }

            var stagedIndex = staged.Count;
            row.StagedIndex = stagedIndex;
            staged.Add(filter);
            if (row.IsEnabled)
            {
                effective.Add(filter);
                effectiveIndices.Add(stagedIndex);
            }
        }

        return new EnergyFilterBuildResult(
            staged.ToImmutable(),
            effective.ToImmutable(),
            effectiveIndices.ToImmutable());
    }

    /// <summary>
    /// Builds the staged filters, optionally including disabled rows.
    /// </summary>
    /// <param name="cutoff">The environment cutoff.</param>
    /// <param name="includeDisabled">Whether disabled rows are included.</param>
    /// <returns>The buildable filters in row order.</returns>
    public ImmutableArray<InteractionFilter> BuildFilters(double cutoff, bool includeDisabled)
    {
        foreach (var row in Rows)
        {
            row.StagedIndex = null;
        }

        var builder = ImmutableArray.CreateBuilder<InteractionFilter>();
        foreach (var row in Rows)
        {
            if (!includeDisabled && !row.IsEnabled)
            {
                continue;
            }

            if (row.TryBuild(cutoff, out var filter, out _))
            {
                row.StagedIndex = builder.Count;
                builder.Add(filter);
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    /// Refreshes command state after the parent form's editability changes.
    /// </summary>
    public void RefreshCommands()
    {
        AddCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
    }

    private void Add()
    {
        if (!CanMutate)
        {
            return;
        }

        var siteA = fixedSiteA ?? stableSites.FirstOrDefault()?.Id;
        var siteB = stableSites.FirstOrDefault(site => site.Id != siteA)?.Id;
        if (siteA is null || siteB is null)
        {
            StatusMessage = "Add at least two stable reference sites before creating a filter.";
            return;
        }

        var row = new EnergyFilterRowViewModel(
            new InteractionFilter(new Mocassin.Core.Units.LengthAngstrom(0d), new Mocassin.Core.Units.LengthAngstrom(0d), siteA.Value, siteB.Value),
            siteAOptions,
            stableSites,
            stableEnvironment,
            fixedSiteA);
        Attach(row);
        Rows.Add(row);
        SelectedRow = row;
        StatusMessage = null;
        Validate();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void AddLoaded(InteractionFilter filter)
    {
        var row = new EnergyFilterRowViewModel(filter, siteAOptions, stableSites, stableEnvironment, fixedSiteA);
        Attach(row);
        Rows.Add(row);
    }

    private void RemoveSelected()
    {
        if (!CanMutate || SelectedRow is not { } row)
        {
            return;
        }

        Detach(row);
        var index = Rows.IndexOf(row);
        Rows.Remove(row);
        SelectedRow = Rows.Count == 0 ? null : Rows[Math.Clamp(index, 0, Rows.Count - 1)];
        Validate();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void DuplicateSelected()
    {
        if (!CanMutate || SelectedRow is not { } source)
        {
            return;
        }

        var copy = new EnergyFilterRowViewModel(
            new InteractionFilter(new Mocassin.Core.Units.LengthAngstrom(0d), new Mocassin.Core.Units.LengthAngstrom(0d), source.SiteAPicker.Selected?.Value ?? default, source.SiteBPicker.Selected?.Value ?? default),
            siteAOptions,
            stableSites,
            stableEnvironment,
            fixedSiteA);
        copy.CopyFrom(source);
        Attach(copy);
        Rows.Add(copy);
        SelectedRow = copy;
        StatusMessage = null;
        Validate();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Attach(EnergyFilterRowViewModel row) =>
        row.PropertyChanged += OnRowPropertyChanged;

    private void Detach(EnergyFilterRowViewModel row) =>
        row.PropertyChanged -= OnRowPropertyChanged;

    private void ClearRows()
    {
        foreach (var row in Rows)
        {
            Detach(row);
        }

        Rows.Clear();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (isRefreshing)
        {
            return;
        }

        if (args.PropertyName is nameof(EnergyFilterRowViewModel.StartText)
            or nameof(EnergyFilterRowViewModel.EndText)
            or nameof(EnergyFilterRowViewModel.IsEnabled)
            or nameof(EnergyFilterRowViewModel.SiteAText)
            or nameof(EnergyFilterRowViewModel.SiteBText))
        {
            Validate();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
