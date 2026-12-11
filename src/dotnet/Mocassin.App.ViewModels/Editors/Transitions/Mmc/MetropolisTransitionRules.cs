// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Mmc;

/// <summary>
/// The MMC chain rules the editor mirrors from the Core and Symmetry validators.
/// </summary>
internal static class MetropolisTransitionRules
{
    /// <summary>
    /// Gets whether a chain is Metropolis-compatible: Metropolis2 or a two-position Custom.
    /// </summary>
    /// <param name="chain">The chain, or null.</param>
    /// <returns><see langword="true"/> when the chain can host a Metropolis transition.</returns>
    public static bool IsMetropolisCompatible(TransitionChain? chain) =>
        TransitionPatternRules.IsMetropolisCompatible(chain);

    /// <summary>
    /// Gets whether the pattern requires an explicit reverse link.
    /// </summary>
    /// <param name="chain">The chain, or null.</param>
    /// <returns><see langword="true"/> when the pattern is complex.</returns>
    public static bool IsComplex(TransitionChain? chain) => TransitionPatternRules.IsComplex(chain);
}
