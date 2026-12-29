// SPDX-License-Identifier: MIT

using Mocassin.Results.Diagnostics;

namespace Mocassin.Results.State;

/// <summary>
/// The category of a <c>.mcs</c> reader failure.
/// </summary>
public enum McsErrorKind
{
    /// <summary>Filesystem or input-size failure.</summary>
    Io,

    /// <summary>Unsupported format marker or non-map top-level value.</summary>
    Format,

    /// <summary>Unsupported format version.</summary>
    Version,

    /// <summary>Malformed, truncated, or trailing MessagePack data.</summary>
    Decode,

    /// <summary>Encoded or declared array size exceeds the configured cap.</summary>
    SizeCap,

    /// <summary>Semantic validation or normalization failed, including null elements and bounded-range overflow.</summary>
    Validation,
}

/// <summary>
/// A <c>.mcs</c> reader failure carrying a stable diagnostic code and section context.
/// </summary>
public sealed class McsReaderException : ResultsException
{
    /// <summary>Initializes a state reader failure.</summary>
    public McsReaderException(
        McsErrorKind kind,
        string code,
        string message,
        string? path = null,
        Exception? innerException = null)
        : base(code, message, jobId: null, path, innerException)
    {
        Kind = kind;
    }

    /// <summary>Gets the reader failure category.</summary>
    public McsErrorKind Kind { get; }
}
