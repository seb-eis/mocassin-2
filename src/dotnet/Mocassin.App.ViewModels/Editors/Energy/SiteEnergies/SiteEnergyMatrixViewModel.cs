// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>The site-row stability filter.</summary>
internal enum SiteEnergyStabilityFilter
{
    /// <summary>All reference sites.</summary>
    All,

    /// <summary>Stable reference sites.</summary>
    Stable,

    /// <summary>Unstable reference sites.</summary>
    Unstable,
}

/// <summary>
/// The site-energy matrix form state: paging/filtering, the shared matrix, the invalid-entry card, cell edits,
/// bulk/CSV/TSV operations, and the single local-cell commit scope.
/// </summary>
internal sealed partial class SiteEnergyMatrixViewModel : ObservableObject, IMatrixEditHandler
{
    /// <summary>The fixed page size.</summary>
    public const int PageSize = 50;

    private readonly ProjectSession session;
    private readonly ProjectEditCoordinator coordinator;
    private readonly IClipboardService clipboard;
    private readonly IStorageService storage;
    private readonly IParameterizationMutationHost? host;
    private readonly Action<Guid>? selectSite;
    private readonly Action<ModelPath>? navigate;
    private ProjectModel project;
    private ParameterizationTemplate? template;
    private ImmutableArray<ParticleId> usedParticles = [];
    private Dictionary<ParticleId, string> particleNames = [];
    private Dictionary<(Guid SiteId, Guid ParticleId), SiteEnergyInvalidEntry> invalidPairs = [];
    private List<CellSite> filteredSites = [];
    private int pageIndex;
    private Guid? selectedSiteId;
    private ParticleId? activeParticleId;
    private string searchText = string.Empty;
    private SiteEnergyStabilityFilter stabilityFilter;
    private bool nonZeroOnly;
    private string? statusMessage;
    private string? importError;
    private SiteEnergyImportPreviewViewModel? pendingImport;
    private SiteEnergyInvalidEntryViewModel? selectedInvalidEntry;
    private Guid? pendingLocalSiteId;
    private ParticleId? pendingLocalParticleId;
    private bool syncingSelection;
    private ImmutableArray<Diagnostic> diagnostics = [];

    /// <summary>Initializes the site-energy matrix state.</summary>
    public SiteEnergyMatrixViewModel(
        ProjectSession session,
        IClipboardService clipboard,
        IStorageService storage,
        Action<Guid>? selectSite = null,
        Action<ModelPath>? navigate = null,
        IParameterizationMutationHost? host = null)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.host = host;
        this.selectSite = selectSite;
        this.navigate = navigate;
        coordinator = session.EditCoordinator;
        project = session.Project;
        PreviousPageCommand = new RelayCommand(() => MovePage(-1), () => pageIndex > 0);
        NextPageCommand = new RelayCommand(() => MovePage(1), () => pageIndex + 1 < PageCount);
        ClearRowCommand = new RelayCommand(ClearRows, () => CanClearRows);
        ClearColumnCommand = new RelayCommand(ClearColumns, () => CanClearColumns);
        CopyCommand = new AsyncRelayCommand(() => CopyAsync(Matrix.Selection), () => CanEdit && Matrix.Rows.Count > 0);
        PasteCommand = new AsyncRelayCommand(() => PasteAsync(Matrix.ActiveCell), () => CanBulkEdit);
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => CanBulkEdit);
        ExportCommand = new AsyncRelayCommand(ExportAsync, () => CanExport);
        ApplyImportCommand = new AsyncRelayCommand(ApplyImportAsync, () => CanBulkEdit && PendingImport is not null);
        CancelImportCommand = new RelayCommand(() => PendingImport = null, () => PendingImport is not null);
        RemoveAllInvalidCommand = new RelayCommand(RemoveAllInvalid, () => CanRemoveAllInvalid);
        if (coordinator.CanEdit)
        {
            Matrix.EnableEditing(this);
        }

        Refresh(project, null);
    }

    /// <summary>Gets the shared matrix surface.</summary>
    public MatrixViewModel Matrix { get; } = new();

    /// <summary>Gets the invalid-entry card rows.</summary>
    public ObservableCollection<SiteEnergyInvalidEntryViewModel> InvalidEntries { get; } = [];

    /// <summary>Gets the stability filter choices.</summary>
    public IReadOnlyList<SiteEnergyStabilityFilter> StabilityFilters { get; } =
        [SiteEnergyStabilityFilter.All, SiteEnergyStabilityFilter.Stable, SiteEnergyStabilityFilter.Unstable];

    /// <summary>Gets or sets the case-insensitive site-name filter.</summary>
    public string SearchText
    {
        get => searchText;
        set
        {
            if (SetProperty(ref searchText, value ?? string.Empty))
            {
                RefreshPage(resetPage: true);
            }
        }
    }

    /// <summary>Gets or sets the stability filter.</summary>
    public SiteEnergyStabilityFilter StabilityFilter
    {
        get => stabilityFilter;
        set
        {
            if (SetProperty(ref stabilityFilter, value))
            {
                RefreshPage(resetPage: true);
            }
        }
    }

    /// <summary>Gets or sets the non-zero-only filter.</summary>
    public bool NonZeroOnly
    {
        get => nonZeroOnly;
        set
        {
            if (SetProperty(ref nonZeroOnly, value))
            {
                RefreshPage(resetPage: true);
            }
        }
    }

    /// <summary>Gets the zero-based page index.</summary>
    public int PageIndex
    {
        get => pageIndex;
        private set => SetProperty(ref pageIndex, value);
    }

    /// <summary>Gets the page count.</summary>
    public int PageCount => filteredSites.Count == 0 ? 0 : (filteredSites.Count + PageSize - 1) / PageSize;

    /// <summary>Gets the page text.</summary>
    public string PageText => filteredSites.Count == 0
        ? "0 of 0"
        : string.Create(
            CultureInfo.InvariantCulture,
            $"{pageIndex * PageSize + 1}–{Math.Min((pageIndex + 1) * PageSize, filteredSites.Count)} of {filteredSites.Count}");

    /// <summary>Gets or sets the inline status/error text.</summary>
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

    /// <summary>Gets a value indicating whether a status is present.</summary>
    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>Gets or sets the import format error.</summary>
    public string? ImportError
    {
        get => importError;
        private set
        {
            if (SetProperty(ref importError, value))
            {
                OnPropertyChanged(nameof(HasImportError));
            }
        }
    }

    /// <summary>Gets a value indicating whether an import error is present.</summary>
    public bool HasImportError => !string.IsNullOrWhiteSpace(ImportError);

    /// <summary>Gets or sets the parsed import preview.</summary>
    public SiteEnergyImportPreviewViewModel? PendingImport
    {
        get => pendingImport;
        private set
        {
            if (SetProperty(ref pendingImport, value))
            {
                OnPropertyChanged(nameof(HasPendingImport));
                RefreshCommands();
            }
        }
    }

    /// <summary>Gets a value indicating whether a parsed import is pending.</summary>
    public bool HasPendingImport => PendingImport is not null;

    /// <summary>Gets or sets the selected invalid-card row.</summary>
    public SiteEnergyInvalidEntryViewModel? SelectedInvalidEntry
    {
        get => selectedInvalidEntry;
        set => SetProperty(ref selectedInvalidEntry, value);
    }

    /// <summary>Gets a value indicating whether the session may edit.</summary>
    public bool CanEdit => coordinator.CanEdit;

    /// <summary>Gets a value indicating whether the selected template may be edited in the workspace.</summary>
    public bool CanEditTemplate => host is null
        ? CanEdit
        : host.CanEditTemplate(template);

    /// <summary>Gets a value indicating whether the invalid card is non-empty.</summary>
    public bool HasInvalidEntries => InvalidEntries.Count > 0;

    /// <summary>Gets a value indicating whether a normal cell/bulk edit is allowed.</summary>
    public bool CanBulkEdit => CanEditTemplate && template is not null && !HasInvalidEntries;

    /// <summary>Gets a value indicating whether the visible page has a row selection.</summary>
    public bool CanClearRows => CanBulkEdit && filteredSites.Count > 0 && Matrix.Rows.Count > 0;

    /// <summary>Gets a value indicating whether the visible page has a column selection.</summary>
    public bool CanClearColumns => CanClearRows && Matrix.ColumnCount > 0;

    /// <summary>Gets a value indicating whether export is allowed.</summary>
    public bool CanExport => template is not null
        && !HasInvalidEntries
        && (host is null || host.CanExportTemplate(template));

    /// <summary>Gets a value indicating whether the selected template's invalid entries may be repaired.</summary>
    public bool CanRepairTemplate => host is null ? CanEdit : host.CanRepairTemplate(template);

    /// <summary>Gets a value indicating whether the remove-all repair action is allowed.</summary>
    public bool CanRemoveAllInvalid => CanRepairTemplate && template is not null && InvalidEntries.Count > 0;

    /// <summary>Gets the selected parameterization template.</summary>
    public ParameterizationTemplate? Template => template;

    /// <summary>Gets a value indicating whether a template is selected for editing.</summary>
    public bool HasTemplate => template is not null;

    /// <summary>Gets the selected site id.</summary>
    public Guid? SelectedSiteId => selectedSiteId;

    /// <summary>Gets the active particle id.</summary>
    public ParticleId? ActiveParticleId => activeParticleId;

    /// <summary>Gets a value indicating whether a local cell commit is in progress.</summary>
    public bool HasPendingLocalCellCommit => pendingLocalSiteId is not null;

    /// <summary>Gets the previous page command.</summary>
    public IRelayCommand PreviousPageCommand { get; }

    /// <summary>Gets the next page command.</summary>
    public IRelayCommand NextPageCommand { get; }

    /// <summary>Gets the clear-row command.</summary>
    public IRelayCommand ClearRowCommand { get; }

    /// <summary>Gets the clear-column command.</summary>
    public IRelayCommand ClearColumnCommand { get; }

    /// <summary>Gets the copy command.</summary>
    public IAsyncRelayCommand CopyCommand { get; }

    /// <summary>Gets the paste command.</summary>
    public IAsyncRelayCommand PasteCommand { get; }

    /// <summary>Gets the CSV import command.</summary>
    public IAsyncRelayCommand ImportCommand { get; }

    /// <summary>Gets the CSV export command.</summary>
    public IAsyncRelayCommand ExportCommand { get; }

    /// <summary>Gets the apply-import command.</summary>
    public IAsyncRelayCommand ApplyImportCommand { get; }

    /// <summary>Gets the cancel-import command.</summary>
    public IRelayCommand CancelImportCommand { get; }

    /// <summary>Gets the remove-all-invalid command.</summary>
    public IRelayCommand RemoveAllInvalidCommand { get; }

    /// <summary>Replaces the project snapshot and rebuilds the page and card for the selected template.</summary>
    public void Refresh(ProjectModel value, ParameterizationTemplate? selectedTemplate)
    {
        ArgumentNullException.ThrowIfNull(value);
        project = value;
        template = selectedTemplate;
        PendingImport = null;
        SelectedInvalidEntry = null;
        InvalidEntries.Clear();
        invalidPairs = [];
        foreach (var entry in SiteEnergyTable.InvalidEntries(project, template))
        {
            InvalidEntries.Add(new SiteEnergyInvalidEntryViewModel(entry, template?.Id, navigate));
            if (entry.SiteId is { } siteId && entry.ParticleId is { } particleId)
            {
                invalidPairs[(siteId.Value, particleId.Value)] = entry;
            }
        }

        usedParticles = SiteEnergyTable.UsedParticles(project);
        particleNames = (project.Model.Particles.IsDefault ? [] : project.Model.Particles)
            .ToDictionary(static particle => particle.Id, static particle => particle.Name);
        StatusMessage = null;
        ImportError = null;
        RefreshPage(resetPage: true);
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanEditTemplate));
        OnPropertyChanged(nameof(Template));
        OnPropertyChanged(nameof(HasTemplate));
        OnPropertyChanged(nameof(HasInvalidEntries));
        OnPropertyChanged(nameof(CanBulkEdit));
        OnPropertyChanged(nameof(CanClearRows));
        OnPropertyChanged(nameof(CanClearColumns));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanRemoveAllInvalid));
        RefreshCommands();
    }

    /// <summary>
    /// Selects a site (and optionally a particle) and pages it into view.
    /// </summary>
    /// <param name="siteId">The site id.</param>
    /// <param name="particleId">The optional particle id.</param>
    /// <param name="focus">Whether the request is a focus request (the view handles the actual focus).</param>
    /// <returns><see langword="true"/> when the site exists.</returns>
    public bool SelectSite(Guid siteId, ParticleId? particleId, bool focus)
    {
        var site = Sites().FirstOrDefault(candidate => candidate.Id.Value == siteId);
        if (site is null)
        {
            StatusMessage = "The requested site no longer exists.";
            return false;
        }

        if (!filteredSites.Contains(site))
        {
            SearchText = string.Empty;
            StabilityFilter = SiteEnergyStabilityFilter.All;
            NonZeroOnly = false;
            filteredSites = BuildFilteredSites();
        }

        SelectSiteCore(site, particleId, notify: true);
        return true;
    }

    /// <summary>
    /// Synchronizes the matrix when the base site table selection changes.
    /// </summary>
    public void SelectSiteFromTable(Guid siteId)
    {
        if (selectedSiteId == siteId)
        {
            return;
        }

        var site = Sites().FirstOrDefault(candidate => candidate.Id.Value == siteId);
        if (site is not null)
        {
            SelectSiteCore(site, null, notify: false);
        }
    }

    /// <summary>
    /// Reports the read-only navigation target: select the matching card row and name the site/particle, because
    /// the read-only matrix cannot focus a cell.
    /// </summary>
    public void ReportReadOnlyNavigation(Guid siteId, ParticleId? particleId)
    {
        var site = Sites().FirstOrDefault(candidate => candidate.Id.Value == siteId);
        var particleName = particleId is { } particle ? ParticleName(particle) : "any particle";
        StatusMessage = string.Create(
            CultureInfo.InvariantCulture,
            $"Read-only: the diagnostic targets site {site?.Name ?? siteId.ToString("D")}, particle {particleName}; the matrix cannot focus a cell.");
        SelectedInvalidEntry = InvalidEntries.FirstOrDefault(entry =>
            entry.Entry.SiteId?.Value == siteId
            && (particleId is null || entry.Entry.ParticleId == particleId))
            ?? InvalidEntries.FirstOrDefault(entry => entry.Entry.SiteId?.Value == siteId);
    }

    /// <summary>Reports one inline status message.</summary>
    /// <param name="message">The message, or null to clear it.</param>
    public void ReportStatus(string? message) => StatusMessage = message;

    /// <summary>
    /// Applies the diagnostics summary to the matrix cell error state. The project-derived invalid card remains
    /// authoritative; this only enriches cell tooltips/codes.
    /// </summary>
    public void ApplyDiagnostics(IEnumerable<Diagnostic> value)
    {
        diagnostics = value is null ? [] : [.. value];
    }

    /// <summary>
    /// Consumes the pending local cell commit during the coordinator's synchronous refresh.
    /// </summary>
    public bool TryConsumePendingLocalCell(ProjectModel value, ParameterizationTemplate? selectedTemplate)
    {
        if (pendingLocalSiteId is not { } siteId || pendingLocalParticleId is not { } particleId)
        {
            return false;
        }

        var site = Sites().FirstOrDefault(candidate => candidate.Id.Value == siteId);
        if (site is null)
        {
            return false;
        }

        var row = filteredSites.IndexOf(site);
        var column = usedParticles.IndexOf(particleId);
        if (row < pageIndex * PageSize || row >= (pageIndex + 1) * PageSize || column < 0)
        {
            return false;
        }

        project = value;
        template = selectedTemplate;
        PendingImport = null;
        selectedSiteId = site.Id.Value;
        activeParticleId = particleId;
        syncingSelection = true;
        try
        {
            Matrix.UpdateCell(
                new MatrixCellAddress(row - pageIndex * PageSize, column),
                BuildCell(site, particleId));
            Matrix.Select(new MatrixCellAddress(row - pageIndex * PageSize, column), extend: false);
        }
        finally
        {
            syncingSelection = false;
        }

        OnPropertyChanged(nameof(SelectedSiteId));
        OnPropertyChanged(nameof(ActiveParticleId));
        selectSite?.Invoke(site.Id.Value);
        return true;
    }

    private void OnMatrixSelectionChanged(object? sender, EventArgs args)
    {
        if (syncingSelection || !TryMap(Matrix.ActiveCell, out var site, out var particle))
        {
            return;
        }

        if (selectedSiteId == site.Id.Value && activeParticleId == particle)
        {
            return;
        }

        selectedSiteId = site.Id.Value;
        activeParticleId = particle;
        OnPropertyChanged(nameof(SelectedSiteId));
        OnPropertyChanged(nameof(ActiveParticleId));
        selectSite?.Invoke(site.Id.Value);
    }

    private void MovePage(int delta)
    {
        var next = Math.Clamp(pageIndex + delta, 0, Math.Max(0, PageCount - 1));
        if (next == pageIndex)
        {
            return;
        }

        PageIndex = next;
        BuildPage();
        RefreshCommands();
    }

    private void RefreshPage(bool resetPage)
    {
        filteredSites = BuildFilteredSites();
        if (resetPage)
        {
            PageIndex = 0;
        }
        else if (PageCount > 0)
        {
            PageIndex = Math.Clamp(PageIndex, 0, PageCount - 1);
        }

        if (filteredSites.Count == 0)
        {
            selectedSiteId = null;
            activeParticleId = null;
        }
        else if (selectedSiteId is not { } selected
                 || filteredSites.All(site => site.Id.Value != selected))
        {
            selectedSiteId = filteredSites[0].Id.Value;
            activeParticleId = FirstValidParticle(filteredSites[0]);
            selectSite?.Invoke(filteredSites[0].Id.Value);
        }

        BuildPage();
        RefreshCommands();
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(PageText));
    }

    private List<CellSite> BuildFilteredSites()
    {
        IEnumerable<CellSite> sites = Sites();
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            sites = sites.Where(site => site.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase));
        }

        sites = StabilityFilter switch
        {
            SiteEnergyStabilityFilter.Stable => sites.Where(static site => site.Stability == SiteStability.Stable),
            SiteEnergyStabilityFilter.Unstable => sites.Where(static site => site.Stability == SiteStability.Unstable),
            _ => sites,
        };
        if (NonZeroOnly)
        {
            sites = sites.Where(HasNonZero);
        }

        return [.. sites];
    }

    private void BuildPage()
    {
        var start = pageIndex * PageSize;
        var rows = new List<MatrixRowViewModel>();
        foreach (var site in filteredSites.Skip(start).Take(PageSize))
        {
            var cells = ImmutableArray.CreateBuilder<MatrixCellViewModel>(usedParticles.Length);
            foreach (var particle in usedParticles)
            {
                cells.Add(BuildCell(site, particle));
            }

            rows.Add(new MatrixRowViewModel(
                site.Name,
                cells.ToImmutable())
            {
                AccessibleName = $"Site {site.Name}, {site.Stability.ToString().ToLowerInvariant()}",
            });
        }

        syncingSelection = true;
        try
        {
            Matrix.Set(
                "Site energies",
                $"Site-energy matrix, {filteredSites.Count} sites, {usedParticles.Length} particles",
                "Site \\ Particle",
                usedParticles.Select(ParticleName),
                rows,
                "Rows are reference sites; columns are used particles. Values are eV; a disabled cell is not "
                    + "occupiable. Bold = non-zero; amber = unstable-site barrier. Invalid stored data is in the card.",
                usedParticles.Select(particle => $"Particle {ParticleName(particle)}"));

            if (selectedSiteId is { } selected)
            {
                var site = filteredSites.FirstOrDefault(candidate => candidate.Id.Value == selected);
                if (site is not null)
                {
                    var row = filteredSites.IndexOf(site) - start;
                    var column = activeParticleId is { } active
                        ? usedParticles.IndexOf(active)
                        : -1;
                    if (column < 0)
                    {
                        column = FirstValidParticleIndex(site);
                    }

                    if (row >= 0 && row < rows.Count && column >= 0)
                    {
                        Matrix.Select(new MatrixCellAddress(row, column), extend: false);
                        activeParticleId = usedParticles[column];
                    }
                }
            }
        }
        finally
        {
            syncingSelection = false;
        }

        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(PageCount));
    }

    private MatrixCellViewModel BuildCell(CellSite site, ParticleId particle)
    {
        var valid = SiteEnergyTable.IsValidCombination(project, site.Id, particle);
        var value = SiteEnergyTable.Value(template, site.Id, particle);
        invalidPairs.TryGetValue((site.Id.Value, particle.Value), out var invalid);
        var hasEntry = HasEntry(site.Id, particle);
        var editable = CanBulkEdit && valid;
        var name = $"Site {site.Name}, particle {ParticleName(particle)}, {value.ToString("G", CultureInfo.InvariantCulture)} eV";
        var tooltip = valid
            ? $"Site {site.Name}, particle {ParticleName(particle)}: {value.ToString("G", CultureInfo.InvariantCulture)} eV."
            : $"Particle {ParticleName(particle)} cannot occupy site {site.Name}.";
        var state = MatrixCellState.Normal;
        string? errorCode = null;
        if (!valid)
        {
            state = MatrixCellState.Disabled;
            tooltip = $"Particle {ParticleName(particle)} cannot occupy site {site.Name} (PRM008).";
            name += ", not occupiable by this site";
        }
        else
        {
            name += editable ? ", editable" : string.Empty;
            if (invalid is not null)
            {
                state = MatrixCellState.Invalid;
                errorCode = invalid.Code;
                tooltip = $"{invalid.Code}: {invalid.Message}";
                name += $", {invalid.Code}";
            }
            else if (value != 0d && site.Stability == SiteStability.Unstable)
            {
                state = MatrixCellState.Barrier;
                tooltip = $"Unstable-site barrier offset: {value.ToString("G", CultureInfo.InvariantCulture)} eV.";
                name += ", unstable-site barrier";
            }
            else if (value != 0d)
            {
                state = MatrixCellState.Highlighted;
            }
        }

        if (hasEntry)
        {
            name += ", template-edited";
        }

        return new MatrixCellViewModel(
            valid || hasEntry ? value.ToString("G", CultureInfo.InvariantCulture) : "—",
            tooltip,
            state,
            name)
        {
            IsEditable = editable,
            IsUnstableBarrier = state == MatrixCellState.Barrier,
            ErrorCode = errorCode,
            IsExplicit = hasEntry,
        };
    }

    private void SelectSiteCore(CellSite site, ParticleId? particleId, bool notify)
    {
        var index = filteredSites.IndexOf(site);
        if (index < 0)
        {
            return;
        }

        PageIndex = index / PageSize;
        selectedSiteId = site.Id.Value;
        activeParticleId = particleId is { } requested
            && usedParticles.Contains(requested)
            && SiteEnergyTable.IsValidCombination(project, site.Id, requested)
                ? requested
                : FirstValidParticle(site);
        BuildPage();
        RefreshCommands();
        OnPropertyChanged(nameof(SelectedSiteId));
        OnPropertyChanged(nameof(ActiveParticleId));
        if (notify)
        {
            selectSite?.Invoke(site.Id.Value);
        }
    }

    private ParticleId? FirstValidParticle(CellSite site)
    {
        var index = FirstValidParticleIndex(site);
        return index >= 0 && index < usedParticles.Length ? usedParticles[index] : null;
    }

    private int FirstValidParticleIndex(CellSite site)
    {
        for (var index = 0; index < usedParticles.Length; index++)
        {
            if (SiteEnergyTable.IsValidCombination(project, site.Id, usedParticles[index]))
            {
                return index;
            }
        }

        return -1;
    }

    private bool HasNonZero(CellSite site) =>
        usedParticles.Any(particle =>
            SiteEnergyTable.IsValidCombination(project, site.Id, particle)
            && SiteEnergyTable.Value(template, site.Id, particle) != 0d);

    private bool HasEntry(CellSiteId siteId, ParticleId particleId) =>
        template is not null
        && !template.SiteEnergies.IsDefaultOrEmpty
        && template.SiteEnergies.Any(entry => entry is not null
            && entry.SiteId == siteId
            && entry.ParticleId == particleId);

    private bool TryMap(MatrixCellAddress address, out CellSite site, out ParticleId particle)
    {
        site = null!;
        particle = default;
        if (address.Row < 0 || address.Column < 0)
        {
            return false;
        }

        var index = pageIndex * PageSize + address.Row;
        if (index < 0 || index >= filteredSites.Count || address.Column >= usedParticles.Length)
        {
            return false;
        }

        site = filteredSites[index];
        particle = usedParticles[address.Column];
        return true;
    }

    private string ParticleName(ParticleId particleId) =>
        particleNames.GetValueOrDefault(particleId, particleId.Value.ToString("D"));

    private ImmutableArray<CellSite> Sites() =>
        project.Model.Structure.Sites.IsDefault ? [] : project.Model.Structure.Sites;

    private void RefreshCommands()
    {
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
        ClearRowCommand.NotifyCanExecuteChanged();
        ClearColumnCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged();
        ImportCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        ApplyImportCommand.NotifyCanExecuteChanged();
        CancelImportCommand.NotifyCanExecuteChanged();
        RemoveAllInvalidCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanBulkEdit));
        OnPropertyChanged(nameof(CanClearRows));
        OnPropertyChanged(nameof(CanClearColumns));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanRemoveAllInvalid));
    }

    private static string FileName(string path)
    {
        var normalized = path.Replace('\\', '/');
        var index = normalized.LastIndexOf('/');
        return index >= 0 ? normalized[(index + 1)..] : normalized;
    }

    private string GateMessage => !CanEdit
        ? "This project is open read-only."
        : template is null
            ? "Create or select a parameterization template before editing site energies."
            : host is not null && !host.CanEditTemplate(template)
                ? host.WorkspaceGateMessage
                : "Repair invalid site-energy entries before editing.";
}
