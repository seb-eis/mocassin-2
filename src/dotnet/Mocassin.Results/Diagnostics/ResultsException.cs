// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Diagnostics;

/// <summary>
/// A stable, diagnostic-coded failure raised by the results, state, collection, or evaluation layer.
/// </summary>
public class ResultsException : Exception
{
    /// <summary>Initializes an exception with a diagnostic code.</summary>
    public ResultsException(
        string code,
        string message,
        int? jobId = null,
        string? path = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
        JobId = jobId;
        Path = path;
    }

    /// <summary>Gets the stable <c>RES</c>/<c>PKG</c> diagnostic code.</summary>
    public string Code { get; }

    /// <summary>Gets the optional job id context.</summary>
    public int? JobId { get; }

    /// <summary>Gets the optional path context.</summary>
    public string? Path { get; }
}
