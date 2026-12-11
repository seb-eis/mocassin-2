// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions;

/// <summary>
/// Pattern compatibility and complexity rules shared by the KMC and MMC editors. These mirror the Core and
/// Symmetry validators; they never decide scientific behaviour.
/// </summary>
internal static class TransitionPatternRules
{
    /// <summary>
    /// Gets whether a chain is Metropolis-compatible: Metropolis2 or a two-position Custom.
    /// </summary>
    /// <param name="chain">The chain, or null.</param>
    /// <returns><see langword="true"/> when the chain can host a Metropolis transition.</returns>
    public static bool IsMetropolisCompatible(TransitionChain? chain) =>
        chain is not null
        && (chain.Pattern == TransitionPattern.Metropolis2 ||
            (chain.Pattern == TransitionPattern.Custom &&
             !chain.GroupIds.IsDefault &&
             chain.GroupIds.Length == 2));

    /// <summary>
    /// Gets whether a chain is kinetic-compatible: not Metropolis2 and not a two-position Custom.
    /// </summary>
    /// <param name="chain">The chain, or null.</param>
    /// <returns><see langword="true"/> when the chain can host a kinetic transition.</returns>
    public static bool IsKineticCompatible(TransitionChain? chain) => chain is not null && !IsMetropolisCompatible(chain);

    /// <summary>
    /// Gets whether a pattern requires an explicit reverse link under the Core complex-pattern rule.
    /// </summary>
    /// <param name="chain">The chain, or null.</param>
    /// <returns><see langword="true"/> when the pattern is complex.</returns>
    public static bool IsComplex(TransitionChain? chain) =>
        chain is not null
        && chain.Pattern is TransitionPattern.Interstitialcy5
            or TransitionPattern.Interstitialcy7
            or TransitionPattern.Vehicle5
            or TransitionPattern.Vehicle6
            or TransitionPattern.Custom;
}
