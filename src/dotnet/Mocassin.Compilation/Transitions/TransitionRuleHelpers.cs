// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Mocassin.Compilation.Context;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Geometry;

namespace Mocassin.Compilation.Transitions;

/// <summary>
/// Pure helpers shared by transition direction and rule compilation.
/// </summary>
internal static class TransitionRuleHelpers
{
    internal const string DirectionDomain = "mocassin/jump-direction/v1";
    internal const string RuleDomain = "mocassin/rule-geometry-id/v1";
    internal const double ChargeTolerance = 1e-9;

    internal static bool MassConserved(CompilationContext context, int[] state0, int[] state2)
    {
        var left = new Dictionary<string, int>(StringComparer.Ordinal);
        var right = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var node = 0; node < state0.Length; node++)
        {
            if (state0[node] != 0)
            {
                var symbol = context.Particles!.Particles[state0[node]].Symbol;
                left[symbol] = left.GetValueOrDefault(symbol) + 1;
            }

            if (state2[node] != 0)
            {
                var symbol = context.Particles!.Particles[state2[node]].Symbol;
                right[symbol] = right.GetValueOrDefault(symbol) + 1;
            }
        }

        return left.Count == right.Count
            && left.All(pair => right.TryGetValue(pair.Key, out var count) && count == pair.Value);
    }

    internal static bool ChargeConserved(CompilationContext context, int[] state0, int[] state2)
    {
        var left = state0.Where(static particle => particle != 0)
            .Sum(particle => context.Particles!.Particles[particle].ChargeElementary);
        var right = state2.Where(static particle => particle != 0)
            .Sum(particle => context.Particles!.Particles[particle].ChargeElementary);
        return Math.Abs(left - right) <= ChargeTolerance;
    }

    internal static (Fractional3[] Movement, Cartesian3 ChargeTransportVector)? ComputeTransport(
        CompilationContext context,
        DirectionDraft direction,
        int[] state0,
        int[] state2)
    {
        var movement = new Fractional3[direction.Absolute.Length];
        // The field contribution is the difference of the charge-weighted endpoint moments:
        //   sum(q(S2) * x(S2)) - sum(q(S0) * x(S0))
        // over the fixed path nodes. It is independent of how equal particles are paired and
        // therefore also covers charge-state changes such as A- -> A and S1-only carriers.
        var vector = new Cartesian3(0.0, 0.0, 0.0);
        for (var node = 0; node < state0.Length; node++)
        {
            var charge0 = Charge(context, state0[node]);
            var charge2 = Charge(context, state2[node]);
            if (charge0 == charge2)
            {
                continue;
            }

            var position = context.Cell!.ToCartesian(context.Encoder!.Decode(direction.Absolute[node]));
            var deltaCharge = charge2 - charge0;
            vector = new Cartesian3(
                vector.X + (deltaCharge * position.X),
                vector.Y + (deltaCharge * position.Y),
                vector.Z + (deltaCharge * position.Z));
        }

        // Movement follows species flow in path order. Different charge states of one symbol are
        // paired together, so a chemically unchanged spectator site still moves physically.
        var symbols = context.Particles!.Particles
            .Skip(1)
            .Select(static particle => particle.Symbol)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        foreach (var symbol in symbols)
        {
            var from = state0
                .Select((value, node) => (value, node))
                .Where(entry => string.Equals(Symbol(context, entry.value), symbol, StringComparison.Ordinal))
                .Select(static entry => entry.node)
                .ToArray();
            var to = state2
                .Select((value, node) => (value, node))
                .Where(entry => string.Equals(Symbol(context, entry.value), symbol, StringComparison.Ordinal))
                .Select(static entry => entry.node)
                .ToArray();
            if (from.Length != to.Length)
            {
                continue;
            }

            for (var index = 0; index < from.Length; index++)
            {
                var sourceNode = from[index];
                var targetNode = to[index];
                if (sourceNode == targetNode)
                {
                    continue;
                }

                var source = context.Encoder!.Decode(direction.Absolute[sourceNode]);
                var target = context.Encoder.Decode(direction.Absolute[targetNode]);
                movement[sourceNode] = new Fractional3(
                    target.A - source.A,
                    target.B - source.B,
                    target.C - source.C);
            }
        }

        return (movement, vector);
    }

    internal static double Charge(CompilationContext context, int particle) =>
        particle == 0 ? 0.0 : context.Particles!.Particles[particle].ChargeElementary;

    internal static string? Symbol(CompilationContext context, int particle) =>
        particle == 0 ? null : context.Particles!.Particles[particle].Symbol;

    internal static Cartesian3 SumMovement(CellGeometry cell, ImmutableArray<Fractional3> movement)
    {
        var x = 0.0;
        var y = 0.0;
        var z = 0.0;
        foreach (var value in movement)
        {
            var cartesian = cell.ToCartesian(value);
            x += cartesian.X;
            y += cartesian.Y;
            z += cartesian.Z;
        }

        return new Cartesian3(x, y, z);
    }

    internal static string ComputeDirectionId(DirectionDraft draft)
    {
        var builder = new StringBuilder(DirectionDomain)
            .Append('|')
            .Append(draft.Transition.Kind.ToString())
            .Append('|')
            .Append(draft.Transition.Id.ToString("D", CultureInfo.InvariantCulture));
        AppendPath(builder, draft.Relative);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    internal static string ComputeRuleGeometryId(RuleOutcome outcome, DirectionDraft direction)
    {
        var builder = new StringBuilder(RuleDomain)
            .Append('|')
            .Append(direction.Transition.Kind.ToString())
            .Append('|')
            .Append(direction.Transition.Id.ToString("D", CultureInfo.InvariantCulture))
            .Append('|')
            .Append(direction.Chain.Pattern.ToString())
            .Append('|')
            .Append(direction.Key)
            .Append('|')
            .Append(outcome.State0.ToString(CultureInfo.InvariantCulture))
            .Append('|')
            .Append(outcome.State1.ToString(CultureInfo.InvariantCulture))
            .Append('|')
            .Append(outcome.State2.ToString(CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    internal static string ComputeRuleGeometryId(RuleDraft rule, DirectionDraft direction) =>
        ComputeRuleGeometryId(
            new RuleOutcome(
                rule.State0,
                rule.State1,
                rule.State2,
                rule.Movement,
                rule.ChargeTransportVector,
                rule.MobileTrackerOrder,
                rule.IsInverse),
            direction);

    /// <summary>
    /// Computes the mobile-tracker identity transfer from the chain's dynamic connectors, matching the original
    /// <c>TrackerOrderCode</c> movement-pair permutation.
    /// </summary>
    /// <param name="context">The compilation context with the authored state-change groups.</param>
    /// <param name="direction">The compiled direction whose chain linkers and sense select the permutation.</param>
    /// <returns>
    /// A permutation where entry <c>i</c> is the destination path node that receives the pre-state identity of
    /// path node <c>i</c>. Auto-generated inverse directions use the reversed movement-pair list.
    /// </returns>
    internal static ImmutableArray<byte> ComputeMobileTrackerOrder(
        CompilationContext context,
        DirectionDraft direction)
    {
        var length = direction.Absolute.Length;
        var chain = direction.Chain;
        var groupIds = chain.GroupIds.IsDefault ? [] : chain.GroupIds;
        var linkers = chain.Linkers.IsDefault ? [] : chain.Linkers;
        var order = new byte[length];
        for (var node = 0; node < length; node++)
        {
            order[node] = (byte)node;
        }

        if (groupIds.Length != length || linkers.Length + 1 != length)
        {
            throw new InvalidOperationException(
                "The transition chain group and linker counts do not match the compiled path length.");
        }

        var pairs = new List<(int Left, int Right)>();
        for (var index = 0; index < linkers.Length; index++)
        {
            if (linkers[index] != TransitionLinker.Dynamic)
            {
                continue;
            }

            var source = index;
            while (index + 1 < groupIds.Length && IsUnstablePositionGroup(context, groupIds[index + 1]))
            {
                index++;
            }

            if (index + 1 >= groupIds.Length)
            {
                break;
            }

            pairs.Add((source, index + 1));
        }

        if (direction.IsInverse)
        {
            pairs.Reverse();
        }

        // The original CreateEndIndexingDeltas swaps the result entries at the connector-pair endpoints in
        // order; the final order code is that result directly (the delta subtraction is cancelled on encoding).
        foreach (var (left, right) in pairs)
        {
            (order[left], order[right]) = (order[right], order[left]);
        }

        return [.. order];
    }

    private static bool IsUnstablePositionGroup(
        CompilationContext context,
        StateChangeGroupId groupId)
    {
        var group = context.Project.Find(groupId);
        if (group is null || group.StateChangeIds.IsDefaultOrEmpty)
        {
            return false;
        }

        foreach (var stateChangeId in group.StateChangeIds)
        {
            var stateChange = context.Project.Find(stateChangeId);
            if (stateChange is not null && stateChange.AcceptorParticleId == ParticleId.Void)
            {
                return true;
            }
        }

        return false;
    }

    internal static void AppendPath(StringBuilder builder, Vector4I[] relative)
    {
        foreach (var encoding in relative)
        {
            builder.Append('|')
                .Append(encoding.A.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(encoding.B.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(encoding.C.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(encoding.P.ToString(CultureInfo.InvariantCulture));
        }
    }

    internal static string DirectionKey(int collectionIndex, Vector4I[] relative, bool isInverse)
    {
        var builder = new StringBuilder(isInverse ? "i" : "f")
            .Append(collectionIndex)
            .Append('|');
        AppendPath(builder, relative);
        return builder.ToString();
    }

    internal static ulong EncodeState(int[] state)
    {
        ulong code = 0;
        for (var node = 0; node < state.Length; node++)
        {
            code |= (ulong)state[node] << (6 * node);
        }

        return code;
    }

    internal static int[] DecodeState(ulong code, int nodeCount)
    {
        var state = new int[nodeCount];
        for (var node = 0; node < nodeCount; node++)
        {
            state[node] = (int)((code >> (6 * node)) & 63);
        }

        return state;
    }

    internal static int CompareDrafts(DirectionDraft left, DirectionDraft right)
    {
        var comparison = left.CollectionIndex.CompareTo(right.CollectionIndex);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = string.CompareOrdinal(left.Key, right.Key);
        if (comparison != 0)
        {
            return comparison;
        }

        return left.StartP.CompareTo(right.StartP);
    }

}
