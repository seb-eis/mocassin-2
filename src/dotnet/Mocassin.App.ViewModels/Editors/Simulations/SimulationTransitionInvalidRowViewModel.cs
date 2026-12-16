// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Simulations;

/// <summary>
/// One loaded invalid transition reference shown in the invalid-assignment sub-list.
/// </summary>
internal sealed record SimulationTransitionInvalidRowViewModel(
    TransitionRef Reference,
    string Label,
    string Code,
    string Message,
    bool IsDuplicate = false);
