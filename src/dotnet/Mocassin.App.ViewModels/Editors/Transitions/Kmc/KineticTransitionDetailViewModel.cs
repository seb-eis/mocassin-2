// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.App.ViewModels.Editors.Transitions.Preview;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// The KMC-transition detail: name, kinetic-compatible chain, optional same-kind reverse link, the ordered
/// expression/site path editor, resolved stability coding, advisory preview counts, and the synchronous
/// path-validation gate.
/// </summary>
internal sealed partial class KineticTransitionDetailViewModel : ModelDetailViewModel, IDisposable
{
    private ProjectModel project;
    private readonly ITransitionPreviewService previewService;
    private readonly TransitionPathValidator pathValidator;
    private readonly PreviewScheduler? previewScheduler;
    private TransitionPreview? currentPreview;
    private string name;
    private bool loading;
    private string? nameError;
    private string? chainError;
    private string? reverseError;
    private string? reverseWarning;
    private string? pointError;
    private string? pathError;
    private string? previewStatus;
    private bool hasPathError;
    private bool hasIncompleteForm;
    private KineticPathPointViewModel? selectedPoint;
    private KineticSiteChoiceViewModel? selectedSourceSite;
    private string selectedPlane = "a–b";
    private ImmutableArray<ResolvedPathPosition> resolvedPositions = [];
    private int expandedPathCount;
    private int expectedRuleCount;
    private string stabilitySummary = "—";
    private ImmutableArray<Diagnostic> validationDiagnostics = [];

    /// <summary>
    /// Initializes a KMC-transition detail.
    /// </summary>
    /// <param name="transition">The transition loaded into the form.</param>
    /// <param name="project">The current project snapshot.</param>
    /// <param name="previewService">The shared transition preview service.</param>
    /// <param name="pathValidator">The symmetry path validator.</param>
    /// <param name="previewScheduler">The optional debounced preview scheduler.</param>
    /// <param name="compileController">The optional per-document compiler-preview controller.</param>
    public KineticTransitionDetailViewModel(
        KineticTransition transition,
        ProjectModel project,
        ITransitionPreviewService previewService,
        TransitionPathValidator pathValidator,
        PreviewScheduler? previewScheduler = null,
        TransitionCompilePreviewController? compileController = null)
        : base(transition.Id.Value)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.pathValidator = pathValidator ?? throw new ArgumentNullException(nameof(pathValidator));
        this.previewScheduler = previewScheduler;
        Summary = new TransitionSummaryViewModel();
        CompilePreview = compileController is null
            ? null
            : new TransitionCompilePreviewPanelViewModel(compileController);
        name = transition.Name;
        ChainPicker = new ReferencePickerViewModel<TransitionChainId>("Select a transition chain");
        ReversePicker = new ReferencePickerViewModel<KineticTransitionId>("No reverse transition");
        SourceSitePicker = new ReferencePickerViewModel<CellSiteId>("Select a reference site");
        ChainPicker.PropertyChanged += OnPickerChanged;
        ReversePicker.PropertyChanged += OnPickerChanged;
        SourceSitePicker.PropertyChanged += OnSourceSitePickerChanged;
        AddPointCommand = new RelayCommand(AddPoint, () => CanEditForm);
        RemovePointCommand = new RelayCommand(RemovePoint, () => CanEditForm && SelectedPoint is not null);
        InsertPointCommand = new RelayCommand(InsertPoint, () => CanEditForm && SelectedPoint is not null);
        DeriveFromChainCommand = new RelayCommand(DeriveFromChain, () => CanEditForm && CurrentChain is not null);
        AddSourceSiteCommand = new RelayCommand(
            AddSourceSite,
            () => CanEditForm && SourceSitePicker.Selected is not null);
        RemoveSourceSiteCommand = new RelayCommand(
            RemoveSourceSite,
            () => CanEditForm && SelectedSourceSite is not null);
        ClearSourceSitesCommand = new RelayCommand(
            ClearSourceSites,
            () => CanEditForm && SourceSites.Count > 0);
        AutoFillFromSitesCommand = new RelayCommand(
            AutoFillFromSites,
            () => CanEditForm && SourceSites.Count > 0);
        ClearReverseCommand = new RelayCommand(ClearReverse, () => CanEditForm && ReversePicker.Selected is not null);
        RefreshPreviewCommand = new RelayCommand(RefreshPreviewNow, () => CanEditForm);
        LoadFrom(transition);
    }

    /// <summary>Gets the chain picker.</summary>
    public ReferencePickerViewModel<TransitionChainId> ChainPicker { get; }

    /// <summary>Gets the same-kind reverse-transition picker.</summary>
    public ReferencePickerViewModel<KineticTransitionId> ReversePicker { get; }

    /// <summary>Gets the reference-site picker used to build the auto-fill order.</summary>
    public ReferencePickerViewModel<CellSiteId> SourceSitePicker { get; }

    /// <summary>Gets or sets the transition name.</summary>
    public string Name
    {
        get => name;
        set
        {
            if (SetProperty(ref name, value ?? string.Empty) && !loading)
            {
                HasUncommittedChanges = true;
                RefreshValidation();
                SchedulePreview();
            }
        }
    }

    /// <summary>Gets the shared transition summary.</summary>
    public TransitionSummaryViewModel Summary { get; }

    /// <summary>Gets the compiler preview panel, or null in lightweight tests.</summary>
    public TransitionCompilePreviewPanelViewModel? CompilePreview { get; }

    /// <summary>Gets the ordered path points.</summary>
    public ObservableCollection<KineticPathPointViewModel> Points { get; } = [];

    /// <summary>Gets or sets the selected path point.</summary>
    public KineticPathPointViewModel? SelectedPoint
    {
        get => selectedPoint;
        set
        {
            if (SetProperty(ref selectedPoint, value))
            {
                foreach (var point in Points)
                {
                    point.IsSelected = ReferenceEquals(point, value);
                }

                OnCanApplyChanged();
            }
        }
    }

    /// <summary>Gets the ordered reference sites used by auto-fill.</summary>
    public ObservableCollection<KineticSiteChoiceViewModel> SourceSites { get; } = [];

    /// <summary>Gets or sets the selected auto-fill source site.</summary>
    public KineticSiteChoiceViewModel? SelectedSourceSite
    {
        get => selectedSourceSite;
        set
        {
            if (SetProperty(ref selectedSourceSite, value))
            {
                RemoveSourceSiteCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the plane choices.</summary>
    public IReadOnlyList<string> PlaneChoices { get; } = ["a–b", "a–c", "b–c"];

    /// <summary>Gets or sets the selected projection plane.</summary>
    public string SelectedPlane
    {
        get => selectedPlane;
        set
        {
            if (SetProperty(ref selectedPlane, value ?? "a–b"))
            {
                RebuildProjection();
            }
        }
    }

    /// <summary>Gets the projected points.</summary>
    public ObservableCollection<KineticPathProjectionPointViewModel> ProjectionPoints { get; } = [];

    /// <summary>Gets a value indicating whether the 2D preview has points.</summary>
    public bool HasProjection => ProjectionPoints.Count > 0;

    /// <summary>Gets the current chain, or null.</summary>
    public TransitionChain? CurrentChain =>
        ChainPicker.Selected?.Value is { } id ? project.Find(id) : null;

    /// <summary>Gets the name error.</summary>
    public string? NameError
    {
        get => nameError;
        private set
        {
            if (SetProperty(ref nameError, value))
            {
                OnPropertyChanged(nameof(HasNameError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the name has an error.</summary>
    public bool HasNameError => !string.IsNullOrWhiteSpace(NameError);

    /// <summary>Gets the chain error (<c>TRN023</c>).</summary>
    public string? ChainError
    {
        get => chainError;
        private set
        {
            if (SetProperty(ref chainError, value))
            {
                OnPropertyChanged(nameof(HasChainError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the chain has an error.</summary>
    public bool HasChainError => !string.IsNullOrWhiteSpace(ChainError);

    /// <summary>Gets the reverse error (<c>TRN027</c>).</summary>
    public string? ReverseError
    {
        get => reverseError;
        private set
        {
            if (SetProperty(ref reverseError, value))
            {
                OnPropertyChanged(nameof(HasReverseError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the reverse link has an error.</summary>
    public bool HasReverseError => !string.IsNullOrWhiteSpace(ReverseError);

    /// <summary>Gets the reverse warning (<c>TRN018</c>).</summary>
    public string? ReverseWarning
    {
        get => reverseWarning;
        private set
        {
            if (SetProperty(ref reverseWarning, value))
            {
                OnPropertyChanged(nameof(HasReverseWarning));
            }
        }
    }

    /// <summary>Gets a value indicating whether the reverse warning is present.</summary>
    public bool HasReverseWarning => !string.IsNullOrWhiteSpace(ReverseWarning);

    /// <summary>Gets the exact point-field error.</summary>
    public string? PointError
    {
        get => pointError;
        private set
        {
            if (SetProperty(ref pointError, value))
            {
                OnPropertyChanged(nameof(HasPointError));
            }
        }
    }

    /// <summary>Gets a value indicating whether a point field has an error.</summary>
    public bool HasPointError => !string.IsNullOrWhiteSpace(PointError);

    /// <summary>Gets the path-section error.</summary>
    public string? PathError
    {
        get => pathError;
        private set
        {
            if (SetProperty(ref pathError, value))
            {
                OnPropertyChanged(nameof(HasPathError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the path section has an error.</summary>
    public bool HasPathError => hasPathError;

    /// <summary>Gets the advisory preview status.</summary>
    public string? PreviewStatus
    {
        get => previewStatus;
        private set
        {
            if (SetProperty(ref previewStatus, value))
            {
                OnPropertyChanged(nameof(HasPreviewStatus));
            }
        }
    }

    /// <summary>Gets a value indicating whether a preview status is present.</summary>
    public bool HasPreviewStatus => !string.IsNullOrWhiteSpace(PreviewStatus);

    /// <summary>Gets the authored path length.</summary>
    public int PathLength => Points.Count;

    /// <summary>Gets the advisory expanded path count.</summary>
    public int ExpandedPathCount
    {
        get => expandedPathCount;
        private set
        {
            if (SetProperty(ref expandedPathCount, value))
            {
                OnPropertyChanged(nameof(ExpandedPathCountText));
            }
        }
    }

    /// <summary>Gets the advisory expected rule count.</summary>
    public int ExpectedRuleCount
    {
        get => expectedRuleCount;
        private set
        {
            if (SetProperty(ref expectedRuleCount, value))
            {
                OnPropertyChanged(nameof(ExpectedRuleCountText));
            }
        }
    }

    /// <summary>Gets the expanded-count text.</summary>
    public string ExpandedPathCountText =>
        ExpandedPathCount == 0 ? "—" : ExpandedPathCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>Gets the expected-rule-count text.</summary>
    public string ExpectedRuleCountText =>
        ExpectedRuleCount == 0 ? "—" : ExpectedRuleCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>Gets the stability sequence summary.</summary>
    public string StabilitySummary
    {
        get => stabilitySummary;
        private set => SetProperty(ref stabilitySummary, value);
    }

    /// <summary>Gets the current validation diagnostics.</summary>
    public IReadOnlyList<Diagnostic> ValidationDiagnostics => validationDiagnostics;

    /// <summary>Gets the add-point command.</summary>
    public IRelayCommand AddPointCommand { get; }

    /// <summary>Gets the remove-point command.</summary>
    public IRelayCommand RemovePointCommand { get; }

    /// <summary>Gets the insert-point command.</summary>
    public IRelayCommand InsertPointCommand { get; }

    /// <summary>Gets the derive-from-chain command.</summary>
    public IRelayCommand DeriveFromChainCommand { get; }

    /// <summary>Gets the add-source-site command.</summary>
    public IRelayCommand AddSourceSiteCommand { get; }

    /// <summary>Gets the remove-source-site command.</summary>
    public IRelayCommand RemoveSourceSiteCommand { get; }

    /// <summary>Gets the clear-source-sites command.</summary>
    public IRelayCommand ClearSourceSitesCommand { get; }

    /// <summary>Gets the auto-fill command.</summary>
    public IRelayCommand AutoFillFromSitesCommand { get; }

    /// <summary>Gets the clear-reverse command.</summary>
    public IRelayCommand ClearReverseCommand { get; }

    /// <summary>Gets the immediate-preview command.</summary>
    public IRelayCommand RefreshPreviewCommand { get; }

    /// <summary>Gets the ordered shared list actions for the reference-path list.</summary>
    public IReadOnlyList<EditableListAction> ListActions =>
    [
        new("add", "Add", AddPointCommand, false, "Add a path point at the end."),
        new("insert", "Insert", InsertPointCommand, true, "Insert a path point before the selected point."),
        new("remove", "Remove", RemovePointCommand, true, "Remove the selected path point."),
        new("derive", "Derive", DeriveFromChainCommand, false, "Derive the path length from the transition chain."),
        new("refresh", "Refresh", RefreshPreviewCommand, false, "Refresh the path preview."),
    ];

    /// <summary>Gets a value indicating whether the form is editable.</summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <inheritdoc />
    public override bool CanApply =>
        base.CanApply
        && CanEditForm
        && !HasNameError
        && !HasChainError
        && !HasReverseError
        && !HasPointError
        && !HasPathError;

    /// <inheritdoc />
    protected override string Description => "Update kinetic transition";

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot)
    {
        if (!TryBuildTransition(out var transition))
        {
            return NoOp(projectSnapshot);
        }

        var candidate = BuildCandidateProject(projectSnapshot, transition);
        var pathDiagnostics = pathValidator.Validate(candidate.Model);
        if (pathDiagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ProjectEditResult(projectSnapshot, null, pathDiagnostics);
        }

        return editor.UpdateKineticTransition(projectSnapshot, transition);
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        var snapshot = Coordinator?.Document.Project ?? project;
        var current = snapshot.Find(KineticTransitionId.Create(ObjectId));
        if (current is null)
        {
            MarkRemoved();
            return;
        }

        project = snapshot;
        LoadFrom(current);
    }

    /// <inheritdoc />
    protected override void OnAttached()
    {
        OnPropertyChanged(nameof(CanEditForm));
        NotifyCanApplyChanged();
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot)
    {
        project = projectSnapshot;
        if (!HasUncommittedChanges)
        {
            var current = projectSnapshot.Find(KineticTransitionId.Create(ObjectId));
            if (current is null)
            {
                MarkRemoved();
                return;
            }

            LoadFrom(current);
            return;
        }

        RefreshPickers();
        RefreshValidation();
        SchedulePreview();
        UpdateCompilePreview();
    }

    /// <inheritdoc />
    public void Dispose() => CompilePreview?.Dispose();

    private void UpdateCompilePreview() =>
        CompilePreview?.Update(project, TransitionRef.From(KineticTransitionId.Create(ObjectId)));

    /// <inheritdoc />
    protected override void OnCanApplyChanged()
    {
        AddPointCommand.NotifyCanExecuteChanged();
        RemovePointCommand.NotifyCanExecuteChanged();
        InsertPointCommand.NotifyCanExecuteChanged();
        DeriveFromChainCommand.NotifyCanExecuteChanged();
        AddSourceSiteCommand.NotifyCanExecuteChanged();
        RemoveSourceSiteCommand.NotifyCanExecuteChanged();
        ClearSourceSitesCommand.NotifyCanExecuteChanged();
        AutoFillFromSitesCommand.NotifyCanExecuteChanged();
        ClearReverseCommand.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
    }

    private void LoadFrom(KineticTransition transition)
    {
        loading = true;
        try
        {
            name = transition.Name;
            Points.Clear();
            var sites = ReferenceSites();
            var path = transition.ReferencePath.IsDefault ? [] : transition.ReferencePath;
            for (var index = 0; index < path.Length; index++)
            {
                Points.Add(new KineticPathPointViewModel(index, path[index], sites, OnPointChanged));
            }

            SelectedPoint = Points.FirstOrDefault();
            RefreshPickers();
            SetPicker(ChainPicker, transition.ChainId);
            SetPicker(ReversePicker, transition.ReverseTransitionId);
            if (transition.ReverseTransitionId is { } reverseId && ReversePicker.Selected is null)
            {
                var options = ReversePicker.FilteredOptions.ToList();
                options.Add(new ReferenceOption<KineticTransitionId>(
                    reverseId,
                    reverseId.Value == ObjectId
                        ? "Self (TRN027)"
                        : $"{reverseId.Value:D} (invalid)"));
                ReversePicker.SetOptions(options);
                SetPicker(ReversePicker, reverseId);
            }

            OnPropertyChanged(nameof(Name));
            HasUncommittedChanges = false;
        }
        finally
        {
            loading = false;
        }

        RefreshValidation();
        RefreshPreviewNow();
        UpdateCompilePreview();
    }

    private void OnPickerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ReferencePickerViewModel<TransitionChainId>.Selected) || loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        RefreshValidation();
        SchedulePreview();
    }

    private void OnSourceSitePickerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ReferencePickerViewModel<CellSiteId>.Selected))
        {
            AddSourceSiteCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnPointChanged()
    {
        if (loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        RefreshValidation();
        SchedulePreview();
    }

    private void ClearReverse()
    {
        if (!CanEditForm)
        {
            return;
        }

        ReversePicker.Selected = null;
        HasUncommittedChanges = true;
        RefreshValidation();
    }

    private ImmutableArray<CellSite> ReferenceSites() =>
        project.Structure.Sites.IsDefault ? [] : project.Structure.Sites;

    private static void SetPicker<TReference>(
        ReferencePickerViewModel<TReference> picker,
        TReference? value)
        where TReference : struct
    {
        picker.Selected = value is { } selected
            ? picker.FilteredOptions.FirstOrDefault(option => EqualityComparer<TReference>.Default.Equals(
                option.Value,
                selected))
            : null;
    }

    private static ProjectEditResult NoOp(ProjectModel project) => new(project, null, []);
}
