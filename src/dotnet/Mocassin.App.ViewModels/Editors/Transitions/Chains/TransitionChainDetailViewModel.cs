// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// The chain detail: the pattern picker and confirmation, ordered position cards, dynamic/static linkers, the
/// derived automatic inverse with its repair, and the read-only per-position donor/acceptor matrix preview.
/// </summary>
internal sealed partial class TransitionChainDetailViewModel : ModelDetailViewModel
{
    private ProjectModel project;
    private readonly ITransitionPreviewService previewService;
    private string name;
    private TransitionPattern pattern;
    private bool generatesReverse;
    private bool loading;
    private string? nameError;
    private string? countError;
    private string? patternError;
    private string? linkerError;
    private string? groupError;
    private string? inverseError;
    private ChainPositionViewModel? selectedPosition;
    private ChainBoundTransitionViewModel? selectedBoundTransition;
    private string matrixExplanation = string.Empty;

    /// <summary>
    /// Initializes a chain detail.
    /// </summary>
    /// <param name="chain">The chain loaded into the form.</param>
    /// <param name="project">The current project snapshot.</param>
    /// <param name="previewService">The shared transition preview service.</param>
    public TransitionChainDetailViewModel(
        TransitionChain chain,
        ProjectModel project,
        ITransitionPreviewService previewService)
        : base(chain.Id.Value)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        name = chain.Name;
        pattern = chain.Pattern;
        generatesReverse = chain.GeneratesReverse;
        AddPositionCommand = new RelayCommand(AddPosition, () => CanEditForm);
        RemovePositionCommand = new RelayCommand(RemovePosition, () => CanEditForm && SelectedPosition is not null);
        MoveUpCommand = new RelayCommand(() => MovePosition(-1), () => CanEditForm && CanMove(-1));
        MoveDownCommand = new RelayCommand(() => MovePosition(1), () => CanEditForm && CanMove(1));
        RepairInverseCommand = new RelayCommand(RepairInverse, () => CanRepairInverse);
        LoadFrom(chain);
    }

    /// <summary>Gets the pattern choices in the specification order.</summary>
    public IReadOnlyList<TransitionPattern> PatternChoices { get; } =
    [
        TransitionPattern.Metropolis2,
        TransitionPattern.Migration3,
        TransitionPattern.Interstitialcy5,
        TransitionPattern.Interstitialcy7,
        TransitionPattern.Vehicle5,
        TransitionPattern.Vehicle6,
        TransitionPattern.Custom,
    ];

    /// <summary>Gets or sets the chain name.</summary>
    public string Name
    {
        get => name;
        set
        {
            if (SetProperty(ref name, value ?? string.Empty) && !loading)
            {
                HasUncommittedChanges = true;
                Validate();
            }
        }
    }

    /// <summary>Gets or sets the pattern. Changing it never pads or drops position cards.</summary>
    public TransitionPattern SelectedPattern
    {
        get => pattern;
        set
        {
            if (SetProperty(ref pattern, value) && !loading)
            {
                generatesReverse = TransitionChainPatterns.GeneratesReverse(value);
                HasUncommittedChanges = true;
                UpdateRoles();
                RebuildLinkers();
                Validate();
                RefreshMatrix();
            }
        }
    }

    /// <summary>Gets the ordered position cards.</summary>
    public ObservableCollection<ChainPositionViewModel> Positions { get; } = [];

    /// <summary>Gets the adjacent linkers.</summary>
    public ObservableCollection<ChainLinkerViewModel> Linkers { get; } = [];

    /// <summary>Gets or sets the selected position card.</summary>
    public ChainPositionViewModel? SelectedPosition
    {
        get => selectedPosition;
        set
        {
            if (SetProperty(ref selectedPosition, value))
            {
                foreach (var position in Positions)
                {
                    position.IsSelected = ReferenceEquals(position, value);
                }

                OnCanApplyChanged();
            }
        }
    }

    /// <summary>Gets the transitions bound to the loaded chain.</summary>
    public ObservableCollection<ChainBoundTransitionViewModel> BoundTransitions { get; } = [];

    /// <summary>Gets or sets the bound transition whose matrix is shown.</summary>
    public ChainBoundTransitionViewModel? SelectedBoundTransition
    {
        get => selectedBoundTransition;
        set
        {
            if (SetProperty(ref selectedBoundTransition, value) && !loading)
            {
                RefreshMatrix();
            }
        }
    }

    /// <summary>Gets the per-position matrices.</summary>
    public ObservableCollection<MatrixViewModel> Matrices { get; } = [];

    /// <summary>Gets the matrix explanation, including the no-bound-transition state.</summary>
    public string MatrixExplanation
    {
        get => matrixExplanation;
        private set => SetProperty(ref matrixExplanation, value);
    }

    /// <summary>Gets a value indicating whether matrices are present.</summary>
    public bool HasMatrices => Matrices.Count > 0;

    /// <summary>Gets a value indicating whether at least one KMC or MMC transition is bound to the chain.</summary>
    public bool HasBoundTransitions => BoundTransitions.Count > 0;

    /// <summary>Gets the group-role skeleton shown when no matrix is rendered.</summary>
    public IReadOnlyList<string> PositionSkeleton =>
        TransitionChainPositionSkeleton.Build(Positions, project);

    /// <summary>Gets the pattern confirmation summary.</summary>
    public string PatternSummary => BuildPatternSummary();

    /// <summary>Gets the derived automatic-inverse explanation.</summary>
    public string InverseText => HasInverseMismatch
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"Automatic inverse: stored {(generatesReverse ? "yes" : "no")}, derived " +
            $"{(DerivedInverse ? "yes" : "no")} from {SelectedPattern}. Use Set derived value.")
        : string.Create(
            CultureInfo.InvariantCulture,
            $"Automatic inverse: {(DerivedInverse ? "yes" : "no")} (derived from {SelectedPattern}).");

    /// <summary>Gets the value the selected pattern derives.</summary>
    public bool DerivedInverse => TransitionChainPatterns.GeneratesReverse(SelectedPattern);

    /// <summary>Gets a value indicating whether the stored value disagrees with the pattern.</summary>
    public bool HasInverseMismatch => generatesReverse != DerivedInverse;

    /// <summary>Gets the inverse error (<c>TRN024</c>).</summary>
    public string? InverseError
    {
        get => inverseError;
        private set
        {
            if (SetProperty(ref inverseError, value))
            {
                OnPropertyChanged(nameof(HasInverseError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the inverse error is present.</summary>
    public bool HasInverseError => !string.IsNullOrWhiteSpace(InverseError);

    /// <summary>Gets the name error (<c>TRN017</c>).</summary>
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

    /// <summary>Gets a value indicating whether the name error is present.</summary>
    public bool HasNameError => !string.IsNullOrWhiteSpace(NameError);

    /// <summary>Gets the card/linker count error (<c>TRN007</c>).</summary>
    public string? CountError
    {
        get => countError;
        private set
        {
            if (SetProperty(ref countError, value))
            {
                OnPropertyChanged(nameof(HasCountError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the count error is present.</summary>
    public bool HasCountError => !string.IsNullOrWhiteSpace(CountError);

    /// <summary>Gets the pattern position error (<c>TRN008</c>).</summary>
    public string? PatternError
    {
        get => patternError;
        private set
        {
            if (SetProperty(ref patternError, value))
            {
                OnPropertyChanged(nameof(HasPatternError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the pattern error is present.</summary>
    public bool HasPatternError => !string.IsNullOrWhiteSpace(PatternError);

    /// <summary>Gets the linker error (<c>TRN009</c>).</summary>
    public string? LinkerError
    {
        get => linkerError;
        private set
        {
            if (SetProperty(ref linkerError, value))
            {
                OnPropertyChanged(nameof(HasLinkerError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the linker error is present.</summary>
    public bool HasLinkerError => !string.IsNullOrWhiteSpace(LinkerError);

    /// <summary>Gets the group error (<c>TRN021</c>).</summary>
    public string? GroupError
    {
        get => groupError;
        private set
        {
            if (SetProperty(ref groupError, value))
            {
                OnPropertyChanged(nameof(HasGroupError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the group error is present.</summary>
    public bool HasGroupError => !string.IsNullOrWhiteSpace(GroupError);

    /// <summary>Gets the add-position command.</summary>
    public IRelayCommand AddPositionCommand { get; }

    /// <summary>Gets the remove-position command.</summary>
    public IRelayCommand RemovePositionCommand { get; }

    /// <summary>Gets the move-up command.</summary>
    public IRelayCommand MoveUpCommand { get; }

    /// <summary>Gets the move-down command.</summary>
    public IRelayCommand MoveDownCommand { get; }

    /// <summary>Gets the ordered shared list actions for the positions list.</summary>
    public IReadOnlyList<EditableListAction> ListActions =>
    [
        new("add", "Add", AddPositionCommand, false, "Add a chain position."),
        new("remove", "Remove", RemovePositionCommand, true, "Remove the selected chain position."),
        new("moveUp", "Move up", MoveUpCommand, true, "Move the selected chain position up."),
        new("moveDown", "Move down", MoveDownCommand, true, "Move the selected chain position down."),
    ];

    /// <summary>Gets the derived-inverse repair command.</summary>
    public IRelayCommand RepairInverseCommand { get; }

    /// <summary>Gets a value indicating whether the form fields are editable.</summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <summary>Gets a value indicating whether the inverse repair can run without fixing another field first.</summary>
    public bool CanRepairInverse =>
        CanEditForm
        && HasInverseMismatch
        && !HasNameError
        && !HasCountError
        && !HasPatternError
        && !HasLinkerError
        && !HasGroupError;

    /// <inheritdoc />
    public override bool CanApply =>
        base.CanApply
        && CanEditForm
        && !HasNameError
        && !HasCountError
        && !HasPatternError
        && !HasLinkerError
        && !HasGroupError
        && !HasInverseError;

    /// <inheritdoc />
    protected override string Description => "Update transition chain";

    /// <summary>
    /// Adds one position card. The editor never pads a pattern silently; it adds one card the user can fill.
    /// </summary>
    public void AddPosition()
    {
        if (!CanEditForm)
        {
            return;
        }

        AddPositionInternal(null);
        SelectedPosition = Positions[^1];
        HasUncommittedChanges = true;
        UpdateRoles();
        RebuildLinkers();
        Validate();
        RefreshMatrix();
    }

    /// <summary>
    /// Removes the selected position card. The editor never silently drops a different card.
    /// </summary>
    public void RemovePosition()
    {
        if (!CanEditForm || SelectedPosition is not { } selected)
        {
            return;
        }

        var index = Positions.IndexOf(selected);
        Positions.Remove(selected);
        SelectedPosition = Positions.ElementAtOrDefault(Math.Min(index, Positions.Count - 1));
        HasUncommittedChanges = true;
        UpdateRoles();
        RebuildLinkers();
        Validate();
        RefreshMatrix();
    }

    /// <summary>
    /// Moves the selected card. Only <see cref="TransitionPattern.Custom"/> is reorderable.
    /// </summary>
    /// <param name="delta">The direction, negative for up.</param>
    public void MovePosition(int delta)
    {
        if (!CanEditForm || SelectedPattern != TransitionPattern.Custom || SelectedPosition is not { } selected)
        {
            return;
        }

        var index = Positions.IndexOf(selected);
        var target = index + delta;
        if (target < 0 || target >= Positions.Count)
        {
            return;
        }

        Positions.Move(index, target);
        for (var i = 0; i < Positions.Count; i++)
        {
            Positions[i].Index = i;
        }

        SelectedPosition = selected;
        HasUncommittedChanges = true;
        Validate();
        RefreshMatrix();
    }

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot) =>
        CanApply ? editor.UpdateTransitionChain(projectSnapshot, BuildChain()) : NoOp(projectSnapshot);

    /// <inheritdoc />
    protected override void RevertCore()
    {
        var snapshot = Coordinator?.Document.Project ?? project;
        var current = snapshot.Find(TransitionChainId.Create(ObjectId));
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
            var current = projectSnapshot.Find(TransitionChainId.Create(ObjectId));
            if (current is null)
            {
                MarkRemoved();
                return;
            }

            LoadFrom(current);
            return;
        }

        RefreshGroupOptions();
        RefreshBoundTransitions();
        Validate();
        RefreshMatrix();
    }

    /// <inheritdoc />
    protected override void OnCanApplyChanged()
    {
        AddPositionCommand.NotifyCanExecuteChanged();
        RemovePositionCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        RepairInverseCommand.NotifyCanExecuteChanged();
    }

    private void RepairInverse()
    {
        if (!CanEditForm || !HasInverseMismatch)
        {
            return;
        }

        generatesReverse = DerivedInverse;
        HasUncommittedChanges = true;
        Validate();
        Commit();
    }

    private void LoadFrom(TransitionChain chain)
    {
        loading = true;
        try
        {
            name = chain.Name;
            pattern = chain.Pattern;
            generatesReverse = chain.GeneratesReverse;
            Positions.Clear();
            var groupIds = chain.GroupIds.IsDefault ? [] : chain.GroupIds;
            for (var index = 0; index < groupIds.Length; index++)
            {
                AddPositionInternal(groupIds[index]);
            }

            SelectedPosition = Positions.FirstOrDefault();
            RebuildLinkers(chain.Linkers, preserveStoredCount: chain.Pattern == TransitionPattern.Custom);
            RefreshBoundTransitions(chain.Id);
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(SelectedPattern));
            OnPropertyChanged(nameof(InverseText));
            OnPropertyChanged(nameof(PatternSummary));
            HasUncommittedChanges = false;
        }
        finally
        {
            loading = false;
        }

        UpdateRoles();
        Validate();
        RefreshMatrix();
    }

    private void AddPositionInternal(StateChangeGroupId? groupId)
    {
        var groups = project.StateChangeGroups.IsDefault ? [] : project.StateChangeGroups;
        var count = Positions.Count;
        var role = TransitionChainPatterns.Role(SelectedPattern, count, count + 1);
        Positions.Add(new ChainPositionViewModel(
            count,
            role,
            groupId,
            groups,
            isFixed: SelectedPattern != TransitionPattern.Custom,
            OnPositionChanged));
    }

    private void OnPositionChanged()
    {
        if (loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        Validate();
        RefreshMatrix();
    }

    private void OnLinkerChanged()
    {
        if (loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        Validate();
        RefreshMatrix();
    }

    private void RebuildLinkers(ImmutableArray<TransitionLinker>? stored = null, bool preserveStoredCount = false)
    {
        var existing = stored is { } provided && !provided.IsDefault
            ? provided
            : Linkers.Select(static linker => linker.Linker).ToImmutableArray();
        Linkers.Clear();
        if (SelectedPattern == TransitionPattern.Custom)
        {
            var count = preserveStoredCount ? existing.Length : Math.Max(Positions.Count - 1, 0);
            for (var index = 0; index < count; index++)
            {
                var value = index < existing.Length ? existing[index] : TransitionLinker.Dynamic;
                Linkers.Add(new ChainLinkerViewModel(index, value, isReadOnly: false, OnLinkerChanged));
            }

            return;
        }

        var fixedLinkers = TransitionChainPatterns.Linkers(SelectedPattern);
        for (var index = 0; index < fixedLinkers.Length; index++)
        {
            Linkers.Add(new ChainLinkerViewModel(index, fixedLinkers[index], isReadOnly: true, OnLinkerChanged));
        }
    }

    private void UpdateRoles()
    {
        var fixedPosition = SelectedPattern != TransitionPattern.Custom;
        for (var index = 0; index < Positions.Count; index++)
        {
            Positions[index].Index = index;
            Positions[index].UpdateRole(
                TransitionChainPatterns.Role(SelectedPattern, index, Positions.Count),
                fixedPosition);
        }
    }

    private void RefreshGroupOptions()
    {
        var groups = project.StateChangeGroups.IsDefault ? [] : project.StateChangeGroups;
        var wasLoading = loading;
        loading = true;
        try
        {
            foreach (var position in Positions)
            {
                position.GroupPicker.SetOptions(groups.Select(static group =>
                    new ReferenceOption<StateChangeGroupId>(group.Id, group.Name)));
            }
        }
        finally
        {
            loading = wasLoading;
        }
    }

    private void RefreshBoundTransitions(TransitionChainId? chainId = null)
    {
        var id = chainId ?? TransitionChainId.Create(ObjectId);
        var selected = SelectedBoundTransition?.Reference;
        var wasLoading = loading;
        loading = true;
        try
        {
            BoundTransitions.Clear();
            var kinetic = project.KineticTransitions.IsDefault ? [] : project.KineticTransitions;
            foreach (var transition in kinetic)
            {
                if (transition.ChainId == id)
                {
                    BoundTransitions.Add(new ChainBoundTransitionViewModel(
                        TransitionRef.From(transition.Id),
                        transition.Name,
                        TransitionKind.Kinetic));
                }
            }

            var metropolis = project.MetropolisTransitions.IsDefault ? [] : project.MetropolisTransitions;
            foreach (var transition in metropolis)
            {
                if (transition.ChainId == id)
                {
                    BoundTransitions.Add(new ChainBoundTransitionViewModel(
                        TransitionRef.From(transition.Id),
                        transition.Name,
                        TransitionKind.Metropolis));
                }
            }

            SelectedBoundTransition = selected is { } reference
                ? BoundTransitions.FirstOrDefault(option => option.Reference == reference)
                : BoundTransitions.FirstOrDefault();
            OnPropertyChanged(nameof(HasBoundTransitions));
        }
        finally
        {
            loading = wasLoading;
        }
    }

    private void RefreshMatrix()
    {
        Matrices.Clear();
        if (HasUncommittedChanges)
        {
            MatrixExplanation = "The form has unapplied changes; apply the chain to refresh the position matrices.";
            OnPropertyChanged(nameof(HasMatrices));
            return;
        }

        if (SelectedBoundTransition is not { } bound)
        {
            MatrixExplanation = "Bind a KMC or MMC transition to this chain to see its donor/acceptor matrices.";
            OnPropertyChanged(nameof(HasMatrices));
            return;
        }

        TransitionPreview? preview = null;
        ImmutableArray<Diagnostic> diagnostics = [];
        if (bound.Kind == TransitionKind.Kinetic)
        {
            var transition = project.Find(KineticTransitionId.Create(bound.Reference.Id));
            if (transition is not null)
            {
                preview = previewService.TryCreatePreview(transition, project, 1, 1, 1, out diagnostics);
            }
        }
        else
        {
            var transition = project.Find(MetropolisTransitionId.Create(bound.Reference.Id));
            if (transition is not null)
            {
                preview = previewService.TryCreatePreview(transition, project, 1, 1, 1, out diagnostics);
            }
        }

        if (preview is null)
        {
            MatrixExplanation = diagnostics.IsDefaultOrEmpty
                ? "Preview unavailable for the selected transition."
                : string.Join(
                    "\n",
                    diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
            OnPropertyChanged(nameof(HasMatrices));
            return;
        }

        if (!TransitionChainMatrixBuilder.TryBuild(preview, project, out var matrices, out var error))
        {
            Matrices.Clear();
            MatrixExplanation = error ?? "The preview matrices cannot be displayed.";
            OnPropertyChanged(nameof(HasMatrices));
            return;
        }

        foreach (var matrix in matrices)
        {
            Matrices.Add(matrix);
        }

        MatrixExplanation = string.Create(
            CultureInfo.InvariantCulture,
            $"{Matrices.Count} position matrix(es) for {bound.DisplayName}; rows are donors, columns are acceptors.");
        OnPropertyChanged(nameof(HasMatrices));
    }

    private void Validate()
    {
        var chains = project.Chains.IsDefault ? [] : project.Chains;
        NameError = string.IsNullOrWhiteSpace(Name)
            ? "TRN017: a transition-chain name must not be empty."
            : chains.Any(chain =>
                chain.Id.Value != ObjectId
                && string.Equals(chain.Name, Name, StringComparison.OrdinalIgnoreCase))
                ? "TRN017: a transition-chain name must be unique."
                : null;
        CountError = Linkers.Count != Math.Max(Positions.Count - 1, 0)
            ? "TRN007: provide exactly one linker per adjacent position pair."
            : null;
        var required = TransitionChainPatterns.PositionCount(SelectedPattern);
        PatternError = SelectedPattern == TransitionPattern.Custom
            ? Positions.Count is < 2 or > 8
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"TRN008: a Custom chain requires 2–8 positions but the form has {Positions.Count}.")
                : null
            : required is { } count && Positions.Count != count
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"TRN008: pattern {SelectedPattern} requires {count} positions but the form has {Positions.Count}.")
                : null;
        var linkerValues = Linkers.Select(static linker => linker.Linker).ToImmutableArray();
        var linkersValid = SelectedPattern == TransitionPattern.Custom
            ? TransitionChainPatterns.IsValidCustomSequence(Positions.Count, linkerValues)
            : linkerValues.SequenceEqual(TransitionChainPatterns.Linkers(SelectedPattern));
        LinkerError = linkersValid
            ? null
            : "TRN009: the linker sequence is invalid for the selected pattern.";
        GroupError = Positions.Any(static position => position.GroupPicker.Selected is null)
            ? "TRN021: every position must reference an existing state-change group."
            : null;
        InverseError = HasInverseMismatch
            ? "TRN024: the stored automatic-inverse value disagrees with the pattern; use Set derived value."
            : null;
        OnPropertyChanged(nameof(PatternSummary));
        OnPropertyChanged(nameof(InverseText));
        OnPropertyChanged(nameof(DerivedInverse));
        OnPropertyChanged(nameof(HasInverseMismatch));
        OnPropertyChanged(nameof(PositionSkeleton));
        OnPropertyChanged(nameof(CanRepairInverse));
        NotifyCanApplyChanged();
    }

    private string BuildPatternSummary()
    {
        var required = TransitionChainPatterns.PositionCount(SelectedPattern);
        var linkers = SelectedPattern == TransitionPattern.Custom
            ? string.Join(", ", Linkers.Select(static linker => LinkerText(linker.Linker)))
            : string.Join(", ", TransitionChainPatterns.Linkers(SelectedPattern).Select(LinkerText));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{SelectedPattern}: {(required is { } count ? count.ToString(CultureInfo.InvariantCulture) : "2–8")} " +
            $"positions; linkers [{linkers}]; automatic inverse " +
            $"{(TransitionChainPatterns.GeneratesReverse(SelectedPattern) ? "yes" : "no")}. " +
            $"Current: {Positions.Count} position(s), {Linkers.Count} linker(s).");
    }

    private TransitionChain BuildChain() =>
        new(
            TransitionChainId.Create(ObjectId),
            Name,
            SelectedPattern,
            [.. Positions.Select(static position => position.GroupPicker.Selected!.Value)],
            [.. Linkers.Select(static linker => linker.Linker)],
            generatesReverse);

    private bool CanMove(int delta)
    {
        if (SelectedPattern != TransitionPattern.Custom || SelectedPosition is not { } selected)
        {
            return false;
        }

        var target = Positions.IndexOf(selected) + delta;
        return target >= 0 && target < Positions.Count;
    }

    private static string LinkerText(TransitionLinker linker) =>
        linker == TransitionLinker.Dynamic ? "D" : "S";

    private static ProjectEditResult NoOp(ProjectModel project) => new(project, null, []);
}
