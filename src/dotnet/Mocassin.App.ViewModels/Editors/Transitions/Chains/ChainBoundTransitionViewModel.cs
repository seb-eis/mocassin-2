// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// One bound KMC or MMC transition offered by the chain matrix preview.
/// </summary>
/// <param name="Reference">The typed transition reference.</param>
/// <param name="Name">The authored transition name.</param>
/// <param name="Kind">The transition kind.</param>
internal sealed record ChainBoundTransitionViewModel(
    TransitionRef Reference,
    string Name,
    TransitionKind Kind)
{
    /// <summary>Gets the picker label.</summary>
    public string DisplayName => $"{Name} ({(Kind == TransitionKind.Kinetic ? "KMC" : "MMC")})";
}
