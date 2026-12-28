// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Store;

namespace Mocassin.Results.Evaluation;

/// <summary>One particle's lattice count.</summary>
public sealed record ParticleCountEntry(
    int ParticleIndex,
    string Symbol,
    double Charge,
    bool IsVacancy,
    long Count);

/// <summary>Particle-count result for one job.</summary>
public sealed record ParticleCountResult(int JobId, ImmutableArray<ParticleCountEntry> Particles, long Total);

/// <summary>Lattice/ensemble metadata for one job.</summary>
public sealed record LatticeMetaResult(
    int JobId,
    int A,
    int B,
    int C,
    int P,
    int UnitCellCount,
    double? UnitCellVolumeM3,
    double? SupercellVolumeM3,
    double? UnitCellVolumeAngstrom3,
    double TemperatureK,
    double ElectricFieldVm,
    Vector3D ElectricFieldDirection,
    double? SimulatedTimeS,
    SimulationKind Kind);

/// <summary>Species lattice/tracked density entry.</summary>
public sealed record EnsembleMetaEntry(
    int ParticleIndex,
    string Symbol,
    double Charge,
    bool IsVacancy,
    long LatticeCount,
    double? LatticeDensityM3,
    long TrackedCount,
    double? TrackedDensityM3);

/// <summary>Ensemble metadata result.</summary>
public sealed record EnsembleMetaResult(
    int JobId,
    double? VolumeM3,
    long TotalParticles,
    ImmutableArray<EnsembleMetaEntry> Species);

/// <summary>Per-ensemble displacement values.</summary>
public sealed record EnsembleDisplacementEntry(
    string Ensemble,
    int? ParticleIndex,
    string? Symbol,
    double? Charge,
    bool? IsVacancy,
    long N_s,
    Vector3D? SumM,
    double? RadialSumM,
    Vector3D? MeanM,
    double? MeanRadialM);

/// <summary>Displacement result.</summary>
public sealed record DisplacementResult(
    int JobId,
    ImmutableArray<EnsembleDisplacementEntry> Species,
    EnsembleDisplacementEntry Total);

/// <summary>Per-ensemble squared displacement/MSD values.</summary>
public sealed record SquaredDisplacementEntry(
    string Ensemble,
    int? ParticleIndex,
    string? Symbol,
    double? Charge,
    bool? IsVacancy,
    long N_s,
    Vector3D? SquaredSumM2,
    double? RadialSquaredSumM2,
    Vector3D? MeanSquaredM2,
    double? MeanRadialSquaredM2);

/// <summary>Squared displacement/MSD result.</summary>
public sealed record SquaredDisplacementResult(
    int JobId,
    ImmutableArray<SquaredDisplacementEntry> Species,
    SquaredDisplacementEntry Total);

/// <summary>Per-ensemble diffusion values.</summary>
public sealed record DiffusionEntry(
    string Ensemble,
    int? ParticleIndex,
    string? Symbol,
    double? Charge,
    bool? IsVacancy,
    long N_s,
    double? MsdX,
    double? MsdY,
    double? MsdZ,
    double? MsdTotal,
    double? Dx,
    double? Dy,
    double? Dz,
    double? DTracer);

/// <summary>Diffusion result.</summary>
public sealed record DiffusionResult(
    int JobId,
    ImmutableArray<DiffusionEntry> Species,
    DiffusionEntry Total);

/// <summary>Per-ensemble mobility/conductivity values.</summary>
public sealed record MobilityEntry(
    string Ensemble,
    int? ParticleIndex,
    string? Symbol,
    double? Charge,
    bool? IsVacancy,
    long N_s,
    double? DensityM3,
    double? MobilityM2PerVs,
    double? ConductivitySPerM,
    double? DSigmaM2PerS,
    double? HavenRatio,
    double? SigmaNormSPerM,
    double? MigrationRateHz);

/// <summary>Mobility/conductivity result.</summary>
public sealed record MobilityResult(
    int JobId,
    ImmutableArray<MobilityEntry> Species,
    MobilityEntry Total);

/// <summary>One transition/global-tracker mobility contribution.</summary>
public sealed record TransitionMobilityEntry(
    int GlobalTrackerIndex,
    int TransitionIndex,
    int ParticleIndex,
    string Symbol,
    double Charge,
    bool IsVacancy,
    long N_s,
    Vector3D? DisplacementM,
    double? RadialDisplacementM,
    Vector3D? MeanDisplacementM,
    double? MobilityM2PerVs,
    double? ConductivityContributionSPerM);

/// <summary>Transition mobility result.</summary>
public sealed record TransitionMobilityResult(
    int JobId,
    ImmutableArray<TransitionMobilityEntry> Trackers);

/// <summary>Static tracker entry.</summary>
public sealed record StaticTrackerEntry(
    int TrackerIndex,
    int CellA,
    int CellB,
    int CellC,
    int Position,
    int ParticleIndex,
    string Symbol,
    double Charge,
    bool IsVacancy,
    Vector3D FractionalDisplacement,
    Vector3D? VelocityMps,
    double? SpeedMps);

/// <summary>Static tracking result.</summary>
public sealed record StaticTrackingResult(int JobId, ImmutableArray<StaticTrackerEntry> Entries);

/// <summary>Correlation/Onsager ensemble descriptor.</summary>
public sealed record CorrelationEnsemble(
    int ParticleIndex,
    string Symbol,
    double Charge,
    bool IsVacancy,
    long TrackedCount);

/// <summary>Correlation result with full symmetric matrices.</summary>
public sealed record CorrelationResult(
    int JobId,
    ImmutableArray<CorrelationEnsemble> Ensembles,
    ImmutableArray<double?> SelfSquaredSumsM2,
    ImmutableArray<double?> SelfMeansM2,
    ImmutableArray<ImmutableArray<double?>> PairSumsM2,
    ImmutableArray<ImmutableArray<double?>> PairMeansM2);

/// <summary>Onsager result with a full symmetric matrix.</summary>
public sealed record OnsagerResult(
    int JobId,
    ImmutableArray<CorrelationEnsemble> Ensembles,
    ImmutableArray<ImmutableArray<double?>> L);

/// <summary>One jump histogram bin entry.</summary>
public sealed record HistogramEntry(double EnergyEv, ulong Count);

/// <summary>One linear jump histogram.</summary>
public sealed record JumpBarrierHistogram(
    double MinEv,
    double MaxEv,
    double BinWidthEv,
    ImmutableArray<ulong> Bins,
    ulong Underflow,
    ulong Overflow)
{
    /// <summary>Returns all bin entries with left-edge energies.</summary>
    public ImmutableArray<HistogramEntry> GetEntries() =>
        [.. Bins.Select((count, index) => new HistogramEntry(MinEv + index * BinWidthEv, count))];
}

/// <summary>Jump statistics of one global tracker.</summary>
public sealed record JumpTrackerStatistics(
    int GlobalTrackerIndex,
    int ParticleIndex,
    int TransitionIndex,
    ulong AcceptedCount,
    ulong AttemptCount,
    double? EstimatedJumpCount,
    double? MigrationRateAcceptedHz,
    double? MigrationRateEstimatedHz,
    JumpBarrierHistogram Edge,
    JumpBarrierHistogram PositiveConfiguration,
    JumpBarrierHistogram NegativeConfiguration,
    JumpBarrierHistogram TotalBarrier)
{
    /// <summary>Returns the edge histogram bin entries.</summary>
    public ImmutableArray<HistogramEntry> GetEdgeEntries() => Edge.GetEntries();

    /// <summary>Returns the positive-configuration histogram bin entries.</summary>
    public ImmutableArray<HistogramEntry> GetPositiveConfigurationEntries() => PositiveConfiguration.GetEntries();

    /// <summary>Returns the negative-configuration histogram bin entries.</summary>
    public ImmutableArray<HistogramEntry> GetNegativeConfigurationEntries() => NegativeConfiguration.GetEntries();

    /// <summary>Returns the total-barrier histogram bin entries.</summary>
    public ImmutableArray<HistogramEntry> GetTotalBarrierEntries() => TotalBarrier.GetEntries();
}

/// <summary>Jump statistics result.</summary>
public sealed record JumpStatisticsResult(
    int JobId,
    ImmutableArray<JumpTrackerStatistics> Trackers);

/// <summary>Coordination species count.</summary>
public sealed record CoordinationSpeciesCount(int ParticleIndex, string Symbol, double Count);

/// <summary>One coordination shell.</summary>
public sealed record CoordinationShell(
    int ShellIndex,
    double DistanceAngstrom,
    double CountPerCenter,
    ImmutableArray<CoordinationSpeciesCount> SpeciesCounts);

/// <summary>One coordination center/group entry.</summary>
public sealed record CoordinationEntry(
    int? SiteIndex,
    int? CellA,
    int? CellB,
    int? CellC,
    int? Position,
    int CenterParticleIndex,
    string Symbol,
    long NumberOfCenters,
    double CoordinationNumber,
    ImmutableArray<CoordinationShell> Shells,
    ImmutableArray<CoordinationSpeciesCount> SpeciesCounts);

/// <summary>Coordination result.</summary>
public sealed record CoordinationResult(
    int JobId,
    ImmutableArray<CoordinationEntry> Centers);

/// <summary>One combined DOS curve point.</summary>
public sealed record MmcfeEnergyPoint(double EnergyEvPerCell, double LogDensityOfStatesPerCell);

/// <summary>One MMCFE variant result.</summary>
public sealed record MmcfeVariantResult(
    string ModelSignature,
    string Variant,
    double TemperatureK,
    int UnitCellCount,
    int AlphaSamples,
    double? FreeEnergyEvPerCell,
    double? MeanEnergyEvPerCell,
    double? EntropyEvPerKPerCell,
    ImmutableArray<MmcfeEnergyPoint> EnergyCurve);

/// <summary>MMCFE result for one job.</summary>
public sealed record MmcfeResult(int JobId, ImmutableArray<MmcfeVariantResult> Variants);

/// <summary>SEM summary across MMCFE variant samples.</summary>
public sealed record MmcfeSampleSummary(
    string ModelSignature,
    string Variant,
    double TemperatureK,
    int UnitCellCount,
    int SampleCount,
    int FreeEnergySampleCount,
    int MeanEnergySampleCount,
    int EntropySampleCount,
    double? MeanFreeEnergyEvPerCell,
    double? SemFreeEnergyEvPerCell,
    double? MeanEnergyEvPerCell,
    double? SemMeanEnergyEvPerCell,
    double? MeanEntropyEvPerKPerCell,
    double? SemEntropyEvPerKPerCell);
