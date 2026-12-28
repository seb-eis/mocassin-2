// SPDX-License-Identifier: MIT

using Mocassin.Results.State;

namespace Mocassin.Results.Collection;

/// <summary>
/// Library-only collection bounds and state reader options.
/// </summary>
public sealed record CollectOptions
{
    /// <summary>Gets the maximum embedded state size; larger states are written externally.</summary>
    public long MaxEmbeddedStateBytes { get; init; } = 1_073_741_824;

    /// <summary>Gets the maximum stdout log size read per job.</summary>
    public long MaxLogBytes { get; init; } = 67_108_864;

    /// <summary>Gets the maximum stderr tail read for hard-crash context.</summary>
    public long MaxErrorTailBytes { get; init; } = 65_536;

    /// <summary>Gets the state reader limits.</summary>
    public McsReaderOptions StateReaderOptions { get; init; } = new();
}
