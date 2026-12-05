// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;

/// <summary>
/// One selectable state change in the "make group from selection" panel.
/// </summary>
internal sealed partial class StateChangeSelectionViewModel : ObservableObject
{
    /// <summary>
    /// Initializes a selection row.
    /// </summary>
    /// <param name="id">The state-change id.</param>
    /// <param name="displayName">The display text.</param>
    public StateChangeSelectionViewModel(StateChangeId id, string displayName)
    {
        Id = id;
        DisplayName = displayName;
    }

    /// <summary>
    /// Gets the state-change id.
    /// </summary>
    public StateChangeId Id { get; }

    /// <summary>
    /// Gets the display text.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Gets or sets a value indicating whether this row is part of the new group.
    /// </summary>
    [ObservableProperty]
    private bool isSelected;
}
