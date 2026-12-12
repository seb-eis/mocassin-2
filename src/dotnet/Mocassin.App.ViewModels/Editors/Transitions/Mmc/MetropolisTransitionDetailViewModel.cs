// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.App.ViewModels.Editors.Transitions.Preview;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Mmc;

/// <summary>
/// The MMC-transition detail: Metropolis-compatible chain, stable site A/B reference pickers, optional same-kind
/// reverse link, same-site explanation, exchange-matrix preview, and the synchronous path gate.
/// </summary>
internal sealed partial class MetropolisTransitionDetailViewModel : ModelDetailViewModel, IDisposable
{
    private ProjectModel project;
    private readonly ITransitionPreviewService previewService;
    private readonly TransitionPathValidator pathValidator;
    private string name;
    private bool loading;
    private string? nameError;
    private string? chainError;
    private string? siteAError;
    private string? siteBError;
    private string? reverseError;
    private string? reverseWarning;
    private string? definitionError;
    private string matrixExplanation = string.Empty;
    private ImmutableArray<Diagnostic> validationDiagnostics = [];
    private TransitionPreview? currentPreview;
    private bool hasIncompleteForm;

    /// <summary>
    /// Initializes an MMC-transition detail.
    /// </summary>
    /// <param name="transition">The transition loaded into the form.</param>
    /// <param name="project">The current project snapshot.</param>
    /// <param name="previewService">The shared transition preview service.</param>
    /// <param name="pathValidator">The symmetry path validator.</param>
    /// <param name="compileController">The optional per-document compiler-preview controller.</param>
    public MetropolisTransitionDetailViewModel(
        MetropolisTransition transition,
        ProjectModel project,
        ITransitionPreviewService previewService,
        TransitionPathValidator pathValidator,
        TransitionCompilePreviewController? compileController = null)
        : base(transition.Id.Value)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.pathValidator = pathValidator ?? throw new ArgumentNullException(nameof(pathValidator));
        Summary = new TransitionSummaryViewModel();
        CompilePreview = compileController is null
            ? null
            : new TransitionCompilePreviewPanelViewModel(compileController);
        name = transition.Name;
        ChainPicker = new ReferencePickerViewModel<TransitionChainId>("Select a transition chain");
        SiteAPicker = new ReferencePickerViewModel<CellSiteId>("Select stable site A");
        SiteBPicker = new ReferencePickerViewModel<CellSiteId>("Select stable site B");
        ReversePicker = new ReferencePickerViewModel<MetropolisTransitionId>("No reverse transition");
        ChainPicker.PropertyChanged += OnPickerChanged;
        SiteAPicker.PropertyChanged += OnPickerChanged;
        SiteBPicker.PropertyChanged += OnPickerChanged;
        ReversePicker.PropertyChanged += OnPickerChanged;
        ClearReverseCommand = new RelayCommand(ClearReverse, () => CanEditForm && ReversePicker.Selected is not null);
        LoadFrom(transition);
    }

    /// <summary>Gets the chain picker.</summary>
    public ReferencePickerViewModel<TransitionChainId> ChainPicker { get; }

    /// <summary>Gets the stable site A picker.</summary>
    public ReferencePickerViewModel<CellSiteId> SiteAPicker { get; }

    /// <summary>Gets the stable site B picker.</summary>
    public ReferencePickerViewModel<CellSiteId> SiteBPicker { get; }

    /// <summary>Gets the same-kind reverse picker.</summary>
    public ReferencePickerViewModel<MetropolisTransitionId> ReversePicker { get; }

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
                RefreshPreview();
            }
        }
    }

    /// <summary>Gets the shared transition summary.</summary>
    public TransitionSummaryViewModel Summary { get; }

    /// <summary>Gets the compiler preview panel, or null in lightweight tests.</summary>
    public TransitionCompilePreviewPanelViewModel? CompilePreview { get; }

    /// <summary>Gets the exchange matrices.</summary>
    public ObservableCollection<MatrixViewModel> Matrices { get; } = [];

    /// <summary>Gets a value indicating whether matrices are present.</summary>
    public bool HasMatrices => Matrices.Count > 0;

    /// <summary>Gets the matrix/preview explanation.</summary>
    public string MatrixExplanation
    {
        get => matrixExplanation;
        private set => SetProperty(ref matrixExplanation, value);
    }

    /// <summary>Gets a value indicating whether A and B are the same site.</summary>
    public bool IsSameSite =>
        SiteAPicker.Selected?.Value is { } a && SiteBPicker.Selected?.Value is { } b && a == b;

    /// <summary>Gets the same-site explanation; the case is legal and is never warned.</summary>
    public string? SameSiteExplanation => IsSameSite
        ? "Same-site exchange: legal intra-sublattice exchange; no warning is raised."
        : null;

    /// <summary>Gets a value indicating whether the same-site explanation is present.</summary>
    public bool HasSameSiteExplanation => !string.IsNullOrWhiteSpace(SameSiteExplanation);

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

    /// <summary>Gets the chain error (<c>TRN015</c> or <c>TRN012</c>).</summary>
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

    /// <summary>Gets the site A error (<c>TRN016</c>).</summary>
    public string? SiteAError
    {
        get => siteAError;
        private set
        {
            if (SetProperty(ref siteAError, value))
            {
                OnPropertyChanged(nameof(HasSiteAError));
            }
        }
    }

    /// <summary>Gets a value indicating whether site A has an error.</summary>
    public bool HasSiteAError => !string.IsNullOrWhiteSpace(SiteAError);

    /// <summary>Gets the site B error (<c>TRN016</c>).</summary>
    public string? SiteBError
    {
        get => siteBError;
        private set
        {
            if (SetProperty(ref siteBError, value))
            {
                OnPropertyChanged(nameof(HasSiteBError));
            }
        }
    }

    /// <summary>Gets a value indicating whether site B has an error.</summary>
    public bool HasSiteBError => !string.IsNullOrWhiteSpace(SiteBError);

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

    /// <summary>Gets a definition-level error not owned by another field.</summary>
    public string? DefinitionError
    {
        get => definitionError;
        private set
        {
            if (SetProperty(ref definitionError, value))
            {
                OnPropertyChanged(nameof(HasDefinitionError));
            }
        }
    }

    /// <summary>Gets a value indicating whether a definition-level error is present.</summary>
    public bool HasDefinitionError => !string.IsNullOrWhiteSpace(DefinitionError);

    /// <summary>Gets the current validation diagnostics.</summary>
    public IReadOnlyList<Diagnostic> ValidationDiagnostics => validationDiagnostics;

    /// <summary>Gets the clear-reverse command.</summary>
    public IRelayCommand ClearReverseCommand { get; }

    /// <summary>Gets a value indicating whether the form is editable.</summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <inheritdoc />
    public override bool CanApply =>
        base.CanApply
        && CanEditForm
        && !HasNameError
        && !HasChainError
        && !HasSiteAError
        && !HasSiteBError
        && !HasReverseError
        && !HasDefinitionError;

    /// <inheritdoc />
    protected override string Description => "Update Metropolis transition";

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

        return editor.UpdateMetropolisTransition(projectSnapshot, transition);
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        var snapshot = Coordinator?.Document.Project ?? project;
        var current = snapshot.Find(MetropolisTransitionId.Create(ObjectId));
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
            var current = projectSnapshot.Find(MetropolisTransitionId.Create(ObjectId));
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
        RefreshPreview();
        UpdateCompilePreview();
    }

    /// <inheritdoc />
    public void Dispose() => CompilePreview?.Dispose();

    private void UpdateCompilePreview() =>
        CompilePreview?.Update(project, TransitionRef.From(MetropolisTransitionId.Create(ObjectId)));

    /// <inheritdoc />
    protected override void OnCanApplyChanged() => ClearReverseCommand.NotifyCanExecuteChanged();

    private void LoadFrom(MetropolisTransition transition)
    {
        loading = true;
        try
        {
            name = transition.Name;
            RefreshPickers();
            SetChainSelection(transition.ChainId);
            SetSiteSelection(SiteAPicker, transition.SiteAId);
            SetSiteSelection(SiteBPicker, transition.SiteBId);
            SetReverseSelection(transition.ReverseTransitionId);
            OnPropertyChanged(nameof(Name));
            HasUncommittedChanges = false;
        }
        finally
        {
            loading = false;
        }

        RefreshValidation();
        RefreshPreview();
        UpdateCompilePreview();
        OnPropertyChanged(nameof(IsSameSite));
        OnPropertyChanged(nameof(SameSiteExplanation));
        OnPropertyChanged(nameof(HasSameSiteExplanation));
    }

    private void OnPickerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ReferencePickerViewModel<CellSiteId>.Selected) || loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        OnPropertyChanged(nameof(IsSameSite));
        OnPropertyChanged(nameof(SameSiteExplanation));
        OnPropertyChanged(nameof(HasSameSiteExplanation));
        RefreshValidation();
        RefreshPreview();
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

    private bool TryBuildTransition(out MetropolisTransition transition)
    {
        transition = null!;
        if (ChainPicker.Selected?.Value is not { } chainId ||
            SiteAPicker.Selected?.Value is not { } siteA ||
            SiteBPicker.Selected?.Value is not { } siteB)
        {
            return false;
        }

        transition = new MetropolisTransition(
            MetropolisTransitionId.Create(ObjectId),
            Name,
            chainId,
            siteA,
            siteB,
            ReversePicker.Selected?.Value);
        return true;
    }

    private void RefreshSummary() =>
        Summary.Update(
            CurrentChain,
            currentPreview,
            ReversePicker.Selected is not null,
            validationDiagnostics,
            hasIncompleteForm);

    private void RefreshPickers()
    {
        var chains = project.Chains.IsDefault ? [] : project.Chains;
        ChainPicker.SetOptions(chains.Select(chain =>
            new ReferenceOption<TransitionChainId>(
                chain.Id,
                $"{chain.Name} ({chain.Pattern}){(MetropolisTransitionRules.IsMetropolisCompatible(chain) ? string.Empty : " — incompatible")}")));

        var stableSites = (project.Structure.Sites.IsDefault ? [] : project.Structure.Sites)
            .Where(static site => site.Stability == SiteStability.Stable)
            .ToArray();
        SetSiteOptions(SiteAPicker, stableSites);
        SetSiteOptions(SiteBPicker, stableSites);
        var transitions = project.MetropolisTransitions.IsDefault ? [] : project.MetropolisTransitions;
        ReversePicker.SetOptions(transitions
            .Where(transition => transition.Id.Value != ObjectId)
            .Select(static transition => new ReferenceOption<MetropolisTransitionId>(transition.Id, transition.Name)));
        ClearReverseCommand.NotifyCanExecuteChanged();
    }

    private void SetSiteOptions(
        ReferencePickerViewModel<CellSiteId> picker,
        IReadOnlyList<CellSite> stableSites)
    {
        var current = picker.Selected?.Value;
        var options = stableSites
            .Select(static site => new ReferenceOption<CellSiteId>(site.Id, site.Name))
            .ToList();
        if (current is { } id && options.All(option => option.Value != id))
        {
            var site = (project.Structure.Sites.IsDefault ? [] : project.Structure.Sites)
                .FirstOrDefault(candidate => candidate.Id == id);
            options.Add(new ReferenceOption<CellSiteId>(
                id,
                site is null ? $"{id.Value:D} (missing)" : $"{site.Name} (unstable — TRN016)"));
        }

        picker.SetOptions(options);
    }

    private void SetChainSelection(TransitionChainId id)
    {
        ChainPicker.Selected = ChainPicker.FilteredOptions.FirstOrDefault(option => option.Value == id);
    }

    private static void SetSiteSelection(ReferencePickerViewModel<CellSiteId> picker, CellSiteId id)
    {
        picker.Selected = picker.FilteredOptions.FirstOrDefault(option => option.Value == id);
    }

    private void SetReverseSelection(MetropolisTransitionId? id)
    {
        if (id is not { } reverseId)
        {
            return;
        }

        ReversePicker.Selected = ReversePicker.FilteredOptions.FirstOrDefault(option => option.Value == reverseId);
        if (ReversePicker.Selected is null)
        {
            var options = ReversePicker.FilteredOptions.ToList();
            options.Add(new ReferenceOption<MetropolisTransitionId>(
                reverseId,
                reverseId.Value == ObjectId ? "Self (TRN027)" : $"{reverseId.Value:D} (invalid)"));
            ReversePicker.SetOptions(options);
            ReversePicker.Selected = options.First(option => option.Value == reverseId);
        }
    }

    private void RefreshValidation()
    {
        if (!TryBuildTransition(out var transition))
        {
            hasIncompleteForm = true;
            validationDiagnostics = [];
            definitionError = null;
            NameError = ValidateName();
            ChainError = ValidateChain();
            SiteAError = "TRN016: select a stable site A.";
            SiteBError = "TRN016: select a stable site B.";
            ReverseError = ValidateReverse(ReversePicker.Selected?.Value);
            ReverseWarning = null;
            OnPropertyChanged(nameof(ValidationDiagnostics));
            RefreshSummary();
            NotifyCanApplyChanged();
            return;
        }

        hasIncompleteForm = false;
        var candidate = BuildCandidateProject(project, transition);
        var core = ProjectValidator.Validate(candidate);
        var path = pathValidator.Validate(candidate.Model);
        var relevant = core
            .Concat(path)
            .Where(diagnostic => IsRelevant(diagnostic, transition))
            .Distinct()
            .OrderBy(static diagnostic => diagnostic.Code, StringComparer.Ordinal)
            .ToImmutableArray();
        validationDiagnostics = relevant;
        OnPropertyChanged(nameof(ValidationDiagnostics));

        NameError = ValidateName();
        ChainError = FieldErrors(relevant, "chainId") ?? ValidateChain(transition.ChainId);
        SiteAError = FieldErrors(relevant, "siteAId") ?? ValidateSite(transition.SiteAId, "A");
        SiteBError = FieldErrors(relevant, "siteBId") ?? ValidateSite(transition.SiteBId, "B");
        ReverseError = FieldErrors(relevant, "reverseTransitionId") ??
                       ValidateReverse(transition.ReverseTransitionId);
        ReverseWarning = MetropolisTransitionRules.IsComplex(CurrentChain) &&
                         transition.ReverseTransitionId is null
            ? "TRN018: a complex Metropolis transition has no explicit reverse link."
            : null;
        var unowned = relevant
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Where(diagnostic => !IsOwned(diagnostic))
            .ToArray();
        DefinitionError = unowned.Length == 0 ? null : FormatDiagnostics(unowned);
        RefreshSummary();
        NotifyCanApplyChanged();
    }

    private void RefreshPreview()
    {
        Matrices.Clear();
        if (!TryBuildTransition(out var transition))
        {
            MatrixExplanation = "Complete the transition fields to see the exchange matrices.";
            currentPreview = null;
            RefreshSummary();
            OnPropertyChanged(nameof(HasMatrices));
            return;
        }

        var candidate = BuildCandidateProject(project, transition);
        var preview = previewService.TryCreatePreview(transition, candidate, 1, 1, 1, out var diagnostics);
        currentPreview = preview;
        if (preview is null)
        {
            MatrixExplanation = diagnostics.IsDefaultOrEmpty
                ? "The exchange matrix is unavailable for this transition."
                : FormatDiagnostics(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
            if (string.IsNullOrWhiteSpace(MatrixExplanation))
            {
                MatrixExplanation = "The exchange matrix is unavailable for this transition.";
            }

            RefreshSummary();
            OnPropertyChanged(nameof(HasMatrices));
            return;
        }

        if (!TransitionChainMatrixBuilder.TryBuild(preview, project, out var matrices, out var error))
        {
            MatrixExplanation = error ?? "The exchange matrix cannot be displayed.";
            RefreshSummary();
            OnPropertyChanged(nameof(HasMatrices));
            return;
        }

        foreach (var matrix in matrices)
        {
            Matrices.Add(matrix);
        }

        MatrixExplanation = string.Create(
            CultureInfo.InvariantCulture,
            $"{Matrices.Count} position matrix(es) for {transition.Name}; rows are donors, columns are acceptors.");
        RefreshSummary();
        OnPropertyChanged(nameof(HasMatrices));
    }

    private string? ValidateName()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "TRN017: a Metropolis-transition name must not be empty.";
        }

        var transitions = project.MetropolisTransitions.IsDefault ? [] : project.MetropolisTransitions;
        return transitions.Any(candidate =>
            candidate.Id.Value != ObjectId
            && string.Equals(candidate.Name, Name, StringComparison.OrdinalIgnoreCase))
            ? "TRN017: a Metropolis-transition name must be unique."
            : null;
    }

    private string? ValidateChain(TransitionChainId? chainId = null)
    {
        var id = chainId ?? ChainPicker.Selected?.Value;
        if (id is not { } value)
        {
            return "TRN015: select a Metropolis-compatible transition chain.";
        }

        var chain = project.Find(value);
        return chain is not null && MetropolisTransitionRules.IsMetropolisCompatible(chain)
            ? null
            : "TRN015: a Metropolis transition must use a Metropolis2 or two-position Custom chain.";
    }

    private string? ValidateSite(CellSiteId siteId, string label)
    {
        var site = project.Find(siteId);
        return site is not null && site.Stability == SiteStability.Stable
            ? null
            : $"TRN016: site {label} must be an existing stable reference site.";
    }

    private string? ValidateReverse(MetropolisTransitionId? reverseId)
    {
        if (reverseId is not { } id)
        {
            return null;
        }

        if (id.Value == ObjectId)
        {
            return "TRN027: a Metropolis transition cannot use itself as its reverse.";
        }

        var reverse = project.Find(id);
        if (reverse is null)
        {
            return "TRN027: the reverse transition does not exist.";
        }

        return reverse.ReverseTransitionId is { } back && back.Value == ObjectId
            ? null
            : "TRN027: the reverse link is asymmetric; the target does not point back to this transition.";
    }

    private TransitionChain? CurrentChain =>
        ChainPicker.Selected?.Value is { } id ? project.Find(id) : null;

    private static ProjectModel BuildCandidateProject(ProjectModel snapshot, MetropolisTransition transition)
    {
        var transitions = snapshot.Model.MetropolisTransitions.IsDefault
            ? []
            : snapshot.Model.MetropolisTransitions;
        var replaced = transitions.Any(candidate => candidate.Id == transition.Id)
            ? transitions
                .Select(candidate => candidate.Id == transition.Id ? transition : candidate)
                .ToImmutableArray()
            : transitions.Add(transition);
        return snapshot with { Model = snapshot.Model with { MetropolisTransitions = replaced } };
    }

    private static string? FieldErrors(IEnumerable<Diagnostic> diagnostics, string property)
    {
        var errors = diagnostics
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                                 string.Equals(diagnostic.Path?.Property, property, StringComparison.Ordinal))
            .ToArray();
        return errors.Length == 0 ? null : FormatDiagnostics(errors);
    }

    private static bool IsRelevant(Diagnostic diagnostic, MetropolisTransition transition) =>
        diagnostic.Path is { } path &&
        string.Equals(path.Domain, ModelEditorDomains.MetropolisTransition, StringComparison.Ordinal) &&
        path.ObjectId == transition.Id.Value;

    private static bool IsOwned(Diagnostic diagnostic) =>
        diagnostic.Path?.Property is "chainId" or "siteAId" or "siteBId" or "reverseTransitionId";

    private static string FormatDiagnostics(IEnumerable<Diagnostic> diagnostics) =>
        string.Join(
            '\n',
            diagnostics.Select(static diagnostic => string.Create(
                CultureInfo.InvariantCulture,
                $"{diagnostic.Code}: {diagnostic.Message}")));

    private static ProjectEditResult NoOp(ProjectModel project) => new(project, null, []);
}
