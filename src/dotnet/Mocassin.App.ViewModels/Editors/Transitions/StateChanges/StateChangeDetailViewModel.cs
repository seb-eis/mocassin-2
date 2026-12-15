// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.StateChanges;

/// <summary>
/// The state-change detail form: the name and donor/acceptor reference pickers, the derived badges, the inline
/// TRN003/TRN004/TRN017 pre-checks, the informational self-change notice, and the confirmed dependency cascade.
/// </summary>
/// <remarks>
/// The editor pre-checks only the rules that are owned by this row. A self change is not a row diagnostic here:
/// <c>TRN002</c> belongs to the chain/position validator, so the row shows an informational badge instead.
/// </remarks>
internal sealed class StateChangeDetailViewModel : ModelDetailViewModel
{
    private ProjectModel project;
    private string name;
    private string? nameError;
    private string? donorError;
    private string? acceptorError;
    private string? acceptorWarning;
    private ImmutableArray<string> badges = [];
    private ImmutableArray<ModelUsageEntry> cascadeDependents = [];
    private string cascadeSummary = string.Empty;
    private bool hasPendingCascade;

    /// <summary>
    /// Initializes a state-change detail.
    /// </summary>
    /// <param name="stateChange">The state change.</param>
    /// <param name="project">The current project snapshot.</param>
    public StateChangeDetailViewModel(StateChange stateChange, ProjectModel project)
        : base(stateChange.Id.Value)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        name = stateChange.Name;
        DonorPicker = new ReferencePickerViewModel<ParticleId>("Select a donor particle");
        AcceptorPicker = new ReferencePickerViewModel<ParticleId>("Select an acceptor particle");
        DonorPicker.PropertyChanged += OnPickerPropertyChanged;
        AcceptorPicker.PropertyChanged += OnPickerPropertyChanged;
        RequestCascadeCommand = new RelayCommand(
            () => HasPendingCascade = true,
            () => CanCascade);
        ConfirmCascadeCommand = new RelayCommand(ConfirmCascade, () => HasPendingCascade && CanEditForm);
        CancelCascadeCommand = new RelayCommand(
            () => HasPendingCascade = false,
            () => HasPendingCascade);
        RefreshOptionsCore(project);
        SetPickerSelection(DonorPicker, stateChange.DonorParticleId);
        SetPickerSelection(AcceptorPicker, stateChange.AcceptorParticleId);
        Recompute();
    }

    /// <summary>
    /// Gets or sets the state-change name.
    /// </summary>
    public string Name
    {
        get => name;
        set
        {
            if (SetProperty(ref name, value ?? string.Empty))
            {
                HasUncommittedChanges = true;
                Recompute();
            }
        }
    }

    /// <summary>
    /// Gets the donor particle picker.
    /// </summary>
    public ReferencePickerViewModel<ParticleId> DonorPicker { get; }

    /// <summary>
    /// Gets the acceptor particle picker.
    /// </summary>
    public ReferencePickerViewModel<ParticleId> AcceptorPicker { get; }

    /// <summary>
    /// Gets the derived badges for the current pair.
    /// </summary>
    public IReadOnlyList<string> Badges => badges;

    /// <summary>
    /// Gets the display list for the derived-facts surface: the raw badges when any are derived, otherwise a single
    /// <c>none</c> entry. The raw <see cref="Badges"/> list stays empty in that case.
    /// </summary>
    public IReadOnlyList<string> DerivedFacts => badges.IsDefaultOrEmpty ? ["none"] : badges;

    /// <summary>
    /// Gets a value indicating whether the donor equals the acceptor.
    /// </summary>
    public bool IsSelfChange { get; private set; }

    /// <summary>
    /// Gets the informational explanation for a self change.
    /// </summary>
    public string? SelfChangeExplanation => IsSelfChange
        ? "Self change: valid only at an interior stable spectator position with unstable neighbours. The owning "
            + "chain/position rule decides that; this row does not."
        : null;

    /// <summary>
    /// Gets the inline name error (<c>TRN017</c>).
    /// </summary>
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

    /// <summary>
    /// Gets the inline donor error (<c>TRN003</c> or <c>TRN001</c>).
    /// </summary>
    public string? DonorError
    {
        get => donorError;
        private set
        {
            if (SetProperty(ref donorError, value))
            {
                OnPropertyChanged(nameof(HasDonorError));
            }
        }
    }

    /// <summary>
    /// Gets the inline acceptor error (<c>TRN003</c> or <c>TRN001</c>).
    /// </summary>
    public string? AcceptorError
    {
        get => acceptorError;
        private set
        {
            if (SetProperty(ref acceptorError, value))
            {
                OnPropertyChanged(nameof(HasAcceptorError));
            }
        }
    }

    /// <summary>
    /// Gets the inline acceptor warning (<c>TRN004</c>).
    /// </summary>
    public string? AcceptorWarning
    {
        get => acceptorWarning;
        private set
        {
            if (SetProperty(ref acceptorWarning, value))
            {
                OnPropertyChanged(nameof(HasAcceptorWarning));
            }
        }
    }

    /// <summary>Gets a value indicating whether the name has an error.</summary>
    public bool HasNameError => !string.IsNullOrWhiteSpace(NameError);

    /// <summary>Gets a value indicating whether the donor has an error.</summary>
    public bool HasDonorError => !string.IsNullOrWhiteSpace(DonorError);

    /// <summary>Gets a value indicating whether the acceptor has an error.</summary>
    public bool HasAcceptorError => !string.IsNullOrWhiteSpace(AcceptorError);

    /// <summary>Gets a value indicating whether the acceptor has a warning.</summary>
    public bool HasAcceptorWarning => !string.IsNullOrWhiteSpace(AcceptorWarning);

    /// <summary>
    /// Gets a value indicating whether the form fields are editable.
    /// </summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <summary>
    /// Gets the transitive cascade dependents.
    /// </summary>
    public IReadOnlyList<ModelUsageEntry> CascadeDependents => cascadeDependents;

    /// <summary>
    /// Gets a value indicating whether a cascade would remove any dependents.
    /// </summary>
    public bool HasCascadeDependents => !cascadeDependents.IsDefaultOrEmpty;

    /// <summary>
    /// Gets the cascade confirmation summary.
    /// </summary>
    public string CascadeSummary => cascadeSummary;

    /// <summary>
    /// Gets a value indicating whether a cascade awaits confirmation.
    /// </summary>
    public bool HasPendingCascade
    {
        get => hasPendingCascade;
        private set
        {
            if (SetProperty(ref hasPendingCascade, value))
            {
                ConfirmCascadeCommand.NotifyCanExecuteChanged();
                CancelCascadeCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Gets the command that arms the confirmed cascade.
    /// </summary>
    public IRelayCommand RequestCascadeCommand { get; }

    /// <summary>
    /// Gets the command that confirms the cascade.
    /// </summary>
    public IRelayCommand ConfirmCascadeCommand { get; }

    /// <summary>
    /// Gets the command that cancels the cascade.
    /// </summary>
    public IRelayCommand CancelCascadeCommand { get; }

    /// <inheritdoc />
    public override bool CanApply =>
        base.CanApply
        && !HasNameError
        && !HasDonorError
        && !HasAcceptorError
        && DonorPicker.Selected is not null
        && AcceptorPicker.Selected is not null;

    /// <inheritdoc />
    protected override string Description => "Update state change";

    private bool CanCascade => HasCascadeDependents && CanEditForm && !HasPendingCascade;

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot)
    {
        if (!CanApply || DonorPicker.Selected is not { } donor || AcceptorPicker.Selected is not { } acceptor)
        {
            return NoOp(projectSnapshot);
        }

        return editor.UpdateStateChange(
            projectSnapshot,
            new StateChange(StateChangeId.Create(ObjectId), Name, donor.Value, acceptor.Value));
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        var stateChange = Coordinator?.Document.Project.Find(StateChangeId.Create(ObjectId));
        if (stateChange is null)
        {
            return;
        }

        project = Coordinator!.Document.Project;
        name = stateChange.Name;
        RefreshOptionsCore(project);
        SetPickerSelection(DonorPicker, stateChange.DonorParticleId);
        SetPickerSelection(AcceptorPicker, stateChange.AcceptorParticleId);
        OnPropertyChanged(nameof(Name));
        Recompute();
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot)
    {
        project = projectSnapshot;
        RefreshPickerOptions(DonorPicker);
        RefreshPickerOptions(AcceptorPicker);
        Recompute();
        RefreshCascade();
    }

    /// <inheritdoc />
    protected override void OnAttached()
    {
        OnPropertyChanged(nameof(CanEditForm));
        NotifyCanApplyChanged();
        RefreshCascade();
    }

    /// <inheritdoc />
    protected override void OnCanApplyChanged()
    {
        RequestCascadeCommand.NotifyCanExecuteChanged();
        ConfirmCascadeCommand.NotifyCanExecuteChanged();
        CancelCascadeCommand.NotifyCanExecuteChanged();
    }

    private void OnPickerPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ReferencePickerViewModel<ParticleId>.Selected))
        {
            return;
        }

        HasUncommittedChanges = true;
        Recompute();
    }

    private void Recompute()
    {
        NameError = ValidateName();
        var donor = DonorPicker.Selected;
        var acceptor = AcceptorPicker.Selected;
        DonorError = donor is null
            ? "TRN001: the donor particle reference is missing."
            : null;
        AcceptorError = acceptor is null
            ? "TRN001: the acceptor particle reference is missing."
            : null;
        AcceptorWarning = null;

        if (donor is not null && acceptor is not null)
        {
            if (donor.Value == ParticleId.Void && acceptor.Value == ParticleId.Void)
            {
                const string bothVoid =
                    "TRN003: the implicit void particle cannot be both donor and acceptor.";
                DonorError = bothVoid;
                AcceptorError = bothVoid;
            }
            else if (donor.Value == ParticleId.Void && project.Find(acceptor.Value) is { } charged && charged.Charge.Value != 0d)
            {
                AcceptorWarning =
                    "TRN004: a void donor replaced by a charged acceptor is likely an implicit reverse pair; "
                    + "author the reverse pair explicitly if that is intended.";
            }
        }

        IsSelfChange = donor is not null
            && acceptor is not null
            && donor.Value != ParticleId.Void
            && donor.Value == acceptor.Value;
        badges = BuildBadges(donor?.Value, acceptor?.Value);
        OnPropertyChanged(nameof(Badges));
        OnPropertyChanged(nameof(DerivedFacts));
        OnPropertyChanged(nameof(IsSelfChange));
        OnPropertyChanged(nameof(SelfChangeExplanation));
        OnPropertyChanged(nameof(CanEditForm));
        NotifyCanApplyChanged();
    }

    private string? ValidateName()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "TRN017: a state-change name must not be empty.";
        }

        var duplicate = !project.StateChanges.IsDefault
            && project.StateChanges.Any(candidate =>
                candidate.Id.Value != ObjectId
                && string.Equals(candidate.Name, Name, StringComparison.OrdinalIgnoreCase));
        return duplicate
            ? string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"TRN017: the state-change name '{Name}' is already used.")
            : null;
    }

    private ImmutableArray<string> BuildBadges(ParticleId? donor, ParticleId? acceptor)
    {
        var values = ImmutableArray.CreateBuilder<string>();
        if (acceptor == ParticleId.Void)
        {
            values.Add("void acceptor");
        }

        if (donor == ParticleId.Void && acceptor is { } acceptorId && acceptorId != ParticleId.Void)
        {
            values.Add("void donor (explicit reverse pair)");
        }

        if (donor is { } donorId && project.Find(donorId) is { IsVacancy: true } donorParticle
            && donorParticle.Charge.Value != 0d)
        {
            values.Add("charged vacancy (donor)");
        }

        if (acceptor is { } acceptorParticleId
            && project.Find(acceptorParticleId) is { IsVacancy: true } acceptorParticle
            && acceptorParticle.Charge.Value != 0d)
        {
            values.Add("charged vacancy (acceptor)");
        }

        if (IsSelfChange)
        {
            values.Add("self change");
        }

        return values.ToImmutable();
    }

    private void RefreshPickerOptions(ReferencePickerViewModel<ParticleId> picker)
    {
        var particles = project.Particles.IsDefault
            ? ImmutableArray<Particle>.Empty
            : project.Particles;
        var options = particles
            .Select(particle => new ReferenceOption<ParticleId>(
                particle.Id,
                StateChangeEditorViewModel.ParticleText(project, particle.Id)))
            .Append(new ReferenceOption<ParticleId>(ParticleId.Void, "∅ (Void, 0)"))
            .ToArray();
        picker.SetOptions(options);
    }

    private static void SetPickerSelection(ReferencePickerViewModel<ParticleId> picker, ParticleId id)
    {
        picker.Selected = picker.FilteredOptions.FirstOrDefault(option => option.Value == id);
    }

    private void ConfirmCascade()
    {
        if (!HasPendingCascade)
        {
            return;
        }

        var result = CommitOperation(
            "Remove state change and dependents",
            (editor, projectSnapshot) => editor.RemoveStateChange(
                projectSnapshot,
                StateChangeId.Create(ObjectId),
                removeDependents: true));
        if (result.Outcome == EditApplyOutcome.Applied)
        {
            HasPendingCascade = false;
        }
    }

    private void RefreshCascade()
    {
        if (Coordinator is null)
        {
            cascadeDependents = [];
            cascadeSummary = string.Empty;
        }
        else
        {
            var index = ModelUsageIndex.Create(Coordinator.Document.Project);
            cascadeDependents = index.GetTransitiveDependents(
                ModelObjectRef.StateChange(StateChangeId.Create(ObjectId)));
            cascadeSummary = Summarize(cascadeDependents);
        }

        OnPropertyChanged(nameof(CascadeDependents));
        OnPropertyChanged(nameof(HasCascadeDependents));
        OnPropertyChanged(nameof(CascadeSummary));
        RequestCascadeCommand.NotifyCanExecuteChanged();
    }

    private static string Summarize(ImmutableArray<ModelUsageEntry> entries)
    {
        if (entries.IsDefaultOrEmpty)
        {
            return "No dependents.";
        }

        var groups = entries.Count(static entry => entry.Kind == ModelUsageKind.StateChangeGroup);
        var chains = entries.Count(static entry => entry.Kind == ModelUsageKind.TransitionChain);
        var transitions = entries.Count(static entry => entry.Kind == ModelUsageKind.Transition);
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Removing this state change also removes {groups} group(s), {chains} chain(s), and "
            + $"{transitions} transition(s): {string.Join(", ", entries.Select(static entry => entry.DisplayName))}.");
    }

    private static ProjectEditResult NoOp(ProjectModel project) => new(project, null, []);
}
