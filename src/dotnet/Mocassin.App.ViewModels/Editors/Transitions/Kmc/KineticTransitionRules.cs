// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// The definition-level KMC rules the editor mirrors from the Core and Symmetry validators. It never derives
/// symmetry or matrix data.
/// </summary>
internal static class KineticTransitionRules
{
    /// <summary>
    /// Gets whether a chain can be used by a kinetic transition: not Metropolis2 and not a two-position Custom.
    /// </summary>
    /// <param name="chain">The chain, or null when the reference is unresolved.</param>
    /// <returns><see langword="true"/> when the chain is kinetic-compatible.</returns>
    public static bool IsKineticCompatible(TransitionChain? chain) =>
        chain is not null
        && chain.Pattern != TransitionPattern.Metropolis2
        && !(chain.Pattern == TransitionPattern.Custom &&
             !chain.GroupIds.IsDefault &&
             chain.GroupIds.Length == 2);

    /// <summary>
    /// Gets whether a pattern is complex for the explicit-reverse requirement.
    /// </summary>
    /// <param name="chain">The chain, or null.</param>
    /// <returns><see langword="true"/> when the pattern requires an explicit reverse.</returns>
    public static bool IsComplex(TransitionChain? chain) =>
        chain is not null
        && chain.Pattern is TransitionPattern.Interstitialcy5
            or TransitionPattern.Interstitialcy7
            or TransitionPattern.Vehicle5
            or TransitionPattern.Vehicle6
            or TransitionPattern.Custom;

    /// <summary>
    /// Formats a stability sequence as a non-colour summary.
    /// </summary>
    /// <param name="positions">The resolved positions in path order.</param>
    /// <returns>The summary, or an em dash when nothing resolved.</returns>
    public static string StabilitySummary(ImmutableArray<ResolvedPathPosition> positions)
    {
        if (positions.IsDefaultOrEmpty)
        {
            return "—";
        }

        return string.Join(
            " ",
            positions.Select(static position => position.Stability == SiteStability.Unstable ? "U" : "S"));
    }

    /// <summary>
    /// Formats a stability value as a glyph. The word is always shown beside it.
    /// </summary>
    /// <param name="stability">The stability.</param>
    /// <returns>The glyph.</returns>
    public static string Glyph(SiteStability stability) =>
        stability == SiteStability.Unstable ? "◆" : "●";

    /// <summary>
    /// Formats a stability value as a word.
    /// </summary>
    /// <param name="stability">The stability.</param>
    /// <returns>The word.</returns>
    public static string Word(SiteStability stability) =>
        stability == SiteStability.Unstable ? "unstable" : "stable";

    /// <summary>
    /// Formats a fractional component for an expression field.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The invariant text.</returns>
    public static string Format(double value) =>
        value.ToString("0.############", CultureInfo.InvariantCulture);
}
