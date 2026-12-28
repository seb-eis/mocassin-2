// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Rendering.Scenes;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Symmetry.Energy;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy.Clusters;

/// <summary>
/// The cluster detail: identity/name, centre, ordered offsets, resolved geometry, mini preview, and permutations.
/// </summary>
internal sealed partial class ClusterDetailViewModel : ModelDetailViewModel, IDisposable
{
    /// <inheritdoc />
    protected override string? ViewerDomain => ModelEditorDomains.Cluster;

    private readonly ProjectSession session;
    private readonly IEnergyPreviewService previewService;
    private readonly IEnergyGeometryPreviewService geometryService;
    private readonly EnergyGeometryValidator geometryValidator;
    private readonly PreviewScheduler? previewScheduler;
    private readonly Action<ClusterId>? onCommitted;
    private ProjectModel project;
    private Cluster draftCluster;
    private Cluster? loadedCluster;
    private bool isNew;
    private bool loading;
    private bool disposed;
    private string name = string.Empty;
    private ReferenceOption<CellSiteId>? centerSite;
    private ClusterOffsetRowViewModel? selectedOffsetRow;
    private long rawPermutationCount;
    private long uniquePermutationCount;
    private long estimatedBytes;
    private bool hasPermutationPreview;
    private string previewStatus = "Preview unavailable.";
    private string? permutationWarning;
    private string diagnosticsText = string.Empty;
    private bool hasDiagnostics;
    private string templateUsageText = "Not used by a parameterization template.";
    private bool hasTemplateUsage;

    /// <summary>
    /// Initializes a cluster detail.
    /// </summary>
    public ClusterDetailViewModel(
        Cluster cluster,
        bool isNew,
        ProjectSession session,
        IEnergyPreviewService previewService,
        IEnergyGeometryPreviewService geometryService,
        EnergyGeometryValidator geometryValidator,
        TimeProvider? timeProvider = null,
        IUiDispatcher? uiDispatcher = null,
        Action<ClusterId>? onCommitted = null,
        EnergyCompilePreviewViewModel? compilePreview = null,
        ViewerSceneService? viewerSceneService = null)
        : base(cluster.Id.Value)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.geometryService = geometryService ?? throw new ArgumentNullException(nameof(geometryService));
        this.geometryValidator = geometryValidator ?? throw new ArgumentNullException(nameof(geometryValidator));
        this.onCommitted = onCommitted;
        CompilePreview = compilePreview;
        previewScheduler = timeProvider is not null && uiDispatcher is not null
            ? new PreviewScheduler(timeProvider, uiDispatcher)
            : null;
        this.isNew = isNew;
        draftCluster = cluster ?? throw new ArgumentNullException(nameof(cluster));
        project = session.Project;
        EmbeddedViewer = new ViewerInstanceViewModel(
            viewerSceneService ?? new ViewerSceneService());
        EmbeddedViewer.ConfigureSelection(new ViewerSelectionAdapter(OnPreviewTagSelected));
        PreviewSummary = ClusterPreviewSummary.Empty;
        AddOffsetCommand = new RelayCommand(AddOffset, () => CanEditForm && OffsetRows.Count < EnergyLimits.ClusterOffsetsMax);
        RemoveOffsetCommand = new RelayCommand(RemoveOffset, () => CanEditForm && SelectedOffsetRow is not null);
        DuplicateOffsetCommand = new RelayCommand(DuplicateOffset, () => CanEditForm && SelectedOffsetRow is not null && OffsetRows.Count < EnergyLimits.ClusterOffsetsMax);
        MoveUpCommand = new RelayCommand(() => MoveOffset(-1), () => CanEditForm && SelectedOffsetRow is not null);
        MoveDownCommand = new RelayCommand(() => MoveOffset(1), () => CanEditForm && SelectedOffsetRow is not null);
        LoadFrom(cluster, isNew);
    }

    /// <summary>Gets or sets the cluster name.</summary>
    public string Name
    {
        get => name;
        set
        {
            if (SetProperty(ref name, value ?? string.Empty) && !loading)
            {
                HasUncommittedChanges = true;
                SchedulePreview();
            }
        }
    }

    /// <summary>Gets the reference-site options for the centre.</summary>
    public ObservableCollection<ReferenceOption<CellSiteId>> CenterSites { get; } = [];

    /// <summary>Gets or sets the centre site.</summary>
    public ReferenceOption<CellSiteId>? CenterSite
    {
        get => centerSite;
        set
        {
            if (SetProperty(ref centerSite, value) && !loading)
            {
                HasUncommittedChanges = true;
                SchedulePreview();
            }
        }
    }

    /// <summary>Gets the ordered offset rows.</summary>
    public ObservableCollection<ClusterOffsetRowViewModel> OffsetRows { get; } = [];

    /// <summary>Gets or sets the selected offset row.</summary>
    public ClusterOffsetRowViewModel? SelectedOffsetRow
    {
        get => selectedOffsetRow;
        set
        {
            if (SetProperty(ref selectedOffsetRow, value))
            {
                foreach (var row in OffsetRows)
                {
                    row.IsSelected = ReferenceEquals(row, value);
                }

                if (value is null)
                {
                    EmbeddedViewer.SetSelectedTag(new SceneTag("cluster", ObjectId, string.Empty, "centre"));
                }
                else
                {
                    EmbeddedViewer.SetSelectedTag(new SceneTag(
                        "cluster",
                        ObjectId,
                        string.Empty,
                        string.Create(CultureInfo.InvariantCulture, $"offset:{value.Index}")));
                }
            }
        }
    }

    /// <summary>Gets the reusable embedded preview instance.</summary>
    public ViewerInstanceViewModel EmbeddedViewer { get; }

    /// <summary>Gets the lightweight preview summary.</summary>
    public ClusterPreviewSummary PreviewSummary { get; private set; }

    /// <summary>Gets the accessible preview summary text.</summary>
    public string PreviewSummaryText => PreviewSummary.SummaryText;

    /// <summary>Gets the shared compiled-model panel, when the editor supplies it.</summary>
    public EnergyCompilePreviewViewModel? CompilePreview { get; }

    /// <summary>Gets the add-offset command.</summary>
    public IRelayCommand AddOffsetCommand { get; }

    /// <summary>Gets the remove-offset command.</summary>
    public IRelayCommand RemoveOffsetCommand { get; }

    /// <summary>Gets the duplicate-offset command.</summary>
    public IRelayCommand DuplicateOffsetCommand { get; }

    /// <summary>Gets the move-up command.</summary>
    public IRelayCommand MoveUpCommand { get; }

    /// <summary>Gets the move-down command.</summary>
    public IRelayCommand MoveDownCommand { get; }

    /// <summary>Gets the ordered shared list actions for the offsets list.</summary>
    public IReadOnlyList<EditableListAction> ListActions =>
    [
        new("add", "Add", AddOffsetCommand, false, "Add a cluster offset."),
        new("remove", "Remove", RemoveOffsetCommand, true, "Remove the selected cluster offset."),
        new("duplicate", "Duplicate", DuplicateOffsetCommand, true, "Duplicate the selected cluster offset."),
        new("moveUp", "Move up", MoveUpCommand, true, "Move the selected cluster offset up."),
        new("moveDown", "Move down", MoveDownCommand, true, "Move the selected cluster offset down."),
    ];

    /// <summary>Gets a value indicating whether this is the uncommitted add form.</summary>
    public bool IsNew => isNew;

    /// <inheritdoc />
    public override bool IsNewDetail => IsNew;

    /// <summary>Gets a value indicating whether the form can edit.</summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <summary>Gets the raw permutation count.</summary>
    public long RawPermutationCount
    {
        get => rawPermutationCount;
        private set => SetProperty(ref rawPermutationCount, value);
    }

    /// <summary>Gets the unique permutation count.</summary>
    public long UniquePermutationCount
    {
        get => uniquePermutationCount;
        private set => SetProperty(ref uniquePermutationCount, value);
    }

    /// <summary>Gets the estimated table bytes.</summary>
    public long EstimatedBytes
    {
        get => estimatedBytes;
        private set
        {
            if (SetProperty(ref estimatedBytes, value))
            {
                OnPropertyChanged(nameof(EstimatedBytesText));
            }
        }
    }

    /// <summary>Gets the formatted table size.</summary>
    public string EstimatedBytesText =>
        EstimatedBytes == 0 ? "—" : string.Create(CultureInfo.InvariantCulture, $"{EstimatedBytes:N0} B");

    /// <summary>Gets a value indicating whether the permutation counts are available.</summary>
    public bool HasPermutationPreview
    {
        get => hasPermutationPreview;
        private set => SetProperty(ref hasPermutationPreview, value);
    }

    /// <summary>Gets the preview status.</summary>
    public string PreviewStatus
    {
        get => previewStatus;
        private set => SetProperty(ref previewStatus, value);
    }

    /// <summary>Gets the permutation warning/suggestion.</summary>
    public string? PermutationWarning
    {
        get => permutationWarning;
        private set
        {
            if (SetProperty(ref permutationWarning, value))
            {
                OnPropertyChanged(nameof(HasPermutationWarning));
            }
        }
    }

    /// <summary>Gets a value indicating whether a permutation warning is present.</summary>
    public bool HasPermutationWarning => !string.IsNullOrWhiteSpace(PermutationWarning);

    /// <summary>Gets the geometry/preview diagnostics.</summary>
    public string DiagnosticsText
    {
        get => diagnosticsText;
        private set => SetProperty(ref diagnosticsText, value);
    }

    /// <summary>Gets a value indicating whether diagnostics are present.</summary>
    public bool HasDiagnostics => hasDiagnostics;

    /// <summary>Gets the template usage text.</summary>
    public string TemplateUsageText
    {
        get => templateUsageText;
        private set => SetProperty(ref templateUsageText, value);
    }

    /// <summary>Gets a value indicating whether a template uses this cluster.</summary>
    public bool HasTemplateUsage
    {
        get => hasTemplateUsage;
        private set => SetProperty(ref hasTemplateUsage, value);
    }

    /// <inheritdoc />
    public override bool CanApply =>
        base.CanApply && CanEditForm && IsFormValid;

    /// <summary>
    /// Determines whether the draft passes the local and shared gates.
    /// </summary>
    public bool IsFormValid
    {
        get
        {
            if (centerSite is null || !TryBuildOffsets(out var offsets))
            {
                return false;
            }

            if (offsets.Length < EnergyLimits.ClusterOffsetsMin
                || offsets.Length > EnergyLimits.ClusterOffsetsMax)
            {
                return false;
            }

            if (OffsetRows.Any(static row => row.HasError))
            {
                return false;
            }

            if (!TryGetCenterSite(out var center))
            {
                return false;
            }

            if (center.Stability == SiteStability.Unstable && FindEnvironment(project, center.Id) is null)
            {
                return false;
            }

            var clusterIndex = 0;
            foreach (var cluster in project.Model.Clusters.IsDefault ? [] : project.Model.Clusters)
            {
                if (cluster.CenterSiteId == center.Id && cluster.Id.Value != ObjectId)
                {
                    clusterIndex++;
                }
            }

            if (clusterIndex >= EnergyLimits.ClustersPerPositionHard)
            {
                return false;
            }

            var candidate = BuildCandidateProject(project, offsets, center.Id);
            return !geometryValidator.Validate(candidate.Model)
                .Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }
    }

    /// <summary>
    /// Recomputes the preview synchronously; used by tests and the visual harness.
    /// </summary>
    public void RefreshPreviewNow()
    {
        previewScheduler?.CancelPending();
        if (!TryGetCenterSite(out var center) || !TryBuildOffsets(out var offsets))
        {
            ResetPreview("Preview unavailable: the centre or offset fields are incomplete.");
            return;
        }

        var candidateProject = BuildCandidateProject(project, offsets, center.Id);
        var preview = geometryService.TryPreviewOffsets(
            candidateProject.Model,
            center.Id,
            offsets,
            out var geometryDiagnostics);
        UpdateRows(preview, center);
        RebuildEmbeddedPreview(candidateProject, preview);

        var diagnostics = geometryDiagnostics;
        var cost = previewService.TryCreatePreview(candidateProject.Model, 1, 1, 1, out var costDiagnostics);
        var clusterCost = cost?.ClusterCosts.IsDefault == false
            ? cost.ClusterCosts.FirstOrDefault(item => item.ClusterId.Value == ObjectId)
            : null;
        HasPermutationPreview = clusterCost is not null;
        RawPermutationCount = clusterCost?.RawPermutationCount ?? 0;
        UniquePermutationCount = clusterCost?.UniquePermutationCount ?? 0;
        EstimatedBytes = clusterCost?.EstimatedBytes ?? 0;
        var allDiagnostics = diagnostics
            .Concat(costDiagnostics)
            .Distinct()
            .ToImmutableArray();
        DiagnosticsText = allDiagnostics.IsDefaultOrEmpty
            ? string.Empty
            : string.Join(
                "\n",
                allDiagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
        hasDiagnostics = !allDiagnostics.IsDefaultOrEmpty;
        OnPropertyChanged(nameof(HasDiagnostics));
        PreviewStatus = cost is null
            ? "Preview unavailable."
            : "Permutation preview ready.";
        PermutationWarning = clusterCost is null
            ? null
            : clusterCost.RawPermutationCount > EnergyLimits.ClusterPermutationsWarning
                ? "Too large; reduce offsets, shrink the occupation sets, or shorten the environment."
                : null;
        RefreshTemplateUsage();
        OnPropertyChanged(nameof(CanApply));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot)
    {
        if (!TryGetCenterSite(out var center) || !TryBuildOffsets(out var offsets))
        {
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        var candidateProject = BuildCandidateProject(projectSnapshot, offsets, center.Id);
        var diagnostics = geometryValidator.Validate(candidateProject.Model);
        if (diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ProjectEditResult(projectSnapshot, null, diagnostics);
        }

        var cluster = new Cluster(
            ClusterId.Create(ObjectId),
            Name,
            center.Id,
            offsets);
        return isNew
            ? editor.AddCluster(projectSnapshot, cluster)
            : editor.UpdateCluster(projectSnapshot, cluster);
    }

    /// <inheritdoc />
    protected override void OnCommitted(EditApplyResult result)
    {
        if (result.Outcome != EditApplyOutcome.Applied || result.Edit?.Change is null)
        {
            return;
        }

        isNew = false;
        var current = session.Project.Model.Clusters.IsDefault
            ? null
            : session.Project.Model.Clusters.FirstOrDefault(candidate => candidate.Id.Value == ObjectId);
        if (current is not null)
        {
            loadedCluster = current;
            draftCluster = current;
        }

        onCommitted?.Invoke(ClusterId.Create(ObjectId));
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        if (isNew)
        {
            LoadFrom(draftCluster, isNew: true);
        }
        else
        {
            var current = session.Project.Model.Clusters.IsDefault
                ? null
                : session.Project.Model.Clusters.FirstOrDefault(candidate => candidate.Id.Value == ObjectId);
            if (current is null)
            {
                MarkRemoved();
                return;
            }

            LoadFrom(current, isNew: false);
        }
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot)
    {
        project = projectSnapshot;
        RebuildCenterOptions();
        if (isNew)
        {
            RefreshTemplateUsage();
            return;
        }

        if (!HasUncommittedChanges)
        {
            var current = projectSnapshot.Model.Clusters.IsDefault
                ? null
                : projectSnapshot.Model.Clusters.FirstOrDefault(candidate => candidate.Id.Value == ObjectId);
            if (current is null)
            {
                MarkRemoved();
                return;
            }

            loadedCluster = current;
            draftCluster = current;
            LoadFrom(current, isNew: false);
        }
        else
        {
            SchedulePreview();
        }

        RefreshTemplateUsage();
    }

    /// <inheritdoc />
    protected override void OnAttached()
    {
        RebuildCenterOptions();
        RefreshPreviewNow();
    }

    private void LoadFrom(Cluster cluster, bool isNew)
    {
        loading = true;
        try
        {
            this.isNew = isNew;
            loadedCluster = isNew ? null : cluster;
            draftCluster = cluster;
            name = cluster.Name;
            OffsetRows.Clear();
            for (var index = 0; index < cluster.OffsetVectors.Length; index++)
            {
                AddRow(index, cluster.OffsetVectors[index]);
            }

            SelectedOffsetRow = OffsetRows.FirstOrDefault();
            RebuildCenterOptions();
            CenterSite = CenterSites.FirstOrDefault(option => option.Value == cluster.CenterSiteId);
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(IsNew));
            OnPropertyChanged(nameof(CenterSite));
            OnPropertyChanged(nameof(SelectedOffsetRow));
            OnPropertyChanged(nameof(CanApply));
            HasUncommittedChanges = isNew;
        }
        finally
        {
            loading = false;
        }

        RefreshPreviewNow();
        RefreshTemplateUsage();
    }

    private void RebuildCenterOptions()
    {
        var selected = CenterSite?.Value;
        CenterSites.Clear();
        var sites = project.Structure.Sites.IsDefault ? [] : project.Structure.Sites;
        foreach (var site in sites)
        {
            CenterSites.Add(new ReferenceOption<CellSiteId>(
                site.Id,
                site.Stability == SiteStability.Stable
                    ? site.Name
                    : $"{site.Name} (unstable)"));
        }

        CenterSite = selected is { } id
            ? CenterSites.FirstOrDefault(option => option.Value == id)
            : CenterSites.FirstOrDefault();
    }

    private void AddRow(int index, Fractional3 offset)
    {
        OffsetRows.Add(new ClusterOffsetRowViewModel(index, offset, OnOffsetChanged));
    }

    private void OnOffsetChanged()
    {
        if (loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        SchedulePreview();
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private void AddOffset()
    {
        if (!CanEditForm || OffsetRows.Count >= EnergyLimits.ClusterOffsetsMax)
        {
            return;
        }

        AddRow(OffsetRows.Count, default);
        SelectedOffsetRow = OffsetRows[^1];
        HasUncommittedChanges = true;
        SchedulePreview();
    }

    private void DuplicateOffset()
    {
        if (!CanEditForm || SelectedOffsetRow is not { } selected || OffsetRows.Count >= EnergyLimits.ClusterOffsetsMax)
        {
            return;
        }

        if (!selected.TryGetOffset(out var offset, out _))
        {
            return;
        }

        var index = OffsetRows.IndexOf(selected) + 1;
        AddRow(index, offset);
        OffsetRows.Move(OffsetRows.Count - 1, index);
        SelectedOffsetRow = OffsetRows[index];
        HasUncommittedChanges = true;
        SchedulePreview();
    }

    private void RemoveOffset()
    {
        if (!CanEditForm || SelectedOffsetRow is not { } selected)
        {
            return;
        }

        var index = OffsetRows.IndexOf(selected);
        OffsetRows.Remove(selected);
        for (var i = 0; i < OffsetRows.Count; i++)
        {
            OffsetRows[i].Index = i;
        }

        SelectedOffsetRow = OffsetRows.ElementAtOrDefault(Math.Min(index, OffsetRows.Count - 1));
        HasUncommittedChanges = true;
        SchedulePreview();
    }

    private void MoveOffset(int delta)
    {
        if (!CanEditForm || SelectedOffsetRow is not { } selected)
        {
            return;
        }

        var index = OffsetRows.IndexOf(selected);
        var target = index + delta;
        if (target < 0 || target >= OffsetRows.Count)
        {
            return;
        }

        OffsetRows.Move(index, target);
        for (var i = 0; i < OffsetRows.Count; i++)
        {
            OffsetRows[i].Index = i;
        }

        SelectedOffsetRow = selected;
        HasUncommittedChanges = true;
        SchedulePreview();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        previewScheduler?.Dispose();
        EmbeddedViewer.Dispose();
    }
}

/// <summary>
/// The immutable cluster preview result applied on the UI thread.
/// </summary>
internal sealed record ClusterPreviewSnapshot(
    ClusterGeometryPreview? Preview,
    CellSite Center,
    ImmutableArray<Diagnostic> GeometryDiagnostics,
    EnergyCostPreview? Cost,
    ImmutableArray<Diagnostic> CostDiagnostics);
