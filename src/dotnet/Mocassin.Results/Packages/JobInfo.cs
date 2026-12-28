// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Store;

namespace Mocassin.Results.Packages;

/// <summary>
/// Package job metadata joined with scalar result metadata (never state blobs).
/// </summary>
public sealed record JobInfo(
    int JobId,
    SimulationKind Kind,
    string CollectionName,
    string ConfigName,
    int CollectionIndex,
    int ConfigIndex,
    int JobIndex,
    double TemperatureK,
    double ElectricFieldVm,
    ulong TargetMcsp,
    int WriteOutCount,
    ulong PreRunMcsp,
    ulong? TimeLimitS,
    double? MinSuccessRate,
    int LatticeA,
    int LatticeB,
    int LatticeC,
    string DopingInfo,
    uint Flags,
    string ModelSignature,
    string LatticeSignature,
    JobResultInfo? Result);

/// <summary>
/// Scalar metadata of one <c>.msr</c> result row.
/// </summary>
public sealed record JobResultInfo(
    ResultStatus Status,
    int? ExitCode,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? CompletedUtc,
    double? WallTimeS,
    string? ErrorMessage,
    string RunStateStorage,
    string? RunStatePath,
    string? RunStateSha256,
    long? RunStateLength,
    string PreRunStateStorage,
    string? PreRunStatePath,
    string? PreRunStateSha256,
    long? PreRunStateLength,
    DateTimeOffset UpdatedUtc);
