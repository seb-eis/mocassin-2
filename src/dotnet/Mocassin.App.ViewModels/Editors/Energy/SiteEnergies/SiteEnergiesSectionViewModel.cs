// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Structure;
using Mocassin.Packages.Parameterization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>
/// The hosted site-energy section: site table, matrix, CSV/TSV, invalid card, filters, and per-site inspector
/// facts for the workspace-selected parameterization template. The workspace owns the template picker and creation.
/// </summary>
internal sealed class SiteEnergiesSectionViewModel : ObservableObject, IDisposable
{
    /// <summary>The site table column policy.</summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(2d)),
        new("Stability", ModelColumnWidth.Star(1d)),
        new("Non-zero", ModelColumnWidth.Fixed(80d), SortKind: ModelSortKind.Number),
        new("Explicit", ModelColumnWidth.Fixed(80d), SortKind: ModelSortKind.Number),
        new("Status", ModelColumnWidth.Fixed(80d), IsSortable: false),
    ];

    private readonly ProjectSession session;
    private readonly IParameterizationMutationHost? host;
    private readonly Action<Guid>? selectSite;
    private readonly Action<ModelPath>? navigate;
    private ProjectModel project;
    private ParameterizationTemplate? template;
    private ImmutableArray<SiteEnergyInvalidEntry> cachedInvalidEntries = [];
    private ProjectModel? invalidSnapshot;
    private ParameterizationTemplate? invalidTemplateSnapshot;
    private ImmutableArray<ParticleId> cachedUsedParticles = [];
    private ProjectModel? particleSnapshot;
    private bool syncingSelection;

    /// <summary>
    /// Initializes the site-energy section.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="clipboard">The clipboard boundary.</param>
    /// <param name="storage">The storage boundary.</param>
    /// <param name="selectSite">Optional callback to synchronize the selected site.</param>
    /// <param name="navigate">Optional navigation callback for site/particle-set links.</param>
    /// <param name="host">The optional workspace mutation gate/preflight host.</param>
    public SiteEnergiesSectionViewModel(
        ProjectSession session,
        IClipboardService clipboard,
        IStorageService storage,
        Action<Guid>? selectSite = null,
        Action<ModelPath>? navigate = null,
        IParameterizationMutationHost? host = null)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.host = host;
        this.selectSite = selectSite;
        this.navigate = navigate;
        project = session.Project;
        OpenSitesCommand = new RelayCommand(() => navigate?.Invoke(new ModelPath("cellSite", Guid.Empty)));
        OpenParticleSetsCommand = new RelayCommand(() => navigate?.Invoke(new ModelPath("particleSet", Guid.Empty)));
        Matrix = new SiteEnergyMatrixViewModel(session, clipboard, storage, SelectSiteFromMatrix, navigate, host);
        Matrix.PropertyChanged += OnMatrixPropertyChanged;
        Table.SetColumns(Columns);
        Table.IsMultiSelectEnabled = false;
        Table.PropertyChanged += OnTablePropertyChanged;
        Matrix.Refresh(project, null);
        RebuildSiteTable(project, null);
    }

    /// <summary>Gets the shared matrix state.</summary>
    public SiteEnergyMatrixViewModel Matrix { get; }

    /// <summary>Gets the site table state carrying the explicit/non-zero counts and row selection.</summary>
    public ModelTableViewModel Table { get; } = new();

    /// <summary>Gets the open-sites navigation command.</summary>
    public IRelayCommand OpenSitesCommand { get; }

    /// <summary>Gets the open-particle-sets navigation command.</summary>
    public IRelayCommand OpenParticleSetsCommand { get; }

    /// <summary>Gets the selected template.</summary>
    public ParameterizationTemplate? SelectedTemplate => template;

    /// <summary>Gets a value indicating whether a template is selected.</summary>
    public bool HasTemplate => template is not null;

    /// <summary>Gets a value indicating whether the project has reference sites.</summary>
    public bool HasSites => GetModels(project).Length > 0;

    /// <summary>Gets a value indicating whether the matrix has used-particle columns.</summary>
    public bool HasUsedParticles => Matrix.Matrix.ColumnCount > 0;

    /// <summary>Gets a value indicating whether the particle-sets hint is needed.</summary>
    public bool NeedsParticleSetsHint => HasSites && HasTemplate && !HasUsedParticles;

    /// <summary>Gets a value indicating whether the session may edit.</summary>
    public bool CanEdit => session.EditCoordinator.CanEdit && (host is null || host.CanEditWorkspace);

    /// <summary>Gets a value indicating whether the session is read-only.</summary>
    public bool IsReadOnly => !CanEdit;

    /// <summary>Gets or sets the case-insensitive site-name filter.</summary>
    public string SearchText
    {
        get => Matrix.SearchText;
        set => Matrix.SearchText = value;
    }

    /// <summary>Gets or sets the stability filter.</summary>
    public SiteEnergyStabilityFilter StabilityFilter
    {
        get => Matrix.StabilityFilter;
        set => Matrix.StabilityFilter = value;
    }

    /// <summary>Gets or sets a value indicating whether only sites with non-zero entries are visible.</summary>
    public bool NonZeroOnly
    {
        get => Matrix.NonZeroOnly;
        set => Matrix.NonZeroOnly = value;
    }

    /// <summary>Gets the zero-based matrix page index.</summary>
    public int PageIndex => Matrix.PageIndex;

    /// <summary>Gets the matrix page count.</summary>
    public int PageCount => Matrix.PageCount;

    /// <summary>Gets the matrix page text.</summary>
    public string PageText => Matrix.PageText;

    /// <summary>Gets the stability filter choices.</summary>
    public IReadOnlyList<SiteEnergyStabilityFilter> StabilityFilters => Matrix.StabilityFilters;

    /// <summary>Gets the invalid-entry card rows.</summary>
    public ObservableCollection<SiteEnergyInvalidEntryViewModel> InvalidEntries => Matrix.InvalidEntries;

    /// <summary>Gets a value indicating whether the invalid card is non-empty.</summary>
    public bool HasInvalidEntries => Matrix.HasInvalidEntries;

    /// <summary>Gets a value indicating whether bulk/cell editing is allowed.</summary>
    public bool CanBulkEdit => Matrix.CanBulkEdit;

    /// <summary>Gets a value indicating whether CSV export is allowed.</summary>
    public bool CanExport => Matrix.CanExport;

    /// <summary>Gets the selected site id.</summary>
    public Guid? SelectedSiteId => Matrix.SelectedSiteId;

    /// <summary>Gets the active particle id.</summary>
    public ParticleId? ActiveParticleId => Matrix.ActiveParticleId;

    /// <summary>Gets the inline status/error text.</summary>
    public string? StatusMessage => Matrix.StatusMessage;

    /// <summary>Gets a value indicating whether a status is present.</summary>
    public bool HasStatus => Matrix.HasStatus;

    /// <summary>Gets the import format error.</summary>
    public string? ImportError => Matrix.ImportError;

    /// <summary>Gets a value indicating whether an import error is present.</summary>
    public bool HasImportError => Matrix.HasImportError;

    /// <summary>Gets the parsed import preview.</summary>
    public SiteEnergyImportPreviewViewModel? PendingImport => Matrix.PendingImport;

    /// <summary>Gets a value indicating whether a parsed import is pending.</summary>
    public bool HasPendingImport => Matrix.HasPendingImport;

    /// <summary>Gets or sets the selected invalid-card row.</summary>
    public SiteEnergyInvalidEntryViewModel? SelectedInvalidEntry
    {
        get => Matrix.SelectedInvalidEntry;
        set => Matrix.SelectedInvalidEntry = value;
    }

    /// <summary>Gets the previous-page command.</summary>
    public IRelayCommand PreviousPageCommand => Matrix.PreviousPageCommand;

    /// <summary>Gets the next-page command.</summary>
    public IRelayCommand NextPageCommand => Matrix.NextPageCommand;

    /// <summary>Gets the clear-row command.</summary>
    public IRelayCommand ClearRowCommand => Matrix.ClearRowCommand;

    /// <summary>Gets the clear-column command.</summary>
    public IRelayCommand ClearColumnCommand => Matrix.ClearColumnCommand;

    /// <summary>Gets the copy command.</summary>
    public IAsyncRelayCommand CopyCommand => Matrix.CopyCommand;

    /// <summary>Gets the paste command.</summary>
    public IAsyncRelayCommand PasteCommand => Matrix.PasteCommand;

    /// <summary>Gets the CSV import command.</summary>
    public IAsyncRelayCommand ImportCommand => Matrix.ImportCommand;

    /// <summary>Gets the CSV export command.</summary>
    public IAsyncRelayCommand ExportCommand => Matrix.ExportCommand;

    /// <summary>Gets the apply-import command.</summary>
    public IRelayCommand ApplyImportCommand => Matrix.ApplyImportCommand;

    /// <summary>Gets the cancel-import command.</summary>
    public IRelayCommand CancelImportCommand => Matrix.CancelImportCommand;

    /// <summary>Gets the remove-all-invalid command.</summary>
    public IRelayCommand RemoveAllInvalidCommand => Matrix.RemoveAllInvalidCommand;

    /// <summary>Gets the number of explicit template entries for a site.</summary>
    public int ExplicitCount(CellSiteId siteId) => UsedParticlesFor(project)
        .Count(particle => SiteEnergyTable.IsValidCombination(project, siteId, particle) && HasEntry(siteId, particle));

    /// <summary>
    /// Refreshes the section for the current project and selected template.
    /// </summary>
    /// <param name="value">The current project snapshot.</param>
    /// <param name="selectedTemplate">The workspace-selected template, or null.</param>
    public void Refresh(ProjectModel value, ParameterizationTemplate? selectedTemplate)
    {
        ArgumentNullException.ThrowIfNull(value);
        project = value;
        template = selectedTemplate;
        var localCell = Matrix.TryConsumePendingLocalCell(value, selectedTemplate);
        if (!localCell)
        {
            Matrix.Refresh(value, selectedTemplate);
            RebuildSiteTable(value, selectedTemplate);
        }

        OnPropertyChanged(nameof(SelectedTemplate));
        OnPropertyChanged(nameof(HasTemplate));
        OnPropertyChanged(nameof(HasSites));
        OnPropertyChanged(nameof(HasUsedParticles));
        OnPropertyChanged(nameof(NeedsParticleSetsHint));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(CanBulkEdit));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(SelectedSiteId));
        OnPropertyChanged(nameof(ActiveParticleId));
        OnPropertyChanged(nameof(HasInvalidEntries));
    }

    /// <summary>
    /// Selects a site and optional particle in the matrix.
    /// </summary>
    /// <param name="siteId">The site identifier.</param>
    /// <param name="particleId">The optional particle identifier.</param>
    /// <param name="focus">Whether to focus the matrix cell.</param>
    /// <returns><see langword="true"/> when the site exists.</returns>
    public bool SelectSite(Guid siteId, ParticleId? particleId, bool focus)
    {
        var found = Matrix.SelectSite(siteId, particleId, focus);
        if (found)
        {
            SyncTableSelection(siteId);
            if (IsReadOnly)
            {
                Matrix.ReportReadOnlyNavigation(siteId, particleId);
            }
        }

        return found;
    }

    /// <summary>
    /// Applies diagnostics to the matrix cell error state.
    /// </summary>
    /// <param name="diagnostics">The current diagnostics.</param>
    public void ApplyDiagnostics(IEnumerable<Diagnostic> diagnostics) => Matrix.ApplyDiagnostics(diagnostics);

    /// <summary>
    /// Gets inspector facts for one site or the whole table.
    /// </summary>
    /// <param name="siteId">The optional selected site id.</param>
    /// <returns>The inspector detail lines.</returns>
    public IReadOnlyList<string> GetInspectorDetails(Guid? siteId = null)
    {
        var sites = GetModels(project);
        var usedParticles = UsedParticlesFor(project);
        if (siteId is { } selected)
        {
            var site = sites.FirstOrDefault(candidate => candidate.Id.Value == selected);
            if (site is null)
            {
                return [];
            }

            var values = usedParticles
                .Where(particle => SiteEnergyTable.IsValidCombination(project, site.Id, particle))
                .Select(particle => SiteEnergyTable.Value(template, site.Id, particle))
                .ToArray();
            var nonZero = values.Count(static value => value != 0d);
            var explicitCount = usedParticles.Count(particle =>
                SiteEnergyTable.IsValidCombination(project, site.Id, particle) && HasEntry(site.Id, particle));
            var barrier = site.Stability == SiteStability.Unstable ? nonZero : 0;
            var templates = TemplateNames(site.Id);
            return
            [
                $"Selected template: {template?.Name ?? "none"}",
                $"Stability: {site.Stability}",
                $"Non-zero entries: {nonZero}",
                $"Explicit template entries: {explicitCount}",
                $"Total: {values.Sum().ToString("G", CultureInfo.InvariantCulture)} eV",
                $"Minimum: {(values.Length == 0 ? 0d : values.Min()).ToString("G", CultureInfo.InvariantCulture)} eV",
                $"Maximum: {(values.Length == 0 ? 0d : values.Max()).ToString("G", CultureInfo.InvariantCulture)} eV",
                $"Unstable barrier entries: {barrier}",
                $"Templates defining site energies: {(templates.Length == 0 ? "none" : string.Join(", ", templates))}",
                $"Invalid entries: {InvalidEntriesFor(project).Count(entry => entry.SiteId is { } id && id.Value == site.Id.Value)}",
            ];
        }

        var allValues = sites
            .SelectMany(site => usedParticles
                .Where(particle => SiteEnergyTable.IsValidCombination(project, site.Id, particle))
                .Select(particle => (Site: site, Value: SiteEnergyTable.Value(template, site.Id, particle))))
            .ToArray();
        var explicitTotal = sites.Sum(site => ExplicitCount(site.Id));
        return
        [
            $"Selected template: {template?.Name ?? "none"}",
            $"Reference sites: {sites.Length}",
            $"Sites with non-zero entries: {allValues.Where(static item => item.Value != 0d).Select(static item => item.Site.Id).Distinct().Count()}",
            $"Non-zero entries: {allValues.Count(static item => item.Value != 0d)}",
            $"Explicit template entries: {explicitTotal}",
            $"Unstable barrier entries: {allValues.Count(static item => item.Value != 0d && item.Site.Stability == SiteStability.Unstable)}",
            $"Used particles: {usedParticles.Length}",
            $"Templates defining site energies: {TemplateNames(null).Length}",
            $"Invalid entries: {InvalidEntriesFor(project).Length}",
        ];
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Matrix.PropertyChanged -= OnMatrixPropertyChanged;
        Table.PropertyChanged -= OnTablePropertyChanged;
    }

    private void RebuildSiteTable(ProjectModel value, ParameterizationTemplate? selectedTemplate)
    {
        var selected = Matrix.SelectedSiteId;
        syncingSelection = true;
        try
        {
            var rows = GetModels(value).Select(site => BuildRow(value, selectedTemplate, site)).ToArray();
            Table.SetRows(rows, selected);
        }
        finally
        {
            syncingSelection = false;
        }
    }

    private ModelTableRow BuildRow(ProjectModel value, ParameterizationTemplate? selectedTemplate, CellSite site)
    {
        var usedParticles = UsedParticlesFor(value);
        var nonZero = usedParticles.Count(particle =>
            SiteEnergyTable.IsValidCombination(value, site.Id, particle)
            && SiteEnergyTable.Value(selectedTemplate, site.Id, particle) != 0d);
        var explicitCount = usedParticles.Count(particle =>
            SiteEnergyTable.IsValidCombination(value, site.Id, particle)
            && HasEntry(selectedTemplate, site.Id, particle));
        var invalid = InvalidEntriesFor(value).Count(
            entry => entry.SiteId is { } siteId && siteId.Value == site.Id.Value);
        var severity = invalid == 0 ? ModelRowSeverity.None : ModelRowSeverity.Warning;
        return new ModelTableRow(
            site.Id.Value,
            [
                ModelTableCell.OfText(site.Name),
                ModelTableCell.OfText(site.Stability.ToString()),
                ModelTableCell.OfNumber(nonZero),
                ModelTableCell.OfNumber(explicitCount),
                ModelTableCell.OfText(invalid == 0 ? string.Empty : $"{invalid} invalid"),
            ],
            severity,
            severity == ModelRowSeverity.None ? string.Empty : severity.ToString());
    }

    private void OnTablePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (syncingSelection || args.PropertyName != nameof(ModelTableViewModel.SelectedRow))
        {
            return;
        }

        if (Table.SelectedRow is { } row)
        {
            Matrix.SelectSiteFromTable(row.ObjectId);
            selectSite?.Invoke(row.ObjectId);
            OnPropertyChanged(nameof(SelectedSiteId));
            OnPropertyChanged(nameof(ActiveParticleId));
        }
    }

    private void OnMatrixPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(SiteEnergyMatrixViewModel.SearchText):
                OnPropertyChanged(nameof(SearchText));
                break;
            case nameof(SiteEnergyMatrixViewModel.StabilityFilter):
                OnPropertyChanged(nameof(StabilityFilter));
                break;
            case nameof(SiteEnergyMatrixViewModel.NonZeroOnly):
                OnPropertyChanged(nameof(NonZeroOnly));
                break;
            case nameof(SiteEnergyMatrixViewModel.PageIndex):
                OnPropertyChanged(nameof(PageIndex));
                break;
            case nameof(SiteEnergyMatrixViewModel.PageCount):
                OnPropertyChanged(nameof(PageCount));
                break;
            case nameof(SiteEnergyMatrixViewModel.PageText):
                OnPropertyChanged(nameof(PageText));
                break;
            case nameof(SiteEnergyMatrixViewModel.HasInvalidEntries):
                OnPropertyChanged(nameof(HasInvalidEntries));
                break;
            case nameof(SiteEnergyMatrixViewModel.CanBulkEdit):
                OnPropertyChanged(nameof(CanBulkEdit));
                break;
            case nameof(SiteEnergyMatrixViewModel.CanExport):
                OnPropertyChanged(nameof(CanExport));
                break;
            case nameof(SiteEnergyMatrixViewModel.SelectedSiteId):
                OnPropertyChanged(nameof(SelectedSiteId));
                break;
            case nameof(SiteEnergyMatrixViewModel.ActiveParticleId):
                OnPropertyChanged(nameof(ActiveParticleId));
                break;
            case nameof(SiteEnergyMatrixViewModel.StatusMessage):
                OnPropertyChanged(nameof(StatusMessage));
                OnPropertyChanged(nameof(HasStatus));
                break;
            case nameof(SiteEnergyMatrixViewModel.ImportError):
                OnPropertyChanged(nameof(ImportError));
                OnPropertyChanged(nameof(HasImportError));
                break;
            case nameof(SiteEnergyMatrixViewModel.PendingImport):
                OnPropertyChanged(nameof(PendingImport));
                OnPropertyChanged(nameof(HasPendingImport));
                break;
            case nameof(SiteEnergyMatrixViewModel.SelectedInvalidEntry):
                OnPropertyChanged(nameof(SelectedInvalidEntry));
                break;
        }
    }

    private void SelectSiteFromMatrix(Guid siteId)
    {
        SyncTableSelection(siteId);
        selectSite?.Invoke(siteId);
        OnPropertyChanged(nameof(SelectedSiteId));
        OnPropertyChanged(nameof(ActiveParticleId));
    }

    private void SyncTableSelection(Guid siteId)
    {
        if (Table.SelectedRow?.ObjectId == siteId)
        {
            return;
        }

        syncingSelection = true;
        try
        {
            Table.SelectObject(siteId);
        }
        finally
        {
            syncingSelection = false;
        }
    }

    private static ImmutableArray<CellSite> GetModels(ProjectModel value) =>
        value.Model.Structure.Sites.IsDefault ? [] : value.Model.Structure.Sites;

    private ImmutableArray<ParticleId> UsedParticlesFor(ProjectModel value)
    {
        if (!ReferenceEquals(particleSnapshot, value))
        {
            particleSnapshot = value;
            cachedUsedParticles = SiteEnergyTable.UsedParticles(value);
        }

        return cachedUsedParticles;
    }

    private ImmutableArray<SiteEnergyInvalidEntry> InvalidEntriesFor(ProjectModel value)
    {
        if (!ReferenceEquals(invalidSnapshot, value) || !ReferenceEquals(invalidTemplateSnapshot, template))
        {
            invalidSnapshot = value;
            invalidTemplateSnapshot = template;
            cachedInvalidEntries = SiteEnergyTable.InvalidEntries(value, template);
        }

        return cachedInvalidEntries;
    }

    private static bool HasEntry(ParameterizationTemplate? selectedTemplate, CellSiteId siteId, ParticleId particle) =>
        selectedTemplate is not null
        && !selectedTemplate.SiteEnergies.IsDefaultOrEmpty
        && selectedTemplate.SiteEnergies.Any(entry => entry is not null
            && entry.SiteId == siteId
            && entry.ParticleId == particle);

    private bool HasEntry(CellSiteId siteId, ParticleId particle) => HasEntry(template, siteId, particle);

    private string[] TemplateNames(CellSiteId? siteId)
    {
        var templates = project.Parameterizations.IsDefault ? [] : project.Parameterizations;
        return
        [
            .. templates
                .Where(candidate => candidate is not null &&
                    !candidate.SiteEnergies.IsDefault &&
                    candidate.SiteEnergies.Any(siteEnergy =>
                        siteEnergy is not null && (siteId is null || siteEnergy.SiteId == siteId)))
                .Select(static candidate => candidate.Name)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

}
