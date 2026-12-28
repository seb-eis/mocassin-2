// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Store;

namespace Mocassin.Results.Packages;

/// <summary>
/// Filters for metadata-first package/result job queries. Bounds are inclusive.
/// </summary>
public sealed record JobQuery
{
    /// <summary>Gets the match-all query.</summary>
    public static JobQuery All { get; } = new();

    /// <summary>Gets an optional set of selected job ids.</summary>
    public IReadOnlyList<int>? JobIds { get; init; }

    /// <summary>Gets an optional simulation kind filter.</summary>
    public SimulationKind? Kind { get; init; }

    /// <summary>Gets an optional collection-name filter.</summary>
    public string? CollectionName { get; init; }

    /// <summary>Gets an optional configuration-name filter.</summary>
    public string? ConfigName { get; init; }

    /// <summary>Gets the inclusive minimum temperature in kelvin.</summary>
    public double? MinTemperatureK { get; init; }

    /// <summary>Gets the inclusive maximum temperature in kelvin.</summary>
    public double? MaxTemperatureK { get; init; }

    /// <summary>Gets the inclusive minimum electric-field modulus in V/m.</summary>
    public double? MinElectricFieldVm { get; init; }

    /// <summary>Gets the inclusive maximum electric-field modulus in V/m.</summary>
    public double? MaxElectricFieldVm { get; init; }

    /// <summary>Gets an optional result status filter.</summary>
    public ResultStatus? Status { get; init; }

    /// <summary>Gets the inclusive minimum target MCSP.</summary>
    public ulong? MinTargetMcsp { get; init; }

    /// <summary>Gets the inclusive maximum target MCSP.</summary>
    public ulong? MaxTargetMcsp { get; init; }
}
