// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Collection;

/// <summary>
/// A collection request over a bound package and sharded job root.
/// </summary>
public sealed record CollectRequest
{
    /// <summary>Gets the immutable package path.</summary>
    public required string PackagePath { get; init; }

    /// <summary>Gets the jobs root or explicit shard directory; null defaults to the package directory.</summary>
    public string? Directory { get; init; }

    /// <summary>Gets the results path; null defaults to the package stem with <c>.msr</c>.</summary>
    public string? ResultsPath { get; init; }

    /// <summary>Gets the selected package job ids; null selects every package job.</summary>
    public IReadOnlyList<int>? JobIds { get; init; }

    /// <summary>Gets whether existing rows are rewritten even when unchanged.</summary>
    public bool Force { get; init; }

    /// <summary>Gets whether validation/counting runs without writing.</summary>
    public bool DryRun { get; init; }

    /// <summary>Gets whether state bytes are forced to external files.</summary>
    public bool ExternalStates { get; init; }

    /// <summary>Gets the library-only collection options.</summary>
    public CollectOptions Options { get; init; } = new();
}
