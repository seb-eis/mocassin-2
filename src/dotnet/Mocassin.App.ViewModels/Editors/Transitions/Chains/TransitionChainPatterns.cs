// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// The fixed shape of one transition pattern: the required position count, the linker sequence, the built-in
/// stability sequence, and the derived automatic-inverse rule. The tables mirror the model validator.
/// </summary>
internal static class TransitionChainPatterns
{
    /// <summary>
    /// Gets the required position count, or <see langword="null"/> for <see cref="TransitionPattern.Custom"/>.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The fixed position count, or null.</returns>
    public static int? PositionCount(TransitionPattern pattern) => pattern switch
    {
        TransitionPattern.Metropolis2 => 2,
        TransitionPattern.Migration3 => 3,
        TransitionPattern.Interstitialcy5 => 5,
        TransitionPattern.Interstitialcy7 => 7,
        TransitionPattern.Vehicle5 => 5,
        TransitionPattern.Vehicle6 => 6,
        TransitionPattern.Custom => null,
        _ => null,
    };

    /// <summary>
    /// Gets the fixed linker sequence, or an empty array for <see cref="TransitionPattern.Custom"/>.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The linker sequence.</returns>
    public static ImmutableArray<TransitionLinker> Linkers(TransitionPattern pattern) => pattern switch
    {
        TransitionPattern.Metropolis2 => [TransitionLinker.Dynamic],
        TransitionPattern.Migration3 => [TransitionLinker.Dynamic, TransitionLinker.Dynamic],
        TransitionPattern.Interstitialcy5 =>
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic, TransitionLinker.Dynamic, TransitionLinker.Dynamic],
        TransitionPattern.Interstitialcy7 =>
        [
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
        ],
        TransitionPattern.Vehicle5 =>
            [TransitionLinker.Dynamic, TransitionLinker.Static, TransitionLinker.Static, TransitionLinker.Dynamic],
        TransitionPattern.Vehicle6 =>
        [
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Static,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
        ],
        _ => [],
    };

    /// <summary>
    /// Gets the fixed stability sequence, where <see langword="true"/> is unstable. Custom has no fixed sequence.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The stability flags in position order.</returns>
    public static ImmutableArray<bool> UnstablePositions(TransitionPattern pattern) => pattern switch
    {
        TransitionPattern.Metropolis2 => [false, false],
        TransitionPattern.Migration3 => [false, true, false],
        TransitionPattern.Interstitialcy5 => [false, true, false, true, false],
        TransitionPattern.Interstitialcy7 => [false, true, false, true, false, true, false],
        TransitionPattern.Vehicle5 => [false, false, true, false, false],
        TransitionPattern.Vehicle6 => [false, true, false, false, true, false],
        _ => [],
    };

    /// <summary>
    /// Gets whether the pattern derives an automatic inverse. Only Metropolis2 and Migration3 do.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns><see langword="true"/> when the pattern derives an inverse.</returns>
    public static bool GeneratesReverse(TransitionPattern pattern) =>
        pattern is TransitionPattern.Metropolis2 or TransitionPattern.Migration3;

    /// <summary>
    /// Gets the derived role label for one position.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="index">The zero-based position index.</param>
    /// <param name="count">The current card count.</param>
    /// <returns>The role label.</returns>
    public static string Role(TransitionPattern pattern, int index, int count)
    {
        if (pattern == TransitionPattern.Custom)
        {
            return "custom position";
        }

        var unstable = UnstablePositions(pattern);
        if (index >= 0 && index < unstable.Length && unstable[index])
        {
            return "unstable";
        }

        if (index == 0)
        {
            return "start";
        }

        return index == count - 1 ? "end" : "spectator";
    }

    /// <summary>
    /// Validates a Custom linker sequence exactly like the Core validator: all-dynamic, or a non-empty dynamic
    /// prefix, a non-empty static run, and a non-empty dynamic suffix, with the single <c>D S D</c> middle rejected.
    /// </summary>
    /// <param name="positionCount">The position count.</param>
    /// <param name="linkers">The linker sequence.</param>
    /// <returns><see langword="true"/> when the sequence is valid.</returns>
    public static bool IsValidCustomSequence(int positionCount, ImmutableArray<TransitionLinker> linkers)
    {
        if (linkers.IsDefault || positionCount is < 2 or > 8 || linkers.Length != positionCount - 1)
        {
            return false;
        }

        if (linkers.All(static linker => linker == TransitionLinker.Dynamic))
        {
            return true;
        }

        if (positionCount == 2)
        {
            return false;
        }

        var index = 0;
        var dynamicPrefix = 0;
        while (index < linkers.Length && linkers[index] == TransitionLinker.Dynamic)
        {
            dynamicPrefix++;
            index++;
        }

        var staticRun = 0;
        while (index < linkers.Length && linkers[index] == TransitionLinker.Static)
        {
            staticRun++;
            index++;
        }

        var dynamicSuffix = 0;
        while (index < linkers.Length && linkers[index] == TransitionLinker.Dynamic)
        {
            dynamicSuffix++;
            index++;
        }

        return index == linkers.Length
            && dynamicPrefix > 0
            && staticRun > 0
            && dynamicSuffix > 0
            && !(dynamicPrefix == 1 && staticRun == 1 && dynamicSuffix == 1);
    }
}
