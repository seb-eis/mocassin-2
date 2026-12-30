// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Project;

namespace Mocassin.Packages.Visualization;

/// <summary>
/// A read-only request for compiled viewer scene data and occupancy.
/// </summary>
/// <param name="Project">The immutable project snapshot; the service never mutates it.</param>
/// <param name="ParameterizationTemplateId">The selected parameterization template, or null for implicit defaults.</param>
/// <param name="Occupancy">The requested occupancy source.</param>
/// <remarks>
/// Model validation excludes parameterization, job-template, build-template, and view-settings failures from
/// gating; the selected parameterization is applied independently and occupancy generation falls back to the
/// default building block with a warning when the requested source cannot be produced.
/// </remarks>
public sealed record ViewerModelRequest(
    Project Project,
    Guid? ParameterizationTemplateId,
    ViewerOccupancyRequest Occupancy)
{
    /// <summary>
    /// Creates a request with the default occupancy.
    /// </summary>
    /// <param name="project">The immutable project snapshot.</param>
    /// <param name="parameterizationTemplateId">The selected template, or null.</param>
    /// <returns>The request.</returns>
    public static ViewerModelRequest Default(Project project, Guid? parameterizationTemplateId = null) =>
        new(project, parameterizationTemplateId, new ViewerOccupancyRequest.Default());
}

/// <summary>
/// The occupancy source requested by a viewer model request.
/// </summary>
/// <remarks>
/// Occupancy requests are read-only descriptors; unsupported job/configuration indices or failed generation do not
/// throw and instead fall back to the default building block with diagnostics and a warning.
/// </remarks>
public abstract record ViewerOccupancyRequest
{
    /// <summary>
    /// The default building block occupancy.
    /// </summary>
    public sealed record Default : ViewerOccupancyRequest;

    /// <summary>
    /// Occupancy from one expanded job of a selected job template.
    /// </summary>
    /// <param name="JobTemplateId">The selected job template.</param>
    /// <param name="CollectionIndex">The zero-based collection index.</param>
    /// <param name="ConfigIndex">The zero-based configuration index.</param>
    /// <param name="JobIndex">The zero-based duplicate job index.</param>
    public sealed record JobLattice(
        JobTemplateId JobTemplateId,
        int CollectionIndex,
        int ConfigIndex,
        int JobIndex) : ViewerOccupancyRequest;

    /// <summary>
    /// Occupancy from the deterministic lattice-preview generator.
    /// </summary>
    /// <param name="Request">The requested supercell size.</param>
    /// <param name="Dopings">The requested doping values.</param>
    public sealed record PreviewLattice(
        LatticeRequest Request,
        ImmutableArray<DopingValue> Dopings) : ViewerOccupancyRequest;
}

/// <summary>
/// The complete read-only snapshot result returned to the viewer.
/// </summary>
/// <param name="Snapshot">The compiled model snapshot, or null when model compilation failed.</param>
/// <param name="Energy">Applied parameterization values, or null when the selected template failed.</param>
/// <param name="Lattice">The requested occupancy lattice, the derived default building-block lattice when a non-default
/// occupancy fell back, or null when model compilation failed.</param>
/// <param name="Diagnostics">All model, template, compiler, and lattice diagnostics in stable sorted order.</param>
/// <param name="Warnings">Non-gating warnings and fallback explanations in distinct order.</param>
/// <param name="IsModelCompiled">Whether model compilation succeeded.</param>
/// <param name="IsEnergyOverlayAvailable">Whether parameterization values can color the scene.</param>
/// <param name="UsesDefaultOccupancy">Whether a requested non-default occupancy failed and default occupancy applies.</param>
/// <remarks>
/// A failed model compilation leaves <paramref name="Snapshot"/> and the occupancy/energy projections null but
/// still returns the sorted diagnostics. Parameterization or occupancy failures preserve the compiled model
/// snapshot with warnings and fallback flags; an occupancy fallback materializes and returns the derived default
/// building-block lattice snapshot so scene particle keys, colors, and energy lookups match the fallback occupancy.
/// </remarks>
public sealed record ViewerModelResult(
    ViewerModelSnapshot? Snapshot,
    ViewerEnergySnapshot? Energy,
    ViewerLatticeSnapshot? Lattice,
    ImmutableArray<Diagnostic> Diagnostics,
    ImmutableArray<string> Warnings,
    bool IsModelCompiled,
    bool IsEnergyOverlayAvailable,
    bool UsesDefaultOccupancy);

/// <summary>
/// The occupancy mode echoed by a lattice snapshot.
/// </summary>
public enum ViewerOccupancyKind
{
    /// <summary>The derived default building block.</summary>
    Default,

    /// <summary>A selected expanded job lattice.</summary>
    JobLattice,

    /// <summary>The deterministic preview-lattice generator with dopings.</summary>
    PreviewLattice,
}

/// <summary>
/// A read-only snapshot of one generated lattice.
/// </summary>
/// <param name="Kind">The occupancy source.</param>
/// <param name="SizeA">The number of cells along a.</param>
/// <param name="SizeB">The number of cells along b.</param>
/// <param name="SizeC">The number of cells along c.</param>
/// <param name="PositionCount">The number of canonical P1 positions per cell.</param>
/// <param name="Particles">Row-major compiled particle indices, one byte per cell/position slot in cell-major order.</param>
/// <param name="SourceIdentity">The job-template or preview identity, when applicable.</param>
/// <remarks>
/// The lattice is read-only metadata for scene building and summaries; it is never written back to project or
/// package state. Missing occupancy cells map to the compiled void index.
/// </remarks>
public sealed record ViewerLatticeSnapshot(
    ViewerOccupancyKind Kind,
    int SizeA,
    int SizeB,
    int SizeC,
    int PositionCount,
    ImmutableArray<byte> Particles,
    string? SourceIdentity = null);

/// <summary>
/// A compiled particle entry exposed to the viewer.
/// </summary>
/// <param name="Index">The dense compiled index.</param>
/// <param name="Id">The stable particle identifier.</param>
/// <param name="Name">The display name.</param>
/// <param name="Symbol">The short symbol.</param>
/// <param name="ChargeElementary">The formal charge.</param>
public sealed record ViewerParticleSnapshot(
    int Index,
    ParticleId Id,
    string Name,
    string Symbol,
    double ChargeElementary);

/// <summary>
/// A compiled reference site entry exposed to the viewer.
/// </summary>
/// <param name="Index">The dense site index.</param>
/// <param name="Id">The stable site identifier.</param>
/// <param name="Name">The display name.</param>
/// <param name="Fractional">The fractional position.</param>
/// <param name="Stability">The stability role.</param>
/// <param name="ParticleSetId">The allowed particle set.</param>
/// <param name="PositionIndices">The owned canonical P1 indices.</param>
public sealed record ViewerSiteSnapshot(
    int Index,
    CellSiteId Id,
    string Name,
    Fractional3 Fractional,
    SiteStability Stability,
    ParticleSetId ParticleSetId,
    ImmutableArray<int> PositionIndices);

/// <summary>
/// A canonical P1 position exposed to the viewer.
/// </summary>
/// <param name="P">The canonical P1 index.</param>
/// <param name="Fractional">The fractional position.</param>
/// <param name="Cartesian">The Cartesian position in ångström.</param>
/// <param name="SiteIndex">The owning site index.</param>
/// <param name="SiteId">The owning site identifier.</param>
/// <param name="Stability">The site stability.</param>
public sealed record ViewerPositionSnapshot(
    int P,
    Fractional3 Fractional,
    Cartesian3 Cartesian,
    int SiteIndex,
    CellSiteId SiteId,
    SiteStability Stability);

/// <summary>
/// A compiled directed pair geometry exposed to the viewer.
/// </summary>
/// <param name="GeometryId">The stable geometry identifier.</param>
/// <param name="EnergyId">The shared energy identity.</param>
/// <param name="PairTableIndex">The compiled pair table index.</param>
/// <param name="CenterSiteId">The centre site.</param>
/// <param name="CenterP">The centre P1 index.</param>
/// <param name="PartnerSiteId">The partner site.</param>
/// <param name="PartnerP">The partner P1 index.</param>
/// <param name="Offset">The representative periodic offset encoding relative to the centre cell.</param>
/// <param name="DistanceAngstrom">The representative distance in ångström.</param>
/// <param name="IsChiral">Whether the inverse direction is chiral.</param>
/// <param name="ChiralPartnerGeometryId">The chiral partner geometry identifier.</param>
public sealed record ViewerPairGeometrySnapshot(
    string GeometryId,
    string EnergyId,
    int PairTableIndex,
    CellSiteId CenterSiteId,
    int CenterP,
    CellSiteId PartnerSiteId,
    int PartnerP,
    Vector4I Offset,
    double DistanceAngstrom,
    bool IsChiral,
    string? ChiralPartnerGeometryId);

/// <summary>
/// One symmetry-reduced occupied cluster tuple exposed to the viewer for energy lookup.
/// </summary>
/// <param name="CanonicalCode">The encoded canonical tuple.</param>
/// <param name="CanonicalTuple">The canonical particle indices in slot order.</param>
/// <param name="ExpansionCodes">The encoded equivalent occupation tuples derived by symmetry expansion.</param>
public sealed record ViewerClusterOccupationSnapshot(
    ulong CanonicalCode,
    ImmutableArray<int> CanonicalTuple,
    ImmutableArray<ulong> ExpansionCodes);

/// <summary>
/// A compiled cluster table exposed to the viewer.
/// </summary>
/// <param name="Index">The compiled table index.</param>
/// <param name="ClusterEnergyId">The shared cluster energy identity.</param>
/// <param name="ClusterId">The authored cluster identifier.</param>
/// <param name="CenterSiteIndex">The centre site index.</param>
/// <param name="CenterP">The centre P1 index.</param>
/// <param name="SitePIndices">The slot ordered site P1 indices.</param>
/// <param name="GeometryEncodings">The slot ordered geometry encodings relative to the centre cell.</param>
public sealed record ViewerClusterSnapshot(
    int Index,
    string ClusterEnergyId,
    ClusterId ClusterId,
    int CenterSiteIndex,
    int CenterP,
    ImmutableArray<int> SitePIndices,
    ImmutableArray<Vector4I> GeometryEncodings)
{
    /// <summary>Gets the canonical/expansion occupation tuples for cluster-energy lookup.</summary>
    public ImmutableArray<ViewerClusterOccupationSnapshot> Occupations { get; init; } = [];
}

/// <summary>
/// The complete compiled model projection consumed by viewer scene builders.
/// </summary>
/// <param name="ProjectId">The project identifier.</param>
/// <param name="ModelHash">The canonical model hash.</param>
/// <param name="ModelSignature">The compiled model signature.</param>
/// <param name="CellVectors">The three cell vectors in ångström.</param>
/// <param name="CellVolumeAngstrom3">The unit-cell volume in cubic ångström.</param>
/// <param name="Particles">The compiled particles including void.</param>
/// <param name="Sites">The compiled reference sites in fractional coordinates.</param>
/// <param name="Positions">The canonical P1 positions with fractional and Cartesian coordinates.</param>
/// <param name="PairGeometries">The compiled pair geometries.</param>
/// <param name="Clusters">The compiled cluster tables.</param>
/// <remarks>
/// All arrays are immutable and already ordered deterministically; scene builders use this snapshot without
/// recompiling or mutating the project.
/// </remarks>
public sealed record ViewerModelSnapshot(
    Guid ProjectId,
    string ModelHash,
    string ModelSignature,
    ImmutableArray<Cartesian3> CellVectors,
    double CellVolumeAngstrom3,
    ImmutableArray<ViewerParticleSnapshot> Particles,
    ImmutableArray<ViewerSiteSnapshot> Sites,
    ImmutableArray<ViewerPositionSnapshot> Positions,
    ImmutableArray<ViewerPairGeometrySnapshot> PairGeometries,
    ImmutableArray<ViewerClusterSnapshot> Clusters);

/// <summary>
/// One applied pair-energy table.
/// </summary>
/// <param name="Index">The compiled table index.</param>
/// <param name="EnergyId">The shared energy identity.</param>
/// <param name="ParticleCount">The number of particles per table side.</param>
/// <param name="Values">The square row-major table values in eV, or an empty array when unavailable.</param>
public sealed record ViewerPairEnergyTable(
    int Index,
    string EnergyId,
    int ParticleCount,
    ImmutableArray<double> Values);

/// <summary>
/// One applied cluster-energy table.
/// </summary>
/// <param name="Index">The compiled table index.</param>
/// <param name="ClusterEnergyId">The shared cluster energy identity.</param>
/// <param name="ClusterId">The authored cluster identifier.</param>
/// <param name="Values">The occupation values in eV indexed by canonical tuple code, or an empty array when unavailable.</param>
public sealed record ViewerClusterEnergyTable(
    int Index,
    string ClusterEnergyId,
    ClusterId ClusterId,
    ImmutableArray<double> Values);

/// <summary>
/// Applied parameterization values and bounds for the viewer.
/// </summary>
/// <param name="TemplateId">The selected template identifier, or null for implicit defaults.</param>
/// <param name="TemplateName">The selected template name, or null for implicit defaults.</param>
/// <param name="TemplateSignature">The selected template model signature.</param>
/// <param name="ParameterizationSignature">The applied parameterization signature.</param>
/// <param name="PairTables">The applied pair tables in energy units of eV.</param>
/// <param name="ClusterTables">The applied cluster tables in energy units of eV.</param>
/// <param name="SiteEnergies">The dense row-major site energies in eV.</param>
/// <param name="RuleFrequencies">The applied rule frequencies in hertz.</param>
/// <param name="MinimumEnergyEv">The minimum finite energy value in eV, or zero when no finite value exists.</param>
/// <param name="MaximumEnergyEv">The maximum finite energy value in eV, or zero when no finite value exists.</param>
/// <remarks>
/// The legend bounds cover every finite pair-table, cluster-table, and site-energy value. Non-finite entries are
/// preserved in the dense arrays but excluded from the bounds so coloring remains deterministic.
/// </remarks>
public sealed record ViewerEnergySnapshot(
    Guid? TemplateId,
    string? TemplateName,
    string? TemplateSignature,
    string ParameterizationSignature,
    ImmutableArray<ViewerPairEnergyTable> PairTables,
    ImmutableArray<ViewerClusterEnergyTable> ClusterTables,
    ImmutableArray<double> SiteEnergies,
    ImmutableArray<double> RuleFrequencies,
    double MinimumEnergyEv,
    double MaximumEnergyEv);
