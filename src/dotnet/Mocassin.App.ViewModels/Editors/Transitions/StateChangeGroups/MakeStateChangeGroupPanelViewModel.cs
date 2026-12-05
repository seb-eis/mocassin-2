// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Transitions.StateChanges;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;

/// <summary>
/// The inline "make group from selection" panel. The name and the checked state changes are assembled into one
/// <c>ProjectEditor.MakeStateChangeGroup</c> call and one undo entry; no modal dialog is required.
/// </summary>
internal sealed partial class MakeStateChangeGroupPanelViewModel : ObservableObject
{
    private readonly Func<string> nextName;
    private readonly Func<string, IReadOnlyList<Guid>, string?> makeGroup;
    private readonly Func<bool> canEdit;

    [ObservableProperty]
    private string name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? error;

    /// <summary>
    /// Initializes the panel.
    /// </summary>
    /// <param name="nextName">Supplies the next unique default name.</param>
    /// <param name="makeGroup">Creates the group and returns an error message, or <see langword="null"/> on success.</param>
    /// <param name="canEdit">The optional read-only guard.</param>
    public MakeStateChangeGroupPanelViewModel(
        Func<string> nextName,
        Func<string, IReadOnlyList<Guid>, string?> makeGroup,
        Func<bool>? canEdit = null)
    {
        this.nextName = nextName ?? throw new ArgumentNullException(nameof(nextName));
        this.makeGroup = makeGroup ?? throw new ArgumentNullException(nameof(makeGroup));
        this.canEdit = canEdit ?? (static () => true);
        MakeGroupCommand = new RelayCommand(MakeGroup, () => CanEdit);
        name = nextName();
    }

    /// <summary>
    /// Gets a value indicating whether the panel accepts input.
    /// </summary>
    public bool CanEdit => canEdit();

    /// <summary>
    /// Gets the selectable state changes.
    /// </summary>
    public ObservableCollection<StateChangeSelectionViewModel> StateChanges { get; } = [];

    /// <summary>
    /// Gets a value indicating whether the panel has an error.
    /// </summary>
    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    /// <summary>
    /// Gets the command that creates the group.
    /// </summary>
    public IRelayCommand MakeGroupCommand { get; }

    /// <summary>
    /// Rebuilds the selectable state changes from a project snapshot, keeping the checked ids that still exist.
    /// </summary>
    /// <param name="project">The current project.</param>
    public void Refresh(ProjectModel project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var selected = StateChanges
            .Where(static selection => selection.IsSelected)
            .Select(static selection => selection.Id)
            .ToImmutableHashSet();
        StateChanges.Clear();
        if (project.StateChanges.IsDefault)
        {
            return;
        }

        foreach (var stateChange in project.StateChanges)
        {
            StateChanges.Add(
                new StateChangeSelectionViewModel(
                    stateChange.Id,
                    $"{stateChange.Name} ({StateChangeEditorViewModel.ParticleText(project, stateChange.DonorParticleId)} → {StateChangeEditorViewModel.ParticleText(project, stateChange.AcceptorParticleId)})")
                {
                    IsSelected = selected.Contains(stateChange.Id),
                });
        }
    }

    private void MakeGroup()
    {
        var ids = StateChanges
            .Where(static selection => selection.IsSelected)
            .Select(static selection => selection.Id.Value)
            .ToArray();
        Error = makeGroup(Name, ids);
        if (Error is null)
        {
            Name = nextName();
            foreach (var selection in StateChanges)
            {
                selection.IsSelected = false;
            }
        }
    }
}
