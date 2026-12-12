// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.Packages.Transitions;

/// <summary>
/// The whole-project compiler preview returned by <see cref="TransitionRulePreviewService"/>.
/// </summary>
/// <param name="ModelSignature">The successful compiler signature, or <see langword="null"/> on failure.</param>
/// <param name="Collections">Every compiled transition collection in collection order.</param>
/// <param name="Rules">Every compiled jump rule in rule order.</param>
/// <param name="Diagnostics">The validation and compiler diagnostics.</param>
/// <param name="ProjectRejectedByMass">The project-wide rule combinations rejected by mass conservation.</param>
/// <param name="ProjectRejectedByCharge">The project-wide rule combinations rejected by charge conservation.</param>
/// <param name="ProjectRejectedByInvalidState">The project-wide rule combinations rejected by invalid state roles.</param>
public sealed record TransitionRulePreview(
    string? ModelSignature,
    ImmutableArray<TransitionRulePreviewCollection> Collections,
    ImmutableArray<TransitionRulePreviewRule> Rules,
    ImmutableArray<Diagnostic> Diagnostics,
    int ProjectRejectedByMass,
    int ProjectRejectedByCharge,
    int ProjectRejectedByInvalidState);

/// <summary>
/// One compiled transition collection.
/// </summary>
/// <param name="Index">The dense collection index.</param>
/// <param name="Transition">The transition reference.</param>
/// <param name="Kind">The simulation kind that owns the collection.</param>
/// <param name="DirectionCount">The number of compiled directions.</param>
/// <param name="RuleCount">The number of compiled rules.</param>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "The DTO name follows spec-24B §9.")]
public sealed record TransitionRulePreviewCollection(
    int Index,
    TransitionRef Transition,
    SimulationKind Kind,
    int DirectionCount,
    int RuleCount);

/// <summary>
/// One compiled jump rule with decoded particle state triplets.
/// </summary>
/// <param name="Index">The dense rule index.</param>
/// <param name="RuleGeometryId">The stable rule identity.</param>
/// <param name="CollectionIndex">The owning collection index.</param>
/// <param name="DirectionIndex">The representative direction index.</param>
/// <param name="DirectionIndices">Every merged direction index with the same outcome.</param>
/// <param name="Nodes">The decoded S0/S1/S2 particle nodes.</param>
/// <param name="Movement">The per-node fractional movement.</param>
/// <param name="ChargeTransportVector">The node-wise endpoint-moment difference in e·Å.</param>
/// <param name="IsInverse">Whether the rule was generated as an automatic inverse.</param>
public sealed record TransitionRulePreviewRule(
    int Index,
    string RuleGeometryId,
    int CollectionIndex,
    int DirectionIndex,
    ImmutableArray<int> DirectionIndices,
    ImmutableArray<TransitionRulePreviewNode> Nodes,
    ImmutableArray<Fractional3> Movement,
    Cartesian3 ChargeTransportVector,
    bool IsInverse);

/// <summary>
/// One decoded rule node.
/// </summary>
/// <param name="State0Particle">The S0 particle.</param>
/// <param name="State1Particle">The S1 particle.</param>
/// <param name="State2Particle">The S2 particle.</param>
public sealed record TransitionRulePreviewNode(
    ParticleId State0Particle,
    ParticleId State1Particle,
    ParticleId State2Particle);
