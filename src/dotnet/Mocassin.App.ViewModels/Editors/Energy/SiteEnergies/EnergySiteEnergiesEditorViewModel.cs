// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>
/// The site-energy form editor: a paged matrix over every reference site, the invalid card, and the shared
/// inspector/usage plumbing. The base table is a non-rendered site-selection index; the matrix is the surface.
/// </summary>
internal sealed class EnergySiteEnergiesEditorViewModel : ModelEditorViewModel<CellSite>
{
    /// <summary>The small site-selection projection's column policy.</summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(2d)),
        new("Stability", ModelColumnWidth.Star(1d)),
        new("Non-zero", ModelColumnWidth.Fixed(80d), SortKind: ModelSortKind.Number),
        new("Status", ModelColumnWidth.Fixed(80d), IsSortable: false),
    ];

    /// <summary>Initializes the site-energy form editor.</summary>
    public EnergySiteEnergiesEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        IClipboardService clipboard,
        IStorageService storage)
        : base(session, ModelEditorDomains.SiteEnergiesEditor, layout)
    {
        Table.SetColumns(Columns);
        OpenSitesCommand = new RelayCommand(
            () => RequestNavigation(new ModelPath(ModelEditorDomains.CellSite, Guid.Empty)));
        OpenParticleSetsCommand = new RelayCommand(
            () => RequestNavigation(new ModelPath(ModelEditorDomains.ParticleSet, Guid.Empty)));
        Matrix = new SiteEnergyMatrixViewModel(session, clipboard, storage, SelectSiteFromMatrix, RequestNavigation);
        Table.PropertyChanged += OnTablePropertyChanged;
        DiagnosticSummary.PropertyChanged += OnDiagnosticSummaryChanged;
        Matrix.Refresh(session.Project);
        Matrix.ApplyDiagnostics(DiagnosticSummary.Diagnostics);
    }

    private ProjectModel? invalidSnapshot;
    private ImmutableArray<SiteEnergyInvalidEntry> cachedInvalidEntries = [];
    private ProjectModel? particleSnapshot;
    private ImmutableArray<ParticleId> cachedUsedParticles = [];

    /// <summary>Gets the matrix/form state.</summary>
    public SiteEnergyMatrixViewModel Matrix { get; }

    /// <summary>Gets a value indicating whether the project has reference sites.</summary>
    public bool HasSites => GetModels(Project).Length > 0;

    /// <summary>Gets a value indicating whether the matrix has a used-particle column.</summary>
    public bool HasUsedParticles => Matrix.Matrix.ColumnCount > 0;

    /// <summary>Gets a value indicating whether the no-occupation-set hint is needed.</summary>
    public bool NeedsParticleSetsHint => HasSites && !HasUsedParticles;

    /// <summary>Gets the command that opens the Sites document.</summary>
    public IRelayCommand OpenSitesCommand { get; }

    /// <summary>Gets the command that opens the Particle sets document.</summary>
    public IRelayCommand OpenParticleSetsCommand { get; }

    /// <inheritdoc />
    protected override IReadOnlyCollection<string> Domains =>
        [ModelEditorDomains.SiteEnergySet, ModelEditorDomains.SiteEnergyEntry];

    /// <inheritdoc />
    protected override ImmutableArray<CellSite> GetModels(ProjectModel project) =>
        project.Model.Structure.Sites.IsDefault ? [] : project.Model.Structure.Sites;

    /// <inheritdoc />
    protected override Guid GetId(CellSite model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(CellSite model)
    {
        var nonZero = CountNonZero(model);
        var invalid = InvalidEntriesFor(Project)
            .Count(entry => entry.SiteId is { } siteId && siteId.Value == model.Id.Value);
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

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(CellSite model) => null;

    /// <inheritdoc />
    protected override bool IsReadOnlyObject(Guid objectId) => false;

    /// <inheritdoc />
    protected override void AddCore()
    {
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId) => false;

    /// <inheritdoc />
    protected override bool ShouldReload(ProjectChangedEventArgs args) =>
        !(args.Kind == ProjectChangeKind.Edited && Matrix.HasPendingLocalCellCommit);

    /// <inheritdoc />
    protected override void RefreshOptions(ProjectModel project)
    {
        if (!Matrix.TryConsumePendingLocalCell(project))
        {
            Matrix.Refresh(project);
        }

        Matrix.ApplyDiagnostics(DiagnosticSummary.Diagnostics);
        OnPropertyChanged(nameof(HasSites));
        OnPropertyChanged(nameof(HasUsedParticles));
        OnPropertyChanged(nameof(NeedsParticleSetsHint));
    }

    /// <inheritdoc />
    public override bool TryNavigate(ModelPath path, NavigationIntent intent)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Domain == ModelEditorDomains.SiteEnergySet)
        {
            if (intent == NavigationIntent.Activate)
            {
                return true;
            }

            if (path.ObjectId != Guid.Empty && !RequestSelection(path.ObjectId))
            {
                return false;
            }

            if (path.ObjectId != Guid.Empty)
            {
                Matrix.SelectSite(path.ObjectId, null, intent == NavigationIntent.FocusProperty);
                if (IsReadOnly)
                {
                    Matrix.ReportReadOnlyNavigation(path.ObjectId, null);
                }
            }

            if (intent == NavigationIntent.FocusProperty && !IsReadOnly)
            {
                RequestFocus("matrix");
            }

            return true;
        }

        if (path.Domain == ModelEditorDomains.SiteEnergyEntry)
        {
            if (intent == NavigationIntent.Activate)
            {
                return true;
            }

            if (path.ObjectId == Guid.Empty || !RequestSelection(path.ObjectId))
            {
                return false;
            }

            var particle = ParseEntryProperty(path.Property);
            Matrix.SelectSite(path.ObjectId, particle, intent == NavigationIntent.FocusProperty);
            if (IsReadOnly)
            {
                Matrix.ReportReadOnlyNavigation(path.ObjectId, particle);
            }
            else if (intent == NavigationIntent.FocusProperty)
            {
                RequestFocus("matrix");
            }

            return true;
        }

        return base.TryNavigate(path, intent);
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var site = GetModels(Project).FirstOrDefault(candidate => candidate.Id.Value == row.ObjectId);
        if (site is null)
        {
            return [];
        }

        var values = UsedParticlesFor(Project)
            .Where(particle => SiteEnergyTable.IsValidCombination(Project, site.Id, particle))
            .Select(particle => SiteEnergyTable.Value(Project, site.Id, particle))
            .ToArray();
        var nonZero = values.Count(static value => value != 0d);
        var barrier = site.Stability == SiteStability.Unstable ? nonZero : 0;
        var templates = TemplateNames(site.Id);
        return
        [
            $"Stability: {site.Stability}",
            $"Non-zero entries: {nonZero}",
            $"Total: {values.Sum().ToString("G", CultureInfo.InvariantCulture)} eV",
            $"Minimum: {(values.Length == 0 ? 0d : values.Min()).ToString("G", CultureInfo.InvariantCulture)} eV",
            $"Maximum: {(values.Length == 0 ? 0d : values.Max()).ToString("G", CultureInfo.InvariantCulture)} eV",
            $"Unstable barrier entries: {barrier}",
            $"Templates: {(templates.Length == 0 ? "none" : string.Join(", ", templates))}",
            $"Invalid entries: {InvalidEntriesFor(Project).Count(entry => entry.SiteId is { } siteId && siteId.Value == site.Id.Value)}",
        ];
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails()
    {
        var sites = GetModels(Project);
        var values = sites.SelectMany(site => UsedParticlesFor(Project)
            .Where(particle => SiteEnergyTable.IsValidCombination(Project, site.Id, particle))
            .Select(particle => (Site: site, Value: SiteEnergyTable.Value(Project, site.Id, particle)))).ToArray();
        return
        [
            $"Reference sites: {sites.Length}",
            $"Sites with non-zero entries: {values.Where(static item => item.Value != 0d).Select(static item => item.Site.Id).Distinct().Count()}",
            $"Non-zero entries: {values.Count(static item => item.Value != 0d)}",
            $"Unstable barrier entries: {values.Count(static item => item.Value != 0d && item.Site.Stability == SiteStability.Unstable)}",
            $"Used particles: {UsedParticlesFor(Project).Length}",
            $"Templates overriding site energies: {TemplateNames(null).Length}",
            $"Invalid entries: {InvalidEntriesFor(Project).Length}",
        ];
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        Table.PropertyChanged -= OnTablePropertyChanged;
        DiagnosticSummary.PropertyChanged -= OnDiagnosticSummaryChanged;
        base.OnDisposed();
    }

    private void OnTablePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ModelTableViewModel.SelectedRow)
            && Table.SelectedRow is { } row)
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
        if (!ReferenceEquals(invalidSnapshot, project))
        {
            invalidSnapshot = project;
            cachedInvalidEntries = SiteEnergyTable.InvalidEntries(project);
        }

        return cachedInvalidEntries;
    }

    private int CountNonZero(CellSite site) =>
        UsedParticlesFor(Project)
            .Count(particle => SiteEnergyTable.IsValidCombination(Project, site.Id, particle)
                && SiteEnergyTable.Value(Project, site.Id, particle) != 0d);

    private string[] TemplateNames(CellSiteId? siteId)
    {
        var templates = Project.Parameterizations.IsDefault ? [] : Project.Parameterizations;
        return
        [
            .. templates
                .Where(template => !template.SiteEnergyOverrides.IsDefault
                    && template.SiteEnergyOverrides.Any(overrideValue =>
                        siteId is null || overrideValue.SiteId == siteId))
                .Select(static template => template.Name)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static ParticleId? ParseEntryProperty(string? property)
    {
        if (string.IsNullOrWhiteSpace(property)
            || !property.StartsWith("entry:", StringComparison.Ordinal))
        {
            return null;
        }

        return Guid.TryParse(property["entry:".Length..], out var value)
            ? ParticleId.Create(value)
            : null;
    }
}

/// <summary>The site-energy form document.</summary>
internal sealed class EnergySiteEnergiesEditorDocumentViewModel : ModelEditorDocumentViewModel
{
    /// <summary>Initializes the form document.</summary>
    public EnergySiteEnergiesEditorDocumentViewModel(ModelEditorDescriptor descriptor, ModelEditorViewModel editor)
        : base(descriptor, editor)
    {
    }

    /// <summary>Gets the typed site-energy editor.</summary>
    public EnergySiteEnergiesEditorViewModel SiteEnergies => (EnergySiteEnergiesEditorViewModel)Editor;
}
