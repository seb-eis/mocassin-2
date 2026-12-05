// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;

/// <summary>
/// One ordered member of a state-change group.
/// </summary>
/// <param name="Id">The state-change id.</param>
/// <param name="DisplayName">The display text.</param>
/// <param name="IsMissing">Whether the referenced state change no longer exists.</param>
internal sealed record StateChangeMemberViewModel(
    StateChangeId Id,
    string DisplayName,
    bool IsMissing = false);
