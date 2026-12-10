// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// One ordered chain-position card. The group reference is editable; the role label and the reorder lock are
/// derived from the pattern and index, never from a user field.
/// </summary>
internal sealed class ChainPositionViewModel : ObservableObject
{
    private int index;
    private string roleLabel;
    private bool isSelected;
    private bool isFixed;

    /// <summary>
    /// Initializes a position card.
    /// </summary>
    /// <param name="index">The zero-based display index.</param>
    /// <param name="roleLabel">The derived role label.</param>
    /// <param name="groupId">The referenced group, or null for an unresolved position.</param>
    /// <param name="groups">The available state-change groups.</param>
    /// <param name="isFixed">Whether the pattern fixes this position's order.</param>
    /// <param name="changed">The callback for a group-selection change.</param>
    public ChainPositionViewModel(
        int index,
        string roleLabel,
        StateChangeGroupId? groupId,
        IReadOnlyList<StateChangeGroup> groups,
        bool isFixed,
        Action? changed)
    {
        this.index = index;
        this.roleLabel = roleLabel;
        this.isFixed = isFixed;
        GroupPicker = new ReferencePickerViewModel<StateChangeGroupId>("Select a state-change group");
        GroupPicker.SetOptions(groups.Select(static group =>
            new ReferenceOption<StateChangeGroupId>(group.Id, group.Name)));
        if (groupId is { } id)
        {
            GroupPicker.Selected = GroupPicker.FilteredOptions.FirstOrDefault(option => option.Value == id);
        }

        GroupPicker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ReferencePickerViewModel<StateChangeGroupId>.Selected))
            {
                changed?.Invoke();
            }
        };
    }

    /// <summary>Gets or sets the zero-based display index.</summary>
    public int Index
    {
        get => index;
        set => SetProperty(ref index, value);
    }

    /// <summary>Gets the derived role label.</summary>
    public string RoleLabel
    {
        get => roleLabel;
        private set => SetProperty(ref roleLabel, value);
    }

    /// <summary>Gets the group picker.</summary>
    public ReferencePickerViewModel<StateChangeGroupId> GroupPicker { get; }

    /// <summary>Gets or sets a value indicating whether this card is selected.</summary>
    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    /// <summary>Gets a value indicating whether the pattern fixes this card's order.</summary>
    public bool IsFixed
    {
        get => isFixed;
        private set => SetProperty(ref isFixed, value);
    }

    /// <summary>
    /// Sets the derived role and the pattern reorder lock.
    /// </summary>
    /// <param name="role">The derived role label.</param>
    /// <param name="fixedPosition">Whether the pattern fixes the position order.</param>
    public void UpdateRole(string role, bool fixedPosition)
    {
        RoleLabel = role;
        IsFixed = fixedPosition;
    }
}
