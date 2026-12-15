// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Transitions.StateChanges;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;

/// <summary>
/// The state-change-group detail: ordered membership, the source state-change list, add/remove/move, the inline
/// TRN005/TRN006/TRN017/TRN025 checks, and the confirmed dependency cascade.
/// </summary>
internal sealed class StateChangeGroupDetailViewModel : ModelDetailViewModel
{
    private readonly List<StateChangeId> memberIds = [];
    private ProjectModel project;
    private string name;
    private string? nameError;
    private string? membershipError;
    private string? statusMessage;
    private StateChangeChoiceViewModel? selectedProjectStateChange;
    private StateChangeMemberViewModel? selectedMember;
    private ImmutableArray<ModelUsageEntry> cascadeDependents = [];
    private string cascadeSummary = string.Empty;
    private bool hasPendingCascade;

    /// <summary>
    /// Initializes a group detail.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="project">The current project snapshot.</param>
    public StateChangeGroupDetailViewModel(StateChangeGroup group, ProjectModel project)
        : base(group.Id.Value)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        name = group.Name;
        if (!group.StateChangeIds.IsDefault)
        {
            memberIds.AddRange(group.StateChangeIds);
        }

        AddMemberCommand = new RelayCommand(AddSelectedMember, () => CanEditForm && SelectedProjectStateChange is not null);
        RemoveMemberCommand = new RelayCommand(RemoveSelectedMember, () => CanEditForm && SelectedMember is not null);
        MoveUpCommand = new RelayCommand(() => MoveSelectedMember(-1), () => CanEditForm && CanMoveSelected(-1));
        MoveDownCommand = new RelayCommand(() => MoveSelectedMember(1), () => CanEditForm && CanMoveSelected(1));
        RequestCascadeCommand = new RelayCommand(() => HasPendingCascade = true, () => CanCascade);
        ConfirmCascadeCommand = new RelayCommand(ConfirmCascade, () => HasPendingCascade && CanEditForm);
        CancelCascadeCommand = new RelayCommand(() => HasPendingCascade = false, () => HasPendingCascade);
        RefreshOptionsCore(project);
    }

    /// <summary>
    /// Gets or sets the group name.
    /// </summary>
    public string Name
    {
        get => name;
        set
        {
            if (SetProperty(ref name, value ?? string.Empty))
            {
                HasUncommittedChanges = true;
                NameError = ValidateName();
                NotifyCanApplyChanged();
            }
        }
    }

    /// <summary>
    /// Gets the ordered members.
    /// </summary>
    public ObservableCollection<StateChangeMemberViewModel> Members { get; } = [];

    /// <summary>
    /// Gets the project state changes offered as members.
    /// </summary>
    public ObservableCollection<StateChangeChoiceViewModel> ProjectStateChanges { get; } = [];

    /// <summary>
    /// Gets or sets the selected source state change for the keyboard add path.
    /// </summary>
    public StateChangeChoiceViewModel? SelectedProjectStateChange
    {
        get => selectedProjectStateChange;
        set
        {
            if (SetProperty(ref selectedProjectStateChange, value))
            {
                AddMemberCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Gets or sets the selected member.
    /// </summary>
    public StateChangeMemberViewModel? SelectedMember
    {
        get => selectedMember;
        set
        {
            if (SetProperty(ref selectedMember, value))
            {
                RemoveMemberCommand.NotifyCanExecuteChanged();
                MoveUpCommand.NotifyCanExecuteChanged();
                MoveDownCommand.NotifyCanExecuteChanged();
            }
        }
    }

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
    /// Gets the inline membership error (<c>TRN005</c>, <c>TRN006</c>, or <c>TRN025</c>).
    /// </summary>
    public string? MembershipError
    {
        get => membershipError;
        private set
        {
            if (SetProperty(ref membershipError, value))
            {
                OnPropertyChanged(nameof(HasMembershipError));
            }
        }
    }

    /// <summary>
    /// Gets the add/remove status message.
    /// </summary>
    public string? StatusMessage
    {
        get => statusMessage;
        private set
        {
            if (SetProperty(ref statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    /// <summary>Gets a value indicating whether the name has an error.</summary>
    public bool HasNameError => !string.IsNullOrWhiteSpace(NameError);

    /// <summary>Gets a value indicating whether the membership has an error.</summary>
    public bool HasMembershipError => !string.IsNullOrWhiteSpace(MembershipError);

    /// <summary>Gets a value indicating whether a status message is present.</summary>
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>
    /// Gets the number of ordered members.
    /// </summary>
    public int MemberCount => memberIds.Count;

    /// <summary>
    /// Gets a value indicating whether the form is editable.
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

    /// <summary>Gets the add-member command.</summary>
    public IRelayCommand AddMemberCommand { get; }

    /// <summary>Gets the remove-member command.</summary>
    public IRelayCommand RemoveMemberCommand { get; }

    /// <summary>Gets the move-up command.</summary>
    public IRelayCommand MoveUpCommand { get; }

    /// <summary>Gets the move-down command.</summary>
    public IRelayCommand MoveDownCommand { get; }

    /// <summary>Gets the ordered shared list actions for the ordered-members list.</summary>
    public IReadOnlyList<EditableListAction> ListActions =>
    [
        new("remove", "Remove", RemoveMemberCommand, true, "Remove the selected member from the group."),
        new("moveUp", "Move up", MoveUpCommand, true, "Move the selected member up."),
        new("moveDown", "Move down", MoveDownCommand, true, "Move the selected member down."),
    ];

    /// <summary>Gets the ordered shared list actions for the project-state-changes source list.</summary>
    public IReadOnlyList<EditableListAction> SourceListActions =>
    [
        new("addToGroup", "Add to group", AddMemberCommand, true, "Add the selected state change to the ordered members."),
    ];

    /// <summary>Gets the command that arms the confirmed cascade.</summary>
    public IRelayCommand RequestCascadeCommand { get; }

    /// <summary>Gets the command that confirms the cascade.</summary>
    public IRelayCommand ConfirmCascadeCommand { get; }

    /// <summary>Gets the command that cancels the cascade.</summary>
    public IRelayCommand CancelCascadeCommand { get; }

    /// <inheritdoc />
    public override bool CanApply =>
        base.CanApply && !HasNameError && !HasMembershipError && memberIds.Count > 0;

    /// <inheritdoc />
    protected override string Description => "Update state-change group";

    private bool CanCascade => HasCascadeDependents && CanEditForm && !HasPendingCascade;

    /// <summary>
    /// Adds a state change at the end of the order.
    /// </summary>
    /// <param name="id">The state-change id.</param>
    /// <returns><see langword="true"/> when the member was added.</returns>
    public bool AddMember(StateChangeId id) => InsertMember(id, memberIds.Count);

    /// <summary>
    /// Inserts a state change at a target index.
    /// </summary>
    /// <param name="id">The state-change id.</param>
    /// <param name="index">The target index.</param>
    /// <returns><see langword="true"/> when the member was inserted.</returns>
    public bool InsertMember(StateChangeId id, int index)
    {
        if (memberIds.Contains(id))
        {
            // Editor-owned form message: TRN005 is reserved for an empty group or an unknown member.
            StatusMessage = "The group already contains this state change; membership is an ordered set.";
            return false;
        }

        if (project.Find(id) is null)
        {
            StatusMessage = "TRN005: the referenced state change does not exist.";
            return false;
        }

        memberIds.Insert(Math.Clamp(index, 0, memberIds.Count), id);
        StatusMessage = null;
        HasUncommittedChanges = true;
        RefreshMembers();
        RecomputeMembership();
        return true;
    }

    /// <summary>
    /// Removes a member by id.
    /// </summary>
    /// <param name="id">The state-change id.</param>
    /// <returns><see langword="true"/> when the member was removed.</returns>
    public bool RemoveMember(StateChangeId id)
    {
        if (!memberIds.Remove(id))
        {
            return false;
        }

        StatusMessage = null;
        HasUncommittedChanges = true;
        RefreshMembers();
        RecomputeMembership();
        return true;
    }

    /// <summary>
    /// Moves a member within the ordered list.
    /// </summary>
    /// <param name="fromIndex">The source index.</param>
    /// <param name="toIndex">The target index.</param>
    /// <returns><see langword="true"/> when the member moved.</returns>
    public bool MoveMember(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= memberIds.Count || toIndex < 0 || toIndex >= memberIds.Count)
        {
            return false;
        }

        if (fromIndex == toIndex)
        {
            return true;
        }

        var id = memberIds[fromIndex];
        memberIds.RemoveAt(fromIndex);
        memberIds.Insert(toIndex, id);
        HasUncommittedChanges = true;
        RefreshMembers();
        return true;
    }

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot) =>
        CanApply
            ? editor.UpdateStateChangeGroup(
                projectSnapshot,
                new StateChangeGroup(StateChangeGroupId.Create(ObjectId), Name, [.. memberIds]))
            : NoOp(projectSnapshot);

    /// <inheritdoc />
    protected override void RevertCore()
    {
        var group = Coordinator?.Document.Project.Find(StateChangeGroupId.Create(ObjectId));
        if (group is null)
        {
            return;
        }

        project = Coordinator!.Document.Project;
        name = group.Name;
        memberIds.Clear();
        if (!group.StateChangeIds.IsDefault)
        {
            memberIds.AddRange(group.StateChangeIds);
        }

        StatusMessage = null;
        OnPropertyChanged(nameof(Name));
        RefreshOptionsCore(project);
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot)
    {
        project = projectSnapshot;
        RefreshProjectStateChanges();
        RefreshMembers();
        NameError = ValidateName();
        RecomputeMembership();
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

    private void AddSelectedMember()
    {
        if (SelectedProjectStateChange is { } choice)
        {
            AddMember(choice.Id);
        }
    }

    private void RemoveSelectedMember()
    {
        if (SelectedMember is { } member && RemoveMember(member.Id))
        {
            SelectedMember = Members.Count > 0 ? Members[0] : null;
        }
    }

    private bool CanMoveSelected(int delta)
    {
        if (SelectedMember is null)
        {
            return false;
        }

        var index = memberIds.IndexOf(SelectedMember.Id);
        var target = index + delta;
        return index >= 0 && target >= 0 && target < memberIds.Count;
    }

    private void MoveSelectedMember(int delta)
    {
        if (SelectedMember is not { } member)
        {
            return;
        }

        var index = memberIds.IndexOf(member.Id);
        if (MoveMember(index, index + delta))
        {
            SelectedMember = Members.FirstOrDefault(candidate => candidate.Id == member.Id);
        }
    }

    private void RefreshProjectStateChanges()
    {
        var selected = SelectedProjectStateChange?.Id;
        ProjectStateChanges.Clear();
        if (!project.StateChanges.IsDefault)
        {
            foreach (var stateChange in project.StateChanges)
            {
                ProjectStateChanges.Add(
                    new StateChangeChoiceViewModel(
                        stateChange.Id,
                        StateChangeEditorViewModel.ParticleText(project, stateChange.DonorParticleId)
                            + " → "
                            + StateChangeEditorViewModel.ParticleText(project, stateChange.AcceptorParticleId)
                            + $" [{stateChange.Name}]",
                        memberIds.Contains(stateChange.Id)));
            }
        }

        SelectedProjectStateChange = selected is { } id
            ? ProjectStateChanges.FirstOrDefault(choice => choice.Id == id)
            : ProjectStateChanges.FirstOrDefault(static choice => !choice.IsMember);
    }

    private void RefreshMembers()
    {
        var selected = SelectedMember?.Id;
        Members.Clear();
        foreach (var id in memberIds)
        {
            var stateChange = project.Find(id);
            Members.Add(
                new StateChangeMemberViewModel(
                    id,
                    stateChange is null
                        ? id.Value.ToString("D", CultureInfo.InvariantCulture)
                        : $"{stateChange.Name} ({StateChangeEditorViewModel.ParticleText(project, stateChange.DonorParticleId)} → {StateChangeEditorViewModel.ParticleText(project, stateChange.AcceptorParticleId)})",
                    stateChange is null));
        }

        SelectedMember = selected is { } selectedId
            ? Members.FirstOrDefault(member => member.Id == selectedId) ?? Members.FirstOrDefault()
            : Members.FirstOrDefault();
        OnPropertyChanged(nameof(MemberCount));
        NotifyCanApplyChanged();
    }

    private void RecomputeMembership()
    {
        if (memberIds.Count == 0)
        {
            MembershipError = "TRN005: a state-change group must contain at least one state change.";
            NotifyCanApplyChanged();
            return;
        }

        var resolved = new List<StateChange>();
        foreach (var id in memberIds)
        {
            var stateChange = project.Find(id);
            if (stateChange is null)
            {
                MembershipError = "TRN005: the group references an unknown state change.";
                NotifyCanApplyChanged();
                return;
            }

            resolved.Add(stateChange);
        }

        var hasStableRole = false;
        var hasUnstableRole = false;
        var hasPhysicalExchange = false;
        var hasChargeStateExchange = false;
        foreach (var stateChange in resolved)
        {
            var unstableRole = stateChange.AcceptorParticleId == ParticleId.Void;
            hasStableRole |= !unstableRole;
            hasUnstableRole |= unstableRole;

            var donor = ResolveParticle(stateChange.DonorParticleId);
            var acceptor = ResolveParticle(stateChange.AcceptorParticleId);
            if (donor is null
                || acceptor is null
                || stateChange.DonorParticleId == stateChange.AcceptorParticleId)
            {
                continue;
            }

            if (string.Equals(donor.Symbol, acceptor.Symbol, StringComparison.Ordinal)
                && donor.Charge.Value != acceptor.Charge.Value)
            {
                hasChargeStateExchange = true;
            }
            else
            {
                hasPhysicalExchange = true;
            }
        }

        MembershipError = (hasPhysicalExchange && hasChargeStateExchange, hasStableRole && hasUnstableRole) switch
        {
            (true, true) =>
                "TRN006: the group mixes physical exchanges with charge-state exchanges. "
                + "TRN025: the group also mixes stable-role and unstable-role members.",
            (true, false) =>
                "TRN006: the group mixes physical exchanges with charge-state exchanges.",
            (false, true) =>
                "TRN025: the group mixes stable-role and unstable-role members.",
            _ => null,
        };
        NotifyCanApplyChanged();
    }

    private Particle? ResolveParticle(ParticleId id) =>
        id == ParticleId.Void ? Particle.Void : project.Find(id);

    private string? ValidateName()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "TRN017: a state-change-group name must not be empty.";
        }

        var duplicate = !project.StateChangeGroups.IsDefault
            && project.StateChangeGroups.Any(candidate =>
                candidate.Id.Value != ObjectId
                && string.Equals(candidate.Name, Name, StringComparison.OrdinalIgnoreCase));
        return duplicate
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"TRN017: the state-change-group name '{Name}' is already used.")
            : null;
    }

    private void ConfirmCascade()
    {
        if (!HasPendingCascade)
        {
            return;
        }

        var result = CommitOperation(
            "Remove state-change group and dependents",
            (editor, projectSnapshot) => editor.RemoveStateChangeGroup(
                projectSnapshot,
                StateChangeGroupId.Create(ObjectId),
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
                ModelObjectRef.StateChangeGroup(StateChangeGroupId.Create(ObjectId)));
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

        var chains = entries.Count(static entry => entry.Kind == ModelUsageKind.TransitionChain);
        var transitions = entries.Count(static entry => entry.Kind == ModelUsageKind.Transition);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Removing this group also removes {chains} chain(s) and {transitions} transition(s): "
            + $"{string.Join(", ", entries.Select(static entry => entry.DisplayName))}.");
    }

    private static ProjectEditResult NoOp(ProjectModel project) => new(project, null, []);
}
