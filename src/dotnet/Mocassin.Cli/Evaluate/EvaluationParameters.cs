// SPDX-License-Identifier: MIT

namespace Mocassin.Cli.Evaluate;

/// <summary>Complete resolved evaluation parameters recorded in every output document.</summary>
internal sealed record EvaluationParameters(
    string PackagePath,
    string ResultsPath,
    string Dir,
    string Query,
    string? Where,
    string Jobs,
    IReadOnlyList<int> JobIds,
    int Parallel,
    bool SkipVacancies,
    bool YieldImmobile,
    string? CoordinationMode,
    double? MaxDistanceAngstrom,
    double? TemperatureK,
    string Format,
    string? OutputPath);
