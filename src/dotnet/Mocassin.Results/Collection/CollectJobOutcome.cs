// SPDX-License-Identifier: MIT

using Mocassin.Results.Store;

namespace Mocassin.Results.Collection;

/// <summary>
/// The mutually exclusive outcome of one selected job in a collection run.
/// </summary>
public enum CollectOutcome
{
    /// <summary>A valid non-failed row was inserted/updated.</summary>
    Collected,

    /// <summary>A valid failed solver result was inserted/updated.</summary>
    Failed,

    /// <summary>The existing row was unchanged or the solver summary was non-terminal.</summary>
    Skipped,

    /// <summary>No recognized job files existed.</summary>
    Missing,

    /// <summary>Present files failed validation, binding, hashing, or schema checks.</summary>
    Invalid,
}

/// <summary>
/// Per-job collection outcome.
/// </summary>
public sealed record CollectJobOutcome(
    int JobId,
    CollectOutcome Outcome,
    ResultStatus? Status,
    string? Message)
{
    /// <summary>Gets the exact lowercase report outcome string.</summary>
    public string OutcomeName => Outcome switch
    {
        CollectOutcome.Collected => "collected",
        CollectOutcome.Failed => "failed",
        CollectOutcome.Skipped => "skipped",
        CollectOutcome.Missing => "missing",
        CollectOutcome.Invalid => "invalid",
        _ => throw new ArgumentOutOfRangeException(nameof(Outcome)),
    };
}
