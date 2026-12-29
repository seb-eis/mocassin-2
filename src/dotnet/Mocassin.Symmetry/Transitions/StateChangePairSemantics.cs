// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.Symmetry.Transitions;

/// <summary>
/// Resolves the ordered stable-position directions represented by a state-change group.
/// </summary>
/// <remarks>
/// A stable state change is an interchangeable particle pair, so an authored <c>[D, A]</c> yields both
/// <c>D -&gt; A</c> and <c>A -&gt; D</c> unless the chain already authors the reverse direction as a separate
/// state change. Void pairs and self pairs are never mirrored. Unstable <c>[D, void]</c> pairs are owned by the
/// unstable-position rule and are not resolved by this helper.
/// </remarks>
internal static class StateChangePairSemantics
{
    /// <summary>
    /// One directed stable-position outcome.
    /// </summary>
    /// <param name="StartParticleId">The particle occupying S0.</param>
    /// <param name="EndParticleId">The particle occupying S2.</param>
    internal readonly record struct StateChangeDirection(ParticleId StartParticleId, ParticleId EndParticleId);

    /// <summary>
    /// Gets the distinct ordered directions available at a stable position for the supplied group.
    /// </summary>
    /// <param name="query">The transition-model query used to resolve the chain and its state changes.</param>
    /// <param name="chain">The owning chain whose explicitly authored reverse pairs are recognized.</param>
    /// <param name="group">The stable-role group at the position.</param>
    /// <returns>The directed options in authored order followed by generated reverses.</returns>
    internal static ImmutableArray<StateChangeDirection> GetStableDirections(
        ITransitionQuery query,
        TransitionChain chain,
        StateChangeGroup group)
    {
        var explicitDirections = CollectChainDirections(query, chain);
        var result = ImmutableArray.CreateBuilder<StateChangeDirection>();
        var seen = new HashSet<(Guid Start, Guid End)>();
        foreach (var stateChangeId in group.StateChangeIds.IsDefault ? [] : group.StateChangeIds)
        {
            var stateChange = query.Find(stateChangeId);
            if (stateChange is null)
            {
                continue;
            }

            AddDirection(stateChange.DonorParticleId, stateChange.AcceptorParticleId);
            if (ShouldMirror(stateChange, explicitDirections))
            {
                AddDirection(stateChange.AcceptorParticleId, stateChange.DonorParticleId);
            }
        }

        return result.ToImmutable();

        void AddDirection(ParticleId start, ParticleId end)
        {
            if (seen.Add((start.Value, end.Value)))
            {
                result.Add(new StateChangeDirection(start, end));
            }
        }
    }

    private static HashSet<(Guid Start, Guid End)> CollectChainDirections(
        ITransitionQuery query,
        TransitionChain chain)
    {
        var result = new HashSet<(Guid Start, Guid End)>();
        foreach (var groupId in chain.GroupIds.IsDefault ? [] : chain.GroupIds)
        {
            var group = query.Find(groupId);
            if (group is null || group.StateChangeIds.IsDefault)
            {
                continue;
            }

            foreach (var stateChangeId in group.StateChangeIds)
            {
                var stateChange = query.Find(stateChangeId);
                if (stateChange is null
                    || stateChange.DonorParticleId == stateChange.AcceptorParticleId
                    || stateChange.DonorParticleId == ParticleId.Void
                    || stateChange.AcceptorParticleId == ParticleId.Void)
                {
                    continue;
                }

                result.Add((stateChange.DonorParticleId.Value, stateChange.AcceptorParticleId.Value));
            }
        }

        return result;
    }

    private static bool ShouldMirror(
        StateChange stateChange,
        HashSet<(Guid Start, Guid End)> explicitDirections)
    {
        if (stateChange.DonorParticleId == stateChange.AcceptorParticleId)
        {
            return false;
        }

        if (stateChange.DonorParticleId == ParticleId.Void || stateChange.AcceptorParticleId == ParticleId.Void)
        {
            return false;
        }

        return !explicitDirections.Contains((stateChange.AcceptorParticleId.Value, stateChange.DonorParticleId.Value));
    }
}
