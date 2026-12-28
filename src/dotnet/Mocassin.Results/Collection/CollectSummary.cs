// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;

namespace Mocassin.Results.Collection;

/// <summary>
/// The result of one collection run.
/// </summary>
public sealed record CollectSummary(
    string PackagePath,
    string PackageSignature,
    int PackageFormatVersion,
    string ResultsPath,
    string Directory,
    bool DryRun,
    bool ExternalStates,
    string JobSelection,
    ImmutableArray<CollectJobOutcome> Jobs,
    ImmutableArray<Diagnostic> Diagnostics)
{
    /// <summary>Gets the collected (non-failed) row count.</summary>
    public int Collected => Jobs.Count(static job => job.Outcome == CollectOutcome.Collected);

    /// <summary>Gets the valid failed-result row count.</summary>
    public int Failed => Jobs.Count(static job => job.Outcome == CollectOutcome.Failed);

    /// <summary>Gets the skipped count.</summary>
    public int Skipped => Jobs.Count(static job => job.Outcome == CollectOutcome.Skipped);

    /// <summary>Gets the missing count.</summary>
    public int Missing => Jobs.Count(static job => job.Outcome == CollectOutcome.Missing);

    /// <summary>Gets the invalid count.</summary>
    public int Invalid => Jobs.Count(static job => job.Outcome == CollectOutcome.Invalid);

    /// <summary>Gets the process exit code contributed by this summary.</summary>
    public int ExitCode
    {
        get
        {
            var problem = Missing + Invalid;
            var processed = Collected + Failed + Skipped;
            if (problem == 0)
            {
                return 0;
            }

            return processed > 0 ? 5 : 1;
        }
    }
}
