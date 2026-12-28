// SPDX-License-Identifier: MIT

namespace Mocassin.Cli.Evaluate;

/// <summary>One wide row in the evaluation JSON/CSV contract.</summary>
internal sealed class EvaluationRow
{
    public int? JobId { get; set; }
    public string? Collection { get; set; }
    public string? Config { get; set; }
    public int? Particle { get; set; }
    public string? Direction { get; set; }
    public double? Value { get; set; }
    public string Unit { get; set; } = "1";
    public string? Kind { get; set; }
    public double? TemperatureK { get; set; }
    public double? ElectricFieldVm { get; set; }
    public string? Status { get; set; }
    public string? Ensemble { get; set; }
    public string? ParticleSymbol { get; set; }
    public double? Charge { get; set; }
    public bool? Vacancy { get; set; }
    public int? Tracker { get; set; }
    public int? Transition { get; set; }
    public int? Site { get; set; }
    public int? Position { get; set; }
    public int? CellA { get; set; }
    public int? CellB { get; set; }
    public int? CellC { get; set; }
    public int? TargetParticle { get; set; }
    public string? TargetSymbol { get; set; }
    public int? PairI { get; set; }
    public int? PairJ { get; set; }
    public string? Histogram { get; set; }
    public int? Bin { get; set; }
    public double? EnergyEv { get; set; }
    public double? EnergyEvPerCell { get; set; }
    public int? Shell { get; set; }
    public double? DistanceAngstrom { get; set; }
    public string? Variant { get; set; }
    public string? Quantity { get; set; }
}
