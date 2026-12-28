// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Collection.Internal;

internal sealed record ExistingRow(
    int JobId,
    string Status,
    int? ExitCode,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? CompletedUtc,
    double? WallTimeS,
    string? Stdout,
    string RunStateStorage,
    string? RunStatePath,
    string? RunStateSha256,
    string PreRunStateStorage,
    string? PreRunStatePath,
    string? PreRunStateSha256,
    string? ErrorMessage);
