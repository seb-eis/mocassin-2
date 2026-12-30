// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Mocassin.Compilation.Context;
using Mocassin.Core.Geometry;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Geometry;

namespace Mocassin.Compilation.Transitions;

/// <summary>
/// Pure helpers shared by transition direction and rule compilation.
/// </summary>
internal static class TransitionRuleHelpers
{
    internal const string DirectionDomain = "mocassin/jump-direction/v1";
    internal const string RuleDomain = "mocassin/rule-geometry-id/v2";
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

    /// <summary>
    /// Computes the per-node mobile identity permutation from the rule's S0-&gt;S2 endpoint state flow.
    /// </summary>
    internal static ImmutableArray<byte> ComputeMobileTrackerOrder(
        CompilationContext context,
        int[] state0,
        int[] state2)
    {
        var mobileOrder = new byte[state0.Length];
        for (var node = 0; node < mobileOrder.Length; node++)
        {
            mobileOrder[node] = (byte)node;
        }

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
                return default;
            }

            var particleIds = from
                .Select(node => state0[node])
                .Distinct()
                .ToArray();
            var exactParticleFlow = particleIds.Length == to.Select(node => state2[node]).Distinct().Count();
            if (exactParticleFlow)
            {
                foreach (var particleId in particleIds)
                {
                    var sources = from.Where(node => state0[node] == particleId).ToArray();
                    var targets = to.Where(node => state2[node] == particleId).ToArray();
                    if (sources.Length != targets.Length)
                    {
                        exactParticleFlow = false;
                        break;
                    }

                    for (var index = 0; index < sources.Length; index++)
                    {
                        mobileOrder[sources[index]] = (byte)targets[index];
                    }
                }
            }

            if (exactParticleFlow)
            {
                continue;
            }

            for (var index = 0; index < from.Length; index++)
            {
                mobileOrder[from[index]] = (byte)to[index];
            }
        }

        var fromVoid = state0
            .Select((value, node) => (value, node))
            .Where(static entry => entry.value == 0)
            .Select(static entry => entry.node)
            .ToArray();
        var toVoid = state2
            .Select((value, node) => (value, node))
            .Where(static entry => entry.value == 0)
            .Select(static entry => entry.node)
            .ToArray();
        if (fromVoid.Length != toVoid.Length)
        {
            return default;
        }

        for (var index = 0; index < fromVoid.Length; index++)
        {
            mobileOrder[fromVoid[index]] = (byte)toVoid[index];
        }

        return [.. mobileOrder];
    }

    /// <summary>
    /// Computes the rule-independent node movement mapping for one transition chain and path stability sequence.
    /// </summary>
    /// <remarks>
    /// The mapping is the authored chain's state-flow permutation when that prototype conserves the species
    /// multiset; otherwise it falls back to the original connector/stability abstract movement mapping. The
    /// returned array maps each path node to the destination node whose displacement belongs to that node's
    /// movement vector. Void nodes map to themselves.
    /// </remarks>
    internal static int[] ComputeMovementPattern(
        CompilationContext context,
        TransitionChain chain,
        SiteStability[] stability)
    {
        var prototype = TryCreatePrototypeMovementPattern(context, chain, stability);
        if (prototype is not null)
        {
            return prototype;
        }

        var abstractPattern = CreateAbstractMovementPattern(chain, stability);
        if (abstractPattern is not null)
        {
            return abstractPattern;
        }

        var identity = new int[stability.Length];
        for (var index = 0; index < identity.Length; index++)
        {
            identity[index] = index;
        }

        return identity;
    }

    private static int[]? TryCreatePrototypeMovementPattern(
        CompilationContext context,
        TransitionChain chain,
        SiteStability[] stability)
    {
        var groupIds = chain.GroupIds.IsDefault ? [] : chain.GroupIds;
        if (groupIds.Length != stability.Length)
        {
            return null;
        }

        var state0 = new int[stability.Length];
        var state2 = new int[stability.Length];
        for (var node = 0; node < stability.Length; node++)
        {
            var group = context.Project.Find(groupIds[node]);
            if (group is null || group.StateChangeIds.IsDefaultOrEmpty)
            {
                return null;
            }

            if (stability[node] == SiteStability.Unstable)
            {
                state0[node] = 0;
                state2[node] = 0;
                continue;
            }

            StateChange? first = null;
            foreach (var stateChangeId in group.StateChangeIds)
            {
                first = context.Project.Find(stateChangeId);
                if (first is not null)
                {
                    break;
                }
            }

            if (first is null
                || !context.Particles!.TryGetIndex(first.DonorParticleId, out var donor)
                || !context.Particles.TryGetIndex(first.AcceptorParticleId, out var acceptor))
            {
                return null;
            }

            state0[node] = donor;
            state2[node] = acceptor;
        }

        return TryBuildSymbolFlowPattern(context, state0, state2);
    }

    private static int[]? TryBuildSymbolFlowPattern(CompilationContext context, int[] state0, int[] state2)
    {
        var length = state0.Length;
        if (state2.Length != length)
        {
            return null;
        }

        var target = new int[length];
        for (var index = 0; index < length; index++)
        {
            target[index] = index;
        }

        var symbols = context.Particles!.Particles
            .Skip(1)
            .Select(static particle => particle.Symbol)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        foreach (var symbol in symbols)
        {
            var from = state0
                .Select((value, index) => (value, index))
                .Where(entry => string.Equals(Symbol(context, entry.value), symbol, StringComparison.Ordinal))
                .Select(static entry => entry.index)
                .ToArray();
            var to = state2
                .Select((value, index) => (value, index))
                .Where(entry => string.Equals(Symbol(context, entry.value), symbol, StringComparison.Ordinal))
                .Select(static entry => entry.index)
                .ToArray();
            if (from.Length != to.Length)
            {
                return null;
            }

            for (var index = 0; index < from.Length; index++)
            {
                target[from[index]] = to[index];
            }
        }

        return target;
    }

    private static int[]? CreateAbstractMovementPattern(TransitionChain chain, SiteStability[] stability)
    {
        var length = stability.Length;
        var connectors = chain.Linkers.IsDefault ? [] : chain.Linkers;
        if (length < 2 || connectors.Length != length - 1)
        {
            return null;
        }

        var moves = new List<int>(length);
        var cursor = 0;
        while (cursor < connectors.Length)
        {
            var sum = 0;
            while (true)
            {
                if (cursor >= connectors.Length)
                {
                    cursor++;
                    break;
                }

                var connector = connectors[cursor++];
                if (connector != TransitionLinker.Dynamic)
                {
                    break;
                }

                sum++;
                moves.Add(1);
            }

            moves.Add(-sum);
        }

        if (moves.Count != length)
        {
            return null;
        }

        for (var node = 1; node < length; node++)
        {
            if (stability[node] != SiteStability.Unstable || connectors[node - 1] != TransitionLinker.Dynamic)
            {
                continue;
            }

            moves[node - 1]++;
            moves[node] = 0;
        }

        var target = new int[length];
        var seen = new bool[length];
        for (var node = 0; node < length; node++)
        {
            var destination = node + moves[node];
            if (destination < 0 || destination >= length || seen[destination])
            {
                return null;
            }

            target[node] = destination;
            seen[destination] = true;
        }

        return target;
    }

    /// <summary>
    /// Materializes one direction's per-node fractional movement sequence from its absolute path encodings and
    /// the collection movement pattern.
    /// </summary>
    internal static Fractional3[] ComputeDirectionMovement(
        CompilationContext context,
        int[] pattern,
        Vector4I[] absolute)
    {
        var length = absolute.Length;
        var movement = new Fractional3[length];
        var encoder = context.Encoder!;
        for (var node = 0; node < length; node++)
        {
            var destination = pattern[node];
            if (destination == node || destination < 0 || destination >= length)
            {
                movement[node] = Fractional3.Zero;
                continue;
            }

            var source = encoder.Decode(absolute[node]);
            var target = encoder.Decode(absolute[destination]);
            movement[node] = new Fractional3(
                target.A - source.A,
                target.B - source.B,
                target.C - source.C);
        }

        return movement;
    }


    /// <summary>
    /// Materializes the direction-specific fractional field geometry: each path node's P1 coordinate relative
    /// to the start node.
    /// </summary>
    internal static Fractional3[] ComputeNodeDisplacements(
        CompilationContext context,
        Vector4I[] absolute)
    {
        var length = absolute.Length;
        var result = new Fractional3[length];
        var encoder = context.Encoder!;
        var start = encoder.Decode(absolute[0]);
        for (var node = 0; node < length; node++)
        {
            var position = encoder.Decode(absolute[node]);
            result[node] = new Fractional3(
                position.A - start.A,
                position.B - start.B,
                position.C - start.C);
        }

        return result;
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

    internal static string ComputeRuleGeometryId(
        TransitionRef transition,
        TransitionChain chain,
        ulong state0,
        ulong state1,
        ulong state2)
    {
        var builder = new StringBuilder(RuleDomain)
            .Append('|')
            .Append(transition.Kind.ToString())
            .Append('|')
            .Append(transition.Id.ToString("D", CultureInfo.InvariantCulture))
            .Append('|')
            .Append(chain.Pattern.ToString())
            .Append('|')
            .Append(state0.ToString(CultureInfo.InvariantCulture))
            .Append('|')
            .Append(state1.ToString(CultureInfo.InvariantCulture))
            .Append('|')
            .Append(state2.ToString(CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    internal static string ComputeRuleGeometryId(
        TransitionWork work,
        RuleOutcome outcome) =>
        ComputeRuleGeometryId(work.Transition, work.Chain, outcome.State0, outcome.State1, outcome.State2);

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
