// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.Packages.Parameterization;

/// <summary>
/// The outcome of one explicit workspace compilation over a model-only project snapshot.
/// </summary>
/// <param name="ModelSignature">The compiled-model signature on success, otherwise <see langword="null"/>.</param>
/// <param name="ProjectModelHash">The canonical model hash the compilation targets, or <see langword="null"/>.</param>
/// <param name="Diagnostics">The validation and compiler diagnostics in stable order.</param>
public sealed record ParameterizationWorkspaceCompilation(
    string? ModelSignature,
    string? ProjectModelHash,
    ImmutableArray<Diagnostic> Diagnostics)
{
    /// <summary>
    /// Gets the opaque compiled model on success.
    /// </summary>
    internal CompiledModel? Model { get; init; }

    /// <summary>
    /// Gets a value indicating whether compilation succeeded with a model and signature.
    /// </summary>
    public bool IsSuccess => Model is not null && ModelSignature is not null;

    /// <summary>
    /// Creates a failed compilation with diagnostics and no model.
    /// </summary>
    /// <param name="diagnostics">The failure diagnostics.</param>
    /// <returns>The failed compilation.</returns>
    public static ParameterizationWorkspaceCompilation Failed(ImmutableArray<Diagnostic> diagnostics) =>
        new(null, null, diagnostics.IsDefault ? ImmutableArray<Diagnostic>.Empty : diagnostics);
}

/// <summary>
/// The result of creating one parameterization template from the current model.
/// </summary>
/// <param name="Template">The created template, or <see langword="null"/> on failure.</param>
/// <param name="Compilation">The compilation used for creation (success or failure).</param>
/// <param name="Diagnostics">The validation, compilation, and creation diagnostics.</param>
public sealed record ParameterizationWorkspaceCreationResult(
    ParameterizationTemplate? Template,
    ParameterizationWorkspaceCompilation Compilation,
    ImmutableArray<Diagnostic> Diagnostics);

/// <summary>
/// One reciprocal chiral partner descriptor for a shared pair table.
/// </summary>
/// <param name="CenterSiteId">The reciprocal centre site.</param>
/// <param name="PartnerSiteId">The reciprocal partner site.</param>
/// <param name="DistanceBucketFm">The reciprocal distance bucket.</param>
public sealed record ParameterizationPairChiralPartner(
    CellSiteId CenterSiteId,
    CellSiteId PartnerSiteId,
    int DistanceBucketFm);

/// <summary>
/// One pair-energy set catalog entry.
/// </summary>
/// <param name="Kind">Whether this is a stable or unstable pair set.</param>
/// <param name="EnergyId">The shared pair energy identity.</param>
/// <param name="CenterSiteId">The representative centre site.</param>
/// <param name="PartnerSiteId">The representative partner site.</param>
/// <param name="DistanceBucketFm">The representative distance bucket.</param>
/// <param name="IsChiral">Whether the table is reciprocal chiral.</param>
/// <param name="ChiralPartners">The reciprocal chiral partner descriptors.</param>
/// <param name="RequiredSlotCount">The number of independent required slots.</param>
/// <param name="ExplicitCount">The number of explicit entries inside the required slot space.</param>
/// <param name="NonZeroCount">The number of explicit non-zero entries.</param>
/// <param name="HasUnsetSlots">Whether at least one required slot is unset.</param>
public sealed record ParameterizationPairSetCatalogEntry(
    ParameterizationValueKind Kind,
    string EnergyId,
    CellSiteId CenterSiteId,
    CellSiteId PartnerSiteId,
    int DistanceBucketFm,
    bool IsChiral,
    ImmutableArray<ParameterizationPairChiralPartner> ChiralPartners,
    int RequiredSlotCount,
    int ExplicitCount,
    int NonZeroCount,
    bool HasUnsetSlots);

/// <summary>
/// One canonical required pair-energy slot.
/// </summary>
/// <param name="CenterParticleId">The canonical centre particle.</param>
/// <param name="PartnerParticleId">The canonical partner particle.</param>
/// <param name="IsCanonical">Whether the slot is in canonical orientation.</param>
/// <param name="TemplateValue">The stored energy in eV, or <see langword="null"/> when unset.</param>
/// <param name="IsExplicit">Whether the template stores an explicit entry for this slot.</param>
public sealed record ParameterizationPairSlot(
    ParticleId CenterParticleId,
    ParticleId PartnerParticleId,
    bool IsCanonical,
    double? TemplateValue,
    bool IsExplicit);

/// <summary>
/// The particle axes and required slots of one pair set.
/// </summary>
/// <param name="CenterParticles">Particles allowed at the centre site.</param>
/// <param name="PartnerParticles">Particles allowed at the partner site.</param>
/// <param name="RequiredSlots">The canonical required slots.</param>
public sealed record ParameterizationPairSetSlots(
    ImmutableArray<ParticleId> CenterParticles,
    ImmutableArray<ParticleId> PartnerParticles,
    ImmutableArray<ParameterizationPairSlot> RequiredSlots);

/// <summary>
/// One group-energy cluster catalog entry.
/// </summary>
/// <param name="ClusterEnergyId">The shared cluster energy identity.</param>
/// <param name="ClusterId">The representative authored cluster identifier.</param>
/// <param name="CenterSiteId">The representative centre site.</param>
/// <param name="OccupationCount">The number of canonical occupations.</param>
/// <param name="ExplicitCount">The number of explicit entries inside the canonical occupations.</param>
/// <param name="NonZeroCount">The number of explicit non-zero entries.</param>
/// <param name="HasUnsetSlots">Whether at least one canonical occupation is unset.</param>
public sealed record ParameterizationGroupSetCatalogEntry(
    string ClusterEnergyId,
    ClusterId ClusterId,
    CellSiteId CenterSiteId,
    int OccupationCount,
    int ExplicitCount,
    int NonZeroCount,
    bool HasUnsetSlots);

/// <summary>
/// One canonical group occupation slot.
/// </summary>
/// <param name="OccupationParticleIds">The canonical occupation particles in site order, centre first.</param>
/// <param name="EquivalentCount">The number of symmetry-equivalent raw occupations represented by this row.</param>
/// <param name="TemplateValue">The stored energy in eV, or <see langword="null"/> when unset.</param>
/// <param name="IsExplicit">Whether the template stores an explicit entry.</param>
public sealed record ParameterizationGroupSlot(
    ImmutableArray<ParticleId> OccupationParticleIds,
    int EquivalentCount,
    double? TemplateValue,
    bool IsExplicit);

/// <summary>
/// One page of canonical group occupation slots.
/// </summary>
/// <param name="Offset">The zero-based page offset.</param>
/// <param name="TotalCount">The total occupation count of the table.</param>
/// <param name="Slots">The slots in this page.</param>
public sealed record ParameterizationGroupSlotPage(
    int Offset,
    int TotalCount,
    ImmutableArray<ParameterizationGroupSlot> Slots);

/// <summary>
/// One decoded transition-rule node.
/// </summary>
/// <param name="State0Particle">The S0 particle.</param>
/// <param name="State1Particle">The S1 particle.</param>
/// <param name="State2Particle">The S2 particle.</param>
public sealed record ParameterizationRuleNode(
    ParticleId State0Particle,
    ParticleId State1Particle,
    ParticleId State2Particle);

/// <summary>
/// One transition-rule frequency editor row.
/// </summary>
/// <param name="RuleGeometryId">The stable rule geometry identity.</param>
/// <param name="DirectionIndex">A representative direction index of the owning collection (display only).</param>
/// <param name="DependentCount">The number of additional symmetry directions sharing the abstract rule.</param>
/// <param name="IsInverse">Whether the rule was generated as an automatic inverse.</param>
/// <param name="Nodes">The decoded S0/S1/S2 nodes in path order.</param>
/// <param name="CompiledFrequencyHz">The compiled default frequency.</param>
/// <param name="EffectiveFrequencyHz">The template frequency or compiled default.</param>
/// <param name="TemplateFrequencyHz">The template frequency, or <see langword="null"/> when unset.</param>
/// <param name="IsExplicit">Whether the template stores an explicit frequency.</param>
/// <param name="IsNonDefault">Whether an explicit frequency differs from the compiled default.</param>
/// <param name="CopyKey">The compiled semantic key used to pair rules across transitions.</param>
public sealed record ParameterizationRuleSlot(
    string RuleGeometryId,
    int DirectionIndex,
    int DependentCount,
    bool IsInverse,
    ImmutableArray<ParameterizationRuleNode> Nodes,
    double CompiledFrequencyHz,
    double EffectiveFrequencyHz,
    double? TemplateFrequencyHz,
    bool IsExplicit,
    bool IsNonDefault,
    string CopyKey);

/// <summary>
/// One page of transition-rule frequency rows.
/// </summary>
/// <param name="Offset">The zero-based page offset.</param>
/// <param name="TotalCount">The total rule count of the collection.</param>
/// <param name="Slots">The rules in this page.</param>
public sealed record ParameterizationRuleSlotPage(
    int Offset,
    int TotalCount,
    ImmutableArray<ParameterizationRuleSlot> Slots);

/// <summary>
/// One kinetic transition rule-set catalog entry.
/// </summary>
/// <param name="TransitionKind">The kinetic transition kind.</param>
/// <param name="TransitionId">The transition identifier.</param>
/// <param name="RuleCount">The number of compiled kinetic rules.</param>
/// <param name="ExplicitCount">The number of explicit frequencies inside the rule set.</param>
/// <param name="NonDefaultCount">The number of explicit frequencies differing from the compiled default.</param>
/// <param name="HasUnsetRules">Whether at least one kinetic rule is unset.</param>
public sealed record ParameterizationRuleSetCatalogEntry(
    TransitionKind TransitionKind,
    Guid TransitionId,
    int RuleCount,
    int ExplicitCount,
    int NonDefaultCount,
    bool HasUnsetRules);

/// <summary>
/// One fixed frequency distribution bucket.
/// </summary>
/// <param name="Label">The human-readable bucket label.</param>
/// <param name="LowerInclusiveHz">The inclusive lower bound, or <see langword="null"/> for the underflow bucket.</param>
/// <param name="UpperExclusiveHz">The exclusive upper bound, or <see langword="null"/> for the overflow bucket.</param>
/// <param name="Count">The number of effective kinetic rule frequencies in the bucket.</param>
public sealed record ParameterizationFrequencyBucket(
    string Label,
    double? LowerInclusiveHz,
    double? UpperExclusiveHz,
    int Count);

/// <summary>
/// The effective kinetic rule frequency distribution.
/// </summary>
/// <param name="MinimumHz">The minimum effective frequency, or <see langword="null"/> when there are no kinetic rules.</param>
/// <param name="MedianHz">The median effective frequency, or <see langword="null"/> when there are no kinetic rules.</param>
/// <param name="MaximumHz">The maximum effective frequency, or <see langword="null"/> when there are no kinetic rules.</param>
/// <param name="Histogram">The fixed histogram buckets.</param>
public sealed record ParameterizationFrequencyDistribution(
    double? MinimumHz,
    double? MedianHz,
    double? MaximumHz,
    ImmutableArray<ParameterizationFrequencyBucket> Histogram);

/// <summary>
/// The completeness and quality report for one template against the current compiled model.
/// </summary>
/// <param name="Summary">The parameterization summary, or <see langword="null"/> when compilation failed.</param>
/// <param name="Diagnostics">The merged structural, project-level, compiled-bound, and retained diagnostics.</param>
/// <param name="ExplicitZeroPairCount">The number of explicit zero pair entries.</param>
/// <param name="ExplicitZeroGroupCount">The number of explicit zero group entries.</param>
/// <param name="ExplicitZeroSiteCount">The number of explicit zero site-energy entries.</param>
/// <param name="ChiralPairTableCount">The number of chiral pair tables.</param>
/// <param name="ChiralLinkageConflictCount">The number of conflicting mirrored pairs in stable (symmetric or chiral) tables.</param>
/// <param name="FrequencyDistribution">The kinetic frequency distribution.</param>
public sealed record ParameterizationWorkspaceReport(
    ParameterizationSummary? Summary,
    ImmutableArray<Diagnostic> Diagnostics,
    int ExplicitZeroPairCount,
    int ExplicitZeroGroupCount,
    int ExplicitZeroSiteCount,
    int ChiralPairTableCount,
    int ChiralLinkageConflictCount,
    ParameterizationFrequencyDistribution FrequencyDistribution);

/// <summary>
/// The outcome of exchanging one JSON template fragment.
/// </summary>
/// <param name="Text">The formatted text on success, otherwise <see langword="null"/>.</param>
/// <param name="Diagnostics">The diagnostics in stable order.</param>
public sealed record ParameterizationTextResult(
    string? Text,
    ImmutableArray<Diagnostic> Diagnostics)
{
    /// <summary>
    /// Gets a value indicating whether the operation produced text without errors.
    /// </summary>
    public bool IsSuccess =>
        Text is not null && !Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}

/// <summary>
/// The imported templates and diagnostics from one project fragment.
/// </summary>
/// <param name="Templates">The imported templates, or an empty array on failure.</param>
/// <param name="Diagnostics">The diagnostics in stable order.</param>
public sealed record ParameterizationFragmentImportResult(
    ImmutableArray<ParameterizationTemplate> Templates,
    ImmutableArray<Diagnostic> Diagnostics)
{
    /// <summary>
    /// Gets a value indicating whether the import validated without errors.
    /// </summary>
    public bool IsSuccess =>
        !Templates.IsDefaultOrEmpty &&
        !Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}
