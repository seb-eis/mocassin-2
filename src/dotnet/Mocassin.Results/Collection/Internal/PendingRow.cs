// SPDX-License-Identifier: MIT

using Mocassin.Results.Store;

namespace Mocassin.Results.Collection.Internal;

internal sealed record PendingRow(
    int JobId,
    CollectOutcome Outcome,
    ResultStatus Status,
    int? ExitCode,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? CompletedUtc,
    double? WallTimeS,
    string? Stdout,
    string? ErrorMessage,
    DateTimeOffset UpdatedUtc,
    byte[]? RunState,
    string RunStateStorage,
    string? RunStatePath,
    string? RunStateSha256,
    byte[]? PreRunState,
    string PreRunStateStorage,
    string? PreRunStatePath,
    string? PreRunStateSha256,
    string? DiagnosticCode,
    string? Message);
