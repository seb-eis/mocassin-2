// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Units;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The stable-environment form: cutoff, staged filter list/detail, radial shell, live totals, and one-undo-entry
/// apply through the shared coordinator.
/// </summary>
internal sealed class StableEnvironmentFormViewModel : ModelDetailViewModel
{
    /// <inheritdoc />
    protected override Mocassin.Core.Diagnostics.ModelPath? CreateViewerNavigationPath() =>
        SelectedDiagramSite is { } site && site.Value.Value != Guid.Empty
            ? new Mocassin.Core.Diagnostics.ModelPath("viewer", site.Value.Value, Mocassin.App.ViewModels.Editors.ModelEditorDomains.CellSite)
            : null;

    private readonly ProjectSession session;
    private readonly IEnergyPreviewService previewService;
    private readonly IEnergyGeometryPreviewService geometryService;
    private readonly EnergyGeometryValidator geometryValidator;
    private readonly PreviewScheduler? previewScheduler;
    private ProjectModel project;
    private StableEnvironment loadedEnvironment = StableEnvironment.Default;
    private string cutoffText = string.Empty;
    private string? cutoffError;
    private bool loading;
    private bool disposed;

    /// <summary>
    /// Initializes the stable-environment form.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="previewService">The shared energy preview service.</param>
    /// <param name="geometryService">The geometry shell preview service.</param>
    /// <param name="geometryValidator">The shared geometry validator used by the pre-apply gate.</param>
    /// <param name="timeProvider">The optional debounce clock.</param>
    /// <param name="uiDispatcher">The optional debounce dispatcher.</param>
    /// <param name="viewerSceneService">The optional shared viewer scene service.</param>
    public StableEnvironmentFormViewModel(
        ProjectSession session,
        IEnergyPreviewService previewService,
        IEnergyGeometryPreviewService geometryService,
        EnergyGeometryValidator geometryValidator,
        TimeProvider? timeProvider = null,
        IUiDispatcher? uiDispatcher = null,
        ViewerSceneService? viewerSceneService = null)
        : base(Guid.Empty)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.geometryService = geometryService ?? throw new ArgumentNullException(nameof(geometryService));
        this.geometryValidator = geometryValidator ?? throw new ArgumentNullException(nameof(geometryValidator));
        previewScheduler = timeProvider is not null && uiDispatcher is not null
            ? new PreviewScheduler(timeProvider, uiDispatcher)
            : null;
        Filters = new EnergyFilterTableViewModel(stableEnvironment: true);
        Filters.Changed += OnFiltersChanged;
        Filters.PropertyChanged += OnFiltersPropertyChanged;
        AddFilterCommand = Filters.AddCommand;
        RemoveFilterCommand = Filters.RemoveCommand;
        DuplicateFilterCommand = Filters.DuplicateCommand;
        Summary = new EnergyStableSummaryViewModel();
        CostPreview = new EnergyCostPreviewViewModel();
        ShellSummary = new EnergyShellSummaryViewModel();
        EmbeddedViewer = new ViewerInstanceViewModel(
            viewerSceneService ?? new ViewerSceneService());
        EmbeddedViewer.ConfigureSelection(new ViewerSelectionAdapter(OnPreviewTagSelected));
        project = session.Project;
        LoadFrom(project);
    }

    /// <summary>Gets the filter table.</summary>
    public EnergyFilterTableViewModel Filters { get; }

    /// <summary>Gets the stable totals.</summary>
    public EnergyStableSummaryViewModel Summary { get; }

    /// <summary>Gets the advisory cost panel foundation.</summary>
    public EnergyCostPreviewViewModel CostPreview { get; }

    /// <summary>Gets the radial-shell summary state.</summary>
    public EnergyShellSummaryViewModel ShellSummary { get; }

    /// <summary>Gets the reusable embedded preview instance.</summary>
    public ViewerInstanceViewModel EmbeddedViewer { get; }

    /// <summary>Gets the accessible preview summary text.</summary>
    public string PreviewSummaryText => EmbeddedViewer.SummaryText;

    /// <summary>Gets the stable-site options for the diagram centre.</summary>
    public ObservableCollection<ReferenceOption<CellSiteId>> DiagramSites { get; } = [];

    /// <summary>Gets the add-filter command.</summary>
    public IRelayCommand AddFilterCommand { get; }

    /// <summary>Gets the remove-filter command.</summary>
    public IRelayCommand RemoveFilterCommand { get; }

    /// <summary>Gets the duplicate-filter command.</summary>
    public IRelayCommand DuplicateFilterCommand { get; }

    private ReferenceOption<CellSiteId>? selectedDiagramSite;
    private bool selectedDiagramSiteInitialized;

    /// <summary>Gets or sets the diagram centre.</summary>
    public ReferenceOption<CellSiteId>? SelectedDiagramSite
    {
        get => selectedDiagramSite;
        set
        {
            if (SetProperty(ref selectedDiagramSite, value) && !loading)
            {
                SchedulePreview();
            }
        }
    }

    /// <summary>Gets or sets the cutoff text.</summary>
    public string CutoffText
    {
        get => cutoffText;
        set
        {
            if (!SetProperty(ref cutoffText, value ?? string.Empty) || loading)
            {
                return;
            }

            ValidateCutoff();
            HasUncommittedChanges = true;
            NotifyCanApplyChanged();
            SchedulePreview();
        }
    }

    /// <summary>Gets the cutoff error.</summary>
    public string? CutoffError
    {
        get => cutoffError;
        private set
        {
            if (SetProperty(ref cutoffError, value))
            {
                OnPropertyChanged(nameof(HasCutoffError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the cutoff has an error.</summary>
    public bool HasCutoffError => !string.IsNullOrWhiteSpace(CutoffError);

    /// <summary>Gets a value indicating whether the form is editable.</summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <inheritdoc />
    public override bool CanApply => base.CanApply && !HasCutoffError && Filters.IsFormValid;

    /// <inheritdoc />
    protected override string Description => "Update stable environment";

    /// <summary>
    /// Replaces the project snapshot and refreshes options, values, and previews.
    /// </summary>
    /// <param name="value">The current project.</param>
    public void RefreshFromProject(ProjectModel value)
    {
        ArgumentNullException.ThrowIfNull(value);
        project = value;
        RefreshSiteOptions();
        var current = value.Model.StableEnvironment ?? StableEnvironment.Default;
        if (!HasUncommittedChanges)
        {
            LoadFrom(value);
        }
        else if (current != loadedEnvironment)
        {
            MarkConflict();
            SchedulePreview();
        }
        else
        {
            SchedulePreview();
        }
    }

    /// <summary>
    /// Selects the filter row for a diagnostic centre site.
    /// </summary>
    /// <param name="siteAId">The centre-site id.</param>
    /// <returns><see langword="true"/> when a row was selected.</returns>
    public bool SelectFilterByCentre(Guid siteAId) => Filters.SelectBySiteA(siteAId);

    /// <summary>
    /// Requests focus for a form field.
    /// </summary>
    /// <param name="property">The property name.</param>
    public void FocusProperty(string property) => FocusField(property);

    /// <summary>
    /// Recomputes the preview synchronously; used by tests and the visual harness.
    /// </summary>
    public void RefreshPreviewNow()
    {
        previewScheduler?.CancelPending();
        ValidateCutoff();
        if (!NumericExpression.TryParse(CutoffText, out var cutoff, out _))
        {
            cutoff = loadedEnvironment.Cutoff.Value;
        }

        var center = SelectedDiagramSite?.Value
            ?? project.Structure.Sites.FirstOrDefault(static site => site.Stability == SiteStability.Stable)?.Id;
        var built = Filters.BuildPreviewFilters(Math.Max(cutoff, 0d));
        var enabled = new StableEnvironment(new LengthAngstrom(Math.Max(cutoff, 0d)), built.Effective);
        var selected = Filters.SelectedRow?.StagedIndex;
        ApplySnapshot(ComputeSnapshot(project, enabled, built, selected, center));
    }

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot)
    {
        if (!CanApply || !NumericExpression.TryParse(CutoffText, out var cutoff, out _))
        {
            return NoOp(projectSnapshot);
        }

        var environment = new StableEnvironment(
            new LengthAngstrom(cutoff),
            Filters.BuildFilters(cutoff, includeDisabled: false));
        var candidate = projectSnapshot with
        {
            Model = projectSnapshot.Model with { StableEnvironment = environment },
        };
        var diagnostics = geometryValidator.Validate(candidate.Model);
        if (diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ProjectEditResult(projectSnapshot, null, diagnostics);
        }

        return editor.SetStableEnvironment(projectSnapshot, environment);
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        if (Coordinator is null)
        {
            return;
        }

        project = Coordinator.Document.Project;
        LoadFrom(project);
        HasUncommittedChanges = false;
        NotifyCanApplyChanged();
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot) => RefreshFromProject(projectSnapshot);

    /// <inheritdoc />
    protected override void OnAttached()
    {
        OnPropertyChanged(nameof(CanEditForm));
        Filters.CanMutate = CanEditForm;
        Filters.RefreshCommands();
        NotifyCanApplyChanged();
        RefreshPreviewNow();
    }

    /// <inheritdoc />
    protected override void OnCanApplyChanged()
    {
        Filters.CanMutate = CanEditForm;
        Filters.RefreshCommands();
    }

    /// <summary>
    /// Disposes the scheduler and row subscriptions.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        previewScheduler?.Dispose();
        EmbeddedViewer.Dispose();
        Filters.Changed -= OnFiltersChanged;
        Filters.PropertyChanged -= OnFiltersPropertyChanged;
    }

    private void RebuildEmbeddedPreview(
        EnergyNeighbourShell? shell,
        double cutoff,
        IReadOnlyDictionary<Guid, string> siteNames,
        ImmutableArray<InteractionFilter> effectiveFilters,
        ImmutableArray<int> effectiveFilterStagedIndices,
        int? selectedFilterIndex)
    {
        if (shell is null || shell.CenterSiteId.Value == Guid.Empty)
        {
            EmbeddedViewer.LoadNow(null);
            OnPropertyChanged(nameof(PreviewSummaryText));
            return;
        }

        var structurePreview = new StructurePreviewService().TryCreatePreview(project.Structure, 1, 1, 1, out _);
        if (structurePreview is null)
        {
            EmbeddedViewer.LoadNow(null);
            return;
        }

        var source = new EnergyShellSceneSource(
            project,
            structurePreview,
            shell,
            cutoff,
            effectiveFilters,
            effectiveFilterStagedIndices,
            selectedFilterIndex);
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowCell = true,
            ShowAtoms = true,
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
            Quality = 0,
            StyleOverrides = Mocassin.App.ViewModels.Viewer.Settings.ViewerStyleResolver.FromProject(project),
            Background = Mocassin.App.ViewModels.Viewer.Settings.ViewerStyleResolver.ResolveBackground(project.ViewSettings.Background),
        };
        EmbeddedViewer.LoadNow(new ViewerSceneRequest(source, presentation));
        OnPropertyChanged(nameof(PreviewSummaryText));
    }

    private void OnPreviewTagSelected(SceneTag? tag)
    {
        if (tag is null || !string.Equals(tag.Domain, "cellSite", StringComparison.Ordinal) || tag.ObjectId is null)
        {
            return;
        }

        var filter = Filters.Rows.FirstOrDefault(row => row.SiteAPicker.Selected?.Value.Value == tag.ObjectId.Value);
        if (filter is not null)
        {
            Filters.SelectedRow = filter;
        }
    }

    private void LoadFrom(ProjectModel projectSnapshot)
    {
        loading = true;
        try
        {
            loadedEnvironment = projectSnapshot.Model.StableEnvironment ?? StableEnvironment.Default;
            cutoffText = loadedEnvironment.Cutoff.Value.ToString("0.######", CultureInfo.InvariantCulture);
            CutoffError = null;
            RefreshSiteOptions();
            Filters.Load(loadedEnvironment.Filters);
            if (!selectedDiagramSiteInitialized || SelectedDiagramSite is null)
            {
                SelectedDiagramSite = DiagramSites.FirstOrDefault();
                selectedDiagramSiteInitialized = true;
            }

            HasUncommittedChanges = false;
            OnPropertyChanged(nameof(CutoffText));
            OnPropertyChanged(nameof(CanEditForm));
            NotifyCanApplyChanged();
        }
        finally
        {
            loading = false;
        }

        SchedulePreview();
    }

    private void RefreshSiteOptions()
    {
        CellSite[] stableSites = project.Structure.Sites.IsDefault
            ? []
            : [.. project.Structure.Sites.Where(static site => site.Stability == SiteStability.Stable)];
        Filters.SetProject(project);
        var selected = SelectedDiagramSite?.Value;
        DiagramSites.Clear();
        foreach (var site in stableSites)
        {
            DiagramSites.Add(new ReferenceOption<CellSiteId>(site.Id, site.Name));
        }

        if (selected is { } id)
        {
            SelectedDiagramSite = DiagramSites.FirstOrDefault(option => option.Value == id);
        }
    }

    private void ValidateCutoff()
    {
        if (!NumericExpression.TryParse(CutoffText, out var cutoff, out var error))
        {
            CutoffError = error;
            return;
        }

        if (cutoff <= 0d)
        {
            CutoffError = "Cutoff must be positive.";
            return;
        }

        CutoffError = null;
        Filters.Validate(cutoff);
    }

    private void OnFiltersChanged(object? sender, EventArgs args)
    {
        if (loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        if (NumericExpression.TryParse(CutoffText, out var cutoff, out _))
        {
            Filters.Validate(cutoff);
        }

        NotifyCanApplyChanged();
        SchedulePreview();
    }

    private void OnFiltersPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(EnergyFilterTableViewModel.SelectedRow)
            && Filters.SelectedRow?.SiteAPicker.Selected is { } siteA)
        {
            SelectedDiagramSite = DiagramSites.FirstOrDefault(option => option.Value == siteA.Value)
                ?? SelectedDiagramSite;
        }
    }

    private void SchedulePreview()
    {
        if (loading || disposed)
        {
            return;
        }

        ValidateCutoff();
        if (!NumericExpression.TryParse(CutoffText, out var cutoff, out _))
        {
            cutoff = loadedEnvironment.Cutoff.Value;
        }

        var center = SelectedDiagramSite?.Value
            ?? project.Structure.Sites.FirstOrDefault(static site => site.Stability == SiteStability.Stable)?.Id;
        var built = Filters.BuildPreviewFilters(Math.Max(cutoff, 0d));
        var enabled = new StableEnvironment(new LengthAngstrom(Math.Max(cutoff, 0d)), built.Effective);
        var selected = Filters.SelectedRow?.StagedIndex;
        var snapshot = project;
        if (previewScheduler is null)
        {
            ApplySnapshot(ComputeSnapshot(snapshot, enabled, built, selected, center));
        }
        else
        {
            previewScheduler.Schedule(
                () => ComputeSnapshot(snapshot, enabled, built, selected, center),
                ApplySnapshot);
        }
    }

    private StablePreviewSnapshot ComputeSnapshot(
        ProjectModel snapshot,
        StableEnvironment enabled,
        EnergyFilterBuildResult built,
        int? selectedFilterIndex,
        CellSiteId? center)
    {
        var staged = built.Staged;
        var enabledModel = snapshot.Model with { StableEnvironment = enabled };
        var shellModel = snapshot.Model with
        {
            StableEnvironment = enabled with { Filters = staged },
        };
        var cost = previewService.TryCreatePreview(enabledModel, 1, 1, 1, out var costDiagnostics);
        var pairs = previewService.TryCreatePairPreview(enabledModel, 1, 1, 1, out var pairDiagnostics);
        EnergyNeighbourShell? shell = null;
        ImmutableArray<Diagnostic> shellDiagnostics = [];
        if (center is { } centerId)
        {
            shell = geometryService.TryCreateShell(
                shellModel,
                centerId,
                out shellDiagnostics);
        }

        var diagnostics = new List<Diagnostic>();
        diagnostics.AddRange(costDiagnostics);
        diagnostics.AddRange(pairDiagnostics);
        diagnostics.AddRange(shellDiagnostics);

        Dictionary<Guid, CellSite> sites = snapshot.Structure.Sites.IsDefault
            ? new()
            : snapshot.Structure.Sites.ToDictionary(static site => site.Id.Value);
        var names = sites.ToDictionary(static pair => pair.Key, static pair => pair.Value.Name);
        return new StablePreviewSnapshot(
            cost,
            pairs,
            shell,
            diagnostics.Distinct().ToImmutableArray(),
            sites,
            names,
            built.Effective,
            built.EffectiveStagedIndices,
            selectedFilterIndex);
    }

    private void ApplySnapshot(StablePreviewSnapshot snapshot)
    {
        if (disposed)
        {
            return;
        }

        Summary.Update(snapshot.Cost, snapshot.Pairs, snapshot.Sites, snapshot.Diagnostics);
        Summary.SetParticleCount(project.Model.Particles.IsDefault ? 0 : project.Model.Particles.Length);
        CostPreview.Update(snapshot.Cost, snapshot.Pairs, snapshot.Diagnostics);
        var cutoff = NumericExpression.TryParse(CutoffText, out var parsed, out _) && parsed > 0d
            ? parsed
            : (project.Model.StableEnvironment ?? StableEnvironment.Default).Cutoff.Value;
        ShellSummary.Update(snapshot.Shell, cutoff, snapshot.SiteNames);
        ShellSummary.SelectFilter(snapshot.SelectedFilterIndex);
        RebuildEmbeddedPreview(
            snapshot.Shell,
            cutoff,
            snapshot.SiteNames,
            snapshot.EffectiveFilters,
            snapshot.EffectiveFilterStagedIndices,
            snapshot.SelectedFilterIndex);
    }

    private static ProjectEditResult NoOp(ProjectModel project) => new(project, null, []);
}

/// <summary>
/// The immutable preview result applied on the UI thread.
/// </summary>
internal sealed record StablePreviewSnapshot(
    EnergyCostPreview? Cost,
    ImmutableArray<PairInteractionPreview>? Pairs,
    EnergyNeighbourShell? Shell,
    ImmutableArray<Diagnostic> Diagnostics,
    IReadOnlyDictionary<Guid, CellSite> Sites,
    IReadOnlyDictionary<Guid, string> SiteNames,
    ImmutableArray<InteractionFilter> EffectiveFilters,
    ImmutableArray<int> EffectiveFilterStagedIndices,
    int? SelectedFilterIndex);
