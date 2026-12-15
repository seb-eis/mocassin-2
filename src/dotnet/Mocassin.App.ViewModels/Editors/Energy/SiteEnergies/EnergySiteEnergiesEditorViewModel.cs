// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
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
/// The site-energy form editor: a parameterization-template picker, a paged matrix over every reference site,
/// the invalid card, and the shared inspector/usage plumbing. It edits the selected template's site energies.
/// </summary>
internal sealed class EnergySiteEnergiesEditorViewModel : ModelEditorViewModel<CellSite>
{
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(2d)),
        new("Stability", ModelColumnWidth.Star(1d)),
        new("Non-zero", ModelColumnWidth.Fixed(80d), SortKind: ModelSortKind.Number),
        new("Status", ModelColumnWidth.Fixed(80d), IsSortable: false),
    ];

    private readonly ParameterizationTemplateCreationService templateCreator;
    private ParameterizationTemplate? selectedTemplate;
    private string? templateMessage;
    private bool syncingTemplates;

    public EnergySiteEnergiesEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        IClipboardService clipboard,
        IStorageService storage,
        ParameterizationTemplateCreationService? templateCreator = null)
        : base(session, ModelEditorDomains.SiteEnergiesEditor, layout)
    {
        this.templateCreator = templateCreator ?? new ParameterizationTemplateCreationService();
        Table.SetColumns(Columns);
        OpenSitesCommand = new RelayCommand(
            () => RequestNavigation(new ModelPath(ModelEditorDomains.CellSite, Guid.Empty)));
        OpenParticleSetsCommand = new RelayCommand(
            () => RequestNavigation(new ModelPath(ModelEditorDomains.ParticleSet, Guid.Empty)));
        CreateTemplateCommand = new AsyncRelayCommand(CreateTemplateAsync, () => CanEdit);
        Matrix = new SiteEnergyMatrixViewModel(session, clipboard, storage, SelectSiteFromMatrix, RequestNavigation);
        Table.PropertyChanged += OnTablePropertyChanged;
        DiagnosticSummary.PropertyChanged += OnDiagnosticSummaryChanged;
        RefreshTemplateList(Project, refreshMatrix: true);
        Matrix.ApplyDiagnostics(DiagnosticSummary.Diagnostics);
    }

    private ImmutableArray<SiteEnergyInvalidEntry> cachedInvalidEntries = [];
    private ProjectModel? invalidSnapshot;
    private ParameterizationTemplate? invalidTemplateSnapshot;
    private ImmutableArray<ParticleId> cachedUsedParticles = [];
    private ProjectModel? particleSnapshot;

    public ObservableCollection<ParameterizationTemplate> Templates { get; } = [];

    public SiteEnergyMatrixViewModel Matrix { get; }

    public ParameterizationTemplate? SelectedTemplate
    {
        get => selectedTemplate;
        set => SelectTemplate(value);
    }

    public bool HasTemplate => selectedTemplate is not null;

    public bool HasTemplateMessage => !string.IsNullOrWhiteSpace(TemplateMessage);

    public string? TemplateMessage
    {
        get => templateMessage;
        private set
        {
            if (SetProperty(ref templateMessage, value))
            {
                OnPropertyChanged(nameof(HasTemplateMessage));
            }
        }
    }

    public bool HasSites => GetModels(Project).Length > 0;
    public bool HasUsedParticles => Matrix.Matrix.ColumnCount > 0;
    public bool NeedsParticleSetsHint => HasSites && HasTemplate && !HasUsedParticles;

    public IRelayCommand OpenSitesCommand { get; }
    public IRelayCommand OpenParticleSetsCommand { get; }
    public IAsyncRelayCommand CreateTemplateCommand { get; }

    protected override IReadOnlyCollection<string> Domains => [ModelEditorDomains.Parameterization];

    protected override ImmutableArray<CellSite> GetModels(ProjectModel project) =>
        project.Model.Structure.Sites.IsDefault ? [] : project.Model.Structure.Sites;

    protected override Guid GetId(CellSite model) => model.Id.Value;

    protected override ModelTableRow ToRow(CellSite model)
    {
        var nonZero = CountNonZero(model);
        var invalid = InvalidEntriesFor(Project).Count(
            entry => entry.SiteId is { } siteId && siteId.Value == model.Id.Value);
        var severity = invalid == 0 ? ModelRowSeverity.None : ModelRowSeverity.Warning;
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfText(model.Stability.ToString()),
                ModelTableCell.OfNumber(nonZero),
                ModelTableCell.OfText(invalid == 0 ? string.Empty : $"{invalid} invalid"),
            ],
            severity,
            severity == ModelRowSeverity.None ? string.Empty : severity.ToString());
    }

    protected override ModelDetailViewModel? CreateDetailFor(CellSite model) => null;
    protected override bool IsReadOnlyObject(Guid objectId) => false;
    protected override void AddCore() { }
    protected override bool RemoveCore(Guid objectId) => false;

    protected override bool ShouldReload(ProjectChangedEventArgs args) =>
        !(args.Kind == ProjectChangeKind.Edited && Matrix.HasPendingLocalCellCommit);

    protected override void RefreshOptions(ProjectModel project)
    {
        if (Matrix is null)
        {
            return;
        }

        RefreshTemplateList(project, refreshMatrix: false);
        if (!Matrix.TryConsumePendingLocalCell(project, selectedTemplate))
        {
            Matrix.Refresh(project, selectedTemplate);
        }

        Matrix.ApplyDiagnostics(DiagnosticSummary.Diagnostics);
        OnPropertyChanged(nameof(HasSites));
        OnPropertyChanged(nameof(HasUsedParticles));
        OnPropertyChanged(nameof(NeedsParticleSetsHint));
        CreateTemplateCommand.NotifyCanExecuteChanged();
    }

    public override bool TryNavigate(ModelPath path, NavigationIntent intent)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Domain == ModelEditorDomains.Parameterization)
        {
            if (intent == NavigationIntent.Activate)
            {
                return true;
            }

            if (path.Property is null || !path.Property.StartsWith("siteEnergies", StringComparison.Ordinal))
            {
                return true;
            }

            if (path.ObjectId != Guid.Empty)
            {
                var templateId = ParameterizationId.Create(path.ObjectId);
                var matching = Project.Parameterizations.IsDefault
                    ? null
                    : Project.Parameterizations.FirstOrDefault(candidate => candidate is not null && candidate.Id == templateId);
                if (matching is not null)
                {
                    SelectTemplate(matching);
                }
            }

            var (siteId, particleId) = ParseSiteEnergyPath(path.Property);
            if (siteId is { } site)
            {
                if (!RequestSelection(site.Value))
                {
                    return false;
                }

                Matrix.SelectSite(site.Value, particleId, intent == NavigationIntent.FocusProperty);
                if (IsReadOnly)
                {
                    Matrix.ReportReadOnlyNavigation(site.Value, particleId);
                }
                else if (intent == NavigationIntent.FocusProperty)
                {
                    RequestFocus("matrix");
                }
            }

            return true;
        }

        return base.TryNavigate(path, intent);
    }

    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var site = GetModels(Project).FirstOrDefault(candidate => candidate.Id.Value == row.ObjectId);
        if (site is null)
        {
            return [];
        }

        var values = UsedParticlesFor(Project)
            .Where(particle => SiteEnergyTable.IsValidCombination(Project, site.Id, particle))
            .Select(particle => SiteEnergyTable.Value(SelectedTemplate, site.Id, particle))
            .ToArray();
        var nonZero = values.Count(static value => value != 0d);
        var barrier = site.Stability == SiteStability.Unstable ? nonZero : 0;
        var templates = TemplateNames(site.Id);
        return
        [
            $"Selected template: {SelectedTemplate?.Name ?? "none"}",
            $"Stability: {site.Stability}",
            $"Non-zero entries: {nonZero}",
            $"Total: {values.Sum().ToString("G", CultureInfo.InvariantCulture)} eV",
            $"Minimum: {(values.Length == 0 ? 0d : values.Min()).ToString("G", CultureInfo.InvariantCulture)} eV",
            $"Maximum: {(values.Length == 0 ? 0d : values.Max()).ToString("G", CultureInfo.InvariantCulture)} eV",
            $"Unstable barrier entries: {barrier}",
            $"Templates defining site energies: {(templates.Length == 0 ? "none" : string.Join(", ", templates))}",
            $"Invalid entries: {InvalidEntriesFor(Project).Count(entry => entry.SiteId is { } siteId && siteId.Value == site.Id.Value)}",
        ];
    }

    protected override IReadOnlyList<string> GetInspectorDetails()
    {
        var sites = GetModels(Project);
        var values = sites.SelectMany(site => UsedParticlesFor(Project)
            .Where(particle => SiteEnergyTable.IsValidCombination(Project, site.Id, particle))
            .Select(particle => (Site: site, Value: SiteEnergyTable.Value(SelectedTemplate, site.Id, particle)))).ToArray();
        return
        [
            $"Selected template: {SelectedTemplate?.Name ?? "none"}",
            $"Reference sites: {sites.Length}",
            $"Sites with non-zero entries: {values.Where(static item => item.Value != 0d).Select(static item => item.Site.Id).Distinct().Count()}",
            $"Non-zero entries: {values.Count(static item => item.Value != 0d)}",
            $"Unstable barrier entries: {values.Count(static item => item.Value != 0d && item.Site.Stability == SiteStability.Unstable)}",
            $"Used particles: {UsedParticlesFor(Project).Length}",
            $"Templates defining site energies: {TemplateNames(null).Length}",
            $"Invalid entries: {InvalidEntriesFor(Project).Length}",
        ];
    }

    protected override void OnDisposed()
    {
        Table.PropertyChanged -= OnTablePropertyChanged;
        DiagnosticSummary.PropertyChanged -= OnDiagnosticSummaryChanged;
        base.OnDisposed();
    }

    private void OnTablePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ModelTableViewModel.SelectedRow) && Table.SelectedRow is { } row)
        {
            Matrix.SelectSiteFromTable(row.ObjectId);
        }
    }

    private void OnDiagnosticSummaryChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DiagnosticSummary.Diagnostics))
        {
            Matrix.ApplyDiagnostics(DiagnosticSummary.Diagnostics);
        }
    }

    private void SelectSiteFromMatrix(Guid siteId)
    {
        if (Table.SelectedRow?.ObjectId != siteId)
        {
            RequestSelection(siteId);
        }
    }

    private void RefreshTemplateList(ProjectModel project, bool refreshMatrix)
    {
        var previousId = selectedTemplate?.Id;
        var templates = (project.Parameterizations.IsDefault ? [] : project.Parameterizations)
            .Where(static template => template is not null)
            .OrderBy(static template => template.Id.Value)
            .ToArray();
        syncingTemplates = true;
        try
        {
            Templates.Clear();
            foreach (var template in templates)
            {
                Templates.Add(template);
            }

            selectedTemplate = previousId is { } id
                ? templates.FirstOrDefault(candidate => candidate.Id == id) ?? templates.FirstOrDefault()
                : templates.FirstOrDefault();
            OnPropertyChanged(nameof(SelectedTemplate));
            OnPropertyChanged(nameof(HasTemplate));
        }
        finally
        {
            syncingTemplates = false;
        }

        if (refreshMatrix)
        {
            Matrix.Refresh(project, selectedTemplate);
        }
    }

    private void SelectTemplate(ParameterizationTemplate? value)
    {
        if (syncingTemplates)
        {
            return;
        }

        if (selectedTemplate?.Id == value?.Id && ReferenceEquals(selectedTemplate, value))
        {
            return;
        }

        selectedTemplate = value is null
            ? null
            : Project.Parameterizations.FirstOrDefault(
                candidate => candidate is not null && candidate.Id == value.Id) ?? value;
        if (SelectedTemplate is not null && !Templates.Any(candidate => candidate.Id == SelectedTemplate.Id))
        {
            Templates.Add(SelectedTemplate);
        }

        OnPropertyChanged();
        OnPropertyChanged(nameof(HasTemplate));
        OnPropertyChanged(nameof(NeedsParticleSetsHint));
        Matrix.Refresh(Project, selectedTemplate);
        _ = RequestSelectionForCurrentTemplate();
    }

    private bool RequestSelectionForCurrentTemplate()
    {
        var sites = GetModels(Project);
        return sites.IsDefaultOrEmpty
            || Table.SelectedRow is null
            || sites.Any(site => site.Id.Value == Table.SelectedRow.ObjectId);
    }

    private async Task CreateTemplateAsync()
    {
        if (!CanEdit)
        {
            return;
        }

        TemplateMessage = null;
        var names = (Project.Parameterizations.IsDefault ? [] : Project.Parameterizations)
            .Select(static template => template.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = "Parameters";
        var suffix = 2;
        while (names.Contains(name))
        {
            name = $"Parameters {suffix++}";
        }

        var created = templateCreator.Create(
            Project,
            new ParameterizationTemplateOptions { Name = name });
        if (created.Template is not { } template)
        {
            TemplateMessage = created.Diagnostics.Length == 0
                ? "The parameterization template could not be created."
                : string.Join("; ", created.Diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
            return;
        }

        var applied = Coordinator.Apply(
            "Create parameterization template",
            (editor, candidate) => editor.AddParameterizationTemplate(candidate, template));
        if (applied.Outcome != EditApplyOutcome.Applied)
        {
            TemplateMessage = applied.Message ?? "The parameterization template could not be added.";
            return;
        }

        var selected = Project.Parameterizations.IsDefault
            ? null
            : Project.Parameterizations.FirstOrDefault(candidate => candidate is not null && candidate.Id == template.Id);
        SelectTemplate(selected ?? template);
        await Task.CompletedTask;
    }

    private ImmutableArray<ParticleId> UsedParticlesFor(ProjectModel project)
    {
        if (!ReferenceEquals(particleSnapshot, project))
        {
            particleSnapshot = project;
            cachedUsedParticles = SiteEnergyTable.UsedParticles(project);
        }

        return cachedUsedParticles;
    }

    private ImmutableArray<SiteEnergyInvalidEntry> InvalidEntriesFor(ProjectModel project)
    {
        if (!ReferenceEquals(invalidSnapshot, project) || !ReferenceEquals(invalidTemplateSnapshot, selectedTemplate))
        {
            invalidSnapshot = project;
            invalidTemplateSnapshot = selectedTemplate;
            cachedInvalidEntries = SiteEnergyTable.InvalidEntries(project, selectedTemplate);
        }

        return cachedInvalidEntries;
    }

    private int CountNonZero(CellSite site) =>
        UsedParticlesFor(Project)
            .Count(particle => SiteEnergyTable.IsValidCombination(Project, site.Id, particle)
                && SiteEnergyTable.Value(SelectedTemplate, site.Id, particle) != 0d);

    private string[] TemplateNames(CellSiteId? siteId)
    {
        var templates = Project.Parameterizations.IsDefault ? [] : Project.Parameterizations;
        return
        [
            .. templates
                .Where(template => !template.SiteEnergies.IsDefault
                    && template.SiteEnergies.Any(siteEnergy =>
                        siteId is null || siteEnergy.SiteId == siteId))
                .Select(static template => template.Name)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static (CellSiteId? SiteId, ParticleId? ParticleId) ParseSiteEnergyPath(string? property)
    {
        if (string.IsNullOrWhiteSpace(property))
        {
            return (null, null);
        }

        var parts = property.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !string.Equals(parts[0], "siteEnergies", StringComparison.Ordinal)
            || !Guid.TryParse(parts[1], out var siteGuid))
        {
            return (null, null);
        }

        ParticleId? particle = parts.Length >= 3 && Guid.TryParse(parts[2], out var particleGuid)
            ? ParticleId.Create(particleGuid)
            : null;
        return (CellSiteId.Create(siteGuid), particle);
    }
}

internal sealed class EnergySiteEnergiesEditorDocumentViewModel : ModelEditorDocumentViewModel
{
    public EnergySiteEnergiesEditorDocumentViewModel(ModelEditorDescriptor descriptor, ModelEditorViewModel editor)
        : base(descriptor, editor)
    {
    }

    public EnergySiteEnergiesEditorViewModel SiteEnergies => (EnergySiteEnergiesEditorViewModel)Editor;
}
