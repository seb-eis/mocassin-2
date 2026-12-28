// SPDX-License-Identifier: MIT

namespace Mocassin.Results.State;

/// <summary>
/// Bounded decode options for <see cref="McsReader"/>.
/// </summary>
public sealed record McsReaderOptions
{
    /// <summary>The maximum encoded document size; matches the Rust reader default (4 GiB).</summary>
    public long MaxEncodedBytes { get; init; } = 4_294_967_296;

    /// <summary>The maximum single decoded array/bin size; defaults to the CLR single-array limit.</summary>
    public int MaxSingleArrayBytes { get; init; } = 2_147_483_591;

    /// <summary>The maximum MessagePack container nesting depth.</summary>
    public int MaxDepth { get; init; } = 8;
}
