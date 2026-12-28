// SPDX-License-Identifier: MIT

using Mocassin.Results.State;

namespace Mocassin.Results.Evaluation;

/// <summary>How coordination results are aggregated.</summary>
public enum CoordinationAggregation
{
    /// <summary>Average centers by reference site and center particle.</summary>
    CellSite,

    /// <summary>Report one entry per supercell center.</summary>
    Local,
}

/// <summary>Query-specific coordination options.</summary>
public sealed record CoordinationOptions
{
    /// <summary>Gets the aggregation mode.</summary>
    public CoordinationAggregation Mode { get; init; } = CoordinationAggregation.CellSite;

    /// <summary>Gets the neighbor cutoff in ångström.</summary>
    public double MaxDistanceAngstrom { get; init; } = 4.0;

    /// <summary>Gets the anchor shell-grouping tolerance in ångström (library-only).</summary>
    public double DistanceToleranceAngstrom { get; init; } = 1e-5;
}

/// <summary>Query-specific MMCFE options.</summary>
public sealed record MmcfeOptions
{
    /// <summary>Gets the evaluation temperature in kelvin; null uses the job temperature.</summary>
    public double? TemperatureK { get; init; }
}

/// <summary>Shared evaluation options.</summary>
public sealed record EvaluationOptions
{
    /// <summary>Gets the worker count; 0 selects min(processor count, selected jobs).</summary>
    public int MaxDegreeOfParallelism { get; init; }

    /// <summary>Gets whether vacancy-flagged species are omitted from per-species rows.</summary>
    public bool SkipVacancies { get; init; } = true;

    /// <summary>Gets whether species/ensembles with zero tracked count are yielded.</summary>
    public bool YieldImmobile { get; init; }

    /// <summary>Gets the maximum coordination/static result entries per job (library-only).</summary>
    public long MaxEntriesPerJob { get; init; } = 1_000_000;

    /// <summary>Gets the state reader limits.</summary>
    public McsReaderOptions StateReaderOptions { get; init; } = new();

    /// <summary>Gets coordination options.</summary>
    public CoordinationOptions Coordination { get; init; } = new();

    /// <summary>Gets MMCFE options.</summary>
    public MmcfeOptions Mmcfe { get; init; } = new();

    internal void Validate()
    {
        if (MaxDegreeOfParallelism is < 0 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxDegreeOfParallelism), "Parallelism must be 0..256.");
        }

        if (MaxEntriesPerJob < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxEntriesPerJob), "MaxEntriesPerJob must be positive.");
        }

        if (!double.IsFinite(Coordination.MaxDistanceAngstrom) || Coordination.MaxDistanceAngstrom <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Coordination), "MaxDistanceAngstrom must be finite and positive.");
        }

        if (!double.IsFinite(Coordination.DistanceToleranceAngstrom) || Coordination.DistanceToleranceAngstrom < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Coordination), "DistanceToleranceAngstrom must be finite and non-negative.");
        }

        if (Mmcfe.TemperatureK is { } temperature && (!double.IsFinite(temperature) || temperature <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(Mmcfe), "TemperatureK must be finite and positive.");
        }
    }
}
