// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;

/// <summary>
/// One project state change offered as a group member source.
/// </summary>
/// <param name="Id">The state-change id.</param>
/// <param name="DisplayName">The display text.</param>
/// <param name="IsMember">Whether the current group already contains the state change.</param>
internal sealed record StateChangeChoiceViewModel(
    StateChangeId Id,
    string DisplayName,
    bool IsMember = false);
