// SPDX-License-Identifier: MIT

using Mocassin.Results.State;

namespace Mocassin.Results.Packages;

/// <summary>
/// Options for opening a read-only package/results pair.
/// </summary>
public sealed record ResultPackageOptions
{
    /// <summary>Gets the package path used by the options overload of <c>OpenAsync</c>.</summary>
    public string? PackagePath { get; init; }

    /// <summary>Gets the optional <c>.msr</c> path; null defaults to the package stem with <c>.msr</c>.</summary>
    public string? ResultsPath { get; init; }

    /// <summary>Gets the optional jobs root; null defaults to the package directory.</summary>
    public string? JobsRoot { get; init; }

    /// <summary>Gets the state reader limits.</summary>
    public McsReaderOptions StateReaderOptions { get; init; } = new();
}
