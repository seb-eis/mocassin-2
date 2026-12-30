// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Geometry;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.Compilation.Transitions;

internal sealed class DirectionDraft
{
    public DirectionDraft(
        int collectionIndex,
        TransitionRef transition,
        TransitionChain chain,
        bool isKinetic,
        bool isInverse,
        Vector4I[] absolute,
        Vector4I[] relative,
        int startP,
        SiteStability[] stability,
        Fractional3[] movement,
        Fractional3[] nodeDisplacements,
        string key,
        string? forwardKey)
    {
        CollectionIndex = collectionIndex;
        Transition = transition;
        Chain = chain;
        IsKinetic = isKinetic;
        IsInverse = isInverse;
        Absolute = absolute;
        Relative = relative;
        StartP = startP;
        Stability = stability;
        Movement = movement;
        NodeDisplacements = nodeDisplacements;
        Key = key;
        ForwardKey = forwardKey;
    }

    public int CollectionIndex { get; }

    public TransitionRef Transition { get; }

    public TransitionChain Chain { get; }

    public bool IsKinetic { get; }

    public bool IsInverse { get; }

    public Vector4I[] Absolute { get; }

    public Vector4I[] Relative { get; }

    public int StartP { get; }

    public SiteStability[] Stability { get; }

    /// <summary>
    /// Gets the direction-level fractional movement sequence in path order.
    /// </summary>
    public Fractional3[] Movement { get; }

    /// <summary>
    /// Gets the per-node fractional P1 coordinate displacement from the start node.
    /// </summary>
    public Fractional3[] NodeDisplacements { get; }

    public string Key { get; }

    public string? ForwardKey { get; }

    public int Index { get; set; }

    public List<int> EquivalentStarts { get; } = [];
}

internal sealed record TransitionWork(
    int CollectionIndex,
    TransitionRef Transition,
    TransitionChain Chain,
    bool IsKinetic);

internal sealed record RuleOutcome(
    ulong State0,
    ulong State1,
    ulong State2,
    ImmutableArray<byte> MobileTrackerOrder,
    bool IsInverse)
{
    public string OutcomeKey => string.Create(
        CultureInfo.InvariantCulture,
        $"{State0}|{State1}|{State2}|{string.Join(',', MobileTrackerOrder)}");
}

internal sealed class RuleDraft(
    int collectionIndex,
    ulong state0,
    ulong state1,
    ulong state2,
    string outcomeKey,
    ImmutableArray<byte> mobileTrackerOrder,
    bool isInverse,
    string provisionalRuleId)
{
    public int CollectionIndex { get; } = collectionIndex;

    public ulong State0 { get; } = state0;

    public ulong State1 { get; } = state1;

    public ulong State2 { get; } = state2;

    public string OutcomeKey { get; } = outcomeKey;

    public ImmutableArray<byte> MobileTrackerOrder { get; } = mobileTrackerOrder;

    public bool IsInverse { get; } = isInverse;

    public string ProvisionalRuleId { get; } = provisionalRuleId;
}
